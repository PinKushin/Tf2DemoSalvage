using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Finding a map on disk, and fetching one that is not there.</summary>
/// <remarks>
/// **This was four methods inside <c>MainForm</c>** (B188, D90) — `FindMap`, `ReadMapNamed`,
/// `DownloadMapAsync` and the downloader's lifetime. A window has no business knowing Steam's
/// directory layout, and still less that a missing map can be fetched over HTTP.
/// </remarks>
public sealed class MapProviderTests
{
    [Test]
    public void Locate_WhenNoFolderHoldsIt_ReturnsNull()
    {
        using MapProvider maps = Provider(TempFolder());

        maps.Locate("cp_badlands").ShouldBeNull();
    }

    [Test]
    public void Locate_WhenOurFolderHoldsIt_FindsIt()
    {
        // **A control against the test above passing for the wrong reason.** A `Locate` that always
        // returned null would satisfy the missing-map case perfectly; only a present map can tell
        // "searched and found nothing" from "never searched".
        string folder = TempFolder();
        using MapProvider maps = Provider(folder);

        string expected = Path.Combine(folder, "cp_badlands.bsp");
        File.WriteAllBytes(expected, [0x56, 0x42, 0x53, 0x50]);

        maps.Locate("cp_badlands").ShouldBe(expected);
    }

    [Test]
    public void Locate_WithAWhitespaceDownloadsFolder_ReturnsNullRatherThanThrowing()
    {
        // `MapLocator` refuses an unusable downloads folder with `ArgumentException`. A viewer must
        // still open a demo — it just cannot find the map that way — so this is handled rather than
        // propagated. The library path is one that does not exist, which the locator accepts, so
        // only the folder can be what throws (an empty library is accepted too since B890).
        using MapProvider maps = new(
            steamLibraryFile: Path.Combine(TempFolder(), "libraryfolders.vdf"), ownMapsFolder: "   ", () => Downloader(TempFolder()));

        maps.Locate("cp_badlands").ShouldBeNull();
    }

    /// <summary>
    /// **B890**: with no Steam root named, <see cref="MapProvider.SteamLibraryFile"/> is the empty string, which is
    /// passed here as the plain string it is (no seam for <c>ProgramFilesX86</c> needed). The game folder's own
    /// <c>maps</c> holds the map, so the viewer's search must find it (D203). Before the fix `MapLocator`'s constructor
    /// refused the empty library path and `Locate` answered null before that folder was searched; this failed then
    /// (seen 2026-11-27).
    /// </summary>
    [Test]
    public void Locate_WithNoSteamLibraryNamed_StillSearchesTheGameFolder()
    {
        string tf = TempFolder();
        string expected = Path.Combine(Directory.CreateDirectory(Path.Combine(tf, "maps")).FullName, "cp_badlands.bsp");
        File.WriteAllBytes(expected, BspHeader);

        using MapProvider maps = new(steamLibraryFile: string.Empty, TempFolder(), () => Downloader(TempFolder()), () => tf);

        maps.Locate("cp_badlands").ShouldBe(expected);
    }

    /// <summary>
    /// **B890's second half: our downloads are searched with no Steam library named, too.** No game folder holds the
    /// map, so only the downloads folder can answer. Before the fix the constructor's refusal stopped the search before
    /// it reached this folder, so a map already downloaded was not found and the load drew no world.
    /// </summary>
    [Test]
    public void Locate_WithNoSteamLibraryNamed_StillSearchesOurDownloads()
    {
        string ours = TempFolder();
        string expected = Path.Combine(ours, "cp_badlands.bsp");
        File.WriteAllBytes(expected, BspHeader);

        using MapProvider maps = new(steamLibraryFile: string.Empty, ours, () => Downloader(TempFolder()), () => null);

        maps.Locate("cp_badlands").ShouldBe(expected);
    }

    [Test]
    public async Task FetchAsync_WhenTheDownloadFails_ReportsTheDownloadersOwnDescription()
    {
        // **The message comes from `MapDownloader.DescribeFailure`, not from here.** It names the
        // map and where it was looked for, and duplicating that wording in the presenter is how two
        // messages drift apart until one of them is wrong.
        using MapProvider maps = Provider(TempFolder(), HttpStatusCode.NotFound);

        MapFetch fetch = await maps.FetchAsync(new MapWanted("cp_badlands"), CancellationToken.None)
            .ConfigureAwait(false);

        fetch.Path.ShouldBeNull();
        fetch.Status.ShouldContain("cp_badlands");
    }

