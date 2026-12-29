using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The client's one physics environment, through a host (B1037): its dead and the map's loose props in the same `physenv`, meeting one another.
/// </summary>
/// <remarks>
/// <code>
/// ragdoll_shared.cpp:189        physenv->CreatePolyObject, for a ragdoll's bodies; physpropclientside.cpp:259 the same `physenv` for a loose prop
/// physics_shared.cpp:263        PhysModelCreate, for both
/// gamerules.cpp:692-717         ShouldCollide: PUSHAWAY against anything but itself and the players' own groups collides, so a corpse
///                               (COLLISION_GROUP_NONE) and a gib (DEBRIS) both meet a prop
/// cdll_client_int.cpp:2194-2208 a corpse is made by OnDataChanged, before the frame's PhysicsSimulate
/// </code>
/// </remarks>
public sealed class ClientPhysicsConformanceTests
{
    /// <summary>A corpse that comes along the floor at a can that lies still wakes it and drives it on; the can takes some of the corpse's way from it.</summary>
    [Test]
    public void Frame_ACorpseThatRunsIntoALooseProp_ShovesItAndIsHeldUpByIt()
    {
        float before = 0f;
        using DemoHost struck = Played(DemoOfADeath(6f, 600f), now => before = now.PlaybackTick == Death - 1 ? CanOf(now) : before, Spawn(40f, 10f));
        using DemoHost alone = Played(DemoOfADeath(6f, 600f), null);
        using DemoHost still = Played(Demo(), null, Spawn(40f, 10f));

        before.ShouldBe(40f, 1f, "the control: it lies where it fell");
        CanOf(still).ShouldBe(before, "the control: with no corpse it lies there to the end");
        CanOf(struck).ShouldBeGreaterThan(before + 10f);
        _farthest[struck].ShouldBeLessThan(_farthest[alone] - 5f, "the corpse gave it some of its way");
        ClientPhysics.Of(struck)!.Corpses.Fell.ShouldBeEmpty();
    }

    /// <summary>
    /// A corpse starts as its player moved, by his places at `curtime` and 0.05 seconds before (`GetRagdollInitBoneArrays`,
    /// `c_baseanimating.cpp:4775-4782`, B1093), and not by `m_vecRagdollVelocity`, which says 900 up.
    /// </summary>
    [TestCase(600f)]
    [TestCase(0f)]
    public void Frame_ACorpse_StartsAsItsPlayerMoved(float speed)
    {
        Dictionary<int, Vector3> body = [];
        using DemoHost host = Played(DemoOfADeath(60f, speed), now =>
        {
            if (ClientPhysics.Of(now)!.Corpses.Bodies.Values.SingleOrDefault()?.Ragdoll is { } ragdoll)
            {
                body[now.PlaybackTick] = ragdoll.State()[0].Position;
            }
        });
        SceneRagdoll corpse = host.Corpses.All.ShouldHaveSingleItem();

        // The body itself, over the ticks before it lands: along as he ran, and falling, not up at 900.
        Vector3 went = body[Death + 6] - body[Death];
        went.X.ShouldBe(speed * 6f * SyntheticEffects.Interval, 3f);
        went.Z.ShouldBeInRange(-12f, 0f);

        (float x, float y, float z) = corpse.Motion.ShouldNotBeNull();
        x.ShouldBe(speed, 1f);
        y.ShouldBe(0f, 1f);
        z.ShouldBe(0f, 1f);
        corpse.Velocity.ShouldNotBeNull().Z.ShouldBe(900f, 1f, "the control: what the server said");
    }

    /// <summary>
    /// A corpse left whole starts where its player is drawn (`GetRagdollInitBoneArrays`, `c_tf_player.cpp:911`, B1094), not at
    /// `m_vecRagdollOrigin`, which says 3000 units away; one blown to pieces has its pieces there (`:1106`).
    /// </summary>
    [Test]
    public void Frame_ACorpseLeftWhole_StartsWhereItsPlayerIsDrawn()
    {
        Vector3? body = null;
        using DemoHost host = Played(DemoOfADeath(60f, 600f), now =>
            body ??= ClientPhysics.Of(now)!.Corpses.Bodies.Values.SingleOrDefault()?.Ragdoll?.State()[0].Position);
        SceneRagdoll corpse = host.Corpses.All.ShouldHaveSingleItem();

        corpse.Y.ShouldBe(LagCompensated, 1f, "the control: what the server said");
        (float x, float y, float _) = corpse.Stood.ShouldNotBeNull();
        x.ShouldBeInRange(-600f * 0.12f, -1f, "as far behind as he is interpolated");
        y.ShouldBe(0f, 0.1f);
        body.ShouldNotBeNull().Y.ShouldBe(0f, 1f);
        body.Value.X.ShouldBe(x, 600f * SyntheticEffects.Interval * 1.5f, "he has moved a tick at most");
    }

