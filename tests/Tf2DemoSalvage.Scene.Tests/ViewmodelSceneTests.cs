using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What the first-person view contains at a tick.
/// </summary>
/// <remarks>
/// **These tests exist because <c>AddViewmodel</c> had none and could not have any** (B188). It was
/// 319 lines inside a 7,263-line form, reachable only by constructing a <c>MainForm</c> — which
/// needs the STA, a Direct3D device and the desktop lock — so the whole first-person path was
/// verifiable only by launching the viewer and looking.
///
/// That is why <c>viewmodel pass skipped</c> has been in every log without anybody able to assert on
/// it, and it is why three open bugs against this path (B170, B186, B187) have no regression tests
/// between them.
///
/// **The subject moved to Scene so its tests could be plain <c>net10.0</c>** — B184's half of the
/// same job. They run on the Linux measurement boxes and under Stryker, neither of which the
/// viewer's suite can do.
/// </remarks>
public sealed class ViewmodelSceneTests
{
    private const int Player = 3;

    [Test]
    public void Build_ABluPlayersViewmodel_DrawsInTheBlueSkinFamily()
    {
        // **The owner, watching his own demos:** *"the 1st person pov always showing a red player
        // viewmodel"* (B242). `CEconItemView::GetSkin( iTeam, bViewmodel )` takes the owner's team;
        // nothing here was passing one, so every viewmodel drew family 0 — and family 0 is RED on
        // every two-family `c_` model. Measured on the shipped files:
        //
        //   c_medigun.mdl     skin0 'c_medigun'       skin1 'c_medigun_blue'
        //   c_medic_arms.mdl  skin0 'medic_red'       skin1 'medic_blue'
        //
        // The player's own BODY has taken its skin from its team since `PlayerProps` was written.
        // The hands in front of the camera never did.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { OwnerEntityIndex = Player } },
            Player,
            At,
            hands: null,
            heldWeapon: null,
            teamOf: _ => SceneTeams.Blu);