    [Test]
    public async Task FetchAsync_WhenTheDownloadSucceeds_ReturnsWhereItLanded()
    {
        using MapProvider maps = Provider(TempFolder(), HttpStatusCode.OK);

        MapFetch fetch = await maps.FetchAsync(new MapWanted("cp_badlands"), CancellationToken.None)
            .ConfigureAwait(false);

        fetch.Path.ShouldNotBeNull();
        File.Exists(fetch.Path).ShouldBeTrue("a fetched map has to actually be on disk");
    }

    [Test]
    public async Task FetchAsync_CalledTwice_BuildsOneDownloader()
    {
        // The view held `_downloader ??= MapDownloader.Create(...)` and disposed it once. That
        // lifetime moved here, and a provider building a fresh `HttpClient` per fetch would leak
        // sockets invisibly — every fetch would still succeed.
        string folder = TempFolder();
        int built = 0;

        using MapProvider maps = new(
            Path.Combine(folder, "libraryfolders.vdf"),
            folder,
            () =>
            {
                built++;
                return Downloader(folder);
            });

        await maps.FetchAsync(new MapWanted("cp_badlands"), CancellationToken.None).ConfigureAwait(false);
        await maps.FetchAsync(new MapWanted("cp_granary"), CancellationToken.None).ConfigureAwait(false);

        built.ShouldBe(1);
    }

    [Test]
    public void GameFolder_WithNoSteamLibraryFile_ReturnsNullRatherThanThrowing()
    {
        // Same contract as `Locate`, and it catches one exception more: this walks library folders
        // and reads what it finds, so the disk can fail underneath it. A viewer with no TF2 install
        // still opens demos — it just loses the stock textures.
        using MapProvider maps = Provider(TempFolder());

        maps.GameFolder().ShouldBeNull();
    }

    [Test]
    public void Find_WithNoGameInstalled_SaysSoRatherThanBlamingTheMap()
    {
        // **The owner's requirement, 2026-08-26:** *"the user has to point us to their tf2 folder
        // before we can do anything, and the program cant crash because its missing it must just
        // error and mention it"*.
        //
        // `Locate` answers null for two different facts — the map is absent from a known install,
        // and the install is not known at all — so the viewer reported "cp_badlands is not
        // installed; fetching it" and started a DOWNLOAD when the real problem was that nobody had
        // said where TF2 is. Telling someone the wrong cause is worse than telling them nothing,
        // and downloading a map into a game you cannot find helps no one.
        using MapProvider maps = Provider(TempFolder());

        MapSearch found = maps.Find("cp_badlands");

        found.Outcome.ShouldBe(MapOutcome.NoGame);
        found.Path.ShouldBeNull();
    }

    [Test]
    public void Find_WithTheGameInstalledButNoSuchMap_BlamesTheMap()
    {
        // **The control, and the reason this is not just a renamed `Locate`.** With an install
        // present a missing map really IS a missing map, and downloading it is the right answer —
        // so the two outcomes have to be distinguishable rather than merged into one safe message.
        string folder = TempFolder();

        InstallTf2(folder);

        using MapProvider maps = Provider(folder);

        maps.Find("cp_badlands").Outcome.ShouldBe(MapOutcome.NotInstalled);
    }

    [Test]
    public void Find_WithTheMapPresent_HandsBackItsPath()
    {
        string folder = TempFolder();

        File.WriteAllBytes(
            Path.Combine(InstallTf2(folder), "cp_badlands.bsp"), BspHeader);

        using MapProvider maps = Provider(folder);

        MapSearch found = maps.Find("cp_badlands");

        found.Outcome.ShouldBe(MapOutcome.Found);
        found.Path.ShouldNotBeNull();
    }

