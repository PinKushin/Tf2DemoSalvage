using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **A trim does not make the oldest entry it keeps a change** (B920). `NoteChanged` decides a change once, at the
/// latch, against the head it meets (`memcmp` with `m_VarHistory[0]`, `interpolatedvar.h:633-640`), and
/// `RemoveEntriesPreviousTo` only truncates (`:782-795`), so nothing re-asks an entry once older ones are gone.
/// </summary>
public sealed class TrimmedLatestChangeConformanceTests
{
    /// <summary>
    /// Entries at ticks 1 to 20 valued <c>min(tick, 10)</c>: the last change is 10. A trim at 15 keeping two before the
    /// cut keeps 13 on, all 10, and must still answer 10, not 13. A second trim at 18 carries the answer again. The
    /// held time is the untrimmed one too, 10, carried though its entry is gone (B920 round 4, item 3; before it, the
    /// oldest kept entry's, 16).
    /// </summary>
    [Test]
    public void LatestChange_AfterTrimsThatDropTheChange_AnswersTheDroppedChange()
    {
        InterpolatedHistory history = Restated(1);

        history.DropReceivedBefore(15, tail: 2);
        int? once = history.LatestChange(20, 0, -1);
        history.DropReceivedBefore(18, tail: 2);

        (once, history.LatestChange(20, 0, -1), history.LatestChangeTime(20, 0, -1)).ShouldBe((10, 10, 10));
    }

    /// <summary>
    /// **A held time a first trim left to the kept entries, a second trim drops** (B920 round 5, item 4): ticks 1 to 10
    /// valued <c>min(tick, 10)</c>, then a restatement every second tick from 20 whose changetime is 15 behind, the
    /// clock's step back, so the entry at 20 (changetime 5) flushes the change at 10. A trim at 22 keeping one entry
    /// drops the change and keeps 20: the held entry is a kept one. A trim at 30 drops 20 too, and the held time must
    /// still be its changetime, 5, as untrimmed, not the oldest kept entry's.
    /// </summary>
    [Test]
    public void LatestChangeTime_AfterASecondTrimDropsTheHeldEntry_AnswersAsUntrimmed()
    {
        InterpolatedHistory whole = SteppedBack();
        InterpolatedHistory trimmed = SteppedBack();

        trimmed.DropReceivedBefore(22, tail: 1);
        trimmed.DropReceivedBefore(30, tail: 1);

        (trimmed.LatestChange(40, 0, -1), trimmed.LatestChangeTime(40, 0, -1))
            .ShouldBe((whole.LatestChange(40, 0, -1), whole.LatestChangeTime(40, 0, -1)));
        whole.LatestChangeTime(40, 0, -1).ShouldBe(5, "the control: the change at 10 is flushed by the entry at 20");
        trimmed.ArrivalAt(0).Received.ShouldBe(28, "the instrument: the second trim dropped the entry at 20");

        static InterpolatedHistory SteppedBack()
        {
            InterpolatedHistory history = new(1);

            for (int tick = 1; tick <= 10; tick++)
            {
                history.Add(tick, tick, [tick]);
            }

            for (int tick = 20; tick <= 40; tick += 2)
            {
                history.Add(tick - 15, tick, [10]);
            }

            return history;
        }
    }

    /// <summary>
    /// **A question before the oldest kept arrival answers null** (B920 round 1, item 7): nothing had arrived by then
    /// in what the history holds. Unreachable from the timeline, which trims at a cut no later question precedes
    /// (`ScenePropTrack.TrimBefore`) and keeps a tail before it.
    /// </summary>
    [Test]
    public void LatestChange_BeforeTheOldestKeptArrival_IsNull()
    {
        InterpolatedHistory history = Restated(1);

        history.DropReceivedBefore(15, tail: 2);

        (history.LatestChange(12, 0, -1), history.LatestChange(13, 0, -1)).ShouldBe((null, 10));
    }

