using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The game rules, teams, timers and objectives as one packet left them.</summary>
/// <param name="Tick">The demo tick this was recorded at.</param>
/// <param name="RecorderTeam">
/// The local player's team at this tick, or <c>null</c> when no player entity sits at the
/// recorder's slot, where the engine's own <c>pLocalPlayer &amp;&amp;</c> guards fall through. A
/// SourceTV recording has a local player, the SourceTV client on the spectator team
/// (<c>docs/findings/58</c>).
/// <para>
/// **Per frame rather than per demo, because a player can switch teams mid-recording.** Everything
/// that compares against the local player — <c>IsEnemyPlayer</c>, a spawn wall's own team — would
/// otherwise answer with whichever team happened to be resolved last.
/// </para>
/// </param>
/// <param name="RoundState">
/// <c>m_iRoundState</c> from the game rules at this tick, or <c>null</c> when the demo carries no
/// game rules entity. <c>GR_STATE_TEAM_WIN</c> is 5.
/// </param>
/// <param name="Rules">The game rules the client's HUD tests at this tick.</param>
/// <param name="ServerTick">
/// The last `net_Tick` — the server's `gpGlobals->tickcount`, the clock networked times such as `m_flFOVTime` are on — or
/// null before one arrived.
/// </param>
/// <param name="RoundTimers">Every `team_round_timer`, or null when there is none.</param>
/// <param name="Buildings">Every Engineer building, or null when there is none.</param>
/// <param name="Teams">Every `CTFTeam` (RED, BLU, and any others sent), or null when there is none.</param>
/// <param name="ScoreboardPlayers">
/// Every player slot the scoreboard's `UpdatePlayerList` would list, or null when there is no
/// resource entity. See <see cref="SceneScoreboardPlayer"/>.
/// </param>
/// <param name="IdEntities">Every dropped weapon and revive marker, or null when there is none.</param>
/// <param name="Objectives">The objective resource, or null when there is none.</param>
/// <param name="Flags">Every capture flag and capture zone, or null when there is none.</param>
/// <param name="Passtime">The Pass Time logic, ball and goals, or null when there is none.</param>
/// <param name="RobotDestruction">The robot destruction logic and robot groups, or null when there is none.</param>
public readonly record struct HostFrame(
    int Tick,
    int? RecorderTeam = null,
    int? RoundState = null,
    SceneGameRules Rules = default,
    int? ServerTick = null,
    IReadOnlyList<SceneRoundTimer>? RoundTimers = null,
    IReadOnlyList<SceneBuilding>? Buildings = null,
    IReadOnlyList<SceneTeam>? Teams = null,
    IReadOnlyList<SceneScoreboardPlayer>? ScoreboardPlayers = null,
    IReadOnlyList<SceneIdEntity>? IdEntities = null,
    SceneObjectives? Objectives = null,
    SceneFlags? Flags = null,
    ScenePasstime? Passtime = null,
    SceneRobotDestruction? RobotDestruction = null)
{
    /// <summary>The Mann vs. Machine wave; null in any other mode.</summary>
    public SceneWave? Wave { get; init; }
}

