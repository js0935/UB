using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace UpLive.Core.Crypto;

/// <summary>
/// Port of com.liveplayer.baselib.api.AESUtils.
/// AES/CBC/PKCS5Padding, key "W@ms7+2HZ34&lt;iZz&gt;", random 16-char IV.
/// </summary>
public static class AesCbcUtils
{
    private const string KeyString = "W@ms7+2HZ34<iZz>";
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    public static ResultBean AesEncryptToResultBean(string plainText)
    {
        try
        {
            using var aes = Aes.Create();
            aes.Key = Encoding.UTF8.GetBytes(KeyString);
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            var iv = GetRandomString(16);
            aes.IV = Encoding.UTF8.GetBytes(iv);
            using var enc = aes.CreateEncryptor();
            var encrypted = enc.TransformFinalBlock(Encoding.UTF8.GetBytes(plainText), 0, Encoding.UTF8.GetByteCount(plainText));
            return new ResultBean { Sign = Convert.ToBase64String(encrypted), Iv = iv };
        }
        catch
        {
            return new ResultBean();
        }
    }

    public static string AesEncryptToJson(string plainText)
    {
        try { return JsonSerializer.Serialize(AesEncryptToResultBean(plainText)); }
        catch { return string.Empty; }
    }

    public static string AesDecrypt(string base64, string iv)
    {
        try
        {
            if (string.IsNullOrEmpty(base64)) return string.Empty;
            using var aes = Aes.Create();
            aes.Key = Encoding.UTF8.GetBytes(KeyString);
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.IV = Encoding.UTF8.GetBytes(iv);
            using var dec = aes.CreateDecryptor();
            var bytes = Convert.FromBase64String(base64);
            var decrypted = dec.TransformFinalBlock(bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch { return string.Empty; }
    }

    public static string GetRandomString(int length)
    {
        var random = Random.Shared;
        var sb = new StringBuilder(length);
        for (var i = 0; i < length; i++)
            sb.Append(Alphabet[random.Next(Alphabet.Length)]);
        return sb.ToString();
    }
}

public sealed class ResultBean
{
    [System.Text.Json.Serialization.JsonPropertyName("sign")]
    public string Sign { get; set; } = string.Empty;

    [System.Text.Json.Serialization.JsonPropertyName("iv")]
    public string Iv { get; set; } = string.Empty;
}