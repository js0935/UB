using System.Text.Json;
using UpLive.Core.Identity;

namespace UpLive.Core.Crypto;

/// <summary>
/// Port of com.liveplayer.baselib.api.UBEDCryUtils.
/// Builds device serial and encrypts/decrypts device_info payload.
/// </summary>
public static class UbEdCryUtils
{
    private static readonly Dictionary<string, int> IndexMap = BuildIndexMap();

    public static string GetSerialMd5(DeviceIdentity id)
    {
        try
        {
            var inner = id.Brand + Md5Util.Md5(id.Mac) + id.Model + Md5Util.Md5("Gooooogle") + "201306@202106>";
            return Md5Util.Md5(Md5Util.Md5(inner) + "Ub");
        }
        catch { return string.Empty; }
    }

    public static string GetChipId2(string chipId)
    {
        return Md5Util.Md5(Md5Util.Md5($"LIVE@{Md5Util.Md5(chipId)}@usLOFJ88#9901"));
    }

    public static string AesEncrypt(string plainText)
    {
        var result = AesCbcUtils.AesEncryptToResultBean(plainText);
        var sub = SubEncryptStr(12, SubEncryptStr(5, result.Sign, result.Iv), result.Iv);
        var idxChar = sub.Substring(sub.Length - 5 - 1, 1);
        var prefixLen = IndexMap.TryGetValue(idxChar, out var n) ? n : 10;
        var randomPrefix = AesCbcUtils.GetRandomString(prefixLen);
        result.Sign = randomPrefix + sub;
        return JsonSerializer.Serialize(result);
    }

    public static string AesDecrypt(string encryptedSign, string iv)
    {
        var idxChar = encryptedSign.Substring(encryptedSign.Length - 5 - 1, 1);
        var prefixLen = IndexMap.TryGetValue(idxChar, out var n) ? n : 10;
        var withoutPrefix = encryptedSign.Substring(prefixLen);
        var step1 = SubDecryptStr(12, withoutPrefix, iv);
        var step2 = SubDecryptStr(5, step1, iv);
        return AesCbcUtils.AesDecrypt(step2, iv);
    }

    private static string SubEncryptStr(int i, string str, string iv)
    {
        int n;
        try { n = int.Parse(iv.Substring(i, 1)); }
        catch { n = 0; }
        if (n == 0) n = 10;
        var random = AesCbcUtils.GetRandomString(n);
        return str.Insert(n, random);
    }

    private static string SubDecryptStr(int i, string str, string iv)
    {
        int n;
        try { n = int.Parse(iv.Substring(i, 1)); }
        catch { n = 0; }
        if (n == 0) n = 10;
        return str.Substring(0, n) + str.Substring(n * 2);
    }

    private static Dictionary<string, int> BuildIndexMap()
    {
        var map = new Dictionary<string, int>();
        // Matches decompiled UBEDCryUtils static initializer
        map["0"] = 10; map["1"] = 11; map["2"] = 12; map["3"] = 13; map["4"] = 14;
        map["5"] = 15; map["6"] = 16; map["7"] = 17; map["8"] = 18; map["9"] = 19;
        map["a"] = 10; map["b"] = 11; map["c"] = 12; map["d"] = 13; map["e"] = 14;
        map["f"] = 15; map["g"] = 16; map["h"] = 17; map["i"] = 18; map["j"] = 19;
        map["k"] = 20; map["l"] = 21; map["m"] = 22; map["n"] = 23; map["o"] = 24;
        map["p"] = 25; map["q"] = 26; map["r"] = 27; map["s"] = 28; map["t"] = 29;
        map["u"] = 30; map["v"] = 31; map["w"] = 32; map["x"] = 33; map["y"] = 34;
        map["z"] = 35; map["A"] = 36; map["B"] = 37; map["C"] = 38; map["D"] = 39;
        map["E"] = 40; map["F"] = 41; map["G"] = 42; map["H"] = 43; map["I"] = 44;
        map["J"] = 45; map["K"] = 46; map["L"] = 47; map["M"] = 48; map["N"] = 49;
        map["O"] = 50; map["P"] = 51; map["Q"] = 52; map["R"] = 53; map["S"] = 54;
        map["T"] = 55; map["U"] = 56; map["V"] = 57; map["W"] = 58; map["X"] = 59;
        map["Y"] = 60; map["Z"] = 61; map["*"] = 62; map["/"] = 63;
        return map;
    }
}