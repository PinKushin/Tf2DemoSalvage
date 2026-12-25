using System;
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
        FlamePoint made = client.Flame.Points.ShouldHaveSingleItem();
        made.At.ShouldBe(new Vector3(140f, 195f, 368f), "looking along x, his right is −y, his eyes 68 up");
        (made.Velocity, made.Radius, made.Density, made.Life).ShouldBe((new Vector3(1000f, 0f, 0f), 12f, 1f, 0.6f));

        client.Frame(120);
        FlamePoint flown = client.Flame.Points.ShouldHaveSingleItem();
        flown.At.X.ShouldBe(440f, 0.01f);
        flown.Radius.ShouldBe(18f, 0.01f);
        flown.Density.ShouldBe(0.505f, 0.001f);

        client.Frame(141);
        client.Flame.Points.ShouldBeEmpty("0.615 s is past its life");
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
        client.Flame.Points.Select(static point => point.Point).ShouldBe([0]);
        client.Packet(101, Plain with { Next = 3 }, (0, 99), (1, 0), (2, 101));
        client.Packet(101, Plain with { Next = 3 }, (0, 99), (1, 0), (2, 101));
        client.Flame.Points.Select(static point => point.Point).ShouldBe([0, 2]);

        client.Packet(102, Plain with { Next = 1 }, [.. Enumerable.Range(3, 27).Select(static index => (index, 102)), (0, 102)]);
        client.Flame.Points.Select(static point => point.Point).ShouldBe([0, 2, .. Enumerable.Range(3, 27), 0]);
    }

    /// <remarks>"need to update new point to catch up to current time" (`tf_point_manager.cpp:206-211`): two ticks late, two ticks on.</remarks>
    [Test]
    public void PostDataUpdate_APointMadeLate_HasFlownSinceItsTick()
    {
        Client client = new();

        client.Packet(100, Plain with { Next = 1 }, (0, 98));

        client.Flame.Points.ShouldHaveSingleItem().At.X.ShouldBe(170f, 0.01f);
    }

    /// <remarks>`OnPointHitWall` (`tf_flame.cpp:1064-1097`): it goes on along the wall, a radius off it, at the redirected size.</remarks>
    [Test]
    public void Think_APointThatMeetsAWall_SlidesAlongIt()
    {
        Client client = new((from, to, _) => to.X > 200f ? new FlameHit((200f - from.X) / (to.X - from.X), false, Vector3.Normalize(new Vector3(-1f, 0f, 1f))) : null);
        client.Packet(100, Plain with { Next = 1 }, (0, 100));

        client.Frame(110);

        FlamePoint slid = client.Flame.Points.ShouldHaveSingleItem();
        slid.Velocity.X.ShouldBe(500f, 0.01f);
        slid.Velocity.Z.ShouldBe(500f, 0.01f);
        slid.Radius.ShouldBe(7.5f, 0.01f, "12 to 24 over 0.6 s, at half once it has hit");

        Client buried = new(static (_, _, _) => new FlameHit(0f, StartSolid: true, Vector3.Zero));
        buried.Packet(100, Plain with { Next = 1 }, (0, 100));
        buried.Frame(101);
        buried.Flame.Points.ShouldBeEmpty("in a wall it is removed");
    }

    [Test]
    public void Think_APointInWater_IsRemoved()
    {
        Client client = new(contents: static (x, _, _) => x > 200f ? 0x20 : 0);
        client.Packet(100, Plain with { Next = 1 }, (0, 100));
        client.Frame(105);
        client.Flame.Points.Count.ShouldBe(1, "the control: dry");

        client.Frame(106);

        client.Flame.Points.ShouldBeEmpty();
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

        client.Flame.Points.ShouldBe(again.Flame.Points);
        client.Flame.Points[0].Velocity.ShouldNotBe(client.Flame.Points[1].Velocity);
        foreach (FlamePoint point in client.Flame.Points)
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
        (flame.System, flame.Entity, flame.Flame).ShouldBe(("new_flame", Manager, client.Flame.Born));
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

    private sealed class Client
    {
        public Client(Func<Vector3, Vector3, float, FlameHit?>? world = null, Func<float, float, float, int>? contents = null)
        {
            List = new ClientEntityList(static _ => false) { IntervalPerTick = Interval, FlameWorld = _ => world, PointContents = contents };
            ClientEntity holder = List.Create(Holder);
            holder.IsPlayer = true;
            holder.IsDormant = false;
            holder.Flags = 0;
            holder.PlayerClass = 7;
            holder.ModelScale = 1f;
            (holder.Origin[0], holder.Origin[1], holder.Origin[2]) = (100f, 200f, 300f);
            ClientEntity gun = List.Create(Gun);
            gun.WeaponOwner = Holder;
            gun.Flamethrower = new ClientFlamethrower();
            Entity = List.Create(Manager);
            Entity.FlameManager = Flame = new ClientFlameManager(100 * Interval);
        }

        public ClientEntityList List { get; }

        public ClientFlameManager Flame { get; }

        private ClientEntity Entity { get; }

        public void Packet(int tick, FlameSent sent, params (int Index, int Tick)[] spawned)
        {
            int[] ticks = new int[30];
            foreach ((int index, int made) in spawned)
            {
                ticks[index] = made;
            }

            Flame.PostDataUpdate(List, sent, ticks, tick * Interval);
        }

        public void Frame(int tick)
        {
            Flame.DataChanged(List, Entity);
            Flame.Think(List, Entity, tick * Interval);
        }
    }
}
