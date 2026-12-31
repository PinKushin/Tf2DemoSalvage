using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFHudMannVsMachineStatus` (game/client/tf/tf_hud_mann_vs_machine_status.cpp:1622): Mann vs. Machine's own HUD, B1235.</summary>
/// <remarks>
/// **Not ported**: `CEnemyCountPanel` starts its flash again at `localplayer_respawn` (:147-159), which its own test
/// for a change makes nothing of.
/// </remarks>
public sealed class TfHudMannVsMachineStatus : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`TF_TEAM_PVE_DEFENDERS`.</summary>
    private const int Defenders = SceneTeams.Red;

    /// <summary>Its layer while one of its popups is up: over every element, whose own are of the `.res`.</summary>
    internal const int InFront = 10_000;

    // The `.res`' own, while it is raised.
    private int _layer;

    // `m_bSpecPanelVisible`, and the team last seen, whose change is `localplayer_changeteam`.
    private bool _spectating;
    private int? _team;

    private readonly TfWarningSwoop _warning;
    private readonly TfWaveCompleteSummaryPanel _summary;
    private readonly TfResFilePanel _splash;
    private readonly TfMvmVictoryPanel _victory;
    private readonly TfMvmWaveLossPanel _loss;
    private readonly VguiEditablePanel _bomb;
    private readonly VguiImagePanel[] _levels;
    private readonly VguiImagePanel _boss;
    private TfMannVsMachineHeard _heard;

    // `m_nFlagCarrierUpgradeLevel`, and `m_nNextWaveTime`, null after a seek, which says no second it passed (D270).
    private int _bombLevel = -1;
    private int? _nextWave = 0;

    /// <summary>`CTFHudMannVsMachineStatus( "HudMannVsMachineStatus" )`.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudMannVsMachineStatus(VguiPanel viewport)
        : base(viewport, "HudMannVsMachineStatus")
    {
        _warning = new TfWarningSwoop(this);
        WaveStatus = new TfWaveStatusPanel(this);
        _summary = new TfWaveCompleteSummaryPanel(this);
        _splash = new TfResFilePanel(this, "VictorySplash", "CVictorySplash", "resource/UI/MvMVictorySplash.res");
        _victory = new TfMvmVictoryPanel(this);
        _loss = new TfMvmWaveLossPanel(this);
        _bomb = new VguiEditablePanel(this, "UpgradeLevelContainer");
        _levels = [new VguiImagePanel(_bomb, "UpgradeLevel1"), new VguiImagePanel(_bomb, "UpgradeLevel2"), new VguiImagePanel(_bomb, "UpgradeLevel3")];
        _boss = new VguiImagePanel(_bomb, "UpgradeLevelBoss");
        new HudTickSignal(this, this, 100).Add();
    }

    /// <summary>What it holds of the events and messages it heard.</summary>
    public TfMannVsMachineHeard Heard => _heard;

    /// <summary>The events it listens for.</summary>
    public static IReadOnlySet<string> ListensFor => TfMannVsMachineHeard.ListensFor;

    /// <summary>`g_pSpectatorGUI`, under whose bar the wave stands while it is shown; null until it is made, after this.</summary>
    public TfSpectatorGui? SpectatorGui { get; set; }

    /// <summary>`m_pWaveStatusPanel`.</summary>
    public TfWaveStatusPanel WaveStatus { get; }

    /// <inheritdoc/>
    public override string ClassName => "CTFHudMannVsMachineStatus";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <summary>`ShouldDraw` (:1772): in Mann vs. Machine alone, and not in the freeze cam.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        (state.HasLocalPlayer || state.IsHltv) && state.ObserverMode != ObserverModes.FreezeCam && state.Rules.MannVsMachine && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/HudMannVsMachineStatus.res", context);
        _spectating = false;

        // **Ours**: as the scheme loads again the engine hides the summary (:1672) and the victory (tf_hud_mann_vs_machine_victory.cpp:1826) for good; the next
        // tick here shows them on.
        _summary.Visible = false;
        _victory.Visible = _loss.Visible = false;

        // At once (:1669), for it stands in a panel that is hidden, whose children no layout reaches.
        _bomb.FindChildByName("UpgradeProgressTrack")?.ApplySchemeSettings(context);
    }

    /// <summary>`FireGameEvent` (:1684).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state.</param>
    public void HandleGameEvent(SceneGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        // Ours, so whether it draws or not, as the host has it for a seek.
        if (fired.Name == TfMannVsMachineHeard.BeginWave)
        {
            _heard.Close();
        }

        if (!ShouldDraw(state) || _heard.Hear(fired) is not { } line)
        {
            return;
        }

        HudViewport.Of(this)?.SoundEmitter?.Invoke(line);

        if (line == TfMannVsMachineHeard.SpyAlert)
        {
            _warning.StartSwoop(state.CurTime);
        }
    }

    /// <summary>The user messages (:52-116), heard whether it draws or not.</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state) => _heard.Hear(message, state.Wave, state.CurTime);

    /// <summary>Stands as playing to here leaves it (D270, above Valve).</summary>
    /// <param name="heard">What the host heard to here.</param>
    public void SeekReset(TfMannVsMachineHeard heard)
    {
        _heard = heard;
        _nextWave = null;
        _warning.Visible = false;
        WaveStatus.SeekReset();
    }

    /// <inheritdoc/>
    /// <remarks>:1786-1937.</remarks>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { State: { Rules.MannVsMachine: true, Wave: { } wave } state } viewport)
        {
            _heard.On(null);
            return;
        }

        // `localplayer_changeteam` (:1761), which is dropped while the panel does not draw (:1689); until it or the bar's coming the `.res` places it.
        bool changedTeam = _team is { } was && was != state.Team;
        _team = state.Team;

        // The victory's ticks before the test (:1790-1796).
        _heard.On(wave);
        _heard.Count(state.CurTime);

        if (!Visible)
        {
            return;
        }

        if (_heard.Tick(state))
        {
            viewport.SoundEmitter?.Invoke("MVM.RespecAwarded");
            viewport.Animations.StartAnimationSequence("RespecEarnedPulse");
        }

        _summary.Show(_heard.Summary);
        _loss.Show(_heard.Loss, state);
        _victory.Show(_heard.Victory, state);

        if (_heard.Victory is { Counting: true })
        {
            viewport.SoundEmitter?.Invoke("Credits.Updated");
        }

        // `MakePopup` and `MoveToFront`: either is over all of the HUD, the server's message of this panel's own among it.
        bool raised = _loss.Visible || _victory.Visible;
        _layer = ZPos == InFront ? _layer : ZPos;
        ZPos = raised ? InFront : _layer;
        _loss.ZPos = _victory.ZPos = InFront;

        // `if ( g_pSpectatorGUI && … )` (:1804): under the spectator's bar while that is shown, else at the top.
        if (SpectatorGui is { } bar && (_spectating != bar.Visible || changedTeam))
        {
            _spectating = bar.Visible;
            WaveStatus.Y = _spectating ? bar.GetTopBarHeight(state.Team == Defenders) : 0;
        }

        CountDown(viewport, state, wave);
        ShowBomb(state, wave);

        bool over = state.RoundState == HudState.RoundStateGameOver;
        _splash.Visible = _heard.SplashUntil is not null && over;
        ShowServerMessage(viewport, state, over && _heard.SplashUntil is null);
    }

    /// <summary>The announcer's seconds before a wave (:1828-1889).</summary>
    private void CountDown(HudViewport viewport, HudState state, SceneWave wave)
    {
        int left = wave.Times.NextWave > 0f ? (int)(wave.Times.NextWave - state.CurTime) : 0;

        if (state.Rules.Setup && !state.ConVars.GetBool("mp_tournament") && state.RoundTimer(state.Rules.TimerToShowInHud) is { } timer)
        {
            left = (int)timer.TimeRemainingAt(state.CurTime);
        }

        left = Math.Max(left, 0);

        if (state.RoundState is not > HudState.RoundStatePregame || _nextWave == left)
        {
            return;
        }

        bool sought = _nextWave is null;
        _nextWave = left;

        string? line = left switch
        {
            10 when wave.Count + 1 >= wave.MaxCount => "Announcer.MVM_Final_Wave_Start",
            10 when wave.Count == 0 => "Announcer.MVM_First_Wave_Start",
            10 => "Announcer.MVM_Wave_Start",
            > 0 and <= 5 => string.Create(CultureInfo.InvariantCulture, $"Announcer.RoundBegins{left}Seconds"),
            _ => null,
        };

        if (line is not null && !sought && (state.HasLocalPlayer || state.IsHltv))
        {
            viewport.SoundEmitter?.Invoke(line);
        }
    }

    /// <summary>`UpdateBombCarrierProgress` (:1975): how strong the bomb's carrier has grown, and how soon he grows on.</summary>
    private void ShowBomb(HudState state, SceneWave wave)
    {
        _bomb.Visible = state.RoundState == HudState.RoundStateRunning;
        (float from, float to) = (wave.Times.BombBase, wave.Times.BombNext);
        float grown = (wave.BombLevel, to - from) switch
        {
            ( >= 3, _) => 1f,
            (_, <= 0f) => 0f,
            (_, float whole) => Math.Min(1f, 1f - ((to - state.CurTime) / whole)),
        };

        if ((_bomb.FindChildByName("UpgradeProgressTrack") as VguiEditablePanel)?.FindChildByName("FillContainer") is { } fill)
        {
            int step = (int)HudViewport.YRes(this, 20);
            fill.Wide = (int)((step * (wave.BombLevel + 1)) + (grown * step));
        }

        if (_bombLevel == wave.BombLevel)
        {
            return;
        }

        _bombLevel = wave.BombLevel;
        _boss.Visible = _bombLevel == 4;

        for (int at = 0; at < _levels.Length; at++)
        {
            _levels[at].SetImage(string.Create(
                CultureInfo.InvariantCulture, $"../hud/hud_mvm_bomb_upgrade_{at + 1}{(_bombLevel is >= 1 and <= 3 && at < _bombLevel ? string.Empty : "_disabled")}"));
            _levels[at].Visible = _bombLevel != 4;
        }
    }

    /// <summary>What the server does once the game is over, and when (:1902-1937).</summary>
    private void ShowServerMessage(HudViewport viewport, HudState state, bool shown)
    {
        if (FindChildByName("ServerChangeMessage") is not VguiEditablePanel message)
        {
            return;
        }

        message.Visible = shown;

        if (shown)
        {
            int seconds = Math.Max(0, (int)(_heard.ServerEnds - state.CurTime));
            string format = (_heard.Kicking ? "TF_PVE_Server_Message_Kick" : "TF_PVE_Server_Message_Reset") + (seconds > 1 ? string.Empty : "NoS");
            message.SetDialogVariable(
                "servermessage", VguiLocalize.ConstructString(viewport.Context?.Localize?.Invoke(format), 512, seconds.ToString(CultureInfo.InvariantCulture)));
        }
    }
}

/// <summary>`CWaveStatusPanel` (:372-955): which wave it is, how much of it is left, and of what robots.</summary>
public sealed class TfWaveStatusPanel : VguiEditablePanel, IVguiTickSignal
{
    /// <summary>`MVM_EVENT_POPFILE_HALLOWEEN`.</summary>
    private const int HalloweenPopfile = 1;

    private const int TeamSpectator = 1;

    /// <summary>`wszFinal[256]`.</summary>
    private const int WaveCountChars = 256;

    private readonly HudTickSignal _tick;
    private readonly VguiPanel _separator;
    private readonly TfExLabel _support;
    private readonly VguiScalableImagePanel _background;
    private readonly TfEnemyCountPanel[] _enemies = new TfEnemyCountPanel[24]; // MVM_CLASS_TYPES_PER_WAVE_MAX_NEW

    // As the `.res` has the bar and its frame, whose widths are cut from it.
    private (int X, int Y, int Wide, int Tall) _bar;
    private (int X, int Y, int Wide, int Tall) _frame;

    private (int Wave, int Of) _wave = (-1, -1);
    private int _remaining;
    private bool _dirty;

    /// <summary>`CWaveStatusPanel( parent, "WaveStatusPanel" )`.</summary>
    /// <param name="parent">The status, or null for the scoreboard's, which its `.res` makes.</param>
    public TfWaveStatusPanel(VguiPanel? parent)
        : base(parent, "WaveStatusPanel")
    {
        _tick = new HudTickSignal(this, this, 100);
        _separator = new VguiPanel(this, "SeparatorBar");
        _support = new TfExLabel(this, "SupportLabel");
        ProgressBar = new VguiScalableImagePanel(this, "ProgressBar");
        ProgressBarFrame = new VguiScalableImagePanel(this, "ProgressBarBG");
        _background = new VguiScalableImagePanel(this, "Background");

        for (int at = 0; at < _enemies.Length; at++)
        {
            _enemies[at] = new TfEnemyCountPanel(this) { Visible = false };
        }

        // `CPanelAnimationVarAliasType` (tf_hud_mann_vs_machine_status.h).
        DeclareAnimationVar("count_ypos", VguiPanelVarType.ProportionalYPos, "32");
        DeclareAnimationVar("support_label_yOffset", VguiPanelVarType.ProportionalYPos, "20");
        DeclareAnimationVar("count_offset", VguiPanelVarType.ProportionalXPos, "5");
        DeclareAnimationVar("count_bg_min_width", VguiPanelVarType.ProportionalXPos, "200");
        DeclareAnimationVar("color_normal", VguiPanelVarType.Color, "TanLight");
        DeclareAnimationVar("color_miniboss", VguiPanelVarType.Color, "RedSolid");
        DeclareAnimationVar("width_spacer", VguiPanelVarType.ProportionalXPos, "2");
        DeclareAnimationVar("verbose", VguiPanelVarType.Bool, "0");
        DeclareAnimationVar("normal_height", VguiPanelVarType.ProportionalYPos, "35");
        DeclareAnimationVar("verbose_height_no_numbers", VguiPanelVarType.ProportionalYPos, "53");
        DeclareAnimationVar("verbose_height", VguiPanelVarType.ProportionalYPos, "65");

        _tick.AddOnce();
    }

    /// <inheritdoc/>
    public override string ClassName => "CWaveStatusPanel";

    /// <summary>`m_pProgressBar`.</summary>
    public VguiScalableImagePanel ProgressBar { get; }

    /// <summary>`m_pProgressBarBG`.</summary>
    public VguiScalableImagePanel ProgressBarFrame { get; }

    /// <summary>Has the next tick cut the bar whatever it showed: playing to here passed a wave's start, which does (D270, above Valve).</summary>
    public void SeekReset() => _remaining = -1;

    /// <summary>`m_EnemyCountPanels`.</summary>
    public IReadOnlyList<TfEnemyCountPanel> Enemies => _enemies;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        _tick.AddOnce();
        LoadControlSettings("resource/UI/WaveStatusPanel.res", context, GetBool("verbose") ? ["if_verbose"] : null);
        _dirty = true;
        _bar = (ProgressBar.X, ProgressBar.Y, ProgressBar.Wide, ProgressBar.Tall);
        _frame = (ProgressBarFrame.X, ProgressBarFrame.Y, ProgressBarFrame.Wide, ProgressBarFrame.Tall);
    }

    /// <inheritdoc/>
    public void OnTick()
    {
        if (HudViewport.Of(this)?.State is not { Rules.MannVsMachine: true, Wave: { } wave } state)
        {
            return;
        }

        if (_dirty || _wave != (wave.Count, wave.MaxCount))
        {
            _wave = (wave.Count, wave.MaxCount);
            _dirty = false;

            string count = wave switch
            {
                { EventPopfileType: HalloweenPopfile } => "666",
                { MaxCount: 0 } => wave.Count.ToString(CultureInfo.InvariantCulture),
                _ => string.Create(CultureInfo.InvariantCulture, $"{wave.Count} / {wave.MaxCount}"),
            };
            SetDialogVariable("wave_count", VguiLocalize.ConstructString(HudViewport.Of(this)?.Context?.Localize?.Invoke("TF_PVE_WaveCount"), WaveCountChars, count));
        }

        UpdateEnemyCounts(state, wave);

        // Every branch of `bVisible` (:473) together is always so; the game's end alone hides it.
        if (state.HasLocalPlayer || state.IsHltv)
        {
            Visible = state.RoundState != HudState.RoundStateGameOver;
        }
    }

    /// <summary>`UpdateEnemyCounts` (:513-955).</summary>
    /// <remarks>
    /// <code>
    /// shown whole while no wave runs, to a spectator, or by cl_mvm_wave_status_visible_during_wave; else the spies and what is on a mission alone
    /// in a row from the middle: the giants, the others, a bar and "SUPPORT", the support, the missions
    /// </code>
    /// </remarks>
    private void UpdateEnemyCounts(HudState state, SceneWave wave)
    {
        bool between = state.Rules.Setup || wave.BetweenWaves;
        _remaining = between ? 0 : _remaining;

        bool running = state.RoundState == HudState.RoundStateRunning;
        List<SceneWaveClass> giants = [], normal = [], support = [], mission = [];

        foreach (SceneWaveClass kind in wave.Classes)
        {
            List<SceneWaveClass>? into = kind switch
            {
                { Icon.Length: 0 } => null,
                _ when (kind.Flags & SceneWave.Support) != 0 => support,
                _ when (kind.Flags & SceneWave.Mission) != 0 => kind.Count > 0 || (!running && kind.Icon.ToUpperInvariant() is not ("SENTRY_BUSTER" or "TELEPORTER")) ? mission : null,
                { Count: <= 0 } => null,
                _ when (kind.Flags & SceneWave.MiniBoss) != 0 => giants,
                _ when (kind.Flags & SceneWave.Normal) != 0 => normal,
                _ => null,
            };
            into?.Add(kind);
        }

        SetBar(giants.Concat(normal).Sum(static kind => kind.Count), wave.EnemyCount);

        bool whole = GetBool("verbose") || !running || TfSpectatorGui.LocalTeam(state) == TeamSpectator || state.ConVars.GetBool("cl_mvm_wave_status_visible_during_wave");
        int kinds = whole
            ? giants.Count + normal.Count + support.Count + mission.Count
            : support.Count(static kind => kind.Active && (kind.Flags & SceneWave.SupportLimited) != 0) + mission.Count + normal.Count(IsSpy);

        int gap = GetInt("count_offset");
        int step = _enemies[0].Wide + gap;
        int up = state.ConVars.GetBool("cl_hud_minmode") ? (int)-HudViewport.YRes(this, 12) : 0;
        int y = GetInt("count_ypos") + up;
        bool parted = support.Count > 0 || mission.Count > 0;
        int row = (kinds * _enemies[0].Wide) + ((kinds - 1) * gap) + (parted ? _separator.Wide + gap : 0);

        // Three gaps for a "little buffer to both ends of the background".
        int wide = Math.Max(GetInt("count_bg_min_width"), row + (gap * 3));
        int left = (int)((Wide * 0.5) - (wide * 0.5));
        string height = whole ? "verbose_height" : "verbose_height_no_numbers";
        int tall = GetInt(kinds == 0 ? "normal_height" : height) + up;
        Tall = (int)(tall + HudViewport.YRes(this, 2));

        int x = (int)(left + (wide * 0.5) - (row * 0.5));
        int panel = 0;
        int labelEnd = 0;

        if (whole)
        {
            foreach (SceneWaveClass kind in giants)
            {
                Next(kind, kind.Count, "color_miniboss", flashes: false);
            }
        }

        foreach (SceneWaveClass kind in normal.Where(kind => whole || IsSpy(kind)))
        {
            Next(kind, whole ? kind.Count : null, "color_normal", flashes: !whole);
        }

        _separator.Visible = _support.Visible = whole && parted;

        if (whole && parted)
        {
            (_separator.X, _separator.Y) = (x, y);
            x += _separator.Wide + gap;
            _support.SizeToContents();
            (_support.X, _support.Y) = (x, y + GetInt("support_label_yOffset"));
            labelEnd = x + _support.Wide;
        }

        HashSet<string> shown = new(StringComparer.OrdinalIgnoreCase);

        foreach (SceneWaveClass kind in support.Where(kind => whole || (kind.Active && (kind.Flags & SceneWave.SupportLimited) != 0)))
        {
            if (shown.Add(kind.Icon))
            {
                Next(kind, null, (kind.Flags & SceneWave.MiniBoss) != 0 ? "color_miniboss" : "color_normal", flashes: false);
            }
        }

        foreach (SceneWaveClass kind in mission)
        {
            if (panel < _enemies.Length && shown.Add(kind.Icon))
            {
                Next(kind, null, "color_normal", flashes: !between && kind.Icon.ToUpperInvariant() is "SPY" or "SENTRY_BUSTER" or "ENGINEER", mission: true);
            }
            else
            {
                // An icon shown already leaves its panel as it was (:867, :869).
                panel++;
            }
        }

        // "final check to make sure the background covers the support label".
        int over = labelEnd > left + wide ? (int)(labelEnd - (left + wide) + (gap * 1.5)) : 0;
        (_background.X, _background.Wide, _background.Tall) = (left - over, wide + (over * 2), tall);

        for (; panel < _enemies.Length; panel++)
        {
            _enemies[panel].Visible = false;
            _enemies[panel].SetFlashing(false);
        }

        void Next(SceneWaveClass kind, int? count, string color, bool flashes, bool mission = false)
        {
            if (panel >= _enemies.Length)
            {
                return;
            }

            TfEnemyCountPanel shows = _enemies[panel++];
            shows.Visible = true;
            shows.SetDialogVariable("enemy_count", count?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            (shows.X, shows.Y) = (x, y);
            x += step;
            shows.Show(kind.Icon, flashes, GetColor(color), (kind.Flags & SceneWave.AlwaysCrit) != 0, mission);
        }
    }

    private static bool IsSpy(SceneWaveClass kind) => string.Equals(kind.Icon, "spy", StringComparison.OrdinalIgnoreCase);

    /// <summary>The bar (:607-627): as much of itself as is left of the wave, cut anew only when that changes.</summary>
    private void SetBar(int remaining, int of)
    {
        if (of <= 0 || _remaining == remaining)
        {
            return;
        }

        _remaining = remaining;
        int spacer = GetInt("width_spacer");
        (ProgressBar.X, ProgressBar.Y, ProgressBar.Wide, ProgressBar.Tall) = (_bar.X, _bar.Y, (int)(_bar.Wide * ((float)remaining / of)) + spacer, _bar.Tall);
        (ProgressBarFrame.X, ProgressBarFrame.Y, ProgressBarFrame.Wide, ProgressBarFrame.Tall) = (_frame.X, _frame.Y, _frame.Wide + spacer, _frame.Tall);
    }
}

/// <summary>`CEnemyCountPanel` (:121-180): one kind of robot, its icon over how many are left.</summary>
/// <param name="parent">The wave's panel.</param>
public sealed class TfEnemyCountPanel(VguiPanel parent) : VguiEditablePanel(parent, "EnemyCountPanel")
{
    private TfImagePanel? _icon;
    private VguiPanel? _back;
    private TfImagePanel? _crit;
    private bool _flashing;

    /// <inheritdoc/>
    public override string ClassName => "CEnemyCountPanel";

    /// <summary>The icon shown, under `vgui/`.</summary>
    public string? Icon => _icon?.ImageName;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        // The `.res` hides it, until the next tick.
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/EnemyCountPanel.res", context);
        _icon = FindChildByName("EnemyCountImage") as TfImagePanel;
        _back = FindChildByName("EnemyCountImageBG");
        _crit = FindChildByName("EnemyCountCritImageBG") as TfImagePanel;
    }

    /// <summary>
    /// What it stands for; one that flashes keeps the color the flash gives it, once begun. **A mission's frame of crits stands only then**
    /// (:882-896): what sets its color takes the frame off again.
    /// </summary>
    internal void Show(string icon, bool flashes, (byte Red, byte Green, byte Blue, byte Alpha) back, bool crit, bool mission)
    {
        string image = "../hud/leaderboard_class_" + icon;

        if (_icon is { } picture)
        {
            if (!string.Equals(picture.ImageName, image, StringComparison.Ordinal))
            {
                picture.SetImage(image);
            }

            picture.Visible = true;
        }

        bool begun = flashes && _flashing;
        SetFlashing(flashes);

        if (_back is { } behind && !begun)
        {
            behind.BgColor = back;
        }

        if (_crit is { } critical && (mission || !begun))
        {
            critical.Visible = crit && (!mission || begun);
        }
    }

    /// <summary>`SetFlashing`: the animation that turns what is behind the icon red and back.</summary>
    internal void SetFlashing(bool flashes)
    {
        if (_flashing == flashes)
        {
            return;
        }

        _flashing = flashes;
        HudViewport.Of(this)?.Animations.StartAnimationSequence(this, flashes ? "SpyWarningFlash" : "SpyWarningFlashEnd");
    }
}
