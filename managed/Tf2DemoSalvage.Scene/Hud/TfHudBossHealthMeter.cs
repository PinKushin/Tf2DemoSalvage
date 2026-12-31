using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudBossHealthMeter` (tf_hud_boss_health.cpp): how much is left of a Halloween boss, B1309.</summary>
/// <remarks>
/// *Not here*: how stunned he is, which only a developer's `cl_boss_show_stun` shows (:30). *Interpolated*: it is brought up to date each frame, where TF2 does so
/// as each of the three values comes (`RecvProxy_UpdateBossHud`, c_monster_resource.cpp:16-22).
/// </remarks>
public sealed class TfHudBossHealthMeter : VguiEditablePanel, IHudElement
{
    /// <summary>`m_inactiveColor` (:45).</summary>
    private static readonly (byte, byte, byte, byte) Inactive = (0, 255, 0, 255);

    private readonly VguiEditablePanel _bar;
    private (byte, byte, byte, byte) _barColor = Inactive, _borderColor = Inactive;

    /// <summary>`CHudBossHealthMeter( pElementName )` (:34).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudBossHealthMeter(HudViewport viewport)
        : base(viewport, "HudBossHealth")
    {
        _bar = new VguiEditablePanel(this, "HealthBarPanel");
        DeclareAnimationVar("health_alive_pos_y", VguiPanelVarType.ProportionalYPos, "42");
        DeclareAnimationVar("health_dead_pos_y", VguiPanelVarType.ProportionalYPos, "90");
        DeclareAnimationVar("health_bar_wide", VguiPanelVarType.ProportionalXPos, "168");
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudBossHealthMeter";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:79).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        (state.HasLocalPlayer || state.IsHltv) && state.ObserverMode != ObserverModes.FreezeCam && state.Rules.BossHealth > 0f && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudBossHealth.res", context);
        _barColor = Bar?.DrawColor ?? Inactive;
        _borderColor = Surround?.DrawColor ?? Inactive;
        base.ApplySchemeSettings(context);
    }

    /// <inheritdoc/>
    /// <remarks>`OnTick` (:100) and `Update` (:118).</remarks>
    protected override void OnThink()
    {
        if (HudViewport.Of(this) is not { State: HudState state })
        {
            return;
        }

        Y = GetInt(state.HasLocalPlayer && state.ObserverMode == 0 ? "health_alive_pos_y" : "health_dead_pos_y");
        _bar.Wide = (int)(GetInt("health_bar_wide") * state.Rules.BossHealth);
        FindChildByName("StunMeter")?.Visible = false;
        Bar?.DrawColor = state.Rules.BossState == 0 ? _barColor : Inactive;
        Surround?.DrawColor =state.Rules.BossState == 0 ? _borderColor : Inactive;
    }

    private VguiImagePanel? Bar => _bar.FindChildByName("BarImage") as VguiImagePanel;

    private VguiImagePanel? Surround => FindChildByName("BorderImage") as VguiImagePanel;
}
