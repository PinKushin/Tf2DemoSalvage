using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>
/// TF2's demo player's read side: `CDemoPlayer::ReadPacket` (engine.dll x64 `0x1800741e0`), called in a loop by
/// `CNetChan::ProcessPlayback` (`0x1801d2870`) once per host tick until it hands back nothing (finding 118, D283).
/// </summary>
/// <remarks>
/// <para>
/// A call returns at most one network packet (`dem_packet` or `dem_signon`) and gives every other command to the caller's
/// handler as it passes. Once the client is fully connected, a packet, console command or user command whose tick is later
/// than the playback tick is left unread and the call returns nothing: it waits for a later host tick. Sign-on, sync-tick,
/// data-table, string-table and stop commands never wait.
/// </para>
/// <para>
/// The playback tick is the host tick minus <see cref="TickOffset"/> (`GetPlaybackTick`, `0x180073230`). `dem_synctick`
/// sets the offset to the host tick, so playback starts at zero there; while skipping, each packet sets it so the playback
/// tick is that packet's tick.
/// </para>
/// <para>
/// Not ported, because nothing here plays a timedemo or arms `demo_pause`: timedemo's one-packet-per-frame wait, the pause
/// at `demo_pause`'s tick and the timed resume. The owner of the host loop adds them where they are needed.
/// </para>
/// <para>
/// The commands are pulled one at a time, as the engine reads one command header at a time off the file
/// (`CDemoFile::ReadCmdHeader`): a command that must wait is held, as the engine seeks back to its header, and nothing
/// after it is read.
/// </para>
/// <para>
/// **A copy resumes where its original was** (D283 step 4's snapshot): the position is the count of commands pulled, and a
/// copy, which leaves the enumerator behind, opens the commands again and steps past that many.
/// </para>
/// </remarks>
/// <param name="commands">The demo's commands, in file order.</param>
public sealed class DemoPacketReader(IEnumerable<DemoCommand> commands) : IDisposable
{
    /// <summary>Packets a skip reads in one frame before `ReadPacket` returns nothing: a call count above 99 ends it.</summary>
    private const int SkipReadsPerFrame = 99;

    private const int NoSkip = -1;

    private readonly IEnumerable<DemoCommand> _source = commands;

    // ponytail: a resumed copy re-walks the commands before its position; a byte offset if a streamed demo's seek is slow.
    [Scene.StateCopy.NotCopied]
    private IEnumerator<DemoCommand>? _commands;

    private int _consumed;
    private DemoCommand? _held;
    private int _skipTarget = NoSkip;
    private bool _skipAwaitsSyncTick;
    private int _skipReads;

    /// <summary>The host tick the playback tick counts from (`m_nTickOffset`, player `+0x550`).</summary>
    public int TickOffset { get; private set; }

    /// <summary>Whether a `dem_stop` was read.</summary>
    public bool Stopped { get; private set; }

    /// <summary>The commands this reader walks, which a copy shares.</summary>
    internal IEnumerable<DemoCommand> Source => _source;

    /// <summary>Whether a `dem_synctick` was read, so the playback tick counts from it.</summary>
    public bool Synced { get; private set; }

    /// <summary>Whether a skip is under way (`IsSkipping`).</summary>
    public bool IsSkipping => _skipTarget != NoSkip;

    /// <summary>The playback tick at a host tick (`GetPlaybackTick`).</summary>
    /// <param name="hostTick">The host's tick count.</param>
    /// <returns>The demo tick being played.</returns>
    public int PlaybackTick(int hostTick) => hostTick - TickOffset;

    /// <summary>
    /// Starts a skip forward to a tick (`CDemoPlayer::SkipToTick`, `0x180074e10`). A target behind the playback tick is
    /// the caller's: the engine reloads the file and skips from its start, armed to wait for the first `dem_synctick`.
    /// </summary>
    /// <param name="target">The tick to skip to.</param>
    /// <param name="awaitSyncTick">Whether the skip starts only at the next `dem_synctick` (a reload's skip).</param>
    public void SkipToTick(int target, bool awaitSyncTick = false)
    {
        _skipTarget = target;
        _skipAwaitsSyncTick = awaitSyncTick && target > 0;
    }

