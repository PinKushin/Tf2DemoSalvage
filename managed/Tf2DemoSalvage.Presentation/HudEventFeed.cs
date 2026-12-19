using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The game events playback crossed since the last frame, as the HUD's listeners receive them.</summary>
/// <remarks>
/// Playing forward, each event fires once, in stream order, as its tick is reached. A seek of any kind resets it
/// (<see cref="Forget"/>; D270, above Valve), and its HUD pre-roll (D275, `FramePresenter`) hears every tick from the
/// reach before its target a frame a tick, so the reset frame hears only what <see cref="Forget"/> names — its own tick,
/// or everything before a pre-roll that starts at the demo's first. Until D275 a reset replayed the last
/// `WindowSettings.FeedSeconds` in one frame, each item at its playthrough age; the pre-roll replaced it. TF2's
/// `demo_gototick` renders a frame per 99 packets on its way (B504); the viewer ran its HUD through those until B876.
/// </remarks>
public sealed class HudEventFeed
{
    private int? _lastTick;

    /// <summary>What the next reset hears after: set by <see cref="Forget"/>, else the reset tick's own items alone.</summary>
    private int? _since;

    /// <summary>The viewer's settings, whose HUD reach marks a move too long for a played frame (D220, D275).</summary>
    public WindowSettings Settings { get; set; } = new();

