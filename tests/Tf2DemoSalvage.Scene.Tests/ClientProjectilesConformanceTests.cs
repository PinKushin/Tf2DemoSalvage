using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The projectiles the client flies itself (B1032): `CTempEnts::ClientProjectile` (`c_te_legacytempents.cpp:1187-1228`), `C_LocalTempEntity::Frame`
/// (`:295-625`), and the callbacks that make them (`tf_projectile_base.cpp:304-377`, `tf_projectile_nail.cpp:80-142`,
/// `tf_projectile_energy_ring.cpp:387-441`).
/// </summary>
/// <remarks>
/// <code>
/// tf_projectile_nail.cpp:42      SYRINGE_GRAVITY 0.3f, times 800 as m_vecTempEntAcceleration = (0, 0, -240)
/// c_te_legacytempents.cpp:305    velocity += acceleration * frametime; :343 origin += velocity * frametime; :375 ALIGNTOMOTION: VectorAngles( velocity )
/// :398                           FAST: if ( m_iLastCollisionFrame + 5 > framecount ) no trace; else from m_vLastCollisionOrigin unless it is zero
/// :425                           COLLIDEPROPS: not a dynamic prop, a door or the world → return true
/// :530                           COLLIDEKILL: die = curtime; :536 ATTACHTOTARGET: the world but the sky stops it and its traces, anything else kills it
/// </code>
/// </remarks>
public sealed class ClientProjectilesConformanceTests
{
    private const float FrameTime = 0.015f;
    private const int Medic = 1, Other = 2, Gun = 30, Red = 2, Blue = 3;
    private const int Model = 2;
    private const int Critical = 1 << 20;
    private const int Following = 1;

    private static ThrownShell Shot(Vector3 velocity, ProjectileFlight flight, float die = 100f) => new()
    {
        Index = 0,
        Owner = null,
        Model = "models/syringe.mdl",
        Tick = 1,
        Die = die,
        Origin = new Vector3(10f, 0f, 50f),
        Velocity = velocity,
        Flight = flight,
    };

    private static ProjectileFlight Flight(bool fast = true, bool propsOnly = false, bool kills = false) => new()
    {
        Born = default,
        Shooter = Medic,
        Fast = fast,
        PropsOnly = propsOnly,
        Kills = kills,
        Acceleration = new Vector3(0f, 0f, -240f),
    };

    /// <summary>A wall across +x.</summary>
    private static Func<Vector3, Vector3, MeleeHit?> Wall(float x) => (from, to) =>
        from.X < x && to.X >= x
            ? new MeleeHit(Vector3.Lerp(from, to, (x - from.X) / (to.X - from.X)), to, null, null, new BspTrace(0.5f, 0, (-1f, 0f, 0f), false), -Vector3.UnitX)
            : null;

    [Test]
    public void Fly_InTheAir_FallsFirstAndThenMovesFacingItsWay()
    {
        ProjectileFlight flight = Flight();
        ThrownShell shot = Shot(new Vector3(1000f, 0f, 0f), flight);

        ClientShells.Fly(shot, flight, FrameTime, 1f, frame: 100, static (_, _) => null, static _ => ClientShells.Met.World).ShouldBeNull();

        shot.Velocity.Z.ShouldBe(-3.6f, 0.0001f);
        shot.Origin.X.ShouldBe(25f, 0.0001f);
        shot.Origin.Z.ShouldBe(49.946f, 0.0001f, "the new velocity moves it, where a shell's old one does");
        shot.Angles.X.ShouldBe(0.2063f, 0.001f, "down by atan( 3.6 / 1000 )");
    }

    /// <summary>A wall at 20 and 15 units a frame: past it for the frames it does not look, and back on it at the one it does.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Fly_AtAWall_LooksEveryFifthFrameFromWhereItLastLooked(bool fast)
    {
        float[] places = fast ? [25f, 40f, 55f, 70f, 85f, 20f] : [20f, 20f, 20f, 20f, 20f, 20f];
        ProjectileFlight flight = Flight(fast);
        flight.Acceleration = Vector3.Zero;
        ThrownShell shot = Shot(new Vector3(1000f, 0f, 0f), flight);
        int looks = 0;
        List<float> at = [];
        flight.LastTraced = fast ? 99 : 0;
        flight.LastEnd = shot.Origin;

        for (int frame = 99; frame < 99 + places.Length; frame++)
        {
            ClientShells.Fly(
                shot, flight, FrameTime, 1f, frame,
                (from, to) =>
                {
                    looks++;
                    return Wall(20f)(from, to);
                },
                static _ => ClientShells.Met.World);
            at.Add(MathF.Round(shot.Origin.X, 3));
        }

        at.ShouldBe(places);
        looks.ShouldBe(1, "stuck, it looks no more");
    }

