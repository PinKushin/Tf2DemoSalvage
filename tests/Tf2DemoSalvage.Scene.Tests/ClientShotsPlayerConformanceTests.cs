using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A client bullet a player stops, judged on the host as the shot fires (D283 group G): `CTFPlayer::FireBullet`
/// (`tf_player_shared.cpp:10276-10299`) through `UTIL_PlayerBulletTrace`, whose hitbox trace sets the struck player's bones
/// up on demand (`C_BaseAnimating::TestHitboxes`, `c_baseanimating.cpp`).
/// </summary>
/// <remarks>
/// A shooter at the origin fires along +x at height 40 through a map with nothing in it, over a range of 1000. The one model
/// has one bone at its owner's origin and one hitbox, 10 units about it in x, so a man at 300 is struck at 290 by his
/// hitbox and would be at 276 by his collision box.
/// </remarks>
public sealed partial class ClientShotsPlayerConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Shooter = 1;
    private const int Scout = 2;
    private const int Other = 3;
    private const int Rules = 40;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly HitscanTracers Tracing = new(static path =>
        string.Equals(path, "scripts/" + TfWeaponAliases.Of(0) + ".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BulletsPerShot\"\t\"1\"\n\"Range\"\t\"1000\"\n}\n")
            : null);

    private static SyntheticEffects.Placed Standing(int entity, float x, int team, int life = 0) =>
        new(
            entity,
            SyntheticEffects.PlayerClass,
            new Dictionary<string, PropertyValue>(SyntheticEffects.Standing(x, 0f, 0f, team), StringComparer.Ordinal)
            {
                ["m_lifeState"] = PropertyValue.FromInt(life),
            });

    /// <summary>The player resource: every man is a scout.</summary>
    private static readonly SyntheticEffects.Placed Scouts = new(
        41,
        SyntheticEffects.ResourceClass,
        new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["001"] = PropertyValue.FromInt(1),
            ["002"] = PropertyValue.FromInt(1),
            ["003"] = PropertyValue.FromInt(1),
        });

    private static SyntheticEffects.Effect Shot(int tick, int shooter = Shooter) =>
        new(
            tick,
            "CTEFireBullets",
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_vecOrigin"] = PropertyValue.FromVector(0f, 0f, 40f),
                ["m_iPlayer"] = PropertyValue.FromInt(shooter - 1),
            });

    /// <summary>One bone, and one hitbox about it at a bullet's height.</summary>
    private static PropModels.ModelFrames Model() =>
        new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f, -10f, 30f), new Vector3(10f, 10f, 50f), 0x40000000) { SurfaceProp = "metal" }]]);

    /// <summary>The index <see cref="Fired(bool, SyntheticEffects.Effect[], SyntheticEffects.Change[], SyntheticEffects.Placed[])"/>'s world gives `metal`.</summary>
    private const int MetalSurface = 7;

    /// <summary>What one shot at tick 100 left, over these entities.</summary>
    private static IReadOnlyList<ShotImpact> Fired(bool bodies, params SyntheticEffects.Placed[] entities) =>
        Fired(bodies, [Shot(100)], [], entities);

    private static IReadOnlyList<ShotImpact> Fired(
        bool bodies, SyntheticEffects.Effect[] shots, SyntheticEffects.Change[] changes, params SyntheticEffects.Placed[] entities)
    {
        ShotWorld world = new(Empty, Tracing, [])
        {
            Bodies = bodies ? new HostBodies(static _ => Model()) : null,
            SurfaceIndex = static name => name == "metal" ? MetalSurface : -1,
        };
        StubAppearance appearance = new();
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([.. entities, Scouts], [], [], changes, shots),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        return DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts;
    }

    /// <summary>What a shot along x into a man at 300 left in another map, <paramref name="add"/> having put its brushes on the client's list.</summary>
    internal static IReadOnlyList<ShotImpact> FiredIn(MapLevel level, Action<ClientEntityList> add)
    {
        ShotWorld world = new(level, Tracing, []);
        StubAppearance appearance = new();
        bool added = false;
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue), Scouts], [], [], [], Shot(100)),
            eachFrame: played =>
            {
                // After the first packet, which puts whatever it does not name out of sight.
                if (!added && played is { Frame: not null, Entities: { } list })
                {
                    added = true;
                    add(list);
                }
            },
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        return DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts;
    }

    /// <summary>
    /// The recorder's own shot (B945) through the same `FX_FireBullets` as anyone's: stopped by the man's hitbox, on the
    /// host's tick, and numbered after the shot the wire carried. Predicted again it leaves nothing, but its bullet still
    /// took its turn of `tracerCount`: the wire's shot, the re-run's and the first-time one count 0, 1 and 2, and every other
    /// draws. Without the re-run the last would count 1 and draw nothing. Its own number is 1 either way: the re-runs differ between
    /// a seek and the playthrough (D270), and its decal and sounds are drawn by it.
    /// </summary>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Shoot_ThePredictedShot_IsTracedAsAnyOther(bool rerun, int tracers)
    {
        HitscanTracers tracing = new(static path =>
            string.Equals(path, "scripts/" + TfWeaponAliases.Of(0) + ".txt", StringComparison.Ordinal)
                ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BulletsPerShot\"\t\"1\"\n\"Range\"\t\"1000\"\n\"TracerEffect\"\t\"bullet\"\n}\n")
                : null);
        ShotWorld world = new(Empty, tracing, []) { Bodies = new HostBodies(static _ => Model()) };
        StubAppearance appearance = new();
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue), Scouts], [], [], [], Shot(100)),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });
        ClientShots shots = DemoMoments.ShotsOf(host).ShouldNotBeNull();
        Vector3 right = new(0f, -1f, 0f);
        SceneShot own = new(0, Shooter, (0f, 0f, 40f), 0f, 0f, 0, 0, 0, 0f, false, new ShotShooter(Red, 30, null))
        {
            Own = new OwnShotWeapon(1, 0f, false, 0f, right),
        };

        if (rerun)
        {
            shots.Shoot(host, new OwnShot(own, FirstTime: false));
        }

        shots.Shoot(host, new OwnShot(own, FirstTime: true));

        shots.Impacts.Count.ShouldBe(2);
        ShotImpact impact = shots.Impacts[1];
        (impact.Struck, impact.Shot, impact.Tick, impact.FrameTick, impact.Place).ShouldBe((Scout, 1, host.PlaybackTick, host.PlaybackTick, 0));
        impact.End.X.ShouldBe(290f, 0.01f);
        shots.Tracers.Count.ShouldBe(tracers, "the wire's shooter holds nothing here, so his bullet counts and draws none");
        shots.Tracers.ShouldAllBe(tracer => tracer.OwnRight == right && tracer.Effect == "bullet_red");
    }

    [Test]
    public void Receive_AShotAtAMansHitboxes_StopsOnThemAndNamesHim()
    {
        ShotImpact impact = Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue)).ShouldHaveSingleItem();

        impact.Struck.ShouldBe(Scout);
        impact.End.X.ShouldBe(290f, 0.01f);
        impact.End.Z.ShouldBe(40f, 0.01f);
        impact.Texinfo.ShouldBe(-1, "nothing of the world's surface");
    }

    /// <summary>
    /// `CTFSniperRifle::GetDamageType` (`tf_weapon_sniperrifle.cpp:907-917`) is `DMG_BULLET` and nothing else out of the scope, which is 2,
    /// `TF_TEAM_RED`: `ImpactCallback` (`tf_fx_impacts.cpp:36`) then does nothing on a RED man (B799).
    /// </summary>
    /// <param name="weapon">`m_iWeaponID`.</param>
    /// <param name="condition">A condition of the shooter's, or -1 for none.</param>
    /// <param name="critical">`m_bCritical`, which adds a bit.</param>
    /// <param name="holding">Whether he holds a weapon, whose bits they are (`tf_fx_shared.cpp:269-275`).</param>
    /// <param name="damage">What his impacts carry.</param>
    [TestCase(17, -1, false, true, 2)]
    [TestCase(77, -1, false, true, 2)]
    [TestCase(17, PlayerConditions.Zoomed, false, true, 0)]
    [TestCase(17, PlayerConditions.Aiming, false, true, 2)]
    [TestCase(17, -1, true, true, 0)]
    [TestCase(17, -1, false, false, 0)]
    [TestCase(99, -1, false, true, 0)]
    [TestCase(18, -1, false, true, 0)]
    public void DamageOf_AShot_IsDmgBulletAloneForASniperRifleOutOfItsScope(int weapon, int condition, bool critical, bool holding, int damage)
    {
        SceneShot shot = new(
            100, Shooter, (0f, 0f, 40f), 0f, 0f, weapon, 0, 0, 0f, critical, new ShotShooter(Blue, holding ? 30 : null, null));

        ClientShots.DamageOf(shot, new PlayerConditions(condition < 0 ? 0 : 1 << condition, 0, 0, 0, 0)).ShouldBe(damage);
    }

    /// <summary>The same through the host (B799): the impact on him is stopped there and carries it, and it comes to no `Impact`.</summary>
    /// <param name="weapon">`m_iWeaponID`.</param>
    /// <param name="victim">The struck man's team; the shooter is on the other.</param>
    /// <param name="damage">What the impact carries.</param>
    /// <param name="dispatches">Whether anything comes of it.</param>
    [TestCase(17, Red, 2, false)]
    [TestCase(17, Blue, 2, true)]
    [TestCase(0, Red, 0, true)]
    public void Shoot_ASniperRifleOutOfItsScope_MarksNoRedMan(int weapon, int victim, int damage, bool dispatches)
    {
        HitscanTracers tracing = new(path =>
            string.Equals(path, "scripts/" + TfWeaponAliases.Of(weapon) + ".txt", StringComparison.Ordinal)
                ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BulletsPerShot\"\t\"1\"\n\"Range\"\t\"1000\"\n}\n")
                : null);
        ShotWorld world = new(Empty, tracing, []) { Bodies = new HostBodies(static _ => Model()) };
        StubAppearance appearance = new();
        int team = victim == Red ? Blue : Red;
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, team), Standing(Scout, 300f, victim), Scouts], [], [], []),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });
        ClientShots shots = DemoMoments.ShotsOf(host).ShouldNotBeNull();

        shots.Shoot(host, new OwnShot(
            new SceneShot(0, Shooter, (0f, 0f, 40f), 0f, 0f, weapon, 0, 0, 0f, false, new ShotShooter(team, 30, null))
            {
                Own = new OwnShotWeapon(1, 0f, false, 0f, new Vector3(0f, -1f, 0f)),
            },
            FirstTime: true));

        ShotImpact impact = shots.Impacts.ShouldHaveSingleItem();
        (impact.Struck, impact.DamageType).ShouldBe((Scout, damage));
        ClientShots.Dispatches(host, world, impact).ShouldBe(dispatches);
    }

    /// <summary>
    /// The server's impact on the world is clipped with `MASK_SHOT` (`c_baseentity.cpp:3703-3710`, B802): debris stops it, and a grate, which
    /// stopped the server's bullet, does not, so nothing is marked.
    /// </summary>
    /// <param name="contents">What the brush from x 200 on is made of.</param>
    /// <param name="struck">How many impacts the client has of it.</param>
    [TestCase(0x1, 1)]
    [TestCase(0x4000000, 1)]
    [TestCase(0x8, 0)]
    public void Receive_AServersImpactOnTheWorld_IsStoppedByWhatMaskShotHolds(int contents, int struck)
    {
        ShotWorld world = new(Empty with { Leaves = SniperDotsConformanceTests.Wall(contents) }, Tracing, []);
        StubAppearance appearance = new();
        SyntheticEffects.Effect impact = new(
            100,
            "CTEEffectDispatch",
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_iEffectName"] = PropertyValue.FromInt(1),
                ["m_nSurfaceProp"] = PropertyValue.FromInt(1),
                ["m_vOrigin[0]"] = PropertyValue.FromFloat(200f),
                ["m_vOrigin[2]"] = PropertyValue.FromFloat(40f),
                ["m_vStart[2]"] = PropertyValue.FromFloat(40f),
            });
        DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, Red), Scouts], [string.Empty, "Impact"], [], [], impact),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Count.ShouldBe(struck);
    }

    /// <remarks>`CTraceFilterSimple( this, … )`: a teammate stops a bullet outside Mann vs. Machine.</remarks>
    [Test]
    public void Receive_AShotAtATeammate_StopsOnHim() =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Red)).ShouldHaveSingleItem().Struck.ShouldBe(Scout);

    /// <remarks>
    /// `GameModeUsesUpgrades()`: `CTraceFilterIgnoreFriendlyCombatItems` passes what `IsCombatItem()` alone, a revive marker and
    /// a medigun's shield; its test of a teammate is commented out, whatever the caller's comment says (B964).
    /// </remarks>
    [Test]
    public void Receive_AShotAtATeammateInMannVsMachine_StopsOnHim() =>
        Fired(
            bodies: true,
            Standing(Shooter, 0f, Red),
            Standing(Scout, 300f, Red),
            Standing(Other, 500f, Blue),
            new SyntheticEffects.Placed(
                Rules,
                SyntheticEffects.RulesClass,
                new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_bPlayingMannVsMachine"] = PropertyValue.FromInt(1) }))
            .ShouldHaveSingleItem().Struck.ShouldBe(Scout);

    /// <summary>A solid entity at x, its collision box 30 about it and its hitbox 10 (<see cref="Model"/>).</summary>
    private static SyntheticEffects.Placed Solid(float x, int team, int type = 2, int flags = 0, int group = 21, int owner = -1, bool sapped = false) =>
        new(
            Dispenser,
            SyntheticEffects.SolidClass,
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_nModelIndex"] = PropertyValue.FromInt(2),
                ["m_vecOrigin"] = PropertyValue.FromVector(x, 0f, 0f),
                ["m_vecMins"] = PropertyValue.FromVector(-30f, -30f, 0f),
                ["m_vecMaxs"] = PropertyValue.FromVector(30f, 30f, 60f),
                ["m_nSolidType"] = PropertyValue.FromInt(type),
                ["m_usSolidFlags"] = PropertyValue.FromInt(flags),
                ["m_CollisionGroup"] = PropertyValue.FromInt(group),
                ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(team),
                ["m_hOwnerEntity"] = PropertyValue.FromInt(owner),
                ["m_bHasSapper"] = PropertyValue.FromInt(sapped ? 1 : 0),
            });

    private const int Dispenser = 50;

    /// <remarks>
    /// B964: `ClipRayToCollideable` (engine.dll `0x18018f510`) leaves a studio model to its hitboxes, so the bullet stops at 290
    /// and not at the box's 270, on the near side, and with the struck bone's surface.
    /// </remarks>
    [Test]
    public void Receive_AShotAtABuilding_StopsOnItsHitboxWithItsBonesSurface()
    {
        ShotImpact impact = Fired(bodies: true, Standing(Shooter, 0f, Red), Solid(300f, Blue)).ShouldHaveSingleItem();

        impact.Struck.ShouldBeNull();
        impact.Solid.ShouldBe(new StruckSolid(Dispenser, Blue, MetalSurface));
        impact.End.X.ShouldBe(290f, 0.01f);
        impact.Normal.X.ShouldBe(-1f, 0.001f);
    }

    /// <remarks>What `CTraceFilterSimple` passes over (`util_shared.cpp:212-314`), or was never solid: the man behind is struck.</remarks>
    [TestCase(0, 0, 21, -1, TestName = "Receive_AShotPastAnEntityOfNoSolidType_StopsOnTheManBehind")]
    [TestCase(2, 4, 21, -1, TestName = "Receive_AShotPastAnUnsolidBlueprint_StopsOnTheManBehind")]
    [TestCase(2, 0, 1, -1, TestName = "Receive_AShotPastDebris_StopsOnTheManBehind")]
    [TestCase(2, 0, 21, Shooter, TestName = "Receive_AShotPastWhatTheShooterOwns_StopsOnTheManBehind")]
    [TestCase(6, 0, 21, -1, TestName = "Receive_AShotThroughAVphysicsEntityWithNoCollide_StopsOnTheManBehind")]
    public void Receive_AShotPastWhatTheFilterPasses_StopsOnTheManBehind(int type, int flags, int group, int owner) =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Solid(300f, Blue, type, flags, group, owner), Standing(Other, 500f, Blue))
            .ShouldHaveSingleItem().Struck.ShouldBe(Other);

    /// <remarks>`GetCollideType` asks for a model, solidity and a size, never whether it is drawn (`c_baseentity.cpp:3579-3599`): `EF_NODRAW` here.</remarks>
    [Test]
    public void Receive_AShotAtASolidEntityNotDrawn_StopsOnIt()
    {
        SyntheticEffects.Placed hidden = Solid(300f, Blue);
        Dictionary<string, PropertyValue> values = new(hidden.Values, StringComparer.Ordinal) { ["m_fEffects"] = PropertyValue.FromInt(0x20) };

        ShotImpact impact = Fired(bodies: true, Standing(Shooter, 0f, Red), hidden with { Values = values }).ShouldHaveSingleItem();
        impact.Solid.ShouldNotBeNull().Entity.ShouldBe(Dispenser);
        impact.End.X.ShouldBe(290f, 0.01f);
    }

    /// <remarks>
    /// "remove the entity from the KD tree so we won't collide against it" (`SHOULDTRANSMIT_END`, `c_baseentity.cpp:2116-2127`):
    /// one the server stopped sending stops nothing, and the man behind is struck.
    /// </remarks>
    [Test]
    public void Receive_AShotAtASolidEntityGoneDormant_StopsOnTheManBehind() =>
        Fired(
            bodies: true,
            [Shot(150)],
            [new(100, Dispenser, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Leave)],
            Standing(Shooter, 0f, Red),
            Solid(300f, Blue),
            Standing(Other, 500f, Blue)).ShouldHaveSingleItem().Struck.ShouldBe(Other);

    /// <remarks>A chain that ends at a player places nothing here: without his place, the child's own offset would be a spot by the map's origin.</remarks>
    [Test]
    public void Receive_AShotPastWhatRidesAPlayersProp_StopsOnTheManBehind()
    {
        const int Carried = 51;
        SyntheticEffects.Placed riding = Solid(300f, Blue);
        Dictionary<string, PropertyValue> child = new(riding.Values, StringComparer.Ordinal) { ["moveparent"] = PropertyValue.FromInt(Carried | (Carried << 11)) };
        SyntheticEffects.Placed worn = Solid(0f, Blue, type: 0) with { EntityIndex = Carried };
        Dictionary<string, PropertyValue> onHim = new(worn.Values, StringComparer.Ordinal) { ["moveparent"] = PropertyValue.FromInt(Scout | (Scout << 11)) };

        Fired(
            bodies: true, Standing(Shooter, 0f, Red), riding with { Values = child }, worn with { Values = onHim },
            Standing(Scout, -900f, Blue), Standing(Other, 500f, Blue)).ShouldHaveSingleItem().Struck.ShouldBe(Other);
    }

    /// <remarks>
    /// A child is sent in its parent's space (`CalcAbsolutePosition`, `c_baseentity.cpp:4387-4401`): fifty along its cart, which
    /// stands at 250 out of the bullet's way, is 300 in the world.
    /// </remarks>
    [Test]
    public void Receive_AShotAtASolidEntityOnACart_StopsWhereTheCartHasIt()
    {
        const int Cart = 51;
        SyntheticEffects.Placed riding = Solid(50f, Blue);
        Dictionary<string, PropertyValue> child = new(riding.Values, StringComparer.Ordinal) { ["moveparent"] = PropertyValue.FromInt(Cart | (Cart << 11)) };
        SyntheticEffects.Placed cart = Solid(250f, Blue, type: 0) with { EntityIndex = Cart };

        ShotImpact impact = Fired(bodies: true, Standing(Shooter, 0f, Red), riding with { Values = child }, cart).ShouldHaveSingleItem();
        impact.Solid.ShouldNotBeNull().Entity.ShouldBe(Dispenser);
        impact.End.X.ShouldBe(290f, 0.01f);
    }

    /// <remarks>
    /// `UnlinkFromHierarchy` as the cart goes dormant (`c_baseentity.cpp:2113-2119`): its child has its own offset for a place, and
    /// the bullet flies on to the man behind. The test above, its cart still sent, is the control.
    /// </remarks>
    [Test]
    public void Receive_AShotWhereADormantCartsRiderWas_StopsOnTheManBehind()
    {
        const int Cart = 51;
        SyntheticEffects.Placed riding = Solid(50f, Blue);
        Dictionary<string, PropertyValue> child = new(riding.Values, StringComparer.Ordinal) { ["moveparent"] = PropertyValue.FromInt(Cart | (Cart << 11)) };

        Fired(
            bodies: true,
            [Shot(150)],
            [new(100, Cart, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Leave)],
            Standing(Shooter, 0f, Red),
            riding with { Values = child },
            Solid(250f, Blue, type: 0) with { EntityIndex = Cart },
            Standing(Other, 500f, Blue)).ShouldHaveSingleItem().Struck.ShouldBe(Other);
    }

    /// <remarks>The nearest of a man and a building, either way about.</remarks>
    [TestCase(200f, 300f, null)]
    [TestCase(300f, 200f, Scout)]
    public void Receive_AShotAtAManAndABuilding_StopsOnTheNearer(float building, float man, int? struck) =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Solid(building, Blue), Standing(Scout, man, Blue))
            .ShouldHaveSingleItem().Struck.ShouldBe(struck);

    /// <remarks>A dead player is not solid; the living one behind him is the control.</remarks>
    [Test]
    public void Receive_AShotThroughADeadMan_StopsOnTheLivingOneBehind() =>
        Fired(bodies: true, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue, life: 2), Standing(Other, 500f, Blue))
            .ShouldHaveSingleItem().Struck.ShouldBe(Other);

    /// <remarks>With no model to pose, his collision box, `VEC_HULL_MIN` 24 units before his origin, stands in.</remarks>
    [Test]
    public void Receive_AShotAtAManWithNoModel_StopsOnHisCollisionBox()
    {
        ShotImpact impact = Fired(bodies: false, Standing(Shooter, 0f, Red), Standing(Scout, 300f, Blue)).ShouldHaveSingleItem();

        impact.Struck.ShouldBe(Scout);
        impact.End.X.ShouldBe(276f, 0.01f);
    }

    /// <remarks>
    /// The one model set serves every shot of a map, so the second shot must meet the man's bones posed again for it. Half
    /// a second lies between his move and the shot: longer than the interpolation window.
    /// </remarks>
    [Test]
    public void Receive_AShotAtAManWhoMovedSinceTheLast_StopsWhereHeStandsNow()
    {
        IReadOnlyList<ShotImpact> impacts = Fired(
            bodies: true,
            [Shot(100), Shot(150)],
            [new(110, Scout, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_vecOrigin"] = PropertyValue.FromVectorXY(400f, 0f) })],
            Standing(Shooter, 0f, Red),
            Standing(Scout, 300f, Blue));

        impacts.Select(static impact => impact.Struck).ShouldBe([Scout, Scout]);
        impacts.Select(static impact => MathF.Round(impact.End.X)).ShouldBe([290f, 390f]);
    }
}
