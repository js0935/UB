using System.Text.Json.Serialization;

namespace UpLive.Core.Models;

public sealed class LoginAction
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("user")] public string? User { get; set; }
}

public sealed class LoginInfoBeanNew
{
    [JsonPropertyName("return_code")] public string ReturnCode { get; set; } = string.Empty;
    [JsonPropertyName("return_txt")] public string ReturnTxt { get; set; } = string.Empty;
    [JsonPropertyName("token")] public string Token { get; set; } = string.Empty;
    [JsonPropertyName("replay")] public string Replay { get; set; } = string.Empty;
    [JsonPropertyName("config")] public LoginInfoBean? Config { get; set; }
}

public sealed class LoginInfoBean
{
    [JsonPropertyName("return_qr")] public string ReturnQr { get; set; } = string.Empty;
    [JsonPropertyName("return_qr2")] public string ReturnQr2 { get; set; } = string.Empty;
    [JsonPropertyName("return_qr3")] public string ReturnQr3 { get; set; } = string.Empty;
    [JsonPropertyName("return_ip")] public string ReturnIp { get; set; } = string.Empty;
    [JsonPropertyName("return_ipc")] public string ReturnIpc { get; set; } = string.Empty;
    [JsonPropertyName("return_httime")] public int ReturnHttime { get; set; }
    [JsonPropertyName("isShowDNS")] public int IsShowDns { get; set; }
    [JsonPropertyName("return_iflytek")] public int ReturnIflytek { get; set; }
    [JsonPropertyName("return_token")] public string ReturnToken { get; set; } = string.Empty;
}

public sealed class ChannelPlayUrlAction
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("re")] public int Re { get; set; }
    public ChannelPlayUrlAction() { }
    public ChannelPlayUrlAction(string id, int re) { Id = id; Re = re; }
}

public sealed class ChanelListBean
{
    [JsonPropertyName("return_code")] public string ReturnCode { get; set; } = string.Empty;
    [JsonPropertyName("return_txt")] public string ReturnTxt { get; set; } = string.Empty;
    [JsonPropertyName("return_live")] public List<ChannelItemResponse> ReturnLive { get; set; } = new();
}

public sealed class ChannelItemResponse
{
    [JsonPropertyName("id")] [JsonConverter(typeof(FlexibleStringConverter))] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("cid")] [JsonConverter(typeof(FlexibleStringConverter))] public string Cid { get; set; } = string.Empty;
    [JsonPropertyName("lid")] [JsonConverter(typeof(FlexibleStringConverter))] public string Lid { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("name_en")] public string NameEn { get; set; } = string.Empty;
    [JsonPropertyName("logo")] public string Logo { get; set; } = string.Empty;
    [JsonPropertyName("channel")] public List<ChannelItemResponse> Channel { get; set; } = new();
    [JsonPropertyName("return_code")] [JsonConverter(typeof(FlexibleStringConverter))] public string ReturnCode { get; set; } = string.Empty;
    [JsonPropertyName("return_txt")] public string ReturnTxt { get; set; } = string.Empty;
    [JsonPropertyName("return_type")] [JsonConverter(typeof(FlexibleIntConverter))] public int ReturnType { get; set; }
    [JsonPropertyName("return_restartplay")] [JsonConverter(typeof(FlexibleIntConverter))] public int ReturnRestartPlay { get; set; }
    [JsonPropertyName("return_restarttime")] [JsonConverter(typeof(FlexibleLongConverter))] public long ReturnRestartTime { get; set; }
    [JsonPropertyName("return_uri")] public string ReturnUri { get; set; } = string.Empty;
    [JsonPropertyName("return_fftoken")] public string ReturnFfToken { get; set; } = string.Empty;
    [JsonPropertyName("return_playtoken")] public string ReturnPlayToken { get; set; } = string.Empty;
    [JsonPropertyName("return_res")] public string ReturnRes { get; set; } = string.Empty;
    [JsonPropertyName("isCollect")] [JsonConverter(typeof(FlexibleIntConverter))] public int IsCollect { get; set; }
    [JsonPropertyName("res")] [JsonConverter(typeof(FlexibleIntConverter))] public int Res { get; set; }
    [JsonPropertyName("play_count")] [JsonConverter(typeof(FlexibleIntConverter))] public int PlayCount { get; set; }

    [JsonIgnore] public long CacheUrlTime { get; set; }
    [JsonIgnore] public string PlayUrl { get; set; } = string.Empty;
    [JsonIgnore] public int ReplayNumber { get; set; }

    /// <summary>Best available label for list display (title → name → id).</summary>
    [JsonIgnore]
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Title) ? Title :
        !string.IsNullOrWhiteSpace(Name) ? Name :
        !string.IsNullOrWhiteSpace(NameEn) ? NameEn : Id;
}

public sealed class ResultBeanEnvelope
{
    [JsonPropertyName("code")] public int Code { get; set; }
    [JsonPropertyName("data")] public object? Data { get; set; }
}