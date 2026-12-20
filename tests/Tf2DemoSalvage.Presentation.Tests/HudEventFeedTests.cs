using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Which game events a frame delivers: each once going forward; after a seek, what its HUD pre-roll names (D275).</summary>
/// <remarks>Events at ticks 100, 200, … 2000; one tick is 0.015 s, so twelve seconds is 800 ticks.</remarks>
public sealed class HudEventFeedTests
{
    private const float Interval = 0.015f;

    private static readonly IReadOnlyList<SceneGameEvent> Events =
        [.. Enumerable.Range(1, 20).Select(i => new SceneGameEvent(i * 100, "player_death", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = i })];

    /// <summary>
    /// **An event a host read is heard with the world its listener read** (D283 group G): `ProcessGameEvent`
    /// (`0x1801f9510`) fires it inside the packet's read, where `gpGlobals->curtime` is the packet's `net_Tick`
    /// (`ProcessTick`, `0x1801fb8c0`) — the clock the HUD's curtime runs on, which a death notice's creation time is
    /// compared with. The demo's tick, 100, is a thousand off the server's 1100; the timeline's tick would put it there.
    /// </summary>
    [Test]
    public void Resolve_AnEventAHostRead_IsAtThePacketsServerTime()
    {
        byte[] demo = SyntheticPlayer.DemoWithMessagesAt(
            (100,
            [
                new NetTickMessage(1100, 0, 0),
                new GameEventListMessage([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]),
                new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)7 }),
            ]));
        DemoHost host = Hosted.At(demo, 100);

        Scene.Hud.HudGameEvent heard = HudEventFeed.ResolveFrame([.. host.HudHeard.Events], "cp_test").ShouldHaveSingleItem();

        heard.CurTime.ShouldBe(1100 * host.IntervalPerTick);
        heard.LocalPlayerIndex.ShouldBe(host.LocalPlayer ?? 0);
    }

    /// <summary>
    /// **The feed hands the host it hears the watcher's settings** (D220), so the host keeps its items for the reach this
    /// feed's windows span (<see cref="DemoHost.HudReach"/>).
    /// </summary>
    [Test]
    public void Advance_OnAHost_HandsItTheFeedsSettings()
    {
        byte[] demo = SyntheticPlayer.DemoWithMessagesAt((100, [new NetTickMessage(1100, 0, 0)]));
        DemoHost host = Hosted.At(demo, 100);
        HudEventFeed feed = new() { Settings = new WindowSettings(DeathNoticeSeconds: 100d) };

        feed.Advance(DemoTimeline.Build(demo), host, 100);

        host.HudReach.ShouldBeSameAs(feed.Settings);
    }

    [TestCase("player_death")]
    [TestCase("teamplay_update_timer")]
    [TestCase("teamplay_timer_time_added")]
    public void ListensFor_EveryElementsEvents_AreResolved(string name) =>
        VguiHud.ListensFor.ShouldContain(name);

    [Test]
    public void Advance_PlayingForward_DeliversEachEventOnceAsItsTickIsReached()
    {
        HudEventFeed feed = new();

        feed.Advance(Events, Interval, 150);
        (bool reset, IReadOnlyList<SceneGameEvent> crossed) = feed.Advance(Events, Interval, 300);

        reset.ShouldBeFalse();
        crossed.Select(fired => fired.Tick).ShouldBe([200, 300]);
    }

    /// <remarks>
    /// **A seek's HUD pre-roll begins with <see cref="HudEventFeed.Forget"/>, naming the last tick it does not hear** (D275,
    /// above Valve): a forward jump of 200 ticks resets and hears what came after the tick named — the pre-roll's own ticks
    /// then each hear their own — or, named nothing, its own tick alone. Until D275 a reset replayed the feed's whole window
    /// in one frame (superseded: `Advance_AfterForget_ReplaysTheWindow`). The control: the same move without a seek crosses
    /// the two ticks.
    /// </remarks>
    /// <param name="forgets">Whether the move was a seek.</param>
    /// <param name="since">The tick the seek names, or null.</param>
    /// <param name="expected">The ticks the move delivers.</param>
    [TestCase(true, 250, new[] { 300, 400 })]
    [TestCase(true, 50, new[] { 100, 200, 300, 400 })]
    [TestCase(true, null, new[] { 400 })]
    [TestCase(false, null, new[] { 300, 400 })]
    public void Advance_AfterForget_HearsWhatCameAfterTheTickNamed(bool forgets, int? since, int[] expected)
    {
        HudEventFeed feed = new();

        feed.Advance(Events, Interval, 200);

        if (forgets)
        {
            feed.Forget(since);
        }

        (bool reset, IReadOnlyList<SceneGameEvent> crossed) = feed.Advance(Events, Interval, 400);

        reset.ShouldBe(forgets);
        crossed.Select(fired => fired.Tick).ShouldBe(expected);
    }

    /// <remarks>
    /// **A step back with no seek resets and hears its own tick** (D275): what came before it is the pre-roll's to hear
    /// (`FramePresenter.HudPreRollBefore`, which a reset overlay runs first). Superseded: the window replay of ticks 201-1000.
    /// </remarks>
    [Test]
    public void Advance_AStepBackward_ResetsAndHearsItsOwnTick()
    {
        HudEventFeed feed = new();

        feed.Advance(Events, Interval, 2000);
        feed.Resets(1000, Interval).ShouldBeTrue();
        (bool reset, IReadOnlyList<SceneGameEvent> crossed) = feed.Advance(Events, Interval, 1000);

        reset.ShouldBeTrue();
        crossed.Select(fired => fired.Tick).ShouldBe([1000]);
    }

    /// <remarks>
    /// **The longest move a played frame makes is the HUD's reach (`WindowReach.HudTicks`), the one the seek's pre-roll and
    /// the timeline's output lists use**: a 9 s kill feed lives 18 s for the local player, 1,200 ticks, so 1,100 ticks forward
    /// is no reset and 1,300 is. Superseded: the reset's replay of that span.
    /// </remarks>
    /// <param name="to">The tick moved to from 100.</param>
    /// <param name="resets">Whether the move resets.</param>
    [TestCase(1200, false)]
    [TestCase(1400, true)]
    public void Resets_AMoveAgainstALongerKillFeedsReach_IsAResetPastIt(int to, bool resets)
    {
        HudEventFeed feed = new() { Settings = new WindowSettings(DeathNoticeSeconds: 9d) };

        feed.Advance(Events, Interval, 100);

        feed.Resets(to, Interval).ShouldBe(resets);
    }

    [Test]
    public void Advance_ASkipPastTheWindow_ResetsToo()
    {
        HudEventFeed feed = new();

        feed.Advance(Events, Interval, 100);

        feed.Advance(Events, Interval, 1000).Reset.ShouldBeTrue("900 ticks is past the HUD's reach of 800");
    }

    /// <remarks>
    /// **B579**: the engine hands each event to the HUD once, on arrival (`usermessages.cpp:151-189`), so a frame looks at
    /// only what it crossed. Going 150 → 300 crosses events 200 and 300 and messages 200 and 300; the old full walk looked
    /// at all forty.
    /// </remarks>
    [Test]
    public void Advance_AnOrderedTimeline_ExaminesOnlyTheCrossedItems()
    {
        HudEventFeed feed = new();
        IReadOnlyList<SceneUserMessage> messages = [.. Events.Select(fired => Message(fired.Tick))];

        feed.Advance(Events, messages, Interval, 150);
        feed.Advance(Events, messages, Interval, 300);

        feed.Examined.ShouldBe(4);
    }

    [Test]
    public void Advance_AnUnorderedTimeline_ExaminesEveryItem()
    {
        HudEventFeed feed = new();
        IReadOnlyList<SceneGameEvent> unordered = [.. Events.Reverse()];

        feed.Advance(unordered, [], Interval, 150);
        feed.Advance(unordered, [], Interval, 300).Events.Select(fired => fired.Tick).ShouldBe([300, 200], "stream order");

        feed.Examined.ShouldBe(20);
    }

    /// <remarks>
    /// The control is the walk this replaced, run beside the feed over one random sequence of ticks: steps forward, seeks
    /// back, skips past the window, repeats of the same tick and frames on the window's exact edge. The timeline has
    /// duplicate ticks; the third case is out of order and must still match, walked whole.
    /// </remarks>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void Advance_ARandomPlayback_MatchesTheFullWalk(bool duplicates, bool shuffled)
    {
        // A fixed linear congruential sequence, so a failure names a reproducible case.
        uint state = 97;
        int Next(int below)
        {
            state = (state * 1664525u) + 1013904223u;

            return (int)(state >> 8) % below;
        }

        List<int> ticks = [.. Enumerable.Range(0, 300).Select(_ => Next(3000))];

        if (duplicates)
        {
            ticks.AddRange(ticks.Take(100));
        }

        ticks.Sort();

        if (shuffled)
        {
            ticks = [.. ticks.OrderBy(_ => Next(1 << 20))];
        }

        IReadOnlyList<SceneGameEvent> events = [.. ticks.Select((tick, at) => Event(tick, at))];
        IReadOnlyList<SceneUserMessage> messages = [.. ticks.Select(Message)];
        HudEventFeed feed = new();
        int? last = null;
        int windowTicks = WindowReach.HudTicks(feed.Settings, Interval);
        int shown = 0;

        for (int frame = 0; frame < 2000; frame++)
        {
            shown = (frame % 50) switch
            {
                0 => Next(3200),
                1 => shown,
                2 => shown + windowTicks,
                3 => shown + windowTicks + 1,
                _ => shown + Next(9),
            };

            bool reset = last is not { } previous || shown < previous || shown - previous > windowTicks;
            int from = reset ? shown - 1 : last!.Value;
            last = shown;

            (bool actualReset, IReadOnlyList<SceneGameEvent> actualEvents, IReadOnlyList<SceneUserMessage> actualMessages) =
                feed.Advance(events, messages, Interval, shown);

            actualReset.ShouldBe(reset, $"frame {frame}");
            actualEvents.ShouldBe([.. events.Where(fired => fired.Tick > from && fired.Tick <= shown)], $"frame {frame}");
            actualMessages.ShouldBe([.. messages.Where(message => message.Tick > from && message.Tick <= shown)], $"frame {frame}");
        }
    }

    /// <remarks>
    /// **The HUD hears an item the frame its host reads it** (D283 group G; `ProcessGameEvent`, `0x1801f9510`, fires each as
    /// it is read): a frame drawn at 100 whose host stands a tick short (B954) has not read the event at 100, so it is heard
    /// the next frame, when the host has. The control: the timeline records it, so reading the record would deliver it a
    /// frame early.
    /// </remarks>
    [Test]
    public void Advance_AHostATickShortOfTheFrame_HearsItsItemTheFrameItReadsIt()
    {
        DemoTimeline timeline = FramePresenterHudTests.WithAnObjectDestroyedAt(FramePresenterHudTests.FirstTick + 100);
        int at = timeline.GameEvents.ShouldHaveSingleItem("the control: the record holds it").Tick;
        Hosted.Walk walk = new(Hosted.DemoOf(timeline).ShouldNotBeNull());
        HudEventFeed feed = new();

        feed.Advance(timeline, walk.To(at - 2), at - 2);
        IReadOnlyList<SceneGameEvent> aTickShort = feed.Advance(timeline, walk.To(at - 1), at).Events;
        IReadOnlyList<SceneGameEvent> read = feed.Advance(timeline, walk.To(at), at + 1).Events;

        walk.Played.PlaybackTick.ShouldBe(at, "the control: the host stood on each tick asked");
        aTickShort.ShouldBeEmpty();
        read.Select(fired => fired.Tick).ShouldBe([at]);
    }

    /// <remarks>
    /// **With no host nothing has been read, so nothing is heard** (D283 group G): the timeline's record is no longer the
    /// HUD's. The control: the record holds the event the window spans.
    /// </remarks>
    [Test]
    public void Advance_WithNoHost_HearsNothing()
    {
        byte[] demo = SyntheticPlayer.DemoWithMessagesAt(
            (100,
            [
                new GameEventListMessage([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]),
                new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)7 }),
            ]));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        HudEventFeed feed = new();

        feed.Advance(timeline, null, 50);

        timeline.GameEvents.Select(fired => fired.Tick).ShouldBe([100], "the control: the record holds it");
        feed.Advance(timeline, null, 150).Events.ShouldBeEmpty();
    }

    private static SceneGameEvent Event(int tick, int id) =>
        new(tick, "player_death", new Dictionary<string, object?> { ["id"] = id }, new Dictionary<int, PlayerInfo>()) { Read = 0 };

    private static SceneUserMessage Message(int tick) => new(tick, 4, new byte[] { (byte)tick });
}
