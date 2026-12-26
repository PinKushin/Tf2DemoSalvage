using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// One bone's three axes expressed in another bone's space — the rotation half of
/// <c>constraintToAttached</c> (B58).
/// </summary>
/// <remarks>
/// **These are the COLUMNS of `Studio_CalcBoneToBoneTransform`'s matrix, and columns is not an
/// arbitrary choice.** A constraint frame is used as `frame · e_k`, and `matrix3x4_t` is row-major
/// with `VectorTransform` dotting each row against the input — so `matrix · e_k` is the k-th
/// column, which is the image of that axis. Taking the rows instead gives the TRANSPOSE, which is
/// the inverse rotation: a frame that is orthonormal, plausible, and wrong in exactly the way
/// nothing in a corpse's pose reports.
/// </remarks>
/// <param name="X">Where the bone's own X axis points, in the other bone's space.</param>
/// <param name="Y">Its Y axis.</param>
/// <param name="Z">Its Z axis.</param>
public readonly record struct RagdollAxes(Vector3 X, Vector3 Y, Vector3 Z)
{
    /// <summary>The frame a bone has in its own space, and what an unconstrained element keeps.</summary>
    public static RagdollAxes Identity => new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>One axis, by the index a <c>.phy</c>'s constraint declares it under.</summary>
    /// <param name="axis">0, 1 or 2 — the Source X, Y and Z of the joint's own limits.</param>
    /// <returns>That axis.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The index names no axis.</exception>
    /// <remarks>
    /// **Indexed because the joint's axes are PERMUTED before they are used.** The engine picks
    /// which of the three is the twist mechanically and orders the other two by declared range
    /// (`FUN_1800393d0`), and the same index has to select the same axis on both frames — so the
    /// selection is by index rather than by name, exactly as the engine's `iVar9` is.
    /// </remarks>
    public Vector3 this[int axis] => axis switch
    {
        0 => X,
        1 => Y,
        2 => Z,
        _ => throw new ArgumentOutOfRangeException(nameof(axis)),
    };
}

