using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the legacy emitters' `RenderParticles` build, as sprite corners per material (B415).</summary>
/// <remarks>
/// - **`RenderParticle_ColorSizeAngle`** (`particle_util.h:303`): a square of half-width `size` in the view's right and
///   up, turned by `angle` in radians, colour and alpha rounded as `c · 254.9`. Simple and dust particles fade in over
///   16 to 64 units of view depth (`GetAlphaDistanceFade`, `CSimpleEmitter`'s near clip); flecks do not.
/// - **`Tracer_Draw`** (`c_tracer.cpp:92`): a strip from the particle along its velocity times its remaining length,
///   `width / 2` either side of the line the camera sees, clipped at the eye's plane.
/// - **`CFXQuad::Draw`** (`fx_quad.cpp`): a square lying on its surface, turned by its yaw, scaling and fading linearly.
/// </remarks>
public static class ImpactDraw
{
    /// <summary>`CSimpleEmitter`'s `m_flNearClipMin`.</summary>
    private const float NearClipMinimum = 16f;

    /// <summary>`m_flNearClipMax`.</summary>
    private const float NearClipMaximum = 64f;

    /// <summary>Adds every live particle and quad of an effect to its material's corners.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="materialAlpha">A material's own `$alpha`.</param>
    /// <param name="into">Corners by material, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Build(
        ImpactEffect effect,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<string, float> materialAlpha,
        IDictionary<string, List<DetailSpriteVertex>> into)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(materialAlpha);
        ArgumentNullException.ThrowIfNull(into);

        // Indexed, because the three lists are `IList`-typed and a `foreach` over one boxes its enumerator — per effect and
        // per emitter, every frame (B599).
        for (int e = 0; e < effect.Emitters.Count; e++)
        {
            ImpactEmitter emitter = effect.Emitters[e];

            for (int p = 0; p < emitter.Particles.Count; p++)
            {
                Particle(emitter, emitter.Particles[p], eye, forward, right, up, materialAlpha, Corners(into, emitter.Particles[p].Material));
            }
        }

        Quads(effect, materialAlpha, into);
    }

    /// <summary>One emitter's live particles, each into the corners its material is given by <paramref name="cornersFor"/>.</summary>
    /// <param name="emitter">The emitter.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="materialAlpha">A material's own `$alpha`.</param>
    /// <param name="cornersFor">The corners a material's quads go into.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void BuildEmitter(
        ImpactEmitter emitter,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<string, float> materialAlpha,
        Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        ArgumentNullException.ThrowIfNull(materialAlpha);
        ArgumentNullException.ThrowIfNull(cornersFor);

        for (int p = 0; p < emitter.Particles.Count; p++)
        {
            ImpactParticle particle = emitter.Particles[p];

            Particle(emitter, particle, eye, forward, right, up, materialAlpha, cornersFor(particle.Material));
        }
    }

    /// <summary>An effect's live quads — `CFXQuad`s, client-side effects — into their materials' corners.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="materialAlpha">A material's own `$alpha`.</param>
    /// <param name="into">Corners by material, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Quads(ImpactEffect effect, Func<string, float> materialAlpha, IDictionary<string, List<DetailSpriteVertex>> into)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(materialAlpha);
        ArgumentNullException.ThrowIfNull(into);

        for (int q = 0; q < effect.Quads.Count; q++)
        {
            ImpactQuad quad = effect.Quads[q];

            if (quad.Lifetime < quad.DieTime)
            {
                Quad(quad, materialAlpha(quad.Material), Corners(into, quad.Material));
            }
        }
    }

    [ThreadStatic]
    private static List<(float Depth, int Mote)>? _depths;

    /// <summary>A map's dust, `CDustEffect::RenderParticles` (`c_func_dust.cpp:44-86`) and `RenderParticle_Color255Size` (`particle_util.h:106-147`; B990).</summary>
    /// <param name="dust">The volume.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="materialAlpha">The material's own `$alpha`.</param>
    /// <param name="into">The material's corners, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// alpha = FROZEN ? 1 : sin( 2π · life / die − π/2 ) · 0.5 + 0.5;   depth &lt;= m_DistMax:  alpha · ( 1 − depth / m_DistMax ) · m_Color.a
    /// size  = SCALEMOTES ? m_flSize · depth : m_flSize;                under half a 255th: not drawn
    /// </code>
    /// **Farthest first**, which the engine's list only nears: it moves each a step a draw and sorts into 32 buckets on a draw in nine
    /// (`particlemgr.cpp:335`, `particle_iterators.h:158-187`), by its client's own random numbers. *Interpolated*: the order that comes to.
    /// </remarks>
    public static void Dust(
        ClientFuncDust dust, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, float materialAlpha, List<DetailSpriteVertex> into)
    {
        ArgumentNullException.ThrowIfNull(dust);
        ArgumentNullException.ThrowIfNull(into);

        List<(float Depth, int Mote)> depths = _depths ??= [];
        depths.Clear();

        for (int each = 0; each < dust.Motes.Count; each++)
        {
            float depth = Vector3.Dot(dust.Motes[each].Position - eye, forward);

            // One behind the eye passes the engine's test and is clipped.
            if (depth > 0f && depth <= dust.DistMax)
            {
                depths.Add((depth, each));
            }
        }

        FarthestFirst(depths);

        float r = dust.Color.Red / 255f;
        float g = dust.Color.Green / 255f;
        float b = dust.Color.Blue / 255f;

        foreach ((float depth, int each) in depths)
        {
            DustMote mote = dust.Motes[each];
            float alpha = dust.Frozen ? 1f : (MathF.Sin((mote.Lifetime / mote.DieTime * MathF.PI * 2f) - (MathF.PI * 0.5f)) * 0.5f) + 0.5f;

            alpha *= (1f - (depth / dust.DistMax)) * dust.Color.Alpha;

            if (!(alpha >= 0.5f))
            {
                continue;
            }

            float size = dust.ScalesMotes ? mote.Size * depth : mote.Size;

            Square(mote.Position, right * size, up * size, (r, g, b, MathF.Round(alpha) / 255f * materialAlpha), into);
        }
    }

    /// <summary>A smoke stack's puffs, `C_SmokeStack::RenderParticles` (`c_smokestack.cpp:396-424`; B990).</summary>
    /// <param name="stack">The stack.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="materialAlpha">The material's own `$alpha`.</param>
    /// <param name="into">The material's corners, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// t = lifetime · m_InvLifetime;   alpha = cos( 2π t − π ) · 0.5 + 0.5, squared past half its life, · m_clrRender.a;   size = lerp( start, end, t )
    /// color = m_clrRender, with no light on it (CParticleSphereRenderer::RenderParticle, particlesphererenderer.h:155-190);   turned by m_flAngle
    /// </code>
    /// Farthest first, as <see cref="Dust"/>.
    /// </remarks>
    public static void Smoke(
        ClientSmokeStack stack, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, float materialAlpha, List<DetailSpriteVertex> into)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(into);

        List<(float Depth, int Mote)> depths = _depths ??= [];
        depths.Clear();

        for (int each = 0; each < stack.Puffs.Count; each++)
        {
            float depth = Vector3.Dot(stack.Puffs[each].Position - eye, forward);

            if (depth > 0f)
            {
                depths.Add((depth, each));
            }
        }

        FarthestFirst(depths);

        foreach ((float _, int each) in depths)
        {
            SmokePuff puff = stack.Puffs[each];
            float t = puff.Lifetime * stack.InverseLifetime;
            float alpha = (MathF.Cos((t * MathF.PI * 2f) - MathF.PI) * 0.5f) + 0.5f;

            alpha *= (t > 0.5f ? alpha : 1f) * stack.Color.Alpha;

            if (!(alpha >= 0.5f))
            {
                continue;
            }

            float size = stack.Size.Start + ((stack.Size.End - stack.Size.Start) * t);
            (float sa, float ca) = MathF.SinCos(float.DegreesToRadians(puff.Angle));

            Square(
                puff.Position,
                ((right * ca) + (up * sa)) * size,
                ((up * ca) - (right * sa)) * size,
                (stack.Color.Red / 255f, stack.Color.Green / 255f, stack.Color.Blue / 255f, MathF.Round(alpha) / 255f * materialAlpha),
                into);
        }
    }

    private static void FarthestFirst(List<(float Depth, int Mote)> depths) =>
        depths.Sort(static (left, other) =>
            left.Depth.CompareTo(other.Depth) is not 0 and int farther ? -farther : left.Mote.CompareTo(other.Mote));

    /// <summary>`RenderParticle_Color255Size` and its turned twin: a quad half <paramref name="across"/> and half <paramref name="along"/> each way.</summary>
    private static void Square(
        Vector3 centre, Vector3 across, Vector3 along, (float R, float G, float B, float A) color, List<DetailSpriteVertex> into)
    {
        DetailSpriteVertex c0 = Corner(centre - across - along, 0f, 1f);
        DetailSpriteVertex c1 = Corner(centre - across + along, 0f, 0f);
        DetailSpriteVertex c2 = Corner(centre + across + along, 1f, 0f);
        DetailSpriteVertex c3 = Corner(centre + across - along, 1f, 1f);

        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[c0, c1, c2, c0, c2, c3]);

        DetailSpriteVertex Corner(Vector3 at, float u, float v) =>
            new(at.X, at.Y, at.Z, u, v, color.R, color.G, color.B, color.A, u, v, 0f);
    }

    /// <summary>One particle, by its emitter's kind.</summary>
    private static void Particle(
        ImpactEmitter emitter, ImpactParticle particle, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up,
        Func<string, float> materialAlpha, List<DetailSpriteVertex> corners)
    {
        float alpha = materialAlpha(particle.Material);

        if (emitter.Kind == ImpactEmitterKind.Trail)
        {
            Trail(particle, eye, forward, alpha, corners);
        }
        else
        {
            Sprite(emitter.Kind, particle, eye, forward, right, up, alpha, corners);
        }
    }

    private static List<DetailSpriteVertex> Corners(IDictionary<string, List<DetailSpriteVertex>> into, string material)
    {
        if (!into.TryGetValue(material, out List<DetailSpriteVertex>? corners))
        {
            into[material] = corners = [];
        }

        return corners;
    }

    /// <summary>A simple, dust or fleck particle: the kind's alpha and size, then `RenderParticle_ColorSizeAngle`.</summary>
    private static void Sprite(
        ImpactEmitterKind kind, ImpactParticle particle, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up,
        float materialAlpha, List<DetailSpriteVertex> into)
    {
        float t = particle.Lifetime / particle.DieTime;
        float alpha;
        float size;

        switch (kind)
        {
            case ImpactEmitterKind.Fleck:
                alpha = 1f - t;
                size = particle.Size;
                break;
            case ImpactEmitterKind.Dust:
                alpha = DustAlpha(t) * Fade(particle.Position, eye, forward);
                size = Lerp(particle.StartSize, particle.EndSize, t);
                break;
            default:
                alpha = (particle.StartAlpha / 255f) + (((particle.EndAlpha / 255f) - (particle.StartAlpha / 255f)) * t);
                alpha *= Fade(particle.Position, eye, forward);
                size = Lerp(particle.StartSize, particle.EndSize, t);
                break;
        }

        if (alpha < 0.001f)
        {
            return;
        }

        (float sa, float ca) = MathF.SinCos(particle.Roll);
        float r = Byte(particle.Colour.R / 255f);
        float g = Byte(particle.Colour.G / 255f);
        float b = Byte(particle.Colour.B / 255f);
        float a = Byte(alpha) * materialAlpha;

        DetailSpriteVertex Corner(float across, float along, float u, float v)
        {
            Vector3 at = particle.Position + (right * (across * size)) + (up * (along * size));

            return new DetailSpriteVertex(at.X, at.Y, at.Z, u, v, r, g, b, a, u, v, 0f);
        }

        DetailSpriteVertex c0 = Corner(-ca + sa, -sa - ca, 0f, 1f);
        DetailSpriteVertex c1 = Corner(-ca - sa, -sa + ca, 0f, 0f);
        DetailSpriteVertex c2 = Corner(ca - sa, sa + ca, 1f, 0f);
        DetailSpriteVertex c3 = Corner(ca + sa, sa - ca, 1f, 1f);

        // A span, so the six corners go on the stack: `AddRange([…])` binds the `IEnumerable` overload and made an array
        // and a wrapper per quad, ~59 KB a frame on f12 (B599, measurements/2026-10-29-allocation-census.md).
        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[c0, c1, c2, c0, c2, c3]);
    }

    /// <summary>`CTrailParticles::RenderParticles` and `Tracer_Draw`.</summary>
    private static void Trail(ImpactParticle particle, Vector3 eye, Vector3 forward, float materialAlpha, List<DetailSpriteVertex> into)
    {
        float scale = MathF.Max(0.01f, particle.Length * (1f - (particle.Lifetime / particle.DieTime)));
        Vector3 delta = particle.Velocity * scale;
        float width = MathF.Min(delta.Length(), particle.Width);
        Vector3 start = particle.Position;

        // `ClipTracer`: distances in front of the eye; a streak wholly behind is dropped, one crossing is cut.
        float near = Vector3.Dot(start - eye, forward);
        float far = near + Vector3.Dot(delta, forward);

        if (near <= 0f && far <= 0f)
        {
            return;
        }

        if (near <= 0f || far <= 0f)
        {
            float span = far - near;

            if (MathF.Abs(span) < 1e-3f)
            {
                return;
            }

            float fraction = -near / span;

            if (near <= 0f)
            {
                start += delta * fraction;
            }
            else
            {
                delta *= fraction;
            }
        }

        Vector3 normal = Vector3.Cross(delta, start - eye);
        float length = normal.LengthSquared();

        if (length < 1e-3f)
        {
            return;
        }

        normal *= 0.5f * width / MathF.Sqrt(length);

        (byte red, byte green, byte blue) = particle.Colour;
        float r = red / 255f;
        float g = green / 255f;
        float b = blue / 255f;
        float a = materialAlpha;

        DetailSpriteVertex v0 = Vertex(start - normal, 0f, 0f);
        DetailSpriteVertex v1 = Vertex(start + normal, 1f, 0f);
        DetailSpriteVertex v2 = Vertex(start - normal + delta, 0f, 1f);
        DetailSpriteVertex v3 = Vertex(start + normal + delta, 1f, 1f);

        // `MATERIAL_QUADS` in the order 0, 1, 3, 2.
        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[v0, v1, v3, v0, v3, v2]);

        DetailSpriteVertex Vertex(Vector3 at, float u, float v) => new(at.X, at.Y, at.Z, u, v, r, g, b, a, u, v, 0f);
    }

    /// <summary>`CFXQuad::Draw`, with no bias and no colour fade.</summary>
    private static void Quad(ImpactQuad quad, float materialAlpha, List<DetailSpriteVertex> into)
    {
        float t = quad.Lifetime / quad.DieTime;
        float scale = quad.Scale.Start + ((quad.Scale.End - quad.Scale.Start) * t);
        float alpha = Math.Clamp(quad.Alpha.Start + ((quad.Alpha.End - quad.Alpha.Start) * t), 0f, 1f);

        if (alpha == 0f)
        {
            return;
        }

        (Vector3 across, Vector3 upward) = ParticleControlPoint.AxesOf(quad.Normal);
        float yaw = float.DegreesToRadians(quad.Yaw);
        float yaw90 = float.DegreesToRadians(quad.Yaw + 90f);
        Vector3 right = ((across * MathF.Cos(yaw)) - (upward * MathF.Sin(yaw))) * (scale * 0.5f);
        Vector3 up = ((across * MathF.Cos(yaw90)) - (upward * MathF.Sin(yaw90))) * (scale * 0.5f);
        float a = alpha * materialAlpha;

        DetailSpriteVertex v0 = Vertex(quad.Origin + right - up, 1f, 1f);
        DetailSpriteVertex v1 = Vertex(quad.Origin - right - up, 0f, 1f);
        DetailSpriteVertex v2 = Vertex(quad.Origin - right + up, 0f, 0f);
        DetailSpriteVertex v3 = Vertex(quad.Origin + right + up, 1f, 0f);

        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[v0, v1, v2, v0, v2, v3]);

        DetailSpriteVertex Vertex(Vector3 at, float u, float v) => new(at.X, at.Y, at.Z, u, v, 1f, 1f, 1f, a, u, v, 0f);
    }

    /// <summary>`CDustParticle::UpdateAlpha`: `1 − t`, squared once it falls below 0.75.</summary>
    private static float DustAlpha(float t)
    {
        float ramp = 1f - t;

        return ramp < 0.75f ? ramp * ramp : ramp;
    }

    /// <summary>`GetAlphaDistanceFade` over `CSimpleEmitter`'s near clip.</summary>
    private static float Fade(Vector3 position, Vector3 eye, Vector3 forward)
    {
        float depth = Vector3.Dot(position - eye, forward);

        if (depth > NearClipMaximum)
        {
            return 1f;
        }

        return depth > NearClipMinimum ? (depth - NearClipMinimum) / (NearClipMaximum - NearClipMinimum) : 0f;
    }

    private static float Lerp(byte start, byte end, float t) => start + ((end - start) * t);

    /// <summary>`RoundFloatToInt( c · 254.9 )` back over 255, as the vertex colour carries it.</summary>
    private static float Byte(float value) => MathF.Round(value * 254.9f) / 255f;
}
