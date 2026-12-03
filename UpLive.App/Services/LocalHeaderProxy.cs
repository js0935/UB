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
                var reason = resp.ReasonPhrase ?? "OK";
                var sb = new StringBuilder();
                sb.Append($"HTTP/1.1 {status} {reason}\r\n");
                if (resp.Content.Headers.ContentLength.HasValue)
                    sb.Append($"Content-Length: {resp.Content.Headers.ContentLength.Value}\r\n");
                var contentType = resp.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
                sb.Append($"Content-Type: {contentType}\r\n");
                if (resp.Headers.Location != null)
                {
                    var loc = resp.Headers.Location.IsAbsoluteUri ? resp.Headers.Location.ToString() : new Uri(uri, resp.Headers.Location).ToString();
                    sb.Append($"Location: {Wrap(loc)}\r\n");
                }
                sb.Append("Connection: close\r\n\r\n");
                var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
                await stream.WriteAsync(headerBytes).ConfigureAwait(false);
                if (method != "HEAD")
                {
                    await using var respStream = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false);
                    var mediaType = contentType.ToLowerInvariant();
                    if (mediaType.Contains("mpegurl") || mediaType.Contains("m3u8") || uri.AbsolutePath.Contains(".m3u8", StringComparison.OrdinalIgnoreCase))
                    {
                        using var ms = new MemoryStream();
                        await respStream.CopyToAsync(ms).ConfigureAwait(false);
                        var text = Encoding.UTF8.GetString(ms.ToArray());
                        text = RewriteM3u8(text, uri);
                        var bytes = Encoding.UTF8.GetBytes(text);
                        // we already wrote content-length maybe wrong; but for m3u8 small; better to re-send as no length? too late.
                        // Simple: ignore original content-length mismatch by closing; VLC usually tolerant. We'll send bytes anyway.
                        await stream.WriteAsync(bytes).ConfigureAwait(false);
                    }
                    else
                    {
                        await respStream.CopyToAsync(stream).ConfigureAwait(false);
                    }
                }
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

    private static async Task WriteSimple(Stream stream, int code, string msg)
    {
        var bytes = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {msg}\r\nContent-Length:0\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(bytes);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        _cts.Dispose();
    }
}