        scene.Props.ShouldNotBeEmpty();
        scene.Props[0].Pose.Skin.ShouldBe(1);
    }

    [Test]
    public void Build_ARedPlayersViewmodel_DrawsInTheRedSkinFamily()
    {
        // **The control, and it is the half that was accidentally right.** RED is family 0, which
        // is also what an unset skin gives — so a test with only the BLU case could be satisfied by
        // a rule that always returned 1, and one with only the RED case by changing nothing at all.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { OwnerEntityIndex = Player } },
            Player,
            At,
            hands: null,
            heldWeapon: null,
            teamOf: _ => SceneTeams.Red);

        scene.Props.ShouldNotBeEmpty();
        scene.Props[0].Pose.Skin.ShouldBe(0);
    }

    [Test]
    public void Build_AViewmodelThatNamesNoOwner_DrawsInTheFirstFamily()
    {
        // **An era demo does not always send `m_hOwner`** — `DemoHost._viewmodelsNameOwners`
        // exists for exactly that — so the team cannot be asked for and family 0 is the honest
        // answer. The same rule `PlayerSkin.ForTeam` applies to a player whose team is not yet
        // known, rather than flashing them blue for a tick.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        scene.Props.ShouldNotBeEmpty();
        scene.Props[0].Pose.Skin.ShouldBe(0);
    }

    [Test]
    public void Build_APlayerHoldingNothing_DrawsNothing()
    {
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels(), Player, At, hands: null, heldWeapon: null);

        // **Empty is a state, not a failure.** The caller drops its camera to say "draw none", and
        // the instance list survives paused frames on purpose — so leaving it populated would keep
        // a weapon on screen after first person was turned off.
        scene.Props.ShouldBeEmpty();
    }

    [Test]
    public void Build_AWeaponThatIsItsOwnViewmodel_DrawsOneModel()
    {
        // **The one-model scheme.** CTFWeaponBase::GetViewModel asks the item whether it
        // ShouldAttachToHands(); when it does not, the networked viewmodel IS the weapon and there
        // is no second model. Drawing one anyway is how one weapon becomes two on screen.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: "models/weapons/w_rocketlauncher.mdl");

        scene.Props.Count.ShouldBe(1);
        scene.Props[0].ModelPath.ShouldBe("models/weapons/v_rocketlauncher.mdl");
    }

    [Test]
    public void Build_ArmsAsTheViewmodel_DrawsTheWeaponAsASecondModelParentedToThem()
    {
        // **The two-model scheme**, which modern TF2 uses: the networked viewmodel carries the
        // player's ARMS and the gun is a separate C_ViewmodelAttachmentModel the client creates and
        // parents to them (econ_entity.cpp:1153). It is not networked, so no demo carries it and it
        // has to be rebuilt from the item the player is holding.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/c_models/c_soldier_arms.mdl") },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: "models/weapons/c_models/c_rocketlauncher.mdl");

        scene.Props.Count.ShouldBe(2);
        scene.Props[1].ModelPath.ShouldBe("models/weapons/c_models/c_rocketlauncher.mdl");

        // Parented to the arms, not standing on its own: the attachment is created with
        // SetLocalOrigin( vec3_origin ) and bone-merged, so its bones take the arms' outright.
        scene.Props[1].AttachedTo.ShouldBe(ViewmodelScene.ArmsEntityIndex);
    }

    /// <summary>
    /// **The attachment fast-culls and the arms carry the viewmodel's box** (B69): `C_ViewmodelAttachmentModel` adds
    /// `EF_BONEMERGE_FASTCULL` (`econ_entity.cpp:848-849`), so its aim-ent origin is the arms' `WorldSpaceCenter`, whose box
    /// is `CBaseViewModel::Spawn`'s centred (-8,-4,-2)..(8,4,2) under `SOLID_NONE` (`baseviewmodel_shared.cpp:84-87`).
    /// </summary>
    [Test]
    public void Build_ArmsAsTheViewmodel_FastCullsTheWeaponOntoTheArmsBox()
    {
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/c_models/c_soldier_arms.mdl") },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: "models/weapons/c_models/c_rocketlauncher.mdl");

        scene.Props[1].BoneMergeFastCull.ShouldBeTrue();

        SceneCollision box = scene.Props[0].Collision.ShouldNotBeNull();
        (box.SolidType, box.Mins, box.Maxs).ShouldBe((0, (-8f, -4f, -2f), (8f, 4f, 2f)));
    }

    [Test]
    public void Build_ArmsWithNoWeaponToHold_DrawsOnlyTheArms()
    {
        // The control for the scheme above: it is the PAIR of conditions that adds a model, and a
        // version keying on either alone would draw an empty attachment or none at all.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/c_models/c_soldier_arms.mdl") },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: null);

        scene.Props.Count.ShouldBe(1);
    }

    [Test]
    public void AttachesToHands_PathsDifferingOnlyBySeparator_AreTheSameModel()
    {
        // **The comparison decides which of two exclusive schemes applies, so getting it wrong does
        // not throw — it draws the wrong number of models.** One name comes off the wire and one
        // from the class schema, and they disagree on slashes.
        ViewmodelScene.AttachesToHands(
            @"models\weapons\c_models\c_soldier_arms.mdl",
            "models/weapons/c_models/c_soldier_arms.mdl")
            .ShouldBeTrue();

        // And the control, or a comparison that always said true would pass the line above.
        ViewmodelScene.AttachesToHands(
            "models/weapons/v_rocketlauncher.mdl",
            "models/weapons/c_models/c_soldier_arms.mdl")
            .ShouldBeFalse();
    }

    [Test]
    public void AttachesToHands_AClassWithNoHandModel_IsNeverTheTwoModelScheme()
    {
        ViewmodelScene.AttachesToHands("models/weapons/v_rocketlauncher.mdl", null).ShouldBeFalse();
        ViewmodelScene.AttachesToHands("models/weapons/v_rocketlauncher.mdl", string.Empty).ShouldBeFalse();
    }

    [Test]
    public void Build_ASpysWatch_IsDrawnAsWellAsTheWeaponRatherThanInsteadOfIt()
    {
        // **The owner, who has played the class**: "main viewmodel doesnt get hidden when a spy goes
        // invis, the watch just comes up and everything goes transparent". A viewer answering only
        // with the main hand is one model short of what that player saw.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/v_knife.mdl"),
                OffHand = Weapon("models/weapons/v_watch.mdl"),
            },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        scene.Props.Select(prop => prop.ModelPath)
            .ShouldBe(["models/weapons/v_knife.mdl", "models/weapons/v_watch.mdl"]);
    }

    [Test]
    public void Build_EveryProp_IsPlacedAtTheCameraPlayingTheDemosSequence()
    {
        // **The demo's sequence is played, never one chosen here.** Substituting VM_IDLE was tried
        // and cost the placement: on a spy it replaced the recorded 34 with 3, posing the arms for
        // a weapon they were not holding. The owner's rule — "we shouldnt be forcing any sequence
        // only stuff from the demo or how valve does it" — and the engine agrees, since nothing in
        // its viewmodel path picks an idle.
        ViewmodelPlacement at = new(10f, 20f, 30f, 1f, 2f, 3f);

        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_knife.mdl", sequence: 34) },
            Player,
            at,
            hands: null,
            heldWeapon: null);

        ScenePose pose = scene.Props[0].Pose;

        pose.Sequence.ShouldBe(34);
        (pose.X, pose.Y, pose.Z).ShouldBe((10f, 20f, 30f));
        (pose.Pitch, pose.Yaw, pose.Roll).ShouldBe((1f, 2f, 3f));
    }

    [Test]
    public void Build_TheSameWeaponTwice_ReportsChangedOnceRatherThanEveryFrame()
    {
        // **Once per weapon, not once per frame.** Measured 2026-08-24: the viewmodel lines printed
        // 6,588 times each in two minutes and the log reached 8.2 MB at roughly 1,280 writes a
        // second (B163). What they answer is "which model, playing what" — a question about a
        // WEAPON, which changes when the player switches.
        ViewmodelScene scene = new();
        FakeViewmodels source = new() { MainHand = Weapon("models/weapons/v_knife.mdl") };

        scene.Build(source, Player, At, null, null).Changed.ShouldBeTrue();
        scene.Build(source, Player, At, null, null).Changed.ShouldBeFalse();
    }

    [Test]
    public void Build_ADifferentWeapon_ReportsChangedAgain()
    {
        // The control for the test above. A flag that latched false would silence the line for the
        // rest of the demo, which is the failure the dedupe is meant to avoid in the other
        // direction — a log that says nothing when the thing it describes changes.
        ViewmodelScene scene = new();
        FakeViewmodels source = new() { MainHand = Weapon("models/weapons/v_knife.mdl") };

        scene.Build(source, Player, At, null, null);

        source.MainHand = Weapon("models/weapons/v_revolver.mdl");

        scene.Build(source, Player, At, null, null).Changed.ShouldBeTrue();
    }

    [Test]
    public void Build_TheThreeProps_CarryDistinctEntityIndices()
    {
        // They are this project's own numbering rather than anything the engine has, and two props
        // sharing an index would make one overwrite the other's bones in the entity registry.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/c_models/c_soldier_arms.mdl"),
                OffHand = Weapon("models/weapons/v_watch.mdl"),
            },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: "models/weapons/c_models/c_rocketlauncher.mdl");

        scene.Props.Select(prop => prop.EntityIndex).Distinct().Count().ShouldBe(3);
    }

    [Test]
    public void Build_AnOwnerWhoFlipsViewmodels_FlipsTheArmsAndTheWeapon()
    {
        // **B515.** The owner's networked `m_bFlipViewModels` is the spectated player's preference
        // (`TeamFortress_ShouldFlipClientViewModel`, `c_baseviewmodel.cpp:96`), and the watcher's own
        // setting says the opposite here so a rule reading the wrong one fails.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/c_models/c_soldier_arms.mdl") with { OwnerFlipsViewModels = true },
            },
            Player,
            At,
            hands: "models/weapons/c_models/c_soldier_arms.mdl",
            heldWeapon: "models/weapons/c_models/c_rocketlauncher.mdl",
            watcherFlips: false);

        scene.Props.Count.ShouldBe(2);
        scene.Props.ShouldAllBe(prop => prop.FlipViewModel);
    }

    [Test]
    public void Build_ALeftHandedItemForAnOwnerWhoFlips_DoesNotFlip()
    {
        // The Huntsman (`flip_viewmodel 1`) for a left-handed player: the two mirrors cancel.
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/c_models/c_sniper_arms.mdl") with { OwnerFlipsViewModels = true, WeaponItem = 56 },
            },
            Player,
            At,
            hands: "models/weapons/c_models/c_sniper_arms.mdl",
            heldWeapon: "models/weapons/c_models/c_bow/c_bow.mdl",
            itemFlips: item => item == 56);

        scene.Props.ShouldAllBe(prop => !prop.FlipViewModel);
    }

    [Test]
    public void Build_AViewmodelNamingNoOwnersPreference_TakesTheWatchers()
    {
        // A point-of-view recording names no owner, so `cl_flipviewmodels` — the watcher's — decides.
        ViewmodelSceneResult flipped = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { OwnerEntityIndex = null } },
            Player,
            At,
            hands: null,
            heldWeapon: null,
            watcherFlips: true);

        ViewmodelSceneResult plain = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { OwnerEntityIndex = null } },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        flipped.Props[0].FlipViewModel.ShouldBeTrue();
        plain.Props[0].FlipViewModel.ShouldBeFalse();
    }

    /// <remarks>
    /// **A viewmodel wearable is drawn on the viewmodel it follows** (B771): `CEconWearable::Equip` has it follow
    /// `pOwner->GetViewModel()` (`econ_wearable.cpp:185-192`), bone-merged. So the one hanging from viewmodel entity 53
    /// joins the first-person props, merged onto the arms, last (`RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`), with its own
    /// skin and flipping with its viewmodel (`c_baseanimating.cpp:2097-2107`). One hanging from another viewmodel is the
    /// control, absent.
    /// </remarks>
    [Test]
    public void Build_AViewmodelWearableOnThisViewmodel_IsMergedOntoTheArmsLast()
    {
        SceneProp mine = Wearable(attachedTo: 53, entity: 362) with { SerialNumber = 925 };
        SceneProp theirs = Wearable(attachedTo: 54, entity: 363);
        ViewmodelPlacement eye = new(10f, 20f, 30f, 5f, 90f, 0f);

        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { EntityIndex = 53 } },
            Player,
            eye,
            hands: null,
            heldWeapon: null,
            watcherFlips: true,
            wearables: [mine, theirs]);

        // Re-parented and placed at the eye, everything else the networked entity's: its serial, owner, skin and
        // class; not `FirstPerson`, which is the viewmodels' cycle rule.
        SceneProp last = scene.Props[^1];
        (scene.Props.Count, last.EntityIndex, last.AttachedTo, last.BoneMerged, last.FlipViewModel).ShouldBe(
            (2, 362, ViewmodelScene.ArmsEntityIndex, true, true));
        (last.Pose.X, last.Pose.Y, last.Pose.Z, last.Pose.Yaw, last.Pose.Skin).ShouldBe((10f, 20f, 30f, 90f, 1));
        (last.SerialNumber, last.OwnedBy, last.ClassName, last.FirstPerson).ShouldBe(
            (925, (int?)Player, ViewModelWearables.ClassName, false));
    }

    /// <summary>
    /// **Each viewmodel's `m_nNewSequenceParity` reaches its pose** (B880): the transitioner keys a restart on it
    /// (`c_baseanimating.cpp:1831`), and `SendViewModelMatchingSequence` bumps it through `ResetSequenceInfo` on every
    /// animation it hands the viewmodel (`baseviewmodel_shared.cpp:357-379`). Main hand and off hand each carry their own.
    /// </summary>
    [Test]
    public void Build_EachViewmodelsSequenceParity_ReachesItsPose()
    {
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { NewSequenceParity = 5 },
                OffHand = Weapon("models/weapons/v_models/v_watch_spy.mdl") with { Slot = SceneViewmodel.OffHand, NewSequenceParity = 3 },
            },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        scene.Props.Single(prop => prop.EntityIndex == ViewmodelScene.ArmsEntityIndex).Pose.NewSequenceParity.ShouldBe(5);
        scene.Props.Single(prop => prop.EntityIndex == ViewmodelScene.OffHandEntityIndex).Pose.NewSequenceParity.ShouldBe(3);
    }

    private static SceneProp Wearable(int attachedTo, int entity) =>
        new(
            EntityIndex: entity,
            ModelPath: "models/player/items/mvm_loot/demo/fob_h_stickybomb_diamond.mdl",
            Kind: SceneModelKind.Studio,
            Pose: new ScenePose { Skin = 1 },
            AttachedTo: attachedTo,
            OwnedBy: Player,
            BoneMerged: true,
            ClassName: ViewModelWearables.ClassName);

    private static ViewmodelPlacement At => new(0f, 0f, 0f, 0f, 0f, 0f);

    /// <summary>
    /// The weapon in the hands is posed with its barrel or chamber (B965): `ViewModelAttachmentBlending` runs on the
    /// attachment (`econ_entity.cpp:890`, `tf_weapon_minigun.cpp:1343`), never on the arms.
    /// </summary>
    [Test]
    public void Build_AHeldWeaponWithABarrelAndAChamber_PosesTheWeaponWithThemAndNotTheArms()
    {
        const string Arms = "models/weapons/c_models/c_heavy_arms.mdl";
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon(Arms) with { BarrelAngle = 1.5f, Chamber = (2, 3, 4d) } },
            Player,
            At,
            hands: Arms,
            heldWeapon: "models/weapons/c_models/c_minigun/c_minigun.mdl");

        scene.Props.Select(static prop => (prop.Pose.BarrelAngle, prop.Pose.Chamber)).ShouldBe([(null, null), (1.5f, (2, 3, 4d))]);
    }

    /// <summary>B963: a reload's event turns the weapon on the hands, `m_hViewmodelAttachment`, and not the arms (`econ_entity.cpp:1330-1345`).</summary>
    [Test]
    public void Build_AHeldWeaponWithAnEditedBodygroup_SetsTheWeaponsBodyAndNotTheArms()
    {
        const string Arms = "models/weapons/c_models/c_demo_arms.mdl";
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels { MainHand = Weapon(Arms) with { HandsBodyEdits = [("shell", 1), ("reload", 1)] } },
            Player,
            At,
            hands: Arms,
            heldWeapon: "models/weapons/c_models/c_grenadelauncher/c_grenadelauncher.mdl",
            bodygroups: new ReloadGroup());

        scene.Props.Select(static prop => prop.Pose.Body).ShouldBe([0, 4], "`reload` is the model's, `shell` is not");
    }

    /// <summary>A model whose one group is `reload`, at the place of 4.</summary>
    private sealed class ReloadGroup : IModelBodygroups
    {
        public int FindBodygroup(string modelPath, string group) => group == "reload" ? 2 : -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => group == 2 ? value * 4 : body;
    }

    private static SceneViewmodel Weapon(string path, int sequence = 0) =>
        new(path, sequence, 1f, OwnerEntityIndex: Player, Slot: 0);

    /// <summary>A viewmodel source that answers whatever the test set.</summary>
    /// <remarks>
    /// Two lines of state, which is the point of <see cref="IViewmodelSource"/> existing: a scene
    /// that depended on a demo player could be exercised only by opening a demo.
    /// </remarks>
    private sealed class FakeViewmodels : IViewmodelSource
    {
        public SceneViewmodel? MainHand { get; set; }

        public SceneViewmodel? OffHand { get; set; }

        public SceneViewmodel? MainHandAt(int player) => MainHand;

        public SceneViewmodel? OffHandAt(int player) => OffHand;
    }
}
