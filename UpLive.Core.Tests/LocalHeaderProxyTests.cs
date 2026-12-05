using System.Net;
using System.Net.Sockets;
using System.Text;
using UpLive.Core.Services;

namespace UpLive.Core.Tests;

public sealed class LocalHeaderProxyTests
{
    [Fact]
    public void Wrap_SupportsHttpAndHttps_AndRejectsOthers()
    {
        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
        Assert.True(LocalHeaderProxy.CanWrap("http://example.com/a.m3u8"));
        Assert.True(LocalHeaderProxy.CanWrap("https://example.com/a.m3u8"));
        Assert.False(LocalHeaderProxy.CanWrap("rtsp://example.com/a"));
        Assert.False(LocalHeaderProxy.CanWrap("not a url"));

        var wrappedHttp = proxy.Wrap("http://example.com/a.m3u8?x=1");
        var wrappedHttps = proxy.Wrap("https://example.com/a.m3u8");
        Assert.StartsWith($"http://127.0.0.1:{proxy.Port}/p/", wrappedHttp);
        Assert.StartsWith($"http://127.0.0.1:{proxy.Port}/p/", wrappedHttps);
        Assert.Equal(wrappedHttps, proxy.Wrap(wrappedHttps)); // no double wrap
    }

    [Fact]
    public void Wrap_UsesConfiguredPublicHost_AndAvoidsDoubleSlashes()
    {
        using var proxy = new LocalHeaderProxy(
            () => new Dictionary<string, string>(),
            allowSensitive: null,
            port: 0,
            bindAddress: IPAddress.Loopback,
            publicHost: "10.0.0.5");

        var wrapped = proxy.Wrap("https://example.com/a.m3u8");
        Assert.StartsWith($"http://10.0.0.5:{proxy.Port}/p/", wrapped);

        // The path handed to cast receivers must not contain another embedded "http://".
        var path = new Uri(wrapped).AbsolutePath;
        Assert.DoesNotContain("//", path);

        // Wrapping an already-wrapped public-host URL must not double wrap.
        Assert.Equal(wrapped, proxy.Wrap(wrapped));
    }

