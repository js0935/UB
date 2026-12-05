using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using UpLive.Core.Api;
using UpLive.Core.Chromecast;
using UpLive.Core.Crypto;
using UpLive.Core.Identity;
using UpLive.Core.Models;
using UpLive.Core.Services;

static int Usage()
{
    Console.WriteLine("UpLive.Cli <login|channels|play|selftest|smoke|smokeall|dump|hosts|url|casttest> [channelId|url] [--mac ...] [--ubcode ...] [--brand ...] [--model ...] [--model2 ...] [--chipid ...] [--devicevdate ...] [--limit N] [--max N]");
    return 2;
}

if (args.Length == 0) return Usage();
Console.OutputEncoding = Encoding.UTF8;
var cmd = args[0].ToLowerInvariant();
string? Get(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

var identity = new DeviceIdentity
{
    Mac = Get("--mac") ?? "00274578CDB3",
    UbCode = Get("--ubcode") ?? "00000000",
    Brand = Get("--brand") ?? "google",
    Model = Get("--model") ?? "S900",
    Model2 = Get("--model2") ?? "S900",
    ChipId = Get("--chipid") ?? "3c7421d00146464c00003c0000000000",
    DeviceVDate = Get("--devicevdate") ?? "20230111",
};
var ub = Get("--ubcode") ?? identity.UbCode;
using var api = new UpLiveApiClient(identity);
api.SetSession("", "", ub);
var json = new JsonSerializerOptions { WriteIndented = true };

async Task<LoginInfoBeanResult> LoginAndSetSessionAsync()
{
    var login = await api.LoginAsync();
    if (login.ReturnCode == "99" || login.ReturnCode == "0")
    {
        var tokenNew = LiveAesUtils.EncryptToBase64(login.Token ?? string.Empty, LiveAesUtils.SignSalt);
        api.SetSession(login.Config?.ReturnToken ?? string.Empty, tokenNew, ub);
    }
    return new LoginInfoBeanResult(login.ReturnCode, login.ReturnTxt, login.Token ?? string.Empty, login.Config?.ReturnToken ?? string.Empty);
}

try
{
    switch (cmd)
    {
        case "login":
        {
            var res = await LoginAndSetSessionAsync();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                res.ReturnCode,
                res.ReturnTxt,
                meaning = UpLiveErrorCodes.Describe(res.ReturnCode),
                tokenLength = res.Token.Length,
                hasToken = !string.IsNullOrWhiteSpace(res.ConfigToken),
                deviceAuthError = UpLiveErrorCodes.IsDeviceAuthError(res.ReturnCode),
                lastError = api.LastErrorCode
            }, json));
            return res.ReturnCode is "99" or "0" ? 0 : 1;
        }
        case "channels":
        {
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }
            var ch = await api.GetChannelsAsync();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                code = ch.ReturnCode,
                categories = ch.ReturnLive.Count,
                channels = ch.ReturnLive.Sum(x => x.Channel.Count),
                names = ch.ReturnLive.Select(x => x.DisplayName).ToArray(),
                sample = ch.ReturnLive.SelectMany(x => x.Channel).Take(12).Select(c => new { c.Id, c.DisplayName }).ToArray(),
                all = ch.ReturnLive.SelectMany(x => x.Channel).Select(c => c.DisplayName).ToArray()
            }, json));
            return 0;
        }
        case "play":
        {
            if (args.Length < 2) return Usage();
            var channelId = args[1];
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }
            var play = await api.GetPlayUrlAsync(channelId, 0);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                play.ReturnCode,
                play.ReturnTxt,
                meaning = UpLiveErrorCodes.Describe(play.ReturnCode),
                play.ReturnType,
                play.ReturnUri,
                play.ReturnFfToken,
                play.ReturnPlayToken
            }, json));
            return string.IsNullOrWhiteSpace(play.ReturnUri) ? 1 : 0;
        }
        case "selftest":
        {
            var checks = new List<object>();
            var login = await LoginAndSetSessionAsync();
            checks.Add(new { check = "login", ok = login.ReturnCode is "99" or "0", code = login.ReturnCode, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) });
            if (login.ReturnCode is "99" or "0")
            {
                try
                {
                    var ch = await api.GetChannelsAsync();
                    checks.Add(new { check = "channels", ok = ch.ReturnLive.Count > 0, categories = ch.ReturnLive.Count, channels = ch.ReturnLive.Sum(x => x.Channel.Count) });
                    var first = ch.ReturnLive.SelectMany(x => x.Channel).FirstOrDefault();
                    if (first != null)
                    {
                        try
                        {
                            var p = await api.GetPlayUrlAsync(first.Id, 0);
                            checks.Add(new { check = "play-url", ok = !string.IsNullOrWhiteSpace(p.ReturnUri), code = p.ReturnCode, uri = p.ReturnUri });
                        }
                        catch (Exception ex) { checks.Add(new { check = "play-url", ok = false, error = ex.Message }); }
                    }
                }
                catch (Exception ex) { checks.Add(new { check = "channels", ok = false, error = ex.Message }); }
            }
            Console.WriteLine(JsonSerializer.Serialize(new { identity = new { identity.Mac, identity.Brand, identity.Model, identity.UbCode }, checks }, json));
            return 0;
        }
        case "smoke":
        {
            if (args.Length < 2) return Usage();
            var channelId = args[1];
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }

            var play = await api.GetPlayUrlAsync(channelId, 0);
            if (string.IsNullOrWhiteSpace(play.ReturnUri))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { play.ReturnCode, play.ReturnTxt, meaning = UpLiveErrorCodes.Describe(play.ReturnCode) }, json));
                return 1;
            }

            var tokenNew = LiveAesUtils.EncryptToBase64(login.Token, LiveAesUtils.SignSalt);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37",
                ["FLAVOR"] = identity.Flavor,
                ["VERSION_NAME"] = identity.VersionName,
                ["APPLICATION_ID"] = identity.ApplicationId,
                ["Trace_Id"] = Guid.NewGuid().ToString(),
                ["Authorization"] = tokenNew,
            };
            if (!string.IsNullOrWhiteSpace(play.ReturnFfToken)) headers["fftoken"] = play.ReturnFfToken;
            if (!string.IsNullOrWhiteSpace(play.ReturnPlayToken)) headers["playtoken"] = play.ReturnPlayToken;

            var lanHost = Array.IndexOf(args, "--lan") >= 0 ? LanAddress.Get()?.ToString() : null;
            using var proxy = new LocalHeaderProxy(
                () => headers,
                uri =>
                {
                    var playHost = Uri.TryCreate(play.ReturnUri, UriKind.Absolute, out var pu) ? pu.Host : "";
                    return string.Equals(uri.Host, playHost, StringComparison.OrdinalIgnoreCase) ||
                           LocalHeaderProxy.IsKnownSensitiveHost(uri.Host);
                },
                port: 0,
                bindAddress: lanHost != null ? IPAddress.Any : null,
                publicHost: lanHost);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

            var steps = new List<object>();
            var playlist = await FetchAsync(http, proxy.Wrap(play.ReturnUri));
            var playlistText = Encoding.UTF8.GetString(playlist.Body);
            var playlistOk = playlist.Status == 200 && playlistText.Contains("#EXTM3U");
            steps.Add(new { step = "playlist", status = playlist.Status, contentType = playlist.ContentType, bytes = playlist.Body.Length, ok = playlistOk });

            if (playlistOk && playlistText.Contains("#EXT-X-STREAM-INF"))
            {
                var variantUri = FirstUri(playlistText);
                if (variantUri != null)
                {
                    var variant = await FetchAsync(http, variantUri);
                    var variantText = Encoding.UTF8.GetString(variant.Body);
                    var variantOk = variant.Status == 200 && variantText.Contains("#EXTM3U");
                    steps.Add(new { step = "variant", status = variant.Status, contentType = variant.ContentType, bytes = variant.Body.Length, ok = variantOk });
                    if (variantOk) playlistText = variantText;
                }
            }

            var segmentOk = false;
            var segmentUri = FirstUri(playlistText);
            if (segmentUri != null)
            {
                var segment = await FetchAsync(http, segmentUri);
                segmentOk = segment.Status is 200 or 206 && segment.Body.Length > 0;
                steps.Add(new { step = "segment", status = segment.Status, contentType = segment.ContentType, bytes = segment.Body.Length, ok = segmentOk });
            }
            else
            {
                steps.Add(new { step = "segment", status = 0, error = "no segment URI found", ok = false });
            }

            var ok = playlistOk && segmentOk;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok,
                lanHost,
                proxyPort = proxy.Port,
                wrappedUrl = proxy.Wrap(play.ReturnUri),
                sourceUri = play.ReturnUri,
                play.ReturnType,
                play.ReturnFfToken,
                play.ReturnPlayToken,
                steps
            }, json));
            return ok ? 0 : 1;
        }
        case "url":
        {
            if (args.Length < 2) return Usage();
            var source = args[1];
            using var proxy = new LocalHeaderProxy(() => new Dictionary<string, string>());
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            var pr = await ProbeAsync(http, proxy, source);
            Console.WriteLine(JsonSerializer.Serialize(new { source, ok = pr.Ok, detail = pr.Detail, proxyPort = proxy.Port }, json));
            return pr.Ok ? 0 : 1;
        }
        case "hosts":
        {
            var perCategory = int.TryParse(Get("--limit"), out var lim) ? lim : 4;
            var maxTotal = int.TryParse(Get("--max"), out var max) ? max : 100;
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }
            var list = await api.GetChannelsAsync();
            var sample = new List<ChannelItemResponse>();
            foreach (var cat in list.ReturnLive)
            {
                foreach (var c in cat.Channel.Take(perCategory)) sample.Add(c);
                if (sample.Count >= maxTotal) break;
            }
            sample = sample.Take(maxTotal).ToList();

            var rows = new List<HostRow>();
            foreach (var channel in sample)
            {
                try
                {
                    var p = await api.GetPlayUrlAsync(channel.Id, 0);
                    var ok = Uri.TryCreate(p.ReturnUri, UriKind.Absolute, out var u);
                    rows.Add(new HostRow(channel.Id, channel.DisplayName, ok ? u!.Host : "", ok ? u!.Scheme : "", p.ReturnType, !string.IsNullOrEmpty(p.ReturnFfToken), !string.IsNullOrEmpty(p.ReturnPlayToken), null));
                }
                catch (Exception ex)
                {
                    rows.Add(new HostRow(channel.Id, channel.DisplayName, "", "", -1, false, false, ex.Message));
                }
            }

            var groups = rows.GroupBy(r => r.Host).Select(g => new { host = g.Key, count = g.Count() }).OrderByDescending(g => g.count).ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new { tested = rows.Count, hosts = groups, rows }, json));
            return 0;
        }
        case "dump":
        {
            if (args.Length < 2) return Usage();
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }
            var play = await api.GetPlayUrlAsync(args[1], 0);
            if (string.IsNullOrWhiteSpace(play.ReturnUri))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { play.ReturnCode, play.ReturnTxt, play.ReturnType }, json));
                return 1;
            }
            var tokenNew = LiveAesUtils.EncryptToBase64(login.Token, LiveAesUtils.SignSalt);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37",
                ["FLAVOR"] = identity.Flavor,
                ["VERSION_NAME"] = identity.VersionName,
                ["APPLICATION_ID"] = identity.ApplicationId,
                ["Trace_Id"] = Guid.NewGuid().ToString(),
                ["Authorization"] = tokenNew,
            };
            if (!string.IsNullOrWhiteSpace(play.ReturnFfToken)) headers["fftoken"] = play.ReturnFfToken;
            if (!string.IsNullOrWhiteSpace(play.ReturnPlayToken)) headers["playtoken"] = play.ReturnPlayToken;
            using var proxy = new LocalHeaderProxy(() => headers);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            var top = await FetchAsync(http, proxy.Wrap(play.ReturnUri));
            var topText = Encoding.UTF8.GetString(top.Body);
            var variantText = "";
            if (topText.Contains("#EXT-X-STREAM-INF"))
            {
                var variant = FirstUri(topText);
                if (variant != null)
                {
                    var v = await FetchAsync(http, variant);
                    variantText = Encoding.UTF8.GetString(v.Body);
                }
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                play.ReturnType,
                play.ReturnUri,
                playlist = new { top.Status, top.ContentType, text = Truncate(topText, 1500) },
                variant = string.IsNullOrEmpty(variantText) ? null : new { text = Truncate(variantText, 1500) }
            }, json));
            return 0;
        }
        case "smokeall":
        {
            var perCategory = int.TryParse(Get("--limit"), out var lim) ? lim : 4;
            var maxTotal = int.TryParse(Get("--max"), out var max) ? max : 100;
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }

            var list = await api.GetChannelsAsync();
            var tokenNew = LiveAesUtils.EncryptToBase64(login.Token, LiveAesUtils.SignSalt);
            var baseHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37",
                ["FLAVOR"] = identity.Flavor,
                ["VERSION_NAME"] = identity.VersionName,
                ["APPLICATION_ID"] = identity.ApplicationId,
                ["Trace_Id"] = Guid.NewGuid().ToString(),
                ["Authorization"] = tokenNew,
            };
            var currentFf = "";
            var currentPlay = "";
            var currentHost = "";
            using var proxy = new LocalHeaderProxy(() =>
            {
                var h = new Dictionary<string, string>(baseHeaders, StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(currentFf)) h["fftoken"] = currentFf;
                if (!string.IsNullOrEmpty(currentPlay)) h["playtoken"] = currentPlay;
                return h;
            }, uri => string.Equals(uri.Host, currentHost, StringComparison.OrdinalIgnoreCase) ||
                      LocalHeaderProxy.IsKnownSensitiveHost(uri.Host));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };

            var sample = new List<(string Category, ChannelItemResponse Channel)>();
            foreach (var cat in list.ReturnLive)
            {
                foreach (var c in cat.Channel.Take(perCategory)) sample.Add((cat.DisplayName, c));
                if (sample.Count >= maxTotal) break;
            }
            sample = sample.Take(maxTotal).ToList();

            var results = new List<ProbeRow>();
            var okCount = 0;
            var failCount = 0;
            foreach (var (category, channel) in sample)
            {
                var ok = false;
                string detail;
                try
                {
                    var p = await api.GetPlayUrlAsync(channel.Id, 0);
                    if (string.IsNullOrWhiteSpace(p.ReturnUri))
                    {
                        detail = $"no-url code={p.ReturnCode} type={p.ReturnType}";
                    }
                    else
                    {
                        currentFf = p.ReturnFfToken ?? "";
                        currentPlay = p.ReturnPlayToken ?? "";
                        currentHost = Uri.TryCreate(p.ReturnUri, UriKind.Absolute, out var pu) ? pu.Host : "";
                        var pr = await ProbeAsync(http, proxy, p.ReturnUri);
                        ok = pr.Ok;
                        detail = $"{pr.Detail} type={p.ReturnType}";
                    }
                }
                catch (Exception ex)
                {
                    detail = "error " + ex.Message;
                }

                if (ok) okCount++; else failCount++;
                results.Add(new ProbeRow(category, channel.Id, channel.DisplayName, ok, detail));
            }

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = failCount == 0,
                tested = sample.Count,
                okCount,
                failCount,
                perCategory,
                failures = results.Where(r => !r.Ok).Take(20).ToArray(),
                results
            }, json));
            return failCount == 0 ? 0 : 1;
        }
        case "casttest":
        {
            if (args.Length < 2) return Usage();
            var channelId = args[1];
            var login = await LoginAndSetSessionAsync();
            if (login.ReturnCode is not ("99" or "0"))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt, meaning = UpLiveErrorCodes.Describe(login.ReturnCode) }, json));
                return 1;
            }

            var play = await api.GetPlayUrlAsync(channelId, 0);
            if (string.IsNullOrWhiteSpace(play.ReturnUri))
            {
                Console.WriteLine(JsonSerializer.Serialize(new { play.ReturnCode, play.ReturnTxt, meaning = UpLiveErrorCodes.Describe(play.ReturnCode) }, json));
                return 1;
            }

            var tokenNew = LiveAesUtils.EncryptToBase64(login.Token, LiveAesUtils.SignSalt);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["User-Agent"] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/76.0.3809.132 Safari/537.37",
                ["FLAVOR"] = identity.Flavor,
                ["VERSION_NAME"] = identity.VersionName,
                ["APPLICATION_ID"] = identity.ApplicationId,
                ["Trace_Id"] = Guid.NewGuid().ToString(),
                ["Authorization"] = tokenNew,
            };
            if (!string.IsNullOrWhiteSpace(play.ReturnFfToken)) headers["fftoken"] = play.ReturnFfToken;
            if (!string.IsNullOrWhiteSpace(play.ReturnPlayToken)) headers["playtoken"] = play.ReturnPlayToken;

            var lan = LanAddress.Get();
            if (lan == null)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "no LAN IPv4 address" }, json));
                return 1;
            }

            var logs = new List<string>();
            using var proxy = new LocalHeaderProxy(
                () => headers,
                uri =>
                {
                    var playHost = Uri.TryCreate(play.ReturnUri, UriKind.Absolute, out var pu) ? pu.Host : "";
                    return string.Equals(uri.Host, playHost, StringComparison.OrdinalIgnoreCase) ||
                           LocalHeaderProxy.IsKnownSensitiveHost(uri.Host);
                },
                port: 0,
                bindAddress: IPAddress.Any,
                publicHost: lan.ToString());
            proxy.Log = m => logs.Add("proxy: " + m);

            var (contentType, live) = GuessStream(play.ReturnUri);
            var wrapped = proxy.Wrap(play.ReturnUri);

            var devices = await ChromecastDiscovery.DiscoverAsync(TimeSpan.FromSeconds(8));
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                lan = lan.ToString(),
                sourceUri = play.ReturnUri,
                wrappedUrl = wrapped,
                contentType,
                live,
                devices = devices.Select(d => new { d.Name, d.Endpoint, d.Model }).ToArray()
            }, json));

            var devicePreference = Get("--device");
            var device = devicePreference != null
                ? devices.FirstOrDefault(d => d.Name.Contains(devicePreference, StringComparison.OrdinalIgnoreCase))
                : devices.FirstOrDefault();
            device ??= devices.FirstOrDefault();
            if (device == null)
            {
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = "no cast devices discovered" }, json));
                return 1;
            }

            var controller = new ChromecastController { Log = m => logs.Add("cast: " + m) };
            var castOk = false;
            string? castError = null;
            try
            {
                await controller.PlayAsync(device, wrapped, device.Name, contentType, live);
                await Task.Delay(4000);
                castOk = true;
            }
            catch (Exception ex)
            {
                castError = ex.Message;
                logs.Add("ERROR: " + ex);
            }
            finally
            {
                try { await controller.StopAsync(); } catch { }
                await controller.DisposeAsync();
                await Task.Delay(1000);
            }

            Console.WriteLine(JsonSerializer.Serialize(new
            {
                ok = castOk,
                device = device.Name,
                error = castError,
                proxyPort = proxy.Port,
                logs
            }, json));
            return castOk ? 0 : 1;
        }
        default:
            return Usage();
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.ToString());
    return 1;
}

