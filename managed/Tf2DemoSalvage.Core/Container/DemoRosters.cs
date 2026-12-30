using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>Who was in a mended demo's matches before it recorded them (B1298, D309): the list that said so is the other server's, or lost.</summary>
/// <remarks>
/// **The demo tells who stands where**: `player_death` has its victim's user ID beside his entity, and whoever plays dies. **It does not tell his name**, but
/// a server's log does, in each of its lines: `"name&lt;user ID&gt;&lt;Steam ID&gt;&lt;team&gt;"`. The log is the user's to give, a file beside the demo of the demo's name ending in `.log`;
/// without it such a player is `Unknown` and his number, so that two of them can be told apart.
///
/// **A log is one server's and the file has two**, each with user IDs of its own: it names the players of the recording that has five kills in a row with it.
///
/// Whoever connects in the recording is named by the demo itself, and is left to it.
/// </remarks>
internal static partial class DemoRosters
{
    /// <summary>What a log is not longer than: a match's is some hundreds of kilobytes.</summary>
    private const long MostLog = 1 << 26;

    /// <summary>What a line of one is not longer than: the engine writes it from a buffer of 1,024.</summary>
    private const int MostLine = 4096;

    /// <summary>`ABSOLUTE_PLAYER_LIMIT` (public/const.h), the highest entity a player has.</summary>
    private const int LastPlayer = 255;

    /// <summary>`player_info_t`'s fields as <see cref="PlayerInfo.RecordFields"/> has them.</summary>
    private const int NameBytes = 32, UserIdAt = 32, GuidAt = 36, GuidBytes = 33, FriendsIdAt = 72, FakePlayerAt = 108;

    /// <summary>What a log has for the Steam ID of a bot.</summary>
    private const string Bot = "BOT";

    /// <summary>A player as a server's log names him.</summary>
    /// <param name="Name">His name, the last he had.</param>
    /// <param name="SteamId">His Steam ID as the log writes it.</param>
    internal readonly record struct Logged(string Name, string SteamId);

    /// <summary>A server's log.</summary>
    /// <param name="Players">Each player by his user ID.</param>
    /// <param name="Kills">Who killed whom, by user IDs, in order.</param>
    internal sealed record ServerLog(IReadOnlyDictionary<int, Logged> Players, IReadOnlyList<(int Killer, int Victim)> Kills)
    {
        /// <summary>How many kills in a row are the same match: two teams of six have 72 pairs, so two matches of 350 kills have a row of five alike by a chance of one in some ten thousand.</summary>
        private const int InARow = 5;

        /// <summary>No log.</summary>
        public static ServerLog None { get; } = new(new Dictionary<int, Logged>(), []);

        /// <summary>The players it names of a recording: none of another server's or another match's, whose kills are not in it.</summary>
        /// <param name="recording">The recording.</param>
        /// <returns>Each by his user ID.</returns>
        public IReadOnlyDictionary<int, Logged> Of(Recording recording) => Rows(Kills).Intersect(Rows(recording.Kills)).Any() ? Players : None.Players;

        private static IEnumerable<string> Rows(IReadOnlyList<(int Killer, int Victim)> kills) =>
            Enumerable.Range(0, Math.Max(0, kills.Count - InARow + 1)).Select(first => string.Join(' ', Enumerable.Range(first, InARow).Select(at => kills[at])));
    }

    /// <summary>One of a mended demo's recordings.</summary>
    /// <param name="There">Who was there as it began: by slot, his user ID.</param>
    /// <param name="Kills">Who killed whom in it, by user IDs.</param>
    internal sealed record Recording(Dictionary<int, int> There, List<(int Killer, int Victim)> Kills);

    /// <summary>The log that lies beside a demo.</summary>
    /// <param name="path">The demo's path.</param>
    /// <returns>It; <see cref="ServerLog.None"/> where there is none that can be read, and that is said.</returns>
    public static ServerLog LogBeside(string path)
    {
        FileInfo log = new(LogOf(path));

        if (!log.Exists)
        {
            return ServerLog.None;
        }

        if (log.Length > MostLog)
        {
            Diagnostics.DecodeLog.Lost("roster", $"{log.Name} is too long to be a match's log and is not read");
            return ServerLog.None;
        }

        try
        {
            return Parse(File.ReadLines(log.FullName));
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or RegexMatchTimeoutException)
        {
            // The demo plays without the names.
            Diagnostics.DecodeLog.Lost("roster", $"reading {log.Name}", unread);
            return ServerLog.None;
        }
    }

    /// <summary>Where a demo's log lies.</summary>
    /// <param name="path">The demo's path.</param>
    /// <returns>The path of it, whether there is one or not.</returns>
    public static string LogOf(string path) => Path.ChangeExtension(path, ".log");

