using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 4: the client-side cycle's clock as a frame draws it, stepped and cold, held and paused.
/// </summary>
/// <remarks>
/// Engine read: `C_BaseAnimating::UpdateClientSideAnimation` runs `FrameAdvance` every frame for each entity on the
/// client-side animation list (<c>c_baseanimating.cpp:5134-5146</c>), and `FrameAdvance` adds
/// <c>(curtime − m_flAnimTime) × cyclerate × m_flPlaybackRate</c> (<c>:5476-5546</c>), whether or not the entity is on the
/// interpolation list.
/// </remarks>
public sealed class AnimationReview4ConformanceTests
{
    private const double Interval = ScenePropTrack.Tf2TickInterval;

    /// <summary>
    /// The interval a synthetic demo states, a float widened: every clock stamp is a double product on this axis (session
    /// 5c), so an exact expectation is written on it, not on <see cref="Interval"/>.
    /// </summary>
    private const double DemoInterval = (double)0.015f;

    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// Empty packets before a fixture's first update that end the skip grid's first read loop at it (B876, the grid step):
    /// two counted commands precede them, so the creating update is the 99th.
    /// </summary>
    internal const int CreationClosesTheFirstLoop = 96;

    /// <summary>The rate-weighted clock a frame at <paramref name="seconds"/> plays, as the scene extends it.</summary>
    /// <param name="pose">A client-side-animated pose.</param>
    /// <param name="seconds">The frame's time.</param>
    /// <returns>The integral of the rate from the clock's start to the frame.</returns>
    internal static double PlayedBy(ScenePose pose, double seconds) =>
        pose.PlayedSeconds!.Value + ((seconds - pose.PlayedAtSeconds) * pose.PlaybackRate);

    /// <summary>
    /// **A settled client-side prop keeps playing between wakes** (item 1, Fable): created at 100 with no later update, a
    /// timeline stepped a tick at a time and a cold one built for each tick hand the same clock, and at 166 it has played
    /// 66 ticks. Stamped at the sampled tick, the stepped timeline served its last wake's clock — 0 at 166 where the engine
    /// and a cold seek had played 66 ticks. **On the skip grid** (B876, the grid step): the padding ends the first read loop
    /// at the creating update, so the cold seek's frame there stamps and every later moment runs from it.
    /// </summary>
    [Test]
    public void PropsAt_ASettledClientSidePropSteppedForward_PlaysAsAColdSeekDoes()
    {
        byte[] demo = SyntheticAnimatingProp.PaddedDemo(
            CreationClosesTheFirstLoop, null, Models, [true], null, (100, 1, [], 0.3f, null));
        DemoTimeline stepped = DemoTimeline.Build(demo);
        stepped.LocalVision.LoopEndAfter(0).ShouldBe(100, "the instrument: the first loop ends at the creation");

        for (int tick = 100; tick <= 166; tick++)
        {
            ScenePose walked = Drawn(stepped, tick);
            ScenePose cold = Drawn(DemoTimeline.Build(demo), tick);

            (walked.Cycle, walked.PlayedSeconds, walked.PlayedAtSeconds).ShouldBe(
                (cold.Cycle, cold.PlayedSeconds, cold.PlayedAtSeconds), $"tick {tick}");
        }

        ScenePose last = Drawn(stepped, 166);
        PlayedBy(last, 166 * DemoInterval).ShouldBe(66 * DemoInterval, 1e-12);
        last.Cycle.ShouldBe(0f, "the seed is the constructed 0, never the wire's 0.3");
    }

    /// <summary>
    /// **A held pose hands the client's cycle, not the wire's** (item 1): `Held` serves a track that is not interpolating,
    /// and a paused frame; the engine's `FrameAdvance` runs for the entity either way. Held and interpolated, the seed and
    /// the clock agree. The control, server-animated, holds the wire's 0.3 with no clock.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Held_AClientSideAnimatedProp_HandsTheSameClockAsAt(bool clientSide)
    {
        // Padded so the cold clock runs from the creation (B876, the grid step).
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedDemo(
            CreationClosesTheFirstLoop, null, Models, clientSide ? [true, true] : null, null, (100, 1, [], 0.3f, null), (110, 1, [], 0.5f, null)));
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();

        ScenePose held = track.Held(130d)!.Value;

