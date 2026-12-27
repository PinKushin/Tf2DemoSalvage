using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What stopped a client bullet that is neither the world nor a player (B964).</summary>
/// <param name="Entity">Its entity index.</param>
/// <param name="Team">`GetTeamNumber()` as it fired; 0 for none.</param>
/// <param name="SurfaceProp">`trace.surface.surfaceProps`: the struck hitbox's bone's, −1 for none.</param>
public readonly record struct StruckSolid(int Entity, int Team, int SurfaceProp)
{
    /// <summary>
    /// Whether the bullet does anything to it: `FireBullet` impacts nothing on the shooter's team
    /// (`tf_player_shared.cpp:10524`), and `ImpactCallback` has its own gate (<see cref="ServerImpacts.Impacts(int, int?, int?)"/>).
    /// </summary>
    /// <param name="bullet">The bullet.</param>
    /// <returns>True when it is marked, sparks and sounds.</returns>
    public bool Takes(ShotImpact bullet) => Team != bullet.Team && ServerImpacts.Impacts(bullet.DamageType, Team, disguiseTeam: null);
}

/// <summary>An entity that stopped a bullet before the world did.</summary>
/// <param name="End">`trace.endpos`.</param>
/// <param name="Player">The player struck, or null.</param>
/// <param name="Solid">The other entity struck, or null.</param>
/// <param name="Normal">`trace.plane.normal`; zero for a player, whose impact reads none.</param>
public readonly record struct BulletStop(Vector3 End, int? Player, StruckSolid? Solid = null, Vector3 Normal = default);

/// <summary>Where a bullet met a solid entity.</summary>
/// <param name="Prop">The entity.</param>
/// <param name="Fraction">How far along the bullet's whole range.</param>
/// <param name="Normal">The struck side's.</param>
/// <param name="SurfaceProp">The surface property's name; null for none.</param>
public readonly record struct SolidStrike(SceneProp Prop, float Fraction, Vector3 Normal, string? SurfaceProp);

/// <summary>
/// The solid entities with a studio model a client's bullet can meet: buildings, projectiles, dropped weapons, props (B964).
/// </summary>
/// <remarks>
/// <code>
/// CTraceFilterSimple( shooter, COLLISION_GROUP_NONE ).ShouldHitEntity          util_shared.cpp:288-314
///   StandardFilterRules        MASK_SOLID holds CONTENTS_MONSTER, WINDOW and MOVEABLE, so refuses none
///   PassServerEntityFilter     the shooter, what he owns and what owns him
///   ShouldCollide              COLLISION_GROUP_DEBRIS                          baseentity_shared.cpp:619
///   GameRules()->ShouldCollide a respawn room, a door blocker, a vehicle clip, one in a vehicle   gamerules.cpp:676
/// ClipRayToCollideable         engine.dll 0x18018f510: a line against a studio model is its hitboxes' to decide
/// </code>
/// **Whether one is solid is its own networked `m_Collision`**, never a list of classes. An entity is reached only where the
/// ray meets its partition box, the collision bounds turned with it.
/// </remarks>
public static class BulletSolids
{
    /// <summary>`FSOLID_CUSTOMRAYTEST`: `C_BaseAnimating::TestCollision` asks the hitboxes alone.</summary>
    private const int CustomRayTest = 1;

    /// <summary>`UpdatePartition`'s "Bloat a little bit" (`collisionproperty.cpp:1424-1431`).</summary>
    internal static readonly Vector3 Bloat = Vector3.One;

    /// <summary>`SOLID_VPHYSICS`.</summary>
    private const int Vphysics = 6;

    /// <summary>Whether a trace that struck an entity's hitboxes is its vcollide's to place, `SOLID_VPHYSICS` with no ray test of its own.</summary>
    /// <param name="collision">Its solidity.</param>
    /// <returns>True for one whose decal goes into the face the vcollide gives.</returns>
    internal static bool ByItsCollide(SceneCollision? collision) =>
        collision is { SolidType: Vphysics } box && (box.SolidFlags & CustomRayTest) == 0;

