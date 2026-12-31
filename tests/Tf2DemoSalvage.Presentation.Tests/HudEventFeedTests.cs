using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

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
    /// compared with. The demo's tick, 100, is a thousand off the server's 1100; the demo's tick would put it there.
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

        feed.Advance(host.IntervalPerTick, host, 100);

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
    /// the demo's output lists use**: a 9 s kill feed lives 18 s for the local player, 1,200 ticks, so 1,100 ticks forward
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
    public void Advance_AnOrderedList_ExaminesOnlyTheCrossedItems()
    {
        HudEventFeed feed = new();
        IReadOnlyList<SceneUserMessage> messages = [.. Events.Select(fired => Message(fired.Tick))];

        feed.Advance(Events, messages, Interval, 150);
        feed.Advance(Events, messages, Interval, 300);

        feed.Examined.ShouldBe(4);
    }

    [Test]
    public void Advance_AnUnorderedList_ExaminesEveryItem()
    {
        HudEventFeed feed = new();
        IReadOnlyList<SceneGameEvent> unordered = [.. Events.Reverse()];

        feed.Advance(unordered, [], Interval, 150);
        feed.Advance(unordered, [], Interval, 300).Events.Select(fired => fired.Tick).ShouldBe([300, 200], "stream order");

        feed.Examined.ShouldBe(20);
    }

    /// <remarks>
    /// The control is the walk this replaced, run beside the feed over one random sequence of ticks: steps forward, seeks
    /// back, skips past the window, repeats of the same tick and frames on the window's exact edge. The demo has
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
    /// the next frame, when the host has.
    /// </remarks>
    [Test]
    public void Advance_AHostATickShortOfTheFrame_HearsItsItemTheFrameItReadsIt()
    {
        int at = FramePresenterHudTests.FirstTick + 100;
        DemoMoments played = FramePresenterHudTests.WithAnObjectDestroyedAt(at);
        Hosted.Walk walk = new(Hosted.DemoOf(played).ShouldNotBeNull());
        HudEventFeed feed = new();

        feed.Advance(Interval, walk.To(at - 2), at - 2);
        IReadOnlyList<SceneGameEvent> aTickShort = feed.Advance(Interval, walk.To(at - 1), at).Events;
        IReadOnlyList<SceneGameEvent> read = feed.Advance(Interval, walk.To(at), at + 1).Events;

        walk.Played.PlaybackTick.ShouldBe(at, "the control: the host stood on each tick asked");
        aTickShort.ShouldBeEmpty();
        read.Select(fired => fired.Tick).ShouldBe([at]);
    }

    /// <remarks>A demo's first frames come before its host has read anything, and what is said at that tick is still heard as it has (B1331), once.</remarks>
    [Test]
    public void Advance_FramesBeforeAnythingIsRead_KeepTheirTickToBeHeard()
    {
        int at = FramePresenterHudTests.FirstTick + 100;
        Hosted.Walk walk = new(Hosted.DemoOf(FramePresenterHudTests.WithAnObjectDestroyedAt(at)).ShouldNotBeNull());
        HudEventFeed feed = new();

        feed.Advance(Interval, null, at).Reset.ShouldBeTrue();
        (bool again, IReadOnlyList<SceneGameEvent> none, _) = feed.Advance(Interval, null, at);
        (again, none.Count).ShouldBe((false, 0));
        IReadOnlyList<SceneGameEvent> read = feed.Advance(Interval, walk.To(at), at).Events;

        read.Select(static fired => fired.Tick).ShouldBe([at]);
        feed.Advance(Interval, walk.Played, at).Events.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A step back of one tick is from the tick shown, not the tick heard**: a host a tick short of its frame has been heard
    /// through the tick before, so the frame stepped back to stands on the tick last heard.
    /// </remarks>
    [Test]
    public void Advance_OneTickBackFromAHostATickShort_Resets()
    {
        int at = FramePresenterHudTests.FirstTick + 100;
        Hosted.Walk walk = new(Hosted.DemoOf(FramePresenterHudTests.WithAnObjectDestroyedAt(at)).ShouldNotBeNull());
        HudEventFeed feed = new();
        feed.Advance(Interval, walk.To(at - 1), at);

        feed.Advance(Interval, walk.Played, at).Reset.ShouldBeFalse("the control: the same frame again");
        feed.Advance(Interval, walk.Played, at - 1).Reset.ShouldBeTrue();
    }

    private static SceneGameEvent Event(int tick, int id) =>
        new(tick, "player_death", new Dictionary<string, object?> { ["id"] = id }, new Dictionary<int, PlayerInfo>()) { Read = 0 };

    private static SceneUserMessage Message(int tick) => new(tick, 4, new byte[] { (byte)tick });
}
