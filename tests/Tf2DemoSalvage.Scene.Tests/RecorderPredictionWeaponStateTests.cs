using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What prediction restores for B450's last movement inputs: the weapon's fire state, the hype meter, the Baby Face's
/// Blaster, and the active weapon's last deploy time — each as the client holds it.
/// </summary>
public sealed class RecorderPredictionWeaponStateTests
{
    private const float Interval = 0.015f;

    [Test]
    public void Restore_AFlameThrowerInFtStateFiring_IsFiring()
    {
        // IsFiring() is m_iWeaponState == FT_STATE_FIRING (tf_weapon_flamethrower.h:36, :92), networked and predicted
        // (tf_weapon_flamethrower.cpp:200, :216).
        PredictedPlayer player = RecorderPrediction.Restore(Holding(Flamethrower(state: 2)), Interval, packetTick: 100);

        player.ActiveWeaponFiring.ShouldBeTrue();
    }

    [Test]
    public void Restore_AFlameThrowerStartingToFire_IsNotFiring()
    {
        // FT_STATE_STARTFIRING (1) is not FT_STATE_FIRING (2).
        RecorderPrediction.Restore(Holding(Flamethrower(state: 1)), Interval, packetTick: 100).ActiveWeaponFiring.ShouldBeFalse();
    }

    [Test]
    public void Restore_AFlameThrowerNotActive_IsNotFiring()
    {
        // GetActiveTFWeapon()->IsFiring(): an owned but holstered flamethrower is not asked.
        ScenePlayer recorder = Holding(Flamethrower(state: 2)) with { ActiveWeapon = 31 };

        RecorderPrediction.Restore(recorder, Interval, packetTick: 100).ActiveWeaponFiring.ShouldBeFalse();
    }

    [Test]
    public void Restore_TheHypeMeterAndAnOwnedBabyFace_AreCarried()
    {
        // m_flHypeMeter, and Weapon_OwnsThisID( TF_WEAPON_PEP_BRAWLER_BLASTER ) (tf_player_shared.cpp:11082) — owned,
        // not necessarily active.
        SceneItem babyFace = new(31, "CTFPEPBrawlerBlaster", 772, new EconAttributeWire([], [], false), IsWeapon: true);
        ScenePlayer recorder = new(1, 0f, 0f, 0f, 2, 125, 1, ActiveWeapon: 30) { HypeMeter = 41.5f, Items = [Flamethrower(0), babyFace] };

        PredictedPlayer player = RecorderPrediction.Restore(recorder, Interval, packetTick: 100);

        player.HypeMeter.ShouldBe(41.5f);
        player.OwnsPepBrawlerBlaster.ShouldBeTrue();
        RecorderPrediction.Restore(recorder with { Items = [Flamethrower(0)] }, Interval, 100).OwnsPepBrawlerBlaster.ShouldBeFalse();
    }

    [Test]
    public void LastDeployTime_ASwitchToTheActiveWeaponInTheWindow_IsThatCommandsCurtime()
    {
        // CPrediction::RunCommand selects the weapon before the movement (prediction.cpp:903-910), and Deploy sets
        // m_flLastDeployTime = gpGlobals->curtime (tf_weaponbase.cpp:1319), which no table sends or predicts (:169-248). Command 11 runs at 1.5, so command 8 ran at
        // 1.5 − 3 · 0.015.
        float? deployed = RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 10, activeWeapon: 30, activeBefore: _ => 31, tickBase: 100, Interval);

