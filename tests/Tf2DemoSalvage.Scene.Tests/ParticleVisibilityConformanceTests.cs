using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`SetupParticleVisibility` and what the render list does with it (`builtin_particle_render_ops.obj`, `particle_sort.obj`, *read in disassembly*, B1382).</summary>
public sealed class ParticleVisibilityConformanceTests
{
    private static ParticleFunction Renderer(params (string Named, double Value)[] said) => new(
        "render_animated_sprites",
        "draw",
        said.ToDictionary(static one => one.Named, static one => new DmxValue(DmxAttributeType.Real, one.Value), StringComparer.Ordinal));

    private static ParticleEffect Effect(ParticleFunction renderer)
    {
        ParticleEffect effect = new(new ParticleSystem("seen", [], [], [], [renderer], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)));
        effect.SetControlPoint(1, new ParticleControlPoint(new Vector3(7f, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ));

        return effect;
    }

    /// <summary>
    /// The seen share runs the two scales between their bounds: half of 0.2 to 0.8 seen is half way from 0.1 to 0.5 and from 2 to 4. Under the
    /// least it is the minimum, past the most the maximum; the proxy stands at the control point named, as wide as it says.
    /// </summary>
    [TestCase(0f, 0.1f, 2f)]
    [TestCase(0.5f, 0.3f, 3f)]
    [TestCase(1f, 0.5f, 4f)]
    public void Of_ARendererWithAProxy_ScalesBetweenItsBounds(float seen, float alpha, float radius)
    {
        ParticleFunction renderer = Renderer(
            ("Visibility Proxy Input Control Point Number", 1d),
            ("Visibility Proxy Radius", 3d),
            ("Visibility input minimum", 0.2d),
            ("Visibility input maximum", 0.8d),
            ("Visibility Alpha Scale minimum", 0.1d),
            ("Visibility Alpha Scale maximum", 0.5d),
            ("Visibility Radius Scale minimum", 2d),
            ("Visibility Radius Scale maximum", 4d));
        List<GlowQuery> asked = [];

        (float Alpha, float Radius) scaled = ParticleVisibility.Of(renderer, 0, Effect(renderer), query =>
        {
            asked.Add(query);
            return seen;
        }).ShouldNotBeNull();

        scaled.Alpha.ShouldBe(alpha, 0.0001f);
        scaled.Radius.ShouldBe(radius, 0.0001f);
        (asked[0].Position.X, asked[0].ProxySize, asked[0].ProxyAspect).ShouldBe((7f, 3f, 1f));
    }

    /// <summary>The bounds left out: the alpha is what is seen and the radius stays. Equal bounds are a step at the most.</summary>
    [TestCase(1d, 0.25f, 0.25f)]
    [TestCase(0d, 0.25f, 1f)]
    public void Of_TheDefaults_FadeTheAlphaAlone(double most, float seen, float alpha)
    {
        ParticleFunction renderer = Renderer(("Visibility Proxy Input Control Point Number", 0d), ("Visibility input maximum", most));

        ParticleVisibility.Of(renderer, 0, Effect(renderer), _ => seen).ShouldBe((alpha, 1f));
    }

    /// <summary>The number is -1 where none is stated, and then nothing is asked; nor is it by a view that asks nothing.</summary>
    [Test]
    public void Of_NoProxyOrNoView_AsksNothing()
    {
        ParticleFunction plain = Renderer();
        ParticleFunction proxied = Renderer(("Visibility Proxy Input Control Point Number", 0d));

        ParticleVisibility.Of(plain, 0, Effect(plain), _ => throw new InvalidOperationException("asked")).ShouldBeNull();
        ParticleVisibility.Of(proxied, 0, Effect(proxied), sees: null).ShouldBeNull();
    }

    /// <summary>Each effect's renderer has a query of its own, the same each frame (`m_nQueryHandle`).</summary>
    [Test]
    public void Of_TwoEffectsAndTwoRenderers_EachHoldTheirOwnQuery()
    {
        ParticleFunction renderer = Renderer(("Visibility Proxy Input Control Point Number", 0d));
        ParticleEffect first = Effect(renderer), second = Effect(renderer);
        List<int> asked = [];

        foreach ((ParticleEffect effect, int number) in new[] { (first, 0), (first, 1), (second, 0), (first, 0) })
        {
            ParticleVisibility.Of(renderer, number, effect, query =>
            {
                asked.Add(query.Entity);
                return 1f;
            });
        }

        asked.Distinct().Count().ShouldBe(3);
        asked[3].ShouldBe(asked[0]);
    }

    /// <summary>`s_GenerateData`: the render list's alpha and radius are the particle's by the two scales, the alpha no more than 1; none seen draws nothing.</summary>
    [TestCase(0.5f, 2f, 0.4f, 10f)]
    [TestCase(4f, 1f, 1f, 5f)]
    [TestCase(0f, 1f, null, 0f)]
    public void Build_AVisibility_ScalesEveryParticle(float alpha, float radius, float? drawn, float half)
    {
        ParticleStore particles = new();
        particles.Add(Vector3.Zero, lives: 1f);
        particles.Fade(0, 0.8f);
        particles.Resize(0, 5f);
        List<DetailSpriteVertex> corners = [];

        ParticleSprites.Build(particles, Vector3.UnitX, Vector3.UnitY, corners, [], 0f, false, false, visibility: (alpha, radius));

        if (drawn is not { } expected)
        {
            corners.ShouldBeEmpty();
            return;
        }

        corners[0].Alpha.ShouldBe(expected, 0.0001f);
        corners.Max(static corner => corner.X).ShouldBe(half, 0.0001f);
    }
}
