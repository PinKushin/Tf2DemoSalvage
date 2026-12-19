using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// D283 group E: prediction reads the commands and acknowledgements the host has read (<see cref="CommandBuffer"/>), as
/// `CL_RunPrediction` reads `cl` (engine.dll `0x180092710`), where it is given one, and the timeline's lists, the control,
/// where not. A recorder in an empty world, airborne, a packet at 100 acknowledging command 5, commands 6 and 7 read at
/// 101 and 102: two ticks of gravity, <c>800 × 0.015 × 2 = 24</c> down; one tick, 12.
/// </summary>
public sealed class RecorderPredictionInputTests
{
    private const float Interval = 0.015f;

    [Test]
    public void VelocityThrough_TheHostsBufferHoldingWhatTheTimelineHolds_AgreesWithTheTimeline()
    {
        RecorderPrediction prediction = Prediction();
        CommandBuffer input = Buffer(6, 7);

        (prediction.VelocityThrough(102), prediction.VelocityThrough(102, input)).ShouldBe(((0f, 0f, -24f), (0f, 0f, -24f)));
    }

    [Test]
    public void FrameThrough_TheHostsBufferHoldingOneCommand_RunsOnlyThatOne()
    {
        RecorderPrediction prediction = Prediction();

        (prediction.FrameThrough(102)?.Commands.Count, prediction.FrameThrough(102, Buffer(6))?.Commands[^1].Velocity.Z).ShouldBe((2, -12f));
    }

    /// <summary>
    /// The answer is cached per tick AND per inputs: the same tick asked of the timeline, then of a buffer holding one
    /// command, then of that buffer once it has read the second, predicts each afresh (two ticks, one, two).
    /// </summary>
    [Test]
    public void MotionAt_TheSameTickFromOtherOrChangedInputs_PredictsAgain()
    {
        RecorderPrediction prediction = Prediction();
        CommandBuffer input = Buffer(6);
        float? fromTimeline = prediction.MotionAt(102)?.Velocity.Z;
        float? fromOne = prediction.MotionAt(102, input)?.Velocity.Z;

        input.ReadUserCmd(Command(102, 7));

        (fromTimeline, fromOne, prediction.MotionAt(102, input)?.Velocity.Z).ShouldBe((-24f, -12f, -24f));
    }

    /// <summary>
    /// The host's path stops past `lastoutgoingcommand` (`prediction.cpp:1617`): 7 read before 6 leaves 6 the last sent, so
    /// one command runs, 12 down. The control: read in order, both run, 24.
    /// </summary>
    /// <param name="first">The sequence read first.</param>
    /// <param name="second">The sequence read last.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(7, 6, -12f)]
    [TestCase(6, 7, -24f)]
    public void FrameThrough_AHostWhoseLastSentIsNotItsHighest_StopsPastTheLastSent(int first, int second, float fallen) =>
        (Prediction().FrameThrough(102, Buffer(first, second))?.Commands[^1].Velocity.Z).ShouldBe(fallen);

    /// <summary>
    /// `skipahead` counts from `outgoing_command − incoming_acknowledged` (`prediction.cpp:1448-1450`), not from the commands
    /// the loop reaches: a ring holding 7 and not 6 reaches none past the acknowledgement of 5 (`GetUserCmd` NULL,
    /// `:1625-1628`) and still has two outstanding. The control: holding 6 alone, one reached and one outstanding.
    /// </summary>
    [TestCase(7, 0, 2)]
    [TestCase(6, 1, 1)]
    public void FrameThrough_TheHostsBuffer_CountsOutstandingFromTheLastSent(int held, int reached, int outstanding)
    {
        PredictedFrame? frame = Prediction().FrameThrough(102, Buffer(held));

        (frame?.Commands.Count, frame?.Outstanding).ShouldBe((reached, outstanding));
    }

