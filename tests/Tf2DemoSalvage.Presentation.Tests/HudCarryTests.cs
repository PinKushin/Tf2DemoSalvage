using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The HUD state no reach bounds, carried on the host (<see cref="HudCarry"/>; D270, above Valve; D283 group G).</summary>
public sealed class HudCarryTests
{
    /// <summary>
    /// **A host landed by a seek carries the spectator tip's changes that one played there carries**: a point-of-view recorder
    /// who asked for class 4 has the spectator GUI opened at tick 110, so the tip changes there and each ten seconds on
    /// (`UpdateKeyLabels`, tf_spectatorgui.cpp:466-490), three times by 1500. The server turns `mp_tournament` on at 900, and
    /// a watcher with `cl_use_tournament_specgui` 1 then has the tournament layout, whose tip never updates: two changes.
    /// </summary>
    [Test]
    public void TipChanges_AHostLandedByASeek_AreTheOnesPlayingThereMade()
    {
        using DemoPlayback played = Playback();
        using DemoPlayback sought = Playback();

        for (int tick = 1; tick <= 1500; tick++)
        {
            played.AdvanceTo(tick, jumped: false).ShouldBeTrue();
        }

        // Somewhere else first, so the landing replaces a host that heard more.
        sought.AdvanceTo(1690, jumped: true).ShouldBeTrue();
        sought.AdvanceTo(1500, jumped: true).ShouldBeTrue();

        (HudCarry playthrough, HudCarry landed) = (Carry(played), Carry(sought));
        IReadOnlyList<HudStep> changes = playthrough.TipChanges(tournamentGui: false);

        changes.Select(static step => step.DesiredClass).ShouldBe([4, 4, 4]);
        (changes[1].CurTime - changes[0].CurTime).ShouldBe(10f, 0.016f);
        (changes[2].CurTime - changes[1].CurTime).ShouldBe(10f, 0.016f);
        playthrough.TipChanges(tournamentGui: true).ShouldBe(changes.Take(2));

        landed.TipChanges(tournamentGui: false).ShouldBe(changes);
        landed.TipChanges(tournamentGui: true).ShouldBe(changes.Take(2));
    }

    /// <summary>
    /// **A host landed by a seek carries every watcher's item walk** (`UpdateItemPanel`, tf_spectatorgui.cpp:928; D270, above
    /// Valve): whom a SourceTV camera follows is asked only at the reset frame, so each player's walk is carried from the tick
    /// they are first seen, the host's first — an item every eight seconds (534 ticks) and none once round. Player 1 has a
    /// knife, a hidden item, a revolver and a hat; 2 a flamethrower, a knife and a revolver. A camera asked for nobody follows
    /// 1; a roaming one, and a watcher with `cl_spec_carrieditems 0`, walk nobody. Red with the setting or the roaming camera
    /// not asked.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="first">Player 1's item there, or null for none.</param>
    /// <param name="second">Player 2's.</param>
    [TestCase(300, 200, 400)]
    [TestCase(700, 202, 200)]
    [TestCase(1300, 300, 202)]
    [TestCase(1800, null, null)]
    public void ItemWalk_AHostLandedByASeek_IsTheWatchersOfEachPlayer(int tick, int? first, int? second)
    {
        using DemoPlayback played = Playback(ItemDemo());
        using DemoPlayback sought = Playback(ItemDemo());

        for (int at = 1; at <= tick; at++)
        {
            played.AdvanceTo(at, jumped: false).ShouldBeTrue();
        }

        // Somewhere else first, so the landing replaces a host that walked further.
        sought.AdvanceTo(1890, jumped: true).ShouldBeTrue();
        sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();

        foreach (DemoPlayback playback in new[] { played, sought })
        {
            HudState state = HudStates.For(playback.Host) with { ObserverMode = 4 };
            HudCarry carry = Carry(playback);

            state.IsHltv.ShouldBeTrue("the control");
            Item(carry, state, 1).ShouldBe(first);
            Item(carry, state, 2).ShouldBe(second);
            Item(carry, state, null).ShouldBe(first, "unasked, the camera follows the lowest player");
            Item(carry, state with { ObserverMode = ObserverModes.Roaming }, 2).ShouldBeNull("a free camera watches nobody");
            Item(carry, state with { ConVars = state.ConVars with { Client = static name => name == TfItemWalk.CarriedItemsConVar ? "0" : null } }, 2)
                .ShouldBeNull("the watcher turned the panel off");
        }

        static int? Item(HudCarry carry, HudState state, int? spectating) => carry.ItemWalk(state, spectating).Item?.Item.DefinitionIndex;
    }

    /// <summary>
    /// **An event replayed after a seek hears the server's ConVars of its own tick** (B843): `net_SetConVar` is applied as its
    /// packet is read, so with `mp_tournament 1` set at 900 the state of a frame at 1500 answers 0 for tick 899, 1 from 900
    /// and 1 for the frame itself, on a host that played there and on one that sought there.
    /// </summary>
    [Test]
    public void For_AHostPastASet_AnswersTheServersConVarsOfEachTick([Values] bool jumped)
    {
        using DemoPlayback playback = Playback();

        for (int at = jumped ? 1500 : 1; at <= 1500; at++)
        {
            playback.AdvanceTo(at, jumped).ShouldBeTrue();
        }

        HudConVars conVars = HudStates.For(playback.Host).ConVars;

        (conVars.ServerAt(899).GetString("mp_tournament"), conVars.ServerAt(900).GetString("mp_tournament"), conVars.GetString("mp_tournament"))
            .ShouldBe(("0", "1", "1"));
    }

