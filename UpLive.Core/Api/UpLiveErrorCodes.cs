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
        if (raw.Length == 0) return "Unknown error";
        var numeric = raw.Length >= 3 ? raw[..3] : raw;
        if (!int.TryParse(numeric, out var n)) return $"Error {raw}";

        return n switch
        {
            99 or 0 => "OK",
            3 => "Device auth failed (003)",
            8 => "Device blacklist (008)",
            9 => "Device not whitelisted (009)",
            80 => "Empty MAC (080)",
            81 => "Device blacklist (081)",
            90 => "Device policy disabled (090)",
            91 => "Device registration disabled (091)",
            92 => "Region blocked (092)",
            93 => "Third-party device blocked (093)",
            94 => "Model blocked (094)",
            95 => "Brand blocked (095)",
            96 => "Incomplete device info (096)",
            403 => "IP blacklist (403)",
            _ => $"Error {raw}"
        };
    }

    public static bool IsDeviceAuthError(string? code)
    {
        var raw = (code ?? string.Empty).Trim();
        var numeric = raw.Length >= 3 ? raw[..3] : raw;
        return int.TryParse(numeric, out var n) && n is 8 or 9 or 80 or 81 or 90 or 91 or 92 or 93 or 94 or 95 or 96;
    }
}