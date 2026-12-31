using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// How an overlay is cut to the faces it names, and which part of its picture each piece has (B134, B1250, B1251): engine.dll's <c>Overlay.cpp</c>,
/// read in the build of 2026-12-23, whose addresses the tests name.
/// </summary>
/// <remarks>
/// A mark's four corners hold the four corners of its picture whatever shape it was pulled into, so the marks here are Harvest's own road, none of them a
/// rectangle. On a rectangle this rule and the wrong one, the picture laid over the quad's bounds, say the same.
/// </remarks>
public sealed class OverlayFragmentCoverageTests
{
    /// <summary>Half the band's height; the overlay spans -32..32 about its origin in V.</summary>
    private const float HalfHeight = 32f;

    [Test]
    public void OnFace_AWallSplitInTwo_GivesBothHalvesTheSameBandHeight()
    {
        BspOverlay overlay = Band();

        // One wall, split at x = 100 into an uneven pair. Both faces are 256 tall; the band is 64.
        List<OverlayCorner> onLeft = [.. OverlayFragments.OnFace(Wall(fromX: 0f, toX: 100f, bottomZ: -128f, topZ: 128f), overlay).SelectMany(static piece => piece)];
        List<OverlayCorner> onRight = [.. OverlayFragments.OnFace(Wall(fromX: 100f, toX: 400f, bottomZ: -128f, topZ: 128f), overlay).SelectMany(static piece => piece)];

        Height(onLeft).ShouldBe(HalfHeight * 2f, 0.01f);
        Height(onRight).ShouldBe(HalfHeight * 2f, 0.01f);

        // They meet at the seam rather than leaving a gap.
        onLeft.Max(static corner => corner.At.X).ShouldBe(100f, 0.01f);
        onRight.Min(static corner => corner.At.X).ShouldBe(100f, 0.01f);
    }

    [Test]
    public void OnFace_AFaceOutsideTheBand_IsNotMarked()
    {
        OverlayFragments.OnFace(Wall(fromX: 0f, toX: 400f, bottomZ: -512f, topZ: -256f), Band()).ShouldBeEmpty();
    }

    /// <summary>`0x1801146f0` cuts by the triangles of the face's fan and passes over one of a square unit or less.</summary>
    [Test]
    public void OnFace_AFaceOfTinyTriangles_IsNotMarked()
    {
        OverlayFragments.OnFace(Wall(fromX: 0f, toX: 0.5f, bottomZ: -1.9f, topZ: 1.9f), Band()).ShouldBeEmpty();
        OverlayFragments.OnFace(Wall(fromX: 0f, toX: 0.5f, bottomZ: -4.1f, topZ: 4.1f), Band()).Count.ShouldBe(2);
    }

    /// <summary>
    /// A mark stands a tenth of a unit out of its wall whichever side of its node the wall is on: a face with `side` set has a `Normal` turned into the wall,
    /// and its mark stood behind it and was not seen (B1323). The word RED on <c>arena_lumberyard</c> is on such a wall.
    /// </summary>
    [TestCase(-1f)]
    [TestCase(1f)]
    public void OnFace_OnEitherSideOfItsNode_StandsOutOfTheWall(float normal)
    {
        BspSurface wall = Wall(fromX: 0f, toX: 400f, bottomZ: -128f, topZ: 128f) with { Normal = (0f, normal, 0f) };

        OverlayFragments.OnFace(wall, Band()).SelectMany(static piece => piece).ShouldAllBe(static corner => MathF.Abs(corner.At.Y + 0.1f) < 0.0001f);
    }

