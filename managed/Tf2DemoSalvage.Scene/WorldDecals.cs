using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A decal material as the engine sizes and maps it.</summary>
/// <param name="Name">The material's path, such as <c>decals/concrete/shot1_subrect</c>.</param>
/// <param name="Width">`GetMappingWidth()`: a Subrect's <c>$Size</c>, or the base texture's width.</param>
/// <param name="Height">`GetMappingHeight()`.</param>
/// <param name="DecalScale">`$decalScale`, or 1 when the material declares none.</param>
/// <param name="Paged">`InMaterialPage()`: a Subrect, whose 0..1 coordinates are remapped into its atlas.</param>
/// <param name="PageOffset">`GetMaterialOffset()`, where the window starts in the atlas.</param>
/// <param name="PageScale">`GetMaterialScale()`, how much of the atlas it spans.</param>
/// <param name="Draws">The material actually drawn: a Subrect's atlas (<c>$Material</c>), else the decal's own.</param>
public readonly record struct DecalMaterial(
    string Name,
    int Width,
    int Height,
    float DecalScale,
    bool Paged = false,
    (float U, float V) PageOffset = default,
    (float U, float V) PageScale = default,
    string? Draws = null)
{
    /// <summary>
    /// `$modelmaterial`, which `CStudioRenderContext::AddDecal` swaps in when the decal lands on a model; null for none,
    /// when the decal's own material draws there too.
    /// </summary>
    public string? ModelMaterial { get; init; }

    /// <summary>Whether the material declares `$decalFadeDuration` — `CModelRender::AddDecal` puts no such decal on a model.</summary>
    public bool Fades { get; init; }
}

/// <summary>One corner of a drawn decal.</summary>
/// <param name="Position">In world space, already pushed off the face.</param>
/// <param name="U">Texture coordinate, remapped into the page for a Subrect.</param>
/// <param name="V">Texture coordinate down.</param>
/// <param name="LightU">The face's own lightmap coordinate at this point.</param>
/// <param name="LightV">Lightmap coordinate down.</param>
public readonly record struct DecalVertex(Vector3 Position, float U, float V, float LightU, float LightV);

/// <summary>One decal as it sits on one face: the face's polygon clipped to the decal's square.</summary>
/// <param name="Slot">Its slot in the engine's decal pool.</param>
/// <param name="Face">The face it lies on, by face index.</param>
/// <param name="Material">What it draws.</param>
/// <param name="Polygon">The clipped polygon, convex, in the face's winding.</param>
public sealed record PlacedDecal(int Slot, int Face, DecalMaterial Material, IReadOnlyList<DecalVertex> Polygon)
{
    /// <summary>The brush entity it rides, −1 for the world; its polygon is then in that model's frame, drawn at its origin.</summary>
    public int Entity { get; init; } = -1;
}

/// <summary>A face as the decal system sees it.</summary>
/// <param name="Index">Its index in the faces lump.</param>
/// <param name="Vertices">Its corners, in winding order.</param>
/// <param name="PlaneNormal">The plane's normal, unflipped for the face's side.</param>
/// <param name="PlaneDistance">The plane's distance.</param>
/// <param name="TextureS">`textureVecsTexelsPerWorldUnits[0]`.</param>
/// <param name="TextureT">`textureVecsTexelsPerWorldUnits[1]`.</param>
/// <param name="Mins">`CalcSurfaceExtents`' texture mins, truncated.</param>
/// <param name="Extents">Its extents: ceil(max) − mins.</param>
/// <param name="OnNode">`SURFDRAW_NODE`: the face lies on a node's plane and the leaf pass skips it.</param>
/// <param name="Displacement">`SURFDRAW_HAS_DISP`: displacements take their own path, which is not built.</param>
/// <param name="RefusesDecals">The flag both passes test with <c>0x4000</c> — see <see cref="WorldDecals"/>.</param>
/// <param name="Lighting">How to light a point on it.</param>
/// <param name="Flags">Its texinfo's <c>SURF_*</c> flags, which `R_LightVec`'s walk reads as the face's draw flags.</param>
/// <param name="Texdata">Its texture table index; −1 when unknown.</param>
public sealed record DecalFace(
    int Index,
    IReadOnlyList<Vector3> Vertices,
    Vector3 PlaneNormal,
    float PlaneDistance,
    Vector4 TextureS,
    Vector4 TextureT,
    (int S, int T) Mins,
    (int S, int T) Extents,
    bool OnNode,
    bool Displacement,
    bool RefusesDecals,
    LuxelMapping Lighting,
    SurfaceProperties Flags = SurfaceProperties.None,
    int Texdata = -1)
{
    /// <summary>`CalcSurfaceExtents` (`engine.dll` `0x1800fcf80`): per axis, mins = (int)min, extent = ceil(max) − mins.</summary>
    /// <param name="vertices">The corners.</param>
    /// <param name="s">The S texture row.</param>
    /// <param name="t">The T texture row.</param>
    /// <returns>The mins and extents.</returns>
    /// <remarks>
    /// **Truncation toward zero, not floor**, as the binary does it: `(int)fVar12`. The maximum is rounded to nearest
    /// and then raised by one when that fell short of it, which is a ceiling.
    /// </remarks>
    public static ((int S, int T) Mins, (int S, int T) Extents) ExtentsOf(
        IReadOnlyList<Vector3> vertices, Vector4 s, Vector4 t)
    {
        ArgumentNullException.ThrowIfNull(vertices);

        float lowS = 999999f;
        float highS = -99999f;
        float lowT = 999999f;
        float highT = -99999f;

        foreach (Vector3 v in vertices)
        {
            float a = (s.X * v.X) + (s.Y * v.Y) + (s.Z * v.Z) + s.W;
            float b = (t.X * v.X) + (t.Y * v.Y) + (t.Z * v.Z) + t.W;

            lowS = MathF.Min(lowS, a);
            highS = MathF.Max(highS, a);
            lowT = MathF.Min(lowT, b);
            highT = MathF.Max(highT, b);
        }

        return (((int)lowS, (int)lowT), (Ceiling(highS) - (int)lowS, Ceiling(highT) - (int)lowT));

        static int Ceiling(float value)
        {
            int rounded = (int)MathF.Round(value, MidpointRounding.ToEven);

            return rounded < value ? rounded + 1 : rounded;
        }
    }
}

