using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One `CTeamTrainWatcher`'s networked state (`DT_TeamTrainWatcher`, c_team_train_watcher.cpp).</summary>
/// <param name="Team">`GetTeamNumber()`.</param>
/// <param name="Progress">`m_flTotalProgress`.</param>
/// <param name="Speed">`m_iTrainSpeedLevel`.</param>
/// <param name="RecedeTime">`m_flRecedeTime`.</param>
/// <param name="Cappers">`m_nNumCappers`.</param>
public readonly record struct SceneTrainWatcher(int Team, float Progress, int Speed, float RecedeTime, int Cappers)
{
    /// <summary>`C_TeamTrainWatcher()`'s constructor values (c_team_train_watcher.cpp): "force updates when we get our baseline".</summary>
    public static SceneTrainWatcher Created(int team) => new(team, -1f, -2, -1f, 0);

    /// <summary>
    /// `OnDataChanged`'s client-side events applied to a HUD's state: `escort_speed` when the speed or cappers change,
    /// `escort_progress` when the progress does, `escort_recede` when the recede time does.
    /// </summary>
    /// <param name="old">The watcher before the update.</param>
    /// <param name="escort">The HUD's state before.</param>
    /// <param name="now">`gpGlobals->curtime`.</param>
    /// <returns>The HUD's state after.</returns>
    public SceneEscort Apply(SceneTrainWatcher old, SceneEscort escort, float now)
    {
        if (old.Speed != Speed || old.Cappers != Cappers)
        {
            // "iSpeedLevel > 0 && m_iSpeedLevel == 0": the swoop's start (tf_hud_escort.cpp:915).
            escort = escort with
            {
                SwoopStart = Speed > 0 && escort.Speed == 0 ? now : escort.SwoopStart,
                Speed = Speed,
                Players = Cappers,
            };
        }

        if (!EqualityComparer<float>.Default.Equals(old.Progress, Progress))
        {
            escort = escort with { Progress = Progress };
        }

        if (!EqualityComparer<float>.Default.Equals(old.RecedeTime, RecedeTime))
        {
            escort = escort with { RecedeTime = RecedeTime };
        }

        return escort;
    }
}

/// <summary>
/// `CTFHudEscort`'s two panels as the train watchers' client-side events leave them: each `CTeamTrainWatcher` against its
/// own last state, as `OnDataChanged` compares (c_team_train_watcher.cpp), its events applied to the panels they reach: a
/// team's, or both for team 0 (tf_hud_escort.cpp:879-881). A watcher no longer held is forgotten, so one made again starts
/// from the constructor's values. One reader for the timeline's walk and the host (D283 group B).
/// </summary>
public sealed class EscortPanels
{
    private const string TrainWatcherClass = "CTeamTrainWatcher";

    /// <summary>`TF_TEAM_BLUE`.</summary>
    public const int TeamBlue = 3;

    private readonly Dictionary<int, SceneTrainWatcher> _last = [];
    private readonly HashSet<int> _seen = [];

    /// <summary>The red team's panel.</summary>
    public SceneEscort Red { get; private set; }

    /// <summary>The blue team's panel.</summary>
    public SceneEscort Blue { get; private set; }

    /// <summary>A team's panel, the default for any other team.</summary>
    /// <param name="team">`m_nTeam`.</param>
    /// <returns>The panel's state.</returns>
    public SceneEscort For(int team) => team switch
    {
        SceneTeams.Red => Red,
        TeamBlue => Blue,
        _ => default,
    };

    /// <summary>Compares every watcher received with its last state and applies the events that follow.</summary>
    /// <param name="entities">The entities as received.</param>
    /// <param name="now">`gpGlobals->curtime` the events are stamped at.</param>
    /// <returns>Which panels changed.</returns>
    internal (bool Red, bool Blue) Note(EntityStateTable entities, float now)
    {
        bool red = false;
        bool blue = false;

        _seen.Clear();

        foreach (EntityState watcher in entities.OfClass(TrainWatcherClass))
        {
            int team = watcher.Integer("DT_BaseEntity.m_iTeamNum") ?? 0;
            SceneTrainWatcher received = new(
                team,
                watcher.Number("DT_TeamTrainWatcher.m_flTotalProgress") ?? -1f,
                watcher.Integer("DT_TeamTrainWatcher.m_iTrainSpeedLevel") ?? -2,
                watcher.Number("DT_TeamTrainWatcher.m_flRecedeTime") ?? -1f,
                watcher.Integer("DT_TeamTrainWatcher.m_nNumCappers") ?? 0);

            _seen.Add(watcher.EntityIndex);

            SceneTrainWatcher old = _last.TryGetValue(watcher.EntityIndex, out SceneTrainWatcher was) ? was : SceneTrainWatcher.Created(team);

            if (old == received)
            {
                continue;
            }

            _last[watcher.EntityIndex] = received;

            if (team is 0 or SceneTeams.Red)
            {
                Red = received.Apply(old, Red, now);
                red = true;
            }

            if (team is 0 or TeamBlue)
            {
                Blue = received.Apply(old, Blue, now);
                blue = true;
            }
        }

        foreach (int index in _last.Keys)
        {
            if (!_seen.Contains(index))
            {
                _last.Remove(index);
            }
        }

        return (red, blue);
    }
}
