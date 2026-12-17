using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the HUD reads of a demo at one tick: `CHud::IsHidden`'s inputs and the local player's health.</summary>
public static class HudStates
{
    // `TF_TEAM_RED` and `TF_TEAM_BLUE`.
    private const int TeamRed = 2;
    private const int TeamBlue = 3;

    // `V_FileBase`'s folder separators.
    private static readonly char[] PathSeparators = ['/', '\\'];

    /// <summary>The state at a tick.</summary>
    /// <param name="timeline">The demo, or null when none is open.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The state.</returns>
    /// <remarks>
    /// `C_BasePlayer::GetLocalPlayer()` is the recorder on a POV demo and SourceTV's own client — a spectator with no
    /// health — otherwise. `GetHealth` is the player's own `m_iHealth`; `GetMaxHealth` the resource's `m_iMaxHealth`;
    /// `GetMaxBuffedHealth` is <see cref="HudState.GetMaxBuffedHealth"/> over the resource's `m_iMaxBuffedHealth`. `curtime`
    /// is the tick times the interval.
    /// </remarks>
    /// <param name="scripts">The weapon and class scripts, or null where no install is open.</param>
    /// <param name="hooks">The attribute hooks, or null likewise.</param>
    /// <param name="bindings">
    /// The viewer's key bindings, or null where none is open. `Key_LookupBinding( "+attack2" )` (tf_hud_target_id.cpp:1034)
    /// for the target ID's moveable sub-panel — see <see cref="HudState.KeyLookupBinding"/>.
    /// </param>
    /// <param name="host">
    /// The host once it has landed on <paramref name="tick"/> (D283 group B): the game rules, resources, teams and timers
    /// as its entities stand, and the convars, spectator GUI, touched point and escort as its messages left them. Null
    /// reads the timeline's record of the tick.
    /// </param>
    public static HudState For(
        DemoTimeline? timeline, int tick, TfWeaponData? scripts = null, AttributeHooks? hooks = null, KeyBindings? bindings = null,
        DemoHost? host = null)
    {
        if (timeline is null)
        {
            return default;
        }

        IReadOnlyList<ScenePlayer> players = timeline.PlayersAt(tick);
        float interval = Interval(timeline);
        TimelineFrame? frame = host?.Frame ?? timeline.FrameStateAt(tick);

        return Local(timeline, tick, players, scripts, hooks, frame, host) with
        {
            // The run clock the panels tell a seek by, which a slam does not move (B880 review 15, item 3).
            RunTime = (float)(timeline.ClientTickAt(tick) * interval),
            LocalIndex = timeline.RecorderEntityIndex ?? 0,
            FrozenFlag = timeline.FrozenFlag,

            // `engine->IsPaused()`, which the crosshair reads (hud_crosshair.cpp:125; B949): the host's, else the timeline's.
            EnginePaused = host?.Entities?.EnginePaused ?? timeline.ServerPausedAt(tick),
            Players = players,
            Names = Names(timeline),
            AccountIds = AccountIds(timeline),

            // The server's clock, which a timer's end time is on: the last `net_Tick`.
            ServerTime = (frame?.ServerTick ?? tick) * interval,
            RoundState = frame?.RoundState,
            RoundTimers = frame?.RoundTimers ?? [],
            Teams = frame?.Teams ?? [],
            Objectives = frame?.Objectives,
            TouchedPoint = host?.TouchedPoint ?? timeline.TouchedPointAt(tick),
            EscortBlue = host?.EscortFor(TeamBlue) ?? timeline.EscortAt(tick, TeamBlue),
            EscortRed = host?.EscortFor(TeamRed) ?? timeline.EscortAt(tick, TeamRed),
            CaptureFlags = frame?.Flags,
            Passtime = frame?.Passtime,
            RobotDestruction = frame?.RobotDestruction,
            Buildings = frame?.Buildings ?? [],
            IdEntities = frame?.IdEntities ?? [],
            ScoreboardPlayers = frame?.ScoreboardPlayers ?? [],

            // `Q_FileBase( GetLevelName() )`: `GetLevelName` is `maps/%s.bsp` of the ServerInfo map, so the base is the map
            // past its last folder — with no formatting and stripping back each frame.
            LevelBaseName = timeline.LevelName is { } level ? level[(level.LastIndexOfAny(PathSeparators) + 1)..] : null,
            KeyLookupBinding = bindings is null ? null : bindings.KeyForCommand,
        };
    }

