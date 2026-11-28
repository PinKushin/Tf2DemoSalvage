using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// How far the engine's playback clock lags the demo's at each tick, against the first snapshot's (B880 review 10).
/// </summary>
/// <remarks>
/// **The engine plays a demo on the SERVER's clock.** Each packet's <c>net_Tick</c> runs
/// <c>CClockDriftMgr::SetServerTick</c> (engine.dll x64, PE stamp <c>0x6AC41507</c>, <c>0x180165fa0</c>), which sets the
/// client tick to the packet's tick whenever clock correction is off — a fresh game or after <c>disconnect</c> (B876
/// session 5d, <em>decompile</em>) — and the tick then counts up one per host tick until the next packet. So the frame
/// at demo tick <c>d</c> draws at server time <c>s_P + (d − d_P)</c>, P the newest packet read, and every interpolation
/// history is stamped with a server-axis time (<c>GetLastChangeTime</c>, <c>c_baseentity.cpp:5964-5991</c>).
///
/// This project's playback clock is the demo's. A stamp is carried onto it at ONE offset — the first snapshot's,
/// <c>d₀ − s₀</c> — so spans between entries are the engine's (server ticks), and the frame's target is moved back by
/// this lag, <c>(d_P − s_P) − (d₀ − s₀)</c>, which is exactly the engine's render time on the same axis. A SourceTV
/// recording keeps the two clocks a fixed distance apart (<c>z1800</c>: one offset over 14,386 snapshots), so its lag is
/// 0 until the server pauses; a POV recording's moves by a tick or two with most packets (<c>tf2-2026-pub-pov-clean</c>:
/// 12,162 changes over 27,478 snapshots), and both jump where the server's clock stopped and the demo's ran
/// (<c>cp_gullywash_f9</c>: +1,416 once). <em>Measured</em> with the <c>tick-offset</c> probe.
/// </remarks>
public sealed class ClientClock
{
    private readonly List<int> _ticks = [];
    private readonly List<int> _lags = [];

    /// <summary>A clock that never lags: a track built without a recording, or a recording whose clocks never part.</summary>
    public static ClientClock None { get; } = new();

    /// <summary>Records the lag from a demo tick on: the snapshot read there set the client tick.</summary>
    /// <param name="demoTick">The demo tick of the packet.</param>
    /// <param name="lag">Its <c>(demo − server)</c> less the first snapshot's.</param>
    /// <remarks>Ticks arrive in order; a packet stamped below the newest (B881) is read after it and so counts from it.
    /// The last packet at a tick sets the clock, as the frame reading them all is left with the last <c>net_Tick</c>.</remarks>
    internal void Note(int demoTick, int lag)
    {
        if (_ticks.Count > 0 && demoTick <= _ticks[^1])
        {
            _lags[^1] = lag;
            return;
        }

        if ((_lags.Count == 0 ? 0 : _lags[^1]) != lag)
        {
            _ticks.Add(demoTick);
            _lags.Add(lag);
        }
    }

    /// <summary>The lag in ticks for the frame drawing a moment: the newest packet at or before its whole tick.</summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The lag, 0 before the first change.</returns>
    public int LagAt(double tick)
    {
        int index = _ticks.BinarySearch((int)Math.Floor(tick));

        index = index >= 0 ? index : ~index - 1;
        return index < 0 ? 0 : _lags[index];
    }
}
