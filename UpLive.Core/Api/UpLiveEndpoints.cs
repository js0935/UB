namespace UpLive.Core.Api;

public static class UpLiveEndpoints
{
    // From arrays.xml APKTOOL_DUPLICATE_array_0x7f030001 (API_URL_LIST_NEW)
    public static readonly string[] NewApiUrls =
    [
        "https://msg.ying-tencent.com",
        "https://fyq.xunnes.com",
        "https://loq.dwupapklink.com"
    ];

    // From arrays.xml arg (API_URL_LIST / legacy)
    public static readonly string[] LegacyApiUrls =
    [
        "https://msg.ying-tencent.com",
        "https://img.ying-dx.com"
    ];

    public static readonly string[] LoginApiUrls =
    [
        "https://text.ying-jd.com",
        "https://msg.ying-jd.com"
    ];

    // R.string.APKTOOL_DUPLICATE_string_0x7f110004
    public const string LoginPath = "auth/login_n";
    // R.string.arg
    public const string ChannelListPath = "live/channel";
    // R.string.APKTOOL_DUPLICATE_string_0x7f110001
    public const string PlayUrlPath = "live/url";
}