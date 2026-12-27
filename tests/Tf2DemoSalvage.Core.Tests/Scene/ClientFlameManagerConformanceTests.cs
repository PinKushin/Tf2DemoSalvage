using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The points a flame is drawn along (<see cref="ClientFlameManager"/>, B1023), flown by hand at a speed of 1000 with no spread.</summary>
public sealed class ClientFlameManagerConformanceTests
{
    private const int Holder = 2, Gun = 10, Manager = 20;
    private const float Interval = 0.015f;

    private static readonly FlameSent Plain = new(
        Gun, Holder, Firing: true, Seed: 7, Next: 0, Spread: 0f, RedirectedSize: 0.5f, StartSize: 1f, EndSize: 2f, IgnorePlayerVelocity: 0f,
        ReflectionLife: 0f, MaxReflections: 0, Reflects: 0, Speed: 1000f, Life: 0.6f, LifeOffset: 0f, Gravity: 0f, Drag: 0f, Up: 0f);

    /// <remarks>
    /// `GetFlameOriginPos`: 40 ahead of the eye and 5 to its right (`tf_weapon_flamethrower.cpp:61`, `:2111-2130`); flown at the client's own
    /// curtime (`tf_point_manager.cpp:233-241`). The size grows from 12 to 24 and the density falls from 1 to 0.01 over its life.
    /// </remarks>
    [Test]
    public void Think_APointMade_FliesFromTheHoldersEyes()
    {
        Client client = new();

        client.Packet(100, Plain with { Next = 1 }, (0, 100));
        FlamePoint made = client.Points.ShouldHaveSingleItem();
        made.At.ShouldBe(new Vector3(140f, 195f, 368f), "looking along x, his right is −y, his eyes 68 up");
        (made.Velocity, made.Radius, made.Density, made.Life).ShouldBe((new Vector3(1000f, 0f, 0f), 12f, 1f, 0.6f));

        client.Frame(120);
        FlamePoint flown = client.Points.ShouldHaveSingleItem();
        flown.At.X.ShouldBe(440f, 0.01f);
        flown.Radius.ShouldBe(18f, 0.01f);
        flown.Density.ShouldBe(0.505f, 0.001f);

        client.Frame(141);
        client.Points.ShouldBeEmpty("0.615 s is past its life");
    }

    /// <remarks>What the flames fly through costs a walk of everything solid, so a frame builds it for the first point that asks and no other.</remarks>
    [Test]
    public void PerformThinkFunctions_TwoFlamesOfTwoPoints_BuildTheWorldOnceAFrame()
    {
        Client client = new();
        client.Packet(100, Plain with { Next = 2 }, (0, 100), (1, 100));
        ClientEntity other = client.List.Create(Manager + 1);
        other.FlameManager = new ClientFlameManager(100 * Interval);
        other.FlameManager.PostDataUpdate(client.List, Plain with { Next = 1 }, [100, .. new int[29]], 100 * Interval);
        other.FlameManager.Points().ShouldHaveSingleItem("the control: both have a point to ask with");
        int built = 0;

        for (int tick = 101; tick <= 103; tick++)
        {
            client.List.PerformThinkFunctions(tick * Interval, flames: () =>
            {
                built++;
                return static (_, _, _) => null;
            });
        }

        built.ShouldBe(3);
    }

    /// <remarks>
    /// `UpdatePoint` (`tf_point_manager.cpp:309-380`) in 0.15 s with every term: gravity −100 and an upward 50, the holder's 200 along the
    /// flame's own way (`GetAdditionalVelocity`), and a drag of 2, which takes 0.3 of the point's speed and, where the manager ignores the
    /// player's (`ModifyAdditionalMovementInfo`, `tf_flame.cpp:1101-1113`), of his.
    /// </remarks>
    [TestCase(0f, 900f)]
    [TestCase(1f, 840f)]
    public void Think_APointOfAMovingHolder_FallsRisesAndSlows(float ignoresHis, float along)
    {
        Client client = new();
        client.Holding.Velocity[0] = 200f;
        client.Holding.Velocity[1] = 300f;
        client.Packet(100, Plain with { Next = 1, Gravity = -100f, Up = 50f, Drag = 2f, IgnorePlayerVelocity = ignoresHis }, (0, 100));

        client.Frame(110);

        FlamePoint flown = client.Points.ShouldHaveSingleItem();
        Vector3.Distance(flown.At, new Vector3(320f, 195f, 373.25f)).ShouldBeLessThan(0.01f);
        flown.Velocity.X.ShouldBe(along, 0.01f);
        flown.Velocity.Z.ShouldBe(-15f, 0.01f);
    }

