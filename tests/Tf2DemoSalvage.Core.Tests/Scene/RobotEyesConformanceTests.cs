using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_TFPlayer::UpdateMVMEyeGlowEffect` (`c_tf_player.cpp:10612-10650`) through the packets and the think (B1102).</summary>
public sealed class RobotEyesConformanceTests
{
    private const int Robot = 3;
    private const int Red = 2;
    private const int Blue = 3;
    private const int Heavy = 6;
    private const int Spy = 8;

    /// <summary>`:10627`: orange for a skill of 2 and up, else blue, at control point 1 of a glow at each eye; a giant has eyes of his own.</summary>
    [TestCase(0, false, 0f, 240f, 255f, 1, 2)]
    [TestCase(1, false, 0f, 240f, 255f, 1, 2)]
    [TestCase(2, false, 255f, 180f, 36f, 1, 2)]
    [TestCase(3, true, 255f, 180f, 36f, 3, 4)]
    public void Think_ARobot_GlowsInBothEyesByItsSkill(int skill, bool giant, float red, float green, float blue, int first, int second)
    {
        Client client = new();

        client.Frame(100, skill: skill, giant: giant);
        client.Frame(110, skill: skill, giant: giant);

        client.Running.Select(static one => one.Attachment).ShouldBe([first, second]);
        client.Made.Count.ShouldBe(2, "once, and not again while nothing changes");
        client.Running.Select(static one => (one.System, one.DamageType, one.HasControlPoint1, one.ControlPoint1))
            .ShouldAllBe(one => one.Equals(new("bot_eye_glow", 4, true, new(red, green, blue))));
    }

    /// <summary>`:10614-10617`: nobody of the other team, and nobody in another game.</summary>
    [TestCase(true, Red)]
    [TestCase(false, Blue)]
    public void Think_ADefenderOrAnotherGame_HasNone(bool mannVsMachine, int team)
    {
        Client client = new(mannVsMachine);

        client.Frame(100, team: team);

        client.Made.ShouldBeEmpty();
    }

    /// <summary>`:4602-4611`, `:1230`, `:7990`: a disguise and a death put them out at once, and the end of one and a respawn light them again.</summary>
    [Test]
    public void Think_ADisguiseAndADeath_PutTheEyesOutUntilTheyEnd()
    {
        Client client = new();

        client.Frame(100, playerClass: Spy);
        client.Frame(110, playerClass: Spy, condition: PlayerConditions.Disguised);
        client.Running.ShouldBeEmpty();
        client.Made.ShouldAllBe(static one => one.Removed, "bForceRemoveInstantly");
        client.Frame(120, playerClass: Spy);
        client.Running.Count.ShouldBe(2);
        client.Frame(130, playerClass: Spy, lifeState: 1);
        client.Running.ShouldBeEmpty();
        client.Frame(140, playerClass: Spy);
        client.Running.ShouldBeEmpty("alive again is not yet a respawn");
        client.Frame(150, playerClass: Spy, spawn: 1);
        client.Running.Count.ShouldBe(2);
    }

    /// <summary>`:4441`, `:4600`: a disguise is a Spy's alone to be put out by, and a disguised Spy whose skill changes is lit again.</summary>
    [Test]
    public void Think_ADisguisedRobot_IsPutOutByTheChangeAndNotByTheState()
    {
        Client heavy = new();
        heavy.Frame(100);
        heavy.Frame(110, condition: PlayerConditions.Disguised);
        heavy.Running.Count.ShouldBe(2);

        Client spy = new();
        spy.Frame(100, playerClass: Spy);
        spy.Frame(110, playerClass: Spy, condition: PlayerConditions.Disguised);
        spy.Running.ShouldBeEmpty();
        spy.Frame(120, playerClass: Spy, condition: PlayerConditions.Disguised, skill: 2);
        spy.Running.Count.ShouldBe(2);
    }

    /// <summary>One who becomes a giant has a giant's eyes.</summary>
    [Test]
    public void Think_ARobotThatBecomesAGiant_HasAGiantsEyes()
    {
        Client client = new();
        client.Frame(100);
        client.Frame(110, giant: true);

        client.Running.Select(static one => one.Attachment).ShouldBe([3, 4]);
    }

    /// <summary>`:4441`: a skill that changes gives them the other color.</summary>
    [Test]
    public void Think_ASkillThatChanges_ChangesTheColor()
    {
        Client client = new();

        client.Frame(100, skill: 1);
        client.Frame(110, skill: 2);

        client.Running.Select(static one => one.ControlPoint1.X).ShouldBe([255f, 255f]);
    }

    private sealed class Client
    {
        private const int Serial = 6;
        private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private bool _made;

        public Client(bool mannVsMachine = true)
        {
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = static name => name switch { "eye_1" => 1, "eye_2" => 2, "eye_boss_1" => 3, "eye_boss_2" => 4, _ => 0 },
            };
            List = new ClientEntityList(_ => true, _ => facts)
            {
                ClassModel = static playerClass => $"class{playerClass}.mdl",
                GameRules = new GameRulesState(0, 0, false, MannVsMachine: mannVsMachine),
            };
            _packets = new ClientEntityPackets(List, _ => false, animating: _ => true, player: static _ => true);
        }

        private ClientEntityList List { get; }

        public IReadOnlyList<SceneEffectDispatch> Made => List.Particles.Created;

        public List<SceneEffectDispatch> Running =>
            [.. Made.Zip(List.Particles.CreatedStops).Where(static one => one.Second is null).Select(static one => one.First)];

        public void Frame(
            int tick, int skill = 0, bool giant = false, int team = Blue, int playerClass = Heavy, int? condition = null, int lifeState = 0, int spawn = 0)
        {
            DecodedEntity sent = new(
                Robot,
                1,
                _made ? 0 : Serial,
                _made ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                [
                    Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                    Int(1, "DT_TFPlayerClassShared", "m_iClass", playerClass),
                    Int(2, "DT_TFPlayerShared", "m_nPlayerCond", condition is { } one ? 1 << one : 0),
                    Int(3, "DT_BasePlayer", "m_lifeState", lifeState),
                    Int(4, "DT_TFPlayer", "m_iSpawnCounter", spawn),
                    Int(5, "DT_TFPlayer", "m_nBotSkill", skill),
                    Int(6, "DT_TFPlayer", "m_bIsMiniBoss", giant ? 1 : 0),
                ]);
            _made = true;
            _table.Apply(sent);
            _packets.Apply([sent], _table, Clock);
            List.FrameTick = tick;
            List.ProcessOnDataChangedEvents(tick * 0.015f);
            List.PerformThinkFunctions(tick * 0.015f, tick: tick);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            new(
                index,
                new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null),
                PropertyValue.FromInt(value));
    }
}
