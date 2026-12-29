using System;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The window's own renderer draws grass in the view's fog (B1109): what <see cref="SpriteFogRenderTests"/> cannot say, whose target sets the fog itself.</summary>
/// <remarks>Its window is made hidden and never shown: the desktop is not touched.</remarks>
public sealed class Device3DGrassTests
{
    private const int Side = 64;

    /// <remarks>A black sprite over the whole view, 60 units off, in fog that is full from 30 on: the fog's color, 0.2, stored as it is. The control is the same with no fog.</remarks>
    [TestCase(false, 0)]
    [TestCase(true, 51)]
    public void DrawAndPresent_GrassInTheViewsFog_IsTheFogsColor(bool fogged, int expected)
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
            MapTexture white = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, 255 }), IsTransparent: true);
            byte red = 255;
            string? failed = null;

            // A world far behind the eye, which is there because a frame without one draws none of this.
            device.UploadWorld(
                new MapWorld(SceneDepthInAlphaConformanceTests.Wall(-4000f), [new WorldBatch(0, 0, 6)], [], []),
                MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(0)], ["LightmappedGeneric"]));
            device.SetDetailProps(
                [new BspDetailProp((60f, 0f, 0f), default, 0, Leaf: 0, DetailPropType.Sprite, Orientation: 2, SwayAmount: 0, ShapeAngle: 0, ShapeSize: 0, Scale: 1f)],
                [new BspDetailSprite((-200f, 200f), (200f, -200f), (0f, 0f), (1f, 1f))],
                white,
                controller: null,
                models: []);
            device.SetCamera(new FreeCamera { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f), Aspect = 1f });
            device.WorldFog = fogged ? new SceneFog(0f, 30f, 0.2f, 0.2f, 0.2f, 1f) : null;
            device.CaptureNextFrame(
                (width, height, bgra, stride) => red = bgra[(height / 2 * stride) + (width / 2 * 4) + 2],
                why => failed = why);
            device.DrawAndPresent(1f, 1f, 1f, []);
            device.FinishCapture();

            failed.ShouldBeNull();
            ((int)red).ShouldBeInRange(expected - 2, expected + 2);
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }
}
