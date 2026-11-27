using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One entity's blend inputs between its simulate and its next bone setup (finding 102).</summary>
/// <param name="entity">The entity whose next build reads them.</param>
internal sealed class PendingBlend(AnimatingEntity entity)
{
    /// <summary>The entity whose next build reads these.</summary>
    public AnimatingEntity Entity { get; } = entity;

    /// <summary>Whether this frame's simulate set inputs its build has not yet consumed.</summary>
    public bool Ready { get; set; }

    /// <summary>The prop as simulated.</summary>
    public SceneProp? Prop { get; private set; }

    /// <summary>Its model.</summary>
    public PropModels.SkinnedModel? Skinned { get; private set; }

    /// <summary>The main sequence.</summary>
    public int Sequence { get; private set; }

    /// <summary>The main sequence's cycle.</summary>
    public float Phase { get; private set; }

    /// <summary>The pose parameters.</summary>
    public float[]? Parameters { get; private set; }

    /// <summary>Demo time.</summary>
    public double Seconds { get; private set; }

    /// <summary>The sequences fading out, from the entity's `MaintainSequenceTransitions` queue at its last bone setup.</summary>
    /// <remarks>
    /// **Roots, not layers** (B624): each is one `AccumulatePose` whose autolayers the bone build expands, so the
    /// expansion is bone-setup work and lands in its spans rather than in simulate's (finding 102).
    ///
    /// **Refilled in place at each bone build** (B589, B880), as the engine's `m_animationQueue` is the entity's own vector:
    /// a new list a player a frame was this queue's garbage. An entity not set up this frame keeps its last setup's roots.
    /// </remarks>
    public List<FadingRoot> Transitions { get; } = [];

    /// <summary>A static prop's: the main sequence alone, at its cycle, with no layer, autoplay or IK (B560).</summary>
    public bool Still { get; private set; }

    /// <summary>
    /// Whether the entity's no-interpolation parity moved since the frame before — `!bInterpolate` for this frame's
    /// transition (`IsNoInterpolationFrame()`, `c_baseanimating.cpp:1832`), kept per SIMULATED frame (B880).
    /// </summary>
    /// <remarks>
    /// **Not yet the engine's span** (B875): its test holds from the update that toggled the parity until the entity's
    /// next update (`c_baseentity.h:2164-2167`, the old copied in `PreDataUpdate`, `c_baseentity.cpp:2198`), however many
    /// frames that is; this holds it one frame. Read at the setup, a stamp compared against the last SETUP widened it to a
    /// whole cull (B880 review 1); every simulated frame advances the baseline, a skip's included (<see cref="Saw"/>, review 2).
    /// </remarks>
    public bool Jumped { get; private set; }

    /// <summary>The discontinuity stamp the previous simulated frame saw, or null before the first.</summary>
    private double? _lastDiscontinuity;

    /// <summary>Records this frame's inputs and marks them unconsumed.</summary>
    public void Set(SceneProp prop, PropModels.SkinnedModel skinned, int sequence, float phase, float[] parameters, double seconds, bool still = false)
    {
        Jumped = Saw(prop.Pose.DiscontinuitySeconds);
        (Prop, Skinned, Sequence, Phase, Parameters, Seconds, Still, Ready) = (prop, skinned, sequence, phase, parameters, seconds, still, true);
    }

    /// <summary>A simulated frame's discontinuity stamp, against the frame before.</summary>
    /// <param name="discontinuity">This frame's stamp.</param>
    /// <returns>Whether it moved.</returns>
    /// <remarks>Called by every simulated frame, a skip's too, which sets no inputs (B880 review 2).</remarks>
    public bool Saw(double discontinuity)
    {
        // **Exact**: a stamp the timeline wrote once and this copies verbatim (B346).
#pragma warning disable S1244
        bool moved = _lastDiscontinuity is { } last && discontinuity != last;
#pragma warning restore S1244
        _lastDiscontinuity = discontinuity;

        return moved;
    }
}

/// <summary>One fading sequence's `AccumulatePose( pos, q, blend->m_nSequence, flCycle, blend->m_flWeight, … )` arguments.</summary>
/// <param name="Sequence">The sequence fading out.</param>
/// <param name="Cycle">`flCycle`, clamped — what its `AddSequenceLayers` windows (`c_baseanimating.cpp:1853-1854`).</param>
/// <param name="Weight">`m_flWeight`, from `GetFadeout`.</param>
internal readonly record struct FadingRoot(int Sequence, float Cycle, float Weight);