    [Test]
    public void Fly_FromTheMapsOrigin_LooksFromItsLastPlace()
    {
        ProjectileFlight flight = Flight();
        ThrownShell shot = Shot(new Vector3(1000f, 0f, 0f), flight);
        Vector3 asked = default;

        ClientShells.Fly(
            shot, flight, FrameTime, 1f, frame: 100,
            (from, _) =>
            {
                asked = from;
                return null;
            },
            static _ => ClientShells.Met.World);

        asked.ShouldBe(new Vector3(10f, 0f, 50f));
        (flight.LastTraced, flight.LastEnd).ShouldBe((100, shot.Origin));
    }

    [TestCase((int)ClientShells.Met.World, true)]
    [TestCase((int)ClientShells.Met.Sky, false)]
    [TestCase((int)ClientShells.Met.DoorOrProp, false)]
    [TestCase((int)ClientShells.Met.Other, false)]
    public void Fly_Stopped_SticksInTheWorldAloneAndDiesOnTheRest(int met, bool sticks)
    {
        ClientShells.Met kind = (ClientShells.Met)met;
        ProjectileFlight flight = Flight();
        ThrownShell shot = Shot(new Vector3(1000f, 0f, 0f), flight);

        (Vector3 From, MeleeHit Hit) stopped = ClientShells.Fly(shot, flight, FrameTime, 1f, 100, Wall(20f), _ => kind).ShouldNotBeNull();

        stopped.From.ShouldBe(new Vector3(10f, 0f, 50f));
        shot.Origin.X.ShouldBe(20f, 0.001f);
        shot.Die.ShouldBe(sticks ? 100f : 1f);
        flight.Collides.ShouldBe(!sticks);
        (shot.Velocity == Vector3.Zero && flight.Acceleration == Vector3.Zero).ShouldBe(sticks);

        float faced = shot.Angles.X;
        ClientShells.Fly(shot, flight, FrameTime, 1f, 101, Wall(20f), _ => kind).ShouldBeNull();
        shot.Angles.X.ShouldBe(faced, 0.3f, "standing still turns it no more");
    }

    /// <summary>The Bison's ring: past a man and a building, and gone on a wall, a door or a prop.</summary>
    [TestCase((int)ClientShells.Met.Other, false)]
    [TestCase((int)ClientShells.Met.World, true)]
    [TestCase((int)ClientShells.Met.DoorOrProp, true)]
    public void Fly_OneThatCollidesWithProps_PassesAMan(int met, bool stops)
    {
        ClientShells.Met kind = (ClientShells.Met)met;
        ProjectileFlight flight = Flight(fast: false, propsOnly: true, kills: true);
        ThrownShell shot = Shot(new Vector3(1000f, 0f, 0f), flight);

        (ClientShells.Fly(shot, flight, FrameTime, 1f, 100, Wall(20f), _ => kind) is not null).ShouldBe(stops);

        shot.Origin.X.ShouldBe(stops ? 20f : 25f, 0.001f);
        shot.Die.ShouldBe(stops ? 1f : 100f);
    }

    /// <summary>
    /// `GetProjectileFireSetup` (`tf_weaponbase.cpp:5745-5809`): from 16 forward, 6 right and 8 down of the eye, at what a line of 2000 meets; one
    /// that met something within a tenth of it is as if it had met nothing.
    /// </summary>
    [TestCase(1000f, 1000f)]
    [TestCase(150f, 2000f)]
    [TestCase(null, 2000f)]
    public void Aim_ASyringe_GoesFromBesideTheEyeToWhatHeLooksAt(float? wall, float at)
    {
        OwnSyringe own = new(Medic, Red, 100, 1f, new Vector3(0f, 0f, 68f), Vector3.Zero, new Vector3(16f, 6f, -8f), default, false);

        (Vector3 from, Vector3 velocity) = ClientShells.Aim(own, wall is { } x ? Wall(x) : null);

        from.ShouldBe(new Vector3(16f, -6f, 60f));
        Vector3 expected = 1000f * Vector3.Normalize(new Vector3(at, 0f, 68f) - from);
        Vector3.Distance(velocity, expected).ShouldBeLessThan(0.01f);
    }

