using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The minigun's and the flamethrower's own sounds (B1023): what `CTFMinigun::WeaponSoundUpdate` (`tf_weapon_minigun.cpp:1381-1515`) and
/// `CTFFlameThrower`'s `StartFlame`, `StopFlame` and `StartPilotLight` (`tf_weapon_flamethrower.cpp:2183-2520`) start and destroy, and the
/// ramps `CSoundEnvelopeController` runs on them (`soundenvelope.cpp`).
/// </summary>
/// <remarks>The weapon scripts name the slots: `special1` the wind-up or the fire loop, `special2` the wind-down or the pilot light, and so on.</remarks>
public sealed class WeaponSoundsConformanceTests
{
    private const int Local = 1, Holder = 2, Weapon = 10;
    private const int Idle = 0, Starting = 1, Firing = 2, Spinning = 3, DryFire = 4;
    private const int FlameFiring = 2, FlameSecondary = 3;
    private const float Interval = 0.015f;

    /// <remarks>Each state's sound destroys the one before it (`:1384-1438`, `:1475-1484`).</remarks>
    [Test]
    public void Minigun_WoundFiredSpunAndDry_PlaysEachStatesSoundAlone()
    {
        Client client = new(minigun: true);

        client.Frame(Idle);
        client.Heard.ShouldBeEmpty("the control: an idle gun at rest is silent");
        client.Frame(Starting);
        client.Heard.ShouldBe(["+special1"]);
        client.Frame(Firing);
        client.Heard.ShouldBe(["-special1", "+double_shot"]);
        client.Frame(Firing);
        client.Heard.ShouldBeEmpty("the same sound plays on");
        client.Gun.CritShot = true;
        client.Frame(Firing);
        client.Heard.ShouldBe(["-double_shot", "+burst"]);
        client.Frame(Spinning);
        client.Heard.ShouldBe(["-burst", "+special3"]);
        client.Frame(DryFire);
        client.Heard.ShouldBe(["-special3", "+empty"]);
    }

    /// <remarks>Idle with the barrel turning is the wind-down, which ends as `UpdateBarrelMovement` brings it to rest (`:1110-1114`).</remarks>
    [Test]
    public void Minigun_LetGo_WindsDownUntilTheBarrelRests()
    {
        Client client = new(minigun: true);
        client.Frame(Firing);
        client.Gun.Barrel = new BarrelSpin(20f, 0.15f, 0f);

        client.Frame(Idle);
        client.Heard.ShouldBe(["-double_shot", "+special2"]);
        client.Gun.Barrel.Target.ShouldBe(0f);

        client.List.StandardBlendingRules(Interval);
        client.List.WeaponSounds.Playing.ShouldHaveSingleItem("the control: 0.1 a frame leaves it turning");
        client.List.StandardBlendingRules(Interval);

        client.Heard.ShouldBe(["-double_shot", "+special2", "-special2"]);
    }

    /// <remarks>The Tomislav: no spinning or wind-down loop, but the stop-firing sound from firing (`:1134-1143`), which idling keeps (`:1388-1393`).</remarks>
    [Test]
    public void Minigun_WithNoSpinSounds_EndsItsFireWithTheStopSoundAndKeepsIt()
    {
        Client client = new(minigun: true, hooked: "minigun_no_spin_sounds");
        client.Frame(Firing);

        client.Frame(Spinning);
        client.Heard.ShouldBe(["-double_shot", "+special2"]);
        client.Frame(Idle);
        client.Heard.ShouldBeEmpty();
    }

    /// <remarks>
    /// The local player's predicted `WindDown` from firing (`:858-863`), before any packet says so: a gun with no spin sounds ends on the stop
    /// sound, which its idle state then keeps, one with them on the wind-down its state asks for. Wound down from spinning, neither says more.
    /// </remarks>
    [TestCase(true, true, "-double_shot +special2")]
    [TestCase(true, false, "")]
    [TestCase(false, true, "-double_shot +special2")]
    [TestCase(false, false, "-special3 +special2")]
    public void WindBarrel_ToRest_StopsTheFireWithItsOwnSound(bool silent, bool firing, string heard)
    {
        Client client = new(minigun: true, Local, silent ? "minigun_no_spin_sounds" : null);
        client.Frame(Firing);
        client.Gun.Barrel = new BarrelSpin(20f, 1f, 1f);
        client.Frame(firing ? Firing : Spinning);
        client.Frame(firing ? Firing : Spinning);

        client.Gun.Weapon.WeaponState = Idle;
        client.List.WindBarrel(client.Gun, 0f, stopsFiring: firing);

        string.Join(' ', client.Heard).ShouldBe(heard);
        client.Gun.Barrel.Target.ShouldBe(0f);
    }

