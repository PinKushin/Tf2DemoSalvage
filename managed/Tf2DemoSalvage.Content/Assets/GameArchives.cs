using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using Tf2DemoSalvage.Core.Diagnostics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// Everywhere the game's content can live, searched in the order the engine searches it.
/// </summary>
/// <remarks>
/// **VPK is not the only answer, and for old content it is the wrong one.** Source shipped its
/// content in Steam's GCF caches until Valve moved TF2 to VPK around 2013, and loose files have
/// worked the whole time. So the search covers all the shapes that still exist on a real machine:
///
/// | Where | Why |
/// |---|---|
/// | <c>tf/custom/*/materials</c> | where custom content goes today, and it OVERRIDES the game |
/// | <c>tf/materials</c> | loose files, including anything extracted from a pre-VPK install |
/// | <c>tf/*_dir.vpk</c> | the modern archives |
/// | <c>hl2/</c> and <c>hl2/*_dir.vpk</c> | what TF2's own gameinfo.txt mounts after its own |
///
/// That order is the engine's: custom beats loose, loose beats packed. A viewer that searched the
/// VPKs first would show the stock texture where the game shows the user's replacement.
///
/// **GCF is not read.** Extracting one needs a Steam cache format that has not shipped in over a
/// decade, and a machine with GCF-era content also has the files loose or has since been updated.
/// If a case ever turns up, the loose-file path is where it would be handled.
///
/// Opening the archives is not free — a 1.5 MB directory tree and a 2.4 MB one — and nothing about
/// them changes between maps, so they are read once and kept.
///
/// **This lives in <c>Content</c> rather than in the viewer, and it used to sit inside
/// <c>MapAssets.cs</c>.** Every other reader of the game's files is here — <see cref="VpkArchive"/>,
/// <see cref="GameSearchPath"/>, <see cref="VmtMaterial"/>, <see cref="VtfTexture"/> — and this is
/// the type that finds the file for all of them. It was in the viewer only because the viewer
/// happened to need it first. Sound needs it now too, and the viewer is due to be rebuilt around
/// MVP (D54), which is a poor moment for a content reader to be embedded in a form's dependency
/// graph.
/// </remarks>
public sealed class GameArchives
{
    /// <summary>Every place to look, in the order the game declares them.</summary>
    /// <remarks>
    /// **One ordered list rather than folders-then-archives**, because gameinfo.txt interleaves
    /// them and the order IS the priority. TF2 lists tf/custom/* first, then its VPKs, then the
    /// loose mod folder — so a VPK beats a loose file in tf/, which is the opposite of the
    /// folklore and is what the file says. Searching all folders before all archives, as this did,
    /// silently inverts that for anyone with content extracted into tf/.
    ///
    /// **And the folklore is half right, which is why it survives.** A custom HUD does override the
    /// game's copy — because it lives in <c>tf/custom/</c>, which the file lists FIRST, above the
    /// archives. Loose files dropped into <c>tf/</c> itself are listed LAST and do not. One file,
    /// both behaviours, and no contradiction once it is read rather than recalled.
    /// </remarks>
    private readonly List<(string Path, VpkArchive? Archive)> _sources = [];

    private GameArchives(IEnumerable<(string Path, VpkArchive? Archive)> sources) =>
        _sources.AddRange(sources);

    /// <summary>Whether nothing at all was found.</summary>
    public bool IsEmpty => _sources.Count == 0;

    /// <summary>How many loose content folders are being searched.</summary>
    public int FolderCount => _sources.Count(source => source.Archive is null);

