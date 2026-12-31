using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// **The HUD's state that no reach bounds, carried on the host** (D270, above Valve; D283 group G): what playing from the
/// demo's first tick leaves in a HUD element and nothing within the HUD's reach rebuilds. The host steps it after every frame
/// that ran a tick and copies it with itself, so a host landed by a seek holds what one played there holds, and the HUD's
/// reset frame reads it back.
/// </summary>
/// <remarks>
/// It keeps nothing that depends on the
/// watcher's settings or camera: each is applied as the reset frame reads the carry, so one changed mid-demo is right.
/// </remarks>
/// <param name="items">The item schema, asked each step since the install can arrive after the demo; null for none.</param>
public sealed class HudCarry(Func<ItemSchema?>? items = null) : IHostHud
{
    /// <summary>The duck level-up's game event.</summary>
    private const string DuckLevelUp = "duck_xp_level_up";

    private const string TournamentGui = "cl_use_tournament_specgui";

    /// <summary>A little under the tenth of a second between two ticks of Mann vs. Machine's panel, for two times as `float`s can be apart by less than that.</summary>
    private const float PanelPace = 0.095f;

    // The walks not of a named player: of nobody (a free camera), and of whom the spectator follows by itself — on
    // SourceTV `SpectatorTarget.Choose`'s, on a point-of-view demo the recorder's own observer target.
    private const int Nobody = 0;
    private const int Unasked = -1;

    private readonly List<HudStep> _tips = [];
    private readonly List<HudStep> _tournamentTips = [];
    private TfTipClock _tipClock;
    private TfTipClock _tournamentTipClock;

    /// <summary>
    /// The item walk a watcher of each player since the demo's first tick has, by entity index, and the two above: whom he
    /// watches is asked only at the reset frame, so every answer is walked.
    /// </summary>
    private readonly Dictionary<int, TfItemWalk> _itemWalks = new() { [Nobody] = default, [Unasked] = default };
    private readonly Dictionary<int, int> _observerTargets = [];

    /// <summary>This frame's targets, kept so a frame allocates none.</summary>
    private readonly List<(int Player, int Target)> _targets = [];

    /// <summary>The last event heard, by the command that read it (<see cref="SceneGameEvent.Read"/>).</summary>
    private int _heard = int.MinValue;

    /// <summary>
    /// The duck level-ups <see cref="MakesABanner"/> passes so far: each draws the streak notice's own stream once
    /// (`#Msg_DuckLevelup1-3`), so their count is where that stream stands.
    /// </summary>
    public int DuckBanners { get; private set; }

    /// <summary>
    /// How many chat messages, and how many events, are kept: each prints a row at least, and a page of chat holds about ten.
    /// ponytail: a layout whose chat shows more rows than this would start its text higher; keep more then.
    /// </summary>
    private const int ChatKept = 64;

    private readonly List<SceneUserMessage> _chatMessages = [];
    private readonly List<SceneGameEvent> _chatEvents = [];

    /// <summary>The last user message heard, by reference: it carries no order of reading but its place in the host's list.</summary>
    private SceneUserMessage? _heardMessage;

    /// <summary>The newest user messages that print to the chat so far, oldest first (<see cref="TfHudChat.Prints(SceneUserMessage)"/>; B1012).</summary>
    public IReadOnlyList<SceneUserMessage> ChatMessages => _chatMessages;

    /// <summary>The newest events that print to the chat so far, oldest first (<see cref="TfHudChat.Prints(SceneGameEvent)"/>; B1012).</summary>
    public IReadOnlyList<SceneGameEvent> ChatEvents => _chatEvents;

    /// <summary>What opened the panel at the end of a round that is up, 15 seconds and more; null while none is (<see cref="TfWinPanel"/>, B1309).</summary>
    public SceneGameEvent? WinPanel { get; private set; }

    /// <summary>The same of arena's (<see cref="TfArenaWinPanel"/>, B1309).</summary>
    public SceneGameEvent? ArenaWinPanel { get; private set; }

    /// <summary>
    /// Why the last sudden death began and when, told of for 15 seconds (<see cref="TfHudStalemate"/>, B1309). One who joins, or whose recording begins, in the middle
    /// of it is told by his own client, as the rules are made (teamplayroundbased_gamerules.cpp:3749-3760).
    /// </summary>
    public (int Reason, float At)? Stalemate { get; private set; }

