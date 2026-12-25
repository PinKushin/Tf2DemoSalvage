using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using FlaUI.Core.Tools;

using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>A demo whose map is not on the machine ends with that map fetched, loaded and drawn (B507).</summary>
/// <remarks>
/// **The owner's report, 2026-10-05:** opening <c>pass_sanctum_a2a</c> with the map absent left a mapless view; the
/// fetch began only after the 33 s decode, and its read ran on a pool thread beside the render loop. Reproduced
/// before the fix as a crash in <c>EntityModelSet.Collate</c>.
///
/// **Its own process, with nothing installed and an empty map cache** — Steam discovery pointed at an empty folder,
/// <c>TF2VIEW_MAP_CACHE</c> at a fresh temp folder, and <c>TF2VIEW_MAP_MIRROR</c> at a local HTTP listener serving one
/// file. So the only way the world can be built is through the fetch.
///
/// **The served BSP comes from this machine's own copy, or from the real mirror where there is none** (CI has no TF2,
/// and its UI suite already fetches maps from that mirror). That is the only network this test can touch, and it
/// happens in the test, before the viewer starts — the viewer's fetch is always the local one.
/// </remarks>
[TestFixture]
public sealed class MapFetchUiTests
{
    private const string DemoName = "tf2-2008-build3420-spec-stv-cp_granary.dem";

    private const string MapName = "cp_granary";

    /// <summary>The fetch announcement, written by <c>MainForm.LoadDemoAsync</c>'s callback.</summary>
    private const string FetchLine = MapName + " is not here in the demo's version; fetching it";

    /// <summary>The decode's own completion line — the fetch must come before it, from the header.</summary>
    private const string DecodedLine = "pre-reading the demo took";

    /// <summary>The world-build line's tail: <c>world: N vertices in M material batches for a WxH viewport</c>.</summary>
    private const string WorldBuilt = "material batches for a";

    private static readonly Regex WorldLine = new(
        @"\[render\] world: (?<vertices>\d+) vertices",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private string _root = string.Empty;

    private static string DemoPath => Path.GetFullPath(Path.Combine(
        TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "..", "tools", "corpus", "demos", DemoName));

    [SetUp]
    public void CreateRoot() =>
        _root = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "tf2ds-ui-mapfetch-" + Guid.NewGuid().ToString("N"))).FullName;

    [TearDown]
    public void RemoveRoot()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException failure)
        {
            TestContext.Out.WriteLine("temp tree not removed: " + failure.Message);
        }
    }

    [Test]
    public async Task Open_ADemoWhoseMapIsAbsent_FetchesItFromTheHeaderAndDrawsTheWorld()
    {
        if (!File.Exists(DemoPath))
        {
            Assert.Ignore($"The corpus demo is not present at {DemoPath}.");
            return;
        }

        byte[] map = await MapToServe().ConfigureAwait(false);
        string cache = Directory.CreateDirectory(Path.Combine(_root, "cache")).FullName;
        Directory.CreateDirectory(Path.Combine(_root, "emptysteam"));

        // **The download is held until the fetch has been announced** — a slow download. A local file served at once would
        // hide a load that never waits. It used to be held until the decode finished, but since B873 part 2 the decode WAITS
        // for the map (`ViewerPresenter.LoadDemoAsync`: the engine has the level's pakfile mounted before the first entity
        // packet, so the model facts read it first), and the two then waited on each other until the timeout (B873 gate).
        TaskCompletionSource announced = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using LocalMirror mirror = new(MapName, map, announced.Task);

        using ViewerApplication viewer = ViewerApplication.Launch(
            new Dictionary<string, string?>
            {
                [SteamInstall.SteamRootVariable] = Path.Combine(_root, "emptysteam"),
                [SteamInstall.OverrideVariable] = null,
                [MapDownloader.CacheVariable] = cache,
                [MapDownloader.MirrorVariable] = mirror.Url,
            },
            askForGameFolder: false,
            DemoPath);

        Retry.WhileFalse(() => viewer.Count(FetchLine) > 0, TimeSpan.FromSeconds(180), throwOnTimeout: true);
        viewer.Count(DecodedLine).ShouldBe(0, "the decode waits for the map, so it cannot finish while the download is held");
        announced.SetResult();

        // The condition, never the clock: the world line is the last thing the map load writes.
        Retry.WhileFalse(() => viewer.Count(WorldBuilt) > 0, TimeSpan.FromSeconds(180), throwOnTimeout: true);

        IReadOnlyList<string> log = viewer.Tail(int.MaxValue);
        string all = string.Join(Environment.NewLine, log);
        int fetchedAt = IndexOf(log, FetchLine);
        int decodedAt = IndexOf(log, DecodedLine);

        fetchedAt.ShouldBeGreaterThanOrEqualTo(0, "no fetch was announced:" + Environment.NewLine + all);
        decodedAt.ShouldBeGreaterThan(fetchedAt, "the fetch did not start before the decode finished");
        mirror.Served.ShouldBe(1, "the local mirror served the map a number of times other than once");

        // Under the plain name, because the served copy is today's and the demo is 2008's (B894): another version is drawn
        // only when there is no copy at all, and never kept as the recorded one.
        (await File.ReadAllBytesAsync(Path.Combine(cache, MapName + ".bsp")).ConfigureAwait(false)).Length.ShouldBe(map.Length);

        string worldLine = viewer.LastLine(WorldBuilt).ShouldNotBeNull();
        Match world = WorldLine.Match(worldLine);
        world.Success.ShouldBeTrue(worldLine);
        int.Parse(world.Groups["vertices"].Value, CultureInfo.InvariantCulture).ShouldBeGreaterThan(0, "the world is empty");
    }

    private static int IndexOf(IReadOnlyList<string> log, string text)
    {
        for (int at = 0; at < log.Count; at++)
        {
            if (log[at].Contains(text, StringComparison.Ordinal))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>The map's bytes: this machine's copy, else the real mirror's.</summary>
    private async Task<byte[]> MapToServe()
    {
        using MapProvider here = MapProvider.Installed();

        if (here.Locate(MapName) is { } path)
        {
            return await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        }

        using MapDownloader real = MapDownloader.Create(Directory.CreateDirectory(Path.Combine(_root, "source")).FullName);

        string fetched = await real.TryDownloadAsync(new MapWanted(MapName), CancellationToken.None).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"{MapName} is neither on this machine nor on {MapDownloader.DefaultMirror}");

        return await File.ReadAllBytesAsync(fetched).ConfigureAwait(false);
    }
}