/// <summary>One corner of a displacement's drawn triangles.</summary>
/// <param name="Position">In world space.</param>
/// <param name="LightU">Its lightmap coordinate across its parent face, 0 to 1.</param>
/// <param name="LightV">Down.</param>
public readonly record struct DisplacementCorner(Vector3 Position, float LightU, float LightV);

/// <summary>A displacement as the decal system sees it: its parent face, its bounds, and the triangles it draws.</summary>
/// <param name="Face">Its parent face's index.</param>
/// <param name="Mins">Its bounding box's low corner.</param>
/// <param name="Maxs">Its high corner.</param>
/// <param name="Triangles">Its drawn triangles, three corners each, as the world renderer draws them.</param>
public sealed record DecalDisplacement(int Face, Vector3 Mins, Vector3 Maxs, IReadOnlyList<DisplacementCorner> Triangles)
{
    /// <summary>Each of its luxels' world positions, row by row, as `0x1800c0600` rebuilds them for a dlight (B425).</summary>
    public IReadOnlyList<Vector3> Luxels { get; init; } = [];

    /// <summary>Its grid, vertex normals and quadtree runs, which a shadow's decal is built from (B702); null for none.</summary>
    public DisplacementMesh? Mesh { get; init; }
}

/// <summary>A displacement as a ray sees it: its parent face and its collision tree (B415).</summary>
/// <param name="Face">Its parent face's index.</param>
/// <param name="Tree">`CDispCollTree`.</param>
/// <param name="NoRay">`SURF_NORAY_COLL`: `AABBTree_Ray` refuses every ray.</param>
public sealed record RayDisplacement(int Face, DisplacementCollisionTree Tree, bool NoRay);

/// <summary>A BSP node as the decal walk sees it.</summary>
/// <param name="Front">Child 0; negative is a leaf, <c>-(leaf + 1)</c>.</param>
/// <param name="Back">Child 1.</param>
/// <param name="Normal">The splitting plane's normal.</param>
/// <param name="Distance">Its distance.</param>
/// <param name="FirstFace">The first face lying on the plane.</param>
/// <param name="FaceCount">How many.</param>
/// <param name="Mins">`dnode_t::mins`: the low corner of its box, which a brush model's dlight test reads at its head node (B425).</param>
/// <param name="Maxs">`dnode_t::maxs`.</param>
public readonly record struct DecalNode(
    int Front, int Back, Vector3 Normal, float Distance, int FirstFace, int FaceCount, Vector3 Mins = default, Vector3 Maxs = default);

