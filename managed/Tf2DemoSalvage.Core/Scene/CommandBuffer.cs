using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// Prediction's inputs as the demo player has read them (D283 group E, finding 118): the client's usercmd ring and the
/// last packets' acknowledgements, never the whole recording.
/// </summary>
/// <remarks>
/// `CDemoPlayer::ReadPacket` (engine.dll `0x180072ee0`, case 5) hands each `dem_usercmd` to
/// `CInput::DecodeUserCmdFromBuffer`, which writes it into `m_pCommands[ sequence_number % MULTIPLAYER_BACKUP ]`
/// (`in_main.cpp:1313-1319`), and sets `cl.lastoutgoingcommand` (`0x18053f484`). `GetUserCmd` answers a sequence only while
/// its slot still holds it (`:1399-1410`). Each packet's acknowledgement becomes `cl.command_ack`; this keeps the last
/// <see cref="MultiplayerBackup"/> packets with their ticks, as many as prediction can reach back through (finding 118).
///
/// Not synchronised: each host writes and reads its own buffer on its own thread, as the engine's one `cl` has one.
/// </remarks>
public sealed class CommandBuffer
{
    /// <summary>`MULTIPLAYER_BACKUP` (`c_baseentity.h:109`).</summary>
    public const int MultiplayerBackup = 90;

    private readonly RecordedUserCommand?[] _commands = new RecordedUserCommand?[MultiplayerBackup];
    private readonly (int Tick, int Acknowledged)[] _packets = new (int, int)[MultiplayerBackup];
    private int _packetsRead;

    /// <summary>
    /// Each slot's `cmd->hasbeenpredicted` (`prediction.cpp:1632`, `:1675`), as the sequence it was set for: a command
    /// decoded into the slot starts from `nullcmd`, so unpredicted (`in_main.cpp:1313-1319`).
    /// </summary>
    private readonly int?[] _predicted = new int?[MultiplayerBackup];

    /// <summary>
    /// Each slot's `m_bEnginePaused` the last time its command ran (`prediction.cpp:895`; B949): what a restored command's
    /// slot was built at, so prediction runs it again at the frame time it then had.
    /// </summary>
    private readonly bool[] _ranPaused = new bool[MultiplayerBackup];

    /// <summary>
    /// The lists last handed out, until the next read changes them; built at most once a read. Not copied with a
    /// snapshot nor digested: a cache, so reading the lists cannot make two equal states differ.
    /// </summary>
    [StateCopy.NotCopied]
    private List<RecordedUserCommand>? _commandsHeld;

    [StateCopy.NotCopied]
    private (int Tick, int Acknowledged)[]? _packetsHeld;

    /// <summary>`cl.lastoutgoingcommand`: the last usercmd's sequence; null before one.</summary>
    public int? LastOutgoing { get; private set; }

    /// <summary>
    /// How many reads changed the buffer: an answer computed from its commands and packets is current while this is
    /// unchanged. Marking a command predicted does not count; nothing cached on this reads that flag.
    /// </summary>
    public int Version { get; private set; }

