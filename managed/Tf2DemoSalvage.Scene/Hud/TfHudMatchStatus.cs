using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFHudMatchStatus` (game/client/tf/tf_hud_match_status.cpp): the match HUD, which carries the round timer.</summary>
/// <remarks>
/// Hidden by `HIDEHUD_MISCSTATUS | HIDEHUD_MATCH_STATUS`, drawn regardless during the match summary. `OnThink` (:434) keeps
/// the time panel on the timer the objective resource names — or the one it already shows while that is still enabled
/// and in the HUD — and shows it outside freeze cam, outside KOTH (whose timers are their own element) unless waiting for
/// players, and not during the match summary. `tf_use_match_hud` (1) and not Mann vs. Machine loads its `.res` with
/// `if_match`.
/// The match doors and the round sign are <see cref="VguiModelPanel"/>s driven by the countdown, the round start and the
/// match summary, with the doors' team lists and names. **Not modelled:** team status; the Steam avatars' pictures; and the
/// rank-up message, whose rating is the local player's GC shared-object cache (`YieldingGetPlayerRatingDataBySteamID`,
/// tf_rating_data.cpp:22-41) — Steam's GC, never in a demo — so it is never set; `if_large`, which
/// needs the match group's size; the freeze-cam screenshot test; and an open viewport panel. The round counter is its own
/// panel, <see cref="TfRoundCounterPanel"/> — see its remarks for what it leaves out.
/// </remarks>
public sealed class TfHudMatchStatus : VguiEditablePanel, IHudElement
{
    /// <summary>`m_bUseMatchHUD`, false until a think (:272).</summary>
    private bool _useMatchHud;

    /// <summary>`m_eMatchGroupSettings`, `k_eTFMatchGroup_Invalid` until a think (:273).</summary>
    private int _matchGroupSettings = -1;

    /// <summary>`CTFHudMatchStatus( "HudMatchStatus" )` (:268): parented to the viewport, its panels made up front.</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="mdlCache">The models the two model panels draw.</param>
    public TfHudMatchStatus(VguiPanel viewport, IMdlCache mdlCache)
        : base(viewport, "HudMatchStatus")
    {
        MatchStartModelPanel = new VguiModelPanel(this, "MatchDoors", mdlCache);
        RoundCounter = new TfRoundCounterPanel(this);
        TimePanel = new TfHudTimeStatus(this, "ObjectiveStatusTimePanel") { UseMatchHud = false };
        RoundSignModel = new VguiModelPanel(this, "RoundSignModel", mdlCache);
        TeamStatus = new TfTeamStatus(this);

        // (:287-298). The leader avatars are `CAvatarImagePanel`s, whose picture Steam serves; the demo carries no image.
        BlueTeamPanel = new VguiEditablePanel(this, "BlueTeamPanel");
        PlayerListBlue = new VguiSectionedListPanel(BlueTeamPanel, "BluePlayerList");
        BlueLeaderAvatarImage = new VguiAvatarImagePanel(BlueTeamPanel, "BlueLeaderAvatar");
        BlueLeaderAvatarBg = new VguiEditablePanel(BlueTeamPanel, "BlueLeaderAvatarBG");
        BlueTeamImage = new VguiImagePanel(BlueTeamPanel, "BlueTeamImage");
        BlueTeamName = new TfExLabel(BlueTeamPanel, "BlueTeamLabel");
        RedTeamPanel = new VguiEditablePanel(this, "RedTeamPanel");
        PlayerListRed = new VguiSectionedListPanel(RedTeamPanel, "RedPlayerList");
        RedLeaderAvatarImage = new VguiAvatarImagePanel(RedTeamPanel, "RedLeaderAvatar");
        RedLeaderAvatarBg = new VguiEditablePanel(RedTeamPanel, "RedLeaderAvatarBG");
        RedTeamImage = new VguiImagePanel(RedTeamPanel, "RedTeamImage");
        RedTeamName = new TfExLabel(RedTeamPanel, "RedTeamLabel");

        // tf_hud_match_status.h:128-131.
        DeclareAnimationVar("avatar_width", VguiPanelVarType.Whole, "34");
        DeclareAnimationVar("spacer", VguiPanelVarType.ProportionalInt, "5");
        DeclareAnimationVar("name_width", VguiPanelVarType.ProportionalInt, "136");
        DeclareAnimationVar("horiz_inset", VguiPanelVarType.ProportionalInt, "4");
    }

    /// <summary>`m_pBlueTeamPanel`.</summary>
    public VguiEditablePanel BlueTeamPanel { get; }

    /// <summary>`m_pPlayerListBlue`.</summary>
    public VguiSectionedListPanel PlayerListBlue { get; }

    /// <summary>`m_pBlueLeaderAvatarImage`.</summary>
    public VguiAvatarImagePanel BlueLeaderAvatarImage { get; }

    /// <summary>`m_pBlueLeaderAvatarBG`.</summary>
    public VguiEditablePanel BlueLeaderAvatarBg { get; }

    /// <summary>`m_pBlueTeamImage`.</summary>
    public VguiImagePanel BlueTeamImage { get; }

    /// <summary>`m_pBlueTeamName`.</summary>
    public TfExLabel BlueTeamName { get; }

    /// <summary>`m_pRedTeamPanel`.</summary>
    public VguiEditablePanel RedTeamPanel { get; }

    /// <summary>`m_pPlayerListRed`.</summary>
    public VguiSectionedListPanel PlayerListRed { get; }

    /// <summary>`m_pRedLeaderAvatarImage`.</summary>
    public VguiAvatarImagePanel RedLeaderAvatarImage { get; }

    /// <summary>`m_pRedLeaderAvatarBG`.</summary>
    public VguiEditablePanel RedLeaderAvatarBg { get; }

    /// <summary>`m_pRedTeamImage`.</summary>
    public VguiImagePanel RedTeamImage { get; }

    /// <summary>`m_pRedTeamName`.</summary>
    public TfExLabel RedTeamName { get; }

    /// <summary>`g_PR->GetTeamColor` for TF (c_tf_playerresource.cpp:59-62): `COLOR_RED`, `COLOR_BLUE` (shareddefs.h:565-566).</summary>
    /// <param name="team">The team.</param>
    /// <returns>Its colour; `COLOR_TF_SPECTATOR` teams are never listed here.</returns>
    public static (byte, byte, byte, byte) TeamColor(int team) => team == TeamBlue ? Blue : Red;

    private static readonly (byte, byte, byte, byte) Red = (255, 64, 64, 255);
    private static readonly (byte, byte, byte, byte) Blue = (153, 204, 255, 255);

    private VguiFontAmalgam? _playerListFont;

    /// <summary>The layout this element loads, whose model panels name the doors' and the round sign's models.</summary>
    public const string ResFile = "resource/UI/HudMatchStatus.res";

    /// <summary>`m_pMatchStartModelPanel`: the versus doors.</summary>
    public VguiModelPanel MatchStartModelPanel { get; }

    /// <summary>`m_pRoundSignModel`: the round banner.</summary>
    public VguiModelPanel RoundSignModel { get; }

    /// <summary>Plays a `game_sounds.txt` script — the match-start sound (:718).</summary>
    public HudSoundEmitter? SoundEmitter { get; set; }

    /// <summary>`m_pRoundCounter`.</summary>
    public TfRoundCounterPanel RoundCounter { get; }

    /// <summary>`m_pTimePanel`.</summary>
    public TfHudTimeStatus TimePanel { get; }

    /// <summary>`m_pTeamStatus` (:285).</summary>
    public TfTeamStatus TeamStatus { get; }

    /// <inheritdoc/>
    public override string ClassName => "CTFHudMatchStatus";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus | HudVisibility.HideMatchStatus;

    /// <summary>`ShouldUseMatchHUD()` (:43): `tf_use_match_hud`, never in Mann vs. Machine.</summary>
    /// <param name="state">The game state.</param>
    public static bool ShouldUseMatchHud(HudState state) =>
        !state.Rules.MannVsMachine && state.ConVars.GetBool("tf_use_match_hud");

    /// <summary>`CTFHudMatchStatus::ShouldDraw` (:417): always during the match summary, else `CHudElement`'s.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => state.Rules.ShowMatchSummary || !HudVisibility.IsHidden(state, HiddenBits);

    /// <summary>`Reset` (:323): the timer's and the teams'. Its `SetPanelsVisible` is each layout's here, and the mode it asks reloads the scheme when it changes.</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    public void Reset(float curTime)
    {
        TimePanel.Reset(curTime);
        TeamStatus.Reset();
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);

        HudState state = HudViewport.Of(this)?.State ?? default;

        bool useMatchHud = ShouldUseMatchHud(state);

        TimePanel.UseMatchHud = useMatchHud && _useMatchHud;
        RoundCounter.UseMatchHud = useMatchHud;

        LoadControlSettings(ResFile, context, useMatchHud ? ["if_match"] : null);

        // (:386-395): the lists made again, the "Default" font proportional, and filled.
        InitPlayerList(PlayerListBlue);
        InitPlayerList(PlayerListRed);
        _playerListFont = context.GetFont("Default", proportional: true);
        UpdatePlayerList(state);
        UpdateTeamInfo(state);
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:397) → `SetPanelsVisible` (:343), after the `.res`, which shows the counter to every mode (B1234).</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();
        RoundCounter.Visible = ShouldUseMatchHud(HudViewport.Of(this)?.State ?? default);
    }

    private const int TeamRed = 2;
    private const int TeamBlue = 3;

    /// <summary>`TFPlayerSortFunc` (:759): "score" — which `UpdatePlayerList` never sets — then the higher player index.</summary>
    /// <param name="list">The list.</param>
    /// <param name="itemId1">The item placed.</param>
    /// <param name="itemId2">The item compared against.</param>
    /// <returns>Whether the first sorts before the second.</returns>
    public static bool PlayerSortFunc(VguiSectionedListPanel list, int itemId1, int itemId2)
    {
        ArgumentNullException.ThrowIfNull(list);

        int Int(int item, string key) =>
            list.GetItemData(item)?.GetValueOrDefault(key) is { } value ? PanelLayout.Atoi(value) : 0;

        int score1 = Int(itemId1, "score");
        int score2 = Int(itemId2, "score");

        if (score1 != score2)
        {
            return score1 > score2;
        }

        // "if score is the same, use player index to get deterministic sort".
        return Int(itemId1, "playerIndex") > Int(itemId2, "playerIndex");
    }

    /// <summary>`InitPlayerList` (:782): one always-visible section of avatar, spacer and a name column filling the rest.</summary>
    private void InitPlayerList(VguiSectionedListPanel list)
    {
        const int ColumnDataIndent = 6; // SectionedListPanel::COLUMN_DATA_INDENT

        list.ClearItems();
        list.RemoveAllSections();
        list.AddSection(0, "Players", PlayerSortFunc);
        list.SetSectionAlwaysVisible(0, true);
        list.SetSectionDrawDividerBar(0, false);

        int avatarWidth = GetInt("avatar_width");
        int spacerWidth = GetInt("spacer");
        int nameWidth = GetInt("name_width");

        list.AddColumnToSection(0, "avatar", string.Empty, SectionedListColumn.ColumnImage | SectionedListColumn.ColumnRight, avatarWidth);
        list.AddColumnToSection(0, "spacer", string.Empty, SectionedListColumn.None, spacerWidth);

        // "the player avatar is always a fixed size, so as we change resolutions we need to vary the size of the name column".
        int extraSpace = list.Wide - avatarWidth - spacerWidth - nameWidth - (2 * ColumnDataIndent);

        list.AddColumnToSection(0, "name", string.Empty, SectionedListColumn.None, nameWidth + extraSpace);
    }

    /// <summary>`UpdatePlayerList` (:805): every connected RED and BLU slot of the player resource, in its team's list.</summary>
    /// <param name="state">The frame.</param>
    /// <remarks>
    /// `UpdatePlayerAvatar` (:859) gives a row its Steam avatar's image index; the picture is Steam's, and no image draws in a
    /// list cell here, so no "avatar" is set.
    /// </remarks>
    public void UpdatePlayerList(HudState state)
    {
        PlayerListRed.ClearItems();
        PlayerListBlue.ClearItems();

        // `if ( !g_TF_PR ) return;`
        if (state.ScoreboardPlayers is not { } resource)
        {
            return;
        }

        foreach (SceneScoreboardPlayer slot in resource.OrderBy(slot => slot.EntityIndex))
        {
            if (!slot.Connected)
            {
                continue;
            }

            VguiSectionedListPanel? list = slot.Team switch
            {
                TeamBlue => PlayerListBlue,
                TeamRed => PlayerListRed,
                _ => null,
            };

            if (list is null)
            {
                continue;
            }

            int itemId = list.AddItem(0, new Dictionary<string, string>
            {
                ["playerIndex"] = slot.EntityIndex.ToString(CultureInfo.InvariantCulture),
                ["name"] = state.Names?.GetValueOrDefault(slot.EntityIndex) ?? string.Empty,
            });

            list.SetItemFgColor(itemId, TeamColor(slot.Team ?? 0));
            list.SetItemBgColor(itemId, (120, 120, 120, 80));
            list.SetItemBgHorizFillInset(itemId, GetInt("horiz_inset"));

            if (_playerListFont is { } font)
            {
                list.SetItemFont(itemId, font);
            }
        }

        PlayerListRed.SetSectionFgColor(0, TeamColor(TeamRed));
        PlayerListBlue.SetSectionFgColor(0, TeamColor(TeamBlue));
    }

    /// <summary>`UpdateTeamInfo` (:900): each team panel's name, and the party leaders' avatars when both sides are premade.</summary>
    /// <param name="state">The frame.</param>
    public void UpdateTeamInfo(HudState state)
    {
        foreach (SceneTeam team in state.Teams ?? [])
        {
            (string variable, VguiEditablePanel? panel) = team.TeamNumber switch
            {
                TeamRed => ("redteamname", RedTeamPanel),
                TeamBlue => ("blueteamname", BlueTeamPanel),
                _ => (string.Empty, (VguiEditablePanel?)null),
            };

            panel?.SetDialogVariable(variable, TfTeamNames.Localized(team.TeamNumber, state, Find));
        }

        bool showAvatars = state.ScoreboardPlayers is not null && state.Rules.HasPremadeParties;

        RedLeaderAvatarImage.Visible = showAvatars;
        RedLeaderAvatarBg.Visible = showAvatars;
        RedTeamName.Visible = showAvatars;
        RedTeamImage.Visible = !showAvatars;

        BlueLeaderAvatarImage.Visible = showAvatars;
        BlueLeaderAvatarBg.Visible = showAvatars;
        BlueTeamName.Visible = showAvatars;
        BlueTeamImage.Visible = !showAvatars;
    }

    private string? Find(string token) =>
        HudViewport.Of(this)?.Context?.Localize?.Invoke(token.StartsWith('#') ? token[1..] : token);

    /// <inheritdoc/>
    protected override void OnThink()
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        HudState state = viewport.State;

        // `OnThink` (tf_hud_match_status.cpp:434-465): a different choice or a different match group reloads the scheme, and the KOTH
        // element with it. `m_bUseMatchHUD` starts false (:272), so with the cvar's default the first think flips it, and that reload is
        // how the time panel gets `if_match`, which its own `ApplySchemeSettings` asks for only `if ( TFGameRules() )`
        // (tf_time_panel.cpp:626). Its parent has its size by then, so `wide "p1"` reads the parent's width, where the first pass,
        // children first, would read the default of 64 (B709).
        bool useMatchHud = ShouldUseMatchHud(state);

        if (useMatchHud != _useMatchHud || state.Rules.MatchGroup != _matchGroupSettings)
        {
            _useMatchHud = useMatchHud;
            _matchGroupSettings = state.Rules.MatchGroup;
            TimePanel.UseMatchHud = useMatchHud;
            InvalidateLayout(reloadScheme: true);
            Parent?.FindChildByName(TfHudKothTimeStatus.ElementName)?.InvalidateLayout(reloadScheme: true);
        }

        bool display = state.ObserverMode != ObserverModes.FreezeCam;

        // `IsInTournamentMode() && IsInWaitingForPlayers()` (:474); the former is `mp_tournament.GetBool()`
        // (teamplayroundbased_gamerules.cpp:3488).
        if (state.ConVars.GetBool("mp_tournament") && state.Rules.WaitingForPlayers)
        {
            display = false;
        }

        if (display)
        {
            // "is the time panel still pointing at an active timer?"
            if (state.RoundTimer(TimePanel.TimerIndex) is { Disabled: false, ShowInHud: true })
            {
                display = true;
            }
            else
            {
                int active = state.Rules.TimerToShowInHud;

                display = active != 0 && state.RoundTimer(active) is not null;
                TimePanel.SetTimerIndex(active);
            }
        }

        if (display && !state.Rules.ShowMatchSummary)
        {
            TimePanel.Visible = !state.Rules.Koth || state.Rules.WaitingForPlayers;
        }
        else
        {
            TimePanel.Visible = false;
        }
    }

    /// <summary>The events `CTFHudMatchStatus`'s constructor listens for (:303-305).</summary>
    public static IReadOnlySet<string> ListensFor { get; } =
        new HashSet<string>(["teamplay_round_start", "restart_timer_time", "show_match_summary"], StringComparer.Ordinal);

    /// <summary>`FireGameEvent` (:547).</summary>
    /// <param name="fired">The event.</param>
    public void HandleGameEvent(HudGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (!ShouldUseMatchHud(HudViewport.Of(this)?.State ?? default))
        {
            return;
        }

        SceneGameRules rules = fired.Rules;

        switch (fired.Event.Name)
        {
            case "teamplay_round_start":
                // "Drop the round sign right when the match starts on rounds > 1".
                if (rules.RoundsPlayed > 0)
                {
                    ShowRoundSign(rules);
                }

                break;

            case "restart_timer_time":
                HandleCountdown(fired.Event.GetInt("time"), rules);
                break;

            case "show_match_summary":
                ShowMatchSummary(rules);
                break;

            default:
                break;
        }
    }

    /// <summary>`show_match_summary` (:564-612): the team panels hidden, the doors refreshed and shut.</summary>
    private void ShowMatchSummary(SceneGameRules rules)
    {
        BlueTeamPanel.Visible = false;
        RedTeamPanel.Visible = false;

        if (TfMatchGroupDescription.For(rules.MatchGroup) is not { } description)
        {
            return;
        }

        // "FIX: Refresh versus doors so late-joiners do not see the wrong skin".
        if (description.RoundDoor is { } door)
        {
            SetDoors(door);
        }

        if (description.UsesPostRoundDoors)
        {
            HudViewport.Of(this)?.Animations?.StartAnimationSequence(
                this,
                rules.MapHasMatchSummaryStage && description.UseMatchSummaryStage
                    ? "HudMatchStatus_ShowMatchWinDoors"
                    : "HudMatchStatus_ShowMatchWinDoors_NoOpen");
        }
    }

    /// <summary>`HandleCountdown` (:615).</summary>
    /// <param name="time">`event->GetInt( "time" )`: seconds left on the restart countdown.</param>
    /// <param name="rules">The game rules at the event.</param>
    private void HandleCountdown(int time, SceneGameRules rules)
    {
        SetDialogVariable("countdown", time);

        switch (time)
        {
            case 2:
                // "Drop the round sign with 2 seconds to go on the 1st round".
                if (rules.RoundsPlayed == 0)
                {
                    ShowRoundSign(rules);
                }

                break;

            case 10:
                if (rules.RoundsPlayed == 0)
                {
                    ShowMatchStartDoors(rules);
                }
                else
                {
                    HudViewport.Of(this)?.Animations?.StartAnimationSequence(this, "HudMatchStatus_ShowCountdown");
                }

                break;

            default:
                break;
        }
    }

    /// <summary>`ShowMatchStartDoors` (:646).</summary>
    /// <remarks>
    /// The rank-up message (:677-709) needs the local player's GC rating, which playback never has — so with sticky ranks the
    /// labels are shown and no message is set. The team lists (:657-658) and the class menus (:712-713) are not ported.
    /// </remarks>
    private void ShowMatchStartDoors(SceneGameRules rules)
    {
        if (TfMatchGroupDescription.For(rules.MatchGroup) is not { RoundDoor: { } door } description)
        {
            return;
        }

        HudState state = HudViewport.Of(this)?.State ?? default;

        UpdatePlayerList(state);
        UpdateTeamInfo(state);
        SetDoors(door);
        HudViewport.Of(this)?.Animations?.StartAnimationSequence(this, "HudMatchStatus_ShowMatchStartDoors");

        SetControlVisible("RankUpLabel", description.UsesStickyRanks);
        SetControlVisible("RankUpShadowLabel", description.UsesStickyRanks);

        if (description.MatchStartSound is { } sound)
        {
            SoundEmitter?.Invoke(sound);
        }
    }

    /// <summary>The doors' model, logo bodygroup and skin (:660-667).</summary>
    private void SetDoors((int Skin, int LogoBodyGroup) door)
    {
        if (!MatchStartModelPanel.HasModel)
        {
            MatchStartModelPanel.UpdateModel();
        }

        MatchStartModelPanel.SetBodyGroup("logos", door.LogoBodyGroup);
        MatchStartModelPanel.UpdateModel();
        MatchStartModelPanel.SetSkin(door.Skin);
    }

    /// <summary>`ShowRoundSign` (:726).</summary>
    private void ShowRoundSign(SceneGameRules rules)
    {
        if (RoundSignModel.ModelInfo is not { } info
            || TfMatchGroupDescription.For(rules.MatchGroup)?.RoundStartBanner is not { } banner)
        {
            return;
        }

        (int skin, int bodyGroup) = banner(rules.RoundsPlayed);

        if (!RoundSignModel.HasModel)
        {
            RoundSignModel.UpdateModel();
        }

        // "Change the skin and bodygroup to be correct for the mode and round", then "Make the model actually update".
        RoundSignModel.SetBodyGroup("logos", bodyGroup);
        info.Skin = skin;
        RoundSignModel.SetPanelDirty();
        RoundSignModel.UpdateModel();

        // "Play the sign drop anim".
        HudViewport.Of(this)?.Animations?.StartAnimationSequence(this, "HudTournament_ShowRoundSign");
    }

    /// <summary>`SetControlVisible( name, visible, bRecurseDown = true )`.</summary>
    private void SetControlVisible(string name, bool visible)
    {
        if (FindChildByName(name, recurseDown: true) is { } control)
        {
            control.Visible = visible;
        }
    }
}

/// <summary>`CTFHudTimeStatus` (game/client/tf/tf_time_panel.cpp:290): the round timer — its clock, dial and state labels.</summary>
/// <remarks>
/// `ApplySchemeSettings` (:622) loads `resource/UI/HudObjectiveTimePanel.res` (`if_match` under the match HUD) and the team
/// background. `OnThink` (:674), every tenth of a second: the time left — or passed, for a timer that counts up — as
/// `m:ss`, and the dial's share of the time gone. `SetExtraTimePanels` (:440) shows setup, waiting for players, overtime
/// and sudden death, and hides everything for a stopwatch. `teamplay_timer_time_added` for this timer rises and fades as
/// `+m:ss` in `Paint` (:839).
/// **Not modelled:** the server time limit label, off with `tf_hud_show_servertimelimit`'s 0; the arena player count's
/// offset; and the `TimerFlash` a timer's unpausing starts from its receive proxy.
/// </remarks>
public sealed class TfHudTimeStatus : VguiEditablePanel
{
    /// <summary>`NUM_TIMER_DELTA_ITEMS` (tf_time_panel.h:57): how many `+m:ss` items float at once (B466).</summary>
    private const int NumTimerDeltaItems = 10;
    private const int TeamRed = 2;

    private readonly (float DieTime, int Amount)[] _deltas = new (float, int)[NumTimerDeltaItems];
    private int _deltaHead;
    private float _nextThink;
    private float _lastCurTime;
    private bool _kothMode;
    private bool _cachedOvertime;
    private int? _team;
    private TfProgressBar? _progressBar;
    private VguiLabel? _overtimeLabel;
    private VguiPanel? _overtimeBg;
    private VguiLabel? _suddenDeathLabel;
    private VguiPanel? _suddenDeathBg;
    private VguiLabel? _waitingLabel;
    private VguiPanel? _waitingBg;
    private VguiLabel? _setupLabel;
    private VguiPanel? _setupBg;
    private VguiScalableImagePanel? _timerBg;
    private VguiPanel? _serverTimeLabel;
    private VguiPanel? _serverTimeBg;

    /// <summary>`CTFHudTimeStatus( parent, name )`: its value label, and its panel variables (tf_time_panel.h:125).</summary>
    /// <param name="parent">The parent.</param>
    /// <param name="name">The panel's name.</param>
    public TfHudTimeStatus(VguiPanel? parent, string? name)
        : base(parent, name)
    {
        TimeValue = new TfExLabel(this, "TimePanelValue");
        DeclareAnimationVar("delta_item_start_y", VguiPanelVarType.ProportionalFloat, "100");
        DeclareAnimationVar("delta_item_end_y", VguiPanelVarType.ProportionalFloat, "0");
        DeclareAnimationVar("delta_item_x", VguiPanelVarType.ProportionalFloat, "0");
        DeclareAnimationVar("PositiveColor", VguiPanelVarType.Color, "0 255 0 255");
        DeclareAnimationVar("NegativeColor", VguiPanelVarType.Color, "255 0 0 255");
        DeclareAnimationVar("delta_lifetime", VguiPanelVarType.Real, "2.0");
        DeclareAnimationVar("delta_item_font", VguiPanelVarType.Font, "Default");
    }

    /// <summary>`m_pTimeValue`.</summary>
    public TfExLabel TimeValue { get; }

    /// <summary>The events the constructor listens for (:320); `localplayer_changeteam` is the team change `OnThink` sees.</summary>
    public static IReadOnlySet<string> ListensFor { get; } =
        new HashSet<string>(["teamplay_update_timer", "teamplay_timer_time_added", "localplayer_changeteam"], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ClassName => "CTFHudTimeStatus";

    /// <summary>`m_iTimerIndex`: the timer shown, 0 for none. Written by <see cref="SetTimerIndex"/>, and directly only by `ApplySchemeSettings`.</summary>
    public int TimerIndex { get; private set; }

    /// <summary>`SetTimerIndex` (tf_time_panel.h:77): the index, negative clamped to 0, then `SetExtraTimePanels` (B467).</summary>
    /// <param name="index">The timer's entity index.</param>
    /// <remarks>
    /// **Every caller's assignment re-runs `SetExtraTimePanels`**, so a panel pointed at a timer in setup shows the setup
    /// label that think rather than at the next `teamplay_update_timer`. This was a plain property, and the labels waited.
    /// </remarks>
    public void SetTimerIndex(int index)
    {
        TimerIndex = index >= 0 ? index : 0;
        SetExtraTimePanels(HudViewport.Of(this)?.State ?? default);
    }

    /// <summary>How many deltas are kept, for a test.</summary>
    internal int Added => Array.FindAll(_deltas, static delta => delta.DieTime > 0f).Length;

    /// <summary>`Reset` (tf_time_panel.cpp:607): no timer and no delta, and a think in 0.05 s.</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    public void Reset(float curTime)
    {
        _nextThink = curTime + 0.05f;
        TimerIndex = 0;
        _deltaHead = 0;
        Array.Clear(_deltas);
    }

    /// <summary>`ShouldUseMatchHUD()`, as the parent decided it.</summary>
    public bool UseMatchHud { get; set; } = true;

    /// <summary>`m_nTeam` (`SetTeam`): whose timer this is in KOTH — RED's panel is RED, every other `TEAM_UNASSIGNED`.</summary>
    public int Team { get; set; }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudObjectiveTimePanel.res", context, UseMatchHud ? ["if_match"] : null);

        _progressBar = FindChildByName("TimePanelProgressBar") as TfProgressBar;
        _overtimeLabel = FindChildByName("OvertimeLabel") as VguiLabel;
        _overtimeBg = FindChildByName("OvertimeBG");
        _suddenDeathLabel = FindChildByName("SuddenDeathLabel") as VguiLabel;
        _suddenDeathBg = FindChildByName("SuddenDeathBG");
        _waitingLabel = FindChildByName("WaitingForPlayersLabel") as VguiLabel;
        _waitingBg = FindChildByName("WaitingForPlayersBG");
        _setupLabel = FindChildByName("SetupLabel") as VguiLabel;
        _setupBg = FindChildByName("SetupBG");
        _timerBg = FindChildByName("TimePanelBG") as VguiScalableImagePanel;

        HudState state = HudViewport.Of(this)?.State ?? default;

        SetTeamBackground(state);
        _serverTimeLabel = FindChildByName("ServerTimeLimitLabel");
        _serverTimeBg = FindChildByName("ServerTimeLimitLabelBG");
        _nextThink = 0f;
        TimerIndex = 0;
        SetExtraTimePanels(state);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`FireGameEvent` (:361).</summary>
    /// <param name="fired">The event.</param>
    public void HandleGameEvent(HudGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        HudState state = HudViewport.Of(this)?.State ?? default;

        switch (fired.Event.Name)
        {
            case "teamplay_update_timer":
                if (state.Rules.Koth)
                {
                    InvalidateLayout(reloadScheme: true);
                }

                SetExtraTimePanels(state);
                break;
            case "teamplay_timer_time_added":
                SetTimeAdded(fired.Event.GetInt("timer", -1), fired.Event.GetInt("seconds_added"), fired.CurTime, state.HasLocalPlayer);
                break;
            default:
                break;
        }
    }

    /// <inheritdoc/>
    protected override void OnThink()
    {
        HudState state = HudViewport.Of(this)?.State ?? default;

        // `localplayer_changeteam`.
        if (state.Team != _team)
        {
            _team = state.Team;
            SetTeamBackground(state);
        }

        // A seek moves the clock back; the throttle starts again from there. Told by the run clock (B880 review 15, item 3).
        if (state.SeekClock < _lastCurTime)
        {
            _nextThink = 0f;
        }

        _lastCurTime = state.SeekClock;

        if (_nextThink >= state.CurTime)
        {
            return;
        }

        // :678 reads the timer before :685's reload, which zeroes `m_iTimerIndex` in `ApplySchemeSettings` at once.
        SceneRoundTimer? roundTimer = state.RoundTimer(TimerIndex);

        if (_kothMode != state.Rules.Koth)
        {
            _kothMode = state.Rules.Koth;
            InvalidateLayout(reloadScheme: true);
        }

        if (roundTimer is { } timer)
        {
            int totalTime = timer.TimerMaxLength;
            int timeRemaining = (int)timer.TimeRemainingAt(state.ServerTime);
            int timeToDisplay = timer.ShowTimeRemaining ? timeRemaining : totalTime - timeRemaining;

            if (TimeValue.Visible)
            {
                if (timeToDisplay <= 0 && state.Rules.Koth)
                {
                    SetExtraTimePanels(state);
                }

                int shown = Math.Max(timeToDisplay, 0);

                TimeValue.SetText(string.Create(CultureInfo.InvariantCulture, $"{shown / 60}:{shown % 60:00}"), null);
            }

            if (_progressBar is { Visible: true } bar)
            {
                bar.Percentage = totalTime == 0 ? 0f : ((float)totalTime - timeRemaining) / totalTime;
            }

            // "Optional display of mp_timelimit on HUD" (tf_time_panel.cpp:741).
            if (_serverTimeLabel is not null && _serverTimeBg is not null)
            {
                int serverTimeLimit = state.ConVars.GetInt("mp_timelimit") * 60;
                bool display = state.ConVars.GetBool("tf_hud_show_servertimelimit")
                    && !state.Rules.Setup
                    && !state.Rules.WaitingForPlayers
                    && timer.MaxLength > 0 // `IsRoundMaxTimerSet()` (teamplay_round_timer.h:82)
                    && serverTimeLimit != 0;

                _serverTimeLabel.Visible = display;
                _serverTimeBg.Visible = display;

                if (display)
                {
                    SetDialogVariable("servertimeleft", ServerTimeLeft(state));
                }
            }
        }

        _nextThink = state.CurTime + 0.1f;
    }

    /// <inheritdoc/>
    /// <remarks>Each delta rises from `delta_item_start_y` to `delta_item_end_y` over its life, fading in the second half.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        base.Paint(surface, context);

        float curTime = HudViewport.Of(this)?.State.CurTime ?? 0f;
        float lifetime = GetFloat("delta_lifetime");

        foreach ((float dieTime, int amount) in _deltas)
        {
            if (dieTime <= curTime)
            {
                continue;
            }

            (byte red, byte green, byte blue, byte alpha) = amount > 0 ? GetColor("PositiveColor") : GetColor("NegativeColor");
            float lifetimePercent = (dieTime - curTime) / lifetime;

            if (lifetimePercent < 0.5)
            {
                alpha = (byte)(int)(255.0f * (lifetimePercent / 0.5));
            }

            float height = GetFloat("delta_item_start_y") - GetFloat("delta_item_end_y");
            float y = GetFloat("delta_item_end_y") + (lifetimePercent * height);

            if (GetFont("delta_item_font") is { } font)
            {
                surface.DrawSetTextFont(font);
            }

            surface.DrawSetTextColor((red, green, blue, alpha));
            surface.DrawSetTextPos((int)GetFloat("delta_item_x"), (int)y);

            int clock = Math.Abs(amount);

            surface.DrawPrintText(string.Create(CultureInfo.InvariantCulture, $"{(amount > 0 ? '+' : '-')}{clock / 60}:{clock % 60:00}"));
        }
    }

    /// <summary>`SetExtraTimePanels` against this frame's state — what a `teamplay_update_timer` would run.</summary>
    public void RefreshExtraTimePanels() => SetExtraTimePanels(HudViewport.Of(this)?.State ?? default);

    /// <summary>`SetTimeAdded` (:390): a delta for the timer shown, while there is a local player.</summary>
    internal void SetTimeAdded(int timer, int seconds, float curTime, bool hasLocalPlayer)
    {
        if (TimerIndex != timer || seconds == 0 || !hasLocalPlayer)
        {
            return;
        }

        _deltas[_deltaHead] = (curTime + GetFloat("delta_lifetime"), seconds);
        _deltaHead = (_deltaHead + 1) % NumTimerDeltaItems;
    }

    /// <summary>`SetTeamBackground` (:327): the local team's background — in KOTH outside waiting for players, `m_nTeam`'s.</summary>
    private void SetTeamBackground(HudState state)
    {
        if (_timerBg is null)
        {
            return;
        }

        int team = !state.Rules.Koth || state.Rules.WaitingForPlayers ? state.Team : Team;

        _timerBg.SetImage(team == TeamRed ? "../hud/objectives_timepanel_red_bg" : "../hud/objectives_timepanel_blue_bg");
    }

    /// <summary>`SetExtraTimePanels` (:440).</summary>
    private void SetExtraTimePanels(HudState state)
    {
        SceneRoundTimer? timer = state.RoundTimer(TimerIndex);

        if (timer is { StopWatch: true })
        {
            foreach (VguiPanel? panel in (VguiPanel?[])[_timerBg, _progressBar, _waitingLabel, _waitingBg, _overtimeLabel, _overtimeBg, _setupLabel, _setupBg, _suddenDeathLabel, _suddenDeathBg, _serverTimeLabel, _serverTimeBg])
            {
                panel?.Visible = false;
            }

            return;
        }

        bool inSetup = state.Rules.Setup;
        bool waiting = state.Rules.WaitingForPlayers;
        VguiAnimationController? animations = HudViewport.Of(this)?.Animations;

        if (_setupBg is not null && _setupLabel is not null && timer is not null)
        {
            _setupBg.Visible = inSetup;
            _setupLabel.Visible = inSetup;
        }

        if (_suddenDeathBg is not null && _suddenDeathLabel is not null)
        {
            bool suddenDeath = state.RoundState == HudState.RoundStateStalemate && state.Rules.GameType != SceneGameRules.GameTypeArena;

            if (suddenDeath != _suddenDeathLabel.Visible)
            {
                if (suddenDeath)
                {
                    animations?.StartAnimationSequence("SuddenDeathLabelPulseRed");
                }
                else
                {
                    animations?.StopAnimationSequence(this, "SuddenDeathLabelPulseRed");
                }
            }

            _suddenDeathBg.Visible = suddenDeath;
            _suddenDeathLabel.Visible = suddenDeath;
        }

        if (_overtimeBg is not null && _overtimeLabel is not null)
        {
            bool overtime = state.Rules.Overtime;

            if (state.Rules.Koth && timer is { } kothTimer)
            {
                bool expired = kothTimer.TimeRemainingAt(state.ServerTime) <= 0;

                if (overtime)
                {
                    overtime = expired;
                    _cachedOvertime |= expired;
                }
                else if (_cachedOvertime)
                {
                    overtime = expired;
                    _cachedOvertime = expired;
                }
            }

            if (overtime)
            {
                if (_suddenDeathBg is not null && _suddenDeathLabel is not null)
                {
                    _suddenDeathBg.Visible = false;
                    _suddenDeathLabel.Visible = false;
                }

                if (!_overtimeLabel.Visible)
                {
                    _overtimeBg.Visible = true;
                    _overtimeLabel.Visible = true;
                    animations?.StartAnimationSequence(this, "OvertimeLabelPulseRed");
                    CheckClockLabelLength(_overtimeLabel, _overtimeBg);
                }
            }
            else
            {
                _overtimeBg.Visible = false;
                _overtimeLabel.Visible = false;
                animations?.StopAnimationSequence(this, "OvertimeLabelPulseRed");
            }
        }

        if (_waitingBg is not null && _waitingLabel is not null)
        {
            _waitingBg.Visible = waiting;
            _waitingLabel.Visible = waiting;

            if (waiting)
            {
                // "can't be waiting for players *AND* in setup at the same time"
                if (_setupBg is not null && _setupLabel is not null)
                {
                    _setupBg.Visible = false;
                    _setupLabel.Visible = false;
                }

                CheckClockLabelLength(_waitingLabel, _waitingBg);
            }
        }

        if (_serverTimeLabel is not null && _serverTimeBg is not null)
        {
            // "This appears in the same space after SetUp and WaitingForPlayers is gone" (tf_time_panel.cpp:593).
            bool display = state.ConVars.GetBool("tf_hud_show_servertimelimit") && !inSetup && !waiting;

            _serverTimeLabel.Visible = display;
            _serverTimeBg.Visible = display;
        }
    }

    /// <summary>The `servertimeleft` text (tf_time_panel.cpp:770-806) from `GetTimeLeft()` (teamplayroundbased_gamerules.cpp:1226).</summary>
    private string ServerTimeLeft(HudState state)
    {
        const int Chars = 128;

        if (state.ConVars.GetInt("mp_timelimit") * 60 == 0)
        {
            return VguiLocalize.ConstructString(Find("TF_HUD_ServerNoTimeLimit"), Chars);
        }

        float timeLimit = state.ConVars.GetInt("mp_timelimit") * 60;
        int timeLeft = Math.Max((int)(state.Rules.MapResetTime + timeLimit - state.CurTime), 0);

        if (timeLeft == 0)
        {
            return VguiLocalize.ConstructString(Find("TF_HUD_ServerChangeOnRoundEnd"), Chars);
        }

        int hours = timeLeft / 3600;
        string minutes = ((timeLeft % 3600) / 60).ToString("00", CultureInfo.InvariantCulture);
        string seconds = (timeLeft % 60).ToString("00", CultureInfo.InvariantCulture);

        return hours == 0
            ? VguiLocalize.ConstructString(Find("TF_HUD_ServerTimeLeftNoHours"), Chars, minutes, seconds)
            : VguiLocalize.ConstructString(
                Find("TF_HUD_ServerTimeLeft"), Chars, hours.ToString(CultureInfo.InvariantCulture), minutes, seconds);
    }

    private string? Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token);

    /// <summary>`CheckClockLabelLength` (:412): a label wider than its text box grows about its centre; wider than its background, the background hides.</summary>
    private static void CheckClockLabelLength(VguiLabel label, VguiPanel background)
    {
        (int textWide, _) = label.GetContentSize();

        if (textWide > label.Wide)
        {
            int x = label.X + (int)((label.Wide / 2.0f) - (textWide / 2.0f));

            (label.X, label.Wide) = (x, textWide);
        }

        if (label.Wide > background.Wide)
        {
            background.Visible = false;
        }
    }
}