    /// <remarks>`WeaponSoundUpdate` has no first-time guard, and a wind-up run again finds its sound already playing.</remarks>
    [Test]
    public void WindBarrel_UpTwice_StartsItsSoundOnce()
    {
        Client client = new(minigun: true, Local);
        client.Frame(Idle);
        client.Gun.Weapon.WeaponState = Starting;

        client.List.WindBarrel(client.Gun, 1f, stopsFiring: false);
        client.List.WindBarrel(client.Gun, 1f, stopsFiring: false);

        client.Heard.ShouldBe(["+special1"]);
    }

    /// <remarks>
    /// `OnAddSodaPopperHype` and `OnRemoveSodaPopperHype` (`tf_player_shared.cpp:7619-7637`), as the packet brings the condition and takes it:
    /// his own ears alone.
    /// </remarks>
    [TestCase(Local, "DisciplineDevice.PowerUp", "DisciplineDevice.PowerDown")]
    [TestCase(Holder, null, null)]
    public void OnDataChanged_TheHypeComingAndGoing_IsHeardByHimAlone(int player, string? up, string? down)
    {
        Client client = new(minigun: false, player);
        client.Frame(Idle);
        client.Owner.DataChangeEventQueued = true;
        client.Owner.Conditions = Conditions(PlayerConditions.SodaPopperHype);
        client.Frame(Idle);
        client.List.OwnSounds.ShouldBe(up is null ? [] : [new OwnSound(player, string.Empty, up)]);

        client.Owner.DataChangeEventQueued = true;
        client.Frame(Idle);
        client.List.OwnSounds.ShouldBeEmpty("the control: it lasts");

        client.Owner.DataChangeEventQueued = true;
        client.Owner.Conditions = default;
        client.Frame(Idle);
        client.List.OwnSounds.ShouldBe(down is null ? [] : [new OwnSound(player, string.Empty, down)]);
    }

    /// <remarks>`RemapValClamped( 0.5, 1.5, 0.5, 80, 120 )` under haste: 120, over 0.3 s on a sound already playing (`:1449-1473`).</remarks>
    [Test]
    public void Minigun_UnderHaste_RampsItsPitchTo120()
    {
        Client client = new(minigun: true);
        client.Frame(Firing);
        client.List.WeaponSounds.Playing[0].Pitch.ShouldBe(100);

        client.Owner.Conditions = Conditions(91);
        client.Frame(Firing);
        client.Frame(Firing, seconds: 0.15f);
        client.List.WeaponSounds.Playing[0].Pitch.ShouldBe(110);
        client.Frame(Firing, seconds: 0.2f);
        client.List.WeaponSounds.Playing[0].Pitch.ShouldBe(120);

        // The rune gone, the pitch asked for is 1 and not 100 (`:1438`): it ramps to 1%.
        client.Owner.Conditions = default;
        client.Frame(Firing);
        client.Frame(Firing, seconds: 0.3f);
        client.List.WeaponSounds.Playing[0].Pitch.ShouldBe(1);
    }

    /// <remarks>
    /// `flPitch /= 1.65` (`:1446-1449`) of a usual rate's 1 is 0.606, sent as the integer 0; of haste's 120, 72. The sound begins again as the
    /// drain does, at `Play`'s 100 until the next `SystemUpdate`.
    /// </remarks>
    [TestCase(false, 0)]
    [TestCase(true, 72)]
    public void Minigun_FiredOnRage_BeginsAgainAtItsLoweredPitch(bool haste, int pitch)
    {
        Client client = new(minigun: true, Local);
        client.Owner.Conditions = haste ? Conditions(91) : default;
        client.Frame(Firing);
        client.Gun.FiresOnRage = true;

        client.Frame(Firing);

        client.Heard.ShouldBe(["-double_shot", "+double_shot"]);
        client.List.WeaponSounds.Playing[0].Pitch.ShouldBe(pitch);
    }