    /// <remarks>
    /// `OnPointHitWall` with `m_nShouldReflect` (`tf_flame.cpp:1064-1097`): thrown back off a wall a third of the way, its holder's speed
    /// forgotten and its life 0.3 s longer, at the redirected size; a second wall is one more than `m_iMaxFlameReflectionCount`.
    /// </remarks>
    [Test]
    public void Think_AReflectedPoint_ComesBackAndGoesAtTheNext()
    {
        Client client = new((from, to, _) => to.X > 200f ? new FlameHit((200f - from.X) / (to.X - from.X), false, -Vector3.UnitX) : null);
        client.Holding.Velocity[0] = 200f;
        FlameSent sent = Plain with { Next = 1, Gravity = -100f, Up = 50f, Drag = 2f, Reflects = 1, MaxReflections = 1, ReflectionLife = 0.3f };
        client.Packet(100, sent, (0, 100));

        client.Frame(110);

        FlamePoint back = client.Points.ShouldHaveSingleItem();
        Vector3.Distance(back.At, new Vector3(73f, 195f, 373.25f)).ShouldBeLessThan(0.01f);
        Vector3.Distance(back.Velocity, new Vector3(-840f, 0f, 9.5f)).ShouldBeLessThan(0.01f);
        back.Life.ShouldBe(0.9f, 0.0001f);
        back.Radius.ShouldBe(7f, 0.001f, "12 to 24 over 0.9 s, at half once it has hit");

        client.World = static (_, _, _) => new FlameHit(0.5f, false, Vector3.UnitX);
        client.Frame(111);
        client.Points.ShouldBeEmpty();
    }

    /// <remarks>
    /// `PostDataUpdate` (`tf_point_manager.cpp:181-219`): each index up to the server's next once, none for tick 0, none for a tick to come
    /// until it has, round from 29 to 0.
    /// </remarks>
    [Test]
    public void PostDataUpdate_TheServersNext_IsCaughtUpWithOnceEach()
    {
        Client client = new();

        client.Packet(100, Plain with { Next = 3 }, (0, 99), (1, 0), (2, 101));
        client.Points.Select(static point => point.Point).ShouldBe([0]);
        client.Packet(101, Plain with { Next = 3 }, (0, 99), (1, 0), (2, 101));
        client.Packet(101, Plain with { Next = 3 }, (0, 99), (1, 0), (2, 101));
        client.Points.Select(static point => point.Point).ShouldBe([0, 2]);

        client.Packet(102, Plain with { Next = 1 }, [.. Enumerable.Range(3, 27).Select(static index => (index, 102)), (0, 102)]);
        client.Points.Select(static point => point.Point).ShouldBe([0, 2, .. Enumerable.Range(3, 27), 0]);
    }

    /// <remarks>
    /// `GetMuzzlePosHelper` places a point by `GetNetworkEyeAngles()` (`tf_weapon_flamethrower.cpp`), `GetInitialVelocity` sends it off by
    /// `EyeAngles()` (`tf_flame.cpp:277-317`): for the recorder his own view, which the network's eight and ten bits do not round.
    /// </remarks>
    [TestCase(Holder, 0f, 1000f)]
    [TestCase(Holder + 5, 1000f, 0f)]
    public void PostDataUpdate_APointOfTheRecorders_GoesHisOwnWay(int local, float alongX, float alongY)
    {
        Client client = new();
        client.List.LocalPlayer = local;
        client.List.LocalViewAngles = (0f, 90f, 0f);

        client.Packet(100, Plain with { Next = 1 }, (0, 100));

        FlamePoint made = client.Points.ShouldHaveSingleItem();
        made.At.X.ShouldBe(140f, 0.01f, "placed by the networked angles, along x, in either case");
        made.Velocity.X.ShouldBe(alongX, 0.01f);
        made.Velocity.Y.ShouldBe(alongY, 0.01f);
    }

    /// <remarks>"need to update new point to catch up to current time" (`tf_point_manager.cpp:205-210`): two ticks late, two ticks on.</remarks>
    [Test]
    public void PostDataUpdate_APointMadeLate_HasFlownSinceItsTick()
    {
        Client client = new();

        client.Packet(100, Plain with { Next = 1 }, (0, 98));

        client.Points.ShouldHaveSingleItem().At.X.ShouldBe(170f, 0.01f);
    }

