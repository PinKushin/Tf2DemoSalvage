using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>`rotdamping *= 6.f` on a decapitated head (`c_tf_player.cpp:7498`).</summary>
    private const float HeadRotationDamping = 6f;

    /// <summary>Poses every corpse as the client's physics has it, seen or not (B58).</summary>
    /// <param name="props">Every prop this moment carries, before any cull.</param>
    /// <param name="seconds">The demo clock.</param>
    /// <remarks>
    /// **Before `SetupBones`**, because `Advance` attaches the hook that call runs — the engine's order, where `m_pRagdoll` is set by the time
    /// `BuildTransformations` tests it. The host stepped them, whatever is in view (<see cref="ClientPhysics"/>).
    /// </remarks>
    private void AdvanceCorpses(IReadOnlyList<SceneProp> props, double seconds)
    {
        _corpseRequests.Clear();

        for (int index = 0; index < props.Count; index++)
        {
            SceneProp prop = props[index];

            // Only one whose model declares joints; `Ragdoll` is null for all but 37 models.
            if ((prop.ClassName == RagdollProps.RagdollClassName || RagdollProps.IsGib(prop.ClassName)) &&
                _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? entry) && entry.Ragdoll is not null)
            {
                _corpseRequests.Add(new CorpseRequest(prop.EntityIndex, _entities.GetValueOrDefault(prop.EntityIndex)));
            }
        }

        Corpses.Advance(_corpseRequests, seconds);
    }

    /// <summary>What a corpse or a gib starts its physics as (<see cref="CorpseBodies"/>), on a set of its own at the tick it starts.</summary>
    /// <param name="corpse">It, at its death.</param>
    /// <param name="seconds">Curtime at <see cref="CurrentTick"/>.</param>
    /// <returns>It; null for one whose model has no ragdoll, or a corpse with no pose.</returns>
    /// <remarks>
    /// **The steps a drawn frame runs for a corpse, in the same order**: <see cref="Occupy(IList{SceneProp})"/>, then the bone clock and
    /// <c>Simulate</c>, then its bones.
    /// </remarks>
    internal CorpseSeed? SeedCorpse(SceneProp corpse, double seconds)
    {
        ArgumentNullException.ThrowIfNull(corpse);

        if (!_frames.TryGetValue(corpse.ModelPath, out PropModels.ModelFrames? entry) || entry.Ragdoll is not { } shape)
        {
            return null;
        }

        if (RagdollProps.IsGib(corpse.ClassName) || corpse.ClassName == RagdollProps.WearableGibClassName)
        {
            // **A gib is created at its spawn transform, not from a pose**: `CreateGibsFromList` hands `BreakModelCreateSingle` a position and
            // `params.angles`, the player's render angles, and a gib's one body is its model's own transform. It carries its throw in `Force` and
            // its spin in `RagdollVelocity` (`RagdollProps.Gibs`), the two arguments of the `AddVelocity` that makes it fly (B409).
            (float x, float y, float z, float w) = StudioBones.FromAngles(corpse.Pose.Pitch, corpse.Pose.Yaw, corpse.Pose.Roll);
            (Vector3, Quaternion) at = (new Vector3(corpse.Pose.X, corpse.Pose.Y, corpse.Pose.Z), new Quaternion(x, y, z, w));

            // A decapitated head's rotational damping, six times its own (`CreatePlayerGibs`, :7492-7499), B746.
            return new CorpseSeed(
                shape, [.. Enumerable.Repeat(at, shape.Elements.Count)], null, null, corpse.Force, Gib: true, corpse.RagdollVelocity,
                corpse.ClassName == RagdollProps.HeadGibClassName ? HeadRotationDamping : 1f);
        }

        // The pose of 0.05 seconds before first, as `GetRagdollInitBoneArrays` takes them, so the set is left at the one he starts in (B1227).
        bool lay = DeathOf(corpse) is not null;
        LimbSwing? swing = lay ? null : corpse.Pose.HostBones?.Swing;
        (Vector3 Position, Quaternion Orientation)[]? before =
            swing is null ? null : Posed(corpse with { Pose = corpse.Pose with { PoseParameters = swing.Before, Cycle = swing.Cycle } });

        if (Posed(swing is null ? corpse : corpse with { Pose = corpse.Pose with { PoseParameters = swing.Now } }) is not { } start)
        {
            return null;
        }

        // **One whose death animation is over starts from its last frame, at rest** (`C_TFRagdoll::FrameAdvance`, `c_tf_player.cpp:1035-1058`,
        // B978): the killing blow and the velocity were zeroed when the animation was chosen (`:847-848`). The animation gives the limbs no motion
        // either: `GetRagdollInitBoneArrays` poses the corpse twice at one `m_flCycle`, which a client-animated entity leaves out of interpolation
        // (`EXCLUDE_AUTO_INTERPOLATE`, `c_baseanimating.cpp:892-896`). Its origin and angles are interpolated, and stand still by then. Not checked:
        // IK, which takes the time too (`:2981-2997`).
        if (lay)
        {
            return new CorpseSeed(shape, start, null, null, null, Gib: false, null, 1f);
        }

        return new CorpseSeed(
            shape, start, corpse.Force, corpse.ForceBone, corpse.RagdollVelocity, Gib: false, null, 1f, before is null ? null : LimbsBetween(before, start));

        (Vector3 Position, Quaternion Orientation)[]? Posed(SceneProp at)
        {
            List<SceneProp> alone = [at];
            Occupy(alone);
            _boneFrames.Advance();
            SweepResolved();
            Simulate(alone, seconds);

            return entry.Skinned is not null && _entities.TryGetValue(at.EntityIndex, out AnimatingEntity? animating)
                ? CorpsePhysics.Seed(shape, animating, seconds)
                : null;
        }
    }

    /// <summary>
    /// `CalcBoneDerivatives` of each body (`bone_setup.cpp:2521-2541`), its turn put into its own axes (`RagdollApplyAnimationAsVelocity`,
    /// `ragdoll_shared.cpp:458-473`; B1227).
    /// </summary>
    /// <param name="before">Each body's place <see cref="LimbSwing.Seconds"/> before.</param>
    /// <param name="now">And now.</param>
    /// <returns>Inches a second, and degrees a second about its own axes.</returns>
    internal static (Vector3 Velocity, Vector3 Spin)[] LimbsBetween(
        IReadOnlyList<(Vector3 Position, Quaternion Orientation)> before, IReadOnlyList<(Vector3 Position, Quaternion Orientation)> now)
    {
        (Vector3, Vector3)[] limbs = new (Vector3, Vector3)[now.Count];

        for (int index = 0; index < limbs.Length; index++)
        {
            Quaternion turn = Quaternion.Normalize(now[index].Orientation * Quaternion.Conjugate(before[index].Orientation));

            // `QuaternionAxisAngle`: the short way round.
            turn = turn.W < 0f ? -turn : turn;
            Vector3 axis = new(turn.X, turn.Y, turn.Z);
            float degrees = 2f * MathF.Atan2(axis.Length(), turn.W) * (180f / MathF.PI);
            Vector3 spin = axis.LengthSquared() > 0f ? Vector3.Normalize(axis) * (degrees / LimbSwing.Seconds) : Vector3.Zero;

            limbs[index] = (
                (now[index].Position - before[index].Position) / LimbSwing.Seconds,
                Vector3.Transform(spin, Quaternion.Conjugate(now[index].Orientation)));
        }

        return limbs;
    }

    /// <summary>
    /// `C_BaseAnimating::GetRootBone` of a worn item on its wearer (<see cref="AnimatingEntity.RootBone"/>), on a set of its own as
    /// <see cref="SeedCorpse"/> is: the wearer's bone that the item's first shared bone pairs with (B1008).
    /// </summary>
    /// <param name="wearer">The wearer as he stood.</param>
    /// <param name="item">The item, bone-merged onto him.</param>
    /// <param name="seconds">Curtime at <see cref="CurrentTick"/>.</param>
    /// <returns>Where it is; null for a merge that shares no bone, or a model with none.</returns>
    internal Vector3? WornRoot(SceneProp wearer, SceneProp item, double seconds)
    {
        List<SceneProp> both = [wearer, item];
        Occupy(both);
        _boneFrames.Advance();
        SweepResolved();
        Simulate(both, seconds);

        Span<float> bone = stackalloc float[12];
        return _entities.TryGetValue(item.EntityIndex, out AnimatingEntity? animating) && animating.Follows is not null && animating.RootBone(seconds, bone)
            ? new Vector3(bone[3], bone[7], bone[11])
            : null;
    }

    /// <summary>The moment's corpses, gathered for one advance — kept to be reused rather than allocated per frame.</summary>
    private readonly List<CorpseRequest> _corpseRequests = [];

    /// <summary>The map's BSP tree, for the visibility half of the cull.</summary>
    /// <remarks>
    /// Null until a map is read, and null leaves the cull frustum-only rather than culling
    /// everything — the safe direction this whole path takes.
    /// </remarks>
    public BspLeafTree? Tree
    {
        get => _tree;
        set
        {
            // **A new map is a new leaf system** (`LevelInitPreEntity`): every handle names the old tree's leaves.
            _tree = value;
            _shadowBias.Clear();
            _handleOf.Clear();
            _filedBoxes.Clear();
            _filedLast.Clear();
            UnfileStaticProps(removing: false);
            _leafSystem = value is { IsEmpty: false } tree ? new ClientLeafSystem(tree.LeafCount, tree.EnumerateLeavesInBox, tree.AreaOf) : OneLeaf();
            _everyLeaf = value is { IsEmpty: false } leaves ? [.. Enumerable.Range(0, leaves.LeafCount)] : PlaceZero;
        }
    }

    /// <inheritdoc/>
    public (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max) RenderBoundsWorldspace(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);
        (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) = WorldBoxFor(prop);
        return (new(minX, minY, minZ), new(maxX, maxY, maxZ));
    }

    /// <summary>The box the engine would cull this model by, placed — <c>CalcRenderableWorldSpaceAABB</c>.</summary>
    /// <param name="prop">The entity being drawn.</param>
    /// <returns>Its world-space box, or an empty one when the model carries no bounds.</returns>
    /// <remarks>
    /// **`DefaultRenderBoundsWorldspace` (`clientleafsystem.cpp:342`), both of its branches.** A
    /// bone-merged entity is culled by its WEARER's box bloated by its own reach; everything else by
    /// its own bounds placed at its render origin and angles.
    ///
    /// **`IsFollowingEntity` is `EF_BONEMERGE &amp;&amp; MOVETYPE_NONE &amp;&amp; GetMoveParent()`**
    /// (`c_baseentity.cpp:3176`), and `GetFollowedEntity` is then just the move parent. This project
    /// records that relation as `SceneProp.AttachedTo`, so the test here is whether the wearer is
    /// known and drawable. **One that hangs without merging follows nothing** (B1254): a gate's grate is culled by its own box.
    ///
    /// **Valve recurses** — a parent that is itself following resolves through
    /// `CalcRenderableWorldSpaceAABB_Fast`, which calls itself. One level is taken here because
    /// nothing in TF2 merges onto a merged item, and a cycle in demo data would otherwise hang the
    /// viewer; a wearer that is itself worn falls back to its own placed box.
    ///
    /// **Called once per prop BEFORE the pose now** (B254), which it can be because it reads render
    /// bounds and placement rather than bones.
    /// </remarks>
    private (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) WorldBoxFor(
        SceneProp prop)
    {
        StudioBox local = LocalBox(prop);

        if (prop is { AttachedTo: { } wearer, BoneMerged: true } &&
            _propsByEntity.TryGetValue(wearer, out SceneProp? parent))
        {
            return WorldSpaceBounds.Following(
                Placed(parent),
                local,

                // GetLocalOrigin: a merged item's own pose, which is (0,0,0) by construction for
                // almost all of them and is used only to grow the bloat when it is not.
                (prop.Pose.X, prop.Pose.Y, prop.Pose.Z));
        }

        return Placed(prop, local);
    }

    /// <summary>The render bounds grown by the model's scale, as the last two lines of
    /// <c>C_BaseAnimating::GetRenderBounds</c> do.</summary>
    /// <param name="local">The box the header and sequence produced.</param>
    /// <param name="scale">The entity's <c>m_flModelScale</c>.</param>
    /// <returns>The scaled box.</returns>
    /// <remarks>
    /// **Valve's own last step, and skipping it was a live defect.**
    ///
    /// <code>
    /// // Scale this up depending on if our model is currently scaling
    /// const float flScale = GetModelScale();
    /// theMaxs *= flScale;
    /// theMins *= flScale;
    /// </code>
    ///
    /// Scale is decoded, interpolated and applied when this project DRAWS a model — so a scaled
    /// model was being drawn at its real size and culled by a box at its authored one. A giant
    /// draws far outside a box a tenth its size and vanishes at the edge of the screen.
    ///
    /// **Both corners are multiplied, not just the extent**, so a box that is not centred on its
    /// origin moves as well as growing. That is Valve's arithmetic and it is the correct one: the
    /// model's geometry scales about its origin, so its bounds must too.
    /// </remarks>
    private static StudioBox Scaled(StudioBox local, float scale) =>

        // The shortcut is for the overwhelmingly common case and nothing else; a scale that is not
        // exactly one simply takes the multiply, which for 1.0 would be an identity anyway. The
        // analyzer's usual objection — that float equality is a trap — does not apply to a branch
        // whose two sides compute the same answer.
        Math.Abs(scale - 1f) < float.Epsilon
            ? local
            : new StudioBox(
                local.MinX * scale, local.MinY * scale, local.MinZ * scale,
                local.MaxX * scale, local.MaxY * scale, local.MaxZ * scale);

    /// <summary>A prop's render bounds in its own frame — <c>C_BaseAnimating::GetRenderBounds</c>, scale included.</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>The lower and upper corners; a point at its origin when its model carries no bounds.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    public (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max) RenderBounds(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);
        StudioBox local = LocalBox(prop);
        return (new(local.MinX, local.MinY, local.MinZ), new(local.MaxX, local.MaxY, local.MaxZ));
    }

    /// <summary>
    /// Each entity's shadow falloff bias as its last <c>ComputeFxBlend</c> left it — kept, as the engine's shadow keeps it —
    /// with the model it was posed as, so a new entity in a reused index does not inherit it (its shadow is new).
    /// </summary>
    private readonly Dictionary<int, (string Model, byte Bias)> _shadowBias = [];

    /// <summary>
    /// A prop's shadow falloff bias — <c>SetFalloffBias</c> from its last <c>ComputeFxBlend</c> (B702): 255 minus its blend,
    /// or a cloaked player's percent invisible times 255. Zero for an entity never posed.
    /// </summary>
    /// <param name="prop">The prop.</param>
    /// <returns>The bias the shadow's fade adds, 255 for a shadow drawn not at all.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    public byte ShadowFalloffBias(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        return _shadowBias.TryGetValue(prop.EntityIndex, out (string Model, byte Bias) held) &&
            string.Equals(held.Model, prop.ModelPath, StringComparison.Ordinal)
                ? held.Bias
                : (byte)0;
    }

    /// <summary>Whether a prop's model casts an animating shadow when it is not a ragdoll (<see cref="PropModels.ModelFrames.AnimatingShadow"/>).</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>True for <c>SHADOWS_RENDER_TO_TEXTURE_DYNAMIC</c>; false for a model not loaded, or one that does not animate.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    public bool AnimatesShadow(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);
        return _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) && frames.AnimatingShadow;
    }

    /// <summary>
    /// Each simulated entity's model, sequence and cycle, as <c>Simulate</c> last set them (B723); the bone frame that set
    /// them, and the cycle the frame before that one left (B876 session 5m: a stepped flip's seed, <see cref="DrawnBefore"/>).
    /// </summary>
    private readonly Dictionary<int, (string Model, int Sequence, float Cycle, long Frame, float Before)> _cycles = [];

    /// <summary>Stores what <c>Simulate</c> set this pass, keeping the cycle the frame before left.</summary>
    private void NoteCycle(int entity, string model, int sequence, float cycle) =>
        _cycles[entity] = (model, sequence, cycle, _boneFrames.Frame, DrawnBefore(entity) ?? float.NaN);

    /// <summary>`m_flCycle` as the frame before this one left it, read at any pass of this frame; null when never simulated.</summary>
    private float? DrawnBefore(int entity)
    {
        if (!_cycles.TryGetValue(entity, out (string Model, int Sequence, float Cycle, long Frame, float Before) held))
        {
            return null;
        }

        float before = held.Frame == _boneFrames.Frame ? held.Before : held.Cycle;
        return float.IsNaN(before) ? null : before;
    }

    /// <summary>
    /// A prop's animation as its shadow reads it for <c>ANIMATION_CHANGED</c> (B723): the sequence and CYCLE it is animated
    /// at, as <c>Simulate</c> last set them for its model, or its wire sequence and cycle when it was never simulated.
    /// </summary>
    /// <param name="prop">The prop.</param>
    /// <returns>A value whose change from frame to frame marks the prop's render-to-texture shadow dirty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **The cycle the entity HAS, not the one on the wire**: the engine marks the shadow dirty from <c>SetCycle</c>
    /// (`c_baseanimating.cpp:5282-5289`), which <c>FrameAdvance</c> calls each frame for a client-side-animated entity
    /// (`:5546`), and from the interpolated cycle (`:4484-4486`). A client-animated entity's wire cycle never moves — a
    /// spinning pickup's (`CTFPowerup`, `UseClientSideAnimation`, `tf_powerup.cpp:64`) — so reading it left the cell drawn
    /// once, at whatever frame first drew it. **And the CYCLE, not the phase it is drawn at**: on a `STUDIO_REALTIME`
    /// sequence the clock reaches only the bones (`bone_setup.cpp:1955-1960`), so a server-animated entity keys on its wire
    /// cycle while its pose turns (B723 remainder 1).
    ///
    /// **Set before any view culls** (`Simulate` runs over the whole pass), so a caster off screen keys on this frame's
    /// cycle. **One quantity for a given model**: every model that animates is skinned and so simulated
    /// (<c>PropModels</c>' <c>animates</c> rule), and a model that is not has one pose, whose wire cycle draws nothing
    /// different.
    /// </remarks>
    public (int Sequence, float Cycle) ShadowAnimation(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        return _cycles.TryGetValue(prop.EntityIndex, out (string Model, int Sequence, float Cycle, long Frame, float Before) held) &&
            string.Equals(held.Model, prop.ModelPath, StringComparison.Ordinal)
                ? (held.Sequence, held.Cycle)
                : (prop.Pose.Sequence, prop.Pose.Cycle);
    }

    /// <summary>
    /// Poses shadow casters no view drew this frame, for their shadows' cells — <c>DrawShadowHierarchy</c>'s
    /// <c>DrawModel( STUDIO_SHADOWTEXTURE )</c> (`clientshadowmgr.cpp:3774`), which sets the bones up itself (B723).
    /// </summary>
    /// <param name="casters">The casters, each with the entities its hierarchy draws.</param>
    /// <param name="into">Their instances; cleared first.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// The <see cref="ShadowPass"/>, at the last simulated time: no event walks, nothing enters <see cref="InView"/>, no
    /// frustum. Its <c>Simulate</c> repeats this frame's at the same time, which advances nothing.
    /// </remarks>
    /// <param name="pass"><see cref="ShadowPass"/>, or <see cref="GlowPass"/> for those to outline.</param>
    public void ShadowInstances(IReadOnlyList<SceneProp> casters, ICollection<ModelInstance> into, string pass = ShadowPass)
    {
        ArgumentNullException.ThrowIfNull(casters);
        ArgumentNullException.ThrowIfNull(into);

        if (casters.Count == 0)
        {
            into.Clear();
            return;
        }

        Instances(casters, into, seconds: _simulatedSeconds, pass: pass);
    }

    /// <summary>Where the corpse physics has put a corpse or a gib, as its shadow is cast from — or null for anything else.</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>
    /// A corpse's root body and its model's ragdoll radius; a gib's placement; null for a prop the physics does not hold, or a
    /// corpse whose model has no ragdoll.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>
    /// **Read where `Advance` carried them, the live world's or the record's** (`CorpsePhysics.Roots`, `Placements`), so a
    /// recorded corpse casts from the pose it is drawn in.
    /// </remarks>
    public ProjectedShadows.ShadowPhysics? SimulatedShadow(SceneProp prop)
    {
        ArgumentNullException.ThrowIfNull(prop);

        if (prop.ClassName == RagdollProps.RagdollClassName && Corpses.Roots.TryGetValue(prop.EntityIndex, out Vector3 root) &&
            _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? frames) && frames.Ragdoll is not null)
        {
            CorpseUpdate? update = Corpses.Updates.GetValueOrDefault(prop.EntityIndex);
            return new ProjectedShadows.ShadowPhysics(root, default, frames.RagdollRadius, update?.Count ?? 0, update?.AsleepBounds);
        }

        return RagdollProps.IsGib(prop.ClassName) &&
            Corpses.Placements.TryGetValue(prop.EntityIndex, out (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles) placed)
                ? new ProjectedShadows.ShadowPhysics(placed.Origin, placed.Angles, null)
                : null;
    }

    /// <summary>
    /// Where a prop stands: a gib where its physics object is (B409), whose origin and angles `C_PhysPropClientside` follows, and anything else
    /// at its own pose.
    /// </summary>
    private ScenePose Stood(SceneProp prop) => RagdollProps.IsGib(prop.ClassName) && SimulatedShadow(prop) is { } placed
        ? prop.Pose with
        {
            X = placed.Origin.X,
            Y = placed.Origin.Y,
            Z = placed.Origin.Z,
            Pitch = placed.Angles.Pitch,
            Yaw = placed.Angles.Yaw,
            Roll = placed.Angles.Roll,
        }
        : prop.Pose;

    /// <summary>
    /// The model's render bounds for the prop's sequence, scaled by its model scale — or, for a simulated corpse, its ragdoll's
    /// (<see cref="ProjectedShadows.ShadowPhysics.RagdollBounds"/>), the same box its shadow reads.
    /// </summary>
    private StudioBox LocalBox(SceneProp prop)
    {
        if (SimulatedShadow(prop)?.RagdollBounds(prop.Pose.Scale) is { } box)
        {
            return new StudioBox(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
        }

        return Scaled(
            _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? sized)
                ? sized.RenderBoundsFor(prop.Pose.Sequence)
                : default,
            prop.Pose.Scale);
    }

    /// <summary>One entity's own placed box, ignoring anything it may be attached to.</summary>
    private (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) Placed(
        SceneProp prop) =>
        Placed(prop, LocalBox(prop));

    /// <remarks>
    /// **What the physics places is placed where the physics put it** (<see cref="SimulatedShadow"/>, the one source the shadow
    /// reads too): a corpse at its ragdoll's origin with <c>vec3_angle</c> (`c_baseanimating.cpp:4581-4604`); a gib at its
    /// physics object's origin and angles, which its entity follows (B409). Anything else at its pose, through what it hangs from.
    /// </remarks>
    private (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) Placed(
        SceneProp prop, StudioBox local)
    {
        if (SimulatedShadow(prop) is { } placed)
        {
            return WorldSpaceBounds.Placed(local, (placed.Origin.X, placed.Origin.Y, placed.Origin.Z), placed.Angles);
        }

        ScenePose at = prop.AttachedTo is null ? prop.Pose : Absolute(prop, AnimatingEntity.MaximumFollowDepth);

        return WorldSpaceBounds.Placed(local, (at.X, at.Y, at.Z), (at.Pitch, at.Yaw, at.Roll));
    }

    /// <summary>`m_flPoseParameter` at the model's count, normalized.</summary>
    /// <remarks>
    /// The entity's own array, off the wire (`server/baseanimating.cpp:243`) or from the host's anim state for a player,
    /// whose table excludes it (`tf_player.cpp:769`), indexed directly since its index is the model's. **The two counts can
    /// differ**: the server's array is 24 slots, and a delta may name only the low ones. An entity that sent none keeps
    /// what `OnNewModel` set, `SetPoseParameter( hdr, i, 0.0 )` for each (`c_baseanimating.cpp:1134`): a raw zero,
    /// normalized, so a parameter running −1 to 1 lies in the middle.
    /// </remarks>
    private static float[] PoseValues(PropModels.SkinnedModel model, ScenePose pose)
    {
        IReadOnlyList<StudioPoseParameter> parameters = model.PoseParameters;
        float[] values = new float[parameters.Count];
        IReadOnlyList<float> sent = pose.PoseParameters;

        for (int index = 0; index < values.Length; index++)
        {
            float unsent = sent.Count == 0 ? StudioBlendGrid.Normalize(parameters[index], 0f) : 0f;
            values[index] = index < sent.Count ? sent[index] : unsent;
        }

        return values;
    }

    /// <summary>Which axis a model is longest along, named for the log.</summary>
    /// <remarks>
    /// "z, upright" is the expected answer for anything that stands up. Anything else on a
    /// humanoid means the model is on its side.
    /// </remarks>
    private static string Tallest(float spanX, float spanY, float spanZ)
    {
        if (spanZ >= spanX && spanZ >= spanY)
        {
            return "z, upright";
        }

        // **Only flagged when the model is clearly long in the wrong direction.** A medkit is
        // 24 by 17 by 23 and legitimately near-cubic; calling that "on its side" cries wolf on a
        // correct model, which is how a real warning stops being read.
        string axis = spanX >= spanY ? "x" : "y";

        return MathF.Max(spanX, spanY) > spanZ * 1.5f ? axis + ", ON ITS SIDE" : axis;
    }
}
