using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// A tracer's near-miss whiz — `FX_TracerSound( vecStart, vecEnd, TRACER_TYPE_DEFAULT )`, which `ParticleTracerCallback`
/// runs for every TF tracer because `FireBullet` asks for the whiz (`fx_tracer.cpp:173`, `tf_player_shared.cpp:10605`).
/// </summary>
/// <remarks>
/// <code>
/// listener = MainViewOrigin(), lowered along LISTENER_HEIGHT (24) to where the bullet's ray passes it
/// if ( curtime &lt; m_nextWhizTime ) return;                       // one whiz per 0.1 s, for everything
/// if ( CalcDistanceSqrToLineSegment( listener, start, end ) &gt;= 24² ) return;
/// EmitSound( "Bullets.DefaultNearmiss" ) at start, CHAN_STATIC;  m_nextWhizTime = curtime + 0.1
/// </code>
/// </remarks>
public static class TracerWhiz
{
    /// <summary>The script played.</summary>
    public const string Sound = "Bullets.DefaultNearmiss";

    /// <summary>`g_BulletWhiz`'s wait before the next whiz, `RandomFloat( 0.1, 0.1 )`.</summary>
    public const double CooldownSeconds = 0.1d;

    /// <summary>`flWhizDist` for the default tracer.</summary>
    private const float Distance = 24f;

    /// <summary>`LISTENER_HEIGHT`.</summary>
    private const float ListenerHeight = 24f;

    /// <summary>The whiz itself, emitted from the tracer's start (`EmitSound( SOUND_FROM_WORLD, CHAN_STATIC, … &amp;start )`).</summary>
    /// <param name="tick">When the tracer is made.</param>
    /// <param name="at">The tracer's start.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <param name="order">Its shot's temp entity and bullet: `FX_TracerSound` runs inside `FX_FireBullets` (B505).</param>
    /// <returns>The sound, or null when the script is not loaded.</returns>
    public static SceneSound? SoundAt(
        int tick, (float X, float Y, float Z) at, IReadOnlyDictionary<string, SoundScriptEntry> scripts, ClientSoundOrder order)
    {
        ArgumentNullException.ThrowIfNull(scripts);

        if (!scripts.TryGetValue(Sound, out SoundScriptEntry entry) || entry.Waves.Count == 0)
        {
            return null;
        }

        UniformRandomStream random = new();
        random.SetSeed(ImpactSounds.SeedFor(tick));
        // `C_BaseEntity::GetParametersForSound( pszSoundName, params, NULL )` resolves it, not being emitted, so no wave is
        // cleared, and `enginesound->EmitSound` plays the resolved wave without passing `EmitSoundByHandle`
        // (`FX_TracerSound`, `clientsideeffects_test.cpp:211-289`; B785).
        return ExplosionSounds.FromWorldAt(entry, random, tick, at, emitted: false) with { Order = order };
    }

    /// <summary>Whether a tracer from <paramref name="start"/> to <paramref name="end"/> passes close enough to whiz.</summary>
    /// <param name="start">The tracer's start.</param>
    /// <param name="end">Its end.</param>
    /// <param name="eye">`MainViewOrigin()`.</param>
    /// <returns>True when it passes within 24 units of the listener.</returns>
    public static bool Hears(Vector3 start, Vector3 end, Vector3 eye)
    {
        // `IntersectRayWithRay( bullet, listener, s, t )`: where along the listener's downward segment the bullet's line
        // passes nearest, clamped to it.
        Vector3 bullet = end - start;
        Vector3 down = new(0f, 0f, -ListenerHeight);
        Vector3 across = start - eye;

        float a = Vector3.Dot(bullet, bullet);
        float b = Vector3.Dot(bullet, down);
        float c = Vector3.Dot(down, down);
        float d = Vector3.Dot(bullet, across);
        float e = Vector3.Dot(down, across);
        float denominator = (a * c) - (b * b);

        float t = denominator > 1e-6f ? ((a * e) - (b * d)) / denominator : 0f;
        Vector3 listener = eye + (down * Math.Clamp(t, 0f, 1f));

        // `CalcDistanceSqrToLineSegment( listener, start, end )`.
        float along = a > 0f ? Math.Clamp(Vector3.Dot(listener - start, bullet) / a, 0f, 1f) : 0f;

        return Vector3.DistanceSquared(listener, start + (bullet * along)) < Distance * Distance;
    }
}

