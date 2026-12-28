using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CSnowFallManager` (`c_effects.cpp:1522-2224`), over volumes and a watcher made by hand (B990); the engine is quoted in <see cref="Snowfall"/>.</summary>
public sealed class SnowfallConformanceTests
{
    private const float Frame = 0.015625f;

    /// <summary>4,096 units each way about the map's origin, its floor 1,024 below: far larger than what falls round one who stands in it.</summary>
    private static readonly SnowVolume Wide = new("*1", Vector3.Zero, new Vector3(-4096f, -4096f, -1024f), new Vector3(4096f, 4096f, 1024f));

    private static readonly SnowWorld Open = new(static _ => true, static (volume, at) => Vector3.Clamp(at, volume.Min, volume.Max) == at, static (_, _) => true);
    private static readonly SnowWatcher Still = new(Vector3.Zero, 0f, 0f, Vector3.Zero, 75f, 75f);

    private static IList<ImpactParticle> Flakes(Snowfall snow) => snow.Effect.Emitters[0].Particles;

    private static Snowfall After(int frames, SnowVolume volume, SnowWatcher watcher, SnowWorld world, Vector3 wind = default)
    {
        Snowfall snow = new();

        for (int frame = 0; frame < frames; frame++)
        {
            snow.Step(Frame, [volume], watcher, wind, world);
        }

        return snow;
    }

    /// <summary>
    /// 500 a second, the first at once (`TimedEvent`), and none for the time a look took: half a second has two looks after the first, each a sixth of
    /// a second on, 0.0104 into its frame, and `NextEvent` took that off the frame time it was handed (`:1928`). 500 · ( 0.5 − 0.0208 ) + 1.
    /// </summary>
    [Test]
    public void Step_HalfASecondInAVolume_MakesFiveHundredASecondLessTheLooks() =>
        Flakes(After(32, Wide, Still, Open)).Count.ShouldBe(240);

    /// <summary>`r_SnowParticles`: 500 in the air and none more.</summary>
    [Test]
    public void Step_FourSeconds_HoldsFiveHundred() =>
        Flakes(After(256, Wide, Still, Open)).Count.ShouldBe(500);

    /// <summary>Round a point 64 units ahead of the eye, 256 each way (`:1915`, `:1940`, `:2098-2100`): a flake's own drift aside.</summary>
    [Test]
    public void Step_StandingInAVolume_FallsRoundAPointAheadOfTheEye()
    {
        // One frame of the shortest time, so where they are is where they were made.
        Snowfall snow = new();

        snow.Step(1f, [Wide], Still with { Yaw = 90f }, Vector3.Zero, Open);

        IList<ImpactParticle> flakes = Flakes(snow);

        flakes.Count.ShouldBe(500);
        flakes.Average(static flake => flake.Position.X).ShouldBe(0f, 25f);
        flakes.Average(static flake => flake.Position.Y).ShouldBe(64f, 25f);
        flakes.Max(static flake => flake.Position.Y).ShouldBeInRange(310f, 321f);
        flakes.Min(static flake => flake.Position.Y).ShouldBeInRange(-193f, -182f);
    }

    /// <summary>One who runs at 300 has it 0.4 of that further ahead and 1.25 of it along his way, over 256 and half of it (`:1915-1916`, `:1940`).</summary>
    [Test]
    public void Step_ForOneWhoRuns_FallsWhereHeIsGoing()
    {
        Snowfall snow = new();

        snow.Step(1f, [Wide], Still with { Velocity = new Vector3(300f, 0f, 0f) }, Vector3.Zero, Open);

        // 64 + 120 + 375 = 559, 406 each way.
        Flakes(snow).Min(static flake => flake.Position.X).ShouldBeInRange(152f, 170f);
        Flakes(snow).Max(static flake => flake.Position.X).ShouldBeInRange(947f, 966f);
    }

    /// <summary>None is made outside the volume's box, at any of its sides (`:2102-2113`).</summary>
    [Test]
    public void Step_AtAVolumesEdge_MakesNoneOutsideIt()
    {
        SnowVolume small = Wide with { Min = new Vector3(-50f, -40f, -30f), Max = new Vector3(100f, 40f, 30f) };
        IList<ImpactParticle> flakes = Flakes(After(32, small, Still, Open));

        // 150 · 80 · 60 of a cube of 512 is a two-hundredth of 251.
        flakes.Count.ShouldBeInRange(1, 8);

        foreach (ImpactParticle flake in flakes)
        {
            flake.Position.X.ShouldBeInRange(-53f, 103f);
            flake.Position.Y.ShouldBeInRange(-43f, 43f);
            flake.Position.Z.ShouldBeInRange(-30f, 30f);
        }
    }

    /// <summary>A flake as it is made (`:2171-2193`): its life is what the fall to the volume's floor takes.</summary>
    [Test]
    public void Step_AFlake_IsMadeAsTheEngineMakesIt()
    {
        foreach (ImpactParticle flake in Flakes(After(1, Wide, Still, Open)))
        {
            flake.Material.ShouldBe("particle/snow");
            flake.Colour.ShouldBe(((byte)150, (byte)175, (byte)200));
            (flake.StartSize, flake.EndSize, flake.StartAlpha, flake.EndAlpha).ShouldBe(((byte)1, (byte)0, (byte)25, (byte)255));
            flake.Velocity.Z.ShouldBeInRange(-52.6f, -37.3f);
            (flake.DieTime * (0.1f - flake.Velocity.Z)).ShouldBe(flake.Position.Z + 1024f, 3f);
        }
    }

    /// <summary>`UpdateVelocity` (`:1531-1547`): a unit a second slower, turned by up to 0.025 each way, and 0.0035 of the wind a frame.</summary>
    [Test]
    public void Step_InWind_TakesTheWindsShareEachFrame()
    {
        float still = Flakes(After(64, Wide, Still, Open)).Average(static flake => flake.Velocity.X);
        float blown = Flakes(After(64, Wide, Still, Open, new Vector3(200f, 0f, 0f))).Average(static flake => flake.Velocity.X);

        // 0.7 a frame over the 32 frames the mean flake has seen.
        still.ShouldBe(0f, 3f);
        blown.ShouldBe(22.4f, 4f);
    }

    /// <summary>`IsInAir` (`:246-250`, `:1568-1571`): a flake in a solid is gone.</summary>
    [Test]
    public void Step_AFlakeInASolid_IsGone() =>
        Flakes(After(64, Wide, Still, Open with { InAir = static at => at.Z > 0f })).ShouldAllBe(static flake => flake.Position.Z > 0f);

    /// <summary>From outside, in turn through the volumes within 1,024, only within it (`:2009-2037`).</summary>
    [Test]
    public void Step_OutsideAVolume_FillsItWithinTheRadius()
    {
        // Its near face is 500 ahead and its far one 3,000.
        SnowVolume ahead = Wide with { Min = new Vector3(500f, -500f, -100f), Max = new Vector3(3000f, 500f, 100f) };
        IList<ImpactParticle> flakes = Flakes(After(64, ahead, Still, Open));

        flakes.Count.ShouldBeGreaterThan(50);
        flakes.Max(static flake => flake.Position.X).ShouldBeInRange(1000f, 1095f);
    }

    /// <summary>Not one that is not in the PVS, nor one out of reach that he does not face (`:1832-1874`).</summary>
    [TestCase(false, 500f, 0f, 0)]
    [TestCase(true, 2000f, 180f, 0)]
    public void Step_AVolumeOutOfItsReach_HasNone(bool seen, float near, float yaw, int flakes)
    {
        SnowVolume ahead = Wide with { Min = new Vector3(near, -500f, -100f), Max = new Vector3(near + 200f, 500f, 100f) };

        Flakes(After(64, ahead, Still with { Yaw = yaw }, Open with { InPvs = (_, _) => seen })).Count.ShouldBe(flakes);
    }

    /// <summary>
    /// With a second volume down the way he faces, one flake more each time, from the radius to 8,192 ahead and 72 to 256 above the eye
    /// (`CreateSnowParticlesRay`, `:2126-2163`).
    /// </summary>
    [Test]
    public void Step_AVolumeDownTheWayHeFaces_HasSomeToo()
    {
        SnowVolume here = Wide with { Min = new Vector3(-400f), Max = new Vector3(400f) };
        SnowVolume far = Wide with { Min = new Vector3(4000f, -400f, -400f), Max = new Vector3(8000f, 400f, 400f) };
        Snowfall snow = new();

        for (int frame = 0; frame < 32; frame++)
        {
            snow.Step(Frame, [here, far], Still, Vector3.Zero, Open);
        }

        List<ImpactParticle> beyond = [.. Flakes(snow).Where(static flake => flake.Position.X > 1000f)];

        // 4,000 of the 7,936 units of the ray.
        beyond.Count.ShouldBeInRange(80, 160);
        beyond.ShouldAllBe(static flake => flake.Position.Z > 40f && flake.Position.Z < 256f);
    }

    /// <summary>One who looks 60 down has half of the 64 units ahead (`:1911-1915`).</summary>
    [Test]
    public void Step_ForOneWhoLooksDown_FallsNearerAhead()
    {
        Snowfall snow = new();

        snow.Step(1f, [Wide], Still with { Pitch = 60f }, Vector3.Zero, Open);

        Flakes(snow).Max(static flake => flake.Position.X).ShouldBeInRange(276f, 289f);
    }

    /// <summary>
    /// 32 volumes at most, and the one that fills the list sets no ray (`:1845-1874`): with 31 round him and the 32nd down his way none falls out there,
    /// and with 30 some does.
    /// </summary>
    [TestCase(31, false)]
    [TestCase(30, true)]
    public void Step_TheThirtySecondVolume_SetsNoRay(int near, bool beyond)
    {
        SnowVolume here = Wide with { Min = new Vector3(-400f), Max = new Vector3(400f) };
        SnowVolume far = Wide with { Min = new Vector3(4000f, -400f, -400f), Max = new Vector3(8000f, 400f, 400f) };
        List<SnowVolume> volumes = [.. Enumerable.Repeat(here, near), far];
        Snowfall snow = new();

        snow.Step(1f, volumes, Still, Vector3.Zero, Open);

        Flakes(snow).Any(static flake => flake.Position.X > 1000f).ShouldBe(beyond);
    }

    /// <summary>From outside, two volumes have a flake each in turn (`:2009-2037`).</summary>
    [Test]
    public void Step_OutsideTwoVolumes_FillsBothAlike()
    {
        SnowVolume left = Wide with { Min = new Vector3(100f, 100f, -100f), Max = new Vector3(300f, 300f, 100f) };
        SnowVolume right = Wide with { Min = new Vector3(100f, -300f, -100f), Max = new Vector3(300f, -100f, 100f) };
        Snowfall snow = new();

        snow.Step(0.5f, [left, right], Still, Vector3.Zero, Open);

        int half = Flakes(snow).Count(static flake => flake.Position.Y > 0f);

        half.ShouldBeInRange(120, 126);
        (Flakes(snow).Count - half).ShouldBeInRange(120, 126);
    }

    /// <summary>Zoomed to 20 of 75, two of three flakes are made 1.875 times as wide (`:1919-1925`, `:2070-2086`).</summary>
    [Test]
    public void Step_Zoomed_FallsWiderForTwoOfThree()
    {
        Snowfall snow = new();

        snow.Step(1f, [Wide], Still with { Fov = 20f }, Vector3.Zero, Open);

        // Of the 334 wide ones 1 − 1 / 1.875 = 0.467 are past 256 sideways.
        Flakes(snow).Count(static flake => MathF.Abs(flake.Position.Y) > 257f).ShouldBeInRange(130, 180);
        Flakes(snow).Max(static flake => flake.Position.Y).ShouldBeInRange(440f, 481f);
    }

    /// <summary>`UpdateBounds`: the box a view collates is every volume's; its upper corner starts at `FLT_MIN`, so below the origin it is 0 (`:1678`).</summary>
    [Test]
    public void Step_TwoVolumes_HaveOneBox()
    {
        Snowfall snow = new();

        snow.Step(
            Frame,
            [Wide with { Min = new Vector3(-9f, 1f, -9f), Max = new Vector3(-5f, 2f, -5f) }, Wide with { Min = new Vector3(-7f, 3f, -20f), Max = new Vector3(-1f, 4f, -6f) }],
            Still, Vector3.Zero, Open);

        ImpactEmitter emitter = snow.Effect.Emitters[0];

        emitter.FixedBox.ShouldBeTrue();
        emitter.Mins.ShouldBe(new Vector3(-9f, 1f, -20f));
        emitter.Maxs.X.ShouldBe(0f, 0.0001f);
        emitter.Maxs.Y.ShouldBe(4f);
        emitter.Maxs.Z.ShouldBe(0f, 0.0001f);
    }

    /// <summary>Above Valve (D270): a seek lands in air as full as playing leaves it, of flakes of every age, blown as far.</summary>
    [Test]
    public void Settle_ALanding_IsAsFullAsPlayingThere()
    {
        SnowVolume low = Wide with { Min = new Vector3(-4096f, -4096f, -100f), Max = new Vector3(4096f, 4096f, 1024f) };
        Vector3 wind = new(100f, 0f, 0f);
        Snowfall landed = new();
        Snowfall played = After(330, low, Still, Open, wind);

        landed.Settle([low], Still, wind, Open);

        Flakes(landed).Count.ShouldBeInRange(Flakes(played).Count - 25, Flakes(played).Count + 25);
        Flakes(landed).Average(static flake => flake.Lifetime).ShouldBe(Flakes(played).Average(static flake => flake.Lifetime), 0.4f);
        Flakes(landed).Average(static flake => flake.Velocity.X).ShouldBe(Flakes(played).Average(static flake => flake.Velocity.X), 12f);
    }

    /// <summary>`Clear` leaves none, and the same snow after it.</summary>
    [Test]
    public void Clear_AfterSnow_StartsItAgain()
    {
        Snowfall snow = After(64, Wide, Still, Open);

        snow.Clear();
        Flakes(snow).ShouldBeEmpty();
        snow.Step(Frame, [Wide], Still, Vector3.Zero, Open);
        Flakes(snow).ShouldBe(Flakes(After(1, Wide, Still, Open)));
    }
}
