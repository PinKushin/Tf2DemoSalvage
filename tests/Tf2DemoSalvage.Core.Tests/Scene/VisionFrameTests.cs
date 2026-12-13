using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// read packet 10; one that had read through 10 did not. **A frame that reads 10 AND 11** — a slow frame — computes once
    /// before both, so 0. **A jump draws the playthrough** (D270, B876): every tick before it rendered once, so 10's
    /// `OnDataChanged`s ran before 12's render — Pyro (TF2's one read loop over every command here gave 0).
    /// </summary>
    /// <param name="frameRead">The tick the frame had read through.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="expected">`g_nLocalPlayerVisionFlags`.</param>
    [TestCase(9d, 10d, 0)]
    [TestCase(9.5d, 10.4d, 0)]
    [TestCase(10d, 10.5d, VisionModels.PyroFlag)]
    [TestCase(10d, 11d, VisionModels.PyroFlag)]
    [TestCase(double.NegativeInfinity, 12d, VisionModels.PyroFlag)]
    [TestCase(9d, 11d, 0)]
    [TestCase(11d, 12d, VisionModels.PyroFlag)]
    [TestCase(-1d, 5d, 0)]
    public void FrameAt_ARegisteringPacket_IsSeenOnlyByTheRendersAfterItsOwn(double frameRead, double tick, int expected)
    {
        VisionScript script = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Through(11, 12);

        script.History.FrameAt(frameRead, tick, false, new ConVarPlayback()).Vision.ShouldBe(expected);
    }

    /// <summary>
    /// **Every `Packet` and `Signon` command is a read, counted from the file's first** (B873 review 10, item 3; the vision
    /// renders' `TickOfRead` reads it): the fixture's opening empty full snapshot at 0 (`SyntheticDemo.From`, B880 review 13b),
    /// a signon, and packets at 1-150 — the 99th command is packet 97, the first none. Red with the signon not counted (98)
    /// or with the builder not noting reads (negative infinity). (TF2's 99-command skip loop this once measured is gone with
    /// D270.)
    /// </summary>
    /// <param name="read">How many commands are read.</param>
    /// <param name="expected">The tick of the last of them.</param>
    [TestCase(99, 97d)]
    [TestCase(152, 150d)]
    [TestCase(0, double.NegativeInfinity)]
    public void TickOfRead_ASignonAnd150Packets_CountsEveryCommand(int read, double expected)
    {
        DemoCommand signon = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0) with { Type = DemoCommandType.Signon };
        DemoCommand[] commands = [SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])), signon, .. Enumerable.Range(1, 150).Select(at => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, at))];

        DemoTimeline timeline = DemoTimeline.Build(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, commands));

        timeline.LocalVision.TickOfRead(read).ShouldBe(expected);
    }

    /// <summary>
    /// **A jump draws what the playthrough one frame a tick draws, and a seek's event finds the playthrough's frame before
    /// it** (D270, above Valve; B876 — superseding TF2's read loops of 99 and its loading plaque, B873 reviews 10-13, whose
    /// five tests asserted them). Goggles register at 10. A jump drawing 12 renders every tick before it once, so 10's
    /// `OnDataChanged`s ran before 11's render: Pyro, as playing one frame a tick draws it. An event at 11 finds the
    /// playthrough's render at 10 — before the goggles' `OnDataChanged` — 0; one at 12 finds 11's, Pyro. The control: the
    /// same frames played one a tick from the first.
    /// </summary>
    [Test]
    public void FrameAt_AJump_DrawsAndHearsThePlaythrough()
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Through(11, 12).History;
        ConVarPlayback played = new();
        int drawn = history.FrameAt(double.NegativeInfinity, 1d, false, played).Vision;

        for (int tick = 2; tick <= 12; tick++)
        {
            drawn = history.FrameAt(tick - 1, tick, false, played).Vision;
        }

        ConVarPlayback playthrough = new();

        (history.FrameAt(double.NegativeInfinity, 12d, false, new ConVarPlayback()).Vision, drawn,
                history.PlayedBefore(11, playthrough).Vision, history.PlayedBefore(12, playthrough).Vision)
            .ShouldBe((VisionModels.PyroFlag, VisionModels.PyroFlag, 0, VisionModels.PyroFlag));
    }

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
    /// **The render a corpse's gear was last drawn by is the LAST at its read count** (round 4, item 3): above the tick rate
    /// a second frame reading nothing new runs the first's `OnDataChanged`s (<c>cdll_client_int.cpp:2194</c>), here the
    /// goggles' registration, and renders again (`:2151`), so a corpse at 11 takes Pyro. The corpse's own frame is the FIRST
    /// render at its count, before those events. The control: without the second frame, the render before 11 is the one
    /// that drew nothing.
    /// </summary>
    /// <param name="twoRenders">Whether a second frame renders at 10's read count.</param>
    /// <param name="before">The vision flags drawn before a corpse at 11.</param>
    [TestCase(true, VisionModels.PyroFlag, TestName = "DrawnBefore_TwoRendersAtOneReadCount_TakesTheLast")]
    [TestCase(false, 0, TestName = "DrawnBefore_OneRenderAtAReadCount_TakesIt")]
    public void DrawnBefore_RendersAtOneReadCount_TakesTheLast(bool twoRenders, int before)
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Read(11).History;
        ConVarPlayback playback = new();
        history.FrameAt(9d, 10.5d, spectatePyrovision: false, playback);
        if (twoRenders)
        {
            history.FrameAt(10.5d, 10.75d, spectatePyrovision: false, playback);
        }

        history.DrawnBefore(11, playback).Vision.ShouldBe(before);
    }

    /// <summary>
    /// **A corpse's own frame is the FIRST render at its count** (round 4, item 3): of two renders at 10's count, the first
    /// drew before the goggles' registration and the second after. The control is the second's Pyro, which
    /// <see cref="LocalVisionHistory.DrawnBefore"/> finds, so the two renders differ and the first is told from the last.
    /// </summary>
    [Test]
    public void DrawnAt_TwoRendersAtOneReadCount_TakesTheFirst()
    {
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local)).Through(2, 9).Read(10, Item(5, Goggles, 1, Local)).Read(11).History;
        ConVarPlayback playback = new();
        history.FrameAt(9d, 10.5d, spectatePyrovision: false, playback);
        history.FrameAt(10.5d, 10.75d, spectatePyrovision: false, playback);

        (history.DrawnAt(10, playback).Vision, history.DrawnBefore(11, playback).Vision).ShouldBe((0, VisionModels.PyroFlag));
    }

    /// <summary>
    /// **The cvar a corpse's gear was drawn with is the one its render read** (round 4, item 2; `cdll_client_int.cpp:2151`,
    /// <c>c_baseanimating.cpp:3195</c>), for a local spectator under <c>tf_spectate_pyrovision</c>:
    /// <list type="bullet">
    /// <item>Turned on by a frame reading no new command (above the tick rate, or paused): the render before a corpse at 11
    /// is that frame's, drawn with it on.</item>
    /// <item>Turned on by a frame reading 10 and 11 at once, the corpse's: the render before it read through 9, drawn off.</item>
    /// <item>Turned on by a frame reading 10 alone: its render, the one before 11, drew with it on.</item>
    /// </list>
    /// Keying on the commands read before the change got the first two backwards. The corpse's own frame (`DrawnAt`) draws
    /// with its own value, and a host frame shown again renders once (`cdll_client_int.cpp:2151`, `:2194`): the show again
    /// replaces the show, its cvar the frame's, either way round (round 5, item 5).
    /// </summary>
    /// <param name="frames">Each frame's read tick, drawn tick and cvar, after one drawing 9 with it off; the last reads 11.</param>
    /// <param name="before">Whether the render before a corpse at 11 drew with Pyro.</param>
    /// <param name="own">Whether the render reading 11 did.</param>
    [TestCase("9 10 0|10 10.5 1|10.5 11 1", true, true, TestName = "DrawnBefore_ACvarFlipAboveTheTickRate_TakesTheFlip")]
    [TestCase("9 10 0|10 10 1|10 11 1", true, true, TestName = "DrawnBefore_ACvarFlipWhilePaused_TakesTheFlip")]
    [TestCase("9 11 1", false, true, TestName = "DrawnBefore_ACvarFlipInTheCorpsesFrameReadingTwoTicks_KeepsTheValueBefore")]
    [TestCase("9 10 1|10 11 1", true, true, TestName = "DrawnBefore_ACvarFlipAtTheTickBefore_TakesTheFlip")]
    [TestCase("9 10 0|10 11 1", false, true, TestName = "DrawnBefore_ACvarFlipInTheCorpsesFrame_KeepsTheValueBefore")]
    [TestCase("9 10 0|10 11 0|10 11 1", false, true, TestName = "DrawnAt_TheCorpsesFrameShownAgainWithTheCvarOn_TakesTheShowAgain")]
    [TestCase("9 10 0|10 11 1|10 11 0", false, false, TestName = "DrawnAt_TheCorpsesFrameShownAgainWithTheCvarOff_TakesTheShowAgain")]
    public void DrawnBefore_ACvarFlip_TakesTheValueItsRenderRead(string frames, bool before, bool own)
    {
        ArgumentNullException.ThrowIfNull(frames);
        LocalVisionHistory history = new VisionScript().Read(1, Player(Local, team: 1)).Through(2, 30).History;
        ConVarPlayback playback = new();
        history.FrameAt(8d, 9d, spectatePyrovision: false, playback);
        foreach (string frame in frames.Split('|'))
        {
            double[] read = [.. frame.Split(' ').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
            history.FrameAt(read[0], read[1], read[2] != 0, playback);
        }

        (history.DrawnBefore(11, playback).Vision, history.DrawnAt(11, playback).Vision)
            .ShouldBe((before ? VisionModels.PyroFlag : 0, own ? VisionModels.PyroFlag : 0));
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
    /// and back at 11. Read by one render — one host frame — the parity changed once and the providee is the same, so the
    /// local list keeps its order: goggles first. Rendered tick by tick, `FindAndFastRemove` moved the last provider into the
    /// goggles' place and the goggles came back at the tail — and so does a jump, which renders the playthrough once a tick
    /// (D270, B876; TF2's read loop of 99 read both packets in one render and kept the order).
    /// </summary>
    /// <param name="perTick">The control: a render per tick.</param>
    /// <param name="skip">Whether the frame is a jump to 13 rather than one playing host frame reading both packets.</param>
    /// <param name="expected">The local player's provider list as his last hook walked it.</param>
    [TestCase(false, false, new[] { 5, 7, 8 })]
    [TestCase(false, true, new[] { 8, 7, 5 })]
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
        VisionRenders full = new() { CheckpointRenders = 0 };
        VisionRenders checkpointed = new() { CheckpointRenders = every };
        Random random = new(873);
        double drawn = 1200d;

        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, drawn);

        for (int frame = 0; frame < 60; frame++)
        {
            double tick = random.Next(4) == 0 ? Math.Min(1200d, drawn + random.Next(1, 150)) : random.Next(1, 1200) + random.Next(2) * 0.5;
            AgreeWithAFullReplay(history, full, checkpointed, random.Next(4) == 0 && tick > drawn ? drawn : double.NegativeInfinity, tick);
            drawn = tick;
        }

        checkpointed.ReplayedRenders.ShouldBeLessThan(full.ReplayedRenders);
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
        VisionRenders full = new() { CheckpointRenders = 0 };
        VisionRenders checkpointed = every is { } spacing ? new() { CheckpointRenders = spacing } : new();
        checkpointed.CheckpointRenders.ShouldBe(every ?? VisionRenders.DefaultCheckpointRenders, "the control: the default spacing is the viewer's");

        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, first);

        for (double drawn = first; drawn < playTo; drawn += 50d)
        {
            AgreeWithAFullReplay(history, full, checkpointed, drawn, drawn + 50d);
        }

        int fullBefore = full.ReplayedRenders;
        int checkpointedBefore = checkpointed.ReplayedRenders;
        AgreeWithAFullReplay(history, full, checkpointed, double.NegativeInfinity, second);

        (checkpointed.ReplayedRenders - checkpointedBefore).ShouldBeLessThan(full.ReplayedRenders - fullBefore);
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
        VisionRenders renders = new() { CheckpointRenders = 1 };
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
        checkpointed.Logged.ShouldBe(full.Logged);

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

    /// <summary>
    /// **Only what a draw can reach is loaded** (D283 group F, round 3 item 6): a none-mode override stands before the pack
    /// and the translation, a pack before the translation, and the wire's model is the creation's. Each case is the others'
    /// control, and every model <c>Resolve</c> returns, for every flag and both conditions, here and at creation, is listed.
    /// </summary>
    /// <param name="none">The none-mode override, or null.</param>
    /// <param name="parachute">Whether it is a B.A.S.E. Jumper.</param>
    /// <param name="expected">The models listed, joined.</param>
    [TestCase("none", false, "pyro,none", TestName = "Reachable_ANoneOverride_ShadowsThePackTheTranslationAndTheWire")]
    [TestCase(null, true, "pyro,open,closed,wire", TestName = "Reachable_AParachute_ShadowsTheTranslation")]
    [TestCase(null, false, "pyro,world,worldPyro,wire", TestName = "Reachable_ATranslation_ListsBothAndTheWire")]
    public void Reachable_EveryChoice_ListsWhatResolveCanReturn(string? none, bool parachute, string expected)
    {
        VisionModels choices = new(
            null, "pyro", null, none, "world", "worldPyro", null, parachute ? 2 : null, parachute ? "open" : null,
            parachute ? "closed" : null, "wire");
        List<string> reachable = [.. choices.Reachable().OfType<string>()];
        IEnumerable<string> resolved =
            from vision in Enumerable.Range(0, 8)
            from weaponVision in Enumerable.Range(0, 2)
            from active in new[] { false, true }
            from chosen in new[] { choices, choices.AtCreation() }
            select chosen.Resolve("model", vision, weaponVision, active);

        (string.Join(",", reachable), string.Join(",", resolved.Except(reachable))).ShouldBe((expected, string.Empty));
    }
}