    /// <summary>
    /// The recorder's corpse starts at his own place with his own velocity, and that of one the client no longer sees, or never found, where the
    /// server says and with none (`c_baseplayer.cpp:2688-2691`, `c_tf_player.cpp:795-802`).
    /// </summary>
    [TestCase(true, false, 300f)]
    [TestCase(false, true, 0f)]
    [TestCase(false, false, 0f)]
    public void StartOfTheDead_OfTheRecorderAndOfOneOutOfSight_IsHisPlaceAndVelocityAndNone(bool recorder, bool dormant, float speed)
    {
        ClientEntityList list = new(_ => false) { LocalPlayer = recorder ? 2 : 1 };
        ClientEntity player = list.Create(2);
        player.IsPlayer = true;
        player.IsDormant = dormant;
        player.Velocity[0] = 300f;
        player.Origin[0] = 50f;

        list.StartOfTheDead(2, new ClientFrameClock(10f, 0.1f, 0f)).ShouldBe((dormant ? null : (50f, 0f, 0f), (speed, 0f, 0f)));
        list.StartOfTheDead(null, new ClientFrameClock(10f, 0.1f, 0f)).ShouldBe((null, (0f, 0f, 0f)));

        player.CustomModelOffset = (0f, 0f, 7f);
        (list.StartOfTheDead(2, new ClientFrameClock(10f, 0.1f, 0f)).Stood?.Z ?? 0f).ShouldBe(0f, "no custom model to offset");
        player.CustomModel = "models/bots/skeleton.mdl";
        list.StartOfTheDead(2, new ClientFrameClock(10f, 0.1f, 0f)).Stood.ShouldBe(dormant ? null : (50f, 0f, 7f), "`c_tf_player.cpp:10697-10706`");
    }

    /// <summary>A gib is `COLLISION_GROUP_DEBRIS` and meets a loose prop too, as another gib it does not.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Simulate_AGibThatFallsOnSomething_MovesALoosePropAndNoGib(bool loose)
    {
        ClientPhysicsLevel level = World(Silent());
        IvpRagdollWorld world = level.Environment(SyntheticEffects.Interval);
        RagdollBody shape = level.Model(LoosePropFixture.Can)!.Body!;
        IvpRagdoll below = loose
            ? IvpRagdoll.CreateLoose(world, shape, new Vector3(0f, 0f, LoosePropFixture.Half), Quaternion.Identity)
            : IvpRagdoll.CreateProp(world, shape, [(new Vector3(0f, 0f, LoosePropFixture.Half), Quaternion.Identity)]);
        for (int tick = 0; tick < 100; tick++)
        {
            world.Simulate(SyntheticEffects.Interval);
        }

        Vector3 lay = below.State()[0].Position;
        IvpRagdoll gib = IvpRagdoll.CreateProp(world, shape, [(new Vector3(5f, 0f, 60f), Quaternion.Identity)]);
        for (int tick = 0; tick < 100; tick++)
        {
            world.Simulate(SyntheticEffects.Interval);
        }

        gib.State()[0].Position.Z.ShouldBeLessThan(40f, "the control: it fell");
        (below.State()[0].Position != lay).ShouldBe(loose);
    }

    /// <summary>
    /// D270: a snapshot from before the death, as the corpse strikes, as both slide on and as they lie carries both, and plays on through the
    /// playthrough's places, impacts and scrapes to the bit.
    /// </summary>
    [TestCase(Death - 5)]
    [TestCase(Death + 2)]
    [TestCase(Death + 5)]
    [TestCase(Death + 12)]
    [TestCase(Death + 200)]
    public void FromCheckpoint_WithACorpseAmongTheProps_MovesAllAsThePlaythroughDid(int at)
    {
        List<object> seen = [];
        DemoHost? kept = null;
        using DemoHost played = Played(
            DemoOfADeath(6f, 600f),
            now =>
            {
                if (kept is not null)
                {
                    seen.AddRange(Seen(now));
                }

                kept ??= now.PlaybackTick == at ? now.Checkpoint() : null;
            },
            JointedBodies(),
            Spawn(40f, 10f), Spawn(60f, 10f));

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<object> resumed = [];
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            resumed.AddRange(Seen(again));
        }

