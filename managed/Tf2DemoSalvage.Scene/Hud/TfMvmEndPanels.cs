using System;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What names a Mann vs. Machine mission in its two last panels, B1235.</summary>
internal static class TfMvmMissionName
{
    /// <summary>One of TF2's own missions by its popfile, else null; and that file's name.</summary>
    /// <param name="panel">A panel of the HUD, for its items.</param>
    /// <param name="popFile">`GetMvMPopFileName()`.</param>
    /// <returns>Both.</returns>
    public static (MvmMission? Known, string File) Of(VguiPanel panel, string popFile)
    {
        string file = Path.GetFileNameWithoutExtension(popFile);
        return (HudViewport.Of(panel)?.Items?.FindMvmMission(file), file);
    }

    /// <summary>`g_pVGuiLocalize->Find`.</summary>
    /// <param name="panel">A panel of the HUD.</param>
    /// <param name="token">The token, its `#` or not.</param>
    /// <returns>The words, or null.</returns>
    public static string? Find(VguiPanel panel, string token) => HudViewport.Of(panel)?.Context?.Localize?.Invoke(token.StartsWith('#') ? token[1..] : token);
}

/// <summary>`CMvMWaveLossPanel` (tf_hud_mann_vs_machine_loss.cpp): what a lost wave leaves the team with, and two hints, B1235.</summary>
/// <param name="parent">The status.</param>
/// <remarks>
/// It closes as the next wave starts. A player closes it sooner with its button, which no recording has, so here it stands on; in TF2's own playback the
/// watcher can press it, and here the buttons are pictures. *Interpolated*: which hints TF2 drew, from its one stream of random numbers; here the message's tick draws them, so a moment seen
/// again has the same.
/// </remarks>
public sealed class TfMvmWaveLossPanel(VguiPanel parent) : VguiEditablePanel(parent, "WaveLossPanel")
{
    /// <summary>
    /// `g_pszInactiveClassPortraits` (:14-27), in the order of the class menu and not of the classes' numbers; `Tip_MvM_2` is a Soldier's too, so they go together.
    /// </summary>
    private static readonly string[] Portraits = [string.Empty, "scout", "soldier", "pyro", "demo", "heavy", "engineer", "medic", "sniper", "spy", "random"];

    private int? _hinted;

    /// <inheritdoc/>
    public override string ClassName => "CMvMWaveLossPanel";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/MvMWaveLossPanel.res", context);
        _hinted = null;
    }

    /// <summary>Shows it as it stands (`ShowPanel`, :152, and `OnTick`, :84).</summary>
    /// <param name="loss">What was lost, or null for none.</param>
    /// <param name="state">The game state.</param>
    internal void Show(TfWaveLoss? loss, HudState state)
    {
        Visible = loss is not null && state.Wave is not null;

        if (loss is not { } lost || state.Wave is not { } wave)
        {
            return;
        }

        (MvmMission? known, string file) = TfMvmMissionName.Of(this, wave.PopFile);
        SetDialogVariable("waveheader", VguiLocalize.ConstructString(Find("TF_PVE_WaveCountFail"), 512, Math.Max(1, lost.Wave).ToString(CultureInfo.InvariantCulture)));
        SetDialogVariable("summaryheader", known is { } mission
            ? VguiLocalize.ConstructString(Find("TF_PVE_MissionSummaryScheme"), 260, Find(mission.DisplayName), Find(mission.Mode))
            : VguiLocalize.ConstructString(Find("TF_PVE_MissionSummaryDefault"), 260, TfMapDisplayName.Of(file)));

        if (FindChildByName("CollectionContainer") is VguiEditablePanel collected)
        {
            Core.Scene.SceneWaveCredits all = wave.Stats.Of(-1);
            collected.SetDialogVariable("creditscollected", all.Acquired);
            collected.SetDialogVariable("creditsmissed", all.Dropped - all.Acquired);
            collected.SetDialogVariable("creditbonus", all.Bonus);
        }

        if (FindChildByName("UsageContainer") is VguiEditablePanel used)
        {
            // Of the waves before this one alone (`GetLocalSpending( -1 )`), where the team's are of this one too.
            Core.Scene.SceneSpending his = wave.Spending.Of(-1), team = wave.Spending.Team;
            used.SetDialogVariable("buybacksyou", his.BuyBacks);
            used.SetDialogVariable("bottlesyou", his.Bottles);
            used.SetDialogVariable("inactiveupgradesyou", his.Upgrades - wave.Spending.Active);
            used.SetDialogVariable("buybacksteam", team.BuyBacks);
            used.SetDialogVariable("bottlesteam", team.Bottles);
            used.SetDialogVariable("inactiveupgradesteam", team.Upgrades - wave.Spending.TeamActive);
        }

        if (_hinted != lost.Tick && FindChildByName("HintContainer") is VguiEditablePanel hints)
        {
            _hinted = lost.Tick;
            Hint(hints, lost.Tick, state);
        }
    }

    private void Hint(VguiEditablePanel hints, int seed, HudState state)
    {
        UniformRandomStream random = new();
        random.SetSeed(seed);
        int last = -1;

        for (int at = 1; at <= 2; at++)
        {
            (last, string tip) = TfTips.MvmTip(random, last, HudViewport.Of(this)?.Context?.Localize, state.KeyLookupBinding);
            hints.SetDialogVariable(at == 1 ? "hint1" : "hint2", tip);

            if (hints.FindChildByName(at == 1 ? "HintImage1" : "HintImage2") is VguiImagePanel picture)
            {
                picture.Visible = true;
                picture.SetImage(Portraits[last].Length == 0 ? string.Empty : $"class_sel_sm_{Portraits[last]}_inactive");
            }
        }
    }

    private string? Find(string token) => TfMvmMissionName.Find(this, token);
}

