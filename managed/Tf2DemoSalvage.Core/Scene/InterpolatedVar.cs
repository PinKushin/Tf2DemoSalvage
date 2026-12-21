using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One registered variable's interpolation history as the engine keeps it: `CInterpolatedVarArrayBase`
/// (`interpolatedvar.h:436-575`), a short list newest first, appended by `NoteChanged`, read by `Interpolate`, and pruned by
/// both (D283).
/// </summary>
/// <remarks>
/// <para>
/// **The engine's list.** It holds what the engine holds at this frame, so a seek restores a copy (`Copy`,
/// `interpolatedvar.h:1157-1197`) rather than searching a longer list.
/// </para>
/// <para>
/// Times are `float`, as the engine's `changetime`, `curtime` and `interpolation_amount` are, and "identical" is `memcmp`
/// (`interpolatedvar.h:22-23`, `:636`), so `-0` and `0` differ. An entry is <see cref="Width"/> floats; the per-component
/// blend is <see cref="LatchedComponent"/>, the template's per-type `Lerp` choice (`animationlayer.h:111-170`), and an
/// <see cref="Angles"/> variable takes QAngle's quaternion `Lerp` (`AngleLerp`).
/// </para>
/// </remarks>
/// <param name="width">`m_nMaxCount`: the floats in one entry.</param>
public sealed class InterpolatedVar(int width)
{
    /// <summary><c>EXTRA_INTERPOLATION_HISTORY_STORED</c>, <c>interpolatedvar.h:41</c>.</summary>
    public const float ExtraHistory = 0.05f;

    /// <summary><c>cl_extrapolate_amount</c>'s default, 0.25.</summary>
    public const float ExtrapolateAmount = 0.25f;

    /// <summary>The engine's changetime epsilon (`interpolatedvar.h:711`, `:844`, `:856`).</summary>
    private const float ChangeEpsilon = 0.0001f;

    /// <summary>The entries, newest first (`m_VarHistory`).</summary>
    private readonly List<(float ChangeTime, float[] Values)> _history = [];

    /// <summary>The array of an entry pruned since, for the next one: a latch adds one and prunes one.</summary>
    [StateCopy.NotCopied]
    private float[]? _spare;

    /// <summary>The floats the live array holds: the template's `COUNT`, which the constructor sets `m_nMaxCount` to.</summary>
    public int Width { get; } = Math.Max(1, width);

    /// <summary>`m_nMaxCount` (`interpolatedvar.h:1279-1299`): the floats an entry holds, compares and writes.</summary>
    public int MaxCount { get; private set; } = Math.Max(1, width);

    /// <summary>`m_bLooping`, one per element below <see cref="MaxCount"/>; all false until set.</summary>
    public ReadOnlySpan<bool> Looping => _looping;

    private bool[] _looping = new bool[Math.Max(1, width)];

    /// <summary>`SetLooping( looping, iArrayIndex )` (`interpolatedvar.h:1272-1276`).</summary>
    /// <param name="looping">Whether the element wraps.</param>
    /// <param name="index">The element, below <see cref="MaxCount"/>.</param>
    public void SetLooping(bool looping, int index) => _looping[index] = looping;

    /// <summary>
    /// `SetMaxCount` (`interpolatedvar.h:1279-1299`): at least 1; a change clears the looping flags and the last networked
    /// value and `Reset`s the history from the live value at <paramref name="curtime"/>.
    /// </summary>
    /// <param name="count">The new count.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="live">`m_pValue`.</param>
    public void SetMaxCount(int count, float curtime, ReadOnlySpan<float> live)
    {
        bool changed = count != MaxCount;
        MaxCount = Math.Clamp(count, 1, Width);
        if (changed)
        {
            _looping = new bool[MaxCount];
            _lastNetworked = new float[MaxCount];
            Reset(curtime, live);
        }
    }

    /// <summary>`INTERPOLATE_LINEAR_ONLY` in `m_fType`: never the spline (`interpolatedvar.h:851`).</summary>
    public bool LinearOnly { get; init; }

