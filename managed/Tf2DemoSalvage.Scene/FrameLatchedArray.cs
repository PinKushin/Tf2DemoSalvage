using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// One `LATCH_ANIMATION_VAR` array of a client-side-animated entity, latched every frame: `InterpolateServerEntities`
/// writes the live value from the history, then `UpdateClientSideAnimation` latches it (B876 session 5h).
/// </summary>
/// <remarks>
/// **A client-side-animated entity latches every frame, not every packet.** The server never sends its `m_flAnimTime`
/// (`SendProxy_ClientSideAnimation`, `baseentity.cpp:148-157`), so `PostDataUpdate` never latches its animation variables;
/// `UpdateClientSideAnimation` does, each frame, `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` stamped
/// `GetAnimTime()` — the previous `FrameAdvance`'s `curtime` — and then `FrameAdvance` stamps now
/// (`c_baseanimating.cpp:5134-5146`, `:5525`; `c_baseentity.cpp:2806-2836`, `:5964-5977`). The interpolation runs before it
/// (`cdll_client_int.cpp:2156`, `:2189`), so **the history holds what interpolation left**, and a wire write reaches it only
/// on a frame the variable is not being interpolated — an armed one is overwritten before the latch reads it.
///
/// **The interpolation type is the variable's own**: `m_iv_flPoseParameter`, `m_iv_flEncodedController`, `m_iv_flexWeight`
/// and each overlay register with `LATCH_ANIMATION_VAR` and no `INTERPOLATE_LINEAR_ONLY` (`c_baseanimating.cpp:889-896`,
/// `c_baseanimatingoverlay.cpp:107`, `c_baseflex.cpp:134`), so a third sample more than `0.0001f` older splines
/// (`interpolatedvar.h:851-859`), and a looping component wraps (`LoopingLerp_Hermite`).
///
/// **Its own list, not Core's <see cref="InterpolatedHistory"/>**: that one keeps a whole recording for scrubbing and
/// answers by arrival tick; this one is the engine's short list, newest first, pruned as the engine prunes, and a seek
/// builds a new one. The curve, the respacing and the wrap are Core's (<see cref="ScenePropTrack.Curve"/>,
/// <see cref="ScenePropTrack.LoopingCurve"/>, <see cref="ScenePropTrack.LoopingLerp"/>, <see cref="InterpolatedHistory.Respace"/>).
/// </remarks>
public sealed class FrameLatchedArray
{
    /// <summary><c>EXTRA_INTERPOLATION_HISTORY_STORED</c>, <c>interpolatedvar.h:41</c>.</summary>
    private const double ExtraHistory = 0.05d;

    /// <summary><c>cl_extrapolate_amount</c>'s default, 0.25.</summary>
    private const double ExtrapolateAmount = 0.25d;

    /// <summary>The engine's changetime epsilon, `0.0001f` (`interpolatedvar.h:701`, `:844`).</summary>
    private const double ChangeEpsilon = 0.0001f;

    /// <summary>`FrameAdvance`'s floor: an interval at or below it stamps nothing (`c_baseanimating.cpp:5480-5484`).</summary>
    private const double ShortestFrameAdvance = 0.001d;

    /// <summary>The entries, newest first.</summary>
    private readonly List<(double ChangeTime, float[] Values)> _history = [];

    private bool _needsToInterpolate;
    private double _lastInterpolationTime = double.NegativeInfinity;

    /// <summary>`Reset()`: three entries of <paramref name="seed"/> at <paramref name="at"/> (`interpolatedvar.h:740-746`).</summary>
    /// <param name="seed">The live value.</param>
    /// <param name="at">The changetime, and the animation time the entity starts from.</param>
    public FrameLatchedArray(ReadOnlySpan<float> seed, double at)
    {
        for (int copy = 0; copy < 3; copy++)
        {
            _history.Add((at, seed.ToArray()));
        }

        AnimTime = at;
    }

    /// <summary>A watcher added to a live entity: no history, armed (`AddVar`, `c_baseentity.cpp:6395-6414`).</summary>
    /// <param name="animTime">The entity's `m_flAnimTime`.</param>
    public FrameLatchedArray(double animTime)
    {
        AnimTime = animTime;
        _needsToInterpolate = true;
    }

    /// <summary>`AddVar` re-adding this watcher (`ResizeAnimationLayerCallback`, `c_baseanimatingoverlay.cpp:104-109`): the
    /// history stays, and the var map's new entry is armed (`m_bNeedsToInterpolate = true`, `c_baseentity.cpp:6404`).</summary>
    public void Readd() => _needsToInterpolate = true;

    /// <summary>`m_flAnimTime`: the changetime the next latch stamps.</summary>
    public double AnimTime { get; private set; }

    /// <summary>The entries the list holds, newest first, for a test.</summary>
    public int Count => _history.Count;

