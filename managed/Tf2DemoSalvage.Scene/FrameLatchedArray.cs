using System;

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
/// **The list is Core's <see cref="InterpolatedVar"/>**, the engine's short list (D283); this type adds the entity's
/// `m_bNeedsToInterpolate` and `m_flAnimTime` around it. Extrapolation always passes its context check here: every frame's
/// latch notes the networked value, so no packet can be newer than it.
/// </remarks>
public sealed class FrameLatchedArray
{
    /// <summary>`FrameAdvance`'s floor: an interval at or below it stamps nothing (`c_baseanimating.cpp:5480-5484`).</summary>
    private const double ShortestFrameAdvance = 0.001d;

    /// <summary>The engine's variable.</summary>
    private readonly InterpolatedVar _variable;

    private bool _needsToInterpolate;
    private double _lastInterpolationTime = double.NegativeInfinity;

    /// <summary>`Reset()`: three entries of <paramref name="seed"/> at <paramref name="at"/> (`interpolatedvar.h:740-746`).</summary>
    /// <param name="seed">The live value.</param>
    /// <param name="at">The changetime, and the animation time the entity starts from.</param>
    public FrameLatchedArray(ReadOnlySpan<float> seed, double at)
    {
        _variable = new InterpolatedVar(seed.Length);
        _variable.Reset((float)at, seed);
        AnimTime = at;
    }

    /// <summary>A watcher added to a live entity: no history, armed (`AddVar`, `c_baseentity.cpp:6395-6414`).</summary>
    /// <param name="animTime">The entity's `m_flAnimTime`.</param>
    /// <param name="width">The floats in one entry.</param>
    public FrameLatchedArray(double animTime, int width)
    {
        _variable = new InterpolatedVar(width);
        AnimTime = animTime;
        _needsToInterpolate = true;
    }

    /// <summary>`AddVar` re-adding this watcher (`ResizeAnimationLayerCallback`, `c_baseanimatingoverlay.cpp:104-109`): the
    /// history stays, and the var map's new entry is armed (`m_bNeedsToInterpolate = true`, `c_baseentity.cpp:6404`).</summary>
    public void Readd() => _needsToInterpolate = true;

    /// <summary>`m_flAnimTime`: the changetime the next latch stamps.</summary>
    public double AnimTime { get; private set; }

    /// <summary>The entries the list holds, newest first, for a test.</summary>
    public int Count => _variable.Count;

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
        if (_variable.NoteChanged((float)curtime, (float)AnimTime, (float)interpolation, live, null))
        {
            _needsToInterpolate = true;
        }

        if (curtime - AnimTime > ShortestFrameAdvance)
        {
            AnimTime = curtime;
        }
    }

    private bool Interpolate(
        double currentTime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping, ReadOnlySpan<LatchedComponent> kinds) =>
        _variable.Interpolate((float)currentTime, (float)interpolation, live, looping, kinds, float.NegativeInfinity);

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

        if (!_variable.Info((float)(curtime - interpolation), out InterpolationInfo info))
        {
            return false;
        }

        float[] head = _variable.ValuesAt(info.Newer);
        float[] previous = _variable.ValuesAt(info.Older);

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
            float t0 = _variable.ChangeTimeAt(info.Newer);
            float t1 = _variable.ChangeTimeAt(info.Older);
            float t2 = _variable.ChangeTimeAt(info.Oldest);
            float num = Math.Abs(t0 - t1) > 0.001f ? (t2 - t1) / (t0 - t1) : 0f;
            float[] oldest = _variable.ValuesAt(info.Oldest);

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
}
