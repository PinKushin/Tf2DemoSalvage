using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One control point in `C_BaseTeamObjectiveResource` (c_team_objectiveresource.h), as `CControlPointIcon` reads it.</summary>
/// <param name="Visible">`m_bCPIsVisible`.</param>
/// <param name="Owner">`m_iOwner`.</param>
/// <param name="CappingTeam">`m_iCappingTeam`.</param>
/// <param name="Group">`m_iCPGroup`.</param>
/// <param name="Locked">`m_bCPLocked`.</param>
/// <param name="Blocked">`m_bBlocked`.</param>
/// <param name="LazyCapPercent">`m_flLazyCapPerc`.</param>
/// <param name="UnlockTime">`m_flUnlockTimes`.</param>
/// <param name="Icons">`m_iTeamIcons` by team, 0 through 3.</param>
/// <param name="Overlays">`m_iTeamOverlays` by team.</param>
/// <param name="TeamMembers">`m_iNumTeamMembers` by team.</param>
/// <param name="CanCap">`m_bTeamCanCap` by team.</param>
/// <param name="CapTime">`m_flTeamCapTime` by team.</param>
/// <param name="InMiniRound">`m_bInMiniRound`.</param>
/// <param name="PreviousRed">`m_iPreviousPoints` for red, three slots packed by <see cref="SceneObjectives.PackPrevious"/>.</param>
/// <param name="PreviousBlue">`m_iPreviousPoints` for blue, the same.</param>
public readonly record struct SceneControlPoint(
    bool Visible,
    int Owner,
    int CappingTeam,
    int Group,
    bool Locked,
    bool Blocked,
    float LazyCapPercent,
    float UnlockTime,
    TeamQuad<int> Icons,
    TeamQuad<int> Overlays,
    TeamQuad<int> TeamMembers,
    TeamQuad<bool> CanCap,
    TeamQuad<float> CapTime,
    bool InMiniRound = false,
    int PreviousRed = 0,
    int PreviousBlue = 0)
{
    /// <summary>`m_iPrevCappers`, `m_flStartCapAnimStart`, `m_flPulseTime` and `m_bAccelerateOverCapture` of the point's icon.</summary>
    public CapPulse Pulse { get; init; }

    /// <summary>`m_flCPTimerTimes`: when a `CCPTimerLogic` countdown on the point ends, or -1 with none.</summary>
    public float TimerTime { get; init; } = -1f;

    /// <summary>`m_iTeamInZone`: the one team standing on the point.</summary>
    public int TeamInZone { get; init; }

    /// <summary>`m_bCPCapRateScalesWithPlayers`.</summary>
    public bool ScalesWithPlayers { get; init; } = true;

    /// <summary>`m_iWarnOnCap`: 0 warns as a capture begins, 1 while the last point is taken, 2 never (shareddefs.h:900-902).</summary>
    public int WarnLevel { get; init; }

    /// <summary>`m_iszWarnSound`, which the last point's warning plays.</summary>
    public string? WarnSound { get; init; }

    /// <summary>`m_flCapTimeLeft`: what is left of a capture in seconds, which the client counts down itself between the server's updates (B1336).</summary>
    public float CapTimeLeft { get; init; }

    /// <summary>`m_flCapLastThinkTime`.</summary>
    public float CapLastThink { get; init; }

    /// <summary>`m_bWarnedOnFinalCap`.</summary>
    public bool WarnedOnFinalCap { get; init; }

    /// <summary>`m_flLastCapWarningTime`.</summary>
    public float LastCapWarning { get; init; }

    /// <summary>`GetCPCapPercentage` (c_team_objectiveresource.cpp:263).</summary>
    public float CapPercent
    {
        get
        {
            float length = CapTime[CappingTeam];

            if (length <= 0f)
            {
                return 0f;
            }

            float elapsed = length - CapTimeLeft;

            return elapsed > length ? 1f : elapsed / length;
        }
    }
}