    /// <summary>
    /// **A host landed by a seek carries the chat's newest lines** (B1012; D270, above Valve): seventy said one every ten
    /// ticks, then a message of the server's and a centre print, so at 1500 the 64 newest that print, the oldest long out of the
    /// HUD's reach; the same as playing there kept, and none said after. One said once the host has forgotten every message
    /// before it is kept once.
    /// </summary>
    [Test]
    public void ChatMessages_AHostLandedByASeek_AreTheOnesPlayingThereKept()
    {
        byte[] demo = PovDemo(
        [
            .. Enumerable.Range(0, 70).Select(static at => Line(200 + (at * 10), SceneUserMessage.SayText, [0, (byte)(at + 1), 0, 1])),
            Line(895, SceneUserMessage.TextMsg, [3, .. "talk\0\0\0\0\0"u8]),
            Line(900, SceneUserMessage.TextMsg, [4, .. "centre\0\0\0\0\0"u8]),
            Line(1800, SceneUserMessage.SayText, [0, (byte)'z', 0, 1]),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900),
        ]);
        using DemoPlayback played = Playback(demo);
        using DemoPlayback sought = Playback(demo);

        for (int tick = 1; tick <= 1500; tick++)
        {
            played.AdvanceTo(tick, jumped: false).ShouldBeTrue();
        }

        // Somewhere else first, so the landing replaces a host that heard more.
        sought.AdvanceTo(1840, jumped: true).ShouldBeTrue();
        sought.Host.HudHeard.Messages.ShouldHaveSingleItem("the control: the ones before it forgotten").Tick.ShouldBe(1800);
        Carry(sought).ChatMessages.Select(static message => message.Tick).ToArray()[^3..].ShouldBe([890, 895, 1800]);
        sought.AdvanceTo(1500, jumped: true).ShouldBeTrue();

        int[] expected = [.. Enumerable.Range(7, 63).Select(static at => 200 + (at * 10)), 895];

        Carry(played).ChatMessages.Select(static message => message.Tick).ShouldBe(expected);
        Carry(sought).ChatMessages.Select(static message => message.Tick).ShouldBe(expected);