    /// <summary>The name of the last event of waiting for players, which lasts as long as nobody comes (<see cref="TfWaitingForPlayersPanel"/>, B1309).</summary>
    public string? Waiting { get; private set; }

    /// <summary>
    /// Since when what the recorder's team has to do is up (<see cref="TfHudTeamGoal"/>, B1309). *Interpolated*: as of a HUD nothing hides; where something
    /// did, playing counts its fifteen seconds anew and a seek does not.
    /// </summary>
    public TeamGoalClock TeamGoal { get; private set; }

    /// <summary>Since when what a stopwatch's sides have to beat may be up (<see cref="TfHudTeamGoalTournament"/>, B1309).</summary>
    public StopWatchGoalClock StopWatchGoal { get; private set; }

    /// <summary>Which teams were ready as the panel before a match last looked (<see cref="TfHudTournament"/>, B1309): a change is heard.</summary>
    public (bool Red, bool Blue) TeamsReady { get; private set; }

    /// <summary>Until when the word of a changed team has its place.</summary>
    private float _switchedUntil = float.MinValue;

    /// <summary>Whether the rules have been made.</summary>
    private bool _ruled;

    /// <summary>The last notice the server sent the recorder, and when: one stands for 20 seconds, longer than the HUD's reach (<see cref="TfHudNotificationPanel"/>, B1309).</summary>
    public (SceneUserMessage Message, float At)? Notice { get; private set; }

    /// <summary>What a server's words on the screen have up: a line stands for as long as it likes (<see cref="TfHudMessage"/>, B1309).</summary>
    public HudMessageSlots Words { get; } = new();

    /// <summary>
    /// What Mann vs. Machine's status holds of what it heard (B1235): a wave's summary stands for 16 seconds, longer than the HUD's reach, and the server's
    /// last message as long as the server lasts. *Interpolated*: stepped each tick, where the panel steps ten times a second and neither steps nor hears of spies in the freeze cam.
    /// </summary>
    public TfMannVsMachineHeard MannVsMachine { get; private set; }

    /// <summary>Who has been speaking, and since when: a spurt of speech has no bound, and the speaker list is in order of joining.</summary>
    public VoiceSpeakerWalk Voices { get; } = new();

    /// <summary>Who a watcher with these ConVars hears speaking at a tick (`IsPlayerSpeaking`): nobody with `voice_enable` 0.</summary>
    /// <param name="tick">A tick the host has played, inside what <see cref="VoiceSpeakerWalk.Speech"/> keeps.</param>
    /// <param name="conVars">The watcher's ConVars.</param>
    /// <returns>The speakers.</returns>
    public IReadOnlySet<int> SpeakingAt(int tick, HudConVars conVars) =>
        conVars.GetBool(ViewerSettings.VoiceEnableCommand) ? Voices.SpeakingAt(tick, conVars.GetString("cl_voice_filter")) : NoSpeakers;

    private static readonly HashSet<int> NoSpeakers = [];

    /// <summary>Each update that changed a point-of-view recorder's spectator tip so far, oldest first; none on SourceTV.</summary>
    /// <param name="tournamentGui">The watcher's `cl_use_tournament_specgui`, which decides whether the tip updates in a tournament.</param>
    /// <returns>The changes.</returns>
    public IReadOnlyList<HudStep> TipChanges(bool tournamentGui) => tournamentGui ? _tournamentTips : _tips;

    /// <summary>
    /// The spectator GUI's item walk so far, as a watcher with this camera and `cl_spec_carrieditems` had it from the demo's
    /// first tick (`UpdateItemPanel`, tf_spectatorgui.cpp:928).
    /// </summary>
    /// <param name="state">The reset frame's state.</param>
    /// <param name="spectating">Whom the watcher asked a SourceTV camera to follow (`SpectatorView.Spectating`), or null.</param>
    /// <returns>The walk.</returns>
    public TfItemWalk ItemWalk(in HudState state, int? spectating)
    {
        if (!state.ConVars.GetBool(TfItemWalk.CarriedItemsConVar) || (state.IsHltv && state.ObserverMode == ObserverModes.Roaming))
        {
            return _itemWalks[Nobody];
        }

        return state.IsHltv && spectating is { } asked && _itemWalks.TryGetValue(asked, out TfItemWalk walk)
            ? walk
            : _itemWalks[Unasked];
    }

