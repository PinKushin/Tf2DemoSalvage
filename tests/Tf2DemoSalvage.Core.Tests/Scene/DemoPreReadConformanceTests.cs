using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **The quick pre-read** (D283 group G step 3a): one in-order parse at open that keeps only what `DemoPlayer` reads
/// before a host has run, the owner's Q2 answer to *"valve does not keep jack shit from the demo in memory"*. Each list
/// is the one a client's demo player builds as it reads: `CDemoPlayer::ReadPacket` (engine.dll x64 PE stamp
/// <c>0x6AC41507</c>, <c>0x1800741e0</c>) reads every command through the first full <c>PacketEntities</c> on playback's
/// first frame (<c>0x18006ac80</c> moves signon state 5 to 6) and a later packet at its own tick; `ProcessServerInfo`
/// (<c>0x1801f9720</c>) sets the tick interval, `cl.m_nMaxClients` and `IsHLTV`; `ProcessSetConVar` sets each value as it is
/// read.
/// </summary>
public sealed class DemoPreReadConformanceTests
{
    /// <summary>The full packet at demo 6 is read on frame 0, a later packet at 6 at 6, the one at 7 at 7.</summary>
    [Test]
    public void Read_AFullFirstPacketThenAPacketAtItsTick_StampsTheFirstZeroAndTheRestTheirTicks()
    {
        DemoPreRead read = DemoPreRead.Read(Demo(
            Full(SyntheticViews.Packet(6, (6f, 0f, 0f))),
            SyntheticViews.Packet(6, (60f, 0f, 0f)),
            SyntheticViews.Packet(7, (7f, 0f, 0f))));

        PacketTicks(read).ShouldBe([0, 6, 7]);
        read.ViewCommands.Where(static command => command.IsPacket).Select(static command => command.View.Origin.X).ShouldBe([6f, 60f, 7f]);
    }

