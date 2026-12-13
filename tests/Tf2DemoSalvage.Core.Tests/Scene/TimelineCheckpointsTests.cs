using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A demo walked into trimmed checkpoints must answer every question at every tick, through a window resumed from the
/// nearest checkpoint, exactly as the whole timeline does — in a scrubber's order, back and then forward (D217 step 3).
/// </summary>
public sealed class TimelineCheckpointsTests
{
    private const int Every = 2;

    private const int Lookback = 16;

    private static IEnumerable<TestCaseData> Demos()
    {
        yield return new TestCaseData(SyntheticPlayer.DemoOverTicks(0.015f, (10, 0f, 0f), (11, 4f, 0f), (12, 8f, 2f), (14, 16f, 4f), (20, 30f, 4f), (24, 31f, 9f)))
            .SetArgDisplayNames("a player moving");
        yield return new TestCaseData(SyntheticPlayer.DemoOfALateTeam(0.015f, (10, null), (12, SceneTeams.Blu), (14, SceneTeams.Red)))
            .SetArgDisplayNames("a team stated late");
        yield return new TestCaseData(SyntheticRocket.DemoOverTicks(0.015f, ownerModel: SyntheticRocket.Model, [(20, 0f, 0f, 0f), (21, 10f, 0f, 0f), (22, 20f, 5f, 0f), (24, 40f, 5f, 2f)]))
            .SetArgDisplayNames("a rocket and its owner's track");
        yield return new TestCaseData(SyntheticPlayer.DemoOfScenes(
                (10, 1, null, 4), (12, 1, 2, 5), (12, 1, 2, 6), (14, null, 2, 6), (16, null, null, 6), (18, 3, null, 6), (20, null, null, 6)))
            .SetArgDisplayNames("scenes and soundscapes");
        yield return new TestCaseData(LongWalk()).SetArgDisplayNames("a long walk");
    }

    /// <summary>
    /// **The refusal, through a window** (B876 item 3; `c_baseentity.cpp:2832-2835`): 0.2 at 10, 0.6 latched at 40 on an
    /// update stating `EF_NODRAW`, shown again at 43 restating 40's simulation and animation times, so nothing lists it and the
    /// live 0.6 draws at 45. The control latches 0.6 visible and is still blending (0.56). The window resumes from the
    /// checkpoint at 43 with one tick of track history, so its trim carries 40's arm, and `Builder.Trim` must have bound
    /// the real gate to carry it unlisted (*sabotaged*: without the binding the window drew 0.56 where the whole drew 0.6).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Window_APoseLatchedWhileHidden_DrawsWhatTheWholeTimelineDraws(bool hidden)
    {
        byte[] demo = PoseLatchedWhile(hidden);
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback, trackLookbackTicks: 1)!;
        List<SceneProp> drawn = [];