    /// <summary>
    /// A wall at 45 degrees to the mark: the piece is put on it along the MARK's normal (`0x180114a60`), so it keeps the mark's own height and stands on the
    /// wall, and it goes round as the wall does, or the cull drops it.
    /// </summary>
    [Test]
    public void OnFace_AWallAtAnAngle_IsMarkedAlongTheMarksNormal()
    {
        BspSurface slanted = Wall(fromX: 0f, toX: 400f, bottomZ: -128f, topZ: 128f) with
        {
            Vertices =
            [
                new SurfaceVertex(0f, 0f, -128f, 0f, 0f, 0f, 0f),
                new SurfaceVertex(400f, 400f, -128f, 0f, 0f, 0f, 0f),
                new SurfaceVertex(400f, 400f, 128f, 0f, 0f, 0f, 0f),
                new SurfaceVertex(0f, 0f, 128f, 0f, 0f, 0f, 0f),
            ],
            PlaneNormal = (MathF.Sqrt(0.5f), -MathF.Sqrt(0.5f), 0f),
        };

        List<List<OverlayCorner>> pieces = OverlayFragments.OnFace(slanted, Band());

        pieces.Count.ShouldBe(2);

        foreach (List<OverlayCorner> piece in pieces)
        {
            foreach (OverlayCorner corner in piece)
            {
                // It is drawn a tenth of a unit off the wall, along the wall's normal.
                Vector3 on = corner.At - (new Vector3(MathF.Sqrt(0.5f), -MathF.Sqrt(0.5f), 0f) * 0.1f);

                on.Y.ShouldBe(on.X, 0.001f);
                corner.Texture.X.ShouldBe(on.X / 400f, 0.0001f);
                corner.Texture.Y.ShouldBe((on.Z + HalfHeight) / 64f, 0.0001f);
            }

            // Clockwise as seen from the front, as the mark goes, though this wall's own corners go round the other way.
            Vector3.Dot(Vector3.Cross(piece[1].At - piece[0].At, piece[2].At - piece[0].At), new Vector3(1f, -1f, 0f)).ShouldBeLessThan(0f);
        }
    }

    /// <summary>
    /// A mark whose corners go round against its normal keeps its turn, so the cull drops it. 72 of 49,245 marks are such, and TF2 shows none of three
    /// looked at on <c>pd_watergate</c>. The control: the same mark the right way round turns the other way.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Fragments_OfAMarkWoundAgainstItsNormal_KeepItsTurn(bool wrong)
    {
        BspOverlay mark = OnGround(200f, 200f, wrong
            ? [(100f, -100f), (100f, 100f), (-100f, 100f), (-100f, -100f)]
            : [(-100f, -100f), (-100f, 100f), (100f, 100f), (100f, -100f)]);
        List<List<OverlayCorner>> pieces = [.. OverlayFragments.OnFace(Square(400f), mark), .. OverlayFragments.OnTerrain(FlatGround(), mark)];

        pieces.Count.ShouldBe(10, "two triangles of the face and eight of the ground");

        // Clockwise as seen from above is what a drawn face is.
        pieces.ShouldAllBe(piece => Vector3.Cross(piece[1].At - piece[0].At, piece[2].At - piece[0].At).Z > 0f == wrong);
    }

    /// <summary>
    /// Two pieces of Harvest's road, 13 and 12, laid end to end on one floor. Where they meet the first has the right edge of its picture and the second the
    /// left, all along the slanted seam, so the ruts go on. Laid over its bounds each stopped short of its edge by another amount.
    /// </summary>
    [Test]
    public void OnFace_TwoMarksLaidEndToEnd_MeetAtTheEdgesOfTheirPictures()
    {
        // The seam runs from ( 770, -195 ) up to ( 769, 65 ), and the floor is split across the middle of it.
        BspSurface floor = Floor(fromY: -1000f, toY: -65f);

        Vector2 west = TextureNear(OverlayFragments.OnFace(floor, RoadWest()), new Vector2(769.5f, -65f));
        Vector2 east = TextureNear(OverlayFragments.OnFace(floor, RoadEast()), new Vector2(770f, -65f));

        west.X.ShouldBe(1f, 0.0001f);
        west.Y.ShouldBe(0.5f, 0.0001f);
        east.X.ShouldBe(0f, 0.0001f);
        east.Y.ShouldBe(0.5f, 0.0001f);
    }

    /// <summary>On a plain face each corner of a piece reads the picture where it stands in the quad (`0x180114a60`), however the cuts came to it.</summary>
    [Test]
    public void OnFace_ACornerInsideASlantedMark_ReadsThePictureThere()
    {
        // The corner at ( 200, 200 ): halfway up, where the quad runs from 0 to 350.
        TextureNear(OverlayFragments.OnFace(Square(200f), Slanted()), new Vector2(200f, 200f)).ShouldSatisfyAllConditions(
            static texture => texture.X.ShouldBe(200f / 350f, 0.0001f),
            static texture => texture.Y.ShouldBe(0.5f, 0.0001f));
    }

