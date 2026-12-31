using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudStalemate` (tf_hud_stalemate.cpp): that sudden death began, and why, for fifteen seconds, B1309.</summary>
/// <remarks>Its `ShouldDraw` asks nothing of the HUD (:122), so what hides the rest leaves it.</remarks>
public sealed class TfHudStalemate : VguiEditablePanel, IHudElement
{
    /// <summary>The event it opens at (:75).</summary>
    public const string Opens = "teamplay_round_stalemate";

    /// <summary>`pszStalemateReasons` (:141), by `STALEMATE_JOIN_MID`, `STALEMATE_TIMER` and `STALEMATE_SERVER_TIMELIMIT`.</summary>
    private static readonly string[] Reasons = ["TF_suddendeath_join", "TF_suddendeath_timer", "TF_suddendeath_limit"];

    /// <summary>`m_flHideAt`, 0 for not up.</summary>
    private float _hideAt;

    /// <summary>`CHudStalemate( pElementName )` (:58).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudStalemate(HudViewport viewport)
        : base(viewport, "HudStalemate")
    {
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudStalemate";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` with what `OnTick` (:101) makes of the time.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _hideAt >= state.CurTime && _hideAt > 0f;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudStalemate.res", context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`FireGameEvent` (:84), and a seek's (D270): the last before where it lands, for what is left of its time.</summary>
    /// <param name="told">Why, and when it was told, or null for not at all.</param>
    /// <param name="state">The game state.</param>
    public void Show((int Reason, float At)? told, HudState state)
    {
        _hideAt = told is null ? 0f : told.Value.At + 15f;

        if (told is not { Reason: int reason })
        {
            return;
        }

        bool arena = state.Rules.GameType == SceneGameRules.GameTypeArena;
        string plain = reason == 0 ? "TF_suddendeath_mode" : "TF_suddendeath";
        Say("StalemateLabel", arena ? "TF_Arena_SuddenDeathPanel" : plain);

        if (arena && reason == 0)
        {
            Say("ReasonLabel", "TF_Arena_SuddenDeathPanelReason");
        }
        else if (!arena && reason >= 0 && reason < Reasons.Length)
        {
            Say("ReasonLabel", Reasons[reason]);
        }
    }

    private void Say(string label, string token) =>
        (FindChildByName(label) as VguiLabel)?.SetText(HudViewport.Of(this)?.Context?.Localize?.Invoke(token), null);
}
