using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace UpLive.App.Services;

/// <summary>
/// Minimal local HTTP proxy for LibVLC playback. Adds required UpLive headers.
/// MVP: HTTP only, GET/HEAD, no CONNECT/HTTPS.
/// </summary>
public sealed class LocalHeaderProxy : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<Dictionary<string, string>> _headers;
    private Task? _loop;

    public LocalHeaderProxy(Func<Dictionary<string, string>> headers, int port = 0)
    {
        _headers = headers;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    public string Wrap(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (!string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)) return url;
        // http://127.0.0.1:port/http://real-host/path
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
                if (method != "GET" && method != "HEAD") { await WriteSimple(stream, 405, "Method Not Allowed"); return; }
                var rawTarget = parts[1];
                var target = rawTarget.StartsWith("/") ? rawTarget[1..] : rawTarget;
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || !string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteSimple(stream, 400, "Bad target"); return;
                }

                // drain headers
                string? line;
                var reqHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync().ConfigureAwait(false)))
                {
                    var idx = line.IndexOf(':');
                    if (idx > 0) reqHeaders[line[..idx].Trim()] = line[(idx + 1)..].Trim();
                }

                using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, UseProxy = false });
                using var msg = new HttpRequestMessage(new HttpMethod(method), uri);
                foreach (var kv in _headers())
                    msg.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                // Preserve range if present
                if (reqHeaders.TryGetValue("Range", out var range)) msg.Headers.TryAddWithoutValidation("Range", range);
                if (reqHeaders.TryGetValue("Accept", out var accept)) msg.Headers.TryAddWithoutValidation("Accept", accept);

                using var resp = await http.SendAsync(msg, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                var status = (int)resp.StatusCode;
                var reason = SanitizeReason(resp.ReasonPhrase ?? "OK");
                var contentType = resp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
                var mediaType = contentType.ToLowerInvariant();
                var isM3u8 = mediaType.Contains("mpegurl") || mediaType.Contains("m3u8") || uri.AbsolutePath.Contains(".m3u8", StringComparison.OrdinalIgnoreCase);

                byte[]? body = null;
                if (method != "HEAD")
                {
                    await using var respStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    if (isM3u8)
                    {
                        using var ms = new MemoryStream();
                        await respStream.CopyToAsync(ms).ConfigureAwait(false);
                        var text = Encoding.UTF8.GetString(ms.ToArray());
                        text = RewriteM3u8(text, uri);
                        body = Encoding.UTF8.GetBytes(text);
                    }
                    else
                    {
                        // Stream non-m3u8 directly; we'll send headers first with upstream content-length if present.
                        await WriteHeadersAsync(stream, status, reason, contentType, resp, uri, resp.Content.Headers.ContentLength);
                        await respStream.CopyToAsync(stream).ConfigureAwait(false);
                        return;
                    }
                }

                await WriteHeadersAsync(stream, status, reason, contentType, resp, uri, body?.LongLength);
                if (body != null)
                    await stream.WriteAsync(body).ConfigureAwait(false);
            }
            catch { }
        }
    }

    private string RewriteM3u8(string m3u8, Uri baseUri)
    {
        var lines = m3u8.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(l)) continue;
            if (l.StartsWith("#"))
            {
                // rewrite URI="..." in tags
                lines[i] = Regex.Replace(l, "URI=\"(?<u>[^\"]+)\"", m =>
                {
                    var u = m.Groups["u"].Value;
                    if (Uri.TryCreate(baseUri, u, out var abs)) return $"URI=\"{Wrap(abs.ToString())}\"";
                    return m.Value;
                });
            }
            else
            {
                if (Uri.TryCreate(baseUri, l, out var abs))
                    lines[i] = Wrap(abs.ToString());
            }
        }
        return string.Join("\n", lines);
    }

    private async Task WriteHeadersAsync(Stream stream, int status, string reason, string contentType, HttpResponseMessage resp, Uri originalUri, long? contentLength)
    {
        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        if (contentLength.HasValue) sb.Append($"Content-Length: {contentLength.Value}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append("Accept-Ranges: bytes\r\n");
        if (resp.Headers.Location != null)
        {
            var loc = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location.ToString() : new Uri(originalUri, resp.Headers.Location).ToString();
            sb.Append($"Location: {Wrap(loc)}\r\n");
        }
        sb.Append("Connection: close\r\n\r\n");
        var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(headerBytes).ConfigureAwait(false);
    }

    private static string SanitizeReason(string reason)
    {
        var chars = reason.Where(c => c >= 32 && c < 127 && c != '\r' && c != '\n').ToArray();
        var s = new string(chars).Trim();
        return string.IsNullOrWhiteSpace(s) ? "OK" : s;
    }

    private static async Task WriteSimple(Stream stream, int code, string msg)
    {
        var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {SanitizeReason(msg)}\r\nContent-Length:0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}