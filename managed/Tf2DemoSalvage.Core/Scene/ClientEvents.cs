using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The client's temp entity queue: `CL_QueueEvent` (`engine.dll` x64 `0x1801f9bc0`, B415) and `CL_FireEvents`
/// (`0x1800905d0`), which the client runs as `engine->FireEvents()` at the end of `OnRenderStart`, after the entities are
/// simulated (`cdll_client_int.cpp:2215`).
/// </summary>
/// <remarks>
/// An event fires at <c>cl.GetTime() + delay</c>, plus `GetClientInterpAmount()` when more than one client plays or a demo
/// plays back — always, here. `CL_FireEvents` walks the queue in arrival order and fires each event whose
/// `fire_delay` is 0 or has come (`GetTime() &gt;= fire_delay`, read `fVar10 &lt; fire_delay` skips at `0x18009081a`), keeping
/// the rest. Below sign-on state 6 it fires nothing and frees every queued event.
/// </remarks>
public sealed class ClientEvents
{
    private readonly List<(float FireDelay, DecodedTempEntity Effect, int Tick)> _events = [];

    /// <summary>`CL_QueueEvent`: holds an event to fire an interpolation window after <paramref name="now"/>.</summary>
    /// <param name="effect">The decoded event; its <see cref="DecodedTempEntity.DelaySeconds"/> is the wire's delay.</param>
    /// <param name="now">`cl.GetTime()` as the packet is read: the whole client tick, since the client is in simulation.</param>
    /// <param name="interpolation">`GetClientInterpAmount()`.</param>
    /// <param name="tick">
    /// The tick its fire time falls in, handed back when it fires — not the engine's: a record's stamp, so the frame that
    /// happens to fire it does not decide it (D283 group G).
    /// </param>
    public void Queue(DecodedTempEntity effect, float now, float interpolation, int tick = 0)
    {
        ArgumentNullException.ThrowIfNull(effect);
        float fireDelay = now + effect.DelaySeconds;
        fireDelay += interpolation;
        _events.Add((fireDelay, effect, tick));
    }

    /// <summary>`CL_FireEvents`: fires every due event in arrival order and keeps the rest.</summary>
    /// <param name="now">`cl.GetTime()` at the render: the client tick plus its remainder.</param>
    /// <param name="fullyConnected">Sign-on state 6; below it the queue is emptied and nothing fires.</param>
    /// <param name="state">What <paramref name="fire"/> reads, so a static lambda allocates nothing per frame.</param>
    /// <param name="fire">The event's `PostDataUpdate`, handed the tick it was queued with.</param>
    /// <typeparam name="TState">The receiver's type.</typeparam>
    public void RunDue<TState>(float now, bool fullyConnected, TState state, Action<TState, DecodedTempEntity, int> fire)
    {
        ArgumentNullException.ThrowIfNull(fire);
        if (!fullyConnected)
        {
            _events.Clear();
            return;
        }

        int kept = 0;
        for (int i = 0; i < _events.Count; i++)
        {
            (float fireDelay, DecodedTempEntity effect, int tick) = _events[i];
            if (fireDelay != 0f && now < fireDelay)
            {
                _events[kept++] = _events[i];
                continue;
            }

            fire(state, effect, tick);
        }

        _events.RemoveRange(kept, _events.Count - kept);
    }
}
