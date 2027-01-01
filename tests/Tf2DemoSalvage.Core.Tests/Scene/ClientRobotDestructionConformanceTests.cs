using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What TF2's client gives robot destruction by itself (`tf_robot_destruction_robot.cpp:263-299`, `tf_logic_robot_destruction.cpp:1014-1055`, B1348).</summary>
public sealed class ClientRobotDestructionConformanceTests
{
    private const int Robot = 50, ModelIndex = 9;

    /// <summary>`bLowHealth = GetHealth() &lt;= ( GetMaxHealth() * 0.5 )`: one effect while it is, stopped once it is not, and another after.</summary>
    [Test]
    public void DataChanged_ARobotFromHalfItsHealthDown_BurnsUntilItIsMended()
    {
        ClientEntityList list = new(static _ => true, static _ => null);
        Sender client = new(list, "CTFRobotDestruction_Robot");

        client.Health(100, 151, 301);
        list.Particles.Created.ShouldBeEmpty("the control: a half and more");
        client.Health(110, 150, 301);
        client.Health(120, 20, 301);
        client.Health(130, 200, 301);
        client.Health(140, 150, 300);

        list.Particles.Created.Select(static made => (made.System, made.DamageType, made.Raised, made.Tick))
            .ShouldBe([("sentrydamage_4", 1, 50f, 110), ("sentrydamage_4", 1, 50f, 140)]);
        list.Particles.CreatedStops.ShouldBe([130, null]);
    }

    /// <summary>
    /// `Bias( 1 - left / 10, 0.2 )` is `( 1 - left / 10 )` to the 2.322, from 0.3 up to 1: nothing at ten seconds left but the 0.3, and
    /// at the last second the other sound at its own pitch.
    /// </summary>
    [TestCase("CTFRobotDestructionLogic")]
    [TestCase("CTFPlayerDestructionLogic")]
    public void Think_TheLastTenSecondsBeforeAWin_BeepLouderAndHigher(string className)
    {
        ClientEntityList list = new(static _ => true, static _ => null);
        Sender client = new(list, className);
        client.Finale(0f, blue: float.MaxValue, red: float.MaxValue);
        client.Finale(100f, blue: float.MaxValue, red: 145f);
        List<(float At, string? Script, float Volume, int Pitch)> heard = [];

        for (float at = 100f; at < 150f; at += 0.5f)
        {
            int before = list.OwnSounds.Count;
            list.PerformThinkFunctions(at, 0.015f, (int)(at / 0.015f));
            heard.AddRange(list.OwnSounds.Skip(before).Select(own => (at, own.Script, own.Changed!.Value.Volume!.Value, own.Changed.Value.Pitch)));
        }

        heard.Select(static one => one.At).ShouldBe([135f, 136f, 137f, 138f, 139f, 140f, 141f, 142f, 143f, 144f]);
        heard.Select(static one => one.Script).ShouldBe([.. Enumerable.Repeat("RD.FinaleBeep", 9), "Weapon_Grenade_Det_Pack.Timer"]);
        (heard[0].Volume, heard[0].Pitch).ShouldBe((0.3f, 130));

        // Half way: 0.5 to the 2.32194 is 0.2, so 0.3 + 0.7 × 0.2.
        heard[5].Volume.ShouldBe(0.44f, 0.0005f);
        heard[5].Pitch.ShouldBeInRange(143, 144);
        heard[9].Pitch.ShouldBe(100);
    }

    /// <summary>`SetCycle( RandomFloat() )` in a core's constructor (`entity_bonuspack.cpp:45`), so no two turn in step; the server's cycle is not sent.</summary>
    [Test]
    public void Create_ReactorCores_EachBeginSomewhereElseInTheirTurn()
    {
        float Begins(string className, int serial)
        {
            ClientEntityList list = new(static _ => true, static _ => null);
            new Sender(list, className, serial).Core(100);

            return list.Get(Robot)!.Cycle[0];
        }

        float[] cores = [Begins("CBonusPack", 6), Begins("CBonusPack", 7), Begins("CBonusPack", 8)];

        cores.Distinct().Count().ShouldBe(3);
        cores.ShouldAllBe(static at => at > 0f && at < 1f);
        Begins("CBonusPack", 6).ShouldBe(cores[0], "the same core again, as after a jump");
        Begins("CTFAmmoPack", 6).ShouldBe(0f, "the control");
    }

    private sealed class Sender
    {
        private readonly int _serial;
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly ClientEntityList _list;
        private bool _made;

        public Sender(ClientEntityList list, string className, int serial = 6)
        {
            _list = list;
            _serial = serial;
            ModelPrecache models = new();
            models.Replace([new StringTableEntry(ModelIndex, "models/bots/bot_worker/bot_worker_a.mdl", [])]);
            _packets = new ClientEntityPackets(list, static _ => false, animating: static _ => true, models: models, protocol: 24);
            _table.SetClassName(ModelIndex, className);
        }

        public void Core(int tick) => Send(
            tick * 0.015f,
            tick,
            Of(1, "DT_BaseEntity", "m_nModelIndex", PropertyValue.FromInt(ModelIndex), SendPropType.Int),
            Of(2, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1), SendPropType.Int));

        public void Health(int tick, int health, int most) => Send(
            tick * 0.015f,
            tick,
            Of(1, "DT_TFRobotDestruction_Robot", "m_iHealth", PropertyValue.FromInt(health), SendPropType.Int),
            Of(2, "DT_TFRobotDestruction_Robot", "m_iMaxHealth", PropertyValue.FromInt(most), SendPropType.Int));

        public void Finale(float curtime, float blue, float red) => Send(
            curtime,
            (int)(curtime / 0.015f),
            Of(1, "DT_TFRobotDestructionLogic", "m_flBlueFinaleEndTime", PropertyValue.FromFloat(blue), SendPropType.Float),
            Of(2, "DT_TFRobotDestructionLogic", "m_flRedFinaleEndTime", PropertyValue.FromFloat(red), SendPropType.Float),
            Of(3, "DT_TFRobotDestructionLogic", "m_flFinaleLength", PropertyValue.FromFloat(45f), SendPropType.Float));

        private void Send(float curtime, int tick, params DecodedProperty[] properties)
        {
            DecodedEntity sent = new(Robot, ModelIndex, _serial, _made ? EntityUpdateType.Delta : EntityUpdateType.Enter, [.. properties]);
            _made = true;
            _table.Apply(sent);
            _list.FrameTick = tick;
            _packets.Apply([sent], _table, new ClientFrameClock(curtime, 0.1f, curtime));
            _list.ProcessOnDataChangedEvents(curtime);
        }

        private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}
