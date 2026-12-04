using System.Net.Http.Headers;
using System.Net.Security;
using System.Text;
using System.Text.Json;
using UpLive.Core.Crypto;
using UpLive.Core.Identity;
using UpLive.Core.Models;

namespace UpLive.Core.Api;

public sealed class UpLiveApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly DeviceIdentity _identity;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private string _token = string.Empty;
    private string _tokenNewBase64 = string.Empty;
    private string _ubCode = "00000000";

    public UpLiveApiClient(DeviceIdentity identity, HttpClient? httpClient = null)
    {
        _identity = identity;
        _http = httpClient ?? CreateDefaultHttp();
    }

    public string LastRawLogin { get; private set; } = string.Empty;
    public string LastRawChannels { get; private set; } = string.Empty;
    public string LastErrorCode { get; private set; } = string.Empty;
    public string LastDebug { get; private set; } = string.Empty;

    public void SetSession(string token, string tokenNewBase64, string ubCode)
    {
        _token = token ?? string.Empty;
        _tokenNewBase64 = tokenNewBase64 ?? string.Empty;
        _ubCode = string.IsNullOrWhiteSpace(ubCode) ? "00000000" : ubCode;
    }

    public async Task<LoginInfoBeanNew> LoginAsync(CancellationToken ct = default)
    {
        Exception? last = null;
        foreach (var baseUrl in UpLiveEndpoints.NewApiUrls.Concat(UpLiveEndpoints.LegacyApiUrls).Distinct())
        {
            var url = Combine(baseUrl, UpLiveEndpoints.LoginPath);
            try
            {
                var actionJson = JsonSerializer.Serialize(new LoginAction(), _json);
                var body = LiveAesUtils.EncryptToBase64(actionJson, LiveAesUtils.SignSalt);
                using var req = BuildPost(url, body);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                LastRawLogin = raw;
                if (string.IsNullOrWhiteSpace(raw)) { last = new InvalidOperationException("empty-login-response"); continue; }
                var decrypted = LiveAesUtils.DecryptFromBase64(raw, LiveAesUtils.SignSalt);
                if (string.IsNullOrWhiteSpace(decrypted)) { last = new InvalidOperationException("empty-login-decrypt"); continue; }
                var parsed = JsonSerializer.Deserialize<LoginInfoBeanNew>(decrypted, _json);
                if (parsed == null) { last = new InvalidOperationException("null-login"); continue; }
                LastErrorCode = parsed.ReturnCode ?? string.Empty;
                // HeadCode.SUCCEED_CODE == "99" (decompiled com.liveplayer.baselib.api.HeadCode)
                if (parsed.ReturnCode == "99" || parsed.ReturnCode == "0")
                {
                    _tokenNewBase64 = LiveAesUtils.EncryptToBase64(parsed.Token ?? string.Empty, LiveAesUtils.SignSalt);
                    var cfgToken = parsed.Config?.ReturnToken;
                    if (!string.IsNullOrEmpty(cfgToken)) _token = cfgToken;
                    return parsed;
                }
                last = new InvalidOperationException($"login-return-code:{parsed.ReturnCode}:{parsed.ReturnTxt}");
            }
            catch (Exception ex) { last = ex; }
        }
        throw last ?? new InvalidOperationException("login-failed");
    }

    public async Task<ChanelListBean> GetChannelsAsync(int g = 0, CancellationToken ct = default)
    {
        Exception? last = null;
        var errs = new List<string>();
        foreach (var baseUrl in UpLiveEndpoints.NewApiUrls.Concat(UpLiveEndpoints.LegacyApiUrls).Distinct())
        {
            var basePath = Combine(baseUrl, UpLiveEndpoints.ChannelListPath);
            var url = g > 0 ? $"{basePath}?g={g}" : basePath;
            try
            {
                using var req = BuildGet(url);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                LastRawChannels = raw;
                if (string.IsNullOrWhiteSpace(raw)) { last = new InvalidOperationException("empty-channel-response"); errs.Add($"{baseUrl}:empty"); continue; }
                if (LooksLikeBlockedHtml(raw))
                {
                    last = new InvalidOperationException($"blocked-html:{resp.StatusCode}:{baseUrl}");
                    errs.Add($"{baseUrl}:blocked:{(int)resp.StatusCode}");
                    continue;
                }
                var decrypted = TryDecrypt(raw);
                var parsed = JsonSerializer.Deserialize<ChanelListBean>(decrypted, _json);
                if (parsed?.ReturnLive?.Count > 0) return parsed;
                if (parsed != null && (parsed.ReturnCode == "99" || parsed.ReturnCode == "0")) return parsed;
                last = new InvalidOperationException($"channel-return-code:{parsed?.ReturnCode}:{parsed?.ReturnTxt}");
                errs.Add($"{baseUrl}:code:{parsed?.ReturnCode}:{parsed?.ReturnTxt}");
            }
            catch (Exception ex) { last = ex; errs.Add($"{baseUrl}:ex:{ex.GetType().Name}"); }
        }
        LastDebug = string.Join(" || ", errs);
        throw new InvalidOperationException($"channel-failed: {LastDebug}", last);
    }

    public async Task<ChannelItemResponse> GetPlayUrlAsync(string channelId, int re = 0, CancellationToken ct = default)
    {
        Exception? last = null;
        foreach (var baseUrl in UpLiveEndpoints.NewApiUrls.Distinct())
        {
            var url = Combine(baseUrl, UpLiveEndpoints.PlayUrlPath);
            try
            {
                var action = new ChannelPlayUrlAction(channelId, re);
                var payload = LiveAesUtils.EncryptToBase64(JsonSerializer.Serialize(action, _json), LiveAesUtils.SignSalt);
                using var req = BuildPost(url, payload);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(raw)) { last = new InvalidOperationException("empty-play-response"); continue; }
                var decrypted = TryDecrypt(raw);
                var parsed = JsonSerializer.Deserialize<ChannelItemResponse>(decrypted, _json);
                if (parsed != null && !string.IsNullOrWhiteSpace(parsed.ReturnUri))
                {
                    parsed.CacheUrlTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    return parsed;
                }
                last = new InvalidOperationException($"play-failed:{parsed?.ReturnCode}:{parsed?.ReturnTxt}");
            }
            catch (Exception ex) { last = ex; }
        }
        throw last ?? new InvalidOperationException("play-url-failed");
    }

    private HttpRequestMessage BuildGet(string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        AddHeaders(req);
        return req;
    }

    private HttpRequestMessage BuildPost(string url, string body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        AddHeaders(req);
        req.Content = new StringContent(body, Encoding.UTF8);
        req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/json; charset=utf-8");
        return req;
    }

    private void AddHeaders(HttpRequestMessage req)
    {
        var deviceInfo = DeviceIdentityFactory.BuildEncryptedDeviceInfo(_identity, _token, _ubCode);
        req.Headers.TryAddWithoutValidation("device_info", deviceInfo);
        if (!string.IsNullOrEmpty(_tokenNewBase64))
            req.Headers.TryAddWithoutValidation("Authorization", _tokenNewBase64);
        req.Headers.TryAddWithoutValidation("FLAVOR", _identity.Flavor);
        req.Headers.TryAddWithoutValidation("VERSION_NAME", _identity.VersionName);
        req.Headers.TryAddWithoutValidation("APPLICATION_ID", _identity.ApplicationId);
        req.Headers.TryAddWithoutValidation("Trace_Id", Guid.NewGuid().ToString());
        req.Headers.TryAddWithoutValidation("IP_API_ENABLE", "1");
    }

    private static string TryDecrypt(string raw)
    {
        try { return LiveAesUtils.DecryptFromBase64(raw, LiveAesUtils.SignSalt); }
        catch { return raw; }
    }

    private static bool LooksLikeBlockedHtml(string raw)
    {
        var s = raw.TrimStart();
        return s.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("<html", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("Website Access Blocked", StringComparison.OrdinalIgnoreCase)
            || raw.Contains("Cloudflare", StringComparison.OrdinalIgnoreCase);
    }

    private static string Combine(string baseUrl, string path) => baseUrl.TrimEnd('/') + "/" + path.TrimStart('/');

    private static readonly HashSet<string> InsecureTlsHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "msg.ying-tencent.com",
        "fyq.xunnes.com",
        "loq.dwupapklink.com",
        "img.ying-dx.com",
        "text.ying-jd.com",
        "msg.ying-jd.com",
    };

    private static HttpClient CreateDefaultHttp()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = false,
            // Some legacy endpoints have expired/untrusted chains. Only those known API
            // hosts are allowed through; missing certs and hostname mismatches still fail.
            ServerCertificateCustomValidationCallback = static (request, cert, chain, errors) =>
            {
                if (errors == SslPolicyErrors.None) return true;
                if ((errors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0) return false;
                if ((errors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0) return false;
                var host = request.RequestUri?.Host ?? string.Empty;
                return InsecureTlsHosts.Contains(host);
            }
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "okhttp/3.12.1");
        return http;
    }

    public void Dispose() => _http.Dispose();
}