    /// <remarks>`OnDataChanged` (`:1124-1145`) asks nothing but the state: not whether he lives, nor whether it is in his hands. The server's idle ends it.</remarks>
    [TestCase(0, 2)]
    [TestCase(125, 1)]
    public void Minigun_ItsHolderDeadOrItHolstered_SoundsOnUntilItsStateIsIdle(int health, int held)
    {
        Client client = new(minigun: true);
        client.Frame(Firing);
        client.Owner.Health = health;
        client.Gun.Weapon.State = held;

        client.Frame(Firing);
        client.Heard.ShouldBeEmpty();
        client.List.WeaponSounds.Playing.ShouldHaveSingleItem();
        client.Effects.ShouldAllBe(static one => !one.Stopped);

        client.Frame(Idle);
        client.Heard.ShouldBe(["-double_shot"]);
        client.Effects.ShouldAllBe(static one => one.Stopped);
    }

    /// <remarks>`SetDormant` (`:1168-1190`) stops the effects and asks for the sound again, which plays on: no holster or death ends it but the state.</remarks>
    [Test]
    public void Minigun_OutOfSight_FlashesNoMoreAndSoundsOn()
    {
        Client client = new(minigun: true);
        client.Frame(Firing);

        client.Gun.Minigun!.Dormant(client.List, client.Gun);

        client.Effects.ShouldAllBe(static one => one.Stopped);
        client.List.WeaponSounds.Playing.ShouldHaveSingleItem();
        client.Frame(Idle);
        client.List.WeaponSounds.Playing.ShouldBeEmpty("the control: the state ends it");
    }

    /// <summary>A checkpoint's copy holds a flame's crossfade where it had got to (D270), and each plays on as the other.</summary>
    [Test]
    public void Checkpoint_MidwayThroughAFlame_HoldsItsRamps()
    {
        Client client = new(minigun: false);
        client.Frame(FlameFiring);
        client.Frame(FlameFiring, seconds: 1.75f);

        ClientEntityList copy = StateCopy.Of(client.List, new HashSet<object>(), null, out _);
        client.Frame(FlameFiring, seconds: 0.875f);

        copy.WeaponSounds.Playing.Select(static patch => patch.Volume).ShouldBe([0.5f, 0.5f]);
        copy.Get(Weapon)!.DataChangeEventQueued = true;
        copy.ProcessOnDataChangedEvents(client.CurTime);
        copy.WeaponSounds.Playing.Select(static patch => (patch.Slot, patch.Volume)).ShouldBe(
            client.List.WeaponSounds.Playing.Select(static patch => (patch.Slot, patch.Volume)));
        client.Volumes.ShouldBe([0.25f, 0.75f]);
    }

    /// <remarks>`WeaponReset` and `UpdateOnRemove` destroy it (`:149-153`, `:1149-1155`).</remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Minigun_ResetOrRemoved_IsSilent(bool removed)
    {
        Client client = new(minigun: true);
        client.Frame(Firing);

        if (removed)
        {
            client.List.Remove(Weapon);
        }
        else
        {
            client.Gun.ResetParity = true;
            client.Frame(Idle);
        }

        client.List.WeaponSounds.Playing.ShouldBeEmpty();
    }

    /// <remarks>
    /// `:2344-2401`: the start sound fades out as the loop fades in, 3.5 s; the pilot light goes, and comes back with the wind-down as it ends
    /// (`:2445-2520`).
    /// </remarks>
    [Test]
    public void Flamethrower_AFlame_CrossfadesItsStartIntoItsLoop()
    {
        Client client = new(minigun: false);
        client.Frame(Idle);
        client.Heard.ShouldBe(["+special2"], "the pilot light");
        client.Frame(FlameFiring);
        client.Heard.ShouldBe(["-special2", "+single_shot", "+special1"]);
        client.Volumes.ShouldBe([1f, 0f]);

        client.Frame(FlameFiring, seconds: 1.75f);
        client.Volumes.ShouldBe([0.5f, 0.5f]);
        client.Frame(FlameFiring, seconds: 2f);
        client.Volumes.ShouldBe([0f, 1f]);

        client.Frame(Idle);
        client.Heard.ShouldBe(["!special3", "-special1", "-single_shot", "+special2"]);
    }

