using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// D283 group E and G: prediction reads the commands and acknowledgements the host has read (<see cref="CommandBuffer"/>)
/// and the host's own entity list, as `CL_RunPrediction` reads `cl` (engine.dll `0x180092710`). A recorder in an empty
/// world, airborne, a packet at 100 acknowledging command 5, commands 6 and 7 read at 101 and 102: two ticks of gravity,
/// <c>800 × 0.015 × 2 = 24</c> down; one tick, 12.
/// </summary>
public sealed class RecorderPredictionInputTests
{
    /// <summary>
    /// The host's path stops past `lastoutgoingcommand` (`prediction.cpp:1617`): 7 read before 6 leaves 6 the last sent, so
    /// one command runs, 12 down. The control: read in order, both run, 24.
    /// </summary>
    /// <param name="first">The sequence read first.</param>
    /// <param name="second">The sequence read last.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(7, 6, -12f)]
    [TestCase(6, 7, -24f)]
    public void FrameThrough_AHostWhoseLastSentIsNotItsHighest_StopsPastTheLastSent(int first, int second, float fallen)
    {
        CommandBuffer input = Buffer(first, second);

        (Prediction().FrameThrough(102, input, Host(input))?.Commands[^1].Velocity.Z).ShouldBe(fallen);
    }

