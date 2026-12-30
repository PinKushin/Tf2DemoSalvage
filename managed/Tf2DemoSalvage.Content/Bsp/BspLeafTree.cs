using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

using static Tf2DemoSalvage.Content.Bsp.BspStructLayout;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>
/// The BSP tree, walked to find which leaf a point is in.
/// </summary>
/// <remarks>
/// **Ten lines, and they are Valve's.** From <c>PointLeafnum</c> in <c>bsplib.cpp</c>:
///
/// <code>
/// int node = 0;
/// while( node >= 0 )
/// {
///     dnode_t* pNode = &amp;dnodes[node];
///     dplane_t* pPlane = &amp;dplanes[pNode->planenum];
///
///     if (DotProduct( pPlane->normal, pt ) &lt;= pPlane->dist)
///         node = pNode->children[1];
///     else
///         node = pNode->children[0];
/// }
/// return - node - 1;
/// </code>
///
/// **A negative child is a leaf, encoded as <c>-(leaf + 1)</c>**, which is why the loop ends on a
/// negative and the answer is <c>-node - 1</c>. Reading it as an index would walk off into the node
/// array and answer confidently.
///
/// This exists to light models: an entity is lit from the ambient cube of the leaf it stands in
/// (see <see cref="BspAmbientLight"/>), and finding that leaf is this walk.
/// </remarks>
/// <summary>One interior node of the tree, as the file holds it.</summary>
/// <param name="Front">Child on the plane's front side; negative means the leaf <c>−child − 1</c>.</param>
/// <param name="Back">Child on the plane's back side, encoded the same way.</param>
/// <param name="Min">The node's cull box, low corner.</param>
/// <param name="Max">The node's cull box, high corner.</param>
/// <param name="NormalX">The splitting plane's normal.</param>
/// <param name="NormalY">The splitting plane's normal.</param>
/// <param name="NormalZ">The splitting plane's normal.</param>
/// <param name="Distance">The splitting plane's distance along that normal.</param>
/// <remarks>
/// **`dnode_t`, resolved through its plane so a walker needs one lookup rather than two.** The file
/// stores `planenum` and the walker would otherwise index the PLANES lump itself, which is a second
/// place to get a stride wrong.
///
/// **The child encoding is Valve's and is easy to get subtly wrong**: *"negative numbers are
/// -(leafs+1), not nodes"*. So child 0 of a node is leaf 0 encoded as −1, and a reader treating
/// negative as "no child" silently loses the first leaf of the map.
///
/// **Nodes carry a cull box like leaves do** — `short mins[3]` at offset 12, marked *"for frustom
/// culling"* in Valve's own spelling. That box is what makes a tree walk worth more than a scan of
/// every leaf: one test rejects a whole subtree.
/// </remarks>
/// <param name="FirstFace">`firstface`, offset 24: the first of the faces lying on this node's plane.</param>
/// <param name="FaceCount">`numfaces`, offset 26. The engine's decal walk tries these faces for a node (B415).</param>
/// <param name="Area">`area`, offset 28: the one area all its leaves are in, or -1 (B1214).</param>
public readonly record struct BspNode(
    int Front,
    int Back,
    (float X, float Y, float Z) Min,
    (float X, float Y, float Z) Max,
    float NormalX,
    float NormalY,
    float NormalZ,
    float Distance,
    int FirstFace = 0,
    int FaceCount = 0,
    int Area = -1);

public sealed class BspLeafTree
{
    /// <summary><c>CONTENTS_SOLID</c> from <c>bspflags.h</c>: "an eye is never valid in a solid".</summary>
    /// <remarks>Internal so <c>SurfaceFlagTests</c> checks this value rather than a copy of it.</remarks>
    public const int ContentsSolid = 0x1;

    /// <summary><c>CONTENTS_PLAYERCLIP</c> (<c>bspflags.h:58</c>): clip brushes that stop players and nothing else.</summary>
    public const int ContentsPlayerClip = 0x10000;

    /// <summary><c>CONTENTS_WINDOW</c>: "translucent, but not watery (glass)".</summary>
    internal const int ContentsWindow = 0x2;

    /// <summary><c>CONTENTS_GRATE</c>: "Bullets/sight pass through, but solids don't".</summary>
    internal const int ContentsGrate = 0x8;

    /// <summary><c>CONTENTS_MOVEABLE</c>: brushes belonging to a moving entity.</summary>
    internal const int ContentsMoveable = 0x4000;

    /// <summary>What a camera collides with — <c>MASK_SOLID</c>, less the bit brushes cannot carry.</summary>
    /// <remarks>
    /// <c>MASK_SOLID</c> is
    /// <c>CONTENTS_SOLID|CONTENTS_MOVEABLE|CONTENTS_WINDOW|CONTENTS_MONSTER|CONTENTS_GRATE</c>
    /// (<c>bspflags.h:106</c>), and it is what <c>CalcChaseCamView</c> traces with.
    ///
    /// **<c>CONTENTS_MONSTER</c> is left out on Valve's own authority**, not as a simplification:
    /// its declaration says *"should never be on a brush, only in game"* (<c>bspflags.h:71</c>). A
    /// brush trace therefore cannot meet one, which is why Valve also ships
    /// <c>MASK_SOLID_BRUSHONLY</c> with exactly these four bits (<c>bspflags.h:132</c>).
    ///
    /// **Testing only <c>CONTENTS_SOLID</c> was wrong and this replaces it.** A camera would slide
    /// through glass and grates — surfaces the engine stops at — and through the brushes of moving
    /// entities, which on a TF2 map means doors and lifts.
    /// </remarks>
    public const int MaskSolid =
        ContentsSolid | ContentsMoveable | ContentsWindow | ContentsGrate;

    /// <summary><c>MASK_OPAQUE</c>, "everything that blocks lighting" (<c>bspflags.h:113-114</c>): the last bit is <c>CONTENTS_OPAQUE</c>.</summary>
    public const int MaskOpaque = ContentsSolid | ContentsMoveable | ContentsOpaque;

    /// <summary><c>MASK_VISIBLE</c> (<c>bspflags.h:122</c>): the same, but what is opaque and not drawn is seen through.</summary>
    public const int MaskVisible = MaskOpaque | IgnoreNoDrawOpaque;

    /// <summary><c>CONTENTS_OPAQUE</c>, and <c>CONTENTS_IGNORE_NODRAW_OPAQUE</c>, which is a mask's alone.</summary>
    private const int ContentsOpaque = 0x80, IgnoreNoDrawOpaque = 0x2000;

    /// <summary>What a player's movement collides with — <c>MASK_PLAYERSOLID</c> (<c>bspflags.h:108</c>), less <c>CONTENTS_MONSTER</c>.</summary>
    /// <remarks><c>MASK_SOLID</c> plus <c>CONTENTS_PLAYERCLIP</c>; the monster bit is left out for <see cref="MaskSolid"/>'s reason.</remarks>
    public const int MaskPlayerSolid = MaskSolid | ContentsPlayerClip;

    private readonly ReadOnlyMemory<byte> _nodes;
    private readonly ReadOnlyMemory<byte> _planes;
    private readonly ReadOnlyMemory<byte> _leaves;
    private readonly int _leafStride;

    private BspLeafTree(
        ReadOnlyMemory<byte> nodes,
        ReadOnlyMemory<byte> planes,
        ReadOnlyMemory<byte> leaves = default,
        int leafStride = 32,
        ReadOnlyMemory<byte> leafBrushes = default,
        ReadOnlyMemory<byte> brushes = default,
        ReadOnlyMemory<byte> brushSides = default,
        ReadOnlyMemory<byte> texinfo = default)
    {
        _texinfo = texinfo;
        _nodes = nodes;
        _planes = planes;
        _leaves = leaves;
        _leafStride = leafStride;
        _leafBrushes = leafBrushes;
        _brushes = brushes;
        _brushSides = brushSides;
    }

    private readonly ReadOnlyMemory<byte> _leafBrushes;
    private readonly ReadOnlyMemory<byte> _brushes;
    private readonly ReadOnlyMemory<byte> _brushSides;
    private readonly ReadOnlyMemory<byte> _texinfo;

    /// <summary>Whether the map carried the lumps a real collision trace needs.</summary>
    /// <remarks>
    /// **When false, <see cref="Sweep"/> falls back to the leaf's contents flag**, which stops at
    /// the node plane that bounds the solid rather than at the brush inside it. That is an
    /// approximation of the engine and is stated as one; it exists so a hand-built tree in a test,
    /// and any map missing these lumps, still answers something sane instead of never colliding.
    /// </remarks>
    public bool HasBrushes =>
        !_brushes.IsEmpty && !_brushSides.IsEmpty && !_leafBrushes.IsEmpty;

    /// <summary>Whether the map carried a tree to walk.</summary>
    public bool IsEmpty => _nodes.IsEmpty || _planes.IsEmpty;

    /// <summary>Builds a tree from lumps already in hand.</summary>
    /// <param name="nodes">The NODES lump.</param>
    /// <param name="planes">The PLANES lump.</param>
    /// <param name="leaves">The LEAFS lump, needed only for the sky trace.</param>
    /// <returns>The tree.</returns>
    /// <remarks>
    /// **Separate from <see cref="Read"/> so the walk can be tested without a map.** A real BSP
    /// cannot say which leaf is the right answer without already trusting this code, so the tests
    /// build a tree of one node and assert where each side lands.
    /// </remarks>
    public static BspLeafTree FromLumps(
        ReadOnlyMemory<byte> nodes,
        ReadOnlyMemory<byte> planes,
        ReadOnlyMemory<byte> leaves = default) =>
        new(nodes, planes, leaves);

    /// <summary>Builds a tree with collision lumps, for testing the brush sweep.</summary>
    /// <param name="nodes">The NODES lump.</param>
    /// <param name="planes">The PLANES lump.</param>
    /// <param name="leaves">The LEAFS lump.</param>
    /// <param name="leafBrushes">The LEAFBRUSHES lump.</param>
    /// <param name="brushes">The BRUSHES lump.</param>
    /// <param name="brushSides">The BRUSHSIDES lump.</param>
    /// <param name="texinfo">The TEXINFO lump, asked only whether a side is drawn.</param>
    /// <returns>The tree.</returns>
    /// <remarks>
    /// **Separate because a real map cannot answer a question about ONE brush.** The sweep's
    /// content mask decides whether glass and grates stop a camera, and a compiled map has thousands
    /// of brushes with no way to isolate one — so the only way to state the prediction exactly is to
    /// build a world with a single brush whose contents the test chooses.
    /// </remarks>
    public static BspLeafTree FromCollisionLumps(
        ReadOnlyMemory<byte> nodes,
        ReadOnlyMemory<byte> planes,
        ReadOnlyMemory<byte> leaves,
        ReadOnlyMemory<byte> leafBrushes,
        ReadOnlyMemory<byte> brushes,
        ReadOnlyMemory<byte> brushSides,
        ReadOnlyMemory<byte> texinfo = default) =>
        new(nodes, planes, leaves, 32, leafBrushes, brushes, brushSides, texinfo);

