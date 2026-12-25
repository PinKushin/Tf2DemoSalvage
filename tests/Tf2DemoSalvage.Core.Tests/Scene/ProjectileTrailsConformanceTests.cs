using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The particles each projectile's client class starts on it (B1025), through the packets and the data-change queue.
/// </summary>
/// <remarks>
/// <code>
/// tf_weaponbase_rocket.cpp:226          if ( updateType == DATA_UPDATE_CREATED || m_iCachedDeflect != GetDeflected() ) CreateTrails();
/// c_tf_projectile_rocket.cpp:48-163     smoke at "trail" (none without it, and no glow either): in water or on no team rockettrail_underwater; Halloween's
///                                       halloween_rockettrail; mini_rockets rockettrail_airstrike, and _line while BLASTJUMPING; no_self_blast_dmg
///                                       rockettrail_RocketJumper; a crit's critical_rocket_*, eyeboss_projectile. Sent back, only the glow is stopped.
/// c_tf_projectile_flare.cpp:52-108      by set_weapon_mode and team
/// c_tf_projectile_energy_ball.cpp:47    drg_cow_rockettrail_*, CP 9 and 10 the ball's colors, the team's once sent back
/// c_tf_projectile_arrow.cpp:63-210      alight at "muzzle"; a crit's glow until MOVETYPE_NONE; a healing bolt's own
/// tf_weapon_grenade_pipebomb.cpp:198    pipe and sticky; sent back, in the sender's color but for a sticky; :349 the pulse
/// tf_weapon_bat.cpp:986, tf_weapon_jar.cpp:766, :1155, tf_weapon_throwable.h:161, tf_weapon_spellbook.cpp:1766-3384 their own names
/// tf_projectile_energy_ring.cpp:338     by its owner's energy_weapon_penetration, in the gun's colors, the second first
/// </code>
/// </remarks>
public sealed class ProjectileTrailsConformanceTests
{
    private const int Owner = 1, Sender = 2, Launcher = 30, Shot = 60;
    private const int Red = 2, Blue = 3;
    private const int Tail = 4, Muzzle = 5;
    private const int Follow = 1, AtPoint = 4;

    [TestCase("CTFGrenadePipebombProjectile", 0, Red, "pipebombtrail_red")]
    [TestCase("CTFGrenadePipebombProjectile", 0, Blue, "pipebombtrail_blue")]
    [TestCase("CTFGrenadePipebombProjectile", 1, Red, "stickybombtrail_red")]
    [TestCase("CTFGrenadePipebombProjectile", 2, Blue, "stickybombtrail_blue")]
    [TestCase("CTFGrenadePipebombProjectile", 3, Blue, "pipebombtrail_blue")]
    [TestCase("CTFStunBall", 0, Red, "stunballtrail_red")]
    [TestCase("CTFBall_Ornament", 0, Blue, "stunballtrail_blue")]
    [TestCase("CTFProjectile_Jar", 0, Red, "peejar_trail_red")]
    [TestCase("CTFProjectile_JarMilk", 0, Blue, "peejar_trail_blu")]
    [TestCase("CTFProjectile_JarGas", 0, Red, "peejar_trail_red")]
    [TestCase("CTFProjectile_Cleaver", 0, Red, "peejar_trail_red_glow")]
    [TestCase("CTFProjectile_Cleaver", 0, Blue, "peejar_trail_blu_glow")]
    [TestCase("CTFProjectile_Throwable", 0, Red, "trail_basic_red")]
    [TestCase("CTFProjectile_ThrowableBreadMonster", 0, Blue, "trail_basic_blue")]
    [TestCase("CTFProjectile_SpellBats", 0, Red, "spell_batball_throw_red")]
    [TestCase("CTFProjectile_SpellMirv", 0, Red, "unusual_bubbles_green_fumes")]
    [TestCase("CTFProjectile_SpellMeteorShower", 0, Blue, "spell_fireball_small_blue")]
    [TestCase("CTFProjectile_SpellTransposeTeleport", 0, Blue, "spell_teleport_blue")]
    public void DataChanged_AThrownThingMade_StartsItsTrailOnItself(string thrown, int type, int team, string system)
    {
        Client client = new();

        client.Frame(100, thrown, team, type: type);
        client.Frame(110, thrown, team, type: type);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem("once, as it is made");
        (made.System, made.Entity, made.DamageType, made.Tick).ShouldBe((system, Shot, Follow, 100));
        made.Projectile.ShouldBe((100 * Client.Interval, Client.Place.X, Client.Place.Y, Client.Place.Z));
        client.Stops.ShouldBe([null]);
    }

