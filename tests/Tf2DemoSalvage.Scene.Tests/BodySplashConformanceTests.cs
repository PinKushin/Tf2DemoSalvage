using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A corpse's splash as it falls into water: `FluidStartTouch`, `PhysicsSplash` (`game/client/physics.cpp:765-950`) and what those draw (`fx_water.cpp`; B1074).</summary>
/// <remarks>The body is a box of 3.94 inches half a side.</remarks>
public sealed class BodySplashConformanceTests
{
    private const float Side = 0.1f / 0.0254f;

    /// <summary>
    /// `DeltaTimeSinceLastFluid`: the first touch splashes, none for half a second after it, and then each that comes in, since a later one leaves the
    /// time as it was; two seconds after the first it is forgotten, and the next is a first again.
    /// </summary>
    [Test]
    public void Touch_BodyAfterBodyOfOneCorpse_SplashesFirstAndThenHalfASecondOn()
    {
        BodySplashes splashes = new();
        CorpseBody corpse = Corpse();
        List<int> made = [];

        foreach (float at in new[] { 10f, 10f, 10.4f, 10.6f, 10.7f, 12.1f, 12.2f })
        {
            splashes.Begin(at);
            splashes.Touch(corpse, Touch(corpse, 200f), 0, at, null);
            made.Add(splashes.Now);
        }

        made.ShouldBe([1, 0, 0, 1, 1, 1, 0]);
        splashes.All.Count.ShouldBe(4);
    }

    /// <summary>Slower than 25 it does not splash, a piece of the dead never, and another corpse has a time of its own.</summary>
    [Test]
    public void Touch_TooSlowOrAPiece_DoesNotSplash()
    {
        BodySplashes splashes = new();
        CorpseBody slow = Corpse();
        CorpseBody piece = Corpse();
        piece.Gib = true;
        CorpseBody other = Corpse();

        splashes.Begin(1f);
        splashes.Touch(slow, Touch(slow, 24.9f), 0, 1f, null);
        splashes.Touch(piece, Touch(piece, 500f), 0, 1f, null);
        splashes.All.ShouldBeEmpty();

        splashes.Touch(other, Touch(other, 25f), 0, 1f, null);
        splashes.All.Count.ShouldBe(1);

        // Too slow, but it was in the water: its next is held to the half second.
        splashes.Touch(slow, Touch(slow, 500f), 0, 1.2f, null);
        splashes.All.Count.ShouldBe(1);
    }

    /// <summary>The box is the limb's own hull at the corpse's root, unturned, laid on the surface; slime is asked two inches under it.</summary>
    [Test]
    public void Touch_ALimb_LaysItsHullOnTheSurfaceAtTheCorpsesRoot()
    {
        BodySplashes splashes = new();
        CorpseBody corpse = Corpse();
        corpse.Stood = new Vector3(100f, -50f, 30f);
        List<(float X, float Y, float Z)> asked = [];

        splashes.Touch(corpse, Touch(corpse, 200f), 77, 1f, (x, y, z) =>
        {
            asked.Add((x, y, z));
            return 0x10;
        });

        BodySplash splash = splashes.All.ShouldHaveSingleItem();
        splash.Tick.ShouldBe(77);
        splash.Speed.ShouldBe(200f, 1e-3f);
        splash.Slime.ShouldBeTrue();
        Near(splash.Center, new Vector3(100f, -50f, -180f));
        Near(splash.Along, new Vector3(Side, 0f, 0f));
        Near(splash.Across, new Vector3(0f, Side, 0f));
        Near(splash.Corner(2), new Vector3(100f + Side, -50f + Side, -180f));
        asked.ShouldHaveSingleItem().Z.ShouldBe(-182f, 1e-3f);
    }

