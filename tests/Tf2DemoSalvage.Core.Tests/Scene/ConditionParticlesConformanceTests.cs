using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What `CTFPlayerShared::OnConditionAdded` and `OnConditionRemoved` create and stop on the client (`tf_player_shared.cpp:1571-2230`), through
/// the packets and the data-change queue (B987).
/// </summary>
/// <remarks>
/// <code>
/// :7294  burning       if !( Pyrovision and local ): burningplayer_red / _blue             :6857  removed: water_burning_steam if he was in water
/// :6578  teleported    player_recent_teleport_red / _blue, by the disguise; a spy's own rules; none cloaked
/// :4351  speed boost   speed_boost_trail, unless cloaked or feigning                       :10034 a cloak ends it
/// :6343  radius heal   medic_healradius_red_buffed / _blue_, unless cloaked                :10042 a cloak ends it
/// :6410  mega heal     medic_megaheal_red / _blue          :3590, :3809, :7642  jarate, milk, gas: drips, gas in the other team's color
/// :4188  banners       soldierbuff_red_soldier / _blue_, soldierbuff_mvm for BLU in MvM: an effect for each of four kinds
/// :7341  stunned       conc_stars at the head; yikes_fx by a trigger; none with TF_STUN_NO_EFFECTS
/// :3351  disguising    spy_start_disguise_red / _blue, not for the recorder, nor for a cloaked enemy
/// :6263  Eyelander     eye_powerup_green_lvl_1..4 at eyeglow_L        :13245 a standing bonked scout  warp_version
/// </code>
/// Each is `ParticleProp()->Create` with `PATTACH_ABSORIGIN_FOLLOW` (1), or `PATTACH_POINT_FOLLOW` (4) where a place is named.
/// </remarks>
public sealed class ConditionParticlesConformanceTests
{
    private const int Watcher = 1;
    private const int Player = 3;
    private const int Red = 2;
    private const int Blue = 3;
    private const int Scout = 1;
    private const int Demoman = 4;
    private const int Medic = 5;
    private const int Weapon = 40;
    private const int Heavy = 6;
    private const int Spy = 8;
    private const int Head = 7;
    private const int Eye = 9;

    [TestCase(PlayerConditions.Burning, Red, "burningplayer_red")]
    [TestCase(PlayerConditions.Burning, Blue, "burningplayer_blue")]
    [TestCase(ConditionParticles.Teleported, Red, "player_recent_teleport_red")]
    [TestCase(ConditionParticles.Teleported, Blue, "player_recent_teleport_blue")]
    [TestCase(ConditionParticles.SpeedBoost, Red, "speed_boost_trail")]
    [TestCase(ConditionParticles.RadiusHeal, Red, "medic_healradius_red_buffed")]
    [TestCase(ConditionParticles.RadiusHeal, Blue, "medic_healradius_blue_buffed")]
    [TestCase(ConditionParticles.MegaHeal, Red, "medic_megaheal_red")]
    [TestCase(ConditionParticles.MegaHeal, Blue, "medic_megaheal_blue")]
    [TestCase(PlayerConditions.Urine, Red, "peejar_drips")]
    [TestCase(ConditionParticles.MadMilk, Red, "peejar_drips_milk")]
    [TestCase(ConditionParticles.Gas, Red, "gas_can_drips_blue")]
    [TestCase(ConditionParticles.Gas, Blue, "gas_can_drips_red")]
    [TestCase(PlayerConditions.OffenseBuff, Red, "soldierbuff_red_soldier")]
    [TestCase(PlayerConditions.OffenseBuff, Blue, "soldierbuff_blue_soldier")]
    [TestCase(ConditionParticles.DefenseBuff, Red, "soldierbuff_red_soldier")]
    [TestCase(ConditionParticles.DefenseBuffNoCritBlock, Red, "soldierbuff_red_soldier")]
    [TestCase(ConditionParticles.DefenseBuffHigh, Red, "soldierbuff_red_soldier")]
    [TestCase(ConditionParticles.RegenOnDamageBuff, Red, "soldierbuff_red_soldier")]
    [TestCase(ConditionParticles.NoHealingDamageBuff, Red, "soldierbuff_red_soldier")]
    [TestCase(PlayerConditions.Disguising, Red, "spy_start_disguise_red")]
    [TestCase(PlayerConditions.Disguising, Blue, "spy_start_disguise_blue")]
    [TestCase(ConditionParticles.PasstimeInterception, Red, "warp_version")]
    [TestCase(ConditionParticles.RunePlague, Red, "powerup_plague_carrier")]
    public void DataChanged_AConditionOnThenOff_MakesItsEffectOnHimAndStopsIt(int condition, int team, string system)
    {
        Client client = new();

        client.Frame(100, team, []);
        client.Made.ShouldBeEmpty("the control: no condition");
        client.Frame(110, team, [condition]);
        client.Frame(115, team, [condition]);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.System, made.Entity, made.DamageType, made.Tick, made.WhoeverWatches).ShouldBe((system, Player, 1, 110, true));
        client.Stops.ShouldBe([null]);

