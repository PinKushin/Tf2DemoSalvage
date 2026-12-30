namespace Tf2DemoSalvage.Content.Assets;

/// <summary>`MvMMission_t` (tf_item_schema.h): a mission of Mann vs. Machine that TF2 ships, as `items_game.txt` names it.</summary>
/// <param name="DisplayName">`m_sDisplayName`, a token.</param>
/// <param name="Mode">`m_sMode`, a token.</param>
/// <param name="Difficulty">`difficulty` as written: `normal` to `haunted`.</param>
public readonly record struct MvmMission(string DisplayName, string Mode, string Difficulty)
{
    /// <summary>`GetMvMChallengeDifficultyLocName` of `GetMvMChallengeDifficultyByInternalName` (tf_item_schema.cpp:2539-2573); what it does not know is normal.</summary>
    public string DifficultyToken => Difficulty.ToUpperInvariant() switch
    {
        "INTERMEDIATE" => "#TF_MvM_Intermediate",
        "ADVANCED" => "#TF_MvM_Advanced",
        "EXPERT" => "#TF_MvM_Expert",
        "HAUNTED" => "#TF_MvM_Haunted",
        _ => "#TF_MvM_Normal",
    };
}