    /// <summary>Reads the next network packet the playback tick has reached (`CDemoPlayer::ReadPacket`).</summary>
    /// <param name="hostTick">The host's tick count this call is made on.</param>
    /// <param name="fullyConnected">Whether the client's sign-on is complete (state 6); before it nothing waits.</param>
    /// <param name="handle">Given every command that is not returned, in file order, as it is read.</param>
    /// <returns>The packet, or null when the next command must wait, a skip's frame is spent, or playback stopped.</returns>
    public DemoCommand? ReadPacket(int hostTick, bool fullyConnected, Action<DemoCommand> handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        if (Stopped)
        {
            return null;
        }

        if (IsSkipping)
        {
            if (++_skipReads > SkipReadsPerFrame)
            {
                _skipReads = 0;
                return null;
            }

            if (!_skipAwaitsSyncTick && PlaybackTick(hostTick) >= _skipTarget)
            {
                _skipTarget = NoSkip;
            }
        }
        else
        {
            _skipReads = 0;
        }

        while ((_held ??= Next()) is { } command)
        {
            if (Waits(command.Type) && fullyConnected && !IsSkipping && command.Tick > PlaybackTick(hostTick))
            {
                return null;
            }

            _held = null;

            switch (command.Type)
            {
                case DemoCommandType.SyncTick:
                    TickOffset = hostTick;
                    Synced = true;
                    _skipAwaitsSyncTick = false;
                    handle(command);
                    break;

                case DemoCommandType.Stop:
                    Stopped = true;
                    handle(command);
                    return null;

                case DemoCommandType.Packet or DemoCommandType.Signon:
                    if (IsSkipping)
                    {
                        TickOffset = hostTick - command.Tick;
                    }

                    return command;

                default:
                    handle(command);
                    break;
            }
        }

        // The file ran out with no `dem_stop`: `CDemoFile::ReadCmdHeader` (`0x1800bf520`) reads a failed header as command
        // 7 ("Missing end tag in demo file."), so playback stops as at its own.
        Stopped = true;
        return null;
    }

    /// <summary>
    /// Every command, in file order, read as the sign-on phase reads: nothing waits, each packet is returned and every
    /// other command handed over as it passes. The whole-recording timeline reads this way (D283 step 2), because it is
    /// built ahead of playback and places each command at its own read tick (`EntityStateTable.ReadAt`).
    /// </summary>
    /// <param name="commands">The demo's commands, in file order.</param>
    /// <returns>The same commands, in the same order, pulled no further than the next packet.</returns>
    public static IEnumerable<DemoCommand> ReadAhead(IEnumerable<DemoCommand> commands)
    {
        using DemoPacketReader reader = new(commands);
        List<DemoCommand> passed = [];

        while (true)
        {
            DemoCommand? packet = reader.ReadPacket(0, fullyConnected: false, passed.Add);

            foreach (DemoCommand command in passed)
            {
                yield return command;
            }

            if (packet is not { } read)
            {
                yield break;
            }

            passed.Clear();
            yield return read;
        }
    }

    /// <summary>
    /// The playback tick `ReadPacket` reads `dem_stop` on, played forward: the latest tick of a command that waits before
    /// it, since `dem_stop` itself never waits and is read in the same `ProcessPlayback` as the command before it (B937). A
    /// file with no `dem_stop` stops there too, at its end.
    /// </summary>
    /// <remarks>
    /// Exact for a recording played forward after its one `dem_synctick` and its first full update, which is every
    /// recording the engine writes. This tick is later than the reader's stop, and never earlier, in two cases: the highest
    /// waiting tick sits before the first full update (nothing waits then), or a skip reads the end (a skip waits for
    /// nothing and plays at the last packet's tick). The transport then runs on over the held last frame and ends (B937
    /// review 3, Fable, Gemini, GLM). Not handled: a second `dem_synctick`, which the engine never writes, resets the tick
    /// offset, so the reader stops on this tick but later in host ticks, and the transport would hold at its end waiting
    /// for that stop (review 4, Fable).
    /// </remarks>
    /// <param name="commands">The demo's commands, in file order.</param>
    /// <returns>That tick, or 0 when nothing waits or every tick is negative.</returns>
    public static int LastWaitedTick(IEnumerable<DemoCommand> commands) =>
        commands.TakeWhile(static command => command.Type != DemoCommandType.Stop)
            .Where(static command => Waits(command.Type))
            .Aggregate(0, static (latest, command) => Math.Max(latest, command.Tick));

    /// <inheritdoc/>
    public void Dispose() => _commands?.Dispose();

    /// <summary>The next command off the file, opening it at this reader's position the first time.</summary>
    private DemoCommand? Next()
    {
        _commands ??= _source.Skip(_consumed).GetEnumerator();
        if (!_commands.MoveNext())
        {
            return null;
        }

        _consumed++;
        return _commands.Current;
    }

    /// <summary>The commands `ReadPacket` holds back until their tick: all but mask `0x1ca`'s (1, 3, 6, 7, 8).</summary>
    internal static bool Waits(DemoCommandType type) =>
        type is DemoCommandType.Packet or DemoCommandType.ConsoleCmd or DemoCommandType.UserCmd;
}
