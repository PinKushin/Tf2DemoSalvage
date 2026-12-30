using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What the scoreboard shows besides its lists: the recorder, the server, the map's time and who watches (vgui/tf_clientscoreboard.cpp, B1235).</summary>
public sealed partial class TfClientScoreBoardDialog
{
    /// <summary>`szSpectatorList`, `szCoachList` and `wzText`: 512 with the end.</summary>
    private const int ListChars = 512;

    private static readonly (byte, byte, byte, byte) Green = (0, 255, 0, 255), White = (255, 255, 255, 255), SpectatorColor = (245, 229, 196, 255);

    /// <summary>`m_pLocalPlayerStatsPanel`.</summary>
    public VguiEditablePanel LocalPlayerStats { get; }

    /// <summary>`m_pLocalPlayerDuelStatsPanel`: a duel is the item server's, of which a demo has nothing, so it is never shown.</summary>
    public VguiEditablePanel LocalPlayerDuelStats { get; }

    /// <summary>`m_pClassImage`.</summary>
    public TfClassImage ClassImage { get; }

    /// <summary>`m_pPlayerModelPanel`; null without the model set.</summary>
    public TfPlayerModelPanel? PlayerModelPanel { get; }

    private readonly TfExLabel _playerName;
    private readonly VguiImagePanel _horizontalLine;

    // `m_hSelectedPlayer`, 0 for none.
    private int _selectedPlayer;

    // `m_bUsePlayerModel`.
    private bool _usePlayerModel;

    /// <summary>`ShowPanel` (:400): not over the match summary; while it is up, nothing else of the HUD is.</summary>
    /// <param name="show">Whether `+showscores` is held.</param>
    /// <param name="state">The frame.</param>
    public void ShowPanel(bool show, HudState state)
    {
        show &= Visible || !state.Rules.ShowMatchSummary;
        UpdateMode(state);
        HudViewport.Of(this)?.HideRenderGroup("global", show);

        if (Visible != show)
        {
            Visible = show;
            _selectedPlayer = 0;
        }
    }

    /// <summary>`Update` (:939).</summary>
    /// <param name="state">The frame.</param>
    public void Update(HudState state)
    {
        if (state.Rules.MannVsMachine)
        {
            MannVsMachine.Update(state);
        }

        UpdateTeamInfo(state);
        UpdatePlayerList(state.ScoreboardPlayers, state.Names, state.LocalIndex);
        UpdateSpectatorList(state);
        UpdateServer(state);
        UpdatePlayerDetails(state);

        // `MoveToCenterOfScreen` (clientscoreboarddialog.cpp:580).
        if (HudViewport.Of(this) is { } viewport)
        {
            (X, Y) = ((viewport.Wide - Wide) / 2, (viewport.Tall - Tall) / 2);
        }

        UpdateServerTimeLeft(state);
    }

    /// <summary>`UpdateSpectatorList` (:1646) and `UpdateArenaWaitingToPlayList` (:1740).</summary>
    private void UpdateSpectatorList(HudState state)
    {
        bool arena = state.Rules.GameType == SceneGameRules.GameTypeArena;
        List<string> coaches = [], spectators = [], waiting = [];

        foreach (SceneScoreboardPlayer player in (state.ScoreboardPlayers ?? []).Where(static player => player.Connected))
        {
            if (arena && !player.ArenaSpectator)
            {
                if ((player.PlayerClass ?? 0) != 0 && (player.Team ?? 0) <= SceneTeams.Spectator)
                {
                    waiting.Add(NameOf(state, player.EntityIndex));
                }

                continue;
            }

            if (!arena && ((player.Team ?? 0) > SceneTeams.Spectator || (state.Rules.MannVsMachine && state.IsFakePlayer(player.EntityIndex))))
            {
                continue;
            }

            // `m_bIsCoaching` is sent the coach alone.
            bool coach = state.Coaching && state.Student != 0 && player.EntityIndex == state.LocalIndex;
            (coach ? coaches : spectators).Add(NameOf(state, player.EntityIndex));
        }

        string[] texts = [Listed(coaches, "ScoreBoard_Coach", "ScoreBoard_Coaches"), Listed(spectators, "ScoreBoard_Spectator", "ScoreBoard_Spectators")];
        SetDialogVariable("spectators", string.Join(". ", texts.Where(static text => text.Length > 0)));
        SetDialogVariable("waitingtoplay", Listed(waiting, "TF_Arena_ScoreBoard_Spectator", "TF_Arena_ScoreBoard_Spectators"));
    }

    private static string NameOf(HudState state, int index) => state.Names?.GetValueOrDefault(index) ?? string.Empty;

    private string Listed(List<string> names, string one, string many)
    {
        if (names.Count == 0)
        {
            return string.Empty;
        }

        string list = string.Join(", ", names);

        return VguiLocalize.ConstructString(
            Find(names.Count == 1 ? one : many), ListChars, names.Count.ToString(CultureInfo.InvariantCulture),
            list.Length < ListChars ? list : list[..(ListChars - 1)]);
    }

    /// <summary>
    /// `server_spawn` (:2270). **The client's own**: no packet of a demo has one, and TF2 playing a SourceTV demo shows the name `svc_ServerInfo` carries.
    /// </summary>
    private void UpdateServer(HudState state)
    {
        SetDialogVariable("server", state.ServerName is { } server ? VguiLocalize.ConstructString(Find("Scoreboard_Server"), 256, server) : string.Empty);

        if (state.LevelName is { } level)
        {
            SetDialogVariable("mapname", TfMapDisplayName.Of(level));
        }
    }

