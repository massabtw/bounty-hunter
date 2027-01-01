using System.Net;
using System.Net.Sockets;
using BountyHunter.Infrastructure.External;

namespace BountyHunter.Tests;

public sealed class Ipv4HttpHandlerFactoryTests
{
    [Fact]
    public void OrderAddressesPreferringIpv4_PlacesIpv4BeforeIpv6()
    {
        var ipv6 = IPAddress.Parse("2001:67c:4e8:f004::9");
        var ipv4First = IPAddress.Parse("149.154.167.220");
        var ipv4Second = IPAddress.Parse("149.154.167.221");

        var ordered = Ipv4HttpHandlerFactory.OrderAddressesPreferringIpv4([ipv6, ipv4First, ipv4Second]);

        Assert.Equal(3, ordered.Count);
        Assert.Equal(AddressFamily.InterNetwork, ordered[0].AddressFamily);
        Assert.Equal(ipv4First, ordered[0]);
        Assert.Equal(ipv4Second, ordered[1]);
        Assert.Equal(ipv6, ordered[2]);
    }

    [Fact]
    public void OrderAddressesPreferringIpv4_FallsBackToIpv6WhenNoIpv4Exists()
    {
        var ipv6 = IPAddress.Parse("2001:db8::1");

        var ordered = Ipv4HttpHandlerFactory.OrderAddressesPreferringIpv4([ipv6]);

        Assert.Single(ordered);
        Assert.Equal(ipv6, ordered[0]);
    }
}
