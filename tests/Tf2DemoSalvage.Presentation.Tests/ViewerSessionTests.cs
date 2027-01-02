using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The viewer without its window (D214, slice 9) [no engine counterpart: the idle loop, the capture countdown, the
/// measurement and the key dispatch are this viewer's], over a window with no controls, a transport with no slider, a
/// device that draws nothing and a process that is two strings and a number.
/// </summary>
/// <remarks>
/// **Every test here was impossible while the code was in the form**: reaching any of it needed a window, a message
/// pump and, for most, a GPU. The demos are written by the test (D213) and the map is the one empty BSP
/// <see cref="ViewerPresenterTests"/> uses.
/// </remarks>
[NonParallelizable]
public sealed class ViewerSessionTests
{
    private const string Map = "ctf_written_by_a_test";

    private string _folder = string.Empty;

    /// <summary>How many times a session asked whether the tree is dirty; the rig's tree always is.</summary>
    private int _dirtyReads;

    /// <summary>The configuration the rig's process claims; a test sets it before <c>Build</c>.</summary>
    private string _hostBuild = "Debug";

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "tf2salvage-tests", Path.GetRandomFileName());
        _gameFolder = null;
        _environmentAtStart = [];
        _dirtyReads = 0;
        _hostBuild = "Debug";
        Directory.CreateDirectory(Path.Combine(_folder, "maps"));
        File.WriteAllBytes(Path.Combine(_folder, "maps", Map + ".bsp"), SyntheticBsp.Build(new Dictionary<int, byte[]>()));
    }

    [TearDown]
    public void RemoveFolder()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException held)
        {
            // A disposable temp folder: a file still held open is reported and left, and fails no test.
            TestContext.Out.WriteLine($"left {_folder} behind: {held.Message}");
        }
    }

    /// <summary>
    /// A one-player demo that plays to <paramref name="ticks"/>, its header saying so: the transport's length is the tick the
    /// demo player reads `dem_stop` on, not the header's count (B937 review 2).
    /// </summary>
    private string WriteDemo(string name, int ticks = 12345)
    {
        string path = Path.Combine(_folder, name + ".dem");
        File.WriteAllBytes(path, Core.Tests.SyntheticPlayer.DemoPlayedTo(Map, ticks));

        return path;
    }

    /// <summary>A session and everything it talks to.</summary>
    private sealed class Rig : IDisposable
    {
        public required ViewerSession Session { get; init; }

        public required FakeViewerWindow Window { get; init; }

        public required FakePlaybackView Transport { get; init; }

        public required RecordingLoggers Log { get; init; }

        public required StringWriter Out { get; init; }

        public required StringWriter Error { get; init; }

        public required SettingsPresenter Settings { get; init; }

        public List<int> ExitCodes { get; } = [];

        public Dictionary<string, string> Environment { get; } = new(StringComparer.Ordinal);

        public FakeRenderDevice Device { get; } = new();

        /// <summary>Gives the session the stand-in device, as a created one would be.</summary>
        public Rig WithDevice()
        {
            Session.OpenDevice((_, _) => Device, NoAttach).ShouldBeTrue();

            return this;
        }

        public void Dispose()
        {
            Session.Dispose();
            Out.Dispose();
            Error.Dispose();
            Log.Dispose();
        }
    }

    private Rig Build(params string[] arguments) => Build(new ViewerSettings { FrameRateLimit = 0 }, 0.5, arguments);

    private Rig Build(ViewerSettings settings, double frameSeconds = 0.5, params string[] arguments)
    {
        FakeViewerWindow window = new();
        FakePlaybackView transport = new();
        RecordingLoggers log = new();
        StringWriter output = new();
        StringWriter error = new();
        List<int> exits = [];
        Dictionary<string, string> environment = new(_environmentAtStart, StringComparer.Ordinal);
#pragma warning disable CA2000 // The session disposes the provider; the rig disposes the session.
        MapProvider maps = new(
            Path.Combine(_folder, "no-steam-library.vdf"),
            Path.Combine(_folder, "maps"),
            static () => throw new InvalidOperationException("no test here downloads a map"),
            gameFolder: () => _gameFolder);
#pragma warning restore CA2000
        SettingsPresenter owner = new(log, settings, Path.Combine(_folder, "settings.cfg"));

        ViewerSession session = new(
            window,
            transport,
            log,
            arguments,
            new FpsPanelTests.SolidGdi(),
            new ViewerHost(output, error, exits.Add, name => environment.GetValueOrDefault(name), () => new FixedTime(frameSeconds))
            {
                Build = _hostBuild,
                TreeDirty = () =>
                {
                    _dirtyReads++;

                    return true;
                },
            },
            maps,
            owner);

        window.SurfaceColoursTicked = session.SetSurfaceColours;

        Rig rig = new()
        {
            Session = session, Window = window, Transport = transport, Log = log, Out = output, Error = error, Settings = owner,
        };

        // The rig's lists are the ones the host writes to, so they are shared rather than copied.
        exits.Clear();
        _exits = exits;
        _environment = environment;

        return rig;
    }

    private List<int> _exits = [];

    /// <summary>The TF2 folder the session's configs are read from; null is no install.</summary>
    private string? _gameFolder;

    /// <summary>A session whose TF2 install carries this autoexec.cfg.</summary>
    private Rig BuildWithAutoexec(string autoexec, params string[] arguments)
    {
        _gameFolder = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(_gameFolder, "cfg"));
        File.WriteAllText(Path.Combine(_gameFolder, "cfg", "autoexec.cfg"), autoexec);

        return Build(arguments);
    }

    private Dictionary<string, string> _environment = [];

    /// <summary>What the session finds in its environment as it is built, for what it reads only then.</summary>
    private Dictionary<string, string> _environmentAtStart = [];

    private static KeyPress Key(
        string name,
        Func<string?, bool>? chord = null,
        FocusedWidget focus = FocusedWidget.None,
        bool escape = false,
        bool controlOrAlt = false,
        bool repeat = false) =>
        new(
            name,
            controlOrAlt,
            focus,
            chord ?? (binding => string.Equals(binding, name, StringComparison.OrdinalIgnoreCase)),
            escape,
            name,
            repeat);

    /// <summary>What the frame calls between its stages reaches the speakers' output (B1020 review 3), on OpenAL's null device.</summary>
    [Test]
    public void MoreSound_FromTheSession_ReachesTheSpeakers()
    {
        // Before the library is first opened: nothing else in this assembly opens it.
        Environment.SetEnvironmentVariable("ALSOFT_DRIVERS", "null");
        using Rig rig = Build();
        rig.Session.Presenter.OpenAudio();

        if (rig.Session.Presenter.Speakers is not { } speakers)
        {
            Assert.Ignore("no OpenAL device could be opened, not even the null one");
            return;
        }

        rig.Session.MoreSound("the first");
        rig.Session.MoreSound("the second");

        speakers.LongestPart.ShouldBe("the second");
    }

    /// <summary>The frame's sounds hand the output the watcher's `snd_mixahead` and `snd_mix_async`.</summary>
    [Test]
    public void PlaySoundsOver_TheWatchersPaint_IsHandedOver()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, MixAhead = 0.05f, MixAsync = false });
        using AudioOutput output = AudioOutput.InMemory(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        rig.Session.Presenter.PlaySoundsOver(output, static () => null, static () => null, tick: 0);

        output.Painting.ShouldBe(new SoundPainting(0.05f, Apart: false));
    }

    // ---- the render switches ----

    [Test]
    public void SetWireframe_OnThenOff_LogsTheCvarTellsTheDeviceAndAsksForARepaintEachTime()
    {
        using Rig rig = Build().WithDevice();
        int redraws = rig.Window.Count("Redraw");

        rig.Session.SetWireframe(true);
        rig.Device.Wireframe.ShouldBe(1);
        rig.Session.SetWireframe(false);

        rig.Device.Wireframe.ShouldBe(0);
        // The settings record each for this run too (B791), on their own log line.
        rig.Log.Lines.Where(static line => line.StartsWith("[render] mat_wireframe", StringComparison.Ordinal))
            .ShouldBe(["[render] mat_wireframe 1", "[render] mat_wireframe 0"]);
        rig.Log.Count("mat_wireframe 0 (set at run time)").ShouldBe(1);
        (rig.Window.Count("Redraw") - redraws).ShouldBe(2);
    }

    /// <remarks>
    /// B720: a `mat_phong` change reloads every model in TF2 (`materialsystem.dll` `FUN_180018fd0` →
    /// `MATERIAL_RESTORE_VERTEX_FORMAT_CHANGED` → `datacache.dll` `FUN_18000fbe0`), so the models take it as well as the device.
    /// </remarks>
    [Test]
    public void SetPhong_Off_ReachesTheModels()
    {
        using Rig rig = Build().WithDevice();
        bool before = rig.Session.MaterialSwitches.Phong;

        rig.Session.SetPhong(false);

        (before, rig.Session.MaterialSwitches.Phong).ShouldBe((true, false));
    }

    /// <remarks>
    /// B720, D69: a bound key's `mat_phong 0` or `mat_bumpmap 0` takes the menu's route, because in TF2 the ConVar is the
    /// setting and its change reloads every model whoever set it (`materialsystem.dll` `FUN_180018fd0`). The console and an
    /// exec'd cfg announce their sets through the same `ConVarSet` as a key.
    /// </remarks>
    [Test]
    public void KeyPressed_AKeyBoundToEachMaterialSwitch_ReachesTheModels()
    {
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"mat_phong 0\"\nbind \"F8\" \"mat_bumpmap 0\"\n").WithDevice();
        Scene.MaterialSwitches before = rig.Session.MaterialSwitches;

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        Scene.MaterialSwitches afterPhong = rig.Session.MaterialSwitches;
        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        (before, afterPhong, rig.Session.MaterialSwitches).ShouldBe(
            (Scene.MaterialSwitches.Default, new Scene.MaterialSwitches(true, false), new Scene.MaterialSwitches(false, false)));
        rig.Log.Lines.Where(static line => line.StartsWith("[render] mat_", StringComparison.Ordinal))
            .ShouldBe(["[render] mat_phong 0", "[render] mat_bumpmap 0"]);
    }

    /// <remarks>
    /// B671: a key's, the console's or an exec'd cfg's `mat_specular 0` and `mat_fullbright 1` are ConVar sets (D215), so
    /// they reached the settings and stopped there; the device kept drawing what it had. In TF2 the ConVar is the switch:
    /// the shaders hold `mat_fullbright` themselves (`BaseVSShader.cpp:50`, `lightmappedgeneric_dx9_helper.cpp:21`) and
    /// read `mat_specular` in the params pass (`lightmappedgeneric_dx9_helper.cpp:166-170`).
    /// </remarks>
    [Test]
    public void KeyPressed_AKeyBoundToSpecularAndFullbright_ReachesTheDevice()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nbind \"F7\" \"mat_specular 0\"\nbind \"F8\" \"mat_fullbright 1\"\n").WithDevice();
        rig.Window.SpecularTicked = rig.Session.SetSpecular;
        (bool, Fullbright) before = (rig.Device.Specular, rig.Device.Fullbright);

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        (before, (rig.Device.Specular, rig.Device.Fullbright)).ShouldBe(((true, Fullbright.Off), (false, Fullbright.NoLighting)));
    }

    /// <remarks>
    /// B791: `mat_wireframe` is a cheat ConVar, so a config's bind to it is refused with `sv_cheats 0`, and with cheats on it
    /// is the switch, ticking the menu's item, which then reaches the device by the menu's own route; `sv_cheats 0` reverts
    /// it, as TF2 reverts every cheat ConVar it holds (B718). The menu itself stays ungated (D253). `sv_cheats 0` sits on
    /// F8, which has a viewer default (`cl_showfps`): before, a bind to `sv_cheats` lost its key to the default, because
    /// `sv_cheats` is replicated and so not counted as a set the bind makes.
    /// </remarks>
    [Test]
    public void KeyPressed_AConfigsBindToMatWireframe_IsRefusedWithoutCheatsAndIsTheSwitchWithThem()
    {
        using Rig rig = BuildWithAutoexec(
            "bind \"F6\" \"sv_cheats 1\"\nbind \"F7\" \"mat_wireframe 1\"\nbind \"F8\" \"sv_cheats 0\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue("a refused cheat is still the console's answer");
        int refused = rig.Device.Wireframe;
        rig.Session.KeyPressed(Key("F6", static _ => false));
        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        int cheated = rig.Device.Wireframe;
        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        (refused, cheated, rig.Device.Wireframe).ShouldBe((0, 1, 0));
        rig.Window.Told.Where(static told => told.StartsWith("ShowWireframe", StringComparison.Ordinal))
            .ShouldBe(["ShowWireframe True", "ShowWireframe False"]);
    }

    /// <remarks>
    /// **A bind's `mat_wireframe 2` keeps its value** (B791 review 13, Fable): the menu's tick it causes finds the setting
    /// already on and records nothing over it, so `toggle mat_wireframe 2 0` later compares against "2", as TF2's would.
    /// The device takes the 2 too (B803): `engine.dll` `FUN_1800dc720` draws 2 with the z-buffered material.
    /// </remarks>
    [Test]
    public void KeyPressed_ABindOfMatWireframeTwoWithCheats_KeepsTheValueTwo()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nbind \"F7\" \"mat_wireframe 2\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(2);
        rig.Settings.Current.ConVarText("mat_wireframe").ShouldBe("2");
    }

    /// <remarks>
    /// **The value reaches the device as `GetInt` reads it** (B823 review 1, Fable): `WireFrameMode()` is
    /// `mat_wireframe.GetInt()` (`view.h:68`), `atof` truncated as MSVC's `cvttss2si`, so `0x2` is 2 and `nan` is
    /// `0x80000000`, which is not 0 and so draws; C#'s `(int)` of a NaN is 0.
    /// </remarks>
    [TestCase("0x2", 2)]
    [TestCase("nan", int.MinValue)]
    public void KeyPressed_ABindOfMatWireframeAtofReads_TellsTheDeviceGetInt(string value, int expected)
    {
        using Rig rig = BuildWithAutoexec($"sv_cheats 1\nbind \"F7\" \"mat_wireframe {value}\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(expected);
    }

    /// <remarks>
    /// **`mat_wireframe` 1 then 2 reaches the device as 2** (B803): the menu's item is already ticked, so it reports no change,
    /// and the value has to reach the device by the ConVar's own route. Without it the overlay stays the value 1's.
    /// </remarks>
    [Test]
    public void KeyPressed_MatWireframeTwoAfterOne_TellsTheDeviceTwo()
    {
        using Rig rig = BuildWithAutoexec(
            "sv_cheats 1\nbind \"F6\" \"mat_wireframe 1\"\nbind \"F7\" \"mat_wireframe 2\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Session.KeyPressed(Key("F6", static _ => false)).ShouldBeTrue();
        int first = rig.Device.Wireframe;
        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        (first, rig.Device.Wireframe).ShouldBe((1, 2));
    }

    /// <remarks>
    /// **A config's own `mat_wireframe 2` keeps its value when the device opens** (B791 review 14, Fable): the hand-over's
    /// tick finds the console's value already on and records nothing over it, so `toggle mat_wireframe 2 0` goes 2 to 0,
    /// as TF2's would. Before, the settings recorded "1", which shadowed the console's "2", and the toggle set 2 again.
    /// </remarks>
    [Test]
    public void KeyPressed_ATwoZeroToggleAfterAConfigsWireframeTwo_TurnsItOff()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nmat_wireframe 2\nbind \"F7\" \"toggle mat_wireframe 2 0\"\n");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;
        rig.WithDevice();
        rig.Device.Wireframe.ShouldBe(2, "the control: the config's line reached the device");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// **`sv_cheats 0` reverts a wireframe a watcher config turned on** (B791 review 15, Fable): the config's line lives in
    /// the console, not the settings, and the revert reads both, as the console's own value does; TF2 reverts every cheat
    /// ConVar wherever it was set.
    /// </remarks>
    [Test]
    public void KeyPressed_SvCheatsZeroAfterAConfigsWireframe_ClearsTheDevice()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nmat_wireframe 2\nbind \"F8\" \"sv_cheats 0\"\n");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;
        rig.WithDevice();
        rig.Device.Wireframe.ShouldBe(2, "the control: the config's line reached the device");

        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// **`sv_cheats 0` reverts a wireframe the menu turned on, too** (B791 review 11, Sonnet): the menu records its value for
    /// the run, so the revert finds `mat_wireframe 1` and announces `0`, which unticks the item and clears the device.
    /// </remarks>
    [Test]
    public void KeyPressed_SvCheatsZeroAfterTheMenuSetWireframe_ClearsTheDevice()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nbind \"F8\" \"sv_cheats 0\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;
        rig.Window.ShowWireframe(true);
        rig.Device.Wireframe.ShouldBe(1, "the control: the menu's tick reached the device");

        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// B791: the menu's wireframe is recorded for this run, as its fullbright is (B671 review, D215), so a `toggle
    /// mat_wireframe` after it reads what the menu set and turns it off; without the record it read 0 and set 1.
    /// </remarks>
    [Test]
    public void KeyPressed_AToggleAfterTheMenuSetWireframe_ActsOnTheMenusValue()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nbind \"F7\" \"toggle mat_wireframe\"\n").WithDevice();
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Window.ShowWireframe(true);
        rig.Device.Wireframe.ShouldBe(1, "the control: the menu's tick reached the device");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// B725 glint review 2: `r_glint_alwaysdraw` and `r_glint_procedural` are read by the studio render at each eye draw
    /// (`studiorender.dll` `0x18001e071`, `0x18001e0ad`), so a set from a key, the console or an exec'd cfg mid-demo is the
    /// switch, as B671's are. Before, only the hand-over at device creation gave them to the device.
    /// </remarks>
    [Test]
    public void KeyPressed_AKeyBoundToEachGlintConVar_ReachesTheDevice()
    {
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"r_glint_alwaysdraw 1\"\nbind \"F8\" \"r_glint_procedural 1\"\n").WithDevice();
        GlintSwitches before = rig.Device.EyeGlint;
        int redraws = rig.Window.Count("Redraw");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        GlintSwitches afterAlways = rig.Device.EyeGlint;
        int afterFirst = rig.Window.Count("Redraw") - redraws;
        rig.Session.KeyPressed(Key("F8", static _ => false)).ShouldBeTrue();

        (before, afterAlways, rig.Device.EyeGlint).ShouldBe(
            (default(GlintSwitches), new GlintSwitches(true, false), new GlintSwitches(true, true)));
        (afterFirst, rig.Window.Count("Redraw") - redraws).ShouldBe((1, 2), "a paused viewer repaints once per set");
        rig.Log.Lines.Where(static line => line.StartsWith("[render] r_glint_", StringComparison.Ordinal))
            .ShouldBe(["[render] r_glint_alwaysdraw 1", "[render] r_glint_procedural 1"]);
    }

    /// <remarks>
    /// B790: each of these the engine reads where it uses it (cited at `SettingsPresenter.LiveDeviceConVars`) — so a set from a key, the console or an exec'd
    /// cfg mid-demo is the switch. Before, only the hand-over at device creation gave them to the device. The control is
    /// the hand-over itself: it set the property, and not to the key's value.
    /// </remarks>
    [TestCase("mat_disable_bloom 1", "DisableBloom True")]
    [TestCase("mat_colorcorrection 0", "ColorCorrects False")]
    [TestCase("r_lightmap_bicubic 0", "BicubicLightmap False")]
    [TestCase("mat_picmip 2", "PicMip 2")]
    [TestCase("mat_queue_mode 0", "QueueMode 0")]
    [TestCase("mat_filterlightmaps 0", "FilterLightmaps False")]
    [TestCase("r_shader_srgb 1", "ShaderSrgb 1")]
    [TestCase("mat_force_tonemap_scale 2", "ForceToneMapScale 2")]
    [TestCase("cl_drawhud 0", "DrawHud False")]
    [TestCase("r_3dsky 0", "Draw3dSky 0")]
    [TestCase("cl_detaildist 500", "DetailDistance 500")]
    [TestCase("cl_detailfade 100", "DetailFadeWidth 100")]
    [TestCase("cl_drawmonitors 0", "DrawMonitors False")]
    public void KeyPressed_AKeyBoundToADeviceConVar_ReachesTheDevice(string set, string handed)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(handed);

        // `sv_cheats 1` because `cl_drawhud` and `mat_force_tonemap_scale` are cheats, which a bind cannot set without it
        // (D253); the route is the question here, not that gate.
        using Rig rig = BuildWithAutoexec($"sv_cheats 1\nbind \"F7\" \"{set}\"\n");
        FakeViewerDevice device = new();
        rig.Session.OpenDevice((_, _) => rig.Device, (_, specularOff, setFullbright) => rig.Settings.ApplyOver(device, specularOff, setFullbright))
            .ShouldBeTrue();
        string property = handed.Split(' ')[0] + " ";
        (device.Set.Count(entry => entry.StartsWith(property, StringComparison.Ordinal)), device.Set.Contains(handed))
            .ShouldBe((1, false), "the control: the hand-over set it once, to the config's value");
        int sets = device.Set.Count;
        int redraws = rig.Window.Count("Redraw");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        device.Set.Skip(sets).ShouldBe([handed]);
        (rig.Window.Count("Redraw") - redraws).ShouldBe(1, "a paused viewer repaints once per set");
        rig.Log.Lines.ShouldContain($"[render] {set}");
    }

    /// <remarks>
    /// B790 review 1: a device let go — released at shutdown, or one whose opening failed after the hand-over — takes no
    /// later set. The control is the same key before the release, which reaches it.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void KeyPressed_ADeviceConVarAfterTheDeviceIsLetGo_ReachesNothing(bool failedOpening)
    {
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"r_3dsky 0\"\nbind \"F8\" \"r_3dsky 1\"\n");
        FakeViewerDevice device = new();
        bool opened = rig.Session.OpenDevice(
            (_, _) => rig.Device,
            (_, specularOff, setFullbright) =>
            {
                rig.Settings.ApplyOver(device, specularOff, setFullbright);

                if (failedOpening)
                {
                    throw new InvalidOperationException("no adapter");
                }
            });

        if (!failedOpening)
        {
            rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
            device.Set[^1].ShouldBe("Draw3dSky 0", "the control: a held device takes the set");
            rig.Session.ReleaseDevice();
        }

        int sets = device.Set.Count;
        rig.Session.KeyPressed(Key("F8", static _ => false));

        (opened, device.Set.Count - sets).ShouldBe((!failedOpening, 0));
    }

    /// <remarks>
    /// **The menu writes the ConVar too** (B671 review, D215), as `SetPhong` does: unticked from the menu, `mat_specular`
    /// must read 0 to a later `toggle`, which then turns reflections back on; and a menu fullbright must be in the settings
    /// for `sv_cheats 0` to put it back to 0, as TF2 reverts every cheat ConVar it holds. Before, the toggle read 1 and set
    /// 0 again, and the revert found the default and skipped the device.
    /// </remarks>
    [Test]
    public void KeyPressed_AToggleAndACheatsOffAfterTheMenuSetSpecularAndFullbright_ActOnTheMenusValues()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nbind \"F7\" \"sv_cheats 0\"\nbind \"F9\" \"toggle mat_specular\"\n").WithDevice();
        rig.Window.SpecularTicked = rig.Session.SetSpecular;

        rig.Session.SetSpecular(false);
        rig.Session.SetFullbright(Fullbright.NoLighting);
        (rig.Device.Specular, rig.Device.Fullbright).ShouldBe((false, Fullbright.NoLighting), "the control: the menu reached the device");

        rig.Session.KeyPressed(Key("F9", static _ => false)).ShouldBeTrue();
        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        (rig.Device.Specular, rig.Device.Fullbright).ShouldBe((true, Fullbright.Off));
    }

    [Test]
    public void SetRenderSwitches_EachOne_ReachesItsOwnDevicePropertyUnderValvesName()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.SetDrawWorld(false);
        rig.Session.SetDrawEntities(false);
        rig.Session.SetSpecular(false);
        rig.Session.SetPhong(false);

        // `mat_phong` reaches the device by the material switches' route with `mat_bumpmap` (B720): ViewerPresenterTests.
        (rig.Device.DrawWorld, rig.Device.DrawEntities, rig.Device.Specular).ShouldBe((false, false, false));
        rig.Device.Wireframe.ShouldBe(0, "no switch throws its neighbour");
        rig.Log.Lines.Where(static line => line.StartsWith("[render] r_draw", StringComparison.Ordinal) || line.StartsWith("[render] mat_", StringComparison.Ordinal))
            .ShouldBe(["[render] r_drawworld 0", "[render] r_drawentities 0", "[render] mat_specular 0", "[render] mat_phong 0"]);
    }

    [Test]
    public void SetWireframe_BeforeThereIsADevice_StillLogsAndRepaints()
    {
        using Rig rig = Build();

        rig.Session.SetWireframe(true);

        rig.Log.Count("[render] mat_wireframe 1").ShouldBe(1);
        rig.Window.Count("Redraw").ShouldBe(1);
    }

    [Test]
    public void SetFullbright_LightingOnly_TicksItsItemLogsTheValueAndTellsTheDevice()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.SetFullbright(Fullbright.LightingOnly);

        rig.Session.Fullbright.ShouldBe(Fullbright.LightingOnly);
        rig.Device.Fullbright.ShouldBe(Fullbright.LightingOnly);
        rig.Window.Told.ShouldContain("ShowFullbright 2");
        rig.Log.Count("[render] mat_fullbright 2").ShouldBe(1);
    }

    [Test]
    public void SetDebugMode_ASecondView_KeepsTheFirstAndHandsTheDeviceBoth()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.SetDebugMode(static (modes, on) => modes with { Luxels = on }, true);
        rig.Session.SetDebugMode(static (modes, on) => modes with { DrawFlat = on }, true);

        rig.Device.Debug.ShouldBe(DebugModes.None with { Luxels = true, DrawFlat = true });

        rig.Session.SetDebugMode(static (modes, on) => modes with { Luxels = on }, false);

        rig.Device.Debug.ShouldBe(DebugModes.None with { DrawFlat = true });
        rig.Log.Count("[render] debug views: ").ShouldBe(3);
    }

    [Test]
    public void SetSurfaceColours_OnThenOff_WritesTheLegendOnceAndThenSaysOff()
    {
        using Rig rig = Build();

        rig.Session.SetSurfaceColours(true);
        rig.Session.SetSurfaceColours(false);

        rig.Log.Count("[render] surface colours on — grey-blue brushwork").ShouldBe(1);
        rig.Log.Count("[render] surface colours off").ShouldBe(1);
        rig.Window.Count("Redraw").ShouldBe(2);
    }

    [Test]
    public void SetFullScreenExclusive_WhileWindowed_TicksTheItemAndLeavesTheDeviceAlone()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.SetFullScreenExclusive(true);

        rig.Session.FullScreenExclusive.ShouldBeTrue();
        rig.Window.Told.ShouldContain("ShowFullScreenExclusive True");
        rig.Device.Exclusive.ShouldBeEmpty("the mode is entered when the window goes full screen, not when it is chosen");
    }

    [Test]
    public void SetFullScreenExclusive_WhileFullScreenAndRefused_AsksTheDeviceAndSaysItWasRefused()
    {
        using Rig rig = Build().WithDevice();
        rig.Window.IsFullScreen = true;
        rig.Device.GrantsExclusive = false;

        rig.Session.SetFullScreenExclusive(true);

        rig.Device.Exclusive.ShouldBe([true]);
        rig.Window.Status.ShouldBe(SettingsPresenter.ExclusiveFullScreenRefused);
    }

    [Test]
    public void EnteredFullScreen_WithExclusiveChosen_TakesTheDisplayAndLeavingGivesItBack()
    {
        using Rig rig = Build(new ViewerSettings { FullScreenMode = FullScreenMode.Exclusive }).WithDevice();

        rig.Session.EnteredFullScreen();
        rig.Session.LeavingFullScreen();

        rig.Device.Exclusive.ShouldBe([true, false]);
        rig.Window.Told.ShouldNotContain("Status: " + SettingsPresenter.ExclusiveFullScreenRefused);
    }

    [Test]
    public void EnteredFullScreen_WithBorderlessChosen_AsksTheDeviceNothing()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.EnteredFullScreen();

        rig.Device.Exclusive.ShouldBeEmpty();
    }

    [Test]
    public void EnteredFullScreen_ExclusiveRefused_SaysSoInTheStatus()
    {
        using Rig rig = Build(new ViewerSettings { FullScreenMode = FullScreenMode.Exclusive }).WithDevice();
        rig.Device.GrantsExclusive = false;

        rig.Session.EnteredFullScreen();

        rig.Window.Status.ShouldBe(SettingsPresenter.ExclusiveFullScreenRefused);
    }

    [Test]
    public void SetTextureQuality_ALevel_TicksItRemembersItAndSaysWhenItApplies()
    {
        using Rig rig = Build();

        rig.Session.SetTextureQuality(nameof(TextureQuality.Low));

        rig.Session.TextureQuality.ShouldBe(nameof(TextureQuality.Low));
        rig.Window.Told.ShouldContain("ShowTextureQuality " + nameof(TextureQuality.Low));
        rig.Window.Status.ShouldNotBeNullOrEmpty();
        rig.Window.Status.ShouldNotBe("No demo loaded.");
    }

    // ---- the device ----

    [Test]
    public void OpenDevice_WhenTheMachineGivesOne_SaysTheFrameRateLineThenTheSizeAndThatDirect3DIsReady()
    {
        using Rig rig = Build();

        rig.Session.HasDevice.ShouldBeFalse();
        rig.Window.Viewport = (800, 600);
        rig.Session.OpenDevice((_, _) => rig.Device, NoAttach).ShouldBeTrue();

        rig.Session.HasDevice.ShouldBeTrue();
        rig.Window.Status.ShouldBe("Direct3D ready.");
        string[] render = [.. rig.Log.Lines.Where(static line => line.StartsWith("[render] ", StringComparison.Ordinal))];
        render[^1].ShouldBe("[render] device created for a 800x600 viewport");
        render[^2].ShouldBe("[render] " + rig.Session.Settings.FrameRateLine);
    }

    [Test]
    public void OpenDevice_WhenTheMachineRefuses_SaysWhyInTheStatusLogsItAndAnswersFalse()
    {
        using Rig rig = Build();

        rig.Session.OpenDevice(static (_, _) => throw new InvalidOperationException("no adapter"), NoAttach).ShouldBeFalse();

        rig.Session.HasDevice.ShouldBeFalse();
        rig.Window.Status.ShouldBe("Direct3D unavailable: no adapter");
        rig.Log.Count("[render] creating the Direct3D device").ShouldBe(1);
        rig.Log.Count("device created for").ShouldBe(0);
    }

    /// <remarks>
    /// B671 review: the device is held before the hand-over now, so a hand-over that throws must let it go again. Kept, the
    /// session would draw frames through a device whose status line says it is unavailable.
    /// </remarks>
    [Test]
    public void OpenDevice_WhenTheHandOverThrows_HoldsNoDeviceAndAnswersFalse()
    {
        using Rig rig = Build();

        rig.Session.OpenDevice(
            (_, _) => rig.Device,
            static (_, _, _) => throw new InvalidOperationException("hand-over failed")).ShouldBeFalse();

        rig.Session.HasDevice.ShouldBeFalse();
        rig.Window.Status.ShouldBe("Direct3D unavailable: hand-over failed");
    }

    [Test]
    public async Task OpenDevice_WithADemoAlreadyOpen_LeavesTheDemosStatusAlone()
    {
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("first")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        string? before = rig.Window.Status;

        rig.Session.OpenDevice((_, _) => rig.Device, NoAttach).ShouldBeTrue();

        rig.Window.Status.ShouldBe(before);
    }

    /// <remarks>
    /// B671: `+mat_specular 0` and `+mat_fullbright 1` were logged as set and reached no device, so a `--shot` with either
    /// was its control's picture. The hand-over runs the menu's own two calls (`SettingsPresenter.ApplyOver`), and both
    /// reached for the session's device while it was still unassigned. The window here routes an unticked Reflections
    /// item back to `SetSpecular`, as the real menu's `CheckedChanged` does.
    /// </remarks>
    [Test]
    public void OpenDevice_WithSpecularOffAndFullbright1InTheSettings_HandsBothToTheDevice()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, Specular = false, Fullbright = 1 });
        rig.Window.SpecularTicked = rig.Session.SetSpecular;

        rig.Device.Specular.ShouldBeTrue("the control: a new device starts with reflections on");
        rig.Device.Fullbright.ShouldBe(Fullbright.Off, "the control: a new device starts lit");

        rig.Session.OpenDevice(
            (_, _) => rig.Device,
            (_, specularOff, setFullbright) => rig.Settings.ApplyOver(new FakeViewerDevice(), specularOff, setFullbright)).ShouldBeTrue();

        rig.Device.Specular.ShouldBeFalse();
        rig.Device.Fullbright.ShouldBe(Fullbright.NoLighting);
    }

    /// <remarks>
    /// B791: `+sv_cheats 1 +mat_wireframe 1` stores the ConVar (`LaunchOptionsTests`), and the hand-over ticks the menu's
    /// item from it, as a set at run time does, so the device draws wireframe from its first frame. Before, nothing at
    /// startup read `mat_wireframe` and the launch line's set reached nothing.
    /// </remarks>
    [Test]
    public void OpenDevice_WithMatWireframe1InTheSettings_TicksTheMenuWhichTellsTheDevice()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }.Set("mat_wireframe", "1"));
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Device.Wireframe.ShouldBe(0, "the control: a new device starts solid");

        rig.Session.OpenDevice((_, _) => rig.Device, NoAttach).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(1);
        rig.Window.Told.ShouldContain("ShowWireframe True", "the menu is ticked, so its first click turns wireframe off");
    }

    /// <remarks>
    /// **A watcher config's own `mat_wireframe 1`, under `sv_cheats 1`, reaches the device it opens** (B791 review 9, Fable):
    /// the console keeps a config's line, not the settings, so the hand-over reads the client value the console holds too.
    /// </remarks>
    [Test]
    public void OpenDevice_AfterAConfigSetMatWireframeWithCheats_DrawsWireframe()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\nmat_wireframe 1\n");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.WithDevice();

        rig.Device.Wireframe.ShouldBe(1);
    }

    /// <remarks>
    /// **A launch cheat runs after the configs, so an autoexec's `sv_cheats 1` admits it** (B811). TF2's shipped
    /// `cfg/valve.rc` (read from `tf2_misc_dir.vpk`) runs `exec autoexec.cfg` and only then `stuffcmds`, which executes the
    /// command line's `+` commands. The control: the same launch line with an autoexec that leaves cheats off is refused.
    /// </remarks>
    [Test]
    public void OpenDevice_ALaunchMatWireframeAfterAnAutoexecsSvCheats_DrawsWireframe()
    {
        using (Rig refused = BuildWithAutoexec("cl_showfps 0\n", "+mat_wireframe", "1"))
        {
            refused.Window.WireframeTicked = refused.Session.SetWireframe;
            refused.WithDevice();
            refused.Device.Wireframe.ShouldBe(0, "the control: cheats off in the configs, the launch line is refused");
        }

        using Rig rig = BuildWithAutoexec("sv_cheats 1\n", "+mat_wireframe", "1");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.WithDevice();

        rig.Device.Wireframe.ShouldBe(1);
    }

    /// <remarks>
    /// **A typed cheat ConVar set after the configs reaches the settings its readers read** (B811 review 1, Fable):
    /// `cl_drawhud` is read from `ViewerSettings.DrawHud`, not from the console. An autoexec's `sv_cheats 1` and a launch
    /// `+cl_drawhud 0`: the run's settings say no HUD. The control: without `sv_cheats`, they still draw it.
    /// </remarks>
    [Test]
    public void Build_ALaunchClDrawhudAfterAnAutoexecsSvCheats_ReachesTheSettings()
    {
        using (Rig refused = BuildWithAutoexec("cl_showfps 0\n", "+cl_drawhud", "0"))
        {
            refused.Settings.Current.DrawHud.ShouldBeTrue("the control: cheats off, the launch line is refused");
        }

        using Rig rig = BuildWithAutoexec("sv_cheats 1\n", "+cl_drawhud", "0");

        rig.Settings.Current.DrawHud.ShouldBeFalse();
    }

    /// <remarks>
    /// **A launch cheat nothing admits is refused with TF2's line** (B811 review 1, Fable): no `sv_cheats` anywhere.
    /// </remarks>
    [Test]
    public void Build_ALaunchCheatNothingAdmits_LogsTf2sRefusal()
    {
        using Rig rig = BuildWithAutoexec("cl_showfps 0\n", "+mat_wireframe", "1");

        rig.Log.Count("Can't use cheat cvar mat_wireframe in multiplayer").ShouldBe(1);
    }

    /// <remarks>
    /// **An autoexec's typed ConVars reach the run's settings, where their readers look** (B816): TF2 runs `autoexec.cfg`
    /// (`cfg/valve.rc`), so an autoexec's `fps_max 123` and, under its `sv_cheats 1`, `cl_drawhud 0` are the run's values.
    /// The control: an autoexec that sets neither leaves both at the rig's saved values.
    /// </remarks>
    [Test]
    public void Build_AnAutoexecsTypedConVars_ReachTheSettings()
    {
        using (Rig control = BuildWithAutoexec("cl_showfps 0\n"))
        {
            control.Settings.Current.FrameRateLimit.ShouldBe(0, "the control: the rig's saved value");
            control.Settings.Current.DrawHud.ShouldBeTrue("the control: nothing hides the HUD");
        }

        using Rig rig = BuildWithAutoexec("fps_max 123\nsv_cheats 1\ncl_drawhud 0\n");

        rig.Settings.Current.FrameRateLimit.ShouldBe(123);
        rig.Settings.Current.DrawHud.ShouldBeFalse();
    }

    /// <remarks>
    /// **TF2's `config.cfg` ranks below the viewer's own saved settings, which play its part** (D264, the owner's pick):
    /// a saved `fps_max 144` survives a `config.cfg` that says 77. The control: the same line in `autoexec.cfg`, the
    /// player's hand-written layer, wins over the saved value, as in TF2.
    /// </remarks>
    [Test]
    public void Build_ASavedConVarAlsoInTf2sConfigCfg_KeepsTheSavedValue()
    {
        _gameFolder = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(_gameFolder, "cfg"));
        ViewerSettings saved = new ViewerSettings { FrameRateLimit = 0 }.Set("fps_max", "144");

        File.WriteAllText(Path.Combine(_gameFolder, "cfg", "autoexec.cfg"), "fps_max 77\n");
        using (Rig control = Build(saved))
        {
            control.Settings.Current.FrameRateLimit.ShouldBe(77, "the control: autoexec.cfg wins over the saved value");
        }

        File.Delete(Path.Combine(_gameFolder, "cfg", "autoexec.cfg"));
        File.WriteAllText(Path.Combine(_gameFolder, "cfg", "config.cfg"), "fps_max 77\n");
        using Rig rig = Build(saved);

        rig.Settings.Current.FrameRateLimit.ShouldBe(144);
    }

    /// <remarks>
    /// **What is read once at startup is read after the configs** (B816 review 1, Fable, Sonnet): an autoexec's
    /// `mat_hdr_level 0` is the lighting every loader takes, as the settings say. The control: without it, the saved 2.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void Build_AnAutoexecsMatHdrLevel_IsTheLightingTheLoadersTake()
    {
        // The level is process-wide: put back what this found, so no later test loads a map at 0 (review 7, Grok).
        int before = Content.Bsp.BspHdr.MatHdrLevel;

        try
        {
            using (Rig control = BuildWithAutoexec("cl_showfps 0\n"))
            {
                Content.Bsp.BspHdr.MatHdrLevel.ShouldBe(control.Settings.Current.HdrLevel, "the control: the saved level");
                control.Settings.Current.HdrLevel.ShouldNotBe(0);
            }

            using Rig rig = BuildWithAutoexec("mat_hdr_level 0\n");

            rig.Settings.Current.HdrLevel.ShouldBe(0);
            Content.Bsp.BspHdr.MatHdrLevel.ShouldBe(0);
        }
        finally
        {
            Content.Bsp.BspHdr.MatHdrLevel = before;
        }
    }

    /// <remarks>
    /// **A folder chosen before any map reads its autoexec's `mat_hdr_level` into the lighting too** (B816 review 2, Grok):
    /// no map has been read, so the first one must take the new value. The control: before the folder, the saved level.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void GameFolderChosen_WhoseAutoexecSetsMatHdrLevel_IsTheLightingTheLoadersTake()
    {
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), "mat_hdr_level 0\n");
        int before = Content.Bsp.BspHdr.MatHdrLevel;

        try
        {
            using Rig rig = Build();

            Content.Bsp.BspHdr.MatHdrLevel.ShouldNotBe(0, "the control: the saved level before the folder");

            _gameFolder = tf;
            rig.Session.GameFolderChosen(tf);

            rig.Window.Status.ShouldNotBeNull().ShouldStartWith(SettingsPresenter.GameFolderSet, Case.Sensitive, "the folder taken");
            Content.Bsp.BspHdr.MatHdrLevel.ShouldBe(0);
        }
        finally
        {
            // Process-wide: put back what this found (review 7, Grok).
            Content.Bsp.BspHdr.MatHdrLevel = before;
        }
    }

    /// <remarks>
    /// **An instrument's run reads none of the machine's configs** (B816 review 5): `TF2VIEW_NO_CONFIGS=1` leaves an
    /// autoexec's `fps_max 123` out of the run. The control: without it, 123.
    /// </remarks>
    [Test]
    public void Build_WithNoConfigs_ReadsNoAutoexec()
    {
        using (Rig control = BuildWithAutoexec("fps_max 123\n"))
        {
            control.Settings.Current.FrameRateLimit.ShouldBe(123, "the control: the autoexec is read");
        }

        _environmentAtStart[ViewerSession.NoConfigsVariable] = "1";
        using Rig rig = BuildWithAutoexec("fps_max 123\n");

        rig.Settings.Current.FrameRateLimit.ShouldBe(0, "the rig's saved value");
        rig.Log.Count("no config is read").ShouldBe(1);
    }

    /// <remarks>
    /// **The launch line runs as `stuffcmds`, not through a file's line reader** (B820 review 9, Sonnet): the reader would
    /// make `\\` into `\`. The control: the same value from the autoexec, a file, loses one.
    /// </remarks>
    [Test]
    public void Build_ALaunchValueWithTwoBackslashes_ReachesTheConVarWhole()
    {
        using (Rig control = BuildWithAutoexec("cl_voice_filter \"a\\\\b\"\n"))
        {
            control.Settings.ConVar("cl_voice_filter").ShouldBe("a\\b", "the control: a file line is unescaped");
        }

        using Rig rig = BuildWithAutoexec(string.Empty, "+cl_voice_filter", "a\\\\b");

        rig.Settings.ConVar("cl_voice_filter").ShouldBe("a\\\\b");
    }

    /// <remarks>
    /// **A launch `+command` that is no ConVar runs, as `stuffcmds` runs it** (B824): `+toggle cl_showfps` reaches the
    /// console as `toggle cl_showfps` after the configs, where before only a declared ConVar's set was handed on. The
    /// control: without it, the readout stays off.
    /// </remarks>
    [Test]
    public void Build_ALaunchCommandThatIsNoConVar_RunsAfterTheConfigs()
    {
        using (Rig control = BuildWithAutoexec("cl_showfps 0\n"))
        {
            control.Settings.ConVar("cl_showfps").ShouldBe("0", "the control");
        }

        using Rig rig = BuildWithAutoexec("cl_showfps 0\n", "+toggle", "cl_showfps");

        rig.Settings.ConVar("cl_showfps").ShouldBe("1");
    }

    /// <remarks>
    /// **A refused replicated cheat's line still runs its other statements** (B824 review 2, Fable): the console refuses
    /// the set, the server's value, and runs what follows the `;`, as TF2's `stuffcmds` paste would. The control: without
    /// the launch option, the readout stays off.
    /// </remarks>
    [Test]
    public void Build_ARefusedReplicatedCheatOnTheLaunchLine_StillRunsTheRestOfItsLine()
    {
        using (Rig control = BuildWithAutoexec("cl_showfps 0\n"))
        {
            control.Settings.ConVar("cl_showfps").ShouldBe("0", "the control");
        }

        using Rig rig = BuildWithAutoexec("cl_showfps 0\n", "+cl_forwardspeed", "500;toggle cl_showfps");

        rig.Settings.ConVar("cl_showfps").ShouldBe("1");
        rig.Settings.ConVar("cl_forwardspeed").ShouldNotBe("500", "the server's ConVar is not the client's to set");
    }

    /// <remarks>
    /// **A launch path with spaces stays whole** (B824 review 1, Sonnet): `+cl_screenshot_folder` is the viewer's own
    /// setting, no engine ConVar, so the launch line's store is its only route, and the folder must not be cut at the
    /// space. The control: a path with no space.
    /// </remarks>
    [Test]
    public void Launch_AViewerFolderWithASpace_ReachesTheSettingWhole()
    {
        string plain = Path.Combine(_folder, "shots");
        string spaced = Path.Combine(_folder, "my shots");

        Launch("+" + ViewerSettings.ScreenshotFolderCommand, plain).ScreenshotFolder.ShouldBe(plain, "the control");

        Launch("+" + ViewerSettings.ScreenshotFolderCommand, spaced).ScreenshotFolder.ShouldBe(spaced);

        static ViewerSettings Launch(params string[] arguments) =>
            LaunchOptionsReader.Read(arguments, new ViewerSettings(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).Settings;
    }

    /// <remarks>
    /// **A declared ConVar's value with a space stays whole after the configs** (B824 review 1, Sonnet): `stuffcmds` pastes
    /// it unquoted, and the console sets a ConVar from `ArgS`, the whole rest of the line (B823; `convar.cpp:432-451`), so
    /// `cl_voice_filter a b` sets `a b`. The control: a one-word value.
    /// </remarks>
    [Test]
    public void Build_ALaunchConVarValueWithASpace_ReachesTheConVarWhole()
    {
        using (Rig control = BuildWithAutoexec(string.Empty, "+cl_voice_filter", "ab"))
        {
            control.Settings.ConVar("cl_voice_filter").ShouldBe("ab", "the control");
        }

        using Rig rig = BuildWithAutoexec(string.Empty, "+cl_voice_filter", "a b");

        rig.Settings.ConVar("cl_voice_filter").ShouldBe("a b");
    }

    /// <remarks>
    /// **The launch line's ConVar wins over the configs', as `stuffcmds` running after `exec` gives** (B816; B811 review 3):
    /// an autoexec's `fps_max 123` and a launch `+fps_max 60` end at 60. The control: without the launch option, 123.
    /// </remarks>
    [Test]
    public void Build_ALaunchConVarAlsoInTheAutoexec_EndsAtTheLaunchValue()
    {
        using (Rig control = BuildWithAutoexec("fps_max 123\n"))
        {
            control.Settings.Current.FrameRateLimit.ShouldBe(123, "the control: the autoexec's value");
        }

        using Rig rig = BuildWithAutoexec("fps_max 123\n", "+fps_max", "60");

        rig.Settings.Current.FrameRateLimit.ShouldBe(60);
    }

    /// <remarks>
    /// **The launch line is one buffer, so a command too long for it drops every later one** (B830): `stuffcmds`
    /// (`engine.dll` build 1007 FUN_1801683d0) pastes every `+command` into one text and adds it once, and
    /// `CCommandBuffer::AddText` (`src/tier1/commandbuffer.cpp:209-247`) queues each command in turn and returns at the first
    /// of 511 bytes or more (`InsertCommand`, `:120-126`). So the `toggle` before the long `alias` runs, and the
    /// `fps_max 60` after it does not. The control: without the long alias, `fps_max` ends at 60.
    /// </remarks>
    [Test]
    public void Build_ALaunchCommandOf511BytesBeforeAnother_RefusesItAndEveryLaterOne()
    {
        string tooLong = "a " + new string('x', 600);

        using (Rig control = BuildWithAutoexec("fps_max 123\ncl_showfps 0\n", "+toggle", "cl_showfps", "+fps_max", "60"))
        {
            control.Settings.Current.FrameRateLimit.ShouldBe(60, "the control");
        }

        using Rig rig = BuildWithAutoexec(
            "fps_max 123\ncl_showfps 0\n", "+toggle", "cl_showfps", "+alias", tooLong, "+fps_max", "60");

        rig.Settings.ConVar("cl_showfps").ShouldBe("1", "the command before the long one runs");
        rig.Settings.Current.FrameRateLimit.ShouldBe(123);
    }

    /// <remarks>
    /// **A bind a key's alias makes at run time reaches the bindings the window shows** (B821): `F7` runs an alias that
    /// binds `F8` to the screenshot. TF2 has one bind table, which its binding menu reads (*not read*; the menu is closed),
    /// so the projection must follow the console. The control: before `F7`, `F8` takes no screenshot.
    /// </remarks>
    [Test]
    public void Bindings_AfterAKeysAliasBindsAtRunTime_NameTheNewKey()
    {
        string screenshot = KeyBindings.Commands[ViewerAction.Screenshot];
        using Rig rig = BuildWithAutoexec($"unbindall\nalias rebind \"bind F8 {screenshot}\"\nbind F7 rebind\n");
        rig.Session.Bindings.KeyFor(ViewerAction.Screenshot).ShouldNotBe("F8", "the control: F8 is not bound yet");

        rig.Session.KeyPressed(Key("F7")).ShouldBeTrue();
        rig.Session.KeyUp("F7");

        rig.Session.Bindings.KeyFor(ViewerAction.Screenshot).ShouldBe("F8");
    }

    /// <remarks>
    /// **An alias defined at run time retires the default it now claims** (B821 review 1, Fable): after `unbindall`, the
    /// screenshot's default key answers only as this viewer's fallback; `F8` is bound to `shot`, which `F7` defines as the
    /// screenshot. Before, nothing claims the screenshot, so the fallback keeps it; after, the claim is `F8`'s and the
    /// fallback retires. The control: before `F7`, the default's key.
    /// </remarks>
    [Test]
    public void Bindings_AfterAnAliasClaimsADefaultsAction_NoLongerNameTheDefaultKey()
    {
        string screenshot = KeyBindings.Commands[ViewerAction.Screenshot];
        using Rig rig = BuildWithAutoexec($"unbindall\nbind F8 shot\nalias define \"alias shot {screenshot}\"\nbind F7 define\n");
        string defaultKey = rig.Session.Bindings.KeyForCommand(screenshot).ShouldNotBeNull("the control: the default holds it");

        rig.Session.KeyPressed(Key("F7")).ShouldBeTrue();
        rig.Session.KeyUp("F7");

        rig.Session.Bindings.KeyForCommand(screenshot).ShouldNotBe(defaultKey);
    }

    /// <remarks>
    /// **The window is told the bindings again when a key changed them, and only then** (B821 review 1, Sonnet): its menu
    /// carries each item's shortcut key, set when it was built. `F6` redefines an alias no key reaches, as a null-cancel
    /// script does on every press (review 2, Grok): its table is unchanged, so the window is told nothing.
    /// </remarks>
    [Test]
    public void KeyPressed_AKeyWhoseAliasBinds_TellsTheWindowTheBindingsOnce()
    {
        string screenshot = KeyBindings.Commands[ViewerAction.Screenshot];
        using Rig rig = BuildWithAutoexec(
            $"unbindall\nalias rebind \"bind F8 {screenshot}\"\nbind F7 rebind\nalias noise \"alias unused echo\"\nbind F6 noise\n");
        int before = rig.Window.Told.Count(told => told == "ShowBindings");

        rig.Session.KeyPressed(Key("F6"));
        rig.Session.KeyUp("F6");
        rig.Window.Told.Count(told => told == "ShowBindings").ShouldBe(before, "the control: F6 changed no key's meaning");

        rig.Session.KeyPressed(Key("F7"));
        rig.Session.KeyUp("F7");

        rig.Window.Told.Count(told => told == "ShowBindings").ShouldBe(before + 1);
        rig.Window.ShownBindings.ShouldNotBeNull().KeyFor(ViewerAction.Screenshot).ShouldBe("F8", "the table it was told");
    }

    /// <remarks>
    /// **A key's release and a mouse button's press and release tell the window too** (B821 review 2, Fable, Sonnet): a
    /// `+` alias whose `-` half binds runs on the release, and a mouse button reaches the console by its own route. Each
    /// half of `+sw` binds `F8`, so the press and the release each tell the window once.
    /// </remarks>
    [TestCase("F7", false)]
    [TestCase("MOUSE4", true)]
    public void KeyUp_AButtonWhoseReleaseBinds_TellsTheWindowTheBindings(string button, bool mouse)
    {
        string screenshot = KeyBindings.Commands[ViewerAction.Screenshot];
        using Rig rig = BuildWithAutoexec(
            $"unbindall\nalias +sw \"bind F8 {screenshot}\"\nalias -sw \"bind F8 none\"\nbind {button} +sw\n");
        int before = rig.Window.Told.Count(told => told == "ShowBindings");

        if (mouse)
        {
            rig.Session.PointerDown(button, drags: false, 0, 0);
            rig.Window.Told.Count(told => told == "ShowBindings").ShouldBe(before + 1, "the press");
            rig.Session.PointerUp(button);
        }
        else
        {
            rig.Session.KeyPressed(Key(button));
            rig.Window.Told.Count(told => told == "ShowBindings").ShouldBe(before + 1, "the press");
            rig.Session.KeyUp(button);
        }

        rig.Window.Told.Count(told => told == "ShowBindings").ShouldBe(before + 2, "the release");
    }

    /// <remarks>
    /// **An alias a key defines at run time reaches the bindings too** (B821): `F8` is bound to `shot`, which nothing defines
    /// until `F7` runs `alias shot` with the screenshot command. The projection expands aliases, so it changes with no `bind` at all. The
    /// control: before `F7`, `F8` reaches nothing.
    /// </remarks>
    [Test]
    public void Bindings_AfterAKeyDefinesAnAliasAtRunTime_NameTheKeyThatReachesIt()
    {
        string screenshot = KeyBindings.Commands[ViewerAction.Screenshot];
        using Rig rig = BuildWithAutoexec($"unbindall\nbind F8 shot\nalias define \"alias shot {screenshot}\"\nbind F7 define\n");
        rig.Session.Bindings.KeyFor(ViewerAction.Screenshot).ShouldNotBe("F8", "the control: shot is not defined yet");

        rig.Session.KeyPressed(Key("F7")).ShouldBeTrue();
        rig.Session.KeyUp("F7");

        rig.Session.Bindings.KeyFor(ViewerAction.Screenshot).ShouldBe("F8");
    }

    /// <remarks>
    /// **The launch line runs in its own order** (B811 review 1, Fable): with no cheats in the configs,
    /// `+mat_wireframe 1 +sv_cheats 1` refuses the wireframe before the line admits cheats; a reversed replay would draw it.
    /// </remarks>
    [Test]
    public void OpenDevice_ALaunchMatWireframeBeforeItsSvCheatsOne_DrawsSolid()
    {
        using Rig rig = BuildWithAutoexec("cl_showfps 0\n", "+mat_wireframe", "1", "+sv_cheats", "1");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.WithDevice();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// **The last set on the line wins, as `stuffcmds` running the whole line gives** (B811 review 2, Sonnet): an autoexec's
    /// `sv_cheats 1`, then `+mat_fullbright 1 +sv_cheats 1 +mat_fullbright 0` ends at 0. Before, the line's admitted 0 was
    /// stored when it was read and the deferred 1 replayed over it. The control: the same line ending in 1 ends at 1.
    /// </remarks>
    [Test]
    public void Build_ALaunchCheatSetTwiceAroundItsSvCheats_EndsAtTheLastValue()
    {
        using (Rig control = BuildWithAutoexec("sv_cheats 1\n", "+mat_fullbright", "0", "+sv_cheats", "1", "+mat_fullbright", "1"))
        {
            control.Settings.Current.ConVarText("mat_fullbright").ShouldBe("1", "the control: the last value is 1");
        }

        using Rig rig = BuildWithAutoexec("sv_cheats 1\n", "+mat_fullbright", "1", "+sv_cheats", "1", "+mat_fullbright", "0");

        rig.Settings.Current.ConVarText("mat_fullbright").ShouldBe("0");
    }

    /// <remarks>
    /// **The launch line runs before the window is told of any set** (B811 review 2, Fable and Sonnet): the session is built
    /// before the real window's menu and viewport exist, so a switch applied then crashed it. The switches reach the window
    /// from the settings when the device opens. The control: the same set after the device opens is told.
    /// </remarks>
    [Test]
    public void Build_ALaunchCheatAdmittedByAnAutoexec_TellsTheWindowNothingUntilTheDeviceOpens()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\n", "+mat_wireframe", "1");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Window.Told.ShouldNotContain(said => said.StartsWith("ShowWireframe", StringComparison.Ordinal));

        rig.WithDevice();

        rig.Window.Told.ShouldContain("ShowWireframe True", "the control: the device's hand-over tells it");
    }

    /// <remarks>
    /// **`sv_cheats 0` later on the line puts the cheat back** (B811): an autoexec's `sv_cheats 1`, then the line's
    /// `+mat_wireframe 1 +sv_cheats 0`, ends with wireframe off, as `sv_cheats 0` reverts every cheat ConVar.
    /// </remarks>
    [Test]
    public void OpenDevice_ALaunchSvCheatsZeroAfterItsMatWireframe_DrawsSolid()
    {
        using Rig rig = BuildWithAutoexec("sv_cheats 1\n", "+mat_wireframe", "1", "+sv_cheats", "0");
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.WithDevice();

        rig.Device.Wireframe.ShouldBe(0);
    }

    /// <remarks>
    /// **`mat_wireframe` is read as `WireFrameMode()` reads it, its integer** (`view.h:68`; B788 review 6, Fable): 2 and
    /// `incrementvar`'s `1.000000` draw wireframe, `0.5` does not. The device takes the integer (B803): 3 stays 3.
    /// </remarks>
    [TestCase("2", 2)]
    [TestCase("3", 3)]
    [TestCase("1.000000", 1)]
    [TestCase("0.5", 0)]
    public void OpenDevice_WithAMatWireframeValue_DrawsWireframeByItsInteger(string value, int wireframe)
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }.Set("mat_wireframe", value));
        rig.Window.WireframeTicked = rig.Session.SetWireframe;

        rig.Session.OpenDevice((_, _) => rig.Device, NoAttach).ShouldBeTrue();

        rig.Device.Wireframe.ShouldBe(wireframe);
    }

    /// <remarks>
    /// **A device opened again with the menu already ticked draws wireframe too** (B788 review 3, Sonnet): the real menu
    /// reports on `CheckedChanged`, so a second tick of an item already ticked reaches nothing, and the new device must be
    /// told by the session itself.
    /// </remarks>
    [Test]
    public void OpenDevice_AgainWithTheWireframeMenuAlreadyTicked_TellsTheNewDevice()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }.Set("mat_wireframe", "1"));
        rig.Window.WireframeTicked = rig.Session.SetWireframe;
        rig.Session.OpenDevice((_, _) => rig.Device, NoAttach).ShouldBeTrue();
        FakeRenderDevice second = new();

        rig.Session.OpenDevice((_, _) => second, NoAttach).ShouldBeTrue();

        second.Wireframe.ShouldBe(1);
    }

    /// <summary>An attach that hands nothing over, for the tests about the opening itself.</summary>
    private static void NoAttach(IRenderDevice device, Action specularOff, Action<int> setFullbright)
    {
        // Nothing to hand over: these tests are about the opening, and a device's settings are the next test's.
    }

    [Test]
    public void ViewportResized_ToARealSize_ResizesTheDeviceAndAnEmptyOneDoesNot()
    {
        using Rig rig = Build().WithDevice();

        rig.Window.Viewport = (640, 480);
        rig.Session.ViewportResized();
        rig.Window.Viewport = (0, 480);
        rig.Session.ViewportResized();
        rig.Window.Viewport = (640, 0);
        rig.Session.ViewportResized();

        rig.Device.Sizes.ShouldBe([(640, 480)]);
        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeTrue("a new size is a new projection");
    }

    /// <summary>`CEngineVGui::Simulate` (engine.dll `0x180227700`) never sizes the HUD by a minimized window; ours keeps its last size (B999).</summary>
    [Test]
    public void Viewport_OfAMinimizedWindow_IsTheLastSizeItHad()
    {
        using Rig rig = Build().WithDevice();

        rig.Window.Viewport = (640, 480);
        rig.Session.Viewport.ShouldBe((640, 480));

        rig.Window.Viewport = (0, 0);
        rig.Session.Viewport.ShouldBe((640, 480));

        rig.Window.Viewport = (800, 600);
        rig.Session.Viewport.ShouldBe((800, 600));

        rig.Window.Viewport = (900, 0);
        rig.Session.Viewport.ShouldBe((800, 600));
        rig.Window.Viewport = (0, 900);
        rig.Session.Viewport.ShouldBe((800, 600));
    }

    [Test]
    public void Viewport_OfAWindowThatStartedMinimized_IsVguisBaseSize()
    {
        using Rig rig = Build();

        rig.Window.Viewport = (0, 0);

        rig.Session.Viewport.ShouldBe((640, 480));

        (int Width, int Height)? made = null;
        rig.Session.OpenDevice(
            (width, height) =>
            {
                made = (width, height);
                return rig.Device;
            },
            NoAttach).ShouldBeTrue();

        made.ShouldBe((640, 480), "a device refused at 0x0 is never asked for again");
    }

    /// <summary>A view a few pixels high scales an item panel's height to zero, as a minimized one does (B999).</summary>
    [Test]
    public void ViewportResized_ToAFewPixels_DrawsAndLaysOutAtTheLeastSize()
    {
        using Rig rig = Build().WithDevice();

        rig.Window.Viewport = (500, 3);
        rig.Session.ViewportResized();

        rig.Device.Sizes.ShouldBe([(500, 240)]);
        rig.Session.Viewport.ShouldBe((500, 240));

        rig.Window.Viewport = (5, 400);
        rig.Session.ViewportResized();
        rig.Session.Viewport.ShouldBe((320, 400));
        rig.Device.Sizes.ShouldBe([(500, 240), (320, 400)]);
    }

    // ---- keys and the pointer ----

    [Test]
    public void KeyPressed_WhileATextBoxHasTheKeyboard_IsLeftToTheTextBox()
    {
        using Rig rig = Build();
        string reset = rig.Session.Bindings.KeyFor(ViewerAction.ResetSpeed).ShouldNotBeNull();

        rig.Session.KeyPressed(Key(reset, focus: FocusedWidget.Text)).ShouldBeFalse();

        rig.Transport.Speeds.ShouldBeEmpty();
    }

    [Test]
    public void KeyPressed_TheResetSpeedBinding_PutsTheTransportBackToRealTime()
    {
        using Rig rig = Build();
        string reset = rig.Session.Bindings.KeyFor(ViewerAction.ResetSpeed).ShouldNotBeNull();

        rig.Session.KeyPressed(Key(reset)).ShouldBeTrue();

        // ONCE (B547, B825): the key goes to the console, whose one-shot `OnConsoleAction` performs and the key is taken.
        rig.Transport.Speeds.ShouldBe([1d]);
    }

    /// <remarks>
    /// **A bare key on a menu one-shot performs it, once** (B825): WinForms registers no shortcut for `p`, so the menu item
    /// never fired, and the console raised the one-shot for nobody. TF2 runs every bound key through the console; here the
    /// session asks the window to perform the item's action, and the console takes the key, so a registered menu shortcut
    /// on the same key does not fire it a second time. The control: before the press, nothing was performed.
    /// </remarks>
    [TestCase("opendemo", ViewerAction.OpenDemo)]
    [TestCase("togglefullscreen", ViewerAction.FullScreen)]
    [TestCase("cl_showfps", ViewerAction.FrameRate)]
    [TestCase("mat_surfacecolours", ViewerAction.SurfaceColours)]
    public void KeyPressed_ABareKeyOnAMenuOneShot_PerformsItsMenuActionOnce(string command, ViewerAction action)
    {
        using Rig rig = BuildWithAutoexec($"unbindall\nbind p {command}\n");
        string performed = $"PerformMenuAction {action}";
        rig.Window.Told.ShouldNotContain(performed, "the control: nothing performed before the press");

        rig.Session.KeyPressed(Key("p")).ShouldBeTrue("the console takes the key");

        rig.Window.Told.Count(told => told == performed).ShouldBe(1);
    }

    /// <remarks>
    /// **A `+` bind that also resets the camera still gets its release** (B825 review 1, Sonnet): `resetcamera` releases
    /// every held key, and it now runs inside the console's `KeyDown`, so the key it was pressed by was forgotten and its
    /// up never reached the console. Source sends a `+` bind's whole command with the `-` on release, so `-sw` must run.
    /// The control: the press ran `+sw`.
    /// </remarks>
    [Test]
    public void KeyUp_APlusBindThatResetsTheCamera_RunsItsMinusHalf()
    {
        using Rig rig = BuildWithAutoexec(
            "unbindall\nalias +sw \"fps_max 10\"\nalias -sw \"fps_max 20\"\nbind r \"+sw; resetcamera\"\n");

        rig.Session.KeyPressed(Key("r"));
        rig.Settings.Current.FrameRateLimit.ShouldBe(10, "the control: the press ran +sw");

        rig.Session.KeyUp("r");

        rig.Settings.Current.FrameRateLimit.ShouldBe(20);
    }

    /// <remarks>
    /// **The play/pause key pauses** (B825): `demo_togglepause` on `o` reached the console and nothing performed it, since no
    /// menu item carries play/pause. The control: playing before the press.
    /// </remarks>
    [Test]
    public void KeyPressed_ThePlayPauseBinding_PausesPlayback()
    {
        using Rig rig = Build();
        rig.Transport.Playing = true;
        string playPause = rig.Session.Bindings.KeyFor(ViewerAction.PlayPause).ShouldNotBeNull();

        rig.Session.KeyPressed(Key(playPause)).ShouldBeTrue();

        rig.Transport.Playing.ShouldBeFalse();
    }

    /// <remarks>
    /// **A chord bound to play/pause pauses** (B825 review 1, Gemini): a CTRL chord never reaches the console, and no menu
    /// item carries play/pause, so `KeyPressed`'s chord checks are its only route. The control: playing before.
    /// </remarks>
    [Test]
    public void KeyPressed_AChordBoundToPlayPause_PausesPlayback()
    {
        using Rig rig = Build();
        rig.Session.Bindings.Bind(ViewerAction.PlayPause, "CTRL+o");
        rig.Transport.Playing = true;

        rig.Session.KeyPressed(Key("o", binding => binding == "CTRL+o", controlOrAlt: true)).ShouldBeTrue();

        rig.Transport.Playing.ShouldBeFalse();
    }

    /// <remarks>
    /// **A held play/pause chord toggles once** (B825 review 3, Fable): a chord never enters the bound-key set the repeat
    /// guard reads, and a toggle is not idempotent as the resets are, so each repeat paused and played. The view is set
    /// playing again before the repeat, so a toggling repeat would pause it. The control: the press paused.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldPlayPauseChordRepeating_TogglesOnce()
    {
        using Rig rig = Build();
        rig.Session.Bindings.Bind(ViewerAction.PlayPause, "CTRL+o");
        rig.Transport.Playing = true;

        rig.Session.KeyPressed(Key("o", binding => binding == "CTRL+o", controlOrAlt: true));
        rig.Transport.Playing.ShouldBeFalse("the control: the press paused");

        rig.Transport.Playing = true;
        rig.Session.KeyPressed(Key("o", binding => binding == "CTRL+o", controlOrAlt: true, repeat: true))
            .ShouldBeTrue("the repeat is taken, so the toolkit does not read it as a mnemonic (review 4, Fable)");

        rig.Transport.Playing.ShouldBeTrue("a repeat does not toggle");
    }

    /// <remarks>
    /// **A held menu chord fires once** (B827): a chord the session does not perform itself is left to the menu
    /// shortcut, which WinForms runs on every key down, auto-repeats included, so holding `CTRL+w` flickered wireframe.
    /// Source binds the press (`Key_Event` runs a bind on the down transition), and no menu shortcut is an action that
    /// repeats while held, so a bound chord's repeat is taken and runs nothing. The press is still the menu's; a chord
    /// bound to nothing is still the toolkit's on repeat.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldMenuChordRepeating_IsTakenSoItFiresOnce()
    {
        using Rig rig = Build();
        static bool Wireframe(string? binding) => binding == "CTRL+w";

        rig.Session.KeyPressed(Key("w", Wireframe, controlOrAlt: true)).ShouldBeFalse("the press is the menu shortcut's");
        rig.Session.KeyPressed(Key("w", Wireframe, controlOrAlt: true, repeat: true)).ShouldBeTrue("its repeat is taken");
        rig.Session.KeyPressed(Key("q", static _ => false, controlOrAlt: true, repeat: true))
            .ShouldBeFalse("the control: a chord bound to nothing is left to the toolkit");
    }

    /// <remarks>
    /// **A held bare menu key fires once too** (B827 review 1, Fable, Sonnet): a bare key bound to a menu action whose press did
    /// not go through the console (here, a repeat with no press before it) is matched the same way, so a held F11 does
    /// not toggle full screen at the repeat rate.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldBareMenuKeyRepeating_IsTaken()
    {
        using Rig rig = Build();

        rig.Session.KeyPressed(Key("F11", static binding => binding == "F11", repeat: true)).ShouldBeTrue();
    }

    /// <remarks>
    /// **A held screenshot chord writes one file** (B825 review 4, Fable): a matched chord's repeat is taken and runs
    /// nothing, so a held chord is one press, as Source binds it. The control: the press wrote one.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldScreenshotChordRepeating_CapturesOnce()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = Path.Combine(_folder, "shots") }).WithDevice();
        rig.Session.Bindings.Bind(ViewerAction.Screenshot, "CTRL+k");

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true)).ShouldBeTrue();
        rig.Device.Captured.Count.ShouldBe(1, "the control: the press wrote one");

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true, repeat: true)).ShouldBeTrue();

        rig.Device.Captured.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **Escape bound to play/pause still leaves full screen** (B825 review 4, Sonnet): Escape never reaches the console,
    /// so the play/pause chord check was its one route to the toggle, ahead of the full-screen exit. The control: full
    /// screen and playing before the press.
    /// </remarks>
    [Test]
    public void KeyPressed_EscapeBoundToPlayPauseInFullScreen_LeavesFullScreenAndKeepsPlaying()
    {
        using Rig rig = Build();
        rig.Session.Bindings.Bind(ViewerAction.PlayPause, "ESCAPE");
        rig.Window.IsFullScreen = true;
        rig.Transport.Playing = true;

        rig.Session.KeyPressed(Key("ESCAPE", binding => binding == "ESCAPE", escape: true)).ShouldBeTrue();

        rig.Window.IsFullScreen.ShouldBeFalse();
        rig.Transport.Playing.ShouldBeTrue();
    }

    /// <remarks>
    /// **Every chord check takes its repeat and runs nothing** (B825 review 5, Sonnet, Fable): a repeat the toolkit saw
    /// again would be a menu mnemonic or shortcut. Every case asserts the repeat is taken. The camera calls always answer
    /// true, so the return cannot tell a guarded repeat from one that cycled again; the log can, since each camera call
    /// writes a line. Reset speed, screenshot and play/pause log nothing, so their run-nothing half is held by their own
    /// tests (`…ResetSpeedChordRepeating_ResetsOnce`, `…ScreenshotChordRepeating_CapturesOnce`,
    /// `…PlayPauseChordRepeating_TogglesOnce`). The control: an unbound chord's repeat is left.
    /// </remarks>
    [TestCase(ViewerAction.SwitchCameraMode)]
    [TestCase(ViewerAction.FirstPersonView)]
    [TestCase(ViewerAction.ThirdPersonView)]
    [TestCase(ViewerAction.FreeView)]
    [TestCase(ViewerAction.ResetSpeed)]
    [TestCase(ViewerAction.ResetCamera)]
    [TestCase(ViewerAction.Screenshot)]
    [TestCase(ViewerAction.PlayPause)]
    public void KeyPressed_AHeldChordRepeating_IsTaken(ViewerAction action)
    {
        // The test's own folder, so the screenshot case writes nothing into the user's captures (review 6, Fable).
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = Path.Combine(_folder, "shots") });
        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true, repeat: true))
            .ShouldBeFalse("the control: an unbound chord's repeat is left");
        rig.Session.Bindings.Bind(action, "CTRL+k");

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true));
        int logged = rig.Log.Lines.Count;

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true, repeat: true)).ShouldBeTrue();

        rig.Log.Lines.Skip(logged).Where(static line => !line.StartsWith("[render] key ", StringComparison.Ordinal))
            .ShouldBeEmpty("a repeat runs nothing; every key logs its own arrival");
    }

    /// <remarks>
    /// **A held reset-speed chord resets once** (B825 review 5, Fable): the bare-key test's repeat is taken by the bound-key
    /// guard ahead of the chord checks, so only a chord reaches this one. The control: the press reset.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldResetSpeedChordRepeating_ResetsOnce()
    {
        using Rig rig = Build();
        rig.Session.Bindings.Bind(ViewerAction.ResetSpeed, "CTRL+k");

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true));
        rig.Transport.Speeds.ShouldBe([1d], "the control: the press reset");

        rig.Session.KeyPressed(Key("k", binding => binding == "CTRL+k", controlOrAlt: true, repeat: true));

        rig.Transport.Speeds.ShouldBe([1d]);
    }

    /// <remarks>
    /// **Escape bound to any chord action still leaves full screen** (B825 review 5, Sonnet, Fable): every chord check
    /// takes its key whatever it does, so without the guard each stranded the user. The control: full screen before the
    /// press.
    /// </remarks>
    [TestCase(ViewerAction.SwitchCameraMode)]
    [TestCase(ViewerAction.FirstPersonView)]
    [TestCase(ViewerAction.ThirdPersonView)]
    [TestCase(ViewerAction.FreeView)]
    [TestCase(ViewerAction.ResetSpeed)]
    [TestCase(ViewerAction.ResetCamera)]
    [TestCase(ViewerAction.Screenshot)]
    [TestCase(ViewerAction.PlayPause)]
    public void KeyPressed_EscapeBoundToAnActionInFullScreen_LeavesFullScreen(ViewerAction action)
    {
        // The test's own folder, so a screenshot case reached under sabotage or mutation writes nothing into the user's
        // captures (review 6, Fable).
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = Path.Combine(_folder, "shots") });
        rig.Session.Bindings.Bind(action, "ESCAPE");
        rig.Session.Bindings.KeyFor(action).ShouldBe("ESCAPE", "the control: the bind took (review 7, Fable)");
        rig.Window.IsFullScreen = true;

        rig.Session.KeyPressed(Key("ESCAPE", binding => binding == "ESCAPE", escape: true)).ShouldBeTrue();

        rig.Window.IsFullScreen.ShouldBeFalse();
    }

    /// <remarks>
    /// **A held one-shot key does not re-fire on auto-repeat** (B825 review 1, Gemini, Fable): the console took the press,
    /// and Source binds the press, not its repeats. Reset speed, since every call is recorded. The control: the press
    /// itself reset once.
    /// </remarks>
    [Test]
    public void KeyPressed_AHeldResetSpeedKeyRepeating_ResetsOnce()
    {
        using Rig rig = Build();
        string reset = rig.Session.Bindings.KeyFor(ViewerAction.ResetSpeed).ShouldNotBeNull();

        rig.Session.KeyPressed(Key(reset));
        rig.Transport.Speeds.ShouldBe([1d], "the control: the press reset");

        rig.Session.KeyPressed(Key(reset, repeat: true)).ShouldBeTrue();
        rig.Session.KeyPressed(Key(reset, repeat: true));

        rig.Transport.Speeds.ShouldBe([1d], "a repeat does not reset again");
    }

    /// <remarks>
    /// **An alias reaches a session one-shot** (B825): the reset was matched by key in `KeyPressed`, so `alias go resetspeed`
    /// on `p` raised it through the console for nobody. The control: no speed set before the press.
    /// </remarks>
    [Test]
    public void KeyPressed_AnAliasNamingResetSpeed_ResetsTheSpeedOnce()
    {
        using Rig rig = BuildWithAutoexec("unbindall\nalias go resetspeed\nbind p go\n");
        rig.Transport.Speeds.ShouldBeEmpty("the control");

        rig.Session.KeyPressed(Key("p")).ShouldBeTrue();

        rig.Transport.Speeds.ShouldBe([1d]);
    }

    [Test]
    public void KeyPressed_TheScreenshotBinding_CapturesAStampedFileInTheScreenshotFolder()
    {
        string shots = Path.Combine(_folder, "shots");
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = shots }).WithDevice();
        string screenshot = rig.Session.Bindings.KeyFor(ViewerAction.Screenshot).ShouldNotBeNull();

        rig.Session.KeyPressed(Key(screenshot)).ShouldBeTrue();

        string written = rig.Device.Captured.ShouldHaveSingleItem();
        Path.GetDirectoryName(written).ShouldBe(shots);
        Path.GetFileName(written).ShouldStartWith("shot-");
        Path.GetExtension(written).ShouldBe(".png");
        rig.Session.CaptureFolder.ShouldBe(shots);
    }

    [Test]
    public void KeyPressed_AKeyNothingIsBoundTo_IsNotTaken()
    {
        using Rig rig = Build().WithDevice();

        rig.Session.KeyPressed(Key("F24", static _ => false)).ShouldBeFalse();

        rig.Device.Captured.ShouldBeEmpty();
        rig.Transport.Speeds.ShouldBeEmpty();
    }

    [Test]
    public void KeyPressed_AKeyboardKeyBoundToToggle_RunsItAndTakesTheKey()
    {
        // B547: a keyboard key reached the console only in the free camera, and only for flight; a mouse button
        // always did. The engine's `Key_Event` gives every key to its binding.
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue("a key whose bind ran is the bind's");
        rig.Session.KeyUp("F7").ShouldBeTrue("the bind took the press, so the release is the bind's too");
        rig.Settings.Current.ShowPosition.ShouldBe(1);
        rig.Log.Count("cl_showpos 1 (set at run time)").ShouldBe(1);

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        rig.Settings.Current.ShowPosition.ShouldBe(0);
    }

    [Test]
    public void KeyPressed_AnAutoRepeat_RunsNothingButIsStillTaken()
    {
        // The engine binds a key's press, not Windows' repeat; a held toggle key would otherwise flicker. The repeat is
        // still the bind's, so a viewer shortcut on the same key cannot fire on it either.
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();
        // ONE repeat: an even number of extra toggles would land back on 1 and hide a repeat that ran.
        rig.Session.KeyPressed(Key("F7", static _ => false, repeat: true)).ShouldBeTrue();

        rig.Settings.Current.ShowPosition.ShouldBe(1);
    }

    [Test]
    public void KeyPressed_WithControlHeld_IsNotTheBareKeysBind()
    {
        // Source's `bind` has no modifier syntax, so CTRL+F7 is not F7: the viewer's own CTRL chords live there.
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("F7", static _ => false, controlOrAlt: true)).ShouldBeFalse();

        rig.Settings.Current.ShowPosition.ShouldBe(0);
    }

    [Test]
    public void KeyPressed_AViewerDefaultKeyReboundByTheConfig_RunsTheConfigsBindInstead()
    {
        // D101: the user's config wins a collision. HOME is the viewer's reset-speed default.
        using Rig rig = BuildWithAutoexec("bind \"HOME\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("HOME")).ShouldBeTrue();

        rig.Settings.Current.ShowPosition.ShouldBe(1);
        rig.Transport.Speeds.ShouldBeEmpty();
    }

    [Test]
    public void KeyUp_AKeyAFocusedControlKept_RunsNoReleaseHalf()
    {
        // The engine releases only what it pressed (its keys keep their own down state): typing `x` in the search box
        // must not run `-x`.
        using Rig rig = BuildWithAutoexec("alias +x \"\"\nalias -x \"cl_showpos 1\"\nbind \"x\" \"+x\"\n");

        rig.Session.KeyPressed(Key("x", focus: FocusedWidget.Text)).ShouldBeFalse();
        rig.Session.KeyUp("x").ShouldBeFalse();

        rig.Settings.Current.ShowPosition.ShouldBe(0);
    }

    [Test]
    public void KeyUp_AKeyTheConsolePressed_RunsItsReleaseHalf()
    {
        // The control on the test above: the same bind, pressed with nothing focused.
        using Rig rig = BuildWithAutoexec("alias +x \"\"\nalias -x \"cl_showpos 1\"\nbind \"x\" \"+x\"\n");

        rig.Session.KeyPressed(Key("x")).ShouldBeTrue();
        rig.Session.KeyUp("x").ShouldBeTrue();

        rig.Settings.Current.ShowPosition.ShouldBe(1);
    }

    [Test]
    public void KeyPressed_EscapeBoundByTheConfigInFullScreen_StillLeavesAndRunsNoBind()
    {
        // Escape is the game UI's, ahead of the bindings, and here it is the way out of full screen.
        using Rig rig = BuildWithAutoexec("bind \"ESCAPE\" \"toggle cl_showpos\"\n");
        rig.Window.IsFullScreen = true;

        rig.Session.KeyPressed(Key("ESCAPE", static _ => false, escape: true)).ShouldBeTrue();

        rig.Window.Told.ShouldContain("LeaveFullScreen");
        rig.Settings.Current.ShowPosition.ShouldBe(0);
    }

    [Test]
    public void KeyPressed_ARepeatOfABoundKeyWithControlTapped_IsStillTheBinds()
    {
        // Hold F7, tap CTRL: the repeats arrive as CTRL+F7, and must not become the viewer's CTRL chord.
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("F7", static _ => false)).ShouldBeTrue();

        bool shortcutAsked = false;

        rig.Session.KeyPressed(Key("F7", _ => shortcutAsked = true, controlOrAlt: true, repeat: true)).ShouldBeTrue();

        shortcutAsked.ShouldBeFalse("no viewer shortcut may even be considered for the bind's repeat");
    }

    [Test]
    public void KeyPressed_ALoneAltBoundByTheConfig_IsTakenAndItsReleaseIsTheBindsToo()
    {
        // Its release is what the toolkit turns into menu mode (B542); the window consumes it when this says so.
        using Rig rig = BuildWithAutoexec("bind \"ALT\" \"toggle cl_showpos\"\n");

        rig.Session.KeyPressed(Key("ALT", static _ => false, controlOrAlt: true)).ShouldBeTrue();
        rig.Session.KeyUp("ALT").ShouldBeTrue();

        rig.Settings.Current.ShowPosition.ShouldBe(1);
    }

    [Test]
    public void KeyPressed_EscapeInFullScreen_LeavesItAndSaysTheKeyArrived()
    {
        using Rig rig = Build();
        rig.Window.IsFullScreen = true;

        rig.Session.KeyPressed(Key("ESCAPE", static _ => false, escape: true)).ShouldBeTrue();

        rig.Window.Told.ShouldContain("LeaveFullScreen");
        rig.Log.Count("[render] ESCAPE reached the form; full screen is True").ShouldBe(1);
    }

    [Test]
    public void KeyPressed_EscapeWhileWindowed_IsNotTakenButIsStillLogged()
    {
        using Rig rig = Build();

        rig.Session.KeyPressed(Key("ESCAPE", static _ => false, escape: true)).ShouldBeFalse();

        rig.Window.Told.ShouldNotContain("LeaveFullScreen");
        rig.Log.Count("[render] ESCAPE reached the form; full screen is False").ShouldBe(1);
    }

    [Test]
    public void PointerMoved_WithNoMapDrawn_TurnsNothingWhetherOrNotAButtonIsDown()
    {
        // The camera refuses a drag until a map with an outline is drawn, and the synthetic map has none: so this holds
        // the refusal, and that a refused drag leaves the world as projected. The turn itself is `CameraPresenter.Drag`'s,
        // tested there; the distance handed to it needs a drawn map and is not reached by a unit test.
        using Rig rig = Build();
        rig.Session.Presenter.WorldProjected();
        (float Pitch, float Yaw) before = rig.Session.Presenter.Camera.Free.Angles;

        rig.Session.PointerMoved(50, 60);
        rig.Session.PointerDown("MOUSE1", drags: true, 10, 10);
        rig.Session.PointerMoved(30, 10);
        rig.Session.PointerUp("MOUSE1");

        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeFalse();
        rig.Session.Presenter.Camera.Free.Angles.ShouldBe(before);
    }

    [Test]
    public void PointerDown_ANonDragButton_StartsNoDrag()
    {
        using Rig rig = Build();
        rig.Session.Presenter.WorldProjected();

        rig.Session.PointerDown("MOUSE2", drags: false, 10, 10);
        rig.Session.PointerMoved(200, 10);

        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeFalse();
    }

    // ---- the idle loop ----

    [Test]
    public void Idle_WithNoFrameLimit_DrawsUntilAMessageWaitsAndSleepsForNothing()
    {
        using Rig rig = Build();
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Looks.ShouldBe(3, "one look after each frame, and the third finds the mouse move");
        host.Sleeps.ShouldBeEmpty();
        host.Waits.ShouldBeEmpty("nothing ended a burst before this one");
    }

    /// <remarks>Inside a file dialog's own loop, which waits on more than the messages this one looks for (B1020). The test above is the control.</remarks>
    [Test]
    public void Idle_ForOneFrame_GivesTheThreadBackWithNoMessageWaiting()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, NoFocusSleep = 50 });
        rig.Window.IsActiveApp = false;
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host, oneFrame: true);

        host.Looks.ShouldBe(1);
        host.Sleeps.ShouldBeEmpty("nor does a window without the focus sleep in a loop that is not its own");
    }

    [Test]
    public void Idle_WithoutFocusAndANoFocusSleepSet_SleepsThatLongBeforeEachFrame()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, NoFocusSleep = 50 });
        rig.Window.IsActiveApp = false;
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBe([50, 50]);
    }

    /// <remarks>
    /// **A measurement is never clamped by the focus sleep, from wherever the value came** — the saved settings (50 here) or a
    /// `.cfg` executed after launch (the `SetConVar` below, the console's route). Held where the sleep is READ, so nothing set
    /// later can put it back; said once, not once a frame. The control is the test above: the same settings, no `--measure`, sleep.
    /// </remarks>
    [Test]
    public void Idle_WhileMeasuringWithANoFocusSleepSet_NeverSleepsAndSaysSoOnce()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, NoFocusSleep = 50 }, 0.5, "--measure", "5");
        rig.Window.IsActiveApp = false;
        rig.Settings.SetConVar(ViewerSettings.NoFocusSleepCommand, "50");
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBeEmpty();
        rig.Log.Count("engine_no_focus_sleep 50 ignored while measuring").ShouldBe(1);
    }

    [Test]
    public void SetPhong_FromTheMenu_IsWhatTheMenuReadsBack()
    {
        // The menu re-reads its checks on opening (D215); a Phong the menu set must be what it reads, or opening
        // View would put the check back.
        using Rig rig = Build(new ViewerSettings { Phong = true });

        rig.Session.SetPhong(false);

        rig.Session.Menu.Phong.ShouldBeFalse();
    }

    [Test]
    public void Idle_WhileTheApplicationIsActive_DoesNotSleep()
    {
        // CEngine::Frame (engine.dll FUN_18020cbd0) sleeps on `!IsActiveApp()` alone: one of our own dialogs holding
        // the keyboard is still the active application, so the window's focus is not consulted at all.
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, NoFocusSleep = 50 });
        rig.Window.IsActiveApp = true;
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBeEmpty();
    }

    [Test]
    public void Idle_BeforeTheNextFrameIsDue_WaitsRatherThanDraws()
    {
        // A clock stuck at one millisecond: the first frame is always allowed, and at 10 fps the second is 99 ms away,
        // far enough to sleep rather than spin.
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 10 }, frameSeconds: 0.001);
        FakeIdleHost host = new();
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(null);
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBe([1, 1], "the first pass draws; the two after it wait a millisecond each");
    }

    [Test]
    public void Idle_AfterACallEndedTheLastBurst_WaitsForTrafficAndYieldsWhenItComes()
    {
        using Rig rig = Build();
        FakeIdleHost host = new();
        host.Queue.Enqueue(0x0400);
        rig.Session.Idle(host);
        int looksAfterFirst = host.Looks;
        host.Waits.ShouldBeEmpty("the first burst follows nothing, so it waits for nothing");
        host.Arrives = true;

        rig.Session.Idle(host);

        host.Waits.ShouldBe([FramePacer.TrafficWaitSeconds]);
        (host.Looks - looksAfterFirst).ShouldBe(1, "it looks once to learn what arrived, and draws nothing");
    }

    /// <remarks>
    /// **With a UI Automation client attached, a paint waits, the frame's own included** (finding 88): the rule before
    /// finding 88, restored after narrowing it timed a CI UI test out.
    /// </remarks>
    [Test]
    public void Idle_AfterAPaintWithAnAutomationClient_WaitsForTraffic()
    {
        using Rig rig = Build();
        FakeIdleHost host = new() { AutomationListening = true };
        host.Queue.Enqueue(0x000F);
        rig.Session.Idle(host);
        host.Arrives = true;

        rig.Session.Idle(host);

        host.Waits.ShouldBe([FramePacer.TrafficWaitSeconds]);
    }

    /// <remarks>
    /// **With no UI Automation client, nothing waits** (finding 88): the transport bar repaints after every frame, and
    /// waiting a millisecond after each was 1.0-1.5 ms of every frame for a caller that does not exist.
    /// </remarks>
    [Test]
    public void Idle_WithNoAutomationClient_NeverWaitsForTraffic()
    {
        using Rig rig = Build();
        FakeIdleHost host = new() { AutomationListening = false };
        host.Queue.Enqueue(0x0400);
        host.Queue.Enqueue(0x000F);
        rig.Session.Idle(host);
        host.Arrives = true;

        rig.Session.Idle(host);
        rig.Session.Idle(host);

        host.Waits.ShouldBeEmpty("a call or a paint is only followed by traffic when a client is attached");
    }

    [Test]
    public void Idle_AfterAKeyEndedTheLastBurst_DoesNotWaitForTraffic()
    {
        using Rig rig = Build();
        FakeIdleHost host = new();
        host.Queue.Enqueue(0x0100);
        rig.Session.Idle(host);
        host.Arrives = true;

        rig.Session.Idle(host);

        host.Waits.ShouldBeEmpty("input is answered with a frame, not a wait");
    }

    // ---- startup ----

    /// <remarks>
    /// **An autoexec's `tf_spectate_pyrovision` is in the watcher's store** (B873 review 5, item 6; D69): it was undeclared
    /// and a config's set was refused. Since review 6 nothing decodes it — the view reads it each frame (item 3) — so the
    /// store is what is asked. The control: an autoexec that sets something else, and the store holds the default.
    /// </remarks>
    /// <param name="autoexec">The autoexec's text.</param>
    /// <param name="expected">The value the store holds.</param>
    /// <returns>The test.</returns>
    [TestCase("tf_spectate_pyrovision 1", "1")]
    [TestCase("cl_drawhud 1", null)]
    public async Task WindowShown_AnAutoexecsSpectatePyrovision_ReachesTheWatchersStore(string autoexec, string? expected)
    {
        string demo = WriteDemo("autoexec-cvar", ticks: 2000);
        using Rig rig = BuildWithAutoexec(autoexec, demo);

        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        DemoLoadResult result = await rig.Session.Loading.ConfigureAwait(false);

        result.Loaded.ShouldBeTrue(result.Message);
        rig.Session.ClientConVar("tf_spectate_pyrovision").ShouldBe(expected);
    }

    [Test]
    public async Task WindowShown_WithOneDemoNamed_OpensItAndKeepsTheLoad()
    {
        string demo = WriteDemo("named", ticks: 2000);
        using Rig rig = Build(demo);

        rig.Session.Paths.ShouldBe([demo]);
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        DemoLoadResult result = await rig.Session.Loading.ConfigureAwait(false);

        result.Loaded.ShouldBeTrue(result.Message);
        rig.Session.Presenter.DemoPath.ShouldBe(demo);
        rig.Transport.DemoLength.ShouldBe(2000);
    }

    /// <remarks>
    /// **A one-shot on the launch line runs, as `stuffcmds` runs it** (B829; the owner's pick, "Run them like TF2"): held
    /// while the window is built, and performed once it is up. The control: nothing was performed before.
    /// </remarks>
    [Test]
    public void WindowShown_AOneShotOnTheLaunchLine_PerformsItOnce()
    {
        using Rig rig = Build("+togglefullscreen");
        const string Performed = "PerformMenuAction FullScreen";
        rig.Window.Told.ShouldNotContain(Performed, "the control: nothing performed while the window is built");

        rig.Session.WindowShown();

        rig.Window.Told.Count(told => told == Performed).ShouldBe(1);
    }

    /// <remarks>
    /// **A launch-line command after a `wait` runs at a later frame's `Cbuf_Execute`** (B832): `_Host_RunFrame` (`engine.dll`
    /// build 1007 FUN_1801a5eb0) runs one at the top of every frame, and the waited command is a tick later than the line,
    /// so it runs at the second frame. The control: nothing was performed when the window was shown, nor after one frame.
    /// </remarks>
    [Test]
    public void RenderFrame_AOneShotAfterAWaitOnTheLaunchLine_PerformsItAtTheSecondFrame()
    {
        using Rig rig = Build("+wait", "+togglefullscreen").WithDevice();
        const string Performed = "PerformMenuAction FullScreen";
        rig.Session.WindowShown();
        rig.Window.Told.ShouldNotContain(Performed, "the control: the wait put it off");

        rig.Session.RenderFrame();
        rig.Window.Told.ShouldNotContain(Performed, "the control: the first frame runs the line's own tick");

        rig.Session.RenderFrame();
        rig.Window.Told.Count(told => told == Performed).ShouldBe(1);
    }

    /// <remarks>
    /// **A tick a frame played before a run's set reads the value that set replaced** (B839): `_Host_RunFrame`
    /// (`engine.dll` build 1007 FUN_1801a5eb0) runs `Cbuf_Execute` before each host tick's client step, so the config's
    /// waited `hud_deathnotice_time 0`, run inside a frame, is not yet in force for that frame's earlier ticks, whose events
    /// read the default (unset). The frame that ran it is found by asking each played tick; the control is that one is
    /// found, and that the frame's last tick reads the ConVars as they are now.
    /// </remarks>
    [Test]
    public async Task RenderFrame_AWaitedSetInsideAFrame_IsNotHeardByItsEarlierTicks()
    {
        string demo = WriteDemo("tickconvars", ticks: 600);
        using Rig rig = BuildWithAutoexec("wait 3; hud_deathnotice_time 0\n", demo, "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        List<string?> earlier = [];
        int last = -1;

        for (int frame = 0; frame < 10 && earlier.Count == 0; frame++)
        {
            rig.Session.RenderFrame();

            for (int tick = 0; tick < 600; tick++)
            {
                if (rig.Session.ClientConVarsAt(tick) is { } read)
                {
                    earlier.Add(read("hud_deathnotice_time"));
                    last = tick;
                }
            }
        }

        earlier.ShouldNotBeEmpty("the control: a frame ran the set inside its ticks");
        earlier.ShouldAllBe(value => value == null);
        rig.Session.ClientConVarsAt(last + 1).ShouldBeNull("the ticks from the run on read the ConVars as they are now");

        rig.Session.RenderFrame();

        rig.Session.ClientConVarsAt(last).ShouldBeNull("the next frame's ticks all come after the run");
    }

    /// <remarks>**A pause is not a seek** (B966): the paused frame's HUD reads on from the played frame before it, and runs no pre-roll — but the one reverse play owes.</remarks>
    /// <param name="autoexec">The watcher's autoexec.</param>
    /// <param name="speed">The speed played at before the pause.</param>
    /// <param name="owed">The pre-rolls the paused frames run.</param>
    [TestCase("", 1f, 0)]
    [TestCase("", -1f, 1)]
    [TestCase("demo_reverse_hud_exact 1\n", -1f, 0)]
    public async Task RenderFrame_APauseAfterPlaying_RunsOnlyTheHudPreRollOwed(string autoexec, float speed, int owed)
    {
        using Rig rig = BuildWithAutoexec(autoexec).WithDevice();
        string scout = await WriteScoutDemo("pausehud-scout", 1000).ConfigureAwait(false);
        string demo = await WriteDemoBesideTheMap("pausehud", await File.ReadAllBytesAsync(scout).ConfigureAwait(false), 1000).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();

        for (int frame = 0; frame < 5; frame++)
        {
            Frame();
            rig.Session.Presenter.FinishSkip();
        }

        rig.Transport.Scrub(500);
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);
        rig.Transport.ChooseSpeed(speed);

        for (int frame = 0; frame < 5; frame++)
        {
            Frame();
        }

        int preRolls = rig.Session.Presenter.Effects.HudPreRolls;

        preRolls.ShouldBeGreaterThan(0, "the control: the session's overlays reach the HUD");
        rig.Transport.PressPlayPause(false);
        Frame();
        Frame();

        rig.Session.Presenter.Effects.HudPreRolls.ShouldBe(preRolls + owed);

        void Frame()
        {
            rig.Session.RenderFrame();
            rig.Transport.CurrentTick = rig.Transport.LastShownTick;
            _ = rig.Session.BuildOverlay();
        }
    }

    /// <summary>
    /// **The whole way, a demo and a setting in and the device's sky out** (B1066, D307): the map's own on the first frame, the server's
    /// `sv_skyname` once the demo is past it and the map's again after a seek back over it, the watcher's choice over both, and the server's when
    /// it is dropped. Each is read for the map's own lighting, where the HDR texture is a hundred shades up, and from the map's own files first:
    /// the HDR map packs another `sky_b`, forty shades up.
    /// </summary>
    [TestCase(false, new[] { 10, 20, 10, 30, 20 })]
    [TestCase(true, new[] { 110, 160, 110, 130, 160 })]
    public async Task RenderFrame_AServersSkyAndAWatchersChoice_ReachTheDevice(bool hdrAndPacked, int[] shades)
    {
        byte[] map = SkyFiles.Map("sky_a", hdrAndPacked, hdrAndPacked ? SkyFiles.Of("sky_b", 60) : null);
        using Rig rig = BuildWithAutoexec(string.Empty).WithDevice();
        SkyFiles.Write(_gameFolder!, SkyFiles.Of("sky_a", 10));
        SkyFiles.Write(_gameFolder!, SkyFiles.Of("sky_b", 20));
        SkyFiles.Write(_gameFolder!, SkyFiles.Of("sky_c", 30));
        byte[] recorded = Core.Tests.SyntheticPlayer.DemoOfOnePlayerWithMessagesAt(
            (1, []), (60, [new Core.Net.SetConVarMessage([new("sv_skyname", "sky_b")])]), (120, []));

        // With its `dem_synctick`, or every packet is the signon's and read at once, and a server that names this very map.
        List<DemoCommand> commands = Core.Tests.SyntheticDemo.Synced(recorded);
        commands[commands.FindIndex(static command => command.Type == DemoCommandType.Packet)] = Core.Tests.SyntheticDemo.Packet(
            Core.Tests.SyntheticDemo.DefaultProtocol,
            0,
            Core.Tests.SyntheticPlayer.ServerInfo(0.015f, playerSlot: 32) with { MapHash = Content.Bsp.BspMapChecksum.OfMap(map).Md5, Skybox = "sky_a" });
        recorded = DemoWriter.Write(DemoHeader.Parse(recorded.AsSpan(0, DemoHeader.SizeBytes)), commands);
        await File.WriteAllBytesAsync(Path.Combine(_folder, "maps", "cp_process_final.bsp"), map).ConfigureAwait(false);
        string demo = await WriteDemoBesideTheMap("skies", recorded, 120).ConfigureAwait(false);
        SkyTaker device = new();
        rig.Session.Presenter.SkyDevice = device;

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        To(10);
        To(100);
        To(100);
        To(20);
        rig.Session.SetSkybox("sky_c");
        To(30);
        To(100);
        rig.Session.SetSkybox(null);
        To(100);

        device.Shades.ShouldBe(shades.Select(static shade => (int?)shade));

        void To(int tick)
        {
            rig.Transport.Scrub(tick);
            rig.Session.Presenter.FinishSkip();
            rig.Session.RenderFrame();
        }
    }

    /// <summary>A device with a world up that takes skies and nothing else.</summary>
    private sealed class SkyTaker : Scene.IWorldUpload
    {
        /// <summary>The shade of each sky given.</summary>
        public List<int?> Shades { get; } = [];

        public bool HasWorld => true;

        public bool HasWorldTextures => true;

        public void SetSkyFaces(IReadOnlyList<Scene.MapTexture?> faces) => Shades.Add(SkyFiles.Shade(faces));

        public void UploadWorldTextures(Scene.MapAssets assets) => throw new InvalidOperationException("only skies come here");

        public void UploadAppendedWorldTextures(Scene.MapAssets assets) => throw new InvalidOperationException("only skies come here");

        public void UploadWorldGeometry(Scene.MapWorld world) => throw new InvalidOperationException("only skies come here");

        public void SetWorldCulling(Scene.WorldCulling? culling) => throw new InvalidOperationException("only skies come here");

        public void SetSkyCamera(((float X, float Y, float Z) Origin, float Scale)? skyCamera) =>
            throw new InvalidOperationException("only skies come here");

        public void SetDetailProps(
            IReadOnlyList<Content.Bsp.BspDetailProp> props,
            IReadOnlyList<Content.Bsp.BspDetailSprite> rectangles,
            Scene.MapTexture? sheet,
            (float FadeStart, float FadeEnd)? controller,
            IReadOnlyList<string> models) => throw new InvalidOperationException("only skies come here");

        public void SetCamera(float[] matrix, bool surfaceColours = false) => throw new InvalidOperationException("only skies come here");

        public void ClearWorld() => throw new InvalidOperationException("only skies come here");
    }

    /// <summary>A tick only the HUD hears looks `--spectate`'s name up through the session's own camera (B1010).</summary>
    [Test]
    public async Task ClientStands_WithAPlayerNamed_FindsThem()
    {
        using Rig rig = Build().WithDevice();
        string demo = await WriteDemoBesideTheMap(
            "named", Core.Tests.SyntheticPlayer.DemoOfPlayersOverTicks(0.015f, (10, [(1, 100f, 0), (2, 400f, 0)]), (40, [(1, 100f, 0), (2, 400f, 0)])), 80).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Transport.Scrub(30);
        rig.Session.Presenter.FinishSkip();
        rig.Session.RenderFrame();
        rig.Session.Presenter.Camera.DemoOpening("2");
        rig.Session.Presenter.Camera.Spectating.ShouldBeNull("the control: nobody yet");

        rig.Session.Presenter.Effects.ClientStands.ShouldNotBeNull()();

        rig.Session.Presenter.Camera.Spectating.ShouldBe(2);
    }

    /// <remarks>
    /// **The session's reverse play reaches the HUD's policy, and `demo_reverse_hud_exact` picks it** (D276, B876 fix 17): playing
    /// backwards through the real transport, three frames each a step back run no HUD pre-roll under the default and the
    /// first frame playing forwards again runs one; with `demo_reverse_hud_exact 1` in the autoexec each of the three runs one
    /// and the forward frame none (nothing is owed). Stopped by playing forwards; a pause is
    /// `RenderFrame_APauseAfterPlaying_RunsOnlyTheHudPreRollOwed`'s. The controls: the frames
    /// stepped back, and the autoexec reached the watcher's store. Red with the overlay not told it is reversing, or the
    /// ConVar not read.
    /// </remarks>
    /// <param name="autoexec">The watcher's autoexec.</param>
    /// <param name="exact">Whether it sets `demo_reverse_hud_exact 1`.</param>
    [TestCase("", false)]
    [TestCase("demo_reverse_hud_exact 1\n", true)]
    public async Task RenderFrame_ReversePlay_RunsTheHudPreRollAsDemoReverseHudExactSays(string autoexec, bool exact)
    {
        using Rig rig = BuildWithAutoexec(autoexec).WithDevice();
        // Its header given the length, or the playback clock has none to move in.
        string scout = await WriteScoutDemo("reversehud-scout", 1000).ConfigureAwait(false);
        string demo = await WriteDemoBesideTheMap("reversehud", await File.ReadAllBytesAsync(scout).ConfigureAwait(false), 1000).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();

        // The opening state applies in these frames, before the scrub (as `RenderFrame_InEyePausedAfterPlayingAndPausedBySeek_DrawTheSameEye`).
        for (int frame = 0; frame < 5; frame++)
        {
            Frame();
            rig.Session.Presenter.FinishSkip();
        }

        rig.Transport.Scrub(500);
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);

        for (int frame = 0; frame < 5; frame++)
        {
            Frame();
        }

        int forwards = rig.Session.Presenter.Effects.HudPreRolls;

        rig.Session.ClientConVar(ReverseHudPolicies.ConVarName).ShouldBe(exact ? "1" : null, "the control: the autoexec reached the watcher's store");
        rig.Transport.ChooseSpeed(-1f);
        Frame();

        int preRolls = rig.Session.Presenter.Effects.HudPreRolls;
        int from = rig.Transport.LastShownTick;

        for (int frame = 0; frame < 3; frame++)
        {
            Frame();
        }

        int reversed = rig.Session.Presenter.Effects.HudPreRolls - preRolls;

        rig.Transport.ChooseSpeed(1f);
        Frame();

        forwards.ShouldBeGreaterThan(0, "the control: the session's overlays reach the HUD");
        rig.Transport.LastShownTick.ShouldBeLessThan(from, "the control: the frames stepped back");
        reversed.ShouldBe(exact ? 3 : 0);
        (rig.Session.Presenter.Effects.HudPreRolls - preRolls).ShouldBe(exact ? 3 : 1);

        // A frame as the view draws one: the session's frame, then its overlay. The real transport's `CurrentTick` is its scrub
        // bar's value, which `ShowTick` moves; the fake's is a plain property, so it is moved here.
        void Frame()
        {
            rig.Session.RenderFrame();
            rig.Transport.CurrentTick = rig.Transport.LastShownTick;
            _ = rig.Session.BuildOverlay();
        }
    }

    /// <remarks>
    /// **The run made on a tick is first heard by the next one, exactly** (B839 review 1, Fable): a config's waited loop sets
    /// a ConVar in every run, so in a playing frame the tick the clock lands on reads it as it is now, and the tick before
    /// it, whose run came after its packets, reads the value before the last run. The control: the frame played two ticks.
    /// </remarks>
    [Test]
    public async Task RenderFrame_ASetInEveryRun_IsHeardFromTheTickAfterItsRun()
    {
        string demo = WriteDemo("everyrun", ticks: 600);
        using Rig rig = BuildWithAutoexec(
            "alias tickset \"incrementvar hud_deathnotice_time 0 100000 1; wait; tickset\"\ntickset\n", demo, "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        int start = rig.Transport.LastShownTick;

        for (int frame = 0; frame < 10 && rig.Transport.LastShownTick - start < 2; frame++)
        {
            start = rig.Transport.LastShownTick;
            rig.Session.RenderFrame();
        }

        int end = rig.Transport.LastShownTick;
        (end - start).ShouldBeGreaterThanOrEqualTo(2, "the control: the frame played two ticks");
        rig.Session.ClientConVarsAt(end).ShouldBeNull("the tick landed on reads them as they are now");

        // **What the HUD is handed** (B839 review 2, Fable, Sonnet): the state the frame presenter builds for the tick
        // landed on carries the per-tick ConVars, and the tick before reads one run's step behind the value now.
        Scene.Hud.HudConVars handed = rig.Session.Presenter.Effects.HudStateAt(end).ConVars;
        double now = handed.At(end).GetFloat("hud_deathnotice_time");
        double before = handed.At(end - 1).GetFloat("hud_deathnotice_time");

        (now - before).ShouldBe(1d);
    }

    /// <remarks>
    /// **A playing frame runs the buffer once more for each tick it played** (B832): `_Host_RunFrame_Input` (`engine.dll`
    /// build 1007 FUN_1801a74d0) runs `Cbuf_Execute` in every host tick, and a frame here plays up to 0.1 s, six ticks, so
    /// six frames run at least 31 calls and reach a `wait 30`. The control: paused, six frames run six, and it waits on.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public async Task RenderFrame_AWaitOf30TicksWhilePlaying_IsReachedInSixFrames(bool playing, int performed)
    {
        List<string> arguments = [WriteDemo("waits", ticks: 600), "+wait", "30", "+togglefullscreen"];

        if (playing)
        {
            arguments.Add("--autoplay");
        }

        using Rig rig = Build([.. arguments]);
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        for (int frame = 0; frame < 6; frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Window.Told.Count(told => told == "PerformMenuAction FullScreen").ShouldBe(performed);
    }

    /// <remarks>
    /// **The demo's server turns `wait` off where it set `sv_allow_wait_command 0`** (B832 review 2, Fable): `Cbuf_Execute`
    /// (`engine.dll` build 1007 FUN_180166a10) reads the replicated ConVar, which the demo's `net_SetConVar` set at tick 2,
    /// so once the demo player stands there a key's `wait; togglefullscreen` runs both at once. The control: a demo that
    /// never set it keeps `wait`, and nothing is performed yet.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public async Task RenderFrame_ADemoWhoseServerTurnedWaitOff_RunsAWaitedKeyAtOnce(bool off, int performed)
    {
        string demo = Path.Combine(_folder, "waitoff.dem");
        Core.Net.INetMessage[] messages = off ? [new Core.Net.SetConVarMessage([new("sv_allow_wait_command", "0")])] : [];
        await File.WriteAllBytesAsync(demo, Core.Tests.SyntheticPlayer.DemoWithMessagesAt((2, messages))).ConfigureAwait(false);

        // The synthetic demo's map, in the version its hash names, so nothing is fetched (B894).
        Directory.CreateDirectory(Path.Combine(_folder, "maps"));
        await File.WriteAllBytesAsync(
            Path.Combine(_folder, "maps", "cp_process_final.bsp"), SyntheticBsp.Build(new Dictionary<int, byte[]>())).ConfigureAwait(false);
        using Rig rig = BuildWithAutoexec("bind \"k\" \"wait; togglefullscreen\"\n").WithDevice();
        rig.Session.WindowShown();
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Scrub(2);
        rig.Session.Presenter.FinishSkip();

        rig.Session.RenderFrame();
        rig.Session.KeyPressed(Key("k", static _ => false));

        rig.Window.Told.Count(told => told == "PerformMenuAction FullScreen").ShouldBe(performed);
    }

    /// <remarks>
    /// **A demo whose server ran with cheats lets the watcher's cheats through** (B1071): live TF2 read `sv_cheats` 0 before `playdemo` and 1
    /// after it, and took `cl_drawhud 0`. Before the demo is past the message the key is refused; after it the key works; and the watcher's own
    /// `sv_cheats 0`, being later, is in force over it.
    /// </remarks>
    [Test]
    public async Task RenderFrame_ADemoWhoseServerRanWithCheats_AdmitsTheWatchersCheats()
    {
        byte[] bytes = Core.Tests.SyntheticPlayer.DemoWithMessagesAt((2, [new Core.Net.SetConVarMessage([new("sv_cheats", "1")])]));
        string demo = await WriteDemoBesideTheMap("cheats", bytes, 100).ConfigureAwait(false);
        using Rig rig = BuildWithAutoexec("bind \"F7\" \"mat_fullbright 1\"\nbind \"F8\" \"sv_cheats 0\"\n").WithDevice();
        List<Fullbright> seen = [Pressed("F7")];

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Scrub(2);
        rig.Session.Presenter.FinishSkip();
        rig.Session.RenderFrame();
        seen.Add(Pressed("F7"));
        seen.Add(Pressed("F8"));
        rig.Session.RenderFrame();
        seen.Add(Pressed("F7"));

        seen.ShouldBe([Fullbright.Off, Fullbright.NoLighting, Fullbright.Off, Fullbright.Off]);

        Fullbright Pressed(string key)
        {
            _ = rig.Session.KeyPressed(Key(key, static _ => false));
            return rig.Device.Fullbright;
        }
    }

    /// <remarks>
    /// **The server's `sv_cheats` counts again where its message is read again** (B1071 review): TF2 skips forward by reading on, so the watcher's
    /// `sv_cheats 0` stands; it goes back by playing the demo from its start, and opens another from its start, so there the server's 1 is
    /// set again, and not by a step back to before the message. A second message of the same 1 is another set. A server's 0 takes the watcher's cheats back as a typed one does. The game folder chosen with the demo open runs the configs from cheats off,
    /// and the server's comes after them.
    /// </remarks>
    [Test]
    public async Task RenderFrame_TheWatchersCheatsAfterTheServers_StandUntilTheMessageIsReadAgain()
    {
        byte[] bytes = Core.Tests.SyntheticPlayer.DemoWithMessagesAt(
            (2, []), (20, Cheats("1")), (100, []), (300, []), (320, Cheats("1")), (400, Cheats("0")), (500, []));
        bytes = Core.Tests.SyntheticDemo.SyncedFile(bytes);
        string demo = await WriteDemoBesideTheMap("cheats-again", bytes, 500).ConfigureAwait(false);
        using Rig rig = BuildWithAutoexec(CheatKeys).WithDevice();
        List<(string, Fullbright)> seen = [];
        bool midway = false;

        await Open().ConfigureAwait(false);

        // The window's opening state seeks to the launch's tick, 0 here, some 40 frames after it opens: not in the middle of the steps.
        for (int frame = 0; frame < 60; frame++)
        {
            rig.Session.RenderFrame();
        }

        To("past it", 100);
        Off("off");
        To("forward", 300);
        To("its second", 350);
        Off("off a second time");
        To("back", 50);
        Off("off again");
        To("before it", 10);
        await Open().ConfigureAwait(false);
        To("another demo", 100);
        To("the server's 0", 450);

        seen.ShouldBe(
        [
            ("past it", Fullbright.NoLighting), ("off", Fullbright.Off), ("forward", Fullbright.Off),
            ("its second", Fullbright.NoLighting), ("off a second time", Fullbright.Off), ("back", Fullbright.NoLighting),
            ("off again", Fullbright.Off), ("before it", Fullbright.Off), ("another demo", Fullbright.NoLighting), ("the server's 0", Fullbright.Off),
        ]);
        midway.ShouldBeTrue("the control: a frame was drawn while a seek was under way");

        static Core.Net.INetMessage[] Cheats(string value) => [new Core.Net.SetConVarMessage([new("sv_cheats", value)])];

        async Task Open()
        {
            (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
            rig.Session.Presenter.FinishSkip();
        }

        void To(string what, int tick)
        {
            // The fake transport keeps its own tick, which the real one takes from the scrub.
            rig.Transport.CurrentTick = tick;

            // A frame while the seek is under way, whose host still stands where it was.
            rig.Session.Presenter.SkipsAcrossFrames = true;
            rig.Transport.Scrub(tick);
            midway |= rig.Session.Presenter.Skipping;
            rig.Session.RenderFrame();
            rig.Session.Presenter.FinishSkip();
            rig.Session.RenderFrame();
            Asked(what);
            rig.Session.PlaybackPosition.ShouldBe(tick, what);
        }

        void Off(string what)
        {
            _ = rig.Session.KeyPressed(Key("F8", static _ => false));
            Asked(what);
        }

        void Asked(string what)
        {
            rig.Session.RenderFrame();
            _ = rig.Session.KeyPressed(Key("F7", static _ => false));
            seen.Add((what, rig.Device.Fullbright));
        }
    }

    /// <summary>A key that asks for a cheat, and one that turns cheats off.</summary>
    private const string CheatKeys = "bind \"F7\" \"mat_fullbright 1\"\nbind \"F8\" \"sv_cheats 0\"\n";

    /// <remarks>
    /// **What an open demo's server set outlives the folder's fresh start** (B1071 review): the configs run again from cheats off (B811), and the
    /// demo's word comes after them, as `playdemo` does. The control: with no demo open the same key is refused.
    /// </remarks>
    [TestCase(true, "1")]
    [TestCase(false, null)]
    public void GameFolderChosen_OverADemoWhoseServerRanWithCheats_KeepsThem(bool open, string? fullbright)
    {
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), CheatKeys);
        using Rig rig = Build().WithDevice();

        if (open)
        {
            // With no map, since one read opens the install and a folder chosen after that waits for the next start; by the load that fetches none.
            string demo = Path.Combine(_folder, "cheats-folder.dem");
            File.WriteAllBytes(
                demo, Core.Tests.SyntheticPlayer.DemoWithMessagesAt((2, [new Core.Net.SetConVarMessage([new("sv_cheats", "1")])])));
            rig.Session.Presenter.LoadDemo(demo).Loaded.ShouldBeTrue();
            rig.Session.Presenter.HasInstall.ShouldBeFalse();
            rig.Transport.Scrub(2);
            rig.Session.Presenter.FinishSkip();
            rig.Session.RenderFrame();
        }

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);
        rig.Session.RenderFrame();
        _ = rig.Session.KeyPressed(Key("F7", static _ => false));

        (rig.Settings.Current.ConVarText("mat_fullbright") == "1").ShouldBe(fullbright == "1");
    }

    /// <remarks>
    /// **The presenter hands its camera the demo player's server ConVars** (D283 group G; `FullNoClipMove`,
    /// `gamemovement.cpp:2260`): the server set `sv_maxspeed 640` and `sv_specspeed 6` at tick 2, so a tenth of a second's
    /// flight is 384 units there. The control: before the demo is open it is Valve's 96.
    /// </remarks>
    [Test]
    public async Task Camera_OverADemoWhoseServerRaisedItsSpeeds_FliesAtThem()
    {
        byte[] bytes = Core.Tests.SyntheticPlayer.DemoWithMessagesAt(
            (2, [new Core.Net.SetConVarMessage([new("sv_maxspeed", "640"), new("sv_specspeed", "6")])]));
        string demo = await WriteDemoBesideTheMap("fastserver", bytes, 100).ConfigureAwait(false);
        using Rig rig = Build();
        CameraPresenter camera = rig.Session.Presenter.Camera;
        float before = Flown();

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Scrub(2);
        rig.Session.Presenter.FinishSkip();

        (before, Flown()).ShouldBe((96f, 384f));

        float Flown()
        {
            camera.Free.Angles = (0f, 0f);
            float from = camera.Free.Origin?.X ?? 0f;
            camera.Fly(static () => new FlightInput(Forward: 1f, Right: 0f, Up: 0f, Walk: false), FreeCameraController.MaximumFrameSeconds);
            return MathF.Round(camera.Free.Origin!.Value.X - from, 2);
        }
    }

    /// <remarks>
    /// **The line's one-shots come before the named demo opens, in the line's order** (B829 review 1, Sonnet), as
    /// `stuffcmds` runs before `playdemo` loads: the first things the window is told after it is shown are the two, in
    /// order, and the open tells it more after them.
    /// </remarks>
    [Test]
    public async Task WindowShown_OneShotsAndANamedDemo_PerformsThemInOrderBeforeTheOpen()
    {
        string demo = WriteDemo("oneshots", ticks: 200);
        using Rig rig = Build(demo, "+togglefullscreen", "+opendemo");
        rig.Session.PlanStartup();
        int before = rig.Window.Told.Count;

        rig.Session.WindowShown();
        DemoLoadResult result = await rig.Session.Loading.ConfigureAwait(false);

        List<string> told = [.. rig.Window.Told.Skip(before)];
        told.Take(2).ShouldBe(["PerformMenuAction FullScreen", "PerformMenuAction OpenDemo"]);
        told.Count.ShouldBeGreaterThan(2, "the control: the open told the window something after them");
        result.Loaded.ShouldBeTrue(result.Message);
        rig.Session.Presenter.DemoPath.ShouldBe(demo, "the named demo is what opened after them (review 2, Grok)");
    }

    /// <remarks>
    /// **`+opendemo` is not run on a capture** (B829 review 1, Sonnet): its dialog would wait for nobody, and TF2 has no
    /// such command. Another one-shot on the same line still runs.
    /// </remarks>
    [Test]
    public void WindowShown_OpenDemoOnACaptureRun_IsNotRun()
    {
        using Rig rig = Build("+opendemo", "+togglefullscreen", "--shot", Path.Combine(_folder, "out.png"));

        rig.Session.WindowShown();

        rig.Window.Told.ShouldNotContain("PerformMenuAction OpenDemo");
        rig.Window.Told.ShouldContain("PerformMenuAction FullScreen");
        rig.Log.Count("+opendemo is not run on a capture or measurement run").ShouldBe(1);
    }

    /// <remarks>The same on a measurement (B829 review 4, Fable): `--measure` is headless too.</remarks>
    [Test]
    public void WindowShown_OpenDemoOnAMeasurementRun_IsNotRun()
    {
        using Rig rig = Build("+opendemo", "+togglefullscreen", "--measure", "20");

        rig.Session.WindowShown();

        rig.Window.Told.ShouldNotContain("PerformMenuAction OpenDemo");
        rig.Window.Told.ShouldContain("PerformMenuAction FullScreen");
    }

    [Test]
    public void WindowShown_AMissingFileOnACaptureRun_SaysWhichOnStderrExitsOneAndCloses()
    {
        string absent = Path.Combine(_folder, "absent.dem");
        using Rig rig = Build(absent, "--shot", Path.Combine(_folder, "out.png"));

        rig.Session.PlanStartup();
        rig.Log.Count($"[demo] {absent} is not a file that exists; nothing was opened").ShouldBe(1);
        _exits.ShouldBeEmpty("nothing ends before the window is up");

        rig.Session.WindowShown();

        rig.Error.ToString().Trim().ShouldBe($"{absent} is not a file that exists; nothing was opened");
        _exits.ShouldBe([1]);
        rig.Window.Told.ShouldContain("Close posted");
        rig.Log.Count($"[viewer] {absent} is not a file that exists; nothing was opened; the headless run stops").ShouldBe(1);
    }

    [Test]
    public void WindowShown_AMissingFileForAPerson_LeavesTheWindowOpen()
    {
        using Rig rig = Build(Path.Combine(_folder, "absent.dem"));

        rig.Session.PlanStartup();
        rig.Session.WindowShown();

        rig.Error.ToString().ShouldBeEmpty();
        _exits.ShouldBeEmpty();
        rig.Window.Count("Close").ShouldBe(0);
    }

    [Test]
    public void WindowShown_SeveralPathsOnAMeasureRun_SaysACaptureTakesOneAndStops()
    {
        string first = WriteDemo("first");
        string second = WriteDemo("second");
        using Rig rig = Build(first, second, "--measure", "5");

        rig.Session.PlanStartup();
        rig.Session.WindowShown();

        rig.Log.Count("[demo] 2 paths listed in the playlist; none opened on its own").ShouldBe(1);
        rig.Error.ToString().Trim().ShouldBe(
            $"2 paths were given where a capture takes one demo ({first} | {second}); a path with a space in it must arrive as ONE argument");
        _exits.ShouldBe([1]);
        rig.Session.Presenter.HasDemo.ShouldBeFalse();
    }

    [Test]
    public void PlanStartup_WithNoPaths_PlansNothingAndSaysNothing()
    {
        using Rig rig = Build();

        rig.Session.PlanStartup();
        rig.Session.WindowShown();

        rig.Log.Count("[demo]").ShouldBe(0);
        rig.Session.Loading.Result.Outcome.ShouldBe(DemoLoadOutcome.Superseded);
    }

    [Test]
    public void LoadSelected_WithNothingSelected_AnswersThatNoDemoIsSelected()
    {
        using Rig rig = Build();

        DemoLoadResult result = rig.Session.LoadSelected(null).Result;

        result.Outcome.ShouldBe(DemoLoadOutcome.Superseded);
        result.Message.ShouldBe("No demo is selected.");
    }

    [Test]
    public async Task Activate_ARow_LoadsItAndKeepsTheLoadWhereItCanBeAwaited()
    {
        string demo = WriteDemo("row");
        using Rig rig = Build();

        rig.Session.Activate(demo);

        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.DemoPath.ShouldBe(demo);
    }

    /// <remarks>
    /// **The window's own map-read projection says it is the read's** (B779 review 29 item 2): `ILoadView.MapRead` passes
    /// `fromTheRead`, so the barrier's guard lets it project. Without it the read's own projection would be held off like a
    /// window's mid-read projection — and with a real map the world would wait for a frame instead of going up with the
    /// read. Here a session with a device opens a demo through the playlist (the async load): the read's projection
    /// **ran** — it asked the window for the viewport's size, inside the read, before the read reported its models
    /// (review 30 item 3) — and was not held off. The control: a projection made while a map reads, from outside the read,
    /// is held off and says so.
    /// </remarks>
    [Test]
    public async Task Activate_ADemoWithItsMap_TheReadsOwnProjectionRunsAndIsNotHeldOff()
    {
        string demo = WriteDemo("projected");
        using Rig rig = Build().WithDevice();
        bool? controlHeldOff = null;
        int readsBefore = rig.Window.ViewportReads;
        int? readsInTheRead = null;
        rig.Window.ProjectingDuringMapRead = () => readsInTheRead = rig.Window.ViewportReads - readsBefore;

        rig.Session.Activate(demo);
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        readsInTheRead.ShouldBe(1, "the read's own projection ran: one viewport size asked, by `MapRead`");
        rig.Log.Count(ViewerPresenter.HeldOffWhileAMapReads).ShouldBe(0, "and was not held off");

        // The control: the same projection made from outside a read in flight is held off, and the line is written.
        string second = WriteDemo("control");
        rig.Window.ProjectingDuringMapRead = () =>
        {
            rig.Session.Presenter.ProjectMap(surfaceColours: false, (1280, 720));
            controlHeldOff = rig.Log.Count(ViewerPresenter.HeldOffWhileAMapReads) == 1;
        };
        rig.Session.Activate(second);
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        controlHeldOff.ShouldBe(true);
    }

    /// <remarks>
    /// **A world lost during a load says so once** (B779 review 30 item 3): the reload waits for the load, and two frames'
    /// "lost" answers during it write one line, not one a frame. Here a session with a demo open, a second load, and two
    /// such answers while it reads. The control: the line was written at all.
    /// </remarks>
    [Test]
    public async Task Activate_AWorldLostTwiceDuringALoad_SaysSoOnce()
    {
        using Rig rig = Build().WithDevice();
        rig.Session.Activate(WriteDemo("open"));
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        Scene.WorldUpload lost = new(Uploaded: false, Problem: "Reloading the map…", NeedsReload: true);
        rig.Window.ProjectingDuringMapRead = () =>
        {
            Scene.LoadedMap map = rig.Session.Presenter.Map.ShouldNotBeNull();
            rig.Session.Presenter.FollowUpload(lost, map);
            rig.Session.Presenter.FollowUpload(lost, map);
        };

        rig.Session.Activate(WriteDemo("second"));
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Log.Count("world textures lost while a load is in flight").ShouldBe(1);
    }

    [Test]
    public void ReportStartup_WithNothingOpening_LogsTheBootTimeAndAddsItToTheStatus()
    {
        using Rig rig = Build();

        rig.Session.ReportStartup(TimeSpan.FromMilliseconds(1234));

        rig.Log.Count("[viewer] startup: window shown 1234 ms after the process started").ShouldBe(1);
        rig.Window.Status.ShouldBe("No demo loaded. Started in 1.23 s.");
    }

    [Test]
    public async Task ReportStartup_WithADemoOpen_LogsButLeavesTheDemosStatus()
    {
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("open")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        string? before = rig.Window.Status;

        rig.Session.ReportStartup(TimeSpan.FromSeconds(2));

        rig.Window.Status.ShouldBe(before);
        rig.Log.Count("startup: window shown 2000 ms").ShouldBe(1);
    }

    [Test]
    public void ApplyLogVerbosity_WithAListener_HandsItTheSettingsLevelAndSaysSo()
    {
        using Rig rig = Build(new ViewerSettings { Developer = 1 });
        List<Microsoft.Extensions.Logging.LogLevel> set = [];
        rig.Session.SetLogVerbosity = set.Add;

        rig.Session.ApplyLogVerbosity();

        set.ShouldBe([Microsoft.Extensions.Logging.LogLevel.Debug]);
        rig.Log.Count("[viewer] developer 1; the log accepts Debug and above").ShouldBe(1);
    }

    [Test]
    public void ApplyLogVerbosity_WithNobodyListening_SaysNothing()
    {
        using Rig rig = Build();

        rig.Session.ApplyLogVerbosity();

        rig.Log.Count("the log accepts").ShouldBe(0);
    }

    [Test]
    public void ShouldAskForGameFolder_ForAPersonWithNoInstall_SaysNothingWasFoundAndAsks()
    {
        using Rig rig = Build();

        rig.Session.ShouldAskForGameFolder().ShouldBeTrue();

        rig.Log.Count("[viewer] " + ViewerSession.GameFolderLog + ViewerSession.GameFolderNotFound).ShouldBe(1);
    }

    [Test]
    public void ShouldAskForGameFolder_OnACaptureRun_SaysWhatWasFoundAndDoesNotAsk()
    {
        using Rig rig = Build(WriteDemo("shot"), "--shot", Path.Combine(_folder, "out.png"));

        rig.Session.ShouldAskForGameFolder().ShouldBeFalse("a dialog nobody sees would hang the run");

        rig.Log.Count(ViewerSession.GameFolderLog + ViewerSession.GameFolderNotFound).ShouldBe(1);
    }

    [Test]
    public void GameFolderChosen_AFolderThatIsNotTf2_SaysSoAndRereadsNoBindings()
    {
        using Rig rig = Build();

        rig.Session.GameFolderChosen(_folder);

        rig.Window.Status.ShouldNotBeNull().ShouldStartWith(SettingsPresenter.NotAGameFolder);
        rig.Window.Told.ShouldNotContain("ShowBindings");
    }

    /// <remarks>
    /// **The configs read from a folder chosen later are followed by the launch line again** (B811 review 2, Fable), as
    /// `stuffcmds` follows `exec`: the new folder's autoexec admits cheats, so the line's `+mat_fullbright 1` refused at
    /// startup is applied. The control: before the folder, it was refused.
    /// </remarks>
    [Test]
    public void GameFolderChosen_WhoseAutoexecAdmitsCheats_RunsTheLaunchLineAgain()
    {
        using Rig rig = Build("+mat_fullbright", "1");
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), "sv_cheats 1\n");

        rig.Settings.Current.ConVarText("mat_fullbright").ShouldNotBe("1", "the control: refused with no config");

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);

        rig.Settings.Current.ConVarText("mat_fullbright").ShouldBe("1");
    }

    /// <remarks>
    /// **The line's replay after a folder is chosen fires no one-shot again** (B829): it is no second launch, so a
    /// `+togglefullscreen` that ran once at startup does not toggle back. The control: the replay ran (the test above).
    /// </remarks>
    [Test]
    public void GameFolderChosen_AfterALaunchOneShot_DoesNotFireItAgain()
    {
        using Rig rig = Build("+togglefullscreen");
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        const string Performed = "PerformMenuAction FullScreen";
        rig.Session.WindowShown();
        rig.Window.Told.Count(told => told == Performed).ShouldBe(1, "the control: the launch fired it");

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);

        rig.Window.Told.Count(told => told == Performed).ShouldBe(1);
    }

    /// <remarks>
    /// **A config's one-shot put off by `wait` reaches the playback at its frame, once** (B841, and review 2, Fable,
    /// Sonnet): `CCommandBuffer` runs it at its tick, so `demo_togglepause` plays the paused demo. The control: paused
    /// before the frames, as no `--autoplay` was given.
    /// </remarks>
    [Test]
    public async Task RenderFrame_AConfigsWaitedTogglePause_PlaysTheDemo()
    {
        string demo = WriteDemo("toggles", ticks: 600);
        using Rig rig = BuildWithAutoexec("wait; demo_togglepause\n", demo);
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Playing.ShouldBeFalse("the control: paused before the frames");

        for (int frame = 0; frame < 3; frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Transport.Playing.ShouldBeTrue();
    }

    /// <remarks>
    /// **A config's waited `screenshot` takes none while a demo plays back, unless `cl_playback_screenshots` is set**
    /// (B841 review 9, Fable): `engine.dll` build 1007 FUN_180091070 asks the demo player first. The session tells the
    /// console a demo is open. The control: the same config with `cl_playback_screenshots 1` takes one.
    /// </remarks>
    [TestCase("", 0)]
    [TestCase("cl_playback_screenshots 1\n", 1)]
    public async Task RenderFrame_AConfigsWaitedScreenshotWithADemoOpen_IsTakenOnlyWhenAllowed(string allow, int captured)
    {
        string demo = WriteDemo("shots", ticks: 600);
        _gameFolder = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(_gameFolder, "cfg"));
        await File.WriteAllTextAsync(Path.Combine(_gameFolder, "cfg", "autoexec.cfg"), allow + "wait 3; screenshot\n").ConfigureAwait(false);
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = Path.Combine(_folder, "shots") }, 0.5, demo)
            .WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        for (int frame = 0; frame < 6; frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Device.Captured.Count.ShouldBe(captured);
    }

    /// <remarks>
    /// **The session tells the console it is spectating while a demo is open** (B844 review 10, Sonnet): a key bound exactly
    /// to `+strafe` turns the auto-director on only then (`clientmode_shared.cpp:762-769`). The control: with no demo open
    /// the key runs its own `+strafe`, which this viewer does not implement, and `spec_autodirector` stays 0. That the
    /// config loaded and its keys reach the console is shown by `j`, which sets it to 2 (B844 review 12, Sonnet).
    /// </remarks>
    [TestCase(true, "1")]
    [TestCase(false, "0")]
    public async Task KeyPressed_AKeyBoundExactlyToPlusStrafe_TurnsTheAutoDirectorOnOnlyWithADemoOpen(bool open, string expected)
    {
        string demo = WriteDemo("strafe", ticks: 600);
        _gameFolder = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(_gameFolder, "cfg"));
        await File.WriteAllTextAsync(
                Path.Combine(_gameFolder, "cfg", "autoexec.cfg"), "spec_autodirector 0\nbind k +strafe\nbind j \"spec_autodirector 2\"\n")
            .ConfigureAwait(false);
        using Rig rig = open ? Build(new ViewerSettings { FrameRateLimit = 0 }, 0.5, demo).WithDevice() : Build().WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();

        if (open)
        {
            (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        }

        rig.Session.KeyPressed(Key("k", static _ => false));
        string? afterK = rig.Settings.ConVar("spec_autodirector");
        rig.Session.KeyPressed(Key("j", static _ => false));

        (afterK, rig.Settings.ConVar("spec_autodirector")).ShouldBe((expected, "2"));
    }

    /// <summary>`spec_mode 5`, `4` and `7` on keys, and the free camera's own chord, move a SourceTV demo's camera to that view (B851).</summary>
    [Test]
    public async Task KeyPressed_KeysBoundToSpecModes_EnterThoseViews()
    {
        _gameFolder = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(_gameFolder, "cfg"));
        await File.WriteAllTextAsync(
                Path.Combine(_gameFolder, "cfg", "autoexec.cfg"), "bind k \"spec_mode 5\"\nbind j \"spec_mode 4\"\nbind l \"spec_mode 7\"\nbind i \"spec_mode 3\"\nbind n \"spec_player zzz\"\n")
            .ConfigureAwait(false);
        using Rig rig = Build(WriteDemo("modes"), "--tick", "300");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        // Past the opening, where there is a player to enter.
        for (int frame = 0; frame < 400 && rig.Log.Count("opening state applied at tick 300") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        CameraMode Press(string key)
        {
            rig.Session.KeyPressed(Key(key, static _ => false)).ShouldBeTrue();
            rig.Session.KeyUp(key);
            return rig.Session.Presenter.Camera.Mode;
        }

        (Press("k"), Press("j"), Press("l")).ShouldBe((CameraMode.ThirdPerson, CameraMode.FirstPerson, CameraMode.Free));

        Press("k").ShouldBe(CameraMode.ThirdPerson, "the control: out of the free camera again");
        rig.Session.KeyPressed(Key("g", static binding => binding == "CTRL+g", controlOrAlt: true)).ShouldBeTrue();
        rig.Session.Presenter.Camera.Mode.ShouldBe(CameraMode.Free);

        Press("i").ShouldBe(CameraMode.Fixed, "B1108");

        Press("n");
        rig.Log.Count("spec_player zzz: nobody to follow by that").ShouldBe(1, "the command reaches the camera (B1239)");
    }

    /// <remarks>
    /// **A demo still loading is already playing back** (B841 review 10, Fable, Sonnet): `playdemo` starts playback before
    /// the map loads, so the console is told a demo plays back from the open on, until it is closed or failed. A pure rule,
    /// tested apart from a load whose length the rig cannot hold (review 11, Sonnet).
    /// </remarks>
    [TestCase(false, 0, false)]
    [TestCase(false, 1, true)]
    [TestCase(true, 0, true)]
    [TestCase(true, 1, true)]
    public void PlaysBack_ADemoOpenOrLoading_IsTrueOnlyThen(bool hasDemo, int loadsInFlight, bool expected) =>
        ViewerSession.PlaysBack(hasDemo, loadsInFlight).ShouldBe(expected);

    /// <remarks>
    /// **A demo is drawn through the HLTV camera when its ServerInfo says SourceTV, not when it recorded no view** (B841
    /// review 10, Sonnet, Fable): both synthetic demos here record no view; only the SourceTV one is HLTV.
    /// </remarks>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void IsSourceTv_ADemoWithNoRecordedView_IsTrueOnlyWhenItsServerInfoSaysSo(bool sourceTv, bool expected)
    {
        DemoMoments whole = Hosted.Build(Core.Tests.SyntheticDemo.From(
            Core.Tests.SyntheticDemo.DefaultProtocol,
            Core.Tests.SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            Core.Tests.SyntheticDemo.Packet(Core.Tests.SyntheticDemo.DefaultProtocol, 0, Info(sourceTv))));
        whole.HasRecordedView.ShouldBeFalse("the control: neither demo recorded a view");

        whole.IsSourceTv.ShouldBe(expected);
    }

    /// <summary>A ServerInfo, SourceTV or not.</summary>
    private static Core.Net.ServerInfoMessage Info(bool sourceTv) => new(
        NetworkProtocol: Core.Tests.SyntheticDemo.DefaultProtocol,
        ServerCount: 7,
        IsSourceTv: sourceTv,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: 9,
        MapHash: new byte[16],
        PlayerSlot: 1,
        MaxPlayers: 24,
        IntervalPerTick: 0.015f,
        Platform: 'w',
        GameDirectory: "tf",
        Map: Map,
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    /// <remarks>
    /// **A chosen folder's reread of a config already read is no second launch** (B841 reviews 2 to 4, Fable, Sonnet,
    /// Gemini; B829): a config's `wait; screenshot` captures once, whether the folder is chosen before the first frame or
    /// after the screenshot was taken. **A config the folder holds that no read saw is read as new** (review 4, Sonnet):
    /// with no TF2 found at startup, the chosen folder's `autoexec.cfg` is first read at the choice, and its screenshot is
    /// taken. The control: no folder chosen, it captures once.
    /// </remarks>
    [TestCase(true, null)]
    [TestCase(true, 0)]
    [TestCase(true, 3)]
    [TestCase(false, 0)]
    [TestCase(false, 3)]
    public async Task RenderFrame_AConfigsWaitedScreenshotAcrossAFolderChoice_CapturesOnce(bool foundAtStartup, int? folderChosenBeforeFrame)
    {
        string tf = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        await File.WriteAllTextAsync(Path.Combine(tf, "cfg", "autoexec.cfg"), "wait; screenshot\n").ConfigureAwait(false);
        _gameFolder = foundAtStartup ? tf : null;
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = Path.Combine(_folder, "shots") }).WithDevice();
        rig.Session.WindowShown();

        for (int frame = 0; frame < 6; frame++)
        {
            if (frame == folderChosenBeforeFrame)
            {
                await File.WriteAllTextAsync(Path.Combine(tf, SteamInstall.Recogniser), string.Empty).ConfigureAwait(false);
                _gameFolder = tf;
                rig.Session.GameFolderChosen(tf);
            }

            rig.Session.RenderFrame();
        }

        rig.Device.Captured.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **The folder's configs and the line run from `sv_cheats 0`, as a fresh start does** (B811 review 3, Fable, Sonnet):
    /// `+mat_fullbright 1 +sv_cheats 1` refuses the fullbright and leaves cheats on; a chosen folder whose autoexec sets no
    /// `sv_cheats` must refuse it again, as the next launch would. The control: the same cheat after the line's
    /// `+sv_cheats 1` is admitted through the same reload.
    /// </remarks>
    [Test]
    public void GameFolderChosen_AfterALineThatTurnedCheatsOnLast_StillRefusesItsEarlierCheat()
    {
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), "cl_showfps 0\n");

        using (Rig control = Build("+sv_cheats", "1", "+mat_fullbright", "1"))
        {
            _gameFolder = tf;
            control.Session.GameFolderChosen(tf);
            control.Settings.Current.ConVarText("mat_fullbright").ShouldBe("1", "the control: admitted after its sv_cheats");
            _gameFolder = null;
        }

        string? unset;

        using (Rig plain = Build())
        {
            unset = plain.Settings.Current.ConVarText("mat_fullbright");
        }

        using Rig rig = Build("+mat_fullbright", "1", "+sv_cheats", "1");

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);

        rig.Window.Status.ShouldNotBeNull().ShouldStartWith(SettingsPresenter.GameFolderSet, Case.Sensitive, "the folder taken");
        rig.Settings.Current.ConVarText("mat_fullbright").ShouldBe(unset);
        rig.Log.Count("Can't use cheat cvar mat_fullbright").ShouldBe(2, "refused at startup and again after the folder");
    }

    /// <remarks>
    /// **A cheat the saved settings hold survives a folder chosen later, as it survives a fresh start** (B811 review 4,
    /// Fable, Sonnet, Grok): `settings.cfg`'s `mat_fullbright 1` with `+sv_cheats 1` on the line; the reload's `sv_cheats`
    /// starts at 0 without reverting it. The control: the same settings without the reload are fullbright too.
    /// </remarks>
    [Test]
    public void GameFolderChosen_WithASavedCheatAndCheatsOn_KeepsTheSavedValue()
    {
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), "cl_showfps 0\n");

        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }.Set("mat_fullbright", "1"), 0.5, "+sv_cheats", "1");

        rig.Settings.Current.ConVarText("mat_fullbright").ShouldBe("1", "the control: the saved value at startup");

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);

        rig.Window.Status.ShouldNotBeNull().ShouldStartWith(SettingsPresenter.GameFolderSet, Case.Sensitive, "the folder taken");
        rig.Settings.Current.ConVarText("mat_fullbright").ShouldBe("1");
    }

    /// <remarks>
    /// **A config's refused cheat is logged once, as TF2 prints it once** (B811 review 5, Sonnet): after the settings are
    /// attached, their `CheatRefused` handler prints TF2's line, and the load's own list printed it a second time. A chosen
    /// folder's autoexec sets `mat_wireframe 1` with cheats off.
    /// </remarks>
    [Test]
    public void GameFolderChosen_WhoseAutoexecSetsACheatWithCheatsOff_LogsTheRefusalOnce()
    {
        string tf = Path.Combine(_folder, "chosen", "tf");
        Directory.CreateDirectory(Path.Combine(tf, "cfg"));
        File.WriteAllText(Path.Combine(tf, SteamInstall.Recogniser), string.Empty);
        File.WriteAllText(Path.Combine(tf, "cfg", "autoexec.cfg"), "mat_wireframe 1\n");
        using Rig rig = Build();

        _gameFolder = tf;
        rig.Session.GameFolderChosen(tf);

        rig.Window.Status.ShouldNotBeNull().ShouldStartWith(SettingsPresenter.GameFolderSet, Case.Sensitive, "the folder taken");
        rig.Log.Count("Can't use cheat cvar mat_wireframe in multiplayer").ShouldBe(1);
    }

    [Test]
    public void GameFolderDeclined_AtStartup_PutsTheSettingsOwnersWordsInTheStatus()
    {
        using Rig rig = Build();

        rig.Session.GameFolderDeclined();

        rig.Window.Status.ShouldNotBeNullOrEmpty();
        rig.Window.Status.ShouldNotBe("No demo loaded.");
        rig.Session.ShouldAskForGameFolder().ShouldBeFalse("declining once stops the asking");
    }

    // ---- what a load asks ----

    [Test]
    public void AutoPlay_ByTheFlagByTheVariableAndByNeither_SaysWhichAsked()
    {
        using Rig flagged = Build("--autoplay");
        ((ILoadView)flagged.Session).AutoPlay.ShouldBe((true, "--autoplay"));

        using Rig variable = Build();
        _environment[ViewerSession.AutoPlayVariable] = "1";
        ((ILoadView)variable.Session).AutoPlay.ShouldBe((true, ViewerSession.AutoPlayVariable + " is set"));

        using Rig neither = Build();
        ((ILoadView)neither.Session).AutoPlay.Play.ShouldBeFalse();
    }

    [Test]
    public async Task DemoOpened_WithATimescaleOnTheCommandLine_SetsTheTransportsSpeed()
    {
        using Rig rig = Build("+demo_timescale", "2");

        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("fast")).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Transport.Speeds.ShouldBe([2d]);
    }

    [Test]
    public async Task DemoOpened_WithNoTimescaleAsked_LeavesTheSpeedAlone()
    {
        using Rig rig = Build();

        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("plain")).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Transport.Speeds.ShouldBeEmpty();
    }

    [Test]
    public void LoadViewMembers_StatusLoadingAndTheWorld_GoOnToTheWindowAndTheDevice()
    {
        using Rig rig = Build().WithDevice();
        ILoadView load = rig.Session;
        ICameraView camera = rig.Session;

        load.Status = "reading";
        load.Status.ShouldBe("reading");
        load.ReportLoading("Decoding", 0.5);
        load.HideLoading();
        load.ClearWorld();
        camera.Say(null);
        load.Status.ShouldBe(string.Empty, "a null status reads back as empty");
        rig.Session.Presenter.WorldProjected();
        int redraws = rig.Window.Count("Redraw");
        camera.CameraChanged();

        rig.Window.Told.ShouldContain("ReportLoading Decoding");
        rig.Window.Told.ShouldContain("HideLoading");
        rig.Device.Cleared.ShouldBe(1);
        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeTrue();
        (rig.Window.Count("Redraw") - redraws).ShouldBe(1);
    }

    [Test]
    public async Task Scrubbing_WithADemoOpen_ShowsTheMomentAndAsksForARepaint()
    {
        using Rig rig = Build();
        rig.Transport.Scrub(5);
        rig.Window.Count("Redraw").ShouldBe(0, "with no demo a scrub draws nothing");
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("scrubbed")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        int redraws = rig.Window.Count("Redraw");

        rig.Transport.Scrub(40);

        (rig.Window.Count("Redraw") - redraws).ShouldBe(1);
    }

    // ---- the moments ----

    /// <summary>Opening a demo with a death in it lists it, choosing it puts the clock five seconds before, and a demo with none hides the list.</summary>
    [Test]
    public async Task JumpToHighlight_ADeathInTheOpenDemo_IsFiveSecondsBefore()
    {
        byte[] record = new byte[PlayerInfo.RecordBytes];
        "Ann"u8.CopyTo(record);
        BitConverter.GetBytes(101).CopyTo(record, 32);
        GameEventListMessage events = new([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]);
        string path = Path.Combine(_folder, "death.dem");
        byte[] demo = Core.Tests.SyntheticPlayer.DemoOfOnePlayerWithMessagesAt(
            (10, []),
            (1000, [events, new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)101 })]),
            (1200, []));

        // On the map the rig has, the names first, as the writer lays a table out without a server's message.
        DemoCommand names = Core.Tests.SyntheticDemo.Packet(
            Core.Tests.SyntheticDemo.DefaultProtocol, 0, Core.Tests.SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", record)]));
        await File.WriteAllBytesAsync(path, DemoWriter.Write(
            DemoHeader.Parse(demo) with { MapName = Map, PlaybackTicks = 1200 }, [names, .. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes))])).ConfigureAwait(false);
        using Rig rig = Build();

        (await rig.Session.Presenter.LoadDemoAsync(path).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Window.Told.ShouldContain("ShowHighlights 0 True", "a plain death is not worth a look by itself");
        rig.Session.FilterHighlights(HighlightsPresenter.Kinds.Count - 1, "ann");

        rig.Window.Told[^1].ShouldBe("ShowHighlights 1 True");
        rig.Session.HighlightRow(0).ShouldBe(new HighlightRow("0:15", "Ann died"));
        rig.Session.JumpToHighlight(0);
        rig.Log.Count($"{HighlightsPresenter.JumpedTo}Ann died; now at tick {1000 - 333}, watching 1").ShouldBe(1, "what the clock and the camera say after it");

        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("quiet")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Window.Told.ShouldContain("ShowHighlights 0 False");
    }

    // ---- the playlist ----

    [Test]
    public void AddToLibrary_AFolderOfTwoDemos_ShowsTwoRowsThenSaysTheCount()
    {
        WriteDemo("alpha");
        WriteDemo("beta");
        using Rig rig = Build();

        rig.Session.AddToLibrary(string.Empty, _folder);

        rig.Window.Told.TakeLast(2).ShouldBe(["ShowPlaylist 2", "Status: 2 demos."]);
        rig.Session.PlaylistRow(0).ShouldNotBeNull().Name.ShouldBe("alpha.dem");
        rig.Session.PlaylistRow(1).ShouldNotBeNull().Path.ShouldBe(Path.Combine(_folder, "beta.dem"));
        rig.Session.PlaylistRow(2).ShouldBeNull();
    }

    [Test]
    public void FilterLibrary_ToOneName_ShowsOneRowAndLeavesTheStatus()
    {
        WriteDemo("alpha");
        WriteDemo("beta");
        using Rig rig = Build();
        rig.Session.AddToLibrary(string.Empty, _folder);
        string? status = rig.Window.Status;

        // The whole name: the filter searches the folder too, whose name here is random and has held "bet".
        rig.Session.FilterLibrary("beta.dem");

        rig.Window.Told[^1].ShouldBe("ShowPlaylist 1");
        rig.Session.PlaylistRow(0).ShouldNotBeNull().Name.ShouldBe("beta.dem");
        rig.Window.Status.ShouldBe(status);
    }

    // ---- export and compile ----

    [Test]
    public void OfferExport_WithNoDemoOpen_SaysToOpenOneAndOffersNothing()
    {
        using Rig rig = Build();

        rig.Session.OfferExport().ShouldBeNull();

        rig.Window.Status.ShouldBe("Open a demo first.");
        rig.Session.FileWork.Result.ShouldBe("Open a demo first.");
        rig.Log.Count("[viewer] export: pressed with no demo open").ShouldBe(1);
    }

    [Test]
    public async Task Export_ThenCompile_SayWhatEachIsDoingThenWhatItDidAndRebuildTheSameBytes()
    {
        string demo = WriteDemo("round");
        string text = Path.Combine(_folder, "round.txt");
        string rebuilt = Path.Combine(_folder, "rebuilt.dem");
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Session.OfferExport().ShouldBe("round.txt");
        rig.Session.Export(text);
        string exported = await rig.Session.FileWork.ConfigureAwait(false);
        ViewerSession.OfferCompile(text).ShouldBe("round.dem");
        rig.Session.Compile(text, rebuilt);
        string compiled = await rig.Session.FileWork.ConfigureAwait(false);

        rig.Window.Told.ShouldContain("Status: Exporting round.dem...");
        rig.Window.Told.ShouldContain("Status: Compiling round.txt...");
        exported.ShouldStartWith("Exported ");
        compiled.ShouldStartWith("Compiled ");
        rig.Window.Status.ShouldBe(compiled);
        rig.Log.Count("[viewer] " + exported).ShouldBe(1);
        rig.Log.Count($"[viewer] compile: {text} to {rebuilt}").ShouldBe(1);
        (await File.ReadAllBytesAsync(rebuilt).ConfigureAwait(false)).ShouldBe(await File.ReadAllBytesAsync(demo).ConfigureAwait(false));
    }

    /// <summary>A damaged demo opens mended and says so, and its mended copy is a new file that needs no mending (D309).</summary>
    [Test]
    public async Task SaveMended_OfADemoTwoServersWrote_WritesACopyThatIsWhole()
    {
        string damaged = Path.Combine(_folder, "lan.dem"), copy = Path.Combine(_folder, "copy.dem");
        byte[] bytes = Core.Tests.TwoWriterDemo.Bytes(-1);

        // The header's map (`demoheader_t.mapname`): the one this folder has.
        bytes.AsSpan(536, 260).Clear();
        System.Text.Encoding.ASCII.GetBytes(Map).CopyTo(bytes, 536);
        await File.WriteAllBytesAsync(damaged, bytes).ConfigureAwait(false);
        using Rig rig = Build();
        rig.Session.OfferMended().ShouldBeNull();
        rig.Window.Status.ShouldBe("Open a demo first.");

        (await rig.Session.Presenter.LoadDemoAsync(damaged).ConfigureAwait(false)).Message.ShouldContain("(mended: 1 byte of its load data lost");
        rig.Session.OfferMended().ShouldBe("lan-mended.dem");
        rig.Session.SaveMended(copy);
        (await rig.Session.FileWork.ConfigureAwait(false)).ShouldStartWith($"Saved {copy}: mended: 1 byte");

        rig.Session.SaveMended(copy);
        (await rig.Session.FileWork.ConfigureAwait(false)).ShouldStartWith("Failed: ", customMessage: "a file that is there is left alone");

        (await rig.Session.Presenter.LoadDemoAsync(copy).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.OfferMended().ShouldBeNull();
        rig.Window.Status.ShouldBe(ViewerPresenter.NeedsNoMending);
    }

    /// <remarks>
    /// **The path a dialog returned is logged as the work starts** (B558): a UI test whose save dialog stayed open after OK
    /// left the viewer's log with the press and nothing after it, so whether the dialog ever answered was unreadable. The
    /// press alone, with no dialog answer, is the control: it logs the press and no path.
    /// </remarks>
    [Test]
    public async Task Export_AfterTheDialogAnswers_LogsThePathItWritesTo()
    {
        string demo = WriteDemo("round");
        string text = Path.Combine(_folder, "round.txt");
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Session.OfferExport();
        rig.Log.Count("[viewer] export: to ").ShouldBe(0);

        rig.Session.Export(text);
        await rig.Session.FileWork.ConfigureAwait(false);

        rig.Log.Count("[viewer] export: to " + text).ShouldBe(1);
    }

    [Test]
    public async Task Compile_AFileThatIsNotThere_SaysFailedRatherThanThrowing()
    {
        using Rig rig = Build();

        rig.Session.Compile(Path.Combine(_folder, "absent.txt"), Path.Combine(_folder, "out.dem"));
        string result = await rig.Session.FileWork.ConfigureAwait(false);

        result.ShouldStartWith("Failed: ");
        rig.Window.Status.ShouldBe(result);
    }

    // ---- the capture ----

    private static void Frames(ViewerSession session, int count)
    {
        for (int frame = 0; frame < count; frame++)
        {
            session.RenderFrame().ShouldBeTrue();
        }
    }

    [Test]
    public async Task RenderFrame_OnACaptureRun_SeeksToTheTickThenCapturesOnceAndCloses()
    {
        string shot = Path.Combine(_folder, "out.png");
        using Rig rig = Build(WriteDemo("shot"), "--shot", shot, "--tick", "40").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 44);
        rig.Device.Captured.ShouldBeEmpty("forty frames settle before the opening state, and forty-five more before the shot");
        Frames(rig.Session, 60);

        rig.Transport.ShownTicks.ShouldContain(40);
        rig.Session.PlaybackPosition.ShouldBe(40d, "the clock too, not just the transport: a reprojection re-reads the moment from it");
        rig.Log.Count("[viewer] opening state applied at tick 40").ShouldBe(1);
        rig.Log.Count("[viewer] first frame after the opening state draws the camera placed at tick 40").ShouldBe(1);
        rig.Device.Captured.ShouldBe([shot]);
        rig.Window.Count("Close posted").ShouldBe(1);
    }

    /// <remarks>
    /// **A shot taken with cheats records `sv_cheats`, though it is replicated** (B811 review 7, Fable): without it `--like`
    /// replays the shot's cheats with cheats off and every one is refused. The control: a cheat ConVar recorded beside it.
    /// </remarks>
    [Test]
    public async Task RenderFrame_OnACaptureRunWithCheats_RecordsSvCheatsInTheSidecar()
    {
        string shot = Path.Combine(_folder, "out.png");
        using Rig rig = Build(WriteDemo("shot"), "--shot", shot, "--tick", "40", "+sv_cheats", "1", "+mat_fullbright", "1").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 104);

        System.Text.Json.Nodes.JsonObject convars = System.Text.Json.Nodes.JsonNode.Parse(
            await File.ReadAllTextAsync(shot + ".json").ConfigureAwait(false))!["convars"]!.AsObject();
        convars["mat_fullbright"]!.GetValue<string>().ShouldBe("1", "the control: the cheat it admitted");
        convars["sv_cheats"]!.GetValue<string>().ShouldBe("1");
    }

    /// <remarks>
    /// **A shot records a ConVar at its declared default where the viewer starts it at another** (B1084's review): the smooth lightmaps and the threaded bones
    /// are declared 0, as TF2 declares them, and are on here, so a shot with either off replayed with it on. The control: one left alone is recorded too, as it
    /// differs from what is declared.
    /// </remarks>
    [Test]
    public async Task RenderFrame_WithAConVarTurnedBackToItsDeclaredDefault_RecordsIt()
    {
        string shot = Path.Combine(_folder, "out.png");
        using Rig rig = Build(WriteDemo("shot"), "--shot", shot, "--tick", "40", "+r_lightmap_bicubic", "0").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 104);

        System.Text.Json.Nodes.JsonObject convars = System.Text.Json.Nodes.JsonNode.Parse(
            await File.ReadAllTextAsync(shot + ".json").ConfigureAwait(false))!["convars"]!.AsObject();
        convars["cl_threaded_bone_setup"]!.GetValue<string>().ShouldBe("1", "the control");
        convars["r_lightmap_bicubic"].ShouldNotBeNull().GetValue<string>().ShouldBe("0");
    }

    /// <summary>A config's `toggle` starts from the value in force, not from the declared one (B1084's review).</summary>
    [Test]
    public void LoadUserConfig_AToggleOfTheSmoothLightmaps_TurnsThemOff()
    {
        using Rig rig = BuildWithAutoexec("toggle r_lightmap_bicubic\n");

        rig.Settings.Current.BicubicLightmap.ShouldBeFalse();
    }

    [TestCase("Debug")]
    [TestCase("Release")]
    public async Task RenderFrame_OnACaptureRun_WritesTheD226SidecarBesideTheShotInEveryBuild(string build)
    {
        _hostBuild = build;
        string shot = Path.Combine(_folder, "out.png");
        string demo = WriteDemo("shot");
        using Rig rig = Build(demo, "--shot", shot, "--tick", "40", "+mat_phong", "0").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 104);

        System.Text.Json.Nodes.JsonObject json =
            System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(shot + ".json").ConfigureAwait(false))!.AsObject();
        json["side"]!.GetValue<string>().ShouldBe("viewer");
        json["demo"]!.GetValue<string>().ShouldBe("shot.dem");
        json["demoSha256"]!.GetValue<string>().ShouldBe(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(demo).ConfigureAwait(false))));
        json["map"]!.GetValue<string>().ShouldBe(Map);
        json["tick"]!.GetValue<int>().ShouldBe(40);
        json["camera"].ShouldBeNull("this device holds no world, so no frame handed it a camera: null, not a guess");
        json["viewport"]!.ToJsonString().ShouldBe($"[{rig.Window.Viewport.Width},{rig.Window.Viewport.Height}]");
        json["args"]!.AsArray().Select(arg => arg!.GetValue<string>()).ShouldBe(
            ["shot.dem", "--shot", "out.png", "--tick", "40", "+mat_phong", "0"], "no user paths: file names only");
        json["convars"]!["mat_phong"]!.GetValue<string>().ShouldBe("0", "read back, so the +cvar given is the value recorded");
        json["convars"]!.AsObject().ContainsKey("mat_specular").ShouldBeFalse("at its default 1, so not recorded");
        json["gitSha"]!.GetValue<string>().ShouldEndWith("-dirty");
        _dirtyReads.ShouldBe(1, "read once, at the shot");
        (await File.ReadAllLinesAsync(shot + ".json").ConfigureAwait(false)).ShouldContain(line => line.Contains("\"+mat_phong\"", StringComparison.Ordinal));
        json["like"].ShouldBeNull();
    }

    /// <remarks>
    /// The sidecar's camera is the one a device holding a world was handed, carried (B243): the session rig's own device
    /// holds none, so a frame is drawn over one that does, the route `LastViewing_AfterAFrame_IsTheCameraTheDeviceWasGiven`
    /// proves is the presenter's.
    /// </remarks>
    [Test]
    public async Task RenderFrame_OnACaptureRunAfterAFrameWithAWorld_WritesTheCameraTheDeviceWasGiven()
    {
        string shot = Path.Combine(_folder, "out.png");
        using Rig rig = Build(WriteDemo("shot"), "--shot", shot, "--tick", "40").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        FakeViewerDevice world = new();
        rig.Session.Presenter.UploadCameraOver(world, new FakeFrameDevice(), flyTicks: 0, exposureSeconds: 0f, surfaceColours: false);

        Frames(rig.Session, 104);

        FreeCamera handed = world.Camera.Camera.ShouldNotBeNull();
        System.Text.Json.Nodes.JsonObject json =
            System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(shot + ".json").ConfigureAwait(false))!.AsObject();
        json["camera"]!.AsArray().Select(n => n!.GetValue<float>()).ShouldBe(
            [handed.Origin.X, handed.Origin.Y, handed.Origin.Z, handed.Angles.Pitch, handed.Angles.Yaw]);
        json["camera"]!.AsArray().ShouldContain(n => n!.GetValue<float>() != 0f, "a camera of zeros could not tell a carried one from a default");
    }

    [Test]
    public async Task RenderFrame_LikeASidecarOfAnotherDemo_WarnsAndNotesItButStillShoots()
    {
        string shot = Path.Combine(_folder, "out.png");
        string like = Path.Combine(_folder, "tf2.png.json");
        await File.WriteAllTextAsync(
            like,
            """{ "demo": "shot.dem", "demoSha256": "00", "tick": 40, "camera": [0, 0, 0, 0, 0], "viewport": [8, 8] }""")
            .ConfigureAwait(false);
        using Rig rig = Build(WriteDemo("shot"), "--like", like, "--shot", shot, "--tick", "40").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 104);

        rig.Device.Captured.ShouldBe([shot]);
        rig.Log.Count("is not the demo tf2.png.json was taken of").ShouldBe(1);
        System.Text.Json.Nodes.JsonObject json =
            System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(shot + ".json").ConfigureAwait(false))!.AsObject();
        json["notes"]!.GetValue<string>().ShouldContain("demoSha256 00");
        json["like"]!["file"]!.GetValue<string>().ShouldBe("tf2.png.json");
    }

    [TestCase("Debug", true)]
    [TestCase("Release", false)]
    public async Task CaptureViewportToFile_TheScreenshotKey_WritesASidecarOnlyInADebugBuild(string build, bool written)
    {
        _hostBuild = build;
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = _folder }, 0.5, WriteDemo("key")).WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Session.CaptureViewportToFile();

        string png = rig.Device.Captured.ShouldHaveSingleItem();
        Path.GetDirectoryName(png).ShouldBe(_folder);
        File.Exists(png + ".json").ShouldBe(written);
    }

    [Test]
    public async Task CaptureViewportToFile_PastTheLimit_PrunesAShotWithItsSidecarAndKeepsAKeptShotsSidecar()
    {
        // One more old shot than the limit, each with its sidecar: the oldest must go, PNG and sidecar together.
        List<string> old = [];

        for (int age = 0; age <= Captures.Kept; age++)
        {
            string png = Path.Combine(_folder, Captures.Name(new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Local).AddMinutes(age)));
            await File.WriteAllBytesAsync(png, [1]).ConfigureAwait(false);
            await File.WriteAllTextAsync(png + ".json", "{}").ConfigureAwait(false);
            old.Add(png);
        }

        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, ScreenshotFolder = _folder }, 0.5, WriteDemo("prune")).WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Session.CaptureViewportToFile();

        File.Exists(old[0]).ShouldBeFalse("the oldest is past the limit");
        File.Exists(old[0] + ".json").ShouldBeFalse("a pruned shot leaves no orphan sidecar");
        File.Exists(old[^1]).ShouldBeTrue();
        File.Exists(old[^1] + ".json").ShouldBeTrue("a kept shot keeps its sidecar");
    }

    [Test]
    public async Task RenderFrame_OnACaptureRunWhileThePostProcessingWalks_WaitsAndSaysWhatItWaitsOn()
    {
        using Rig rig = Build(WriteDemo("walks"), "--shot", Path.Combine(_folder, "out.png")).WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        Frames(rig.Session, 44);
        rig.Device.PostProcessingSettled = false;

        Frames(rig.Session, 200);

        rig.Device.Captured.ShouldBeEmpty();
        rig.Log.Count("[viewer] capture waiting on post-processing: bloom 1.00 of 0.50").ShouldBeGreaterThan(0);
        rig.Log.Count("capture waiting on post-processing").ShouldBeLessThan(5, "said once a second, not once a frame");

        rig.Device.PostProcessingSettled = true;
        Frames(rig.Session, 60);

        rig.Device.Captured.Count.ShouldBe(1);
    }

    /// <remarks>
    /// B753: a held freeze frame draws no world (`CFreezeFrameView::Draw`, viewrender.cpp:5192), so the post-processing it
    /// would wait on never moves again; a `--shot` inside one waited for ever. The held picture is final, and is taken.
    /// </remarks>
    [Test]
    public async Task RenderFrame_OnACaptureRunInAHeldFreezeFrame_TakesTheShotWithoutWaiting()
    {
        using Rig rig = Build(WriteDemo("held"), "--shot", Path.Combine(_folder, "out.png")).WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        Frames(rig.Session, 44);
        rig.Device.PostProcessingSettled = false;
        rig.Device.ShowingFreezeFrame = true;

        Frames(rig.Session, 60);

        rig.Device.Captured.Count.ShouldBe(1);
    }

    [Test]
    public void RenderFrame_OnACaptureRunWhoseDemoNeverComes_GivesUpAfterItsPatienceAndWritesNothing()
    {
        using Rig rig = Build("--shot", Path.Combine(_folder, "out.png")).WithDevice();

        Frames(rig.Session, 30_000);
        rig.Window.Count("Close").ShouldBe(0);
        Frames(rig.Session, 2);

        rig.Log.Count("[viewer] no demo loaded after 30000 frames, so --shot wrote nothing").ShouldBe(1);
        rig.Device.Captured.ShouldBeEmpty();
        rig.Window.Count("Close posted").ShouldBe(1);
    }

    [Test]
    public async Task RenderFrame_WithColoursAndFirstPersonAsked_TicksTheColoursItemWhenTheOpeningStateApplies()
    {
        using Rig rig = Build(WriteDemo("colours"), "--colours", "--tick", "7");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 60);

        rig.Window.Told.ShouldContain("ShowSurfaceColours True");
        rig.Log.Count("surface colours on").ShouldBe(1, "the tick reports back as a click would");
        rig.Log.Count("opening state applied at tick 7").ShouldBe(1);
        rig.Window.Count("Close").ShouldBe(0, "no shot was asked for, so nothing closes");
    }

    [Test]
    public async Task RenderFrame_WithSeekThroughSet_VisitsThoseTicksBeforeItsOwn()
    {
        using Rig rig = Build(WriteDemo("through"), "--tick", "9");
        _environment["TF2VIEW_SEEK_THROUGH"] = "600 50";
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        int shownBefore = rig.Transport.ShownTicks.Count;

        Frames(rig.Session, 60);

        rig.Transport.ShownTicks.Skip(shownBefore).Take(3).ShouldBe([600, 50, 9]);
        rig.Log.Lines.Where(static line => line.StartsWith("[viewer] opening state", StringComparison.Ordinal)).ShouldBe(
        [
            "[viewer] opening state sought through tick 600",
            "[viewer] opening state sought through tick 50",
            "[viewer] opening state applied at tick 9",
        ]);
    }

    [Test]
    public void CaptureViewport_ABlankPath_IsRefused()
    {
        using Rig rig = Build().WithDevice();

        Should.Throw<ArgumentException>(() => rig.Session.CaptureViewport(" "));

        rig.Device.Captured.ShouldBeEmpty();
    }

    // ---- the measurement ----

    [Test]
    public async Task RenderFrame_OnAMeasureRun_PrintsTheSecondsTheFramesAndTheirMeanThenCloses()
    {
        // Every frame takes the fixed clock's half second, so two seconds of playback is four counted frames.
        using Rig rig = Build(WriteDemo("measured"), "--measure", "2", "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        for (int frame = 0; frame < 20 && rig.Window.Count("Close") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        string printed = rig.Out.ToString();
        printed.ShouldContain("measured 2 seconds of playback, ");
        printed.ShouldContain("; 4 frames, mean 500.00 ms");
        printed.ShouldContain("  phases, mean ms: sound ");
        rig.Window.Count("Close posted").ShouldBe(1);
    }

    [Test]
    public async Task RenderFrame_OnAMeasureRunWithAnOpeningTick_CountsNoFrameBeforeTheSeekAndTheOneAfterIt()
    {
        // Finding 82: the opening seek and the frame whose interval holds its tail are not playback. Every frame is the
        // fixed clock's half second, so two seconds is four counted frames, and the close comes two frames after the seek.
        using Rig rig = Build(WriteDemo("opened"), "--measure", "2", "--autoplay", "--tick", "7");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        int frames = 0;
        int? appliedAt = null;

        for (; frames < 200 && rig.Window.Count("Close") == 0; frames++)
        {
            rig.Session.RenderFrame();
            appliedAt ??= rig.Log.Count("opening state applied at tick 7") > 0 ? frames : null;
        }

        appliedAt.ShouldNotBeNull();
        // A seek to 7 poses its few ticks in the call that asks (B876: no TF2 skip walk spreads it), so it is applied in the
        // seek's own frame; the frame after is the one not counted, its interval holding the seek's tail.
        frames.ShouldBe(appliedAt.Value + 2 + 4, "the frame it is applied in, the uncounted one, then four counted");
        rig.Out.ToString().ShouldContain("; 4 frames, mean 500.00 ms");
        rig.Out.ToString().ShouldContain(", between ");
    }

    [Test]
    public async Task RenderFrame_OnAMeasureRunWithThenSeek_PrintsPlaybackThenPausesSeeksAndMeasuresAgain()
    {
        using Rig rig = Build(WriteDemo("twice"), "--measure", "1", "--then-seek", "300", "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        // A budget the seek's pre-roll fits in: it poses every tick from the demo's start, eight a frame (D270).
        for (int frame = 0; frame < 400 && rig.Window.Count("Close") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        string printed = rig.Out.ToString();
        printed.ShouldContain("measured 1 seconds of playback, ");
        printed.ShouldContain("measured 1 seconds paused at 300 after the seek, ");
        printed.IndexOf("of playback", StringComparison.Ordinal).ShouldBeLessThan(printed.IndexOf("paused at 300", StringComparison.Ordinal));
        rig.Transport.Playing.ShouldBeFalse();
        rig.Transport.ShownTicks.ShouldContain(300);
        rig.Window.Count("Close posted").ShouldBe(1);
    }

    /// <summary>
    /// The session turns rewind on, not a test's setter (D246): its opening and a step back after it each pose their window
    /// and show their tick. (B876: TF2's skip walk, which the opening took and the step back did not, is superseded.)
    /// </summary>
    [Test]
    public async Task RenderFrame_AStepBackAfterTheOpening_ShowsItsTick()
    {
        using Rig rig = Build(WriteDemo("back"), "--measure", "1", "--tick", "300", "--then-seek", "100", "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        for (int frame = 0; frame < 200 && rig.Window.Count("Close") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Log.Count("ticks before 300 ").ShouldBe(1, "the control: the opening seek poses its window");
        rig.Transport.ShownTicks.ShouldContain(100);
        rig.Log.Count("ticks before 100 ").ShouldBe(1, "the step back poses its own window, one frame a tick (D270)");
    }

    /// <summary>The session's own frames are what a skip spreads over (B708): this is what makes every other skip test here mean anything.</summary>
    [Test]
    public void Construct_AnySession_SpreadsASkipOverItsFrames()
    {
        using Rig rig = Build();

        rig.Session.Presenter.SkipsAcrossFrames.ShouldBeTrue();
    }

    /// <remarks>
    /// `_Host_RunFrame` runs the read that reaches the target and then renders it: the frame it lands on is the tick asked for, not that tick
    /// plus the frame's time, and a `--shot` and `--measure` take it from there.
    /// </remarks>
    [Test]
    public async Task RenderFrame_ASkipWhilePlaying_LandsOnTheTickAskedFor()
    {
        using Rig rig = Build(WriteDemo("landing"), "--autoplay", "--tick", "700");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        for (int frame = 0; frame < 200 && (rig.Session.Presenter.Skipping || !rig.Transport.ShownTicks.Contains(700)); frame++)
        {
            rig.Session.RenderFrame();
        }

        rig.Transport.ShownTicks.ShouldContain(700, "the control: the opening sought it");
        rig.Session.Presenter.Skipping.ShouldBeFalse("the control: it has landed");
        rig.Transport.LastShownTick.ShouldBe(700, "the frame it landed on has not moved the clock past it");

        rig.Session.RenderFrame();

        rig.Transport.LastShownTick.ShouldBeInRange(701, 707, "and the next frame plays on from there by at most one frame's time");
    }

    [Test]
    public async Task RenderFrame_WithoutAShot_TheOpeningLandingClearsAfterTheSkip()
    {
        using Rig rig = Build(WriteDemo("noshot"), "--tick", "700");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        // Until it lands and a frame after it: the landing poses every tick from the demo's start, a frame at a time (D270).
        Frames(rig.Session, 30);

        for (int frame = 0; frame < 400 && rig.Session.Presenter.Skipping; frame++)
        {
            rig.Session.RenderFrame();
        }

        Frames(rig.Session, 2);

        rig.Log.Count("opening state applied at tick 700").ShouldBe(1);
    }

    /// <summary>
    /// B1001: `--first-person` is on while the opening's seek plays its window, so what the window lights and poses is what
    /// those eyes see; put on at the landing, every player was met there first and took a neighbour's light.
    /// </summary>
    /// <param name="keyPressed">Whether the user takes another camera on the seek's first frame, which then stands.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RenderFrame_WithFirstPersonAsked_TheOpeningsWindowIsSeenThroughThoseEyes(bool keyPressed)
    {
        using Rig rig = Build(WriteDemo("eyes"), "--tick", "700", "--first-person");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();
        List<bool> eyes = [];

        for (int frame = 0; frame < 400 && rig.Log.Count("opening state applied at tick 700") == 0; frame++)
        {
            rig.Session.RenderFrame();

            if (rig.Session.Presenter.Skipping)
            {
                if (keyPressed && eyes.Count == 0)
                {
                    rig.Session.Presenter.Camera.EnterCamera(CameraMode.ThirdPerson);
                }

                eyes.Add(rig.Session.Presenter.Camera.FirstPerson);
            }
        }

        eyes.ShouldNotBeEmpty("the control: the seek took frames");

        if (keyPressed)
        {
            rig.Session.Presenter.Camera.Mode.ShouldBe(CameraMode.ThirdPerson, "the camera chosen during the seek stands");
            return;
        }

        eyes.ShouldAllBe(static inEyes => inEyes);
        rig.Log.Count("first person on").ShouldBe(1, "entered once, at the landing");
        rig.Session.Presenter.Camera.Mode.ShouldBe(CameraMode.FirstPerson);
    }

    /// <summary>`TF2VIEW_PLAY_SHOTS` reads the back buffer on a skip's frames too, paused or not: the walk's only instrument of what it drew.</summary>
    [Test]
    public async Task RenderFrame_APlayShotAtATickOnASkipsWay_IsCapturedWhilePaused()
    {
        string demo = WriteDemo("walked");

        _environmentAtStart = new(StringComparer.Ordinal) { ["TF2VIEW_PLAY_SHOTS"] = $"{_folder} 0" };

        using Rig rig = Build(demo, "--tick", "700").WithDevice();
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        Frames(rig.Session, 60);

        rig.Transport.Playing.ShouldBeFalse("the control: no frame here played");
        rig.Device.Captured.Count.ShouldBe(1);
    }

    /// <summary>Records what a frame asked of the sound device.</summary>
    private sealed class AskedSink : IAudioSink
    {
        public float MasterGain { get; set; } = 1f;

        public int Reclaims { get; private set; }

        public int Silences { get; private set; }

        /// <summary>The entity of each sound started, in order.</summary>
        public List<int> Started { get; } = [];

        /// <summary>The mixer handed over, which asks for a mix by name (B1019).</summary>
        public SoundMixer? Mixer { get; private set; }

        public void MixBy(SoundMixer? mixer) => Mixer = mixer;

        /// <summary>The room effect handed over (B1020).</summary>
        public RoomEffect? Room { get; private set; }

        public void HearIn(RoomEffect? room, (float X, float Y, float Z) listener, int? viewEntity) => Room = room;

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            Started.Add(entity);

            return 0;
        }

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetGain(int entity, int channel, float gain) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public void SilenceAll() => Silences++;

        public int Reclaim() => Reclaims++;

        public void Silence(int entity, int channel)
        {
            // Nothing is held.
        }

        public int Silence(int entity, int channel, SoundSample sample) => 0;
    }

    /// <remarks>
    /// `_Host_RunFrame_Sound` (engine.dll FUN_18002fbe0) has no skip test, so losing focus mutes through a skip (`snd_mute_losefocus`), and
    /// what is playing keeps following the ears. **But the move is the landing's**: taken here, the landing would not see it was a jump, and
    /// what is in flight would go on over the new place.
    /// </remarks>
    [Test]
    public async Task PlaySoundsOver_DuringASkip_FollowsFocusAndLeavesTheJumpToTheLanding()
    {
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("heard")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        AskedSink sink = new();
        FreeCamera ears = new() { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f) };

        // A schedule's first call is the demo's `StartPlayback`, which stops everything (B550): the demo's opening move takes it.
        rig.Session.Presenter.FinishSkip();
        rig.Session.Presenter.PlaySoundsOver(sink, () => ears, static () => null, 100, focused: true);
        int reclaims = sink.Reclaims;
        int silences = sink.Silences;

        // Behind, so the landing is a reload — the skip that stops what plays; one ahead keeps it playing (B550).
        rig.Transport.Scrub(50);
        rig.Session.Presenter.Skipping.ShouldBeTrue("the control: the scrub began a walk");

        rig.Session.Presenter.PlaySoundsOver(sink, () => ears, static () => null, 50, focused: false);
        rig.Session.Presenter.PlaySoundsOver(sink, () => null, static () => null, 50, focused: false);

        sink.MasterGain.ShouldBe(0f, "snd_mute_losefocus ships at 1");
        sink.Reclaims.ShouldBe(reclaims + 1, "the frame with ears followed them");
        sink.Silences.ShouldBe(silences, "a frame of a skip starts and stops nothing");

        rig.Session.Presenter.FinishSkip();
        rig.Session.Presenter.PlaySoundsOver(sink, () => ears, static () => null, 50, focused: true);

        sink.MasterGain.ShouldBe(1f);
        sink.Silences.ShouldBe(silences + 1, "the landing took the jump back, and silenced what was in flight");
    }

    /// <summary>
    /// **Played on from a seek, the death cam keeps its chase distance** (B876 review 9, Fable H1): a point-of-view recorder
    /// dead from tick 50, watched in his death cam through the session's own camera; scrubbed to 300, then played on. The
    /// death cam backs off its corpse by 48 units a second (`CalcDeathCamView`'s `m_flObserverChaseDistance`,
    /// `c_tf_player.cpp:7177`) up to 96, so each played frame's chase distance is the last one's plus 48 times its demo
    /// seconds, capped — the window's pre-roll had it at 96 already. The controls: the frames move the playback on, and the
    /// distance is off its 16-unit minimum.
    /// </summary>
    [Test]
    public async Task RenderFrame_PlayingOnFromASeekInADeathCam_TheDeathCamKeepsItsChaseDistance()
    {
        using Rig rig = Build().WithDevice();
        string demo = await WriteDemoBesideTheMap("deathcam",Core.Tests.SyntheticPlayer.DemoOfADeathCam(1000f, deathTick: 50, lastTick: 1000), 1000).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();

        for (int frame = 0; frame < 5; frame++)
        {
            rig.Session.RenderFrame();
            rig.Session.Presenter.FinishSkip();
        }

        DemoMoments whole = rig.Session.Presenter.Client.ShouldNotBeNull();
        rig.Transport.Scrub(300);
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);

        List<(double Tick, System.Numerics.Vector3 Eye)> eyes = [];

        for (int frame = 0; frame < 20; frame++)
        {
            rig.Session.RenderFrame();

            // The frame's own camera, asked again at the frame's tick: the view computed once a frame hands it back (`Eye`).
            FreeCamera viewing = rig.Session.Presenter.Camera.ViewCameraNow(0d);

            eyes.Add((rig.Session.PlaybackPosition.ShouldNotBeNull(), new System.Numerics.Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z)));
        }

        for (int frame = 1; frame < eyes.Count; frame++)
        {
            eyes[frame].Tick.ShouldBeGreaterThan(eyes[frame - 1].Tick, $"the control: frame {frame} moved the playback on");
        }

        // Facing +X over his own place at x 1000 (no killer, no corpse, no wall), the eye is the chase distance behind it.
        for (int frame = 1; frame < eyes.Count; frame++)
        {
            double seconds = (eyes[frame].Tick - eyes[frame - 1].Tick) * whole.IntervalPerTick;
            float was = 1000f - eyes[frame - 1].Eye.X;

            (1000f - eyes[frame].Eye.X).ShouldBe((float)Math.Min(was + (seconds * 48d), 96d), 0.01f, $"frame {frame} backed off by its {seconds:0.0000} s; {string.Join(", ", eyes.Select(static eye => $"{eye.Tick:0.00}:{1000f - eye.Eye.X:0.00}"))}");
        }

        (1000f - eyes[^1].Eye.X).ShouldBeGreaterThan(16f, "the control: off its minimum");
    }

    /// <summary>
    /// **Paused at T, the in-eye camera is the same reached by playing or by a seek** (B876 fix 10, item 4; D270): a SourceTV
    /// recording of one player moving a unit in x a tick, sent every third tick (2, 5, … 218, 221, …), watched in his eyes
    /// through the session's own camera (`SpectatorView` → `PlayersAt( tick, into, interpolating )`). Played from 200 three
    /// frames to 220.001 and paused, against a paused seek to 220: both eyes are 218, the newest packet's — the network
    /// sample, as a paused frame takes (B399). The control: a played frame interpolates, seven ticks behind the drawn tick
    /// (eight behind the client tick, which runs one ahead of it) and between packets. So the lead's shots (a paused seek against a played frame) differed by pause, not by the seek.
    /// </summary>
    [Test]
    public async Task RenderFrame_InEyePausedAfterPlayingAndPausedBySeek_DrawTheSameEye()
    {
        using Rig rig = Build().WithDevice();

        // With the `dem_synctick` a real recording carries: without it the host reads the whole file in its first frame and
        // stops (`DemoPlayback.AdvanceTo`), so the eyes it places sit at the last packet, 602. And with a model and each
        // packet's `net_Tick`: the host interpolates only an entity with a model (`C_BaseEntity::ShouldInterpolate`), and
        // without the server's tick every sample is stamped alike, so either way a played frame draws the network sample.
        byte[] unsynced = Core.Tests.SyntheticPlayer.DemoOverTicks(
            0.015f,
            "models/player/soldier.mdl",
            [.. Enumerable.Range(0, 201).Select(static step => (2 + (3 * step), (float)(2 + (3 * step)), 0f))]);
        byte[] synced = DemoWriter.Write(
            DemoHeader.Parse(unsynced.AsSpan(0, DemoHeader.SizeBytes)), Core.Tests.SyntheticDemo.Synced(unsynced));
        string demo = await WriteDemoBesideTheMap("ineye", synced, 602).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();

        for (int frame = 0; frame < 5; frame++)
        {
            rig.Session.RenderFrame();
            rig.Session.Presenter.FinishSkip();
        }

        rig.Transport.Scrub(200);
        rig.Session.Presenter.FinishSkip();
        rig.Session.RenderFrame();
        rig.Session.Presenter.Camera.Spectate(1, autoDirector: false);
        rig.Session.Presenter.Camera.EnterFirstPerson().ShouldBeTrue("the control: in his eyes");
        rig.Transport.PressPlayPause(true);

        List<(double Tick, float Eye)> played = [];

        // Each played frame moves the clock 0.1 s (`Host_FilterTime`'s cap over the rig's half-second frames). Run with the
        // whole class, the first frames after play did not move it (measured; the cause not found), so frames run until the
        // clock reaches 220, each move 6.667 ticks from 200 wherever it starts.
        for (int frame = 0; frame < 400 && (played.Count == 0 || played[^1].Tick < 219.99d); frame++)
        {
            rig.Session.RenderFrame();

            double now = rig.Session.PlaybackPosition.ShouldNotBeNull();

            if (now > 200.001d && (played.Count == 0 || now > played[^1].Tick))
            {
                played.Add((now, InEyeX(rig)));
            }
        }

        rig.Transport.PressPlayPause(false);
        rig.Session.RenderFrame();

        double pausedAt = rig.Session.PlaybackPosition.ShouldNotBeNull();
        float paused = InEyeX(rig);

        rig.Transport.Scrub(220);
        rig.Session.Presenter.FinishSkip();
        rig.Session.RenderFrame();

        float sought = InEyeX(rig);

        pausedAt.ShouldBe(220d, 0.01d, "the control: the frames played to 220");
        rig.Session.PlaybackPosition.ShouldBe(220d, "the control: the seek landed");

        // Playing, the eye is the interpolated origin at curtime minus the interpolation amount. Derived by hand:
        // - amount: `TICKS_TO_TIME( TIME_TO_TICKS( 0.1 ) + 1 )` (`c_baseentity.cpp:5916-5938`), cl_interp 0.1 s over
        //   0.015 s ticks rounding 6.667 to 7, plus one: 8 ticks;
        // - stamps: no `m_flSimulationTime`, so each sample is stamped at the read's curtime (`GetLastChangeTime`,
        //   `:5982`), its `net_Tick`: packet N at N, where his x is N;
        // - curtime: `ClientTick + remainder`. `++host_tickcount` starts each host tick and the client tick counts with
        //   it; `dem_synctick` is read in host tick 1, so the playback tick is `host_tickcount - 1` and the client tick one
        //   ahead of it. No `net_Tick` here is more than `cl_clockdrift_max_ms` 150 (10 ticks) off it, so
        //   `SetServerTick` never slams it.
        // So drawn at 206.667, curtime is 207.667, the sample time 199.667: between packets 197 and 200, x 199.667 — seven
        // ticks behind the drawn tick. (The same fixture without `dem_synctick` has the client tick on the playback tick,
        // and draws eight behind.)
        played[0].Eye.ShouldBe(199.667f, 0.001f, "the control: a played frame interpolates");

        // Paused, both draw the newest packet at or before 220, the one at 218: the network sample, not interpolated.
        (paused, sought).ShouldBe((218f, 218f));
    }

    /// <summary>
    /// **The death camera finds no corpse the host never built** (D283 group F, round 7): a decapitated corpse at the first
    /// packet, deleted at 104; a second made at 105 and deleted at 106. Played frames move the clock 6.667 ticks from 100,
    /// so one host frame reads both 105 and 106, and `OnDataChanged`, once a frame (`cdll_client_int.cpp:2020-2041`), never
    /// makes the second: the host lists a placeholder. The death camera, `ViewerPresenter.CorpseOf`, reads the host's list,
    /// so the dead player has no corpse at 105.
    /// </summary>
    [Test]
    public async Task CorpseOf_ACorpseMadeAndDeletedInsideOneHostFrame_IsNoDeathCameraTarget()
    {
        using Rig rig = Build().WithDevice();
        const int DeadPlayer = 2;
        const int Made = 105;

        byte[] unsynced = Core.Tests.SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, damageCustom: 20,
            corpseLater:
            [
                (104, Core.Schema.EntityUpdateType.Delete), (Made, Core.Schema.EntityUpdateType.Enter),
                (Made + 1, Core.Schema.EntityUpdateType.Delete),
            ],
            turnsLater: [(130, 0f)]);
        byte[] synced = DemoWriter.Write(
            DemoHeader.Parse(unsynced.AsSpan(0, DemoHeader.SizeBytes)), Core.Tests.SyntheticDemo.Synced(unsynced));
        string demo = await WriteDemoBesideTheMap("corpse", synced, 120).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);

        DemoMoments moments = (rig.Session.Presenter.Moments.Source as DemoMoments).ShouldNotBeNull();
        List<string> trace = [$"start: host {moments.Playback?.Host.Frame?.Tick} corpses {string.Join(",", moments.Corpses.Select(static c => $"{c.FirstTick}-{c.LastTick}"))}"];
        for (int frame = 0; frame < 40 && !(moments.Playback?.Host.Frame?.Tick > Made + 1); frame++)
        {
            rig.Session.RenderFrame();
            trace.Add($"host {moments.Playback?.Host.Frame?.Tick} corpses {string.Join(",", moments.Corpses.Select(static c => $"{c.FirstTick}-{c.LastTick}"))}");
        }

        Core.Scene.SceneRagdoll hosted = moments.Corpses.Single(static corpse => corpse.FirstTick == Made);

        (hosted.LastTick < hosted.FirstTick).ShouldBeTrue("one host frame read both 105 and 106; " + string.Join(" | ", trace));
        hosted.PlayerIndex.ShouldBe(DeadPlayer, "the control: the corpse is his");
        rig.Session.Presenter.CorpseOf(DeadPlayer, Made).ShouldBeNull();
    }

    /// <summary>
    /// **The session plays a decapitation only for a corpse the host built, in the frame that built it** (D283 group F, round
    /// 7; group G): the install carries a `TFPlayer.Decapitated` script, which the level load precaches as the server does
    /// (`tf_player.cpp:2950`). One played frame reads 105 and 106, so the host never makes a corpse deleted at 106 and it is
    /// silent; one deleted at 115 is made, and sounds once (`c_tf_player.cpp:1239-1245`, `OnDataChanged` once a frame,
    /// `cdll_client_int.cpp:2020-2041`). The first corpse, made at 100 of the same entity slot, sounds once in every case.
    /// Through `ViewerSession.RenderFrame` and `PlaySoundsOver` at the tick the transport was shown, which is what the
    /// session's own frame asks at (`_transport.CurrentTick`, the scrubber's tick; the rig's fake records it as shown).
    /// </summary>
    /// <remarks>
    /// **The last three cases are the frame that crosses the header's end, 120** (round 8, Gemini, Sonnet; finding 118;
    /// B937). Until B937 the transport stopped at 120, aiming the last frame's time there, and as a float (`Host_FilterTime`,
    /// engine.dll `0x1801a1920`) it rounded down to six ticks: playback tick 119, a frame off the host's tick. The engine has
    /// no stop at a count and plays until `dem_stop` (`CDemoPlayer::ReadPacket`, engine-2011 `0x100c88c1`), so the frame
    /// runs its whole time and the host reads 120 and on, making the corpse made there and playing its sound.
    /// The control: the frame that crossed the sound was on the host's tick (measured, B937: no frame of 0.015 to 0.09
    /// seconds leaves one off it, so the off-tick frame was the stop's).
    /// </remarks>
    /// <param name="made">The tick the second corpse is made at.</param>
    /// <param name="deleted">The tick the second corpse is deleted at.</param>
    /// <param name="expected">How many decapitations the second corpse started.</param>
    [TestCase(105, 106, 0, TestName = "PlaySoundsOver_ADecapitationOfACorpseTheHostNeverMade_IsNotPlayed")]
    [TestCase(105, 115, 1, TestName = "PlaySoundsOver_ADecapitationOfACorpseTheHostMade_IsPlayed")]
    [TestCase(117, 118, 0, TestName = "PlaySoundsOver_ADecapitationTheHostNeverMadeInTheFrameAcrossTheHeadersEnd_IsNotPlayed")]
    [TestCase(117, 125, 1, TestName = "PlaySoundsOver_ADecapitationTheHostMadeInTheFrameAcrossTheHeadersEnd_IsPlayed")]
    [TestCase(120, 125, 1, TestName = "PlaySoundsOver_ADecapitationAtTheHeadersLastTick_IsPlayed")]
    [TestCase(124, 128, 1, TestName = "PlaySoundsOver_ADecapitationPastTheHeadersLastTick_IsPlayed")]
    public async Task PlaySoundsOver_ADecapitation_PlaysOnlyForACorpseTheHostMade(int made, int deleted, int expected)
    {
        string tf = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(tf, "scripts"));
        Directory.CreateDirectory(Path.Combine(tf, "sound", "player"));
        await File.WriteAllTextAsync(
            Path.Combine(tf, "scripts", "game_sounds_manifest.txt"),
            "game_sounds_manifest\n{\n\t\"precache_file\"\t\"scripts/game_sounds_test.txt\"\n}\n").ConfigureAwait(false);
        await File.WriteAllTextAsync(
            Path.Combine(tf, "scripts", "game_sounds_test.txt"),
            $"\"{DecapitationSounds.Name}\"\n{{\n\t\"channel\"\t\"CHAN_STATIC\"\n\t\"volume\"\t\"1\"\n\t\"soundlevel\"\t\"SNDLVL_75dB\"\n\t\"wave\"\t\"player/flow.wav\"\n}}\n")
            .ConfigureAwait(false);
        await File.WriteAllBytesAsync(Path.Combine(tf, "sound", "player", "flow.wav"), Wave16Mono()).ConfigureAwait(false);
        _gameFolder = tf;
        using Rig rig = Build().WithDevice();

        byte[] unsynced = Core.Tests.SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, damageCustom: 20,
            corpseLater:
            [
                (104, Core.Schema.EntityUpdateType.Delete), (made, Core.Schema.EntityUpdateType.Enter),
                (deleted, Core.Schema.EntityUpdateType.Delete),
            ],
            turnsLater: [(130, 0f)]);
        byte[] synced = DemoWriter.Write(
            DemoHeader.Parse(unsynced.AsSpan(0, DemoHeader.SizeBytes)), Core.Tests.SyntheticDemo.Synced(unsynced));
        string demo = await WriteDemoBesideTheMap("decapitated", synced, 120).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Transport.DemoLength.ShouldBe(130, "the tick dem_stop is read on, past the header's 120 (B937)");
        rig.Transport.PressPlayPause(true);
        AskedSink sink = new();
        FreeCamera ears = new() { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f) };
        DemoMoments moments = (rig.Session.Presenter.Moments.Source as DemoMoments).ShouldNotBeNull();
        List<(int Shown, int Host)> asked = [];

        for (int frame = 0; frame < 40 && !(moments.Playback?.Host.Frame?.Tick > deleted); frame++)
        {
            rig.Session.RenderFrame();
            asked.Add((rig.Transport.CurrentTick, moments.Playback?.Host.PlaybackTick ?? -1));
            rig.Session.Presenter.PlaySoundsOver(sink, () => ears, static () => null, rig.Transport.CurrentTick);
        }

        moments.Corpses.Count.ShouldBe(2, "the control: both corpses listed");
        (int Shown, int Host) crossed = asked.First(tick => tick.Shown >= made);
        crossed.Shown.ShouldBe(crossed.Host, $"the control: the frame that crossed it asked (shown, host) {crossed}");
        int corpse = moments.Corpses[^1].EntityIndex;
        sink.Started.Count(entity => entity == corpse).ShouldBe(
            expected + 1,
            $"started {string.Join(",", sink.Started)}; asked (shown, host) {string.Join(" ", asked)}");
    }

    /// <summary>
    /// **A freeze cam's mix is asked for while the recorder is in it, and a seek asks for what playing there does** (B1019,
    /// D270): the install's `soundmixers.txt` reaches the sound device, `snd_soundmixer` is the host's own state, and a scrub
    /// back into the freeze cam, and out before it, finds it as it was. A free camera and another player are in no freeze cam. It asks
    /// for no soundscape (`c_baseplayer.cpp:885-914`), so a recorder who never sent one is no different.
    /// </summary>
    /// <param name="soundscape">What he sends as `m_audio.soundscapeIndex`, or -2 for a demo that never carries it.</param>
    [TestCase(0)]
    [TestCase(-2)]
    public async Task PlaySoundsOver_AcrossAFreezeCamAndSeeksAroundIt_AsksForTheMixOfTheTick(int soundscape)
    {
        string tf = Path.Combine(_folder, "tf");
        Directory.CreateDirectory(Path.Combine(tf, "scripts"));
        await File.WriteAllTextAsync(
            Path.Combine(tf, "scripts", "soundmixers.txt"),
            "\"GROUPRULES\" { \"All\" \"\" \"\" \"\" \"\" \"\" \"50\" \"0\" \"0\" \"100\" \"40\" }\n\"Default_Mix\" { \"All\" \"0.72\" }\n\"FreezeCam_Only\" { \"All\" \"0.01\" }\n")
            .ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(tf, "scripts", "dsp_presets.txt"), "{ 0 LINEAR 0 0 0 0 0 0 { 0 } }").ConfigureAwait(false);
        _gameFolder = tf;
        bool duckingOff = soundscape < -1;
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, DisableMixerDuck = duckingOff, RoomEffectSlowCpu = duckingOff, RoomEffectOff = !duckingOff, RoomEffectStereo = true });
        byte[] unsynced = Core.Tests.SyntheticPlayer.DemoOfSoundMixers(
            [.. Enumerable.Range(1, 90).Select(
                tick => ((int?)(soundscape < -1 ? null : soundscape), 20, tick is >= 40 and < 70 ? Core.Scene.ObserverModes.FreezeCam : 0))]);
        List<DemoCommand> commands = Core.Tests.SyntheticDemo.Synced(unsynced);
        commands.Insert(
            commands.FindIndex(static command => command.Type == DemoCommandType.SyncTick),
            new DemoCommand(DemoCommandType.ConsoleCmd, 0, "dsp_mix_max \"0.9\"\0"u8.ToArray()));
        commands.Insert(
            commands.FindIndex(static command => command.Type == DemoCommandType.Packet && command.Tick >= 30),
            new DemoCommand(DemoCommandType.ConsoleCmd, 30, "dsp_db_min \"70\"\0"u8.ToArray()));
        byte[] synced = DemoWriter.Write(DemoHeader.Parse(unsynced.AsSpan(0, DemoHeader.SizeBytes)), commands);
        string demo = await WriteDemoBesideTheMap("frozen", synced, 90).ConfigureAwait(false);
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);
        AskedSink sink = new();
        FreeCamera ears = new() { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f) };

        string Asked(int? eyes = 1)
        {
            rig.Session.Presenter.PlaySoundsOver(sink, () => ears, () => eyes, rig.Transport.CurrentTick);

            return sink.Mixer.ShouldNotBeNull("the install's script").Asked;
        }

        Dictionary<int, string> played = [];

        for (int frame = 0; frame < 120 && rig.Transport.CurrentTick < 85; frame++)
        {
            rig.Session.RenderFrame();
            played[rig.Transport.CurrentTick] = Asked();

            if (rig.Transport.CurrentTick is > 45 and < 65)
            {
                Asked(eyes: null).ShouldBe("Default_Mix", "a free camera hears the room");
                Asked(eyes: 2).ShouldBe("Default_Mix", "so does another player");
            }
        }

        played.Where(static at => at.Key is > 0 and < 38 or > 72).ShouldAllBe(static at => at.Value == "Default_Mix");
        played.Where(static at => at.Key is > 42 and < 68).ShouldNotBeEmpty();
        played.Where(static at => at.Key is > 42 and < 68).ShouldAllBe(static at => at.Value == "FreezeCam_Only");

        foreach ((int tick, string expected) in new[] { (55, "FreezeCam_Only"), (20, "Default_Mix"), (60, "FreezeCam_Only"), (80, "Default_Mix") })
        {
            rig.Transport.Scrub(tick);
            rig.Session.Presenter.FinishSkip();
            Asked().ShouldBe(expected, $"landed on {tick}");
            sink.Room.ShouldNotBeNull().Landing.ShouldBeTrue($"a skip, ahead or back, to {tick}");
            _ = Asked();
            sink.Room.Landing.ShouldBeFalse("once");
        }

        // The watcher's own set is a write like theirs (B1022): it holds, whoever's the ears are, until the client writes again, and a
        // seek back is a demo started again, whose local player reverts it. The same value typed again is another write.
        // The frame after a landing writes its tick to the window; none is drawn here, so the test writes it.
        rig.Transport.CurrentTick = 80;
        Asked().ShouldBe("Default_Mix", "the control: nothing typed");

        foreach ((int typedAt, int landsAt, string expected) in new[]
        {
            (80, 20, "Default_Mix"), (20, 30, "No_Voice"), (30, 55, "FreezeCam_Only"), (55, 58, "No_Voice"), (58, 80, "Default_Mix"),
        })
        {
            rig.Settings.SetConVar("SND_soundmixer", "No_Voice");
            Asked().ShouldBe("No_Voice", $"typed at {typedAt}");
            Asked().ShouldBe("No_Voice", "and it stands");
            Asked(eyes: null).ShouldBe("No_Voice", "a free camera hears it too");
            rig.Transport.Scrub(landsAt);
            rig.Session.Presenter.FinishSkip();
            rig.Transport.CurrentTick = landsAt;
            Asked().ShouldBe(expected, $"typed at {typedAt}, landed on {landsAt}");
        }

        // A soundscape simulated here sets the mix in his eyes only where the demo carries none of his.
        rig.Session.Presenter.Soundscapes.Catalog = SoundscapeCatalog.Load(path => path switch
        {
            "scripts/soundscapes_manifest.txt" => "\"m\" { \"file\" \"scripts/soundscapes_test.txt\" }"u8.ToArray(),
            "scripts/soundscapes_test.txt" => "\"test.room\" { \"dsp\" \"1\" }\n\"test.lab\" { \"soundmixer\" \"Lab_Mix\" }"u8.ToArray(),
            _ => null,
        });
        rig.Session.Presenter.Soundscapes.Update(
            sink, (0f, 0f, 0f), (1f, 0f, 0f), now: 1d, new Core.Scene.SceneSoundscape(1, 0, new (float, float, float)?[8], 3));
        Asked().ShouldBe(soundscape < -1 ? "Lab_Mix" : "Default_Mix");

        // The room effect reaches the device too, with what the settings, the soundscapes and the host say (B1020). `test.lab` asks for no
        // room, which leaves the one before it: none yet, or his own `test.room`'s, and then `test.room`'s.
        RoomEffect room = sink.Room.ShouldNotBeNull("the install's presets");
        (room.Off, room.SlowCpu, room.Asked, room.Volume, room.Underwater).ShouldBe((!duckingOff, duckingOff, soundscape < -1 ? 0 : 1, 1f, false));
        room.Level.ShouldNotBeNull("the level's lines");
        (room.EnhanceStereo, room.Right).ShouldBe((true, (0f, -1f, 0f)));
        room.MixMax.ShouldBe(0.9f, "as the recording has it");

        foreach (int next in (int[])[0, 1])
        {
            rig.Session.Presenter.Soundscapes.Update(
                sink, (0f, 0f, 0f), (1f, 0f, 0f), now: 2d + next, new Core.Scene.SceneSoundscape(next, 0, new (float, float, float)?[8], 3));
            _ = Asked();
            room.Asked.ShouldBe(1, $"soundscape {next}");
        }

        // What the groups are decided by and the ducking steps by, from the host too: the maker's class, and `host_time`.
        Core.Scene.DemoHost host = (rig.Session.Presenter.Moments.Source as DemoMoments)?.Host.ShouldNotBeNull()!;
        string made = (host.Entities?.Get(1)?.ClassName).ShouldNotBeNull("the control: the recorder is there");
        rig.Session.Presenter.Sound.ClassOf(1).ShouldBe(made);
        rig.Session.Presenter.Voice.ClassOf(1).ShouldBe(made);
        rig.Session.Presenter.Sound.ClassOf(33).ShouldBeNull();
        host.HostTime.ShouldBeGreaterThan(0f);
        sink.Mixer.ShouldNotBeNull().HostTime.ShouldBe(host.HostTime);
        room.HostTime.ShouldBe(host.HostTime);
        host.RoomSet.ShouldNotBeNull("the control: a limit was set at tick 30").Values.DecibelsMin.ShouldBe(70f);
        room.Set.ShouldBe(host.RoomSet);
        sink.Mixer.DuckingOff.ShouldBe(duckingOff, "snd_disable_mixer_duck");
    }

    /// <summary>
    /// **A demo plays until the host reads `dem_stop`, then stops** (B937; `CDemoPlayer::ReadPacket`'s stop case calls
    /// `StopPlayback`, engine-2011 `0x100c88c1`), through the session's own frames and the real host's stop: past a header
    /// that says 120 to the last packet at 130; short of a header that says 200 (B937 review 2, Sonnet); and on to a console
    /// command at 140, which waits as a packet does, past the last entity frame (review 2, Fable).
    /// </summary>
    [TestCase(120, 0, 130)]
    [TestCase(200, 0, 130)]
    [TestCase(120, 140, 140)]
    public async Task RenderFrame_PlayedToTheEnd_StopsAtDemStop(int headerTick, int consoleTick, int stopTick)
    {
        using Rig rig = Build();
        byte[] unsynced = Core.Tests.SyntheticPlayer.DemoOfACorpse(3, string.Empty, turnsLater: [(130, 0f)]);
        List<DemoCommand> commands = Core.Tests.SyntheticDemo.Synced(unsynced);
        if (consoleTick > 0)
        {
            int stop = commands.FindIndex(static command => command.Type == DemoCommandType.Stop);
            commands.Insert(stop < 0 ? commands.Count : stop, new DemoCommand(DemoCommandType.ConsoleCmd, consoleTick, "echo\0"u8.ToArray()));
        }

        byte[] synced = DemoWriter.Write(DemoHeader.Parse(unsynced.AsSpan(0, DemoHeader.SizeBytes)), commands);
        string demo = await WriteDemoBesideTheMap("stopped", synced, headerTick).ConfigureAwait(false);
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Transport.PressPlayPause(true);
        DemoMoments moments = (rig.Session.Presenter.Moments.Source as DemoMoments).ShouldNotBeNull();

        int frames = 0;
        for (; frames < 60 && rig.Transport.Playing; frames++)
        {
            rig.Session.RenderFrame();
        }

        rig.Transport.Playing.ShouldBeFalse($"stopped within {frames} frames");
        Core.Scene.DemoHost host = moments.Playback.ShouldNotBeNull().Host;
        host.Stopped.ShouldBeTrue();
        host.PlaybackTick.ShouldBe(stopTick);
        rig.Transport.CurrentTick.ShouldBe(stopTick);
    }

    /// <summary>A one-sample 16-bit mono PCM wave.</summary>
    private static byte[] Wave16Mono()
    {
        using MemoryStream bytes = new();
        using BinaryWriter writer = new(bytes);
        writer.Write("RIFF"u8);
        writer.Write(38);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(22050);
        writer.Write(44100);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(2);
        writer.Write((short)1000);
        writer.Flush();

        return bytes.ToArray();
    }

    /// <summary>The in-eye camera's x at the frame's moment: `SpectatorView.Eye`, which the first-person view draws through.</summary>
    private static float InEyeX(Rig rig) => rig.Session.Presenter.Camera.FirstPersonCamera().ShouldNotBeNull().Origin.X;

    /// <summary>A demo's bytes written beside the rig's map, its header saying <paramref name="ticks"/> (the playback clock clamps to it).</summary>
    private async Task<string> WriteDemoBesideTheMap(string name, byte[] bytes, int ticks)
    {
        string demo = Path.Combine(_folder, name + ".dem");
        string map = Path.Combine(_folder, "maps", "cp_process_final.bsp");

        if (!File.Exists(map))
        {
            File.Copy(Path.Combine(_folder, "maps", Map + ".bsp"), map);
        }

        DemoHeader header = DemoHeader.Parse(bytes.AsSpan(0, DemoHeader.SizeBytes)) with { PlaybackTicks = ticks, PlaybackTimeSeconds = ticks * 0.015f };

        DemoWriter.Write(header, [new DemoCommand(DemoCommandType.Stop, 0, default)]).AsSpan(0, DemoHeader.SizeBytes).CopyTo(bytes);
        await File.WriteAllBytesAsync(demo, bytes).ConfigureAwait(false);

        return demo;
    }

    /// <summary>A scout from tick 100 to <paramref name="last"/> on the map the synthetic demos name, written beside the rig's map.</summary>
    private async Task<string> WriteScoutDemo(string name, int last)
    {
        string demo = Path.Combine(_folder, name + ".dem");
        string map = Path.Combine(_folder, "maps", "cp_process_final.bsp");

        if (!File.Exists(map))
        {
            File.Copy(Path.Combine(_folder, "maps", Map + ".bsp"), map);
        }

        await File.WriteAllBytesAsync(
            demo,
            Core.Tests.SyntheticDemo.SyncedFile(Core.Tests.SyntheticPlayer.DemoOfGestures(
                0.015f,
                Core.Scene.SceneTeams.Red,
                Core.Tests.SyntheticPlayer.ScoutClass,
                rules: null,
                alwaysLoser: false,
                [.. Enumerable.Range(100, last - 99).Select(static tick => new Core.Tests.SyntheticPlayer.GestureSnapshot(tick, 0f, Core.Scene.PlayerActivityState.OnGround) { X = 64f + (tick % 200) })]))).ConfigureAwait(false);

        return demo;
    }

    /// <summary>
    /// **The session's hosts carry the HUD's unbounded state** (D270, D283 group G): a duck level-up at tick 250 is in the
    /// carry of the host a seek to 300 lands and not in the one a seek back to 200 lands.
    /// </summary>
    [Test]
    public async Task LoadDemo_ADuckLevelUpBetweenTwoSeeks_IsInTheHudCarryOfTheLaterTick()
    {
        using Rig rig = Build();
        string demo = await WriteScoutDemo("duck", 400).ConfigureAwait(false);
        List<DemoCommand> commands = [.. DemoCommandReader.Read((await File.ReadAllBytesAsync(demo).ConfigureAwait(false)).AsMemory(DemoHeader.SizeBytes))];

        commands.Insert(
            commands.FindIndex(static command => command.Tick >= 250),
            Core.Tests.SyntheticDemo.Packet(
                Core.Tests.SyntheticDemo.DefaultProtocol,
                250,
                new Core.Net.GameEventListMessage([new Core.Net.GameEventDefinition(1, "duck_xp_level_up", [new Core.Net.GameEventField("level", Core.Net.GameEventValueType.Short)])]),
                new Core.Net.GameEventMessage(1, "duck_xp_level_up", new Dictionary<string, object?> { ["level"] = (short)2 })));
        await File.WriteAllBytesAsync(
            demo,
            Core.Tests.SyntheticDemo.From(
                Core.Tests.SyntheticDemo.DefaultProtocol,
                [.. Core.Tests.SyntheticDemo.Synced(Core.Tests.SyntheticDemo.From(Core.Tests.SyntheticDemo.DefaultProtocol, [.. commands]))])).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        (int? Tick, int? Banners) CarriedAt(int tick)
        {
            rig.Transport.Scrub(tick);
            rig.Session.Presenter.FinishSkip();

            Core.Scene.DemoHost? host = (rig.Session.Presenter.Moments.Source as DemoMoments)?.Playback?.Host;
            return (host?.PlaybackTick, (host?.Hud as HudCarry)?.DuckBanners);
        }

        (CarriedAt(300), CarriedAt(200)).ShouldBe(((300, 1), (200, 0)));
    }

    /// <summary>
    /// **A frame between a seek's batches poses nothing** (B876 review 8, item 3; Fable M2): the session's own frame step and
    /// pose carry a scrub to 700 across frames; a frame that ends with the seek still under way must not pose the moment (it
    /// showed the batch's last tick again, and its bone setup advanced a barrel, B878's setups and what the next checkpoint
    /// keeps), and the landing frame does. The controls: several frames were between batches, and the landing posed. Showing
    /// the batch's last tick between batches again reddens it.
    /// </summary>
    [Test]
    public async Task RenderFrame_BetweenASeeksBatches_PosesNothing()
    {
        using Rig rig = Build();
        string demo = await WriteScoutDemo("between", 1000).ConfigureAwait(false);

        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();

        int posed = 0;
        int between = 0;
        int posedBetween = 0;

        rig.Transport.Scrub(700);
        rig.Session.Presenter.Skipping.ShouldBeTrue("the control: the seek is under way across frames");

        // Until it lands, not a count of frames: a frame held while the walk-ahead (a thread on the wall clock) is short of the
        // jump is a frame between too (D292), and how many there are depends on that thread. The bound only ends a hang.
        for (int frame = 0; frame < 1_000_000 && rig.Session.Presenter.Skipping; frame++)
        {
            // The frame's step, then its pose (`FrameSequence`: `Simulate`, then the camera stage's and `ProjectWorld`'s),
            // the pose's simulations counted in the model set. They were timed, and the landing's one pose of an empty scene
            // could take less than the clock's tick. Each a render frame, as `RenderFrame` opens one (`OnRenderStart`).
            rig.Session.Presenter.NextFrame();
            rig.Session.Simulate();

            int before = rig.Session.Presenter.Models.Simulations;

            rig.Session.Presenter.PoseNow();

            int spent = rig.Session.Presenter.Models.Simulations - before;

            posed += spent;

            if (rig.Session.Presenter.Skipping)
            {
                posedBetween += spent;

                // Between batches, not held: a held frame poses nothing either way, so it would meet the control alone.
                between += rig.Session.Presenter.Effects.Holding ? 0 : 1;
            }
        }

        rig.Session.Presenter.Skipping.ShouldBeFalse("landed");
        between.ShouldBeGreaterThan(1, "the control: frames between batches, the held ones not counted");
        posed.ShouldBeGreaterThan(0, "the control: the landing posed");
        posedBetween.ShouldBe(0);
    }

    /// <summary>
    /// **A skip's frames do not sleep for a window in the background** (B968): the engine skips inside one host frame. The
    /// control: the same demo, playing nothing, sleeps before its frame.
    /// </summary>
    [TestCase(true, new int[0])]
    [TestCase(false, new[] { 50 })]
    public async Task Idle_WithoutFocusDuringASkip_SleepsOnlyOutsideIt(bool skipping, int[] slept)
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0, NoFocusSleep = 50 });
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("open")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Window.IsActiveApp = false;

        if (skipping)
        {
            rig.Transport.Scrub(700);
        }

        rig.Session.Presenter.Skipping.ShouldBe(skipping, "the control");
        FakeIdleHost host = new();
        host.Queue.Enqueue(0x0200);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBe(slept);
    }

    /// <summary>
    /// **A held picture is not drawn over and over while its seek waits on the walk** (B1000): at a tenth of a second a frame
    /// the picture stands four frames and is drawn on the fifth, each standing frame giving the processor away once. The
    /// frame the walk arrives on is drawn. The controls: a frame before the seek draws, and the seek is held by a walk that
    /// moves only when stepped here.
    /// </summary>
    [Test]
    public async Task Idle_WhileASeekWaitsOnTheWalk_DrawsTwiceASecondAndSleepsBetween()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }, frameSeconds: 0.1).WithDevice();
        using Core.Scene.DemoPlayback walked = await HoldASeek(rig).ConfigureAwait(false);
        FakeIdleHost host = PassesThenAMessage(10);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBe([1, 1, 1, 1, 1, 1, 1, 1], "ten frames in a second, two of them drawn");

        for (int frame = 0; frame < 2000 && rig.Session.Presenter.Effects.AwaitsWalk; frame++)
        {
            rig.Session.RenderFrame();
            walked.WalkFrame().ShouldBeTrue("the walk reaches the seek before dem_stop");
        }

        rig.Session.Presenter.Effects.AwaitsWalk.ShouldBeFalse("the control: the walk arrived");
        rig.Session.RenderFrame().ShouldBeTrue("the walk is there: the frame is drawn");
        rig.Session.RenderFrame().ShouldBeTrue("and the next, which no half second explains");
    }

    /// <summary>**A demo set playing stands the same** (B1000 review 3): the jump of a playthrough at eight times speed is the case CI runs.</summary>
    [Test]
    public async Task RenderFrame_PlayingWhileASeekWaits_Stands()
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }, frameSeconds: 0.001).WithDevice();
        using Core.Scene.DemoPlayback walked = await HoldASeek(rig).ConfigureAwait(false);
        rig.Transport.PressPlayPause(true);
        rig.Transport.ChooseSpeed(8f);
        rig.Session.RenderFrame();

        bool[] drawn = [rig.Session.RenderFrame(), rig.Session.RenderFrame(), rig.Session.RenderFrame()];

        rig.Transport.Playing.ShouldBeTrue("the control: playing");
        rig.Session.Presenter.Effects.AwaitsWalk.ShouldBeTrue("the control: the seek still waits");
        drawn.ShouldBe([false, false, false]);
    }

    /// <summary>
    /// **What the user does to the view shows at once while a seek waits** (B1000 review 2, all three seats): each change draws
    /// the next frame, and the frame after it stands again, which is the control.
    /// </summary>
    [TestCase("look")]
    [TestCase("wheel")]
    [TestCase("reset")]
    [TestCase("resize")]
    [TestCase("director")]
    public async Task RenderFrame_TheViewChangedWhileASeekWaits_DrawsTheNextFrameAndNotTheOneAfter(string what)
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 0 }, frameSeconds: 0.001).WithDevice();
        using Core.Scene.DemoPlayback walked = await HoldASeek(rig).ConfigureAwait(false);
        FreeCameraController free = rig.Session.Presenter.Camera.Free;
        free.Origin = (1f, 2f, 3f);
        rig.Session.RenderFrame();
        rig.Session.Presenter.InvalidateWorld();
        rig.Session.RenderFrame().ShouldBeFalse("the control: the picture stands");
        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeTrue("a standing frame projects nothing");
        rig.Session.BuildOverlay().List.ShouldBeNull("and builds no HUD");

        switch (what)
        {
            case "look":
                free.Drag(4f, 0f);
                break;
            case "wheel":
                free.Dolly(forward: true, (0f, 0f, 0f));
                break;
            case "reset":
                rig.Session.Presenter.Camera.ResetCamera().ShouldBeTrue();
                break;
            case "director":
                rig.Session.Presenter.Camera.UseAutoDirector(false);
                break;
            default:
                rig.Window.Viewport = (640, 480);
                break;
        }

        rig.Session.RenderFrame().ShouldBeTrue();
        rig.Session.Presenter.WorldNeedsProjecting.ShouldBeFalse("a drawn frame projects the world");
        rig.Session.BuildOverlay().List.ShouldNotBeNull("and builds its HUD");
        rig.Session.RenderFrame().ShouldBeFalse("nothing changed since");
        rig.Session.Presenter.Effects.AwaitsWalk.ShouldBeTrue("the control: the seek still waits");
    }

    /// <summary>
    /// **Between two frames' times the wait sleeps too** (B1000): at 300 frames a second there is no time to sleep and the
    /// limiter yields, which is the control's answer with no seek under way. The limiter always allows its first frame.
    /// </summary>
    [TestCase(true, new[] { 1, 1, 1 })]
    [TestCase(false, new[] { -1, -1 })]
    public async Task Idle_BetweenFramesUnderALimit_SleepsOnlyWhileASeekWaits(bool waits, int[] slept)
    {
        using Rig rig = Build(new ViewerSettings { FrameRateLimit = 300 }, frameSeconds: 0.001).WithDevice();
        using Core.Scene.DemoPlayback walked = await HoldASeek(rig, scrub: waits).ConfigureAwait(false);
        rig.Session.RenderFrame();
        FakeIdleHost host = PassesThenAMessage(3);

        rig.Session.Idle(host);

        host.Sleeps.ShouldBe(slept);
    }

    /// <summary>Opens a demo and scrubs far ahead of a walk that moves only when the test steps it, so the seek is held.</summary>
    /// <param name="rig">The session.</param>
    /// <param name="scrub">False leaves the seek out: the control.</param>
    /// <returns>The walk.</returns>
    private async Task<Core.Scene.DemoPlayback> HoldASeek(Rig rig, bool scrub = true)
    {
        string demo = await WriteScoutDemo("still", 1200).ConfigureAwait(false);
        (await rig.Session.Presenter.LoadDemoAsync(demo).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Session.Presenter.FinishSkip();
        rig.Session.RenderFrame().ShouldBeTrue("the control: drawn with no seek under way");

        byte[] bytes = await File.ReadAllBytesAsync(demo).ConfigureAwait(false);
        Core.Scene.DemoPlayback walked = new(
            Core.Tests.SyntheticDemo.Synced(bytes), Core.Tests.SyntheticDemo.DefaultProtocol, new Core.Net.ClientInterp(), _ => new Core.Scene.ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(bytes, walked);
        moments.Jumps = () => jumps;
        rig.Session.Presenter.Moments.Source = moments;
        walked.WalkFrame().ShouldBeTrue("the control: the walk is under way");

        if (scrub)
        {
            jumps = 1;

            // The seek's pre-roll starts the HUD's reach before it, 800 ticks: past what the walk has read.
            rig.Transport.Scrub(1150);
        }

        rig.Session.Presenter.Holding.ShouldBe(scrub, "the control: held");

        return walked;
    }

    /// <summary>An idle host that lets this many passes through and then has a message.</summary>
    private static FakeIdleHost PassesThenAMessage(int passes)
    {
        FakeIdleHost host = new();

        for (int pass = 1; pass < passes; pass++)
        {
            host.Queue.Enqueue(null);
        }

        host.Queue.Enqueue(0x0200);

        return host;
    }

    /// <summary>The close path: a load that fails during a walk leaves nothing skipping, or every frame after it would wait for the landing.</summary>
    [Test]
    public async Task LoadDemo_AFailureDuringASkip_LeavesNothingSkipping()
    {
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("open")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Scrub(700);
        rig.Session.Presenter.Skipping.ShouldBeTrue("the control: the scrub began a walk and no frame has stepped it");

        string broken = Path.Combine(_folder, "broken.dem");

        await File.WriteAllBytesAsync(broken, [1, 2, 3]).ConfigureAwait(false);
        (await rig.Session.Presenter.LoadDemoAsync(broken).ConfigureAwait(false)).Loaded.ShouldBeFalse();

        rig.Session.Presenter.Skipping.ShouldBeFalse();
    }

    /// <summary>The load path: a demo opened during a walk ends it, and the frame after the read does not wait on it.</summary>
    [Test]
    public async Task LoadDemo_ANewDemoDuringASkip_EndsTheWalk()
    {
        using Rig rig = Build();
        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("open")).ConfigureAwait(false)).Loaded.ShouldBeTrue();
        rig.Transport.Scrub(700);
        rig.Session.Presenter.Skipping.ShouldBeTrue("the control: the scrub began a seek and no frame has stepped it");

        (await rig.Session.Presenter.LoadDemoAsync(WriteDemo("next")).ConfigureAwait(false)).Loaded.ShouldBeTrue();

        rig.Log.Count("ticks before 700 ").ShouldBe(0);
    }

    /// <summary>What `--then-seek` measures is the paused frame at its tick, and the playback before it says where it ended.</summary>
    [Test]
    public async Task RenderFrame_ThenSeekOnAMeasureRun_EndsAtTheTickSoughtAndSaysWhere()
    {
        using Rig rig = Build(WriteDemo("then"), "--measure", "1", "--then-seek", "700", "--autoplay");
        rig.Session.PlanStartup();
        rig.Session.WindowShown();
        (await rig.Session.Loading.ConfigureAwait(false)).Loaded.ShouldBeTrue();

        // A budget the seek's pre-roll fits in: it poses every tick from the demo's start, eight a frame (D270).
        for (int frame = 0; frame < 400 && rig.Window.Count("Close") == 0; frame++)
        {
            rig.Session.RenderFrame();
        }

        string printed = rig.Out.ToString();

        printed.ShouldContain(", ending at tick ");
        printed.ShouldContain("measured 1 seconds paused at 700 after the seek, ");
        rig.Transport.LastShownTick.ShouldBe(700);
    }

    [Test]
    public void RenderFrame_WithNoDemoOnAMeasureRun_NeverCountsAFrameAndNeverCloses()
    {
        using Rig rig = Build("--measure", "1");

        Frames(rig.Session, 20);

        rig.Out.ToString().ShouldBeEmpty();
        rig.Window.Count("Close").ShouldBe(0);
    }

    [Test]
    public void FullScreenChanging_ThenAFrame_SaysHowLongTheChangeTookOnce()
    {
        using Rig rig = Build();
        rig.Window.IsFullScreen = true;

        rig.Session.FullScreenChanging();
        Frames(rig.Session, 2);

        rig.Log.Lines.Count(static line => line.StartsWith("[render] full screen on took ", StringComparison.Ordinal) && line.EndsWith(" ms to the first frame at 1280x720", StringComparison.Ordinal))
            .ShouldBe(1);
    }

    // ---- shutdown ----

    [Test]
    public void ReleaseServices_Once_AnnouncesTheMapsThenTheShutdownTokenAndASecondTimeNothing()
    {
        using Rig rig = Build();
        List<string> announced = [];

        rig.Session.StopBackgroundWork();
        rig.Session.ReleaseDevice();
        rig.Session.ReleaseServices(announced.Add);
        rig.Session.ReleaseServices(announced.Add);

        announced.ShouldBe(["maps", "shutdown"]);
    }

    [Test]
    public void Dispose_Twice_ReleasesOnce()
    {
        Rig rig = Build().WithDevice();

        rig.Session.Dispose();
        Should.NotThrow(rig.Session.Dispose);
        rig.Session.HasDevice.ShouldBeFalse();
        rig.Dispose();
    }
}
