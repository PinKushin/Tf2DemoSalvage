using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One corpse the moment carries, seen or not, for <see cref="CorpsePhysics.Advance"/> to pose.</summary>
/// <param name="EntityIndex">The index it is drawn under.</param>
/// <param name="Entity">The animating entity its physics drives; null for a gib, a baked model with no skeleton, which its placement draws.</param>
public readonly record struct CorpseRequest(int EntityIndex, AnimatingEntity? Entity);

/// <summary>One `IPhysicsCollisionEvent::Friction`: which entity, how hard, and the two surfaces.</summary>
/// <param name="Entity">The entity's index.</param>
/// <param name="Energy">The energy lost to friction a second, in the game's units.</param>
/// <param name="SurfaceProps">The sliding part's surface property.</param>
/// <param name="SurfacePropsHit">What it slides on.</param>
public readonly record struct CorpseFriction(int Entity, float Energy, int SurfaceProps, int SurfacePropsHit);

/// <summary>A corpse's last <c>CRagdoll::VPhysicsUpdate</c>: how many it has had, and the bounds it left (`ragdoll.cpp:189-215`).</summary>
/// <param name="Count">The physics updates so far — each one is <c>RagdollMoved</c>'s <c>ANIMATION_CHANGED</c>, a dirty shadow.</param>
/// <param name="AsleepBounds">
/// The exact physics box about the origin when that update found every body asleep (<see cref="IvpRagdoll.ExactBounds"/>); null
/// when it did not, and the bounds are the <c>±m_radius</c> cube.
/// </param>
[SharedByCopies]
public sealed record CorpseUpdate(int Count, (Vector3 Min, Vector3 Max)? AsleepBounds);

/// <summary>What the drawing takes from the dead in the client's physics (<see cref="ClientCorpses"/>): each one's pose, and where it is.</summary>
/// <remarks>
/// **The host simulates, and this reads** (B1037). *Until 2026-12-26* an environment of this class's own was stepped here by the demo's clock,
/// rebuilt and replayed after a seek (D179), or read from a record made in the background (D181).
/// </remarks>
public sealed class CorpsePhysics
{
    private readonly Dictionary<int, Vector3> _roots = [];
    private readonly Dictionary<int, CorpseUpdate> _updates = [];
    private readonly Dictionary<int, (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles)> _placements = [];
    private readonly Dictionary<int, Vector3> _massCentres = [];

    /// <summary>Each posed corpse's ragdoll, and how many updates it had had.</summary>
    private readonly Dictionary<int, (IvpRagdoll Ragdoll, int Updates)> _posed = [];

    /// <summary>Whose they are.</summary>
    private ClientPhysics? _of;

    /// <summary>For a test: how many ragdolls are kept.</summary>
    internal int Kept => _posed.Count;

    /// <summary>The client's physics now; null for none.</summary>
    public Func<ClientPhysics?>? Source { get; set; }

    /// <summary>How many frames the client's physics has simulated, as each pose found it: a seek, which lands on another client's count, adds none.</summary>
    public int Steps { get; private set; }

    /// <summary>Stopwatch ticks it spent on them.</summary>
    public long SteppingTicks { get; private set; }

    /// <summary>How many of the dead it holds, those in their death animation too.</summary>
    public int Count { get; private set; }

    private (int Steps, long Ticks) _seen;

    /// <summary>The demo's client clock (B880 reviews 13d and 14): `gpGlobals->curtime` at each tick, which a death animation plays on.</summary>
    public ClientClock Clock { get; set; } = ClientClock.None;

    /// <summary>Where each corpse's or piece's root body is, by entity index — carried out of the solver (B243).</summary>
    public IReadOnlyDictionary<int, Vector3> Roots => _roots;

    /// <summary>Each corpse's last physics update, by entity index — absent before its first; gibs have none.</summary>
    public IReadOnlyDictionary<int, CorpseUpdate> Updates => _updates;

    /// <summary>Where each gib is, as its entity's origin and angles — what a baked gib is drawn at (B409).</summary>
    /// <remarks>
    /// **`C_PhysPropClientside`'s origin and angles follow its physics object**: vphysics' `GetPosition( &amp;origin, &amp;angles )`
    /// makes a matrix from the core and reads the angles back with `MatrixAngles`. A gib has no skeleton — every TF2 gib model is
    /// baked — so this, not a bone pose, is what places it.
    /// </remarks>
    public IReadOnlyDictionary<int, (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles)> Placements => _placements;

    /// <summary>
    /// Each gib's world mass centre, by entity index: <c>GetMassCenterLocalSpace()</c> through <c>CollisionToWorldSpace</c>, what
    /// the observer views stand on (<c>c_tf_player.cpp:6826-6829</c>, <c>:7209-7211</c>, B746). Only gibs in the moment.
    /// </summary>
    public IReadOnlyDictionary<int, Vector3> MassCentres => _massCentres;

    /// <summary>Poses every corpse in the moment as its physics has it, and gives one still in its death animation back to it.</summary>
    /// <param name="corpses">Every corpse the moment carries, seen or not.</param>
    /// <param name="seconds">Playback time.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corpses"/> is null.</exception>
    public void Advance(IReadOnlyList<CorpseRequest> corpses, double seconds)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        _roots.Clear();
        _updates.Clear();
        _placements.Clear();
        _massCentres.Clear();

        ClientPhysics? physics = Source?.Invoke();

        // A seek landed on another client: a ragdoll kept from the last one would keep its whole environment.
        if (!ReferenceEquals(physics, _of))
        {
            _of = physics;
            _posed.Clear();
        }

        IReadOnlyDictionary<int, CorpseBody>? bodies = physics?.Corpses.Bodies;
        Tally(physics);

