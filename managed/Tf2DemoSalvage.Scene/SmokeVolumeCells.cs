using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a cell of a smoke volume gives the puff in it, `SmokeParticleInfo`'s `m_Color` and `m_FadeAlpha`.</summary>
/// <param name="Red">The light there as a texture stores it.</param>
/// <param name="Green">The light there.</param>
/// <param name="Blue">The light there.</param>
/// <param name="Fade">1 in the open, less by the cube of how near each wall is, and 0 behind one.</param>
public readonly record struct SmokeCell(byte Red, byte Green, byte Blue, float Fade);

/// <summary>The part of `C_FuncSmokeVolume::FillVolume` that is the map's alone (`c_func_smokevolume.cpp:603-629`; B990): each cell's light and walls.</summary>
public static class SmokeVolumeCells
{
    /// <summary>How far a wall is looked for, each way along each axis (`:614`, `s_FadePlaneDirections`).</summary>
    private const float Reach = 100f;

    private static readonly Vector3[] Ways = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];

    /// <summary>Every cell of a volume, by its index.</summary>
    /// <param name="volume">The volume.</param>
    /// <param name="light">`engine->GetLightForPoint( at, true )`.</param>
    /// <param name="trace">The world trace, `MASK_SOLID_BRUSHONLY`.</param>
    /// <returns>The cells; none for a volume with no grid.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SmokeCell> Of(ClientSmokeVolume volume, Func<Vector3, Vector3> light, Func<Vector3, Vector3, BspTrace> trace)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(light);
        ArgumentNullException.ThrowIfNull(trace);

        SmokeCell[] cells = new SmokeCell[volume.Cells.X * volume.Cells.Y * volume.Cells.Z];

        for (int cell = 0; cell < cells.Length; cell++)
        {
            Vector3 at = volume.CellAt(cell);
            Vector3 lit = light(at);

            cells[cell] = new SmokeCell(
                EyeGlint.GammaTables.Stored(lit.X), EyeGlint.GammaTables.Stored(lit.Y), EyeGlint.GammaTables.Stored(lit.Z),
                FadeAt(at, volume.Radius, trace));
        }

        return cells;
    }

    private static float FadeAt(Vector3 at, float radius, Func<Vector3, Vector3, BspTrace> trace)
    {
        float fade = 1f;

        foreach (Vector3 way in Ways)
        {
            BspTrace hit = trace(at, at + (way * Reach));

            if (hit.Fraction >= 1f)
            {
                continue;
            }

            float distance = Vector3.Dot(new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z), at) - hit.Distance;

            if (distance < 0f)
            {
                fade = 0f;
            }
            else if (distance < radius)
            {
                float near = distance / radius;

                fade *= near * near * near;
            }
        }

        return fade;
    }
}
