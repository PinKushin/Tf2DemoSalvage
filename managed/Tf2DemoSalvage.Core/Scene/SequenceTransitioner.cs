using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a sequence's descriptor says about entering and leaving it.</summary>
/// <param name="In">`fadeintime`, in seconds.</param>
/// <param name="Out">`fadeouttime`, in seconds.</param>
/// <param name="Snap">Whether it carries `STUDIO_SNAP`: entering it cuts.</param>
public readonly record struct SequenceFade(float In, float Out, bool Snap);

/// <summary>One sequence an entity has left, still contributing while it fades.</summary>
/// <param name="Sequence">The sequence being left.</param>
/// <param name="Cycle">Where its cycle stood when it stopped being current.</param>
/// <param name="LeftAtSeconds">Demo time at that moment — Valve's <c>m_flLayerAnimtime</c>.</param>
/// <param name="FadeOutSeconds">
/// How long it has to fade, <c>MIN( prevseqdesc.fadeouttime, seqdesc.fadeintime )</c>.
/// </param>
/// <param name="PlaybackRate">Its rate, so it keeps advancing while it fades.</param>
/// <remarks>
/// **It keeps PLAYING while it fades**, which is easy to miss: `MaintainSequenceTransitions` advances the outgoing cycle by
/// `dt * m_flPlaybackRate * GetSequenceCycleRate( … )` before accumulating it (`c_baseanimating.cpp:1853`). Freezing it
/// instead would blend toward a still frame.
/// </remarks>
public readonly record struct FadingSequence(
    int Sequence, float Cycle, double LeftAtSeconds, float FadeOutSeconds, float PlaybackRate)
{
    /// <summary>The weight it still has — <c>C_AnimationLayer::GetFadeout</c>.</summary>
    /// <param name="seconds">Demo time now.</param>
    /// <returns>Its weight, zero to one, and zero once it is finished.</returns>
    public float WeightAt(double seconds) => Fadeout(seconds - LeftAtSeconds, FadeOutSeconds);

    /// <summary>`C_AnimationLayer::GetFadeout` over an elapsed time.</summary>
    /// <param name="elapsed">Seconds since the sequence stopped being current.</param>
    /// <param name="fadeOut">How long it was given to fade.</param>
    /// <returns>Its weight, zero to one, and zero once it is finished.</returns>
    /// <remarks>
    /// **<c>animationlayer.h:84</c>**, splined rather than linear:
    ///
    /// <code>
    ///   s = 1.0 - (flCurTime - m_flLayerAnimtime) / m_flLayerFadeOuttime;
    ///   if (s &gt; 0 &amp;&amp; s &lt;= 1.0) s = 3 * s * s - 2 * s * s * s;
    ///   else if ( s &gt; 1.0f ) s = 1.0f;
    /// </code>
    ///
    /// **The <c>s &gt; 1</c> clamp is Valve guarding against its own clock**, with the comment
    /// *"Shouldn't happen, but maybe curtime is behind animtime?"* — and a demo viewer that can
    /// scrub backwards makes it happen routinely, so it is reproduced rather than trimmed.
    ///
    /// **A zero or negative fade is zero weight**, not an instant one: the engine's first branch
    /// sets `s = 0` outright, so a sequence authored with no fade-out disappears at once.
    /// </remarks>
    public static float Fadeout(double elapsed, float fadeOut)
    {
        if (fadeOut <= 0f)
        {
            return 0f;
        }

        double remaining = 1d - (elapsed / fadeOut);

        if (remaining > 1d)
        {
            return 1f;
        }

        return remaining > 0d
            ? (float)((3d * remaining * remaining) - (2d * remaining * remaining * remaining))
            : 0f;
    }
}

/// <summary>What the current blend is at one bone setup: `UpdateCurrent`'s arguments.</summary>
/// <param name="Sequence">The sequence playing, one the model has.</param>
/// <param name="Cycle">Where its cycle stands.</param>
/// <param name="Seconds">`gpGlobals->curtime`.</param>
/// <param name="Parity">`m_nNewSequenceParity`.</param>
/// <param name="PlaybackRate">`m_flPlaybackRate`.</param>
public readonly record struct SequenceSetup(int Sequence, float Cycle, double Seconds, int Parity, float PlaybackRate);

/// <summary>What one setup did to the queue.</summary>
public enum SequenceTransition
{
    /// <summary>The same sequence, or the first setup.</summary>
    None,

    /// <summary>A change with no fade window: the old sequence is dropped.</summary>
    Unfaded,

