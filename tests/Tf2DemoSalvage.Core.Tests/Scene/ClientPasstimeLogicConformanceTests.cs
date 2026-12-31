using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_TFPasstimeLogic::UpdateBeams` (`c_tf_passtime_logic.cpp:129-178`, B1349), quoted with <see cref="ClientPasstimeLogic"/>.</summary>
public sealed class ClientPasstimeLogicConformanceTests
{
    private const int Logic = 40, Ball = 50, LogicClass = 1, BallClass = 2, PlayerClass = 3, Nobody = (1 << 21) - 1;

    /// <summary>One on the ball to each of the pack but its carrier, with its point 1 on him 16 up; gone as he leaves it, and faded as nobody carries it.</summary>
    [Test]
    public void Think_WhoRunsWithTheCarrier_HasABeamFromTheBall()
    {
        ClientEntityList list = new(static _ => true, static _ => null);
        Client client = new(list);

        client.Send(100, carrier: null, pack: [1, 2, 3]);
        list.Particles.Created.ShouldBeEmpty("nobody carries it");

        client.Send(110, carrier: 1, pack: [1, 2, 3]);
        client.Send(115, carrier: 1, pack: [1, 2, 3]);
        list.Particles.Created.Select(static made => (made.Entity, made.System, made.DamageType, made.PointsRaised, made.Points!.Single()))
            .ShouldBe([(Ball, "passtime_beam", 1, 16f, (1, 2)), (Ball, "passtime_beam", 1, 16f, (1, 3))]);

        client.Send(120, carrier: 1, pack: [1, 3]);
        client.Send(130, carrier: null, pack: [1, 3]);
        list.Particles.CreatedStops.ShouldBe([120, 130]);
        list.Particles.Created.Select(static made => made.Removed).ShouldBe([true, false]);

        client.Send(140, carrier: 3, pack: [1, 3]);
        list.Particles.Created[^1].Points!.Single().ShouldBe((1, 1));
    }

    private sealed class Client
    {
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly ClientEntityList _list;
        private bool _made;

        public Client(ClientEntityList list)
        {
            _list = list;
            _packets = new ClientEntityPackets(
                list, static _ => false, animating: static _ => false, player: static state => state.ClassName == "CTFPlayer", protocol: 24);
            _table.SetClassName(LogicClass, "CTFPasstimeLogic");
            _table.SetClassName(BallClass, "CPasstimeBall");
            _table.SetClassName(PlayerClass, "CTFPlayer");
        }

        public void Send(int tick, int? carrier, int[] pack)
        {
            EntityUpdateType how = _made ? EntityUpdateType.Delta : EntityUpdateType.Enter;
            _made = true;
            List<DecodedEntity> sent =
            [
                .. ((int[])[1, 2, 3]).Select(player => new DecodedEntity(
                    player, PlayerClass, 0, how, [Of(0, "DT_BasePlayer", "m_lifeState", 0)])),
                new DecodedEntity(
                    Logic, LogicClass, 0, how,
                    [
                        Of(0, "DT_TFPasstimeLogic", "m_hBall", Ball),
                        .. ((int[])[1, 2, 3]).Select(player => Of(player, "m_bPlayerIsPackMember", $"00{player}", pack.Contains(player) ? 1 : 0)),
                    ]),
                new DecodedEntity(Ball, BallClass, 0, how, [Of(0, "DT_PasstimeBall", "m_hCarrier", carrier ?? Nobody)]),
            ];

            sent.ForEach(entity => _table.Apply(entity));
            _list.FrameTick = tick;

            float curtime = tick * 0.015f;
            _packets.Apply(sent, _table, new ClientFrameClock(curtime, 0.1f, curtime));
            _list.ProcessOnDataChangedEvents(curtime);
            _list.PerformThinkFunctions(curtime, 0.015f, tick, _table.Resolve);
        }

        private static DecodedProperty Of(int index, string table, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
    }
}
