using System;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The window's own renderer gives the main view's particles the depth to fade against (B1081). Every other picture here is
/// <see cref="OffscreenTarget"/>'s, which has a hookup of its own, so taking `UpdateFullScreenDepthTexture` out of <see cref="Device3D.DrawFrame"/>
/// (`viewrender.cpp:4511-4529`) turned nothing red.
/// </summary>
/// <remarks>Its window is made hidden and never shown: the desktop is not touched.</remarks>
public sealed partial class Device3DSoftParticleTests
{
    private const int Side = 64;

    /// <remarks>A card 25 units before a wall 100 away, over 50: half its light. The control is the same card with a hard edge.</remarks>
    [Test]
    public void DrawAndPresent_ACardBeforeAWall_FadesInTheMainView()
    {
        if (!OperatingSystem.IsWindows() || !Direct3DApi.IsAvailable)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        nint window = CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, Side, Side, 0, 0, 0, 0);
        window.ShouldNotBe(0, "a hidden window to bind the swap chain to");

        try
        {
            using Device3D device = Device3D.Create(window, Side, Side, NullLoggerFactory.Instance);

            device.UploadWorld(
                new MapWorld(SceneDepthInAlphaConformanceTests.Wall(100f), [new WorldBatch(0, 0, 6)], [], []),
                MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(0)], ["LightmappedGeneric"]));

            float hard = Light(device, 0f);

            hard.ShouldBeGreaterThan(0.001f, "the control: the card draws");
            (Light(device, 50f) / hard).ShouldBe(0.5f, 0.05f);
        }
        finally
        {
            DestroyWindow(window);
        }
    }

    private static float Light(Device3D device, float feather)
    {
        ParticleMaterial glow = MapCache.Effects().SpriteMaterials["sprites/light_glow03.vmt"].Material with
        {
            Blend = SpriteBlend.Additive,
            GammaSpace = false,
            Adds = new SpriteAdds(0f) { Feather = feather },
        };
        byte red = 0;
        string? failed = null;

        device.SetCamera(SceneDepthInAlphaConformanceTests.Camera);
        device.SetParticles([new ParticleBatch(SoftParticleConformanceTests.Quad(75f, 0.05f), glow)]);
        device.CaptureNextFrame(
            (width, height, bgra, stride) => red = bgra[(height / 2 * stride) + (width / 2 * 4) + 2],
            why => failed = why);
        device.DrawAndPresent(0f, 0f, 0f, []);
        device.FinishCapture();

        failed.ShouldBeNull();
        float stored = red / 255f;

        return stored <= 0.04045f ? stored / 12.92f : MathF.Pow((stored + 0.055f) / 1.055f, 2.4f);
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    internal static partial nint CreateWindowEx(
        uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint window);
}
