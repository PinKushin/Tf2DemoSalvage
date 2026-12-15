using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests.Prediction;

/// <summary>
/// What `CPrediction::RunCommand` does to the local player's weapon (B862 layer 2c): `UpdateButtonState`
/// (`baseplayer_shared.cpp:752-765`), `CTFWeaponBase::ItemBusyFrame` (`tf_weaponbase.cpp:2377-2438`) and `ItemPostFrame`
/// (`:2443-2497`) over `CBaseCombatWeapon::ItemPostFrame` (`basecombatweapon_shared.cpp:1692-1821`), reloading
/// (`ReloadSingly` `:1935-2095`, `DefaultReload` `:2195-2243`, `SetReloadTimer` `:2266-2345`, `CheckReload`
/// `basecombatweapon_shared.cpp:2140-2192`, `CTFScatterGun::FinishReload` `tf_weapon_shotgun.cpp:414-428`) and
/// `WeaponIdle` (`tf_weaponbase.cpp:2758-2796`). Every expected value is traced through those bodies by hand.
/// </summary>
[TestFixture]
public sealed class TfWeaponPredictionConformanceTests
{
    private const int Player = 1, WeaponIndex = 10, OtherWeapon = 11, ViewModel = 20;
    private const int InAttack = 1 << 0, InAttack2 = 1 << 11;
    private const int PrimaryAmmo = 1;
    private const int Idle = 1, ReloadStart = 3, ReloadLoop = 4, ReloadFinish = 5;

    private static readonly Dictionary<string, (int Sequence, float Duration)> Sequences = new()
    {
        ["ACT_VM_IDLE"] = (Idle, 2f),
        ["ACT_RELOAD_START"] = (ReloadStart, 0.5f),
        ["ACT_VM_RELOAD"] = (ReloadLoop, 0.25f),
        ["ACT_RELOAD_FINISH"] = (ReloadFinish, 0.5f),
    };