    /// <summary>
    /// **A reset the trims reach is no change, as untrimmed** (B920 round 1, items 3 and 4, corrected by the port onto
    /// B891 review 13): a `Reset` at 25 to the value already held, 10, is `ClearHistory` and three `AddToHead`s with no
    /// `NoteChanged` (<c>interpolatedvar.h:740-752</c>), so it leaves `m_bNeedsToInterpolate` as the change at 10 set it
    /// (<c>c_baseentity.cpp:2828-2829</c>). B920 had counted it, answering 25. Entries 26 to 30 restate it. Whether the trim
    /// drops the reset's entries (cut 28, tail 2), drops exactly to them (cut 26, tail 3), or a first trim at 15 came
    /// before, the answer is the untrimmed history's: the change at 10 (the control).
    /// </summary>
    /// <param name="trimFirst">Whether a trim at 15 runs before the reset.</param>
    /// <param name="cut">The second trim's cut.</param>
    /// <param name="tail">Its tail.</param>
    [TestCase(false, 28, 2)]
    [TestCase(true, 28, 2)]
    [TestCase(false, 26, 3)]
    [TestCase(true, 26, 3)]
    public void LatestChange_AfterATrimReachingAResetAtTheSameValue_AnswersAsUntrimmed(bool trimFirst, int cut, int tail)
    {
        InterpolatedHistory whole = Reset();
        InterpolatedHistory history = Restated(1);

        if (trimFirst)
        {
            history.DropReceivedBefore(15, tail: 2);
        }

        Restate(history);
        history.DropReceivedBefore(cut, tail);

        history.LatestChange(30, 0, -1).ShouldBe(whole.LatestChange(30, 0, -1));
        whole.LatestChange(30, 0, -1).ShouldBe(10, "the control: the reset re-armed nothing");

        static InterpolatedHistory Reset()
        {
            InterpolatedHistory untrimmed = Restated(1);
            Restate(untrimmed);

            return untrimmed;
        }

        static void Restate(InterpolatedHistory into)
        {
            into.Reset(25, [10]);

            for (int tick = 26; tick <= 30; tick++)
            {
                into.Add(tick, tick, [10]);
            }
        }
    }

    /// <summary>
    /// **A width change in the dropped span answers as untrimmed** (item 4, corrected by the port):
    /// <see cref="InterpolatedHistory.SetMaxCount"/> to two components is a `Reset`, which re-arms nothing, so each
    /// component of the new width answers what the untrimmed history does; the first component's is the change at 10.
    /// </summary>
    [Test]
    public void LatestChange_AfterATrimPastAWidthChange_AnswersAsUntrimmed()
    {
        InterpolatedHistory whole = Widened();
        InterpolatedHistory history = Widened();

        history.DropReceivedBefore(28, tail: 2);

        // Whole entries and the span both generations hold: a span only the wider one holds is a caller asking the wrong
        // history, which throws (`InterpolatedHistoryTests.LatestChange_AcrossAWidthChange_PassesTheReset`).
        (history.LatestChange(30, 0, 1), history.LatestChange(30, 0, -1))
            .ShouldBe((whole.LatestChange(30, 0, 1), whole.LatestChange(30, 0, -1)));
        whole.LatestChange(30, 0, 1).ShouldBe(10, "the control: the width change re-armed nothing");

        static InterpolatedHistory Widened()
        {
            InterpolatedHistory widened = Restated(1);
            widened.SetMaxCount(2, 25, [10, 0]);

            for (int tick = 26; tick <= 30; tick++)
            {
                widened.Add(tick, tick, [10, 0]);
            }

            return widened;
        }
    }

    /// <summary>
    /// **A trimmed track's settle scan starts at the oldest entry kept** (B920 round 2, item 1): the rest to 90
    /// trimmed at 45, its origin's target asked frame by frame to 125, asks the simulation history no frame before
    /// its oldest kept arrival, 28, where the change it scans from is 10. (28, not the tail's 30, since the B920 lead's
    /// review: the latch at 44 prunes below 44 − 8 − 3.33 = 32.67 and keeps 32 and two more, so the engine's list still
    /// held 28, and the trim keeps it.) Asked under another schedule than the
    /// track's, whose settle the trim carries (round 4), so the scan runs. The control: the untrimmed track's scans
    /// reach back to 10. A cost test, not engine
    /// conformance; it stays here because it runs this class's rest fixture against the same trim.
    /// </summary>
    [Test]
    public void SettleFrame_OnATrimmedTrack_AsksNoFrameBeforeTheOldestKeptArrival()
    {
        ScenePropTrack whole = Rested(90);
        ScenePropTrack trimmed = Rested(90);
        trimmed.TrimBefore(45);
        InterpolationSchedule other = InterpolationRiseConformanceTests.RiseAtFifty();

        for (int tick = 45; tick <= 125; tick++)
        {
            whole.TargetFor(whole.Simulation, tick, other, ScenePropTrack.OriginVariable);
            trimmed.TargetFor(trimmed.Simulation, tick, other, ScenePropTrack.OriginVariable);
        }

        (whole.Simulation.LowestSettleAsked, trimmed.Simulation.LowestSettleAsked)
            .ShouldBe((10, 28));
        trimmed.Simulation.ArrivalAt(0).Received.ShouldBe(28, "the oldest kept arrival");
    }