    /// <summary>The events to deliver this frame, and whether the HUD must be emptied first.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the events in order.</returns>
    /// <remarks>The chat's user messages ride the same window: `demo_gototick` reads their packets too.</remarks>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Advance(DemoTimeline timeline, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        return Advance(timeline.GameEvents, timeline.UserMessages, Interval(timeline), tick);
    }

    /// <summary>
    /// The events to deliver this frame, from what the host landed on the tick heard (D283 group C) when that covers the
    /// window, else from the timeline's record.
    /// </summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="heard">What the host landed on the tick has read (<see cref="DemoHost.HudHeard"/>), or null for none.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the events in order.</returns>
    /// <remarks>
    /// `CClientState::ProcessGameEvent` (engine.dll x64 `0x1801f9510`) and `ProcessUserMessage` (`0x1801fa010`) hand each item
    /// to the HUD as it is read; the host keeps the items for the default HUD reach, so a window reaching further back is
    /// the timeline's. Either holds the same items (`RunFrame_AGameEventAndChatMessages_KeepsEachAsTheTimelineRecordsIt`).
    /// </remarks>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Advance(
        DemoTimeline timeline, HudHeard? heard, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        float interval = Interval(timeline);
        if (heard is null || From(tick, interval) < heard.CoveredAfter)
        {
            return Advance(timeline.GameEvents, timeline.UserMessages, interval, tick);
        }

        // The host's lists grow and are pruned in place, so whether they are in tick order is asked again each frame.
        (_eventsOrderOf, _messagesOrderOf) = (null, null);
        return Advance(heard.Events, heard.Messages, interval, tick);
    }

    /// <summary>The events to deliver this frame from a stream, and whether the HUD must be emptied first.</summary>
    /// <param name="events">Every event, in stream order.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the events in order.</returns>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events) Advance(IReadOnlyList<SceneGameEvent> events, float interval, int tick)
    {
        (bool reset, IReadOnlyList<SceneGameEvent> crossed, _) = Advance(events, [], interval, tick);

        return (reset, crossed);
    }

    /// <summary>The events and user messages to deliver this frame, and whether the HUD must be emptied first.</summary>
    /// <param name="events">Every event, in stream order.</param>
    /// <param name="messages">Every user message, in stream order.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the items crossed, each in stream order.</returns>
    /// <remarks>
    /// **Only the window is looked at** (B579): the engine hands each to the HUD once, on arrival
    /// (`usermessages.cpp:151-189`), so walking the whole match each frame is a cost it never pays. A tick-ordered list's
    /// window is found by search; one out of order is walked whole, the same items in the same order (<see cref="LandedWindow"/>).
    /// </remarks>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Advance(
        IReadOnlyList<SceneGameEvent> events, IReadOnlyList<SceneUserMessage> messages, float interval, int tick)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(messages);

        bool reset = Resets(tick, interval);
        int from = From(tick, interval);

        _lastTick = tick;
        _since = null;

        List<SceneGameEvent> crossed = Crossed(events, static fired => fired.Tick, ref _eventsOrderOf, ref _eventsInOrder, from, tick, out int eventsExamined);
        List<SceneUserMessage> arrived = Crossed(messages, static message => message.Tick, ref _messagesOrderOf, ref _messagesInOrder, from, tick, out int messagesExamined);

        Examined = eventsExamined + messagesExamined;

        return (reset, crossed, arrived);
    }

    /// <summary>The last tick already heard: the tick before a reset's, or what <see cref="Forget"/> named, else the last tick.</summary>
    private int From(int tick, float interval) => Resets(tick, interval) ? _since ?? tick - 1 : _lastTick!.Value;

    /// <summary>Whether <see cref="Advance(DemoTimeline, int)"/> at a tick would reset: after a seek, a step back, or a move longer than the HUD's reach.</summary>
    /// <param name="tick">The tick to be shown.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>True for a reset.</returns>
    public bool Resets(int tick, float interval) =>
        _lastTick is not { } last || tick < last || tick - last > WindowReach.HudTicks(Settings, interval);

    /// <summary>
    /// A seek's HUD pre-roll begins (D270, D275, above Valve; B876): the next <see cref="Advance(DemoTimeline, int)"/> resets
    /// and hears the items after <paramref name="since"/> — the tick before the pre-roll's first, or, from the demo's first
    /// tick, everything before it.
    /// </summary>
    /// <param name="since">The last tick not heard, or null for the reset tick's own items alone.</param>
    public void Forget(int? since = null) => (_lastTick, _since) = (null, since);

    /// <summary>How many events and user messages the last <see cref="Advance(DemoTimeline, int)"/> looked at.</summary>
    public int Examined { get; private set; }

    private object? _eventsOrderOf;
    private bool _eventsInOrder;
    private object? _messagesOrderOf;
    private bool _messagesInOrder;

    /// <summary>The items of a list in <c>(from, tick]</c>, in list order.</summary>
    private static List<T> Crossed<T>(
        IReadOnlyList<T> items, Func<T, int> tickOf, ref object? orderOf, ref bool inOrder, int from, int tick, out int examined)
    {
        (int first, int end) = LandedWindow.Landed(items, tickOf, ref orderOf, ref inOrder, from, tick);
        List<T> crossed = [];

        examined = end - first;

        for (int at = first; at < end; at++)
        {
            int itemTick = tickOf(items[at]);

            if (itemTick > from && itemTick <= tick)
            {
                crossed.Add(items[at]);
            }
        }

        return crossed;
    }

    /// <summary>Each event with the world its listener reads: the players and rules at its tick, and the local player.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="events">The events.</param>
    /// <param name="mapName">The demo's map, such as `cp_process_final`.</param>
    /// <param name="localVisionFlags">
    /// `g_nLocalPlayerVisionFlags` as the events find it: the flags the frame before computed (<see cref="MomentPresenter.VisionHeld"/>).
    /// </param>
    /// <returns>The events as the HUD receives them.</returns>
    /// <remarks>
    /// **One value, the frame's** (B873 review 8, item 4): `CTFHudDeathNotice::OnGameEvent` asks
    /// `IsLocalPlayerUsingVisionFilterFlags( TF_VISION_FILTER_PYRO )` (`tf_hud_deathnotice.cpp:790`), which reads
    /// `g_nLocalPlayerVisionFlags` (`cdll_util.cpp:117-125`) — set once a frame by `UpdateLocalPlayerVisionFlags` in
    /// `OnRenderStart` (`cdll_client_int.cpp:2151`), after the frame's packets, whose game events fire as they are read. So an
    /// event sees the flags the frame BEFORE computed: the opt-in hook over the local player and his providers, the watcher's
    /// `tf_spectate_pyrovision` on SourceTV, the freeze cam's, the holiday's. Review 7 hooked the recorder's own list here,
    /// a second computation: 0 on SourceTV, blind to the cvar, providers and the freeze cam.
    /// </remarks>
    public static IReadOnlyList<HudGameEvent> Resolve(DemoTimeline timeline, IReadOnlyList<SceneGameEvent> events, string mapName, int localVisionFlags) =>
        Resolve(timeline, events, mapName, _ => localVisionFlags);

    /// <summary>The same, each event with the flags it found (B873 review 10, item 3: a skip's window, event by event).</summary>
    /// <param name="timeline">The recording.</param>
    /// <param name="events">The events crossed.</param>
    /// <param name="mapName">The map's name.</param>
    /// <param name="localVisionFlags">`GetLocalPlayerVisionFilterFlags()` as each event found it.</param>
    /// <returns>The events the HUD listens for.</returns>
    public static IReadOnlyList<HudGameEvent> Resolve(
        DemoTimeline timeline, IReadOnlyList<SceneGameEvent> events, string mapName, Func<SceneGameEvent, int> localVisionFlags)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(localVisionFlags);

        List<HudGameEvent> resolved = [];
        int local = timeline.RecorderEntityIndex ?? 0;

        foreach (SceneGameEvent fired in events)
        {
            if (!VguiHud.ListensFor.Contains(fired.Name))
            {
                continue;
            }

            IReadOnlyList<ScenePlayer> players = timeline.PlayersAt(fired.Tick);

            float interval = Interval(timeline);

            resolved.Add(new HudGameEvent(
                fired, fired.Tick * interval, players, local, timeline.RulesAt(fired.Tick), $"maps/{mapName}.bsp", localVisionFlags(fired))
            {
                // `HudStates.For`'s `CurTime` at the event's tick.
                Client = ((float)(timeline.CurTickAt(fired.Tick) * interval), interval),
            });
        }

        return resolved;
    }

    /// <summary>
    /// One HUD frame's events with the flags production resolves them with — the one route the viewer and the probes take
    /// (B873 review 10, item 9; B243).
    /// </summary>
    /// <param name="timeline">The recording.</param>
    /// <param name="events">The events the feed crossed this frame.</param>
    /// <param name="mapName">The map's name.</param>
    /// <param name="reset">Whether the feed replayed a window no HUD heard.</param>
    /// <param name="source">The moment source, or null.</param>
    /// <param name="held">The flags the frame before this one computed, or null with none.</param>
    /// <returns>The events the HUD listens for.</returns>
    /// <remarks>
    /// The events of a played frame's packets fire as they are read, before this frame's computation
    /// (`cdll_client_int.cpp:2151`), so they find the frame before's (B873 review 8, item 4). A reset window — a rewind's,
    /// a forward skip's, or the first overlay of a demo opened part-way — is heard as the playthrough one frame a tick heard
    /// it, each event finding the frame before its own tick (D270, above Valve; B876), not TF2's skip loops. **An event a host
    /// read carries the flags it found** (<see cref="SceneGameEvent.Vision"/>, D283 group G), stamped by that host's render
    /// before, whichever window it is heard in; the rest is the timeline's.
    /// </remarks>
    public static IReadOnlyList<HudGameEvent> ResolveFrame(
        DemoTimeline timeline, IReadOnlyList<SceneGameEvent> events, string mapName, bool reset, IMomentSource? source, VisionFrame? held) =>
        reset
            ? Resolve(timeline, events, mapName, fired => fired.Vision ?? source?.VisionPlayedBefore(fired) ?? held?.Vision ?? 0)
            : Resolve(timeline, events, mapName, fired => fired.Vision ?? held?.Vision ?? 0);

    /// <summary>The recording server's tick interval, or TF2's when the demo does not say.</summary>
    internal static float Interval(DemoTimeline timeline) =>
        timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : (float)ScenePropTrack.Tf2TickInterval;
}
