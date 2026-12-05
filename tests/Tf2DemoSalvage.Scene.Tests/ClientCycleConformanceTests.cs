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
    /// **A prop's clock is its track's integrated rate** (B876 review 3, item 8(b)): `FrameAdvance` adds
    /// `flInterval * cyclerate * m_flPlaybackRate` per frame (<c>c_baseanimating.cpp:5492-5493</c>), so a prop 0.5 s into
    /// a loop at one cycle a second whose track says 0.3 rate-weighted seconds have played from a seed of 0.1 is at
    /// 0.1 + 0.3 = 0.4, though its rate now is 2. The control has no integral and keeps the closed form: 0.1 + 0.5 × 2 =
    /// 1.1, truncated to 0.1. **The integral is measured to a moment and the frame's time extends it** (review 4, item 1):
    /// measured to 0.4 s, the frame at 0.5 adds 0.1 × 2, so 0.1 + 0.3 + 0.2 = 0.6. **Measured to a moment after the frame
    /// plays nothing** (B876, the grid step): a cold seek landing in the read loop that created the prop draws its first
    /// `FrameAdvance`, which stamps only (`:5487-5490`), and the track measures to that loop's end, 0.6 — so the seed, 0.1,
    /// where an unclamped frame would subtract 0.1 × 2 and wrap to 0.9.
    /// </remarks>
    [TestCase(0.3d, 0.5d, 0.4f)]
    [TestCase(0.3d, 0.4d, 0.6f)]
    [TestCase(0d, 0.6d, 0.1f)]
    [TestCase(null, 0d, 0.1f)]
    public void Simulate_APropWhoseTrackIntegratedItsRate_AdvancesByTheIntegral(double? played, double playedAt, float key)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose
            {
                X = 100f, Cycle = 0.1f, PlaybackRate = 2f, PlayedSeconds = played, PlayedAtSeconds = playedAt,
            },
            ClientSideAnimated = true,
        };

        Posed(prop, loops: true, 0.5d, out EntityModelSet models);

        models.ShadowAnimation(prop).Item2.ShouldBe(key, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **The integral extends on the entity's curtime, not the demo's** (B876 item 5(e)): the track measures to a stamp on
    /// the restamped clock, so the frame adds `curtime − m_flAnimTime` (`c_baseanimating.cpp:5480-5481`). Measured to 0.4 s
    /// at rate 2 from 0.1 + 0.3, drawn at demo 0.5 where a slam put curtime at 0.6: 0.1 + 0.3 + 0.2 × 2 = 0.8. The control,
    /// curtime on the demo's 0.5: 0.6.
    /// </remarks>
    [TestCase(0.6d, 0.8f)]
    [TestCase(0.5d, 0.6f)]
    public void Simulate_APropWhoseClockASlamMoved_ExtendsItsIntegralOnCurtime(double curtime, float key)
    {
        SceneProp prop = Prop() with
        {
            Pose = new ScenePose { X = 100f, Cycle = 0.1f, PlaybackRate = 2f, PlayedSeconds = 0.3d, PlayedAtSeconds = 0.4d },
            ClientSideAnimated = true,
        };

        Posed(prop, loops: true, 0.5d, out EntityModelSet models, cycleSeconds: _ => curtime);

        models.ShadowAnimation(prop).Item2.ShouldBe(key, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **Items 5(d), 5(f): a change applies to the whole interval of the first frame that reads it** (`FrameAdvance`,
    /// `c_baseanimating.cpp:5476-5546`). Seed 0, one cycle a second, rate 1 until 0.5 s then 2, frames every 0.1 s: four
    /// frames at 1, the 0.5 frame's whole 0.1 s at 2, four more at 2 — 1.4, stored truncated to 0.4. The track's closed
    /// form (0.5 + 0.4 × 2 = 1.3) is the fine-frame limit and would store 0.3.
    /// </remarks>
    [Test]
    public void Simulate_ARateChangeOnTenthSecondFrames_AdvancesTheReadingFramesWholeIntervalAtTheNewRate()
    {
        SceneProp prop = Clocked(1f, 0d, 0d, ClientClockStart.Creation, 0d);
        EntityModelSet models = Stepped(prop);

        for (int frame = 0; frame <= 9; frame++)
        {
            bool doubled = frame >= 5;
            Step(models, Clocked(doubled ? 2f : 1f, doubled ? 0.5d : 0d, doubled ? 0.5d : 0d, ClientClockStart.Creation, 0d), frame * 0.1d);
        }

        models.ShadowAnimation(prop).Item2.ShouldBe(0.4f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **Creation: the first frame at or after the creating update advances nothing and stamps** — `m_flAnimTime` is never
    /// sent for a client-side entity (`baseentity.cpp:148-157`), so it is 0 and the interval is zeroed
    /// (`c_baseanimating.cpp:5487-5490`). Created at 0.05 with a frame at 0 before it: 0 at 0.1 and 0.1 at 0.2. The control
    /// has no frame before the creation, which is a first frame or a seek, so the track's cold value stands: 0.05, then
    /// 0.15 (*the cold value moves to the grid with step 3*). **Created is told on the demo's clock** (item 5(e)): the
    /// creating update's tick, its join, is 3 (0.045 s at 66 Hz), between the frames; its stamp is curtime's. A slam that
    /// put the stamp at 0.25, past the frame at 0.1, is still a creation between 0 and 0.1.
    /// </remarks>
    [TestCase(true, 0.05d, 0f, 0.1f)]
    [TestCase(false, 0.05d, 0.05f, 0.15f)]
    [TestCase(true, 0.25d, 0f, 0.1f)]
    public void Simulate_APropCreatedBetweenTwoFrames_StartsItsClockAtTheFirstFrameAfter(bool framed, double stamp, float first, float second)
    {
        SceneProp prop = Clocked(1f, 0d, 0.05d, ClientClockStart.Creation, stamp);
        prop = prop with { Pose = prop.Pose with { AnimationJoinTick = 3 } };
        EntityModelSet models = Stepped(prop);

        if (framed)
        {
            models.Instances([], [], seconds: 0d);
        }

        Step(models, prop, 0.1d).ShouldBe(first, tolerance: 1e-5f);
        Step(models, prop, 0.2d).ShouldBe(second, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **A frame reset is `SetCycle( 0 )` alone** (`c_baseanimating.h:348`, `ResetClientsideFrame`, `:5021-5028`):
    /// `m_flAnimTime` keeps the last frame's stamp, so the next frame integrates from it. Running from 0, frames at 0, 0.1,
    /// 0.2; a reset at 0.25; the frame at 0.3 is 0 + 0.1 = 0.1 and 0.4 is 0.2. The track's closed form from the reset gives
    /// 0.05 and 0.15.
    /// </remarks>
    [Test]
    public void Simulate_AFrameResetBetweenTwoFrames_IntegratesFromTheFrameBefore()
    {
        SceneProp prop = Clocked(1f, 0d, 0d, ClientClockStart.Creation, 0d);
        EntityModelSet models = Stepped(prop);

        Step(models, prop, 0d);
        Step(models, prop, 0.1d);
        Step(models, prop, 0.2d).ShouldBe(0.2f, tolerance: 1e-5f, "the control: running before the reset");

        SceneProp reset = Clocked(1f, 0d, 0.25d, ClientClockStart.FrameReset, 0.25d);
        Step(models, reset, 0.3d).ShouldBe(0.1f, tolerance: 1e-5f);
        Step(models, reset, 0.4d).ShouldBe(0.2f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **A stepped flip seeds `m_flCycle` as the frame before left it** (B876 session 5m, open part (a)): `PreDataUpdate`
    /// saves `GetCycle()` (`c_baseanimating.cpp:4648`) and the flip's `PostDataUpdate` puts it back (`:4689-4692`). Between
    /// two frames only the packets write `m_flCycle` — each update of the entity restores the last networked value and
    /// unpacks what it carried (`c_baseentity.cpp:2164-2167`) — so the seed is the cycle the previous frame drew (0.4,
    /// server-animated at 0 and 0.1), or, when an earlier update of this frame's read loop came before the flip, that
    /// update's cycle (0.2 at tick 10, 0.15 s, read by the frame at 0.2; at tick 6, 0.09 s, the frame at 0.1 read it). The
    /// flip's first frame then spans back to the server's last `m_flAnimTime` (item 5(a)): the track's 0.1 s carried plus
    /// 0.05 s, then the frames integrate. The track's cold seed, 0.6, is not drawn: 0.75 was the old answer.
    /// </remarks>
    [TestCase(10, 0.35f, 0.45f)]
    [TestCase(6, 0.55f, 0.65f)]
    public void Simulate_AFlipToClientSideAnimation_SeedsWhatItsReadLoopLeftThenIntegrates(int priorTick, float first, float second)
    {
        SceneProp server = Prop() with { Pose = new ScenePose { X = 100f, Cycle = 0.4f } };
        EntityModelSet models = Stepped(server);

        Step(models, server, 0d).ShouldBe(0.4f, "the control: a server-animated cycle is the wire's");
        Step(models, server, 0.1d);

        SceneProp flipped = Clocked(1f, 0.1d, 0.15d, ClientClockStart.Flip, 0.15d, seed: 0.6f);
        flipped = flipped with { Pose = flipped.Pose with { FlipPrior = (priorTick, 0.2f), FlipAnimTimeSeconds = 0.05d } };
        Step(models, flipped, 0.2d).ShouldBe(first, tolerance: 1e-5f);
        Step(models, flipped, 0.3d).ShouldBe(second, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **A stepped flip's first frame is ONE `FrameAdvance`** (B876 session 5m; `c_baseanimating.cpp:5480-5493`): `(
    /// curtime − m_flAnimTime ) × GetSequenceCycleRate( GetSequence() ) × m_flPlaybackRate` at THIS frame's sequence and
    /// rate, back to the server's last `m_flAnimTime` (0.05 s), then `m_flAnimTime = curtime`. The fixture of the test
    /// above, seed 0.2: 0.2 + 0.15 = 0.35 however the track split the span. The control is the track's split all on the
    /// clock (0.1 s played); a sequence change between the flip and the frame folded 0.07 of another sequence's run into the
    /// track's cycle and left 0.03 played, which `closed − pose.Cycle` drew as 0.28.
    /// </remarks>
    [TestCase(0.1d, 0f)]
    [TestCase(0.03d, 0.07f)]
    public void Simulate_AFlipFrameWhoseTrackFoldedARun_AdvancesItsWholeIntervalAtTheFramesSequence(double played, float folded)
    {
        SceneProp server = Prop() with { Pose = new ScenePose { X = 100f, Cycle = 0.4f } };
        EntityModelSet models = Stepped(server);

        Step(models, server, 0d);
        Step(models, server, 0.1d);

        SceneProp flipped = Clocked(1f, played, 0.15d, ClientClockStart.Flip, 0.15d, seed: 0.6f + folded);
        flipped = flipped with { Pose = flipped.Pose with { FlipPrior = (10, 0.2f), FlipAnimTimeSeconds = 0.05d } };
        Step(models, flipped, 0.2d).ShouldBe(0.35f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **A flip frame at or before the networked `m_flAnimTime` holds and keeps that stamp** (`c_baseanimating.cpp:5480-5485`
    /// returns before `m_flAnimTime = curtime`): sent 0.25, the frame at 0.2 keeps the seed 0.2, and the frame at 0.3 adds
    /// 0.05 from it — 0.25. Restamped at 0.2 it adds 0.1.
    /// </remarks>
    [Test]
    public void Simulate_AFlipFrameBeforeTheNetworkedAnimTime_HoldsTheSeedAndCountsFromThatTime()
    {
        SceneProp server = Prop() with { Pose = new ScenePose { X = 100f, Cycle = 0.4f } };
        EntityModelSet models = Stepped(server);

        Step(models, server, 0d);
        Step(models, server, 0.1d);

        SceneProp flipped = Clocked(1f, 0d, 0.15d, ClientClockStart.Flip, 0.15d, seed: 0.6f);
        flipped = flipped with { Pose = flipped.Pose with { FlipPrior = (10, 0.2f), FlipAnimTimeSeconds = 0.25d } };
        Step(models, flipped, 0.2d).ShouldBe(0.2f, tolerance: 1e-5f);
        Step(models, flipped, 0.3d).ShouldBe(0.25f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **The frame before is the one before this FRAME, not this frame's earlier pass** (B876 session 5m, open part (a)):
    /// the world pass rewrites the stored cycle, so a later pass of the same frame that meets the flip first must read what
    /// was kept from before the frame. Server-animated 0.3 at 0, 0.4 at the world pass of 0.1; a later pass of that frame,
    /// at 0.11 (a pass at the same time re-simulates nothing), meets the flip with 0.01 s played since: 0.31. Reading the
    /// world pass's write gives 0.41.
    /// </remarks>
    [Test]
    public void Simulate_AFlipMetInALaterPassOfTheFrame_SeedsTheFrameBeforesCycle()
    {
        SceneProp server = Prop() with { Pose = new ScenePose { X = 100f, Cycle = 0.3f } };
        EntityModelSet models = Stepped(server);

        Step(models, server, 0d).ShouldBe(0.3f);
        Step(models, server with { Pose = server.Pose with { Cycle = 0.4f } }, 0.1d).ShouldBe(0.4f, "the control: the world pass wrote 0.4");

        SceneProp flipped = Clocked(1f, 0d, 0.1d, ClientClockStart.Flip, 0.1d, seed: 0.6f);
        flipped = flipped with { Pose = flipped.Pose with { FlipAnimTimeSeconds = 0.1d } };
        models.Instances([flipped], [], seconds: 0.11d, pass: "viewmodel");
        models.ShadowAnimation(flipped).Item2.ShouldBe(0.31f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **The per-frame rate is `GetSequenceCycleRate( hdr, GetSequence() )`** (`c_baseanimating.cpp:5492`) of the networked
    /// sequence, unmapped — a prop's and a player's alike (B876 sessions 5f, 5g) — **until a bone setup resets a sequence the
    /// model lacks to 0** (`StandardBlendingRules`, `:1967-1970`). The fixture's one sequence plays at 1 cycle a second; a
    /// sequence the model lacks lasts `SequenceDuration`'s 0.1 s (`:5604-5608`), so 10. Frames at 0 and 0.01 on sequence 0
    /// (0, 0.01); the wire sends sequence 1 for the 0.02 frame, whose interval runs at 10 (0.01 + 0.1 = 0.11); that frame's
    /// bones reset it, so 0.03 runs at 1 (0.12). Without the reset, 0.21; on `Studio_CPS` of the played sequence, 0.02 then
    /// 0.03 — the control, a wire that keeps sequence 0.
    /// </remarks>
    [TestCase(false, 1, 0.11f, 0.12f)]
    [TestCase(true, 1, 0.11f, 0.12f)]
    [TestCase(false, 0, 0.02f, 0.03f)]
    [TestCase(true, 0, 0.02f, 0.03f)]
    public void Simulate_AWireSequenceTheModelLacks_AdvancesAtTenUntilItsBonesResetIt(
        bool player, int sentAt2, float atTwo, float atThree)
    {
        SceneProp prop = player
            ? Prop() with { Pose = new ScenePose { X = 100f, Speed = 1f, PlaybackRate = 1f }, ClientSideAnimated = true }
            : Clocked(1f, 0d, 0d, ClientClockStart.Creation, 0d);
        EntityModelSet models = Stepped(prop);

        Step(models, prop, 0d).ShouldBe(0f, "the control: the first frame is the cold value");
        Step(models, prop, 0.01d).ShouldBe(0.01f, tolerance: 1e-5f);

        SceneProp sent = prop with { Pose = prop.Pose with { Sequence = sentAt2 } };
        Step(models, sent, 0.02d).ShouldBe(atTwo, tolerance: 1e-5f);
        Step(models, sent, 0.03d).ShouldBe(atThree, tolerance: 1e-5f);
    }

    /// <remarks>
    /// An entity created on a sequence its model lacks is reset by its first bone setup, at the creating frame, so its
    /// first advance already runs at sequence 0's rate: 0 then 0.01 (`c_baseanimating.cpp:1967-1970`).
    /// </remarks>
    [Test]
    public void Simulate_APropCreatedOnASequenceItsModelLacks_AdvancesAtSequenceZerosRate()
    {
        SceneProp prop = Clocked(1f, 0d, 0d, ClientClockStart.Creation, 0d);
        prop = prop with { Pose = prop.Pose with { Sequence = 1 } };
        EntityModelSet models = Stepped(prop);

        Step(models, prop, 0d).ShouldBe(0f);
        Step(models, prop, 0.01d).ShouldBe(0.01f, tolerance: 1e-5f);
    }

    /// <remarks>
    /// **Item 5(f): a sequence change applies to the whole interval of the first frame that reads it, and continues the
    /// cycle** (`FrameAdvance`, `c_baseanimating.cpp:5492-5493`, `GetSequenceCycleRate( hdr, GetSequence() )` each frame).
    /// Seed 0, sequence 0 at 1 cycle a second on 0.1 s frames to 0.4; sequence 1, at 2, from the 0.5 frame: 0.4 + 0.2 = 0.6,
    /// then 0.8. The control keeps sequence 0: 0.5, then 0.6.
    /// </remarks>
    [TestCase(1, 0.6f, 0.8f)]
    [TestCase(0, 0.5f, 0.6f)]
    public void Simulate_ASequenceChangeOnTenthSecondFrames_AdvancesTheReadingFramesWholeIntervalAtTheNewRate(
        int changedTo, float atHalf, float atSixTenths)
    {
        SceneProp prop = Clocked(1f, 0d, 0d, ClientClockStart.Creation, 0d);
        EntityModelSet models = new();
        models.Add([prop], path => ModelFramesFixture.TwoRateLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });

        for (int frame = 0; frame <= 4; frame++)
        {
            Step(models, prop, frame * 0.1d);
        }

        SceneProp changed = prop with { Pose = prop.Pose with { Sequence = changedTo } };
        Step(models, changed, 0.5d).ShouldBe(atHalf, tolerance: 1e-5f);
        Step(models, changed, 0.6d).ShouldBe(atSixTenths, tolerance: 1e-5f);
    }

    private static SceneProp Clocked(
        float rate, double played, double playedAt, ClientClockStart start, double startSeconds, float seed = 0f) =>
        Prop() with
        {
            Pose = new ScenePose
            {
                X = 100f, Cycle = seed, PlaybackRate = rate, PlayedSeconds = played, PlayedAtSeconds = playedAt,
                ClockStart = start, ClockStartSeconds = startSeconds,
            },
            ClientSideAnimated = true,
        };

    private static EntityModelSet Stepped(SceneProp prop)
    {
        EntityModelSet models = new();
        models.Add([prop], path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) });
        return models;
    }

    private static float Step(EntityModelSet models, SceneProp prop, double seconds)
    {
        models.Instances([prop], [], seconds: seconds);
        return models.ShadowAnimation(prop).Item2;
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