    /// <summary>
    /// On terrain the picture goes along with the cuts and is not read again (`0x18010e9f0` copies it): the cut at the middle column runs from half the
    /// picture's width at the bottom to two thirds at the top, and the middle row halves that.
    /// </summary>
    [Test]
    public void OnTerrain_ACornerInsideASlantedMark_HasThePictureOfItsCuts()
    {
        TextureNear(OverlayFragments.OnTerrain(FlatGround(), Slanted()), new Vector2(200f, 200f)).ShouldSatisfyAllConditions(
            static texture => texture.X.ShouldBe((0.5f + (2f / 3f)) / 2f, 0.0001f),
            static texture => texture.Y.ShouldBe(0.5f, 0.0001f));
    }

    /// <summary>The pieces on terrain are its own triangles, cut along every column, row and second diagonal (`0x18010e490`): 8 for a grid of 2 by 2.</summary>
    [Test]
    public void OnTerrain_AMarkOverAllOfIt_HasAPieceForEachTriangleOfTheGrid()
    {
        List<List<OverlayCorner>> pieces = OverlayFragments.OnTerrain(FlatGround(), Slanted() with
        {
            Corners = [(-10f, -10f), (-10f, 410f), (410f, 410f), (410f, -10f)],
        });

        pieces.Count.ShouldBe(8);
        pieces.ShouldAllBe(static piece => piece.Count == 3);

        // Every triangle has the grid's middle or one of its corners at an even place, so none is cut across the other way.
        pieces.ShouldAllBe(static piece => piece.Any(static corner => Vector3.Distance(corner.At, new Vector3(200f, 200f, 0.1f)) < 0.01f));
    }

    /// <summary>
    /// On a displacement an overlay is cut on the flat face and lifted onto the ground, 0.1 up its normals (`0x18010e9f0`, B1250). Two cells by two, which
    /// rise to 40 out at the far top corner, by the lesser of how far across and how far up. The texture and the light go by the flat face, so they do not
    /// stretch. All the grid's lines meet in the middle of the band, so it falls into eight.
    /// </summary>
    [Test]
    public void OnTerrain_ARaisedCorner_LiftsTheFragmentOntoTheGround()
    {
        Vector3[] flat = [.. Enumerable.Range(0, 9).Select(static index => new Vector3(index % 3 * 200f, 0f, (index / 3 * 128f) - 128f))];
        Vector3[] raised = [.. flat.Select(static (at, index) => at with { Y = -20f * Math.Min(index % 3, index / 3) })];
        DisplacementPatch patch = new(
            [.. raised.Select(static (at, index) => new SurfaceVertex(at.X, at.Y, at.Z, 0f, 0f, index % 3 / 2f, index / 3 / 4f))],
            flat,
            new DisplacementMesh(3, raised, [.. Enumerable.Repeat(-Vector3.UnitY, 9)], [], []));

        List<List<OverlayCorner>> pieces = OverlayFragments.OnTerrain(patch, Band());

        pieces.Count.ShouldBe(8);
        pieces.SelectMany(static piece => piece).Max(static corner => corner.At.Y).ShouldBe(-0.1f, 0.001f, "the control: at the left edge the ground lies flat");

        foreach (List<OverlayCorner> piece in pieces)
        {
            foreach (OverlayCorner corner in piece)
            {
                float across = corner.At.X / 400f;
                float up = (corner.At.Z + 128f) / 256f;

                corner.At.Y.ShouldBe(-0.1f - (40f * MathF.Min(across, up)), 0.001f);
                corner.Texture.X.ShouldBe(across, 0.0001f);
                corner.Texture.Y.ShouldBe((corner.At.Z + HalfHeight) / 64f, 0.0001f);
                corner.Light.X.ShouldBe(across, 0.0001f);
                corner.Light.Y.ShouldBe(up * 0.5f, 0.0001f);
            }

            // A drawn face goes round clockwise as seen from its front, here along +Y, or it is culled; its normal is toward the front.
            Vector3.Cross(piece[1].At - piece[0].At, piece[2].At - piece[0].At).Y.ShouldBeGreaterThan(0f);
            OverlayFragments.NormalOf(piece).Y.ShouldBeLessThan(-0.9f);
        }
    }

