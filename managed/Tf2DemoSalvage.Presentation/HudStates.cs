using System;
using System.Collections.Generic;
using System.Linq;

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

    /// <summary>The state the host's last frame left (D283): what the client's HUD reads as it paints that frame.</summary>
    /// <param name="host">The host that drew the frame, or null when no demo is open.</param>
    /// <returns>The state, or the default where no host is given.</returns>
    /// <remarks>
    /// `C_BasePlayer::GetLocalPlayer()` is `engine->GetLocalPlayer()`'s entity: the recorder on a POV demo and SourceTV's own
    /// client — a spectator with no health — otherwise. `GetHealth` is the player's own `m_iHealth`; `GetMaxHealth` the
    /// resource's `m_iMaxHealth`; `GetMaxBuffedHealth` is <see cref="HudState.GetMaxBuffedHealth"/> over the resource's
    /// `m_iMaxBuffedHealth`. `curtime` is the host's `gpGlobals->curtime`; names and account IDs are `engine->GetPlayerInfo`
    /// of each slot's current holder.
    /// </remarks>
    /// <param name="scripts">The weapon and class scripts, or null where no install is open.</param>
    /// <param name="hooks">The attribute hooks, or null likewise.</param>
    /// <param name="bindings">
    /// The viewer's key bindings, or null where none is open. `Key_LookupBinding( "+attack2" )` (tf_hud_target_id.cpp:1034)
    /// for the target ID's moveable sub-panel — see <see cref="HudState.KeyLookupBinding"/>.
    /// </param>
    public static HudState For(DemoHost? host, TfWeaponData? scripts = null, AttributeHooks? hooks = null, KeyBindings? bindings = null)
    {
        if (host is null)
        {
            return default;
        }

        // Copied: a HUD state is kept past the frame whose players these are.
        List<ScenePlayer> players = [.. host.PlayersNow()];
        float interval = Interval(host.IntervalPerTick);
        HostFrame? frame = host.Frame;

        // Replicated cvars as the host's messages left them (FCVAR_REPLICATED, iconvar.h), and for an event, as they stood at
        // its own tick: a frame of several ticks, or a seek's replay, hears events older than the last set (B843).
        HudConVars conVars = new(host.ConVars.Lookup(), FindAt: host.HudHeard.ServerLookupAt());

        return Local(players, host.LocalPlayer, host.CurTime, host.IsHltv, host.SpectatorGuiShown, conVars, frame, scripts, hooks) with
        {
            // The run clock the panels tell a seek by, which a slam does not move (B880 review 15, item 3): `host_tickcount`,
            // where the client tick a slam sets back is the engine's curtime.
            RunTime = host.HostTickCount * interval,
            LocalIndex = host.LocalPlayer ?? 0,
            FrozenFlag = host.Entities?.FlagLayout.Frozen ?? PlayerFlagLayout.Current.Frozen,

            // `engine->IsPaused()`, which the crosshair reads (hud_crosshair.cpp:125; B949).
            EnginePaused = host.Entities?.EnginePaused ?? false,
            Players = players,
            Names = Names(host.Roster),
            AccountIds = AccountIds(host.Roster),
            Roster = host.Roster,

            // The server's clock, which a timer's end time is on: the last `net_Tick`.
            ServerTime = (frame?.ServerTick ?? host.ServerTick) * interval,
            RoundState = frame?.RoundState,
            RoundTimers = frame?.RoundTimers ?? [],
            Teams = frame?.Teams ?? [],
            Objectives = frame?.Objectives,
            Wave = frame?.Wave,
            TouchedPoint = host.TouchedPoint,
            EscortBlue = host.EscortFor(TeamBlue),
            EscortRed = host.EscortFor(TeamRed),
            CaptureFlags = frame?.Flags,
            Passtime = frame?.Passtime,
            RobotDestruction = frame?.RobotDestruction,
            Buildings = frame?.Buildings ?? [],
            IdEntities = IdEntitiesOf(frame?.IdEntities, host.Entities),
            ScoreboardPlayers = frame?.ScoreboardPlayers ?? [],
            Score = host.LocalScore,
            ArenaClassChanges = host.LocalArenaChanges,
            ServerName = host.ServerName,
            LevelName = host.LevelName,

            // `Q_FileBase( GetLevelName() )`: `GetLevelName` is `maps/%s.bsp` of the ServerInfo map, so the base is the map
            // past its last folder — with no formatting and stripping back each frame.
            LevelBaseName = host.LevelName is { } level ? level[(level.LastIndexOfAny(PathSeparators) + 1)..] : null,
            KeyLookupBinding = bindings is null ? null : bindings.KeyForCommand,
            PlaceOf = index => PlaceOf(host.Entities?.Get(index)),
            LastReceived = index => host.Entities?.Get(index) is { } held ? host.PlayerOf(held) : null,
            LocalVelocity = host.Entities?.Get(host.LocalPlayer ?? 0)?.AbsVelocity ?? default,
            Pipebombs = PipebombsOf(host, players),
            ChargeBeginTime = HeldBy(host)?.ChargeBeginTime ?? 0f,
            DetonateTime = HeldBy(host)?.DetonateTime ?? 0f,
            BuilderMenus = HeldBy(host) is not null ? host.Entities!.BuilderMenus : BuilderMenus.None,
            DisguiseMenuTeam = host.Entities?.DisguiseMenuTeam,
            MedicCallers = host.Entities?.MedicCallers ?? [],
            OwnObjects = host.Entities?.Get(host.LocalPlayer ?? 0)?.PlayerClass is Spy or Engineer ? host.LocalObjects() : null,
            ShieldEquipped = host.LocalShieldEquipped,
        };
    }

    /// <summary>The frame's, with a robot where it is drawn (`GetAbsOrigin()`), as it alone of them walks, and none that is out of sight.</summary>
    private static IReadOnlyList<SceneIdEntity> IdEntitiesOf(IReadOnlyList<SceneIdEntity>? sent, ClientEntityList? drawn)
    {
        if (sent is null || drawn is null || sent.All(static one => one.Kind != SceneIdEntityKind.Robot))
        {
            return sent ?? [];
        }

        List<SceneIdEntity> placed = [];

        foreach (SceneIdEntity one in sent)
        {
            if (one.Kind != SceneIdEntityKind.Robot)
            {
                placed.Add(one);
            }
            else if (drawn.Get(one.EntityIndex) is { IsDormant: false } robot)
            {
                placed.Add(one with { Position = robot.AbsOrigin });
            }
        }

        return placed;
    }

    /// <summary>What the client holds of the weapon in the local player's hand.</summary>
    private static WeaponSent? HeldBy(DemoHost host) =>
        host.Entities is { } entities && entities.Get(host.LocalPlayer ?? 0)?.ActiveWeapon is { } held ? entities.Get(held)?.Weapon : null;

    /// <summary>`TF_CLASS_SPY` and `TF_CLASS_ENGINEER`, who alone have objects.</summary>
    private const int Spy = 8, Engineer = 9;

    /// <summary>`GetNumActivePipebombs` (tf_player_shared.cpp:13065): a Demoman's, by the launcher he has.</summary>
    private static int PipebombsOf(DemoHost host, List<ScenePlayer> players)
    {
        const int Demoman = 4;

        foreach (ScenePlayer player in players)
        {
            if (player.EntityIndex != host.LocalPlayer || player.PlayerClass != Demoman)
            {
                continue;
            }

            foreach (SceneItem item in player.Items ?? [])
            {
                if (item.ClassName == "CTFPipebombLauncher")
                {
                    return host.Entities?.Get(item.EntityIndex)?.PipebombCount ?? 0;
                }
            }
        }

        return 0;
    }

    private static HudEntityPlace? PlaceOf(ClientEntity? entity)
    {
        if (entity is null)
        {
            return null;
        }

        (float x, float y, float z) = entity.AbsOrigin;
        (float pitch, float yaw, float roll) = entity.AbsAngles;
        ScenePose pose = new() { X = x, Y = y, Z = z, Pitch = pitch, Yaw = yaw, Roll = roll };

        return new HudEntityPlace(new(x, y, z), WorldSpaceCenter.Of(pose, entity.Collision), entity.ModelScale, entity.FeignDeathReady)
        {
            Player = entity.IsPlayer ? new HudHeldPlayer(entity.PlayerClass, entity.Team, entity.DisguiseTeam ?? 0, entity.Conditions.IsStealthed) : null,
        };
    }

    /// <summary>
    /// The same state with no player built, for <see cref="HudCarry"/>, which steps every tick: the clock, the rules, the round and its timers, the teams,
    /// the kind, the spectator GUI, the ConVars and the class the local player asked for.
    /// </summary>
    /// <param name="host">The host that ran the frame.</param>
    /// <returns>The state, its players null and no local player.</returns>
    public static HudState WithoutPlayers(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return Local([], null, host.CurTime, host.IsHltv, host.SpectatorGuiShown, new HudConVars(host.ConVars.Lookup()), host.Frame, null, null) with
        {
            RoundState = host.Frame?.RoundState,
            RoundTimers = host.Frame?.RoundTimers ?? [],
            Teams = host.Frame?.Teams ?? [],
            Wave = host.Frame?.Wave,
            DesiredPlayerClass = host.LocalDesiredClass,
        };
    }

    /// <summary>The interval the HUD's clocks run on: the server's, or TF2's 66.67 a second where the demo states none.</summary>
    /// <param name="serverInterval">The interval the demo's `svc_ServerInfo` stated, or 0.</param>
    /// <returns>The interval in seconds.</returns>
    public static float Interval(float serverInterval) =>
        serverInterval > 0f ? serverInterval : (float)SceneMath.Tf2TickInterval;

    /// <summary>The local player's state with the clock, rules, kind, spectator GUI and server ConVars.</summary>
    private static HudState Local(
        IReadOnlyList<ScenePlayer> players, int? local, float curTime, bool hltv, bool guiShown, HudConVars conVars,
        HostFrame? frame, TfWeaponData? scripts, AttributeHooks? hooks)
    {
        HudState state = new(InGame: true, HasLocalPlayer: false, HideHud: 0, Health: 0, Alive: false);

        if (local is { } index)
        {
            foreach (ScenePlayer player in players)
            {
                if (player.EntityIndex == index)
                {
                    state = From(player, 0, scripts, hooks);
                    break;
                }
            }
        }

        return state with
        {
            // `gpGlobals->curtime`: the client's curtime, which a server pause holds and a slam moves (B880 review 14, 1 and 5).
            CurTime = curTime,
            Rules = frame?.Rules ?? SceneGameRules.Unsent,
            IsHltv = hltv,
            SpectatorGuiShown = guiShown,

            // Replicated cvars: what the server sent, or Valve's declared default (FCVAR_REPLICATED, iconvar.h).
            ConVars = conVars,
        };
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

    /// <summary>The state with each building that hangs from another entity at its `GetAbsOrigin()`: a sapper on its building's (B1228).</summary>
    /// <param name="state">The state, such a building's place still from its parent.</param>
    /// <param name="models">Where the frame posed each.</param>
    /// <param name="host">The client, for one the frame does not hold, as where its model would not load; null for none.</param>
    /// <returns>The state; a building neither holds has no place.</returns>
    internal static HudState WithHungBuildings(HudState state, IPosedEntities models, DemoHost? host)
    {
        if (state.Buildings is not { } buildings || !buildings.Any(static building => building.Hangs))
        {
            return state;
        }

        return state with { Buildings = [.. buildings.Select(Placed)] };

        SceneBuilding Placed(SceneBuilding building)
        {
            if (!building.Hangs)
            {
                return building;
            }

            return building with
            {
                Position = models.AbsOrigin(building.EntityIndex) is { } posed
                    ? (posed.At.X, posed.At.Y, posed.At.Z)
                    : host?.Entities?.Get(building.EntityIndex)?.AbsOrigin,
            };
        }
    }

    /// <summary>`GetPlayerName` by entity index: the `userinfo` name of the slot's holder now (`engine->GetPlayerInfo`).</summary>
    private static Dictionary<int, string> Names(IReadOnlyDictionary<int, Core.Net.PlayerInfo> roster)
    {
        Dictionary<int, string> names = [];

        foreach (Core.Net.PlayerInfo player in roster.Values)
        {
            names[player.EntityIndex] = player.Name;
        }

        return names;
    }

    /// <summary>Each slot's `userinfo` `friendsID`, which `C_BasePlayer::GetSteamID` (c_baseplayer.cpp:2878) makes an account ID from.</summary>
    private static Dictionary<int, uint> AccountIds(IReadOnlyDictionary<int, Core.Net.PlayerInfo> roster)
    {
        Dictionary<int, uint> accounts = [];

        foreach (Core.Net.PlayerInfo player in roster.Values)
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
            CurTime: (float)(tick * SceneMath.Tf2TickInterval),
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
            Flags: local.Flags ?? 0)
        {
            Currency = local.Currency ?? 0,
        };
    }

    /// <summary>What the HUD reads at a tick: `CHud::IsHidden`'s state, the view's settings, and its camera.</summary>
    /// <param name="view">What the window knows that the HUD reads.</param>
    /// <param name="playersShown">The players where the frame drew them at this tick, or null when it drew another.</param>
    /// <param name="worldToScreen">`engine->WorldToScreenMatrix()`.</param>
    /// <returns>The state, before the target ID's traces.</returns>
    /// <remarks>**Moved out of `MainForm` whole** (D214, thin view slice 5), where it was `HudStateAt`.</remarks>
    public static HudState At(in HudView view, IReadOnlyList<ScenePlayer>? playersShown, float[] worldToScreen)
    {
        // The HUD's `GetFOV()` is the local player's. On a POV demo that is the view's own; on SourceTV it is the view's in
        // eye, where `GetFOV` follows the HLTV camera's target.
        // **Interpolated:** SourceTV out of eye gives the view's too, where the engine asks the SourceTV client's own.
        // Players where the frame drew them (B531): what a HUD element standing on one — the floating health icon — asks.
        HudState hudState = HudStates.WithDrawnPositions(
            HudStates.For(view.Host, view.Scripts, view.Hooks, view.Bindings), playersShown);

        hudState = hudState with
        {
            ConVars = hudState.ConVars with { Client = view.ClientConVars, ClientAt = view.ClientConVarsAt },
            RealTime = view.RealTime,
            TickTime = view.TickTime,
            AnimationHeld = view.AnimationHeld,
            AnimationPauses = view.AnimationPauses,
            Fov = view.Fov,
            View = view.Viewing,
            Speaking = view.Speaking ?? (view.Host?.Hud as HudCarry)?.SpeakingAt(view.Tick, new HudConVars(null, view.ClientConVars)),

            // `engine->WorldToScreenMatrix()`, which `GetVectorInHudSpace` projects through.
            WorldToScreen = worldToScreen,
        };

        // **On SourceTV the local player's observer mode and target are the HLTV camera's** (`C_BasePlayer::GetObserverMode`,
        // c_baseplayer.cpp:645), the number of the mode asked for: in-eye while a dead target is seen from behind, too (hltvcamera.cpp:307-312, B1236).
        if (view.Host is { IsHltv: true })
        {
            hudState = hudState with
            {
                ObserverMode = view.ObserverMode,

                // `GetPrimaryTarget` in every mode: a free camera keeps whom it last watched (`c_baseplayer.cpp:544-547`, hltvcamera.cpp:275-292).
                ObserverTarget = view.Followed ?? 0,
            };
        }

        return WithViewedCharge(hudState, view.Host);
    }

    /// <summary>The state with the charge of whom the scope is shown for, so asked once the observer mode and target are set (B998).</summary>
    /// <remarks>
    /// The client's own weapon's: prediction charges a recorder's between packets; a SourceTV recording's rifles hold what was sent.
    /// </remarks>
    /// <param name="state">The state, its observer mode and target set.</param>
    /// <param name="host">The demo player, or null.</param>
    /// <returns>The state.</returns>
    public static HudState WithViewedCharge(HudState state, DemoHost? host) =>
        host?.Entities is { } entities && entities.Get(TfHudScope.ViewedIndex(state))?.ActiveWeapon is { } held
            ? state with { ChargedDamage = entities.Get(held)?.Weapon.ChargedDamage ?? 0f }
            : state;
}

