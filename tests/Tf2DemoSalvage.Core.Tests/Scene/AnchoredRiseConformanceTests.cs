using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A delay rise (B860) over a cycle history the engine reset where no bone setup saw it (B878): the rise's held target and
/// pruned floor are read off the stored history, and the anchored walk then reads the engine's list (B879).
/// </summary>
/// <remarks>
/// **The engine prunes whichever list the variable holds** — `RemoveEntriesPreviousTo( currentTime − amount −
/// EXTRA_INTERPOLATION_HISTORY_STORED )` at `Interpolate` and at a latch (`interpolatedvar.h:1062`, `:667`), keeping the
/// first entry older than the cut and two more — and after an unseen `Reset()` that list is three entries at the reset
/// holding the value just received, then the later latches (`:740-751`). A target older than everything kept answers the
/// oldest kept (`:877-882`). Fixture: a cycle updated every tick with its animation time equal to the tick, so an
/// entry's changetime is its tick; a view whose last setup, at 10, saw parity 0; the delay rising from 8 to 34 ticks at 50
/// (<see cref="InterpolationRiseConformanceTests.RiseAtFifty"/>).
/// </remarks>
public sealed class AnchoredRiseConformanceTests
{
    private static readonly BoneSetup SeenAtTen = new(10, 0, null);

    /// <summary>Updates every tick from 0 to <paramref name="last"/>, cycle tick/100, parity 1 from <paramref name="startsAt"/>.</summary>
    private static ScenePropTrack Cycling(int last, int startsAt)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= last; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= startsAt ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick);
        }

        return track;
    }

    private static float CycleAt(ScenePropTrack track, double tick, BoneSetup? setup) =>
        track.At(tick, track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick)), setup)!.Value.Cycle;

    /// <summary>
    /// **A kept reset just inside the tail the last old-delay frame cut**: parity starts at 37; the view, last set up at
    /// 10 with parity 0, sets up again at 40 — by then every update from 37 had reset (each differed from 0), so the reset
    /// it keeps is 40's, and from 40 the parity it stored matches and nothing resets again. The frame at 50 (old delay,
    /// target 42) cut at 38.67: the stored history keeps 38, 37 and 36; the engine's list holds nothing older than the
    /// reset at 40, so it keeps all of it. At 55 the new delay aims at 21: the engine answers its oldest, the reset, 0.40;
    /// the stored history's floor is 36, 0.36 — the answer with every update seen, the control.
    /// </summary>
    [Test]
    public void At_ARiseAfterAKeptResetInsideTheKeptTail_HoldsTheReset()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 37);

        CycleAt(track, 55, new BoneSetup(40, 1, 40)).ShouldBe(0.40f);
        CycleAt(track, 55, null).ShouldBe(0.36f, "the control: every update seen, the stored floor");
    }

    /// <summary>
    /// **A view with no setup since the parity changed resets on every update** (B878): from the setup at 10, every update
    /// from 37 differs from its parity, so the engine's list after 55's update is only that update's reset. At 55, under
    /// the risen delay, it answers 0.55 — whatever floor the stored history keeps.
    /// </summary>
    [Test]
    public void At_ARiseWithEveryUpdateUnseen_HoldsTheNewestReset()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 37);

        CycleAt(track, 55, SeenAtTen).ShouldBe(0.55f);
    }

    /// <summary>
    /// **A held variable whose reset came from an update that latched nothing**: updates to 40, settled by the frame at
    /// 48; then at 45 an update states parity 1 and cycle 0.50 with the animation time unchanged, so no entry latches but
    /// `Reset()` seeds 0.50 (`interpolatedvar.h:745`). After the rise the engine walks the reset's three entries and
    /// answers 0.50; with every update seen the variable holds where it settled, 0.40 (the control).
    /// </summary>
    [Test]
    public void At_ARiseAfterAResetThatLatchedNothing_HoldsTheResetsSeed()
    {
        ScenePropTrack track = Cycling(last: 40, startsAt: int.MaxValue);
        track.Add(45, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 45, animationAppliedAt: 40);

        CycleAt(track, 55, SeenAtTen).ShouldBe(0.50f);
        CycleAt(track, 55, null).ShouldBe(0.40f, "the control: held where it settled");
    }
}
