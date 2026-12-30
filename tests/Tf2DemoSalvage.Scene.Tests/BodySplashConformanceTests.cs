using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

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

        // 12 is two seconds after and not more, so the first is remembered yet; 12.25 is asked before it is forgotten, so what comes next is a first again.
        foreach (float at in new[] { 10f, 10f, 10.25f, 10.5f, 10.75f, 12f, 12.25f, 12.5f, 12.75f })
        {
            splashes.Begin();
            splashes.Touch(corpse, Touch(corpse, 200f), 0, at, null);
            splashes.End(at);
            made.Add(splashes.Now);
        }

        made.ShouldBe([1, 0, 0, 1, 1, 1, 1, 1, 0]);
        splashes.All.Count.ShouldBe(6);
    }

    /// <summary>A man killed over a map's water, played through a host: his corpse falls in, splashes on that tick where it is, and a resumed host does the same.</summary>
    [Test]
    public void Frame_ACorpseOverWater_SplashesWhereItFallsIn()
    {
        const float Surface = 2.5f / 0.0254f;
        ClientPhysicsLevel dry = LoosePropFixture.World(LoosePropFixture.Silent());
        ClientPhysicsLevel level = dry with
        {
            Corpses = LoosePropFixture.Bodies(),
            Environment = (step, gravity) =>
            {
                IvpRagdollWorld made = dry.Environment(step, gravity);
                made.AddMap([Water(Surface, "default")], new Dictionary<int, Vector3>());
                return made;
            },
        };
        List<(int Tick, float Height)> fell = [];
        DemoHost? kept = null;
        using DemoHost played = SyntheticEffects.Played(
            LoosePropFixture.DemoOfADeath(Surface + 100f, 0f),
            now =>
            {
                ClientPhysics physics = ClientPhysics.Of(now)!;
                kept ??= physics.Corpses.Count > 0 ? now.Checkpoint() : null;

                if (physics.Splashes.Now > 0)
                {
                    fell.Add((now.PlaybackTick, physics.Corpses.Bodies.Values.Single().Ragdoll!.State()[0].Position.Z));
                }
            },
            () => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) });

        BodySplash splash = ClientPhysics.Of(played)!.Splashes.All[0];
        splash.Tick.ShouldBe(fell[0].Tick);
        fell[0].Height.ShouldBe(Surface, 12f, "it had just reached the water");
        splash.Center.Z.ShouldBe(Surface, 1e-2f);
        splash.Hard.ShouldBeTrue();

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());

        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
        }

        ClientPhysics.Of(again)!.Splashes.All.ShouldBe(ClientPhysics.Of(played)!.Splashes.All);
    }

    /// <summary>`cl_show_splashes` is the watcher's, and on.</summary>
    [TestCase(null, true)]
    [TestCase("0", false)]
    [TestCase("1", true)]
    public void ShowSplashes_ByTheWatchersSetting_IsOnUnlessHeSaysNot(string? set, bool shown) =>
        ImpactEffects.ShowSplashes(new ClientEntityList(static _ => false) { ClientConVars = _ => set }).ShouldBe(shown);

    /// <summary>The surface of water in a brush entity, found by asking places: from the air down, to a hundredth of an inch.</summary>
    [Test]
    public void Surface_OfWaterUnderALine_IsWhereItBegins()
    {
        static int Pool(float x, float y, float z) => z is <= 10.3f and >= 4f ? 0x20 : 0;

        BspTrace hit = BulletWater.Surface(new Vector3(0f, 0f, 18f), new Vector3(0f, 0f, -54f), Pool);
        (18f - (72f * hit.Fraction)).ShouldBe(10.3f, 0.02f);
        hit.Normal.ShouldBe((0f, 0f, 1f));

        BulletWater.Surface(new Vector3(0f, 0f, 9f), new Vector3(0f, 0f, -54f), Pool).Fraction.ShouldBe(1f, "from within it");
        BulletWater.Surface(new Vector3(0f, 0f, 3f), new Vector3(0f, 0f, -54f), Pool).Fraction.ShouldBe(1f, "from under it");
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

    /// <summary>Before its first step a corpse stands as the player did (`c_tf_player.cpp:772`): a hull to one side of its bone is turned about it by his yaw.</summary>
    [Test]
    public void Touch_ACorpseMadeThisFrame_HasItsHullTurnedAsThePlayerStood()
    {
        byte[] surface = Animation.Tests.IvpTestSurface.Bytes((new Vector3(0.15f, 0f, 0.05f), new Vector3(0.1f, 0.05f, 0.05f)));
        byte[] file =
        [
            .. BitConverter.GetBytes(16), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(0),
            .. BitConverter.GetBytes(surface.Length), .. surface,
            .. System.Text.Encoding.ASCII.GetBytes("solid { \"index\" \"0\" \"name\" \"a\" \"mass\" \"10\" \"surfaceprop\" \"default\" }\0"),
        ];
        RagdollBody shape = RagdollBody.BuildProp(PhysicsModel.Read(file)).ShouldNotBeNull();
        IReadOnlyList<Vector3> hull = shape.Elements[0].Hull;
        (float x0, float x1) = (hull.Min(static point => point.X), hull.Max(static point => point.X));
        (float y0, float y1) = (hull.Min(static point => point.Y), hull.Max(static point => point.Y));
        (x0 + x1).ShouldBeGreaterThan(5f, "the control: it is to one side");

        IvpRagdollWorld world = new(SyntheticInterval, Vector3.Zero, LoosePropFixture.Silent());
        CorpseBody corpse = new()
        {
            Entity = 1, Died = 0, Corpse = 1, FadeTime = 0f, Ragdoll = IvpRagdoll.CreateProp(world, shape, [(Vector3.Zero, Quaternion.Identity)]),
            Stood = new Vector3(100f, -50f, 30f), StoodYaw = 90f,
        };
        BodySplashes splashes = new();
        splashes.Touch(corpse, Touch(corpse, 200f), 0, 1f, null);

        // A quarter turn to the left: what was ahead, x, is to the left, y, and what was to the left is behind.
        BodySplash splash = splashes.All.ShouldHaveSingleItem();
        Near(splash.Center, new Vector3(100f - ((y0 + y1) * 0.5f), -50f + ((x0 + x1) * 0.5f), -180f));
        Near(splash.Along, new Vector3(0f, (x1 - x0) * 0.5f, 0f));
        Near(splash.Across, new Vector3((y1 - y0) * -0.5f, 0f, 0f));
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

    /// <summary>What the server sends: straight up from where it says, of the size it says; a ripple is an eighth of it.</summary>
    [Test]
    public void SentSplash_OfAScale_IsASplashOrARingOfIt()
    {
        SceneEffectDispatch sent = default(SceneEffectDispatch) with { Origin = (100f, -50f, -180f), Scale = 16f };

        ImpactEffect splash = ImpactEffects.SentSplash(sent, ripple: false, static _ => Vector3.One, Still, Middle).ShouldNotBeNull();
        splash.Emitters.Select(static emitter => emitter.Particles.Count).ShouldBe([16, 8]);
        Near(splash.Emitters[1].Particles[0].Velocity, new Vector3(0f, 0f, 800f));
        splash.Quads.ShouldHaveSingleItem().Scale.ShouldBe((32f, 256f));

        ImpactEffect ring = ImpactEffects.SentSplash(sent, ripple: true, static _ => Vector3.One, Still, Middle).ShouldNotBeNull();
        ring.Emitters.ShouldBeEmpty();
        ring.Quads.ShouldHaveSingleItem().Scale.ShouldBe((32f, 256f));

        ImpactEffects.SentSplash(sent with { Flags = ImpactEffects.InSlime }, ripple: false, static _ => Vector3.One, Still, Middle).ShouldBeNull();
    }

    /// <summary>`fx_water.cpp:384-395`.</summary>
    [TestCase(1.9f, "slime_splash_01")]
    [TestCase(2f, "slime_splash_02")]
    [TestCase(4f, "slime_splash_03")]
    public void SlimeSplash_OfAScale_IsItsSystem(float scale, string system) => ImpactEffects.SlimeSplash(scale).ShouldBe(system);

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
    internal static MapPhysicsModel Water(float surface, string stuff = "water") => new(
        0, 2, [], string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"fluid {{ \"index\" \"1\" \"surfaceprop\" \"{stuff}\" \"damping\" \"0.01\" \"surfaceplane\" \"0 0 1 {surface}\" }}"), [])
    {
        Surfaces =
        [
            Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, 500f, 0f), new Vector3(0.5f))),
            Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, -1.25f, 0f), new Vector3(4f, 1.25f, 4f))),
        ],
    };
}