    /// <summary>
    /// **A paused frame predicts at a frame time of 0** (B949): `CPrediction::Update` takes `m_bEnginePaused =
    /// engine->IsPaused()` (`prediction.cpp:1714`) and `RunCommand` sets `gpGlobals->frametime` to 0 under it (`:895`), so
    /// both commands re-run and gravity takes nothing: he keeps the 0 he had. The control, not paused, falls 24.
    /// </summary>
    /// <param name="paused">Whether the server paused at 101.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(false, -24f)]
    [TestCase(true, 0f)]
    public void FrameThrough_APausedFrame_MovesAtAFrameTimeOfZero(bool paused, float fallen)
    {
        RecorderPrediction prediction = Prediction(paused ? 101 : null);

        PredictedFrame frame = prediction.FrameThrough(102).ShouldNotBeNull();

        (frame.Commands.Count, frame.Commands[^1].Velocity.Z).ShouldBe((2, fallen));
    }

    /// <summary>
    /// **A restored command keeps the pause it ran at** (B949): the engine restores the first `skipahead` commands from
    /// their slots (`ComputeFirstCommandToExecute`, `prediction.cpp:1434`), built when they ran, and runs only the rest at
    /// this frame's `m_bEnginePaused` (`:1714`); a command run paused takes a frame time of 0 (`:895`) and leaves his tick
    /// base, so the next one's curtime, where it was (`:975-978`). Command 6 last ran <paramref name="ranPaused"/>, the
    /// host restores <paramref name="skip"/> and is <paramref name="paused"/> now; one tick of gravity is 12 down. A slot
    /// no prediction filled holds no run, and its command takes the host's pause.
    /// </summary>
    /// <param name="ranPaused">Whether command 6's slot was built paused; null for never predicted.</param>
    /// <param name="skip">The host's `skipahead`.</param>
    /// <param name="paused">The host's pause now.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    /// <param name="sixPaused">Whether command 6 runs paused.</param>
    /// <param name="sevenPaused">Whether command 7 runs paused.</param>
    [TestCase(true, 1, false, -12f, true, false)]
    [TestCase(false, 1, false, -24f, false, false)]
    [TestCase(true, 0, false, -24f, false, false)]
    [TestCase(false, 1, true, -12f, false, true)]
    [TestCase(null, 1, true, 0f, true, true)]
    public void FrameThrough_ARestoredCommand_RunsAtThePauseItRanAt(
        bool? ranPaused, int skip, bool paused, float fallen, bool sixPaused, bool sevenPaused)
    {
        CommandBuffer input = Buffer(6, 7);
        if (ranPaused is { } ran)
        {
            input.MarkPredicted(6, ran);
        }

        PredictedFrame frame = Prediction().FrameThrough(102, input, (_ => skip, paused)).ShouldNotBeNull();

        // 7's curtime is 6's plus the frame time 6 ran at, in ticks.
        (frame.Commands[^1].Velocity.Z, frame.Commands[0].Paused, frame.Commands[1].Paused,
            frame.Commands[1].TickBase - frame.Commands[0].TickBase).ShouldBe((fallen, sixPaused, sevenPaused, sixPaused ? 0 : 1));
    }

    /// <summary>
    /// **A paused command does not move the stun fade's clock** (B949): prediction declines inside `StunMove`'s 0.2-second
    /// fade, measured from the last command's curtime, and a command run paused leaves his tick base, so curtime, where it
    /// was (`prediction.cpp:975-978`). A movement stun from the packet at 100 lasting 0.215 ends at 1.715: two ticks of
    /// commands reach 1.53, inside the fade, and it declines; paused they reach 1.5, outside, and it predicts.
    /// </summary>
    /// <param name="paused">Whether the server paused at 101.</param>
    /// <param name="predicts">Whether prediction runs.</param>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void FrameThrough_AStunEndingNearTheLastCommand_DeclinesOnlyInsideTheFade(bool paused, bool predicts)
    {
        ScenePlayer stunned = Recorder with
        {
            StunIndex = 0,
            Conditions = new PlayerConditions(1 << PlayerConditions.Stunned, 0, 0, 0, 0),
            StunFlags = 1, // TF_STUN_MOVEMENT, tf_shareddefs.h
            MovementStunTime = 0.215f,
            MovementStunParity = 1,
        };

        (Prediction(paused ? 101 : null, stunned).FrameThrough(102) is not null).ShouldBe(predicts);
    }

