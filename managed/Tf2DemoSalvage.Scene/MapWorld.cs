using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>A map turned into triangles the renderer can draw in a few calls.</summary>
/// <param name="Vertices">Every triangle corner, grouped so one material's are contiguous.</param>
/// <param name="Batches">World surfaces, one run per material actually used, drawn first.</param>
/// <param name="OverlayFragments">
/// Overlay fragments in the order the engine builds them — overlays in lump order, each over its faces in order. Drawn
/// with the world and after its surfaces, in an order <see cref="OverlayRenderLists"/> decides per view (B457).
/// </param>
/// <param name="FaceSpans">
/// Where each world face's triangles ended up in <see cref="Vertices"/>, in buffer order. This is
/// what makes per-frame visibility possible: a leaf names faces, and this says which vertices a
/// face owns. Required: the one build always records them, so there is no "not recorded" state to default.
/// </param>
public readonly record struct MapWorld(
    IReadOnlyList<WorldVertex> Vertices,
    IReadOnlyList<WorldBatch> Batches,
    IReadOnlyList<OverlayFragment> OverlayFragments,
    IReadOnlyList<WorldFaceSpan> FaceSpans);

/// <summary>Which vertices one BSP face contributed, and to which batch.</summary>
/// <param name="Face">The face's index in the FACES lump — what a leaf's face list names.</param>
/// <param name="FirstVertex">Where its triangles start in the world vertex buffer.</param>
/// <param name="VertexCount">How many corners it contributed.</param>
/// <param name="MaterialIndex">The material its batch binds.</param>
/// <param name="Category">What kind of surface it is, for the category view.</param>
/// <param name="Min">The world-space box its triangles occupy, low corner.</param>
/// <param name="Max">The world-space box its triangles occupy, high corner.</param>
/// <remarks>
/// **One span per face, and that is a property of the build rather than an assumption.** A face is
/// grouped by material and its triangles are appended in one go, so its vertices are contiguous and
/// it belongs to exactly one batch. A face listed by three leaves still has one span; the leaves
/// are three routes to the same triangles.
///
/// **Spans come out in buffer order, which is what makes the per-frame merge cheap.** Because the
/// build appends one material group at a time, walking spans in order walks materials in order too
/// — so gathering the visible ones yields runs that are already grouped by material, and adjacent
/// survivors can be merged into a single draw without sorting anything.
///
/// **The box is here because not every face is reachable through a leaf, and DISPLACEMENTS are
/// not.** Measured on cp_process: all 12,306 brush spans are named by some leaf and not one of the
/// 60 terrain spans is — `EmitLeaf` builds a leaf's face list from its PORTALS plus detail faces,
/// and a displacement is neither. The engine builds displacement bounds at load and inserts them
/// into the tree itself; `ddispinfo_t` carries no box, so this one is computed from the triangles as
/// they are written.
///
/// **The owner found that by looking at the screen** — the ground was missing — while every
/// automated check passed, because the coverage test's denominator was the leaves and a face no leaf
/// names could not be counted as lost.
/// </remarks>
/// <param name="Plane">The face's PLANE, unflipped — what the engine's leaf pass tests the eye against (B457).</param>
/// <param name="PlaneBack">Whether the face looks down the back of that plane, the engine's plane-back flag.</param>
/// <param name="OnNode">`dface_t.onNode`: the face lies on a node's plane and is drawn by the node, not the leaf.</param>
/// <param name="Flags">The face's texinfo flags; SURF_TRANS sends it to the engine's translucent list (B457).</param>
/// <param name="Displacement">The face's DISPINFO index, or −1 for a brush face.</param>
/// <param name="SortId">The engine's surface sort ID — material and lightmap page (<see cref="LightmapSortIds"/>), or −1
/// when not assigned, which keys by material alone.</param>
public readonly record struct WorldFaceSpan(
    int Face,
    int FirstVertex,
    int VertexCount,
    int MaterialIndex,
    SurfaceCategory Category,
    (float X, float Y, float Z) Min = default,
    (float X, float Y, float Z) Max = default,
    (float X, float Y, float Z, float Distance) Plane = default,
    bool PlaneBack = false,
    bool OnNode = false,
    SurfaceProperties Flags = SurfaceProperties.None,
    int Displacement = -1,
    int SortId = -1);

/// <summary>
/// Turns a map's surfaces into batched, projected triangles.
/// </summary>
/// <remarks>
/// **Grouped by material, because that is what decides the draw call count.** A map has thirteen
/// thousand faces and two hundred materials; drawn face by face that is thirteen thousand binds,
/// and grouped it is two hundred. Nothing else about the geometry changes.
///
/// **Lightmap coordinates are remapped into the atlas here**, not in the shader. Each face's
/// coordinates arrive in its own 0..1 space, and the atlas rectangle says where that square landed
/// in the shared texture — so the vertex carries the final coordinate and the shader stays a
/// sample and a multiply.
///
/// The clamp before remapping matters: a corner can sit a fraction outside its own lightmap, and
/// without it that fraction reaches into a neighbouring face's light in the atlas.
/// </remarks>
public static class MapWorldBuilder
{
    /// <summary>A face's span before the groups are concatenated, so its start is group-relative.</summary>
    /// <param name="Face">The face's index in the FACES lump.</param>
    /// <param name="Start">Where its triangles begin inside its own material group.</param>
    /// <param name="Count">How many corners it contributed.</param>
    /// <param name="Min">The world box those corners occupy, low corner.</param>
    /// <param name="Max">The world box those corners occupy, high corner.</param>
    /// <param name="Surface">The face itself, for its plane (B457).</param>
    private readonly record struct PendingSpan(
        int Face,
        int Start,
        int Count,
        (float X, float Y, float Z) Min,
        (float X, float Y, float Z) Max,
        BspSurface Surface);

