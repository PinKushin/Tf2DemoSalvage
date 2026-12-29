using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>What a real map's occluders hide, beside what TF2 hid from the same place (B1229).</summary>
/// <remarks>
/// *Seen* in TF2 with `r_visocclusion 1`, which draws each box it asks about, red for seen and green for hidden: `koth_overcast_final` from the eye of
/// `b990snow3.dem` at tick 600, 1280 by 720. Here are some of its static props whose every edge is one color there.
/// </remarks>
public sealed class OccludersMapTests
{
    private const string Map = "koth_overcast_final";

    [TestCase(5111.875f, 6132.75f, -3659.25f, 5120.25f, 6187.25f, -3555.25f, true, Description = "window1b")]
    [TestCase(2653.2078f, 5743.1904f, -3333.6436f, 2656.215f, 5792.703f, -3310.9634f, true, Description = "icicle_med_straight")]
    [TestCase(4577.0044f, 7338.0044f, -4000.2505f, 4589.9956f, 7343.9956f, -3743.75f, true, Description = "2pipe_straight_256")]
    [TestCase(3527.75f, 6163.9707f, -3996.25f, 3624.25f, 6171f, -3867.75f, false, Description = "corrugated_metal004")]
    [TestCase(3031.75f, 7022.75f, -3264.25f, 3240.25f, 7029.25f, -3135.75f, false, Description = "window008")]
    [TestCase(4844.75f, 6956.662f, -3562.25f, 4851.25f, 6963.338f, -3265.75f, false, Description = "security_fence_pole01")]
    [TestCase(5111.875f, 6276.75f, -3467.25f, 5120.25f, 6331.25f, -3363.25f, false, Description = "window1")]
    public void Hides_OnKothOvercast_IsWhatTf2Hid(float x0, float y0, float z0, float x1, float y1, float z1, bool hidden)
    {
        IReadOnlyList<BspOccluder> occluders = BspOccluders.Read(MapCache.Bytes(Map));

        // 90 degrees of a picture 4 by 3 is so wide at 16 by 9.
        FreeCamera eye = new()
        {
            Origin = (3200f, 4800f, -3632f), Angles = (0f, 70f, 0f), FieldOfView = 2f * MathF.Atan(4f / 3f) * 180f / MathF.PI, Aspect = 16f / 9f,
        };
        AreaState areas = AreaState.Of(static _ => 0xFF, static _ => 0xFF);

        ViewFrustum view = new MapOccluders(occluders).In(
            eye.Frustum(), eye, new Occlusion(new OccluderState(areas, new Dictionary<int, bool>()), new OcclusionSettings(true)));

        view.Hides((x0, y0, z0), (x1, y1, z1)).ShouldBe(hidden);
    }
}