    /// <summary>Opens the game's content, wherever it lives.</summary>
    /// <param name="gameFolder">The <c>tf</c> folder of a TF2 install, or null.</param>
    /// <param name="log">
    /// Where to report what was found, as (area, message). Null discards it.
    /// </param>
    /// <returns>The content sources, empty when the game is not installed.</returns>
    /// <remarks>
    /// **A missing install is not an error.** Someone reviewing demos on a machine without TF2 gets
    /// the map's own content and untextured stock surfaces, which is worse than the alternative and
    /// far better than a viewer that refuses to open anything.
    ///
    /// **The log is injected rather than called directly**, because this used to write to the
    /// viewer's own <c>ViewerLog</c> and that is the one thing here that was genuinely viewer-shaped.
    /// The viewer passes its writer and keeps the same output; a test or the audio layer passes
    /// nothing. Inverting it was the whole cost of moving this out of the viewer.
    /// </remarks>
    public static GameArchives Open(string? gameFolder, Action<string, string>? log = null)
    {
        List<(string Path, VpkArchive? Archive)> sources = [];

        if (string.IsNullOrWhiteSpace(gameFolder) || !Directory.Exists(gameFolder))
        {
            return new GameArchives(sources);
        }

        IReadOnlyList<SearchPathEntry> declared = GameSearchPath.Read(gameFolder);

        if (declared.Count == 0)
        {
            // **No gameinfo.txt falls back to the behaviour that predates all of this**: the mod
            // folder's loose files, which is what Source read before VPKs and before tf/custom
            // existed. Nothing else can be assumed - custom is a convention the FILE declares, and
            // inventing it for a game that never declared it is the same hardcoding this type was
            // written to remove.
            sources.Add((gameFolder, null));

            return new GameArchives(sources);
        }

        // **Exactly the order the file declares**, including that TF2 lists its VPKs above the
        // loose mod folder. That ordering is easy to get backwards from memory - the folklore says
        // a loose file overrides its archived copy - and the file settles it without anyone having
        // to remember.
        foreach (SearchPathEntry entry in declared)
        {
            try
            {
                if (entry.IsArchive)
                {
                    if (File.Exists(entry.Path))
                    {
                        // The archive's own path is kept for WithoutCustom; reads go through the archive.
                        sources.Add((entry.Path, VpkArchive.Open(entry.Path)));
                    }
                }
                else if (Directory.Exists(entry.Path))
                {
                    sources.Add((entry.Path, null));
                }
            }
            catch (Exception failure) when (
                failure is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // A damaged archive or unreadable folder costs its content, not the viewer.
            }
        }

        log?.Invoke(
            "assets",
            $"search path: {sources.Count} sources from gameinfo.txt " +
            $"({sources.Count(source => source.Archive is not null)} archives)");

        // **Named, not counted.** "archives plus 8 folders" cannot answer which archive a
        // missing material should have come from, and TF2 splits its content: the VTFs live in
        // tf2_textures and the VMTs in tf2_misc, so losing one of them loses every material while
        // the other still resolves textures.
        log?.Invoke(
            "assets",
            "content: " + string.Join(
                ", ",
                sources.Select(source => source.Archive is null
                    ? "folder " + source.Path
                    : "archive")));

        return new GameArchives(sources);
    }

    /// <summary>The same search path without anything under a `custom` folder: what Valve ships, alone.</summary>
    /// <returns>A view over the stock sources.</returns>
    /// <remarks>
    /// **The HUD's default, and every test's.** The viewer's HUD is TF2's stock HUD until the user chooses one, which then
    /// wins — so several can sit in `custom/` without being deleted to switch (D193); a reference for what TF2 draws by default must not see the owner's install, which
    /// carries his HUD and his config (`docs/memory/modern-tf2-is-not-a-stock-reference.md`).
    /// </remarks>
    public GameArchives WithoutCustom() =>
        new(_sources.Where(static source => !IsCustom(source.Path)));