/// <summary>What the window knows that the HUD reads at a tick: its clock, its camera, its bindings and convars.</summary>
/// <param name="Demo">The open demo, or null.</param>
/// <param name="Tick">The HUD's tick.</param>
/// <param name="Scripts">The weapon and class scripts, or null where no install is open.</param>
/// <param name="Hooks">The attribute hooks, or null likewise.</param>
/// <param name="Bindings">The viewer's key bindings, or null.</param>
/// <param name="ClientConVars">The client's convars by name, or null.</param>
/// <param name="RealTime">`gpGlobals->realtime`: the window's own clock.</param>
/// <param name="TickTime">The tick signals' clock where it is not <paramref name="RealTime"/> (D279, B913); null is the same.</param>
/// <param name="AnimationHeld">Whether the viewer's pause holds <paramref name="RealTime"/> this frame (D279, B917).</param>
/// <param name="AnimationPauses">How many such holds have begun (B917).</param>
/// <param name="Host">The host that drew the frame, or the one landed on <paramref name="Tick"/>; null gives no HUD state (D283).</param>
/// <param name="Fov">The local player's `GetFOV()`.</param>
/// <param name="ObserverMode">TF2's number for the camera mode asked for (<see cref="CameraPresenter.ObserverMode"/>), those without a view too (B1108).</param>
/// <param name="Followed">The player that camera follows, or null.</param>
/// <param name="Viewing">The camera the last frame was drawn through: the local player's `CalcView`, or null before one.</param>
/// <param name="Speaking">The speakers whose voice sounds now (`VoicePresenter.Speaking`), or null to ask <paramref name="Host"/>'s carry.</param>
/// <param name="ClientConVarsAt">The client's convars as a demo tick of the frame reads them, or null for all (B839).</param>
public readonly record struct HudView(
    DemoMoments? Demo,
    int Tick,
    TfWeaponData? Scripts,
    AttributeHooks? Hooks,
    KeyBindings? Bindings,
    Func<string, string?>? ClientConVars,
    float RealTime,
    float Fov,
    int ObserverMode,
    int? Followed,
    FreeCamera? Viewing = null,
    IReadOnlySet<int>? Speaking = null,
    Func<int, Func<string, string?>?>? ClientConVarsAt = null,
    float? TickTime = null,
    bool AnimationHeld = false,
    int AnimationPauses = 0,
    DemoHost? Host = null);
