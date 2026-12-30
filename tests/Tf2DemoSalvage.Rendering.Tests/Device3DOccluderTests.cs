using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Each view the window's renderer makes asks the map's occluders from its own eye (B1229). Its window is hidden and never shown.</summary>
/// <remarks>
/// The eye is ten units over the water at z = 0 and looks along x. A wall a hundred units before each eye spans half the view each way; a box is two hundred
/// before it. The sky's room is a thousand units up, the monitor's camera as far to the left, each with a wall of its own.
/// </remarks>
public sealed class Device3DOccluderTests
{
    private const int Side = 64;
    private const float Up = 1000f, Left = 1000f;

    private static readonly Dictionary<int, bool> AsTheMapHasThem = [];

    /// <summary>The camera stands still and an occluder is switched off, then on: the next view goes by it in each of the two halves that take turns.</summary>
    [Test]
    public void SetCamera_AnOccluderAloneIsSwitched_TheNextViewGoesByIt() => WithDevice(static device =>
    {
        (bool, bool) Hides(Dictionary<int, bool> switched)
        {
            Ask(device, switched);
            return (Once(), Once());
        }

        bool Once()
        {
            Look(device);
            return Hidden(device.Frustum, 0f, 10f);
        }

        Hides(AsTheMapHasThem).ShouldBe((true, true));
        Hides(new() { [0] = false }).ShouldBe((false, false));
        Hides(new() { [0] = true }).ShouldBe((true, true));
    });

    /// <summary>The 3D sky's view, a monitor's and the water's reflection: a box behind the wall before that eye is hidden and one beside it is not.</summary>
    [Test]
    public void Views_OfASkyAMonitorAndAReflection_AskFromTheirOwnEyes() => WithDevice(static device =>
    {
        device.SetSkyCamera(((0f, 0f, Up), 1f));
        device.MonitorCameras = [new ScenePointCamera(1, (0f, Left, 10f), (0f, 0f, 0f), 90f, false, null)];
        Ask(device, AsTheMapHasThem);
        Look(device);
        device.CullMonitors();
        RenderableViews views = device.Views;

        // Up one unit for each the sky's eye is over its room.
        (Hidden(views.SkyFrustum, 0f, Up + 10f), Hidden(views.SkyFrustum, 0f, Up + 140f)).ShouldBe((true, false), "the sky");

        ViewFrustum monitor = views.Monitors.ShouldNotBeNull().ShouldHaveSingleItem().World.Frustum;
        (Hidden(monitor, Left, 10f), Hidden(monitor, Left + 140f, 10f)).ShouldBe((true, false), "the monitor");

        // The mirrored eye is ten under the water, so it sees over the wall less far up and further down: 120 is over the wall for the main eye alone.
        ViewFrustum mirrored = views.Water.ShouldNotBeNull()[0].Frustum;
        (Hidden(device.Frustum, 0f, 120f), Hidden(mirrored, 0f, 120f)).ShouldBe((false, true), "over the wall");
        (Hidden(device.Frustum, 0f, -80f), Hidden(mirrored, 0f, -80f)).ShouldBe((true, false), "under it");
    });

    private static bool Hidden(ViewFrustum view, float y, float z) => view.Hides((200f, y - 1f, z - 1f), (202f, y + 1f, z + 1f));

    private static void Ask(Device3D device, Dictionary<int, bool> switched) =>
        device.Occlusion = new Occlusion(new OccluderState(AreaState.Of(static _ => 0xFF, static _ => 0), switched), new OcclusionSettings(true));

    private static void Look(Device3D device) =>
        device.SetCamera(new FreeCamera { Origin = (0f, 0f, 10f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f });

    private static BspOccluder WallBefore(float y, float z) => new(
        false, 1, [new BspOccluderPolygon(new(-1f, 0f, 0f), -100f, [new(100f, y + 50f, z + 50f), new(100f, y - 50f, z + 50f), new(100f, y - 50f, z - 50f), new(100f, y + 50f, z - 50f)])]);

    internal static void WithDevice(Action<Device3D> with)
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
            MapWater water = MapWater.From(VmtMaterial.Parse(Encoding.UTF8.GetBytes(
                "\"Water\"\n{\n\"$reflecttexture\" \"_rt_WaterReflection\"\n\"$reflectentities\" \"1\"\n\"$forceexpensive\" \"1\"\n\"$abovewater\" \"1\"\n}")), null);
            MapAssets assets = MapAssets.ForMaterials(
                [ModulateToneMapConformanceTests.Grey(0)], ["Water"], [water], water: new BspWater([new BspWaterVolume(0f, -100f, 0, 0)], [0, 0, 0]));

            device.UploadWorld(new MapWorld(SceneDepthInAlphaConformanceTests.Wall(100f), [new WorldBatch(0, 0, 6)], [], []), assets);
            device.UploadWorldTextures(assets);
            device.SetWorldCulling(TwoFaceMap.Culling(
                skyArea: 5, occluders: new MapOccluders([WallBefore(0f, 10f), WallBefore(0f, Up + 10f), WallBefore(Left, 10f)]), sky: true, water: true));

            with(device);
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }
}
