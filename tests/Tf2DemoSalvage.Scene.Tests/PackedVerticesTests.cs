using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>How the set packs a model's corners into its one vertex list, and what a panel's load does with it (finding 80).</summary>
public sealed class PackedVerticesTests
{
    private const string Path = "models/player/test.mdl";

    /// <summary>Four corners in two materials, interleaved, so the packing reorders them; distinct values everywhere.</summary>
    private static PropModels.ModelFrames Skinned(string path) =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 2f, 3f, 0.1f, 0.2f, MaterialIndex: 5, NormalX: 1f) { Weights = (1f, 0f, 0f), Bones = (2, 0, 0), TangentX = 0.5f },
                    new(4f, 5f, 6f, 0.3f, 0.4f, MaterialIndex: 7, NormalY: 1f) { Weights = (0.5f, 0.5f, 0f), Bones = (1, 3, 0), TangentW = -1f },
                    new(7f, 8f, 9f, 0.5f, 0.6f, MaterialIndex: 5, NormalZ: 1f) { Weights = (0.25f, 0.75f, 0f), Bones = (4, 1, 0) },
                    new(1.5f, 2.5f, 3.5f, 0.7f, 0.8f, MaterialIndex: 7) { Weights = (1f, 0f, 0f), Bones = (6, 0, 0) },
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true]);

    /// <remarks>
    /// **A corner's face edge survives the packing** (B803): a brush entity's surfaces are packed like a studio model's, and
    /// `mat_wireframe 3` outlines only the edges that are its polygon's (`engine.dll` `FUN_1800e6780`). Corners 0 and 2 say
    /// false here, and the packing puts them in buffer slots 0 and 1.
    /// </remarks>
    [Test]
    public void Precache_CornersMarkedAsFaceEdges_PackTheMarkInTheirOrder()
    {
        PropModels.ModelFrames model = Skinned(Path);
        PropModels.ModelFrames marked =
            model with { Geometry = [[.. model.Geometry[0].Select((corner, index) => corner with { FaceEdge = index is 1 or 3 })]] };
        EntityModelSet models = new() { Geometry = _ => marked };

        models.Precache([Path]);

        models.Vertices.Select(vertex => vertex.FaceEdge).ShouldBe([false, false, true, true]);
        models.Vertices.Select(vertex => vertex.X).ShouldBe([1f, 7f, 4f, 1.5f], "the control: packing reordered the corners");
    }

    /// <remarks>
    /// **A vertex is made when it is read** (B968), so every model's must be found by its place in the one list, in any order
    /// asked: the batches' offsets are into it. Three models told apart by X, then the static prop's own, packed after them;
    /// the static prop naming an earlier model packs nothing.
    /// </remarks>
    [Test]
    public void Vertices_SeveralModels_AreEachFoundAtTheirPlace()
    {
        static SceneProp Static(string path) => new(-1, path, SceneModelKind.Studio, new ScenePose());
        static float Mark(string path) => 100f * (path[7] - 'a');
        EntityModelSet models = new()
        {
            Geometry = path => Skinned(path) is { } model
                ? model with { Geometry = [[.. model.Geometry[0].Select(corner => corner with { X = corner.X + Mark(path) })]] }
                : null,
            StaticProps = [Static("models/a.mdl"), Static("models/d.mdl"), Static("models/d.mdl")],
        };

        models.Precache(["models/a.mdl", "models/b.mdl", "models/c.mdl"]);

        float[] expected = [1f, 7f, 4f, 1.5f, 101f, 107f, 104f, 101.5f, 201f, 207f, 204f, 201.5f, 301f, 307f, 304f, 301.5f];

        models.Vertices.Select(vertex => vertex.X).ShouldBe(expected);
        Enumerable.Range(0, 16).Reverse().Select(at => models.Vertices[at].X).ShouldBe(expected.Reverse());
        models.Batches("models/c.mdl").Select(batch => models.Vertices[batch.FirstVertex].X).ShouldBe([201f, 204f]);
        Should.Throw<ArgumentOutOfRangeException>(() => models.Vertices[16]);
    }

    /// <remarks>
    /// **A shared vertex goes to the device once, and each corner names it** (B968). Two triangles of a quad in two materials,
    /// interleaved so the packing reorders them, in three frames: four vertices a frame, and every corner drawn through its
    /// index is the corner the set packed. The streams laid beside the vertices — a face's deltas, baked colours — follow
    /// <c>PackedOrder</c>, so it names each kept vertex's corner.
    /// </remarks>
    [Test]
    public void MeshOf_CornersThatShareVertices_IndexesThemOnceEach()
    {
        static SharedCorners Quad(float by)
        {
            SharedCorners corners = new(6);

            foreach ((int group, int vertex) in new[] { (0, 0), (0, 1), (1, 0), (0, 0), (1, 0), (1, 1) })
            {
                if (!corners.TryAdd(group, vertex))
                {
                    corners.Add(group, vertex, new PropVertex((10f * group) + vertex + by, 0f, 0f, 0f, 0f, MaterialIndex: 5 + group));
                }
            }

            return corners;
        }

        PropModels.ModelFrames model = Skinned(Path) with
        {
            Geometry = [Quad(0f), Quad(100f), Quad(200f)],
            Layout = new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 3, 1f) },
        };
        EntityModelSet models = new() { Geometry = _ => model };

        models.Precache([Path]);

        EntityModelSet.IndexedMesh mesh = models.MeshOf(Path).ShouldNotBeNull();

        models.Vertices.Count.ShouldBe(18, "the control: six corners a frame");
        mesh.Vertices.Count.ShouldBe(12);
        mesh.Indices.Select(index => mesh.Vertices[index]).ShouldBe(models.Vertices);
        models.PackedOrder(Path).ShouldBe([0, 1, 2, 5, 0, 1, 2, 5, 0, 1, 2, 5]);
    }

    /// <remarks>
    /// A brush entity's corners are each a vertex: its outline and its faces' planes count them (B803). The control: it packed.
    /// </remarks>
    [Test]
    public void MeshOf_CornersOfTheirOwn_IsNull()
    {
        EntityModelSet models = new() { Geometry = Skinned };

        models.Precache([Path]);

        models.MeshOf(Path).ShouldBeNull();
        models.Vertices.Count.ShouldBe(4);
    }

    /// <remarks>Both poses ride in one vertex: the frame it is, and the frame it blends toward (`NextOf`: 1, 0, 1 of three).</remarks>
    [Test]
    public void Vertices_AModelOfThreeFrames_CarryTheFrameTheyBlendToward()
    {
        PropModels.ModelFrames one = Skinned(Path);
        IReadOnlyList<PropVertex> Moved(float by) => [.. one.Geometry[0].Select(corner => corner with { X = corner.X + by })];
        PropModels.ModelFrames three = one with
        {
            Geometry = [one.Geometry[0], Moved(50f), Moved(70f)],
            Layout = new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 3, 1f) },
        };
        EntityModelSet models = new() { Geometry = _ => three };

        models.Precache([Path]);

        models.Vertices.Select(vertex => (vertex.X, vertex.NextX)).ShouldBe(
        [
            (1f, 51f), (7f, 57f), (4f, 54f), (1.5f, 51.5f),
            (51f, 1f), (57f, 7f), (54f, 4f), (51.5f, 1.5f),
            (71f, 51f), (77f, 57f), (74f, 54f), (71.5f, 51.5f),
        ]);
    }

    /// <remarks>
    /// **A model panel's flexed mesh is spread over the order the set packed** (B779): the panels reach the set as their
    /// <see cref="Hud.IMdlCache"/>, and a face in any other order moves the wrong vertices. Packing groups the corners by
    /// material, so buffer vertices 0..3 carry corners 0, 2, 1, 3; a model never packed answers none.
    /// </remarks>
    [Test]
    public void PackedOrder_APackedModel_IsTheCornerEachBufferVertexCarries()
    {
        Hud.IMdlCache models = new EntityModelSet { Geometry = Skinned };

        ((EntityModelSet)models).Precache([Path]);

        models.PackedOrder(Path).ShouldBe([0, 2, 1, 3]);
        models.PackedOrder("models/never.mdl").ShouldBeNull();
    }

    /// <remarks>
    /// **A panel's set-up loads its model in the call** (B779 review 15; `InitializeAsClientEntity`, basemodelpanel.cpp:407):
    /// a model nothing packed is packed by the ask, with its order. The control: the lookup alone found nothing.
    /// </remarks>
    [Test]
    public void LoadMdl_AModelNothingPacked_PacksItInTheCall()
    {
        EntityModelSet models = new() { Geometry = Skinned };
        models.FindMdl(Path).ShouldBeNull("the control: nothing packed it");

        models.LoadMdl(Path).ShouldNotBeNull();

        models.FindMdl(Path).ShouldNotBeNull();
        models.PackedOrder(Path).ShouldBe([0, 2, 1, 3]);
    }

    /// <remarks>
    /// **A panel's load packs that model alone** (B779 review 17 item 3): the engine's load brings one model in
    /// (`InitializeAsClientEntity`, basemodelpanel.cpp:407; `FindMDL`, mdlpanel.cpp:185). The static props pack once a level,
    /// after the moment's own props, at the first `Add` (finding 83 item 1) — a HUD event's load in a skip must not run
    /// that first, ahead of the moment. Here a level with one static prop: the panel's load packs its model and neither
    /// the static prop nor its lighting. The control: the moment's `Add` after it packs the static prop and lights it.
    /// </remarks>
    [Test]
    public void LoadMdl_ALevelWithStaticProps_PacksOnlyTheAskedModel()
    {
        const string still = "models/props/still.mdl";
        int lit = 0;
        EntityModelSet models = new()
        {
            Geometry = Skinned,
            StaticProps = [new SceneProp(7, still, SceneMath.Classify(still), default)],
            StaticLightingPrecached = _ => lit++,
        };

        models.LoadMdl(Path).ShouldNotBeNull();

        (models.FindMdl(still), lit).ShouldBe((null, 0));

        models.Add([]);
        (models.FindMdl(still) is not null, lit).ShouldBe((true, 1), "the control: the moment's first Add packs the statics");
    }

    /// <remarks>
    /// **A model that fails to load is read once a level** (B779 review 15): `LoadMdl` packs through `PackCounted` (review
    /// 17), which remembers the failure until the level's end, so a panel asking every paint does not reach the loader again.
    /// The control: the first ask read it.
    /// </remarks>
    [Test]
    public void LoadMdl_AModelThatFailsToLoad_ReadsItOnce()
    {
        int reads = 0;
        EntityModelSet models = new() { Geometry = path => { reads++; return null; } };

        models.LoadMdl(Path).ShouldBeNull();
        int first = reads;
        models.LoadMdl(Path).ShouldBeNull();

        first.ShouldBe(1, "the control: the first ask read it");
        reads.ShouldBe(1);
    }

    /// <remarks>
    /// **A panel's model is packed again on the next level** (B779 review 2 item 1, now through the load in the call): the
    /// HUD outlives a level (`ViewerPresenter.ClearMap` reaches <see cref="EntityModelSet.LevelShutdown"/>), and a panel
    /// that keeps its path asks again at its next paint, so the next map packs it again with its order. The controls: the
    /// first level packed it, and the shutdown forgot it.
    /// </remarks>
    [Test]
    public void LoadMdl_AfterALevelShutdown_PacksTheModelAgain()
    {
        EntityModelSet models = new() { Geometry = Skinned };

        models.LoadMdl(Path);
        models.PackedOrder(Path).ShouldNotBeNull("the control: the first level packed it");

        models.LevelShutdown();
        models.PackedOrder(Path).ShouldBeNull("the control: the shutdown forgot it");

        models.LoadMdl(Path).ShouldNotBeNull();
        models.PackedOrder(Path).ShouldBe([0, 2, 1, 3]);
    }

    /// <remarks>
    /// **A panel's ask costs nothing per paint once answered** (B779 review 3 item 3, now through the load in the call): a
    /// CMDL panel reads its model on every paint, so a packed model, a remembered failure and a path the packer refuses (no
    /// studio model: `CanDraw`, review 16 item 2) each answer without allocating. Least over eight asks after the first.
    /// The controls: the first asks packed one and failed the other two.
    /// </remarks>
    [Test]
    public void LoadMdl_APackedModelARememberedFailureAndARefusedPath_AllocateNothing()
    {
        const string missing = "models/missing.mdl";
        const string sprite = "sprites/glow01.vmt";
        EntityModelSet models = new() { Geometry = path => path == Path ? Skinned(path) : null };
        long least = long.MaxValue;

        models.LoadMdl(Path).ShouldNotBeNull("the control: packed");
        models.LoadMdl(missing).ShouldBeNull("the control: failed");
        models.LoadMdl(sprite).ShouldBeNull("the control: refused");

        for (int run = 0; run < 8; run++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            models.LoadMdl(Path);
            models.LoadMdl(missing);
            models.LoadMdl(sprite);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        least.ShouldBe(0L);
    }

    /// <remarks>
    /// **A failure remembered before the level's loader is bound does not outlive the bind** (B779 review 20 item 5): a read
    /// between a level's end and the next map's `Geometry` asks a loader that has nothing (`NoGeometry`), and that answer is
    /// the gap's, not the file's. Binding the next loader forgets it, as B363's `Precache` forgets an empty entry. The
    /// controls: the gap's ask failed, and the loader alone has the model.
    /// </remarks>
    [Test]
    public void LoadMdl_AFailureBeforeTheLoaderIsBound_LoadsOnceItIs()
    {
        EntityModelSet models = new();

        models.LoadMdl(Path).ShouldBeNull("the control: nothing bound yet");
        int generation = models.LoaderGeneration;

        models.Geometry = Skinned;

        models.LoaderGeneration.ShouldBe(generation + 1);
        models.LoadMdl(Path).ShouldNotBeNull();
    }

    /// <remarks>
    /// **A refused path is not a model** (B779 review 18 item 6): remembered apart from the packed set, so `Count` and
    /// `Paths` — the "entity models: N packed" line and the device's upload — see the models alone. The control: the
    /// refused path is answered null.
    /// </remarks>
    [Test]
    public void LoadMdl_ARefusedPath_IsNotCountedAsAModel()
    {
        const string sprite = "sprites/glow01.vmt";
        EntityModelSet models = new() { Geometry = Skinned };

        int reads = 0;
        models.Geometry = path => { reads++; return Skinned(path); };
        models.LoadMdl(Path).ShouldNotBeNull("a real model still loads");
        int count = models.Count;
        int readsBefore = reads;
        models.LoadMdl(sprite).ShouldBeNull("the control");
        models.LoadMdl(sprite).ShouldBeNull();

        (models.Count, models.Paths.Contains(sprite), reads).ShouldBe((count, false, readsBefore), "refused without asking the loader");
        models.LoadMdl("models/other.mdl").ShouldNotBeNull("another real model still loads after the refusal");
    }
}