    /// <summary>
    /// The control: the same entries trimmed at 12 keep 10, which differed from 9 when it arrived — a change, as the
    /// untrimmed history says, so the oldest kept entry still answers when it IS one.
    /// </summary>
    [Test]
    public void LatestChange_AfterATrimThatKeepsTheChange_AnswersIt()
    {
        InterpolatedHistory history = Restated(1);

        history.DropReceivedBefore(12, tail: 2);

        history.LatestChange(20, 0, -1).ShouldBe(10);
    }

    /// <summary>
    /// **Per variable**: a second component changes at 14, after the cut's tail starts, so it answers 14 while the
    /// first, last changed at 10, answers 10; the whole entry answers the later of the two.
    /// </summary>
    /// <remarks>
    /// A second trim at 18 (item 6) drops 13 to 15: the first component changed in none of them and falls back to the
    /// first trim's carry, 10; the second changed at 14. A third component never changes after the first entry, so its
    /// change is that entry, the generation's start, 1, carried through both trims.
    /// </remarks>
    [Test]
    public void LatestChange_AfterATrimOfTwoComponents_AnswersEachItsOwn()
    {
        InterpolatedHistory history = Restated(2);

        history.DropReceivedBefore(15, tail: 2);

        (history.LatestChange(20, 0, 1), history.LatestChange(20, 1, 1), history.LatestChange(20, 0, -1))
            .ShouldBe((10, 14, 14));

        InterpolatedHistory three = Restated(3);
        three.DropReceivedBefore(15, tail: 2);
        three.DropReceivedBefore(18, tail: 2);

        (three.LatestChange(20, 0, 1), three.LatestChange(20, 1, 1), three.LatestChange(20, 2, 1))
            .ShouldBe((10, 14, 1));
    }

    /// <summary>
    /// **Nothing drawn differs** (B920, *measured*): an origin moving 0 to 10 over ticks 0 to 10 and restating 10 every
    /// second tick to <paramref name="lastRestated"/>, across the B860 rise at 50. Trimmed at <paramref name="cut"/>,
    /// every frame for 80 after the cut draws, wakes and lists as the untrimmed track does.
    /// </summary>
    /// <remarks>
    /// A measurement kept as a guard: for the first three cases the frame comparisons passed without the fix too
    /// (measured at the B920 fix), which is why the finding is internal. The one assert that reddens without it is the
    /// closing control, `LatestChange` at the cut. The cut-past-rise cases (70) are guards too (B920 round 2, item 3):
    /// `TargetFor`'s `changed &lt;= rise` reversed reddened none of them, since it changes both tracks alike.
    /// </remarks>
    /// <param name="cut">The trim's cut.</param>
    /// <param name="lastRestated">The last restating update.</param>
    [TestCase(45, 52)]
    [TestCase(45, 40)]
    [TestCase(30, 52)]
    [TestCase(70, 52)]
    [TestCase(70, 90)]
    public void AtAndMotion_ATrimmedTrackAfterARestatedRest_AnswerAsUntrimmed(int cut, int lastRestated)
    {
        AnswerAsUntrimmed(cut, () => Rested(lastRestated));
    }