    /// <summary>Lays out a TF2 install Steam's locator will actually find.</summary>
    /// <param name="folder">The library root.</param>
    /// <returns>The <c>tf/maps</c> folder.</returns>
    /// <remarks>
    /// **Both halves are required and the first draft had neither right.** `MapLocator` walks
    /// <c>steamapps/common/Team Fortress 2/tf/maps</c> under each library, and a library only counts
    /// if `libraryfolders.vdf` names app id **440** inside it — a `"path"` alone registers nothing.
    /// A fixture that cannot satisfy the code under test measures nothing, which is the same mistake
    /// <see cref="BspHeader"/> was written to avoid.
    /// </remarks>
    private static string InstallTf2(string folder)
    {
        string maps = Path.Combine(
            folder, "steamapps", "common", "Team Fortress 2", "tf", "maps");

        Directory.CreateDirectory(maps);

        File.WriteAllText(
            Path.Combine(folder, "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\""
            + folder.Replace(@"\", @"\\", StringComparison.Ordinal)
            + "\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"440\"\t\t\"1\"\n\t\t}\n\t}\n}\n");

        return maps;
    }

    /// <remarks>
    /// **TF2_FOLDER is a full override (owner, 2026-10-02, D203):** the resolver's game folder is
    /// the one answer for maps as well as archives and configs, so a folder that Steam's library
    /// list does not name is still searched. The library file here is empty on purpose.
    /// </remarks>
    [Test]
    public void GameFolder_WithAResolvedFolder_IsThatFolder()
    {
        string tf = TempFolder();
        using MapProvider maps = new(
            Path.Combine(TempFolder(), "libraryfolders.vdf"), TempFolder(), () => Downloader(tf), () => tf);

        maps.GameFolder().ShouldBe(tf);
    }

    [Test]
    public void Locate_WithAResolvedFolderHoldingTheMap_FindsItUnderItsMaps()
    {
        string tf = TempFolder();
        string expected = Path.Combine(Directory.CreateDirectory(Path.Combine(tf, "maps")).FullName, "cp_badlands.bsp");
        File.WriteAllBytes(expected, [0x56, 0x42, 0x53, 0x50]);
        using MapProvider maps = new(
            Path.Combine(TempFolder(), "libraryfolders.vdf"), TempFolder(), () => Downloader(tf), () => tf);

        maps.Locate("cp_badlands").ShouldBe(expected);
    }

    [Test]
    public void Find_WithAResolvedFolderLackingTheMap_IsNotInstalledRatherThanNoGame()
    {
        string tf = TempFolder();
        using MapProvider maps = new(
            Path.Combine(TempFolder(), "libraryfolders.vdf"), TempFolder(), () => Downloader(tf), () => tf);

        maps.Find("cp_badlands").Outcome.ShouldBe(MapOutcome.NotInstalled);
    }

    [Test]
    public void Construct_WithoutADownloader_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => new MapProvider("a", "b", downloader: null!));
    }

    /// <remarks>
    /// **The control against every checksum test below**, and why <c>Find</c> without one must
    /// still trust whatever copy is on disk: a demo that never carried a checksum (or
    /// one where the checksum was never asked) has to keep playing against the install it finds.
    /// </remarks>
    [Test]
    public void Find_WithNoChecksumAsked_TrustsWhateverIsThere()
    {
        string folder = TempFolder();

        File.WriteAllBytes(Path.Combine(InstallTf2(folder), "cp_badlands.bsp"), BspHeader);

        using MapProvider maps = Provider(folder);

        MapSearch found = maps.Find("cp_badlands");

        found.Outcome.ShouldBe(MapOutcome.Found);
        found.VersionMismatch.ShouldBeFalse();
    }

    [Test]
    public void Find_WithTheRecordedChecksum_IsNotAMismatch()
    {
        string folder = TempFolder();
        byte[] map = FakeMap(seed: 7);

        File.WriteAllBytes(Path.Combine(InstallTf2(folder), "cp_badlands.bsp"), map);

        using MapProvider maps = Provider(folder);

        MapSearch found = maps.Find("cp_badlands", Md5(map));

        found.Outcome.ShouldBe(MapOutcome.Found);
        found.VersionMismatch.ShouldBeFalse();
    }

    [Test]
    public void Find_WithAnotherVersionsChecksum_IsAMismatchButStillFound()
    {
        // **Still `Found`, with its path, because a mismatched copy is the fallback if nothing else
        // has the recorded version (D162)** — "unless we cant find the map or changed data".
        string folder = TempFolder();
        byte[] installed = FakeMap(seed: 7);

        File.WriteAllBytes(Path.Combine(InstallTf2(folder), "cp_badlands.bsp"), installed);

        using MapProvider maps = Provider(folder);

        MapSearch found = maps.Find("cp_badlands", Md5(FakeMap(seed: 9)));

        found.Outcome.ShouldBe(MapOutcome.Found);
        found.Path.ShouldNotBeNull();
        found.VersionMismatch.ShouldBeTrue();
    }