    [Fact]
    public void Wrap_RoundTripsToOriginalUrl()
    {
        using var proxy = new LocalHeaderProxy(
            () => new Dictionary<string, string>(),
            allowSensitive: null,
            port: 0,
            bindAddress: IPAddress.Loopback,
            publicHost: "10.0.0.5");

        const string original = "https://vip.example.com/live/m3u8/333/abc/playlist.m3u8?token=a&x=1";
        var path = new Uri(proxy.Wrap(original)).AbsolutePath;
        var encoded = path[3..];
        var b64 = encoded.Replace('-', '+').Replace('_', '/');
        b64 = (b64.Length % 4) switch { 2 => b64 + "==", 3 => b64 + "=", _ => b64 };
        Assert.Equal(original, Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
    }

    [Fact]
    public async Task Proxy_BoundToAny_StillServesOverLoopback()
    {
        using var server = new TestServer();
        server.Map("/p.m3u8", (req, res) =>
        {
            res.ContentType = "application/vnd.apple.mpegurl";
            Write(res, "#EXTM3U\n#EXTINF:4.0,\nseg.ts\n#EXT-X-ENDLIST\n");
        });

        // Simulates the cast proxy: listens on all interfaces, hands out the LAN host.
        using var proxy = new LocalHeaderProxy(
            () => new Dictionary<string, string>(),
            allowSensitive: null,
            port: 0,
            bindAddress: IPAddress.Any,
            publicHost: "127.0.0.1");

        using var http = new HttpClient();
        var text = await http.GetStringAsync(proxy.Wrap(server.Url("/p.m3u8")));
        Assert.Contains("#EXTM3U", text);
        Assert.Contains(proxy.Wrap(server.Url("/seg.ts")), text);
    }

    [Fact]
    public async Task Proxy_InjectsHeaders_AndRewritesAllUris()
    {
        using var server = new TestServer();
        server.Map("/live/playlist.m3u8", (req, res) =>
        {
            res.ContentType = "application/vnd.apple.mpegurl";
            var body = string.Join("\n", new[]
            {
                "#EXTM3U",
                "#EXT-X-VERSION:3",
                "#EXT-X-KEY:METHOD=AES-128,URI=\"https://keys.example.com/k.bin\"",
                "#EXTINF:4.0,",
                "seg1.ts",
                "#EXTINF:4.0,",
                "http://cdn.example.com/abs.ts",
                "#EXTINF:4.0,",
                "https://cdn.example.com/secure.ts",
                "#EXT-X-ENDLIST",
            });
            Write(res, body);
        });

        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>
        {
            ["Authorization"] = "secret-token",
            ["FLAVOR"] = "UpLive",
        });

        using var http = new HttpClient();
        var text = await http.GetStringAsync(proxy.Wrap(server.Url("/live/playlist.m3u8")));

        Assert.Contains(proxy.Wrap(server.Url("/live/seg1.ts")), text);
        Assert.Contains(proxy.Wrap("http://cdn.example.com/abs.ts"), text);
        Assert.Contains(proxy.Wrap("https://cdn.example.com/secure.ts"), text);
        Assert.Contains($"URI=\"{proxy.Wrap("https://keys.example.com/k.bin")}\"", text);

        // The listener captured the injected headers on the playlist request.
        Assert.Equal("secret-token", server.LastRequestHeaders["Authorization"]);
        Assert.Equal("UpLive", server.LastRequestHeaders["FLAVOR"]);
    }

    [Fact]
    public async Task Proxy_FollowsRedirect_AndResolvesSegmentsAgainstFinalUri()
    {
        using var server = new TestServer();
        server.Map("/start", (req, res) =>
        {
            res.StatusCode = 302;
            res.RedirectLocation = "/final/playlist.m3u8";
            res.Close();
        });
        server.Map("/final/playlist.m3u8", (req, res) =>
        {
            res.ContentType = "application/vnd.apple.mpegurl";
            Write(res, "#EXTM3U\n#EXTINF:4.0,\nseg.ts\n#EXT-X-ENDLIST\n");
        });

        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
        using var http = new HttpClient();
        var text = await http.GetStringAsync(proxy.Wrap(server.Url("/start")));

        Assert.Contains(proxy.Wrap($"http://127.0.0.1:{server.Port}/final/seg.ts"), text);
    }

    [Fact]
    public async Task Proxy_AcceptsLegacyEmbeddedUrl()
    {
        using var server = new TestServer();
        server.Map("/legacy.m3u8", (req, res) =>
        {
            res.ContentType = "application/vnd.apple.mpegurl";
            Write(res, "#EXTM3U\n#EXTINF:4.0,\nseg.ts\n#EXT-X-ENDLIST\n");
        });

        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
        using var http = new HttpClient();

        // Old build format: http://127.0.0.1:{port}/{http://host/path}
        var legacy = $"http://127.0.0.1:{proxy.Port}/{server.Url("/legacy.m3u8")}";
        var text = await http.GetStringAsync(legacy);
        Assert.Contains("#EXTM3U", text);
    }

    [Fact]
    public async Task Proxy_AnswersOptionsPreflightWithCors()
    {
        using var server = new TestServer();
        server.Map("/p.m3u8", (req, res) => Write(res, "#EXTM3U\n#EXT-X-ENDLIST\n"));

        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
        using var http = new HttpClient();
        using var msg = new HttpRequestMessage(HttpMethod.Options, proxy.Wrap(server.Url("/p.m3u8")));
        using var resp = await http.SendAsync(msg);

        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        Assert.True(resp.Headers.TryGetValues("Access-Control-Allow-Origin", out var origin));
        Assert.Contains("*", origin!);
    }

    [Fact]
    public async Task Proxy_StreamsBinaryAndForwardsRange()
    {
        var payload = Encoding.ASCII.GetBytes("0123456789");
        using var server = new TestServer();
        server.Map("/seg.ts", (req, res) =>
        {
            res.ContentType = "video/MP2T";
            var range = req.Headers["Range"];
            if (!string.IsNullOrEmpty(range))
            {
                res.StatusCode = 206;
                res.Headers["Content-Range"] = "bytes 0-3/10";
                res.ContentLength64 = 4;
                res.OutputStream.Write(payload, 0, 4);
            }
            else
            {
                res.ContentLength64 = payload.Length;
                res.OutputStream.Write(payload, 0, payload.Length);
            }
            res.Close();
        });

        using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
        using var http = new HttpClient();
        using var msg = new HttpRequestMessage(HttpMethod.Get, proxy.Wrap(server.Url("/seg.ts")));
        msg.Headers.TryAddWithoutValidation("Range", "bytes=0-3");
        using var resp = await http.SendAsync(msg);
        var body = await resp.Content.ReadAsByteArrayAsync();

        Assert.Equal(HttpStatusCode.PartialContent, resp.StatusCode);
        Assert.Equal("bytes 0-3/10", resp.Content.Headers.ContentRange?.ToString());
        Assert.Equal(payload[..4], body);
        Assert.Equal("bytes=0-3", server.LastRequestHeaders["Range"]);
    }

    [Fact]
    public void KnownSensitiveHost_MatchesOnlyUpLiveDomains()
    {
        Assert.True(LocalHeaderProxy.IsKnownSensitiveHost("py.upload-ali.com"));
        Assert.True(LocalHeaderProxy.IsKnownSensitiveHost("upload-ali.com"));
        Assert.True(LocalHeaderProxy.IsKnownSensitiveHost("FYQ.XUNNES.COM"));
        Assert.False(LocalHeaderProxy.IsKnownSensitiveHost("evil.com"));
        Assert.False(LocalHeaderProxy.IsKnownSensitiveHost("upload-ali.com.evil.com"));
    }

    [Fact]
    public async Task Proxy_OmitsSensitiveHeaders_WhenPredicateRejectsHost()
    {
        using var server = new TestServer();
        server.Map("/p.m3u8", (req, res) =>
        {
            res.ContentType = "application/vnd.apple.mpegurl";
            Write(res, "#EXTM3U\n#EXTINF:4.0,\nseg.ts\n#EXT-X-ENDLIST\n");
        });

        using var proxy = new LocalHeaderProxy(
            () => new Dictionary<string, string>
            {
                ["Authorization"] = "secret",
                ["fftoken"] = "ff",
                ["playtoken"] = "pt",
                ["FLAVOR"] = "UpLive",
            },
            _ => false);

        using var http = new HttpClient();
        var text = await http.GetStringAsync(proxy.Wrap(server.Url("/p.m3u8")));

        Assert.Contains("#EXTM3U", text);
        Assert.False(server.LastRequestHeaders.ContainsKey("Authorization"));
        Assert.False(server.LastRequestHeaders.ContainsKey("fftoken"));
        Assert.False(server.LastRequestHeaders.ContainsKey("playtoken"));
        Assert.Equal("UpLive", server.LastRequestHeaders["FLAVOR"]);
    }

    private static void Write(HttpListenerResponse res, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        res.ContentLength64 = bytes.Length;
        res.OutputStream.Write(bytes, 0, bytes.Length);
        res.Close();
    }

    private sealed class TestServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Dictionary<string, Action<HttpListenerRequest, HttpListenerResponse>> _routes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Task _loop;

        public TestServer()
        {
            Port = GetFreePort();
            _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        public int Port { get; }
        public Dictionary<string, string> LastRequestHeaders { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

        public string Url(string path) => $"http://127.0.0.1:{Port}{path}";

        public void Map(string path, Action<HttpListenerRequest, HttpListenerResponse> handler) => _routes[path] = handler;

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { break; }

                try
                {
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string key in ctx.Request.Headers) headers[key] = ctx.Request.Headers[key] ?? string.Empty;
                    LastRequestHeaders = headers;

                    var path = ctx.Request.Url?.AbsolutePath ?? string.Empty;
                    if (_routes.TryGetValue(path, out var handler)) handler(ctx.Request, ctx.Response);
                    else { ctx.Response.StatusCode = 404; ctx.Response.Close(); }
                }
                catch
                {
                    try { ctx.Response.Abort(); } catch { }
                }
            }
        }

        private static int GetFreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        public void Dispose()
        {
            try { _cts.Cancel(); } catch { }
            try { _listener.Stop(); } catch { }
            _cts.Dispose();
        }
    }
}
