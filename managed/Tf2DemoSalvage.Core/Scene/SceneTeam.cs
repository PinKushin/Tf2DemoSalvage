using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A team entity — `CTFTeam`, as `DT_TFTeam`/`DT_Team` sends it (`team.cpp:40-44`).</summary>
/// <param name="TeamNumber">`m_iTeamNum`: 2 is RED, 3 is BLU.</param>
public readonly record struct SceneTeam(int TeamNumber)
{
    /// <summary>`m_iScore` (`team.cpp:42`).</summary>
    public int Score { get; init; }

    /// <summary>`m_iRoundsWon` (`team.cpp:43`) — the round counter's own count, separate from <see cref="Score"/>.</summary>
    public int RoundsWon { get; init; }

    /// <summary>`m_nFlagCaptures` (tf_team.cpp, `DT_TFTeam`): `C_TFTeam::GetFlagCaptures()`.</summary>
    public int FlagCaptures { get; init; }

    /// <summary>`GetRole()`: `m_iRole` (tf_team.cpp:46), 1 for the defenders and 2 for the attackers (B1309).</summary>
    public int Role { get; init; }

    /// <summary>`GetTeamLeader()`: the player `m_hLeader` names (c_tf_team.cpp:52), null for none (B1309).</summary>
    public int? Leader { get; init; }

    /// <summary>`m_szTeamname` (`team.cpp:44`).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>`m_aPlayers` (`c_team.h:63`): every entity index on this team, as `player_array` sent it.</summary>
    public IReadOnlyList<int> Players { get; init; } = [];

    /// <summary>
    /// Hand-written so <see cref="Players"/> compares by sequence rather than by list-instance reference —
    /// the compiler-generated record equality would use <see cref="object.Equals(object?)"/> per field.
    /// </summary>
    public bool Equals(SceneTeam other) =>
        TeamNumber == other.TeamNumber
        && Score == other.Score
        && RoundsWon == other.RoundsWon
        && FlagCaptures == other.FlagCaptures
        && Role == other.Role
        && Leader == other.Leader
        && Name == other.Name
        && Players.SequenceEqual(other.Players);

    /// <inheritdoc/>
    public override int GetHashCode() => System.HashCode.Combine(TeamNumber, Score, RoundsWon, Name);
}