    /// <summary>
    /// The host's own list answers the pause (B949): asked with the list, prediction takes its `EnginePaused` for the
    /// commands it runs; a fresh list has predicted nothing, so it restores none (`skipahead` 0). Paused, neither command
    /// falls; the control falls 24.
    /// </summary>
    /// <param name="paused">The list's pause.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(false, -24f)]
    [TestCase(true, 0f)]
    public void FrameThrough_AHostsList_RunsAtItsPause(bool paused, float fallen)
    {
        CommandBuffer input = Buffer(6, 7);
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, EnginePaused = paused });

        PredictedFrame frame = Prediction().FrameThrough(102, input, list).ShouldNotBeNull();

        (frame.Commands[^1].Velocity.Z, frame.Commands[0].Paused, frame.Commands[1].Paused).ShouldBe((fallen, paused, paused));
    }

    /// <summary>
    /// The host's own list answers `gpGlobals->interval_per_tick` (D283 group G): asked with a list at 0.03 s, both
    /// commands run at its frame time, `800 × 0.03 × 2 = 48` down, where the timeline's 0.015 gives 24 (the control,
    /// <see cref="FrameThrough_AHostsList_RunsAtItsPause"/>).
    /// </summary>
    [Test]
    public void FrameThrough_AHostsListAtAnotherInterval_RunsAtItsInterval()
    {
        CommandBuffer input = Buffer(6, 7);
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, IntervalPerTick = 0.03f });

        Prediction().FrameThrough(102, input, list).ShouldNotBeNull().Commands[^1].Velocity.Z.ShouldBe(-48f);
    }

    /// <summary>
    /// The host's own list answers which `m_fFlags` list the demo was written with (B501, D283 group G). The recorder's
    /// `1&lt;&lt;3` is `FL_WATERJUMP` in the timeline's current list, a move this port declines; in a nine-bit list it is
    /// `FL_ONTRAIN`, and he falls. The flag is on his client entity alone, the timeline's player carrying none, so the
    /// declined case also holds that the host's ask restores him from his own entity, as `CPrediction::_Update` restores the
    /// local player's (`prediction.cpp:1781-1786`; D283 group G step 3).
    /// </summary>
    /// <param name="nineBit">Whether the list holds the nine-bit layout.</param>
    /// <param name="predicts">Whether prediction answers.</param>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void FrameThrough_AHostsListWithItsFlagLayout_ReadsTheWaterJumpThroughIt(bool nineBit, bool predicts)
    {
        CommandBuffer input = Buffer(6, 7);
        ClientEntityList list = WithRecorder(
            new(_ => false)
            {
                Input = input,
                FlagLayout = nineBit ? PlayerFlagLayout.OrangeBox : PlayerFlagLayout.Current,
            },
            flags: 1 << 3);

        (Prediction().FrameThrough(102, input, list) is not null).ShouldBe(predicts);
    }

    /// <summary>
    /// The host's own list answers the server's convars (D283 group G): its `sv_gravity` as read, the engine's global
    /// state when prediction runs, where the timeline's are the defaults. At 400 two commands fall 12; the control, with no
    /// `net_SetConVar`, falls 24.
    /// </summary>
    /// <param name="gravity">The `sv_gravity` the host has read; null for none.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(null, -24f)]
    [TestCase("400", -12f)]
    public void FrameThrough_AHostsListWithItsConVars_MovesUnderThem(string? gravity, float fallen)
    {
        CommandBuffer input = Buffer(6, 7);
        Core.Net.ServerConVars conVars = new();
        if (gravity is not null)
        {
            conVars.Apply(new Core.Net.SetConVarMessage([new("sv_gravity", gravity)]));
        }

        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, ConVars = conVars });

        Prediction().FrameThrough(102, input, list).ShouldNotBeNull().Commands[^1].Velocity.Z.ShouldBe(fallen);
    }

    /// <summary>
    /// The host's own list answers `IsLoser()` (D283 group G), off its game rules: a red recorder ducking on the ground
    /// after blue's win cannot move (`CTFGameMovement::HandleDuckingSpeedCrop`, `tf_gamemovement.cpp:3375-3383`), and with
    /// no game rules proxy received `TFGameRules()` is null and he is no loser (`tf_player_shared.cpp:13659`), so he
    /// moves. The timeline carries no rules in either case.
    /// </summary>
    /// <param name="rulesReceived">Whether the list has received the proxy.</param>
    /// <param name="moves">Whether the command moves him along the ground.</param>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void FrameThrough_AHostsListWithItsGameRules_CropsALosersDuck(bool rulesReceived, bool moves)
    {
        const int OnGroundDucking = 3; // FL_ONGROUND | FL_DUCKING, const.h:148-149
        const uint InDuck = 1 << 2; // IN_DUCK, in_buttons.h
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        RecordedUserCommand command = Command(101, 6);
        input.ReadUserCmd(command with { Command = command.Command with { ForwardMove = 400f, Buttons = InDuck } });
        ClientEntityList list = WithRecorder(
            new(_ => false) { Input = input, GameRules = new GameRulesState(5, SceneTeams.Blu, false, -1, rulesReceived) },
            flags: OnGroundDucking);
        list.Get(Recorder.EntityIndex)!.NetworkOrigin[2] = 0.03125f; // standing on the floor, as TfGameMovementConformanceTests.Standing

        PredictedCommand ran = Prediction(level: Floor()).FrameThrough(101, input, list).ShouldNotBeNull().Commands.ShouldHaveSingleItem();

        (ran.Velocity.X != 0f).ShouldBe(moves);
    }

    /// <summary>
    /// The host's own entities are the world his movement meets (D283 group G): a blue player standing half a unit past
    /// his box stops a red recorder's first step on a floor, which would carry him 0.9 units (`sv_accelerate` 10 ×
    /// 0.015 × 400 = 60 a second). The timeline holds no such player. The control: the same player out of the
    /// partition, dormant, and he walks.
    /// </summary>
    /// <param name="dormant">Whether the blue player is dormant.</param>
    /// <param name="blocked">Whether the step is stopped.</param>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void FrameThrough_AHostsListWithAnEnemyAhead_IsStoppedByHim(bool dormant, bool blocked)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        RecordedUserCommand command = Command(101, 6);
        input.ReadUserCmd(command with { Command = command.Command with { ForwardMove = 400f } });
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input }, flags: 1);
        list.Get(Recorder.EntityIndex)!.NetworkOrigin[2] = 0.03125f;
        ClientEntity enemy = list.Create(2);
        enemy.IsPlayer = true;
        enemy.IsDormant = dormant;
        enemy.Team = 3;
        enemy.Origin[0] = 48.5f;
        enemy.Origin[2] = 0.03125f;

        PredictedCommand ran = Prediction(level: Floor()).FrameThrough(101, input, list)
            .ShouldNotBeNull().Commands.ShouldHaveSingleItem();

        (ran.Velocity.X < 1f).ShouldBe(blocked);
    }

    /// <summary>
    /// The player his grappling hook holds is the host's own entity (D283 group G): with player 2 in the partition
    /// prediction places the hook and runs; with him dormant it cannot place it and declines (B450), where the timeline
    /// holds neither.
    /// </summary>
    /// <param name="dormant">Whether player 2 is dormant.</param>
    /// <param name="predicts">Whether prediction answers.</param>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void FrameThrough_AHostsListWithHisHookOnAPlayer_PlacesItOnTheHostsPlayer(bool dormant, bool predicts)
    {
        CommandBuffer input = Buffer(6, 7);
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input });
        list.Get(Recorder.EntityIndex)!.GrapplingHookTarget = 2;
        ClientEntity hooked = list.Create(2);
        hooked.IsPlayer = true;
        hooked.IsDormant = dormant;
        hooked.Team = 3;
        hooked.Origin[0] = 500f;

        (Prediction().FrameThrough(102, input, list) is not null).ShouldBe(predicts);
    }

    /// <summary>
    /// The host's player carries his active stun and `StunMove`'s own members (D283 group G): `GetAmountStunned` reads the
    /// mirror `UpdateLegacyStunSystem` left (`tf_player_shared.cpp:9938-9946`), not the networked amount, which is 0 here,
    /// and `StunMove` (`tf_gamemovement.cpp:563-608`) starts from the lerp state the last prediction left and leaves its own.
    /// At tick base 1000 (curtime 15) a full stun stops his first step and starts a fade there; with none he steps 60
    /// (`sv_accelerate` 10 × 0.015 × 400); 0.1 s into a fade left by an earlier run he steps half that.
    /// </summary>
    /// <param name="expire">The mirror's `flExpireTime`.</param>
    /// <param name="lastChange">`m_flLastMovementStunChange` as the last run left it.</param>
    /// <param name="velocity">His velocity after the command.</param>
    /// <param name="lerp">`m_flStunLerpTarget` after.</param>
    /// <param name="change">`m_flLastMovementStunChange` after.</param>
    /// <param name="fadeOut">`m_bStunNeedsFadeOut` after.</param>
    /// <param name="mirroredFlags">The mirror's `iStunFlags`; the networked `m_iStunFlags` is `TF_STUN_MOVEMENT` throughout.</param>
    [TestCase(100f, 1, 0f, 0f, 1f, 15f, true)]
    [TestCase(100f, 0, 0f, 60f, 0f, 0f, false)]
    [TestCase(0f, 1, 0f, 60f, 0f, 0f, false)]
    [TestCase(0f, 1, 14.9f, 30f, 1f, 14.9f, false)]
    public void FrameThrough_AHostsListWithHisStun_RunsTheHostsStunState(
        float expire, int mirroredFlags, float lastChange, float velocity, float lerp, float change, bool fadeOut)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        RecordedUserCommand command = Command(101, 6);
        input.ReadUserCmd(command with { Command = command.Command with { ForwardMove = 400f } });
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input }, flags: 1);
        ClientEntity recorder = list.Get(Recorder.EntityIndex)!;
        recorder.NetworkOrigin[2] = 0.03125f;
        recorder.Movement = new SceneLocalMovement { TickBase = 1000 };
        recorder.StunIndex = 0;
        recorder.StunFlags = 1; // TF_STUN_MOVEMENT, tf_shareddefs.h
        recorder.MovementStunAmount = 0;
        recorder.Conditions = new PlayerConditions(1 << PlayerConditions.Stunned, 0, 0, 0, 0);
        recorder.ActiveStun = (expire, 255, mirroredFlags);
        recorder.StunLerpTarget = lastChange == 0f ? 0f : 1f;
        recorder.LastMovementStunChange = lastChange;

        PredictedCommand ran = Prediction(level: Floor()).FrameThrough(101, input, list).ShouldNotBeNull().Commands.ShouldHaveSingleItem();

        ran.Velocity.X.ShouldBe(velocity, tolerance: 0.001f);
        (recorder.StunLerpTarget, recorder.StunNeedsFadeOut).ShouldBe((lerp, fadeOut));
        recorder.LastMovementStunChange.ShouldBe(change, tolerance: 0.0001f);
    }

    /// <summary>A floor: everything below z = 0 is solid.</summary>
    private static MapLevel Floor() => new(
        null, null, null, new Dictionary<int, string>(), TfGameMovementConformanceTests.HalfSpace(0f, 0f, 1f, 0f), null, null,
        [], [], [], [], null, default);

    /// <summary>The list with the recorder's client entity as <see cref="Recorder"/> is on the timeline, his flags given.</summary>
    private static ClientEntityList WithRecorder(ClientEntityList list, int flags = 0)
    {
        list.LocalPlayer = Recorder.EntityIndex;
        ClientEntity recorder = list.Create(Recorder.EntityIndex);
        recorder.IsPlayer = true;
        recorder.NetworkOrigin[2] = Recorder.Z;
        recorder.Team = 2;
        recorder.PlayerClass = 1;
        recorder.Flags = flags;
        recorder.MaxSpeed = Recorder.MaxSpeed;
        return list;
    }

    /// <summary>
    /// **The tick base is carried as an integer** (B949): `m_nTickBase` is an int the engine increments once per unpaused
    /// command (`prediction.cpp:975-978`) and compares exactly (`predictioncopy.cpp:653-678`). At a networked tick base of
    /// 2,208,000, about nine hours into a server, a float curtime is 33,120 seconds, where one unit in the last place is
    /// about a quarter of a tick, so a tick base read back from a float drifts; twenty commands from it run at exactly
    /// 2,208,000 to 2,208,019.
    /// </summary>
    [Test]
    public void FrameThrough_ALargeTickBase_CountsEveryCommandExactly()
    {
        const int Base = 2_208_000;
        ScenePlayer recorder = Recorder with { Movement = new SceneLocalMovement { TickBase = Base } };
        CommandBuffer input = Buffer([.. Enumerable.Range(6, 20)]);

        PredictedFrame frame = Prediction(player: recorder).FrameThrough(102, input, (_ => 0, false)).ShouldNotBeNull();

        frame.Commands.Select(command => command.TickBase).ShouldBe(Enumerable.Range(Base, 20));
    }

    /// <summary>
    /// **The stun fade's last command time is the integer tick base's** (B949): at a packet and tick base of 2,208,000,
    /// twenty unpaused commands end at tick base 2,208,020, curtime 33,120.3, so the fade reaches 33,120.5. A movement
    /// stun lasting 0.507 from the packet ends past it and prediction runs; 0.493 ends inside it and prediction declines.
    /// Both sit two units in the last place (1/256 at that magnitude) from the boundary. Accumulated as a float instead,
    /// each 0.015 rounds to 1/64, the sum lands 0.0125 late, and both decline.
    /// </summary>
    /// <param name="duration">`m_flMovementStunTime`.</param>
    /// <param name="predicts">Whether prediction runs.</param>
    [TestCase(0.493f, false)]
    [TestCase(0.507f, true)]
    public void FrameThrough_AStunAtALargeTickBase_DeclinesOnlyInsideTheFade(float duration, bool predicts)
    {
        const int Base = 2_208_000;
        ScenePlayer stunned = Recorder with
        {
            StunIndex = 0,
            Conditions = new PlayerConditions(1 << PlayerConditions.Stunned, 0, 0, 0, 0),
            StunFlags = 1, // TF_STUN_MOVEMENT, tf_shareddefs.h
            MovementStunTime = duration,
            MovementStunParity = 1,
            Movement = new SceneLocalMovement { TickBase = Base },
        };
        DemoTimeline timeline = DemoTimeline.ForRecorder(
            [new TimelineFrame(Base, [stunned])],
            PlayerFlagLayout.Current,
            [.. Enumerable.Range(1, 20).Select(offset => Command(Base + offset, 5 + offset))],
            [(Base, 5)],
            Interval,
            new ClientClock());
        MapLevel level = RecorderPredictionFlagLayoutTests.EmptyWorld();

        (new RecorderPrediction(timeline, () => level).FrameThrough(Base + 20) is not null).ShouldBe(predicts);
    }

    [Test]
    public void FrameThrough_TheHostsBufferWithNoPacket_IsNull() =>
        Prediction().FrameThrough(102, new CommandBuffer()).ShouldBeNull();

    private static readonly ScenePlayer Recorder = new(1, 0f, 0f, 1000f, 2, 125, 1, Flags: 0, MaxSpeed: 400f);

    private static RecorderPrediction Prediction(int? pausedFrom = null, ScenePlayer? player = null, MapLevel? level = null)
    {
        ScenePlayer recorder = player ?? Recorder;
        ClientClock clock = new();
        if (pausedFrom is { } from)
        {
            clock.Pause(from, paused: true);
        }

        DemoTimeline timeline = DemoTimeline.ForRecorder(
            [new TimelineFrame(100, [recorder])],
            PlayerFlagLayout.Current,
            [Command(101, 6), Command(102, 7)],
            [(100, 5)],
            Interval,
            clock);

        MapLevel world = level ?? RecorderPredictionFlagLayoutTests.EmptyWorld();

        return new RecorderPrediction(timeline, () => world);
    }

    private static CommandBuffer Buffer(params int[] sequences)
    {
        CommandBuffer buffer = new();
        buffer.ReadPacket(100, 5);
        foreach (int sequence in sequences)
        {
            buffer.ReadUserCmd(Command(95 + sequence, sequence));
        }

        return buffer;
    }

    private static RecordedUserCommand Command(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));
}
