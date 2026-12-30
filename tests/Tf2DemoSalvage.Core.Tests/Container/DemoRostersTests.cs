using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

using static Tf2DemoSalvage.Core.Tests.TwoWriterDemo;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>The players of a mended demo who were there before it recorded them (B1298, D309): found by their deaths, named by a server's log beside the demo.</summary>
public sealed class DemoRostersTests
{
    /// <summary>
    /// A server's log has each player as `"name&lt;user ID&gt;&lt;Steam ID&gt;&lt;team&gt;"`, two in a line where one kills another; the last name he had is his. The console and a chat
    /// line that imitates one are nobody.
    /// </summary>
    [Test]
    public void PlayersOf_AServersLog_HasEachByHisUserId()
    {
        IReadOnlyDictionary<int, DemoRosters.Logged> players = DemoRosters.PlayersOf(
        [
            """L 08/25/2012 - 20:18:10: "Old name<71><STEAM_0:1:1234><Red>" joined team "Red" """,
            """L 08/25/2012 - 20:19:10: "qn. <3 Greg<78><[U:1:99]><Blue>" killed "New name<71><STEAM_0:1:1234><Red>" with "scattergun" (attacker_position "1 2 3") """,
            """L 08/25/2012 - 20:19:11: "Console<0><Console><Console>" say "a<5><b>" """,
            """L 08/25/2012 - 20:19:12: "Bot01<80><BOT><Red>" changed role to "scout" """,
        ]);

        players.OrderBy(static player => player.Key).Select(static player => (player.Key, player.Value.Name, player.Value.SteamId)).ShouldBe(
            [(71, "New name", "STEAM_0:1:1234"), (78, "qn. <3 Greg", "[U:1:99]"), (80, "Bot01", "BOT")]);
    }

    /// <summary>
    /// Behind a join: who dies was there before and is told by his user ID, in his slot; one who connected first is left to the demo, and so is the first recording. With a
    /// log he has its name and account, without one a number.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void OpenRead_TwoRecordingsRunTogether_NamesWhoDiesInTheSecond(bool log)
    {
        const string Other = "another server";
        byte[] first = Match("former server", "Alice", packets: 700, first: 4, static packet => packet == 9 ? [Events, Death(3, 2)] : []);
        byte[] second = Match(Other, "Bob", packets: 500, first: 5000, static packet => packet switch
        {
            400 => [Events, Connect("Carol", 4, 90)],
            410 => [Events, Death(90, 5)],
            420 => [Events, Death(71, 3)],
            430 => [Events, Death(78, 8)],
            440 => [Events, Death(99, 3)],
            _ => [],
        });
        string folder = Directory.CreateTempSubdirectory("roster").FullName;

        try
        {
            string path = Path.Combine(folder, "match.dem");
            File.WriteAllBytes(path, [.. first[..Seam], .. second[Seam..]]);
            _ = DemoFile.ReadAllBytes(path, out DemoMend? before);
            before.ShouldNotBeNull().Unknown.ShouldBe(2, "the control, and the first look, which is kept");

            if (log)
            {
                File.WriteAllText(Path.Combine(folder, "match.log"), """L 08/25/2012 - 20:18:10: "Greg<71><STEAM_0:1:1234><Red>" joined team "Red" """);
            }

            byte[] read = DemoFile.ReadAllBytes(path, out DemoMend? mend);
            (mend.ShouldNotBeNull().Unknown, mend.FromLog).ShouldBe(log ? (1, 1) : (2, 0));
            List<DemoCommand> commands = [.. DemoCommandReader.Read(read.AsMemory(DemoHeader.SizeBytes))];

            Dictionary<int, PlayerInfo> players = [];
            RosterBuilder.Replace(
                DemoStringTables.Read(commands.Last(static command => command.Type == DemoCommandType.StringTables).Payload.Span).Single().Entries, players);
            players.Values.OrderBy(static player => player.EntityIndex).Select(static player => (player.EntityIndex, player.Name, player.UserId, player.SteamId, player.FriendsId)).ShouldBe(
            [
                (1, "SourceTV", 0, string.Empty, 0u),
                log ? (3, "Greg", 71, "STEAM_0:1:1234", 2469u) : (3, "Unknown 3", 71, string.Empty, 0u),
                (8, "Unknown 8", 78, string.Empty, 0u),
            ]);

            // The ticks behind the longer list stand where they belong.
            List<int> ticks = [.. commands.Where(static command => command.Type == DemoCommandType.Packet).Select(static command => command.Tick)];
            ticks.ShouldBe(Enumerable.Range(1, ticks.Count).Select(static packet => packet * 4));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Where the load data was mended the first recording's list is the other server's: whoever dies is in one of his own behind the tables, and the header counts it.</summary>
    [Test]
    public void Named_AfterMendedLoadData_ListsWhoDies()
    {
        byte[] damaged = Bytes(2);
        using MemoryStream file = new(damaged);
        DemoMend mend = DemoMend.Find(file).ShouldNotBeNull();
        List<DemoCommand> without = Read(mend, damaged, out int signon);

        // The two packets of that demo say nothing of anybody, so a death is put into its commands here.
        using MemoryStream told = new(SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, Events, Death(71, 3))));
        DemoMend named = mend.Named(told, new Dictionary<int, DemoRosters.Logged>());
        List<DemoCommand> with = Read(named, damaged, out int longer);

        with.Count.ShouldBe(without.Count + 1);
        int added = with.FindIndex(static command => command.Type == DemoCommandType.StringTables) + 1;
        with[added].Type.ShouldBe(DemoCommandType.StringTables);
        longer.ShouldBe(signon + 5 + 4 + with[added].Payload.Length);
        Dictionary<int, PlayerInfo> players = [];
        RosterBuilder.Replace(DemoStringTables.Read(with[added].Payload.Span).Single().Entries, players);
        players.Values.Select(static player => player.Name).Order(StringComparer.Ordinal).ShouldBe(["SourceTV", "Unknown 3"]);

        static List<DemoCommand> Read(DemoMend mend, byte[] damaged, out int signon)
        {
            using Stream stream = mend.Over(new MemoryStream(damaged));
            byte[] whole = new byte[stream.Length];
            stream.ReadExactly(whole);
            signon = BitConverter.ToInt32(whole, 1068);
            return [.. DemoCommandReader.Read(whole.AsMemory(DemoHeader.SizeBytes))];
        }
    }
}