        deployed.ShouldNotBeNull().ShouldBe(1.455f, 1e-4f);
    }

    /// <summary>
    /// A command run paused leaves the tick base where it was (`prediction.cpp:975-978`; B949), so it puts no tick between
    /// the switch and now: commands 9 and 10 paused leave command 8 one tick before command 11's 1.5. The control, none
    /// paused, is three ticks.
    /// </summary>
    [TestCase(false, 1.455f)]
    [TestCase(true, 1.485f)]
    public void LastDeployTime_PausedCommandsSinceTheSwitch_AddNoTime(bool paused, float expected)
    {
        float? deployed = RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 10, activeWeapon: 30, activeBefore: _ => 31, tickBase: 100, Interval,
            sequence => paused && sequence is 9 or 10);

        deployed.ShouldNotBeNull().ShouldBe(expected, 1e-4f);
    }

    /// <summary>
    /// Prediction hands the ring's per-command pause to the deploy time (B949), which the Atomizer's third jump reads
    /// (`tf_player_shared.cpp:12867-12873`). A scout with one air dash used, holding a bat whose `air_dash_count` adds 1,
    /// switched to it at command 4; the packet at 100 acknowledges 50, and command 51 jumps. Unpaused, the switch is 47
    /// ticks back, 0.705 s, outside the 0.7 s window, so he dashes; with commands 20 and 21 run paused it is 45 ticks,
    /// 0.675 s, inside it, so he does not.
    /// </summary>
    [TestCase(false, 2)]
    [TestCase(true, 1)]
    public void FrameThrough_PausedCommandsSinceTheSwitch_MoveTheAtomizersWindow(bool paused, int airDash)
    {
        SceneItem bat = new(30, "CTFBat", 450, new EconAttributeWire([], [], false), IsWeapon: true);
        ScenePlayer scout = new(1, 0f, 0f, 1000f, 2, 125, 1, Flags: 0, MaxSpeed: 400f, ActiveWeapon: 30)
        {
            Items = [bat], Movement = new SceneLocalMovement { AirDash = 1 },
        };
        List<RecordedUserCommand> commands = [.. Enumerable.Range(1, 52).Select(sequence => new RecordedUserCommand(
            sequence + 50, sequence, new UserCommand(
                sequence, sequence + 50, 0f, 0f, 0f, sequence == 51 ? 450f : 0f, 0f, 0f, sequence == 51 ? 1u << 1 : 0u, 0,
                sequence == 4 ? 30 : 0, 0, 0, 0, 0)))];

        CommandBuffer input = new();
        input.ReadPacket(99, 2);
        foreach (RecordedUserCommand command in commands.Take(50))
        {
            input.ReadUserCmd(command);
        }

        input.ReadPacket(100, 50);
        input.ReadUserCmd(commands[50]);
        input.ReadUserCmd(commands[51]);
        if (paused)
        {
            input.MarkPredicted(20, paused: true);
            input.MarkPredicted(21, paused: true);
        }

        DemoTimeline timeline = DemoTimeline.ForRecorder(
            [new TimelineFrame(99, [scout with { ActiveWeapon = 31 }]), new TimelineFrame(100, [scout])],
            PlayerFlagLayout.Current, commands, [(99, 2), (100, 50)], Interval, new ClientClock());
        MapLevel level = RecorderPredictionFlagLayoutTests.EmptyWorld();
        AttributeHooks hooks = new(ItemSchema.Read(Encoding.UTF8.GetBytes(AtomizerSchema)));
        RecorderPrediction prediction = new(timeline, () => level) { Hooks = () => hooks };

        PredictedFrame frame = prediction.FrameThrough(102, input).ShouldNotBeNull();

        frame.Commands[0].Velocity.Z.ShouldBe(airDash == 2 ? 268.3281572999747f - 6f : -12f, 1e-3f);
    }

    /// <summary>
    /// A switch among the commands prediction runs stamps the curtime that command runs at, its tick base's
    /// (`prediction.cpp:894`, `:903-910`; B949), and the jump <paramref name="after"/> ticks later reads its own: 48 ticks,
    /// 0.72 s, is outside the Atomizer's 0.7 s window and he dashes; 46, 0.69 s, is inside and he falls on, 12 a tick.
    /// </summary>
    /// <param name="after">Ticks from the switch to the jump.</param>
    /// <param name="dashes">Whether the jump air-dashes.</param>
    [TestCase(48, true)]
    [TestCase(46, false)]
    public void FrameThrough_ASwitchAmongThePredictedCommands_StampsItsOwnCurtime(int after, bool dashes)
    {
        SceneItem bat = new(30, "CTFBat", 450, new EconAttributeWire([], [], false), IsWeapon: true);
        ScenePlayer scout = new(1, 0f, 0f, 1000f, 2, 125, 1, Flags: 0, MaxSpeed: 400f, ActiveWeapon: 31)
        {
            Items = [bat], Movement = new SceneLocalMovement { AirDash = 1 },
        };
        // The third command switches, two ticks past the packet's curtime, so its own curtime is not the packet's.
        int jump = 5 + after;
        List<RecordedUserCommand> commands = [.. Enumerable.Range(3, after + 3).Select(sequence => new RecordedUserCommand(
            sequence + 97, sequence, new UserCommand(
                sequence, sequence + 97, 0f, 0f, 0f, sequence == jump ? 450f : 0f, 0f, 0f, sequence == jump ? 1u << 1 : 0u, 0,
                sequence == 5 ? 30 : 0, 0, 0, 0, 0)))];
        DemoTimeline timeline = DemoTimeline.ForRecorder(
            [new TimelineFrame(100, [scout])], PlayerFlagLayout.Current, commands, [(100, 2)], Interval, new ClientClock());
        MapLevel level = RecorderPredictionFlagLayoutTests.EmptyWorld();
        AttributeHooks hooks = new(ItemSchema.Read(Encoding.UTF8.GetBytes(AtomizerSchema)));
        RecorderPrediction prediction = new(timeline, () => level) { Hooks = () => hooks };

        PredictedFrame frame = prediction.FrameThrough(jump + 97).ShouldNotBeNull();

        frame.Commands[^1].Velocity.Z.ShouldBe(dashes ? 268.3281572999747f - 6f : -12f * (after + 3), 1e-3f);
    }

    /// <summary>`items_game.txt`'s attribute 250; item 450 is the Atomizer's definition, given only that attribute.</summary>
    private const string AtomizerSchema = """
        "items_game"
        {
            "attributes"
            {
                "250" { "name" "air dash count" "attribute_class" "air_dash_count" "description_format" "value_is_additive" }
            }
            "items"
            {
                "450" { "name" "an atomizer" "attributes" { "air dash count" { "attribute_class" "air_dash_count" "value" "1" } } }
            }
        }
        """;

    [Test]
    public void LastDeployTime_ASelectOfTheWeaponAlreadyHeld_IsNoDeploy()
    {
        // SelectItem returns when the item is already active, so nothing deploys.
        RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 10, activeWeapon: 30, activeBefore: _ => 30, tickBase: 100, Interval)
            .ShouldBeNull();
    }

    [Test]
    public void LastDeployTime_ASwitchOlderThanTheAtomizersWindow_IsNotLookedFor()
    {
        // 0.7 s is 47 ticks: command 8 ran 53 commands before command 61, outside anything CanAirDash asks.
        RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30, count: 70), acknowledged: 60, activeWeapon: 30, activeBefore: _ => 31, tickBase: 100, Interval)
            .ShouldBeNull();
    }

    /// <remarks>
    /// `FL_WATERJUMP` is `1&lt;&lt;2` in the nine-bit orangebox list and `1&lt;&lt;3` once `FL_ANIMDUCKING` took `1&lt;&lt;2`
    /// (const.h:150-155) — so a current demo's crouch transition is not a water jump, and an old demo's water jump is.
    /// </remarks>
    [TestCase(1 << 2, true, TestName = "WaterJumping_BitTwoInANineBitDemo_IsAWaterJump")]
    [TestCase(1 << 3, false, TestName = "WaterJumping_BitThreeInANineBitDemo_IsOnATrain")]
    public void WaterJumping_InANineBitDemo_ReadsTheFlagAtItsBit(int flags, bool expected) =>
        RecorderPrediction.WaterJumping(flags, PlayerFlagLayout.OrangeBox).ShouldBe(expected);

    [TestCase(1 << 3, true, TestName = "WaterJumping_BitThreeInAnElevenBitDemo_IsAWaterJump")]
    [TestCase(1 << 2, false, TestName = "WaterJumping_BitTwoInAnElevenBitDemo_IsAnimDucking")]
    public void WaterJumping_InAnElevenBitDemo_ReadsTheFlagAtItsBit(int flags, bool expected) =>
        RecorderPrediction.WaterJumping(flags, PlayerFlagLayout.Current).ShouldBe(expected);

    private static SceneItem Flamethrower(int state) =>
        new(30, "CTFFlameThrower", 21, new EconAttributeWire([], [], false), IsWeapon: true) { FlameThrowerState = state };

    private static ScenePlayer Holding(SceneItem weapon) => new(1, 0f, 0f, 0f, 2, 175, 7, ActiveWeapon: 30) { Items = [weapon] };

    /// <summary>
    /// The deploy time is the curtime the switching command ran at, one multiply of its tick base (`prediction.cpp:894`,
    /// `tf_weaponbase.cpp:1319`; B949): command 8, three ticks before 4,369,064 (about eighteen hours into a server), ran at
    /// 4,369,061 × 0.015 = 65,535.9140625 in floats. Subtracting three ticks from the later curtime instead gives
    /// 65,535.91015625, a unit in the last place off, which moves the Atomizer's 0.7 s verdict at that magnitude.
    /// </summary>
    [Test]
    public void LastDeployTime_ALargeTickBase_IsOneMultiplyOfTheSwitchesTickBase() =>
        RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 10, activeWeapon: 30, activeBefore: _ => 31, tickBase: 4_369_064, Interval)
            .ShouldBe(65535.9140625f);

    /// <summary>
    /// The walk back stops at the Atomizer's window, ⌈0.7 / 0.015⌉ = 47 ticks, however far the acknowledgement is past the
    /// last recorded command: a gap of 100,000 sequences asks the ring about 48 of them, the 48th putting it past the
    /// window, and finds no deploy.
    /// </summary>
    [Test]
    public void LastDeployTime_AGapFarPastTheWindow_AsksOnlyTheWindow()
    {
        int asked = 0;

        float? deployed = RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 100_000, activeWeapon: 30, activeBefore: _ => 31, tickBase: 100, Interval,
            _ => ++asked < 0);

        (deployed, asked).ShouldBe((null, 48));
    }

    /// <summary>
    /// A paused command adds no tick, so across a pause the window never fills; the walk stops instead at the ring's
    /// `MULTIPLAYER_BACKUP` (90) sequences, the furthest it can answer for, and finds no deploy.
    /// </summary>
    [Test]
    public void LastDeployTime_APauseFarPastTheRing_AsksOnlyTheRing()
    {
        int asked = 0;

        float? deployed = RecorderPrediction.LastDeployTime(
            Commands(switchAt: 8, to: 30), acknowledged: 100_000, activeWeapon: 30, activeBefore: _ => 31, tickBase: 100, Interval,
            _ => ++asked > 0);

        (deployed, asked).ShouldBe((null, 90));
    }

    private static List<RecordedUserCommand> Commands(int switchAt, int to, int count = 12) =>
        [.. Enumerable.Range(1, count).Select(sequence => new RecordedUserCommand(
            sequence, sequence, new UserCommand(sequence, sequence, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, sequence == switchAt ? to : 0, 0, 0, 0, 0)))];
}
