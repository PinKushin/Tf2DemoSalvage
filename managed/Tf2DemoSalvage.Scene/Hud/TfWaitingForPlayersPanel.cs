using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFWaitingForPlayersPanel` (tf_hud_waitingforplayers_panel.cpp): that the server waits for players, and that it is about to begin, B1309.</summary>
/// <remarks>
/// Its `ShouldDraw` asks nothing of the HUD (:122), so what hides the rest leaves it. No server of the five builds looked at sends its events by itself; a
/// server's plugin can.
/// </remarks>
public sealed class TfWaitingForPlayersPanel : VguiEditablePanel, IHudElement
{
    private const string Begins = "teamplay_waiting_begins", AboutToEnd = "teamplay_waiting_abouttoend";

    private bool _up;

    /// <summary>`CTFWaitingForPlayersPanel( pElementName )` (:50).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfWaitingForPlayersPanel(HudViewport viewport)
        : base(viewport, "WaitingForPlayersPanel")
    {
    }

    /// <summary>What it listens for (:72-74); the third puts it away.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>([Begins, AboutToEnd, "teamplay_waiting_ends"], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ClassName => "CTFWaitingForPlayersPanel";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:122).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _up;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/WaitingForPlayersPanel.res", context);
    }

    /// <summary>`FireGameEvent` (:97), and a seek's (D270): the last before where it lands.</summary>
    /// <param name="name">The event's name, or null for none.</param>
    public void HandleGameEvent(string? name)
    {
        _up = name is Begins or AboutToEnd;

        if (_up)
        {
            FindChildByName("WaitingForPlayersLabel")?.Visible = name == Begins;
            FindChildByName("WaitingForPlayersEndingLabel")?.Visible = name == AboutToEnd;
        }
    }
}