        for (int index = 0; index < corpses.Count; index++)
        {
            CorpseRequest corpse = corpses[index];

            if (bodies?.GetValueOrDefault(corpse.EntityIndex) is { Ragdoll: { } ragdoll } body)
            {
                Take(corpse, body, ragdoll, seconds);
            }
            else if (corpse.Entity is { Ragdoll: not null } unhooked)
            {
                unhooked.Ragdoll = null;
                unhooked.RagdollOrigin = null;
                unhooked.LastBoneChangedTime = double.MaxValue;
                unhooked.InvalidateBoneCache();
            }
        }
    }

    private void Tally(ClientPhysics? physics)
    {
        (int Steps, long Ticks) now = (physics?.Steps ?? 0, physics?.SteppingTicks ?? 0);
        if (now.Steps > _seen.Steps && now.Ticks > _seen.Ticks)
        {
            Steps += now.Steps - _seen.Steps;
            SteppingTicks += now.Ticks - _seen.Ticks;
        }

        _seen = now;
        Count = physics?.Corpses.Count ?? 0;
    }

    private void Take(CorpseRequest corpse, CorpseBody body, IvpRagdoll ragdoll, double seconds)
    {
        // Read, never kept: the ragdoll's own buffer (finding 82).
        (Vector3 position, Quaternion orientation) = ragdoll.State()[0];
        _roots[corpse.EntityIndex] = position;

        if (body.Update is { } update)
        {
            _updates[corpse.EntityIndex] = update;
        }

        if (body.Gib)
        {
            _placements[corpse.EntityIndex] = (position, ValveMatrix.MatrixAngles(StudioBones.FromQuaternion(
                (orientation.X, orientation.Y, orientation.Z, orientation.W), (position.X, position.Y, position.Z))));

            // `GetMassCenterLocalSpace()` carried to the world by `CollisionToWorldSpace`, the prop's own transform (B746).
            if (body.Shape is { Elements: { Count: > 0 } elements })
            {
                _massCentres[corpse.EntityIndex] = position + Vector3.Transform(elements[0].MassCenter, orientation);
            }
        }

        if (corpse.Entity is not { } entity)
        {
            return;
        }

        // `RagdollMoved`'s `SetAbsOrigin( GetRagdollOrigin() )`, the first element (`c_baseanimating.cpp:4608`, B69).
        entity.RagdollOrigin = position;

        (IvpRagdoll Ragdoll, int Updates) now = (ragdoll, body.Moves);
        bool same = _posed.TryGetValue(corpse.EntityIndex, out (IvpRagdoll Ragdoll, int Updates) was) && was == now && entity.Ragdoll is not null;
        if (same)
        {
            return;
        }

        // **`C_ClientRagdoll::LastBoneChangedTime()` returns the physics update time** (`c_baseanimating.cpp:587`), which
        // `CRagdoll::VPhysicsUpdate` advances only while the body moves — so a stepped corpse's pose is rebuilt, and a settled one is a cache
        // hit, which is how the engine draws a pile of them for free.
        entity.LastBoneChangedTime = seconds;

        if (!ReferenceEquals(was.Ragdoll, ragdoll) || entity.Ragdoll is null)
        {
            entity.Ragdoll = ragdoll.PoseHook;
            entity.InvalidateBoneCache();
        }

        _posed[corpse.EntityIndex] = now;
    }

    /// <summary>Forgets what was posed — a new demo, or a map change.</summary>
    public void Clear()
    {
        _of = null;
        _posed.Clear();
        _roots.Clear();
        _updates.Clear();
        _placements.Clear();
        _massCentres.Clear();
    }

    /// <summary>Each element's starting state, from the entity posed at its death with the ragdoll detached.</summary>
    /// <param name="shape">The elements.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="seconds">The death's curtime.</param>
    /// <returns>Each; null for an entity with no pose.</returns>
    /// <remarks>
    /// **Detached, and the cache blown first** — `ForceSetupBonesAtTime` opens with `InvalidateBoneCache(); // blow the cached prev
    /// bones` (`c_baseanimating.cpp:4763`). Attached, the seed would read the simulation's own previous output.
    /// </remarks>
    internal static (Vector3 Position, Quaternion Orientation)[]? Seed(RagdollBody shape, AnimatingEntity entity, double seconds)
    {
        entity.Ragdoll = null;
        entity.InvalidateBoneCache();

        // **With the head on** (B746): the engine seeds from the player's own bones (`GetRagdollInitBoneArrays`), which no
        // decapitation touched; a zeroed head basis would hand the head element no orientation.
        bool posedForSeed;
        entity.BaseTransform = true;

        try
        {
            posedForSeed = entity.SetupBones(StudioBoneFlags.UsedByAnything, seconds);
        }
        finally
        {
            entity.BaseTransform = false;
        }

        if (!posedForSeed)
        {
            entity.InvalidateBoneCache();
            return null;
        }

        BoneAccessor posed = entity.Bones;
        (Vector3 Position, Quaternion Orientation)[] start = new (Vector3, Quaternion)[shape.Elements.Count];

        for (int element = 0; element < start.Length; element++)
        {
            int bone = shape.Elements[element].BoneIndex;

            if (bone < 0 || bone >= posed.Count)
            {
                start[element] = (Vector3.Zero, Quaternion.Identity);
                continue;
            }

            ReadOnlySpan<float> matrix = posed.Bone(bone);
            (float x, float y, float z, float w) = StudioBones.ToQuaternion(matrix);

            start[element] = (new Vector3(matrix[3], matrix[7], matrix[11]), new Quaternion(x, y, z, w));
        }

        entity.InvalidateBoneCache();
        return start;
    }
}