/// <summary>One rigid body of a ragdoll — Valve's <c>ragdollelement_t</c>.</summary>
/// <param name="BoneIndex">Which bone of the model it drives.</param>
/// <param name="ParentIndex">
/// Which ELEMENT it hangs from, or −1 for the root. Not a bone index, and not the skeleton's own
/// parent: *"this parent/child pair is not usually a parent/child pair in the skeleton. There are
/// often bones in between that are collapsed for simulation"* (<c>ragdoll_shared.cpp:236</c>).
/// </param>
/// <param name="OriginParentSpace">
/// Where this element's bone sits in its parent element's space, in the bind pose. It is what makes
/// the ragdoll rigid: <see cref="RagdollBody.Pose"/> rebuilds every non-root POSITION from it.
/// </param>
/// <param name="AxesParentSpace">
/// The rotation half of the same transform — where this element's bone points, in its parent
/// element's space, in the bind pose. It is <c>constraintToAttached</c>'s rotation, and it is what
/// makes a joint measure its deflection from the BIND pose rather than from the identity.
/// </param>
/// <param name="Mass">From the <c>.phy</c>, or a tonne for a fixed-constraint statue.</param>
/// <param name="Inertia">The solid's rotational inertia scale.</param>
/// <param name="Damping">Linear damping.</param>
/// <param name="RotationDamping">Angular damping.</param>
/// <param name="Volume">The hull's volume, which is the only size the text carries.</param>
/// <param name="Hull">
/// **The solid's collision points, in this element's OWN space and in Source units.** The `.phy`
/// carries them in the model's reference frame and in IVP metres — measured, not assumed: a medic's
/// pelvis hull has a bounding radius of 0.236, which is nine inches of limb and not a quarter of an
/// inch. They are brought into bone space by the bone's `poseToBone`, because that is the frame the
/// body's own transform is expressed in; leaving them in model space would put every limb's
/// collision at the model origin.
///
/// Empty when the `.phy` carries no readable hull for this solid, which makes a body that cannot
/// collide rather than one that collides wrongly.
/// </param>
/// <param name="Faces">
/// **The ledge TRIANGLES that go with those points, indexing <paramref name="Hull"/>** (B306).
/// `PhysicsLedge` has carried them out of the `IVPS` compact ledge all along and this reader used
/// to drop them, leaving the solver a bare point cloud — which is precisely why its narrow phase
/// had to be vertex-against-plane rather than the engine's hull-against-triangle.
///
/// **Rebased across ledges**, since each ledge indexes its own points and a solid may be built from
/// several.
/// </param>
/// <param name="SurfaceProp">
/// **What this body is made of, by name** — `flesh` for every element of a player. The engine
/// resolves it through `physprops-&gt;GetSurfaceIndex( solid.surfaceprop )` and hands the index to
/// `CreatePolyObject` (`ragdoll_shared.cpp:194`); here it is resolved the same way through
/// <see cref="VphysicsSurfaceProps.ObjectMaterial"/> for the friction a contact needs.
/// </param>
public readonly record struct RagdollElement(
    int BoneIndex,
    int ParentIndex,
    Vector3 OriginParentSpace,
    RagdollAxes AxesParentSpace,
    float Mass,
    float Inertia,
    float Damping,
    float RotationDamping,
    float Volume,
    IReadOnlyList<Vector3> Hull,
    IReadOnlyList<(int A, int B, int C)> Faces,
    string SurfaceProp)
{
    /// <summary>Where the hull's mass center is, in this element's own space and in Source units (B403).</summary>
    /// <remarks>
    /// **IVP places the body's core HERE, not at the bone** — `FUN_180073df0` takes it from the solid's compact
    /// surface and keeps the object at `−massCenter` inside its core (`docs/findings/51`, *An IVP object's core
    /// sits at the hull's mass center*).
    /// </remarks>
    public required Vector3 MassCenter { get; init; }

    /// <summary>The solid's <c>objectparams_t::dragCoefficient</c> — the <c>.phy</c>'s own, or the engine's default when it omits it.</summary>
    public float DragCoefficient { get; init; }

    /// <summary>The hull's rotational inertia per kilogram about this element's own axes, in Source units squared (B403).</summary>
    /// <remarks>
    /// **The core's inertia is this times the inertia scale times the mass**, per axis, floored at
    /// <see cref="RotationInertiaLimit"/> times its length (<see cref="IvpObjectTemplate.CoreInertia"/>).
    ///
    /// **Required, with <see cref="MassCenter"/>, because the engine has no element without them**: both are fields
    /// of the compact surface the object is made from, and a solid without a readable one gets no collide and no
    /// object. <see cref="RagdollBody.Build"/> refuses such a solid rather than inventing a number.
    /// </remarks>
    public required Vector3 HullInertia { get; init; }

    /// <summary>
    /// The element's ledges, undiscarded — the same <see cref="PhysicsLedge"/>s <see cref="Hull"/>/<see cref="Faces"/> are
    /// flattened from, kept whole for what a real mindist needs (B369).
    /// </summary>
    /// <remarks>
    /// **Carried so a later port can build a real ledge-tree hull for a ragdoll body, not only the world.**
    /// <see cref="IvpMindist"/> and <see cref="IvpLedgeSide.FromLedge"/> both need a <see cref="PhysicsLedge"/>'s
    /// triangles, edge offsets and material indices — data <see cref="Hull"/>/<see cref="Faces"/> already discard once
    /// flattened. Not yet consumed anywhere; see `docs/HANDOFF.md`, item 3.
    /// </remarks>
    public IReadOnlyList<PhysicsLedge> Ledges { get; init; } = [];

    /// <summary>The surface's mass centre as the file stores it — IVP metres and axes, in the solid's frame.</summary>
    /// <remarks>What the engine reads (<c>FUN_180073df0</c>); <see cref="MassCenter"/> is this carried into Source.</remarks>
    public Vector3 IvpMassCenter { get; init; }

    /// <summary>The surface's rotation inertia per kilogram as the file stores it — IVP axes, square metres.</summary>
    public Vector3 IvpHullInertia { get; init; }

    /// <summary>The solid's compact surface as a ledge tree, or null when it did not read as one.</summary>
    public PhysicsLedgeTree? Surface { get; init; }

    /// <summary>The inertia floor, as a fraction of the inertia's length — <c>objectparams_t::rotInertiaLimit</c>.</summary>
    /// <remarks>
    /// **`0.05` is `g_PhysDefaultObjectParams`'** (`physics_shared.cpp:50`), and a ragdoll element overrides it
    /// to `0.1` (`ragdoll_shared.cpp:192`). *Whether vphysics' own `.phy` parser can set it from a key is not
    /// read*; this project's parser reads no such key.
    /// </remarks>
    public float RotationInertiaLimit { get; init; } = 0.05f;
}