    /// <summary>
    /// The groups a trace of `COLLISION_GROUP_NONE` passes: `DEBRIS`, unless its mask holds `CONTENTS_DEBRIS`, `IN_VEHICLE`, `VEHICLE_CLIP`, `DOOR_BLOCKER`
    /// (`const.h:398-424`) and `TFCOLLISION_GROUP_RESPAWNROOMS` (`tf_shareddefs.h:1322`).
    /// </summary>
    private static readonly HashSet<int> Passed = [Debris, 10, 12, 14, 25];

    /// <summary>Whether a trace of `COLLISION_GROUP_NONE` passes an entity of a group.</summary>
    /// <param name="group">`m_CollisionGroup`.</param>
    /// <returns>True when it does.</returns>
    internal static bool Passes(int group) => Passed.Contains(group);

    /// <summary>`COLLISION_GROUP_DEBRIS`.</summary>
    private const int Debris = 1;

    /// <summary>`IsCombatItem()`: the two classes that answer true (`tf_revive.h:47`, `tf_weapon_medigun.h:262`).</summary>
    private static readonly HashSet<string> CombatItems = new(StringComparer.Ordinal) { "CTFReviveMarker", "CTFMedigunShield" };

    /// <summary>An entity where it stands in the world, its parents' places composed; null for none, or one whose parent is no prop.</summary>
    /// <param name="host">The host.</param>
    /// <param name="entity">Its index.</param>
    /// <returns>It, naming no parent.</returns>
    /// <remarks>
    /// *Interpolated:* a child hung from an attachment takes its parent's own place, as no skeleton is posed for one here. One
    /// on a player is left out: what a player wears is not solid.
    /// </remarks>
    public static SceneProp? Placed(DemoHost host, int entity)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (ClientProps.Is(entity))
        {
            return ClientProps.Of(host)?.PropAt(entity);
        }

        if (ClientPhysics.Of(host)?.Corpses.Bodies.GetValueOrDefault(entity) is { Gib: true } piece)
        {
            return piece.Standing();
        }

        if (host.PropAt(entity) is not { } prop)
        {
            return null;
        }

        // Every parent up the chain must be a prop here, or the composed place is one of them's own offset.
        SceneProp? above = prop;
        int budget = Animation.Animating.AnimatingEntity.MaximumFollowDepth;

        while (above?.AttachedTo is { } parent && budget-- > 0)
        {
            // One the server stopped sending has let its children go (`UnlinkFromHierarchy`, `c_baseentity.cpp:2113-2119`), which
            // leaves each its own offset for a place, by the map's origin.
            above = host.Entities?.Get(parent) is { IsDormant: false } ? host.PropAt(parent) : null;
        }

        if (above is not { AttachedTo: null })
        {
            return null;
        }

