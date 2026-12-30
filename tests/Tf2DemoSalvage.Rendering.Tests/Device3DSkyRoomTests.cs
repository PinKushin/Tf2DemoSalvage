using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The window's own renderer draws the 3D sky whatever stands in its room (B1252): <c>CSkyboxView::Draw</c> (<c>viewrender.cpp:4994</c>) asks nothing
/// after <c>PreRender3dSkyboxWorld</c>. The rooms of <c>cp_process_f12</c>, <c>koth_product_final</c> and <c>cp_snakewater_final1</c> are models alone.
/// </summary>
/// <remarks>Its window is made hidden and never shown: the desktop is not touched.</remarks>
public sealed class Device3DSkyRoomTests
{
    private const int Side = 64;
    private const float Room = -200f;
    private const string Hill = "models/hill.mdl";

    private static readonly AmbientCube White = new((1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f));

    /// <remarks>
    /// A white card a hundred units before the sky's eye fills the view over a black clear, in the opaque pass or in the translucent walk over the room's
    /// leaves. The room's one leaf is in view and has no face. The control: <c>r_3dsky 0</c> draws none.
    /// </remarks>
    [TestCase(1, false, true)]
    [TestCase(1, true, true)]
    [TestCase(0, false, false)]
    public void DrawScene_ASkyRoomOfAModelAndNoFace_IsDrawn(int r3dSky, bool translucent, bool drawn)
    {
        if (!OperatingSystem.IsWindows() || !Direct3DApi.IsAvailable)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        nint window = Device3DSoftParticleTests.CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, Side, Side, 0, 0, 0, 0);
        window.ShouldNotBe(0, "a hidden window to bind the swap chain to");

        try
        {
            using Device3D device = Device3D.Create(window, Side, Side, NullLoggerFactory.Instance);
            MapAssets assets = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(255, translucent: translucent)], ["VertexLitGeneric"]);
            WorldCulling culling = TwoFaceMap.Culling(skyArea: 1, sky: true, roomOfModels: true);
            EntityModelSet models = new();
            byte red = 0;
            string? failed = null;

            models.Add(
                [new SceneProp(1, Hill, SceneModelKind.Studio, new ScenePose { Scale = 1f }, null)],
                static _ => new PropModels.ModelFrames([Card()], new Dictionary<int, (int, int, float)>(), [0], [false]));

            device.UploadWorld(new MapWorld(SceneDepthInAlphaConformanceTests.Wall(-4000f), [new WorldBatch(0, 0, 6)], [], []), assets);
            device.UploadWorldTextures(assets);
            device.UploadModels(models);
            device.SetWorldCulling(culling);
            device.SetSkyCamera(((0f, 0f, Room), 16f));
            device.Draw3dSky = r3dSky;
            device.SetCamera(new FreeCamera { Origin = (0f, 0f, 16f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f });

            // The premise: what is asked of the room's faces comes back empty while its leaf is seen, so the scene files its models there.
            (device.Views.SkyLeaves?.Count ?? 0).ShouldBe(drawn ? 1 : 0);
            culling.SkySurfaces.Count.ShouldBe(0);

            device.CaptureNextFrame(
                (width, height, bgra, stride) => red = bgra[(height / 2 * stride) + (width / 2 * 4) + 2],
                why => failed = why);
            ((IViewerDevice)device).DrawScene(
                0f, 0f, 0f, [], [new ModelInstance(Hill, Identity(), White, null, SizeBucket: 0, InSky: true)], null, null, null);
            device.FinishCapture();

            failed.ShouldBeNull();
            (red > 100).ShouldBe(drawn, $"red {red}");
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }

    /// <summary>A card across the view, a hundred units along x from the sky's eye, both ways round.</summary>
    private static PropVertex[] Card()
    {
        PropVertex low = At(-200f, -200f), left = At(200f, -200f), high = At(200f, 200f), right = At(-200f, 200f);

        return [low, left, high, low, high, right, low, high, left, low, right, high];

        static PropVertex At(float y, float z) => new(100f, y, Room + z, 0.5f, 0.5f, 0);
    }

    private static float[] Identity() => [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];
}
