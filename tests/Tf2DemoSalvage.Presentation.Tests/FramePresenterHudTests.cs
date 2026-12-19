using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The frame's VGUI as it left the view (D214) [no engine counterpart: which HUD frames this viewer runs, and what it
/// asks its window for, is the viewer's own]: built once an install is open, asked of the window at the overlay's
/// tick, and run unpainted for each frame of a seek.
/// </summary>
/// <remarks>
/// The install is `GameContent.Open( null )` — the machine with no TF2, which is every CI run — so the HUD runs on an
/// empty scheme and draws defaults. **What the HUD draws is `VguiHud`'s and has its own suites**; asserted here is when
/// it exists, what it asks the window and at which ticks.
///
/// **Not here:** the HUD's scripts and attribute hooks, which need `items_game.txt`, and which models the class panel's
/// precache names, which needs a class model; that the frame asks for it is here (B779 review 3). The first-person frames
/// hold the drawn HUD, byte for byte.
/// </remarks>
public sealed class FramePresenterHudTests
{
    private static readonly DemoTimeline Timeline = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)))));

    /// <summary>A frame presenter with a window attached that records everything the HUD asks it.</summary>
    private sealed class Window
    {
        public Window(DemoTimeline? timeline = null, string hintWaves = "\t\"wave\" \"ui/hint.wav\"\n", string? hud = null)
        {
            _timeline = timeline ?? Timeline;
            EntityModelSet models = new();
            MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
            SoundPresenter sound = new(
                new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
                new ActiveLoops(),
                static _ => null,
                NullLogger.Instance);

            Sound = sound;

            byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
            byte[] script = Encoding.UTF8.GetBytes("\"Hud.Hint\"\n{\n" + hintWaves + "}\n");

            sound.Scripts = SoundScriptCatalog.Load(path => path switch
            {
                "scripts/game_sounds_manifest.txt" => manifest,
                "scripts/test.txt" => script,
                _ => null,
            });

            GameContent game = GameContent.Open(null, NullLoggerFactory.Instance);

            game.ChosenHud = hud;
            Game = game;
            Models = models;
            Moment = moment;
            Moments = new MomentPresenter(moment, new FrameLedger(), NullLogger.Instance);
            Frames = new FramePresenter(models, moment, Moments, sound, NullLogger.Instance, NullLogger.Instance, Audio);
            Frames.AttachHud(new HudWindow(
                new FpsPanelTests.SolidGdi(),
                () => Game,
                static () => "cp_test",
                tick =>
                {
                    Asked.Add(tick);
                    InAsk?.Invoke(tick);

                    return (new HudView(_timeline, tick, null, null, null, null, (float)Wall, 90f, Mode, FollowedAt(tick)) with { ClientConVars = ClientConVars }, [], Frame(tick));
                },
                () =>
                {
                    Positions++;

                    return default;
                },
                () =>
                {
                    Clocks++;

                    return 2.5d;
                },
                static () => null,
                tick => FollowedAt(tick)));
        }

        /// <summary>The install the window hands the HUD: one with no archives, or none once a test clears it.</summary>
        public GameContent? Game { get; set; }

        /// <summary>The watcher's own ConVars the window hands the HUD: none set by default.</summary>
        public Func<string, string?>? ClientConVars { get; set; }

        /// <summary>The camera the window draws through: free by default.</summary>
        public CameraMode Mode { get; set; } = CameraMode.Free;

        /// <summary>Whom the camera follows at a tick (`CameraPresenter.Followed`): nobody by default.</summary>
        public Func<int, int?> FollowedAt { get; set; } = static _ => null;

        /// <summary>The window's wall clock in seconds, which the HUD's view reads as `gpGlobals->realtime`.</summary>
        public double Wall { get; set; } = 1d;

        /// <summary>Whether the frames the window hands over are played ones, covering a tick of demo time; false is paused.</summary>
        public bool PlaysFrames { get; set; }

        /// <summary>Whether the viewer itself is paused (D279): false by default.</summary>
        public bool ViewerPaused { get; set; }

        /// <summary>A played frame at a tick, the transport not jumping: one frame of a playthrough.</summary>
        /// <param name="tick">The tick.</param>
        public void Play(int tick) => Frames.ShowMoment(Frame(tick), tick, null, Frame, _jumps);
        public SoundPresenter Sound { get; }

        /// <summary>Called each time the HUD asks the window about a tick, inside the HUD's frame: a test's HUD sound.</summary>
        public Action<int>? InAsk { get; set; }

        /// <summary>The model set the presenter and its HUD share.</summary>
        public EntityModelSet Models { get; }

        /// <summary>The scene whose upload the device takes.</summary>
        public MomentScene Moment { get; }

        public FramePresenter Frames { get; }

        public RecordingLogger Audio { get; } = new();

        /// <summary>Every tick the HUD asked the window about, in order.</summary>
        public List<int> Asked { get; } = [];

        public int Positions { get; private set; }

        public int Clocks { get; private set; }

        /// <summary>The moment presenter the frames show through.</summary>
        public MomentPresenter Moments { get; }

        public VguiDrawList? Overlay(int tick, bool reversing = false, IReverseHudPolicy? policy = null) =>
            Frames.BuildOverlay(new OverlayFrame(_timeline, null, "cp_test", tick, 1280, 720, new CrosshairSettings(), 0, false, 0.016d, reversing, policy), null);

        /// <summary>A seek: the transport jumps, so the move is a skip (D221).</summary>
        /// <param name="tick">The target.</param>
        /// <param name="showsMoments">Whether each frame shows the moment too, as the viewer's show does.</param>
        /// <param name="afterEachShow">Run after each frame's show: a skip batch's HUD frame has just run.</param>
        /// <param name="playing">Whether the transport plays while the moments are shown.</param>
        public void Seek(double tick, bool showsMoments = false, Action? afterEachShow = null, bool playing = true) => Frames.ShowMoment(
            Frame(tick),
            tick,
            null,
            shown =>
            {
                if (showsMoments)
                {
                    Moments.Show(shown, new MomentView(CurrentTick: (int)shown, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f) { Playing = playing });
                }

                afterEachShow?.Invoke();

                return Frame(shown);
            },
            ++_jumps);

        /// <summary>One host frame of a skip under way, <paramref name="seconds"/> long, paused.</summary>
        /// <param name="seconds">The frame's real length.</param>
        /// <param name="later">What else the frame does after the skip's step: a reprojection, say.</param>
        public void Step(float seconds, Action? later = null)
        {
            Frames.HostFrame(open: true);

            try
            {
                Frames.StepSkip(new ViewFrame(_timeline, null, null, 0, 0d, false, false, null, 1280, 720, seconds, 0d, true, true, true, 2048, 50) { TransportPaused = !PlaysFrames });
                later?.Invoke();
            }
            finally
            {
                Frames.HostFrame(open: false);
            }
        }

        private int _jumps;

        private readonly DemoTimeline _timeline;

        private ViewFrame Frame(double shown) =>
            new(_timeline, null, null, (int)shown, shown, PlaysFrames, false, null, 1280, 720, 0.016f, PlaysFrames ? _timeline.IntervalPerTick : 0d, true, true, true, 2048, 50) { ViewerPaused = ViewerPaused, TransportPaused = !PlaysFrames };
    }

    /// <remarks>
    /// **The HUD's scheme loads with the level, on the screen the loading frame drew** (B941): `CHud::Init` loads it at the
    /// client DLL's load (hud.cpp:395-475). The loading frame here has no install, so it builds no HUD and only states the
    /// screen; the install then opens, as a demo's load opens it, and the load builds the HUD before any frame does. The
    /// control: before any frame there is no screen, so the load leaves the HUD to the first frame, as it did before.
    /// </remarks>
    [Test]
    public void LoadHud_AfterALoadingFrameWithNoInstall_BuildsTheHudBeforeAnyFrameDoes()
    {
        Window window = new(hud: SchemeHud());
        GameContent game = window.Game.ShouldNotBeNull();
        HudConVars conVars = new(null, null);

        window.Frames.LoadHud(conVars, default).ShouldBeFalse("the control: no frame has stated the screen");
        window.Game = null;
        window.Overlay(100).ShouldBeNull("the loading frame, with no install, builds no HUD");
        window.Frames.HasHud.ShouldBeFalse();
        window.Game = game;

        Dictionary<string, ParticleSystem> systems = new(StringComparer.Ordinal);

        Dictionary<string, ParticleMaterial> materials = new(StringComparer.Ordinal);

        window.Frames.LoadHud(conVars, (systems, materials)).ShouldBeTrue();

        window.Frames.HasHud.ShouldBeTrue();
        VguiHud hud = window.Frames.Hud.ShouldNotBeNull();
        (hud.Viewport.ParticleSystems, hud.Viewport.ParticleMaterials).ShouldBe((systems, materials), "the level's, which a particle panel resolves at layout");
        object loaded = hud.Viewport.Context.ShouldNotBeNull("the scheme is loaded, not only the HUD built");
        hud.Viewport.Scripts.ShouldNotBeNull("wired as an overlay wires it, for a seek heard before any overlay");
        new[] { hud.DeathNotice.SoundEmitter, hud.Chat.SoundEmitter, hud.MatchStatus.SoundEmitter, hud.ItemEffectMeters.SoundEmitter, hud.Viewport.SoundEmitter }
            .ShouldAllBe(emitter => emitter != null, "an event heard by the opening seek has a sound to play");
        window.Asked.ShouldBeEmpty("loading the scheme asks the window about no tick: no HUD frame ran");

        window.Overlay(101);

        hud.Viewport.Context.ShouldBeSameAs(loaded, "the first frame on the same screen loads the scheme no more");
    }

    /// <remarks>
    /// **A HUD particle effect finds its system at the load's layout** (B941 review 3): `CTFParticlePanel::ApplySettings`
    /// resolves each `ParticleEffects` entry as it reads it (TfParticlePanel.cs:254), and only a `start` command retries
    /// one left without, so the level's systems must be on the viewport before the layout. The control: a name the level
    /// does not have resolves to nothing.
    /// </remarks>
    [Test]
    public void LoadHud_WithAParticlePanelInTheLayout_ResolvesItsSystemAtTheLayout()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", System.IO.Path.GetRandomFileName());
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource", "UI"));

        try
        {
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "resource", "ClientScheme.res"), []);
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "resource", "UI", "HudMatchStatus.res"), """
                "Resource/UI/HudMatchStatus.res"
                {
                    "FrontParticlePanel"
                    {
                        "ControlName" "CTFParticlePanel" "fieldName" "FrontParticlePanel" "wide" "640" "tall" "480" "visible" "1"
                        "ParticleEffects"
                        {
                            "0" { "particle_xpos" "c0" "particle_ypos" "c0" "particleName" "hud_fx" }
                            "1" { "particle_xpos" "c0" "particle_ypos" "c0" "particleName" "not_in_the_level" }
                        }
                    }
                }
                """);
            Window window = new(hud: folder);
            GameContent game = window.Game.ShouldNotBeNull();
            window.Game = null;
            window.Overlay(100);
            window.Game = game;
            Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase)
            {
                ["hud_fx"] = new("hud_fx", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            };

            window.Frames.LoadHud(new HudConVars(null, null), (systems, null)).ShouldBeTrue();

            TfParticlePanel panel = (TfParticlePanel)window.Frames.Hud.ShouldNotBeNull().MatchStatus.FindChildByName("FrontParticlePanel").ShouldNotBeNull();
            (panel.Effects[0].System is not null, panel.Effects[1].System is null).ShouldBe((true, true));
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    /// <remarks>
    /// **A scheme that cannot be read leaves the HUD to the first frame, and throws nothing** (B941 review 1): the load runs
    /// inside the demo's open, where a throw would fail the open. Here the chosen HUD's `ClientScheme.res` is held open with
    /// no sharing; the HUD's read answers it as absent. The control: the same HUD unlocked loads.
    /// </remarks>
    [Test]
    public void LoadHud_WithTheSchemeUnreadable_LeavesTheHudToTheFirstFrame()
    {
        // Its own folder per run: the temp folder is shared by every worktree's run, and the lock below is exclusive.
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", System.IO.Path.GetRandomFileName());
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource"));

        try
        {
            string scheme = System.IO.Path.Combine(folder, "resource", "ClientScheme.res");
            System.IO.File.WriteAllBytes(scheme, []);
            Window window = new(hud: folder);
            GameContent game = window.Game.ShouldNotBeNull();
            HudConVars conVars = new(null, null);
            window.Game = null;
            window.Overlay(100);
            window.Game = game;

            using (new System.IO.FileStream(scheme, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
            {
                window.Frames.LoadHud(conVars, default).ShouldBeFalse();
            }

            window.Frames.LoadHud(conVars, default).ShouldBeTrue("the control: unlocked, the same HUD loads");
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void BuildOverlay_WithAnInstallOpen_BuildsTheHudOnceAndAsksTheWindowAtTheOverlaysTick()
    {
        Window window = new();

        window.Frames.HasHud.ShouldBeFalse("the control: nothing is built before the first overlay");

        VguiDrawList first = window.Overlay(100).ShouldNotBeNull();
        VguiDrawList second = window.Overlay(101).ShouldNotBeNull();

        window.Frames.HasHud.ShouldBeTrue();
        second.ShouldBeSameAs(first, "one surface for the life of the install");

        // The first overlay is a reset no seek led to, so it runs the HUD's pre-roll first, from the demo's first tick (D275).
        window.Asked.ShouldBe([.. Enumerable.Range(Timeline.FirstTick, 100 - Timeline.FirstTick + 1), 101]);
        window.Positions.ShouldBe(2, "cl_showpos is read when the tools panel is framed, once an overlay");
        window.Clocks.ShouldBe(2);
    }

    /// <remarks>
    /// **A model the HUD's paint packed is on the device before the frame draws** (B779 review 16): the engine loads and
    /// draws in one frame (basemodelpanel.cpp:407, mdlpanel.cpp:185), but the scene's upload (`MomentScene.Pack`) runs
    /// from the moment's show, before the overlay (`FrameSequence.Run`), and a paused still camera shows no moment at all.
    /// So the overlay uploads what its paint grew before it returns, and `Draw` follows it. The load is made INSIDE the
    /// HUD's frame (review 17 item 1), as a model panel's paint makes it — through `VguiHud.FrameStarted`, since the harness
    /// has no install and so no scheme to paint with. Uploading before the HUD's frame would hand over a set without it.
    /// The controls: the frame did load it, and nothing was packed before the overlay.
    /// </remarks>
    [Test]
    public void BuildOverlay_AModelThePaintPacked_IsUploadedBeforeTheOverlayReturns()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();
        RecordingUpload upload = new();

        window.Overlay(100);
        window.Moment.Upload = upload;
        window.Models.Geometry = SignGeometry(path);
        StrongBox<int> loads = LoadInTheHudFrame(window, path);
        window.Models.FindMdl(path).ShouldBeNull("the control: nothing packed before the overlay");

        window.Overlay(101);

        loads.Value.ShouldBe(1, "the control: the HUD's frame ran the load");
        upload.Uploaded.ShouldHaveSingleItem().ShouldContain(path);
        window.Models.Grown.ShouldBeFalse("the set was told its contents reached the device");
    }

    /// <remarks>
    /// **An overlay with nothing grown uploads nothing** (review 17 item 2): the upload rebuilds the whole set, so the
    /// overlay's `UploadGrown` hands it over only when the set grew. One load, then three overlays: one upload. The
    /// control: the first overlay uploaded the load.
    /// </remarks>
    [Test]
    public void BuildOverlay_ThreeOverlaysAfterOneLoad_UploadOnce()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();
        RecordingUpload upload = new();

        window.Overlay(100);
        window.Moment.Upload = upload;
        window.Models.Geometry = SignGeometry(path);
        _ = LoadInTheHudFrame(window, path);

        window.Overlay(101);
        upload.Uploaded.Count.ShouldBe(1, "the control");
        window.Overlay(102);
        window.Overlay(103);

        upload.Uploaded.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **With no device the growth waits for one** (review 17 item 2): the overlay has nothing to hand the set to, and the
    /// set stays grown, so the first upload after a device is set takes it. The control: the paint did grow the set.
    /// </remarks>
    [Test]
    public void BuildOverlay_WithNoDevice_LeavesTheSetGrown()
    {
        const string path = "models/vgui/round_sign.mdl";
        Window window = new();

        window.Overlay(100);
        window.Models.Uploaded();
        window.Models.Geometry = SignGeometry(path);
        _ = LoadInTheHudFrame(window, path);
        window.Moment.Upload.ShouldBeNull("the control: no device");

        window.Overlay(101);

        window.Models.FindMdl(path).ShouldNotBeNull("the control: the paint grew the set");
        window.Models.Grown.ShouldBeTrue();
    }

    /// <summary>
    /// A model loaded inside the HUD's frame, as a model panel's paint loads one: through `VguiHud.FrameStarted`, since the
    /// harness has no install and so no scheme to paint with. Counts its runs.
    /// </summary>
    private static StrongBox<int> LoadInTheHudFrame(Window window, string path)
    {
        StrongBox<int> loads = new(0);

        window.Frames.Hud.ShouldNotBeNull().FrameStarted = () =>
        {
            loads.Value++;
            window.Models.LoadMdl(path);
        };

        return loads;
    }

    /// <summary>An upload that records the paths it was handed, each call.</summary>
    private sealed class RecordingUpload : IModelUpload
    {
        public List<List<string>> Uploaded { get; } = [];

        public bool HasModels => Uploaded.Count > 0;

        public void UploadModels(EntityModelSet models) => Uploaded.Add([.. models.Paths]);
    }

    /// <remarks>
    /// **The HUD's model panels load through the presenter's model set in the call** (B779 review 15): after a load the set
    /// has forgotten every model, and a skip's batch or the HUD's first frame can set a panel up before any precache lists
    /// it. The engine's `SetupModel` loads the model in the call (`InitializeAsClientEntity`, basemodelpanel.cpp:407), so
    /// ours asks the set to (`EntityModelSet.LoadMdl`), and the model is packed for the device with it. The control: the
    /// load forgot the model.
    /// </remarks>
    [Test]
    public void UpdateModel_AfterALoadWithNothingPacked_LoadsThePanelsModelThroughTheModelSet()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Models.LevelShutdown();
        window.Frames.ClearMap();
        window.Models.FindMdl("models/vgui/round_sign.mdl").ShouldBeNull("the control: the load forgot the model");

        sign.UpdateModel();

        sign.SetUpModel.ShouldNotBeNull();
        window.Models.FindMdl("models/vgui/round_sign.mdl").ShouldNotBeNull("packed by the set-up");
    }

    /// <remarks>
    /// **A level change after a level releases the HUD's model panels' models and marks them dirty** (B779 reviews 3, 4, 8, 9,
    /// 10). Both halves run from `FramePresenter.ClearMap`, which `ViewerPresenter.ClearMap` runs before every load: the old
    /// level's shutdown releases each `CModelPanel`'s model with every client entity (`cl_entitylist->Release()`,
    /// `cdll_client_int.cpp:1735`), and the new map's `game_newmap` marks the panel dirty (`basemodelpanel.cpp:56`,
    /// :196-205) so it sets its model up again from the new level's frames. **The shutdown runs at every load** (B779 review
    /// 12): it releases exactly what the panels hold, paired with the model set forgetting its models, whatever the load
    /// before came to (a map, none, superseded, failed). Here: a frame, a load, the sign set up again, a frame, a second
    /// load. The control: the round sign, set up, is clean before the change.
    /// </remarks>
    [Test]
    public void ClearMap_AfterAFrameOfALevel_ReleasesTheModelPanelsModelsAndMarksThemDirty()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();
        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: set up again after the first load");
        window.Overlay(101);
        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull("the level's shutdown released it (cdll_client_int.cpp:1735)");
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **A panel set up before the first load is released by it** (B779 reviews 12-14): the first load's model-set shutdown
    /// clears the set (`EntityModelSet.LevelShutdown`), and the panels go with it. The engine's first load returns early
    /// (`cdll_client_int.cpp:1714-1715`) and would keep such a model until the dirty `SetupModel` replaces it — a
    /// divergence on paper only: in the viewer nothing sets a panel up before the first load (no timeline, so no local
    /// player, no paint, no event, no skip; finding 75). The sign here is set up by hand (`SignWithAModel`), which is
    /// also the control.
    /// </remarks>
    [Test]
    public void ClearMap_AfterAFrameBeforeAnyLoad_ReleasesTheModelPanelsModelsAndMarksThemDirty()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull("the first load released what was set up before it");
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **Every load releases what was set up since the last** (B779 review 12, replacing review 10's flag): the model set
    /// forgets its models at every load (`ViewerPresenter.ClearMap`), so the panels must too, whatever ran between — a
    /// frame or only a skip's events setting the panel up. A load, the sign set up again with no frame, a second load:
    /// released again.
    /// </remarks>
    [Test]
    public void ClearMap_Twice_TheSecondReleasesWhatWasSetUpBetween()
    {
        Window window = new();
        VguiModelPanel sign = SignWithAModel(window);

        window.Frames.ClearMap();
        sign.SetUpModel.ShouldBeNull("the control: the first load released it");

        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: set up again with no frame between");
        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull();
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <remarks>
    /// **Nothing set up, the panel still marked dirty** (B779 reviews 9, 12 and 13): ours runs the shutdown at every load,
    /// and the new map's event (`game_newmap`, basemodelpanel.cpp:196-205) marks a panel dirty whether or not it held a
    /// model. Only deleting the event half can redden this; with nothing set up, no shutdown fault is visible, so it claims
    /// no release. The control: the sign was clean before the load.
    /// </remarks>
    [Test]
    public void ClearMap_WithNothingSetUp_MarksThePanelDirty()
    {
        Window window = new();
        window.Overlay(100);
        VguiModelPanel sign = window.Frames.Hud.ShouldNotBeNull().MatchStatus.RoundSignModel;
        sign.UpdateModel();
        sign.SetUpModel.ShouldBeNull("the control: nothing set up");
        sign.PanelDirty.ShouldBeFalse("the control: clean before the load");

        window.Frames.ClearMap();

        sign.SetUpModel.ShouldBeNull();
        sign.PanelDirty.ShouldBeTrue();
    }

    /// <summary>An empty scheme's context, for a panel's own settings: the install of nothing has no `ClientScheme.res`.</summary>
    private static VguiContext Context()
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, 720), scheme.Find("Fonts")!, 1280, 720, "english");
    }

    /// <summary>One bone at the origin, one sequence: enough for a panel to set the model up.</summary>
    private static PropModels.SkinnedModel OneBone()
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [(0, [new StudioSequence(Animation: 0, Flags: 0, Label: "idle", Blend: null, Activity: "idle", ActivityWeight: 1)])];

        return new PropModels.SkinnedModel(
            Bones:
            [
                new StudioBone(
                    Name: "root",
                    Parent: -1,
                    Position: (0f, 0f, 0f),
                    Rotation: (0f, 0f, 0f, 1f),
                    PoseToBone: new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f },
                    Flags: ~0),
            ],
            Models: [[]],
            Sequences: StudioSequenceTable.Merge(groups),
            Groups: groups,
            PoseParameters: [],
            MasterPose: []);
    }

    /// <summary>A loader answering a one-bone, two-corner model for <paramref name="path"/> alone.</summary>
    private static Func<string, PropModels.ModelFrames?> SignGeometry(string path)
    {
        PropModels.ModelFrames frames = new(
            [
                new PropVertex[]
                {
                    new(0f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) },
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: OneBone());

        return requested => requested == path ? frames : null;
    }

    /// <summary>The HUD built, its round sign given a model the presenter's set has packed, and set up.</summary>
    private static VguiModelPanel SignWithAModel(Window window)
    {
        const string path = "models/vgui/round_sign.mdl";

        window.Models.Geometry = SignGeometry(path);
        window.Models.Precache([path]);
        window.Overlay(100);

        VguiHud hud = window.Frames.Hud.ShouldNotBeNull();
        VguiModelPanel sign = hud.MatchStatus.RoundSignModel;

        sign.ApplySettings(
            KeyValuesTree.Load(
                Encoding.UTF8.GetBytes($$"""
                    "Panel" { "fieldName" "Panel" "wide" "100" "tall" "100" "model" { "modelname" "{{path}}" } }
                    """),
                "panel.res",
                _ => null),
            Context());
        sign.UpdateModel();
        sign.SetUpModel.ShouldNotBeNull("the control: the sign has a model");
        sign.PanelDirty.ShouldBeFalse("the control");

        return sign;
    }

    /// <summary>
    /// **The HUD's script sounds over a seek's window are dealt as the played frames dealt them, silently** (D270, above
    /// Valve; B876 item 2, the lead's call): the HUD asks for a three-wave script at 400 and 450 of the window (367-499) of a
    /// seek to 500, and the deck the seek lands with is the one a presenter that dealt exactly those two, from a fresh
    /// script, leaves — the script is the view's, so no checkpoint carries it and the window deals it from every wave
    /// available. Nothing is played. The control: with no HUD sound the deck is another.
    /// </summary>
    /// <param name="asks">Whether the HUD asks for the sound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowMoment_AHudSoundInTheWindow_IsDealtSilentlyAsThePlayedFramesDealtIt(bool asks)
    {
        const string Waves = "\t\"rndwave\"\n\t{\n\t\t\"wave\" \"a.wav\"\n\t\t\"wave\" \"b.wav\"\n\t\t\"wave\" \"c.wav\"\n\t}\n";
        Window window = new(hintWaves: Waves);
        window.Sound.Schedule = new SoundSchedule([]);
        window.Overlay(0);

        if (asks)
        {
            window.InAsk = tick =>
            {
                if (tick % 50 == 0)
                {
                    window.Frames.HudSound(tick, "Hud.Hint", hudReplaying: false);
                }
            };
        }

        window.Seek(500d);
        window.Sound.Update(new ScriptWaveDeckConformanceTests.Silent(), 500, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, move: window.Frames.Skip);

        SoundPresenter played = SoundPresenter.DealsOnly(window.Sound.Scripts!, []);

        // A paused seek's window runs through its target, the played frame before the paused landing (review 7 C).
        foreach (int tick in new[] { 400, 450, 500 })
        {
            played.Emit(HudSounds.Emit(tick, "Hud.Hint", window.Sound.Scripts!.Entries).ShouldNotBeNull());
            played.DealOnly(tick);
        }

        string expected = played.SaveDeck().Fingerprint();

        window.Sound.Emitted.ShouldBeEmpty("dealt, never played");
        (window.Sound.SaveDeck().Fingerprint() == expected).ShouldBe(asks);
    }

    /// <summary>
    /// **A seek's HUD hears the whole HUD reach before its target, a frame a tick** (D275, above Valve; B876): each tick from
    /// `target - WindowReach.HudTicks` (800 at the defaults) asks the window about itself once, as the playthrough's frame at
    /// that tick did — the ticks before the scene's window and the window's alike — and nothing else. TF2's skip ran a HUD
    /// frame per 99 packets, which the viewer's HUD heard until B876; until D275 only the 133-tick window was heard
    /// (superseded: `ShowMoment_OnceTheHudExists_AsksTheWindowAtEachWindowTick`). The control: the overlay after the landing
    /// asks at the target.
    /// </summary>
    [Test]
    public void ShowMoment_OnceTheHudExists_AsksTheWindowAtEachTickOfTheHudsReach()
    {
        Window window = new();
        int target = Timeline.FirstTick + 1500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        reach.ShouldBe(800, "the control: the defaults' reach is the chat's twelve seconds");

        // Paused: the window runs through the target (review 7 C).
        window.Asked.ShouldBe([.. Enumerable.Range(target - reach, reach + 1)]);
        window.Asked.Clear();
        window.Overlay(target);
        window.Asked.ShouldBe([target]);
    }

    /// <summary>
    /// **A seek's HUD reach is the watcher's own fade times, not the defaults** (D278; D275): `hud_saytext_time` 20 keeps a chat
    /// line twenty seconds (hud_basechat.cpp:37), a `hud_deathnotice_time` of 10 keeps the local player's notice twenty
    /// (doubled, hud_basedeathnotice.cpp:923-931), and a streak banner shows `cl_hud_killstreak_display_time` (tf_hud_deathnotice.cpp:161),
    /// so the seek hears that long before its target. Until D278 the feed's settings were never set in production and every
    /// seek heard the defaults' twelve. The control: each reach is longer than the defaults'.
    /// </summary>
    [TestCase("hud_saytext_time", "20", 20d)]
    [TestCase("hud_deathnotice_time", "10", 20d)]
    [TestCase("cl_hud_killstreak_display_time", "22", 22d)]
    public void Seek_AWatcherWithALongerFade_HearsThatFadeBeforeTheTarget(string conVar, string value, double seconds)
    {
        Window window = new() { ClientConVars = name => name == conVar ? value : null };
        int target = Timeline.FirstTick + 1500;
        WindowSettings expected = conVar switch
        {
            "hud_saytext_time" => new WindowSettings(SayTextSeconds: seconds),
            "hud_deathnotice_time" => new WindowSettings(DeathNoticeSeconds: seconds / 2d),
            _ => new WindowSettings { KillStreakSeconds = seconds },
        };
        int reach = WindowReach.HudTicks(expected, Timeline.IntervalPerTick);

        reach.ShouldBeGreaterThan(WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick), "the control: longer than the defaults'");

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        window.Asked.ShouldBe([.. Enumerable.Range(target - reach, reach + 1)]);
    }

    /// <summary>
    /// **A seek spread over frames hears its HUD reach a frame's share at a time, and a frame between hears nothing** (D275):
    /// with `SkipsAcrossFrames`, the HUD's ticks before the window take at most `HudTicksPerFrame` a frame, and an overlay
    /// drawn between batches asks the window nothing — a frame at the transport's tick would be heard out of order. The landing
    /// hears every tick once, in order, as the one-call seek does. The control: the one-call seek asks the same ticks.
    /// </summary>
    [Test]
    public void StepSkip_ASeekSpreadOverFrames_HearsEachTickOfTheHudsReachOnceInOrder()
    {
        int target = Timeline.FirstTick + 1500;
        Window once = new();
        Window spread = new();

        once.Overlay(Timeline.FirstTick);
        once.Asked.Clear();
        once.Seek(target);

        spread.Overlay(Timeline.FirstTick);
        spread.Asked.Clear();
        spread.Frames.SkipsAcrossFrames = true;
        spread.Seek(target);

        int frames = 0;
        int mostInAFrame = 0;

        while (spread.Frames.Skipping)
        {
            int before = spread.Asked.Count;

            spread.Step(0.016f, () => spread.Overlay(target));
            mostInAFrame = Math.Max(mostInAFrame, spread.Asked.Count - before);
            frames++;
        }

        frames.ShouldBeGreaterThan(4, "the control: the seek was spread");
        mostInAFrame.ShouldBeLessThanOrEqualTo(FramePresenter.HudTicksPerFrame);
        // The last frame's overlay, after its landing, asks at the target once more.
        spread.Asked.ShouldBe([.. once.Asked, target]);
    }

    /// <summary>
    /// **The freeze callouts walk the host's corpses** (D283 group F, round 7 follow-up): `WithFreezeCallouts` hands
    /// <see cref="FreezeCalloutSources.Of"/> the list `FreezeCalloutCorpses` gives, whose places key the simulated gibs and
    /// roots. Once the host has a frame that is the host's list itself; the control: with no host frame, the timeline's.
    /// The gibs either list gives are held by `HostCorpseReadersTests.SpawnedGibs_AfterADeathTheHostNeverBuilt_AreTheTimelinesNone`.
    /// </summary>
    [Test]
    public void FreezeCalloutCorpses_WithAHostFrame_IsTheHostsList()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, damageCustom: 20,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        Window window = new(timeline);
        TimelineMoments moments = new(timeline) { Playback = playback };
        window.Moments.Source = moments;

        IReadOnlyList<SceneRagdoll>? before = window.Frames.FreezeCalloutCorpses(timeline);
        moments.VisionFrameAt(double.NegativeInfinity, 106);
        moments.PropsAt(106, new List<SceneProp>());

        before.ShouldBeSameAs(timeline.Corpses, "the control: no host frame yet");
        window.Frames.FreezeCalloutCorpses(timeline).ShouldBeSameAs(playback.Host.Corpses.All);
    }

    /// <summary>
    /// **The freeze cam's callouts are handed the drawn list** (D283 group F, round 8, all but GLM): the call site in
    /// `WithFreezeCallouts`, which a revert to the timeline's corpses left green. A freeze-cam state with a local player asks
    /// for its callouts, and what `FreezeCalloutSources.Of` is handed is read; the control: outside the freeze cam nothing
    /// is asked.
    /// </summary>
    [Test]
    public void WithFreezeCallouts_WithAHostFrame_HandsTheCalloutsTheHostsList()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, damageCustom: 20,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        Window window = new(timeline);
        TimelineMoments moments = new(timeline) { Playback = playback };
        window.Moments.Source = moments;
        moments.VisionFrameAt(double.NegativeInfinity, 106);
        moments.PropsAt(106, new List<SceneProp>());
        List<IReadOnlyList<SceneRagdoll>?> handed = [];
        window.Frames.FreezeCalloutsOf = (_, _, corpses, _, _, _, _) =>
        {
            handed.Add(corpses);
            return null;
        };
        ViewFrame frame = new(timeline, null, null, 106, 106d, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50) { TransportPaused = true };
        HudState freezing = default(HudState) with { HasLocalPlayer = true, ObserverMode = ObserverModes.FreezeCam };

        (window.Frames.WithFreezeCallouts(freezing with { ObserverMode = ObserverModes.Chase }, 106, frame).FreezeCallouts is null)
            .ShouldBeTrue("the control: outside the freeze cam nothing is asked");
        window.Frames.WithFreezeCallouts(freezing, 106, frame).FreezeCallouts.ShouldNotBeNull().Invoke();

        handed.ShouldHaveSingleItem().ShouldBeSameAs(playback.Host.Corpses.All);
    }

    /// <summary>
    /// **A played frame's events find the flags the frame BEFORE computed** (`BuildOverlay`; B873 review 9, items 1-2;
    /// `cdll_client_int.cpp:2151`): the moment is shown first, so its computation is this frame's, and the events of its
    /// packets fired before it. Frame 1 draws `FirstTick + 100` with <paramref name="before"/>, frame 2 draws `+ 200` with
    /// <paramref name="now"/> — shown twice, as `ReprojectScene` does when the camera moved — and crosses an
    /// `object_destroyed`, whose `CTFHudDeathNotice` reads Pyro vision (`tf_hud_deathnotice.cpp:790`). Red with `VisionDrawn`
    /// passed, the second show shifting the held flags, or 0.
    /// </summary>
    /// <param name="before">The flags frame 1 computes.</param>
    /// <param name="now">The flags frame 2 computes.</param>
    [TestCase(0, VisionModels.PyroFlag)]
    [TestCase(VisionModels.PyroFlag, 0)]
    public void BuildOverlay_AFrameReshownAfterTheCameraMoved_ResolvesItsEventsWithTheFrameBeforesFlags(int before, int now)
    {
        DemoTimeline timeline = WithAnObjectDestroyedAt(Timeline.FirstTick + 150);
        Window window = new(timeline);
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = before };
        window.Moments.Source = source;
        int first = timeline.FirstTick + 100;
        int second = timeline.FirstTick + 200;

        window.Moments.Show(first, Playing(first));
        window.Overlay(first);
        source.VisionFlags = now;
        window.Moments.Show(second, Playing(second));
        window.Moments.Show(second, Playing(second));
        window.Overlay(second);

        window.Frames.HudEventsHeard.Select(heard => (heard.Event.Name, heard.LocalVisionFlags)).ShouldBe([("object_destroyed", before)]);
    }

    /// <summary>
    /// **The first overlay of a demo opened part-way runs the HUD's pre-roll first, event by event** (B873 review 10, item 3;
    /// B876; D275): the kill at `FirstTick + 150` is heard at its own tick of the pre-roll, finding the flags the playthrough
    /// one frame a tick gave it (<c>VisionPlayedBefore</c>, D270), not the frame's drawn flags. Red with this frame's flags,
    /// the frame before's (none: 0), or one value for the pre-roll. Every frame's events are read as each asks its state.
    /// </summary>
    /// <param name="heard">The flags the playthrough gave the kill.</param>
    /// <param name="drawn">The flags the first frame computes.</param>
    [TestCase(VisionModels.PyroFlag, 0)]
    [TestCase(0, VisionModels.PyroFlag)]
    public void BuildOverlay_TheFirstFrameOfADemoOpenedPartWay_ReplaysEachEventWithThePlaythroughsFlags(int heard, int drawn)
    {
        int kill = Timeline.FirstTick + 150;
        DemoTimeline timeline = WithAnObjectDestroyedAt(kill);
        Window window = new(timeline);
        window.Moments.Source = new MomentPresenterTests.StubSource
        {
            Recorder = null,
            VisionFlags = drawn,
            PlayedBefore = tick => (int)tick == kill ? heard : drawn,
        };
        int opened = timeline.FirstTick + 200;
        List<(string, int)> events = [];

        window.InAsk = _ => events.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags)));
        window.Moments.Show(opened, Playing(opened));
        window.Overlay(opened);

        events.ShouldBe([("object_destroyed", heard)]);
    }

    /// <summary>
    /// **A seek's window is heard as the playthrough heard it, whichever way it went** (D270, above Valve; B876): a rewind
    /// (400 to 300) and forward skips inside the feed's window (100 to 300, and 0 to 300 with the flags swapped) each replay the window at
    /// the next overlay, the kill at `FirstTick + 150` finding the flags the playthrough gave it (<c>VisionPlayedBefore</c>),
    /// not the frame's drawn ones. Superseded with TF2's skip, each asserting a batch's or a read loop's flags (B873 reviews
    /// 9-11): `ShowMoment_AKillInASkipsSecondBatch_…`, `StepSkip_TwoBatchesInOneHostFrame_…` (two),
    /// `StepSkip_APausedLandingReprojected_…` and `ShowMoment_ABackSkipsFirstBatch_…`. Red with the forward skip inside the
    /// window not replaying it (the drawn flags, or no event).
    /// </summary>
    /// <param name="from">Where the seek starts.</param>
    /// <param name="heard">The flags the playthrough gave the kill.</param>
    /// <param name="drawn">The flags every frame computes.</param>
    [TestCase(400, VisionModels.PyroFlag, 0)]
    [TestCase(100, VisionModels.PyroFlag, 0)]
    [TestCase(0, 0, VisionModels.PyroFlag)]
    public void ShowMoment_ASeeksWindow_ResolvesEachEventWithThePlaythroughsFlags(int from, int heard, int drawn)
    {
        int kill = Timeline.FirstTick + 150;
        DemoTimeline timeline = WithAnObjectDestroyedAt(kill);
        Window window = new(timeline);
        window.Moments.Source = new MomentPresenterTests.StubSource
        {
            Recorder = null,
            VisionFlags = drawn,
            PlayedBefore = tick => (int)tick == kill ? heard : drawn,
        };
        int target = timeline.FirstTick + 300;
        List<(string, int)> events = [];

        window.Seek(timeline.FirstTick + from, showsMoments: true);
        window.Overlay(timeline.FirstTick + from);

        // Each HUD frame's events, read as it asks its state: the pre-roll's ticks before the window as well (D275).
        window.InAsk = _ => events.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags)));
        window.Seek(target, showsMoments: true);
        window.Overlay(target);

        events.Distinct().ShouldBe([("object_destroyed", heard)]);
    }

    /// <summary>
    /// **A paused rewind's window renders a frame a tick, and the landing is the paused frame after it** (D270, above Valve;
    /// B876): the window (167-300, through the target because the seek is paused: review 7 C) is the playthrough's frames, each
    /// reading on from the tick before, so the landing's held flags are what playing through computed; the landing is what
    /// pausing there draws, a paused frame reading its own tick (review 7 G: no longer D246's jump, which no playthrough
    /// frame is). Paused at 400, a rewind to 300 asks the vision flags 134 times reading 166 to 299, then once reading 300.
    /// Superseded: B873 review 12, item 7's "renders once, at its landing", and the landing as a jump.
    /// </summary>
    [Test]
    public void ShowMoment_APausedRewind_RendersItsWindowATickAFrameAndLandsPaused()
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;

        window.Seek(Timeline.FirstTick + 400, showsMoments: true, playing: false);
        int before = source.VisionReads.Count;
        window.Seek(target, showsMoments: true, playing: false);
        List<double> reads = [.. source.VisionReads.Skip(before)];

        window.ShouldSatisfyAllConditions(
            // The window runs through the target, the played frame before the paused landing (review 7 C).
            () => reads.ShouldBe([.. Enumerable.Range(target - SceneCheckpoints.PreRollTicks - 1, SceneCheckpoints.PreRollTicks + 2).Select(static read => (double)read)]),
            () => window.Moments.ShowsSkipFrames.ShouldBeFalse());
    }

    /// <summary>
    /// **Every pre-roll tick in a host frame reads on from the one before, as the pass's do** (D271; B876 review 7 D): the
    /// seek's batch is posed inside one host frame, but each light tick, like each window tick, is its own frame of the
    /// playthrough. A cold seek to 400 starts as a jump (the pass's first frame); a rewind to 350, restored from the checkpoint
    /// at 133, reads its first tick on from 133, as the pass did when it reached 134; each landing reads on from the tick
    /// before, as the playthrough's frame there does. The control: the seeks posed light ticks.
    /// </summary>
    [Test]
    public void ShowMoment_ASeekInAHostFrame_ReadsEveryPreRollTickOnFromTheOneBefore()
    {
        Window window = new();
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;

        List<(double Read, double Tick)> Seek(int target)
        {
            int before = source.FrameStarts.Count;

            window.Frames.HostFrame(open: true);
            window.Seek(target, showsMoments: true);
            window.Frames.HostFrame(open: false);

            return [.. source.FrameStarts.Skip(before).Zip(source.FrameTicks.Skip(before))];
        }

        int coldTarget = Timeline.FirstTick + 400;
        int rewindTarget = Timeline.FirstTick + 350;
        int restored = (rewindTarget - SceneCheckpoints.PreRollTicks) / SceneCheckpoints.SpacingTicks * SceneCheckpoints.SpacingTicks;

        // The landing included: it is the playthrough's frame at the target, reading on as well (review 7 G).
        List<(double Read, double Tick)> cold = Seek(coldTarget);
        List<(double Read, double Tick)> rewind = Seek(rewindTarget);

        // The rig's frames cover no demo time, so each seek is paused: its window runs through the target, and the landing is
        // the frame after it at the same tick (review 7 C).
        cold[^2].ShouldBe((coldTarget - 1d, coldTarget), "the cold seek's window ends on its target");
        cold[^1].ShouldBe((coldTarget, coldTarget), "the cold seek's landing");
        rewind[^1].ShouldBe((rewindTarget, rewindTarget), "the rewind's landing");

        restored.ShouldBeGreaterThan(Timeline.FirstTick, "the control: the rewind restores a checkpoint");
        cold.Count.ShouldBeGreaterThan(SceneCheckpoints.PreRollTicks + 1, "the control: light ticks were posed");
        cold[0].ShouldBe((double.NegativeInfinity, Timeline.FirstTick), "a cold seek starts as a jump");
        rewind[0].ShouldBe(((double)restored, restored + 1d), "on from the restored checkpoint");

        foreach (List<(double Read, double Tick)> seek in new[] { cold, rewind })
        {
            for (int at = 1; at < seek.Count; at++)
            {
                seek[at].Read.ShouldBe(seek[at - 1].Tick, $"the frame at {seek[at].Tick}");
            }
        }
    }

    /// <summary>
    /// **A paused seek's window samples as playing, and only its landing as paused** (D270; B876 review 7 C): the window's
    /// ticks are the playthrough's played frames, so every sample of the rewind to 300 interpolates, through the target,
    /// and the landing — the paused frame after it — does not. The control: the landing is sampled paused.
    /// </summary>
    [Test]
    public void ShowMoment_APausedRewind_SamplesItsWindowAsPlayingAndItsLandingPaused()
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;

        window.Seek(Timeline.FirstTick + 400, showsMoments: true, playing: false);
        int before = source.PlayerSamples.Count;
        window.Seek(target, showsMoments: true, playing: false);
        List<(double Tick, bool Interpolating)> samples = [.. source.PlayerSamples.Skip(before)];

        samples[^1].ShouldBe((target, false), "the control: the landing is paused");
        samples[..^1].ShouldAllBe(static sample => sample.Interpolating);
        samples[^2].Tick.ShouldBe(target, "the window's last played frame is the target");
    }

    /// <summary>
    /// **A rewind spread over host frames renders nothing between its pre-roll batches** (B873 review 13, item 4, Fable):
    /// with `SkipsAcrossFrames`, `StepSkip` shows the tick posed last after each batch, which is no frame of the playthrough,
    /// so it asks no vision flags; the window's ticks render one a tick (D270, B876) and the landing asks once, paused.
    /// </summary>
    [Test]
    public void StepSkip_ARewindAcrossFrames_RendersOnlyItsWindowAndItsLanding()
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        window.Frames.SkipsAcrossFrames = true;
        window.Seek(Timeline.FirstTick + 400, showsMoments: true, playing: false);

        for (int frame = 0; frame < 50; frame++)
        {
            window.Step(0.016f);
        }

        int before = source.VisionReads.Count;
        window.Seek(target, showsMoments: true, playing: false);

        for (int frame = 0; frame < 50; frame++)
        {
            window.Step(0.016f);
        }

        List<double> reads = [.. source.VisionReads.Skip(before)];

        // Paused: the window runs through the target (review 7 C), and the landing is the paused frame reading its own tick (G).
        reads.ShouldBe([.. Enumerable.Range(target - SceneCheckpoints.PreRollTicks - 1, SceneCheckpoints.PreRollTicks + 2).Select(static read => (double)read)]);
    }

    /// <summary>
    /// **A reset window's events take the playthrough's flags, and the frame before's where the source has none** (B876):
    /// red with the fallback 0.
    /// </summary>
    /// <param name="heard">What the source answers for the event.</param>
    /// <param name="expected">The flags the event carries.</param>
    [TestCase(4, 4)]
    [TestCase(null, 2)]
    public void ResolveFrame_AResetWindow_TakesThePlaythroughsFlagsAndFallsBackToTheFrameBefore(int? heard, int expected)
    {
        MomentPresenterTests.StubSource source = new() { Recorder = null, PlayedBefore = _ => heard };
        SceneGameEvent fired = new(Timeline.FirstTick + 5, "object_destroyed", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = 0 };

        IReadOnlyList<HudGameEvent> events = HudEventFeed.ResolveFrame(Timeline, [fired], "cp_test", true, source, new VisionFrame(2, 2, new ConVarPlayback()));

        (source.HeardTicks.Single(), events.Single().LocalVisionFlags).ShouldBe((Timeline.FirstTick + 5, expected));
    }

    /// <summary>
    /// **An event a host read keeps the flags the host stamped on it** (<see cref="SceneGameEvent.Vision"/>, D283 group G),
    /// over the playthrough's answer in a reset window and the frame before's in a played one. The control: unstamped, the
    /// playthrough's 4 and the frame before's 2.
    /// </summary>
    /// <param name="reset">Whether the window is a reset's.</param>
    /// <param name="stamp">The host's stamp, or null for an event of the timeline's.</param>
    /// <param name="expected">The flags the event carries.</param>
    [TestCase(true, 8, 8)]
    [TestCase(false, 8, 8)]
    [TestCase(true, null, 4)]
    [TestCase(false, null, 2)]
    public void ResolveFrame_AHostsEvent_TakesItsStamp(bool reset, int? stamp, int expected)
    {
        MomentPresenterTests.StubSource source = new() { Recorder = null, PlayedBefore = _ => 4 };
        SceneGameEvent fired = new(Timeline.FirstTick + 5, "object_destroyed", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>())
        {
            Read = 0,
            Vision = stamp,
        };

        IReadOnlyList<HudGameEvent> events = HudEventFeed.ResolveFrame(Timeline, [fired], "cp_test", reset, source, new VisionFrame(2, 2, new ConVarPlayback()));

        events.Single().LocalVisionFlags.ShouldBe(expected);
    }

    /// <summary>
    /// **End to end through the production source: a seek's event hears the playthrough** (D270, above Valve; B876): a POV
    /// demo writes two packets a tick; the game rules turn Halloween on at tick 20 and off at 110 (`m_nMapHolidayType`,
    /// `c_tf_player.cpp:8092-8095`), and an `object_destroyed` at 85 (`tf_hud_deathnotice.cpp:790`) resolves, after a seek
    /// to the last tick, with what the playthrough one frame a tick drew at 84: Halloween, which neither the landing's drawn
    /// 0 nor a lost wiring's fallback 0 can fake. `FramePresenter` over `TimelineMoments`, no stub; the jump's renders are
    /// one a tick, the playthrough's. Superseded: the skip's loop ends at commands 99, 198, 297 and their command counts
    /// (B873 review 13, items 1 and 5; `ShowMoment_ASkipsFrames_CarryTheirLoopsCommandCounts`).
    /// </summary>
    [Test]
    public void ShowMoment_ASeekOverTwoPacketsATick_HearsItsEventAsThePlaythroughDid()
    {
        const int holidayOnFrame = 20;
        const int holidayOffFrame = 200;
        const int eventFrame = 150;
        (int, int, float[], float?, int?)[] frames = [.. Enumerable.Range(0, 320).Select(frame => (10 + (frame / 2), 1, Array.Empty<float>(), (float?)null, (int?)null))];
        WeaponModels weapons = new(static _ => null, NullLogger.Instance) { Clock = static () => new DateTime(2026, 3, 10, 12, 0, 0, DateTimeKind.Local) };
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                ["", "models/weapons/w_models/w_medigun.mdl"],
                new TfWeaponSpec
                {
                    OwnerClass = 5,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    MapHolidayType = frame => frame switch
                    {
                        holidayOnFrame => TfHolidays.Halloween,
                        holidayOffFrame => 0,
                        _ => null,
                    },
                    GameEventAt = (eventFrame, "object_destroyed"),
                },
                frames),
            models: new StudioModelFacts(static _ => null, weapons));
        TimelineMoments source = new(timeline);
        Window window = new(timeline);
        window.Moments.Source = source;
        int last = timeline.LastTick;
        List<(string, int)> heard = [];

        window.Overlay(timeline.FirstTick);
        window.Seek(last, showsMoments: true, afterEachShow: () => heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));
        window.Overlay(last);
        heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags)));

        window.ShouldSatisfyAllConditions(
            () => heard.Distinct().ShouldBe([("object_destroyed", VisionModels.HalloweenFlag)]),
            () => window.Moments.VisionDrawn.ShouldNotBeNull().Vision.ShouldBe(0, "the control: the landing draws the holiday off"),
            () => source.Played.Renders.RenderedAt(timeline.LocalVision.ReadsThrough(84)).ShouldNotBeNull().Vision.ShouldBe(VisionModels.HalloweenFlag, "the jump rendered 84 as the playthrough did"));
    }

    /// <summary>
    /// **A chat line inside a seek's window is drawn at the playthrough's fade stage** (D270, above Valve; B876 fix 10): a
    /// `SayText` at `FirstTick + 100` is 700 ticks, 10.5 s, old at `+ 800` — inside `hud_saytext_time`'s 12 s and in its last
    /// 2.5 s (`InsertFade`, hud_basechat.cpp), so a playthrough one played frame a tick at 1x, its wall clock moving a tick a
    /// frame, draws it at (12 - 10.5) / 2.5 × 255 = 153. A playing seek to `+ 800` draws the same whether its HUD frames took
    /// no wall time or two seconds each (<paramref name="slow"/>): a line's age is demo time since it printed, never the
    /// seek's. Red before the fix: the line replayed at the seek's own wall time, fresh (255) or, slow, long faded (none).
    /// </summary>
    /// <param name="slow">Whether each HUD frame of the seek takes two seconds of wall time.</param>
    /// <param name="serverPause">
    /// Whether the server pauses for 200 of the line's 700 ticks (B876 review 10, Grok's server-pause ageing, judged false): a
    /// recording's demo ticks run on through a pause — only the client's tick is held (`ClientClock.PausedTicksAt`,
    /// `CL_ReadPackets`' `!cl.IsPaused()`) — so a playthrough at 1x spends the pause's wall time in demo ticks, and the seek's
    /// demo-time clock already counts it: the same 153.
    /// </param>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Seek_AChatLineInsideTheWindow_IsDrawnAtThePlaythroughsFadeStage(bool slow, bool serverPause)
    {
        int target = Timeline.FirstTick + 800;
        DemoTimeline timeline = WithAChatLineAt(target - 700);

        if (serverPause)
        {
            timeline.Clock.Pause(target - 500, true);
            timeline.Clock.Pause(target - 300, false);
            timeline.ServerPausedAt(target - 400).ShouldBeTrue("the control: the window runs through a pause");
        }

        Window played = new(timeline, hud: SchemeHud()) { PlaysFrames = true };

        for (int tick = timeline.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - timeline.FirstTick) * (double)timeline.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        List<(string Text, int Alpha)> playthrough = played.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        Window sought = new(timeline, hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        sought.Overlay(timeline.FirstTick);

        if (slow)
        {
            sought.InAsk = _ => sought.Wall += 2d;
        }

        sought.Seek(target);
        sought.Overlay(target);

        List<(string Text, int Alpha)> seek = sought.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        timeline.UserMessages.ShouldHaveSingleItem().Tick.ShouldBe(target - 700, "the control: the demo carries the line");
        playthrough.ShouldContain(("\nhi", 153),"the control: the playthrough draws the line in its fade");
        seek.ShouldBe(playthrough);
    }

    /// <summary>
    /// **A rewind to before a chat line draws it no more** (D270, above Valve; B876 fix 10): played to 100 ticks after the
    /// line, it is drawn whole; a seek back to 300 before it lands where the playthrough has printed nothing, so the history's
    /// one run is drawn at alpha 0. `Clear` never empties the history, so before the fix the line kept its fade on the
    /// clock it was printed by. The control: drawn before the rewind.
    /// </summary>
    [Test]
    public void Seek_BackBeforeAChatLine_DrawsTheLineNoMore()
    {
        int line = Timeline.FirstTick + 500;
        Window window = new(WithAChatLineAt(line), hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        for (int tick = line - 10; tick <= line + 100; tick++)
        {
            window.Wall += Timeline.IntervalPerTick;
            window.Play(tick);
            window.Overlay(tick);
        }

        List<(string Text, int Alpha)> before = window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();

        window.Seek(line - 300);
        window.Overlay(line - 300);

        before.ShouldBe([("\nhi", 255)], "the control: drawn before the rewind");
        window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns().ShouldBe([("\nhi", 0)]);
    }

    /// <summary>
    /// **A seek's reset frame replays the spectator item walk over the ticks before its HUD pre-roll** (D270, above Valve;
    /// B876 fix 10; D275): the HUD at the pre-roll's first tick, 1700 of a seek to 2500, asks the window about that tick,
    /// then — watching no one, so no item — about the seed, one walk of two eight-second steps and a tick before it (1700 -
    /// ⌈16 / interval⌉ - 1), and every tick from there to the pre-roll, then the pre-roll's ticks; the walk's values are
    /// `VguiHudSpectatorGuiTests.Frame_ASeeksResetFrame_LandsOnThePlaythroughsItemPanel`'s. Red with the span a tick short.
    /// Since review 10 (Fable M2) the span is found walking back from the reset frame; on SourceTV (this demo) each tick's
    /// target is the camera's, asked of the window's `Followed`, so no ledger is built and the window is asked about no tick
    /// before the span (B876 fix 15): the GUI is up throughout watching nobody, so the span is the same whole walk. **Kept
    /// under D275**: a finished walk is absorbing, so a walk can outlive any reach.
    /// </summary>
    [Test]
    public void ShowMoment_ASeekWithTheHudHearing_AsksTheItemWalkBeforeItsPreRoll()
    {
        Window window = new(hud: SchemeHud());
        int target = Timeline.FirstTick + 2500;
        int first = target - WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        int seed = first - (int)Math.Ceiling(16d / Timeline.IntervalPerTick) - 1;

        window.Overlay(Timeline.FirstTick);
        window.Asked.Clear();
        window.Seek(target);

        seed.ShouldBeGreaterThan(Timeline.FirstTick, "the control: the walk starts after the demo does");
        window.Asked.ShouldBe(
        [
            // The reset frame's own asks of its tick; the ledger's, a fourth, went with the ledger on SourceTV (fix 15).
            first, first, first,
            .. Enumerable.Range(seed, first - seed),
            .. Enumerable.Range(first + 1, target - first),
        ]);
        window.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(first - seed, "the measurement's count is the span replayed");
        window.Frames.HudStepsBuilt.ShouldBe(0, "SourceTV keeps no ledger: its targets are the camera's (fix 15)");
    }

    /// <summary>
    /// **A reverse-play frame runs no HUD pre-roll and builds no item walk** (D276, above Valve; B876 fix 17): under the default
    /// policy each step back is the cheap reset — the window is asked about the frame's own tick only, no pre-roll begins, and
    /// the item walk walks nothing. The control: the same step back with reverse play not running (paused, stepped) runs the
    /// pre-roll over the HUD's reach and walks the span. Red with the reset's policy ignored: every frame pre-rolls.
    /// </summary>
    [Test]
    public void Overlay_AReversePlayFrame_RunsNoHudPreRoll()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window reversing = new(hud: SchemeHud());
        Window stepped = new(hud: SchemeHud());

        foreach (Window window in new[] { reversing, stepped })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
            window.Asked.Clear();
        }

        int preRolls = reversing.Frames.HudPreRolls;

        reversing.Overlay(target - 1, reversing: true);
        stepped.Overlay(target - 1);

        reversing.Frames.HudPreRolls.ShouldBe(preRolls);
        // Its own tick only; a reset frame asks its tick more than once on this base (the seek tests' `first, first, first`).
        reversing.Asked.Distinct().ShouldBe([target - 1]);
        reversing.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(0);
        stepped.Frames.HudPreRolls.ShouldBe(preRolls + 1, "the control: a step back with reverse play not running pre-rolls once");
        stepped.Asked.ShouldContain(target - 1 - reach, "the control: the pre-roll's first tick");
        stepped.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBeGreaterThan(0, "the control: the span is walked");
    }

    /// <summary>
    /// **A HUD pre-roll that throws partway is run again by the next frame** (D276 review, the owner: *"Should we maybe make our
    /// program tell us if that happens so its not silent"*): the throw reaches the viewer's unhandled-exception log with its
    /// stack, and the HUD it left half-built is not kept — the next frame at the same tick pre-rolls from the reach again. The
    /// control: the same frames with no throw pre-roll once. Red with the pre-roll's failure not marking the HUD approximate.
    /// </summary>
    [Test]
    public void Overlay_AHudPreRollThatThrew_IsRunAgainByTheNextFrame()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window threw = new(hud: SchemeHud());
        Window control = new(hud: SchemeHud());

        foreach (Window window in new[] { threw, control })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        threw.InAsk = tick => _ = tick == target - 1 - reach + 10 ? throw new InvalidOperationException("a pre-roll fails") : 0;
        Should.Throw<InvalidOperationException>(() => threw.Overlay(target - 1));
        threw.InAsk = null;
        control.Overlay(target - 1);

        int threwRolls = threw.Frames.HudPreRolls;
        int controlRolls = control.Frames.HudPreRolls;

        threw.Overlay(target - 1);
        control.Overlay(target - 1);

        control.Frames.HudPreRolls.ShouldBe(controlRolls, "the control: a finished pre-roll is not run again");
        threw.Frames.HudPreRolls.ShouldBe(threwRolls + 1);
        threw.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(control.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks);
    }

    /// <summary>
    /// **A HUD pre-roll that throws every time is retried once, not on every frame** (review 2 of the retry): a throw the data
    /// makes each time would otherwise throw, log and drain the log on every frame. Three frames after the first failure run
    /// one pre-roll between them, the retry. Red with the retry unlatched: each frame pre-rolls and throws.
    /// </summary>
    [Test]
    public void Overlay_AHudPreRollThatAlwaysThrows_IsRetriedOnce()
    {
        int target = Timeline.FirstTick + 2500;
        int reach = WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        Window window = new(hud: SchemeHud());

        window.Overlay(Timeline.FirstTick);
        window.Overlay(target);
        window.InAsk = tick => _ = tick == target - 1 - reach + 10 ? throw new InvalidOperationException("a pre-roll fails") : 0;
        Should.Throw<InvalidOperationException>(() => window.Overlay(target - 1));

        int preRolls = window.Frames.HudPreRolls;
        int throws = 0;

        for (int frame = 0; frame < 3; frame++)
        {
            try
            {
                window.Overlay(target - 1);
            }
            catch (InvalidOperationException)
            {
                throws++;
            }
        }

        window.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        throws.ShouldBe(1);
    }

    /// <summary>
    /// **A reverse frame that throws does not leave its cheap reset to the next frame** (D276 review): the frame after reverse
    /// stops runs the pre-roll and walks the item span, though the reverse frame before it threw once the cheap reset was set.
    /// The control: the same stop frame with no throw. Red with the cheap reset cleared only in the HUD frame's `finally`.
    /// </summary>
    [Test]
    public void Overlay_AReverseFrameThatThrew_LeavesTheStopFramesItemWalk()
    {
        int target = Timeline.FirstTick + 2500;
        Window threw = new(hud: SchemeHud());
        Window control = new(hud: SchemeHud());

        foreach (Window window in new[] { threw, control })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        threw.InAsk = _ => throw new InvalidOperationException("a reverse frame fails");
        Should.Throw<InvalidOperationException>(() => threw.Overlay(target - 1, reversing: true));
        threw.InAsk = null;
        control.Overlay(target - 1, reversing: true);

        threw.Overlay(target - 1);
        control.Overlay(target - 1);

        control.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBeGreaterThan(0, "the control: the stop frame walks the span");
        threw.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(control.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks);
    }

    /// <summary>
    /// **`demo_reverse_hud_exact 1` runs the pre-roll on every reverse-play frame** (D276's alternative, kept: the owner asked
    /// for the choice to be swappable): `AlwaysExact` pre-rolls each of three steps back, against the default's none.
    /// Red with the overlay reading the default whatever it is handed.
    /// </summary>
    [Test]
    public void Overlay_ReversePlayUnderAlwaysExact_RunsAPreRollEveryFrame()
    {
        int target = Timeline.FirstTick + 2500;
        Window exact = new(hud: SchemeHud());
        Window cheap = new(hud: SchemeHud());

        foreach (Window window in new[] { exact, cheap })
        {
            window.Overlay(Timeline.FirstTick);
            window.Overlay(target);
        }

        int preRolls = exact.Frames.HudPreRolls;

        for (int step = 1; step <= 3; step++)
        {
            exact.Overlay(target - step, reversing: true, AlwaysExact.Instance);
            cheap.Overlay(target - step, reversing: true, ExactWhenStopped.Instance);
        }

        exact.Frames.HudPreRolls.ShouldBe(preRolls + 3);
        cheap.Frames.HudPreRolls.ShouldBe(preRolls, "the control: the default runs none while reversing");
    }

    /// <summary>
    /// **The first frame after reverse play stops is the playthrough's** (D276; D275's oracle): a chat line 700 ticks before
    /// the target is drawn at 153 by a playthrough one played frame a tick (`Seek_AChatLineInsideTheWindow_IsDrawnAtThePlaythroughsFadeStage`).
    /// Reversing from 20 ticks past the target down to it, the cheap reset leaves the line drawn at 20 ticks past fading on
    /// the wall clock (the control: reverse frames are not exact); the first frame after reverse stops, paused at the target, runs the pre-roll once — reset or
    /// not, the tick unchanged — and draws the playthrough's 153, walking the item walk's span as a seek does. Red with the
    /// stop frame not owing the pre-roll: it keeps 255.
    /// </summary>
    [Test]
    public void Overlay_TheFrameAfterReversePlayStops_DrawsThePlaythroughsChat()
    {
        int target = Timeline.FirstTick + 800;
        DemoTimeline timeline = WithAChatLineAt(target - 700);
        Window played = new(timeline, hud: SchemeHud()) { PlaysFrames = true };

        for (int tick = timeline.FirstTick; tick <= target; tick++)
        {
            played.Wall = (tick - timeline.FirstTick) * (double)timeline.IntervalPerTick;
            played.Play(tick);
            played.Overlay(tick);
        }

        List<(string Text, int Alpha)> playthrough = played.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns();
        Window reversed = new(timeline, hud: SchemeHud()) { Wall = 0d };

        reversed.Overlay(timeline.FirstTick);
        reversed.Overlay(target + 20);

        for (int tick = target + 19; tick >= target; tick--)
        {
            reversed.Wall += timeline.IntervalPerTick;
            reversed.Overlay(tick, reversing: true);
        }

        // The history keeps a line once printed, at alpha 0 when gone (`Seek_BackBeforeAChatLine_DrawsTheLineNoMore`): what is drawn is the rest.
        List<(string Text, int Alpha)> reversing = Drawn(reversed);
        int preRolls = reversed.Frames.HudPreRolls;

        reversed.Overlay(target);

        playthrough.ShouldBe([("\nhi", 153)], "the control: the playthrough draws the line in its fade");
        reversing.ShouldHaveSingleItem().Alpha.ShouldBeLessThan(153, "the control: reverse frames are not exact, the line fading on as drawn");
        reversed.Frames.HudPreRolls.ShouldBe(preRolls + 1);
        Drawn(reversed).ShouldBe(playthrough);
        reversed.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBeGreaterThan(0, "the stop frame walks the span");

        reversed.Overlay(target);

        reversed.Frames.HudPreRolls.ShouldBe(preRolls + 1, "once: the next frame reads on");

        static List<(string Text, int Alpha)> Drawn(Window window) =>
            [.. window.Frames.Hud.ShouldNotBeNull().Chat.History.FadedRuns().Where(run => run.Alpha > 0)];
    }

    /// <summary>
    /// **`demo_reverse_hud_exact` picks the policy** (D276): unset or 0 is `ExactWhenStopped`, 1 is `AlwaysExact`, and it is
    /// ours — declared, the watcher's, default 0.
    /// </summary>
    /// <param name="value">The watcher's value, or null where unset.</param>
    /// <param name="exact">Whether `AlwaysExact` is picked.</param>
    [TestCase(null, false)]
    [TestCase("0", false)]
    [TestCase("1", true)]
    public void For_DemoReverseHudExact_PicksThePolicy(string? value, bool exact)
    {
        EngineConVar declared = EngineConVars.ByName(ReverseHudPolicies.ConVarName);

        declared.Default.ShouldBe("0");
        declared.Replicated.ShouldBeFalse("a watcher's choice");
        IReverseHudPolicy expected = exact ? AlwaysExact.Instance : ExactWhenStopped.Instance;

        ReverseHudPolicies.For(name => name == ReverseHudPolicies.ConVarName ? value : null).ShouldBeSameAs(expected);
    }

    /// <summary>
    /// **A point-of-view seek's reset frame replays the spectator tip from the demo's first tick, and a second seek reuses what
    /// the first walked** (D270, above Valve; B876 fix 10 (d)): the tip's inputs at every tick are built once per demo —
    /// since fix 15 the whole demo's ledger, read from the demo off the window thread and begun by the demo's first HUD state,
    /// so the count is the presenter's own (`HudStepsBuilt`), and neither seek builds again. The replay's values are
    /// `TfSpectatorGuiTipReplayTests`'. Red with no cache (each seek begins it again, *sabotaged*); building on SourceTV
    /// reddens <see cref="ShowMoment_ASeekWithTheHudHearing_AsksTheItemWalkBeforeItsPreRoll"/>, whose demo is one.
    /// </summary>
    [Test]
    public void ShowMoment_APovSeekWithTheHudHearing_WalksTheTipInputsFromTheFirstTickOnce()
    {
        DemoTimeline pov = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.PointOfViewDemo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [])));
        Window window = new(pov, hud: SchemeHud());
        int target = pov.FirstTick + 1600;
        int whole = pov.LastTick - pov.FirstTick + 1;

        window.Overlay(pov.FirstTick);

        window.Frames.HudStepsBuilt.ShouldBe(whole, "the demo's first HUD state begins the whole ledger, before any seek");

        window.Seek(target);
        window.Seek(target - 200);

        window.Frames.HudStepsBuilt.ShouldBe(whole, "both seeks reuse it");
    }

    /// <summary>
    /// **A point-of-view seek past the demo's last tick replays from a ledger of the whole demo** (B876 fix 15): the transport
    /// runs on past the last recorded tick (a `--tick 20000` of a 17,493-tick demo threw `ArgumentOutOfRangeException` from
    /// the item walk's span), and the ticks beyond read as any tick does. The recorder is alive throughout, the GUI down and
    /// nobody watched, so the walk is the seed alone, before the demo: one tick, watching nobody.
    /// </summary>
    [Test]
    public void Seek_OnAPovDemoPastItsLastTick_ReplaysTheItemWalkFromTheWholeLedger()
    {
        DemoTimeline pov = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.PointOfViewDemo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [])));
        Window window = new(pov, hud: SchemeHud());

        window.Overlay(pov.FirstTick);
        window.Seek(pov.LastTick + 300);

        window.Frames.Hud.ShouldNotBeNull().LastItemWalk.ShouldSatisfyAllConditions(
            walk => walk.Ticks.ShouldBe(1),
            walk => walk.Target.ShouldBe(0));
    }

    /// <summary>
    /// **A ledger step read straight from the demo is the one a whole HUD state gives** (B876 fix 15): `HudStates.Step`, with a
    /// SourceTV camera's target put in by `ObserverTargetOf`, equals `HudStep.Of( HudStates.At( … ) )` at every tick of a
    /// point-of-view demo, a SourceTV one, and one whose local player sends `m_iDesiredPlayerClass` 4, the observer target in
    /// first person following player 1. Red with the cheap route handed no players (desired class 0 at tick 100).
    /// </summary>
    [Test]
    public void Step_AtEveryTickOfPovAndSourceTv_EqualsTheWholeStates()
    {
        DemoTimeline pov = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.PointOfViewDemo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [])));
        DemoTimeline desired = DemoTimeline.Build(SyntheticPlayer.DemoWithItemEffectMeterFields());

        HudStep.Of(HudStates.For(desired, desired.LastTick)).DesiredClass.ShouldBe(4, "the control: a recorder whose fields the step reads");

        foreach (DemoTimeline demo in new[] { pov, desired, Timeline })
        {
            for (int tick = demo.FirstTick; tick <= demo.LastTick; tick++)
            {
                HudStep whole = HudStep.Of(HudStates.At(
                    new HudView(demo, tick, null, null, null, null, 0f, 90f, CameraMode.FirstPerson, 1), null, []));
                HudStep cheap = HudStates.Step(demo, tick, null);

                if (!demo.HasRecordedView)
                {
                    cheap = cheap with { ObserverTarget = HudStates.ObserverTargetOf(CameraMode.FirstPerson, 1) };
                }

                cheap.ShouldBe(whole, $"tick {tick} of the demo with first tick {demo.FirstTick}, recorded view {demo.HasRecordedView}");
            }
        }

        HudStates.Step(Timeline, Timeline.FirstTick, null).Hltv.ShouldBeTrue("the control: the second demo is SourceTV's");
    }

    /// <summary>
    /// **On SourceTV a seek's item walk is found under the camera the viewer watches with now** (B876 fix 15, the lead): the
    /// spectator's observer target is the viewer's camera's (`HudStates.At`), which `--spectate`, a spectate key or
    /// `spec_autodirector` changes, so a span found from an earlier seek's camera is another playthrough's. A first seek
    /// follows player 1 throughout; then the camera follows 2 before <c>change</c> and 1 from there, and a second seek's
    /// span starts at the tick before the change — <c>first - change + 1</c> ticks, the seed and every tick to the window —
    /// as a fresh viewer's does under that camera. Red with the first camera's targets kept: a whole walk, 1,068 ticks.
    /// </summary>
    [Test]
    public void Seek_OnSourceTvAfterTheCameraChangedWhomItFollows_FindsTheItemWalkUnderTheNewCamera()
    {
        // The HUD pre-roll's first tick, the reset frame (D275).
        int target = Timeline.FirstTick + 2500;
        int first = target - WindowReach.HudTicks(new WindowSettings(), Timeline.IntervalPerTick);
        int change = first - 100;
        Window seeker = new(hud: SchemeHud()) { Mode = CameraMode.FirstPerson, FollowedAt = static _ => 1 };
        Window fresh = new(hud: SchemeHud()) { Mode = CameraMode.FirstPerson, FollowedAt = tick => tick < change ? 2 : 1 };

        seeker.Overlay(Timeline.FirstTick);
        seeker.Seek(target);
        (int ticksBefore, _, int targetBefore, _) = seeker.Frames.Hud.ShouldNotBeNull().LastItemWalk;
        seeker.FollowedAt = fresh.FollowedAt;
        seeker.Seek(target);
        fresh.Overlay(Timeline.FirstTick);
        fresh.Seek(target);

        (ticksBefore, targetBefore).ShouldBe(((int)Math.Ceiling(16d / Timeline.IntervalPerTick) + 1, 1), "the control: the first camera's span is a whole walk");
        seeker.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(first - change + 1);
        seeker.Frames.Hud.ShouldNotBeNull().LastItemWalk.Target.ShouldBe(1);
        fresh.Frames.Hud.ShouldNotBeNull().LastItemWalk.Ticks.ShouldBe(first - change + 1, "a fresh viewer under the new camera");
    }

    /// <summary>
    /// **A seek dropped before it lands leaves the HUD's clock alone** (B876 review 10, Fable L4): a seek to 800 ticks in is
    /// dropped while its window is heard (`DropSkip`, what a demo switch does), and the next frame, at the wall clock's 50 s,
    /// reads 50 s — the clock the window was given until then. Red with `DropRebuild` keeping `_hudLanding`: that frame took
    /// the dropped landing's clock plus the ticks between, a clock of another moment.
    /// </summary>
    [Test]
    public void Overlay_AfterASeekDroppedInItsWindow_ReadsTheWallClock()
    {
        Window sought = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        bool dropped = false;

        sought.Overlay(Timeline.FirstTick);
        sought.Seek(
            Timeline.FirstTick + 800,
            showsMoments: true,
            afterEachShow: () =>
            {
                if (!dropped && sought.Frames.Skipping)
                {
                    sought.Overlay(Timeline.FirstTick + 700);
                    dropped = true;
                    sought.Frames.DropSkip();
                }
            });
        sought.Wall = 50d;

        // The tick after the last the dropped seek's HUD heard — the batch under way when it was dropped runs on to the
        // target — so no reset, whose own pre-roll would land a reach on (D275).
        sought.Overlay(Timeline.FirstTick + 801);

        dropped.ShouldBeTrue("the control: the seek was dropped in its window");
        sought.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime.ShouldBe(50f);
    }

    /// <summary>
    /// **While the viewer is paused the HUD's animation clock holds and its tick clock runs** (D279, above Valve; B913): a
    /// chat line's fade, a model panel's cycle and every other real-time animation read <see cref="HudState.RealTime"/>, which
    /// stays where pausing left it however much wall time passes; the 250 ms tick signals read <see cref="HudState.TickTime"/>,
    /// which follows the wall clock, so `+showscores` and a camera switch still reach the HUD. Played on, the animation clock
    /// goes on from where it held, with no jump. The control is the frame before the pause, whose animation clock moved.
    /// </summary>
    [Test]
    public void Overlay_WhileTheViewerIsPaused_HoldsTheAnimationClockAndRunsTheTickClock()
    {
        int at = Timeline.FirstTick + 100;
        Window window = new(hud: SchemeHud()) { Wall = 10d };

        window.Overlay(at);
        HudState first = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.Wall = 11d;
        window.Overlay(at + 1);
        HudState played = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.ViewerPaused = true;
        window.Wall = 12d;
        window.Overlay(at + 1);
        HudState paused = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.Wall = 15d;
        window.Overlay(at + 1);
        HudState later = window.Frames.Hud.ShouldNotBeNull().Viewport.State;
        window.ViewerPaused = false;
        window.Wall = 16d;
        window.Overlay(at + 2);
        HudState resumed = window.Frames.Hud.ShouldNotBeNull().Viewport.State;

        (played.RealTime - first.RealTime).ShouldBe(1f, 1e-4f, "the control: a playing frame's animation clock runs");
        later.RealTime.ShouldBe(paused.RealTime);
        (later.TickTime.ShouldNotBeNull() - paused.TickTime.ShouldNotBeNull()).ShouldBe(3f, 1e-4f);
        (resumed.RealTime - later.RealTime).ShouldBe(1f, 1e-4f);

        // The hold itself reaches the panels, whose jiggle bones a frozen clock alone does not hold (B917), and so does which
        // pause it is, counted here so a panel hidden across the edge still sees a new one (review 6, Gemini, Sonnet).
        window.ViewerPaused = true;
        window.Wall = 17d;
        window.Overlay(at + 2);
        HudState again = window.Frames.Hud.ShouldNotBeNull().Viewport.State;

        (played.AnimationHeld, later.AnimationHeld, resumed.AnimationHeld, again.AnimationHeld).ShouldBe((false, true, false, true));
        (played.AnimationPauses, paused.AnimationPauses, later.AnimationPauses, resumed.AnimationPauses, again.AnimationPauses)
            .ShouldBe((0, 1, 1, 1, 2));
    }

    /// <summary>
    /// **A paused seek's pre-roll runs the animation clock as a playthrough's** (D279 and D270; review, Fable): the pre-roll's
    /// frames are never held, so the paused landing reads the clock an unpaused seek to the same tick reads, and holds from
    /// there. Held through the pre-roll, it would read the clock the seek began on, its lines aged by nothing.
    /// </summary>
    [Test]
    public void Overlay_ASeekWhileThePauseHolds_LandsOnThePlaythroughsAnimationClock()
    {
        int target = Timeline.FirstTick + 800;
        Window playing = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };
        Window paused = new(hud: SchemeHud()) { PlaysFrames = true, Wall = 0d };

        playing.Overlay(Timeline.FirstTick);
        paused.Overlay(Timeline.FirstTick);
        paused.ViewerPaused = true;
        playing.Seek(target);
        paused.Seek(target);
        playing.Overlay(target);
        paused.Overlay(target);

        float landed = playing.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime;
        landed.ShouldBeGreaterThan(1f, "the control: the unpaused landing's clock is a reach on from where the seek began");
        paused.Frames.Hud.ShouldNotBeNull().Viewport.State.RealTime.ShouldBe(landed, 1e-4f);
    }

    private static MomentView Playing(int tick) => new(CurrentTick: tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

    /// <summary><see cref="Timeline"/>'s demo with an `object_destroyed` in a packet of its own at a tick.</summary>
    private static DemoTimeline WithAnObjectDestroyedAt(int tick) => WithMessagesAt(
        tick,
        new GameEventListMessage([new GameEventDefinition(1, "object_destroyed", [new GameEventField("objecttype", GameEventValueType.Short)])]),
        new GameEventMessage(1, "object_destroyed", new Dictionary<string, object?> { ["objecttype"] = (short)2 }));

    /// <summary><see cref="Timeline"/>'s demo with a server's `SayText` of "hi" in a packet of its own at a tick.</summary>
    private static DemoTimeline WithAChatLineAt(int tick)
    {
        byte[] body = [0, .. "hi\0"u8, 1];

        return WithMessagesAt(tick, new UserMessage(SceneUserMessage.SayText, "SayText", body.Length * 8, Body: body));
    }

    /// <summary>A folder holding an empty `resource/ClientScheme.res`: chosen as the HUD, the HUD runs on defaults and hears.</summary>
    private static string SchemeHud()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tf2DemoSalvage.FramePresenterHudTests", "hud");

        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "resource"));
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, "resource", "ClientScheme.res"), []);

        return folder;
    }

    /// <summary><see cref="Timeline"/>'s demo with messages in a packet of their own at a tick, appended if past its last.</summary>
    private static DemoTimeline WithMessagesAt(int tick, params INetMessage[] messages)
    {
        byte[] demo = SyntheticEffects.Demo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [],
            [],
            [],
            new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)));
        List<DemoCommand> commands = [];
        bool added = false;

        foreach (DemoCommand command in DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.Stop)
            {
                continue;
            }

            if (!added && command.Type == DemoCommandType.Packet && command.Tick > tick)
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, messages));
                added = true;
            }

            commands.Add(command);
        }

        if (!added)
        {
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, messages));
        }

        return DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands])));
    }
}
