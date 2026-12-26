using System;
using System.Linq;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The list of map versions this project hosts (D299). What the downloader does with it: <see cref="MapDownloaderTests"/>.</summary>
public sealed class ShippedMapsTests
{
    /// <remarks>Every file has two places to come from, both over HTTPS, and its hash is a whole MD5.</remarks>
    [Test]
    public void All_EveryVersion_HasTwoHttpsHostsAndAWholeHash()
    {
        ShippedMaps.All.ShouldNotBeEmpty();
        ShippedMaps.All.Select(map => (map.Name, map.Hash)).ShouldBeUnique();

        foreach (ShippedMap map in ShippedMaps.All)
        {
            map.From.Select(url => url.Host).Distinct().Count().ShouldBeGreaterThanOrEqualTo(2);
            map.From.ShouldAllBe(url => url.Scheme == Uri.UriSchemeHttps && url.AbsolutePath.EndsWith(".bsp.bz2", StringComparison.Ordinal));
            Convert.FromHexString(map.Hash).Length.ShouldBe(16);
        }
    }

    [Test]
    public void At_AHost_NamesEachFileByItsMapAndHash() =>
        ShippedMaps.At("https://a.invalid/")[0].From.ShouldBe(
            [new Uri("https://a.invalid/cp_snakewater_final1.12E3302401B7AFA988A43AC419E04858.bsp.bz2")]);
}