    /// <summary>`m_bNeedsToInterpolate`: whether the entity is on the interpolation list for this variable.</summary>
    public bool NeedsToInterpolate => _needsToInterpolate;

    /// <summary>One frame: interpolate <paramref name="live"/> if armed, latch it, then stamp the animation time.</summary>
    /// <param name="curtime">The frame's `curtime`.</param>
    /// <param name="interpolation">`GetInterpolationAmount( LATCH_ANIMATION_VAR )`.</param>
    /// <param name="live">The variable: holds whatever the wire last wrote, and receives what the frame draws.</param>
    /// <param name="looping">Whether each component wraps; shorter (or empty) reads as not looping.</param>
    public void InterpolateAndLatch(double curtime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping) =>
        InterpolateAndLatch(curtime, interpolation, live, looping, []);

    /// <summary>One frame, for a variable whose components blend differently (an overlay, `animationlayer.h:111-170`).</summary>
    /// <param name="curtime">The frame's `curtime`.</param>
    /// <param name="interpolation">`GetInterpolationAmount( LATCH_ANIMATION_VAR )`.</param>
    /// <param name="live">The variable: holds whatever the wire last wrote, and receives what the frame draws.</param>
    /// <param name="looping">Whether each component wraps; shorter (or empty) reads as not looping.</param>
    /// <param name="kinds">How each component blends; shorter (or empty) reads as <see cref="LatchedComponent.Curve"/>.</param>
    public void InterpolateAndLatch(
        double curtime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping, ReadOnlySpan<LatchedComponent> kinds)
    {
        InterpolateIfArmed(curtime, interpolation, live, looping, kinds);
        Latch(curtime, interpolation, live);
    }

    /// <summary>The frame-start half: `Interp_Interpolate` for this variable (`c_baseentity.cpp:861-873`).</summary>
    /// <param name="curtime">The frame's `curtime`.</param>
    /// <param name="interpolation">`GetInterpolationAmount( LATCH_ANIMATION_VAR )`.</param>
    /// <param name="live">The variable, overwritten when armed.</param>
    /// <param name="looping">Whether each component wraps.</param>
    /// <param name="kinds">How each component blends.</param>
    public void InterpolateIfArmed(
        double curtime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping, ReadOnlySpan<LatchedComponent> kinds)
    {
        // A step backwards re-arms every variable.
        if (curtime < _lastInterpolationTime)
        {
            _needsToInterpolate = true;
        }

        _lastInterpolationTime = curtime;

        if (_needsToInterpolate && Interpolate(curtime, interpolation, live, looping, kinds))
        {
            _needsToInterpolate = false;
        }
    }

    /// <summary>The `UpdateClientSideAnimation` half: `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )`, then the stamp.</summary>
    /// <param name="curtime">The frame's `curtime`.</param>
    /// <param name="interpolation">`GetInterpolationAmount( LATCH_ANIMATION_VAR )`.</param>
    /// <param name="live">The variable as the frame leaves it.</param>
    public void Latch(double curtime, double interpolation, ReadOnlySpan<float> live)
    {
        // NoteChanged (interpolatedvar.h:633-667): "differs" against the head, AddToHead with bFlushNewer, then prune.
        bool differs = _history.Count == 0 || !_history[0].Values.AsSpan().SequenceEqual(live);

        while (_history.Count > 0 && _history[0].ChangeTime + ChangeEpsilon > AnimTime)
        {
            _history.RemoveAt(0);
        }

        _history.Insert(0, (AnimTime, live.ToArray()));
        RemoveEntriesPreviousTo(curtime - interpolation - ExtraHistory);

        if (differs)
        {
            _needsToInterpolate = true;
        }

        if (curtime - AnimTime > ShortestFrameAdvance)
        {
            AnimTime = curtime;
        }
    }

