using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// **The quick pre-read** (D283 group G step 3a): one in-order parse of a recording at open that keeps only the small lists
/// `DemoPlayer` reads before any host has run, and none of the messages.
/// </summary>
/// <remarks>
/// The owner on D283: *"running from the front, without anything in memory, because valve does not keep jack shit from
/// the demo in memory"*; his Q2 answer allows a quick pre-read for what the look-ahead extras need (`demo_retimeview`,
/// D238, reads ±333 packets of server ticks). *Measured* (the `message-parse` probe, f12, Release): 1.8 s for 96,596
/// commands and 277,262 messages, 173 MiB allocated and none kept, against a 58 MiB file.
///
/// Each value is read as the engine's client reads it: every command at the tick `CDemoPlayer::ReadPacket` reads it on
/// (<see cref="ReadTicks"/>); `ProcessServerInfo` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1801f9720</c>) sets the
/// tick interval (inside its accepted range), `cl.m_nMaxClients` and `IsHLTV`; `ProcessSetConVar` sets each value as read.
/// </remarks>
public sealed class DemoPreRead
{
    private DemoPreRead(List<DemoViewCommand> viewCommands, List<(int Tick, ServerConVars ConVars)> conVarChanges)
    {
        ViewCommands = viewCommands;
        ConVarChanges = conVarChanges;
    }

    /// <summary>
    /// Every packet and signon with its <c>democmdinfo_t</c> and last <c>net_Tick</c>, and each <c>dem_synctick</c> and
    /// <c>dem_stop</c> where it sits, in stream order: the demo player's commands (B56, D238). A packet's tick is the one it
    /// is read on; a signon keeps its block tick.
    /// </summary>
    internal IReadOnlyList<DemoViewCommand> ViewCommands { get; }

    /// <summary>Every <c>dem_usercmd</c> that reads, in stream order: what the recorder aimed at, command by command (B1401).</summary>
    internal IReadOnlyList<RecordedInput> Inputs { get; private init; } = [];

    /// <summary>The server's convars after each set, at the tick it is read on and never before the set ahead of it.</summary>
    /// <remarks>
    /// A signon's set holds from where <see cref="ReadTicks.ReadAt"/> places it (B843 reviews 4 to 7, one rule with the
    /// clock since B880 review 12). Every stamp is at least the one before it, so `ServerConVarsAt`'s binary search holds
    /// whatever the stream does (B843 review 8; a POV demo's packets can repeat a tick, finding 106): a packet repeating a
    /// tick after a late signon takes the signon's stamp.
    /// </remarks>
    internal IReadOnlyList<(int Tick, ServerConVars ConVars)> ConVarChanges { get; }

    /// <summary>
    /// Each entry of a table with a callback (<see cref="PrecacheArrivals"/>: models, dynamic models, sounds, generic,
    /// decals, particle system names, materials) as the engine's callback fires on it, at the tick it is read: what the
    /// level loads, as the engine loads it (D286, `SetModel` <c>0x1800a3d10</c>), and what D287's look-ahead holds above it.
    /// Each reader picks its table by <see cref="PrecacheArrival.Table"/>. With them, under <see cref="RosterBuilder.TableName"/>,
    /// each player's spray (<see cref="PlayerInfo.Logo"/>) by his entity index.
    /// </summary>
    /// <remarks>
    /// Read from every command whose messages carry a table: a signon's, a packet's, and the <c>dem_stringtables</c> block
    /// (<see cref="PrecacheArrivals.AtLevelLoad"/>).
    /// </remarks>
    public IReadOnlyList<PrecacheArrival> Precached { get; private init; } = [];

    /// <summary>Whether `svc_ServerInfo` said SourceTV: `engine->IsHLTV()`.</summary>
    public bool IsSourceTv { get; private init; }

    /// <summary>The server's tick interval, or 0 when no accepted one was read.</summary>
    public float IntervalPerTick { get; private init; }

    /// <summary>`cl.m_nMaxClients`, or 0 before any `svc_ServerInfo`.</summary>
    public int MaxClients { get; private init; }