    [Test]
    public async Task FetchAsync_WithAMapWantedCarryingAChecksum_RefusesAMirrorThatServesAnotherVersion()
    {
        byte[] wrong = FakeMap(seed: 1);
        string folder = TempFolder();

        using MapProvider maps = new(
            Path.Combine(folder, "libraryfolders.vdf"),
            folder,
            () => new MapDownloader(
                new HttpClient(new UrlHandler((MirrorUrl + "maps/cp_badlands.bsp", wrong))),
                folder,
                MirrorUrl));

        // A checksum that is not `wrong`'s — no map on this mirror can satisfy it.
        MapWanted wanted = new("cp_badlands", Md5(FakeMap(seed: 2)));

        MapFetch first = await maps.FetchAsync(wanted, CancellationToken.None).ConfigureAwait(false);

        first.Path.ShouldBeNull("the only file the mirror served was another version");
        Directory.GetFiles(folder, "*.bsp*", SearchOption.AllDirectories).ShouldBeEmpty();
    }

    /// <remarks>
    /// **The owner's requirement (2026-10-05): the fetch starts as soon as the map name is decoded from the header**, in
    /// parallel with the rest of the load. The file here IS only a header — no command stream at all — so a prepare that
    /// waited on the decode, or read anything past byte 1072, could not produce this map.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_OnAFileThatIsOnlyAHeader_FetchesTheMapTheHeaderNames()
    {
        string folder = TempFolder();
        UrlHandler mirror = new((MirrorUrl + "maps/cp_fake.bsp", FakeMap(seed: 3)));
        using MapProvider maps = MirrorProvider(folder, mirror);
        List<string> announced = [];

        MapFetch fetch = await maps.PrepareAsync(HeaderOnlyDemo("cp_fake"), announced.Add, CancellationToken.None)
            .ConfigureAwait(false);

        announced.ShouldBe(["cp_fake"]);
        fetch.Path.ShouldBe(Path.Combine(folder, "cp_fake.bsp"));
        (await File.ReadAllBytesAsync(fetch.Path!).ConfigureAwait(false)).ShouldBe(FakeMap(seed: 3));
    }

    /// <remarks>The control for the test above: a map already on disk costs no request and announces no fetch.</remarks>
    [Test]
    public async Task PrepareAsync_WithTheMapAlreadyInTheCache_FetchesNothing()
    {
        string folder = TempFolder();
        string cached = Path.Combine(folder, "cp_fake.bsp");
        await File.WriteAllBytesAsync(cached, FakeMap(seed: 4)).ConfigureAwait(false);
        UrlHandler mirror = new((MirrorUrl + "maps/cp_fake.bsp", FakeMap(seed: 3)));
        using MapProvider maps = MirrorProvider(folder, mirror);
        List<string> announced = [];

        MapFetch fetch = await maps.PrepareAsync(HeaderOnlyDemo("cp_fake"), announced.Add, CancellationToken.None)
            .ConfigureAwait(false);

        fetch.Path.ShouldBe(cached);
        announced.ShouldBeEmpty();
        mirror.Requests.ShouldBe(0);
    }

    /// <remarks>
    /// **The synchronous load's map is the one on disk, never a download** (B873 review 2, item 12): `Installed` names the
    /// cached map and makes no request; a map not on disk is null, still with no request; and a file that is no demo is
    /// null rather than a throw, the decode reporting it.
    /// </remarks>
    [Test]
    public async Task Installed_ADemosMapOnDiskOrNot_IsItsPathOrNullWithNoRequest()
    {
        string folder = TempFolder();
        string cached = Path.Combine(folder, "cp_fake.bsp");
        await File.WriteAllBytesAsync(cached, FakeMap(seed: 4)).ConfigureAwait(false);
        UrlHandler mirror = new((MirrorUrl + "maps/cp_other.bsp", FakeMap(seed: 3)));
        using MapProvider maps = MirrorProvider(folder, mirror);
        string notADemo = Path.Combine(folder, "broken.dem");
        await File.WriteAllTextAsync(notADemo, "version https://git-lfs.github.com/spec/v1").ConfigureAwait(false);

        maps.Installed(HeaderOnlyDemo("cp_fake")).ShouldBe(new MapFetch(cached, string.Empty));
        maps.Installed(HeaderOnlyDemo("cp_other")).Path.ShouldBeNull();
        maps.Installed(notADemo).Path.ShouldBeNull();
        mirror.Requests.ShouldBe(0);
    }

