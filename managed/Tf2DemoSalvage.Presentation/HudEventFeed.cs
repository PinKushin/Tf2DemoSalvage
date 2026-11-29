using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The game events playback crossed since the last frame, as the HUD's listeners receive them.</summary>
/// <remarks>
/// Playing forward, each event fires once, in stream order, as its tick is reached. A seek — backward, or forward past
/// <see cref="Window"/> — is `demo_gototick`: the engine reads every packet to the new tick, rendering a frame per 99
/// (B504), so listeners hear each event. The viewer's skip runs the HUD through those frames itself (`MainForm.ReplaySkip`),
/// so this feed is reset only where no skip ran first — no HUD yet. Replaying the last <see cref="Window"/> seconds is then
/// the same picture, because no line outlives it (`hud_deathnotice_time` × 2, hud_basedeathnotice.cpp:923; `hud_saytext_time`).
/// **ponytail:** an event older than the window that a later one would have merged into (`UseExistingNotice`) is not
/// replayed; the merged line would already have expired, so only its count can differ.
/// </remarks>
public sealed class HudEventFeed
{
    private int? _lastTick;

    /// <summary>The viewer's settings, whose HUD feed times set how much a seek replays — the one owner of that span (D220).</summary>
    public WindowSettings Settings { get; set; } = new();

    /// <summary>The seconds replayed after a seek: the longest feed line's life (<see cref="WindowSettings.FeedSeconds"/>).</summary>
    public float Window => (float)Settings.FeedSeconds;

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

        int windowTicks = WindowReach.FeedTicks(Settings, interval);
        bool reset = _lastTick is not { } last || tick < last || tick - last > windowTicks;
        int from = reset ? tick - windowTicks : _lastTick!.Value;

        // A far jump forward skips on from where it was, without a reload; anything else from the file's start (review 11, item 5).
        ResetFrom = reset && _lastTick is { } position && tick >= position ? position : null;

        // A reload renders the tick it left before going dark; a first open has none (review 12, item 8).
        ReloadedFrom = reset && _lastTick is { } left && tick < left ? left : null;

        _lastTick = tick;

        List<SceneGameEvent> crossed = Crossed(events, static fired => fired.Tick, ref _eventsOrderOf, ref _eventsInOrder, from, tick, out int eventsExamined);
        List<SceneUserMessage> arrived = Crossed(messages, static message => message.Tick, ref _messagesOrderOf, ref _messagesInOrder, from, tick, out int messagesExamined);

        Examined = eventsExamined + messagesExamined;

        return (reset, crossed, arrived);
    }

    /// <summary>
    /// Where the skip behind the last reset started: the tick the feed had reached, for a jump forward past its window; null
    /// for a jump back, the first frame, or no reset — a skip from the file's start (`SkipToTick`, engine.dll `0x180074e10`).
    /// </summary>
    public int? ResetFrom { get; private set; }

    /// <summary>
    /// For a reset that reloads (a jump back), the tick the feed had reached: the loading plaque renders it before going dark
    /// (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`). Null for a first frame — a first open's plaque has no local
    /// player — a forward reset, or no reset.
    /// </summary>
    public int? ReloadedFrom { get; private set; }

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

            resolved.Add(new HudGameEvent(
                fired, fired.Tick * Interval(timeline), players, local, timeline.RulesAt(fired.Tick), $"maps/{mapName}.bsp", localVisionFlags(fired)));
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
    /// <param name="from">Where that skip started (<see cref="ResetFrom"/>): null from the file's start.</param>
    /// <param name="reloadedFrom">For a skip from the file's start, the tick drawn before it (<see cref="ReloadedFrom"/>); null for a first open.</param>
    /// <param name="source">The moment source, or null.</param>
    /// <param name="held">The flags the frame before this one computed, or null with none.</param>
    /// <returns>The events the HUD listens for.</returns>
    /// <remarks>
    /// The events of a played frame's packets fire as they are read, before this frame's computation
    /// (`cdll_client_int.cpp:2151`), so they find the frame before's (B873 review 8, item 4). A reset window — a rewind's,
    /// a far jump forward's, or the first overlay of a demo opened part-way — is read by a skip, each event finding the
    /// render before its own read loop (review 10, item 3); a forward skip's first loop finds the frame before it (review 11,
    /// item 5).
    /// </remarks>
    public static IReadOnlyList<HudGameEvent> ResolveFrame(
        DemoTimeline timeline, IReadOnlyList<SceneGameEvent> events, string mapName, bool reset, int? from, int? reloadedFrom, IMomentSource? source, VisionFrame? held) =>
        reset
            ? Resolve(timeline, events, mapName, fired => source?.VisionHeardInSkip(fired, from, reloadedFrom) ?? held?.Vision ?? 0)
            : Resolve(timeline, events, mapName, held?.Vision ?? 0);

    /// <summary>The recording server's tick interval, or TF2's when the demo does not say.</summary>
    private static float Interval(DemoTimeline timeline) =>
        timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : (float)ScenePropTrack.Tf2TickInterval;
}
