using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The effects a scene runs, one per live projectile (B373).
/// </summary>
[TestFixture]
public sealed class ParticleEffectsTests
{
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
        ParticleEffects effects = new();

        // `render_rope`, because `render_sprite_trail` — which this test first used — is implemented now.
        ParticleSystem unsupported = Trail() with
        {
            Renderers =
            [
                new ParticleFunction(
                    "render_rope", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
        };

        effects.Update([Rocket(0f)], unsupported, 1f / 66f, null, 1);
        effects.Update([Rocket(100f)], unsupported, 1f / 66f, null, 2);

        effects.Count.ShouldBe(1, "the effect runs and its particles are simulated");
        Corners(effects).ShouldBeEmpty("but nothing this project cannot draw correctly is drawn");
    }

    /// <remarks>
    /// **A seek back drops every trail, as the bursts already do** (B420). A trail whose rocket is gone only fades by
    /// the ticks played forward, and a backward seek plays none, so after playback and a seek back every trail left
    /// running stayed for good and was gathered on every paused frame — ~10x the frame. TF2 has nothing to keep: its
    /// backward seek reloads the demo.
    /// </remarks>
    [Test]
    public void Update_ABackwardSeekWithTheRocketGone_DropsItsTrail()
    {
        ParticleEffects effects = new();

        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 100);
        effects.Update([Rocket(100f)], Trail(), 1f / 66f, null, 101);
        effects.Count.ShouldBe(1, "the control: the trail runs while its rocket flies");

        effects.Update([], Trail(), 1f / 66f, null, 50);

        effects.Count.ShouldBe(0);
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
        ParticleEffects one = new();
        ParticleEffects both = new();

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

        one.Update([Rocket(0f)], Trail(), 1f / 66f, null, 1);
        one.Update([Rocket(100f)], Trail(), 1f / 66f, null, 2);

        both.Update([Rocket(0f)], twice, 1f / 66f, null, 1);
        both.Update([Rocket(100f)], twice, 1f / 66f, null, 2);

        int single = Corners(one).Count;

        single.ShouldBeGreaterThan(0);
        Corners(both).Count.ShouldBe(single * 2);
    }

    /// <remarks>
    /// The control: the same fixture with the renderer this project DOES implement draws. Without it, the test
    /// above would pass on a `Build` that drew nothing at all.
    /// </remarks>
    [Test]
    public void Build_ASystemWithTheImplementedRenderer_Draws()
    {
        ParticleEffects effects = new();

        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 1);
        effects.Update([Rocket(100f)], Trail(), 1f / 66f, null, 2);