    /// <summary>Reads the nodes and planes.</summary>
    /// <param name="file">The whole map file.</param>
    /// <returns>The tree; empty when the map has no nodes.</returns>
    /// <exception cref="InvalidDataException">The header or a lump is malformed.</exception>
    public static BspLeafTree Read(ReadOnlyMemory<byte> file)
    {
        BspHeader header = BspHeader.Parse(file.Span);

        return new BspLeafTree(
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Nodes)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Planes)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Leafs)),
            header.Lump(BspLumpIndex.Leafs).Version >= 1 ? 32 : 56,

            // **The collision lumps, so a sweep clips against BRUSHES as the engine does.** Without
            // them a trace can only stop at a node plane, which is a different surface from the one
            // the game collides with.
            BspLumpData.Read(file, header.Lump(BspLumpIndex.LeafBrushes)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Brushes)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.BrushSides)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Texinfo)));
    }

    /// <summary>Which visibility cluster a leaf belongs to, or −1 when it belongs to none.</summary>
    /// <param name="leaf">The leaf index, as <see cref="LeafAt"/> returns.</param>
    /// <returns>The cluster, or −1.</returns>
    /// <remarks>
    /// **`dleaf_t.cluster`, a `short` at offset 4** — after the four-byte `contents` and before the
    /// packed `area:9, flags:7`. The mins this type already reads sit at offset 8, which is the
    /// same layout confirming itself.
    ///
    /// **−1 is an ordinary answer, not an error.** `vvis` gives solid leaves no cluster, and a point
    /// inside the world's shell or outside the map lands in one — which the viewer's free camera
    /// does constantly. What it means is the caller's to say: to the light cache it means nothing is visible, since `CM_Vis`
    /// (`engine.dll` `FUN_18016b230`) zeroes the row for exactly −1, with vis data or without; a caller that culls a free camera
    /// may instead take it as "no filter available here".
    /// </remarks>
    public int Cluster(int leaf)
    {
        if (leaf < 0)
        {
            return -1;
        }

        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        if (at < 0 || at + _leafStride > leaves.Length)
        {
            return -1;
        }

        return BinaryPrimitives.ReadInt16LittleEndian(leaves[(at + 4)..]);
    }

    /// <summary>Whether this tree carries the leaf lump, which every compiled map does: without it no leaf has a cluster to ask about.</summary>
    public bool HasLeaves => !_leaves.IsEmpty;

    /// <summary>Which visibility cluster contains a point, or −1.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>The cluster, or −1 when the point is in solid space or the map has no tree.</returns>
    public int ClusterAt(float x, float y, float z) => Cluster(LeafAt(x, y, z));

    /// <summary>Which AREA a leaf belongs to, or −1 when there is no such leaf.</summary>
    /// <param name="leaf">The leaf index, as <see cref="LeafAt"/> returns.</param>
    /// <returns>The area, or −1.</returns>
    /// <remarks>
    /// **<c>dleaf_t</c> packs <c>area:9</c> and <c>flags:7</c> into one <c>short</c> at offset 6**,
    /// immediately after the cluster this type already reads at 4. So the area is the LOW NINE
    /// BITS, and reading the whole short instead is a bug that agrees for every leaf whose flags
    /// are zero — which on a map with no leaf water or sky flags is nearly all of them.
    ///
    /// **This is the field the 3D skybox is drawn by.** `CSkyboxView::DrawInternal`
    /// (<c>viewrender.cpp:4877</c>) sets exactly one area bit before it draws:
    ///
    /// <code>
    ///   tmpbits[m_pSky3dParams-&gt;area&gt;&gt;3] |= 1 &lt;&lt; (m_pSky3dParams-&gt;area&amp;7);
    ///   *areabits = tmpbits;
    /// </code>
    ///
    /// so the sky pass draws the miniature room and nothing else, and the main pass draws
    /// everything else and not the room. Without the area there is no way to tell one from the
    /// other, and a TF2 map's skybox scenery simply sits in the world at its literal size (B152).
    /// </remarks>
    public int Area(int leaf)
    {
        if (leaf < 0)
        {
            return -1;
        }

        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        if (at < 0 || at + _leafStride > leaves.Length)
        {
            return -1;
        }

        return BinaryPrimitives.ReadInt16LittleEndian(leaves[(at + 6)..]) & 0x1FF;
    }

    /// <summary>The one area leaves are in, or -1 where they are in several or there are none: `GetLeavesArea` (`cdll_int.h:371`, B1214).</summary>
    /// <param name="leaves">The leaves.</param>
    /// <returns>The area.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="leaves"/> is null.</exception>
    public int AreaOf(IReadOnlyList<int> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);

        int area = leaves.Count > 0 ? Area(leaves[0]) : -1;

        for (int at = 1; at < leaves.Count && area >= 0; at++)
        {
            area = Area(leaves[at]) == area ? area : -1;
        }

        return area;
    }

    /// <summary>Which area contains a point, or −1.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>The area, or −1 when the point is outside the tree.</returns>
    public int AreaAt(float x, float y, float z) => Area(LeafAt(x, y, z));

    /// <summary>`CONTENTS_WATER`.</summary>
    public const int ContentsWater = 0x20;

    /// <summary>`CONTENTS_SLIME`.</summary>
    public const int ContentsSlime = 0x10;

    /// <summary>A point's contents on the world — its leaf's <c>contents</c>, the first <c>int</c> of <c>dleaf_t</c>.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>The contents bits, or zero when there is no such leaf.</returns>
    public int ContentsAt(float x, float y, float z) => Contents(LeafAt(x, y, z));

    /// <summary>A leaf's <c>contents</c>, the first <c>int</c> of <c>dleaf_t</c>.</summary>
    /// <param name="leaf">The leaf index.</param>
    /// <returns>The contents bits, or zero when there is no such leaf.</returns>
    public int Contents(int leaf)
    {
        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        return leaf < 0 || at + 4 > leaves.Length ? 0 : BinaryPrimitives.ReadInt32LittleEndian(leaves[at..]);
    }

    /// <summary>A leaf's FLAGS — the other seven bits of the field <see cref="Area"/> reads.</summary>
    /// <param name="leaf">The leaf index, as <see cref="LeafAt"/> returns.</param>
    /// <returns>The flags, or zero when there is no such leaf.</returns>
    /// <remarks>
    /// **<c>area:9, flags:7</c> in one <c>short</c> at offset 6**, and <c>bspfile.h:788</c> says so
    /// out loud: *"NOTE: Only 7-bits stored!!!"*. So these are the HIGH seven bits, and a reader
    /// that took the whole short would report an area's value as flags.
    ///
    /// <code>
    ///   #define LEAF_FLAGS_SKY      0x01   // This leaf has 3D sky in its PVS
    ///   #define LEAF_FLAGS_RADIAL   0x02   // This leaf culled away some portals due to radial vis
    ///   #define LEAF_FLAGS_SKY2D    0x04   // This leaf has 2D sky in its PVS
    /// </code>
    ///
    /// **The header comments say "in its PVS" and vrad sets them from the leaf's OWN faces**
    /// (`BuildVisForLightEnvironment`, `lightmap.cpp:1344`), which walks `dleaffaces` and stops at
    /// the first face whose texinfo carries <c>SURF_SKY</c>. Recorded because the discrepancy is
    /// Valve's, not this reader's, and a future reader comparing the two will otherwise assume the
    /// implementation here is wrong.
    /// </remarks>
    public int Flags(int leaf)
    {
        if (leaf < 0)
        {
            return 0;
        }

        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        if (at < 0 || at + _leafStride > leaves.Length)
        {
            return 0;
        }

        return (BinaryPrimitives.ReadInt16LittleEndian(leaves[(at + 6)..]) >> 9) & 0x7F;
    }

    /// <summary>Whether a skybox is visible from a point — <c>IsSkyboxVisibleFromPoint</c>.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>Which kind of sky the leaf at that point sees.</returns>
    /// <remarks>
    /// **The engine-side call <c>CSkyboxView::ComputeSkyboxVisibility</c> makes**
    /// (<c>viewrender.cpp:4775</c>) is <c>engine-&gt;IsSkyboxVisibleFromPoint( origin )</c>, which
    /// is closed — but the DATA it reads is not, and vrad's own assignment says exactly what it
    /// means. A leaf carries at most one of the two, because vrad breaks at the first sky face it
    /// finds and chooses on that face alone:
    ///
    /// <code>
    ///   if ( tex.flags &amp; SURF_SKY )
    ///   {
    ///       if ( tex.flags &amp; SURF_SKY2D ) dleafs[iLeaf].flags |= LEAF_FLAGS_SKY2D;
    ///       else                           dleafs[iLeaf].flags |= LEAF_FLAGS_SKY;
    ///       ...
    ///       break;
    ///   }
    /// </code>
    ///
    /// **This is what gates the 3D sky pass at <c>r_3dsky 1</c>** — Valve draws the room only when
    /// this says a 3D sky is in view, and draws it regardless at <c>r_3dsky 2</c>
    /// (<c>viewrender.cpp:4845</c>).
    /// </remarks>
    public SkyboxVisibility SkyboxVisibleFrom(float x, float y, float z)
    {
        int flags = Flags(LeafAt(x, y, z));

        if ((flags & LeafHasSky) != 0)
        {
            return SkyboxVisibility.ThreeDimensional;
        }

        return (flags & LeafHasSky2D) != 0
            ? SkyboxVisibility.TwoDimensional
            : SkyboxVisibility.None;
    }

    /// <summary>Whether the light cache lets a sky light reach a point at all, before any trace (B514).</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>True when the point's leaf carries either sky flag, or the tree has no leaves to ask.</returns>
    /// <remarks>
    /// *Read in disassembly*, `engine.dll` `0x1801b60a0`: for an `emit_skylight` the light is skipped when the leaf
    /// record exists and `flags &amp; 5` is zero — <c>LEAF_FLAGS_SKY | LEAF_FLAGS_SKY2D</c>.
    /// </remarks>
    public bool AdmitsSkyLight(float x, float y, float z) =>
        _leaves.IsEmpty || (Flags(LeafAt(x, y, z)) & (LeafHasSky | LeafHasSky2D)) != 0;

    /// <summary>
    /// Whether the vis origin's leaf uses radial vis: <c>ViewSetupVisEx</c>'s <c>VIEW_SETUP_VIS_EX_RETURN_FLAGS_USES_RADIAL_VIS</c>
    /// (<c>ivrenderview.h:298</c>), which <c>ViewDrawScene</c> reads (<c>viewrender.cpp:1417-1424</c>).
    /// </summary>
    /// <param name="x">The vis origin.</param>
    /// <param name="y">The vis origin.</param>
    /// <param name="z">The vis origin.</param>
    /// <returns>True when the leaf there carries <c>LEAF_FLAGS_RADIAL</c>.</returns>
    /// <remarks>
    /// *Read in the decompiler*, <c>engine.dll</c> <c>0x1801c9190</c> (the vis setup <c>0x1801c8cb0</c> follows): for each
    /// origin, its leaf's flags (<c>0x180169ae0</c>, the short at offset 6 shifted by 9, as <see cref="Flags"/>) with bit 2
    /// set ORs 1 into the return flags. The main view passes one origin, its own (<c>SetupVis</c>, <c>:1908</c>).
    /// </remarks>
    public bool UsesRadialVisFrom(float x, float y, float z) => (Flags(LeafAt(x, y, z)) & LeafUsesRadialVis) != 0;

    /// <summary><c>LEAF_FLAGS_RADIAL</c> — <c>bspfile.h:792</c>.</summary>
    private const int LeafUsesRadialVis = 0x02;

    /// <summary><c>LEAF_FLAGS_SKY</c> — <c>bspfile.h:789</c>.</summary>
    private const int LeafHasSky = 0x01;

    /// <summary><c>LEAF_FLAGS_SKY2D</c> — <c>bspfile.h:791</c>.</summary>
    private const int LeafHasSky2D = 0x04;

    /// <summary>The world-space box a leaf occupies, or null when there is no such leaf.</summary>
    /// <param name="leaf">The leaf index, as <see cref="LeafAt"/> returns.</param>
    /// <returns>Its minimum and maximum corner, in world units.</returns>
    /// <remarks>
    /// **Shorts, and at the same offsets in both versions of the struct**, which is the only reason
    /// one reader serves both. `bspfile.h` declares `short mins[3]` at offset 8 and `short maxs[3]`
    /// at 14 in `dleaf_t` and in `dleaf_version_0_t` alike; version 0 is larger only because it
    /// carries a `CompressedLightCube` AFTER those fields. So the stride differs and the offsets do
    /// not, and this needs no version test of its own.
    ///
    /// **A leaf's box is for frustum culling** — Valve's own comment on the field — so it is a
    /// conservative bound rather than a tight one. That is what `mat_leafvis` draws, and it is the
    /// right thing to draw: the box is what the engine tests, and a picture of a tighter shape
    /// would answer a question nobody asks.
    /// </remarks>
    public ((float X, float Y, float Z) Min, (float X, float Y, float Z) Max)? Bounds(int leaf)
    {
        if (leaf < 0)
        {
            return null;
        }

        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        if (at < 0 || at + _leafStride > leaves.Length)
        {
            return null;
        }

        static float Read(ReadOnlySpan<byte> from, int offset) =>
            BinaryPrimitives.ReadInt16LittleEndian(from[offset..]);

        return (
            (Read(leaves, at + 8), Read(leaves, at + 10), Read(leaves, at + 12)),
            (Read(leaves, at + 14), Read(leaves, at + 16), Read(leaves, at + 18)));
    }

    /// <summary>How many interior nodes the tree has.</summary>
    public int NodeCount => _nodes.Length / NodeStride;

    /// <summary>One node, with its splitting plane already resolved.</summary>
    /// <param name="node">The node index; the root is zero.</param>
    /// <returns>The node, or null when it or its plane is out of range.</returns>
    /// <remarks>
    /// **Null rather than a throw for a malformed tree**, matching every other reader here: a
    /// walker that stops descending draws less of the map, where a throw loses all of it.
    /// </remarks>
    public BspNode? Node(int node)
    {
        if (node < 0)
        {
            return null;
        }

        ReadOnlySpan<byte> nodes = _nodes.Span;
        int at = node * NodeStride;

        if (at + NodeStride > nodes.Length)
        {
            return null;
        }

        ReadOnlySpan<byte> planes = _planes.Span;
        int planeAt = BinaryPrimitives.ReadInt32LittleEndian(nodes[at..]) * PlaneStride;

        if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
        {
            return null;
        }

        static float Short(ReadOnlySpan<byte> from, int offset) =>
            BinaryPrimitives.ReadInt16LittleEndian(from[offset..]);

        return new BspNode(
            BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 4)..]),
            BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 8)..]),
            (Short(nodes, at + 12), Short(nodes, at + 14), Short(nodes, at + 16)),
            (Short(nodes, at + 18), Short(nodes, at + 20), Short(nodes, at + 22)),
            BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]),
            BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]),
            BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]),
            BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]),
            BinaryPrimitives.ReadUInt16LittleEndian(nodes[(at + 24)..]),
            BinaryPrimitives.ReadUInt16LittleEndian(nodes[(at + 26)..]),
            BinaryPrimitives.ReadInt16LittleEndian(nodes[(at + 28)..]));
    }

    /// <summary>How many leaves the map has.</summary>
    /// <remarks>
    /// **From the lump's length rather than from a count in the file**, because the BSP does not
    /// carry one: `dheader_t` records each lump's byte length and the reader divides. That is why
    /// the stride has to be right — a version-0 map read at stride 32 reports 1.75 times as many
    /// leaves as it has, every one of them misaligned, and nothing says so.
    /// </remarks>
    public int LeafCount => _leaves.Length / _leafStride;

    /// <summary>Which faces a leaf touches, as a range into the LEAFFACES lump.</summary>
    /// <param name="leaf">The leaf index.</param>
    /// <returns>Where its face list starts and how long it is; an empty range for no such leaf.</returns>
    /// <remarks>
    /// **`firstleafface` and `numleaffaces`, offsets 20 and 22**, and like the bounds above they sit
    /// at the same place in both versions of the struct — version 0's `CompressedLightCube` is
    /// appended after every field this reader touches.
    ///
    /// **A face is listed by EVERY leaf it touches, so these ranges overlap.** A surface spanning a
    /// doorway appears in the leaves on both sides, which is what makes the list usable for
    /// visibility and what makes a naive gather draw it twice. Valve's answer is a per-frame
    /// stamp on the surface — `R_BuildWorldLists` marks a surface as it adds it and skips it
    /// afterwards — rather than a smarter data structure.
    ///
    /// **Unsigned, and that matters at TF2's scale.** Both fields are `unsigned short`, so a map may
    /// legitimately reference face lists past 32,767; reading them signed turns the second half of a
    /// large map's leaves into negative offsets.
    /// </remarks>
    public (int First, int Count) LeafFaces(int leaf)
    {
        if (leaf < 0)
        {
            return (0, 0);
        }

        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        if (at < 0 || at + _leafStride > leaves.Length)
        {
            return (0, 0);
        }

        return (
            BinaryPrimitives.ReadUInt16LittleEndian(leaves[(at + 20)..]),
            BinaryPrimitives.ReadUInt16LittleEndian(leaves[(at + 22)..]));
    }

    /// <summary>A leaf's water data ID — `dleaf_t.leafWaterDataID`, a short at offset 28 — or −1 for none.</summary>
    /// <param name="leaf">The leaf index.</param>
    /// <returns>The ID, −1 for a dry leaf or no such leaf.</returns>
    /// <remarks>
    /// engine.dll <c>0x180100b60</c> flags every surface of a leaf whose ID is not −1 with 0x20000, which the world
    /// walk reads as "draw at the node whichever side it faces" (B457). Same offset in both struct versions.
    /// </remarks>
    public int WaterDataId(int leaf)
    {
        ReadOnlySpan<byte> leaves = _leaves.Span;
        int at = leaf * _leafStride;

        return leaf < 0 || at + 30 > leaves.Length ? -1 : BinaryPrimitives.ReadInt16LittleEndian(leaves[(at + 28)..]);
    }

    /// <summary>Every leaf a box reaches by the engine's displacement-to-leaf walk, in the order reached.</summary>
    /// <param name="min">The box's low corner.</param>
    /// <param name="max">The box's high corner.</param>
    /// <param name="into">Where the leaves are appended.</param>
    /// <remarks>
    /// **engine.dll <c>0x18016f470</c>, which files a displacement into the leaves it touches** (B457). For an axial
    /// plane (type &lt; 3) the box goes BACK when <c>min &lt; dist</c> and FRONT when <c>dist &lt; max</c> or
    /// <c>min ≥ dist</c>; for any other plane, <c>BoxOnPlaneSide</c> (front when the far corner is at or past the
    /// plane, back when the near corner is short of it).
    /// </remarks>
    public void LeavesTouchingBox(
        (float X, float Y, float Z) min, (float X, float Y, float Z) max, ICollection<int> into)
    {
        static float Axis((float X, float Y, float Z) corner, int type) => type switch
        {
            0 => corner.X,
            1 => corner.Y,
            _ => corner.Z,
        };

        ArgumentNullException.ThrowIfNull(into);

        if (IsEmpty)
        {
            return;
        }

        ReadOnlySpan<byte> nodes = _nodes.Span;
        ReadOnlySpan<byte> planes = _planes.Span;
        Queue<int> pending = new();

        pending.Enqueue(0);

        // A tree visits each node once; a malformed one with a cycle must not spin for ever.
        int budget = NodeCount + LeafCount + 1;

        while (pending.Count > 0 && budget-- > 0)
        {
            int node = pending.Dequeue();

            if (node < 0)
            {
                into.Add(-node - 1);
                continue;
            }

            int at = node * NodeStride;
            int planeAt = at + NodeStride <= nodes.Length
                ? BinaryPrimitives.ReadInt32LittleEndian(nodes[at..]) * PlaneStride
                : -1;

            if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
            {
                continue;
            }

            (float nx, float ny, float nz) = (
                BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]),
                BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]),
                BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]));
            float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);
            int type = BinaryPrimitives.ReadInt32LittleEndian(planes[(planeAt + 16)..]);

            bool front;
            bool back;

            if (type is >= 0 and < 3)
            {
                float low = Axis(min, type);
                float high = Axis(max, type);

                back = low < distance;
                front = !back || distance < high;
            }
            else
            {
                float near = (nx * (nx < 0 ? max.X : min.X)) + (ny * (ny < 0 ? max.Y : min.Y)) + (nz * (nz < 0 ? max.Z : min.Z));
                float far = (nx * (nx < 0 ? min.X : max.X)) + (ny * (ny < 0 ? min.Y : max.Y)) + (nz * (nz < 0 ? min.Z : max.Z));

                front = far >= distance;
                back = near < distance;
            }

            if (front)
            {
                pending.Enqueue(BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 4)..]));
            }

            if (back)
            {
                pending.Enqueue(BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 8)..]));
            }
        }
    }

    /// <summary>The leaves a box is filed in for the client leaf system — <c>CEngineBSPTree::EnumerateLeavesInBox</c>.</summary>
    /// <param name="min">The box's low corner.</param>
    /// <param name="max">The box's high corner.</param>
    /// <param name="into">Where the leaves are appended, front child first.</param>
    /// <remarks>
    /// **Read from engine.dll's DISASSEMBLY (B262)**: the <c>CEngineBSPTree</c> vtable (<c>0x18038e768</c>, found by
    /// its RTTI) has <c>EnumerateLeavesInBox</c> in slot 2, <c>0x1800d96a0</c>, which turns the box into a centre and
    /// half extents and walks <c>0x1800dd690</c>:
    ///
    /// * a node or leaf with contents 1 (solid) ends that branch (<c>0x1800dd6a7</c>, <c>0x1800dd73f</c>);
    /// * the node's or leaf's own box must overlap the query, touching included (<c>0x1800dd6f0</c> →
    ///   <c>0x180172540</c>: rejected only when <c>|c1 − c2| &gt; e1 + e2</c> on an axis);
    /// * against the plane, back alone when the far corner is at or behind it (<c>0x1800dd80a</c>, and
    ///   <c>dist &gt;= max</c> for an axial plane at <c>0x1800dd716</c>), front alone when the near corner is at or in
    ///   front (<c>0x1800dd82d</c>, <c>dist &lt;= min</c> at <c>0x1800dd71c</c>), otherwise front then back.
    ///
    /// **No epsilon**, unlike the tools copy in <c>utils/common/bsplib.cpp:3403</c> (1/32), which this ported first. The
    /// axial branch is the general one with a unit normal, so one formula serves both.
    /// </remarks>
    public void EnumerateLeavesInBox(
        (float X, float Y, float Z) min, (float X, float Y, float Z) max, ICollection<int> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (IsEmpty)
        {
            return;
        }

        // A thread's own, reused: a frame asks for hundreds of boxes, and the tree is read by several threads.
        Stack<int> pending = BoxWalk.Value!;
        int budget = NodeCount + LeafCount + 1;

        pending.Clear();
        pending.Push(0);

        while (pending.Count > 0 && budget-- > 0)
        {
            int node = pending.Pop();

            if (node < 0)
            {
                int leaf = -node - 1;

                if (Contents(leaf) != ContentsSolid && Bounds(leaf) is { } box && Overlaps(box.Min, box.Max, min, max))
                {
                    into.Add(leaf);
                }

                continue;
            }

            if (Node(node) is not { } split || !Overlaps(split.Min, split.Max, min, max))
            {
                continue;
            }

            (float nx, float ny, float nz) = (split.NormalX, split.NormalY, split.NormalZ);

            float far = (nx * (nx >= 0 ? max.X : min.X)) + (ny * (ny >= 0 ? max.Y : min.Y)) + (nz * (nz >= 0 ? max.Z : min.Z));
            float near = (nx * (nx >= 0 ? min.X : max.X)) + (ny * (ny >= 0 ? min.Y : max.Y)) + (nz * (nz >= 0 ? min.Z : max.Z));

            if (far <= split.Distance)
            {
                pending.Push(split.Back);
            }
            else if (near >= split.Distance)
            {
                pending.Push(split.Front);
            }
            else
            {
                pending.Push(split.Back);
                pending.Push(split.Front);
            }
        }
    }

    /// <summary><see cref="EnumerateLeavesInBox"/>'s nodes still to visit.</summary>
    private static readonly System.Threading.ThreadLocal<Stack<int>> BoxWalk = new(static () => new());

    /// <summary>
    /// The leaves a swept box crosses — <c>CEngineBSPTree::EnumerateLeavesAlongRay</c> with a box (`engine.dll` vtable
    /// <c>0x1803907a8</c> slot 4, <c>FUN_1800daa70</c> → <c>FUN_1800dec70</c>), as a render-to-texture shadow asks
    /// (`BuildShadowLeafList`, `clientshadowmgr.cpp:2263-2278`; finding 107).
    /// </summary>
    /// <param name="start">Where the box's centre starts.</param>
    /// <param name="delta">How far it travels.</param>
    /// <param name="extents">Its half size on each axis.</param>
    /// <param name="into">Where the leaves are appended, in the walk's order.</param>
    /// <remarks>
    /// **The engine's walk, as decompiled**: a solid leaf ends a branch; each plane is pushed out by the box's reach,
    /// Σ|nᵢ·extentᵢ|, plus 1/32; the start and end of the current fraction range are measured against it. Both beyond on
    /// one side: that side alone. Otherwise, if the sweep barely moves across the plane (|start − end| &lt; 1/32) both
    /// sides, front then back, over the same range; else the side it starts on first, over the fraction up to the far
    /// side of the pushed plane, then the other from the near side on, both clamped to 0..1.
    /// </remarks>
    public void EnumerateLeavesAlongSweptBox(
        (float X, float Y, float Z) start,
        (float X, float Y, float Z) delta,
        (float X, float Y, float Z) extents,
        ICollection<int> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (IsEmpty)
        {
            return;
        }

        SweepLeaves(0, start, delta, extents, 0f, 1f, into, NodeCount + LeafCount + 1);
    }

    private const float SweepEpsilon = 0.03125f;

    private int SweepLeaves(
        int node,
        (float X, float Y, float Z) start,
        (float X, float Y, float Z) delta,
        (float X, float Y, float Z) extents,
        float from,
        float to,
        ICollection<int> into,
        int budget)
    {
        while (budget-- > 0)
        {
            if (node < 0)
            {
                int leaf = -node - 1;

                if (Contents(leaf) != ContentsSolid)
                {
                    into.Add(leaf);
                }

                return budget;
            }

            if (Node(node) is not { } split)
            {
                return budget;
            }

            (float nx, float ny, float nz) = (split.NormalX, split.NormalY, split.NormalZ);
            float startDot = (nx * start.X) + (ny * start.Y) + (nz * start.Z);
            float deltaDot = (nx * delta.X) + (ny * delta.Y) + (nz * delta.Z);
            float reach = MathF.Abs(nx * extents.X) + MathF.Abs(ny * extents.Y) + MathF.Abs(nz * extents.Z) + SweepEpsilon;

            float near = ((deltaDot * from) + startDot) - split.Distance;
            float far = ((deltaDot * to) + startDot) - split.Distance;

            if (near > reach && far > reach)
            {
                node = split.Front;
                continue;
            }

            if (near < -reach && far < -reach)
            {
                node = split.Back;
                continue;
            }

            float across = near - far;

            if (MathF.Abs(across) < SweepEpsilon)
            {
                budget = SweepLeaves(split.Front, start, delta, extents, from, to, into, budget);
                node = split.Back;
                continue;
            }

            int first;
            int second;
            float firstEnd;
            float secondStart;

            if (far <= near)
            {
                first = split.Front;
                second = split.Back;
                firstEnd = (near + reach) / across;
                secondStart = (near - reach) / across;
            }
            else
            {
                first = split.Back;
                second = split.Front;
                firstEnd = (near - reach) / across;
                secondStart = (near + reach) / across;
            }

            budget = SweepLeaves(first, start, delta, extents, from, from + (Math.Clamp(firstEnd, 0f, 1f) * (to - from)), into, budget);
            from += Math.Clamp(secondStart, 0f, 1f) * (to - from);
            node = second;
        }

        return budget;
    }

    /// <summary><c>0x180172540</c>: two boxes overlap unless an axis separates them, touching counts.</summary>
    private static bool Overlaps(
        (float X, float Y, float Z) aMin, (float X, float Y, float Z) aMax,
        (float X, float Y, float Z) bMin, (float X, float Y, float Z) bMax) =>
        aMin.X <= bMax.X && bMin.X <= aMax.X &&
        aMin.Y <= bMax.Y && bMin.Y <= aMax.Y &&
        aMin.Z <= bMax.Z && bMin.Z <= aMax.Z;

    /// <summary>How far a box may travel between two points before it meets something solid.</summary>
    /// <param name="fromX">Where the sweep starts, in world units.</param>
    /// <param name="fromY">Where the sweep starts.</param>
    /// <param name="fromZ">Where the sweep starts.</param>
    /// <param name="toX">Where it would end if nothing stopped it.</param>
    /// <param name="toY">Where it would end.</param>
    /// <param name="toZ">Where it would end.</param>
    /// <param name="halfExtent">Half the width of the box being swept; zero for a bare ray.</param>
    /// <returns>The fraction of the way it got, 0 to 1, where 1 means nothing was in the way.</returns>
    /// <remarks>
    /// **A real plane-by-plane clip**, where the two sampled line-of-sight tests this file used to carry
    /// (for the sun and for soundscapes) stepped along the segment and could tunnel through a thin wall. This walks the tree and
    /// splits the segment against each node's plane, so it finds the first solid surface exactly and
    /// answers WHERE, not merely whether.
    ///
    /// **Valve's <c>CM_RecursiveHullCheck</c> shape**, and the box is handled the way Quake-derived
    /// code has always handled it: the plane is pushed out by the box's projection onto its normal,
    /// <c>|halfExtent| · (|nx| + |ny| + |nz|)</c>, so a sweep of a solid box becomes a sweep of a
    /// point against fattened planes.
    ///
    /// **This is an approximation of <c>UTIL_TraceHull</c> and the difference is worth stating.**
    /// Source's collision is brush-based (<c>LUMP_BRUSHES</c>), and the visual BSP tree this walks
    /// is not the collision hull — Quake precomputed one hull per box size and Source does not. So a
    /// corner can be clipped a few units early or late where a brush face and a node plane disagree.
    /// For placing a camera that is a far smaller error than the alternative, which is no clip at
    /// all; for anything that must agree with the server, it is not good enough.
    ///
    /// **One means clear, and that is also the answer for a map with no tree**, matching the two
    /// sampled tests above: a viewer that decided everything was blocked would pin every camera to
    /// its subject, which is a worse failure than occasionally passing through a corner.
    /// </remarks>
    public float Sweep(
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        float halfExtent) =>
        SweepSurface(fromX, fromY, fromZ, toX, toY, toZ, halfExtent).Fraction;

    /// <summary><see cref="Sweep"/>, with the texinfo of the brush side it struck — `trace.surface`.</summary>
    /// <param name="fromX">Where the sweep starts.</param>
    /// <param name="fromY">Where the sweep starts.</param>
    /// <param name="fromZ">Where the sweep starts.</param>
    /// <param name="toX">Where it would end.</param>
    /// <param name="toY">Where it would end.</param>
    /// <param name="toZ">Where it would end.</param>
    /// <param name="halfExtent">Half the box's width; zero for a ray.</param>
    /// <returns>The fraction, and the struck side's texinfo, −1 when nothing was struck or the sweep began inside.</returns>
    /// <remarks>
    /// **The lead side is the one whose plane set the entry fraction** — the latest inward crossing — which is the side
    /// `CM_ClipBoxToBrush` reports the surface of. A bullet's impact decal and effect are chosen by that surface's
    /// material (B415), so the answer has to be the brush side and not a face found another way.
    /// </remarks>
    public (float Fraction, int Texinfo) SweepSurface(
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        float halfExtent)
    {
        BspTrace trace = Trace(fromX, fromY, fromZ, toX, toY, toZ, halfExtent);

        return (trace.Fraction, trace.Texinfo);
    }

    /// <summary><see cref="Sweep"/>, with everything `trace_t` says about what stopped it.</summary>
    /// <param name="fromX">Where the sweep starts.</param>
    /// <param name="fromY">Where the sweep starts.</param>
    /// <param name="fromZ">Where the sweep starts.</param>
    /// <param name="toX">Where it would end.</param>
    /// <param name="toY">Where it would end.</param>
    /// <param name="toZ">Where it would end.</param>
    /// <param name="halfExtent">Half the box's width; zero for a ray.</param>
    /// <returns>The trace; a clear one for a map with no tree.</returns>
    public BspTrace Trace(
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        float halfExtent) =>
        Trace(fromX, fromY, fromZ, toX, toY, toZ, halfExtent, 0);

    /// <summary><see cref="Trace(float, float, float, float, float, float, float)"/> from a submodel's own head node.</summary>
    /// <param name="fromX">Where the sweep starts, in the model's frame.</param>
    /// <param name="fromY">Where the sweep starts.</param>
    /// <param name="fromZ">Where the sweep starts.</param>
    /// <param name="toX">Where it would end.</param>
    /// <param name="toY">Where it would end.</param>
    /// <param name="toZ">Where it would end.</param>
    /// <param name="halfExtent">Half the box's width; zero for a ray.</param>
    /// <param name="headNode">The model's root — 0 for the world, `dmodel_t::headnode` for a brush entity's model.</param>
    /// <returns>The trace.</returns>
    /// <param name="mask">The contents a brush must have to stop it — `MASK_SOLID` unless a caller's engine trace says otherwise.</param>
    /// <remarks>`CM_TransformedBoxTrace( ray, headnode, … )`: a brush entity's model is its own subtree, absent from the world's.</remarks>
    public BspTrace Trace(
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        float halfExtent,
        int headNode,
        int mask = MaskSolid)
    {
        float cube = MathF.Abs(halfExtent);

        return Trace(fromX, fromY, fromZ, toX, toY, toZ, (cube, cube, cube), headNode, mask);
    }

    /// <summary>A box with its own half-extent on each axis — `Ray_t::m_Extents` (`cmodel.h:66`).</summary>
    /// <param name="fromX">Where the box's centre starts.</param>
    /// <param name="fromY">Where the box's centre starts.</param>
    /// <param name="fromZ">Where the box's centre starts.</param>
    /// <param name="toX">Where it would end.</param>
    /// <param name="toY">Where it would end.</param>
    /// <param name="toZ">Where it would end.</param>
    /// <param name="extents">Half the box's size on x, y and z; zero for a ray. A player's is (24, 24, 41).</param>
    /// <param name="headNode">The model's root — 0 for the world.</param>
    /// <param name="mask">The contents a brush must have to stop it.</param>
    /// <returns>The trace; a clear one for a map with no tree.</returns>
    public BspTrace Trace(
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        (float X, float Y, float Z) extents,
        int headNode = 0,
        int mask = MaskSolid) =>
        TraceAlong(fromX, fromY, fromZ, toX - fromX, toY - fromY, toZ - fromZ, extents, headNode, mask);

    /// <summary>
    /// <see cref="Trace(float, float, float, float, float, float, ValueTuple{float, float, float}, int, int)"/> given the ray's own
    /// `m_Delta` rather than an end, as the engine carries it: a caller that moves the start, as a brush entity's frame does, keeps the
    /// delta bit for bit (B681).
    /// </summary>
    /// <param name="fromX">Where the box's centre starts.</param>
    /// <param name="fromY">Where the box's centre starts.</param>
    /// <param name="fromZ">Where the box's centre starts.</param>
    /// <param name="deltaX">`m_Delta`.</param>
    /// <param name="deltaY">`m_Delta`.</param>
    /// <param name="deltaZ">`m_Delta`.</param>
    /// <param name="extents">Half the box's size on x, y and z; zero for a ray.</param>
    /// <param name="headNode">The model's root — 0 for the world.</param>
    /// <param name="mask">The contents a brush must have to stop it.</param>
    /// <returns>The trace; a clear one for a map with no tree.</returns>
    public BspTrace TraceAlong(
        float fromX, float fromY, float fromZ,
        float deltaX, float deltaY, float deltaZ,
        (float X, float Y, float Z) extents,
        int headNode = 0,
        int mask = MaskSolid)
    {
        if (IsEmpty || _leaves.IsEmpty)
        {
            return new BspTrace(1f, -1, default, false);
        }

        (float X, float Y, float Z) reach = (MathF.Abs(extents.X), MathF.Abs(extents.Y), MathF.Abs(extents.Z));

        // `Ray_t::Init`'s `m_IsRay`: extents under 1e-6 squared are a point, which takes the point walk and the point clip (B681).
        bool point = (reach.X * reach.X) + (reach.Y * reach.Y) + (reach.Z * reach.Z) < 1e-6f;

        if (point)
        {
            reach = default;
        }

        // `FUN_18016a370` traces from the start to `start + delta`.
        float toX = fromX + deltaX;
        float toY = fromY + deltaY;
        float toZ = fromZ + deltaZ;

        TraceHit hit = new() { Fraction = 1f, Texinfo = -1, Mask = mask, IsPoint = point, Delta = (deltaX, deltaY, deltaZ) };
        (hit.Checks, hit.Check) = NextCheck(_brushes.Length / BrushStride);

        // `m_IsSwept`: a ray of no length goes to `FUN_18016c5d0`, which asks what the box is in, not what it meets.
        if ((deltaX * deltaX) + (deltaY * deltaY) + (deltaZ * deltaZ) is 0f && HasBrushes)
        {
            InBox(headNode, fromX, fromY, fromZ, reach, ref hit);

            return new BspTrace(
                hit.Fraction, hit.Texinfo, (hit.NormalX, hit.NormalY, hit.NormalZ), hit.AllSolid, hit.Distance,
                StartSolid: hit.StartSolid,
                FractionLeftSolid: hit.FractionLeftSolid);
        }

        Descend(
            headNode, 0f, 1f,
            fromX, fromY, fromZ,
            toX, toY, toZ,
            fromX, fromY, fromZ,
            toX, toY, toZ,
            reach,
            ref hit,
            0);

        return new BspTrace(
            hit.Fraction, hit.Texinfo, (hit.NormalX, hit.NormalY, hit.NormalZ), hit.AllSolid, hit.Distance,
            StartSolid: hit.StartSolid,
            FractionLeftSolid: hit.FractionLeftSolid);
    }

    [ThreadStatic]
    private static int[]? t_checks;

    [ThreadStatic]
    private static int t_check;

    /// <summary>The engine's per-trace check count over brushes, kept per thread since traces run on several.</summary>
    private static (int[] Checks, int Check) NextCheck(int brushes)
    {
        if (t_checks is null || t_checks.Length < brushes)
        {
            t_checks = new int[Math.Max(brushes, 1)];
            t_check = 0;
        }

        if (++t_check == int.MaxValue)
        {
            Array.Clear(t_checks);
            t_check = 1;
        }

        return (t_checks, t_check);
    }

    /// <summary>How far a box reaches along a plane's normal: `|ex·nx| + |ey·ny| + |ez·nz|`.</summary>
    /// <remarks>
    /// Quake 2's `CM_RecursiveHullCheck` and `CM_ClipBoxToBrush` (`qcommon/cmodel.c`), the ancestor of `engine/cmodel.cpp`,
    /// which the SDK does not publish. *Interpolated to Source.* **A cube keeps the old expression**, `h·(|nx|+|ny|+|nz|)`,
    /// so every caller that sweeps one gets the bit-identical fraction it got before; the per-axis sum rounds differently.
    /// </remarks>
    /// <param name="extents">Half the box's size on each axis.</param>
    /// <param name="normalX">The plane's normal.</param>
    /// <param name="normalY">The plane's normal.</param>
    /// <param name="normalZ">The plane's normal.</param>
    /// <returns>The distance the plane is pushed out by.</returns>
    public static float Support((float X, float Y, float Z) extents, float normalX, float normalY, float normalZ) =>
        BitConverter.SingleToInt32Bits(extents.X) == BitConverter.SingleToInt32Bits(extents.Y) &&
        BitConverter.SingleToInt32Bits(extents.Y) == BitConverter.SingleToInt32Bits(extents.Z)
            ? extents.X * (MathF.Abs(normalX) + MathF.Abs(normalY) + MathF.Abs(normalZ))
            : (extents.X * MathF.Abs(normalX)) + (extents.Y * MathF.Abs(normalY)) + (extents.Z * MathF.Abs(normalZ));

    /// <summary>Where a sweep has got to, and the side it struck.</summary>
    /// <remarks>`AllSolid` is set by any brush the sweep starts inside and leaves at or before 0, or never.</remarks>
    private struct TraceHit
    {
        public float Fraction;
        public int Texinfo;
        public float NormalX;
        public float NormalY;
        public float NormalZ;
        public float Distance;
        public bool AllSolid;
        public bool StartSolid;
        public float FractionLeftSolid;

        /// <summary>`m_ispoint`: a ray with no extents, which skips bevels and keeps the left-solid rule (B681).</summary>
        public bool IsPoint;

        /// <summary>This thread's check stamps and this trace's count.</summary>
        public int[] Checks;
        public int Check;

        /// <summary>`m_Delta`, which the slab clip divides by, carried rather than taken again from an end.</summary>
        public (float X, float Y, float Z) Delta;

        /// <summary>The contents a brush must have to be clipped against.</summary>
        public int Mask;
    }

    /// <summary>One step of <see cref="Sweep"/>: clip the segment against this node's plane.</summary>
    /// <remarks>
    /// **Both sides are visited in near-to-far order**, which is what makes the FIRST solid surface
    /// the one reported rather than the last. A version that recursed in tree order would find some
    /// surface and have no way to know whether something nearer had been skipped.
    ///
    /// The depth bound is a corruption check, not a feature limit: a malformed tree can otherwise
    /// recurse until the stack ends, and this project opens files it did not write.
    /// </remarks>
    private void Descend(
        int node, float startFraction, float endFraction,
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        float wholeFromX, float wholeFromY, float wholeFromZ,
        float wholeToX, float wholeToY, float wholeToZ,
        (float X, float Y, float Z) extents,
        ref TraceHit hit,
        int depth)
    {
        // Quake 2's `if (trace_trace.fraction <= p1f) return;` (cmodel.c:1239), *interpolated to Source*: once an entry inside
        // the epsilon has set 0, no further leaf is clipped, so a brush there the sweep starts inside is not seen.
        if (depth > MaximumTreeDepth || startFraction >= hit.Fraction)
        {
            return;
        }

        if (node < 0)
        {
            int leaf = -node - 1;
            int at = leaf * _leafStride;

            ReadOnlySpan<byte> leaves = _leaves.Span;

            if (at < 0 || at + 4 > leaves.Length)
            {
                return;
            }

            // **Brushes when the map has them, which is Valve's own trace** — `CM_TraceToLeaf`
            // walks the leaf's brushes and `CM_ClipBoxToBrush` clips against each one's planes.
            // **The WHOLE ray, not this sub-segment, and that distinction is the bug that made
            // this path find nothing.** `CM_TraceToLeaf` clips the entire trace against a leaf's
            // brushes; the tree walk exists only to choose WHICH brushes are worth testing.
            //
            // Handing it the split piece is subtly self-defeating: by the time the walk reaches the
            // solid leaf, that piece already begins inside the floor brush, so every plane answers
            // "inside, continue", no entry is ever found, and the sweep reports clear. The brushes
            // are found correctly and the arithmetic is right; only the segment was wrong.
            if (HasBrushes)
            {
                ClipToLeafBrushes(
                    leaf,
                    wholeFromX, wholeFromY, wholeFromZ,
                    wholeToX, wholeToY, wholeToZ,
                    extents,
                    ref hit);

                return;
            }

            // **Fallback for a map or fixture with no collision lumps**, and it is an approximation:
            // it stops at the node plane bounding the solid rather than at the brush inside it. The
            // near end of the span is reported, because a solid leaf entered at fraction f means
            // everything past f is inside.
            if ((BinaryPrimitives.ReadInt32LittleEndian(leaves[at..]) & hit.Mask) != 0 &&
                startFraction < hit.Fraction)
            {
                hit.Fraction = startFraction;
                hit.Texinfo = -1;
            }

            return;
        }

        ReadOnlySpan<byte> nodes = _nodes.Span;
        ReadOnlySpan<byte> planes = _planes.Span;

        int nodeAt = node * NodeStride;

        if (nodeAt < 0 || nodeAt + NodeStride > nodes.Length)
        {
            return;
        }

        int planeAt = BinaryPrimitives.ReadInt32LittleEndian(nodes[nodeAt..]) * PlaneStride;

        if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
        {
            return;
        }

        int front = BinaryPrimitives.ReadInt32LittleEndian(nodes[(nodeAt + 4)..]);
        int back = BinaryPrimitives.ReadInt32LittleEndian(nodes[(nodeAt + 8)..]);

        // **`FUN_180169100`** (B681): an axial plane reads the coordinate and the box's own extent on its axis; any other, the dot
        // product (y first, as the engine sums it) and the box's reach `|nx·ex| + |ny·ey| + |nz·ez|`.
        (float startSide, float endSide, float offset) = Sides(planes, planeAt, fromX, fromY, fromZ, toX, toY, toZ, extents);

        if (startSide > offset && endSide > offset)
        {
            Descend(front, startFraction, endFraction, fromX, fromY, fromZ, toX, toY, toZ, wholeFromX, wholeFromY, wholeFromZ, wholeToX, wholeToY, wholeToZ, extents, ref hit, depth + 1);
            return;
        }

        if (startSide < -offset && endSide < -offset)
        {
            Descend(back, startFraction, endFraction, fromX, fromY, fromZ, toX, toY, toZ, wholeFromX, wholeFromY, wholeFromZ, wholeToX, wholeToY, wholeToZ, extents, ref hit, depth + 1);
            return;
        }

        // Straddles: the near side runs to its own fraction and the far side starts at its own, each pushed past the crossing by the
        // offset and the epsilon, so the two overlap. Parallel to the plane: the whole of it near, then the whole of it far.
        int near = front;
        int far = back;
        float nearEnd = 1f;
        float farStart = 0f;

        if (endSide <= startSide)
        {
            if (startSide > endSide)
            {
                float over = 1f / (startSide - endSide);
                farStart = (startSide - offset - DistanceEpsilon) * over;
                nearEnd = (offset + startSide + DistanceEpsilon) * over;
            }
        }
        else
        {
            (near, far) = (back, front);
            float over = 1f / (startSide - endSide);
            farStart = (offset + startSide + DistanceEpsilon) * over;
            nearEnd = (startSide - offset - DistanceEpsilon) * over;
        }

        nearEnd = Unit(nearEnd);
        Descend(
            near, startFraction, ((endFraction - startFraction) * nearEnd) + startFraction,
            fromX, fromY, fromZ,
            ((toX - fromX) * nearEnd) + fromX, ((toY - fromY) * nearEnd) + fromY, ((toZ - fromZ) * nearEnd) + fromZ,
            wholeFromX, wholeFromY, wholeFromZ, wholeToX, wholeToY, wholeToZ, extents, ref hit, depth + 1);

        farStart = Unit(farStart);
        Descend(
            far, ((endFraction - startFraction) * farStart) + startFraction, endFraction,
            ((toX - fromX) * farStart) + fromX, ((toY - fromY) * farStart) + fromY, ((toZ - fromZ) * farStart) + fromZ,
            toX, toY, toZ,
            wholeFromX, wholeFromY, wholeFromZ, wholeToX, wholeToY, wholeToZ, extents, ref hit, depth + 1);
    }

    /// <summary>`if ( f &lt;= 0 ) f = 0; if ( 1 &lt;= f ) f = 1;` in the engine's order.</summary>
    private static float Unit(float value)
    {
        if (value <= 0f)
        {
            value = 0f;
        }

        return value >= 1f ? 1f : value;
    }

    /// <summary>Two points' distances past a node's plane and the box's reach along it, as `FUN_180169100` and `FUN_18016c5d0` take them.</summary>
    private static (float Start, float End, float Offset) Sides(
        ReadOnlySpan<byte> planes,
        int planeAt,
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        (float X, float Y, float Z) extents)
    {
        float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
        float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
        float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
        float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);
        int type = planes[planeAt + 16];

        return type switch
        {
            0 => (fromX - distance, toX - distance, extents.X),
            1 => (fromY - distance, toY - distance, extents.Y),
            2 => (fromZ - distance, toZ - distance, extents.Z),
            _ => (
                (normalY * fromY) + (normalX * fromX) + (normalZ * fromZ) - distance,
                (normalY * toY) + (normalX * toX) + (normalZ * toZ) - distance,
                MathF.Abs(normalX * extents.X) + MathF.Abs(normalY * extents.Y) + MathF.Abs(normalZ * extents.Z)),
        };
    }

    /// <summary>
    /// `FUN_18016c5d0`, a ray of no length (B681): every leaf a box one unit larger than the ray's touches, in the engine's order, and in
    /// each the brushes the box is inside. **If every leaf it reached is `CONTENTS_SOLID`, the answer is `allsolid` whatever the mask.**
    /// </summary>
    private void InBox(int headNode, float x, float y, float z, (float X, float Y, float Z) extents, ref TraceHit hit)
    {
        ReadOnlySpan<byte> nodes = _nodes.Span;
        ReadOnlySpan<byte> planes = _planes.Span;
        ReadOnlySpan<byte> leaves = _leaves.Span;
        (float X, float Y, float Z) grown = (extents.X + 1f, extents.Y + 1f, extents.Z + 1f);
        const int Most = 1024;
        Span<int> queued = stackalloc int[Most];
        List<int> found = [];
        int head = 0;
        int tail = 0;
        int node = headNode;

        while (true)
        {
            while (node >= 0)
            {
                int nodeAt = node * NodeStride;
                int planeAt = nodeAt + NodeStride <= nodes.Length ? BinaryPrimitives.ReadInt32LittleEndian(nodes[nodeAt..]) * PlaneStride : -1;

                if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
                {
                    return;
                }

                float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
                float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
                float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
                float side = (normalY * y) + (normalX * x) + (normalZ * z) - BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);
                float reach = MathF.Abs(normalX * grown.X) + MathF.Abs(normalY * grown.Y) + MathF.Abs(normalZ * grown.Z);
                int front = BinaryPrimitives.ReadInt32LittleEndian(nodes[(nodeAt + 4)..]);
                int back = BinaryPrimitives.ReadInt32LittleEndian(nodes[(nodeAt + 8)..]);

                if (side >= reach)
                {
                    node = front;
                }
                else
                {
                    if (-reach <= side)
                    {
                        queued[tail] = front;
                        tail = (tail + 1) & (Most - 1);
                    }

                    node = back;
                }
            }

            if (found.Count < Most)
            {
                found.Add(-node - 1);
            }

            if (head == tail)
            {
                break;
            }

            node = queued[head];
            head = (head + 1) & (Most - 1);
        }

        bool open = false;

        foreach (int leaf in found)
        {
            int at = leaf * _leafStride;

            if (at < 0 || at + 4 > leaves.Length)
            {
                return;
            }

            if ((BinaryPrimitives.ReadInt32LittleEndian(leaves[at..]) & ContentsSolid) == 0)
            {
                open = true;
            }

            InLeaf(leaf, x, y, z, extents, ref hit);

            if (hit.AllSolid)
            {
                break;
            }
        }

        if (!open)
        {
            hit.AllSolid = true;
            hit.StartSolid = true;
            hit.Fraction = 0f;
            hit.FractionLeftSolid = 1f;
        }
    }

    /// <summary>`FUN_18016c0a0` and `FUN_18016bec0`: the brushes of one leaf the box is inside, each once a trace, stopping at fraction 0.</summary>
    private void InLeaf(int leaf, float x, float y, float z, (float X, float Y, float Z) extents, ref TraceHit hit)
    {
        ReadOnlySpan<byte> leaves = _leaves.Span;
        ReadOnlySpan<byte> leafBrushes = _leafBrushes.Span;
        ReadOnlySpan<byte> brushes = _brushes.Span;
        ReadOnlySpan<byte> brushSides = _brushSides.Span;
        ReadOnlySpan<byte> planes = _planes.Span;
        int leafAt = leaf * _leafStride;

        if (leafAt + LeafBrushCountOffset + 2 > leaves.Length)
        {
            return;
        }

        int first = BinaryPrimitives.ReadUInt16LittleEndian(leaves[(leafAt + LeafFirstBrushOffset)..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(leaves[(leafAt + LeafBrushCountOffset)..]);

        for (int each = 0; each < count; each++)
        {
            int indexAt = (first + each) * 2;

            if (indexAt + 2 > leafBrushes.Length)
            {
                return;
            }

            int brush = BinaryPrimitives.ReadUInt16LittleEndian(leafBrushes[indexAt..]);
            int brushAt = brush * BrushStride;

            if (brushAt + BrushStride > brushes.Length || hit.Checks[brush] == hit.Check)
            {
                continue;
            }

            hit.Checks[brush] = hit.Check;

            int firstSide = BinaryPrimitives.ReadInt32LittleEndian(brushes[brushAt..]);
            int sides = BinaryPrimitives.ReadInt32LittleEndian(brushes[(brushAt + 4)..]);
            int contents = BinaryPrimitives.ReadInt32LittleEndian(brushes[(brushAt + 8)..]);

            if ((contents & hit.Mask) == 0)
            {
                continue;
            }

            bool inside;

            if (Boxes[brush] is { } box)
            {
                // Overlap of the box and the brush, touching included: a strict `max < min` on any axis is apart.
                inside = !(Math.Min(box.Max.X, x + extents.X) < Math.Max(box.Min.X, x - extents.X) ||
                           Math.Min(box.Max.Y, y + extents.Y) < Math.Max(box.Min.Y, y - extents.Y) ||
                           Math.Min(box.Max.Z, z + extents.Z) < Math.Max(box.Min.Z, z - extents.Z));
            }
            else if (sides > 0)
            {
                inside = true;

                // Every side, bevels too: the box's corner nearest each plane, against it.
                for (int side = 0; side < sides && inside; side++)
                {
                    int sideAt = (firstSide + side) * BrushSideStride;
                    int planeAt = sideAt + BrushSideStride <= brushSides.Length
                        ? BinaryPrimitives.ReadUInt16LittleEndian(brushSides[sideAt..]) * PlaneStride
                        : -1;

                    if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
                    {
                        return;
                    }

                    float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
                    float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
                    float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
                    float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);
                    float cornerX = normalX >= 0f ? -extents.X : extents.X;
                    float cornerY = normalY >= 0f ? -extents.Y : extents.Y;
                    float cornerZ = normalZ >= 0f ? -extents.Z : extents.Z;
                    float pushed = distance - ((normalY * cornerY) + (normalX * cornerX) + (normalZ * cornerZ));

                    inside = (normalX * x) + (normalY * y) + (normalZ * z) - pushed <= 0f;
                }
            }
            else
            {
                continue;
            }

            if (inside)
            {
                hit.AllSolid = true;
                hit.StartSolid = true;
                hit.Fraction = 0f;
                hit.FractionLeftSolid = 1f;
                return;
            }
        }
    }

    /// <summary>How deep the tree walk may go before the tree is treated as malformed.</summary>
    private const int MaximumTreeDepth = 256;

    /// <summary>Bytes per <c>dbrush_t</c>: <c>firstside</c>, <c>numsides</c>, <c>contents</c>.</summary>
    private const int BrushStride = 12;

    /// <summary>Bytes per <c>dbrushside_t</c>: <c>planenum</c>, <c>texinfo</c>, <c>dispinfo</c>, <c>bevel</c>.</summary>
    private const int BrushSideStride = 8;

    /// <summary>Byte offset of <c>firstleafbrush</c> in <c>dleaf_t</c>.</summary>
    /// <remarks>
    /// contents 0, cluster 4, the area/flags bitfield 6, mins 8, maxs 14, firstleafface 20,
    /// numleaffaces 22 — which is why the face pair above reads at 20 and 22.
    /// </remarks>
    private const int LeafFirstBrushOffset = 24;

    /// <summary>Byte offset of <c>numleafbrushes</c>.</summary>
    private const int LeafBrushCountOffset = 26;

    /// <summary>Valve's <c>DIST_EPSILON</c>: the gap a trace stops short by.</summary>
    /// <remarks>
    /// <c>#define DIST_EPSILON 0.03125f</c> — a thirty-second of a unit, "keeps the endpoints from
    /// being exactly on a surface", because a point resting exactly in a plane is ambiguous to every
    /// later test that asks which side it is on.
    /// </remarks>
    private const float DistanceEpsilon = 0.03125f;

    /// <summary>Clips a sweep against every solid brush in one leaf.</summary>
    /// <remarks>
    /// **Valve's <c>CM_ClipBoxToBrush</c>**, which is the whole of Source's collision against world
    /// geometry. A brush is a CONVEX volume, so the sweep is inside it only between the last plane
    /// it enters and the first it leaves; if it leaves before it enters, it missed.
    ///
    /// <code>
    ///   d1 = DotProduct( p1, plane->normal ) - dist;
    ///   d2 = DotProduct( p2, plane->normal ) - dist;
    ///   if (d1 > 0 &amp;&amp; d2 > 0) return;         // in front of this plane throughout: no hit
    ///   if (d1 &lt;= 0 &amp;&amp; d2 &lt;= 0) continue;    // inside this plane throughout: says nothing
    ///   if (d1 > d2)  … entering: f = max(d1 - ε, 0) / (d1 - d2), keep the LATEST, first side on a tie …
    ///   else          … leaving:  f = (d1 + ε) / (d1 - d2), keep the EARLIEST …
    /// </code>
    ///
    /// **Read in decompile on build 11191711** (B681): the leaf loops `FUN_1801694a0` (a point) and `FUN_1801698a0` (a box), the
    /// plane clips `FUN_1801686b0` and `FUN_180168a00`, and the box-brush slab clip `FUN_18016d670`. They replace a form interpolated
    /// from `collisionutils.cpp`'s `IntersectRayWithBox` (B604), which differed from all three on a start inside.
    ///
    /// **The box is folded into the plane distance**, not into the geometry: <c>dist</c> is pushed
    /// out by the box's projection onto the normal, so a swept box becomes a swept point. That is
    /// the same trick as the node walk above, applied to the surface the engine actually collides
    /// with rather than to a partition plane.
    ///
    /// **Only brushes whose contents are solid**, so a trace passes through triggers, water and
    /// clip volumes meant for players rather than cameras — mirroring the engine's content mask.
    /// </remarks>
    private void ClipToLeafBrushes(
        int leaf,
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        (float X, float Y, float Z) extents,
        ref TraceHit hit)
    {
        ReadOnlySpan<byte> leaves = _leaves.Span;

        int leafAt = leaf * _leafStride;

        if (leafAt < 0 || leafAt + LeafBrushCountOffset + 2 > leaves.Length)
        {
            return;
        }

        int first = BinaryPrimitives.ReadUInt16LittleEndian(leaves[(leafAt + LeafFirstBrushOffset)..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(leaves[(leafAt + LeafBrushCountOffset)..]);

        ReadOnlySpan<byte> leafBrushes = _leafBrushes.Span;
        ReadOnlySpan<byte> brushes = _brushes.Span;
        int[] checks = hit.Checks;
        int check = hit.Check;

        for (int each = 0; each < count; each++)
        {
            int indexAt = (first + each) * 2;

            if (indexAt < 0 || indexAt + 2 > leafBrushes.Length)
            {
                return;
            }

            int brush = BinaryPrimitives.ReadUInt16LittleEndian(leafBrushes[indexAt..]);
            int brushAt = brush * BrushStride;

            if (brushAt < 0 || brushAt + BrushStride > brushes.Length)
            {
                continue;
            }

            // **Each brush once a trace**: `FUN_1801698a0`/`FUN_1801694a0` stamp the trace's check count on it. A brush in two
            // leaves is not clipped twice, which matters since a start inside one can put back a hit another made (B681).
            if (checks[brush] == check)
            {
                continue;
            }

            checks[brush] = check;

            int firstSide = BinaryPrimitives.ReadInt32LittleEndian(brushes[brushAt..]);
            int sides = BinaryPrimitives.ReadInt32LittleEndian(brushes[(brushAt + 4)..]);
            int contents = BinaryPrimitives.ReadInt32LittleEndian(brushes[(brushAt + 8)..]);

            // Of what the mask asks, nothing but opaque, under a mask that passes what is opaque and not drawn: any side of it with `SURF_NODRAW` and
            // it is passed (engine.dll `0x1801694a0`, a line's, and `0x1801698a0`, a box's; `CONTENTS_IGNORE_NODRAW_OPAQUE`, `bspflags.h:50`).
            int asked = contents & hit.Mask;

            if (asked == 0 || (asked == ContentsOpaque && (hit.Mask & IgnoreNoDrawOpaque) != 0 && HasNoDrawSide(firstSide, sides)))
            {
                continue;
            }

            // A box brush (`FUN_18016e7e0`: six sides, every plane axial) takes the slab clip; any other brush with sides, the planes.
            if (Boxes[brush] is { } box)
            {
                ClipToBox(box, fromX, fromY, fromZ, extents, ref hit);
            }
            else if (sides > 0)
            {
                ClipToBrush(firstSide, sides, fromX, fromY, fromZ, toX, toY, toZ, extents, ref hit);
            }

            // `if ( trace.fraction == 0 ) return;` after every brush: a later brush in this leaf is not clipped (B681).
            if (hit.Fraction <= 0f)
            {
                return;
            }
        }
    }

    /// <summary>Whether a side of a brush has `SURF_NODRAW`; one of no texinfo has no flags.</summary>
    private bool HasNoDrawSide(int firstSide, int sides)
    {
        ReadOnlySpan<byte> brushSides = _brushSides.Span;
        ReadOnlySpan<byte> texinfo = _texinfo.Span;

        for (int side = 0; side < sides; side++)
        {
            int sideAt = (firstSide + side) * BrushSideStride;

            if (sideAt < 0 || sideAt + BrushSideStride > brushSides.Length)
            {
                return false;
            }

            int flagsAt = (BinaryPrimitives.ReadInt16LittleEndian(brushSides[(sideAt + 2)..]) * TexinfoStride) + TexinfoFlagsOffset;

            if (flagsAt >= TexinfoFlagsOffset && flagsAt + 4 <= texinfo.Length &&
                (BinaryPrimitives.ReadInt32LittleEndian(texinfo[flagsAt..]) & (int)SurfaceProperties.NoDraw) != 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Bytes per <c>texinfo_t</c>, and where its <c>flags</c> are: past two vectors of four floats for each of texture and lightmap.</summary>
    private const int TexinfoStride = 72, TexinfoFlagsOffset = 64;

    /// <summary>Clips a sweep against one convex brush.</summary>
    private void ClipToBrush(
        int firstSide, int sides,
        float fromX, float fromY, float fromZ,
        float toX, float toY, float toZ,
        (float X, float Y, float Z) extents,
        ref TraceHit hit)
    {
        ReadOnlySpan<byte> brushSides = _brushSides.Span;
        ReadOnlySpan<byte> planes = _planes.Span;
        bool point = hit.IsPoint;

        float enters = EnterUnset;
        float leaves = 1f;
        int leadTexinfo = -1;
        (float X, float Y, float Z) leadNormal = default;
        float leadDistance = 0f;
        bool startsOut = false;
        bool getsOut = false;

        for (int side = 0; side < sides; side++)
        {
            int sideAt = (firstSide + side) * BrushSideStride;

            if (sideAt < 0 || sideAt + BrushSideStride > brushSides.Length)
            {
                return;
            }

            // **A point skips a bevel** (`FUN_1801686b0`, `side + 10`, which `FUN_18016e7e0` sets from the lump's `bevel` and
            // `thin` together, `*(short*)(lump + 6) != 0`); a box does not (`FUN_180168a00`).
            if (point && BinaryPrimitives.ReadUInt16LittleEndian(brushSides[(sideAt + 6)..]) != 0)
            {
                continue;
            }

            int planeAt = BinaryPrimitives.ReadUInt16LittleEndian(brushSides[sideAt..]) * PlaneStride;

            if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
            {
                return;
            }

            float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
            float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
            float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
            float planeDistance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);

            // A box pushes the plane out by `|nx·ex| + |ny·ey| + |nz·ez|`, summed in that order before the distance; a point by nothing.
            float distance = point
                ? planeDistance
                : MathF.Abs(normalX * extents.X) + MathF.Abs(normalY * extents.Y) + MathF.Abs(normalZ * extents.Z) + planeDistance;

            float start = (normalX * fromX) + (normalY * fromY) + (normalZ * fromZ) - distance;
            float end = (normalX * toX) + (normalY * toY) + (normalZ * toZ) - distance;

            if (start <= 0f)
            {
                // Inside this plane throughout: it bounds nothing.
                if (end <= 0f)
                {
                    continue;
                }

                getsOut = true;
            }
            else
            {
                startsOut = true;

                // In front of this plane for the whole sweep: a convex volume cannot be entered at all.
                if (end > 0f)
                {
                    return;
                }
            }

            // The engine multiplies by the reciprocal, not divides.
            float over = 1f / (start - end);

            if (start <= end)
            {
                // Leaving: the EARLIEST, keeping the earlier on a tie.
                float leaving = (start + DistanceEpsilon) * over;
                leaves = leaves <= leaving ? leaves : leaving;
            }
            else
            {
                // Entering: the LATEST, the numerator clamped at 0 before the compare, keeping the earlier side on a tie.
                float entering = MathF.Max(start - DistanceEpsilon, 0f) * over;

                if (entering > enters)
                {
                    enters = entering;
                    leadTexinfo = BinaryPrimitives.ReadInt16LittleEndian(brushSides[(sideAt + 2)..]);
                    leadNormal = (normalX, normalY, normalZ);
                    leadDistance = planeDistance;
                }
            }
        }

        // **A point that starts out but enters before it left a solid already counts as starting inside**: `fractionleftsolid - enter
        // <= 0` is the point clip's extra test (`FUN_1801686b0`); the box clip has none.
        if (startsOut && (!point || hit.FractionLeftSolid - enters <= 0f))
        {
            if (leaves <= enters || enters <= EnterUnset || hit.Fraction <= enters)
            {
                return;
            }

            hit.Fraction = MathF.Max(enters, 0f);
            hit.Texinfo = leadTexinfo;
            (hit.NormalX, hit.NormalY, hit.NormalZ) = leadNormal;
            hit.Distance = leadDistance;
            return;
        }

        StartedInside(getsOut, leaves, ref hit);
    }

    /// <summary>`-99999`: the entry before any side set one.</summary>
    private const float EnterUnset = -99999f;

    /// <summary>
    /// A trace that begins inside a brush (B681): `startsolid`, and either `allsolid` at fraction 0, or `fractionleftsolid` — and a hit at or
    /// before where it left the solid is taken back, fraction 1 and the empty surface.
    /// </summary>
    /// <remarks>
    /// **Read in decompile**, build 11191711: `FUN_1801686b0` (point) and `FUN_180168a00` (box) end alike. It does NOT stop the trace: the
    /// fraction is left where it was unless a hit inside the solid is undone. So a ray from inside a wall it leaves reaches whatever is past.
    /// </remarks>
    private static void StartedInside(bool getsOut, float leaves, ref TraceHit hit)
    {
        hit.StartSolid = true;

        if (!getsOut)
        {
            hit.AllSolid = true;
            hit.Fraction = 0f;
            hit.FractionLeftSolid = 1f;
            return;
        }

        // `leave != 1.0`: an exit never set is the 1 it started at, and keeps `fractionleftsolid` as it was.
        if (leaves is not 1f)
        {
            TakeBackInside(leaves, ref hit);
        }
    }

    /// <summary>`if ( t > fractionleftsolid ) { fractionleftsolid = t; if ( fraction &lt;= t ) { fraction = 1; surface = empty; } }`.</summary>
    private static void TakeBackInside(float leaves, ref TraceHit hit)
    {
        if (leaves > hit.FractionLeftSolid)
        {
            hit.FractionLeftSolid = leaves;

            if (hit.Fraction <= leaves)
            {
                hit.Fraction = 1f;
                hit.Texinfo = -1;
            }
        }
    }

    /// <summary>Clips a sweep against a box brush: `FUN_18016d670`, the slab test the engine runs on every six-sided axial brush.</summary>
    /// <remarks>
    /// **Read in decompile**, build 11191711, and it is not the plane clip in another form. Which axes the sweep crosses, and whether it
    /// touches at all, are decided WITHOUT the epsilon; only the reported entry and exit take it. A start inside the epsilon of a face, moving
    /// out, leaves before 0 and so misses here, where the plane clip would call it a start inside. `allsolid` is an exit at or past 1, not
    /// "no side left". The face reported is the axis of the latest entry; on a tie z wins, then y over x (x only when y is strictly less).
    /// </remarks>
    private static void ClipToBox(
        in BoxBrush box,
        float fromX, float fromY, float fromZ,
        (float X, float Y, float Z) extents,
        ref TraceHit hit)
    {
        Span<float> delta = [hit.Delta.X, hit.Delta.Y, hit.Delta.Z];
        Span<float> start = [fromX, fromY, fromZ];
        Span<float> reach = [extents.X, extents.Y, extents.Z];
        Span<float> mins = [box.Min.X, box.Min.Y, box.Min.Z];
        Span<float> maxs = [box.Max.X, box.Max.Y, box.Max.Z];

        float firstOut = float.MaxValue;
        float lastIn = float.MinValue;
        Span<bool> crosses = stackalloc bool[3];
        bool startsOut = false;

        for (int axis = 0; axis < 3; axis++)
        {
            float low = mins[axis] - start[axis] - reach[axis];
            float high = maxs[axis] - start[axis] + reach[axis];
            bool startOutLow = low > 0f;
            bool endOutLow = delta[axis] < low;
            bool startOutHigh = high < 0f;
            bool endOutHigh = delta[axis] > high;

            if ((startOutLow && endOutLow) || (startOutHigh && endOutHigh))
            {
                return;
            }

            startsOut |= startOutLow || startOutHigh;
            crosses[axis] = (startOutLow ^ endOutLow) || (startOutHigh ^ endOutHigh);

            if (crosses[axis])
            {
                float over = Over(delta[axis]);
                float near = low * over;
                float far = high * over;

                firstOut = Math.Min(firstOut, Math.Max(near, far));
                lastIn = Math.Max(lastIn, Math.Min(near, far));
            }
        }

        if (Math.Max(lastIn, 0f) > Math.Min(firstOut, 1f))
        {
            return;
        }

        // Again with the epsilon, which is what is reported.
        firstOut = float.MaxValue;
        Span<float> entries = [float.MinValue, float.MinValue, float.MinValue];
        Span<bool> lowFace = stackalloc bool[3];

        for (int axis = 0; axis < 3; axis++)
        {
            if (!crosses[axis])
            {
                continue;
            }

            float over = Over(delta[axis]);
            float near = (mins[axis] - start[axis] - reach[axis] - DistanceEpsilon) * over;
            float far = (maxs[axis] - start[axis] + reach[axis] + DistanceEpsilon) * over;

            lowFace[axis] = near <= far;
            entries[axis] = Math.Min(near, far);
            firstOut = Math.Min(firstOut, Math.Max(near, far));
        }

        int face = entries[1] < entries[0] ? 0 : 1;

        if (entries[2] >= Math.Max(entries[0], entries[1]))
        {
            face = 2;
        }
        float enters = Math.Max(Math.Max(Math.Max(entries[0], entries[1]), entries[2]), 0f);
        float leaves = Math.Min(firstOut, 1f);

        if (enters > leaves)
        {
            return;
        }

        if (!startsOut || (hit.IsPoint && enters < hit.FractionLeftSolid))
        {
            hit.StartSolid = true;

            if (leaves < 1f)
            {
                TakeBackInside(leaves, ref hit);
            }
            else
            {
                hit.AllSolid = true;
                hit.Fraction = 0f;
            }

            return;
        }

        if (enters < hit.Fraction)
        {
            hit.Fraction = enters;
            hit.NormalX = hit.NormalY = hit.NormalZ = 0f;

            if (lowFace[face])
            {
                hit.Distance = -mins[face];
                SetAxis(ref hit, face, -1f);
                hit.Texinfo = box.Texinfo[face];
            }
            else
            {
                hit.Distance = maxs[face];
                SetAxis(ref hit, face, 1f);
                hit.Texinfo = box.Texinfo[face + 3];
            }
        }
    }

    /// <summary>`m_invDelta`: `1 / d`, or `FLT_MAX` where `d` is 0 (`FUN_18016a370`).</summary>
    private static float Over(float delta) => delta == 0f ? float.MaxValue : 1f / delta;

    private static void SetAxis(ref TraceHit hit, int axis, float value)
    {
        switch (axis)
        {
            case 0:
                hit.NormalX = value;
                break;
            case 1:
                hit.NormalY = value;
                break;
            default:
                hit.NormalZ = value;
                break;
        }
    }

    /// <summary>A box brush: `FUN_1801705c0`'s mins, maxs and a texinfo per face, mins faces then maxs faces.</summary>
    private readonly record struct BoxBrush((float X, float Y, float Z) Min, (float X, float Y, float Z) Max, int[] Texinfo);

    /// <summary>Each brush's box, or null for one the planes clip: built once, as `CollisionBSPData_LoadBrushSides` converts at load.</summary>
    private BoxBrush?[] Boxes => _boxes ??= BuildBoxes();

    private BoxBrush?[]? _boxes;

    /// <summary>
    /// `FUN_18016e7e0`: a brush whose sides are six, every plane's `type` at most 2 (axial), becomes a box. **So does one of none**, whose
    /// count of axial sides, 0, equals its side count; it is then built from the six sides at its `firstside`, read as the engine reads them.
    /// `FUN_1801705c0` keeps a face only where the normal's own axis is exactly 1 or -1.
    /// </summary>
    private BoxBrush?[] BuildBoxes()
    {
        ReadOnlySpan<byte> brushes = _brushes.Span;
        ReadOnlySpan<byte> brushSides = _brushSides.Span;
        ReadOnlySpan<byte> planes = _planes.Span;
        BoxBrush?[] boxes = new BoxBrush?[brushes.Length / BrushStride];

        for (int brush = 0; brush < boxes.Length; brush++)
        {
            int at = brush * BrushStride;
            int firstSide = BinaryPrimitives.ReadInt32LittleEndian(brushes[at..]);
            int sides = BinaryPrimitives.ReadInt32LittleEndian(brushes[(at + 4)..]);

            if ((sides != 6 && sides != 0) || firstSide < 0 || (firstSide + 6) * BrushSideStride > brushSides.Length)
            {
                continue;
            }

            float[] min = new float[3];
            float[] max = new float[3];
            int[] texinfo = [-1, -1, -1, -1, -1, -1];
            bool axial = true;

            for (int side = 0; side < 6 && axial; side++)
            {
                int sideAt = (firstSide + side) * BrushSideStride;
                int planeAt = BinaryPrimitives.ReadUInt16LittleEndian(brushSides[sideAt..]) * PlaneStride;

                if (planeAt + PlaneStride > planes.Length)
                {
                    axial = false;
                    break;
                }

                int type = planes[planeAt + 16];

                if (type > 2)
                {
                    axial = sides == 0;
                    continue;
                }

                float normal = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + (type * 4))..]);
                float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);
                short surface = BinaryPrimitives.ReadInt16LittleEndian(brushSides[(sideAt + 2)..]);

                if (normal is 1f)
                {
                    max[type] = distance;
                    texinfo[type + 3] = surface;
                }
                else if (normal is -1f)
                {
                    min[type] = -distance;
                    texinfo[type] = surface;
                }
            }

            if (axial)
            {
                boxes[brush] = new BoxBrush((min[0], min[1], min[2]), (max[0], max[1], max[2]), texinfo);
            }
        }

        return boxes;
    }

    /// <summary>Whether a box reaches any leaf marked wanted — the engine's insert walk.</summary>
    /// <param name="minX">The box, in world space.</param>
    /// <param name="minY">The box, in world space.</param>
    /// <param name="minZ">The box, in world space.</param>
    /// <param name="maxX">The box, in world space.</param>
    /// <param name="maxY">The box, in world space.</param>
    /// <param name="maxZ">The box, in world space.</param>
    /// <param name="wanted">One flag per leaf; a leaf outside the span counts as not wanted.</param>
    /// <returns>True as soon as a wanted leaf is reached.</returns>
    /// <remarks>
    /// **`CClientLeafSystem::InsertIntoTree` in the shape a viewer needs it** (B254). The engine
    /// puts a renderable into EVERY leaf its bounds touch, so that `BuildRenderablesList` — which
    /// iterates visible leaves — reaches an entity straddling two of them. This asks the same
    /// question from the other end: rather than maintaining per-leaf renderable lists across frames,
    /// walk the box down the tree once and stop at the first leaf the caller cares about.
    ///
    /// **The straddling case is the whole reason it is a walk.** Testing only an entity's origin
    /// culls anything whose middle sits in a leaf the camera cannot see while an end of it is in
    /// plain sight — a doorway-shaped defect that appears and disappears as the player moves.
    ///
    /// **The plane comparison is <see cref="LeafAt"/>'s, deliberately duplicated rather than
    /// shared**: `side &lt;= distance` takes child 1, including "on the plane". A box descends BOTH
    /// children whenever its two corners disagree, which is the only difference between this and the
    /// point walk.
    ///
    /// **A `bool` span rather than a predicate** so the hot path — six hundred props a frame —
    /// allocates nothing and the tree stays ignorant of what visibility means.
    /// </remarks>
    public bool TouchesAny(
        float minX,
        float minY,
        float minZ,
        float maxX,
        float maxY,
        float maxZ,
        ReadOnlySpan<bool> wanted) =>
        !wanted.IsEmpty && WalkBox(minX, minY, minZ, maxX, maxY, maxZ, wanted, default) == 0;

    /// <summary>The smallest rank among the leaves a world-space box touches.</summary>
    /// <param name="minX">The box, in world space.</param>
    /// <param name="minY">The box, in world space.</param>
    /// <param name="minZ">The box, in world space.</param>
    /// <param name="maxX">The box, in world space.</param>
    /// <param name="maxY">The box, in world space.</param>
    /// <param name="maxZ">The box, in world space.</param>
    /// <param name="rank">One rank per leaf; negative, or a leaf outside the span, is unranked.</param>
    /// <returns>The smallest rank reached, or −1 when the box reaches no ranked leaf.</returns>
    /// <remarks>
    /// **<c>ComputeTranslucentRenderLeaf</c> in the shape a viewer needs it** (<c>clientleafsystem.cpp:1391</c>):
    /// a translucent renderable is drawn with the NEAREST visible leaf it is in, *"the leaf that is closest to the
    /// camera"* (<c>:1400</c>). The rank is the leaf's place in the front-to-back list, so the nearest is the
    /// smallest (B426). The same walk as <see cref="TouchesAny"/>, without its early stop.
    /// </remarks>
    public int NearestRank(
        float minX,
        float minY,
        float minZ,
        float maxX,
        float maxY,
        float maxZ,
        ReadOnlySpan<int> rank) =>
        rank.IsEmpty ? -1 : WalkBox(minX, minY, minZ, maxX, maxY, maxZ, default, rank);

    /// <summary>
    /// The box walk: with <paramref name="wanted"/>, 0 at the first wanted leaf; with <paramref name="rank"/>, the
    /// smallest non-negative rank. −1 when neither is reached.
    /// </summary>
    private int WalkBox(
        float minX,
        float minY,
        float minZ,
        float maxX,
        float maxY,
        float maxZ,
        ReadOnlySpan<bool> wanted,
        ReadOnlySpan<int> rank)
    {
        if (IsEmpty)
        {
            return -1;
        }

        int nearest = -1;

        // Depth-first with an explicit stack: the recursion is bounded by tree depth, and a
        // malformed tree must not be able to overflow the real one.
        Span<int> pending = stackalloc int[MaximumBoxDescent];
        int count = 0;

        pending[count++] = 0;

        ReadOnlySpan<byte> nodes = _nodes.Span;
        ReadOnlySpan<byte> planes = _planes.Span;

        while (count > 0)
        {
            int node = pending[--count];

            if (node < 0)
            {
                int leaf = -node - 1;

                if (leaf >= 0 && leaf < wanted.Length && wanted[leaf])
                {
                    return 0;
                }

                if (leaf >= 0 && leaf < rank.Length && rank[leaf] >= 0 &&
                    (nearest < 0 || rank[leaf] < nearest))
                {
                    nearest = rank[leaf];
                }

                continue;
            }

            int at = node * NodeStride;

            if (at + NodeStride > nodes.Length)
            {
                continue;
            }

            int planeIndex = BinaryPrimitives.ReadInt32LittleEndian(nodes[at..]);
            int planeAt = planeIndex * PlaneStride;

            if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
            {
                continue;
            }

            float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
            float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
            float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
            float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);

            // The box's extreme corners along the normal: the nearest and farthest points of it.
            // If both land the same side, only that child can contain any of the box.
            float near =
                (normalX * (normalX < 0 ? maxX : minX))
                + (normalY * (normalY < 0 ? maxY : minY))
                + (normalZ * (normalZ < 0 ? maxZ : minZ));

            float far =
                (normalX * (normalX < 0 ? minX : maxX))
                + (normalY * (normalY < 0 ? minY : maxY))
                + (normalZ * (normalZ < 0 ? minZ : maxZ));

            int front = BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 4)..]);
            int back = BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 8)..]);

            // `side <= distance` takes the back child, matching LeafAt including the on-plane case.
            bool touchesBack = near <= distance;
            bool touchesFront = far > distance;

            if (touchesBack && count < pending.Length)
            {
                pending[count++] = back;
            }

            if (touchesFront && count < pending.Length)
            {
                pending[count++] = front;
            }
        }

        return nearest;
    }

    /// <summary>How deep the box walk may go before it gives up.</summary>
    /// <remarks>
    /// A stack bound rather than a depth bound: the walk pushes both children, so the worst case is
    /// the tree's depth plus one branch per level. Generous for any shipped map — cp_process's tree
    /// is a few dozen deep — and finite for a malformed one, which is the point. Reaching it drops
    /// unvisited branches, which can only make the answer "not wanted", and a prop drawn when it
    /// could have been culled is the safe direction.
    /// </remarks>
    private const int MaximumBoxDescent = 256;

    /// <summary>Which leaf contains a point.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>The leaf index, or −1 when the map has no tree.</returns>
    /// <remarks>
    /// **No bounds test on the way in.** A point outside the map still lands in a leaf — the solid
    /// one that surrounds everything — and that leaf carries no light, which is the right answer
    /// for something outside the world rather than an error.
    /// </remarks>
    public int LeafAt(float x, float y, float z) => LeafUnder(0, x, y, z);

    /// <summary><see cref="LeafAt"/> under a model's own head node, the point in the model's frame.</summary>
    /// <param name="headNode">`dmodel_t::headnode`: a node, or a leaf as −1 − leaf.</param>
    /// <param name="x">Position.</param>
    /// <param name="y">Position.</param>
    /// <param name="z">Position.</param>
    /// <returns>The leaf index, or −1 when there is none.</returns>
    public int LeafUnder(int headNode, float x, float y, float z)
    {
        if (IsEmpty)
        {
            return -1;
        }

        ReadOnlySpan<byte> nodes = _nodes.Span;
        ReadOnlySpan<byte> planes = _planes.Span;

        int node = headNode;

        // Bounded by the node count as well as by the sign: a malformed tree can otherwise loop
        // for ever, and a viewer that hangs on one map is worse than one that draws it unlit.
        for (int step = 0; node >= 0 && step <= nodes.Length / NodeStride; step++)
        {
            int at = node * NodeStride;

            if (at + NodeStride > nodes.Length)
            {
                return -1;
            }

            int planeIndex = BinaryPrimitives.ReadInt32LittleEndian(nodes[at..]);
            int planeAt = planeIndex * PlaneStride;

            if (planeAt < 0 || planeAt + PlaneStride > planes.Length)
            {
                return -1;
            }

            float normalX = BinaryPrimitives.ReadSingleLittleEndian(planes[planeAt..]);
            float normalY = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 4)..]);
            float normalZ = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 8)..]);
            float distance = BinaryPrimitives.ReadSingleLittleEndian(planes[(planeAt + 12)..]);

            float side = (normalX * x) + (normalY * y) + (normalZ * z);

            // In front takes child 0, behind or on the plane takes child 1 - Valve's comparison,
            // including which side "on the plane" belongs to.
            node = side <= distance
                ? BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 8)..])
                : BinaryPrimitives.ReadInt32LittleEndian(nodes[(at + 4)..]);
        }

        return node >= 0 ? -1 : -node - 1;
    }
}

