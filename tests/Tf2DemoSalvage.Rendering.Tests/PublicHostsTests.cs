using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>What a host named by a demo may be (B894): a public address, checked where the connection is made.</summary>
public sealed class PublicHostsTests
{
    [TestCase("127.0.0.1")]
    [TestCase("0.0.0.0")]
    [TestCase("10.1.2.3")]
    [TestCase("100.64.0.1")]
    [TestCase("169.254.169.254")]
    [TestCase("172.16.0.1")]
    [TestCase("172.31.255.255")]
    [TestCase("192.168.1.1")]
    [TestCase("192.0.0.1")]
    [TestCase("192.0.2.1", Description = "documentation")]
    [TestCase("198.51.100.1", Description = "documentation")]
    [TestCase("203.0.113.1", Description = "documentation")]
    [TestCase("198.18.0.1", Description = "benchmarks")]
    [TestCase("198.19.255.255", Description = "benchmarks")]
    [TestCase("192.88.99.1")]
    [TestCase("2001:db8::1", Description = "documentation")]
    [TestCase("3fff::1", Description = "documentation")]
    [TestCase("2001:2::1", Description = "benchmarks")]
    [TestCase("224.0.0.1")]
    [TestCase("255.255.255.255")]
    [TestCase("::1")]
    [TestCase("::")]
    [TestCase("fe80::1")]
    [TestCase("fd00::1")]
    [TestCase("ff02::1")]
    [TestCase("::ffff:127.0.0.1", Description = "an IPv4 address in IPv6 clothes")]
    [TestCase("64:ff9b::7f00:1", Description = "NAT64, which carries one")]
    [TestCase("2002:7f00:1::", Description = "6to4, which carries one")]
    [TestCase("2001:0:1::", Description = "Teredo, which carries one")]
    public void IsPublic_AnAddressOnThisMachineOrItsNetwork_IsFalse(string address) =>
        PublicHosts.IsPublic(IPAddress.Parse(address)).ShouldBeFalse();

    [TestCase("8.8.8.8")]
    [TestCase("172.15.255.255")]
    [TestCase("172.32.0.1")]
    [TestCase("192.167.255.255")]
    [TestCase("::ffff:8.8.8.8")]
    [TestCase("2606:4700::1111")]
    [TestCase("2a00:1450::1")]
    public void IsPublic_AnAddressOnTheInternet_IsTrue(string address) =>
        PublicHosts.IsPublic(IPAddress.Parse(address)).ShouldBeTrue();

    /// <remarks>
    /// **By name as by number, and before a byte is sent**: a real listener on this machine sees no connection. A redirect is
    /// a new connection through the same check. The control is an ordinary client, which the same listener does see.
    /// </remarks>
    /// <param name="host">How this machine is named.</param>
    [TestCase("127.0.0.1")]
    [TestCase("localhost")]
    public async Task Handler_AHostOnThisMachine_IsNeverConnectedTo(string host)
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        Uri url = new($"http://{host}:{((IPEndPoint)listener.LocalEndpoint).Port}/maps/cp_x.bsp");
        using SocketsHttpHandler handler = PublicHosts.Handler();

        // The refusal is the subject: on a loaded machine looking up `localhost` outlasted the five seconds a real host gets.
        handler.ConnectTimeout = Timeout.InfiniteTimeSpan;
        using HttpClient guarded = new(handler);

        await Should.ThrowAsync<HttpRequestException>(() => guarded.GetAsync(url)).ConfigureAwait(false);
        listener.Pending().ShouldBeFalse();

        using HttpClient ordinary = new();
        Task<HttpResponseMessage> control = ordinary.GetAsync(url);
        using (TcpClient seen = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false))
        {
            seen.Connected.ShouldBeTrue();

            // Before the connection goes: the client may ask again on a new one, which a listener nobody answers for would
            // hold until the client's own hundred seconds are up.
            listener.Stop();
        }

        await Should.ThrowAsync<HttpRequestException>(() => control).ConfigureAwait(false);
    }

    /// <remarks>
    /// **A redirect is held to the same rule as the first address** (B894 review 2). For this test `127.0.0.1` is the public
    /// host and `127.0.0.2` the private one it sends the client to; both really listen, and the second is never reached.
    /// </remarks>
    [Test]
    public async Task Handler_ARedirectToAPrivateAddress_IsNotFollowedThere()
    {
        using TcpListener open = new(IPAddress.Loopback, 0);
        using TcpListener secret = new(Private, 0);
        open.Start();
        secret.Start();
        int from = ((IPEndPoint)open.LocalEndpoint).Port;
        int to = ((IPEndPoint)secret.LocalEndpoint).Port;
        using HttpClient client = new(PublicHosts.Handler(
            static (host, _) => Task.FromResult(new[] { IPAddress.Parse(host) }), static address => address.Equals(IPAddress.Loopback)));

        Task<HttpResponseMessage> asked = client.GetAsync(new Uri($"http://127.0.0.1:{from}/maps/cp_x.bsp"));
        await AnswerAsync(open, $"HTTP/1.1 302 Found\r\nLocation: http://{Private}:{to}/admin\r\nContent-Length: 0\r\n\r\n").ConfigureAwait(false);

        await Should.ThrowAsync<HttpRequestException>(() => asked.WaitAsync(Broken)).ConfigureAwait(false);
        secret.Pending().ShouldBeFalse();
    }

    /// <remarks>
    /// **A name with a public address and a private one is connected to at the public one**, whichever comes first. The control
    /// inside it: the private one listens on the same port and sees nothing.
    /// </remarks>
    [Test]
    public async Task Handler_ANameWithBothKindsOfAddress_ConnectsOnlyToThePublicOne()
    {
        using TcpListener open = new(IPAddress.Loopback, 0);
        open.Start();
        int port = ((IPEndPoint)open.LocalEndpoint).Port;
        using TcpListener secret = new(Private, port);
        secret.Start();
        using HttpClient client = new(PublicHosts.Handler(
            static (_, _) => Task.FromResult(new[] { Private, IPAddress.Loopback }), static address => address.Equals(IPAddress.Loopback)));

        Task<HttpResponseMessage> asked = client.GetAsync(new Uri($"http://mixed.invalid:{port}/maps/cp_x.bsp"));
        await AnswerAsync(open, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n").ConfigureAwait(false);

        using HttpResponseMessage answer = await asked.WaitAsync(Broken).ConfigureAwait(false);
        answer.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        secret.Pending().ShouldBeFalse();
    }

    /// <summary>A second address of this machine, standing in for one that is not public.</summary>
    private static readonly IPAddress Private = IPAddress.Parse("127.0.0.2");

    /// <summary>How long a test waits before it says the rule it is about does not hold.</summary>
    private static readonly TimeSpan Broken = TimeSpan.FromSeconds(20);

    /// <summary>Takes one connection, reads its request and answers it.</summary>
    private static async Task AnswerAsync(TcpListener listener, string answer)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync().WaitAsync(Broken).ConfigureAwait(false);
        using NetworkStream stream = client.GetStream();
        using StreamReader request = new(stream, Encoding.ASCII);

        while (await request.ReadLineAsync().WaitAsync(Broken).ConfigureAwait(false) is { Length: > 0 })
        {
            // A request's lines, to the empty one that ends it.
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer)).ConfigureAwait(false);
    }

    [Test]
    public void Handler_Redirects_AreCapped()
    {
        using SocketsHttpHandler handler = PublicHosts.Handler();

        (handler.MaxAutomaticRedirections, handler.UseProxy).ShouldBe((5, false));
    }
}
