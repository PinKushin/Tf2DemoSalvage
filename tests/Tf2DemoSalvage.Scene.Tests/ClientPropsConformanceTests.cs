using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Animation.Tests;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.SdkReference;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The loose props a map leaves to each client, through a host (B1037): `C_PhysPropClientside` (`physpropclientside.cpp`), moved by
/// `CPhysicsSystem::PhysicsSimulate` (`physics.cpp:427-479`) and by what strikes them.
/// </summary>
/// <remarks>
/// <code>
/// physpropclientside.cpp:259   VPhysicsInitNormal( SOLID_VPHYSICS, 0, m_spawnflags &amp; SF_PHYSPROP_START_ASLEEP, … ); :273 EnableMotion( false )
/// physpropclientside.cpp:537   ImpactTrace: a blast's trace times 500 through its middle; else 4000 along the shot at what it struck; 30 for DMG_BULLET, else 50
/// physpropclientside.cpp:368   OnTakeDamage: nothing with no health; at none left, Break
/// c_te_explosion.cpp:62-90     force = magnitude - magnitude / radius * distance, none at 1 or less or behind something; the start 32 lower
/// </code>
/// </remarks>
[TestFixture]
public sealed class ClientPropsConformanceTests
{
    /// <summary>`gpGlobals->interval_per_tick` of these demos.</summary>
    private const float Tick = SyntheticEffects.Interval;

    private const float Half = LoosePropFixture.Half;

    /// <summary>One falls to the floor and lies still there; one put to sleep hangs, and one whose motion is off.</summary>
    [Test]
    public void Frame_PropsAboveAFloor_FallUnlessTheMapSaysOtherwise()
    {
        List<bool> moving = [];
        using DemoHost host = Played(
            (props, _) => moving.Add(props.Moving),
            Spawn(0f, 40f), Spawn(100f, 40f, MapClientProps.StartAsleep), Spawn(200f, 40f, MapClientProps.MotionDisabled));

        ClientProps after = ClientProps.Of(host).ShouldNotBeNull();
        after.Props[0].Origin.Z.ShouldBeInRange(Half, Half + 0.6f, "on the floor, by the gap IVP leaves two things at rest");
        after.Props[1].Origin.Z.ShouldBe(40f, "asleep, and nothing has touched it");
        after.Props[2].Origin.Z.ShouldBe(40f);

        moving[0].ShouldBeTrue("the control");
        moving[^1].ShouldBeFalse("and the physics is let go");
        moving.LastIndexOf(true).ShouldBeLessThan(200, "IVP's rest check puts it to sleep");
    }

    /// <summary>`Simulate( frametime )` under 800 a second a second, from rest: the first frame, which IVP starts a step ahead.</summary>
    [Test]
    public void Frame_AFallingProp_FallsAsTheClientsGravityHasIt()
    {
        List<float> heights = [];
        using DemoHost host = Played((props, _) => heights.Add(props.Props[0].Origin.Z), Spawn(0f, 400f));

        // 30 frames on, half a second at most, the drag of one this small under a unit.
        float seconds = 30 * Tick;
        (heights[0] - heights[30]).ShouldBe((400f * seconds * seconds) + (800f * seconds * Tick), 12f);
    }

    /// <summary>
    /// A swing at one that lies still, through the shots' own trace: the mark is on it, the push 4000 kg·in/s along the swing, so 400 a second for ten
    /// kilograms, and it lies still again elsewhere.
    /// </summary>
    [Test]
    public void Smack_AtAPropThatLiesStill_MarksItAndSendsItAlongTheSwing()
    {
        Vector3 struck = default;
        List<Vector3> places = [];
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 250)
                {
                    props.Moving.ShouldBeFalse("the control: it lies still");
                    struck = props.Props[0].Origin;
                    Swing(now, struck.Z);
                }

