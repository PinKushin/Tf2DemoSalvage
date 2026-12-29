using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>A displacement as an overlay is laid on it (<see cref="BspTerrain.ReadPatch"/>).</summary>
/// <param name="Grid">Each vertex as drawn, with its place in the face's lightmap.</param>
/// <param name="Flat">Where the same vertex stands on the flat face, before it is displaced.</param>
/// <param name="Mesh">The mesh its decals have, whose triangles go round anticlockwise as seen from the front.</param>
public sealed record DisplacementPatch(IReadOnlyList<SurfaceVertex> Grid, IReadOnlyList<Vector3> Flat, DisplacementMesh Mesh);
