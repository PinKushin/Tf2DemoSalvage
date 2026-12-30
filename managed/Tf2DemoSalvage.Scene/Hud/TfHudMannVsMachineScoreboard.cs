using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFHudMannVsMachineScoreboard` (tf_hud_mann_vs_machine_scoreboard.cpp): the scoreboard's middle in Mann vs. Machine, B1235.</summary>
/// <remarks>
/// The wave as the HUD has it, the defenders with what each has done in all waves, what came of the last wave's credits and of the game's, and the mission.
/// **Not here, for no recording has it:** the players' pictures, which are Steam's, and the tour and squad surplus, which the match's lobby holds (:377-409).
/// *Interpolated*: TF2 has no lobby while it plays a demo (`GetLobby()`, :376), so it would leave both blank too.
/// </remarks>
public sealed class TfHudMannVsMachineScoreboard : VguiEditablePanel
{
    /// <summary>`m_iImageDead` and `m_iSquadSurplusTexture`: the list's first two after the blank one (:201-202).</summary>
    private const int ImageDead = 1, ImagesBefore = 3;

    /// <summary>`TF_CLASS_RANDOM`.</summary>
    private const int ClassRandom = 12;

    private const int Classes = 9;

    /// <summary>`g_pszClassIcons` (tf_shareddefs.cpp:1856) without its folder, by class from 1; the dead's have `_d` after.</summary>
    private static readonly string[] ClassNames = ["scout", "sniper", "soldier", "demo", "medic", "heavy", "pyro", "spy", "engineer"];

    private readonly VguiEditablePanel _credits;
    private readonly VguiEditablePanel _difficulty;
    private VguiFontAmalgam? _scoreFont;

    // `m_popfile`; emptied (:137) it has the next tick name the mission anew, and until the server has said one there is nothing to name.
    private string _popFile = string.Empty;

    /// <summary>`CTFHudMannVsMachineScoreboard( parent, "MvMScoreboard" )`.</summary>
    /// <param name="parent">The scoreboard.</param>
    public TfHudMannVsMachineScoreboard(VguiPanel parent)
        : base(parent, "MvMScoreboard")
    {
        Players = new VguiSectionedListPanel(this, "MvMPlayerList");
        _ = new VguiEditablePanel(this, "LocalPlayerStatsPanel");
        _credits = new VguiEditablePanel(this, "CreditStatsContainer");
        _difficulty = new VguiEditablePanel(this, "DifficultyContainer");

        // tf_hud_mann_vs_machine_scoreboard.h:121-128.
        DeclareAnimationVar("medal_width", VguiPanelVarType.ProportionalInt, "20");
        DeclareAnimationVar("medal_spacer_width", VguiPanelVarType.ProportionalInt, "4");
        DeclareAnimationVar("avatar_width", VguiPanelVarType.Whole, "32");
        DeclareAnimationVar("spacer_width", VguiPanelVarType.ProportionalInt, "2");
        DeclareAnimationVar("name_width", VguiPanelVarType.ProportionalInt, "94");
        DeclareAnimationVar("stat_width", VguiPanelVarType.ProportionalInt, "43");
        DeclareAnimationVar("class_width", VguiPanelVarType.ProportionalInt, "25");
        DeclareAnimationVar("ping_width", VguiPanelVarType.ProportionalInt, "25");
    }

    /// <inheritdoc/>
    public override string ClassName => "CTFHudMannVsMachineScoreboard";

    /// <summary>`m_pPlayerList`.</summary>
    public VguiSectionedListPanel Players { get; }

    /// <summary>A list's class pictures, the living's and then the dead's, at a size on the screen (:204-216).</summary>
    /// <param name="size">How wide and high.</param>
    /// <param name="alternate">`g_pszClassIconsAlt`, which `tf_scoreboard_alt_class_icons` asks for.</param>
    /// <returns>Eighteen.</returns>
    internal static IEnumerable<VguiBitmap> ClassImages(int size, bool alternate) =>
        new[] { string.Empty, "_d" }.SelectMany(dead => ClassNames.Select(name => Picture(
            alternate ? $"class_icons/class_icon_orange_{name}{dead}" : $"../hud/leaderboard_class_{name}{dead}", size)));

    /// <summary>`scheme()->GetImage( name, true )`, sized.</summary>
    /// <param name="name">The image, under `vgui/`.</param>
    /// <param name="size">How wide and high.</param>
    /// <returns>It.</returns>
    internal static VguiBitmap Picture(string name, int size)
    {
        VguiBitmap picture = new("vgui/" + name);
        picture.SetSize(size, size);
        return picture;
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/MvMScoreboard.res", context);
        InitPlayerList(context);
        _popFile = string.Empty;
    }

    /// <summary>`OnTick` (:183).</summary>
    /// <param name="state">The game state.</param>
    public void Update(HudState state)
    {
        if (state is not { Rules.MannVsMachine: true, Wave: { } wave })
        {
            return;
        }

        UpdatePlayers(state);
        UpdateCredits(state, wave);
        UpdateMission(wave.PopFile);
    }

    /// <summary>`InitPlayerList` (:201-262).</summary>
    private void InitPlayerList(VguiContext context)
    {
        int size = context.Scale(14);

        // The blank one, which is never drawn; the dead's skull; the squad surplus, which a demo names nowhere.
        Players.ImageList =
        [
            Picture(string.Empty, 0), Picture("../hud/leaderboard_dead", size), Picture("pve/mvm_squad_surplus_small", size),
            .. ClassImages(size, alternate: false), .. ClassImages(size, alternate: true),
        ];

        Players.ClearItems();
        Players.RemoveAllSections();
        Players.AddSection(0, "Players");
        Players.SetSectionAlwaysVisible(0, true);
        Players.SetSectionFgColor(0, (255, 255, 255, 255));
        Players.BgColor = (0, 0, 0, 0);
        _scoreFont = context.GetFont("ScoreboardVerySmall", proportional: true);

        const SectionedListColumn Image = SectionedListColumn.ColumnImage, Center = SectionedListColumn.ColumnCenter, Right = SectionedListColumn.ColumnRight;

        Add("medal", string.Empty, Image | Center, "medal_width");
        Add("spacer1", string.Empty, SectionedListColumn.None, "medal_spacer_width");
        Add("avatar", string.Empty, Image | Right, "avatar_width");
        Add("spacer0", string.Empty, SectionedListColumn.None, "spacer_width");
        Add("name", "#TF_Scoreboard_Name", SectionedListColumn.None, "name_width");
        Add("class", string.Empty, Image | Center, "class_width");
        Add("tour_no", "#TF_MvMScoreboard_Tour", Right, "class_width");
        Add("score", "#TF_Scoreboard_Score", Right, "stat_width");
        Add("damage", "#TF_MvMScoreboard_Damage", Right, "stat_width");
        Add("tank", "#TF_MvMScoreboard_Tank", Right, "stat_width");
        Add("healing", "#TF_MvMScoreboard_Healing", Right, "stat_width");
        Add("support", "#TF_MvMScoreboard_Support", Right, "stat_width");
        Add("credits", "#TF_MvMScoreboard_Money", Right, "stat_width");
        Add("squad_surplus", string.Empty, Image | Center, "stat_width");
        Add("ping", "#TF_Scoreboard_Ping", Right, "ping_width");
        Players.Visible = true;

        void Add(string name, string text, SectionedListColumn flags, string width) => Players.AddColumnToSection(0, name, text, flags, GetInt(width));
    }

    /// <summary>`UpdatePlayerList` (:286-441): the defenders by their slots.</summary>
    private void UpdatePlayers(HudState state)
    {
        Players.ClearSelection();
        Players.ClearItems();

        foreach (SceneScoreboardPlayer player in (state.ScoreboardPlayers ?? []).Where(static player => player is { Connected: true, Team: SceneTeams.Red }))
        {
            // A dead recorder has the class he comes back as.
            int playerClass = player.EntityIndex == state.LocalIndex && !player.Alive && state.DesiredPlayerClass != ClassRandom
                ? state.DesiredPlayerClass
                : player.PlayerClass ?? 0;
            int picture = ImagesBefore + playerClass - 1 + (player.Alive ? 0 : Classes) + (state.ConVars.GetBool("tf_scoreboard_alt_class_icons") ? 2 * Classes : 0);
            SceneScoreStats stats = player.Stats;

            int item = Players.AddItem(0, new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["playerIndex"] = player.EntityIndex.ToString(CultureInfo.InvariantCulture),
                ["name"] = state.Names?.GetValueOrDefault(player.EntityIndex) ?? string.Empty,
                ["class"] = (playerClass is >= 1 and <= Classes ? picture : 0).ToString(CultureInfo.InvariantCulture),
                ["ping"] = PingOf(state, player),
                ["avatar"] = (player.Alive ? 0 : ImageDead).ToString(CultureInfo.InvariantCulture),
                ["score"] = Number(player.TotalScore),
                ["damage"] = Number(stats.Damage),
                ["tank"] = Number(stats.DamageBoss),
                ["healing"] = Number(stats.Healing),

                // "Inflate bonus points when bucketing with healing and damage assist" (:416).
                ["support"] = Number(player.Support),
                ["credits"] = Number(stats.CurrencyCollected),
            });

            // `GetTeamColor( TF_TEAM_RED )`, `COLOR_RED`.
            Players.SetItemFgColor(item, player.Alive ? ((byte)255, (byte)64, (byte)64, (byte)255) : ((byte)117, (byte)107, (byte)94, (byte)255));
            Players.SetItemBgColor(item, player.Alive ? default : ((byte)78, (byte)78, (byte)78, (byte)150));

            if (_scoreFont is { } font)
            {
                Players.SetItemFont(item, font);
            }
        }
    }

    private static string PingOf(HudState state, SceneScoreboardPlayer player)
    {
        if (state.IsFakePlayer(player.EntityIndex))
        {
            return "#TF_Scoreboard_Bot";
        }

        return player.Ping < 1 ? string.Empty : Number(player.Ping);
    }

    /// <summary>`ConvertScoreboardValueToString` (:266): with commas; below 0 nothing.</summary>
    private static string Number(int value) => value < 0 ? string.Empty : value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>`UpdateCreditStats` (:491-592): the wave now, or between waves the one just over, beside the whole game.</summary>
    private void UpdateCredits(HudState state, SceneWave wave)
    {
        int which = wave.Count - 1;
        which -= wave.BetweenWaves && which > 0 ? 1 : 0;

        // `!pMVMStats`: `Stats` is all 0 then too, and so is the panel.
        bool rated = !(state.RoundState == HudState.RoundStateBetweenRounds && wave.Count == 1);
        string number = Math.Max(1, which + 1).ToString(CultureInfo.InvariantCulture);
        ShowCredits("PreviousWaveCreditInfoPanel", VguiLocalize.ConstructString(Find("TF_PVE_WaveCount"), 512, number), wave.Stats.Of(which), rated);
        ShowCredits("TotalGameCreditInfoPanel", Find("TF_PVE_GameTotal"), wave.Stats.Of(-1), rated);

        // **TF2's own, kept**: between waves "Game Total" adds the coming wave's spending to all before it, and during one, that wave's.
        ShowSpending("PreviousWaveCreditSpendPanel", wave.Spending.Of(which));
        ShowSpending("TotalGameCreditSpendPanel", wave.Spending.Of(which + (wave is { BetweenWaves: true, Count: > 1 } ? 1 : 0)).Plus(wave.Spending.Of(-1)));

        if (_credits.FindChildByName("RespecStatusLabel") is TfExLabel respecs)
        {
            respecs.Visible = state.ConVars.GetBool("tf_mvm_respec_enabled") && state.ConVars.GetInt("tf_mvm_respec_limit") != 0;

            if (respecs.Visible)
            {
                respecs.SetText(
                    VguiLocalize.ConstructString(
                        Find("TF_PVE_RespecsProgress"), 256, wave.Stats.ForRespec.ToString(CultureInfo.InvariantCulture),
                        state.ConVars.GetInt("tf_mvm_respec_credit_goal").ToString(CultureInfo.InvariantCulture)),
                    localize: null);
            }
        }
    }

    /// <summary>`UpdateCreditPanel` (:595-643): its rating is blank before the first wave and where nothing was dropped.</summary>
    private void ShowCredits(string name, string? header, SceneWaveCredits credits, bool rated)
    {
        if (_credits.FindChildByName(name) is not VguiEditablePanel panel)
        {
            return;
        }

        panel.SetDialogVariable("header", header ?? string.Empty);
        panel.SetDialogVariable("creditscollected", credits.Acquired);
        panel.SetDialogVariable("creditsmissed", credits.Dropped - credits.Acquired);
        panel.SetDialogVariable("creditbonus", credits.Bonus);

        string rating = rated && credits.Dropped != 0 ? TfWaveSummary.Score(credits) : string.Empty;
        panel.SetDialogVariable("rating", rating);
        panel.SetDialogVariable("ratingshadow", rating);
    }

    private void ShowSpending(string name, SceneSpending spent)
    {
        if (_credits.FindChildByName(name) is not VguiEditablePanel panel)
        {
            return;
        }

        panel.SetDialogVariable("header", string.Empty);
        panel.SetDialogVariable("upgrades", spent.Upgrades);
        panel.SetDialogVariable("buybacks", spent.BuyBacks);
        panel.SetDialogVariable("bottles", spent.Bottles);
    }

    /// <summary>`UpdatePopFile` (:657-691): one of TF2's own missions by its name and how hard it is, any other by its file's.</summary>
    private void UpdateMission(string popFile)
    {
        if (string.Equals(popFile, _popFile, StringComparison.Ordinal))
        {
            return;
        }

        _popFile = popFile;
        string file = Path.GetFileNameWithoutExtension(popFile);
        MvmMission? known = HudViewport.Of(this)?.Items?.FindMvmMission(file);

        SetDialogVariable("popfile", known is { } mission
            ? VguiLocalize.ConstructString("%s1 (%s2)", 256, Find(mission.DisplayName), Find(mission.Mode))
            : TfMapDisplayName.Of(file));
        _difficulty.Visible = known is not null;
        _difficulty.SetDialogVariable("difficultyvalue", known is { } rated ? Find(rated.DifficultyToken) ?? string.Empty : string.Empty);
    }

    private string? Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token.StartsWith('#') ? token[1..] : token);
}