    /// <summary>
    /// A `QAngle` variable (`m_iv_angRotation`, `c_baseentity.cpp:906`): <see cref="Width"/> 3, blended as one angle by
    /// `Lerp&lt;QAngle&gt;` (`mathlib.h:663`), never splined (`lerp_functions.h:103-108`).
    /// </summary>
    public bool Angles { get; init; }

    /// <summary>`m_LastNetworkedTime`: `g_flLastPacketTimestamp` when a latch last noted the networked value (`:619-624`).</summary>
    public float LastNetworkedTime { get; private set; }

    /// <summary>`m_LastNetworkedValue`.</summary>
    private float[] _lastNetworked = new float[Math.Max(1, width)];

    /// <summary>`RestoreToLastNetworked` (`interpolatedvar.h:681-686`): the live value back to the last networked one.</summary>
    /// <param name="live">`m_pValue`.</param>
    public void RestoreToLastNetworked(Span<float> live) => _lastNetworked.AsSpan(0, Math.Min(live.Length, MaxCount)).CopyTo(live);

    /// <summary>The entries held.</summary>
    public int Count => _history.Count;

    /// <summary>An entry's `changetime`.</summary>
    /// <param name="index">0 is the newest.</param>
    /// <returns>The changetime.</returns>
    public float ChangeTimeAt(int index) => _history[index].ChangeTime;

    /// <summary>An entry's values, writable as the engine's are (`CheckForLayerChanges` rewrites history in place).</summary>
    /// <param name="index">0 is the newest.</param>
    /// <returns>The entry's own array.</returns>
    public float[] ValuesAt(int index) => _history[index].Values;

    /// <summary>`Reset()` (`interpolatedvar.h:740-751`): the history cleared, then three entries of the value at curtime.</summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="value">`m_pValue`.</param>
    public void Reset(float curtime, ReadOnlySpan<float> value)
    {
        _history.Clear();

        for (int copy = 0; copy < 3; copy++)
        {
            AddToHead(curtime, value, flushNewer: false);
        }

        value[..Math.Min(value.Length, MaxCount)].CopyTo(_lastNetworked);
    }

    /// <summary>
    /// `NoteChanged` (`interpolatedvar.h:627-671`): appends the value at <paramref name="changeTime"/> whether or not it
    /// differs, notes it as the last networked value if asked, then prunes against <paramref name="curtime"/>.
    /// </summary>
    /// <param name="curtime">`gpGlobals->curtime`, the prune's clock.</param>
    /// <param name="changeTime">The sample's time: the entity's anim or simulation time.</param>
    /// <param name="interpolation">`interpolation_amount`.</param>
    /// <param name="value">`m_pValue`.</param>
    /// <param name="lastPacketTimestamp">`g_flLastPacketTimestamp`, or null for `INTERPOLATE_OMIT_UPDATE_LAST_NETWORKED`.</param>
    /// <returns>Whether the value differs from the newest entry before it ("differs"), true for an empty history.</returns>
    public bool NoteChanged(float curtime, float changeTime, float interpolation, ReadOnlySpan<float> value, float? lastPacketTimestamp)
    {
        value = value[..Math.Min(value.Length, MaxCount)];
        bool differs = _history.Count == 0 || !SameBits(value, _history[0].Values);

        AddToHead(changeTime, value, flushNewer: true);

        if (lastPacketTimestamp is { } timestamp)
        {
            // NoteLastNetworkedValue (`:619-624`).
            value.CopyTo(_lastNetworked);
            LastNetworkedTime = timestamp;
        }

        RemoveEntriesPreviousTo(curtime - interpolation - ExtraHistory);
        return differs;
    }

