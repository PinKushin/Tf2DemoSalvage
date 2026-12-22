using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `m_Shared.IsLoser()` as the recorder's prediction asks it (B823): <see cref="RecorderPrediction.IsLoserOn"/>, the step
/// that sets <see cref="PredictedPlayer.IsLoser"/>, which `TfGameMovement` reads for the loser's duck crop.
/// </summary>
public sealed class RecorderPredictionLoserTests
{
    private const int Scout = 1;
    private const int RoundRunning = 4;
    private const int NoMatchGroup = -1;

    /// <remarks>
    /// **`tf_always_loser.GetBool()` is `!!GetInt()`** (`convar.h:520`, `convar.cpp:791-802`): `nan` is MSVC's `0x80000000`,
    /// so a loser, where C#'s `(int)` of a NaN is 0; `0.5` is 0. The round is running, so without the ConVar nobody is a
    /// loser, the control.
    /// </remarks>
    [TestCase("nan", true)]
    [TestCase("0.5", false)]
    [TestCase(null, false)]
    public void IsLoserOn_UnderTfAlwaysLoserText_ReadsItAsGetBool(string? sent, bool expected)
    {
        Core.Net.ServerConVars conVars = new();
        if (sent is not null)
        {
            conVars.Apply(new Core.Net.SetConVarMessage([new(LoserState.AlwaysLoserConVar, sent)]));
        }

        RecorderInputs recorder = new() { EntityIndex = 1, Team = SceneTeams.Red, PlayerClass = Scout };

        RecorderPrediction.IsLoserOn(new GameRulesState(RoundRunning, SceneTeams.Unassigned, false, NoMatchGroup, true), conVars, recorder)
            .ShouldBe(expected);
    }

    /// <remarks>
    /// **The host's prediction asks the host's globals** (D283 group G): its game rules and convars as read. A red player
    /// after blue's win is a loser (`:13674`), the control; without a proxy `TFGameRules()` is null and nobody is
    /// (`:13659`); a competitive match group is nobody (`:13663`); and `tf_always_loser` makes even the winner one
    /// (`:13656`).
    /// </remarks>
    [TestCase(SceneTeams.Red, true, NoMatchGroup, null, true)]
    [TestCase(SceneTeams.Red, false, NoMatchGroup, null, false)]
    [TestCase(SceneTeams.Red, true, 2, null, false)]
    [TestCase(SceneTeams.Blu, true, NoMatchGroup, null, false)]
    [TestCase(SceneTeams.Blu, true, NoMatchGroup, "1", true)]
    public void IsLoserOn_TheHostsRulesAndConVars_AreTheOnesRead(int team, bool exists, int matchGroup, string? alwaysLoser, bool expected)
    {
        const int TeamWin = 5;
        Core.Net.ServerConVars conVars = new();
        if (alwaysLoser is not null)
        {
            conVars.Apply(new Core.Net.SetConVarMessage([new(LoserState.AlwaysLoserConVar, alwaysLoser)]));
        }

        RecorderInputs recorder = new() { EntityIndex = 1, Team = team, PlayerClass = Scout };

        RecorderPrediction.IsLoserOn(new GameRulesState(TeamWin, SceneTeams.Blu, false, matchGroup, exists), conVars, recorder)
            .ShouldBe(expected);
    }
}
