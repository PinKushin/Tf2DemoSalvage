using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>A box the recorder's movement meets: a player or a building, world-aligned.</summary>
/// <param name="Min">Its low corner in the world.</param>
/// <param name="Max">Its high corner.</param>
/// <param name="Entity">Its entity index, which the trace reports.</param>
/// <param name="Contents">The team contents a mask must carry for it to block — a player's; 0 for one that always does.</param>
public readonly record struct MovementBox(Vector3 Min, Vector3 Max, int Entity, int Contents);

/// <summary>
/// Everything <c>CTFGameMovement::TracePlayerBBox</c> meets at one packet's tick (D205, B450): the map, the brush entities
/// <c>CTraceFilterObject</c> passes, building boxes, and enemy players.
/// </summary>
/// <remarks>
/// The filter is <c>CTraceFilterObject</c> over <c>CTraceFilterSimple</c> with <c>COLLISION_GROUP_PLAYER_MOVEMENT</c>
/// (<c>tf_gamemovement.cpp:2223-2328</c>, <c>util_shared.cpp:288-314</c>). <c>MASK_PLAYERSOLID</c> carries
/// <c>CONTENTS_MONSTER</c>, <c>CONTENTS_WINDOW</c> and <c>CONTENTS_MOVEABLE</c> (<c>bspflags.h:108</c>), so
/// <c>StandardFilterRules</c> (<c>util_shared.cpp:241</c>) passes every entity; the entity's own <c>ShouldCollide</c> and
/// <see cref="PlayerMovementCollidesWith"/> decide.
///
/// A brush entity with angles is carried with them; <see cref="MapLevel.TraceHull"/> turns the ray into its frame as
/// <c>CM_TransformedBoxTrace</c> does (B450).
/// </remarks>
public sealed class MovementWorld
{
    /// <summary><c>MASK_PLAYERSOLID</c> (<c>bspflags.h:108</c>).</summary>
    public const int MaskPlayerSolid = BspLeafTree.MaskPlayerSolid;

    /// <summary><c>CONTENTS_REDTEAM</c>, <c>CONTENTS_TEAM1</c> (<c>tf_shareddefs.h:61</c>, <c>bspflags.h:46</c>).</summary>
    public const int ContentsRedTeam = 0x800;

    /// <summary><c>CONTENTS_BLUETEAM</c>, <c>CONTENTS_TEAM2</c> (<c>tf_shareddefs.h:62</c>, <c>bspflags.h:47</c>).</summary>
    public const int ContentsBlueTeam = 0x1000;

    private const int TeamRed = 2;
    private const int TeamBlue = 3;
    private const int SolidBbox = 2;
    private const int FsolidNotSolid = 4;
    private const int GroupDebris = 1;
    private const int GroupPushaway = 17;
    private const int StateTeamWin = 5;
    private const float DistEpsilon = 0.03125f;

    private readonly MapLevel _level;
    private readonly List<(SolidBrush Brush, string ClassName, SceneCollision Collision, int? Team)> _brushes;
    private readonly int? _roundState;
    private readonly List<MovementBox> _boxes;
    private readonly Dictionary<int, List<SolidBrush>> _brushesByMask = [];

    private MovementWorld(
        MapLevel level,
        List<(SolidBrush, string, SceneCollision, int?)> brushes,
        int? roundState,
        List<MovementBox> boxes)
    {
        _level = level;
        _brushes = brushes;
        _roundState = roundState;
        _boxes = boxes;
    }

    /// <summary>
    /// The world as the host's client entities stand when prediction runs (D283 group G): each entity's current origin
    /// and angles, which are the network values for one updated this frame (<c>MoveToLastReceivedPosition</c> in
    /// <c>PostDataUpdate</c>, <c>c_baseentity.cpp:2544-2552</c>) and the last frame's interpolation for the rest, since the
    /// frame's prediction runs before <c>OnRenderStart</c> interpolates. A dormant entity is out of the partition.
    /// </summary>
    /// <param name="host">The host's entity list.</param>
    /// <param name="level">The map.</param>
    /// <param name="recorder">The recorder, as networked.</param>
    /// <returns>The world.</returns>
    /// <remarks>
    /// ponytail: a building's local origin, where the engine traces <c>GetAbsOrigin()</c>; add its parent when one turns up on a train.
    /// </remarks>
    public static MovementWorld At(ClientEntityList host, MapLevel level, RecorderInputs recorder)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(recorder);

