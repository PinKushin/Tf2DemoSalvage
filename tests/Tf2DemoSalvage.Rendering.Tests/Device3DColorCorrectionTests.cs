using System;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The window's own renderer colors its frame by the map's tables, unless <c>mat_colorcorrection</c> is 0 (B1253;
/// <c>viewpostprocess.cpp:2325-2336</c>).
/// </summary>
/// <remarks>Its window is made hidden and never shown: the desktop is not touched.</remarks>
public sealed class Device3DColorCorrectionTests
{
    private const int Side = 64;

    /// <remarks>
    /// A table of black at half weight halves a white frame. **Turned off and on again on one device**, the next frame hears it, which is
    /// this viewer's own: TF2 reads the setting as a map loads (docs/ABOVE-VALVE.md).
    /// </remarks>
    [Test]
    public void DrawScene_WithAColorTable_IsColoredWhileTheSettingIsOn()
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
            MapAssets assets = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(255)], ["LightmappedGeneric"]);

            // With no map there is no view to finish and so no post-processing. This one's wall is far out of sight.
            device.UploadWorld(new MapWorld(SceneDepthInAlphaConformanceTests.Wall(-4000f), [new WorldBatch(0, 0, 6)], [], []), assets);
            device.UploadWorldTextures(assets);
            device.DisableBloom = true;
            device.SetCamera(new FreeCamera { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f });
            int plain = Red(device);
            plain.ShouldBeGreaterThan(200, "the control: a frame of the clear color");

            device.ColorCorrection = new ColorCorrectionDraw(0.5f, [(ColorTable.Read(new byte[ColorTable.Bytes]).ShouldNotBeNull(), 0.5f)]);
            int colored = Red(device);
            colored.ShouldBeInRange((plain / 2) - 1, (plain / 2) + 1);

            device.ColorCorrects = false;
            Red(device).ShouldBe(plain);
            device.ColorCorrects = true;
            Red(device).ShouldBe(colored);
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }

    private static int Red(Device3D device)
    {
        int red = -1;
        string? failed = null;

        device.CaptureNextFrame(
            (width, height, bgra, stride) => red = bgra[(height / 2 * stride) + (width / 2 * 4) + 2],
            why => failed = why);
        ((IViewerDevice)device).DrawScene(0.9f, 0.9f, 0.9f, [], [], null, null, null);
        device.FinishCapture();
        failed.ShouldBeNull();

        return red;
    }
}
