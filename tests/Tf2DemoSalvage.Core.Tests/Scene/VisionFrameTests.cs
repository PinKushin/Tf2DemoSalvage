using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The view-time half of `ValidateModelIndex` and of a TF weapon's translation (B873 review 6, items 2-3): the watcher's
/// `tf_spectate_pyrovision` read per frame, and the value each update was PLAYED with.
/// </summary>
public sealed class VisionFrameTests
{
    private const string Plain = "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl";

    private const string Pyro = "models/weapons/c_models/c_rainblower/c_rainblower.mdl";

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

        playback.Observe(0d, false);
        playback.Observe(10d, true);
        playback.Observe(20d, true);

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

        playback.Observe(0d, false);
        playback.Observe(20d, false);
        playback.Observe(seeksBack ? 2d : 30d, true);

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
    public void At_TheCvarOn_ReachesOnlyASpectatorsUnforcedFlags(bool spectator, int forced, int expectedVision, int expectedWeapon)
    {
        LocalVisionHistory history = new();
        LocalVisionFlags flags = new(0, spectator, forced);
        history.Note(0, flags, flags);

        history.At(5d, 5d).With(spectatePyrovision: true).ShouldBe((expectedVision, expectedWeapon));
    }

    /// <summary>
    /// **A TF weapon's translation uses the flags of the frame that played its update** (review 6, item 3); a wearable's,
    /// this frame's. The cvar turned on at the frame of tick 20: a weapon updated at 10 keeps the plain model, one updated at
    /// 25 takes the Rainblower, and a wearable — no update — takes it now.
    /// </summary>
    /// <param name="updatedAt">The weapon's update, or null for a per-draw choice.</param>
    /// <param name="expected">The model drawn at tick 30.</param>
    [TestCase(10, Plain)]
    [TestCase(25, Pyro)]
    [TestCase(null, Pyro)]
    public void Resolve_AWeaponTranslatedAtAnUpdate_TakesTheValueItWasPlayedWith(int? updatedAt, string expected)
    {
        LocalVisionFlags spectating = new(0, Spectator: true, Forced: 0);
        ConVarPlayback playback = new();
        playback.Observe(0d, false);
        playback.Observe(10d, false);
        playback.Observe(20d, true);
        playback.Observe(30d, true);
        (int vision, int weaponVision) = spectating.With(spectatePyrovision: true);
        VisionUpdate? update = updatedAt is { } at ? new VisionUpdate(at, spectating) : null;

        new VisionFrame(vision, weaponVision, playback)
            .Resolve(Pyro, new VisionModels(null, null, null, null, Plain, Pyro, update), parachuteActive: false)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **A weapon draws with the flags its update USED, not the history's record at its tick** (B873 review 7, item 1): an
    /// update at tick 10 translated with the receiving frame's flags (no Pyrovision), and the frames after 10 have Pyrovision
    /// (its goggles registered in the same packet). The weapon keeps the plain flamethrower; a per-draw choice takes the
    /// Rainblower. Review 6 read `History.At(10)`, which returned the after record.
    /// </summary>
    /// <param name="weapon">Whether the choice is a TF weapon's update rather than a per-draw one.</param>
    /// <param name="expected">The model drawn at tick 15.</param>
    [TestCase(true, Plain)]
    [TestCase(false, Pyro)]
    public void Resolve_AWeaponUpdatedInThePacketItsProviderArrives_KeepsTheReceivingFlags(bool weapon, string expected)
    {
        LocalVisionFlags receiving = new(0, false, 0);
        LocalVisionFlags after = new(VisionModels.PyroFlag, false, 0);
        LocalVisionHistory history = new();
        history.Note(10, receiving, after);
        ConVarPlayback playback = new();
        playback.Observe(15d, false);
        (int vision, int weaponVision) = history.At(15d, 10d).With(false);
        VisionUpdate? update = weapon ? new VisionUpdate(10, receiving) : null;

        new VisionFrame(vision, weaponVision, playback)
            .Resolve(Plain, new VisionModels(null, null, null, null, Plain, Pyro, update), parachuteActive: false)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **A weapon's update translates with the flags of the FRAME that played it** (B873 review 12, item 5, Fable): one
    /// render computes once, after every packet the frame read and before any `OnDataChanged` (`cdll_client_int.cpp:2151`,
    /// `:2194`), and the weapon's `C_BaseCombatWeapon::OnDataChanged` translates with that. Goggles register Pyrovision at
    /// 10 and the weapon updates at 11. A frame that had read through 9 reads both: its computation is 11's state over the
    /// providers before 10 — no Pyrovision — so the weapon keeps the plain model, here and on the frame after. The update's
    /// own tick record (Pyrovision, computed after 10's `OnDataChanged`s) was drawn. Control: a frame per tick, Pyro.
    /// </summary>
    /// <param name="frameRead">The tick the frame drawing 11 had read through.</param>
    /// <param name="expected">The model drawn at 11 and at 12.</param>
    [TestCase(9d, Plain)]
    [TestCase(10d, Pyro)]
    public void Resolve_AWeaponUpdatedInAFrameReadingTheGogglesPacketToo_TakesTheFramesFlags(double frameRead, string expected)
    {
        LocalVisionFlags plain = new(0, false, 0);
        LocalVisionFlags pyro = new(VisionModels.PyroFlag, false, 0);
        LocalVisionHistory history = new();
        history.Note(10, plain, pyro, registers: true);
        history.Note(11, pyro, pyro, variants: [(0, plain)]);
        ConVarPlayback playback = new();
        VisionModels weapon = new(null, null, null, null, Plain, Pyro, new VisionUpdate(11, pyro));

        string[] drawn =
        [
            history.FrameAt(frameRead, 11d, false, playback).Resolve(Plain, weapon, parachuteActive: false),
            history.FrameAt(11d, 12d, false, playback).Resolve(Plain, weapon, parachuteActive: false),
        ];

        drawn.ShouldBe([expected, expected]);
    }

    /// <summary>
    /// **The frame that reads packet T draws with T's receiving flags; the frames after, with the after flags** (review 7,
    /// item 9c; `cdll_client_int.cpp:2151`, `:2194`). A frame that had read through 9 and draws 10 read packet 10; one that
    /// had read through 10 did not. Before the first packet, nothing. **A frame that reads 10 AND 11** (a jump, negative
    /// infinity, or a slow frame) computes once before both `OnDataChanged`s (review 8, item 2), so the goggles 10's
    /// registered are not yet in it: 0, not 11's settled Pyro — the build notes 11's computation over the providers before
    /// 10 as its variant for that frame start (review 11, item 3).
    /// **Negative infinity reads on from the read loop before its tick's** (review 10, item 3): with no grid noted, as here,
    /// that is every record from the first — a skip's first loop (<see cref="HeardInSkip_EventsInThreeLoops_FindTheRenderBeforeTheirLoop"/>
    /// has a grid).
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
    public void At_ThePacketsTwoRecords_AreTheReceivingFrameThenTheFramesAfter(double frameRead, double tick, int expected)
    {
        LocalVisionHistory history = new();
        history.Note(10, new LocalVisionFlags(0, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0), registers: true);
        history.Note(
            11, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0),
            variants: [(0, new LocalVisionFlags(0, false, 0))]);

        history.At(tick, frameRead).Vision.ShouldBe(expected);
    }

    /// <summary>
    /// **The engine's skip grid** (B873 review 10, item 3; `CDemoPlayer::ReadPacket` NULL at its 100th call, engine.dll
    /// `0x1800741e0`): a read loop takes 99 `Packet` or `Signon` commands, counted from the file's first. A signon at 0 and
    /// packets at 1-150: the first loop ends at the 99th command, packet 98, and the second does not end before 150. Red
    /// with the signon not counted (99), with 100 a loop (99), or with the builder not noting reads (negative infinity).
    /// </summary>
    /// <param name="tick">A tick the skip reads.</param>
    /// <param name="expected">The last tick of the loop before its loop.</param>
    [TestCase(150d, 98d)]
    [TestCase(99d, 98d)]
    [TestCase(98d, double.NegativeInfinity)]
    public void SkipReadBefore_ASignonAnd150Packets_EndsTheFirstLoopAtThe99thCommand(double tick, double expected)
    {
        DemoCommand signon = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0) with { Type = DemoCommandType.Signon };
        DemoCommand[] commands = [SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])), signon, .. Enumerable.Range(1, 150).Select(at => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, at))];

        DemoTimeline timeline = DemoTimeline.Build(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, commands));

        timeline.LocalVision.SkipReadBefore(tick).ShouldBe(expected);
    }

    /// <summary>
    /// **A jump reads on from the loop before its tick's, and a skip's event finds the render before its loop** (B873
    /// review 10, item 3; `cdll_client_int.cpp:2151`). Loops end at 10 and 11; packet 10 registers goggles (receiving 0,
    /// after Pyro), 11 is settled Pyro. A jump drawing 12 read through 11: 11's after record, Pyro — where reading every
    /// record from the first answered 10's receiving 0. An event at 10 is in the first loop, whose render before is the
    /// loading plaque's (review 11, item 9), which on a first open has no player: 0 (review 12, item 8). One at 11 found the render of 10, which read from
    /// the start: 10's receiving, 0. One at 12 found the render of 11, which read through 10: 11's receiving, Pyro.
    /// </summary>
    /// <param name="eventTick">The event's tick.</param>
    /// <param name="expected">The flags it found.</param>
    [TestCase(10d, 0)]
    [TestCase(11d, 0)]
    [TestCase(12d, VisionModels.PyroFlag)]
    public void HeardInSkip_EventsInThreeLoops_FindTheRenderBeforeTheirLoop(double eventTick, int? expected)
    {
        LocalVisionHistory history = WithLoopsEndingAt10And11();

        (history.At(12d, double.NegativeInfinity).Vision, history.HeardInSkip(history.ReadsThrough(eventTick), null, null)?.Vision).ShouldBe((VisionModels.PyroFlag, expected));
    }

    /// <summary>
    /// **A skip's first loop hears the render before the skip** (B873 review 12, item 8): a reload's loading plaque renders
    /// twice before going dark (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`), after the last frame's `OnDataChanged`s
    /// (`cdll_client_int.cpp:2194`), so it computes the tick it left with that tick's AFTER record; a first open's plaque has
    /// no local player, so 0 (`cdll_util.cpp:95-97`); a forward skip's is the frame drawn before it, the caller's (null).
    /// Packet 10 registers goggles: receiving 0, after Pyro. An event at 10 is in the first loop.
    /// </summary>
    /// <param name="from">A forward skip's position, or null for one from the file's start.</param>
    /// <param name="reloadedFrom">The tick drawn before a reload; null for a first open.</param>
    /// <param name="expected">The flags the event found; null for the caller's.</param>
    [TestCase(null, null, 0)]
    [TestCase(null, 10, VisionModels.PyroFlag)]
    [TestCase(5, null, null)]
    public void HeardInSkip_AnEventInTheFirstLoop_HearsTheRenderBeforeTheSkip(int? from, int? reloadedFrom, int? expected)
    {
        LocalVisionHistory history = WithLoopsEndingAt10And11();

        int? heard = history.HeardInSkip(history.ReadsThrough(10), from, reloadedFrom)?.Vision;

        heard.ShouldBe(expected);
    }

    /// <summary>
    /// **A forward skip counts its loops from its position** (B873 review 11, item 5): `demo_gototick` forward does not
    /// reload, and `ReadPacket`'s counter starts at 0 there. One command a tick at 1-150, Pyro settled from 60. From 50, an
    /// event at 100 is in the skip's first loop (commands 51-149), whose render before is the frame drawn before the jump:
    /// null, for the caller to take. From the file's start it is in the second loop, after the render of 99: Pyro.
    /// </summary>
    [Test]
    public void HeardInSkip_AForwardSkip_CountsItsLoopsFromItsPosition()
    {
        LocalVisionHistory history = new();

        for (int tick = 1; tick <= 150; tick++)
        {
            history.NoteRead(tick);
        }

        history.Note(60, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0));

        // One command a tick from 1: the command at tick t is the t-th.
        (history.HeardInSkip(100, 50, null)?.Vision, history.HeardInSkip(100, null, null)?.Vision, history.HeardInSkip(150, 50, null)?.Vision)
            .ShouldBe(((int?)null, (int?)VisionModels.PyroFlag, (int?)VisionModels.PyroFlag));
    }

    /// <summary>
    /// **A loop boundary inside one tick is settled by the command's ordinal** (B873 review 11, item 6). 98 commands at 5,
    /// two at 10 (the 99th and 100th), one at 11; packet 10 settled Pyro. The 99th is in the first loop (the plaque's
    /// render, null: review 11, item 9), the 100th in the second, after the render drawing 10 (Pyro); a jump drawing 10 or 11 read on from a loop that
    /// ended AT 10. Red with events keyed by tick alone (both 0).
    /// </summary>
    [Test]
    public void HeardInSkip_TheNinetyNinthAndHundredthAtOneTick_FallInTwoLoops()
    {
        LocalVisionHistory history = new();

        for (int read = 0; read < 98; read++)
        {
            history.NoteRead(5);
        }

        history.NoteRead(10);
        history.NoteRead(10);
        history.NoteRead(11);
        history.Note(10, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0));

        // The first loop of a first open hears the plaque's 0 (review 12, item 8).
        (history.HeardInSkip(99, null, null)?.Vision, history.HeardInSkip(100, null, null)?.Vision, history.SkipReadBefore(10), history.SkipReadBefore(11))
            .ShouldBe(((int?)0, (int?)VisionModels.PyroFlag, 10d, 10d));
    }

    /// <summary>
    /// **A hundred commands or more at one tick span loops that all end at it** (B873 review 11, item 6). 250 commands at 7,
    /// packet 7 registering goggles (receiving 0, after Pyro). The 50th is heard in the first loop (the plaque's render,
    /// null: review 11, item 9); the 150th after the
    /// render of the first loop, which read from the start (receiving, 0); the 220th after the second's, which read on from
    /// a loop that ended at 7 — every record at 7 read, so the record after (Pyro).
    /// </summary>
    [Test]
    public void HeardInSkip_TwoHundredFiftyCommandsAtOneTick_TakeEachLoopsRender()
    {
        LocalVisionHistory history = new();

        for (int read = 0; read < 250; read++)
        {
            history.NoteRead(7);
        }

        history.Note(7, new LocalVisionFlags(0, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0), registers: true);

        // The first loop of a first open hears the plaque's 0 (review 12, item 8).
        (history.HeardInSkip(50, null, null)?.Vision, history.HeardInSkip(150, null, null)?.Vision, history.HeardInSkip(220, null, null)?.Vision, history.SkipReadBefore(7))
            .ShouldBe(((int?)0, (int?)0, (int?)VisionModels.PyroFlag, 7d));
    }

    private static LocalVisionHistory WithLoopsEndingAt10And11()
    {
        LocalVisionHistory history = new();

        for (int read = 0; read < 98; read++)
        {
            history.NoteRead(5);
        }

        history.NoteRead(10);

        for (int read = 0; read < 98; read++)
        {
            history.NoteRead(11);
        }

        history.NoteRead(11);
        history.NoteRead(12);
        history.Note(10, new LocalVisionFlags(0, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0), registers: true);
        history.Note(11, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0));

        return history;
    }

    /// <summary>
    /// **A frame reading several packets draws the LAST one's state over the providers before the first** (review 8, item
    /// 2; review 11, item 3): its `PostDataUpdate`s all ran, its `OnDataChanged`s run after the one computation. Here the
    /// freeze cam forces Halloween at 11 (a state change, in the local player's `PostDataUpdate`) and 11's own providers
    /// give Pyro; a frame reading 10 and 11 sees the forced flags either way. With a registration at 10, the providers are
    /// those before 10 — 11's variant for frame start 0, Halloween forced without Pyro — not 10's receiving record (0),
    /// which review 9 took and which loses 11's forced flags.
    /// </summary>
    /// <param name="registersAt10">Whether packet 10's `OnDataChanged`s changed a provider list.</param>
    /// <param name="vision">The vision flags drawn at 11 by a frame that had read through 9.</param>
    /// <param name="forced">Its forced flags.</param>
    [TestCase(false, VisionModels.PyroFlag, VisionModels.HalloweenFlag)]
    [TestCase(true, 0, VisionModels.HalloweenFlag)]
    public void At_AFrameReadingTwoPackets_TakesTheLastStateOverTheProvidersBeforeTheFirst(bool registersAt10, int vision, int forced)
    {
        LocalVisionHistory history = new();
        history.Note(10, default, default, registersAt10);
        LocalVisionFlags own = new(VisionModels.PyroFlag, false, VisionModels.HalloweenFlag);
        history.Note(11, own, own, variants: registersAt10 ? [(0, new LocalVisionFlags(0, false, VisionModels.HalloweenFlag))] : null);

        (history.At(11d, 9d).Vision, history.At(11d, 9d).Forced).ShouldBe((vision, forced));
    }

    /// <summary>
    /// **The frame production makes** (`FrameAt`, the moment source's one call; B873 review 8, item 5): two frames around a
    /// packet whose `OnDataChanged` registered goggles (10: receiving none, after Pyro), with the watcher's cvar turned on at
    /// the second. The first frame, which read 10, draws its receiving flags; the second, which reads 11, 11's; the weapon
    /// updated at 11 was played with the cvar on, the one at 10 with it off. Each argument's order is load-bearing: the
    /// history asked with the ticks swapped answers 5's Halloween, and the cvar noted at the drawn tick instead of the read
    /// one plays 11's update with the old value.
    /// </summary>
    [Test]
    public void FrameAt_TwoFramesAroundARegisteringPacketAndACvarFlip_AreTheEnginesFramesAndUpdates()
    {
        LocalVisionHistory history = new();
        history.Note(5, new LocalVisionFlags(VisionModels.HalloweenFlag, false, 0), new LocalVisionFlags(VisionModels.HalloweenFlag, false, 0));
        history.Note(10, default, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), registers: true);
        history.Note(11, new LocalVisionFlags(VisionModels.PyroFlag, false, 0), new LocalVisionFlags(VisionModels.PyroFlag, false, 0));
        ConVarPlayback playback = new();

        int first = history.FrameAt(9d, 10.5d, spectatePyrovision: false, playback).Vision;
        int second = history.FrameAt(10.5d, 11d, spectatePyrovision: true, playback).Vision;

        (first, second, playback.PlayedWith(10), playback.PlayedWith(11)).ShouldBe((0, VisionModels.PyroFlag, false, true));
    }

    /// <summary>
    /// **A packet that registered is kept even when its flags equal a settled record** (review 8, item 2): the next
    /// multi-packet frame must see that a provider list changed before its last packet.
    /// </summary>
    [Test]
    public void Note_ASettledPacketThatRegistered_IsKept()
    {
        LocalVisionHistory history = new();
        history.Note(9, default, default);
        history.Note(10, default, default, registers: true);
        history.Note(
            11, new LocalVisionFlags(0, false, VisionModels.HalloweenFlag), new LocalVisionFlags(0, false, VisionModels.HalloweenFlag),
            variants: [(0, default)]);

        history.Records.Select(record => (record.Tick, record.Registers)).ShouldBe([(9, false), (10, true), (11, false)]);
        history.At(11d, 9d).Forced.ShouldBe(0);
    }

    /// <summary>
    /// **Two packets at one tick are read by one frame, which computes once** (review 9, item 4; `cdll_client_int.cpp:2151`,
    /// `:2194`): after both `PostDataUpdate`s, before either's `OnDataChanged`s. So the receiving record is the SECOND
    /// packet's — its state, and providers unchanged by the first — and the after record the last's. With the first
    /// packet registering a provider, the second's receiving record already counts it: the first's stands, as across ticks.
    /// Sonnet's case: the freeze cam forced in packet 2 (Halloween), nothing registered — the receiving frame sees it.
    /// Review 8 kept the first packet's receiving record always, so the forced flags never drew on the receiving frame.
    /// </summary>
    /// <param name="firstRegisters">Whether the first packet's `OnDataChanged`s changed a provider list.</param>
    /// <param name="frameRead">The tick the frame had read through.</param>
    /// <param name="expected">The forced flags drawn at tick 10.</param>
    [TestCase(false, 9d, VisionModels.HalloweenFlag)]
    [TestCase(true, 9d, 0)]
    [TestCase(false, 10d, VisionModels.PyroFlag)]
    public void Note_TwoPacketsAtOneTick_TakeTheSecondReceivingUnlessTheFirstRegisteredAndTheLastAfter(bool firstRegisters, double frameRead, int expected)
    {
        LocalVisionHistory history = new();
        history.Note(10, new LocalVisionFlags(0, false, 0), new LocalVisionFlags(0, false, 0), firstRegisters);
        history.Note(
            10, new LocalVisionFlags(0, false, VisionModels.HalloweenFlag), new LocalVisionFlags(0, false, VisionModels.PyroFlag),
            variants: [(0, new LocalVisionFlags(0, false, 0))]);

        history.At(10d, frameRead).Forced.ShouldBe(expected);
    }

    /// <summary>
    /// **A packet behind the last merges into the last tick by the same rule** (review 9, item 4): the `Math.Max` clamp
    /// sends it to the repeated-tick path, so a late packet forcing the freeze cam is seen by the frame that read both.
    /// </summary>
    [Test]
    public void Note_ABackwardPacketAfterTheLast_IsTheMergedReceivingRecord()
    {
        LocalVisionHistory history = new();
        history.Note(12, new LocalVisionFlags(0, false, 0), new LocalVisionFlags(0, false, 0));
        history.Note(10, new LocalVisionFlags(0, false, VisionModels.HalloweenFlag), new LocalVisionFlags(0, false, VisionModels.HalloweenFlag));

        (history.Records.Count, history.At(12d, 11d).Forced).ShouldBe((1, VisionModels.HalloweenFlag));
    }

    /// <summary>
    /// **A packet behind the last is noted at the last tick** (review 7, S3): `DemoPlayer` plays packets in file order, and
    /// no frame draws earlier than the frame before it. A packet at 20 then one at 15 (Pyro): tick 15 still answers the
    /// packet at 10, and the frames after 20 — tick 20 itself included — take the late packet's flags. Noted at 15
    /// instead, the list is out of order and tick 20 answers the packet at 20. The control: the late packet absent.
    /// </summary>
    /// <param name="late">Whether the backwards packet is noted.</param>
    /// <param name="at15">The flags drawn at 15 by a frame after it.</param>
    /// <param name="at20">The flags drawn at 20 by a frame after it.</param>
    /// <param name="at25">The flags drawn at 25 by a frame after it.</param>
    [TestCase(true, 0, VisionModels.PyroFlag, VisionModels.PyroFlag)]
    [TestCase(false, 0, VisionModels.HalloweenFlag, VisionModels.HalloweenFlag)]
    public void Note_APacketBehindTheLast_IsNotedAtTheLastTick(bool late, int at15, int at20, int at25)
    {
        LocalVisionHistory history = new();
        LocalVisionFlags none = new(0, false, 0);
        LocalVisionFlags halloween = new(VisionModels.HalloweenFlag, false, 0);
        LocalVisionFlags pyro = new(VisionModels.PyroFlag, false, 0);
        history.Note(10, none, none);
        history.Note(20, halloween, halloween);

        if (late)
        {
            history.Note(15, pyro, pyro);
        }

        (history.At(15d, 15d).Vision, history.At(20d, 20d).Vision, history.At(25d, 25d).Vision).ShouldBe((at15, at20, at25));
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
}