    /// <summary>
    /// `skipahead` counts from `outgoing_command − incoming_acknowledged` (`prediction.cpp:1448-1450`), not from the commands
    /// the loop reaches: a ring holding 7 and not 6 reaches none past the acknowledgement of 5 (`GetUserCmd` NULL,
    /// `:1625-1628`) and still has two outstanding. The control: holding 6 alone, one reached and one outstanding.
    /// </summary>
    [TestCase(7, 0, 2)]
    [TestCase(6, 1, 1)]
    public void FrameThrough_TheHostsBuffer_CountsOutstandingFromTheLastSent(int held, int reached, int outstanding)
    {
        CommandBuffer input = Buffer(held);
        PredictedFrame? frame = Prediction().FrameThrough(102, input, Host(input));

        (frame?.Commands.Count, frame?.Outstanding).ShouldBe((reached, outstanding));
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

        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, EnginePaused = paused });
        PredictedFrame frame = Prediction().FrameThrough(102, input, list, _ => skip).ShouldNotBeNull();

        // 7's curtime is 6's plus the frame time 6 ran at, in ticks.
        (frame.Commands[^1].Velocity.Z, frame.Commands[0].Paused, frame.Commands[1].Paused,
            frame.Commands[1].TickBase - frame.Commands[0].TickBase).ShouldBe((fallen, sixPaused, sevenPaused, sixPaused ? 0 : 1));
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
    /// commands run at its frame time, `800 × 0.03 × 2 = 48` down, where 0.015 gives 24 (the control,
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
    /// `1&lt;&lt;3` is `FL_WATERJUMP` in the demo's current list, a move this port declines; in a nine-bit list it is
    /// `FL_ONTRAIN`, and he falls. The flag is on his client entity alone, the demo's player carrying none, so the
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
    /// state when prediction runs, where the demo's are the defaults. At 400 two commands fall 12; the control, with no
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
    /// moves. The demo carries no rules in either case.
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
    /// 0.015 × 400 = 60 a second). The demo holds no such player. The control: the same player out of the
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
    /// prediction places the hook and runs; with him dormant it cannot place it and declines (B450), where the demo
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

    /// <summary>
    /// A command's weapons run after its move and before the next's (`RunCommand`, `prediction.cpp:925-961`; B947): one that pushes him with
    /// command 6, 300 back and 50 up over the 12 he had fallen, has command 7 move on from there. The next frame skips 6, whose weapon
    /// does not run again, and 7 still starts from what its slot holds. The control pushes nothing.
    /// </summary>
    [TestCase(true, -300f, 26f)]
    [TestCase(false, 0f, -24f)]
    public void RunPrediction_AWeaponThatPushesHim_MovesTheNextCommandFromIt(bool pushes, float back, float up)
    {
        CommandBuffer input = Buffer(6, 7);
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, ClientPredicts = true });
        list.Get(Recorder.EntityIndex)!.Predictable = true;
        list.PostNetworkDataReceived(5, (0f, 0f, Recorder.Z), (0f, 0f, 0f), 100);
        RecorderPrediction prediction = Prediction();
        ClientEntity recorder = list.Get(Recorder.EntityIndex)!;
        List<int?> ran = [];
        list.CommandSimulation = (_, command, _) =>
        {
            ran.Add(command.Sequence);
            if (pushes && command.Sequence == 6)
            {
                recorder.AbsVelocity += new System.Numerics.Vector3(-300f, 0f, 50f);
            }
        };

        for (int frame = 0; frame < 2; frame++)
        {
            list.RunPrediction(() => prediction.FrameThrough(102, input, list));
            recorder.Velocity[0].ShouldBe(back, 0.01f);
            recorder.Velocity[2].ShouldBe(up, 0.01f);
        }

        ran.ShouldBe([6, 7, 7]);
    }

    /// <summary>
    /// A condition a weapon gives or takes with command 6 is on him or off him as command 7 moves. A step adds 60 (`sv_accelerate` 10 × 0.015
    /// × 400) after friction has taken `sv_friction` 4 × 0.015 of his speed, or of `sv_stopspeed` 100 when he is slower: 60, 114, 167.16. A full
    /// stun has him add nothing: 60, 54, 48. Taken off, it fades over 0.2 s from the command that finds it gone (`StunMove`,
    /// `tf_gamemovement.cpp:563-608`), so 7 is held yet and 8 asks for 0.075 of 400, 30, which being under 40 accelerates by
    /// 100 × 4 / 30 + 1 (`WalkMove`, `:1780-1790`): 6.45.
    /// </summary>
    [TestCase(false, false, 60f, 114f, 167.16f)]
    [TestCase(false, true, 60f, 54f, 48f)]
    [TestCase(true, true, 0f, 0f, 0f)]
    [TestCase(true, false, 0f, 0f, 6.45f)]
    public void RunPrediction_AWeaponThatMovesACondition_MovesTheNextCommandByIt(bool before, bool after, float six, float seven, float eight)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        foreach (int sequence in (int[])[6, 7, 8])
        {
            RecordedUserCommand command = Command(95 + sequence, sequence);
            input.ReadUserCmd(command with { Command = command.Command with { ForwardMove = 400f } });
        }

        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, ClientPredicts = true }, flags: 1);
        ClientEntity recorder = list.Get(Recorder.EntityIndex)!;
        recorder.NetworkOrigin[2] = 0.03125f;
        recorder.Movement = new SceneLocalMovement { TickBase = 1000 };
        recorder.StunFlags = 1;
        recorder.Predictable = true;
        Stun(before);
        list.PostNetworkDataReceived(5, (0f, 0f, 0.03125f), (0f, 0f, 0f), 1000);
        RecorderPrediction prediction = Prediction(level: Floor());
        List<float> speeds = [];
        list.CommandSimulation = (_, command, _) =>
        {
            speeds.Add(recorder.Velocity[0]);
            if (command.Sequence == 6)
            {
                Stun(after);
            }
        };

        list.RunPrediction(() => prediction.FrameThrough(103, input, list));

        speeds[0].ShouldBe(six, 0.01f);
        speeds[1].ShouldBe(seven, 0.01f);
        speeds[2].ShouldBe(eight, 0.01f);

        void Stun(bool on)
        {
            recorder.Conditions = recorder.Conditions.With(PlayerConditions.Stunned, on);
            recorder.StunIndex = on ? 0 : -1;
            recorder.ActiveStun = (100f, on ? 255 : 0, 1);
        }
    }

    /// <summary>
    /// `m_bJumping` is the move's (`tf_gamemovement.cpp:1267`, `:2564`): a jump sets it on him, the ground clears what the packet left, and in the
    /// air it stands as it was.
    /// </summary>
    [TestCase(true, 1u << 1, false, true)]
    [TestCase(true, 0u, true, false)]
    [TestCase(false, 0u, true, true)]
    [TestCase(false, 0u, false, false)]
    public void RunPrediction_AJump_IsOnHimForHisWeapons(bool grounded, uint buttons, bool before, bool after)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        RecordedUserCommand command = Command(101, 6);
        input.ReadUserCmd(command with { Command = command.Command with { Buttons = buttons } });
        ClientEntityList list = WithRecorder(new(_ => false) { Input = input, ClientPredicts = true }, flags: grounded ? 1 : 0);
        ClientEntity recorder = list.Get(Recorder.EntityIndex)!;
        recorder.NetworkOrigin[2] = grounded ? 0.03125f : 1000f;
        recorder.PlayerNetworked.Jumping = before;
        recorder.Predictable = true;
        list.PostNetworkDataReceived(5, (0f, 0f, recorder.NetworkOrigin[2]), (0f, 0f, 0f), 100);
        RecorderPrediction prediction = Prediction(level: Floor());

        list.RunPrediction(() => prediction.FrameThrough(101, input, list));

        recorder.PlayerNetworked.Jumping.ShouldBe(after);
    }

    /// <summary>
    /// The mover's eye height is the server's in every state it stands in, so an acknowledgement finds no error in it (B1106) and only the new
    /// command runs: a player of another scale, and one in the match summary, among them. One that was never sent stays unsent.
    /// </summary>
    [TestCase(1f, false, 65f)]
    [TestCase(2f, false, 130f)]
    [TestCase(1f, true, 0f)]
    [TestCase(1f, false, null)]
    public void RunPrediction_HisEyeHeight_AgreesWithTheServers(float scale, bool summary, float? sent)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        input.ReadUserCmd(Command(101, 6));
        input.ReadUserCmd(Command(102, 7));
        ClientEntityList list = WithRecorder(
            new(_ => false) { Input = input, ClientPredicts = true, GameRules = new GameRulesState(4, 0, false, Exists: true, ShowMatchSummary: summary) },
            flags: 1);
        ClientEntity recorder = list.Get(Recorder.EntityIndex)!;
        recorder.NetworkOrigin[2] = 0.03125f;
        recorder.ModelScale = scale;
        recorder.ViewOffsetZ = sent;
        recorder.Predictable = true;
        List<int?> ran = [];
        list.CommandSimulation = (_, command, _) => ran.Add(command.Sequence);
        RecorderPrediction prediction = Prediction(level: Floor());
        list.PostNetworkDataReceived(5, (0f, 0f, 0.03125f), (0f, 0f, 0f), 100);
        list.RunPrediction(() => prediction.FrameThrough(102, input, list));
        ran.ShouldBe([6, 7]);
        recorder.ViewOffsetZ.ShouldBe(sent);

        // The server's answer to 6: he stood still, and his eyes are where they were.
        ran.Clear();
        recorder.ViewOffsetZ = sent;
        input.ReadPacket(101, 6);
        input.ReadUserCmd(Command(103, 8));
        list.PostNetworkDataReceived(6, (0f, 0f, 0.03125f), (0f, 0f, 0f), 101);
        list.RunPrediction(() => prediction.FrameThrough(103, input, list));

        ran.ShouldBe([8]);
        recorder.ViewOffsetZ.ShouldBe(sent);
    }

    /// <summary>A floor: everything below z = 0 is solid.</summary>
    private static MapLevel Floor() => new(
        null, null, null, new Dictionary<int, string>(), TfGameMovementConformanceTests.HalfSpace(0f, 0f, 1f, 0f), null, null,
        [], [], [], [], null, default);

    /// <summary>The list with the recorder's client entity as <see cref="Recorder"/> is on the demo, his flags given.</summary>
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
        CommandBuffer input = Buffer([.. Enumerable.Range(6, 20)]);
        ClientEntityList list = Host(input);
        list.Get(Recorder.EntityIndex)!.Movement = new SceneLocalMovement { TickBase = Base };

        PredictedFrame frame = Prediction().FrameThrough(102, input, list).ShouldNotBeNull();

        frame.Commands.Select(command => command.TickBase).ShouldBe(Enumerable.Range(Base, 20));
    }

    [Test]
    public void FrameThrough_TheHostsBufferWithNoPacket_IsNull()
    {
        CommandBuffer input = new();

        Prediction().FrameThrough(102, input, Host(input)).ShouldBeNull();
    }

    private static readonly ScenePlayer Recorder = new(1, 0f, 0f, 1000f, 2, 125, 1, Flags: 0, MaxSpeed: 400f);

    private static RecorderPrediction Prediction(MapLevel? level = null)
    {
        MapLevel world = level ?? RecorderPredictionFlagLayoutTests.EmptyWorld();

        return new RecorderPrediction(() => world);
    }

    /// <summary>A host's list over the inputs, holding the recorder, at its defaults.</summary>
    private static ClientEntityList Host(CommandBuffer input) => WithRecorder(new(_ => false) { Input = input });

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