    /// <summary>A ragdoll let fall into a map's water tells of each of its bodies as it comes in, at the speed it has there.</summary>
    [Test]
    public void Simulate_ARagdollIntoWater_TellsOfEachOfItsBodiesOnce()
    {
        const float Surface = 2.5f / 0.0254f;
        VphysicsSurfaceProps surfaces = new(
            [.. new[] { ("default", 1250f), ("flesh", 1250f), ("water", 2000f) }.Select(static of =>
                new VphysicsSurface(of.Item1, new SurfacePhysicsParams(0.8f, 0.25f, of.Item2, 0f, 0f), hasSecondFriction: false))]);
        IvpRagdollWorld world = LoosePropFixture.World(surfaces).Environment(SyntheticInterval);
        world.HasWater.ShouldBeFalse("the control");
        world.AddMap([Water(Surface)], new Dictionary<int, Vector3>());
        world.HasWater.ShouldBeTrue();
        (RagdollBody shape, (Vector3, Quaternion)[] start) = LoosePropFixture.JointedAt(new Vector3(0f, 0f, Surface + 60f));
        IvpRagdoll fallen = IvpRagdoll.Create(world, shape, start);
        List<PhysicsFluidTouch> touches = [];

        for (int tick = 0; tick < 60; tick++)
        {
            world.Simulate(SyntheticInterval);
            touches.AddRange(world.TakeFluidTouches());
        }

        touches.Select(static touch => touch.Element).Order().ShouldBe(Enumerable.Range(0, shape.Elements.Count));
        touches.ShouldAllBe(touch => ReferenceEquals(touch.Ragdoll, fallen) && touch.Normal == Vector3.UnitZ && MathF.Abs(touch.Distance - Surface) < 0.01f);

        // Some 60 inches at 800 a second a second: 310, less what its joints and the first limb's water take.
        touches[0].Velocity.Z.ShouldBeInRange(-330f, -200f);
        world.TakeFluidTouches().ShouldBeEmpty("each is told of once");
    }

    /// <summary>`FX_GetSplashLighting`: a quarter of the light's tint in white; four times as bright, between a quarter and one.</summary>
    [Test]
    public void SplashLight_OfALight_IsMostlyWhiteAndNeverDark()
    {
        (Vector3 color, float luminosity) = ImpactEffects.SplashLight(new Vector3(0.2f, 0.1f, 0f));
        Near(color, new Vector3(1f, 0.875f, 0.75f));
        luminosity.ShouldBe(4f * ((0.2f * 0.3f) + (0.1f * 0.59f)), 1e-5f);

        ImpactEffects.SplashLight(Vector3.Zero).ShouldBe((new Vector3(0.75f), 0.25f));
        ImpactEffects.SplashLight(Vector3.One).Luminosity.ShouldBe(1f);
    }

    /// <summary>Over 150 inches a second: five splashes in the middle, each of sixteen drops, eight gouts and a ring on the water.</summary>
    [Test]
    public void BodySplash_AHardOne_IsFiveSplashesInTheMiddle()
    {
        ImpactEffect effect = ImpactEffects.BodySplash(Splash(151f), static _ => Vector3.One, Still, Middle).ShouldNotBeNull();

        effect.Emitters.Select(static emitter => (emitter.Kind, emitter.Particles.Count)).ShouldBe(
            Enumerable.Repeat(new[] { (ImpactEmitterKind.Trail, 16), (ImpactEmitterKind.Splash, 8) }, 5).SelectMany(static one => one));
        effect.Quads.Count.ShouldBe(5);
        effect.Emitters.SelectMany(static emitter => emitter.Particles).ShouldAllBe(particle => particle.Position == Splash(151f).Center);

        // The first of 9, as the middle of 8 to 10, so 9/8; the others of 5.
        effect.Quads[0].Scale.ShouldBe((16f * 1.125f, 128f * 1.125f));
        effect.Quads[1].Scale.ShouldBe((16f * 0.625f, 128f * 0.625f));

        // The first gout is straight up at 50 · 9/8 · 8, half as big as the last and an eighth as seen.
        IList<ImpactParticle> gouts = effect.Emitters[1].Particles;
        Near(gouts[0].Velocity, new Vector3(0f, 0f, 450f));
        (gouts[0].StartSize, gouts[7].StartSize).ShouldBe(((byte)13, (byte)27));
        (gouts[0].StartAlpha, gouts[7].StartAlpha).ShouldBe(((byte)32, (byte)255));
        effect.Emitters[1].ClipHeight.ShouldBe(-180f);
    }

    /// <summary>Slower: only rings, one in the middle and one at each corner of its box, each for as long as it is bright there.</summary>
    [Test]
    public void BodySplash_ASoftOne_IsRingsAtItsCorners()
    {
        ImpactEffect effect = ImpactEffects.BodySplash(Splash(150f), static _ => new Vector3(0.1f), Still, Middle).ShouldNotBeNull();

        effect.Emitters.ShouldBeEmpty();
        effect.Quads.Count.ShouldBe(5);
        effect.Quads[0].DieTime.ShouldBe(1.5f);
        effect.Quads[0].Alpha.Start.ShouldBe(0.4f, 1e-5f);
        Near(effect.Quads[0].Origin, new Vector3(100f, -50f, -179.5f));

        for (int corner = 0; corner < 4; corner++)
        {
            ImpactQuad ring = effect.Quads[corner + 1];
            Near(ring.Origin, Splash(150f).Corner(corner) + new Vector3(0f, 0f, 0.5f));
            ring.DieTime.ShouldBe(0.4f, 1e-5f, "`flLifetime` is handed the luminosity");
            ring.Alpha.Start.ShouldBe(0.75f);
        }

        // Past the water's edge there is no ring.
        ImpactEffects.BodySplash(Splash(150f), static _ => Vector3.One, static (_, _) => new BspTrace(1f, -1, default, false), Middle)!.Quads.ShouldBeEmpty();
    }

