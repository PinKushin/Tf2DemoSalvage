using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The level's release of its pixels after its upload (B407, ours: the engine keeps no CPU copy to release), with a late
/// model the checkpoint pass loads on its own thread (D271) in the way. On a real map, through <see cref="WorldPresenter"/>.
/// </summary>
public sealed class WorldPresenterReleaseTests
{
    /// <summary>
    /// **The level's upload sends a late model's tail before it releases, under the late load's gate** (review 5, Sonnet,
    /// Fable; review 6, Fable, Sonnet): a model appended after the textures went up is handed to the tail upload with its
    /// pixels still held, the release follows, and a load on another thread waits for the release. The control: the tail is
    /// there to send, and the waiting load appends once the call is done, keeping its pixels for its own upload. That both
    /// share ONE hold is caught only when the waiting load wins the race into a gap between them (review 7, Fable): a load
    /// that lands there is released bare.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Project_ALateModelAfterTheTextures_SendsItsTailBeforeTheRelease()
    {
        byte[] bytes = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        LoadedMap map = LoadedMap.Read(
            bytes, SharedGame.Content, null, [], textureQuality: 0, NullLoggerFactory.Instance, "cp_process_final");
        MapAssets assets = map.Assets.ShouldNotBeNull();
        TailUpload upload = new(assets);

        WorldUpload result = new WorldPresenter(NullLogger.Instance).Project(
            map, upload, new float[16], surfaceColours: false, (8, 8), NullLoggerFactory.Instance);
        upload.Waiting.ShouldNotBeNull().Wait();

        result.ShouldSatisfyAllConditions(
            () => result.Uploaded.ShouldBeTrue(result.Problem),
            () => upload.TailSent.ShouldBeGreaterThan(upload.LevelSent, "the control: a tail was there to send"),
            () => upload.TailHeld.ShouldBeGreaterThan(0, "the tail goes with its pixels"),
            () => upload.LoadedInside.ShouldBeFalse("a load on another thread waits for the release"),
            () => assets.Textures.Count.ShouldBeGreaterThan(upload.TailSent, "the control: it appends once the gate is free"),
            () => assets.Textures.Skip(upload.TailSent).Count(texture => texture is { Image.Levels.Count: > 0 })
                .ShouldBeGreaterThan(0, "appended after the release, it keeps its pixels for its own upload"),
            () => assets.Released.ShouldBeTrue("the release follows the tail"));
    }

    /// <summary>A device that uploads nothing, loads a late model between the level's textures and its geometry, and
    /// records what the tail upload was handed, starting a second load on another thread while it is.</summary>
    /// <param name="level">The level's assets, which the late models append to.</param>
    private sealed class TailUpload(MapAssets level) : IWorldUpload
    {
        public int LevelSent { get; private set; }

        public int TailSent { get; private set; }

        public int TailHeld { get; private set; }

        public bool LoadedInside { get; private set; } = true;

        public Task? Waiting { get; private set; }

        public bool HasWorld { get; private set; }

        public bool HasWorldTextures { get; private set; }

        public void UploadWorldTextures(MapAssets assets)
        {
            LevelSent = assets.Textures.Count;
            HasWorldTextures = true;
        }

        public void UploadAppendedWorldTextures(MapAssets assets)
        {
            TailSent = assets.Textures.Count;
            TailHeld = assets.Textures.Skip(LevelSent).Count(texture => texture is { Image.Levels.Count: > 0 });
            Waiting = Task.Run(() => level.LoadModel("models/player/items/scout/scout_cap.mdl", mustSkin: true));
            LoadedInside = Waiting.Wait(System.TimeSpan.FromSeconds(2));
        }

        public void UploadWorldGeometry(MapWorld world)
        {
            level.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
            HasWorld = true;
        }

        public void SetWorldCulling(WorldCulling? culling)
        {
        }

        public void SetSkyCamera(((float X, float Y, float Z) Origin, float Scale)? skyCamera)
        {
        }

        public void SetSkyFaces(IReadOnlyList<MapTexture?> faces)
        {
        }

        public void SetDetailProps(
            IReadOnlyList<Content.Bsp.BspDetailProp> props,
            IReadOnlyList<Content.Bsp.BspDetailSprite> rectangles,
            MapTexture? sheet,
            (float FadeStart, float FadeEnd)? controller,
            IReadOnlyList<string> models)
        {
        }

        public void SetCamera(float[] matrix, bool surfaceColours = false)
        {
        }

        public void ClearWorld()
        {
        }
    }
}
