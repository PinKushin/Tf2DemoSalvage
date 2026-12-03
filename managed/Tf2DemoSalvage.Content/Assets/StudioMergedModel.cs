using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>A studio model merged with its `$includemodel`s, as `virtualmodel_t` merges them: what a sequence's blend and rate read.</summary>
/// <param name="Models">The base model and every animation model it includes, in group order.</param>
/// <param name="Sequences">The merged sequence table a networked sequence number indexes.</param>
/// <param name="Groups">Each group's own sequences, for resolving a merged number back.</param>
/// <param name="PoseParameters">The SHARED pose parameters — the base model's merged with every included model's.</param>
/// <param name="MasterPose">Per group, the map from that group's own pose parameter indices into <paramref name="PoseParameters"/>.</param>
/// <remarks>
/// **One implementation of `Studio_SeqAnims` and `Studio_CPS` for the scene and the build** (B876 session 5e): the scene's
/// skinned model draws with them, and the build's <c>ModelFacts</c> answers `GetSequenceCycleRate` from them, so the two
/// cannot disagree about how fast a sequence plays.
/// </remarks>
public record StudioMergedModel(
    IReadOnlyList<byte[]> Models,
    StudioSequenceTable Sequences,
    IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> Groups,
    IReadOnlyList<StudioPoseParameter> PoseParameters,
    IReadOnlyList<IReadOnlyList<int>> MasterPose)
{
    /// <summary>How many animations a blend grid's cell blends: `Studio_SeqAnims`' three-way split.</summary>
    internal const int BlendCorners = 3;

    /// <summary>`SequenceDuration`'s answer for a sequence the model does not have (`c_baseanimating.cpp:5604-5608`).</summary>
    private const float OutOfRangeDuration = 0.1f;

    /// <summary>`Studio_CPS`: a sequence's cycles a second, blended by the pose parameters.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">Every pose parameter, normalised.</param>
    /// <returns>The weighted sum of each blended animation's cycles a second; zero when none animates.</returns>
    /// <remarks>
    /// `bone_setup.cpp:5532-5549`: <c>t += (panim[i]-&gt;fps / (panim[i]-&gt;numframes - 1)) * weight[i]</c> over the animations
    /// `Studio_SeqAnims` picks, skipping a zero weight and an animation of one frame. A player's run is a nine-way blend whose
    /// corners run at different rates, so a one-animation rate stepped the feet at the wrong pace (B172).
    /// </remarks>
    public float BlendedCyclesPerSecond(int sequence, IReadOnlyList<float> poseValues)
    {
        Span<int> animations = stackalloc int[BlendCorners];
        Span<float> weights = stackalloc float[BlendCorners];
        (int group, int count) = BlendedAnimationsInto(sequence, poseValues, animations, weights);
        float rate = 0f;

        for (int corner = 0; corner < count; corner++)
        {
            if (weights[corner] > 0f)
            {
                rate += AnimationCyclesPerSecond(group, animations[corner]) * weights[corner];
            }
        }

        return rate;
    }

    /// <summary>`C_BaseAnimating::GetSequenceCycleRate( hdr, sequence )`, as the engine computes it.</summary>
    /// <param name="sequence">The sequence as the entity holds it — `GetSequence()`, unmapped.</param>
    /// <param name="poseValues">The entity's `m_flPoseParameter`, normalised.</param>
    /// <returns>Cycles a second.</returns>
    /// <remarks>
    /// **The reciprocal of the duration, not `Studio_CPS` itself** (`c_baseanimating.cpp:5258-5267`): `1.0f / t` of
    /// `SequenceDuration`, which is `Studio_Duration`'s `1.0f / cps`, or 0 for a cps of 0 (`bone_setup.cpp:5555-5564`) — two
    /// float divisions, which can differ from the cps by a unit in the last place. A sequence the model does not have lasts
    /// 0.1 s (`c_baseanimating.cpp:5604-5608`), so it plays at 10 cycles a second.
    /// </remarks>
    public float SequenceCycleRate(int sequence, IReadOnlyList<float> poseValues)
    {
        float duration = sequence >= 0 && sequence < Sequences.Count
            ? StudioDuration(BlendedCyclesPerSecond(sequence, poseValues))
            : OutOfRangeDuration;

        return duration != 0f ? 1.0f / duration : duration;
    }

    /// <summary>One animation's `fps / (numframes - 1)`, zero for one frame or fewer (`bone_setup.cpp:5543-5546`).</summary>
    /// <param name="group">The group whose model holds it.</param>
    /// <param name="animation">The group's own animation number.</param>
    /// <returns>Cycles a second.</returns>
    /// <remarks>Read from the group's bytes; a holder that keeps no bytes answers it from a table read once.</remarks>
    protected virtual float AnimationCyclesPerSecond(int group, int animation) =>
        StudioAnimation.CyclesPerSecond(Models[group], animation);

    /// <summary>`Studio_Duration`'s arithmetic on a cps (`bone_setup.cpp:5555-5564`).</summary>
    private static float StudioDuration(float cps) => cps == 0f ? 0f : 1.0f / cps;

    /// <summary>Which animations a sequence blends, and how much each counts, into storage the caller owns.</summary>
    /// <param name="sequence">The merged sequence number.</param>
    /// <param name="poseValues">Every pose parameter, normalised.</param>
    /// <param name="animations">Receives each blended animation, in corner order; at least <see cref="BlendCorners"/> long.</param>
    /// <param name="weights">Receives each one's weight, beside it.</param>
    /// <returns>The group, and how many of the slots were written; zero when the sequence has none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="poseValues"/> is null.</exception>
    /// <remarks>
    /// `Studio_SeqAnims` fills the caller's `panim[4]` and `weight[4]` (B589): the per-player simulate and every IK'd
    /// layer of the build asked this per frame, and each answer was a new list and two arrays. **A plain sequence answers
    /// its one animation at full weight**, so the caller has one shape to handle rather than two.
    /// </remarks>
    internal (int Group, int Count) BlendedAnimationsInto(
        int sequence, IReadOnlyList<float> poseValues, Span<int> animations, Span<float> weights)
    {
        ArgumentNullException.ThrowIfNull(poseValues);

        // Stryker disable all : a mutant that empties the guard body leaves 'where'
        // unassigned below (CS0170 on its 'Group'/'Local' fields), and Safe Mode then drops
        // every mutation in this method — B410.
        if (Sequences.At(sequence) is not { } where ||
            where.Group >= Models.Count ||
            where.Local >= Groups[where.Group].Sequences.Count)
        {
            return (0, 0);
        }

        // Stryker restore all
        StudioSequence chosen = Groups[where.Group].Sequences[where.Local];

        if (chosen.Blend is not { Blends: true } grid || poseValues.Count == 0)
        {
            animations[0] = chosen.Animation;
            weights[0] = 1f;

            return (where.Group, 1);
        }

        IReadOnlyList<int> map = where.Group >= 0 && where.Group < MasterPose.Count
            ? MasterPose[where.Group]
            : [];

        (int x, float settingX) = grid.Locate(0, PoseParameters, poseValues, map);
        (int y, float settingY) = grid.Locate(1, PoseParameters, poseValues, map);

        Span<int> corners = stackalloc int[BlendCorners];
        Span<float> cornerWeights = stackalloc float[BlendCorners];
        grid.ThreeWayInto(x, y, settingX, settingY, corners, cornerWeights);

        int count = 0;

        for (int corner = 0; corner < BlendCorners; corner++)
        {
            if (cornerWeights[corner] > 0f)
            {
                animations[count] = corners[corner];
                weights[count] = cornerWeights[corner];
                count++;
            }
        }

        return (where.Group, count);
    }
}
