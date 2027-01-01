using System.Collections.Generic;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CL_QueueEvent` (`engine.dll` x64 `0x1801f9bc0`, B415) and `CL_FireEvents` (`0x1800905d0`): a temp entity is queued to
/// fire at `cl.GetTime() + delay`, plus `GetClientInterpAmount()` in a demo; `engine->FireEvents()` at the end of
/// `OnRenderStart` (`cdll_client_int.cpp:2215`) fires, in arrival order, every event whose time has come
/// (`fire_delay == 0 || GetTime() >= fire_delay`), and keeps the rest. Below sign-on state 6 it fires nothing and empties
/// the queue.
/// </summary>
public sealed class ClientEventsConformanceTests
{
    private static DecodedTempEntity Effect(int classId) => new(classId, 0f, []);

    [TestCase(1.05f, 0)]
    [TestCase(1.1f, 1)]
    public void RunDue_AnEventQueuedAnInterpolationAgo_FiresWhenItsTimeHasCome(float now, int expected)
    {
        ClientEvents events = new();
        events.Queue(Effect(4), now: 1f, interpolation: 0.1f);
        List<DecodedTempEntity> fired = [];

        events.RunDue(now, fullyConnected: true, fired, static (into, effect, _) => into.Add(effect));

        fired.Count.ShouldBe(expected);
    }

    [Test]
    public void RunDue_TwoDueEventsAndOneLater_FiresTheDueInArrivalOrderAndKeepsTheLater()
    {
        ClientEvents events = new();
        DecodedTempEntity first = Effect(1), later = Effect(2) with { DelaySeconds = 0.5f }, second = Effect(3);
        events.Queue(first, now: 1f, interpolation: 0.1f);
        events.Queue(later, now: 1f, interpolation: 0.1f);
        events.Queue(second, now: 1f, interpolation: 0.1f);
        List<DecodedTempEntity> fired = [];

        events.RunDue(1.2f, fullyConnected: true, fired, static (into, effect, _) => into.Add(effect));
        events.RunDue(1.6f, fullyConnected: true, fired, static (into, effect, _) => into.Add(effect));

        fired.ShouldBe([first, second, later]);
    }

    /// <summary>Each event fires with the tick it was queued with, whichever frame fires it.</summary>
    [Test]
    public void RunDue_TwoEventsFiredInOneFrame_HandEachBackItsQueuedTick()
    {
        ClientEvents events = new();
        events.Queue(Effect(1), now: 1f, interpolation: 0.1f, tick: 7);
        events.Queue(Effect(2), now: 1f, interpolation: 0.1f, tick: 9);
        List<int> ticks = [];

        events.RunDue(1.2f, fullyConnected: true, ticks, static (into, _, tick) => into.Add(tick));

        ticks.ShouldBe([7, 9]);
    }

    private static DecodedTempEntity AnimEvent(int player, PlayerAnimEvent which, string named = PlayerGestureFeed.PlayerIndexProperty)
    {
        DecodedProperty Field(int index, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_TEPlayerAnimEvent", null), PropertyValue.FromInt(value));

        return new DecodedTempEntity(
            1, 0f, [Field(0, named, player), Field(1, PlayerGestureFeed.EventProperty, (int)which), Field(2, PlayerGestureFeed.DataProperty, 0)]);
    }

    /// <summary>
    /// `C_TEPlayerAnimEvent::PostDataUpdate` (`c_tf_player.cpp`): `DoAnimationEvent` for a TF player who is not dormant,
    /// except the stun, pass-time and CYOA PDA events, which the client plays itself. A jump starts `m_bJumping`, which
    /// `HandleJumping` then answers with the push-off.
    /// </summary>
    [TestCase(false, PlayerAnimEvent.Jump, true)]
    [TestCase(true, PlayerAnimEvent.Jump, false)]
    [TestCase(false, PlayerAnimEvent.StunBegin, false)]
    public void PlayerAnimEvent_ToAPlayer_StartsHisJumpUnlessDormantOrIgnored(bool dormant, PlayerAnimEvent which, bool jumps) =>
        Jumps(AnimEvent(3, which), dormant).ShouldBe(jumps);

    /// <summary>
    /// `m_hPlayer.Get()` (`c_tf_player.cpp:461`): a handle names the player of its serial, 5 here, and nobody once his slot is another's.
    /// </summary>
    [TestCase(5, true)]
    [TestCase(4, false)]
    public void PlayerAnimEvent_ByHandle_StartsTheJumpOfThePlayerOfItsSerialAlone(int serial, bool jumps) =>
        Jumps(AnimEvent(3 | (serial << 11), PlayerAnimEvent.Jump, PlayerGestureFeed.PlayerHandleProperty)).ShouldBe(jumps);

    /// <summary>Behind the join of two recordings a handle has the second's serial, which the player held since the first has not (B1294).</summary>
    [Test]
    public void PlayerAnimEvent_ByAHandleOfTheSecondRecording_StartsTheJumpOfThePlayerHeld() =>
        Jumps(AnimEvent(3 | (4 << 11), PlayerAnimEvent.Jump, PlayerGestureFeed.PlayerHandleProperty), joined: true).ShouldBeTrue();

    /// <summary>Whether player 3, of serial 5, jumps at an event.</summary>
    private static bool Jumps(DecodedTempEntity anEvent, bool dormant = false, bool joined = false)
    {
        ClientEntityList list = new(_ => false);
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity enter = new(3, 1, 5, EntityUpdateType.Enter, []);
        table.Apply(enter);
        packets.Apply([enter], table, new ClientFrameClock(1f, 0.1f, 1f));
        list.Get(3)!.IsDormant = dormant;

        if (joined)
        {
            table.TablesReplaced();
        }

        list.PlayerAnimEvent(anEvent, table, curTime: 1f, alwaysLoser: false);

        return list.Gestures.HandleJumping(3, 0f, 0, false, false, false, 1.1, default).HasValue;
    }

    [Test]
    public void RunDue_BeforeTheFullUpdate_FiresNothingAndEmptiesTheQueue()
    {
        ClientEvents events = new();
        events.Queue(Effect(4), now: 1f, interpolation: 0.1f);
        List<DecodedTempEntity> fired = [];

        events.RunDue(2f, fullyConnected: false, fired, static (into, effect, _) => into.Add(effect));
        events.RunDue(2f, fullyConnected: true, fired, static (into, effect, _) => into.Add(effect));

        fired.ShouldBeEmpty();
    }
}