/// <summary>
/// A model's ragdoll: the rigid bodies its <c>.phy</c> declares and the joints between them (B58).
/// </summary>
/// <remarks>
/// **`RagdollCreateObjects`, `ragdoll_shared.cpp:264`**, and the two helpers it calls. This is the
/// part of a ragdoll that IS published: the construction, the constraint data, and the bone
/// read-back. The simulation is not — `src/vphysics` is absent from the SDK and only its headers
/// ship, so `CreatePolyObject` and `CreateRagdollConstraint` are declarations of a closed
/// Havok-derived solver. **D142 records that boundary**, and nothing in this type crosses it.
///
/// **The data does almost all the work.** `models/player/soldier.phy` ships 17 solids and 16
/// ragdoll constraints with every mass, inertia, damping value, surface property and per-axis limit
/// stated in degrees. A `.phy` is KeyValues text apart from its hulls, so none of that is inferred.
///
/// **Two things here make an own-solver far smaller than it sounds**, and both are the engine's own
/// arrangement rather than a shortcut:
///
/// - <see cref="Pose"/> overwrites every non-root POSITION from its parent, so a solver owes one
///   position — the root's — and an orientation per element, not seventeen free bodies.
/// - The joints are ball joints with three independent angular limits and a friction torque per
///   axis. There is no spring, no motor and no soft constraint to reproduce.
/// </remarks>
[Core.Scene.SharedByCopies]
public sealed class RagdollBody
{
    /// <summary>Valve's cap on how many bodies one ragdoll may have.</summary>
    /// <remarks><c>#define RAGDOLL_MAX_ELEMENTS 24</c>, <c>ragdoll_shared.h</c>.</remarks>
    public const int MaximumElements = 24;

    /// <summary>The mass every solid takes when the constraints are fixed.</summary>
    /// <remarks>
    /// **`solid.params.mass = 1000.f`** (<c>ragdoll_shared.cpp:186</c>), reached when
    /// `params.fixedConstraints` is set — which `CreateTFRagdoll` does for the gold and the ice
    /// corpse. Valve's own comment on the constraint side: *"Makes the ragdoll a statue..."*.
    /// </remarks>
    public const float StatueMass = 1000f;

    private RagdollBody(
        IReadOnlyList<RagdollElement> elements,
        IReadOnlyList<RagdollConstraint> constraints,
        PhysicsCollisionRules? collisionRules)
    {
        Elements = elements;
        Constraints = constraints;
        _collisionRules = collisionRules;
    }

    /// <summary>The model's own collision rules, or null when it declares none.</summary>
    private readonly PhysicsCollisionRules? _collisionRules;

    /// <summary>The rigid bodies, in the order the <c>.phy</c> declares its solids.</summary>
    /// <remarks>
    /// **The order is load-bearing**: a constraint names its parent and child by SOLID INDEX, and
    /// `RagdollAddSolid` asserts that the running count equals the solid's own index.
    /// </remarks>
    public IReadOnlyList<RagdollElement> Elements { get; }

    /// <summary>The joints, as the file states them.</summary>
    public IReadOnlyList<RagdollConstraint> Constraints { get; }

    /// <summary>Whether two of this ragdoll's own bodies collide with each other.</summary>
    /// <param name="first">One element index.</param>
    /// <param name="second">The other.</param>
    /// <returns>Whether they collide.</returns>
    /// <remarks>
    /// **`RagdollSetupCollisions`, `ragdoll_shared.cpp:315`, and it is TWO rules rather than one.**
    /// A model that declares a `collisionrules` block gets exactly the pairs it names; one that does
    /// not gets Valve's fallback, written out in full:
    ///
    /// <code>
    /// if ( !bFoundRules )
    /// {
    ///     // these are the default rules - each piece collides with everything
    ///     // except immediate parent/constrained object.
    ///     for ( i = 0; i &lt; ragdoll.listCount; i++ )
    ///         for ( int j = i+1; j &lt; ragdoll.listCount; j++ )
    ///             pSet-&gt;EnableCollisions( i, j );
    ///     for ( i = 0; i &lt; ragdoll.listCount; i++ )
    ///     {
    ///         int parent = ragdoll.list[i].parentIndex;
    ///         if ( parent &gt;= 0 ) pSet-&gt;DisableCollisions( i, parent );
    ///     }
    /// }
    /// </code>
    ///
    /// **The fallback is what proves an untouched set collides with NOTHING**, which is the fact the
    /// declared path depends on: enabling every pair explicitly before disabling the joint ones is
    /// wasted work unless the starting state is empty. So a declared block REPLACES the default
    /// rather than adding to it, and a pair it omits does not collide even if the fallback would
    /// have enabled it.
    ///
    /// **Measured: 36 of the 37 shipped models with joints declare a block** (the exception being a
    /// hinged door), so for a corpse the declared path is the normal one and the fallback is rare.
    ///
    /// **Why it matters that both exist:** with no rules at all a corpse's limbs pass through its
    /// own torso, and with the joint pairs left enabled every constrained pair pushes itself apart
    /// while its joint pulls it together — the classic jittering ragdoll.
    /// </remarks>
    public bool ShouldCollide(int first, int second)
    {
        if (first == second ||
            first < 0 || first >= Elements.Count ||
            second < 0 || second >= Elements.Count)
        {
            return false;
        }

        if (_collisionRules is { } rules)
        {
            // **`SelfCollisions` is deliberately NOT tested here, and a sabotage is why.** The
            // obvious reading — "the flag is off, so nothing collides" — is wrong about the one
            // input that separates it: a block writing `collisionpair` BEFORE `selfcollisions`
            // already called `EnableCollisions` for that pair, and nothing ever disables it again.
            // The flag gates the parser, which is where it is applied; by the time the list exists
            // it has already decided what is in it, and testing it twice would drop pairs the
            // engine keeps.
            foreach (PhysicsCollisionPair pair in rules.Pairs)
            {
                if ((pair.First == first && pair.Second == second) ||
                    (pair.First == second && pair.Second == first))
                {
                    return true;
                }
            }

            return false;
        }

        // The fallback: everything collides except a body and its own parent element.
        return Elements[first].ParentIndex != second && Elements[second].ParentIndex != first;
    }

