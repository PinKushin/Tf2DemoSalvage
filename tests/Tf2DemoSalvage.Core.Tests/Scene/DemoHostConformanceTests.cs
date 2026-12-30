using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The host frame (finding 118): each whole tick advances the client tick and reads the packets the playback tick has
/// reached (`_Host_RunFrame`, `0x1801a5eb0`; `CL_ReadPackets`, `0x18008e4f0`); a frame with no whole tick reads nothing
/// outside a timedemo or a skip (`0x180073d40`, `0x180073d90`); `net_Tick` slams the client tick only past the drift
/// limit (`0x180165fa0`); and the render interpolates once at the client tick plus the remainder (`0x1800a4320`).
/// </summary>
public sealed class DemoHostConformanceTests
{
    private const int Prop = SyntheticProp.PropEntityIndex;

    /// <summary>
    /// `cl_interp 0`, `cl_interp_ratio 1`, `cl_updaterate 66`: one update, 1/66 s, which `GetInterpolationAmount` rounds to
    /// one tick and adds one (`c_baseentity.cpp:5938`), so two ticks behind.
    /// </summary>
    private static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    /// <summary>
    /// A checkpoint shares the schema's graph, the decoder's schema-derived tables, the commands, the entity factory and the
    /// demo player's inputs (<c>DemoHost.Shared</c>), and a walk's snapshot restored by the playback shares them with the
    /// walk's host on another thread (D284). So playing writes none of them: everything they reach hashes the same after
    /// 180 frames, each rendered, as once the schema was read.
    /// </summary>
    [Test]
    public void Shared_AfterPlayingAPovDemo_IsUnchanged()
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, localYawPerTick: 2f);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            Viewpoints(demo));
        HashSet<object> nothing = new(ReferenceEqualityComparer.Instance);
        while (host.Entities is null)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        HashSet<object> shared = host.Shared();
        string before = StateCopy.Digest(shared, nothing);
        for (int frame = 0; frame < 180; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 2f / 3f);
            host.RenderView(ViewGates.Drawn);
        }

        (shared.Count > 10, StateCopy.Digest(shared, nothing)).ShouldBe((true, before));
    }

    /// <summary>
    /// Where the recorder's view was a quarter second before his soundscape changed, 17 ticks, read packet by packet so a skip that reads many
    /// at once finds it too (B1051). He is at 10 x his tick; his first soundscape has none, since no room is measured before it asks for one;
    /// 7 begins at tick 40.
    /// </summary>
    [TestCase(10, null)]
    [TestCase(40, 230f)]
    [TestCase(60, 230f)]
    [TestCase(80, 230f)]
    public void SoundscapeFrom_AfterAChange_IsWhereHisViewWasBefore(int tick, float? from)
    {
        const int End = 80;
        byte[] demo = SyntheticPlayer.DemoOfSoundMixers([.. Enumerable.Range(1, 80).Select(static at => ((int?)(at < 40 ? 3 : 7), 5, 0))]);
        using DemoHost host = new(
            [.. SyntheticDemo.Synced(demo).Select(static command => command.Type == DemoCommandType.Packet
                ? command with { View = new ViewInfo(0, command.Tick * 10f, 0f, 64f, 0f, 0f, 0f) }
                : command)],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false));

        if (tick == End)
        {
            host.ReadToEnd();
        }

        for (int frame = 0; frame < 200 && tick != End && host.PlaybackTick < tick; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.Stopped || host.PlaybackTick >= tick).ShouldBeTrue("the control: it was read that far");
        host.SoundscapeFrom.ShouldBe(from is { } x ? (x, 0f, 64f) : null);
    }

    /// <summary>
    /// What a recording sets of the room after its opening, and where its recorder was then (B1020 review 5): the opening's own go to the room, which sets
    /// its limits over them. He is at 10 x his tick, and what is set at tick 40 is told by the view of a quarter second before, as his room is.
    /// </summary>
    [Test]
    public void RoomSet_ACommandInTheMiddle_IsKeptWithItsPlaceAndTheOpeningsIsNot()
    {
        static DemoCommand Said(DemoCommand at, string text) =>
            at with { Type = DemoCommandType.ConsoleCmd, Payload = System.Text.Encoding.ASCII.GetBytes(text), View = null };

        byte[] demo = SyntheticPlayer.DemoOfSoundMixers([.. Enumerable.Range(1, 80).Select(static _ => ((int?)3, 5, 0))]);
        List<DemoCommand> commands = [];

        foreach (DemoCommand command in SyntheticDemo.Synced(demo))
        {
            if (command.Type == DemoCommandType.Packet && !commands.Exists(static earlier => earlier.Type == DemoCommandType.Packet))
            {
                commands.Add(Said(command, "dsp_mix_min \"0.3\""));
            }

            commands.Add(command.Type == DemoCommandType.Packet ? command with { View = new ViewInfo(0, command.Tick * 10f, 0f, 64f, 0f, 0f, 0f) } : command);

            if (command.Type == DemoCommandType.Packet && command.Tick == 40)
            {
                commands.Add(Said(command, "dsp_mix_max \"0.9\""));
            }

            // No limit, so the place stays where one was set.
            if (command.Type == DemoCommandType.Packet && command.Tick == 70)
            {
                commands.Add(Said(command, "dsp_volume \"0.5\""));
            }
        }

        using DemoHost host = new(commands, SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false));
        host.ReadToEnd();

        host.RoomConVars.ShouldBe(new RecordedRoomConVars { MixMin = 0.3f, MixMax = 0.9f, Volume = 0.5f }, "the control: all three were read");
        (RecordedRoomConVars values, (float X, float Y, float Z) from) = host.RoomSet.ShouldNotBeNull();
        values.ShouldBe(new RecordedRoomConVars { MixMax = 0.9f });
        from.X.ShouldBeInRange(220f, 250f);
    }

    private static DemoHost Host(byte[] demo, ClientInterp client, IModelFacts? models = null)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        return new DemoHost(
            commands,
            SyntheticDemo.DefaultProtocol,
            client,
            _ => new ClientEntityList(_ => false, models is null ? null : models.FactsOf));
    }

    /// <summary>A prop stepping ten units a tick, each packet on its own server tick and simulation time.</summary>
    private static byte[] Stepping(int count, int serverStart = 1001)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[count];
        for (int index = 0; index < count; index++)
        {
            frames[index] = (index + 1, serverStart + index, serverStart + index, index * 10f, true);
        }

        return SyntheticProp.DemoWithMotion(frames);
    }

    /// <summary>
    /// `gpGlobals->maxClients` is `cl.m_nMaxClients`, which `CClientState::ProcessServerInfo` (`0x1801f9720`) takes from
    /// each `svc_ServerInfo`. The first comes before `dem_datatables`, so the list built there takes its 7; a second, read
    /// once the list exists, hands it 9.
    /// </summary>
    /// <param name="later">Whether a second `svc_ServerInfo` follows the data tables.</param>
    /// <param name="expected">The list's `maxClients`.</param>
    [TestCase(false, 7)]
    [TestCase(true, 9)]
    public void RunFrame_AServerInfo_HandsTheListItsMaxClients(bool later, int expected)
    {
        DemoCommand[] commands = later
            ? [SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 10, SyntheticViews.ServerInfo(9, sourceTv: false))]
            : [];
        using DemoHost host = Host(SyntheticViews.Demo(7, commands), TwoTicks);
        for (int frame = 0; frame < 20; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Entities.ShouldNotBeNull().MaxClients.ShouldBe(expected);
    }

    [Test]
    public void RunFrame_OneTickAFrame_DrawsEachPacketTwoTicksLate()
    {
        using DemoHost host = Host(Stepping(5), TwoTicks);
        List<float> drawn = [];

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            drawn.Add(host.Entities!.Get(Prop)!.Origin[0]);
        }

        drawn.ShouldBe([0f, 0f, 0f, 10f, 20f], tolerance: 0.01f);
    }

    /// <summary>
    /// `OnRenderStart` empties the data-change queue after the interpolation (`cdll_client_int.cpp:2194`), and every
    /// `BaseInterpolatePart1` reads the watcher's `cl_interp_all` (`c_baseentity.cpp:2869`): a frame's packets leave no
    /// event queued, and the list holds the setting the host was given.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_AFrameWithAPacket_EmptiesTheDataChangeQueueAndHoldsInterpAll(bool all)
    {
        using DemoHost host = Host(Stepping(2), TwoTicks with { All = all });

        host.RunFrame(host.IntervalPerTick);

        (host.Entities!.Get(Prop)!.DataChangeEventQueued, host.Entities.InterpolateAll).ShouldBe((false, all));
    }

    /// <summary>
    /// `C_BaseViewModel`'s constructor sets `ENTCLIENTFLAG_ALWAYS_INTERPOLATE` (`baseviewmodel_shared.cpp:44`): the host
    /// marks an entity of a class whose table is, or descends from (TF2's `DT_TFViewModel`), `DT_BaseViewModel`, and no
    /// other.
    /// </summary>
    [TestCase("DT_BaseViewModel", null, true)]
    [TestCase("DT_TFViewModel", "DT_BaseViewModel", true)]
    [TestCase(SyntheticProp.PropTableName, null, false)]
    public void RunFrame_AnEnterOfAViewModelTable_SetsAlwaysInterpolate(string table, string? baseTable, bool always)
    {
        using DemoHost host = Host(SyntheticProp.DemoWithMotionInTable(table, baseTable, (1, 1001, 1001, 0f, true)), TwoTicks);

        host.RunFrame(host.IntervalPerTick);

        host.Entities!.Get(Prop)!.AlwaysInterpolate.ShouldBe(always);
    }

    /// <summary>
    /// `C_BaseViewModel::ShouldResetSequenceOnNewModel` is false (`baseviewmodel_shared.h:166`; B1070), through the host: a view model on 7 whose
    /// next weapon's model comes with no number is still on 7.
    /// </summary>
    [Test]
    public void RunFrame_AViewModelsNextModelWithNoNumberSent_KeepsTheNumber()
    {
        const string First = "models/weapons/v_scattergun.mdl", Next = "models/weapons/v_watch.mdl";
        ModelFacts eight = new([], StaticProp: false, SequenceLoops: null) { SequenceCount = 8 };
        using DemoHost host = Host(
            SyntheticPlayer.DemoWithViewmodel(owner: 1, modelAloneLater: 3), TwoTicks, new FixedFacts(new Dictionary<string, ModelFacts> { [First] = eight, [Next] = eight }));

        ClientEntity? viewModel = null;
        for (int frame = 0; frame < 300 && viewModel?.ModelPath != Next; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            viewModel = host.Entities?.All.FirstOrDefault(static entity => entity.IsViewModel);
        }

        ClientEntity after = viewModel.ShouldNotBeNull();
        (after.ModelPath, after.Sequence).ShouldBe((Next, 7));
    }

    /// <summary>
    /// D270 (B1216): the bob is a sum over all he walked, so a seek lands on what playing drew only where the checkpoint holds it.
    /// </summary>
    [Test]
    public void Checkpoint_OfAViewModelInMidBob_HoldsItsBob()
    {
        using DemoHost played = Host(SyntheticPlayer.DemoWithViewmodel(owner: null, offHandModelIndex: 3), TwoTicks);
        Play(played, 100);

        // At full speed; standing now, so what follows slews it down.
        OffHand(played).Bob = OffHand(played).Bob with { Time = 10f, LastSpeed = 320f };
        using DemoHost resumed = DemoHost.FromCheckpoint(played.Checkpoint());

        Play(played, 5);
        Play(resumed, 5);

        ViewModelBob bob = OffHand(resumed).Bob;
        bob.ShouldBe(OffHand(played).Bob);
        resumed.Viewmodel(1, mainHand: false).ShouldNotBeNull().Bob.ShouldBe(bob, "what the scene is handed");

        // Each tick slews the speed down 4.8 before it adds: 315.2, 310.4, 305.6, 300.8 and 296 of 320.
        bob.LastSpeed.ShouldBe(296f, 0.01f);
        bob.Time.ShouldBe(10f + (0.015f * (315.2f + 310.4f + 305.6f + 300.8f + 296f) / 320f), 0.0001f);

        static ClientEntity OffHand(DemoHost host) => host.Entities!.All.Single(static entity => entity is { IsViewModel: true, ViewModelSlot: 1 });

        static void Play(DemoHost host, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                host.RunFrame(host.IntervalPerTick);
            }
        }
    }

    /// <summary>
    /// The HUD reads `TFGameRules()` where it stands as received (D283 group B): once the packet carrying the game rules is
    /// read, <see cref="DemoHost.Frame"/> holds its round state and winning team.
    /// </summary>
    [Test]
    public void RunFrame_AGameRulesEntity_HoldsTheRulesAsReceived()
    {
        byte[] demo = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: (RoundState: 5, WinningTeam: 2, MatchGroup: -1), alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped && host.Frame is null)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        HostFrame frame = host.Frame.ShouldNotBeNull();
        (frame.RoundState, frame.Rules.WinningTeam, frame.Rules.Present).ShouldBe(((int?)5, (int?)2, true));
    }

    /// <summary>
    /// **A packet read before the first full update is stamped at the frame that reads it, demo tick 0** (group G step 3):
    /// `CDemoPlayer::ReadPacket` (engine.dll `0x1800741e0`) holds a command back for its tick only from signon state 6, so the
    /// packet carrying the first full `PacketEntities` is read on playback's first frame (`EntityStateTable.ReadAt`). The
    /// demo's first packet is at demo tick 100, and the host stamped its frame 100.
    /// </summary>
    [Test]
    public void RunFrame_AFirstPacketPastTickZero_StampsTheFrameAtTheTickItIsRead()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: (RoundState: 5, WinningTeam: 2, MatchGroup: -1), alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));

        // `SyntheticDemo.From`'s empty full snapshot at tick 0 (`SignonFull`) is left out, so the first full packet is the
        // one at 100, and everything through it is read on playback's first frame.
        DemoCommand[] commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes))
            .Where(command => command.Type != DemoCommandType.Stop && !(command.Type == DemoCommandType.Packet && command.Tick == 0
                && DemoStringTables.MessagesOf(command, new NetDecodeState())?.Any(message => message is PacketEntitiesMessage) == true))];
        commands.Count(command => command.Type == DemoCommandType.Packet && command.Tick == 0).ShouldBe(1);
        byte[] demo = SyntheticDemo.AsRecorded(SyntheticDemo.DefaultProtocol, commands);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped && host.Frame is null)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Frame.ShouldNotBeNull().Tick.ShouldBe(0);
    }

    /// <summary>
    /// What the HUD reads off messages is set as each is read (D283 group B): `CHudControlPointIcons::FireGameEvent` takes the
    /// local player's `controlpoint_starttouch` (hud_controlpointicons.cpp:874-881), `__MsgFunc_VGUIMenu` shows `specgui`
    /// (clientmode_shared.cpp:199-251), and `ProcessSetConVar` sets each value. Before the packet carrying them the host
    /// holds -1, a hidden panel and the default; after it, what they said.
    /// </summary>
    [Test]
    public void RunFrame_ATouchASpecguiMenuAndAConVar_HoldsEachAsRead()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        int local = PlayedDemo.Build(gestures).AtTheEnd().LocalPlayer.ShouldNotBeNull();
        byte[] menu = [.. "specgui\0"u8, 1, 0];
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            new GameEventListMessage([new GameEventDefinition(1, "controlpoint_starttouch", [new GameEventField("player", GameEventValueType.Short), new GameEventField("area", GameEventValueType.Short)])]),
            new GameEventMessage(1, "controlpoint_starttouch", new Dictionary<string, object?> { ["player"] = (short)local, ["area"] = (short)2 }),
            new UserMessage(12, "VGUIMenu", menu.Length * 8, Body: menu),
            new SetConVarMessage([new KeyValuePair<string, string>("sv_maxspeed", "400")])));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped && host.Frame is null)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.TouchedPoint, host.SpectatorGuiShown, host.ConVars.Value("sv_maxspeed")).ShouldBe((-1, false, "320"), "the control: before the packet");
        ServerConVars handed = host.Entities.ShouldNotBeNull().ConVars.ShouldNotBeNull();

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.TouchedPoint, host.SpectatorGuiShown, host.ConVars.Value("sv_maxspeed")).ShouldBe((2, true, "400"));

        // The list is handed a new set when one is read, never the old one changed: prediction keys its movement convars
        // on the instance it was handed (D283 group G).
        (handed.Value("sv_maxspeed"), host.Entities.ConVars?.Value("sv_maxspeed")).ShouldBe(("320", "400"));
    }

    /// <summary>
    /// `recalculate_holidays` works every flamethrower's Halloween flame out again (B1033), here to false, with no holiday and no item; the
    /// control is another event, which leaves it.
    /// </summary>
    [TestCase("recalculate_holidays", false)]
    [TestCase("teamplay_round_start", true)]
    public void RunFrame_AHolidayEvent_WorksTheFlamethrowersOutAgain(string heard, bool still)
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol, 110,
            new GameEventListMessage([new GameEventDefinition(1, heard, [])]), new GameEventMessage(1, heard, new Dictionary<string, object?>())));
        using DemoHost host = Host(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]), TwoTicks);

        while (!host.Stopped && host.Frame is null)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        ClientEntity gun = host.Entities.ShouldNotBeNull().Create(500);
        gun.Flamethrower = new ClientFlamethrower();
        gun.HalloweenFlame = true;

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        gun.HalloweenFlame.ShouldBe(still);
    }

    /// <summary>
    /// `CBaseClientState::ProcessServerInfo` (engine.dll x64 of 2026-10-05, `0x18006ad70`) sets `sv_skyname` to the sky `svc_ServerInfo`
    /// names, and a `net_SetConVar` read after it has the last word (B1066). A message whose tick interval the client refuses sets nothing.
    /// </summary>
    [TestCase(0.015f, false, "sky_of_the_server")]
    [TestCase(0.015f, true, "sky_sent_later")]
    [TestCase(0f, false, null)]
    public void RunFrame_AServerInfosSky_IsSvSkynameUntilAConVarSaysOther(float interval, bool sentLater, string? expected)
    {
        List<INetMessage> messages = [SyntheticPlayer.ServerInfo(interval) with { Skybox = "sky_of_the_server" }];

        if (sentLater)
        {
            messages.Add(new SetConVarMessage([new KeyValuePair<string, string>("sv_skyname", "sky_sent_later")]));
        }

        using DemoHost host = Host(
            SyntheticDemo.From(SyntheticDemo.DefaultProtocol, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, [.. messages])), TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(0.015f);
        }

        host.ConVars.Value("sv_skyname").ShouldBe(expected);
    }

    /// <summary>There is one `sv_cheats`: the watcher's console holds it, and the server's word counts where it has none (B1071).</summary>
    [TestCase("1", null, true)]
    [TestCase("1", "0", false)]
    [TestCase(null, "1", true)]
    [TestCase(null, null, false)]
    public void CheatsOn_TheServersAndTheConsoles_IsTheConsolesWhereItHasOne(string? server, string? console, bool on)
    {
        SetConVarMessage[] sent = server is null ? [] : [new SetConVarMessage([new KeyValuePair<string, string>("sv_cheats", server)])];
        using DemoHost host = Host(
            SyntheticDemo.From(
                SyntheticDemo.DefaultProtocol, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, [SyntheticPlayer.ServerInfo(), .. sent])),
            TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(0.015f);
        }

        host.CheatsOn(name => name == "sv_cheats" ? console : null).ShouldBe(on);
        (host.CheatsSetAt > 0).ShouldBe(server is not null);
    }

    /// <summary>An event reaches what the client makes of it by itself (B1308), as its packet is read: here the number over what was healed.</summary>
    [Test]
    public void RunFrame_ABuildingHealed_IsHeardByTheClientsOwnEffects()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            new GameEventListMessage([new GameEventDefinition(1, "building_healed", [new GameEventField("building", GameEventValueType.Short)])]),
            new GameEventMessage(1, "building_healed", new Dictionary<string, object?> { ["building"] = (short)1 })));
        using DemoHost host = Host(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]), TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Entities.ShouldNotBeNull().Particles.Created.Select(static made => made.System).ShouldContain("healthgained_red_large");
    }

    /// <summary>
    /// The HUD's streams are delivered as they are read (D283 group C): `CClientState::ProcessGameEvent` (engine.dll x64
    /// `0x1801f9510`) fires each event and `ProcessUserMessage` (`0x1801fa010`) dispatches each message, neither with a skip
    /// check. The host keeps what it read for the HUD: each item's tick, fields, roster and
    /// read ordinal; and each chat message's id, name and body.
    /// </summary>
    [Test]
    public void RunFrame_AGameEventAndChatMessages_KeepsEachAsRead()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        byte[] said = [1, .. "TF_Chat_All\0"u8, .. "Pyro\0"u8, .. "hi\0"u8, 0, 0];
        byte[] text = [3, .. "#game_respawn\0"u8, 0, 0, 0, 0];

        // `player_info_t`: the name at 0, the user id at 32 (`PlayerInfo.RecordFields`).
        byte[] pyro = new byte[PlayerInfo.RecordBytes];
        "Pyro"u8.CopyTo(pyro);
        BitConverter.GetBytes(7).CopyTo(pyro, 32);
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        // A signon is a read too, so the event's ordinal counts it.
        commands.Insert(0, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0) with { Type = DemoCommandType.Signon });
        commands.Insert(1, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", pyro)])));
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            new GameEventListMessage([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short), new GameEventField("attacker", GameEventValueType.Short)])]),
            new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)7, ["attacker"] = (short)9 }),
            new UserMessage(SceneUserMessage.SayText2, "SayText2", said.Length * 8, Body: said),
            new UserMessage(SceneUserMessage.TextMsg, "TextMsg", text.Length * 8, Body: text)));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        // The eighth read: the signon, the roster, `From`'s two empty snapshots, the fixture's own signon, 100, 101 and this.
        host.HudHeard.Events.Select(Fired).ShouldBe(["102 player_death read 8 [attacker=9,userid=7] roster [1:Pyro:7]"]);
        host.HudHeard.Messages.Select(Said).ShouldBe(
        [
            $"102 {SceneUserMessage.SayText2} {Convert.ToHexString(said)}",
            $"102 {SceneUserMessage.TextMsg} {Convert.ToHexString(text)}",
        ]);

        static string Fired(SceneGameEvent fired) =>
            $"{fired.Tick} {fired.Name} read {fired.Read} [{string.Join(",", fired.Values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"))}] " +
            $"roster [{string.Join(",", fired.Roster.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}:{pair.Value.Name}:{pair.Value.UserId}"))}]";

        static string Said(SceneUserMessage message) => $"{message.Tick} {message.Type} {Convert.ToHexString(message.Body.Span)}";
    }

    /// <summary>
    /// The demo's own sounds are read as they arrive (D283 group C): `CClientState::ProcessSounds` (engine.dll x64
    /// `0x1801f98b0`) queues each sound `svc_Sounds` carries, for `CL_DispatchSounds` (`0x18008bb10`) to hand on in order.
    /// The host keeps each: its tick, name from the `soundprecache` table, flags, and the
    /// signon's ambience placed at the first packet sound's tick.
    /// </summary>
    [Test]
    public void RunFrame_SignonAndPacketSounds_KeepsEachAsRead()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            0,
            SyntheticDemo.StringTable(SoundNames.TableName, [")ambient/hum.wav", "weapons/shot.wav"])));
        commands.Insert(1, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, Sounds(Sound(0, 6, flags: 0))) with { Type = DemoCommandType.Signon });
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 102, Sounds(Sound(1, 1, flags: 0), Sound(0, 6, flags: SoundDecoder.StopFlag))));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 104, Sounds(Sound(1, 1, flags: 0))));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        string.Join(" | ", host.Sounds.Select(Played))
            .ShouldBe("102 )ambient/hum.wav 6 False True | 102 weapons/shot.wav 1 False False | 102 )ambient/hum.wav 6 True False | 104 weapons/shot.wav 1 False False",
                "all four named, the signon's at the first packet sound's tick");
    }

    /// <summary>
    /// A sound precached mid-match is named by the table's update, read in the same packet before the sound that uses it
    /// (`CClientState::ProcessUpdateStringTable`, then `ProcessSounds`).
    /// </summary>
    [Test]
    public void RunFrame_ASoundPrecachedByAnUpdate_IsNamed()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(SoundNames.TableName, ["weapons/shot.wav"])));
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            SyntheticDemo.UpdateTable(0, [("weapons/shot.wav", []), ("weapons/new.wav", [])]),
            Sounds(Sound(1, 1, flags: 0))));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Sounds.Select(Played).ShouldBe(["102 weapons/new.wav 1 False False"]);
    }

    /// <summary>
    /// A sound in a packet read on the first frame takes the tick that packet is read at, 0, not its demo tick 100
    /// (`EntityStateTable.ReadAt`): `CDemoPlayer::ReadPacket` (engine.dll x64 `0x1800741e0`)
    /// reads every command through the first full entities on frame 0, and `CL_DispatchSounds` (`0x18008bb10`) hands on
    /// what it queued that frame.
    /// </summary>
    [Test]
    public void RunFrame_ASoundInAPacketReadOnTheFirstFrame_TakesTheFramesTick()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(
            commands.FindIndex(command => command.Type == DemoCommandType.Packet),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                SyntheticDemo.StringTable(SoundNames.TableName, ["weapons/shot.wav"]),
                Sounds(Sound(0, 1, flags: 0)),
                new GameEventListMessage([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]),
                new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)7 })));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Sounds.Select(Played).ShouldBe(["0 weapons/shot.wav 1 False False"], "read at 0, not its demo tick 100");
        host.HudHeard.Events.Select(Fired).ShouldBe(["0 player_death"], "an event in the same packet, at 0 too");

        static string Fired(SceneGameEvent fired) => $"{fired.Tick} {fired.Name}";
    }

    /// <summary>
    /// A signon's sound read after the first packet sound takes that sound's tick and sits
    /// after the sounds read at that tick, before a later tick's.
    /// </summary>
    [Test]
    public void RunFrame_ASignonSoundReadAfterThePacketsSounds_SitsAfterTheFirstsTick()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            0,
            SyntheticDemo.StringTable(SoundNames.TableName, [")ambient/hum.wav", "weapons/shot.wav"])));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 102, Sounds(Sound(1, 1, flags: 0))));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 104, Sounds(Sound(1, 1, flags: 0))));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 104, Sounds(Sound(0, 6, flags: 0))) with { Type = DemoCommandType.Signon });
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        string.Join(" | ", host.Sounds.Select(Played))
            .ShouldBe("102 weapons/shot.wav 1 False False | 102 )ambient/hum.wav 6 False True | 104 weapons/shot.wav 1 False False");
    }

    /// <summary>
    /// The whole list keeps a sound the HUD's reach has forgotten (D283 group G): a skip still dispatches it and a seek's deck
    /// still deals it, so `Sounds` holds every sound read since the file's start.
    /// </summary>
    [Test]
    public void Sounds_ASoundPastTheHudsReach_IsKept()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(SoundNames.TableName, ["weapons/shot.wav"])));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 102, Sounds(Sound(0, 1, flags: 0))));
        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 5102, Sounds(Sound(0, 1, flags: 0))));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.HudHeard.CoveredAfter.ShouldBeGreaterThan(102, "the control: the HUD's reach has passed the first");
        host.Sounds.Select(Played).ShouldBe(["102 weapons/shot.wav 1 False False", "5102 weapons/shot.wav 1 False False"]);
    }

    /// <summary>
    /// **The HUD's items are kept for the watcher's reach, not the default's** (D220): a `hud_deathnotice_time` of 100 s
    /// spans 200 s for the local player's notices, past the 75 s between the two packets, so the first packet's tick stays
    /// covered. The control: the default settings' reach (12 s) has passed it.
    /// </summary>
    /// <param name="longer">Whether the watcher set the longer `hud_deathnotice_time`.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void RunFrame_AWatchersLongerHudReach_KeepsWhatItSpans(bool longer)
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 5102, Sounds(Sound(0, 1, flags: 0))));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);
        host.HudReach = longer ? new WindowSettings(DeathNoticeSeconds: 100d) : new WindowSettings();

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.HudHeard.CoveredAfter < 102).ShouldBe(longer);
    }

    /// <summary>
    /// An update to another string table names no sound: `SoundNames` takes an update only for the table its id resolves to.
    /// The second table's entry 0 says another name, and the sound numbered 0 keeps the `soundprecache` table's.
    /// </summary>
    [Test]
    public void RunFrame_AnUpdateToAnotherTable_LeavesTheSoundsNamed()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            0,
            SyntheticDemo.StringTable(SoundNames.TableName, ["weapons/shot.wav"]),
            SyntheticDemo.StringTable("downloadables", ["maps/other.bsp"])));
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            SyntheticDemo.UpdateTable(1, [("weapons/wrong.wav", [])]),
            Sounds(Sound(0, 1, flags: 0))));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Sounds.Select(Played).ShouldBe(["102 weapons/shot.wav 1 False False"]);
    }

    /// <summary>
    /// The voice era rule reads the demo's network protocol off each init (finding 118, round 10), so the
    /// host carries it: a protocol 16 demo's init reads 16, not the record's default of 24.
    /// </summary>
    [Test]
    public void RunFrame_AVoiceInitAtProtocol16_CarriesTheDemosProtocol()
    {
        const ushort Old = 16;
        byte[] demo = SyntheticDemo.From(
            Old,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            SyntheticDemo.Packet(Old, 7, new VoiceInitMessage("vaudio_speex", 4)));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new([.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])], Old, TwoTicks, _ => new ClientEntityList(_ => false, null));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.HudHeard.VoiceInits.ShouldHaveSingleItem().Protocol.ShouldBe(16);
    }

    /// <summary>
    /// The host's half of `CTFWeaponBase::ShouldPredict` (`tf_weaponbase.cpp:3433-3441`, B862): a class whose table descends
    /// from `DT_TFWeaponBase`, owned by the recorder, is predicted once played. The controls: owned by entity 2, whom no
    /// packet holds, and a weapon descending only from `DT_BaseCombatWeapon`.
    /// </summary>
    [TestCase(1, true, true)]
    [TestCase(2, true, false)]
    [TestCase(1, false, false)]
    public void RunFrame_ATfWeaponTheRecorderOwns_IsPredicted(int owner, bool tfWeapon, bool predictable)
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoWithOwnedWeapon(owner, tfWeapon);
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])], SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Entities!.Get(SyntheticPlayer.OwnedWeaponEntityIndex)!.Predictable.ShouldBe(predictable);
    }

    /// <summary>
    /// Voice is read as it arrives (D283 group C): `CClientState::ProcessVoiceData` (engine.dll x64 `0x1801fa0d0`) hands each
    /// packet with a body to its channel in the same call, and `ProcessVoiceInit` (`0x1801fa2b0`) runs `Voice_Init` as it is
    /// read. The host keeps each: tick, client, proximity, body, the init in force by stream
    /// order, and the speaker's name from the roster at that read. An empty body is not voice.
    /// </summary>
    [Test]
    public void RunFrame_VoiceDataAndInit_KeepsEachAsRead()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        byte[] pyro = new byte[PlayerInfo.RecordBytes];
        "Pyro"u8.CopyTo(pyro);
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(0, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, new VoiceInitMessage("vaudio_speex", 4)) with { Type = DemoCommandType.Signon });
        commands.Insert(1, SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", pyro)])));
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            new VoiceDataMessage(0, 1, 16, new byte[] { 0xAB, 0xCD }),
            new VoiceDataMessage(5, 0, 8, new byte[] { 0x11 }),
            new VoiceDataMessage(0, 0, 0)));
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            104,
            new VoiceInitMessage("vaudio_celt", 255, 22050),
            new VoiceDataMessage(0, 0, 8, new byte[] { 0x22 })));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        string.Join(" | ", host.HudHeard.Voice.Select(Spoken))
            .ShouldBe("102 0 True ABCD 0 Pyro | 102 5 False 11 0  | 104 0 False 22 1 Pyro", "three packets with a body, each under its init");
        string.Join(" | ", host.HudHeard.VoiceInits.Select(Init)).ShouldBe("0 vaudio_speex 4  | 104 vaudio_celt 22050 22050");
    }

    /// <summary>
    /// A voice packet read on the first frame, ahead of `dem_datatables`, takes the tick it is read at, 0
    /// (`EntityStateTable.ReadAt`), as a sound there does.
    /// </summary>
    [Test]
    public void RunFrame_VoiceInAPacketBeforeTheSchema_TakesTheFramesTick()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];

        commands.Insert(
            commands.FindIndex(command => command.Type == DemoCommandType.Packet),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 100, new VoiceDataMessage(2, 0, 8, new byte[] { 0x33 })));
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
        using DemoHost host = Host(demo, TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.HudHeard.Voice.Select(Spoken).ShouldBe(["0 2 False 33 -1 "], "read at 0, not its demo tick 100");
    }

    private static string Spoken(SceneVoice voice) =>
        $"{voice.Tick} {voice.Client} {voice.Proximity} {Convert.ToHexString(voice.Body.Span)} {voice.Init} {voice.Speaker}";

    private static string Init(SceneVoiceInit init) => $"{init.Tick} {init.Codec} {init.Quality} {init.SampleRate}";

    /// <summary>
    /// A precache table's entries arrive as they are read (D283 group D): `ProcessCreateStringTable` (engine.dll x64
    /// `0x1800694d0`) installs the callback before it parses the entries, and `DataChanged` (`0x1801e6810`) fires inside
    /// the read. So a signon's create arrives at the signon's tick, and a model a mid-match update adds arrives at the
    /// tick its packet is read at, with its preload flag. The control: the world entry (index 1) never arrives.
    /// </summary>
    [Test]
    public void RunFrame_ModelPrecacheCreateAtSignonThenALateUpdate_ArriveAtTheTicksTheyAreRead()
    {
        using DemoHost host = Host(LatePrecacheDemo(), TwoTicks);

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.HudHeard.Precaches
            .Select(arrival => $"{arrival.Tick} {arrival.Table} {arrival.Index} {arrival.Name} {arrival.Preload}")
            .ShouldBe(["0 modelprecache 2 models/a.mdl True", "102 modelprecache 3 models/late.mdl False"]);
    }

    /// <summary>
    /// Two checkpoints with nothing written between hold the same properties, not a copy each (D217 step 4, lost in the move
    /// to the host until D292): the second brings no frozen bag the first had not. The control: the first has them, and the
    /// host plays on and reads what it would have.
    /// </summary>
    [Test]
    public void Checkpoint_TwiceWithNothingWritten_SharesEveryEntitysProperties()
    {
        byte[] demo = SyntheticPlayer.DemoOfConditionListOverTicks(0.015f, (100, 0, 1 << 11), (101, 1 << 3, 0));
        using DemoHost host = Host(demo, TwoTicks);

        while (host.Entities is null || host.PlaybackTick < 100)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        Dictionary<Type, long> first = [];
        Dictionary<Type, long> second = [];
        DemoHost checkpoint = host.Checkpoint();
        StateCopy.Footprint(checkpoint, host.Shared(), seen, first);
        StateCopy.Footprint(host.Checkpoint(), host.Shared(), seen, second);

        first.ShouldContainKey(typeof(PropertyBag.Frozen), "the control");
        second.ShouldNotContainKey(typeof(PropertyBag.Frozen));

        string held = checkpoint.Digest();
        host.RunFrame(host.IntervalPerTick);
        host.Entities.Get(1).ShouldNotBeNull().Conditions.Cond.ShouldBe(1 << 3);
        checkpoint.Digest().ShouldBe(held, "the host's write is its own, not the checkpoint's");
    }

    /// <summary>
    /// A host resumed from a checkpoint keeps the precache tables as read, so the late update's unchanged entries fire
    /// nothing and only the new one arrives, as when playing straight through (D270).
    /// </summary>
    [Test]
    public void FromCheckpoint_BeforeALatePrecacheUpdate_ArrivesOnlyTheNewEntry()
    {
        using DemoHost played = Host(LatePrecacheDemo(), TwoTicks);

        while (played.Entities is null || played.PlaybackTick < 101)
        {
            played.RunFrame(played.IntervalPerTick);
        }

        using DemoHost resumed = DemoHost.FromCheckpoint(played.Checkpoint());
        while (!resumed.Stopped)
        {
            resumed.RunFrame(resumed.IntervalPerTick);
        }

        resumed.HudHeard.Precaches
            .Where(arrival => arrival.Tick > 101)
            .Select(arrival => arrival.Name)
            .ShouldBe(["models/late.mdl"]);
    }

    /// <summary>A player's demo with a model precache created at signon and updated at 102 with one more model.</summary>
    private static byte[] LatePrecacheDemo()
    {
        byte[] gestures = SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
            new SyntheticPlayer.GestureSnapshot(101, 0f, PlayerActivityState.OnGround));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(gestures.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        byte[] preload = [2];

        commands.Insert(0, SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            0,
            SyntheticDemo.StringTable(
                ModelPrecache.TableName,
                [(string.Empty, []), ("maps/cp_x.bsp", preload), ("models/a.mdl", preload)])) with { Type = DemoCommandType.Signon });
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            102,
            SyntheticDemo.UpdateTable(0, [(string.Empty, []), ("maps/cp_x.bsp", preload), ("models/a.mdl", preload), ("models/late.mdl", [])])));
        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    private static string Played(SceneSound sound) =>
        $"{sound.Tick} {sound.Name} {sound.Channel} {sound.IsStop} {sound.FromSignon}";

    private static SoundsMessage Sounds(params DecodedSound[] sounds)
    {
        (byte[] body, int bits) = SoundEncoder.Encode(sounds, SyntheticDemo.DefaultProtocol);
        return new SoundsMessage(IsReliable: false, Count: sounds.Length, BodyBits: bits, Body: body);
    }

    private static DecodedSound Sound(int number, int channel, int flags) => new(
        EntityIndex: 1, SoundNumber: number, Flags: flags, Channel: channel,
        IsAmbient: false, IsSentence: false, SequenceNumber: 0, Volume: 1f,
        SoundLevel: 75, Pitch: 100, DelaySeconds: 0f,
        OriginX: 0f, OriginY: 0f, OriginZ: 0f, SpeakerEntity: -1,
        Sent: SoundFields.Entity | SoundFields.SoundNumber | SoundFields.Flags | SoundFields.Channel);

    /// <summary>
    /// The entity feeds the view reads per frame are the received entities' (D283 group B): `C_ShadowControl::OnDataChanged`
    /// sets the shadow globals as its packet is read (c_shadowcontrol.cpp:50-57). Before any packet the host holds none, the
    /// client's defaults standing; once the controller's packet is read, it holds one.
    /// </summary>
    [Test]
    public void RunFrame_AShadowControlEntity_HoldsItAsReceived()
    {
        byte[] demo = SyntheticProp.DemoWithMotionAs(ShadowControlFeed.ClassName, (1, 1001, 1001, 0f, true), (2, 1002, 1002, 10f, true));
        using DemoHost host = Host(demo, TwoTicks);

        host.ShadowControl.At(int.MaxValue).ShouldBeNull("the control: before any packet");

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.ShadowControl.At(2).ShouldNotBeNull();
    }

    /// <summary>The host is where a frame's time is added: NaN, infinite and negative are refused there, before any tick.</summary>
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-1d)]
    [TestCase(1e300)]
    [TestCase(1e8)]
    public void RunFrame_ANonFiniteNegativeOrSaturatingFrameTime_Throws(double frameTime)
    {
        using DemoHost host = Host(Stepping(2), TwoTicks);

        Should.Throw<ArgumentOutOfRangeException>(() => host.RunFrame(frameTime));
    }

    /// <summary>
    /// `ProcessServerInfo` (engine.dll `0x18006ad70`) takes an interval in [`MINIMUM_TICK_INTERVAL`,
    /// `MAXIMUM_TICK_INTERVAL`] (`const.h:32-33`), compared as doubles: the float widened (`cvtps2pd`) against 0.001 and
    /// 0.1 (`comisd` at current x64 engine.dll RVA `0x6bbfc` and `0x6bc06`, each followed by a `ja`). So `0.001f`, a hair above 0.001, is taken, and `0.1f`, a hair
    /// above 0.1, is refused. A NaN is refused, as the analysed build does (finding 118: the shipped build lets it through).
    /// </summary>
    [TestCase(0.0009f, false)]
    [TestCase(0.001f, true)]
    [TestCase(0.015f, true)]
    [TestCase(0.099999994f, true)]
    [TestCase(0.1f, false)]
    [TestCase(0.1001f, false)]
    [TestCase(0f, false)]
    [TestCase(float.NaN, false)]
    [TestCase(float.Epsilon, false)]
    public void AcceptsTickInterval_AnInterval_IsTheEnginesRange(float interval, bool accepted) =>
        DemoHost.AcceptsTickInterval(interval).ShouldBe(accepted);

    /// <summary>
    /// The bound is `int.MaxValue` ticks at the shortest interval taken (0.001) less the largest remainder (0.1): about
    /// 2,147,483.547 seconds. Checked directly, so a wrong bound reddens at once rather than after the tick loop runs out.
    /// </summary>
    [TestCase(2147483.54, false)]
    [TestCase(2147483.55, true)]
    [TestCase(0d, false)]
    public void RequireFrameTime_AFrameTimeAtTheBound_ThrowsOnlyPastIt(double frameTime, bool throws)
    {
        Action require = () => DemoHost.RequireFrameTime(frameTime, nameof(frameTime));

        if (throws)
        {
            Should.Throw<ArgumentOutOfRangeException>(require);
        }
        else
        {
            Should.NotThrow(require);
        }
    }

    /// <summary>`svc_ServerInfo`'s interval reaches the host only when the engine's range takes it; refused, the host keeps its own.</summary>
    [TestCase(0.05f, 0.05f)]
    [TestCase(0.1f, (float)SceneMath.Tf2TickInterval)]
    [TestCase(0.0009f, (float)SceneMath.Tf2TickInterval)]
    public void RunFrame_AServerInfoInterval_IsTakenOnlyInTheEnginesRange(float interval, float expected)
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfInterpolationFrames(interval, new SyntheticPlayer.InterpolationSnapshot(1001, Updated: true, NoInterp: 0)), TwoTicks);

        host.RunFrame(SceneMath.Tf2TickInterval);
        host.RunFrame(SceneMath.Tf2TickInterval);

        host.IntervalPerTick.ShouldBe(expected);
    }

    /// <summary>
    /// Prediction reads `gpGlobals->interval_per_tick`, which `svc_ServerInfo` sets before any entity (B862 round 6), so the
    /// pass before a delta's entities already predicts at the demo's 0.01; the list's own default is 0.015. He is
    /// predictable from the first frame's `OnRenderStart`, after its prediction (`cdll_client_int.cpp:2194`), so the
    /// second frame is the first to predict: one pass before each delta it reads, then its own, so more than one call.
    /// </summary>
    [Test]
    public void RunFrame_ThePassBeforeADelta_PredictsAtTheServerInfoInterval()
    {
        byte[] demo = SyntheticPlayer.DemoOfInterpolationFrames(
            0.01f,
            [.. Enumerable.Range(1, 8).Select(tick => new SyntheticPlayer.InterpolationSnapshot(tick, Updated: true, NoInterp: 0))]);
        ReadOnlyMemory<byte> file = demo;
        List<float> seen = [];
        ClientEntityList? list = null;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => list = new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, _, _) =>
                {
                    seen.Add(list!.IntervalPerTick);
                    return null;
                },
            });

        host.RunFrame(0.05);
        host.RunFrame(0.05);

        seen.Count.ShouldBeGreaterThan(1);
        seen.Distinct().ShouldBe([0.01f]);
    }

    /// <summary>
    /// A `svc_ServerInfo` read after the list exists sets its interval as well (B862 round 9, Sonnet and Gemini): the order
    /// here is authored, `dem_datatables` first, so the list is created at the default 0.015, and the pass before the
    /// deltas still predicts at the 0.01 that follows. A recorded demo writes the server info first; the case a recording
    /// can reach is a second `svc_ServerInfo` while the list exists, which no specimen was searched for (interpolated).
    /// The second frame is the first to predict, as above.
    /// </summary>
    [Test]
    public void RunFrame_AServerInfoAfterTheList_SetsItsInterval()
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfInterpolationFrames(
            0.01f,
            [.. Enumerable.Range(1, 8).Select(tick => new SyntheticPlayer.InterpolationSnapshot(tick, Updated: true, NoInterp: 0))]);
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        (commands[0], commands[1]) = (commands[1], commands[0]);
        commands[0].Type.ShouldBe(DemoCommandType.DataTables);
        List<float> seen = [];
        ClientEntityList? list = null;
        using DemoHost host = new(
            commands,
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => list = new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, _, _) =>
                {
                    seen.Add(list!.IntervalPerTick);
                    return null;
                },
            });

        host.RunFrame(0.05);
        host.RunFrame(0.05);

        seen.Count.ShouldBeGreaterThan(1);
        seen.Distinct().ShouldBe([0.01f]);
    }

    /// <summary>
    /// An absolute `svc_FixAngle` writes `cl.viewangles` (engine.dll `0x1801f9360`), and the local player's next update sets
    /// his rotation from it (`c_baseplayer.cpp:883`): a fix before the delta at tick 2 leaves him at its angles when the
    /// frame predicts, each component in its own place, so the three are sent distinct (multiples of 45, exact in 16 bits on
    /// the wire). The handler brings a component above 180 down by 360 first, strictly, on every component: 270 is −90 as pitch and as roll, 225 is −135 as yaw, and 180 stays
    /// 180 as yaw.
    /// `cl.viewangles` is the client state's: a fix read before `dem_datatables` still reaches him, and so does one read
    /// while a first list existed when a second `dem_datatables` makes a new one; `svc_ServerInfo` clears it
    /// (`0x1801f9720`, `0x1800a1be0`, *decompiled*), so one read before a server info does not, with a list or without.
    /// The control: a relative fix is not an assignment, and he stays at 0.
    /// </summary>
    [TestCase(false, FixAt.BeforeHisDelta, 45f, 225f, 270f, 45f, -135f, -90f)]
    [TestCase(false, FixAt.BeforeHisDelta, 270f, 180f, 45f, -90f, 180f, 45f)]
    [TestCase(false, FixAt.BeforeTheList, 45f, 90f, 135f, 45f, 90f, 135f)]
    [TestCase(false, FixAt.BeforeASecondList, 45f, 90f, 135f, 45f, 90f, 135f)]
    [TestCase(false, FixAt.BeforeTheServerInfo, 45f, 90f, 135f, 0f, 0f, 0f)]
    [TestCase(false, FixAt.BeforeASecondServerInfo, 45f, 90f, 135f, 0f, 0f, 0f)]
    [TestCase(true, FixAt.BeforeHisDelta, 45f, 90f, 135f, 0f, 0f, 0f)]
    public void RunFrame_AFixAngle_SetsHisRotationUnlessRelativeOrCleared(
        bool relative, FixAt at, float sentPitch, float sentYaw, float sentRoll, float expectedPitch, float expectedYaw, float expectedRoll)
    {
        const int LastTick = 6;
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfInterpolationFrames(
            0.015f,
            [.. Enumerable.Range(1, LastTick).Select(tick => new SyntheticPlayer.InterpolationSnapshot(tick, Updated: true, NoInterp: 0))]);
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        commands[1].Type.ShouldBe(DemoCommandType.DataTables);
        DemoCommand fix = SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            at == FixAt.BeforeHisDelta ? LastTick : 0,
            new FixAngleMessage(relative, sentPitch, sentYaw, sentRoll));
        switch (at)
        {
            case FixAt.BeforeTheServerInfo:
                commands.Insert(0, fix);
                break;
            case FixAt.BeforeASecondServerInfo:
                commands.InsertRange(2, [fix, commands[0]]);
                break;
            case FixAt.BeforeTheList:
                commands.Insert(1, fix);
                break;
            case FixAt.BeforeASecondList:
                commands.InsertRange(2, [fix, commands[1]]);
                break;
            default:
                // Before the last delta's packet, which the stop command follows.
                commands.Insert(commands.Count - 2, fix);
                break;
        }

        List<(float, float, float)> seen = [];
        ClientEntityList? list = null;
        using DemoHost host = new(
            commands,
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => list = new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, _, _) =>
                {
                    ClientEntity local = list!.Get(list.LocalPlayer)!;
                    seen.Add((local.Angles[0], local.Angles[1], local.Angles[2]));
                    return null;
                },
            });

        // He is predictable from the first frame's `OnRenderStart`, so a later frame is the first to predict: it starts
        // from the original his last update saved (`prediction.cpp:1781-1784`), whose rotation that update's
        // `PostDataUpdate` set from `cl.viewangles`.
        for (int frame = 0; frame < 1000 && host.PlaybackTick < LastTick; frame++)
        {
            host.RunFrame(0.05);
        }

        host.PlaybackTick.ShouldBe(LastTick);
        seen.ShouldNotBeEmpty();
        (float pitch, float yaw, float roll) = seen[^1];
        seen.ShouldSatisfyAllConditions(
            () => pitch.ShouldBe(expectedPitch),
            () => yaw.ShouldBe(expectedYaw),
            () => roll.ShouldBe(expectedRoll));
    }

    /// <summary>
    /// A host resumed from a checkpoint asks prediction of its own list at its own tick (D270: a seek draws the
    /// playthrough). A checkpoint shares delegates (`StateCopy.Immutable`), so an ask closed over the list would reach the
    /// list it was copied from: the played host's, frozen at the checkpoint.
    /// </summary>
    [Test]
    public void FromCheckpoint_AFramePredicts_AsksWithTheResumedListAndItsTick()
    {
        const int LastTick = 6;
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfInterpolationFrames(
            0.015f,
            [.. Enumerable.Range(1, LastTick).Select(tick => new SyntheticPlayer.InterpolationSnapshot(tick, Updated: true, NoInterp: 0))]);
        List<(int Tick, ClientEntityList List)> asked = [];
        using DemoHost played = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (tick, _, list) =>
                {
                    asked.Add((tick, list));
                    return null;
                },
            });
        for (int frame = 0; frame < 1000 && asked.Count == 0; frame++)
        {
            played.RunFrame(0.015);
        }

        asked.ShouldNotBeEmpty("the control: the played host predicts before the checkpoint");
        int checkpointTick = asked[^1].Tick;
        checkpointTick.ShouldBeLessThan(LastTick);
        using DemoHost resumed = DemoHost.FromCheckpoint(played.Checkpoint());
        asked.Clear();
        for (int frame = 0; frame < 1000 && resumed.PlaybackTick < LastTick; frame++)
        {
            resumed.RunFrame(0.015);
        }

        asked.ShouldNotBeEmpty();
        asked.ShouldAllBe(ask => ReferenceEquals(ask.List, resumed.Entities) && ask.Tick > checkpointTick);
    }

    /// <summary>
    /// `last_command_ack` is client state: a list built for a second `dem_datatables` keeps it, and `svc_ServerInfo`'s clear
    /// (engine.dll `0x1800a1be0`, *decompiled*: one 8-byte write at `+0x8c7c`) zeroes it with `command_ack`, so a later
    /// update whose packet names no acknowledgement moves it to 0, not to the one before the clear. That update is the
    /// full one again, in a packet whose prologue stops before the acknowledgement.
    /// </summary>
    [TestCase(AckThen.ASecondList, 7)]
    [TestCase(AckThen.AServerInfo, 0)]
    [TestCase(AckThen.AServerInfoAndAnUpdate, 0)]
    public void RunFrame_AnAcknowledgement_IsCarriedToANewListAndClearedByAServerInfo(AckThen then, int expected)
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfInterpolationFrames(
            0.015f,
            new SyntheticPlayer.InterpolationSnapshot(1, Updated: true, NoInterp: 0),
            new SyntheticPlayer.InterpolationSnapshot(2, Updated: true, NoInterp: 0));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        // Server info, datatables, a signon packet, the full update at tick 1, the delta at tick 2, the stop.
        commands.Select(command => (command.Type, command.Tick)).ToArray()[..5].ShouldBe(
            [(DemoCommandType.Packet, 0), (DemoCommandType.DataTables, 0), (DemoCommandType.Packet, 0), (DemoCommandType.Packet, 1), (DemoCommandType.Packet, 2)]);

        // Every synthetic packet names an acknowledgement of 0, so the server info's and the repeated update's are cut
        // off: they name none, and only the clear can move `command_ack` from 7.
        DemoCommand update = commands[3] with { Prologue = commands[3].Prologue[..RecordedView.SizeBytes] };
        byte[] prologue = new byte[RecordedView.SizeBytes + 8];
        commands[3].Prologue.Span.CopyTo(prologue);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(prologue.AsSpan(RecordedView.SizeBytes + 4), 7);
        commands[3] = commands[3] with { Prologue = prologue };
        DemoCommand serverInfo = commands[0] with { Prologue = commands[0].Prologue[..RecordedView.SizeBytes] };
        commands.RemoveAt(4);
        commands.Insert(4, then == AckThen.ASecondList ? commands[1] : serverInfo);
        if (then == AckThen.AServerInfoAndAnUpdate)
        {
            commands.Insert(5, update);
        }

        ClientEntityList? list = null;
        using DemoHost host = new(commands, SyntheticDemo.DefaultProtocol, TwoTicks, _ => list = new ClientEntityList(_ => false));

        host.RunFrame(0.05);

        list.ShouldNotBeNull().LastCommandAck.ShouldBe(expected);
    }

    /// <summary>
    /// `cmd->hasbeenpredicted` is on the command in the client's one usercmd ring (`prediction.cpp:1632`, `:1675`), which
    /// the demo player decodes each `dem_usercmd` into (`in_main.cpp:1313-1319`): so the list predicts into the host's
    /// ring, the first list and one built for a second `dem_datatables` alike. `gpGlobals->framecount` is a global too:
    /// a list built in the first frame starts at that frame's count, 1, not at 0, which a new weapon's
    /// `LastCritCheckFrame` also holds and so would skip that frame's crit check (`TfWeaponPrediction`). A frame that
    /// builds no list hands the existing one the new count.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_EveryList_TakesTheHostsUsercmdRingAndFrameCount(bool secondList)
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfInterpolationFrames(
            0.015f,
            new SyntheticPlayer.InterpolationSnapshot(1, Updated: true, NoInterp: 0),
            new SyntheticPlayer.InterpolationSnapshot(2, Updated: true, NoInterp: 0));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        commands[1].Type.ShouldBe(DemoCommandType.DataTables);
        if (secondList)
        {
            commands.Insert(4, commands[1]);
        }

        List<ClientEntityList> lists = [];
        using DemoHost host = new(commands, SyntheticDemo.DefaultProtocol, TwoTicks, _ =>
        {
            ClientEntityList list = new(_ => false);
            lists.Add(list);
            return list;
        });

        host.RunFrame(0.05);

        lists.Count.ShouldBe(secondList ? 2 : 1);
        lists.ShouldAllBe(list => ReferenceEquals(list.Input, host.Input) && list.FrameCount == 1);

        host.RunFrame(0.05);

        lists.Count.ShouldBe(secondList ? 2 : 1);
        lists[^1].FrameCount.ShouldBe(2);
    }

    /// <summary>What follows the acknowledged packet in <see cref="RunFrame_AnAcknowledgement_IsCarriedToANewListAndClearedByAServerInfo"/>.</summary>
    public enum AckThen
    {
        /// <summary>A second `dem_datatables`, and nothing after it.</summary>
        ASecondList,

        /// <summary>A second server info, and nothing after it.</summary>
        AServerInfo,

        /// <summary>A second server info, then the full update again, in a packet that names no acknowledgement.</summary>
        AServerInfoAndAnUpdate,
    }

    /// <summary>Where <see cref="RunFrame_AFixAngle_SetsHisRotationUnlessRelativeOrCleared"/> puts its fix.</summary>
    public enum FixAt
    {
        /// <summary>In a packet of its own before the delta at tick 2.</summary>
        BeforeHisDelta,

        /// <summary>After the server info, before `dem_datatables`.</summary>
        BeforeTheList,

        /// <summary>After the first `dem_datatables`, before a second one.</summary>
        BeforeASecondList,

        /// <summary>Before the server info.</summary>
        BeforeTheServerInfo,

        /// <summary>After `dem_datatables`, before a second server info: the clear with a list present.</summary>
        BeforeASecondServerInfo,
    }

    /// <summary>
    /// **A recorded `svc_SetPause` pauses the client** (B949): `CBaseClientState::ProcessSetPause` sets `m_bPaused`, which
    /// `cl.IsPaused()` (engine.dll `0x1800a47c0`) answers. `CL_ReadPackets` (`0x18008e4f0`) advances the client tick only
    /// while not paused, before it reads the frame's packets, so the frame that reads the pause still counts its tick and
    /// the frames after hold it. `InterpolateServerEntities` clears `s_bInterpolate` under `engine->IsPaused()`
    /// (`c_baseentity.cpp:3226-3229`) at render start, after the read, so from the frame that reads the pause every entity
    /// takes `MoveToLastReceivedPosition` (`:2845-2850`): its newest packet's origin, not the one two ticks late. The
    /// control, no pause, is <see cref="RunFrame_OneTickAFrame_DrawsEachPacketTwoTicksLate"/>'s.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_ARecordedPause_HoldsTheClientTickAndDrawsTheLastReceived(bool paused)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[6];
        for (int index = 0; index < frames.Length; index++)
        {
            frames[index] = (index + 1, 1001 + index, 1001 + index, index * 10f, true);
        }

        using DemoHost host = Host(SyntheticProp.DemoWithMotionAndPauses(paused ? [(3, true)] : [], frames), TwoTicks);
        List<(int ClientTick, float X)> drawn = [];

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            drawn.Add((host.ClientTick, host.Entities!.Get(Prop)!.Origin[0]));
        }

        drawn.ShouldBe(paused
            ? [(1001, 0f), (1002, 0f), (1003, 20f), (1003, 30f), (1003, 40f)]
            : [(1001, 0f), (1002, 0f), (1003, 0f), (1004, 10f), (1005, 20f)]);
    }

    /// <summary>
    /// **A recorded unpause resumes the client tick** (B949): `ProcessSetPause` clears `m_bPaused` as it set it, and the
    /// frame that reads the unpause has already held its tick (`CL_ReadPackets`, `0x18008e4f0`, advances before the read)
    /// but takes a frame time again (`GetFrameTime`, `0x1800a4040`, asks after it). Paused at 3, unpaused at 5.
    /// </summary>
    [Test]
    public void RunFrame_ARecordedUnpause_ResumesTheClientTickAndTheFrameTime()
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[8];
        for (int index = 0; index < frames.Length; index++)
        {
            frames[index] = (index + 1, 1001 + index, 1001 + index, index * 10f, true);
        }

        using DemoHost host = Host(SyntheticProp.DemoWithMotionAndPauses([(3, true), (5, false)], frames), TwoTicks);
        List<(int ClientTick, double FrameTicks)> drawn = [];

        for (int frame = 0; frame < 7; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            drawn.Add((host.ClientTick, Math.Round(host.FrameTime / host.IntervalPerTick, 3)));
        }

        drawn.ShouldBe([(1001, 1), (1002, 1), (1003, 0), (1003, 0), (1003, 1), (1004, 1), (1005, 1)]);
    }

    /// <summary>What follows the pause in <see cref="RunFrame_APauseThenAServerInfo_IsClearedButAListKeepsIt"/>.</summary>
    public enum PauseThen
    {
        /// <summary>Nothing.</summary>
        Nothing,

        /// <summary>A second `dem_datatables`: a new list, which the host hands the pause.</summary>
        ASecondList,

        /// <summary>A second server info, whose clear zeroes the pause.</summary>
        AServerInfo,
    }

    /// <summary>
    /// `m_bPaused` is client state (B949): a list built for a second `dem_datatables` is paused as the host is, and
    /// `svc_ServerInfo`'s clear (engine.dll `0x1800a1be0`, *decompiled*) calls `0x180067060` first, which writes 0 to
    /// `+0x1bc`, `m_bPaused`: after it the frame time is a tick again.
    /// </summary>
    [TestCase(PauseThen.Nothing, true, 0d)]
    [TestCase(PauseThen.ASecondList, true, 0d)]
    [TestCase(PauseThen.AServerInfo, false, 1d)]
    public void RunFrame_APauseThenAServerInfo_IsClearedButAListKeepsIt(PauseThen then, bool paused, double frameTicks)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[4];
        for (int index = 0; index < frames.Length; index++)
        {
            frames[index] = (index + 1, 1001 + index, 1001 + index, index * 10f, true);
        }

        List<DemoCommand> commands =
            [.. DemoCommandReader.Read(SyntheticProp.DemoWithMotionAndPauses([(2, true)], frames).AsMemory()[DemoHeader.SizeBytes..])];
        commands[1].Type.ShouldBe(DemoCommandType.DataTables);
        // The pause is a packet of its own after tick 2's.
        int afterPause = commands.FindLastIndex(command => command.Type == DemoCommandType.Packet && command.Tick == 2) + 1;
        afterPause.ShouldBeGreaterThan(0);
        if (then != PauseThen.Nothing)
        {
            commands.Insert(afterPause, then == PauseThen.ASecondList ? commands[1] : commands[0]);
        }

        List<ClientEntityList> lists = [];
        using DemoHost host = new(commands, SyntheticDemo.DefaultProtocol, TwoTicks, _ =>
        {
            ClientEntityList list = new(_ => false);
            lists.Add(list);
            return list;
        });

        for (int frame = 0; frame < 4; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        lists.Count.ShouldBe(then == PauseThen.ASecondList ? 2 : 1);
        (lists[^1].EnginePaused, Math.Round(host.FrameTime / host.IntervalPerTick, 3)).ShouldBe((paused, frameTicks));
    }

    /// <summary>
    /// **Paused, curtime leaves the remainder out** (B949): `_Host_RunFrame` sets `insimulation = IsPaused()`
    /// (`0x1801a6662`-`0x1801a6670`), so `CClientState::GetTime` (`0x1800a4320`) answers `GetClientTickCount() *
    /// interval` with no partial tick. Frames of a tick and a half leave half a tick over every other frame; the control
    /// draws it, the paused host drops it from the frame that reads the pause.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_ARecordedPause_DropsTheRemainderAndTheFrameTime(bool paused)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[10];
        for (int index = 0; index < frames.Length; index++)
        {
            frames[index] = (index + 1, 1001 + index, 1001 + index, index * 10f, true);
        }

        using DemoHost host = Host(SyntheticProp.DemoWithMotionAndPauses(paused ? [(2, true)] : [], frames), TwoTicks);
        List<(double Partial, double FrameTicks)> drawn = [];

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 1.5);
            drawn.Add((Math.Round((host.CurTime / host.IntervalPerTick) - host.ClientTick, 3), Math.Round(host.FrameTime / host.IntervalPerTick, 3)));
        }

        // `GetFrameTime` (`0x1800a4040`) answers 0 while paused: the frame time the client-side animation, the thinks and
        // the simulation advance by.
        drawn.ShouldBe(paused
            ? [(0.5, 1.5), (0, 0), (0, 0), (0, 0), (0, 0)]
            : [(0.5, 1.5), (0, 1.5), (0.5, 1.5), (0, 1.5), (0.5, 1.5)]);
    }

    /// <summary>
    /// **Paused, a player's update resets his history** (B949): `C_BasePlayer::PostDataUpdate` ends `if (
    /// engine->IsPaused() || bForceEFNoInterp ) ResetLatched();` (`c_baseplayer.cpp:957-961`), and `Reset` leaves three
    /// entries of the value just received (`interpolatedvar.h:740-751`). The pause is in tick 3's prelude, before its
    /// entities, so the updates at 3, 4 and 5 are read paused: the origin history is three copies of 40. The control keeps
    /// each packet's own X.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_APlayerUpdatedWhilePaused_ResetsHisHistory(bool paused)
    {
        using DemoHost host = Host(
            SyntheticPlayer.DemoOfAServerPause(
                0.015f, (1, 1001, 0f, null), (2, 1002, 10f, null), (3, 1003, 20f, paused ? true : null), (4, 1004, 30f, null), (5, 1005, 40f, null)),
            TwoTicks);

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        InterpolatedVar history = host.Entities!.Get(1).ShouldNotBeNull().OriginWatcher;
        float[] xs = [.. Enumerable.Range(0, history.Count).Select(index => history.ValuesAt(index)[0])];
        if (paused)
        {
            xs.ShouldBe([40f, 40f, 40f]);
        }
        else
        {
            xs[..3].ShouldBe([40f, 30f, 20f], "the control: newest first, one entry a packet");
        }
    }

    /// <summary>
    /// **Paused, a client-animated prop's cycle holds** (B949): `C_BaseAnimating::FrameAdvance` runs the cycle by `curtime
    /// - m_flAnimTime` (`c_baseanimating.cpp:5488-5491`), and a paused curtime does not move (see
    /// <see cref="RunFrame_ARecordedPause_DropsTheRemainderAndTheFrameTime"/>), so every frame after the pause draws the
    /// cycle the pause's own frame drew. The control runs on.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_ARecordedPause_HoldsAClientAnimatedCycle(bool paused)
    {
        using DemoHost host = Host(
            SyntheticProp.DemoWithFrameResetsAndPauses(
                paused ? [(3, true)] : [],
                Enumerable.Range(1, 8).ToDictionary(tick => tick, _ => 0),
                [.. Enumerable.Range(1, 8).Select(tick => (tick, 1000 + tick, (int?)null, (float?)tick, true))]),
            TwoTicks,
            new FixedFacts(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [SyntheticProp.ModelPath] = new([false], StaticProp: false, SequenceLoops: null) { SequenceDuration = (_, _) => 10f },
            }));
        List<float> cycles = [];

        for (int frame = 0; frame < 6; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            cycles.Add(host.Entities!.Get(Prop)!.Cycle[0]);
        }

        // The fixture's 10 a second over a tick of curtime is 0.15 of a cycle a frame, from the first frame's 0. The frame
        // that reads the pause still counted its tick, so curtime moved; the frames after it hold curtime and add none.
        cycles.ShouldBe(paused ? [0f, 0.15f, 0.3f, 0.3f, 0.3f, 0.3f] : [0f, 0.15f, 0.3f, 0.45f, 0.6f, 0.75f], 0.0001f);
    }

    [Test]
    public void RunFrame_TheFirstNetTick_SlamsTheClientTickToIt()
    {
        using DemoHost host = Host(Stepping(2), TwoTicks);

        host.RunFrame(host.IntervalPerTick);

        host.ClientTick.ShouldBe(1001);
        host.ServerTick.ShouldBe(1001);
    }

    [TestCase(10, 1003)]
    [TestCase(11, 1014)]
    public void RunFrame_AServerTickAhead_SlamsOnlyPastTheDriftLimit(int jump, int clientTick)
    {
        // The third packet's net_Tick runs `jump` ticks ahead of the client's 1003; the limit is
        // (int)(0.15 / interval + 0.5), 10 at 66.67 a second.
        (int, int, int?, float?, bool)[] frames =
        [
            (1, 1001, 1001, 0f, true),
            (2, 1002, 1002, 10f, true),
            (3, 1003 + jump, 1003, 20f, true),
        ];
        using DemoHost host = Host(SyntheticProp.DemoWithMotion(frames), TwoTicks);

        for (int frame = 0; frame < 3; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.ClientTick.ShouldBe(clientTick);
    }

    /// <summary>
    /// `gpGlobals->tickcount` is the last value written (B958): `CL_ReadPackets` writes the client tick before the read
    /// (`0x18008d1f0` in the imported build), `ProcessTick` the packet's `net_Tick` (finding 54), and `_Host_RunFrame`
    /// (`0x1801a4570`) writes nothing after the ticks before its `CL_RunPrediction`. So with a `net_Tick` ten ahead and no
    /// slam, the frame ends on the packet's tick, not the client's. The control: the client tick the read began at.
    /// </summary>
    [Test]
    public void RunFrame_ANetTickAheadWithoutASlam_LeavesTheTickCountAtThePacketsTick()
    {
        (int, int, int?, float?, bool)[] frames =
        [
            (1, 1001, 1001, 0f, true),
            (2, 1002, 1002, 10f, true),
            (3, 1013, 1003, 20f, true),
        ];
        using DemoHost host = Host(SyntheticProp.DemoWithMotion(frames), TwoTicks);

        for (int frame = 0; frame < 3; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        (host.ClientTick, host.TickCount).ShouldBe((1003, 1013));
    }

    /// <summary>
    /// The other two writers of `tickcount` (B958), each on a tick that reads no packet after a `net_Tick` ten ahead: unpaused,
    /// `CL_ReadPackets` writes the client tick it has just advanced to (`0x18008d1f0`, imported build); paused it neither
    /// advances nor writes, and the write `_Host_RunFrame` makes before each tick (`0x1801a4570`, imported build) leaves
    /// the held client tick. Either way the frame ends on the client tick, not the stale `net_Tick`.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void RunFrame_ATickWithNoPacketAfterANetTickAhead_LeavesTheTickCountAtTheClientTick(bool paused)
    {
        (int, int, int?, float?, bool)[] frames =
        [
            (1, 1001, 1001, 0f, true),
            (2, 1002, 1002, 10f, true),
            (3, 1013, 1003, 20f, true),
            (5, 1005, 1005, 40f, true),
        ];
        using DemoHost host = Host(SyntheticProp.DemoWithMotionAndPauses(paused ? [(3, true)] : [], frames), TwoTicks);

        for (int frame = 0; frame < 4; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        int clientTick = paused ? 1003 : 1004;
        (host.ClientTick, host.TickCount).ShouldBe((clientTick, clientTick));
    }

    [Test]
    public void RunFrame_ShorterThanATick_ReadsNothingAndDrawsBetweenTwoPackets()
    {
        // Five packets, so playback is still running (no `dem_stop` read) when the short frame comes.
        using DemoHost host = Host(Stepping(5), TwoTicks);
        host.RunFrame(host.IntervalPerTick);
        host.RunFrame(host.IntervalPerTick);
        host.RunFrame(host.IntervalPerTick);
        host.Stopped.ShouldBeFalse();
        int clientTick = host.ClientTick;

        host.RunFrame(host.IntervalPerTick / 2);

        // Client tick 1003 and a half, two ticks behind: between the packets of 1001 (0) and 1002 (10).
        host.ClientTick.ShouldBe(clientTick);
        host.Entities!.Get(Prop)!.Origin[0].ShouldBeInRange(0.01f, 9.99f);
    }

    /// <summary>
    /// **The fence against the engine model** (D283 step 3e): the sweep's generated demos (clock steps inside and past the
    /// drift limit, `sv_client_*_interp_ratio` changes, re-sends stamped below their predecessor, listings every 2, 4 or
    /// 12 ticks), one frame a tick at Valve's default `cl_interp`: the origin, cycle and bone controller the host draws on
    /// every frame, as one hash.
    /// </summary>
    /// <remarks>
    /// The hash is of values that were each compared with a reference model of `interpolatedvar.h` and found within a
    /// ten-thousandth (`EngineInterpolationModel`, at commit `0e0b588a5`, which took its latches from the old demo and
    /// went with it). It says only that something moved: `docs/findings/118` step 3e says how to compare again.
    /// </remarks>
    [Test]
    public void RunFrame_GeneratedSeeds_DrawWhatTheEngineModelDrew()
    {
        int drawn = 0;
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        for (int seed = 0; seed < 40; seed++)
        {
            byte[] demo = SweptTrack.Generate(new Random(seed), extended: false, out int last);
            using DemoHost host = Host(demo, new ClientInterp(), SweptTrack.Facts);

            while (!host.Stopped)
            {
                host.RunFrame(host.IntervalPerTick);
                if (host.PlaybackTick > last || host.Entities?.Get(SyntheticAnimatingProp.EntityIndex) is not { } entity)
                {
                    continue;
                }

                // The renderer's bone setup for the drawn prop (`MaintainSequenceTransitions`, `c_baseanimating.cpp:1835`).
                entity.MaintainSequenceTransitions();
                drawn++;
                hash.AppendData(MemoryMarshal.AsBytes<float>([entity.Origin[0], entity.Cycle[0], entity.EncodedControllers[0]]));
            }
        }

        (drawn, Convert.ToHexString(hash.GetHashAndReset()))
            .ShouldBe((8008, "4C3B53F7A9C9275EF9F24F20689F811BBE99F0DA234254596E822244ACA2DB9C"));
    }

    /// <summary>
    /// `SCR_UpdateScreen` runs `CDemoPlayer::InterpolateViewpoint` every rendered frame before `FRAME_RENDER_START`, and
    /// its `SetLocalViewAngles` is the local player's `pl.v_angle` (finding 68), which his anim state reads: each frame's
    /// `LocalViewAngles` are what a demo player asked at that frame's drawn tick answered, held where it answers nothing.
    /// The recorded yaw turns two degrees a tick and the frames are two thirds of a tick, so the answers move between
    /// packets.
    /// </summary>
    [Test]
    public void RunFrame_APovDemo_HandsTheLocalPlayerTheInterpolatedViewpoint()
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, localYawPerTick: 2f);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            Viewpoints(demo));
        DemoPlayer control = Viewpoints(demo);
        List<float> seen = [];
        List<float> expected = [];
        float held = 0f;

        // The packets are ticks 100 to 110, so 180 frames of two thirds of a tick play past them.
        for (int frame = 0; frame < 180; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 2f / 3f);
            held = control.InterpolateViewpoint(host.DrawnTick)?.LocalAngles.Yaw ?? held;
            if (host.Entities is { } list)
            {
                expected.Add(held);
                seen.Add(list.LocalViewAngles.Yaw);
            }
        }

        (seen.SequenceEqual(expected), expected.Distinct().Count() > 10).ShouldBe((true, true), string.Join(' ', seen));
    }

    /// <summary>
    /// `InterpolateViewpoint`'s `SetViewOrigin` resets the local player's origin history to the view every frame before
    /// `FRAME_RENDER_START` (`prediction.cpp:1837-1847`; engine.dll `0x180072180`, B862), so the interpolation that follows
    /// draws him exactly at the frame's view origin, which moves between packets. The recorder runs four units a tick, the
    /// frames are two thirds of a tick.
    /// </summary>
    [Test]
    public void RunFrame_APovDemo_DrawsTheRecorderAtTheFramesViewOrigin()
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            Viewpoints(demo));
        DemoPlayer control = Viewpoints(demo);
        List<float> seen = [];
        List<float> expected = [];

        for (int frame = 0; frame < 180; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 2f / 3f);
            if (control.InterpolateViewpoint(host.DrawnTick) is { } view && host.Entities?.Get(1) is { } recorder)
            {
                expected.Add(view.Origin.X);
                seen.Add(recorder.Origin[0]);
            }
        }

        (seen.SequenceEqual(expected), expected.Distinct().Count() > 10).ShouldBe((true, true), string.Join(' ', seen));
    }

    /// <summary>
    /// A player's `GetAbsAngles()` reach the scene (B1265): the recorder's are the frame's view angles, which `C_BasePlayer::SetViewAngles` writes as
    /// his local ones (`c_baseplayer.cpp:706-710`), and the bystander's stay zero, since no `m_angRotation` is sent for a player (`tf_player.cpp:773`).
    /// </summary>
    [Test]
    public void PlayersInto_APovDemo_CarriesTheRecordersViewAsHisAnglesAndNobodyElses()
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, localYawPerTick: 2f);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            Viewpoints(demo));
        List<ScenePlayer> players = [];
        HashSet<float> views = [];

        for (int frame = 0; frame < 180; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 2f / 3f);
            host.PlayersInto(players);
            foreach (ScenePlayer player in players)
            {
                bool recorder = player.EntityIndex == 1;
                if (recorder && host.Viewpoint is { } view)
                {
                    views.Add(view.Angles.Yaw);
                    player.AbsAngles.ShouldBe(view.Angles);
                }
                else if (!recorder)
                {
                    player.AbsAngles.ShouldBe((0f, 0f, 0f));
                }
            }
        }

        views.ShouldContain(yaw => MathF.Abs(yaw) > 1f, "the control: he looks somewhere");
    }

    /// <summary>
    /// The camera reads what the frame's one `InterpolateViewpoint` set (finding 68), the client having one `demoplayer`:
    /// each frame's <see cref="DemoHost.Viewpoint"/> is a control demo player's answer at that frame's drawn tick.
    /// </summary>
    [Test]
    public void RunFrame_APovDemo_KeepsTheFramesViewpointForTheCamera()
    {
        byte[] demo = SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, localYawPerTick: 2f);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            Viewpoints(demo));
        DemoPlayer control = Viewpoints(demo);
        List<RecordedView?> seen = [];
        List<RecordedView?> expected = [];

        for (int frame = 0; frame < 180; frame++)
        {
            host.RunFrame(host.IntervalPerTick * 2f / 3f);
            expected.Add(control.InterpolateViewpoint(host.DrawnTick));
            seen.Add(host.Viewpoint);
        }

        (seen.SequenceEqual(expected), expected.Distinct().Count() > 10).ShouldBe((true, true));
    }

    /// <summary>A demo player of the demo's recorded views, as the host's own.</summary>
    private static DemoPlayer Viewpoints(byte[] demo)
    {
        DemoPreRead read = DemoPreRead.Read(demo);
        return new DemoPlayer(read, read.Interpolation(TwoTicks));
    }

    /// <summary>
    /// `CClientState::ProcessEntityMessage` hands the message to the entity at its index, and `C_RopeKeyframe::ReceiveMessage`
    /// takes it as the impulse only when the class id is the rope's own (`c_rope.cpp:2082-2095`, B478): so the host records
    /// the rope's, at the tick its packet arrived, and neither the message for another class id nor one for an index the
    /// client holds nothing at.
    /// </summary>
    [Test]
    public void RunFrame_ARopesSetForceMessage_IsItsImpulseOnTheHost()
    {
        const int Rope = 40;
        int ropeClass = SyntheticEffects.Schema().ServerClasses
            .First(entry => string.Equals(entry.ClassName, RopeImpulseFeed.RopeClassName, StringComparison.Ordinal)).Id;
        byte[] built = SyntheticEffects.Demo(
            [new(Rope, RopeImpulseFeed.RopeClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal))], [], [], []);
        List<DemoCommand> commands =
            [.. DemoCommandReader.Read(built.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            20,
            Force(Rope, ropeClass, 1.5f, -2f, 40f),
            Force(Rope, ropeClass + 1, 9f, 9f, 9f),
            Force(Rope + 1, ropeClass, 7f, 7f, 7f)));

        using DemoHost host = SyntheticEffects.Played(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]));

        host.RopeImpulses.All.ShouldBe([new SceneRopeImpulse(20, Rope, (1.5f, -2f, 40f))]);

        static EntityMessage Force(int entity, int classId, float x, float y, float z)
        {
            byte[] body = new byte[12];
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(0), x);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(4), y);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(8), z);
            return new EntityMessage(entity, classId, 96, body);
        }
    }

    /// <summary>
    /// `C_RopeKeyframe::ShouldDraw` (`c_rope.cpp:1475-1484`) asks for `ROPE_SIMULATE` and never for a model, which a rope has none of; what
    /// it draws with is the material `m_iRopeMaterialModelIndex` names (`:1294-1309`; B1104).
    /// </summary>
    [TestCase(8, true)]
    [TestCase(0, false)]
    public void PropsInto_ARope_IsDrawnWhenItSimulates(int flags, bool drawn)
    {
        using DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo(
            [
                new(40, RopeImpulseFeed.RopeClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["DT_RopeKeyframe.m_vecOrigin"] = PropertyValue.FromVector(10f, 20f, 30f),
                    ["DT_RopeKeyframe.m_nSegments"] = PropertyValue.FromInt(10),
                    ["DT_RopeKeyframe.m_RopeFlags"] = PropertyValue.FromInt(flags),
                    ["DT_RopeKeyframe.m_iRopeMaterialModelIndex"] = PropertyValue.FromInt(4),
                }),
            ],
            [],
            [],
            []));
        List<SceneProp> props = [];

        host.PropsInto(props);

        props.Where(static prop => prop.Pose.Rope is { Segments: 10 }).Select(static prop => prop.ModelPath)
            .ShouldBe(drawn ? ["cable/cable.vmt"] : []);
        host.Entities.ShouldNotBeNull().Get(40).ShouldNotBeNull("the control: the client holds it either way");
    }

    /// <summary>
    /// `if ( m_hLightingOrigin ) pInfo->pLightingOrigin = &amp;( m_hLightingOrigin->GetAbsOrigin() )` (`c_baseanimating.cpp:3307-3310`, B272): where the
    /// entity it names stands, moved or not; none for no handle and for one whose serial is another's.
    /// </summary>
    [TestCase(41, 41, false, 700f)]
    [TestCase(41, 41, true, 900f)]
    [TestCase(41, 40, false, null)]
    [TestCase(null, 0, false, null)]
    public void PropAt_AnEntityLitAtAnother_NamesWhereThatOneStands(int? lit, int serial, bool moves, float? x)
    {
        Dictionary<string, PropertyValue> model = new(StringComparer.Ordinal)
        {
            ["DT_BaseObject.m_vecOrigin"] = PropertyValue.FromVector(10f, 20f, 30f),
            ["m_hLightingOrigin"] = PropertyValue.FromInt(lit is { } slot ? slot | (serial << 11) : EntityState.NoHandle),
        };
        static Dictionary<string, PropertyValue> At(float to) =>
            new(StringComparer.Ordinal) { ["DT_BaseDoor.m_vecOrigin"] = PropertyValue.FromVector(to, 5f, 6f) };

        using DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo(
            [new(40, SyntheticEffects.SolidClass, model), new(41, SyntheticEffects.DoorClass, At(700f))],
            [], [], moves ? [new(30, 41, At(900f))] : []));

        host.PropAt(40).ShouldNotBeNull().LightingOrigin.ShouldBe(x is { } there ? (there, 5f, 6f) : null);
        host.PropAt(41).ShouldNotBeNull().LightingOrigin.ShouldBeNull("the control: the other is lit at itself");

        // Moved between two packets, as interpolation does: the prop kept from the last frame would still have its old light.
        host.Entities.ShouldNotBeNull().Get(41).ShouldNotBeNull().Origin[0] = 950f;
        host.PropAt(40).ShouldNotBeNull().LightingOrigin.ShouldBe(x is null ? null : (950f, 5f, 6f));
    }

    /// <summary>
    /// A blast carries the local player's team as it fires: `TFExplosionCallback` asks `C_TFPlayer::GetLocalTFPlayer()` for
    /// it when the event fires (`tf_fx_explosions.cpp:136-143`), so a team switch between two blasts gives each its own.
    /// The control: a recording whose local player (slot 0, entity 1) was never sent has no team to give. A SourceTV
    /// recording is not that control: its local player is the SourceTV client's own, on team 1.
    /// </summary>
    [Test]
    public void RunFrame_ABlastAfterATeamSwitch_CarriesTheLocalTeamAsItFired()
    {
        Dictionary<string, PropertyValue> blue = new(StringComparer.Ordinal) { ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(3) };
        IReadOnlyDictionary<string, PropertyValue> red = SyntheticEffects.Standing(0f, 0f, 0f, 2);

        using DemoHost pov = SyntheticEffects.Played(SyntheticEffects.PointOfViewDemo(
            [new(1, SyntheticEffects.PlayerClass, red)], [new(30, 1, blue)], Blast(20), Blast(40)));
        using DemoHost absent = SyntheticEffects.Played(SyntheticEffects.PointOfViewDemo(
            [new(2, SyntheticEffects.PlayerClass, red)], [], Blast(20)));

        pov.Effects.Explosions.All.Select(blast => blast.LocalTeam).ShouldBe([2, 3]);
        absent.Effects.Explosions.All.Select(blast => blast.LocalTeam).ShouldBe([(int?)null], "the control: no local player entity");

        static SyntheticEffects.Effect Blast(int tick) => new(
            tick,
            ExplosionFeed.EventClassName,
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iWeaponID"] = PropertyValue.FromInt(20) });
    }

    /// <summary>
    /// A blast carries the playback tick of the frame that fired it, where `TFExplosionCallback` emits its sound from
    /// `CL_FireEvents` (`tf_fx_explosions.cpp:162-163`): the tick the host's own clock read on that frame, carried, and never
    /// before the blast's stamp.
    /// </summary>
    [Test]
    public void RunFrame_ABlast_CarriesTheTickOfTheFrameThatFiredIt()
    {
        List<int> firedOn = [];

        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.PointOfViewDemo([new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))], [], Blast(20), Blast(40)),
            played =>
            {
                while (firedOn.Count < played.Effects.Explosions.All.Count)
                {
                    firedOn.Add(played.PlaybackTick);
                }
            });

        host.Effects.Explosions.All.Select(blast => blast.FrameTick).ShouldBe(firedOn);
        host.Effects.Explosions.All.ShouldAllBe(blast => blast.FrameTick >= blast.Tick, "the control: no frame fires a blast before its stamp");

        static SyntheticEffects.Effect Blast(int tick) => new(
            tick,
            ExplosionFeed.EventClassName,
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iWeaponID"] = PropertyValue.FromInt(20) });
    }

    /// <summary>
    /// **The owner's deletion stops its particle effects** (finding 118): an entity's own `"ParticleEffect"` lives in its
    /// `ParticleProp()`, which goes with it, so the host writes the stop when it deletes the owner. The control: an effect
    /// on an entity never deleted is never stopped. The packet's deletion list deletes the same (`ReadDeletions`, engine.dll x64
    /// `0x1800a3620`, B997), and the client's entity goes; one that only leaves stays.
    /// </summary>
    [TestCase(EntityUpdateType.Delete, false, true)]
    [TestCase(EntityUpdateType.Leave, true, true)]
    [TestCase(EntityUpdateType.Leave, false, false)]
    public void RunFrame_AnOwnedEffectsOwner_StopsItOnlyWhenDeleted(EntityUpdateType update, bool listed, bool gone)
    {
        const int Owner = 40;
        const int Kept = 41;
        Dictionary<string, PropertyValue> none = new(StringComparer.Ordinal);
        byte[] built = SyntheticEffects.Demo(
            [new(Owner, SyntheticEffects.WeaponClass, none), new(Kept, SyntheticEffects.WeaponClass, none)],
            ["ParticleEffect"],
            [],
            [new(50, Owner, none, update, listed)],
            Owned(20, Owner),
            Owned(21, Kept));

        using DemoHost host = SyntheticEffects.Played(built);

        host.Effects.Dispatches.Stops.ShouldBe([gone ? 50 : null, null]);
        (host.Entities!.Get(Owner) is null).ShouldBe(gone);
        host.Entities.Get(Kept).ShouldNotBeNull();

        static SyntheticEffects.Effect Owned(int tick, int entity) => new(
            tick,
            EffectDispatchFeed.EventClassName,
            new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_iEffectName"] = PropertyValue.FromInt(0),
                ["m_fFlags"] = PropertyValue.FromInt(1),
                ["entindex"] = PropertyValue.FromInt(entity),
            });
    }
}
