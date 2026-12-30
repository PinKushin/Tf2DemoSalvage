using System;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A demo two servers wrote into (B1294): the first's bytes up to 65,536, the second's from there.</summary>
/// <remarks>
/// **Both are written whole first, so what the file should have said is known.** The second's load data has a few bytes more or fewer before the seam, as the
/// i46 LAN's files have: 1 fewer twice, 2 and 462 more.
/// </remarks>
public static class TwoWriterDemo
{
    /// <summary>What a server writes at a time.</summary>
    public const int Seam = 1 << 16;

    /// <summary>The name the second server gives itself, in the tables behind the seam and in its messages.</summary>
    public const string Second = "second server";

    /// <summary>The damaged file.</summary>
    /// <param name="longer">How many bytes more the second's load data has before the seam; below zero, how many fewer.</param>
    /// <returns>Its bytes.</returns>
    /// <remarks>The two servers' names are of one length, or their tables' sizes would differ by it as well.</remarks>
    public static byte[] Bytes(int longer) =>
        [.. Recording("former server", Math.Max(0, -longer), "Alice")[..Seam], .. Recording(Second, Math.Max(0, longer), "Bob")[Seam..]];

    /// <summary>One server's recording: its scene list crosses the seam, and one name before it is so many bytes longer.</summary>
    /// <param name="server">The server's name.</param>
    /// <param name="longer">How many bytes longer.</param>
    /// <param name="player">Whom its player list has.</param>
    /// <param name="scenes">How many names its scene list has, some 27 bytes each.</param>
    /// <returns>Its bytes.</returns>
    public static byte[] Recording(string server, int longer, string player, int scenes = 4000)
    {
        ArgumentNullException.ThrowIfNull(player);

        // `player_info_t`: a name at 0, and `ishltv` at 109.
        byte[] person = [.. System.Text.Encoding.ASCII.GetBytes(player.PadRight(PlayerInfo.RecordBytes, '\0'))];
        byte[] television = [.. System.Text.Encoding.ASCII.GetBytes("SourceTV".PadRight(PlayerInfo.RecordBytes, '\0'))];
        television[109] = 1;

        return SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.SignonFull() with { Type = DemoCommandType.Signon },
            SyntheticDemo.StringTables(
                0,
                ("downloadables", [("a" + new string('x', 500 + longer), null)]),
                (RosterBuilder.TableName, [("0", person), ("1", television)]),
                ("Scenes", [.. Enumerable.Range(0, scenes).Select(static scene => (SceneName(scene), (byte[]?)null))]),
                ("ServerMapCycle", [(server, null)])),
            Print(server, 0) with { Type = DemoCommandType.Signon },
            new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
            Print(server, 1),
            Print(server, 2));
    }

    /// <summary>A recording of so many packets, all of one size, each saying whose it is and which.</summary>
    /// <param name="server">The server's name.</param>
    /// <param name="player">Whom its player list has; null for a recording without the list.</param>
    /// <param name="packets">How many.</param>
    /// <param name="first">The first one's tick; four lie between two.</param>
    /// <returns>Its bytes: some 230 to a packet.</returns>
    /// <param name="also">What a packet says besides, from its number; null for nothing.</param>
    public static byte[] Match(string server, string? player, int packets, int first, Func<int, INetMessage[]>? also = null)
    {
        byte[] person = [.. System.Text.Encoding.ASCII.GetBytes((player ?? string.Empty).PadRight(PlayerInfo.RecordBytes, '\0'))];
        byte[] television = [.. System.Text.Encoding.ASCII.GetBytes("SourceTV".PadRight(PlayerInfo.RecordBytes, '\0'))];
        television[109] = 1;

        byte[] recording = SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            [
                SyntheticDemo.SignonFull() with { Type = DemoCommandType.Signon },
                player is null
                    ? SyntheticDemo.StringTables(0, ("downloadables", [("a", null)]))
                    : SyntheticDemo.StringTables(0, ("downloadables", [("a", null)]), (RosterBuilder.TableName, [("0", television), ("1", person)])),
                Print(server, 0) with { Type = DemoCommandType.Signon },
                new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
                .. Enumerable.Range(0, packets).Select(packet => SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol, first + (packet * 4), [new PrintMessage(Said(server, packet)), .. also?.Invoke(packet) ?? []])),
            ]);

        // `dem_stop` has the tick the recording ended at, in three bytes.
        BitConverter.GetBytes(first + (packets * 4)).AsSpan(0, 3).CopyTo(recording.AsSpan(recording.Length - 3));
        return recording;
    }

    /// <summary>What the server says once of its events: a death and one who connects, with what a player is told by in each (modevents.res).</summary>
    public static GameEventListMessage Events { get; } = new(
    [
        new GameEventDefinition(1, "player_death", 
            [new GameEventField("userid", GameEventValueType.Short), new GameEventField("victim_entindex", GameEventValueType.Long), new GameEventField("attacker", GameEventValueType.Short)]),
        new GameEventDefinition(2, "player_connect", [new GameEventField("name", GameEventValueType.String), new GameEventField("index", GameEventValueType.Byte), new GameEventField("userid", GameEventValueType.Short)]),
    ]);

    /// <summary>A death.</summary>
    /// <param name="user">The dead man's user ID.</param>
    /// <param name="entity">His entity.</param>
    /// <param name="killer">His killer's user ID; 0 for the world.</param>
    /// <returns>The message.</returns>
    public static INetMessage Death(int user, int entity, int killer = 0) => new GameEventMessage(
        1, "player_death", new System.Collections.Generic.Dictionary<string, object?> { ["userid"] = (short)user, ["victim_entindex"] = entity, ["attacker"] = (short)killer });

    /// <summary>One who connects.</summary>
    /// <param name="name">His name.</param>
    /// <param name="slot">His slot.</param>
    /// <param name="user">His user ID.</param>
    /// <returns>The message.</returns>
    public static INetMessage Connect(string name, int slot, int user) =>
        new GameEventMessage(2, "player_connect", new System.Collections.Generic.Dictionary<string, object?> { ["name"] = name, ["index"] = (byte)slot, ["userid"] = (short)user });

    /// <summary>What a packet of <see cref="Match"/> says.</summary>
    /// <param name="server">The server's name.</param>
    /// <param name="packet">Which.</param>
    /// <returns>It.</returns>
    public static string Said(string server, int packet) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{server} {packet:00000}").PadRight(130, '.');

    /// <summary>A name of the scene list.</summary>
    /// <param name="scene">Which.</param>
    /// <returns>It.</returns>
    public static string SceneName(int scene) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"scenes/player/low/{scene:0000}.vcd");

    private static DemoCommand Print(string server, int tick) => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, new PrintMessage(server));
}