    /// <summary>The HUD's view: the chosen HUD — a folder or a `.vpk` — searched first, then the stock files (D193).</summary>
    /// <param name="hud">The chosen HUD's folder or archive, or null for TF2's stock HUD.</param>
    /// <returns>The view.</returns>
    /// <remarks>
    /// A HUD installs the way a `tf/custom` entry does — `resource/`, `scripts/`, `materials/` at its root — so it is one
    /// source placed where the game places custom content: above everything it overrides. Nothing else under `custom/` is
    /// searched, so choosing one HUD never mixes in another. A HUD that cannot be opened leaves the stock HUD.
    /// </remarks>
    public GameArchives WithHud(string? hud)
    {
        GameArchives stock = WithoutCustom();

        if (hud is null)
        {
            return stock;
        }

        try
        {
            if (Directory.Exists(hud))
            {
                return new GameArchives([(hud, null), .. stock._sources]);
            }

            if (File.Exists(hud) && hud.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
            {
                return new GameArchives([(hud, VpkArchive.Open(hud)), .. stock._sources]);
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // A damaged HUD archive costs the HUD, not the viewer: the stock one draws.
        }

        return stock;
    }

    /// <summary>This search path under the program's own `custom/` folder, mounted the way gameinfo.txt mounts `tf/custom/*` (D193).</summary>
    /// <param name="root">The program's own `custom/` folder, or null.</param>
    /// <returns>The view, first match wins as ever; unchanged when there is no such folder.</returns>
    /// <remarks>
    /// Each folder and `.vpk` directly inside is one source, in name order as the wildcard enumerates them, all above the
    /// game — so `custom/mastercomfig.vpk` or `custom/mine/cfg/autoexec.cfg` shadows the game's copy exactly as it would
    /// under `tf/custom`. The folder itself follows them, so a `custom/cfg/autoexec.cfg` is found as well.
    /// </remarks>
    public GameArchives WithOwnCustom(string? root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return this;
        }

        List<(string Path, VpkArchive? Archive)> sources = [];

        foreach (string entry in Directory.EnumerateFileSystemEntries(root).Order(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (Directory.Exists(entry))
                {
                    sources.Add((entry, null));
                }
                else if (entry.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
                {
                    sources.Add((entry, VpkArchive.Open(entry)));
                }
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // A damaged archive costs its content, not the viewer — as in Open.
            }
        }

        sources.Add((root, null));
        return new GameArchives([.. sources, .. _sources]) { _old = _old };
    }

    /// <summary>This search path with a user's own old TF2 behind it, asked only for models today's TF2 lacks (B1041, D303).</summary>
    /// <param name="folder">The old <c>tf</c> folder, or null for none.</param>
    /// <returns>The view; one that finds nothing more when there is no such folder.</returns>
    /// <remarks>
    /// Above the engine, which has one install. Under `models/` and `materials/models/` alone, so nothing else that is meant to be absent
    /// appears; and never a part of a model today's TF2 has, whose hull or strips of another build would not fit it. A HUD's view
    /// (<see cref="WithHud"/>) has none of it. The archives and loose files of the folder and of the `hl2` beside it, whatever the folder
    /// is called: the copy's own gameinfo.txt would name its places by the `tf` it once was in, and could name any folder.
    /// </remarks>
    public GameArchives WithOldModels(string? folder)
    {
        if (folder is null)
        {
            return this;
        }

        List<(string Path, VpkArchive? Archive)> old = [];

        foreach (string root in (string[])[folder, Path.Join(folder, "..", "hl2")])
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (string archive in ArchivesIn(root))
            {
                try
                {
                    old.Add((archive, VpkArchive.Open(archive)));
                }
                catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    // A damaged archive costs its content, not the viewer — as in Open.
                    DecodeLog.Lost("assets", $"opening {archive} of the old TF2", failure);
                }
            }

            old.Add((root, null));
        }

        return new(_sources) { _held = _held, SequenceOrder = SequenceOrder, _old = old };
    }

    /// <summary>The archives directly in a folder, by name.</summary>
    /// <param name="folder">A folder that is there.</param>
    /// <returns>Each `*_dir.vpk`; none for a folder the user may not list, which the default options pass over and a bare call throws on.</returns>
    public static IEnumerable<string> ArchivesIn(string folder) =>
        Directory.EnumerateFiles(folder, "*_dir.vpk", new EnumerationOptions()).Order(StringComparer.OrdinalIgnoreCase);

    /// <summary>The old game's places; empty with none.</summary>
    private List<(string Path, VpkArchive? Archive)> _old = [];

    /// <summary>Whether a file today's TF2 lacks may come from the old folder; <paramref name="path"/> has forward slashes.</summary>
    private bool MayBeOld(string path)
    {
        if (path.StartsWith("materials/models/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!path.StartsWith("models/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int dot = path.IndexOf('.', path.LastIndexOf('/') + 1);

        return Search(_sources, (dot < 0 ? path : path[..dot]) + ".mdl", 1, out _, null) is null;
    }

    /// <summary>
    /// The weapons of 2007 to 2010 that TF2 made anew and then took out, each with the model that is the same weapon today, bone for bone (B1041): the
    /// two that held their weapon in hands of their own are the class's hands now, which hold it as a second model.
    /// </summary>
    private static readonly Dictionary<string, string> StandIns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["models/weapons/v_models/v_flamethrower_pyro"] = "models/weapons/c_models/c_pyro_arms",
        ["models/weapons/v_models/v_machete_sniper"] = "models/weapons/c_models/c_sniper_arms",
        ["models/weapons/w_models/w_flamethrower"] = "models/weapons/c_models/c_flamethrower/c_flamethrower",
        ["models/weapons/w_models/w_machete"] = "models/weapons/c_models/c_machete/c_machete",
        ["models/weapons/w_models/w_bottle_broken"] = "models/weapons/c_models/c_bottle/c_bottle_broken",
    };

    /// <summary>The file read in the place of one of a weapon's that is gone (<see cref="StandIns"/>, D303).</summary>
    /// <param name="path">The file a demo's model names, its `.mdl` or a part of it.</param>
    /// <returns>Today's file; null for any other name, and where the install or an old folder has the model itself.</returns>
    public string? StandInFor(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!path.StartsWith("models", StringComparison.OrdinalIgnoreCase) || RemoveDotSlashes(path) is not { } asked)
        {
            return null;
        }

        int dot = asked.IndexOf('.', asked.LastIndexOf('/') + 1);

        return dot > 0 && StandIns.TryGetValue(asked[..dot], out string? today)
            && MayBeOld(asked) && Search(_old, asked[..dot] + ".mdl", 1, out _, null) is null
            ? today + asked[dot..]
            : null;
    }