    /// <summary>Builds a ragdoll from a model's physics and its skeleton.</summary>
    /// <param name="physics">The model's <c>.phy</c>.</param>
    /// <param name="bones">The model's bones, for the name lookup and the bind pose.</param>
    /// <param name="fixedConstraints">Whether this is a statue — the gold or ice corpse.</param>
    /// <returns>
    /// The body, or null when the file and the skeleton do not agree, or when a solid's surface carried no mass
    /// properties.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Solids map to bones BY NAME** — `Studio_BoneIndexByName( params.pStudioHdr, solid.name )`
    /// — and the elements keep the file's order, because that is what the constraints index into.
    ///
    /// **A solid naming no bone is refused rather than skipped, and this is one of two deliberate
    /// departures in this type.** `RagdollAddSolid` increments its count only on a successful
    /// lookup while constraints go on referencing the solid's own index, which is exactly what
    /// `Assert( ragdoll.listCount == solid.index )` exists to catch — and that assert is compiled
    /// out of a release build. So the engine's behaviour past that point is a mis-wired skeleton
    /// rather than a decision, and a corpse with its shin joined to its skull is worse than a
    /// corpse posed by its animation. Said out loud rather than left as a silent improvement.
    ///
    /// **A solid whose surface carried no mass properties is the second** (B403). vphysics' per-solid load
    /// loop, `FUN_18000a100`, leaves that solid's collide null — a `VPHY` solid of any type but 0, or an untagged
    /// solid whose magic is `MOPP` or unknown (B404) — and `RagdollAddSolid` passes it to `CreatePolyObject` and
    /// dereferences the result on the next line (`ragdoll_shared.cpp:200-201`). No engine behaviour follows to
    /// copy; before B403 this answered with a made-up single inertia instead.
    /// </remarks>
    public static RagdollBody? Build(
        PhysicsModel physics,
        IReadOnlyList<StudioBone> bones,
        bool fixedConstraints = false)
    {
        ArgumentNullException.ThrowIfNull(physics);
        ArgumentNullException.ThrowIfNull(bones);

        // `if ( !params.pCollide || params.pCollide->solidCount > RAGDOLL_MAX_ELEMENTS ) return;`
        if (physics.Solids.Count == 0 || physics.Solids.Count > MaximumElements)
        {
            return null;
        }

        RagdollElement[] elements = new RagdollElement[physics.Solids.Count];

        for (int index = 0; index < physics.Solids.Count; index++)
        {
            PhysicsSolid solid = physics.Solids[index];

            int bone = BoneIndexByName(bones, solid.Name);

            if (bone < 0)
            {
                // See the remarks: continuing would desynchronise every constraint index.
                return null;
            }

            (List<Vector3> Points, List<(int A, int B, int C)> Faces, IReadOnlyList<PhysicsLedge> Ledges) shape =
                HullInBoneSpace(physics, index);

            if (MassInBoneSpace(physics, index) is not (Vector3 massCenter, Vector3 hullInertia))
            {
                // See the remarks: the engine made no collide for this solid.
                return null;
            }

            elements[index] = new RagdollElement(
                bone,

                // `RagdollAddSolid` writes −1 here and only `RagdollAddConstraint` changes it.
                ParentIndex: -1,
                OriginParentSpace: Vector3.Zero,
                AxesParentSpace: RagdollAxes.Identity,
                fixedConstraints ? StatueMass : solid.Mass,
                solid.Inertia,
                solid.Damping,
                solid.RotationDamping,
                solid.Volume,
                shape.Points,
                shape.Faces,
                solid.SurfaceProperty)
            {
                MassCenter = massCenter,
                HullInertia = hullInertia,
                Ledges = shape.Ledges,
                IvpMassCenter = physics.MassProperties[index]!.Value.MassCenter,
                IvpHullInertia = physics.MassProperties[index]!.Value.RotationInertia,
                Surface = index < physics.Surfaces.Count ? physics.Surfaces[index] : null,
                DragCoefficient = solid.DragCoefficient,

                // `solid.params.rotInertiaLimit = 0.1;` — `ragdoll_shared.cpp:192`, for every element.
                RotationInertiaLimit = RagdollRotationInertiaLimit,
            };
        }

        foreach (RagdollConstraint constraint in physics.Constraints)
        {
            // **"Bogus constraint on ragdoll %s"** — `ragdoll_shared.cpp:217`. Valve nulls both
            // ends rather than joining a body to itself, which leaves the child parentless.
            if (constraint.Child == constraint.Parent ||
                constraint.Child < 0 || constraint.Child >= elements.Length ||
                constraint.Parent < 0 || constraint.Parent >= elements.Length)
            {
                continue;
            }

            (Vector3 origin, RagdollAxes axes) = BoneToBoneTransform(
                bones,
                elements[constraint.Child].BoneIndex,
                elements[constraint.Parent].BoneIndex);

            elements[constraint.Child] = elements[constraint.Child] with
            {
                ParentIndex = constraint.Parent,
                OriginParentSpace = origin,
                AxesParentSpace = axes,
            };
        }

        return new RagdollBody(elements, physics.Constraints, physics.CollisionRules);
    }

