using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
    [TestCase("198.18.0.1")]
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
        using HttpClient guarded = new(PublicHosts.Handler());

        await Should.ThrowAsync<HttpRequestException>(() => guarded.GetAsync(url)).ConfigureAwait(false);
        listener.Pending().ShouldBeFalse();

        using HttpClient ordinary = new();
        Task<HttpResponseMessage> control = ordinary.GetAsync(url);
        using (TcpClient seen = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false))
        {
            seen.Connected.ShouldBeTrue();
        }

        await Should.ThrowAsync<HttpRequestException>(() => control).ConfigureAwait(false);
    }

    [Test]
    public void Handler_Redirects_AreCapped()
    {
        using SocketsHttpHandler handler = PublicHosts.Handler();

        (handler.MaxAutomaticRedirections, handler.UseProxy).ShouldBe((5, false));
    }
}