/// <summary>The world as the decal system walks it: nodes, each leaf's faces, and the faces.</summary>
/// <param name="Nodes">Every node, the root first.</param>
/// <param name="LeafFaces">Each leaf's face indices, as LEAFFACES lists them.</param>
/// <param name="Faces">Faces by index; null where a face has nothing to decal.</param>
[SharedByCopies]
public sealed record DecalWorld(
    IReadOnlyList<DecalNode> Nodes,
    IReadOnlyList<IReadOnlyList<int>> LeafFaces,
    IReadOnlyList<DecalFace?> Faces)
{
    /// <summary>A world with nothing in it, for a map whose tree would not read.</summary>
    public static readonly DecalWorld Empty = new([], [], []);

    /// <summary>The world's displacements, which take their own path (`SURFDRAW_HAS_DISP`).</summary>
    public IReadOnlyList<DecalDisplacement> Displacements { get; init; } = [];

    /// <summary>The world's displacements' collision trees, by displacement order.</summary>
    public IReadOnlyList<RayDisplacement> RayDisplacements { get; init; } = [];

    /// <summary>Each leaf's displacements, as indices into <see cref="RayDisplacements"/> — the leaf's `dispListStart`.</summary>
    /// <remarks>
    /// **Interpolated:** the engine builds these at load and the builder was not found; here each displacement's box is
    /// pushed down the tree, in displacement order. The order only matters to a ray that meets two displacements.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<int>> LeafDisplacements { get; init; } = [];

    /// <summary>The decal system's view of a map, built once at load.</summary>
    /// <param name="tree">The BSP tree.</param>
    /// <param name="leafFaces">The LEAFFACES lump.</param>
    /// <param name="surfaces">The world's faces.</param>
    /// <param name="terrain">The map's displacements, whose drawn triangles their decals are cut from; null for none.</param>
    /// <returns>The world.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **A node the reader cannot resolve becomes one leading to leaf 0 both ways with no faces**, so a malformed tree
    /// loses decals under that node rather than the walk throwing.
    /// </remarks>
    public static DecalWorld From(
        BspLeafTree tree, BspLeafFaces leafFaces, IReadOnlyList<BspSurface> surfaces, BspTerrain? terrain = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(leafFaces);
        ArgumentNullException.ThrowIfNull(surfaces);

        DecalNode[] nodes = new DecalNode[tree.NodeCount];

        for (int index = 0; index < nodes.Length; index++)
        {
            nodes[index] = tree.Node(index) is { } node
                ? new DecalNode(
                    node.Front,
                    node.Back,
                    new Vector3(node.NormalX, node.NormalY, node.NormalZ),
                    node.Distance,
                    node.FirstFace,
                    node.FaceCount,
                    new Vector3(node.Min.X, node.Min.Y, node.Min.Z),
                    new Vector3(node.Max.X, node.Max.Y, node.Max.Z))
                : new DecalNode(-1, -1, Vector3.UnitZ, 0f, 0, 0);
        }

        int[][] leaves = new int[tree.LeafCount][];

        for (int leaf = 0; leaf < leaves.Length; leaf++)
        {
            (int first, int count) = tree.LeafFaces(leaf);

            leaves[leaf] = new int[count];

            for (int step = 0; step < count; step++)
            {
                leaves[leaf][step] = leafFaces.Face(first + step);
            }
        }

        int highest = -1;

        foreach (BspSurface surface in surfaces)
        {
            highest = Math.Max(highest, surface.FaceIndex);
        }

        DecalFace?[] faces = new DecalFace?[highest + 1];

        foreach (BspSurface surface in surfaces)
        {
            Vector3[] corners = new Vector3[surface.Vertices.Count];

            for (int corner = 0; corner < corners.Length; corner++)
            {
                SurfaceVertex vertex = surface.Vertices[corner];

                corners[corner] = new Vector3(vertex.X, vertex.Y, vertex.Z);
            }

            Vector4 s = new(surface.TextureS.X, surface.TextureS.Y, surface.TextureS.Z, surface.TextureS.Offset);
            Vector4 t = new(surface.TextureT.X, surface.TextureT.Y, surface.TextureT.Z, surface.TextureT.Offset);
            ((int, int) mins, (int, int) extents) = DecalFace.ExtentsOf(corners, s, t);

            faces[surface.FaceIndex] = new DecalFace(
                surface.FaceIndex,
                corners,
                new Vector3(surface.PlaneNormal.X, surface.PlaneNormal.Y, surface.PlaneNormal.Z),
                surface.PlaneDistance,
                s,
                t,
                mins,
                extents,
                surface.OnNode,
                surface.IsDisplacement,
                (surface.Flags & SurfaceProperties.NoDecals) != 0,
                surface.Lighting,
                surface.Flags,
                surface.MaterialIndex);
        }

        List<RayDisplacement> rays = RaysOf(surfaces, terrain);

        return new DecalWorld(nodes, leaves, faces)
        {
            Displacements = DisplacementsOf(surfaces, terrain),
            RayDisplacements = rays,
            LeafDisplacements = Link(nodes, leaves.Length, rays.ConvertAll(static ray => (ray.Tree.Mins, ray.Tree.Maxs))),
        };
    }

    /// <summary>Each displacement's collision tree, in the order its faces come.</summary>
    private static List<RayDisplacement> RaysOf(IReadOnlyList<BspSurface> surfaces, BspTerrain? terrain)
    {
        List<RayDisplacement> rays = [];

        foreach (BspSurface surface in surfaces)
        {
            if (terrain is not null && surface.IsDisplacement && terrain.ReadCollisionTree(surface) is { } read)
            {
                rays.Add(new RayDisplacement(surface.FaceIndex, read.Tree, read.NoRay));
            }
        }

        return rays;
    }

    /// <summary>Each leaf's displacements: every one whose box reaches it, in displacement order.</summary>
    /// <param name="nodes">The tree.</param>
    /// <param name="leafCount">How many leaves.</param>
    /// <param name="boxes">Each displacement's box, in order.</param>
    /// <returns>Each leaf's indices into <paramref name="boxes"/>.</returns>
    internal static List<int>[] Link(IReadOnlyList<DecalNode> nodes, int leafCount, IReadOnlyList<(Vector3 Mins, Vector3 Maxs)> boxes)
    {
        List<int>[] lists = new List<int>[leafCount];

        for (int leaf = 0; leaf < leafCount; leaf++)
        {
            lists[leaf] = [];
        }

        for (int index = 0; index < boxes.Count; index++)
        {
            if (nodes.Count > 0)
            {
                Down(0, boxes[index].Mins, boxes[index].Maxs, index);
            }
        }

        return lists;

        void Down(int node, Vector3 mins, Vector3 maxs, int index)
        {
            while (node >= 0)
            {
                if (node >= nodes.Count)
                {
                    return;
                }

                DecalNode plane = nodes[node];
                Vector3 centre = (mins + maxs) * 0.5f;
                float reach = Vector3.Dot(Vector3.Abs(plane.Normal), maxs - centre);
                float distance = Vector3.Dot(plane.Normal, centre) - plane.Distance;

                if (distance >= reach)
                {
                    node = plane.Front;
                }
                else if (distance <= -reach)
                {
                    node = plane.Back;
                }
                else
                {
                    Down(plane.Front, mins, maxs, index);
                    node = plane.Back;
                }
            }

            int leaf = -node - 1;

            if (leaf < lists.Length && (lists[leaf].Count == 0 || lists[leaf][^1] != index))
            {
                lists[leaf].Add(index);
            }
        }
    }

    /// <summary>Each displacement's drawn triangles — the same tessellation the world renderer draws — and its bounds.</summary>
    private static List<DecalDisplacement> DisplacementsOf(IReadOnlyList<BspSurface> surfaces, BspTerrain? terrain)
    {
        List<DecalDisplacement> displacements = [];

        if (terrain is null)
        {
            return displacements;
        }

        foreach (BspSurface surface in surfaces)
        {
            if (!surface.IsDisplacement)
            {
                continue;
            }

            IReadOnlyList<SurfaceVertex> drawn = terrain.ReadTriangles(surface);

            if (drawn.Count < 3)
            {
                continue;
            }

            DisplacementCorner[] corners = new DisplacementCorner[drawn.Count];
            Vector3 low = new(float.MaxValue);
            Vector3 high = new(float.MinValue);

            for (int index = 0; index < corners.Length; index++)
            {
                SurfaceVertex vertex = drawn[index];
                Vector3 at = new(vertex.X, vertex.Y, vertex.Z);

                corners[index] = new DisplacementCorner(at, vertex.LightU, vertex.LightV);
                low = Vector3.Min(low, at);
                high = Vector3.Max(high, at);
            }

            (float X, float Y, float Z)[] luxels = terrain.ReadLuxelPositions(surface);
            Vector3[] positions = new Vector3[luxels.Length];

            for (int index = 0; index < positions.Length; index++)
            {
                positions[index] = new Vector3(luxels[index].X, luxels[index].Y, luxels[index].Z);
            }

            displacements.Add(new DecalDisplacement(surface.FaceIndex, low, high, corners)
            {
                Luxels = positions,
                Mesh = terrain.ReadMesh(surface),
            });
        }

        return displacements;
    }
}

