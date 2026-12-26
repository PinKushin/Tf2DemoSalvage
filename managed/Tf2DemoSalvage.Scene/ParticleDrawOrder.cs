using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>`CParticleCollection::GetRenderList` (B1023): which of a collection's particles a renderer draws, in its order.</summary>
/// <remarks>
/// Read out of `particles.lib` x64 (`GetRenderList`, `s_GenerateData`, `SortLessFunc`, `HeapSort`):
/// <code>
/// sort key = |XYZ − camera|²;   ascending, when the renderer asks for it and the definition says "Sort particles" (1 by default)
/// answered by its end, so a renderer walks it backwards: the farthest first, or the last of the store first when nothing sorts it
/// camera inside the collection's box:  alpha = 0 for a particle whose centre is behind it
/// </code>
/// **A child is not in its parent's list**, whatever `particles.h:934-944` says of one: `GetRenderList` (at +0x1d5) hands `s_GenerateData`
/// the one collection, which walks that collection's own arrays to its own active count (+0x38) and writes the particle's number as the
/// index, no child ever read. Each collection is drawn by itself.
///
/// `C_OP_RenderSprites` and `C_OP_RenderSpritesTrail` both ask. *Interpolated*: the box is the particles grown by their radii
/// (<see cref="ParticleEffect.Bounds"/>).
/// </remarks>
internal static class ParticleDrawOrder
{
    [ThreadStatic]
    private static float[]? _keys;

    [ThreadStatic]
    private static int[]? _order;

    /// <summary>The particles to draw, first to last.</summary>
    /// <param name="particles">The collection.</param>
    /// <param name="camera">Where the view is; null leaves none out and sorts none.</param>
    /// <param name="forward">Which way it looks.</param>
    /// <param name="sorted">The definition's "Sort particles".</param>
    /// <returns>Indexes, good until this thread asks again.</returns>
    public static ReadOnlySpan<int> Of(ParticleStore particles, Vector3? camera, Vector3 forward, bool sorted)
    {
        int count = particles.Count;

        if (_keys is null || _order is null || _keys.Length < count)
        {
            _keys = new float[Math.Max(64, count * 2)];
            _order = new int[_keys.Length];
        }

        Vector3 eye = camera ?? Vector3.Zero;
        bool inside = camera is not null && Holds(particles, eye);
        int kept = 0;

        for (int index = count - 1; index >= 0; index--)
        {
            Vector3 away = particles.PositionOf(index) - eye;

            if (inside && Vector3.Dot(away, forward) < 0f)
            {
                continue;
            }

            _keys[kept] = -away.LengthSquared();
            _order[kept++] = index;
        }

        if (sorted && camera is not null)
        {
            Array.Sort(_keys, _order, 0, kept);
        }

        return _order.AsSpan(0, kept);
    }

    private static bool Holds(ParticleStore particles, Vector3 camera)
    {
        Vector3 least = new(float.MaxValue), most = new(float.MinValue);

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 reach = new(particles.RadiusOf(index));
            least = Vector3.Min(least, particles.PositionOf(index) - reach);
            most = Vector3.Max(most, particles.PositionOf(index) + reach);
        }

        return Vector3.Min(least, camera) == least && Vector3.Max(most, camera) == most;
    }
}
