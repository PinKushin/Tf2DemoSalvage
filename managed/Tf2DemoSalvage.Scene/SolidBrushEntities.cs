using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A brush entity a trace meets: its model's head node, where it stands, and whether it has moved.</summary>
/// <param name="HeadNode">`dmodel_t::headnode`, the root of the entity's own subtree.</param>
/// <param name="Origin">`m_vecOrigin` at the tick: the model's geometry is compiled about it.</param>
/// <param name="Entity">Its entity index, which a decal on it rides.</param>
/// <param name="Angles">`m_angRotation` as pitch, yaw, roll in degrees; zero for an unturned model (`CM_TransformedBoxTrace`).</param>
public readonly record struct SolidBrush(int HeadNode, Vector3 Origin, int Entity = -1, Vector3 Angles = default)
{
    /// <summary>
    /// Whether it is drawn, and with it the decals it holds (`ShouldDraw`, `c_baseentity.cpp:1437-1451`): most of TF2's doors are
    /// an unseen brush that stops what meets it, with a model of a door hung from it.
    /// </summary>
    public bool Drawn { get; init; } = true;

    /// <summary>`m_nRenderMode`, which `DamageDecal` picks its decal by.</summary>
    public int RenderMode { get; init; }

    /// <summary>`m_CollisionGroup`, which decides whether a trace of `COLLISION_GROUP_DEBRIS` meets it (<see cref="BulletSolids.MetByDebris(int)"/>).</summary>
    public int CollisionGroup { get; init; }

    /// <summary>`VectorITransform`: a point of the world in the model's own frame, which its decals are kept in.</summary>
    /// <param name="point">The point.</param>
    /// <returns>It, from the model's origin along its own axes.</returns>
    public Vector3 ToModel(Vector3 point)
    {
        (Vector3 forward, Vector3 left, Vector3 up) = StaticPropCollision.AngleMatrix(Angles.X, Angles.Y, Angles.Z);
        Vector3 from = point - Origin;
        return new Vector3(Vector3.Dot(forward, from), Vector3.Dot(left, from), Vector3.Dot(up, from));
    }

    /// <summary>`VectorTransform`: a point of the model where it stands in the world.</summary>
    /// <param name="point">The point, in the model's frame.</param>
    /// <returns>It, in the world.</returns>
    public Vector3 ToWorld(Vector3 point)
    {
        (Vector3 forward, Vector3 left, Vector3 up) = StaticPropCollision.AngleMatrix(Angles.X, Angles.Y, Angles.Z);
        return Origin + (forward * point.X) + (left * point.Y) + (up * point.Z);
    }
}

/// <summary>The brush entities a trace can meet, where each stands now on the client.</summary>
/// <remarks>
/// Any that is solid, whatever its class: a door, a solid `func_brush`, a train, a breakable (B1068). It is on `PARTITION_CLIENT_SOLID_EDICTS`
/// while it is not dormant and <see cref="SceneCollision.IsMet"/>; `StandardFilterRules` (`util_shared.cpp:241-275`) passes it, `SOLID_BSP` or
/// `SOLID_VPHYSICS`, which nearly all of them are. Then `CTraceFilterSimple::ShouldHitEntity` (`:288-314`) asks two more:
/// <code>
/// ShouldCollide               C_FuncRespawnRoomVisualizer and C_FuncForceField stop player movement alone
///                                                       c_func_respawnroom.cpp:69-97, c_func_forcefield.cpp:45-75
/// GameRules()->ShouldCollide  the groups BulletSolids.Passes                    gamerules.cpp:676
/// </code>
/// `CM_TransformedBoxTrace` walks the model from its own head node, the ray moved into its frame by `GetAbsOrigin()` and
/// `GetAbsAngles()`: interpolated, and a brush hung from a train where the train carries it. Player movement asks other
/// questions of the same brushes (<see cref="Prediction.MovementWorld"/>). *Not carried*: one hung from an attachment stands in its parent's own
/// frame (<see cref="ClientEntity.AbsOrigin"/>), and one of `COLLISION_GROUP_DEBRIS`, which only a mask with `CONTENTS_DEBRIS` meets (no demo counted
/// had one).
/// ponytail: the engine walks the brushes for a line, and for a box too unless it is `SOLID_VPHYSICS`, whose box it sweeps against the hull compiled
/// from them (`ClipRayToCollideable`, engine.dll `0x180191b00`, October 2026); here a box walks the brushes of both.
/// </remarks>
public sealed class SolidBrushEntities
{
    private readonly List<SolidBrush> _all;
    private readonly List<SolidBrush> _standing;

