using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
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

        ClientShells.Fly(shot, flight, FrameTime, 1f, every: 5, frame: 100, static (_, _) => null, static _ => ClientShells.Met.World).ShouldBeNull();

        shot.Velocity.Z.ShouldBe(-3.6f, 0.0001f);
        shot.Origin.X.ShouldBe(25f, 0.0001f);
        shot.Origin.Z.ShouldBe(49.946f, 0.0001f, "the new velocity moves it, where a shell's old one does");
        shot.Angles.X.ShouldBe(0.2063f, 0.001f, "down by atan( 3.6 / 1000 )");
    }

    /// <summary>
    /// A wall at 20 and 15 units a frame: past it for the frames it does not look, and back on it at the one it does. `cl_fasttempentcollision`
    /// says how many those are; at 0 or less it looks at each, from where it was the frame before.
    /// </summary>
    [TestCase(true, 5, 5)]
    [TestCase(true, 3, 3)]
    [TestCase(true, 0, 0)]
    [TestCase(true, -1, 0)]
    [TestCase(false, 5, 0)]
    public void Fly_AtAWall_LooksEveryFifthFrameFromWhereItLastLooked(bool fast, int every, int past)
    {
        float[] places = [.. Enumerable.Range(1, past).Select(static frame => 10f + (15f * frame)), .. Enumerable.Repeat(20f, 6 - past)];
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
                shot, flight, FrameTime, 1f, every, frame,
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
            shot, flight, FrameTime, 1f, every: 5, frame: 100,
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

        (Vector3 From, MeleeHit Hit) stopped = ClientShells.Fly(shot, flight, FrameTime, 1f, 5, 100, Wall(20f), _ => kind).ShouldNotBeNull();

        stopped.From.ShouldBe(new Vector3(10f, 0f, 50f));
        shot.Origin.X.ShouldBe(20f, 0.001f);
        shot.Die.ShouldBe(sticks ? 100f : 1f);
        flight.Collides.ShouldBe(!sticks);
        (shot.Velocity == Vector3.Zero && flight.Acceleration == Vector3.Zero).ShouldBe(sticks);

        float faced = shot.Angles.X;
        ClientShells.Fly(shot, flight, FrameTime, 1f, 5, 101, Wall(20f), _ => kind).ShouldBeNull();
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

        (ClientShells.Fly(shot, flight, FrameTime, 1f, 5, 100, Wall(20f), _ => kind) is not null).ShouldBe(stops);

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
    private static SyntheticEffects.Effect Syringe(
        int entity = Medic, int damage = 0, string effect = "ClientProjectile_Syringe", int tick = 100, float speed = 1000f) => new(
        tick,
        "CTEEffectDispatch",
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_iEffectName"] = PropertyValue.FromInt(Array.IndexOf(Names, effect)),
            ["m_vOrigin[2]"] = PropertyValue.FromFloat(40f),
            ["m_vStart[0]"] = PropertyValue.FromFloat(speed),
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

    /// <summary>What a test's demo is played in.</summary>
    private sealed record Stage
    {
        public MapLevel Map { get; init; } = Empty;

        public IReadOnlyList<BspTexinfo> Texinfo { get; init; } = [];

        public Func<string, PropModels.ModelFrames?> Models { get; init; } = static _ => null;

        /// <summary>The watcher's own.</summary>
        public Func<string, string?> ConVars { get; init; } = static _ => null;

        /// <summary>Whether the map is there, asked as a frame that has something to throw asks.</summary>
        public Func<bool> HasMap { get; init; } = static () => true;

        /// <summary>Called with the list as it asks for the map, between the frame's prediction and its shells: where his own syringes are given.</summary>
        public Action<ClientEntityList> Asked { get; init; } = static _ => { };

        public IReadOnlyList<SyntheticEffects.Change> Changes { get; init; } = [];

        /// <summary>The demo's last change, past the longest life a shot of the test has.</summary>
        public int Last { get; init; } = 250;

        public Func<byte[], byte[]> Rewritten { get; init; } = static demo => demo;
    }

    private static DemoHost Played(
        SyntheticEffects.Effect[] effects, Action<ClientShells, DemoHost> eachFrame, params SyntheticEffects.Placed[] entities) =>
        Played(new Stage(), effects, eachFrame, entities);

    private static DemoHost Played(
        Stage stage, SyntheticEffects.Effect[] effects, Action<ClientShells, DemoHost> eachFrame, params SyntheticEffects.Placed[] entities)
    {
        HostBodies bodies = new(stage.Models);
        StubAppearance appearance = new();
        ShotWorld shots = new(stage.Map, new HitscanTracers(static _ => null), stage.Texinfo) { Bodies = bodies };
        ShellWorld shells = new(
            stage.Map, bodies, new WeaponModels(static _ => null, NullLogger.Instance), new BrassModels(static _ => null, null), (90f, 54f))
        {
            Appearance = appearance,
        };

        SyntheticEffects.Change late = new(
            stage.Last, Solid.EntityIndex, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(1) });
        return SyntheticEffects.Played(
            stage.Rewritten(SyntheticEffects.WithAPacketEveryTick(
                SyntheticEffects.Demo([.. entities, Scouts, Solid], Names, [], [.. stage.Changes, late], effects))),
            host =>
            {
                if (ClientShells.Of(host) is { } thrown)
                {
                    eachFrame(thrown, host);
                }
            },
            () =>
            {
                ClientEntityList? list = null;
                list = new ClientEntityList(_ => false)
                {
                    ClientConVars = stage.ConVars,
                    TempEntities = new ClientShots(() => shots, () => appearance),
                    ClientTempModels = new ClientShells(() =>
                    {
                        stage.Asked(list!);
                        return stage.HasMap() ? shells : null;
                    }),
                };
                return list;
            });
    }

    /// <summary>Everything past <paramref name="face"/> along x is empty; behind it is a brush of 8 whose sides are texinfo 0.</summary>
    private static MapLevel Behind(float face)
    {
        byte[] planes = new byte[60];
        Plane(planes, 0, 1f, face);
        Plane(planes, 1, -1f, 8f - face);
        Plane(planes, 2, 1f, face);

        byte[] nodes = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(0), 2);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(4), -1);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(8), -2);

        byte[] leaves = new byte[64];
        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);

        byte[] brushes = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), 0x1);

        byte[] sides = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(sides.AsSpan(8), 1);

        return Empty with { Leaves = BspLeafTree.FromCollisionLumps(nodes, planes, leaves, new byte[2], brushes, sides) };
    }

    private static void Plane(byte[] planes, int index, float x, float distance)
    {
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan(index * 20), x);
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan((index * 20) + 12), distance);
    }

    /// <summary>A solid entity whose box is 20 to each side of its place and 100 up.</summary>
    private static SyntheticEffects.Placed Box(int entity, float x, string className, int group = 0, int team = Red, int owner = 0) => new(
        entity,
        className,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(Model),
            ["m_vecOrigin"] = PropertyValue.FromVector(x, 0f, 0f),
            ["m_vecMins"] = PropertyValue.FromVector(-20f, -20f, 0f),
            ["m_vecMaxs"] = PropertyValue.FromVector(20f, 20f, 100f),
            ["m_nSolidType"] = PropertyValue.FromInt(2),
            ["m_CollisionGroup"] = PropertyValue.FromInt(group),
            ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(team),
            ["m_hOwnerEntity"] = PropertyValue.FromInt(Handle(owner)),
        });

    /// <summary>A handle to an entity whose serial is its index, as these demos write it.</summary>
    private static int Handle(int entity) => (entity << 11) | entity;

    /// <summary>A Dragon's Fury shot of the medic's at 3000 along +x from 40 up, whose entity stays.</summary>
    private static readonly SyntheticEffects.Placed Fireball = new(
        40,
        SyntheticEffects.FireballClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(3),
            ["m_hOwnerEntity"] = PropertyValue.FromInt(Handle(Medic)),
            ["m_vecSpawnOrigin"] = PropertyValue.FromVector(0f, 0f, 40f),
            ["m_vecInitialVelocity"] = PropertyValue.FromVector(3000f, 0f, 0f),
        },
        EntersAt: 100);

    /// <summary>
    /// `CTFProjectile_BallOfFire::ClientThink` (`tf_projectile_dragons_fury.cpp:485-503`): 2 seconds, no impact, `models/empty.mdl`, in
    /// `COLLISION_GROUP_DEBRIS`: past a man, and gone at the first entity that group meets.
    /// </summary>
    [TestCase(null, null)]
    [TestCase(0, 580f)]
    [TestCase(1, null)]
    [TestCase(5, null)]
    [TestCase(17, 580f)]
    public void Frame_ADragonsFuryShot_FliesUnseenPastAManToWhatDebrisMeets(int? group, float? stopsAt)
    {
        List<(int Tick, Vector3 At, float Speed)> seen = [];
        List<SceneProp> props = [];
        SyntheticEffects.Placed[] boxes = group is { } at ? [Box(51, 600f, SyntheticEffects.SolidClass, at)] : [];
        using DemoHost host = Played(
            [],
            (shells, now) =>
            {
                seen.AddRange(shells.Shells.Select(shell => (now.PlaybackTick, shell.Origin, shell.Velocity.X)));
                shells.Fill(props, now.CurTime);
            },
            [Standing(Medic, 0f, Red), Standing(Other, 300f, Blue), Fireball, .. boxes]);

        SceneEffectDispatch made = host.Effects.Dispatches.Created.ShouldHaveSingleItem();
        made.System.ShouldBe("projectile_fireball");
        props.ShouldBeEmpty("`models/empty.mdl`");
        seen[1].At.X.ShouldBe(90f, 0.1f, "45 a frame from its first");
        (seen[^1].At.Y, seen[^1].At.Z).ShouldBe((0f, 40f), "it does not fall");
        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldBeEmpty("no `m_pszImpactEffect`");
        int stopped = host.Effects.Dispatches.CreatedStops.ShouldHaveSingleItem().ShouldNotBeNull();

        if (stopsAt is { } x)
        {
            seen[^1].At.X.ShouldBe(x, 0.01f);
            stopped.ShouldBe(seen[^1].Tick);
        }
        else
        {
            (stopped - made.Tick).ShouldBeInRange(132, 135, "two seconds");
        }
    }

    /// <summary>D270 for a fireball: a snapshot with one in the air plays on to the same places and the same end, and makes no second one.</summary>
    [Test]
    public void FromCheckpoint_WithAFireballInTheAir_FliesItAsThePlaythroughDid()
    {
        List<(int Tick, Vector3 At)> places = [];
        DemoHost? kept = null;
        using DemoHost played = Played(
            [],
            (shells, now) =>
            {
                places.AddRange(shells.Shells.Select(shell => (now.PlaybackTick, shell.Origin)));
                kept ??= places.Count == 7 ? now.Checkpoint() : null;
            },
            Standing(Medic, 0f, Red), Fireball, Box(51, 600f, SyntheticEffects.SolidClass));

        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        List<(int Tick, Vector3 At)> resumed = [];
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            resumed.AddRange(ClientShells.Of(again)!.Shells.Select(shell => (again.PlaybackTick, shell.Origin)));
        }

        resumed.ShouldBe(places.Skip(7));
        resumed.ShouldNotBeEmpty("the control: it was in the air");
        again.Effects.Dispatches.Created.Count.ShouldBe(1);
        again.Effects.Dispatches.CreatedStops.ShouldBe(played.Effects.Dispatches.CreatedStops);
    }

    /// <summary>
    /// `ClientsideProjectileCallback`: another player's leaves the `muzzle` of the gun he holds, 20 before him in this one, and the local player's,
    /// here the first slot's, the place sent.
    /// </summary>
    [TestCase(Other, 320f)]
    [TestCase(Medic, 0f)]
    public void Frame_ASyringe_LeavesAnotherPlayersMuzzleAndTheLocalPlayersPlaceSent(int shooter, float from)
    {
        PropModels.ModelFrames gun = Boned("root") with { Attachments = [new StudioAttachment("muzzle", 0u, 0, [1f, 0f, 0f, 20f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 40f])] };
        List<float> seen = [];
        SyntheticEffects.Placed player = Standing(shooter, shooter == Other ? 300f : 0f, Red);
        Dictionary<string, PropertyValue> armed = new(player.Values, StringComparer.Ordinal) { ["m_hActiveWeapon"] = PropertyValue.FromInt(Handle(Gun)) };

        using DemoHost host = Played(
            new Stage { Models = path => path == "models/other.mdl" ? gun : Boned("root") },
            [Syringe(shooter)],
            (shells, _) => seen.AddRange(shells.Shells.Select(static shell => shell.Origin.X)),
            player with { Values = armed }, Held(shooter));

        host.Entities!.LocalPlayer.ShouldBe(Medic, "the control");
        seen[0].ShouldBe(from + 15f, 0.01f, "moved in the frame it was made in");
    }

    /// <summary>`pEnt->IsDormant()`: a shooter out of the recorder's sight has no syringe, though he is still held.</summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Frame_ASyringeOfADormantPlayer_IsNotMade(bool leaves, int made)
    {
        SyntheticEffects.Change[] gone = leaves
            ? [new(80, Other, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Leave)]
            : [];
        using DemoHost host = Played(
            new Stage { Changes = gone }, [Syringe(entity: Other)], static (_, _) => { }, Standing(Medic, 0f, Red), Standing(Other, 300f, Blue));

        host.Entities!.Get(Other).ShouldNotBeNull("the control: he is held").IsDormant.ShouldBe(leaves);
        host.Effects.Dispatches.Created.Count.ShouldBe(made);
    }

    /// <summary>
    /// The recorder's own, from his command to its end: from beside his eyes, 6 seconds however many a wire's has, its impact numbered by the
    /// command past every other, for his team.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Frame_ASyringeOfHisOwn_FliesSixSecondsAndMarksForHisTeam(bool man)
    {
        List<Vector3> seen = [];
        bool given = false;
        SyntheticEffects.Placed[] entities = man ? [Standing(Medic, 0f, Blue), Standing(Other, 300f, Red)] : [Standing(Medic, 0f, Blue)];
        using DemoHost host = Played(
            new Stage
            {
                Last = 620,
                Asked = list =>
                {
                    if (!given)
                    {
                        given = true;
                        list.AddOwnSyringe(new OwnSyringe(Medic, Blue, 77, 1.5f, new Vector3(0f, 0f, 50f), Vector3.Zero, new Vector3(16f, 6f, -8f), default, true));
                    }
                },
            },
            [Syringe(effect: string.Empty)],
            (shells, _) => seen.AddRange(shells.Shells.Select(static shell => shell.Origin)),
            entities);

        host.Effects.Dispatches.Created.Select(static made => (made.System, made.Bearer, made.InEyesOf))
            .ShouldBe([("nailtrails_medic_blue_crit", Medic, Medic), ("nailtrails_medic_blue_crit", Medic, null)], "one for his eyes, one for every other view");
        Vector3.Distance(seen[0], new Vector3(31f, -6f, 42f)).ShouldBeLessThan(0.6f, "one frame on from 16, 6 and -8 of his eye, and towards what he looks at");
        IReadOnlyList<ShotImpact> impacts = DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts;

        if (man)
        {
            ShotImpact impact = impacts.ShouldHaveSingleItem();
            (impact.Shot, impact.Struck, impact.Shooter, impact.DamageType).ShouldBe(((1 << 24) + 77, Other, Medic, Blue));
        }
        else
        {
            impacts.ShouldBeEmpty();
            host.Effects.Dispatches.CreatedStops.Count.ShouldBe(2);
            host.Effects.Dispatches.CreatedStops.ShouldAllBe(
                static stop => MathF.Abs((stop!.Value * SyntheticEffects.Interval) - 7.5f) < 0.05f, "`gpGlobals->curtime` of the command and 6 more");
        }
    }

    /// <summary>
    /// `pLocalPlayer != pEnt || ShouldDrawLocalPlayer()` for his own (`tf_projectile_base.cpp:323-331`): from beside his eyes in the view they are, hands
    /// shown or not, and from his gun's `muzzle`, 20 before him in this one, in every other; the same way at the same speed. The eyes' alone marks.
    /// </summary>
    [TestCase(Medic, 16f)]
    [TestCase(Other, 20f)]
    [TestCase(null, 20f)]
    public void Fill_ASyringeOfHisOwn_IsFromHisEyesInThemAndFromHisMuzzleElsewhere(int? eyes, float from)
    {
        PropModels.ModelFrames gun = Boned("root") with { Attachments = [new StudioAttachment("muzzle", 0u, 0, [1f, 0f, 0f, 20f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 40f])] };
        SyntheticEffects.Placed medic = Standing(Medic, 0f, Red);
        List<SceneProp> first = [];
        List<Vector3> speeds = [];
        bool given = false;
        using DemoHost host = Played(
            new Stage
            {
                Models = path => path == "models/other.mdl" ? gun : Boned("root"),
                Asked = list =>
                {
                    if (!given)
                    {
                        given = true;
                        list.AddOwnSyringe(new OwnSyringe(Medic, Red, 77, 1.5f, new Vector3(0f, 0f, 50f), Vector3.Zero, new Vector3(16f, 6f, -8f), default, false));
                    }
                },
            },
            [Syringe(effect: string.Empty)],
            (shells, now) =>
            {
                if (speeds.Count == 0 && shells.Shells.Count > 0)
                {
                    speeds.AddRange(shells.Shells.Select(static shell => shell.Velocity));
                    shells.Fill(first, now.CurTime);
                }
            },
            medic with { Values = new Dictionary<string, PropertyValue>(medic.Values, StringComparer.Ordinal) { ["m_hActiveWeapon"] = PropertyValue.FromInt(Handle(Gun)) } },
            Held(Medic),
            Standing(Other, 400f, Blue));

        speeds.ShouldBe([speeds[0], speeds[0]], "one velocity");
        first.Count.ShouldBe(2, "the control: both are there before a view is asked");
        ClientShells.KeepOnly(first, eyes, hands: false);
        first.ShouldHaveSingleItem().Pose.X.ShouldBe(from + (1000f * FrameTime), 0.1f);
        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem().Shot.ShouldBe((1 << 24) + 77);
    }

    /// <summary>`cl_fasttempentcollision` as the watcher has it, through the host: how far past a wall 250 behind him one is seen before it is put back.</summary>
    [TestCase(null, -300f)]
    [TestCase("5", -300f)]
    [TestCase("3", -270f)]
    [TestCase("0", -250f)]
    [TestCase("-1", -250f)]
    public void Frame_ASyringeAtAWall_LooksAsOftenAsTheWatchersConVarSays(string? set, float deepest)
    {
        List<float> seen = [];
        using DemoHost host = Played(
            new Stage { Map = Behind(-250f), Texinfo = [new BspTexinfo(SurfaceProperties.None, 0)], ConVars = name => name == "cl_fasttempentcollision" ? set : null },
            [Syringe(speed: -1000f)],
            (shells, _) => seen.AddRange(shells.Shells.Select(static shell => shell.Origin.X)),
            Standing(Medic, 0f, Red));

        seen.Min().ShouldBe(deepest, 0.1f);
        seen[^1].ShouldBe(-250f, 0.1f, "the control: it ends on the face");
    }

    /// <summary>A gun a player holds, `models/other.mdl`.</summary>
    private static SyntheticEffects.Placed Held(int holder) => new(
        Gun,
        SyntheticEffects.WeaponClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(3),
            ["m_hOwnerEntity"] = PropertyValue.FromInt(Handle(holder)),
            ["moveparent"] = PropertyValue.FromInt(Handle(holder)),
            ["m_fEffects"] = PropertyValue.FromInt(1),
        });

    /// <summary>
    /// `CTraceFilterIgnoreFriendlyCombatItems` in `GetProjectileFireSetup`: under Mann vs. Machine he aims past his own team's revive marker, at what is
    /// 2000 away; without it, or at the other team's, at the marker. The syringe leaves 6 to his right, so its slant says which.
    /// </summary>
    [TestCase(true, Red, 1984f)]
    [TestCase(true, Blue, 564f)]
    [TestCase(false, Red, 564f)]
    public void Frame_ASyringeOfHisOwnAtAReviveMarker_IsAimedPastHisTeamsInMannVsMachine(bool upgrades, int team, float away)
    {
        List<Vector3> speeds = [];
        SyntheticEffects.Placed rules = new(
            45, SyntheticEffects.RulesClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_bPlayingMannVsMachine"] = PropertyValue.FromInt(upgrades ? 1 : 0) });
        bool given = false;
        using DemoHost host = Played(
            new Stage
            {
                Asked = list =>
                {
                    if (!given)
                    {
                        given = true;
                        list.AddOwnSyringe(new OwnSyringe(Medic, Red, 77, 1.5f, new Vector3(0f, 0f, 50f), Vector3.Zero, new Vector3(16f, 6f, -8f), default, false));
                    }
                },
            },
            [Syringe(effect: string.Empty)],
            (shells, _) => speeds.AddRange(shells.Shells.Select(static shell => shell.Velocity)),
            Standing(Medic, 0f, Red), rules, Box(51, 600f, SyntheticEffects.CombatItemClass, team: team));

        (speeds[0].Y / speeds[0].X).ShouldBe(6f / away, 0.0002f);
    }

    /// <summary>
    /// The Pomson's trace is given the gun (`ClientProjectile( …, pEnt, … )`), and `PassServerEntityFilter` passes what owns that, the shooter he
    /// stands in, and what it owns: what he owns himself is neither. A syringe's is given him, and passes what he owns, a medic's own projectile
    /// shield (`tf_weapon_medigun.cpp:2870`). Not a building of his: that has an `m_hBuilder` and no owner, as the last case.
    /// </summary>
    [TestCase("ClientProjectile_EnergyRingPomson", Medic, 1)]
    [TestCase("ClientProjectile_EnergyRingPomson", Gun, 0)]
    [TestCase("ClientProjectile_Syringe", Medic, 0)]
    [TestCase("ClientProjectile_Syringe", 0, 1)]
    public void Frame_AShotAtASolidEntity_PassesOnlyWhatItsTracesEntityOwns(string effect, int owner, int impacts)
    {
        int entity = effect == "ClientProjectile_Syringe" ? Medic : Gun;
        using DemoHost host = Played(
            [Syringe(entity, effect: effect)], static (_, _) => { }, Standing(Medic, 0f, Red), Weapon(), Box(51, 300f, SyntheticEffects.SolidClass, owner: owner));

        host.Effects.Dispatches.Created.Count.ShouldBe(1, "the control");
        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Select(static impact => (impact.Struck, impact.Solid?.Entity))
            .ShouldBe(Enumerable.Repeat(((int?)null, (int?)51), impacts), "never the man it started in");
    }

    /// <summary>`trace.DidHitWorld() &amp;&amp; !( trace.surface.flags &amp; SURF_SKY )`, on a brush of a map: it stands in a wall for its second and is gone from the sky.</summary>
    [TestCase(SurfaceProperties.None, true)]
    [TestCase(SurfaceProperties.Sky, false)]
    public void Frame_ASyringeAtTheMap_SticksInAWallAndNotInTheSky(SurfaceProperties surface, bool sticks)
    {
        List<(int Tick, float X)> seen = [];
        using DemoHost host = Played(
            new Stage { Map = Behind(-300f), Texinfo = [new BspTexinfo(surface, 0)] },
            [Syringe(speed: -1000f)],
            (shells, now) => seen.AddRange(shells.Shells.Select(shell => (now.PlaybackTick, shell.Origin.X))),
            Standing(Medic, 0f, Red));

        int struck = host.Effects.Dispatches.CreatedStops.ShouldHaveSingleItem().ShouldNotBeNull();
        seen.First(at => at.Tick == struck).X.ShouldBe(-300f, 0.1f, "the control: it met the face");
        (seen[^1].Tick - struck > 30).ShouldBe(sticks);
        seen[^1].X.ShouldBe(-300f, 0.1f);
    }

    /// <summary>
    /// `dynamic_cast` to `CDynamicProp` and `CBaseDoor`, which takes the classes under them (`c_props.cpp:121`, `tf_item.h:28`,
    /// `c_vehicle_choreo_generic.cpp:34`); a brush entity by its class too.
    /// </summary>
    [TestCase("CBaseDoor", (int)ClientShells.Met.DoorOrProp)]
    [TestCase("CDynamicProp", (int)ClientShells.Met.DoorOrProp)]
    [TestCase("CBasePropDoor", (int)ClientShells.Met.DoorOrProp)]
    [TestCase("CPropVehicleChoreoGeneric", (int)ClientShells.Met.DoorOrProp)]
    [TestCase("CCaptureFlag", (int)ClientShells.Met.DoorOrProp)]
    [TestCase("CObjectDispenser", (int)ClientShells.Met.Other)]
    [TestCase("CFuncBrush", (int)ClientShells.Met.Other)]
    public void KindOf_AnEntity_IsADoorOrPropByItsClass(string className, int kind)
    {
        ClientEntityList list = new(_ => false);
        list.Create(40).ClassName = className;
        BspTrace none = new(1f, -1, default, false);
        MeleeHit solid = new(default, default, null, new SceneProp(40, "models/any.mdl", SceneModelKind.Studio, new ScenePose()) { ClassName = className }, none, default);
        MeleeHit brush = solid with { Solid = null, World = none with { BrushEntity = 40 } };
        MeleeHit man = solid with { Player = Other };

        ClientShells.KindOf(list, null, solid).ShouldBe((ClientShells.Met)kind);
        ClientShells.KindOf(list, null, brush).ShouldBe((ClientShells.Met)kind);
        ClientShells.KindOf(list, null, man).ShouldBe(ClientShells.Met.Other);
        ClientShells.KindOf(list, null, brush with { World = none }).ShouldBe(ClientShells.Met.World);
    }

    /// <summary>One sent before a map is there is made in no world, and not when one is.</summary>
    [Test]
    public void Frame_ASyringeSentBeforeTheMap_IsNotMadeLate()
    {
        int asked = 0;
        int seen = 0;
        using DemoHost host = Played(
            new Stage { HasMap = () => ++asked > 1 },
            [Syringe(), Syringe(tick: 120, effect: string.Empty)],
            (shells, _) => seen += shells.Shells.Count,
            Standing(Medic, 0f, Red));

        asked.ShouldBeGreaterThan(1, "the control: a frame asked again and had it");
        seen.ShouldBe(0);
        host.Effects.Dispatches.Created.ShouldBeEmpty();
    }

    /// <summary>
    /// A second `dem_datatables` makes a new list, with new shells on it, and the host's dispatches outlive both: what was fired before it is not
    /// fired again by the new ones.
    /// </summary>
    [Test]
    public void Frame_AfterASecondDataTables_FliesNoneOfThePastAgain()
    {
        HashSet<ClientShells> lists = [];
        using DemoHost host = Played(
            new Stage
            {
                Rewritten = static demo =>
                {
                    List<DemoCommand> read = [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes))];
                    int at = read.FindIndex(static command => command is { Type: DemoCommandType.Packet, Tick: >= 160 });
                    DemoCommand schema = read.First(static command => command.Type == DemoCommandType.DataTables) with { Tick = 160 };
                    DemoCommand full = read.First(static command => command is { Type: DemoCommandType.Packet, Tick: SyntheticEffects.PlayersTick }) with { Tick = 160 };
                    read.InsertRange(at, [schema, full]);
                    return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. read]);
                },
            },
            [Syringe()],
            (shells, _) => lists.Add(shells),
            Standing(Medic, 0f, Red));

        lists.Count.ShouldBe(2, "the control: a new list");
        host.Entities!.Get(Medic).ShouldNotBeNull("the control: and he is on it");
        host.Effects.Dispatches.Created.Count.ShouldBe(1);
        lists.Sum(static shells => shells.Refusals.Values.Sum()).ShouldBe(0);
    }

    /// <summary>`TempEntAlloc` past `MAX_TEMP_ENTITIES`: the 501st is not made, nor its trail.</summary>
    [Test]
    public void Frame_AFullPool_MakesNoMore()
    {
        bool given = false;
        int most = 0;
        using DemoHost host = Played(
            new Stage
            {
                Asked = list =>
                {
                    for (int index = 0; index < 501 && !given; index++)
                    {
                        list.AddOwnSyringe(new OwnSyringe(Medic, Red, index, 1.5f, new Vector3(0f, 0f, 50f), Vector3.Zero, default, default, false));
                    }

                    given = true;
                },
            },
            [Syringe(effect: string.Empty)],
            (shells, _) => most = Math.Max(most, shells.Shells.Count(static shell => shell.Seen == SeenFrom.HisEyes)),
            Standing(Medic, 0f, Red));

        most.ShouldBe(500);
        host.Effects.Dispatches.Created.Count.ShouldBe(1000, "each made for his eyes and for every other view, and counted once");
        ClientShells.Of(host).ShouldNotBeNull().Refusals.ShouldBe(new Dictionary<string, int> { ["the pool is full"] = 1 });
    }
}