    /// <summary>Builds the drawable world.</summary>
    /// <param name="terrain">The map's displacement lumps, or null when it has none.</param>
    /// <param name="surfaces">The map's surfaces.</param>
    /// <param name="materials">The map's texture table, for identifying tool materials.</param>
    /// <param name="atlas">Where each face's lighting sits.</param>
    /// <param name="area">Ground-plane area to keep, or null for all of it.</param>
    /// <param name="overlays">The map decals, or null to draw none.</param>
    /// <param name="models">The map's models, so entity brushwork can be counted apart from the world.</param>
    /// <param name="loggers">
    /// Where the build reports what it made and dropped, or <c>null</c> for nowhere. A factory
    /// because this writes to two areas (D83): what was BUILT is `render`, where decals landed is
    /// `map`.
    /// </param>
    /// <returns>The triangles and their batches.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// Every visible surface is kept. This used to drop downward-facing ones and call it "the
    /// engine's own backface culling for a camera looking straight down", which was a workaround
    /// wearing a principle's clothes: the engine culls per frame against the frustum and the PVS,
    /// and culling once by the sign of a normal only matches that for a camera that never moves.
    /// Backface culling still happens, in the rasteriser, per frame.
    /// </remarks>
    public static MapWorld Build(
        BspTerrain? terrain,
        IReadOnlyList<BspSurface> surfaces,
        IReadOnlyList<BspMaterial> materials,
        LightmapAtlas atlas,
        MapBounds? area,
        IReadOnlyList<BspOverlay>? overlays = null,
        IReadOnlyList<BspModel>? models = null,
        ILoggerFactory? loggers = null)
    {
        ArgumentNullException.ThrowIfNull(surfaces);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(atlas);

        // Two areas: what was BUILT is render, where decals landed is map (D83).
        ILoggerFactory factory = loggers ?? NullLoggerFactory.Instance;
        ILogger render = factory.CreateLogger("render");

        // The height range is no longer needed here: the vertices carry world Z and the camera
        // projects it (D35). MainForm reads the same range through HeightRange to build the
        // matrix, so the arithmetic still happens exactly once - somewhere a free camera can also
        // reach it.

        // **Counted and logged, because a picture is a poor way to notice a category is empty.**
        // Every defect chased this session showed up in these numbers before it showed up on
        // screen: terrain that was culled, props that were skipped, a material that was dropped.
        int brushFaces = 0;
        int terrainFaces = 0;
        int missingMaterials = 0;
        int movingFaces = 0;

        // **What was DROPPED, named by its material, because the totals cannot say.** The counts
        // above answer "how many did we draw"; every defect where a piece of the map is simply
        // absent needs the other question, and a face that is skipped leaves no trace at all. A
        // skip whose material is `tools/`, `sky` or `nodraw` is the compiler's own scaffolding and
        // is meant to go; a skip naming a real material is geometry the player should be seeing.
        //
        // Keyed by reason AND material so the two are never conflated — 815 faces dropped for
        // being tool surfaces and 815 dropped for a bug in the visibility flags produce the same
        // number and mean opposite things.
        Dictionary<string, int> dropped = [];

        // Faces actually BUILT, by material and by kind — the question neither the totals nor the
        // drop ledger can answer: what a surface IS.
        Dictionary<int, (int Faces, SurfaceCategory Kind)> drawn = [];

        void Built(int materialIndex, SurfaceCategory kind)
        {
            int faces = drawn.TryGetValue(
                materialIndex, out (int Faces, SurfaceCategory Kind) seen) ? seen.Faces : 0;

            drawn[materialIndex] = (faces + 1, kind);
        }

        void Drop(string reason, int materialIndex)
        {
            string material = materialIndex >= 0 && materialIndex < materials.Count
                ? materials[materialIndex].Name
                : "<no material>";

            string key = reason + " " + material;

            dropped[key] = dropped.TryGetValue(key, out int seen) ? seen + 1 : 1;
        }

        // **Where the world model ends and the brush entities begin.** models[0] is the world by
        // definition, so every face at or beyond its count belongs to a door, a lift, a cart or
        // some other entity that has to be free to move.
        //
        // int.MaxValue when the models lump was not read, which builds everything - the behaviour
        // before this boundary existed. An unknown boundary must not silently delete geometry:
        // "we do not know which faces move" and "no faces move" are different facts, and only one
        // of them is safe to act on.
        int worldFaceCount = models is { Count: > 0 } ? models[0].FaceCount : int.MaxValue;

        // Grouped first so each material's triangles end up contiguous, then flattened. A
        // dictionary keeps the grouping O(n) rather than sorting thirteen thousand faces.
        Dictionary<int, List<WorldVertex>> byMaterial = [];

        // **Terrain kept apart so a batch carries one category** (B219). See the comment at the
        // lookup below for why a shared dictionary stopped working.
        Dictionary<int, List<WorldVertex>> terrainByMaterial = [];

        // **Where each face's triangles land, recorded as they are written rather than derived
        // afterwards.** Positions here are relative to the face's own material group; the group's
        // base in the final buffer is not known until the groups are concatenated below, so the
        // spans are rebased there. Deriving them later would mean replaying the same skips and
        // subdivisions and getting one of them subtly different.
        Dictionary<(bool Terrain, int Material), List<PendingSpan>> spans = [];

        // **The box is measured from the vertices just written, not from the surface's own
        // corners.** A displacement's real extent is its subdivided heightfield, which rises and
        // falls well outside the flat quad it was built from — culling a hillside by its base quad
        // would drop it whenever the camera saw only its peak.
        void Span(
            bool terrain, int material, BspSurface face, List<WorldVertex> written, int start, int count)
        {
            if (count <= 0)
            {
                return;
            }

            (float X, float Y, float Z) min = (float.MaxValue, float.MaxValue, float.MaxValue);
            (float X, float Y, float Z) max = (float.MinValue, float.MinValue, float.MinValue);

            for (int at = start; at < start + count; at++)
            {
                WorldVertex corner = written[at];

                min = (Math.Min(min.X, corner.X), Math.Min(min.Y, corner.Y), Math.Min(min.Z, corner.Depth));
                max = (Math.Max(max.X, corner.X), Math.Max(max.Y, corner.Y), Math.Max(max.Z, corner.Depth));
            }

            if (!spans.TryGetValue((terrain, material), out List<PendingSpan>? within))
            {
                within = [];
                spans[(terrain, material)] = within;
            }

            within.Add(new PendingSpan(face.FaceIndex, start, count, min, max, face));
        }

        foreach (BspSurface surface in surfaces)
        {
            // **No normal cull, and its removal is the point.** This used to discard every face
            // whose normal pointed downward, which was free when the only camera looked straight
            // down: a face pointing away from an overhead view can never be seen from one.
            //
            // A camera that can go anywhere makes that assumption false, and it was deleting real
            // geometry — ceilings, undersides, and any wall whose normal tips even slightly below
            // horizontal. It also produced the "floating decals" chased all evening: an overlay
            // pinned to a culled face draws correctly in mid-air, with the wall that should be
            // behind it simply absent.
            //
            // **This is the deviation from the engine.** Valve culls per frame against the view
            // frustum and the PVS, from wherever the camera actually is. Culling once, at build
            // time, by the sign of a normal, is only equivalent for a camera that never moves.
            // Backface culling in the rasteriser still removes what genuinely faces away, per
            // frame, which is where that decision belongs.
            if (!surface.IsVisible || surface.Vertices.Count < 3)
            {
                Drop(surface.IsVisible ? "degenerate" : "not-drawn-flag", surface.MaterialIndex);

                continue;
            }

            // **A brush entity's faces are not the world's, and baking them here freezes them.**
            // The faces lump holds the world model's faces first and every other model's after,
            // so walking all of it draws doors, lifts and payload carts at the position they were
            // COMPILED in - which is not a missing door, it is a door that can never move. On
            // cp_process_f12 that is 1,030 surfaces, and a door compiled retracted sits inside the
            // ceiling and reads as absent (B71).
            //
            // Valve's own comment on the models lump says how a submodel is meant to be used:
            // "submodels just draw faces without walking the bsp tree". They are drawn, per frame,
            // at their entity's networked origin - by the entity path, not this one.
            if (surface.FaceIndex >= worldFaceCount)
            {
                movingFaces++;
                continue;
            }

            if (area is { } bounds && !Touches(surface, bounds))
            {
                // **This skip had no ledger entry, and its absence made the ledger lie.** The
                // report read "every dropped face is a tool material", which is a clean bill of
                // health, while the one rule that discards geometry by POSITION was not counted at
                // all. An instrument that omits a category cannot distinguish "nothing was dropped
                // here" from "I did not look here".
                Drop("outside-play-area", surface.MaterialIndex);

                continue;
            }

            // **Tool materials, by name, because the flags do not catch them all.** 518 of
            // cp_process_final's 578 displacement faces are painted with
            // tools/toolsinvisibledisplacement - collision-only terrain the engine never draws.
            // Its VMT is LightmappedGeneric, so no surface flag and no shader check identifies it,
            // and its texture is black: drawn, it is a black blob over exactly the areas that
            // should be grass.
            if (IsToolMaterial(surface.MaterialIndex, materials))
            {
                Drop("tool-material", surface.MaterialIndex);

                continue;
            }

            // Per vertex rather than per material, because a batch spans many faces and each one
            // has its own lightmap size. Valve carries the same number as a vertex attribute.
            float lightStep = surface.FaceIndex < atlas.DirectionalSteps.Count
                ? atlas.DirectionalSteps[surface.FaceIndex]
                : 0f;

            AtlasRect rectangle = surface.FaceIndex < atlas.Rectangles.Count
                ? atlas.Rectangles[surface.FaceIndex]
                : default;

            // **Terrain and brushwork are grouped apart so a batch belongs to ONE category**
            // (B219). They shared a dictionary until 2026-08-27, so a material used by both
            // produced a single run spanning the two — which is fine while the category rides in
            // the vertex colour and impossible once it is a property of the batch. The cost is a
            // second run for any material used both ways; the gain is that switching the category
            // view stops rebuilding every vertex in the map.
            Dictionary<int, List<WorldVertex>> group =
                surface.IsDisplacement ? terrainByMaterial : byMaterial;

            if (!group.TryGetValue(surface.MaterialIndex, out List<WorldVertex>? vertices))
            {
                vertices = [];
                group[surface.MaterialIndex] = vertices;
            }

            // **A displacement is not its face.** Its real surface is a heightfield subdividing
            // the quad, and drawing the quad gives a flat slab painted with only the first of the
            // material's two textures - a dirt field where a grassy hillside belongs.
            if (materialIndex(surface) < 0)
            {
                missingMaterials++;
            }

            // Where this face's triangles begin inside its material group, for the span recorded
            // once the appends below are done.
            int startInGroup = vertices.Count;

            if (surface.IsDisplacement)
            {
                terrainFaces++;

                Built(surface.MaterialIndex, SurfaceCategory.Terrain);

                IReadOnlyList<SurfaceVertex> subdivided = ReadTerrain(terrain, surface);

                // **Each triangle turned round**: they come as vbsp hands them to the physics, anticlockwise from above
                // (`DisplacementTesselation.Build`), and the engine draws the walk's own clockwise ones, which its cull keeps (B1208).
                for (int at = 0; at + 2 < subdivided.Count; at += 3)
                {
                    // **White, always** (B219). The category's colour is chosen at draw time from
                    // `WorldBatch.Category` now, so nothing here depends on which view is on and
                    // switching views rebuilds nothing.
                    Append(vertices, surface, subdivided[at], rectangle, lightStep, 1f, 1f, 1f);
                    Append(vertices, surface, subdivided[at + 2], rectangle, lightStep, 1f, 1f, 1f);
                    Append(vertices, surface, subdivided[at + 1], rectangle, lightStep, 1f, 1f, 1f);
                }

                if (subdivided.Count > 0)
                {
                    Span(
                        terrain: true,
                        surface.MaterialIndex,
                        surface,
                        vertices,
                        startInGroup,
                        vertices.Count - startInGroup);

                    continue;
                }

                // **A displacement whose heightfield would not read falls through to its quad**, and
                // the quad goes into the TERRAIN group because that is the dictionary already
                // chosen above. Recording the span against the wrong group would put it at an
                // offset inside a batch it is not in.
            }

            Built(surface.MaterialIndex, SurfaceCategory.Brush);
            brushFaces++;

            // A fan from the first corner: faces out of a BSP are convex by construction.
            IReadOnlyList<SurfaceVertex> corners = surface.Vertices;

            // White, always — the batch carries the category and the renderer picks its colour.
            (float brushRed, float brushGreen, float brushBlue) = (1f, 1f, 1f);

            // Each corner says whether its edge is the polygon's, for `mat_wireframe 3` (FaceFan, B803).
            for (int index = 1; index + 1 < corners.Count; index++)
            {
                int triangle = index - 1;
                int triangles = corners.Count - 2;

                Append(vertices, surface, corners[0], rectangle, lightStep, brushRed, brushGreen, brushBlue, FaceFan.IsFaceEdge(triangle, triangles, 0));
                Append(vertices, surface, corners[index], rectangle, lightStep, brushRed, brushGreen, brushBlue, FaceFan.IsFaceEdge(triangle, triangles, 1));
                Append(vertices, surface, corners[index + 1], rectangle, lightStep, brushRed, brushGreen, brushBlue, FaceFan.IsFaceEdge(triangle, triangles, 2));
            }

            Span(
                surface.IsDisplacement,
                surface.MaterialIndex,
                surface,
                vertices,
                startInGroup,
                vertices.Count - startInGroup);
        }

        // **No static prop is built here** (B426, D198): each is a model draw, after the world and its
        // overlays — `CBaseWorldView::DrawExecute`, game/client/viewrender.cpp:5487, `DrawWorld` then
        // `DrawOpaqueRenderables` (B135).

        // **How many of those faces belong to a moving entity rather than to the world.** A door,
        // a lift and a payload cart are each their own BSP model, and their faces sit in the same
        // lump after the world's — so a reader that walks the whole lump draws them, STATICALLY, at
        // whatever position they were compiled in. That is a completely different defect from not
        // drawing them at all, and the two are indistinguishable from a picture: a door compiled
        // retracted is invisible either way.
        //
        // Counted rather than assumed, because the question decided what to build next and the
        // answer was not in evidence. Now counted BY the skip rather than by a second pass over
        // the same list: two loops asking one question is where the two answers drift apart.
        render.LogInformation(
            "{Message}",
            $"world: {brushFaces} brush faces, {terrainFaces} terrain faces, " +
            $"{missingMaterials} faces with no material; " +
            $"{movingFaces} faces held back for entity models rather than baked into the world");

        // **Every dropped face, by reason and material, most numerous first.** Read this when a
        // piece of the map is absent: a real material's name in this list is geometry the player
        // should be seeing, and the reason beside it says which rule removed it.
        // **What the map is actually MADE OF, by material and by kind.** The counts above say how
        // many faces were drawn and the ledger says what was dropped; neither says what a surface
        // IS, which is the question a category view exists to answer and the one that cannot be
        // answered from a screenshot. Asked for after an evening of inferring a floor's nature from
        // its appearance: "look at the bsp to see what the fuck the actual things are made from so
        // we know what color it should be".
        //
        // The largest twenty-five, because a floor or a wall is large by definition and the tail is
        // hundreds of trim pieces.
        foreach ((int material, (int faces, SurfaceCategory kind)) in drawn
            .OrderByDescending(entry => entry.Value.Faces)
            .Take(25))
        {
            string name = material >= 0 && material < materials.Count
                ? materials[material].Name
                : "<no material>";

            render.LogInformation(
                "  built {Faces} x {Kind} '{Name}' (material {Material})",
                faces, kind, name, material);
        }

        foreach ((string what, int count) in dropped.OrderByDescending(entry => entry.Value))
        {
            render.LogInformation("  dropped {Count} x {What}", count, what);
        }

        List<WorldVertex> all = [];
        List<WorldBatch> batches = [];
        List<WorldFaceSpan> faceSpans = [];

        // Every face of the map, drawn or not, takes part in the lightmap allocation that names the sort IDs (B457).
        IReadOnlyDictionary<int, int> sortIds = LightmapSortIds.Assign(surfaces);

        // Rebases one group's spans onto the position the group just took in the shared buffer.
        void Rebase(bool terrain, int material, int baseVertex, SurfaceCategory category)
        {
            if (!spans.TryGetValue((terrain, material), out List<PendingSpan>? within))
            {
                return;
            }

            foreach (PendingSpan pending in within)
            {
                BspSurface face = pending.Surface;

                faceSpans.Add(new WorldFaceSpan(
                    pending.Face,
                    baseVertex + pending.Start,
                    pending.Count,
                    material,
                    category,
                    pending.Min,
                    pending.Max,
                    (face.PlaneNormal.X, face.PlaneNormal.Y, face.PlaneNormal.Z, face.PlaneDistance),

                    // The side-corrected normal against the plane's: opposed is the engine's plane-back flag.
                    (face.Normal.X * face.PlaneNormal.X) + (face.Normal.Y * face.PlaneNormal.Y) +
                    (face.Normal.Z * face.PlaneNormal.Z) < 0f,
                    face.OnNode,
                    face.Flags,
                    face.DisplacementIndex,
                    sortIds.TryGetValue(face.FaceIndex, out int sortId) ? sortId : -1));
            }
        }

        foreach (KeyValuePair<int, List<WorldVertex>> group in byMaterial)
        {
            if (group.Value.Count == 0)
            {
                continue;
            }

            SurfaceCategory category =
                group.Key < 0 ? SurfaceCategory.Missing : SurfaceCategory.Brush;

            batches.Add(new WorldBatch(group.Key, all.Count, group.Value.Count, Category: category));

            Rebase(terrain: false, group.Key, all.Count, category);

            all.AddRange(group.Value);
        }

        // **Terrain's own runs, tagged as terrain** (B219). Grouped separately above so that this
        // tag is true of every triangle in the batch rather than of most of them.
        foreach (KeyValuePair<int, List<WorldVertex>> group in terrainByMaterial)
        {
            if (group.Value.Count == 0)
            {
                continue;
            }

            SurfaceCategory category =
                group.Key < 0 ? SurfaceCategory.Missing : SurfaceCategory.Terrain;

            batches.Add(new WorldBatch(group.Key, all.Count, group.Value.Count, Category: category));

            Rebase(terrain: true, group.Key, all.Count, category);

            all.AddRange(group.Value);
        }

        List<OverlayFragment> decals = AppendDecals(
            factory.CreateLogger("map"),
            all, overlays, materials, surfaces, terrain, atlas, area);

        // **Spans cover the world's own surfaces only** — not decals. A fragment names the face it lies
        // on, and the per-view queue reaches it through that face (B457).
        return new MapWorld(all, batches, decals, faceSpans);
    }