/// <summary>Decals on the world's brushes — the engine's own decal system, out of <c>engine.dll</c> (B415).</summary>
/// <remarks>
/// **Every world or brush decal source ends in one call**: `effects->DecalShoot( index, entity, model, origin,
/// angles, centre, 0, 0 )` — a `CTEWorldDecal`, a `CTEDecal` on the world, and a bullet's impact through
/// `C_BaseEntity::AddBrushModelDecal`. This is what that call does, read function by function in `engine.dll` (x64):
///
/// - **`R_DecalShoot`** (`0x180118730`): brush models only. The radius is half the larger of the material's mapping
///   width and height (integer halves), times `$decalScale`; the decal's world size is the mapping size times
///   `$decalScale`. The walk starts at the model's head node.
/// - **The node walk** (`0x180117d90`): a node whose plane is more than a radius away sends the walk down that
///   side only; otherwise both sides, and the node's own faces when its plane is within ±4 units (strict).
/// - **The leaf pass** (`0x1801175c0`): each leaf face not on a node, not refusing decals, not already decaled by
///   this shot, whose plane is within 4 units.
/// - **The face test** (`0x180118d70`): the decal's basis from the plane normal, projected through the face's
///   texture rows, rejected when it falls outside the face's texture extents.
/// - **`R_DecalCreate`** (`0x1801168b0`): an overlapping older decal may be removed first; then a pool slot —
///   `r_decals` caps the dynamic decals, the oldest going round a ring; then the face's polygon is clipped to the
///   decal's square, and a decal with nothing left is removed again.
/// - **The clip** (`0x1800bcb50`, `0x1800bd520`, `0x1800bcbd0`): u = S·v + 0.5 − dx and v = T·v + 0.5 − dy with
///   the basis scaled by `$decalScale` over the mapping size; clipped v &lt; 1, u &gt; 0, u &lt; 1, v &gt; 0, each
///   strict; each corner pushed 0.1 along the plane's normal; a paged material's coordinates remapped into its page.
///
/// **Not built, and filed in B415:** decal fade (`$decalFadeDuration`). **Interpolated:** that the <c>0x4000</c> face flag both passes test is the
/// BSP's <c>SURF_NODECALS</c>; the flag is set outside `Mod_LoadFaces`, and where was not found.
/// </remarks>
public sealed class WorldDecals
{
    /// <summary>`r_decal_overlap_count`'s default, "3".</summary>
    private const int OverlapCount = 3;

    /// <summary>`r_decal_overlap_area`'s default, "0.4".</summary>
    private const float OverlapArea = 0.4f;

    /// <summary>`r_decal_cover_count`'s default, "4".</summary>
    private const int CoverCount = 4;

    /// <summary>How close a face's plane must be to try it, either side: the walk's `4.0` and `-4.0`.</summary>
    private const float Reach = 4f;

    /// <summary>How far a decal is pushed off its face, along the plane's normal: `0.1`.</summary>
    private const float PushOff = 0.1f;

    /// <summary>`|n.z|` at or below this is a wall: `0.70710677`.</summary>
    private const float WallSlope = 0.70710677f;

    /// <summary>A covered decal is one this much hidden by a larger new one: `0.999`.</summary>
    private const float Covered = 0.999f;

    /// <summary>An overlap this large replaces the older decal whatever the count: `0.9`.</summary>
    private const float Replaces = 0.9f;

    /// <summary>`MAX_DECALS`: `max( 64, r_decals )` at level load.</summary>
    private const int MinimumPool = 64;

    private readonly DecalWorld _world;
    private readonly int _maximum;
    private readonly Decal?[] _slots;
    private readonly Dictionary<int, List<Decal>> _byFace = [];
    private int _dynamic;
    private int _last = -1;

    /// <summary>A decal system over one world.</summary>
    /// <param name="world">The world.</param>
    /// <param name="maximum">`r_decals`, 2048 by default; the pool is never smaller than 64.</param>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public WorldDecals(DecalWorld world, int maximum = 2048)
    {
        ArgumentNullException.ThrowIfNull(world);

        _world = world;
        _maximum = maximum;
        _slots = new Decal?[Math.Max(MinimumPool, maximum)];
    }

    /// <summary>Changes every time a decal is added or removed, so a renderer knows to rebuild.</summary>
    public int Version { get; private set; }

    /// <summary>How many decals are live.</summary>
    public int Count
    {
        get
        {
            int count = 0;

            foreach (Decal? decal in _slots)
            {
                count += decal is null ? 0 : 1;
            }

            return count;
        }
    }

    /// <summary>Every live decal, by slot.</summary>
    /// <param name="into">Cleared, then filled.</param>
    /// <exception cref="ArgumentNullException"><paramref name="into"/> is null.</exception>
    public void Placed(ICollection<PlacedDecal> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        into.Clear();

        foreach (Decal? decal in _slots)
        {
            if (decal is null)
            {
                continue;
            }

            if (decal.Fragments is { } fragments)
            {
                foreach (IReadOnlyList<DecalVertex> fragment in fragments)
                {
                    into.Add(new PlacedDecal(decal.Slot, decal.Face.Index, decal.Material, fragment));
                }
            }
            else
            {
                into.Add(new PlacedDecal(decal.Slot, decal.Face.Index, decal.Material, decal.Polygon) { Entity = decal.Entity });
            }
        }
    }

    /// <summary>`R_DecalShoot` on the world model, with no direction axis and no flags.</summary>
    /// <param name="material">The decal's material.</param>
    /// <param name="position">The decal's centre, in world space.</param>
    public void Shoot(DecalMaterial material, Vector3 position) => Shoot(material, position, 0, -1);

