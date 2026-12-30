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
/// **The demo tells who stands where**: `player_death` has its victim's user ID beside his entity, and everybody dies. **It does not tell his name**, but
/// a server's log does, in each of its lines: `"name&lt;user ID&gt;&lt;Steam ID&gt;&lt;team&gt;"`. The log is the user's to give, a file beside the demo of the demo's name ending in `.log`;
/// without it such a player is `Unknown` and his slot's number, so that two of them can be told apart.
///
/// Whoever connects in the recording is named by the demo itself, and is left to it.
/// </remarks>
internal static partial class DemoRosters
{
    /// <summary>What a log is not longer than: a day's is some tens of megabytes.</summary>
    private const long MostLog = 1 << 28;

    /// <summary>`player_info_t`'s fields as <see cref="PlayerInfo.RecordFields"/> has them.</summary>
    private const int NameBytes = 32, UserIdAt = 32, GuidAt = 36, GuidBytes = 33, FriendsIdAt = 72;

    /// <summary>A player as a server's log names him.</summary>
    /// <param name="Name">His name, the last he had.</param>
    /// <param name="SteamId">His Steam ID as the log writes it.</param>
    internal readonly record struct Logged(string Name, string SteamId);

    /// <summary>The players of the log that lies beside a demo.</summary>
    /// <param name="path">The demo's path.</param>
    /// <returns>Each by his user ID; empty where there is no such log.</returns>
    public static IReadOnlyDictionary<int, Logged> LoggedBeside(string path)
    {
        FileInfo log = new(LogOf(path));
        return log.Exists && log.Length <= MostLog ? PlayersOf(File.ReadLines(log.FullName)) : new Dictionary<int, Logged>();
    }

    /// <summary>Where a demo's log lies.</summary>
    /// <param name="path">The demo's path.</param>
    /// <returns>The path of it, whether there is one or not.</returns>
    public static string LogOf(string path) => Path.ChangeExtension(path, ".log");

    /// <summary>The players a server's log names.</summary>
    /// <param name="lines">Its lines.</param>
    /// <returns>Each by his user ID.</returns>
    public static IReadOnlyDictionary<int, Logged> PlayersOf(IEnumerable<string> lines)
    {
        Dictionary<int, Logged> players = [];

        foreach (Match named in lines.SelectMany(static line => Named().Matches(line)))
        {
            if (int.TryParse(named.Groups["user"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int user))
            {
                players[user] = new Logged(named.Groups["name"].Value, named.Groups["steam"].Value);
            }
        }

        return players;
    }

    /// <summary>Who was there as each of a mended demo's recordings began: by slot, his user ID.</summary>
    /// <param name="commands">The mended demo's commands.</param>
    /// <param name="protocol">Its network protocol.</param>
    /// <returns>One for the first and one for each that goes on behind a join.</returns>
    public static IReadOnlyList<IReadOnlyDictionary<int, int>> There(IEnumerable<DemoCommand> commands, ushort protocol)
    {
        List<Dictionary<int, int>> recordings = [[]];
        HashSet<int> told = [];
        NetDecodeState state = new() { NetworkProtocol = protocol };
        bool playing = false;

        foreach (DemoCommand command in commands)
        {
            if (command.Type == DemoCommandType.StringTables && playing)
            {
                recordings.Add([]);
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
                switch (said.Name)
                {
                    case "player_connect" when Number(said, "index") is { } slot:
                        told.Add(slot);
                        break;

                    case "player_death" when Number(said, "victim_entindex") is { } entity and > 0 && Number(said, "userid") is { } user && told.Add(entity - 1):
                        recordings[^1][entity - 1] = user;
                        break;

                    default:
                        break;
                }
            }
        }

        return recordings;
    }

    /// <summary>A player list with those who were there in it.</summary>
    /// <param name="block">The list as a block of its own, with SourceTV alone; its slots are kept.</param>
    /// <param name="there">Who was there, by slot his user ID.</param>
    /// <param name="logged">The log's players.</param>
    /// <returns>The new block.</returns>
    public static byte[] With(byte[] block, IReadOnlyDictionary<int, int> there, IReadOnlyDictionary<int, Logged> logged)
    {
        DemoStringTable? list = DemoStringTables.Read(block).FirstOrDefault(static table => table.Name == RosterBuilder.TableName);
        List<StringTableEntry> entries = [.. list?.Entries ?? []];

        foreach ((int slot, int user) in there.OrderBy(static player => player.Key))
        {
            while (entries.Count <= slot)
            {
                entries.Add(new StringTableEntry(entries.Count, entries.Count.ToString(CultureInfo.InvariantCulture), []));
            }

            // SourceTV is in a slot of its own.
            if (entries[slot].UserData.Count == 0)
            {
                entries[slot] = new StringTableEntry(
                    slot, slot.ToString(CultureInfo.InvariantCulture),
                    Record(user, logged.TryGetValue(user, out Logged known) ? known : new Logged($"Unknown {(slot + 1).ToString(CultureInfo.InvariantCulture)}", string.Empty)));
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

    private static int? Number(GameEventMessage said, string key) =>
        said.Values.TryGetValue(key, out object? value) && value is IConvertible number ? number.ToInt32(CultureInfo.InvariantCulture) : null;

    [GeneratedRegex("""
        "(?<name>[^"]*?)<(?<user>\d{1,9})><(?<steam>STEAM_[0-9:]+|\[U:1:\d+\]|BOT)><[^<>"]*>"
        """, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Named();

    [GeneratedRegex("""^(STEAM_\d:(?<odd>[01]):(?<account>\d{1,10})|\[U:1:(?<account>\d{1,10})\])$""", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Account();
}