    /// <summary>
    /// **A refused latch, trimmed** (B920 round 1, item 1): the same rest, with `ShouldInterpolate()` refusing every
    /// restating latch from 20 on, so the entity leaves the list once the change at 10 settles and nothing lists it
    /// again. A guard, like the rest cases: the `changed &lt;= rise` reversal reddened neither cut.
    /// </summary>
    /// <param name="cut">The trim's cut.</param>
    [TestCase(45)]
    [TestCase(70)]
    public void AtMotionAndList_ATrimmedTrackWithRefusedLatches_AnswerAsUntrimmed(int cut)
    {
        ScenePropTrack refused = Refused();
        (refused.OnTheListAt(46, refused.Interpolation), Rested(90).OnTheListAt(46, refused.Interpolation))
            .ShouldBe((false, true), "the control: the predicate refuses the latch at 46");

        AnswerAsUntrimmed(cut, Refused);

        static ScenePropTrack Refused()
        {
            ScenePropTrack track = Rested(90);
            track.ShouldInterpolateAt = (arrival, _) => arrival < 20;
            return track;
        }
    }

    /// <summary>
    /// **A variable that settled inside the dropped span keeps its settle frame** (B920 round 4, items 1 and 3): the
    /// rest restated to 100 with the delay rising at 90, trimmed at 45 and asked from 79, a delay after the cut, as
    /// `DemoTimeline.Trim` asks. Untrimmed, the origin's change at 10 settled long before the rise, so its target
    /// holds at the change's time, 10 (<c>interpolatedvar.h:835-839</c>). Trimmed with no carry, the oldest kept
    /// arrival is 30, so the scan found no settle and the target ran the pruned floor: 72 at tick 90. With the settle
    /// carried but not the held time, the held target was the oldest kept changetime, 30. Every drawn value is 10
    /// either way, so the assert is on the origin's target, tick by tick.
    /// </summary>
    [Test]
    public void AtMotionAndList_ATrackSettledInsideTheDroppedSpan_AnswerAsUntrimmed()
    {
        AnswerAsUntrimmed(45, () => Rested(100, rise: 90), from: 45 + 34);

        ScenePropTrack whole = Rested(100, rise: 90);
        ScenePropTrack trimmed = Rested(100, rise: 90);
        trimmed.TrimBefore(45);

        for (int tick = 45 + 34; tick <= 125; tick++)
        {
            trimmed.TargetFor(trimmed.Simulation, tick, trimmed.Interpolation, ScenePropTrack.OriginVariable)
                .ShouldBe(whole.TargetFor(whole.Simulation, tick, whole.Interpolation, ScenePropTrack.OriginVariable),
                    $"the origin's target at {tick}");
        }
    }

    /// <summary>
    /// **A trimmed track asked under the predicted schedule** (B926, B920 round 16, item 8): `DemoTimeline.ScheduleFor`
    /// samples an entity the recorder predicts under the one-tick schedule (`c_baseentity.cpp:5925-5928`), while the
    /// trim carries its pruned floors only under the track's own (`HeldFloorTime`, `IsOwn`). The origin moves every
    /// <paramref name="every"/> ticks with the packets <paramref name="lead"/> ticks ahead, and the clock slams twenty
    /// ticks back at 49, so the targets after it fall below everything the frames before the cut pruned.
    /// </summary>
    /// <remarks>
    /// **Why no carry is needed** (*arithmetic*, and this test): a frame prunes at most its delay plus
    /// `EXTRA_INTERPOLATION_HISTORY_STORED` behind its clock, 1 + 3.33 ticks under the predicted schedule, and the
    /// newest pruning frame's cut is the highest; the trim keeps <c>HistoryTail</c> (8) arrivals before the cut, at
    /// least 8 ticks, so the frames that decide the floor are still answerable. The track's own 100 ms schedule reaches
    /// 6.6 + 3.33 ticks back, past the tail, which is why its carry exists. With every floor carry off, the predicted
    /// target held in every case. The own schedule is the next test's (B927).
    /// </remarks>
    /// <param name="cut">The trim's cut.</param>
    /// <param name="every">Ticks between updates.</param>
    /// <param name="lead">Ticks the packets' server time leads the demo tick.</param>
    [TestCase(45, 1, 0)]
    [TestCase(45, 3, 0)]
    [TestCase(38, 1, 0)]
    [TestCase(38, 2, 0)]
    [TestCase(30, 1, 0)]
    [TestCase(45, 1, 9)]
    [TestCase(38, 2, 9)]
    public void TargetFor_ATrimmedTrackUnderThePredictedSchedule_AnswersAsUntrimmed(int cut, int every, int lead)
    {
        InterpolationSchedule predicted = InterpolationSchedule.Predicted(ScenePropTrack.Tf2TickInterval);
        ScenePropTrack whole = Slammed(every, lead, out _);
        ScenePropTrack trimmed = Slammed(every, lead, out _);
        trimmed.TrimBefore(cut);

        for (int tick = cut; tick <= cut + 80; tick++)
        {
            trimmed.TargetFor(trimmed.Simulation, tick, predicted, ScenePropTrack.OriginVariable)
                .ShouldBe(whole.TargetFor(whole.Simulation, tick, predicted, ScenePropTrack.OriginVariable),
                    $"the origin's target at {tick}");
        }
    }