    /// <summary>The playback tick the first packet is read on, or 0 with none.</summary>
    /// <remarks>Never a signon's: its block tick is the server's when recording began (<c>z1800</c>: 70,718).</remarks>
    public int FirstTick => ViewCommands.FirstOrDefault(static command => command.Type == DemoCommandType.Packet).Tick;

    /// <summary>
    /// The playback tick the demo player reads `dem_stop` on (<see cref="DemoPacketReader.LastWaitedTick"/>, B937): the
    /// transport's end, whatever the header's count says.
    /// </summary>
    public int StopTick { get; private init; }

    /// <summary>Where and why the file is cut or damaged; null for one that ends on a whole command (B1293).</summary>
    public string? Broken { get; private set; }

    /// <summary>
    /// `engine->IsPlayingDemoALocallyRecordedDemo()` (*disassembled*, `engine.dll` of 2026-12 `0x180072900`): the nine first letters of the header's server
    /// are "localhost", so a listen server's recording of itself and not a player's on someone else's (B861).
    /// </summary>
    public bool LocallyRecorded { get; private set; }

    /// <summary>
    /// Whether the recording carries a camera of its own: a packet's `democmdinfo_t` with an origin, in a demo SourceTV did not
    /// record. SourceTV leaves every one blank.
    /// </summary>
    public bool HasRecordedView =>
        !IsSourceTv && ViewCommands.Any(static command => command.IsPacket && command.View.Origin != (0f, 0f, 0f));

    /// <summary>
    /// Whether a full <c>PacketEntities</c> was read: the engine drops every delta before one and never reaches signon state 6,
    /// so a demo without one draws no entity (B880 review 14, item 7).
    /// </summary>
    public bool ReadAFullSnapshot { get; private init; }

    /// <summary>
    /// The watcher's own interp (`cl_interp` and friends from his config) under the server's bounds as they stand at each
    /// tick (B849): `GetClientInterpAmount` is computed when asked, so a bound set mid-recording delays from its tick on.
    /// </summary>
    /// <param name="client">The watcher's settings.</param>
    /// <returns>The schedule.</returns>
    public InterpolationSchedule Interpolation(ClientInterp client) =>
        InterpolationSchedule.From(client, new ServerConVars(), ConVarChanges, IntervalPerTick);

    /// <summary>Reads a whole demo file.</summary>
    /// <param name="file">The file, header included.</param>
    /// <returns>The lists.</returns>
    public static DemoPreRead Read(ReadOnlyMemory<byte> file)
    {
        string? broken = null;
        DemoHeader header = DemoHeader.Parse(file.Span);
        DemoPreRead read = Read(header.NetworkProtocol, DemoCommandReader.Read(file[DemoHeader.SizeBytes..], reason => broken = reason));
        read.Broken = broken;
        read.LocallyRecorded = header.ServerName.StartsWith("localhost", StringComparison.Ordinal);
        return read;
    }

