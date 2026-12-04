namespace UpLive.Core.Api;

/// <summary>
/// User-facing decoding of device/auth return codes observed in
/// com.liveplayer.baselib.api.AppException and HeadCode.
/// </summary>
public static class UpLiveErrorCodes
{
    public static string Describe(string? code)
    {
        var raw = (code ?? string.Empty).Trim();
        if (raw.Length == 0) return "未知錯誤";
        var numeric = raw.Length >= 3 ? raw[..3] : raw;
        if (!int.TryParse(numeric, out var n)) return $"錯誤 {raw}";

        return n switch
        {
            99 or 0 => "正常",
            3 => "裝置驗證失敗（003）",
            8 => "裝置已被列入黑名單（008）",
            9 => "裝置未加入白名單（009）",
            80 => "MAC 為空（080）",
            81 => "裝置黑名單（081）",
            90 => "裝置政策停用（090）",
            91 => "裝置註冊停用（091）",
            92 => "地區限制（092）",
            93 => "第三方裝置限制（093）",
            94 => "機型限制（094）",
            95 => "品牌限制（095）",
            96 => "裝置資訊不完整（096）",
            403 => "IP 黑名單（403）",
            _ => $"錯誤 {raw}"
        };
    }

    public static bool IsDeviceAuthError(string? code)
    {
        var raw = (code ?? string.Empty).Trim();
        var numeric = raw.Length >= 3 ? raw[..3] : raw;
        return int.TryParse(numeric, out var n) && n is 8 or 9 or 80 or 81 or 90 or 91 or 92 or 93 or 94 or 95 or 96;
    }
}
