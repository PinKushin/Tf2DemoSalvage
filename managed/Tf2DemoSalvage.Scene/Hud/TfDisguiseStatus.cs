using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CDisguiseStatus` (tf_hud_disguise_status.cpp): as whom a Spy goes, with what in his hand and how healthy he looks, B1309.</summary>
public sealed class TfDisguiseStatus : VguiEditablePanel, IHudElement
{
    private readonly TfSpectatorGuiHealth _health;
    private SceneItem? _named;

    /// <summary>`CDisguiseStatus( pElementName )` (:81).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfDisguiseStatus(VguiPanel viewport)
        : base(viewport, "DisguiseStatus") => _health = new TfSpectatorGuiHealth(this, "SpectatorGUIHealth");

    /// <inheritdoc/>
    public override string ClassName => "CDisguiseStatus";

    /// <inheritdoc/>
    /// <remarks>Set but never asked: its `ShouldDraw` does not call `CHudElement::ShouldDraw`.</remarks>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:143), whatever else hides the HUD.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => state.HasLocalPlayer && state.Conditions.Has(PlayerConditions.Disguised);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/DisguiseStatusPanel.res", context);
        PaintBackgroundEnabled = false;

        // `HideStatus` (:219), which nothing undoes for the model.
        if (FindChildByName("itemmodelpanel") is { } model)
        {
            model.Visible = false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>`ShowAndUpdateStatus` (:171) as the disguise changes, and `Paint` (:340), which asks for the name, the weapon and the health each frame.</remarks>
    protected override void OnThink()
    {
        base.OnThink();

        if (HudViewport.Of(this) is not { } viewport || !ShouldDraw(viewport.State) || viewport.State.Player(viewport.State.LocalIndex) is not { } spy)
        {
            return;
        }

        HudState state = viewport.State;

        // All four whatever the file says (:182-207).
        foreach (string part in (ReadOnlySpan<string>)["DisguiseStatusBG", "DisguiseNameLabel", "WeaponNameLabel", "SpectatorGUIHealth"])
        {
            if (FindChildByName(part) is { } child)
            {
                child.Visible = true;
            }
        }

        if (FindChildByName("DisguiseStatusBG") is TfImagePanel ground)
        {
            ground.LocalTeam = spy.DisguiseTeam ?? 0;
        }

        // `CheckName` (:253): one who has no name, or whom the client has no entity of, never having been near him, leaves him his own.
        string? worn = spy.DisguiseTarget is { } target && state.HeldPlayer(target) is not null ? state.Names?.GetValueOrDefault(target) : null;
        SetDialogVariable("disguisename", string.IsNullOrEmpty(worn) ? state.Names?.GetValueOrDefault(spy.EntityIndex) ?? string.Empty : worn);

        // `CheckWeapon` (:282): with none it says the last. Named once for each, for the viewport keeps only the last name it made.
        if (spy.DisguiseWeaponItem is { } weapon && weapon != _named)
        {
            string name = viewport.ItemName(weapon);
            SetDialogVariable("weaponname", name);
            _named = name.Length > 0 ? weapon : null;
        }

        // `CheckHealth` (:310), by `GetDisguiseMaxHealth` (tf_player_shared.cpp:8358) and `GetDisguiseMaxBuffedHealth` (:2296).
        int health = spy.DisguiseHealth ?? 0, most = viewport.Scripts?.ClassMaxHealth(spy.DisguiseClass ?? 0) ?? spy.MaxHealth ?? 1;
        _health.SetHealth(health, most, HudState.GetMaxBuffedHealth(most, most, health));
    }
}
