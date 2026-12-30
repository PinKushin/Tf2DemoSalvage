using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>Where a prop stands, as a row-major 3×4, reusing the array it had last frame.</summary>
    /// <remarks>
    /// **A bone-merged entity takes its PARENT's placement, and that is Valve's, not bookkeeping.**
    /// <c>CalcAbsolutePosition</c> branches on it explicitly:
    ///
    /// <code>
    /// if ( IsEffectActive(EF_BONEMERGE) )
    /// {
    ///     MoveToAimEnt();
    ///     return;
    /// }
    /// </code>
    ///
    /// at <c>c_baseentity.cpp:4387</c>, and <c>MoveToAimEnt</c> is
    /// <c>GetAimEntOrigin( GetMoveParent(), … )</c> followed by <c>SetAbsOrigin</c> /
    /// <c>SetAbsAngles</c> (<c>:4294</c>). So a followed entity's ABSOLUTE origin is its parent's,
    /// while its LOCAL origin is the zero <c>FollowEntity</c> wrote — and <c>SetupBones</c> builds
    /// its <c>parentTransform</c> from <c>GetRenderOrigin()</c>, which is the absolute one.
    ///
    /// **This was deleted on 2026-08-24 and put back the same night**, which is the part worth
    /// recording. The old code did it as <c>transform = worn.Where</c> and D88 removed it as
    /// leftover bookkeeping, on the strength of having read <c>BuildTransformations</c> and not
    /// <c>CalcAbsolutePosition</c>. The result was eight of nine weapons drawn at the map origin:
    /// a weapon shares few or no bone names with a player, so the merge places little, and what is
    /// left builds at the entity's own placement — which for a followed entity is (0,0,0) unless
    /// this resolves it.
    ///
    /// The owner's diagnosis was the right one and arrived before the reading did: *"if everything
    /// was following valve then it would work"*. It was not following Valve. It had deleted a piece
    /// of Valve while believing the opposite.
    /// </remarks>
    private float[] PlacementOf(SceneProp prop)
    {
        if (!_placements.TryGetValue(prop.EntityIndex, out float[]? placement))
        {
            placement = new float[12];
            _placements[prop.EntityIndex] = placement;
        }

        // **An unparented object's placement is its own pose, which cannot change** (finding 82): computed once and copied
        // in, the engine's clear `EFL_DIRTY_ABSTRANSFORM`. A parented one follows its parent and is composed every time, and so is one the physics moves.
        ResolvedModel resolved = ResolvedFor(prop);
        bool stands = StandsAtItsPose(prop);

        if (stands && resolved.Placement is { } known)
        {
            known.CopyTo(placement, 0);
            return placement;
        }

        ScenePose pose = Absolute(prop, AnimatingEntity.MaximumFollowDepth);

        // **Through MatrixConvention, because the two forms are not the same shape OR the same
        // layout.** ToMatrix is the shader's row-vector 4×4 with translation in the last ROW;
        // EntityTransform is Valve's matrix3x4_t with translation in column 3. Crossing that by
        // hand is what threw `Destination array was not long enough` on the first frame of
        // playback — and the length was the lucky half, since a transpose of the same size would
        // have drawn a plausible wrong pose instead of failing.
        // Written into the entity's own array, as the engine's `matrix3x4_t` is a local (B574).
        MatrixConvention.ToBoneMatrix(
            new PropTransform(pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll, pose.Scale),
            placement);

        if (stands)
        {
            resolved.Placement = [.. placement];
        }

        return placement;
    }

    /// <summary>
    /// Whether a prop is where its own pose says, so that the same pose is the same place: one hung on nothing, that the client's physics does not hold.
    /// Each move of one it holds marks its render handle in TF2 (`InvalidatePhysicsRecursive`, `baseentity_shared.cpp:1439`, to
    /// `MarkPartitionHandleDirty`, `collisionproperty.cpp:1389`; B1219).
    /// </summary>
    private bool StandsAtItsPose(SceneProp prop) => prop.AttachedTo is null && SimulatedShadow(prop) is null;

    /// <summary>The pose a prop is actually AT, following its parent chain up.</summary>
    /// <remarks>
    /// **<c>CalcAbsolutePosition</c>'s bone-merge branch** (<c>c_baseentity.cpp:4387</c>): a
    /// followed entity's absolute origin and angles are its parent's, however deep the chain runs.
    /// An attachment on a weapon on a player therefore ends up at the player, which is what lets
    /// its unmatched bones land somewhere sensible.
    ///
    /// Bounded by the same depth <see cref="AnimatingEntity"/> uses, for the same reason: the wire
    /// should never carry a cycle and a demo this project exists to open may carry anything. A
    /// chain that runs past it keeps the prop's own pose, which draws it in the wrong place rather
    /// than not at all — the milder of the two failures, and the one that leaves something to see.
    ///
    /// **The composition is <see cref="ParentChain.Absolute(SceneProp, Func{int, SceneProp?}, int)"/>**, shared with everything outside the model pass that
    /// asks <c>GetAbsOrigin()</c>. The owner's report that drove its third branch — *"that one gate on the left is
    /// rotated 90 degreed"*, from `cp_fulgur`'s setup gates (B241) — is why the angle shortcut there is conditional.
    /// </remarks>
    /// <para>
    /// **Parents come from the pass first and the frame second** (B551): the pass's copy is the one this pass posed, and
    /// <see cref="PlaceFrame"/>'s map supplies a parent the pass does not hold. **Memoized per pass** at the full depth,
    /// cleared where the pass's attachments are, because an attachment-hung child is only as fresh as that table.
    /// </para>
    private ScenePose Absolute(SceneProp prop, int budget)
    {
        bool full = budget == AnimatingEntity.MaximumFollowDepth && !_simulating;

        if (full && _absolute.TryGetValue(prop.EntityIndex, out ScenePose known))
        {
            return known;
        }

        _parentOf ??= Above;
        _attachmentOf ??= (entity, number) =>
            PosedAttachmentMatrix(entity, AttachmentPick.Numbered(number));

        ScenePose pose = ParentChain.Absolute(prop, _parentOf, budget, _attachmentOf);

        if (full)
        {
            _absolute[prop.EntityIndex] = pose;
        }

        return pose;
    }

    /// <summary>An entity's prop: this pass's copy, else the frame's (<see cref="PlaceFrame"/>), drawn or not.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The prop, or null when the frame does not hold it.</returns>
    public SceneProp? ParentOf(int entity) =>
        _propsByEntity.TryGetValue(entity, out SceneProp? inPass) ? inPass : _frameProps.GetValueOrDefault(entity);

    /// <summary><see cref="Absolute"/>'s parent lookup, made once rather than per call.</summary>
    private Func<int, SceneProp?>? _parentOf;

    /// <summary><see cref="Absolute"/>'s attachment lookup, made once rather than per call.</summary>
    private Func<int, int, float[]?>? _attachmentOf;

    /// <summary>
    /// <c>mBoneLocal</c> for <c>CBoneMergeCache::GetAimEntOrigin</c> (<c>bone_merge_cache.cpp:249-250</c>), for an entity
    /// merged WITHOUT fast-cull; null for any other (B69). Handed to <see cref="AnimatingEntity.MergedBoneLocal"/>.
    /// </summary>
    /// <param name="entity">The merged entity.</param>
    /// <param name="bone">Its bone of the first merged pair.</param>
    /// <returns>The twelve floats, in a scratch array valid until the next call; null when it does not apply.</returns>
    /// <remarks>
    /// <c>SetupSingleBoneMatrix( hdr, GetSequence(), 0, bone )</c> (<c>bone_setup.cpp:570-611</c>), <see cref="SingleBone"/>.
    /// Not the blended pose — the engine's own comment: *"the code below doesn't take animation into account"*.
    /// *Interpolated:* the weight is read through the sequence group's bone map (<c>BoneWeights</c>), where the engine
    /// indexes <c>seqdesc.weight( iBone )</c> by the owner's bone directly; the two agree for a sequence of the model's own,
    /// which is every worn item's.
    /// </remarks>
    private float[]? MergedBoneLocal(int entity, int bone)
    {
        if ((Above(entity) ?? _onDemand.GetValueOrDefault(entity)) is not { BoneMerged: true, BoneMergeFastCull: false } prop ||
            ResolvedFor(prop).Frames?.Skinned is not { } skinned ||
            bone < 0 || bone >= skinned.Bones.Count)
        {
            return null;
        }

        int sequence = prop.Pose.Sequence;
        StudioBonePose? animated = null;

        foreach (StudioBonePose local in skinned.Locals(sequence, 0f, []))
        {
            if (local.Bone == bone)
            {
                animated = local;
                break;
            }
        }

        // An unreadable list weighs every bone one, as the sequence blend reads it.
        IReadOnlyList<float> weights = skinned.BoneWeights(sequence);
        float weight = 1f;

        if (weights.Count > 0)
        {
            weight = bone < weights.Count ? weights[bone] : 0f;
        }

        ((float X, float Y, float Z) position, (float X, float Y, float Z, float W) rotation) =
            // `animdesc.flags & STUDIO_DELTA`, the animation's behind `seqdesc.anim( 0, 0 )` (bone_setup.cpp:577-599).
            SingleBone(skinned.Bones[bone], animated, weight, skinned.AnimationIsDelta(sequence));

        StudioBones.FromQuaternion(rotation, position, _mergedLocal);

        return _mergedLocal;
    }

    /// <summary><c>SetupSingleBoneMatrix</c>'s choice of a bone's local (<c>bone_setup.cpp:587-608</c>, B69).</summary>
    /// <param name="rest">The bone, for its rest pose.</param>
    /// <param name="animated">The sequence's animation of it at frame 0, or null when it does not move it.</param>
    /// <param name="weight"><c>seqdesc.weight( iBone )</c>.</param>
    /// <param name="delta">The animation is <c>STUDIO_DELTA</c>.</param>
    /// <returns>The animation for a weighed bone it moves, identity for a delta, the rest pose otherwise.</returns>
    internal static ((float X, float Y, float Z) Position, (float X, float Y, float Z, float W) Rotation) SingleBone(
        StudioBone rest, StudioBonePose? animated, float weight, bool delta)
    {
        // `if ( panim && seqdesc.weight( iBone ) > 0 )` (:594).
        if (animated is { } pose && weight > 0f)
        {
            return (pose.Position, pose.Rotation);
        }

        return delta ? ((0f, 0f, 0f), (0f, 0f, 0f, 1f)) : (rest.Position, rest.Rotation);
    }

    /// <summary><see cref="MergedBoneLocal"/>'s answer, reused: one bone setup at a time reads it.</summary>
    private readonly float[] _mergedLocal = new float[12];

    /// <summary>This frame's props by entity index, so a parent chain can be walked.</summary>
    private readonly Dictionary<int, SceneProp> _propsByEntity = [];

    /// <summary>Every prop of this frame, whatever pass draws it — the parents a pass's own list may lack (B551).</summary>
    private readonly Dictionary<int, SceneProp> _frameProps = [];

    /// <summary>Hands over every prop of the frame before its passes, so a move parent is found in any of them.</summary>
    /// <param name="props">The frame's props, drawn or not.</param>
    /// <remarks>
    /// **A pass's list is not the frame.** `Simulate` indexes only the props of its own pass — drawn, undrawn or
    /// viewmodel — and the scene's visibility rules remove props from those lists, while <c>CalcAbsolutePosition</c>
    /// composes a child onto its parent with no reference to whether the parent is drawn (`c_baseentity.cpp:4393`).
    /// A parent missing from the child's pass gave it its LOCAL pose, which is B551 again.
    ///
    /// **They live until the next call, and nothing else ends them.** `MomentScene` calls this every frame.
    ///
    /// **A parent no view is ever handed is in no list at all** (B1254): a setup gate's grate hangs from a `func_door` of
    /// `kRenderNone`, which `UpdateVisibility` keeps out of the leaf system (`c_baseentity.cpp:1422-1431`). It is asked for,
    /// and whatever it hangs from in turn.
    /// </remarks>
    /// <param name="undrawn">An entity the frame's props lack, or null for one the client does not hold; null asks for none.</param>
    public void PlaceFrame(IReadOnlyList<SceneProp> props, Func<int, SceneProp?>? undrawn = null)
    {
        ArgumentNullException.ThrowIfNull(props);

        _frameProps.Clear();
        _frameLacks.Clear();
        _onDemand.Clear();
        _onDemandParents.Clear();
        _absolute.Clear();
        _undrawn = undrawn;

        // Indexed: a `foreach` over the interface boxes an enumerator every frame.
        for (int at = 0; at < props.Count; at++)
        {
            _frameProps[props[at].EntityIndex] = props[at];
        }

        for (int at = 0; undrawn is not null && at < props.Count; at++)
        {
            HoldParents(props[at], _frameProps);
        }
    }

    /// <summary>What <see cref="PlaceFrame"/> was told to ask for a parent the frame's props lack.</summary>
    private Func<int, SceneProp?>? _undrawn;

    /// <summary>Asks for each entity a prop hangs from, up its chain, that is not held yet, by the one rule whoever asks (B1259).</summary>
    private void HoldParents(SceneProp? below, Dictionary<int, SceneProp> into)
    {
        // Each turn adds an entity or a miss, or ends, so a chain that loops ends too. Not `Above`, which has the last pass's too.
        while (_undrawn is { } undrawn && below?.AttachedTo is { } parent &&
            !_frameProps.ContainsKey(parent) && !_onDemandParents.ContainsKey(parent) && !_frameLacks.Contains(parent))
        {
            below = undrawn(parent);

            if (below is null)
            {
                _frameLacks.Add(parent);
            }
            else
            {
                into[parent] = below;
            }
        }
    }

    /// <summary>
    /// What an entity asked for alone hangs from, which the frame does not hold (B1259). Apart from the frame's, so what asks for the
    /// frame's entities (<see cref="ParentOf"/>) is not told of them.
    /// </summary>
    private readonly Dictionary<int, SceneProp> _onDemandParents = [];

    /// <summary>A move parent: <see cref="ParentOf"/>, or one held for an entity asked for alone.</summary>
    private SceneProp? Above(int entity) => ParentOf(entity) ?? _onDemandParents.GetValueOrDefault(entity);

    /// <summary>The parents <see cref="PlaceFrame"/> asked for and did not get, so that each is asked for once a frame.</summary>
    private readonly HashSet<int> _frameLacks = [];

    /// <inheritdoc/>
    public ScenePose? PlaceOf(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        SceneProp above = prop;

        for (int budget = AnimatingEntity.MaximumFollowDepth; budget > 0 && above.AttachedTo is { } parent; budget--)
        {
            if (ParentOf(parent) is not { } next)
            {
                return null;
            }

            above = next;
        }

        // Still hanging at the end of the budget: a chain that loops, which stands nowhere.
        if (above.AttachedTo is not null)
        {
            return null;
        }

        return prop.AttachedTo is null ? prop.Pose : Absolute(prop, AnimatingEntity.MaximumFollowDepth);
    }

    /// <summary>Rewrites the frame's props (<see cref="PlaceFrame"/>) through a function, keeping each one it returns unchanged.</summary>
    /// <param name="rewrite">The prop to hold in place of each; the same object to keep it.</param>
    /// <remarks>
    /// For a state the frame changes after the selection and before its bones — the econ effects' fast-cull clear (B69 g),
    /// which <c>GetAimEntOrigin</c> reads of a move parent in any pass. Each pose's absolute poses are composed afresh.
    /// </remarks>
    public void RewriteFrame(Func<SceneProp, SceneProp> rewrite)
    {
        ArgumentNullException.ThrowIfNull(rewrite);

        _rewritten.Clear();

        foreach ((int entity, SceneProp prop) in _frameProps)
        {
            SceneProp after = rewrite(prop);

            if (!ReferenceEquals(after, prop))
            {
                _rewritten.Add((entity, after));
            }
        }

        foreach ((int entity, SceneProp after) in _rewritten)
        {
            _frameProps[entity] = after;
        }

        if (_rewritten.Count > 0)
        {
            _absolute.Clear();
        }
    }

    /// <summary><see cref="RewriteFrame"/>'s changes, reused.</summary>
    private readonly List<(int Entity, SceneProp Prop)> _rewritten = [];

    /// <summary>Replaces a pass list's prop with its resolved copy, and the frame's copy with it when it is the same object.</summary>
    /// <remarks>
    /// **The frame's copy must be the one the pass poses** (B729 review): `PlaceFrame` runs before the sequences are chosen
    /// and translated, so a parent brought up to date ahead of its later pass (<c>SimulateAhead</c>) took its wire sequence
    /// from the stale copy and kept it for the frame.
    /// </remarks>
    private void ReplaceProp(IList<SceneProp> list, int index, SceneProp resolved)
    {
        if (_frameProps.TryGetValue(resolved.EntityIndex, out SceneProp? framed) && ReferenceEquals(framed, list[index]))
        {
            _frameProps[resolved.EntityIndex] = resolved;
        }

        list[index] = resolved;
    }

    /// <summary>Each entity's absolute pose, composed once per pass — the engine's cached <c>m_rgflCoordinateFrame</c>.</summary>
    private readonly Dictionary<int, ScenePose> _absolute = [];

    /// <summary>
    /// Whether `Simulate` is still bringing the pass's entities up to date — so a parent's bones may not be posed yet and
    /// nothing composed from them is kept. Defensive: no construction tried (a child listed before a moving,
    /// attachment-bearing parent) shows a stale answer without it, so dropping it survives every test; kept on review.
    /// </summary>
    private bool _simulating;

    /// <summary>Bone-to-world folded with the model's bind pose, which is what the shader skins by.</summary>
    /// <remarks>
    /// **The one place <c>poseToBone</c> is applied, and it belongs here** — finding 35 section 7a.
    /// <c>IStudioRender::DrawModel</c> takes bone-to-world and nothing else
    /// (<c>istudiorender.h:329</c>); the composition happens at the boundary that owns the vertices.
    /// Keeping it out of the pose path is what leaves one array per entity with nothing to choose
    /// wrongly between.
    /// </remarks>
    private float[][] Skinning(int entity, IReadOnlyList<StudioBone> bones, BoneAccessor accessor) =>
        Skinning(entity, bones, accessor, _skinning[PoseHalf]);

    /// <summary><see cref="Skinning(int, IReadOnlyList{StudioBone}, BoneAccessor)"/> into a given set of buffers.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="bones">The model's bones.</param>
    /// <param name="accessor">The entity's built bones.</param>
    /// <param name="skinning">The buffers: a pose half's, which the draw reads, or the queries' own.</param>
    private static float[][] Skinning(int entity, IReadOnlyList<StudioBone> bones, BoneAccessor accessor, Dictionary<int, float[][]> skinning)
    {
        // **Reused per entity, because this ran once per bone per drawn prop per FRAME.** At around
        // 250 props of eighty bones that is twenty thousand twelve-float arrays every frame, and
        // the allocating overload was being called for every one of them.
        //
        // Measured 2026-08-25: gen0 was collecting 34 times a second. The first attempt at this
        // fixed FromQuaternion and the O(n²) override scan and bought about 20 ms of the 545 —
        // because THIS was the cost, and it was left alone. A plausible fix to the wrong line reads
        // exactly like a fix that did not help.
        //
        // Safe to reuse because an instance list is consumed within the frame that built it, and
        // the viewmodel's entities carry their own indices (4096-4098) so they cannot collide with
        // a world entity's buffer. A viewmodel wearable keeps its real index in that pass (B771), and
        // no world list holds it the same frame: `MomentScene.Build` moved it out of them.
        //
        // **One buffer per entity per pose half** (B581 rung 3): the frame in flight draws from the other half's.
        if (!skinning.TryGetValue(entity, out float[][]? buffer) ||
            buffer.Length != accessor.Count)
        {
            buffer = new float[accessor.Count][];

            for (int bone = 0; bone < buffer.Length; bone++)
            {
                buffer[bone] = new float[12];
            }

            skinning[entity] = buffer;
        }

        BoneSkinning.Fill(bones, accessor, buffer);

        return buffer;
    }

    /// <summary>Each entity's skinning matrices, reused between frames, one set per pose half.</summary>
    private readonly Dictionary<int, float[][]>[] _skinning = [[], [], []];

    /// <summary>The skinning a query (<see cref="SkinningOf"/>) builds: its own buffers, never one a draw was handed.</summary>
    /// <remarks>
    /// **By construction, not by call order** (review of rung 3): a decal's query runs between frames, when the pose half
    /// last written is the one in flight, so writing <see cref="_skinning"/> there would rewrite the bones being drawn. The
    /// query's projection reads the matrices on the game thread and keeps none of them for the draw.
    /// </remarks>
    private readonly Dictionary<int, float[][]> _queriedSkinning = [];

    /// <summary>The pose half this frame's pose writes (<see cref="PoseHalves"/>, B581 rung 3): 0 or 1; 0 without a device.</summary>
    /// <remarks>Selects the per-entity buffers the draw reads by reference — skinning matrices and face streams — so a
    /// pose never rewrites what the frame in flight is drawing. Instance lists and their matrices are per list, and the
    /// scene hands each half its own list.</remarks>
    internal int PoseHalf { get; set; }
}