        if (clientSide)
        {
            ScenePose at = track.At(130d)!.Value;
            (held.Cycle, held.PlayedSeconds, held.PlayedAtSeconds).ShouldBe((at.Cycle, at.PlayedSeconds, at.PlayedAtSeconds));
            held.Cycle.ShouldBe(0f);
            PlayedBy(held, 130 * DemoInterval).ShouldBe(30 * DemoInterval, 1e-12);
        }
        else
        {
            (held.Cycle, held.PlayedSeconds).ShouldBe((0.5f, (double?)null));
        }
    }

    /// <summary>
    /// **A trim's carry serves every step of the track's schedule** (item 2, Fable, the cavecrew reviewer): the fixture of
    /// <see cref="AnimationReview3ConformanceTests.At_AfterATrimPastAnOldArm_DrawsWhatTheUntrimmedTrackDraws"/> under a
    /// schedule that raises `sv_client_min_interp_ratio` at 1500. `At(1000)` samples under `AsOf(999)`, the prefix before
    /// that step — another instance than the track's own — and the frames it asks are ones every prefix answers alike
    /// (a frame's target is <c>AsOf( frame − 1 )</c>'s). Untrimmed and trimmed both draw 610's live 0.9. The control is the
    /// one-step schedule, whose `AsOf` is the track's own instance.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void At_AfterATrimUnderAMultiStepSchedule_DrawsWhatTheUntrimmedTrackDraws(bool stepped)
    {
        InterpolationSchedule schedule = stepped
            ? InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [(1500, MinimumRatio(4))], Interval)
            : InterpolationSchedule.Tf2Default;
        ScenePropTrack untrimmed = AnimationReview3ConformanceTests.ArmedLongAgo();
        ScenePropTrack trimmed = AnimationReview3ConformanceTests.ArmedLongAgo();
        untrimmed.Interpolation = schedule;
        trimmed.Interpolation = schedule;

        trimmed.TrimBefore(1000);

        ReferenceEquals(schedule.AsOf(999), schedule).ShouldBe(!stepped, "the control: only the stepped schedule samples under a prefix");
        float[] drawn = [untrimmed.At(1000d)!.Value.PoseParameters[0], trimmed.At(1000d)!.Value.PoseParameters[0]];
        drawn.ShouldBe([0.9f, 0.9f]);
    }

    /// <summary>
    /// **A trim carries the listing the real gate gives** (item 3, Sonnet): the fixture of
    /// <see cref="AnimationReview3ConformanceTests.PropsAt_ALatchOnAnUpdateThatHidTheEntity_ListsNothing"/>, the track
    /// trimmed at 41 after a timeline bound its `ShouldInterpolate` — as `Builder.Trim` now binds before trimming. Hidden at
    /// 40's latch, nothing lists it and the live 0.6 draws at 41, trimmed or not; an unbound trim took every listing as
    /// made and carried the blend. The control is visible at 40: still blending below 0.6.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PropsAt_ATrimAfterALatchTheGateRefused_ListsNothing(bool hidden)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        ScenePose latched = new() { X = 1f, PoseParameters = [0.6f] };

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(
            40, latched with { Hidden = hidden }, 40, 40, 40,
            new AnimationSent(0, UInt128.Zero) { PoseParameters = 1, AnimationTime = true }, predictable: false);
        track.Add(41, latched, 40, 40, 40, default, predictable: false);

        _ = DemoTimeline.ForTracks([track]);
        track.TrimBefore(41);
        float drawn = Drawn(DemoTimeline.ForTracks([track]), 41).PoseParameters[0];

        if (hidden)
        {
            drawn.ShouldBe(0.6f);
        }
        else
        {
            drawn.ShouldBeLessThan(0.6f);
        }
    }

    /// <summary>
    /// **A new sequence keeps a client-side cycle** (item 5(c), Fable, Sonnet, the cavecrew reviewer): created at 100, the
    /// parity changes at 110 with no frame-reset toggle. `ResetSequence`'s parity path resets `m_iv_flCycle` alone
    /// (<c>c_baseanimating.cpp:4737-4748</c>) and the client's cycle is kept across the update (<c>:4648</c>,
    /// <c>:4689-4692</c>); only `ResetClientsideFrame` zeroes it (<c>:5021-5028</c>). So the clock still runs from 100: 15
    /// ticks at 115, where restamping at 110 gave 5. The control is server-animated: the wire's restart stamps 110.
    /// </summary>
    [TestCase(true, 100)]
    [TestCase(false, 110)]
    public void PropsAt_AParityChangeWithoutAFrameReset_KeepsTheClientSideClock(bool clientSide, int clockTick)
    {
        // Padded so the cold clock runs from the creation (B876, the grid step).
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedDemo(
            CreationClosesTheFirstLoop, 0, Models, [clientSide, clientSide], [null, null], (100, 1, [], 0.3f, 0), (110, 1, [], 0.3f, 1)));

        ScenePose drawn = Drawn(timeline, 115);

        // The demo states the interval as a float, 0.015f: a micro-second's tolerance covers the widening.
        drawn.AnimationStartSeconds.ShouldBe(clockTick * Interval, 1e-6);

        if (clientSide)
        {
            PlayedBy(drawn, 115 * Interval).ShouldBe(15 * Interval, 1e-6);
        }
    }

    /// <summary>
    /// **The pose says what started its clock** (B876 session 5e): the scene's `FrameAdvance` starts differently from a
    /// creation (`c_baseanimating.cpp:5487-5490`) and a flip (item 5(a)). Client-side from its creation at 100: a creation
    /// at 100. Server-animated at 100 and flipped at 110: a flip at 110.
    /// </summary>
    [TestCase(true, ClientClockStart.Creation, 100)]
    [TestCase(false, ClientClockStart.Flip, 110)]
    public void PropsAt_AClientSideProp_NamesWhatStartedItsClock(bool fromCreation, ClientClockStart start, int tick)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            Models, [fromCreation, true], [null, null], (100, 1, [], 0.3f, null), (110, 1, [], 0.3f, null)));

        ScenePose drawn = Drawn(timeline, 115);

        (drawn.ClockStart, drawn.ClockStartSeconds).ShouldBe((start, tick * DemoInterval));
    }

    /// <summary>
    /// **A toggled `m_bClientSideFrameReset` starts the clock as a frame reset** (B876 session 5f; `ResetClientsideFrame`,
    /// `c_baseanimating.cpp:5021-5028`, answers a CHANGE of the bit). A client-side prop created at 100, the bit 0 at 100
    /// and 105 and 1 at 110: a frame reset at 110. The control states 0 throughout: the creation at 100 stands.
    /// </summary>
    [TestCase(true, ClientClockStart.FrameReset, 110)]
    [TestCase(false, ClientClockStart.Creation, 100)]
    public void PropsAt_AClientSidePropWhoseFrameResetToggles_NamesAFrameReset(bool toggled, ClientClockStart start, int tick)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
            Models,
            [true, true, true],
            [null, null, null],
            [false, false, toggled],
            (100, 1, [], 0.3f, null),
            (105, 1, [], 0.3f, null),
            (110, 1, [], 0.3f, null)));

        ScenePose drawn = Drawn(timeline, 115);

        (drawn.ClockStart, drawn.ClockStartSeconds).ShouldBe((start, tick * DemoInterval));
    }

    /// <summary>
    /// **A client-side clock read at its own tick has played nothing** (B876 session 5c, the float-product class): the
    /// engine's cycle starts at construction (`c_baseanimating.cpp:746-747`) and the first `FrameAdvance` spans nothing
    /// (`:5487-5490`). The stamp was `tick * interval` in float while the clock reads `now × interval` in double; at 103 the
    /// float product rounds BELOW the double (0.015f), so the rate change the same update notes landed after the start and
    /// the clock played the gap. At 101 it rounds above — the control, green either way.
    /// </summary>
    [TestCase(103)]
    [TestCase(101)]
    public void PropsAt_AClientSidePropAtItsCreationTick_HasPlayedExactlyNothing(int created)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            Models, clientSideAnimated: true, (created, 1, [], 0.3f, null)));

        ScenePose drawn = Drawn(timeline, created);

        BitConverter.DoubleToInt64Bits(drawn.PlayedSeconds!.Value).ShouldBe(0L);
    }

    /// <summary>
    /// **A flip's seed sampled from many threads at once is one cycle** (item 9, the cavecrew reviewer): the seed is
    /// computed lazily and published through one immutable reference, so threads that race to compute it each publish the
    /// same value and every reader sees that value or computes it again. Eight threads per fresh track, fifty
    /// rounds, against a single-threaded read. The control: the seed is not the constructed 0, so an unpublished read
    /// would show. *Limit*: x64's memory model makes a missing barrier unobservable here; what this can catch is a
    /// seed that is not deterministic, or a publication that tears.
    /// </summary>
    [Test]
    public void At_AFlipSeedSampledFromManyThreadsAtOnce_IsOneCycle()
    {
        byte[] demo = SyntheticAnimatingProp.Demo(
            Models, [false, true], [null, null], (100, 1, [], 0.3f, 0), (110, 1, [], 0.6f, 0));
        float alone = DemoTimeline.Build(demo).Props.ShouldHaveSingleItem().At(120d)!.Value.Cycle;
        alone.ShouldNotBe(0f, "the control: a flip seeds what was drawn before it");

        for (int round = 0; round < 50; round++)
        {
            ScenePropTrack track = DemoTimeline.Build(demo).Props.ShouldHaveSingleItem();
            float[] seen = new float[8];

            Parallel.For(0, seen.Length, index => seen[index] = track.At(120d)!.Value.Cycle);

            seen.ShouldAllBe(cycle => BitConverter.SingleToInt32Bits(cycle) == BitConverter.SingleToInt32Bits(alone));
        }
    }

    private static ServerConVars MinimumRatio(int ratio)
    {
        ServerConVars server = new();
        server.Apply(new SetConVarMessage([new KeyValuePair<string, string>("sv_client_min_interp_ratio", $"{ratio}")]));
        return server.Snapshot();
    }

    private static ScenePose Drawn(DemoTimeline timeline, int tick)
    {
        List<SceneProp> drawn = [];

        timeline.PropsAt(tick, drawn);

        return drawn.ShouldHaveSingleItem().Pose;
    }
}
