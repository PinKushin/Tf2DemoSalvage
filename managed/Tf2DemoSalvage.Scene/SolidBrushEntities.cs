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
public readonly record struct SolidBrush(int HeadNode, Vector3 Origin, int Entity = -1, Vector3 Angles = default);

/// <summary>The brush entities a bullet can stop on, where each stands at a tick.</summary>
/// <remarks>
/// **Only `CBaseDoor`**, of the brush classes a TF2 demo networks: `C_FuncRespawnRoomVisualizer::ShouldCollide` refuses every
/// group but player movement (`c_func_respawnroom.cpp:69`, `func_respawnroom.cpp:494`), and `func_dust` is not solid. A door is
/// `SOLID_BSP`, so `CTraceFilterSimple` passes it and `CM_TransformedBoxTrace` walks its model from its own head node, the ray
/// moved into the model's frame by its origin (`cp_process`'s `*125` spans ±4 × ±80 × ±72 about its origin). *Not carried:*
/// a rotated brush entity's angles — a `func_door` slides and does not turn.
/// </remarks>
public sealed class SolidBrushEntities
{
    internal const string DoorClass = "CBaseDoor";

    private readonly (ScenePropTrack Track, int HeadNode)[] _brushes;

    private SolidBrushEntities((ScenePropTrack, int)[] brushes) => _brushes = brushes;

    /// <summary>None, for a demo with no timeline.</summary>
    public static SolidBrushEntities None { get; } = new([]);

    /// <summary>How many brush entities a trace can meet over the demo.</summary>
    public int Count => _brushes.Length;

    /// <summary>The demo's doors, with their models' head nodes.</summary>
    /// <param name="props">Every prop track the timeline holds.</param>
    /// <param name="models">The map's models, by index.</param>
    /// <returns>The brush entities.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SolidBrushEntities From(IReadOnlyList<ScenePropTrack> props, IReadOnlyList<BspModel> models)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(models);

        List<(ScenePropTrack, int)> brushes = [];

        foreach (ScenePropTrack track in props)
        {
            if (string.Equals(track.ClassName, DoorClass, StringComparison.Ordinal) && HeadNode(track.ModelPath, models) is { } head)
            {
                brushes.Add((track, head));
            }
        }

        return new SolidBrushEntities([.. brushes]);
    }

    /// <summary>
    /// The doors as the client's entities stand now — what `FireBullet`'s trace meets as a shot fires (D283 group G): each
    /// at its networked origin.
    /// </summary>
    /// <param name="entities">The client's entities.</param>
    /// <param name="modelOf">An entity's model path, as the client resolved its `m_nModelIndex`.</param>
    /// <param name="models">The map's models, by index.</param>
    /// <returns>The doors standing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SolidBrush> Standing(
        EntityStateTable entities, Func<int, string?> modelOf, IReadOnlyList<BspModel> models)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(modelOf);
        ArgumentNullException.ThrowIfNull(models);

        List<SolidBrush> standing = [];
        foreach (EntityState door in entities.OfClass(DoorClass))
        {
            if (modelOf(door.EntityIndex) is { } path && HeadNode(path, models) is { } head && door.Origin() is { } at)
            {
                standing.Add(new SolidBrush(head, new Vector3(at.X, at.Y, at.Z), door.EntityIndex));
            }
        }

        return standing;
    }

    /// <summary>A brush model's head node from its `*N` path, or null for any other path.</summary>
    private static int? HeadNode(string path, IReadOnlyList<BspModel> models) =>
        path.Length > 1 && path[0] == '*' &&
        int.TryParse(path.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) &&
        model > 0 && model < models.Count
            ? models[model].HeadNode
            : null;

    /// <summary>Where each brush entity stands at a tick, as the demo last stated it.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The ones alive then.</returns>
    public IReadOnlyList<SolidBrush> At(int tick)
    {
        List<SolidBrush> standing = [];

        foreach ((ScenePropTrack track, int headNode) in _brushes)
        {
            if (track.Alive(tick) && track.AtKeyframe(tick) is { } pose)
            {
                standing.Add(new SolidBrush(headNode, new Vector3(pose.X, pose.Y, pose.Z), track.EntityIndex));
            }
        }

        return standing;
    }

    /// <summary>One brush entity where it stands at a tick, or null when it is not there then.</summary>
    /// <param name="entity">The entity index.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The brush.</returns>
    public SolidBrush? Of(int entity, int tick)
    {
        foreach ((ScenePropTrack track, int headNode) in _brushes)
        {
            if (track.EntityIndex == entity && track.Alive(tick) && track.AtKeyframe(tick) is { } pose)
            {
                return new SolidBrush(headNode, new Vector3(pose.X, pose.Y, pose.Z), entity);
            }
        }

        return null;
    }
}
