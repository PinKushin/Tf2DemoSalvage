using System;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CExRichText` (game/client/econ/econ_controls.cpp:586-920): a `RichText` whose `font` and `fgcolor` outlast the scheme, on no ground, read from its top.</summary>
/// <param name="parent">The parent, or null.</param>
/// <param name="name">The panel's name, or null.</param>
/// <remarks>*Not here*: its scroll bar's pictures, which show where the text is longer than the panel, and `SetBorder( "NoBorder" )`, of which it has none.</remarks>
public sealed class TfExRichText(VguiPanel? parent, string? name) : VguiRichText(parent, name)
{
    private string _font = string.Empty, _color = string.Empty;

    /// <inheritdoc/>
    public override string ClassName => "CExRichText";

    /// <inheritdoc/>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);
        _font = block.Find("font")?.Value ?? "Default";
        _color = block.Find("fgcolor")?.Value ?? "RichText.TextColor";
        Restyle(context);
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        Restyle(context);
        BgColor = context.Scheme.GetColor("Blank", (0, 0, 0, 0));
        UnusedScrollbarInvisible = true;
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:783): with a bar up, to the top.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();
        GotoTextStart();
    }

    private void Restyle(VguiContext context)
    {
        SetFont(context.GetFont(_font, true));
        SetFgColor(context.Scheme.GetColor(_color, (255, 255, 255, 255)));
    }
}

/// <summary>`CExLabel` (game/client/econ/econ_controls.cpp:531): a label whose `fgcolor` outlasts the scheme.</summary>
/// <param name="parent">The parent, or null.</param>
/// <param name="name">The panel's name, or null.</param>
public sealed class TfExLabel(VguiPanel? parent, string? name) : VguiLabel(parent, name)
{
    private string _color = string.Empty;

    /// <inheritdoc/>
    public override string ClassName => "CExLabel";

    /// <inheritdoc/>
    /// <remarks>`fgcolor`, else `Label.TextColor` — green where the scheme has neither.</remarks>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySettings(block, context);
        SetColorStr(block.Find("fgcolor")?.Value ?? "Label.TextColor", context);
    }

    /// <inheritdoc/>
    /// <remarks>"Reapply our custom color, so we stomp the base scheme's" — kept as `"%d %d %d %d"` and looked up again.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        SetColorStr(_color, context);
    }

    /// <summary>`CExLabel::SetColorStr` (econ_controls.cpp): a scheme color by name, kept to be reapplied with the scheme.</summary>
    /// <param name="color">The scheme color's name.</param>
    /// <param name="context">The scheme.</param>
    public void SetColorStr(string color, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        (byte red, byte green, byte blue, byte alpha) = context.Scheme.GetColor(color, (0, 255, 0, 255));

        SetColorStr((red, green, blue, alpha));
    }

    /// <summary>`CExLabel::SetColorStr( Color )`: the color itself, kept as `"%d %d %d %d"` to be reapplied with the scheme.</summary>
    /// <param name="color">The color.</param>
    public void SetColorStr((byte Red, byte Green, byte Blue, byte Alpha) color)
    {
        _color = string.Create(CultureInfo.InvariantCulture, $"{color.Red} {color.Green} {color.Blue} {color.Alpha}");
        FgColor = color;
    }
}

/// <summary>`CTFImagePanel` (game/client/tf/vgui/tf_imagepanel.cpp): a scalable image whose image follows the local team.</summary>
/// <remarks>
/// `teambg_0` to `teambg_3` (`TF_TEAM_COUNT`) name an image per team; `UpdateBGImage` sets the local player's when it has
/// one and leaves `image` otherwise. `localplayer_changeteam` runs it again — here, setting <see cref="LocalTeam"/>.
/// </remarks>
/// <param name="parent">The parent, or null.</param>
/// <param name="name">The panel's name, or null.</param>
public sealed class TfImagePanel(VguiPanel? parent, string? name) : VguiScalableImagePanel(parent, name)
{
    private readonly string[] _teamBg = ["", "", "", ""];
    private int _localTeam;
    private bool _teamRead;

    /// <inheritdoc/>
    public override string ClassName => "CTFImagePanel";

    /// <summary>`m_iBGTeam`: the local player's team, `TEAM_UNASSIGNED` without one.</summary>
    public int LocalTeam
    {
        get => _localTeam;
        set
        {
            _teamRead = true;
            _localTeam = value;
            UpdateBGImage();
        }
    }

    /// <inheritdoc/>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        for (int team = 0; team < _teamBg.Length; team++)
        {
            _teamBg[team] = block.Find(string.Create(CultureInfo.InvariantCulture, $"teambg_{team}"))?.Value ?? string.Empty;
        }

        // The constructor's `GetLocalPlayer()->GetTeamNumber()` (tf_imagepanel.cpp:36): read ONCE, on the first settings
        // pass, because the panel has no viewport before it. A reload keeps the team the event set (:79-84).
        if (!_teamRead && HudViewport.Of(this) is { } viewport)
        {
            _teamRead = true;
            _localTeam = viewport.State.Team;
        }

        base.ApplySettings(block, context);
        UpdateBGImage();
    }

    private void UpdateBGImage()
    {
        if (_localTeam >= 0 && _localTeam < _teamBg.Length && _teamBg[_localTeam].Length > 0)
        {
            SetImage(_teamBg[_localTeam]);
        }
    }
}
