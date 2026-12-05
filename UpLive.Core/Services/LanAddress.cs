using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace UpLive.Core.Services;

/// <summary>
/// Resolves the machine's primary LAN IPv4 address so that a device on the same
/// network (e.g. a Chromecast) can reach the local streaming proxy.
///
/// The naive "first non-loopback IPv4" approach is unreliable on machines with
/// Hyper-V / VMware / WSL / VPN adapters: those virtual interfaces often sort
/// before the real LAN NIC, which makes the cast device try to fetch from an
/// address it cannot route to. This resolver instead prefers the interface the
/// operating system would actually use for outbound traffic.
/// </summary>
public static class LanAddress
{
    private static readonly string[] VirtualAdapterKeywords =
    [
        "hyper-v", "vethernet", "vmware", "virtualbox", "vbox", "virtual",
        "wsl", "docker", "vpn", "tap-", "tap adapter", "tun", "tailscale",
        "wireguard", "zerotier", "npcap", "hamachi", "loopback", "pseudo",
        "bluetooth",
    ];

    /// <summary>
    /// Returns the most likely LAN-reachable IPv4 address, or <c>null</c> when no
    /// network adapter is available.
    /// </summary>
    public static IPAddress? Get()
    {
        try
        {
            var candidates = new List<Candidate>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var props = ni.GetIPProperties();
                var hasGateway = props.GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !g.Address.Equals(IPAddress.Any));

                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ua.Address)) continue;
                    var s = ua.Address.ToString();
                    if (s.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                    candidates.Add(new Candidate(ua.Address, ni, hasGateway, IsVirtual(ni)));
                }
            }

            if (candidates.Count == 0) return null;

            // 1) Ask the OS which source address it would use to reach the internet.
            //    This naturally ignores idle Hyper-V/virtual switches.
            var routed = GetOutboundAddress();
            if (routed != null)
            {
                foreach (var candidate in candidates)
                {
                    if (candidate.Address.Equals(routed) && !candidate.IsVirtual)
                        return candidate.Address;
                }
            }

            // 2) Prefer a physical Ethernet/Wi-Fi adapter that owns a default gateway.
            var physical = candidates
                .Where(c => !c.IsVirtual && c.HasGateway && IsPhysical(c.Interface))
                .ToList();
            if (physical.Count > 0) return physical[0].Address;

            // 3) Any non-virtual adapter with a gateway.
            var withGateway = candidates.Where(c => !c.IsVirtual && c.HasGateway).ToList();
            if (withGateway.Count > 0) return withGateway[0].Address;

            // 4) Any non-virtual adapter.
            var nonVirtual = candidates.Where(c => !c.IsVirtual).ToList();
            if (nonVirtual.Count > 0) return nonVirtual[0].Address;

            return candidates[0].Address;
        }
        catch
        {
            return null;
        }
    }

    private static IPAddress? GetOutboundAddress()
    {
        try
        {
            // A UDP connect does not send packets; it only asks the IP stack which
            // local address would be used for this destination.
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(new IPEndPoint(IPAddress.Parse("8.8.8.8"), 65530));
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsPhysical(NetworkInterface ni) =>
        ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.Wireless80211;

    private static bool IsVirtual(NetworkInterface ni)
    {
        var text = (ni.Name + " " + ni.Description).ToLowerInvariant();
        return VirtualAdapterKeywords.Any(text.Contains);
    }

    private readonly record struct Candidate(
        IPAddress Address,
        NetworkInterface Interface,
        bool HasGateway,
        bool IsVirtual);
}
