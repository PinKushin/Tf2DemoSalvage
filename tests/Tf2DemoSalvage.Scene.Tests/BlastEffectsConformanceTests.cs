using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`C_BaseExplosionEffect` and `C_WaterExplosionEffect` (`fx_explosion.cpp`), what they are made of (`fx_quad.cpp`, `fx_line.cpp`, `fx_water.cpp`) and the flash (`warp_overlay.cpp`; B1074).</summary>
public sealed class BlastEffectsConformanceTests
{
    private static readonly Func<Vector3, Vector3, BspTrace> Open = static (_, _) => new BspTrace(1f, -1, default, false);

    /// <summary>A draw that answers the middle of every range: a spread of nothing, so everything flies straight away.</summary>
    private static readonly Func<float, float, float> Middle = static (least, most) => (least + most) * 0.5f;

    private static readonly Func<Vector3, Vector3> White = static _ => Vector3.One;

    private static readonly SceneBlast Dry = new(100, (10f, 20f, 30f), 128, 50, 1f, BlastLimits.None);

    /// <summary>
    /// Each of six probes pushes back by what of it struck: a floor half way down pushes up; a wall at half way and a floor at a quarter push
    /// away from both, the nearer more; nothing struck is up (`fx_explosion.cpp:741-815`).
    /// </summary>
    [TestCase(1f, 0.5f, 0f, 0f, 1f)]
    [TestCase(0.5f, 0.25f, -0.5547f, 0f, 0.83205f)]
    [TestCase(1f, 1f, 0f, 0f, 1f)]
    public void ForceDirection_ByWhatTheProbesStrike_IsAwayFromIt(float wall, float floor, float x, float y, float z)
    {
        Vector3 away = BlastEffects.ForceDirection(new Vector3(10f, 20f, 30f), 100f, (from, to) =>
        {
            Vector3 way = to - from;
            way.Length().ShouldBe(100f, 0.001f, "as long as the magnitude");

            float fraction = way.X > 1f ? wall : 1f;

            return new BspTrace(way.Z < -1f ? floor : fraction, -1, default, false);
        });

        Vector3.Distance(away, new Vector3(x, y, z)).ShouldBeLessThan(1e-4f);
    }

    /// <summary>What the flags and a scale of 0 leave out, by how many particles of each kind are left.</summary>
    [TestCase(BlastLimits.None, 1f, 4 + 8 + 32, 16, 32, 12, 24)]
    [TestCase(BlastLimits.NoFireballSmoke, 1f, 0, 16, 32, 12, 24)]
    [TestCase(BlastLimits.NoFireball, 1f, 0, 0, 0, 12, 24)]
    [TestCase(BlastLimits.None, 0f, 0, 0, 0, 12, 24)]
    [TestCase(BlastLimits.NoParticles, 1f, 4 + 8 + 32, 16, 32, 0, 0)]
    public void Create_InTheDry_IsWhatItsFlagsLeave(BlastLimits flags, float scale, int smoke, int embers, int fire, int sparks, int flecks)
    {
        ImpactEffect effect = BlastEffects.Create(Dry with { Flags = flags, Scale = scale }, Open, White, Middle);

        Of(effect, ImpactEmitterKind.Fire, "particle/particle_noisesphere").Count.ShouldBe(smoke);
        Of(effect, ImpactEmitterKind.Fire, "effects/fire_embers2").Count.ShouldBe(embers);
        Of(effect, ImpactEmitterKind.Fire, "effects/fire_cloud2").Count.ShouldBe(fire);
        Of(effect, ImpactEmitterKind.Trail, "effects/fire_cloud2").Count.ShouldBe(sparks);
        Of(effect, ImpactEmitterKind.Fleck, "effects/fleck_cement2").Count.ShouldBe(flecks);
        (effect.Quads.Count, effect.Lines.Count).ShouldBe((0, 0));
    }

