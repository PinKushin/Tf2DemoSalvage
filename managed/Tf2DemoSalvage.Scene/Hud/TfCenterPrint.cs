using System;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CCenterStringLabel` (vgui_centerstringpanel.cpp): the line a server prints in the middle of the screen, a `TextMsg` to `HUD_PRINTCENTER`, B1309.</summary>
/// <remarks>
/// It hangs on the client's tools' panel and not on the HUD's (vgui_int.cpp:204), so its font is `resource/SourceScheme.res`'s and `cl_drawhud 0` leaves it. *Interpolated*: it
/// asks each frame whether it is over, where TF2's asks ten times a second.
/// </remarks>
public sealed class TfCenterPrint : VguiLabel
{
    /// <summary>`m_flCentertimeOff`.</summary>
    private float _until;

    /// <summary>`CCenterStringLabel( parent )` (:69).</summary>
    /// <param name="parent">The tools root.</param>
    public TfCenterPrint(VguiPanel parent)
        : base(parent, "CCenterStringLabel")
    {
        Visible = false;
        ContentAlignment = VguiAlignment.Center;
        PaintBackgroundEnabled = false;
    }

    /// <inheritdoc/>
    public override string ClassName => "CCenterStringLabel";

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
        SetFont(context.GetFont("Trebuchet24", proportional: true));
        FgColor = (255, 255, 255, 255);

        // `ComputeSize` (:109).
        int tall = (int)(context.ScreenTall * 0.3);
        (X, Y, Wide, Tall) = (0, (int)((context.ScreenTall * 0.35) - (tall / 2)), context.ScreenWide, tall);
    }

    /// <summary>`Print` (:163): the text, for `scr_centertime` from now.</summary>
    /// <param name="text">The text; null takes down what is up.</param>
    /// <param name="until">`gpGlobals->curtime` with `scr_centertime`.</param>
    public void Print(string? text, float until)
    {
        SetText(text, null);
        _until = text is null ? 0f : until;
    }

    /// <summary>`OnTick` (:199).</summary>
    /// <param name="now">`gpGlobals->curtime`.</param>
    public void Think(float now) => Visible = _until > now;
}
