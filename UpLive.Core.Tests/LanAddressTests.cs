using System.Net;
using System.Net.Sockets;
using UpLive.Core.Services;

namespace UpLive.Core.Tests;

public sealed class LanAddressTests
{
    [Fact]
    public void Get_ReturnsReachableIpv4OrNull()
    {
        var address = LanAddress.Get();

        // No network adapters at all is acceptable (e.g. CI without networking).
        if (address == null) return;

        Assert.Equal(AddressFamily.InterNetwork, address.AddressFamily);
        Assert.False(IPAddress.IsLoopback(address));
        Assert.False(address.ToString().StartsWith("169.254.", StringComparison.Ordinal));

        // Virtual adapters such as Hyper-V's 172.x default switch must not be preferred
        // when a physical LAN adapter exists. We only assert the shape here; the choice
        // itself depends on the machine's live network configuration.
        Assert.True(
            address.ToString().StartsWith("10.", StringComparison.Ordinal) ||
            address.ToString().StartsWith("172.", StringComparison.Ordinal) ||
            address.ToString().StartsWith("192.168.", StringComparison.Ordinal));
    }
}