    /// <remarks>`OnPointHitWall` (`tf_flame.cpp:1064-1097`): it goes on along the wall, a radius off it, at the redirected size.</remarks>
    [Test]
    public void Think_APointThatMeetsAWall_SlidesAlongIt()
    {
        Client client = new((from, to, _) => to.X > 200f ? new FlameHit((200f - from.X) / (to.X - from.X), false, Vector3.Normalize(new Vector3(-1f, 0f, 1f))) : null);
        client.Packet(100, Plain with { Next = 1 }, (0, 100));

        client.Frame(110);

        FlamePoint slid = client.Points.ShouldHaveSingleItem();
        slid.Velocity.X.ShouldBe(500f, 0.01f);
        slid.Velocity.Z.ShouldBe(500f, 0.01f);
        slid.Radius.ShouldBe(7.5f, 0.01f, "12 to 24 over 0.6 s, at half once it has hit");

        Client buried = new(static (_, _, _) => new FlameHit(0f, StartSolid: true, Vector3.Zero));
        buried.Packet(100, Plain with { Next = 1 }, (0, 100));
        buried.Frame(101);
        buried.Points.ShouldBeEmpty("in a wall it is removed");
    }

    [Test]
    public void Think_APointInWater_IsRemoved()
    {
        Client client = new(contents: static (x, _, _) => x > 200f ? 0x20 : 0);
        client.Packet(100, Plain with { Next = 1 }, (0, 100));
        client.Frame(105);
        client.Points.Count.ShouldBe(1, "the control: dry");

        client.Frame(106);

        client.Points.ShouldBeEmpty();
    }

    /// <remarks>
    /// `ApplySpread` within a cone and `GetLifeTime` within its offset, both from the stream seeded by tick, seed and index
    /// (`tf_point_manager.cpp:70-86`): the same for a client that reads it again.
    /// </remarks>
    [Test]
    public void PostDataUpdate_WithSpread_IsTheSameEachTime()
    {
        FlameSent sent = Plain with { Next = 2, Spread = 2.8f, LifeOffset = 0.1f };
        Client client = new(), again = new();

        client.Packet(100, sent, (0, 100), (1, 100));
        again.Packet(100, sent, (0, 100), (1, 100));

        client.Points.ShouldBe(again.Points);
        client.Points[0].Velocity.ShouldNotBe(client.Points[1].Velocity);
        foreach (FlamePoint point in client.Points)
        {
            point.Velocity.X.ShouldBe(1000f, 0.01f);
            new Vector2(point.Velocity.Y, point.Velocity.Z).Length().ShouldBeInRange(0.001f, 1000f * 2.8f * MathF.PI / 180f);
            point.Life.ShouldBeInRange(0.5f, 0.7f);
        }
    }

    /// <remarks>
    /// `OnFiringStateChange` (`tf_flame.cpp:956-985`): an effect as firing begins, stopped as it ends. The active control point is the newest
    /// point's, but for one made before the effect was (`OnClientPointAdded`, `:867-885`).
    /// </remarks>
    [Test]
    public void DataChanged_FiringBeginsAndEnds_MakesAndStopsItsEffect()
    {
        Client client = new();
        client.Packet(100, Plain with { Next = 1 }, (0, 100));
        client.Frame(100);

        SceneEffectDispatch flame = client.List.Particles.Created.ShouldHaveSingleItem();
        (flame.System, flame.Entity, flame.Flame).ShouldBe(("new_flame", Manager, true));
        client.Flame.Target.ShouldBe(0, "its first point came before it");
        client.Packet(101, Plain with { Next = 2 }, (0, 100), (1, 101));
        client.Flame.Target.ShouldBe(2);

        client.Packet(102, Plain with { Next = 2, Firing = false }, (0, 100), (1, 101));
        client.Frame(102);
        client.List.Particles.CreatedStops.ShouldHaveSingleItem().ShouldNotBeNull();
        client.List.Particles.Created[0].Removed.ShouldBeFalse("its points still fly");

        // Fired again before they are gone: the first effect is let go of, and only the second is the manager's to destroy (`:991-999`).
        client.Packet(103, Plain with { Next = 2 }, (0, 100), (1, 101));
        client.Frame(103);
        client.Packet(104, Plain with { Next = 2, Firing = false }, (0, 100), (1, 101));
        client.Frame(104);
        client.Frame(200);
        client.List.Particles.Created.Select(static effect => effect.Removed).ShouldBe([false, true]);
        client.Flame.Effect.ShouldBeNull();
    }

