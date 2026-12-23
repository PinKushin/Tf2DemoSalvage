using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>
    /// The content era of the demo being drawn, from its network protocol; null reads every sequence
    /// number against today's models (B380, D160).
    /// </summary>
    /// <remarks>
    /// Set when a demo opens, like the rest of the per-demo state, and left null for a protocol the
    /// table has no era for — 24 today, until snapshots from 2013 onward are in.
    /// </remarks>
    public string? SequenceEra { get; set; }

    /// <summary>The era table, the one this program ships unless a test supplies another.</summary>
    public SequenceEras Eras { get; set; } = SequenceEras.Shipped;

    /// <summary>Takes each prop's networked sequence numbers from its era's model to today's (B380, D160).</summary>
    /// <param name="props">The props about to be posed; rewritten in place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="props"/> is null.</exception>
    /// <remarks>
    /// **The main sequence AND every layer**, because a layer's <c>m_nSequence</c> indexes the same merged
    /// list. **After the models are loaded and before <see cref="Instances"/>**, whose first act is
    /// <c>Simulate</c>, which advances each cycle by its sequence's frame rate — translated afterwards,
    /// the first frame would already have been advanced by the wrong animation.
    ///
    /// **A model the era does not list is untouched**, which is every model whose list is the same
    /// today; so is every prop when <see cref="SequenceEra"/> is null. A model not yet loaded, or baked
    /// rather than skinned, has no table to translate into and is left as it came.
    /// </remarks>
    public void TranslateEraSequences(IList<SceneProp> props)
    {
        ArgumentNullException.ThrowIfNull(props);

        // Stryker disable once : a mutant that empties the guard body leaves 'era'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (SequenceEra is not { } era)
        {
            return;
        }

        for (int index = 0; index < props.Count; index++)
        {
            SceneProp prop = props[index];

            // Stryker disable all : a mutant that empties the guard body leaves 'old' and
            // 'skinned' unassigned below (CS0165), and Safe Mode then drops every mutation in
            // this method — B410.
            if (Eras.For(era, prop.ModelPath) is not { } old ||
                !_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) ||
                frames.Skinned is not { } skinned)
            {
                continue;
            }

            // Stryker restore all

            int sequence = EraSequenceTranslation.Translate(
                old, prop.Pose.Sequence, skinned.SequenceByLabel, skinned.SequenceWithActivity);

            IReadOnlyList<SceneAnimationLayer> layers = prop.Pose.Layers;

            if (layers.Count > 0)
            {
                SceneAnimationLayer[] translated = new SceneAnimationLayer[layers.Count];

                for (int layer = 0; layer < layers.Count; layer++)
                {
                    translated[layer] = layers[layer] with
                    {
                        Sequence = EraSequenceTranslation.Translate(
                            old, layers[layer].Sequence, skinned.SequenceByLabel, skinned.SequenceWithActivity),
                    };
                }

                layers = translated;
            }

            ReplaceProp(props, index, prop with { Pose = prop.Pose with { Sequence = sequence, Layers = layers } });
        }
    }

    /// <summary>The first sequence of a model whose activity contains a fragment.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="fragment">Part of an activity name, such as <c>VM_IDLE</c>.</param>
    /// <returns>A merged sequence number, or −1 when nothing claims it.</returns>
    /// <remarks>
    /// **Asked by NAME because a demo's sequence number cannot be checked against anything.** The
    /// viewmodel arms were playing merged sequence 1, which on an arms model is <c>r_handposes</c> —
    /// a one-frame pose holder that leaves the root bone at identity and the model in its authored
    /// Y-up space. The animations a viewmodel actually plays begin at 2 and carry
    /// <c>ACT_*_VM_IDLE</c> and its neighbours.
    /// </remarks>
    public int SequenceByActivity(string modelPath, string fragment)
    {
        if (!_frames.TryGetValue(modelPath, out PropModels.ModelFrames? frames))
        {
            // **Three ways to answer "no" and they are different faults**, which is the whole
            // reason they are separated: the model was never packed, the model was packed without
            // a skeleton, or the skeleton simply has no such activity. A single −1 sent this
            // investigation at a sequence list that turned out to contain exactly what was being
            // looked for.
            _render.LogWarning(
                "no packed frames for {Model}, so no activity lookup", modelPath);
            return -1;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'skinned'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (frames.Skinned is not { } skinned)
        {
            _render.LogWarning(
                "{Model} was baked rather than skinned, so it has no sequence table", modelPath);
            return -1;
        }

        return skinned.SequenceByActivity(fragment);
    }

    /// <summary>The activity every player model's resting corpse pose answers to (B316).</summary>
    /// <remarks>
    /// **Measured: all nine class models ship exactly ONE sequence with it**, `'ragdoll'`, so the
    /// weighted pick `SelectWeightedSequence` performs has nothing to pick between here — which is
    /// why taking the highest-weighted candidate rather than drawing among ties is not a divergence
    /// on this input.
    /// </remarks>
    private const string RagdollRestActivity = "ACT_DIERAGDOLL";

    /// <summary>Which sequence a corpse rests in (B316).</summary>
    /// <param name="prop">The corpse, whose model has been loaded by now.</param>
    /// <returns>The sequence to pose it with, or the one it already carries.</returns>
    /// <remarks>
    /// **The engine sets this TWICE and the second one wins**, which is the whole finding.
    /// `CreateTFRagdoll` copies the player's sequence —
    ///
    /// <code>
    ///   m_flAnimTime = pPlayer-&gt;m_flAnimTime;
    ///   SetSequence( pPlayer-&gt;GetSequence() );
    ///   m_flPlaybackRate = pPlayer-&gt;GetPlaybackRate();
    /// </code>
    ///
    /// `c_tf_player.cpp:757-766` — and then, unless a death animation was chosen,
    /// `InitAsClientRagdoll` overwrites it:
    ///
    /// <code>
    ///   m_nRestoreSequence = GetSequence();
    ///   SetSequence( SelectWeightedSequence( ACT_DIERAGDOLL ) );
    ///   m_nPrevSequence = GetSequence();
    ///   m_flPlaybackRate = 0;
    /// </code>
    ///
    /// `c_baseanimating.cpp:4931`. The copied sequence survives only as bone VELOCITY into the
    /// physics solver (`RagdollApplyAnimationAsVelocity`); what a settled corpse is POSED with is
    /// `ACT_DIERAGDOLL` at playback rate zero, and `BuildTransformations` applies it to every bone
    /// the physics does not drive.
    ///
    /// **The physics starts from the player's own bones**, so a corpse that carries his pose keeps it here. *Not reproduced*:
    /// a bone the physics does not drive stays in that pose instead of going to `ACT_DIERAGDOLL`.
    ///
    /// **The death animation still wins where there is one**, because the engine's own condition
    /// for reaching `InitAsClientRagdoll` at all is `!m_bDeathAnim`.
    /// </remarks>
    private int CorpseSequence(SceneProp prop)
    {
        // Stryker disable all : a mutant that empties the guard body leaves 'corpse'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (!_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? bodies) ||
            bodies.Skinned is not { } corpse)
        {
            return prop.Pose.Sequence;
        }

        // Stryker restore all

        // `ResetSequence( iDeathSeq )` (`c_tf_player.cpp:851`); the label comes from
        // `LookupSequence`, so it is matched by label and never by activity.
        if (DeathOf(prop) is { } death)
        {
            return death.Sequence;
        }

        // **The player's own sequence, as his last frame left it** (`SetSequence( pPlayer->GetSequence() )`,
        // `c_tf_player.cpp:757-766`, B316): the bones the physics start from are his (`:879-915`).
        if (prop.Pose.HostBones is not null)
        {
            return prop.Pose.Sequence;
        }

        // **A negative answer is left alone rather than written.** −1 means "this model has no such
        // sequence", and storing it would freeze the corpse on frame zero of nothing.
        int resting = corpse.ForActivity(RagdollRestActivity);

        return resting >= 0 ? resting : prop.Pose.Sequence;
    }

    /// <summary>The death animation a corpse plays before it is a ragdoll, and how long it lasts; null for one that plays none.</summary>
    private (int Sequence, float Seconds)? DeathOf(SceneProp prop) =>
        prop.DeathSequence is { Length: > 0 } wanted && Labelled(prop.ModelPath, wanted) is { } found ? found : null;

    /// <summary>A loaded model's sequence by label, with its duration.</summary>
    private (int Sequence, float Seconds)? Labelled(string modelPath, string label)
    {
        // Stryker disable once : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (!_frames.TryGetValue(modelPath, out PropModels.ModelFrames? bodies) || bodies.Skinned is not { } model ||
            model.SequenceByLabel(label) is not (>= 0 and int sequence))
        {
            return null;
        }

        // A duration of 0 is a cycle rate of 0 (`GetSequenceCycleRate`, `c_baseanimating.cpp:5258-5267`): it never finishes.
        float seconds = model.SequenceDuration(sequence, PoseValues(model, UnposedCorpse));
        return (sequence, seconds > 0f ? seconds : float.PositiveInfinity);
    }

    private static readonly ScenePose UnposedCorpse = new();

    /// <inheritdoc/>
    public float? SequenceSeconds(string modelPath, string label)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(label);

        return Labelled(modelPath, label)?.Seconds;
    }

    /// <summary>
    /// The tick a corpse's death animation ends at, or null while it plays (<see cref="RagdollDeath.EndsAt"/>); its death for one
    /// whose death is not known, which cannot be aged.
    /// </summary>
    private int? DeathEnds(SceneProp prop, float lasts) =>
        prop.FirstTick is { } died
            ? RagdollDeath.EndsAt(died, lasts, IntervalPerTick, Corpses.Clock, CurrentTick)
            : (int)CurrentTick;

    /// <summary>`m_flCycle` of a corpse playing its death animation (`FrameAdvance`, `c_baseanimating.cpp:5492-5546`): one once it is over.</summary>
    private float DeathCycle(SceneProp prop, float lasts) =>
        prop.FirstTick is { } died && DeathEnds(prop, lasts) is null
            ? Math.Clamp((float)((Corpses.Clock.HighestCurTickBetween(died, CurrentTick) - Corpses.Clock.CurTickAt(died)) * IntervalPerTick / lasts), 0f, 1f)
            : 1f;

    /// <summary>The frame's first per-entity pass: forgets what an earlier occupant left, and sets each corpse's sequence.</summary>
    /// <param name="drawn">The draw list, updated in place.</param>
    /// <exception cref="ArgumentNullException"><paramref name="drawn"/> is null.</exception>
    /// <remarks>
    /// After the models are loaded, since a death sequence is looked up by label in the model's merged table. Every other
    /// entity's sequence is the host's.
    /// </remarks>
    public void Occupy(IList<SceneProp> drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);

        for (int index = 0; index < drawn.Count; index++)
        {
            SceneProp prop = drawn[index];

            // Before anything keyed on the slot (B727).
            Occupy(prop);

            if (!string.Equals(prop.ClassName, RagdollProps.RagdollClassName, StringComparison.Ordinal))
            {
                continue;
            }

            // Copied only when the sequence changes — `SetSequence` writes one field, and a settled corpse's
            // whole-prop copy every tick was the corpse worker's second-largest allocation (B574).
            int sequence = CorpseSequence(prop);

            // The death animation plays at its own rate from the death on (B978); any other corpse's cycle stands.
            float? playing = DeathOf(prop) is { } death ? DeathCycle(prop, death.Seconds) : null;

            if (sequence != prop.Pose.Sequence || (playing is { } cycle && cycle.CompareTo(prop.Pose.Cycle) != 0))
            {
                // `ResetSequence( iDeathSeq )` starts the new sequence (`c_tf_player.cpp:851`): the player's cycle and
                // layers belong to the one it replaces, and so do the sequences his own bones were fading from.
                ReplaceProp(drawn, index, prop with
                {
                    Pose = prop.Pose with
                    {
                        Sequence = sequence,
                        Cycle = playing ?? 0f,
                        Layers = [],
                        HostBones = playing is null ? prop.Pose.HostBones : null,
                    },
                });
            }
        }
    }

    /// <summary>The pieces a model breaks into, empty when it declares none (B371).</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>Its <c>break</c> blocks, or an empty list.</returns>
    /// <remarks>
    /// **Empty rather than null for a model that is not loaded YET**, which is a real state: a
    /// corpse can be drawn before its class model has been read. A gibbed corpse then draws no
    /// pieces for those frames, which is right — the alternative would be to draw its body, and the
    /// engine has already removed that.
    /// </remarks>
    public IReadOnlyList<PhysicsBreakPiece> BreakPiecesOf(string modelPath) =>
        _frames.TryGetValue(modelPath, out PropModels.ModelFrames? frames)
            ? frames.BreakPieces ?? []
            : [];

    /// <summary>Every baked frame's batches for one model.</summary>
    /// <param name="modelPath">The model's path.</param>
    /// <returns>One entry per baked frame, each a list of runs.</returns>
    public IReadOnlyList<IReadOnlyList<WorldBatch>> AllFrames(string modelPath) =>
        _byModel.TryGetValue(modelPath, out List<List<WorldBatch>>? frames) ? frames : [];

    /// <summary>A body number with one named body part set to one of its alternatives.</summary>
    /// <param name="modelPath">The model whose parts are being addressed.</param>
    /// <param name="group">The part's name, as <c>FindBodygroupByName</c> takes it.</param>
    /// <param name="value">Which alternative.</param>
    /// <param name="body">The body number to start from.</param>
    /// <returns>The new body number, or <paramref name="body"/> when this model has no such part.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The pair of engine functions, together, because separately they invite the wrong
    /// arithmetic.** `FindBodygroupByName` (`shared/animation.cpp:927`) turns a name into an index
    /// and `SetBodygroup` (`:863`) folds a value into the number:
    ///
    /// <code>
    ///   int iCurrent = ( body / pbodypart-&gt;base ) % pbodypart-&gt;nummodels;
    ///   body = ( body - ( iCurrent * pbodypart-&gt;base ) + ( iValue * pbodypart-&gt;base ) );
    /// </code>
    ///
    /// Parts share one integer like digits of a mixed-radix number, so this is not an OR — and
    /// **that is why the number to fold into is a parameter** (B352). A player wearing two items
    /// that both hide `hat` must land on 1; contributions returned separately and added land on 2,
    /// which overflows the part's digit and carries into the NEXT part, removing a piece the
    /// arithmetic never mentioned. The arithmetic itself lives in <see cref="StudioModel"/>, once.
    ///
    /// **The body unchanged when the model is not loaded YET**, which is a real state: a model is
    /// packed on first sight, so the first frame a spy appears on answers zero and the next answers
    /// correctly. The alternative would be to block the scene on a model load, which is worse than
    /// one frame of an unmasked spy.
    /// </remarks>
    public int WithBodygroup(string modelPath, string group, int value, int body) =>
        SetBodygroup(modelPath, FindBodygroup(modelPath, group), value, body);

    /// <inheritdoc/>
    /// <remarks>
    /// <c>FindBodygroupByName</c>, <c>shared/animation.cpp:927</c> — a linear search of the model's
    /// part names, case-insensitive, answering -1 for a model that has no such part. **-1 is an
    /// ordinary answer rather than an error**: `medic.mdl` ships with two body parts and neither is
    /// called `hat`, so every medic cosmetic that names one gets it (B352).
    ///
    /// **Also -1 when the model is not loaded YET**, which is a real state: a model is packed on
    /// first sight, so the first frame a player appears on resolves nothing and the next resolves
    /// correctly.
    /// </remarks>
    public int FindBodygroup(string modelPath, string group)
    {
        ArgumentNullException.ThrowIfNull(modelPath);
        ArgumentNullException.ThrowIfNull(group);

        if (!_frames.TryGetValue(modelPath, out PropModels.ModelFrames? model)
            || model.BodyPartNames is not { Count: > 0 } names)
        {
            return -1;
        }

        for (int part = 0; part < names.Count; part++)
        {
            if (string.Equals(names[part], group, StringComparison.OrdinalIgnoreCase))
            {
                return part;
            }
        }

        return -1;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// <c>SetBodygroup</c>, <c>shared/animation.cpp:863</c>. The arithmetic itself lives in
    /// <see cref="StudioModelInfo"/>, once, because a second copy of the subtraction corrupts a
    /// DIFFERENT part's digit and so shows up on a piece the mistaken line never mentions.
    /// </remarks>
    public int SetBodygroup(string modelPath, int group, int value, int body)
    {
        ArgumentNullException.ThrowIfNull(modelPath);

        if (group < 0
            || !_frames.TryGetValue(modelPath, out PropModels.ModelFrames? model)
            || model.BodyParts is not { Count: > 0 } parts
            || group >= parts.Count)
        {
            return body;
        }

        (int place, int count) = parts[group];

        return StudioModelInfo.WithBodygroup(body, place, count, value);
    }

    /// <summary>Which material paints which skinref, for one skin family.</summary>
    /// <param name="modelPath">The model's path.</param>
    /// <param name="skin">Which family; out of range falls back to zero, as the engine does.</param>
    /// <returns>The family's row, keyed by skinref, or null for a model with no table.</returns>
    /// <remarks>
    /// **Indexed by family, and keyed by SKINREF** (B229). Both were off by one design: the list
    /// held families 1..N so this subtracted one, and each entry was keyed on family zero's
    /// RESOLVED material index — which made family zero load-bearing for every other family and
    /// left a model whose family-zero texture is not shipped undrawable at every skin.
    ///
    /// A mesh's <c>mstudiomesh_t::material</c> is a skinref and
    /// <c>g_skinref[skin][skinref]</c> turns it into a texture index
    /// (<c>utils/motionmapper/motionmapper.h:134</c>), so the row is the whole answer and family
    /// zero is a row like any other. Returned even for skin zero, because the caller then has no
    /// special case to get wrong.
    /// </remarks>
    public IReadOnlyDictionary<int, int>? SkinSwap(string modelPath, int skin)
    {
        if (!_swaps.TryGetValue(modelPath, out IReadOnlyList<IReadOnlyDictionary<int, int>>? swaps)
            || swaps.Count == 0)
        {
            return null;
        }

        // `props_shared.cpp:1079` — a skin the model does not have falls back to family zero rather
        // than being refused. A demo names an entity's `m_nSkin` and this project does not control
        // what it says.
        return swaps[skin >= 0 && skin < swaps.Count ? skin : 0];
    }

    /// <summary>Which baked frames a prop falls between, and how far.</summary>
    /// <param name="prop">The prop, carrying the sequence and cycle the demo networked.</param>
    /// <returns>The frame to draw, the one after it, and the blend between them.</returns>
    public (int Frame, int Next, float Blend) SelectFor(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        return SelectWith(_frames.GetValueOrDefault(prop.ModelPath), prop);
    }

    /// <summary><see cref="SelectFor"/> with the model already resolved.</summary>
    private static (int Frame, int Next, float Blend) SelectWith(PropModels.ModelFrames? frames, SceneProp prop)
    {
        // **A static prop is frame 0 of its sequence** (B560, D255); every other cycle is the host's (`m_flCycle`).
        float cycle = prop.EntityIndex >= PropModels.FirstStaticPropEntityIndex ? 0f : prop.Pose.Cycle;
        return frames?.Select(prop.Pose.Sequence, cycle) ?? (0, 0, 0f);
    }

    /// <summary>Whether a model kind has geometry this renderer can draw.</summary>
    /// <param name="kind">What the model reference resolved to.</param>
    /// <returns>Whether it can be packed and drawn.</returns>
    /// <remarks>
    /// **One predicate, because it was two tests that had to agree and nothing made them.** The
    /// packing loop and the draw loop each carried their own <c>Kind != Studio</c>, so admitting
    /// brush entities meant changing the same rule in two places — and the two failures are not
    /// alike: a model packed but never drawn is silent, while one drawn but never packed is a
    /// lookup miss reported as a load failure.
    ///
    /// A sprite is a camera-facing quad with no geometry of its own and is still not drawn.
    /// Unknown is <c>mod_bad</c>: the reference never resolved, so there is nothing to look up.
    /// </remarks>
    private static bool IsDrawable(SceneModelKind kind) =>
        kind is SceneModelKind.Studio or SceneModelKind.Brush;

    /// <summary>Whether this prop names something that can be drawn at all.</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>Whether it has a drawable kind AND a model path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **The engine's precondition, not a policy of ours**: an entity whose <c>GetModel()</c> is
    /// null is never added to a renderable list, so nothing downstream of visibility — bones,
    /// lighting, the draw — ever sees it. A drawable KIND with an empty PATH is exactly that case:
    /// a cosmetic whose model the wire never carried and the item schema has not supplied.
    ///
    /// **Extracted so the probes ask the same question production does** (PARITY-AUDIT finding 5).
    /// `DrawnPropProbe` labelled a prop DRAWN off the visibility rules alone, and an empty-path
    /// `CTFWearableRobotArm` therefore reported as drawn while the renderer produced nothing —
    /// the probe reporting rather than the renderer failing. A probe that reimplements the rule it
    /// is checking agrees with whoever wrote the probe, so this is the one definition and both
    /// sides read it.
    /// </remarks>
    public static bool CanDraw(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        return IsDrawable(prop.Kind) && prop.ModelPath.Length > 0;
    }
}
