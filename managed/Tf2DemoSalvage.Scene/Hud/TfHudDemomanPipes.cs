using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudDemomanPipes` (tf_hud_demomanpipes.cpp): how many stickybombs a Demoman has out, or with a shield how far his charge is, B1309.</summary>
public sealed class TfHudDemomanPipes : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`TF_CLASS_DEMOMAN`.</summary>
    private const int Demoman = 4;

    private readonly VguiEditablePanel _present, _none;
    private readonly VguiContinuousProgressBar _chargeMeter;
    private readonly VguiLabel _chargeLabel;
    private bool _chargeMode;
    private float _oldProgress = 1f;
    private int _lastPipes = -1;

    /// <summary>`CHudDemomanPipes( pElementName )` (:59).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudDemomanPipes(HudViewport viewport)
        : base(viewport, "HudDemomanPipes")
    {
        _present = new VguiEditablePanel(this, "PipesPresentPanel");
        _none = new VguiEditablePanel(this, "NoPipesPresentPanel");
        _chargeMeter = new VguiContinuousProgressBar(this, "ChargeMeter");
        _chargeLabel = new TfExLabel(this, "ChargeLabel");
        viewport?.AddTickSignal(this, 100);
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudDemomanPipes";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus | HudVisibility.HidePipesAndCharge;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "inspect_panel"];

    /// <summary>`ShouldDraw` (:102).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        state.HasLocalPlayer && state.PlayerClass == Demoman && state.Alive && !state.Conditions.Has(PlayerConditions.HalloweenGhostMode)
        && !state.Rules.ActiveMinigame && !state.Rules.ShowMatchSummary && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudDemomanPipes.res", context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>A seek: he has his shield there or not at once, and a charge full there was so before.</summary>
    public void SeekReset() => (_chargeMode, _oldProgress, _lastPipes) = (true, 1f, -1);

    /// <summary>`OnTick` (:127), every tenth of a second.</summary>
    public void OnTick()
    {
        if (!Visible || HudViewport.Of(this) is not { } viewport || !viewport.State.HasLocalPlayer)
        {
            return;
        }

        HudState state = viewport.State;
        int pipes = state.Pipebombs;

        if (pipes != _lastPipes)
        {
            _present.SetDialogVariable("activepipes", pipes);
            _none.SetDialogVariable("activepipes", pipes);
            _present.Visible = pipes > 0;
            _none.Visible = pipes <= 0;
            _lastPipes = pipes;
        }

        // The tick the shield goes, neither is shown yet; the count is not said again until it changes.
        bool charges = _chargeMode && state.ShieldEquipped;
        _chargeMode = state.ShieldEquipped;
        _chargeMeter.Visible = charges;
        _chargeLabel.Visible = charges;

        if (!charges)
        {
            return;
        }

        _present.Visible = false;
        _none.Visible = false;

        float progress = (state.Player(state.LocalIndex)?.ChargeMeter ?? 0f) / 100f;
        _chargeMeter.SetProgress(progress);
        _chargeMeter.FgColor = ColorOf(progress, state.Conditions.Has(PlayerConditions.ShieldCharge));

        if (state.Conditions.Has(PlayerConditions.ShieldCharge))
        {
            return;
        }

        // "Play a sound if we are newly ready".
        if (progress >= 1f && _oldProgress < 1f && state.Alive)
        {
            viewport.SoundEmitter?.Invoke("TFPlayer.ReCharged");
        }

        _oldProgress = progress;
    }

    private static (byte, byte, byte, byte) ColorOf(float progress, bool charging) => progress switch
    {
        _ when !charging => (255, 255, 255, 255),
        <= 0.33f => (255, 0, 0, 255),
        <= 0.75f => (255, 178, 0, 255),
        _ => (153, 255, 153, 255),
    };
}
