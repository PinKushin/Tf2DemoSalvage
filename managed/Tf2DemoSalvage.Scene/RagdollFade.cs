using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// When a corpse stops being drawn — <c>C_TFRagdoll::ClientThink</c>'s fade, per corpse (B315).
/// </summary>
/// <remarks>
/// **The rule is not "a corpse lasts <c>cl_ragdoll_fade_time</c>", and reading only where the timer
/// is set says that it is.** `CreateTFRagdoll` ends with
/// <c>StartFadeOut( cl_ragdoll_fade_time.GetFloat() )</c> (`c_tf_player.cpp:869`), the convar
/// defaults to 15, and that looks like the answer. The think is where it lives:
///
/// <code>
/// if ( IsRagdollVisible() )
/// {
///     …
///     StartFadeOut( cl_ragdoll_fade_time.GetFloat() * 0.33f );
///     return;
/// }
///
/// if ( m_fDeathTime &lt; gpGlobals-&gt;curtime ) { EndFadeOut(); return; }
/// </code>
///
/// `c_tf_player.cpp:1532-1553`, with `StartFadeOut` at `:1624` writing
/// <c>m_fDeathTime = gpGlobals-&gt;curtime + fDelay</c>. Read-from-source. The timer is re-armed at a
/// THIRD of the convar on every think the corpse is visible, and the branch RETURNS before the
/// expiry test — so a corpse being looked at never expires, and one that has left view goes 4.95
/// seconds later.
///
/// **Why the viewer needs this and not merely the entity's lifetime.** The server keeps one ragdoll
/// per player and removes it only when that player next dies (`UTIL_Remove`,
/// `tf_player.cpp:15602`), so an entity-lifetime window puts far more bodies on the map than TF2
/// ever shows: 57 simultaneously undeleted against a twelve-player roster, measured on
/// `serveme-627619-stv-2026-08-07` with the `corpses` probe.
///
/// **Visibility is asked of the previous frame, which is the engine's own arrangement rather than
/// an approximation of it** — the same argument `EntityModels.PosedEntities` already makes for the
/// interpolation list: `IsVisible()` reports the last render, and the cull runs after the view while
/// sampling runs before it.
/// </remarks>
/// <param name="intervalPerTick">
/// Seconds per tick, so a corpse's creation can be placed on the playback clock.
/// </param>
public sealed class RagdollFade(float intervalPerTick)
{
    /// <summary>
    /// How long a corpse nobody ever looks at lasts: `cl_ragdoll_fade_time`, the watcher's own, as each `StartFadeOut` reads it
    /// (B975).
    /// </summary>
    public float FadeTime { get; set; } = SceneRagdoll.DefaultFadeTime;

    /// <summary>How long a corpse lasts after leaving view.</summary>
    /// <remarks>
    /// **`* 0.33f`, carried rather than rounded to a third.** 15 × 0.33 is 4.95. Writing 5 would be
    /// tidying up an engine constant, which is the same class of change as rounding a clamp — and
    /// the multiplication is what the engine writes, twice (`:1537` and `:1544`).
    /// </remarks>
    private float AfterLeavingViewSeconds => FadeTime * 0.33f;

    /// <summary>Seconds per tick, as the recording server ran.</summary>
    /// <remarks>
    /// Published so a caller working in ticks can reach the playback clock without holding a second
    /// copy of the rate — <c>docs/memory/instrument-bugs-outnumber-decoder-bugs.md#one-camera-or-the-cull-lies</c> is the same rule about a
    /// value derived twice.
    /// </remarks>
    public float IntervalPerTick => intervalPerTick;

    /// <summary>`iFadeSpeed` (`c_tf_player.cpp:1516`): the alpha a forced fade takes off a second.</summary>
    private const float ForcedPerSecond = 600f;

    /// <summary>
    /// `cl_ragdoll_forcefade`, off as shipped: a corpse drops its decals and fades out as soon as it is seen
    /// (`c_tf_player.cpp:1510-1545`).
    /// </summary>
    public bool Forced { get; set; }

    /// <summary>`GetRenderColor().a` of a corpse a forced fade has begun on; null for any other.</summary>
    /// <param name="corpse">The corpse, already asked of <see cref="Gone"/> this frame.</param>
    /// <returns>Its alpha.</returns>
    public byte? AlphaOf(SceneRagdoll corpse) =>
        _fading.TryGetValue((corpse.EntityIndex, corpse.Serial), out (int Alpha, double At, bool Seen) fading) ? (byte)fading.Alpha : null;

    /// <summary>`iAlpha = MAX( iAlpha - ( iFadeSpeed * gpGlobals->frametime ), 0 )` into an int (`c_tf_player.cpp:1518`).</summary>
    private static int Faded(int alpha, double seconds) =>
        Math.Clamp((int)(alpha - (ForcedPerSecond * (float)seconds)), 0, byte.MaxValue);