    /// <summary>Each player's spray joins the arrivals under `userinfo`, by his entity index; one with none does not (B964).</summary>
    [Test]
    public void Read_AUserInfoTable_GivesEachPlayersSpray()
    {
        byte[] sprayed = new byte[PlayerInfo.RecordBytes];
        new byte[] { 0xF9, 0x24, 0xC8, 0x22 }.CopyTo(sprayed, 112);

        DemoPreRead read = DemoPreRead.Read(Demo(
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", new byte[PlayerInfo.RecordBytes]), ("1", sprayed)]))));

        PrecacheArrival spray = read.Precached.ShouldHaveSingleItem();
        (spray.Table, spray.Index, spray.Name).ShouldBe((RosterBuilder.TableName, 2, "f924c822"));

        // One who joins later comes in an update, which names no table.
        byte[] joined = new byte[PlayerInfo.RecordBytes];
        joined[112] = 0xAB;
        DemoPreRead.Read(Demo(
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", new byte[PlayerInfo.RecordBytes])])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 5, SyntheticDemo.UpdateTable(0, [("0", joined)]))))
            .Precached.ShouldHaveSingleItem().Name.ShouldBe("ab000000");
    }

    /// <summary>`IsPlayingDemoALocallyRecordedDemo` (`engine.dll` `0x180072900`): the header's server begins with "localhost", as a listen server's does (B861).</summary>
    [TestCase("localhost:27025", true)]
    [TestCase("169.254.1.2:27015", false)]
    public void LocallyRecorded_ByTheHeadersServer_IsAListenServersAlone(string server, bool local)
    {
        byte[] file = Demo(Full(SyntheticViews.Packet(6, (6f, 0f, 0f)))).ToArray();
        System.Array.Clear(file, 16, 260);
        System.Text.Encoding.ASCII.GetBytes(server).CopyTo(file, 16);

        DemoPreRead.Read(file).LocallyRecorded.ShouldBe(local);
    }

    /// <summary>A signon's block tick is the server's when recording began, not where playback starts.</summary>
    [Test]
    public void FirstTick_ASignonStampedWithTheServersTick_IsTheFirstPacketsReadTick()
    {
        DemoPreRead read = DemoPreRead.Read(Demo(
            SyntheticViews.Packet(70_718, (0f, 0f, 0f)) with { Type = DemoCommandType.Signon },
            Full(SyntheticViews.Packet(6, (6f, 0f, 0f))),
            SyntheticViews.Packet(7, (7f, 0f, 0f))));

        read.ViewCommands.First(static command => command.Type == DemoCommandType.Signon).Tick.ShouldBe(70_718, "the control: the signon keeps its block tick");
        read.FirstTick.ShouldBe(0);
    }

    /// <summary>A packet with no entities (5) and a delta (6) leave signon state 5, so they and the full one (8) read on frame 0.</summary>
    [Test]
    public void Read_AFirstPacketThatIsNotFull_StampsZeroThroughTheFirstFullPacket()
    {
        DemoPreRead read = DemoPreRead.Read(Demo(
            SyntheticViews.Packet(5, (5f, 0f, 0f)),
            With(SyntheticViews.Packet(6, (6f, 0f, 0f)), new PacketEntitiesMessage(64, true, 5, false, 0, 0, false, default)),
            Full(SyntheticViews.Packet(8, (8f, 0f, 0f))),
            SyntheticViews.Packet(9, (9f, 0f, 0f))));

        PacketTicks(read).ShouldBe([0, 0, 0, 9]);
    }

    /// <summary>
    /// Every packet and signon is kept, with each packet's LAST <c>net_Tick</c> (the server tick `demo_retimeview` places
    /// the view on, D238); `dem_synctick` and `dem_stop` are kept where they sit, as `ParseAheadForInterval` reads them, a
    /// sync tick before the first full update on frame 0 like the packets around it, and a signon at its block tick.
    /// </summary>
    [Test]
    public void Read_APacketWithTwoNetTicksBetweenSyncAndStop_KeepsEveryCommandInOrderWithItsLastServerTick()
    {
        DemoCommand twoTicks = SyntheticViews.Packet(10, (1f, 2f, 3f)) with
        {
            Payload = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 10, new NetTickMessage(5000, 0, 0), new NetTickMessage(5010, 0, 0)).Payload,
        };

        DemoPreRead read = DemoPreRead.Read(Demo(
            SyntheticViews.Signon(3_000),
            SyntheticViews.SyncTick(5),
            Full(SyntheticViews.Packet(6, default)),
            twoTicks,
            SyntheticViews.Stop(11)));

        read.ViewCommands.Select(static command => (command.Type, command.Tick, command.ServerTick)).ShouldBe(
        [
            (DemoCommandType.Signon, 3_000, null),
            (DemoCommandType.SyncTick, 0, null),
            (DemoCommandType.Packet, 0, null),
            (DemoCommandType.Packet, 10, 5010),
            (DemoCommandType.Stop, 11, null),
        ]);
    }

    /// <summary>
    /// `ProcessServerInfo` refuses an interval outside its range and keeps the one it had, while the rest of the message
    /// still sets `cl.m_nMaxClients` (`DemoHost.AcceptsTickInterval`).
    /// </summary>
    [Test]
    public void Read_ALaterServerInfoWithAnIntervalOutOfRange_KeepsTheIntervalAndTakesTheMaxClients()
    {
        ServerInfoMessage refused = SyntheticViews.ServerInfo(9, sourceTv: false) with { IntervalPerTick = 0.5f };

        DemoPreRead read = DemoPreRead.Read(SyntheticViews.Demo(7, [SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 10, refused)]));

        (read.IntervalPerTick, read.MaxClients).ShouldBe((SyntheticViews.Interval, 9));
    }

    /// <summary>`ProcessServerInfo`'s three: the interval, `cl.m_nMaxClients` and `IsHLTV`.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Read_AServerInfo_KeepsTheIntervalTheMaxClientsAndWhetherItIsSourceTv(bool sourceTv)
    {
        DemoPreRead read = DemoPreRead.Read(SyntheticViews.Demo(7, [SyntheticViews.Packet(10, (1f, 2f, 3f))], sourceTv));

        (read.IntervalPerTick, read.MaxClients, read.IsSourceTv).ShouldBe((SyntheticViews.Interval, 7, sourceTv));
    }

    /// <summary>With no `svc_ServerInfo` nothing is set: interval 0, which `DemoPlayer` replaces with TF2's own.</summary>
    [Test]
    public void Read_NoServerInfo_LeavesTheIntervalAndMaxClientsAtZero()
    {
        DemoPreRead read = DemoPreRead.Read(Demo(Full(SyntheticViews.Packet(6, (6f, 0f, 0f)))));

        (read.IntervalPerTick, read.MaxClients, read.IsSourceTv).ShouldBe((0f, 0, false));
    }

    /// <summary>
    /// A set read on frame 0 holds from 0; a set in a packet after the first full update from that packet's tick; a later
    /// signon from just past the last packet read (`EntityStateTable.ReadAt`), each holding every value set before it; and
    /// a packet repeating tick 9 after that signon takes the signon's 10, so the history never runs backwards.
    /// </summary>
    [Test]
    public void Read_ConVarsSetBeforeTheFullUpdateInALaterPacketAndInALateSignon_StampsEachWhereItIsRead()
    {
        DemoPreRead read = DemoPreRead.Read(Demo(
            With(SyntheticViews.Packet(6, default), Set("sv_maxspeed", "400")),
            Full(SyntheticViews.Packet(6, default)),
            With(SyntheticViews.Packet(9, default), Set("sv_gravity", "600")),
            new DemoCommand(DemoCommandType.Signon, 70_000, Set(9, "sv_maxspeed", "520"), new byte[RecordedView.SizeBytes + 8]),
            With(SyntheticViews.Packet(9, default), Set("sv_gravity", "700"))));

        read.ConVarChanges.Select(static change => (change.Tick, change.ConVars.Value("sv_maxspeed"), change.ConVars.Value("sv_gravity"))).ShouldBe(
        [
            (0, "400", "800"),
            (9, "400", "600"),
            (10, "520", "600"),
            (10, "520", "700"),
        ]);
        read.ViewCommands.Single(static command => command.Type == DemoCommandType.Signon).Tick.ShouldBe(70_000, "a signon's own record keeps its block tick");
    }

    /// <summary>
    /// A packet whose messages cannot be read costs only itself (D224): `NetMessageReader` reports a stop rather than
    /// throwing, and the demo player reads on, so the packet and every one after it are still the player's commands.
    /// </summary>
    [Test]
    public void Read_APacketThatCannotBeRead_KeepsItAndEveryCommandAfterIt()
    {
        DemoCommand broken = SyntheticViews.Packet(8, (8f, 0f, 0f)) with { Payload = new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff } };

        DemoPreRead read = DemoPreRead.Read(Demo(
            Full(SyntheticViews.Packet(6, (6f, 0f, 0f))),
            SyntheticViews.Packet(7, (7f, 0f, 0f)),
            broken,
            SyntheticViews.Packet(9, (9f, 0f, 0f))));

        PacketTicks(read).ShouldBe([0, 7, 8, 9]);
    }

    /// <summary>
    /// A demo player built from the pre-read alone, before any host, plays as the engine does: on a single-player
    /// 33-tick server (0.03 s, not the 0.015 a missing interval falls back to) whose `sv_client_min_interp_ratio` rises to 4
    /// at tick 110, the view at 120.5 rolls back 1 + (int)(0.2 / 0.03 + 0.5) = 8 ticks, to 112.5, where the line is at 450
    /// (`CDemoPlayer::InterpolateViewpoint`, B849). That needs every value the pre-read holds: the view commands,
    /// `cl.m_nMaxClients`, the interval, and the convar history's schedule.
    /// </summary>
    [Test]
    public void DemoPlayer_BuiltFromThePreReadOnASinglePlayerServerAfterTheBoundsRose_RollsBackByTheAmountThen()
    {
        List<DemoCommand> commands = [.. SyntheticViews.Run(100, 130, tick => SyntheticViews.Packet(tick, (tick * 4f, 0f, 0f), (0f, 10f, 0f)))];
        commands.Insert(
            commands.FindIndex(command => command.Tick >= 110),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 110, Set("sv_client_min_interp_ratio", "4")));
        commands.Insert(0, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticViews.ServerInfo(1, sourceTv: false) with { IntervalPerTick = 0.03f }));
        DemoPreRead read = DemoPreRead.Read(SyntheticViews.Demo(1, commands));
        DemoPlayer player = new(read, read.Interpolation(new ClientInterp()))
        {
            ConVars = () => DemoViewConVars.Defaults with { RetimeView = false },
        };

