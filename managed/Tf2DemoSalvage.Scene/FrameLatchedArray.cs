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
    public void InterpolateAndLatch(double curtime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping)
    {
        // Interp_Interpolate (c_baseentity.cpp:861-873): a step backwards re-arms every variable.
        if (curtime < _lastInterpolationTime)
        {
            _needsToInterpolate = true;
        }

        _lastInterpolationTime = curtime;

        if (_needsToInterpolate && Interpolate(curtime, interpolation, live, looping))
        {
            _needsToInterpolate = false;
        }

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
    private bool Interpolate(double currentTime, double interpolation, Span<float> live, ReadOnlySpan<bool> looping)
    {
        List<(double ChangeTime, float[] Values)> history = _history;
        double target = currentTime - interpolation;
        int older = -1, newer = -1, oldest = -1;
        bool hermite = false, noMoreChanges = false, found = false;
        float frac = 0f;

        // GetInterpolationInfo (interpolatedvar.h:799-882).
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

            found = true;

            if (newer < 0)
            {
                newer = older;
                noMoreChanges = true;
                break;
            }

            double dt = history[newer].ChangeTime - olderTime;

            if (dt > ChangeEpsilon)
            {
                frac = (float)Math.Min((target - olderTime) / dt, 2d);

                if (older + 1 < history.Count && olderTime - history[older + 1].ChangeTime > ChangeEpsilon)
                {
                    oldest = older + 1;
                    hermite = true;
                }

                if (newer == 0 && history[newer].Values.AsSpan().SequenceEqual(history[older].Values) &&
                    (!hermite || history[newer].Values.AsSpan().SequenceEqual(history[oldest].Values)))
                {
                    noMoreChanges = true;
                }
            }

            break;
        }

        if (!found)
        {
            if (newer >= 0)
            {
                older = newer;
            }
            else if (older < 0)
            {
                return false;
            }
            else
            {
                newer = older;
            }
        }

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
                float p0 = InterpolatedHistory.Respace(previous[i], start[i], dt1, dt2, loops);

                live[i] = loops
                    ? ScenePropTrack.LoopingCurve(p0, start[i], end[i], frac)
                    : ScenePropTrack.Curve(p0, start[i], end[i], frac);
            }
        }
        else if (older == newer && newer + 1 < history.Count && history[newer + 1].ChangeTime > 0d && interpolation > 0.000001d)
        {
            // _Extrapolate (interpolatedvar.h:1345), cl_extrapolate_amount 0.25: reached only when a frame is longer than
            // the interpolation amount — the history's head is always the previous frame.
            (double oldTime, float[] oldValues) = history[newer + 1];
            double newTime = history[newer].ChangeTime;

            for (int i = 0; i < width && i < end.Length; i++)
            {
                live[i] = Math.Abs(oldTime - newTime) < 0.001d || target <= newTime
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
                    live[i] = i < looping.Length && looping[i]
                        ? ScenePropTrack.LoopingLerp(start[i], end[i], frac)
                        : start[i] + ((end[i] - start[i]) * frac);
                }
            }
        }

        RemoveEntriesPreviousTo(target - ExtraHistory);
        return noMoreChanges;
    }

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