    /// <summary>Turns each overlay into a quad lit by the face it is pinned to.</summary>
    /// <remarks>
    /// **A decal takes its light from the surface underneath, not from one of its own.** The
    /// overlay lump has no lightmap; the quad lies on a face that does, so its corners are
    /// projected through that face's luxel mapping. Drawn unlit instead, every sign and scorch mark
    /// glows in a dark room — which reads as a deliberate effect rather than a defect.
    ///
    /// **Unclipped, deliberately and measurably.** The engine clips each quad to the faces it
    /// names and that code was never released. Sampled on cp_process_final, a median of 100% of
    /// each quad already lands on a face it names and the mean is 93.7%, so clipping is worth about
    /// six per cent of decal area — a refinement rather than a precondition.
    ///
    /// The one face chosen is the first the overlay names that shares its plane. An overlay
    /// wrapping a corner names faces on both sides, and lighting the whole quad from one of them is
    /// the same approximation as not clipping it.
    /// </remarks>
    // The map logger is a parameter because this is static (D83).
    private static List<OverlayFragment> AppendDecals(
        ILogger map,
        List<WorldVertex> all,
        IReadOnlyList<BspOverlay>? overlays,
        IReadOnlyList<BspMaterial> materials,
        IReadOnlyList<BspSurface> surfaces,
        BspTerrain? terrain,
        LightmapAtlas atlas,
        MapBounds? area)
    {
        // White, always — an overlay's batch is tagged `Overlay` and the renderer colours it.
        (float red, float green, float blue) = (1f, 1f, 1f);

        // **One fragment per overlay per face, in the engine's build order** (B457): `0x18010b1c0` walks the
        // overlays in lump order and each one's faces in order. Which order they DRAW in is decided per view,
        // by `OverlayRenderLists`; the render order (B138) and each overlay's own fade (lump 60) ride on the fragment.
        List<OverlayFragment> decals = [];

        if (overlays is null || overlays.Count == 0)
        {
            return decals;
        }

        Dictionary<int, BspSurface> byFace = [];

        foreach (BspSurface surface in surfaces)
        {
            byFace[surface.FaceIndex] = surface;
        }

        // Many overlays name the same ground, so each face's is read once.
        Dictionary<int, DisplacementPatch?> patches = [];

        int placed = 0;
        int unlit = 0;

        // Fragments against faces named: the pair, because one without the other cannot say
        // whether a shortfall is the overlay covering less than its list or the list being short.
        int totalFragments = 0;
        int namedFaces = 0;

        foreach (BspOverlay overlay in overlays)
        {
            if (overlay.MaterialIndex < 0)
            {
                continue;
            }

            // **The second orientation filter, and it gated the WHOLE overlay.** A pre-pass looked
            // for any one face within 25 degrees of the basis and skipped the overlay entirely if it
            // found none — so an overlay lying only on chamfers drew nothing at all, and was
            // reported as "lying flat on nothing" rather than as refused.
            //
            // Deleted rather than widened. The surface it found was never used for anything but its
            // own null check, and the `fragments == 0` test below already reports an overlay that
            // clipped away everywhere — for the real reason, after actually trying. Two gates
            // answering one question is how the first one survived B68's fix.
            IReadOnlyList<(float X, float Y, float Z)> quad = overlay.WorldCorners;

            if (area is { } bounds && !quad.Any(corner =>
                    corner.X >= bounds.MinX && corner.X <= bounds.MaxX &&
                    corner.Y >= bounds.MinY && corner.Y <= bounds.MaxY))
            {
                continue;
            }

            // **The corner order is measured, not assumed, because the SDK cannot answer it.**
            // vbsp copies uv0-uv3 through from the VMF untouched (utils/vbsp/overlay.cpp) and
            // nothing in the released source reads them back: the overlay renderer is engine-side.
            //
            // The map answers it instead, because a decal's texture and its quad are the same
            // shape. On cp_process_f12, measuring each quad along BasisU against BasisV:
            //
            //   signs/capture_zone       512x128 (4.000)   quad 128x32   (4.000)
            //   signs/sign069            256x512 (0.500)   quad  36x70   (0.511)
            //   signs/factory_label02    256x256 (1.000)   quad  43x43   (1.007)
            //   overlays/floor_stain003  512x512 (1.000)   quad 128x128  (1.000)
            //
            // So U runs along the corners' first component and V along their second, and the
            // corners arrive anticlockwise from the U/V minimum. Transposed - which is what this
            // did - capture_zone maps a 4:1 banner onto a 1:4 strip, which drew the lettering
            // ninety degrees out and squeezed into a narrow column.
            OverlayFade? fade = overlay.FadeMaxSquared > 0f
                ? new OverlayFade(
                    overlay.Origin.X, overlay.Origin.Y, overlay.Origin.Z,
                    overlay.FadeMinSquared, overlay.FadeMaxSquared)
                : null;

            // **An overlay's face list is the set of surfaces to CLIP against, not a list of
            // candidates to pick one from.** This used to take the first face sharing an
            // orientation and draw a single flat quad from the overlay's own corners.
            //
            // For a sign on one wall that is right, and cp_process's REDSTONE CARGO lettering and
            // its arrows have always looked correct. For anything spanning a corner it is not: an
            // `overlays/stripe_red` names up to EIGHTEEN faces (median three), so its quad is a
            // flat plane cutting straight through the building where the wall turns, hanging in
            // the air on both sides of it. Forty-five red stripes and forty-three blue ones on
            // this map alone.
            //
            // The engine clips the overlay polygon against each face it names and draws a fragment
            // per face, which is why its stripes follow the geometry around corners. Same here:
            // clip to the face's own edges, drop the fragment onto that face's plane, and light it
            // from that face's lightmap rectangle.
            int fragments = 0;

            namedFaces += overlay.Faces.Count;

            foreach (int face in overlay.Faces)
            {
                // **Every face the overlay names, with no orientation test.** This used to refuse
                // any face more than about 25 degrees off the overlay's basis, which is the same
                // mistake B68 was filed for — choosing from the list rather than clipping against
                // it — surviving inside the fix for it.
                //
                // vbsp puts no such condition on the list. `Overlay_AddFaceToLists`
                // (utils/vbsp/overlay.cpp:171) adds a face because it came from a SIDE the mapper
                // assigned the overlay to, and tests nothing but whether it is already there. The
                // list is a statement of intent.
                //
                // Measured on cp_process_f12 before removing it: 108 of 634 named faces refused,
                // across 38 overlays, and **every one of them on `overlays/stripe_red` or
                // `concrete/stripe_blue`** — the red and blue wall stripes, which is precisely what
                // the owner reported as missing from walls it belongs on. 90 of the 108 sit at
                // roughly 45 degrees: chamfered corners, where the projection below works perfectly
                // well. See OverlayFaceFilterProbe, which measures this on demand.
                //
                // **The stated limit, since one exists.** A face at 90 degrees to the overlay has
                // its fragment projected onto its own plane along its own normal, and a polygon
                // lying in a plane that CONTAINS that normal projects to a line — zero area,
                // nothing drawn. Two of cp_process's faces are in that position. Reproducing them
                // needs the engine's own fragment builder, which clips the FACE against the
                // overlay's extruded boundary instead of projecting the overlay onto the face, and
                // that routine is not published. Recorded rather than approximated with a
                // threshold, because a threshold that catches those two also throws away ninety
                // faces that were fine.
                if (!byFace.TryGetValue(face, out BspSurface? piece))
                {
                    continue;
                }

                if (!patches.TryGetValue(face, out DisplacementPatch? patch))
                {
                    patches[face] = patch = Patch(terrain, piece);
                }

                List<List<OverlayCorner>> pieces = patch is not null
                    ? ClipTerrainToOverlay(patch, overlay, quad)
                    : [[.. ClipFaceToOverlay(piece, overlay, quad).Select(at => new OverlayCorner(at, at, piece.Lighting.Project(at.X, at.Y, at.Z)))]];

                pieces.RemoveAll(static fragment => fragment.Count < 3);

                if (pieces.Count == 0)
                {
                    continue;
                }

                AtlasRect onFace = piece.FaceIndex < atlas.Rectangles.Count
                    ? atlas.Rectangles[piece.FaceIndex]
                    : default;

                // `engine.dll` `FUN_180112d30` (`Overlay.cpp`, 0x180112d30 on build 11191711, read): every fragment corner's normal is the surface's plane
                // normal, unflipped. **And no tangent**: `FUN_180111830`, the draw, writes position, normal, colour and three texture coordinates and
                // nothing else, so a frame is not the engine's to give. Left with no frame, `w` 0, it reflects about that normal.
                (float X, float Y, float Z) normal = MapWorldBuilder.Frame(piece, default).Normal;

                int first = all.Count;

                foreach (List<OverlayCorner> fragment in pieces)
                {
                    WorldVertex[] corners = [.. fragment.Select(corner =>
                    {
                        (float u, float v) = TextureAt(overlay, corner.OnFace.X, corner.OnFace.Y, corner.OnFace.Z);

                        return new WorldVertex(
                            corner.At.X,
                            corner.At.Y,

                            // **World height, not a depth.** D35: the camera projects it, so the same
                            // geometry serves an overhead view, a free camera and a first-person one.
                            corner.At.Z,
                            u,
                            v,
                            onFace.U + (Math.Clamp(corner.Light.U, 0f, 1f) * onFace.Width),
                            onFace.V + (Math.Clamp(corner.Light.V, 0f, 1f) * onFace.Height),
                            0f,
                            red,
                            green,
                            blue)
                        {
                            NormalX = normal.X,
                            NormalY = normal.Y,
                            NormalZ = normal.Z,
                        };
                    })];

                    // A fan, because clipping a convex polygon against convex edges stays convex.
                    for (int corner = 1; corner + 1 < corners.Length; corner++)
                    {
                        all.Add(corners[0]);
                        all.Add(corners[corner]);
                        all.Add(corners[corner + 1]);
                    }
                }

                decals.Add(new OverlayFragment(
                    piece.FaceIndex, overlay.RenderOrder, overlay.MaterialIndex, first, all.Count - first, fade));

                fragments++;
            }

            totalFragments += fragments;

            if (fragments == 0)
            {
                // Named faces it shares a plane with, and clipped to nothing on all of them.
                unlit++;
                continue;
            }

            placed++;
        }

        // **The FRAGMENT total, not just the overlay total, and the difference is the whole of
        // B134.** An overlay wrapping a chamfered corner draws one fragment per face it covers, so
        // an orientation filter that refused 108 of cp_process's 634 named faces still reported all
        // 222 overlays as "placed" — every one of them kept at least one face. The count that would
        // have shown the loss was the one nobody logged.
        map.LogInformation(
            "{Message}",
            $"{placed} decals placed, {totalFragments} fragments " +
            $"over {namedFaces} faces named by {overlays?.Count ?? 0} overlays, " +
            $"{unlit} lying flat on nothing");

        // **Named with their transparency, because a decal drawn opaque is a square of paint.**
        // An overlay blends onto the surface it marks; if its material is not carrying alpha, the
        // blend has nothing to work with and the quad's whole extent is painted.
        foreach (int material in decals.Select(fragment => fragment.MaterialIndex).Distinct())
        {
            string name = material >= 0 && material < materials.Count
                ? materials[material].Name
                : "none";

            map.LogInformation("  decal material {Material} {Name}", material, name);
        }

        return decals;
    }