    /// <remarks>
    /// **The folder fetched into is the folder searched — one place.** The map read after a fetch goes through
    /// <c>Find</c>, not the fetch's own path, so a cache the locator does not search would fetch, succeed and draw nothing.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_AfterAFetch_FindLocatesTheFetchedFile()
    {
        string folder = TempFolder();
        using MapProvider maps = MirrorProvider(folder, new UrlHandler((MirrorUrl + "maps/cp_fake.bsp", FakeMap(seed: 5))));

        MapFetch fetch = await maps.PrepareAsync(HeaderOnlyDemo("cp_fake"), _ => { }, CancellationToken.None)
            .ConfigureAwait(false);

        maps.Find("cp_fake").Path.ShouldBe(fetch.Path.ShouldNotBeNull());
    }

    /// <remarks>
    /// **An installed map of another version is replaced by the recorded one** (B894): a Valve map keeps its name across
    /// updates, so the name finds today's file and only the demo's own hash finds the one it was recorded on.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_WithAnotherVersionInstalled_FetchesTheRecordedOne()
    {
        string folder = TempFolder();
        await File.WriteAllBytesAsync(Path.Combine(InstallTf2(folder), RecordedMap + ".bsp"), FakeMap(seed: 1)).ConfigureAwait(false);
        byte[] recorded = FakeMap(seed: 2);
        UrlHandler mirror = new((MirrorUrl + "maps/" + RecordedMap + ".bsp", recorded));
        using MapProvider maps = MirrorProvider(folder, mirror);
        string demo = RecordedDemo(Md5(recorded));

        MapFetch fetch = await maps.PrepareAsync(demo, _ => { }, CancellationToken.None).ConfigureAwait(false);

        (await File.ReadAllBytesAsync(fetch.Path.ShouldNotBeNull()).ConfigureAwait(false)).ShouldBe(recorded);
        fetch.Status.ShouldBeEmpty();

        // Found again, by both loads, with no second request: the versioned file beats the game folder's plain name.
        int asked = mirror.Requests;
        (await maps.PrepareAsync(demo, _ => { }, CancellationToken.None).ConfigureAwait(false)).Path.ShouldBe(fetch.Path);
        maps.Installed(demo).ShouldBe(fetch);
        mirror.Requests.ShouldBe(asked);
    }

    /// <remarks>
    /// **The fallback says so** (B894, D162): TF2 plays a demo on a differing map without a word (engine.dll x64
    /// `0x18008bf10` refuses only while not playing back), so the installed map is drawn and the notice is ours.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_WithTheRecordedVersionNowhere_FallsBackToTheInstalledOneAndSaysSo()
    {
        string folder = TempFolder();
        string installed = Path.Combine(InstallTf2(folder), RecordedMap + ".bsp");
        await File.WriteAllBytesAsync(installed, FakeMap(seed: 1)).ConfigureAwait(false);
        using MapProvider maps = MirrorProvider(folder, new UrlHandler());
        string demo = RecordedDemo(Md5(FakeMap(seed: 2)));

        MapFetch fetch = await maps.PrepareAsync(demo, _ => { }, CancellationToken.None).ConfigureAwait(false);

        fetch.ShouldBe(new MapFetch(installed, MapProvider.AnotherVersion(RecordedMap)));
        maps.Installed(demo).ShouldBe(fetch);
    }

    /// <remarks>
    /// **With no copy here at all, the version a source has is drawn** rather than no world: the salvage case, a machine
    /// without TF2. It lands under the plain name, says it is another version, and the next open says so again.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_WithNoCopyHereAndOnlyAnotherVersionOnTheMirror_DrawsItAndSaysSo()
    {
        string folder = TempFolder();
        UrlHandler mirror = new((MirrorUrl + "maps/" + RecordedMap + ".bsp", FakeMap(seed: 1)));
        using MapProvider maps = MirrorProvider(folder, mirror);
        string demo = RecordedDemo(Md5(FakeMap(seed: 2)));

        MapFetch fetch = await maps.PrepareAsync(demo, _ => { }, CancellationToken.None).ConfigureAwait(false);

        fetch.ShouldBe(new MapFetch(Path.Combine(folder, RecordedMap + ".bsp"), MapProvider.AnotherVersion(RecordedMap)));
        maps.Installed(demo).ShouldBe(fetch);
    }

