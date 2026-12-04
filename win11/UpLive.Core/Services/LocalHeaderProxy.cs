using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace UpLive.Core.Services;

/// <summary>
/// Minimal local HTTP proxy for LibVLC playback. Adds the UpLive playback headers
/// (Authorization / fftoken / playtoken / FLAVOR / VERSION_NAME / APPLICATION_ID /
/// Trace_Id / User-Agent) which LibVLC cannot attach to arbitrary requests.
///
/// VLC is handed a loopback URL of the form:
///     http://127.0.0.1:{port}/http(s)://real-host/path?query
/// The proxy fetches the real URL (HTTP or HTTPS), follows redirects itself, and
/// rewrites m3u8 playlists so every segment/key/variant URI also goes through the
/// proxy. Non-playlist bodies are streamed through untouched (Range supported).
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

    public LocalHeaderProxy(Func<Dictionary<string, string>> headers, int port = 0)
        : this(headers, null, port)
    {
    }

    public LocalHeaderProxy(Func<Dictionary<string, string>> headers, Func<Uri, bool>? allowSensitive, int port = 0)
    {
        _headers = headers;
        _allowSensitive = allowSensitive;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>True when sensitive playback tokens may be sent to this host.</summary>
    public static bool IsKnownSensitiveHost(string host) =>
        KnownSensitiveDomains.Any(d => host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                                       host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));

    public int Port { get; }

    /// <summary>True when the URL can be routed through the proxy (http or https).</summary>
    public static bool CanWrap(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    /// <summary>Wraps an absolute http(s) URL so VLC requests it through the local proxy.</summary>
    public string Wrap(string url)
    {
        if (!CanWrap(url)) return url;
        // Avoid double wrapping.
        if (url.StartsWith($"http://127.0.0.1:{Port}/", StringComparison.OrdinalIgnoreCase)) return url;
        return $"http://127.0.0.1:{Port}/{url}";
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
                if (method != "GET" && method != "HEAD")
                {
                    await WriteSimple(stream, 405, "Method Not Allowed").ConfigureAwait(false);
                    return;
                }

                var rawTarget = parts[1];
                // Origin-form ("/http://host/path") or absolute-form ("http://host/path").
                var target = rawTarget.StartsWith('/') ? rawTarget[1..] : rawTarget;
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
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
                        await WriteHeadersAsync(stream, status, reason, "application/vnd.apple.mpegurl", body.LongLength, resp).ConfigureAwait(false);
                        await stream.WriteAsync(body, _cts.Token).ConfigureAwait(false);
                        return;
                    }

                    var contentLength = resp.Content.Headers.ContentLength;
                    await WriteHeadersAsync(stream, status, reason, contentType, contentLength, resp).ConfigureAwait(false);
                    if (method != "HEAD")
                    {
                        await using var rs = await resp.Content.ReadAsStreamAsync(_cts.Token).ConfigureAwait(false);
                        await rs.CopyToAsync(stream, _cts.Token).ConfigureAwait(false);
                    }
                }
            }
            catch
            {
                // Client disconnected / upstream error: nothing useful to report to VLC.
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

    private async Task WriteHeadersAsync(Stream stream, int status, string reason, string contentType, long? contentLength, HttpResponseMessage resp)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        if (contentLength.HasValue) sb.Append($"Content-Length: {contentLength.Value}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (resp.Content.Headers.ContentRange is { } cr)
            sb.Append($"Content-Range: {cr}\r\n");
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
        var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {SanitizeReason(msg)}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}
