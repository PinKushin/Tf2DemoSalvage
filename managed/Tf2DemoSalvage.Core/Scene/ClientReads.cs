using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What a client reads off its received entities and messages: one builder for each thing the scene and the HUD take from the
/// wire (D293), called by <see cref="DemoHost"/> and the feeds it runs.
/// </summary>
internal static partial class ClientReads
{
    /// <summary>The entity that carries every player's team and class.</summary>
    /// <remarks>
    /// **Class does not travel on the player entity; team does, and the entity's is the one the engine
    /// reads.** This said once that a modern player carries no `DT_BaseEntity.m_iTeamNum`; the
    /// `entity-census` probe on `demostf-cp_process_f12-2026-08-08-2207` has all 13 `CTFPlayer`
    /// instances entering with it (six 3, six 2, one 1). `GetTeamNumber()` returns that field, so a
    /// player's team is his own first and the resource's only when he sent none (B65,
    /// <see cref="PlayerTeam"/>).
    ///
    /// Both live on a single <c>CTFPlayerResource</c> entity as arrays indexed by entity index —
    /// <c>m_iTeam.003</c>, <c>m_iPlayerClass.003</c> — which is one entity for the whole server
    /// rather than a copy per player.
    /// </remarks>
    private const string ResourceClass = "CTFPlayerResource";

    /// <summary>The class every player entity has, spectators and the SourceTV camera included.</summary>
    internal const string PlayerClass = "CTFPlayer";

    /// <summary>The network class of `C_SpotlightEnd`, whose `ShouldInterpolate` is always true (B891 round 21).
    /// </summary>
    internal const string SpotlightEndClass = "CSpotlightEnd";

    /// <summary>The corpse entity, which is a separate entity from the player who died.</summary>
    /// <remarks>
    /// **A death is not an animation on the player** — the player goes `EF_NODRAW` and a
    /// `CTFRagdoll` appears (`docs/memory/death-is-ef-nodraw-not-an-animation.md`). So the corpse
    /// has its own slot, its own lifetime, and its own table.
    /// </remarks>
    internal const string RagdollClass = "CTFRagdoll";

    /// <summary>The entity a choreographed scene arrives on (B351).</summary>
    internal const string SceneEntityClass = "CSceneEntity";

    /// <summary>The table that declares <c>m_iState</c>, so a class reaching it is a weapon.</summary>
    /// <remarks>
    /// `SendPropInt( SENDINFO(m_iState), 8, SPROP_UNSIGNED )` lives in the MAIN
    /// `DT_BaseCombatWeapon` table (`basecombatweapon_shared.cpp:2871`) rather than in
    /// `DT_LocalWeaponData`, which is what makes another player's weapon answerable at all.
    /// </remarks>
    internal const string CombatWeaponTable = "DT_BaseCombatWeapon";

    /// <summary>The entity that carries the round.</summary>
    /// <remarks>
    /// **`CTFGameRulesProxy`, not the teamplay one it inherits from.** A demo's schema declares
    /// three proxies — `CGameRulesProxy`, `CTeamplayRoundBasedRulesProxy` and `CTFGameRulesProxy` —
    /// and TF2 instantiates the last, which reaches `m_iRoundState` through
    /// `teamplayroundbased_gamerules_data`.
    /// </remarks>
    private const string GameRulesClass = "CTFGameRulesProxy";

    /// <summary>Where the round state is, flattened.</summary>
    private const string RoundStateProperty = "DT_TeamplayRoundBasedRules.m_iRoundState";

    /// <summary>`GetWinningTeam()`: `m_iWinningTeam` (teamplayroundbased_gamerules.cpp:89), read by the HUD and by `IsLoser`.</summary>
    private const string WinningTeamProperty = "DT_TeamplayRoundBasedRules.m_iWinningTeam";

    /// <summary>`GetCurrentMatchGroup()`: `m_nMatchGroupType` (tf_gamerules.cpp:1536), read by the HUD and by `IsLoser`.</summary>
    private const string MatchGroupProperty = "DT_TFGameRules.m_nMatchGroupType";

    /// <summary>`m_bPlayingMannVsMachine` (tf_gamerules.cpp:1517), reached like the round through the proxy.</summary>
    private const string MannVsMachineProperty = "DT_TFGameRules.m_bPlayingMannVsMachine";

    /// <summary>`m_itHandle`, whom `IsIT` names (tf_gamerules.h:1325-1328).</summary>
    private const string ItHandleProperty = "DT_TFGameRules.m_itHandle";

    /// <summary>The class a player asked for (<see cref="ScenePlayer.DesiredPlayerClass"/>).</summary>
    internal const string DesiredClassProperty = "DT_TFPlayerShared.m_iDesiredPlayerClass";

    /// <summary>`mp_tournament`, which `IsInTournamentMode` reads (teamplayroundbased_gamerules.cpp:3487).</summary>
    private const string TournamentConVar = "mp_tournament";

    /// <summary>`tf_tournament_hide_domination_icons` (tf_player_shared.cpp:169).</summary>
    private const string HideDominationIconsConVar = "tf_tournament_hide_domination_icons";

    /// <summary>
    /// `IsInTournamentMode() &amp;&amp; tf_tournament_hide_domination_icons.GetBool()` (`ShouldShowNemesisIcon`, c_tf_player.cpp:9376-9395): both
    /// `!!GetInt`, so `0.5` is false (B823 review 3). The frame builder asks it once a frame.
    /// </summary>
    /// <param name="server">The frame's server ConVars.</param>
    /// <returns>Whether a tournament hides the domination icons.</returns>
    internal static bool HidesDominationIcons(ServerConVars server) =>
        server.GetBool(TournamentConVar) && server.GetBool(HideDominationIconsConVar);

    /// <summary>`m_halloweenScenario` (tf_gamerules.cpp:1531).</summary>
    private const string HalloweenScenarioProperty = "DT_TFGameRules.m_halloweenScenario";

    /// <summary>`IMPLEMENT_NETWORKCLASS_ALIASED( TFPlayerDestructionLogic, … )` (tf_logic_player_destruction.cpp:54).</summary>
    private const string PlayerDestructionClass = "CTFPlayerDestructionLogic";