        return prop.AttachedTo is null
            ? prop
            : prop with
            {
                // Its own scale, body and sequence, whatever a merge takes of its parent's place.
                Pose = At(prop.Pose, ParentChain.Absolute(prop, host.PropAt)),
                AttachedTo = null,
                AttachmentPoint = null,
                BoneMerged = false,
            };
    }

    private static ScenePose At(ScenePose own, ScenePose place) => own with
    {
        X = place.X,
        Y = place.Y,
        Z = place.Z,
        Pitch = place.Pitch,
        Yaw = place.Yaw,
        Roll = place.Roll,
    };

    /// <summary>Every solid entity of a frame, each where it stands in the world.</summary>
    /// <param name="host">The host.</param>
    /// <returns>Them, for <see cref="Of"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public static IReadOnlyList<SceneProp> Standing(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        List<SceneProp> met = [];
        host.SolidsInto(met);
        List<SceneProp> placed = new(met.Count);

        foreach (SceneProp prop in met)
        {
            if (Placed(host, prop.EntityIndex) is { } standing)
            {
                placed.Add(standing);
            }
        }

        // Not the client's own props, corpses and gibs: a client's trace asks for `PARTITION_CLIENT_SOLID_EDICTS` alone
        // (`CEngineTraceClient::SpatialPartitionMask`, engine.dll 0x1800185b0, asked at 0x180192780), and those are on the responsive list.
        return placed;
    }

    /// <summary>Those of a frame's solid entities a shooter's bullet can meet.</summary>
    /// <param name="props">The entities, each where it stands in the world.</param>
    /// <param name="shooter">The shooter's entity index.</param>
    /// <param name="spared">
    /// Under `GameModeUsesUpgrades()` his team, whose combat items `CTraceFilterIgnoreFriendlyCombatItems` passes; else null.
    /// </param>
    /// <param name="debris">
    /// Whether the mask holds `CONTENTS_DEBRIS`, as `MASK_SHOT` does and a bullet's `MASK_SOLID` does not: then `COLLISION_GROUP_DEBRIS` is met
    /// too (`CBaseEntity::ShouldCollide`, `baseentity_shared.cpp:619-626`).
    /// </param>
    /// <returns>Them, each with its partition box.</returns>
    public static IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> Of(
        IReadOnlyList<SceneProp> props, int shooter, int? spared, bool debris = false)
    {
        ArgumentNullException.ThrowIfNull(props);

        List<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids = [];

        foreach (SceneProp prop in props)
        {
            if (prop is not { Kind: SceneModelKind.Studio, Collision: { IsMet: true } box } ||
                (Passed.Contains(box.CollisionGroup) && !(debris && box.CollisionGroup == Debris)) || prop.EntityIndex == shooter || prop.OwnedBy == shooter ||
                (spared is not null && prop.TeamNumber == spared && prop.ClassName is { } name && CombatItems.Contains(name)))
            {
                continue;
            }

            (Vector3 min, Vector3 max) = Surrounding(prop, box);
            solids.Add((prop, min, max));
        }

        return solids;
    }

    /// <summary>
    /// Those a `COLLISION_GROUP_DEBRIS` trace meets: `COLLISION_GROUP_NONE` and `COLLISION_GROUP_PUSHAWAY` alone
    /// (`CGameRules::ShouldCollide`, `gamerules.cpp:692-717`).
    /// </summary>
    /// <param name="solids">Those a trace of `COLLISION_GROUP_NONE` can meet.</param>
    /// <returns>The ones left.</returns>
    internal static IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> MetByDebris(
        IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids) =>
        [.. solids.Where(static solid => solid.Prop.Collision is { } collision && MetByDebris(collision.CollisionGroup))];

    /// <summary>Whether a `COLLISION_GROUP_DEBRIS` trace meets an entity of a group: `COLLISION_GROUP_NONE` or `COLLISION_GROUP_PUSHAWAY`.</summary>
    /// <param name="group">`m_CollisionGroup`.</param>
    /// <returns>True when it does.</returns>
    internal static bool MetByDebris(int group) => group is 0 or 17;

    /// <summary>The first of them a bullet meets before the world stops it, or null.</summary>
    /// <param name="solids">Those it can meet.</param>
    /// <param name="start">`vecStart`.</param>
    /// <param name="end">`vecEnd`, its whole range.</param>
    /// <param name="worldFraction">How far the world lets it get.</param>
    /// <param name="hitboxes">
    /// An entity's hitboxes against a ray: the fraction, 1 for a miss, its normal and surface; null for one whose hitboxes could
    /// not be tested, whose collision box then stands in as `ClipRayToBBox` does.
    /// </param>
    /// <param name="collide">A `SOLID_VPHYSICS` entity's vcollide against a line: the hit, or null for a miss or none.</param>
    /// <param name="extents">Half the size of a box swept along the line, centred, which meets the boxes and not the hitboxes; zero for a line.</param>
    /// <returns>The strike.</returns>
    public static SolidStrike? First(
        IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids,
        Vector3 start,
        Vector3 end,
        float worldFraction,
        Func<int, Vector3, Vector3, (float Fraction, Vector3 Normal, string? SurfaceProp)?> hitboxes,
        Func<SceneProp, Vector3, Vector3, (float Fraction, Vector3 Normal)?> collide,
        Vector3 extents = default)
    {
        ArgumentNullException.ThrowIfNull(solids);
        ArgumentNullException.ThrowIfNull(hitboxes);
        ArgumentNullException.ThrowIfNull(collide);

        Vector3 delta = end - start;
        Vector3 clipped = start + (delta * worldFraction);
        SolidStrike? first = null;

        foreach ((SceneProp prop, Vector3 min, Vector3 max) in solids)
        {
            if (PlayerBulletTrace.SegmentHitsBox(start, clipped, min - Bloat - extents, max + Bloat + extents) is null)
            {
                continue;
            }

            (float Fraction, Vector3 Normal, string? SurfaceProp) hit = hitboxes(prop.EntityIndex, start, delta) ??
                (OnBox(prop, start, end, extents), -Vector3.Normalize(delta), null);

            // The vcollide's own trace stands, with the hitbox's surface: a bullet through its gaps meets nothing.
            if (hit.Fraction < 1f && ByItsCollide(prop.Collision))
            {
                (float fraction, Vector3 normal) = collide(prop, start, end) ?? (1f, default);
                hit = (fraction, normal, hit.SurfaceProp);
            }

            if (hit.Fraction < 1f && hit.Fraction < (first?.Fraction ?? worldFraction))
            {
                first = new SolidStrike(prop, hit.Fraction, hit.Normal, hit.SurfaceProp);
            }
        }

        return first;
    }

    /// <summary>`ClipRayToBBox`: how far a line, or a box swept along it, gets before an entity's collision box, 1 past it.</summary>
    private static float OnBox(SceneProp prop, Vector3 start, Vector3 end, Vector3 extents)
    {
        (Vector3 min, Vector3 max) = Bounds(prop, prop.Collision!.Value);
        return PlayerBulletTrace.SegmentHitsBox(start, end, min - extents, max + extents) ?? 1f;
    }

    /// <summary>
    /// `WorldSpaceSurroundingBounds`, what the partition finds it by: the box it specifies, which never turns
    /// (`USE_SPECIFIED_BOUNDS`, `collisionproperty.cpp:1155-1158`), a boss's; else its collision bounds.
    /// </summary>
    private static (Vector3 Min, Vector3 Max) Surrounding(SceneProp prop, SceneCollision box)
    {
        if (box.Surrounding is not { } around)
        {
            return Bounds(prop, box);
        }

        Vector3 origin = new(prop.Pose.X, prop.Pose.Y, prop.Pose.Z);
        return (
            origin + new Vector3(around.Mins.X, around.Mins.Y, around.Mins.Z),
            origin + new Vector3(around.Maxs.X, around.Maxs.Y, around.Maxs.Z));
    }

    /// <summary>`WorldSpaceAABB`: the collision bounds at the entity, turned with it where they are its own (`collisionproperty.cpp`).</summary>
    private static (Vector3 Min, Vector3 Max) Bounds(SceneProp prop, SceneCollision box)
    {
        Vector3 origin = new(prop.Pose.X, prop.Pose.Y, prop.Pose.Z);
        Vector3 min = new(box.Mins.X, box.Mins.Y, box.Mins.Z);
        Vector3 max = new(box.Maxs.X, box.Maxs.Y, box.Maxs.Z);

        if (!box.BoundsInEntitySpace)
        {
            return (origin + min, origin + max);
        }

        // `TransformAABB`: the centre transformed, the extents by the rotation's absolute values.
        (Vector3 forward, Vector3 left, Vector3 up) = StaticPropCollision.AngleMatrix(prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll);
        Vector3 centre = (min + max) * 0.5f;
        Vector3 half = max - centre;
        Vector3 at = origin + (forward * centre.X) + (left * centre.Y) + (up * centre.Z);
        Vector3 reach = (Vector3.Abs(forward) * half.X) + (Vector3.Abs(left) * half.Y) + (Vector3.Abs(up) * half.Z);

        return (at - reach, at + reach);
    }
}