    /// <remarks>"Set crossfade time to zero so we skip the start sound and go to the loop immediately" (`:2349-2356`), with no wind-down.</remarks>
    [Test]
    public void Flamethrower_ACritBegins_TakesTheCritLoopAtOnce()
    {
        Client client = new(minigun: false);
        client.Frame(FlameFiring);
        client.Gun.CritFire = true;

        client.Frame(FlameFiring);

        client.Heard.ShouldBe(["-special1", "-single_shot", "+burst"]);
        client.Volumes.ShouldBe([1f]);
    }

    /// <remarks>
    /// `:2403-2425`, and `StopHitSound` writes `m_bHitTarget` itself (`:2431-2440`): a flame that ends on a target and begins again hears no
    /// hit until the server sends true again.
    /// </remarks>
    [Test]
    public void Flamethrower_OnATarget_PlaysTheHitLoopUntilItIsStopped()
    {
        Client client = new(minigun: false);
        client.Frame(FlameFiring);
        client.Gun.HitTarget = true;
        client.Frame(FlameFiring);
        client.Heard.ShouldBe(["+Weapon_FlameThrower.FireHit"]);

        client.Frame(Idle);
        client.Heard.ShouldContain("-Weapon_FlameThrower.FireHit");
        client.Frame(FlameFiring);
        client.Heard.ShouldNotContain("+Weapon_FlameThrower.FireHit", "the client cleared it");

        client.Gun.HitTarget = true;
        client.Frame(FlameFiring);
        client.Heard.ShouldBe(["+Weapon_FlameThrower.FireHit"]);
    }

    /// <remarks>Another player's airblast sounds on each update that has it (`:2200-2206`, `:2332-2342`); the local player's is his prediction's.</remarks>
    [TestCase(Holder, "!double_shot")]
    [TestCase(Local, null)]
    public void Flamethrower_AnAirblast_SoundsForAnotherPlayer(int owner, string? heard)
    {
        Client client = new(minigun: false, owner);

        client.Frame(FlameSecondary);

        client.Heard.ShouldBe(heard is null ? [] : [heard]);
    }

    /// <remarks>`IsCarrierAlive` is his health (`c_basecombatweapon.cpp:187-193`), so one who has died by his flags alone burns on.</remarks>
    [Test]
    public void Flamethrower_ItsHolderDeadByHisFlagsAlone_BurnsOn()
    {
        Client client = new(minigun: false);
        client.Owner.DeadFlag = true;

        client.Frame(FlameFiring);

        client.List.WeaponSounds.Playing.Count.ShouldBe(2);
    }

    /// <remarks>`IsCarrierAlive()` and `WeaponState() == WEAPON_IS_ACTIVE` (`:2198`), and `SetDormant` (`:2291-2307`).</remarks>
    [TestCase("dead")]
    [TestCase("holstered")]
    [TestCase("dormant")]
    [TestCase("removed")]
    public void Flamethrower_ItsOwnerGone_IsSilent(string how)
    {
        Client client = new(minigun: false);
        client.Frame(FlameFiring);
        client.List.WeaponSounds.Playing.Count.ShouldBe(2, "the control: it burns");

        switch (how)
        {
            case "dead":
                client.Owner.Health = 0;
                break;
            case "holstered":
                client.Gun.Weapon.State = 1;
                break;
            case "dormant":
                client.Gun.Flamethrower!.Dormant(client.List, client.Gun);
                break;
            default:
                client.List.Remove(Weapon);
                break;
        }

        if (how is "dead" or "holstered")
        {
            client.Frame(FlameFiring);
        }

        client.List.WeaponSounds.Playing.ShouldBeEmpty();
    }

    /// <remarks>The local player's empty tank stops it whatever his state says (`:2193-2198`); from 60 in 100 his loop is at 140 with the hard hit (`:2220-2270`).</remarks>
    [Test]
    public void Flamethrower_TheLocalPlayers_ReadsHisAmmoAndHisAim()
    {
        Client client = new(minigun: false, Local);
        client.Gun.Weapon.PrimaryAmmoType = 1;
        client.Frame(FlameFiring);
        client.List.WeaponSounds.Playing.ShouldBeEmpty("no ammo");

        AmmoCounts full = default;
        full[1] = 200;
        client.Owner.PlayerNetworked = client.Owner.PlayerNetworked with { Ammo = full };
        client.Frame(FlameFiring);
        client.Gun.Flames = (1, 1);
        client.Frame(FlameFiring);
        client.Heard.ShouldBe(["+Weapon_FlameThrower.FireHitHard"]);
        client.Frame(FlameFiring, seconds: 0.2f);
        client.List.WeaponSounds.Playing.Single(static one => one.Slot == "special1").Pitch.ShouldBe(140);

        // Taken in hand again, `Deploy` forgets the ratio (`:2152`), so the same one is heard again.
        client.Gun.Weapon.State = 1;
        client.Frame(Idle);
        client.Gun.Weapon.State = 2;
        client.Frame(FlameFiring);
        client.Heard.ShouldContain("+Weapon_FlameThrower.FireHitHard");

        client.Gun.Flames = (0, 0);
        client.Frame(FlameFiring);
        client.Heard.ShouldBe(["-Weapon_FlameThrower.FireHitHard"]);
    }