    /// <summary>This search path with files above it that are held in memory: what the engine writes under `materials/temp` (B964).</summary>
    /// <param name="files">Their bytes by path, forward slashes.</param>
    /// <returns>The view.</returns>
    public GameArchives With(IReadOnlyDictionary<string, byte[]> files) => new(_sources) { _held = files, _old = _old };

    private IReadOnlyDictionary<string, byte[]>? _held;

    /// <summary>This search path for a demo of an older TF2: the same files, their models' animations numbered as they were then (B380).</summary>
    /// <param name="order">A model's list of that time by its path, null for one that did not differ; null for a demo of today's.</param>
    /// <returns>The view; this one for null.</returns>
    public GameArchives NumberedAs(Func<string, IReadOnlyList<EraSequence>?>? order) =>
        order is null ? this : new(_sources) { _held = _held, _old = _old, SequenceOrder = order };

    /// <summary>A model's animations as the open demo numbers them (<see cref="NumberedAs"/>); null reads every one as today's file has it.</summary>
    public Func<string, IReadOnlyList<EraSequence>?>? SequenceOrder { get; private init; }

    /// <summary>A loose file's full path, or null when <paramref name="path"/> is rooted or resolves outside <paramref name="folder"/> (D32).</summary>
    /// <remarks>
    /// The prefix compared ends in a separator: without it `tf_custom/x` passed as inside `tf`. A rooted path is
    /// refused outright, as `Path.Combine` did by dropping the folder and failing the prefix.
    /// </remarks>
    /// <param name="folder">The folder the file must be inside.</param>
    /// <param name="path">The path below it, from untrusted data.</param>
    /// <returns>The full path, or null.</returns>
    public static string? InsideFolder(string folder, string path)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(path);

        // A NUL makes `Path.GetFullPath` throw an `ArgumentException` no caller catches; no file has one (B820 review 1).
        if (Path.IsPathRooted(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Join(folder, path));

        return candidate.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? candidate : null;
    }

