using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CHudDemomanChargeMeter` and `CHudBowChargeMeter` (tf_hud_demomancharge.cpp, tf_hud_bowcharge.cpp): how far the weapon in the recorder's hand is charged,
/// under his ammunition, B1309.
/// </summary>
/// <remarks>
/// *Not here*: a weapon that is thrown (`CTFThrowable`), which TF2's items have none of, and Pass Time's ball, which charges only as an experiment of the
/// server's (tf_weapon_passtime_gun.cpp:205).
/// </remarks>
public abstract class TfHudChargeMeter : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`CTFPipebombLauncher`, `CTFCompoundBow` and `CTFCannon`: who has an `ITFChargeUpWeapon` that charges.</summary>
    private const string StickyLauncher = "CTFPipebombLauncher", LooseCannon = "CTFCannon";

    /// <summary>`TF_WEAPON_COMPOUND_BOW`'s class.</summary>
    protected const string Bow = "CTFCompoundBow";

    private readonly string _resFile;
    private readonly VguiContinuousProgressBar _chargeMeter;

    /// <summary>The constructor (tf_hud_demomancharge.cpp:51).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">The element's name.</param>
    /// <param name="resFile">Its `.res`.</param>
    protected TfHudChargeMeter(HudViewport viewport, string name, string resFile)
        : base(viewport, name)
    {
        _resFile = resFile;
        _chargeMeter = new VguiContinuousProgressBar(this, "ChargeMeter");
        viewport?.AddTickSignal(this);
    }

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus | HudVisibility.HidePipesAndCharge;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "inspect_panel"];

    /// <inheritdoc/>
    public abstract bool ShouldDraw(HudState state);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings(_resFile, context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`OnTick` (tf_hud_demomancharge.cpp:117), every frame.</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { State: { HasLocalPlayer: true } state } viewport || ChargeUp(state, viewport) is not { } charge)
        {
            return;
        }

#pragma warning disable S1244 // Valve's own exact compare: `if ( flChargeMaxTime != 0 )` (:140).
        if (charge.Most != 0f)
#pragma warning restore S1244
        {
            _chargeMeter.SetProgress(charge.Begin > 0f ? Math.Min(1f, Charged(Math.Max(0f, state.CurTime - charge.Begin)) / charge.Most) : 0f);
        }
    }

    /// <summary>`flTimeCharged`, which the bow's bounds.</summary>
    /// <param name="time">How long it has charged.</param>
    /// <returns>What of it counts.</returns>
    protected virtual float Charged(float time) => time;

    /// <summary>`ITFChargeUpWeapon` of the weapon in the local player's hand: `GetChargeBeginTime()` and `GetChargeMaxTime()`; null for one that `CanCharge` not.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="viewport">The viewport, for the attributes.</param>
    /// <returns>Since when it charges, 0 for not at all, and for how long at most.</returns>
    protected static (float Begin, float Most)? ChargeUp(HudState state, HudViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);

        if (state.Player(state.LocalIndex) is not { } player || player.ActiveWeaponItem() is not { } weapon)
        {
            return null;
        }

        switch (weapon.ClassName)
        {
            case StickyLauncher:
                // `TF_PIPEBOMB_MAX_CHARGE_TIME` (tf_weapon_pipebomblauncher.h:75).
                return (state.ChargeBeginTime, OnWeapon("stickybomb_charge_rate", 4f));

            case Bow:
                // `CTFCompoundBow::GetChargeMaxTime` (tf_weapon_compound_bow.cpp:269).
                float multiplier = OnWeapon("mult_postfiredelay", 1f) - (OnWeapon("kill_combo_fire_rate_boost", 0f) * weapon.KillComboCount);
                float delay = OnWeapon("fast_reload", TfAmmo.PowerupFireDelay(multiplier, player.Conditions, player.PlayerClass, weapon.ClassName));

                return (state.ChargeBeginTime, TfAmmo.BowRefire(delay, viewport.PlayerAttribute?.Invoke(player, "ability_master_sniper", 0f) ?? 0f, player.Conditions));

            case LooseCannon when OnWeapon("grenade_launcher_mortar_mode", 0f) is > 0f and float fuse:
                // The bar runs down: `GetChargeBeginTime` (tf_weapon_grenadelauncher.cpp:529) is as long ago as is left of the fuse, all of it while unlit.
                float left = state.DetonateTime > 0f ? Math.Clamp(state.DetonateTime - state.CurTime, 0f, fuse) : fuse;

                return (state.CurTime - left, fuse);

            default:
                return null;
        }

        float OnWeapon(string attribute, float value) => viewport.WeaponAttribute?.Invoke(player, weapon, attribute, value) ?? value;
    }
}

/// <summary>`CHudDemomanChargeMeter`: a stickybomb launcher's charge, a Loose Cannon's fuse, and a bow's too.</summary>
/// <param name="viewport">The viewport.</param>
public sealed class TfHudDemomanChargeMeter(HudViewport viewport) : TfHudChargeMeter(viewport, "HudDemomanCharge", "resource/UI/HudDemomanCharge.res")
{
    /// <inheritdoc/>
    public override string ClassName => "CHudDemomanChargeMeter";

    /// <summary>`ShouldDraw` (tf_hud_demomancharge.cpp:85).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public override bool ShouldDraw(HudState state) =>
        state.HasLocalPlayer && state.Alive && HudViewport.Of(this) is { } hud && ChargeUp(state, hud) is not null &&
        !state.Conditions.Has(PlayerConditions.HalloweenGhostMode) && !state.Rules.ActiveMinigame && !state.Rules.ShowMatchSummary && HudVisibility.ShouldDraw(state, this);
}

/// <summary>`CHudBowChargeMeter`: how far a Sniper's bow is drawn.</summary>
/// <param name="viewport">The viewport.</param>
public sealed class TfHudBowChargeMeter(HudViewport viewport) : TfHudChargeMeter(viewport, "HudBowCharge", "resource/UI/HudBowCharge.res")
{
    /// <summary>`TF_CLASS_SNIPER`.</summary>
    private const int Sniper = 2;

    /// <inheritdoc/>
    public override string ClassName => "CHudBowChargeMeter";

    /// <summary>`ShouldDraw` (tf_hud_bowcharge.cpp:190).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public override bool ShouldDraw(HudState state) =>
        state.HasLocalPlayer && state.PlayerClass == Sniper && state.Alive && state.WeaponClass == Bow && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    /// <remarks>A second at most (:240).</remarks>
    protected override float Charged(float time) => Math.Min(time, 1f);
}