    /// <summary>
    /// What a seek's replays read of the HUD at a tick (<see cref="HudStep"/>), straight from the demo: the same fields
    /// <see cref="At"/> would give, without building the rest of a HUD state (B876 fix 15) — a whole state cost about 12 µs a
    /// tick, so a point-of-view demo's per-demo ledger took 697 ms on z1800's first seek.
    /// </summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="clientConVars">The watcher's convars, which `cl_use_tournament_specgui` is read from.</param>
    /// <returns>The step; on a demo with no recorded view its observer target is 0, the camera's to give (<see cref="ObserverTargetOf"/>).</returns>
    public static HudStep Step(DemoTimeline timeline, int tick, Func<string, string?>? clientConVars)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        HudState state = Local(timeline, tick, timeline.PlayersAt(tick), null, null, timeline.FrameStateAt(tick), null);

        return HudStep.Of(state with { ConVars = state.ConVars with { Client = clientConVars } });
    }

    /// <summary>
    /// **On SourceTV the local player's observer target is the HLTV camera's** (`C_BasePlayer::GetObserverTarget`,
    /// c_baseplayer.cpp:645): whom this viewer's camera follows in first person or on the shoulder, nobody when it is free.
    /// </summary>
    /// <param name="mode">The camera.</param>
    /// <param name="followed">Whom it follows, or null.</param>
    /// <returns>The entity index, 0 for nobody.</returns>
    public static int ObserverTargetOf(CameraMode mode, int? followed) =>
        mode is CameraMode.FirstPerson or CameraMode.ThirdPerson ? followed ?? 0 : 0;

    /// <summary>The recording server's own interval — the clock the event feed stamps notices with.</summary>
    private static float Interval(DemoTimeline timeline) => Interval(timeline.IntervalPerTick);

    /// <summary>The interval the HUD's clocks run on: the server's, or TF2's 66.67 a second where the demo states none.</summary>
    /// <param name="serverInterval">The interval the demo's `svc_ServerInfo` stated, or 0.</param>
    /// <returns>The interval in seconds.</returns>
    public static float Interval(float serverInterval) =>
        serverInterval > 0f ? serverInterval : (float)ScenePropTrack.Tf2TickInterval;

    /// <summary>The local player's state at a tick with the demo's clock, rules, kind, spectator GUI and server ConVars.</summary>
    private static HudState Local(
        DemoTimeline timeline, int tick, IReadOnlyList<ScenePlayer> players, TfWeaponData? scripts, AttributeHooks? hooks,
        TimelineFrame? frame, DemoHost? host)
    {
        HudState state = new(InGame: true, HasLocalPlayer: false, HideHud: 0, Health: 0, Alive: false);

        if (timeline.RecorderEntityIndex is { } recorder)
        {
            foreach (ScenePlayer player in players)
            {
                if (player.EntityIndex == recorder)
                {
                    state = From(player, tick, scripts, hooks);
                    break;
                }
            }
        }

        return state with
        {
            // `gpGlobals->curtime`: the client's curtime, which a server pause holds and a slam moves (B880 review 14, 1 and 5).
            CurTime = (float)(timeline.CurTickAt(tick) * Interval(timeline)),
            Rules = frame?.Rules ?? SceneGameRules.Unsent,
            IsHltv = timeline.IsSourceTv,
            SpectatorGuiShown = host?.SpectatorGuiShown ?? timeline.SpectatorGuiShownAt(tick),

            // Replicated cvars: what the server sent, or Valve's declared default (FCVAR_REPLICATED, iconvar.h).
            ConVars = host is null ? ServerConVars(timeline, tick) : new HudConVars(host.ConVars.Lookup(), FindAt: timeline.ServerLookupAt()),
        };
    }

    /// <summary>The server's replicated ConVars as the HUD reads them at a tick, and at each event's own tick (B843).</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The tick shown.</param>
    /// <returns>Every `net_SetConVar` read by the tick (`DemoTimeline.ServerConVarsAt`), not the recording's last values.</returns>
    public static HudConVars ServerConVars(DemoTimeline timeline, int tick)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        // Both delegates are made once per timeline and per ConVar set, so a frame allocates none (B843 review 1).
        return new HudConVars(timeline.ServerConVarsAt(tick).Lookup(), FindAt: timeline.ServerLookupAt());
    }

    /// <summary>The state with every player where the frame drew him — his `GetAbsOrigin()` — and all else as newest recorded (B531).</summary>
    /// <param name="state">The state, its players from the newest recorded frame.</param>
    /// <param name="drawn">The frame's own sample of the players, or null when the frame is not of this tick.</param>
    /// <returns>The state with drawn positions.</returns>
    /// <remarks>
    /// **Only the position.** Health, conditions and the rest are not interpolated: a playing TF2 frame prints the health
    /// of the newest tick over a player drawn ten ticks behind it.
    /// </remarks>
    public static HudState WithDrawnPositions(HudState state, IReadOnlyList<ScenePlayer>? drawn)
    {
        if (drawn is null || state.Players is not { Count: > 0 } players)
        {
            return state;
        }

        ScenePlayer[] placed = new ScenePlayer[players.Count];

        for (int index = 0; index < placed.Length; index++)
        {
            placed[index] = players[index];

            foreach (ScenePlayer shown in drawn)
            {
                if (shown.EntityIndex == placed[index].EntityIndex)
                {
                    placed[index] = placed[index] with { X = shown.X, Y = shown.Y, Z = shown.Z };
                    break;
                }
            }
        }

        return state with { Players = placed };
    }

    /// <summary>`GetPlayerName` by entity index: the `userinfo` name of whoever last held the slot.</summary>
    /// <remarks>
    /// **Interpolated:** the roster keeps every player by user id, and a slot two players held in turn answers with the
    /// later one throughout; the game names whoever holds it at the moment asked.
    /// </remarks>
    private static Dictionary<int, string> Names(DemoTimeline timeline)
    {
        Dictionary<int, string> names = [];

        foreach (Core.Net.PlayerInfo player in timeline.Roster.Values)
        {
            names[player.EntityIndex] = player.Name;
        }

        return names;
    }

    /// <summary>Each slot's `userinfo` `friendsID`, which `C_BasePlayer::GetSteamID` (c_baseplayer.cpp:2878) makes an account ID from.</summary>
    /// <remarks>**Interpolated** as <see cref="Names"/> is: a slot held in turn answers with the later player throughout.</remarks>
    private static Dictionary<int, uint> AccountIds(DemoTimeline timeline)
    {
        Dictionary<int, uint> accounts = [];

        foreach (Core.Net.PlayerInfo player in timeline.Roster.Values)
        {
            accounts[player.EntityIndex] = player.FriendsId;
        }

        return accounts;
    }

    /// <summary>`OBS_MODE_ROAMING` (shareddefs.h:500).</summary>
    private const int ObsModeRoaming = 7;

    /// <summary>The state for a local player at a tick.</summary>
    /// <param name="local">The local player.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The state.</returns>
    /// <param name="scripts">The weapon and class scripts, or null — then no ammo is known.</param>
    /// <param name="hooks">The attribute hooks, or null likewise.</param>
    /// <remarks>An unsent maximum is `TF_HEALTH_UNDEFINED`, 1, as `GetArrayValue` answers.</remarks>
    public static HudState From(ScenePlayer local, int tick, TfWeaponData? scripts = null, AttributeHooks? hooks = null)
    {
        return new HudState(
            InGame: true,
            HasLocalPlayer: true,
            HideHud: local.HideHud ?? 0,
            Health: local.EntityHealth ?? 0,
            Alive: (local.LifeState ?? 0) == 0,
            MaxHealth: local.MaxHealth ?? 1,
            MaxBuffedHealth: HudState.GetMaxBuffedHealth(local.MaxHealthForBuffing ?? 1, local.MaxHealth ?? 1, local.EntityHealth ?? 0),
            CurTime: (float)(tick * ScenePropTrack.Tf2TickInterval),
            Team: local.Team ?? 0,
            Ammo: scripts is not null && hooks is not null ? TfAmmo.For(local, scripts, hooks) : default,
            ActiveWeapon: local.ActiveWeapon ?? 0,
            ObserverMode: local.ObserverMode ?? 0,
            // `GetObserverTarget()` answers NULL in `OBS_MODE_ROAMING` whatever the handle holds (c_baseplayer.cpp:556-559).
            ObserverTarget: local.ObserverMode == ObsModeRoaming ? 0 : local.ObserverTarget ?? 0,
            WeaponClass: local.WeaponClass,
            PlayerClass: local.PlayerClass ?? 0,
            DesiredPlayerClass: local.DesiredPlayerClass ?? 0,
            Coaching: local.IsCoaching,
            Student: local.Student ?? 0,
            Conditions: local.Conditions,
            Flags: local.Flags ?? 0);
    }

    /// <summary>What the HUD reads at a tick: `CHud::IsHidden`'s state, the view's settings, and its camera.</summary>
    /// <param name="view">What the window knows that the HUD reads.</param>
    /// <param name="playersShown">The players where the frame drew them at this tick, or null when it drew another.</param>
    /// <param name="worldToScreen">`engine->WorldToScreenMatrix()`.</param>
    /// <returns>The state, before the target ID's traces.</returns>
    /// <remarks>**Moved out of `MainForm` whole** (D214, thin view slice 5), where it was `HudStateAt`.</remarks>
    public static HudState At(in HudView view, IReadOnlyList<ScenePlayer>? playersShown, float[] worldToScreen)
    {
        int hudTick = view.Tick;

        // The HUD's `GetFOV()` is the local player's. On a POV demo that is the view's own; on SourceTV it is the view's in
        // eye, where `GetFOV` follows the HLTV camera's target.
        // **Interpolated:** SourceTV out of eye gives the view's too, where the engine asks the SourceTV client's own.
        // Players where the frame drew them (B531): what a HUD element standing on one — the floating health icon — asks.
        HudState hudState = HudStates.WithDrawnPositions(
            HudStates.For(view.Timeline, hudTick, view.Scripts, view.Hooks, view.Bindings, view.Host), playersShown);

        hudState = hudState with
        {
            ConVars = hudState.ConVars with { Client = view.ClientConVars, ClientAt = view.ClientConVarsAt },
            RealTime = view.RealTime,
            TickTime = view.TickTime,
            AnimationHeld = view.AnimationHeld,
            AnimationPauses = view.AnimationPauses,
            Fov = view.Fov,
            View = view.Viewing,
            Speaking = view.Speaking,

            // `engine->WorldToScreenMatrix()`, which `GetVectorInHudSpace` projects through.
            WorldToScreen = worldToScreen,
        };

        // **On SourceTV the local player's observer mode and target are the HLTV camera's** (`C_BasePlayer::GetObserverMode`,
        // c_baseplayer.cpp:645): this viewer's camera — first person is in-eye, the shoulder camera chase, free roaming.
        if (view.Timeline is { HasRecordedView: false })
        {
            hudState = hudState with
            {
                ObserverMode = view.Mode switch
                {
                    CameraMode.FirstPerson => Core.Scene.ObserverModes.InEye,
                    CameraMode.ThirdPerson => Core.Scene.ObserverModes.Chase,
                    _ => Core.Scene.ObserverModes.Roaming,
                },
                ObserverTarget = ObserverTargetOf(view.Mode, view.Followed),
            };
        }

        return hudState;
    }
}