    /// <remarks>
    /// The full Mmmph (`:2272-2284`), the local player's: made at 100 rage, stopped below. An update whose aim is newly low returns before it
    /// (`:2253`).
    /// </remarks>
    [Test]
    public void Flamethrower_FullOfRage_GlowsAfterTheUpdateItsAimIsLow()
    {
        Client client = new(minigun: false, Local, hooked: "set_buff_type");
        AmmoCounts full = default;
        full[1] = 200;
        client.Gun.Weapon.PrimaryAmmoType = 1;
        client.Owner.PlayerNetworked = client.Owner.PlayerNetworked with { Ammo = full };
        client.Owner.RageMeter = 100f;
        client.Gun.Team = 3;
        IEnumerable<bool> Glows() => client.Effects.Where(static one => one.System == "medicgun_invulnstatus_fullcharge_blue").Select(static one => one.Stopped);

        client.Frame(FlameFiring);
        Glows().ShouldBeEmpty();
        client.Frame(FlameFiring);
        Glows().ShouldBe([false, false]);

        client.Owner.RageMeter = 99f;
        client.Frame(FlameFiring);
        Glows().ShouldBe([true, true]);
    }

    /// <remarks>`FlameEffectName` and `FlameCritEffectName` (`:2550-2612`): the Halloween flame before the weapon's mode.</remarks>
    [TestCase(1, false, false, "drg_phlo_stream_new_flame")]
    [TestCase(1, true, false, "drg_phlo_stream_crit_new_flame")]
    [TestCase(2, false, false, "flamethrower_giant_mvm_new_flame")]
    [TestCase(2, true, false, "flamethrower_crit_giant_mvm_new_flame")]
    [TestCase(3, false, false, "flamethrower_rainbow_new_flame")]
    [TestCase(3, true, false, "flamethrower_rainbow_new_flame")]
    [TestCase(3, false, true, "flamethrower_halloween_new_flame")]
    [TestCase(1, true, true, "flamethrower_halloween_crit_blue_new_flame")]
    public void Flamethrower_OfAnotherKind_BurnsItsOwnFlame(int mode, bool crit, bool halloween, string system)
    {
        Client client = new(minigun: false, hooked: "set_weapon_mode", answer: mode);
        client.Owner.Team = 3;
        client.Gun.CritFire = crit;
        client.Gun.HalloweenFlame = halloween;

        client.Frame(FlameFiring);

        client.Effects.Select(static one => one.System).ShouldBe([system, system]);
    }

    /// <remarks>
    /// `HandleBrassEffect` and `HandleMuzzleEffect` (`tf_weapon_minigun.cpp:1304-1330`): made once as it fires, on the world weapon's own
    /// attachments and on the view model's, and stopped as it no longer does.
    /// </remarks>
    [Test]
    public void Minigun_WhileItFires_FlashesAndThrowsBrass()
    {
        Client client = new(minigun: true);
        client.Frame(Starting);
        client.Effects.ShouldBeEmpty("the control: winding up");

        client.Frame(Firing);
        client.Frame(Firing);
        client.Effects.ShouldBe(
        [
            ("eject_minigunbrass", "eject_brass", null, false), ("eject_minigunbrass", null, "eject_brass", false),
            ("muzzle_minigun_constant", "muzzle", null, false), ("muzzle_minigun_constant", null, "muzzle", false),
        ]);

        client.Frame(Spinning);
        client.Effects.ShouldAllBe(static one => one.Stopped);
    }

