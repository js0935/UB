using System.IO;
using System.Text.Json;
using UpLive.Core.Identity;

namespace UpLive.App.Services;

public sealed class AppSettings
{
    public DeviceIdentity Identity { get; set; } = new();
    public string UbCode { get; set; } = "00000000";
    public string LastToken { get; set; } = string.Empty;
    public string LastTokenNewBase64 { get; set; } = string.Empty;
    public int Volume { get; set; } = 100;
    public bool IsMuted { get; set; }

    public static string PathOnDisk => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UpLive.Win", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(PathOnDisk))
            {
                var json = File.ReadAllText(PathOnDisk);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        var dir = System.IO.Path.GetDirectoryName(PathOnDisk)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public string PathForDisplay() => PathOnDisk;
}