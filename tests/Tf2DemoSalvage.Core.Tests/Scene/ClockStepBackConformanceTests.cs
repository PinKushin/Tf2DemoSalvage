using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What the engine draws after a packet sets the client clock BACK (B897, B880 review 11): the frame's target falls as it
/// does when the delay rises, so B860's rise machinery applies.
/// </summary>
/// <remarks>
/// `CClockDriftMgr::SetServerTick` (engine.dll x64, PE stamp `0x6AC41507`, `0x180165fa0`) slams the client tick to the
/// packet's when they differ by more than 10 ticks (<see cref="ClientClock"/>), and the frame reading that packet draws on
/// the new clock. Every earlier frame pruned its histories at its own target less
/// `EXTRA_INTERPOLATION_HISTORY_STORED` (`interpolatedvar.h:1057`, keeping the first entry older than the cut and two
/// more, `:791`), a target older than every kept entry answers the oldest (`:877-882`), and a settled variable is not
/// interpolated again until a latch re-arms it (`c_baseentity.cpp:879-887`).
///
/// Here the delay is 8 ticks throughout and the packet at demo 50 sets the clock 26 ticks back (offset 0, then 26), so
/// the frame at 49 aims at 41 and the frame at 50 at 50 − 8 − 26 = 16. Unlike a delay rise, the frame that reads the
/// packet already draws on the new clock: packets are read before the frame is drawn.
/// </remarks>
public sealed class ClockStepBackConformanceTests
{
    private const double Interval = 0.015d;

    /// <summary>
    /// **A settled entity holds across a clock step back.** A crate slides 0 to 300 over ticks 0 to 30 and rests; by 38 its
    /// target reached the last entry and it left the list. From 50 the target is 26 ticks earlier, mid-slide (260 at 60);
    /// the engine never interpolates it again, so 300. Round 10 drew 260: it took a rise to be the delay's only.
    /// </summary>
    [Test]
    public void At_ASettledEntityAfterTheClockStepsBack_HoldsWhereItRested()
    {
        ScenePropTrack crate = Crate();

        for (int tick = 0; tick <= 30; tick += 3)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        (crate.At(49)!.Value.X, crate.At(60)!.Value.X).ShouldBe((300f, 300f));
    }

    /// <summary>
    /// **A latch while the clock is still behind re-arms every variable** (B897, B880 review 12 item 2, Fable's scenario B).
    /// `C_BaseEntity::Interp_Interpolate` (<c>c_baseentity.cpp:861-873</c>) sets every entry's `m_bNeedsToInterpolate` when
    /// `currentTime` is below the map's `m_lastInterpolationTime`, the curtime of the last frame the entity was on the list.
    /// The crate of <see cref="At_ASettledEntityAfterTheClockStepsBack_HoldsWhereItRested"/> settles at frame 38 (target 30,
    /// past every entry): curtime 38, then off the list. The clock steps 26 back at 50. A latch at 55 changes only the yaw
    /// and lists it again at curtime 55 − 26 = 29 &lt; 38, so the origin is re-armed and drawn at 55 − 8 − 26 = 21. The
    /// frame at 38 cut before 30 − 3.33 = 26.67, keeping 24 with 21 and 18, so 21 is held: 210, mid-slide. Held, 300.
    /// </summary>
    [Test]
    public void At_ALatchWhileTheClockIsBehindItsLastFrame_ReArmsASettledOrigin()
    {
        ScenePropTrack crate = Crate();

        for (int tick = 0; tick <= 30; tick += 3)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.Add(55, new ScenePose { X = 300f, Yaw = 90f });

        crate.At(55)!.Value.X.ShouldBe(210f, 0.001f);
    }

    /// <summary>
    /// **A re-armed variable that settled again is held through a later step back the entity is off the list for** (B880
    /// review 13, item 5, Gemini). The crate of <see cref="At_ALatchWhileTheClockIsBehindItsLastFrame_ReArmsASettledOrigin"/>:
    /// settled at 38, the clock 26 back at 50, the yaw latch at 55 re-arms the origin. It settles again at 64 (target
    /// 64 − 8 − 26 = 30, the newest), the yaw at 89 (89 − 34 = 55). A packet at 100 (server 37) slams the clock to lag 63,
    /// with nothing listed: no re-arm (`c_baseentity.cpp:861-873` runs only for a listed entity). Frame 100 aims at
    /// 100 − 8 − 63 = 29, mid-slide, but the origin is settled: 300. Counting the first re-arm as still in force drew it
    /// again.
    /// </summary>
    [Test]
    public void At_AStepBackAfterAReArmSettledAgain_HoldsWhereItRested()
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(50, 24);
        clock.Note(100, 37);
        ScenePropTrack crate = Crate(clock);

        for (int tick = 0; tick <= 30; tick += 3)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.Add(55, new ScenePose { X = 300f, Yaw = 90f });

