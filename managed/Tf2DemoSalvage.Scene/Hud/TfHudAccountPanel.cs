using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudAccountPanel` (tf_hud_account.cpp:236-297): the metal of an Engineer, and what he gains and spends of it beside it, B1309.</summary>
/// <param name="viewport">The viewport.</param>
public sealed class TfHudAccountPanel(VguiPanel viewport) : TfAccountPanel(viewport, "CHudAccountPanel", "resource/UI/HudAccountPanel.res")
{
    /// <summary>`TF_CLASS_ENGINEER`.</summary>
    private const int Engineer = 9;

    /// <inheritdoc/>
    public override string ClassName => "CHudAccountPanel";

    /// <summary>`ShouldDraw` (:273): to a living Engineer, with a number or without.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public override bool ShouldDraw(HudState state)
    {
        if (!state.HasLocalPlayer || !state.Alive || state.PlayerClass != Engineer)
        {
            Items.Clear();
            return false;
        }

        return !HiddenByMode(state) && HudVisibility.ShouldDraw(state, this);
    }

    /// <summary>`player_account_changed` (:259), which the client fires itself as the local player's metal changes (c_tf_player.cpp:4800-4814), whatever his class.</summary>
    /// <param name="before">`old_account`.</param>
    /// <param name="now">`new_account`.</param>
    /// <param name="fired">The moment it is fired in.</param>
    /// <param name="state">The game state.</param>
    public void Change(int before, int now, HudGameEvent fired, HudState state)
    {
        Add(now - before, now >= before ? HealingColor(now - before) : TfDamageAccountPanel.DamageColor(state), fired);
        SetDialogVariable("metal", now);
    }

    /// <summary>A seek: he has what he has there, and no number tells of it.</summary>
    /// <param name="now">His metal.</param>
    public void SeekReset(int now)
    {
        SeekReset();
        SetDialogVariable("metal", now);
    }
}