    /// <summary>`R_DecalShoot` on a brush model: the walk from its own head node, the position in its own frame.</summary>
    /// <param name="material">The decal's material.</param>
    /// <param name="position">The decal's centre, in the model's frame — the world position less the entity's origin.</param>
    /// <param name="headNode">The model's head node; 0 for the world.</param>
    /// <param name="entity">The entity the decal rides; −1 for the world.</param>
    /// <remarks>
    /// `R_DecalShoot( textureIndex, entity, model, position, … )` transforms the position into the model's space and walks
    /// `model->nodes + headnode` (`R_DecalNode`); the decal then draws with the entity. A door's faces are in the faces lump,
    /// compiled about its origin, and no world leaf lists them.
    /// </remarks>
    /// <param name="permanent">
    /// The flag `0x1`, `FDECAL_PERMANENT` (`0x1801198b0` of 2026-12-23): neither an overlap nor the pool's ring pushes it out, and it is not of those `r_decals`
    /// counts, though it takes one of the pool's slots (B1263).
    /// </param>
    public void Shoot(DecalMaterial material, Vector3 position, int headNode, int entity, bool permanent = false) =>
        Shoot(material, position, headNode, entity, spray: null, permanent);

    /// <summary>
    /// `R_PlayerDecalShoot`, engine.dll `0x18011d320`: the player's other sprays go, wherever this one lands, and his new one is
    /// shot with the flag `0x1000`, which neither an overlap nor the pool's ring pushes out.
    /// </summary>
    /// <param name="material">His spray's material.</param>
    /// <param name="position">Its centre, as <see cref="Shoot(DecalMaterial, Vector3, int, int, bool)"/> takes it.</param>
    /// <param name="player">The player.</param>
    /// <param name="brush">
    /// The model it is shot into, its head node and entity (0 and −1 for the world); null for one no decal is shot into, which
    /// only takes the old ones away.
    /// </param>
    public void Spray(DecalMaterial material, Vector3 position, int player, (int HeadNode, int Entity)? brush)
    {
        foreach (Decal? decal in _slots)
        {
            if (decal is not null && decal.Spray == player)
            {
                Remove(decal);
            }
        }

        if (brush is { } model)
        {
            Shoot(material, position, model.HeadNode, model.Entity, player);
        }
    }

    private void Shoot(DecalMaterial material, Vector3 position, int headNode, int entity, int? spray, bool permanent = false)
    {
        if (_world.Nodes.Count == 0 || material.Width <= 0 || material.Height <= 0)
        {
            return;
        }

        float scale = material.DecalScale > 0f ? material.DecalScale : 1f;
        float radius = Math.Max(material.Width >> 1, material.Height >> 1);
        float inverse = 1f;

        if (material.DecalScale > 0f)
        {
            inverse = 1f / scale;
            radius *= scale;
        }

        Shot shot = new(material, position, radius, inverse, (int)(material.Width / inverse), (int)(material.Height / inverse))
        {
            Entity = entity,
            Spray = spray,
            IsPermanent = permanent,
        };

        Walk(headNode, shot);

        if (entity < 0)
        {
            OntoDisplacements(shot);
        }
    }

    /// <summary>
    /// `CDispInfo` holds this many decals, and the next evicts its oldest, a permanent one too: it does where more than `0x1f` are there before the new one is linked
    /// (its method 8, `0x1800c9590` of 2026-12-23; `0x1800c6c50` before). It was 31 here until B1263.
    /// </summary>
    private const int DecalsPerDisplacement = 32;

    /// <summary>A clipped displacement fragment keeps at most this many corners — `0x1800c2490`.</summary>
    private const int FragmentCorners = 6;

    /// <summary>
    /// The leaf pass's displacement half, `0x1801175c0`: each displacement whose bounds meet the decal's cube, once per
    /// shot, to the face test with its extent test off (`0x180118d70`, flag 1) and on to `R_DecalCreate`'s displacement path.
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the engine reaches a displacement only through a leaf the node walk visits; every displacement is
    /// tested here, and the bounds test and the per-triangle depth test decide which of them take the decal.
    /// </remarks>
    private void OntoDisplacements(Shot shot)
    {
        float r = shot.Radius;
        Vector3 at = shot.Position;

        foreach (DecalDisplacement displacement in _world.Displacements)
        {
            if (FaceAt(displacement.Face) is not { RefusesDecals: false } face || shot.Decaled.Contains(face.Index))
            {
                continue;
            }

            Vector3 low = displacement.Mins;
            Vector3 high = displacement.Maxs;

            if (at.X - r < high.X && low.X < at.X + r && at.Y - r < high.Y && low.Y < at.Y + r && at.Z - r < high.Z &&
                low.Z < at.Z + r)
            {
                (Vector3 s, Vector3 t) = Basis(face.PlaneNormal);

                CreateOnDisplacement(face, displacement, shot, s, t);
            }
        }
    }

    /// <summary>
    /// `R_DecalCreate` with its displacement flag, `0x1801168b0`: no polygon clip; the decal links to the displacement
    /// (`0x1800c6c50`), which holds 32 and drops its oldest, and the fragments are its triangles cut to the square.
    /// </summary>
    /// <remarks>A decal whose fragments come to nothing still holds its slot: only the brush path removes an empty one.</remarks>
    private void CreateOnDisplacement(DecalFace face, DecalDisplacement displacement, Shot shot, Vector3 s, Vector3 t)
    {
        if (Overlapping(face, shot, s, t) is { } older)
        {
            Remove(older);
        }

        int slot = Slot(shot.IsPermanent);
        Decal decal = Mapped(slot, face, shot, s, t);

        _slots[slot] = decal;
        _dynamic += decal.IsPermanent ? 0 : 1;

        if (!_byFace.TryGetValue(face.Index, out List<Decal>? onFace))
        {
            onFace = [];
            _byFace[face.Index] = onFace;
        }

        if (onFace.Count >= DecalsPerDisplacement)
        {
            Remove(onFace[0]);
        }

        decal.Fragments = Cut(displacement, decal, shot);
        onFace.Add(decal);
        shot.Decaled.Add(face.Index);
        Version++;
    }

