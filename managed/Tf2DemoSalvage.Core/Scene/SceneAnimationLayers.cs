using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The overlay vector as `AccumulateLayers` walks it (B876).</summary>
public static class SceneAnimationLayers
{
    /// <summary><c>MAX_OVERLAYS</c> (<c>c_baseanimatingoverlay.h:46</c>), which an unused element's order holds.</summary>
    public const int MaximumOverlays = 15;

    /// <summary>The layers drawn, in <c>m_nOrder</c>, from the elements of <c>m_AnimOverlay</c> in element order.</summary>
    /// <param name="elements">The elements, element 0 first.</param>
    /// <returns>Every element whose order is below <see cref="MaximumOverlays"/> and not already claimed, sorted by order.</returns>
    /// <remarks>
    /// **`C_BaseAnimatingOverlay::AccumulateLayers`' resort** (`c_baseanimatingoverlay.cpp:299-323`): each element in turn
    /// claims `layer[ m_nOrder ]`; an order already claimed rewrites the later element's order to `MAX_OVERLAYS` — "hacky
    /// code until initialization of new layers is finished" — so the LOWER element wins and the other is not drawn; then
    /// the walk adds `layer[ 0 ]` up to `layer[ MAX_OVERLAYS − 1 ]`. The rewrite is of the live value, which the next
    /// update restores and the next interpolation overwrites, and an update is what any change to either order takes, so
    /// deciding it afresh at each sample is the same answer (*reasoned*).
    /// </remarks>
    public static IReadOnlyList<SceneAnimationLayer> Accumulated(IReadOnlyList<SceneAnimationLayer> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);

        Span<SceneAnimationLayer> copy = stackalloc SceneAnimationLayer[Math.Min(elements.Count, MaximumOverlays)];

        for (int index = 0; index < copy.Length; index++)
        {
            copy[index] = elements[index];
        }

        return AccumulatedOnStack(copy);
    }

    /// <summary><see cref="Accumulated(IReadOnlyList{SceneAnimationLayer})"/> over elements held on the caller's stack.</summary>
    /// <param name="elements">The elements, element 0 first; at most <see cref="MaximumOverlays"/> of them.</param>
    /// <returns>The layers drawn, sorted by order.</returns>
    internal static IReadOnlyList<SceneAnimationLayer> AccumulatedOnStack(ReadOnlySpan<SceneAnimationLayer> elements)
    {
        Span<int> claimed = stackalloc int[MaximumOverlays];
        claimed.Fill(-1);
        int count = 0;

        for (int index = 0; index < elements.Length; index++)
        {
            int order = elements[index].Order;

            if (order >= 0 && order < MaximumOverlays && claimed[order] < 0)
            {
                claimed[order] = index;
                count++;
            }
        }

        if (count == 0)
        {
            return [];
        }

        SceneAnimationLayer[] drawn = new SceneAnimationLayer[count];
        int next = 0;

        foreach (int index in claimed)
        {
            if (index >= 0)
            {
                drawn[next++] = elements[index];
            }
        }

        return drawn;
    }
}
