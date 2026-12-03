using System.Security.Cryptography;
using System.Text;

namespace UpLive.Core.Crypto;

/// <summary>
/// Port of com.liveplayer.baselib.api.LiveAESUtils.
/// AES/ECB/PKCS5Padding with custom 16-byte key derivation from salt.
/// </summary>
public static class LiveAesUtils
{
    public const string SignSalt = "*&^%google$#";

    public static byte[] EncryptBytes(byte[] data, byte[] keyMaterial)
    {
        using var aes = Aes.Create();
        aes.Key = GenerateKey(keyMaterial);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7; // PKCS5Padding equivalent for AES block size
        using var enc = aes.CreateEncryptor();
        return enc.TransformFinalBlock(data, 0, data.Length);
    }

    public static byte[] DecryptBytes(byte[] data, byte[] keyMaterial)
    {
        using var aes = Aes.Create();
        aes.Key = GenerateKey(keyMaterial);
        aes.Mode = CipherMode.ECB;
        aes.Padding = PaddingMode.PKCS7;
        using var dec = aes.CreateDecryptor();
        return dec.TransformFinalBlock(data, 0, data.Length);
    }

    public static string EncryptToBase64(string plainText, string salt = SignSalt)
    {
        var encrypted = EncryptBytes(Encoding.UTF8.GetBytes(plainText), Encoding.UTF8.GetBytes(salt));
        return Convert.ToBase64String(encrypted); // Base64.NO_WRAP equivalent
    }

    public static string DecryptFromBase64(string base64, string salt = SignSalt)
    {
        if (string.IsNullOrEmpty(base64)) return string.Empty;
        var bytes = Convert.FromBase64String(base64);
        var decrypted = DecryptBytes(bytes, Encoding.UTF8.GetBytes(salt));
        return Encoding.UTF8.GetString(decrypted);
    }

    private static byte[] GenerateKey(byte[] keyMaterial)
    {
        var key = new byte[16];
        Array.Copy(keyMaterial, 0, key, 0, Math.Min(keyMaterial.Length, 16));
        var i = 16;
        while (i < keyMaterial.Length)
        {
            var j = 0;
            while (j < 16 && i < keyMaterial.Length)
            {
                key[j] = (byte)(key[j] ^ keyMaterial[i]);
                j++;
                i++;
            }
        }
        return key;
    }
}