                if (now.PlaybackTick > 250)
                {
                    places.Add(props.Props[0].Origin);
                }
            },
            Spawn(40f, 10f));

        ShotImpact impact = DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem();
        impact.Solid.ShouldNotBeNull().Entity.ShouldBe(ClientProps.FirstEntityIndex);
        impact.End.X.ShouldBeInRange(struck.X - (Half * 1.5f), struck.X - (Half / 2f), "its near side, however it came to lie");

        // Two frames in, two steps' move at 400 a second, less what the floor takes.
        (places[1].X - struck.X).ShouldBeInRange(10f, 2f * 400f * Tick);
        places[^1].X.ShouldBeGreaterThan(struck.X + 10f);
        places[^1].Z.ShouldBeInRange(Half, Half + 0.6f);
        ClientProps.Of(host)!.Moving.ShouldBeFalse();
    }

    /// <summary>
    /// D270: a snapshot taken as one falls, or as it tumbles from a blow, or while all lie still, carries no environment, and plays on through the
    /// playthrough's places to the bit.
    /// </summary>
    [TestCase(5, 0)]
    [TestCase(200, 0)]
    [TestCase(255, 0)]
    [TestCase(200, 1)]
    [TestCase(255, 1)]
    public void FromCheckpoint_AtAnyMoment_MovesThemAsThePlaythroughDid(int at, int health)
    {
        List<(int Tick, Vector3 Origin, Quaternion Turn)> places = [];
        List<(int Tick, PhysicsImpactSound Sound)> heard = [];
        DemoHost? kept = null;
        void Struck(ClientProps props, DemoHost now)
        {
            if (now.PlaybackTick is 250 or 400)
            {
                Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
            }
        }

        using DemoHost played = Played(
            (props, now) =>
            {
                Struck(props, now);
                if (kept is not null)
                {
                    places.AddRange(props.Props.Select(prop => (now.PlaybackTick, prop.Origin, prop.Orientation)));
                    heard.AddRange(props.Impacts.Select(sound => (now.PlaybackTick, sound)));
                }

                kept ??= now.PlaybackTick == at ? now.Checkpoint() : null;
            },
            Spawn(40f, 30f) with { Settings = new PropSettings { Health = health, PhysicsMode = MapClientProps.Clientside } }, Spawn(44f, 45f));

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<(int Tick, Vector3 Origin, Quaternion Turn)> resumed = [];
        List<(int Tick, PhysicsImpactSound Sound)> reheard = [];
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            ClientProps props = ClientProps.Of(again).ShouldNotBeNull();
            Struck(props, again);
            resumed.AddRange(props.Props.Select(prop => (again.PlaybackTick, prop.Origin, prop.Orientation)));
            reheard.AddRange(props.Impacts.Select(sound => (again.PlaybackTick, sound)));
        }

        resumed.ShouldBe(places);
        reheard.ShouldBe(heard);
        (at > 5 || heard.Count > 0).ShouldBeTrue("the control: they are heard to land");
        places.Select(static place => place.Origin).Distinct().Count().ShouldBeGreaterThan(20, "the control: they moved");
    }

    /// <summary>
    /// One struck too often to lie still outlives its environment, which gives way to another after 30 seconds, 2000 ticks: it slides on through the
    /// change as it was going, and a snapshot from after it plays on as the playthrough did.
    /// </summary>
    [Test]
    public void Frame_AfterHalfAMinuteOfMoving_GoesOnInAFreshEnvironmentAsItWas()
    {
        static void Struck(ClientProps props, DemoHost now)
        {
            // As often as it comes to a stop, and too soon for it to sleep.
            if (now.PlaybackTick % 55 == 10)
            {
                Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
            }
        }

        List<(int Tick, Vector3 Origin)> places = [];
        DemoHost? kept = null;
        using DemoHost played = Played(
            (props, now) =>
            {
                props.Moving.ShouldBeTrue("the control: it never lies still");
                Struck(props, now);
                places.Add((now.PlaybackTick, props.Props[0].Origin));
                kept ??= now.PlaybackTick == 2030 ? now.Checkpoint() : null;
            },
            Demo(2060, []), Spawn(-3000f, 4f));

        // Struck at 1990, and so well under way.
        Vector3[] slide = [.. places.Where(static one => one.Tick is >= 1993 and <= 2010).Select(static one => one.Origin)];
        (slide[^1].X - slide[0].X).ShouldBeGreaterThan(40f, "the control: it is moving");
        for (int index = 2; index < slide.Length; index++)
        {
            (slide[index] - slide[index - 1]).Length().ShouldBe((slide[index - 1] - slide[index - 2]).Length(), 1f);
        }

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<(int Tick, Vector3 Origin)> resumed = [];
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            ClientProps props = ClientProps.Of(again).ShouldNotBeNull();
            Struck(props, again);
            resumed.Add((again.PlaybackTick, props.Props[0].Origin));
        }

        resumed.ShouldBe(places.Where(static one => one.Tick > 2030));
    }

    /// <summary>`OnTakeDamage` and `Break`: a can of 60 stands one swing's 50 and not two, and its `break` pieces burst from it at 100.</summary>
    [TestCase(1, 1)]
    [TestCase(2, 2)]
    public void Smack_AtAPropWithHealth_BreaksItAtNone(int swings, int left)
    {
        IReadOnlyList<LooseProp> after = [];
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick >= 250 && now.PlaybackTick < 250 + swings && props.Props[0].Model == Can)
                {
                    Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
                    after = [.. props.Props];
                }
            },
            Spawn(40f, 10f) with { Settings = new PropSettings { Health = 60, PhysicsMode = 3 } });

        after.Count.ShouldBe(left);
        after.ShouldAllBe(prop => prop.Model == (swings == 1 ? Can : Shard));
        after.ShouldAllBe(prop => prop.Debris == (swings == 2));
    }

    /// <summary>`m_iHealth == 0` is `DAMAGE_NO` (`:358-361`): what has none never breaks.</summary>
    [Test]
    public void Smack_AtAPropWithNoHealth_NeverBreaksIt()
    {
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick is >= 250 and < 255)
                {
                    Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
                }
            },
            Spawn(40f, 10f));

        ClientProps.Of(host).ShouldNotBeNull().Props.ShouldHaveSingleItem().Model.ShouldBe(Can);
        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Count.ShouldBe(5, "the control");
    }

    /// <summary>
    /// `ClientThink` (`:404-427`): a piece of 1 second's `fadetime` is whole for it, fades over the next, and is gone; `RenderAlpha` is the last's share.
    /// </summary>
    [Test]
    public void Fill_AFadingPiece_IsWholeThenFadesForASecondAndIsGone()
    {
        List<(int Tick, byte Alpha)> seen = [];
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 250)
                {
                    Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
                }

                List<SceneProp> drawn = [];
                props.Fill(drawn, now.CurTime);
                seen.AddRange(drawn.Where(static prop => prop.ModelPath == Shard).Take(1).Select(prop => (now.PlaybackTick, prop.Pose.RenderAlpha)));
            },
            Spawn(40f, 10f) with { Settings = new PropSettings { Health = 1, PhysicsMode = 3 } });

        int second = (int)MathF.Round(1f / Tick);
        seen[0].ShouldBe((250, (byte)255));
        seen.Last(static one => one.Alpha == 255).Tick.ShouldBeInRange(250 + second - 2, 250 + second + 2);
        seen.Single(one => one.Tick == 250 + second + (second / 2)).Alpha.ShouldBeInRange((byte)120, (byte)136);
        seen[^1].Tick.ShouldBeInRange(250 + (2 * second) - 2, 250 + (2 * second) + 2);
        ClientProps.Of(host).ShouldNotBeNull().Props.ShouldBeEmpty();
    }

    /// <summary>With no `break` block, `breakable_count` of the section its `prop_data` names (`props_shared.cpp:1096-1200`).</summary>
    [Test]
    public void Smack_AtAPropWithNoPiecesOfItsOwn_BreaksItIntoItsKindsPieces()
    {
        int most = 0;
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 250)
                {
                    Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
                    most = props.Props.Count(static prop => prop.Model == Sliver);
                }
            },
            Spawn(40f, 10f) with
            {
                Model = Sliver,
                Settings = new PropSettings { Health = 1, PhysicsMode = 3, BreakableModel = "Glass", BreakableCount = 3, MaxBreakableSize = 0 },
            });

        most.ShouldBe(3);
    }

    /// <summary>
    /// `CRagdollExplosionEnumerator`: 200 at the middle and none at 400 away is 100 halfway, whose push is 500 times it and 32 up; and none for one the
    /// blast does not see, or at its edge.
    /// </summary>
    [TestCase(200f, true, true)]
    [TestCase(200f, false, false)]
    [TestCase(399f, true, false)]
    public void Blast_WithinItsRadius_ThrowsWhatItSees(float away, bool sees, bool thrown)
    {
        Vector3 before = default;
        Vector3 after = default;
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 250)
                {
                    before = props.Props[0].Origin;
                    props.Blast(now, before - new Vector3(away, 0f, 0f), 400, 200, (_, _, _) => sees);
                }

                if (now.PlaybackTick == 252)
                {
                    after = props.Props[0].Origin;
                }
            },
            Spawn(0f, 10f));

        if (thrown)
        {
            // 100 · 500 / 10 is past the environment's 2000 a second, so it goes at that: two steps of it by the second frame, a third as far up as on.
            (after - before).Length().ShouldBe(2 * 2000f * Tick, 4f);
            ((after - before).Z / (after - before).X).ShouldBe(0.32f, 0.05f);
        }
        else
        {
            after.ShouldBe(before);
        }
    }

    /// <summary>
    /// What the server sends that moves one (`fx_impact.cpp:74-97, 109-132`; `tf_fx_impacts.cpp:35-51`; `c_te_explosion.cpp:166-174`): a shot past it that
    /// struck a player or the world, unless `ImpactCallback` refuses it for his team; one lost in water; and an `env_explosion`, never a rocket's.
    /// </summary>
    [TestCase("CTEEffectDispatch", 1, Swinger, 2 | 4096, 40f, true, TestName = "a shot at a player")]
    [TestCase("CTEEffectDispatch", 1, Swinger, Red, 40f, false, TestName = "a shot at a player of the team it names")]
    [TestCase("CTEEffectDispatch", 1, 0, 2, 40f, true, TestName = "a shot at the world")]
    [TestCase("CTEEffectDispatch", 1, 0, 2, 4f, false, TestName = "a shot that ends short of it")]
    [TestCase("CTEEffectDispatch", 2, 0, 2, 40f, true, TestName = "a shot lost in water")]
    [TestCase("CTEEffectDispatch", 0, 0, 2, 40f, false, TestName = "another effect")]
    [TestCase("CTEExplosion", 0, 0, 0, 0f, true, TestName = "an env_explosion")]
    [TestCase("CTETFExplosion", 0, 0, 0, 0f, false, TestName = "a rocket's explosion")]
    public void Receive_AnEffectOfTheServers_MovesWhatItReaches(string className, int name, int struck, int damage, float reach, bool moved)
    {
        // From 20 short of it to so far past that, at half its height.
        (string, float)[] line = className == "CTEEffectDispatch"
            ? [("m_vStart[0]", 20f), ("m_vStart[2]", Half), ("m_vOrigin[0]", 20f + reach), ("m_vOrigin[2]", Half)]
            : [("m_vecOrigin[0]", 20f), ("m_vecOrigin[2]", Half)];
        (string, int)[] numbers = className switch
        {
            "CTEEffectDispatch" => [("m_iEffectName", name), ("entindex", struck), ("m_nDamageType", damage)],
            "CTEExplosion" => [("m_nRadius", 200), ("m_nMagnitude", 100)],
            _ => [("m_iWeaponID", 0)],
        };
        SyntheticEffects.Effect effect = new(
            300, className,
            line.Select(static one => (one.Item1, PropertyValue.FromFloat(one.Item2))).Concat(numbers.Select(static one => (one.Item1, PropertyValue.FromInt(one.Item2))))
                .ToDictionary(static one => one.Item1, static one => one.Item2, StringComparer.Ordinal));
        Vector3 before = default;
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 290)
                {
                    props.Moving.ShouldBeFalse("the control: it lies still");
                    before = props.Props[0].Origin;
                }
            },
            Demo(effect), Spawn(40f, 10f));

        float went = ClientProps.Of(host).ShouldNotBeNull().Props[0].Origin.X - before.X;
        (went > 5f).ShouldBe(moved, string.Create(CultureInfo.InvariantCulture, $"it went {went}"));
    }

    /// <summary>Two that lie apart: the struck one wakes the one it runs into.</summary>
    [Test]
    public void Smack_AtOneThatRunsIntoAnother_WakesAndMovesThatToo()
    {
        Vector3 before = default;
        using DemoHost host = Played(
            (props, now) =>
            {
                if (now.PlaybackTick == 250)
                {
                    before = props.Props[1].Origin;
                    Swing(now, props.Props[0].Origin.Z, props.Props[0].Origin);
                }
            },
            Spawn(40f, 10f), Spawn(55f, 10f));

        (ClientProps.Of(host).ShouldNotBeNull().Props[1].Origin.X - before.X).ShouldBeGreaterThan(5f);
        before.X.ShouldBe(55f, 1f, "the control: it lay where it fell");
    }

    /// <summary>What a trace meets: `SOLID_VPHYSICS` in `COLLISION_GROUP_PUSHAWAY` (`:316`), a piece in `COLLISION_GROUP_DEBRIS` (`:752-754`).</summary>
    [Test]
    public void SolidsInto_AProp_IsItsModelsBoxInItsGroup()
    {
        using DemoHost host = Played(static (_, _) => { }, Spawn(0f, 10f));
        List<SceneProp> solids = [];
        ClientProps.Of(host).ShouldNotBeNull().SolidsInto(solids);

        SceneCollision box = solids.ShouldHaveSingleItem().Collision.ShouldNotBeNull();
        (box.SolidType, box.CollisionGroup, box.IsMet).ShouldBe((6, 17, true));
        box.Maxs.X.ShouldBe(Half, 0.01f);
    }

    /// <summary>
    /// TF2's own map, archives and physics end to end: itemtest leaves one prop to the client, the cone by its exit, and it stands where the map puts it,
    /// upright, on the floor, asleep within two seconds. TF2's pictures of the map have it standing there.
    /// </summary>
    [Test]
    public void Frame_OnTf2sItemtest_StandsTheConeByTheExit()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/itemtest.bsp"));
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);
        ClientPropWorld world = ClientPropWorld.Of(
            map, IvpMapWorld.CollideOf(map, game, NullLogger.Instance), game.Archives.Read, game.Surfaces, conVar: null, NullLogger.Instance);
        List<bool> moving = [];
        using DemoHost host = SyntheticEffects.Played(
            Demo(), now => moving.Add(ClientProps.Of(now)?.Moving ?? false),
            () => new ClientEntityList(_ => false) { LooseProps = new ClientProps(() => world) });

        LooseProp cone = ClientProps.Of(host).ShouldNotBeNull().Props.ShouldHaveSingleItem();
        cone.Model.ShouldBe("models/props_gameplay/orange_cone001.mdl");
        Vector3.Distance(cone.Origin, new Vector3(596.94f, -565.52f, -191.75f)).ShouldBeLessThan(0.5f);
        Vector3.Transform(Vector3.UnitZ, cone.Orientation).Z.ShouldBeGreaterThan(0.999f);
        moving.LastIndexOf(true).ShouldBeInRange(1, 133);
    }

    /// <summary>`RecreateAll` runs once a level, with whatever map there is by then; before one there are none.</summary>
    [Test]
    public void Frame_BeforeAMap_MakesNoneUntilThereIsOne()
    {
        ClientPropWorld world = World(Silent(), Spawn(0f, 10f));
        int asked = 0;
        List<int> counts = [];
        using DemoHost host = SyntheticEffects.Played(
            Demo(), now => counts.Add(ClientProps.Of(now)?.Props.Count ?? -1),
            () => new ClientEntityList(_ => false) { LooseProps = new ClientProps(() => asked++ < 3 ? null : world) });

        counts.Take(3).ShouldAllBe(static count => count == 0);
        counts[^1].ShouldBe(1);
    }

    /// <summary>A swing of the red player's along x from 30 short of a place.</summary>
    private static void Swing(DemoHost host, float height, Vector3? at = null)
    {
        Vector3 toward = at ?? new Vector3(40f, 0f, height);
        host.Entities!.TempEntities!.Smack(
            host, new OwnSmack(Swinger, Red, Weapon: 30, new Vector3(toward.X - 30f, toward.Y, height), Vector3.UnitX, Range: 48f, HalfExtent: 18f));
    }

    private static DemoHost Played(Action<ClientProps, DemoHost> eachFrame, params ClientPropSpawn[] spawns) => Played(eachFrame, Demo(), spawns);

    private static DemoHost Played(Action<ClientProps, DemoHost> eachFrame, byte[] demo, params ClientPropSpawn[] spawns)
    {
        ClientPropWorld world = World(Silent(), spawns);
        ShotWorld shots = new(
            new MapLevel(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], [])),
            new HitscanTracers(static _ => null), [])
        {
            Collide = static _ => new IvpStaticPropCollide(Box, "default"),
        };

        return SyntheticEffects.Played(
            demo,
            host =>
            {
                if (ClientProps.Of(host) is { } props)
                {
                    eachFrame(props, host);
                }
            },
            () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(() => shots, static () => DemoAppearance.None),
                LooseProps = new ClientProps(() => world),
            });
    }

    private static readonly PhysicsLedgeTree Box = IvpTestSurface.Boxes((Vector3.Zero, new Vector3(0.1f)));
}
