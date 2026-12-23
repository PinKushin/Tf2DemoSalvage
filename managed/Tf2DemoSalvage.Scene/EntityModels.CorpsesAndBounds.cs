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

    /// <summary>Brings every corpse's simulation up to the tick, seen or not (B58).</summary>
    /// <param name="props">Every prop this moment carries, before any cull.</param>
    /// <param name="seconds">The demo clock, for a seed pose.</param>
    /// <remarks>
    /// **Before the cull, because the engine's physics does not look at the view.** A client ragdoll
    /// lives in `physenv`, which `PhysicsSimulate` steps every frame for every object in it
    /// (`physics.cpp:447`); visibility decides only what is drawn. This advance sat inside the draw
    /// loop, so a corpse behind the camera stopped dead and, on coming back into view, replayed every
    /// tick it had missed in one frame — 135, 151 and 551 ms frames on f12.
    ///
    /// **Before `SetupBones` as well**, because `Advance` attaches the hook that call runs — the
    /// engine's order, where `m_pRagdoll` is set by the time `BuildTransformations` tests it.
    ///
    /// **The tick is the demo's, not a count of calls**, so drawing one moment twice steps nothing.
    /// Only a corpse whose model declares joints; `entry.Ragdoll` is null for all but 37 models.
    /// </remarks>
    private void AdvanceCorpses(IReadOnlyList<SceneProp> props, double seconds)
    {
        if (HoldsCorpses)
        {
            return;
        }
        _corpseRequests.Clear();

        for (int index = 0; index < props.Count; index++)
        {
            SceneProp prop = props[index];

            bool gib = RagdollProps.IsGib(prop.ClassName);

            // Stryker disable all : a mutant that empties the guard body leaves 'entry' and
            // 'corpse' unassigned below (CS0165), and Safe Mode then drops every mutation in
            // this method — B410.
            if ((prop.ClassName != RagdollProps.RagdollClassName && !gib) ||
                !_frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? entry) ||
                entry.Ragdoll is not { } corpse)
            {
                continue;
            }

            // Stryker restore all

            _entities.TryGetValue(prop.EntityIndex, out AnimatingEntity? animating);

            if (gib)
            {
                // **A gib carries its throw in `Force` and its spin in `RagdollVelocity`** (`RagdollProps.Gibs`), the two arguments of the
                // `AddVelocity` that makes it fly, and it is created at its own pose. **It needs no animating entity**: every TF2 gib
                // model is BAKED, drawn by its entity transform, which the simulation places (B409).
                _corpseRequests.Add(new CorpseRequest(
                    prop.EntityIndex, corpse, animating, prop.FirstTick, null, null, prop.Force,
                    Gib: true, Spin: prop.RagdollVelocity, Spawn: (new Vector3(prop.Pose.X, prop.Pose.Y, prop.Pose.Z), prop.Pose.Yaw),

                    // A decapitated head's rotational damping, six times its own (`CreatePlayerGibs`, :7492-7499), B746.
                    RotationDampingScale: prop.ClassName == RagdollProps.HeadGibClassName ? HeadRotationDamping : 1f));

                continue;
            }

            if (entry.Skinned is null || animating is null)
            {
                continue;
            }

            if (DeathOf(prop) is { } death)
            {
                // **No ragdoll until the death animation is over, and then one from its last frame, at rest**
                // (`C_TFRagdoll::FrameAdvance`, `c_tf_player.cpp:1035-1058`, B978): the killing blow and the velocity were
                // zeroed when the animation was chosen (`:847-848`). The animation gives the limbs no motion
                // either: `GetRagdollInitBoneArrays` poses the corpse twice at one `m_flCycle`, which a client-animated entity
                // leaves out of interpolation (`EXCLUDE_AUTO_INTERPOLATE`, `c_baseanimating.cpp:892-896`). Its origin and angles
                // are interpolated, and stand still by then. Not checked: IK, which takes the time too (`:2981-2997`).
                if (DeathEnds(prop, death.Seconds) is not { } ends)
                {
                    Unhook(animating);
                    continue;
                }

                _corpseRequests.Add(new CorpseRequest(prop.EntityIndex, corpse, animating, ends, null, null, null, Died: prop.FirstTick));
                continue;
            }

            _corpseRequests.Add(new CorpseRequest(
                prop.EntityIndex, corpse, animating, prop.FirstTick, prop.Force, prop.ForceBone, prop.RagdollVelocity));
        }

        // **One environment for every corpse, stepped once** (D179): each corpse joins it at its death tick as it steps forward.
        Corpses.Advance(_corpseRequests, (int)CurrentTick, IntervalPerTick, seconds);
    }

    /// <summary>Gives a corpse back to its animation, one a rewind took from its ragdoll into its death animation.</summary>
    private static void Unhook(AnimatingEntity corpse)
    {
        if (corpse.Ragdoll is null)
        {
            return;
        }

        corpse.Ragdoll = null;
        corpse.RagdollOrigin = null;
        corpse.LastBoneChangedTime = double.MaxValue;
        corpse.InvalidateBoneCache();
    }

    /// <summary>Runs the corpse path alone over these corpses at a moment — what <see cref="CorpseRecord"/> drives in the background (D181).</summary>
    /// <param name="corpses">The corpses alive at <see cref="CurrentTick"/>; their sequences are resolved in place.</param>
    /// <param name="seconds">Demo time.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corpses"/> is null.</exception>
    /// <remarks>
    /// **The same three steps a live frame runs for a corpse, in the same order** — <see cref="Occupy(IList{SceneProp})"/>, then
    /// the bone clock and <c>Simulate</c>, then <c>AdvanceCorpses</c> — and nothing else, so the record's corpses are seeded and
    /// stepped by the production path rather than by a copy of it.
    /// </remarks>
    internal void AdvanceCorpsesAlone(List<SceneProp> corpses, double seconds)
    {
        ArgumentNullException.ThrowIfNull(corpses);

        Occupy(corpses);
        _boneFrames.Advance();

        // This set's frame has no world collation to sweep its resolutions, and a corpse whose sequence changes is a new object
        // (finding 82; the record hands each corpse back as it was resolved since finding 91, so an unchanged one is the same
        // object): without this the record's set held every object of the demo, 0.7 GB on f12, and the pause rose with it.
        SweepResolved();
        Simulate(corpses, seconds);
        AdvanceCorpses(corpses, seconds);
    }

    /// <summary>
    /// While true, passes step no corpse — for a seek's pre-roll, whose ticks would otherwise make the corpse environment
    /// catch up across the jump (15.7 of 17.8 s on f12); the frame at the target steps them as a seek always has.
    /// </summary>
    public bool HoldsCorpses { get; set; }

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
            _leafSystem = value is { IsEmpty: false } tree ? new ClientLeafSystem(tree.LeafCount, tree.EnumerateLeavesInBox) : OneLeaf();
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
    /// known and drawable.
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

        if (prop.AttachedTo is { } wearer &&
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
    public void ShadowInstances(IReadOnlyList<SceneProp> casters, ICollection<ModelInstance> into)
    {
        ArgumentNullException.ThrowIfNull(casters);
        ArgumentNullException.ThrowIfNull(into);

        if (casters.Count == 0)
        {
            into.Clear();
            return;
        }

        Instances(casters, into, seconds: _simulatedSeconds, pass: ShadowPass);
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
    /// physics object's origin and angles, which its entity follows (B409). Anything else at its pose.
    /// </remarks>
    private (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) Placed(
        SceneProp prop, StudioBox local) =>
        SimulatedShadow(prop) is { } placed
            ? WorldSpaceBounds.Placed(local, (placed.Origin.X, placed.Origin.Y, placed.Origin.Z), placed.Angles)
            : WorldSpaceBounds.Placed(
                local,
                (prop.Pose.X, prop.Pose.Y, prop.Pose.Z),
                (prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll));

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
