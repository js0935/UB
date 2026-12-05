using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace UpLive.Core.Services;

/// <summary>
/// Minimal local HTTP proxy for LibVLC playback and cast receivers. Adds the UpLive
/// playback headers (Authorization / fftoken / playtoken / FLAVOR / VERSION_NAME /
/// APPLICATION_ID / Trace_Id / User-Agent) which LibVLC cannot attach to arbitrary requests.
///
/// Consumers are handed a URL of the form:
///     http://{host}:{port}/p/{base64url(real-url)}
/// The base64url payload keeps the wrapped URL free of extra slashes, query strings and
/// fragments, which some cast receivers normalise or reject. Legacy URLs of the form
///     http://{host}:{port}/{http(s)://real-host/path}
/// are still understood, so older sessions keep working.
/// The proxy fetches the real URL (HTTP or HTTPS), follows redirects itself, and rewrites
/// m3u8 playlists so every segment/key/variant URI also goes through the proxy.
/// Non-playlist bodies are streamed through untouched (Range supported).
/// </summary>
public sealed class LocalHeaderProxy : IDisposable
{
    private const int MaxRedirects = 5;

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    private static readonly string[] SensitiveHeaders = ["Authorization", "fftoken", "playtoken"];

    private static readonly string[] KnownSensitiveDomains =
    [
        "upload-ali.com",
        "ying-tencent.com",
        "ying-dx.com",
        "ying-jd.com",
        "xunnes.com",
        "dwupapklink.com",
        "ubtvmarket.com",
        "newtvcdn.com",
    ];

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<Dictionary<string, string>> _headers;
    private readonly Func<Uri, bool>? _allowSensitive;
    private readonly Task _loop;
    private readonly string _publicHost;

    public LocalHeaderProxy(Func<Dictionary<string, string>> headers, int port = 0)
        : this(headers, null, port, null, null)
    {
    }

    public LocalHeaderProxy(Func<Dictionary<string, string>> headers, Func<Uri, bool>? allowSensitive, int port = 0)
        : this(headers, allowSensitive, port, null, null)
    {
    }

