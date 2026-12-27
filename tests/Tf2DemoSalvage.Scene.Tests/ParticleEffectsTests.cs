using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// An effect that follows a projectile, as it is drawn (B373, B1025).
/// </summary>
[TestFixture]
public sealed class ParticleEffectsTests
{
    private const float Interval = 1f / 66f;

    /// <remarks>
    /// **A system whose renderer this project does not implement draws NOTHING, rather than being drawn as the
    /// one it does** (B415). `render_animated_sprites` is the only one implemented; `Gather` used to hand a null
    /// renderer to `ParticleSprites.Build`, which does not skip the system — it draws it with whole-texture UVs,
    /// no sheet and a default animation rate.
    ///
    /// **Seen before it was reasoned about.** An explosion at `cp_process_f12` tick 21880 drew as fifteen hard
    /// orange quads on a wall; five of `ExplosionCore_Wall`'s eight children declare `render_sprite_trail`, and
    /// those five were the quads. A `render_sprite_trail` particle is stretched along its velocity by the engine,
    /// so drawing it as a billboard is not an approximation of it — it is a different shape entirely.
    ///
    /// **The particles still EXIST and still simulate**; only the draw is withheld. That is what makes this
    /// recoverable by implementing the renderer rather than by re-plumbing anything.
    /// </remarks>
    [Test]
    public void Build_ASystemWithAnUnimplementedRenderer_DrawsNothing()
    {
        // `render_rope`, because `render_sprite_trail` — which this test first used — is implemented now.
        ParticleSystem unsupported = Trail() with
        {
            Renderers =
            [
                new ParticleFunction(
                    "render_rope", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
        };

        ParticleEffects effects = Flown(unsupported, 0f, 100f);

        effects.BurstParticles(1).ShouldNotBeNull().Count.ShouldBeGreaterThan(0, "the effect runs and its particles are simulated");
        Corners(effects).ShouldBeEmpty("but nothing this project cannot draw correctly is drawn");
    }

    /// <remarks>
    /// **Every renderer a system declares runs**, which is what the engine does with the definition's renderer list.
    /// `Explosion_FlyingEmbers` declares a sprite trail AND an animated sprite, so an ember is a streak with a glowing
    /// head; a `Gather` that stopped at the first match drew half of it. Two renderers over the same particles must
    /// therefore give twice the corners of one.
    /// </remarks>
    [Test]
    public void Build_ASystemWithTwoRenderers_DrawsBoth()
    {
        ParticleSystem twice = Trail() with
        {
            Renderers =
            [
                new ParticleFunction(
                    "render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
                new ParticleFunction(
                    "render_animated_sprites", "again", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
        };

        int single = Corners(Flown(Trail(), 0f, 100f)).Count;

        single.ShouldBeGreaterThan(0);
        Corners(Flown(twice, 0f, 100f)).Count.ShouldBe(single * 2);
    }

    /// <summary>
    /// A system drawn on `UnlitGeneric` is lit with its color as light (`vertexlit_and_unlit_generic_vs20.fxc:238`, B1030), once, whichever
    /// renderer built its corners and beside a second one; on another shader this step leaves the color to that shader.
    /// </summary>
    [TestCase("render_animated_sprites")]
    [TestCase("render_sprite_trail")]
    [TestCase("render_rope")]
    [TestCase("render_animated_sprites", "render_sprite_trail")]
    public void Build_ASystemOnUnlitGeneric_IsLitWithItsColorAsLight(params string[] renderers)
    {
        ParticleEffects effects = Flown(
            Trail() with { Renderers = [.. renderers.Select(static name => new ParticleFunction(name, "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)))] },
            0f, 100f, 200f, 300f);
        ParticleStore particles = effects.BurstParticles(1).ShouldNotBeNull();
        for (int index = 0; index < particles.Count; index++)
        {
            particles.Colour(index, new Vector3(102f));
        }

        List<DetailSpriteVertex> unlit = Corners(effects, (Color: true, Alpha: true));

        unlit.Count.ShouldBeGreaterThan(0);
        unlit.ShouldAllBe(static corner => MathF.Abs(corner.Red - MathF.Pow(0.4f, 2.2f)) < 1e-4f && MathF.Abs(corner.Blue - corner.Red) < 1e-6f);
        Corners(effects).ShouldAllBe(static corner => MathF.Abs(corner.Red - 0.4f) < 1e-4f, "the control");
    }

    /// <summary>
    /// The quads the renderer is handed, for a rocket that moved 66 units in a tick at two puffs a tick (B470): the
    /// emitter dates them half a step and a whole step into the tick, and each is placed where the rocket was then — 33
    /// and 66 — where every puff of a step used to sit on the rocket's newest position. Made on tick 1, which simulates
    /// nothing (B557 row 6), it lays its first two at 0 on tick 2.
    /// </summary>
    [Test]
    public void Build_AProjectileMovingBetweenTicks_DrawsEachTicksPuffsAlongItsPath()
    {
        float[] centres = Centres(Flown(Trail(perSecond: 132d), 0f, 0f, 66f));

        centres.Length.ShouldBe(4);
        centres[0].ShouldBe(0f, 1e-3f);
        centres[1].ShouldBe(0f, 1e-3f);
        centres[2].ShouldBe(33f, 1e-3f);
        centres[3].ShouldBe(66f, 1e-3f);
    }

    /// <summary>
    /// Met by a seek, a trail lies along the path flown, bends included (B375, B1025): out to 300 and back to 0 over sixty ticks, where a
    /// line from the start to now would put every puff at 0.
    /// </summary>
    [Test]
    public void Build_AProjectileMetBySeek_DrawsItsTrailAlongThePathItFlew()
    {
        ParticleEffects effects = new();
        ParticleBurst burst = new(1, Trail(), At(0f), 1)
        {
            History = static tick => (At(tick <= 31 ? (tick - 1) * 10f : (61 - tick) * 10f), null),
        };

        effects.Bursts([burst], Interval, null, 61, seeked: true);

        float[] centres = Centres(effects);

        centres.Length.ShouldBeInRange(59, 61);
        centres[^1].ShouldBeInRange(280f, 300f);
        centres[0].ShouldBeInRange(0f, 10f);
    }

    /// <summary>An effect that follows a projectile, made on tick 1 and played on through these places a tick each.</summary>
    private static ParticleEffects Flown(ParticleSystem system, params float[] places)
    {
        ParticleEffects effects = new();

        effects.Bursts([], Interval, null, 0);

        for (int tick = 1; tick <= places.Length; tick++)
        {
            effects.Bursts([new ParticleBurst(1, system, At(places[tick - 1]), 1)], Interval, null, tick);
        }

        return effects;
    }

    /// <summary>Where each particle drawn is, along x, in order.</summary>
    private static float[] Centres(ParticleEffects effects) =>
        [.. Corners(effects).Chunk(ParticleSprites.CornersPerParticle).Select(static quad => quad.Average(static corner => corner.X)).Order()];

    /// <summary>Every corner the effects build this frame, across every material.</summary>
    /// <remarks>
    /// **The test system's material resolves to one entry with no sheet and no sequences**, which is
    /// what a particle drawn from a non-sheet texture takes: the whole image. These tests are about
    /// where quads ARE, not what is on them.
    /// </remarks>
    private static List<DetailSpriteVertex> Corners(ParticleEffects effects, (bool Color, bool Alpha)? unlit = null)
    {
        List<DetailSpriteVertex> corners = [];

        // **The eye stands well back.** It sat at the origin, where these effects are born, and a card whose radius is
        // more than twenty times its distance from the eye is not drawn (`spritecard_vsxx.fxc:207`, B529).
        foreach (ParticleBatch batch in effects.Build(new Vector3(0f, -1000f, 0f), Vector3.UnitX, Vector3.UnitZ, Materials(unlit)))
        {
            corners.AddRange(batch.Corners);
        }

        return corners;
    }

    /// <summary>The one material the test system names.</summary>
    private static Dictionary<string, ParticleMaterial> Materials((bool Color, bool Alpha)? unlit = null) =>
        new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Trail())] =
                new ParticleMaterial(null, [], SpriteBlend.Translucent) { Unlit = unlit },
        };

    /// <summary>A projectile somewhere along the x axis, facing along it.</summary>
    private static ParticleControlPoint At(float x) =>
        new(new Vector3(x, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>A system emitting steadily, with a one-second life.</summary>
    private static ParticleSystem Trail(double perSecond = 66d)
    {
        Dictionary<string, DmxValue> none = new(StringComparer.Ordinal);

        return new ParticleSystem(
            "rockettrail",
            [
                new ParticleFunction("emit_continuously", "emit",
                    new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["emission_rate"] = new DmxValue(DmxAttributeType.Real, perSecond),
                    }),
            ],
            [
                new ParticleFunction("Lifetime Random", "life",
                    new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["lifetime_min"] = new DmxValue(DmxAttributeType.Real, 1d),
                        ["lifetime_max"] = new DmxValue(DmxAttributeType.Real, 1d),
                    }),
            ],

            // The real `rockettrail`'s killer: only an operator ends a particle (B557 row 3).
            [new ParticleFunction("Lifespan Decay", "decay", none)],

            // **A renderer, because every system that draws declares one and the real `rockettrail` declares
            // this one.** The fixture had none and relied on `Gather` drawing a system with no renderer as if it
            // had this — which is the divergence B415 removed: five of `ExplosionCore_Wall`'s children declare
            // `render_sprite_trail` and were coming out as opaque squares. A system this project cannot draw now
            // draws nothing, so a fixture that declares nothing draws nothing too, correctly.
            [
                new ParticleFunction(
                    "render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
            [],
            none);
    }
}