    /// <summary>`V_RemoveDotSlashes` (tier1/strtools.cpp:2315) with `/`: separators unified, empty and `.` segments dropped, each `..` taking the directory before it.</summary>
    /// <param name="path">A game path.</param>
    /// <returns>The path, or null where a `..` has no directory to take — the engine's `false`.</returns>
    public static string? RemoveDotSlashes(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        List<string> segments = [];

        foreach (string segment in path.Replace('\\', '/').Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    return null;
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        return string.Join('/', segments);
    }

    private static bool IsCustom(string path) =>
        path.Replace('\\', '/').Contains("/custom/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every path the ARCHIVES declare, for a measurement over what the game ships.</summary>
    /// <returns>Each packed path, in no particular order; duplicates across archives are possible.</returns>
    /// <remarks>
    /// **For probes and censuses, not for drawing anything.** Nothing in the render path enumerates
    /// the game — a map names its materials and a model names its own — and this exists so a
    /// question about the SHIPPED DATA can have a denominator (B326). CLAUDE.md's fifth source is
    /// the game's own files, and a claim about them needs to be counted rather than sampled.
    ///
    /// **Loose folders are deliberately not walked.** A VPK carries a directory this can read
    /// without touching the disk; a folder source would mean a recursive scan of a `custom/` tree
    /// of unknown size, and a census of what VALVE ships must not silently include what the user
    /// added. <see cref="Read"/> still searches both, as it must.
    /// </remarks>
    public IEnumerable<string> Paths() => Entries(false).Select(entry => entry.Path);

    /// <summary>A loose folder's walk: every subfolder, and any the user cannot read skipped rather than ending it.</summary>
    private static readonly EnumerationOptions LooseWalk = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    /// <summary>Every path with the source that declares it, in search order, so the FIRST entry for a path is the one <see cref="Read"/> returns.</summary>
    /// <param name="includeLoose">True to also walk the loose folders (`custom/`, `tf/`); false is <see cref="Paths"/>' VPK-only census.</param>
    /// <returns>
    /// Forward-slash paths: a VPK's as its directory keys them, upper case (`VpkArchive.Normalise`), a folder's as the disk
    /// spells them. The source is the VPK or folder path.
    /// </returns>
    /// <remarks>
    /// For the `game-file` probe's list and grep, which answer "which shipped file mentions X" without extracting. A folder
    /// that cannot be read is passed over, as <see cref="Read"/> passes over a source that fails.
    /// </remarks>
    public IEnumerable<(string Path, string Source)> Entries(bool includeLoose)
    {
        foreach ((string source, VpkArchive? archive) in _sources)
        {
            if (archive is not null)
            {
                foreach (string path in archive.Paths)
                {
                    yield return (path, source);
                }
            }
            else if (includeLoose && Directory.Exists(source))
            {
                foreach (string file in Directory.EnumerateFiles(source, "*", LooseWalk))
                {
                    yield return (Path.GetRelativePath(source, file).Replace('\\', '/'), source);
                }
            }
        }
    }

    /// <summary>The files straight inside one folder of the game, from every source: `FindFirst` on a wildcard.</summary>
    /// <param name="folder">Such as <c>materials/skybox/</c>, with its closing slash.</param>
    /// <returns>Forward-slash paths from the game's root, spelled as each source spells them; one may come twice.</returns>
    /// <remarks>One folder on disk is listed and no tree walked, so unlike <see cref="Entries"/> a menu may ask.</remarks>
    public IEnumerable<string> Under(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        foreach ((string source, VpkArchive? archive) in _sources)
        {
            if (archive is not null)
            {
                foreach (string path in archive.Paths)
                {
                    if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) &&
                        path.IndexOf('/', folder.Length) < 0)
                    {
                        yield return path;
                    }
                }
            }
            else if (InsideFolder(source, folder) is { } onDisk && Directory.Exists(onDisk))
            {
                foreach (string file in Directory.EnumerateFiles(onDisk, "*", new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    yield return folder + Path.GetFileName(file);
                }
            }
        }
    }

    /// <summary>`RelativePathToFullPath`: the first LOOSE copy of a file, in search order.</summary>
    /// <param name="path">Path such as <c>resource/tf2.ttf</c>.</param>
    /// <returns>The file's full path on disk, or null when no folder has it — a packed copy has no path to give.</returns>
    /// <remarks>For an API that needs a real file, such as `AddFontResourceExA`; everything else reads through <see cref="Read"/>.</remarks>
    public string? FullPathOnDisk(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        foreach ((string folder, VpkArchive? archive) in _sources)
        {
            if (archive is not null)
            {
                continue;
            }

            // Joined, then checked to be inside the folder, as Read does (D32).
            if (InsideFolder(folder, path) is { } candidate && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Finds a file, searching every source in the order the game declares.</summary>
    /// <param name="path">Path such as <c>materials/concrete/x.vmt</c>.</param>
    /// <returns>The bytes, or null.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    public byte[]? Read(string path) => ReadTimed(path, int.MaxValue, out _);

    /// <summary>Finds a file as <see cref="Read"/> does, and reads its first bytes.</summary>
    /// <param name="path">Path such as <c>materials/concrete/x.vtf</c>.</param>
    /// <param name="most">The most bytes to read.</param>
    /// <param name="into">Gives the array to read into, as <see cref="FileReader"/>; null for a new one.</param>
    /// <returns>The bytes and the whole file's length, or null.</returns>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    public FileHead? ReadHead(string path, int most, Func<int, byte[]>? into = null) =>
        ReadTimed(path, most, out long length, into) is { } bytes
            ? new FileHead(bytes.AsMemory(0, (int)Math.Min(length, most)), length)
            : null;

    private byte[]? ReadTimed(string path, int most, out long length, Func<int, byte[]>? into = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        long began = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            return ReadUntimed(path, most, out length, into);
        }
        finally
        {
            CountRead(System.Diagnostics.Stopwatch.GetTimestamp() - began, path);
        }
    }

    private static void CountRead(long ticks, string path)
    {
        _threadReads = _threadReads.Add(ticks, path);
        ThreadReadObserver?.Invoke(path, ticks);
    }

    /// <summary>Called on this thread after each <see cref="Read"/> with its path and Stopwatch ticks; null by default.</summary>
    /// <remarks>Per thread, so `--measure` can name the main thread's reads in play and the call site (B595 part 6).</remarks>
    public static Action<string, long>? ThreadReadObserver
    {
        get => _threadReadObserver;
        set => _threadReadObserver = value;
    }

    [ThreadStatic]
    private static Action<string, long>? _threadReadObserver;

    /// <summary>This thread's <see cref="Read"/> calls so far, timed where they ran (B595 part 5).</summary>
    /// <remarks>Per thread, so the main thread's reading is the main thread's own reads; differenced per frame by the reader.</remarks>
    public static ArchiveReadTiming ThreadReads => _threadReads;

    [ThreadStatic]
    private static ArchiveReadTiming _threadReads;

    /// <summary>
    /// Until disposed, which loose folders exist is asked once each (B968): a level load asks for thousands of files whose
    /// folder no loose source has, and asking Windows for each was 2.4 s of f12's 11.7. A folder made meanwhile is seen after.
    /// </summary>
    /// <returns>What ends it. Holds nest, and overlap between threads; the last to end forgets.</returns>
    public IDisposable HoldFolders()
    {
        lock (_holding)
        {
            _folderHolds++;
            _folders ??= new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        }

        return new FolderHold(this);
    }

    /// <summary>Guards <see cref="_folderHolds"/> and the making and forgetting of <see cref="_folders"/>.</summary>
    private readonly Lock _holding = new();

    private ConcurrentDictionary<string, bool>? _folders;

    private int _folderHolds;

    private sealed class FolderHold(GameArchives archives) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 1)
            {
                return;
            }

            lock (archives._holding)
            {
                if (--archives._folderHolds == 0)
                {
                    archives._folders = null;
                }
            }
        }
    }

