using System.Text.Json;
using UpLive.Core.Crypto;
using UpLive.Core.Models;

namespace UpLive.Core.Identity;

public static class DeviceIdentityFactory
{
    public static DeviceInfoBean CreateDeviceInfo(DeviceIdentity id, string token = "", string ubCode = "00000000", long? timestampSeconds = null)
    {
        var ts = timestampSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new DeviceInfoBean
        {
            Brand = id.Brand,
            ChipId = id.ChipId,
            ChipId2 = UbEdCryUtils.GetChipId2(id.ChipId),
            CpuApi = id.CpuApi,
            CpuApi2 = id.CpuApi2,
            DeviceFlag = id.DeviceFlag,
            DeviceVDate = id.DeviceVDate,
            Mac = id.Mac,
            Model = id.Model,
            Model2 = id.Model2,
            Serial = UbEdCryUtils.GetSerialMd5(id),
            SunXiInfo = id.SunXiInfo,
            Token = token,
            UbCode = ubCode,
            Time = ts,
            AppLanguage = id.AppLanguage
        };
    }

    public static string BuildEncryptedDeviceInfo(DeviceIdentity id, string token = "", string ubCode = "00000000", long? timestampSeconds = null)
    {
        var bean = CreateDeviceInfo(id, token, ubCode, timestampSeconds);
        var json = JsonSerializer.Serialize(bean);
        return UbEdCryUtils.AesEncrypt(json);
    }
}