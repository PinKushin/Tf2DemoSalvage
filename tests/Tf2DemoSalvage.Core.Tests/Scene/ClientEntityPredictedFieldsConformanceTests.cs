using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The fields prediction copies (B862, weapon prediction layer 1). The engine keeps an original slot that
/// `C_BaseEntity::PostNetworkDataReceived` saves (`c_baseentity.cpp:4675`) and one slot per predicted command, which
/// `StorePredictionResults( i − 1 )` fills after each (`prediction.cpp:1646`). Under `cl_pred_optimize 2`, without
/// errors, a frame restores the last command's slot and predicts only newer ones (`:1471-1485`). Before a delta's
/// unpack, the non-networked fields come from the newest acknowledged command's slot and the networked ones from the
/// original (`c_baseentity.cpp:4613-4639`). Effects run only the first time a command is predicted
/// (`m_bFirstTimePredicted = !cmd->hasbeenpredicted`, `prediction.cpp:1632`, `:1675`). A view model's copied fields are
/// `m_nSequence`, `m_nAnimationParity` and `m_flPlaybackRate` (in its send table) and `m_flAnimTime` (not), from
/// `baseviewmodel_shared.cpp:601-620`. Its `m_flCycle` is `FTYPEDESC_PRIVATE`, which the copy skips
/// (`predictioncopy.cpp:1047`).
/// </summary>
public sealed class ClientEntityPredictedFieldsConformanceTests
{
    private const int ViewModel = 10;
    private const float Tick = 0.015f;

    private static (ClientEntityList List, ClientEntity ViewModel) WithPredictedViewModel()
    {
        (ClientEntityList list, _, _) = ClientEntityPredictionConformanceTests.Entered(ClientEntityPredictionConformanceTests.Local);
        ClientEntity viewModel = list.Create(ViewModel);
        viewModel.AlwaysInterpolate = true;
        viewModel.Predictable = true;
        viewModel.Sequence = 3;
        viewModel.AnimTime = 0.5f;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        return (list, viewModel);
    }

    private static PredictedFrame Frame(params int[] sequences)
    {
        List<PredictedCommand> commands = [];
        foreach (int sequence in sequences)
        {
            commands.Add(new PredictedCommand(sequence, (0f, 0f, 0f), sequence));
        }

        return new PredictedFrame(commands);
    }

    /// <summary>
    /// Commands 10 and 11, then after a full packet (`OnReceivedUncompressedPacket` zeroes what counts as predicted,
    /// `prediction.cpp:276-283`) 10 to 12: each runs once a frame, and only 12 is new the second time.
    /// </summary>
    [Test]
    public void RunPrediction_ACommandPredictedAgain_IsFirstTimePredictedOnlyTheFirstTime()
    {
        (ClientEntityList list, _) = WithPredictedViewModel();
        List<(int, bool)> runs = [];
        list.CommandSimulation = (_, command, first) => runs.Add((command.Sequence ?? -1, first));

        list.RunPrediction(Frame(10, 11));
        list.OnReceivedUncompressedPacket();
        list.RunPrediction(Frame(10, 11, 12));

        runs.ShouldBe([(10, true), (11, true), (10, false), (11, false), (12, true)]);
    }

    /// <summary>
    /// **A landing sounds once, the frame its command is first predicted** (`PlayStepSound` returns in prediction unless
    /// `IsFirstTimePredicted`, `baseplayer_shared.cpp:673-676`; `m_bFirstTimePredicted = !cmd->hasbeenpredicted`,
    /// `prediction.cpp:1632`): command 11 lands. The first frame runs 10 and 11 for the first time and keeps 11's landing.
    /// The same frame's second pass (`CL_RunPrediction` runs before a delta's entities and again at the frame's end) runs it
    /// again and leaves it one landing; the next frame's keeps none.
    /// </summary>
    [Test]
    public void RunPrediction_ALandingPredictedAgain_SoundsOnlyTheFirstTime()
    {
        (ClientEntityList list, _) = WithPredictedViewModel();
        static PredictedFrame Landing(params int[] sequences)
        {
            List<PredictedCommand> commands = [];
            foreach (int sequence in sequences)
            {
                commands.Add(new PredictedCommand(sequence, (sequence, 0f, 0f), sequence) { Landing = sequence == 11 ? (0.85f, "concrete") : null });
            }

            return new PredictedFrame(commands);
        }

        list.RunPrediction(Landing(10, 11));
        List<(int?, (float, string?)?)> first = [.. list.Landings.Select(command => (command.Sequence, command.Landing))];
        list.OnReceivedUncompressedPacket();
        list.RunPrediction(Landing(10, 11, 12));
        List<(int?, (float, string?)?)> second = [.. list.Landings.Select(command => (command.Sequence, command.Landing))];
        list.OnReceivedUncompressedPacket();
        list.FrameCount++;
        list.RunPrediction(Landing(10, 11, 12));

        first.ShouldBe([(11, (0.85f, "concrete"))]);
        second.ShouldBe(first);
        list.Landings.ShouldBeEmpty();
    }