    /// <summary>
    /// **A trimmed track under its own schedule after a clock slam** (B927, closed by the B920 port's part 2): the frames
    /// from the trim's cut to the slam prune the entries the trim dropped without reaching the oldest kept one, and the
    /// slam then aims below everything, so the target is the oldest entry the engine still holds. At (45, 1, 0) the trim
    /// carried a floor of 31, frame 48's cut (36.67) held 34, 35 and 36, all dropped, and the engine model holds 34 at 49:
    /// the trimmed track answered the carried 31 (`UnlessTrimmedBelow` judged the dropped entries against the threshold
    /// alone). The untrimmed 35 B927 first recorded was the fixture's: it set the clock after the appends, so each
    /// packet's `curtime` was its demo tick and frame 49's latch cut at 37.67 rather than the server's 29 less the delay.
    /// </summary>
    /// <param name="cut">The trim's cut.</param>
    /// <param name="every">Ticks between updates.</param>
    /// <param name="lead">Ticks the packets' server time leads the demo tick.</param>
    [TestCase(45, 1, 0)]
    [TestCase(45, 3, 0)]
    [TestCase(38, 1, 0)]
    [TestCase(38, 2, 0)]
    [TestCase(30, 1, 0)]
    [TestCase(45, 1, 9)]
    [TestCase(38, 2, 9)]
    public void TargetFor_ATrimmedTrackAfterAClockSlam_FloorsWhereTheEngineModelDoes(int cut, int every, int lead)
    {
        ScenePropTrack whole = Slammed(every, lead, out Dictionary<int, int> packets);
        ScenePropTrack trimmed = Slammed(every, lead, out _);
        trimmed.TrimBefore(cut);
        Dictionary<string, double?[]> oldest = [];
        string origin = EngineInterpolationModel.Compared[0];
        bool[] below = EngineInterpolationModel.Run(whole, packets, cut + 80, oldest: oldest)
            .Arms[EngineInterpolationModel.BelowKey(origin)];
        int aimedBelow = 0;

        for (int tick = cut; tick <= cut + 80; tick++)
        {
            // The control: where the engine model aims below every entry, the untrimmed target is its oldest one.
            if (below[tick])
            {
                aimedBelow++;
                ((double?)whole.TargetFor(whole.Simulation, tick, whole.Interpolation, ScenePropTrack.OriginVariable))
                    .ShouldBe(oldest[origin][tick], $"the engine model's oldest entry at {tick}");
            }

            trimmed.TargetFor(trimmed.Simulation, tick, trimmed.Interpolation, ScenePropTrack.OriginVariable)
                .ShouldBe(whole.TargetFor(whole.Simulation, tick, whole.Interpolation, ScenePropTrack.OriginVariable),
                    $"the origin's target at {tick}");
        }

        aimedBelow.ShouldBeGreaterThan(0, "frames the engine model aimed below every entry");
    }