    /// <summary>Reads a demo's commands, in file order.</summary>
    /// <param name="networkProtocol">The header's network protocol, which the message reader needs.</param>
    /// <param name="commands">The commands.</param>
    /// <returns>The lists.</returns>
    internal static DemoPreRead Read(int networkProtocol, IEnumerable<DemoCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        NetDecodeState state = new() { NetworkProtocol = (ushort)networkProtocol };
        ReadTicks ticks = new();
        ServerConVars conVars = new();
        List<DemoViewCommand> views = [];
        List<(int Tick, ServerConVars ConVars)> changes = [];
        float interval = 0f;
        bool sourceTv = false;
        int maxClients = 0;
        int stopTick = 0;
        bool stopped = false;
        PrecacheArrivals arrivals = new();
        List<PrecacheArrival> precached = [];
        List<RecordedInput> inputs = [];

        foreach (DemoCommand command in DemoPacketReader.ReadAhead(commands))
        {
            if (command.Type == DemoCommandType.Packet)
            {
                ticks.NotePacket(command.Tick);
            }

            int readAt = ticks.ReadAt(command.Type, command.Tick);

            stopped |= command.Type == DemoCommandType.Stop;
            if (!stopped && DemoPacketReader.Waits(command.Type))
            {
                stopTick = Math.Max(stopTick, command.Tick);
            }

            if (command.Type is DemoCommandType.SyncTick or DemoCommandType.Stop)
            {
                views.Add(new DemoViewCommand(command.Type, readAt, default));
                continue;
            }

            if (command.Type == DemoCommandType.UserCmd && RecordedInput.Of(command) is { } input)
            {
                inputs.Add(input);
                continue;
            }

            // The `dem_stringtables` block carries tables only: its precaches, and nothing the demo player reads.
            bool viewed = command.Type is DemoCommandType.Signon or DemoCommandType.Packet;
            if (!viewed && command.Type != DemoCommandType.StringTables)
            {
                continue;
            }

            int? serverTick = null;
            int stamp = ticks.StampAt(command.Type, command.Tick);
            bool levelLoad = PrecacheArrivals.AtLevelLoad(command.Type);

            // A packet that cannot be read to its end gives what was read before the fault (`NetMessageReader` reports a
            // stop rather than throwing), so a broken packet costs only itself (D224), as it does the host.
            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                switch (message)
                {
                    // Every precache table's callback, in the order read (`SetModel`, the dynamic loader's, `SetSound`, the
                    // decal's, the client's `ParticleEffectNames` and `Materials`); a table with none reads nothing.
                    case CreateStringTableMessage created:
                        precached.AddRange(arrivals.Read(created.Name, created.Entries, replace: true, stamp, levelLoad));
                        Logos(created.Name, created.Entries, stamp, levelLoad);
                        break;

                    case UpdateStringTableMessage updated when state.StringTableName(updated.TableId) is { } table:
                        precached.AddRange(arrivals.Read(table, updated.Entries, replace: false, stamp, levelLoad));
                        Logos(table, updated.Entries, stamp, levelLoad);
                        break;

                    case NetTickMessage netTick:
                        serverTick = netTick.Tick;
                        break;

                    case ServerInfoMessage server:
                        interval = DemoHost.AcceptsTickInterval(server.IntervalPerTick) ? server.IntervalPerTick : interval;
                        sourceTv = server.IsSourceTv;
                        maxClients = server.MaxPlayers;
                        break;

                    case SetConVarMessage set:
                        conVars.Apply(set);
                        changes.Add((changes.Count > 0 ? Math.Max(readAt, changes[^1].Tick) : readAt, conVars.Snapshot()));
                        break;

                    case PacketEntitiesMessage { IsFullSnapshot: true }:
                        ticks.NoteFullSnapshot();
                        break;

                    default:
                        break;
                }
            }

            if (!viewed)
            {
                continue;
            }

            views.Add(new DemoViewCommand(
                command.Type,
                ticks.StampAt(command.Type, command.Tick),
                command.Prologue.Length >= RecordedView.SizeBytes ? RecordedView.Parse(command.Prologue.Span) : default,
                serverTick,
                RecordedUserCommand.Acknowledged(command.Prologue.Span),
                inputs.Count - 1));
        }

        return new DemoPreRead(views, changes)
        {
            IntervalPerTick = interval, IsSourceTv = sourceTv, MaxClients = maxClients, Precached = precached,
            StopTick = stopTick, ReadAFullSnapshot = ticks.SignonFull, Inputs = inputs,
        };

        // Each player's spray, under the table that names it, so what the watcher's own TF2 holds of them loads with the map.
        void Logos(string table, IReadOnlyList<StringTableEntry> entries, int stamp, bool levelLoad)
        {
            if (!string.Equals(table, RosterBuilder.TableName, StringComparison.Ordinal))
            {
                return;
            }

            Dictionary<int, PlayerInfo> named = [];
            RosterBuilder.Apply(entries, named);

            foreach (PlayerInfo player in named.Values)
            {
                if (player.Logo is { } logo)
                {
                    precached.Add(new PrecacheArrival(RosterBuilder.TableName, player.EntityIndex, logo, Preload: false, stamp, levelLoad));
                }
            }
        }
    }
}
