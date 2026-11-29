using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.VisionScript;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The view-time half of `ValidateModelIndex` and of a TF weapon's translation (B873 review 6, items 2-3): the watcher's
/// `tf_spectate_pyrovision` read per frame, the value each update was PLAYED with, and the playback's renders over the
/// recording's inputs (review 12d).
/// </summary>
public sealed class VisionFrameTests
{
    private const string PlainModel = "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl";

    private const string PyroModel = "models/weapons/c_models/c_rainblower/c_rainblower.mdl";

    /// <summary>
    /// **A signon command is read before the first frame, whatever tick its writer stamped** (B873 review 12, item 12):
    /// `CDemoPlayer::StartPlayback` reads the signon section before playback's first tick. z1800's signon commands carry
    /// 70718, past its last packet (57549); noted at that tick, every later command was clamped to it, so no frame ever
    /// read past the signon and its local spectator was never applied (every event 0 under `tf_spectate_pyrovision`). The
    /// demo's first packet, made a signon stamped past the last packet: the last tick reads every command, the first
    /// packet's tick reads the signon, the fixture's opening empty full snapshot (`SyntheticDemo.From`, B880 review 13b)
    /// and its first entity packet, all at tick 0, and the tick before it the signon alone. Rebuilt as recorded, so no
    /// second opening snapshot is added.
    /// </summary>
    [Test]
    public void ReadsThrough_ASignonStampedPastTheLastPacket_IsReadBeforeTheFirstFrame()
    {
        byte[] plain = SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo([new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))], [], [], []));
        DemoCommand[] commands = [.. DemoCommandReader.Read(System.MemoryExtensions.AsMemory(plain, DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        int first = System.Array.FindIndex(commands, command => command.Type == DemoCommandType.Packet);
        int firstPacket = commands.Skip(first + 1).First(command => command.Type == DemoCommandType.Packet).Tick;
        commands[first] = commands[first] with { Type = DemoCommandType.Signon, Tick = 1_000_000 };
        LocalVisionHistory history = DemoTimeline.Build(SyntheticDemo.AsRecorded(SyntheticDemo.DefaultProtocol, commands)).LocalVision;

        (history.ReadsThrough(int.MaxValue - 1), history.ReadsThrough(firstPacket), history.ReadsThrough(firstPacket - 1))
            .ShouldBe((history.Reads, 3, 1));
    }

    /// <summary>
    /// **A signon is read before every packet, or just after the last for a late one** (B843; B873 review 13, items 8 and
    /// 11): z1800's signon carries 70718 against a last packet at 57549. Before any packet it reads at
    /// <see cref="int.MinValue"/>; after packet 57549, at 57550. Sonnet: the late branch mutated to
    /// <see cref="int.MinValue"/> survived every test. The batch grid reads `EntityStateTable.ReadAt`, the clock's and the
    /// convar history's one rule (B873 review 14, item 10); a packet's own tick is `EntityStateTableTests`'.
    /// </summary>
    /// <param name="lastPacketTick">The last packet read before it, or null for none.</param>
    /// <param name="expected">The tick it is read at.</param>
    [TestCase(null, int.MinValue)]
    [TestCase(57549, 57550)]
    public void ReadAt_ASignonAgainstTheLastPacket_IsReadAfterIt(int? lastPacketTick, int expected)
    {
        EntityStateTable table = new(Tf2DemoSalvage.Core.Schema.EntityBaselines.None);

        if (lastPacketTick is { } last)
        {
            table.NotePacket(last);
        }

        table.ReadAt(DemoCommandType.Signon, 70718).ShouldBe(expected);
    }

    /// <summary>
    /// **An update keeps the value it was played with** (`c_tf_player.cpp:153-160`, `:8112-8131`): a console change runs
    /// `CalculateVisionUsingCurrentFlags`, which re-validates wearables only, so a weapon translated at an update before the
    /// change keeps that translation and one after takes the new. Frames drawing 10, 20 (the change) and 30, observed with
    /// the tick each had READ through (review 7, item 7): 0, 10, 20 — the frame that read through 10 plays the updates
    /// after 10.
    /// </summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <param name="expected">The value it was played with.</param>
    [TestCase(5, false)]
    [TestCase(10, false)]
    [TestCase(15, true)]
    [TestCase(25, true)]
    public void PlayedWith_AChangeMidPlayback_SplitsTheUpdatesAtTheFramesReadTick(int updateTick, bool expected)
    {
        ConVarPlayback playback = new();

        // One command a tick: a frame read through tick t has read t commands, and an update at tick t is read t.
        playback.Observe(0d, false, readBefore: 0);
        playback.Observe(10d, true, readBefore: 10);
        playback.Observe(20d, true, readBefore: 20);

        playback.PlayedWith(updateTick).ShouldBe(expected);
    }

    /// <summary>
    /// **A seek backwards replays every update with the value then**, as a demo rewind does: the record starts again. The
    /// control is the same frames with no seek, where the update at 15 kept the old value.
    /// </summary>
    /// <param name="seeksBack">Whether the last frame seeks back to tick 2.</param>
    /// <param name="expected">The value the update at 15 was played with.</param>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void PlayedWith_ASeekBackwards_ReplaysWithTheValueNow(bool seeksBack, bool expected)
    {
        ConVarPlayback playback = new();

        playback.Observe(0d, false, readBefore: 0);
        playback.Observe(20d, false, readBefore: 20);
        playback.Observe(seeksBack ? 2d : 30d, true, readBefore: seeksBack ? 2 : 30);

        playback.PlayedWith(15).ShouldBe(expected);
    }

    /// <summary>`ConVar::GetBool()` is `!!GetInt()` of the value's `atof` (review 6, item 10).</summary>
    /// <param name="value">The cvar's string.</param>
    /// <param name="expected">Whether it reads as true.</param>
    [TestCase("1", true)]
    [TestCase("1abc", true)]
    [TestCase("0.5", false)]
    [TestCase("2.5", true)]
    [TestCase(" -1", true)]
    [TestCase("abc", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsTrue_ACvarString_ReadsAsAtofTruncated(string? value, bool expected) =>
        LocalVisionHistory.IsTrue(value).ShouldBe(expected);

    /// <summary>
    /// **A local spectator's flags take the cvar of the frame; a player's never do** (`c_tf_player.cpp:8080-8087`), and the
    /// weapon check returns the forced flags first (`:8048-8051`).
    /// </summary>
    /// <param name="spectator">Whether the local player is on `TEAM_SPECTATOR`.</param>
    /// <param name="forced">The freeze cam's forced flags.</param>
    /// <param name="expectedVision">`g_nLocalPlayerVisionFlags` with the cvar on.</param>
    /// <param name="expectedWeapon">The weapons' flags with the cvar on.</param>
    [TestCase(true, 0, VisionModels.PyroFlag, VisionModels.PyroFlag)]
    [TestCase(false, 0, 0, 0)]
    [TestCase(true, VisionModels.HalloweenFlag, VisionModels.PyroFlag, VisionModels.HalloweenFlag)]
    public void With_TheCvarOn_ReachesOnlyASpectatorsUnforcedFlags(bool spectator, int forced, int expectedVision, int expectedWeapon) =>
        new LocalVisionFlags(0, spectator, forced).With(spectatePyrovision: true).ShouldBe((expectedVision, expectedWeapon));

    /// <summary>
    /// **A TF weapon's translation uses the flags of the render that played its update** (review 6, item 3); a wearable's,
    /// this frame's. A local spectator; the cvar turned on at the frame drawing 20: a weapon updated at 10 keeps the plain
    /// model, one updated at 25 takes the Rainblower, and a wearable — no update — takes it now.
    /// </summary>
    /// <param name="updatedAt">The weapon's update, or null for a per-draw choice.</param>
    /// <param name="expected">The model drawn at tick 30.</param>
    [TestCase(10, PlainModel)]
    [TestCase(25, PyroModel)]
    [TestCase(null, PyroModel)]
    public void Resolve_AWeaponTranslatedAtAnUpdate_TakesTheValueItWasPlayedWith(int? updatedAt, string expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local, team: 1)).Through(2, 30);
        ConVarPlayback playback = new();
        script.History.FrameAt(0d, 10d, false, playback);
        script.History.FrameAt(10d, 20d, true, playback);
        VisionFrame frame = script.History.FrameAt(20d, 30d, true, playback);
        VisionUpdate? update = updatedAt is { } at ? new VisionUpdate(at, at) : null;

        frame.Resolve(PyroModel, new VisionModels(null, null, null, null, PlainModel, PyroModel, update), parachuteActive: false)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **A weapon draws with the flags its update's render USED** (B873 review 7, item 1; `cdll_client_int.cpp:2151`,
    /// `:2194`): goggles registered by the `OnDataChanged`s of the render that read 10, which computed before them, so the
    /// weapon updated at 10 keeps the plain flamethrower; the frame after has Pyrovision, which a per-draw choice takes.
    /// </summary>
    /// <param name="weapon">Whether the choice is a TF weapon's update rather than a per-draw one.</param>
    /// <param name="expected">The model drawn at tick 15.</param>
    [TestCase(true, PlainModel)]
    [TestCase(false, PyroModel)]
    public void Resolve_AWeaponUpdatedInThePacketItsProviderArrives_KeepsTheReceivingFlags(bool weapon, string expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Through(11, 15);
        ConVarPlayback playback = new();
        script.History.FrameAt(9d, 10d, false, playback);
        VisionFrame frame = script.History.FrameAt(10d, 15d, false, playback);
        VisionUpdate? update = weapon ? new VisionUpdate(10, 10) : null;

        frame.Resolve(PlainModel, new VisionModels(null, null, null, null, PlainModel, PyroModel, update), parachuteActive: false)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **A weapon's update translates with the flags of the RENDER that played it** (B873 review 12, item 5, Fable): goggles
    /// at 10, the weapon updates at 11. A frame that had read through 9 reads both and renders once before either's
    /// `OnDataChanged`s — no Pyrovision — so the weapon keeps the plain model, here and on the frame after. Control: the
    /// frame drawing 10 rendered and ran 10's `OnDataChanged`s first, so the render reading 11 has Pyro.
    /// </summary>
    /// <param name="frameRead">The tick the frame drawing 11 had read through.</param>
    /// <param name="expected">The model drawn at 11 and at 12.</param>
    [TestCase(9d, PlainModel)]
    [TestCase(10d, PyroModel)]
    public void Resolve_AWeaponUpdatedInAFrameReadingTheGogglesPacketToo_TakesTheFramesFlags(double frameRead, string expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Through(11, 12);
        ConVarPlayback playback = new();
        VisionModels weapon = new(null, null, null, null, PlainModel, PyroModel, new VisionUpdate(11, 11));

        string[] drawn =
        [
            script.History.FrameAt(frameRead, 11d, false, playback).Resolve(PlainModel, weapon, parachuteActive: false),
            script.History.FrameAt(11d, 12d, false, playback).Resolve(PlainModel, weapon, parachuteActive: false),
        ];

        drawn.ShouldBe([expected, expected]);
    }

    /// <summary>
    /// **The render that reads packet T computes before T's `OnDataChanged`s; every render after, after them** (review 7,
    /// item 9c; `cdll_client_int.cpp:2151`, `:2194`). Goggles register at 10. A frame that had read through 9 and draws 10
    /// read packet 10; one that had read through 10 did not. **A frame that reads 10 AND 11** — a slow frame, or a jump,
    /// whose one read loop reads every command here — computes once before both, so 0.
    /// </summary>
    /// <param name="frameRead">The tick the frame had read through.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="expected">`g_nLocalPlayerVisionFlags`.</param>
    [TestCase(9d, 10d, 0)]
    [TestCase(9.5d, 10.4d, 0)]
    [TestCase(10d, 10.5d, VisionModels.PyroFlag)]
    [TestCase(10d, 11d, VisionModels.PyroFlag)]
    [TestCase(double.NegativeInfinity, 12d, 0)]
    [TestCase(9d, 11d, 0)]
    [TestCase(11d, 12d, VisionModels.PyroFlag)]
    [TestCase(-1d, 5d, 0)]
    public void FrameAt_ARegisteringPacket_IsSeenOnlyByTheRendersAfterItsOwn(double frameRead, double tick, int expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Through(11, 12);

        script.History.FrameAt(frameRead, tick, false, new ConVarPlayback()).Vision.ShouldBe(expected);
    }

    /// <summary>
    /// **The engine's skip grid** (B873 review 10, item 3; `CDemoPlayer::ReadPacket` NULL at its 100th call, engine.dll
    /// `0x1800741e0`): a read loop takes 99 `Packet` or `Signon` commands, counted from the file's first. The fixture's
    /// opening empty full snapshot at 0 (`SyntheticDemo.From`, B880 review 13b), a signon, and packets at 1-150: the first
    /// loop ends at the 99th command, packet 97, and the second does not end before 150. Red with the signon not counted
    /// (98), with 100 a loop (98), or with the builder not noting reads (negative infinity).
    /// </summary>
    /// <param name="tick">A tick the skip reads.</param>
    /// <param name="expected">The last tick of the loop before its loop.</param>
    [TestCase(150d, 97d)]
    [TestCase(98d, 97d)]
    [TestCase(97d, double.NegativeInfinity)]
    public void SkipReadBefore_ASignonAnd150Packets_EndsTheFirstLoopAtThe99thCommand(double tick, double expected)
    {
        DemoCommand signon = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0) with { Type = DemoCommandType.Signon };
        DemoCommand[] commands = [SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])), signon, .. Enumerable.Range(1, 150).Select(at => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, at))];

        DemoTimeline timeline = DemoTimeline.Build(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, commands));

        timeline.LocalVision.SkipReadBefore(tick).ShouldBe(expected);
    }

    /// <summary>
    /// **A jump renders once a read loop, and a skip's event finds the render before its loop** (B873 review 10, item 3;
    /// `cdll_client_int.cpp:2151`). Loops end at 10 and 11; packet 10 (the 99th command) carries goggles. A jump drawing 12
    /// rendered after each loop: the third render follows the first loop's `OnDataChanged`s, Pyro. An event at 10 is in
    /// the first loop, whose render before is the loading plaque's, which on a first open has no player: 0 (review 12, item
    /// 8). One at 11 found the first loop's render, before the goggles' `OnDataChanged`: 0. One at 12, the second's: Pyro.
    /// </summary>
    /// <param name="eventTick">The event's tick.</param>
    /// <param name="expected">The flags it found.</param>
    [TestCase(10d, 0)]
    [TestCase(11d, 0)]
    [TestCase(12d, VisionModels.PyroFlag)]
    public void HeardInSkip_EventsInThreeLoops_FindTheRenderBeforeTheirLoop(double eventTick, int? expected)
    {
        LocalVisionHistory history = WithLoopsEndingAt10And11().History;
        ConVarPlayback playback = new();

        (history.FrameAt(double.NegativeInfinity, 12d, false, playback).Vision, history.HeardInSkip(history.ReadsThrough(eventTick), null, null, playback)?.Vision)
            .ShouldBe((VisionModels.PyroFlag, expected));
    }

    /// <summary>
    /// **A skip's first loop hears the render before the skip** (B873 review 12, item 8): a reload's loading plaque renders
    /// twice before going dark (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`), after the last frame's `OnDataChanged`s
    /// (`cdll_client_int.cpp:2194`), over the state the viewer left; a first open's plaque has no local player, so 0
    /// (`cdll_util.cpp:95-97`); a forward skip's is the frame drawn before it, the caller's (null). The viewer drew 10, which
    /// read the goggles, then 10.5, which ran their `OnDataChanged`s — so the plaque computes Pyro.
    /// </summary>
    /// <param name="from">A forward skip's position, or null for one from the file's start.</param>
    /// <param name="reloadedFrom">The tick drawn before a reload; null for a first open.</param>
    /// <param name="expected">The flags the event found; null for the caller's.</param>
    [TestCase(null, null, 0)]
    [TestCase(null, 10, VisionModels.PyroFlag)]
    [TestCase(5, null, null)]
    public void HeardInSkip_AnEventInTheFirstLoop_HearsTheRenderBeforeTheSkip(int? from, int? reloadedFrom, int? expected)
    {
        LocalVisionHistory history = WithLoopsEndingAt10And11().History;
        ConVarPlayback playback = new();

        if (reloadedFrom is not null)
        {
            history.FrameAt(9d, 10d, false, playback);
            history.FrameAt(10d, 10.5d, false, playback);
            history.FrameAt(double.NegativeInfinity, 12d, false, playback);
        }

        int? heard = history.HeardInSkip(history.ReadsThrough(10), from, reloadedFrom, playback)?.Vision;

        heard.ShouldBe(expected);
    }

    /// <summary>
    /// **A forward skip counts its loops from its position** (B873 review 11, item 5): `demo_gototick` forward does not
    /// reload, and `ReadPacket`'s counter starts at 0 there. One command a tick at 1-150, the holiday on from 60 (a packet
    /// effect, seen by the render that reads it). From 50, an event at 100 is in the skip's first loop (commands 51-149),
    /// whose render before is the frame drawn before the jump: null, for the caller to take; one at 150 hears the render of
    /// that loop, which the viewer made. From the file's start an event at 100 is in the second loop, after the render of 99.
    /// </summary>
    [Test]
    public void HeardInSkip_AForwardSkip_CountsItsLoopsFromItsPosition()
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local)).Through(2, 59).Read(60, Holiday(true)).Through(61, 150).History;
        ConVarPlayback playback = new();
        history.FrameAt(49d, 50d, false, playback);
        history.FrameAt(50d, 149d, false, playback);

        // A skip from the file's start is heard from its own replay, which production renders before asking (review 13, item 6).
        ConVarPlayback reloaded = new();
        history.FrameAt(double.NegativeInfinity, 150d, false, reloaded);

        (history.HeardInSkip(100, 50, null, playback)?.Vision, history.HeardInSkip(100, null, null, reloaded)?.Vision, history.HeardInSkip(150, 50, null, playback)?.Vision)
            .ShouldBe(((int?)null, (int?)VisionModels.HalloweenFlag, (int?)VisionModels.HalloweenFlag));
    }

    /// <summary>
    /// **Inputs are keyed by command, so a loop boundary inside one tick splits its packets** (B873 review 11, item 6;
    /// review 12, item 10, Sonnet F8). 98 commands at 5, two at 10 (the 99th and 100th), one at 11; the holiday comes on in
    /// one of the two at 10. The 99th is in the first loop (the plaque's render, 0 on a first open); the 100th hears the
    /// render after the first loop, which read the 99th and not the 100th — so the holiday only when it was in the 99th.
    /// Keyed by tick, both packets at 10 merged into one record and the first loop's render saw the 100th's holiday. A
    /// jump drawing 10 reads both, whichever carried it.
    /// </summary>
    /// <param name="inHundredth">Whether the holiday comes on in the 100th command rather than the 99th.</param>
    /// <param name="heard">What the 100th command's event hears.</param>
    [TestCase(false, VisionModels.HalloweenFlag)]
    [TestCase(true, 0)]
    public void HeardInSkip_TheNinetyNinthAndHundredthAtOneTick_FallInTwoLoops(bool inHundredth, int heard)
    {
        VisionScript script = new VisionScript().Read(5, Player(Local)).Repeat(97, 5);
        script.Read(10, inHundredth ? [] : [Holiday(true)]).Read(10, inHundredth ? [Holiday(true)] : []).Read(11);
        LocalVisionHistory history = script.History;
        ConVarPlayback playback = new();

        // The jump's replay first: a skip's events are heard from its renders (review 13, item 6).
        int drawn = history.FrameAt(double.NegativeInfinity, 10d, false, playback).Vision;

        (history.HeardInSkip(99, null, null, playback)?.Vision, history.HeardInSkip(100, null, null, playback)?.Vision,
                drawn, history.SkipReadBefore(10), history.SkipReadBefore(11))
            .ShouldBe(((int?)0, (int?)heard, VisionModels.HalloweenFlag, 10d, 10d));
    }

    /// <summary>
    /// **A hundred commands or more at one tick span loops that all end at it** (B873 review 11, item 6). 250 commands at 7,
    /// the first carrying goggles. The 50th is heard in the first loop (the plaque's render, 0 on a first open); the 150th
    /// after the render of the first loop, before the goggles' `OnDataChanged` (0); the 220th after the second's, Pyro.
    /// </summary>
    [Test]
    public void HeardInSkip_TwoHundredFiftyCommandsAtOneTick_TakeEachLoopsRender()
    {
        LocalVisionHistory history = new VisionScript().Read(7, Player(Local), Item(5, Goggles, 1, Local)).Repeat(249, 7).History;
        ConVarPlayback playback = new();

        // The jump's replay first: a skip's events are heard from its renders (review 13, item 6).
        history.FrameAt(double.NegativeInfinity, 7d, false, playback);

        (history.HeardInSkip(50, null, null, playback)?.Vision, history.HeardInSkip(150, null, null, playback)?.Vision, history.HeardInSkip(220, null, null, playback)?.Vision, history.SkipReadBefore(7))
            .ShouldBe(((int?)0, (int?)0, (int?)VisionModels.PyroFlag, 7d));
    }

    private static VisionScript WithLoopsEndingAt10And11() =>
        new VisionScript().Read(5, Player(Local)).Repeat(97, 5).Read(10, Item(5, Goggles, 1, Local)).Repeat(99, 11).Read(12);

    /// <summary>
    /// **A frame reading several packets draws the LAST one's state over the providers before the first** (review 8, item
    /// 2; `cdll_client_int.cpp:2151`, `:2194`): the freeze cam forces the killer's flags at 11, in the local player's
    /// `PostDataUpdate`, which a render reading 10 and 11 sees; goggles registered before that frame give Pyro, goggles
    /// whose parity changed at 10 do not yet.
    /// </summary>
    /// <param name="registersAt10">Whether the goggles' provision arrives at 10 rather than at 1.</param>
    /// <param name="vision">The vision flags drawn at 11 by a frame that had read through 9.</param>
    /// <param name="forced">Its forced flags.</param>
    [TestCase(false, VisionModels.PyroFlag, VisionModels.HalloweenFlag)]
    [TestCase(true, 0, VisionModels.HalloweenFlag)]
    public void FrameAt_AFrameReadingTwoPackets_TakesTheLastStateOverTheProvidersBeforeTheFirst(bool registersAt10, int vision, int forced)
    {
        VisionInput goggles = Item(5, Goggles, 1, Local);
        VisionScript script = new VisionScript()
            .Read(1, [Player(Local), Player(2, team: 3), Item(6, HalloweenItem, 1, 2), .. registersAt10 ? [] : new[] { goggles }])
            .Through(2, 9)
            .Read(10, registersAt10 ? [goggles] : [])
            .Read(11, Player(Local, freezeTarget: 2));

        LocalVisionFlags drawn = new ConVarPlayback().Renders.Frame(script.History, 9d, 11d);

        (drawn.Vision, drawn.Forced).ShouldBe((vision, forced));
    }

    /// <summary>
    /// **The frame production makes** (`FrameAt`, the moment source's one call; B873 review 8, item 5): two frames around a
    /// packet carrying goggles, with the watcher's cvar turned on at the second. The first frame, which read 10, renders
    /// before its `OnDataChanged`s; the second after; the weapon updated at 11 was played with the cvar on, the one at 10
    /// with it off.
    /// </summary>
    [Test]
    public void FrameAt_TwoFramesAroundARegisteringPacketAndACvarFlip_AreTheEnginesFramesAndUpdates()
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Read(11).History;
        ConVarPlayback playback = new();

        int first = history.FrameAt(9d, 10.5d, spectatePyrovision: false, playback).Vision;
        int second = history.FrameAt(10.5d, 11d, spectatePyrovision: true, playback).Vision;

        (first, second, playback.PlayedWith(10), playback.PlayedWith(11)).ShouldBe((0, VisionModels.PyroFlag, false, true));
    }

    /// <summary>
    /// **Two packets at one tick are read by one frame, which renders once** (review 9, item 4; `cdll_client_int.cpp:2151`,
    /// `:2194`): the freeze cam starts in the second packet's local `PostDataUpdate`, reading the killer's flags, whatever
    /// the first registered, and holds while the freeze cam does.
    /// </summary>
    /// <param name="firstRegisters">Whether the first packet carries the local player's goggles.</param>
    /// <param name="frameRead">The tick the frame had read through.</param>
    [TestCase(false, 9d)]
    [TestCase(true, 9d)]
    [TestCase(false, 10d)]
    public void FrameAt_TwoPacketsAtOneTick_SeeTheSecondsFreezeCam(bool firstRegisters, double frameRead)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Player(2, team: 3), Item(6, HalloweenItem, 1, 2))
            .Through(2, 9)
            .Read(10, firstRegisters ? [Item(5, Goggles, 1, Local)] : [])
            .Read(10, Player(Local, freezeTarget: 2));
        ConVarPlayback playback = new();

        // The frame drawing 9 ran the killer's item's `OnDataChanged`, so his hook has it when the freeze cam reads him.
        playback.Renders.Frame(script.History, 8d, 9d);
        LocalVisionFlags drawn = playback.Renders.Frame(script.History, 9d, 10d);

        if (frameRead >= 10d)
        {
            drawn = playback.Renders.Frame(script.History, 10d, 10d);
        }

        drawn.Forced.ShouldBe(VisionModels.HalloweenFlag);
    }

    /// <summary>
    /// **A packet behind the last is read at the last tick** (review 7, S3): `DemoPlayer` plays packets in file order, and
    /// no frame draws earlier than the frame before it. Packets at 10 and 20 (the holiday on), then one at 15 carrying
    /// goggles: tick 15 still draws without, and the frames after 20 — tick 20 itself included — have the late packet's
    /// goggles. The control: the late packet absent.
    /// </summary>
    /// <param name="late">Whether the backwards packet is read.</param>
    /// <param name="at20">The flags drawn at 20 by a frame after it.</param>
    [TestCase(true, VisionModels.HalloweenFlag | VisionModels.PyroFlag)]
    [TestCase(false, VisionModels.HalloweenFlag)]
    public void FrameAt_APacketBehindTheLast_IsReadAtTheLastTick(bool late, int at20)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Read(10).Read(20, Holiday(true));

        if (late)
        {
            script.Read(15, Item(5, Goggles, 1, Local));
        }

        script.Read(25);
        LocalVisionHistory history = script.History;

        (Drawn(history, 15d), Drawn(history, 20d), Drawn(history, 25d)).ShouldBe((0, at20, at20));
    }

    /// <summary>
    /// **One render runs each changed entity's `OnDataChanged` once, against its parity at the render before**
    /// (`ProcessOnDataChangedEvents`, `cdll_client_int.cpp:2194`; `OnPreDataChanged` once per render, `c_baseentity.cpp:2153-2157`,
    /// `attribute_manager.cpp:138-161`; Sonnet's `m_hOldProvidee`). The local player owns goggles, which go to player 3 at 10
    /// and back at 11. Read by one render — one host frame, or one read loop — the parity changed once and the providee is
    /// the same, so the local list keeps its order: goggles first. Rendered tick by tick, `FindAndFastRemove` moved the last
    /// provider into the goggles' place and the goggles came back at the tail.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="skip">Whether the two packets are read by one read loop of a jump rather than one playing host frame.</param>
    /// <param name="expected">The local player's provider list as his last hook walked it.</param>
    [TestCase(false, false, new[] { 5, 7, 8 })]
    [TestCase(false, true, new[] { 5, 7, 8 })]
    [TestCase(true, false, new[] { 8, 7, 5 })]
    public void FrameAt_AProvideeAToBToAInOneRender_KeepsTheListOrder(bool perTick, bool skip, int[] expected)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Player(3), Item(5, Goggles, 1, Local))
            .Read(2, Item(7, Plain, 1, Local))
            .Read(3, Item(8, Plain, 1, Local))
            .Repeat(skip ? 96 : 6, 4)
            .Read(10, Item(5, Goggles, 2, 3))
            .Read(11, Item(5, Goggles, 3, Local))
            .Through(12, 13);
        LocalVisionHistory history = script.History;
        ConVarPlayback playback = new();

        if (skip)
        {
            // Loop one ends at the 99th command (tick 4), loop two reads 10-13 in one render, which the paused frame closes.
            history.FrameAt(double.NegativeInfinity, 13d, false, playback);
            history.FrameAt(13d, 13d, false, playback);
        }
        else if (perTick)
        {
            history.FrameAt(9d, 10d, false, playback);
            history.FrameAt(10d, 11d, false, playback);
            history.FrameAt(11d, 12d, false, playback);
            history.FrameAt(12d, 13d, false, playback);
        }
        else
        {
            // One host frame: two shows keeping its read tick, one render after both.
            history.FrameAt(9d, 10d, false, playback);
            history.FrameAt(9d, 11d, false, playback);
            history.FrameAt(11d, 12d, false, playback);
            history.FrameAt(12d, 13d, false, playback);
        }

        script.Facts.VisionSources[^1].ShouldBe([.. expected.Select(item => (int?)(item == 5 ? Goggles : Plain))]);
        script.Facts.VisionSources[^1].Length.ShouldBe(3, "the control: every provider is listed");
        (playback.PlayedBy(history.Reads) ?? default).Vision.ShouldBe(VisionModels.PyroFlag, "the control: the goggles provide throughout");
    }

    /// <summary>
    /// **An owner A→B→C inside one render moves the provision once** (Sonnet's `m_hOldProvidee`; `C_EconEntity::ReapplyProvision`,
    /// `econ_entity.cpp:285-308`): the local player is B. Read by one render, the goggles never reach him — no frame draws
    /// Pyro and his cached hook is never cleared. Rendered tick by tick (the control), the frame after 10 draws Pyro.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="skip">Whether one read loop of a jump reads both packets rather than one playing host frame.</param>
    /// <param name="pyroFrames">How many frames drew Pyro.</param>
    [TestCase(false, false, 0)]
    [TestCase(false, true, 0)]
    [TestCase(true, false, 1)]
    public void FrameAt_AnOwnerAToBToCInOneRender_MovesTheProvisionOnce(bool perTick, bool skip, int pyroFrames)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Player(2), Player(3), Item(5, Goggles, 1, 2))
            .Repeat(skip ? 98 : 8, 2)
            .Read(10, Item(5, Goggles, 2, Local))
            .Read(11, Item(5, Goggles, 3, 3))
            .Through(12, 13);
        LocalVisionHistory history = script.History;
        ConVarPlayback playback = new();
        int[] drawn;

        if (skip)
        {
            drawn = [history.FrameAt(double.NegativeInfinity, 13d, false, playback).Vision, history.FrameAt(13d, 13d, false, playback).Vision];
        }
        else if (perTick)
        {
            drawn =
            [
                history.FrameAt(9d, 10d, false, playback).Vision, history.FrameAt(10d, 11d, false, playback).Vision,
                history.FrameAt(11d, 12d, false, playback).Vision, history.FrameAt(12d, 13d, false, playback).Vision,
            ];
        }
        else
        {
            drawn =
            [
                history.FrameAt(9d, 10d, false, playback).Vision, history.FrameAt(9d, 11d, false, playback).Vision,
                history.FrameAt(11d, 12d, false, playback).Vision, history.FrameAt(12d, 13d, false, playback).Vision,
            ];
        }

        drawn.Count(vision => vision == VisionModels.PyroFlag).ShouldBe(pyroFrames);
    }

    /// <summary>
    /// **A parity that leaves 3 and returns inside one render is one compare and no reapply** (GLM; `attribute_manager.cpp:146-160`:
    /// `OnDataChanged` compares against `OnPreDataChanged`'s snapshot, taken at the render's first update). The local player's
    /// goggles at parity 3, then 0 at 10 and 3 at 11. One render: equal, no `ClearCache`, so his cached hook stands and is
    /// not asked again. Tick by tick (the control), each change clears it and the next render asks again.
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="skip">Whether one read loop of a jump reads both packets rather than one playing host frame.</param>
    /// <param name="asked">How many hooks the frames from 10 on asked.</param>
    [TestCase(false, false, 0)]
    [TestCase(false, true, 0)]
    [TestCase(true, false, 2)]
    public void FrameAt_AParityThreeTwiceInOneRender_IsOneCompareAndNoReapply(bool perTick, bool skip, int asked)
    {
        VisionScript script = new VisionScript()
            .Read(1, Player(Local), Item(5, Goggles, 3, Local))
            .Repeat(skip ? 98 : 8, 2)
            .Read(10, Item(5, Goggles, 0, Local))
            .Read(11, Item(5, Goggles, 3, Local))
            .Through(12, 13);
        LocalVisionHistory history = script.History;
        ConVarPlayback playback = new();

        // The cache is filled before the two packets: the goggles' registration cleared it, the render after refilled it.
        int before;

        if (skip)
        {
            // Loop one (through the 99th command) registers; the jump's last loop reads 10-13 in one render, whose fill the
            // paused frame commits before its `OnDataChanged`s.
            history.FrameAt(double.NegativeInfinity, 13d, false, playback);
            before = script.Facts.VisionSources.Count;
            history.FrameAt(13d, 13d, false, playback);
            history.FrameAt(13d, 13.5d, false, playback);
        }
        else
        {
            history.FrameAt(8d, 9d, false, playback);
            history.FrameAt(9d, 9.5d, false, playback);
            before = script.Facts.VisionSources.Count;

            if (perTick)
            {
                history.FrameAt(9.5d, 10d, false, playback);
                history.FrameAt(10d, 11d, false, playback);
                history.FrameAt(11d, 12d, false, playback);
                history.FrameAt(12d, 13d, false, playback);
            }
            else
            {
                history.FrameAt(9.5d, 10d, false, playback);
                history.FrameAt(9.5d, 11d, false, playback);
                history.FrameAt(11d, 12d, false, playback);
                history.FrameAt(12d, 13d, false, playback);
            }
        }

        (script.Facts.VisionSources.Count - before).ShouldBe(asked);
    }

    /// <summary>
    /// **The opt-in cache keeps the first value computed after a clear, until the next clear** (B873 review 12, item 6;
    /// `CAttributeManager::m_CachedResults`, `attribute_manager.cpp:358-385`; `ClearCache` only on a parity change or a
    /// provider list change, `:157`, `:224-249`). Goggles register at 10, clearing the local player's cache; the host frame
    /// after (read tick 10) shows 11 then 12 and renders once, after both — the refill. The goggles' definition then turns
    /// plain with no parity bump, at 12 (inside the refill's render) or at 13 (after it): the frames drawing 13 and 14 keep
    /// what the refill computed. A refill kept from the host frame's first show (11) would be Pyro in both.
    /// </summary>
    /// <param name="plainAt">The tick the goggles' definition turns plain.</param>
    /// <param name="expected">The flags drawn at 13 and at 14.</param>
    [TestCase(12, 0)]
    [TestCase(13, VisionModels.PyroFlag)]
    public void FrameAt_AnOptInChangeWithNoParityBump_KeepsTheRefillFramesValue(int plainAt, int expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local));
        script.Read(11).Read(12, plainAt == 12 ? [Item(5, Plain, 1, Local)] : []).Read(13, plainAt == 13 ? [Item(5, Plain, 1, Local)] : []).Read(14);
        LocalVisionHistory history = script.History;
        ConVarPlayback playback = new();
        history.FrameAt(9d, 10d, false, playback);
        history.FrameAt(10d, 11d, false, playback);
        history.FrameAt(10d, 12d, false, playback);

        (history.FrameAt(12d, 13d, false, playback).Vision, history.FrameAt(13d, 14d, false, playback).Vision).ShouldBe((expected, expected));
    }

    /// <summary>
    /// **`GetBool` goes through a float** (`convar.cpp:792`, `:802`; review 7, S6): "0.9999999999" is 1.0f, true; "0.99999"
    /// is 0.99999f, false.
    /// </summary>
    /// <param name="value">The cvar's string.</param>
    /// <param name="expected">Whether it reads as true.</param>
    [TestCase("0.9999999999", true)]
    [TestCase("0.99999", false)]
    public void IsTrue_AValueThatRoundsInAFloat_ReadsAsTheFloat(string value, bool expected) =>
        LocalVisionHistory.IsTrue(value).ShouldBe(expected);

    /// <summary>
    /// **A backward jump from a checkpoint reads what a replay from the file's start reads** (B873 review 13b, item 1):
    /// reverse play (D246) and a capture's back skip reload on every frame, which `SkipToTick` (`0x180074e10`) replays from
    /// the file's first command; a checkpoint every <paramref name="every"/> loops replays from there instead. 1,200
    /// commands with every input a checkpoint copies moving (B873 review 14, item 4): the holiday, the goggles' parity, the
    /// local player's team, a freeze cam on a Pyro killer (`_forcedVision`, `_wasFreezeFraming`), a `provide_on_active`
    /// goggles weapon made active and put away (`_oldActiveWeapons`, `_clientWeaponStates`), the goggles released and
    /// re-entered, and unchanged updates queued. 60 frames of random jumps and steps, mostly backward. After every frame
    /// the two playbacks agree on the flags drawn, the plaque, the log's size and every render each count asks for; the
    /// checkpointed one replays fewer loops, so the checkpoints were used.
    /// </summary>
    /// <param name="every">Loops between checkpoints.</param>
    [TestCase(1)]
    [TestCase(3)]
    public void Frame_RandomBackwardJumpsFromCheckpoints_EqualAFullReplay(int every)
    {
        LocalVisionHistory history = EveryCheckpointedInputMoving();
        VisionRenders full = new() { CheckpointLoops = 0 };
        VisionRenders checkpointed = new() { CheckpointLoops = every };
        Random random = new(873);
        double drawn = 1200d;

        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, drawn);

        for (int frame = 0; frame < 60; frame++)
        {
            double tick = random.Next(4) == 0 ? Math.Min(1200d, drawn + random.Next(1, 150)) : random.Next(1, 1200) + random.Next(2) * 0.5;
            AgreeWithAFullReplay(history, full, checkpointed, random.Next(4) == 0 && tick > drawn ? drawn : double.NegativeInfinity, tick);
            drawn = tick;
        }

        checkpointed.ReplayedLoops.ShouldBeLessThan(full.ReplayedLoops);
    }

    /// <summary>
    /// **The edges of the checkpoint list** (B873 review 14, item 4): a jump landing exactly on a checkpoint's loop end
    /// (594, the sixth loop's); a first jump to 500, which keeps checkpoints only that far, then playing on to 1100 a frame
    /// at a time and jumping back to 1000 — past the last checkpoint, with the grid short of the target; and the default
    /// spacing, 8, which the viewer runs. Each agrees with a full replay, and the last jump of each replays fewer loops
    /// than the full one.
    /// </summary>
    /// <param name="every">Loops between checkpoints; null for the default.</param>
    /// <param name="first">The first jump's target.</param>
    /// <param name="playTo">Where play goes on to, 50 ticks a frame, before the second jump; null for none.</param>
    /// <param name="second">The second jump's target, behind the first or the play.</param>
    [TestCase(1, 1200d, null, 594d)]
    [TestCase(3, 500d, 1100d, 1000d)]
    [TestCase(null, 1200d, null, 1000d)]
    public void Frame_AJumpOntoOrPastTheCheckpoints_EqualsAFullReplay(int? every, double first, double? playTo, double second)
    {
        LocalVisionHistory history = EveryCheckpointedInputMoving();
        VisionRenders full = new() { CheckpointLoops = 0 };
        VisionRenders checkpointed = every is { } spacing ? new() { CheckpointLoops = spacing } : new();
        checkpointed.CheckpointLoops.ShouldBe(every ?? 8, "the control: the default spacing is the viewer's");

        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, first);

        for (double drawn = first; drawn < playTo; drawn += 50d)
        {
            AgreeWithAFullReplay(history, full, checkpointed, drawn, drawn + 50d);
        }

        int fullBefore = full.ReplayedLoops;
        int checkpointedBefore = checkpointed.ReplayedLoops;
        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, second);

        (checkpointed.ReplayedLoops - checkpointedBefore).ShouldBeLessThan(full.ReplayedLoops - fullBefore);
    }

    /// <summary>
    /// 1,200 commands, one a tick, with every piece of state <c>VisionStep.Clone</c> copies moving: the holiday (37), the
    /// goggles' parity (101), the local player's team (157), a freeze cam on slot 3 — a killer holding goggles — on and off
    /// (53), a `provide_on_active` goggles weapon in slot 7 made active and put away (71) with its parity moving (89), the
    /// goggles in slot 5 released (211, re-entered at the next 101), and the local player queued unchanged (13).
    /// </summary>
    private static LocalVisionHistory EveryCheckpointedInputMoving()
    {
        const int Killer = 3;
        const int Weapon = 7;
        VisionScript script = new VisionScript().Read(
            1, Player(Killer), Item(6, Goggles, 0, Killer), ProvideOnActiveWeapon(Weapon, Goggles, Local), Player(Local, myWeapons: [Weapon]));

        for (int tick = 2; tick <= 1200; tick++)
        {
            List<VisionInput> inputs = [];

            if (tick % 37 == 0)
            {
                inputs.Add(Holiday(tick / 37 % 2 == 1));
            }

            if (tick % 101 == 0)
            {
                inputs.Add(Item(5, Goggles, tick / 101 % 3, Local));
            }

            if (tick % 211 == 0)
            {
                inputs.Add(Released(5));
            }

            // Its parity runs `ReapplyProvision`, which reads the client `m_iState` its activation set (`tf_weaponbase.cpp:5708-5740`).
            if (tick % 89 == 0)
            {
                inputs.Add(ProvideOnActiveWeapon(Weapon, Goggles, Local, parity: tick / 89 % 3));
            }

            if (tick % 157 == 0 || tick % 53 == 0 || tick % 71 == 0)
            {
                inputs.Add(Player(
                    Local,
                    team: tick / 157 % 2 == 1 ? 1 : 2,
                    freezeTarget: tick / 53 % 2 == 1 ? Killer : null,
                    activeWeapon: tick / 71 % 2 == 1 ? Weapon : null,
                    myWeapons: [Weapon]));
            }
            else if (tick % 13 == 0)
            {
                inputs.Add(Updated(Local));
            }

            script.Read(tick, [.. inputs]);
        }

        return script.History;
    }

    /// <summary>
    /// **A loop ending at the recording's last command is not kept** (B873 review 14, item 8): while the build runs, the
    /// last command's inputs can still grow. A playback renders a loop ending at command 99 while 99 is the last read; the
    /// holiday is then recorded into command 99 and the recording grows to 300. A jump to 200 sees it — a checkpoint kept at
    /// 99 would have been taken before it, and replayed from there it would not. **Both first frames** (B873 review 15,
    /// Gemini): a jump replays only through the loop before its target, but a first frame that reads on from 99 — a fresh
    /// playback, or a new recording — reloads through every command it read, 99 included, so `Keep`'s guard is what refuses
    /// it.
    /// </summary>
    /// <param name="firstFrameRead">The first frame's read tick: a jump, or reading on from 99.</param>
    [TestCase(double.NegativeInfinity)]
    [TestCase(99d)]
    public void Frame_ALoopEndingAtTheLastCommandRead_IsNotKeptWhileItsInputsCanGrow(double firstFrameRead)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 99);
        VisionRenders renders = new() { CheckpointLoops = 1 };
        renders.Frame(script.History, firstFrameRead, 99d, hostFrame: 1L).Vision.ShouldBe(0, "the control: no holiday yet");

        script.History.Record(Holiday(true));
        script.Through(100, 300);

        renders.Frame(script.History, double.NegativeInfinity, 200d, hostFrame: 2L).Vision.ShouldBe(VisionModels.HalloweenFlag);
    }

    /// <summary>One frame on both playbacks: the flags drawn, the plaque, the log's size and every render each count asks for.</summary>
    private static void AgreeWithAFullReplay(
        LocalVisionHistory history, VisionRenders full, VisionRenders checkpointed, double frameRead, double tick)
    {
        checkpointed.Frame(history, frameRead, tick).ShouldBe(full.Frame(history, frameRead, tick), $"{frameRead} {tick}");
        (checkpointed.Plaque, checkpointed.Logged).ShouldBe((full.Plaque, full.Logged));

        for (int reads = 0; reads <= history.Reads + 1; reads++)
        {
            (checkpointed.PlayedBy(reads), checkpointed.HeardAt(reads), checkpointed.RenderedAt(reads))
                .ShouldBe((full.PlayedBy(reads), full.HeardAt(reads), full.RenderedAt(reads)), $"{tick} at {reads}");
        }
    }

    /// <summary>
    /// **Two jumps in two host frames are two reloads, whatever they read** (B873 review 14, item 1; Sonnet): reverse play
    /// at a high frame rate lands two frames on one target (100.25 and 100.5 both read through tick 100), each a jump from
    /// the file's start (`SkipToTick`, `0x180074e10`), so each reloads and renders. Keyed on the read tick alone, the second
    /// took the first's open render. The control: two shows of ONE host frame (a reprojection) are one reload, one render.
    /// </summary>
    /// <param name="secondHostFrame">The second show's host frame.</param>
    /// <param name="reloads">Reloads expected.</param>
    [TestCase(2L, 2)]
    [TestCase(1L, 1)]
    public void Frame_TwoJumpsToOneTargetInTwoHostFrames_ReloadTwice(long secondHostFrame, int reloads)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 200);
        LocalVisionHistory history = script.History;
        VisionRenders renders = new();

        renders.Frame(history, double.NegativeInfinity, 100.25d, hostFrame: 1L);
        renders.Frame(history, double.NegativeInfinity, 100.5d, hostFrame: secondHostFrame);

        renders.Reloads.ShouldBe(reloads);
    }

    /// <summary>
    /// **The cvar an update was played with is keyed by what its render read, not its tick** (B873 review 14, item 3;
    /// Fable): a skip's loop ends at command 99 inside tick 59; the watcher's `tf_spectate_pyrovision` changes before the
    /// next frame, which reads from 99 on. An update in command 100 — still tick 59 — is that frame's, played with the new
    /// value; one in command 99 was the earlier frame's, with the old. Keyed by tick, both took the old.
    /// </summary>
    [TestCase(100, true)]
    [TestCase(99, false)]
    public void PlayedWith_AnUpdatePastALoopEndingInsideItsTick_TakesTheValueItsFrameRead(int updateRead, bool played)
    {
        ConVarPlayback playback = new();

        playback.Observe(frameRead: double.NegativeInfinity, value: false, readBefore: 0);
        playback.Observe(frameRead: 59d, value: true, readBefore: 99);

        playback.PlayedWith(updateRead).ShouldBe(played);
    }

    /// <summary>
    /// **A jump is a reload, so every update it replays is played with the cvar it reads** (B873 review 15, Gemini):
    /// `SkipToTick` (`0x180074e10`) reloads backwards from the file's first command, so the updates read before the jump
    /// are replayed by its renders. A jump that read 50,000 commands with `tf_spectate_pyrovision` off, then a second jump
    /// (reverse play's next frame) with it on: an update at command 100 is the second reload's, played on. Two jumps
    /// compared negative infinity with itself and did not reset, so the change was keyed at the first jump's 50,000 and the
    /// update took the old value. The control: a frame that reads on from the one before keeps the split.
    /// </summary>
    /// <param name="secondFrameRead">The second frame's read tick: negative infinity for a jump, else the frame before's.</param>
    /// <param name="played">The value an update at command 100 was played with.</param>
    [TestCase(double.NegativeInfinity, true)]
    [TestCase(400d, false)]
    public void PlayedWith_AJumpAfterAPlaybackWithTheCvarChanged_PlaysTheReloadsUpdatesWithTheNewValue(double secondFrameRead, bool played)
    {
        ConVarPlayback playback = new();

        playback.Observe(frameRead: double.NegativeInfinity, value: false, readBefore: 0);
        playback.Observe(frameRead: secondFrameRead, value: true, readBefore: 50_000);

        playback.PlayedWith(100).ShouldBe(played);
    }

    /// <summary>
    /// **Two shows of one host frame share one render, and the cvar of that render is the last show's** (B873 review 16,
    /// Gemini, judged): the second show at negative infinity takes the same-frame path and REPLACES the render
    /// (`VisionRenders.Frame`), which then draws with the second show's `tf_spectate_pyrovision`. So the update the frame
    /// read is played with that value too: `Observe`'s reset on the second jump keeps `PlayedWith` agreeing with the render
    /// it played by. Keyed at the first show's read count instead, the update would take the value no render drew.
    /// </summary>
    [Test]
    public void PlayedWith_TwoShowsOfOneHostFrameWithTheCvarChanged_TakesTheRendersValue()
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local, team: 1)).Through(2, 150).History;
        ConVarPlayback playback = new();

        history.FrameAt(double.NegativeInfinity, 120d, spectatePyrovision: false, playback, hostFrame: 1L);
        history.FrameAt(double.NegativeInfinity, 120d, spectatePyrovision: true, playback, hostFrame: 1L);

        (playback.Renders.Reloads, playback.PlayedWith(50)).ShouldBe((1, true), "one render, replaced, played with the second show's value");
    }

    /// <summary>The flags a frame drawing a tick, having read through it, draws on a fresh playback.</summary>
    private static int Drawn(LocalVisionHistory history, double tick) => new ConVarPlayback().Renders.Frame(history, tick, tick).Vision;
}
