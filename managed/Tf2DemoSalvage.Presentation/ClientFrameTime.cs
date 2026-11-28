using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The client's time for a frame: whether it runs, the moment it draws, and the demo time it covered.</summary>
/// <param name="Running">Whether the client's time runs: the transport plays and the recording's server is not paused.</param>
/// <param name="Tick">The moment drawn: <c>gpGlobals->curtime</c> on the demo's clock.</param>
/// <param name="DemoSeconds"><c>gpGlobals->frametime</c>: zero while the client's time stands.</param>
/// <remarks>
/// **A server pause is the viewer's pause to every client-side consumer** (B880 review 13b, item 2), so it is fed through
/// the values the viewer's own pause (B399) already sets: `Playing` (no interpolation, the frame-start bookkeeping, the
/// effects' paused branches) and the demo frame time (`FrameModels.Paused`, so no cycle advance or animation event; the
/// client sounds; the exposure; the chase camera's easing). *Read* (engine.dll x64 PE stamp <c>0x6AC41507</c>):
/// `GetFrameTime` (<c>0x1800a4040</c>) returns 0 while `cl.IsPaused()`, and `GetTime` (<c>0x1800a4320</c>) adds the tick
/// remainder only when the flag at +0x8c64 (`insimulation`) is clear — the paused client never enters simulation, so its
/// curtime is the whole tick.
/// </remarks>
public readonly record struct ClientFrameTime(bool Running, double Tick, double DemoSeconds)
{
    /// <summary>The client's time for a frame of the transport.</summary>
    /// <param name="timeline">The open demo, or null.</param>
    /// <param name="playing">Whether the transport plays.</param>
    /// <param name="tick">The transport's moment, fraction included.</param>
    /// <param name="seconds">The frame's real duration.</param>
    /// <returns>The client's time.</returns>
    public static ClientFrameTime Of(DemoTimeline? timeline, bool playing, double tick, double seconds)
    {
        bool serverPaused = timeline?.ServerPausedAt(tick) == true;
        bool running = playing && !serverPaused;

        return new ClientFrameTime(running, serverPaused ? Math.Floor(tick) : tick, running ? seconds : 0d);
    }
}