        client.Frame(120, team, []);
        client.Stops.ShouldBe([120]);
    }

    /// <summary>A place on him is asked of his model: the stars and the sparks at his head, the eye at `eyeglow_L`.</summary>
    [Test]
    public void DataChanged_AnEffectAtANamedPlace_IsAtHisModelsAttachment()
    {
        Client client = new();

        client.Frame(100, Red, [ConditionParticles.Sapped, ConditionParticles.DemoBuff], playerClass: Demoman, heads: 6);

        // The first think finds more heads than `m_iOldDecapitations`, 0, and makes the eye again.
        client.Made.Select(static made => (made.System, made.DamageType, made.Attachment))
            .ShouldBe([("eye_powerup_green_lvl_4", 4, Eye), ("sapper_sentry1_fx", 4, Head), ("eye_powerup_green_lvl_4", 4, Eye)]);
        client.Stops.ShouldBe([100, null, null]);
    }

    /// <summary>`ClientDemoBuffThink`: another head, another eye.</summary>
    [Test]
    public void DataChanged_AnotherHeadTaken_ReplacesTheEye()
    {
        Client client = new();

        client.Frame(100, Red, [ConditionParticles.DemoBuff], playerClass: Demoman, heads: 1);
        client.Frame(110, Red, [ConditionParticles.DemoBuff], playerClass: Demoman, heads: 2);

        client.Running.ShouldBe(["eye_powerup_green_lvl_2"]);
    }

    /// <summary>Jarate, milk and gas give their drips a second control point, on him as well.</summary>
    [Test]
    public void DataChanged_Jarated_HasPointOneOnHimToo()
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.Urine]);

        client.Made.Single().Points.ShouldBe([(1, Player)]);
    }

    /// <summary>Two banners at once are two effects of one name, and each ends its own.</summary>
    [Test]
    public void DataChanged_OneOfTwoBannersEnds_StopsItsOwnAlone()
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.OffenseBuff, ConditionParticles.DefenseBuff]);
        client.Frame(110, Red, [PlayerConditions.OffenseBuff]);

        client.Stops.ShouldBe([null, 110]);
    }

    /// <summary>A cloak ends the speed's lines and the healing ring, which do not come back; under one neither begins.</summary>
    [Test]
    public void DataChanged_HeCloaks_EndsHisSpeedLinesAndRingAndSparkle()
    {
        Client client = new();
        int[] boosted = [ConditionParticles.SpeedBoost, ConditionParticles.RadiusHeal, ConditionParticles.Teleported];

        client.Frame(100, Red, boosted, playerClass: Spy, teleporterTeam: Red);
        client.Running.Count.ShouldBe(3, "the control: all three run");
        client.Frame(110, Red, [.. boosted, PlayerConditions.Stealthed], playerClass: Spy, teleporterTeam: Red);
        client.Running.ShouldBeEmpty();
        client.Frame(120, Red, boosted, playerClass: Spy, teleporterTeam: Red);
        client.Running.ShouldBe(["player_recent_teleport_red"], "only the sparkle is asked for again");
    }

    /// <summary>`ShouldShowRecentlyTeleported`: whose teleporter a spy took, against whom he is dressed as.</summary>
    [TestCase(0, Red, 1, TestName = "DataChanged_ASpyThroughHisOwnTeleporter_Sparkles")]
    [TestCase(0, Blue, 0, TestName = "DataChanged_ASpyThroughTheEnemysTeleporter_DoesNotSparkle")]
    [TestCase(Blue, Red, 0, TestName = "DataChanged_ASpyDressedAsTheEnemyThroughHisOwn_DoesNotSparkle")]
    [TestCase(Blue, Blue, 1, TestName = "DataChanged_ASpyDressedAsTheEnemyThroughTheirs_SparklesAsOneOfThem")]
    public void DataChanged_ASpyTeleported_SparklesAsHisDisguiseAllows(int disguise, int teleporter, int made)
    {
        Client client = new();
        List<int> conditions = [ConditionParticles.Teleported];

        if (disguise != 0)
        {
            conditions.Add(PlayerConditions.Disguised);
        }

        client.Frame(100, Red, conditions, playerClass: Spy, disguiseTeam: disguise, teleporterTeam: teleporter);

        client.Running.Count.ShouldBe(made);

        if (made > 0 && disguise == Blue)
        {
            client.Running.ShouldBe(["player_recent_teleport_blue"]);
        }
    }

    /// <summary>`:6862`: one who puts himself out steams, where he is, without following him.</summary>
    [TestCase(1, 1)]
    [TestCase(0, 0)]
    public void DataChanged_PutOutInWater_Steams(int water, int steams)
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.Burning], water: water);
        client.Frame(110, Red, [], water: water);

        client.Made.Count(static made => made is { System: "water_burning_steam", DamageType: 0, Origin: (5f, 6f, 7f) }).ShouldBe(steams);
    }

    /// <summary>`:7302`: under Pyrovision the recorder has no flames on himself, and everyone else has.</summary>
    [TestCase(true, true, 0)]
    [TestCase(true, false, 1)]
    [TestCase(false, true, 1)]
    public void DataChanged_BurningUnderPyrovision_HasNoFlamesOnTheRecorder(bool pyrovision, bool local, int flames)
    {
        Client client = new();
        client.List.LocalPyrovision = pyrovision;

        if (local)
        {
            client.List.LocalPlayer = Player;
        }

        client.Frame(100, Red, [PlayerConditions.Burning]);

        client.Made.Count.ShouldBe(flames);
    }

    /// <summary>`:7647`: one alight has no gas to drip, and one doused before keeps his.</summary>
    [Test]
    public void DataChanged_GasOnOneAlight_DoesNotDrip()
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.Burning, ConditionParticles.Gas]);

        client.Running.ShouldBe(["burningplayer_red"]);
    }

    /// <summary>`:7341`: stars for a stun of his controls or a loser's, a fright by a trigger, nothing where the stun says so or only slows.</summary>
    [TestCase(1 << 1, "conc_stars")]
    [TestCase(1 << 6, "conc_stars")]
    [TestCase((1 << 1) | (1 << 7), "yikes_fx")]
    [TestCase((1 << 1) | (1 << 5), null)]
    [TestCase(1 << 0, null)]
    public void DataChanged_Stunned_HasWhatItsFlagsSay(int flags, string? system)
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.Stunned], stunFlags: flags);

        client.Made.Select(static made => made.System).ShouldBe(system is null ? [] : [system]);
    }

    /// <summary>`:3351`: the recorder sees no smoke on himself, nor on an enemy who is cloaked.</summary>
    [TestCase(Red, false, 1)]
    [TestCase(Red, true, 0)]
    [TestCase(Blue, true, 1)]
    public void DataChanged_Disguising_SmokesUnlessACloakedEnemy(int team, bool cloaked, int smokes)
    {
        Client client = new();
        List<int> conditions = [PlayerConditions.Disguising];

        if (cloaked)
        {
            conditions.Add(PlayerConditions.Stealthed);
        }

        client.Frame(100, team, conditions, playerClass: Spy);

        client.Made.Count.ShouldBe(smokes);
    }

    /// <summary>`:13245`: a bonked scout as the client has him stands and shimmers; a charge is always running.</summary>
    [TestCase(ConditionParticles.Phase, Scout, 1)]
    [TestCase(PlayerConditions.ShieldCharge, Demoman, 0)]
    public void DataChanged_BonkedOrCharging_ShimmersStandingAlone(int condition, int playerClass, int made)
    {
        Client client = new();

        client.Frame(100, Red, [condition], playerClass);

        client.Running.Count.ShouldBe(made);
    }

    /// <summary>`:14090-14099`: the recorder's own shimmer goes as he runs and comes as he stands.</summary>
    [Test]
    public void DataChanged_TheRecorderBonked_ShimmersOnlyStanding()
    {
        Client client = new();
        client.List.LocalPlayer = Player;

        client.Frame(100, Red, [ConditionParticles.Phase], Scout);
        client.Running.ShouldBe(["warp_version"]);
        client.Frame(110, Red, [ConditionParticles.Phase], Scout, speed: 200f);
        client.Running.ShouldBeEmpty();
        client.Frame(120, Red, [ConditionParticles.Phase], Scout);
        client.Running.ShouldBe(["warp_version"]);
    }

    /// <summary>
    /// `:3183-3217`: the stars' early end is behind `else if ( curtime > flStartFadeTime )`, after `curtime > flExpireTime`, and the
    /// client has both at `m_flStunEnd` (`:7460-7461`), so a control stun keeps its stars until the condition goes (B1078).
    /// </summary>
    [Test]
    public void DataChanged_AControlStunPastItsFade_KeepsItsStarsUntilTheConditionGoes()
    {
        Client client = new();

        client.Frame(100, Red, [PlayerConditions.Stunned], stunFlags: 1 << 1, stunSeconds: 1f, stunParity: 1);
        client.Frame(160, Red, [PlayerConditions.Stunned], stunFlags: 1 << 1, stunSeconds: 1f, stunParity: 1);
        client.Running.ShouldBe(["conc_stars"]);
        client.Frame(170, Red, [PlayerConditions.Stunned], stunFlags: 1 << 1, stunSeconds: 1f, stunParity: 1);
        client.Running.ShouldBe(["conc_stars"]);
        client.Frame(180, Red, []);
        client.Running.ShouldBeEmpty();
    }

    /// <summary>`:5385`: a kart's dash ending takes the speed's lines. `:5456`: a ghost turned back loses everything on him, and may have it again.</summary>
    [Test]
    public void DataChanged_ADashOrAGhostEnds_StopsWhatTheyStop()
    {
        Client client = new();

        client.Frame(100, Red, [ConditionParticles.SpeedBoost, ConditionParticles.KartDash]);
        client.Frame(110, Red, [ConditionParticles.SpeedBoost]);
        client.Running.ShouldBeEmpty();

        client.Frame(120, Red, [PlayerConditions.Burning, PlayerConditions.HalloweenGhostMode]);
        client.Running.ShouldBe(["burningplayer_red"]);
        client.Frame(130, Red, [PlayerConditions.Burning]);
        client.Running.ShouldBeEmpty();
        client.Frame(140, Red, []);
        client.Frame(150, Red, [PlayerConditions.Burning]);
        client.Running.ShouldBe(["burningplayer_red"]);
    }

    /// <summary>`:14365-14381`: one healed by the damage he does has the healing ring too, in his own color, back after a cloak.</summary>
    [Test]
    public void DataChanged_HealedByHisDamage_HasTheRingWhileHeIs()
    {
        Client client = new();

        // A Medic, whom the pulse alone would keep healing: only the condition's end stops it.
        client.Frame(100, Blue, [ConditionParticles.RadiusHealOnDamage], Medic);
        client.Running.ShouldBeEmpty("the pulse makes it, at the next update");
        client.Frame(105, Blue, [ConditionParticles.RadiusHealOnDamage], Medic);
        client.Running.ShouldBe(["medic_healradius_blue_buffed"]);
        client.Frame(110, Blue, [], Medic);
        client.Running.ShouldBeEmpty();
    }

    /// <summary>`OnRemoveTaunting` ends the ring whatever began it (`tf_player_shared.cpp:4050`).</summary>
    [Test]
    public void DataChanged_ATauntEndsWhileHealedByDamage_EndsTheRing()
    {
        Client client = new();

        client.Frame(100, Blue, [ConditionParticles.RadiusHealOnDamage, PlayerConditions.Taunting]);
        client.Frame(105, Blue, [ConditionParticles.RadiusHealOnDamage, PlayerConditions.Taunting]);
        client.Running.Count.ShouldBe(1);
        client.Frame(110, Blue, [ConditionParticles.RadiusHealOnDamage]);
        client.Frame(115, Blue, [ConditionParticles.RadiusHealOnDamage]);
        client.Running.ShouldBeEmpty();
    }

    /// <summary>
    /// The Amputator's taunt, `enables_aoe_heal` on the weapon in his hands: a Medic's alone, until he stops, and gone for good when he dies
    /// (`tf_player_shared.cpp:4001-4011`, `:14293-14298`).
    /// </summary>
    [TestCase("enables_aoe_heal", Medic, false, 0, 1)]
    [TestCase("enables_aoe_heal", Medic, false, 1, 0)]
    [TestCase("enables_aoe_heal", Medic, true, 0, 0)]
    [TestCase("enables_aoe_heal", Heavy, false, 0, 0)]
    [TestCase(null, Medic, false, 0, 0)]
    public void DataChanged_AHealingTaunt_HasTheRingUntilHeStopsOrDies(string? attribute, int playerClass, bool dies, int taunt, int rings)
    {
        Client client = new() { Hooked = attribute };

        client.Send(new DecodedEntity(Weapon, 1, 0, EntityUpdateType.Enter, []));
        client.Frame(100, Red, [], playerClass);
        client.Frame(110, Red, [PlayerConditions.Taunting], playerClass, weapon: Weapon, taunt: taunt);
        client.Frame(120, Red, [PlayerConditions.Taunting], playerClass, weapon: Weapon, dead: dies);
        client.Frame(130, Red, [PlayerConditions.Taunting], playerClass, weapon: Weapon);
        client.Running.Count.ShouldBe(rings);
        client.Frame(140, Red, [], playerClass, weapon: Weapon);
        client.Running.ShouldBeEmpty();
    }

    /// <summary>Mannpower: a king's ring while he buffs somebody, unless plagued, and none begun cloaked; a buffed player's in the rules' mode alone.</summary>
    [TestCase(true, true, "plain", 1)]
    [TestCase(true, false, "plain", 0)]
    [TestCase(true, true, "plagued", 0)]
    [TestCase(true, true, "cloaked", 0)]
    [TestCase(false, true, "plain", 1)]
    public void DataChanged_AKing_HasHisRingAsHeBuffs(bool powerups, bool buffing, string how, int rings)
    {
        Client client = new();
        client.List.GameRules = new GameRulesState(0, 0, powerups);
        List<int> conditions = [ConditionParticles.RuneKing];

        if (how != "plain")
        {
            conditions.Add(how == "plagued" ? ConditionParticles.Plague : PlayerConditions.Stealthed);
        }

        client.Frame(100, Red, conditions, buffing: buffing);

        client.Running.Count(static system => system == "powerup_king_red").ShouldBe(rings);
    }

    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void DataChanged_BuffedByAKing_HasARingInMannpower(bool powerups, int rings)
    {
        Client client = new();
        client.List.GameRules = new GameRulesState(0, 0, powerups);

        client.Frame(100, Blue, [ConditionParticles.KingBuffed]);
        client.Running.Count(static system => system == "powerup_king_blue").ShouldBe(rings);
        client.Frame(110, Blue, []);
        client.Running.ShouldBeEmpty();
    }

    private sealed class Client
    {
        private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private bool _made;

        /// <summary>A client whose recorder is BLU, with player models that have a head and a left eye.</summary>
        public Client()
        {
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = static name => name switch { "head" => Head, "eyeglow_L" => Eye, _ => 0 },
            };
            List = new ClientEntityList(_ => true, _ => facts)
            {
                ClassModel = static playerClass => $"class{playerClass}.mdl",
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = Hooked },
            };
            _packets = new ClientEntityPackets(List, _ => false, animating: _ => true, player: _ => true);
            List.LocalPlayer = Watcher;
            Send(new DecodedEntity(Watcher, 1, 5, EntityUpdateType.Enter, [Int(0, "DT_BaseEntity", "m_iTeamNum", Blue)]));
            List.ProcessOnDataChangedEvents(0f);
        }

        public ClientEntityList List { get; }

        /// <summary>The attribute every weapon has at 1, or null.</summary>
        public string? Hooked { get; init; }

        public IReadOnlyList<SceneEffectDispatch> Made => List.Particles.Created;

        public IReadOnlyList<int?> Stops => List.Particles.CreatedStops;

        /// <summary>The systems made and not stopped.</summary>
        public List<string?> Running => [.. Made.Zip(Stops).Where(static one => one.Second is null).Select(static one => one.First.System)];

        public void Frame(
            int tick, int team, IReadOnlyCollection<int> conditions, int playerClass = Heavy, int disguiseTeam = 0, int teleporterTeam = 0, int water = 0,
            int heads = 0, int stunFlags = 0, float stunSeconds = 0f, int stunParity = 0, float speed = 0f, bool buffing = false,
            int weapon = 0, bool dead = false, int taunt = 0)
        {
            int Word(int word) => conditions.Where(one => one / 32 == word).Aggregate(0, static (bits, one) => bits | (1 << (one % 32)));

            Send(new DecodedEntity(
                Player,
                1,
                _made ? 0 : 6,
                _made ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                [
                    Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                    Int(1, "DT_TFPlayerClassShared", "m_iClass", playerClass),
                    Int(2, "DT_TFPlayerShared", "m_nPlayerCond", Word(0)),
                    Int(3, "DT_TFPlayerShared", "m_nPlayerCondEx", Word(1)),
                    Int(4, "DT_TFPlayerShared", "m_nPlayerCondEx2", Word(2)),
                    Int(5, "DT_TFPlayerShared", "m_nPlayerCondEx3", Word(3)),
                    Int(6, "DT_TFPlayerShared", "m_nDisguiseTeam", disguiseTeam),
                    Int(7, "DT_TFPlayerShared", "m_nTeamTeleporterUsed", teleporterTeam),
                    Int(8, "DT_TFPlayer", "m_nWaterLevel", water),
                    Int(9, "DT_TFPlayerShared", "m_iDecapitations", heads),
                    Int(10, "DT_TFPlayerShared", "m_iStunFlags", stunFlags),
                    Int(11, "DT_TFPlayerShared", "m_iStunIndex", 0),
                    Of(12, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(5f, 6f, 7f), SendPropType.Vector),
                    Of(13, "DT_BasePlayer", "m_flMaxspeed", PropertyValue.FromFloat(300f), SendPropType.Float),
                    Of(14, "DT_TFPlayerShared", "m_flMovementStunTime", PropertyValue.FromFloat(stunSeconds), SendPropType.Float),
                    Int(15, "DT_TFPlayerShared", "m_iMovementStunParity", stunParity),
                    Of(16, "DT_LocalPlayerExclusive", "m_vecVelocity[0]", PropertyValue.FromFloat(speed), SendPropType.Float),
                    Int(17, "DT_TFPlayerShared", "m_bKingRuneBuffActive", buffing ? 1 : 0),
                    Int(18, "DT_BaseCombatCharacter", "m_hActiveWeapon", weapon),
                    Int(19, "DT_PlayerState", "deadflag", dead ? 1 : 0),
                    Int(20, "DT_TFPlayerShared", "m_iTauntIndex", taunt),
                ]));
            _made = true;
            List.FrameTick = tick;
            List.ProcessOnDataChangedEvents(tick * 0.015f);
        }

        public void Send(DecodedEntity entity)
        {
            _table.Apply(entity);
            _packets.Apply([entity], _table, Clock);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            Of(index, table, name, PropertyValue.FromInt(value), SendPropType.Int);

        private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}
