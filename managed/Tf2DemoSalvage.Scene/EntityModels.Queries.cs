using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>Every attachment of one entity, resolved once — Valve's <c>PutAttachment</c>.</summary>
    /// <remarks>
    /// **Cleared per PASS rather than per frame**, in `Simulate` beside `_propsByEntity`. The
    /// viewmodel pass corrects its attachments for the viewmodel's projection and the world pass
    /// does not, so a table carried between them would be wrong for one of the two. The reserved
    /// viewmodel entity indices mean the two passes cannot collide today; clearing anyway is what
    /// keeps that from becoming load-bearing.
    /// </remarks>
    private readonly Dictionary<int, float[][]> _attachments = [];

    /// <summary>`PropTransform.Identity.ToMatrix()`, the wearer an attachment is resolved against, computed once (B599).</summary>
    private static readonly float[] IdentityWearer = PropTransform.Identity.ToMatrix();

    /// <summary>Resolves every attachment a wearer declares, once.</summary>
    /// <remarks>
    /// **<c>SetupBones_AttachmentHelper</c>, `c_baseanimating.cpp:2055`**, loop and all:
    ///
    /// <code>
    ///   for (int i = 0; i &lt; hdr-&gt;GetNumAttachments(); i++)
    ///   {
    ///       const mstudioattachment_t &amp;pattachment = hdr-&gt;pAttachment( i );
    ///       int iBone = hdr-&gt;GetAttachmentBone( i );
    ///       if ( (pattachment.flags &amp; ATTACHMENT_FLAG_WORLD_ALIGN) == 0 )
    ///           ConcatTransforms( GetBone( iBone ), pattachment.local, world );
    ///       else
    ///           ...position only, identity rotation...
    ///       FormatViewModelAttachment( i, world );
    ///       PutAttachment( i + 1, world );
    ///   }
    /// </code>
    ///
    /// **The correction is inside the loop, applied to every attachment**, which is why it lives
    /// here rather than at the one call site that used to need it.
    /// </remarks>
    private float[][] AttachmentsOf(
        int entity, AnimatingEntity wearer, IReadOnlyList<StudioAttachment> attachments)
    {
        if (_attachments.TryGetValue(entity, out float[][]? cached))
        {
            return cached;
        }

        float[][] resolved = new float[attachments.Count][];

        // **On the stack until the one kept per attachment** (B599): the bone's copy, the identity wearer, the
        // concatenation, the model matrix and the product were five arrays per attachment per pass. The engine's
        // `SetupBones_AttachmentHelper` composes into a stack `matrix3x4_t world` and `PutAttachment` copies it into the
        // entity's preallocated `m_Attachments` (`c_baseanimating.cpp:2055`).
        Span<float> placed = stackalloc float[16];

        // **A decapitated corpse answers its `head` attachment from the head left on** (B762): `C_TFRagdoll::GetAttachment`
        // returns `m_mHeadAttachment`, read under `m_bBaseTransform` (`c_tf_player.cpp:1321-1333`, `:1380-1386`), so the blood
        // spurts from where the head was rather than from a bone scaled to nothing.
        int head = wearer.Pose is SkeletonPose { Decapitated: true } ? Named(attachments, "head") : -1;

        for (int index = 0; index < attachments.Count; index++)
        {
            StudioAttachment attachment = attachments[index];

            if (attachment.Bone < 0 || attachment.Bone >= wearer.Bones.Count)
            {
                continue;
            }

            ReadOnlySpan<float> bone = index == head && ((SkeletonPose)wearer.Pose).Undecapitated(attachment.Bone) is { } kept
                ? kept
                : wearer.Bones.Bone(attachment.Bone);

            AttachmentPlacement.Matrix(
                bone,
                attachment.Local,
                IdentityWearer,
                attachment.IsWorldAligned,
                placed);

            float[] placement = MatrixConvention.BoneMatrixOf(placed);

            // **`FormatViewModelAttachment`, a virtual whose base body is EMPTY** — nothing for a
            // world model, everything for a viewmodel, which is why a null projection here is that
            // empty body rather than a missing feature. Only the POSITION moves: Valve reads the
            // matrix's translation, corrects it and writes it back with `PositionMatrix`, leaving
            // the rotation the bone gave it.
            if (ViewmodelProjection is { } projection && IsViewmodel(entity))
            {
                (float x, float y, float z) = ViewmodelAttachment.Correct(
                    (placement[3], placement[7], placement[11]),
                    projection.Eye,
                    projection.Right,
                    projection.Up,
                    projection.Forward,
                    projection.WorldFieldOfView,
                    projection.ViewmodelFieldOfView);

                placement[3] = x;
                placement[7] = y;
                placement[11] = z;
            }

            resolved[index] = placement;
        }

        _attachments[entity] = resolved;

        return resolved;
    }

    /// <summary>The demo time the last pass simulated to, which an attachment asked between passes is posed at.</summary>
    private double _simulatedSeconds;

    /// <summary>Where one of an entity's named attachments is — <c>LookupAttachment</c> then <c>GetAttachment</c>.</summary>
    /// <param name="entity">The entity, such as a player's active weapon.</param>
    /// <param name="name">The attachment's name; <c>FireBullet</c> asks for <c>muzzle</c>.</param>
    /// <returns>Its world position, or null when the entity is not posed here or its model has no such point.</returns>
    /// <remarks>
    /// **Case-insensitive, and absence is an answer.** `Studio_FindAttachment` compares with `stricmp`, and
    /// `LookupAttachment` returns 0 for a miss, which `GetAttachment` refuses, so `FireBullet` keeps its own start.
    /// Resolved through the same per-pass table the worn items use, so a weapon asked twice in one pass costs one
    /// bone setup — `SetupBones( …, BONE_USED_BY_ATTACHMENT, … )` is what `GetAttachment` runs.
    /// </remarks>
    public (float X, float Y, float Z)? AttachmentPosition(int entity, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Attachment(entity, AttachmentPick.ByName(name));
    }

    /// <summary>Where an entity's attachment is by the engine's own number — `GetAttachment( iAttachment )`, 1-based.</summary>
    /// <param name="entity">The entity, such as a sentry gun.</param>
    /// <param name="number">The attachment number a dispatch carries; 0 is none.</param>
    /// <returns>Its world position, or null when the entity is not posed here or has no such attachment.</returns>
    public (float X, float Y, float Z)? AttachmentPosition(int entity, int number) =>
        Attachment(entity, AttachmentPick.Numbered(number));

    /// <summary>An attachment as a particle control point: `PATTACH_POINT_FOLLOW`'s origin and orientation.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment number, 1-based.</param>
    /// <returns>The point, or null when the entity is not posed here or has no such attachment.</returns>
    /// <remarks>
    /// `MatrixVectors( attachmentToWorld, &amp;forward, &amp;right, &amp;up )`: forward is the matrix's first column, up its third,
    /// and right the NEGATED second, because a Source matrix's second axis points left.
    /// </remarks>
    public ParticleControlPoint? AttachmentPoint(int entity, int number) =>
        PointOf(AttachmentMatrix(entity, AttachmentPick.Numbered(number)));

    /// <summary>A named attachment as a particle control point — `PATTACH_POINT_FOLLOW` on `LookupAttachment( name )`.</summary>
    /// <param name="entity">The entity, such as a weapon.</param>
    /// <param name="name">The attachment's name, such as <c>muzzle</c>.</param>
    /// <returns>The point, or null when the entity is not posed here or its model has no such attachment.</returns>
    public ParticleControlPoint? AttachmentPoint(int entity, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return PointOf(AttachmentMatrix(entity, AttachmentPick.ByName(name)));
    }

    /// <summary>
    /// The networked view model's model this frame, which <see cref="AttachmentIndex"/> reads for
    /// <see cref="ViewmodelScene.ArmsEntityIndex"/> before the viewmodel pass has posed it (B69 g); null for none.
    /// </summary>
    public string? ViewModelModel { get; set; }

    /// <summary>
    /// <c>LookupAttachment( name )</c>: the one-based index of an entity's attachment of that name in its model this frame,
    /// 0 (<c>INVALID_PARTICLE_ATTACHMENT</c>) for none — read from the model, so it needs no bones (B69 g).
    /// </summary>
    /// <param name="entity">The entity: a prop of the frame, or the view model (<see cref="ViewModelModel"/>).</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The index, or 0.</returns>
    /// <remarks>
    /// An entity the frame does not list answers from the model it was last posed with. A gone econ item's <c>Release</c>
    /// asks its own last decided model by path instead (<see cref="EconParticleItem.Model"/>, B69 review 7), so no
    /// last-frame answer is kept here for every caller. A model not yet packed is read through <see cref="Geometry"/>.
    /// </remarks>
    public int AttachmentIndex(int entity, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        string? model = entity == ViewmodelScene.ArmsEntityIndex && ViewModelModel is { } viewModel
            ? viewModel
            : null;

        // One only asked for on demand is no more here than before it was (B1259).
        if (model is null && !_askedAlone.Contains(entity))
        {
            model = _entityModels.GetValueOrDefault(entity);
        }

        if (_frameProps.TryGetValue(entity, out SceneProp? prop))
        {
            model = prop.ModelPath;
        }

        return string.IsNullOrEmpty(model) ? 0 : ModelAttachmentIndex(model, name);
    }

    /// <summary><c>LookupAttachment( name )</c> on a model by its path, read through <see cref="Geometry"/> when not packed.</summary>
    /// <param name="model">The model's path.</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The one-based index, or 0.</returns>
    public int ModelAttachmentIndex(string model, string name)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(name);

        if ((_frames.GetValueOrDefault(model) ?? Geometry(model))?.Attachments is not { Count: > 0 } attachments)
        {
            return 0;
        }

        return Named(attachments, name) + 1;
    }

    /// <summary>
    /// An entity's <c>GetAbsOrigin()</c> and the axes of its <c>GetAbsAngles()</c> — <c>PATTACH_ABSORIGIN_FOLLOW</c>'s control
    /// point (<c>particle_property.cpp:633-640</c>), composed up its parent chain as <see cref="Absolute"/> composes it.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The point, or null when the frame holds no such entity.</returns>
    /// <remarks>
    /// **A bone-merged item without fast-cull answers its aim-ent origin** (B69): <c>GetAbsOrigin</c> runs
    /// <c>MoveToAimEnt</c>, whose <c>GetAimEntOrigin</c> sets the follow's bones up on demand
    /// (<c>c_baseentity.cpp:4387-4391</c>, <c>bone_merge_cache.cpp:227-259</c>); so this sets up the FOLLOW's bones, never the
    /// item's — an undrawn item whose effect is offered builds no skeleton and rolls no mask (B69 review) — as the lighting
    /// asks it (<see cref="AnimatingEntity.AimEntNow"/>).
    /// </remarks>
    public ParticleControlPoint? AbsOrigin(int entity)
    {
        if (ParentOf(entity) is not { } prop)
        {
            return null;
        }

        float[]? aimEnt = AimEntOf(prop, out int built);

        // The follow's build counted where it belongs (B243, B69 review H): asked from outside the pass — an effect's point —
        // it is a query's, as an attachment's is; inside, the pass's simulation's.
        if (_simulating)
        {
            BuildsSimulating += built;
        }
        else
        {
            AttachmentBuilds += built;
        }

        if (PointOf(aimEnt) is { } aimed)
        {
            return aimed;
        }

        // `GetAbsOrigin()` and `GetVectors()` (`c_baseentity.cpp:1348-1370`): an effect on a player faces along the map's axes whichever way he does, on the recorder as his view does.
        ScenePose pose = ParentChain.EntityToWorld(prop, Absolute(prop, AnimatingEntity.MaximumFollowDepth));
        (float fx, float fy, float fz) = AngleVectors.Forward(pose.Pitch, pose.Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(pose.Pitch, pose.Yaw, pose.Roll);
        (float ux, float uy, float uz) = AngleVectors.Up(pose.Pitch, pose.Yaw, pose.Roll);

        return new ParticleControlPoint(
            new Vector3(pose.X, pose.Y, pose.Z), new Vector3(fx, fy, fz), new Vector3(rx, ry, rz), new Vector3(ux, uy, uz));
    }

    /// <summary>
    /// <c>C_BaseAnimating::GetRootBone</c> as a control point — <c>PATTACH_ROOTBONE_FOLLOW</c>'s
    /// (<c>particle_property.cpp:642-656</c>, B69): <see cref="AnimatingEntity.RootBone"/>, a merged item's answer being its
    /// follow's bone.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The point, or null when the entity is not in the scene, not posed, or a merge matched no bone.</returns>
    public ParticleControlPoint? RootBone(int entity)
    {
        if (InScene(entity) is null || !_entities.TryGetValue(entity, out AnimatingEntity? animating))
        {
            return null;
        }

        Span<float> bone = stackalloc float[12];

        // `MatrixVectors( rootBone, … )` then `MatrixPosition`, as an attachment's point.
        return animating.RootBone(_simulatedSeconds, bone) ? PointOf(bone) : null;
    }

    /// <summary>The head bones <c>UpdateControlPoint</c> asks for, in its order (particle_property.cpp:569-581).</summary>
    private static readonly string[] HeadBones = ["bip_head", "prp_helmet", "prp_hat"];

    /// <summary>
    /// An entity's head bone as a control point — <c>particle_effect_use_head_origin</c> (particle_property.cpp:558-593, B69
    /// review K): <c>Studio_BoneIndexByName</c> for <c>bip_head</c>, then <c>prp_helmet</c>, then <c>prp_hat</c>, else bone 0;
    /// <c>GetBone( iBone )</c> then <c>MatrixVectors</c> and <c>MatrixPosition</c>.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The point, or null when it is not in the scene or has no skeleton.</returns>
    /// <remarks>
    /// **The bone as last set up, however old, no setup here**: <c>GetBone</c> is <c>m_BoneAccessor.GetBone</c>, a plain read
    /// of the cached bones with no age test (bone_accessor.h:102-108, c_baseanimating.h:724-727); the readable mask is only
    /// dropped by the NEXT setup's first request (c_baseanimating.cpp:2874-2883). So an undrawn item answers its last draw's
    /// bone in the engine too (B69 review 2). A merged item's bone is the wearer's it was merged onto.
    /// **Never set up: identity, at the world origin** — <c>OnNewModel</c> sizes the cache to the model and sets every bone
    /// to the identity (c_baseanimating.cpp:1085-1094), and <c>GetBone</c> never fails. A rewind is TF2's reload, so every
    /// entity after it is new and answers the identity until set up again (<see cref="ForgetEntities"/>, B676; B69 fifth
    /// round, item 1); a forward skip forgets nothing and keeps the last setup. *Interpolated:* that the reload destroys
    /// every client entity is B676's reading of the closed engine's skip back, not a cited line; and a model change keeping
    /// the bone count keeps the old bones in the engine.
    /// </remarks>
    public ParticleControlPoint? HeadBone(int entity)
    {
        // **Any entity the frame holds, drawn by a pass or not** — `GetBone` asks no draw — else it is gone.
        if (InScene(entity) is null && !_frameProps.ContainsKey(entity))
        {
            return null;
        }

        // Held but never posed (no animating state yet) is never set up too.
        if (!_entities.TryGetValue(entity, out AnimatingEntity? animating) || animating.ReadableBones == 0)
        {
            // A bone `OnNewModel` has just made: `SetIdentityMatrix` (c_baseanimating.cpp:1091).
            return PointOf(IdentityWearer);
        }

        if (!_entityModels.TryGetValue(entity, out string? model) ||
            !_frames.TryGetValue(model, out PropModels.ModelFrames? frames) ||
            frames.Skinned is not { Bones.Count: > 0 } skinned)
        {
            return null;
        }

        int bone = 0;

        foreach (string name in HeadBones)
        {
            if (BoneNamed(skinned, model, name) is >= 0 and int found)
            {
                bone = found;
                break;
            }
        }

        return PointOf(animating.Bones.Bone(bone));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// **Above Valve, a seek's** (D270): the engine never does this. A shadow's <c>DrawModel( STUDIO_SHADOWTEXTURE )</c>
    /// (clientshadowmgr.cpp:3774) sets up the bones of what no view draws, and a seek's window poses no shadow.
    /// ponytail: the pose is the moment's, where playing through keeps the last one a view or a shadow made; pose the window's
    /// casters if a hat long out of sight shows its effect in the wrong place.
    /// </remarks>
    public void SetUpUnposed(int entity)
    {
        if (!_entities.TryGetValue(entity, out AnimatingEntity? animating) || animating.ReadableBones != 0)
        {
            return;
        }

        // Its chain is placed first, as an attachment's is (B729).
        if (_unplaced.Count > 0 && _propsByEntity.TryGetValue(entity, out SceneProp? asked))
        {
            PlaceChain(asked);
        }

        animating.SetupBones(StudioBoneFlags.UsedByAnything, _simulatedSeconds);
    }

    /// <summary>
    /// <c>FormatViewModelAttachment( vecOrigin, true )</c> on a view-model effect's point-attached control point
    /// (<c>particle_property.cpp:625-628</c>, B69): the inverse of the correction <see cref="AttachmentsOf"/> gives a view
    /// model's attachments, so the effect drawn through the view model's projection lands where the corrected point does.
    /// </summary>
    /// <param name="point">The control point as placed in the world.</param>
    /// <returns>Its position moved, its axes kept; unchanged with no <see cref="ViewmodelProjection"/>.</returns>
    public ParticleControlPoint ViewModelEffectPoint(ParticleControlPoint point)
    {
        if (ViewmodelProjection is not { } projection)
        {
            return point;
        }

        (float x, float y, float z) = ViewmodelAttachment.Correct(
            (point.At.X, point.At.Y, point.At.Z),
            projection.Eye,
            projection.Right,
            projection.Up,
            projection.Forward,
            projection.WorldFieldOfView,
            projection.ViewmodelFieldOfView,
            inverse: true);

        return point with { At = new Vector3(x, y, z) };
    }

    /// <summary>`Studio_FindAttachment`: the first attachment of that name, compared without case; −1 for none.</summary>
    internal static int Named(IReadOnlyList<StudioAttachment> attachments, string name)
    {
        for (int index = 0; index < attachments.Count; index++)
        {
            if (string.Equals(attachments[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>An attachment's 3×4 matrix as a control point: forward, the negated left column as right, up.</summary>
    private static ParticleControlPoint? PointOf(float[]? matrix) => matrix is null ? null : PointOf((ReadOnlySpan<float>)matrix);

    /// <summary>A 3×4 matrix as a control point: forward, the negated left column as right, up.</summary>
    private static ParticleControlPoint PointOf(ReadOnlySpan<float> matrix) =>
        new(
            new Vector3(matrix[3], matrix[7], matrix[11]),
            new Vector3(matrix[0], matrix[4], matrix[8]),
            new Vector3(-matrix[1], -matrix[5], -matrix[9]),
            new Vector3(matrix[2], matrix[6], matrix[10]));

    /// <summary>`GetAttachment` for the attachment <paramref name="pick"/> chooses.</summary>
    private (float X, float Y, float Z)? Attachment(int entity, AttachmentPick pick) =>
        AttachmentMatrix(entity, pick) is { } placement ? (placement[3], placement[7], placement[11]) : null;

    /// <summary>`GetAttachment( number, matrix3x4_t )`: an attachment's place in the world, 3×4 row-major, by its number from 1.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment number.</param>
    /// <returns>The matrix, or null when the entity is not posed here or has no such attachment.</returns>
    internal float[]? AttachmentToWorld(int entity, int number) => AttachmentMatrix(entity, AttachmentPick.Numbered(number));

    /// <summary>The attachment's world matrix, 3×4 row-major, for the attachment <paramref name="pick"/> chooses.</summary>
    private float[]? AttachmentMatrix(int entity, AttachmentPick pick) => MatrixOn(InScene(entity), pick);

    private float[]? MatrixOn(SceneProp? held, AttachmentPick pick) =>
        held is not { } prop ? null : BakedAttachmentMatrix(prop, pick) ?? PosedAttachmentMatrix(prop.EntityIndex, pick);

    /// <inheritdoc/>
    public (float X, float Y, float Z)? AttachmentPositionOnDemand(int entity, int number) =>
        // `if ( number < 1 || … )` before `CalcAttachments` (`c_baseanimating.cpp:2129`): no attachment poses nothing.
        number >= 1 && MatrixOn(InScene(entity) ?? OnDemand(entity), AttachmentPick.Numbered(number)) is { } at ? (at[3], at[7], at[11]) : null;

    /// <summary>
    /// An entity by its index, whether or not the frame draws it or a view was handed it, dormant or not; null for one the client does
    /// not hold. A dormant one hangs from nothing. <see cref="MomentScene"/> sets it each frame (B1259).
    /// </summary>
    internal Func<int, SceneProp?>? Held { get; set; }

    /// <summary>What <see cref="OnDemand"/> was told this frame, so each entity is asked for once.</summary>
    private readonly Dictionary<int, SceneProp?> _onDemand = [];

    /// <summary>
    /// An entity no pass holds, its state brought up to date for this question alone (B1259): `CalcAttachments` calls `SetupBones` of
    /// whatever is asked (`c_baseanimating.cpp:2088-2094`). **It joins no pass**: what asks for the entities a pass posed is
    /// answered as before. Null for one the client does not hold, or that is no studio model: `C_BaseEntity::GetAttachment` answers
    /// its own origin (`c_baseentity.cpp:1916-1921`).
    /// </summary>
    private SceneProp? OnDemand(int entity)
    {
        if (!_frameProps.TryGetValue(entity, out SceneProp? prop) && !_onDemand.TryGetValue(entity, out prop))
        {
            prop = Held?.Invoke(entity);
            _onDemand[entity] = prop;
            HoldParents(prop, _onDemandParents);
        }

        if (prop is null || !Reads(prop))
        {
            return null;
        }

        if (!StateIsCurrent(entity))
        {
            // It may hang from an attachment of what is above it, whose bones are set up likewise (`c_baseentity.cpp:4330-4339`).
            SceneProp below = prop;

            for (int depth = 0; depth < MaxChainDepth && below.AttachedTo is { } parent && Above(parent) is { } above; depth++)
            {
                _ = Reads(above);
                below = above;
            }

            SimulateAhead(prop);
        }

        return prop;
    }

    /// <summary>Whether a prop is a studio model that can be read, reading it if nothing has yet.</summary>
    private bool Reads(SceneProp prop) => prop is { Kind: SceneModelKind.Studio, ModelPath.Length: > 0 } && LoadMdl(prop.ModelPath) is not null;

    /// <summary>
    /// The same on a model baked in its one pose, a rocket's: the engine poses it like any other, so its attachment rides its
    /// bone where the entity stands (B1024); null for any other model, or no such attachment.
    /// </summary>
    private float[]? BakedAttachmentMatrix(SceneProp prop, AttachmentPick pick)
    {
        if (!_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) ||
            frames is not { Skinned: null, BakedBones: { } bones, Attachments: { Count: > 0 } attachments } ||
            pick.In(attachments) is not (>= 0 and int point) ||
            attachments[point].Bone is not (>= 0 and int bone) || bone >= bones.Count)
        {
            return null;
        }

        // A gib's own: its placement is kept for its pose, which is where it was thrown from (B1026).
        Span<float> stands = stackalloc float[12];
        if (RagdollProps.IsGib(prop.ClassName))
        {
            ScenePose pose = Stood(prop);
            MatrixConvention.ToBoneMatrix(new PropTransform(pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll, pose.Scale), stands);
        }
        else
        {
            PlacementOf(prop).AsSpan(0, 12).CopyTo(stands);
        }

        MatrixConvention.Concatenate(stands, bones[bone], stands);
        Span<float> placed = stackalloc float[16];
        AttachmentPlacement.Matrix(stands, attachments[point].Local, IdentityWearer, attachments[point].IsWorldAligned, placed);
        return MatrixConvention.BoneMatrixOf(placed);
    }

    /// <summary>An entity's readable bones by usage bit, for a test of what a query built; 0 for one not held.</summary>
    internal int ReadableBonesOf(int entity) => _entities.TryGetValue(entity, out AnimatingEntity? animating) ? animating.ReadableBones : 0;

    /// <summary>Attachment queries that reached a bone setup, ever (finding 82).</summary>
    public long AttachmentQueries { get; private set; }

    /// <summary>Skeletons those queries built, counted at the build (finding 82).</summary>
    public long AttachmentBuilds { get; private set; }

    /// <summary>Queries that built a skeleton the entity had already built this frame (finding 82).</summary>
    public long AttachmentRebuilds { get; private set; }

    /// <summary>Time spent in those queries' bone setups, in stopwatch ticks (finding 82).</summary>
    public long AttachmentTicks { get; private set; }

    /// <summary>Of <see cref="AttachmentBuilds"/>: roots' builds, by the meter at the query (finding 105 A6).</summary>
    public long AttachmentRootBuilds { get; private set; }

    /// <summary>Of those: roots a threaded pre-pass would take (finding 105 A6).</summary>
    public long AttachmentEligibleBuilds { get; private set; }

    /// <summary>The eligible roots' own ticks in those queries (finding 105 A6).</summary>
    public long AttachmentEligibleTicks { get; private set; }

    /// <summary>The attachment matrix of an entity posed in the pass in flight, which the scene does not list yet.</summary>
    /// <remarks>For a move child's parent during `Simulate` (B551); everything asked from outside goes through
    /// <see cref="AttachmentMatrix"/>, which refuses an entity that has left the scene.</remarks>
    private float[]? PosedAttachmentMatrix(int entity, AttachmentPick pick)
    {
        // **A parent another pass of this frame poses, not yet brought up to date** (B729): every entity's state is current
        // before any bones in the engine, whichever view later draws it.
        // Only while a pass simulates: a query from outside one (an effect, a decal) comes after the frame's passes.
        if (_simulating && !_propsByEntity.ContainsKey(entity) && _frameProps.TryGetValue(entity, out SceneProp? later) &&
            !StateIsCurrent(entity))
        {
            SimulateAhead(later);
        }

        // Stryker disable all : a mutant that empties the guard body leaves the out variables unassigned
        // below (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (!_entities.TryGetValue(entity, out AnimatingEntity? animating) ||
            !_entityModels.TryGetValue(entity, out string? model) ||
            !_frames.TryGetValue(model, out PropModels.ModelFrames? frames) ||
            frames.Attachments is not { Count: > 0 } attachments)
        {
            return null;
        }

        // Stryker restore all
        int point = pick.In(attachments);

        if (point < 0)
        {
            return null;
        }

        // **A parent that is itself a move child is placed before its bones are built, and so is every entity above it**
        // (B729): `SetupBones` reads `GetRenderOrigin()`, which recomputes the transform up the whole chain on demand
        // (`c_baseanimating.cpp:2921`) — including a bone-merge follow, whose `SetupBones` the merge calls directly and
        // which no attachment query of ours would reach.
        if (_unplaced.Count > 0 && _propsByEntity.TryGetValue(entity, out SceneProp? asked))
        {
            PlaceChain(asked);
        }

        // **Counted where the bones are asked for** (finding 82, B243): how many queries, how many built a skeleton, how
        // many of those rebuilt one already built this frame, and the time, all carried from this call.
        long askedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        int buildsBefore = SkeletonPose.PoseBuilds;

        // **"This frame" is the engine's, which begins at the world pass** (`InvalidateBoneCaches`, once in `OnRenderStart`,
        // cdll_client_int.cpp:2163). The viewmodel and undrawn passes advance our clock again, so `BuiltThisFrame` read here,
        // after them, was false for every entity and this counter could only read 0 (finding 105 D).
        bool builtBefore = animating.BuiltSince(_worldBoneFrame);
        BoneSetupMeter meter = _boneFrames.Meter;
        (int rootsBefore, int eligibleBefore, long eligibleTicksBefore) = (meter.RootBuilds, meter.EligibleBuilds, meter.EligibleTicks);
        // **`CalcAttachments` is `SetupBones( NULL, -1, BONE_USED_BY_ATTACHMENT, gpGlobals->curtime )`** (finding 82,
        // `c_baseanimating.cpp:2088-2094`): an attachment asks for the attachment bones, and `SetupBones` widens that by
        // what is readable and by last frame's mask (`:2920`). This asked for every bone, so an entity nothing drew this
        // frame had its whole skeleton built to place one effect.
        bool posed = animating.SetupBones(StudioBoneFlags.UsedByAttachment, _simulatedSeconds);
        int built = SkeletonPose.PoseBuilds - buildsBefore;

        // Only queries from outside the pass — effects, decals, sounds — which is the cost finding 82 is ranking.
        if (!_simulating)
        {
            AttachmentQueries++;
            AttachmentBuilds += built;
            AttachmentRebuilds += builtBefore && built > 0 ? 1 : 0;
            AttachmentTicks += System.Diagnostics.Stopwatch.GetTimestamp() - askedAt;

            // By caller (finding 105 A6): the roots these queries build, which `g_PreviousBoneSetups` would list for the next
            // frame's pre-pass whatever asked (c_baseanimating.cpp:2897), and the eligible ones' own time.
            AttachmentRootBuilds += meter.RootBuilds - rootsBefore;
            AttachmentEligibleBuilds += meter.EligibleBuilds - eligibleBefore;
            AttachmentEligibleTicks += meter.EligibleTicks - eligibleTicksBefore;
        }

        return posed ? AttachmentsOf(entity, animating, attachments)[point] : null;
    }

    /// <summary>How far along a ray an entity's posed hitboxes let it get — <c>C_BaseAnimating::TestHitboxes</c>.</summary>
    /// <param name="entity">The entity, such as a player.</param>
    /// <param name="start">`ray.m_Start`.</param>
    /// <param name="delta">`ray.m_Delta`.</param>
    /// <param name="mask">The trace's contents mask.</param>
    /// <returns>The fraction, or null when it is not hit, not posed here, or has no hitboxes.</returns>
    /// <remarks>
    /// Set 0, which is `m_nHitboxSet` for every TF2 player; the bones as the last pass posed them, which is
    /// `GetBoneCache` after `SetupBones( …, BONE_USED_BY_HITBOX, … )`.
    /// </remarks>
    public float? TraceHitboxes(int entity, System.Numerics.Vector3 start, System.Numerics.Vector3 delta, int mask) =>
        HitboxHit(entity, start, delta, mask)?.Fraction;

    /// <summary>The same, with the hitbox struck and its side.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="start">The ray's start.</param>
    /// <param name="delta">Its extent.</param>
    /// <param name="mask">The trace's contents mask.</param>
    /// <returns>The hit; null for a miss, or an entity with no bones or hitboxes here.</returns>
    internal StudioHit? HitboxHit(int entity, System.Numerics.Vector3 start, System.Numerics.Vector3 delta, int mask)
    {
        if (BakedOf(entity) is { } still)
        {
            return StudioHitboxes.Hit(
                still.Frames.Hitboxes![0], bone => MatrixConvention.Concatenate(still.Placement, still.Frames.BakedBones![bone]), start, delta, mask,
                still.Scale, Origin(still.Placement));
        }

        // Stryker disable all : a mutant that empties the guard body leaves the out variables unassigned
        // below (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (InScene(entity) is not { } prop ||
            !_entities.TryGetValue(entity, out AnimatingEntity? animating) ||
            !_entityModels.TryGetValue(entity, out string? model) ||
            !_frames.TryGetValue(model, out PropModels.ModelFrames? frames) ||
            frames.Hitboxes is not { Count: > 0 } sets ||
            !animating.SetupBones(StudioBoneFlags.UsedByAnything, _simulatedSeconds))
        {
            return null;
        }

        // Stryker restore all
        return StudioHitboxes.Hit(
            sets[0], bone => animating.Bones.Bone(bone).ToArray(), start, delta, mask, prop.Pose.Scale, Origin(PlacementOf(prop)));
    }

    /// <summary>A placement's translation.</summary>
    private static System.Numerics.Vector3 Origin(float[] placement) => new(placement[3], placement[7], placement[11]);

    /// <summary>An entity of this pass whose model is baked in its one pose, hitboxes and all, and where it stands; null for any other.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>Its model and its placement, a 3×4 in Valve's layout.</returns>
    internal (string ModelPath, PropModels.ModelFrames Frames, float[] Placement, int Body, float Scale)? BakedOf(int entity) =>
        InScene(entity) is { } prop && _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) &&
        frames is { Skinned: null, BakedBones: not null, Hitboxes.Count: > 0 }
            ? (prop.ModelPath, frames, PlacementOf(prop), prop.Pose.Body, prop.Pose.Scale)
            : null;

    /// <summary>Whether <see cref="HitboxHit"/> can test an entity, so its null is a miss: `TestHitboxes` returns true.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>True for one with a model here, its bones and a hitbox.</returns>
    internal bool TestsHitboxes(int entity) =>
        BakedOf(entity) is not null ||
        (IsPosed(entity) && InScene(entity) is { } prop && _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) &&
            frames is { Skinned: not null, Hitboxes.Count: > 0 });

    /// <summary>The pass name of entities posed for a trace alone (`PoseForTrace`).</summary>
    private const string TracePass = "trace";

    /// <summary>
    /// Starts a trace's poses on a new bone frame with nothing kept, so what is posed next depends on its own prop alone
    /// (<see cref="HostBodies"/>).
    /// </summary>
    internal void BeginTracePoses()
    {
        ForgetEntities();
        BeginScenes();
        _boneFrames.Advance();
    }

    /// <summary>
    /// Brings one entity's animation state up to date so <see cref="TraceHitboxes"/> can set up its bones: no draw, no light,
    /// and its model held for its bones and hitboxes with no vertex packed.
    /// </summary>
    /// <param name="prop">The entity, following no other.</param>
    /// <param name="models">A model's frames by its path, or null for none.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    internal void PoseForTrace(SceneProp prop, Func<string, PropModels.ModelFrames?> models, double seconds) =>
        PoseForTrace([prop], models, seconds);

    /// <summary>The same for an entity and what follows it.</summary>
    /// <param name="props">The entity first, then its followers.</param>
    /// <param name="models">A model's frames by its path, or null for none.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <returns>Whether every model is held; none is posed otherwise.</returns>
    internal bool PoseForTrace(IReadOnlyList<SceneProp> props, Func<string, PropModels.ModelFrames?> models, double seconds)
    {
        foreach (SceneProp prop in props)
        {
            if (!HoldForTrace(prop.ModelPath, models))
            {
                return false;
            }
        }

        Simulate(props, seconds);

        if (!_scenes.TryGetValue(TracePass, out Dictionary<int, SceneProp>? scene))
        {
            scene = [];
            _scenes[TracePass] = scene;
        }

        foreach (SceneProp prop in props)
        {
            scene[prop.EntityIndex] = prop;
        }

        return true;
    }

    /// <summary>Has a corpse posed for a trace take its bones from its ragdoll.</summary>
    /// <param name="entity">The corpse.</param>
    /// <param name="ragdoll">It.</param>
    internal void PoseByRagdoll(int entity, IvpRagdoll ragdoll)
    {
        if (_entities.TryGetValue(entity, out AnimatingEntity? animating))
        {
            animating.Ragdoll = ragdoll.PoseHook;
            animating.RagdollOrigin = ragdoll.State()[0].Position;
            animating.InvalidateBoneCache();
        }
    }

    /// <summary>Holds a model for its bones, hitboxes and body parts, with no vertex packed.</summary>
    /// <param name="modelPath">The model.</param>
    /// <param name="models">A model's frames by its path, or null for none.</param>
    /// <returns>Whether it is held.</returns>
    internal bool HoldForTrace(string modelPath, Func<string, PropModels.ModelFrames?> models)
    {
        if (_frames.ContainsKey(modelPath))
        {
            return true;
        }

        if (models(modelPath) is not { } frames)
        {
            return false;
        }

        _frames[modelPath] = frames;
        _modelsGeneration++;

        return true;
    }

    /// <summary>
    /// An entity's hitboxes as the last pass posed them — <c>CParticleSystemQuery::GetControllingObjectHitBoxInfo</c>
    /// (`particlesystemquery.cpp:392-462`), for a particle effect that is born on and rides a model (B538).
    /// </summary>
    /// <param name="entity">The entity, such as a player.</param>
    /// <returns>
    /// Set 0's boxes on their bones, in set order, and the origin the entity had when they were posed; null when it is
    /// not posed here or has none.
    /// </returns>
    /// <remarks>
    /// **The origin is the pose's own, not the frame's.** The frame a seek lands on asks before its models are posed
    /// again, and bones from the tick before paired with this tick's origin put a two-second catch-up hundreds of
    /// units off its player — seen, as a patient's pluses hanging where he had stood a minute earlier.
    /// </remarks>
    public (IReadOnlyList<ModelHitbox> Boxes, System.Numerics.Vector3 PosedAt)? PosedHitboxes(int entity)
    {
        // One baked in its one pose has its boxes too, where it stands: a piece of the dead (B1303).
        if (BakedOf(entity) is { } still)
        {
            IReadOnlyList<StudioHitbox> own = still.Frames.Hitboxes![0];
            ModelHitbox[] boxes = new ModelHitbox[own.Count];

            for (int index = 0; index < boxes.Length; index++)
            {
                boxes[index] = ModelHitbox.On(
                    own[index].Min, own[index].Max, MatrixConvention.Concatenate(still.Placement, still.Frames.BakedBones![own[index].Bone]));
            }

            return (boxes, Origin(still.Placement));
        }

        // Stryker disable all : a mutant that empties the guard body leaves the out variables unassigned
        // below (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (InScene(entity) is not { } seen ||
            !_entities.TryGetValue(entity, out AnimatingEntity? animating) ||
            !_entityModels.TryGetValue(entity, out string? model) ||
            !_frames.TryGetValue(model, out PropModels.ModelFrames? frames) ||
            frames.Hitboxes is not { Count: > 0 } sets ||
            !animating.SetupBones(StudioBoneFlags.UsedByAnything, _simulatedSeconds))
        {
            return null;
        }

        // Stryker restore all
        ModelHitbox[] posed = new ModelHitbox[sets[0].Count];

        for (int index = 0; index < posed.Length; index++)
        {
            StudioHitbox box = sets[0][index];

            posed[index] = ModelHitbox.On(box.Min, box.Max, animating.Bones.Bone(box.Bone));
        }

        // **A bone-merged item's boxes are on its wearer's bones, posed where the wearer stood** (B903): the item's own pose
        // is (0, 0, 0) by construction, and carrying its boxes by a control point minus that zero moved them a world away.
        // Through what the wearer hangs from in turn (B1254).
        ScenePose origin = seen is { AttachedTo: { } wearer, Follows: true } && InScene(wearer) is { } worn ? PlaceOf(worn) ?? worn.Pose : seen.Pose;

        // One that hangs without following: its pose is its offset, and the transform its bones were just built by is where it stood (B1254).
        if (seen is { AttachedTo: not null, Follows: false } && animating.Pose is SkeletonPose { EntityTransform: { Count: 12 } stood })
        {
            return (posed, new System.Numerics.Vector3(stood[3], stood[7], stood[11]));
        }

        return (posed, new System.Numerics.Vector3(origin.X, origin.Y, origin.Z));
    }

    /// <summary>
    /// The point on one of an entity's posed hitboxes nearest a viewer — <c>ComputeBeamEntPosition</c>'s hitbox branch
    /// (`view_beams.cpp:233-257`), for a beam flagged <c>FBEAM_USE_HITBOXES</c>.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The hitbox, ONE-based as the beam's attachment index carries it: <c>pHitbox( nAttachment - 1 )</c>.</param>
    /// <param name="viewer"><c>MainViewOrigin()</c>.</param>
    /// <returns>The world point, or null when the entity is not posed here or has no such box.</returns>
    /// <remarks>
    /// <code>
    /// VectorITransform( vecViewPt, *hitboxbones[ pHitbox-&gt;bone ], vecLocalViewPt );
    /// CalcClosestPointOnAABB( pHitbox-&gt;bbmin, pHitbox-&gt;bbmax, vecLocalViewPt, vecLocalClosestPt );
    /// VectorTransform( vecLocalClosestPt, *hitboxbones[ pHitbox-&gt;bone ], pt );
    /// </code>
    ///
    /// Set 0, which is <c>m_nHitboxSet</c> for everything TF2 draws; the guard is the engine's
    /// <c>set-&gt;numhitboxes &gt;= nAttachment &amp;&amp; nAttachment &gt; 0</c>.
    /// </remarks>
    public System.Numerics.Vector3? HitboxPointNearest(int entity, int number, System.Numerics.Vector3 viewer)
    {
        if (number < 1 ||
            (InScene(entity) ?? OnDemand(entity)) is null ||
            !_entities.TryGetValue(entity, out AnimatingEntity? animating) ||
            !_entityModels.TryGetValue(entity, out string? model) ||
            !_frames.TryGetValue(model, out PropModels.ModelFrames? frames) ||
            frames.Hitboxes is not { Count: > 0 } sets || number > sets[0].Count ||
            !animating.SetupBones(StudioBoneFlags.UsedByAnything, _simulatedSeconds))
        {
            return null;
        }

        StudioHitbox hitbox = sets[0][number - 1];
        ReadOnlySpan<float> m = animating.Bones.Bone(hitbox.Bone);
        System.Numerics.Vector3 relative = viewer - new System.Numerics.Vector3(m[3], m[7], m[11]);

        // Into the bone's frame — the rotation's transpose, which is `VectorITransform`.
        System.Numerics.Vector3 local = new(
            (m[0] * relative.X) + (m[4] * relative.Y) + (m[8] * relative.Z),
            (m[1] * relative.X) + (m[5] * relative.Y) + (m[9] * relative.Z),
            (m[2] * relative.X) + (m[6] * relative.Y) + (m[10] * relative.Z));

        System.Numerics.Vector3 closest = System.Numerics.Vector3.Clamp(local, hitbox.Min, hitbox.Max);

        return new System.Numerics.Vector3(
            (m[0] * closest.X) + (m[1] * closest.Y) + (m[2] * closest.Z) + m[3],
            (m[4] * closest.X) + (m[5] * closest.Y) + (m[6] * closest.Z) + m[7],
            (m[8] * closest.X) + (m[9] * closest.Y) + (m[10] * closest.Z) + m[11]);
    }

    /// <summary>Each pass's entities as its last run saw them, by pass name — see <see cref="Instances"/>.</summary>
    private readonly Dictionary<string, Dictionary<int, SceneProp>> _scenes = new(StringComparer.Ordinal);

    /// <summary>Drops every pass's scene, so a frame starts with none and a pass it skips holds nothing.</summary>
    /// <remarks>
    /// **A skipped pass must not keep the last frame's props.** The undrawn and hidden passes are skipped on an empty
    /// list, the viewmodel's when first person is off; each kept its previous scene, and <see cref="InScene"/> answers
    /// from the first pass holding an entity — so a zoomed recorder answered with his stale undrawn prop, and one who
    /// left while zoomed stayed in the scene for good. Called once a frame before the first pass; the dictionaries are
    /// kept, so this allocates nothing.
    /// </remarks>
    internal void BeginScenes()
    {
        foreach (Dictionary<int, SceneProp> scene in _scenes.Values)
        {
            scene.Clear();
        }
    }

    /// <summary>The entity as the latest pass that holds it saw it, or null when no pass does — it has left the scene.</summary>
    private SceneProp? InScene(int entity)
    {
        foreach (Dictionary<int, SceneProp> scene in _scenes.Values)
        {
            if (scene.TryGetValue(entity, out SceneProp? prop))
            {
                return prop;
            }
        }

        // A static prop is in the level whether or not a view reached it this frame (finding 83 item 1).
        return _staticByEntity.GetValueOrDefault(entity);
    }

    /// <summary>Whether an entity has been posed by a pass here, so a question about its attachments has an answer.</summary>
    /// <param name="entity">The entity index.</param>
    /// <returns><c>true</c> once a pass has built its skeleton.</returns>
    public bool IsPosed(int entity) => _entities.ContainsKey(entity) && !_askedAlone.Contains(entity);

    /// <summary>
    /// An entity's model, skinning matrices and body as the last pass drew it — the pose `CModelRender::AddDecal` sets up
    /// bones for when a decal lands (B415); null for an entity not in this pass or with no skinned model.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The model path, its pose-to-world matrices, `m_nBody` and the model's body parts.</returns>
    /// <remarks>
    /// **Posed on demand, drawn or not** — `CModelRender::AddDecal` calls `SetupBones` itself, so a player out of view
    /// still takes the decal. Reading only what the draw pass left refused 60 of 100 f12 hits and projected the rest of
    /// an off-screen player's onto the pose he last drew with. `SetupBones` is cached per frame, so a drawn entity costs
    /// nothing more.
    /// </remarks>
    public (string Model, IReadOnlyList<float[]> Bones, int Body, IReadOnlyList<(int Base, int Count)>? Parts)? SkinningOf(int entity)
    {
        if (InScene(entity) is not { } prop ||
            !_entities.TryGetValue(entity, out AnimatingEntity? animating) ||
            !_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) ||
            frames.Skinned is not { } skinned ||
            !animating.SetupBones(StudioBoneFlags.UsedByAnything, _simulatedSeconds))
        {
            return null;
        }

        // Into the query's own buffers: the pose half last written is the one a frame in flight may be drawing.
        return (prop.ModelPath, Skinning(entity, skinned.Bones, animating.Bones, _queriedSkinning), prop.Pose.Body, frames.BodyParts);
    }

    /// <summary>Whether an entity is one of the viewmodel pass's own.</summary>
    /// <remarks>
    /// **The reserved indices rather than a new flag**, because <see cref="ViewmodelScene"/> already
    /// owns that numbering and a second answer to "is this a viewmodel" is a second thing to
    /// disagree with.
    /// </remarks>
    private static bool IsViewmodel(int entity) =>
        entity is ViewmodelScene.ArmsEntityIndex
            or ViewmodelScene.WeaponEntityIndex
            or ViewmodelScene.OffHandEntityIndex;

    /// <summary>Where each entity's light is sampled, so a worn item can borrow its wearer's.</summary>
    private readonly Dictionary<int, (float X, float Y, float Z)> _lightPoints = [];

    /// <summary>Every DRAWABLE entity's placement, for items that have no bones to carry one.</summary>
    /// <remarks>
    /// **A model this project bakes rather than skins still gets worn on things**, and it has no
    /// skeleton to fold its wearer's placement into — so it needs the wearer's transform the way
    /// everything did before D88. Two viewer tests caught this within minutes of the swap, which is
    /// exactly what they are for.
    ///
    /// **The engine has no such case, and that is worth being precise about rather than glossing.**
    /// Valve's equivalent is <c>STUDIOHDR_FLAGS_STATIC_PROP</c>, which still goes through
    /// <c>SetupBones</c> and gets ONE bone — <c>MatrixCopy( parentTransform, GetBoneForWrite( 0 ) )</c>
    /// at <c>c_baseanimating.cpp:2953</c>. Ours is a different distinction: a performance choice
    /// about which models are worth skinning at all, made by this project and not by the format. So
    /// the fallback is ours to carry, and it is declared here rather than left to look like Valve's.
    ///
    /// Keyed only for props that pass the drawable and batch checks, so "the wearer is not being
    /// drawn" is answerable without depending on which order the draw loop reaches them in.
    /// </remarks>
    private readonly Dictionary<int, PropTransform> _drawnPlacements = [];

    /// <summary>Where EVERY entity is this frame, drawn or not, for resolving a parent.</summary>
    /// <remarks>
    /// **Separate from `_drawnPlacements` because they answer different questions**
    /// (B231). That one says "is my wearer on screen", which is what `if ( baseDrawn )` asks before
    /// hanging a hat; this one says "where is my parent", which `CalcAbsolutePosition` asks with no
    /// regard for whether the parent renders. Every gate on `cp_fulgur` hangs off an invisible
    /// `func_door`, so the second map is the only one that can place them.
    /// </remarks>
    private readonly Dictionary<int, PropTransform> _parentPlacements = [];

    /// <summary>This entity's animating object, rebuilt when its model changes.</summary>
    private AnimatingEntity EntityFor(SceneProp prop, PropModels.SkinnedModel skinned)
    {
        if (_entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? existing) &&
            _entityModels.TryGetValue(prop.EntityIndex, out string? was) &&
            string.Equals(was, prop.ModelPath, StringComparison.Ordinal))
        {
            return existing;
        }

        // The factory rather than nothing, so the bone-merge pairing reaches the log. That line was
        // deleted with EntityModelSet.Merge and its absence left a viewer run unable to say whether
        // weapons had paired with the players holding them.
        // **Counted because a spike needs a cause and this is the only per-moment discontinuity in
        // the pose path.** Everything else here runs for every entity every frame; this runs the
        // first time an entity is seen and when its model changes. Five of seven slow moments were
        // dominated by bone work at 50-162 ms against a 3 ms median, and a median that low says the
        // steady path is not what spikes (B189).
        EntitiesBuilt++;

        AnimatingEntity animating = new(skinned.NewSkeleton(), _boneFrames, _loggers);

        _entities[prop.EntityIndex] = animating;
        _entityModels[prop.EntityIndex] = prop.ModelPath;

        // A new object has had no update this frame, whatever its slot's last one was (B729 review).
        _stateFor.Remove(prop.EntityIndex);

        // **`OnNewModel` empties the transitioner, the current blend included** (`m_SequenceTransitioner.RemoveAll()`,
        // `c_baseanimating.cpp:1026`; B880 review 1, the cavecrew reviewer): a new model fades nothing of the old one's
        // sequences, and its first setup pushes nothing.
        _transitions.Remove(prop.EntityIndex);

        return animating;
    }

    /// <summary>Which occupant of each slot this set's per-entity state belongs to, by its serial (B727).</summary>
    private readonly Dictionary<int, int> _occupants = [];

    /// <summary>Forgets a slot's state when a new occupant has taken it — a new entity is a new object (B727).</summary>
    /// <remarks>
    /// **`C_BaseEntity::Init( entnum, iSerialNum )`** (`c_baseentity.cpp:1088-1125`): a new serial is a new C++ object, and
    /// its constructor starts from nothing — no transition, no event walk, no IK, jiggle or bone cache
    /// (`c_baseanimating.cpp:673-748`), a barrel at rest (`tf_weapon_minigun.cpp:144-147`) — and `OnNewModel` runs for it.
    /// Keyed on the index and the model path, a newcomer with the same model kept all of it. One lookup per prop per call;
    /// a change removes entries, so the newcomer's first frame allocates what a first sighting does.
    /// </remarks>
    private void Occupy(SceneProp prop)
    {
        ref int serial = ref CollectionsMarshal.GetValueRefOrAddDefault(_occupants, prop.EntityIndex, out bool known);

        if (known && serial != prop.SerialNumber)
        {
            Forget(prop.EntityIndex);
        }

        serial = prop.SerialNumber;
    }

    /// <summary>Every piece of state this set keeps for one entity, removed.</summary>
    /// <remarks>
    /// What is rewritten every frame before it is read (placements, light points, the pass's scene) or is a reused
    /// buffer (skinning matrices) is not state and stays; so do the static props' own maps, which no entity shares.
    /// </remarks>
    private void Forget(int entity)
    {
        _entities.Remove(entity);
        _askedAlone.Remove(entity);
        _entityModels.Remove(entity);
        _pendingBlends.Remove(entity);
        _transitions.Remove(entity);
        _cycles.Remove(entity);
        _shadowBias.Remove(entity);
        _faces.Remove(entity);
        _delays.Remove(entity);
        // Every half, the seek's undrawn one included (B876 review 9).
        for (int half = 0; half < PoseHalves.Count; half++)
        {
            _faceShading[half].Remove(entity);
            _lastFace[half].Remove(entity);
        }
        _stateFor.Remove(entity);

        // The model instance's light history (`r_lightaverage`): a new entity's instance is new.
        LightAverage.Forget(entity);
    }

    /// <summary>Every entity's built-up state forgotten, as a reload makes every entity new (a rewind, B527).</summary>
    /// <remarks>
    /// The static props keep theirs: they are no entity, and a reload builds them as they were.
    /// </remarks>
    public void ForgetEntities()
    {
        foreach (int entity in _occupants.Keys)
        {
            Forget(entity);
        }
    }

    /// <summary>The pose parameters an entity was last posed with.</summary>
    /// <param name="entityIndex">Slot in the entity table.</param>
    /// <returns>The values the blend received, or empty if the entity has not been posed.</returns>
    /// <remarks>
    /// **The value CARRIED, not a second computation of it** (B243). This reports the array
    /// `Simulate` handed to the skeleton, so a probe or a test reading it is asking what the blend
    /// actually used rather than re-deriving what it should have been — the distinction that made
    /// eight diagnostics lie in two sessions.
    /// </remarks>
    public IReadOnlyList<float> PoseValuesOf(int entityIndex) =>
        _entities.TryGetValue(entityIndex, out AnimatingEntity? animating) &&
        animating.Pose is SkeletonPose posed
            ? posed.PoseValues
            : [];

    /// <summary>
    /// The fading roots an entity's last bone setup built: the list itself, carried (B243, B589). Filled where the
    /// blend is built, not at simulate (B880).
    /// </summary>
    /// <param name="entityIndex">Slot in the entity table.</param>
    /// <returns>The entity's own list, or null if it has never been simulated.</returns>
    internal IReadOnlyList<FadingRoot>? TransitionsOf(int entityIndex) =>
        _pendingBlends.TryGetValue(entityIndex, out PendingBlend? pending) ? pending.Transitions : null;
}

/// <summary>
/// Which attachment a query asks for — by name (<c>LookupAttachment</c>) or by the engine's one-based number — as a value, so
/// a query captures nothing and allocates nothing (B69 review L).
/// </summary>
/// <param name="Name">The name, compared as <c>Studio_FindAttachment</c> does; null to pick by number.</param>
/// <param name="Number">The one-based number when there is no name.</param>
internal readonly record struct AttachmentPick(string? Name, int Number)
{
    /// <summary>A pick by name.</summary>
    public static AttachmentPick ByName(string name) => new(name, 0);

    /// <summary>A pick by one-based number.</summary>
    public static AttachmentPick Numbered(int number) => new(null, number);

    /// <summary>The attachment's index in the model's list, −1 for none.</summary>
    public int In(IReadOnlyList<StudioAttachment> attachments)
    {
        if (Name is { } name)
        {
            return EntityModelSet.Named(attachments, name);
        }

        return Number >= 1 && Number <= attachments.Count ? Number - 1 : -1;
    }
}