        static DemoCommand Line(int tick, int type, byte[] body) => SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol, tick, new UserMessage(type, type == SceneUserMessage.TextMsg ? "TextMsg" : "SayText", body.Length * 8, Body: body));
    }

    /// <summary>
    /// **A host landed by a seek carries what Mann vs. Machine's status heard** (B1235; D270, above Valve): the mission won at 300, long out of the HUD's
    /// reach, and nothing of what is said after.
    /// </summary>
    [Test]
    public void MannVsMachine_AHostLandedByASeek_IsWhatPlayingThereHeard()
    {
        byte[] demo = PovDemo(
            Said(300, 61, SceneUserMessage.MvmVictory, [1, 60]), Said(1800, 68, SceneUserMessage.MvmServerKickTimeUpdate, [99]), SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900));
        using DemoPlayback played = Playback(demo);
        using DemoPlayback sought = Playback(demo);

        for (int tick = 1; tick <= 1500; tick++)
        {
            played.AdvanceTo(tick, jumped: false).ShouldBeTrue();
        }

        sought.AdvanceTo(1840, jumped: true).ShouldBeTrue();
        float after = Carry(sought).MannVsMachine.ServerEnds;
        sought.AdvanceTo(1500, jumped: true).ShouldBeTrue();

        TfMannVsMachineHeard heard = Carry(played).MannVsMachine;
        (heard.Kicking, heard.ServerEnds > 60f, after > heard.ServerEnds).ShouldBe((true, true, true));
        Carry(sought).MannVsMachine.ShouldBe(heard);

        static DemoCommand Said(int tick, int id, string name, byte[] body) =>
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, new UserMessage(id, name, body.Length * 8, Body: body));
    }

    /// <summary>
    /// **A host landed by a seek carries who speaks, and since when** (`IsPlayerSpeaking`; D270, above Valve): the player in
    /// slot 2 has talked without a pause since tick 120 and the one in slot 1 since 400, so at 1500 both speak, 3 the first to
    /// join — starts far before anything the host still holds. A watcher with `voice_enable 0`, or whose `cl_voice_filter`
    /// names neither, hears nobody.
    /// </summary>
    [Test]
    public void SpeakingAt_AHostLandedByASeek_IsWhomPlayingThereHeard()
    {
        NeedsCelt();

        const int tick = 1500;
        using DemoPlayback played = Playback(VoiceDemo());
        using DemoPlayback sought = Playback(VoiceDemo());

        for (int at = 1; at <= tick; at++)
        {
            played.AdvanceTo(at, jumped: false).ShouldBeTrue();
        }

        // Somewhere else first, so the landing replaces a host that heard more.
        sought.AdvanceTo(1690, jumped: true).ShouldBeTrue();
        sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();

        foreach (DemoPlayback playback in new[] { played, sought })
        {
            HudCarry carry = Carry(playback);

            carry.Voices.Tick.ShouldBe(tick);
            carry.Voices.Refusal.ShouldBeNull();
            playback.Host.HudHeard.CoveredAfter.ShouldBeGreaterThan(400, "the control: both began before what the host holds");
            carry.Voices.Speech.ShouldBe(Carry(played).Voices.Speech);
            carry.Voices.Speech.Select(static speech => (speech.Entity, speech.EndTick)).ShouldBe([(3, VoiceSpeech.Open), (2, VoiceSpeech.Open)]);
            carry.Voices.Speech[0].StartTick.ShouldBeInRange(120, 135, "the pad: a tenth of a second");
            carry.SpeakingAt(tick, new HudConVars(null)).ShouldBe([2, 3], ignoreOrder: true);
            carry.SpeakingAt(200, new HudConVars(null)).ShouldBe([3]);
            carry.SpeakingAt(tick, new HudConVars(null, static name => name == ViewerSettings.VoiceEnableCommand ? "0" : null)).ShouldBeEmpty();
            carry.SpeakingAt(tick, new HudConVars(null, static name => name == "cl_voice_filter" ? "nobody" : null)).ShouldBeEmpty();
        }
    }

    /// <summary>Skips a test of <see cref="VoiceDemo"/> where celt is not built, as on a CI runner: who speaks is read from the decoded sound.</summary>
    internal static void NeedsCelt()
    {
        if (!CeltVoiceDecoder.IsAvailable)
        {
            Assert.Ignore("celt is not built on this machine - run tools/native-audio/build.ps1");
        }
    }

    /// <summary>
    /// **The state the carry steps on, its players unbuilt, reads what the HUD's whole state reads** (D293): the tip's inputs,
    /// equal at a tick with the GUI up and at one before it opened, and the players the host lists for their observer targets.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="shown">Whether the GUI is up there.</param>
    [TestCase(105, false)]
    [TestCase(500, true)]
    public void WithoutPlayers_OfAHost_ReadsWhatTheWholeStateReads(int tick, bool shown)
    {
        using DemoPlayback playback = Playback();
        List<(int Player, int Target)> targets = [];

        playback.AdvanceTo(tick, jumped: true).ShouldBeTrue();

        HudState whole = HudStates.For(playback.Host);

        playback.Host.ObserverTargetsInto(targets);

        (whole.SpectatorGuiShown, whole.DesiredPlayerClass, whole.Players?.Count).ShouldBe((shown, 4, 1), "the control");
        HudStep.Of(HudStates.WithoutPlayers(playback.Host)).ShouldBe(HudStep.Of(whole));
        targets.ShouldBe(whole.Players!.Select(static player => (player.EntityIndex, player.ObserverTarget ?? 0)));
    }

    /// <summary>
    /// What opened the panel at a round's end is carried past the HUD's reach till the next round (B1309): a seek to 1500 has the one of 300, one to 1840 has
    /// none, and the HUD that lands there has it up, its score counted up already and without the sound.
    /// </summary>
    [Test]
    public void WinPanel_AHostLandedByASeek_IsTheOnePlayingThereHasUp()
    {
        GameEventListMessage events = new(
        [
            new GameEventDefinition(
                1, TfWinPanel.Opens, [new("winning_team", GameEventValueType.Byte), new("round_complete", GameEventValueType.Byte), new("red_score", GameEventValueType.Short)]),
            new GameEventDefinition(2, "teamplay_round_start", [new("full_reset", GameEventValueType.Bool)]),
        ]);
        byte[] demo = PovDemo(
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 300,
                new NetTickMessage(300, 0, 0),
                events,
                new GameEventMessage(1, TfWinPanel.Opens, new Dictionary<string, object?> { ["winning_team"] = (byte)2, ["round_complete"] = (byte)1, ["red_score"] = (short)3 })),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1600, events, new GameEventMessage(2, "teamplay_round_start", new Dictionary<string, object?> { ["full_reset"] = true })),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900));
        using DemoPlayback played = Playback(demo);
        using DemoPlayback sought = Playback(demo);

        for (int tick = 1; tick <= 1500; tick++)
        {
            played.AdvanceTo(tick, jumped: false).ShouldBeTrue();
        }

        sought.AdvanceTo(1840, jumped: true).ShouldBeTrue();
        Carry(sought).WinPanel.ShouldBeNull();
        sought.AdvanceTo(1500, jumped: true).ShouldBeTrue();

        SceneGameEvent opened = Carry(played).WinPanel.ShouldNotBeNull();
        (opened.Tick, opened.GetInt("winning_team")).ShouldBe((300, 2));
        Carry(sought).WinPanel.ShouldNotBeNull().Tick.ShouldBe(300);

        string rows = string.Concat(
            from row in (string[])["Player1", "Player2", "Player3"] from part in (string[])["Name", "Class", "Score"] select Block(row + part, "CExLabel"));
        string grounds = Block("BlueScoreBG", "EditablePanel") + Block("RedScoreBG", "EditablePanel");
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost($"R {{ {Block("TeamScoresPanel", "EditablePanel", grounds)} {Block("WinPanelBGBorder", "EditablePanel")} {rows} }}");
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;
        HudState state = new(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1, Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3, LifeState: 0)])
        {
            ScoreboardPlayers = [], Rules = SceneGameRules.Unsent with { Koth = true },
        };

        for (int frame = 0; frame < 3; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state, reset: frame == 0);
        }

        // Of "mid" with it: the points, at 60 of priority, go for its 70, and the timers of a king of the hill, at 80, stay.
        (hud.ObjectiveStatus.Visible, hud.KothTimeStatus.Visible).ShouldBe((false, true));
        (hud.WinPanel.Visible, ((VguiEditablePanel)hud.WinPanel.FindChildByName("TeamScoresPanel")!).DialogVariable("redteamscore")).ShouldBe((true, "3"));
        said.ShouldBeEmpty();
        VguiHud.ListensFor.IsSupersetOf(TfWinPanel.ListensFor).ShouldBeTrue();

        host.BeginFrame(640, 480);
        hud.Frame(state, HudEventFeed.ResolveFrame([opened with { Name = "teamplay_round_start" }], string.Empty));
        hud.WinPanel.ShouldDraw(state).ShouldBeFalse();

        for (int frame = 0; frame < 2; frame++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state);
        }

        hud.ObjectiveStatus.Visible.ShouldBeTrue("the next round has its points again");

        // Inside the two seconds the sound is to come, once; from there to where no panel is, or on past them with the event in the HUD's reach, not at all.
        Landed(330, 3f).ShouldBe((true, 1));
        Land(330);
        Landed(1840, 3f).ShouldBe((false, 0));
        Land(330);
        Landed(1500, 3f).ShouldBe((true, 0));

        static string Block(string name, string control, string inside = "") =>
            $"\"{name}\" {{ \"ControlName\" \"{control}\" \"fieldName\" \"{name}\" \"visible\" \"1\" {inside} }} ";

        (bool Up, int Sounds) Landed(int tick, float later)
        {
            HudState at = Land(tick);

            for (int frame = 0; frame < 2; frame++)
            {
                host.BeginFrame(640, 480);
                hud.Frame(at with { CurTime = at.CurTime + later });
            }

            return (hud.WinPanel.Visible, said.Count);
        }

        HudState Land(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            said.Clear();
            HudState at = state with { CurTime = sought.Host.CurTime };
            host.BeginFrame(640, 480);
            hud.Frame(at, HudEventFeed.ResolveFrame(tick < 1600 ? [opened] : [], string.Empty), reset: true);
            return at;
        }
    }

    /// <summary>
    /// A notice that stands for twenty seconds is carried likewise (B1309): told at 300, it is up at 1500, eighteen seconds on, and gone at 1700; and before it
    /// was told there is none.
    /// </summary>
    [Test]
    public void Notice_AHostLandedByASeek_IsTheOnePlayingThereHasUp()
    {
        using DemoPlayback sought = Playback(PovDemo(
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 300, new NetTickMessage(300, 0, 0), new UserMessage(26, SceneUserMessage.HudNotify, 16, Body: new byte[] { 25, 0 })),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900)));
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };

        (Landed(1700), Landed(1500), Landed(200)).ShouldBe((false, true, false));

        bool Landed(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            host.BeginFrame(640, 480);
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1), reset: true);
            host.BeginFrame(640, 480);
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1));
            return hud.Notifications.Visible;
        }
    }

    /// <summary>
    /// A sudden death is carried likewise (B1309): up at 1200 for one told of at 300, gone at 1400 and not there before; and a HUD that plays on hears of it. That the
    /// server waits for players, told of at 300 too, is up at 1400 still, for nothing ended it.
    /// </summary>
    [Test]
    public void Stalemate_AHostLandedByASeek_IsTheOnePlayingThereHasUp()
    {
        using DemoPlayback sought = Playback(PovDemo(
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 300, new NetTickMessage(300, 0, 0),
                new GameEventListMessage(
                [
                    new GameEventDefinition(1, TfHudStalemate.Opens, [new("reason", GameEventValueType.Byte)]), new GameEventDefinition(2, "teamplay_waiting_begins", []),
                ]),
                new GameEventMessage(1, TfHudStalemate.Opens, new Dictionary<string, object?> { ["reason"] = (byte)1 }),
                new GameEventMessage(2, "teamplay_waiting_begins", new Dictionary<string, object?>())),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900)));
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };

        (Landed(1200), Landed(1400), Landed(200)).ShouldBe((true, false, false));
        VguiHud.ListensFor.ShouldContain(TfHudStalemate.Opens);

        Landed(310).ShouldBeTrue();
        SceneGameEvent told = sought.Host.HudHeard.Events.Single(static fired => fired.Name == TfHudStalemate.Opens);
        Landed(200).ShouldBeFalse();
        hud.WaitingForPlayers.Visible.ShouldBeFalse();
        Landed(1400).ShouldBeFalse();
        hud.WaitingForPlayers.Visible.ShouldBeTrue();
        told = told with { World = told.World! with { CurTime = sought.Host.CurTime } };
        Frame(HudEventFeed.ResolveFrame([told, told with { Name = "teamplay_waiting_ends" }], string.Empty), reset: false);
        Frame(null, reset: false);
        (hud.Stalemate.Visible, hud.WaitingForPlayers.Visible).ShouldBe((true, false));
        VguiHud.ListensFor.IsSupersetOf(TfWaitingForPlayersPanel.ListensFor).ShouldBeTrue();

        bool Landed(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            Frame(null, reset: true);
            return hud.Stalemate.Visible;
        }

        void Frame(IReadOnlyList<HudGameEvent>? fired, bool reset)
        {
            host.BeginFrame(640, 480);
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1), fired, reset);
        }
    }

    /// <summary>
    /// A recording that begins in the middle of a sudden death is told of it by its own client, as of one who joined then (teamplayroundbased_gamerules.cpp:3749-3760);
    /// one that begins in another state is not.
    /// </summary>
    /// <param name="round">The state of the round as the recording begins.</param>
    /// <param name="told">Whether it is told.</param>
    [TestCase(HudState.RoundStateStalemate, true)]
    [TestCase(HudState.RoundStateRunning, false)]
    public void Stalemate_ARecordingThatBeginsInOne_IsToldAtOnce(int round, bool told)
    {
        using DemoPlayback played = Playback(SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, (round, 0, -1), alwaysLoser: false, new SyntheticPlayer.GestureSnapshot(100, 0f, 0), new SyntheticPlayer.GestureSnapshot(101, 0f, 0)));
        played.AdvanceTo(100, jumped: false).ShouldBeTrue();
        float at = played.Host.CurTime;
        played.AdvanceTo(101, jumped: false).ShouldBeTrue();

        Carry(played).Stalemate.ShouldBe(told ? (0, at) : null);
    }

    /// <summary>
    /// A server's words on the screen are carried likewise (B1309): said at 300 for 20 seconds, they are up at 1500 and once alone at 300 itself, whose own message the
    /// carry has heard; not at 1700 nor before; and a HUD that plays on hears them. The line in the middle of the screen goes with a seek.
    /// </summary>
    [Test]
    public void Words_AHostLandedByASeek_AreTheOnesPlayingThereHasUp()
    {
        byte[] body = [0, .. new byte[25], .. BitConverter.GetBytes(20f), .. BitConverter.GetBytes(0f), (byte)'a', 0];
        using DemoPlayback sought = Playback(PovDemo(
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 300, new NetTickMessage(300, 0, 0), new UserMessage(21, SceneUserMessage.HudMsg, body.Length * 8, Body: body)),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900)));
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };
        int cleared = 0;
        hud.Chat.CenterPrint = (text, _) => cleared += text is null ? 1 : 0;

        (Landed(1700), Landed(1500), Landed(300), Landed(200)).ShouldBe((0, 1, 1, 0));
        cleared.ShouldBe(4);
        Frame(reset: false);
        hud.Message.Slots.Up.Count().ShouldBe(1);

        int Landed(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            Frame(reset: true, tick == 300);
            hud.Message.Visible.ShouldBe(hud.Message.Slots.Any);
            return hud.Message.Slots.Up.Count();
        }

        void Frame(bool reset, bool told = true)
        {
            host.BeginFrame(640, 480);
            hud.Frame(
                new HudState(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1), reset: reset,
                userMessages: told ? [new SceneUserMessage(300, 27, body) { Name = SceneUserMessage.HudMsg }] : []);
        }
    }

    /// <summary>
    /// `ResetHUD`, which comes each time the recorder is put into the world, takes away a server's words and the panel of the round before (hud_msg.cpp:24,
    /// message.cpp:232, tf_hud_winpanel.cpp:72; B1309): where a seek lands past it, and in a HUD that plays on.
    /// </summary>
    [Test]
    public void ResetHud_ARespawn_TakesAwayWhatWasUp()
    {
        byte[] body = [0, .. new byte[25], .. BitConverter.GetBytes(20f), .. BitConverter.GetBytes(0f), (byte)'a', 0];
        using DemoPlayback sought = Playback(PovDemo(
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 300, new NetTickMessage(300, 0, 0),
                new GameEventListMessage([new GameEventDefinition(1, TfWinPanel.Opens, [new("winning_team", GameEventValueType.Byte)])]),
                new GameEventMessage(1, TfWinPanel.Opens, new Dictionary<string, object?> { ["winning_team"] = (byte)2 }),
                new UserMessage(21, SceneUserMessage.HudMsg, body.Length * 8, Body: body)),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 600, new UserMessage(6, SceneUserMessage.ResetHud, 8, Body: new byte[1])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900)));

        (Up(500), Up(700)).ShouldBe(((true, true), (false, false)));

        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        SceneUserMessage words = new(500, 21, body) { Name = SceneUserMessage.HudMsg }, reset = new(600, 6, new byte[1]) { Name = SceneUserMessage.ResetHud };
        Frame(words);
        hud.Message.Slots.Any.ShouldBeTrue();
        Frame(reset, words);
        hud.Message.Slots.Up.Count().ShouldBe(1, "what comes after it in the same packet stays");
        Frame(reset);
        hud.Message.Slots.Any.ShouldBeFalse();

        // A landing on its very tick resets what that tick's earlier messages began.
        sought.AdvanceTo(600, jumped: true).ShouldBeTrue();
        SceneUserMessage hurt = new(600, 20, default) { Name = SceneUserMessage.DamageName, Damage = new SceneDamage(50, new System.Numerics.Vector3(9f, 0f, 0f), 10f) };
        hud.CarryBefore = () => Carry(sought);
        (Hurt(hurt), Hurt(hurt, reset)).ShouldBe((true, false));

        bool Hurt(params SceneUserMessage[] told)
        {
            host.BeginFrame(640, 480);
            HudState state = new(true, true, 0, 100, true, 100, 150, 10f, 2, LocalIndex: 1);
            hud.Frame(state, reset: true, userMessages: told);
            return hud.DamageIndicator.ShouldDraw(state);
        }

        (bool, bool) Up(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            return (Carry(sought).Words.Any, Carry(sought).WinPanel is not null);
        }

        void Frame(params SceneUserMessage[] told)
        {
            host.BeginFrame(640, 480);
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, 10f, 2, LocalIndex: 1), userMessages: told);
        }
    }

    /// <summary>Arena's two leaders and the stopwatch's clock hear their events of the HUD (B1309), and a seek takes the first away.</summary>
    [Test]
    public void Think_TheEventsOfTheNewPanels_ReachThem()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 10f, 2, LocalIndex: 1) { Rules = SceneGameRules.Unsent with { GameType = SceneGameRules.GameTypeArena } };
        Frame(false, Told(TfHudArenaVsPanel.Shows, ("show", true)), Told("teamplay_timer_time_added", ("timer", 0), ("seconds_added", 30)));
        Frame(false);
        (hud.ArenaVs.Visible, hud.StopWatch.TimePanel.Added).ShouldBe((true, 1));
        Frame(true);
        hud.ArenaVs.Visible.ShouldBeFalse();
        VguiHud.ListensFor.ShouldContain(TfHudArenaVsPanel.Shows);

        HudGameEvent Told(string name, params (string Name, object Value)[] fields) => new(
            new SceneGameEvent(0, name, fields.ToDictionary(static field => field.Name, static object? (field) => field.Value), new Dictionary<int, PlayerInfo>()) { Read = 0 },
            10f, [], 1, state.Rules, string.Empty, 0);

        void Frame(bool reset, params HudGameEvent[] fired)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state, fired, reset);
        }
    }

    /// <summary>Which teams the panel before a match has told of as ready is carried (B1309): as it stands in a tournament that waits, and not of a server that holds none.</summary>
    [TestCase("1", true)]
    [TestCase("0", false)]
    public void TeamsReady_AWaitingTournament_IsCarried(string tournament, bool carried)
    {
        using DemoPlayback sought = Playback(SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(SyntheticPlayer.DemoWithRoundTimer(paused: false, redReady: true).AsMemory(DemoHeader.SizeBytes))
                    .Where(static command => command.Type != DemoCommandType.Stop),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 150, new SetConVarMessage([new KeyValuePair<string, string>("mp_tournament", tournament)])),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 200),
            ])));

        sought.AdvanceTo(120, jumped: true).ShouldBeTrue();
        Carry(sought).TeamsReady.ShouldBe((false, false), "the control: ready, and no tournament yet");

        sought.AdvanceTo(190, jumped: true).ShouldBeTrue();
        Carry(sought).TeamsReady.ShouldBe((carried, false));
    }

    /// <summary>
    /// When a stopwatch's card may be up is carried (B1309): of a round that began at 150 a second after, by the teams' sides and scores, to a landing past the
    /// HUD's reach but inside the card's fifteen seconds, and not past those; and where there is no tournament, never.
    /// </summary>
    [TestCase("1", 1060, true)]
    [TestCase("1", 1260, false)]
    [TestCase("0", 1060, false)]
    public void StopWatchGoal_ARoundOfAStopwatchMatch_IsCarried(string tournament, int landing, bool up)
    {
        using DemoPlayback sought = Playback(SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(SyntheticPlayer.DemoWithRoundTimer(paused: false, sides: true).AsMemory(DemoHeader.SizeBytes))
                    .Where(static command => command.Type != DemoCommandType.Stop),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 140, new SetConVarMessage([new KeyValuePair<string, string>("mp_tournament", tournament)])),
                SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol, 150,
                    new GameEventListMessage([new GameEventDefinition(1, "teamplay_round_start", [new GameEventField("full_reset", GameEventValueType.Bool)])]),
                    new GameEventMessage(1, "teamplay_round_start", new Dictionary<string, object?> { ["full_reset"] = true })),
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1300),
            ])));

        sought.AdvanceTo(landing, jumped: true).ShouldBeTrue();

        Carry(sought).StopWatchGoal.IsUp(sought.Host.CurTime).ShouldBe(up);
    }

    /// <summary>
    /// What a round asks for is carried since the round is longer than the HUD's reach (B1309): a HUD landed 13.5 seconds into it has the card, one at 18 has not,
    /// though the round still runs, and one back at 13.5 has it again.
    /// </summary>
    [Test]
    public void TeamGoal_AHostLandedByASeek_IsUpForTheRoundsFirstFifteenSeconds()
    {
        using DemoPlayback sought = Playback(SyntheticPlayer.DemoOfGestures(
            0.015f, team: 2, playerClass: 3, (HudState.RoundStateRunning, 0, -1), alwaysLoser: false,
            [.. new[] { 100, 101, 1000, 1300 }.Select(static tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, 0) { RecorderSlot = 0 })]));
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };

        (Landed(1000), Landed(1300), Landed(1000)).ShouldBe((true, false, true));

        bool Landed(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            host.BeginFrame(640, 480);
            SceneGameRules rules = sought.Host.Frame.ShouldNotBeNull().Rules;
            rules.GoalOf(2).ShouldBe("#Goal");
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, sought.Host.CurTime, 2, LocalIndex: 1) { Rules = rules, RoundState = HudState.RoundStateRunning }, reset: true);
            return hud.TeamGoal.Visible;
        }
    }

    /// <summary>A server's hints and its menu hear their messages, and the hint its event too, of the HUD (B1309); a seek takes the menu away.</summary>
    [Test]
    public void Think_AServersHintsAndItsMenu_ReachThem()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        HudState state = new(true, true, 0, 100, true, 100, 150, 10f, 2, LocalIndex: 1);
        List<string> heard = [];
        hud.Viewport.SoundEmitter = heard.Add;
        VguiHud.ListensFor.ShouldContain(TfHudHintDisplay.Tells);

        Frame(false, [], (SceneUserMessage.HintText, [(byte)'a', 0]), (SceneUserMessage.KeyHintText, [1, (byte)'b', 0]), (SceneUserMessage.ShowMenu, [1, 0, 0, 0, (byte)'c', 0]));
        (Said(hud.Hint), Said(hud.KeyHint), hud.Menu.ShouldDraw(state)).ShouldBe(("a", "b", true));
        Frame(
            false,
            [new HudGameEvent(
                new SceneGameEvent(0, TfHudHintDisplay.Tells, new Dictionary<string, object?> { ["hintmessage"] = "d" }, new Dictionary<int, PlayerInfo>()) { Read = 0 },
                10f, [], 1, default, string.Empty, 0)]);
        (Said(hud.Hint), heard.Count(static sound => sound == "Hud.Hint")).ShouldBe(("d", 2));
        Frame(
            false,
            [new HudGameEvent(
                new SceneGameEvent(0, TfHudTeamSwitch.Tells, new Dictionary<string, object?> { ["player"] = 1, ["team"] = 3 }, new Dictionary<int, PlayerInfo>()) { Read = 0 },
                10f, [], 1, default, string.Empty, 0)]);
        hud.TeamSwitch.ShouldDraw(state).ShouldBeTrue();
        VguiHud.ListensFor.ShouldContain(TfHudTeamSwitch.Tells);
        Frame(true, []);
        hud.Menu.ShouldDraw(state).ShouldBeFalse();
        hud.KeyHint.ShouldDraw(state).ShouldBeFalse();
        hud.TeamSwitch.ShouldDraw(state).ShouldBeFalse();
        hud.Hint.Children.Count.ShouldBe(1, "nothing of the hint goes on fading out");

        static string Said(VguiPanel panel) => panel.Children.OfType<VguiLabel>().Last().Text;

        void Frame(bool reset, HudGameEvent[] fired, params (string Name, byte[] Body)[] told)
        {
            host.BeginFrame(640, 480);
            hud.Frame(state, fired, reset, userMessages: [.. told.Select(static one => new SceneUserMessage(0, 0, one.Body) { Name = one.Name })]);
        }
    }

    /// <summary>
    /// Arena's panel is carried likewise (B1309): a HUD landed at 700, six seconds after the round, has it up with its sides changed and without a sound, one
    /// at 1840 has none; and a HUD that plays on hears what arena's own message and event say.
    /// </summary>
    [Test]
    public void ArenaWinPanel_AHostLandedByASeek_IsTheOnePlayingThereHasUp()
    {
        GameEventListMessage events = new(
        [
            new GameEventDefinition(1, TfArenaWinPanel.Opens, [new("winning_team", GameEventValueType.Byte), new("winreason", GameEventValueType.Byte)]),
            new GameEventDefinition(2, "teamplay_round_start", [new("full_reset", GameEventValueType.Bool)]),
        ]);
        byte[] demo = PovDemo(
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 300, new NetTickMessage(300, 0, 0), events,
                new GameEventMessage(1, TfArenaWinPanel.Opens, new Dictionary<string, object?> { ["winning_team"] = (byte)2, ["winreason"] = (byte)2 })),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1600, events, new GameEventMessage(2, "teamplay_round_start", new Dictionary<string, object?> { ["full_reset"] = true })),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900));
        using DemoPlayback sought = Playback(demo);

        const string Rows = "\"WinPanelBG\" { \"ControlName\" \"ImagePanel\" \"fieldName\" \"WinPanelBG\" \"visible\" \"1\" }";
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost($"R {{ {Rows} }}");
        VguiHud hud = new(host, new EntityModelSet()) { CarryBefore = () => Carry(sought) };
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;
        HudState state = new(true, true, 0, 100, true, 100, 150, 0f, 2, LocalIndex: 1, Players: [new ScenePlayer(1, 0f, 0f, 0f, 2, 100, 3, LifeState: 0)])
        {
            ScoreboardPlayers = [], RoundState = HudState.RoundStateTeamWin, Rules = SceneGameRules.Unsent with { GameType = SceneGameRules.GameTypeArena },
        };

        Landed(1840).ShouldBeFalse();
        Landed(900).ShouldBeTrue();
        hud.ArenaWinPanel.FindChildByName("ArenaWinPanelWinnersPanel")!.Visible.ShouldBeFalse("half of the time to the next round is over");
        hud.ObjectiveStatus.Visible.ShouldBeFalse("nothing of \"mid\" is there with it");
        said.ShouldBeEmpty();
        VguiHud.ListensFor.IsSupersetOf([.. TfArenaWinPanel.ListensFor, TfHudArenaNotification.RoundStarts]).ShouldBeTrue();

        SceneGameEvent opened = Carry(sought).ArenaWinPanel.ShouldNotBeNull();
        Play([opened with { Name = "teamplay_round_start" }, opened with { Name = TfHudArenaNotification.RoundStarts }], []);
        hud.ArenaWinPanel.Visible.ShouldBeFalse();
        said.ShouldBe(["Ambient.Siren"]);
        Play([], [new SceneUserMessage(900, 20, new byte[] { 4, 0 }) { Name = SceneUserMessage.HudNotify }]);
        hud.Notifications.Visible.ShouldBeTrue();
        hud.Notifications.Reset();
        Play([], []);
        hud.Notifications.Visible.ShouldBeFalse();
        Play([], [new SceneUserMessage(900, 21, new byte[] { (byte)'a', 0, 0, 2 }) { Name = SceneUserMessage.HudNotifyCustom }]);
        hud.Notifications.Visible.ShouldBeTrue();
        Play([opened], [new SceneUserMessage(900, 60, new byte[] { 1, 1 }) { Name = SceneUserMessage.HudArenaNotify }]);
        (hud.ArenaWinPanel.Visible, hud.ArenaNotification.Visible).ShouldBe((true, true));
        hud.Notifications.Visible.ShouldBeFalse("it is of \"mid\", which the panel hides");

        bool Landed(int tick)
        {
            sought.AdvanceTo(tick, jumped: true).ShouldBeTrue();
            state = state with { CurTime = sought.Host.CurTime };

            for (int frame = 0; frame < 3; frame++)
            {
                Tick();
                hud.Frame(state, reset: frame == 0);
            }

            return hud.ArenaWinPanel.Visible;
        }

        // The clock the panel's ticks run on, which no seek sets back.
        void Tick()
        {
            state = state with { RealTime = state.RealTime + 1f };
            host.BeginFrame(640, 480);
        }

        void Play(IReadOnlyList<SceneGameEvent> fired, IReadOnlyList<SceneUserMessage> messages)
        {
            for (int frame = 0; frame < 3; frame++)
            {
                Tick();
                hud.Frame(state, frame == 0 ? HudEventFeed.ResolveFrame(fired, string.Empty) : [], userMessages: frame == 0 ? messages : []);
            }
        }
    }

    private static HudCarry Carry(DemoPlayback playback) => playback.Host.Hud.ShouldBeOfType<HudCarry>();

    /// <summary>
    /// A point-of-view demo whose recorder, who asked for class 4, enters at tick 100 — a host reads a whole file at once until
    /// a snapshot connects it — with a packet every tick, these among them.
    /// </summary>
    /// <param name="packets">The packets.</param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] PovDemo(params DemoCommand[] packets) =>
        SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(SyntheticPlayer.DemoWithItemEffectMeterFields(sourceTv: false, resource: true).AsMemory(DemoHeader.SizeBytes))
                    .Where(static command => command.Type != DemoCommandType.Stop).Concat(packets).OrderBy(static command => command.Tick),
            ]));

    /// <summary>
    /// A SourceTV demo whose two players enter at tick 100 with the items of <see cref="VguiHudSpectatorGuiTests.Schema"/>, a
    /// packet every tick to 1900: 1 the knife 200, the hidden 201, the revolver 202 and the hat 300; 2 the flamethrower 400, the
    /// knife and the revolver.
    /// </summary>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] ItemDemo() => SyntheticEffects.WithAPacketEveryTick(SyntheticDemo.From(
        SyntheticDemo.DefaultProtocol,
        [
            .. DemoCommandReader.Read(SyntheticPlayer.DemoWithLoadout(
                    [(30, 200), (31, 201), (32, 202)], [(40, 300)], second: [(50, 400), (51, 200), (52, 202)]).AsMemory(DemoHeader.SizeBytes))
                .Where(static command => command.Type != DemoCommandType.Stop),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1900),
        ]));

    /// <summary>
    /// The recorder's demo above with two players talking to its end, slot 2 from tick 120 and slot 1 from 400: a packet of
    /// 1536 samples at 22050 every four ticks, more than the four play.
    /// </summary>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] VoiceDemo() => PovDemo(
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 110, new VoiceInitMessage("vaudio_celt", 255, 22050)),
            .. Enumerable.Range(0, 395).Select(static packet => 120 + (packet * 4)).Select(static tick => SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                [.. (tick >= 400 ? new[] { 2, 1 } : [2]).Select(static slot => new VoiceDataMessage(slot, 0, 3 * 64 * 8, new byte[3 * 64]))])),
        ]);

    /// <summary>The recorder's demo above, the spectator GUI opened and the tournament turned on in it.</summary>
    private static DemoPlayback Playback()
    {
        byte[] menu = [.. "specgui\0"u8, 1, 0];

        return Playback(PovDemo(
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 110, new UserMessage(12, "VGUIMenu", menu.Length * 8, Body: menu)),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 900, new SetConVarMessage([new KeyValuePair<string, string>("mp_tournament", "1")])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1700)));
    }

    /// <summary>A demo on a playback made as the viewer makes it, its walk run to the end so no jump waits on it.</summary>
    private static DemoPlayback Playback(byte[] demo)
    {
        DemoPlayback playback = new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            static _ => new ClientEntityList(static _ => false),
            0.5d,
            hud: static () => new HudCarry(static () => VguiHudSpectatorGuiTests.Schema));

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        return playback;
    }
}