    [Test]
    public void Aim_WithItsSpread_TurnsByIt()
    {
        OwnSyringe own = new(Medic, Red, 100, 1f, Vector3.Zero, Vector3.Zero, Vector3.Zero, (1f, -1.5f), false);

        Vector3 velocity = ClientShells.Aim(own, null).Velocity;

        (MathF.Asin(-velocity.Z / 1000f) * 180f / MathF.PI).ShouldBe(1f, 0.001f);
        (MathF.Atan2(velocity.Y, velocity.X) * 180f / MathF.PI).ShouldBe(-1.5f, 0.001f);
    }

    /// <summary>A syringe off the wire, its shooter and one man on its way, on the frame it fires and after.</summary>
    [TestCase(Red, 0, "nailtrails_medic_red", 0)]
    [TestCase(Blue, 0, "nailtrails_medic_blue", 1)]
    [TestCase(Red, Critical, "nailtrails_medic_red_crit", 0)]
    [TestCase(Blue, Critical, "nailtrails_medic_blue_crit", 1)]
    public void Frame_ASyringesDispatch_FliesWithItsTeamsTrail(int team, int damage, string trail, int skin)
    {
        List<(int Tick, ThrownShell Shell, Vector3 At)> seen = [];
        using DemoHost host = Played(
            [Syringe(damage: damage)],
            (shells, now) => seen.AddRange(shells.Shells.Select(shell => (now.PlaybackTick, shell, shell.Origin))),
            Standing(Medic, 0f, team));

        SceneEffectDispatch made = host.Effects.Dispatches.Created.ShouldHaveSingleItem();
        (made.System, made.Entity, made.DamageType, made.Tick).ShouldBe((trail, ClientShells.FirstShellEntityIndex, Following, seen[0].Tick));
        ThrownShell shell = seen[0].Shell;
        (shell.Model, shell.Owner, shell.Skin, shell.Tick).ShouldBe(("models/solid.mdl", null, skin, seen[0].Tick));
        seen[0].At.X.ShouldBe(15f, 0.01f, "moved in the frame it was made in");
        seen[1].At.X.ShouldBe(30f, 0.01f);
        host.Effects.Dispatches.CreatedStops.ShouldHaveSingleItem().ShouldBe(seen[^1].Tick + 1, "freed a second on, `m_fFlags`");
        (seen[^1].Tick - seen[0].Tick).ShouldBeInRange(65, 68);
    }

    [Test]
    public void Frame_ASyringeAtAMan_StopsOnHisBoxAndMarksHimForHisTeam()
    {
        using DemoHost host = Played([Syringe()], static (_, _) => { }, Standing(Medic, 0f, Red), Standing(Other, 300f, Blue));

        ShotImpact impact = DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem();
        (impact.Struck, impact.Shooter, impact.Team, impact.DamageType, impact.FromServer).ShouldBe((Other, Medic, Red, Red, false));
        impact.End.X.ShouldBe(276f, 0.01f, "his box's near side, 24 before him");
        impact.Tick.ShouldBe(host.Effects.Dispatches.CreatedStops.ShouldHaveSingleItem().ShouldNotBeNull(), "and its trail ends there");
        ClientShells.Of(host).ShouldNotBeNull().Shells.ShouldBeEmpty("nothing sticks in a man");
    }

    /// <summary>
    /// D270: a snapshot taken with one in the air, played on, flies it through the same places to the same mark, on the same frames; and
    /// playing on from it leaves the snapshot's own where it was.
    /// </summary>
    [Test]
    public void FromCheckpoint_WithASyringeInTheAir_FliesItAsThePlaythroughDid()
    {
        List<(int Tick, Vector3 At, Vector3 Velocity)> places = [];
        DemoHost? kept = null;
        using DemoHost played = Played(
            [Syringe()],
            (shells, now) =>
            {
                places.AddRange(shells.Shells.Select(shell => (now.PlaybackTick, shell.Origin, shell.Velocity)));
                kept ??= places.Count == 7 ? now.Checkpoint() : null;
            },
            Standing(Medic, 0f, Red), Standing(Other, 300f, Blue));

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<(int Tick, Vector3 At, Vector3 Velocity)> resumed = [];
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            resumed.AddRange(ClientShells.Of(again)!.Shells.Select(shell => (again.PlaybackTick, shell.Origin, shell.Velocity)));
        }

