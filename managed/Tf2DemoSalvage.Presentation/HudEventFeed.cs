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

    /// <summary>
    /// The events to deliver this frame: what the host has read (D283 group C, <see cref="DemoHost.HudHeard"/>), up to the
    /// tick it has read through.
    /// </summary>
    /// <param name="timeline">The demo, for its tick interval.</param>
    /// <param name="host">The host whose reads the HUD hears, or null for none: then nothing has been read.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the events in order.</returns>
    /// <remarks>
    /// `CClientState::ProcessGameEvent` (engine.dll x64 `0x1801f9510`) and `ProcessUserMessage` (`0x1801fa010`) hand each item
    /// to the HUD as it is read, so a host standing a tick short of the frame (B954) has not handed over that tick's items:
    /// the feed hears through the host's tick and takes them the frame it reads them. The timeline's record is no longer
    /// read (D283 group G): production has a host for every demo it has a timeline for. The host keeps its items for the
    /// default settings' HUD reach; every window the feed asks for is a played frame's or a pre-roll tick's, a tick or a
    /// frame long, so none reaches past it.
    /// </remarks>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Advance(
        DemoTimeline timeline, DemoHost? host, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        float interval = Interval(timeline);
        if (host is null)
        {
            return Advance([], [], interval, tick);
        }

        // The host's lists grow and are pruned in place, so whether they are in tick order is asked again each frame.
        (_eventsOrderOf, _messagesOrderOf) = (null, null);
        return Advance(host.HudHeard.Events, host.HudHeard.Messages, interval, Math.Min(tick, host.PlaybackTick));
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

    /// <summary>Whether <see cref="Advance(DemoTimeline, DemoHost, int)"/> at a tick would reset: after a seek, a step back, or a move longer than the HUD's reach.</summary>
    /// <param name="tick">The tick to be shown.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>True for a reset.</returns>
    public bool Resets(int tick, float interval) =>
        _lastTick is not { } last || tick < last || tick - last > WindowReach.HudTicks(Settings, interval);

    /// <summary>
    /// A seek's HUD pre-roll begins (D270, D275, above Valve; B876): the next <see cref="Advance(DemoTimeline, DemoHost, int)"/> resets
    /// and hears the items after <paramref name="since"/> — the tick before the pre-roll's first, or, from the demo's first
    /// tick, everything before it.
    /// </summary>
    /// <param name="since">The last tick not heard, or null for the reset tick's own items alone.</param>
    public void Forget(int? since = null) => (_lastTick, _since) = (null, since);

    /// <summary>How many events and user messages the last <see cref="Advance(DemoTimeline, DemoHost, int)"/> looked at.</summary>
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

            // A host's event carries the world it was read in (D283 group G); the timeline's is looked up at its tick.
            EventWorld world = fired.World
                ?? new EventWorld(fired.Tick * Interval(timeline), timeline.PlayersAt(fired.Tick), timeline.RulesAt(fired.Tick), local);

            resolved.Add(new HudGameEvent(
                fired, world.CurTime, world.Players, world.LocalPlayer, world.Rules, $"maps/{mapName}.bsp", localVisionFlags(fired)));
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
    /// <returns>The events the HUD listens for.</returns>
    /// <remarks>
    /// The events of a frame's packets fire as they are read, before this frame's `UpdateLocalPlayerVisionFlags`
    /// (`cdll_client_int.cpp:2151`), so each finds the render before's (B873 review 8, item 4). **The host stamps each event
    /// with them as it reads it** (<see cref="SceneGameEvent.Vision"/>, D283 group G), so a seek's window, a rewind's, or a
    /// demo opened part way hears what the playthrough heard (D270): its HUD ticks are host frames each running that
    /// computation. The timeline's replay of the flags is gone with its reader (D295). An event no host read has none: 0.
    /// </remarks>
    public static IReadOnlyList<HudGameEvent> ResolveFrame(DemoTimeline timeline, IReadOnlyList<SceneGameEvent> events, string mapName) =>
        Resolve(timeline, events, mapName, static fired => fired.Vision ?? 0);

    /// <summary>The recording server's tick interval, or TF2's when the demo does not say.</summary>
    internal static float Interval(DemoTimeline timeline) =>
        timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : (float)ScenePropTrack.Tf2TickInterval;
}