        resumed.ShouldBe(seen);
        again.Digest().ShouldBe(played.Digest(), string.Join(Environment.NewLine, GraphDifference.Of(played, again)));
        seen.Count(static one => one is (int, int, Vector3, Quaternion)).ShouldBeGreaterThan(100, "the control: three bodies of the corpse a frame");
        seen.OfType<PhysicsImpactSound>().Any().ShouldBe(at < Death + 100, "the control: they are heard to strike");
    }

    /// <summary>
    /// **What the copier hands on is what it was handed, whole** (review 2, items 2 and 4): a host with a corpse on the move among loose props hashes as
    /// its snapshot does, and as one resumed from that, and as another play of the demo to the same tick, which the machine's own clock took no part in.
    /// The control: one frame on it hashes otherwise.
    /// </summary>
    [Test]
    public void Checkpoint_WithACorpseAmongTheProps_HashesAsItsHost()
    {
        const int At = Death + 5;
        List<string> hashes = [];
        List<string> next = [];

        for (int play = 0; play < 2; play++)
        {
            using DemoHost played = Played(
                DemoOfADeath(6f, 600f),
                now =>
                {
                    if (now.PlaybackTick == At)
                    {
                        ClientPhysics physics = ClientPhysics.Of(now)!;
                        (physics.Corpses.Bodies.Values.Single().Ragdoll!.AnyAwake, physics.Props.Count).ShouldBe((true, 2), "the control");
                        physics.SteppingTicks.ShouldBeGreaterThan(0, "the control: it was timed");
                        DemoHost kept = now.Checkpoint();
                        using DemoHost again = DemoHost.FromCheckpoint(kept);
                        GraphDifference.Of(now, kept).ShouldBeEmpty();
                        GraphDifference.Of(now, again).ShouldBeEmpty();
                        hashes.AddRange([now.Digest(), kept.Digest(), again.Digest()]);
                    }

                    if (now.PlaybackTick == At + 1)
                    {
                        next.Add(now.Digest());
                    }
                },
                JointedBodies(),
                Spawn(40f, 10f), Spawn(60f, 10f));
        }

        hashes.Count.ShouldBe(6);
        hashes.Distinct().ShouldHaveSingleItem();
        next.Distinct().ShouldHaveSingleItem().ShouldNotBe(hashes[0]);
    }

    /// <summary>
    /// **Every snapshot of a play holds its own moment to the end** (B1064), though all but a few keep only what changed since a whole one: each hashes as the
    /// host did when it was taken, and so does a host resumed from it after the last. The control: the map's own objects are in the whole ones alone.
    /// </summary>
    [Test]
    public void Checkpoint_ManyOfOnePlay_HoldEachItsMoment()
    {
        List<(string Hash, DemoHost Kept, bool Whole)> taken = [];
        using DemoHost played = Played(
            DemoOfADeath(6f, 600f),
            now =>
            {
                if (now.PlaybackTick % 9 == 0)
                {
                    string hash = now.Digest();
                    taken.Add((hash, now.Checkpoint(), now.CheckpointIsWhole));
                }
            },
            JointedBodies(),
            Spawn(40f, 10f), Spawn(60f, 10f));

        taken.Count.ShouldBeGreaterThan(50);
        taken.Count(static one => one.Whole).ShouldBeInRange(1, taken.Count / 4, "the control");

        foreach ((string hash, DemoHost kept, _) in taken)
        {
            kept.Digest().ShouldBe(hash);
            using DemoHost again = DemoHost.FromCheckpoint(kept);
            again.Digest().ShouldBe(hash, string.Join(Environment.NewLine, GraphDifference.Of(kept, again)));
        }
    }

    /// <summary>
    /// **A corpse leaves the environment with its entity** (`ClearRagdoll`), after the last tick it is drawn, that of the packet that deletes it.
    /// </summary>
    [Test]
    public void Frame_AfterACorpsesEntityIsGone_HoldsNothingOfIt()
    {
        List<(int Tick, int Units)> held = [];
        using DemoHost host = Played(DemoOfADeath(6f, 0f), now => held.Add((now.PlaybackTick, ClientPhysics.Of(now)!.World!.Simulation.HeldUnits)));

        held.First(static one => one.Units > 0).Tick.ShouldBe(Death);
        held.Last(static one => one.Units > 0).Tick.ShouldBe(Gone);
        ClientPhysics.Of(host)!.Corpses.Count.ShouldBe(0);
    }

    /// <summary>A level begun again makes every corpse again, each at its own place in the list (B1217): one outfit more would be the next man's.</summary>
    [Test]
    public void Frame_ALevelBegunAgain_DressesEachCorpseOnceMore()
    {
        ClientPhysicsLevel level = World(Silent()) with { Corpses = Bodies() };
        List<CorpseOutfit> worn = [];
        using DemoHost host = SyntheticEffects.Played(
            DemoOfADeath(6f, 0f),
            now =>
            {
                if (now.PlaybackTick is Death + 2 or Death + 8)
                {
                    ClientPhysics.Of(now)!.Corpses.Outfits.Count.ShouldBe(now.Corpses.All.Count);
                    worn.Add(ClientPhysics.Of(now)!.Corpses.Outfits[^1]);
                }

                if (now.PlaybackTick == Death + 5)
                {
                    level = level with { };
                }
            },
            () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level) });

        worn.Count.ShouldBe(2);
        worn[1].ShouldNotBeSameAs(worn[0], "the control: it was made again");
    }

    /// <summary>An install that opens after a death: the dead wait for its class table, or for its model files, and are made when it comes (B1217).</summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Frame_AnInstallThatOpensAfterADeath_MakesTheDeadThen(bool classesFirst, bool filesFirst)
    {
        bool open = false;
        CorpseBodies whole = Bodies();
        StudioModelFacts files = new(static _ => null);
        ClientPhysicsLevel level = World(Silent()) with
        {
            Corpses = new CorpseBodies { Geometry = whole.Geometry, ClassModels = () => open || classesFirst ? whole.ClassModels() : null },
        };
        List<(int Dressed, int Held)> seen = [];
        using DemoHost host = SyntheticEffects.Played(
            DemoOfADeath(6f, 0f),
            now =>
            {
                if (now.PlaybackTick is Death + 2 or Death + 8)
                {
                    seen.Add((ClientPhysics.Of(now)!.Corpses.Outfits.Count, ClientPhysics.Of(now)!.Corpses.Count));
                }

                open |= now.PlaybackTick == Death + 5;
            },
            () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level), Install = () => open || filesFirst ? files : null });

        seen.ShouldBe([(0, 0), (1, 1)]);
    }

    /// <summary>
    /// A corpse made in a frame is simulated in it (`cdll_client_int.cpp:2194-2208`), one step: `PhysicsSimulate` has run the environment since the
    /// level began, whoever is in it, and only a fresh one takes two steps in its first (as its first frame does for the props of the level).
    /// </summary>
    [Test]
    public void Frame_TheFrameACorpseIsMade_AlreadyMovesIt()
    {
        List<float> heights = [];
        using DemoHost host = Played(
            DemoOfADeath(200f, 0f),
            now =>
            {
                if (now.PlaybackTick >= Death && ClientPhysics.Of(now)!.Corpses.Root(RagdollProps.FirstCorpseEntityIndex) is { } root)
                {
                    heights.Add(root.Z);
                }
            });

        (200f - heights[0]).ShouldBe(800f * SyntheticEffects.Interval * SyntheticEffects.Interval, 0.02f);
    }

    private readonly Dictionary<DemoHost, float> _farthest = [];

    private static float CanOf(DemoHost host) => ClientProps.Of(host)!.Props[0].Origin.X;

    /// <summary>All a frame's physics leaves for others: places, impacts, scrapes, and who is asleep.</summary>
    private static IEnumerable<object> Seen(DemoHost host)
    {
        ClientPhysics physics = ClientPhysics.Of(host).ShouldNotBeNull();
        return
        [
            .. physics.Props.Props.Select(static prop => (object)(prop.Entity, prop.Origin, prop.Orientation)),
            .. physics.Corpses.Outfits.SelectMany(static made => (SceneProp?[])[made.Body, .. made.Worn, .. made.Pieces.Select(static thrown => thrown.Piece)])
                .Select(static prop => (object)(prop?.EntityIndex, prop?.ModelPath, prop?.Pose.Body, prop?.Pose.Skin, prop?.MaterialOverride)),
            .. physics.Corpses.Bodies.Values.Select(static body => (object)(body.Entity, body.Ragdoll!.AnyAwake, body.Update?.Count)),
            .. physics.Corpses.Bodies.Values.SelectMany(static body =>
                body.Ragdoll!.State().Select((at, bone) => (object)(body.Entity, bone, at.Position, at.Orientation))),
            .. physics.Impacts.Cast<object>(),
            .. physics.Frictions.Cast<object>(),
        ];
    }

    private DemoHost Played(byte[] demo, Action<DemoHost>? eachFrame, params ClientPropSpawn[] spawns) => Played(demo, eachFrame, Bodies(), spawns);

    private DemoHost Played(byte[] demo, Action<DemoHost>? eachFrame, CorpseBodies corpses, params ClientPropSpawn[] spawns)
    {
        ClientPhysicsLevel level = World(Silent(), spawns) with { Corpses = corpses };
        float farthest = float.MinValue;
        DemoHost host = SyntheticEffects.Played(
            demo,
            now =>
            {
                if (ClientPhysics.Of(now) is { } physics)
                {
                    farthest = MathF.Max(farthest, physics.Corpses.Root(RagdollProps.FirstCorpseEntityIndex)?.X ?? farthest);
                    eachFrame?.Invoke(now);
                }
            },
            () => new ClientEntityList(_ => false) { Physics = new ClientPhysics(() => level) });
        _farthest[host] = farthest;
        return host;
    }
}