/// <summary>
/// **The whiz decision and `g_BulletWhiz`'s 0.1 s wait, one per deck that hears** (B876 fix 11, D270): a played frame, a seek's
/// pre-roll (its light ticks under the demo's camera, its window under the viewer's) and the checkpoint pass all ask through
/// one of these, so the wait a seek lands with is the playthrough's; the landing hands the pre-roll's to the played frames
/// (`SoundPresenter.AdoptDeck`), and a checkpoint keeps the demo camera's (`SavedDeals.Whiz`).
/// </summary>
public sealed class TracerWhizGate
{
    /// <summary>`g_BulletWhiz.m_nextWhizTime`, in demo seconds.</summary>
    private double _nextSeconds;

    /// <summary>The client's run time, in ticks, a whiz was last asked about, so a seek back can reset the wait.</summary>
    private double _lastAsked;

    /// <summary>A tracer's near-miss whiz, when it passes the listener and none has played in the last 0.1 s.</summary>
    /// <param name="timeline">The demo, whose client clocks the wait runs on; null runs on the tick.</param>
    /// <param name="tick">When the tracer is made.</param>
    /// <param name="from">Its start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="eye">`MainViewOrigin()`.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <param name="order">Its shot's temp entity and bullet.</param>
    /// <returns>The whiz, or null.</returns>
    public SceneSound? Ask(
        DemoTimeline? timeline,
        int tick,
        (float X, float Y, float Z) from,
        (float X, float Y, float Z) to,
        Vector3 eye,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        ClientSoundOrder order)
    {
        // `gpGlobals->curtime` for the check and the set (`FX_TracerSound`, clientsideeffects_test.cpp:262,288): the
        // client's curtime, which a server pause holds and a slam moves (B880 review 14, items 1 and 5).
        double interval = timeline?.IntervalPerTick ?? (1f / 66f);
        double now = (timeline?.CurTickAt(tick) ?? tick) * interval;

        // A seek back is the client's RUN time going back, not curtime: a slam's back-step leaves the timer set, as the
        // engine's static does, so no whiz plays until curtime passes it again.
        double ran = timeline?.ClientTickAt(tick) ?? tick;

        if (ran < _lastAsked)
        {
            // A seek back: the timer belongs to a future this playback has not reached.
            _nextSeconds = 0d;
        }

        _lastAsked = ran;

        Vector3 start = new(from.X, from.Y, from.Z);

        if (now < _nextSeconds || !TracerWhiz.Hears(start, new Vector3(to.X, to.Y, to.Z), eye))
        {
            return null;
        }

        SceneSound? whiz = TracerWhiz.SoundAt(tick, from, scripts, order);

        _nextSeconds = now + TracerWhiz.CooldownSeconds;

        return whiz;
    }

    /// <summary>The wait and the last time asked, copied.</summary>
    /// <returns>The copy.</returns>
    public SavedWhiz Save() => new(_nextSeconds, _lastAsked);

    /// <summary>Puts a copy back; null is a client that has heard no whiz.</summary>
    /// <param name="saved">The copy, or null.</param>
    public void Restore(SavedWhiz? saved) => (_nextSeconds, _lastAsked) = saved is { } kept ? (kept.NextSeconds, kept.LastAsked) : (0d, 0d);
}

/// <summary>A <see cref="TracerWhizGate"/>'s state (B876 fix 11).</summary>
/// <param name="NextSeconds">`m_nextWhizTime`, demo seconds.</param>
/// <param name="LastAsked">The client run time last asked about, in ticks.</param>
public readonly record struct SavedWhiz(double NextSeconds, double LastAsked);
