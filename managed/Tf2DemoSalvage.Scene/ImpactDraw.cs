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
    /// <summary>Adds every live particle and quad of an effect to its material's corners.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="into">Corners by material, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Build(
        ImpactEffect effect,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        IDictionary<string, List<DetailSpriteVertex>> into)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(into);

        // Indexed, because the three lists are `IList`-typed and a `foreach` over one boxes its enumerator — per effect and
        // per emitter, every frame (B599).
        for (int e = 0; e < effect.Emitters.Count; e++)
        {
            ImpactEmitter emitter = effect.Emitters[e];

            for (int p = 0; p < emitter.Particles.Count; p++)
            {
                Particle(emitter, emitter.Particles[p], eye, forward, right, up, Corners(into, emitter.Particles[p].Material));
            }
        }

        Quads(effect, into);
        Lines(effect, eye, into);
    }

    /// <summary>One emitter's live particles, each into the corners its material is given by <paramref name="cornersFor"/>.</summary>
    /// <param name="emitter">The emitter.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="cornersFor">The corners a material's quads go into.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void BuildEmitter(
        ImpactEmitter emitter,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        ArgumentNullException.ThrowIfNull(cornersFor);

        for (int p = 0; p < emitter.Particles.Count; p++)
        {
            ImpactParticle particle = emitter.Particles[p];

            Particle(emitter, particle, eye, forward, right, up, cornersFor(particle.Material));
        }
    }

    /// <summary>An effect's live quads — `CFXQuad`s, client-side effects — into their materials' corners.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="into">Corners by material, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Quads(ImpactEffect effect, IDictionary<string, List<DetailSpriteVertex>> into)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(into);

        for (int q = 0; q < effect.Quads.Count; q++)
        {
            ImpactQuad quad = effect.Quads[q];

            if (quad.Lifetime < quad.DieTime)
            {
                Quad(quad, Corners(into, quad.Material));
            }
        }
    }

    /// <summary>An effect's live lines — `CFXLine::Draw` (`fx_line.cpp`) — into their materials' corners.</summary>
    /// <param name="effect">The effect.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="into">Corners by material, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Lines(ImpactEffect effect, Vector3 eye, IDictionary<string, List<DetailSpriteVertex>> into)
    {
        ArgumentNullException.ThrowIfNull(effect);
        ArgumentNullException.ThrowIfNull(into);

        for (int each = 0; each < effect.Lines.Count; each++)
        {
            ImpactLine line = effect.Lines[each];

            if (line.Lifetime >= line.DieTime)
            {
                continue;
            }

            float t = line.Lifetime / line.DieTime;
            Vector3 end = line.End + (line.EndVelocity * line.Lifetime);
            Vector3 cross = Vector3.Cross(line.Start - end, end - eye);
            float length = cross.Length();
            Vector3 aside = length > 0f ? cross / length * (line.Scale.Start + ((line.Scale.End - line.Scale.Start) * t)) : Vector3.Zero;

            // `color.a *= alpha`, cut to a byte.
            float alpha = MathF.Truncate(255f * Math.Clamp(line.StartAlpha * (1f - t), 0f, 1f)) / 255f;

            DetailSpriteVertex v0 = Vertex(line.Start - aside, 1f, 1f);
            DetailSpriteVertex v1 = Vertex(line.Start + aside, 0f, 1f);
            DetailSpriteVertex v2 = Vertex(end + aside, 0f, 0f);
            DetailSpriteVertex v3 = Vertex(end - aside, 1f, 0f);

            Corners(into, line.Material).AddRange((ReadOnlySpan<DetailSpriteVertex>)[v0, v1, v2, v0, v2, v3]);

            DetailSpriteVertex Vertex(Vector3 at, float u, float v) => new(at.X, at.Y, at.Z, u, v, 1f, 1f, 1f, alpha, u, v, 0f);
        }
    }

    /// <summary>`Bias( x, amount )` (`mathlib_base.cpp:1455-1467`), its rounded constant with it.</summary>
    internal static float Bias(float x, float amount) => MathF.Pow(x, MathF.Log(amount) * -1.4427f);

    [ThreadStatic]
    private static List<(float Depth, int Mote)>? _depths;

    /// <summary>A map's dust, `CDustEffect::RenderParticles` (`c_func_dust.cpp:44-86`) and `RenderParticle_Color255Size` (`particle_util.h:106-147`; B990).</summary>
    /// <param name="dust">The volume.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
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
    internal static void Dust(
        ClientFuncDust dust, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, List<DetailSpriteVertex> into)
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

            Square(mote.Position, right * size, up * size, (r, g, b, MathF.Round(alpha) / 255f), into);
        }
    }

    /// <summary>A smoke stack's puffs, `C_SmokeStack::RenderParticles` (`c_smokestack.cpp:396-424`; B990).</summary>
    /// <param name="stack">The stack.</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="sphere">Whether the material's shader is `ParticleSphere` (<see cref="SpriteAdds.Sphere"/>), which lights each pixel by its normal map.</param>
    /// <param name="into">The material's corners, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// t = lifetime · m_InvLifetime;   alpha = cos( 2π t − π ) · 0.5 + 0.5, squared past half its life, · m_clrRender.a;   size = lerp( start, end, t )
    /// color = m_clrRender + ambient / dist², and + directional / dist² where the shader is not ParticleSphere;   scaled down to 1 at its most
    ///         (CParticleSphereRenderer::RenderParticle, particlesphererenderer.h:90-190);   turned by m_flAngle
    /// </code>
    /// Farthest first, as <see cref="Dust"/>. *Not carried*: the round to a 255th of a lit color, a 510th at most.
    /// </remarks>
    internal static void Smoke(
        ClientSmokeStackEntity stack, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, bool sphere,
        List<DetailSpriteVertex> into)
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

            Vector3 color = (new Vector3(stack.Color.Red, stack.Color.Green, stack.Color.Blue) / 255f) + stack.AmbientLight.At(puff.Position);

            if (!sphere)
            {
                color += stack.DirectionalLight.At(puff.Position);
            }

            // `ClampColor`.
            color /= MathF.Max(1f, MathF.Max(color.X, MathF.Max(color.Y, color.Z)));

            int from = into.Count;

            Square(
                puff.Position,
                ((right * ca) + (up * sa)) * size,
                ((up * ca) - (right * sa)) * size,
                (color.X, color.Y, color.Z, MathF.Round(alpha) / 255f),
                into);

            for (int at = from; sphere && at < into.Count; at++)
            {
                into[at] = OnSphere(into[at], stack.DirectionalLight, eye, forward, right, up);
            }
        }
    }

    /// <summary>`STEAMJET_NUMRAMPS` (`c_steamjet.cpp:21`).</summary>
    private const int SteamRamps = 5;

    /// <summary>`UpdateLightingRamp`'s five colors (`c_steamjet.cpp:488-522`; B990).</summary>
    /// <param name="ramp">Where and with what the jet sampled.</param>
    /// <param name="light">`WorldGetLightForPoint( at, false )`.</param>
    /// <returns>The colors, from the jet on, each scaled down to 1 at its most.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="light"/> is null.</exception>
    public static Vector3[] SteamColors(SteamRamp ramp, Func<Vector3, Vector3> light)
    {
        ArgumentNullException.ThrowIfNull(light);

        Vector3[] colors = new Vector3[SteamRamps];

        for (int at = 0; at < SteamRamps; at++)
        {
            Vector3 color = light(ramp.From + ((ramp.To - ramp.From) * ((float)at / (SteamRamps - 1))));

            color = ramp.Emissive ? Vector3.Clamp(color + ramp.Color, Vector3.Zero, Vector3.One) : color * ramp.Color;
            colors[at] = color / MathF.Max(1f, MathF.Max(color.X, MathF.Max(color.Y, color.Z)));
        }

        return colors;
    }

    /// <summary>A steam jet's puffs, `C_SteamJet::RenderParticles` (`c_steamjet.cpp:389-434`; B990).</summary>
    /// <param name="jet">The jet.</param>
    /// <param name="colors">Its light (<see cref="SteamColors"/>).</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="into">The material's corners, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// color = the five by lifetime / ( die + 0.001 );   alpha = sin( π · lifetime / die ) · m_clrRender.a;   turned by m_flRoll, a heat wave not
    /// size  = lerp( start, end, lifetime ): by the SECONDS it has lived and not by their share (`:419`, `:428`), so past one it goes beyond the end
    /// </code>
    /// Farthest first, as <see cref="Dust"/>. *Not carried*: a heat wave's random normal (`:358-360`), which its `Refract` reads only for a reflection.
    /// </remarks>
    internal static void Steam(
        ClientSteamJet jet, IReadOnlyList<Vector3> colors, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, List<DetailSpriteVertex> into)
    {
        ArgumentNullException.ThrowIfNull(jet);
        ArgumentNullException.ThrowIfNull(colors);
        ArgumentNullException.ThrowIfNull(into);

        List<(float Depth, int Mote)> depths = _depths ??= [];
        depths.Clear();

        for (int each = 0; each < jet.Puffs.Count; each++)
        {
            float depth = Vector3.Dot(jet.Puffs[each].Position - eye, forward);

            if (depth > 0f)
            {
                depths.Add((depth, each));
            }
        }

        FarthestFirst(depths);

        foreach ((float _, int each) in depths)
        {
            SteamPuff puff = jet.Puffs[each];
            float alpha = MathF.Sin(puff.Lifetime * 3.14159f / puff.DieTime) * (jet.Color.Alpha / 255f);

            if (!(alpha >= 0.001f))
            {
                continue;
            }

            float along = puff.Lifetime / (puff.DieTime + 0.001f) * (SteamRamps - 1);
            int from = Math.Clamp((int)along, 0, SteamRamps - 2);
            Vector3 color = Vector3.Min(Vector3.Lerp(colors[from], colors[from + 1], along - from), Vector3.One);
            (float start, float end) = jet.HeatWave ? jet.Size : (puff.StartSize, puff.EndSize);
            float size = start + ((end - start) * puff.Lifetime);
            (float sa, float ca) = MathF.SinCos(jet.HeatWave ? 0f : puff.Roll);

            Square(
                puff.Position,
                ((right * ca) + (up * sa)) * size,
                ((up * ca) - (right * sa)) * size,
                (Byte(color.X), Byte(color.Y), Byte(color.Z), Byte(alpha)),
                into);
        }
    }

    /// <summary>
    /// `particlesphere_vs20.fxc:92-131` for one corner: the way to the light in the normal map's space, halved and raised by a half, in
    /// <see cref="DetailSpriteVertex.NextU"/> to <see cref="DetailSpriteVertex.Blend"/>, and the light there in the second image's first three.
    /// </summary>
    /// <remarks>
    /// The shader's own four-part arithmetic, its `w` with it. The camera's space is X right, Y up and Z behind. `ParticleSphereProxy` hands it
    /// the light there and its color by its intensity (`particle_proxies.cpp:39-63`), which the shader's code splits again.
    /// </remarks>
    internal static DetailSpriteVertex OnSphere(
        DetailSpriteVertex corner, ParticleLight light, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up)
    {
        Vector3 InView(Vector3 place) =>
            new(Vector3.Dot(place - eye, right), Vector3.Dot(place - eye, up), -Vector3.Dot(place - eye, forward));

        Vector3 at = InView(new Vector3(corner.X, corner.Y, corner.Z));
        Vector3 toLight = InView(light.Position) - at;
        Vector4 ahead = Vector4.Normalize(new Vector4(at.X, at.Y, -at.Z, 1f));
        Vector4 above = Vector4.Normalize(new Vector4(0f, ahead.Z, -ahead.Y, ahead.W));
        Vector4 aside = new(
            (above.Y * ahead.Z) - (above.Z * ahead.Y),
            (above.Z * ahead.X) - (above.X * ahead.Z),
            (above.X * ahead.Y) - (above.Y * ahead.X),
            0f);
        Vector4 tangent = (aside * toLight.X) + (above * toLight.Y) + (ahead * toLight.Z);
        Vector4 way = (Vector4.Normalize(tangent) * 0.5f) + new Vector4(0.5f);

        Vector3 total = light.Color * light.Intensity;
        float most = MathF.Max(0.01f, MathF.Max(total.X, MathF.Max(total.Y, total.Z)));
        Vector3 lit = total / most * MathF.Min(1f, most / tangent.LengthSquared());

        return corner with { NextU = way.X, NextV = way.Y, Blend = way.Z, SecondU = lit.X, SecondV = lit.Y, SecondNextU = lit.Z };
    }

    /// <summary>A smoke volume's puffs, `C_FuncSmokeVolume::RenderParticles` (`c_func_smokevolume.cpp:489-543`; B990).</summary>
    /// <param name="volume">The volume.</param>
    /// <param name="cells">Its cells (<see cref="SmokeVolumeCells.Of"/>).</param>
    /// <param name="eye">The camera's position.</param>
    /// <param name="forward">Its forward.</param>
    /// <param name="right">Its right.</param>
    /// <param name="up">Its up.</param>
    /// <param name="into">The material's corners, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// color = m_Color1 + ( m_Color2 − m_Color1 ) · shade / 255.1,  by the light of its cells, or plus it and no more than 1 when emissive
    /// alpha = m_CurrentDensity · its cells' fade · GetAlphaDistanceFade( 10, 30 )
    /// </code>
    /// **Never sorted**: its sort key is 1 for every puff (`:526`), so they stay as they were put in the list, the last made first.
    /// </remarks>
    internal static void Volume(
        ClientSmokeVolume volume, IReadOnlyList<SmokeCell> cells, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up,
        List<DetailSpriteVertex> into)
    {
        ArgumentNullException.ThrowIfNull(volume);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(into);

        for (int each = volume.Puffs.Count - 1; each >= 0; each--)
        {
            VolumePuff puff = volume.Puffs[each];
            SmokeCell home = cells[puff.Home];
            SmokeCell other = cells[puff.Other];
            Vector3 at = volume.PlaceOf(puff);
            float depth = Vector3.Dot(at - eye, forward);
            float alpha = volume.Density * (home.Fade + ((other.Fade - home.Fade) * puff.Share)) * Math.Clamp((depth - 10f) / 20f, 0f, 1f);

            if (!(alpha >= 0.001f))
            {
                continue;
            }

            Vector3 color = volume.Colors.First + ((volume.Colors.Second - volume.Colors.First) * (puff.Shade / 255.1f));
            Vector3 light = new Vector3(
                Between(home.Red, other.Red, puff.Share), Between(home.Green, other.Green, puff.Share), Between(home.Blue, other.Blue, puff.Share)) / 255f;

            color = volume.Emissive ? Vector3.Min(color + light, Vector3.One) : color * light;

            (float sa, float ca) = MathF.SinCos(puff.Rotation);

            Square(
                at,
                ((right * ca) + (up * sa)) * volume.Radius,
                ((up * ca) - (right * sa)) * volume.Radius,
                (Byte(color.X), Byte(color.Y), Byte(color.Z), Byte(alpha)),
                into);
        }

        // `InterpColor`, cut to a byte.
        static float Between(byte from, byte to, float share) => MathF.Truncate(from + ((to - from) * share));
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
        List<DetailSpriteVertex> corners)
    {
        if (emitter.Kind == ImpactEmitterKind.Trail)
        {
            Trail(particle, eye, forward, corners);
        }
        else
        {
            Sprite(emitter, particle, eye, forward, right, up, corners);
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

    /// <summary>A sprite of any kind but a trail: the kind's alpha, color and size, then `RenderParticle_ColorSizeAngle`.</summary>
    private static void Sprite(
        ImpactEmitter emitter, ImpactParticle particle, Vector3 eye, Vector3 forward, Vector3 right, Vector3 up,
        List<DetailSpriteVertex> into)
    {
        float t = particle.Lifetime / particle.DieTime;
        float size = emitter.Kind == ImpactEmitterKind.Fleck ? particle.Size : Lerp(particle.StartSize, particle.EndSize, t);
        float ramp = 1f;
        float alpha;

        switch (emitter.Kind)
        {
            case ImpactEmitterKind.Fleck:
                alpha = 1f - t;
                break;
            case ImpactEmitterKind.Dust or ImpactEmitterKind.Bubble:
                alpha = DustAlpha(t);
                break;
            case ImpactEmitterKind.Fire:
                alpha = ramp = Bias(1f - t, 0.25f);
                break;
            case ImpactEmitterKind.Splash when emitter.ClipHeight is { } height:
                // `RemapValClamped( z, height, height - size / 2, 1, 0 )`: gone as it sinks by half its size.
                alpha = particle.StartAlpha / 255f * Math.Clamp(1f - ((height - particle.Position.Z) / (size * 0.5f)), 0f, 1f);
                break;
            default:
                alpha = (particle.StartAlpha / 255f) + (((particle.EndAlpha / 255f) - (particle.StartAlpha / 255f)) * t);
                break;
        }

        if (emitter.Kind != ImpactEmitterKind.Fleck)
        {
            alpha *= Fade(particle.Position, eye, forward, emitter.NearClip);
        }

        if (alpha < 0.001f)
        {
            return;
        }

        (float sa, float ca) = MathF.SinCos(particle.Roll);
        float r = Byte(particle.Colour.R * ramp / 255f);
        float g = Byte(particle.Colour.G * ramp / 255f);
        float b = Byte(particle.Colour.B * ramp / 255f);
        float a = Byte(alpha);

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
    private static void Trail(ImpactParticle particle, Vector3 eye, Vector3 forward, List<DetailSpriteVertex> into)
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
        float a = (particle.TrailAlpha ?? 255) / 255f;

        DetailSpriteVertex v0 = Vertex(start - normal, 0f, 0f);
        DetailSpriteVertex v1 = Vertex(start + normal, 1f, 0f);
        DetailSpriteVertex v2 = Vertex(start - normal + delta, 0f, 1f);
        DetailSpriteVertex v3 = Vertex(start + normal + delta, 1f, 1f);

        // `MATERIAL_QUADS` in the order 0, 1, 3, 2.
        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[v0, v1, v3, v0, v3, v2]);

        DetailSpriteVertex Vertex(Vector3 at, float u, float v) => new(at.X, at.Y, at.Z, u, v, r, g, b, a, u, v, 0f);
    }

    /// <summary>`CFXQuad::Draw`, with no colour fade.</summary>
    private static void Quad(ImpactQuad quad, List<DetailSpriteVertex> into)
    {
        float t = quad.Lifetime / quad.DieTime;
        float scale = quad.Scale.Start + ((quad.Scale.End - quad.Scale.Start) * (quad.ScaleBias is { } grown ? Bias(t, grown) : t));
        float alpha = Math.Clamp(
            quad.Alpha.Start + ((quad.Alpha.End - quad.Alpha.Start) * (quad.AlphaBias is { } faded ? Bias(t, faded) : t)), 0f, 1f);
        (float r, float g, float b) = (quad.Color.X, quad.Color.Y, quad.Color.Z);

        if (alpha == 0f)
        {
            return;
        }

        (Vector3 across, Vector3 upward) = ParticleControlPoint.AxesOf(quad.Normal);
        float turned = quad.Yaw + (quad.YawDelta * quad.Lifetime);
        float yaw = float.DegreesToRadians(turned);
        float yaw90 = float.DegreesToRadians(turned + 90f);
        Vector3 right = ((across * MathF.Cos(yaw)) - (upward * MathF.Sin(yaw))) * (scale * 0.5f);
        Vector3 up = ((across * MathF.Cos(yaw90)) - (upward * MathF.Sin(yaw90))) * (scale * 0.5f);

        DetailSpriteVertex v0 = Vertex(quad.Origin + right - up, 1f, 1f);
        DetailSpriteVertex v1 = Vertex(quad.Origin - right - up, 0f, 1f);
        DetailSpriteVertex v2 = Vertex(quad.Origin - right + up, 0f, 0f);
        DetailSpriteVertex v3 = Vertex(quad.Origin + right + up, 1f, 0f);

        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[v0, v1, v2, v0, v2, v3]);

        DetailSpriteVertex Vertex(Vector3 at, float u, float v) => new(at.X, at.Y, at.Z, u, v, r, g, b, alpha, u, v, 0f);
    }

    /// <summary>`CDustParticle::UpdateAlpha`: `1 − t`, squared once it falls below 0.75.</summary>
    private static float DustAlpha(float t)
    {
        float ramp = 1f - t;

        return ramp < 0.75f ? ramp * ramp : ramp;
    }

    /// <summary>`GetAlphaDistanceFade` over `CSimpleEmitter`'s near clip.</summary>
    private static float Fade(Vector3 position, Vector3 eye, Vector3 forward, (float From, float To) clip) =>
        Math.Clamp((Vector3.Dot(position - eye, forward) - clip.From) / (clip.To - clip.From), 0f, 1f);

    private static float Lerp(byte start, byte end, float t) => start + ((end - start) * t);

    /// <summary>`RoundFloatToInt( c · 254.9 )` back over 255, as the vertex colour carries it.</summary>
    private static float Byte(float value) => MathF.Round(value * 254.9f) / 255f;
}
