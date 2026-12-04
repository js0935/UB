using System.Security.Cryptography;
using System.Text;

namespace UpLive.Core.Crypto;

public static class Md5Util
{
    public static string Md5(string input)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        var hash = MD5.HashData(bytes);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
            sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}