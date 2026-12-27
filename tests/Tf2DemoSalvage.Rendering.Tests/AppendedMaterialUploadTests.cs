using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// A model loaded after the level uploads only its own materials and keeps every other one on the device (D283 group D,
/// the loader port): the engine's late `GetModelForName` makes new material objects and touches no other.
/// </summary>
public sealed class AppendedMaterialUploadTests
{
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void UploadAppendedTextures_AfterALateModel_AddsOnlyItsMaterialsAndKeepsTheRest()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] map = File.ReadAllBytes(GameInstall.RequireFile($"maps/{MapCache.SmallMap}.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);

        int asked = assets.Textures.Count;
        (int level, nint first, int fullUploads) = target.UploadMaterials(assets, appended: false);

        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        (int grown, nint firstAfter, int fullAfter) = target.UploadMaterials(assets, appended: true);

        level.ShouldSatisfyAllConditions(
            () => level.ShouldBe(asked, "the control: the full upload holds the level's table"),
            () => grown.ShouldBe(assets.Textures.Count, "every appended material has a slot"),
            () => grown.ShouldBeGreaterThan(level),
            () => firstAfter.ShouldBe(first, "the level's own views are kept, not uploaded again"),
            () => fullAfter.ShouldBe(fullUploads, "no full upload ran"));
    }

    /// <summary>
    /// **One file is one texture on the device, whatever number of materials name it** (B968): the engine's `FindTexture`
    /// answers by name (`imaterialsystem.h:948`). The control: materials of different files have different views.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void UploadTextures_TwoMaterialsNamingOneFile_ShareOneView()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        // A large map, for files that several of its materials name; loaded by itself, as the shared one holds its images another way.
        MapAssets assets = MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp")), SharedGame.Archives, maximumTextureSize: 64);

        target.UploadMaterials(assets, appended: false);

        (object Levels, nint View)[] slots =
        [
            .. assets.Textures.Zip(target.MaterialViews)
                .Where(pair => pair.First is { IsModulate: false, IsCameraTarget: false, IsErrorTexture: false })
                .Select(pair => ((object)pair.First!.Value.Image.Levels, pair.Second)),
        ];
        IGrouping<object, (object Levels, nint View)>[] files = [.. slots.GroupBy(slot => slot.Levels)];

        files.ShouldSatisfyAllConditions(
            () => files.Count(file => file.Count() > 1).ShouldBeGreaterThan(10, "the control: files are named by several materials"),
            () => files.ShouldAllBe(file => file.Select(slot => slot.View).Distinct().Count() == 1),
            () => slots.Select(slot => slot.View).Distinct().Count().ShouldBe(files.Length, "the control: another file is another view"));
    }

    /// <summary>
    /// A level whose images stay in their files until the device takes them, as the viewer's do (B968), draws what the shared one draws, whose images are held
    /// in memory (<see cref="MapAssets.HoldImages"/>): the first 256 materials side by side. Every other test draws the held one.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void DrawWorld_ALevelReadAsTheDeviceTakesIt_DrawsWhatTheHeldOneDraws()
    {
        MapAssets held = MapCache.Load();
        MapAssets read = MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile($"maps/{MapCache.DefaultMap}.bsp")), SharedGame.Archives, maximumTextureSize: 64);
        int one = Enumerable.Range(0, held.Textures.Count).First(at => held.Textures[at] is { IsErrorTexture: false, Image.Levels.Count: > 1 });

        read.Textures.Count.ShouldBe(held.Textures.Count);
        read.Textures[one]!.Value.Image.Levels.GetType().ShouldNotBe(held.Textures[one]!.Value.Image.Levels.GetType(), "the control: one is in its file");

        (int Red, int Green, int Blue)[] drawn = Drawn(held);
        drawn.Distinct().Count().ShouldBeGreaterThan(500, "the control: the materials are drawn");
        Drawn(read).ShouldBe(drawn);

        static (int Red, int Green, int Blue)[] Drawn(MapAssets assets)
        {
            using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(256, 256), "no Direct3D on this machine");
            List<WorldVertex> vertices = [];
            List<WorldBatch> batches = [];

            for (int material = 0; material < 256 && material < assets.Textures.Count; material++)
            {
                float left = (material % 16 / 8f) - 1f;
                float low = (material / 16 / 8f) - 1f;
                batches.Add(new WorldBatch(material, vertices.Count, 6));

                foreach ((float u, float v) in (ReadOnlySpan<(float, float)>)[(0f, 0f), (1f, 1f), (1f, 0f), (0f, 0f), (0f, 1f), (1f, 1f)])
                {
                    vertices.Add(new WorldVertex(left + (u / 8f), low + (v / 8f), 0.5f, u, v, 0f, 0f, 0f, 1f, 1f, 1f));
                }
            }

            target.Clear(0f, 0f, 0f);
            target.DrawWorld(vertices, batches, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f], assets);

            return target.Pixels();
        }
    }

    /// <summary>
    /// **A late load on another thread waits out the tail upload** (review 3, Sonnet, Gemini, Fable): the checkpoint pass
    /// loads on its own thread (D271), and an append between the upload and its release would be bared before it was up.
    /// The control: once the gate is let go, the load appends.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void UnderLateGate_ALateLoadOnAnotherThread_AppendsOnlyAfterIt()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile($"maps/{MapCache.SmallMap}.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        int level = assets.Textures.Count;
        System.Threading.Tasks.Task? load = null;
        bool finishedInside = true;
        int countInside = -1;

        assets.UnderLateGate(() =>
        {
            load = System.Threading.Tasks.Task.Run(() => assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true));
            finishedInside = load.Wait(System.TimeSpan.FromSeconds(2));
            countInside = assets.Textures.Count;
        });

        load!.Wait();

        finishedInside.ShouldSatisfyAllConditions(
            () => finishedInside.ShouldBeFalse("the load waits for the gate"),
            () => countInside.ShouldBe(level),
            () => assets.Textures.Count.ShouldBeGreaterThan(level, "the control: it appends once the gate is free"));
    }

    /// <summary>
    /// **Both texture uploads take the late load's gate** (review 4, Sonnet, Fable, Gemini): with the gate held, as a late
    /// load holds it for its whole read, the level's upload and the tail's both wait. The control: once the gate is let go,
    /// the tail goes up.
    /// </summary>
    /// <param name="appended">Whether the upload is the tail's (<c>UploadAppendedTextures</c>) or the level's whole one.</param>
    [TestCase(true, TestName = "UploadAppendedTextures_WhileALateLoadHoldsTheGate_WaitsForIt")]
    [TestCase(false, TestName = "UploadTextures_WhileALateLoadHoldsTheGate_WaitsForIt")]
    [Category(TestCategories.MutationHeavy)]
    public void UploadMaterials_WhileALateLoadHoldsTheGate_WaitsForIt(bool appended)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] map = File.ReadAllBytes(GameInstall.RequireFile($"maps/{MapCache.SmallMap}.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        (int level, nint _, int _) = target.UploadMaterials(assets, appended: false);
        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        System.Threading.Tasks.Task<(int Materials, nint First, int FullUploads)>? upload = null;
        bool finishedInside = true;

        assets.UnderLateGate(() =>
        {
            upload = System.Threading.Tasks.Task.Run(() => target.UploadMaterials(assets, appended));
            finishedInside = upload.Wait(System.TimeSpan.FromSeconds(2));
        });

        int grown = upload!.Result.Materials;

        finishedInside.ShouldSatisfyAllConditions(
            () => finishedInside.ShouldBeFalse("the upload waits for the gate"),
            () => grown.ShouldBeGreaterThan(level, "the control: the tail goes up once the gate is free"));
    }

    [TestCase(true)]
    [TestCase(false)]
    [Category(TestCategories.MutationHeavy)]
    public void UploadAppendedTextures_OverAReleasedLevel_ReleasesTheTailsPixels(bool released)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] map = File.ReadAllBytes(GameInstall.RequireFile($"maps/{MapCache.SmallMap}.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        (int level, nint _, int _) = target.UploadMaterials(assets, appended: false);

        if (released)
        {
            assets.ReleaseUploaded();
        }

        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        int heldBefore = assets.Textures.Skip(level).Count(texture => texture is { Image.Levels.Count: > 0 });
        _ = target.UploadMaterials(assets, appended: true);
        int heldAfter = assets.Textures.Skip(level).Count(texture => texture is { Image.Levels.Count: > 0 });

        heldBefore.ShouldSatisfyAllConditions(
            () => heldBefore.ShouldBeGreaterThan(0, "the control: the late model decoded pixels for its materials"),
            () => heldAfter.ShouldBe(released ? 0 : heldBefore, "a released level lets the tail go once it is up"));
    }
}