    private SolidBrushEntities(List<SolidBrush> all, List<SolidBrush> standing)
    {
        _all = all;
        _standing = standing;
    }

    /// <summary>None, for no map or no host.</summary>
    public static SolidBrushEntities None { get; } = new([], []);

    /// <summary>
    /// The solid ones, in entity order: what stops a shot, a swing, a particle, a decal's ray and the camera. One that is not solid
    /// still carries its decals (<see cref="Of"/>).
    /// </summary>
    public IReadOnlyList<SolidBrush> Standing => _standing;

    /// <summary>Those of them a trace of `COLLISION_GROUP_DEBRIS` meets: a flame's, a shell's, the Dragon's Fury's fireball's, the taunt camera's own.</summary>
    public IReadOnlyList<SolidBrush> MetByDebris => _standing.FindAll(static brush => BulletSolids.MetByDebris(brush.CollisionGroup));

    /// <summary>Every brush entity as the client's entities stand now.</summary>
    /// <param name="entities">The client's entities.</param>
    /// <param name="models">The map's models, by index.</param>
    /// <returns>The brush entities.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SolidBrushEntities From(ClientEntityList entities, IReadOnlyList<BspModel> models)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(models);

        List<SolidBrush> all = [];
        List<SolidBrush> standing = [];
        foreach (ClientEntity entity in entities.All)
        {
            if (Placed(entity, models) is { } brush)
            {
                all.Add(brush);

                if (Stops(entity))
                {
                    standing.Add(brush);
                }
            }
        }

        standing.Sort(static (left, right) => left.Entity.CompareTo(right.Entity));
        return new SolidBrushEntities(all, standing);
    }

    private static bool Stops(ClientEntity entity) =>
        !entity.IsDormant && entity.Collision is { IsMet: true } collision && !BulletSolids.Passes(collision.CollisionGroup) &&
        entity.ClassName is not ("CFuncRespawnRoomVisualizer" or "CFuncForceField");

    /// <summary>An entity of a brush model where it stands, solid or not; null for any other model.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="models">The map's models, by index.</param>
    /// <returns>It.</returns>
    internal static SolidBrush? Placed(ClientEntity entity, IReadOnlyList<BspModel> models)
    {
        if (HeadNode(entity.ModelPath, models) is not { } head)
        {
            return null;
        }

        (float x, float y, float z) = entity.AbsOrigin;
        (float pitch, float yaw, float roll) = entity.AbsAngles;
        return new SolidBrush(head, new Vector3(x, y, z), entity.Index, new Vector3(pitch, yaw, roll))
        {
            RenderMode = entity.RenderMode,
            CollisionGroup = entity.Collision?.CollisionGroup ?? 0,

            // And one whose blend is nothing is skipped (`clientleafsystem.cpp:1630`), which `kRenderNormal`'s never is
            // (`ComputeFxBlend`). *Not carried:* a blend that `m_nRenderFX` or a fade distance takes to nothing.
            Drawn = !entity.IsDormant && entity.ShouldDraw && (entity.RenderMode == RenderModes.Normal || entity.RenderAlpha != 0),
        };
    }

    /// <summary>A brush model's head node from its `*N` path, or null for any other path.</summary>
    private static int? HeadNode(string? path, IReadOnlyList<BspModel> models) =>
        path is { Length: > 1 } && path[0] == '*' &&
        int.TryParse(path.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) &&
        model > 0 && model < models.Count
            ? models[model].HeadNode
            : null;

    /// <summary>One brush entity where it stands, solid or not; null when it is not there.</summary>
    /// <param name="entity">The entity index.</param>
    /// <returns>The brush.</returns>
    public SolidBrush? Of(int entity)
    {
        foreach (SolidBrush brush in _all)
        {
            if (brush.Entity == entity)
            {
                return brush;
            }
        }

        return null;
    }
}
