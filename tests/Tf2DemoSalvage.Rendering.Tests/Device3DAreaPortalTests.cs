using System;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The window's own renderer culls its view by the area bits it was given (B1214). Its window is hidden and never shown.</summary>
public sealed class Device3DAreaPortalTests
{
    private const int Side = 64;

    /// <summary>
    /// A hatch in the floor joins the room above, where the eye is, with the one below. The camera stands still, and the bits alone change: the next
    /// view goes by them, in each of the two halves that take turns; and a map put in the other's place is asked, not the old one.
    /// </summary>
    [Test]
    public void SetCamera_TheBitsAloneChange_TheNextViewGoesByThem()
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

            device.UploadWorld(
                new MapWorld(SceneDepthInAlphaConformanceTests.Wall(100f), [new WorldBatch(0, 0, 6)], [], []),
                MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(0)], ["LightmappedGeneric"]));
            device.SetWorldCulling(TwoFaceMap.Culling(areas: Hatch(portal: 1)));

            Sees(device, open: 1).ShouldBe((true, true), "open");
            Sees(device, open: 0).ShouldBe((false, false), "shut, from the same place");
            Sees(device, open: 1).ShouldBe((true, true), "and open again");

            device.SetWorldCulling(TwoFaceMap.Culling(areas: Hatch(portal: 2)));

            Sees(device, open: 1).ShouldBe((false, false), "another map, whose hatch is another portal");
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }

    /// <summary>Whether two views running, one for each half, see the room below through the hatch.</summary>
    private static (bool First, bool Second) Sees(Device3D device, int open)
    {
        device.AreaState = AreaState.Of(static _ => 0xFF, at => at == 0 ? open << 1 : 0);

        return (Once(), Once());

        bool Once()
        {
            device.SetCamera(new FreeCamera { Origin = (0f, 0f, 10f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f });

            return !device.Frustum.CullWorld(1, (99f, -1f, -6f), (101f, 1f, -4f));
        }
    }

    private static BspAreas Hatch(int portal)
    {
        (float X, float Y, float Z)[] corners = [(50f, -20f, 0f), (100f, -20f, 0f), (100f, 20f, 0f), (50f, 20f, 0f)];

        return new([[new BspAreaPortal(portal, 1, (0f, 0f, 1f), 0f, corners, 4)], [new BspAreaPortal(portal, 0, (0f, 0f, -1f), 0f, corners, 4)]]);
    }
}