    /// <summary>The objective resource, which names the timer the HUD shows.</summary>
    private const string ObjectiveResourceClass = "CTFObjectiveResource";

    /// <summary>A `team_round_timer`.</summary>
    private const string RoundTimerClass = "CTeamRoundTimer";

    /// <summary>A team entity — `DT_TFTeam`, which inherits `DT_Team` (`tf_team.cpp:43`, `team.cpp:40`).</summary>
    private const string TeamClass = "CTFTeam";

    /// <summary>Every round timer, as the time panel reads it; null when there is none, which costs no allocation.</summary>
    private static List<SceneRoundTimer>? RoundTimers(EntityStateTable entities)
    {
        List<SceneRoundTimer>? timers = null;

        foreach (EntityState timer in entities.OfClass(RoundTimerClass))
        {
            (timers ??= []).Add(new SceneRoundTimer(timer.EntityIndex)
            {
                Paused = timer.Integer("DT_TeamRoundTimer.m_bTimerPaused") is > 0,
                TimeRemaining = timer.Number("DT_TeamRoundTimer.m_flTimeRemaining") ?? 0f,
                EndTime = timer.Number("DT_TeamRoundTimer.m_flTimerEndTime") ?? 0f,
                MaxLength = timer.Integer("DT_TeamRoundTimer.m_nTimerMaxLength") ?? 0,
                Disabled = timer.Integer("DT_TeamRoundTimer.m_bIsDisabled") is > 0,
                ShowInHud = timer.Integer("DT_TeamRoundTimer.m_bShowInHUD") is > 0,
                Length = timer.Integer("DT_TeamRoundTimer.m_nTimerLength") ?? 0,
                SetupLength = timer.Integer("DT_TeamRoundTimer.m_nSetupTimeLength") ?? 0,

                // The constructor's `RT_STATE_NORMAL` (teamplay_round_timer.cpp:227) until the state is sent.
                State = timer.Integer("DT_TeamRoundTimer.m_nState") ?? SceneRoundTimer.StateNormal,
                ShowTimeRemaining = timer.Integer("DT_TeamRoundTimer.m_bShowTimeRemaining") is > 0,
                CaptureWatch = timer.Integer("DT_TeamRoundTimer.m_bInCaptureWatchState") is > 0,
                StopWatch = timer.Integer("DT_TeamRoundTimer.m_bStopWatchTimer") is > 0,
                TotalTime = timer.Number("DT_TeamRoundTimer.m_flTotalTime") ?? 0f,
            });
        }

        return timers;
    }

    /// <summary>`CObjectSentrygun` (tf_obj_sentrygun.cpp:131).</summary>
    private const string SentrygunClass = "CObjectSentrygun";

    /// <summary>`CObjectDispenser` (tf_obj_dispenser.cpp:86).</summary>
    private const string DispenserClass = "CObjectDispenser";

    /// <summary>`CObjectTeleporter` (tf_obj_teleporter.cpp:85).</summary>
    private const string TeleporterClass = "CObjectTeleporter";

    /// <summary>
    /// `IBaseObjectAutoList` (c_baseobject.cpp:47): every Engineer building and every sapper; null when there is none, which costs no
    /// allocation.
    /// </summary>
    private static List<SceneBuilding>? Buildings(EntityStateTable entities)
    {
        List<SceneBuilding>? buildings = null;

        foreach (EntityState building in entities.OfClass(SentrygunClass)
            .Concat(entities.OfClass(DispenserClass))
            .Concat(entities.OfClass(TeleporterClass))
            .Concat(entities.OfClass(SceneBuilding.SapperClass)))
        {
            (int type, int mode) = building.BuildingType();
            int? parent = entities.Resolve(building.MoveParent());

            (buildings ??= []).Add(new SceneBuilding(building.EntityIndex)
            {
                Health = building.Integer("DT_BaseObject.m_iHealth") ?? 0,
                MaxHealth = building.Integer("DT_BaseObject.m_iMaxHealth") ?? 0,
                ObjectType = type,
                ObjectMode = mode,
                Team = building.Integer("DT_BaseEntity.m_iTeamNum"),
                BuilderEntityIndex = EntityState.Slot(building.Integer("DT_BaseObject.m_hBuilder")),
                Sapped = building.Integer("DT_BaseObject.m_bHasSapper") is > 0,
                Disabled = building.Integer("DT_BaseObject.m_bDisabled") is > 0,
                Building = building.Integer("DT_BaseObject.m_bBuilding") is > 0,
                Placing = building.Integer("DT_BaseObject.m_bPlacing") is > 0,
                Carried = building.Integer("DT_BaseObject.m_bCarried") is > 0,
                MapPlaced = building.Integer("DT_BaseObject.m_bWasMapPlaced") is > 0,
                Drawn = building.IsDrawn,
                MiniBuilding = building.Integer("DT_BaseObject.m_bMiniBuilding") is > 0,
                DisposableBuilding = building.Integer("DT_BaseObject.m_bDisposableBuilding") is > 0,
                UpgradeLevel = building.Integer("DT_BaseObject.m_iUpgradeLevel") ?? 0,
                HighestUpgradeLevel = building.Integer("DT_BaseObject.m_iHighestUpgradeLevel") ?? 0,
                PlasmaDisabled = building.Integer("DT_BaseObject.m_bPlasmaDisable") is > 0,
                UpgradeMetal = building.Integer("DT_BaseObject.m_iUpgradeMetal") ?? 0,
                UpgradeMetalRequired = building.Integer("DT_BaseObject.m_iUpgradeMetalRequired") ?? 0,
                PercentageConstructed = building.Number("DT_BaseObject.m_flPercentageConstructed") ?? 0f,
                SentryState = building.Integer("DT_ObjectSentrygun.m_iState"),
                SentryAmmoShells = building.Integer("DT_ObjectSentrygun.m_iAmmoShells"),
                SentryAmmoRockets = building.Integer("DT_ObjectSentrygun.m_iAmmoRockets"),
                DispenserAmmoMetal = building.Integer("DT_ObjectDispenser.m_iAmmoMetal"),
                TeleporterState = building.Integer("DT_ObjectTeleporter.m_iState"),
                TeleporterRechargeTime = building.Number("DT_ObjectTeleporter.m_flRechargeTime"),
                TeleporterRechargeDuration = building.Number("DT_ObjectTeleporter.m_flCurrentRechargeDuration"),
                Mins = building.Vector("DT_CollisionProperty.m_vecMins"),
                Maxs = building.Vector("DT_CollisionProperty.m_vecMaxs"),
                SolidType = building.Integer("DT_CollisionProperty.m_nSolidType") ?? 0,
                SolidFlags = building.Integer("DT_CollisionProperty.m_usSolidFlags") ?? 0,
                Position = building.Origin(),
                Hangs = parent is not null,
                Parent = parent,
                Kills = building.Integer("DT_SentrygunLocalData.m_iKills") ?? 0,
                Assists = building.Integer("DT_SentrygunLocalData.m_iAssists") ?? 0,
                TimesUsed = building.Integer("DT_ObjectTeleporter.m_iTimesUsed") ?? 0,
            });
        }

        return buildings;
    }

