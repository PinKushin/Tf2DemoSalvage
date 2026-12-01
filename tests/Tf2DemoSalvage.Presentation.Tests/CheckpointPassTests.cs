using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The background checkpoint pass and the seek it serves** (D271, above Valve; the owner's choice): the pass's
/// checkpoints are a playthrough's, and a seek past its progress draws the approximate rebuild at once and the exact one
/// when the pass reaches it, keeping nothing approximate. Over a synthetic demo of one scout, whose feet and the frame clock
/// are state a checkpoint holds; that a light step keeps the models' own state is `LightStepTests` (Scene).
/// </summary>
public sealed class CheckpointPassTests
{
    private const int Looping = 1;

    /// <summary>A red scout from tick 100 to 1000, walking back and forth, jumping at 300 and landing at 320.</summary>
    private static readonly byte[] Bytes = SyntheticPlayer.DemoOfGestures(
        0.015f,
        SceneTeams.Red,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(100, 901).Select(static tick => new SyntheticPlayer.GestureSnapshot(
                tick,
                tick is >= 300 and < 320 ? tick - 299f : 0f,
                tick is >= 300 and < 320 ? 0 : PlayerActivityState.OnGround)
            {
                X = 64f + (tick % 200),
                Events = tick == 300 ? [PlayerAnimEvent.Jump] : [],
            }),
        ]);

    /// <summary>
    /// The pass, walked to the demo's end on its own thread over its own timeline, keeps at every checkpoint tick the state a
    /// playthrough keeps there: a second pipeline over a third timeline from the same bytes, each tick built through the light
    /// step's view and posed in full (no light step), entities only, against the view that sees nothing. The control: the
    /// state holds the scout's cycle and moves from one checkpoint to the next.
    /// </summary>
    [Test]
    public void Pass_EveryCheckpoint_EqualsAPlaythroughsFullStep()
    {
        using CheckpointPass pass = new(DemoTimeline.Build(Bytes), static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        Pipe played = Pipe.Over(DemoTimeline.Build(Bytes));
        DemoTimeline timeline = played.Posing.Timeline;
        List<(string Models, string? Feet)> compared = [];

        played.Moment.EntitiesOnly = true;
        played.Models.SimulatesOnly = true;
        played.Moments.PreRolls = true;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            played.Moments.Show(tick, LightStep.View(tick));
            played.Moments.PoseNow(ViewFrustum.Nothing);
            played.Models.TakeFiredEvents([]);

            if (tick % SceneCheckpoints.SpacingTicks == 0)
            {
                (string, string?) expected = (played.Models.Save().Fingerprint(), played.Moments.Source?.SaveFeet()?.Fingerprint());

                pass.Into.FingerprintAt(tick).ShouldBe(expected, $"the checkpoint at {tick}");
                compared.Add(expected);
            }
        }

        compared.Count.ShouldBeGreaterThanOrEqualTo(6, "the control: the demo runs past 900");
        compared[0].Feet.ShouldNotBeNull().ShouldContain(" 1=(FeetYaw", Case.Sensitive, "the control: the scout's feet are held");
        compared.Select(static kept => kept.Models + kept.Feet).ShouldBeUnique("the control: the state moves");
    }

    /// <summary>
    /// A seek past the pass's progress draws at once — every entity forgotten, nothing restored, the target's own window posed
    /// (133 ticks) — keeps nothing, and is owed its exact frame; once the pass has reached it, the next frame rebuilds it from
    /// the pass's checkpoint at 266 (183 ticks) and redraws 450 with nothing more asked. A seek behind the pass is exact at
    /// once.
    /// </summary>
    [Test]
    public void Seek_BeforeThePassReachesIt_IsApproximateThenExactOnceItHas()
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new();
        using CheckpointPass pass = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing;
            },
            NullLogger.Instance);

        seek.Frames.Follow(pass);
        seek.Show(450d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 133 ticks before 450 ").ShouldBe(1, "the approximate window");
        seek.Frames.Approximate.ShouldBeTrue();
        pass.Into.Count.ShouldBe(0, "nothing approximate is kept");
        seek.Frames.StepSkip(seek.Frame(450d)).ShouldBeFalse("the control: owed, and not due while the pass waits");

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Shown.Clear();

        seek.Frames.StepSkip(seek.Frame(450d)).ShouldBeTrue("the exact frame, with nothing asked");

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 183 ticks before 450 ").ShouldBe(1, "restored from the pass's 266");
        seek.Frames.Approximate.ShouldBeFalse();
        seek.Shown[^1].ShouldBe(450d, "and drawn again");

        seek.Show(300d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 166 ticks before 300 ").ShouldBe(1, "exact at once from 133");
        seek.Frames.Approximate.ShouldBeFalse();
    }

    /// <summary>
    /// **A pre-roll's window is posed through the camera the view would have at each of its ticks** (D271, the lead's design):
    /// the camera is asked for 317 to 449 and no light tick, and each tick's world pass collates under that camera's frustum
    /// (the models' own record of the view they collated by, `EntityModelSet.WorldView`), where with no camera it collates
    /// under the view that sees nothing — the control.
    /// </summary>
    [Test]
    public void Seek_TheWindowsTicks_ArePosedThroughTheCameraAtEach()
    {
        Seeker blind = new();

        blind.Show(450d);

        blind.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeTrue("the control: with no camera the window draws nothing");

        Seeker seek = new();
        List<int> asked = [];
        List<bool> collatedByACamera = [];

        seek.Frames.CameraAt = tick =>
        {
            collatedByACamera.Add(seek.Models.WorldView is { Frustum: { IsBuilt: true, SeesNothing: false } });
            asked.Add((int)tick);

            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Show(450d);

        asked.ShouldBe([.. Enumerable.Range(317, 450 - 317)]);
        collatedByACamera.Skip(1).ShouldAllBe(static camera => camera, "every window tick after the first collated by its camera");
        seek.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeFalse();
    }

    /// <summary>A pipeline of the test's own, wired as the window's and the pass's are.</summary>
    private sealed class Pipe
    {
        private Pipe(DemoTimeline timeline)
        {
            Moment = new MomentScene(Models, new ViewmodelScene(), NullLogger.Instance) { Appearance = new Scout() };
            Moments = new MomentPresenter(Moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };
            Moments.Hear(Models);
            Posing = new Posing(timeline, Models, Moment, Moments);
        }

        public EntityModelSet Models { get; } = new() { Geometry = static _ => ScoutFrames() };

        public MomentScene Moment { get; }

        public MomentPresenter Moments { get; }

        public Posing Posing { get; }

        public static Pipe Over(DemoTimeline timeline) => new(timeline);

        /// <summary>A stand, a run and a float, each one cycle a second (as `SeekDrawsThePlaythroughTests`).</summary>
        private static PropModels.ModelFrames ScoutFrames() =>
            new(
                [
                    new PropVertex[]
                    {
                        new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                        new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                        new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                    },
                ],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true],
                Skinned: SyntheticSkinnedModel.WithFlags(
                    ("ACT_MP_RUN_PRIMARY", Looping),
                    ("ACT_MP_RELOAD_STAND_PRIMARY", 0),
                    ("ACT_MP_STAND_PRIMARY", Looping),
                    ("ACT_MP_JUMP_FLOAT_PRIMARY", Looping)) with
                {
                    Models = [AnimatedStudioBytes.OneSecondLoop(animations: 4)],
                })
            {
                HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
            };
    }

    /// <summary>A frame presenter over a pipeline of the window's, whose show builds the moment as the window's does.</summary>
    private sealed class Seeker
    {
        private readonly Pipe _pipe = Pipe.Over(DemoTimeline.Build(Bytes));
        private int _jumps;

        public Seeker()
        {
            Frames = new FramePresenter(
                _pipe.Models,
                _pipe.Moment,
                _pipe.Moments,
                new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
                Render,
                NullLogger.Instance,
                NullLogger.Instance)
            {
                RewindsAtOnce = true,
            };
        }

        public DemoTimeline Timeline => _pipe.Posing.Timeline;

        public EntityModelSet Models => _pipe.Models;

        public FramePresenter Frames { get; }

        public RecordingLogger Render { get; } = new();

        public List<double> Shown { get; } = [];

        public void Show(double tick) => Frames.ShowMomentOver(Frame(tick), tick, null, Shows, null, ++_jumps);

        public ViewFrame Frame(double shown) =>
            new(Timeline, null, null, (int)shown, shown, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50);

        private ViewFrame Shows(double shown)
        {
            Shown.Add(shown);
            _pipe.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: false));

            return Frame(shown);
        }
    }

    private sealed class Scout : IPlayerAppearance
    {
        public string? ModelOf(int playerClass) => "models/player/scout.mdl";

        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => "PRIMARY";

        public string? Hands(int playerClass) => null;

        public SceneTaunt? TauntForScene(string scene) => null;

        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
    }
}