        List<(SolidBrush, string, SceneCollision, int?)> brushes = [];
        List<MovementBox> boxes = [];
        IReadOnlyList<BspModel> models = level.BrushModels ?? [];
        List<ClientEntity> entities = [.. host.All];
        entities.Sort((left, right) => left.Index.CompareTo(right.Index));

        // Players first, then buildings, in the order boxes are listed.
        foreach (ClientEntity entity in entities)
        {
            if (!entity.IsDormant && entity.IsPlayer &&
                PlayerBox(entity, recorder) is { } box)
            {
                boxes.Add(box);
            }
        }

        foreach (ClientEntity entity in entities)
        {
            if (entity.IsDormant || entity.Collision is not { } collision)
            {
                continue;
            }

            if (SolidBrushEntities.Placed(entity, models) is { } brush)
            {
                brushes.Add((
                    brush,
                    entity.ClassName ?? string.Empty,
                    collision,
                    entity.Team));
            }
            else if (entity.ClassName is SentrygunClass or DispenserClass or TeleporterClass &&
                BuildingBox(entity.Index, collision.SolidType, collision.SolidFlags, Position(entity.LocalOrigin), collision.Mins, collision.Maxs) is { } box)
            {
                boxes.Add(box);
            }
        }

        return new MovementWorld(level, brushes, host.GameRules.Exists ? host.GameRules.RoundState : null, boxes);
    }

    /// <summary>
    /// What <c>CTFPlayerAnimState::Update</c> stands a kart on (<c>tf_playeranimstate.cpp:447-453</c>): <c>UTIL_TraceLine</c> from
    /// his origin to 64 below it, <c>MASK_SOLID</c>, <c>COLLISION_GROUP_PLAYER_MOVEMENT</c>, past himself. A player stops none of
    /// it: <c>C_TFPlayer::ShouldCollide</c> asks that mask for his team's contents.
    /// </summary>
    /// <param name="host">The host's entity list.</param>
    /// <param name="level">The map.</param>
    /// <param name="any">Any player in a kart: whose world it is decides only which player's box is left out, and none is met.</param>
    /// <returns>For each kart, `tr.plane.normal` where `tr.DidHit()`, zero for a start inside something solid; null for nothing met.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Func<ClientEntity, Vector3?> GroundUnder(ClientEntityList host, MapLevel level, ClientEntity any)
    {
        ArgumentNullException.ThrowIfNull(any);

        MovementWorld world = At(host, level, RecorderInputs.From(any, host, items: null));
        return kart =>
        {
            Vector3 origin = Position(kart.AbsOrigin);
            return world.Trace(origin, origin - new Vector3(0f, 0f, 64f), Vector3.Zero, Vector3.Zero, BspLeafTree.MaskSolid) is { } met &&
                (met.Fraction < 1f || met.StartSolid || met.AllSolid)
                    ? new Vector3(met.Normal.X, met.Normal.Y, met.Normal.Z)
                    : null;
        };
    }

    /// <summary>What a blueprint is set down on (`baseobject_shared.cpp:509-700`, B1370): this world, past its builder.</summary>
    /// <param name="host">The host's entity list.</param>
    /// <param name="level">The map.</param>
    /// <param name="builder">Who holds it.</param>
    /// <returns>The trace.</returns>
    /// <remarks>
    /// `MASK_PLAYERSOLID_BRUSHONLY` has no `CONTENTS_MONSTER`, so `StandardFilterRules` refuses whatever is no brush (`util_shared.cpp:252-256`): no player
    /// and no building is ground. `MASK_SOLID` has it, and its trace is of `COLLISION_GROUP_PLAYER` past no one (`baseobject_shared.cpp:698`): every living
    /// player stops it, the builder too, since only player movement asks for the other team's contents.
    /// </remarks>
    public static BlueprintTrace UnderBlueprint(ClientEntityList host, MapLevel level, ClientEntity builder)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(builder);

        MovementWorld world = At(host, level, RecorderInputs.From(builder, host, items: null));
        List<MovementBox> solid = world._boxes.FindAll(static box => box.Contents == 0);

        foreach (ClientEntity entity in host.All)
        {
            if (entity is { IsDormant: false, IsPlayer: true, LifeState: 0, Team: TeamRed or TeamBlue })
            {
                solid.Add(PlayerHull(entity, contents: 0));
            }
        }

        MovementWorld brushes = new(level, world._brushes, world._roundState, []);
        MovementWorld all = new(level, world._brushes, world._roundState, solid);

        return (from, to, mins, maxs, others) =>
        {
            BspTrace? trace = others ? all.Trace(from, to, mins, maxs, BspLeafTree.MaskSolid) : brushes.Trace(from, to, mins, maxs, BrushOnly);

            return trace is { } met
                ? new BlueprintHit(met.Fraction, met.StartSolid, met.Normal.Z, IsTrain(host, met.BrushEntity))
                : new BlueprintHit(1f);
        };
    }

    /// <summary>`MASK_PLAYERSOLID_BRUSHONLY` (`bspflags.h:134`): `MASK_SOLID` as the tree has it, and player clip.</summary>
    private const int BrushOnly = BspLeafTree.MaskSolid | BspLeafTree.ContentsPlayerClip;

    private static bool IsTrain(ClientEntityList host, int entity) => entity > 0 && host.Get(entity)?.ClassName == SchemaClasses.TrainClass;

    private static Vector3 Position((float X, float Y, float Z) value) => new(value.X, value.Y, value.Z);

    /// <summary>The buildings, by server class.</summary>
    private const string SentrygunClass = "CObjectSentrygun";
    private const string DispenserClass = "CObjectDispenser";
    private const string TeleporterClass = "CObjectTeleporter";

    /// <summary><c>UTIL_TraceRay</c> of a player box through this world, with <c>CTraceFilterObject</c>.</summary>
    /// <param name="start">The box's origin at the start.</param>
    /// <param name="end">Its origin at the end.</param>
    /// <param name="mins">Its low corner relative to the origin.</param>
    /// <param name="maxs">Its high corner.</param>
    /// <param name="mask"><c>PlayerSolidMask()</c>.</param>
    /// <returns>The trace; null with no world.</returns>
    public BspTrace? Trace(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, int mask)
    {
        if (_level.TraceHull(
                (start.X, start.Y, start.Z), (end.X, end.Y, end.Z), (mins.X, mins.Y, mins.Z), (maxs.X, maxs.Y, maxs.Z), mask,
                BrushesFor(mask))
            is not { } nearest)
        {
            return null;
        }

        // `CEngineTrace::TraceRay` (B681): a WORLD trace that starts solid asks no entity, and an `allsolid` merge ends the loop.
        // ponytail: the boxes sweep the whole ray and are scaled as it, where the engine cuts the ray at the world's fraction for every
        // entity at once; the fraction compares the same, a start-solid box's `fractionleftsolid` is of the whole ray.
        if (nearest is { StartSolid: true, BrushEntity: -1 })
        {
            return nearest;
        }

        foreach (MovementBox box in _boxes)
        {
            if (nearest.AllSolid)
            {
                break;
            }

            if (box.Contents != 0 && (mask & box.Contents) == 0)
            {
                continue;
            }

            if (Sweep(start, end, mins, maxs, box) is { } hit)
            {
                nearest = MapLevel.Nearer(nearest, hit);
            }
        }

        return nearest;
    }

    private List<SolidBrush> BrushesFor(int mask)
    {
        if (_brushesByMask.TryGetValue(mask, out List<SolidBrush>? cached))
        {
            return cached;
        }

        List<SolidBrush> passing = [];

        foreach ((SolidBrush brush, string className, SceneCollision collision, int? team) in _brushes)
        {
            if (ShouldCollide(className, collision, team, _roundState, mask))
            {
                passing.Add(brush);
            }
        }

        _brushesByMask[mask] = passing;
        return passing;
    }

    /// <summary>Whether a brush entity stops player movement under a mask.</summary>
    /// <param name="className">Its server class.</param>
    /// <param name="collision">Its networked solidity.</param>
    /// <param name="team">Its <c>m_iTeamNum</c>.</param>
    /// <param name="roundState"><c>m_iRoundState</c>; null when the demo does not say.</param>
    /// <param name="mask">The trace's mask.</param>
    /// <returns>True when the trace meets it.</returns>
    internal static bool ShouldCollide(string className, SceneCollision collision, int? team, int? roundState, int mask)
    {
        // A non-solid entity leaves PARTITION_CLIENT_SOLID_EDICTS. Any other is met: most doors and trains are SOLID_VPHYSICS (SolidBrushEntities).
        if (collision.SolidType == 0 || (collision.SolidFlags & FsolidNotSolid) != 0)
        {
            return false;
        }

        // C_FuncRespawnRoomVisualizer::ShouldCollide (c_func_respawnroom.cpp:69-97) and C_FuncForceField's
        // (c_func_forcefield.cpp:45-73): off on a team win, never for TEAM_UNASSIGNED, and for player movement only
        // against a mask carrying the wall's own team's contents — an enemy's.
        if (className is "CFuncRespawnRoomVisualizer" or "CFuncForceField")
        {
            int wall = team switch
            {
                TeamBlue => ContentsBlueTeam,
                TeamRed => ContentsRedTeam,
                _ => 0,
            };

            if (roundState == StateTeamWin || team is null or 0 || (wall != 0 && (mask & wall) == 0))
            {
                return false;
            }
        }
        // CBaseEntity::ShouldCollide (baseentity_shared.cpp:619-627) refuses DEBRIS to a mask without CONTENTS_DEBRIS,
        // which MASK_PLAYERSOLID is; the game rules below refuse the same group, so one check stands for both.
        return PlayerMovementCollidesWith(collision.CollisionGroup);
    }

    /// <summary>
    /// <c>CTFGameRules::ShouldCollide( COLLISION_GROUP_PLAYER_MOVEMENT, group )</c> (<c>tf_gamerules.cpp:18000-18116</c>)
    /// over <c>CGameRules::ShouldCollide</c> (<c>gamerules.cpp:676-782</c>), each rule read with the pair sorted low first.
    /// </summary>
    internal static bool PlayerMovementCollidesWith(int group) => group switch
    {
        GroupDebris or 2 => false, // DEBRIS, DEBRIS_TRIGGER sort first and collide with nothing (gamerules.cpp:713)
        3 => false, // INTERACTIVE_DEBRIS (:734)
        10 => false, // IN_VEHICLE (:704)
        11 => false, // WEAPON (tf_gamerules.cpp:18009)
        12 => false, // VEHICLE_CLIP, which only a VEHICLE meets (gamerules.cpp:771)
        13 => false, // PROJECTILE (tf_gamerules.cpp:18016)
        14 => false, // DOOR_BLOCKER, which only an NPC meets (gamerules.cpp:707)
        16 => false, // DISSOLVING, which only NONE meets (:720)
        GroupPushaway => false, // (:685)
        20 => false, // TF_COLLISIONGROUP_GRENADES (tf_gamerules.cpp:18057)
        23 => false, // TFCOLLISION_GROUP_COMBATOBJECT (:18097)
        24 or 27 => false, // TFCOLLISION_GROUP_ROCKETS, ROCKET_BUT_NOT_WITH_OTHER_ROCKETS (:18028)
        26 => false, // TFCOLLISION_GROUP_TANK (:18109)
        _ => true, // PASSABLE_DOOR refuses COLLISION_GROUP_PLAYER alone (:710); RESPAWNROOMS takes movement (:18062)
    };

    /// <summary>An enemy player's box, or null for the recorder, the dead, a teammate or a player on no team.</summary>
    /// <remarks>
    /// A player blocks another's movement only through <c>C_TFPlayer::ShouldCollide</c>'s team contents, which
    /// <c>PlayerSolidMask</c> adds for the enemy (<c>tf_gamemovement.cpp:269-283</c>).
    /// </remarks>
    private static MovementBox? PlayerBox(ClientEntity player, RecorderInputs recorder)
    {
        if (player.Index == recorder.EntityIndex || player.LifeState != 0 || player.Team is not (TeamRed or TeamBlue) || player.Team == recorder.Team)
        {
            return null;
        }

        return PlayerHull(player, player.Team == TeamBlue ? ContentsBlueTeam : ContentsRedTeam);
    }

    /// <summary>`VEC_HULL` and `VEC_DUCK_HULL` (tf_gamerules.cpp:1313-1317), by his scale (shareddefs.h:88-99).</summary>
    private static MovementBox PlayerHull(ClientEntity player, int contents)
    {
        Vector3 origin = Position(player.LocalOrigin);
        float top = (player.Flags & 2) != 0 ? 62f : 82f;

        return new MovementBox(
            origin + (new Vector3(-24f, -24f, 0f) * player.ModelScale),
            origin + (new Vector3(24f, 24f, top) * player.ModelScale),
            player.Index,
            contents);
    }

    /// <summary>A solid building's world-aligned box, or null for one not <c>SOLID_BBOX</c> or not solid.</summary>
    /// <remarks>
    /// A building is <c>SOLID_BBOX</c> with its <c>UTIL_SetSize</c> bounds, world-aligned, and is met whatever its team:
    /// <c>CTraceFilterObject</c> hits the recorder's own (<c>tf_gamemovement.cpp:2234-2255</c>) and
    /// <c>CTraceFilterSimple</c> everyone else's, since no rule refuses <c>TFCOLLISION_GROUP_OBJECT</c> or
    /// <c>_SOLIDTOPLAYERMOVEMENT</c> (<c>tf_obj.cpp:3368-3379</c>) to player movement.
    /// </remarks>
    private static MovementBox? BuildingBox(
        int index, int solidType, int solidFlags, Vector3 origin, (float X, float Y, float Z) mins, (float X, float Y, float Z) maxs) =>
        solidType != SolidBbox || (solidFlags & FsolidNotSolid) != 0
            ? null
            : new MovementBox(origin + new Vector3(mins.X, mins.Y, mins.Z), origin + new Vector3(maxs.X, maxs.Y, maxs.Z), index, 0);

    /// <summary>
    /// A player box swept against a world-aligned box: Source's <c>IntersectRayWithBox</c> with
    /// <c>flTolerance = DIST_EPSILON</c> (<c>public/collisionutils.cpp:1130-1252</c>), the box grown by the player's.
    /// </summary>
    /// <remarks>
    /// Faces in the published order, −x, −y, −z, then +x, +y, +z (<c>:1144-1155</c>), because an entry inside the epsilon is
    /// clamped to 0 before <c>f &gt; t1</c> and so the FIRST face to reach 0 is the one kept (<c>:1176-1189</c>). A hit is
    /// <c>t1 &lt; t2 &amp;&amp; t1 &gt;= 0</c> (<c>:1201</c>), with no lower bound. Starting inside is startsolid at fraction 0
    /// with plane normal (1, 0, 0) and <c>plane.dist = startpos[0]</c>, allsolid when <c>t2 &lt;= 0 || t2 &gt;= 1</c>
    /// (<c>:1240-1250</c>) — so a recorder who starts inside a building is held there, as the engine holds him.
    /// *Interpolated:* that the engine's SOLID_BBOX clip passes <c>DIST_EPSILON</c> is in the unshipped enginetrace.
    /// </remarks>
    internal static BspTrace? Sweep(Vector3 start, Vector3 end, Vector3 mins, Vector3 maxs, MovementBox box)
    {
        Vector3 min = box.Min - maxs;
        Vector3 max = box.Max - mins;
        Vector3 delta = end - start;
        float enter = -1f;
        float leave = 1f;
        int side = -1;
        bool startSolid = true;

        for (int face = 0; face < 6; face++)
        {
            int axis = face % 3;
            float d1 = face >= 3 ? start[axis] - max[axis] : min[axis] - start[axis];
            float d2 = face >= 3 ? d1 + delta[axis] : d1 - delta[axis];

            if (d1 > 0f && d2 > 0f)
            {
                return null;
            }

            if (d1 <= 0f && d2 <= 0f)
            {
                continue;
            }

            if (d1 > 0f)
            {
                startSolid = false;
            }

            if (d1 > d2)
            {
                float fraction = MathF.Max(d1 - DistEpsilon, 0f) / (d1 - d2);

                if (fraction > enter)
                {
                    enter = fraction;
                    side = face;
                }
            }
            else
            {
                leave = MathF.Min(leave, (d1 + DistEpsilon) / (d1 - d2));
            }
        }

        if (enter < leave && enter >= 0f)
        {
            Vector3 normal = Vector3.Zero;
            normal[side % 3] = side >= 3 ? 1f : -1f;

            return new BspTrace(enter, -1, (normal.X, normal.Y, normal.Z), AllSolid: false, BrushEntity: box.Entity);
        }

        return startSolid
            ? new BspTrace(
                0f, -1, (1f, 0f, 0f), AllSolid: leave <= 0f || leave >= 1f, Distance: start.X, BrushEntity: box.Entity, StartSolid: true)
            : null;
    }
}
