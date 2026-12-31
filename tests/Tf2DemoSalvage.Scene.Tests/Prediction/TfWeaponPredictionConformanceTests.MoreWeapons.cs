using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests.Prediction;

/// <summary>
/// The paths B947 took off the refused list: what every weapon shares, then one weapon after another. Each expected value is
/// traced by hand through the SDK body its test names.
/// </summary>
public sealed partial class TfWeaponPredictionConformanceTests
{
    private const int Eyes = 3; // WL_Eyes
    private const int ClassScout = 1, ClassSoldier = 3, ClassEngineer = 9; // TF_CLASS_*, tf_shareddefs.h
    private const int Building = 70;

    /// <summary>
    /// `CTFWeaponBaseGun::SecondaryAttack` (`tf_weaponbase_gun.cpp:234-250`): a scout's special skill is nothing, so the first
    /// command latches `m_bInAttack2` and waits 0.5, and one already latched moves neither. The shot beside it fires both times,
    /// because the base's `ShouldBlockPrimaryFire` is false.
    /// </summary>
    [TestCase(false, 10.5f)]
    [TestCase(true, 0f)]
    public void Run_AScatterGunFiringWithAttack2Held_FiresAndLatchesOnce(bool latched, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true);
        player.PlayerClass = ClassScout;
        weapon.WeaponLocal = weapon.WeaponLocal with { InAttack2 = latched };

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.Weapon.Clip1, weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack).ShouldBe((1, true, nextSecondary));
    }

    /// <summary>
    /// `CTFRocketLauncher::ShouldBlockPrimaryFire` is true (`tf_weapon_rocketlauncher.cpp:283-286`), asked only when the secondary may
    /// run (`basecombatweapon_shared.cpp:1731-1745`): with it due no rocket leaves, and with half a second still to wait one does.
    /// </summary>
    [TestCase(0f, 4, true)]
    [TestCase(10.5f, 3, false)]
    public void Run_ARocketLauncherWithAttack2Held_FiresOnlyWhileTheSecondaryWaits(float nextSecondary, int clip, bool latched)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: 4);
        player.PlayerClass = ClassSoldier;
        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = nextSecondary };

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.Weapon.Clip1, weapon.WeaponLocal.InAttack2).ShouldBe((clip, latched));
    }

    /// <summary>
    /// The Bison and the Pomson are rocket launchers and override neither rule (`tf_weapon_raygun.h`): with the secondary due nothing leaves,
    /// and with it waiting a shot of 5 does.
    /// </summary>
    [TestCase("CTFRaygun", 0f, 20f)]
    [TestCase("CTFRaygun", 10.5f, 15f)]
    [TestCase("CTFDRGPomson", 0f, 20f)]
    [TestCase("CTFDRGPomson", 10.5f, 15f)]
    public void Run_ARaygunWithAttack2Held_FiresOnlyWhileTheSecondaryWaits(string className, float nextSecondary, float energy)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: true, clip: 4);
        player.PlayerClass = ClassSoldier;
        weapon.ServerRing = true;
        weapon.Weapon = weapon.Weapon with { Energy = 20f, ReloadMode = 0, NextSecondaryAttack = nextSecondary };

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        weapon.Weapon.Energy.ShouldBe(energy);
    }

    /// <summary>
    /// The Soda Popper's secondary short of a full meter does nothing at all (`tf_weapon_shotgun.cpp:484-494`), and the Cleaner's
    /// Carbine's is not asked (`CanPerformSecondaryAttack`, `tf_weapon_smg.cpp:101-104`): neither latches and both shoot.
    /// </summary>
    [TestCase("CTFSodaPopper", 5)]
    [TestCase("CTFChargedSMG", 5)]
    public void Run_AMeteredGunShortOfItsMeter_FiresWithAttack2Held(string className, int clip)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 6);
        player.PlayerClass = ClassScout;
        player.HypeMeter = 99f;

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.Weapon.Clip1, weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack).ShouldBe((clip, false, 0f));
    }

    /// <summary>
    /// Under water a shotgun fires, `CTFWeaponBase`'s constructor having set `m_bFiresUnderwater` (`tf_weaponbase.cpp:295-296`); a flare
    /// gun denies it with `SPECIAL2` once a second (`tf_weapon_flaregun.cpp:115-142`); a jar stays in the hand and says nothing
    /// (`tf_weapon_jar.cpp:124`).
    /// </summary>
    [TestCase("CTFShotgun_Soldier", 1, null)]
    [TestCase("CTFFlareGun", 2, "special2")]
    [TestCase("CTFJar", 2, null)]
    public void Run_AnAttackUnderWater_IsTheWeaponsToAnswer(string className, int clip, string? denial)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false);
        player.WaterLevel = Eyes;
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, InAttack), firstTime: true);
        weapon.Weapon.Clip1.ShouldBe(clip);
        if (denial is not null)
        {
            // Half a second on it is still the same denial.
            prediction.Run(list, Command(10.5f, InAttack), firstTime: true);
            list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, denial)]);
        }
    }

    /// <summary>
    /// `TryToPickupBuilding` passes over a building farther than 150 units (`tf_player_shared.cpp:12571-12573`), and over one of another
    /// engineer's, so the shot beside the attack2 fires; one of his own in reach waits on a trace and refuses.
    /// </summary>
    [TestCase(151f, Player, 1)]
    [TestCase(150f, Player, 2)]
    [TestCase(10f, Player + 1, 1)]
    public void Run_AnEngineerFiringWithAttack2Held_RefusesOnlyWithHisBuildingInReach(float away, int builder, int clip)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.PlayerClass = ClassEngineer;
        ClientEntity building = list.Create(Building);
        building.Builder = builder;
        Place(building, new Vector3(away, 0f, 0f));

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        weapon.Weapon.Clip1.ShouldBe(clip);
    }

    /// <summary>
    /// A recharge on another weapon is its own `ItemHolsterFrame`'s (`tf_weaponbase.cpp:2647-2652`) and the held gun fires. Its timer
    /// (`CheckEffectBarRegen`, `:6544-6590`) stands while it runs, stops with the ammo full, and past its time starts again only
    /// when one more would still leave him short: at 0 of 1 it stops, at 0 of 2 it runs another 20.1.
    /// </summary>
    [TestCase(20f, 0, 1, 20f)]
    [TestCase(20f, 1, 1, 0f)]
    [TestCase(9f, 0, 1, 0f)]
    [TestCase(9f, 0, 2, 30.1f)]
    public void Run_AnotherWeaponRecharging_LetsTheHeldGunFireAndKeepsItsOwnTimer(float regen, int count, int most, float expected)
    {
        const int Secondary = 2;
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.PlayerClass = ClassScout;
        AmmoCounts ammo = player.PlayerNetworked.Ammo;
        ammo[Secondary] = count;
        player.PlayerNetworked = player.PlayerNetworked with { Ammo = ammo };
        ClientEntity milk = list.Get(OtherWeapon)!;
        milk.Item = weapon.Item! with { EntityIndex = OtherWeapon, ClassName = "CTFJarMilk" };
        milk.Weapon = milk.Weapon with { PrimaryAmmoType = Secondary, EffectBarRegenTime = regen };
        TfWeaponData scripts = new(path => path == "scripts/playerclasses/scout.txt"
            ? Encoding.UTF8.GetBytes($$"""PlayerClass { AmmoMax { "TF_AMMO_SECONDARY" "{{most}}" } }""")
            : ScriptFile(path));

        new TfWeaponPrediction(scripts, hooks: null, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, milk.Weapon.EffectBarRegenTime).ShouldBe((1, expected));
    }

    /// <summary>The shot's own sound, so what else a shot plays stands apart from it.</summary>
    private static readonly OwnSound Shot = new(WeaponIndex, "single_shot");

    /// <summary>
    /// A shot takes the disguise off (`tf_weaponbase_gun.cpp:208-211`, `tf_player_shared.cpp:8374-8390`): disguised and disguising go,
    /// `TF_COND_DISGUISE_WEARINGOFF` comes, a teleporter's trail goes when he was disguised as the other team, and his own client
    /// hears it the first time alone (`:7230-7258`). `keep_disguise_on_attack` keeps it all.
    /// </summary>
    [TestCase(true, 0f, true)]
    [TestCase(false, 0f, true)]
    [TestCase(true, 1f, false)]
    public void Run_ADisguisedSpyFiring_LosesHisDisguise(bool firstTime, float keeps, bool removed)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRevolver", reloadsSingly: false, clip: 6);
        player.PlayerClass = ClassSpy;
        player.Team = Red;
        player.DisguiseTeam = Blue;
        PlayerConditions disguised = default(PlayerConditions).With(PlayerConditions.Disguised, set: true).With(PlayerConditions.Teleported, set: true);
        player.Conditions = disguised;
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate) >= 200);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "keep_disguise_on_attack", keeps), items: null)
            .Run(list, Command(10f, InAttack, number: number), firstTime);

        weapon.Weapon.Clip1.ShouldBe(5);
        player.Conditions.ShouldBe(removed ? default(PlayerConditions).With(PlayerConditions.DisguiseWearingOff, set: true) : disguised);
        OwnSound[] heard = removed ? [Shot, new OwnSound(WeaponIndex, string.Empty, "Player.Spy_Disguise")] : [Shot];
        list.OwnSounds.ShouldBe(firstTime ? heard : []);
    }

    /// <summary>`AddCond` and `RemoveCond`'s bit in each of the five words, the top bit of one among them, and none past the last.</summary>
    [TestCase(0, 1, 0, 0)]
    [TestCase(31, int.MinValue, 0, 0)]
    [TestCase(47, 0, 1 << 15, 0)]
    [TestCase(128, 0, 0, 1)]
    [TestCase(160, 0, 0, 0)]
    public void With_ACondition_SetsItsBitAndClearsItAgain(int condition, int word, int ex, int ex4)
    {
        PlayerConditions set = default(PlayerConditions).With(condition, set: true);

        set.ShouldBe(new PlayerConditions(word, ex, 0, 0, ex4));
        set.With(condition, set: false).ShouldBe(default);
    }

    /// <summary>
    /// A charging demoman's swing ends the charge (`tf_player_shared.cpp:12389-12416`, `tf_wearable_weapons.cpp:72-87`), unless he owns a
    /// sticky launcher, whose skill is the launcher's and not the shield's. The crit it earns is the server's.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void Run_AChargingDemomansSwing_EndsHisCharge(bool stickies, bool charging)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 4, className: "CTFBottle");
        WearShield(list, player);
        player.Conditions = default(PlayerConditions).With(PlayerConditions.ShieldCharge, set: true);
        if (stickies)
        {
            list.Get(OtherWeapon)!.Item = weapon.Item! with { EntityIndex = OtherWeapon, ClassName = "CTFPipebombLauncher" };
        }

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (player.Conditions.Has(PlayerConditions.ShieldCharge), weapon.Weapon.NextPrimaryAttack).ShouldBe((charging, 10.5f));
    }

    /// <summary>
    /// The Escape Plan marks its holder every command it is out (`tf_weaponbase_melee.cpp:354-368`), from `ItemPreFrame`, which waits for
    /// `m_flNextAttack` (`baseplayer_shared.cpp:182-194`).
    /// </summary>
    [TestCase(0f, true)]
    [TestCase(11f, false)]
    public void Run_AnEscapePlanOut_MarksItsHolderOnceHeMayAttack(float nextAttack, bool marked)
    {
        (ClientEntityList list, ClientEntity player, _, _) = BuildMelee(playerClass: ClassSoldier, className: "CTFShovel");
        player.PlayerNetworked = player.PlayerNetworked with { NextAttack = nextAttack };

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "self_mark_for_death", 3f), items: null).Run(list, Command(10f, 0), firstTime: true);

        player.Conditions.Has(PlayerConditions.MarkedForDeathSilent).ShouldBe(marked);
    }

    /// <summary>Crit-a-Cola marks its drinker as he attacks (`CTFPlayerShared::OnAttack`, `tf_player_shared.cpp:4644-4658`); the hooks here add to 1.</summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Run_AShotUnderCritACola_MarksTheShooter(bool drunk, bool marked)
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);
        player.Conditions = default(PlayerConditions).With(PlayerConditions.EnergyBuff, set: drunk);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "mod_mark_attacker_for_death", 4f), items: null)
            .Run(list, Command(10f, InAttack), firstTime: true);

        player.Conditions.Has(PlayerConditions.MarkedForDeathSilent).ShouldBe(marked);
    }

    /// <summary>A sniper zoomed in as the packet has him: both conditions and `TF_WEAPON_ZOOM_FOV`.</summary>
    private static void ZoomIn(ClientEntity player) =>
        player.PlayerNetworked = player.PlayerNetworked with { Conditions = new PlayerConditions(Aiming | Zoomed, 0, 0, 0, 0), Fov = 20 };

    /// <summary>
    /// `CTFSniperRifle::Zoom` (`tf_weapon_sniperrifle.cpp:479-494`) over `ToggleZoom` (`tf_weaponbase_gun.cpp:1023-1041`): in to 20 with
    /// both conditions, or out to none, a tenth of a second to a shot and three to the next zoom. In mid jump he may only zoom out,
    /// and then `ItemPostFrame` has him out already (`:367-379`); a zoom refused so moves no time.
    /// </summary>
    [TestCase(false, false, true, 10.1f, 10.3f)]
    [TestCase(true, false, false, 10.1f, 10.3f)]
    [TestCase(false, true, false, 0f, 0f)]
    public void Run_ASniperPressingAttack2_ZoomsInOrOut(bool zoomed, bool jumping, bool after, float nextPrimary, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        if (zoomed)
        {
            ZoomIn(player);
        }

        player.PlayerNetworked = player.PlayerNetworked with { Jumping = jumping };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        player.Conditions.ShouldBe(new PlayerConditions(after ? Aiming | Zoomed : 0, 0, 0, 0, 0));
        (player.PlayerNetworked.Fov, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack).ShouldBe((after ? 20 : 0, nextPrimary, nextSecondary));
    }

    /// <summary>
    /// A shot's unzoom come due (`HandleZooms`, `:283-305`): `ZoomOutIn` (`:499-518`) puts the rezoom 0.9 on, or with `cl_autorezoom` off
    /// holds the next zoom a second; the last round's `ZoomOut` leaves both. Each is out of the zoom with its charge gone.
    /// </summary>
    [TestCase(true, true, 10.9f, 0f)]
    [TestCase(true, false, -1f, 11f)]
    [TestCase(false, true, -1f, 0f)]
    public void Run_ASniperRiflesUnzoomDue_LeavesTheZoomAndTimesTheNext(bool rezooms, bool auto, float rezoomTime, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        ZoomIn(player);
        weapon.Weapon = weapon.Weapon with { ChargedDamage = 50f };
        weapon.WeaponLocal = weapon.WeaponLocal with { UnzoomTime = 9.5f, RezoomAfterShot = rezooms };

        new TfWeaponPrediction(Scripts(), hooks: null, items: null) { AutoRezoom = () => auto }.Run(list, Command(10f, 0), firstTime: true);

        (player.Conditions, player.PlayerNetworked.Fov, weapon.Weapon.ChargedDamage).ShouldBe((default(PlayerConditions), 0, 0f));
        (weapon.WeaponLocal.UnzoomTime, weapon.WeaponLocal.RezoomTime, weapon.WeaponLocal.RezoomAfterShot, weapon.Weapon.NextSecondaryAttack)
            .ShouldBe((-1f, rezoomTime, false, nextSecondary));
    }

    /// <summary>
    /// A rezoom come due zooms in (`:298-305`) and the same frame starts the charge, a quarter of a second at 50 a second; a zoomed
    /// jump leaves the zoom (`:367-379`), as a taunt does (`:341-348`), each with `ToggleZoom`'s 1.2 to the next.
    /// </summary>
    [TestCase(true, false, false, true, 12.5f, 0f)]
    [TestCase(false, true, false, false, 0f, 11.2f)]
    [TestCase(false, false, true, false, 0f, 11.2f)]
    public void Run_ASniperRezoomingJumpingOrTaunting_ZoomsAsTheFrameSays(
        bool rezoom, bool jumping, bool taunting, bool zoomed, float charged, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        if (rezoom)
        {
            weapon.WeaponLocal = weapon.WeaponLocal with { RezoomTime = 9.5f };
        }
        else
        {
            ZoomIn(player);
        }

        player.PlayerNetworked = player.PlayerNetworked with { Jumping = jumping };
        player.Conditions = player.Conditions.With(PlayerConditions.Taunting, taunting);

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (player.Conditions.Has(PlayerConditions.Zoomed), player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((zoomed, zoomed));
        (weapon.Weapon.ChargedDamage, weapon.WeaponLocal.RezoomTime, weapon.Weapon.NextSecondaryAttack).ShouldBe((charged, -1f, nextSecondary));
    }

    /// <summary>
    /// The Classic (`tf_weapon_sniperrifle.cpp:1870-1965`) aims and charges while the attack is held, zoomed or not, and on its release
    /// fires from the ground, or in the air only says no; either way `WeaponReset` (`:1998-2027`) spends the charge and the aim.
    /// </summary>
    [TestCase(true, "single_shot", null, 24)]
    [TestCase(false, "", "Player.DenyWeaponSelection", 25)]
    public void Run_AClassicHeldThenReleased_ChargesThenFiresFromTheGroundAlone(bool grounded, string slot, string? script, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper("CTFSniperRifleClassic");
        player.GroundEntity = grounded ? 0 : null;
        weapon.Held = ClientHeldEffects.For("CTFSniperRifleClassic");
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, InAttack), firstTime: true);
        (weapon.Weapon.Charging, weapon.Weapon.ChargedDamage, player.Conditions.Has(PlayerConditions.Aiming), list.OwnSounds.Count).ShouldBe((true, 12.5f, true, 0));

        // His beam, which his client's `OnDataChanged` makes, goes with his own release (`:2002-2004`).
        weapon.Held!.DataChanged(list, weapon);
        list.Particles.Created.ShouldNotBeEmpty();
        list.Particles.Created.ShouldAllBe(static made => !made.Removed);

        prediction.Run(list, Command(10.25f, 0), firstTime: true);
        list.Particles.Created.ShouldAllBe(static made => made.Removed);
        (weapon.Weapon.Charging, weapon.Weapon.ChargedDamage, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((false, 0f, false));
        player.PlayerNetworked.Ammo[PrimaryAmmo].ShouldBe(left);
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, slot, script)]);
    }

    /// <summary>
    /// The bow (`tf_weapon_compound_bow.cpp`): the press nocks (`:179-252`), drawing on `ACT_ITEM2_VM_CHARGE`, aiming, and heard by him
    /// alone; the release a quarter of a second on fires (`:105-174`), its script's half second to the next draw and half as long again
    /// to the idle, no longer aiming. It crits when he is boosted and rolls for nothing (`:631-640`).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Run_ABowPressedThenReleased_DrawsAimingThenFires(bool boosted)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = BuildBow();
        player.Conditions = default(PlayerConditions).With(PlayerConditions.CritBoosted, boosted);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, InAttack), firstTime: true);
        (weapon.Weapon.ChargeBeginTime, weapon.Sequence, weapon.Weapon.Clip1, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((10f, BowDrawing, 1, true));
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, string.Empty, "Weapon_CompoundBow.SinglePull")]);

        // `m_bArrowAlight = false` with the shot (`:169`), and not before.
        weapon.ArrowAlight = true;
        prediction.Run(list, Command(10.125f, InAttack), firstTime: true);
        weapon.ArrowAlight.ShouldBeTrue();

        prediction.Run(list, Command(10.25f, 0), firstTime: true);
        weapon.ArrowAlight.ShouldBeFalse();
        (weapon.Weapon.ChargeBeginTime, weapon.Sequence, weapon.Weapon.Clip1, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((0f, Fire, 0, false));
        (weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle, viewModel.PlaybackRate).ShouldBe((10.75f, 11.25f, 1f));
        list.OwnSounds.Count.ShouldBe(2);
        weapon.WeaponLocal.CurrentAttackIsCrit.ShouldBe(boosted);
    }

    /// <summary>
    /// A bow let go with its idle due launches in place of the idle (`CTFPipebombLauncher::WeaponIdle`, `tf_weapon_pipebomblauncher.cpp:251-273`):
    /// the view model is sent the shot alone. The control has nothing nocked, and idles.
    /// </summary>
    [TestCase(9.5f, Fire)]
    [TestCase(0f, Idle)]
    public void Run_ABowReleasedWithItsIdleDue_SendsOneAnimation(float chargeBegin, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = BuildBow();
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = chargeBegin, TimeWeaponIdle = 9f };
        player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };
        int parity = viewModel.AnimationParity;

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Sequence, viewModel.AnimationParity - parity).ShouldBe((sequence, 1));
    }

    /// <summary>
    /// `LowerBow` (`:338-358`), on attack2 or because he may not attack: the arrow comes off with no more aim, a second to the next draw,
    /// and none until both buttons are up.
    /// </summary>
    [TestCase(InAttack | InAttack2, false)]
    [TestCase(InAttack, true)]
    public void Run_ABowDrawnThenLowered_KeepsItsArrow(int buttons, bool taunting)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildBow();
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 9.5f };
        player.Conditions = new PlayerConditions(Aiming | (taunting ? 1 << Taunting : 0), 0, 0, 0, 0);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.ChargeBeginTime, weapon.Weapon.NoFire, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.Clip1).ShouldBe((0f, true, 11f, 1));
        (weapon.Sequence, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((BowLowering, false));
    }

    /// <summary>A living enemy of a RED recorder, standing and facing as told.</summary>
    private static void Enemy(ClientEntityList list, ClientEntity player, Vector3 at, float yaw)
    {
        player.Team = Red;
        ClientEntity enemy = list.Create(2);
        enemy.IsPlayer = true;
        enemy.IsDormant = false;
        enemy.Team = Blue;
        enemy.EyeAngles[1] = yaw;
        Place(enemy, at);
    }

    /// <summary>
    /// A knife's stab (`tf_weapon_knife.cpp:176-290`) with no back to find: it swings, lands at once with no smack left to come, hears
    /// nothing of a crit, and its disguise goes. An enemy past the swing's reach, one facing him (`IsBehindAndFacingTarget`,
    /// `:439-481`) and one of his own team are none of them a backstab.
    /// </summary>
    [TestCase(40f, 180f, Blue)]
    [TestCase(200f, 0f, Blue)]
    [TestCase(40f, 0f, Red)]
    public void Run_AKnifeWithNobodyToBackstab_SwingsAndLandsAtOnce(float away, float yaw, int team)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        Enemy(list, player, new Vector3(away, 0f, 0f), yaw);
        list.Get(2)!.Team = team;
        player.DisguiseTeam = Blue;
        player.Conditions = default(PlayerConditions).With(PlayerConditions.Disguised, set: true);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.NextPrimaryAttack, weapon.Sequence, weapon.WeaponUnpredicted.SmackTime, weapon.WeaponLocal.CurrentAttackIsCrit)
            .ShouldBe((10.5f, HitCenter, -1f, false));
        player.Conditions.Has(PlayerConditions.Disguised).ShouldBeFalse();
        list.OwnSmacks.Count.ShouldBe(1);
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "melee_miss"), new OwnSound(WeaponIndex, string.Empty, "Player.Spy_Disguise")]);
    }

    /// <summary>
    /// With the host's trace to ask, a stab that meets a back crits on `ACT_VM_SWINGHARD` with the crit's sound, and one that meets his
    /// front, or a wall before his back, does not (`tf_weapon_knife.cpp:193-240`, `:487-500`).
    /// </summary>
    [TestCase(true, 0f, true)]
    [TestCase(true, 180f, false)]
    [TestCase(false, 0f, false)]
    public void Run_AStabThatMeetsAnEnemy_CritsOnHisBackAlone(bool met, float yaw, bool crits)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        Enemy(list, player, new Vector3(40f, 0f, 0f), yaw);
        list.SwingTrace = _ => new SwingStruck(true, met ? 2 : null);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.Sequence).ShouldBe((crits, crits ? SwingHard : HitCenter));
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, crits ? "burst" : "melee_miss")]);
    }

    /// <summary>
    /// A disabled robot is a backstab from the front too (`tf_weapon_knife.cpp:430-440`): by the radio wave (71) whatever its size, by a
    /// sapper (50) unless it is a giant, in Mann vs. Machine and on the robots' team.
    /// </summary>
    [TestCase(true, 71, false, Blue, true)]
    [TestCase(true, 71, true, Blue, true)]
    [TestCase(true, 50, false, Blue, true)]
    [TestCase(true, 50, true, Blue, false)]
    [TestCase(true, 24, false, Blue, false)]
    [TestCase(false, 71, false, Blue, false)]
    [TestCase(true, 71, false, Red, false)]
    public void Run_AStabFromTheFrontOfADisabledRobot_Crits(bool machine, int condition, bool giant, int team, bool crits)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        Enemy(list, player, new Vector3(40f, 0f, 0f), yaw: 180f);
        player.Team = team == Blue ? Red : Blue;
        ClientEntity robot = list.Get(2)!;
        robot.Team = team;
        robot.IsMiniBoss = giant;
        robot.Conditions = default(PlayerConditions).With(condition, set: true);
        list.GameRules = new GameRulesState(0, 0, PowerupMode: false, MannVsMachine: machine);
        list.SwingTrace = _ => new SwingStruck(true, 2);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        weapon.WeaponLocal.CurrentAttackIsCrit.ShouldBe(crits);
    }

    /// <summary>
    /// `BackstabVMThink` (`:657-691`): an idling knife's hand goes up for a back, comes down for a front and for nothing at all, and for a
    /// wall stays as it was.
    /// </summary>
    [TestCase(true, true, 0f, false, true)]
    [TestCase(true, true, 180f, true, false)]
    [TestCase(false, false, 0f, true, false)]
    [TestCase(true, false, 0f, true, true)]
    [TestCase(true, false, 0f, false, false)]
    public void Run_AnIdlingKnife_RaisesItsHandForABackAlone(bool hit, bool met, float yaw, bool ready, bool after)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        Enemy(list, player, new Vector3(40f, 0f, 0f), yaw);
        list.SwingTrace = _ => new SwingStruck(hit, met ? 2 : null);
        weapon.Weapon = weapon.Weapon with { ReadyToBackstab = ready, TimeWeaponIdle = 20f };
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_VM_IDLE") };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ReadyToBackstab.ShouldBe(after);
    }

    /// <summary>
    /// The trace is asked each command only where its answer can matter: with an enemy near enough for any of its lines, twice 48 and on to a
    /// ducked player's corner (`tf_weaponbase.cpp:113-153`), or a hand to bring down.
    /// </summary>
    [TestCase(180f, false, 1)]
    [TestCase(200f, false, 0)]
    [TestCase(200f, true, 1)]
    public void Run_AnIdlingKnife_TracesOnlyWhereItCanMatter(float away, bool ready, int traces)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        Enemy(list, player, new Vector3(away, 0f, 0f), yaw: 0f);
        int asked = 0;
        list.SwingTrace = _ =>
        {
            asked++;
            return new SwingStruck(false, null);
        };
        weapon.Weapon = weapon.Weapon with { ReadyToBackstab = ready, TimeWeaponIdle = 20f };
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_VM_IDLE") };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (asked, weapon.Weapon.ReadyToBackstab).ShouldBe((traces, false));
    }

    /// <summary>
    /// The Gunslinger's combo (`tf_weapon_wrench.cpp:490-527`) counts a smack on an enemy player, starting over at the third, and ends on
    /// anything else.
    /// </summary>
    [TestCase(1, true, 2, 10.3f)]
    [TestCase(2, true, 0, 10.3f)]
    [TestCase(2, false, 0, 9.5f)]
    public void Run_ARobotArmsSmack_CountsItsComboOnEnemies(int combo, bool met, int after, float lastHit)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: ClassEngineer, className: "CTFRobotArm");
        Enemy(list, player, new Vector3(40f, 0f, 0f), yaw: 180f);
        list.SwingTrace = _ => new SwingStruck(true, met ? 2 : null);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 10.2f };
        weapon.WeaponLocal = weapon.WeaponLocal with { ComboCount = combo, LastComboHit = 9.5f };

        Prediction().Run(list, Command(10.3f, 0), firstTime: true);

        (weapon.WeaponLocal.ComboCount, weapon.WeaponLocal.LastComboHit, list.OwnSmacks.Count).ShouldBe((after, lastHit, 1));
    }

    /// <summary>
    /// The Widowmaker (`tf_weaponbase_gun.cpp:122-130`, `:376-412`): a shot takes `mod_ammo_per_shot` of metal, 30, on the client too, and
    /// short of it says it is empty and waits a shot's time. Its clip is none.
    /// </summary>
    [TestCase(30, 0, Fire, "single_shot")]
    [TestCase(29, 29, 0, "empty")]
    public void Run_AWidowmakerFiring_TakesItsMetalOrSaysItIsEmpty(int metal, int left, int sequence, string slot)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true, clip: -1);
        AmmoCounts ammo = default;
        ammo[TfWeaponData.AmmoMetal] = metal;
        player.PlayerNetworked = player.PlayerNetworked with { Ammo = ammo };
        player.PlayerClass = ClassEngineer;
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = TfWeaponData.AmmoMetal };
        TfWeaponData scripts = new(path => path.Contains("shotgun_soldier", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes("""WeaponData { "clip_size" "-1" "primary_ammo" "TF_AMMO_METAL" "TimeFireDelay" "0.625" "BulletsPerShot" "10" "ProjectileType" "projectile_bullet" }""")
            : null);

        new TfWeaponPrediction(scripts, OwnAttribute(player, "mod_ammo_per_shot", 30f), items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (player.PlayerNetworked.Ammo[TfWeaponData.AmmoMetal], weapon.Sequence, weapon.Weapon.NextPrimaryAttack).ShouldBe((left, sequence, 10.625f));
        list.OwnSounds[0].Slot.ShouldBe(slot);
    }

    /// <summary>
    /// An energy weapon's shot takes its 5 of charge and no clip (`tf_weapon_raygun.cpp:104-118`, `tf_weapon_particle_cannon.cpp:287-308`),
    /// and short of one it begins its recharge instead (`CheckReload`, `tf_weaponbase.cpp:6466-6476`), half a second here. The Bison's ring
    /// is the server's by `m_bUseNewProjectileCode`.
    /// </summary>
    [TestCase("CTFRaygun", 20f, 15f, 10.8f)]
    [TestCase("CTFParticleCannon", 5f, 0f, 10.8f)]
    [TestCase("CTFRaygun", 4f, 4f, 10.5f)]
    public void Run_AnEnergyWeaponFiring_SpendsItsCharge(string className, float energy, float left, float nextAttack)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: true, clip: 4);
        weapon.ServerRing = true;
        weapon.Weapon = weapon.Weapon with { Energy = energy, ReloadMode = 0 };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Energy, weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack).ShouldBe((left, 4, nextAttack));
    }

    /// <summary>
    /// The recharge's step (`ReloadSingly`, `tf_weaponbase.cpp:2057-2075`, and `Energy_Recharge`, `:6416-6426`): 5 a time, finishing at the
    /// most.
    /// </summary>
    [TestCase(10f, 15f, 1)]
    [TestCase(15f, 20f, 3)]
    public void Run_AnEnergyWeaponRecharging_AddsAShotATime(float energy, float after, int mode)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFParticleCannon", reloadsSingly: true, clip: 4);
        weapon.Weapon = weapon.Weapon with { Energy = energy, ReloadMode = 2, TimeWeaponIdle = 10f, NextPrimaryAttack = 10f };
        weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.Energy, weapon.Weapon.ReloadMode).ShouldBe((after, mode));
    }

    /// <summary>
    /// The Cow Mangler's charged shot (`tf_weapon_particle_cannon.cpp:195-285`): attack2 at a full charge begins it, aiming, with its
    /// sound; two seconds on it goes, in silence, with all of the charge, and he aims no more. In between the primary does nothing.
    /// </summary>
    [Test]
    public void Run_ACowManglersAttack2_FiresAChargedShotTwoSecondsOn()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFParticleCannon", reloadsSingly: true, clip: 4);
        weapon.Weapon = weapon.Weapon with { Energy = 20f };
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, InAttack2), firstTime: true);
        (weapon.ChargeBegan, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((10f, true));
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "special1")]);
        (weapon.ChargedShot, weapon.ChargeEffect).ShouldBe((true, 1));

        // Run again from what the packet left: the charge's start is in no prediction table (`:42-43`), so it returns at `:204` and glows once.
        prediction.Run(list, Command(10f, InAttack2), firstTime: false);
        weapon.ChargeEffect.ShouldBe(1);
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "special1")]);

        prediction.Run(list, Command(11f, InAttack), firstTime: true);
        (weapon.Weapon.Energy, weapon.ChargedShot).ShouldBe((20f, true));

        prediction.Run(list, Command(12f, InAttack), firstTime: true);
        (weapon.Weapon.Energy, weapon.ChargeBegan, weapon.Weapon.NextPrimaryAttack, player.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((0f, 0f, 12.8f, false));
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "special1")]);
        weapon.ChargedShot.ShouldBeTrue("its flash is a charged one's");

        // `PrimaryAttack` with a shot's energy takes it back (`:194`).
        weapon.Weapon = weapon.Weapon with { Energy = 20f, ReloadMode = 0 };
        prediction.Run(list, Command(13f, InAttack), firstTime: true);
        (weapon.ChargedShot, weapon.ChargeEffect).ShouldBe((false, 1));
    }

    /// <summary>
    /// The Manmelter's pull (`tf_weapon_flaregun.cpp:494-516`, `:248-266`, `:122-123`): attack2 begins it once and holds it, a command run again too; it does
    /// not shoot meanwhile; let go, it ends, and he shoots.
    /// </summary>
    [Test]
    public void Run_AManmeltersAttack2_PullsUntilItIsLetGo()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFFlareGun_Revenge", reloadsSingly: false, clip: 1);
        (player.IsPlayer, player.PlayerClass) = (true, 7);
        weapon.Weapon = weapon.Weapon with { Energy = 20f };
        weapon.Held = ClientHeldEffects.For("CTFFlareGun_Revenge");
        TfWeaponPrediction prediction = Prediction();
        (string?, bool)[] pulls = [("drg_manmelter_vacuum", false), ("drg_manmelter_vacuum", false)];

        prediction.Run(list, Command(10f, InAttack2), firstTime: true);
        (weapon.ChargeBegan, weapon.Weapon.NextSecondaryAttack).ShouldBe((10f, 10.5f));
        Effects(list).ShouldBe(pulls);

        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = 0f };
        prediction.Run(list, Command(10f, InAttack2), firstTime: false);
        prediction.Run(list, Command(11f, InAttack | InAttack2), firstTime: true);
        // The press alone sets it to now (`basecombatweapon_shared.cpp:1782-1785`); a shot would make it two seconds more.
        (weapon.ChargeBegan, weapon.Weapon.NextPrimaryAttack).ShouldBe((10f, 11f));
        Effects(list).ShouldBe(pulls);

        prediction.Run(list, Command(12f, 0), firstTime: true);
        weapon.ChargeBegan.ShouldBe(0f);
        Effects(list).ShouldBe([.. pulls.Select(static pull => pull with { Item2 = true })]);

        prediction.Run(list, Command(13f, InAttack), firstTime: true);
        weapon.Weapon.NextPrimaryAttack.ShouldBe(15f);
    }

    /// <summary>
    /// The Loose Cannon's fuse (`tf_weapon_grenadelauncher.cpp:182-214`): lit by one press, shown from the next command he holds it; out as the ball goes,
    /// and as he may not attack.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Run_ALooseCannonHeld_ShowsItsFuseUntilItIsOut(bool cloaks)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFCannon", reloadsSingly: true, clip: 4);
        weapon.Held = ClientHeldEffects.For("CTFCannon");
        TfWeaponPrediction prediction = new(Scripts(), OwnAttribute(player, "grenade_launcher_mortar_mode", 1f), items: null);

        prediction.Run(list, Command(10f, InAttack), firstTime: true);
        Effects(list).ShouldBeEmpty("the press alone");

        prediction.Run(list, Command(10.1f, InAttack), firstTime: true);
        prediction.Run(list, Command(10.1f, InAttack), firstTime: false);
        Effects(list).ShouldBe([
            ("loose_cannon_sparks", false), ("loose_cannon_sparks", false), ("loose_cannon_buildup_smoke3", false), ("loose_cannon_buildup_smoke3", false),
        ]);

        player.Conditions = cloaks ? new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) : default;
        prediction.Run(list, Command(10.2f, cloaks ? InAttack : 0), firstTime: true);

        Effects(list).Count.ShouldBe(4);
        Effects(list).ShouldAllBe(static made => made.Stopped);
        weapon.Weapon.Clip1.ShouldBe(cloaks ? 4 : 3);
    }

    /// <summary>
    /// The Short Circuit's orb and its shock both fizzle at the muzzle, "some kind of visual feedback" (`tf_weapon_mechanical_arm.cpp:295-299`, `:478-482`), and the
    /// shock alone is heard (`:484`).
    /// </summary>
    [TestCase(InAttack2, true, 1, 0)]
    [TestCase(InAttack2, false, 0, 0)]
    [TestCase(InAttack, true, 1, 1)]
    [TestCase(InAttack, false, 0, 0)]
    public void Run_AShortCircuit_FizzlesAtTheMuzzle(int buttons, bool firstTime, int fizzles, int sounds)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFMechanicalArm", reloadsSingly: false, clip: -1, ammo: 0);
        player.PlayerClass = ClassEngineer;
        AmmoCounts counts = default;
        counts[TfWeaponData.AmmoMetal] = 200;
        player.PlayerNetworked = player.PlayerNetworked with { Ammo = counts };
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = TfWeaponData.AmmoMetal };
        weapon.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null) { LookupAttachment = static name => name == "muzzle" ? 1 : 0 };

        Prediction().Run(list, Command(10f, buttons), firstTime);

        Fizzles(list).ShouldBe((fizzles, fizzles));
        list.OwnSounds.Count(static own => own.Slot == "single_shot").ShouldBe(sounds);
    }

    /// <summary>How many fizzles are on the gun in his hands, which his own eyes see, and on the world's.</summary>
    private static (int InHand, int World) Fizzles(ClientEntityList list) =>
        (list.Particles.Created.Count(static one => one is { System: HitscanTracers.SniperFizzle, OnViewModel: not null }),
            list.Particles.Created.Count(static one => one is { System: HitscanTracers.SniperFizzle, OnViewModel: null }));

    private static List<(string? System, bool Stopped)> Effects(ClientEntityList list) =>
        [.. list.Particles.Created.Zip(list.Particles.CreatedStops, static (made, stopped) => (made.System, stopped is not null))];

    /// <summary>
    /// `Holster` on his client (`tf_weapon_compound_bow.cpp:370-384`, `tf_weapon_sniperrifle.cpp:1981-1986`, `tf_weapon_particle_cannon.cpp:97-122`): the arrow
    /// is out, the beam is gone and a charge is forgotten as he switches, before any packet says so. The control chooses the weapon he holds.
    /// </summary>
    [TestCase(WeaponIndex + 1, false)]
    [TestCase(WeaponIndex, true)]
    public void Run_ASwitchFromABowAClassicOrACowMangler_EndsWhatTheyShow(int select, bool stays)
    {
        foreach (string className in (string[])["CTFCompoundBow", "CTFSniperRifleClassic", "CTFParticleCannon"])
        {
            (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 1);
            weapon.Held = ClientHeldEffects.For(className);
            weapon.Weapon = weapon.Weapon with { Charging = className == "CTFSniperRifleClassic", Energy = 20f };
            (weapon.ArrowAlight, weapon.ChargeBegan) = (true, 9.5f);
            weapon.Held!.DataChanged(list, weapon);

            Prediction().Run(list, Command(10f, className == "CTFSniperRifleClassic" ? InAttack : 0, select), firstTime: true);

            (weapon.ArrowAlight, weapon.ChargeBegan > 0f).ShouldBe((stays, stays), className);
            if (className == "CTFSniperRifleClassic")
            {
                list.Particles.Created.Select(static made => made.Removed).Distinct().ShouldBe([!stays]);
            }
        }
    }

    /// <summary>
    /// A gun that keeps revenge crits spends one a shot (`SetRevengeCrits`, `tf_player_shared.cpp:14472-14488`), this shot still critting,
    /// but the boost is the condition list's, which a client neither adds to nor takes from (`tf_condition.cpp:48-55`, `:98-111`): the last
    /// one spent leaves it to the server.
    /// </summary>
    [TestCase("CTFShotgun_Revenge", "sentry_killed_revenge", 2, 1)]
    [TestCase("CTFShotgun_Revenge", "sentry_killed_revenge", 1, 0)]
    [TestCase("CTFShotgun_Revenge", "sentry_killed_revenge", 0, 0)]
    [TestCase("CTFRevolver", "sapper_kills_collect_crits", 1, 0)]
    [TestCase("CTFRevolver", "mult_dmg_unused", 1, 1)]
    public void Run_AGunWithRevengeCritsFiring_SpendsOneAndKeepsTheBoost(string className, string attribute, int crits, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 6);
        player.RevengeCrits = crits;
        player.Conditions = default(PlayerConditions).With(PlayerConditions.CritBoosted, set: true);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, attribute, 1f), items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.WeaponLocal.CurrentAttackIsCrit).ShouldBe((5, true));
        (player.RevengeCrits, player.Conditions.Has(PlayerConditions.CritBoosted)).ShouldBe((left, true));
    }

    /// <summary>
    /// The Soda Popper's hype on a full meter (`tf_weapon_shotgun.cpp:484-494`), heard by his client (`tf_player_shared.cpp:7619-7627`), once:
    /// already buffed it does nothing. It never latches, so the shot beside it flies.
    /// </summary>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void Run_ASodaPopperWithAFullMeter_TakesTheHypeOnAttack2(bool buffed, int sounds)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFSodaPopper", reloadsSingly: false);
        player.PlayerClass = ClassScout;
        player.HypeMeter = 100f;
        player.Conditions = default(PlayerConditions).With(PlayerConditions.SodaPopperHype, buffed);

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        (player.Conditions.Has(PlayerConditions.SodaPopperHype), weapon.WeaponLocal.InAttack2).ShouldBe((true, false));
        list.OwnSounds.Count(sound => sound.Script == "DisciplineDevice.PowerUp").ShouldBe(sounds);
    }

    /// <summary>The Cleaner's Carbine on a full meter latches as any gun does and takes its minicrits (`tf_weapon_smg.cpp:155-173`).</summary>
    [Test]
    public void Run_ACleanersCarbineWithAFullMeter_TakesItsMinicritsOnAttack2()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFChargedSMG", reloadsSingly: false, clip: 25);
        player.PlayerClass = 2;
        weapon.Item = weapon.Item! with { MinicritCharge = 100f };

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "minicrit_boost_when_charged", 8f), items: null)
            .Run(list, Command(10f, InAttack2), firstTime: true);

        (player.Conditions.Has(PlayerConditions.EnergyBuff), weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack).ShouldBe((true, true, 10.5f));
    }

    /// <summary>The Beggar's Bazooka's two attributes on the recorder's rocket launcher (`items_game.txt` item 730).</summary>
    private static AttributeHooks Beggars(ClientEntity player)
    {
        player.OwnAttributes = [new EconAttributeValue(1, BitConverter.SingleToInt32Bits(1f)), new EconAttributeValue(2, BitConverter.SingleToInt32Bits(1f))];
        return new AttributeHooks(Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game"
            {
                "attributes"
                {
                    "1" { "name" "fires" "attribute_class" "auto_fires_full_clip" "description_format" "value_is_additive" }
                    "2" { "name" "overloads" "attribute_class" "can_overload" "description_format" "value_is_additive" }
                }
                "items" { }
            }
            """)));
    }

    /// <summary>
    /// `UpdateAutoFire` (`basecombatweapon_shared.cpp:2237-2283`): with nothing loaded a held attack is the reload key, and starts the
    /// load; nothing held does nothing, where a stock launcher reloads itself; with a rocket loaded and the attack let go it fires, and
    /// goes on firing the clip whatever is held; and held with one loaded and a load under way it loads on.
    /// </summary>
    [TestCase(0, InAttack, 0, false, 0, 1, false)]
    [TestCase(0, 0, 0, false, 0, 0, false)]
    [TestCase(2, 0, 0, false, 1, 0, true)]
    [TestCase(2, InAttack, 0, true, 1, 0, true)]
    [TestCase(1, InAttack, 1, false, 1, 2, false)]
    public void Run_ABeggarsBazooka_LoadsWhileHeldAndFiresTheClipLetGo(int clip, int buttons, int mode, bool firing, int after, int modeAfter, bool firingAfter)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: clip);
        weapon.Weapon = weapon.Weapon with { ReloadMode = mode };
        weapon.WeaponLocal = weapon.WeaponLocal with { FiringWholeClip = firing };

        new TfWeaponPrediction(Scripts(), Beggars(player), items: null).Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.ReloadMode, weapon.WeaponLocal.FiringWholeClip).ShouldBe((after, modeAfter, firingAfter));
        list.OwnSounds.Count.ShouldBe(after < clip ? 1 : 0);
        player.PlayerLocal.Buttons.ShouldBe(buttons);
    }

    /// <summary>
    /// Let go in the middle of a load, the busy frame's `UpdateAutoFire` (`basecombatweapon_shared.cpp:1845-1848`) presses the attack for
    /// him, which breaks the load off (`tf_weaponbase.cpp:2394-2425`): he may fire at once.
    /// </summary>
    [TestCase(0, 0, 10f)]
    [TestCase(InAttack, 1, 11f)]
    public void Run_ABeggarsBazookaBusyLoading_BreaksOffOnlyWhenLetGo(int buttons, int mode, float nextAttack)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: 1);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1, NextPrimaryAttack = 11f };
        player.PlayerNetworked = player.PlayerNetworked with { NextAttack = 11f };

        new TfWeaponPrediction(Scripts(), Beggars(player), items: null).Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.ReloadMode, player.PlayerNetworked.NextAttack, weapon.Weapon.NextPrimaryAttack).ShouldBe((mode, nextAttack, nextAttack));
    }

    /// <summary>
    /// A full clip still loads (`CanOverload`, `tf_weaponbase.cpp:1816`, `:2067-2075`): the misfire that ends it is the server's
    /// (`tf_weapon_rocketlauncher.cpp:251-280`), so the client's clip stays full and its load goes round again.
    /// </summary>
    [Test]
    public void Run_ABeggarsBazookaHeldPastItsClip_GoesOnLoading()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: 4);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 2 };

        new TfWeaponPrediction(Scripts(), Beggars(player), items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.WeaponLocal.FiringWholeClip).ShouldBe((4, false));
        weapon.Weapon.ReloadMode.ShouldBeOneOf(1, 2);
    }

    /// <summary>The Classic's zoom (`:1807-1830`) does not aim, and waits three tenths of a second with the shot's time left alone.</summary>
    [Test]
    public void Run_AClassicPressingAttack2_ZoomsWithoutAiming()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper("CTFSniperRifleClassic");

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        player.Conditions.ShouldBe(new PlayerConditions(Zoomed, 0, 0, 0, 0));
        (player.PlayerNetworked.Fov, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack).ShouldBe((20, 0f, 10.3f));
    }
}