/// <summary>The pulse `CControlPointIcon` starts, kept with the point so a seek lands on what playing accumulated.</summary>
/// <param name="PreviousCappers">`m_iPrevCappers`.</param>
/// <param name="Start">`m_flStartCapAnimStart`; 0 when not pulsing.</param>
/// <param name="Length">`m_flPulseTime`; 0 runs until stopped.</param>
/// <param name="Accelerate">`m_bAccelerateOverCapture`.</param>
public readonly record struct CapPulse(int PreviousCappers, float Start, float Length, bool Accelerate)
{
    /// <summary>
    /// `StartPulsing`'s `STARTCAPANIM_ICON_SWITCH` delay (hud_controlpointicons.cpp:369-376): the local player was on a game
    /// team other than the cappers' when the capture started. Fixed then, as `m_flStartCapAnimStart` is.
    /// </summary>
    public bool IconSwitch { get; init; }

    /// <summary>`FINISHCAPANIM_SWOOP_LENGTH` (hud_controlpointicons.h:37).</summary>
    public const float FinishDelay = 0.2f;

    /// <summary>The length of a successful capture's pulse (hud_controlpointicons.cpp:336).</summary>
    public const float FinishLength = 0.5f;

    /// <summary>`UpdateCapImage` when the capping team changes (:355, :393), then `UpdateImage`'s successful capture (:327).</summary>
    /// <param name="capping">The capping team now.</param>
    /// <param name="owner">The owner now.</param>
    /// <param name="cappingChanged">Whether `SetCappingTeam` ran.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <param name="localTeam">`C_BasePlayer::GetLocalPlayer()->GetTeamNumber()`: the recorder's, spectator on SourceTV; null with none, when `UpdateCapImage` returns first (:347).</param>
    /// <returns>The pulse after this update.</returns>
    public CapPulse Next(int capping, int owner, bool cappingChanged, float now, int? localTeam)
    {
        CapPulse next = this;

        if (cappingChanged && localTeam is { } team)
        {
            const int lastSharedTeam = 1;

            next = capping != 0 && capping != owner
                ? new CapPulse(capping, now, 0f, true) { IconSwitch = team != capping && team > lastSharedTeam }
                : next with { Start = 0f };
        }

        return next.PreviousCappers != 0 && owner == next.PreviousCappers
            ? new CapPulse(0, now + FinishDelay, FinishLength, false)
            : next;
    }
}

/// <summary>A value per team, `TEAM_ARRAY`'s team axis: unassigned, spectator, red, blue.</summary>
/// <typeparam name="T">The value.</typeparam>
/// <param name="Unassigned">Team 0.</param>
/// <param name="Spectator">Team 1.</param>
/// <param name="Red">Team 2.</param>
/// <param name="Blue">Team 3.</param>
public readonly record struct TeamQuad<T>(T Unassigned, T Spectator, T Red, T Blue)
    where T : struct
{
    /// <summary>The value for a team.</summary>
    /// <param name="team">The team number.</param>
    /// <returns>The value, or the default past team 3.</returns>
    public T this[int team] => team switch
    {
        0 => Unassigned,
        1 => Spectator,
        2 => Red,
        3 => Blue,
        _ => default,
    };
}

