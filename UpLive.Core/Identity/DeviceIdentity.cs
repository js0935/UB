namespace UpLive.Core.Identity;

public sealed class DeviceIdentity
{
    public string Brand { get; init; } = "google";
    public string Model { get; init; } = "S900";
    public string Model2 { get; init; } = "S900";
    public string DeviceFlag { get; init; } = "0";
    public string Mac { get; init; } = "00274578CDB3";
    public string UbCode { get; init; } = "00000000";
    public string ChipId { get; init; } = "3c7421d00146464c00003c0000000000";
    public string SunXiInfo { get; init; } = "[sunxi_platform : sun50iw9, sunxi_secure : normal, sunxi_serial : 3c7421d00146464c00003c0000000000, sunxi_chiptype : 00002000, sunxi_batchno : 0x2, null]";
    public string DeviceVDate { get; init; } = "20230111";
    public string CpuApi { get; init; } = "armeabi-v7a";
    public string CpuApi2 { get; init; } = "armeabi";
    public int AppLanguage { get; init; } = 0;
    public string Flavor { get; init; } = "UpLive";
    public string VersionName { get; init; } = "3.5.7";
    public string ApplicationId { get; init; } = "com.ubdata.hdtv";
}