    /// <summary>
    /// Creates a proxy. By default it listens on loopback and hands VLC <c>127.0.0.1</c>
    /// URLs. Pass a non-loopback <paramref name="bindAddress"/> and <paramref name="publicHost"/>
    /// (for example the machine's LAN IP) so that a cast receiver (Chromecast) on the same
    /// network can fetch the stream through this proxy.
    /// </summary>
    public LocalHeaderProxy(
        Func<Dictionary<string, string>> headers,
        Func<Uri, bool>? allowSensitive,
        int port,
        IPAddress? bindAddress,
        string? publicHost)
    {
        _headers = headers;
        _allowSensitive = allowSensitive;
        _publicHost = string.IsNullOrWhiteSpace(publicHost) ? "127.0.0.1" : publicHost;
        _listener = new TcpListener(bindAddress ?? IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>Optional sink for request/response diagnostics (best effort).</summary>
    public Action<string>? Log { get; set; }

    /// <summary>True when sensitive playback tokens may be sent to this host.</summary>
    public static bool IsKnownSensitiveHost(string host) =>
        KnownSensitiveDomains.Any(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                                       host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));

    public int Port { get; }

    /// <summary>True when the URL can be routed through the proxy (http or https).</summary>
    public static bool CanWrap(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Wraps an absolute http(s) URL so the player requests it through this proxy.</summary>
    public string Wrap(string url)
    {
        if (!CanWrap(url)) return url;

        var publicPrefix = $"http://{_publicHost}:{Port}/p/";
        if (url.StartsWith(publicPrefix, StringComparison.OrdinalIgnoreCase)) return url;

        var loopbackPrefix = $"http://127.0.0.1:{Port}/p/";
        if (url.StartsWith(loopbackPrefix, StringComparison.OrdinalIgnoreCase)) return url;

        // Legacy wrapped form (no double wrapping).
        if (url.StartsWith($"http://{_publicHost}:{Port}/http", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith($"http://127.0.0.1:{Port}/http", StringComparison.OrdinalIgnoreCase)) return url;

        return publicPrefix + Base64UrlEncode(url);
    }

    private static string Base64UrlEncode(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static bool TryDecodeTarget(string encoded, out Uri uri)
    {
        uri = null!;
        var b64 = encoded.Replace('-', '+').Replace('_', '/');
        switch (b64.Length % 4)
        {
            case 2: b64 += "=="; break;
            case 3: b64 += "="; break;
        }

        try
        {
            var url = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed is null) return false;
            if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;
            uri = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryResolveTarget(string rawTarget, out Uri uri)
    {
        uri = null!;
        var target = rawTarget;

        // Absolute-form request line (proxy style).
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(target, UriKind.Absolute, out var abs) || abs is null) return false;

            var path = abs.AbsolutePath;
            if (path.StartsWith("/p/", StringComparison.OrdinalIgnoreCase))
                return TryDecodeTarget(path[3..], out uri);

            // Legacy absolute-form: the path itself embeds a full URL.
            var embedded = path.Length > 1 ? path[1..] : string.Empty;
            if (embedded.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                embedded.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(embedded + abs.Query, UriKind.Absolute, out var embeddedUri) || embeddedUri is null)
                    return false;
                uri = embeddedUri;
                return true;
            }

            uri = abs;
            return true;
        }

        // Origin-form request line: "/p/<base64>" or legacy "/http://host/path".
        var originPath = target.StartsWith('/') ? target[1..] : target;
        if (originPath.StartsWith("p/", StringComparison.OrdinalIgnoreCase))
            return TryDecodeTarget(originPath[2..], out uri);

        if (!Uri.TryCreate(originPath, UriKind.Absolute, out var originUri) || originUri is null) return false;
        if (originUri.Scheme != Uri.UriSchemeHttp && originUri.Scheme != Uri.UriSchemeHttps) return false;
        uri = originUri;
        return true;
    }

    private void Trace(string message)
    {
        try { Log?.Invoke(message); } catch { /* diagnostics must never break playback */ }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            try
            {
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 8192, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync().ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine)) return;
                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;
                var method = parts[0].ToUpperInvariant();

                // CORS preflight (some cast receivers send it before HLS playback).
                if (method == "OPTIONS")
                {
                    await WriteEmpty(stream, 204, "No Content").ConfigureAwait(false);
                    return;
                }

                if (method != "GET" && method != "HEAD")
                {
                    await WriteSimple(stream, 405, "Method Not Allowed").ConfigureAwait(false);
                    return;
                }

                var rawTarget = parts[1];
                if (!TryResolveTarget(rawTarget, out var uri))
                {
                    Trace($"{method} {rawTarget} -> 400 bad target");
                    await WriteSimple(stream, 400, "Bad target").ConfigureAwait(false);
                    return;
                }

                var reqHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync().ConfigureAwait(false)))
                {
                    var idx = line.IndexOf(':');
                    if (idx > 0) reqHeaders[line[..idx].Trim()] = line[(idx + 1)..].Trim();
                }

                reqHeaders.TryGetValue("Range", out var range);
                reqHeaders.TryGetValue("Accept", out var accept);

                // Follow redirects internally so the final body is always fetched with headers.
                HttpResponseMessage? resp = null;
                Uri current = uri;
                for (int hop = 0; hop <= MaxRedirects; hop++)
                {
                    var msg = new HttpRequestMessage(new HttpMethod(method), current);
                    var allowSensitive = _allowSensitive?.Invoke(current) ?? true;
                    foreach (var kv in _headers())
                    {
                        if (!allowSensitive && IsSensitiveHeader(kv.Key)) continue;
                        if (!string.IsNullOrEmpty(kv.Value)) msg.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                    }
                    if (!string.IsNullOrEmpty(range)) msg.Headers.TryAddWithoutValidation("Range", range);
                    if (!string.IsNullOrEmpty(accept)) msg.Headers.TryAddWithoutValidation("Accept", accept);

                    resp?.Dispose();
                    resp = await Http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead, _cts.Token).ConfigureAwait(false);

