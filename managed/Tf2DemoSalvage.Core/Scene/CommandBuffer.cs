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
/// </remarks>
public sealed class CommandBuffer
{
    /// <summary>`MULTIPLAYER_BACKUP` (`c_baseentity.h:109`).</summary>
    public const int MultiplayerBackup = 90;

    private readonly RecordedUserCommand?[] _commands = new RecordedUserCommand?[MultiplayerBackup];
    private readonly (int Tick, int Acknowledged)[] _packets = new (int, int)[MultiplayerBackup];
    private int _packetsRead;

    /// <summary>`cl.lastoutgoingcommand`: the last usercmd's sequence; null before one.</summary>
    public int? LastOutgoing { get; private set; }

    /// <summary>A `dem_usercmd` read: into its slot.</summary>
    /// <param name="command">The command.</param>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> is null.</exception>
    public void ReadUserCmd(RecordedUserCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        _commands[Slot(command.Sequence)] = command;
        LastOutgoing = command.Sequence;
    }

    /// <summary>A packet read, with the last command its state includes.</summary>
    /// <param name="tick">The tick it is read at.</param>
    /// <param name="acknowledged">Its acknowledgement.</param>
    public void ReadPacket(int tick, int acknowledged)
    {
        _packets[_packetsRead % MultiplayerBackup] = (tick, acknowledged);
        _packetsRead++;
    }

    /// <summary>`CInput::GetUserCmd`: the command, or null once a newer one has taken its slot.</summary>
    /// <param name="sequence">Its sequence.</param>
    /// <returns>The command, or null.</returns>
    public RecordedUserCommand? Get(int sequence) => _commands[Slot(sequence)] is { } held && held.Sequence == sequence ? held : null;

    /// <summary>The commands held, in sequence order.</summary>
    public IReadOnlyList<RecordedUserCommand> Commands
    {
        get
        {
            List<RecordedUserCommand> held = new(MultiplayerBackup);
            foreach (RecordedUserCommand? command in _commands)
            {
                if (command is not null)
                {
                    held.Add(command);
                }
            }

            held.Sort(static (left, right) => left.Sequence.CompareTo(right.Sequence));
            return held;
        }
    }

    /// <summary>The last <see cref="MultiplayerBackup"/> packets' ticks and acknowledgements, in read order.</summary>
    public IReadOnlyList<(int Tick, int Acknowledged)> Packets
    {
        get
        {
            int count = Math.Min(_packetsRead, MultiplayerBackup);
            (int Tick, int Acknowledged)[] read = new (int, int)[count];
            for (int index = 0; index < count; index++)
            {
                read[index] = _packets[(_packetsRead - count + index) % MultiplayerBackup];
            }

            return read;
        }
    }

    private static int Slot(int sequence) => ((sequence % MultiplayerBackup) + MultiplayerBackup) % MultiplayerBackup;
}
