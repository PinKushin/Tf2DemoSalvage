using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Turning the timeline's players into props the draw loop can pose.
/// </summary>
/// <remarks>
/// **This adapter exists because OUR timeline splits players from props, not because the engine
/// does.** In Valve a player is already a `C_BaseAnimating` in the renderables list
/// (`clientleafsystem.h:48`) and needs no conversion; `DemoTimeline.PlayerTracks` is separate from
/// `Props` because a player's model is never networked — it is resolved from the installed game by
/// `CTFPlayerClassShared::GetModelName`.
///
/// So the conversion is ours, which is exactly why it needs tests of its own: nothing in the SDK
/// constrains it, and every mistake here draws a player somewhere plausible.
///
/// Lived in `MainForm.ShowMoment` until 2026-08-25, where it could not be tested without a window
/// (B188, B184).
/// </remarks>
public sealed class PlayerPropsTests
{
    [Test]
    public void Add_APlayingDrawnPlayer_BecomesAPropWithTheirClassModel()
    {
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier()], drawn, new Appearance(), NoParts);

        drawn.Count.ShouldBe(1);
        drawn[0].ModelPath.ShouldBe("models/player/soldier.mdl");
        drawn[0].EntityIndex.ShouldBe(3);
        drawn[0].Kind.ShouldBe(SceneModelKind.Studio);
    }

    /// <summary>
    /// A player the host posed this frame (D283 step 6, group A players, step 4) is drawn as `C_TFPlayer` left him after
    /// `UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`): his sequence, cycle, pose parameters, the anim state's
    /// overlays and `m_angRender[YAW]`, with nothing for the frame to derive again, so no speed, no gestures and no client
    /// animation of its own. A host pose of another model is not his and is not taken: its sequences number another file.
    /// </summary>
    [TestCase("models/player/soldier.mdl", true)]
    [TestCase("models/player/medic.mdl", false)]
    public void Add_APlayerTheHostPosed_IsDrawnAsTheHostPosedHimOnHisOwnModel(string hostModel, bool taken)
    {
        List<SceneProp> drawn = [];
        List<SceneProp> timeline = [];
        SceneAnimationLayer layer = new(1, 9, 0.5f, 1f, PrevCycle: 0.25f);
        HostPlayerPose host = new(hostModel, 7, 0.25f, [0.5f, 0.75f], [layer], (10f, 123f, 30f));
        ScenePlayer moving = Soldier() with
        {
            Speed = 200f,
            Yaw = 45f,
            Gestures = [new SceneGesture(GestureSlot.AttackAndReload, "ACT_MP_ATTACK_STAND_PRIMARY", null, true, 0)],
        };

        PlayerProps.Add([moving with { HostPose = host }], drawn, new Appearance(), NoParts);
        PlayerProps.Add([moving], timeline, new Appearance(), NoParts);

        SceneProp prop = drawn.ShouldHaveSingleItem();
        SceneProp own = timeline.ShouldHaveSingleItem();
        (prop.Pose.Sequence, prop.Pose.Cycle, string.Join(' ', prop.Pose.PoseParameters), string.Join(' ', prop.Pose.Layers),
                (prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll), prop.Pose.Speed, prop.Pose.Gestures?.Count ?? 0, prop.ClientSideAnimated)
            .ShouldBe(
                taken
                    ? (7, 0.25f, "0.5 0.75", layer.ToString(), (10f, 123f, 30f), null, 0, false)
                    : (own.Pose.Sequence, own.Pose.Cycle, string.Join(' ', own.Pose.PoseParameters),
                        string.Join(' ', own.Pose.Layers), (own.Pose.Pitch, 45f, own.Pose.Roll), 200f, 1, own.ClientSideAnimated));
    }

    /// <remarks>
    /// **A custom model is drawn in place of the class's** (B763): `ValidateModelIndex`'s last branch takes
    /// `pClass->GetModelName()` (`c_tf_player.cpp:9015-9021`), which returns `m_iszCustomModel` when set
    /// (`tf_playerclass_shared.cpp:136`). The second branch comes first: a spy disguised to an enemy is drawn as the
    /// disguise's class whatever he carries (`:8999-9003`). A friendly spy is past that branch and keeps the custom model.
    /// </remarks>
    [TestCase(false, false, "models/bots/soldier/bot_soldier.mdl", TestName = "ModelFor_APlayerWithACustomModel_IsDrawnWithIt")]
    [TestCase(true, true, "models/player/medic.mdl", TestName = "ModelFor_ASpyDisguisedToAnEnemy_IsTheDisguisesClassWhateverHeCarries")]
    [TestCase(true, false, "models/bots/soldier/bot_soldier.mdl", TestName = "ModelFor_ASpyDisguisedToATeammate_KeepsHisCustomModel")]
    public void ModelFor_ACustomModel_IsDrawnUnlessTheDisguiseBranchComesFirst(bool disguised, bool enemy, string expected)
    {
        ScenePlayer player = Soldier() with { CustomModel = "models/bots/soldier/bot_soldier.mdl" };

        if (disguised)
        {
            player = player with
            {
                PlayerClass = SpyClass,
                Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0),
                DisguiseClass = MedicClass,
                DisguiseTeam = SceneTeams.Blu,
                IsEnemy = enemy,
            };
        }

        PlayerProps.ModelFor(player, new Appearance()).ShouldBe(expected);
    }

    /// <remarks>
    /// **A ghost is drawn as the ghost, by team, ahead of any custom model** (B767): `ValidateModelIndex`'s third branch,
    /// after the disguise's (`c_tf_player.cpp:9004-9014`): `ghost_no_hat.mdl` for BLU and `ghost_no_hat_red.mdl`
    /// otherwise. Its head is drawn at 1.5 whatever `m_flHeadScale` says (`:8815`). Out of ghost mode is the control.
    /// </remarks>
    [TestCase(SceneTeams.Blu, true, "models/props_halloween/ghost_no_hat.mdl", 1.5f, TestName = "Add_ABluGhost_IsTheGhostWithItsHeadAtOneAndAHalf")]
    [TestCase(SceneTeams.Red, true, "models/props_halloween/ghost_no_hat_red.mdl", 1.5f, TestName = "Add_ARedGhost_IsTheRedGhost")]
    [TestCase(SceneTeams.Red, false, "models/bots/soldier/bot_soldier.mdl", 2f, TestName = "Add_APlayerOutOfGhostMode_IsHisOwnModelAndHead")]
    public void Add_AGhost_IsTheGhostModelWithABigHead(int team, bool ghost, string model, float headScale)
    {
        List<SceneProp> drawn = [];
        ScenePlayer player = Soldier() with
        {
            Team = team,
            CustomModel = "models/bots/soldier/bot_soldier.mdl",
            HeadScale = 2f,
            // `TF_COND_HALLOWEEN_GHOST_MODE` is 77: bit 13 of `m_nPlayerCondEx2`, the third variable.
            Conditions = ghost ? new PlayerConditions(0, 0, 1 << (PlayerConditions.HalloweenGhostMode - 64), 0, 0) : default,
        };

        PlayerProps.Add([player], drawn, new Appearance(), NoParts);

        (drawn.ShouldHaveSingleItem().ModelPath, drawn[0].Pose.HeadScale).ShouldBe((model, headScale));
    }

    /// <remarks>
    /// **A crouching dispenser-disguised enemy is drawn as the dispenser** (B767's first branch, unbuilt until B768
    /// measured it): `ValidateModelIndex` takes `models/buildables/dispenser_light.mdl` when
    /// `InCond( TF_COND_DISGUISED_AS_DISPENSER ) &amp;&amp; IsEnemyPlayer() &amp;&amp; ( GetFlags() &amp; FL_DUCKING ) &amp;&amp;
    /// GetGroundEntity() != NULL` (`c_tf_player.cpp:8990-8998`), and `GetSkin` shows the team opposite his own
    /// (`:7798-7801`), RED for this BLU spy. A remote player holds the baseline's worldspawn, so it fires. Each control
    /// removes one input and leaves his disguise — the ENGINEER, which `GetDisguiseClass` answers under the condition
    /// whatever `m_nDisguiseClass` holds (`tf_player_shared.h:373`); Core reads the getter, so the player carries it.
    /// **His yaw is untouched**: the branch's `SetAbsAngles( vec3_angle )` is not what draws him —
    /// `C_TFPlayer::GetRenderAngles` is the animation state's (`:4160-4170`).
    /// </remarks>
    [TestCase(0, true, true, "models/buildables/dispenser_light.mdl", 90f, TestName = "Add_ACrouchingDispenserDisguisedEnemyOnTheGround_IsTheDispenser")]
    [TestCase(null, true, true, "models/player/engineer.mdl", 90f, TestName = "Add_ADispenserDisguisedEnemyHoldingNoGround_IsAnEngineer")]
    [TestCase(0, false, true, "models/player/engineer.mdl", 90f, TestName = "Add_AStandingDispenserDisguisedEnemy_IsAnEngineer")]
    [TestCase(0, true, false, "models/player/spy.mdl", 90f, TestName = "Add_ACrouchingDispenserDisguisedTeammate_IsHimself")]
    public void Add_ADispenserDisguise_IsTheDispenserOnlyCrouchedOnTheGroundToAnEnemy(
        int? groundEntity, bool crouched, bool enemy, string model, float yaw)
    {
        List<SceneProp> drawn = [];
        ScenePlayer spy = DisguisedSpy() with
        {
            IsEnemy = enemy,
            DisguiseClass = EngineerClass,
            Conditions = new PlayerConditions(
                1 << PlayerConditions.Disguised, 1 << (PlayerConditions.DisguisedAsDispenser - 32), 0, 0, 0),
            Flags = PlayerActivityState.OnGround | (crouched ? PlayerActivityState.Ducking : 0),
            GroundEntity = groundEntity,
            Yaw = 90f,
        };

        PlayerProps.Add([spy], drawn, new Appearance(), NoParts);

        (drawn.ShouldHaveSingleItem().ModelPath, drawn[0].Pose.Yaw).ShouldBe((model, yaw));
    }

    /// <remarks>
    /// **The dispenser is `ValidateModelIndex`'s FIRST branch** (`c_tf_player.cpp:8990`), ahead of ghost mode
    /// (`:9004`) and `GetModelName`'s custom model (`:9015`), so a crouched dispenser on the ground keeps it with either.
    /// </remarks>
    [TestCase(true, false, TestName = "ModelFor_ADispenserInGhostMode_IsTheDispenser")]
    [TestCase(false, true, TestName = "ModelFor_ADispenserWithACustomModel_IsTheDispenser")]
    public void ModelFor_ADispenserWithALaterBranchsInput_IsTheDispenser(bool ghost, bool custom)
    {
        ScenePlayer spy = DisguisedSpy() with
        {
            IsEnemy = true,
            DisguiseClass = EngineerClass,
            Conditions = new PlayerConditions(
                0,
                1 << (PlayerConditions.DisguisedAsDispenser - 32),
                ghost ? 1 << (PlayerConditions.HalloweenGhostMode - 64) : 0,
                0,
                0),
            Flags = PlayerActivityState.OnGround | PlayerActivityState.Ducking,
            GroundEntity = 0,
            CustomModel = custom ? "models/bots/spy/bot_spy.mdl" : null,
        };

        PlayerProps.ModelFor(spy, new Appearance()).ShouldBe(Disguise.DispenserModel);
    }

    /// <remarks>
    /// **With no class model there is no player to draw, custom model or not**, as a demo opened without an install has
    /// it (D224): the demoman's class is one the stand-in install cannot name. The same player with a class it can is the
    /// control.
    /// </remarks>
    [TestCase(SoldierClass, "models/bots/soldier/bot_soldier.mdl", TestName = "ModelFor_ARobotWhoseClassTheInstallNames_IsDrawn")]
    [TestCase(DemomanClass, null, TestName = "ModelFor_ARobotWhoseClassTheInstallCannotName_IsNot")]
    public void ModelFor_ARobot_IsDrawnOnlyWhereItsClassModelCouldBe(int playerClass, string? expected)
    {
        ScenePlayer robot = Soldier() with { PlayerClass = playerClass, CustomModel = "models/bots/soldier/bot_soldier.mdl" };

        PlayerProps.ModelFor(robot, new Appearance()).ShouldBe(expected);
    }

    [Test]
    public void Add_ATauntGesture_CarriesTheSequenceTheSceneNames()
    {
        // **The wire names a compiled scene, and only the installed game holds the sequence inside
        // it** (B351). The timeline can go no further than the filename, so this adapter is where a
        // taunt becomes something a model can look up.
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Taunting("scenes/player/soldier/low/taunt_laugh.vcd")],
            drawn,
            new Appearance { Taunt = OneShot },
            NoParts);

        SceneGesture taunt = drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldHaveSingleItem();

        taunt.Slot.ShouldBe(GestureSlot.Vcd);
        taunt.Taunt.ShouldNotBeNull().Gestures.ShouldHaveSingleItem().Sequence.ShouldBe("taunt_laugh");

        // The scene's name survives, because it is what the recording said and the resolution is a
        // reading of it rather than a replacement.
        taunt.SceneName.ShouldBe("scenes/player/soldier/low/taunt_laugh.vcd");
    }

    [Test]
    public void Add_AStoppedLoopingTaunt_DropsIt()
    {
        // **A high-five pose ends the moment it is released**, because
        // `C_TFPlayer::StopGestureSceneEvent` resets the VCD slot for a scene containing a `LOOP`
        // (`c_tf_player.cpp:9505`).
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Taunting("scenes/player/scout/low/taunt_hi5_start.vcd", stoppedSeconds: 4d)],
            drawn,
            new Appearance { Taunt = Looping },
            NoParts);

        drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldBeNull();
    }

    [Test]
    public void Add_AStoppedOneShotTaunt_KeepsIt()
    {
        // **The other half of the same rule, and the reason it exists at all.** The engine's own
        // comment: *"The ResetGestureSlot call will prevent people from doing running taunts (which
        // they like to do), so let's only reset the gesture slot if the scene contains a loop."* Same
        // input, no loop in the scene, opposite answer — which is what makes the test above a
        // statement about the loop rather than about the stop.
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Taunting("scenes/player/soldier/low/taunt_laugh.vcd", stoppedSeconds: 4d)],
            drawn,
            new Appearance { Taunt = OneShot },
            NoParts);

        drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldNotBeNull().ShouldHaveSingleItem();
    }

    /// <summary>A scene staging one gesture and never folding its clock back.</summary>
    private static SceneTaunt OneShot =>
        new([new SceneTauntGesture(0f, "taunt_laugh")], LoopsFrom: -1f, LoopsAt: -1f);

    /// <summary>A scene that stages a gesture and then loops over it, as a held pose does.</summary>
    private static SceneTaunt Looping =>
        new([new SceneTauntGesture(0f, "taunt_highFiveStart")], LoopsFrom: 0.5f, LoopsAt: 2.5f);

    [Test]
    public void Add_ATauntWhoseSceneNamesNoSequence_DropsIt()
    {
        // **The engine abandons it rather than substituting** — `if ( info->m_nSequence < 0 ) return
        // false;` (`c_tf_player.cpp:9457`). Keeping it would leave a gesture nothing can resolve
        // sitting in the VCD slot, holding it against the next taunt.
        //
        // This is also every taunt on a machine with no TF2: the sequence genuinely cannot be named.
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Taunting("scenes/Player/Heavy/low/SandwichTaunt01.vcd")],
            drawn,
            new Appearance(),
            NoParts);

        drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldBeNull();
    }

    [Test]
    public void Add_ASceneStagingNoGesture_DropsIt()
    {
        // **An EMPTY plan is not the same as no plan**, and both drop the gesture. A voice line is
        // all `SPEAK` and flex — measured, the Heavy's `SandwichTaunt01.vcd` has event types
        // `[5, 2]` — so the archive answers, and what it answers is "this scene animates nothing".
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Taunting("scenes/Player/Heavy/low/SandwichTaunt01.vcd")],
            drawn,
            new Appearance { Taunt = new SceneTaunt([], LoopsFrom: -1f, LoopsAt: -1f) },
            NoParts);

        drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldBeNull();
    }

    [Test]
    public void Add_AnOrdinaryGestureBesideATaunt_KeepsBoth()
    {
        // **The copy this makes must not lose what came before the taunt.** A reload and a taunt can
        // hold different slots at once, and a rewrite that starts its list at the scene-carrying
        // gesture would silently drop every gesture ahead of it.
        List<SceneProp> drawn = [];

        SceneGesture reload = new(
            GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, 0d);

        SceneGesture taunt = new(
            GestureSlot.Vcd, null, null, AutoKill: true, 0d,
            SceneName: "scenes/player/soldier/low/taunt_laugh.vcd");

        PlayerProps.Add(
            [Soldier() with { Gestures = [reload, taunt] }],
            drawn,
            new Appearance { Taunt = OneShot },
            NoParts);

        IReadOnlyList<SceneGesture> kept =
            drawn.ShouldHaveSingleItem().Pose.Gestures.ShouldNotBeNull();

        kept.Count.ShouldBe(2);
        kept[0].ActivityName.ShouldBe("ACT_MP_RELOAD_STAND");
        kept[1].Taunt.ShouldNotBeNull().Gestures.ShouldHaveSingleItem().Sequence
            .ShouldBe("taunt_laugh");
    }

    /// <summary>A soldier playing one taunt scene and nothing else.</summary>
    private static ScenePlayer Taunting(string scene, double? stoppedSeconds = null) =>
        Soldier() with
        {
            Gestures =
            [
                new SceneGesture(
                    GestureSlot.Vcd,
                    null,
                    null,
                    AutoKill: true,
                    0d,
                    SceneName: scene,
                    StoppedSeconds: stoppedSeconds),
            ],
        };

    [Test]
    public void Add_APlayerOnNoTeam_AddsNothing()
    {
        // **The control that keeps the spectators out.** A SourceTV camera and every spectator is a
        // CTFPlayer entity with a real position that follows the action, so drawing everything puts
        // convincing players where nobody is standing.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { Team = null }], drawn, new Appearance(), NoParts);

        drawn.ShouldBeEmpty();
    }

    [Test]
    public void Add_APlayerNotBeingDrawn_AddsNothing()
    {
        // A dead player keeps a team and a position — the position of whoever they are spectating —
        // so `Drawn` is what separates a corpse from a body, and without it several dead players
        // stack inside the living one they are watching.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { Drawn = false }], drawn, new Appearance(), NoParts);

        drawn.ShouldBeEmpty();
    }

    [Test]
    public void Add_APlayerWhoseClassIsUnknown_AddsNothing()
    {
        // Their model is chosen by class and nothing else can answer it. A prop with no model draws
        // as a missing asset, which reads as a loading fault rather than as a player we cannot name.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { PlayerClass = null }], drawn, new Appearance(), NoParts);

        drawn.ShouldBeEmpty();
    }

    [Test]
    public void Add_ARedAndABluPlayer_TakeSkinsZeroAndOne()
    {
        // **The game's own convention**, `m_nSkin = ( team == TF_TEAM_RED ) ? 0 : 1`
        // (`c_tf_player.cpp:712-719`). Both in one test because a single team cannot distinguish
        // "computed from team" from "always zero".
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Soldier(), Soldier() with { EntityIndex = 4, Team = SceneTeams.Blu }],
            drawn,
            new Appearance(), NoParts);

        drawn.Select(prop => prop.Pose.Skin).ShouldBe([0, 1]);
    }

    [Test]
    public void Add_APlayerLookingUp_StandsUpright()
    {
        // **Yaw only.** The server feeds pitch to the animation state to aim the torso, not to tip
        // the body (`tf_player.cpp:2689`). Rolling a player by their view lays them on their side
        // every time they look up, and the eye pitch still has to arrive for `body_pitch`.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { Yaw = 90f, EyePitch = -45f }], drawn, new Appearance(), NoParts);

        drawn[0].Pose.Pitch.ShouldBe(0f);
        drawn[0].Pose.Roll.ShouldBe(0f);
        drawn[0].Pose.Yaw.ShouldBe(90f);
        drawn[0].Pose.EyePitch.ShouldBe(-45f);
    }

    /// <remarks>
    /// **A custom model is drawn at its offset and its anim state's angles** (B765): `GetRenderOrigin` adds
    /// `m_vecCustomModelOffset` whenever he has a custom model (`c_tf_player.cpp:10697-10703`), and `m_angRender` carries a
    /// set rotation's pitch and roll. No custom model is the control: the same offset is not added.
    /// </remarks>
    [TestCase("models/bots/soldier/bot_soldier.mdl", 11f, 18f, 60f, TestName = "Add_ARobotWithAnOffset_IsDrawnAtIt")]
    [TestCase(null, 10f, 20f, 30f, TestName = "Add_AnOffsetWithNoCustomModel_IsNotAdded")]
    public void Add_ACustomModelsOffset_MovesTheBody(string? custom, float x, float y, float z)
    {
        List<SceneProp> drawn = [];

        PlayerProps.Add(
            [Soldier() with
            {
                X = 10f, Y = 20f, Z = 30f, CustomModel = custom, CustomModelOffset = (1f, -2f, 30f),
                RenderPitch = 7f, RenderRoll = -9f,
            }],
            drawn, new Appearance(), NoParts);

        ScenePose pose = drawn.ShouldHaveSingleItem().Pose;
        (pose.X, pose.Y, pose.Z, pose.Pitch, pose.Roll).ShouldBe((x, y, z, 7f, -9f));
    }

    [Test]
    public void Add_APlayerHoldingAWeapon_CarriesItsSuffix()
    {
        // Resolved where the player is known and used a pass later where the model is, so it has to
        // survive the conversion rather than being looked up again.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { WeaponClass = "tf_weapon_rocketlauncher" }], drawn, new Appearance(), NoParts);

        drawn[0].Pose.Slot.ShouldBe("PRIMARY");
    }

    [Test]
    public void Add_APlayerHoldingAnItem_AsksForTheRoleWithThatItem()
    {
        // **The hop B105's residual was missing**: `GetActivityWeaponRole` lets the item's `anim_slot` replace the
        // script (tf_weaponbase.cpp:4189-4197), and the item is `m_iItemDefinitionIndex` on the weapon the timeline
        // already carries — so the pose's role is only right if the player's item reaches the question. The test above,
        // a weapon with no item, is the control: it keeps the script's answer.
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { WeaponClass = "CTFShovel", WeaponItem = FryingPan }], drawn, new Appearance(), NoParts);

        drawn[0].Pose.Slot.ShouldBe("MELEEALLCLASS");
    }

    /// <remarks>
    /// **A gesture is translated with the holder it started under, not the pose's** (B619): here the pose holds the
    /// rocket launcher and the gesture began under the Frying Pan, whose `anim_slot` the pose test above resolves.
    /// </remarks>
    [Test]
    public void Add_AGestureStartedUnderAnotherWeapon_CarriesThatWeaponsTranslation()
    {
        List<SceneProp> drawn = [];
        SceneGesture reload = new(
            GestureSlot.AttackAndReload,
            "ACT_MP_RELOAD_STAND",
            null,
            AutoKill: true,
            1d,
            Holder: new GestureHolder("CTFShovel", FryingPan, PlayerActivityOverride.None, false, SoldierClass, SceneTeams.Red));

        PlayerProps.Add(
            [Soldier() with { WeaponClass = "tf_weapon_rocketlauncher", Gestures = [reload] }], drawn, new Appearance(), NoParts);

        drawn[0].Pose.Slot.ShouldBe("PRIMARY", "the control: the pose translates with the weapon held now");
        drawn[0].Pose.Gestures.ShouldNotBeNull().ShouldHaveSingleItem().Translation.ShouldNotBeNull().Slot
            .ShouldBe("MELEEALLCLASS");
    }

    /// <summary>
    /// **His hull, ducked or not** (B69): a fast-cull item's origin is the wearer's `WorldSpaceCenter`
    /// (`c_baseanimating.cpp:5989-5993`), and `C_BasePlayer::PostThink` sets the box from `FL_DUCKING`
    /// (`c_baseplayer.cpp:2084-2092`).
    /// </summary>
    [TestCase(0, 82f, TestName = "Add_AStandingPlayer_CarriesTheStandingHull")]
    [TestCase(PlayerHull.DuckingFlag, 62f, TestName = "Add_ADuckedPlayer_CarriesTheDuckedHull")]
    public void Add_APlayer_CarriesHisHull(int flags, float height)
    {
        List<SceneProp> drawn = [];

        PlayerProps.Add([Soldier() with { Flags = flags }], drawn, new Appearance(), NoParts);

        drawn.ShouldHaveSingleItem().Collision.ShouldNotBeNull().Maxs.Z.ShouldBe(height);
    }

    /// <remarks>
    /// **The clock reaches `GetSkin`** (B776): `TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED` (51) shows the übered skin only
    /// while `gpGlobals->curtime &lt; GetLastDamageTimeMvMOnly() + 2.0f` (c_tf_player.cpp:7828-7829), so the time handed
    /// to <see cref="PlayerProps.Add"/> is the one the skin is judged at.
    /// </remarks>
    [TestCase(11f, 2, TestName = "Add_AHiddenUnlessDamagedPlayerJustDamaged_IsDrawnInTheUberedSkin")]
    [TestCase(13f, 0, TestName = "Add_AHiddenUnlessDamagedPlayerLongAfterDamage_IsDrawnInHisTeamSkin")]
    public void Add_TheServerTime_DecidesTheHiddenUnlessDamagedSkin(float curTime, int skin)
    {
        List<SceneProp> drawn = [];
        ScenePlayer bot = Soldier() with
        {
            Conditions = new PlayerConditions(0, 1 << (51 - 32), 0, 0, 0),
            LastDamageTimeMvMOnly = 10f,
        };

        PlayerProps.Add([bot], drawn, new Appearance(), NoParts, curTime: curTime);

        drawn.ShouldHaveSingleItem().Pose.Skin.ShouldBe(skin);
    }

    /// <summary>The Frying Pan, whose `anim_slot` is `MELEE_ALLCLASS` in `items_game.txt`.</summary>
    private const int FryingPan = 264;

    private const int SoldierClass = 3;
    private const int MedicClass = 5;
    private const int EngineerClass = 9;

    private static ScenePlayer Soldier() =>
        new(
            EntityIndex: 3,
            X: 10f,
            Y: 20f,
            Z: 30f,
            Team: SceneTeams.Red,
            Health: 200,
            PlayerClass: SoldierClass);

    /// <summary>A stand-in for the installed game, so this needs no TF2 and no window.</summary>
    private sealed class Appearance : IPlayerAppearance
    {
        public string? ModelOf(int playerClass)
        {
            if (playerClass == SoldierClass)
            {
                return "models/player/soldier.mdl";
            }

            if (playerClass == SpyClass)
            {
                return "models/player/spy.mdl";
            }

            if (playerClass == EngineerClass)
            {
                return "models/player/engineer.mdl";
            }

            return playerClass == MedicClass ? "models/player/medic.mdl" : null;
        }

        // The item decides only when there is one, as `iMaybeOverrideAnimSlot >= 0` has it — the pan's slot here.
        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem)
        {
            if (weaponClass is null)
            {
                return null;
            }

            return weaponItem == FryingPan ? "MELEEALLCLASS" : "PRIMARY";
        }

        public string? Hands(int playerClass) =>
            playerClass == SoldierClass ? "models/weapons/c_models/c_soldier_arms.mdl" : null;

        /// <summary>What every scene resolves to, so a taunt needs no installed archive (B351).</summary>
        public SceneTaunt? Taunt { get; init; }

        /// <inheritdoc/>
        public SceneTaunt? TauntForScene(string scene) => Taunt;

        // Nothing, so these tests keep measuring what they were written to measure — the wardrobe
        // half is `PlayerBodygroupWiringTests`, with a stub of its own.
        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
    }

    [Test]
    public void Add_ADisguisedFriendlySpy_AsksForTheMaskBodygroupAndCarriesIt()
    {
        // **The wiring assertion for the mask, and it is the only kind that could have caught the
        // bug.** `Disguise.WearsMask` had its own tests and `GetSkin`'s mask offset had its own
        // tests, and between them the mask still never drew — because nothing set `m_nBody` and the
        // mask mesh is alternative 1 of the `spyMask` part. A rule nobody applies is a rule that
        // does nothing.
        List<SceneProp> drawn = [];
        Recorder asked = new();

        PlayerProps.Add([DisguisedSpy()], drawn, new Appearance(), asked);

        asked.Found.ShouldHaveSingleItem();
        asked.Found[0].Group.ShouldBe("spyMask", "the part is addressed by NAME; its index differs per model");
        asked.WasSet.ShouldHaveSingleItem();
        asked.WasSet[0].Value.ShouldBe(1, "alternative 1 is the mask mesh on models/player/spy.mdl");
        drawn.ShouldHaveSingleItem();
        drawn[0].Pose.Body.ShouldBe(1, "the resolved body number has to reach the prop");
    }

    [Test]
    public void Add_AnUndisguisedSpy_AsksForNoBodygroupAndDrawsAtBodyZero()
    {
        // **The control, and it is the branch that takes the mask OFF.** Without it a rule that
        // always asked would pass the test above while leaving every spy in a mask for the rest of
        // the round — and `Body` would be right for the wrong reason.
        List<SceneProp> drawn = [];
        Recorder asked = new();

        PlayerProps.Add(
            [DisguisedSpy() with { Conditions = default }], drawn, new Appearance(), asked);

        asked.Found.ShouldBeEmpty();
        drawn.ShouldHaveSingleItem();
        drawn[0].Pose.Body.ShouldBe(0);
    }

    /// <summary><c>TF_CLASS_SPY</c>.</summary>
    private const int SpyClass = 8;

    /// <summary><c>TF_CLASS_DEMOMAN</c>.</summary>
    private const int DemomanClass = 4;

    /// <summary>A BLU spy disguised as a RED demoman, seen by a teammate.</summary>
    private static ScenePlayer DisguisedSpy() =>
        Soldier() with
        {
            PlayerClass = SpyClass,
            Team = SceneTeams.Blu,
            Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0),
            DisguiseClass = DemomanClass,
            DisguiseTeam = SceneTeams.Red,
            IsEnemy = false,
        };

    /// <summary>A model with no body parts at all, which is what most of these tests want.</summary>
    /// <remarks>
    /// **The body unchanged is the honest answer for a model that has not been loaded**, not a
    /// stand-in: a part's index cannot be resolved without the .mdl, and the production resolver
    /// says the same thing on the first frame a model is seen. Tests that care about the mask
    /// supply their own.
    /// </remarks>
    private static readonly IModelBodygroups NoParts = NoBodygroups.Instance;

    /// <summary>A model whose every part resolves, recording what was asked of it.</summary>
    /// <remarks>
    /// **It records the two calls separately because the engine makes them separately.**
    /// `FindBodygroupByName` answering -1 is what stops a part being set at all, so a recorder that
    /// only saw the set could not tell "asked for a part this model lacks" from "never asked".
    /// </remarks>
    private sealed class Recorder : IModelBodygroups
    {
        public List<(string Model, string Group)> Found { get; } = [];

        public List<(string Model, int Group, int Value)> WasSet { get; } = [];

        public int FindBodygroup(string modelPath, string group)
        {
            Found.Add((modelPath, group));
            return 0;
        }

        public int SetBodygroup(string modelPath, int group, int value, int body)
        {
            WasSet.Add((modelPath, group, value));
            return 1;
        }
    }
}
