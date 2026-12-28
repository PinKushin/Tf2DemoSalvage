using System;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe;

/// <summary>The install as the viewer finds and opens it, and a demo played with it and the watcher's interp (B874).</summary>
/// <remarks>
/// **Probes run the production path** (D126): `ViewerPresenter.LoadDemoAsync` hands `DecodedDemo.Read` the install's class
/// scripts (B437) and model facts (B870) and the watcher's `cl_interp` settings, so a probe that built with none of them
/// answered a pose, cycle or activity question about a play the viewer never makes.
///
/// **Found as the viewer finds it**: <c>MapProvider.Installed()</c>'s <see cref="MapProvider.GameFolder"/> —
/// `TF2_FOLDER`, then the saved `cl_game_folder` (the picker's choice), then Steam's library — with its catch of a disk that
/// fails underneath the search. Maps are found by <see cref="Map"/>, the viewer's <see cref="MapProvider.Locate"/>, which
/// searches that folder's <c>maps</c> first. **Opened as the viewer opens it**: `LevelSystems.Opened.Of` precaches the weapon
/// scripts and builds the class scripts before the install is used, and the model facts object is made here too, so no lazy
/// is counted by a probe that measures a play.
///
/// **Found means a <c>tf</c> folder was found**, for <see cref="Folder"/> and <see cref="Game"/> alike: either says
/// <see cref="NoInstall"/> only when there is none. A folder whose archives open empty is still the viewer's folder.
///
/// **The watcher's interp, as the viewer has it before any demo loads**: the saved settings, then the watcher's TF2 configs
/// run over them (`ViewerSession` attaches the console to the settings and then runs `LoadUserConfig`), unless
/// `TF2VIEW_NO_CONFIGS=1`. **Only <see cref="Interp"/> and the builds run the configs** (review 3): a probe that asks only
/// for the folder, the install or a map never reads them, so a config the console cannot read costs those nothing.
/// **Read when first asked, not at start** (review 4): the viewer runs the configs once at session start, this at the first
/// <see cref="Interp"/>, so a config edited in between is read here and not there — a probe is one short process, so the
/// window is that process's first seconds. A heap or timing probe asks for it before its first measured build.
/// **Three things the viewer reads that a probe cannot**: a `+cl_interp` on the viewer's own command
/// line; a config in the program's own `custom/` folder, which sits beside the viewer's executable rather than this one;
/// and an `autoexec.cfg` that sets `cl_game_folder`, which moves the viewer's folder after the configs ran, where this
/// finds its folder once, before running them.
///
/// **No install is not a failure**: the build is the viewer's with no game, and the first writer that asks is told once,
/// because a probe on a machine without TF2 still answers every question the demo alone can. Once per process, which is a
/// CLI's: the install is opened once and kept.
/// </remarks>
public static class ProbeInstall
{
    /// <summary>What is said when the game is not found.</summary>
    public const string NoInstall =
        "INSTALL not found: no game content is read, and timelines build without the class scripts or model facts, as the viewer builds with no game";

    private static readonly System.Threading.Lock Gate = new();
    private static bool _searched;
    private static string? _folder;
    private static ClientInterp? _interp;
    private static GameContent? _game;
    private static bool _said;

    /// <summary>The installed game, found and opened on the first ask and kept for the process.</summary>
    /// <param name="output">Where an absent install is said: the first non-null writer to ask, of this or <see cref="Folder"/>, is told, once.</param>
    /// <returns>The install, which answers "cannot say" when the game was not found.</returns>
    public static GameContent Game(TextWriter? output)
    {
        lock (Gate)
        {
            _game ??= Open(FoundFolder(), output: null);
            _said = _said || Say(FoundFolder(), output);
            return _game;
        }
    }

    /// <summary>The <c>tf</c> folder the viewer would use, or null when it finds none.</summary>
    /// <param name="output">Where an absent folder is said: the first non-null writer to ask, of this or <see cref="Game"/>, is told, once.</param>
    /// <returns>The folder <see cref="Game"/> opens.</returns>
    public static string? Folder(TextWriter? output)
    {
        lock (Gate)
        {
            string? folder = FoundFolder();
            _said = _said || Say(folder, output);
            return folder;
        }
    }

    /// <summary>Where the viewer would find a map: the install's own <c>maps</c> first, then Steam's library, then our downloads.</summary>
    /// <param name="name">The map, without extension.</param>
    /// <returns>Its path, or null when no search root holds it.</returns>
    /// <remarks>
    /// <see cref="MapProvider.Locate"/>, the viewer's own search, over what <see cref="Folder"/> found, so a map under
    /// <c>TF2_FOLDER</c>'s <c>maps</c> that no Steam library lists is found here when the viewer finds it (D203). With no
    /// Steam root named at all (only on a non-Windows host) no library is searched, and that folder and our downloads
    /// still are (B890, fixed 2026-12-05).
    /// </remarks>
    public static string? Map(string name)
    {
        using MapProvider maps = new(
            MapProvider.SteamLibraryFile,
            MapProvider.OwnMapsFolder,
            () => MapDownloader.Create(MapProvider.OwnMapsFolder),
            () => Folder(output: null));

        return maps.Locate(name);
    }

    /// <summary>The watcher's interp: the saved settings with the TF2 configs of <see cref="Folder"/> run over them.</summary>
    /// <returns>The interp every demo here is played with; finding it opens no install.</returns>
    /// <remarks>Run on the first ask and kept; a config the console cannot read throws here, and again on the next ask.</remarks>
    public static ClientInterp Interp()
    {
        lock (Gate)
        {
            return _interp ??= WatcherInterp(FoundFolder(), ViewerSettings.Load());
        }
    }