    /// <summary>Reads a displacement's terrain, or nothing if it cannot be read.</summary>
    /// <remarks>
    /// A malformed displacement costs its own terrain and nothing else: the face falls back to its
    /// base quad, which is where it was before this existed.
    /// </remarks>
    private static IReadOnlyList<SurfaceVertex> ReadTerrain(
        BspTerrain? terrain, BspSurface surface)
    {
        if (terrain is null)
        {
            return [];
        }

        try
        {
            return terrain.ReadTriangles(surface);
        }
        catch (System.IO.InvalidDataException)
        {
            return [];
        }
    }

    /// <summary>
    /// Finds the vertical extent of the PLAY AREA, which is what depth is measured against.
    /// </summary>
    /// <remarks>
    /// **Measured over the play area, not the whole file, for the same reason the camera frames
    /// MainBounds.** A TF2 map keeps its 3D skybox as ordinary geometry far outside the level, and
    /// on cp_process_f12 that puts the file's vertical span at -14,673 to 3,152 while everything a
    /// player can stand on lives between roughly -72 and 2,240. Normalised against the file, the
    /// entire playable map occupies 13% of the depth range.
    ///
    /// That wastes seven eighths of the depth buffer's precision on empty space, and it made the
    /// height cut useless: the slice spent most of its travel above anything that exists.
    /// </remarks>
    public static (float Lowest, float Highest) HeightRange(
        IReadOnlyList<BspSurface> surfaces, MapBounds? area)
    {
        ArgumentNullException.ThrowIfNull(surfaces);

        float lowest = float.PositiveInfinity;
        float highest = float.NegativeInfinity;

        foreach (BspSurface surface in surfaces)
        {
            if (area is { } bounds && !Touches(surface, bounds))
            {
                continue;
            }

            foreach (float z in surface.Vertices.Select(vertex => vertex.Z))
            {
                lowest = Math.Min(lowest, z);
                highest = Math.Max(highest, z);
            }
        }

        return float.IsFinite(lowest) && highest > lowest ? (lowest, highest) : (0f, 1f);
    }