/// <summary>`CMvMVictoryPanelContainer` with its `CVictoryPanel` (tf_hud_mann_vs_machine_victory.cpp): a mission won and what its credits came to, B1235.</summary>
/// <remarks>
/// **Not here**: `CMvMVictoryMannUpPanel`, which a match of Mann Up has in its place; it shows the loot, which comes from Valve's servers and is in no
/// recording. Such a match has this one here.
///
/// **A fault of TF2's that is not here**: the first time the panel opens in a session its numbers are missing, since `ShowVictoryPanel` (:1908) shows their part and
/// the scheme, which is applied to a panel as it is first shown, hides it again (:1820); *seen* in TF2, as was the second time, with them.
/// </remarks>
public sealed class TfMvmVictoryPanel : VguiEditablePanel
{
    /// <summary>The numbers' names in the `.res`, and which panel each is in (:171-188).</summary>
    private static readonly (string Panel, string Name)[] Numbers =
    [
        ("CreditContainer", "creditscollected"), ("CreditContainer", "creditsmissed"), ("CreditContainer", "creditbonus"),
        ("TotalGameCreditSpendPanel", "upgrades"), ("TotalGameCreditSpendPanel", "buybacks"), ("TotalGameCreditSpendPanel", "bottles"),
    ];

    private readonly TfResFilePanel _normal;

    /// <summary>`CMvMVictoryPanelContainer( parent, "VictoryPanelContainer" )`.</summary>
    /// <param name="parent">The status.</param>
    public TfMvmVictoryPanel(VguiPanel parent)
        : base(parent, "VictoryPanelContainer") =>
        _normal = new TfResFilePanel(this, "VictoryPanelNormal", "CVictoryPanel", "resource/UI/MvMVictoryPanel.res");

    /// <inheritdoc/>
    public override string ClassName => "CMvMVictoryPanelContainer";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/MvMVictoryContainer.res", context);
    }

    /// <summary>Shows it as it stands.</summary>
    /// <param name="victory">The count, or null for none.</param>
    /// <param name="state">The game state.</param>
    internal void Show(TfVictoryCount? victory, HudState state)
    {
        Visible = _normal.Visible = victory is not null;

        if (victory is not { } count || _normal.FindChildByName("StatsContainer") is not VguiEditablePanel stats)
        {
            return;
        }

        // `SetMapAndPopFile` (:261-306).
        (MvmMission? known, string file) = TfMvmMissionName.Of(this, state.Wave?.PopFile ?? string.Empty);
        string header = VguiLocalize.ConstructString(
            "%s1 : %s2", 256, TfMapDisplayName.Of(state.LevelBaseName ?? string.Empty),
            known is { } mission ? TfMvmMissionName.Find(this, mission.DisplayName) : TfMapDisplayName.Of(file));
        Set("HeaderContainer", "header", header);
        Set("HeaderContainer", "headershadow", header);

        // What the two parts have words for in the scoreboard, and are emptied of here (`CVictoryPanel::ApplySchemeSettings`, :147-158).
        foreach (string unsaid in (string[])["header", "rating", "ratingshadow"])
        {
            Set("CreditContainer", unsaid, null);
        }

        Set("TotalGameCreditSpendPanel", "header", null);

        for (int at = 0; at < Numbers.Length; at++)
        {
            Set(Numbers[at].Panel, Numbers[at].Name, count.Shown(at)?.ToString(CultureInfo.InvariantCulture));
        }

        Set("RatingContainer", "ratinglabel", count.Rated ? TfMvmMissionName.Find(this, "TF_PVE_CreditRating") : null);
        Set("RatingContainer", "ratingscore", count.Rating);

        void Set(string panel, string name, string? value) => (stats.FindChildByName(panel) as VguiEditablePanel)?.SetDialogVariable(name, value ?? string.Empty);
    }
}

/// <summary>`CExImageButton` (econ_controls.cpp:290) as it stands with no mouse over it: words, and a button's border and ground. A picture of its own, which none of the HUD's here has, is not drawn.</summary>
/// <param name="parent">The parent, or null.</param>
/// <param name="name">The panel's name, or null.</param>
public sealed class TfExImageButton(VguiPanel? parent, string? name) : VguiLabel(parent, name)
{
    private string? _border;
    private string _color = "Button.TextColor";

    /// <inheritdoc/>
    public override string ClassName => "CExImageButton";

    /// <inheritdoc/>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);
        _border = block.Find("border_default")?.Value is { Length: > 0 } named ? named : null;
        _color = block.Find("fgcolor")?.Value ?? _color;
        Look(context);
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        Look(context);
    }

    /// <summary>`Button::ApplySchemeSettings` and `CExButton::GetBorder` (:203) of one neither pressed nor pointed at.</summary>
    private void Look(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Border = context.Borders.Get(_border ?? "ButtonBorder");
        FgColor = context.Scheme.GetColor(_color, (255, 255, 255, 255));
        BgColor = context.Scheme.GetColor("Button.BgColor", (0, 0, 0, 255));
    }
}
