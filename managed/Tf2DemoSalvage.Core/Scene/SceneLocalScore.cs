namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CTFPlayerShared::m_ScoreData` (tf_player_shared.cpp:487), which the server sends a player of themselves alone (B1235).</summary>
/// <param name="Captures">`m_iCaptures`.</param>
/// <param name="Defenses">`m_iDefenses`.</param>
/// <param name="Dominations">`m_iDominations`.</param>
/// <param name="Revenge">`m_iRevenge`.</param>
/// <param name="BuildingsDestroyed">`m_iBuildingsDestroyed`.</param>
/// <param name="Headshots">`m_iHeadshots`.</param>
/// <param name="Backstabs">`m_iBackstabs`.</param>
/// <param name="HealPoints">`m_iHealPoints`.</param>
/// <param name="Invulns">`m_iInvulns`.</param>
/// <param name="Teleports">`m_iTeleports`.</param>
/// <param name="KillAssists">`m_iKillAssists`.</param>
/// <param name="BonusPoints">`m_iBonusPoints`.</param>
public readonly record struct SceneLocalScore(
    int Captures, int Defenses, int Dominations, int Revenge, int BuildingsDestroyed, int Headshots,
    int Backstabs, int HealPoints, int Invulns, int Teleports, int KillAssists, int BonusPoints)
{
    /// <summary>A player's.</summary>
    /// <param name="player">The local player.</param>
    /// <returns>It; 0 where unsent.</returns>
    internal static SceneLocalScore Read(EntityState player)
    {
        return new(
            Of(PropertyKeys.ScoreTable + ".m_iCaptures"), Of(PropertyKeys.ScoreTable + ".m_iDefenses"), Of(PropertyKeys.ScoreTable + ".m_iDominations"),
            Of(PropertyKeys.ScoreTable + ".m_iRevenge"), Of(PropertyKeys.ScoreTable + ".m_iBuildingsDestroyed"), Of(PropertyKeys.ScoreTable + ".m_iHeadshots"),
            Of(PropertyKeys.ScoreTable + ".m_iBackstabs"), Of(PropertyKeys.ScoreTable + ".m_iHealPoints"), Of(PropertyKeys.ScoreTable + ".m_iInvulns"),
            Of(PropertyKeys.ScoreTable + ".m_iTeleports"), Of(PropertyKeys.ScoreTable + ".m_iKillAssists"), Of(PropertyKeys.ScoreTable + ".m_iBonusPoints"));

        int Of(string key) => player.Integer(key) ?? 0;
    }
}