    /// <summary>Turns one simulated state into bone-to-world matrices.</summary>
    /// <param name="state">Each element's position and orientation, in element order.</param>
    /// <param name="boneCount">How many bones the model has.</param>
    /// <returns>Twelve floats per bone, row-major; identity for a bone the ragdoll does not drive.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="state"/> is not one entry per element.</exception>
    /// <remarks>
    /// **`RagdollGetBoneMatrix`, `ragdoll_shared.cpp:562`**, and it is the reason a solver here owes
    /// so little:
    ///
    /// <code>
    ///   element.pObject-&gt;GetPositionMatrix( &amp;pBoneToWorld.GetBoneForWrite( boneIndex ) );
    ///   if ( element.parentIndex &gt;= 0 &amp;&amp; !ragdoll.allowStretch )
    ///   {
    ///       int parentBoneIndex = ragdoll.boneIndex[element.parentIndex];
    ///       Vector out;
    ///       VectorTransform( element.originParentSpace, pBoneToWorld.GetBone( parentBoneIndex ), out );
    ///       MatrixSetColumn( out, 3, pBoneToWorld.GetBoneForWrite( boneIndex ) );
    ///   }
    /// </code>
    ///
    /// The simulation supplies every element's ORIENTATION and the root's position; every other
    /// position is rebuilt from its parent's finished matrix and the fixed offset recorded at
    /// build. Valve's own note on why: *"overwrite the position from physics to force rigid
    /// attachment"*.
    ///
    /// **`allowStretch` is not carried**, because nothing in TF2 sets it: `ragdollparams_t` is
    /// filled by `CreateTFRagdoll` with `params.allowStretch = false` and no TF2 path changes it.
    ///
    /// **A parent is finished before its child**, which the engine gets from element order and this
    /// does not assume: a `.phy` is a stranger's file and a constraint may name a parent later in
    /// the list, so the parent is resolved on demand.
    /// </remarks>
    public float[][] Pose(
        IReadOnlyList<(Vector3 Position, Quaternion Orientation)> state, int boneCount)
    {
        BoneAccessor into = new(Math.Max(boneCount, 0)) { WritableBones = -1, ReadableBones = -1 };

        PoseInto(state, into, new BoneBitList(Math.Max(boneCount, 0)));

        return [.. into.Bones];
    }

    /// <summary>Writes this ragdoll's bones into an accessor, marking each one it drives.</summary>
    /// <param name="state">Each element's position and orientation, in element order.</param>
    /// <param name="into">The accessor to write through.</param>
    /// <param name="written">Marked for every bone the ragdoll drove.</param>
    /// <exception cref="ArgumentNullException">Any argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="state"/> is not one entry per element.</exception>
    /// <remarks>
    /// **`CRagdoll::RagdollBone`, `ragdoll.cpp:166`**, which is four lines and a mark:
    ///
    /// <code>
    /// for ( int i = 0; i &lt; m_ragdoll.listCount; i++ )
    ///     if ( RagdollGetBoneMatrix( m_ragdoll, pBoneToWorld, i ) )
    ///         boneSimulated[m_ragdoll.boneIndex[i]] = true;
    /// </code>
    ///
    /// **The mark is the whole mechanism.** `BuildTransformations` runs this BEFORE the bone merge
    /// and before the per-bone animation loop, into the same array, and the loop skips a bone
    /// already marked (`c_baseanimating.cpp:1473-1519`). So a simulated bone is never computed from
    /// an animation and then overwritten — it is simply not computed.
    ///
    /// **The caller must widen the accessor first.** The engine sets both masks to
    /// `BONE_USED_BY_ANYTHING` around this call and restores them after, because a ragdoll drives
    /// bones outside whatever mask the draw asked for.
    ///
    /// **A bone marked here is marked even when its matrix could not be written** — an element
    /// naming a bone the model does not have. That matches `RagdollGetBoneMatrix` returning false
    /// and the mark being skipped, so the animation still fills it.
    /// </remarks>
    public void PoseInto(
        IReadOnlyList<(Vector3 Position, Quaternion Orientation)> state,
        BoneAccessor into,
        BoneBitList written)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(written);

