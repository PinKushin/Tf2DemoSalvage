using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>A displacement as an overlay is laid on it (<see cref="BspTerrain.ReadPatch"/>).</summary>
/// <param name="Grid">Each vertex as drawn, with its place in the face's lightmap.</param>
/// <param name="Flat">Where the same vertex stands on the flat face, before it is displaced.</param>
/// <param name="Normals">Each vertex's normal, <see cref="DisplacementMesh.NormalsOf"/>.</param>
/// <param name="Indices">The tesselation, three a triangle.</param>
public sealed record DisplacementPatch(
    IReadOnlyList<SurfaceVertex> Grid,
    IReadOnlyList<Vector3> Flat,
    IReadOnlyList<Vector3> Normals,
    IReadOnlyList<int> Indices);