                    var code = (int)resp.StatusCode;
                    if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location != null && hop < MaxRedirects)
                    {
                        current = resp.Headers.Location.IsAbsoluteUri
                            ? resp.Headers.Location
                            : new Uri(current, resp.Headers.Location);
                        if (current.Scheme != Uri.UriSchemeHttp && current.Scheme != Uri.UriSchemeHttps) break;
                        continue;
                    }
                    break;
                }

                if (resp == null)
                {
                    Trace($"{method} {uri} -> 502");
                    await WriteSimple(stream, 502, "Bad Gateway").ConfigureAwait(false);
                    return;
                }

                using (resp)
                {
                    var status = (int)resp.StatusCode;
                    var reason = SanitizeReason(resp.ReasonPhrase ?? "OK");
                    var contentType = resp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
                    var mediaType = contentType.ToLowerInvariant();
                    var finalUri = resp.RequestMessage?.RequestUri ?? current;
                    var isM3u8 = mediaType.Contains("mpegurl") || mediaType.Contains("m3u8") ||
                                 finalUri.AbsolutePath.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

                    if (isM3u8 && method != "HEAD" && status is >= 200 and < 300)
                    {
                        using var ms = new MemoryStream();
                        await using (var rs = await resp.Content.ReadAsStreamAsync(_cts.Token).ConfigureAwait(false))
                            await rs.CopyToAsync(ms, _cts.Token).ConfigureAwait(false);
                        var text = Encoding.UTF8.GetString(ms.ToArray());
                        text = RewriteM3u8(text, finalUri);
                        var body = Encoding.UTF8.GetBytes(text);
                        await WriteHeadersAsync(stream, status, reason, "application/vnd.apple.mpegurl", body.LongLength, resp, noCache: true).ConfigureAwait(false);
                        await stream.WriteAsync(body, _cts.Token).ConfigureAwait(false);
                        Trace($"{method} {uri} -> {status} m3u8 {body.Length}b");
                        return;
                    }

                    var contentLength = resp.Content.Headers.ContentLength;
                    await WriteHeadersAsync(stream, status, reason, contentType, contentLength, resp, noCache: false).ConfigureAwait(false);
                    if (method != "HEAD")
                    {
                        await using var rs = await resp.Content.ReadAsStreamAsync(_cts.Token).ConfigureAwait(false);
                        await rs.CopyToAsync(stream, _cts.Token).ConfigureAwait(false);
                    }
                    Trace($"{method} {uri} -> {status} {contentType} {(contentLength?.ToString() ?? "?")}b");
                }
            }
            catch (Exception ex)
            {
                // Client disconnected / upstream error: nothing useful to report to the player.
                Trace($"request failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private string RewriteM3u8(string m3u8, Uri baseUri)
    {
        var lines = m3u8.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(l)) { lines[i] = l; continue; }
            if (l.StartsWith('#'))
            {
                lines[i] = Regex.Replace(l, "URI=\"(?<u>[^\"]+)\"", m =>
                {
                    var u = m.Groups["u"].Value;
                    if (Uri.TryCreate(baseUri, u, out var abs) && CanWrap(abs.ToString()))
                        return $"URI=\"{Wrap(abs.ToString())}\"";
                    return m.Value;
                });
            }
            else if (Uri.TryCreate(baseUri, l, out var abs) && CanWrap(abs.ToString()))
            {
                lines[i] = Wrap(abs.ToString());
            }
            else
            {
                lines[i] = l;
            }
        }
        return string.Join("\n", lines);
    }

    private static void AppendCorsHeaders(StringBuilder sb)
    {
        sb.Append("Access-Control-Allow-Origin: *\r\n");
        sb.Append("Access-Control-Allow-Methods: GET, HEAD, OPTIONS\r\n");
        sb.Append("Access-Control-Allow-Headers: *\r\n");
        sb.Append("Access-Control-Expose-Headers: Content-Length, Content-Range, Accept-Ranges\r\n");
        sb.Append("Access-Control-Allow-Private-Network: true\r\n");
    }

    private async Task WriteHeadersAsync(Stream stream, int status, string reason, string contentType, long? contentLength, HttpResponseMessage resp, bool noCache)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        if (contentLength.HasValue) sb.Append($"Content-Length: {contentLength.Value}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (noCache) sb.Append("Cache-Control: no-cache, no-store, must-revalidate\r\n");
        if (resp.Content.Headers.ContentRange is { } cr)
            sb.Append($"Content-Range: {cr}\r\n");
        AppendCorsHeaders(sb);
        sb.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString())).ConfigureAwait(false);
    }

    private static bool IsSensitiveHeader(string name) =>
        SensitiveHeaders.Any(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string SanitizeReason(string reason)
    {
        var chars = reason.Where(c => c >= 32 && c < 127 && c != '\r' && c != '\n').ToArray();
        var s = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(s) ? "OK" : s;
    }

    private static async Task WriteSimple(Stream stream, int code, string msg)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {code} {SanitizeReason(msg)}\r\nContent-Length: 0\r\n");
        AppendCorsHeaders(sb);
        sb.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString())).ConfigureAwait(false);
    }

    private static async Task WriteEmpty(Stream stream, int code, string msg)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {code} {SanitizeReason(msg)}\r\nContent-Length: 0\r\n");
        AppendCorsHeaders(sb);
        sb.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString())).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}
