using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>Strings a collection's particles together, in the order they were born — <c>render_rope</c> (B984).</summary>
/// <remarks>
/// `C_OP_RenderRope` (`builtin_particle_render_ops.obj`) has two ways, by the material's shader.
///
/// **`SpriteCard`** — `RenderSpriteCard` hands four particles and a t to `splinecard_vsxx.fxc`, which is worked out here:
/// <code>
/// V = curtime · "texture_scroll_rate";  a segment from each particle to the next, "subdivision_count" pairs of corners in it at
///     t = k / count, V going on by length · "texel_size" / count each;  and one last pair at t = 1
/// place and radius = the Catmull-Rom of the four at t, those past the ends carried on in a line
/// the pair stands radius / 2 either side, along normalize( ( place − eye ) × tangent );   uv = ( 0 or 1, V ), no sheet
/// </code>
/// The tint is not turned from gamma, as `spritecard_vsxx.fxc` turns it. **Its color is the FIRST particle's all along**: the pointer to
/// the tints is never moved on, where the alpha's is. A Valve bug, reproduced; and the last pair takes the alpha of the last but one.
///
/// **Any other shader** — `RenderUnsorted` strings a <see cref="BeamSegDraw"/> through the same spline, its ends doubled and not carried
/// on, with color, alpha, radius and V in a line between each two:
/// <c>V = ( length so far + curtime · scroll ) / ( texel_size · the material's height )</c>.
/// </remarks>
public static class ParticleRopes
{
    /// <summary>Builds the strip.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="renderer">The declared renderer.</param>
    /// <param name="spriteCard">Whether its material is a <c>SpriteCard</c>.</param>
    /// <param name="height">The material's mapping height.</param>
    /// <param name="eye">Where the view is.</param>
    /// <param name="into">Where corners are appended; NOT cleared.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Build(
        ParticleStore particles, ParticleFunction renderer, bool spriteCard, int height, Vector3 eye, ICollection<DetailSpriteVertex> into)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(into);

        if (particles.Count < 2)
        {
            return;
        }

        // `InitParams`: at least one pair to a segment, and a size not above 0 is 1.
        int pairs = Math.Max(1, (int)renderer.Number("subdivision_count", 3d));
        float texel = (float)renderer.Number("texel_size", 4d);
        float scrolled = particles.Age * (float)renderer.Number("texture_scroll_rate", 0d);

        texel = texel > 0f ? texel : 1f;

        if (spriteCard)
        {
            Spline(particles, pairs, texel, scrolled, eye, into);
        }
        else
        {
            Beam(particles, pairs, 1f / (texel * Math.Max(1, height)), scrolled, eye, into);
        }
    }

    private static void Spline(ParticleStore particles, int pairs, float texel, float scrolled, Vector3 eye, ICollection<DetailSpriteVertex> into)
    {
        int count = particles.Count;
        Vector3 tint = particles.TintOf(0) / 255f;
        float down = scrolled;
        (DetailSpriteVertex Left, DetailSpriteVertex Right)? last = null;

        for (int from = 0; from < count - 1; from++)
        {
            Vector4 p1 = At(from);
            Vector4 p2 = At(from + 1);
            Vector4 p0 = from > 0 ? At(from - 1) : (2f * p1) - p2;
            Vector4 p3 = from + 2 < count ? At(from + 2) : (2f * p2) - p1;
            float alpha = particles.AlphaOf(from);
            float step = Vector3.Distance(Xyz(p1), Xyz(p2)) * texel / pairs;

            for (int pair = 0; pair < pairs; pair++)
            {
                Stand((float)pair / pairs, alpha);
                down += step;
            }

            if (from == count - 2)
            {
                Stand(1f, alpha);
            }

            void Stand(float t, float opacity)
            {
                Vector4 a = p2 - p0;
                Vector4 b = (2f * p0) - (5f * p1) + (4f * p2) - p3;
                Vector4 c = p3 - p0 + (3f * (p1 - p2));
                Vector4 on = p1 + (0.5f * t * (a + (t * (b + (t * c)))));
                Vector3 tangent = Xyz(0.5f * (a + (t * (b + (t * c))) + (t * (b + (2f * t * c)))));
                Vector3 across = Unit(Vector3.Cross(Xyz(on) - eye, Unit(tangent))) * (on.W * 0.5f);

                (DetailSpriteVertex Left, DetailSpriteVertex Right) now = (Corner(Xyz(on) - across, 1f, opacity), Corner(Xyz(on) + across, 0f, opacity));

                if (last is { } was)
                {
                    into.Add(was.Left);
                    into.Add(was.Right);
                    into.Add(now.Left);
                    into.Add(now.Left);
                    into.Add(was.Right);
                    into.Add(now.Right);
                }

                last = now;
            }
        }

        Vector4 At(int index) => new(particles.PositionOf(index), particles.RadiusOf(index));

        DetailSpriteVertex Corner(Vector3 at, float u, float opacity) =>
            new(at.X, at.Y, at.Z, u, down, tint.X, tint.Y, tint.Z, opacity, u, down, DetailSpriteVertex.Spline);
    }

    private static void Beam(ParticleStore particles, int pairs, float perUnit, float scrolled, Vector3 eye, ICollection<DetailSpriteVertex> into)
    {
        int count = particles.Count;
        List<BeamSegment> strip = new(((count - 1) * pairs) + 1);
        float length = 0f;
        BeamSegment before = Segment(0);

        strip.Add(before);

        for (int to = 1; to < count; to++)
        {
            length += Vector3.Distance(particles.PositionOf(to - 1), particles.PositionOf(to));

            BeamSegment next = Segment(to);
            Vector3 p0 = particles.PositionOf(Math.Max(0, to - 2));
            Vector3 p3 = particles.PositionOf(Math.Min(count - 1, to + 1));

            for (int pair = 1; pair < pairs; pair++)
            {
                float t = (float)pair / pairs;

                strip.Add(new BeamSegment(
                    CatmullRom(p0, before.Position, next.Position, p3, t),
                    Vector3.Clamp(Vector3.Lerp(before.Colour, next.Colour, t), Vector3.Zero, Vector3.One),
                    float.Lerp(before.TexCoord, next.TexCoord, t),
                    float.Lerp(before.Width, next.Width, t),
                    Math.Clamp(float.Lerp(before.Alpha, next.Alpha, t), 0f, 1f)));
            }

            strip.Add(next);
            before = next;
        }

        BeamSegDraw.Draw(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(strip), eye, into);

        BeamSegment Segment(int index) => new(
            particles.PositionOf(index), particles.TintOf(index) / 255f, (length + scrolled) * perUnit, particles.RadiusOf(index), particles.AlphaOf(index));
    }

    /// <summary>`Catmull_Rom_Spline( p1, p2, p3, p4, t, output )` (`mathlib_base.cpp`).</summary>
    private static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t) =>
        p1 + (0.5f * t * (p2 - p0 + (t * ((2f * p0) - (5f * p1) + (4f * p2) - p3 + (t * (p3 - p0 + (3f * (p1 - p2))))))));

    private static Vector3 Xyz(Vector4 of) => new(of.X, of.Y, of.Z);

    /// <summary>HLSL's `normalize`, but zero for zero, where the shader's infinity draws nothing either.</summary>
    private static Vector3 Unit(Vector3 of) => of == Vector3.Zero ? of : Vector3.Normalize(of);
}
