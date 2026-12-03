using System.Text.Json;
using UpLive.Core.Api;
using UpLive.Core.Identity;

static int Usage()
{
    Console.WriteLine("UpLive.Cli login|channels|play <channelId> [--mac ...] [--ubcode ...] [--brand ...] [--model ...] [--model2 ...] [--chipid ...]");
    return 2;
}

if (args.Length == 0) return Usage();
var cmd = args[0].ToLowerInvariant();
string? Get(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

var identity = new DeviceIdentity
{
    Mac = Get("--mac") ?? "00274578CDB3",
    UbCode = Get("--ubcode") ?? "00000000",
    Brand = Get("--brand") ?? "google",
    Model = Get("--model") ?? "S900",
    Model2 = Get("--model2") ?? "S900",
    ChipId = Get("--chipid") ?? "3c7421d00146464c00003c0000000000",
    DeviceVDate = Get("--devicevdate") ?? "20230111",
};
var ub = Get("--ubcode") ?? identity.UbCode;
using var api = new UpLiveApiClient(identity);
api.SetSession("", "", ub);
var json = new JsonSerializerOptions { WriteIndented = true };

try
{
    switch (cmd)
    {
        case "login":
        {
            var res = await api.LoginAsync();
            Console.WriteLine(JsonSerializer.Serialize(new { res.ReturnCode, res.ReturnTxt, token = res.Token?.Length, hasConfig = res.Config != null, lastError = api.LastErrorCode }, json));
            return 0;
        }
        case "channels":
        {
            var login = await api.LoginAsync();
            if (login.ReturnCode != "99" && login.ReturnCode != "0") { Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt }, json)); return 1; }
            var ch = await api.GetChannelsAsync();
            Console.WriteLine(JsonSerializer.Serialize(new { code = ch.ReturnCode, categories = ch.ReturnLive.Count, names = ch.ReturnLive.Take(10).Select(x => x.Name).ToArray() }, json));
            return 0;
        }
        case "play":
        {
            if (args.Length < 2) return Usage();
            var channelId = args[1];
            var login = await api.LoginAsync();
            if (login.ReturnCode != "99" && login.ReturnCode != "0") { Console.WriteLine(JsonSerializer.Serialize(new { login.ReturnCode, login.ReturnTxt }, json)); return 1; }
            var play = await api.GetPlayUrlAsync(channelId, 0);
            Console.WriteLine(JsonSerializer.Serialize(new { play.ReturnCode, play.ReturnTxt, play.ReturnType, play.ReturnUri, play.ReturnFfToken, play.ReturnPlayToken }, json));
            return string.IsNullOrWhiteSpace(play.ReturnUri) ? 1 : 0;
        }
        default:
            return Usage();
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.ToString());
    return 1;
}