using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>Where one recording breaks off in a file and another goes on, and the file with the two behind one another (B1294, D309).</summary>
/// <remarks>
/// A server's bytes end at a multiple of <see cref="DemoMend.WriteBlock"/> and the other's go on in the middle of one of its packets. So the
/// packet that reaches across that place is of both and is left out, and the next whole one is looked for: the first place from which twelve
/// commands stand one behind the other with ticks in order.
///
/// **The second goes on from the first's world.** SourceTV sends the whole world once, at its start, and after it what changes; the start of the
/// second is what the first wrote over. Both servers ran one map from one start, so what the map makes is the same; what the game made since may be
/// another thing under the same number, which <see cref="Schema.EntityDecoder.TablesReplaced"/> finds out. What the second's players did before
/// it, their class or team, can be the first's until they change.
///
/// **Ticks go on**: the second's own begin anywhere, before or after where the first broke off, and playback runs one way.
///
/// **It ends at the second's `dem_stop`**, as the engine does. What is behind it is the rest of the longer of the two.
/// </remarks>
internal static class DemoJoins
{
    /// <summary>How many commands in order are a recording and no chance.</summary>
    private const int Chain = 12;

    /// <summary>More ticks than lie between two packets.</summary>
    private const int MostApart = 400;

    /// <summary>How far behind a break the next command is looked for. The farthest measured is 2,529 bytes.</summary>
    private const int Reach = 1 << 20;

    /// <summary>`playback_time`, `playback_ticks` and `playback_frames` in the header.</summary>
    private const int TimeOffset = 1056, TicksOffset = 1060, FramesOffset = 1064;

