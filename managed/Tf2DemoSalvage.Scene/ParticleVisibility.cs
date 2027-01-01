using System;
using System.Threading;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// `SetupParticleVisibility` (`builtin_particle_render_ops.obj`, *read in disassembly*, B1382): how much of a proxy at one of an effect's control
/// points is in sight, as what its renderer's particles are scaled by.
/// </summary>
/// <remarks>
/// <code>
/// visible = GetPixelVisibility( &amp;handle, controlPoint[ m_nCPin ], m_flProxyRadius )      never below 0 (`particlesystemquery.cpp:614-625`)
/// alpha   = RemapValClamped( visible, m_flInputMin, m_flInputMax, m_flAlphaScaleMin, m_flAlphaScaleMax )
/// radius  = the same between the two radius scales
/// </code>
/// Asked where the control point number is 0 or more (`InitializeContextData`), by `render_animated_sprites` and `render_sprite_trail`; no shipped
/// sprite trail does.
/// </remarks>
public static class ParticleVisibility
{
    /// <summary>Effects' query handles go down from here, clear of every entity's and of <see cref="BlastFlashes"/>'.</summary>
    private const int FirstHandle = -1_000_000_000;

    /// <summary>More renderers than any definition has: each asks for itself (`m_nQueryHandle` is the renderer's context's).</summary>
    private const int HandlesEach = 16;

    private static int s_handles = FirstHandle;

    /// <summary>What a renderer's particles are scaled by.</summary>
    /// <param name="renderer">The declared renderer.</param>
    /// <param name="number">Its place among the definition's renderers.</param>
    /// <param name="effect">The effect.</param>
    /// <param name="sees">How much of a proxy the asking view sees (<see cref="PixelVisibility.FractionVisible"/>); null for a view that asks nothing.</param>
    /// <returns>The scales of alpha and radius; null for a renderer that asks nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (float Alpha, float Radius)? Of(ParticleFunction renderer, int number, ParticleEffect effect, Func<GlowQuery, float>? sees)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(effect);

        int point = (int)renderer.Number("Visibility Proxy Input Control Point Number", -1d);

        if (sees is null || point < 0)
        {
            return null;
        }

        if (effect.VisibilityHandle == 0)
        {
            effect.VisibilityHandle = Interlocked.Add(ref s_handles, -HandlesEach);
        }

        float visible = MathF.Max(0f, sees(new GlowQuery(
            effect.VisibilityHandle + number, effect.ControlPoint(point).At, (float)renderer.Number("Visibility Proxy Radius", 1d), 1f)));
        float least = (float)renderer.Number("Visibility input minimum", 0d);
        float most = (float)renderer.Number("Visibility input maximum", 1d);

#pragma warning disable S1244 // Valve's own exact compare, which keeps the division from a zero.
        bool step = least == most;
#pragma warning restore S1244
        float along = step ? Convert.ToSingle(visible >= most) : Math.Clamp((visible - least) / (most - least), 0f, 1f);

        return (Scale("Alpha", 0d), Scale("Radius", 1d));

        float Scale(string named, double otherwise)
        {
            float from = (float)renderer.Number($"Visibility {named} Scale minimum", otherwise);

            return from + (((float)renderer.Number($"Visibility {named} Scale maximum", 1d) - from) * along);
        }
    }
}