    /// <remarks>The control: a newer demo of the same name is on the installed map, and nothing is asked or said.</remarks>
    [Test]
    public async Task PrepareAsync_WithTheRecordedVersionInstalled_FetchesNothingAndSaysNothing()
    {
        string folder = TempFolder();
        string installed = Path.Combine(InstallTf2(folder), RecordedMap + ".bsp");
        byte[] map = FakeMap(seed: 1);
        await File.WriteAllBytesAsync(installed, map).ConfigureAwait(false);
        UrlHandler mirror = new();
        using MapProvider maps = MirrorProvider(folder, mirror);

        MapFetch fetch = await maps.PrepareAsync(RecordedDemo(Md5(map)), _ => { }, CancellationToken.None).ConfigureAwait(false);

        fetch.ShouldBe(new MapFetch(installed, string.Empty));
        mirror.Requests.ShouldBe(0);
    }

    /// <remarks>The recording server's own `sv_downloadurl` is asked, which D162 puts first, before the mirror.</remarks>
    [Test]
    public async Task PrepareAsync_ADemoNamingItsOwnServer_FetchesFromIt()
    {
        string folder = TempFolder();
        byte[] recorded = FakeMap(seed: 2);
        UrlHandler hosts = new(("https://server.invalid/tf/maps/" + RecordedMap + ".bsp", recorded));
        using MapProvider maps = MirrorProvider(folder, hosts);

        MapFetch fetch = await maps
            .PrepareAsync(RecordedDemo(Md5(recorded), "https://server.invalid/tf"), _ => { }, CancellationToken.None)
            .ConfigureAwait(false);

        fetch.Path.ShouldNotBeNull();
        hosts.Requests.ShouldBe(2, "the server's .bz2, then its plain file, and the mirror never");
    }

    /// <remarks>An earlier download under the plain name can be the recorded version while the game holds a newer one.</remarks>
    [Test]
    public void Find_TheRecordedVersionBehindAnotherOne_IsFoundInTheLaterFolder()
    {
        string folder = TempFolder();
        File.WriteAllBytes(Path.Combine(InstallTf2(folder), "cp_badlands.bsp"), FakeMap(seed: 7));
        string ours = Path.Combine(folder, "cp_badlands.bsp");
        File.WriteAllBytes(ours, FakeMap(seed: 9));
        using MapProvider maps = Provider(folder);

        maps.Find("cp_badlands", Md5(FakeMap(seed: 9))).ShouldBe(new MapSearch(MapOutcome.Found, ours));
    }

    /// <remarks>
    /// **A file is the version its bytes say, not the one its name says**: a damaged download under the right name is
    /// passed over, and fetched again.
    /// </remarks>
    [Test]
    public async Task PrepareAsync_WithADamagedVersionedFile_FetchesItAgain()
    {
        string folder = TempFolder();
        byte[] recorded = FakeMap(seed: 2);
        string versioned = Path.Combine(folder, RecordedMap + "." + Convert.ToHexString(Md5(recorded)) + ".bsp");
        await File.WriteAllBytesAsync(versioned, FakeMap(seed: 3)).ConfigureAwait(false);
        using MapProvider maps = MirrorProvider(folder, new UrlHandler((MirrorUrl + "maps/" + RecordedMap + ".bsp", recorded)));

        MapFetch fetch = await maps.PrepareAsync(RecordedDemo(Md5(recorded)), _ => { }, CancellationToken.None).ConfigureAwait(false);

        fetch.Path.ShouldBe(versioned);
        (await File.ReadAllBytesAsync(versioned).ConfigureAwait(false)).ShouldBe(recorded);
    }

    /// <summary>The map every <see cref="Core.Tests.SyntheticDemo"/> header names.</summary>
    private const string RecordedMap = "cp_process_final";

    /// <summary>A demo recorded on the map with this hash, by a server that may name its own download address.</summary>
    private static string RecordedDemo(byte[] mapHash, string? downloadUrl = null, ushort protocol = Core.Tests.SyntheticDemo.DefaultProtocol)
    {
        string path = Path.Combine(TempFolder(), "recorded.dem");
        File.WriteAllBytes(path, Core.Tests.SyntheticDemo.Containing(
            protocol,
            Core.Tests.SyntheticDemo.ServerInfo(mapHash, protocol),
            new SetConVarMessage([new("sv_downloadurl", downloadUrl ?? string.Empty)])));

        return path;
    }