    [Test]
    public void Run_AnyCommand_UpdatesTheButtonStateFromTheLastCommands()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        player.PlayerLocal.ShouldBe(new PlayerHeld(Buttons: InAttack2, ButtonLast: InAttack, ButtonPressed: InAttack2, ButtonReleased: InAttack));
    }

    [Test]
    public void Run_AShotgunShortOfItsClip_StartsAReloadOnTheStartAnimationsLength()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CTFShotgun_Soldier", reloadsSingly: true);

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ReloadMode.ShouldBe(1);
        weapon.Weapon.NextPrimaryAttack.ShouldBe(10.5f);
        weapon.Weapon.TimeWeaponIdle.ShouldBe(10.5f);
        weapon.Weapon.Clip1.ShouldBe(2);
        weapon.Sequence.ShouldBe(ReloadStart);
        viewModel.Sequence.ShouldBe(ReloadStart);
        player.PlayerNetworked.NextAttack.ShouldBe(10.5f);
        player.PlayerNetworked.Ammo[PrimaryAmmo].ShouldBe(32);

        // On the entity, where a host's checkpoint copies them (`tf_weaponbase.cpp:1991`, `basecombatweapon_shared.cpp:2402-2403`).
        weapon.WeaponUnpredicted.ShouldBe(new WeaponUnpredicted(ReloadStartClipAmount: 2, IdealActivity: SharedActivities.IndexOf("ACT_RELOAD_START"), IdealSequence: ReloadStart));

        // `CTFPlayer::ItemPostFrame` restores the buttons the autoreload's IN_RELOAD was added to.
        player.PlayerLocal.Buttons.ShouldBe(0);
    }

    [Test]
    public void Run_ThreeCommandsOfAReloadingShotgun_LoadOneShellAndLoopAgain()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime: true);
        prediction.Run(list, Command(10.5f, 0), firstTime: true);
        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, weapon.Sequence).ShouldBe((2, 10.75f, ReloadLoop));

        // CONTINUE loads a shell, goes back to RELOADING, and `ReloadSinglyPostFrame` runs that at once.
        prediction.Run(list, Command(10.75f, 0), firstTime: true);
        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((3, 31));
        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, player.PlayerNetworked.NextAttack).ShouldBe((2, 11f, 11f));
    }

    [Test]
    public void Run_TheLastShellOfAShotgun_FinishesAndReturnsToStart()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { Clip1 = 5, ReloadMode = 2, TimeWeaponIdle = 10f, NextPrimaryAttack = 10f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((6, 31));
        (weapon.Weapon.ReloadMode, weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((0, ReloadFinish, 10.5f));
    }

    [Test]
    public void Run_AnSmgReload_WaitsTheAnimationLessAFifthThenFillsTheClip()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFSMG", reloadsSingly: false, clip: 0, ammo: 75);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime: true);
        float done = 10f + Math.Max(0.25f - 0.2f, 0.00001f);
        (weapon.WeaponLocal.InReload, weapon.Weapon.Clip1, player.PlayerNetworked.NextAttack, weapon.Weapon.NextPrimaryAttack).ShouldBe((true, 0, done, done));

        prediction.Run(list, Command(done, 0), firstTime: true);
        (weapon.WeaponLocal.InReload, weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((false, 25, 50));
    }

    [TestCase("CTFScatterGun", 26)]
    [TestCase("CTFShotgun_Soldier", 27)]
    public void Run_AClipReloadFinishing_TakesWhatTheClassTakes(string className, int ammoAfter)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 1);
        weapon.WeaponLocal = weapon.WeaponLocal with { InReload = true };
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 10f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        // The scattergun "takes a whole clip worth of ammo to reload, causing us to lose whatever was chambered".
        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((6, ammoAfter));
    }

    [Test]
    public void Run_AttackDuringASingleReload_AbortsItInTheBusyFrame()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1, ReloadPriorNextFire = 9f, NextPrimaryAttack = 11f };
        player.PlayerNetworked = player.PlayerNetworked with { NextAttack = 11f };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle).ShouldBe((0, 10f, 15f));
        player.PlayerNetworked.NextAttack.ShouldBe(10f);
    }

    [Test]
    public void Run_AFullWeaponPastItsIdleTime_SendsTheIdleAnimation()
    {
        (ClientEntityList list, _, ClientEntity weapon, ClientEntity viewModel) = Build("CTFShotgun_Soldier", reloadsSingly: true, clip: 6);
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Sequence, viewModel.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((Idle, Idle, 12f));
    }

    public enum Refusal
    {
        PrimaryAttack,
        Switch,
        Inspect,
        EffectBarOnAnotherWeapon,
        Dead,
        UnsupportedClass,
    }

    [TestCase(Refusal.PrimaryAttack)]
    [TestCase(Refusal.Switch)]
    [TestCase(Refusal.Inspect)]
    [TestCase(Refusal.EffectBarOnAnotherWeapon)]
    [TestCase(Refusal.Dead)]
    [TestCase(Refusal.UnsupportedClass)]
    public void Run_ACommandReachingAPathNotPorted_ChangesNoWeaponButMovesTheButtons(Refusal refusal)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) =
            Build(refusal == Refusal.UnsupportedClass ? "CTFRocketLauncher" : "CTFShotgun_Soldier", reloadsSingly: true);
        int buttons = 0, select = 0;
        switch (refusal)
        {
            case Refusal.PrimaryAttack:
                buttons = InAttack;
                break;
            case Refusal.Switch:
                select = OtherWeapon;
                break;
            case Refusal.Inspect:
                weapon.InspectStage = 0;
                break;
            case Refusal.EffectBarOnAnotherWeapon:
                ClientEntity other = list.Get(OtherWeapon)!;
                other.Weapon = other.Weapon with { EffectBarRegenTime = 20f };
                break;
            case Refusal.Dead:
                player.LifeState = 2;
                break;
            default:
                break;
        }

        WeaponSent before = weapon.Weapon;
        WeaponHeld localBefore = weapon.WeaponLocal;
        PlayerSent playerBefore = player.PlayerNetworked;

        Prediction().Run(list, Command(10f, buttons, select), firstTime: true);

        // An attack's refusal comes after `m_fFireDuration` has grown, so the held copy is the one a partial commit moves.
        weapon.Weapon.ShouldBe(before);
        weapon.WeaponLocal.ShouldBe(localBefore);
        player.PlayerNetworked.ShouldBe(playerBefore);
        (weapon.Sequence, viewModel.Sequence).ShouldBe((0, 0));
        player.PlayerLocal.Buttons.ShouldBe(buttons);
    }

    private static TfWeaponPrediction Prediction() => new(Scripts(), hooks: null, items: null);

    private static TfWeaponData Scripts()
    {
        static byte[] Script(int clip) => Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "clip_size" "{{clip}}"
                "primary_ammo" "TF_AMMO_PRIMARY"
                "secondary_ammo" "None"
                "TimeIdle" "5"
                "TimeReloadStart" "0.1"
                "TimeReload" "0.5"
            }
            """);

        Dictionary<string, byte[]> files = new()
        {
            ["scripts/tf_weapon_shotgun_soldier.txt"] = Script(6),
            ["scripts/tf_weapon_scattergun.txt"] = Script(6),
            ["scripts/tf_weapon_rocketlauncher.txt"] = Script(4),
            ["scripts/tf_weapon_smg.txt"] = Script(25),
        };
        return new TfWeaponData(files.GetValueOrDefault);
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) Build(
        string className, bool reloadsSingly, int clip = 2, int ammo = 32)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Player, ClientPredicts = true };

        ClientEntity player = list.Create(Player);
        player.PlayerClass = 3;
        player.ActiveWeapon = WeaponIndex;
        AmmoCounts counts = default;
        counts[PrimaryAmmo] = ammo;
        player.PlayerNetworked = new PlayerSent(0f, counts);

        ClientEntity weapon = list.Create(WeaponIndex);
        weapon.IsTfWeapon = true;
        weapon.WeaponOwner = Player;
        weapon.Item = new SceneItem(WeaponIndex, className, null, new EconAttributeWire([], [], HasValidItemId: true), IsWeapon: true);
        weapon.Weapon = default(WeaponSent) with { Clip1 = clip, Clip2 = -1, PrimaryAmmoType = PrimaryAmmo, SecondaryAmmoType = -1 };
        weapon.WeaponLocal = default(WeaponHeld) with { CurrentSeed = -1, ReloadsSingly = reloadsSingly };

        ClientEntity other = list.Create(OtherWeapon);
        other.IsTfWeapon = true;
        other.WeaponOwner = Player;

        ClientEntity viewModel = list.Create(ViewModel, animating: true);
        viewModel.ViewModelOwner = Player;
        viewModel.ViewModelSlot = 0;
        viewModel.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null)
        {
            SelectWeightedSequence = (activity, _, _) => Sequences.TryGetValue(activity, out (int Sequence, float Duration) found) ? found.Sequence : -1,
            FindTransitionSequence = (_, to) => to,
            SequenceDuration = (sequence, _) => Sequences.Values.FirstOrDefault(entry => entry.Sequence == sequence).Duration,
            ActivityTotalWeight = _ => 1,
        };
        return (list, player, weapon, viewModel);
    }

    private static PredictedCommand Command(float now, int buttons, int select = 0) =>
        new(now, default, Command: new UserCommand(5, 5, 0f, 0f, 0f, 0f, 0f, 0f, (uint)buttons, 0, select, 0, 0, 0, 0));
}