    /// <summary>A corner's normal and tangent frame: the compiled normal, or its face's where the map has none (B669).</summary>
    /// <param name="surface">The face.</param>
    /// <param name="corner">The corner.</param>
    /// <returns>
    /// What the engine's vertex build writes (`FUN_1800f4d40`). **A displacement's own corners carry no normal, so they take
    /// the base face's**; the engine computes one per grid vertex (`CalcNormalFromEdges`), not ported, B678. That base is the
    /// PLANE's, not <see cref="BspSurface.Normal"/>, which a face's side flips: measured on cp_process_f12, the compiled normals
    /// side with the plane on both kinds of face, against <c>Normal</c> on every flipped one (B687).
    /// </returns>
    internal static ((float X, float Y, float Z) Normal, (float X, float Y, float Z, float W) Tangent) Frame(
        BspSurface surface, SurfaceVertex corner)
    {
        (float X, float Y, float Z) normal = (corner, surface.PlaneNormal) switch
        {
            ({ NormalX: not 0f } or { NormalY: not 0f } or { NormalZ: not 0f }, _) => (corner.NormalX, corner.NormalY, corner.NormalZ),
            (_, (0f, 0f, 0f)) => surface.Normal,
            _ => surface.PlaneNormal,
        };

        return (normal, SurfaceTangent.Of(normal, surface.TextureS, surface.TextureT, surface.PlaneNormal));
    }