    /// <summary>In slime the splashes are particle systems, which are not these.</summary>
    [Test]
    public void BodySplash_InSlime_IsNone() =>
        ImpactEffects.BodySplash(Splash(500f) with { Slime = true }, static _ => Vector3.One, Still, Middle).ShouldBeNull();

    /// <summary>`CSplashParticle`: a gout slows and falls, and is gone once it is all under the water it came from.</summary>
    [Test]
    public void Step_AGout_FallsBackAndEndsUnderTheWater()
    {
        ImpactEmitter gouts = new(ImpactEmitterKind.Splash) { ClipHeight = -180f };
        gouts.Particles.Add(new ImpactParticle(ImpactEffects.SplashDrops, new Vector3(0f, 0f, -180f), new Vector3(0f, 0f, 100f), 2f)
        {
            StartSize = 10, EndSize = 20, StartAlpha = 255, RollDelta = 4f,
        });

        gouts.Step(0.015f, static (_, _) => default, Middle);

        ImpactParticle after = gouts.Particles.ShouldHaveSingleItem();
        float speed = (100f * MathF.Exp(MathF.Log(0.0001f) * 0.015f / 3f)) - 12f;
        after.Velocity.Z.ShouldBe(speed, 1e-3f);
        after.Position.Z.ShouldBe(-180f + (speed * 0.015f), 1e-3f);
        after.RollDelta.ShouldBe(4f * (1f - (4f * 0.015f)), 1e-4f);

        int ticks = 1;
        float lowest = 0f;
        while (gouts.Particles.Count > 0)
        {
            lowest = gouts.Particles[0].Position.Z;
            gouts.Step(0.015f, static (_, _) => default, Middle);
            ticks++;
        }

        ticks.ShouldBeLessThan(40, "well before its two seconds");
        lowest.ShouldBeInRange(-200f, -180f);
    }

    private const float SyntheticInterval = 0.015f;

    private static BodySplash Splash(float speed) =>
        new(5, new Vector3(100f, -50f, -180f), new Vector3(4f, 0f, 0f), new Vector3(0f, 3f, 0f), Vector3.UnitZ, speed, Slime: false);

    /// <summary>`random->RandomFloat`, always in the middle.</summary>
    private static float Middle(float least, float most) => (least + most) * 0.5f;

    /// <summary>A line down onto water at -180.</summary>
    private static BspTrace Still(Vector3 from, Vector3 to) => new((from.Z + 180f) / (from.Z - to.Z), -1, (0f, 0f, 1f), false);

    private static void Near(Vector3 at, Vector3 expected) => (at - expected).Length().ShouldBeLessThan(1e-3f, $"{at} for {expected}");

    private static CorpseBody Corpse()
    {
        IvpRagdollWorld world = new(SyntheticInterval, Vector3.Zero, LoosePropFixture.Silent());
        IvpRagdoll body = IvpRagdoll.CreateProp(world, LoosePropFixture.Model(string.Empty).Body!, [(Vector3.Zero, Quaternion.Identity)]);
        return new CorpseBody { Entity = 1, Died = 0, Corpse = 1, FadeTime = 0f, Ragdoll = body };
    }

    private static PhysicsFluidTouch Touch(CorpseBody corpse, float speed) => new(corpse.Ragdoll!, 0, new Vector3(0f, 0f, -speed), Vector3.UnitZ, -180f);

    /// <summary>The world model of a map with a solid far off and a pool eight metres across, two and a half deep.</summary>
    internal static MapPhysicsModel Water(float surface) => new(
        0, 2, [], string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"fluid {{ \"index\" \"1\" \"surfaceprop\" \"water\" \"damping\" \"0.01\" \"surfaceplane\" \"0 0 1 {surface}\" }}"), [])
    {
        Surfaces =
        [
            Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, 500f, 0f), new Vector3(0.5f))),
            Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, -1.25f, 0f), new Vector3(4f, 1.25f, 4f))),
        ],
    };
}