static async Task<FetchResult> FetchAsync(HttpClient http, string url)
{
    using var r = await http.GetAsync(url);
    var body = await r.Content.ReadAsByteArrayAsync();
    return new FetchResult((int)r.StatusCode, r.Content.Headers.ContentType?.ToString() ?? string.Empty, body, url);
}

static async Task<FetchResult> FetchPlaylistAsync(HttpClient http, string url)
{
    var first = await FetchAsync(http, url);
    if (first.Status == 200 && Encoding.UTF8.GetString(first.Body).Contains("#EXTM3U")) return first;
    // Live CDNs occasionally return a transient JSON error with HTTP 200; retry once.
    await Task.Delay(500);
    return await FetchAsync(http, url);
}

static async Task<ProbeResult> ProbeAsync(HttpClient http, LocalHeaderProxy proxy, string sourceUrl)
{
    var playlist = await FetchPlaylistAsync(http, proxy.Wrap(sourceUrl));
    var text = Encoding.UTF8.GetString(playlist.Body);
    if (playlist.Status != 200 || !text.Contains("#EXTM3U"))
        return new ProbeResult(false, $"playlist {playlist.Status} {playlist.ContentType} {playlist.Body.Length}b: {Truncate(text.Replace('\n', ' '), 120)}");

    if (text.Contains("#EXT-X-STREAM-INF"))
    {
        var variant = FirstUri(text);
        if (variant == null) return new ProbeResult(false, "master without variant");
        var vr = await FetchPlaylistAsync(http, variant);
        text = Encoding.UTF8.GetString(vr.Body);
        if (vr.Status != 200 || !text.Contains("#EXTM3U"))
            return new ProbeResult(false, $"variant {vr.Status} {vr.ContentType}");
    }

    var segment = FirstUri(text);
    if (segment == null) return new ProbeResult(false, $"no segment uri: {Truncate(text.Replace('\n', ' '), 120)}");
    using var req = new HttpRequestMessage(HttpMethod.Get, segment);
    req.Headers.TryAddWithoutValidation("Range", "bytes=0-65535");
    using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
    var status = (int)resp.StatusCode;
    await using var rs = await resp.Content.ReadAsStreamAsync();
    var buf = new byte[65536];
    var read = await rs.ReadAsync(buf);
    return new ProbeResult(status is 200 or 206 && read > 0, $"segment {status} {resp.Content.Headers.ContentType} read={read}");
}

