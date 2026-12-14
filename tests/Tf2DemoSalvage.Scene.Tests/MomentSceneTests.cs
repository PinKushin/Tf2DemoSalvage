using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Rebuilding the scene for one moment: what is drawn, what is packed, and in which order.
/// </summary>
/// <remarks>
/// **This was <c>MainForm.ShowMoment</c> and the four members it drove**, so none of it had a test —
/// reaching it meant constructing a <c>MainForm</c>, which needs an STA thread, a Direct3D device
/// and the desktop lock (B188, B184).
///
/// The builder is told what it needs through <see cref="MomentInfo"/> rather than reaching for it,
/// which is <c>SetupRenderInfo_t</c>'s arrangement (<c>clientleafsystem.h:75</c>).
///
/// **What is NOT covered here, said rather than left to look covered: the phase ORDER.**
/// <c>cdll_client_int.cpp:2188-2210</c> runs <c>UpdateClientSideAnimations()</c> →
/// <c>SimulateEntities()</c> → <c>ThreadedBoneSetup()</c>, so sequence selection happens before
/// simulation and before any bone is built — and getting it wrong does not fail, it draws the
/// previous frame's pose. Nothing below would notice if the two were swapped.
///
/// It is not covered because the distinguishing input is expensive: with an empty model set
/// <c>SequenceFor</c> answers -1 and neither order does anything, so the test needs a packed model
/// carrying a real sequence table. That is the same trap
/// <c>APropWithNoSpeed_LeavesItsSequenceAlone</c> fell into once — it passed with its guard removed.
/// <c>UpdateClientSideAnimationsTests</c> covers the pass itself; only its POSITION here is open.
/// </remarks>
public sealed class MomentSceneTests
{
    [Test]
    public void Build_WithProps_DrawsThem()
    {
        // The baseline every other case here is measured against. Without it, a test asserting that
        // something is FILTERED cannot tell filtering from "nothing is ever drawn".
        MomentScene scene = Scene();

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5)], Info());

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([5]);
    }

    [Test]
    public void Build_WithPlayers_TurnsThemIntoProps()
    {
        // **A player is a model at a pose, which is what the prop path already draws.** Ours needs
        // this step only because `DemoTimeline` splits `PlayerTracks` from `Props`; Valve has no
        // equivalent, since a player is already a `C_BaseAnimating` in the renderables list.
        MomentScene scene = Scene();

        scene.Build([Soldier(entity: 3)], [], Info());

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldContain(3);
    }

    [Test]
    public void Build_WithAnAppearance_GivesAPlayerTheirWeaponsAnimationSlot()
    {
        // **This is the assertion for the thing that was nearly lost.** `EnsureWeaponRoles` is what
        // populates the roles, `GameAppearance` captures them, and `WeaponSuffix` lands on the pose's
        // `Slot` (`PlayerProps.cs:154`) — which is what picks a soldier's rocket-launcher animation
        // over the generic primary one.
        //
        // **Dropping any link in that chain does not fail.** Every suffix answers null, the pose
        // falls back, and a green suite says nothing. Only reading the value out the far end can
        // tell, which is why the observable here is `Pose.Slot` rather than "did it run".
        MomentScene scene = Scene();

        scene.Build([Soldier(entity: 3) with { WeaponClass = "tf_weapon_rocketlauncher" }], [], Info());

        scene.Drawn.Single(prop => prop.EntityIndex == 3).Pose.Slot.ShouldBe("PRIMARY");
    }

    /// <remarks>
    /// **The moment's server time is the clock `GetSkin` judges a hidden-unless-damaged übercharge at** (B776):
    /// `gpGlobals->curtime &lt; GetLastDamageTimeMvMOnly() + 2.0f` (c_tf_player.cpp:7828-7829). Damaged at 10 s, a RED
    /// player is übered (skin 2) at 11 s and back in his team skin (0) at 13 s. A build that dropped the time would judge
    /// both moments at 0 and draw skin 2 at 13 s.
    /// </remarks>
    [TestCase(11f, 2, TestName = "Build_AHiddenUnlessDamagedPlayerOneSecondAfterDamage_IsDrawnUbered")]
    [TestCase(13f, 0, TestName = "Build_AHiddenUnlessDamagedPlayerThreeSecondsAfterDamage_IsDrawnInHisTeamSkin")]
    public void Build_TheMomentsServerTime_DecidesTheHiddenUnlessDamagedSkin(float serverTime, int skin)
    {
        MomentScene scene = Scene();
        ScenePlayer bot = Soldier(entity: 3) with
        {
            // TF_COND_INVULNERABLE (5) and TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED (51, bit 19 of m_nPlayerCondEx).
            Conditions = new PlayerConditions(
                1 << PlayerConditions.Invulnerable,
                1 << (PlayerConditions.InvulnerableHideUnlessDamaged - 32),
                0,
                0,
                0),
            LastDamageTimeMvMOnly = 10f,
        };

        scene.Build([bot], [], Info() with { ServerTime = serverTime });

        scene.Drawn.Single(prop => prop.EntityIndex == 3).Pose.Skin.ShouldBe(skin);
    }

    [Test]
    public void Build_WhenTheWeaponRolesWereNeverRead_DrawsThePlayerWithNoSlot()
    {
        // **This is the exact regression, reproduced.** Dropping `EnsureWeaponRoles` does NOT leave
        // the appearance null — the class models are read when the archives open, so `ModelOf` keeps
        // working and the player is still drawn. Only `WeaponSuffix` goes null, and the animation
        // falls back to the generic primary form.
        //
        // So the distinguishing input is an appearance that knows the models and not the roles,
        // which is a state the null object cannot express — asserting against THAT would have been
        // measuring a different, louder failure.
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), new RecordingLogger())
        {
            Appearance = new Appearance { RolesKnown = false },
        };

        scene.Build([Soldier(entity: 3) with { WeaponClass = "tf_weapon_rocketlauncher" }], [], Info());

        scene.Drawn.Single(prop => prop.EntityIndex == 3).Pose.Slot.ShouldBeNull();
    }

    [Test]
    public void Build_WithNoAppearanceSet_DrawsNoPlayersAndSaysSo()
    {
        // **A null object is the right default and it hides a missed wiring, so it has to say so.**
        // It answers null to everything, including the model — so nobody is drawn at all, which is
        // silent in a viewer that may legitimately have no TF2 installed. That is the shape
        // `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring` records, where 193 converted
        // call sites lost 202 log lines and the suite stayed green.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        scene.Build([Soldier(entity: 3) with { WeaponClass = "tf_weapon_rocketlauncher" }], [], Info());

        scene.Drawn.ShouldBeEmpty();
        log.Count("no player appearance").ShouldBe(1);
    }

    [Test]
    public void Build_WithNoAppearanceOverManyFrames_SaysSoOnce()
    {
        // A wiring warning repeated sixty times a second is how a real warning stops being read —
        // which is B191 from the other direction.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        for (int frame = 0; frame < 5; frame++)
        {
            scene.Build([Soldier(entity: 3)], [], Info() with { Tick = frame });
        }

        log.Count("no player appearance").ShouldBe(1);
    }

    [Test]
    public void Build_WithAnAppearance_SaysNothingAboutIt()
    {
        // The other half of the pair: a correctly wired scene must be silent, or the line is noise
        // that gets filtered out and stops being read.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log)
        {
            Appearance = new Appearance(),
        };

        scene.Build([Soldier(entity: 3)], [], Info());

        log.Count("no player appearance").ShouldBe(0);
    }

    [Test]
    public void Build_WithNoPlayersAndNoAppearance_SaysNothing()
    {
        // A viewer with no demo open draws no players, so an unwired appearance is not yet a fault —
        // reporting it every frame from startup is how a real warning stops being noticed.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        log.Count("no player appearance").ShouldBe(0);
    }

    [Test]
    public void Build_InFirstPerson_DropsThePlayerBeingLookedThrough()
    {
        // **The engine does not draw the player whose eyes you are using.** Without this the view is
        // the inside of the recorder's own model — which is exactly what the first capture showed.
        MomentScene scene = Scene();

        scene.Build(
            [Soldier(entity: 3), Soldier(entity: 4)],
            [],
            Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye() });

        // The FOLLOWED player is the one dropped; everyone else is still drawn. Getting this
        // backwards was my first version of the test, and the code was right.
        scene.Drawn.Select(prop => prop.EntityIndex).ShouldNotContain(3);
        scene.Drawn.Select(prop => prop.EntityIndex).ShouldContain(4);
    }

    /// <remarks>
    /// **The followed player is built for a monitor and for nothing else** (B511): `C_BasePlayer::ShouldDraw` is false in
    /// first person, so the engine reaches his bones only from `ForceTempForceDraw` or `AddDecal`. The output a monitor
    /// draws is <see cref="MomentScene.UndrawnInstances"/>; with a monitor it holds him, without one it is empty.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Pose_InFirstPersonWithAMonitorOrNot_BuildsTheFollowedPlayerOnlyForOne(bool monitor)
    {
        // Geometry, or the pass builds nothing either way and the false case cannot fail. Entity 3 IS the followed one.
        MomentScene scene = Posable();
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye() };

        scene.Build([], [Prop("models/props/crate.mdl", entity: 3), Prop("models/props/crate.mdl", entity: 5)], info);
        MomentPhases phases = scene.Pose(info, monitor: monitor);

        scene.UndrawnInstances.Count.ShouldBe(monitor ? 1 : 0);
        phases.UndrawnCensus.Props.ShouldBe(1, "B594's census counts what the pass was handed either way");
        phases.UndrawnCensus.Instances.ShouldBe(monitor ? 1 : 0);
        scene.Instances.Count.ShouldBe(1, "the control: the world pass draws the other one either way");
    }

    /// <remarks>
    /// **A pose after a hand-off writes the other half's lists** (B581 rung 3, <see cref="PoseHalvesConformanceTests"/>):
    /// the frame handed keeps its instance list, and the matrices in it, while the next frame is posed.
    /// </remarks>
    [Test]
    public void Pose_AfterAHandOff_WritesTheOtherListAndLeavesTheHandedOneStanding()
    {
        MomentScene scene = Posable();
        long handOffs = 0;
        scene.HandOffs = () => handOffs;
        MomentInfo info = Info();

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5) with { Pose = new ScenePose { X = 10f } }], info);
        scene.Pose(info);
        IReadOnlyList<ModelInstance> handed = scene.Instances;
        float x = handed[0].Matrix[12];

        handOffs = 1;
        scene.Build([], [Prop("models/props/crate.mdl", entity: 5) with { Pose = new ScenePose { X = 70f } }], info);
        scene.Pose(info);

        scene.Instances.ShouldNotBeSameAs(handed);
        handed.Count.ShouldBe(1, "the handed list was cleared by the next pose");
        handed[0].Matrix[12].ShouldBe(x, "the handed matrix was rewritten by the next pose");
        scene.Instances[0].Matrix[12].ShouldBe(70f, 1e-4f);
    }

    /// <remarks>The undrawn list, which a monitor draws, keeps its half the same way (B581 rung 3, B511).</remarks>
    [Test]
    public void Pose_AfterAHandOff_WritesTheOtherUndrawnListAndLeavesTheHandedOneStanding()
    {
        MomentScene scene = Posable();
        long handOffs = 0;
        scene.HandOffs = () => handOffs;
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye() };

        // Entity 3 is the followed one, so the undrawn pass poses him; 5 is drawn, so the world pass loads the model.
        scene.Build(
            [],
            [Prop("models/props/crate.mdl", entity: 3) with { Pose = new ScenePose { X = 10f } }, Prop("models/props/crate.mdl", entity: 5)],
            info);
        scene.Pose(info, monitor: true);
        IReadOnlyList<ModelInstance> handed = scene.UndrawnInstances;
        handed.Count.ShouldBe(1, "the control: the undrawn pass posed the followed player");
        float x = handed[0].Matrix[12];

        handOffs = 1;
        scene.Build(
            [],
            [Prop("models/props/crate.mdl", entity: 3) with { Pose = new ScenePose { X = 70f } }, Prop("models/props/crate.mdl", entity: 5)],
            info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.ShouldNotBeSameAs(handed);
        handed[0].Matrix[12].ShouldBe(x, "the handed undrawn matrix was rewritten by the next pose");
        scene.UndrawnInstances[0].Matrix[12].ShouldBe(70f, 1e-4f);
    }

    /// <remarks>The viewmodel list keeps its half the same way (B581 rung 3).</remarks>
    [Test]
    public void Pose_AfterAHandOff_WritesTheOtherViewmodelListAndLeavesTheHandedOneStanding()
    {
        MomentScene scene = Posable();
        long handOffs = 0;
        scene.HandOffs = () => handOffs;
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(WeaponSchema), new RecordingLogger());
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/c_models/c_soldier_arms.mdl", Sequence: 0, PlaybackRate: 1f, OwnerEntityIndex: 3, Slot: SceneViewmodel.MainHand),
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };

        scene.Build([Soldier(entity: 3) with { WeaponItem = 205 }], [], info);
        scene.Pose(info);
        IReadOnlyList<ModelInstance> handed = scene.ViewmodelInstances;
        handed.Count.ShouldBe(2, "the control: arms and weapon were posed");

        // The next frame holds the arms alone, so a pose into the handed list would leave it with one.
        handOffs = 1;
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/c_models/c_soldier_arms.mdl", Sequence: 0, PlaybackRate: 1f, OwnerEntityIndex: 3, Slot: SceneViewmodel.MainHand),
        };
        scene.Build([Soldier(entity: 3)], [], info);
        scene.Pose(info);

        scene.ViewmodelInstances.Count.ShouldBe(1, "the control: this frame's pose holds the arms alone");
        scene.ViewmodelInstances.ShouldNotBeSameAs(handed);
        handed.Count.ShouldBe(2, "the handed viewmodel list was rewritten by the next pose");
    }

    /// <remarks>The control: with no hand-off between, a second pose rebuilds the same list (a seek's replays).</remarks>
    [Test]
    public void Pose_TwiceWithNoHandOffBetween_RebuildsTheSameList()
    {
        MomentScene scene = Posable();
        scene.HandOffs = () => 3;
        MomentInfo info = Info();

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5)], info);
        scene.Pose(info);
        IReadOnlyList<ModelInstance> first = scene.Instances;

        scene.Pose(info);

        scene.Instances.ShouldBeSameAs(first);
    }

    /// <remarks>
    /// **A monitor's draw of the followed player is an ordinary model draw**, so it lights through the light cache with
    /// flags `0xf` (`0x1800f1bd0` → `LightcacheGet` `0x1801b9cd0`), dynamic lights included (`0x1801b7a10`), exactly as
    /// the world pass does — not through the uncached point lookup. The recorder's fireball beside him is the probe.
    /// </remarks>
    [Test]
    public void Pose_TheMonitorsFollowedPlayerBesideTheRecordersFireball_TakesItAsALocalLight()
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([]);
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 60f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");
        SceneProp followed = Prop("models/props/crate.mdl", entity: 3) with { Pose = new ScenePose { Z = 20f } };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = 9, EyeCamera = Eye() };

        // Entity 5 is a drawn crate far from the fireball: the world pass loads the model the undrawn pass shares.
        SceneProp far = Prop("models/props/crate.mdl", entity: 5) with { Pose = new ScenePose { X = 5000f, Z = 20f } };

        scene.Build([], [followed, far, fireball], info);
        scene.Pose(info, monitor: true);

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([5, 300], ignoreOrder: true);
        scene.UndrawnInstances.Count.ShouldBe(1);
        scene.UndrawnInstances[0].Locals!.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **The zoomed LOCAL player is hidden from every view** (B598): `C_TFPlayer::ShouldDraw` returns false for
    /// `this == GetLocalTFPlayer()` in `TF_COND_ZOOMED` (`c_tf_player.cpp:8014-8020`), `C_TFWearable::ShouldDraw` hides
    /// his cosmetics by the same test (`tf_item_wearable.cpp:338-340`), and `C_BaseCombatWeapon::ShouldDraw` hides his
    /// weapon because its owner does not draw (`c_basecombatweapon.cpp:427-431`). The local player is the recorder; a
    /// SourceTV recording's is the spectator, never zoomed, so nobody is hidden there.
    /// </remarks>
    [TestCase(3, true, false)]
    [TestCase(3, false, true)]
    [TestCase(null, true, true)]
    public void Build_TheRecorderZoomedOrNot_HidesHimAndHisCosmeticsOnlyWhenZoomed(int? recorder, bool zoomed, bool drawn)
    {
        MomentScene scene = Scene();
        ScenePlayer sniper = Soldier(entity: 3) with { Conditions = zoomed ? new(1 << 1, 0, 0, 0, 0) : default };
        SceneProp hat = new(40, "models/props/crate.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: 3);

        scene.Build([sniper, Soldier(entity: 4)], [hat], Info() with { Recorder = recorder });

        int[] entities = [.. scene.Drawn.Select(prop => prop.EntityIndex)];
        entities.Contains(3).ShouldBe(drawn);
        entities.Contains(40).ShouldBe(drawn);
        entities.ShouldContain(4, "the control: another player is drawn either way");
    }

    /// <remarks>
    /// **A recorder whose custom model is not visible to himself is hidden the same way** (B765): the test sits just above
    /// the zoom's in `C_TFPlayer::ShouldDraw` (`c_tf_player.cpp:8008-8012`). The timeline sets it on the recorder only;
    /// another player carrying it is the control, drawn. **His cosmetics stay**: `C_TFWearable::ShouldDraw` repeats the
    /// zoom's test (`tf_item_wearable.cpp:338-340`) and not this one. His weapon goes, its owner not drawing
    /// (`c_basecombatweapon.cpp:427-431`), **and the wearable his weapon controls goes with it** (B770,
    /// `tf_item_wearable.cpp:389-396`).
    /// </remarks>
    [TestCase(3, false, TestName = "Build_TheRecorderHiddenFromHimself_IsNotDrawnButHisHatIs")]
    [TestCase(4, true, TestName = "Build_AnotherPlayerHiddenFromHimself_IsDrawn")]
    public void Build_ACustomModelHiddenFromSelf_HidesOnlyTheRecorder(int recorder, bool drawn)
    {
        MomentScene scene = Scene();
        ScenePlayer robot = Soldier(entity: 3) with { CustomModelHiddenFromSelf = true, ActiveWeapon = 41 };
        SceneProp hat = new(40, "models/props/crate.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: 3);
        SceneProp gun = new(41, "models/props/crate.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: 3)
        {
            WeaponState = 2,
        };
        SceneProp lights = new(42, "models/props/crate.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: 3, OwnedBy: 3)
        {
            ClassName = "CTFWearable",
            WeaponAssociatedWith = (41, 0),
        };

        scene.Build([robot, Soldier(entity: 4)], [hat, gun, lights], Info() with { Recorder = recorder });

        int[] entities = [.. scene.Drawn.Select(prop => prop.EntityIndex)];
        (entities.Contains(3), entities.Contains(41), entities.Contains(42)).ShouldBe((drawn, drawn, drawn));
        entities.ShouldContain(40, "TF2 keeps his cosmetics either way");
    }

    /// <remarks>
    /// **And a monitor does not bring him back**: `ForceTempForceDraw` (`viewrender.cpp:3266-3287`) only reaches
    /// `C_BasePlayer::ShouldDraw`, and the zoom test above returns before `BaseClass::ShouldDraw` is called.
    /// </remarks>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Pose_InFirstPersonWithAMonitorWhileZoomedOrNot_HandsTheMonitorNothingWhenZoomed(bool zoomed, int instances)
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        ScenePlayer sniper = Soldier(entity: 3) with { Conditions = zoomed ? new(1 << 1, 0, 0, 0, 0) : default };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = 3, EyeCamera = Eye() };

        // Entity 4 is drawn, so the world pass loads the model the undrawn pass shares.
        scene.Build([sniper, Soldier(entity: 4)], [], info);
        MomentPhases phases = scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Count.ShouldBe(instances);
        phases.UndrawnCensus.Props.ShouldBe(instances, "zoomed, he leaves the monitor's pass for the never-posed one");
    }

    /// <remarks>
    /// **A monitor shows the followed player's gear by its own `ShouldDraw`** (B769): `ForceTempForceDraw` reaches the
    /// player only, so a control-stunned player's weapon stays hidden in the mirror (`tf_weaponbase.cpp:3219-3220`).
    /// SourceTV, in his eyes: he is not the local player, so his weapon would otherwise be drawn there
    /// (`c_basecombatweapon.cpp:422-440`). The wearable his weapon controls goes with it (B770,
    /// `tf_item_wearable.cpp:389-396`). Unstunned, the monitor holds him, his weapon and its wearable, the control.
    /// </remarks>
    [TestCase(true, 1, TestName = "Pose_AMonitorOfAControlStunnedPlayer_ShowsNoWeapon")]
    [TestCase(false, 3, TestName = "Pose_AMonitorOfAnUnstunnedPlayer_ShowsHisWeapon")]
    public void Pose_AMonitorOfTheFollowedPlayer_ShowsHisWeaponByItsOwnRule(bool stunned, int instances)
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        ScenePlayer followed = Soldier(entity: 3) with
        {
            Conditions = stunned ? new(1 << PlayerConditions.Stunned, 0, 0, 0, 0) : default,
            StunFlags = 2,
            StunIndex = 0,
            ActiveWeapon = 41,
        };
        SceneProp gun = Prop("models/props/crate.mdl", entity: 41) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            WeaponState = EntityState.WeaponActive,
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = null, EyeCamera = Eye() };

        // Entities 4 and 5 are drawn, so the world pass loads the models the monitor's pass shares.
        SceneProp lights = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            ClassName = "CTFWearable",
            WeaponAssociatedWith = (41, 0),
        };
        scene.Build([followed, Soldier(entity: 4)], [gun, lights, Prop("models/props/crate.mdl", entity: 5)], info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Count.ShouldBe(instances);
    }

    /// <remarks>
    /// **A wearable its weapon controls goes when the weapon does** (B770): a control stun hides the weapon
    /// (`tf_weaponbase.cpp:3219-3220`), and `CTFWearable::ShouldDraw` hides the wearable whose `!pWeapon->ShouldDraw()`
    /// (`tf_item_wearable.cpp:389-396`). An untied hat stays, and unstunned both draw, the controls.
    /// </remarks>
    [TestCase(true, false, TestName = "Build_AControlStunnedPlayersTiedWearable_IsNotDrawn")]
    [TestCase(false, true, TestName = "Build_AnUnstunnedPlayersTiedWearable_IsDrawn")]
    public void Build_APlayersTiedWearable_GoesWithItsWeapon(bool stunned, bool lightsDrawn)
    {
        MomentScene scene = Scene();
        ScenePlayer soldier = Soldier(entity: 3) with
        {
            Conditions = stunned ? new(1 << PlayerConditions.Stunned, 0, 0, 0, 0) : default,
            StunFlags = 2,
            StunIndex = 0,
            ActiveWeapon = 41,
        };
        SceneProp gun = Prop("models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", entity: 41) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            WeaponState = EntityState.WeaponActive,
            BoneMerged = true,
            SerialNumber = 7,
        };
        SceneProp lights = Prop("models/weapons/c_models/c_rocketlauncher/festive_lights.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            WeaponAssociatedWith = (41, 7),
        };
        SceneProp hat = Prop("models/player/items/soldier/hat.mdl", entity: 43) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
        };

        scene.Build([soldier], [gun, lights, hat], Info());

        (scene.Drawn.Any(prop => prop.EntityIndex == 42), scene.Drawn.Any(prop => prop.EntityIndex == 43))
            .ShouldBe((lightsDrawn, true));
    }

    /// <remarks>
    /// **A monitor shows the followed player's items by their own `ShouldDraw`, the vision filter too** (B772): it is the
    /// first line of `CEconEntity::ShouldDraw` (`econ_entity.cpp:1800`), and `ForceTempForceDraw` reaches the player only
    /// (`viewrender.cpp:3266-3287`). A Pyroland item with no recorder to see it stays out of the mirror; an ordinary hat
    /// is the control.
    /// </remarks>
    [TestCase(738, 1, TestName = "Pose_AMonitorOfAPlayerWearingAnItemNobodyHasTheVisionFor_ShowsHimWithoutIt")]
    [TestCase(100, 2, TestName = "Pose_AMonitorOfAPlayerWearingAnOrdinaryItem_ShowsHimWithIt")]
    public void Pose_AMonitorOfTheFollowedPlayer_FiltersHisItemsByVision(int item, int instances)
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(VisionSchema), new RecordingLogger());
        SceneProp worn = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = item,
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = null, EyeCamera = Eye() };

        // Entities 4 and 5 are drawn, so the world pass loads the models the monitor's pass shares.
        scene.Build([Soldier(entity: 3), Soldier(entity: 4)], [worn, Prop("models/props/crate.mdl", entity: 5)], info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Count.ShouldBe(instances);
    }

    /// <remarks>
    /// **An econ item's dormancy is its own entity's, as the moment says** (B69 part 5): <c>CEconEntity::SetDormant</c>
    /// (econ_entity.cpp:994-1001). The wearer is in view in both cases; only the hat's own answer moves.
    /// </remarks>
    [TestCase(true, TestName = "Build_AnUnusualHatItselfDormant_HandsItsEffectsADormantItem")]
    [TestCase(false, TestName = "Build_AnUnusualHatNotDormant_HandsItsEffectsALiveItem")]
    public void Build_AnUnusualHat_TakesItsOwnDormancy(bool hatDormant)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 300,
        };
        ScenePlayer wearer = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 300, new EconAttributeWire([], [], false), false)],
        };

        scene.Build([wearer], [hat], Info() with { EntityDormant = entity => hatDormant && entity == 42 });

        scene.EconItems.ShouldHaveSingleItem().Dormant.ShouldBe(hatDormant);
    }

    /// <remarks>
    /// **A seek or a level load into a dormant owner's spell decides his live item as playing through did** (B69 review 6):
    /// the client keeps the item and decides it with him dormant (econ_entity.cpp:1224-1262, :1249); playing through carries
    /// his last record from the frame before his spell, and a seek, with no such frame, finds the same record where he was
    /// last received — the tick before his spell began. Cases: played through (100 then 101); a seek back (100 then 60);
    /// a level load between. The control: a seek with no spell start known carries nothing.
    /// </remarks>
    [TestCase("played", true, true)]
    [TestCase("seek", true, true)]
    [TestCase("level", true, true)]
    [TestCase("seek", false, false)]
    [TestCase("level", false, false)]
    public void Build_ADormantOwnersItem_IsDecidedAfterASeekAsPlayingThrough(string route, bool spellKnown, bool carried)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 300,
        };
        ScenePlayer wearer = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 300, new EconAttributeWire([], [], false), false)],
        };
        scene.EarlierPlayer = (tick, entity) => entity == 3 && tick < 50 ? wearer : null;
        MomentInfo asleep = Info() with
        {
            CurrentTick = route == "played" ? 101 : 60,
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => spellKnown && entity == 3 ? 50 : null,
        };

        scene.Build([wearer], [hat], Info() with { CurrentTick = 100 });
        scene.EconItems.ShouldHaveSingleItem("the control: awake, decided");

        if (route == "level")
        {
            scene.LevelShutdownPreEntity();
            asleep = asleep with { CurrentTick = 101 };
        }

        scene.Build([], [hat], asleep);

        scene.EconItems.Any(item => item.Entity == 42).ShouldBe(carried || route == "played");
    }

    /// <remarks>
    /// **A forward seek into a dormant owner's spell decides his item from the state last received, not the frame before the
    /// seek** (B69 fourth round, item 2): the client keeps a dormant entity's last received state (econ_entity.cpp:1224-1262).
    /// Played at 100 with the hat's effect attribute; the attribute gone at 140; asleep from 150; landed at 200. The state at
    /// 149 has no systems, so nothing is decided. The control: the same seek with the attribute still there at 149 decides it.
    /// </remarks>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void Build_AForwardSeekIntoADormantSpell_DecidesFromTheLastReceivedState(bool keptAt149, bool decided)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 301,
        };
        EconAttributeValue[] effect = [new EconAttributeValue(134, System.BitConverter.SingleToInt32Bits(13f))];
        ScenePlayer at100 = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 301, new EconAttributeWire(effect, [], false), false)],
        };
        ScenePlayer at149 = keptAt149
            ? at100
            : Soldier(entity: 3) with { Items = [new SceneItem(42, "CTFWearable", 301, new EconAttributeWire([], [], false), false)] };
        scene.EarlierPlayer = (tick, entity) => entity == 3 && (int)tick == 149 ? at149 : null;

        scene.Build([at100], [hat], Info() with { CurrentTick = 100 });
        scene.EconItems.ShouldHaveSingleItem("the subject: awake at 100, with the effect");

        scene.Build([], [hat], Info() with
        {
            CurrentTick = 200,
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => entity == 3 ? 150 : null,
        });

        scene.EconItems.Any(item => item.Entity == 42).ShouldBe(decided);
    }

    /// <remarks>
    /// **A dormant owner's held record is the source's, so a new source or a new level asks again** (B69 fifth round, item 2):
    /// the record is the client's last received state of THIS recording's entity (econ_entity.cpp:1224-1262); another demo on
    /// the same map, its owner's spell starting on the same tick, is not that entity. First answer: the hat with no effect;
    /// after the change, with it. Held across the change, the first answer would still decide nothing.
    /// </remarks>
    [TestCase("source")]
    [TestCase("level")]
    public void Build_TheSameSpellAfterTheSourceOrLevelChanges_AsksAgain(string change)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 301,
        };
        EconAttributeValue[] effect = [new EconAttributeValue(134, System.BitConverter.SingleToInt32Bits(13f))];
        ScenePlayer plain = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 301, new EconAttributeWire([], [], false), false)],
        };
        ScenePlayer unusual = plain with
        {
            Items = [new SceneItem(42, "CTFWearable", 301, new EconAttributeWire(effect, [], false), false)],
        };
        ScenePlayer record = plain;
        scene.EarlierPlayer = (_, entity) => entity == 3 ? record : null;
        MomentInfo asleep = Info() with
        {
            CurrentTick = 60,
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => entity == 3 ? 50 : null,
        };

        scene.Build([], [hat], asleep);
        scene.EconItems.ShouldBeEmpty("the first source's record: no effect");

        record = unusual;

        if (change == "source")
        {
            scene.EarlierPlayer = (_, entity) => entity == 3 ? record : null;
        }
        else
        {
            scene.LevelShutdownPreEntity();
        }

        scene.Build([], [hat], asleep with { CurrentTick = 61 });
        scene.EconItems.ShouldHaveSingleItem().Entity.ShouldBe(42);
    }

    /// <remarks>
    /// **A new source forgets the owners' last records too, not only the dormant answers** (B69 fifth round review): the record
    /// a live frame kept is the old recording's entity. The subject: a live owner with an effect at tick 60, then the same
    /// entity dormant at 70 with nothing the source holds; the old record must not decide his item. The control is the same
    /// sequence on the same source, where the record IS his and decides it.
    /// </remarks>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Build_ADormantOwnerAfterASourceChange_ForgetsTheOldSourcesRecord(bool newSource, bool decided)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 301,
        };
        EconAttributeValue[] effect = [new EconAttributeValue(134, System.BitConverter.SingleToInt32Bits(13f))];
        ScenePlayer unusual = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 301, new EconAttributeWire(effect, [], false), false)],
        };
        scene.EarlierPlayer = (_, _) => null;

        scene.Build([unusual], [hat], Info() with { CurrentTick = 60 });
        scene.EconItems.ShouldHaveSingleItem().Entity.ShouldBe(42, "the control: live, the effect decides his item");

        if (newSource)
        {
            scene.EarlierPlayer = (_, _) => null;
        }

        scene.Build([], [hat], Info() with
        {
            CurrentTick = 70,
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => entity == 3 ? 65 : null,
        });
        scene.EconItems.Any(item => item.Entity == 42).ShouldBe(decided);
    }

    /// <remarks>
    /// **No record is not an answer to keep** (B69 fifth round, item 2): a spell whose owner the source does not hold the tick
    /// before asks again next frame, so a later answer decides his item. The subject: no record at 60, his record at 61.
    /// </remarks>
    [Test]
    public void Build_ADormantSpellWithNoRecordYet_AsksAgainNextFrame()
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 300,
        };
        ScenePlayer wearer = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 300, new EconAttributeWire([], [], false), false)],
        };
        ScenePlayer? record = null;
        scene.EarlierPlayer = (_, entity) => entity == 3 ? record : null;
        MomentInfo asleep = Info() with
        {
            CurrentTick = 60,
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => entity == 3 ? 50 : null,
        };

        scene.Build([], [hat], asleep);
        scene.EconItems.ShouldBeEmpty("no record yet");

        record = wearer;
        scene.Build([], [hat], asleep with { CurrentTick = 61 });
        scene.EconItems.ShouldHaveSingleItem().Entity.ShouldBe(42);
    }

    /// <remarks>
    /// **A dormant owner's spell asks for his last-received record once, not once a frame** (B69 fourth round, item 1): the
    /// timeline builds a player per <see cref="MomentScene.EarlierPlayer"/> call, and an item with no systems keeps no record,
    /// so it asked again every frame. Cases: an item without systems, one with them. The control: a new spell asks again.
    /// </remarks>
    [TestCase(301)]
    [TestCase(300)]
    public void Build_FramesOfOneDormantSpell_AskForTheOwnersRecordOnce(int definition)
    {
        MomentScene scene = Scene();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = definition,
        };
        ScenePlayer wearer = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", definition, new EconAttributeWire([], [], false), false)],
        };
        int asks = 0;
        int since = 50;
        scene.EarlierPlayer = (tick, entity) =>
        {
            asks += (int)tick == since - 1 ? 1 : 0;
            return entity == 3 ? wearer : null;
        };
        MomentInfo asleep = Info() with
        {
            DormantPlayers = [new SceneDormantPlayer(3, 0f, 0f, 30f, true)],
            EntityDormant = entity => entity == 3,
            DormantSince = entity => entity == 3 ? since : null,
        };

        for (int tick = 60; tick < 65; tick++)
        {
            scene.Build([], [hat], asleep with { CurrentTick = tick });
        }

        asks.ShouldBe(1);

        since = 70;
        scene.Build([], [hat], asleep with { CurrentTick = 80 });
        scene.Build([], [hat], asleep with { CurrentTick = 81 });
        asks.ShouldBe(2, "the control: a later spell asks once for its own tick");
    }

    /// <remarks>
    /// **A clear made by this frame's decision places this frame's bones** (B69 g): the engine decides econ effects in
    /// <c>ProcessOnDataChangedEvents</c> and <c>SimulateEntities</c>, before <c>ThreadedBoneSetup</c> and
    /// <c>CalcAimEntPositions</c> (cdll_client_int.cpp:2193-2239), and the create's <c>RemoveEffects( EF_BONEMERGE_FASTCULL )</c>
    /// (econ_entity.cpp:1739) is read by <c>GetAimEntOrigin</c> (c_baseanimating.cpp:5986-5999). The clear arrives after the
    /// selection and before the pose; the wearer's hull centre (z 30 + 41) is where the fast-cull bit would put the hat, his
    /// origin (z 30) where the merge without it does when nothing matched.
    /// </remarks>
    [Test]
    public void Pose_AFastCullClearMadeAfterTheSelection_PlacesThisFramesHat()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Upload = new Uploads(), Appearance = new Appearance() };
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            BoneMergeFastCull = true,
            ClassName = "CTFWearable",
        };
        int? cleared = null;
        scene.FastCullClearedAt = entity => entity == 42 ? cleared : null;

        scene.Build([Soldier(entity: 3)], [hat], Info());
        models.AbsOrigin(42)!.Value.At.Z.ShouldBe(71f, "the control: the selection still fast-culls, at the hull's centre");

        cleared = Info().CurrentTick;
        scene.Pose(Info());

        scene.Drawn.Single(prop => prop.EntityIndex == 42).BoneMergeFastCull.ShouldBeFalse();
        models.AbsOrigin(42)!.Value.At.Z.ShouldBe(30f, "the frame's own props, which a parent chain in any pass reads");
    }

    /// <remarks>
    /// **An unculled prop met again takes the copy it was given** (B69 review: a per-frame allocation is a defect at 1000 fps):
    /// the moment's props are the timeline's cached ones, so the same source prop in the next pose is handed the last pose's
    /// copy, not a new one. The control: the copy is not the source, and has no fast-cull bit.
    /// </remarks>
    [Test]
    public void Pose_AnUnculledPropMetAgain_KeepsTheCopyItWasGiven()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Upload = new Uploads(), Appearance = new Appearance() };
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            BoneMergeFastCull = true,
            ClassName = "CTFWearable",
        };
        scene.FastCullClearedAt = entity => entity == 42 ? Info().CurrentTick : null;

        scene.Build([Soldier(entity: 3)], [hat], Info());
        scene.Pose(Info());
        SceneProp first = scene.Drawn.Single(prop => prop.EntityIndex == 42);
        (ReferenceEquals(first, hat), first.BoneMergeFastCull).ShouldBe((false, false), "the control");

        scene.Build([Soldier(entity: 3)], [hat], Info());
        scene.Pose(Info());

        scene.Drawn.Single(prop => prop.EntityIndex == 42).ShouldBeSameAs(first);
    }

    /// <remarks>
    /// **The decision runs at the start of the pose, with the frame's econ items** (B69 g), so its clear is read by the
    /// same pose; and the model set has posed nothing yet when it runs.
    /// </remarks>
    [Test]
    public void Pose_TheEconDecision_RunsBeforeTheBonesAndItsClearPlacesThem()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Upload = new Uploads(), Appearance = new Appearance() };
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(UnusualSchema), new RecordingLogger());
        SceneProp hat = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            BoneMergeFastCull = true,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 300,
        };
        ScenePlayer wearer = Soldier(entity: 3) with
        {
            Items = [new SceneItem(42, "CTFWearable", 300, new EconAttributeWire([], [], false), false)],
        };
        int? cleared = null;
        (int Items, bool Posed)? seen = null;
        scene.FastCullClearedAt = entity => entity == 42 ? cleared : null;
        scene.DecideEconParticles = moment =>
        {
            seen = (scene.EconItems.Count, models.IsPosed(3));
            cleared = moment.CurrentTick;
        };

        scene.Build([wearer], [hat], Info());
        seen.ShouldBeNull("the selection decides nothing");
        scene.Pose(Info());

        seen.ShouldBe((1, false));
        scene.Drawn.Single(prop => prop.EntityIndex == 42).BoneMergeFastCull.ShouldBeFalse();
    }

    private const string UnusualSchema = """
        "items_game"
        {
            "attributes"
            {
                "134" { "name" "attach particle effect" "attribute_class" "set_attached_particle" }
            }
            "items"
            {
                "300" { "name" "Unusual hat" "static_attrs" { "attach particle effect" "13" } }
                "301" { "name" "Plain hat" }
            }
            "attribute_controlled_attached_particles"
            {
                "cosmetic_unusual_effects" { "13" { "system" "superrare_burning1" "attachment" "bip_head" } }
            }
        }
        """;

    /// <remarks>
    /// **The viewer's own vision, not none** (B772 review): a recorder carrying the Rainblower has Pyrovision
    /// (`IsLocalPlayerUsingVisionFilterFlags`, `econ_entity.cpp:1824`), so the Pyroland item he wears shows in his mirror —
    /// him, the Rainblower and the item. A filter handed zero flags would drop it. The flags are the frame's
    /// `g_nLocalPlayerVisionFlags` (B873 review 7, item 2), which the timeline computed from his providers.
    /// </remarks>
    [Test]
    public void Pose_AMonitorOfARecorderWithPyrovision_ShowsHisPyrolandItem()
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(VisionSchema), new RecordingLogger());
        SceneProp pyroland = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 738,
        };
        SceneProp rainblower = pyroland with { EntityIndex = 43, ClassName = "CTFWearable", ItemDefinitionIndex = 741 };
        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            Recorder = 3,
            EyeCamera = Eye(),
            Vision = new VisionFrame(VisionModels.PyroFlag, VisionModels.PyroFlag, new ConVarPlayback()),
        };

        scene.Build(
            [Soldier(entity: 3), Soldier(entity: 4)], [pyroland, rainblower, Prop("models/props/crate.mdl", entity: 5)], info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Count.ShouldBe(3);
    }

    /// <remarks>
    /// **A weapon the vision filter takes out of the mirror takes its tied wearable too** (B772, B770): the wearable rule
    /// runs after the vision filter on the monitor's list as on the draw list. Both gone, the player alone remains.
    /// </remarks>
    [Test]
    public void Pose_AMonitorOfAPlayerWithAVisionFilteredWeapon_ShowsNeitherItNorItsWearable()
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(VisionSchema), new RecordingLogger());
        SceneProp weapon = Prop("models/props/crate.mdl", entity: 41) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            WeaponState = EntityState.WeaponActive,
            ItemDefinitionIndex = 738,
        };
        SceneProp lights = Prop("models/props/crate.mdl", entity: 42) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            ClassName = "CTFWearable",
            ItemDefinitionIndex = 100,
            WeaponAssociatedWith = (41, 0),
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = null, EyeCamera = Eye() };

        scene.Build(
            [Soldier(entity: 3) with { ActiveWeapon = 41 }, Soldier(entity: 4)],
            [weapon, lights, Prop("models/props/crate.mdl", entity: 5)],
            info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **A followed in-eye target IS drawn into a monitor while the recorder is zoomed** (B598): `ForceTempForceDraw` sets
    /// the local player's `m_bForceLocalPlayerDraw` (`c_tf_player.cpp:9866-9868`), and `InFirstPersonView` of an in-eye
    /// target defers to it (`c_baseplayer.cpp:1927-1930`, `:1980-1984`), so the target draws. Only the zoomed local player
    /// is refused, by his own `ShouldDraw` (`c_tf_player.cpp:8014-8020`). The undrawn list used to leave the monitor whole.
    /// </remarks>
    [Test]
    public void Pose_FollowingAnotherWhileTheRecorderIsZoomed_HandsTheMonitorTheFollowedOnly()
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        ScenePlayer sniper = Soldier(entity: 3) with { Conditions = new(1 << 1, 0, 0, 0, 0) };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 4, Recorder = 3, EyeCamera = Eye() };

        // Entity 5 is drawn, so the world pass loads the model the other passes share.
        scene.Build([sniper, Soldier(entity: 4), Soldier(entity: 5)], [], info);
        scene.Pose(info, monitor: true);

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([5]);
        scene.UndrawnInstances.Select(instance => instance.EntityIndex).ShouldBe([4]);
        models.ReadableBonesOf(3).ShouldBe(0, "the zoomed recorder is posed for no view");
        models.SkinningOf(3).ShouldNotBeNull("AddDecal still sets up his bones");
    }

    /// <remarks>
    /// **The control: the rule is the LOCAL player's**, so a SourceTV recording (no recorder) following a zoomed sniper
    /// hands him to the monitor as any followed player.
    /// </remarks>
    [Test]
    public void Pose_SourceTvFollowingAZoomedSniper_HandsTheMonitorHim()
    {
        MomentScene scene = SkinnedScene(new EntityModelSet());
        ScenePlayer sniper = Soldier(entity: 3) with { Conditions = new(1 << 1, 0, 0, 0, 0) };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = null, EyeCamera = Eye() };

        scene.Build([sniper, Soldier(entity: 4)], [], info);
        scene.Pose(info, monitor: true);

        scene.UndrawnInstances.Select(instance => instance.EntityIndex).ShouldBe([3]);
    }

    /// <remarks>
    /// **Not drawn is not gone, zoomed too**: `C_TFPlayer::ShouldDraw` false (`c_tf_player.cpp:8014-8020`) does not stop
    /// `CModelRender::AddDecal`, which sets up the struck player's bones itself, so a bullet on a zoomed sniper still
    /// bloodies him and the blood is there when he unzooms. In third person he was in no pass at all, so
    /// <see cref="EntityModelSet.SkinningOf"/> — what the decal asks — had nothing to answer with.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Pose_TheRecorderZoomed_KeepsHisBonesForADecalAndDrawsHimInNoView(bool firstPerson)
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        ScenePlayer sniper = Soldier(entity: 3) with { Conditions = new(1 << 1, 0, 0, 0, 0) };
        MomentInfo info = Info() with
        {
            Recorder = 3,
            FirstPerson = firstPerson,
            Followed = firstPerson ? 3 : null,
            EyeCamera = firstPerson ? Eye() : null,
        };

        scene.Build([sniper, Soldier(entity: 4)], [], info);
        scene.Pose(info, monitor: true);

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldNotContain(3);
        scene.UndrawnInstances.ShouldBeEmpty("a monitor does not bring him back (B598)");
        models.ReadableBonesOf(3).ShouldBe(0, "no view draws him, so his pass simulates and builds no bones until asked");
        models.SkinningOf(3).ShouldNotBeNull("AddDecal sets up his bones though he is not drawn");
        models.SkinningOf(4).ShouldNotBeNull("the control: a drawn player answers");
    }

    /// <remarks>
    /// **A crit glow left on a holstered weapon reads its hitboxes, drawn or not** (B903): `GetControllingObjectHitBoxInfo`
    /// sets up the weapon's bones (`particlesystemquery.cpp:392-462`), and an instant switch leaves the glow on it with no
    /// event to say so, so every holstered weapon is posed on demand in the hidden pass and drawn in no view: the no-draw
    /// launcher the props leave out (41) and the shotgun the props hold, carried (42). The held melee (43) is drawn, unless
    /// a control stun hides it (`tf_weaponbase.cpp:3219-3220`), and posed on demand either way (review 9): in the props, as
    /// the client's own `ShouldDraw` hides it; no-draw, as `OnControlStunned` makes it on the wire (`:4696-4702`, review
    /// 10); and followed in first person, where it is in the monitor's list before the stun takes it out (review 10).
    /// </remarks>
    [TestCase(false, false, false, TestName = "Pose_APlayersHolsteredWeapons_ArePosedOnDemandAndNotDrawn")]
    [TestCase(true, false, false, TestName = "Pose_AControlStunnedPlayersActiveWeapon_IsPosedOnDemandAndNotDrawn")]
    [TestCase(true, true, false, TestName = "Pose_AControlStunnedPlayersNoDrawActiveWeapon_IsPosedOnDemandAndNotDrawn")]
    [TestCase(true, false, true, TestName = "Pose_AFollowedControlStunnedPlayersActiveWeapon_IsPosedOnDemandAndNotDrawn")]
    public void Pose_APlayersWeapons_ArePosedOnDemandAndDrawnOnlyWhenHeld(bool stunned, bool shovelNoDraw, bool followed)
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        EconAttributeWire none = new([], [], false);
        ScenePlayer soldier = Soldier(entity: 3) with
        {
            // `TF_STUN_CONTROLS` is 1 << 1 (tf_shareddefs.h:1334), with an active stun and `TF_COND_STUNNED`.
            Conditions = stunned ? new(1 << PlayerConditions.Stunned, 0, 0, 0, 0) : default,
            StunIndex = stunned ? 0 : null,
            StunFlags = stunned ? 1 << 1 : null,
            ActiveWeapon = 43,
            Items =
            [
                new SceneItem(41, "CTFRocketLauncher", 18, none, true),
                new SceneItem(42, "CTFShotgun_Soldier", 10, none, true),
                new SceneItem(43, "CTFShovel", 6, none, true),
            ],
        };
        SceneProp launcher = Weapon(41, EntityState.WeaponCarried) with { Pose = new ScenePose { Hidden = true } };
        SceneProp shovel = Weapon(43, EntityState.WeaponActive);
        SceneProp hiddenShovel = shovel with { Pose = new ScenePose { Hidden = true } };
        MomentInfo info = Info() with
        {
            HiddenPropAt = entity => entity switch { 41 => launcher, 43 when shovelNoDraw => hiddenShovel, _ => null },
            Recorder = 4,
            FirstPerson = followed,
            Followed = followed ? 3 : null,
            EyeCamera = followed ? Eye() : null,
        };
        List<SceneProp> props = shovelNoDraw ? [Weapon(42, EntityState.WeaponCarried)] : [Weapon(42, EntityState.WeaponCarried), shovel];

        scene.Build([soldier, Soldier(entity: 4)], props, info);
        scene.Pose(info, monitor: followed);

        int[] drawn = [.. scene.Drawn.Select(prop => prop.EntityIndex)];
        (drawn.Contains(41), drawn.Contains(42), drawn.Contains(43)).ShouldBe((false, false, !stunned));
        models.SkinningOf(41).ShouldNotBeNull("the no-draw holstered launcher");
        models.SkinningOf(42).ShouldNotBeNull("the holstered shotgun the props hold");
        models.SkinningOf(43).ShouldNotBeNull("the active shovel, drawn or stunned");
    }

    /// <remarks>
    /// **The monitor's list is packed too** (B903 review 11): a followed player's held weapon in first person is only in
    /// the monitor's list, and his crit glow reads its hitboxes (`tf_player_shared.cpp:7559-7569`), so a model no other
    /// pass holds must still be read. The shovel's model is in no other list here.
    /// </remarks>
    [Test]
    public void Pose_AFollowedPlayersHeldWeaponInNoOtherList_IsPacked()
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        EconAttributeWire none = new([], [], false);
        ScenePlayer soldier = Soldier(entity: 3) with
        {
            ActiveWeapon = 43,
            Items = [new SceneItem(43, "CTFShovel", 6, none, true)],
        };
        SceneProp shovel = Weapon(43, EntityState.WeaponActive) with
        {
            ModelPath = "models/weapons/c_models/c_shovel/c_shovel.mdl",
        };
        MomentInfo info = Info() with { Recorder = 4, FirstPerson = true, Followed = 3, EyeCamera = Eye() };

        scene.Build([soldier, Soldier(entity: 4)], [shovel], info);
        scene.Pose(info, monitor: true);

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldNotContain(43);
        models.SkinningOf(43).ShouldNotBeNull("his shovel, in the monitor's list only");
    }

    /// <remarks>
    /// **A no-draw holstered weapon's model is validated like a drawn one's** (B903 review 9): `ValidateModelIndex` runs on
    /// every update, drawn or not (`c_baseentity.cpp:2609`), and a glow reads the validated model's hitboxes. Its Pyrovision
    /// override is unprecached, the NULL model (`SetModelByIndex`), so under Pyro it has no bones to read; the control is the
    /// same weapon under no vision, posed.
    /// </remarks>
    [TestCase(VisionModels.PyroFlag, false)]
    [TestCase(0, true)]
    public void Pose_ANoDrawHolsteredWeaponWithAVisionOverride_IsPosedAsItsValidatedModel(int vision, bool posed)
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        EconAttributeWire none = new([], [], false);
        ScenePlayer soldier = Soldier(entity: 3) with
        {
            ActiveWeapon = 43,
            Items = [new SceneItem(41, "CTFRocketLauncher", 18, none, true), new SceneItem(43, "CTFShovel", 6, none, true)],
        };
        SceneProp launcher = Weapon(41, EntityState.WeaponCarried) with
        {
            Pose = new ScenePose { Hidden = true },
            Vision = new VisionModels(null, string.Empty, null, null, null, null),
        };
        MomentInfo info = Info() with
        {
            HiddenPropAt = entity => entity == 41 ? launcher : null,
            Vision = new VisionFrame(vision, vision, new ConVarPlayback()),
        };

        scene.Build([soldier], [Weapon(43, EntityState.WeaponActive)], info);
        scene.Pose(info);

        (models.SkinningOf(41) is not null).ShouldBe(posed);
        models.SkinningOf(43).ShouldNotBeNull("the control: the held shovel is posed under either vision");
    }

    /// <summary>A soldier's weapon, bone-merged on him (entity 3), in a weapon state.</summary>
    private static SceneProp Weapon(int entity, int state) =>
        Prop("models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl", entity) with
        {
            AttachedTo = 3,
            OwnedBy = 3,
            BoneMerged = true,
            WeaponState = state,
        };

    /// <remarks>
    /// **A recorder hidden from himself by his custom model wears his cosmetics on a body posed and not drawn** (B765):
    /// the hat is drawn bone-merged to him, and his bones are built for it. The zoomed recorder is the control: his hat goes
    /// with him (`tf_item_wearable.cpp:338-340`).
    /// </remarks>
    [TestCase(false, true, TestName = "Pose_TheRecorderHiddenFromHimself_DrawsHisHatOnHisUndrawnBody")]
    [TestCase(true, false, TestName = "Pose_TheRecorderZoomed_DrawsNoHat")]
    public void Pose_TheRecorderHidden_DrawsHisHatOnlyWhenHisOwnTestLeavesIt(bool zoomed, bool hatDrawn)
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        ScenePlayer recorder = Soldier(entity: 3) with
        {
            X = 500f,
            CustomModelHiddenFromSelf = !zoomed,
            Conditions = zoomed ? new(1 << 1, 0, 0, 0, 0) : default,
        };
        SceneProp hat = new(40, "models/props/crate.mdl", SceneModelKind.Studio, new ScenePose(), AttachedTo: 3, BoneMerged: true);
        MomentInfo info = Info() with { Recorder = 3 };

        SceneProp otherHat = hat with { EntityIndex = 42, AttachedTo = 4 };

        // Two frames, he moving between them: the hat's world pass comes before his hidden one, so it must stand on his
        // state of THIS frame (B729's rule), not the last.
        scene.Build([recorder, Soldier(entity: 4)], [hat, otherHat], info);
        scene.Pose(info, monitor: false);
        MomentInfo later = info with { Tick = 2d, CurrentTick = 2 };
        scene.Build([recorder with { X = 600f }, Soldier(entity: 4)], [hat, otherHat], later);
        scene.Pose(later, monitor: false);

        int[] drawn = [.. scene.Instances.Select(instance => instance.EntityIndex)];
        drawn.ShouldContain(42, "the control: a hat on a drawn player is drawn");
        (drawn.Contains(3), drawn.Contains(40)).ShouldBe((false, hatDrawn));

        if (hatDrawn)
        {
            // Every model here is one bone, so the hat's merged bone is his, at X 500: the other hat's, on the player at the
            // origin, is the control that the two differ.
            float[] his = models.SkinningOf(3).ShouldNotBeNull().Bones[0];
            models.SkinningOf(40).ShouldNotBeNull().Bones[0].ShouldBe(his);
            models.SkinningOf(42).ShouldNotBeNull().Bones[0].ShouldNotBe(his);
        }
    }

    /// <remarks>
    /// **No pass keeps a previous frame's props** (batch-33 review). The undrawn and hidden passes are skipped when their
    /// lists are empty, and a skipped pass used to keep its last scene: the recorder sat in `undrawn` from a first-person
    /// frame, the zoom then moved him to `hidden`, and `SkinningOf` — which answers from the first pass holding him —
    /// read the stale undrawn prop. The class changes between the frames so the two props differ by model.
    /// </remarks>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Pose_TheRecorderZoomChangingInFirstPerson_AnswersSkinningFromTheCurrentProp(bool zoomedFirst, bool zoomedThen)
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = 3, EyeCamera = Eye() };
        ScenePlayer sniper = Soldier(entity: 4) with { PlayerClass = SniperClass };

        // Entities 4 and 5 are drawn so both models are loaded; the recorder is a soldier, then a sniper.
        scene.Build([Recorder(SoldierClass, zoomedFirst), sniper, Soldier(entity: 5)], [], info);
        scene.Pose(info, monitor: true);
        string soldierModel = models.SkinningOf(3).ShouldNotBeNull("the prime: he answers in the first frame").Model;

        scene.Build([Recorder(SniperClass, zoomedThen), sniper, Soldier(entity: 5)], [], info);
        scene.Pose(info, monitor: true);

        string sniperModel = scene.Drawn.Single(prop => prop.EntityIndex == 4).ModelPath;
        sniperModel.ShouldNotBe(soldierModel, "the control: the two frames' props differ");
        models.SkinningOf(3).ShouldNotBeNull().Model.ShouldBe(sniperModel);
    }

    /// <remarks>
    /// **A recorder who leaves while zoomed has left** — the hidden pass skipped once he is gone must not keep him, or
    /// `SkinningOf` and every other scene query report him forever.
    /// </remarks>
    [Test]
    public void Pose_TheRecorderLeavingWhileZoomed_IsNoLongerInTheScene()
    {
        EntityModelSet models = new();
        MomentScene scene = SkinnedScene(models);
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, Recorder = 3, EyeCamera = Eye() };

        scene.Build([Recorder(SoldierClass, zoomed: true), Soldier(entity: 4)], [], info);
        scene.Pose(info, monitor: true);
        models.SkinningOf(3).ShouldNotBeNull("the prime: zoomed, he is in the hidden pass");

        scene.Build([Soldier(entity: 4)], [], info);
        scene.Pose(info, monitor: true);

        models.SkinningOf(3).ShouldBeNull();
        models.SkinningOf(4).ShouldNotBeNull("the control: a player still present answers");
    }

    /// <summary>The recorder, entity 3, of a class, zoomed (`TF_COND_ZOOMED`) or not.</summary>
    private static ScenePlayer Recorder(int playerClass, bool zoomed) =>
        Soldier(entity: 3) with { PlayerClass = playerClass, Conditions = zoomed ? new(1 << 1, 0, 0, 0, 0) : default };

    [Test]
    public void Build_InThirdPerson_DrawsEveryPlayer()
    {
        // **The control for the pair**, and it is what makes the case above a measurement of
        // first-person filtering rather than of a draw list that drops players generally.
        MomentScene scene = Scene();

        scene.Build([Soldier(entity: 3), Soldier(entity: 4)], [], Info());

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldContain(3);
        scene.Drawn.Select(prop => prop.EntityIndex).ShouldContain(4);
    }

    [Test]
    public void Build_WhenTheModelSetGrows_UploadsOnce()
    {
        // **Packing is not uploading**, and conflating them is a bug this project has already had:
        // the arms were packed, posed, instanced, transformed correctly and submitted against
        // geometry the renderer did not have.
        Uploads uploads = new();
        MomentScene scene = Scene(uploads);

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        uploads.Count.ShouldBe(1);
    }

    [Test]
    public void Build_WhenTheModelSetIsUnchanged_DoesNotUploadAgain()
    {
        // **The control, and the reason it matters is cost.** The whole vertex buffer is rebuilt on
        // every upload, so doing it per frame is a rebuild per frame — measured at 193-231 ms each
        // when this was last wrong. A demo shows most of its models early and none of them twice.
        Uploads uploads = new();
        MomentScene scene = Scene(uploads);

        scene.Build([], [Prop("models/props/crate.mdl")], Info());
        scene.Build([], [Prop("models/props/crate.mdl")], Info() with { Tick = 2d });

        uploads.Count.ShouldBe(1);
    }

    /// <summary>
    /// That a device reporting no geometry gets it sent again (B219).
    /// </summary>
    /// <remarks>
    /// **The owner, looking at the viewer**: *"setting surface colors on removes the viewmodel and
    /// doesnt bring it back, so i need you to restart the program"*. It was every model, not just
    /// the viewmodel, and the log had said so 444,242 times in seven seconds —
    /// `*N was posed before its geometry was uploaded`, 617,923 lines between the two toggles.
    ///
    /// `SetSurfaceColours` ends in `Device3D.ClearWorld`, which disposes the world and empties
    /// `_packedModels` along with the buffers they feed. The map returns because `Invalidate`
    /// re-projects it. The models did not, because the test above is the rule the whole time: an
    /// upload happens when the set GREW, and after a clear it has not — it is the GPU-side copy
    /// that went.
    ///
    /// **B148 is this same bug on the map-change path** and built the mechanism this asserts: the
    /// packed set survived a second demo while its buffer did not, so `Pack` guards on
    /// <c>if (!grew &amp;&amp; Uploaded) return;</c> and level shutdown clears the flag. Surface colours was
    /// simply the one caller of `ClearWorld` never paired with that reset.
    ///
    /// **This is the pair to the test above and neither means much alone.** That one says an
    /// unchanged set costs nothing; this one says an unchanged set whose buffer is gone still gets
    /// sent. A fix that uploaded every frame passes this and fails that.
    /// </remarks>
    [Test]
    public void Build_AfterTheRenderersCopyWasDiscarded_UploadsAgain()
    {
        Uploads uploads = new();
        MomentScene scene = Scene(uploads);

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        uploads.Count.ShouldBe(1, "the first build has to upload before a second can be measured");

        // **What `ClearWorld` leaves behind**: the same props on this side, and a device holding
        // nothing. Said by the DEVICE rather than by resetting a flag on the scene, because that is
        // the change — the scene asks instead of remembering, so no caller can forget to tell it.
        uploads.HasModels = false;

        scene.Build([], [Prop("models/props/crate.mdl")], Info() with { Tick = 2d });

        uploads.Count.ShouldBe(2);
    }

    [Test]
    public void Build_WithNoModelUpload_StillDrawsRatherThanThrowing()
    {
        // Every frame before the device exists takes this path, and the viewer pumps frames from
        // the moment the window opens.
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), new RecordingLogger());

        Should.NotThrow(() => scene.Build([], [Prop("models/props/crate.mdl")], Info()));
    }

    [Test]
    public void Build_WithGeometryToPackAndNoUpload_SaysNothingEverReachedTheDevice()
    {
        // **The worst of the three wiring regressions, and it shipped** (B193). Nothing assigned
        // `Upload`, so `Pack` returned before uploading and NO entity geometry ever reached the GPU:
        // every model packed, posed, transformed correctly and submitted against a vertex buffer the
        // renderer never received. That is B148's symptom, and B148 took a 37 MB log to find.
        //
        // The guard is right — a viewer whose viewport has no handle yet has no device — but it must
        // not be silent once there is geometry to hand over.
        RecordingLogger log = new();
        MomentScene scene = new(
            new EntityModelSet { Geometry = OneTriangle }, new ViewmodelScene(), log);

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        log.Count("no model upload").ShouldBe(1);
    }

    /// <remarks>
    /// **Every upload says how much it handed over, whoever asked for it** (B779 gate): the HUD's overlay uploads a grown
    /// set through `UploadGrown` (review 16), and that route wrote no "entity models: N packed" line — so when it ran
    /// first, the moment's own pass found the device already holding the set and returned before its line, and a load's
    /// log said nothing of the geometry it packed (`WiringUiTests.TheScene_AfterLoadingADemo_ActuallyPackedSomeGeometry`).
    /// Here a panel's load grows the set and the overlay's upload hands it over: one line, with the count. The control:
    /// the upload happened.
    /// </remarks>
    [Test]
    public void UploadGrown_AfterAPanelsLoad_SaysHowMuchItUploaded()
    {
        RecordingLogger log = new();
        Uploads upload = new();
        EntityModelSet models = new() { Geometry = OneTriangle };
        MomentScene scene = new(models, new ViewmodelScene(), log) { Upload = upload };

        models.LoadMdl("models/props/crate.mdl").ShouldNotBeNull();
        scene.UploadGrown();

        models.Grown.ShouldBeFalse("the control: the set was handed over");
        log.Count($"entity models ({MomentScene.HudPaintRoute}): 1 models in the set, 3 new vertices, 3 vertices in all").ShouldBe(1);
        log.Count("  packed models/").ShouldBe(0, "the per-path names are the moment's own upload's, not a HUD paint's (review 32 item 6)");
    }

    /// <remarks>
    /// **The moment's own upload names what it packed** (B779 review 33 item 3): under the count, one line per packed path,
    /// so "the health packs are not drawing" can be answered by name — and only on this route (the HUD paint's does not).
    /// Here a moment built with a crate: its upload says it is the moment's, and names the crate.
    /// </remarks>
    [Test]
    public void Build_AMomentWithAModel_TheUploadNamesWhatItPacked()
    {
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet { Geometry = OneTriangle }, new ViewmodelScene(), log) { Upload = new Uploads() };

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        log.Count($"entity models ({MomentScene.MomentRoute}): 1 models in the set, 3 new vertices, 3 vertices in all").ShouldBe(1);
        log.Count("  packed models/props/crate.mdl").ShouldBe(1);
    }

    /// <remarks>
    /// **The line counts what was handed over, not what is left after** (B779 review 32, the UI row's value check): once
    /// the world is up the set lets its copy go after an upload (B407), so a count read after the upload said
    /// "911 packed, 0 vertices" in the UI run for a set that had just gone up. Here release armed after a first upload,
    /// then a second model loaded and uploaded: its line carries the vertices it handed over. The control: the copy was
    /// let go after it. **Two counts, exactly** (review 33 items 1 and 2): one triangle's three new vertices, and six in all —
    /// the three let go after the first upload plus these.
    /// </remarks>
    [Test]
    public void UploadGrown_AfterTheCopyIsLetGo_CountsTheVerticesItHandedOver()
    {
        RecordingLogger log = new();
        EntityModelSet models = new() { Geometry = OneTriangle };
        MomentScene scene = new(models, new ViewmodelScene(), log) { Upload = new Uploads() };

        models.LoadMdl("models/props/crate.mdl").ShouldNotBeNull();
        scene.UploadGrown();
        models.ReleaseUploaded();
        models.LoadMdl("models/props/barrel.mdl").ShouldNotBeNull();
        scene.UploadGrown();

        models.Vertices.ShouldBeEmpty("the control: the set let its copy go after the second upload");
        log.Count($"entity models ({MomentScene.HudPaintRoute}): 2 models in the set, 3 new vertices, 6 vertices in all").ShouldBe(1);
    }

    /// <remarks>
    /// **The viewmodel's upload marks the set uploaded** (B779 review 35 item 1): it called the device directly and never
    /// said so to the set, so `Grown` stayed true and the HUD paint's `UploadGrown` that this branch added handed the whole
    /// set over a second time. Here a first-person pose packs the arms and uploads them; the next `UploadGrown`, with
    /// nothing new, uploads nothing. The control: the pose did upload, and its line names the viewmodel's route.
    /// </remarks>
    [Test]
    public void UploadGrown_AfterAViewmodelUpload_UploadsNothing()
    {
        RecordingLogger log = new();
        MomentScene scene = Posable(log);
        Uploads uploads = new();
        scene.Upload = uploads;
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/c_models/c_soldier_arms.mdl", Sequence: 0, PlaybackRate: 1f, OwnerEntityIndex: 3, Slot: SceneViewmodel.MainHand),
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };

        scene.Build([Soldier(entity: 3)], [], info);
        int built = uploads.Count;
        scene.Pose(info);
        uploads.Count.ShouldBe(built + 1, "the control: the pose packed the arms and uploaded them");
        log.Count($"entity models ({MomentScene.ViewmodelRoute}): ").ShouldBe(1);

        scene.UploadGrown();

        uploads.Count.ShouldBe(built + 1, "nothing grew since the viewmodel's upload");
    }

    /// <remarks>
    /// **A stall names the route that paid it** (B779 review 35 item 2): three routes upload now, and a load's precache can
    /// go up under any of them (B815), so a STALL that does not say whose it was cannot be attributed. Here a device that
    /// takes longer than the threshold: the warning carries the HUD paint's route. The device holds until the threshold has
    /// passed on its own clock, which is the condition, not a guess at a duration.
    /// </remarks>
    [Test]
    public void UploadGrown_OnASlowDevice_TheStallNamesTheRoute()
    {
        RecordingLogger log = new();
        EntityModelSet models = new() { Geometry = OneTriangle };
        MomentScene scene = new(models, new ViewmodelScene(), log) { Upload = new SlowUpload() };

        models.LoadMdl("models/props/crate.mdl").ShouldNotBeNull();
        scene.UploadGrown();

        log.Count($"STALL ({MomentScene.HudPaintRoute}) uploading 3 vertices took ").ShouldBe(1);
    }

    /// <remarks>
    /// **The level's precache goes up with the load, not in the first moment** (B933 part 1). The engine loads a model's data
    /// when it is precached: `CModelLoader::LoadModel` (engine.dll 2011 `0x1013b1a0`) calls `Studio_LoadModel` (`0x10137a50`)
    /// with "first load this level", which under `mod_touchalldata` 1 calls `Mod_TouchAllData` (`0x10137580`), which under
    /// `mod_forcetouchdata` 1 calls `IMDLCache::TouchAllData_Old` (vtable `+0x44`); both default to "1". That puts the data in
    /// the cache; where the device's buffers are built is *not read*, and uploading with the load is the nearest. Here the precache
    /// packs a crate and the upload hands it over; a moment drawing the crate then uploads nothing. The control: one upload.
    /// </remarks>
    [Test]
    public void UploadPrecached_AfterTheLevelsPrecache_LeavesTheFirstMomentNothingToUpload()
    {
        RecordingLogger log = new();
        Uploads uploads = new();
        EntityModelSet models = new() { Geometry = OneTriangle };
        MomentScene scene = new(models, new ViewmodelScene(), log) { Upload = uploads };
        models.Precache(["models/props/crate.mdl"]);

        scene.UploadPrecached();
        uploads.Count.ShouldBe(1, "the control: the precache was handed over");
        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        uploads.Count.ShouldBe(1);
        log.Count($"entity models ({MomentScene.PrecacheRoute}): 1 models in the set, 3 new vertices, 3 vertices in all").ShouldBe(1);
    }

    /// <summary>A device whose upload outlasts <see cref="MomentScene.StallSeconds"/>, measured on its own clock.</summary>
    private sealed class SlowUpload : IModelUpload
    {
        public bool HasModels { get; private set; }

        public void UploadModels(EntityModelSet models)
        {
            Stopwatch held = Stopwatch.StartNew();

            while (held.Elapsed.TotalSeconds <= MomentScene.StallSeconds)
            {
                Thread.SpinWait(1_000);
            }

            HasModels = true;
        }
    }

    [Test]
    public void Build_WithNothingToPackAndNoUpload_SaysNothing()
    {
        // **The control.** Before a demo is open there is nothing to upload, so an absent device is
        // not yet a fault — and a warning per frame from an idle viewer is how a real warning stops
        // being read.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        scene.Build([], [], Info());

        log.Count("no model upload").ShouldBe(0);
    }

    [Test]
    public void Build_WithGeometryAndAnUpload_SaysNothing()
    {
        // The other control: a correctly wired scene must be silent, or the line is noise.
        RecordingLogger log = new();
        MomentScene scene = new(
            new EntityModelSet { Geometry = OneTriangle },
            new ViewmodelScene(),
            log)
        {
            Upload = new Uploads(),
        };

        scene.Build([], [Prop("models/props/crate.mdl")], Info());

        log.Count("no model upload").ShouldBe(0);
    }

    [Test]
    public void Build_OneProp_ReportsThePhasesItSpentTimeIn()
    {
        // **A ledger with a residual, not a threshold on one event.** Every direct column being
        // small while the remainder is large is what says the cost is in something unmeasured — the
        // pattern that found B191, where `reports` held 129 ms of a 133 ms pose.
        MomentScene scene = Scene();

        MomentPhases phases = scene.Build([], [Prop("models/props/crate.mdl")], Info());

        phases.Total.ShouldBeGreaterThan(0L);
        phases.Drawn.ShouldBe(1);
    }

    /// <remarks>
    /// **The engine's order is view, then visibility, then bones** — `CViewRender::RenderView` calls
    /// `SetUpView` before `BuildWorldLists` and `BuildRenderablesList`, and `SetupBones` is reached
    /// only from the draw of what survived (B255). This project posed inside `Simulate`, which
    /// `FrameSequence.Run` executes BEFORE `PlaceCamera`, so the only frustum available at pose time
    /// was the previous frame's — and culling against a stale view pops entities in at the screen
    /// edge, which is a visible defect bought with a frame rate.
    ///
    /// **Simulation staying before the view is NOT the same question and is already correct**:
    /// `UpdateAllSystems` runs from `CHLClient::HudUpdate` before the view is built at all, which
    /// B203 established deliberately. Only the pose moves.
    ///
    /// So `Build` selects what is drawable and `Pose` turns it into instances, and this test is what
    /// stops them being quietly recombined.
    /// </remarks>
    /// <remarks>
    /// **The first version of this test passed before the split existed and was worthless.** The
    /// default fixture has no geometry source, so `Instances` produced nothing whichever side of the
    /// split it ran on — an input for which a correct implementation and the one being replaced
    /// predict the same observation. The model set here is given geometry so that posing has
    /// something to produce, which is what makes the assertion able to fail.
    /// </remarks>
    [Test]
    public void Build_WithoutPose_SelectsPropsButProducesNoInstances()
    {
        MomentScene scene = Posable();

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5)], Info());

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([5]);
        scene.Instances.ShouldBeEmpty("the pose has not run yet");
    }

    /// <remarks>
    /// The control for the test above: with the same fixture, posing DOES produce an instance. One
    /// without the other cannot distinguish "the pose moved" from "the pose stopped working".
    /// </remarks>
    [Test]
    public void Pose_AfterBuild_ProducesTheInstances()
    {
        MomentScene scene = Posable();

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5)], Info());
        scene.Pose(Info());

        scene.Instances.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **B426, and the production route rather than the lighting sampler** — `StaticProps` is what
    /// `LevelSystems` hands the scene at map load. The engine draws an unbaked static prop through the
    /// model draw (`engine.dll` `0x1800f1bd0`) with its handle's cube and local lights every frame
    /// (`FUN_1801ba590`, flags `0xf`); a lamp 20 units above it must reach the draw as a local light.
    /// </remarks>
    [Test]
    public void Pose_AStaticPropUnderALamp_DrawsWithTheLampAsALocalLight()
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]);
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];

        scene.Build([], [], Info());
        scene.Pose(Info());

        ModelInstance drawn = scene.Instances.ShouldHaveSingleItem();
        drawn.Locals.ShouldNotBeNull().ShouldHaveSingleItem().Z.ShouldBe(120f);
        drawn.Light.ShouldNotBeNull("the handle's ambient cube");
    }

    /// <remarks>
    /// **A skip's frame simulates entities only** (B504): `SimulateEntities` walks the client entity list, and a
    /// `CStaticProp` is never on it — so a moment built for one draws none of the map's static props.
    /// </remarks>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void Pose_EntitiesOnly_LeavesTheStaticPropsOut(bool entitiesOnly, int drawn)
    {
        MomentScene scene = Posable();
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];
        scene.EntitiesOnly = entitiesOnly;

        scene.Build([], [], Info());
        scene.Pose(Info());

        scene.Instances.Count.ShouldBe(drawn);
    }

    /// <remarks>
    /// **A static prop is never on the entity draw list** (finding 83 item 1): the engine files it with the leaf system
    /// at level load and reaches it only through the in-view gather, so the moment's visibility filters, `PlaceFrame`
    /// and `UpdateClientSideAnimations` — every one of which walks this list — visit none. The control: the entity is on it.
    /// </remarks>
    [Test]
    public void Build_WithAStaticPropAndAnEntity_ListsOnlyTheEntity()
    {
        MomentScene scene = Posable();
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];

        scene.Build([], [Prop("models/props/crate.mdl", entity: 5)], Info());

        scene.Drawn.Select(prop => prop.EntityIndex).ShouldBe([5]);
    }

    /// <remarks>
    /// **B425, the production route.** A Dragon's Fury fireball owned by the LOCAL player allocates a dlight in its
    /// `ClientThink` (`tf_projectile_dragons_fury.cpp:509-528`), which the next model draw ranks as a local light
    /// (`engine.dll` `0x1801b7a10`); anyone else's fireball lights nothing. `CL_DecayLights` runs after the frame is
    /// drawn (`_Host_RunFrame_Render` `0x1801a5fa8`), so a light past its `die` still lights the next frame and is gone
    /// the frame after.
    /// </remarks>
    [TestCase(9, 1)]
    [TestCase(4, 0)]
    public void Pose_AFireballAboveAStaticProp_LightsItOnlyWhenTheRecorderOwnsIt(int owner, int lights)
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([]);
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: owner,
            ClassName: "CTFProjectile_BallOfFire");
        MomentInfo info = Info() with { Recorder = 9 };

        scene.Build([], [fireball], info);
        scene.Pose(info);

        scene.Instances.ShouldAllBe(drawn => drawn.Locals!.Count == lights);
        scene.Instances.Count.ShouldBe(2);
    }

    /// <remarks>
    /// **B425 step 2, the production route to the world.** The recorder's fireball (`tf_projectile_dragons_fury.cpp:509-525`:
    /// (255,100,30) at 2^8, radius 100, no flags) 90 units above a floor's first luxel. The lights the frame was drawn with
    /// are the ones before `CL_DecayLights`, and `R_AddDynamicLights` (`engine.dll` `0x1800ceb00`) adds
    /// `colour · 2^8 · (39.0625 / dist²) · (1 − dist² / 10000)` to each luxel — at dist² 8100, 65280 · 0.00091628 = 59.81
    /// red, stored halved: 29; the next luxel along, dist² 8356, 50.17: 25.
    /// </remarks>
    [Test]
    public void Pose_TheRecordersFireballAboveAFloor_LightsItsLuxelsByTheEnginesFalloff()
    {
        MomentScene scene = Posable();
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 90f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");
        MomentInfo info = Info() with { Recorder = 9 };
        LightmapAtlas atlas = WorldDynamicLightConformanceTests.Atlas(size: 9);

        scene.Build([], [fireball], info);
        scene.Pose(info);
        new WorldDynamicLights(WorldDynamicLightConformanceTests.World(9)).Frame(scene.WorldLights, atlas, _ => 1f, []);

        WorldDynamicLightConformanceTests.Texel(atlas, 0, 0, 0, 9).ShouldBe((byte)29);
        WorldDynamicLightConformanceTests.Texel(atlas, 0, 1, 0, 9).ShouldBe((byte)25);
    }

    /// <remarks>
    /// **B425, the two paths step 2 left out, through the production route.** The recorder's fireball at (0, 0, 90), red
    /// 65280. A displacement's first luxel stands 10 units above its parent plane: `0x1800c0ad0` takes the true 3D distance,
    /// `d² = 6400`, `65280 · (39.0625/6400) · 0.36 = 143.44`, stored halved: 71 (the plane's reading, `d² = 8100`, is 29).
    /// A door (`*1`, head node 1) drawn at (0, 0, 20) turned 90° in yaw takes the light into its own space
    /// (`0x1800e03a0`): 70 above its floor's first luxel, `65280 · (39.0625/4900) · 0.51 = 265.41`: 132.
    /// </remarks>
    [Test]
    public void Pose_TheRecordersFireballOverTerrainAndADoor_LightsBothByTheEnginesOwnPaths()
    {
        MomentScene scene = Posable();
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 90f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");
        SceneProp door = new(301, "*1", SceneModelKind.Brush, new ScenePose { Z = 20f, Yaw = 90f });
        MomentInfo info = Info() with { Recorder = 9 };
        LightmapAtlas atlas = LightmapAtlas.PackAll([Black(2), Black(5)]);
        Content.Bsp.BspModel[] models = [default, new((0f, 0f, 0f), (0f, 0f, 0f), (0f, 0f, 0f), 1, 1, 1)];

        scene.Build([], [fireball], info);
        scene.Pose(info);
        new WorldDynamicLights(TerrainAndDoor()).Frame(
            scene.WorldLights, atlas, _ => 1f, [], WorldDynamicLights.BrushesOf([door], models));

        FaceTexel(atlas, 0, 0, 0).ShouldBe((byte)71);
        // 132 to the byte; R11G11B10's six-bit mantissa can land it on 133 (B514).
        FaceTexel(atlas, 1, 0, 0).ShouldBeInRange((byte)132, (byte)133);
    }

    /// <summary>Face 0 a displacement whose first luxel is 10 above its plane; face 1 the door's floor under head node 1.</summary>
    private static DecalWorld TerrainAndDoor() =>
        new(
            [
                new DecalNode(-1, -1, System.Numerics.Vector3.UnitX, 1000f, 0, 0),
                new DecalNode(
                    -1, -1, System.Numerics.Vector3.UnitZ, 0f, 1, 1, new(0f, 0f, -8f), new(80f, 80f, 8f)),
            ],
            [Array.Empty<int>()],
            [WorldDynamicLightDisplacementAndBrushConformanceTests.Parent(), WorldDynamicLightConformanceTests.Floor() with { Index = 1 }])
        {
            Displacements =
            [
                new DecalDisplacement(0, System.Numerics.Vector3.Zero, new(16f, 16f, 10f), [])
                {
                    Luxels = [new(0f, 0f, 10f), new(16f, 0f, 0f), new(0f, 16f, 0f), new(16f, 16f, 0f)],
                },
            ],
        };

    private static Content.Bsp.BspFaceLighting Black(int size)
    {
        // All zero bits is black in R11G11B10 (B514).
        byte[] black = new byte[size * size * 4];

        return new Content.Bsp.BspFaceLighting(new Content.Bsp.BspLightmap(size, size, black), []);
    }

    /// <summary>One face's red on the flat page, in the halved-byte units these tests were written in (B514).</summary>
    private static byte FaceTexel(LightmapAtlas atlas, int face, int column, int row)
    {
        AtlasRect rect = atlas.Rectangles[face];
        int x = (int)MathF.Round((rect.U * atlas.Width) - 0.5f);
        int y = (int)MathF.Round((rect.V * atlas.Height) - 0.5f);
        int at = (((y + row) * atlas.Width) + x + column) * 4;

        return (byte)Math.Min(255f, Content.Bsp.BspLightmaps.Load(atlas.Pixels.AsSpan(at, 4)).Red / 2f);
    }

    [Test]
    public void Pose_AfterTheRecordersFireballIsGone_KeepsItsLightOneFrameThenDropsIt()
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([]);
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");

        scene.Build([], [fireball], Info() with { Recorder = 9 });
        scene.Pose(Info() with { Recorder = 9 });

        MomentInfo later = Info() with { Tick = 10d, CurrentTick = 10, Recorder = 9 };
        scene.Build([], [], later);
        scene.Pose(later);
        scene.Instances.ShouldHaveSingleItem().Locals!.Count.ShouldBe(1, "drawn before this frame's CL_DecayLights");

        MomentInfo after = Info() with { Tick = 11d, CurrentTick = 11, Recorder = 9 };
        scene.Build([], [], after);
        scene.Pose(after);
        scene.Instances.ShouldHaveSingleItem().Locals!.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A viewer pause mid-tick is no seek** (B880 review 16, item 2). Paused, the moment drawn is the whole tick
    /// (`IsPaused` includes `demo_pause`, `0x1800a47c0`), so a frame drawn at 1.4 is followed by one at 1; but
    /// `CL_DecayLights` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008c5f0</c>) returns on a frame time of 0, so
    /// the light the fireball left is neither decayed, killed nor cleared, and the frame playing on from 1.41 still draws
    /// it. The control: the same step back while playing is a seek, which clears it after that frame is drawn. **And a
    /// scrub while paused is a seek too** (B880 review 17, item 2): back to 0, a whole tick and more, clears it; forward to
    /// 30 decays it past its life (review 18, item 2); forward to 2 decays it, still alive — a decay, not a clear (review
    /// 19, item 3).
    /// </remarks>
    [TestCase(false, 1d, 1)]
    [TestCase(true, 1d, 0)]
    [TestCase(false, 0d, 0)]
    [TestCase(false, 30d, 0)]
    [TestCase(false, 2d, 1)]
    public void Pose_AStepBackToTheWholeTick_ClearsTheLightsOnlyWhenItRuns(bool playing, double held, int lights)
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([]);
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");
        MomentInfo lit = Info() with { Tick = 1.4d, Recorder = 9 };

        scene.Build([], [fireball], lit);
        scene.Pose(lit);

        MomentInfo stood = Info() with { Tick = held, Recorder = 9, Playing = playing };
        scene.Build([], [], stood);
        scene.Pose(stood);

        MomentInfo resumed = Info() with { Tick = held + 0.41d, Recorder = 9 };
        scene.Build([], [], resumed);
        scene.Pose(resumed);

        scene.Instances.ShouldHaveSingleItem().Locals!.Count.ShouldBe(lights);
    }

    /// <remarks>
    /// **A scrub inside a server pause is told on the demo tick** (B880 review 18, item 2): paused by the server from 2 to
    /// 40, the run clock holds at 2, so a paused scrub from 9.5 back to 5 moves it not at all. On the demo tick it is a seek
    /// of four and a half ticks, which clears the light the fireball left. The control: back to 9, less than a tick, is the
    /// pause's floor, and the next frame, at 9.91 and still inside the server pause, still draws the light.
    /// </remarks>
    /// <remarks>
    /// **The live corpses age on the frame's clock** (B876 session 5m): `CorpsePhysics` stamps a corpse's settle and its seed
    /// on curtime, which after a seek runs on the clock the skip left. A moment handed a clock hands it to the corpses; one
    /// handed none leaves the clock the corpse record's start set.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AMomentHandedASeeksClock_AgesTheLiveCorpsesOnIt(bool handed)
    {
        EntityModelSet models = new();
        ClientClock started = new();
        models.Corpses.Clock = started;
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Upload = new Uploads(), Appearance = new Appearance() };
        ClientClock seek = new();

        scene.Build([], [], handed ? Info() with { Clock = seek } : Info());

        models.Corpses.Clock.ShouldBeSameAs(handed ? seek : started);
    }

    [TestCase(5d, 0)]
    [TestCase(9d, 1)]
    public void Pose_APausedScrubInsideAServerPause_ClearsOnTheDemoTick(double scrubbed, int lights)
    {
        ClientClock clock = new();
        clock.Pause(2, paused: true);
        clock.Pause(40, paused: false);
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([]);
        scene.StaticProps =
            [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)];
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");
        MomentInfo lit = Info() with { Tick = 9.5d, Recorder = 9, Clock = clock, Playing = false };

        scene.Build([], [fireball], lit);
        scene.Pose(lit);

        MomentInfo stood = lit with { Tick = scrubbed };
        scene.Build([], [], stood);
        scene.Pose(stood);

        MomentInfo resumed = lit with { Tick = scrubbed + 0.91d };
        scene.Build([], [], resumed);
        scene.Pose(resumed);

        scene.Instances.ShouldHaveSingleItem().Locals!.Count.ShouldBe(lights);
    }

    /// <remarks>
    /// **B427.** `CStaticProp::Init` (`engine.dll` `0x1802052c0`) takes the lump's `m_LightingOrigin` as
    /// the handle's lighting origin when `STATIC_PROP_USE_LIGHTING_ORIGIN` (0x2, `gamebspfile.h:127`) is
    /// set. The prop stands 2,000 units from the lamp and its lighting origin stands under it, so the lamp
    /// reaches the draw only through the lump point; unflagged, the same placement is lit where it stands.
    /// </remarks>
    [TestCase(0x2, 1)]
    [TestCase(0x0, 0)]
    public void Pose_AStaticPropWithALightingOriginUnderALamp_TakesTheLampOnlyWhenFlagged(int flags, int lamps)
    {
        MomentScene scene = Posable();
        scene.Lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]);
        scene.StaticProps =
        [
            PropModels.StaticModel(
                new Content.Bsp.BspStaticProp(
                    "models/props/crate.mdl", 2000f, 0f, 100f, 0f, 0f, 0f, 1f,
                    Flags: flags, LightingOrigin: (0f, 0f, 100f)),
                0),
        ];

        scene.Build([], [], Info());
        scene.Pose(Info());

        scene.Instances.ShouldHaveSingleItem().Locals.ShouldNotBeNull().Count.ShouldBe(lamps);
    }

    /// <remarks>
    /// **B426, the baked half.** `engine.dll` `0x1800f1bd0` draws a static prop with baked colours through
    /// the same model draw, with its per-placement colour mesh (the `.vhv` colours per vertex) and NO
    /// ambient cube and NO local lights. The colours reach the draw in the MODEL BUFFER's order, which
    /// groups corners by material: corners 0..5 alternate materials 3 and 4, so the buffer holds corners
    /// 0, 2, 4, 1, 3, 5, and each corner's colour here is its own index.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropBesideALamp_DrawsItsColoursWithNoCubeOrLocals()
    {
        PropVertex Corner(int index) => new(index, 0f, 0f, 0f, 0f, MaterialIndex: 3 + (index % 2));

        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { Corner(0), Corner(1), Corner(2), Corner(3), Corner(4), Corner(5) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
        };

        int entity = PropModels.FirstStaticPropEntityIndex;
        float[] byCorner = [.. Enumerable.Range(0, 6).SelectMany(corner => new[] { corner, corner, corner }.Select(value => value / 10f))];
        models.StaticPropColours = new Dictionary<int, float[]> { [entity] = byCorner };

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]),
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        scene.Pose(Info());

        ModelInstance drawn = scene.Instances.ShouldHaveSingleItem();
        drawn.BakedColours.ShouldNotBeNull()
            .ShouldBe([0f, 0f, 0f, .2f, .2f, .2f, .4f, .4f, .4f, .1f, .1f, .1f, .3f, .3f, .3f, .5f, .5f, .5f]);
        drawn.Light.ShouldBeNull("a baked prop takes no ambient cube");
        drawn.Sun.ShouldBeNull("nor the sun");
        drawn.Locals.ShouldBeEmpty("nor the lamp beside it");
    }

    /// <remarks>
    /// **B514, through the production pose.** A static prop with baked colours whose model is flagged
    /// `STUDIOHDR_FLAGS_USES_BUMPMAPPING` (`studiorender.dll FUN_180057da0`: a `$phong` or `$bumpmap` material) is
    /// refused static lighting (`engine.dll FUN_1800eb1a0`): it draws WITHOUT its colours, with its handle's cube and
    /// the style-0 lamp the colours would have held (`FUN_1801ba590` flags 7). The flag clear is the control — the
    /// scene above.
    /// </remarks>
    [TestCase(Content.Assets.StudioModelFlags.StaticProp | Content.Assets.StudioModelFlags.UsesBumpmapping, false)]
    [TestCase(Content.Assets.StudioModelFlags.StaticProp, true)]
    public void Pose_AStaticPropWithBakedColours_DrawsThemUnlessItsModelIsFlaggedBumpMapped(int studioFlags, bool baked)
    {
        PropVertex Corner(int index) => new(index, 0f, 0f, 0f, 0f, MaterialIndex: 3);

        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { Corner(0), Corner(1), Corner(2) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = studioFlags,
            },
        };

        int entity = PropModels.FirstStaticPropEntityIndex;
        models.StaticPropColours = new Dictionary<int, float[]> { [entity] = [.. Enumerable.Repeat(0.25f, 9)] };

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]),
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        scene.Pose(Info());

        ModelInstance drawn = scene.Instances.ShouldHaveSingleItem();

        if (baked)
        {
            drawn.BakedColours.ShouldNotBeNull();
            drawn.Light.ShouldBeNull();
            drawn.Locals.ShouldBeEmpty();
        }
        else
        {
            drawn.BakedColours.ShouldBeNull("a bump-mapped model is refused its colour mesh");
            drawn.Light.ShouldNotBeNull("and takes its handle's cube");
            drawn.Locals.ShouldNotBeNull().ShouldHaveSingleItem("and the style-0 lamp its colours would have held");
        }
    }

    /// <remarks>
    /// **B642, the static prop's decal light.** `engine.dll` hands a colour-mesh static prop's decals the draw state plus
    /// the record's static state (`0x1800f1bd0` under `r_decalstaticprops`, `0x1800eb5e0`): the full state at the lighting
    /// origin, which is what a bump-mapped prop at the same place draws ITSELF with (flags 7). So the baked prop's
    /// `DecalLight` must equal the bump-mapped prop's own cube, lamp and sun, while its own draw keeps no cube and no lamp.
    /// The bump-mapped prop carries none: its decals take its own light.
    /// </remarks>
    [Test]
    public void Pose_AStaticPropWithBakedColours_HandsItsDecalsTheFullStateABumpMappedPropDrawsWith()
    {
        ModelInstance Drawn(int studioFlags)
        {
            EntityModelSet models = new()
            {
                Geometry = _ => new PropModels.ModelFrames(
                    [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(1, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(2, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                    new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                    [0],
                    [true])
                {
                    StudioFlags = studioFlags,
                },
                StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.. Enumerable.Repeat(0.25f, 9)] },
                Decals = ModelDecalsDrawTests.HoldingADecal(0),
            };

            MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
            {
                Upload = new Uploads(),
                Appearance = new Appearance(),
                Lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]),
                StaticProps =
                    [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
            };

            scene.Build([], [], Info());
            scene.Pose(Info());

            return scene.Instances.ShouldHaveSingleItem();
        }

        ModelInstance baked = Drawn(Content.Assets.StudioModelFlags.StaticProp);
        ModelInstance bumped = Drawn(Content.Assets.StudioModelFlags.StaticProp | Content.Assets.StudioModelFlags.UsesBumpmapping);

        baked.BakedColours.ShouldNotBeNull("the control: the prop draws its colours");
        baked.Light.ShouldBeNull("and its own draw takes no cube");
        bumped.Light.ShouldNotBeNull("the control: the bump-mapped prop is lit by its handle's cube");

        DecalLighting decal = baked.DecalLight.ShouldNotBeNull("a colour-mesh prop holding a decal is lit by the full state");

        decal.Cube.ShouldBe(bumped.Light.Value);
        decal.Locals.ShouldHaveSingleItem().ShouldBe(bumped.Locals.ShouldNotBeNull().ShouldHaveSingleItem(), "the style-0 lamp the colours hold");
        decal.Sun.ShouldBe(bumped.Sun);
        bumped.DecalLight.ShouldBeNull("a bump-mapped prop's decals take its own light");
    }

    /// <summary>A colour-mesh static prop under the recorder's fireball, a live dlight, holding a decal or not.</summary>
    private static (MomentScene Scene, LevelLighting Lighting, EntityModelSet Models) UnderAFireball(bool holdsADecal)
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.5f, .5f, .5f] },
            Decals = holdsADecal ? ModelDecalsDrawTests.HoldingADecal(0) : new ModelDecals(),
        };

        LevelLighting lighting = StaticPlusDynamicLightingConformanceTests.Map([]);
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = lighting,
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");

        scene.Build([], [fireball], Info() with { Recorder = 9 });

        return (scene, lighting, models);
    }

    /// <remarks>
    /// **A prop holding no decal pays nothing for one** (B642 review): `engine.dll` builds the decal light only for a
    /// prop whose record holds decals (`record + 0x10 != 0`, `0x1800f1bd0`, `0x1800eb5e0`). Under a live dlight the flags-6
    /// draw ranks; the flags-7 decal light must not rank a second time, nor allocate. The holder is the control.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropUnderALiveDlight_LightsItsDecalsOnlyWhenItHoldsOne()
    {
        (MomentScene bare, LevelLighting bareLighting, _) = UnderAFireball(holdsADecal: false);
        (MomentScene held, LevelLighting heldLighting, _) = UnderAFireball(holdsADecal: true);

        bare.Pose(Info() with { Recorder = 9 });
        held.Pose(Info() with { Recorder = 9 });

        held.Instances.Single(static instance => instance.EntityIndex == PropModels.FirstStaticPropEntityIndex)
            .DecalLight.ShouldNotBeNull("the control: a holder is lit")
            .Locals.ShouldHaveSingleItem().Z.ShouldBe(120f, "with the fireball");
        heldLighting.FullStateRequests.ShouldBe(1, "the control: its decal light asked for flags 7 once");

        ModelInstance drawn = bare.Instances.Single(static instance => instance.EntityIndex == PropModels.FirstStaticPropEntityIndex);
        drawn.Locals.ShouldNotBeNull().ShouldHaveSingleItem("the control: the dlight reached the draw");
        drawn.DecalLight.ShouldBeNull();
        bareLighting.FullStateRequests.ShouldBe(0, "no second ranking for a prop with no decal");
    }

    /// <remarks>
    /// **The decal light follows the light, and is kept only while the light holds** (B642 review): posed after the
    /// fireball's dlight has died, the holder takes a new one without the lamp; posed again with nothing changed, it keeps
    /// that one. A reuse test that always kept the old one would draw the dead lamp. (Under a live dlight the lamps are
    /// ranked into a new list each pose, so nothing is kept then.)
    /// </remarks>
    [Test]
    public void Pose_ADecalHoldingPropAfterTheDlightDiesThenAgain_TakesTheNewLightThenKeepsIt()
    {
        (MomentScene scene, _, _) = UnderAFireball(holdsADecal: true);
        static ModelInstance Prop(MomentScene of) =>
            of.Instances.Single(static instance => instance.EntityIndex == PropModels.FirstStaticPropEntityIndex);
        void PoseAt(int tick)
        {
            MomentInfo at = Info() with { Tick = tick, CurrentTick = tick, Recorder = 9 };
            scene.Build([], [], at);
            scene.Pose(at);
        }

        scene.Pose(Info() with { Recorder = 9 });
        DecalLighting lit = Prop(scene).DecalLight.ShouldNotBeNull();

        // Tick 10 is drawn before that frame's `CL_DecayLights`; tick 11 is the first without the dlight.
        PoseAt(10);
        PoseAt(11);
        DecalLighting dark = Prop(scene).DecalLight.ShouldNotBeNull();

        PoseAt(12);

        lit.Locals.ShouldHaveSingleItem("the control: the fireball lit the first");
        dark.Locals.ShouldBeEmpty("the dead dlight's lamp is gone");
        Prop(scene).DecalLight.ShouldBeSameAs(dark, "nothing changed: the kept instance");
    }

    /// <summary>A colour-mesh static prop posed before any decal, with the pool it will be shot into.</summary>
    private static (MomentScene Scene, EntityModelSet Models, ModelDecals Pool, LevelLighting Lighting) PosedBeforeItsDecal()
    {
        ModelDecals pool = new();
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(1, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(2, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = Content.Assets.StudioModelFlags.StaticProp,
            },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.. Enumerable.Repeat(0.25f, 9)] },
            Decals = pool,
        };

        LevelLighting lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]);
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = lighting,
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        scene.Pose(Info());

        return (scene, models, pool, lighting);
    }

    /// <summary>Shoots the prop at lump 0, as the decal replay does after the pose.</summary>
    private static void ShootTheProp(ModelDecals pool) =>
        pool.AddClipped(
            DecalReplay.StaticPropKey(0), ModelDecalsDrawTests.Face, System.Numerics.Vector3.Zero,
            new System.Numerics.Vector3(-1.1f, 0f, 0f), 4f, 0).ShouldBeTrue("the control: the decal took");

    /// <remarks>
    /// **The replay's real timing** (B642 review): `DecalEffects.StepOver` places a static prop's decals AFTER the pose — a
    /// map's first frame, after a seek — and `MomentPresenter.PoseNow` poses once per build, so a paused viewer never poses
    /// again. The first draw must still light the decal with the full state, as `engine.dll` does with the record's state
    /// built at load (`0x1800eac60`), not with the prop's own flags-6 light.
    /// </remarks>
    [Test]
    public void LightDecalHolders_ADecalPlacedAfterThePose_IsLitAtTheFirstDraw()
    {
        (MomentScene scene, EntityModelSet models, ModelDecals pool, LevelLighting lighting) = PosedBeforeItsDecal();
        ModelInstance prop = scene.Instances.ShouldHaveSingleItem();

        prop.DecalLight.ShouldBeNull("the control: posed before the decal, it carries none");

        ShootTheProp(pool);
        ModelDecals.SourceOf(prop, ModelDecals.LightFor(prop, pool).DecalLit)
            .ShouldBe(DecalLightSource.Fallback, "the control: placed and not yet lit, it is the defect's fallback");

        models.LightDecalHolders();

        (Content.Bsp.AmbientCube? light, SunLight? sun, IReadOnlyList<Content.Bsp.LocalLight>? locals, bool decalLit) = ModelDecals.LightFor(prop, pool);

        ModelDecals.SourceOf(prop, decalLit).ShouldBe(DecalLightSource.DecalLight, "no fallback for a colour-mesh holder");
        (float x, float y, float z) = models.IlluminationPoint(scene.StaticProps[0], scene.StaticProps[0].Pose);
        (Content.Bsp.PointLighting full, SunLight? fullSun) = lighting.StaticPropFullLightingAt(PropModels.FirstStaticPropEntityIndex, x, y, z);

        decalLit.ShouldBeTrue("the first draw takes the decal light");
        light.ShouldBe(full.Cube);
        sun.ShouldBe(fullSun);
        locals.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe(full.Locals.ShouldHaveSingleItem(), "the style-0 lamp the colours hold");
    }

    /// <remarks>
    /// **A paused seek** (B642 review): the seek clears the props' decals and the replay places them again, with no pose
    /// between. The light follows the pool: gone with the decals, back with the new ones, all without a pose.
    /// </remarks>
    [Test]
    public void LightDecalHolders_APausedSeekClearsThenReplacesTheDecal_FollowsThePoolWithoutAPose()
    {
        (MomentScene scene, EntityModelSet models, ModelDecals pool, _) = PosedBeforeItsDecal();
        ModelInstance prop = scene.Instances.ShouldHaveSingleItem();

        ShootTheProp(pool);
        models.LightDecalHolders();
        ModelDecals.LightFor(prop, pool).DecalLit.ShouldBeTrue("the control: lit before the seek");

        pool.ClearWhere(DecalReplay.IsStaticPropKey);
        models.LightDecalHolders();
        pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldBeNull("the seek took the decal and its light");

        ShootTheProp(pool);
        models.LightDecalHolders();
        ModelDecals.LightFor(prop, pool).DecalLit.ShouldBeTrue("replayed after the seek, lit again with no pose");
        models.LateDecalLights.ShouldBe(2, "lit once per change of the pool");
    }

    /// <remarks>
    /// **Only a static prop's decals relight** (B642 review 3): a player's decal, heal, über, class change or cloak changes
    /// the pool, and none of them changes a static prop's light. The pass is counted; the prop's decal is the control.
    /// </remarks>
    [Test]
    public void LightDecalHolders_APlayersDecalThenAPropsDecal_RelightsOnlyForTheProps()
    {
        (_, EntityModelSet models, ModelDecals pool, _) = PosedBeforeItsDecal();

        models.LightDecalHolders();
        int passes = models.DecalLightPasses;

        pool.AddClipped(4, ModelDecalsDrawTests.Face, System.Numerics.Vector3.Zero, new System.Numerics.Vector3(-1.1f, 0f, 0f), 4f, 0)
            .ShouldBeTrue("the control: the player's decal took");
        pool.Clear(4);
        models.LightDecalHolders();
        models.DecalLightPasses.ShouldBe(passes, "a player's decal kept and cleared lights nothing");

        ShootTheProp(pool);
        models.LightDecalHolders();
        models.DecalLightPasses.ShouldBe(passes + 1, "the prop's decal does");
    }

    /// <remarks>
    /// **A new pool is lit whatever its version** (B642 review 3): two pools each holding one prop decal share a static
    /// version, so a pass that compared versions alone would skip the second.
    /// </remarks>
    [Test]
    public void LightDecalHolders_ThePoolSwappedForOneOfTheSameVersion_LightsTheNewPool()
    {
        (_, EntityModelSet models, ModelDecals first, _) = PosedBeforeItsDecal();
        ModelDecals second = new();

        ShootTheProp(first);
        ShootTheProp(second);
        second.StaticPropVersion.ShouldBe(first.StaticPropVersion, "the control: the versions match");

        models.LightDecalHolders();
        models.Decals = second;
        models.LightDecalHolders();

        second.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldNotBeNull();
    }

    /// <remarks>
    /// **A pass allocates nothing of its own** (B642 review 3): its key and light lists are reused and walked by struct
    /// enumerators. Measured on a pass with nothing left to light, after a warm pass has grown the lists.
    /// </remarks>
    [Test]
    public void LightDecalHolders_APassWithNothingToLight_AllocatesNothing()
    {
        (_, EntityModelSet models, ModelDecals pool, _) = PosedBeforeItsDecal();

        ShootTheProp(pool);
        models.LightDecalHolders();
        pool.ClearWhere(DecalReplay.IsStaticPropKey);
        models.LightDecalHolders();
        ShootTheProp(pool);
        models.LightDecalHolders();
        pool.ClearWhere(DecalReplay.IsStaticPropKey);

        int passes = models.DecalLightPasses;
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        models.LightDecalHolders();
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        models.DecalLightPasses.ShouldBe(passes + 1, "the control: the pass ran");
        allocated.ShouldBe(0);
    }

    /// <remarks>
    /// **A decal placed before the level's lighting is precached is lit once it is** (B642 review 3 follow-up): a map's
    /// colours reset the origins, and the origins are recorded only when the next pack precaches the static props. A decal
    /// step that ran in between found no origin and marked the pool lit; with nothing else changing the pool, a paused
    /// viewer would draw that decal under the prop's own flags-6 light for ever. The precache must re-open the pass.
    /// </remarks>
    [Test]
    public void LightDecalHolders_ADecalPlacedBeforeThePrecache_IsLitOnceThePrecacheRecordsItsOrigin()
    {
        Content.Bsp.AmbientCube cube = new((0.1f, 0.2f, 0.3f), default, default, default, default, default);
        ModelDecals pool = new();
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(1, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(2, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = Content.Assets.StudioModelFlags.StaticProp,
            },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.. Enumerable.Repeat(0.25f, 9)] },
            StaticPropFullLighting = (_, _, _, _) => (Content.Bsp.PointLighting.Bounce(cube), null),
            StaticProps = [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
            Decals = pool,
        };

        ShootTheProp(pool);
        models.LightDecalHolders();
        pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldBeNull("the control: no origin recorded yet, nothing lit");

        models.Add([]);
        models.LightDecalHolders();

        pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldNotBeNull("lit once the precache recorded the origin").Cube.ShouldBe(cube);
    }

    /// <remarks>
    /// **A switch change builds the colour meshes again, and their decal origins with them** (B720 review): TF2's restore
    /// after a `mat_bumpmap` or `mat_phong` change rebuilds the static props' colour data (`engine.dll` `FUN_1800f7b40`,
    /// `CModelRender` +0x78). Clearing the origins and leaving them unrecorded would leave a decal placed after the change
    /// under the prop's flags-6 light for good. The dome stays coloured under `mat_phong 0` (no `$phong` material), so it
    /// must stay lit.
    /// </remarks>
    [Test]
    public void LightDecalHolders_ADecalPlacedAfterASwitchChange_IsLit()
    {
        Content.Bsp.AmbientCube cube = new((0.1f, 0.2f, 0.3f), default, default, default, default, default);
        ModelDecals pool = new();
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(1, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(2, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = Content.Assets.StudioModelFlags.StaticProp,
            },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.. Enumerable.Repeat(0.25f, 9)] },
            StaticPropFullLighting = (_, _, _, _) => (Content.Bsp.PointLighting.Bounce(cube), null),
            StaticProps = [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
            Decals = pool,
        };

        models.Add([]);
        models.MaterialSwitches = new MaterialSwitches(BumpMapping: true, Phong: false);

        ShootTheProp(pool);
        models.LightDecalHolders();

        pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldNotBeNull().Cube.ShouldBe(cube);
    }

    /// <remarks>
    /// **A pass that lights a holder allocates nothing either** (B642 review 3 follow-up): the prop is shot again under
    /// unchanged light, so the pass walks a holder, asks for its full state, takes the kept instance back and refills the
    /// late lights. The empty pass above cannot see an allocation in that half.
    /// </remarks>
    [Test]
    public void LightDecalHolders_APassOverAHolderUnderUnchangedLight_AllocatesNothing()
    {
        (_, EntityModelSet models, ModelDecals pool, _) = PosedBeforeItsDecal();

        ShootTheProp(pool);
        models.LightDecalHolders();
        DecalLighting kept = pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldNotBeNull("the control: the warm pass lit it");
        ShootTheProp(pool);
        models.LightDecalHolders();
        ShootTheProp(pool);

        int passes = models.DecalLightPasses;
        int lights = models.LateDecalLights;
        long before = System.GC.GetAllocatedBytesForCurrentThread();
        models.LightDecalHolders();
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        models.DecalLightPasses.ShouldBe(passes + 1, "the control: the pass ran");
        models.LateDecalLights.ShouldBe(lights + 1, "the control: it lit the holder");
        pool.LateLightOf(DecalReplay.StaticPropKey(0)).ShouldBeSameAs(kept, "the control: the kept instance, nothing rebuilt");
        allocated.ShouldBe(0);
    }

    /// <remarks>
    /// **And no allocation for it**: the same non-holding prop posed with the decal light wired and without, after a
    /// warm-up pose each, allocates the same bytes per pose.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropHoldingNoDecalUnderALiveDlight_AllocatesNothingForTheDecalLight()
    {
        long Allocated(bool wired)
        {
            (MomentScene scene, _, EntityModelSet models) = UnderAFireball(holdsADecal: false);

            if (!wired)
            {
                models.StaticPropFullLighting = null;
            }

            scene.Pose(Info() with { Recorder = 9 });
            scene.Pose(Info() with { Recorder = 9 });

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            scene.Pose(Info() with { Recorder = 9 });

            return System.GC.GetAllocatedBytesForCurrentThread() - before;
        }

        long unwired = Allocated(wired: false);

        Allocated(wired: true).ShouldBe(unwired);
    }

    /// <remarks>
    /// **And that decal state is built with the colour mesh, at load, not in play** (B642, B607): `engine.dll`
    /// `0x1800eac60` fills `record + 0x88` from the static state when it builds the colour mesh. A `.vhv` prop's static
    /// state was never built before B642, so its first draw would cast its rays mid-play.
    /// </remarks>
    [Test]
    public void Pose_AStaticPropWithBakedColours_BuildsItsDecalsStaticStateBeforeTheFirstDraw()
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(1, 0f, 0f, 0f, 0f, MaterialIndex: 3), new PropVertex(2, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = Content.Assets.StudioModelFlags.StaticProp,
            },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.. Enumerable.Repeat(0.25f, 9)] },
            Decals = ModelDecalsDrawTests.HoldingADecal(0),
        };

        LevelLighting lighting = LevelLightingTests.Lit([LevelLightingTests.Lamp((0f, 0f, 120f), 400f)]);
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = lighting,
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/dome.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());

        lighting.StaticStateBuilds.ShouldBe(1, "built as the level's props are packed");

        scene.Pose(Info());

        scene.Instances.ShouldHaveSingleItem().DecalLight.ShouldNotBeNull("the control: the draw read it");
        lighting.StaticStateBuilds.ShouldBe(1, "the draw read the state built at load");
    }

    /// <remarks>
    /// **B424 corrected, through the production route.** On DX9 (`engine.dll` `0x1800f1bd0`, hardware config `+0x150`
    /// true) a baked prop KEEPS its colours and draws with `FUN_1801ba590(handle, 6 + bit)`: no static state, plus the
    /// handle's styled lights (`FUN_1801b6bf0`: style nonzero, in PVS, in reach) at their current values. A switched-on
    /// style lights it, whether it animates or not; one at 'a' (value 0), style 0, out of PVS or out of reach does not.
    /// The first version of this test asserted the colours DROPPED under a flicker — the non-DX9 branch TF2 never takes.
    /// </remarks>
    [TestCase(StaticPlusDynamicLightingConformanceTests.Flicker, 5, 0, 100000f, true)]
    [TestCase("m", 5, 0, 100000f, true)]
    [TestCase("a", 5, 0, 100000f, false)]
    [TestCase("m", 0, 0, 100000f, false)]
    [TestCase("m", 5, 1, 100000f, false)]
    [TestCase("m", 5, 0, 10f, false)]
    public void Pose_ABakedStaticPropBesideAStyledLamp_KeepsItsColoursAndTakesTheLitLamp(
        string pattern, int style, int cluster, float radius, bool lamp)
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
        };

        models.StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.5f, .5f, .5f] };

        LightStyleValues values = new();
        values.Set(style, pattern);
        values.Advance(0d);

        LevelLighting lighting = StaticPlusDynamicLightingConformanceTests.Map(
            [StaticPlusDynamicLightingConformanceTests.Lamp(style, cluster, radius)]);
        lighting.StyleScale = values.Scale;

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = lighting,
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        scene.Pose(Info());

        ModelInstance drawn = scene.Instances.ShouldHaveSingleItem();

        drawn.BakedColours.ShouldBe([.5f, .5f, .5f], "DX9 keeps the colour mesh");
        drawn.Sun.ShouldBeNull("the sun is a style-0 light, in the colours");

        if (lamp)
        {
            drawn.Locals.ShouldNotBeNull().ShouldHaveSingleItem().Z.ShouldBe(120f);
            drawn.Light.ShouldBe(LevelLighting.NoStaticState, "flags 6: the cube starts at zero");
        }
        else
        {
            drawn.Locals.ShouldBeEmpty();
            drawn.Light.ShouldBeNull();
        }
    }

    /// <remarks>
    /// **B669's flags-6 cube.** `FUN_1801ba590` starts a baked prop's cube at zero, and `FUN_1801b60a0` folds the light
    /// that loses the fifth rank into it through `FUN_1801b5db0`. So a fifth styled lamp shows in the cube, not as a
    /// slot. Dropping the cube for `NoStaticState` made the loser vanish while the test above stayed green.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropBesideFiveStyledLamps_DrawsTheLoserInItsCube()
    {
        Content.Bsp.BspWorldLight lamp = StaticPlusDynamicLightingConformanceTests.Lamp(BakedLampStyle, 0);
        Content.Bsp.BspWorldLight loser = LevelLightingTests.Lamp((0f, 0f, 140f), 400f) with { Style = BakedLampStyle, Cluster = 0 };

        (ModelInstance drawn, LightStyleValues values) = BakedPropAmong([lamp, lamp, lamp, lamp, loser]);

        drawn.Locals.ShouldNotBeNull().Count.ShouldBe(4, "the fifth lamp loses its slot");
        drawn.Light.ShouldBe(
            Content.Bsp.LocalLights.Fold(LevelLighting.NoStaticState, loser, 0f, 0f, 100f, values.Scale),
            "the cube starts at zero and holds exactly the loser, folded at the prop's own point");
    }

    /// <remarks>
    /// **The cube is added whatever the slot count** (`FUN_1801ba590`). This blue lamp passes the brightest-channel `r_worldlightmin` that
    /// lists it (0.2 / 20² = 0.0005) and fails the luminance one that ranks it, so `FUN_1801b60a0` folds it and no slot is taken. Testing the
    /// slot count for whether a cube exists lost it.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropBesideASubMinimumStyledLamp_KeepsTheFoldedCubeWithNoSlot()
    {
        Content.Bsp.BspWorldLight faint = LevelLightingTests.Lamp((0f, 0f, 120f), 0f) with { Intensity = (0f, 0f, .2f), Style = BakedLampStyle, Cluster = 0 };

        (ModelInstance drawn, LightStyleValues values) = BakedPropAmong([faint]);

        drawn.Locals.ShouldBeEmpty();
        drawn.Light.ShouldBe(Content.Bsp.LocalLights.Fold(LevelLighting.NoStaticState, faint, 0f, 0f, 100f, values.Scale));
        drawn.Light.ShouldNotBe(LevelLighting.NoStaticState, "the control: the fold is not zero, or this cannot tell the two apart");
    }

    private const int BakedLampStyle = 5;

    /// <summary>A baked static prop at z = 100, posed among these lights with <see cref="BakedLampStyle"/> at full value.</summary>
    private static (ModelInstance Drawn, LightStyleValues Values) BakedPropAmong(IReadOnlyList<Content.Bsp.BspWorldLight> lights)
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
        };

        models.StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.5f, .5f, .5f] };

        LightStyleValues values = new();
        values.Set(BakedLampStyle, "m");
        values.Advance(0d);

        LevelLighting lighting = StaticPlusDynamicLightingConformanceTests.Map(lights);
        lighting.StyleScale = values.Scale;

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = lighting,
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        scene.Pose(Info());

        return (scene.Instances.ShouldHaveSingleItem(), values);
    }

    /// <remarks>
    /// **B425's static-prop bit.** `FUN_1801b5260` sets a dlight's bit in the handle's `+0x1a4` when the dlight's PVS
    /// holds the prop, and `FUN_1801ba590` bit 2 ranks it in on top of the colours; once `CL_DecayLights` kills it the
    /// live mask `DAT_1806996c4` clears the bit and the colours stand alone.
    /// </remarks>
    [Test]
    public void Pose_ABakedStaticPropUnderTheRecordersFireball_KeepsItsColoursAndTakesTheLightUntilItDies()
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.5f, .5f, .5f] },
        };

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = StaticPlusDynamicLightingConformanceTests.Map([]),
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };
        SceneProp fireball = new(
            300, "models/empty.mdl", SceneModelKind.Studio, new ScenePose { Z = 120f }, OwnedBy: 9,
            ClassName: "CTFProjectile_BallOfFire");

        scene.Build([], [fireball], Info() with { Recorder = 9 });
        scene.Pose(Info() with { Recorder = 9 });

        ModelInstance lit = scene.Instances.Single(instance => instance.EntityIndex == PropModels.FirstStaticPropEntityIndex);
        lit.BakedColours.ShouldBe([.5f, .5f, .5f]);
        lit.Locals.ShouldNotBeNull().ShouldHaveSingleItem().Z.ShouldBe(120f);

        MomentInfo later = Info() with { Tick = 10d, CurrentTick = 10, Recorder = 9 };
        scene.Build([], [], later);
        scene.Pose(later);
        scene.Instances.ShouldHaveSingleItem().Locals.ShouldNotBeNull().Count.ShouldBe(1, "drawn before this frame's CL_DecayLights");

        MomentInfo after = Info() with { Tick = 11d, CurrentTick = 11, Recorder = 9 };
        scene.Build([], [], after);
        scene.Pose(after);

        ModelInstance dark = scene.Instances.ShouldHaveSingleItem();
        dark.BakedColours.ShouldBe([.5f, .5f, .5f]);
        dark.Locals.ShouldBeEmpty("a dead dlight's bit is masked off");
    }

    /// <remarks>
    /// **B429, through the production route.** `FUN_1800eac60` (`engine.dll`) gives an unbaked static prop a colour mesh
    /// when its model has `STUDIOHDR_FLAGS_STATIC_PROP` (0x10), lit on the CPU by `FUN_1800ee4a0` from the handle's static
    /// state, and the draw then takes no cube and no locals; a model without the flag stays lit per frame. The corner stands at the prop's origin, 20 units under a style-0 lamp.
    /// </remarks>
    [TestCase(0x10, true)]
    [TestCase(0x0, false)]
    public void Pose_AnUnbakedStaticPropUnderALamp_IsLitOnTheCpuOnlyWhenCompiledStatic(int studioFlags, bool cpu)
    {
        MomentScene scene = UnbakedStaticProp(studioFlags, out LevelLighting lighting, out _);

        scene.Build([], [], Info());
        scene.Pose(Info());

        ModelInstance drawn = scene.Instances.ShouldHaveSingleItem();

        if (!cpu)
        {
            drawn.BakedColours.ShouldBeNull();
            drawn.Locals.ShouldNotBeNull().ShouldHaveSingleItem().Z.ShouldBe(120f);
            return;
        }

        (Content.Bsp.PointLighting state, SunLight? sun) = lighting.StaticPropLightingAt(0f, 0f, 100f);
        System.Numerics.Vector3 light = StudioPointLighting.At(state, sun, new(0f, 0f, 100f), System.Numerics.Vector3.UnitZ);

        drawn.BakedColours.ShouldBe(
        [
            PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(light.X)),
            PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(light.Y)),
            PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(light.Z)),
        ]);
        state.Locals.ShouldNotBeNull().ShouldHaveSingleItem("the control: the lamp is in the handle's state");
        System.Numerics.Vector3 cubeOnly = StudioPointLighting.At(
            Content.Bsp.PointLighting.Bounce(state.Cube), sun, new(0f, 0f, 100f), System.Numerics.Vector3.UnitZ);
        StaticPropVertexLighting.ToByte(light.X).ShouldBeGreaterThan(StaticPropVertexLighting.ToByte(cubeOnly.X), "the control: the lamp lit it");
        drawn.Light.ShouldBeNull("a colour-mesh prop takes no cube");
        drawn.Locals.ShouldBeEmpty("nor the lamp");
    }

    /// <remarks>
    /// **B429, the rebake.** `FUN_1801bb8b0` rebuilds the colour mesh (`FUN_1800f36e0`) when a listed one-frame style
    /// changes, but the rebuild reads the handle's static state (`FUN_1801ba590` flags 1), which holds no styled light
    /// (`FUN_1801b5a50`) — so switching a styled lamp beside the prop from dark to full leaves its colours as they were.
    /// </remarks>
    [Test]
    public void Pose_AStyledLampSwitchedBesideACpuLitProp_LeavesItsColours()
    {
        MomentScene scene = UnbakedStaticProp(0x10, out LevelLighting lighting, out float[] scale, styled: true);

        scene.Build([], [], Info());
        scene.Pose(Info());
        float[] before = [.. scene.Instances.ShouldHaveSingleItem().BakedColours.ShouldNotBeNull()];

        scale[0] = 1f;
        lighting.StylesChanged([5]);
        scene.Pose(Info());

        scene.Instances.ShouldHaveSingleItem().BakedColours.ShouldBe(before);

        // DX9 lights it on top instead (`FUN_1801ba590` flags 6): the styled lamp, now on, is a local light of the draw.
        scene.Instances.ShouldHaveSingleItem().Locals.ShouldNotBeNull().ShouldHaveSingleItem().Z.ShouldBe(120f);

        // The control: lit by both lamps, the corner's byte would differ — so a rebake that took the styled one would show.
        System.Numerics.Vector3 both = StudioPointLighting.At(
            lighting.LightingAt(0f, 0f, 100f), null, new(0f, 0f, 100f), System.Numerics.Vector3.UnitZ);
        PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(both.X)).ShouldNotBe(before[0]);
    }

    /// <remarks>
    /// **B429, `$constantdirectionallight`.** `FUN_1800ee4a0` calls `ComputeLightingConstDirectional` (`+0x130`) with the
    /// model's <c>constdirectionallightdot / 255</c> under flag `0x2000`: the lamp straight above arrives at 51 / 255 of
    /// its strength instead of the full N·L of 1 the ordinary path gives (the control).
    /// </remarks>
    [Test]
    public void Pose_AConstDirectionalUnbakedStaticProp_IsLitOnTheCpuWithTheModelsDot()
    {
        MomentScene scene = UnbakedStaticProp(0x2010, out LevelLighting lighting, out _, constantDot: 51);

        scene.Build([], [], Info());
        scene.Pose(Info());

        (Content.Bsp.PointLighting state, SunLight? sun) = lighting.StaticPropLightingAt(0f, 0f, 100f);
        System.Numerics.Vector3 light = StudioPointLighting.At(state, sun, new(0f, 0f, 100f), System.Numerics.Vector3.UnitZ, 0.2f);
        System.Numerics.Vector3 ordinary = StudioPointLighting.At(state, sun, new(0f, 0f, 100f), System.Numerics.Vector3.UnitZ);

        float[] drawn = scene.Instances.ShouldHaveSingleItem().BakedColours.ShouldNotBeNull();
        drawn[0].ShouldBe(PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(light.X)));
        drawn[0].ShouldNotBe(PropModels.FromVertexByte(StaticPropVertexLighting.ToByte(ordinary.X)), "the control");
    }

    /// <remarks>
    /// **B607, the handle at load.** `CStaticPropMgr::PrecacheLighting` (`engine.dll` `0x180205b20`) builds every static
    /// prop's light cache handle (`FUN_1801b8350`) when the level loads: the static state at `+0x18` and the styled list at
    /// `+0x1b0`. So the first pack of the level's static props builds both, before any draw, and the draw builds neither
    /// again — for a CPU-lit colour mesh (flags 6, whose bake reads the static state) and for a bump-mapped model (flags 7).
    /// </remarks>
    [TestCase(Content.Assets.StudioModelFlags.StaticProp)]
    [TestCase(Content.Assets.StudioModelFlags.StaticProp | Content.Assets.StudioModelFlags.UsesBumpmapping)]
    public void Build_TheStaticPropsFirstPack_BuildsTheirLightingHandlesBeforeAnyDraw(int studioFlags)
    {
        MomentScene scene = UnbakedStaticProp(studioFlags, out LevelLighting lighting, out _, styled: true);

        (lighting.StaticStateBuilds, lighting.StyledListsBuilt).ShouldBe((0, 0), "the control: nothing before the pack");

        scene.Build([], [], Info());

        (lighting.StaticStateBuilds, lighting.StyledListsBuilt).ShouldBe((1, 1), "built when the static props were packed");

        scene.Pose(Info());
        scene.Instances.ShouldHaveSingleItem();

        (lighting.StaticStateBuilds, lighting.StyledListsBuilt).ShouldBe((1, 1), "the draw read the handle built at load");
    }

    /// <remarks>
    /// **B607, a refusal that waited on a source.** With no lighting source at the first pack the CPU bake is refused — a
    /// refusal that depends on state not yet there, not a final one. Setting the source drops that answer (the
    /// delegate's setter clears the colour meshes), so the first draw builds the mesh rather than drawing the kept
    /// refusal. Production never takes this route — `LevelSystems.Load` sets the source before the pack — but a kept
    /// refusal must not outlive what it waited on.
    /// </remarks>
    [Test]
    public void Lighting_SetAfterTheStaticPropsArePacked_DropsTheRefusalAndTheFirstDrawBuildsTheMesh()
    {
        MomentScene scene = UnbakedStaticProp(0x10, out LevelLighting lighting, out _, lit: false);

        scene.Build([], [], Info());
        lighting.StaticStateBuilds.ShouldBe(0, "the control: no source at the pack");

        scene.Lighting = lighting;
        scene.Pose(Info());

        scene.Instances.ShouldHaveSingleItem().BakedColours.ShouldNotBeNull("the refusal at the pack was not kept");
        lighting.StaticStateBuilds.ShouldBe(1, "built by the first draw");
    }

    /// <remarks>
    /// **B607, a level's shutdown builds nothing.** It hands the scene the unlit source before the model set forgets the
    /// level; nothing may build the departing level's static-prop lighting against it, or that work lands in the counters
    /// the next level's `--measure` reports.
    /// </remarks>
    [Test]
    public void LevelShutdownPreEntity_WithTheStaticPropsPacked_BuildsNoStaticPropLighting()
    {
        PropVertex corner = new(0, 0f, 0f, 0f, 0f, MaterialIndex: 3);
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { corner }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true]) { StudioFlags = Content.Assets.StudioModelFlags.StaticProp },
            StaticPropColours = new Dictionary<int, float[]> { [PropModels.FirstStaticPropEntityIndex] = [.5f, .5f, .5f] },
        };

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            Lighting = StaticPlusDynamicLightingConformanceTests.Map([]),
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        scene.Build([], [], Info());
        models.BakedBuilds.ShouldBe(1, "the control: the pack built it");
        (long bakedTicks, long precacheTicks) = (models.BakedBuildTicks, models.PrecacheTicks);

        scene.LevelShutdownPreEntity();

        (models.BakedBuilds, models.BakedBuildTicks, models.PrecacheTicks).ShouldBe((1, bakedTicks, precacheTicks));
    }

    private static MomentScene UnbakedStaticProp(
        int studioFlags, out LevelLighting lighting, out float[] scale, bool styled = false, byte constantDot = 0, bool lit = true)
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [new[] { new PropVertex(0, 0f, 0f, 0f, 0f, MaterialIndex: 3) }],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true])
            {
                StudioFlags = studioFlags,
                ConstantDirectionalLightDot = constantDot,
            },
        };

        float[] styleScale = [0f];
        scale = styleScale;

        // 200 over 20² is 0.5 a lamp on top of the cube's 0.5: one lamp or two stay under the table's clamp of 4, so a
        // styled lamp would show if it were taken.
        Content.Bsp.BspWorldLight Dim(int style) =>
            LevelLightingTests.Lamp((0f, 0f, 120f), 200f) with { Style = style, Cluster = 0 };

        lighting = StaticPlusDynamicLightingConformanceTests.Map(styled ? [Dim(0), Dim(5)] : [Dim(0)]);
        lighting.StyleScale = style => style == 5 ? styleScale[0] : 1f;

        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
            StaticProps =
                [PropModels.StaticModel(new Content.Bsp.BspStaticProp("models/props/crate.mdl", 0f, 0f, 100f, 0f, 0f, 0f, 1f), 0)],
        };

        if (lit)
        {
            scene.Lighting = lighting;
        }

        return scene;
    }


    /// <summary>
    /// One weapon with a display model, so <c>Weapons.For</c> can answer in a unit test.
    /// </summary>
    /// <remarks>
    /// **Written because its absence is what made B257 untestable.** `WeaponModels.For` returns null
    /// with no schema, so the first-person weapon never became a prop and the arms could not be told
    /// apart from it by counting. Synthetic rather than the real `items_game.txt` for the reason
    /// `CLAUDE.md` gives: eight megabytes read per test, and no ground truth — here the test put the
    /// model there and knows what to predict.
    /// </remarks>
    private const string WeaponSchema = """
        "items_game"
        {
            "items"
            {
                "205"
                {
                    "name" "Rocket Launcher"
                    "model_player" "models/weapons/w_models/w_rocketlauncher.mdl"
                }
            }
        }
        """;

    /// <remarks>
    /// **The players have to survive the gap between `Build` and `Pose`, and nothing tested it**
    /// (B257). Splitting the two put the player list in a field, and emptying that field on purpose
    /// left all 290 tests green — so the one piece of state the split introduced was unverified.
    ///
    /// `players` is how `AddViewmodel` finds the followed player, and from that player come the
    /// class ARMS (`Appearance.Hands`, which is B242's sleeve) and the first-person WEAPON
    /// (`Weapons.For`). Losing the list draws a first-person view with neither, silently.
    ///
    /// **Two earlier attempts were deleted for being insensitive**, and both failures are the same
    /// shape: an input where a working list and a lost one predict the same observation. A `v_` model
    /// gives one prop either way, because `AttachesToHands` compares the viewmodel's own path to the
    /// hands path and only the `c_` scheme separates them; and without a schema `Weapons.For`
    /// answers null whether or not the player was found. This setup fixes both — hands that match,
    /// and a schema that resolves — so the arms and the weapon are two props when the list survives
    /// and fewer when it does not.
    /// </remarks>
    [Test]
    public void Pose_AfterBuild_StillKnowsThePlayersBuildWasGiven()
    {
        MomentScene scene = Posable();

        scene.Weapons = new WeaponModels(
            _ => System.Text.Encoding.UTF8.GetBytes(WeaponSchema),
            new RecordingLogger());

        // **The viewmodel's own model IS the arms**, which is what `AttachesToHands` tests for and
        // what the `c_` scheme actually networks. The weapon then hangs off it as a second prop.
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/c_models/c_soldier_arms.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand),
        };

        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            EyeCamera = Eye(),
            DrawViewmodel = true,
        };

        scene.Build(
            [Soldier(entity: 3) with { WeaponItem = 205 }],
            [],
            info);

        scene.Pose(info);

        scene.ViewmodelInstances.Count.ShouldBe(
            2,
            "arms and weapon — the followed player must still be findable when the pose runs");
    }

    /// <remarks>
    /// **In third person every owner is drawn, so `bUseViewModel` is false** (B771, `econ_wearable.cpp:375-393`): the
    /// `CTFWearableVM` goes from the draw list and the `CTFWearable` beside it stays, the control. Measured before on
    /// `demostf-cp_process_f12-2026-08-08-2207` tick 60000: the Botkiller's viewmodel twin 362 was in `Drawn`.
    /// </remarks>
    [Test]
    public void Build_InThirdPerson_DrawsTheWorldWearableAndNotItsViewmodelTwin()
    {
        MomentScene scene = Scene();
        SceneProp twin = Prop("models/player/items/mvm_loot/demo/fob_h_stickybomb_diamond.mdl", entity: 362) with
        {
            AttachedTo = 53,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = ViewModelWearables.ClassName,
        };
        SceneProp world = twin with { EntityIndex = 364, AttachedTo = 3, ClassName = "CTFWearable" };

        scene.Build([Soldier(entity: 3)], [twin, world], Info());

        (scene.Drawn.Any(prop => prop.EntityIndex == 362), scene.Drawn.Any(prop => prop.EntityIndex == 364))
            .ShouldBe((false, true));
    }

    /// <remarks>
    /// **A viewmodel wearable leaves the world and joins the first-person pass** (B771, `econ_wearable.cpp:185-192`,
    /// `:375-393`): in no world list, and drawn on the viewmodel it follows. One following another viewmodel is the
    /// control: the first-person pass holds the viewmodel alone.
    /// </remarks>
    [TestCase(53, 2, TestName = "Pose_AViewmodelWearableOnTheFollowedViewmodel_IsDrawnInFirstPersonOnly")]
    [TestCase(54, 1, TestName = "Pose_AViewmodelWearableOnAnotherViewmodel_IsNotDrawnInFirstPerson")]
    public void Pose_AViewmodelWearable_IsDrawnOnlyOnItsViewmodel(int attachedTo, int viewmodelInstances)
    {
        MomentScene scene = Posable();
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_rocketlauncher.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand,
                EntityIndex: 53),
        };
        SceneProp botkiller = Prop("models/player/items/mvm_loot/soldier/fob_h_rocket.mdl", entity: 60) with
        {
            AttachedTo = attachedTo,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = ViewModelWearables.ClassName,
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };

        scene.Build([Soldier(entity: 3)], [botkiller], info);
        scene.Pose(info);

        (scene.Drawn.Any(prop => prop.EntityIndex == 60), scene.ViewmodelInstances.Count).ShouldBe((false, viewmodelInstances));

        // Merged onto the arms, so placed where they are, not where the world copy's parent (53, in no pass) would put it.
        if (viewmodelInstances == 2)
        {
            float[] arms = scene.ViewmodelInstances[0].Matrix;
            float[] worn = scene.ViewmodelInstances[1].Matrix;
            (worn[12], worn[13], worn[14]).ShouldBe((arms[12], arms[13], arms[14]));
        }
    }

    /// <remarks>
    /// **A viewmodel wearable answers to its weapon in first person too** (B770, B771): `CTFWearable::ShouldDraw`'s
    /// active-weapon test (`tf_item_wearable.cpp:384-387`) applies to a `CTFWearableVM`, which skips only the
    /// `!pWeapon->ShouldDraw()` one. Its launcher holstered, the first-person pass holds the viewmodel alone; out, both.
    /// </remarks>
    [TestCase(41, 2, TestName = "Pose_AViewmodelWearableWhoseWeaponIsOut_IsDrawnInFirstPerson")]
    [TestCase(40, 1, TestName = "Pose_AViewmodelWearableWhoseWeaponIsHolstered_IsNotDrawnInFirstPerson")]
    public void Pose_AViewmodelWearable_AnswersToItsWeapon(int activeWeapon, int viewmodelInstances)
    {
        MomentScene scene = Posable();
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_rocketlauncher.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand,
                EntityIndex: 53),
        };
        SceneProp botkiller = Prop("models/player/items/mvm_loot/soldier/fob_h_rocket.mdl", entity: 60) with
        {
            AttachedTo = 53,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = ViewModelWearables.ClassName,
            WeaponAssociatedWith = (41, 0),
        };
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };

        scene.Build([Soldier(entity: 3) with { ActiveWeapon = activeWeapon }], [botkiller], info);
        scene.Pose(info);

        scene.ViewmodelInstances.Count.ShouldBe(viewmodelInstances);
    }

    /// <remarks>
    /// **And to the rules every wearable answers first** (B771): ghost mode, which only a `ghost_wearable` survives
    /// (`tf_item_wearable.cpp:322-335`), and the vision filter, the first line of `CEconEntity::ShouldDraw`
    /// (`econ_entity.cpp:1800`) — a Pyroland item with no recorder to see it. An ordinary item on a living, visible owner
    /// is the control.
    /// </remarks>
    [TestCase(false, 100, 2, TestName = "Pose_AnOrdinaryViewmodelWearable_IsDrawnInFirstPerson")]
    [TestCase(true, 100, 1, TestName = "Pose_AGhostsViewmodelWearable_IsNotDrawnInFirstPerson")]
    [TestCase(false, 738, 1, TestName = "Pose_AViewmodelWearableNobodyHasTheVisionFor_IsNotDrawnInFirstPerson")]
    public void Pose_AViewmodelWearable_AnswersToTheWearableRules(bool ghost, int item, int viewmodelInstances)
    {
        MomentScene scene = Posable();
        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(VisionSchema), new RecordingLogger());
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_rocketlauncher.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand,
                EntityIndex: 53),
        };
        SceneProp wearable = Prop("models/player/items/mvm_loot/soldier/fob_h_rocket.mdl", entity: 60) with
        {
            AttachedTo = 53,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = ViewModelWearables.ClassName,
            ItemDefinitionIndex = item,
        };
        ScenePlayer owner = Soldier(entity: 3) with
        {
            Conditions = ghost ? new PlayerConditions(0, 0, 1 << (PlayerConditions.HalloweenGhostMode - 64), 0, 0) : default,
        };
        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            Recorder = null,
            EyeCamera = Eye(),
            DrawViewmodel = true,
        };

        scene.Build([owner], [wearable], info);
        scene.Pose(info);

        scene.ViewmodelInstances.Count.ShouldBe(viewmodelInstances);
    }

    /// <remarks>
    /// **A zoomed local player's wearables are hidden, a viewmodel one included** (`tf_item_wearable.cpp:338-340`, B771
    /// review): the viewmodel wearables are taken from the draw list after `LocalPlayerVisibility` moved the zoomed
    /// recorder's gear out of it. Unzoomed is the control.
    /// </remarks>
    [TestCase(false, 2, TestName = "Pose_AnUnzoomedRecordersViewmodelWearable_IsDrawnInFirstPerson")]
    [TestCase(true, 1, TestName = "Pose_AZoomedRecordersViewmodelWearable_IsNotDrawnInFirstPerson")]
    public void Pose_ARecordersViewmodelWearable_FollowsTheZoom(bool zoomed, int viewmodelInstances)
    {
        MomentScene scene = Posable();
        scene.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_rocketlauncher.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand,
                EntityIndex: 53),
        };
        SceneProp wearable = Prop("models/player/items/mvm_loot/soldier/fob_h_rocket.mdl", entity: 60) with
        {
            AttachedTo = 53,
            OwnedBy = 3,
            BoneMerged = true,
            ClassName = ViewModelWearables.ClassName,
        };
        ScenePlayer recorder = Soldier(entity: 3) with { Conditions = zoomed ? new(1 << 1, 0, 0, 0, 0) : default };
        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            Recorder = 3,
            EyeCamera = Eye(),
            DrawViewmodel = true,
        };

        scene.Build([recorder, Soldier(entity: 4)], [wearable], info);
        scene.Pose(info);

        scene.ViewmodelInstances.Count.ShouldBe(viewmodelInstances);
    }

    /// <summary>
    /// A Pyroland item (738, `vision_filter_flags` 1), the Rainblower that grants Pyrovision (741, `vision_opt_in_flags`
    /// 1) and an ordinary one (100), their shipped numbers.
    /// </summary>
    private const string VisionSchema = """
        "items_game"
        {
            "attributes"
            {
                "406" { "name" "vision opt in flags" "attribute_class" "vision_opt_in_flags" "description_format" "value_is_or" "stored_as_integer" "0" }
            }
            "items"
            {
                "738" { "name" "Pet Balloonicorn" "vision_filter_flags" "1" }
                "741"
                {
                    "name" "The Rainblower"
                    "attributes" { "vision opt in flags" { "attribute_class" "vision_opt_in_flags" "value" "1" } }
                }
                "100" { "name" "an ordinary hat" }
            }
        }
        """;

    /// <summary>
    /// **The skin line is written when the skin CHANGES, not when the viewmodel does** (B595). `scene.Changed` fires on
    /// every sequence change, and each line is a flushed file write on the main thread: measured 90-118 ms a line on
    /// f12 (`docs/measurements/2026-10-24-b595-first-use-builds.md`). B191's ruling: stop writing lines nobody asked for.
    /// </summary>
    [Test]
    public void Pose_ViewmodelSequenceChangesWithTheSameSkin_LogsTheSkinOnce()
    {
        RecordingLogger log = new();
        MomentScene scene = Posable(log);
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };

        foreach (int sequence in new[] { 0, 1, 2 })
        {
            scene.Viewmodels = new FakeViewmodels
            {
                MainHand = new SceneViewmodel(
                    "models/weapons/c_models/c_soldier_arms.mdl", Sequence: sequence, PlaybackRate: 1f, OwnerEntityIndex: 3, Slot: SceneViewmodel.MainHand),
            };

            scene.Build([Soldier(entity: 3)], [], info);
            scene.Pose(info);
        }

        log.Count("viewmodel skin").ShouldBe(1);
    }

    /// <summary>A viewmodel that goes away (death, a seek onto a dead player) and returns with the same skin is a new viewmodel (B595 review).</summary>
    [Test]
    public void Pose_SameSkinAfterTheViewmodelWentAway_LogsTheSkinAgain()
    {
        RecordingLogger log = new();
        MomentScene scene = Posable(log);
        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye(), DrawViewmodel = true };
        SceneViewmodel hands = new(
            "models/weapons/c_models/c_soldier_arms.mdl", Sequence: 0, PlaybackRate: 1f, OwnerEntityIndex: 3, Slot: SceneViewmodel.MainHand);

        foreach (SceneViewmodel? main in new SceneViewmodel?[] { hands, null, hands })
        {
            scene.Viewmodels = new FakeViewmodels { MainHand = main };
            scene.Build([Soldier(entity: 3)], [], info);
            scene.Pose(info);
        }

        log.Count("viewmodel skin").ShouldBe(2);
    }

    /// <summary>A scene whose model set can actually produce an instance.</summary>
    private static MomentScene Posable(RecordingLogger? log = null)
    {
        EntityModelSet models = new()
        {
            Geometry = _ => new PropModels.ModelFrames(
                [
                    new PropVertex[]
                    {
                        new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                        new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                        new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                    },
                ],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)>
                {
                    [0] = (0, 1, 0f),
                },
                [0],
                [true]),
        };

        return new MomentScene(models, new ViewmodelScene(), log ?? new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
        };
    }

    /// <summary>A scene over the given set, whose every model is one skinned triangle, so a player draws and has bones.</summary>
    private static MomentScene SkinnedScene(EntityModelSet models)
    {
        models.Geometry = _ => new PropModels.ModelFrames(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithOneBone());

        return new MomentScene(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
        };
    }

    [Test]
    public void Build_WithNoPlayersOrProps_DrawsNothingAndDoesNotThrow()
    {
        // A demo seeks to a tick before anyone has spawned, and every frame of a freshly opened
        // viewer looks like this.
        MomentScene scene = Scene();

        Should.NotThrow(() => scene.Build([], [], Info()));

        scene.Drawn.ShouldBeEmpty();
        scene.Instances.ShouldBeEmpty();
    }

    [Test]
    public void Pose_InFirstPersonWithNoViewmodelSource_SaysSoRatherThanDrawingNothingQuietly()
    {
        // **This is a regression that shipped, found two commits later.** When the scene rebuild
        // moved out of the form, nothing assigned `Viewmodels` — so `AddViewmodel` returned on its
        // first guard and the first-person weapon never drew, with the viewer suite green at 620/620
        // throughout. Exactly B193's shape, for the second time in three commits.
        //
        // The guard is right: a viewer with no demo open has no viewmodel source and must not throw.
        // What was wrong is that it was SILENT, so an unset source and a demo that genuinely carries
        // no viewmodel looked identical.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log)
        {
            Appearance = new Appearance(),
        };

        MomentInfo info = Info() with { FirstPerson = true, Followed = 3, EyeCamera = Eye() };

        scene.Build([Soldier(entity: 3)], [], info);
        scene.Pose(info);

        scene.ViewmodelCamera.ShouldBeNull();
        log.Count("no viewmodel source").ShouldBe(1);
    }

    [Test]
    public void Pose_OutOfFirstPersonWithNoViewmodelSource_SaysNothing()
    {
        // **The control.** Third person does not want a viewmodel at all, so an absent source is not
        // a fault there — and a warning every frame from a viewer nobody has put into first person
        // is how a real warning stops being read.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        scene.Build([Soldier(entity: 3)], [], Info());
        scene.Pose(Info());

        log.Count("no viewmodel source").ShouldBe(0);
    }

    [Test]
    public void Pose_OutOfFirstPerson_ClearsTheViewmodelCamera()
    {
        // **Dropping the camera is how "draw none" is said.** The instance list is owned by the pose
        // step and survives paused frames on purpose, so leaving it populated while first person is
        // off would keep a weapon on screen after V was pressed.
        MomentScene scene = Scene();

        scene.Build([], [], Info() with { FirstPerson = false });
        scene.Pose(Info() with { FirstPerson = false });

        scene.ViewmodelCamera.ShouldBeNull();
    }

    [Test]
    public void Pose_InFirstPersonWithDrawViewmodelOff_DrawsNoWeaponEvenWithASource()
    {
        // **The assertion that actually covers the gate**, and the first attempt did not. That one
        // built a scene with NO viewmodel source and asserted the camera was null with the switch
        // off — which is true with the switch on as well, because an absent source drops the camera
        // by itself. Correct and broken predicted the same observation, so removing the
        // `!info.DrawViewmodel` clause reddened nothing. The fix is a bigger setup, not a sharper
        // assertion: a source that WOULD draw, so the switch is the only thing left deciding.
        MomentScene source = Scene();
        source.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_models/v_rocketlauncher_soldier.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand),
        };

        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            EyeCamera = Eye(),
            DrawViewmodel = false,
        };

        source.Build([Soldier(entity: 3)], [], info);
        source.Pose(info);

        source.ViewmodelCamera.ShouldBeNull(
            "r_drawviewmodel 0 means no weapon in hand, however much of one is available");
    }

    [Test]
    public void Pose_InFirstPersonWithDrawViewmodelOn_DrawsTheWeapon()
    {
        // **The control for the case above**, identical but for the switch. Without it, "the switch
        // turned it off" is indistinguishable from "this setup never draws anything" — which is
        // exactly the trap the first attempt fell into.
        MomentScene source = Scene();
        source.Viewmodels = new FakeViewmodels
        {
            MainHand = new SceneViewmodel(
                "models/weapons/v_models/v_rocketlauncher_soldier.mdl",
                Sequence: 0,
                PlaybackRate: 1f,
                OwnerEntityIndex: 3,
                Slot: SceneViewmodel.MainHand),
        };

        MomentInfo info = Info() with
        {
            FirstPerson = true,
            Followed = 3,
            EyeCamera = Eye(),
            DrawViewmodel = true,
        };

        source.Build([Soldier(entity: 3)], [], info);
        source.Pose(info);

        source.ViewmodelCamera.ShouldNotBeNull(
            "the same setup with the switch on must reach the viewmodel");
    }

    /// <summary>A viewmodel source that hands back whatever it was given.</summary>
    private sealed class FakeViewmodels : IViewmodelSource
    {
        public SceneViewmodel? MainHand { get; init; }

        public SceneViewmodel? MainHandAt(int tick, int player) => MainHand;

        public SceneViewmodel? OffHandAt(int tick, int player) => null;
    }

    [Test]
    public void Pose_InFirstPersonWithDrawViewmodelOff_SaysNothingAboutAMissingSource()
    {
        // **With the viewmodel switched off, an absent source is not a wiring fault** — nothing was
        // going to be drawn. Warning anyway would be the same mistake the third-person clause above
        // already avoids, and it would fire every frame for anyone running `r_drawviewmodel 0`.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        scene.Build(
            [Soldier(entity: 3)],
            [],
            Info() with { FirstPerson = true, DrawViewmodel = false });

        log.Count("no viewmodel source").ShouldBe(0);
    }

    [Test]
    public void Pose_InFirstPersonWithDrawViewmodelOn_StillReportsAMissingSource()
    {
        // **The control, and it is the one that matters here.** Without it the assertion above is
        // satisfied by a scene that stopped reporting missing sources altogether — which is exactly
        // the alarm B193 was filed to add, so silencing it by accident would undo that.
        RecordingLogger log = new();
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), log);

        MomentInfo info = Info() with { FirstPerson = true, DrawViewmodel = true };

        scene.Build([Soldier(entity: 3)], [], info);
        scene.Pose(info);

        log.Count("no viewmodel source").ShouldBe(1, "the switch is on, so a missing source is a fault");
    }

    /// <remarks>
    /// **The world-model question has to reach the resolver, and only the scene's own draw list can say it did** (RISKS
    /// B105). `CTFWeaponBase::GetWorldModel` asks a valid item's `model_world` before its `model_player`
    /// (tf_weaponbase.cpp:686-687); `WeaponWorldModelConformanceTests` pins that rule on `WeaponPropModels.Resolve`, which
    /// `Build` runs. Were `Build` to stop handing it the question, every component test would stay green and a held Hot
    /// Hand would draw the first-person glove, `c_slapping_glove.mdl`. The wire is the pyro's arms, which an
    /// attach-to-hands weapon's `m_nModelIndex` holds (econ_entity.cpp:398-402).
    /// </remarks>
    [Test]
    public void Build_AHeldWeaponWhoseItemNamesAModelWorld_DrawsTheModelWorld()
    {
        MomentScene scene = Scene();

        scene.Weapons = new WeaponModels(_ => System.Text.Encoding.UTF8.GetBytes(GloveSchema), new RecordingLogger());

        SceneProp glove = new(
            EntityIndex: 41,
            ModelPath: "models/weapons/c_models/c_pyro_arms.mdl",
            Kind: SceneModelKind.Studio,
            Pose: default,
            AttachedTo: 3,
            OwnedBy: 3,
            WeaponState: EntityState.WeaponActive,
            BoneMerged: true,
            ItemDefinitionIndex: 1181,
            ClassName: "CTFSlap");

        scene.Build([Soldier(entity: 3) with { PlayerClass = 7 }], [glove], Info());

        scene.Drawn.Single(prop => prop.EntityIndex == 41).ModelPath
            .ShouldBe("models/weapons/c_models/c_slapping_glove/w_slapping_glove.mdl");
    }

    /// <summary>The Hot Hand's two models, as `items_game.txt` names them.</summary>
    private const string GloveSchema = """
        "items_game"
        {
            "items"
            {
                "1181"
                {
                    "name"              "The Hot Hand"
                    "item_class"        "tf_weapon_slap"
                    "attach_to_hands"   "1"
                    "model_player"      "models/weapons/c_models/c_slapping_glove/c_slapping_glove.mdl"
                    "model_world"       "models/weapons/c_models/c_slapping_glove/w_slapping_glove.mdl"
                }
            }
        }
        """;

    /// <remarks>
    /// **The eyes ask who is alive for every player of every looker** (B725 review), so the answer is one delegate made once
    /// over a lookup filled per moment: the same delegate after a second build, answering that build's players — 3 alive,
    /// 4 dead (`LifeState` 2), anything else not a player — and a hundred questions allocate nothing. The `FirstOrDefault`
    /// closure it replaced was a new delegate every build and an allocation every question.
    /// </remarks>
    [Test]
    public void Build_TwoMoments_KeepsOneAllocationFreePlayerAliveOverTheLatestPlayers()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
        };

        scene.Build([Soldier(entity: 3)], [], Info());
        Func<int, bool?> first = models.PlayerAlive.ShouldNotBeNull();

        scene.Build([Soldier(entity: 3), Soldier(entity: 4) with { LifeState = 2 }], [], Info());
        Func<int, bool?> second = models.PlayerAlive.ShouldNotBeNull();

        second.ShouldBeSameAs(first);
        second(3).ShouldBe(true);
        second(4).ShouldBe(false);
        second(9).ShouldBeNull();

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int question = 0; question < 100; question++)
        {
            _ = second(question % 5);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0L);
    }

    /// <remarks>
    /// **The recorder's view reaches the eyes** (B725): `UpdateLookAt` reads the local player's local angles, which are the
    /// view (`engine->GetViewAngles`, `c_baseplayer.cpp:883`: the recorded `viewAngles`, not `pl.v_angle`), and another
    /// player's `EyePosition()` of it adds `m_vecViewOffset`. Recorder 3 among 3 and 4, with its view angles apart from its
    /// eye angles; without a view, its networked eye angles stand in; then a SourceTV build (no recorder) clears it, so a
    /// demo change does not keep the last recorder's view.
    /// </remarks>
    [Test]
    public void Build_APovMoment_HandsTheRecordersViewToTheEyesAndSourceTvHandsNone()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger())
        {
            Upload = new Uploads(),
            Appearance = new Appearance(),
        };

        ScenePlayer recorder = Soldier(entity: 3) with { EyePitch = 12f, EyeYaw = -90f, ViewOffsetZ = 45f };

        scene.Build(
            [recorder with { ViewAngles = (7f, 100f) }, Soldier(entity: 4) with { EyePitch = 5f, EyeYaw = 30f }],
            [],
            Info() with { Recorder = 3 });

        models.LocalPlayerView.ShouldBe((3, 7f, 100f, 45f));
        models.DormantPlayers.ShouldBeNull("none were handed over");

        SceneDormantPlayer[] away = [new(9, 1f, 2f, 3f, true)];
        scene.Build([Soldier(entity: 3)], [], Info() with { DormantPlayers = away });

        models.DormantPlayers.ShouldBeSameAs(away, "the dormant players reach the eyes");

        scene.Build([recorder], [], Info() with { Recorder = 3 });

        models.LocalPlayerView.ShouldBe((3, 12f, -90f, 45f), "with no view, the networked eye angles");

        scene.Build([Soldier(entity: 3)], [], Info());

        models.LocalPlayerView.ShouldBeNull();
    }

    [Test]
    public void Build_WithNoPlayers_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => Scene().Build(null!, [], Info()));
    }

    [Test]
    public void Build_WithNoProps_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => Scene().Build([], null!, Info()));
    }

    /// <summary>A scene with an empty model set and somewhere to report.</summary>
    private static MomentScene Scene(IModelUpload? upload = null) =>
        new(new EntityModelSet(), new ViewmodelScene(), new RecordingLogger())
        {
            Upload = upload ?? new Uploads(),
            Appearance = new Appearance(),
        };

    /// <summary>The ordinary third-person moment, which every case varies from.</summary>
    private static MomentInfo Info() =>
        new(
            Tick: 1d,
            CurrentTick: 1,
            FirstPerson: false,
            Followed: null,
            EyeCamera: null,
            IntervalPerTick: 0.015f,
            ViewmodelFieldOfView: 54f);

    /// <summary>A camera at the origin, for the first-person cases.</summary>
    private static FreeCamera Eye() =>
        new() { Origin = (0f, 0f, 64f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    private static ScenePlayer Soldier(int entity) =>
        new(
            EntityIndex: entity,
            X: entity * 100f,
            Y: 20f,
            Z: 30f,
            Team: SceneTeams.Red,
            Health: 200,
            PlayerClass: SoldierClass);

    private const int SoldierClass = 3;

    /// <summary>`TF_CLASS_SNIPER`.</summary>
    private const int SniperClass = 2;

    /// <summary>Geometry for any path, so a prop actually packs to something.</summary>
    /// <remarks>
    /// Needed by the upload cases: with no geometry the set never grows, so "did not upload" and
    /// "had nothing to upload" are the same observation.
    /// </remarks>
    private static PropModels.ModelFrames? OneTriangle(string path) =>
        ModelFramesFixture.OneTriangle(path);

    private static SceneProp Prop(string model, int entity = 1) =>
        new(entity, model, ScenePropTrack.Classify(model), new ScenePose(), null);

    /// <summary>Records uploads rather than making one, which needs no device.</summary>
    private sealed class Uploads : IModelUpload
    {
        public int Count { get; private set; }

        /// <summary>What a real device answers from its packed set (B219).</summary>
        /// <remarks>
        /// **Settable, because discarding the geometry is the condition worth testing.** A real
        /// device answers false after `ClearWorld`; this lets a test say the same thing without one.
        /// </remarks>
        public bool HasModels { get; set; }

        public void UploadModels(EntityModelSet models)
        {
            Count++;
            HasModels = true;
        }
    }

    /// <summary>A stand-in for the installed game, so this needs no TF2 and no window.</summary>
    private sealed class Appearance : IPlayerAppearance
    {
        /// <summary>Whether the weapon scripts have been read, which is a separate step.</summary>
        /// <remarks>
        /// **The two halves arrive at different times, and that is the whole point of the flag.**
        /// Class models are read when the archives open; weapon roles need the demo as well, so
        /// they are read lazily on the first rebuild. A viewer that skipped the second still draws
        /// every player — it just draws them with the wrong weapon animation.
        /// </remarks>
        public bool RolesKnown { get; init; } = true;

        public string? ModelOf(int playerClass) =>
            playerClass switch
            {
                SoldierClass => "models/player/soldier.mdl",
                SniperClass => "models/player/sniper.mdl",
                _ => null,
            };

        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) =>
            RolesKnown && weaponClass is not null ? "PRIMARY" : null;


        public string? Hands(int playerClass) =>
            playerClass == SoldierClass ? "models/weapons/c_models/c_soldier_arms.mdl" : null;

        /// <inheritdoc/>
        /// <remarks>Null: these tests assert what is drawn, and no scene entity is built here (B351).</remarks>
        public SceneTaunt? TauntForScene(string scene) => null;

        // These tests are about which props a moment produces, not about what the props wear.
        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
    }
}