    /// <summary>
    /// Every dropped weapon and revive marker — the entities whose `IsVisibleToTargetID` can answer true
    /// (tf_dropped_weapon.cpp:473, tf_revive.h:58) — and every robot, whose `IsHealthBarVisible` does
    /// (tf_robot_destruction_robot.h:295); null when there is none, which costs no allocation.
    /// </summary>
    private static List<SceneIdEntity>? IdEntities(EntityStateTable entities, Func<int, string?> modelPath)
    {
        List<SceneIdEntity>? found = null;

        foreach (EntityState weapon in entities.OfClass("CTFDroppedWeapon"))
        {
            (found ??= []).Add(IdEntity(weapon, SceneIdEntityKind.DroppedWeapon) with
            {
                // `SetModel` (tf_dropped_weapon.cpp:98): `VPhysicsInitNormal` (:113) collides as this model's .phy.
                Model = weapon.ModelIndex() is { } index ? modelPath(index) : null,
                ItemValid = weapon.Integer("DT_ScriptCreatedItem.m_bInitialized") is > 0,
                ItemDefinition = weapon.ItemDefinitionIndex(),
                ItemQuality = weapon.Integer("DT_ScriptCreatedItem.m_iEntityQuality") ?? 0,
                AccountId = unchecked((uint)(weapon.Integer("DT_ScriptCreatedItem.m_iAccountID") ?? 0)),
                ItemId = ItemFields.ItemIdOf(weapon),
                ChargeLevel = weapon.Number("DT_TFDroppedWeapon.m_flChargeLevel") ?? 0f,
            });
        }

        foreach (EntityState marker in entities.OfClass("CTFReviveMarker"))
        {
            (found ??= []).Add(IdEntity(marker, SceneIdEntityKind.ReviveMarker) with
            {
                Health = marker.Integer("DT_TFReviveMarker.m_iHealth") ?? 0,
                MaxHealth = marker.Integer("DT_TFReviveMarker.m_iMaxHealth") ?? 0,
                OwnerEntityIndex = EntityState.Slot(marker.Integer("DT_TFReviveMarker.m_hOwner")),
            });
        }

        foreach (EntityState robot in entities.OfClass("CTFRobotDestruction_Robot"))
        {
            (found ??= []).Add(IdEntity(robot, SceneIdEntityKind.Robot) with
            {
                Health = robot.Integer("DT_TFRobotDestruction_Robot.m_iHealth") ?? 0,
                MaxHealth = robot.Integer("DT_TFRobotDestruction_Robot.m_iMaxHealth") ?? 0,

                // `g_RobotData[ m_eType ]`.
                HealthBarHeight = robot.Integer("DT_TFRobotDestruction_Robot.m_eType") switch { 1 => -30f, 2 => -10f, _ => -35f },
            });
        }

        return found;
    }

    /// <summary>What every <see cref="SceneIdEntity"/> shares: team, placement and collision.</summary>
    private static SceneIdEntity IdEntity(EntityState entity, SceneIdEntityKind kind) => new(entity.EntityIndex, kind)
    {
        Team = entity.Integer("DT_BaseEntity.m_iTeamNum"),
        Position = entity.Origin(),
        Angles = entity.Angles(),
        Mins = entity.Vector("DT_CollisionProperty.m_vecMins"),
        Maxs = entity.Vector("DT_CollisionProperty.m_vecMaxs"),
        SolidType = entity.Integer("DT_CollisionProperty.m_nSolidType") ?? 0,
        SolidFlags = entity.Integer("DT_CollisionProperty.m_usSolidFlags") ?? 0,
    };

    /// <summary>Every team entity, as `CTFHudMatchStatus` reads scores; null when there is none, which costs no allocation.</summary>
    private static List<SceneTeam>? Teams(EntityStateTable entities)
    {
        List<SceneTeam>? teams = null;

        foreach (EntityState team in entities.OfClass(TeamClass))
        {
            (teams ??= []).Add(new SceneTeam(team.Integer("DT_Team.m_iTeamNum") ?? 0)
            {
                Score = team.Integer("DT_Team.m_iScore") ?? 0,
                RoundsWon = team.Integer("DT_Team.m_iRoundsWon") ?? 0,
                FlagCaptures = team.Integer("DT_TFTeam.m_nFlagCaptures") ?? 0,
                Role = team.Integer("DT_TFTeam.m_iRole") ?? 0,
                Leader = EntityState.Slot(team.Integer("DT_TFTeam.m_hLeader")),
                Name = team.Text("DT_Team.m_szTeamname") ?? string.Empty,
                Players = team.TeamPlayers(),
            });
        }

        return teams;
    }

    /// <summary>`MAX_PLAYERS` on `TF_DLL` (`shareddefs.h:254`): how many resource slots to walk.</summary>
    private const int MaxPlayerSlots = 101;

