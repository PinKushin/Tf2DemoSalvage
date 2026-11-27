using System.Collections.Generic;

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

    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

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
    /// and a cold seek had played 66 ticks.
    /// </summary>
    [Test]
    public void PropsAt_ASettledClientSidePropSteppedForward_PlaysAsAColdSeekDoes()
    {
        byte[] demo = SyntheticAnimatingProp.Demo(Models, clientSideAnimated: true, (100, 1, [], 0.3f, null));
        DemoTimeline stepped = DemoTimeline.Build(demo);

        for (int tick = 100; tick <= 166; tick++)
        {
            ScenePose walked = Drawn(stepped, tick);
            ScenePose cold = Drawn(DemoTimeline.Build(demo), tick);

            (walked.Cycle, walked.PlayedSeconds, walked.PlayedAtSeconds).ShouldBe(
                (cold.Cycle, cold.PlayedSeconds, cold.PlayedAtSeconds), $"tick {tick}");
        }

        ScenePose last = Drawn(stepped, 166);
        PlayedBy(last, 166 * Interval).ShouldBe(66 * Interval, 1e-9);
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
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            Models, clientSideAnimated: clientSide, (100, 1, [], 0.3f, null), (110, 1, [], 0.5f, null)));
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();

        ScenePose held = track.Held(130d)!.Value;

        if (clientSide)
        {
            ScenePose at = track.At(130d)!.Value;
            (held.Cycle, held.PlayedSeconds, held.PlayedAtSeconds).ShouldBe((at.Cycle, at.PlayedSeconds, at.PlayedAtSeconds));
            held.Cycle.ShouldBe(0f);
            PlayedBy(held, 130 * Interval).ShouldBe(30 * Interval, 1e-9);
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