/// <summary>What the window knows that the HUD reads at a tick: its clock, its camera, its bindings and convars.</summary>
/// <param name="Timeline">The loaded demo, or null.</param>
/// <param name="Tick">The HUD's tick.</param>
/// <param name="Scripts">The weapon and class scripts, or null where no install is open.</param>
/// <param name="Hooks">The attribute hooks, or null likewise.</param>
/// <param name="Bindings">The viewer's key bindings, or null.</param>
/// <param name="ClientConVars">The client's convars by name, or null.</param>
/// <param name="RealTime">`gpGlobals->realtime`: the window's own clock.</param>
/// <param name="TickTime">The tick signals' clock where it is not <paramref name="RealTime"/> (D279, B913); null is the same.</param>
/// <param name="AnimationHeld">Whether the viewer's pause holds <paramref name="RealTime"/> this frame (D279, B917).</param>
/// <param name="AnimationPauses">How many such holds have begun (B917).</param>
/// <param name="Host">The host once landed on <paramref name="Tick"/>, or null for the timeline's record (D283 group B).</param>
/// <param name="Fov">The local player's `GetFOV()`.</param>
/// <param name="Mode">The camera the view is drawn through.</param>
/// <param name="Followed">The player that camera follows, or null.</param>
/// <param name="Viewing">The camera the last frame was drawn through: the local player's `CalcView`, or null before one.</param>
/// <param name="Speaking">The speakers whose voice sounds now (`VoicePresenter.Speaking`), or null where none plays.</param>
/// <param name="ClientConVarsAt">The client's convars as a demo tick of the frame reads them, or null for all (B839).</param>
public readonly record struct HudView(
    DemoTimeline? Timeline,
    int Tick,
    TfWeaponData? Scripts,
    AttributeHooks? Hooks,
    KeyBindings? Bindings,
    Func<string, string?>? ClientConVars,
    float RealTime,
    float Fov,
    CameraMode Mode,
    int? Followed,
    FreeCamera? Viewing = null,
    IReadOnlySet<int>? Speaking = null,
    Func<int, Func<string, string?>?>? ClientConVarsAt = null,
    float? TickTime = null,
    bool AnimationHeld = false,
    int AnimationPauses = 0,
    DemoHost? Host = null);
