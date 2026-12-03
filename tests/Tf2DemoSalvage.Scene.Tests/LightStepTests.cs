using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A pre-roll's light step keeps what a full step keeps** (D270, D271, above Valve): a checkpoint holds only the state a
/// frame carries forward that a pre-roll cannot rebuild (<see cref="SavedEntityState"/>), so a step that runs only what
/// advances it — no econ particles, no collation against a view that draws nothing, no faces — must leave that state equal,
/// bit for bit, to a full pre-roll step's. The oracle is the full step: the same moments built and posed one frame a tick,
/// entities only, with <see cref="ViewFrustum.Nothing"/>, as `FramePresenter`'s pre-roll poses them.
/// </summary>
public sealed class LightStepTests
{
    private const float Interval = 0.015f;
    private const int First = 100;
    private const int Last = 520;
    private const int Looping = 1;
    private const int Scout = 4;
    private const int Locker = 40;

    /// <summary>
    /// A scout who jumps (a restart), lands (another), reloads and plays a burst at three times the rate, beside a
    /// client-animated prop whose rate changes, stepped light from <see cref="First"/>: at each checkpoint tick its
    /// <see cref="EntityModelSet.Save"/> equals a full step's. The control: the state is not empty and moves between
    /// checkpoints, so equal is not two empty or frozen copies.
    /// </summary>
    [Test]
    public void Save_AfterLightStepsToEachCheckpoint_EqualsTheFullStepsBitForBit()
    {
        Stepper full = new(light: false);
        Stepper light = new(light: true);
        List<string> kept = [];

        for (int tick = First; tick <= Last; tick++)
        {
            full.Step(tick);
            light.Step(tick);

            if (tick % SceneCheckpoints.SpacingTicks == 0)
            {
                string expected = full.Models.Save().Fingerprint();

                light.Models.Save().Fingerprint().ShouldBe(expected, $"the checkpoint at {tick}");
                kept.Add(expected);
            }
        }

        kept.Count.ShouldBe(3, "the control: 133, 266 and 399 were compared");
        kept[0].ShouldContain("cycles", Case.Sensitive, "the control: the state holds the scout's and the prop's cycles");
        kept.ShouldBeUnique("the control: the state moves from one checkpoint to the next");
    }

    /// <summary>The instrument's control: a fingerprint tells two different states apart.</summary>
    [Test]
    public void Fingerprint_TwoDifferentStates_Differ()
    {
        Stepper early = new(light: false);
        Stepper later = new(light: false);

        for (int tick = First; tick <= 200; tick++)
        {
            early.Step(tick);
            later.Step(tick);
        }

        later.Step(201);

        later.Models.Save().Fingerprint().ShouldNotBe(early.Models.Save().Fingerprint());
    }

    /// <summary>
    /// One model set and its moment: stepped light, as the pass and a pre-roll's light ticks step them, or — the oracle — as
    /// played frames, posed in full under a view that draws everything (B876 review 7 A: production against production).
    /// </summary>
    private sealed class Stepper
    {
        private readonly MomentScene _moment;

        private readonly bool _light;

        public Stepper(bool light)
        {
            _light = light;
            Models.SimulatesOnly = light;
            Models.WalksEvents = true;
            _moment = new MomentScene(Models, new ViewmodelScene(), NullLogger.Instance) { EntitiesOnly = true, LightStep = light };
        }

        public EntityModelSet Models { get; } = new() { Geometry = _ => Frames() };

        private readonly List<FiredAnimationEvent> _fired = [];

        public void Step(int tick)
        {
            MomentInfo info = new(tick, tick, false, null, null, Interval, 54f) { ReadFrom = tick == First ? double.NegativeInfinity : tick - 1 };

            _moment.Build([], [Player(tick), Prop(tick)], info);
            _moment.Pose(info, _light ? ViewFrustum.Nothing : default);
            _fired.Clear();
            Models.TakeFiredEvents(_fired);
        }

    private static SceneProp Player(int tick)
    {
        bool airborne = tick is >= 150 and < 170;
        int restarts = (tick >= 150 ? 1 : 0) + (tick >= 170 ? 1 : 0);

        return new(
            Scout,
            "models/player/scout.mdl",
            ScenePropTrack.Classify("models/player/scout.mdl"),
            new ScenePose
            {
                Sequence = 0,
                Speed = 0f,
                PlaybackRate = tick is >= 200 and < 240 ? 3f : 1f,
                Flags = airborne ? 0 : PlayerActivityState.OnGround,
                Slot = "PRIMARY",
                JumpActivity = airborne ? PlayerActivity.Jump : null,
                MainRestarts = restarts,
                Gestures = tick >= 160
                    ? [new SceneGesture(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, 160 * Interval)]
                    : [],
            },
            null,
            ClientSideAnimated: true);
    }

    /// <summary>A client-animated prop on a looping sequence, its rate changed at 300: its cycle is the integral of the rate.</summary>
    private static SceneProp Prop(int tick) =>
        new(
            Locker,
            "models/props_gameplay/resupply_locker.mdl",
            ScenePropTrack.Classify("models/props_gameplay/resupply_locker.mdl"),
            new ScenePose { Sequence = 2, PlaybackRate = tick >= 300 ? 0.5f : 1f },
            null,
            ClientSideAnimated: true);

    /// <summary>A stand, a reload gesture, a float and a loop, each one cycle a second (as `SeekDrawsThePlaythroughTests`).</summary>
    private static PropModels.ModelFrames Frames() =>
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
}