    /// <summary>
    /// Every player slot `CTFClientScoreBoardDialog::UpdatePlayerList` would list — connected or
    /// valid, whether or not the slot has a positioned entity this tick (`tf_clientscoreboard.cpp:1284-1286`);
    /// null when there is no resource entity, which costs no allocation.
    /// </summary>
    /// <param name="entities">The entities received so far.</param>
    /// <param name="tally">`m_aPlayerScoreStats`, in Mann vs. Machine; null elsewhere, where no wave has ended.</param>
    private static List<SceneScoreboardPlayer>? ScoreboardPlayers(EntityStateTable entities, MannVsMachineTally? tally)
    {
        if (ResourceOf(entities) is not { } resource)
        {
            return null;
        }

        List<SceneScoreboardPlayer>? players = null;

        for (int slot = 1; slot <= MaxPlayerSlots; slot++)
        {
            bool connected = resource.Integer(ResourceKey.Connected[slot]) is > 0;
            bool valid = resource.Integer(ResourceKey.Valid[slot]) is > 0;

            if (!connected && !valid)
            {
                continue;
            }

            (players ??= []).Add(new SceneScoreboardPlayer(slot)
            {
                Connected = connected,
                Valid = valid,
                Team = TeamOf(resource, slot, mannVsMachine: tally is not null),
                Alive = resource.Integer(ResourceKey.Alive[slot]) is > 0,
                Score = resource.Integer(ResourceKey.Score[slot]) ?? 0,
                TotalScore = resource.Integer(ResourceKey.TotalScore[slot]) ?? 0,
                Deaths = resource.Integer(ResourceKey.Deaths[slot]) ?? 0,
                Ping = resource.Integer(ResourceKey.Ping[slot]) ?? 0,
                PlayerClass = resource.Integer(ResourceKey.Class[slot]),
                ActiveDominations = resource.Integer(ResourceKey.ActiveDominations[slot]) ?? 0,
                KillStreak = resource.Integer(ResourceKey.Streaks[slot * ResourceKey.StreakKinds]) ?? 0,
                Health = resource.Integer(ResourceKey.Health[slot]) ?? 0,
                MaxHealth = resource.Integer(ResourceKey.MaxHealth[slot]) ?? 0,
                NextRespawnTime = resource.Number(ResourceKey.NextRespawnTime[slot]),
                BuybackCredits = resource.Integer(ResourceKey.BuybackCredits[slot]) ?? 0,
                ChargeLevel = resource.Integer(ResourceKey.ChargeLevel[slot]) ?? 0,
                PlayerClassWhenKilled = resource.Integer(ResourceKey.PlayerClassWhenKilled[slot]) ?? 0,
                ArenaSpectator = resource.Integer(ResourceKey.ArenaSpectator[slot]) is > 0,
                Stats = ScoreStats(resource, slot).Plus(tally?.Before(slot) ?? default),
            });
        }

        return players;
    }

    /// <summary>`C_TF_PlayerResource::GetTeam` (c_tf_playerresource.cpp:86): in Mann vs. Machine whoever has no team yet is one of the defenders.</summary>
    private static int? TeamOf(EntityState resource, int slot, bool mannVsMachine)
    {
        int? team = resource.Integer(ResourceKey.Team[slot]);

        return mannVsMachine && (team ?? 0) == SceneTeams.Unassigned ? SceneTeams.Red : team;
    }

    /// <summary>
    /// The accounts `GetPlayerBySteamID` finds, each once: of those the player resource has as connected, since <paramref name="roster"/> keeps whoever left
    /// until another takes his slot. A bot has none.
    /// </summary>
    /// <param name="resource">`g_PR`; null for none.</param>
    /// <param name="roster">`userinfo` as read so far; null for nobody.</param>
    /// <returns>Them.</returns>
    internal static HashSet<uint> AccountsHere(EntityState? resource, IReadOnlyDictionary<int, PlayerInfo>? roster)
    {
        HashSet<uint> here = [];

        for (int slot = 1; resource is not null && roster is not null && slot <= MaxPlayerSlots; slot++)
        {
            if (roster.TryGetValue(slot, out PlayerInfo player) && player.FriendsId != 0 && resource.Integer(ResourceKey.Connected[slot]) is > 0)
            {
                here.Add(player.FriendsId);
            }
        }

        return here;
    }

    /// <summary>`g_TF_PR`.</summary>
    /// <param name="entities">The entities received so far; null before any.</param>
    /// <returns>The player resource, or null for none.</returns>
    internal static EntityState? ResourceOf(EntityStateTable? entities) => entities?.OfClass(ResourceClass).FirstOrDefault();

    /// <summary>`GetArrayValue` of each array a scoreboard sums, for every slot that is connected or valid (c_tf_playerresource.cpp:121).</summary>
    /// <param name="resource">The player resource.</param>
    /// <returns>Them, as sent.</returns>
    internal static IEnumerable<(int Slot, SceneScoreStats Stats)> ScoreStats(EntityState resource)
    {
        for (int slot = 1; slot <= MaxPlayerSlots; slot++)
        {
            if (resource.Integer(ResourceKey.Connected[slot]) is > 0 || resource.Integer(ResourceKey.Valid[slot]) is > 0)
            {
                yield return (slot, ScoreStats(resource, slot));
            }
        }
    }

    private static SceneScoreStats ScoreStats(EntityState resource, int slot) => new(
        resource.Integer(ResourceKey.Damage[slot]) ?? 0,
        resource.Integer(ResourceKey.DamageAssist[slot]) ?? 0,
        resource.Integer(ResourceKey.DamageBoss[slot]) ?? 0,
        resource.Integer(ResourceKey.Healing[slot]) ?? 0,
        resource.Integer(ResourceKey.HealingAssist[slot]) ?? 0,
        resource.Integer(ResourceKey.DamageBlocked[slot]) ?? 0,
        resource.Integer(ResourceKey.CurrencyCollected[slot]) ?? 0,
        resource.Integer(ResourceKey.BonusPoints[slot]) ?? 0);

    private static readonly string[] TeamProperties = EntityState.TeamProperties;

    /// <summary>The user message the server opens a viewport panel with — `CBasePlayer::ShowViewPortPanel`.</summary>
    private const string SpectatorGuiMenu = "VGUIMenu";