    /// <summary><c>CInterpolatedVarArrayBase::Interpolate</c> (<c>interpolatedvar.h:967</c>).</summary>
    /// <returns><c>noMoreChanges</c>.</returns>
    private bool Interpolate(
        double currentTime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping, ReadOnlySpan<LatchedComponent> kinds)
    {
        List<(double ChangeTime, float[] Values)> history = _history;
        double target = currentTime - interpolation;

        if (!Info(target, out Bracket info))
        {
            return false;
        }

        (int older, int newer, int oldest, bool hermite, float frac, bool noMoreChanges) = info;
        float[] start = history[older].Values;
        float[] end = history[newer].Values;
        int width = Math.Min(live.Length, start.Length);

        if (hermite)
        {
            // _Interpolate_Hermite with TimeFixup2_Hermite (interpolatedvar.h:1371-1458).
            float[] previous = history[oldest].Values;
            double dt1 = history[newer].ChangeTime - history[older].ChangeTime;
            double dt2 = history[older].ChangeTime - history[oldest].ChangeTime;

            for (int i = 0; i < width; i++)
            {
                bool loops = i < looping.Length && looping[i];

                live[i] = KindOf(kinds, i) switch
                {
                    LatchedComponent.Newer => end[i],
                    LatchedComponent.Linear => start[i] + ((end[i] - start[i]) * frac),
                    _ when loops => ScenePropTrack.LoopingCurve(
                        InterpolatedHistory.Respace(previous[i], start[i], dt1, dt2, loops), start[i], end[i], frac),
                    _ => ScenePropTrack.Curve(InterpolatedHistory.Respace(previous[i], start[i], dt1, dt2, loops), start[i], end[i], frac),
                };
            }
        }
        else if (older == newer && newer + 1 < history.Count && history[newer + 1].ChangeTime > 0d && interpolation > 0.000001d)
        {
            // _Extrapolate (interpolatedvar.h:1345), cl_extrapolate_amount 0.25: reached only when a frame is longer than
            // the interpolation amount — the history's head is always the previous frame.
            (double oldTime, float[] oldValues) = history[newer + 1];
            double newTime = history[newer].ChangeTime;

            // A struct (an overlay, which states kinds) takes the template default, the newer entry (`:126-130`).
            for (int i = 0; i < width && i < end.Length; i++)
            {
                live[i] = !kinds.IsEmpty || Math.Abs(oldTime - newTime) < 0.001d || target <= newTime
                    ? end[i]
                    : oldValues[i] + ((end[i] - oldValues[i]) *
                        (float)(1d + (Math.Min(target - newTime, ExtrapolateAmount) / (newTime - oldTime))));
            }
        }
        else
        {
            for (int i = 0; i < width; i++)
            {
                if (ReferenceEquals(start, end))
                {
                    live[i] = end[i];
                }
                else
                {
                    live[i] = KindOf(kinds, i) switch
                    {
                        LatchedComponent.Newer => end[i],
                        LatchedComponent.Curve when i < looping.Length && looping[i] => ScenePropTrack.LoopingLerp(start[i], end[i], frac),
                        _ => start[i] + ((end[i] - start[i]) * frac),
                    };
                }
            }
        }

        RemoveEntriesPreviousTo(target - ExtraHistory);
        return noMoreChanges;
    }

    private static LatchedComponent KindOf(ReadOnlySpan<LatchedComponent> kinds, int index) =>
        index < kinds.Length ? kinds[index] : LatchedComponent.Curve;

    /// <summary>A bracket: <c>CInterpolationInfo</c> and <c>noMoreChanges</c>.</summary>
    private readonly record struct Bracket(int Older, int Newer, int Oldest, bool Hermite, float Frac, bool NoMoreChanges);

    /// <summary><c>GetInterpolationInfo</c> (<c>interpolatedvar.h:799-888</c>).</summary>
    /// <returns>False for an empty history.</returns>
    /// <remarks>`oldest` is set whenever the entry exists (`:849-853`); the spline needs it more than `0.0001f` older.</remarks>
    private bool Info(double target, out Bracket info)
    {
        List<(double ChangeTime, float[] Values)> history = _history;
        int older = -1, newer = -1;

        for (int index = 0; index < history.Count; index++)
        {
            older = index;
            double olderTime = history[index].ChangeTime;

            if (olderTime <= 0d)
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
                info = new Bracket(older, older, -1, false, 0f, true);
                return true;
            }

            double dt = history[newer].ChangeTime - olderTime;
            int oldest = -1;
            bool hermite = false, noMoreChanges = false;
            float frac = 0f;

            if (dt > ChangeEpsilon)
            {
                frac = (float)Math.Min((target - olderTime) / dt, 2d);

                if (older + 1 < history.Count)
                {
                    oldest = older + 1;
                    hermite = olderTime - history[oldest].ChangeTime > ChangeEpsilon;
                }

                noMoreChanges = newer == 0 && history[newer].Values.AsSpan().SequenceEqual(history[older].Values) &&
                    (!hermite || history[newer].Values.AsSpan().SequenceEqual(history[oldest].Values));
            }

            info = new Bracket(older, newer, oldest, hermite, frac, noMoreChanges);
            return true;
        }

        if (newer >= 0)
        {
            info = new Bracket(newer, newer, -1, false, 0f, false);
            return true;
        }