    private byte[]? ReadUntimed(string path, int most, out long length, Func<int, byte[]>? into)
    {
        length = 0;

        // `CBaseFileSystem::FixUpPath` runs `V_RemoveDotSlashes` on every open: the stock HUD's `vgui/../hud/health_bg`
        // is found as `hud/health_bg`, and a path climbing above the root is found nowhere.
        if (RemoveDotSlashes(path) is not { } fixedPath)
        {
            return null;
        }

        path = fixedPath;

        if (_held is { } held && held.TryGetValue(path.Replace('\\', '/'), out byte[]? inMemory))
        {
            length = inMemory.Length;
            return inMemory;
        }

        return Search(_sources, path, most, out length, into)
            ?? (_old.Count > 0 && MayBeOld(path) ? Search(_old, path, most, out length, into) : null)
            ?? (StandInFor(path) is { } standIn ? Search(_sources, standIn, most, out length, into) : null);
    }

    private byte[]? Search(
        List<(string Path, VpkArchive? Archive)> sources, string path, int most, out long length, Func<int, byte[]>? into)
    {
        length = 0;

        foreach ((string folder, VpkArchive? archive) in sources)
        {
            try
            {
                if (archive is not null)
                {
                    if (archive.ReadHead(path, most, out length, into) is { } packed)
                    {
                        return packed;
                    }

                    continue;
                }

                // **The path is joined and then checked to be inside the folder.** It comes from a
                // material name in a map written by a stranger, and ".." in one would otherwise
                // read any file on the machine (D32).
                if (InsideFolder(folder, path) is not { } candidate)
                {
                    continue;
                }

                if (Volatile.Read(ref _folders) is { } known &&
                    !known.GetOrAdd(Path.GetDirectoryName(candidate) ?? folder, static directory => Directory.Exists(directory)))
                {
                    continue;
                }

                if (File.Exists(candidate))
                {
                    using FileStream loose = File.OpenRead(candidate);

                    int wanted = (int)Math.Min(loose.Length, most);
                    FileLimits.Check(candidate, wanted, FileLimits.GameFile);
                    byte[] bytes = into?.Invoke(wanted) ?? new byte[wanted];
                    loose.ReadExactly(bytes, 0, wanted);
                    length = loose.Length;

                    return bytes;
                }
            }
            catch (Exception failure) when (
                failure is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // One unreadable source must not stop the search.
            }
        }

        return null;
    }
}