    [TestCase("CTFGrenadePipebombProjectile", 0, Red, "critical_pipe_red")]
    [TestCase("CTFGrenadePipebombProjectile", 1, Blue, "critical_grenade_blue")]
    [TestCase("CTFProjectile_Jar", 0, Blue, "critical_pipe_blue")]
    [TestCase("CTFStunBall", 0, Blue, "stunballtrail_blue_crit")]
    [TestCase("CTFGrenadePipebombProjectile", 0, 0, null)]
    [TestCase("CTFStunBall", 0, 0, "stunballtrail_red_crit")]
    public void DataChanged_ACritThrown_HasItsGlowBesideItsTrail(string thrown, int type, int team, string? glow)
    {
        Client client = new();

        client.Frame(100, thrown, team, type: type, critical: true);

        client.Made.Skip(1).Select(static made => made.System).ShouldBe(glow is null ? [] : [glow]);
    }

    /// <summary>A pipe sent back is the sender's from then on, its first two stopped; a sticky keeps its color, and a jar's trail its own.</summary>
    [TestCase("CTFGrenadePipebombProjectile", 0, "pipebombtrail_blue", "critical_pipe_blue")]
    [TestCase("CTFGrenadePipebombProjectile", 1, "stickybombtrail_red", "critical_grenade_red")]
    [TestCase("CTFGrenadePipebombProjectile", 2, "stickybombtrail_blue", "critical_grenade_blue")]
    [TestCase("CTFStunBall", 0, "stunballtrail_blue", "stunballtrail_blue_crit")]
    [TestCase("CTFProjectile_Jar", 0, "peejar_trail_red", "critical_pipe_blue")]
    public void DataChanged_AThrownThingSentBack_StopsBothAndStartsTheSenders(string thrown, int type, string trail, string glow)
    {
        Client client = new();

        client.Frame(100, thrown, Red, type: type, critical: true);
        client.Frame(120, thrown, Red, type: type, critical: true, deflected: 1);
        client.Frame(130, thrown, Red, type: type, critical: true, deflected: 1);

        client.Made.Skip(2).Select(static made => (made.System, made.Tick)).ShouldBe([(trail, 120), (glow, 120)]);
        client.Stops.ShouldBe([120, 120, null, null]);
    }

    /// <summary>`m_flCreationTime` plus 0.8 s: 0.795 has not pulsed, 0.81 has, and it does once.</summary>
    [TestCase(1, Red, "stickybomb_pulse_red")]
    [TestCase(2, Blue, "stickybomb_pulse_blue")]
    [TestCase(0, Red, null)]
    public void Simulate_AStickyArms_PulsesOnce(int type, int team, string? pulse)
    {
        Client client = new();

        client.Frame(100, "CTFGrenadePipebombProjectile", team, type: type);
        client.Frame(153, "CTFGrenadePipebombProjectile", team, type: type);
        client.Made.Count.ShouldBe(1, "the control: 0.795 s is not armed");
        client.Frame(154, "CTFGrenadePipebombProjectile", team, type: type);
        client.Frame(300, "CTFGrenadePipebombProjectile", team, type: type);

        client.Made.Skip(1).Select(static made => (made.System, made.Tick, made.DamageType)).ShouldBe(pulse is null ? [] : [(pulse, 154, Follow)]);
    }

