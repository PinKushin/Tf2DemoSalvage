using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudScope` (game/client/tf/tf_hud_scope.cpp): the sniper scope over the whole screen (B998).</summary>
/// <remarks>
/// Four `Refract` quarters warp a copy of the frame, and black bars fill what a 4:3 scope leaves of the screen. It sits one
/// z-position behind the other elements, so the rest of the HUD draws inside it. The virtual reality arms are not carried.
/// </remarks>
public sealed class TfHudScope : VguiPanel, IHudElement
{
    private const string ClassicRifle = "CTFSniperRifleClassic";

    private int _screenWide = 640;
    private int _screenTall = 480;
    private bool _alternate;

    /// <summary>`CHudScope( pElementName )`: "HudScope", parented to the viewport.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudScope(VguiPanel viewport)
        : base(viewport, "HudScope")
    {
    }

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HidePlayerDead;

    /// <summary>None: `UnregisterForRenderGroup( "global" )`, so nothing that locks the rest of the HUD hides it.</summary>
    public IReadOnlyList<string> RenderGroups => [];

    /// <summary>
    /// Whose scope is shown (`CHudScope::ShouldDraw`, `CHudScopeCharge::Paint`): the local player's, or that of the player he
    /// watches through his eyes.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <returns>The player, or null.</returns>
    internal static ScenePlayer? Viewed(HudState state) => state.Player(ViewedIndex(state));

    /// <summary><see cref="Viewed"/>'s entity index, found as `CProxySniperRifleCharge::OnBind` finds it too.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The index.</returns>
    public static int ViewedIndex(HudState state) =>
        state.ObserverTarget != 0 && state.ObserverMode == ObserverModes.InEye ? state.ObserverTarget : state.LocalIndex;

    /// <summary>`CHudScope::ShouldDraw`: while that player is zoomed, with the Classic's own scope for the Classic.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether to draw.</returns>
    public bool ShouldDraw(HudState state)
    {
        if (Viewed(state) is not { } player || !player.Conditions.Has(PlayerConditions.Zoomed))
        {
            return false;
        }

        // With no weapon the last one's scope stays.
        if (player.ActiveWeaponItem() is { } weapon)
        {
            _alternate = weapon.ClassName == ClassicRifle;
        }

        return HudVisibility.ShouldDraw(state, this);
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
        (_screenWide, _screenTall) = (context.ScreenWide, context.ScreenTall);
        (X, Y, Wide, Tall) = (0, 0, _screenWide, _screenTall);
        ZPos = -1;
    }

    /// <inheritdoc/>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        surface.UpdateRefractTexture();

        int xMid = _screenWide / 2;
        int yMid = _screenTall / 2;
        (int wide, int tall) = _screenWide > _screenTall ? (_screenTall * 4 / 3, _screenTall) : (_screenWide, _screenWide * 3 / 4);
        int xLeft = xMid - (wide / 2);
        int xRight = xMid + (wide / 2);
        int yTop = yMid - (tall / 2);
        int yBottom = yMid + (tall / 2);

        // The ordinary scope's upper right quarter overlaps its neighbors by a pixel; the Classic's does not.
        int overlap = _alternate ? 0 : 1;

        surface.DrawSetColor((0, 0, 0, 255));
        Quarter(surface, "ul", xLeft, yTop, xMid, yMid);
        Quarter(surface, "ur", xMid - overlap, yTop, xRight, yMid + overlap);
        Quarter(surface, "lr", xMid, yMid, xRight, yBottom);
        Quarter(surface, "ll", xLeft, yMid, xMid, yBottom);

        if (xLeft > 0)
        {
            surface.DrawFilledRect(0, 0, xLeft, _screenTall);
        }

        if (_screenWide > xRight)
        {
            surface.DrawFilledRect(xRight, 0, _screenWide, _screenTall);
        }

        if (yTop > 0)
        {
            surface.DrawFilledRect(0, 0, _screenWide, yTop);
        }

        if (_screenTall > yBottom)
        {
            surface.DrawFilledRect(0, yBottom, _screenWide, _screenTall);
        }
    }

    private void Quarter(IVguiSurface surface, string corner, int left, int top, int right, int bottom)
    {
        const float Near = 0.5f / 256f;
        const float Far = 1f - Near;

        surface.DrawSetTexture((_alternate ? "HUD/scope_sniper_alt_" : "HUD/scope_sniper_") + corner);
        surface.DrawTexturedPolygon(
        [
            new VguiVertex(left, top, Near, Near),
            new VguiVertex(right, top, Far, Near),
            new VguiVertex(right, bottom, Far, Far),
            new VguiVertex(left, bottom, Near, Far),
        ]);
    }
}

/// <summary>`CHudScopeCharge` (game/client/tf/tf_hud_scope.cpp): the rifle's charge, beside the crosshair (B998).</summary>
/// <remarks>
/// The charge is a material proxy's: `SniperRifleCharge` slides the base texture's window along its strip
/// (tf_weapon_sniperrifle.cpp:1317-1373). A player is sent only his own rifle's
/// (`SendProxy_SendLocalWeaponDataTable`, :71), but a SourceTV recording holds every rifle's, so a watched player's shows.
/// </remarks>
public sealed class TfHudScopeCharge : VguiPanel, IHudElement
{
    /// <summary>`TF_WEAPON_SNIPERRIFLE_DAMAGE_MAX`.</summary>
    private const float FullCharge = 150f;

    /// <summary>`CHudScopeCharge( pElementName )`: "HudScopeCharge", parented to the viewport.</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudScopeCharge(VguiPanel viewport)
        : base(viewport, "HudScopeCharge")
    {
    }

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HidePlayerDead;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
    }

    /// <summary>`CProxySniperRifleCharge::OnBind`'s `$basetexturetransform` (tf_weapon_sniperrifle.cpp:1351-1371).</summary>
    /// <param name="chargedDamage">`m_flChargedDamage`.</param>
    /// <returns>A window a quarter of the strip tall, moved by the charge.</returns>
    public static TextureTransform ChargeTransform(float chargedDamage)
    {
        float charge = ((1f - (chargedDamage / FullCharge)) * 0.8f) + 0.6f;

        // Moved to the center, a quarter as tall, moved back, then down by the charge.
        return new TextureTransform((1f, 0f, 0f, 0f), (0f, 0.25f, 0f, (-0.5f * 0.25f) + 0.5f + charge));
    }

    /// <inheritdoc/>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        HudViewport? viewport = HudViewport.Of(this);

        if (viewport is null || TfHudScope.Viewed(viewport.State) is not { } player || !player.Conditions.Has(PlayerConditions.Zoomed)
            || player.ActiveWeaponItem() is not { } weapon)
        {
            return;
        }

        // `IsJarateRifle()`: `GetJarateTimeInternal() > 0`, which is above zero whenever the attribute is (:1210-1235).
        bool jarate = (viewport.WeaponAttribute?.Invoke(player, weapon, "jarate_duration", 0f) ?? 0f) > 0f;

        surface.DrawSetColor((255, 255, 255, 255));
        surface.DrawSetTexture(jarate ? "HUD/sniperscope_numbers_jar" : "HUD/sniperscope_numbers");
        surface.DrawTexturedRect(0, 0, Wide, Tall, ChargeTransform(viewport.State.ChargedDamage));
    }
}