static (string ContentType, bool Live) GuessStream(string url)
{
    var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;
    return Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".m3u8" => ("application/x-mpegURL", true),
        ".mpd" => ("application/dash+xml", true),
        ".mp4" or ".m4v" => ("video/mp4", false),
        ".webm" => ("video/webm", false),
        ".mp3" => ("audio/mpeg", false),
        ".aac" => ("audio/aac", false),
        ".ts" => ("video/mp2t", true),
        _ => ("application/x-mpegURL", true),
    };
}

static string? FirstUri(string playlist)
{
    foreach (var raw in playlist.Replace("\r\n", "\n").Split('\n'))
    {
        var l = raw.Trim();
        if (l.Length == 0 || l.StartsWith('#')) continue;
        return l;
    }
    return null;
}

static string Truncate(string value, int max) =>
    value.Length <= max ? value : value[..max] + "...";

internal sealed record LoginInfoBeanResult(string ReturnCode, string ReturnTxt, string Token, string ConfigToken);

internal sealed record FetchResult(int Status, string ContentType, byte[] Body, string Url);

internal sealed record ProbeResult(bool Ok, string Detail);

internal sealed record ProbeRow(string Category, string Id, string Name, bool Ok, string Detail);

internal sealed record HostRow(string Id, string Name, string Host, string Scheme, int Type, bool HasFf, bool HasPlay, string? Error);