    /// <summary>
    /// `0x1800c2490`, per triangle: its normal from two edges; refused unless the decal's centre stands less than the radius
    /// in front of it (one-sided); the corners mapped as a brush face's are, the lightmap coordinate carried along; clipped
    /// by `0x1800bcbd0`, at most six corners kept, each pushed 0.1 along the triangle's normal.
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the engine first marks the quads of the displacement's grid whose four corners' decal coordinates
    /// overlap the square (`0x1800c1400`), then cuts only those quads' triangles. Every triangle is cut here instead; the
    /// marking passes every triangle the clip would keep, so only its cost differs.
    /// </remarks>
    private static List<IReadOnlyList<DecalVertex>> Cut(DecalDisplacement displacement, Decal decal, Shot shot)
    {
        List<IReadOnlyList<DecalVertex>> fragments = [];
        IReadOnlyList<DisplacementCorner> corners = displacement.Triangles;

        for (int first = 0; first + 2 < corners.Count; first += 3)
        {
            DisplacementCorner a = corners[first];
            DisplacementCorner b = corners[first + 1];
            DisplacementCorner c = corners[first + 2];
            Vector3 cross = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);

            if (cross.LengthSquared() == 0f)
            {
                continue;
            }

            // Our triangles are wound the other way from Valve's; the normal is the side the parent face faces.
            Vector3 normal = Vector3.Normalize(cross);
            bool reversed = Vector3.Dot(normal, decal.Face.PlaneNormal) < 0f;

            if (reversed)
            {
                normal = -normal;
            }

            if (!(Vector3.Dot(shot.Position - a.Position, normal) < shot.Radius))
            {
                continue;
            }

            // **Clockwise seen from the normal's side, as a brush face's decal is**: a map's faces are wound so, the decal
            // pass culls back faces, and a fragment wound the other way is never drawn. Every one was, until B969.
            List<ClipCorner> polygon = reversed
                ? [Corner(a, decal), Corner(b, decal), Corner(c, decal)]
                : [Corner(a, decal), Corner(c, decal), Corner(b, decal)];

            polygon = ClipToSquare(polygon);

            if (polygon.Count == 0)
            {
                continue;
            }

            if (polygon.Count > FragmentCorners)
            {
                polygon.RemoveRange(FragmentCorners, polygon.Count - FragmentCorners);
            }

            List<DecalVertex> placed = new(polygon.Count);

            foreach (ClipCorner corner in polygon)
            {
                (float u, float v) = Paged(decal.Material, corner.U, corner.V);

                placed.Add(new DecalVertex(corner.P + (normal * PushOff), u, v, corner.LightU, corner.LightV));
            }

            fragments.Add(placed);
        }