    /// <summary>The old sequence was pushed and fades.</summary>
    Faded,

    /// <summary>`STUDIO_SNAP` emptied the queue.</summary>
    Snapped,

    /// <summary>A no-interpolation frame emptied the queue.</summary>
    Jumped,
}

/// <summary>
/// `CSequenceTransitioner` (`sequence_Transitioner.cpp:17-103`): the sequences an entity has left and is still fading out of,
/// kept ON the entity as the engine keeps it (`C_BaseAnimating::m_SequenceTransitioner`).
/// </summary>
/// <remarks>
/// **A list rather than one entry, because Valve's is a queue.** Two changes inside one fade window leave two sequences
/// fading at once, and dropping the older would make a fast direction change snap in a way a slow one does not.
/// </remarks>
public sealed class SequenceTransitioner
{
    private readonly List<FadingSequence> _fading = [];
    private SequenceSetup? _current;

    /// <summary>The sequences still fading, oldest first; the engine accumulates them from the last to the first.</summary>
    public IReadOnlyList<FadingSequence> Fading => _fading;

    /// <summary>
    /// `MaintainSequenceTransitions`' bookkeeping (`c_baseanimating.cpp:1818-1862`): `CheckForSequenceChange`,
    /// `UpdateCurrent`, then every finished entry removed.
    /// </summary>
    /// <typeparam name="TModel">What answers for the model's sequences.</typeparam>
    /// <param name="now">The entity at this setup.</param>
    /// <param name="noInterpolation">`IsNoInterpolationFrame()`.</param>
    /// <param name="model">The model.</param>
    /// <param name="fades">A sequence's fade times on that model.</param>
    /// <returns>What happened to the queue.</returns>
    /// <remarks>
    /// **On a change, the outgoing sequence is pushed with a fade window taken from BOTH sequences**:
    /// `MIN( prevseqdesc.fadeouttime, seqdesc.fadeintime )`. `STUDIO_SNAP` or a no-interpolation frame empties the queue
    /// instead, which is how an authored cut and a teleport stay cuts.
    ///
    /// **A sequence can begin again without its NUMBER changing, and Valve's second term is exactly for that**:
    /// `currentblend->m_nSequence != nCurSequence || bForceNewSequence` (`sequence_Transitioner.cpp:38`), and
    /// `bForceNewSequence` is `m_nNewSequenceParity != m_nPrevNewSequenceParity` (`c_baseanimating.cpp:1831`), against the
    /// parity of the last setup (`:1835`).
    ///
    /// **Pushed as `UpdateCurrent` last left it** (B712): `CheckForSequenceChange` restamps nothing, so its
    /// `m_flLayerAnimtime`, `m_flCycle` and `m_flPlaybackRate` are the last setup's (`sequence_Transitioner.cpp:36-65`,
    /// `:94-97`).
    /// </remarks>
    public SequenceTransition Maintain<TModel>(
        SequenceSetup now, bool noInterpolation, TModel model, Func<TModel, int, SequenceFade> fades)
    {
        ArgumentNullException.ThrowIfNull(fades);

        SequenceTransition happened = SequenceTransition.None;

        if (_current is { } was && (was.Sequence != now.Sequence || was.Parity != now.Parity))
        {
            SequenceFade entered = fades(model, now.Sequence);

            // `if ((seqdesc.flags & STUDIO_SNAP) || !bInterpolate) m_animationQueue.RemoveAll();`
            if (entered.Snap || noInterpolation)
            {
                _fading.Clear();
                happened = noInterpolation ? SequenceTransition.Jumped : SequenceTransition.Snapped;
            }
            else if (MathF.Min(fades(model, was.Sequence).Out, entered.In) is > 0f and float window)
            {
                _fading.Add(new FadingSequence(was.Sequence, was.Cycle, was.Seconds, window, was.PlaybackRate));
                happened = SequenceTransition.Faded;
            }
            else
            {
                happened = SequenceTransition.Unfaded;
            }
        }

        _current = now;

        // `if (s > 0) … else m_animationQueue.Remove( i )`: a finished entry leaves the queue, which is what stops it growing.
        for (int index = _fading.Count - 1; index >= 0; index--)
        {
            if (_fading[index].WeightAt(now.Seconds) <= 0f)
            {
                _fading.RemoveAt(index);
            }
        }

        return happened;
    }

    /// <summary>`RemoveAll()`, the current blend included, as `OnNewModel` runs it (`c_baseanimating.cpp:1026`).</summary>
    public void Clear()
    {
        _fading.Clear();
        _current = null;
    }
}
