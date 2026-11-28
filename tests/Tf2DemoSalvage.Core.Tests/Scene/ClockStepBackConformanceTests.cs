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

        return new ScenePropTrack(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], Interval),
            Clock = clock,
        };
    }
}
