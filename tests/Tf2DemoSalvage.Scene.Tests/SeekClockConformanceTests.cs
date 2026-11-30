using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 session 5m, (A): the frames after a seek run on the clock the seek left (`ClientClock.AfterReload`), which the
/// source hands every consumer through <see cref="IMomentSource.Clock"/> — the scene's `MomentInfo.Clock` among them.
/// </summary>
public sealed class SeekClockConformanceTests
{
    /// <remarks>
    /// **The frame after a seek's landing continues its clock, so the latch reads it as a frame reading on, not a second
    /// seek.** A client-side prop stating every tick 100-400, the server 9 ahead from 105 (within the drift limit, so
    /// playing through never slams again: curtime is the demo tick). A reload to 250 slams its read loops up to the packets:
    /// the landing draws curtime 258 and the frame after 259 (`ClientClockSeekConformanceTests`). On the playthrough's clock
    /// the frame after would be 251 — a step back from 258, which `LatchFrameIsASeek` takes for a backwards seek and replays
    /// the skip frames again. The control: that second replay, on the playthrough's clock.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 2)]
    public void LatchAnimationVariables_TheFrameAfterASeeksLanding_ReadsOnWithoutASecondReplay(bool seeksClock, int replays)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];
        DemoTimeline timeline = DemoTimeline.Build(Core.Tests.SyntheticAnimatingProp.SlammedDemo(
            tick => tick >= 105 ? tick + 9 : tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, new[] { tick >= 220 ? 0.8f : 0.2f }, (float?)null, (int?)null))]));
        TimelineMoments moments = new(timeline);
        int asked = 0;
        EntityModelSet models = new()
        {
            IntervalPerTick = timeline.IntervalPerTick,
            SkipLatchFrames = entity =>
            {
                asked++;
                return timeline.SkipLatchFrames(entity, 250);
            },
        };
        List<SceneProp> props = [];

        moments.FrameClock(double.NegativeInfinity, 250, skipping: true);
        moments.PropsAt(250, props);
        models.FrameReadFrom = double.NegativeInfinity;
        models.LatchAnimationVariables(props, moments.Clock.CurTickAt(250) * timeline.IntervalPerTick);

        moments.FrameClock(250, 251, skipping: false);
        moments.PropsAt(251, props);
        models.FrameReadFrom = 250;
        models.LatchAnimationVariables(props, (seeksClock ? moments.Clock : timeline.Clock).CurTickAt(251) * timeline.IntervalPerTick);

        (moments.Clock.CurTickAt(250), moments.Clock.CurTickAt(251)).ShouldBe((258d, 259d), "the instrument: the seek's clock");
        asked.ShouldBe(replays);
    }

    /// <remarks>
    /// **The source hands the frame time to its carried feet** (B876 part 2, D267): a still player looking at 0 from 100 and at
    /// 90 from 200; a reload drawing 350 with a 4 ms frame time runs his new anim state over the grid frames before it
    /// (`SkipFrameFeetConformanceTests` holds the arithmetic: about 4 degrees), where the control, with no frame time, plants
    /// the timeline's per-tick feet, long since turned to 45.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void PlayersAt_AReloadsFrameTime_TurnsTheCarriedFeetOverTheSkipFrames(bool handed)
    {
        DemoTimeline timeline = DemoTimeline.Build(Core.Tests.SyntheticPlayer.DemoOfEyesOverTicks(
            0.015f, [.. Enumerable.Range(100, 301).Select(tick => (tick, 0f, tick >= 200 ? 90f : 0f, 0f))]));
        TimelineMoments moments = new(timeline);
        List<ScenePlayer> players = [];
        float planted = timeline.PlayersAt(350).ShouldHaveSingleItem().Yaw;
        planted.ShouldBe(45f, 1f, "the instrument: the timeline's feet");

        if (handed)
        {
            moments.FrameTime(reload: true, skipping: true, realSeconds: 0.004f);
        }

        moments.PlayersAt(350, players);

        players.ShouldHaveSingleItem().Yaw.ShouldBe(handed ? 4.2f : planted, handed ? 0.5f : 0f);
    }
}