    /// <summary>
    /// What `__MsgFunc_VGUIMenu` does with the spectator GUI for a user message (B516): a `VGUIMenu` for `specgui` opens or
    /// closes it; any other message leaves it.
    /// </summary>
    /// <param name="message">The user message.</param>
    /// <returns>Its show flag, or null when it is not one for `specgui`.</returns>
    internal static bool? SpectatorGuiShow(UserMessage message) =>
        message is { Name: SpectatorGuiMenu, Fields: { } menu } && menu.Any(field => field is { Key: "panel", Value: "specgui" })
            ? menu.Any(field => field is { Key: "show", Value: true })
            : null;

    /// <summary>What a `Shake` user message says, or null for any other (`view_effects.cpp:147-157`).</summary>
    internal static (int Command, float Amplitude, float Frequency, float Duration)? ShakeOf(UserMessage message)
    {
        if (message is not { Name: "Shake", Fields: { } fields })
        {
            return null;
        }

        Dictionary<string, object?> values = fields.ToDictionary(static field => field.Key, static field => field.Value, StringComparer.Ordinal);
        return values["command"] is int command && values["amplitude"] is float amplitude && values["frequency"] is float frequency &&
            values["duration"] is float duration
            ? (command, amplitude, frequency, duration)
            : null;
    }

    private const string ControlPointStartTouch = "controlpoint_starttouch";

    private const string ControlPointEndTouch = "controlpoint_endtouch";

    /// <summary>`CHud::ResetHUD`'s message, at which `CHudControlPointIcons::Reset` (:753) clears `m_iCurrentCP`.</summary>
    internal const string ResetHudMessage = SceneUserMessage.ResetHud;

    /// <summary>
    /// What `CHudControlPointIcons::FireGameEvent` reads for `m_iCurrentCP` (hud_controlpointicons.cpp:874-891): the player a
    /// `controlpoint_starttouch` names and its area, or the player an `endtouch` names and -1.
    /// </summary>
    /// <param name="name">The event's name.</param>
    /// <param name="values">Its fields.</param>
    /// <returns>The player and the point, or null for any other event.</returns>
    internal static (int Player, int Area)? TouchOf(string name, IReadOnlyDictionary<string, object?> values) => name switch
    {
        ControlPointStartTouch => (SceneGameEvent.IntOf(values, "player"), SceneGameEvent.IntOf(values, "area")),
        ControlPointEndTouch => (SceneGameEvent.IntOf(values, "player"), -1),
        _ => null,
    };

    /// <summary>
    /// A user message the HUD keeps (<see cref="SceneUserMessage"/>): the chat's, bodies kept, since the HUD needs what
    /// `CBaseHudChat::MsgFunc_SayText2` reads, colour codes and all; and the others the HUD hears, by their registered names.
    /// </summary>
    /// <param name="message">The message read.</param>
    /// <param name="tick">The tick of the packet that carried it.</param>
    /// <returns>The kept message, or null for one the HUD does not keep.</returns>
    internal static SceneUserMessage? HudMessageOf(INetMessage message, int tick) => message switch
    {
        ChatMessage chat => new SceneUserMessage(tick, SceneUserMessage.SayText2, chat.Body),
        UserMessage { UserMessageType: SceneUserMessage.SayText or SceneUserMessage.SayText2 or SceneUserMessage.TextMsg } user =>
            new SceneUserMessage(tick, user.UserMessageType, user.Body),
        UserMessage
        {
            Name: SceneUserMessage.PlayerPickupWeapon or SceneUserMessage.MvmAnnouncement or SceneUserMessage.MvmVictory or
                SceneUserMessage.MvmWaveFailed or SceneUserMessage.MvmServerKickTimeUpdate or SceneUserMessage.VoiceSubtitle or
                SceneUserMessage.HudArenaNotify or SceneUserMessage.HudNotify or SceneUserMessage.HudNotifyCustom or
                SceneUserMessage.HudMsg or SceneUserMessage.ResetHud or SceneUserMessage.HintText or SceneUserMessage.KeyHintText or
                SceneUserMessage.ShowMenu or SceneUserMessage.RobotPointsChanged or SceneUserMessage.PlayerBonusPoints
        } named => new SceneUserMessage(tick, named.UserMessageType, named.Body) { Name = named.Name },
        _ => null,
    };

    /// <summary>An `svc_VoiceData` with a body, as <see cref="DemoHost"/> keeps it (D283 group C).</summary>
    /// <param name="spoken">The message.</param>
    /// <param name="tick">The tick it is read at.</param>
    /// <param name="init">The ordinal of the `svc_VoiceInit` in force, by stream order, or -1 for none.</param>
    /// <param name="roster">The `userinfo` table by entity as read so far.</param>
    /// <returns>The packet.</returns>
    internal static SceneVoice VoiceOf(VoiceDataMessage spoken, int tick, int init, IReadOnlyDictionary<int, PlayerInfo> roster) =>
        new(
            tick,
            spoken.Client,
            spoken.Proximity != 0,
            spoken.Body,
            init,
            // `GetPlayerInfo( m_nFromClient + 1 )`: the roster is keyed by entity, the slot plus one.
            roster.TryGetValue(spoken.Client + 1, out PlayerInfo speaker) ? speaker.Name : null);

    /// <summary>An `svc_VoiceInit`, as <see cref="DemoHost"/> keeps it.</summary>
    /// <param name="init">The message.</param>
    /// <param name="tick">The tick it is read at.</param>
    /// <param name="protocol">The demo's network protocol, which dates the client the init met.</param>
    /// <returns>The init.</returns>
    internal static SceneVoiceInit VoiceInitOf(VoiceInitMessage init, int tick, int protocol) =>
        new(tick, init.Codec, init.Quality, init.SampleRate, protocol);

    /// <summary>`m_bPlayerReady[ MAX_PLAYERS_ARRAY_SAFE ]`, a byte in each player's own slot (B1309).</summary>
    private static readonly ElementKeys PlayerReadyKeys = new("m_bPlayerReady", 102);

    private static UInt128 PlayersReady(EntityState? gameRules)
    {
        UInt128 ready = 0;

        for (int player = 1; gameRules is not null && player < 102; player++)
        {
            if (gameRules.Integer(PlayerReadyKeys[player]) is > 0)
            {
                ready |= UInt128.One << player;
            }
        }

        return ready;
    }