    /// <summary>Whether this corpse has expired and must not be drawn.</summary>
    /// <param name="corpse">The corpse.</param>
    /// <param name="seconds">Playback time now.</param>
    /// <param name="visible">Whether it was visible on the previous frame.</param>
    /// <param name="createdSeconds">
    /// When it was made, on the same clock as <paramref name="seconds"/>: `gpGlobals->curtime` at `CreateTFRagdoll`, the
    /// client's clock a server pause holds (B880 review 14, item 1); null for its first tick on the demo's.
    /// </param>
    /// <returns>True once it is gone, and it does not come back.</returns>
    /// <remarks>
    /// **Expiry is permanent because `EndFadeOut` destroys the entity** — `ClearRagdoll`,
    /// `SetRenderMode( kRenderNone )`, `DestroyBoneAttachments` (`:1634-1640`). A corpse that
    /// returned when the camera turned back towards it would flicker every time a viewer panned
    /// across a spot where somebody had died. Only <see cref="Rewound"/> brings one back, and only
    /// because this project can seek where the client could not (D131).
    /// </remarks>
    /// <param name="frameAge">
    /// How long it has been there by the clock `gpGlobals->frametime` steps, which a forced fade counts by; null for its age on
    /// <paramref name="seconds"/>.
    /// </param>
    /// <param name="limpSeconds">
    /// When its death animation ended and it became a ragdoll, on the same clock: `StartFadeOut` again
    /// (`c_tf_player.cpp:1056`, B978). Null for one that plays none, or is still playing it.
    /// </param>
    public bool Gone(
        SceneRagdoll corpse, double seconds, bool visible, double? createdSeconds = null, double? frameAge = null, double? limpSeconds = null)
    {
        (int, int) key = (corpse.EntityIndex, corpse.Serial);
        double created = createdSeconds ?? (corpse.FirstTick * intervalPerTick);
        double age = frameAge ?? (seconds - created);

        if (_expired.Contains(key))
        {
            return true;
        }

        // `if ( m_bFadingOut == true )`, before it asks whether it is seen, and whatever the convar says by now.
        if (_fading.TryGetValue(key, out (int Alpha, double At, bool Seen) fading))
        {
            int alpha = age > fading.At ? Faded(fading.Alpha, age - fading.At) : fading.Alpha;
            bool drawn = age > fading.At;
            _fading[key] = (alpha, age, fading.Seen || (drawn && visible));

            return (alpha == 0 || (drawn && !fading.Seen && !visible)) && _expired.Add(key);
        }

        // **One the convar was on for from the start has been fading since it was made**, whenever it is first asked of: seen at
        // its first think it began there, and unseen it went there, as `StartFadeOut` sets no time under the convar and
        // `m_fDeathTime` is still the constructor's −1. So a seek finds it as faded as playing to there would (D270).
        // **Whether a new one is in view is known only once it has been drawn** (B385), so an unseen one goes a frame late.
        if (Forced && !_deathTimes.ContainsKey(key))
        {
            int alpha = Faded(byte.MaxValue, age);
            _fading[key] = (alpha, age, Seen: false);

            return alpha == 0 && _expired.Add(key);
        }

        if (Forced && visible)
        {
            _fading[key] = (byte.MaxValue, age, Seen: true);
            return false;
        }

        // **`StartFadeOut( cl_ragdoll_fade_time.GetFloat() )` at the end of `CreateTFRagdoll`, so
        // the clock starts when the corpse was CREATED and not when this viewer first asked about
        // it.** Seeding it from the first call instead would hand a fresh fifteen seconds to every
        // corpse the moment you scrubbed to it, which is a thing the engine cannot do and would
        // make a body's lifetime depend on where the viewer had been looking.
        if (!_deathTimes.TryGetValue(key, out double deathTime))
        {
            deathTime = created + corpse.FadeTime;
            _deathTimes[key] = deathTime;
        }

        if (limpSeconds is { } limp && _limp.Add(key))
        {
            deathTime = limp + FadeTime;
            _deathTimes[key] = deathTime;
        }

        if (visible)
        {
            _deathTimes[key] = seconds + AfterLeavingViewSeconds;

            // **The engine's `return`, and it is the whole reason a watched corpse persists.**
            // Removing it does NOT redden `Gone_ForACorpseWatchedThroughout_IsNeverTrue` — watching
            // from before the timer expires re-arms it ahead of the clock on every call, so the
            // stale check never fires. `Gone_ForACorpseFirstSeenAfterItsUnseenTimer_IsFalse` is the
            // one that fails, and it is the only one that does.
            return false;
        }

        if (deathTime >= seconds)
        {
            return false;
        }

        _expired.Add(key);

        return true;
    }

    /// <summary>Forgets every corpse, because the clock jumped backwards.</summary>
    /// <remarks>
    /// **The one place this and the engine part company, and D131 names why**: state that survives
    /// across frames is wrong the moment the clock runs backwards, which is a case the client does
    /// not have. A rewind rebuilds everything for the same reason. Without
    /// it, scrubbing back past a death shows a map missing every body it showed the first time.
    /// </remarks>
    public void Rewound()
    {
        _deathTimes.Clear();
        _expired.Clear();
        _fading.Clear();
        _limp.Clear();
    }

    /// <summary>
    /// When each corpse expires, keyed by slot AND serial.
    /// </summary>
    /// <remarks>
    /// **The serial is not decoration.** Corpses reuse entity slots briskly, so a key of the index
    /// alone would hand a fresh corpse its predecessor's timer — and, once that had run, expire it
    /// on the frame it appeared.
    /// </remarks>
    private readonly Dictionary<(int Index, int Serial), double> _deathTimes = [];

    private readonly HashSet<(int Index, int Serial)> _expired = [];

    /// <summary>Those whose fade has been started again at the end of their death animation.</summary>
    private readonly HashSet<(int Index, int Serial)> _limp = [];

    /// <summary>`m_bFadingOut` and the alpha it has fallen to, its age when last stepped, and whether it has been seen in view.</summary>
    private readonly Dictionary<(int Index, int Serial), (int Alpha, double At, bool Seen)> _fading = [];
}