    /// <summary>`Interpolate( currentTime, interpolation_amount )` (`interpolatedvar.h:967-1059`).</summary>
    /// <param name="currentTime">The frame's interpolation time.</param>
    /// <param name="interpolation">`interpolation_amount`.</param>
    /// <param name="live">`m_pValue`, written when the history has an entry.</param>
    /// <param name="looping">`m_bLooping` per component; shorter (or empty) reads as not looping.</param>
    /// <param name="kinds">How each component blends; shorter (or empty) reads as <see cref="LatchedComponent.Curve"/>.</param>
    /// <param name="extrapolation">
    /// `CInterpolationContext::IsExtrapolationAllowed()` and `GetLastTimeStamp()`; null when no context allows it.
    /// </param>
    /// <returns>`noMoreChanges`.</returns>
    public bool Interpolate(
        float currentTime,
        float interpolation,
        Span<float> live,
        ReadOnlySpan<bool> looping,
        ReadOnlySpan<LatchedComponent> kinds,
        float? extrapolation)
    {
        float target = currentTime - interpolation;

        if (!Info(target, out InterpolationInfo info))
        {
            return info.NoMoreChanges;
        }

        List<(float ChangeTime, float[] Values)> history = _history;
        (int older, int newer, int oldest, bool hermite, float frac, bool noMoreChanges) = info;
        float[] start = history[older].Values;
        float[] end = history[newer].Values;
        int count = Math.Min(live.Length, MaxCount);

        if (hermite && !Angles)
        {
            // _Interpolate_Hermite with TimeFixup2_Hermite (interpolatedvar.h:1371-1458).
            float[] previous = history[oldest].Values;
            double dt1 = history[newer].ChangeTime - history[older].ChangeTime;
            double dt2 = history[older].ChangeTime - history[oldest].ChangeTime;

            for (int i = 0; i < count; i++)
            {
                bool loops = i < looping.Length && looping[i];

                live[i] = KindOf(kinds, i) switch
                {
                    LatchedComponent.Newer => end[i],
                    LatchedComponent.Linear => start[i] + ((end[i] - start[i]) * frac),
                    _ when loops => SceneMath.LoopingCurve(
                        SceneMath.Respace(previous[i], start[i], dt1, dt2, loops), start[i], end[i], frac),
                    _ => SceneMath.Curve(SceneMath.Respace(previous[i], start[i], dt1, dt2, loops), start[i], end[i], frac),
                };
            }

            ClampLayer(kinds, live);
        }
        else if (older == newer &&
            extrapolation is { } lastTimeStamp &&
            newer + 1 < history.Count &&
            history[newer + 1].ChangeTime != 0f &&
            interpolation > 0.000001f &&
            lastTimeStamp <= LastNetworkedTime)
        {
            // _Extrapolate (interpolatedvar.h:1345-1368): "the server is choking", so out to cl_extrapolate_amount.
            (float oldTime, float[] oldValues) = history[newer + 1];
            float newTime = history[newer].ChangeTime;

            if (Math.Abs(oldTime - newTime) < 0.001f || target <= newTime)
            {
                end.AsSpan(0, count).CopyTo(live);
            }
            else
            {
                // `Lerp( 1.0f + flExtrapolationAmount * divisor, oldVal, newVal )` (`:132-145`).
                float amount = Math.Min(target - newTime, ExtrapolateAmount);
                float divisor = 1f / (newTime - oldTime);
                float t = 1f + (amount * divisor);

                if (Angles)
                {
                    AngleLerp(t, oldValues, end, live);
                }
                else
                {
                    for (int i = 0; i < count; i++)
                    {
                        // A struct (an overlay, which states kinds) takes the template default, the newer entry (`:126-130`).
                        live[i] = kinds.IsEmpty ? oldValues[i] + ((end[i] - oldValues[i]) * t) : end[i];
                    }
                }
            }
        }
        else if (Angles && older != newer)
        {
            // `Lerp<QAngle>`, the hermite too: "Can't do hermite with QAngles" (`lerp_functions.h:103-108`).
            AngleLerp(frac, start, end, live);
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                live[i] = older == newer
                    ? end[i]
                    : KindOf(kinds, i) switch
                    {
                        LatchedComponent.Newer => end[i],
                        LatchedComponent.Curve when i < looping.Length && looping[i] => SceneMath.LoopingLerp(start[i], end[i], frac),
                        _ => start[i] + ((end[i] - start[i]) * frac),
                    };
            }

            ClampLayer(kinds, live);
        }