    /// <summary>
    /// A fireball straight up (`:506-553`): a deviation of 0.7, its spread; 600 by 16 by half of 0.49 is 2352 a second; 59 by 0.7 is 41, and
    /// half as large again at its end.
    /// </summary>
    [Test]
    public void Create_AFireball_FliesByItsDeviation()
    {
        ImpactParticle fire = Of(BlastEffects.Create(Dry, Open, White, Middle), ImpactEmitterKind.Fire, "effects/fire_cloud2")[0];

        fire.Position.ShouldBe(new Vector3(10f, 20f, 30f));
        fire.Velocity.Z.ShouldBe(2352f, 0.1f);
        (fire.StartSize, fire.EndSize, fire.StartAlpha, fire.EndAlpha).ShouldBe(((byte)41, (byte)61, (byte)255, (byte)0));
        fire.DieTime.ShouldBe(0.3f, 1e-5f);
        fire.Colour.ShouldBe(((byte)192, (byte)192, (byte)192));
    }

    /// <summary>
    /// Smoke is the light 32 along by a number up to that light's own brightness (`:236-303`): of (0.8, 0.4, 0.2), 0.498, whose 63 to 126 is 95
    /// in the middle.
    /// </summary>
    [Test]
    public void Create_Smoke_IsTheLightByItsOwnBrightness()
    {
        Vector3? asked = null;
        ImpactParticle smoke = Of(
            BlastEffects.Create(
                Dry,
                Open,
                at =>
                {
                    asked = at;
                    return new Vector3(0.8f, 0.4f, 0.2f);
                },
                Middle),
            ImpactEmitterKind.Fire,
            "particle/particle_noisesphere")[0];

        asked.ShouldBe(new Vector3(10f, 20f, 62f));
        smoke.Colour.ShouldBe(((byte)76, (byte)38, (byte)19));
        (smoke.StartSize, smoke.EndSize).ShouldBe(((byte)72, (byte)144));
    }

    /// <summary>
    /// In water (`:973-1307`): a ring and two columns on the surface unless it has no fireball, bubbles only more than 128 deep and unless it has
    /// no particles, and always 36 drops and a gout of 16.
    /// </summary>
    [TestCase(200f, BlastLimits.None, 1, 2, 16)]
    [TestCase(128f, BlastLimits.None, 1, 2, 0)]
    [TestCase(200f, BlastLimits.NoParticles, 1, 2, 0)]
    [TestCase(200f, BlastLimits.NoFireball, 0, 0, 16)]
    public void Create_InWater_IsASplashOverIt(float depth, BlastLimits flags, int rings, int columns, int bubbles)
    {
        ImpactEffect effect = BlastEffects.Create(
            Dry with { Flags = flags, Water = ((10f, 20f, 30f + depth), depth) }, Open, White, Middle);

        (effect.Quads.Count, effect.Lines.Count).ShouldBe((rings, columns));
        effect.Emitters.Where(static emitter => emitter.Kind == ImpactEmitterKind.Bubble).Sum(static emitter => emitter.Particles.Count).ShouldBe(bubbles);
        effect.Emitters.Single(static emitter => emitter.Kind == ImpactEmitterKind.Trail).Particles.Count.ShouldBe(36);

        ImpactEmitter gout = effect.Emitters.Single(static emitter => emitter.Kind == ImpactEmitterKind.Splash);
        (gout.Particles.Count, gout.ClipHeight).ShouldBe((16, 30f + depth));

        // `50 * flScale * (8-i)`, `RemapValClamped( i, 7, 0, … )`.
        (gout.Particles[0].Velocity.Z, gout.Particles[0].StartSize, gout.Particles[0].StartAlpha).ShouldBe((800f, (byte)24, (byte)32));
        (gout.Particles[7].Velocity.Z, gout.Particles[7].StartSize, gout.Particles[7].StartAlpha).ShouldBe((100f, (byte)48, (byte)255));
        gout.Particles[9].Velocity.Z.ShouldBe(-100f);
        effect.Emitters.ShouldNotContain(static emitter => emitter.Kind == ImpactEmitterKind.Fire);
    }