    /// <summary>
    /// The state a frame's HUD, camera and effects read off the entities received so far: the game rules, the round
    /// timers, the buildings, the teams, the scoreboard, the objective resource, the flags, Pass Time and robot destruction.
    /// The host reads one a packet off its own table (D283 group B).
    /// </summary>
    /// <param name="tick">The frame's tick.</param>
    /// <param name="entities">The entities received so far.</param>
    /// <param name="last">The frame before, whose objectives, flags, Pass Time and robot destruction carry client state.</param>
    /// <param name="recorderTeam">The local player's team.</param>
    /// <param name="isDormant">Whether an entity is out of the PVS.</param>
    /// <param name="modelPath">A model index's path.</param>
    /// <param name="materials">The names the objective resource's icons are interned in.</param>
    /// <param name="now">The frame's time, in seconds.</param>
    /// <param name="tally">What the client counts of Mann vs. Machine's waves.</param>
    /// <param name="account">The local player's Steam account; 0 for none.</param>
    /// <param name="roster">`userinfo` as read so far; null for nobody.</param>
    /// <returns>The frame.</returns>
    internal static HostFrame ReadFrame(
        int tick, EntityStateTable entities, HostFrame? last, int? recorderTeam,
        Func<int, bool> isDormant, Func<int, string?> modelPath, NameTable materials, float now, MannVsMachineTally tally, uint account,
        IReadOnlyDictionary<int, PlayerInfo>? roster = null)
    {
            // **The round, from the game rules entity there is exactly one of.** `m_iRoundState`
            // is declared in `DT_TeamplayRoundBasedRules` and reaches `CTFGameRulesProxy` through
            // `teamplayroundbased_gamerules_data` — confirmed present in a modern demo's own
            // schema. Null when the demo has no such entity, which every pre-2009 era specimen
            // does not.
            EntityState? gameRules = entities.OfClass(GameRulesClass).FirstOrDefault();
            int? roundState = gameRules?.Integer(RoundStateProperty);
            EntityState? boss = entities.OfClass("CMonsterResource").FirstOrDefault();
            SceneGameRules rules = new(
                gameRules?.Integer(MannVsMachineProperty) is > 0,
                gameRules?.Integer(HalloweenScenarioProperty) ?? 0,
                entities.OfClass(PlayerDestructionClass).Any())
            {
                MannVsMachineAlarm = gameRules?.Integer("DT_TFGameRules.m_bMannVsMachineAlarmStatus") is > 0,
                WaitingForPlayers = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bInWaitingForPlayers") is > 0,
                AwaitingReadyRestart = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bAwaitingReadyRestart") is > 0,
                RestartRoundTime = gameRules?.Number("DT_TeamplayRoundBasedRules.m_flRestartRoundTime") ?? -1f,
                CountdownTime = gameRules?.Number("DT_TeamplayRoundBasedRules.m_flCountdownTime") ?? -1f,
                TeamReady = (gameRules?.Integer("m_bTeamReady.002") is > 0, gameRules?.Integer("m_bTeamReady.003") is > 0),
                PlayersReady = PlayersReady(gameRules),
                HaveMinPlayersToEnableReady = gameRules?.Integer("DT_TFGameRules.m_bHaveMinPlayersToEnableReady") is > 0,
                Overtime = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bInOvertime") is > 0,
                Setup = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bInSetup") is > 0,
                SwitchedTeams = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bSwitchedTeamsThisRound") is > 0,
                TeamGoals = (gameRules?.Text("DT_TFGameRules.m_pszTeamGoalStringRed"), gameRules?.Text("DT_TFGameRules.m_pszTeamGoalStringBlue")),
                StopWatch = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bStopWatch") is > 0,
                StopWatchWinner = gameRules?.Integer("DT_TFGameRules.m_bStopWatchWinner") is > 0,
                BossHealth = (boss?.Integer("DT_MonsterResource.m_iBossHealthPercentageByte") ?? 0) / 255f,
                BossState = boss?.Integer("DT_MonsterResource.m_iBossState") ?? 0,
                StopWatchState = gameRules?.Integer("DT_TFGameRules.m_nStopWatchState") ?? 0,
                StopWatchTimer = entities.OfClass(ObjectiveResourceClass).FirstOrDefault()?.Integer("DT_BaseTeamObjectiveResource.m_iStopWatchTimer") ?? 0,
                GameType = gameRules?.Integer("DT_TFGameRules.m_nGameType") ?? 0,
                HudType = gameRules?.Integer("DT_TFGameRules.m_nHudType") ?? 0,
                TrainingHudVisible = gameRules?.Integer("DT_TFGameRules.m_bIsTrainingHUDVisible") is > 0,
                WaitingForTrainingContinue = gameRules?.Integer("DT_TFGameRules.m_bIsWaitingForTrainingContinue") is > 0,
                PlayingRobotDestruction = gameRules?.Integer("DT_TFGameRules.m_bPlayingRobotDestructionMode") is > 0,
                PlayersInHell = gameRules?.Integer("DT_TFGameRules.m_bHelltowerPlayersInHell") is > 0,
                MultipleTrains = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_bMultipleTrains") is > 0,
                PlayingSpecialDelivery = gameRules?.Integer("DT_TFGameRules.m_bPlayingSpecialDeliveryMode") is > 0,
                CapturePointEnableTime = gameRules?.Number("DT_TFGameRules.m_flCapturePointEnableTime") ?? 0f,
                ForceUpgrades = gameRules?.Integer("DT_TFGameRules.m_nForceUpgrades") ?? 0,
                TruceActive = gameRules?.Integer("DT_TFGameRules.m_bTruceActive") is > 0,
                PlayingHybridCtfCp = gameRules?.Integer("DT_TFGameRules.m_bPlayingHybrid_CTF_CP") is > 0,
                RoundsPlayed = gameRules?.Integer("DT_TeamplayRoundBasedRules.m_nRoundsPlayed") ?? 0,
                MapResetTime = gameRules?.Number("DT_TeamplayRoundBasedRules.m_flMapResetTime") ?? 0f,
                ActiveMinigame = entities.OfClass("CTFMinigameLogic").FirstOrDefault() is { } minigameLogic
                    && EntityState.Slot(minigameLogic.Integer("DT_TFMinigameLogic.m_hActiveMinigame")) is not null,
                MatchGroup = gameRules?.Integer(MatchGroupProperty) ?? -1,
                Koth = gameRules?.Integer("DT_TFGameRules.m_bPlayingKoth") is > 0,
                Medieval = gameRules?.Integer("DT_TFGameRules.m_bPlayingMedieval") is > 0,
                ShowMatchSummary = gameRules?.Integer("DT_TFGameRules.m_bShowMatchSummary") is > 0,
                MapHasMatchSummaryStage = gameRules?.Integer("DT_TFGameRules.m_bMapHasMatchSummaryStage") is > 0,
                PartyLeaderRed = entities.OfClass(ResourceClass).FirstOrDefault()?.Integer("DT_TFPlayerResource.m_iPartyLeaderRedTeamIndex") ?? 0,
                PartyLeaderBlue = entities.OfClass(ResourceClass).FirstOrDefault()?.Integer("DT_TFPlayerResource.m_iPartyLeaderBlueTeamIndex") ?? 0,
                EventTeamStatus = entities.OfClass(ResourceClass).FirstOrDefault()?.Integer("DT_TFPlayerResource.m_iEventTeamStatus") ?? 0,
                BlueKothTimer = EntityState.Slot(gameRules?.Integer("DT_TFGameRules.m_hBlueKothTimer")),
                RedKothTimer = EntityState.Slot(gameRules?.Integer("DT_TFGameRules.m_hRedKothTimer")),
                TimerToShowInHud = entities.OfClass(ObjectiveResourceClass).FirstOrDefault()?.Integer("DT_BaseTeamObjectiveResource.m_iTimerToShowInHUD") ?? 0,
                InTraining = gameRules?.Integer("DT_TFGameRules.m_bIsInTraining") is > 0,
                WinningTeam = gameRules?.Integer(WinningTeamProperty),
                MapHolidayType = gameRules?.Integer("DT_TFGameRules.m_nMapHolidayType") ?? 0,
                RopesHolidayLightsAllowed = gameRules?.Integer("DT_TFGameRules.m_bRopesHolidayLightsAllowed") is not 0,
                PowerupMode = gameRules?.Integer("DT_TFGameRules.m_bPowerupMode") is > 0,
                Present = gameRules is not null,
                NextRespawnWave = (gameRules?.Number("m_flNextRespawnWave.002") ?? 0f, gameRules?.Number("m_flNextRespawnWave.003") ?? 0f),
                TeamRespawnWaveTimes = (gameRules?.Number("m_TeamRespawnWaveTimes.002") ?? -1f, gameRules?.Number("m_TeamRespawnWaveTimes.003") ?? -1f),
                // `GetRobotDestructionLogic()`, which player destruction's logic also registers as (it derives from it).
                RobotDestructionRespawnScale = entities.OfClass("CTFRobotDestructionLogic").Concat(entities.OfClass(PlayerDestructionClass)).FirstOrDefault() is { } robotLogic
                    ? (robotLogic.Number("DT_TFRobotDestructionLogic.m_flRedTeamRespawnScale") ?? 0f,
                        robotLogic.Number("DT_TFRobotDestructionLogic.m_flBlueTeamRespawnScale") ?? 0f)
                    : null,
            };

            return new HostFrame(
                tick, recorderTeam, roundState, rules, entities.PacketTick > 0 ? entities.PacketTick : null,
                RoundTimers(entities), Buildings(entities), Teams(entities), ScoreboardPlayers(entities, rules.MannVsMachine ? tally : null),
                IdEntities(entities, modelPath),
                SceneObjectives.Read(entities.OfClass(ObjectiveResourceClass).FirstOrDefault(), last?.Objectives, materials, now, recorderTeam, rules, roundState),
                SceneFlags.Read(entities, last?.Flags, isDormant),
                ScenePasstime.Read(entities, last?.Passtime),
                SceneRobotDestruction.Read(entities, last?.RobotDestruction, isDormant))
            {
                Wave = rules.MannVsMachine
                    ? SceneWave.Read(
                        entities.OfClass(ObjectiveResourceClass).FirstOrDefault(), last?.Wave, entities.OfClass("CMannVsMachineStats").FirstOrDefault(),
                        SceneWave.BossesOf(entities, ResourceOf(entities), last?.Wave, isDormant), tally, account, AccountsHere(ResourceOf(entities), roster))
                    : null,
            };
    }

