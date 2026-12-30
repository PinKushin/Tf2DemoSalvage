using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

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
/// Avatars, which are Steam's, and the medal beside a name, a matchmaking rank's (`UpdateBadgePanels`): each cell is blank.
/// </description></item>
/// <item><description>
/// `MM_PlayerConnectionState_t` (looking-for-player, connecting, disconnected, :1302-1333, :1582-1619) — a
/// matchmaking notion a demo does not carry; every listed slot is treated as `connected == 2` here.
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
        PlayerListBlue.ImageList = PlayerListRed.ImageList = [.. Pictures(context.Scale(13))];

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

        list.AddColumnToSection(
            0, "ping", _pingAsText ? "#TF_Scoreboard_Ping" : string.Empty,
            SectionedListColumn.ColumnRight | (_pingAsText ? SectionedListColumn.None : SectionedListColumn.ColumnImage), ping);
    }

    /// <summary>`tf_scoreboard_ping_as_text` as the columns were last made for.</summary>
    private bool _pingAsText;

    /// <summary>The first of each kind in <see cref="Pictures"/>; the dead's follow the living's.</summary>
    private const int ImageDominated = 1, ImageNemesis = 3, ImageStreak = 5, ImageDominations = 7, ImageClass = 39, ImageClassAlternate = 57, ImagePing = 75;

    /// <summary>`SCOREBOARD_DOMINATION_ICONS` less the blank first, the classes, and `SCOREBOARD_PING_ICONS`.</summary>
    private const int DominationPictures = 16, Classes = 9, PingPictures = 6;

    /// <summary>`PING_LOW` and on, in `pszPingIcons`' order (:90-108).</summary>
    private static readonly string[] PingNames = ["low", "med", "high", "very_high", "bot_red", "bot_blue"];

    /// <summary>`TF_CLASS_RANDOM`, and `TF_CLASS_UNDEFINED`, a demo's that sends no choice.</summary>
    private const int ClassUnsent = 0, ClassRandom = 12;

    /// <summary>`m_pImageList` (:325-356), the blank one first.</summary>
    /// <param name="size">How wide and high each is.</param>
    private static IEnumerable<VguiBitmap> Pictures(int size)
    {
        string[] states = ["", "_d"];

        IEnumerable<string> names =
        [
            .. states.Select(static dead => "leaderboard_dominated" + dead), .. states.Select(static dead => "leaderboard_nemesis" + dead),
            .. states.Select(static dead => "scoreboard_streak" + dead),
            .. states.SelectMany(static dead => Enumerable.Range(1, DominationPictures).Select(
                number => string.Create(CultureInfo.InvariantCulture, $"leaderboard_dom{number}{dead}"))),
        ];

        return
        [
            TfHudMannVsMachineScoreboard.Picture(string.Empty, 0), .. names.Select(name => TfHudMannVsMachineScoreboard.Picture("../hud/" + name, size)),
            .. TfHudMannVsMachineScoreboard.ClassImages(size, alternate: false), .. TfHudMannVsMachineScoreboard.ClassImages(size, alternate: true),
            .. states.SelectMany(dead => PingNames.Select(name => TfHudMannVsMachineScoreboard.Picture($"../hud/scoreboard_ping_{name}{dead}", size))),
        ];
    }

    /// <summary>The "ping" cell (:1398-1451): a bot's own picture or word, or one of four by how long it takes.</summary>
    private static string PingOf(SceneScoreboardPlayer player, bool bot, bool asText)
    {
        if (!bot && player.Ping < 1)
        {
            return asText ? string.Empty : "0";
        }

        if (asText)
        {
            return bot ? "#TF_Scoreboard_Bot" : Text(player.Ping);
        }

        int picture = (bot, player.Team, player.Ping) switch
        {
            (true, TeamRed, _) => 4,
            (true, _, _) => 5,
            (_, _, < 125) => 0,
            (_, _, < 200) => 1,
            (_, _, < 275) => 2,
            _ => 3,
        };

        return Text(ImagePing + picture + (player.Alive ? 0 : PingPictures));
    }

    /// <summary>The "class" cell (:1468-1505): a dead recorder's is the class he will be next, unless that is left to chance.</summary>
    private static int ClassPicture(HudState state, SceneScoreboardPlayer player, bool alive)
    {
        int playerClass = !alive && player.EntityIndex == state.LocalIndex && state.DesiredPlayerClass is not (ClassUnsent or ClassRandom)
            ? state.DesiredPlayerClass
            : player.PlayerClass ?? 0;

        if (!player.Connected || playerClass is < 1 or > Classes)
        {
            return 0;
        }

        return (state.ConVars.GetBool("tf_scoreboard_alt_class_icons") ? ImageClassAlternate : ImageClass) + playerClass - 1 + (alive ? 0 : Classes);
    }

    /// <summary>The "nemesis" cell (:1507-1519), of the recorder's enemies alone: who dominates him, or else whom he dominates.</summary>
    private static int NemesisPicture(HudState state, int index, bool alive)
    {
        if (state.Player(state.LocalIndex) is not { } local)
        {
            return 0;
        }

        int dead = alive ? 0 : 1;

        if (local.IsDominatedBy(index))
        {
            return ImageNemesis + dead;
        }

        return local.Dominates(index) ? ImageDominated + dead : 0;
    }

    /// <summary>`AreEnemyTeams` (:1067).</summary>
    private static bool AreEnemies(int? one, int two) => (one, two) is (TeamRed, TeamBlue) or (TeamBlue, TeamRed);

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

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
    /// <param name="state">The frame.</param>
    public void UpdatePlayerList(HudState state)
    {
        int localPlayerIndex = state.LocalIndex;

        // `cc_scoreboard_convar_changed` (:71-78): `Reset`, which makes the columns anew.
        if (_pingAsText != state.ConVars.GetBool("tf_scoreboard_ping_as_text"))
        {
            _pingAsText = !_pingAsText;
            InitPlayerList(PlayerListBlue);
            InitPlayerList(PlayerListRed);
        }

        PlayerListBlue.ClearSelection();
        PlayerListRed.ClearSelection();
        PlayerListBlue.ClearItems();
        PlayerListRed.ClearItems();

        // SourceTV's own client is a spectator, and a coach is of his student's team.
        int? student = state.Coaching ? state.Player(state.Student)?.Team : null;
        int localTeam = state.IsHltv ? SceneTeams.Spectator : student ?? state.Team;

        foreach (SceneScoreboardPlayer player in state.ScoreboardPlayers ?? [])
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

            // "Limit based on the number of images we have" (:1335-1371).
            int dominations = Math.Clamp(player.ActiveDominations, 0, DominationPictures);
            int resourceDead = player.Alive ? 0 : 1;
            ScenePlayer? entity = state.Player(player.EntityIndex);

            // `pTFPlayer->GetActiveTFWeapon()` (:1382). Of one this frame does not have, as a dormant one, TF2 still holds the weapon.
            int streak = entity is { ActiveWeapon: null } ? 0 : player.KillStreak;

            // What the class, the nemesis and the row's color go by, a feigning spy dead among them (:1453-1465).
            bool alive = TfTeamStatusPlayerPanel.LifeState(state, entity, player.PlayerClass ?? 0, player.Alive).Alive;
            bool enemy = AreEnemies(player.Team, localTeam) || localTeam == SceneTeams.Unassigned;

            Dictionary<string, string> data = new(StringComparer.Ordinal)
            {
                ["playerIndex"] = Text(player.EntityIndex),
                ["name"] = state.Names?.GetValueOrDefault(player.EntityIndex) ?? string.Empty,

                // GetTotalScore (:1377), the scoreboard's own "score" column — not GetPlayerScore.
                ["score"] = Text(player.TotalScore),

                // Every listed slot is treated as fully connected — see remarks.
                ["connected"] = "2",
                ["ping"] = PingOf(player, state.IsFakePlayer(player.EntityIndex), _pingAsText),
                ["class"] = Text(enemy ? 0 : ClassPicture(state, player, alive)),
                ["medal"] = "0",
                ["killstreak"] = streak != 0 ? Text(streak) : string.Empty,
                ["killstreak_image"] = Text(streak != 0 ? ImageStreak + resourceDead : 0),
                ["dominating"] = Text(dominations > 0 ? ImageDominations + dominations - 1 + (resourceDead * DominationPictures) : 0),
                ["nemesis"] = Text(enemy ? NemesisPicture(state, player.EntityIndex, alive) : 0),
            };

            int itemId = list.AddItem(0, data);

            // `g_PR->GetTeamColor( nTeam )` (:1545): `COLOR_RED`/`COLOR_BLUE` (shareddefs.h:565), set by
            // `C_TFPlayerResource` (c_tf_playerresource.cpp:61) — then the dead-player colour (:1548-1566): Valve's own
            // literals, changed by team and by whether this is the local player.
            (byte, byte, byte, byte) colour = player.Team == TeamRed ? ((byte)255, (byte)64, (byte)64, (byte)255) : ((byte)153, (byte)204, (byte)255, (byte)255);

            if (!alive)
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
