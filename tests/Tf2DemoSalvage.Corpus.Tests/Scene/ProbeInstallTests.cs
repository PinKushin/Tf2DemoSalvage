using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Probe;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A probe's timeline is the viewer's: its install, found as the viewer finds it, and the watcher's interp (B874).</summary>
/// <remarks>
/// **Here and not in `Core.Tests`, synthetic ones included** (D38, review 3): every test here asks <see cref="ProbeInstall"/>,
/// which is in the probe tool, and only this assembly references it — `Core.Tests` references Core alone, and the tool
/// brings Content, Scene, Presentation and Render. The synthetic scout comes from TestSupport, hence its `InternalsVisibleTo` to this
/// assembly.
/// </remarks>
public sealed class ProbeInstallTests
{
    /// <summary>
    /// **The viewer's locator, not the Steam library's**: `TF2_FOLDER` names a folder no Steam library lists, and the
    /// install <see cref="ProbeInstall.Game"/> opens reads a file only that folder holds, <see cref="ProbeInstall.Map"/>
    /// finds a map only its <c>maps</c> holds, and <see cref="ProbeInstall.Interp"/> takes the <c>cl_interp</c> only its
    /// <c>autoexec.cfg</c> sets. `MapLocator`, which the probes used, never reads the variable. The machine is hidden: the
    /// Steam root is the same bare folder, which lists no library, and the settings file does not exist, so the interp is
    /// the config's. (A Steam root is NAMED, though its library file is absent, which `MapProvider.Locate` tolerates. With
    /// no Steam root named at all, `Locate` answered null before it read the install's <c>maps</c> or our downloads until
    /// B890's fix; not reachable from here anyway: an empty `TF2VIEW_STEAM_ROOT` is ignored and falls through to Program
    /// Files, which on Windows always names a root, so only a non-Windows host has none.)
    /// </summary>
    [Test]
    [NonParallelizable]
    public void Game_WithTf2FolderSet_OpensThatFolder()
    {
        string folder = TemporaryFolder();
        File.WriteAllText(Path.Combine(folder, Marker), "here");
        Directory.CreateDirectory(Path.Combine(folder, "cfg"));
        File.WriteAllText(Path.Combine(folder, "cfg", "autoexec.cfg"), "cl_interp 0.033\n");
        Directory.CreateDirectory(Path.Combine(folder, "maps"));
        File.WriteAllText(Path.Combine(folder, "maps", MarkerMap + ".bsp"), "not a map, only a name");

        try
        {
            WithEnvironment(
                [
                    (SteamInstall.OverrideVariable, folder),
                    (SteamInstall.SteamRootVariable, folder),
                    (ViewerSettings.PathVariable, Path.Combine(folder, "absent.cfg")),
                    (ViewerSession.NoConfigsVariable, null),
                ],
                () =>
                {
                    ProbeInstall.Game(output: null).Archives.Read(Marker).ShouldNotBeNull();
                    ProbeInstall.Interp().Interp.ShouldBe(0.033f);
                    ProbeInstall.Map(MarkerMap).ShouldBe(Path.Combine(folder, "maps", MarkerMap + ".bsp"));
                });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// **The watcher's interp, as the viewer has it**: the saved settings, then the TF2 configs over them, where
    /// `autoexec.cfg` wins (D264). Control: with no game folder there are no configs, and the saved value stands.
    /// `TF2VIEW_NO_CONFIGS` is pinned unset, since a machine with it set would skip the configs.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void WatcherInterp_WithAnAutoexec_TakesItsInterpOverTheSaved()
    {
        ViewerSettings saved = new() { Interp = new ClientInterp(0.05f, 1f, 66f) };
        string folder = TemporaryFolder();
        Directory.CreateDirectory(Path.Combine(folder, "cfg"));
        File.WriteAllText(Path.Combine(folder, "cfg", "autoexec.cfg"), "cl_interp 0.033\n");

        try
        {
            WithEnvironment(
                [(ViewerSession.NoConfigsVariable, null)],
                () =>
                {
                    ProbeInstall.WatcherInterp(folder: null, saved).ShouldBe(saved.Interp);
                    ProbeInstall.WatcherInterp(folder, saved).ShouldBe(new ClientInterp(0.033f, 1f, 66f));
                });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// **No install is said to the first writer that asks, and only once**: a first ask with no writer says nothing and
    /// does not spend the notice. The machine's install is hidden: no `TF2_FOLDER`, an empty Steam root, and a settings
    /// file that does not exist, so no saved `cl_game_folder`.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void Game_WithNoInstall_TellsTheFirstWriterOnce()
    {
        string steam = TemporaryFolder();
        using StringWriter first = new();
        using StringWriter second = new();

        try
        {
            WithEnvironment(
                [
                    (SteamInstall.OverrideVariable, null),
                    (SteamInstall.SteamRootVariable, steam),
                    (ViewerSettings.PathVariable, Path.Combine(steam, "absent.cfg")),
                ],
                () =>
                {
                    ProbeInstall.Game(output: null).Archives.IsEmpty.ShouldBeTrue("the control: no install was found");
                    ProbeInstall.Game(first);
                    ProbeInstall.Game(second);
                });
        }
        finally
        {
            Directory.Delete(steam, recursive: true);
        }

        Lines(first).ShouldBe([ProbeInstall.NoInstall]);
        Lines(second).ShouldBeEmpty();
    }

    /// <summary>
    /// **A probe that asks only for the folder is told too**, once per process and shared with <see cref="ProbeInstall.Game"/>:
    /// the first non-null writer to ask either is told, and a later ask of the other says nothing. The machine is hidden
    /// as in <see cref="Game_WithNoInstall_TellsTheFirstWriterOnce"/>.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void Folder_WithNoInstall_TellsTheFirstWriterOnceForGameToo()
    {
        string steam = TemporaryFolder();
        using StringWriter first = new();
        using StringWriter second = new();

        try
        {
            WithEnvironment(
                [
                    (SteamInstall.OverrideVariable, null),
                    (SteamInstall.SteamRootVariable, steam),
                    (ViewerSettings.PathVariable, Path.Combine(steam, "absent.cfg")),
                ],
                () =>
                {
                    ProbeInstall.Folder(output: null).ShouldBeNull("the control: no install was found");
                    ProbeInstall.Folder(first);
                    ProbeInstall.Game(second);
                });
        }
        finally
        {
            Directory.Delete(steam, recursive: true);
        }

        Lines(first).ShouldBe([ProbeInstall.NoInstall]);
        Lines(second).ShouldBeEmpty();
    }

    /// <summary>
    /// **The other order: <see cref="ProbeInstall.Game"/> told the writer, so a later <see cref="ProbeInstall.Folder"/> says
    /// nothing** — the notice is shared both ways (review 3). Control: the first writer was told. The machine is hidden as
    /// in <see cref="Game_WithNoInstall_TellsTheFirstWriterOnce"/>.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void Folder_AfterGameToldTheWriter_SaysNothing()
    {
        string steam = TemporaryFolder();
        using StringWriter first = new();
        using StringWriter second = new();

        try
        {
            WithEnvironment(
                [
                    (SteamInstall.OverrideVariable, null),
                    (SteamInstall.SteamRootVariable, steam),
                    (ViewerSettings.PathVariable, Path.Combine(steam, "absent.cfg")),
                ],
                () =>
                {
                    ProbeInstall.Game(first);
                    ProbeInstall.Folder(second).ShouldBeNull("the control: no install was found");
                });
        }
        finally
        {
            Directory.Delete(steam, recursive: true);
        }

        Lines(first).ShouldBe([ProbeInstall.NoInstall]);
        Lines(second).ShouldBeEmpty();
    }

    /// <summary>
    /// **Only <see cref="ProbeInstall.Interp"/> runs the configs** (review 3): a probe that asks for the folder or the
    /// install alone never reads them, so a config the console cannot read costs it nothing. Seen by order: the autoexec
    /// is rewritten after <see cref="ProbeInstall.Folder"/> and <see cref="ProbeInstall.Game"/> have answered, and the
    /// interp is the rewritten file's. Run eagerly, as the folder's search, it would be the first file's 0.033.
    /// </summary>
    /// <remarks>
    /// The review's example, a config that throws, could not be built: `ConfigConsole.LoadFrom` catches the IO family and
    /// `GameArchives` a damaged archive, and no file found throws past both. The order is what the laziness changes.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void Interp_AfterFolderAndGame_RunsTheConfigsAsTheyStandWhenAsked()
    {
        string folder = TemporaryFolder();
        string autoexec = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "cfg")).FullName, "autoexec.cfg");
        File.WriteAllText(autoexec, "cl_interp 0.033\n");

        try
        {
            WithEnvironment(
                [
                    (SteamInstall.OverrideVariable, folder),
                    (SteamInstall.SteamRootVariable, folder),
                    (ViewerSettings.PathVariable, Path.Combine(folder, "absent.cfg")),
                    (ViewerSession.NoConfigsVariable, null),
                ],
                () =>
                {
                    ProbeInstall.Folder(output: null).ShouldBe(folder, "the control: the folder the configs are read from");
                    _ = ProbeInstall.Game(output: null);
                    File.WriteAllText(autoexec, "cl_interp 0.05\n");

                    ProbeInstall.Interp().Interp.ShouldBe(0.05f);
                });
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// **No folder opens an empty install and says so**: one line naming what is missing, and no class scripts to build
    /// with. What a build with it makes is not asserted here: with no archives the scripts are null and the facts read
    /// nothing, which is the bare build by construction, so a comparison with one could not fail.
    /// </summary>
    [Test]
    public void Open_WithNoFolder_SaysSoAndHasNoClassScripts()
    {
        using StringWriter said = new();

        GameContent none = ProbeInstall.Open(folder: null, said);

        none.Archives.IsEmpty.ShouldBeTrue();
        none.ClassAnimation.ShouldBeNull();
        Lines(said).ShouldBe([ProbeInstall.NoInstall]);
    }

    /// <summary>The interp the helper is handed is the one the demo plays with.</summary>
    [Test]
    public void Timeline_WithANonDefaultInterp_PlaysWithIt()
    {
        GameContent none = ProbeInstall.Open(folder: null, output: null);
        byte[] demo = SyntheticPlayer.ScoutJump();

        double Window(ClientInterp interp) => ProbeInstall.Timeline(demo, none, interp).Interpolation.AmountAt(100);

        Window(new ClientInterp(0f, 0f, 66f)).ShouldNotBe(Window(new ClientInterp()));
    }

    private static string[] Lines(StringWriter writer) =>
        writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    private static string TemporaryFolder() => Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "probe-install-" + Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>Runs <paramref name="act"/> with the variables set and the helper's finds forgotten, then puts both back.</summary>
    /// <remarks>Process-wide state, so only from a <c>[NonParallelizable]</c> test.</remarks>
    private static void WithEnvironment((string Name, string? Value)[] set, Action act)
    {
        string?[] before = [.. set.Select(variable => Environment.GetEnvironmentVariable(variable.Name))];

        ProbeInstall.Forget();

        try
        {
            foreach ((string name, string? value) in set)
            {
                Environment.SetEnvironmentVariable(name, value);
            }

            act();
        }
        finally
        {
            for (int index = 0; index < set.Length; index++)
            {
                Environment.SetEnvironmentVariable(set[index].Name, before[index]);
            }

            ProbeInstall.Forget();
        }
    }

    /// <summary>A loose file a bare <c>tf</c> folder, with no <c>gameinfo.txt</c>, serves as its only content.</summary>
    private const string Marker = "probe-install-marker.txt";

    /// <summary>A map name no Steam library or download folder holds, so only the install's own <c>maps</c> can answer.</summary>
    private const string MarkerMap = "probe_install_marker_map";

}
