using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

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
    private const int SolidBsp = 1;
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

    /// <summary>The world as it stood at a packet's tick.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="brushTracks">Its brush entity tracks with their models' head nodes.</param>
    /// <param name="level">The map.</param>
    /// <param name="tick">The packet's tick.</param>
    /// <param name="recorder">The recorder, as networked then.</param>
    /// <returns>The world.</returns>
    public static MovementWorld At(
        DemoTimeline timeline,
        IReadOnlyList<(ScenePropTrack Track, int HeadNode)> brushTracks,
        MapLevel level,
        int tick,
        RecorderInputs recorder)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(brushTracks);
        ArgumentNullException.ThrowIfNull(recorder);

        List<(SolidBrush, string, SceneCollision, int?)> brushes = [];

        foreach ((ScenePropTrack track, int headNode) in brushTracks)
        {
            if (track.Alive(tick) && track.AtKeyframe(tick) is { } pose && track.CollisionAt(tick) is { } collision)
            {
                brushes.Add((
                    new SolidBrush(
                        headNode,
                        new Vector3(pose.X, pose.Y, pose.Z),
                        track.EntityIndex,
                        new Vector3(pose.Pitch, pose.Yaw, pose.Roll)),
                    track.ClassName,
                    collision,
                    track.FactsAt(tick).TeamNumber));
            }
        }

        return new MovementWorld(
            level, brushes, timeline.RoundStateAt(tick), Boxes(timeline.PlayersAt(tick), timeline.BuildingsAt(tick), recorder));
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
    /// ponytail: local origins, where the engine traces <c>GetAbsOrigin()</c>; a parented brush entity or building is
    /// placed off its parent. Add the hierarchy when one turns up.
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

        // Players first, then buildings, as the timeline's boxes are listed.
        foreach (ClientEntity entity in entities)
        {
            if (!entity.IsDormant && entity.IsPlayer &&
                PlayerBox(entity.Index, entity.LifeState == 0, entity.Team, entity.Flags, Position(entity.LocalOrigin), recorder) is { } box)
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

            if (HeadNode(entity.ModelPath, models) is { } headNode)
            {
                brushes.Add((
                    new SolidBrush(headNode, Position(entity.LocalOrigin), entity.Index, Position(entity.LocalAngles)),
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

    private static Vector3 Position((float X, float Y, float Z) value) => new(value.X, value.Y, value.Z);

    /// <summary>The buildings the timeline lists (`DemoTimeline.Buildings`), by server class.</summary>
    private const string SentrygunClass = "CObjectSentrygun";
    private const string DispenserClass = "CObjectDispenser";
    private const string TeleporterClass = "CObjectTeleporter";

    /// <summary>The brush entity tracks a movement trace can meet: every one whose model is a <c>*N</c> submodel.</summary>
    /// <param name="props">Every prop track.</param>
    /// <param name="models">The map's models.</param>
    /// <returns>Each with its model's head node.</returns>
    public static IReadOnlyList<(ScenePropTrack Track, int HeadNode)> BrushTracks(IReadOnlyList<ScenePropTrack> props, IReadOnlyList<BspModel> models)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(models);

        List<(ScenePropTrack, int)> found = [];

        foreach (ScenePropTrack track in props)
        {
            if (HeadNode(track.ModelPath, models) is { } headNode)
            {
                found.Add((track, headNode));
            }
        }

        return found;
    }

    /// <summary>The head node of a <c>*N</c> submodel, or null for any other model.</summary>
    private static int? HeadNode(string? modelPath, IReadOnlyList<BspModel> models) =>
        modelPath is { Length: > 1 } && modelPath[0] == '*' &&
        int.TryParse(modelPath.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) &&
        model > 0 && model < models.Count
            ? models[model].HeadNode
            : null;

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
        // A non-solid entity leaves PARTITION_CLIENT_SOLID_EDICTS, and only SOLID_BSP walks the brush model.
        if (collision.SolidType != SolidBsp || (collision.SolidFlags & FsolidNotSolid) != 0)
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

    /// <summary>The boxes at a tick: every enemy player, and every solid building of either team.</summary>
    /// <param name="players">The players then.</param>
    /// <param name="buildings">The buildings then.</param>
    /// <param name="recorder">The recorder.</param>
    /// <returns>The boxes.</returns>
    /// <remarks>
    /// A player blocks another's movement only through <c>C_TFPlayer::ShouldCollide</c>'s team contents, which
    /// <c>PlayerSolidMask</c> adds for the enemy (<c>tf_gamemovement.cpp:269-283</c>). A building is <c>SOLID_BBOX</c>
    /// with its <c>UTIL_SetSize</c> bounds, world-aligned, and is met whatever its team: <c>CTraceFilterObject</c> hits the
    /// recorder's own (<c>:2234-2255</c>) and <c>CTraceFilterSimple</c> everyone else's, since no rule refuses
    /// <c>TFCOLLISION_GROUP_OBJECT</c> or <c>_SOLIDTOPLAYERMOVEMENT</c> (<c>tf_obj.cpp:3368-3379</c>) to player movement.
    /// </remarks>
    internal static List<MovementBox> Boxes(IReadOnlyList<ScenePlayer> players, IReadOnlyList<SceneBuilding> buildings, RecorderInputs recorder)
    {
        List<MovementBox> boxes = [];

        foreach (ScenePlayer other in players)
        {
            if (PlayerBox(other.EntityIndex, other.IsAlive, other.Team, other.Flags ?? 0, new Vector3(other.X, other.Y, other.Z), recorder) is { } box)
            {
                boxes.Add(box);
            }
        }

        foreach (SceneBuilding building in buildings)
        {
            if (building is { Position: { } at, Mins: { } mins, Maxs: { } maxs } &&
                BuildingBox(building.EntityIndex, building.SolidType, building.SolidFlags, new Vector3(at.X, at.Y, at.Z), mins, maxs) is { } box)
            {
                boxes.Add(box);
            }
        }

        return boxes;
    }

    /// <summary>An enemy player's box, or null for the recorder, the dead, a teammate or a player on no team.</summary>
    private static MovementBox? PlayerBox(int index, bool alive, int? team, int flags, Vector3 origin, RecorderInputs recorder)
    {
        if (index == recorder.EntityIndex || !alive || team is not (TeamRed or TeamBlue) || team == recorder.Team)
        {
            return null;
        }

        // VEC_HULL and VEC_DUCK_HULL (tf_gamerules.cpp:1313-1317).
        float top = (flags & 2) != 0 ? 62f : 82f;

        return new MovementBox(
            origin + new Vector3(-24f, -24f, 0f),
            origin + new Vector3(24f, 24f, top),
            index,
            team == TeamBlue ? ContentsBlueTeam : ContentsRedTeam);
    }

    /// <summary>A solid building's world-aligned box, or null for one not <c>SOLID_BBOX</c> or not solid.</summary>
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
