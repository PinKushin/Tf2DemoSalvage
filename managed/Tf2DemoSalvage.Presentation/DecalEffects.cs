using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the decals of one frame are drawn on.</summary>
/// <param name="Faces">The map as the decal walk sees it.</param>
/// <param name="Assets">The map's loaded materials and lightmap atlas.</param>
/// <param name="Doors">The doors as the drawn host's entities stand.</param>
public sealed record DecalMap(DecalWorld Faces, DecalAssets Assets, SolidBrushEntities Doors);

/// <summary>The device's copy of the world's decals (B415): the drawn host's pool as a mesh, uploaded when it changed.</summary>
/// <remarks>
/// **It places nothing** (D283 group G): which decals exist is the host's client's (<see cref="ClientDecals"/>), placed as
/// each event fires, so a seek draws the playthrough's (D270). A model's decals ride its instance
/// (<see cref="ModelInstance.Decals"/>). `r_decals` and `r_maxmodeldecal` are read there too.
/// </remarks>
/// <param name="render">The render log.</param>
public sealed class DecalEffects(ILogger render)
{
    /// <summary>The pool last uploaded and how it stood: a seek draws another host's, whose version says nothing of this one's.</summary>
    private WorldDecals? _uploaded;

    private int _version;

    /// <summary>The summed origins of the doors carrying decals when the mesh was last built.</summary>
    private int _doorsAt;

    private readonly List<PlacedDecal> _placed = [];
    private readonly List<WorldVertex> _vertices = [];
    private readonly List<WorldBatch> _batches = [];

    /// <summary>The decal runs on brush entities, drawn after them; reused.</summary>
    private readonly List<WorldBatch> _entityBatches = [];

    /// <summary>Whether the terrain decals' first count has been logged.</summary>
    private bool _reportedTerrain;

    /// <summary>Whether the model decals' first count and refusals have been logged.</summary>
    private bool _reportedModels;

    /// <summary>Forgets what was uploaded for the map that is going; the device's copy goes with its world.</summary>
    public void ClearMap()
    {
        _uploaded = null;
        _placed.Clear();
        _reportedTerrain = false;
        _reportedModels = false;
    }

    /// <summary>Uploads the drawn host's world decals when they, or a door one rides, moved.</summary>
    /// <param name="decals">The drawn host's, or null with no host.</param>
    /// <param name="map">The map, or null when it would not load.</param>
    /// <param name="device">The device that draws them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is null.</exception>
    public void Step(ClientDecals? decals, DecalMap? map, IDecalUpload device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (map is null)
        {
            return;
        }

        if (decals?.World is not { } pool)
        {
            // Back before the first: what another host's pool left on the device goes.
            if (_uploaded is not null)
            {
                _uploaded = null;
                _placed.Clear();
                device.UploadShotDecals([], [], []);
            }

            return;
        }

        ReportModels(decals);

        // **A decal on a door rides it** (`R_DecalShoot` into the brush model), so a door that moved rebuilds the mesh too.
        if (ReferenceEquals(pool, _uploaded) && pool.Version == _version && DoorsAt(map.Doors) == _doorsAt)
        {
            return;
        }

        _uploaded = pool;
        _version = pool.Version;
        pool.Placed(_placed);

        // A face's decals are drawn with it, and no pass draws one of `SURF_NODRAW`: a spray lands on it all the same.
        _placed.RemoveAll(placed =>
            placed.Face >= 0 && placed.Face < map.Faces.Faces.Count && map.Faces.Faces[placed.Face] is { } face &&
            (face.Flags & SurfaceProperties.NoDraw) != 0);
        _doorsAt = DoorsAt(map.Doors);
        ReportTerrain(map.Faces);

        DecalMesh.Build(
            _placed,
            material => material.Draws is { } drawn && map.Assets.DecalMaterials.TryGetValue(drawn, out int index) ? index : -1,
            index => index < map.Assets.Shaders.Count && VmtMaterial.IsDecalModulateShader(map.Assets.Shaders[index]),
            map.Assets.Lightmaps,
            _vertices,
            _batches,
            entity => map.Doors.Of(entity) is { Drawn: true } door ? door.Origin : null,
            _entityBatches);

        device.UploadShotDecals(_vertices, _batches, _entityBatches);
    }

    /// <summary>
    /// Where each drawn door a decal of the mesh rides stands, as one number. **Of each door by itself**: their origins summed said
    /// nothing moved when a pair slid apart, one as far as the other.
    /// </summary>
    private int DoorsAt(SolidBrushEntities doors)
    {
        HashCode at = default;

        foreach (PlacedDecal placed in _placed)
        {
            if (placed.Entity >= 0 && doors.Of(placed.Entity) is { Drawn: true } door)
            {
                at.Add((door.Entity, door.Origin));
            }
        }

        return at.ToHashCode();
    }

    /// <summary>Once a map: how many models hold decals, and why hits placed none — the control that a missing one was refused.</summary>
    private void ReportModels(ClientDecals decals)
    {
        if (_reportedModels || decals.Refusals.Count + decals.Models.Count == 0)
        {
            return;
        }

        _reportedModels = true;

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        render.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"model decals: {decals.Models.Models.Count(ModelDecals.IsStaticPropKey)} props and {decals.Models.Models.Count(static key => key >= 0)} entities hold {decals.Models.Count}; refused ") +
            string.Join("; ", decals.Refusals.Select(static pair => $"{pair.Value} {pair.Key}")));
    }

    /// <summary>Once a map: what the displacement path placed (B415), the first of it with its face's plane.</summary>
    private void ReportTerrain(DecalWorld world)
    {
        if (_reportedTerrain ||
            _placed.FindIndex(placed =>
                placed.Face >= 0 && placed.Face < world.Faces.Count && world.Faces[placed.Face] is { Displacement: true }) is not (>= 0 and int at))
        {
            return;
        }

        _reportedTerrain = true;
        PlacedDecal first = _placed[at];
        Vector3 corner = first.Polygon[0].Position;
        Vector3 plane = world.Faces[first.Face]?.PlaneNormal ?? Vector3.Zero;

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        render.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"terrain decals over {world.Displacements.Count} displacements; the first, {first.Material.Name}, at ({corner.X:0.00} {corner.Y:0.00} {corner.Z:0.00}) on a face whose plane is ({plane.X:0.00} {plane.Y:0.00} {plane.Z:0.00})"));
    }
}
