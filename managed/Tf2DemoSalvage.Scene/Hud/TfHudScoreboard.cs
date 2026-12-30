using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CTFClientScoreBoardDialog` (`game/client/tf/vgui/tf_clientscoreboard.cpp`): the Tab scoreboard's red and blue player
/// lists, over `CClientScoreBoardDialog` (`game_controls/clientscoreboarddialog.cpp`).
/// </summary>
/// <remarks>
/// Wired to `+showscores`/TAB through <c>Tf2DemoSalvage.Presentation.VguiHud.Scoreboard</c> — see its remarks for how
/// this panel is shown and updated, since it is a viewport panel rather than a `CHudElement`.
///
/// **Not modelled:**
/// <list type="bullet">
/// <item><description>
/// Avatars, the medal column's images, killstreak icons, the dominating/nemesis icons, and the class and ping
/// images — every `COLUMN_IMAGE` column is declared with its own width so the layout matches Valve's, but the lists
/// here are given no <see cref="VguiSectionedListPanel.ImageList"/>, as Mann vs. Machine's own is, so each cell is blank.
/// </description></item>
/// <item><description>
/// A player's kill streak (`m_Shared.m_nStreaks`) — off the weapon/attacker state this project does not carry
/// into <see cref="SceneScoreboardPlayer"/> — and dominations beyond the raw count (`ActiveDominations`); the
/// icon `GetActiveDominations` picks (`tf_clientscoreboard.cpp:1335-1372`) needs the image list above.
/// </description></item>
/// <item><description>
/// `MM_PlayerConnectionState_t` (looking-for-player, connecting, disconnected, :1302-1333, :1582-1619) — a
/// matchmaking notion a demo does not carry; every listed slot is treated as `connected == 2` here.
/// </description></item>
/// <item><description>
/// A bot's ping icon (:1398-1409), of those images; the cell holds the plain number, which is not drawn.
/// </description></item>
/// <item><description>
/// The premade-party leaders' pictures, which are Steam's; their frames are here.
/// </description></item>
/// </list>
/// </remarks>
public sealed partial class TfClientScoreBoardDialog : VguiEditablePanel
{
    private const string ResFile = "resource/UI/Scoreboard.res";

    /// <summary>`PANEL_SCOREBOARD`, by which the `.res` has the board's own place and column widths in the block of that name.</summary>
    private const string PanelName = "scores";

    /// <summary>`TF_TEAM_RED` (tf_shareddefs.h).</summary>
    public const int TeamRed = SceneTeams.Red;

    /// <summary>`TF_TEAM_BLUE`.</summary>
    public const int TeamBlue = SceneTeams.Blu;

    /// <summary>`SectionedListPanel::COLUMN_DATA_INDENT`, by which the list indents its columns at either end.</summary>
    private const int ColumnDataIndent = 6;

    // `m_bIsPVEMode`, of which the `.res` was loaded.
    private bool _mannVsMachine;

    /// <summary>`m_pMvMScoreboard` (B1235).</summary>
    public TfHudMannVsMachineScoreboard MannVsMachine { get; }

    /// <summary>`m_pPlayerListBlue`.</summary>
    public VguiSectionedListPanel PlayerListBlue { get; }

    /// <summary>`m_pPlayerListRed`.</summary>
    public VguiSectionedListPanel PlayerListRed { get; }

    /// <summary>`m_pRedTeamName` (`CExLabel( this, "RedTeamLabel", "" )`, :179).</summary>
    public TfExLabel RedTeamName { get; }

    /// <summary>`m_pBlueTeamName` (`CExLabel( this, "BlueTeamLabel", "" )`, :180).</summary>
    public TfExLabel BlueTeamName { get; }

    /// <summary>`CTFClientScoreBoardDialog( IViewPort *pViewPort )`: both lists made up front, so the `.res` finds them by name.</summary>
    /// <param name="parent">The parent.</param>
    public TfClientScoreBoardDialog(VguiPanel? parent)
        : base(parent, PanelName)
    {
        PlayerListBlue = new VguiSectionedListPanel(this, "BluePlayerList");
        PlayerListRed = new VguiSectionedListPanel(this, "RedPlayerList");
        _playerName = new TfExLabel(this, "PlayerNameLabel");
        _horizontalLine = new VguiImagePanel(this, "HorizontalLine");
        ClassImage = new TfClassImage(this, "ClassImage");
        PlayerModelPanel = (parent as HudViewport)?.MdlCache is { } models ? new TfPlayerModelPanel(this, "classmodelpanel", models) : null;
        LocalPlayerStats = new VguiEditablePanel(this, "LocalPlayerStatsPanel");
        LocalPlayerDuelStats = new VguiEditablePanel(this, "LocalPlayerDuelStatsPanel");
        RedTeamName = new TfExLabel(this, "RedTeamLabel");
        BlueTeamName = new TfExLabel(this, "BlueTeamLabel");
        MannVsMachine = new TfHudMannVsMachineScoreboard(this) { Visible = false };

        // clientscoreboarddialog.h:112-117 and tf_clientscoreboard.h:152-157.
        DeclareAnimationVar("avatar_width", VguiPanelVarType.ProportionalInt, "18");
        DeclareAnimationVar("name_width", VguiPanelVarType.ProportionalInt, "136");
        DeclareAnimationVar("class_width", VguiPanelVarType.ProportionalInt, "35");
        DeclareAnimationVar("score_width", VguiPanelVarType.ProportionalInt, "35");
        DeclareAnimationVar("ping_width", VguiPanelVarType.ProportionalInt, "23");
        DeclareAnimationVar("spacer", VguiPanelVarType.ProportionalInt, "5");
        DeclareAnimationVar("nemesis_width", VguiPanelVarType.ProportionalInt, "20");
        DeclareAnimationVar("medal_column_width", VguiPanelVarType.ProportionalInt, "15");
        DeclareAnimationVar("killstreak_width", VguiPanelVarType.ProportionalInt, "20");
        DeclareAnimationVar("killstreak_image_width", VguiPanelVarType.ProportionalInt, "20");
    }

    /// <inheritdoc/>
    public override string ClassName => "CTFClientScoreBoardDialog";

    /// <summary>`ShowAvatars()` (`clientscoreboarddialog.h:50`): `IsPC()`, always true here.</summary>
    public static bool ShowAvatars => true;

    /// <summary>
    /// `m_hScoreFontDefault` (`ApplySchemeSettings`, :317): <c>pScheme->GetFont( "Default", true )</c> — always
    /// proportional, regardless of this dialog's own <see cref="VguiPanel.Proportional"/>.
    /// </summary>
    /// <remarks>Null until <see cref="ApplySchemeSettings"/> has run once; <see cref="UpdatePlayerList"/> leaves a
    /// row on its list's own default font rather than forcing a null one (see its own remarks).</remarks>
    public VguiFontAmalgam? ScoreFontDefault { get; set; }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:304): loads the `.res`, then re-inits both lists.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);

        LoadControlSettings(ResFile, context, _mannVsMachine ? ["if_mvm"] : null);

        InitPlayerList(PlayerListBlue);
        InitPlayerList(PlayerListRed);

        ScoreFontDefault = context.GetFont("Default", proportional: true);

        // `SetVisible( false )` (:363), over the `.res`; whoever holds the key has it back at the next `ShowPanel`, which every frame calls after its layout.
        Visible = false;
    }

    /// <summary>`InitPlayerList` (:886-925): the section, its sort func, and every column in Valve's order.</summary>
    /// <param name="list">The list to init.</param>
    public void InitPlayerList(VguiSectionedListPanel list)
    {
        ArgumentNullException.ThrowIfNull(list);

        int avatar = GetInt("avatar_width"), spacer = GetInt("spacer"), nemesis = GetInt("nemesis_width"), medal = GetInt("medal_column_width");
        int streak = GetInt("killstreak_width"), streakImage = GetInt("killstreak_image_width");
        int score = GetInt("score_width"), playerClass = GetInt("class_width"), ping = GetInt("ping_width");

        // `m_nExtraSpace` (:907): the name has whatever the others leave.
        int name = list.Wide - medal - avatar - spacer - streak - streakImage - (2 * nemesis) - score - playerClass - ping - spacer - (2 * ColumnDataIndent);

        list.RemoveAllSections();
        list.AddSection(0, "Players", TfPlayerSortFunc);
        list.SetSectionAlwaysVisible(0, true);
        list.SetSectionFgColor(0, (255, 255, 255, 255));

        list.AddColumnToSection(0, "medal", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnCenter, medal);

        if (ShowAvatars)
        {
            list.AddColumnToSection(0, "avatar", string.Empty, SectionedListColumn.ColumnImage, avatar);
            list.AddColumnToSection(0, "spacer", string.Empty, SectionedListColumn.None, spacer);
        }

        list.AddColumnToSection(0, "name", "#TF_Scoreboard_Name", SectionedListColumn.None, name);
        list.AddColumnToSection(0, "killstreak", string.Empty, SectionedListColumn.ColumnRight, streak);
        list.AddColumnToSection(0, "killstreak_image", string.Empty, SectionedListColumn.ColumnImage, streakImage);
        list.AddColumnToSection(0, "dominating", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnCenter, nemesis);
        list.AddColumnToSection(0, "nemesis", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnCenter, nemesis);
        list.AddColumnToSection(0, "score", "#TF_Scoreboard_Score", SectionedListColumn.ColumnRight, score);
        list.AddColumnToSection(0, "class", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnRight, playerClass);

        // `tf_scoreboard_ping_as_text` is 0 by default (:919-924): the image branch, which here is
        // just the numeric fallback since no image list resolves an icon (see remarks).
        list.AddColumnToSection(0, "ping", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnRight, ping);
    }

    /// <summary>`TFPlayerSortFunc` (:2186-2210): score descending, then fully-connected first, then player index descending.</summary>
    /// <param name="list">The list — read through, as Valve's callback does.</param>
    /// <param name="itemId1">The item being inserted.</param>
    /// <param name="itemId2">The item already placed.</param>
    /// <returns>Whether <paramref name="itemId1"/> sorts before <paramref name="itemId2"/>.</returns>
    public static bool TfPlayerSortFunc(VguiSectionedListPanel list, int itemId1, int itemId2)
    {
        ArgumentNullException.ThrowIfNull(list);

        IReadOnlyDictionary<string, string>? item1 = list.GetItemData(itemId1);
        IReadOnlyDictionary<string, string>? item2 = list.GetItemData(itemId2);

        int score1 = GetInt(item1, "score");
        int score2 = GetInt(item2, "score");

        if (score1 > score2)
        {
            return true;
        }

        if (score1 < score2)
        {
            return false;
        }

        int connected1 = GetInt(item1, "connected");
        int connected2 = GetInt(item2, "connected");

        if (connected1 != 2 || connected2 != 2)
        {
            return connected1 > connected2;
        }

        int playerIndex1 = GetInt(item1, "playerIndex");
        int playerIndex2 = GetInt(item2, "playerIndex");

        return playerIndex1 > playerIndex2;
    }

    /// <summary>
    /// `UpdateTeamInfo` (:980-1062): `redteamscore`/`blueteamscore`, `redteamname`/`blueteamname`, the pluralized
    /// `redteamplayercount`/`blueteamplayercount`, and the `m_pRedTeamName`/`m_pBlueTeamName` labels' tournament-mode
    /// visibility (:1029-1037). Party-leader avatars (:1038-1054) are not modelled — see remarks.
    /// </summary>
    /// <param name="state">The frame: its teams, rules and tournament ConVars.</param>
    public void UpdateTeamInfo(HudState state)
    {
        // `IsInTournamentMode()`: `mp_tournament.GetBool()` (teamplayroundbased_gamerules.cpp:3488).
        bool tournamentMode = state.ConVars.GetBool("mp_tournament");
        bool mannVsMachine = state.Rules.MannVsMachine;

        foreach (Core.Scene.SceneTeam team in state.Teams ?? [])
        {
            (string scoreVar, string countVar, string nameVar) = team.TeamNumber switch
            {
                TeamRed => ("redteamscore", "redteamplayercount", "redteamname"),
                TeamBlue => ("blueteamscore", "blueteamplayercount", "blueteamname"),
                _ => (string.Empty, string.Empty, string.Empty),
            };

            if (scoreVar.Length == 0)
            {
                continue;
            }

            int count = team.Players.Count;

            // `#TF_ScoreBoard_Player` for exactly one, else `#TF_ScoreBoard_Players` — both take `%s1` as the count.
            string? format = Find(count == 1 ? "#TF_ScoreBoard_Player" : "#TF_ScoreBoard_Players");

            SetDialogVariable(countVar, VguiLocalize.ConstructString(format, IdChars, count.ToString(CultureInfo.InvariantCulture)));
            SetDialogVariable(scoreVar, team.Score);
            SetDialogVariable(nameVar, LocalizedTeamName(team.TeamNumber, state));
        }

        bool showTournamentName = tournamentMode && !mannVsMachine;

        RedTeamName.Visible = showTournamentName;
        BlueTeamName.Visible = showTournamentName;

        // With premade parties their leaders stand where the teams' emblems do; Mann vs. Machine has neither (:1046-1061).
        bool parties = state.ScoreboardPlayers is not null && state.Rules.HasPremadeParties;

        foreach ((string name, bool visible) in ((string, bool)[])
            [("LeaderAvatar", parties), ("LeaderAvatarBG", parties), ("TeamImage", !parties && !mannVsMachine)])
        {
            foreach (string team in (string[])["Red", "Blue"])
            {
                if (FindChildByName(team + name) is { } child)
                {
                    child.Visible = visible;
                }
            }
        }
    }

    /// <summary>`ShowPanel`'s reload (:415-421): the `.res` of the mode, loaded anew when that changes.</summary>
    /// <remarks>
    /// **Asked each frame, shown or not, and done at once**, where the engine asks as it opens the board: a `.res` makes panels that load theirs on the next
    /// pass, three deep here, so the first frame of an open board would be half laid out. One frame at 1,000 a second is not seen; a picture of that frame is.
    /// </remarks>
    /// <param name="state">The frame.</param>
    private void UpdateMode(HudState state)
    {
        if (_mannVsMachine == state.Rules.MannVsMachine || HudViewport.Of(this)?.Context is not { } context)
        {
            return;
        }

        _mannVsMachine = state.Rules.MannVsMachine;
        InvalidateLayout(reloadScheme: true);

        for (int pass = 0; pass < 3; pass++)
        {
            VguiLayout.SolveTraverse(this, context, forceApplySchemeSettings: true);
        }
    }

    /// <summary>`C_TFTeam::Get_Localized_Name` — <see cref="TfTeamNames.Localized"/>.</summary>
    private string LocalizedTeamName(int teamNumber, HudState state) => TfTeamNames.Localized(teamNumber, state, Find);

    // `ConstructString_safe`'s destination buffer size (:1013) — how many characters a formatted string may reach.
    private const int IdChars = 1024;

    /// <summary>`g_pVGuiLocalize->Find`: a leading '#' is skipped when there is one.</summary>
    private string? Find(string token) =>
        HudViewport.Of(this)?.Context?.Localize?.Invoke(token.StartsWith('#') ? token[1..] : token);

    /// <summary>`UpdatePlayerList` (:1244-1641): rebuilds both lists from this tick's scoreboard slots.</summary>
    /// <param name="players">Every scoreboard slot this tick.</param>
    /// <param name="names">`GetPlayerName` by entity index — the roster.</param>
    /// <param name="localPlayerIndex">`GetLocalPlayerIndex()`.</param>
    public void UpdatePlayerList(IReadOnlyList<SceneScoreboardPlayer>? players, IReadOnlyDictionary<int, string>? names, int localPlayerIndex)
    {
        PlayerListBlue.ClearSelection();
        PlayerListRed.ClearSelection();
        PlayerListBlue.ClearItems();
        PlayerListRed.ClearItems();

        foreach (SceneScoreboardPlayer player in players ?? [])
        {
            if (!player.Connected && !player.Valid)
            {
                continue;
            }

            VguiSectionedListPanel? list = player.Team switch
            {
                TeamBlue => PlayerListBlue,
                TeamRed => PlayerListRed,
                _ => null,
            };

            if (list is null)
            {
                continue;
            }

            string name = names is not null && names.TryGetValue(player.EntityIndex, out string? found) ? found : string.Empty;

            Dictionary<string, string> data = new(StringComparer.Ordinal)
            {
                ["playerIndex"] = player.EntityIndex.ToString(CultureInfo.InvariantCulture),
                ["name"] = name,

                // GetTotalScore (:1377), the scoreboard's own "score" column — not GetPlayerScore.
                ["score"] = player.TotalScore.ToString(CultureInfo.InvariantCulture),

                // Every listed slot is treated as fully connected — see remarks.
                ["connected"] = "2",
                ["ping"] = player.Ping.ToString(CultureInfo.InvariantCulture),
                ["class"] = (player.PlayerClass ?? 0).ToString(CultureInfo.InvariantCulture),

                // Placeholders for the image columns this port does not draw (see remarks).
                ["medal"] = "0",
                ["killstreak"] = string.Empty,
                ["killstreak_image"] = "0",
                ["dominating"] = "0",
                ["nemesis"] = "0",
            };

            int itemId = list.AddItem(0, data);

            // `g_PR->GetTeamColor( nTeam )` (:1545): `COLOR_RED`/`COLOR_BLUE` (shareddefs.h:565), set by
            // `C_TFPlayerResource` (c_tf_playerresource.cpp:61) — then the dead-player colour (:1548-1566): Valve's own
            // literals, changed by team and by whether this is the local player.
            (byte, byte, byte, byte) colour = player.Team == TeamRed ? ((byte)255, (byte)64, (byte)64, (byte)255) : ((byte)153, (byte)204, (byte)255, (byte)255);

            if (!player.Alive)
            {
                colour = player.Team switch
                {
                    TeamRed => player.EntityIndex == localPlayerIndex ? ((byte)182, (byte)75, (byte)75, (byte)255) : ((byte)135, (byte)83, (byte)83, (byte)255),
                    _ => player.EntityIndex == localPlayerIndex ? ((byte)123, (byte)153, (byte)187, (byte)255) : ((byte)81, (byte)97, (byte)129, (byte)255),
                };
            }

            list.SetItemFgColor(itemId, colour);
            list.SetItemBgColor(itemId, (0, 0, 0, 80));

            if (ScoreFontDefault is { } font)
            {
                list.SetItemFont(itemId, font);
            }

            if (player.EntityIndex == localPlayerIndex)
            {
                list.SetSelectedItem(itemId);
            }
        }
    }

    private static int GetInt(IReadOnlyDictionary<string, string>? data, string key) =>
        data is not null && data.TryGetValue(key, out string? value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)
            ? result
            : 0;
}