/// <summary>What the control-point HUD reads of the objective resource at one tick.</summary>
/// <param name="Points">`m_iNumControlPoints` points.</param>
/// <param name="CapLayout">`m_pszCapLayoutInHUD`.</param>
/// <param name="IconNames">`GetMaterialNameFromIndex` for each icon or overlay a point names, from the `Materials` string table.</param>
/// <param name="PlayingMiniRounds">`m_bPlayingMiniRounds`.</param>
/// <param name="BaseRed">`m_iBaseControlPoints` for red.</param>
/// <param name="BaseBlue">`m_iBaseControlPoints` for blue.</param>
public sealed record SceneObjectives(
    IReadOnlyList<SceneControlPoint> Points,
    string CapLayout,
    IReadOnlyDictionary<int, string> IconNames,
    bool PlayingMiniRounds = false,
    int BaseRed = -1,
    int BaseBlue = -1)
{
    /// <summary>`TEAM_ARRAY`'s stride: `MAX_CONTROL_POINTS`.</summary>
    public const int MaxControlPoints = 8;

    /// <summary>`MAX_PREVIOUS_POINTS`.</summary>
    public const int MaxPreviousPoints = 3;

    /// <summary>The string table `g_pStringTableMaterials` finds (cdll_client_int.cpp).</summary>
    public const string MaterialsTable = "Materials";

    /// <summary>`GR_STATE_STALEMATE` (teamplayroundbased_gamerules.h:69).</summary>
    public const int RoundStateStalemate = 7;

    private const string Table = "DT_BaseTeamObjectiveResource.";
    private const int TeamRed = 2;

    // `CP_WARN_NORMAL` and `CP_WARN_FINALCAP` (shareddefs.h:900-901).
    private const int WarnNormal = 0;
    private const int WarnFinalCap = 1;

    private static readonly Dictionary<int, string> NoNames = [];

    // `RESOURCE_THINK_TIME` (c_team_objectiveresource.cpp:16), and `mp_capdeteriorate_time`, which is for Valve's own builds
    // (`FCVAR_DEVELOPMENTONLY`, teamplayroundbased_gamerules.cpp:201), so no server sets it either.
    private const float ThinkTime = 0.1f;
    private const float DeteriorateTime = 90f;

    /// <summary>`m_flCustomPositionX`: the icons' left as a share of the screen, or -1 for centred.</summary>
    public float CustomPositionX { get; init; } = -1f;

    /// <summary>`m_flCustomPositionY`: the icons' top as a share of the screen, or -1 for the bottom.</summary>
    public float CustomPositionY { get; init; } = -1f;

    /// <summary>The payload track, read with the points.</summary>
    public SceneTrack? Track { get; init; }

    /// <summary>How many names the `Materials` table held when <see cref="IconNames"/> was read.</summary>
    public int MaterialCount { get; init; }

    /// <summary>
    /// `m_iUpdateCapHudParity`: the server bumps it whenever a point's HUD changes, and the client fires
    /// `controlpoint_updateimages` for every point when it differs from the last (c_team_objectiveresource.cpp:207-210).
    /// </summary>
    public int UpdateCapHudParity { get; init; }

    /// <summary>`SetNextClientThink`'s time while a capture has time left. The engine thinks on without one, to no effect, so here it stops until there is one.</summary>
    public float? NextThink { get; init; }

    /// <summary>
    /// The sound of every warning of a capture the client has given the local player, in order: heard as they are added (B1337). A copy at each one,
    /// of which a match has a few hundred at most.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>`CTFGameRules::TeamMayCapturePoint` (tf_gamerules.cpp:16769). `tf_caplinear` is on, its default.</summary>
    /// <param name="rules">The game rules.</param>
    /// <param name="roundState">`State_Get()`.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <param name="team">The team.</param>
    /// <param name="index">The point.</param>
    /// <returns>Whether the team may capture it.</returns>
    public bool TeamMayCapturePoint(SceneGameRules rules, int? roundState, float now, int team, int index)
    {
        SceneControlPoint point = Points[index];
        int previous = team == TeamRed ? point.PreviousRed : point.PreviousBlue;
        int needed = UnpackPrevious(previous, 0);

        // "Points set to require themselves are always cappable."
        if (needed == index)
        {
            return true;
        }

        if ((rules.Koth && rules.WaitingForPlayers) || point.Locked)
        {
            return false;
        }

        if (needed == -1)
        {
            // The client allows it five seconds early (:16796).
            if (rules.GameType == SceneGameRules.GameTypeArena)
            {
                return rules.CapturePointEnableTime - 5f <= now && roundState == RoundStateStalemate;
            }

            // "No custom previous point, team must own all previous points."
            return PlayingMiniRounds || Math.Abs(FarthestOwned(team) - index) <= 1;
        }

        for (int slot = 0; slot < MaxPreviousPoints; slot++)
        {
            int required = UnpackPrevious(previous, slot);

            if (required >= 0 && required < Points.Count && Points[required].Owner != team)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>`GetFarthestOwnedControlPoint( iTeam, false )` (tf_gamerules.cpp).</summary>
    private int FarthestOwned(int team)
    {
        int ownedEnd = team == TeamRed ? BaseRed : BaseBlue;

        if (ownedEnd < 0 || ownedEnd >= Points.Count)
        {
            return -1;
        }

        int walk = ownedEnd != 0 ? -1 : 1;
        int enemyEnd = ownedEnd != 0 ? 0 : Points.Count - 1;
        int farthest = ownedEnd;

        for (int point = ownedEnd; point != enemyEnd; point += walk)
        {
            if (Points[point].Owner != team)
            {
                break;
            }

            farthest = point;
        }

        return farthest;
    }

    /// <inheritdoc/>
    public bool Equals(SceneObjectives? other) =>
        other is not null
        && UpdateCapHudParity == other.UpdateCapHudParity
        && NextThink.Equals(other.NextThink)
        && Warnings.Count == other.Warnings.Count
        && PlayingMiniRounds == other.PlayingMiniRounds
        && BaseRed == other.BaseRed
        && BaseBlue == other.BaseBlue
        && Equals(Track, other.Track)
        && SameBits(CustomPositionX, other.CustomPositionX)
        && SameBits(CustomPositionY, other.CustomPositionY)
        && string.Equals(CapLayout, other.CapLayout, StringComparison.Ordinal)
        && Points.SequenceEqual(other.Points)
        && IconNames.Count == other.IconNames.Count
        && IconNames.All(name => other.IconNames.TryGetValue(name.Key, out string? same) && string.Equals(name.Value, same, StringComparison.Ordinal));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(CapLayout, Points.Count, PlayingMiniRounds);

    /// <summary>Packs one team's three previous points, each -1 or a point index, into an int.</summary>
    /// <param name="first">Slot 0.</param>
    /// <param name="second">Slot 1.</param>
    /// <param name="third">Slot 2.</param>
    /// <returns>The packed value.</returns>
    public static int PackPrevious(int first, int second, int third) =>
        (first & 0xFF) | ((second & 0xFF) << 8) | ((third & 0xFF) << 16);

    /// <summary>`GetPreviousPointForPoint`'s answer for one slot of a packed value.</summary>
    /// <param name="packed">The packed value.</param>
    /// <param name="slot">The slot, 0 through 2.</param>
    /// <returns>The point index, or -1.</returns>
    public static int UnpackPrevious(int packed, int slot) => (sbyte)((packed >> (slot * 8)) & 0xFF);

    /// <summary>Reads the entity, reusing the last answer when nothing changed, as most frames change nothing and a frame lives as long as the demo.</summary>
    /// <param name="resource">The objective resource, or null.</param>
    /// <param name="last">The previous frame's answer, or null.</param>
    /// <param name="materials">The `Materials` string table.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <param name="localTeam">The local player's team, which a pulse starting now fixes its delay by; null with no local player.</param>
    /// <param name="rules">The game rules, by which a capture nobody stands on goes back.</param>
    /// <param name="roundState">`State_Get()`.</param>
    /// <returns>The objectives, or null with no resource.</returns>
    internal static SceneObjectives? Read(
        EntityState? resource, SceneObjectives? last, NameTable materials, float now, int? localTeam, SceneGameRules rules = default, int? roundState = null)
    {
        if (resource is null)
        {
            return null;
        }

        int count = Math.Clamp(resource.Integer(Table + "m_iNumControlPoints") ?? 0, 0, MaxControlPoints);
        SceneControlPoint[] points = new SceneControlPoint[count];
        IReadOnlyList<string> warnings = last?.Warnings ?? [];
        float? nextThink = last?.NextThink;

        for (int index = 0; index < count; index++)
        {
            SceneControlPoint read = new(
                resource.Integer(ArrayKey.Visible[index]) is > 0,
                resource.Integer(ArrayKey.Owner[index]) ?? 0,
                resource.Integer(ArrayKey.CappingTeam[index]) ?? 0,
                resource.Integer(ArrayKey.Group[index]) ?? 0,
                resource.Integer(ArrayKey.Locked[index]) is > 0,
                resource.Integer(ArrayKey.Blocked[index]) is > 0,
                resource.Number(ArrayKey.LazyCapPercent[index]) ?? 0f,
                resource.Number(ArrayKey.UnlockTimes[index]) ?? 0f,
                Ints(resource, ArrayKey.TeamIcons, index),
                Ints(resource, ArrayKey.TeamOverlays, index),
                Ints(resource, ArrayKey.NumTeamMembers, index),
                new TeamQuad<bool>(
                    resource.Integer(ArrayKey.TeamCanCap[index]) is > 0,
                    resource.Integer(ArrayKey.TeamCanCap[index + MaxControlPoints]) is > 0,
                    resource.Integer(ArrayKey.TeamCanCap[index + (2 * MaxControlPoints)]) is > 0,
                    resource.Integer(ArrayKey.TeamCanCap[index + (3 * MaxControlPoints)]) is > 0),
                new TeamQuad<float>(
                    resource.Number(ArrayKey.TeamCapTime[index]) ?? 0f,
                    resource.Number(ArrayKey.TeamCapTime[index + MaxControlPoints]) ?? 0f,
                    resource.Number(ArrayKey.TeamCapTime[index + (2 * MaxControlPoints)]) ?? 0f,
                    resource.Number(ArrayKey.TeamCapTime[index + (3 * MaxControlPoints)]) ?? 0f),
                resource.Integer(ArrayKey.InMiniRound[index]) is > 0,
                Previous(resource, index, 2),
                Previous(resource, index, 3));

            SceneControlPoint? before = last is not null && index < last.Points.Count ? last.Points[index] : null;
            CapPulse pulse = before?.Pulse ?? default;

            read = read with
            {
                TimerTime = resource.Number(ArrayKey.TimerTimes[index]) ?? -1f,
                Pulse = pulse.Next(read.CappingTeam, read.Owner, read.CappingTeam != (before?.CappingTeam ?? 0), now, localTeam),
                TeamInZone = resource.Integer(ArrayKey.TeamInZone[index]) ?? 0,
                ScalesWithPlayers = resource.Integer(ArrayKey.ScalesWithPlayers[index]) is not 0,
                WarnLevel = resource.Integer(ArrayKey.WarnOnCap[index]) ?? 0,
                WarnSound = resource.TextElement(Table + "m_iszWarnSound", index),
            };

            if (read.CappingTeam != (before?.CappingTeam ?? 0))
            {
                nextThink = now + ThinkTime;

                if (before is { } was && WarnsOfStart(was, read, localTeam))
                {
                    warnings = [.. warnings, was.Owner != 0 ? "Announcer.ControlPointContested" : "Announcer.ControlPointContested_Neutral"];
                }
            }

            points[index] = Received(read, before, now);
        }

        string layout = resource.Text(Table + "m_pszCapLayoutInHUD") ?? string.Empty;
        bool miniRounds = resource.Integer(Table + "m_bPlayingMiniRounds") is > 0;

        int baseRed = resource.Integer(ArrayKey.BaseControlPoints[2]) ?? -1;
        int baseBlue = resource.Integer(ArrayKey.BaseControlPoints[3]) ?? -1;
        SceneTrack track = new(
            [.. Enumerable.Range(0, MaxControlPoints).Select(index => resource.Number(ArrayKey.PathDistance[index]) ?? 0f)],
            [.. Enumerable.Range(0, SceneTrack.MaxTeams).Select(team => resource.Integer(ArrayKey.NumNodeHillData[team]) ?? 0)],
            [.. Enumerable.Range(0, SceneTrack.MaxTeams * SceneTrack.MaxHills * 2).Select(index => resource.Number(ArrayKey.NodeHillData[index]) ?? 0f)],
            [.. Enumerable.Range(0, SceneTrack.MaxTeams).Select(team => resource.Integer(ArrayKey.TrackAlarm[team]) is > 0)],
            [.. Enumerable.Range(0, SceneTrack.MaxTeams * SceneTrack.MaxHills).Select(index => resource.Integer(ArrayKey.HillIsDownhill[index]) is > 0)]);

        if (last?.Track is { } lastTrack && lastTrack.Equals(track))
        {
            track = lastTrack;
        }

        float customX = resource.Number(Table + "m_flCustomPositionX") ?? -1f;
        float customY = resource.Number(Table + "m_flCustomPositionY") ?? -1f;
        int parity = resource.Integer(Table + "m_iUpdateCapHudParity") ?? 0;

        if (now >= nextThink)
        {
            // The rules ask of the points as this think finds them; it changes no owner.
            SceneObjectives asked = new(points, layout, NoNames, miniRounds, baseRed, baseBlue);

            for (int index = 0; index < count; index++)
            {
                points[index] = asked.Think(index, now, localTeam, rules, roundState, ref warnings);
            }

            nextThink = now + ThinkTime;
        }

        // The engine thinks on for good (:463); a share the server sends to a capture that was wiped has to be counted too.
        nextThink = Array.TrueForAll(points, static point => point.CapTimeLeft == 0f) ? null : nextThink ?? (now + ThinkTime);

        // The table's size too: a name that arrives after its point would otherwise never be read.
        if (last is not null
            && last.NextThink.Equals(nextThink)
            && last.Warnings.Count == warnings.Count
            && last.UpdateCapHudParity == parity
            && last.PlayingMiniRounds == miniRounds
            && last.BaseRed == baseRed
            && last.BaseBlue == baseBlue
            && last.MaterialCount == materials.Count
            && ReferenceEquals(last.Track, track)
            && SameBits(last.CustomPositionX, customX)
            && SameBits(last.CustomPositionY, customY)
            && string.Equals(last.CapLayout, layout, StringComparison.Ordinal)
            && last.Points.SequenceEqual(points))
        {
            return last;
        }

        Dictionary<int, string> names = [];

        foreach (SceneControlPoint point in points)
        {
            for (int team = 0; team < 4; team++)
            {
                AddName(names, materials, point.Icons[team]);
                AddName(names, materials, point.Overlays[team]);
            }
        }

        return new SceneObjectives(points, layout, names, miniRounds, baseRed, baseBlue) { MaterialCount = materials.Count, CustomPositionX = customX, CustomPositionY = customY, Track = track, UpdateCapHudParity = parity, NextThink = nextThink, Warnings = warnings };
    }

    /// <summary>
    /// `C_TFObjectiveResource::SetCappingTeam`'s warning (c_tf_objective_resource.cpp:136-158): a capture begins on a point with none of
    /// it done, by a team other than the local player's.
    /// </summary>
    private static bool WarnsOfStart(SceneControlPoint was, SceneControlPoint read, int? localTeam) =>
        read.WarnLevel == WarnNormal && was.CapPercent == 0f && read.CappingTeam != 0 && localTeam is { } team && team != read.CappingTeam;

    /// <summary>
    /// A point's countdown as an update leaves it: `SetCappingTeam` (c_team_objectiveresource.cpp:324-341), `SetOwningTeam` (:306-314), which the
    /// receive proxies run, then `OnDataChanged` (:214-217), which takes the server's own share where it sent a new one.
    /// </summary>
    private static SceneControlPoint Received(SceneControlPoint read, SceneControlPoint? before, float now)
    {
        SceneControlPoint was = before ?? default;
        SceneControlPoint next = read with
        {
            CapTimeLeft = was.CapTimeLeft, CapLastThink = was.CapLastThink, WarnedOnFinalCap = was.WarnedOnFinalCap, LastCapWarning = was.LastCapWarning,
        };

        if (read.CappingTeam != was.CappingTeam)
        {
            next = next with
            {
                CapTimeLeft = read.CappingTeam != was.Owner && read.CappingTeam > 1 ? read.CapTime[read.CappingTeam] : 0f,
                WarnedOnFinalCap = false,
                CapLastThink = now,
            };
        }

        // The capping team comes before the owner in the server's table (team_objectiveresource.cpp:60, :63), so the owner's proxy finds the new one.
        if (read.Owner != was.Owner && read.Owner == read.CappingTeam)
        {
            next = next with { CapTimeLeft = 0f, CapLastThink = 0f };
        }

        return SameBits(read.LazyCapPercent, was.LazyCapPercent) ? next : next with { CapTimeLeft = read.LazyCapPercent * read.CapTime[read.CappingTeam] };
    }

    /// <summary>`ClientThink` (c_team_objectiveresource.cpp:373-464) for one point. `mp_capstyle` is 1, its default, which no server can set (:198).</summary>
    private SceneControlPoint Think(int index, float now, int? localTeam, SceneGameRules rules, int? roundState, ref IReadOnlyList<string> warnings)
    {
        SceneControlPoint point = Points[index];

        if (point.CapTimeLeft == 0f)
        {
            return point;
        }

        if (point.Blocked)
        {
            return point with { CapLastThink = now };
        }

        float passed = now - point.CapLastThink;
        int players = point.TeamMembers[point.TeamInZone];
        float reduction = passed;

        // "Diminishing returns for successive players."
        for (int player = 1; point.ScalesWithPlayers && player < players; player++)
        {
            reduction += passed / (player + 1);
        }

        if (players > 0 && point.TeamInZone == point.CappingTeam)
        {
            point = point with { CapTimeLeft = point.CapTimeLeft - reduction, CapLastThink = now };

            if (!point.WarnedOnFinalCap && point.CappingTeam != 0 && localTeam is { } team && team != point.CappingTeam
                && point.WarnLevel == WarnFinalCap && now > point.LastCapWarning + 5f)
            {
                // A map that names none has `EmitSound( "" )`, which is silence.
                warnings = string.IsNullOrEmpty(point.WarnSound) ? warnings : [.. warnings, point.WarnSound];
                point = point with { WarnedOnFinalCap = true, LastCapWarning = now };
            }

            return point;
        }

        if (players > 0 && point.Owner == 0 && point.TeamInZone != 0)
        {
            return point with { CapTimeLeft = point.CapTimeLeft + reduction, CapLastThink = now };
        }

        // "Caps deteriorate over time", and "If we're not cappable at all right now, wipe all progress".
        float left = 0f;

        if (TeamMayCapturePoint(rules, roundState, now, point.CappingTeam, index))
        {
            float length = point.CapTime[point.CappingTeam];

            left = point.CapTimeLeft + (length / (point.ScalesWithPlayers ? DeteriorateTime : length) * passed * (rules.Overtime ? 6f : 1f));
        }

        return point with { CapTimeLeft = left, WarnedOnFinalCap = false, CapLastThink = now };
    }

    // A decoded value is the same value only when its bits are: the comparison is of what arrived, not of nearness.
    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static void AddName(Dictionary<int, string> names, NameTable materials, int icon)
    {
        if (icon != 0 && materials.Name(icon) is { } name)
        {
            names[icon] = name;
        }
    }

    // `GetPreviousPointForPoint`: `iPrevIndex + (index * MAX_PREVIOUS_POINTS) + (team * MAX_CONTROL_POINTS * MAX_PREVIOUS_POINTS)`.
    private static int Previous(EntityState resource, int index, int team)
    {
        int start = (index * MaxPreviousPoints) + (team * MaxControlPoints * MaxPreviousPoints);

        return PackPrevious(
            resource.Integer(ArrayKey.PreviousPoints[start]) ?? -1,
            resource.Integer(ArrayKey.PreviousPoints[start + 1]) ?? -1,
            resource.Integer(ArrayKey.PreviousPoints[start + 2]) ?? -1);
    }

    private static TeamQuad<int> Ints(EntityState resource, ElementKeys keys, int index) => new(
        resource.Integer(keys[index]) ?? 0,
        resource.Integer(keys[index + MaxControlPoints]) ?? 0,
        resource.Integer(keys[index + (2 * MaxControlPoints)]) ?? 0,
        resource.Integer(keys[index + (3 * MaxControlPoints)]) ?? 0);

    /// <summary>
    /// The objective resource's `SendPropArray3`s, which arrive flat as `m_iOwner.000` upward with no table name, each
    /// sized to the furthest index read above (B613, <see cref="ElementKeys"/>): this runs every frame, and formatting
    /// each key afresh was about a gigabyte of the f12 decode.
    /// </summary>
    private static class ArrayKey
    {
        // A point's own entry.
        private const int Points = MaxControlPoints;

        // `TEAM_ARRAY( index, team )`: one per point per team, four teams.
        private const int PerTeam = MaxControlPoints * 4;

        public static readonly ElementKeys Visible = new("m_bCPIsVisible", Points);
        public static readonly ElementKeys Owner = new("m_iOwner", Points);
        public static readonly ElementKeys CappingTeam = new("m_iCappingTeam", Points);
        public static readonly ElementKeys Group = new("m_iCPGroup", Points);
        public static readonly ElementKeys Locked = new("m_bCPLocked", Points);
        public static readonly ElementKeys Blocked = new("m_bBlocked", Points);
        public static readonly ElementKeys LazyCapPercent = new("m_flLazyCapPerc", Points);
        public static readonly ElementKeys TeamInZone = new("m_iTeamInZone", Points);
        public static readonly ElementKeys ScalesWithPlayers = new("m_bCPCapRateScalesWithPlayers", Points);
        public static readonly ElementKeys WarnOnCap = new("m_iWarnOnCap", Points);
        public static readonly ElementKeys UnlockTimes = new("m_flUnlockTimes", Points);
        public static readonly ElementKeys InMiniRound = new("m_bInMiniRound", Points);
        public static readonly ElementKeys TimerTimes = new("m_flCPTimerTimes", Points);
        public static readonly ElementKeys PathDistance = new("m_flPathDistance", Points);
        public static readonly ElementKeys TeamIcons = new("m_iTeamIcons", PerTeam);
        public static readonly ElementKeys TeamOverlays = new("m_iTeamOverlays", PerTeam);
        public static readonly ElementKeys NumTeamMembers = new("m_iNumTeamMembers", PerTeam);
        public static readonly ElementKeys TeamCanCap = new("m_bTeamCanCap", PerTeam);
        public static readonly ElementKeys TeamCapTime = new("m_flTeamCapTime", PerTeam);

        // Read for teams 2 and 3, the last at 7·3 + 3·8·3 + 2 = 95.
        public static readonly ElementKeys PreviousPoints = new("m_iPreviousPoints", MaxPreviousPoints * PerTeam);

        // Read for teams 2 and 3.
        public static readonly ElementKeys BaseControlPoints = new("m_iBaseControlPoints", 4);
        public static readonly ElementKeys NumNodeHillData = new("m_nNumNodeHillData", SceneTrack.MaxTeams);
        public static readonly ElementKeys NodeHillData = new("m_flNodeHillData", SceneTrack.MaxTeams * SceneTrack.MaxHills * 2);
        public static readonly ElementKeys TrackAlarm = new("m_bTrackAlarm", SceneTrack.MaxTeams);
        public static readonly ElementKeys HillIsDownhill = new("m_bHillIsDownhill", SceneTrack.MaxTeams * SceneTrack.MaxHills);
    }
}
