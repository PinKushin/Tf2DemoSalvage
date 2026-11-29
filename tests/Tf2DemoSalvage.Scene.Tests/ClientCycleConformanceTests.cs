using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The cycle the CLIENT advances, at its two ends (B726): <c>C_BaseAnimating::FrameAdvance</c> for a client-animated
/// entity and <c>C_BaseViewModel::Interpolate</c> for a viewmodel. Neither is <c>ClampCycle</c>.
/// </summary>
/// <remarks>
/// **`FrameAdvance`** (<c>c_baseanimating.cpp:5533-5546</c>) touches only a cycle outside [0, 1): a looping one loses
/// its whole part by truncation, <c>flNewCycle -= (int)(flNewCycle)</c>, with no <c>+1</c>, so a negative playback rate
/// leaves it NEGATIVE; any other is set to 0 or to ONE. **`C_BaseViewModel::Interpolate`** (<c>c_baseviewmodel.cpp:175-210</c>)
/// clamps a negative elapsed time to zero, then touches only <c>dt &gt;= 1</c>: a one-shot to 0.999, a loop by
/// <c>fmod( dt, 1 )</c>. A negative <c>dt</c> is kept. The bones then take <c>CalcPoseSingle</c>'s rule
/// (<c>bone_setup.cpp:1977-1988</c>). The fixture has 31 frames at one cycle a second, so <c>fFrame = cycle × 30</c>.
/// </remarks>
public sealed class ClientCycleConformanceTests
{
    /// <remarks>
    /// One-shot past its end (1.5 s at rate 1): `FrameAdvance` stores 1.0, the last frame. A looping sequence played
    /// backwards for 0.25 s: −0.25 stored, and `CalcPoseSingle` draws 0.75, frame 22.5. Both failed with `ClampCycle`
    /// (0.999, and 0.75 stored).
    /// </remarks>
    [TestCase(false, 1f, 1.5d, 1f, 30, 0f)]
    [TestCase(true, -1f, 0.25d, -0.25f, 22, 0.5f)]
    public void Simulate_AClientAnimatedCycleOutOfRange_IsFrameAdvancesEnd(
        bool loops, float playbackRate, double seconds, float key, int frame, float fraction)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Speed = 1f, PlaybackRate = playbackRate },
            ClientSideAnimated = true,
        };

        Posed(prop, loops, seconds, out EntityModelSet models);

        models.ShadowAnimation(prop).ShouldBe((0, key));
        AssertFrame(models, prop, loops, frame, fraction);
    }

    /// <remarks>
    /// The viewmodel's own rule. A one-shot 1.5 s in holds 0.999 (frame 29.97) and a loop 1.25 s in is 0.25 (frame 7.5):
    /// the controls, which `ClampCycle` also answered. An animation that starts 0.25 s in the FUTURE is at 0, not at the
    /// wrapped 0.75; and a one-shot played backwards keeps its negative cycle, drawn at frame 0.
    /// </remarks>
    [TestCase(false, 1f, 0d, 1.5d, 0.999f, 29, 0.97f)]
    [TestCase(true, 1f, 0d, 1.25d, 0.25f, 7, 0.5f)]
    [TestCase(true, 1f, 1d, 0.75d, 0f, 0, 0f)]
    [TestCase(false, -1f, 0d, 0.25d, -0.25f, 0, 0f)]
    public void Simulate_AViewmodelCycle_IsCBaseViewModelsRule(
        bool loops, float playbackRate, double started, double seconds, float key, int frame, float fraction)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, PlaybackRate = playbackRate, AnimationStartSeconds = started },
            ClientSideAnimated = true,
            FirstPerson = true,
        };

        Posed(prop, loops, seconds, out EntityModelSet models);

        models.ShadowAnimation(prop).ShouldBe((0, key));
        AssertFrame(models, prop, loops, frame, fraction);
    }

    /// <remarks>
    /// **`FrameAdvance` advances on the restamped clock, a viewmodel on curtime** (B880 review 14, item 5): with curtime at
    /// 0.25 s after a back-step and the highest curtime drawn at 0.5 s, a client-animated loop is 0.5 in (frame 15) —
    /// `m_flAnimTime` was never set back (`c_baseanimating.cpp:5480-5485`) — while a viewmodel, whose `Interpolate` keeps no
    /// stamp (`c_baseviewmodel.cpp:175-195`), is 0.25 in (frame 7.5): the control.
    /// </remarks>
    [TestCase(false, 15, 0f)]
    [TestCase(true, 7, 0.5f)]
    public void Simulate_AClientCycleAfterABackStep_RunsOnTheHighestCurtimeAndAViewmodelOnCurtime(
        bool firstPerson, int frame, float fraction)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Speed = firstPerson ? null : 1f },
            ClientSideAnimated = true,
            FirstPerson = firstPerson,
        };

        Posed(prop, loops: true, seconds: 0.25d, out EntityModelSet models, cycleSeconds: static _ => 0.5d);

        AssertFrame(models, prop, loops: true, frame, fraction);
    }

    /// <remarks>
    /// **Each entity's clock starts at its own join** (B880 review 15, item 4): a new object's `m_flAnimTime` is 0
    /// (`c_baseentity.cpp:1018`), so its first `FrameAdvance` stamps its own curtime (`c_baseanimating.cpp:5488-5491,
    /// 5525`). An entity that joined at 20 inside a back-step's shadow runs on the highest curtime since 20 (0.25 s here),
    /// not the recording's peak (0.5 s): frame 7.5. The control, an entity there from the start: frame 15.
    /// </remarks>
    [TestCase(20, 7, 0.5f)]
    [TestCase(int.MinValue, 15, 0f)]
    public void Simulate_AClientCycleOfAnEntityThatJoinedLate_RunsOnItsOwnHighestCurtime(int joined, int frame, float fraction)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Speed = 1f, AnimationJoinTick = joined },
            ClientSideAnimated = true,
        };

        Posed(prop, loops: true, seconds: 0.25d, out EntityModelSet models, cycleSeconds: from => from == 20 ? 0.25d : 0.5d);

        AssertFrame(models, prop, loops: true, frame, fraction);
    }

    /// <remarks>
    /// **A networked `m_flAnimTime` ahead of curtime holds the cycle** (B880 review 17, item 5): `FrameAdvance` returns on
    /// <c>curtime − m_flAnimTime &lt;= 0.001</c> without restamping (`c_baseanimating.cpp:5480-5485`). Stamped at 0.5 s and
    /// drawn at 0.25 s, a loop at its networked cycle 0.5 stands at 0.5 (frame 15), not 0.25 run backward (frame 7.5). The
    /// control: the stamp behind the clock, 0 s — 0.75 (frame 22.5).
    /// </remarks>
    [TestCase(0.5d, 15, 0f)]
    [TestCase(0d, 22, 0.5f)]
    public void Simulate_AClientCycleStampedAheadOfTheClock_HoldsUntilTheClockPassesIt(double stamp, int frame, float fraction)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Speed = 1f, Cycle = 0.5f, AnimationStartSeconds = stamp },
            ClientSideAnimated = true,
        };

        Posed(prop, loops: true, seconds: 0.25d, out EntityModelSet models, cycleSeconds: static _ => 0.25d);

        AssertFrame(models, prop, loops: true, frame, fraction);
    }

    /// <remarks>
    /// **A slam's fall is no seek** (B880 review 15, item 10): a player's cycle is integrated, `FrameAdvance` adding each
    /// interval at the rate of the moment (`c_baseanimating.cpp:5493`). Drawn at curtime 0.5 s at rate 1 (cycle 0.5), then
    /// a fall of 2 s of curtime while the run clock moved one tick, at rate 0.5: the engine adds 2 × 0.5 — cycle 1.5, a
    /// loop's 0.5, frame 15. The control, the run clock also 2 s on (a seek): the cycle restarts from the closed form,
    /// 2.5 × 0.5 = 1.25, frame 7.5.
    /// </remarks>
    [TestCase(0.515d, 15, 0f)]
    [TestCase(2.5d, 7, 0.5f)]
    public void Simulate_APlayersCycleAcrossASlamsFall_AddsTheIntervalAtTheCurrentRate(double runAfter, int frame, float fraction)
    {
        EntityModelSet models = new() { CycleSecondsFrom = static _ => 0.5d, RunSeconds = 0.5d };
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Speed = 1f, PlaybackRate = 1f },
            ClientSideAnimated = true,
        };
        List<ModelInstance> into = [];

        models.Add([prop], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        models.Instances([prop], into, seconds: 0.5d, frustum: default);

        SceneProp slower = prop with { Pose = prop.Pose with { PlaybackRate = 0.5f } };
        (models.CycleSecondsFrom, models.RunSeconds) = (static _ => 2.5d, runAfter);
        models.Instances([slower], into, seconds: 2.5d, frustum: default);

        AssertFrame(models, slower, loops: true, frame, fraction);
    }

    private static void Posed(
        SceneProp prop, bool loops, double seconds, out EntityModelSet models, Func<int, double>? cycleSeconds = null)
    {
        models = new EntityModelSet { CycleSecondsFrom = cycleSeconds };
        SceneProp[] props = [prop];
        List<ModelInstance> into = [];
        Func<string, PropModels.ModelFrames> frames = loops ? ModelFramesFixture.OneSecondLoop : ModelFramesFixture.OneSecondOneShot;

        models.Add(props, path => frames(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        models.Instances(props, into, seconds: seconds, frustum: default);

        into.Count.ShouldBe(1, "the control: the prop is posed");
    }

    private static void AssertFrame(EntityModelSet models, SceneProp prop, bool loops, int frame, float fraction)
    {
        (int Frame, float Fraction) posed = SampledFrame.Of(models.CycleOf(prop.EntityIndex).ShouldNotBeNull().Cycle, loops);
        posed.Frame.ShouldBe(frame);
        posed.Fraction.ShouldBe(fraction, 1e-4d);
    }

    private static SceneProp Prop() =>
        new(7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f }, null);
}