    /// <summary>`UpdatePlayerDetails` (:1799) of the recorder: the mouse, which picks another, is not the viewer's.</summary>
    private void UpdatePlayerDetails(HudState state)
    {
        SetDialogVariable("playername", string.Empty);
        LocalPlayerStats.Visible = false;
        LocalPlayerDuelStats.Visible = false;

        if ((state.ScoreboardPlayers ?? []).FirstOrDefault(player => player.EntityIndex == state.LocalIndex) is not { Connected: true } player)
        {
            return;
        }

        SetDialogVariable("playername", NameOf(state, player.EntityIndex));

        if (state.IsHltv)
        {
            return;
        }

        LocalPlayerStats.Visible = true;

        SceneLocalScore score = state.Score;
        Show("kills", "Kills", player.Score);
        Show("deaths", "Deaths", player.Deaths);
        Show("assists", "Assists", score.KillAssists);
        Show("destruction", "Destruction", score.BuildingsDestroyed);
        Show("captures", "Captures", score.Captures);
        Show("defenses", "Defenses", score.Defenses);
        Show("dominations", "Domination", score.Dominations);
        Show("revenge", "Revenge", score.Revenge);
        Show("healing", "Healing", score.HealPoints);
        Show("invulns", "Invuln", score.Invulns);
        Show("teleports", "Teleports", score.Teleports);
        Show("headshots", "Headshots", score.Headshots);
        Show("backstabs", "Backstabs", score.Backstabs);
        Show("bonus", "Bonus", score.BonusPoints);
        Show("support", "Support", player.Support);
        Show("damage", "Damage", player.Stats.Damage);

        (byte, byte, byte, byte) color = player.Team is SceneTeams.Red or SceneTeams.Blu ? TfHudMatchStatus.TeamColor(player.Team.Value) : SpectatorColor;
        _playerName.FgColor = color;
        _horizontalLine.FillColor = color;

        ShowClass(state);
    }

    private void Show(string variable, string label, int value)
    {
        LocalPlayerStats.SetDialogVariable(variable, value);

        if (LocalPlayerStats.FindChildByName(label) is { } shown)
        {
            shown.FgColor = value != 0 ? Green : White;
        }
    }

    /// <summary>His class' model or picture, chosen as the board opens and kept (:1974-2028).</summary>
    private void ShowClass(HudState state)
    {
        bool usePlayerModel = PlayerModelPanel is not null && state.ConVars.GetBool("cl_hud_playerclass_use_playermodel");

        if ((_selectedPlayer == state.LocalIndex && _usePlayerModel == usePlayerModel) || state.Player(state.LocalIndex) is not { } player)
        {
            return;
        }

        (_selectedPlayer, _usePlayerModel) = (state.LocalIndex, usePlayerModel);

        int team = player.Team ?? 0;
        bool shown = team >= SceneTeams.Red && state.DesiredPlayerClass is >= 1 and <= 9;

        ClassImage.Visible = shown && !usePlayerModel;

        if (ClassImage.Visible)
        {
            ClassImage.SetClass(team, state.DesiredPlayerClass, 0);
        }

        if (PlayerModelPanel is not { } model)
        {
            return;
        }

        model.Visible = shown && usePlayerModel;

        if (model.Visible && HudViewport.Of(this)?.Items is { } schema)
        {
            UpdatePlayerModel(model, player, team, schema);
        }
    }

    /// <summary>`UpdatePlayerModel` (:243): him as he is, with the weapon he holds, or once dead his primary.</summary>
    private static void UpdatePlayerModel(TfPlayerModelPanel model, ScenePlayer player, int team, ItemSchema schema)
    {
        int playerClass = player.PlayerClass ?? 0;
        int slot = player.IsAlive && player.WeaponItem is { } held ? schema.LoadoutSlot(held, playerClass) : TfHudPlayerClass.LoadoutPositionPrimary;
        TfItemView? weapon = TfHudPlayerClass.WeaponForLoadoutSlot(player, slot, schema) is { } item ? TfItemView.From(item, schema) : null;

        TfHudPlayerClass.Dress(model, playerClass, team, weapon, slot, player.Items ?? [], disguised: false, schema);
    }

    /// <summary>`UpdateServerTimeLeft` (:2031): the long text of the one layout and the short one of the other, whose font is the number's or the words'.</summary>
    private void UpdateServerTimeLeft(HudState state)
    {
        (string token, string[] parts) = TimeLeft(state);

        SetDialogVariable("servertimeleft", VguiLocalize.ConstructString(Find(token), 128, parts));
        SetDialogVariable("servertime", VguiLocalize.ConstructString(Find(token + "New"), 128, parts));

        if (FindChildByName("ServerTimeLeftValue") is TfExLabel { Visible: true } value && HudViewport.Of(this)?.Context is { } context
            && context.GetFont(parts.Length > 0 ? "ScoreboardMediumSmall" : "ScoreboardVerySmall", proportional: true) is { } font)
        {
            value.SetFont(font);
            value.InvalidateLayout();
        }
    }

    private static (string Token, string[] Parts) TimeLeft(HudState state)
    {
        int limit = state.ConVars.GetInt("mp_timelimit") * 60;

        if (limit == 0)
        {
            return ("Scoreboard_NoTimeLimit", []);
        }

        // `GetTimeLeft` (tf_gamerules.cpp:18164).
        int left = (int)(state.Rules.MapResetTime + limit - state.CurTime);

        if (left <= 0)
        {
            return ("Scoreboard_ChangeOnRoundEnd", []);
        }

        string minutes = (left % 3600 / 60).ToString("00", CultureInfo.InvariantCulture), seconds = (left % 60).ToString("00", CultureInfo.InvariantCulture);

        return left < 3600
            ? ("Scoreboard_TimeLeftNoHours", [minutes, seconds])
            : ("Scoreboard_TimeLeft", [(left / 3600).ToString(CultureInfo.InvariantCulture), minutes, seconds]);
    }
}
