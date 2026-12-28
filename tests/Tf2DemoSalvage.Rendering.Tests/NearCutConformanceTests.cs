using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// What is nearer than the view's near plane or past its far one is not drawn (B1212): <c>VIEW_NEARZ</c>, 7 (`view.h:26`), and `GetZFar()` (`view.cpp:598-622`).
/// </summary>
/// <remarks>
/// Direct3D 9 cuts at both unless <c>D3DRS_CLIPPING</c> is turned off, and it is on by default; a Direct3D 11 rasterizer state made of zeros has it off, and
/// draws both with their depth held at the end. A floor is looked at from straight above, so its distance is the eye's height.
/// </remarks>
public sealed class NearCutConformanceTests
{
    private static readonly MapAssets Assets = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(200)], ["UnlitGeneric"], [null]);

    [TestCase(6f, false)]
    [TestCase(8f, true)]
    [TestCase(990f, true)]
    [TestCase(1010f, false)]
    public void DrawWorld_AFloorFromAbove_IsDrawnBetweenTheNearAndTheFarPlaneOnly(float height, bool drawn)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device on this machine");
            return;
        }

        FreeCamera above = new() { Origin = (0f, 0f, height), Angles = (89f, 0f, 0f), Aspect = 1f, FarZ = 1000f };

        target.Clear(0f, 0f, 0f);
        target.DrawWorld(Floor, [new WorldBatch(0, 0, Floor.Count)], above.ToMatrix(), Assets);

        (target.PixelAt(32, 32).Red > 0).ShouldBe(drawn);
    }

    /// <remarks>A model as well, B1212's own subject: a rocket's tail 5.65 units ahead.</remarks>
    [TestCase(6f, false)]
    [TestCase(8f, true)]
    public void DrawModelPose_AFaceFromAbove_IsDrawnPastTheNearPlaneOnly(float height, bool drawn)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device on this machine");
            return;
        }

        FreeCamera above = new() { Origin = (0f, 0f, height), Angles = (89f, 0f, 0f), Aspect = 1f };
        float[] identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];

        target.Clear(0f, 0f, 0f);
        target.DrawModelPose([.. Floor], [new WorldBatch(0, 0, Floor.Count)], above.ToMatrix(), identity, Assets, light: Lit);

        (target.PixelAt(32, 32).Red > 0).ShouldBe(drawn);
    }

    private static readonly AmbientCube Lit = new((1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f), (1f, 1f, 1f));

    private static IReadOnlyList<WorldVertex> Floor { get; } =
    [
        new(-4000f, -4000f, 0f, 0f, 0f, 0f, 0f, 1f),
        new(4000f, 4000f, 0f, 1f, 1f, 0f, 0f, 1f),
        new(4000f, -4000f, 0f, 1f, 0f, 0f, 0f, 1f),
        new(-4000f, -4000f, 0f, 0f, 0f, 0f, 0f, 1f),
        new(-4000f, 4000f, 0f, 0f, 1f, 0f, 0f, 1f),
        new(4000f, 4000f, 0f, 1f, 1f, 0f, 0f, 1f),
    ];
}