/// <summary>What the client's HUD asks of `TFGameRules()` and the logic entities at one tick.</summary>
/// <param name="MannVsMachine">`IsMannVsMachineMode()`: `m_bPlayingMannVsMachine` (tf_gamerules.h:606).</param>
/// <param name="HalloweenScenario">`m_halloweenScenario`, which `IsHalloweenScenario` compares (tf_gamerules.h:1549): 3 is
/// Lakeside, 4 Hightower, 5 Doomsday.</param>
/// <param name="PlayerDestruction">Whether a `CTFPlayerDestructionLogic` exists — the only logic whose `GetType()` is
/// `TYPE_PLAYER_DESTRUCTION`.</param>
public readonly record struct SceneGameRules(bool MannVsMachine, int HalloweenScenario, bool PlayerDestruction)
{
    /// <summary>`TF_GAMETYPE_CTF`.</summary>
    public const int GameTypeCtf = 1;

    /// <summary>`TF_GAMETYPE_ARENA` (tf_shareddefs.h:283).</summary>
    public const int GameTypeArena = 4;

    /// <summary>
    /// The rules with nothing sent: the constructor runs the property initializers, which `default` skips (B856).
    /// </summary>
    public static SceneGameRules Unsent { get; } = new(false, 0, false);

    /// <summary>`GetMannVsMachineAlarmStatus()`: `m_bMannVsMachineAlarmStatus`, the bomb close to the hatch (B1235).</summary>
    public bool MannVsMachineAlarm { get; init; }

    /// <summary>`IsInWaitingForPlayers()`: `m_bInWaitingForPlayers` (teamplayroundbased_gamerules.cpp:108).</summary>
    public bool WaitingForPlayers { get; init; }

    /// <summary>`IsWaitingForTeams()`: `m_bAwaitingReadyRestart` (:93), B1309.</summary>
    public bool AwaitingReadyRestart { get; init; }

    /// <summary>`GetRoundRestartTime()`: `m_flRestartRoundTime` (:94), when a match begins; below 0, the constructor's (:444), for not set (B1309).</summary>
    public float RestartRoundTime { get; init; } = -1f;

    /// <summary>`m_flCountdownTime` (:104), when a competitive round's doors open; below 0, the constructor's (:450), for not set (B1309).</summary>
    public float CountdownTime { get; init; } = -1f;

    /// <summary>`IsTeamReady( iTeam )`: `m_bTeamReady` (:99), B1309.</summary>
    public (bool Red, bool Blue) TeamReady { get; init; }

    /// <summary>`m_bPlayerReady` (:102), a bit for each player by his entity's number (B1309).</summary>
    public UInt128 PlayersReady { get; init; }

    /// <summary>`IsPlayerReady( iIndex )`.</summary>
    /// <param name="index">The player's entity.</param>
    /// <returns>Whether he has said so.</returns>
    public bool IsPlayerReady(int index) => index is >= 0 and < 128 && ((PlayersReady >> index) & 1) != 0;

    /// <summary>`PlayerReadyStatus_HaveMinPlayersToEnable()` on the client: `m_bHaveMinPlayersToEnableReady` (tf_gamerules.cpp:1454), B1309.</summary>
    public bool HaveMinPlayersToEnableReady { get; init; }

    /// <summary>`InOvertime()`: `m_bInOvertime` (:110).</summary>
    public bool Overtime { get; init; }

    /// <summary>`InSetup()`: `m_bInSetup` (:111).</summary>
    public bool Setup { get; init; }

    /// <summary>`SwitchedTeamsThisRound()`: `m_bSwitchedTeamsThisRound` (:112), B1309.</summary>
    public bool SwitchedTeams { get; init; }

    /// <summary>`m_pszTeamGoalStringRed` and `m_pszTeamGoalStringBlue` (tf_gamerules.cpp:1488-1489): what a map has each team do, B1309.</summary>
    public (string? Red, string? Blue) TeamGoals { get; init; }

    /// <summary>`GetTeamGoalString( iTeam )` (tf_gamerules.cpp:18395).</summary>
    /// <param name="team">The team.</param>
    /// <returns>It, or null for no team that plays.</returns>
    public string? GoalOf(int team) => team switch
    {
        SceneTeams.Red => TeamGoals.Red,
        SceneTeams.Blu => TeamGoals.Blue,
        _ => null,
    };

    /// <summary>`m_bStopWatch` (:120).</summary>
    public bool StopWatch { get; init; }

    /// <summary>`HaveStopWatchWinner()`: `m_bStopWatchWinner` (tf_gamerules.cpp:1544, B1309).</summary>
    public bool StopWatchWinner { get; init; }

    /// <summary>`g_pMonsterResource->GetBossHealthPercentage()`: `m_iBossHealthPercentageByte` of 255 (c_monster_resource.cpp:72), 0 for no boss (B1309).</summary>
    public float BossHealth { get; init; }

    /// <summary>`GetBossState()`: `m_iBossState`, 0 for one who can be hurt (B1309).</summary>
    public int BossState { get; init; }

    /// <summary>`GetStopWatchState()`: `m_nStopWatchState` (tf_gamerules.cpp:1417), 0 for no time set, 1 running, 2 for time that is up (B1309).</summary>
    public int StopWatchState { get; init; }

    /// <summary>`ObjectiveResource()->GetStopWatchTimer()`: `m_iStopWatchTimer` (team_objectiveresource.cpp:26), 0 for none (B1309).</summary>
    public int StopWatchTimer { get; init; }

    /// <summary>`m_nGameType` (tf_gamerules.cpp:1486); `IsInArenaMode()` is <see cref="GameTypeArena"/>.</summary>
    public int GameType { get; init; }

    /// <summary>`GetCapturePointTime()`: `m_flCapturePointEnableTime`, when arena's point unlocks.</summary>
    public float CapturePointEnableTime { get; init; }

    /// <summary>`HasMultipleTrains()`: `m_bMultipleTrains`.</summary>
    public bool MultipleTrains { get; init; }

    /// <summary>`GetHUDType()`: `m_nHudType`, `TF_HUDTYPE_UNDEFINED` (0) unsent.</summary>
    public int HudType { get; init; }

    /// <summary>`IsTrainingHUDVisible()`: `m_bIsTrainingHUDVisible`.</summary>
    public bool TrainingHudVisible { get; init; }

    /// <summary>`IsWaitingForTrainingContinue()`: `m_bIsWaitingForTrainingContinue`.</summary>
    public bool WaitingForTrainingContinue { get; init; }

    /// <summary>`IsPlayingRobotDestructionMode()`: `m_bPlayingRobotDestructionMode`.</summary>
    public bool PlayingRobotDestruction { get; init; }

    /// <summary>`ArePlayersInHell()`: `m_bHelltowerPlayersInHell`.</summary>
    public bool PlayersInHell { get; init; }

    /// <summary>`m_nForceUpgrades` (tf_gamerules.cpp:1480): 1 a map's logic turned upgrades off, 2 on, 0 the mode decides.</summary>
    public int ForceUpgrades { get; init; }

    /// <summary>
    /// `GameModeUsesUpgrades()` (tf_gamerules.cpp:2156), under which a bullet passes over the shooter's teammates;
    /// `IsBountyMode()` is always false (tf_gamerules.h:716).
    /// </summary>
    public bool UsesUpgrades => GameRulesState.Upgrades(ForceUpgrades, MannVsMachine);

    /// <summary>`IsTruceActive()`: `m_bTruceActive` (tf_gamerules.cpp:1539), under which `Impact` skips a flesh decal.</summary>
    public bool TruceActive { get; init; }

    /// <summary>`IsPlayingHybrid_CTF_CP()`: `m_bPlayingHybrid_CTF_CP`.</summary>
    public bool PlayingHybridCtfCp { get; init; }

    /// <summary>`IsPlayingSpecialDeliveryMode()`: `m_bPlayingSpecialDeliveryMode`, of `sd_doomsday`.</summary>
    public bool PlayingSpecialDelivery { get; init; }

    /// <summary>`GetCurrentMatchGroup()`: `m_nMatchGroupType` (tf_gamerules.cpp:1536), `k_eTFMatchGroup_Invalid` (-1) unsent.</summary>
    public int MatchGroup { get; init; } = -1;

    /// <summary>
    /// `IsCompetitiveMode()` (tf_gamerules.cpp:2214): the match group's description is competitive or casual — of the
    /// registered groups, ladder 6v6 (2), casual 12v12 (7) and the event placeholder (8; tf_match_description_*.cpp).
    /// </summary>
    public bool IsCompetitiveMode => MatchGroup is 2 or 7 or 8;

    /// <summary>`m_flNextRespawnWave[ RED ]`, `[ BLU ]` (teamplayroundbased_gamerules.cpp:97), server time.</summary>
    public (float Red, float Blue) NextRespawnWave { get; init; }

    /// <summary>`m_TeamRespawnWaveTimes[ RED ]`, `[ BLU ]` (:98): -1, the constructor's (:425), until the map sets one.</summary>
    public (float Red, float Blue) TeamRespawnWaveTimes { get; init; } = (-1f, -1f);

    /// <summary>
    /// `CTFRobotDestructionLogic`'s `m_flRedTeamRespawnScale`, `m_flBlueTeamRespawnScale` (tf_logic_robot_destruction.cpp:1440-1441),
    /// or null with no such logic.
    /// </summary>
    public (float Red, float Blue)? RobotDestructionRespawnScale { get; init; }

    /// <summary>`GetRoundsPlayed()`: `m_nRoundsPlayed` (teamplayroundbased_gamerules.cpp:116).</summary>
    public int RoundsPlayed { get; init; }

    /// <summary>`m_flMapResetTime` (teamplayroundbased_gamerules.cpp:95), server time the map clock started.</summary>
    public float MapResetTime { get; init; }

    /// <summary>`CTFMinigameLogic::GetMinigameLogic()->GetActiveMinigame()` (tf_logic_halloween_2014.h:190): the logic
    /// entity's `m_hActiveMinigame` (tf_logic_halloween_2014.cpp:726) names an entity.</summary>
    public bool ActiveMinigame { get; init; }

    /// <summary>`IsInKothMode()`: `m_bPlayingKoth` (:1507).</summary>
    public bool Koth { get; init; }

    /// <summary>`CTFPlayerResource::GetPartyLeaderRedTeamIndex()`: `m_iPartyLeaderRedTeamIndex` (c_tf_playerresource.cpp:45), 0 unsent.</summary>
    public int PartyLeaderRed { get; init; }

    /// <summary>`GetPartyLeaderBlueTeamIndex()`: `m_iPartyLeaderBlueTeamIndex` (:46).</summary>
    public int PartyLeaderBlue { get; init; }

    /// <summary>`GetEventTeamStatus()`: `m_iEventTeamStatus` (:47) — 1 invaders are pyros, 2 heavies.</summary>
    public int EventTeamStatus { get; init; }

    /// <summary>`HasPremadeParties()` (c_tf_playerresource.h:65): both leaders set.</summary>
    public bool HasPremadeParties => PartyLeaderRed > 0 && PartyLeaderBlue > 0;

    /// <summary>`MapHasMatchSummaryStage()`: `m_bMapHasMatchSummaryStage` (tf_gamerules.cpp:1473).</summary>
    public bool MapHasMatchSummaryStage { get; init; }

    /// <summary>`ShowMatchSummary()`: `m_bShowMatchSummary` (:1540).</summary>
    public bool ShowMatchSummary { get; init; }

    /// <summary>`IsInMedievalMode()`: `m_bPlayingMedieval` (tf_gamerules.cpp:1508).</summary>
    public bool Medieval { get; init; }

    /// <summary>`ObjectiveResource()->GetTimerToShowInHUD()`: `m_iTimerToShowInHUD` (team_objectiveresource.cpp:25), 0 for none.</summary>
    public int TimerToShowInHud { get; init; }

    /// <summary>`GetBlueKothRoundTimer()`: `m_hBlueKothTimer`'s entity index (tf_gamerules.cpp:1513), or null.</summary>
    public int? BlueKothTimer { get; init; }

    /// <summary>`GetRedKothRoundTimer()`: `m_hRedKothTimer`'s entity index (:1512), or null.</summary>
    public int? RedKothTimer { get; init; }

    /// <summary>`IsInTraining()`: `m_bIsInTraining` (tf_gamerules.h:678,1161; RecvPropBool tf_gamerules.cpp:1427).</summary>
    public bool InTraining { get; init; }

    /// <summary>
    /// `GetWinningTeam()`: `m_iWinningTeam` (teamplayroundbased_gamerules.h:1747,1754; RecvPropInt
    /// teamplayroundbased_gamerules.cpp:89) — null before any round has been won.
    /// </summary>
    public int? WinningTeam { get; init; }

    /// <summary>
    /// `IsMatchTypeCompetitive()` (tf_gamerules.cpp:2237): competitive ONLY, unlike <see cref="IsCompetitiveMode"/> — of
    /// the registered groups, only ladder 6v6 (2) and the event placeholder (8) set `MATCH_TYPE_COMPETITIVE`
    /// (`tf_match_description_comp.cpp`'s `CLadderMatchGroupDescription`, which the placeholder also derives from); casual
    /// 12v12 (7) sets `MATCH_TYPE_CASUAL` (`tf_match_description_casual.cpp:54`).
    /// </summary>
    public bool IsMatchTypeCompetitive => MatchTypeCompetitive(MatchGroup);

    /// <summary><see cref="IsMatchTypeCompetitive"/> of a raw `m_nMatchGroupType`, for a reader holding no rules (B112).</summary>
    /// <param name="matchGroup">`m_nMatchGroupType`, -1 when unsent.</param>
    /// <returns>Whether the match group's description is `MATCH_TYPE_COMPETITIVE`.</returns>
    /// <remarks>
    /// **The one copy of the rule.** The gesture context asks it at the moment an event arrives, from the live game
    /// rules entity, before any <see cref="SceneGameRules"/> for that tick exists.
    /// </remarks>
    public static bool MatchTypeCompetitive(int matchGroup) => matchGroup is 2 or 8;

    /// <summary>`IsHolidayMap( n )`: `m_nMapHolidayType` (tf_gamerules.h:595), 0 (`kHoliday_None`) when unsent.</summary>
    public int MapHolidayType { get; init; }

    /// <summary>
    /// `GetRopesHolidayLightsAllowed()`: `m_bRopesHolidayLightsAllowed` (tf_gamerules.h:1050, RecvPropBool
    /// tf_gamerules.cpp:1483) — the constructor's true (:1644) when unsent.
    /// </summary>
    public bool RopesHolidayLightsAllowed { get; init; } = true;

    /// <summary>`IsPowerupMode()`: `m_bPowerupMode` (RecvPropBool tf_gamerules.cpp:1467), the Mannpower grapple's mode.</summary>
    public bool PowerupMode { get; init; }

    /// <summary>Whether a game rules entity exists — `TFGameRules()` is not null.</summary>
    public bool Present { get; init; }
}
