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
}

/// <summary>The brush entities a trace can meet, where each stands now on the client.</summary>
/// <remarks>
/// **Only `CBaseDoor`**, which is not all TF2 has: a solid `func_brush`, train or breakable stops its traces and none here (B1068).
/// Rightly left out: `C_FuncRespawnRoomVisualizer::ShouldCollide` refuses every
/// group but player movement (`c_func_respawnroom.cpp:69`, `func_respawnroom.cpp:494`), and `func_dust` is not solid. A door is
/// `SOLID_BSP`, so `CTraceFilterSimple` passes it and `CM_TransformedBoxTrace` walks its model from its own head node, the ray
/// moved into the model's frame by its origin (`cp_process`'s `*125` spans ±4 × ±80 × ±72 about its origin). *Not carried:*
/// a rotated brush entity's angles — a `func_door` slides and does not turn.
///
/// **Read off the client's entities as they stand** (D283 group G): a trace meets the door where the client has it at that
/// moment.
/// </remarks>
public sealed class SolidBrushEntities
{
    internal const string DoorClass = "CBaseDoor";

    private readonly IReadOnlyList<SolidBrush> _standing;

    private SolidBrushEntities(IReadOnlyList<SolidBrush> standing) => _standing = standing;

    /// <summary>None, for no map or no host.</summary>
    public static SolidBrushEntities None { get; } = new([]);

    /// <summary>The brush entities standing.</summary>
    public IReadOnlyList<SolidBrush> Standing => _standing;

    /// <summary>
    /// The doors as the client's entities stand now — what `FireBullet`'s trace and the movement trace meet: each at its
    /// networked origin.
    /// </summary>
    /// <param name="entities">The client's entities.</param>
    /// <param name="modelOf">An entity's model path, as the client resolved its `m_nModelIndex`.</param>
    /// <param name="models">The map's models, by index.</param>
    /// <returns>The doors standing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SolidBrushEntities From(
        EntityStateTable entities, Func<int, string?> modelOf, IReadOnlyList<BspModel> models)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(modelOf);
        ArgumentNullException.ThrowIfNull(models);

        // Made for every trace step of every frame, so to size: growing it made twice the garbage.
        ClassMembers held = entities.OfClass(DoorClass);
        List<SolidBrush> standing = new(held.Count());
        foreach (EntityState door in held)
        {
            if (modelOf(door.EntityIndex) is { } path && HeadNode(path, models) is { } head && door.Origin() is { } at)
            {
                int mode = door.RenderMode() ?? RenderModes.Normal;

                standing.Add(new SolidBrush(head, new Vector3(at.X, at.Y, at.Z), door.EntityIndex)
                {
                    RenderMode = mode,

                    // And one whose blend is nothing is skipped (`clientleafsystem.cpp:1630`), which `kRenderNormal`'s never is
                    // (`ComputeFxBlend`). *Not carried:* a blend that `m_nRenderFX` or a fade distance takes to nothing.
                    Drawn = door.IsDrawn && mode != RenderModes.None && (mode == RenderModes.Normal || door.RenderAlpha() != 0),
                });
            }
        }

        return new SolidBrushEntities(standing);
    }

    /// <summary>A brush model's head node from its `*N` path, or null for any other path.</summary>
    internal static int? HeadNode(string path, IReadOnlyList<BspModel> models) =>
        path.Length > 1 && path[0] == '*' &&
        int.TryParse(path.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) &&
        model > 0 && model < models.Count
            ? models[model].HeadNode
            : null;

    /// <summary>One brush entity where it stands, or null when it is not there.</summary>
    /// <param name="entity">The entity index.</param>
    /// <returns>The brush.</returns>
    public SolidBrush? Of(int entity)
    {
        foreach (SolidBrush brush in _standing)
        {
            if (brush.Entity == entity)
            {
                return brush;
            }
        }

        return null;
    }
}
