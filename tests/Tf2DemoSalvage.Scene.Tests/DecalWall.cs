using System;
using System.Numerics;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The one-wall world decal tests shoot at, in this project and linked into Presentation.Tests.</summary>
internal static class DecalWall
{
    /// <summary>One node on the plane x = 0, holding one 512-unit wall face; both children are empty leaves.</summary>
    internal static DecalWorld World()
    {
        Vector3[] corners =
        [
            new(0f, 0f, 0f), new(0f, 512f, 0f), new(0f, 512f, 512f), new(0f, 0f, 512f),
        ];

        Vector4 s = new(0f, 1f, 0f, 0f);
        Vector4 t = new(0f, 0f, -1f, 0f);
        ((int, int) mins, (int, int) extents) = DecalFace.ExtentsOf(corners, s, t);

        DecalFace face = new(0, corners, Vector3.UnitX, 0f, s, t, mins, extents, true, false, false, default);

        return new DecalWorld(
            [new DecalNode(-1, -2, Vector3.UnitX, 0f, 0, 1)],
            [Array.Empty<int>(), Array.Empty<int>()],
            [face]);
    }
}