    /// <summary>
    /// `SimulateEntities`' iterator skips a dormant entity (`cliententitylist.cpp:497-510`), so a sticky that armed out of sight pulses on its
    /// first frame back.
    /// </summary>
    [Test]
    public void Simulate_AStickyThatArmsDormant_PulsesOnItsFirstFrameBack()
    {
        Client client = new();

        client.Frame(100, "CTFGrenadePipebombProjectile", Red, type: 1);
        client.Frame(120, "CTFGrenadePipebombProjectile", Red, type: 1, update: EntityUpdateType.Leave);
        client.Frame(200, "CTFGrenadePipebombProjectile", Red, type: 1, update: EntityUpdateType.Leave);
        client.List.Get(Shot).ShouldNotBeNull().IsDormant.ShouldBeTrue("the control: it left the PVS");
        client.Names.ShouldBe(["stickybombtrail_red"]);

        client.Frame(210, "CTFGrenadePipebombProjectile", Red, type: 1, update: EntityUpdateType.Enter);

        client.Made.Skip(1).Select(static made => (made.System, made.Tick)).ShouldBe([("stickybomb_pulse_red", 210)]);
    }

    /// <summary>`tf_grenadelauncher_livetime` is replicated, so the server's 0.31 s is the client's.</summary>
    [Test]
    public void Simulate_AServersOwnLiveTime_IsWhenTheStickyPulses()
    {
        ServerConVars server = new();
        server.Apply(new SetConVarMessage([new KeyValuePair<string, string>("tf_grenadelauncher_livetime", "0.31")]));
        Client client = new();
        client.List.ConVars = server;

        for (int tick = 100; tick < 200; tick++)
        {
            client.Frame(tick, "CTFGrenadePipebombProjectile", Red, type: 1);
        }

        client.Made[^1].Tick.ShouldBe(121);
    }

    /// <summary>
    /// In powerup mode: half for haste, three quarters for a king; a gun whose `sticky_arm_time` hook answers says its own. Three quarters
    /// of 0.8 in floats is a hair over 0.6, so tick 140 is just short of it.
    /// </summary>
    [TestCase(91, null, 127)]
    [TestCase(109, null, 141)]
    [TestCase(113, null, 141)]
    [TestCase(-1, null, 154)]
    [TestCase(-1, "sticky_arm_time", 167)]
    public void Simulate_AStickysLiveTime_IsItsGunsAndItsThrowersPowerups(int condition, string? attribute, int pulses)
    {
        Client client = new(hooked: attribute) { Conditions = condition < 0 ? [] : [condition] };
        client.List.GameRules = new GameRulesState(0, 0, PowerupMode: true, Exists: true);

        for (int tick = 100; tick < 200; tick++)
        {
            client.Frame(tick, "CTFGrenadePipebombProjectile", Red, type: 1);
        }

        client.Made[^1].ShouldSatisfyAllConditions(
            static made => made.System.ShouldBe("stickybomb_pulse_red"), made => made.Tick.ShouldBe(pulses));
    }