        whole.PropsAt(45, drawn);
        float expected = drawn.ShouldHaveSingleItem().Pose.PoseParameters[0];
        drawn.Clear();
        checkpoints.Window(45, 46).PropsAt(45, drawn);
        (expected.CompareTo(0.6f) == 0).ShouldBe(hidden, $"whole drew {expected}");
        drawn.ShouldHaveSingleItem().Pose.PoseParameters[0].ShouldBe(expected);
    }

    /// <summary>
    /// **A player's listings through a window** (B891 round 21, Sonnet, Fable): `Builder.Trim` binds player tracks to
    /// `C_BasePlayer::ShouldInterpolate` too, the local player read from the recorder's slot. The player moves 0 to
    /// 100 at 40 under `EF_NODRAW`, shown again at 43. The whole timeline lists a hidden player not the recorder at no
    /// frame from 43 to 45, and the visible control and the hidden recorder at 42 to 44; the window, resuming with one
    /// tick of track history, must answer the same. *Sabotaged*: the trim's local clause asked of another slot reddens
    /// the recorder case. Checkpoints sit on packet ticks (40, 43, 60, 90), so the window resumes from 43 and cuts at
    /// 42: its newest listing at the cut is 40's hidden arrival, and the trim carries that answer. Leaving players out
    /// of the carry stays green: the trim keeps the pose before the arrival, which is what his own state reads. Where
    /// the carry is needed is his move children's state (`Window_AHiddenPlayerListedThroughAChildTheTrimDrops_…`).
    /// </summary>
    /// <param name="hidden">Whether the update at 40 states `EF_NODRAW`.</param>
    /// <param name="recorder">Whether the player is the recorder.</param>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void Window_APlayerLatchedWhileHidden_ListsAsTheWholeTimeline(bool hidden, bool recorder)
    {
        byte[] demo = SyntheticPlayer.DemoOfEffectsOverTicks(
            0.015f,
            recorder,
            (10, 0f, 0),
            (40, 100f, hidden ? 0x020 : 0),
            (43, 100f, 0),
            (60, 100f, 0),
            (90, 100f, 0));
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints =
            DemoTimeline.Checkpoints.Walk(demo, Every, Lookback, trackLookbackTicks: 1)!;
        ScenePropTrack wholeTrack = whole.PlayerTracks.ShouldHaveSingleItem();
        ScenePropTrack windowTrack = checkpoints.Window(45, 46).PlayerTracks.ShouldHaveSingleItem();

        int?[] expected = hidden && !recorder ? [null, null, null] : [42, 43, 44];

        foreach ((int tick, int? listed) in new[] { 43, 44, 45 }.Zip(expected))
        {
            wholeTrack.LastEntityListedFrameBefore(tick, ScheduleAt(wholeTrack, tick))
                .ShouldBe(listed, $"whole at {tick}");
            windowTrack.LastEntityListedFrameBefore(tick, ScheduleAt(windowTrack, tick)).ShouldBe(listed, $"at {tick}");
        }
    }

    /// <summary>
    /// **A player re-entering the PVS at the cut** (B891, Gemini, round 23): he leaves at 40 and re-enters at 41, so
    /// 41's arrival latches while still dormant (`DemoTimeline.AtTheLatch` reads the pose before it, taking the
    /// re-entry's `SetDormant( false )`, `c_baseentity.cpp:2082-2087`, to run after the latch; that order is the
    /// closed engine's) and a player not the recorder is not listed; the recorder is, his override answering first
    /// (`c_baseplayer.cpp:1426-1430`). When dormant, the leave at 40 is sent bare, without its X.
    /// Checkpoints sit on packet ticks, so the packet at 42 puts one there: it holds state through 41 and cuts at 41,
    /// keeping 40's pose and dropping 10 and 20 (the instrument). The window must answer as the whole timeline, which
    /// is pinned: no frame for him, since 42's update moves nothing and so latches nothing (`PostDataUpdate` latches
    /// only on a simulation or animation-time change, `c_baseentity.cpp:2570-2591`, and the fixture sends no
    /// animation time), and 41 to 43 for the control and the recorder.
    /// A regression pin, not a test of the carry: leaving players out of `CarryListingAt` still passes.
    /// </summary>
    /// <param name="dormant">Whether he leaves the PVS at 40.</param>
    /// <param name="slot">The recorder's slot: 0 makes him the recorder.</param>
    [TestCase(true, (byte)5)]
    [TestCase(false, (byte)5)]
    [TestCase(true, (byte)0)]
    public void Window_APlayerReenteringAtTheCut_ListsAsTheWholeTimeline(bool dormant, byte slot)
    {
        byte[] demo = SyntheticPlayer.DemoOfGestures(
            0.015f,
            SceneTeams.Red,
            SyntheticPlayer.ScoutClass,
            rules: null,
            alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(10, 0f, PlayerActivityState.OnGround) { RecorderSlot = slot, X = 0f },
            new SyntheticPlayer.GestureSnapshot(20, 0f, PlayerActivityState.OnGround) { X = 0f },
            new SyntheticPlayer.GestureSnapshot(40, 0f, PlayerActivityState.OnGround) { X = 100f, Dormant = dormant },
            new SyntheticPlayer.GestureSnapshot(41, 0f, PlayerActivityState.OnGround) { X = 110f },
            new SyntheticPlayer.GestureSnapshot(42, 0f, PlayerActivityState.OnGround) { X = 110f },
            new SyntheticPlayer.GestureSnapshot(60, 0f, PlayerActivityState.OnGround) { X = 110f },
            new SyntheticPlayer.GestureSnapshot(90, 0f, PlayerActivityState.OnGround) { X = 110f });
        ScenePropTrack wholeTrack = DemoTimeline.Build(demo).PlayerTracks.ShouldHaveSingleItem();
        ScenePropTrack windowTrack = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback, trackLookbackTicks: 1)!
            .Window(42, 43).PlayerTracks.ShouldHaveSingleItem();
        windowTrack.Keyframes[0].Tick.ShouldBe(40, "the instrument: the cut at 41 keeps 40 and drops 10 and 20");

        int?[] expected = dormant && slot != 0 ? [null, null, null] : [41, 42, 43];

        foreach ((int tick, int? listed) in new[] { 42, 43, 44 }.Zip(expected))
        {
            wholeTrack.LastEntityListedFrameBefore(tick, ScheduleAt(wholeTrack, tick))
                .ShouldBe(listed, $"whole at {tick}");
            windowTrack.LastEntityListedFrameBefore(tick, ScheduleAt(windowTrack, tick)).ShouldBe(listed, $"at {tick}");
        }
    }

    /// <summary>
    /// **A hidden player listed through his move child, whose state the trim drops** (B891 round 24, Sonnet, Fable,
    /// GLM): a hidden player's `ShouldInterpolate` walks his move children (`c_baseentity.cpp:3042-3049`), asked when
    /// his update latches (`OnLatchInterpolatedVariables`, `:2832-2835`), so his arrival at 40 is listed when the prop
    /// hanging from him (a weapon or wearable in a match) is visible at 40. The child is then hidden and sent every
    /// tick from 41 to 45. Checkpoints sit on packet ticks (40, 42, 44, 60, 90), so the window resumes from 44 and
    /// cuts at 43, having lost the child's state at 40 (the instrument); it decodes the child's 44 and 45 itself. The
    /// whole timeline lists 44 to 47 for the player, recorder or not, from 40's listing; the control child is hidden
    /// at 40 and through 45, so nothing lists him there or at any frame until 60.
    /// *Sabotaged*: leaving players out of `CarryListingAt` makes the window answer null for 44 at 45.
    /// </summary>
    /// <param name="slot">The recorder's slot: 0 makes the player the recorder.</param>
    /// <param name="childHidden">Whether the child is hidden at 40 too.</param>
    [TestCase((byte)4, false)]
    [TestCase((byte)4, true)]
    [TestCase((byte)0, false)]
    public void Window_AHiddenPlayerListedThroughAChildTheTrimDrops_ListsAsTheWholeTimeline(byte slot, bool childHidden)
    {
        byte[] demo = SyntheticPlayerWithChild.Demo(
            slot,
            [(10, 0f, true), (40, 100f, true), (60, 110f, true), (90, 110f, true)],
            [(10, 0f, childHidden), (40, 100f, childHidden), (41, 101f, true), (42, 102f, true), (43, 103f, true),
                (44, 104f, true), (45, 105f, true), (60, 110f, false), (90, 110f, false)]);
        ScenePropTrack wholeTrack = DemoTimeline.Build(demo).PlayerTracks.ShouldHaveSingleItem();
        DemoTimeline window =
            DemoTimeline.Checkpoints.Walk(demo, Every, Lookback, trackLookbackTicks: 1)!.Window(47, 48);
        ScenePropTrack windowTrack = window.PlayerTracks.ShouldHaveSingleItem();
        window.Props.ShouldHaveSingleItem().Keyframes[0].Tick
            .ShouldBeGreaterThan(40, "the instrument: the trim dropped the child's state at 40");

        int?[] expected = childHidden ? [null, null, null, null] : [44, 45, 46, 47];

        foreach ((int tick, int? listed) in new[] { 45, 46, 47, 48 }.Zip(expected))
        {
            wholeTrack.LastEntityListedFrameBefore(tick, ScheduleAt(wholeTrack, tick))
                .ShouldBe(listed, $"whole at {tick}");
            windowTrack.LastEntityListedFrameBefore(tick, ScheduleAt(windowTrack, tick)).ShouldBe(listed, $"at {tick}");
        }
    }

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, int tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

    private static byte[] PoseLatchedWhile(bool hidden) => SyntheticAnimatingProp.EffectsDemo(
        ["", "models/buildables/sentry1.mdl"],
        [0, hidden ? 0x020 : 0, 0, 0, 0],
        [null, null, 40, 40, 40],
        (10, 1, [0.2f, 0f], null, null),
        (40, 1, [0.6f, 0f], null, null),
        (43, 1, [0.6f, 0f], null, null),
        (60, 1, [0.6f, 0f], null, null),
        (90, 1, [0.6f, 0f], null, null));

    /// <remarks>**The equivalence**: every quarter tick, latest first then earliest first, over something.</remarks>
    [TestCaseSource(nameof(Demos))]
    public void Window_AtEveryTickBackThenForward_AnswersAsTheWholeTimeline(byte[] demo)
    {
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback)!;
        checkpoints.Ticks.Count().ShouldBeGreaterThan(2);

        List<double> ticks = [.. Enumerable.Range(0, ((whole.LastTick - whole.FirstTick) * 4) + 1).Select(step => whole.FirstTick + (step / 4d))];
        long values = 0;

        foreach (double tick in ticks.AsEnumerable().Reverse().Concat(ticks))
        {
            DemoTimeline window = checkpoints.Window((int)tick, (int)tick + 1);
            List<(string Question, object? Answer)> expected = TimelineAnswers.At(whole, tick);
            List<(string Question, object? Answer)> actual = TimelineAnswers.At(window, tick);

            for (int index = 0; index < expected.Count; index++)
            {
                (string hash, long count) = TimelineFingerprint.OfAnswer(expected[index].Answer);
                values += count;
                TimelineFingerprint.OfAnswer(actual[index].Answer).Hash.ShouldBe(hash, $"{expected[index].Question} at {tick}");
            }
        }

        values.ShouldBeGreaterThan(ticks.Count * 20);
    }

    /// <remarks>
    /// **The direct control** (D217 step 4): two windows built from each checkpoint leave every value it holds — its
    /// shared frozen property bags included — as it was. Answers alone can agree while a checkpoint is being written.
    /// </remarks>
    [Test]
    public void WindowsWriteTheirCheckpoint_EveryCheckpointOfALongWalk_IsFalse()
    {
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(LongWalk(), Every, Lookback)!;
        int count = checkpoints.Ticks.Count();
        count.ShouldBeGreaterThan(2);

        Enumerable.Range(0, count).Where(checkpoints.WindowsWriteTheirCheckpoint).ShouldBeEmpty();
    }

    /// <remarks>
    /// **The owner census has its control** (D217 step 4): owners counted alone can only double-count what they share,
    /// so every type's elements summed over owners reach the whole resume's; a shortfall is an owner the census skipped.
    /// </remarks>
    [Test]
    public void ResumeCensusByOwner_EveryType_ReachesTheWholeResume()
    {
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(LongWalk(), Every, Lookback)!;
        int middle = checkpoints.Ticks.Count() / 2;
        Dictionary<Type, (long Objects, long Elements)> whole = checkpoints.ResumeCensus(middle);
        Dictionary<Type, long> byOwners = checkpoints.ResumeCensusByOwner(middle)
            .GroupBy(row => row.Type).ToDictionary(group => group.Key, group => group.Sum(row => row.Elements));

        whole.Count.ShouldBeGreaterThan(5);
        whole.Where(entry => byOwners.GetValueOrDefault(entry.Key) < entry.Value.Elements).Select(entry => entry.Key.Name).ShouldBeEmpty();
    }

    /// <remarks>
    /// **Eight windows of one span, released together**: built at the same moment from one checkpoint (the prefetch's
    /// case, where frozen bags' read caches are shared), every one answers as the whole timeline does and the checkpoint
    /// is left unchanged.
    /// </remarks>
    [Test]
    public void Window_EightReleasedTogetherFromOneCheckpoint_AllAnswerAsTheWholeAndLeaveItUnchanged()
    {
        byte[] demo = LongWalk();
        DemoTimeline whole = DemoTimeline.Build(demo);
        TimelineWindows walk = TimelineWindows.Walk(demo, Every, new WindowSettings()).ShouldNotBeNull();
        int start = walk.Ticks[2];
        int through = walk.Ticks[3] - 1;
        DemoTimeline[] windows = new DemoTimeline[8];
        using System.Threading.Barrier together = new(windows.Length);

        System.Threading.Tasks.Task.WaitAll(
        [
            .. Enumerable.Range(0, windows.Length).Select(index => System.Threading.Tasks.Task.Factory.StartNew(
                () =>
                {
                    together.SignalAndWait();
                    windows[index] = walk.Window(start, through);
                },
                System.Threading.CancellationToken.None,
                System.Threading.Tasks.TaskCreationOptions.LongRunning,
                System.Threading.Tasks.TaskScheduler.Default)),
        ]);

        windows.Select(window => WindowEquivalence.Compare(whole, window, through - 0.5).Differing.Count).ShouldAllBe(count => count == 0);
        walk.WindowsLeaveCheckpointUnchanged(2).ShouldBeTrue();
    }

    /// <remarks>
    /// **The comparison made a question at a time is the one made at once, and it can fail**: a window asked about a tick
    /// far outside its span differs from the whole timeline, stepped one question per call through every question and
    /// then done, the same questions both ways; the window asked inside its span does not differ.
    /// </remarks>
    [Test]
    public void Step_AWindowAskedOutsideItsSpan_DiffersAsTheOneShotCompareDoes()
    {
        byte[] demo = LongWalk();
        DemoTimeline whole = DemoTimeline.Build(demo);
        TimelineWindows walk = TimelineWindows.Walk(demo, Every, new WindowSettings()).ShouldNotBeNull();
        DemoTimeline early = walk.Window(walk.Ticks[1], walk.Ticks[2] - 1);
        double late = whole.LastTick - 0.5;

        WindowEquivalence stepped = WindowEquivalence.Start(whole, early, late);
        int steps = 0;

        while (!stepped.Step())
        {
            steps++;
        }

        stepped.Differing.ShouldNotBeEmpty();
        stepped.Differing.ShouldBe(WindowEquivalence.Compare(whole, early, late).Differing);
        (steps, stepped.Done).ShouldBe((26, true));
        WindowEquivalence.Compare(whole, early, walk.Ticks[1] + 0.5).Differing.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A window cancelled mid-decode stops at the next command, throws, and is never handed out**: the token set as the
    /// third command is reached, no fourth is decoded.
    /// </remarks>
    [Test]
    public void Window_CancelledAtTheThirdCommand_DecodesNoFourthAndThrows()
    {
        TimelineWindows walk = TimelineWindows.Walk(LongWalk(), Every, new WindowSettings()).ShouldNotBeNull();
        using System.Threading.CancellationTokenSource cancel = new();
        int reached = 0;

        Should.Throw<OperationCanceledException>(() => walk.Window(
            walk.Ticks[1],
            int.MaxValue - 1,
            () =>
            {
                if (++reached == 3)
                {
                    cancel.Cancel();
                }
            },
            cancel.Token));

        reached.ShouldBe(3);
    }

    /// <remarks>**A walk cancelled before it starts stops at its first packet and throws** — what Dispose relies on.</remarks>
    [Test]
    public void Walk_Cancelled_StopsAndThrows()
    {
        using System.Threading.CancellationTokenSource cancel = new();
        cancel.Cancel();

        Should.Throw<OperationCanceledException>(() => TimelineWindows.Walk(LongWalk(), Every, new WindowSettings(), cancel: cancel.Token));
    }

    /// <summary>A player moving every other tick for 60 ticks: more history than a checkpoint keeps, so the trim bites.</summary>
    private static byte[] LongWalk() =>
        SyntheticPlayer.DemoOverTicks(0.015f, [.. Enumerable.Range(0, 30).Select(step => (10 + (step * 2), step * 3f, (step % 5) * 1.5f))]);

    /// <remarks>
    /// **The control is that the trim bites**: the long walk's tracks hold fewer keyframes in a late window than in the
    /// whole timeline, and every answer still agrees.
    /// </remarks>
    [Test]
    public void Window_LongWalkLate_HoldsLessAndAnswersAsTheWholeTimeline()
    {
        byte[] demo = LongWalk();
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, lookbackTicks: 4)!;
        int late = whole.LastTick - 3;
        DemoTimeline window = checkpoints.Window(late, late + 1);

        window.PlayerTracks.Sum(track => track.HeldKeyframeCount)
            .ShouldBeLessThan(whole.PlayerTracks.Sum(track => track.HeldKeyframeCount));

        foreach (double tick in new[] { late, late + 0.5, late + 1 })
        {
            TimelineFingerprint.OfAnswer(TimelineAnswers.At(window, tick)).Hash
                .ShouldBe(TimelineFingerprint.OfAnswer(TimelineAnswers.At(whole, tick)).Hash, $"at {tick}");
        }
    }

    /// <summary>
    /// **A window carries the stop tick, the whole file's** (B937 review 4, Fable, Sonnet): it is the transport's end. What
    /// this pins is that a window's `Finish` carries it at all; which end facts it comes from cannot show here, since every
    /// builder holds the whole file's commands (review 5, Fable). The control: the window's own frames end long before it.
    /// </summary>
    [Test]
    public void Window_EarlyInALongWalk_ReportsTheWholeFilesStopTick()
    {
        byte[] demo = LongWalk();
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, Every, lookbackTicks: 4)!.Window(20, 21);

        window.LastTick.ShouldBeLessThan(whole.LastTick, "the control: the window ends early");
        whole.StopTick.ShouldBe(68);
        window.StopTick.ShouldBe(whole.StopTick);
    }

    /// <summary>A demo with no `dem_datatables` decodes nothing, but the demo player still reads it to `dem_stop` (B937 review 4).</summary>
    [Test]
    public void Build_ADemoWithoutDataTables_StillReportsItsStopTick()
    {
        byte[] demo = DemoWriter.Write(
            DemoHeader.Parse(LongWalk().AsSpan(0, DemoHeader.SizeBytes)),
            [
                new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
                new DemoCommand(DemoCommandType.ConsoleCmd, 40, "echo\0"u8.ToArray()),
                new DemoCommand(DemoCommandType.Stop, 40, ReadOnlyMemory<byte>.Empty),
            ]);

        DemoTimeline timeline = DemoTimeline.Build(demo);

        timeline.LastTick.ShouldBe(0, "the control: nothing decoded");
        timeline.StopTick.ShouldBe(40);
    }

    /// <remarks>
    /// **Frames are kept at the event ticks the HUD feed reaches back to, and only there** (review findings 1, 1b):
    /// `HudEventFeed.Resolve` asks for the players and rules at each replayed event's own tick, so the frame in force at
    /// a death 30-odd ticks back must survive a track reach of 2 — and the frames between it and the track cut need not.
    /// </remarks>
    [Test]
    public void Window_AnEventInsideTheFeedSpan_KeepsItsFrameAndNotTheOthers()
    {
        byte[] demo = LongWalkWithADeathAt(30);
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, lookbackTicks: 40, trackLookbackTicks: 2)!;
        int late = whole.LastTick - 3;
        DemoTimeline window = checkpoints.Window(late, late + 1);

        window.GameEvents.ShouldContain(fired => fired.Tick == 30, "the control: the death is inside the feed span");
        whole.PlayersAt(30).ShouldNotBeEmpty("the control: someone is there to compare");
        TimelineFingerprint.OfAnswer(window.PlayersAt(30)).Hash.ShouldBe(TimelineFingerprint.OfAnswer(whole.PlayersAt(30)).Hash);
        window.Frames.Count(frame => frame.Tick < late - 4).ShouldBeLessThanOrEqualTo(2, "only the event's frame and the one in force at the track cut");
    }

    /// <remarks>
    /// **A player is sampled from the occupant of his slot AT the tick** (review item 4): slot 1 is one player from 10 to
    /// 30 and another from 40 to 60. At 20.5 the drawn position is the first occupant's interpolated one — not the frame's
    /// raw position, which is what a lookup of the slot's LAST occupant (not alive at 20.5) falls back to. A window,
    /// which has not yet decoded the second occupant, would otherwise disagree with the whole build here.
    /// </remarks>
    [Test]
    public void PlayersAt_InAReusedSlotBeforeItsLastOccupant_SamplesTheOccupantThen()
    {
        DemoTimeline whole = DemoTimeline.Build(SyntheticPlayer.DemoOfAReusedSlot(
            0.015f,
            [
                .. Enumerable.Range(10, 21).Select(tick => (tick, tick * 4f, 1)),
                .. Enumerable.Range(40, 21).Select(tick => (tick, -tick * 4f, 2)),
            ]));
        ScenePose expected = whole.TrackFor(1, 20.5).ShouldNotBeNull("the control: an occupant is alive at 20.5").At(20.5).ShouldNotBeNull();
        whole.PlayerTracks.Count(track => track.EntityIndex == 1).ShouldBe(2, "the control: the slot was reused");

        List<ScenePlayer> players = [];
        whole.PlayersAt(20.5, players);

        players.ShouldHaveSingleItem().X.ShouldBe(expected.X);
        expected.X.ShouldNotBe(whole.PlayersAt(20).Single().X, "the control: interpolated is not the frame's own");
    }

    /// <remarks>
    /// **A scene run that stopped before the cut is trimmed** (review item 2): it covers no tick a window answers. Late in
    /// the scenes demo, with a reach of 2, the window holds fewer runs than the whole build and still answers alike.
    /// </remarks>
    [Test]
    public void Window_LateInTheScenesDemo_HoldsOnlyTheRunsStillLive()
    {
        byte[] demo = SyntheticPlayer.DemoOfScenes(
            (10, 1, null, 4), (12, 1, 2, 5), (12, 1, 2, 6), (14, null, 2, 6), (16, null, null, 6), (18, 3, null, 6), (20, null, null, 6),
            (22, null, null, 6), (24, null, null, 6));
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, Every, lookbackTicks: 2)!.Window(23, 24);

        whole.Scenes.Count(run => run.StoppedTick < 20).ShouldBeGreaterThan(0, "the control: runs stopped well before the window");
        window.Scenes.Count.ShouldBeLessThan(whole.Scenes.Count);
        TimelineFingerprint.OfAnswer(TimelineAnswers.At(window, 23)).Hash.ShouldBe(TimelineFingerprint.OfAnswer(TimelineAnswers.At(whole, 23)).Hash);
    }

    /// <remarks>
    /// **The comparison asks about the events the GIVEN settings' HUD pre-roll hears** (D275, `WindowReach.HudTicks`): at
    /// tick 420 a death at 30 is inside the default 12 s span (800 ticks) and outside the span of 0.1 s feeds, where the
    /// freeze cam's 5.65 s is the longest effect (377 ticks). Until D275 the span was the feed's alone (asked at tick 60).
    /// </remarks>
    [Test]
    public void At_EventsWorldUnderShorterFeedSettings_LeavesOutTheOlderDeath()
    {
        DemoTimeline whole = DemoTimeline.Build(LongWalkWithADeathAt(30));

        static object? EventsWorld(List<(string Question, object? Answer)> answers) =>
            answers.Single(answer => answer.Question == "events' world").Answer;

        ((System.Collections.ICollection)EventsWorld(TimelineAnswers.At(whole, 420))!).Count.ShouldBe(1, "the control");
        ((System.Collections.ICollection)EventsWorld(TimelineAnswers.At(whole, 420, new WindowSettings(DeathNoticeSeconds: 0.1d, SayTextSeconds: 0.1d)))!)
            .Count.ShouldBe(0);
    }

    /// <summary>The long walk with a `player_death` game event in its packet at <paramref name="tick"/>.</summary>
    private static byte[] LongWalkWithADeathAt(int tick)
    {
        GameEventListMessage declaration = new(
            [new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]);
        GameEventMessage death = new(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)2 });
        List<DemoCommand> commands = [];

        foreach (DemoCommand command in DemoCommandReader.Read(LongWalk().AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.Stop)
            {
                continue;
            }

            commands.Add(command);

            if (command.Type == DemoCommandType.Packet && command.Tick == tick)
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, declaration, death));
            }
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <remarks>
    /// **A window finds a slot's tracks through the slot index** (B548: `TrackFor` and the move-child walk read
    /// `_tracksBySlot`, built in the constructor). With a child hanging from a moving parent, a window late in the demo
    /// finds the parent's and the child's track at the tick, as the whole build does, and samples the parent the same.
    /// </remarks>
    [Test]
    public void Window_AChildHangingFromAMovingParent_FindsBothTracksAsTheWholeTimelineDoes()
    {
        byte[] demo = ParentAndChild([.. Enumerable.Range(0, 20).Select(step => (10 + (step * 2), 64f + (step * 10f)))]);
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, lookbackTicks: 4)!;
        int late = whole.LastTick - 3;
        DemoTimeline window = checkpoints.Window(late, late + 1);

        foreach (int slot in new[] { ParentSlot, ChildSlot })
        {
            ScenePropTrack expected = whole.TrackFor(slot, late).ShouldNotBeNull($"the control: the whole build has slot {slot}");
            ScenePropTrack actual = window.TrackFor(slot, late).ShouldNotBeNull($"slot {slot}");
            (actual.SerialNumber, actual.FirstTick).ShouldBe((expected.SerialNumber, expected.FirstTick));
        }

        TimelineFingerprint.OfAnswer(window.TrackFor(ParentSlot, late)!.At(late)).Hash
            .ShouldBe(TimelineFingerprint.OfAnswer(whole.TrackFor(ParentSlot, late)!.At(late)).Hash);
    }

    private const int ParentSlot = 7;

    private const int ChildSlot = 8;

    private const float ChildOffset = 2f;

    /// <summary>A parent prop moving along X at each (tick, x), and a child parented to it 2 units along X.</summary>
    private static byte[] ParentAndChild(params (int Tick, float X)[] frames)
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                    new SendProperty(SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Int, "moveparent", 1, string.Empty, 0f, 0f, 21, 0),
                ]),
                new SendTable("DT_DynamicProp", NeedsDecoder: true,
                    [new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0)]),
            ],
            [new ServerClass(0, "CDynamicProp", "DT_DynamicProp")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(1));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(0);
        const int Serial = 3;
        const int NoParent = (1 << 21) - 1;

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0,
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/a.mdl"], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < frames.Length; index++)
        {
            DecodedEntity Prop(int slot, float x, int parent) => new(
                slot,
                0,
                SerialNumber: Serial,
                index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                [
                    .. new (string Name, PropertyValue Value)[]
                    {
                        ("m_nModelIndex", PropertyValue.FromInt(1)),
                        ("m_vecOrigin", PropertyValue.FromVectorXY(x, 0f)),
                        ("m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
                        ("moveparent", PropertyValue.FromInt(parent)),
                    }
                    .Select(property =>
                    {
                        int at = flat.ToList().FindIndex(candidate => candidate.Property.Name == property.Name);
                        return new DecodedProperty(at, flat[at], property.Value);
                    })
                    .OrderBy(property => property.Index),
                ]);

            byte[] body = decoder.EncodeEntities(
                [Prop(ParentSlot, frames[index].X, NoParent), Prop(ChildSlot, ChildOffset, ParentSlot | (Serial << 11))],
                [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, frames[index].Tick, new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: index > 0,
                DeltaFromTick: index > 0 ? frames[index - 1].Tick : null,
                BaselineIndex: false,
                UpdatedEntries: 2,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <remarks>
    /// **A team stated only in the demo's FINAL frame** fills every earlier frame (the first-stated roster), and a window
    /// long before it must fill it too — the final frame is observed only when the walk is finished.
    /// </remarks>
    [Test]
    public void Window_ATeamFirstStatedInTheFinalFrame_FillsAnEarlyFrame()
    {
        byte[] demo = SyntheticPlayer.DemoOfALateTeam(
            0.015f, [.. Enumerable.Range(0, 10).Select(step => (10 + (step * 2), step == 9 ? SceneTeams.Blu : (int?)null))]);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback)!;

        DemoTimeline.Build(demo).PlayersAt(12).ShouldHaveSingleItem().Team.ShouldBe(SceneTeams.Blu, "the control: a whole build fills it");
        checkpoints.Window(12, 13).PlayersAt(12).ShouldHaveSingleItem().Team.ShouldBe(SceneTeams.Blu);
    }

    /// <remarks>
    /// **The demo's end-of-demo facts reach a window before them**: a ConVar set again and a player who joins, both at
    /// tick 30, are what a window at tick 4 reports, as the whole build does.
    /// </remarks>
    [Test]
    public void Window_FactsStatedAfterIt_ReportsTheDemosFinalOnes()
    {
        byte[] demo = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                SyntheticDemo.DataTables(new DemoSchema([], [])),
                SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    1,
                    SyntheticDemo.StringTable("userinfo", [("0", SceneGameEventTests.Record("Alice", 7))]),
                    Gravity("800")),
                .. Enumerable.Range(2, 28).Select(tick => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick)),
                SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    30,
                    // Entry 0 again (an update's entries are numbered from 0): Bob takes Alice's slot, and both played.
                    SyntheticDemo.UpdateTable(0, [("0", SceneGameEventTests.Record("Bob", 9))]),
                    Gravity("600")),
            ]);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback)!;
        checkpoints.Ticks.Count().ShouldBeGreaterThan(2, "the control: the window resumes from a checkpoint, not the whole walk");

        DemoTimeline whole = DemoTimeline.Build(demo);
        whole.ServerConVars.Value("sv_gravity").ShouldBe("600", "the control: a whole build");
        whole.Roster.Keys.Order().ToArray().ShouldBe([7, 9], "the control: a whole build");

        DemoTimeline window = checkpoints.Window(4, 5);

        window.ServerConVars.Value("sv_gravity").ShouldBe("600");
        window.Roster.Keys.Order().ShouldBe([7, 9]);
    }

    /// <remarks>
    /// **A window cut far past a `net_SetConVar` still answers it at a tick** (B843 review 2, Fable): the HUD reads
    /// `ServerConVarsAt` now, so the trim must keep the set in force at the cut (`TailList.DropBefore`). Set to 400 at tick
    /// 1, against Valve's 800, and to 300 at 45; the window at 50 keeps 16 ticks of history, so tick 40 is answered and
    /// still reads the first. The later set is what makes the test able to fail: the trim never drops the LAST element, so
    /// with one set it survives any cut.
    /// </remarks>
    [Test]
    public void Window_CutPastAConVarSet_AnswersTheSetAtItsTicks()
    {
        byte[] demo = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                SyntheticDemo.DataTables(new DemoSchema([], [])),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, Gravity("400")),
                .. Enumerable.Range(2, 43).Select(tick => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick)),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 45, Gravity("300")),
                .. Enumerable.Range(46, 15).Select(tick => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick)),
            ]);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, Every, Lookback)!;

        DemoTimeline window = checkpoints.Window(50, 51);

        (window.ServerConVarsAt(40).Value("sv_gravity"), window.ServerConVarsAt(50).Value("sv_gravity")).ShouldBe(("400", "300"));
    }

    private static SetConVarMessage Gravity(string value) => new([new KeyValuePair<string, string>("sv_gravity", value)]);
}
