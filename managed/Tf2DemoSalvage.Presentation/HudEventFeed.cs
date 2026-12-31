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
    /// <summary>The last tick heard.</summary>
    private int? _lastTick;

    /// <summary>The last tick shown, which a host standing a tick short of its frame has not been heard through (B954): a step back is from here.</summary>
    private int _lastShown;

    /// <summary>What the next reset hears after: set by <see cref="Forget"/>, else the reset tick's own items alone.</summary>
    private int? _since;

    /// <summary>The viewer's settings, whose HUD reach marks a move too long for a played frame (D220, D275).</summary>
    public WindowSettings Settings { get; set; } = new();

    /// <summary>
    /// The events to deliver this frame: what the host has read (D283 group C, <see cref="DemoHost.HudHeard"/>), up to the
    /// tick it has read through.
    /// </summary>
    /// <param name="secondsPerTick">The demo's tick interval, or 0 when it does not say.</param>
    /// <param name="host">The host whose reads the HUD hears, or null for none: then nothing has been read.</param>
    /// <param name="tick">The tick now shown.</param>
    /// <returns>Whether this is a seek, and the events in order.</returns>
    /// <remarks>
    /// `CClientState::ProcessGameEvent` (engine.dll x64 `0x1801f9510`) and `ProcessUserMessage` (`0x1801fa010`) hand each item
    /// to the HUD as it is read, so a host standing a tick short of the frame (B954) has not handed over that tick's items:
    /// the feed hears through the host's tick and takes them the frame it reads them. The feed hands the host its
    /// <see cref="Settings"/>, so the host keeps its items for the same HUD reach this feed's longest window spans.
    /// </remarks>
    public (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Advance(
        float secondsPerTick, DemoHost? host, int tick)
    {
        float interval = Interval(secondsPerTick);

        // At a demo's first tick the first frames come before anything is read: what that tick has is still to be heard (B1331).
        if (host is null)
        {
            return Hear([], [], interval, tick - 1, tick);
        }

        host.HudReach = Settings;

        // The host's lists grow and are pruned in place, so whether they are in tick order is asked again each frame.
        (_eventsOrderOf, _messagesOrderOf) = (null, null);
        return Hear(host.HudHeard.Events, host.HudHeard.Messages, interval, Math.Min(tick, host.PlaybackTick), tick);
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

        return Hear(events, messages, interval, tick, tick);
    }

    private (bool Reset, IReadOnlyList<SceneGameEvent> Events, IReadOnlyList<SceneUserMessage> UserMessages) Hear(
        IReadOnlyList<SceneGameEvent> events, IReadOnlyList<SceneUserMessage> messages, float interval, int tick, int shown)
    {
        bool reset = Resets(shown, interval);
        int from = reset ? _since ?? tick - 1 : _lastTick!.Value;

        _lastShown = shown;
        _lastTick = tick;
        _since = null;

        List<SceneGameEvent> crossed = Crossed(events, static fired => fired.Tick, ref _eventsOrderOf, ref _eventsInOrder, from, tick, out int eventsExamined);
        List<SceneUserMessage> arrived = Crossed(messages, static message => message.Tick, ref _messagesOrderOf, ref _messagesInOrder, from, tick, out int messagesExamined);

        Examined = eventsExamined + messagesExamined;

        return (reset, crossed, arrived);
    }

    /// <summary>Whether <see cref="Advance(float, DemoHost, int)"/> at a tick would reset: after a seek, a step back, or a move longer than the HUD's reach.</summary>
    /// <param name="tick">The tick to be shown.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>True for a reset.</returns>
    public bool Resets(int tick, float interval) =>
        _lastTick is not { } last || tick < _lastShown || tick - last > WindowReach.HudTicks(Settings, interval);

    /// <summary>
    /// A seek's HUD pre-roll begins (D270, D275, above Valve; B876): the next <see cref="Advance(float, DemoHost, int)"/> resets
    /// and hears the items after <paramref name="since"/> — the tick before the pre-roll's first, or, from the demo's first
    /// tick, everything before it.
    /// </summary>
    /// <param name="since">The last tick not heard, or null for the reset tick's own items alone.</param>
    public void Forget(int? since = null) => (_lastTick, _since) = (null, since);

    /// <summary>How many events and user messages the last <see cref="Advance(float, DemoHost, int)"/> looked at.</summary>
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

    /// <summary>
    /// One HUD frame's events as their listeners read them — the one route the viewer and the probes take (B873 review 10,
    /// item 9; B243).
    /// </summary>
    /// <param name="events">The events the feed crossed this frame, each read by a host.</param>
    /// <param name="mapName">The map's name, such as `cp_process_final`.</param>
    /// <returns>The events the HUD listens for.</returns>
    /// <exception cref="ArgumentException">An event the HUD listens for that no host read (it carries no world).</exception>
    /// <remarks>
    /// **The world and the flags are the host's, stamped as it read the event** (D283 group G): `ProcessGameEvent`
    /// (`0x1801f9510`) fires each inside its packet's read, so the listener sees `gpGlobals->curtime`, the players and the
    /// rules as they stand there (<see cref="SceneGameEvent.World"/>), and `g_nLocalPlayerVisionFlags` as the render before
    /// left them (<see cref="SceneGameEvent.Vision"/>): `UpdateLocalPlayerVisionFlags` runs in `OnRenderStart`
    /// (`cdll_client_int.cpp:2151`), after the frame's packets, and `CTFHudDeathNotice::OnGameEvent` reads it
    /// (`tf_hud_deathnotice.cpp:790`, `cdll_util.cpp:117-125`). A seek's window, a rewind's, or a demo opened part way hears
    /// what the playthrough heard (D270), since its HUD ticks are host frames.
    /// </remarks>
    public static IReadOnlyList<HudGameEvent> ResolveFrame(IReadOnlyList<SceneGameEvent> events, string mapName)
    {
        ArgumentNullException.ThrowIfNull(events);

        List<HudGameEvent> resolved = [];

        foreach (SceneGameEvent fired in events)
        {
            if (!VguiHud.ListensFor.Contains(fired.Name))
            {
                continue;
            }

            EventWorld world = fired.World
                ?? throw new ArgumentException($"`{fired.Name}` at tick {fired.Tick} was read by no host and carries no world.", nameof(events));

            resolved.Add(new HudGameEvent(
                fired, world.CurTime, world.Players, world.LocalPlayer, world.Rules, $"maps/{mapName}.bsp", fired.Vision ?? 0)
            {
                Resource = world.Resource, Teams = world.Teams,
            });
        }

        return resolved;
    }

    /// <summary>The recording server's tick interval, or TF2's when the demo does not say.</summary>
    internal static float Interval(float secondsPerTick) =>
        secondsPerTick > 0f ? secondsPerTick : PlaybackClock.DefaultIntervalPerTick;
}