        read.IntervalPerTick.ShouldBe(0.03f);
        player.InterpolateViewpoint(120.5).ShouldNotBeNull().Origin.X.ShouldBe(450f, 1e-3f);
    }

    /// <summary>
    /// **Every table with a callback is the pre-read's, not only the model tables** (D283 group G 3c): the level load's
    /// particle systems and decal materials are the <c>ParticleEffectNames</c> and <c>decalprecache</c> callbacks'
    /// (<c>OnParticleSystemStringTableChanged</c>, cdll_client_int.cpp:1854-1859; <c>SetDecal</c> <c>0x1800a3bf0</c>), and
    /// <c>SetSound</c>'s guard skips index 0. The control: <c>EffectDispatch</c> has no callback and arrives as nothing.
    /// </summary>
    [Test]
    public void Read_EveryPrecacheTable_ArrivesAndATableWithNoCallbackDoesNot()
    {
        DemoPreRead read = DemoPreRead.Read(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                SyntheticDemo.StringTable("ParticleEffectNames", [("healthgained_red", [])]),
                SyntheticDemo.StringTable("decalprecache", [("decals/scorch1", [])]),
                SyntheticDemo.StringTable("soundprecache", [("", []), ("weapons/a.wav", [])]),
                SyntheticDemo.StringTable("EffectDispatch", [("ParticleEffect", [])]))));

        read.Precached.Select(static arrival => (arrival.Table, arrival.Name)).ShouldBe(
            [("ParticleEffectNames", "healthgained_red"), ("decalprecache", "decals/scorch1"), ("soundprecache", "weapons/a.wav")]);
    }

    private static int[] PacketTicks(DemoPreRead read) =>
        [.. read.ViewCommands.Where(static command => command.Type == DemoCommandType.Packet).Select(static command => command.Tick)];

    private static DemoCommand Full(DemoCommand packet) => packet with { Payload = SyntheticDemo.SignonFull().Payload };

    private static DemoCommand With(DemoCommand packet, INetMessage message) =>
        packet with { Payload = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, packet.Tick, message).Payload };

    private static SetConVarMessage Set(string name, string value) => new([new KeyValuePair<string, string>(name, value)]);

    private static System.ReadOnlyMemory<byte> Set(int tick, string name, string value) =>
        SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, Set(name, value)).Payload;

    private static byte[] Demo(params DemoCommand[] packets) =>
        SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            [SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])), .. packets]);
}