    /// <remarks>`Update` asks whether a point is left after its base's, which alone returns on no time passed (`tf_flame.cpp:1003-1038`).</remarks>
    [Test]
    public void Think_LetGoWithNoPointOnAFrameOfNoTime_DestroysItsEffect()
    {
        Client client = new();
        client.Packet(100, Plain);
        client.Frame(100);
        client.Packet(100, Plain with { Firing = false });

        client.Frame(100);

        client.List.Particles.Created.ShouldHaveSingleItem().Removed.ShouldBeTrue();
    }

    /// <remarks>`UpdateOnRemove`'s `RemoveAllParticles` (`tf_flame.cpp:169-173`).</remarks>
    [Test]
    public void Remove_AManagerStillBurning_TakesItsEffectWithIt()
    {
        Client client = new();
        client.Packet(100, Plain with { Next = 1 }, (0, 100));
        client.Frame(100);

        client.List.Remove(Manager);

        client.List.Particles.Created.ShouldHaveSingleItem().Removed.ShouldBeTrue();
    }

    /// <remarks>`GetParticleEffectName` is null for a flamethrower in nobody's hands, and `Create( NULL, … )` makes nothing (`:971-976`).</remarks>
    [Test]
    public void DataChanged_AGunInNobodysHands_MakesNoEffect()
    {
        Client client = new();
        client.List.Get(Gun)!.WeaponOwner = null;

        client.Packet(100, Plain);
        client.Frame(100);

        client.List.Particles.Created.ShouldBeEmpty();
    }

    /// <summary>A checkpoint's copy holds the points where they had flown to (D270), and each flies on as the other.</summary>
    [Test]
    public void Checkpoint_WhileAFlameFlies_HoldsItsPoints()
    {
        Client client = new();
        client.Packet(100, Plain with { Next = 2, Drag = 2f, Spread = 2.8f }, (0, 98), (1, 100));
        client.Frame(105);

        ClientEntityList copy = StateCopy.Of(client.List, new HashSet<object>(), null, out _);
        IReadOnlyList<FlamePoint> kept = client.Points;
        client.Frame(110);

        ClientEntity manager = copy.Get(Manager)!;
        manager.FlameManager!.Points().ShouldBe(kept);
        manager.FlameManager.Think(copy, manager, 110 * Interval);
        manager.FlameManager.Points().ShouldBe(client.Points);
        client.Points[0].ShouldNotBe(kept[0], "the control: they flew");
    }

    private sealed class Client
    {
        public Client(Func<Vector3, Vector3, float, FlameHit?>? world = null, Func<float, float, float, int>? contents = null)
        {
            World = world;
            List = new ClientEntityList(static _ => false) { IntervalPerTick = Interval, PointContents = _ => contents };
            Holding = List.Create(Holder);
            Holding.IsPlayer = true;
            Holding.IsDormant = false;
            Holding.Flags = 0;
            Holding.PlayerClass = 7;
            Holding.ModelScale = 1f;
            (Holding.Origin[0], Holding.Origin[1], Holding.Origin[2]) = (100f, 200f, 300f);
            ClientEntity gun = List.Create(Gun);
            gun.WeaponOwner = Holder;
            gun.Flamethrower = new ClientFlamethrower();
            Entity = List.Create(Manager);
            Entity.FlameManager = Flame = new ClientFlameManager(100 * Interval);
        }

        public Func<Vector3, Vector3, float, FlameHit?>? World { get; set; }

        public ClientEntityList List { get; }

        public ClientEntity Holding { get; }

        public ClientFlameManager Flame { get; }

        public IReadOnlyList<FlamePoint> Points => Flame.Points();

        private ClientEntity Entity { get; }

        public void Packet(int tick, FlameSent sent, params (int Index, int Tick)[] spawned)
        {
            int[] ticks = new int[30];
            foreach ((int index, int made) in spawned)
            {
                ticks[index] = made;
            }

            Flame.PostDataUpdate(List, sent, ticks, tick * Interval, new FlameWorld(() => World));
        }

        public void Frame(int tick)
        {
            Flame.DataChanged(List, Entity);
            Flame.Think(List, Entity, tick * Interval, new FlameWorld(() => World));
        }
    }
}