    /// <summary>Reads a server's log.</summary>
    /// <param name="lines">Its lines.</param>
    /// <returns>The log.</returns>
    /// <remarks>Of each line whom it begins with, and whom he killed. What stands behind them can be anybody's words, a chat line's above all.</remarks>
    public static ServerLog Parse(IEnumerable<string> lines)
    {
        Dictionary<int, Logged> players = [];
        List<(int, int)> kills = [];

        foreach (Match line in lines.Where(static line => line.Length <= MostLine).Select(static line => Line().Match(line)).Where(static line => line.Success))
        {
            int who = Take("user", "name", "steam");

            if (line.Groups["victim"].Success)
            {
                kills.Add((who, Take("victim", "victimname", "victimsteam")));
            }

            int Take(string user, string name, string steam)
            {
                int id = int.Parse(line.Groups[user].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

                // The server's own console has 0.
                if (id > 0)
                {
                    players[id] = new Logged(line.Groups[name].Value, line.Groups[steam].Value);
                }

                return id;
            }
        }

        return new ServerLog(players, kills);
    }

    /// <summary>What a mended demo's recordings tell of their players.</summary>
    /// <param name="commands">The mended demo's commands.</param>
    /// <param name="protocol">Its network protocol.</param>
    /// <returns>One for the first and one for each that goes on behind a join.</returns>
    public static IReadOnlyList<Recording> RecordingsOf(IEnumerable<DemoCommand> commands, ushort protocol)
    {
        List<Recording> recordings = [new([], [])];
        HashSet<int> told = [];
        NetDecodeState state = new() { NetworkProtocol = protocol };
        bool playing = false;

        foreach (DemoCommand command in commands)
        {
            if (command.Type == DemoCommandType.StringTables && playing)
            {
                recordings.Add(new([], []));
                told.Clear();
            }

            playing |= command.Type == DemoCommandType.Packet;

            if (command.Type is not (DemoCommandType.Packet or DemoCommandType.Signon))
            {
                continue;
            }

            foreach (GameEventMessage said in NetMessageReader.Read(command.Payload.Span, state).Messages.OfType<GameEventMessage>())
            {
                // One who connects takes his slot from then on; of the dead the first in a slot was there before.
                if (said.Name is "player_connect" or "player_connect_client" && Number(said, "index") is { } slot)
                {
                    told.Add(slot);
                }
                else if (said.Name == "player_death" && Number(said, "userid") is { } user)
                {
                    if (Number(said, "victim_entindex") is { } entity and > 0 and <= LastPlayer && told.Add(entity - 1))
                    {
                        recordings[^1].There[entity - 1] = user;
                    }

                    if (Number(said, "attacker") is { } killer and > 0 && killer != user)
                    {
                        recordings[^1].Kills.Add((killer, user));
                    }
                }
            }
        }

        return recordings;
    }

    /// <summary>A player list with those who were there in it.</summary>
    /// <param name="block">The list as a block of its own, with SourceTV alone; its slots are kept.</param>
    /// <param name="recording">The recording it is for.</param>
    /// <param name="log">The server's log.</param>
    /// <returns>The new block.</returns>
    public static byte[] With(byte[] block, Recording recording, ServerLog log)
    {
        DemoStringTable? list = DemoStringTables.Read(block).FirstOrDefault(static table => table.Name == RosterBuilder.TableName);
        List<StringTableEntry> entries = [.. list?.Entries ?? []];
        IReadOnlyDictionary<int, Logged> logged = log.Of(recording);

        foreach ((int slot, int user) in recording.There.OrderBy(static player => player.Key))
        {
            while (entries.Count <= slot)
            {
                entries.Add(new StringTableEntry(entries.Count, entries.Count.ToString(CultureInfo.InvariantCulture), []));
            }

            // SourceTV is in a slot of its own.
            if (entries[slot].UserData.Count == 0)
            {
                string number = (slot + 1).ToString(CultureInfo.InvariantCulture);
                entries[slot] = new StringTableEntry(
                    slot, slot.ToString(CultureInfo.InvariantCulture), Record(user, logged.TryGetValue(user, out Logged known) ? known : new Logged("Unknown " + number, string.Empty)));
            }
        }

        return DemoStringTables.Alone(new DemoStringTable(RosterBuilder.TableName, entries));
    }

    /// <summary>His `player_info_t`.</summary>
    private static byte[] Record(int user, Logged player)
    {
        byte[] record = new byte[PlayerInfo.RecordBytes];
        Put(player.Name, NameBytes - 1, record);
        BinaryPrimitives.WriteInt32LittleEndian(record.AsSpan(UserIdAt), user);
        Put(player.SteamId, GuidBytes - 1, record.AsSpan(GuidAt));
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(FriendsIdAt), AccountOf(player.SteamId));
        record[FakePlayerAt] = player.SteamId == Bot ? (byte)1 : (byte)0;
        return record;

        // A name that is too long ends before the character that does not fit.
        static void Put(string text, int most, Span<byte> into) => Encoding.UTF8.GetEncoder().Convert(text, into[..most], flush: false, out _, out _, out _);
    }

    /// <summary>The account of a Steam ID in either way of writing; 0 for none, as a bot's.</summary>
    private static uint AccountOf(string steamId)
    {
        Match id = Account().Match(steamId);

        if (!id.Success || !uint.TryParse(id.Groups["account"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out uint account))
        {
            return 0;
        }

        // `STEAM_0:odd:half`.
        return id.Groups["odd"] is { Success: true } odd ? unchecked((account * 2) + (uint)(odd.ValueSpan[0] - '0')) : account;
    }

    private static int? Number(GameEventMessage said, string key) => said.Values.TryGetValue(key, out object? value)
        ? value switch
        {
            int number => number,
            short number => number,
            byte number => number,
            _ => null,
        }
        : null;

    // A name can have anything in it but the quote that ends it, so no two parts of this can share a stretch of a line for long.
    [GeneratedRegex("""
        ^[^"]*"(?<name>[^"]*)<(?<user>[0-9]{1,9})><(?<steam>[^<>"]*)><[^<>"]*>"( killed "(?<victimname>[^"]*)<(?<victim>[0-9]{1,9})><(?<victimsteam>[^<>"]*)><[^<>"]*>")?
        """, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10_000)]
    private static partial Regex Line();

    [GeneratedRegex("""^(STEAM_\d:(?<odd>[01]):(?<account>\d{1,10})|\[U:1:(?<account>\d{1,10})\])$""", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Account();
}