        (clock.LagAt(99), clock.LagAt(100)).ShouldBe((26, 63));
        crate.At(100)!.Value.X.ShouldBe(300f, 0.001f);
    }

    /// <summary>
    /// **An entity on the list at a step back re-arms a variable that settled before it** (B897, B880 review 12 item 2,
    /// Fable's scenario A). An update every ten ticks, the origin moving ten units a tick, the yaw following the tick to 20
    /// and still from then. The frame at 38 aims at 30, past every entry (30 the newest): both settle, curtime 38. The latch
    /// at 40 changes the origin only, which lists the entity again; the same packet sets the clock 13 back, so curtime is
    /// 40 − 13 = 27 &lt; 38 and the yaw is re-armed too. Its target is 40 − 8 − 13 = 19; nothing earlier frames cut reaches
    /// it (the frame at 38 cut before 26.67, keeping 20, 10 and 0), so the yaw is drawn between 10 and 20 on a straight
    /// line: 19. Held, 20.
    /// </summary>
    [Test]
    public void At_AStepBackWhileTheEntityIsListed_ReArmsAnglesThatHadSettled()
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(40, 27);
        ScenePropTrack mover = Crate(clock);

        for (int tick = 0; tick <= 90; tick += 10)
        {
            mover.Add(tick, new ScenePose { X = tick * 10f, Yaw = tick < 20 ? tick : 20 });
        }

        mover.At(40)!.Value.Yaw.ShouldBe(19f, 0.001f);
    }

    /// <summary>
    /// **A moving entity cannot reach history earlier frames pruned.** An update every three ticks at ten units a tick. The
    /// frame at 49 aimed at 41 and cut before 41 − 3.33 = 37.67: the first entry older is 36, kept with 33 and 30. The frame
    /// at 50 aims at 16; the oldest entry held is 30, so 300. Round 10 compared with the earlier frames' reach taken at
    /// THIS frame's lag (41 − 26 = 15 ≤ 16) and drew 160.
    /// </summary>
    [Test]
    public void At_AMovingEntityAfterTheClockStepsBack_ReachesNoFurtherBackThanEarlierFramesKept()
    {
        ScenePropTrack crate = Crate();

        for (int tick = 0; tick <= 99; tick += 3)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.At(50)!.Value.X.ShouldBe(300f);
    }

    /// <summary>
    /// **A back-step is judged against the lag the signons left, not against zero** (B880 review 12, item 6;
    /// <c>LastRiseAtOrBefore</c>). Two signons read before every packet: server 0 (the stamp offset 0), then server 30
    /// (30 off: slams, lag −30, the client 30 ahead). A packet at demo 50, server 51, is 29 off and slams: lag −1, a rise of
    /// 29. An update every tick at ten units a tick. The frame at 49 aimed at 49 − 8 + 30 = 71 and cut before 67.67: the
    /// first entry older is 49, kept with 48 and 47. The frame at 50 aims at 50 − 8 + 1 = 43; the oldest held is 47, so
    /// 470. Judged against 0, −1 is no rise and the frame draws 430.
    /// </summary>
    [Test]
    public void At_AStepBackFromASignonsLag_ReachesNoFurtherBackThanEarlierFramesKept()
    {
        ClientClock clock = new();
        clock.Note(int.MinValue, 0);
        clock.Note(int.MinValue, 30);
        clock.Note(50, 51);
        ScenePropTrack crate = Crate(clock);

        for (int tick = 0; tick <= 99; tick++)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.At(50)!.Value.X.ShouldBe(470f);
    }

    /// <summary>
    /// **A slam inside a server pause falls after the frame before the pause** (B880 review 13, item 6): a paused frame
    /// returns before `Interpolate` (<c>c_baseentity.cpp:2845</c>, <c>:3226</c>), so it neither prunes nor settles.
    /// Hand-computed: lag 0, a pause read at 20, a packet at 30 whose offset 35 is 15 off the held 0 + 10 (slams: stored
    /// 25, lag 35 at 30), unpaused at 40. The crate slides 0 to 120 over 0 to 12 (an entry every 3 ticks) and rests. Frame
    /// 19 aimed 11, the last interpolated frame: not settled (the newest is 12), cut before 7.67, keeping the first entry
    /// older, 6, with 3 and 0 (<c>interpolatedvar.h:791</c>). Frames 20 to 29 would aim 12 and settle it, but are paused.
    /// Frame 30 is paused and drawn uninterpolated, so the fall is read on frame 40, the first interpolated one (B880 review
    /// 14, item 9): a resting update there, X 120, latches the crate back onto the list (review 14 item 4), and the frame
    /// aims 40 − 45 − 8 = −13, before every entry: the oldest kept, 0, so 0. With the rise placed at the paused frame 29,
    /// the crate settled at 20 and held 120.
    /// </summary>
    [Test]
    public void At_ASlamInsideAServerPause_FallsAfterTheFrameBeforeThePause()
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Pause(20, paused: true);
        clock.Note(30, -5);
        clock.Pause(40, paused: false);
        ScenePropTrack crate = Crate(clock);

        for (int tick = 0; tick <= 12; tick += 3)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.Add(40, new ScenePose { X = 120f });

        (clock.LagAt(29), clock.LagAt(40), clock.LastUnpausedAtOrBefore(29), clock.LastUnpausedAtOrBefore(40)).ShouldBe((9, 45, 19, 40));
        crate.At(40)!.Value.X.ShouldBe(0f, 0.001f);
    }

    /// <summary>
    /// **A step back does not send a drawn entity back to its birth pose** (review 5's clause, B880 review 11 item 2c):
    /// born at 40, skin 1 from 45. The frame at 49 aimed at 41, past birth, so it drew from the history; the step sends the
    /// target to 16, before birth, but the skin is a plain networked member, live from the latest update: 1. Round 10 read
    /// the earlier frames at this frame's lag (15, before birth) and drew the birth pose's skin 0.
    /// </summary>
    [Test]
    public void At_AYoungEntitySentBeforeItsBirthByAStepBack_KeepsItsLatestState()
    {
        ScenePropTrack crate = Crate();

        crate.Add(40, new ScenePose());
        crate.Add(45, new ScenePose { Skin = 1 });

        crate.At(50)!.Value.Skin.ShouldBe(1);
    }

    private static ScenePropTrack Crate()
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(50, 24);

        return Crate(clock);
    }

    private static ScenePropTrack Crate(ClientClock clock)
    {
        return new ScenePropTrack(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], Interval),
            Clock = clock,
        };
    }
}