    /// <remarks>
    /// **The open after a miss waits for nobody** (B894 review 1): not when an installed copy of another version was drawn,
    /// nor when that other version was itself fetched because there was no copy. Nothing says a fetch began.
    /// </remarks>
    /// <param name="installed">Whether another version is installed.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PrepareAsync_TheOpenAfterAMiss_AsksNobodyAndAnnouncesNothing(bool installed)
    {
        string folder = TempFolder();
        string maps = InstallTf2(folder);

        if (installed)
        {
            await File.WriteAllBytesAsync(Path.Combine(maps, RecordedMap + ".bsp"), FakeMap(seed: 1)).ConfigureAwait(false);
        }

        UrlHandler mirror = new((MirrorUrl + "maps/" + RecordedMap + ".bsp", FakeMap(seed: 3)));
        using MapProvider provider = MirrorProvider(folder, mirror);
        string demo = RecordedDemo(Md5(FakeMap(seed: 2)));
        List<string> announced = [];

        MapFetch first = await provider.PrepareAsync(demo, announced.Add, CancellationToken.None).ConfigureAwait(false);
        int asked = mirror.Requests;
        MapFetch second = await provider.PrepareAsync(demo, announced.Add, CancellationToken.None).ConfigureAwait(false);

        second.ShouldBe(first);
        second.Status.ShouldBe(MapProvider.AnotherVersion(RecordedMap));
        mirror.Requests.ShouldBe(asked);
        announced.ShouldBe([RecordedMap]);
    }

    /// <remarks>
    /// **A demo before 2013 records four bytes**, the CRC without its closing complement (finding 43), and the same map answers
    /// to it. The control is another map, which does not.
    /// </remarks>
    [Test]
    public void Installed_ADemoWithAFourByteHash_IsMatchedByIt()
    {
        string folder = TempFolder();
        string path = Path.Combine(InstallTf2(folder), RecordedMap + ".bsp");
        File.WriteAllBytes(path, FakeMap(seed: 1));
        using MapProvider maps = MirrorProvider(folder, new UrlHandler());

        maps.Installed(RecordedDemo(Crc(seed: 1), protocol: 15)).ShouldBe(new MapFetch(path, string.Empty));
        maps.Installed(RecordedDemo(Crc(seed: 2), protocol: 15)).ShouldBe(new MapFetch(path, MapProvider.AnotherVersion(RecordedMap)));

        static byte[] Crc(byte seed) => BitConverter.GetBytes(~BspMapChecksum.OfMap(FakeMap(seed)).Crc);
    }

    /// <remarks>
    /// **A signon cut short or filled with nonsense costs the demo its map's version and nothing more** (B894 review 1): the
    /// header still names the map. The nonsense is said in the log; a cut is an ordinary end of file.
    /// </remarks>
    /// <param name="nonsense">Whether the signon is damaged rather than cut.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task Installed_ADemoWhoseSignonCannotBeRead_IsFoundByName(bool nonsense)
    {
        string folder = TempFolder();
        string path = Path.Combine(InstallTf2(folder), RecordedMap + ".bsp");
        await File.WriteAllBytesAsync(path, FakeMap(seed: 1)).ConfigureAwait(false);
        string demo = RecordedDemo(Md5(FakeMap(seed: 2)));
        byte[] bytes = await File.ReadAllBytesAsync(demo).ConfigureAwait(false);
        int signon = Tf2DemoSalvage.Core.Container.DemoHeader.SizeBytes;

        if (nonsense)
        {
            bytes.AsSpan(signon, 4).Fill(0xEE);
        }

        await File.WriteAllBytesAsync(demo, nonsense ? bytes : bytes[..(signon + 90)]).ConfigureAwait(false);
        using MapProvider maps = MirrorProvider(folder, new UrlHandler());
        CountingLog log = new();

        maps.Installed(demo, log).ShouldBe(new MapFetch(path, string.Empty));
        log.Lines.ShouldBe(nonsense ? 1 : 0);
    }

    private sealed class CountingLog : ILogger
    {
        public int Lines { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines++;
    }