    /// <summary>
    /// The ground stands over the flat point it is asked for (`0x1801773f0`, `0x18015d6d0`), on a face whose cells are no parallelograms too: 400 wide at
    /// the bottom and 200 at the top, rising to the right by as much as it goes right. The mark's own corners keep their places seen from above.
    /// </summary>
    [Test]
    public void OnTerrain_AFaceThatIsNoParallelogram_LiftsAPointStraightUp()
    {
        Vector3[] flat = [.. Enumerable.Range(0, 9).Select(static index => new Vector3(index % 3 * (400f - (index / 3 * 100f)) / 2f, index / 3 * 200f, 0f))];
        Vector3[] raised = [.. flat.Select(static at => at with { Z = at.X })];
        DisplacementPatch patch = new(
            [.. raised.Select(static at => new SurfaceVertex(at.X, at.Y, at.Z, 0f, 0f, 0f, 0f))],
            flat,
            new DisplacementMesh(3, raised, [.. Enumerable.Repeat(Vector3.UnitZ, 9)], [], []));

        List<OverlayCorner> corners =
            [.. OverlayFragments.OnTerrain(patch, OnGround(0f, 0f, [(50f, 50f), (50f, 300f), (150f, 300f), (150f, 50f)])).SelectMany(static piece => piece)];

        foreach (Vector3 corner in new Vector3[] { new(50f, 50f, 50.1f), new(50f, 300f, 50.1f), new(150f, 300f, 150.1f), new(150f, 50f, 150.1f) })
        {
            corners.Min(at => Vector3.Distance(at.At, corner)).ShouldBeLessThan(0.01f, $"{corner}");
        }
    }

    /// <summary>
    /// The control on a real map: every piece on Harvest's hills lies, with each of its corners, on one triangle of the ground as it is drawn, so the grid's
    /// diagonals are cut the way they are drawn. That says nothing where the two ways are one plane, so the cells whose diagonals pass each other by more
    /// than a unit are counted.
    /// </summary>
    [Test]
    public void OnTerrain_EveryMarkOfARealMap_LiesOnTheGroundAsDrawn()
    {
        ReadOnlyMemory<byte> map = File.ReadAllBytes(GameInstall.RequireFile("maps/koth_harvest_final.bsp"));
        BspTerrain terrain = BspTerrain.Create(map);
        Dictionary<int, BspSurface> faces = BspSurfaces.Read(map).ToDictionary(static surface => surface.FaceIndex);
        int pieces = 0;
        int off = 0;
        int telling = 0;

        foreach (BspOverlay overlay in BspOverlays.Read(map))
        {
            foreach (BspSurface face in overlay.Faces.Where(faces.ContainsKey).Select(at => faces[at]).Where(static face => face.IsDisplacement))
            {
                DisplacementPatch patch = terrain.ReadPatch(face).ShouldNotBeNull();
                int across = patch.Mesh.Side - 1;

                // On another face a line of the grid's numbers is not quite the edge of its flat triangles, so a corner may fall a little past one. And
                // where the ground is drawn with some of its grid left out, the marks still go by all of it. And the engine never scales a point's three
                // weights to add up to one, so in the sky's room, over 12,000 units from the origin, a rounding of 0.0001 moves a corner by a unit.
                if (Vector3.Distance(patch.Flat[0] + patch.Flat[^1], patch.Flat[across] + patch.Flat[across * patch.Mesh.Side]) > 0.01f ||
                    patch.Mesh.Indices.Count != across * across * 6 ||
                    patch.Flat[0].Length() > 8192f)
                {
                    continue;
                }

                foreach (List<OverlayCorner> piece in OverlayFragments.OnTerrain(patch, overlay))
                {
                    (float far, float twist) = Under(patch.Mesh, piece);

                    pieces++;
                    off += far > 0.11f ? 1 : 0;
                    telling += twist > 1f ? 1 : 0;
                }
            }
        }

        off.ShouldBe(0, $"of {pieces} pieces, {telling} on cells whose diagonals are not one plane");
        pieces.ShouldBeGreaterThan(2000,"the control: the map has marks on terrain");
        telling.ShouldBeGreaterThan(200, "the control: on many cells the two diagonals are not one plane");
    }