        info = new Bracket(older, older, -1, false, 0f, false);
        return older >= 0;
    }

    /// <summary>
    /// <c>C_BaseAnimatingOverlay::CheckForLayerChanges</c> for one overlay element (<c>c_baseanimatingoverlay.cpp:207-290</c>),
    /// over this per-frame history, laid out as <see cref="LayerComponents"/>.
    /// </summary>
    /// <param name="curtime">The time the guard runs at: the frame's `curtime` (`DoAnimationEvents`, `:441`).</param>
    /// <param name="interpolation">`GetInterpolationAmount( LATCH_ANIMATION_VAR )`.</param>
    /// <param name="live">The element: receives the re-interpolated value when the guard fires.</param>
    /// <param name="looping">The element's `SetLooping` flag, which only this guard sets (it starts false).</param>
    /// <param name="sequenceLoops">`IsSequenceLooping( hdr, sequence )`.</param>
    /// <returns>Whether the guard fired.</returns>
    /// <remarks>
    /// With the bracket's `newer` (`pHead`) and `older` (`pPrev1`) on different sequences, `pPrev1` takes the head's
    /// sequence, prev cycle (as its cycle) and weight; `pPrev2`, the entry past `older` if there is one, takes the sequence,
    /// the weight and a cycle between the head's prev cycle and cycle by `num = (t2 − t1) / (t0 − t1)`, 0 unless
    /// `fabs( t0 − t1 ) > 0.001f`, looping if the sequence loops; then the flag becomes the sequence's and the element
    /// interpolates again. The rewrites are of the history's entries, so they stay.
    /// </remarks>
    public bool CheckForLayerChanges(
        double curtime, double interpolation, Span<float> live, ref bool looping, Func<int, bool> sequenceLoops)
    {
        ArgumentNullException.ThrowIfNull(sequenceLoops);

        if (!Info(curtime - interpolation, out Bracket info))
        {
            return false;
        }

        float[] head = _history[info.Newer].Values;
        float[] previous = _history[info.Older].Values;

        if ((int)head[LayerSequence] == (int)previous[LayerSequence])
        {
            return false;
        }

        previous[LayerSequence] = head[LayerSequence];
        previous[LayerCycle] = head[LayerPrevCycle];
        previous[LayerWeight] = head[LayerWeight];

        int sequence = (int)head[LayerSequence];
        bool loops = sequenceLoops(sequence);

        if (info.Oldest >= 0)
        {
            float t0 = (float)_history[info.Newer].ChangeTime;
            float t1 = (float)_history[info.Older].ChangeTime;
            float t2 = (float)_history[info.Oldest].ChangeTime;
            float num = Math.Abs(t0 - t1) > 0.001f ? (t2 - t1) / (t0 - t1) : 0f;
            float[] oldest = _history[info.Oldest].Values;

            oldest[LayerSequence] = head[LayerSequence];
            oldest[LayerCycle] = loops
                ? ScenePropTrack.LoopingLerp(head[LayerPrevCycle], head[LayerCycle], num)
                : head[LayerPrevCycle] + ((head[LayerCycle] - head[LayerPrevCycle]) * num);
            oldest[LayerWeight] = head[LayerWeight];
        }

        looping = loops;
        Interpolate(curtime, interpolation, live, [false, loops, false, false, false], LayerKinds);
        return true;
    }

    /// <summary>An overlay element's components, in this order: sequence, cycle, weight, order, prev cycle.</summary>
    public const int LayerComponents = 5;

    /// <summary>The components' positions.</summary>
    public const int LayerSequence = 0, LayerCycle = 1, LayerWeight = 2, LayerOrder = 3, LayerPrevCycle = 4;

    /// <summary>
    /// How a `C_AnimationLayer` blends (`animationlayer.h:111-170`): the sequence, order and prev cycle are the newer's, the
    /// weight is always a lerp, and the cycle lerps or splines, looping if the element's flag says so.
    /// </summary>
    public static ReadOnlySpan<LatchedComponent> LayerKinds =>
        [LatchedComponent.Newer, LatchedComponent.Curve, LatchedComponent.Linear, LatchedComponent.Newer, LatchedComponent.Newer];

    /// <summary><c>RemoveEntriesPreviousTo</c> (<c>interpolatedvar.h:782-795</c>): keep the first older entry and two more.</summary>
    private void RemoveEntriesPreviousTo(double time)
    {
        for (int index = 0; index < _history.Count; index++)
        {
            if (_history[index].ChangeTime < time)
            {
                if (index + 3 < _history.Count)
                {
                    _history.RemoveRange(index + 3, _history.Count - (index + 3));
                }

                return;
            }
        }
    }
}

/// <summary>How one component of a <see cref="FrameLatchedArray"/> blends between two entries.</summary>
public enum LatchedComponent
{
    /// <summary>A lerp, or the spline when there is a third sample; wraps if the component loops (a float's `Lerp_Hermite`).</summary>
    Curve,

    /// <summary>Always a lerp, never wrapped: an overlay's weight (`animationlayer.h:118`, `:148`, `:164`).</summary>
    Linear,

    /// <summary>The newer entry's value: an overlay's sequence, order and prev cycle (`animationlayer.h:115-121`).</summary>
    Newer,
}
