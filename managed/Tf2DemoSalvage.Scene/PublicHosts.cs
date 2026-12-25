using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Tf2DemoSalvage.Scene;

/// <summary>Connections to public addresses only, for a host a demo names (B894).</summary>
/// <remarks>
/// **A demo is a stranger's file and its `sv_downloadurl` chooses a host**, so opening one must not make this machine call its
/// own services, its router or another machine on its network. The check is on the address connected to, not on the name, so a
/// name that resolves there and a redirect that leads there are refused alike: every connection is made here.
/// </remarks>
public static class PublicHosts
{
    /// <summary>Every IPv4 range that is not a public host: IANA's special-purpose registry, multicast and reserved.</summary>
    private static readonly IPNetwork[] Refused4 =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.0.2.0/24"),
        IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),
        IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"),
        IPNetwork.Parse("224.0.0.0/3"),
    ];

    /// <summary>The one IPv6 range hosts are given public addresses from; loopback, link-local and private are all outside it.</summary>
    private static readonly IPNetwork Global6 = IPNetwork.Parse("2000::/3");

    /// <summary>What is not a public host inside it: protocol ranges (Teredo among them), documentation, and 6to4, which carries an IPv4 address.</summary>
    private static readonly IPNetwork[] Refused6 =
    [
        IPNetwork.Parse("2001::/23"),
        IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("2002::/16"),
        IPNetwork.Parse("3fff::/20"),
    ];

    /// <summary>Whether an address is a public host's.</summary>
    /// <param name="address">The address.</param>
    /// <returns>False for loopback, private, link-local, multicast, reserved and address-carrying ranges.</returns>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        IPAddress plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        return plain.AddressFamily == AddressFamily.InterNetwork
            ? !Refused4.Any(range => range.Contains(plain))
            : Global6.Contains(plain) && !Refused6.Any(range => range.Contains(plain));
    }

    /// <summary>A handler that connects to public addresses and nothing else.</summary>
    /// <returns>The handler, which its client owns.</returns>
    /// <remarks>**No proxy**: through one, the address connected to is the proxy's and the host's is never seen here.</remarks>
    public static SocketsHttpHandler Handler() => Handler(Dns.GetHostAddressesAsync, IsPublic);

    /// <summary>The same handler over a test's own names and its own idea of a public address.</summary>
    /// <param name="resolve">What a name resolves to.</param>
    /// <param name="isPublic">Which addresses may be connected to.</param>
    /// <returns>The handler, which its client owns.</returns>
    internal static SocketsHttpHandler Handler(
        Func<string, CancellationToken, Task<IPAddress[]>> resolve, Func<IPAddress, bool> isPublic) => new()
        {
            ConnectTimeout = FetchLimits.Connect,
            MaxAutomaticRedirections = FetchLimits.Redirects,
            UseProxy = false,
            ConnectCallback = async (context, cancellationToken) =>
            {
                IPAddress[] addresses = await resolve(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
                return await ConnectAsync(context.DnsEndPoint, [.. addresses.Where(isPublic)], cancellationToken).ConfigureAwait(false);
            },
        };

    private static async ValueTask<Stream> ConnectAsync(DnsEndPoint host, IPAddress[] addresses, CancellationToken cancellationToken)
    {
        if (addresses.Length == 0)
        {
            throw new IOException($"{host.Host} is not a public address, and a demo named it");
        }

#pragma warning disable CA2000 // Disposed below on every failure; on success the stream returned owns it.
        Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
#pragma warning restore CA2000

        try
        {
            // The addresses checked, never the name again, which could resolve elsewhere the second time.
            await socket.ConnectAsync(addresses, host.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
