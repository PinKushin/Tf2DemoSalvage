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

    /// <summary>
    /// A condition a weapon wrote is his prediction's: the next restore of the packet's state takes it back, as it takes back his ammo
    /// (`DEFINE_PRED_FIELD( m_nPlayerCond, …, FTYPEDESC_INSENDTABLE )`, `tf_player_shared.cpp:446`).
    /// </summary>
    [Test]
    public void Conditions_OnThePlayer_AreHisPredictedField()
    {
        (_, ClientEntity player, _, _) = Build("CTFRevolver", reloadsSingly: false);
        PlayerSent packet = player.PlayerNetworked;
        player.Conditions = default(PlayerConditions).With(PlayerConditions.Aiming, set: true);

        player.PlayerNetworked.Conditions.Has(PlayerConditions.Aiming).ShouldBeTrue();
        player.PlayerNetworked = packet;
        player.Conditions.ShouldBe(default);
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
}