    /// <summary>`FX_GetSplashLighting` (`fx_water.h:74-99`): a quarter of the tint and four times the brightness, from a quarter to all.</summary>
    [TestCase(0f, 0f, 0f, 0.75f, 0.75f, 0.75f, 0.25f)]
    [TestCase(0.2f, 0.1f, 0f, 1f, 0.875f, 0.75f, 0.476f)]
    [TestCase(1f, 1f, 1f, 1f, 1f, 1f, 1f)]
    public void SplashLighting_ALight_IsMostlyWhite(float r, float g, float b, float red, float green, float blue, float luminosity)
    {
        (Vector3 color, float bright) = BlastEffects.SplashLighting(new Vector3(r, g, b));

        Vector3.Distance(color, new Vector3(red, green, blue)).ShouldBeLessThan(1e-5f);
        bright.ShouldBe(luminosity, 1e-5f);
    }

    /// <summary>`CExplosionParticle::UpdateAlpha` and `UpdateColor` (`fx_explosion.cpp:95-117`): the square of what is left of its life, whatever its own alpha.</summary>
    [Test]
    public void Build_AFireParticleHalfWay_IsAQuarterOfBoth()
    {
        ImpactEmitter fire = new(ImpactEmitterKind.Fire);
        fire.Particles.Add(new ImpactParticle("m", new Vector3(500f, 0f, 0f), Vector3.Zero, 1f) { Lifetime = 0.5f, Colour = (200, 100, 0), StartSize = 10 });

        DetailSpriteVertex drawn = Drawn(fire)[0];

        (drawn.Red, drawn.Green, drawn.Alpha).ShouldSatisfyAllConditions(
            color => color.Red.ShouldBe(50f / 255f, 0.003f), color => color.Green.ShouldBe(25f / 255f, 0.003f), color => color.Alpha.ShouldBe(0.25f, 0.003f));
    }

    /// <summary>`SetNearClip( 64, 128 )`: half there at 96 units of depth, where an ordinary sprite is whole.</summary>
    [TestCase(96f, 0.5f)]
    [TestCase(64f, 0f)]
    [TestCase(129f, 1f)]
    public void Build_WithANearClip_FadesBetweenIt(float depth, float alpha)
    {
        ImpactEmitter near = new(ImpactEmitterKind.Simple) { NearClip = (64f, 128f) };
        near.Particles.Add(new ImpactParticle("m", new Vector3(depth, 0f, 0f), Vector3.Zero, 1f) { StartAlpha = 255, EndAlpha = 255, StartSize = 1, EndSize = 1 });

        List<DetailSpriteVertex> drawn = Drawn(near);

        (drawn.Count == 0 ? 0f : drawn[0].Alpha).ShouldBe(alpha, 0.003f);
    }

    /// <summary>`CWaterExplosionParticle` slows to 8 a second and turns at a quarter at least (`fx_explosion.cpp:848-890`).</summary>
    [Test]
    public void Step_ABubble_SlowsToItsOwnFloors()
    {
        ImpactEmitter bubbles = new(ImpactEmitterKind.Bubble);
        bubbles.Particles.Add(new ImpactParticle("m", Vector3.Zero, new Vector3(1000f, 0f, 0f), 5f) { RollDelta = 1f });

        bubbles.Step(0.5f, Open, Middle);
        bubbles.Particles[0].Velocity.X.ShouldBe(8f, 1e-3f);

        bubbles.Particles[0] = bubbles.Particles[0] with { RollDelta = 1f };
        bubbles.Step(0.1f, Open, Middle);
        bubbles.Particles[0].RollDelta.ShouldBe(0.25f);
    }

