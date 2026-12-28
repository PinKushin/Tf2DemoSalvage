using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The recorder's own melee landing (B945): `CTFWeaponBaseMelee::Smack` (`tf_weaponbase_melee.cpp:702-790`), whose sound says
/// what it struck (`OnSwingHit`, `:553-694`) and whose mark is `UTIL_ImpactTrace( &amp;trace, DMG_CLUB )` on anything off his team
/// (`DoMeleeDamage`, `:959-966`). He stands at the origin and swings along +x from a height of 40.
/// </summary>
public sealed partial class ClientShotsPlayerConformanceTests
{
    /// <summary>`DMG_CLUB`.</summary>
    private const int Club = 1 << 7;

    private const int Swung = 30;
    private const int ModelMetal = 9;

    private static OwnSmack Swing(float range = 48f, float half = 18f, float aside = 0f) =>
        new(Shooter, Red, Swung, new Vector3(0f, aside, 40f), Vector3.UnitX, range, half);

    /// <summary>What a swing left at the end of a demo of these entities: its impacts, and the sounds it made.</summary>
    private static (IReadOnlyList<ShotImpact> Impacts, IReadOnlyList<OwnSound> Sounds) Smacked(OwnSmack smack, params SyntheticEffects.Placed[] entities)
    {
        ShotWorld world = new(Empty, Tracing, [])
        {
            Bodies = new HostBodies(static _ => Model()),
            ModelSurface = static _ => ModelMetal,
        };
        StubAppearance appearance = new();
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, Red), .. entities, Scouts], [], [], []),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });

        ClientShots shots = DemoMoments.ShotsOf(host).ShouldNotBeNull();
        shots.Smack(host, smack);
        return ([.. shots.Impacts], [.. host.Entities!.OwnSounds]);
    }

    /// <summary>
    /// `UTIL_BPerformNearMiss`'s trace (`cdll_util.cpp:1360-1376`, B1034): a projectile with nothing in its 400 units sounds from the local player;
    /// one about to hit a man does not, unless he fired it, nor one about to hit a wall 300 units on, but for one of glass (`CONTENTS_WINDOW`).
    /// </summary>
    [TestCase(Scout, null, 100f, 0, true)]
    [TestCase(Scout, null, 0f, 0, false)]
    [TestCase(Scout, Scout, 0f, 0, true)]
    [TestCase(Scout, null, 100f, 0x1, false)]
    [TestCase(Scout, null, 100f, 0x2, true)]
    public void NearMiss_AProjectilesLineAhead_SoundsOnlyWhereItHitsNothing(int man, int? owner, float aside, int wall, bool sounds) =>
        Passed(
            Empty with { Leaves = TfGameMovementConformanceTests.HalfSpace(-1f, 0f, 0f, -300f, wall) },
            owner, aside, static _ => { }, Standing(man, 200f, Blue))
            .ShouldBe(sounds);

    /// <remarks>
    /// The same line with a solid entity 200 units on: the control stops it, and each other differs from the control by one thing `CTraceFilterSimple`
    /// passes over (`util_shared.cpp:212-314`) under a mask with no `CONTENTS_DEBRIS`, `CONTENTS_WINDOW` or `CONTENTS_MOVEABLE`. What its owner owns is
    /// met: the pass entity is the projectile.
    /// </remarks>
    [TestCase(21, -1, null, 0, 0, false, TestName = "NearMiss_AnEntityAhead_IsSilent")]
    [TestCase(1, -1, null, 0, 0, true, TestName = "NearMiss_DebrisAhead_Sounds")]
    [TestCase(21, Arrow, null, 0, 0, true, TestName = "NearMiss_WhatTheProjectileOwnsAhead_Sounds")]
    [TestCase(21, Scout, Scout, 0, 0, false, TestName = "NearMiss_WhatItsOwnerOwnsAhead_IsSilent")]
    [TestCase(21, -1, Dispenser, 0, 0, true, TestName = "NearMiss_TheBuildingThatFiredItAhead_Sounds")]
    [TestCase(21, -1, null, RenderModes.TransColor, 0, true, TestName = "NearMiss_ATransparentEntityAhead_Sounds")]
    [TestCase(21, -1, null, 0, 7, true, TestName = "NearMiss_AnEntityThatPushesAhead_Sounds")]
    public void NearMiss_AnEntityAhead_IsMetByTheRule(int group, int ownedBy, int? firedBy, int renderMode, int moveType, bool sounds) =>
        Passed(
            Empty,
            firedBy,
            0f,
            list =>
            {
                ClientEntity met = list.Get(Dispenser).ShouldNotBeNull();
                (met.RenderMode, met.MoveType) = (renderMode, moveType);
            },
            Solid(200f, Blue, group: group, owner: ownedBy))
            .ShouldBe(sounds);

    /// <remarks>A brush entity 200 units on, whose own frame puts the level's one wall there; for the world it is past the line's end. A door is `MOVETYPE_PUSH`.</remarks>
    [TestCase(0, false)]
    [TestCase(7, true)]
    public void NearMiss_ABrushEntityAhead_IsMetUnlessItPushes(int moveType, bool sounds) =>
        Passed(
            Empty with
            {
                Leaves = TfGameMovementConformanceTests.HalfSpace(-1f, 0f, 0f, -500f),
                BrushModels = [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 0, 0, 0)],
            },
            null,
            0f,
            list =>
            {
                ClientEntity door = list.Create(Door);
                door.IsDormant = false;
                door.ClassName = "CBaseDoor";
                door.ModelPath = "*1";
                door.Origin[0] = -300f;
                door.Collision = new SceneCollision(1, 0, 0) { Maxs = (8f, 8f, 8f) };
                door.MoveType = moveType;
            })
            .ShouldBe(sounds);

    private const int Arrow = 60, Door = 61;

    /// <summary>Whether an arrow at the origin's height, flying along +x, whooshes: from the local player, in the frame's `SimulateEntities`.</summary>
    private static bool Passed(MapLevel level, int? owner, float aside, Action<ClientEntityList> set, params SyntheticEffects.Placed[] entities)
    {
        ShotWorld world = new(level, Tracing, []) { Bodies = new HostBodies(static _ => Model()), ModelSurface = static _ => ModelMetal };
        StubAppearance appearance = new();
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, -500f, Red), .. entities, Scouts], [], [], []),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });
        ClientEntityList made = host.Entities.ShouldNotBeNull();

        set(made);
        DemoMoments.ShotsOf(host).ShouldNotBeNull().NearMiss(
            host, new NearMiss(Arrow, owner, new Vector3(0f, aside, 40f), new Vector3(400f, aside, 40f), "Weapon_Arrow.Nearmiss"));

        if (made.OwnSounds.Count == 0)
        {
            return false;
        }

        made.OwnSounds.ShouldBe(
            [new OwnSound(made.LocalPlayer, string.Empty, "Weapon_Arrow.Nearmiss") { FromWeapon = true, Phase = ClientSoundPhase.Simulate }]);
        return true;
    }

    /// <summary>
    /// His box is what a `MASK_SOLID` line stops on, not his hitboxes, which are 14 further in: the near side is 24 before his
    /// origin (engine.dll `0x18018f510`: only `CONTENTS_HITBOX` asks them).
    /// </summary>
    [Test]
    public void Smack_AManInReach_SoundsAsFleshAndMarksHimOnHisBox()
    {
        (IReadOnlyList<ShotImpact> impacts, IReadOnlyList<OwnSound> sounds) = Smacked(Swing(), Standing(Scout, 60f, Blue));

        ShotImpact impact = impacts.ShouldHaveSingleItem();
        (impact.Struck, impact.Team, impact.DamageType, impact.Place).ShouldBe((Scout, Red, Club, 0));
        impact.End.X.ShouldBe(36f, 0.01f);
        sounds.ShouldBe([new OwnSound(Swung, "melee_hit")]);
    }

    /// <summary>
    /// A line of 48 and then a cube of 18 along it: 40 aside of his path a man is past the line's reach and 2 inside the cube's
    /// (24 + 18); 43 aside he is missed, and a miss makes no sound of its own.
    /// </summary>
    [TestCase(40f, 1)]
    [TestCase(43f, 0)]
    public void Smack_AManBesideTheLine_IsStruckByTheCube(float aside, int struck)
    {
        (IReadOnlyList<ShotImpact> impacts, IReadOnlyList<OwnSound> sounds) = Smacked(Swing(aside: aside), Standing(Scout, 60f, Blue));

        (impacts.Count, sounds.Count).ShouldBe((struck, struck));
    }

    /// <summary>
    /// The same swing asked while it is predicted (B947) says whom it would meet, or that it meets a building or nothing, and leaves no mark and no
    /// sound; before a map it cannot say.
    /// </summary>
    [TestCase(40f, true, Scout)]
    [TestCase(43f, false, null)]
    public void Struck_ASwing_SaysWhomItMeetsAndLeavesNothing(float aside, bool hit, int? man)
    {
        ShotWorld world = new(Empty, Tracing, []) { Bodies = new HostBodies(static _ => Model()), ModelSurface = static _ => ModelMetal };
        StubAppearance appearance = new();
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([Standing(Shooter, 0f, Red), Standing(Scout, 60f, Blue), Scouts], [], [], []),
            list: () => new ClientEntityList(_ => false) { TempEntities = new ClientShots(() => world, () => appearance) });
        ClientShots shots = DemoMoments.ShotsOf(host).ShouldNotBeNull();

        shots.Struck(host, Swing(aside: aside)).ShouldBe(new SwingStruck(hit, man));

        (shots.Impacts.Count, host.Entities!.OwnSounds.Count).ShouldBe((0, 0));
        new ClientShots(static () => null, () => appearance).Struck(host, Swing()).ShouldBeNull();
        host.Entities.SwingTrace.ShouldBeNull("the host lends it for the prediction alone");
    }

    /// <summary>The range is the swing's: his box is 76 away, past 48 and the cube's 18 with it (66), and within a sword's 72 and 18 (90).</summary>
    [TestCase(48f, 100f, 0)]
    [TestCase(72f, 100f, 1)]
    public void Smack_AManFurtherOff_IsStruckByTheLongerSwing(float range, float at, int struck) =>
        Smacked(Swing(range), Standing(Scout, at, Blue)).Impacts.Count.ShouldBe(struck);

    /// <summary>
    /// A building sounds as the world (`WeaponSound( MELEE_HIT_WORLD )`), its surface its model's own `$surfaceprop`, since no hitbox
    /// was asked.
    /// </summary>
    [Test]
    public void Smack_AnEnemysBuilding_SoundsAsTheWorldAndMarksItsModelsSurface()
    {
        (IReadOnlyList<ShotImpact> impacts, IReadOnlyList<OwnSound> sounds) = Smacked(Swing(), Solid(60f, Blue));

        ShotImpact impact = impacts.ShouldHaveSingleItem();
        impact.Solid.ShouldBe(new StruckSolid(Dispenser, Blue, ModelMetal));
        impact.End.X.ShouldBe(30f, 0.01f);
        sounds.ShouldBe([new OwnSound(Swung, "melee_hit_world")]);
    }

    /// <summary>
    /// `CTFWrench::Smack` (`tf_weapon_wrench.cpp:145-199`): a building of his own team within 70 takes the swing, and the client plays
    /// nothing, as the server sends that sound past prediction (`CDisablePredictionFiltering`, `:122`). An enemy's is the ordinary
    /// smack, and so is any with another weapon; and the wrench's look ignores a man in front.
    /// </summary>
    [TestCase(true, Red, 0)]
    [TestCase(true, Blue, 1)]
    [TestCase(false, Red, 1)]
    public void Smack_AWrenchAtABuilding_IsSilentOnItsOwnTeams(bool wrench, int team, int sounds) =>
        Smacked(Swing() with { Wrench = wrench }, Solid(60f, team)).Sounds.Count.ShouldBe(sounds);

    /// <summary>Its look goes 70 with a cube of 18, past the 48 the smack itself has: a friendly dispenser 110 off is found, and the man between is not hit.</summary>
    [Test]
    public void Smack_AWrenchAtAFarBuildingBehindAMan_FindsTheBuildingAndLeavesHim() =>
        Smacked(Swing() with { Wrench = true }, Solid(110f, Red), Standing(Scout, 60f, Blue)).Impacts.ShouldBeEmpty();

    /// <summary>
    /// His own building is owned by him, and `PassServerEntityFilter` passes it (`util_shared.cpp:226`): a swing of anything goes
    /// through it, while the wrench's look has no one to pass over (`CTraceFilterIgnorePlayers( NULL, … )`) and finds it.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Smack_HisOwnBuilding_StopsOnlyTheWrenchsLook(bool wrench) =>
        Smacked(Swing(range: 72f) with { Wrench = wrench }, Solid(60f, Red, owner: Shooter), Standing(Scout, 100f, Blue))
            .Impacts.Count.ShouldBe(wrench ? 0 : 1);

    /// <summary>
    /// `set_dmg_apply_to_sapper` (the Homewrecker, `DoSwingTrace`, `tf_weaponbase_melee.cpp:462-489`) looks past the men for a building
    /// of his own team with a sapper on it, and takes that before the enemy between. The controls: no sapper on it, another team's,
    /// and a weapon without the attribute.
    /// </summary>
    [TestCase(true, true, Red, true)]
    [TestCase(true, false, Red, false)]
    [TestCase(true, true, Blue, false)]
    [TestCase(false, true, Red, false)]
    public void Smack_ASappedBuildingBehindAMan_IsStruckFirstByAHomewrecker(bool sappers, bool sapped, int team, bool building)
    {
        ShotImpact impact = Smacked(
            Swing(range: 72f) with { Sappers = sappers }, Solid(100f, team, sapped: sapped), Standing(Scout, 60f, Blue)).Impacts.ShouldHaveSingleItem();

        (impact.Solid is not null, impact.Struck).ShouldBe((building, building ? null : Scout));
    }

    /// <summary>The Hot Hand names its own sounds.</summary>
    [Test]
    public void Smack_AWeaponThatNamesItsSounds_PlaysThem() =>
        Smacked(Swing() with { Sounds = ("Flesh", "World") }, Standing(Scout, 60f, Blue)).Sounds.ShouldBe([new OwnSound(Swung, "melee_hit", "Flesh")]);

    /// <summary>A teammate stops the swing and sounds as flesh; his mark is judged by the drawing, off the team the impact names.</summary>
    [Test]
    public void Smack_ATeammate_SoundsAsFlesh() =>
        Smacked(Swing(), Standing(Scout, 60f, Red)).Sounds.ShouldBe([new OwnSound(Swung, "melee_hit")]);
}