        return fragments;
    }

    private static ClipCorner Corner(DisplacementCorner corner, Decal decal) =>
        new(
            corner.Position,
            Vector3.Dot(decal.S, corner.Position) + (0.5f - decal.Dx),
            Vector3.Dot(decal.T, corner.Position) + (0.5f - decal.Dy),
            corner.LightU,
            corner.LightV);

    private static (float U, float V) Paged(DecalMaterial material, float u, float v) =>
        material.Paged
            ? ((u * material.PageScale.U) + material.PageOffset.U, (v * material.PageScale.V) + material.PageOffset.V)
            : (u, v);

    /// <summary>The node walk, `0x180117d90`.</summary>
    private void Walk(int child, Shot shot)
    {
        while (true)
        {
            if (child < 0)
            {
                Leaf(-(child + 1), shot);
                return;
            }

            if (child >= _world.Nodes.Count)
            {
                return;
            }

            DecalNode node = _world.Nodes[child];
            float distance = Vector3.Dot(node.Normal, shot.Position) - node.Distance;

            if (distance > shot.Radius)
            {
                child = node.Front;
                continue;
            }

            if (-shot.Radius <= distance)
            {
                if (distance < Reach && distance > -Reach)
                {
                    for (int face = node.FirstFace; face < node.FirstFace + node.FaceCount; face++)
                    {
                        if (FaceAt(face) is { Displacement: false, RefusesDecals: false } onNode)
                        {
                            TryFace(onNode, shot);
                        }
                    }
                }

                Walk(node.Front, shot);
            }

            child = node.Back;
        }
    }

    /// <summary>The leaf pass, `0x1801175c0`.</summary>
    private void Leaf(int leaf, Shot shot)
    {
        if (leaf >= _world.LeafFaces.Count)
        {
            return;
        }

        foreach (int index in _world.LeafFaces[leaf])
        {
            if (FaceAt(index) is not { OnNode: false, RefusesDecals: false } face || shot.Decaled.Contains(face.Index))
            {
                continue;
            }

            if (MathF.Abs(Vector3.Dot(face.PlaneNormal, shot.Position) - face.PlaneDistance) < Reach)
            {
                TryFace(face, shot);
            }
        }
    }

    private DecalFace? FaceAt(int index) =>
        index >= 0 && index < _world.Faces.Count ? _world.Faces[index] : null;

    /// <summary>The face test, `0x180118d70`: project the decal through the face's texture rows.</summary>
    private void TryFace(DecalFace face, Shot shot)
    {
        (Vector3 s, Vector3 t) = Basis(face.PlaneNormal);

        Vector3 rowS = new(face.TextureS.X, face.TextureS.Y, face.TextureS.Z);
        Vector3 rowT = new(face.TextureT.X, face.TextureT.Y, face.TextureT.Z);

        float spanS = MathF.Abs(Vector3.Dot(rowS, s) * shot.Width) + MathF.Abs(Vector3.Dot(rowS, t) * shot.Height);
        float atS = (Vector3.Dot(rowS, shot.Position) + face.TextureS.W - face.Mins.S) + (spanS * -0.5f);
        float spanT = MathF.Abs(Vector3.Dot(rowT, s) * shot.Width) + MathF.Abs(Vector3.Dot(rowT, t) * shot.Height);
        float atT = (Vector3.Dot(rowT, shot.Position) + face.TextureT.W - face.Mins.T) + (spanT * -0.5f);

        if (atS <= -spanS || atT <= -spanT || face.Extents.S + spanS < atS || face.Extents.T + spanT < atT)
        {
            return;
        }

        Create(face, shot, s, t);
    }

    /// <summary>The most a spray spans, `MAX_PLAYERSPRAY_SIZE`: the `64` of `0x1800bd1c0`'s `0x1000` branch.</summary>
    private const int SprayUnits = 64;

    /// <summary>
    /// `R_SetupDecalTextureSpaceBasis`, `0x1800bd1c0`: the basis scaled by m_scale over the mapping size, and the centre's own
    /// projection kept as the offset. A spray's scale is 1, whatever its material says, and its larger side is brought down to
    /// 64 units, by whole steps of 64 texels.
    /// </summary>
    private static Decal Mapped(int slot, DecalFace face, Shot shot, Vector3 s, Vector3 t)
    {
        float inverse = shot.Spray is null ? shot.Inverse : 1f;
        float shrink = shot.Spray is null
            ? 1f
            : Math.Max(1, Math.Max(shot.Material.Width / SprayUnits, shot.Material.Height / SprayUnits));
        Vector3 scaledS = s * (inverse / shot.Material.Width * shrink);
        Vector3 scaledT = t * (inverse / shot.Material.Height * shrink);

        return new Decal(
            slot,
            face,
            shot.Material,
            scaledS,
            scaledT,
            Vector3.Dot(scaledS, shot.Position),
            Vector3.Dot(scaledT, shot.Position),
            inverse)
        {
            Entity = shot.Entity,
            Spray = shot.Spray,
            IsPermanent = shot.IsPermanent,
        };
    }

    /// <summary>`R_DecalCreate`, `0x1801168b0`.</summary>
    private void Create(DecalFace face, Shot shot, Vector3 s, Vector3 t)
    {
        if (Overlapping(face, shot, s, t) is { } older)
        {
            Remove(older);
        }

        int slot = Slot(shot.IsPermanent);
        Decal decal = Mapped(slot, face, shot, s, t);

        _slots[slot] = decal;
        _dynamic += decal.IsPermanent ? 0 : 1;

        List<DecalVertex> polygon = Clip(face, decal);

        if (polygon.Count == 0)
        {
            Remove(decal);
            return;
        }

        decal.Polygon = polygon;

        if (!_byFace.TryGetValue(face.Index, out List<Decal>? onFace))
        {
            onFace = [];
            _byFace[face.Index] = onFace;
        }

        onFace.Add(decal);
        shot.Decaled.Add(face.Index);
        Version++;
    }

    /// <summary>
    /// The pool, `0x1801168b0`'s first half: the first empty slot under the `r_decals` cap, else the ring —
    /// `R_FindDynamicDecalSlot`, from the slot after the last one it took.
    /// </summary>
    private int Slot(bool permanent)
    {
        if (permanent || Math.Min(_maximum, _slots.Length) > _dynamic)
        {
            for (int index = 0; index < _slots.Length; index++)
            {
                if (_slots[index] is null)
                {
                    return index;
                }
            }
        }

        int start = _last + 1;

        if (start >= _slots.Length || start < 0)
        {
            start = 0;
        }

        int at = start;
        int taken = 0;

        do
        {
            if (_slots[at] is { Spray: null, IsPermanent: false })
            {
                taken = at;
                break;
            }

            at++;

            if (at >= _slots.Length)
            {
                at = 0;
            }
        }
        while (at != start);

        if (_slots[taken] is { } evicted)
        {
            Remove(evicted);
        }

        _last = taken;

        return taken;
    }

    /// <summary>`R_DecalUnlink`: out of its slot and off its face.</summary>
    private void Remove(Decal decal)
    {
        if (_slots[decal.Slot] != decal)
        {
            return;
        }

        _slots[decal.Slot] = null;
        _dynamic -= decal.IsPermanent ? 0 : 1;

        if (_byFace.TryGetValue(decal.Face.Index, out List<Decal>? onFace))
        {
            onFace.Remove(decal);
        }

        Version++;
    }

    /// <summary>
    /// The overlap pass, `0x180116b90`: how much of each older decal on the face the new one covers, measured in the
    /// older decal's own texture space.
    /// </summary>
    /// <remarks>
    /// A much smaller older decal (its width under the new one's half width) that is all but covered (over 0.999) is
    /// queued, and beyond `r_decal_cover_count` of those the oldest go. Otherwise an overlap over
    /// `r_decal_overlap_area` counts; the one with the largest overlap-times-width is returned for removal when there
    /// are `r_decal_overlap_count` of them, or when it is itself at least 0.9 covered.
    /// </remarks>
    private Decal? Overlapping(DecalFace face, Shot shot, Vector3 s, Vector3 t)
    {
        if (!_byFace.TryGetValue(face.Index, out List<Decal>? onFace) || onFace.Count == 0)
        {
            return null;
        }

        float halfWidth = shot.Material.Width * (1f / shot.Inverse) * 0.5f;
        float halfHeight = shot.Material.Height * (1f / shot.Inverse);
        Vector3 alongT = t * (halfHeight * 0.5f);

        Decal? candidate = null;
        float best = 0f;
        bool replaces = false;
        int counted = 0;
        List<Decal> covered = [];

        foreach (Decal older in onFace)
        {
            if (older.Spray is not null || older.IsPermanent)
            {
                continue;
            }

            Vector3 low = shot.Position - (s * halfWidth);
            Vector3 high = shot.Position + (s * halfWidth);

            float uHigh = MathF.Min((Vector3.Dot(high, older.S) - older.Dx) + 0.5f, 1f);
            float uLow = MathF.Max((Vector3.Dot(low, older.S) - older.Dx) + 0.5f, 0f);
            float vHigh = MathF.Min((Vector3.Dot(shot.Position + alongT, older.T) - older.Dy) + 0.5f, 1f);
            float vLow = MathF.Max((Vector3.Dot(shot.Position - alongT, older.T) - older.Dy) + 0.5f, 0f);

            if (0f > uHigh - uLow || 0f > vHigh - vLow)
            {
                continue;
            }

            float area = (vHigh - vLow) * (uHigh - uLow);
            float olderWidth = older.Material.Width / older.Inverse;

            if (olderWidth < halfWidth)
            {
                if (Covered < area)
                {
                    covered.Add(older);
                }
            }
            else if (OverlapArea < area)
            {
                counted++;

                float weighted = area * olderWidth;

                if (candidate is null || best < weighted)
                {
                    replaces = Replaces <= area;
                    candidate = older;
                    best = weighted;
                }
            }
        }

        for (int index = 0; index < covered.Count - CoverCount; index++)
        {
            Remove(covered[index]);
        }

        return candidate is not null && (counted >= OverlapCount || replaces) ? candidate : null;
    }

    /// <summary>The clip, `0x1800bd520` then `0x1800bcbd0`.</summary>
    private static List<DecalVertex> Clip(DecalFace face, Decal decal)
    {
        List<ClipCorner> polygon = new(face.Vertices.Count);

        foreach (Vector3 corner in face.Vertices)
        {
            polygon.Add(new ClipCorner(
                corner,
                Vector3.Dot(decal.S, corner) + (0.5f - decal.Dx),
                Vector3.Dot(decal.T, corner) + (0.5f - decal.Dy),
                0f,
                0f));
        }

        polygon = ClipToSquare(polygon);

        List<DecalVertex> placed = new(polygon.Count);

        foreach (ClipCorner corner in polygon)
        {
            Vector3 lifted = corner.P + (face.PlaneNormal * PushOff);
            (float mappedU, float mappedV) = Paged(decal.Material, corner.U, corner.V);
            (float lightU, float lightV) = face.Lighting.Project(lifted.X, lifted.Y, lifted.Z);

            placed.Add(new DecalVertex(lifted, mappedU, mappedV, lightU, lightV));
        }

        return placed;
    }

    /// <summary>The four edges of `0x1800bcbd0`, in its order: v &lt; 1, u &gt; 0, u &lt; 1, v &gt; 0, each strict.</summary>
    private static List<ClipCorner> ClipToSquare(List<ClipCorner> polygon)
    {
        polygon = Edge(polygon, static p => p.V < 1f, static (a, b) => (1f - a.V) / (b.V - a.V));
        polygon = Edge(polygon, static p => p.U > 0f, static (a, b) => (0f - a.U) / (b.U - a.U));
        polygon = Edge(polygon, static p => p.U < 1f, static (a, b) => (1f - a.U) / (b.U - a.U));

        return Edge(polygon, static p => p.V > 0f, static (a, b) => (0f - a.V) / (b.V - a.V));
    }

    /// <summary>A corner being clipped: its position, decal coordinates, and a lightmap coordinate carried along.</summary>
    private readonly record struct ClipCorner(Vector3 P, float U, float V, float LightU, float LightV);

    /// <summary>One Sutherland–Hodgman edge, in the binary's own order: the previous corner, then this one.</summary>
    private static List<ClipCorner> Edge(
        List<ClipCorner> polygon, Func<ClipCorner, bool> inside, Func<ClipCorner, ClipCorner, float> crossing)
    {
        List<ClipCorner> kept = new(polygon.Count + 1);

        for (int index = 0; index < polygon.Count; index++)
        {
            ClipCorner current = polygon[index];
            ClipCorner previous = polygon[(index + polygon.Count - 1) % polygon.Count];

            bool currentIn = inside(current);
            bool previousIn = inside(previous);

            if (currentIn != previousIn)
            {
                ClipCorner from = currentIn ? previous : current;
                ClipCorner to = currentIn ? current : previous;
                float f = crossing(from, to);

                kept.Add(new ClipCorner(
                    from.P + ((to.P - from.P) * f),
                    from.U + ((to.U - from.U) * f),
                    from.V + ((to.V - from.V) * f),
                    from.LightU + ((to.LightU - from.LightU) * f),
                    from.LightV + ((to.LightV - from.LightV) * f)));
            }

            if (currentIn)
            {
                kept.Add(current);
            }
        }

        return kept;
    }

    /// <summary>`R_DecalComputeBasis`, `0x1800bc6d0`, with no direction axis: walls take t = (0 0 −1).</summary>
    /// <param name="normal">The face plane's normal.</param>
    /// <returns>The unit S and T axes.</returns>
    internal static (Vector3 S, Vector3 T) Basis(Vector3 normal)
    {
        Vector3 s;
        Vector3 t;

        if (MathF.Abs(normal.Z) <= WallSlope)
        {
            t = new Vector3(0f, 0f, -1f);
            s = Vector3.Cross(normal, t);
            t = Vector3.Cross(s, normal);
        }
        else
        {
            s = new Vector3(1f, 0f, 0f);
            t = Vector3.Cross(s, normal);
            s = Vector3.Cross(normal, t);
        }

        (float sx, float sy, float sz) = VectorMath.Normalized(s.X, s.Y, s.Z);
        (float tx, float ty, float tz) = VectorMath.Normalized(t.X, t.Y, t.Z);

        return (new Vector3(sx, sy, sz), new Vector3(tx, ty, tz));
    }

    /// <summary>One shot's `decalinfo_t`, and the faces it has already decaled.</summary>
    private sealed record Shot(DecalMaterial Material, Vector3 Position, float Radius, float Inverse, int Width, int Height)
    {
        public HashSet<int> Decaled { get; } = [];

        /// <summary>The brush entity whose model is shot, −1 for the world.</summary>
        public int Entity { get; init; } = -1;

        /// <summary>`userdata` under the flag `0x1000`: the player whose spray it is; null for any other decal.</summary>
        public int? Spray { get; init; }

        /// <summary>The flag `0x1`.</summary>
        public bool IsPermanent { get; init; }
    }

    /// <summary>A live decal: where it sits and how it is mapped. Never written once placed.</summary>
    [SharedByCopies]
    internal sealed record Decal(
        int Slot, DecalFace Face, DecalMaterial Material, Vector3 S, Vector3 T, float Dx, float Dy, float Inverse)
    {
        public IReadOnlyList<DecalVertex> Polygon { get; set; } = [];

        /// <summary>On a displacement, one clipped polygon per triangle it covers; null on a brush face.</summary>
        public IReadOnlyList<IReadOnlyList<DecalVertex>>? Fragments { get; set; }

        /// <summary>The brush entity it rides, −1 for the world; its polygon is then in that model's own frame.</summary>
        public int Entity { get; init; } = -1;

        /// <summary>The player whose spray it is; null for any other decal.</summary>
        public int? Spray { get; init; }

        /// <summary>Whether no later decal takes its place.</summary>
        public bool IsPermanent { get; init; }
    }
}
