using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Scene;

/// <summary>One outline to draw: an entity and what hangs from it, in one color.</summary>
/// <param name="Color">`m_vGlowColor` times `m_flGlowAlpha`, in gamma.</param>
/// <param name="Alpha">`m_flGlowAlpha`.</param>
/// <param name="Entities">Itself first, then each first move child that has no outline of its own (`GlowObjectDefinition_t::DrawModel`).</param>
public readonly record struct GlowDraw(Vector3 Color, float Alpha, IReadOnlyList<int> Entities);

/// <summary>What a frame hands the device to outline (B1228).</summary>
/// <param name="Draws">The outlines, in the list's order.</param>
/// <param name="Instances">Those of their models no view drew this frame, posed for this.</param>
public sealed record GlowFrame(IReadOnlyList<GlowDraw> Draws, IReadOnlyList<ModelInstance> Instances)
{
    /// <summary>A frame with none.</summary>
    public static GlowFrame None { get; } = new([], []);
}
