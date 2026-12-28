using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_TFPlayer::UpdateKillStreakEffects` (`c_tf_player.cpp:10414-10610`) on every player, through the packets, the data-change queue and
/// the think (`ClientKillStreakBuffThink`, `tf_player_shared.cpp:6520-6552`; B1056).
/// </summary>
public sealed class KillStreakEyesConformanceTests
{
    private const int Player = 3;
    private const int Other = 4;
    private const int Weapon = 40;
    private const int Red = 2;
    private const int Blue = 3;
    private const int Demoman = 4;
    private const int Heavy = 6;
    private const int Spy = 8;
    private const int RightEye = 8;
    private const int LeftEye = 9;
    private const string Flash = "killstreak_t0_lvl1_flash";

    /// <summary>`:10515`: "only render eye glows if they have enough kills", and every kill flashes in both eyes (`:10487-10512`).</summary>
    [Test]
    public void Think_TheFifthKill_FlashesAndGlowsInBothEyes()
    {
        Client client = new();

        client.Frame(100, streak: 4);
        client.Running.ShouldBe([(Flash, RightEye), (Flash, LeftEye)], "the control: four kills flash and do not glow");

        client.Frame(110, streak: 5);

        client.Running.ShouldBe(
        [
            (Flash, RightEye), (Flash, LeftEye), (Flash, RightEye), (Flash, LeftEye), ("glow 2002", RightEye), ("glow 2002", LeftEye),
        ]);
        client.Made[^1].ShouldSatisfyAllConditions(
            static made => made.DamageType.ShouldBe(4, "PATTACH_POINT_FOLLOW"),
            static made => made.WhoeverWatches.ShouldBeFalse("not drawn from his own eyes (:10486, :10575)"),
            static made => made.EyeGlow.ShouldBeTrue(),
            static made => made.ColourOne.ShouldBe((1f, 237f / 255f, 138f / 255f), "g_KillStreakEffectsBase[ 2 ], color 1 (:340)"));
    }

    /// <summary>`:10540`: from ten kills the brighter; the one before is stopped and fades (`:10419-10428`).</summary>
    [Test]
    public void Think_TheTenthKill_ReplacesTheGlow()
    {
        Client client = new();

        client.Frame(100, streak: 9);
        client.Glowing.ShouldBe(["glow 2002", "glow 2002"]);
        client.Frame(110, streak: 10);

        client.Glowing.ShouldBe(["glow 2002 high", "glow 2002 high"]);
    }

    /// <summary>`:10499`, `:10590`: a Demoman's left eye "is reserved for eyelander".</summary>
    [Test]
    public void Think_ADemoman_HasTheRightEyeAlone()
    {
        Client client = new();

        client.Frame(100, streak: 5, playerClass: Demoman);

        client.Running.ShouldBe([(Flash, RightEye), ("glow 2002", RightEye)]);
    }

    /// <summary>A weapon with a sheen alone, or an eye effect alone, has neither (`:10475-10480`).</summary>
    [TestCase(0f, 2f)]
    [TestCase(2002f, 0f)]
    public void Think_AWeaponWithoutBothAttributes_HasNothing(float effect, float sheen)
    {
        Client client = new(effect, sheen);

        client.Frame(100, streak: 7);

        client.Made.ShouldBeEmpty();
    }

    /// <summary>Cloaked he has none, and uncloaked he has it again without a flash (`tf_player_shared.cpp:7036`, `:7124`).</summary>
    [Test]
    public void Think_ACloak_TakesTheGlowAndGivesItBack()
    {
        Client client = new();

        client.Frame(100, streak: 5, playerClass: Spy);
        client.Frame(110, streak: 5, playerClass: Spy, condition: PlayerConditions.Stealthed);
        client.Glowing.ShouldBeEmpty();
        client.Frame(120, streak: 5, playerClass: Spy);

        client.Glowing.ShouldBe(["glow 2002", "glow 2002"]);
        client.Made.Count(static made => made.System == Flash).ShouldBe(2, "the first alone");
    }

    /// <summary>Dead he has none (`:6530`), and alive again with the same streak still none, since nothing changed.</summary>
    [Test]
    public void Think_HeDies_EndsTheGlowUntilHisStreakChanges()
    {
        Client client = new();

        client.Frame(100, streak: 5);
        client.Frame(110, streak: 5, lifeState: 2);
        client.Glowing.ShouldBeEmpty();
        client.Frame(120, streak: 5);
        client.Glowing.ShouldBeEmpty();
        client.Frame(130, streak: 6);
        client.Glowing.Count.ShouldBe(2);
    }

    /// <summary>`ClientPlayerRespawn` asks with no kills (`c_tf_player.cpp:7988`), so a respawn that no packet showed him dead before ends it too.</summary>
    [Test]
    public void Think_HeRespawns_EndsTheGlow()
    {
        Client client = new();

        client.Frame(100, streak: 5);
        client.Glowing.Count.ShouldBe(2, "the control");
        client.Frame(110, streak: 5, spawn: 1);

        client.Glowing.ShouldBeEmpty();
    }

    /// <summary>`:10434-10441`: a disguised spy's is the streak of whom he is disguised as, and nobody's is none.</summary>
    [TestCase(true, 2)]
    [TestCase(false, 0)]
    public void Think_ADisguisedSpy_HasHisTargetsStreak(bool target, int eyes)
    {
        Client client = new();

        client.Frame(100, streak: 8, entity: Other);
        client.Frame(110, streak: 1, playerClass: Spy, condition: PlayerConditions.Disguised, disguisedAs: target ? Other : null);

        client.Glowing.Count.ShouldBe(2 + eyes, "the other's own two, and his");
    }

    /// <summary>`:6535-6550`: each player's think turns one bool over, so one alone alternates and two hold a color each.</summary>
    [Test]
    public void Think_NothingChanged_AlternatesTheColorByEveryPlayersTurn()
    {
        (float, float, float) one = (1f, 237f / 255f, 138f / 255f);
        (float, float, float) two = (1f, 213f / 255f, 65f / 255f);
        Client client = new();

        client.Frame(100, streak: 5);
        client.ColorOf(Player).ShouldBe(one, "as made");
        client.Frame(101, streak: 5);
        client.ColorOf(Player).ShouldBe(two);
        client.Frame(102, streak: 5);
        client.ColorOf(Player).ShouldBe(one);

        client.Frame(103, streak: 5, entity: Other);
        client.List.PerformThinkFunctions(1f);
        (float, float, float) held = client.ColorOf(Player);
        client.List.PerformThinkFunctions(1f);
        client.ColorOf(Player).ShouldBe(held);
        client.ColorOf(Other).ShouldNotBe(held);
    }

    [TestCase(1, false, 255, 118, 118)]
    [TestCase(1, true, 0, 92, 255)]
    [TestCase(2, true, 255, 237, 138)]
    [TestCase(7, false, 255, 120, 255)]
    public void ColorsOf_ASheen_IsItsRowAndTheFirstAloneHasATeams(int sheen, bool blue, int red, int green, int last) =>
        KillStreakEyes.ColorsOf(sheen, blue).ShouldNotBeNull().One.ShouldBe((red / 255f, green / 255f, last / 255f));

    [TestCase(-1)]
    [TestCase(8)]
    public void ColorsOf_OutOfRange_IsNone(int sheen) => KillStreakEyes.ColorsOf(sheen, blue: false).ShouldBeNull();

    private sealed class Client
    {
        private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly HashSet<int> _made = [];

        /// <summary>A client whose every weapon has the two attributes, with player models that have two eyes.</summary>
        public Client(float effect = 2002f, float sheen = 2f)
        {
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = static name => name switch { "eyeglow_R" => RightEye, "eyeglow_L" => LeftEye, _ => 0 },
            };
            Dictionary<string, float> hooks = new() { ["killstreak_effect"] = effect, ["killstreak_idleeffect"] = sheen };
            List = new ClientEntityList(_ => true, _ => facts)
            {
                ClassModel = static playerClass => $"class{playerClass}.mdl",
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooks = hooks },
            };
            _packets = new ClientEntityPackets(List, _ => false, animating: _ => true, player: state => state.EntityIndex != Weapon);
            Send(new DecodedEntity(Weapon, 1, 0, EntityUpdateType.Enter, []));
        }

        public ClientEntityList List { get; }

        public IReadOnlyList<SceneEffectDispatch> Made => List.Particles.Created;

        /// <summary>What was made and not stopped, and at which attachment.</summary>
        public List<(string? System, int Attachment)> Running =>
            [.. Made.Zip(List.Particles.CreatedStops).Where(static one => one.Second is null).Select(static one => (one.First.System, one.First.Attachment))];

        /// <summary>The same, the flashes let go of left out.</summary>
        public List<string?> Glowing => [.. Running.Where(static one => one.System != Flash).Select(static one => one.System)];

        public (float X, float Y, float Z) ColorOf(int player) => List.Get(player).ShouldNotBeNull().KillStreakEyes.ShouldNotBeNull().Color;

        public void Frame(
            int tick, int streak, int playerClass = Heavy, int? condition = null, int lifeState = 0, int? disguisedAs = null, int entity = Player,
            int spawn = 0)
        {
            Send(new DecodedEntity(
                entity,
                1,
                _made.Contains(entity) ? 0 : Serial,
                _made.Contains(entity) ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                [
                    Int(0, "DT_BaseEntity", "m_iTeamNum", playerClass == Spy ? Blue : Red),
                    Int(1, "DT_TFPlayerClassShared", "m_iClass", playerClass),
                    Int(2, "DT_TFPlayerShared", "m_nPlayerCond", condition is { } one ? 1 << one : 0),
                    Int(3, "DT_BaseCombatCharacter", "m_hActiveWeapon", Weapon),
                    Int(4, "DT_BasePlayer", "m_lifeState", lifeState),
                    Int(5, "m_nStreaks", "000", streak),
                    Int(6, "DT_TFPlayerShared", "m_hDisguiseTarget", disguisedAs is { } worn ? worn | (Serial << 11) : NoHandle),
                    Int(7, "DT_TFPlayer", "m_iSpawnCounter", spawn),
                ]));
            _made.Add(entity);
            List.FrameTick = tick;
            List.ProcessOnDataChangedEvents(tick * 0.015f);
            List.PerformThinkFunctions(tick * 0.015f, tick: tick);
        }

        /// <summary>`INVALID_NETWORKED_EHANDLE_VALUE`, 21 bits of ones.</summary>
        private const int NoHandle = 0x1FFFFF;

        /// <summary>Every player's serial, the bits of a handle above its 11 of index.</summary>
        private const int Serial = 6;

        private void Send(DecodedEntity entity)
        {
            _table.Apply(entity);
            _packets.Apply([entity], _table, Clock);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            new(
                index,
                new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null),
                PropertyValue.FromInt(value));
    }
}