    [TestCase("CTFProjectile_Rocket", Red, null, "rockettrail")]
    [TestCase("CTFProjectile_Rocket", Blue, "no_self_blast_dmg", "rockettrail_RocketJumper")]
    [TestCase("CTFProjectile_Rocket", Blue, "mini_rockets", "rockettrail_airstrike")]
    [TestCase("CTFProjectile_Rocket", 0, "mini_rockets", "rockettrail_underwater")]
    [TestCase("CTFProjectile_SpellFireball", Blue, null, "spell_fireball_small_blue")]
    [TestCase("CTFProjectile_SpellKartOrb", Red, null, "halloween_rockettrail")]
    public void DataChanged_ARocketMade_SmokesAtItsTrail(string rocket, int team, string? attribute, string system)
    {
        Client client = new(hooked: attribute);

        client.Frame(100, rocket, team);
        client.Frame(110, rocket, team);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.System, made.DamageType, made.Attachment, made.Tick).ShouldBe((system, AtPoint, Tail, 100));
    }

    /// <summary>An Air Strike's while its owner is blast jumping: the line too.</summary>
    [Test]
    public void DataChanged_AnAirStrikesRocketFromTheAir_HasItsLine()
    {
        Client client = new(hooked: "mini_rockets") { Conditions = [81] };

        client.Frame(100, "CTFProjectile_Rocket", Red);

        client.Names.ShouldBe(["rockettrail_airstrike", "rockettrail_airstrike_line"]);
    }

    /// <summary>`MASK_WATER`: water, slime and the moving water's bit, asked where the rocket is made.</summary>
    [TestCase(0x20, "rockettrail_underwater")]
    [TestCase(0x10, "rockettrail_underwater")]
    [TestCase(0x4000, "rockettrail_underwater")]
    [TestCase(0x1, "rockettrail")]
    public void DataChanged_ARocketMadeInWater_BubblesInstead(int contents, string system)
    {
        List<(float X, float Y, float Z)> asked = [];
        Client client = new(contents: (x, y, z) =>
        {
            asked.Add((x, y, z));
            return contents;
        });

        client.Frame(100, "CTFProjectile_Rocket", Red);

        client.Names.ShouldBe([system]);
        asked.ShouldBe([Client.Place]);
    }

    /// <summary>The spell on his items, at Halloween alone, which comes before the gun's.</summary>
    [TestCase(true, true, "halloween_rockettrail")]
    [TestCase(false, true, "rockettrail_airstrike")]
    [TestCase(true, false, "rockettrail_airstrike")]
    public void DataChanged_ASpelledRocket_IsTheSpellsAtHalloweenOnly(bool halloween, bool spelled, string system)
    {
        Client client = new(hooked: "mini_rockets", halloween: halloween, spelled: spelled);
        client.List.ConVars = new ServerConVars();
        client.List.GameRules = new GameRulesState(0, 0, PowerupMode: false, Exists: true);

        client.Frame(100, "CTFProjectile_Rocket", Red);

        client.Names.ShouldBe([system]);
    }

    /// <summary>Sent back, the smoke goes on beside a second and only the glow is replaced, in the new team's color.</summary>
    [Test]
    public void DataChanged_ACritRocketSentBack_StopsItsGlowAndNotItsSmoke()
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_Rocket", Red, critical: true);
        client.Frame(120, "CTFProjectile_Rocket", Blue, critical: true, deflected: 1);

        client.Names.ShouldBe(["rockettrail", "critical_rocket_red", "rockettrail", "critical_rocket_blue"]);
        client.Made.Select(static made => made.DamageType).ShouldBe([AtPoint, Follow, AtPoint, Follow]);
        client.Stops.ShouldBe([null, 120, null, null]);
    }

    /// <summary>A model with no `trail`, a sentry gun's rocket, starts nothing, its glow included.</summary>
    [Test]
    public void DataChanged_ARocketWhoseModelHasNoTrail_StartsNothing()
    {
        Client client = new(attachments: false);

        client.Frame(100, "CTFProjectile_SentryRocket", Red, critical: true);

        client.Made.ShouldBeEmpty();
    }

    [Test]
    public void DataChanged_ACritRocketOnNoTeam_HasTheEyesGlow()
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_Rocket", 0, critical: true);

        client.Names.ShouldBe(["rockettrail_underwater", "eyeboss_projectile"]);
    }

    /// <summary>`GetFlareTrailParticleName`; the hook's answer here is 1 (the Detonator's), and 2 and 3 are the Manmelter's and Scorch Shot's.</summary>
    [TestCase(0, Red, false, "flaregun_trail_red")]
    [TestCase(1, Blue, true, "flaregun_trail_crit_blue")]
    [TestCase(2, Blue, true, "drg_manmelter_projectile")]
    [TestCase(3, Red, true, "scorchshot_trail_crit_red")]
    [TestCase(3, Blue, false, "scorchshot_trail_blue")]
    public void DataChanged_AFlareMade_BurnsAsItsGunSays(int mode, int team, bool critical, string system)
    {
        Client client = new(hooked: "set_weapon_mode", answer: mode, launcher: "CTFFlareGun");

        client.Frame(100, "CTFProjectile_Flare", team, critical: critical);
        client.Names.ShouldBe([system]);

        client.Frame(110, "CTFProjectile_Flare", team, critical: critical, deflected: 1);
        client.Names.ShouldBe([system, system], "its base's deflect");
        client.Stops.ShouldBe([110, null]);
    }

    /// <summary>The ball's own colors, then the team's; charged and not.</summary>
    [TestCase(Red, false, "drg_cow_rockettrail_normal")]
    [TestCase(Blue, false, "drg_cow_rockettrail_normal_blue")]
    [TestCase(Red, true, "drg_cow_rockettrail_charged")]
    [TestCase(Blue, true, "drg_cow_rockettrail_charged_blue")]
    public void DataChanged_AnEnergyBall_IsInItsColorsThenInTheTeams(int team, bool charged, string system)
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_EnergyBall", team, charged: charged);
        client.Frame(120, "CTFProjectile_EnergyBall", Blue, charged: charged, deflected: 1);

        client.Made[0].ShouldSatisfyAllConditions(
            made => made.System.ShouldBe(system),
            static made => made.CustomColours.ShouldBeTrue(),
            static made => made.ColourOne.ShouldBe((0.1f, 0.2f, 0.3f)),
            static made => made.ColourTwo.ShouldBe((0.4f, 0.5f, 0.6f)));
        (client.Made[1].ColourOne, client.Made[1].ColourTwo).ShouldBe(((0.345f, 0.52f, 0.635f), (0.145f, 0.427f, 0.55f)));
        client.Stops.ShouldBe([120, null]);
    }

    /// <summary>The ring takes the gun's holder's colors, its second into point 9 (`GetParticleColor( 0 )`).</summary>
    [TestCase(true, "drg_bison_projectile")]
    [TestCase(false, "drg_pomson_projectile")]
    public void DataChanged_AnEnergyRing_IsItsOwnersGunsInItsColors(bool penetrates, string system)
    {
        Client client = new(spelled: penetrates, launcher: "CTFRaygun");

        client.Frame(100, "CTFProjectile_EnergyRing", Red);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        made.System.ShouldBe(system);
        (made.ColourOne, made.ColourTwo).ShouldBe(((0.5f, 0.18f, 0.125f), (0.72f, 0.22f, 0.23f)));
    }

    /// <summary>A flaming arrow burns at its tip, and a crit glows until it stops moving; without either nothing is made.</summary>
    [Test]
    public void DataChanged_AFlamingCritArrow_BurnsAtItsTipAndGlowsUntilItStops()
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_Arrow", Blue, critical: true, alight: true);
        client.Made.Select(static made => (made.System, made.DamageType, made.Attachment))
            .ShouldBe([("flying_flaming_arrow", AtPoint, Muzzle), ("critical_rocket_blue", Follow, -1)]);

        client.Frame(110, "CTFProjectile_Arrow", Blue, critical: true, alight: true);
        client.Stops.ShouldBe([null, null], "still flying");
        client.Frame(120, "CTFProjectile_Arrow", Blue, critical: true, alight: true, moves: false);
        client.Stops.ShouldBe([null, 120]);
    }

    [TestCase("CTFProjectile_Arrow", Red)]
    [TestCase("CTFProjectile_GrapplingHook", Red)]
    [TestCase("CTFProjectile_HealingBolt", 0)]
    [TestCase("CTFProjectile_BallOfFire", Red)]
    [TestCase("CTFFlameRocket", Red)]
    public void DataChanged_AClassWithNoTrailOfItsOwn_StartsNothing(string thrown, int team)
    {
        Client client = new();

        client.Frame(100, thrown, team);

        client.Made.ShouldBeEmpty();
    }

    /// <summary>
    /// `CTFProjectile_BallOfFire` (`tf_projectile_dragons_fury.cpp:454-503`, B1032): its think asks once for the client's own, `m_vecSpawnOrigin` and
    /// `m_vecInitialVelocity`, once the interpolation has passed. Its model with no `empty` attachment, as the one TF2 sends, waits for nothing.
    /// </summary>
    [TestCase(Red, false, true, 107, "projectile_fireball")]
    [TestCase(Red, false, false, 100, "projectile_fireball")]
    [TestCase(Red, true, false, 100, "projectile_fireball_crit_red")]
    [TestCase(Blue, true, false, 100, "projectile_fireball_crit_blue")]
    public void Think_ADragonsFuryShot_AsksOnceForTheClientsOwn(int team, bool critical, bool empty, int asked, string system)
    {
        Client client = new(empty: empty) { Interpolation = 0.1f };
        List<(int Tick, ClientFireball Fireball)> made = [];

        for (int tick = 100; tick < 130; tick++)
        {
            client.List.ForgetFiredEvents();
            client.Frame(tick, "CTFProjectile_BallOfFire", team, critical: critical);
            made.AddRange(client.List.Fireballs.Select(one => (tick, one)));
        }

        made.ShouldBe([(asked, new ClientFireball(Shot, Owner, system, new Vector3(1f, 2f, 3f), new Vector3(3000f, 0f, 5f)))]);
    }

    /// <summary>The control: a rocket's think asks for none.</summary>
    [Test]
    public void Think_ARocket_AsksForNoFireball()
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_Rocket", Red);

        client.List.Fireballs.ShouldBeEmpty();
    }

    [TestCase(Red, "healshot_trail_red")]
    [TestCase(Blue, "healshot_trail_blue")]
    public void DataChanged_AHealingBolt_HasItsTrail(int team, string system)
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_HealingBolt", team);

        client.Names.ShouldBe([system]);
    }

    /// <summary>The Short Circuit's orb, again in another team's color; the lightning spell's.</summary>
    [Test]
    public void DataChanged_AnOrb_HasItsBallAndAnotherTeamsWhenTurned()
    {
        Client client = new();

        client.Frame(100, "CTFProjectile_MechanicalArmOrb", Red);
        client.Frame(110, "CTFProjectile_MechanicalArmOrb", Red);
        client.Frame(120, "CTFProjectile_MechanicalArmOrb", Blue);

        client.Names.ShouldBe(["dxhr_lightningball_parent_red", "dxhr_lightningball_parent_blue"]);
        client.Stops.ShouldBe([120, null]);
    }

    /// <summary>
    /// `CTFProjectile_MechanicalArmOrb::OnDataChanged` (`tf_weapon_mechanical_arm.cpp:895-918`) calls `CreateTrails` after the base has, on
    /// creation and for another team: two trails in water, and its glow made again.
    /// </summary>
    [Test]
    public void DataChanged_ACritOrbInWater_HasTwoTrailsAndItsGlowMadeAgain()
    {
        const int Water = 0x20;
        Client client = new(contents: static (_, _, _) => Water);

        client.Frame(100, "CTFProjectile_MechanicalArmOrb", Red, critical: true);
        client.Frame(120, "CTFProjectile_MechanicalArmOrb", Blue, critical: true);

        client.Made.Zip(client.Stops).Select(static one => (one.First.System, one.First.Tick, one.Second)).ShouldBe(
        [
            ("rockettrail_underwater", 100, null), ("critical_rocket_red", 100, 100), ("rockettrail_underwater", 100, null),
            ("critical_rocket_red", 100, 120), ("dxhr_lightningball_parent_red", 100, 120),
            ("rockettrail_underwater", 120, null), ("critical_rocket_blue", 120, null), ("dxhr_lightningball_parent_blue", 120, null),
        ]);
    }

    /// <summary>
    /// Every name a branch can give is one the map load is told of, so none is made undrawn, but a thrown bread's, which TF2 lacks too.
    /// </summary>
    [Test]
    public void Systems_EveryNameMadeHere_IsListed()
    {
        foreach (TestCaseAttribute of in typeof(ProjectileTrailsConformanceTests).GetMethods()
            .SelectMany(static method => method.GetCustomAttributes(typeof(TestCaseAttribute), false).Cast<TestCaseAttribute>()))
        {
            foreach (string name in of.Arguments.OfType<string>().Where(static one => one.Contains('_', StringComparison.Ordinal) &&
                !one.StartsWith("CTF", StringComparison.Ordinal) && !one.StartsWith("trail_basic_", StringComparison.Ordinal) && one is not ("sticky_arm_time" or "mini_rockets" or "no_self_blast_dmg")))
            {
                ProjectileTrails.Systems.ShouldContain(name);
            }
        }
    }

    /// <summary>The projectile, the player who shot it, his gun, and an enemy who may send it back.</summary>
    private sealed class Client
    {
        public const float Interval = 0.015f;

        public static readonly (float X, float Y, float Z) Place = (100f, 200f, 300f);

        private const string Model = "models/shot.mdl";

        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly bool _spelled;
        private int _made;

        public Client(
            string? hooked = null, float answer = 1f, bool halloween = false, bool spelled = false, bool attachments = true,
            string launcher = "CTFRocketLauncher", Func<float, float, float, int>? contents = null, bool empty = false)
        {
            _spelled = spelled;
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = name => attachments ? name switch { "trail" => Tail, "muzzle" => Muzzle, "empty" when empty => 1, _ => 0 } : 0,
            };
            List = new ClientEntityList(_ => true, _ => facts)
            {
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = hooked, Answer = answer, Halloween = halloween },
                PlayerAttribute = (_, name) => _spelled && name is "halloween_pumpkin_explosions" or "energy_weapon_penetration" && _spelled ? 1f : 0f,
                PointContents = contents,
            };
            ModelPrecache models = new();
            models.Apply([new StringTableEntry(1, Model, [])]);
            _table.SetClassName(1, "CTFPlayer");
            _table.SetClassName(2, launcher);
            _packets = new ClientEntityPackets(
                List,
                _ => false,
                animating: _ => true,
                models,
                protocol: 24,
                player: static state => state.ClassId == 1,
                projectile: static state => state.ClassId == 3 ? KindOf(state.ClassName!) : ProjectileKind.None,
                arrow: static state => state.ClassName switch
                {
                    "CTFProjectile_Arrow" or "CTFProjectile_HealingBolt" => ArrowFamily.Arrow,
                    "CTFProjectile_GrapplingHook" => ArrowFamily.GrapplingHook,
                    _ => ArrowFamily.None,
                },
                tfWeapon: static state => state.ClassId == 2);
        }

        public ClientEntityList List { get; }

        /// <summary>`GetInterpolationAmount( 0 )`, seconds.</summary>
        public float Interpolation { get; init; }

        /// <summary>The conditions the shooter is under.</summary>
        public IReadOnlyCollection<int> Conditions { get; init; } = [];

        public IReadOnlyList<SceneEffectDispatch> Made => [.. List.Particles.Created.Where(static made => made.Entity == Shot)];

        public IReadOnlyList<int?> Stops =>
            [.. List.Particles.Created.Zip(List.Particles.CreatedStops).Where(static one => one.First.Entity == Shot).Select(static one => one.Second)];

        public IReadOnlyList<string?> Names => [.. Made.Select(static made => made.System)];

        public void Frame(
            int tick, string thrown, int team, int type = 0, bool critical = false, int deflected = 0, bool charged = false, bool alight = false,
            bool moves = true, EntityUpdateType? update = null)
        {
            _update = update;
            _table.SetClassName(3, thrown);
            ClientFrameClock clock = new(tick * Interval, 0f, tick * Interval);
            int Word(int word) => Conditions.Where(one => one / 32 == word).Aggregate(0, static (bits, one) => bits | (1 << (one % 32)));

            if (_made == 0)
            {
                Send(clock, Of(Owner, 1, [
                    Int(0, "DT_BaseEntity", "m_iTeamNum", Red), Int(1, "DT_TFPlayerShared", "m_nPlayerCond", Word(0)),
                    Int(2, "DT_TFPlayerShared", "m_nPlayerCondEx", Word(1)), Int(3, "DT_TFPlayerShared", "m_nPlayerCondEx2", Word(2)),
                    Int(4, "DT_TFPlayerShared", "m_nPlayerCondEx3", Word(3))]));
                Send(clock, Of(Sender, 1, [Int(0, "DT_BaseEntity", "m_iTeamNum", Blue)]));
                Send(clock, Of(Launcher, 2, [Int(0, "DT_BaseCombatWeapon", "m_hOwner", Handle(Owner))]));
            }

            string table = KindOf(thrown) switch
            {
                ProjectileKind.Pipebomb => "DT_TFProjectile_Pipebomb",
                ProjectileKind.Rocket => "DT_TFBaseRocket",
                _ => "DT_TFBaseProjectile",
            };
            bool grenade = table == "DT_TFProjectile_Pipebomb";
            string crit = thrown switch
            {
                _ when grenade => "DT_TFWeaponBaseGrenadeProj",
                "CTFProjectile_Flare" => "DT_TFProjectile_Flare",
                "CTFProjectile_Arrow" => "DT_TFProjectile_Arrow",
                _ => "DT_TFProjectile_Rocket",
            };
            Send(clock, Of(Shot, 3, [
                Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                Int(1, "DT_BaseEntity", "m_nModelIndex", 1),
                Int(2, "DT_BaseEntity", "m_hOwnerEntity", Handle(Owner)),
                Int(3, "DT_BaseEntity", "movetype", moves ? 6 : 0),
                Of(4, grenade ? "DT_TFWeaponBaseGrenadeProj" : table, "m_vecOrigin", PropertyValue.FromVector(Place.X, Place.Y, Place.Z), SendPropType.Vector),
                Int(5, table, "m_hLauncher", Handle(Launcher)),
                Int(6, crit, "m_bCritical", critical ? 1 : 0),
                Int(7, grenade ? "DT_TFWeaponBaseGrenadeProj" : "DT_TFBaseRocket", "m_iDeflected", deflected),
                Int(8, "DT_TFWeaponBaseGrenadeProj", "m_hDeflectOwner", Handle(Sender)),
                Int(9, "DT_BaseGrenade", "m_hThrower", Handle(Owner)),
                Int(10, "DT_TFProjectile_Pipebomb", "m_iType", type),
                Int(11, "DT_TFProjectile_Arrow", "m_bArrowAlight", alight ? 1 : 0),
                Int(12, "DT_TFProjectile_EnergyBall", "m_bChargedShot", charged ? 1 : 0),
                Of(13, "DT_TFProjectile_EnergyBall", "m_vColor1", PropertyValue.FromVector(0.1f, 0.2f, 0.3f), SendPropType.Vector),
                Of(14, "DT_TFProjectile_EnergyBall", "m_vColor2", PropertyValue.FromVector(0.4f, 0.5f, 0.6f), SendPropType.Vector),
                Of(15, "DT_TFProjectile_BallOfFire", "m_vecSpawnOrigin", PropertyValue.FromVector(1f, 2f, 3f), SendPropType.Vector),
                Of(16, "DT_TFProjectile_BallOfFire", "m_vecInitialVelocity", PropertyValue.FromVector(3000f, 0f, 5f), SendPropType.Vector)]));
            _made++;
            List.FrameTick = tick;
            List.InterpolateServerEntities(clock, interpolate: true, extrapolate: false);
            List.ProcessOnDataChangedEvents(clock.CurTime, static _ => new ScenePlayer());
            List.PerformThinkFunctions(clock.CurTime, interpolation: Interpolation);
            List.Simulate(clock, Interval);
        }

        private static ProjectileKind KindOf(string thrown) => thrown switch
        {
            "CTFProjectile_EnergyRing" => ProjectileKind.BaseProjectile,
            "CTFProjectile_Rocket" or "CTFProjectile_SentryRocket" or "CTFProjectile_Flare" or "CTFProjectile_EnergyBall" or "CTFProjectile_Arrow" or
                "CTFProjectile_HealingBolt" or "CTFProjectile_GrapplingHook" or "CTFProjectile_MechanicalArmOrb" or "CTFProjectile_SpellFireball" or
                "CTFProjectile_SpellKartOrb" or "CTFProjectile_BallOfFire" or "CTFFlameRocket" => ProjectileKind.Rocket,
            _ => ProjectileKind.Pipebomb,
        };

        private static int Handle(int entity) => (entity << 11) | entity;

        private DecodedEntity Of(int entity, int classId, IReadOnlyList<DecodedProperty> properties) =>
            new(entity, classId, _made == 0 || _update == EntityUpdateType.Enter ? entity : 0, _update ?? (_made == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta), properties);

        /// <summary>How this frame's packet carries the projectile, where it is not the usual.</summary>
        private EntityUpdateType? _update;

        private void Send(ClientFrameClock clock, DecodedEntity entity)
        {
            _table.Apply(entity);
            _packets.Apply([entity], _table, clock);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            Of(index, table, name, PropertyValue.FromInt(value), SendPropType.Int);

        private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}