    /// <summary>TEST SEAM: forgets what was found and opened, so a test that moves the environment finds again.</summary>
    internal static void Forget()
    {
        lock (Gate)
        {
            _searched = false;
            _folder = null;
            _interp = null;
            _game = null;
            _said = false;
        }
    }

    // Under the gate: the folder, found once. The configs are not run here: only `Interp` pays for them.
    private static string? FoundFolder()
    {
        if (!_searched)
        {
            _folder = MapProvider.Installed().GameFolder();
            _searched = true;
        }

        return _folder;
    }

    /// <summary>Opens the install at <paramref name="folder"/> as the viewer opens it, saying so when there is none.</summary>
    /// <param name="folder">The <c>tf</c> folder, or null when none was found.</param>
    /// <param name="output">Where an absent install is said.</param>
    /// <returns>The install, its class scripts and model facts already built.</returns>
    public static GameContent Open(string? folder, TextWriter? output)
    {
        GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);

        // `LevelSystems.Opened.Of`'s order: the weapon scripts read before play (B595 part 6), then the class scripts built
        // before the install escapes. The model facts object is the viewer's first decode's, made here so a probe that
        // measures a build does not count it; what it reads per model stays in the play.
        game.MuzzleFlashes.Precache();
        _ = game.ClassAnimation;
        _ = game.ModelFacts;

        Say(folder, output);
        return game;
    }

    /// <summary>The viewer's `cl_interp` settings before a demo loads: <paramref name="saved"/>, then the TF2 configs.</summary>
    /// <param name="folder">The <c>tf</c> folder whose configs run, or null for none.</param>
    /// <param name="saved">The viewer's saved settings.</param>
    /// <returns>The interp the viewer would hand `DecodedDemo.Read`.</returns>
    /// <remarks>
    /// `ViewerSession`'s order: the settings are attached to a defaults console, so a config's ConVar lands in them
    /// (D215, B816), and then `ConfigConsole.LoadFrom` runs `config_default.cfg`, `config.cfg` and `autoexec.cfg` (D264).
    /// </remarks>
    public static ClientInterp WatcherInterp(string? folder, ViewerSettings saved)
    {
        SettingsPresenter settings = new(NullLoggerFactory.Instance, saved);

        if (Environment.GetEnvironmentVariable(ViewerSession.NoConfigsVariable) is not "1")
        {
            ConfigConsole console = ConfigConsole.WithDefaults();

            settings.Attach(console);
            _ = console.LoadFrom(folder, NullLoggerFactory.Instance, NullLogger.Instance);
        }

        return settings.Current.Interp;
    }

    /// <summary>A demo to play, with the install found by <see cref="Game"/> and the watcher's interp.</summary>
    /// <param name="file">The whole demo file.</param>
    /// <param name="output">Where an absent install is said, once.</param>
    /// <returns>The demo, asked by tick.</returns>
    public static PlayedDemo Play(ReadOnlyMemory<byte> file, TextWriter? output) => Play(file, Game(output));

    /// <summary>A demo to play, with <paramref name="game"/> and the watcher's interp.</summary>
    /// <param name="file">The whole demo file.</param>
    /// <param name="game">The install.</param>
    /// <returns>The demo, asked by tick.</returns>
    public static PlayedDemo Play(ReadOnlyMemory<byte> file, GameContent game) => Play(file, game, Interp());

    /// <summary>A demo to play, with <paramref name="game"/> and <paramref name="interp"/>, its entity list made as the viewer makes it.</summary>
    /// <param name="file">The whole demo file.</param>
    /// <param name="game">The install.</param>
    /// <param name="interp">The watcher's `cl_interp` settings.</param>
    /// <returns>The demo, asked by tick.</returns>
    public static PlayedDemo Play(ReadOnlyMemory<byte> file, GameContent game, ClientInterp interp)
    {
        ArgumentNullException.ThrowIfNull(game);

        StudioModelFacts facts = LevelFacts(file, game);
        // The empty feed is what makes it the viewer's: with none, `Ensure` answers the appearance that knows no scene and no weapon's activities.
        IPlayerAppearance appearance = DemoAppearance.Ensure(
            DemoAppearance.None, new FaceFeed(static _ => [], static () => null, PlaybackClock.DefaultIntervalPerTick), game, NullLogger.Instance);

        return PlayedDemo.Recorded(file.ToArray(), interp, () => new ClientEntityList(_ => false, facts.FactsOf)
        {
            Install = () => facts,
            ClassModel = playerClass => game.Classes?.Model(playerClass),
            ClassScripts = () => game.ClassAnimation,
            TranslateActivity = (holder, activity, declared) => PlayerProps.TranslateActivity(holder, activity, appearance, declared),
            ScenePlans = appearance.TauntForScene,
        });
    }

    /// <summary>The model facts the viewer decodes a demo with: its level's, the map's pakfile first (B873 part 2).</summary>
    /// <param name="file">The whole demo file, whose header names the map.</param>
    /// <param name="game">The install.</param>
    /// <returns>`ViewerPresenter`'s `game.ModelFactsAt(map, log)`, with the map found by <see cref="Map"/>, numbered as `DecodedDemo` has them.</returns>
    public static StudioModelFacts LevelFacts(ReadOnlyMemory<byte> file, GameContent game)
    {
        ArgumentNullException.ThrowIfNull(game);

        return game.ModelFactsAt(Map(Core.Container.DemoHeader.Parse(file.Span).MapName), NullLogger.Instance)
            .NumberedAs(SequenceEras.Shipped.OrderOf(ItemLookAhead.Collect(file)));
    }

    // Says NoInstall when no folder was found; whether it said so.
    private static bool Say(string? folder, TextWriter? output)
    {
        if (folder is not null || output is null)
        {
            return false;
        }

        output.WriteLine(NoInstall);
        return true;
    }
}