    /// <summary>
    /// `CSplashParticle` (`fx_water.cpp:498-603`): slowed by a 10000th in three seconds and 800 of fall; gone once it and its size are under
    /// the water, and fading from the surface down to half its size below.
    /// </summary>
    [Test]
    public void Step_ASplash_FallsBackUnderTheWater()
    {
        ImpactEmitter splash = new(ImpactEmitterKind.Splash) { ClipHeight = 100f };
        splash.Particles.Add(new ImpactParticle("m", new Vector3(500f, 0f, 100f), new Vector3(0f, 0f, 100f), 2f) { StartSize = 20, EndSize = 20, StartAlpha = 255 });

        splash.Step(0.1f, Open, Middle);

        // 100 by 0.0001 to the 30th part of one, less 80.
        splash.Particles[0].Velocity.Z.ShouldBe(-6.4358f, 1e-3f);
        Drawn(splash)[0].Alpha.ShouldBe(0.934f, 0.005f, "0.64 under, of 10");

        splash.Step(0.1f, Open, Middle);
        splash.Particles.Count.ShouldBe(1, "8.95 under by now, less than its size");
        splash.Step(0.1f, Open, Middle);
        splash.Particles.ShouldBeEmpty();
    }

    /// <summary>`Bias` of its growth and its fade, its color, and what it has turned (`fx_quad.cpp:42-130`): half way, 0.5 to the 0.2345 and to the 2nd.</summary>
    [Test]
    public void Quads_ABiasedQuad_GrowsAndFadesByThem()
    {
        ImpactEffect effect = new();
        effect.Quads.Add(new ImpactQuad("m", Vector3.Zero, Vector3.UnitZ, (64f, 256f), (1f, 0f), 2f, 0f)
        {
            Lifetime = 1f, ScaleBias = 0.85f, AlphaBias = 0.25f, Color = new Vector3(0.5f, 0.6f, 0.7f), YawDelta = 90f,
        });
        Dictionary<string, List<DetailSpriteVertex>> into = [];

        ImpactDraw.Quads(effect, into);

        List<DetailSpriteVertex> drawn = into["m"];
        (drawn.Max(static corner => corner.X) - drawn.Min(static corner => corner.X)).ShouldBe(64f + (192f * 0.85f), 0.05f);
        (drawn[0].Red, drawn[0].Green, drawn[0].Blue).ShouldBe((0.5f, 0.6f, 0.7f));
        drawn[0].Alpha.ShouldBe(0.75f, 1e-3f);

        effect.Quads[0] = effect.Quads[0] with { YawDelta = 0f, Lifetime = 1f };
        Dictionary<string, List<DetailSpriteVertex>> still = [];
        ImpactDraw.Quads(effect, still);

        // A quarter turn puts its second corner where the unturned one has its first.
        Vector3.Distance(At(drawn[1]), At(still["m"][0])).ShouldBeLessThan(0.01f);
    }

    /// <summary>
    /// `CFXLine::Draw` (`fx_line.cpp:43-107`) half way: its end has moved, its half width is half way from 25 to 100, across the view, and its
    /// alpha is half, cut to a byte.
    /// </summary>
    [Test]
    public void Lines_AColumnHalfWay_StandsAcrossTheView()
    {
        ImpactEffect effect = new();
        effect.Lines.Add(new ImpactLine("m", Vector3.Zero, new Vector3(0f, 0f, 60f), new Vector3(0f, 0f, 700f), (25f, 100f), 1f, 0.4f) { Lifetime = 0.2f });
        Dictionary<string, List<DetailSpriteVertex>> into = [];

        ImpactDraw.Lines(effect, new Vector3(-500f, 0f, 0f), into);

        List<DetailSpriteVertex> drawn = into["m"];
        drawn.Max(static corner => corner.Z).ShouldBe(200f, 0.001f);
        (drawn.Min(static corner => corner.Y), drawn.Max(static corner => corner.Y)).ShouldBe((-62.5f, 62.5f));
        drawn.Select(static corner => corner.Alpha).Distinct().ShouldBe([127f / 255f]);

        effect.Finished.ShouldBeFalse();
        effect.AgeQuads(0.2f);
        effect.Finished.ShouldBeTrue();
    }