    /// <summary>
    /// `AddStreakMsg`'s minimum for a duck level-up (tf_hud_deathnotice.cpp:1187-1195); `StreakUpdated` refuses none. The
    /// watcher's `cl_hud_killstreak_display_time` is the reader's to apply.
    /// </summary>
    /// <param name="fired">A game event.</param>
    /// <returns>Whether it is a duck level-up that makes a banner.</returns>
    internal static bool MakesABanner(SceneGameEvent fired) =>
        fired.Name == DuckLevelUp
        && fired.GetInt("level") >= TfStreakNotice.MinStreakForType(TfStreakType.DuckLevelUp, fired.World?.Rules.MannVsMachine ?? false);

    /// <inheritdoc/>
    public void HearFrame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        IReadOnlyList<SceneGameEvent> events = host.HudHeard.Events;
        HudState state = HudStates.WithoutPlayers(host);
        TfMannVsMachineHeard mannVsMachine = MannVsMachine;

        if (!_ruled && state.Rules.Present)
        {
            _ruled = true;
            Stalemate = state.RoundState == HudState.RoundStateStalemate ? (0, state.CurTime) : null;
        }

        // What earlier frames heard is still held for the HUD's reach.
        int fresh = events.Count;

        while (fresh > 0 && events[fresh - 1].Read > _heard)
        {
            fresh--;
        }

        for (int at = fresh; at < events.Count; at++)
        {
            if (MakesABanner(events[at]))
            {
                DuckBanners++;
            }

            if (TfHudChat.Prints(events[at]))
            {
                Keep(_chatEvents, events[at]);
            }

            if (TfWinPanel.ListensFor.Contains(events[at].Name))
            {
                WinPanel = events[at].Name == TfWinPanel.Opens ? events[at] : null;
            }

            Waiting = TfWaitingForPlayersPanel.ListensFor.Contains(events[at].Name) ? events[at].Name : Waiting;
            Stalemate = events[at].Name == TfHudStalemate.Opens ? (events[at].GetInt("reason"), events[at].World?.CurTime ?? state.CurTime) : Stalemate;

            if (TfArenaWinPanel.ListensFor.Contains(events[at].Name))
            {
                ArenaWinPanel = events[at].Name == TfArenaWinPanel.Opens ? events[at] : null;
            }

            if (StopWatchGoalClock.ListensFor.Contains(events[at].Name))
            {
                StopWatchGoal = StopWatchGoal.Hear(events[at].Name, events[at].World?.CurTime ?? state.CurTime, state);
            }

            if (TfMannVsMachineHeard.ListensFor.Contains(events[at].Name))
            {
                mannVsMachine.Hear(events[at]);
            }

            if (events[at].Name == TfHudTeamSwitch.Tells && events[at].GetInt("player") == host.LocalPlayer)
            {
                _switchedUntil = (events[at].World?.CurTime ?? state.CurTime) + TfHudTeamSwitch.Seconds;
            }
        }

        StopWatchGoal = StopWatchGoal.Step(state);
        TeamsReady = TfHudTournament.Prepares(state) ? state.Rules.TeamReady : TeamsReady;

        if (host.Entities?.Get(host.LocalPlayer ?? 0) is { } local)
        {
            TeamGoal = TeamGoal.Step(state, local.Team, local.LifeState == 0, hidden: false, switching: state.CurTime <= _switchedUntil);
        }

        if (events.Count > 0)
        {
            _heard = events[^1].Read;
        }

        HearMessages(host.HudHeard.Messages, state, ref mannVsMachine);
        Words.Step(state.CurTime);

        // Only Mann vs. Machine's rules have a wave (`ClientReads.ReadFrame`).
        mannVsMachine.On(state.Wave);

        if (state.Wave is not null)
        {
            mannVsMachine.Count(state.CurTime, PanelPace);
            mannVsMachine.Tick(state);
        }

        MannVsMachine = mannVsMachine;