    /// <summary>
    /// A kart's bump sounds each time its command is predicted, for `EmitSound( name )`'s filter has no prediction rules (`tf_gamemovement.cpp:2022`,
    /// `c_recipientfilter.cpp:91-109`); and its dust goes by the speed the command before left him, 0 here until 10's move has set 300 (B1097).
    /// </summary>
    [Test]
    public void RunPrediction_AKartsCommandPredictedAgain_SoundsAgain()
    {
        (ClientEntityList list, _) = WithPredictedViewModel();
        ClientEntity local = list.Get(list.LocalPlayer)!;
        PlayerConditions driving = new(0, 0, 1 << (PlayerConditions.HalloweenKart - 64), 0, 0);
        local.SharedConditions = driving;
        local.Kart = new HalloweenKart();
        local.Kart.DataChanged(list, local, default, driving);
        static PredictedFrame Bump(params int[] sequences) =>
            new([.. sequences.Select(static sequence =>
                new PredictedCommand(sequence, (sequence, 0f, 0f), sequence) { TauntMoveSpeed = 300f, KartSounds = sequence == 11 ? ["BumperCar.Bump"] : null })]);

        list.RunPrediction(Bump(10));
        list.Particles.Created.ShouldBeEmpty();
        list.OnReceivedUncompressedPacket();
        list.RunPrediction(Bump(10, 11));
        list.Particles.Created.Count.ShouldBe(2);
        list.OnReceivedUncompressedPacket();
        list.RunPrediction(Bump(10, 11, 12));

        list.OwnSounds.Select(static sound => sound.Script).ShouldBe(["BumperCar.Bump", "BumperCar.Bump"]);
    }

