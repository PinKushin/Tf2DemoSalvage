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
        public Window(DemoTimeline? timeline = null)
        {
            _timeline = timeline ?? Timeline;
            EntityModelSet models = new();
            MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
            SoundPresenter sound = new(
                new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
                new ActiveLoops(),
                static _ => null,
                NullLogger.Instance);

            byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
            byte[] script = Encoding.UTF8.GetBytes("\"Hud.Hint\"\n{\n\t\"wave\" \"ui/hint.wav\"\n}\n");

            sound.Scripts = SoundScriptCatalog.Load(path => path switch
            {
                "scripts/game_sounds_manifest.txt" => manifest,
                "scripts/test.txt" => script,
                _ => null,
            });

            Game = GameContent.Open(null, NullLoggerFactory.Instance);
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

                    return (new HudView(_timeline, tick, null, null, null, null, 1f, 90f, CameraMode.Free, null), [], Frame(tick));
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
                static () => null));
        }

        public GameContent? Game { get; }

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

        public VguiDrawList? Overlay(int tick) =>
            Frames.BuildOverlay(new OverlayFrame(_timeline, null, "cp_test", tick, 1280, 720, new CrosshairSettings(), 0, false, 0.016d), null);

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
                Frames.StepSkip(new ViewFrame(_timeline, null, null, 0, 0d, false, false, null, 1280, 720, seconds, 0d, true, true, true, 2048, 50));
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
            new(_timeline, null, null, (int)shown, shown, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50);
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
        window.Asked.ShouldBe([100, 101]);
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

    [Test]
    public void ShowMoment_OnceTheHudExists_RunsAHudFrameForEachFrameOfTheSkipAtThatFramesTick()
    {
        Window window = new();

        window.Overlay(0);
        window.Asked.Clear();
        window.Seek(500d);

        window.Asked.ShouldBe(DemoSkip.Frames(Timeline.LocalVision, null, 500), "each skip frame asks the window about its own last tick");
        window.Audio.Count("(no HUD yet)").ShouldBe(0);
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
    /// **The first overlay of a demo opened part-way replays the feed's window event by event** (B873 review 10, item 3):
    /// the engine reads it in a skip from the file's start, so the kill at `FirstTick + 150` finds the flags of the render
    /// before its own read loop (<c>VisionHeardInSkip</c>), not the frame's drawn flags. Red with this frame's flags, the
    /// frame before's (none: 0), or one value for the window.
    /// </summary>
    /// <param name="heard">The flags the kill's tick found in the skip.</param>
    /// <param name="drawn">The flags the first frame computes.</param>
    [TestCase(VisionModels.PyroFlag, 0)]
    [TestCase(0, VisionModels.PyroFlag)]
    public void BuildOverlay_TheFirstFrameOfADemoOpenedPartWay_ReplaysEachEventWithItsLoopsFlags(int heard, int drawn)
    {
        int kill = Timeline.FirstTick + 150;
        DemoTimeline timeline = WithAnObjectDestroyedAt(kill);
        Window window = new(timeline);
        window.Moments.Source = new MomentPresenterTests.StubSource
        {
            Recorder = null,
            VisionFlags = drawn,
            HeardInSkip = tick => (int)tick == kill ? heard : drawn,
        };
        int opened = timeline.FirstTick + 200;

        window.Moments.Show(opened, Playing(opened));
        window.Overlay(opened);

        window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags)).ShouldBe([("object_destroyed", heard)]);
    }

    /// <summary>
    /// **A skip batch's events find the flags the batch before computed** (`SkipHudFrame`; B873 review 9, items 2 and 7): a
    /// skip's frames render (`_Host_RunFrame_Render` has no skip test, findings/31), and a batch's events fire as its packets
    /// are read, before its render. The kill is in the second batch (`FirstTick + 150`); the first batch, drawn at
    /// the 99th command, computes <paramref name="firstBatch"/>, every later frame <paramref name="later"/>. Red with
    /// `VisionHeld` passed (the frame before the seek, which computed nothing) or 0.
    /// </summary>
    /// <param name="firstBatch">The flags the first batch computes.</param>
    /// <param name="later">The flags every later frame computes.</param>
    [TestCase(VisionModels.PyroFlag, 0)]
    [TestCase(0, VisionModels.PyroFlag)]
    public void ShowMoment_AKillInASkipsSecondBatch_ResolvesWithTheFirstBatchsFlags(int firstBatch, int later)
    {
        DemoTimeline timeline = WithAnObjectDestroyedAt(Timeline.FirstTick + 150);
        Window window = new(timeline);
        int firstThrough = DemoSkip.Frames(timeline.LocalVision, null, 500)[0];
        window.Moments.Source = new MomentPresenterTests.StubSource { Recorder = null, VisionAt = tick => tick <= firstThrough ? firstBatch : later };
        List<(string, int)> heard = [];

        window.Overlay(timeline.FirstTick);
        window.Seek(timeline.FirstTick + 400, showsMoments: true, afterEachShow: () => heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));

        heard.ShouldBe([("object_destroyed", firstBatch)]);
    }

    /// <summary>
    /// **One host frame renders once, after all its read loops** (B873 review 9, item 7; `_Host_RunFrame`, findings/31): a
    /// frame long enough for two batches reads the kill in its second, and the flags it finds are the render before that
    /// frame's — here none, since nothing was drawn before the seek — not the first batch's Pyro. A frame of one batch
    /// renders between them, so its kill finds the first batch's. Red with the capture removed (both Pyro).
    /// </summary>
    /// <param name="seconds">The host frame's length: 0.031 s is two 15 ms ticks, 0.016 s one.</param>
    /// <param name="expected">The flags the kill carries.</param>
    [TestCase(0.031f, 0)]
    [TestCase(0.016f, VisionModels.PyroFlag)]
    public void StepSkip_TwoBatchesInOneHostFrame_TheSecondsEventsFindTheRenderBeforeTheFrame(float seconds, int expected)
    {
        DemoTimeline timeline = WithAnObjectDestroyedAt(Timeline.FirstTick + 150);
        Window window = new(timeline);
        int firstThrough = DemoSkip.Frames(timeline.LocalVision, null, 500)[0];
        window.Moments.Source = new MomentPresenterTests.StubSource { Recorder = null, VisionAt = tick => tick <= firstThrough ? VisionModels.PyroFlag : 0 };
        window.Frames.SkipsAcrossFrames = true;
        List<(string, int)> heard = [];

        window.Overlay(timeline.FirstTick);
        window.Seek(timeline.FirstTick + 400, showsMoments: true, afterEachShow: () => heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));
        window.Step(seconds);
        window.Step(seconds);

        heard.Distinct().ShouldBe([("object_destroyed", expected)]);
    }

    /// <summary>
    /// **A host frame that reads two batches draws with the read tick it started from** (B873 review 10, item 2, Fable;
    /// `cdll_client_int.cpp:2194` is the only `ProcessOnDataChangedEvents`, after every read loop of the frame). Frame 1 reads
    /// one batch (through <c>b1</c>); frame 2 reads two, and its drawn computation is <c>At(b3, b1)</c>, never
    /// <c>At(b3, b2)</c>. Red with each batch's show advancing the read tick.
    /// </summary>
    [Test]
    public void StepSkip_TwoBatchesInOneHostFrame_DrawsWithTheReadTickTheFrameStartedFrom()
    {
        DemoTimeline timeline = WithAnObjectDestroyedAt(Timeline.FirstTick + 150);
        Window window = new(timeline);
        int firstThrough = DemoSkip.Frames(timeline.LocalVision, null, 500)[0];
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        window.Frames.SkipsAcrossFrames = true;

        window.Overlay(timeline.FirstTick);
        window.Seek(timeline.FirstTick + 400, showsMoments: true);
        window.Step(0.016f);
        int readsBefore = source.VisionReads.Count;
        window.Step(0.031f);

        source.VisionReads.Skip(readsBefore).Distinct().ShouldBe([(double)firstThrough]);
    }

    /// <summary>
    /// **A reprojection in the host frame a paused seek landed on is the landing's frame** (B873 review 10, item 1, Fable):
    /// `Land` shows the target reading on from the last batch, and the camera's `ReprojectScene` shows it again in the same
    /// frame, paused. The engine ran one `OnRenderStart` for that frame, so the drawn flags stay the receiving computation
    /// (the last batch registered a provider: Pyro before it, 0 after) and the held ones stay the frame before's. Red with
    /// the reprojection reading its own tick: (0, Pyro).
    /// </summary>
    [Test]
    public void StepSkip_APausedLandingReprojected_KeepsTheLandingFramesReadAndHeldFlags()
    {
        DemoTimeline timeline = WithAnObjectDestroyedAt(Timeline.FirstTick + 150);
        Window window = new(timeline);
        int firstThrough = DemoSkip.Frames(timeline.LocalVision, null, 500)[0];
        int target = timeline.FirstTick + 400;

        // The receiving computation of anything past the first batch is Pyro; the computation after it, 0.
        window.Moments.Source = new MomentPresenterTests.StubSource
        {
            Recorder = null,
            VisionAtRead = (read, tick) => read < tick && tick > firstThrough ? VisionModels.PyroFlag : 0,
        };
        window.Frames.SkipsAcrossFrames = true;
        MomentView paused = Playing(target) with { Playing = false };

        window.Overlay(timeline.FirstTick);
        window.Seek(target, showsMoments: true);

        // The walk, then the entities' pre-roll from the demo's start (D270), up to the host frame that lands.
        for (int frame = 0; frame < 200 && window.Frames.PreRollLeft is not (>= 0 and <= FramePresenter.RewindTicksPerFrame); frame++)
        {
            window.Step(0.016f);
        }

        window.Step(1f, later: () => window.Moments.Show(target, paused));

        (window.Frames.Skipping, window.Moments.VisionDrawn?.Vision, window.Moments.VisionHeld?.Vision).ShouldBe((false, VisionModels.PyroFlag, 0));
    }

    /// <summary>
    /// **A back skip through the walk replays its first batch's window event by event** (B873 review 11, item 7): with no
    /// rewind at once, going back reloads and skips from the file's start (`0x180074e10`), so the first batch resets the
    /// feed and its kill finds the render before its own read loop (<c>VisionHeardInSkip</c>), as every reset window does
    /// through <c>HudEventFeed.ResolveFrame</c>. Red with the batch's events taking the frame before's drawn flags.
    /// </summary>
    /// <param name="heard">The flags the kill's tick found in the skip.</param>
    /// <param name="drawn">The flags every frame computes.</param>
    [TestCase(VisionModels.PyroFlag, 0)]
    [TestCase(0, VisionModels.PyroFlag)]
    public void ShowMoment_ABackSkipsFirstBatch_ResolvesEachEventWithItsLoopsFlags(int heard, int drawn)
    {
        int kill = Timeline.FirstTick + 50;
        DemoTimeline timeline = WithAnObjectDestroyedAt(kill);
        Window window = new(timeline);
        MomentPresenterTests.StubSource source = new()
        {
            Recorder = null,
            VisionFlags = drawn,
            HeardInSkip = tick => (int)tick == kill ? heard : drawn,
        };
        window.Moments.Source = source;
        List<(string, int)> events = [];

        window.Moments.Show(timeline.FirstTick + 400, Playing(timeline.FirstTick + 400));
        window.Overlay(timeline.FirstTick + 400);
        int opened = source.HeardReloadedFrom.Count;
        window.Seek(timeline.FirstTick + 300, showsMoments: true, afterEachShow: () => events.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));

        // The first open's window asked with none; the reload is asked with the tick drawn before it, which the plaque renders over (B873 review 13, item 8, Fable).
        window.ShouldSatisfyAllConditions(
            () => events.Distinct().ShouldBe([("object_destroyed", heard)]),
            () => source.HeardReloadedFrom.Skip(opened).Distinct().ShouldBe([(int?)(timeline.FirstTick + 400)]));
    }

    /// <summary>
    /// **A paused rewind renders once, at its landing, as a jump from the file's start** (B873 review 12, item 7): the
    /// engine's way back is a reload and a skip from the file's first command (`SkipToTick` `0x180074e10`), whose frames are
    /// not paused (`CDemoPlayer::IsPlaybackPaused` false while skipping), so the landing is the last read loop on the
    /// file-start grid — `At(target, −∞)`. The pre-roll (167-299) is this viewer's own posing (D246) and draws nothing, so
    /// it renders nothing either: the loading plaque's state stands until the landing. Paused at 400, a rewind to 300 asks
    /// the vision flags once, with negative infinity. Before: the first pre-roll frame jumped, each later one read through
    /// the tick before, and the landing read through 299.
    /// </summary>
    [Test]
    public void ShowMoment_APausedRewind_RendersOnceAtItsLandingAsAJump()
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        window.Frames.RewindsAtOnce = true;

        window.Seek(Timeline.FirstTick + 400, showsMoments: true, playing: false);
        int before = source.VisionReads.Count;
        window.Seek(target, showsMoments: true, playing: false);
        List<double> reads = [.. source.VisionReads.Skip(before)];

        window.ShouldSatisfyAllConditions(
            () => reads.ShouldBe([double.NegativeInfinity]),
            () => window.Moments.ShowsSkipFrames.ShouldBeFalse());
    }

    /// <summary>
    /// **A rewind spread over host frames renders nothing between its pre-roll batches either** (B873 review 13, item 4,
    /// Fable): with `SkipsAcrossFrames`, `StepSkip` shows the tick posed last after each batch. That show is the viewer's
    /// own pre-roll (D246), as the batches are, so it asks no vision flags; the landing asks once, as a jump from the file's
    /// start (`SkipToTick` `0x180074e10`). Before: each between-frame show rendered at a pre-roll tick, and the first
    /// reloaded there.
    /// </summary>
    [Test]
    public void StepSkip_ARewindAcrossFrames_RendersOnceAtItsLandingAsAJump()
    {
        Window window = new();
        int target = Timeline.FirstTick + 300;
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        window.Frames.RewindsAtOnce = true;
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

        reads.ShouldBe([double.NegativeInfinity]);
    }

    /// <summary>
    /// **A reset window's events are asked with where their skip started, and a forward skip's first loop takes the frame
    /// before** (B873 review 11, item 5): the source answers null for an event whose render before is the one drawn before
    /// the jump, and the frame's held flags stand for it. Red with the start dropped (null asked) or the fallback 0.
    /// </summary>
    /// <param name="heard">What the source answers for the event.</param>
    /// <param name="expected">The flags the event carries.</param>
    [TestCase(4, 4)]
    [TestCase(null, 2)]
    public void ResolveFrame_AResetWindow_AsksWithItsSkipsStartAndFallsBackToTheFrameBefore(int? heard, int expected)
    {
        MomentPresenterTests.StubSource source = new() { Recorder = null, HeardInSkip = _ => heard };
        SceneGameEvent fired = new(Timeline.FirstTick + 5, "object_destroyed", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = 0 };

        IReadOnlyList<HudGameEvent> events = HudEventFeed.ResolveFrame(Timeline, [fired], "cp_test", true, 150, null, source, new VisionFrame(2, 2, new ConVarPlayback()));

        (source.HeardFrom.Single(), events.Single().LocalVisionFlags).ShouldBe(((int?)150, expected));
    }

    /// <summary>
    /// **Each skip frame asks its vision with the commands its loop read; the landing with none** (B873 review 13, item 1):
    /// a loop ends at its 99th command (`ReadPacket` `0x1800741e0`), which a tick need not name. A skip from the start to
    /// 500 shows its batches at 99, 198, 297 and 396 commands, and lands reading every command through its tick.
    /// </summary>
    [Test]
    public void ShowMoment_ASkipsFrames_CarryTheirLoopsCommandCounts()
    {
        Window window = new();
        MomentPresenterTests.StubSource source = new() { Recorder = null, VisionFlags = 0 };
        window.Moments.Source = source;
        int frames = DemoSkip.Frames(Timeline.LocalVision, null, 500).Count;

        window.Overlay(0);
        window.Seek(500d, showsMoments: true);

        source.VisionCommands.ShouldBe([.. Enumerable.Range(1, frames).Select(loop => (int?)(loop * DemoSkip.PacketsPerFrame)), null]);
    }

    /// <summary>
    /// **End to end through the production source: a skip renders at its loops' last commands, and a second loop's event
    /// hears the first loop's render** (B873 review 13 item 1, 13b item 5; `CDemoPlayer::ReadPacket` `0x1800741e0` answers
    /// NULL at its 100th call, so a loop ends at a command; `_Host_RunFrame` renders after its loops, findings/31). A POV
    /// demo writes two packets a tick, so commands 99 and 100 share a tick; the game rules turn Halloween on in the first
    /// loop and off in command 100 (`m_nMapHolidayType`, `c_tf_player.cpp:8092-8095`), and an `object_destroyed` in the
    /// second loop (`tf_hud_deathnotice.cpp:790`) resolves with the render at 99: Halloween, which no lost wiring's
    /// fallback 0 can fake (B873 review 14, item 5). `FramePresenter` over `TimelineMoments`, no stub. Keyed by tick, the
    /// first loop read the 100th command too: 0 at 99 and in the event. Three reads come before the first frame — the
    /// fixture's tables, `SyntheticDemo.From`'s empty full snapshot (B880 review 13b) and the signon — so frame f is
    /// command f + 3, and frames 96 and 97 (commands 99 and 100) pair at one tick.
    /// </summary>
    [Test]
    public void ShowMoment_ASkipOverTwoPacketsATick_RendersAtLoopEndsAndTheSecondLoopsEventHearsTheFirst()
    {
        const int holidayOnFrame = 20;
        const int holidayOffFrame = 97;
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
        List<(string, int)> heard = [];
        int[] loopEnds = [99, 198, 297];

        window.Overlay(timeline.FirstTick);
        window.Seek(timeline.LastTick, showsMoments: true, afterEachShow: () => heard.AddRange(window.Frames.HudEventsHeard.Select(fired => (fired.Event.Name, fired.LocalVisionFlags))));

        window.ShouldSatisfyAllConditions(
            () => timeline.LocalVision.TickOfRead(99).ShouldBe(timeline.LocalVision.TickOfRead(100), "commands 99 and 100 share a tick"),
            () => loopEnds.Select(end => source.Played.Renders.RenderedAt(end)?.Vision).ShouldBe([VisionModels.HalloweenFlag, 0, 0]),
            () => heard.ShouldBe([("object_destroyed", VisionModels.HalloweenFlag)]));
    }

    private static MomentView Playing(int tick) => new(CurrentTick: tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

    /// <summary><see cref="Timeline"/>'s demo with an `object_destroyed` in a packet of its own at a tick.</summary>
    private static DemoTimeline WithAnObjectDestroyedAt(int tick)
    {
        GameEventListMessage declaration = new([new GameEventDefinition(1, "object_destroyed", [new GameEventField("objecttype", GameEventValueType.Short)])]);
        GameEventMessage destroyed = new(1, "object_destroyed", new Dictionary<string, object?> { ["objecttype"] = (short)2 });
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
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, declaration, destroyed));
                added = true;
            }

            commands.Add(command);
        }

        return DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands])));
    }

    [Test]
    public void ShowMoment_BeforeAnyOverlay_SkipsWithNoHudAndSaysSo()
    {
        Window window = new();

        window.Seek(500d);

        window.Asked.ShouldBeEmpty();
        window.Audio.Count("(no HUD yet)").ShouldBe(1);
    }
}