        RemoveEntriesPreviousTo(target - ExtraHistory);
        return noMoreChanges;
    }

    /// <summary>
    /// `GetDerivative_SmoothVelocity` (`interpolatedvar.h:1081-1147`): the rate of change at the frame's interpolation time.
    /// Between three entries, `_Derivative_Hermite_SmoothVelocity` (`:1491-1506`) lerps the two segments' slopes; it builds
    /// a `TimeFixup_Hermite` entry and never reads it, so the raw oldest entry is used. Out of data with extrapolation
    /// allowed and no packet for a whole interpolation amount, the last segment's slope, ramped to zero between one and two
    /// `cl_extrapolate_amount`s; otherwise `_Derivative_Linear` (`:1509-1530`), zero across under 0.0001 seconds.
    /// </summary>
    /// <param name="currentTime">The frame's time, `gpGlobals->curtime`.</param>
    /// <param name="interpolation">`m_InterpolationAmount`.</param>
    /// <param name="into">The velocity, one float per element.</param>
    /// <param name="extrapolation">`GetLastTimeStamp()` when the context allows extrapolation; null when it does not.</param>
    /// <remarks>
    /// An empty history leaves the engine's output unwritten, which its callers' uninitialized `Vector` then holds; here it
    /// is zero. A var with a reset history is never empty.
    /// </remarks>
    public void SmoothVelocity(float currentTime, float interpolation, Span<float> into, float? extrapolation)
    {
        int count = Math.Min(into.Length, MaxCount);
        into[..count].Clear();
        float target = currentTime - interpolation;
        if (!Info(target, out InterpolationInfo info))
        {
            return;
        }

        List<(float ChangeTime, float[] Values)> history = _history;
        if (info.Hermite)
        {
            (float oldestTime, float[] b) = history[info.Oldest];
            (float olderTime, float[] c) = history[info.Older];
            (float newerTime, float[] d) = history[info.Newer];
            for (int i = 0; i < count; i++)
            {
                float previous = (c[i] - b[i]) / (olderTime - oldestTime);
                float current = (d[i] - c[i]) / (newerTime - olderTime);
                into[i] = previous + ((current - previous) * info.Frac);
            }

            return;
        }

        int realOlder = info.Newer + 1;
        bool extrapolate = info.Newer == info.Older &&
            extrapolation is { } lastTimeStamp &&
            realOlder < history.Count &&
            history[realOlder].ChangeTime != 0f &&
            interpolation > 0.000001f &&
            lastTimeStamp <= target;

        if (!extrapolate)
        {
            DerivativeLinear(history[info.Older], history[info.Newer], into[..count]);
            return;
        }

        DerivativeLinear(history[realOlder], history[info.Newer], into[..count]);
        float diff = Math.Clamp(target - history[info.Newer].ChangeTime, 0f, ExtrapolateAmount * 2);
        if (diff > ExtrapolateAmount)
        {
            float scale = 1 - ((diff - ExtrapolateAmount) / ExtrapolateAmount);
            for (int i = 0; i < count; i++)
            {
                into[i] *= scale;
            }
        }
    }

    /// <summary>`_Derivative_Linear` (`interpolatedvar.h:1509-1530`).</summary>
    private static void DerivativeLinear((float ChangeTime, float[] Values) start, (float ChangeTime, float[] Values) end, Span<float> into)
    {
        if (Math.Abs(start.ChangeTime - end.ChangeTime) < ChangeEpsilon)
        {
            for (int i = 0; i < into.Length; i++)
            {
                into[i] = start.Values[i] * 0;
            }

            return;
        }

        float divisor = 1f / (end.ChangeTime - start.ChangeTime);
        for (int i = 0; i < into.Length; i++)
        {
            into[i] = (end.Values[i] - start.Values[i]) * divisor;
        }
    }

    /// <summary>`Copy` (`interpolatedvar.h:1157-1197`): the entries and the last networked time, for a snapshot.</summary>
    /// <returns>An independent copy.</returns>
    public InterpolatedVar Copy()
    {
        InterpolatedVar copy = new(Width)
        {
            LinearOnly = LinearOnly, Angles = Angles, LastNetworkedTime = LastNetworkedTime, _lastNetworked = [.. _lastNetworked],
            MaxCount = MaxCount, _looping = [.. _looping],
        };

        foreach ((float changeTime, float[] values) in _history)
        {
            copy._history.Add((changeTime, [.. values]));
        }

        return copy;
    }

    /// <summary>`GetInterpolationInfo` (`interpolatedvar.h:799-888`).</summary>
    /// <param name="target">`currentTime - interpolation_amount`.</param>
    /// <param name="info">The bracket.</param>
    /// <returns>False for an empty history.</returns>
    public bool Info(float target, out InterpolationInfo info)
    {
        List<(float ChangeTime, float[] Values)> history = _history;
        int older = -1, newer = -1;

        for (int index = 0; index < history.Count; index++)
        {
            older = index;
            float olderTime = history[index].ChangeTime;

            if (olderTime == 0f)
            {
                break;
            }

            if (target < olderTime)
            {
                newer = older;
                continue;
            }

            if (newer < 0)
            {
                info = new InterpolationInfo(older, older, -1, false, 0f, true);
                return true;
            }

            float newerTime = history[newer].ChangeTime;
            int oldest = -1;
            bool hermite = false, noMoreChanges = false;
            float frac = 0f;

            if (newerTime - olderTime > ChangeEpsilon)
            {
                frac = Math.Min((target - olderTime) / (newerTime - olderTime), 2f);

                if (!LinearOnly && older + 1 < history.Count)
                {
                    oldest = older + 1;
                    hermite = olderTime - history[oldest].ChangeTime > ChangeEpsilon;
                }

                noMoreChanges = newer == 0 && SameBits(history[newer].Values, history[older].Values) &&
                    (!hermite || SameBits(history[newer].Values, history[oldest].Values));
            }

            info = new InterpolationInfo(older, newer, oldest, hermite, frac, noMoreChanges);
            return true;
        }

        if (newer >= 0)
        {
            info = new InterpolationInfo(newer, newer, -1, false, 0f, false);
            return true;
        }

        info = new InterpolationInfo(older, older, -1, false, 0f, false);
        return older >= 0;
    }

    /// <summary>`ClearHistory` (`interpolatedvar.h:688-696`).</summary>
    internal void ClearHistory() => _history.Clear();

    /// <summary>`AddToHead` (`interpolatedvar.h:699-737`).</summary>
    /// <param name="changeTime">The entry's changetime.</param>
    /// <param name="values">The entry's values.</param>
    /// <param name="flushNewer">Drop every entry stamped after this one first; else insert in changetime order.</param>
    internal void AddToHead(float changeTime, ReadOnlySpan<float> values, bool flushNewer)
    {
        int slot = 0;

        if (flushNewer)
        {
            // The server may have moved the clock back: drop every entry stamped after this one.
            while (_history.Count > 0 && _history[0].ChangeTime + ChangeEpsilon > changeTime)
            {
                _history.RemoveAt(0);
            }
        }
        else
        {
            while (slot < _history.Count && _history[slot].ChangeTime > changeTime)
            {
                slot++;
            }
        }

        float[] entry = _spare is { } spare && spare.Length == MaxCount ? spare : new float[MaxCount];
        _spare = null;
        int given = Math.Min(values.Length, MaxCount);
        values[..given].CopyTo(entry);
        entry.AsSpan(given).Clear();
        _history.Insert(slot, (changeTime, entry));
    }

    /// <summary>`RemoveEntriesPreviousTo` (`interpolatedvar.h:782-795`): keep the first older entry and two more.</summary>
    private void RemoveEntriesPreviousTo(float time)
    {
        for (int index = 0; index < _history.Count; index++)
        {
            if (_history[index].ChangeTime < time)
            {
                if (index + 3 < _history.Count)
                {
                    _spare = _history[^1].Values;
                    _history.RemoveRange(index + 3, _history.Count - (index + 3));
                }

                return;
            }
        }
    }

    /// <summary>
    /// `Lerp&lt;QAngle&gt;` (`mathlib.h:663-672`): the start when the two are equal ("Avoid precision errors", a float compare),
    /// else both to quaternions, `QuaternionSlerp`, back to angles.
    /// </summary>
    private static void AngleLerp(float t, float[] from, float[] to, Span<float> into)
    {
#pragma warning disable S1244 // Valve's own exact compare: `if ( q1 == q2 ) return q1;` (`mathlib.h:666`).
        bool same = from[0] == to[0] && from[1] == to[1] && from[2] == to[2];
#pragma warning restore S1244
        if (same)
        {
            from.AsSpan(0, 3).CopyTo(into);
            return;
        }

        (float pitch, float yaw, float roll) = ValveQuaternion.InterpolateAngles((from[0], from[1], from[2]), (to[0], to[1], to[2]), t);
        into[0] = pitch;
        into[1] = yaw;
        into[2] = roll;
    }

    /// <summary>
    /// `Lerp_Clamp( C_AnimationLayer&amp; )` (`client/animationlayer.h:172-180`), which `_Interpolate` (`interpolatedvar.h:1321`,
    /// `:1339`) and `_Interpolate_Hermite` (`:1456`) run on every element and `_Extrapolate` does not: each
    /// `CRangeCheckedVar::Clamp` (`tier1/rangecheckedvar.h:73-79`) to the limits `animationlayer.h:34-41` declares. Only a
    /// layer states kinds; every other type's `Lerp_Clamp` is empty.
    /// </summary>
    private static void ClampLayer(ReadOnlySpan<LatchedComponent> kinds, Span<float> live)
    {
        if (kinds.IsEmpty || live.Length < ClientEntity.LayerFields)
        {
            return;
        }

        live[ClientEntity.LayerSequence] = Math.Clamp(live[ClientEntity.LayerSequence], -1f, 65535f);
        live[ClientEntity.LayerCycle] = Math.Clamp(live[ClientEntity.LayerCycle], -2f, 2f);
        live[ClientEntity.LayerPrevCycle] = Math.Clamp(live[ClientEntity.LayerPrevCycle], -2f, 2f);
        live[ClientEntity.LayerWeight] = Math.Clamp(live[ClientEntity.LayerWeight], -5f, 5f);
    }

    private static LatchedComponent KindOf(ReadOnlySpan<LatchedComponent> kinds, int index) =>
        index < kinds.Length ? kinds[index] : LatchedComponent.Curve;

    /// <summary>`memcmp` over the entry: bitwise, as `COMPARE_HISTORY` and `NoteChanged` compare.</summary>
    private static bool SameBits(ReadOnlySpan<float> a, ReadOnlySpan<float> b) =>
        MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b));
}

