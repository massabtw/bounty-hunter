using System.Net;
using System.Net.Sockets;

namespace BountyHunter.Infrastructure.External;

public static class Ipv4HttpHandlerFactory
{
    public static SocketsHttpHandler Create(bool allowAutoRedirect = true, int maxAutomaticRedirections = 5) => new()
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(10),
        AllowAutoRedirect = allowAutoRedirect,
        MaxAutomaticRedirections = maxAutomaticRedirections,
        ConnectCallback = async (context, cancellationToken) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
            var ordered = OrderAddressesPreferringIpv4(addresses);

            Exception? lastException = null;
            foreach (var address in ordered)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };

                try
                {
                    await socket.ConnectAsync(address, context.DnsEndPoint.Port, cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    lastException = ex;
                    socket.Dispose();
                }
            }

            throw lastException ?? new SocketException((int)SocketError.HostNotFound);
        }
    };

    public static IReadOnlyList<IPAddress> OrderAddressesPreferringIpv4(IEnumerable<IPAddress> addresses)
    {
        var list = addresses.ToList();
        var ipv4 = list.Where(a => a.AddressFamily == AddressFamily.InterNetwork);
        var others = list.Where(a => a.AddressFamily != AddressFamily.InterNetwork);
        return ipv4.Concat(others).ToList();
    }
}