        Voices.Step(host.HudHeard, host.PlaybackTick, host.IntervalPerTick);

        // SourceTV's tip is the one string `#Tip_HLTV`.
        if (!state.IsHltv)
        {
            StepTip(WithTournamentGui(state, static name => name == TournamentGui ? "0" : null), ref _tipClock, _tips);
            StepTip(WithTournamentGui(state, static name => name == TournamentGui ? "1" : null), ref _tournamentTipClock, _tournamentTips);
        }

        StepItemWalks(host, state);
    }

    private void HearMessages(IReadOnlyList<SceneUserMessage> messages, in HudState state, ref TfMannVsMachineHeard mannVsMachine)
    {
        int fresh = messages.Count;

        while (fresh > 0 && !ReferenceEquals(messages[fresh - 1], _heardMessage))
        {
            fresh--;
        }

        for (int at = fresh; at < messages.Count; at++)
        {
            if (TfHudChat.Prints(messages[at]))
            {
                Keep(_chatMessages, messages[at]);
            }

            if (messages[at].Name is SceneUserMessage.HudNotify or SceneUserMessage.HudNotifyCustom)
            {
                Notice = (messages[at], state.CurTime);
            }
            else if (messages[at].Name is SceneUserMessage.HudMsg)
            {
                Words.Hear(messages[at].Body.Span, state.CurTime);
            }
            else if (messages[at].Name is SceneUserMessage.ResetHud)
            {
                // `CHudMessage::Reset` (message.cpp:232) and `CTFWinPanel::Reset` (tf_hud_winpanel.cpp:72).
                Words.Take(null);
                WinPanel = null;
            }

            mannVsMachine.Hear(messages[at], state.Wave, state.CurTime);
        }

        if (messages.Count > 0)
        {
            _heardMessage = messages[^1];
        }
    }

    private static void Keep<T>(List<T> kept, T item)
    {
        if (kept.Count == ChatKept)
        {
            kept.RemoveAt(0);
        }

        kept.Add(item);
    }

    private static HudStep WithTournamentGui(HudState state, Func<string, string?> client) =>
        HudStep.Of(state with { ConVars = state.ConVars with { Client = client } });

    private static void StepTip(HudStep step, ref TfTipClock clock, List<HudStep> changes)
    {
        if (step.Updates && clock.Changes(step))
        {
            changes.Add(step);
        }
    }

    private void StepItemWalks(DemoHost host, HudState state)
    {
        bool targetsChanged = false;

        host.ObserverTargetsInto(_targets);

        // Himself the local player never watches (`pPlayer != pLocalPlayer`, tf_spectatorgui.cpp:944): his walk is nobody's.
        int himself = Nobody;

        // Whom he watches, asked of the entities: a state with no players built has nobody's target (B1358).
        int watches = Nobody;

        foreach ((int player, int watched) in _targets)
        {
            (himself, watches) = player == host.LocalPlayer ? (player, watched) : (himself, watches);
            targetsChanged |= TfItemWalk.TargetChanged(_observerTargets, player, watched);

            // Until a player was seen, a camera asked to follow him followed whom it would unasked (`SpectatorView.Target`).
            if (state.IsHltv)
            {
                _itemWalks.TryAdd(player, _itemWalks[Unasked]);
            }
        }

        // The players are built only for a walk that reads one: *measured* on demostf-cp_process_f12-2026-08-08-2207, 14
        // microseconds a tick against 291 with them built each tick, every walk the same.
        foreach ((int asked, TfItemWalk walk) in _itemWalks)
        {
            if (asked != Nobody && asked != himself && walk.ReadsItsPlayer(state, targetsChanged))
            {
                state = HudStates.For(host);
                break;
            }
        }

        ItemSchema? schema = items?.Invoke();
        int unasked = state.IsHltv ? SpectatorTarget.Choose(state.Players ?? [])?.EntityIndex ?? Nobody : watches;

        foreach ((int asked, TfItemWalk before) in _itemWalks)
        {
            TfItemWalk walk = before;
            int target = asked == Nobody || state.Player(asked) is not null ? asked : unasked;

            walk.Step(state, target, targetsChanged, schema);

            // Setting the value of a key already there leaves the enumeration valid.
            _itemWalks[asked] = walk;
        }
    }
}
