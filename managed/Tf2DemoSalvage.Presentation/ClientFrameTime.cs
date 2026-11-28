using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The client's time for a frame: whether it runs, the moment it draws, and the demo time it covered.</summary>
/// <param name="Running">Whether the client's time runs: the transport plays and the recording's server is not paused.</param>
/// <param name="Tick">The moment drawn: <c>gpGlobals->curtime</c> on the demo's clock.</param>
/// <param name="DemoSeconds"><c>gpGlobals->frametime</c>: zero while the client's time stands.</param>
/// <param name="ClientTick">
/// <c>gpGlobals->curtime</c> in ticks on the client's own clock (<see cref="DemoTimeline.ClientTickAt"/>): what every
/// client-side consumer measures elapsed time on (B880 review 14, item 1).
/// </param>
/// <remarks>
/// **A server pause is the viewer's pause to every client-side consumer** (B880 review 13b, item 2), so it is fed through
/// the values the viewer's own pause (B399) already sets: `Playing` (no interpolation, the frame-start bookkeeping, the
/// effects' paused branches) and the demo frame time (`FrameModels.Paused`, so no cycle advance or animation event; the
/// client sounds; the exposure; the chase camera's easing). *Read* (engine.dll x64 PE stamp <c>0x6AC41507</c>):
/// `GetFrameTime` (<c>0x1800a4040</c>) returns 0 while `cl.IsPaused()`, and `_Host_RunFrame` sets `insimulation =
/// IsPaused()` (<c>0x1801a6662</c>-<c>0x1801a6670</c>, in <c>0x1801a5eb0</c>) just before `GetTime`
/// (<c>0x1800a4320</c>), which adds the tick remainder only when `insimulation` is clear — so a paused frame's curtime is
/// the whole tick. **`IsPaused` includes the demo player's own pause** (B880 review 14, item 8): <c>0x1800a47c0</c> is
/// true on `m_bPaused` (+0x1bc) or on `demoplayer->IsPlaybackPaused()` (vtable +0x38 of <c>[0x180524e88]</c>, the object
/// `demo_pause` calls `PausePlayback` on at +0x68, <c>0x180076810</c>), so under `demo_pause` too the moment is the
/// whole tick.
/// </remarks>
public readonly record struct ClientFrameTime(bool Running, double Tick, double DemoSeconds, double ClientTick)
{
    /// <summary>The client's time for a frame of the transport.</summary>
    /// <param name="timeline">The open demo, or null.</param>
    /// <param name="playing">Whether the transport plays.</param>
    /// <param name="tick">The transport's moment, fraction included.</param>
    /// <param name="seconds">The frame's real duration.</param>
    /// <returns>The client's time.</returns>
    public static ClientFrameTime Of(DemoTimeline? timeline, bool playing, double tick, double seconds)
    {
        bool running = playing && timeline?.ServerPausedAt(tick) != true;
        double drawn = running ? tick : Math.Floor(tick);

        return new ClientFrameTime(running, drawn, running ? seconds : 0d, timeline?.ClientTickAt(drawn) ?? drawn);
    }
}