    [Test]
    public async Task PrepareAsync_OnAFileThatIsNotADemo_ReportsInsteadOfThrowing()
    {
        string folder = TempFolder();
        string notADemo = Path.Combine(folder, "pointer.dem");
        await File.WriteAllTextAsync(notADemo, "version https://git-lfs.github.com/spec/v1\n").ConfigureAwait(false);
        UrlHandler mirror = new();
        using MapProvider maps = MirrorProvider(folder, mirror);

        MapFetch fetch = await maps.PrepareAsync(notADemo, _ => { }, CancellationToken.None).ConfigureAwait(false);

        fetch.Path.ShouldBeNull();
        fetch.Status.ShouldContain("pointer.dem");
        mirror.Requests.ShouldBe(0);
    }

    /// <summary>A demo file of exactly one header naming <paramref name="map"/>, and nothing after it.</summary>
    private static string HeaderOnlyDemo(string map)
    {
        byte[] header = new byte[Tf2DemoSalvage.Core.Container.DemoHeader.SizeBytes];
        "HL2DEMO\0"u8.CopyTo(header);
        BitConverter.GetBytes(3).CopyTo(header, 8);
        BitConverter.GetBytes(24).CopyTo(header, 12);
        System.Text.Encoding.ASCII.GetBytes(map).CopyTo(header, 536);

        string path = Path.Combine(TempFolder(), "header-only.dem");
        File.WriteAllBytes(path, header);

        return path;
    }

    private static MapProvider MirrorProvider(string folder, UrlHandler mirror) =>
        new(
            Path.Combine(folder, "libraryfolders.vdf"),
            folder,
            () => new MapDownloader(new HttpClient(mirror), folder, MirrorUrl));

    /// <summary>A mirror URL nothing real answers; the handler stands in for it.</summary>
    private const string MirrorUrl = "https://example.invalid/";

    /// <summary>Answers a fixed URL and 404 for anything else — the <c>.bsp.bz2</c> attempt included.</summary>
    private sealed class UrlHandler(params (string Url, byte[] Body)[] files) : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = files.ToDictionary(
            file => file.Url, file => file.Body, StringComparer.Ordinal);

        /// <summary>How many requests reached this mirror.</summary>
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            string url = request.RequestUri?.ToString() ?? string.Empty;

            return Task.FromResult(_files.TryGetValue(url, out byte[]? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new ByteArrayContent([]) });
        }
    }

    /// <summary>A map with real lump content, so two seeds give two different checksums.</summary>
    private static byte[] FakeMap(byte seed)
    {
        byte[] bytes = new byte[4096];
        BspHeader.CopyTo(bytes, 0);

        const int Offset = 2048;
        const int Length = 1024;
        BitConverter.GetBytes(Offset).CopyTo(bytes, 8 + 16);
        BitConverter.GetBytes(Length).CopyTo(bytes, 8 + 16 + 4);
        bytes.AsSpan(Offset, Length).Fill(seed);

        return bytes;
    }

    /// <summary>A map's checksum, the form a 2013-onward demo records — and the only one <c>MapHash</c>
    /// carries that this project's own research has confirmed (finding 43).</summary>
    private static byte[] Md5(byte[] map) => BspMapChecksum.OfMap(map).Md5;

    /// <summary>A folder nothing else is using.</summary>
    private static string TempFolder()
    {
        string folder = Path.Combine(
            Path.GetTempPath(),
            "tf2ds-maps-" + Guid.NewGuid().ToString("N")[..8]);

        Directory.CreateDirectory(folder);

        return folder;
    }

    private static MapProvider Provider(
        string folder, HttpStatusCode status = HttpStatusCode.NotFound) =>
        new(Path.Combine(folder, "libraryfolders.vdf"), folder, () => Downloader(folder, status));

    private static MapDownloader Downloader(
        string folder, HttpStatusCode status = HttpStatusCode.NotFound) =>
        new(new HttpClient(new StubHandler(status)), folder);

    /// <summary>A BSP header the downloader will accept: `VBSP` and version 20.</summary>
    /// <remarks>
    /// **Not four arbitrary bytes.** `MapDownloader.LooksLikeBsp` requires eight bytes, the `VBSP`
    /// magic, and a version in 17..21 — so a shorter or wrongly-versioned body is rejected and the
    /// success path never runs. A stub that cannot satisfy the code under test measures nothing,
    /// and the first draft of this file made exactly that mistake.
    /// </remarks>
    private static readonly byte[] BspHeader =
        [0x56, 0x42, 0x53, 0x50, 0x14, 0x00, 0x00, 0x00];

    /// <summary>Answers every request the same way, with no network behind it.</summary>
    private sealed class StubHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new ByteArrayContent(BspHeader),
            });
    }
}