    /// <summary>
    /// **A kept entry's packet clock survives the trim** (B920 lead's review, item 5): the packets lead the demo by 5
    /// until 49 and by none after, and a trim at 52 keeps the entries from 44 on (<c>HistoryTail</c>), whose latches the
    /// floor's cut reads on the packet's clock (round 14). Kept only from the value in force at the cut, the arrival at
    /// 45 read the client clock instead: 45 where its packet said 50. The control is the untrimmed track.
    /// </summary>
    [Test]
    public void PacketCurtime_AKeptArrivalBeforeTheCut_AnswersAsUntrimmed()
    {
        ScenePropTrack whole = Led();
        ScenePropTrack trimmed = Led();
        trimmed.TrimBefore(52);

        whole.PacketCurtime(45).ShouldBe(50, "the control");
        trimmed.Simulation.ArrivalAt(0).Received.ShouldBeLessThanOrEqualTo(45, "the arrival is kept");
        trimmed.PacketCurtime(45).ShouldBe(50);

        static ScenePropTrack Led()
        {
            ScenePropTrack track = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl");

            for (int tick = 0; tick <= 60; tick++)
            {
                track.Add(tick, new ScenePose { X = tick }, tick, tick, tick, tick, curtime: tick < 49 ? tick + 5 : tick);
            }

            return track;
        }
    }

    /// <summary>
    /// A barrel moving one unit a tick, updated every <paramref name="every"/> ticks with the packets
    /// <paramref name="lead"/> ticks ahead, on a clock that slams twenty ticks back at 49. Each packet's <c>curtime</c> is
    /// its server tick, as production records it, and the clock is set before the appends.
    /// </summary>
    private static ScenePropTrack Slammed(int every, int lead, out Dictionary<int, int> packets)
    {
        ScenePropTrack track = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl");
        ClientClock clock = new();
        track.Clock = clock;
        packets = [];

        for (int tick = 0; tick <= 120; tick += every)
        {
            int server = (tick < 49 ? tick : tick - 20) + lead;
            clock.Note(tick, server);
            packets[tick] = server;
            track.Add(tick, new ScenePose { X = tick }, tick, tick, tick, tick, curtime: server);
        }

        return track;
    }

    /// <summary>Every frame for 80 after the cut draws, wakes and lists as the untrimmed track does.</summary>
    /// <param name="cut">The trim's cut.</param>
    /// <param name="build">The track, built twice.</param>
    /// <param name="from">
    /// The first tick asked, the cut by default: `DemoTimeline.Trim` cuts a delay before the first tick it answers.
    /// </param>
    private static void AnswerAsUntrimmed(int cut, System.Func<ScenePropTrack> build, int? from = null)
    {
        ScenePropTrack whole = build();
        ScenePropTrack trimmed = build();
        trimmed.TrimBefore(cut);

        for (int tick = from ?? cut; tick <= cut + 80; tick++)
        {
            trimmed.Motion(tick, blend: true, trimmed.Interpolation)
                .ShouldBe(whole.Motion(tick, blend: true, whole.Interpolation), $"motion at {tick}");
            trimmed.At(tick)!.Value.X.ShouldBe(whole.At(tick)!.Value.X, $"at {tick}");
            trimmed.OnTheListAt(tick, trimmed.Interpolation)
                .ShouldBe(whole.OnTheListAt(tick, whole.Interpolation), $"listed at {tick}");
        }

        trimmed.Simulation.LatestChange(cut, 0, 3).ShouldBe(10, "the instrument's control: the change is dropped");
    }

    /// <summary>
    /// Ticks 1 to 20, the first component <c>min(tick, 10)</c>, the second (if any) <c>min(tick, 14)</c>, the third (if
    /// any) 7.
    /// </summary>
    private static InterpolatedHistory Restated(int width)
    {
        InterpolatedHistory history = new(width);

        for (int tick = 1; tick <= 20; tick++)
        {
            float[] all = [System.Math.Min(tick, 10), System.Math.Min(tick, 14), 7];
            history.Add(tick, tick, new System.ReadOnlySpan<float>(all, 0, width));
        }

        return history;
    }

    private static ScenePropTrack Rested(int lastRestated, int rise = 50)
    {
        ScenePropTrack track = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAt(rise),
        };

        for (int tick = 0; tick <= 10; tick++)
        {
            track.Add(tick, new ScenePose { X = tick });
        }

        for (int tick = 20; tick <= lastRestated; tick += 2)
        {
            track.Add(tick, new ScenePose { X = 10 });
        }

        return track;
    }
}