    private static void Append(
        List<WorldVertex> vertices,
        BspSurface surface,
        SurfaceVertex corner,
        AtlasRect rectangle,
        float lightStep,
        float red = 1f,
        float green = 1f,
        float blue = 1f,
        bool faceEdge = true)
    {
        // **World coordinates, not projected ones.** The camera is a matrix the vertex shader
        // applies, so these vertices are uploaded once per map and survive every resize, zoom and
        // pan. Baking the projection here is what made a viewport change cost a rebuild of two and
        // a half million vertices.
        //
        (float x, float y) = (corner.X, corner.Y);

        // **World height, passed through.** It used to be flattened into a depth here - looking
        // straight down, a higher surface is nearer, and D3D treats smaller depth as nearer, so
        // the tallest geometry mapped to zero. That arithmetic still happens and still means the
        // same thing; it is in TopDownCamera.WithHeights now, because a projection belongs to the
        // camera and geometry flattened for one camera cannot serve another (D35).
        float depth = corner.Z;

        // Clamped before remapping: a corner can sit a fraction outside its own lightmap, and in a
        // shared atlas that fraction is another face's light rather than empty space.
        // A zero-width rectangle is a face with no baked light, and its U and V are the atlas's
        // reserved white texel - so the arithmetic below lands exactly there and the surface draws
        // at full texture brightness rather than black.
        float lightU = rectangle.U + (Math.Clamp(corner.LightU, 0f, 1f) * rectangle.Width);
        float lightV = rectangle.V + (Math.Clamp(corner.LightV, 0f, 1f) * rectangle.Height);

        ((float X, float Y, float Z) normal, (float X, float Y, float Z, float W) tangent) = Frame(surface, corner);

        vertices.Add(new WorldVertex(
            x, y, depth, corner.U, corner.V, lightU, lightV, corner.Alpha, red, green, blue,
            lightStep,
            NormalX: normal.X,
            NormalY: normal.Y,
            NormalZ: normal.Z,
            TangentX: tangent.X,
            TangentY: tangent.Y,
            TangentZ: tangent.Z,
            TangentW: tangent.W,
            FaceEdge: faceEdge));
    }

    /// <summary>
    /// Whether a material is one the engine never draws, and cannot be told from its flags.
    /// </summary>
    /// <remarks>
    /// **Exactly one material needs this, and the blanket rule it replaces was hiding a real
    /// surface.** Matching every path under <c>tools/</c> looked safe and was not: measured on
    /// cp_process_final,
    ///
    /// <code>
    ///   TOOLSINVISIBLEDISPLACEMENT  518 faces, 518 visible, flags Translucent
    ///   TOOLSSKYBOX                 361 faces,   0 visible, flags Sky, NoLight
    ///   TOOLSTRIGGER                318 faces, all of brush models, flags Trigger, NoLight
    ///   TOOLSBLACK                   80 faces,  80 visible, flags None
    /// </code>
    ///
    /// Sky carries a flag the visibility check excludes, and a trigger is no part of the world (B1099), so this was
    /// never needed for either. <c>toolsblack</c> carries NO flags because it is an ordinary drawn
    /// surface — mappers use it for the void behind a window, under a grate, inside a vent, and
    /// the engine draws it as black. Skipping it left 4.8 million square units of the map unpainted,
    /// showing the background through, which read as dark blobs and survived four separate
    /// explanations about lighting.
    ///
    /// So only <c>toolsinvisibledisplacement</c> is matched by name — the one material that is
    /// genuinely never drawn and carries nothing to say so. It is collision-only terrain laid under
    /// what the player actually sees, which is a static prop.
    ///
    /// **The lesson is in the shape of the mistake**: a rule written from a category ("tool
    /// materials are not drawn") rather than from the data, which was right about the case that
    /// prompted it and wrong about a sibling nobody checked.
    /// </remarks>
    private static bool IsToolMaterial(int materialIndex, IReadOnlyList<BspMaterial> materials)
    {
        if (materialIndex < 0 || materialIndex >= materials.Count)
        {
            return false;
        }

        return materials[materialIndex].Name.Contains(
            "toolsinvisibledisplacement", StringComparison.OrdinalIgnoreCase);
    }