/// <summary>An <see cref="InterpolatedVar"/>'s `CInterpolationInfo` and `noMoreChanges` (`interpolatedvar.h:509-517`).</summary>
/// <param name="Older">The entry at or before the target.</param>
/// <param name="Newer">The entry after it, or the same entry.</param>
/// <param name="Oldest">The entry before <paramref name="Older"/>, or -1.</param>
/// <param name="Hermite">Whether the spline runs.</param>
/// <param name="Frac">The fraction from older to newer.</param>
/// <param name="NoMoreChanges">Whether a rising time cannot change the answer.</param>
public readonly record struct InterpolationInfo(int Older, int Newer, int Oldest, bool Hermite, float Frac, bool NoMoreChanges);

/// <summary>How one component of an <see cref="InterpolatedVar"/> blends between two entries.</summary>
public enum LatchedComponent
{
    /// <summary>A lerp, or the spline when there is a third sample; wraps if the component loops (a float's `Lerp_Hermite`).</summary>
    Curve,

    /// <summary>Always a lerp, never wrapped: an overlay's weight (`animationlayer.h:118`, `:148`, `:164`).</summary>
    Linear,

    /// <summary>The newer entry's value: an overlay's sequence, order and prev cycle (`animationlayer.h:115-121`).</summary>
    Newer,
}
