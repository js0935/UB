using System.Text.Json.Serialization;

namespace UpLive.Core.Models;

/// <summary>Port of com.liveplayer.tv.main.bean.DeviceInfoBean.</summary>
public sealed class DeviceInfoBean
{
    [JsonPropertyName("brand")] public string Brand { get; set; } = string.Empty;
    [JsonPropertyName("chip_id")] public string ChipId { get; set; } = string.Empty;
    [JsonPropertyName("chip_id2")] public string ChipId2 { get; set; } = string.Empty;
    [JsonPropertyName("cpu_api")] public string CpuApi { get; set; } = string.Empty;
    [JsonPropertyName("cpu_api2")] public string CpuApi2 { get; set; } = string.Empty;
    [JsonPropertyName("device_flag")] public string DeviceFlag { get; set; } = string.Empty;
    [JsonPropertyName("device_v_date")] public string DeviceVDate { get; set; } = string.Empty;
    [JsonPropertyName("mac")] public string Mac { get; set; } = string.Empty;
    [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
    [JsonPropertyName("model2")] public string Model2 { get; set; } = string.Empty;
    [JsonPropertyName("serial")] public string Serial { get; set; } = string.Empty;
    [JsonPropertyName("sun_xi_info")] public string SunXiInfo { get; set; } = string.Empty;
    [JsonPropertyName("token")] public string Token { get; set; } = string.Empty;
    [JsonPropertyName("ubcode")] public string UbCode { get; set; } = string.Empty;
    [JsonPropertyName("time")] public long Time { get; set; }
    [JsonPropertyName("app_laguage")] public int AppLanguage { get; set; }
}