    /// <summary>The joined file.</summary>
    /// <param name="file">The demo.</param>
    /// <param name="start">What comes before <paramref name="resume"/>: the header at least.</param>
    /// <param name="resume">Where in the file its own bytes go on.</param>
    /// <param name="at">Where its first command behind the load data stands, or one before that.</param>
    /// <param name="roster">A block of tables that takes the first's players away; empty for none.</param>
    /// <returns>It, and how often one goes over into the other; null for a file that is of one recording.</returns>
    public static (DemoPieces Pieces, int Joins)? After(Stream file, byte[] start, long resume, long at, byte[] roster)
    {
        List<DemoPiece> pieces = [new DemoPiece(start)];
        List<long> tickAt = [];
        List<int> ticks = [];
        long output = start.Length - resume;
        long began = resume, end = file.Length;
        int joins = 0, frames = 0, shift = 0, last = 0;

        // The commands of the block being walked, and the one that reaches into it.
        List<(long At, long Next, int Last, bool Packet)> walked = [];

        while (at < file.Length)
        {
            if (DemoMend.Command(file, at) is { } command)
            {
                if (command.Type == DemoCommandType.Stop)
                {
                    end = joins > 0 ? Math.Min(command.Next, file.Length) : file.Length;
                    Shift(at, command.Tick);
                    break;
                }

                bool packet = command.Type == DemoCommandType.Packet;

                if (walked.Count > 0 && walked[^1].Next <= Seam(at))
                {
                    walked.Clear();
                }

                walked.Add((at, command.Next, last, packet));

                if (!DemoMend.IsLoadData(command.Type))
                {
                    Shift(at, command.Tick);
                    last = packet ? command.Tick + shift : last;
                    frames += packet ? 1 : 0;
                }

                at = command.Next;
                continue;
            }

            // From the seam and not from where the damage shows: what stands behind it can pass for a command or two, and those reach over whole ones.
            // A recording that is damaged without another in it has its own commands there, and goes on behind the damage.
            long seam = Seam(at);
            (long At, int Tick, int Apart)? found = Next(file, seam);
            bool own = found is { } first && walked.Exists(command => command.At == first.At);

            if ((own || seam < began ? Next(file, at + 1) : found) is not { } next)
            {
                break;
            }

            // The command that reaches across the seam is of both.
            int across = own || seam < began ? -1 : walked.FindIndex(command => command.Next > seam);

            if (across >= 0)
            {
                at = walked[across].At;
                last = walked[across].Last;
                frames -= walked.Skip(across).Count(static command => command.Packet);

                while (tickAt.Count > 0 && tickAt[^1] > output + at)
                {
                    tickAt.RemoveAt(tickAt.Count - 1);
                    ticks.RemoveAt(ticks.Count - 1);
                }
            }

            pieces.Add(new DemoPiece(began, at));
            output += at;
            shift = last + next.Apart - next.Tick;

            if (roster.Length > 0)
            {
                pieces.Add(new DemoPiece(Tables(roster, last)));
                output += pieces[^1].Length;
            }

            output -= next.At;
            (began, at) = (next.At, next.At);
            walked.Clear();
            joins++;
        }

        if (joins == 0)
        {
            return null;
        }

        pieces.Add(new DemoPiece(began, end));

        float seconds = BinaryPrimitives.ReadSingleLittleEndian(start.AsSpan(TimeOffset));
        int stated = BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(TicksOffset));
        BinaryPrimitives.WriteSingleLittleEndian(start.AsSpan(TimeOffset), last * (seconds > 0f && stated > 0 ? seconds / stated : (float)SceneInterval));
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(TicksOffset), last);
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(FramesOffset), frames);

        return (new DemoPieces([.. pieces], [.. tickAt], [.. ticks]), joins);

        void Shift(long place, int tick)
        {
            if (shift != 0)
            {
                tickAt.Add(output + place + 1);
                ticks.Add(tick + shift);
            }
        }
    }

    /// <summary>The multiple of the block a command's head reaches over, else the last one before it.</summary>
    private static long Seam(long at) => (at + DemoMend.LongestHead - 1) / DemoMend.WriteBlock * DemoMend.WriteBlock;

    /// <summary>TF2's tick, for a header that states no length.</summary>
    private const double SceneInterval = 0.015;

    /// <summary>The next place a recording goes on from, its first tick and how far apart its packets are; null where none does.</summary>
    private static (long At, int Tick, int Apart)? Next(Stream file, long from)
    {
        byte[] bytes = DemoMend.BytesAt(file, from, (int)Math.Min(Reach, file.Length - from));

        for (int at = 0; at < bytes.Length; at++)
        {
            if (bytes[at] == (byte)DemoCommandType.Packet && InOrder(file, from + at) is { } order)
            {
                return (from + at, order.Tick, order.Apart);
            }
        }

        return null;
    }

    /// <summary>The tick and the spacing of a packet that commands follow in order; null for a chance.</summary>
    private static (int Tick, int Apart)? InOrder(Stream file, long at)
    {
        int? first = null, last = null;
        int apart = 0;

        for (int count = 0; count < Chain; count++)
        {
            if (DemoMend.Command(file, at) is not { } command || DemoMend.IsLoadData(command.Type) || command.Tick < 0
                || (last is { } before && command.Tick - before is < 0 or > MostApart))
            {
                return null;
            }

            first ??= command.Tick;
            apart = apart == 0 ? command.Tick - first.Value : apart;
            last = command.Tick;
            at = command.Next;

            if (command.Type == DemoCommandType.Stop)
            {
                break;
            }
        }

        return first is { } tick && apart > 0 ? (tick, apart) : null;
    }

    /// <summary>`dem_stringtables` with one block.</summary>
    private static byte[] Tables(byte[] block, int tick)
    {
        byte[] command = new byte[DemoCommandReader.CommandHeaderBytes + DemoMend.LengthBytes + block.Length];
        command[0] = (byte)DemoCommandType.StringTables;
        BinaryPrimitives.WriteInt32LittleEndian(command.AsSpan(1), tick);
        BinaryPrimitives.WriteInt32LittleEndian(command.AsSpan(DemoCommandReader.CommandHeaderBytes), block.Length);
        block.CopyTo(command, DemoCommandReader.CommandHeaderBytes + DemoMend.LengthBytes);
        return command;
    }
}