    /// <summary>
    /// On a real map a fragment on terrain goes round the same way as one on a plain face, which is what the cull keeps (B1250): each triangle of a
    /// displacement's flat grid, turned round, faces with its own face.
    /// </summary>
    [Test]
    public void ReadPatch_EveryDisplacement_IsWoundAgainstItsFaceAndStandsOnIt()
    {
        ReadOnlyMemory<byte> map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        BspTerrain terrain = BspTerrain.Create(map);
        int read = 0;

        foreach (BspSurface surface in BspSurfaces.Read(map).Where(static surface => surface.IsDisplacement))
        {
            DisplacementPatch patch = terrain.ReadPatch(surface).ShouldNotBeNull();
            Vector3 face = Across(Corner(surface, 0), Corner(surface, 1), Corner(surface, 2));

            IReadOnlyList<int> indices = patch.Mesh.Indices;

            for (int at = 0; at + 2 < indices.Count; at += 3)
            {
                Vector3 flat = Across(patch.Flat[indices[at]], patch.Flat[indices[at + 1]], patch.Flat[indices[at + 2]]);
                Vector3.Dot(flat, face).ShouldBeLessThan(0f, $"face {surface.FaceIndex}");
            }

            patch.Flat[0].ShouldBeOneOf([.. Enumerable.Range(0, 4).Select(corner => Corner(surface, corner))]);
            read++;
        }

        read.ShouldBeGreaterThan(100, "the control: the map has terrain");

        static Vector3 Across(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross(b - a, c - a);

        static Vector3 Corner(BspSurface surface, int corner) =>
            new(surface.Vertices[corner].X, surface.Vertices[corner].Y, surface.Vertices[corner].Z);
    }

    /// <summary>
    /// How far the farthest corner of a piece is from the triangle of the ground it lies on best, and how far that triangle's cell's two diagonals pass each
    /// other.
    /// </summary>
    private static (float Off, float Twist) Under(DisplacementMesh ground, List<OverlayCorner> piece)
    {
        (float off, float twist) = (float.PositiveInfinity, 0f);

        for (int at = 0; at + 2 < ground.Indices.Count; at += 3)
        {
            int[] corners = [ground.Indices[at], ground.Indices[at + 1], ground.Indices[at + 2]];
            float farthest = piece.Max(corner => From(ground.Positions[corners[0]], ground.Positions[corners[1]], ground.Positions[corners[2]], corner.At));

            if (farthest >= off)
            {
                continue;
            }

            int near = (corners.Min(corner => corner / ground.Side) * ground.Side) + corners.Min(corner => corner % ground.Side);

            (off, twist) = (farthest, Vector3.Distance(
                (ground.Positions[near] + ground.Positions[near + ground.Side + 1]) / 2f,
                (ground.Positions[near + 1] + ground.Positions[near + ground.Side]) / 2f));
        }

        return (off, twist);
    }

    /// <summary>How far a point is from a triangle: from its inside, or from the nearest of its edges.</summary>
    private static float From(Vector3 a, Vector3 b, Vector3 c, Vector3 point)
    {
        Vector3 across = Vector3.Cross(b - a, c - a);
        float whole = across.LengthSquared();
        float ofB = Vector3.Dot(Vector3.Cross(point - a, c - a), across) / whole;
        float ofC = Vector3.Dot(Vector3.Cross(b - a, point - a), across) / whole;

        return ofB >= 0f && ofC >= 0f && ofB + ofC <= 1f
            ? MathF.Abs(Vector3.Dot(point - a, across)) / MathF.Sqrt(whole)
            : MathF.Min(FromEdge(a, b), MathF.Min(FromEdge(b, c), FromEdge(c, a)));

        float FromEdge(Vector3 from, Vector3 to) =>
            Vector3.Distance(point, from + ((to - from) * Math.Clamp(Vector3.Dot(point - from, to - from) / (to - from).LengthSquared(), 0f, 1f)));
    }

    /// <summary>The picture at the piece's corner that stands at a place, seen from above.</summary>
    private static Vector2 TextureNear(List<List<OverlayCorner>> pieces, Vector2 place) =>
        pieces.SelectMany(static piece => piece)
            .First(corner => Vector2.Distance(new Vector2(corner.At.X, corner.At.Y), place) < 0.01f)
            .Texture;

    /// <summary>A 400-long, 64-tall band on the y = 0 wall, facing -Y.</summary>
    private static BspOverlay Band() =>
        new(
            Id: 1,
            TexInfo: 0,
            MaterialIndex: 0,
            RenderOrder: 0,
            Faces: [0, 1],
            U: (0f, 1f),
            V: (0f, 1f),
            Corners: [(-200f, -HalfHeight), (-200f, HalfHeight), (200f, HalfHeight), (200f, -HalfHeight)],
            Origin: (200f, 0f, 0f),
            BasisNormal: (0f, -1f, 0f),
            BasisU: (1f, 0f, 0f),
            BasisV: (0f, 0f, 1f));

    /// <summary>`koth_harvest_final`'s overlay 13, a piece of its road, as the map has it.</summary>
    private static BspOverlay RoadWest() => OnGround(673f, -44f, [(-98f, -111f), (-95f, 153f), (96f, 109f), (97f, -151f)]);

    /// <summary>Its overlay 12, the next piece east.</summary>
    private static BspOverlay RoadEast() => OnGround(899f, -96f, [(-128f, -99f), (-130f, 161f), (128f, 98f), (130f, -160f)]);

    /// <summary>A mark 400 wide at the bottom and 300 at the top.</summary>
    private static BspOverlay Slanted() => OnGround(0f, 0f, [(0f, 0f), (0f, 400f), (300f, 400f), (400f, 0f)]);

    private static BspOverlay OnGround(float x, float y, IReadOnlyList<(float X, float Y)> corners) =>
        Band() with
        {
            Corners = corners,
            Origin = (x, y, 0f),
            BasisNormal = (0f, 0f, 1f),
            BasisU = (1f, 0f, 0f),
            BasisV = (0f, 1f, 0f),
        };

    /// <summary>A flat displacement of 2 by 2 cells, 400 square.</summary>
    private static DisplacementPatch FlatGround()
    {
        Vector3[] flat = [.. Enumerable.Range(0, 9).Select(static index => new Vector3(index % 3 * 200f, index / 3 * 200f, 0f))];

        return new DisplacementPatch(
            [.. flat.Select(static at => new SurfaceVertex(at.X, at.Y, at.Z, 0f, 0f, 0f, 0f))],
            flat,
            new DisplacementMesh(3, flat, [.. Enumerable.Repeat(Vector3.UnitZ, 9)], [], []));
    }

    private static BspSurface Floor(float fromY, float toY) =>
        OnFloor((0f, fromY), (0f, toY), (2000f, toY), (2000f, fromY));

    /// <summary>From a corner whose edges cut the slanted mark across first, so what the cuts carry is not what stands there.</summary>
    private static BspSurface Square(float side) => OnFloor((side, 0f), (side, side), (0f, side), (0f, 0f));

    private static BspSurface OnFloor(params (float X, float Y)[] corners) =>
        Wall(0f, 1f, 0f, 1f) with
        {
            Vertices = [.. corners.Select(static corner => new SurfaceVertex(corner.X, corner.Y, 0f, 0f, 0f, 0f, 0f))],
            PlaneNormal = (0f, 0f, 1f),
        };

    /// <summary>A rectangle of wall in the y = 0 plane, facing -Y.</summary>
    private static BspSurface Wall(float fromX, float toX, float bottomZ, float topZ) =>
        new(
            FaceIndex: 0,
            Vertices:
            [
                new SurfaceVertex(fromX, 0f, bottomZ, 0f, 0f, 0f, 0f),
                new SurfaceVertex(toX, 0f, bottomZ, 1f, 0f, 1f, 0f),
                new SurfaceVertex(toX, 0f, topZ, 1f, 1f, 1f, 1f),
                new SurfaceVertex(fromX, 0f, topZ, 0f, 1f, 0f, 1f),
            ],
            MaterialIndex: 0,
            Lightmap: default,
            Normal: (0f, -1f, 0f),
            Flags: SurfaceProperties.None,
            DisplacementIndex: -1,
            PlaneNormal: (0f, -1f, 0f));

    private static float Height(List<OverlayCorner> corners) =>
        corners.Max(static corner => corner.At.Z) - corners.Min(static corner => corner.At.Z);
}