    /// <summary>The tick a temp entity FIRES on — `CL_QueueEvent`, read out of `engine.dll` (`0x1801f9bc0`, B415).</summary>
    /// <param name="arrival">The tick its message arrived on.</param>
    /// <param name="delay">Its own fire delay, the 8-bit hundredths the message carries.</param>
    /// <param name="interval">Seconds per tick; non-positive falls back to TF2's.</param>
    /// <param name="interpolation">`GetClientInterpAmount()` — the WATCHER's, from the viewer's config.</param>
    /// <returns>The first tick at or after the moment it fires.</returns>
    /// <remarks>
    /// <code>
    /// fire_delay = now + delay
    /// if ( cl.m_nMaxClients &gt; 1 || demo playing back )  fire_delay += GetClientInterpAmount()
    /// </code>
    /// **So an effect fires one interpolation window late, when the drawn entities have reached the state it was sent
    /// with.** A server impact lands on the struck player as the client DRAWS it, and a tracer leaves the muzzle where
    /// the gun is drawn. Fired on arrival, every effect ran ~7 ticks ahead of the entities, and a bullet's decal missed a
    /// moving player's hitboxes by the distance they cover in 0.1 s.
    ///
    /// **Rounded DOWN: it fires inside the tick its time falls in.** `CClientState::GetTime` (`0x1800a3020`) is
    /// `tickcount * interval + m_tickRemainder` outside simulation, so the clock `CL_FireEvents` reads runs between
    /// ticks. This rounded up once, on the belief that frames saw whole ticks, and fired every effect a tick late —
    /// f12's scattergun impact at 13850 where TF2 played it at 13849.
    /// </remarks>
    internal static int FireTick(
        int arrival, float delay, double interval, double interpolation = SceneMath.DefaultInterpolation)
    {
        double seconds = interval > 0d ? interval : SceneMath.Tf2TickInterval;

        return arrival + (int)Math.Floor(((delay + interpolation) / seconds) + 1e-6d);
    }