    /// <summary>
    /// `m_hGroundEntity` and `m_vecVelocity` are predicted fields (`DEFINE_PRED_FIELD`, `c_baseplayer.cpp:405`;
    /// `DEFINE_PRED_FIELD_TOL`, `c_baseentity.cpp:498`): a command's move leaves them on him, and the next pass restores
    /// the packet's before it runs anything (`prediction.cpp:1781-1784`). A move onto the ground keeps the networked ground
    /// entity, else the world's; a move off it clears it. The control: a pass with no command leaves the packet's.
    /// </summary>
    [TestCase(0, false, null)]
    [TestCase(null, true, 0)]
    [TestCase(7, true, 7)]
    public void RunPrediction_ACommandsMove_LeavesItsGroundAndVelocityTillTheNextPass(int? networked, bool onGround, int? predicted)
    {
        (ClientEntityList list, _) = WithPredictedViewModel();
        ClientEntity local = list.Get(list.LocalPlayer)!;
        local.GroundEntity = networked;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (0f, 0f, 0f), 10, (5f, 0f, 0f)) { OnGround = onGround }]));
        (int? Ground, PredictedMotion? Motion) moved = (local.GroundEntity, list.LocalMotion);
        list.RunPrediction(new PredictedFrame([]));

        moved.ShouldBe((predicted, new PredictedMotion((5f, 0f, 0f), predicted is not null)));
        (local.GroundEntity, list.LocalMotion).ShouldBe((networked, new PredictedMotion((0f, 0f, 0f), networked is not null)));
    }

    /// <summary>
    /// A second `dem_datatables` replaces the list, but `cmd->hasbeenpredicted` is on the command, in the usercmd ring the
    /// new list takes over: after the old list predicted 10 and 11, the new one runs them again not for the first time, and
    /// 12 for the first. `last_command_ack` and where the vstdlib stream is come with it
    /// (`cl.viewangles`: the FixAngle test's second-list case; the rest: the partition test). The control: a list that
    /// takes nothing over runs 10 and 11 for the first time.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void TakeClientState_AfterTheOldListPredicted_KeepsWhatTheClientKeeps(bool takeOver)
    {
        (ClientEntityList old, _) = WithPredictedViewModel();
        old.RunPrediction(Frame(10, 11));
        old.RandomStream = new Core.Primitives.RandomStreamPosition(7, 3);
        (ClientEntityList list, _) = WithPredictedViewModel();
        list.LastCommandAck = 0; // WithPredictedViewModel's packet left 9; only the take-over may bring it back
        List<(int, bool)> runs = [];
        list.CommandSimulation = (_, command, first) => runs.Add((command.Sequence ?? -1, first));

        if (takeOver)
        {
            list.TakeClientState(old);
        }

        list.OnReceivedUncompressedPacket();
        list.RunPrediction(Frame(10, 11, 12));

        if (takeOver)
        {
            runs.ShouldBe([(10, false), (11, false), (12, true)]);
            list.ShouldSatisfyAllConditions(
                () => list.LastCommandAck.ShouldBe(9),
                () => list.RandomStream.ShouldBe(new Core.Primitives.RandomStreamPosition(7, 3)));
        }
        else
        {
            runs.ShouldBe([(10, true), (11, true), (12, true)]);
        }
    }

    /// <summary>
    /// Command 11 sets the view model's `m_flAnimTime` to its curtime, and only the first time it runs. The next frame
    /// starts from 11's slot and predicts only 12, so it keeps 11's curtime. The control: after a full packet every
    /// command runs again from the original, none for the first time, so it is back to the 0.5 the packet left.
    /// </summary>
    [TestCase(false, 11 * Tick)]
    [TestCase(true, 0.5f)]
    public void RunPrediction_AfterAFrameThatPredicted_StartsFromItsLastCommandsSlot(bool fullPacket, float animTime)
    {
        (ClientEntityList list, ClientEntity viewModel) = WithPredictedViewModel();
        list.CommandSimulation = (_, command, first) =>
        {
            if (first && command.Sequence == 11)
            {
                viewModel.AnimTime = command.ChangeTime(Tick);
            }
        };

        list.RunPrediction(Frame(10, 11));
        viewModel.AnimTime = 99f;
        if (fullPacket)
        {
            list.OnReceivedUncompressedPacket();
        }

        list.RunPrediction(Frame(10, 11, 12));

        viewModel.AnimTime.ShouldBe(animTime);
    }

    /// <summary>
    /// Command 10 changes the view model's sequence to 7 and its `m_flAnimTime` to 10 ticks. A packet that acknowledges
    /// command 10 (one more than the 9 last acknowledged) restores the non-networked `m_flAnimTime` from 10's slot and the
    /// networked sequence from the original, 3, which the unpack then compares against (`RecvProxy_SequenceNum`,
    /// `baseviewmodel_shared.cpp:622-633`). The control: a packet acknowledging nothing new restores everything from the
    /// original.
    /// </summary>
    [TestCase(10, 10 * Tick)]
    [TestCase(9, 0.5f)]
    public void PreEntityPacketReceived_AnAcknowledgedCommand_TakesItsAnimTimeAndTheOriginalSequence(int commandAck, float animTime)
    {
        (ClientEntityList list, ClientEntity viewModel) = WithPredictedViewModel();
        list.CommandSimulation = (_, command, _) =>
        {
            if (command.Sequence == 10)
            {
                viewModel.Sequence = 7;
                viewModel.AnimTime = command.ChangeTime(Tick);
            }
        };

        list.RunPrediction(Frame(10, 11));
        list.PreEntityPacketReceived(commandAck);

        (viewModel.Sequence, viewModel.AnimTime).ShouldBe((3, animTime));
    }

    /// <summary>
    /// `C_BaseEntity::PreEntityPacketReceived( commands_acknowledged )` reads slot `commands_acknowledged − 1`
    /// (`c_baseentity.cpp:4613-4639`), this packet's own count (`command_ack − last_command_ack`, engine.dll `0x1800881ef`),
    /// while the slots count from the last `_Update`. Commands 10 and 11 each set `m_flAnimTime` to their curtime. A packet
    /// acknowledging 10 ends, then, with no prediction between (a skip, which runs none), one acknowledging 11 counts 1 and
    /// takes slot 0: command 10's. The control: with no packet between, it counts 2 and takes 11's slot.
    /// </summary>
    [TestCase(true, 10 * Tick)]
    [TestCase(false, 11 * Tick)]
    public void PreEntityPacketReceived_AfterAnotherPacketSinceThePrediction_ReadsTheSlotByItsOwnCount(bool packetBetween, float animTime)
    {
        (ClientEntityList list, ClientEntity viewModel) = WithPredictedViewModel();
        list.CommandSimulation = (_, command, _) => viewModel.AnimTime = command.ChangeTime(Tick);
        list.RunPrediction(Frame(10, 11));
        if (packetBetween)
        {
            list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 101);
        }

        list.PreEntityPacketReceived(11);

        viewModel.AnimTime.ShouldBe(animTime);
    }

    /// <summary>
    /// `CBaseViewModel::SendViewModelMatchingSequence` on the client (`baseviewmodel_shared.cpp:357-379`): the sequence,
    /// the animation parity stepped in three bits (`:33`, `:363`) and caught up, `m_flAnimTime` the command's curtime, the
    /// cycle 0, then `ResetSequenceInfo` (`c_baseanimating.cpp:5551-5580`): playback rate 1 and the new-sequence parity
    /// stepped in three bits (`EF_PARITY_MASK`, `const.h:301-302`). Both parities start at 7, so each wraps to 0.
    /// </summary>
    [Test]
    public void SendViewModelMatchingSequence_OnAViewModel_StartsTheSequenceAtTheCurtime()
    {
        (_, ClientEntity viewModel) = WithPredictedViewModel();
        viewModel.AnimationParity = 7;
        viewModel.OldAnimationParity = 7;
        viewModel.NewSequenceParity = 7;
        viewModel.PlaybackRate = 2f;
        viewModel.Cycle[0] = 0.4f;

        viewModel.SendViewModelMatchingSequence(5, 1.25f);

        (viewModel.Sequence, viewModel.AnimationParity, viewModel.OldAnimationParity, viewModel.AnimTime, viewModel.CurrentCycle,
            viewModel.PlaybackRate, viewModel.NewSequenceParity).ShouldBe((5, 0, 0, 1.25f, 0f, 1f, 0));
    }

    /// <summary>
    /// A predicted TF weapon's `C_BaseAnimating` fields are copied too (`c_baseanimating.cpp`, `BEGIN_PREDICTION_DATA`):
    /// `m_nSequence`, `m_flPlaybackRate` and `m_nNewSequenceParity`, each in its send table, so a frame starts from the
    /// original's. Its `SetIdealActivity` writes the sequence each command (`basecombatweapon_shared.cpp:2393-2427`).
    /// </summary>
    [Test]
    public void RunPrediction_APredictedTfWeapon_StartsFromItsOriginalSequence()
    {
        (ClientEntityList list, _, _) = ClientEntityPredictionConformanceTests.Entered(ClientEntityPredictionConformanceTests.Local);
        ClientEntity weapon = list.Create(11);
        weapon.IsTfWeapon = true;
        weapon.Predictable = true;
        weapon.Sequence = 4;
        weapon.PlaybackRate = 1f;
        weapon.NewSequenceParity = 2;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);

        weapon.Sequence = 9;
        weapon.PlaybackRate = 0.5f;
        weapon.NewSequenceParity = 5;
        list.RunPrediction(null);

        (weapon.Sequence, weapon.PlaybackRate, weapon.NewSequenceParity).ShouldBe((4, 1f, 2));
    }
}
