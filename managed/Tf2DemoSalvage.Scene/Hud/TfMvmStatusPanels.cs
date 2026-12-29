using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CMvMBossStatusPanel` (tf_hud_mann_vs_machine_status.cpp:263-366): the health of the tanks, and of the robots told to show theirs, B1235.</summary>
public sealed class TfMvmBossStatusPanel : VguiEditablePanel, IVguiTickSignal
{
    private readonly VguiScalableImagePanel _background;
    private readonly TfMvmBossProgressBar[] _bars = new TfMvmBossProgressBar[5]; // MAX_TANK_PROGRESS_BARS
    private readonly HudTickSignal _tick;
    private (int X, int Y, int Wide) _original;

    /// <summary>`CMvMBossStatusPanel( parent, name )`.</summary>
    /// <param name="parent">The parent, or null.</param>
    /// <param name="name">The panel's name, or null.</param>
    public TfMvmBossStatusPanel(VguiPanel? parent, string? name)
        : base(parent, name)
    {
        _background = new VguiScalableImagePanel(this, "Background");

        for (int at = 0; at < _bars.Length; at++)
        {
            _bars[at] = new TfMvmBossProgressBar(this) { Visible = false };
        }

        DeclareAnimationVar("yOffset", VguiPanelVarType.ProportionalYPos, "5");
        DeclareAnimationVar("xOffset", VguiPanelVarType.ProportionalXPos, "5");
        _tick = new HudTickSignal(this, this, 100);
    }

    /// <inheritdoc/>
    public override string ClassName => "CMvMBossStatusPanel";

    /// <summary>`m_ProgressBars`.</summary>
    public IReadOnlyList<TfMvmBossProgressBar> Bars => _bars;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/TankStatusPanel.res", context);
        _original = (_background.X, _background.Y, _background.Wide);
        _tick.AddOnce();
    }

    /// <inheritdoc/>
    public void OnTick()
    {
        if (HudViewport.Of(this)?.State is not { Rules.MannVsMachine: true, Wave: { } wave })
        {
            return;
        }

        int bosses = wave.Bosses.Count;
        int high = _bars[0].Tall;
        int y = 0;
        _background.Visible = bosses > 0;

        if (bosses > 0)
        {
            int tall = (bosses * high) + (GetInt("yOffset") * 2);
            (_background.X, _background.Y, _background.Wide, _background.Tall) = (_original.X, _original.Y, _original.Wide, tall);
            y = (int)((tall * 0.5) - (bosses * high * 0.5));
        }

        for (int at = 0; at < _bars.Length; at++)
        {
            TfMvmBossProgressBar bar = _bars[at];
            bar.Visible = at < bosses;

            if (bar.Visible)
            {
                bar.Show(wave.Bosses[at]);
                (bar.X, bar.Y) = (GetInt("xOffset"), y);
                y += high;
            }
        }
    }
}

/// <summary>`CMvMBossProgressBar` (:181-260): one boss' icon and how much of its health is left.</summary>
public sealed class TfMvmBossProgressBar : VguiEditablePanel, IVguiTickSignal
{
    private readonly VguiScalableImagePanel _bar;
    private readonly VguiScalableImagePanel _frame;
    private readonly TfImagePanel _image;
    private readonly HudTickSignal _tick;
    private (int X, int Y, int Wide, int Tall) _barOriginal;
    private (int X, int Y, int Wide, int Tall) _frameOriginal;
    private float _left = 1f;
    private float _cutFor = 1f;

    /// <summary>`CMvMBossProgressBar( parent, "TankProgressBar" )`.</summary>
    /// <param name="parent">The status panel.</param>
    public TfMvmBossProgressBar(VguiPanel parent)
        : base(parent, "TankProgressBar")
    {
        _bar = new VguiScalableImagePanel(this, "ProgressBar");
        _frame = new VguiScalableImagePanel(this, "ProgressBarBG");
        _image = new TfImagePanel(this, "TankImage");
        DeclareAnimationVar("width_spacer", VguiPanelVarType.ProportionalXPos, "2");
        _tick = new HudTickSignal(this, this, 50);
    }

    /// <inheritdoc/>
    public override string ClassName => "CMvMBossProgressBar";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/TankProgressBar.res", context);
        _barOriginal = (_bar.X, _bar.Y, _bar.Wide, _bar.Tall);
        _frameOriginal = (_frame.X, _frame.Y, _frame.Wide, _frame.Tall);

        // Whole again by the `.res`, so the next tick cuts it. **Ours**: the engine leaves it whole until the health next changes, after a reload of the scheme
        // too. Playing to a tank, whole as it comes, never shows that; a seek to one half gone would (D270).
        _cutFor = 1f;
        _tick.AddOnce();
    }

    /// <summary>`SetPercentage` and `SetImage`.</summary>
    /// <param name="boss">The boss.</param>
    internal void Show(SceneBoss boss)
    {
        _left = boss.Progress < 0f ? 0f : Math.Min(boss.Progress, 1f);
        _image.SetImage("../HUD/leaderboard_class_" + boss.Icon);
    }

    /// <inheritdoc/>
    /// <remarks>Cut only as the health changes, so a bar that was never less than whole stands as the `.res` has it, without the room for its round ends.</remarks>
    public void OnTick()
    {
        if (HudViewport.Of(this)?.State.Rules.MannVsMachine is not true ||
            BitConverter.SingleToInt32Bits(_left) == BitConverter.SingleToInt32Bits(_cutFor))
        {
            return;
        }

        _cutFor = _left;
        int spacer = GetInt("width_spacer");
        (_bar.X, _bar.Y, _bar.Wide, _bar.Tall) = (_barOriginal.X, _barOriginal.Y, (int)(_barOriginal.Wide * _left) + spacer, _barOriginal.Tall);
        (_frame.X, _frame.Y, _frame.Wide, _frame.Tall) = (_frameOriginal.X, _frameOriginal.Y, _frameOriginal.Wide + spacer, _frameOriginal.Tall);
    }
}

/// <summary>`CCurrencyStatusPanel` (:958-1086): the recorder's own credits, counted to by steps with a sound for each, B1235.</summary>
public sealed class TfCurrencyStatusPanel : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    // `m_nCurrency`; null has the next tick take what he has at once, without a sound: playing to here counted it (D270, above Valve).
    private int? _shown = 0;

    /// <summary>`CCurrencyStatusPanel( "CurrencyStatusPanel" )`.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfCurrencyStatusPanel(VguiPanel viewport)
        : base(viewport, "CurrencyStatusPanel")
    {
        SetDialogVariable("currency", "$0");
        new HudTickSignal(this, this, 50).Add();
    }

    /// <inheritdoc/>
    public override string ClassName => "CCurrencyStatusPanel";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <summary>`ShouldDraw` (:1002): where a mode has upgrades, to a player with a class; in Mann vs. Machine to a defender, dead too, else to the living alone.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        state is { HasLocalPlayer: true, PlayerClass: not 0, Rules.UsesUpgrades: true } && state.ObserverMode != ObserverModes.FreezeCam &&
        (state.Rules.MannVsMachine ? state.Team == SceneTeams.Red : state.Alive && state.Team is SceneTeams.Red or SceneTeams.Blu) &&
        HudVisibility.ShouldDraw(state, this);

    /// <summary>Takes what he has at once.</summary>
    public void SeekReset() => _shown = null;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/HudCurrencyAccount.res", context);
    }

    /// <inheritdoc/>
    public void OnTick()
    {
        if (!Visible || HudViewport.Of(this) is not { State: { HasLocalPlayer: true } state } viewport || _shown == state.Currency)
        {
            return;
        }

        if (_shown is { } shown)
        {
            // `UpdateHUD` (:1040): by 100 while more than that is left, by 10, by 1.
            int left = state.Currency - shown;
            int step = Math.Abs(left) switch { > 100 => 100, > 10 => 10, _ => 1 };
            _shown = shown + (Math.Sign(left) * step);
            viewport.SoundEmitter?.Invoke("Credits.Updated");
        }
        else
        {
            _shown = state.Currency;
        }

        SetDialogVariable("currency", string.Create(CultureInfo.InvariantCulture, $"${_shown}"));
    }
}

/// <summary>`CInWorldCurrencyStatus` (:1090-1160): the credits that lie on the ground, pale once more were missed than lie there, B1235.</summary>
public sealed class TfInWorldCurrencyStatus : VguiEditablePanel, IVguiTickSignal
{
    private readonly HudTickSignal _tick;

    /// <summary>`CInWorldCurrencyStatus( parent, name )`.</summary>
    /// <param name="parent">The parent, or null.</param>
    /// <param name="name">The panel's name, or null.</param>
    public TfInWorldCurrencyStatus(VguiPanel? parent, string? name)
        : base(parent, name)
    {
        SetDialogVariable("currency", string.Empty);
        _tick = new HudTickSignal(this, this, 50);
    }

    /// <inheritdoc/>
    public override string ClassName => "CInWorldCurrencyStatus";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/MvMInWorldCurrency.res", context);
        _tick.AddOnce();
    }

    /// <inheritdoc/>
    public void OnTick()
    {
        if (HudViewport.Of(this)?.State is not { Rules.MannVsMachine: true, Wave: { } wave } state)
        {
            return;
        }

        Visible = state is { HasLocalPlayer: true, PlayerClass: not 0, Team: not SceneTeams.Spectator };

        if (!Visible)
        {
            return;
        }

        int which = wave is { BetweenWaves: true, Count: > 1 } ? wave.Count - 1 : wave.Count;
        SceneWaveCredits credits = wave.Stats.Of(which - 1);
        bool bad = credits.Dropped - credits.Acquired > wave.WorldMoney || wave is { BetweenWaves: true, WorldMoney: 0 };

        if (FindChildByName("CurrencyGood") is { } good && FindChildByName("CurrencyBad") is { } pale)
        {
            (good.Visible, pale.Visible) = (!bad, bad);
        }

        SetDialogVariable("currency", string.Create(CultureInfo.InvariantCulture, $"${wave.WorldMoney}"));
    }
}

/// <summary>`CWaveCompleteSummaryPanel` (:1212-1575), of whose state it is the picture, B1235.</summary>
/// <param name="parent">The status.</param>
public sealed class TfWaveCompleteSummaryPanel(VguiPanel parent) : VguiEditablePanel(parent, "WaveCompleteSummaryPanel")
{
    /// <inheritdoc/>
    public override string ClassName => "CWaveCompleteSummaryPanel";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/WaveCompleteSummaryPanel.res", context);
    }

    /// <summary>Shows it as it stands.</summary>
    /// <param name="summary">The state.</param>
    internal void Show(in TfWaveSummary summary)
    {
        Visible = summary.Visible;

        if (!Visible)
        {
            return;
        }

        Func<string, string?>? localize = HudViewport.Of(this)?.Context?.Localize;
        Set("WaveCompleteContainer", "titletext", localize?.Invoke("TF_PVE_WaveComplete"));
        VguiEditablePanel? credits = Set("CreditContainer", "creditscollected", Number(summary.Collected));
        credits?.SetDialogVariable("creditsmissed", Number(summary.Missed));
        credits?.SetDialogVariable("creditbonus", Number(summary.Bonus));
        SetVisible(credits, "CreditBonusTextLabel", summary.BonusShown);
        SetVisible(credits, "CreditBonusCountLabel", summary.BonusShown);
        Set("RatingContainer", "ratinglabel", summary.Rated ? localize?.Invoke("TF_PVE_CreditRating") : null)?.SetDialogVariable("ratingscore", summary.Rating ?? string.Empty);

        VguiEditablePanel? respecs = Set("RespecContainer", "respeccount", Number(summary.Respecs));
        SetVisible(this, "RespecBackground", summary.Respecs is not null);
        SetVisible(respecs, "RespecTextLabelWin", summary.Respecs is not null);
        SetVisible(respecs, "RespecCountLabel", summary.Respecs is not null);
    }

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static void SetVisible(VguiPanel? within, string name, bool visible)
    {
        if (within?.FindChildByName(name) is { } panel)
        {
            panel.Visible = visible;
        }
    }

    private VguiEditablePanel? Set(string container, string variable, string? value)
    {
        VguiEditablePanel? found = FindChildByName(container) as VguiEditablePanel;
        found?.SetDialogVariable(variable, value ?? string.Empty);
        return found;
    }
}

/// <summary>`CWarningSwoop` (:1165-1206): the light that sweeps up the screen's middle as the first spies come, B1235.</summary>
public sealed class TfWarningSwoop : VguiImagePanel
{
    private float _start;
    private float _elapsed;

    /// <summary>`CWarningSwoop( parent, "WarningSwoop" )`.</summary>
    /// <param name="parent">The status.</param>
    public TfWarningSwoop(VguiPanel parent)
        : base(parent, "WarningSwoop") => DeclareAnimationVar("time", VguiPanelVarType.Real, "0.3");

    /// <inheritdoc/>
    public override string ClassName => "CWarningSwoop";

    /// <summary>`StartSwoop`.</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    internal void StartSwoop(float curTime)
    {
        Visible = true;
        (_start, _elapsed) = (curTime, 0f);
    }

    /// <inheritdoc/>
    /// <remarks>The engine hides it as it paints it for the last time; here the next frame does.</remarks>
    protected override void OnThink()
    {
        Visible = Visible && _elapsed < GetFloat("time");
        _elapsed = (HudViewport.Of(this)?.State.CurTime ?? 0f) - _start;
    }

    /// <inheritdoc/>
    public override void PaintBackground(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (Image is not { } image)
        {
            return;
        }

        image.Color = (255, 255, 255, 255);
        image.SetPos(0, Tall - (int)(Math.Clamp(_elapsed / GetFloat("time"), 0f, 1f) * Tall));
        image.SetSize(Wide, Tall);
        image.Paint(surface);
    }
}

/// <summary>A panel that is its `.res` and nothing more: `CVictorySplash` (:1580) and `CMvMBombCarrierProgress` (:1605).</summary>
/// <param name="parent">The parent, or null.</param>
/// <param name="name">The panel's name, or null.</param>
/// <param name="className">Its class.</param>
/// <param name="path">The file.</param>
internal sealed class TfResFilePanel(VguiPanel? parent, string? name, string className, string path) : VguiEditablePanel(parent, name)
{
    /// <inheritdoc/>
    public override string ClassName => className;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings(path, context);
    }
}