    /// <summary>`C_BaseEntity::Instance( hEntity )->IsPlayer()` — the entity at an index exists and is a player.</summary>
    /// <remarks>
    /// Existence in the table and not visibility: the client's list keeps a dormant entity, and so does this.
    /// </remarks>
    internal static bool IsPlayer(EntityStateTable entities, int index) =>
        entities.TryGet(index, out EntityState? entity) &&
        PlayerClass.Equals(entity.ClassName, StringComparison.Ordinal);

    internal static string? ModelFor(EntityState state, ModelPrecache precache, int protocol)
    {
        if (PlayerClass.Equals(state.ClassName, StringComparison.Ordinal))
        {
            return string.Empty;
        }

        // **A weapon in the world is its WORLD model, which is a different property.** A carried
        // weapon's m_nModelIndex holds the VIEW model, so reading it here drew the owner's
        // first-person arms as scenery — every weapon the player carried, all resolving to
        // c_soldier_arms.mdl, stacked at the hand on top of the real viewmodel (B160).
        //
        // m_iWorldModelIndex is sent by DT_BaseCombatWeapon (basecombatweapon_shared.cpp:2870) and
        // is what the client draws the world model from (tf_weaponbase.cpp:2144).
        //
        // Preferred rather than exclusive: an entity that is not a weapon does not declare the
        // table at all, and a weapon that somehow sent no world model still has its base index to
        // fall back on, which is no worse than what it had before.
        //
        // **A rope has no model, and its renderable is its material** (B477): `DT_RopeKeyframe` sends no
        // `m_nModelIndex`, and `C_RopeKeyframe::OnDataChanged` draws the material `m_iRopeMaterialModelIndex` names
        // (`c_rope.cpp:1294-1309`). Carried as the track's model path, it is what admits the rope and what loads the
        // material it is drawn with.
        int? index = state.WorldModelIndex() ?? state.ModelIndex() ?? state.RopeMaterialIndex();

        // The engine's own compatibility shim: protocol 20 and below packed indices below -1.
        // See ModelPrecache.Unpack and docs/findings/19-model-indices.md.
        return index is { } rawIndex
            ? precache.Path(ModelPrecache.Unpack(rawIndex, protocol))
            : null;
    }

    /// <summary>
    /// The one builder of a drawn prop from an entity's identity and pose (D293).
    /// </summary>
    /// <param name="entityIndex">The entity's slot.</param>
    /// <param name="serialNumber">The occupant's serial.</param>
    /// <param name="noIk">Whether its class gets no IK (B739).</param>
    /// <param name="tfWearable">Whether it is a `CTFWearable`.</param>
    /// <param name="facts">Its identity as held at the moment drawn.</param>
    /// <param name="pose">Its pose as drawn.</param>
    /// <param name="recorderTeam">The recorder's team, or null.</param>
    /// <returns>The prop.</returns>
    internal static SceneProp PropOf(
        int entityIndex, int serialNumber, bool noIk, bool tfWearable, in ScenePropFacts facts, in ScenePose pose, int? recorderTeam) =>
        new(
            // **The pose as sampled, with no player-animation inputs derived from it** (B258).
            // `Moving` was called here for every prop, and it computes `move_x`, `move_y` and
            // `Speed` — which come from `CBasePlayerAnimState::ComputePoseParam_MoveYaw` and exist
            // nowhere outside `base_playeranimstate.cpp` and `multiplayer_animstate.cpp`. A
            // `C_BaseAnimating` prop has no animation state, so the engine derives none of this
            // for one: a resupply locker does not have legs. And it never ran for a player here
            // anyway — player tracks live in `_playerTracks`, and `PlayerProps` carries the values
            // `PlayersAt` computes onto the player's own `SceneProp`.
            entityIndex, facts.ModelPath, facts.Kind, pose,

            // **From the POSE, because the weapon state is the one of these that changes while an
            // entity lives** (B244). The rest — the parent, the owner, the item, the model — come from
            // `facts`, as the entity held them at the drawn tick (B548): read off the track they were
            // the demo's END values, the same defect B244 fixed for `m_iState`.
            facts.AttachedTo, facts.AttachmentPoint, facts.OwnedBy, pose.WeaponState,
            facts.BoneMerged, facts.ItemDefinitionIndex, facts.ClassName,
            facts.OfDisguise,
            OfRecordersTeam: recorderTeam is { } mine && facts.TeamNumber == mine,
            Econ: facts.Econ,
            SerialNumber: serialNumber,
            NoIk: noIk,
            TfWearable: tfWearable,
            ItemTeam: facts.ItemTeam,
            WeaponAssociatedWith: facts.WeaponAssociatedWith,
            RepurposedForTaunt: facts.RepurposedForTaunt,
            BoneMergeFastCull: facts.BoneMergeFastCull,
            Collision: facts.Collision,
            Received: facts.Received,
            EffectsReceived: facts.EffectsReceived,
            TeamNumber: facts.TeamNumber,
            ExtraWearable: facts.ExtraWearable,
            ExtraWearableViewModel: facts.ExtraWearableViewModel,
            Vision: facts.Vision,
            AssociatedItem: facts.AssociatedItem,
            LightingOrigin: facts.LightingOrigin)
        {
            Follows = facts.Follows,
        };

    /// <summary>Whether one team is the other's enemy: RED against BLU, and nothing against anything else.</summary>
    /// <remarks>`GetEnemyTeam` (`tf_shareddefs.h:90`) and `IsEnemyPlayer`'s switch (`c_tf_player.cpp:5384`) both reduce to it.</remarks>
    private static bool IsEnemyTeam(int? ours, int? theirs) =>
        (ours, theirs) is (SceneTeams.Red, SceneTeams.Blu) or (SceneTeams.Blu, SceneTeams.Red);

    /// <summary>An entity's team, the first of the team properties it states (`m_iTeamNum`, or a brush entity's own).</summary>
    /// <param name="state">The entity.</param>
    /// <returns>The team, or null when it states none.</returns>
    internal static int? TeamOf(EntityState state) => First(state, TeamProperties);
}