/// <summary>What a world trace reports — the parts of `trace_t` a brush sweep can answer.</summary>
/// <param name="Fraction">How far it got, 0 to 1.</param>
/// <param name="Texinfo">`surface`: the struck brush side's texinfo, or −1.</param>
/// <param name="Normal">`plane.normal` of the side it entered through; zero when nothing was struck.</param>
/// <param name="AllSolid">`allsolid`: it began and ended inside one brush.</param>
/// <param name="Distance">`plane.dist` of that side's plane.</param>
/// <param name="DisplacementTexdata">
/// For terrain, the struck displacement's texdata — `surface.name` is `**displacement**` and its surfaceprop is the
/// material's; −1 for a brush or nothing (engine.dll `FUN_18016f290`).
/// </param>
/// <param name="SurfaceProp2">The struck terrain triangle takes the material's second surfaceprop (`DISPSURF_FLAG_SURFPROP2`).</param>
/// <param name="StudioSurfaceProp">
/// For a static prop, `**studio**`'s surface index — the model's `$surfaceprop`; −1 for a brush, terrain or nothing.
/// </param>
/// <param name="BrushEntity">The brush entity whose own model stopped it, such as a door; −1 for the world.</param>
/// <param name="StaticProp">The static prop's index in the map's lump — `trace.hitbox − 1`; −1 for anything else.</param>
/// <param name="StartSolid">
/// `startsolid`: it began inside a brush. Separate from <paramref name="AllSolid"/>, which also needs it to end inside —
/// `CGameMovement` treats the two differently. **Only `allsolid` sets the fraction to 0**: a trace that starts inside a brush
/// it leaves goes on, as the engine's does (B681).
/// </param>
/// <param name="FractionLeftSolid">`fractionleftsolid`: where it left the last solid it started in; 0 when it started in none.</param>
public readonly record struct BspTrace(
    float Fraction,
    int Texinfo,
    (float X, float Y, float Z) Normal,
    bool AllSolid,
    float Distance = 0f,
    int DisplacementTexdata = -1,
    bool SurfaceProp2 = false,
    int StudioSurfaceProp = -1,
    int BrushEntity = -1,
    int StaticProp = -1,
    bool StartSolid = false,
    float FractionLeftSolid = 0f);
