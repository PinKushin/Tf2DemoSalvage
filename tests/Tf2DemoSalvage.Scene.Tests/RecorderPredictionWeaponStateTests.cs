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
        RecorderInputs recorder = Holding(Flamethrower(state: 2)) with { ActiveWeapon = 31 };

        RecorderPrediction.Restore(recorder, Interval, packetTick: 100).ActiveWeaponFiring.ShouldBeFalse();
    }

    [Test]
    public void Restore_TheHypeMeterAndAnOwnedBabyFace_AreCarried()
    {
        // m_flHypeMeter, and Weapon_OwnsThisID( TF_WEAPON_PEP_BRAWLER_BLASTER ) (tf_player_shared.cpp:11082) — owned,
        // not necessarily active.
        SceneItem babyFace = new(31, "CTFPEPBrawlerBlaster", 772, new EconAttributeWire([], [], false), IsWeapon: true);
        RecorderInputs recorder = new()
        {
            EntityIndex = 1, Team = 2, PlayerClass = 1, ActiveWeapon = 30, HypeMeter = 41.5f, Items = [Flamethrower(0), babyFace],
        };

        PredictedPlayer player = RecorderPrediction.Restore(recorder, Interval, packetTick: 100);

        player.HypeMeter.ShouldBe(41.5f);
        player.OwnsPepBrawlerBlaster.ShouldBeTrue();
        RecorderPrediction.Restore(recorder with { Items = [Flamethrower(0)] }, Interval, 100).OwnsPepBrawlerBlaster.ShouldBeFalse();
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
        // The third command switches, two ticks past the packet's curtime, so its own curtime is not the packet's.
        int jump = 5 + after;
        CommandBuffer input = new();
        input.ReadPacket(100, 2);
        for (int sequence = 3; sequence <= jump; sequence++)
        {
            input.ReadUserCmd(new RecordedUserCommand(
                sequence + 97, sequence, new UserCommand(
                    sequence, sequence + 97, 0f, 0f, 0f, sequence == jump ? 450f : 0f, 0f, 0f, sequence == jump ? 1u << 1 : 0u, 0,
                    sequence == 5 ? 30 : 0, 0, 0, 0, 0)));
        }

        (RecorderPrediction prediction, ClientEntityList list) = Scout(input, active: 31, tickBase: null);

        PredictedFrame frame = prediction.FrameThrough(jump + 97, input, list).ShouldNotBeNull();

        frame.Commands[^1].Velocity.Z.ShouldBe(dashes ? 268.3281572999747f - 6f : -12f * (after + 3), 1e-3f);
    }

    /// <summary>
    /// The host's weapon carries its own `m_flLastDeployTime` (D283 group G): no table sends or predicts it
    /// (`tf_weaponbase.cpp:169-248`), and only `Deploy` sets it (`:1319`). At tick base 100, curtime 1.5, a bat deployed at
    /// 0.78 is 0.72 s old, outside the Atomizer's window, and he dashes; at 0.81 it is 0.69 s old and he falls 12.
    /// </summary>
    /// <param name="deployed">The bat entity's stamp.</param>
    /// <param name="dashes">Whether the jump air-dashes.</param>
    [TestCase(0.78f, true)]
    [TestCase(0.81f, false)]
    public void FrameThrough_AHostsWeapon_ReadsItsOwnDeployTime(float deployed, bool dashes)
    {
        (RecorderPrediction prediction, CommandBuffer input, ClientEntityList list) = HostScout(active: 30, select: 0);
        list.Get(30)!.LastDeployTime = deployed;

        PredictedFrame frame = prediction.FrameThrough(101, input, list).ShouldNotBeNull();

        frame.Commands[^1].Velocity.Z.ShouldBe(dashes ? 268.3281572999747f - 6f : -12f, 1e-3f);
    }

    /// <summary>
    /// A switch the host's prediction runs stamps the weapon entity with that command's curtime, 1.5 at tick base 100, and the
    /// stamp outlives the run (`tf_weaponbase.cpp:1319`), as the engine's member does. A select of the weapon already held
    /// deploys nothing (`SelectItem`), so the stamp stays.
    /// </summary>
    /// <param name="active">The weapon he holds before the command.</param>
    /// <param name="stamp">The bat's stamp after.</param>
    [TestCase(31, 1.5f)]
    [TestCase(30, 0.25f)]
    public void FrameThrough_AHostsSwitch_StampsTheWeaponEntity(int active, float stamp)
    {
        (RecorderPrediction prediction, CommandBuffer input, ClientEntityList list) = HostScout(active, select: 30);
        list.Get(30)!.LastDeployTime = 0.25f;

        prediction.FrameThrough(101, input, list).ShouldNotBeNull();

        list.Get(30)!.LastDeployTime.ShouldBe(stamp);
    }

    /// <summary>
    /// The host's items are his own `m_Providers`' (D295), which `CAttributeManager`'s hooks walk
    /// (`attribute_manager.cpp:358-385`): the Atomizer bat entity, providing and deployed at 0.78, gives his spent air dash
    /// back; not in his list it gives no attribute and he does not dash, though it is his entity and his active weapon.
    /// </summary>
    /// <param name="provides">Whether the bat is in his provider list.</param>
    /// <param name="dashes">Whether the jump air-dashes.</param>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void FrameThrough_AHostsItemOutsideHisProviders_GivesNoAttribute(bool provides, bool dashes)
    {
        (RecorderPrediction prediction, CommandBuffer input, ClientEntityList list) = HostScout(active: 30, select: 0);
        list.Get(30)!.LastDeployTime = 0.78f;
        list.Get(1)!.Providers = provides ? [31, 30] : [31];

        PredictedFrame frame = prediction.FrameThrough(101, input, list).ShouldNotBeNull();

        frame.Commands[^1].Velocity.Z.ShouldBe(dashes ? 268.3281572999747f - 6f : -12f, 1e-3f);
    }

    /// <summary>
    /// A scout on the host's list with one air dash used at tick base 100, his bat 30 and a shotgun 31, and command 6
    /// jumping after the packet at 100 acknowledges 5.
    /// </summary>
    private static (RecorderPrediction Prediction, CommandBuffer Input, ClientEntityList List) HostScout(int active, int select)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        input.ReadUserCmd(new(101, 6, new UserCommand(6, 101, 0f, 0f, 0f, 450f, 0f, 0f, 1u << 1, 0, select, 0, 0, 0, 0)));
        (RecorderPrediction prediction, ClientEntityList list) = Scout(input, active, tickBase: 100);

        return (prediction, input, list);
    }

    /// <summary>A scout on a host's list over <paramref name="input"/>, one air dash used, providing his bat 30 and shotgun 31.</summary>
    private static (RecorderPrediction Prediction, ClientEntityList List) Scout(CommandBuffer input, int active, int? tickBase)
    {
        ClientEntityList list = new(_ => false) { Input = input, LocalPlayer = 1 };
        ClientEntity recorder = list.Create(1);
        recorder.IsPlayer = true;
        recorder.NetworkOrigin[2] = 1000f;
        recorder.Team = 2;
        recorder.PlayerClass = 1;
        recorder.MaxSpeed = 400f;
        recorder.ActiveWeapon = active;
        recorder.Movement = new SceneLocalMovement { AirDash = 1, TickBase = tickBase };
        recorder.Providers = [30, 31];
        ClientEntity batEntity = list.Create(30);
        batEntity.ClassName = "CTFBat";
        batEntity.Item = new SceneItem(30, "CTFBat", 450, new EconAttributeWire([], [], false), IsWeapon: true);
        ClientEntity shotgunEntity = list.Create(31);
        shotgunEntity.ClassName = "CTFShotgun";
        shotgunEntity.Item = new SceneItem(31, "CTFShotgun", 13, new EconAttributeWire([], [], false), IsWeapon: true);

        MapLevel level = RecorderPredictionFlagLayoutTests.EmptyWorld();
        AttributeHooks hooks = new(ItemSchema.Read(Encoding.UTF8.GetBytes(AtomizerSchema)));
        return (new RecorderPrediction(() => level) { Hooks = () => hooks }, list);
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

    private static RecorderInputs Holding(SceneItem weapon) =>
        new() { EntityIndex = 1, Team = 2, PlayerClass = 7, ActiveWeapon = 30, Items = [weapon] };
}