    // **`CategoryColour` moved to `WorldRenderer` on 2026-08-27** (B219). The colours are unchanged
    // and their reasoning travelled with them — including why `Missing` is white, so Valve's
    // magenta-and-black chequer shows in its own colours rather than being muddied by a tint. What
    // changed is WHEN they are chosen: at draw time from the batch's category, rather than baked
    // into vertices at build time, which is what made switching the view a rebuild.

    /// <summary>A surface's material, or -1 when it names one the map does not have.</summary>
    private static int materialIndex(BspSurface surface) => surface.MaterialIndex;

    /// <summary>Clips one face to the volume an overlay projects, keeping the part it marks.</summary>
    /// <param name="face">The face the overlay names.</param>
    /// <param name="overlay">The overlay, for its basis and its quad.</param>
    /// <param name="quad">The overlay's four world corners, already computed by the caller.</param>
    /// <returns>The marked part of the face, empty when the overlay does not reach it.</returns>
    /// <remarks>
    /// **This clips the FACE to the overlay, where it used to clip the overlay to the face.** The
    /// two sound like the same operation and are not, and the difference is what a wall stripe on
    /// cp_process looks like.
    ///
    /// The old way took the overlay's quad, cut it down with the face's own edge planes, and then
    /// dropped the survivor onto the face's plane. Every fragment was therefore bounded by BSP
    /// SPLITS rather than by the overlay, so a band that should be a uniform height arrived as a
    /// run of trapezoids of differing heights with gaps between them — and on anything not parallel
    /// to the overlay, the drop onto the face plane moved each corner by a different distance and
    /// skewed the piece as well.
    ///
    /// **An overlay is a projection, so the fragment is the part of the surface inside its volume.**
    /// The quad's four edges, each swept along the basis normal, bound an infinite prism; clipping
    /// the face's own polygon against those four half-spaces leaves exactly the marked part. Three
    /// things follow for free, and all three are what the reference screenshots show:
    ///
    /// - The fragment is a subset of the face, so it lies ON the wall by construction. Nothing can
    ///   hover, and no projection step is needed at all.
    /// - Adjacent faces tile, because they share edges and the clip planes are the same for both.
    ///   The gaps close without any slack fudge.
    /// - The band's height is the overlay's V extent everywhere, because two of the four planes ARE
    ///   the band's edges. That is the uniform stripe the game draws.
    ///
    /// **Evidence class: interpolated, and it has to be.** `Overlay_AddFaceToLists` and
    /// `Overlay_EmitOverlayFace` are published in `utils/vbsp/overlay.cpp` and this project's reader
    /// matches them field for field — the basis packed into the unused z of the first three UV
    /// points, the V flip in the fourth, the face count masked out of
    /// `m_nFaceCountAndRenderOrder`. What builds the fragments is `engine/overlay.cpp`, which Valve
    /// has never published, and nothing in source-sdk-2013 references the lump outside vbsp. So the
    /// algorithm here is derived from what an overlay IS rather than transcribed, and is flagged as
    /// interpolated per D44.
    /// </remarks>
    internal static List<(float X, float Y, float Z)> ClipFaceToOverlay(
        BspSurface face,
        BspOverlay overlay,
        IReadOnlyList<(float X, float Y, float Z)> quad)
    {
        // The face itself is what gets cut down, so the result is always part of the wall.
        return ClipToOverlay([.. face.Vertices.Select(corner => (corner.X, corner.Y, corner.Z))], overlay, quad);
    }

    /// <summary>One corner of an overlay's fragment.</summary>
    /// <param name="At">Where it is drawn.</param>
    /// <param name="OnFace">The same point on the flat face, which the overlay's texture is laid by; the same place but on terrain.</param>
    /// <param name="Light">Its place in the face's own lightmap, 0 to 1.</param>
    internal readonly record struct OverlayCorner(
        (float X, float Y, float Z) At, (float X, float Y, float Z) OnFace, (float U, float V) Light);

    /// <summary>How far above terrain an overlay is drawn, along each vertex's normal: 0.1 (engine.dll `0x18010f950`).</summary>
    internal const float AboveTerrain = 0.1f;

    /// <summary>The part of a displacement an overlay marks, a polygon a triangle (B1250).</summary>
    /// <param name="patch">The displacement.</param>
    /// <param name="overlay">The overlay.</param>
    /// <param name="quad">Its four world corners.</param>
    /// <returns>The polygons, those with fewer than three corners among them.</returns>
    /// <remarks>
    /// **Cut on the flat face and lifted onto the ground** (engine.dll of 2026-12-29, `0x18010f950`): the engine finds where a point of the flat face lies in
    /// its triangle of the flat grid and puts it at the same place in the displaced one, 0.1 up each vertex's normal. *Interpolated*: the cuts are at this
    /// displacement's own triangles, so a fragment lies on the ground as drawn everywhere; the engine's lift takes one diagonal for every cell, and its
    /// cutting was not read.
    /// </remarks>
    internal static List<List<OverlayCorner>> ClipTerrainToOverlay(
        DisplacementPatch patch, BspOverlay overlay, IReadOnlyList<(float X, float Y, float Z)> quad)
    {
        List<List<OverlayCorner>> pieces = [];
        DisplacementMesh ground = patch.Mesh;

        for (int at = 0; at + 2 < ground.Indices.Count; at += 3)
        {
            // Each triangle turned round, as the terrain's own are where they are drawn (B1208): the back of one is culled.
            (int one, int two, int three) = (ground.Indices[at], ground.Indices[at + 2], ground.Indices[at + 1]);
            (Vector3 a, Vector3 b, Vector3 c) = (patch.Flat[one], patch.Flat[two], patch.Flat[three]);
            Vector3 across = Vector3.Cross(b - a, c - a);
            float whole = across.LengthSquared();

            if (whole <= 0f)
            {
                continue;
            }

            pieces.Add([.. ClipToOverlay([(a.X, a.Y, a.Z), (b.X, b.Y, b.Z), (c.X, c.Y, c.Z)], overlay, quad).Select(point =>
            {
                Vector3 on = new(point.X, point.Y, point.Z);
                float ofB = Vector3.Dot(Vector3.Cross(on - a, c - a), across) / whole;
                float ofC = Vector3.Dot(Vector3.Cross(b - a, on - a), across) / whole;
                Vector3 lifted = (Raised(one) * (1f - ofB - ofC)) + (Raised(two) * ofB) + (Raised(three) * ofC);

                return new OverlayCorner((lifted.X, lifted.Y, lifted.Z), point, (
                    Blend(patch.Grid[one].LightU, patch.Grid[two].LightU, patch.Grid[three].LightU, ofB, ofC),
                    Blend(patch.Grid[one].LightV, patch.Grid[two].LightV, patch.Grid[three].LightV, ofB, ofC)));
            })]);
        }

        return pieces;

        Vector3 Raised(int index) => ground.Positions[index] + (ground.Normals[index] * AboveTerrain);

        static float Blend(float a, float b, float c, float ofB, float ofC) => (a * (1f - ofB - ofC)) + (b * ofB) + (c * ofC);
    }