        if (state.Count != Elements.Count)
        {
            throw new ArgumentException(
                "A ragdoll is posed with one state per element.", nameof(state));
        }

        bool[] done = new bool[Elements.Count];

        for (int element = 0; element < Elements.Count; element++)
        {
            Fill(element, state, into, done, written);
        }
    }

    private void Fill(
        int element,
        IReadOnlyList<(Vector3 Position, Quaternion Orientation)> state,
        BoneAccessor bones,
        bool[] done,
        BoneBitList written)
    {
        if (done[element])
        {
            return;
        }

        // Marked before the parent is resolved, so a file whose constraints form a cycle costs
        // itself one wrong bone rather than the stack. A `.phy` is untrusted input (D32).
        done[element] = true;

        RagdollElement body = Elements[element];

        if (body.BoneIndex < 0 || body.BoneIndex >= bones.Count)
        {
            return;
        }

        (Vector3 position, Quaternion orientation) = state[element];

        StudioBones.FromQuaternion(
            (orientation.X, orientation.Y, orientation.Z, orientation.W),
            (position.X, position.Y, position.Z),
            bones.BoneForWrite(body.BoneIndex));

        // `boneSimulated[m_ragdoll.boneIndex[i]] = true` — marked once the matrix is written, so a
        // bone the ragdoll could not place is left for the animation rather than claimed and left
        // at identity.
        written.Mark(body.BoneIndex);

        if (body.ParentIndex < 0 || body.ParentIndex >= Elements.Count)
        {
            return;
        }

        Fill(body.ParentIndex, state, bones, done, written);

        int parentBone = Elements[body.ParentIndex].BoneIndex;

        if (parentBone < 0 || parentBone >= bones.Count)
        {
            return;
        }

        // `VectorTransform( element.originParentSpace, parentBoneToWorld, out )` — the whole
        // matrix, so a rotated parent carries its child around with it.
        float[] parent = bones.BoneForWrite(parentBone);
        float[] child = bones.BoneForWrite(body.BoneIndex);
        Vector3 offset = body.OriginParentSpace;

        child[3] =
            (parent[0] * offset.X) + (parent[1] * offset.Y) + (parent[2] * offset.Z) + parent[3];

        child[7] =
            (parent[4] * offset.X) + (parent[5] * offset.Y) + (parent[6] * offset.Z) + parent[7];

        child[11] =
            (parent[8] * offset.X) + (parent[9] * offset.Y) + (parent[10] * offset.Z) + parent[11];
    }

    /// <summary>Which bone a solid names — <c>Studio_BoneIndexByName</c>.</summary>
    /// <remarks>
    /// **Case-insensitive, as the engine's is**: `Studio_BoneIndexByName` compares with
    /// `stricmp` (`bone_setup.cpp`), and a `.phy` is authored by hand where the `.mdl`'s bone names
    /// come from the compiler.
    /// </remarks>
    /// <summary>One solid's hull points, in the body's own space and in Source units.</summary>
    /// <remarks>
    /// **A solid's hull is ALREADY in its own body's space, and this is measured rather than
    /// assumed.** The engine creates each one at the origin with no rotation —
    /// `CreatePolyObject( params.pCollide-&gt;solids[solid.index], surfaceData, vec3_origin,
    /// vec3_angle, &amp;solid.params )` (`ragdoll_shared.cpp:200`) — and only then places the body at
    /// its bone. A hull in model space would make that call put every limb at the model's origin.
    ///
    /// **The measurement, because the earlier version of this method got it wrong**: a medic's
    /// twenty-four hulls have bounding-sphere centres within ten units of zero — `(0, 0.8, -0.3)`
    /// for the pelvis, `(-0.4, 0.1, -9.6)` for the deepest of them. In model space a head's hull
    /// would sit some seventy units up. Applying `poseToBone` here displaced every limb's collision
    /// by that bone's bind offset, which on a map looks like a corpse colliding with geometry that
    /// is not there — and reported contacts nineteen thousand units below the floor.
    ///
    /// **So the only change of frame left is the unit one**, IVP metres to Source units, which is
    /// the seam this project keeps in one place ([[ivp-is-a-third-convention]]).
    /// </remarks>
    /// <summary>One rigid body from a physics prop's <c>.phy</c> — a GIB, chiefly (B371).</summary>
    /// <param name="physics">The prop's physics model.</param>
    /// <returns>A one-element body, or null when the file carries no solid, no hull, or no mass properties.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="physics"/> is null.</exception>
    /// <remarks>
    /// **A prop is not a ragdoll, and <see cref="Build"/> is right to refuse one.** That builder
    /// requires every solid to name a bone, because a ragdoll's solids each drive a named bone —
    /// `Studio_BoneIndexByName( params.pStudioHdr, solid.name )`, and `RagdollAddSolid` proceeds
    /// only `if ( boneIndex >= 0 )` (`ragdoll_shared.cpp:182-185`). A gib does not satisfy that and
    /// is not supposed to: measured on `models/player/gibs/medicgib001.mdl`, the solid is
    /// `medicgib001_reference` and the model's only bone is `polymsh`.
    ///
    /// **The engine never asks.** `CreateGibsFromList` reaches `BreakModelCreateSingle`
    /// (`props_shared.cpp:1497`), which makes a `prop_physics`-style object straight from the
    /// VCollide — one rigid body, no bone binding, no constraints. **Kept as its own entry point
    /// rather than a fallback inside `Build`**, because a solid that names no bone is a defect in a
    /// ragdoll and is normal in a prop; folding them together would silence the first to permit the
    /// second.
    ///
    /// **Bound to bone 0 for the pose write**, which for a one-bone prop is the model's own
    /// transform — so the simulation's output places the model exactly as a prop's transform does.
    /// </remarks>
    public static RagdollBody? BuildProp(PhysicsModel physics)
    {
        ArgumentNullException.ThrowIfNull(physics);

        if (physics.Solids.Count == 0)
        {
            return null;
        }

        PhysicsSolid solid = physics.Solids[0];

        (List<Vector3> points, List<(int A, int B, int C)> faces, IReadOnlyList<PhysicsLedge> ledges) = HullInBoneSpace(physics, 0);

        if (points.Count == 0)
        {
            // No hull is no body: it could not be collided with, and a gib that falls through the
            // world is worse than one that is not drawn.
            return null;
        }

        if (MassInBoneSpace(physics, 0) is not (Vector3 massCenter, Vector3 hullInertia))
        {
            // No mass properties is no collide (B403): `FUN_18000a100` made none, so there is no object to copy.
            return null;
        }

        // Not the engine's, which makes it: a solid with no size turns by a division by nothing, and a stranger's file can say `nan`. It would be no
        // number in the one environment everything else falls in.
        if (!(float.IsFinite(solid.Mass) && float.IsFinite(massCenter.Length()) && float.IsFinite(hullInertia.Length()) &&
            hullInertia is { X: > 0f, Y: > 0f, Z: > 0f }))
        {
            return null;
        }

        return new RagdollBody(
            [
                new RagdollElement(
                    BoneIndex: 0,
                    ParentIndex: -1,
                    OriginParentSpace: Vector3.Zero,
                    AxesParentSpace: RagdollAxes.Identity,
                    solid.Mass,
                    solid.Inertia,
                    solid.Damping,
                    solid.RotationDamping,
                    solid.Volume,
                    points,
                    faces,
                    solid.SurfaceProperty)
                {
                    MassCenter = massCenter,
                    HullInertia = hullInertia,
                    Ledges = ledges,
                    IvpMassCenter = physics.MassProperties[0]!.Value.MassCenter,
                    IvpHullInertia = physics.MassProperties[0]!.Value.RotationInertia,
                    Surface = physics.Surfaces.Count > 0 ? physics.Surfaces[0] : null,
                    DragCoefficient = solid.DragCoefficient,
                },
            ],
            [],

            // A single body has nothing to collide with itself, so there are no rules to carry.
            null);
    }

    private static (List<Vector3> Points, List<(int A, int B, int C)> Faces, IReadOnlyList<PhysicsLedge> Ledges) HullInBoneSpace(
        PhysicsModel physics, int solid)
    {
        if (solid >= physics.Hulls.Count)
        {
            return ([], [], []);
        }

        List<Vector3> hull = [];
        List<(int A, int B, int C)> faces = [];

        foreach (PhysicsLedge ledge in physics.Hulls[solid])
        {
            // **Each ledge indexes its OWN points, so a solid built from several needs its
            // triangles rebased** as their vertices are appended to one shared list. Getting this
            // wrong points a face at another ledge's geometry, which is a hull that is subtly the
            // wrong shape rather than an obvious failure.
            int rebase = hull.Count;

            foreach (Vector3 point in ledge.Points)
            {
                hull.Add(IvpTransform.SourcePosition(point));
            }

            foreach ((int a, int b, int c) in ledge.Triangles)
            {
                faces.Add((a + rebase, b + rebase, c + rebase));
            }
        }

        return (hull, faces, physics.Hulls[solid]);
    }

    /// <summary><c>solid.params.rotInertiaLimit = 0.1;</c> — <c>RagdollAddSolid</c>, <c>ragdoll_shared.cpp:192</c>.</summary>
    private const float RagdollRotationInertiaLimit = 0.1f;

    /// <summary>A solid's mass center and hull inertia, brought across the IVP seam into this element's space.</summary>
    /// <remarks>
    /// **The mass center moves like a hull point** — through <see cref="IvpTransform.SourcePosition(System.Numerics.Vector3)"/>, which is
    /// `(x, z, −y)` × 39.37. **The inertia moves by its AXES** — about Source x is about IVP x, about Source y is
    /// about IVP z, about Source z is about IVP y, with no sign, since an axis and its negation have the same
    /// moment — and by the SQUARE of the unit conversion.
    ///
    /// **Null when the surface carried none**, which the builders refuse.
    /// </remarks>
    private static (Vector3 MassCenter, Vector3 HullInertia)? MassInBoneSpace(PhysicsModel physics, int solid)
    {
        if (solid >= physics.MassProperties.Count || physics.MassProperties[solid] is not { } mass)
        {
            return null;
        }

        float squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        return (
            IvpTransform.SourcePosition(mass.MassCenter),
            new Vector3(mass.RotationInertia.X, mass.RotationInertia.Z, mass.RotationInertia.Y) * squared);
    }

    private static int BoneIndexByName(IReadOnlyList<StudioBone> bones, string name)
    {
        for (int bone = 0; bone < bones.Count; bone++)
        {
            if (string.Equals(bones[bone].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return bone;
            }
        }

        return -1;
    }

    /// <summary>The child bone's origin AND axes in its parent's space, in the bind pose.</summary>
    /// <remarks>
    /// **Both halves of one matrix, and the engine keeps both.** `RagdollAddConstraint` takes only
    /// the translation into `originParentSpace`, but the matrix it took it from is
    /// `constraint.constraintToAttached` — which is handed straight to `CreateRagdollConstraint` and
    /// becomes the attached body's constraint frame. Reading the translation and dropping the
    /// rotation gives a rigid ragdoll whose every joint measures deflection from the identity.
    ///
    /// **`Studio_CalcBoneToBoneTransform( hdr, child, parent, out )`, `bone_setup.cpp:1770`:**
    ///
    /// <code>
    ///   MatrixInvert( pStudioHdr-&gt;pBone( inputBoneIndex )-&gt;poseToBone, inputToPose );
    ///   ConcatTransforms( pStudioHdr-&gt;pBone( outputBoneIndex )-&gt;poseToBone, inputToPose, matrixOut );
    /// </code>
    ///
    /// with the CHILD as the input and the PARENT as the output, so the result maps child-bone
    /// space to parent-bone space and its translation column is what
    /// `MatrixGetColumn( …, 3, childElement.originParentSpace )` takes.
    ///
    /// **Swapping the two produces the negated offset**, which is a plausible-looking ragdoll
    /// assembled inside out — the failure this project keeps meeting, and why the conformance test
    /// picks bind positions that differ in two axes.
    /// </remarks>
    private static (Vector3 Origin, RagdollAxes Axes) BoneToBoneTransform(
        IReadOnlyList<StudioBone> bones, int childBone, int parentBone)
    {
        if (childBone < 0 || childBone >= bones.Count ||
            parentBone < 0 || parentBone >= bones.Count)
        {
            return (Vector3.Zero, RagdollAxes.Identity);
        }

        Span<float> childToPose = stackalloc float[12];

        StudioBones.Invert(bones[childBone].PoseToBone.Span, childToPose);

        Span<float> childToParent = stackalloc float[12];

        StudioBones.Concatenate(bones[parentBone].PoseToBone.Span, childToPose, childToParent);

        return (
            new Vector3(childToParent[3], childToParent[7], childToParent[11]),

            // The COLUMNS, which is `matrix · e_k` for a row-major `matrix3x4_t` — see the remarks
            // on `RagdollAxes`. The rows would be the transpose, and orthonormal either way.
            new RagdollAxes(
                new Vector3(childToParent[0], childToParent[4], childToParent[8]),
                new Vector3(childToParent[1], childToParent[5], childToParent[9]),
                new Vector3(childToParent[2], childToParent[6], childToParent[10])));
    }
}