    /// <summary>A `dem_usercmd` read: into its slot.</summary>
    /// <param name="command">The command.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    public void ReadUserCmd(RecordedUserCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _commands[Slot(command.Sequence)] = command;
        _predicted[Slot(command.Sequence)] = null;
        LastOutgoing = command.Sequence;
        _commandsHeld = null;
        Version++;
    }

    /// <summary>`cmd->hasbeenpredicted` for the command in the sequence's slot.</summary>
    /// <param name="sequence">Its sequence.</param>
    /// <returns>Whether it has been predicted since it was read.</returns>
    public bool HasBeenPredicted(int sequence) => _predicted[Slot(sequence)] == sequence;

    /// <summary>`cmd->hasbeenpredicted = true` (`prediction.cpp:1675`), and whether it ran with the engine paused.</summary>
    /// <param name="sequence">Its sequence.</param>
    /// <param name="paused">`m_bEnginePaused` as it ran.</param>
    public void MarkPredicted(int sequence, bool paused)
    {
        _predicted[Slot(sequence)] = sequence;
        _ranPaused[Slot(sequence)] = paused;
    }

    /// <summary>Whether the command in the sequence's slot last ran with the engine paused (B949).</summary>
    /// <param name="sequence">Its sequence.</param>
    /// <returns>True when it has been predicted and its last run was paused.</returns>
    public bool RanPaused(int sequence) => HasBeenPredicted(sequence) && _ranPaused[Slot(sequence)];

    /// <summary>A packet read, with the last command its state includes.</summary>
    /// <param name="tick">The tick it is read at.</param>
    /// <param name="acknowledged">Its acknowledgement.</param>
    public void ReadPacket(int tick, int acknowledged)
    {
        _packets[_packetsRead % MultiplayerBackup] = (tick, acknowledged);
        _packetsRead++;
        _packetsHeld = null;
        Version++;
    }

    /// <summary>
    /// `CInput::GetUserCmd`: the command in the sequence's slot when its DECODED `command_number` is the sequence
    /// (`in_main.cpp:1405`), else null — overwritten by a newer one, or decoded from `nullcmd` without a number (1).
    /// </summary>
    /// <param name="sequence">Its sequence.</param>
    /// <returns>The command, or null.</returns>
    /// <remarks>
    /// A slot never written is the zeroed `CUserCmd` the buffer was allocated with (`in_main.cpp:1652`, `Reset` in
    /// `usercmd.h:41-43`): number 0, so it answers sequence 0 and no other. The engine allocates it once per process
    /// (`Init_All`), so this is a client that has played nothing before; one that has still holds the previous demo's.
    /// </remarks>
    public RecordedUserCommand? Get(int sequence)
    {
        if (_commands[Slot(sequence)] is not { } held)
        {
            return sequence == 0 ? Unwritten : null;
        }

        return held.Command.CommandNumber == sequence ? held : null;
    }

    /// <summary>`CUserCmd::Reset`'s command: every field zero.</summary>
    private static readonly RecordedUserCommand Unwritten =
        new(0, 0, new UserCommand(0, 0, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>
    /// Whether a command in a list held by sequence answers `GetUserCmd` for one: read as that sequence, so it is the one
    /// in the slot, and decoded with it as its number.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="sequence">The sequence asked for.</param>
    /// <returns>True when `GetUserCmd( sequence )` would return it.</returns>
    public static bool Holds(RecordedUserCommand command, int sequence)
    {
        ArgumentNullException.ThrowIfNull(command);

        return command.Sequence == sequence && command.Command.CommandNumber == sequence;
    }

    /// <summary>The commands held, in sequence order.</summary>
    public IReadOnlyList<RecordedUserCommand> Commands
    {
        get
        {
            if (_commandsHeld is { } built)
            {
                return built;
            }

            List<RecordedUserCommand> held = new(MultiplayerBackup);
            foreach (RecordedUserCommand? command in _commands)
            {
                if (command is not null)
                {
                    held.Add(command);
                }
            }

            held.Sort(static (left, right) => left.Sequence.CompareTo(right.Sequence));
            _commandsHeld = held;
            return held;
        }
    }

    /// <summary>The last <see cref="MultiplayerBackup"/> packets' ticks and acknowledgements, in read order.</summary>
    public IReadOnlyList<(int Tick, int Acknowledged)> Packets
    {
        get
        {
            if (_packetsHeld is { } built)
            {
                return built;
            }

            int count = Math.Min(_packetsRead, MultiplayerBackup);
            (int Tick, int Acknowledged)[] read = new (int, int)[count];
            for (int index = 0; index < count; index++)
            {
                read[index] = _packets[(_packetsRead - count + index) % MultiplayerBackup];
            }

            _packetsHeld = read;
            return read;
        }
    }

    private static int Slot(int sequence) => ((sequence % MultiplayerBackup) + MultiplayerBackup) % MultiplayerBackup;
}