    /// <summary>
    /// The flash on its first tick, 0.015 s on (`c_te_explosion.cpp:180-203`, `glow_overlay.cpp:280-343`): 0.05 and 0.025 and 0.24 more each,
    /// by 70 straight ahead, 100 units out; its color by 0.85 and by what is seen of it, asked by the sprite's own shape.
    /// </summary>
    [Test]
    public void Build_AFlashStraightAhead_IsSeventyTimesItsSize()
    {
        GlowQuery asked = default;
        ParticleBatch drawn = Flash([Dry], 101, query =>
        {
            asked = query;
            return 0.5f;
        }).ShouldHaveSingleItem();

        (asked.Position, asked.ProxySize, asked.SizeInScreenspace).ShouldBe((new Vector3(10f, 20f, 30f), 2f, false));
        asked.ProxyAspect.ShouldBe(0.29f / 0.265f, 1e-4f);
        asked.Entity.ShouldBeLessThan(SunGlow.GlowKey(4096), "no sun's");
        drawn.Corners.Max(static corner => corner.Y - 20f).ShouldBe(0.29f * 70f, 0.01f);
        drawn.Corners.Max(static corner => corner.Z - 30f).ShouldBe(0.265f * 70f, 0.01f);

        // The upper corners have the picture's lower edge (`warp_overlay.cpp:71-93`).
        drawn.Corners.ShouldAllBe(static corner => (corner.V > 0.5f) == (corner.Z > 30f));

        GlowQuery first = asked;
        Flash([Dry], 104, query =>
        {
            asked = query;
            return 1f;
        }).Count.ShouldBe(1);
        asked.ShouldBe(first, "one query all along, or what is seen of it starts from nothing each time");

        // UnlitGeneric takes it for a gamma color (B995).
        drawn.Corners[0].Red.ShouldBe(MathF.Pow(0.425f, 2.2f), 1e-3f);
        drawn.Corners[0].Blue.ShouldBe(MathF.Pow(0.7f * 0.425f, 2.2f), 1e-3f);
    }

    /// <summary>
    /// `m_flLifetime` is the frames' own times, that of the frame it fired in among them (`c_te_explosion.cpp:182`): between two ticks it has faded by
    /// half a tick more, and one fired in a frame that began at 99.2 is that much older, asked by the shape it had when that frame was drawn.
    /// </summary>
    [TestCase(100d, 101d, 101.5, 1.5f, 1f)]
    [TestCase(99.2, 101.4, 101.4, 2.2f, 2.2f)]
    [TestCase(99.2, 101.4, 102.4, 3.2f, 2.2f)]
    public void Build_AFlashBetweenTicks_IsAsOldAsItsFrames(double from, double fired, double drawn, float ticks, float asked)
    {
        GlowQuery query = default;
        DetailSpriteVertex corner = Flash([Dry with { Frame = (from, fired) }], drawn, one =>
        {
            query = one;
            return 1f;
        }).ShouldHaveSingleItem().Corners[0];

        corner.Red.ShouldBe(MathF.Pow(1f - (ticks * 0.15f), 2.2f), 1e-3f);
        query.ProxyAspect.ShouldBe((0.05f + (0.24f * asked)) / (0.025f + (0.24f * asked)), 1e-4f);
    }

