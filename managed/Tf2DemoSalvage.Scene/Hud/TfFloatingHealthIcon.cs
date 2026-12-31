using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CFloatingHealthIcon` (game/client/tf/tf_hud_target_id.cpp:1386): the health cross drawn over a target's head.</summary>
/// <remarks>
/// A viewport child named "HealthIcon", 128 square until `resource/UI/HealthIconPanel.res` says otherwise, holding its own
/// `CTFSpectatorGUIHealth`. `OnTick`, on a 50 ms tick signal, refreshes the health; `Paint` places it above the target's
/// hull. `CTargetID` makes one, shows it, hides it and deletes it (<see cref="TfTargetId"/>).
/// **Interpolated:** the tick runs from the owning target ID's think rather than vgui's tick list, and a player's hull top
/// ignores `m_flModelScale`, which this project does not decode.
/// </remarks>
public sealed class TfFloatingHealthIcon : VguiEditablePanel
{
    // `VEC_HULL_MAX` z: TF's `g_TFViewVectors` hull (tf_gamerules.cpp), before `m_flModelScale`.
    private const float HullMaxZ = 82f;

    private readonly Func<HudState, bool> _healthBarVisible;
    private int _prevHealth = -1;
    private readonly VguiTickInterval _tick = new(50);

    /// <summary>`CFloatingHealthIcon( parent, name )` then `SetEntity`, as `AddFloatingHealthIcon` (:1434) makes one.</summary>
    /// <param name="viewport">`g_pClientMode->GetViewport()`.</param>
    /// <param name="entity">The target's entity index.</param>
    /// <param name="miniBoss">Whether the target is a mini-boss, which draws as a building (:1426).</param>
    /// <param name="healthBarVisible">`ShouldHealthBarBeVisible( m_hEntity, pLocalTFPlayer )`.</param>
    /// <param name="realTime">Now: `AddTickSignal( GetVPanel(), 50 )` first fires 50 ms on.</param>
    public TfFloatingHealthIcon(VguiPanel viewport, int entity, bool miniBoss, Func<HudState, bool> healthBarVisible, float realTime)
        : base(viewport, "HealthIcon")
    {
        ArgumentNullException.ThrowIfNull(healthBarVisible);

        _healthBarVisible = healthBarVisible;
        _tick.Start(VguiTickInterval.TimeMillis(realTime));
        Visible = false;
        (X, Y, Wide, Tall) = (0, 0, 128, 128);
        TargetHealth = new TfSpectatorGuiHealth(this, "SpectatorGUIHealth");

        // `SetEntity` (:1411).
        Entity = entity;
        TargetHealth.AllowAnimations = false;
        TargetHealth.HideHealthBonusImage();
        TargetHealth.Building = miniBoss;
    }

    /// <summary>`m_hEntity`.</summary>
    public int Entity { get; }

    /// <summary>`m_pTargetHealth`.</summary>
    public TfSpectatorGuiHealth TargetHealth { get; }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:1446): its `.res`, then hidden.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/HealthIconPanel.res", context);
        Visible = false;
    }

    /// <summary>The 50 ms tick signal: `OnTick` when one is due.</summary>
    /// <param name="state">The frame.</param>
    public void Tick(HudState state)
    {
        if (_tick.Due(HudViewport.TimeMillis(state)))
        {
            OnTick(state);
        }
    }

    /// <summary>`CFloatingHealthIcon::IsVisible` (:1547): hidden to an observer and under the match summary, whatever the flag.</summary>
    /// <param name="state">The frame.</param>
    /// <returns>Whether it counts as visible.</returns>
    public bool IsVisibleNow(HudState state) => state.ObserverMode <= ObserverModes.None && !state.Rules.ShowMatchSummary && Visible;

    /// <summary>`SetVisible` (:1535): showing it places it first.</summary>
    /// <param name="state">The frame.</param>
    /// <param name="visible">Whether to show it.</param>
    public void SetVisible(HudState state, bool visible)
    {
        if (visible)
        {
            CalculatePosition(state);
        }

        Visible = visible;
    }

    /// <summary>`CalculatePosition` (:1510): centred above the target's hull, `tf_healthicon_height_offset` (10) higher.</summary>
    /// <param name="state">The frame.</param>
    /// <returns>Whether the target could be placed.</returns>
    public bool CalculatePosition(HudState state)
    {
        if (!state.HasLocalPlayer || state.WorldToScreen is not { } matrix)
        {
            return false;
        }

        // `VEC_HULL_MAX_SCALED`, a player's hull whatever it is over: its top times `GetModelScale()` (tf_hud_target_id.cpp:1525),
        // and `GetHealthBarHeightOffset()`, the base's 0 but for a robot (c_baseentity.h:521).
        (float X, float Y, float Z)? top = (state.Player(Entity), state.IdEntity(Entity)) switch
        {
            ({ } player, _) => (player.X, player.Y, player.Z + (HullMaxZ * (player.ModelScale ?? 1f))),
            (_, { Position: { } at } robot) => (at.X, at.Y, at.Z + HullMaxZ + robot.HealthBarHeight),
            _ => null,
        };

        if (top is not { } over)
        {
            return false;
        }

        (_, int x, int y) = HudSpace.GetVectorInHudSpace(matrix, (over.X, over.Y, over.Z + 10f), ScreenWide(), ScreenTall());

        (X, Y) = (x - (Wide / 2), y - Tall);
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>`Paint` (:1501): drawn only where it could be placed.</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        if (HudViewport.Of(this) is not { } viewport || !CalculatePosition(viewport.State))
        {
            return;
        }

        base.Paint(surface, context);
    }

    /// <summary>`OnTick` (:1457).</summary>
    private void OnTick(HudState state)
    {
        ScenePlayer? target = state.Player(Entity);
        SceneIdEntity? other = target is null ? state.IdEntity(Entity) : null;

        if (!_healthBarVisible(state) || (target is null && other is null) || target is { Conditions.IsStealthed: true })
        {
            SetVisible(state, false);
            return;
        }

        // "Defaults for all entities": `GetMaxHealth()` for both the max and the buffed max. Valve holds them in floats; every
        // one is a whole number of health, so ints compare them exactly.
        int health = target?.EntityHealth ?? other?.Health ?? 0;
        int maxHealth = target?.MaxHealth ?? other?.MaxHealth ?? 1;
        int maxBuffedHealth = maxHealth;

        if (target is { } player && player.Conditions.Has(PlayerConditions.Disguised) && player.IsEnemy)
        {
            int disguiseMax = HudViewport.Of(this)?.Scripts?.ClassMaxHealth(player.DisguiseClass ?? 0) ?? player.MaxHealth ?? 1;

            health = player.DisguiseHealth ?? 0;
            maxHealth = disguiseMax;
            maxBuffedHealth = HudState.GetMaxBuffedHealth(disguiseMax, disguiseMax, health);
        }

        if (health != _prevHealth)
        {
            TargetHealth.SetHealth(health, maxHealth, maxBuffedHealth);
            _prevHealth = health;
        }
    }

    private int ScreenWide() => HudViewport.Of(this)?.Context?.ScreenWide ?? 640;

    private int ScreenTall() => HudViewport.Of(this)?.Context?.ScreenTall ?? 480;
}
