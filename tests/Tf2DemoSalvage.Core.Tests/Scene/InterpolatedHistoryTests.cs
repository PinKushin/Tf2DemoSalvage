using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A history trimmed for a checkpoint (D217 step 3) must answer every question at or after its cut as before.</summary>
public sealed class InterpolatedHistoryTests
{
    /// <summary>Twenty entries, each changed and received at its own tick, valued at its tick.</summary>
    private static InterpolatedHistory Twenty()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 20; tick++)
        {
            history.Add(tick, tick, [tick]);
        }

        return history;
    }

    /// <summary>
    /// **A settle scan carries on from where the last one stopped** (B860 merge review): a variable that never settles was
    /// scanned from its last change on every call. Frames 10 to 50 asked (41), then 10 to 60 settling at 55: the second
    /// asks only 51 to 55 (5).
    /// A scan that found its frame answers again without asking anything, and a trim starts over.
    /// </summary>
    [Test]
    public void SettleFrame_AskedAgainFurther_ScansOnlyTheNewFrames()
    {
        InterpolatedHistory history = Twenty();
        object schedule = new();
        System.Collections.Generic.List<int> asked = [];

        history.SettleFrame(schedule, 0, -1, 10, 50, asked, static (frame, list) => { list.Add(frame); return false; }).ShouldBeNull();
        int firstScan = asked.Count;
        history.SettleFrame(schedule, 0, -1, 10, 60, asked, static (frame, list) => { list.Add(frame); return frame == 55; }).ShouldBe(55);
        int secondScan = asked.Count - firstScan;
        history.SettleFrame(schedule, 0, -1, 10, 70, asked, static (frame, list) => { list.Add(frame); return true; }).ShouldBe(55);
        int thirdScan = asked.Count - firstScan - secondScan;
        history.SettleFrame(schedule, 0, -1, 10, 54, asked, static (frame, list) => { list.Add(frame); return true; }).ShouldBeNull();

        history.DropReceivedBefore(5, tail: 2);
        history.SettleFrame(schedule, 0, -1, 10, 12, asked, static (frame, list) => { list.Add(frame); return false; }).ShouldBeNull();

        (firstScan, secondScan, thirdScan, asked[^1]).ShouldBe((41, 5, 0, 12));
    }

    /// <summary>
    /// **The latest change is memoized and a trim does not corrupt it** (B860 merge review): twenty entries where 11 to 20
    /// restate 10, asked at 20 (10), then trimmed and asked again (still 10, now at a shifted index).
    /// </summary>
    [Test]
    public void LatestChange_AfterARunOfRestatementsAndATrim_IsTheLastRealChange()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 20; tick++)
        {
            history.Add(tick, tick, [System.Math.Min(tick, 10)]);
        }

        // Asked early first, so the memo is extended forward later, and again after an append that changes (review 18, Fable).
        int? early = history.LatestChange(9, 0, -1);
        int? before = history.LatestChange(20, 0, -1);
        history.Add(21, 21, [21]);
        int? appended = history.LatestChange(21, 0, -1);
        history.DropReceivedBefore(5, tail: 2);

        // The trim shifted the history by two (review 19, Codex), so the answers after it come from moved indices.
        (early, before, appended, history.Count, history.LatestChange(20, 0, -1), history.LatestChange(9, 0, -1))
            .ShouldBe((9, 10, 21, 19, 10, 9));
    }

    /// <summary>
    /// **The memos are keyed by variable and by schedule** (B860 review 18, Sonnet). Two components, the first changing
    /// every tick to 20 and the second fixed after 5: the first's latest change is 20, the second's 5. And one change
    /// asked under two schedules settles where each says, not where the first one asked found. (The client-clock key went
    /// with the per-seek clock, D270.)
    /// </summary>
    [Test]
    public void LatestChangeAndSettleFrame_EachKeyPartVaried_AnswerTheirOwn()
    {
        InterpolatedHistory history = new(2);

        for (int tick = 1; tick <= 20; tick++)
        {
            history.Add(tick, tick, [tick, System.Math.Min(tick, 5)]);
        }

        (int?, int?) latest = (history.LatestChange(20, 0, 1), history.LatestChange(20, 1, 1));
        object schedule = new();

        // Each part of the key varied from the first call alone, each predicting another frame (review 19, Sonnet).
        int?[] settled =
        [
            history.SettleFrame(schedule, 0, 1, 10, 50, 30, static (frame, at) => frame == at),
            history.SettleFrame(new object(), 0, 1, 10, 50, 40, static (frame, at) => frame == at),
            history.SettleFrame(schedule, 1, 1, 10, 50, 41, static (frame, at) => frame == at),
            history.SettleFrame(schedule, 0, -1, 10, 50, 42, static (frame, at) => frame == at),
            history.SettleFrame(schedule, 0, 1, 11, 50, 43, static (frame, at) => frame == at),
        ];

        (latest, settled[0], settled[1], settled[2], settled[3], settled[4])
            .ShouldBe(((20, 5), 30, 40, 41, 42, 43));
    }

    /// <summary>
    /// **The walk passes a width change's reset, never comparing across it** (B860 reviews 20 and 21, merge review 2; B891
    /// review 13): five one-wide entries 1-5, each a change, then six-wide from 10 with component 4 stepping to 1 at 13.
    /// `SetMaxCount`'s `Reset()` arms nothing (`interpolatedvar.h:740-752`, `:1272`), so asked for (3, 3) at 15 the answer is
    /// 13; asked for the whole entry at 11, the walk passes the reset (whose entries are never compared, so no one-wide
    /// entry meets a six-wide one) to 5, the last change before it. A span the older generation cannot hold throws.
    /// </summary>
    [Test]
    public void LatestChange_AcrossAWidthChange_PassesTheReset()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 5; tick++)
        {
            history.Add(tick, tick, [tick]);
        }

        history.SetMaxCount(6, 10, [0f, 0f, 0f, 0f, 0f, 0f]);

        for (int tick = 11; tick <= 15; tick++)
        {
            history.Add(tick, tick, [0f, 0f, 0f, 0f, tick >= 13 ? 1f : 0f, 0f]);
        }

        (history.LatestChange(11, 0, -1), history.LatestChange(15, 3, 3)).ShouldBe((5, 13));

        // Asked inside the one-wide generation for a span it cannot hold: a caller asking the wrong history, which fails
        // loudly rather than reading as a change on every entry (merge review 2).
        Should.Throw<System.ArgumentOutOfRangeException>(() => history.LatestChange(5, 3, 3));

        // And asked for that span just after the reset (B891 lead review): with no change in the six-wide generation
        // yet, the walk passes the reset into the one-wide entries and throws the same way, where before review 13 the
        // reset itself answered (10). Every resizable history's caller asks whole entries.
        Should.Throw<System.ArgumentOutOfRangeException>(() => history.LatestChange(11, 3, 3));
    }

    /// <summary>
    /// **Asked before what the memo has examined, it walks back and keeps what it met** (B860 merge review 2): values 1, 2,
    /// 2, 2, 5, 5, 7 at ticks 1 to 7. Asked at 7 first (the run starts at the change at 7), then at 3 (2, the walk passing
    /// the change at 5 on the way and keeping it), at 6 (5, from what the walk kept), at 4 (2) and at 7 again (7).
    /// </summary>
    [Test]
    public void LatestChange_AskedBackwardsAfterForwards_IsTheChangeAtOrBefore()
    {
        InterpolatedHistory history = new(1);
        float[] values = [1, 2, 2, 2, 5, 5, 7];

        for (int tick = 1; tick <= 7; tick++)
        {
            history.Add(tick, tick, [values[tick - 1]]);
        }

        int?[] answers =
        [
            history.LatestChange(7, 0, -1), history.LatestChange(3, 0, -1), history.LatestChange(6, 0, -1),
            history.LatestChange(4, 0, -1), history.LatestChange(7, 0, -1),
        ];

        answers.ShouldBe([7, 2, 5, 2, 7]);
    }

    /// <summary>
    /// **A backward walk passes a reset's generation start and does not stop there** (B860 review 22, Fable): values 1, 2, 2
    /// at ticks 1 to 3, a `Reset` at 4 to the same 2, then 2, 2, 3 at 5 to 7. Asked at 7 (7), then at 2 (2), then at 5:
    /// 2, since `Reset()` arms nothing (`interpolatedvar.h:740-752`, B891 review 13 — it was 4 while a reset counted).
    /// </summary>
    [Test]
    public void LatestChange_AskedBackAcrossAReset_FindsTheChangeBeforeIt()
    {
        InterpolatedHistory history = new(1);
        history.Add(1, 1, [1f]);
        history.Add(2, 2, [2f]);
        history.Add(3, 3, [2f]);
        history.Reset(4, [2f]);
        history.Add(5, 5, [2f]);
        history.Add(6, 6, [2f]);
        history.Add(7, 7, [3f]);

        (history.LatestChange(7, 0, -1), history.LatestChange(2, 0, -1), history.LatestChange(5, 0, -1)).ShouldBe((7, 2, 2));
    }

    /// <summary>
    /// **A target between an entry before a reset and the reset's entries answers the reset's oldest, not the pair across
    /// it** (B880 review 12d, item 1 — entity 1148 on `tf2-2026-pub-pov-clean` at demo 4,554): entries at 8,544 and 8,608
    /// arrive at 4,506; a full packet at 4,553 recreates the entity, whose `ResetLatched` clears the history and adds three
    /// entries at 8,639 (`c_baseentity.cpp:2612-2617`, `interpolatedvar.h:740-751`). Target 8,632 is below all three, so
    /// `GetInterpolationInfo` finds none and answers the oldest walked, `older = newer` (`:877-882`): index 2, generation 2.
    /// Bracketing 8,608 with 8,639 would draw from an entry the engine deleted.
    /// </summary>
    [Test]
    public void Bracket_ATargetBetweenAnEntryAndALaterReset_HoldsTheResetsOldest()
    {
        InterpolatedHistory history = new(1);
        history.Add(8544, 4506, [1f]);
        history.Add(8608, 4506, [2f]);
        history.Reset(4553, [3f], 8639);

        (history.Bracket(8632, 4554), history.GenerationStartAt(4)).ShouldBe(
            (new Bracketing(2, 2, 2, NoMoreChanges: false), 2));
    }

    /// <summary>
    /// **A rewind walks back in several steps, each appending what it met** (B860 merge review 4): values 1, 2, 3, 3, 5,
    /// 5, 7, 8 at ticks 1 to 8. Asked at 8 (8), then 5 (5), then 2 (2) — two walks back — then between them at 4 (3), 6 (5)
    /// and 3 (3): every answer the latest change at or before the tick.
    /// </summary>
    [Test]
    public void LatestChange_RewoundInSeveralSteps_IsTheChangeAtOrBefore()
    {
        InterpolatedHistory history = new(1);
        float[] values = [1, 2, 3, 3, 5, 5, 7, 8];

        for (int tick = 1; tick <= 8; tick++)
        {
            history.Add(tick, tick, [values[tick - 1]]);
        }

        int[] asked = [8, 5, 2, 4, 6, 3];

        System.Linq.Enumerable.Select(asked, tick => history.LatestChange(tick, 0, -1)).ShouldBe([8, 5, 2, 3, 5, 3]);
    }

    /// <summary>
    /// **A call far past what the memo examined answers the same** (B860 review 24, Fable): values change at ticks 1, 5 and
    /// 1,500 over 2,000 entries. Asked at 10 (5), then at 2,000 (1,500, a second stretch), then back at 1,000 (5, a walk
    /// from 1,000 down to the first stretch) and at 1,600 (1,500).
    /// </summary>
    [Test]
    public void LatestChange_FarPastTheRun_AnswersTheSame()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 2000; tick++)
        {
            float value = 1f;

            if (tick >= 1500)
            {
                value = 3f;
            }
            else if (tick >= 5)
            {
                value = 2f;
            }

            history.Add(tick, tick, [value]);
        }

        int[] asked = [10, 2000, 1000, 1600];

        System.Linq.Enumerable.Select(asked, tick => history.LatestChange(tick, 0, -1)).ShouldBe([5, 1500, 5, 1500]);
    }

    /// <summary>
    /// **Far past a stretch with nothing changed in the gap, the stretch reaches the new tick** (B860 merge review 5): a
    /// value that changes at 5 and then rests to 2,000. Asked at 10 (5), at 2,000 (5 — the walk back finds no change after
    /// 10 and extends the stretch), then at 1,000 and 7 (5 each), then at 3 (the change before, 1).
    /// </summary>
    [Test]
    public void LatestChange_FarPastARestingRun_KeepsTheRun()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 2000; tick++)
        {
            history.Add(tick, tick, [tick >= 5 ? 2f : 1f]);
        }

        // Then back near the start and forward once more: 3 is 1, 2,000 is 5. Two changes held — 1 and 5 — however often
        // asked, so the walk from 2,000 stopped at the stretch below rather than walking on to 5 again (merge review 11).
        int[] asked = [10, 2000, 1000, 7, 3, 2000];

        int?[] answers = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(asked, tick => history.LatestChange(tick, 0, -1)));

        answers.ShouldBe([5, 5, 5, 5, 1, 5]);
        history.ChangesHeld(0, -1).ShouldBe(2);

        // Entries (index = tick - 1) examined: 9..4 for 10 (6), 1999..10 for 2,000, stopped by the stretch ending at 9
        // (1,990), 2..0 for 3 (3); the rest answer from the memo. 1,999 — a walk past the floor would make it 2,005.
        history.EntriesExamined.ShouldBe(1999L);
    }

    /// <summary>
    /// The engine compares a latch with the head by <c>memcmp</c> (<c>interpolatedvar.h:636</c>, and
    /// <c>COMPARE_HISTORY</c> at <c>:22-23</c>), so −0 after +0 is a change, a NaN after the same NaN is not, and a NaN
    /// after a NaN of other bits is — where float equality would answer the other way on the first and the last.
    /// </summary>
    [Test]
    public void LatestChange_NegativeZeroAfterZeroAndNaNAfterNaN_ComparesBits()
    {
        InterpolatedHistory history = new(1);
        history.Add(1, 1, [0f]);
        history.Add(2, 2, [-0f]);
        history.Add(3, 3, [float.NaN]);
        history.Add(4, 4, [float.NaN]);
        history.Add(5, 5, [System.BitConverter.Int32BitsToSingle(0x7FC00001)]);

        (history.LatestChange(2, 0, -1), history.LatestChange(4, 0, -1), history.LatestChange(5, 0, -1)).ShouldBe((2, 3, 5));
    }

    /// <summary>
    /// **A shorter entry is the same array with +0 after it** (B870): the engine's entries are all `m_nMaxCount` wide and an
    /// unsent slot is +0, so (0.5) then (0.5, 0) is no change — but a −0 in the padding is, since `memcmp` sees its bits.
    /// </summary>
    [Test]
    public void LatestChange_AShorterEntryPaddedWithZeros_IsTheSameAsTheLonger()
    {
        InterpolatedHistory history = new(3, storesPrefix: true);
        history.Add(1, 1, [0.5f]);
        history.Add(2, 2, [0.5f, 0f]);
        history.Add(3, 3, [0.5f, 0f, -0f]);

        (history.LatestChange(2, 0, -1), history.LatestChange(3, 0, -1)).ShouldBe((1, 3));
    }

    /// <summary>
    /// Stepping forward or back one entry at a time past a stretch costs no allocation: a step forward appends to the
    /// stretch below and a step back prepends to the one above (merge reviews 3-5 and review 24; B860 merge review 12). The
    /// list's own growth allocates now and then, so the least over a hundred steps is what must be zero.
    /// </summary>
    [Test]
    public void LatestChange_SteppedForwardThenBack_AllocatesNothingPerStep()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 4000; tick++)
        {
            history.Add(tick, tick, [tick]);
        }

        history.LatestChange(2000, 0, -1);
        long forward = LeastAllocated(history, 2001, 1, _ => true).Kind;
        long back = LeastAllocated(history, 1999, -1, _ => true).Kind;

        // And where most steps change nothing: values change every tenth tick. Each kind of step is timed on its own,
        // since a least over a mix is zero whenever one kind is: forward, the nine still steps that only extend and the
        // change steps that append; back, the steps that walk to the change below and prepend it (ticks ending in 9) and
        // the nine the memo answers.
        InterpolatedHistory resting = new(1);

        for (int tick = 1; tick <= 4000; tick++)
        {
            resting.Add(tick, tick, [tick / 10]);
        }

        resting.LatestChange(2000, 0, -1);
        (long Kind, long Others) restingForward = LeastAllocated(resting, 2001, 1, tick => tick % 10 == 0);
        (long Kind, long Others) restingBack = LeastAllocated(resting, 1999, -1, tick => tick % 10 == 9);
        long[] restingLeast = [restingForward.Kind, restingForward.Others, restingBack.Kind, restingBack.Others];

        // 2,000 and a hundred steps each way, every one a change: 201 held, one each. The resting one holds 2,000, ten
        // forward (2,010 to 2,100) and ten back (1,990 to 1,900): 21. A step that re-collected would hold more, and one
        // that recorded a non-change would answer 2,055 with itself.
        (forward, back, history.ChangesHeld(0, -1), resting.ChangesHeld(0, -1)).ShouldBe((0L, 0L, 201, 21));
        restingLeast.ShouldBe([0L, 0L, 0L, 0L]);
        (history.LatestChange(1950, 0, -1), history.LatestChange(2050, 0, -1), resting.LatestChange(1955, 0, -1),
            resting.LatestChange(2055, 0, -1)).ShouldBe((1950, 2050, 1950, 2050));
    }

    /// <summary>
    /// A larger stretch below absorbs one above that holds changes prepended by steps back, keeping them ascending.
    /// Values change every tenth tick. 40 to 69 forward holds 40, 50 and 60; 100 holds 100; 99 prepends 90 and 89 prepends
    /// 80 to it; 79 finds 70, appends it below, and the two touch — four changes against three, so the lower absorbs the
    /// upper, whose earlier changes must go in oldest first. Then 85 is 80, 95 is 90, 100 is 100, 72 is 70, 45 is 40;
    /// seven held.
    /// </summary>
    [Test]
    public void LatestChange_LargerStretchBelowAbsorbsStepsBack_AnswersInOrder()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 200; tick++)
        {
            history.Add(tick, tick, [tick / 10]);
        }

        int[] asked = [.. System.Linq.Enumerable.Range(40, 30), 100, 99, 89, 79];

        foreach (int tick in asked)
        {
            history.LatestChange(tick, 0, -1);
        }

        int?[] answers = [.. System.Linq.Enumerable.Select(new[] { 85, 95, 100, 72, 45 }, tick => history.LatestChange(tick, 0, -1))];

        answers.ShouldBe([80, 90, 100, 70, 40]);
        history.ChangesHeld(0, -1).ShouldBe(7);
    }

    /// <summary>
    /// Any order of calls answers what a plain scan does: 400 entries of values drawn from three, 600 asks in a seeded
    /// random order, each compared with the newest tick at or before it whose value differs from the tick before (or the
    /// first tick) — found by scanning, with no memo (B860 review 29, Sonnet).
    /// </summary>
    [Test]
    public void LatestChange_InARandomOrder_MatchesAScan()
    {
        System.Random random = new(860);
        InterpolatedHistory history = new(1);
        int[] values = new int[401];

        for (int tick = 1; tick <= 400; tick++)
        {
            values[tick] = random.Next(10) < 8 && tick > 1 ? values[tick - 1] : random.Next(3);
            history.Add(tick, tick, [values[tick]]);
        }

        int wrong = 0;

        for (int call = 0; call < 600; call++)
        {
            int tick = random.Next(1, 401);
            int scanned = tick;

            while (scanned > 1 && values[scanned] == values[scanned - 1])
            {
                scanned--;
            }

            wrong += history.LatestChange(tick, 0, -1) == scanned ? 0 : 1;
        }

        wrong.ShouldBe(0);
    }

    /// <summary>
    /// Settling compares entries as <c>COMPARE_HISTORY</c> does, a <c>memcmp</c> (<c>interpolatedvar.h:22-23</c>, used at
    /// <c>:867-869</c>): a pair of +0 and −0 is not settled, and a pair of +0 and +0 is.
    /// </summary>
    [Test]
    public void Bracket_PairOfZeroAndNegativeZero_IsNotSettled()
    {
        InterpolatedHistory signed = new(1);
        signed.Add(1, 1, [0f]);
        signed.Add(2, 2, [-0f]);
        InterpolatedHistory same = new(1);
        same.Add(1, 1, [0f]);
        same.Add(2, 2, [0f]);

        (signed.Bracket(1.5, 2).ShouldNotBeNull().NoMoreChanges, same.Bracket(1.5, 2).ShouldNotBeNull().NoMoreChanges)
            .ShouldBe((false, true));
    }

    /// <summary>
    /// A stretch filling the gap below a larger one joins into it from beneath, and the answers inside both keep naming
    /// the latest change. Values change every tenth tick. 100 to 200 stepped forward holds 11 changes; 75 to 85 holds 70
    /// and 80; 99 finds 90 and prepends it to the stretch above; 89 fills the gap, and the two-change stretch joins the
    /// larger one from beneath, newest first. 72 is 70, 82 is 80, 95 and 99 are 90, 105 is 100; 14 changes held.
    /// </summary>
    [Test]
    public void LatestChange_GapFilledBelowALargerStretch_JoinsAndAnswersBoth()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 200; tick++)
        {
            history.Add(tick, tick, [tick / 10]);
        }

        int[] asked = [.. System.Linq.Enumerable.Range(100, 101), .. System.Linq.Enumerable.Range(75, 11), 99, 89];

        foreach (int tick in asked)
        {
            history.LatestChange(tick, 0, -1);
        }

        int?[] answers = [.. System.Linq.Enumerable.Select(new[] { 72, 82, 95, 99, 105 }, tick => history.LatestChange(tick, 0, -1))];

        answers.ShouldBe([70, 80, 90, 90, 100]);
        history.ChangesHeld(0, -1).ShouldBe(14);
    }

    /// <summary>A hundred steps from <paramref name="from"/>: the least any step of each kind allocated.</summary>
    private static (long Kind, long Others) LeastAllocated(
        InterpolatedHistory history, int from, int step, System.Func<int, bool> kind)
    {
        long ofKind = long.MaxValue;
        long others = long.MaxValue;

        for (int i = 0, tick = from; i < 100; i++, tick += step)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            history.LatestChange(tick, 0, -1);
            long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

            if (kind(tick))
            {
                ofKind = System.Math.Min(ofKind, allocated);
            }
            else
            {
                others = System.Math.Min(others, allocated);
            }
        }

        return (ofKind, others);
    }

    /// <summary>
    /// **Far before a stretch, a second stretch serves it and the first is kept** (B860 review 26, merge reviews 8-10):
    /// values change at 1, 300, 1,500 and 1,900 over 2,000 entries. Asked at 2,000 (1,900; one stretch, one change), then at
    /// 800 (300; a second stretch, two changes in all), then at 1,600 (1,500) and 2,000 (1,900) again.
    /// </summary>
    [Test]
    public void LatestChange_FarBeforeAStretch_KeepsASecondStretch()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 2000; tick++)
        {
            float value = 1f;

            if (tick >= 1900)
            {
                value = 4f;
            }
            else if (tick >= 1500)
            {
                value = 3f;
            }
            else if (tick >= 300)
            {
                value = 2f;
            }

            history.Add(tick, tick, [value]);
        }

        int? atEnd = history.LatestChange(2000, 0, -1);
        int? farBack = history.LatestChange(800, 0, -1);
        int held = history.ChangesHeld(0, -1);
        int?[] after = [history.LatestChange(1600, 0, -1), history.LatestChange(2000, 0, -1)];

        (atEnd, farBack, held, after[0], after[1]).ShouldBe((1900, 300, 2, 1500, 1900));
    }

    /// <summary>
    /// **A throw leaves the memo as it was** (B860 merge reviews 7, 8 and 11). Six-wide entries at ticks 1 to 4 with (3, 3)
    /// changing at 1 and 3, then `SetMaxCount(1)` at 10 and one-wide entries after. Asked for (3, 3) at 4 the memo holds the
    /// change at 3 (one). Asked at 11, the walk back from 11 throws on its first entry — which cannot hold (3, 3) — twice;
    /// the memo still holds one.
    /// </summary>
    [Test]
    public void LatestChange_RetriedAfterAThrow_LeavesTheMemoAsItWas()
    {
        InterpolatedHistory history = new(6);
        history.Add(1, 1, [0f, 0f, 0f, 1f, 0f, 0f]);
        history.Add(2, 2, [0f, 0f, 0f, 1f, 0f, 0f]);
        history.Add(3, 3, [0f, 0f, 0f, 2f, 0f, 0f]);
        history.Add(4, 4, [0f, 0f, 0f, 2f, 0f, 0f]);
        history.SetMaxCount(1, 10, [0f]);
        history.Add(11, 11, [0f]);

        int? seeded = history.LatestChange(4, 3, 3);
        int heldBefore = history.ChangesHeld(3, 3);

        Should.Throw<System.ArgumentOutOfRangeException>(() => history.LatestChange(11, 3, 3));
        Should.Throw<System.ArgumentOutOfRangeException>(() => history.LatestChange(11, 3, 3));

        (seeded, heldBefore, history.ChangesHeld(3, 3)).ShouldBe((3, 1, 1));
    }

    /// <summary>
    /// **Far-apart asks keep a stretch each, and asking again examines nothing new** (B860 merge reviews 10 and 11): values
    /// change at 1, 1,000, 2,000, 3,000, 4,000 and 5,000 over 5,000 entries. Asked at 4,500 (4,000), 2,500 (2,000) and 500 (1):
    /// three stretches, one change each, 501 + 501 + 500 = 1,502 entries examined. Then at 4,500 again (4,000), still three
    /// and still 1,502.
    /// </summary>
    [Test]
    public void LatestChange_ThreeFarApartAsks_KeepAStretchEach()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 5000; tick++)
        {
            history.Add(tick, tick, [tick / 1000]);
        }

        int?[] answers = [history.LatestChange(4500, 0, -1), history.LatestChange(2500, 0, -1), history.LatestChange(500, 0, -1)];
        int heldAfterThree = history.ChangesHeld(0, -1);
        long examinedAfterThree = history.EntriesExamined;
        int? again = history.LatestChange(4500, 0, -1);

        (answers[0], answers[1], answers[2], heldAfterThree, examinedAfterThree, again, history.ChangesHeld(0, -1), history.EntriesExamined)
            .ShouldBe((4000, 2000, 1, 3, 1502L, 4000, 3, 1502L));
    }

    private static (float Older, float Newer) Pair(InterpolatedHistory history, double target, int arrivedBy)
    {
        Bracketing pair = history.Bracket(target, arrivedBy).ShouldNotBeNull();

        return (history.ValuesAt(pair.Older)[0], history.ValuesAt(pair.Newer)[0]);
    }

    /// <remarks>
    /// **A latch is compared with the head before it flushes anything** (B860 review 6, Sonnet): `NoteChanged` `memcmp`s the
    /// new value with `m_VarHistory[0]` and only then `AddToHead` drops the newer entries (`interpolatedvar.h:633-649`).
    /// 100 at changetime 10, then 200 stamped 12 arriving at 11, then 200 stamped 11 arriving at 12, which flushes the entry
    /// stamped 12 — but met it as the head, identical: no change. The latest change arrived at 11.
    /// </remarks>
    [Test]
    public void LatestChange_ALatchThatFlushesItsHead_ComparesWithItFirst()
    {
        InterpolatedHistory history = new(1);

        history.Add(10, 10, [100f]);
        history.Add(12, 11, [200f]);
        history.Add(11, 12, [200f]);

        history.LatestChange(12, 0, 1).ShouldBe(11);
    }

    /// <remarks>
    /// **A cut at 15 with a tail of 2** drops the twelve entries before 13 (entries 1..14 precede the cut; 14 − 2 = 12),
    /// and the pair bracketing 16.5 is the same two values.
    /// </remarks>
    [Test]
    public void DropReceivedBefore_CutAt15Tail2_KeepsTwoBeforeTheCutAndTheSameAnswers()
    {
        InterpolatedHistory history = Twenty();
        (float, float) before = Pair(history, 16.5, 17);

        history.DropReceivedBefore(15, 2);

        (history.Count, history.ChangeTimeAt(0)).ShouldBe((8, 13));
        Pair(history, 16.5, 17).ShouldBe(before);
    }

    /// <remarks>**The last entry is never dropped**, however late the cut: the value in force must stay.</remarks>
    [Test]
    public void DropReceivedBefore_CutPastTheEnd_KeepsTheLast()
    {
        InterpolatedHistory history = Twenty();

        history.DropReceivedBefore(100, 0);

        (history.Count, history.ChangeTimeAt(0), history.ValuesAt(0)[0]).ShouldBe((1, 20, 20f));
    }

    /// <remarks>
    /// **A cut at <c>int.MinValue</c> drops nothing** (B876 review 5, C2's "first loop keeps everything" cut): no entry is
    /// received before it. Read as <c>cut − 1</c> it wrapped to <c>int.MaxValue</c> and dropped all but the tail of 8 —
    /// the window answer that moved (X 36 for 26 at 45 in <c>Walk_BoundsRaisedMidRecordingThenLowered</c>).
    /// </remarks>
    [Test]
    public void DropReceivedBefore_CutAtIntMinValue_KeepsEveryEntry()
    {
        InterpolatedHistory history = Twenty();

        history.DropReceivedBefore(int.MinValue, 8);

        (history.Count, history.ChangeTimeAt(0)).ShouldBe((20, 1));
    }

    /// <remarks>
    /// **A trim gives back the capacity** (D217 step 4): a copy copies a list's whole backing array, so a history grown to
    /// 1,000 and cut to its last 2 must copy four int lists of 2 and two float lists of 2 (the values, and the changetimes —
    /// floats since B876 session 5g), not of 1,024 — and the empty list of reset starts (B891 review 13), a fifth int array
    /// of no elements. Plus what the trim carries for the dropped entries (B920): one int per component, the latest
    /// change dropped, and the values of the entry before the oldest kept, one float; and one float per component, the
    /// changetime that change is held at (B920 round 4): six int arrays of 9, four float arrays of 6.
    /// </remarks>
    [Test]
    public void DropReceivedBefore_AfterAThousand_CopiesOnlyWhatIsKept()
    {
        InterpolatedHistory history = new(1);

        for (int tick = 1; tick <= 1000; tick++)
        {
            history.Add(tick, tick, [tick]);
        }

        history.DropReceivedBefore(999, 0);
        System.Collections.Generic.Dictionary<System.Type, (long Objects, long Elements)> created = [];
        StateCopy.Of(history, new System.Collections.Generic.HashSet<object>(), prior: null, out _, created);

        (history.Count, created[typeof(int[])], created[typeof(float[])]).ShouldBe((2, (6L, 9L), (4L, 6L)));
    }

    /// <summary>
    /// **A settle scan starts at the first frame that can answer yes** (B920 round 1, item 2): asked from 43, no frame
    /// before it is asked. The key stays the change, 10: asked again from 20 with a later last frame, the cursor
    /// answers 45 and asks nothing.
    /// </summary>
    [Test]
    public void SettleFrame_AskedFromLaterThanTheChange_AsksNoEarlierFrame()
    {
        InterpolatedHistory history = Twenty();
        System.Collections.Generic.List<int> asked = [];
        System.Func<int, System.Collections.Generic.List<int>, bool> settles =
            static (frame, into) => { into.Add(frame); return frame == 45; };

        int? settled = history.SettleFrame("schedule", 0, -1, 10, 50, asked, settles, 43);
        (settled, asked[0], asked.Count).ShouldBe((45, 43, 3));

        history.SettleFrame("schedule", 0, -1, 10, 60, asked, settles, 20).ShouldBe(45);
        asked.Count.ShouldBe(3, "the cursor of key 10 answered");
    }
}