    /// <remarks>`GetParticleEffectName` (`tf_weapon_flamethrower.cpp:2617-2645`): by the holder's water, crit and team; stopped with the flame.</remarks>
    [TestCase(2, false, 0, "new_flame")]
    [TestCase(2, true, 0, "new_flame_crit_red")]
    [TestCase(3, true, 2, "new_flame_crit_blue")]
    [TestCase(3, true, 3, "flamethrower_underwater")]
    public void Flamethrower_AFlame_BurnsAsItsHolderStands(int team, bool crit, int water, string system)
    {
        Client client = new(minigun: false);
        client.Owner.Team = team;
        client.Owner.WaterLevel = water;
        client.Gun.CritFire = crit;

        client.Frame(FlameFiring);
        client.Frame(FlameFiring);
        client.Effects.ShouldBe([(system, "muzzle", null, false), (system, null, "muzzle", false)]);

        client.Frame(Idle);
        client.Effects.ShouldAllBe(static one => one.Stopped);
    }

    /// <remarks>`StartFlame`'s "pyro_blast" (`:2332-2342`), which nothing stops; the local player's from his prediction, which ends his flame (`:975-981`).</remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Flamethrower_AnAirblast_IsDrawnAtItsMuzzle(bool own)
    {
        Client client = new(minigun: false, own ? Local : Holder);

        if (own)
        {
            client.List.AddOwnSound(new OwnSound(Weapon, "double_shot") { FromWeapon = true });
        }

        client.Frame(FlameSecondary);
        client.Frame(Idle);

        client.Effects.ShouldBe([("pyro_blast", "muzzle", null, false), ("pyro_blast", null, "muzzle", false)]);
    }

    private static PlayerConditions Conditions(int one)
    {
        int Word(int word) => one / 32 == word ? 1 << (one % 32) : 0;

        return new PlayerConditions(Word(0), Word(1), Word(2), Word(3), Word(4));
    }

    /// <summary>A weapon, whoever holds it, and the frames its packets land on.</summary>
    private sealed class Client
    {
        private float _curtime = 100f;

        public Client(bool minigun, int owner = Holder, string? hooked = null, float answer = 1f)
        {
            List = new ClientEntityList(static _ => false)
            {
                LocalPlayer = Local,
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = hooked, Answer = answer },
            };

            foreach (int player in (int[])[Local, Holder])
            {
                ClientEntity made = List.Create(player);
                made.IsPlayer = true;
                made.IsDormant = false;
                made.Health = 125;
            }

            Gun = List.Create(Weapon);
            Gun.IsDormant = false;
            Gun.IsTfWeapon = true;
            Gun.WeaponOwner = owner;
            Gun.Weapon.State = 2;
            Gun.HasRenderHandle = true;
            Gun.IsMinigun = minigun;
            Gun.Minigun = minigun ? new ClientMinigun() : null;
            Gun.Flamethrower = minigun ? null : new ClientFlamethrower();
            Owner = List.Get(owner)!;
        }

        /// <summary>Every effect made: its system, its attachment on the world's weapon or the view model, and whether it was stopped.</summary>
        public IEnumerable<(string? System, string? InWorld, string? OnViewModel, bool Stopped)> Effects =>
            List.Particles.Created.Zip(List.Particles.CreatedStops)
                .Select(static one => (one.First.System, one.First.AttachmentName, one.First.OnViewModel?.Attachment, one.Second is not null));

        public float CurTime => _curtime;

        public ClientEntityList List { get; }

        public ClientEntity Gun { get; }

        public ClientEntity Owner { get; }

        /// <summary>This frame's acts: + a patch started, − destroyed, ! a sound emitted.</summary>
        public IEnumerable<string> Heard => List.WeaponSounds.Acts.Select(static act => act switch
        {
            { Patch: null } => "!" + act.Slot,
            { Stops: true } => "-" + (act.Patch.Slot ?? act.Patch.Script),
            _ => "+" + (act.Patch.Slot ?? act.Patch.Script),
        });

        public IEnumerable<float> Volumes => List.WeaponSounds.Playing.Select(static patch => patch.Volume);

        public void Frame(int state, float seconds = Interval)
        {
            _curtime += seconds;
            List.ForgetFiredEvents();
            Gun.Weapon.WeaponState = state;
            Gun.DataChangeEventQueued = true;
            List.ProcessOnDataChangedEvents(_curtime);
        }
    }
}
