using UpLive.Core.Crypto;
using UpLive.Core.Identity;

namespace UpLive.Core.Tests;

public class CryptoTests
{
    [Fact]
    public void LiveAes_RoundTrip()
    {
        var plain = "{\"name\":null,\"user\":null}";
        var enc = LiveAesUtils.EncryptToBase64(plain, LiveAesUtils.SignSalt);
        var dec = LiveAesUtils.DecryptFromBase64(enc, LiveAesUtils.SignSalt);
        Assert.Equal(plain, dec);
    }

    [Fact]
    public void Md5_Known()
    {
        Assert.Equal("098f6bcd4621d373cade4e832627b4f6", Md5Util.Md5("test"));
    }

    [Fact]
    public void SerialMd5_IsStable()
    {
        var id = new DeviceIdentity { Brand = "google", Model = "S900", Mac = "00274578CDB3" };
        var s1 = UbEdCryUtils.GetSerialMd5(id);
        var s2 = UbEdCryUtils.GetSerialMd5(id);
        Assert.Equal(s1, s2);
        Assert.Equal(32, s1.Length);
    }

    [Fact]
    public void ChipId2_IsStable()
    {
        var c = UbEdCryUtils.GetChipId2("3c7421d00146464c00003c0000000000");
        Assert.Equal(32, c.Length);
    }

    [Fact]
    public void AesCbc_RoundTrip()
    {
        var plain = "{\"brand\":\"google\",\"model\":\"S900\"}";
        var bean = AesCbcUtils.AesEncryptToResultBean(plain);
        Assert.False(string.IsNullOrEmpty(bean.Sign));
        Assert.Equal(16, bean.Iv.Length);
        var dec = AesCbcUtils.AesDecrypt(bean.Sign, bean.Iv);
        Assert.Equal(plain, dec);
    }

    [Fact]
    public void UbEdCry_RoundTrip()
    {
        var plain = "{\"mac\":\"00274578CDB3\",\"brand\":\"google\"}";
        var encrypted = UbEdCryUtils.AesEncrypt(plain);
        Assert.Contains("\"sign\"", encrypted);
        Assert.Contains("\"iv\"", encrypted);
        // decrypt: parse sign/iv
        var doc = System.Text.Json.JsonDocument.Parse(encrypted);
        var sign = doc.RootElement.GetProperty("sign").GetString()!;
        var iv = doc.RootElement.GetProperty("iv").GetString()!;
        var dec = UbEdCryUtils.AesDecrypt(sign, iv);
        Assert.Equal(plain, dec);
    }
}