        resumed.ShouldBe(places.Skip(7));
        resumed.ShouldNotBeEmpty("the control: it was in the air");
        DemoMoments.ShotsOf(again)!.Impacts.ShouldBe(DemoMoments.ShotsOf(played)!.Impacts);
        again.Effects.Dispatches.CreatedStops.ShouldBe(played.Effects.Dispatches.CreatedStops);
        ClientShells.Of(kept)!.Shells.ShouldHaveSingleItem().Origin.ShouldBe(places[6].At);
    }

    /// <summary>`if ( !pEnt || pEnt->IsDormant() ) return NULL`, and a callback that asks for a player.</summary>
    [TestCase(Other)]
    [TestCase(0)]
    public void Frame_ASyringeOfNobodyHere_IsNotMade(int entity)
    {
        using DemoHost host = Played([Syringe(entity: entity)], static (_, _) => { }, Standing(Medic, 0f, Red));

        host.Effects.Dispatches.Created.ShouldBeEmpty();
        ClientShells.Of(host).ShouldNotBeNull().Refusals.Values.Sum().ShouldBe(1, "the control: it was asked for");
    }

    /// <summary>
    /// `CreateClientSideEnergyRing`: by the gun, whose owner is a player; its two colors in points 9 and 10; no model to see. The Bison's passes
    /// the man the Pomson's stops on, whose impact has no team.
    /// </summary>
    [TestCase("ClientProjectile_EnergyRing", 0, "drg_bison_projectile", 0)]
    [TestCase("ClientProjectile_EnergyRing", Critical, "drg_bison_projectile_crit", 0)]
    [TestCase("ClientProjectile_EnergyRingPomson", 0, "drg_pomson_projectile", 1)]
    [TestCase("ClientProjectile_EnergyRingPomson", Critical, "drg_pomson_projectile_crit", 1)]
    public void Frame_AnOldDemosRing_FliesUnseenWithItsColors(string effect, int damage, string trail, int impacts)
    {
        List<SceneProp> props = [];
        int flying = 0;
        using DemoHost host = Played(
            [Syringe(entity: Gun, damage: damage, effect: effect)],
            (shells, now) =>
            {
                flying += shells.Shells.Count;
                shells.Fill(props, now.CurTime);
            },
            Standing(Medic, 0f, Red), Standing(Other, 300f, Blue), Weapon());

        flying.ShouldBeGreaterThan(0, "the control");
        props.ShouldBeEmpty("`kRenderNone`");
        SceneEffectDispatch made = host.Effects.Dispatches.Created.ShouldHaveSingleItem();
        (made.System, made.CustomColours, made.ColourOne, made.ColourTwo).ShouldBe((trail, true, (0.1f, 0.2f, 0.3f), (0.4f, 0.5f, 0.6f)));
        IReadOnlyList<ShotImpact> struck = DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts;
        struck.Select(static impact => (impact.Struck, impact.DamageType)).ShouldBe(Enumerable.Repeat(((int?)Other, 0), impacts));
    }

    [Test]
    public void WeaponPoint_AGunInHisHand_IsItsMuzzleWhereHeStands()
    {
        PropModels.ModelFrames gun = Boned("root") with { Attachments = [new StudioAttachment("muzzle", 0u, 0, [1f, 0f, 0f, 20f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 40f])] };
        HostBodies bodies = new(path => path == "models/gun.mdl" ? gun : Boned("root"));
        ShotPoses poses = new([new ScenePlayer { EntityIndex = Other, X = 100f, Y = 200f, Z = 300f, PlayerClass = 5, Team = Red, Drawn = true }], new StubAppearance(), 1d)
        {
            Equipment = [new SceneProp(Gun, "models/gun.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: Other) { BoneMerged = true }],
        };

        bodies.WeaponPoint(poses, Other, Gun, "muzzle").ShouldNotBeNull().At.ShouldBe(new Vector3(120f, 200f, 340f));
        bodies.WeaponPoint(poses, Other, Gun, "no_such").ShouldBeNull();
        bodies.WeaponPoint(poses, Other, 99, "muzzle").ShouldBeNull();
        ShotPoses unknown = poses with { Players = [poses.Players[0] with { Drawn = false }] };
        bodies.WeaponPoint(unknown, Other, Gun, "muzzle").ShouldBeNull("a holder with no model: alone the gun is at the map's origin");
    }

    private static PropModels.ModelFrames Boned(string bone) =>
        new(
            [[new PropVertex(0f, 0f, 0f, 0f, 0f, 3), new PropVertex(1f, 0f, 0f, 0f, 0f, 3), new PropVertex(0f, 1f, 0f, 0f, 0f, 3)]],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones(bone));

    private static SyntheticEffects.Placed Standing(int entity, float x, int team) =>
        new(entity, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(x, 0f, 0f, team));

    /// <summary>A gun of the medic's, by a handle whose serial is his index as these demos write it.</summary>
    private static SyntheticEffects.Placed Weapon() => new(
        Gun,
        SyntheticEffects.WeaponClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_hOwnerEntity"] = PropertyValue.FromInt((Medic << 11) | Medic) });

    private static readonly SyntheticEffects.Placed Scouts = new(
        41,
        SyntheticEffects.ResourceClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["001"] = PropertyValue.FromInt(1), ["002"] = PropertyValue.FromInt(1) });

    /// <summary>Far off, for the `modelprecache` a demo with one carries.</summary>
    private static readonly SyntheticEffects.Placed Solid = new(
        50,
        SyntheticEffects.SolidClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(Model),
            ["m_vecOrigin"] = PropertyValue.FromVector(0f, 9000f, 0f),
        });

    private static readonly string[] Names = ["", "ClientProjectile_Syringe", "ClientProjectile_EnergyRing", "ClientProjectile_EnergyRingPomson"];

    /// <summary>One along +x at 1000 from 40 up, for a second.</summary>
    private static SyntheticEffects.Effect Syringe(int entity = Medic, int damage = 0, string effect = "ClientProjectile_Syringe") => new(
        100,
        "CTEEffectDispatch",
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_iEffectName"] = PropertyValue.FromInt(Array.IndexOf(Names, effect)),
            ["m_vOrigin[2]"] = PropertyValue.FromFloat(40f),
            ["m_vStart[0]"] = PropertyValue.FromFloat(1000f),
            ["m_fFlags"] = PropertyValue.FromInt(1),
            ["m_nMaterial"] = PropertyValue.FromInt(Model),
            ["m_nDamageType"] = PropertyValue.FromInt(damage),
            ["entindex"] = PropertyValue.FromInt(entity),
            ["m_bCustomColors"] = PropertyValue.FromInt(1),
            ["m_CustomColors.m_vecColor1"] = PropertyValue.FromVector(0.1f, 0.2f, 0.3f),
            ["m_CustomColors.m_vecColor2"] = PropertyValue.FromVector(0.4f, 0.5f, 0.6f),
        });

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static DemoHost Played(
        SyntheticEffects.Effect[] effects, Action<ClientShells, DemoHost> eachFrame, params SyntheticEffects.Placed[] entities)
    {
        HostBodies bodies = new(static _ => null);
        StubAppearance appearance = new();
        ShotWorld shots = new(Empty, new HitscanTracers(static _ => null), []) { Bodies = bodies };
        ShellWorld shells = new(
            Empty, bodies, new WeaponModels(static _ => null, NullLogger.Instance), new BrassModels(static _ => null, null), (90f, 54f))
        {
            Appearance = appearance,
        };

        // Past the longest life a shot here has.
        SyntheticEffects.Change late = new(250, Solid.EntityIndex, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(1) });
        return SyntheticEffects.Played(
            SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo([.. entities, Scouts, Solid], Names, [], [late], effects)),
            host =>
            {
                if (ClientShells.Of(host) is { } thrown)
                {
                    eachFrame(thrown, host);
                }
            },
            () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(() => shots, () => appearance),
                ClientTempModels = new ClientShells(() => shells),
            });
    }
}