    /// <summary>A face's displacement for its overlays, or null for a plain face and for one whose data will not read, which is drawn flat too.</summary>
    private static DisplacementPatch? Patch(BspTerrain? terrain, BspSurface surface)
    {
        try
        {
            return surface.IsDisplacement ? terrain?.ReadPatch(surface) : null;
        }
        catch (System.IO.InvalidDataException)
        {
            // As `ReadTerrain` has it: the face falls back to its base quad, and its overlays with it.
            return null;
        }
    }

    /// <summary>Clips a polygon to the volume an overlay projects.</summary>
    private static List<(float X, float Y, float Z)> ClipToOverlay(
        List<(float X, float Y, float Z)> polygon, BspOverlay overlay, IReadOnlyList<(float X, float Y, float Z)> quad)
    {
        if (polygon.Count < 3 || quad.Count < 3)
        {
            return [];
        }

        // **The quad's centre settles which side is inside**, exactly as the face's centroid used
        // to for the old direction of the clip. A quad's winding is not guaranteed either.
        (float X, float Y, float Z) middle = (0f, 0f, 0f);

        foreach ((float x, float y, float z) in quad)
        {
            middle = (middle.X + x, middle.Y + y, middle.Z + z);
        }

        middle = (middle.X / quad.Count, middle.Y / quad.Count, middle.Z / quad.Count);

        for (int edge = 0; edge < quad.Count && polygon.Count > 0; edge++)
        {
            (float X, float Y, float Z) from = quad[edge];
            (float X, float Y, float Z) to = quad[(edge + 1) % quad.Count];

            (float X, float Y, float Z) along = (to.X - from.X, to.Y - from.Y, to.Z - from.Z);

            // The plane through this edge containing the basis normal: its normal is the edge
            // crossed with the normal, which points sideways out of the prism.
            (float X, float Y, float Z) inward = (
                (along.Y * overlay.BasisNormal.Z) - (along.Z * overlay.BasisNormal.Y),
                (along.Z * overlay.BasisNormal.X) - (along.X * overlay.BasisNormal.Z),
                (along.X * overlay.BasisNormal.Y) - (along.Y * overlay.BasisNormal.X));

            float length = MathF.Sqrt(
                (inward.X * inward.X) + (inward.Y * inward.Y) + (inward.Z * inward.Z));

            if (length < 1e-6f)
            {
                continue;
            }

            inward = (inward.X / length, inward.Y / length, inward.Z / length);

            float offset = (inward.X * from.X) + (inward.Y * from.Y) + (inward.Z * from.Z);

            if ((inward.X * middle.X) + (inward.Y * middle.Y) + (inward.Z * middle.Z) < offset)
            {
                inward = (-inward.X, -inward.Y, -inward.Z);
                offset = -offset;
            }

            // **No slack here, unlike the old clip.** That version needed a unit of give because
            // its fragments were bounded by face edges and the seams between them showed; these are
            // bounded by the overlay itself and tile exactly, so a unit of give would only paint a
            // unit beyond what the mapper drew.
            polygon = ClipToHalfSpace(polygon, inward, offset);
        }

        return polygon.Count < 3 ? [] : polygon;
    }

    /// <summary>Keeps the part of a polygon on the inward side of one plane.</summary>
    private static List<(float X, float Y, float Z)> ClipToHalfSpace(
        List<(float X, float Y, float Z)> polygon,
        (float X, float Y, float Z) normal,
        float offset)
    {
        List<(float X, float Y, float Z)> kept = new(polygon.Count + 1);

        for (int index = 0; index < polygon.Count; index++)
        {
            (float X, float Y, float Z) current = polygon[index];
            (float X, float Y, float Z) next = polygon[(index + 1) % polygon.Count];

            float here =
                (normal.X * current.X) + (normal.Y * current.Y) + (normal.Z * current.Z) - offset;

            float there =
                (normal.X * next.X) + (normal.Y * next.Y) + (normal.Z * next.Z) - offset;

            if (here >= 0f)
            {
                kept.Add(current);
            }

            // Crossing the plane in either direction adds the point where it crosses.
            if ((here >= 0f) != (there >= 0f) && MathF.Abs(here - there) > 1e-9f)
            {
                float step = here / (here - there);

                kept.Add((
                    current.X + ((next.X - current.X) * step),
                    current.Y + ((next.Y - current.Y) * step),
                    current.Z + ((next.Z - current.Z) * step)));
            }
        }

        return kept;
    }

    /// <summary>Where a point on an overlay falls in its texture.</summary>
    /// <remarks>
    /// **Recovered from the basis rather than carried on the corners**, because clipping creates
    /// points that were never corners. An overlay is planar and its basis is orthonormal, so the
    /// distance along each axis from the origin IS the position in the overlay's own space, and the
    /// texture range maps linearly onto the corners' extent in that space.
    /// </remarks>
    private static (float U, float V) TextureAt(BspOverlay overlay, float x, float y, float z)
    {
        (float X, float Y, float Z) from = (
            x - overlay.Origin.X, y - overlay.Origin.Y, z - overlay.Origin.Z);

        float along =
            (from.X * overlay.BasisU.X) + (from.Y * overlay.BasisU.Y) + (from.Z * overlay.BasisU.Z);

        float down =
            (from.X * overlay.BasisV.X) + (from.Y * overlay.BasisV.Y) + (from.Z * overlay.BasisV.Z);

        float leftmost = overlay.Corners.Min(corner => corner.X);
        float rightmost = overlay.Corners.Max(corner => corner.X);
        float topmost = overlay.Corners.Min(corner => corner.Y);
        float bottommost = overlay.Corners.Max(corner => corner.Y);

        return (
            Lerp(overlay.U.Start, overlay.U.End, Fraction(along, leftmost, rightmost)),
            Lerp(overlay.V.Start, overlay.V.End, Fraction(down, topmost, bottommost)));
    }

    private static float Fraction(float value, float start, float end) =>
        MathF.Abs(end - start) < 1e-6f ? 0f : (value - start) / (end - start);

    private static float Lerp(float start, float end, float fraction) =>
        start + ((end - start) * fraction);

    private static bool Touches(BspSurface surface, MapBounds bounds)
    {
        foreach (SurfaceVertex vertex in surface.Vertices)
        {
            if (vertex.X >= bounds.MinX && vertex.X <= bounds.MaxX &&
                vertex.Y >= bounds.MinY && vertex.Y <= bounds.MaxY)
            {
                return true;
            }
        }

        return false;
    }
}