    /// <summary>
    /// `Probe` (`fx_explosion.cpp:759-779`) from 50 before a wall, a hundred each way: a solid wall and a static prop push the blast off, a window, a
    /// grate and a player let it go straight up, as a mask with no `CONTENTS_MONSTER` passes a player (`util_shared.cpp:252-256`).
    /// </summary>
    [TestCase("solid", -1f, 0f)]
    [TestCase("prop", -1f, 0f)]
    [TestCase("window", 0f, 1f)]
    [TestCase("grate", 0f, 1f)]
    [TestCase("player", 0f, 1f)]
    public void Receive_ABlastBesideSomething_GoesAwayFromWhatIsSolid(string beside, float x, float z)
    {
        MapLevel open = new(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));
        MapLevel level = beside switch
        {
            "solid" => Walled(0x1),
            "window" => Walled(0x2),
            "grate" => Walled(0x8),
            "prop" => open with
            {
                StaticProps = StaticPropCollision.From(
                    [new BspStaticProp("models/box.mdl", 239f, 0f, 0f, 0f, 0f, 0f, 1f, Solid: 6)], static _ => StaticPropCollisionConformanceTests.Collide(), static _ => 7),
            },
            _ => open,
        };
        ShotWorld world = new(level, new HitscanTracers(static _ => null), []);
        SyntheticEffects.Effect blast = new(100, SceneBlast.EventClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_vecOrigin[0]"] = PropertyValue.FromFloat(150f), ["m_nMagnitude"] = PropertyValue.FromInt(100),
        });

        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo(
                [new(2, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(beside == "player" ? 220f : 5000f, 0f, -40f, 2))], [], [], [], blast),
            list: () => new ClientEntityList(static _ => false) { TempEntities = new ClientShots(() => world, static () => DemoAppearance.None) });

        (float X, float Y, float Z) away = host.Effects.Blasts.All.ShouldHaveSingleItem().Away.ShouldNotBeNull();
        Vector3.Distance(new Vector3(away.X, away.Y, away.Z), new Vector3(x, 0f, z)).ShouldBeLessThan(1e-4f);

        MapLevel Walled(int contents) => open with { Leaves = SniperDotsConformanceTests.Wall(contents) };
    }

    /// <summary>What it is made of flies the way it was found to go.</summary>
    [Test]
    public void Create_ABlastTurned_FliesThatWay() =>
        Of(BlastEffects.Create(Dry with { Away = (-1f, 0f, 0f) }, Open, White, Middle), ImpactEmitterKind.Fire, "effects/fire_cloud2")[0].Velocity.X.ShouldBe(-2352f, 0.1f);

    /// <summary>It is gone from a tenth of a second on, 40 degrees off the view, with no fireball, under water, and before it.</summary>
    [TestCase(106, 0f, BlastLimits.None, false, 1)]
    [TestCase(107, 0f, BlastLimits.None, false, 0)]
    [TestCase(99, 0f, BlastLimits.None, false, 0)]
    [TestCase(101, 39f, BlastLimits.None, false, 1)]
    [TestCase(101, 41f, BlastLimits.None, false, 0)]
    [TestCase(101, 0f, BlastLimits.NoFireball, false, 0)]
    [TestCase(101, 0f, BlastLimits.None, true, 0)]
    public void Build_AFlash_IsShortAndNearTheMiddle(int tick, float off, BlastLimits flags, bool wet, int drawn)
    {
        SceneBlast blast = Dry with { Flags = flags, Water = wet ? ((10f, 20f, 40f), 10f) : null };

        Flash([blast], tick, static _ => 1f, off).Count.ShouldBe(drawn);
    }

    private static IReadOnlyList<ParticleBatch> Flash(IReadOnlyList<SceneBlast> blasts, double drawn, Func<GlowQuery, float> visible, float off = 0f)
    {
        (float sin, float cos) = MathF.SinCos(float.DegreesToRadians(off));

        return new BlastFlashes().Build(blasts, drawn, 0.015f, new Vector3(-490f, 20f, 30f), new Vector3(cos, sin, 0f), Overlay(), visible);
    }

    private static EngineSprite Overlay() => EngineSprite.Init(
        new MapTexture(4, 4, 4, 4, TextureImage.Rgba(new byte[64]), IsTransparent: false), [], SpriteBlend.Additive, SpriteOrientation.ParallelUpright, null,
        (1f, 1f, 1f, 1f), ignoresVertexColors: false, shader: "UnlitGeneric", vertexColour: true);

    private static List<ImpactParticle> Of(ImpactEffect effect, ImpactEmitterKind kind, string material) =>
        [.. effect.Emitters.Where(emitter => emitter.Kind == kind).SelectMany(static emitter => emitter.Particles).Where(particle => particle.Material == material)];

    private static List<DetailSpriteVertex> Drawn(ImpactEmitter emitter)
    {
        List<DetailSpriteVertex> into = [];
        ImpactDraw.BuildEmitter(emitter, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, _ => into);
        return into;
    }

    private static Vector3 At(DetailSpriteVertex corner) => new(corner.X, corner.Y, corner.Z);
}
