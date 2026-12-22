using System;
using System.Collections.Generic;
using System.Numerics;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>The overlays an entity carries, each accumulated with its autolayers.</summary>
    /// <param name="prop">The entity.</param>
    /// <param name="skinned">Its model.</param>
    /// <param name="seconds">`gpGlobals->curtime`, for a realtime sequence.</param>
    /// <param name="values">The pose parameters in force, for a pose-windowed autolayer.</param>
    /// <param name="layers">Appended with the layers, in `m_nOrder`, each followed by its autolayers.</param>
    /// <remarks>
    /// `C_BaseAnimatingOverlay::AccumulateLayers` (`c_baseanimatingoverlay.cpp:293-409`), for a player's gestures as for a
    /// sentry's: the host's anim state writes the one (`HostPlayerPose.Layers`), the wire the other (B285). **Each layer is an
    /// `AccumulatePose`, so it brings its own autolayers** (B624), nested in its bracket.
    /// </remarks>
    private static void LayersFor(
        SceneProp prop, PropModels.SkinnedModel skinned, double seconds, IReadOnlyList<float> values, List<PoseLayer> layers)
    {
        foreach (SceneAnimationLayer sent in prop.Pose.Layers)
        {
            // `if (m_AnimOverlay[i].m_nSequence >= nSequences) continue;` — a sequence the model
            // does not have is skipped rather than clamped (`c_baseanimatingoverlay.cpp:341`).
            if (sent.Sequence < 0 || sent.Sequence >= skinned.Sequences.Count || sent.Weight <= 0f)
            {
                continue;
            }

            // `fCycle = ClampCycle( fCycle, IsSequenceLooping( … ) )`, the same wrap the main
            // sequence takes — and the same `STUDIO_REALTIME` override before it (B309).
            //
            // **The override belongs to every sequence, not to the main one.** Valve applies it
            // inside `CalcPoseSingle` (`bone_setup.cpp:1955`), which `AccumulatePose` runs for the
            // main sequence, for each layer and for each autolayer alike. Putting it only on the
            // main sequence would be half a mechanism — a realtime sequence would take the clock
            // when played and the wire's cycle when layered.
            float clamped = StudioSequences.ClampCycle(sent.Cycle, skinned.Loops(sent.Sequence));

            // `if (fWeight > 1) fWeight = 1; boneSetup.AccumulatePose( pos, q, m_nSequence, fCycle, fWeight, … )`
            // (`c_baseanimatingoverlay.cpp:366-369`), with `fCycle` the clamped cycle its autolayers window on, and the
            // realtime clock substituted inside it (`SampledCycle`).
            AccumulatePose(skinned, sent.Sequence, clamped, sent.Weight, values, LayerDepth, seconds, layers);
        }
    }

    /// <summary>How deep an autolayer chain may go before it is abandoned.</summary>
    /// <remarks>
    /// **A bound on data from a file, not a guess at content.** Valve reaches a layered sequence's
    /// own layers through `AccumulatePose` → `AddSequenceLayers` → `AccumulatePose`
    /// (<c>bone_setup.cpp:2449</c>, <c>:2209</c>), which has no depth limit at all and would not terminate on a model
    /// whose layers cycle. **The bound is the same for every root** (the B624 review asked): the main sequence's
    /// `AutoLayersFor(…, LayerDepth, …)` and every other root's `AccumulatePose(…, LayerDepth, …)` both reach
    /// <c>LayerDepth</c> levels of autolayer BELOW the sequence they start from — held by
    /// `AccumulatePoseConformanceTests.BuildBlend_ACyclicAutolayer_StopsFourLevelsBelowEveryRoot`. Four is past anything
    /// measured — the deepest real chain is two levels (`MELEE_swing` → `layer_melee_swing` → its own autolayer) — so the
    /// bound only ever cuts a model whose layers cycle, which in Valve would recurse until the stack ran out.
    /// </remarks>
    private const int LayerDepth = 4;

    /// <summary>`AddDependencies`' ceiling for a one-shot's cycle, <c>min( flCycle, 0.9999f )</c> (`bone_setup.cpp:3285`).</summary>
    private const float IkCycleCeiling = 0.9999f;

    /// <summary>Where each of a sequence's IK rules wants its chain, at this cycle.</summary>
    /// <param name="skinned">The model.</param>
    /// <param name="sequence">The merged sequence being played.</param>
    /// <param name="cycle">Where its cycle stands, wrapped.</param>
    /// <param name="influenceOfSequence">
    /// How much this sequence itself counts — one for the main sequence, a layer's own weight for a
    /// layer. `AddDependencies` takes exactly this as `flWeight`.
    /// </param>
    /// <param name="values">The pose parameters in force, which choose the blend corners.</param>
    /// <param name="errors">Where the rules that asked for something are added, in place.</param>
    /// <remarks>
    /// **<c>Studio_IKSequenceError</c> then <c>Studio_IKAnimationError</c>**
    /// (<c>bone_setup.cpp:3043</c> and <c>:2994</c>), which between them do two accumulations across
    /// the same up-to-four animations the sequence blends.
    ///
    /// **The ENVELOPE is accumulated first, weighted**, because the four animations may not agree
    /// about when the rule runs:
    ///
    /// <code>
    ///   ikRule.start += (pRule->start + dt) * weight[i];   // and peak, tail, end
    ///   if (ikRule.start > 1.0) { ikRule.start -= 1.0; … }
    /// </code>
    ///
    /// **The <c>dt</c> is the part that would be missed.** When one animation's rule starts near
    /// zero and another's near one, they are the same footstep either side of a loop — so Valve
    /// shifts a rule more than half a cycle from the first by a whole cycle before averaging, which
    /// is what stops the mean landing in the middle of the animation instead of at its edge.
    ///
    /// **Then the ERROR is accumulated, weighted, over the same animations**, each read at the
    /// frame the shared envelope picks.
    ///
    /// **Only the rules of the FIRST animation are enumerated**, which is Valve's own constraint:
    /// `if (iRule >= panim[i]->numikrules || panim[i]->numikrules != panim[0]->numikrules) return
    /// false;`. Blended animations are expected to declare matching rule lists, and one that does
    /// not is abandoned rather than reconciled.
    /// </remarks>

    internal static void IkFor(
        PropModels.SkinnedModel skinned,
        int sequence,
        float cycle,
        float influenceOfSequence,
        IReadOnlyList<float> values,
        List<(StudioIkRule, Vector3, Quaternion, float)> errors)
    {
        if (skinned.IkChains.Count == 0 || influenceOfSequence <= 0f)
        {
            return;
        }

        // **`AddDependencies` brings the cycle into range itself** (`bone_setup.cpp:3276-3287`, B726): a looping one keeps
        // its fraction, plus one below zero; any other is clamped to [0, 0.9999]. A received cycle reaches here raw.
        if (cycle is < 0f or >= 1f)
        {
            cycle = skinned.Loops(sequence) ? StudioSequences.ClampCycle(cycle, loops: true) : Math.Clamp(cycle, 0f, IkCycleCeiling);
        }

        // `panim[4]` and `weight[4]` on the stack, as `Studio_IKSequenceError` holds them (B589).
        Span<int> animations = stackalloc int[PropModels.SkinnedModel.BlendCorners];
        Span<float> weights = stackalloc float[PropModels.SkinnedModel.BlendCorners];
        (int group, int corners) = skinned.BlendedAnimationsInto(sequence, values, animations, weights);

        if (corners == 0 || group >= skinned.Models.Count)
        {
            return;
        }

        ReadOnlyMemory<byte> model = skinned.Models[group];

        IReadOnlyList<StudioIkRule> rules = skinned.IkRules(group, animations[0]);

        if (rules.Count == 0)
        {
            return;
        }

        for (int rule = 0; rule < rules.Count; rule++)
        {
            // The envelope, averaged across the corners, with Valve's loop-shift.
            float start = 0f;
            float peak = 0f;
            float tail = 0f;
            float end = 0f;
            float first = float.NaN;
            bool matched = true;

            for (int corner = 0; corner < corners; corner++)
            {
                (int animation, float weight) = (animations[corner], weights[corner]);

                IReadOnlyList<StudioIkRule> theirs = skinned.IkRules(group, animation);

                if (rule >= theirs.Count || theirs.Count != rules.Count)
                {
                    matched = false;
                    break;
                }

                StudioIkRule other = theirs[rule];

                float shift = 0f;

                if (!float.IsNaN(first))
                {
                    if (other.Start - first > 0.5f)
                    {
                        shift = -1f;
                    }
                    else if (other.Start - first < -0.5f)
                    {
                        shift = 1f;
                    }
                }
                else
                {
                    first = other.Start;
                }

                start += (other.Start + shift) * weight;
                peak += (other.Peak + shift) * weight;
                tail += (other.Tail + shift) * weight;
                end += (other.End + shift) * weight;
            }

            if (!matched)
            {
                continue;
            }

            if (start > 1f)
            {
                start -= 1f;
                peak -= 1f;
                tail -= 1f;
                end -= 1f;
            }
            else if (start < 0f)
            {
                start += 1f;
                peak += 1f;
                tail += 1f;
                end += 1f;
            }

            StudioIkRule shared = rules[rule] with
            {
                Start = start, Peak = peak, Tail = tail, End = end,
            };

            bool carriesAnError =
                shared.Type is StudioIkRuleType.Self or StudioIkRuleType.World
                    or StudioIkRuleType.Ground or StudioIkRuleType.Attachment;

            // The error, accumulated over the same corners at the frame the shared envelope picks.
            Vector3 position = default;
            Quaternion rotation = default;
            float total = 0f;

            // The ENVELOPE weight, which every corner of one grid computes from the same shared
            // envelope and the same cycle — so it is one value, not a sum, exactly as Valve takes
            // it once before the corner loop.
            float envelope = 0f;

            for (int blended = 0; blended < corners; blended++)
            {
                (int animation, float weight) = (animations[blended], weights[blended]);

                float influence = StudioIkRules.Weight(
                    shared,
                    skinned.FramesOfAnimation(group, animation),
                    cycle,
                    out int frame,
                    out float fraction);

                // `if (pRule->type != IK_GROUND && flWeight < 0.0001) return false;` — a rule with
                // no influence is skipped, except a ground rule, which has to keep tracking where
                // its foot was planted. TF2 declares no ground rules at all.
                if (influence < 0.0001f)
                {
                    continue;
                }

                // **Only four of the six types carry an error track, and Valve says so in a
                // comment** — `// only check rules with error values`, over the switch at
                // `bone_setup.cpp:3157`. `IK_SELF`, `IK_WORLD`, `IK_GROUND` and `IK_ATTACHMENT`
                // read one; `IK_RELEASE` and `IK_UNLATCH` fall to `default: total += weight[i];`,
                // which counts the corner's weight WITHOUT reading anything.
                //
                // **Requiring an error dropped every release**, and a release is the type TF2
                // declares most: 13359 against 1674 selves over every animation `z1800` draws. So
                // the corrections a release exists to give back were never given back, and every
                // self ran at full strength (B299).
                if (carriesAnError)
                {
                    if (!StudioIkRules.Error(
                        model,
                        animation,
                        rule,
                        frame,
                        fraction,
                        out (float X, float Y, float Z) at,
                        out (float X, float Y, float Z, float W) turn))
                    {
                        continue;
                    }

                    position += new Vector3(at.X, at.Y, at.Z) * weight;

                    // `QuaternionAccumulate( ikRule.q, weight[i], q1, ikRule.q )` — an aligned add
                    // rather than a slerp, which is what lets several corners sum.
                    Quaternion corner = new(turn.X, turn.Y, turn.Z, turn.W);

                    rotation += corner * (Quaternion.Dot(rotation, corner) < 0f ? -weight : weight);
                }

                // **`total += weight[i]`, the corner's blend weight ALONE** — `default:` and the
                // success arm of the switch both add exactly that (`bone_setup.cpp:3175`). It was
                // `weight * influence` here, which conflated the two quantities below.
                total += weight;

                envelope = influence;
            }

            // **`total` is a NORMALISER, and `flWeight` is the envelope. They are not the same
            // number and using one as the other is a divergence that hides in the common case.**
            // `Studio_IKSequenceError` computes the envelope once, up front, and returns false when
            // it is nothing:
            //
            //     ikRule.flWeight = Studio_IKRuleWeight( ikRule, flCycle );
            //     if (ikRule.flWeight <= 0.001f) { ...IK_GROUND looping special case... return false; }
            //
            // then uses `total` for one thing only, at `:3188`:
            //
            //     if (total <= 0.0001f) return false;
            //     if (total < 0.999f)
            //     {
            //         VectorScale( ikRule.pos, 1.0f / total, ikRule.pos );
            //         QuaternionScale( ikRule.q, 1.0f / total, ikRule.q );
            //     }
            //
            // and the weight the solver applies is `pRule->flWeight * pRule->flRuleWeight` — the
            // envelope times the sequence's influence, with `total` nowhere in it.
            //
            // **The two agree whenever every corner reports**, because the corner weights sum to
            // one; they part company when one corner's error read fails. Valve keeps the full
            // envelope weight and rescales the error by the share that DID report. Ours reduced the
            // weight instead, which asks for less correction rather than for the same correction
            // derived from less data.
            if (total <= 0.0001f || envelope <= 0.001f ||
                (carriesAnError && rotation.LengthSquared() <= 0f))
            {
                continue;
            }

            if (total < 0.999f)
            {
                position /= total;

                // **`QuaternionScale`, which scales the ANGLE rather than the components**
                // (`mathlib_base.cpp:1757`, `sinsom = sin( asin( sinom ) * t )`, carrying the sign
                // of `w` across under Valve's own note *"keep sign of rotation"*). A component
                // divide would be a different rotation, and `Quaternion.Normalize` — which this
                // used unconditionally — is a third thing again.
                (float qx, float qy, float qz, float qw) = StudioBones.Scale(
                    (rotation.X, rotation.Y, rotation.Z, rotation.W), 1f / total);

                rotation = new Quaternion(qx, qy, qz, qw);
            }

            // **Scaled by the SEQUENCE's own influence**, which is what `AddDependencies` receives
            // as `flWeight` — an autolayer at half weight asks for half the correction, exactly as
            // its pose contributes half.
            // `flWeight * flRuleWeight` — the envelope times the sequence's influence, which is
            // what `SolveDependencies` multiplies (`bone_setup.cpp:4103`). `total` is not in it.
            float asked = Math.Clamp(envelope * influenceOfSequence, 0f, 1f);

            // **A rule at full strength clears every rule already on its chain, and a RELEASE at
            // full strength is then not added at all** — `AddDependencies`, `bone_setup.cpp:3319`:
            //
            //     if (ikrule.flRuleWeight * ikrule.flWeight > 0.999)
            //     {
            //         if ( ikrule.type != IK_UNLATCH)
            //         {
            //             m_ikChainRule.Element( ikrule.chain ).RemoveAll( );
            //             if ( ikrule.type == IK_RELEASE) continue;
            //         }
            //     }
            //
            // So a chain whose release is fully in force reaches the solver EMPTY rather than
            // carrying a correction and its cancellation — which is both faster and, for the
            // rotation, not the same answer as blending the two.
            if (asked > 0.999f && shared.Type != StudioIkRuleType.Unlatch)
            {
                // In place, as the engine's `RemoveAll` on its own vector: a lambda capturing `shared` made a closure at
                // the top of every rule's iteration, the largest allocation on f12 (finding 86).
                int kept = 0;

                for (int held = 0; held < errors.Count; held++)
                {
                    if (errors[held].Item1.Chain != shared.Chain)
                    {
                        errors[kept++] = errors[held];
                    }
                }

                errors.RemoveRange(kept, errors.Count - kept);
                if (shared.Type == StudioIkRuleType.Release)
                {
                    continue;
                }
            }

            errors.Add((
                shared,
                position,
                carriesAnError ? Quaternion.Normalize(rotation) : Quaternion.Identity,
                asked));
        }
    }
}
