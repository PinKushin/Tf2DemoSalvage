using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.AnimatedPlayer;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CTFPlayerAnimState`'s taunt and kart state (B899), each value worked out by hand from `tf_playeranimstate.cpp:421-486` and
/// `:821-944`. A pose parameter on −1..1 is stored as `( value + 1 ) / 2`.
/// </summary>
public sealed class TauntAndKartAnimStateConformanceTests
{
    private const int Forward = 1 << 3;
    private const int Back = 1 << 4;
    private const int Taunt = 1196;
    private const int NoTauntItem = 65535;
    private const string KartWord = "m_nPlayerCondEx2";
    private const int KartBit = 1 << (PlayerConditions.HalloweenKart - 64);

    private static ModelFacts Legs() => new([false], StaticProp: false, SequenceLoops: null)
    {
        PoseParameters = [new("move_x", -1f, 1f, 0f), new("move_y", -1f, 1f, 0f)],
    };

    /// <summary>
    /// `Taunt_ComputePoseParam_MoveX` (`:821-860`): 0.1 s of a 0.5 s acceleration is a step of 0.2 the way of the button, and
    /// `SimpleSpline` makes 0.2 and 0.4 into 0.104 and 0.352. Both buttons are none. With no acceleration time the step is +1
    /// for either button, back as well as forward. A released button goes back by the same step.
    /// </summary>
    [TestCase(Forward, 0.5f, 0.552f, 0.676f, 0.552f)]
    [TestCase(Back, 0.5f, 0.448f, 0.324f, 0.448f)]
    [TestCase(Forward | Back, 0.5f, 0.5f, 0.5f, 0.5f)]
    [TestCase(Back, 0f, 1f, 1f, 0.5f)]
    public void Update_AButtonHeldInAMovingTaunt_StepsMoveXByTheItemsAcceleration(
        int buttons, float acceleration, float first, float second, float released)
    {
        AnimatedPlayer player = new(
            Legs(),
            attribute: (definition, name) =>
                definition == Taunt && name == "taunt move acceleration time" ? BitConverter.SingleToInt32Bits(acceleration) : null);
        player.Receive(
            Property("DT_TFPlayerShared", "m_nPlayerCond", 1 << PlayerConditions.Taunting),
            Property("DT_TFPlayer", "m_bAllowMoveDuringTaunt", 1),
            Property("DT_TFPlayer", "m_nActiveTauntSlot", -1),
            Property("DT_TFPlayer", "m_iTauntItemDefIndex", NoTauntItem));
        player.List.ProcessOnDataChangedEvents(1f);
        player.Receive(Property("DT_TFPlayer", "m_iTauntItemDefIndex", Taunt));
        player.List.ProcessOnDataChangedEvents(1f);
        player.Entity.PlayerLocal.Buttons = buttons;

        player.Frame(1.1f, frameTime: 0.1f);
        float one = player.Entity.PoseParameters[0];
        player.Frame(1.2f, frameTime: 0.1f);
        float two = player.Entity.PoseParameters[0];
        player.Entity.PlayerLocal.Buttons = 0;
        player.Frame(1.3f, frameTime: 0.1f);

        new[] { one, two, player.Entity.PoseParameters[0] }.ShouldBe([first, second, released], tolerance: 0.00001f);
    }

    /// <summary>
    /// A predicted command's `SetTauntYaw` (`tf_player_shared.cpp:13201-13209`) moves the yaw to its own and the previous yaw to
    /// the one before it: 20 then 25 from a received 10. A second pass over the same commands ends at the same two.
    /// </summary>
    [Test]
    public void RunPrediction_CommandsThatTurnATaunt_LeaveTheLastTwoYaws()
    {
        AnimatedPlayer player = Predicting();
        player.Entity.TauntYaw = 10f;
        PredictedFrame frame = new(
        [
            new PredictedCommand(100, (0f, 0f, 0f), 10) { TauntYaw = 20f },
            new PredictedCommand(101, (0f, 0f, 0f), 11) { TauntYaw = 25f },
        ]);

        player.List.RunPrediction(frame);
        (float Yaw, float Previous) once = (player.Entity.TauntYaw, player.Entity.PrevTauntYaw);
        player.List.RunPrediction(frame);

        (once, player.Entity.TauntYaw, player.Entity.PrevTauntYaw).ShouldBe(((25f, 20f), 25f, 20f));

        // The yaw is one of the predicted fields, the previous one is not (`c_tf_player.cpp:3852`): a frame that runs nothing gives back the packet's.
        player.List.RunPrediction((PredictedFrame?)null);
        (player.Entity.TauntYaw, player.Entity.PrevTauntYaw).ShouldBe((0f, 20f));
    }

    /// <summary>A kart that starts inside something solid meets no plane, so its up steps to nothing; TF2 then has every angle 0 (`vector.h:2299-2306`).</summary>
    [Test]
    public void Update_AKartLongInsideSomethingSolid_StandsUpright()
    {
        AnimatedPlayer player = new(Legs(), ground: Vector3.Zero);
        player.Receive(Property("DT_TFPlayerShared", KartWord, KartBit));

        player.Frame(1f, frameTime: 10f);

        (float Pitch, float Yaw, float Roll) angles = player.Entity.AnimState!.RenderAngles;
        (angles.Pitch, angles.Roll).ShouldBe((0f, 0f));
    }

    /// <summary>
    /// `Vehicle_LeanAccel` (`:933-944`) once a command at the tick's frametime. From rest under 500: the velocity is
    /// 0.1 · 500 · 0.015 = 0.75 and the place 0.75 · 0.015 · 0.9 = 0.010125; then 1.4831098 and 0.0291345. A command run paused
    /// has a frametime of 0 and moves nothing from rest.
    /// </summary>
    [TestCase(false, 0.0291345f)]
    [TestCase(true, 0f)]
    public void RunPrediction_CommandsThatDriveAKart_LeanHimOncePerCommand(bool paused, float lean)
    {
        AnimatedPlayer player = Predicting();

        player.List.RunPrediction(new PredictedFrame(
        [
            new PredictedCommand(100, (0f, 0f, 0f), 10, Paused: paused) { VehicleLeanAccel = 500f },
            new PredictedCommand(paused ? 100 : 101, (0f, 0f, 0f), 11, Paused: paused) { VehicleLeanAccel = 500f },
        ]));

        player.Entity.AnimState!.VehicleLean.ShouldBe(lean, 0.00001f);
    }

    /// <summary>The lean is held to ±1 (`:943`).</summary>
    [TestCase(500f, 1f)]
    [TestCase(-500f, -1f)]
    public void VehicleLeanAccel_HeldLong_StopsAtOne(float acceleration, float lean)
    {
        PlayerAnimState state = new();

        for (int command = 0; command < 500; command++)
        {
            state.VehicleLeanAccel(acceleration, 0.015f);
        }

        state.VehicleLean.ShouldBe(lean);
    }

    /// <summary>
    /// In a kart `move_x` is the lean and `move_y` the turn speed, 0 in a demo (`:904-931`), written over the legs' own: a man
    /// running at 500 has full legs, and the same man in a kart has none. The control is he on foot.
    /// </summary>
    [TestCase(0, false)]
    [TestCase(KartBit, true)]
    public void Update_ARunningManInAKart_HasTheLeanForLegs(int word, bool leans)
    {
        AnimatedPlayer player = new(Legs(), recorder: true);
        player.Receive(Property("DT_TFPlayerShared", KartWord, word));
        player.Entity.Velocity[0] = 500f;
        player.Entity.AnimState!.VehicleLeanAccel(500f, 0.015f);

        player.Frame(1f);

        player.Entity.PoseParameters[0].ShouldBe(leans ? 0.5050625f : 1f, 0.0001f);
        player.Entity.PoseParameters[1].ShouldBe(0.5f, 0.0001f);
    }

    /// <summary>
    /// The kart's render angles (`:447-470`) on ground whose normal is (−0.6, 0, 0.8), which rises along +x. A frame long enough
    /// reaches it: facing up it he pitches −36.87, facing across it he rolls −36.87. In half a second the up moves 0.1 a
    /// component, to (−0.1, 0, 0.9), which pitches him atan( 0.09 / 0.81 ) = 6.34 up.
    /// </summary>
    [TestCase(0f, 10f, -36.8699f, 0f)]
    [TestCase(90f, 10f, 0f, -36.8699f)]
    [TestCase(0f, 0.5f, -6.3402f, 0f)]
    public void Update_AKartOnASlope_TiltsTowardTheGround(float tauntYaw, float frameTime, float pitch, float roll)
    {
        AnimatedPlayer player = new(Legs(), ground: new Vector3(-0.6f, 0f, 0.8f));
        player.Receive(Property("DT_TFPlayerShared", KartWord, KartBit), Property("DT_TFPlayer", "m_flTauntYaw", tauntYaw));

        player.Frame(1f, frameTime);

        (float Pitch, float Yaw, float Roll) angles = player.Entity.AnimState!.RenderAngles;
        angles.Pitch.ShouldBe(pitch, 0.001f);
        angles.Roll.ShouldBe(roll, 0.001f);
    }

    /// <summary>`OnRemoveHalloweenKart` stands him up again (`tf_player_shared.cpp:5560-5567`), which nothing else does.</summary>
    [Test]
    public void ProcessOnDataChangedEvents_AKartGone_ResetsTheTilt()
    {
        AnimatedPlayer player = new(Legs(), ground: new Vector3(-0.6f, 0f, 0.8f));
        player.Receive(Property("DT_TFPlayerShared", KartWord, KartBit));
        player.Frame(1f, frameTime: 10f);
        player.Frame(2f, frameTime: 10f);
        float tilted = player.Entity.AnimState!.RenderAngles.Pitch;
        player.Receive(Property("DT_TFPlayerShared", KartWord, 0));

        player.Frame(3f);

        (float Pitch, float Yaw, float Roll) angles = player.Entity.AnimState.RenderAngles;
        tilted.ShouldBe(-36.8699f, 0.001f, "the control: he was tilted");
        (angles.Pitch, angles.Roll).ShouldBe((0f, 0f));
    }

    /// <summary>The recorder, predictable, with commands from 10 on outstanding.</summary>
    private static AnimatedPlayer Predicting()
    {
        AnimatedPlayer player = new(Legs(), recorder: true);
        player.List.ClientPredicts = true;
        player.Entity.Predictable = true;
        player.List.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        return player;
    }
}
