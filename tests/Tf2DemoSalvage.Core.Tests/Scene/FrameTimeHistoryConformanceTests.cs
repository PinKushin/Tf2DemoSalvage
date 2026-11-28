using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A history whose changetimes are frame seconds, as the per-frame `LATCH_ANIMATION_VAR` latch stamps them (B876 session
/// 5g): `GetLastChangeTime( LATCH_ANIMATION_VAR )` is `GetAnimTime()` (`c_baseentity.cpp:5970-5972`), which the previous
/// `FrameAdvance` set to that frame's `curtime` (`c_baseanimating.cpp:5525`) — a time between ticks, not a tick.
/// </summary>
public sealed class FrameTimeHistoryConformanceTests
{
    /// <summary>Changetimes between ticks bracket a target between them: older at 0.115, newer at 0.13.</summary>
    [Test]
    public void Bracket_FrameSecondChangeTimes_PairsTheFramesAroundTheTarget()
    {
        InterpolatedHistory history = new(1);
        history.Add(0.1f, 0, [1f]);
        history.Add(0.115f, 1, [2f]);
        history.Add(0.13f, 2, [3f]);

        Bracketing pair = history.Bracket(0.12f, 2)!.Value;

        (history.ChangeTimeAt(pair.Older), history.ChangeTimeAt(pair.Newer), history.ChangeTimeAt(pair.Oldest))
            .ShouldBe(((double)0.115f, (double)0.13f, (double)0.1f));
    }

    /// <summary>
    /// `AddToHead( changeTime, …, true )` removes a head with `changetime + 0.0001f > changeTime` (`interpolatedvar.h:701`):
    /// a latch 0.00005 s after the head flushes it, one 0.0002 s after keeps it. Control: the second history.
    /// </summary>
    [Test]
    public void Add_ALatchWithinTheEngineEpsilon_FlushesTheHead()
    {
        InterpolatedHistory close = new(1);
        close.Add(0.1, 0, [1f]);
        close.Add(0.10005, 1, [2f]);

        InterpolatedHistory apart = new(1);
        apart.Add(0.1, 0, [1f]);
        apart.Add(0.1002, 1, [2f]);

        (close.ArrivalAt(0).FlushedAt, apart.ArrivalAt(0).FlushedAt).ShouldBe((1, int.MaxValue));
    }

    /// <summary>
    /// `TimeFixup2_Hermite` respaces only on `fabs( dt1 - dt2 ) > 0.0001f` (`interpolatedvar.h:1393`): intervals of 0.125 s
    /// and 0.12505 s are even, so the third sample stays 1; 0.25 then 0.125 respaces it to 1 + (2 − 1) × (1 − 0.5) = 1.5.
    /// </summary>
    [Test]
    public void TimeFixup_FrameIntervalsWithinTheEpsilon_KeepTheStoredThirdSample()
    {
        InterpolatedHistory even = new(1);
        even.Add(0.0, 0, [1f]);
        even.Add(0.125, 1, [2f]);
        even.Add(0.25005, 2, [3f]);

        InterpolatedHistory uneven = new(1);
        uneven.Add(0.0, 0, [1f]);
        uneven.Add(0.25, 1, [2f]);
        uneven.Add(0.375, 2, [3f]);

        float[] evenThird = new float[1];
        float[] unevenThird = new float[1];
        even.TimeFixup(even.Bracket(0.2, 2)!.Value, evenThird).ShouldBeTrue();
        uneven.TimeFixup(uneven.Bracket(0.3, 2)!.Value, unevenThird).ShouldBeTrue();

        (evenThird[0], unevenThird[0]).ShouldBe((1f, 1.5f));
    }

    /// <summary>
    /// `RemoveEntriesPreviousTo` (`interpolatedvar.h:782-795`): newest first, the first entry older than the cut is kept with
    /// two more, `Truncate( i + 3 )`. Six frames 0.1 … 0.6, cut at 0.45: 0.4 is the first older, so 0.4, 0.3 and 0.2 stay
    /// and 0.1 goes — five entries, the oldest 0.2. A cut with fewer than three older deletes nothing.
    /// </summary>
    [Test]
    public void RemoveEntriesPreviousTo_ACutPastFourEntries_KeepsTheFirstOlderAndTwoMore()
    {
        InterpolatedHistory history = new(1);
        InterpolatedHistory shallow = new(1);

        for (int frame = 1; frame <= 6; frame++)
        {
            history.Add(frame / 10d, frame, [frame]);
            shallow.Add(frame / 10d, frame, [frame]);
        }

        history.RemoveEntriesPreviousTo(0.45);
        shallow.RemoveEntriesPreviousTo(0.25);

        (history.Count, history.ChangeTimeAt(0), history.ValuesAt(0)[0], shallow.Count).ShouldBe((5, (double)0.2f, 2f, 6));
    }
}
