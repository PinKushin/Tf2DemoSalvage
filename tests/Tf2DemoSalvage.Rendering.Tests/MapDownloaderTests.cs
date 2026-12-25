using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using ICSharpCode.SharpZipLib.BZip2;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Fetching a map the user does not have.
/// </summary>
/// <remarks>
/// **This is the same thing a game server does when you join it**: the client pulls the map from
/// the server's <c>sv_downloadurl</c> and drops it in its own maps folder. There being no server
/// here, the source is a public fast-download mirror.
///
/// **Everything downloaded is hostile input under D32**, and this layer is where that starts:
/// the map name comes from a demo header written by a stranger, the response comes from a host
/// this project does not control, and the destination must never be the user's game install.
///
/// No test in this file touches the network. The handler is a stand-in, which is what makes these
/// runnable in CI and independent of a third party staying up; the real fetch has its own
/// integration test, gated on an environment variable.
/// </remarks>
public sealed class MapDownloaderTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "tf2salvage-tests", Path.GetRandomFileName());
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void RemoveFolder()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Disposable temp folder; a lock must not fail an otherwise passing test.
        }
    }

    [Test]
    public async Task Download_AValidMap_IsWrittenToOurOwnFolder()
    {
        byte[] map = FakeBsp(4096);
        using MapDownloader downloader = Downloader(map);

        string? path = await downloader.TryDownloadAsync("cp_process_final", CancellationToken.None).ConfigureAwait(false);

        path.ShouldNotBeNull();
        Path.GetFullPath(path).ShouldStartWith(Path.GetFullPath(_folder));
        (await File.ReadAllBytesAsync(path).ConfigureAwait(false)).Length.ShouldBe(map.Length);
    }

    [Test]
    public async Task TryDownloadAsync_AMapName_RequestsItByNameFromTheMirror()
    {
        RecordingHandler handler = new(FakeBsp(1024));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        await downloader.TryDownloadAsync("koth_product_final", CancellationToken.None).ConfigureAwait(false);

        handler.LastUrl.ShouldBe("https://example.invalid/maps/koth_product_final.bsp");
    }

    [Test]
    public async Task Download_AMissingMap_ReturnsNullRatherThanThrowing()
    {
        // Most maps in a real archive are community ones no mirror carries. A 404 is the normal
        // case, not an error - the viewer draws the players without a world behind them.
        using MapDownloader downloader = new(
            new HttpClient(new RecordingHandler([], HttpStatusCode.NotFound)), _folder, MirrorUrl);

        (await downloader.TryDownloadAsync("cp_madeup", CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();
    }

    [Test]
    public async Task Download_SomethingThatIsNotABsp_IsRejectedAndNotKept()
    {
        // A mirror that answers 200 with an HTML error page, a login redirect, or anything else.
        // The parser already meets those - the demo archive run hit two - and a file kept here
        // would be loaded as a map on every later open.
        byte[] html = Encoding.UTF8.GetBytes("<html><body>404 not found</body></html>");
        using MapDownloader downloader = Downloader(html);

        (await downloader.TryDownloadAsync("cp_process_final", CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();

        Directory.GetFiles(_folder).ShouldBeEmpty("a rejected download was left on disk");
    }

    [Test]
    public async Task Download_MoreBytesThanTheCap_IsRefusedAndNotKept()
    {
        // The response length is chosen by the host, not by us. Without a cap a hostile or broken
        // mirror can fill the disk - the same allocate-before-validate shape as the BSP lump sizes.
        using MapDownloader downloader = new(
            new HttpClient(new RecordingHandler(FakeBsp(4096))),
            _folder,
            MirrorUrl,
            maximumBytes: 1024);

        (await downloader.TryDownloadAsync("cp_process_final", CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();

        Directory.GetFiles(_folder).ShouldBeEmpty("an oversized download was left on disk");
    }

    [TestCase("../../../windows/system32/config/sam")]
    [TestCase("..\\..\\evil")]
    [TestCase("maps/cp_process")]
    [TestCase("C:\\absolute")]
    public async Task Download_AMapNameThatIsAPath_IsRefused(string name)
    {
        // The name comes out of a demo header written by a stranger. This is the same check the
        // locator makes, and it has to exist on BOTH paths: one that only searched safely would
        // still be handing a traversal to the writer.
        using MapDownloader downloader = Downloader(FakeBsp(64));

        await Should.ThrowAsync<ArgumentException>(
            () => downloader.TryDownloadAsync(name, CancellationToken.None)).ConfigureAwait(false);
    }

    [Test]
    public async Task Download_AMapAlreadyPresent_IsNotFetchedAgain()
    {
        // Bandwidth belongs to the user. A 40 MB map re-fetched on every open of every demo on
        // that map is the kind of thing that gets a client blocked by a mirror.
        RecordingHandler handler = new(FakeBsp(1024));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        await downloader.TryDownloadAsync("cp_badlands", CancellationToken.None).ConfigureAwait(false);
        int after = handler.Requests;

        await downloader.TryDownloadAsync("cp_badlands", CancellationToken.None).ConfigureAwait(false);

        handler.Requests.ShouldBe(after, "the map was downloaded twice");
    }

    [Test]
    public async Task Download_AFailedRequest_ReturnsNullRatherThanThrowing()
    {
        // No network, DNS failure, a mirror that is down. None of that is a reason for the viewer
        // to stop working.
        using MapDownloader downloader = new(
            new HttpClient(new ThrowingHandler()), _folder, MirrorUrl);

        (await downloader.TryDownloadAsync("cp_process_final", CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();
    }

    [Test]
    public void MapDownloader_TheDefaultMirror_IsHttps()
    {
        // A plain-HTTP mirror would let anyone on the path replace a map with a file of their
        // choosing, which is a 40 MB parser input this program will then read.
        MapDownloader.DefaultMirror.ShouldStartWith("https://");
    }

    /// <remarks>
    /// **The compressed file first, as the engine queues it** (D162). `engine.dll`'s download queue
    /// formats <c>"%s.bz2"</c> and queues it before the plain file whenever the server's URL is HTTP,
    /// so a fast-download server that carries only <c>.bsp.bz2</c> — most of them — still works.
    /// </remarks>
    [Test]
    public async Task Download_ACompressedMapOnTheServer_IsAskedForFirstAndDecompressed()
    {
        byte[] map = FakeBsp(4096, seed: 7);
        UrlHandler handler = new((MirrorUrl + "maps/cp_granary.bsp.bz2", Bzip2(map)));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("cp_granary"), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldNotBeNull();
        (await File.ReadAllBytesAsync(path).ConfigureAwait(false)).ShouldBe(map);
        handler.Asked[0].ShouldBe(MirrorUrl + "maps/cp_granary.bsp.bz2");
    }

    /// <remarks>
    /// **Then the plain file**, which the engine queues second.
    /// </remarks>
    [Test]
    public async Task Download_NoCompressedFile_FallsBackToThePlainOne()
    {
        byte[] map = FakeBsp(4096, seed: 3);
        UrlHandler handler = new((MirrorUrl + "maps/cp_granary.bsp", map));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("cp_granary"), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldNotBeNull();
        handler.Asked.ShouldBe([MirrorUrl + "maps/cp_granary.bsp.bz2", MirrorUrl + "maps/cp_granary.bsp"]);
    }

    /// <remarks>
    /// **The demo's own server first** (D162). A match demo records its server's <c>sv_downloadurl</c>,
    /// which is where that server's own clients fetched the map from; the fixed mirror is the fallback.
    /// </remarks>
    [Test]
    public async Task Download_TheDemosOwnDownloadUrl_IsAskedBeforeTheMirror()
    {
        const string Demo = "https://server.invalid/tf/";
        byte[] map = FakeBsp(4096, seed: 5);
        UrlHandler handler = new((Demo + "maps/koth_x.bsp", map));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("koth_x", DemoDownloadUrl: new Uri(Demo)), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldNotBeNull();
        handler.Asked[0].ShouldBe(Demo + "maps/koth_x.bsp.bz2");
        handler.Asked.ShouldNotContain(url => url.StartsWith(MirrorUrl, StringComparison.Ordinal));
    }

    /// <remarks>
    /// **Only an HTTP address is a download URL**: the engine tests the value for <c>"http://"</c> and
    /// <c>"https://"</c> before using it. Anything else — a typo, a bare host — is not asked.
    /// </remarks>
    [Test]
    public async Task Download_ADemoDownloadUrlThatIsNotHttp_IsNotAsked()
    {
        UrlHandler handler = new((MirrorUrl + "maps/koth_x.bsp", FakeBsp(4096, seed: 5)));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        await downloader
            .TryDownloadAsync(new MapWanted("koth_x", DemoDownloadUrl: new Uri("ftp://server.invalid/tf/")), CancellationToken.None)
            .ConfigureAwait(false);

        handler.Asked.ShouldAllBe(url => url.StartsWith(MirrorUrl, StringComparison.Ordinal));
    }

    /// <remarks>
    /// **The wrong version is refused and the next source tried** (D162). The demo's own server holds a
    /// map whose checksum is not the recorded one; the mirror holds the right one, which is kept.
    /// </remarks>
    [Test]
    public async Task Download_AMapWhoseChecksumDiffers_IsRefusedAndTheNextSourceTried()
    {
        const string Demo = "https://server.invalid/tf/";
        byte[] wrong = FakeBsp(4096, seed: 1);
        byte[] right = FakeBsp(4096, seed: 2);
        UrlHandler handler = new(
            (Demo + "maps/cp_badlands.bsp", wrong),
            (MirrorUrl + "maps/cp_badlands.bsp", right));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("cp_badlands", Md5(right), new Uri(Demo)), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldNotBeNull();
        (await File.ReadAllBytesAsync(path).ConfigureAwait(false)).ShouldBe(right);
    }

    /// <remarks>
    /// **Nothing that matches, nothing kept.** Every source holds only a different version, so the answer
    /// is no map, and no file is left behind for a later open to find.
    /// </remarks>
    [Test]
    public async Task Download_OnlyTheWrongVersionAnywhere_IsNullAndKeepsNothing()
    {
        UrlHandler handler = new((MirrorUrl + "maps/cp_badlands.bsp", FakeBsp(4096, seed: 1)));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("cp_badlands", Md5(FakeBsp(4096, seed: 2))), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldBeNull();
        Directory.GetFiles(_folder, "*.bsp", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    /// <remarks>
    /// **A refused version is not downloaded again on every open** (B894): only the bytes say which version a host has, so
    /// each ask costs a whole map. Another version of the same name is still asked for, and so is this one a week later.
    /// </remarks>
    [Test]
    public async Task Download_AVersionJustRefused_IsNotAskedForAgainForAWeek()
    {
        UrlHandler handler = new((MirrorUrl + "maps/cp_badlands.bsp.bz2", Bzip2(FakeBsp(4096, seed: 1))));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        MapWanted wanted = new("cp_badlands", Md5(FakeBsp(4096, seed: 2)));

        await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Count.ShouldBe(1, "the plain form is the same file, so it is not asked for after the compressed one");

        await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Count.ShouldBe(1);

        await downloader.TryDownloadAsync(new MapWanted("cp_badlands", Md5(FakeBsp(4096, seed: 3))), CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Count.ShouldBe(2);

        AgeNotes(TimeSpan.FromDays(8));
        await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Count.ShouldBe(3);
    }

    /// <remarks>
    /// **A version is kept under its checksum**, so two versions of one Valve map — which keeps its name
    /// across updates — sit side by side, and the right one is found again without a download.
    /// </remarks>
    [Test]
    public async Task Download_AMapWithAKnownChecksum_IsKeptUnderItAndNotFetchedAgain()
    {
        byte[] map = FakeBsp(4096, seed: 9);
        UrlHandler handler = new((MirrorUrl + "maps/cp_badlands.bsp", map));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        MapWanted wanted = new("cp_badlands", Md5(map));

        string? first = await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);
        int asked = handler.Asked.Count;
        string? second = await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);

        first.ShouldNotBeNull();
        Path.GetFileName(first).ShouldBe("cp_badlands." + Convert.ToHexString(Md5(map)) + ".bsp");
        second.ShouldBe(first);
        handler.Asked.Count.ShouldBe(asked, "the right version was downloaded twice");
    }

    /// <remarks>
    /// **A compressed file that expands past the cap is refused**, because a few kilobytes of bzip2 can
    /// decompress to gigabytes and the server chooses what it sends.
    /// </remarks>
    [Test]
    public async Task Download_ACompressedFileThatExpandsPastTheCap_IsRefusedAndNotKept()
    {
        UrlHandler handler = new((MirrorUrl + "maps/cp_granary.bsp.bz2", Bzip2(FakeBsp(65536, seed: 4))));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl, maximumBytes: 8192);

        (await downloader.TryDownloadAsync(new MapWanted("cp_granary"), CancellationToken.None).ConfigureAwait(false))
            .ShouldBeNull();

        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    /// <remarks>
    /// **What this project hosts comes last, and a dead or wrong host falls through to the next** (B894, D299): the mirror
    /// has another version, the first host is gone, the second serves other bytes under the right name, the third has it.
    /// </remarks>
    [Test]
    public async Task Download_AVersionOnlyThisProjectHosts_IsFetchedFromTheFirstHostThatHasIt()
    {
        byte[] map = FakeBsp(4096, seed: 6);
        MapWanted wanted = new("cp_old", Md5(map));
        UrlHandler handler = new(
            (MirrorUrl + "maps/cp_old.bsp.bz2", Bzip2(FakeBsp(4096, seed: 1))),
            ("https://wrong.invalid/cp_old.bsp.bz2", Bzip2(FakeBsp(4096, seed: 2))),
            ("https://right.invalid/cp_old.bsp.bz2", Bzip2(map))) { GoneHost = "gone.invalid" };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl, shipped: Shipped(map));

        string? path = await downloader.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false);

        (await File.ReadAllBytesAsync(path.ShouldNotBeNull()).ConfigureAwait(false)).ShouldBe(map);
        handler.Asked.ShouldBe(
        [
            MirrorUrl + "maps/cp_old.bsp.bz2",
            "https://gone.invalid/cp_old.bsp.bz2",
            "https://wrong.invalid/cp_old.bsp.bz2",
            "https://right.invalid/cp_old.bsp.bz2",
        ]);
    }

    /// <remarks>
    /// The controls: another version of that map, and another map of that version, ask no host of ours; and a refusal the
    /// public sources gave earlier this week does not keep this project's own hosts from being asked.
    /// </remarks>
    [Test]
    public async Task Download_AVersionThisProjectDoesNotHost_AsksNoneOfItsHosts()
    {
        byte[] map = FakeBsp(4096, seed: 6);
        UrlHandler handler = new((MirrorUrl + "maps/cp_old.bsp.bz2", Bzip2(FakeBsp(4096, seed: 1))));
        using MapDownloader before = new(new HttpClient(handler), _folder, MirrorUrl);
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl, shipped: Shipped(map));

        await downloader.TryDownloadAsync(new MapWanted("cp_old", Md5(FakeBsp(4096, seed: 9))), CancellationToken.None).ConfigureAwait(false);
        await downloader.TryDownloadAsync(new MapWanted("cp_new", Md5(map)), CancellationToken.None).ConfigureAwait(false);
        handler.Asked.ShouldAllBe(url => url.StartsWith(MirrorUrl, StringComparison.Ordinal));

        await before.TryDownloadAsync(new MapWanted("cp_old", Md5(map)), CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Clear();
        await downloader.TryDownloadAsync(new MapWanted("cp_old", Md5(map)), CancellationToken.None).ConfigureAwait(false);
        handler.Asked.Count.ShouldBe(3);
        handler.Asked.ShouldAllBe(url => !url.StartsWith(MirrorUrl, StringComparison.Ordinal));
    }

    private static ShippedMap[] Shipped(byte[] map) =>
    [
        new("cp_old", Convert.ToHexString(Md5(map)),
        [
            new Uri("https://gone.invalid/cp_old.bsp.bz2"),
            new Uri("https://wrong.invalid/cp_old.bsp.bz2"),
            new Uri("https://right.invalid/cp_old.bsp.bz2"),
        ]),
    ];

    /// <remarks>
    /// **A host that cannot be reached is asked once**, not once per form (B894): an old demo names a server long gone,
    /// and the load waits for the map, so each extra try is seconds of the watcher's time.
    /// </remarks>
    [Test]
    public async Task Download_ADemoServerThatIsGone_IsAskedOnceAndTheMirrorNext()
    {
        byte[] map = FakeBsp(4096, seed: 5);
        UrlHandler handler = new((MirrorUrl + "maps/koth_x.bsp", map)) { GoneHost = "server.invalid" };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        string? path = await downloader
            .TryDownloadAsync(new MapWanted("koth_x", DemoDownloadUrl: new Uri("https://server.invalid/tf/")), CancellationToken.None)
            .ConfigureAwait(false);

        path.ShouldNotBeNull();
        handler.Asked.Count(url => url.Contains("server.invalid", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <remarks>
    /// A body that stops arriving is given up on, so a stalled host cannot hold a load for ever. **Limited itself**: with the
    /// rule broken this fails rather than hangs.
    /// </remarks>
    [Test]
    public async Task Download_ABodyThatNeverArrives_IsGivenUpOn()
    {
        using MapDownloader downloader = new(
            new HttpClient(new ContentHandler(static _ => new StreamContent(new StalledStream()))),
            _folder,
            MirrorUrl,
            limits: FetchLimits.None with { Silence = TimeSpan.FromMilliseconds(50) });

        (await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
    }

    /// <remarks>A host that takes the request and never answers it is given up on, and not asked again that day.</remarks>
    [Test]
    public async Task Download_HeadersThatNeverArrive_AreGivenUpOn()
    {
        HeldHandler held = new();
        using MapDownloader downloader = new(
            new HttpClient(held), _folder, MirrorUrl, limits: FetchLimits.None with { Headers = TimeSpan.FromMilliseconds(50) });

        (await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
        (await downloader.TryDownloadAsync("koth_y", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
        held.Requests.ShouldBe(1);
    }

    /// <remarks>
    /// **Every read arrives, and too little of it** (B894 review 1): a rule that asks only whether bytes still come is reset by
    /// each one. A byte a second of a clock the test turns, and no end: given up on in the first second its rate is asked about.
    ///
    /// **And the host is asked again at the next open** (review 2): the user's own line is as likely the slow one, and a day
    /// without the mirror would cost every map wanted that day.
    /// </remarks>
    [Test]
    public async Task Download_ATrickle_IsGivenUpOnAndNotHeldAgainstTheHost()
    {
        TurnedClock clock = new();
        List<DrippingStream> bodies = [];
        using MapDownloader downloader = new(new HttpClient(new ContentHandler(_ => Drip())), _folder, MirrorUrl, clock: clock);

        for (int open = 1; open <= 2; open++)
        {
            (await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
            bodies.Select(body => body.Seconds).ShouldBe(Enumerable.Repeat(16, open));
        }

        StreamContent Drip()
        {
            bodies.Add(new DrippingStream(clock, bytesPerSecond: 1));
            return new StreamContent(bodies[^1]);
        }
    }

    /// <remarks>
    /// **A slow line that keeps coming is waited for to its end** (review 2): a little over the floor for more than twelve
    /// minutes. A limit on the whole download cut it at ten and kept nothing.
    /// </remarks>
    [Test]
    public async Task Download_ASteadyBodyJustAboveTheFloor_IsKeptHoweverLongItTakes()
    {
        const int PerSecond = 66_000;
        TurnedClock clock = new();
        byte[] map = FakeBsp(750 * PerSecond, seed: 5);
        DrippingStream slow = new(clock, PerSecond, map);
        using MapDownloader downloader = new(
            new HttpClient(new ContentHandler(url => IsPlain(url) ? new StreamContent(slow) : null)), _folder, MirrorUrl, clock: clock);

        string? path = await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false);

        new FileInfo(path.ShouldNotBeNull()).Length.ShouldBe(map.Length);
        slow.Seconds.ShouldBe(750);
    }

    /// <remarks>What ends a body that is fast enough and has no end: the cap on its size.</remarks>
    [Test]
    public async Task Download_ABodyFastEnoughForEver_IsEndedByTheSizeCap()
    {
        const int PerSecond = 80_000;
        TurnedClock clock = new();
        DrippingStream endless = new(clock, PerSecond);
        using MapDownloader downloader = new(
            new HttpClient(new ContentHandler(url => IsPlain(url) ? new StreamContent(endless) : null)),
            _folder,
            MirrorUrl,
            maximumBytes: 100 * PerSecond,
            clock: clock);

        (await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
        endless.Seconds.ShouldBe(101);
    }

    private static bool IsPlain(Uri url) => url.AbsolutePath.EndsWith(".bsp", StringComparison.Ordinal);

    /// <remarks>
    /// **The limit on the headers is not the body's** (review 2), over a real connection: the headers come at once, and the body
    /// only after the headers' limit has passed.
    /// </remarks>
    [Test]
    public async Task Download_ABodySlowerThanTheHeadersLimit_IsKept()
    {
        TimeSpan headers = TimeSpan.FromSeconds(2);
        byte[] map = FakeBsp(4096, seed: 5);
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        string mirror = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        Task serving = Task.Run(async () =>
        {
            using TcpClient client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();
            using StreamReader requests = new(stream, Encoding.ASCII);

            await ReadRequest(requests).ConfigureAwait(false);
            await stream.WriteAsync("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n"u8.ToArray()).ConfigureAwait(false);
            await ReadRequest(requests).ConfigureAwait(false);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {map.Length}\r\n\r\n")).ConfigureAwait(false);
            await stream.FlushAsync().ConfigureAwait(false);

            using PeriodicTimer past = new(headers + TimeSpan.FromSeconds(1));
            await past.WaitForNextTickAsync().ConfigureAwait(false);
            await stream.WriteAsync(map).ConfigureAwait(false);
        });

        using MapDownloader downloader = new(new HttpClient(), _folder, mirror, limits: FetchLimits.None with { Headers = headers });

        string? path = await downloader.TryDownloadAsync("koth_x", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false);

        (await File.ReadAllBytesAsync(path.ShouldNotBeNull()).ConfigureAwait(false)).ShouldBe(map);
        await serving.WaitAsync(RuleBroken).ConfigureAwait(false);

        static async Task ReadRequest(StreamReader requests)
        {
            while (await requests.ReadLineAsync().ConfigureAwait(false) is { Length: > 0 })
            {
                // A request's lines, to the empty one that ends it.
            }
        }
    }

    /// <remarks>
    /// **Whatever the bzip2 library throws at a damaged file, the plain form is asked next** (review 2): it throws its own
    /// exception for most damage and an index out of range for some. Every byte of a packed map is damaged in turn; the control
    /// counts that the second kind is among them.
    /// </remarks>
    [Test]
    public async Task Download_ADamagedCompressedFile_FallsBackToThePlainOneWhateverTheDamage()
    {
        byte[] map = FakeBsp(4096, seed: 5);

        // Bytes with no pattern to them, so the packed file has tables worth damaging, and the same ones every run.
        for (int at = 3072; at < map.Length; at++)
        {
            map[at] = (byte)((at * 2654435761u) >> 24);
        }

        byte[] good = Bzip2(map);
        int notItsOwn = 0;

        for (int at = 4; at < good.Length; at++)
        {
            byte[] bad = [.. good];
            bad[at] = 0xF7;
            notItsOwn += ThrowsOutOfRange(bad) ? 1 : 0;
            string name = "koth_" + at;
            UrlHandler handler = new((MirrorUrl + $"maps/{name}.bsp.bz2", bad), (MirrorUrl + $"maps/{name}.bsp", map));
            using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

            (await downloader.TryDownloadAsync(new MapWanted(name, Md5(map)), CancellationToken.None).ConfigureAwait(false))
                .ShouldNotBeNull($"byte {at}");
        }

        notItsOwn.ShouldBeGreaterThan(0);

        static bool ThrowsOutOfRange(byte[] packed)
        {
            try
            {
                using BZip2InputStream input = new(new MemoryStream(packed));
                input.CopyTo(Stream.Null);
                return false;
            }
            catch (Exception failure) when (failure is ICSharpCode.SharpZipLib.SharpZipBaseException or IOException)
            {
                // The kinds that were expected.
                return false;
            }
            catch (IndexOutOfRangeException)
            {
                // The kind that was not.
                return true;
            }
        }
    }

    /// <remarks>
    /// **Another version ends the wait of nobody who joined** (review 2): the first demo's download brought the mirror's other
    /// version, which is all it could have; the second demo's own server has the right one, and is asked. The control is a second
    /// demo with no server of its own, which gets the other version and asks nothing more.
    /// </remarks>
    /// <param name="hasServer">Whether the second demo names a server.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Download_AJoinedOneBringsAnotherVersion_StillAsksItsOwnServer(bool hasServer)
    {
        byte[] map = FakeBsp(4096, seed: 5);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UrlHandler handler = new(
            (MirrorUrl + "maps/koth_x.bsp.bz2", Bzip2(FakeBsp(4096, seed: 1))),
            ("https://second.invalid/maps/koth_x.bsp.bz2", Bzip2(map))) { Held = ("example.invalid", release.Task) };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        MapWanted wanted = new("koth_x", Md5(map), OrAnotherVersion: true);
        string plain = Path.Combine(_folder, "koth_x.bsp");

        Task<string?> first = downloader.TryDownloadAsync(wanted, CancellationToken.None);
        Task<string?> second = downloader.TryDownloadAsync(
            hasServer ? wanted with { DemoDownloadUrl = new Uri("https://second.invalid/") } : wanted, CancellationToken.None);
        release.SetResult();

        (await first.WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBe(plain);
        (await second.WaitAsync(RuleBroken).ConfigureAwait(false))
            .ShouldBe(hasServer ? Path.Combine(_folder, $"koth_x.{Convert.ToHexString(Md5(map))}.bsp") : plain);
        handler.Asked.Count.ShouldBe(hasServer ? 2 : 1);
    }

    /// <remarks>What a viewer killed in the middle of a write left goes after a day; what another may still be writing stays.</remarks>
    [Test]
    public void Construct_WithPartialFilesLeftBehind_DeletesTheOldOnes()
    {
        string old = Path.Combine(_folder, "koth_x.bsp.1.part");
        string recent = Path.Combine(_folder, "koth_x.bsp.2.part");
        File.WriteAllBytes(old, [1]);
        File.WriteAllBytes(recent, [1]);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-25));

        using MapDownloader downloader = Downloader([]);

        (File.Exists(old), File.Exists(recent)).ShouldBe((false, true));
    }

    /// <remarks>
    /// **A note from the future does not stand** (review 2): written while the clock was wrong, it would hold for years. And a
    /// note that no longer stands is gone once it is met, here by a download that then succeeds and so writes none.
    /// </remarks>
    /// <param name="days">How much older the note is made; negative for the future.</param>
    [TestCase(-400)]
    [TestCase(8)]
    public async Task Download_ANoteThatDoesNotStand_IsDeletedAndTheHostAsked(int days)
    {
        byte[] map = FakeBsp(4096, seed: 5);
        MapWanted wanted = new("koth_x", Md5(map));
        using MapDownloader before = new(new HttpClient(new UrlHandler()), _folder, MirrorUrl);
        (await before.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();
        AgeNotes(TimeSpan.FromDays(days));
        using MapDownloader after = new(new HttpClient(new UrlHandler((MirrorUrl + "maps/koth_x.bsp.bz2", Bzip2(map)))), _folder, MirrorUrl);

        (await after.TryDownloadAsync(wanted, CancellationToken.None).ConfigureAwait(false)).ShouldNotBeNull();
        Directory.GetFiles(Path.Combine(_folder, "asked")).ShouldBeEmpty();
    }

    [Test]
    public void DescribeFailure_ADemoWithItsOwnServer_NamesEveryHostAsked()
    {
        using MapDownloader downloader = Downloader([]);

        downloader.DescribeFailure(new MapWanted("koth_x", DemoDownloadUrl: new Uri("http://server.invalid/tf/")))
            .ShouldBe("Map koth_x was not found here or on server.invalid or example.invalid.");
    }

    /// <remarks>
    /// **Each host's answer is remembered apart** (B894 review 1): another demo's own server is asked although the mirror has
    /// said no, and with nobody to ask nothing says a fetch began.
    /// </remarks>
    [Test]
    public async Task Download_AfterAMiss_AsksOnlyAHostNotYetAsked()
    {
        byte[] map = FakeBsp(4096, seed: 5);
        UrlHandler handler = new(("https://second.invalid/maps/koth_x.bsp.bz2", Bzip2(map)));
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        MapWanted first = new("koth_x", Md5(map), new Uri("https://first.invalid/"));
        int announced = 0;

        (await downloader.TryDownloadAsync(first, CancellationToken.None, () => announced++).ConfigureAwait(false)).ShouldBeNull();
        (announced, handler.Asked.Count).ShouldBe((1, 4));

        (await downloader.TryDownloadAsync(first, CancellationToken.None, () => announced++).ConfigureAwait(false)).ShouldBeNull();
        (announced, handler.Asked.Count).ShouldBe((1, 4), "both hosts had answered without it");

        (await downloader
            .TryDownloadAsync(first with { DemoDownloadUrl = new Uri("https://second.invalid/") }, CancellationToken.None, () => announced++)
            .ConfigureAwait(false)).ShouldNotBeNull();
        (announced, handler.Asked.Count).ShouldBe((2, 5));
    }

    /// <remarks>
    /// A host that is gone, or answers with an error of its own, is left alone for a day, for every map; then it is asked again.
    /// </remarks>
    /// <param name="gone">Whether its name no longer resolves, or it answers 503.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Download_AHostThatDidNotAnswer_IsAskedAgainTheNextDay(bool gone)
    {
        UrlHandler handler = new() { GoneHost = gone ? "server.invalid" : null, FailingHost = gone ? null : "server.invalid" };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        Uri server = new("https://server.invalid/tf/");

        await downloader.TryDownloadAsync(new MapWanted("koth_x", DemoDownloadUrl: server), CancellationToken.None).ConfigureAwait(false);
        await downloader.TryDownloadAsync(new MapWanted("koth_y", DemoDownloadUrl: server), CancellationToken.None).ConfigureAwait(false);
        AskedOf(server).ShouldBe(1);

        AgeNotes(TimeSpan.FromHours(25));
        await downloader.TryDownloadAsync(new MapWanted("koth_x", DemoDownloadUrl: server), CancellationToken.None).ConfigureAwait(false);
        AskedOf(server).ShouldBe(2);

        int AskedOf(Uri host) => handler.Asked.Count(url => url.StartsWith(host.AbsoluteUri, StringComparison.Ordinal));
    }

    /// <remarks>
    /// **Offline is this machine's fault and not the hosts'**: with no name resolving, nothing is remembered, so the map is
    /// fetched as soon as the network is back.
    /// </remarks>
    [Test]
    public async Task Download_WithNoNetwork_AsksAgainAtOnce()
    {
        UrlHandler handler = new() { GoneHost = new Uri(MirrorUrl).Host };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        await downloader.TryDownloadAsync("koth_x", CancellationToken.None).ConfigureAwait(false);
        await downloader.TryDownloadAsync("koth_x", CancellationToken.None).ConfigureAwait(false);

        handler.Asked.Count.ShouldBe(2);
    }

    /// <remarks>
    /// **A download in progress elsewhere does not spoil this one** (B894 review 1): two viewers wrote one `.part` name. Held
    /// open here, as the other viewer holds it.
    /// </remarks>
    [Test]
    public async Task Download_WhileAnotherViewerWritesTheSameMap_IsKept()
    {
        byte[] map = FakeBsp(4096, seed: 5);
        using MapDownloader downloader = Downloader(map);
        using FileStream theirs = new(Path.Combine(_folder, "koth_x.bsp.part"), FileMode.Create, FileAccess.Write, FileShare.None);

        string? path = await downloader.TryDownloadAsync("koth_x", CancellationToken.None).ConfigureAwait(false);

        (await File.ReadAllBytesAsync(path.ShouldNotBeNull()).ConfigureAwait(false)).ShouldBe(map);
    }

    /// <remarks>
    /// **One request for one map version, however many ask** (D299): the second caller joins the download running, and both get
    /// the file. A caller wanting another map meanwhile does not wait behind it.
    /// </remarks>
    [Test]
    public async Task Download_AMapAlreadyBeingDownloaded_IsJoinedAndHoldsUpNoOther()
    {
        byte[] map = FakeBsp(4096, seed: 5);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UrlHandler handler = new(
            (MirrorUrl + "maps/koth_x.bsp.bz2", Bzip2(map)),
            (MirrorUrl + "maps/koth_y.bsp.bz2", Bzip2(map))) { Held = ("koth_x", release.Task) };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        Task<string?> first = downloader.TryDownloadAsync(new MapWanted("koth_x"), CancellationToken.None);
        Task<string?> second = downloader.TryDownloadAsync(new MapWanted("koth_x"), CancellationToken.None);
        (await downloader.TryDownloadAsync("koth_y", CancellationToken.None).WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldNotBeNull();
        (first.IsCompleted, second.IsCompleted).ShouldBe((false, false));

        release.SetResult();

        string? landed = await first.WaitAsync(RuleBroken).ConfigureAwait(false);
        (await second.WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBe(landed.ShouldNotBeNull());
        handler.Asked.Count(url => url.Contains("koth_x", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <remarks>A joined download that comes back with nothing leaves the second demo's own server still to ask, and only that.</remarks>
    [Test]
    public async Task Download_AfterAJoinedOneFindsNothing_AsksTheHostsItDidNot()
    {
        byte[] map = FakeBsp(4096, seed: 5);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        UrlHandler handler = new(("https://second.invalid/maps/koth_x.bsp.bz2", Bzip2(map))) { Held = ("example.invalid", release.Task) };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);
        MapWanted wanted = new("koth_x", Md5(map));

        Task<string?> first = downloader.TryDownloadAsync(wanted, CancellationToken.None);
        Task<string?> second = downloader.TryDownloadAsync(
            wanted with { DemoDownloadUrl = new Uri("https://second.invalid/") }, CancellationToken.None);
        release.SetResult();

        (await first.WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldBeNull();
        (await second.WaitAsync(RuleBroken).ConfigureAwait(false)).ShouldNotBeNull();
        handler.Asked.ShouldBe(
        [
            MirrorUrl + "maps/koth_x.bsp.bz2",
            MirrorUrl + "maps/koth_x.bsp",
            "https://second.invalid/maps/koth_x.bsp.bz2",
        ]);
    }

    /// <remarks>Closing the program is the one thing that ends a download, and it leaves nothing under the map's name.</remarks>
    [Test]
    public async Task Download_EndedByTheProgramClosing_LeavesNoFile()
    {
        using CancellationTokenSource closing = new();
        TaskCompletionSource never = new();
        UrlHandler handler = new((MirrorUrl + "maps/koth_x.bsp.bz2", Bzip2(FakeBsp(4096, seed: 5)))) { Held = ("koth_x", never.Task) };
        using MapDownloader downloader = new(new HttpClient(handler), _folder, MirrorUrl);

        Task<string?> download = downloader.TryDownloadAsync(new MapWanted("koth_x"), closing.Token);
        await closing.CancelAsync().ConfigureAwait(false);

        await Should.ThrowAsync<OperationCanceledException>(() => download.WaitAsync(RuleBroken)).ConfigureAwait(false);
        Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    [Test]
    public async Task Download_ThatCannotBeKept_LeavesNoPartialFile()
    {
        // A folder where the map belongs: the write succeeds and the move into place cannot.
        Directory.CreateDirectory(Path.Combine(_folder, "koth_x.bsp"));
        using MapDownloader downloader = Downloader(FakeBsp(4096, seed: 5));

        (await downloader.TryDownloadAsync("koth_x", CancellationToken.None).ConfigureAwait(false)).ShouldBeNull();

        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    /// <summary>How long a test waits before it says the rule it is about does not hold.</summary>
    private static readonly TimeSpan RuleBroken = TimeSpan.FromSeconds(20);

    /// <summary>Makes every note of a host's answer this much older.</summary>
    private void AgeNotes(TimeSpan by)
    {
        foreach (string note in Directory.GetFiles(Path.Combine(_folder, "asked")))
        {
            File.SetLastWriteTimeUtc(note, File.GetLastWriteTimeUtc(note) - by);
        }
    }

    /// <remarks>Only the caller's own cancellation escapes; it is not a miss to carry on from.</remarks>
    [Test]
    public async Task Download_CancelledByTheCaller_Throws()
    {
        using CancellationTokenSource closing = new();
        await closing.CancelAsync().ConfigureAwait(false);
        using MapDownloader downloader = Downloader(FakeBsp(1024));

        await Should.ThrowAsync<OperationCanceledException>(
            () => downloader.TryDownloadAsync("koth_x", closing.Token)).ConfigureAwait(false);
    }

    /// <summary>What a demo says about its map: <c>MapWanted.From</c>, against the two facts it carries.</summary>
    /// <remarks>
    /// **The map hash, never the map CRC.** Finding 43 settled that <c>DemoHost.MapHash</c> is the
    /// field a real map checksums against, on every era, and that <c>MapCrc</c> is a different,
    /// unidentified field. Nothing here builds a <c>DemoHost</c> — the two facts `From` needs are
    /// the hash bytes and the server's ConVars, both cheaply constructed on their own.
    /// </remarks>
    [Test]
    public void From_AMapHashAndAUrl_CarriesBoth()
    {
        byte[] hash = [1, 2, 3, 4];
        ServerConVars server = new();
        server.Apply(new SetConVarMessage(
            [new("sv_downloadurl", "http://fastdl.example/")]));

        MapWanted wanted = MapWanted.From("cp_badlands", hash, server);

        wanted.Name.ShouldBe("cp_badlands");
        wanted.Checksum.ShouldBe(hash);
        wanted.DemoDownloadUrl.ShouldBe(new Uri("http://fastdl.example/"));
    }

    [Test]
    public void From_NoServerConVarsSent_HasNoDownloadUrl()
    {
        MapWanted.From("cp_badlands", mapHash: null, serverConVars: null)
            .DemoDownloadUrl.ShouldBeNull();
    }

    [Test]
    public void From_ADownloadUrlThatIsNotAnAbsoluteAddress_HasNoDownloadUrl()
    {
        // The default is empty (B394) and a server can send anything; only a usable address is kept.
        ServerConVars server = new();
        server.Apply(new SetConVarMessage([new("sv_downloadurl", "not a url")]));

        MapWanted.From("cp_badlands", mapHash: null, server).DemoDownloadUrl.ShouldBeNull();
    }

    private const string MirrorUrl = "https://example.invalid/";

    private MapDownloader Downloader(byte[] response) =>
        new(new HttpClient(new RecordingHandler(response)), _folder, MirrorUrl);

    /// <summary>Bytes that pass the BSP check: the magic, a version, and a lump directory.</summary>
    /// <param name="length">The file's length; at least 3072 when a seed is given.</param>
    /// <param name="seed">Fills lump 1, so two seeds give two maps with different checksums.</param>
    internal static byte[] FakeBsp(int length, byte seed = 0)
    {
        byte[] bytes = new byte[length];
        Encoding.ASCII.GetBytes("VBSP").CopyTo(bytes, 0);
        BitConverter.GetBytes(20).CopyTo(bytes, 4);

        if (seed != 0)
        {
            // Lump 1's directory entry — fileofs, filelen — pointing at 1024 bytes of the seed. Lump 0,
            // the entities, is the one the engine's checksum leaves out, so the content goes in 1.
            // **Past the 1,036-byte header**: magic, version, 64 lumps of 16 bytes, the map revision. A
            // first version put the lump at 1024, inside the header, and the checksum refused it.
            const int Offset = 2048;
            const int Length = 1024;
            BitConverter.GetBytes(Offset).CopyTo(bytes, 8 + 16);
            BitConverter.GetBytes(Length).CopyTo(bytes, 8 + 16 + 4);
            bytes.AsSpan(Offset, Length).Fill(seed);
        }

        return bytes;
    }

    /// <summary>The bytes, bzip2-compressed, as a fast-download server stores a map.</summary>
    private static byte[] Bzip2(byte[] bytes)
    {
        using MemoryStream compressed = new();

        using (BZip2OutputStream writer = new(compressed) { IsStreamOwner = false })
        {
            writer.Write(bytes);
        }

        return compressed.ToArray();
    }

    /// <summary>A map's sixteen-byte checksum, the form a 2013-onward demo records.</summary>
    private static byte[] Md5(byte[] map) => BspMapChecksum.OfMap(map).Md5;

    /// <summary>Answers the URLs it was given and 404 for the rest, recording every request in order.</summary>
    private sealed class UrlHandler(params (string Url, byte[] Body)[] files) : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = files.ToDictionary(
            file => file.Url, file => file.Body, StringComparer.Ordinal);

        public List<string> Asked { get; } = [];

        /// <summary>A host whose name no longer resolves.</summary>
        public string? GoneHost { get; init; }

        /// <summary>A host that answers every request with an error of its own.</summary>
        public string? FailingHost { get; init; }

        /// <summary>Requests whose address holds this text are answered only once the task ends.</summary>
        public (string Text, Task Until) Held { get; init; } = (string.Empty, Task.CompletedTask);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri?.ToString() ?? string.Empty;
            Asked.Add(url);

            if (url.Contains(Held.Text, StringComparison.Ordinal))
            {
                await Held.Until.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (request.RequestUri?.Host == GoneHost)
            {
                throw new HttpRequestException(HttpRequestError.NameResolutionError, "no such host");
            }

            if (request.RequestUri?.Host == FailingHost)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            return _files.TryGetValue(url, out byte[]? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) };
        }
    }

    private sealed class RecordingHandler(byte[] response, HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler
    {
        public string? LastUrl { get; private set; }

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUrl = request.RequestUri?.ToString();
            Requests++;

            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(response),
            });
        }
    }

    /// <summary>Answers each request with the body made for it, or 404 for null.</summary>
    private sealed class ContentHandler(Func<Uri, HttpContent?> body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(request.RequestUri is { } url && body(url) is { } content
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = content }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <summary>Takes every request and answers none; a request ends only when its token does.</summary>
    private sealed class HeldHandler : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            await new TaskCompletionSource().Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>A clock that moves only when it is turned.</summary>
    private sealed class TurnedClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public void Turn(TimeSpan by) => _now += by.Ticks;
    }

    /// <summary>A body of which each read takes a second of the test's clock and brings a set number of bytes.</summary>
    /// <remarks>
    /// **Every read yields**, as a network's does: one that completed at once would run the whole download inside the first call,
    /// and a test's own limit would never be reached with the rule broken.
    /// </remarks>
    /// <param name="clock">The clock.</param>
    /// <param name="bytesPerSecond">What a read brings; no more than a reader asks for.</param>
    /// <param name="content">The whole body, or null for zeroes without end.</param>
    private sealed class DrippingStream(TurnedClock clock, int bytesPerSecond, byte[]? content = null) : MemoryStream
    {
        private int _sent;

        /// <summary>How many seconds have brought something.</summary>
        public int Seconds { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            if (_sent == content?.Length)
            {
                return 0;
            }

            clock.Turn(TimeSpan.FromSeconds(1));
            Seconds++;
            bytesPerSecond.ShouldBeLessThanOrEqualTo(buffer.Length);
            content?.AsMemory(_sent, bytesPerSecond).CopyTo(buffer);
            _sent += bytesPerSecond;
            return bytesPerSecond;
        }
    }

    /// <summary>A body whose first byte never comes; a read ends only when its token does.</summary>
    private sealed class StalledStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await new TaskCompletionSource().Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("the mirror is unreachable");
    }
}

/// <summary>A map by its name alone, as most of these tests want it.</summary>
internal static class MapNames
{
    public static Task<string?> TryDownloadAsync(this MapDownloader downloader, string name, CancellationToken cancellationToken) =>
        downloader.TryDownloadAsync(new MapWanted(name), cancellationToken);

    public static string? Find(this MapLocator locator, string name) => locator.FindAll(name).FirstOrDefault();
}
