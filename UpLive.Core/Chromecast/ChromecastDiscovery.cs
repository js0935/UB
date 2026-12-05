using Sharpcaster;

namespace UpLive.Core.Chromecast;

/// <summary>
/// Discovers Google Cast receivers on the local network using mDNS
/// (<c>_googlecast._tcp.local</c>) through SharpCaster's <see cref="ChromecastLocator"/>.
/// </summary>
public static class ChromecastDiscovery
{
    /// <summary>
    /// Performs a progressive mDNS scan (quick → medium → full) and returns the
    /// receivers found. The scan stops early as soon as any device is found.
    /// </summary>
    public static async Task<IReadOnlyList<ChromecastDevice>> DiscoverAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var quick = TimeSpan.FromMilliseconds(Math.Min(1000, timeout.TotalMilliseconds));
        var medium = TimeSpan.FromMilliseconds(Math.Min(2000, timeout.TotalMilliseconds));

        using var locator = new ChromecastLocator();
        var receivers = await locator.FindReceiversAsync(quick, medium, timeout).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();

        return receivers
            .Select(r => new ChromecastDevice
            {
                Name = string.IsNullOrWhiteSpace(r.Name) ? "Chromecast" : r.Name,
                Model = r.Model,
                DeviceUri = r.DeviceUri,
                Port = r.Port > 0 ? r.Port : 8009,
            })
            .GroupBy(d => d.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(d => d.Name, StringComparer.CurrentCulture)
            .ToList();
    }
}