        Corners(effects).ShouldNotBeEmpty();
    }

    [Test]
    public void Update_AProjectile_GetsOneEffectThatFollowsIt()
    {
        // A trail is attached to the rocket - PATTACH_POINT_FOLLOW - so it moves with it rather
        // than staying where the rocket was when it spawned.
        ParticleEffects effects = new();

        // **The tick has to MOVE**, because the simulation advances on demo time rather than on
        // calls: a viewer parked on one tick advances nothing, which is what a paused engine does
        // (B375). Passing the same tick twice here would step the trail not at all.
        // The creation frame simulates nothing (B557 row 6), so the trail is laid by the two frames after it.
        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 1);
        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 2);
        effects.Update([Rocket(100f)], Trail(), 1f / 66f, null, 3);

        effects.Count.ShouldBe(1);

        List<DetailSpriteVertex> corners = Corners(effects);

        // Particles were laid at both ends of the flight, so the trail spans them.
        float leftmost = float.MaxValue;
        float rightmost = float.MinValue;

        foreach (DetailSpriteVertex corner in corners)
        {
            leftmost = MathF.Min(leftmost, corner.X);
            rightmost = MathF.Max(rightmost, corner.X);
        }

        (rightmost - leftmost).ShouldBeGreaterThan(50f);
    }

    [Test]
    public void Update_ARocketThatIsGone_KeepsItsTrailAndStopsEmitting()
    {
        // **A rocket explodes and its trail hangs in the air.** Removing the effect with the entity
        // would cut the trail off at the blast, which is the opposite of what an explosion looks
        // like - so the effect outlives the entity and fades on the particles' own schedule.
        //
        // **And it must stop EMITTING**, which is the bug this test exists for: stepping a dead
        // effect as though it were alive kept emitting at the trail's own position and grew it for
        // ever.
        ParticleEffects effects = new();

        for (int tick = 1; tick <= 5; tick++)
        {
            effects.Update([Rocket(tick * 10f)], Trail(), 1f / 66f, null, tick);
        }

        int laid = Count(effects);

        laid.ShouldBeGreaterThan(0);

        // The rocket is gone. One step later the trail is still there and no bigger.
        effects.Update([], Trail(), 1f / 66f, null, 6);

        effects.Count.ShouldBe(1);
        Count(effects).ShouldBeLessThanOrEqualTo(laid);
    }

    /// <remarks>
    /// **A new rocket in the index with no frame between is a new entity with its own effect** (B727): the old rocket's
    /// trail is not continued onto it. Made on its first frame, the new effect simulates nothing (B557 row 6), so it holds
    /// no particle; the control, the same rocket flying on, keeps what it laid.
    /// </remarks>
    [Test]
    public void Update_ANewRocketInTheIndexTheNextTick_StartsItsOwnEmptyTrail()
    {
        ParticleEffects effects = new();
        ParticleEffects control = new();

        for (int tick = 1; tick <= 5; tick++)
        {
            effects.Update([Rocket(tick * 10f)], Trail(), 1f / 66f, null, tick);
            control.Update([Rocket(tick * 10f)], Trail(), 1f / 66f, null, tick);
        }

        effects.Update([Rocket(1000f)], Trail(), 1f / 66f, null, 6, serials: [1]);
        control.Update([Rocket(60f)], Trail(), 1f / 66f, null, 6);

        effects.Count.ShouldBe(1);
        Count(effects).ShouldBe(0);
        Count(control).ShouldBeGreaterThan(0, "the control: the same rocket keeps its trail");
    }

    [Test]
    public void Update_ARocketGoneLongEnough_ForgetsTheEffectEntirely()
    {
        // The trail fades and then the effect is dropped, so a demo full of rockets does not
        // accumulate empty effects for the whole recording.
        ParticleEffects effects = new();

        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 1);
        effects.Count.ShouldBe(1);

        // Well past the one-second lifetime the fixture declares.
        for (int tick = 2; tick < 102; tick++)
        {
            effects.Update([], Trail(), 1f / 66f, null, tick);
        }

        effects.Count.ShouldBe(0);
    }

    [Test]
    public void Update_WithNoDefinition_DoesNothingRatherThanThrowing()
    {
        // The definition is null when the `.pcf` could not be read - no TF2 install, which is every
        // CI run. That must cost the trail and nothing else.
        ParticleEffects effects = new();

        effects.Update([Rocket(0f)],null, 1f / 66f);

        effects.Count.ShouldBe(0);
    }

    [Test]
    public void Update_TheSameTickTwice_AdvancesNothing()
    {
        // **A paused demo advances no particles, and the engine is the same.** This used to step
        // once per CALL, so a viewer parked on one tick at 294 fps advanced the trail three hundred
        // times a second with the emitter frozen — every particle born at one point, which is the
        // dense puff the comparison against real TF2 showed (B375).
        ParticleEffects effects = new();

        // Made on tick 1, which simulates nothing (B557 row 6); tick 2 lays the first.
        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 1);
        effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 2);

        int laid = Count(effects);

        laid.ShouldBeGreaterThan(0);

        // Twenty more calls on the SAME tick, as a still frame makes.
        for (int again = 0; again < 20; again++)
        {
            effects.Update([Rocket(0f)], Trail(), 1f / 66f, null, 2);
        }

        Count(effects).ShouldBe(laid);
    }

    /// <remarks>
    /// **A viewer pause mid-tick is no seek** (B880 review 16, item 2): paused, the moment drawn is the whole tick
    /// (`IsPaused` includes `demo_pause`, engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800a47c0</c>), a step back from
    /// 5.4 to 5 — but the frame's `Simulate( frametime )` runs on 0, so the trail is kept as it stood. The control: the same
    /// step back on a frame that runs is a seek, which drops the trail (B420) and remakes it empty. **And a paused scrub back
    /// of a tick or more is a seek too, flagged or not** (B880 review 18, item 4): back to 3, the trail is dropped.
    /// </remarks>
    [TestCase(false, 5d, true)]
    [TestCase(true, 5d, false)]
    [TestCase(false, 3d, false)]
    public void Update_AStepBackToTheWholeTick_KeepsTheTrailOnlyOnAFrameThatDoesNotRun(bool running, double stood, bool kept)
    {
        ParticleEffects effects = new();

        for (int tick = 1; tick <= 5; tick++)
        {
            effects.Update([Rocket(tick * 10f)], Trail(), 1f / 66f, null, tick, shown: tick + 0.4);
        }

        int laid = Count(effects);
        laid.ShouldBeGreaterThan(0, "the control: the trail was laid");

        effects.Update([Rocket(50f)], Trail(), 1f / 66f, null, (int)stood, shown: stood, frameRuns: running);

        (Count(effects) == laid).ShouldBe(kept);
    }

    [Test]
    public void Update_AProjectileMetMidFlight_ReplaysItsTrailAlongThePath()
    {
        // **A seek gives an effect no history, and TF2 gets one by restarting and fast-forwarding.**
        // Met at x=500 having started at x=0 sixty ticks ago, the trail must span that path rather
        // than sit at the rocket — which is the whole difference the golden comparison showed.
        ParticleEffects effects = new();

        effects.Update(
            [(7, At(500f), At(0f), 60)], Trail(), 1f / 66f, null, 1);

        List<DetailSpriteVertex> corners = Corners(effects);

        corners.ShouldNotBeEmpty();

        float leftmost = float.MaxValue;
        float rightmost = float.MinValue;

        foreach (DetailSpriteVertex corner in corners)
        {
            leftmost = MathF.Min(leftmost, corner.X);
            rightmost = MathF.Max(rightmost, corner.X);
        }

        // The path is 500 units; particles live one second and 60 ticks is under that, so the
        // trail should cover most of it. A puff at the rocket spans a couple of units.
        (rightmost - leftmost).ShouldBeGreaterThan(300f);
    }

    [Test]
    public void Update_AProjectileWithNoHistory_StartsEmptyRatherThanGuessing()
    {
        // **The control for the replay**: without a start and an age there is nothing to replay
        // from, so the trail begins at the rocket and fills in as the demo plays. That is what
        // ordinary playback does, and it is why the test above is about the HISTORY rather than
        // about a trail existing at all.
        ParticleEffects effects = new();

        effects.Update([Rocket(500f)], Trail(), 1f / 66f, null, 1);

        foreach (DetailSpriteVertex corner in Corners(effects))
        {
            corner.X.ShouldBeInRange(495f, 505f);
        }
    }

    /// <remarks>
    /// **The quads the renderer is handed, for a rocket that moved 66 units in a tick at two puffs a tick** (B470): the
    /// emitter dates them half a step and a whole step into the tick, and each is placed where the rocket was then — 33
    /// and 66 — where every puff of a step used to sit on the rocket's newest position. The first tick has no earlier
    /// position, so both of its puffs are at 0.
    /// </remarks>
    [Test]
    public void Update_ARocketMovingBetweenTicks_DrawsEachTicksPuffsAlongItsPath()
    {
        ParticleEffects effects = new();

        // Made on tick 1, which simulates nothing (B557 row 6); its first tick of puffs is tick 2's.
        effects.Update([Rocket(0f)], Trail(perSecond: 132d), 1f / 66f, null, 1);
        effects.Update([Rocket(0f)], Trail(perSecond: 132d), 1f / 66f, null, 2);
        effects.Update([Rocket(66f)], Trail(perSecond: 132d), 1f / 66f, null, 3);

        List<DetailSpriteVertex> corners = Corners(effects);
        List<float> centres = [];

        for (int first = 0; first < corners.Count; first += ParticleSprites.CornersPerParticle)
        {
            float sum = 0f;

            for (int corner = first; corner < first + ParticleSprites.CornersPerParticle; corner++)
            {
                sum += corners[corner].X;
            }

            centres.Add(sum / ParticleSprites.CornersPerParticle);
        }

        centres.Sort();
        centres.Count.ShouldBe(4);
        centres[0].ShouldBe(0f, 1e-3f);
        centres[1].ShouldBe(0f, 1e-3f);
        centres[2].ShouldBe(33f, 1e-3f);
        centres[3].ShouldBe(66f, 1e-3f);
    }

    /// <summary>How many particles all the running effects hold.</summary>
    private static int Count(ParticleEffects effects)
    {
        List<DetailSpriteVertex> corners = Corners(effects);

        return corners.Count / ParticleSprites.CornersPerParticle;
    }

    /// <summary>A system emitting steadily, with a one-second life.</summary>
    /// <summary>Every corner the effects build this frame, across every material.</summary>
    /// <remarks>
    /// **The test system's material resolves to one entry with no sheet and no sequences**, which is
    /// what a particle drawn from a non-sheet texture takes: the whole image. These tests are about
    /// where quads ARE, not what is on them.
    /// </remarks>
    private static List<DetailSpriteVertex> Corners(ParticleEffects effects)
    {
        List<DetailSpriteVertex> corners = [];

        // **The eye stands well back.** It sat at the origin, where these effects are born, and a card whose radius is
        // more than twenty times its distance from the eye is not drawn (`spritecard_vsxx.fxc:207`, B529).
        foreach (ParticleBatch batch in effects.Build(new Vector3(0f, -1000f, 0f), Vector3.UnitX, Vector3.UnitZ, Materials()))
        {
            corners.AddRange(batch.Corners);
        }

        return corners;
    }

    /// <summary>The one material the test system names.</summary>
    private static Dictionary<string, ParticleMaterial> Materials() =>
        new(System.StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Trail())] =
                new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };

    /// <summary>A rocket somewhere along the x axis, facing along it.</summary>
    /// <remarks>
    /// **Oriented rather than <c>Unoriented</c>**, because these tests are about a trail FOLLOWING
    /// a rocket and a control point with no facing is a different subject.
    /// </remarks>
    private static ParticleControlPoint At(float x) =>
        new(new Vector3(x, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>One rocket at a place, with NO recorded history behind it.</summary>
    /// <remarks>
    /// **A null start is the case these tests are about**: they follow a trail forward from the
    /// moment it appears, which is what playback does. Replaying a history on first sight is a
    /// different behaviour with its own test (B375).
    /// </remarks>
    private static (int, ParticleControlPoint, ParticleControlPoint?, int) Rocket(float x) =>
        (7, At(x), null, 0);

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
