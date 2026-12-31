using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Prediction's inputs as the demo player reads them (D283 group E, finding 118): each `dem_usercmd` into
/// `m_pCommands[ sequence % MULTIPLAYER_BACKUP ]` (`in_main.cpp:1313-1319`, `c_baseentity.h:109`), which `GetUserCmd`
/// answers only while the slot still holds that sequence (`:1399-1410`), and each packet's acknowledgement as it is read
/// (`CDemoPlayer::ReadPacket`, engine.dll `0x180072ee0`).
/// </summary>
public sealed class CommandBufferConformanceTests
{
    private static RecordedUserCommand Command(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>
    /// `cmd->hasbeenpredicted` is on the command in its slot (`prediction.cpp:1632`, `:1675`), and a command decoded into
    /// the slot starts from `nullcmd` (`in_main.cpp:1313-1319`). So after 5000 is predicted, 5000 is predicted and a lower
    /// sequence is not, even one in the same slot; and 5000 read again is not, as a sequence restart after a new level
    /// would read it. A high-water mark would answer every one but the first the other way.
    /// </summary>
    [Test]
    public void HasBeenPredicted_AfterOneIsPredicted_HoldsOnlyForThatCommandUntilItIsReadAgain()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 5000));
        buffer.MarkPredicted(5000, paused: false);
        (bool, bool, bool) before = (
            buffer.HasBeenPredicted(5000), buffer.HasBeenPredicted(100), buffer.HasBeenPredicted(5000 - CommandBuffer.MultiplayerBackup));

        buffer.ReadUserCmd(Command(2, 5000));

        (before, buffer.HasBeenPredicted(5000)).ShouldBe(((true, false, false), false));
    }

    /// <summary>
    /// A slot keeps the pause its command last ran at (B949), so a later frame that restores it runs it as it ran: until
    /// the command is read again, which starts the slot from `nullcmd` (`in_main.cpp:1313-1319`), unpredicted.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void RanPaused_AfterOneIsPredicted_HoldsItsPauseUntilItIsReadAgain(bool paused)
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 5000));
        buffer.MarkPredicted(5000, paused);
        bool before = buffer.RanPaused(5000);

        buffer.ReadUserCmd(Command(2, 5000));

        (before, buffer.RanPaused(5000)).ShouldBe((paused, false));
    }

    /// <summary>
    /// `PerformPrediction` runs each command at this frame's `m_bEnginePaused` (`prediction.cpp:1714`, B949): the host's
    /// ring takes the pause each predicted command ran at.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void RunFrame_APredictedCommand_MarksTheRingWithItsPause(bool paused)
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        List<int> predicted = [];
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    RecordedUserCommand[] outstanding =
                        [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged)];
                    predicted.AddRange(outstanding.Select(command => command.Sequence));
                    return new PredictedFrame([.. outstanding.Select(command => new PredictedCommand(
                        command.Sequence - 4900, (4f * (command.Sequence - 4900), 100f, 0f), command.Sequence,
                        (0f, 300f, 0f), Paused: paused))]);
                },
            });

        while (host.PlaybackTick < 105)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        predicted.ShouldNotBeEmpty();
        int last = predicted[^1];
        (host.Input.HasBeenPredicted(last), host.Input.RanPaused(last)).ShouldBe((true, paused));
    }

    [Test]
    public void Get_ASequenceANewerCommandOverwrote_IsNull()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 10));
        buffer.ReadUserCmd(Command(2, 10 + CommandBuffer.MultiplayerBackup));

        (buffer.Get(10), buffer.Get(10 + CommandBuffer.MultiplayerBackup)?.Sequence, buffer.LastOutgoing)
            .ShouldBe((null, 100, 100));
    }

    /// <summary>
    /// `GetUserCmd` compares the DECODED `command_number` (`in_main.cpp:1405`), and `DecodeUserCmdFromBuffer` decodes from
    /// `nullcmd` (`:1315-1318`), so a command the writer left unnumbered is number 1 (`usercmd.cpp:211`) and answers no
    /// other sequence. The control: the same command numbered as its sequence is answered.
    /// </summary>
    /// <param name="number">The decoded command number; null for one the writer omitted.</param>
    /// <param name="answered">Whether `GetUserCmd( 10 )` answers it.</param>
    [TestCase(10, true)]
    [TestCase(null, false)]
    [TestCase(11, false)]
    public void Get_ACommandNumberedOtherThanItsSequence_IsNull(int? number, bool answered)
    {
        CommandBuffer buffer = new();
        RecordedUserCommand read = Command(1, 10);
        buffer.ReadUserCmd(read with { Command = read.Command with { RawCommandNumber = number } });

        (buffer.Get(10) is not null).ShouldBe(answered);
    }

    /// <summary>
    /// `GetUserCmd` looks at the slot and the decoded number only (`in_main.cpp:1401-1405`): a command read as sequence 100
    /// sits in slot 10, and numbered 10 it answers for 10. The control: numbered 100, it does not.
    /// </summary>
    /// <param name="number">Its decoded number.</param>
    /// <param name="answered">Whether `GetUserCmd( 10 )` answers it.</param>
    [TestCase(10, true)]
    [TestCase(100, false)]
    public void Get_ACommandReadAsAnotherSequence_IsAnsweredByItsNumberAlone(int number, bool answered)
    {
        CommandBuffer buffer = new();
        RecordedUserCommand read = Command(1, 10 + CommandBuffer.MultiplayerBackup);
        buffer.ReadUserCmd(read with { Command = read.Command with { RawCommandNumber = number } });

        (buffer.Get(10) is not null).ShouldBe(answered);
    }

    /// <summary>A negative sequence, which no engine writes and a damaged demo can carry, lands in a slot rather than throwing.</summary>
    [Test]
    public void Get_ANegativeSequence_IsHeldInItsSlot()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, -5));

        buffer.Get(-5).ShouldNotBeNull().Sequence.ShouldBe(-5);
    }

    /// <summary>
    /// A slot never written is the zeroed `CUserCmd` the buffer was allocated with (`in_main.cpp:1652`; `Reset`,
    /// `usercmd.h:41-43`): it answers sequence 0, whose number it holds. The control: 90 shares the slot and is refused.
    /// </summary>
    /// <param name="sequence">The sequence asked for.</param>
    /// <param name="answered">Whether a command is answered.</param>
    [TestCase(0, true)]
    [TestCase(90, false)]
    public void Get_AnUnwrittenSlot_AnswersSequenceZeroAlone(int sequence, bool answered) =>
        (new CommandBuffer().Get(sequence)?.Command == new UserCommand(0, 0, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0))
            .ShouldBe(answered);

    /// <summary>
    /// A cache is not state: two buffers that read the same, one of whose lists was asked for, digest alike, and a copy
    /// carries no list (`StateCopy.Digest`, the check that a window left its checkpoint unchanged).
    /// </summary>
    [Test]
    public void Digest_ABufferWhoseListsWereRead_IsTheUnreadOnes()
    {
        CommandBuffer read = new();
        CommandBuffer unread = new();
        foreach (CommandBuffer buffer in new[] { read, unread })
        {
            buffer.ReadPacket(1, 5);
            buffer.ReadUserCmd(Command(1, 6));
        }

        _ = (read.Commands, read.Packets);

        HashSet<object> share = [];
        StateCopy.Digest(read, share).ShouldBe(StateCopy.Digest(unread, share));
    }

    /// <summary>`CL_RunPrediction` reads the client's own `cl` (engine.dll `0x180092710`): the host hands prediction its own buffer.</summary>
    [Test]
    public void RunFrame_ThePrediction_IsHandedTheHostsOwnInput()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        CommandBuffer? handed = null;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    handed = input;
                    return null;
                },
            });

        // He is predictable from his first frame's `OnRenderStart`, after its prediction (`cdll_client_int.cpp:2194`), so
        // the frame after it is the first to predict.
        while (handed is null && !host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        handed.ShouldBeSameAs(host.Input);
    }

    /// <summary>
    /// A frame reading one delta predicts twice (B862). First, `CL_PreprocessEntities` runs `CL_RunPrediction` before the
    /// delta's entities: `NET_IsMultiplayer()` holds while a client plays a demo (engine.dll `0x1800881c0`; the flag read
    /// 1 live during `playdemo` on 2026-12-15). That pass reads `last_command_ack`, which only `PacketEnd` moves to the
    /// packet's `command_ack` (`0x1801f9010`), so it holds the previous packet's acknowledgement. The frame's own pass
    /// comes after, at the new one. Each packet here acknowledges one command more than the last.
    /// </summary>
    [Test]
    public void RunFrame_AFrameReadingADelta_PredictsBeforeItsEntitiesAtThePreviousAcknowledgement()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        List<int> acknowledged = [];
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    acknowledged.Add(input.Packets.Count > 0 ? input.Packets[^1].Acknowledged : -1);
                    return null;
                },
            });

        while (host.PlaybackTick < 105)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        acknowledged.Clear();
        host.RunFrame(host.IntervalPerTick);

        acknowledged.Count.ShouldBe(2);
        acknowledged[0].ShouldBe(acknowledged[1] - 1);
    }

    /// <summary>
    /// What a command plays the first time it is predicted reaches the client once, whichever of a frame's two passes ran it
    /// (B945): its shot to the receiver as its pass ends, its sound among the frame's, which the frame's second pass leaves
    /// alone. The control is the command numbers themselves: every one from the first on, in order.
    /// </summary>
    [Test]
    public void RunFrame_ACommandThatFires_IsHandedOnOnceAndHeardInItsFrame()
    {
        using DemoHost host = Firing();
        List<int> heard = [];

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            heard.AddRange(host.Entities?.OwnSounds.Select(static sound => sound.Weapon) ?? []);
        }

        List<int> fired = FiredOn(host);
        fired.Count.ShouldBeGreaterThan(10);
        fired.ShouldBe(Enumerable.Range(fired[0], fired.Count));
        heard.ShouldBe(fired);
    }

    /// <summary>
    /// A seek resumes a snapshot of the host (D270, B945): the shots handed on before it are kept, those after it are handed on
    /// as the playthrough's were, and none twice, though the original played on past it first.
    /// </summary>
    [Test]
    public void Checkpoint_BetweenShots_FiresThePlaythroughsShotsOnce()
    {
        using DemoHost host = Firing();
        while (host.PlaybackTick < 108)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        using DemoHost kept = host.Checkpoint();
        int before = FiredOn(kept).Count;
        foreach (DemoHost playing in (DemoHost[])[host, kept])
        {
            while (!playing.Stopped)
            {
                playing.RunFrame(playing.IntervalPerTick);
            }
        }

        before.ShouldBeInRange(1, FiredOn(host).Count - 1, "the control: shots on both sides of it");
        FiredOn(kept).ShouldBe(FiredOn(host));
    }

    private static List<int> FiredOn(DemoHost host) => ((ShotRecorder)host.Entities.ShouldNotBeNull().TempEntities!).First;

    /// <summary>A recorder's demo, every command of whose fires a shot numbered as it is and sounds it.</summary>
    private static DemoHost Firing()
    {
        ReadOnlyMemory<byte> file = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                TempEntities = new ShotRecorder(),
                LocalPrediction = static (_, input, _) => new PredictedFrame(
                    [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged)
                        .Select(command => new PredictedCommand(command.Sequence - 4900, default, command.Sequence))]),
                CommandSimulation = static (list, command, first) =>
                {
                    int number = command.Sequence!.Value;
                    list.AddOwnShot(new OwnShot(new SceneShot(0, 1, default, 0f, 0f, 0, 0, number, 0f, false, null), first));
                    if (first)
                    {
                        list.AddOwnSound(new OwnSound(number, "single_shot"));
                    }
                },
            });
    }

    /// <summary>
    /// `m_nMuzzleFlashParity` is a predicted field (`c_baseanimating.cpp:229`): the shot raises it as its command is predicted,
    /// and `DoAnimationEvents` flashes once that frame (`:3575-3580`), not again as the same parity stands on every frame
    /// after (B945). The packets here never raise it, so a flash is the prediction's.
    /// </summary>
    [Test]
    public void RunFrame_AViewModelFlashedByPrediction_FlashesOnceOnThatFrame()
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoWithViewmodel(owner: 1, parityOmittedLater: true);
        const int Entered = 100, Shot = 115; // the first packet with entities; the next, at 132, is whole again
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(static entity => entity.IsViewModel)
            {
                // One command a tick, none ever acknowledged: each frame runs the new one from the last one's slot.
                LocalPrediction = static (tick, _, _) =>
                    new PredictedFrame([.. Enumerable.Range(Entered, Math.Max(tick - Entered + 1, 0)).Select(static at => new PredictedCommand(at, default, at))]),
                CommandSimulation = static (list, command, _) =>
                {
                    if (command.Sequence == Shot)
                    {
                        ClientEntity viewModel = list.All.First(static entity => entity.IsViewModel);
                        viewModel.MuzzleFlashParity = 1;
                        viewModel.ViewModelWeapon = 7;
                        list.Create(7).ChargedShot = true;
                    }
                },
            });

        while (host.PlaybackTick < Shot + 10)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        SceneMuzzleFlash flash = host.MuzzleFlashes.All.ShouldHaveSingleItem();
        (flash.Tick, flash.Weapon, flash.Owner, flash.Viewmodel).ShouldBe((Shot, 7, 1, host.Entities!.All.First(static entity => entity.IsViewModel).Index));
        flash.Charged.ShouldBeTrue("the weapon's `m_bChargedShot` goes with it");
    }

    /// <summary>
    /// The server's parity reaches his weapon behind the prediction's: two shots predicted (parity 2), then the packet that
    /// tells of the first (parity 1). `DoAnimationEvents` compares only after the prediction is laid over the packet's, so the
    /// packet flashes nothing (B945). Another player's weapon has nothing laid over it and flashes with the packet.
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void ObserveWeaponFeeds_APacketBehindThePredictedParity_FlashesOnlyAnUnpredictedWeapon(bool predicted, int flashes)
    {
        const int Weapon = 30;
        using DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(1),
                }),
            ],
            [],
            [],
            []));
        host.Table!.TryGet(Weapon, out EntityState? told).ShouldBeTrue();
        MuzzleFlashFeed feed = new();
        feed.Observe(Weapon, entering: false, isWeapon: true, parity: 2, item: null, team: 0, tick: 37);

        DemoHost.ObserveWeaponFeeds(
            new DecodedEntity(Weapon, told.ClassId, 0, EntityUpdateType.Delta, []), host.Table, [told.ClassId], 40, new HealBeamFeed(), feed, predicted);

        feed.All.Count.ShouldBe(flashes);
    }

    /// <summary>
    /// A shot the prediction did not make, for a command it refuses (B947): the packet that acknowledges the command raises the
    /// parity, and one more command is outstanding, whose slot still holds the old one. The engine finds the networked field
    /// wrong in the acknowledged slot and runs the outstanding commands again from the packet's, so the flash is seen on that
    /// packet's frame, once (B945 review 1). A shot predicted among the outstanding (true) is counted on top, and flashes at its own.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_APacketsFlashThePredictionDidNotMake_FlashesOnItsFrame(bool shootsAfter)
    {
        (int? predicted, List<int> flashes) = Raised(shootsAfter ? Told + 4 : null, static _ => 1f);

        predicted.ShouldBe(shootsAfter ? 1 : null, "the control: the shot after it is raised from the packet's parity");
        flashes.ShouldBe(shootsAfter ? [Told, Told + 4] : [Told]);
    }

    /// <summary>
    /// The same however long the frames are (B945): one of several ticks predicts its later commands on from its own slots, and a
    /// field only the packet knew, such as the clip a reload's animation event refilled, has to reach them. Every command after
    /// that packet starts from it, wherever in a frame it falls, at 30 frames a second, at 11 and at an uneven rate; without the
    /// compare a reloaded rocket launcher's shot was lost (measured: 4 of 24 at 30 frames a second).
    /// </summary>
    [Test, Combinatorial]
    public void RunFrame_LongerThanATick_StartsEveryLaterCommandFromThePacketsFields(
        [Values(2.2222f, 6f, 0f)] float ticks, [Values(1, 2, 3, 4, 5, 6)] int after) =>
        Raised(Told + after, number => ticks > 0f ? ticks : new[] { 1f, 0.1f, 3.7f, 1.2f, 7f }[number % 5]).Predicted.ShouldBe(1);

    /// <summary>The packet that raises the parity of <see cref="Raised"/>'s demo.</summary>
    private const int Told = 110;

    /// <summary>
    /// A demo whose packet at <see cref="Told"/> raises his view model's parity to 1, unpredicted, and what the command recorded at
    /// <paramref name="shot"/> found it at before raising it itself.
    /// </summary>
    private static (int? Predicted, List<int> Flashes) Raised(int? shot, Func<int, float> ticksOf)
    {
        const int Shooter = 1, Weapon = 30, Hands = 31;
        static SyntheticEffects.Change Parity(int tick, int parity) => new(
            tick, Hands, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(parity) });
        ReadOnlyMemory<byte> file = WithInput(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.PointOfViewDemo(
            [
                new SyntheticEffects.Placed(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, team: 2)),
                new SyntheticEffects.Placed(Hands, SyntheticEffects.ViewmodelClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_hOwner"] = PropertyValue.FromInt(Shooter),
                    ["m_hWeapon"] = PropertyValue.FromInt(Weapon),
                    ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(0),
                }),
            ],
            // One a tick, since only a packet with an entity update hands prediction its acknowledgement.
            [
                .. Enumerable.Range(Told - 5, 5).Select(static tick => Parity(tick, 0)),
                .. Enumerable.Range(Told, 12).Select(tick => Parity(tick, tick > shot ? 2 : 1)),
            ])));
        int? predicted = null;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                // Exact in all the check compares, or an error would run everything again: he stands still, and a command run at -1
                // leaves the tick base at the 0 these packets hold.
                LocalPrediction = static (_, input, _) => new PredictedFrame(
                    [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged)
                        .Select(command => new PredictedCommand(-1, default, command.Sequence))]),
                CommandSimulation = (list, command, _) =>
                {
                    // The usercmd recorded at tick t is numbered 5001 + t - 100.
                    if (command.Sequence == 5001 + shot - 100)
                    {
                        predicted ??= list.Get(Hands)!.MuzzleFlashParity;
                        list.Get(Hands)!.DoMuzzleFlash();
                    }
                },
            });

        int number = 0;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick * ticksOf(number++));
        }

        ClientEntity hands = host.Entities!.Get(Hands).ShouldNotBeNull();
        (hands.IsViewModel, hands.ViewModelOwner, hands.Predictable).ShouldBe((true, Shooter, true), "the control: his view model is predicted");
        return (predicted, [.. host.MuzzleFlashes.All.Select(static flash => flash.Tick)]);
    }

    /// <summary>
    /// His weapon's own flash, which the world model shows outside his eyes: `CPlayer::DoMuzzleFlash` raises its parity beside the view
    /// model's (`baseplayer_shared.cpp:1771-1783`), and no packet of his says so. Another player's weapon is not predicted, so
    /// its flash waits for its packet.
    /// </summary>
    [TestCase(1, 1)]
    [TestCase(2, 0)]
    public void RunFrame_AWorldWeaponThePredictionFired_FlashesOnlyWhereItIsHis(int owner, int flashes)
    {
        const int Weapon = SyntheticPlayer.OwnedWeaponEntityIndex;
        ReadOnlyMemory<byte> placed = SyntheticPlayer.DemoWithOwnedWeapon(owner, tfWeapon: true);
        ReadOnlyMemory<byte> file = WithInput(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(placed[DemoHeader.SizeBytes..]).Where(static command => command.Type != DemoCommandType.Stop),
                .. Enumerable.Range(101, 20).Select(static tick => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick)),
            ]));
        bool fired = false;
        List<int> thinksAt = [];
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = static (_, input, _) => new PredictedFrame([.. input.Commands.Select(command => new PredictedCommand(-1, default, command.Sequence))]),
                CommandSimulation = (list, _, _) =>
                {
                    thinksAt.Add(list.PredictionTickCount);
                    if (!fired && list.Get(Weapon) is { } weapon)
                    {
                        fired = weapon.ChargedShot = true;
                        weapon.DoMuzzleFlash();
                    }
                },
            });

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        // `gpGlobals->tickcount`, which a jar's think waits by: the client's, so it runs on with the frames.
        thinksAt.Distinct().Count().ShouldBeGreaterThan(5);
        thinksAt.ShouldBe(thinksAt.Order());
        thinksAt[^1].ShouldBe(host.ClientTick);
        fired.ShouldBeTrue("the control: the command ran");
        // His `m_bChargedShot` as he fired goes with it (`tf_weapon_particle_cannon.cpp:328-338`).
        host.MuzzleFlashes.All.Count(static flash => flash is { Weapon: Weapon, Viewmodel: null, Owner: 1, Charged: true }).ShouldBe(flashes);
        host.MuzzleFlashes.All.Count.ShouldBe(flashes);
    }

    /// <summary>The compare's tolerance: a time within a thousandth of a second agrees, anything else exactly (`TD_MSECTOLERANCE`).</summary>
    [TestCase(0.0005f, 1, true)]
    [TestCase(0.002f, 1, false)]
    [TestCase(0f, 0, false)]
    public void Agrees_AWeaponsNetworkedFields_AreWithinTheirTolerances(float later, int clip, bool agrees)
    {
        WeaponSent predicted = new(1f, 2f, 3f, 1, -1, 1, -1, 2, false, 0, false, 0f, 0f, 0f, 0f, LastFireTime: 4f);

        predicted.Agrees(predicted with { NextPrimaryAttack = 1f + later, LastFireTime = 4f + later, Clip1 = clip }, null).ShouldBe(agrees);
    }

    private static readonly (string Name, Func<WeaponSent, float, WeaponSent> Moved)[] Times =
    [
        ("m_flNextPrimaryAttack", static (sent, by) => sent with { NextPrimaryAttack = by }),
        ("m_flNextSecondaryAttack", static (sent, by) => sent with { NextSecondaryAttack = by }),
        ("m_flTimeWeaponIdle", static (sent, by) => sent with { TimeWeaponIdle = by }),
        ("m_flLastCritCheckTime", static (sent, by) => sent with { LastCritCheckTime = by }),
        ("m_flReloadPriorNextFire", static (sent, by) => sent with { ReloadPriorNextFire = by }),
        ("m_flLastFireTime", static (sent, by) => sent with { LastFireTime = by }),
        ("m_flEffectBarRegenTime", static (sent, by) => sent with { EffectBarRegenTime = by }),
    ];

    /// <summary>Each of the seven fields with `TD_MSECTOLERANCE`, alone (`basecombatweapon_shared.cpp:2578-2580`, `tf_weaponbase.cpp:239-245`).</summary>
    [Test]
    public void Agrees_EachTimeWithATolerance_HasAThousandth([Range(0, 6)] int field)
    {
        (string name, Func<WeaponSent, float, WeaponSent> moved) = Times[field];

        default(WeaponSent).Agrees(moved(default, 0.0005f), null).ShouldBeTrue(name);
        default(WeaponSent).Agrees(moved(default, 0.002f), null).ShouldBeFalse(name);
    }

    /// <summary>
    /// Only `FTYPEDESC_INSENDTABLE` fields are compared (`predictioncopy.cpp:1053-1056`), and these are networked without the flag:
    /// `DEFINE_FIELD` is `FTYPEDESC_SAVE` (`datamap.h:137`). A rifle's charge and the Classic's (`tf_weapon_sniperrifle.cpp:80`, `:121`),
    /// a sticky launcher's (`tf_weapon_pipebomblauncher.cpp:62`) where the bow's has the flag (`tf_weapon_compound_bow.cpp:43`), the
    /// minigun's state (`tf_weapon_minigun.cpp:58`) where the flamethrower's has it (`tf_weapon_flamethrower.cpp:216`), the Loose
    /// Cannon's fuse (`tf_weapon_grenadelauncher.cpp:66`) and the Hot Hand's first slap (`tf_weapon_slap.cpp:48`).
    /// </summary>
    [TestCase("CTFSniperRifle", "charged", true)]
    [TestCase("CTFSniperRifleClassic", "charging", true)]
    [TestCase("CTFPipebombLauncher", "charge", true)]
    [TestCase("CTFFlameThrower", "charge", true)]
    [TestCase("CTFCompoundBow", "charge", false)]
    [TestCase("CTFMinigun", "state", true)]
    [TestCase("CTFFlameThrower", "state", false)]
    [TestCase("CTFCannon", "fuse", true)]
    [TestCase("CTFSlap", "slap", true)]
    [TestCase("CTFCompoundBow", "nofire", false)]
    public void Agrees_AFieldTheEngineDoesNotCompare_IsPassedOver(string className, string field, bool agrees)
    {
        WeaponSent networked = field switch
        {
            "charged" => default(WeaponSent) with { ChargedDamage = 50f },
            "charging" => default(WeaponSent) with { Charging = true },
            "charge" => default(WeaponSent) with { ChargeBeginTime = 5f },
            "state" => default(WeaponSent) with { WeaponState = 2 },
            "fuse" => default(WeaponSent) with { DetonateTime = 5f },
            "slap" => default(WeaponSent) with { FirstHit = true },
            _ => default(WeaponSent) with { NoFire = true },
        };

        default(WeaponSent).Agrees(networked, className).ShouldBe(agrees);
    }

    /// <summary>The numbers of the commands whose shots were handed on as predicted for the first time.</summary>
    private sealed class ShotRecorder : ITempEntityReceiver
    {
        public List<int> First { get; } = [];

        public void Receive(DemoHost host, string className, DecodedTempEntity effect)
        {
        }

        public void Shoot(DemoHost host, OwnShot shot)
        {
            if (shot.FirstTime)
            {
                First.Add(shot.Shot.Seed);
            }
        }

        public List<int> Smacks { get; } = [];

        public void Smack(DemoHost host, OwnSmack smack) => Smacks.Add(smack.Weapon);

        public void NearMiss(DemoHost host, NearMiss miss) => throw new InvalidOperationException("Nothing flies here.");
    }

    /// <summary>
    /// `CClientState::PacketEnd` hands the packet's `command_ack` to `CPrediction::PostNetworkDataReceived` (engine.dll
    /// `0x1801f9010`, B862). Prediction here predicts every buffered usercmd past the last acknowledgement, as
    /// `PerformPrediction` runs them from `incoming_acknowledged + 1` (`prediction.cpp:1611-1628`), at the state the packet acknowledging it will
    /// network — the recorder at (4·tick, 100, 0), velocity (0, 300, 0), the packet at tick t acknowledging the command written
    /// at t − 1, his tick base after it t + 1001 (`c_baseplayer.cpp:403`, B949; clock 1000 ticks ahead of the packets so the
    /// reset's stamp is no packet's) — or one unit off along X. Off, the next frame resets his history at the networked tick
    /// base times the interval less one interval (`prediction.cpp:1495-1553`, `interpolatedvar.h:740-752`); exact, it never
    /// does.
    /// </summary>
    [TestCase(1f, true)]
    [TestCase(0f, false)]
    public void RunFrame_APacketAcknowledgingAMispredictedCommand_ResetsTheRecordersHistory(float offX, bool reset)
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120, recorderTickBaseLead: 1001));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) => new PredictedFrame(
                    [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged).Select(command => new PredictedCommand(
                        command.Sequence - 3900,
                        ((4f * (command.Sequence - 4900)) + offX, 100f, 0f),
                        command.Sequence,
                        (0f, 300f, 0f)))]),
            });

        // Past the first acknowledgement, at 1101: its count starts at the signon's 0, so its slot is no predicted frame's.
        bool resetSeen = false;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            if (host.Entities?.Get(1) is not { } recorder)
            {
                continue;
            }

            // `Interp_Reset` leaves three entries at its one time (`interpolatedvar.h:740-752`); a latch leaves one.
            for (int entry = 2; entry < recorder.OriginWatcher.Count; entry++)
            {
                int at = BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry));
                resetSeen |= recorder.OriginWatcher.ChangeTimeAt(entry) > 1101.5f * host.IntervalPerTick &&
                    BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry - 1)) == at &&
                    BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry - 2)) == at;
            }
        }

        resetSeen.ShouldBe(reset);
    }

    /// <summary>
    /// `sv_client_predict 0` read at tick 105 turns `cl_predict` off (`cdll_bounded_cvars.cpp:36-48`), and the next delta's
    /// `CL_PreprocessEntities` (engine.dll `0x1800881c0`) shuts the predictables down (`prediction.cpp:304-310`, B862): by
    /// tick 112 the recorder is no longer predicted. The control: without it he still is.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void RunFrame_AServerTurningPredictionOff_ShutsTheRecorderDown(bool turnedOff, bool predictable)
    {
        ReadOnlyMemory<byte> input = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(input[DemoHeader.SizeBytes..])];
        if (turnedOff)
        {
            int at = commands.FindIndex(command => command.Type == DemoCommandType.Packet && command.Tick == 105);
            commands.Insert(at, SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 105, new SetConVarMessage([new KeyValuePair<string, string>("sv_client_predict", "0")])));
        }

        using DemoHost host = new(
            commands, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f), _ => new ClientEntityList(_ => false));
        while (host.PlaybackTick < 112)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Entities!.Get(1)!.Predictable.ShouldBe(predictable);
    }

    [Test]
    public void Commands_MoreThanTheRingHolds_AreTheLast90InSequenceOrder()
    {
        CommandBuffer buffer = new();
        for (int sequence = 1; sequence <= 200; sequence++)
        {
            buffer.ReadUserCmd(Command(sequence, sequence));
        }

        buffer.Commands.Select(command => command.Sequence).ShouldBe(Enumerable.Range(111, 90));
    }

    [Test]
    public void Packets_MoreThanItKeeps_AreTheLast90InReadOrder()
    {
        CommandBuffer buffer = new();
        for (int tick = 1; tick <= 200; tick++)
        {
            buffer.ReadPacket(tick, tick + 1000);
        }

        buffer.Packets.ShouldBe(Enumerable.Range(111, 90).Select(tick => (tick, tick + 1000)));
    }

    /// <summary>
    /// A POV demo of 151 usercmds, 5001 to 5151 at ticks 100 to 250, and a packet after each acknowledging the usercmd
    /// before it, played to its end: the host holds the last 90 of each.
    /// </summary>
    [Test]
    public void Input_APlayedPovDemo_IsTheLast90OfWhatItRead()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 250));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Input.Commands.Select(command => command.Sequence).ShouldBe(Enumerable.Range(5062, 90));
        host.Input.Packets.ShouldBe(Enumerable.Range(161, 90).Select(tick => (tick, tick + 4900)));
    }

    /// <summary>Before each packet past the first full one, a usercmd; the packet acknowledges the one before it.</summary>
    private static byte[] WithInput(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [];
        int sequence = 5000;

        foreach (DemoCommand command in DemoCommandReader.Read(file[DemoHeader.SizeBytes..]))
        {
            if (command.Type != DemoCommandType.Packet || command.Tick < 100)
            {
                commands.Add(command);
                continue;
            }

            sequence++;
            byte[] outgoing = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(outgoing, sequence);
            commands.Add(new DemoCommand(DemoCommandType.UserCmd, command.Tick, Command(command.Tick, sequence).Command.Encode(), outgoing));

            byte[] prologue = new byte[RecordedView.SizeBytes + (2 * sizeof(int))];
            command.Prologue.Span[..Math.Min(command.Prologue.Length, RecordedView.SizeBytes)].CopyTo(prologue);
            BinaryPrimitives.WriteInt32LittleEndian(prologue.AsSpan(RecordedView.SizeBytes + sizeof(int)), sequence - 1);
            commands.Add(command with { Prologue = prologue });
        }

        return DemoWriter.Write(SyntheticDemo.Header(), commands);
    }
}
