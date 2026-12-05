namespace UpLive.Core.Chromecast;

/// <summary>
/// A Google Cast (Chromecast / Google TV / Android TV with Cast) receiver
/// discovered on the local network.
/// </summary>
public sealed class ChromecastDevice
{
    /// <summary>Human friendly name shown to the user (e.g. "客廳電視").</summary>
    public string Name { get; init; } = "Chromecast";

    /// <summary>Receiver model from the mDNS TXT records, when available.</summary>
    public string? Model { get; init; }

    /// <summary>Base HTTPS URI advertised by the device (e.g. https://192.168.1.20).</summary>
    public required Uri DeviceUri { get; init; }

    /// <summary>Cast TLS control port (normally 8009).</summary>
    public int Port { get; init; } = 8009;

    /// <summary>Stable key used to compare/deduplicate receivers.</summary>
    public string Endpoint => $"{DeviceUri}:{Port}";

    public override string ToString() => Name;
}
