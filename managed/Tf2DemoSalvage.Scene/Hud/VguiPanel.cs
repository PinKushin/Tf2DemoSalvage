using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`IPanelAnimationPropertyConverter`'s type names (Panel.cpp:6243, `InitPropertyConverters`).</summary>
public enum VguiPanelVarType
{
    /// <summary>`float`: `atof`.</summary>
    Real,

    /// <summary>`int`: `atoi`.</summary>
    Whole,

    /// <summary>`Color`: a scheme colour name, else transparent black.</summary>
    Color,

    /// <summary>`bool`: `atoi` non-zero; a default of `true` too.</summary>
    Bool,

    /// <summary>`string` or `char`.</summary>
    Text,

    /// <summary>`HFont`: `IScheme::GetFont` at the panel's proportionality.</summary>
    Font,

    /// <summary>`proportional_float`: scaled through an int, **whether or not the panel is proportional**.</summary>
    ProportionalFloat,

    /// <summary>`proportional_int`: scaled, whether or not the panel is proportional.</summary>
    ProportionalInt,

    /// <summary>`proportional_xpos`: `ComputePos` across the parent (proportional) or screen.</summary>
    ProportionalXPos,

    /// <summary>`proportional_ypos`: `ComputePos` down the parent (proportional) or screen.</summary>
    ProportionalYPos,

    /// <summary>`proportional_width`: `ComputeWide`, `o` answering 0.</summary>
    ProportionalWidth,

    /// <summary>`proportional_height`: `ComputeTall`, `o` answering 0.</summary>
    ProportionalHeight,

    /// <summary>`textureid`: a texture name, or null for none.</summary>
    TextureId,
}

/// <summary>`vgui::Panel`, the part a `.res` file and a scheme set — ported from `vgui_controls/Panel.cpp`.</summary>
/// <remarks>
/// **Published source**: `vgui_controls` is statically linked into TF2's `client.dll`, and the SDK's copy is TF2's. What
/// lives behind `ipanel()` and `scheme()` is `vgui2.dll`, closed, and comes in through <see cref="VguiContext"/>.
/// Input, navigation, tooltips, drag and drop and build mode are not modelled: a demo's HUD takes no input.
/// </remarks>
public class VguiPanel
{
    private readonly List<VguiPanel> _children = [];
    private readonly List<AnimationVar> _animationVars = [];
    private readonly Dictionary<string, (byte, byte, byte, byte)> _colourOverrides = new(StringComparer.Ordinal);
    private readonly List<(string Key, Action<(byte, byte, byte, byte)> Set)> _overridableColors = [];
    private bool _needsDefaultSettings = true;
    private int _wide = 64;
    private int _tall = 24;

    // `Init` sets NEEDS_LAYOUT and NEEDS_SCHEME_UPDATE.
    private bool _needsLayout = true;
    private bool _needsSchemeUpdate = true;
    private short _zPos;
    private VguiBorder? _border;
    private VguiPanel? _pinSibling;
    private bool _proportional;

    /// <summary>`Panel( parent, panelName )`: `Init( 0, 0, 64, 24 )`, then the name, then the parent.</summary>
    /// <param name="parent">The parent, or null.</param>
    /// <param name="name">The panel's name, or null.</param>
    public VguiPanel(VguiPanel? parent, string? name)
    {
        Name = name ?? string.Empty;

        // Panel.h:937 — `Init` sets alpha 255 and the rest zero; the texture ids stay -1 until the defaults pass.
        DeclareAnimationVar("alpha", VguiPanelVarType.Real, "255", 255f);
        DeclareAnimationVar("PaintBackgroundType", VguiPanelVarType.Whole, "0");
        DeclareAnimationVar("Texture1", VguiPanelVarType.TextureId, "vgui/hud/8x800corner1");
        DeclareAnimationVar("Texture2", VguiPanelVarType.TextureId, "vgui/hud/8x800corner2");
        DeclareAnimationVar("Texture3", VguiPanelVarType.TextureId, "vgui/hud/8x800corner3");
        DeclareAnimationVar("Texture4", VguiPanelVarType.TextureId, "vgui/hud/8x800corner4");
        RegisterColorAsOverridable("fgcolor_override", color => FgColor = color);
        RegisterColorAsOverridable("bgcolor_override", color => BgColor = color);
        SetParent(parent);
    }

    /// <summary>`GetClassName`: what a `.res` names in `ControlName`.</summary>
    public virtual string ClassName => "Panel";

    /// <summary>`GetName`.</summary>
    public string Name { get; set; }

    /// <summary>`GetParent`.</summary>
    public VguiPanel? Parent { get; private set; }

    /// <summary>The children, in the order they were added.</summary>
    public IReadOnlyList<VguiPanel> Children => _children;

    /// <summary>X relative to the parent.</summary>
    public int X { get; set; }

    /// <summary>Y relative to the parent.</summary>
    public int Y { get; set; }

    /// <summary>Wide; 64 until set.</summary>
    /// <remarks>A change is `OnSizeChanged`, which `VPanel::SetSize` calls on the client panel.</remarks>
    public int Wide
    {
        get => _wide;
        set
        {
            if (_wide != value)
            {
                _wide = value;
                OnSizeChanged(_wide, _tall);
            }
        }
    }

    /// <summary>Tall; 24 until set.</summary>
    /// <remarks>A change is `OnSizeChanged`, which `VPanel::SetSize` calls on the client panel.</remarks>
    public int Tall
    {
        get => _tall;
        set
        {
            if (_tall != value)
            {
                _tall = value;
                OnSizeChanged(_wide, _tall);
            }
        }
    }

    /// <summary>`SetSize` (Panel.cpp:932): both at once, so `VPanel::SetSize` calls `OnSizeChanged` once for a change.</summary>
    /// <remarks>
    /// **Interpolated:** `VPanel::SetSize` is vgui2.dll's, not in the SDK; that it skips an unchanged size is this port's
    /// standing reading, which the <see cref="Wide"/> and <see cref="Tall"/> setters held before it.
    /// </remarks>
    /// <param name="wide">The wide.</param>
    /// <param name="tall">The tall.</param>
    public void SetSize(int wide, int tall)
    {
        if (_wide == wide && _tall == tall)
        {
            return;
        }

        (_wide, _tall) = (wide, tall);
        OnSizeChanged(_wide, _tall);
    }

    /// <summary>`Panel::OnSizeChanged` (Panel.cpp:1507): "our size changed so force us to layout again".</summary>
    /// <param name="newWide">The new wide.</param>
    /// <param name="newTall">The new tall.</param>
    /// <remarks>The <see cref="Wide"/> and <see cref="Tall"/> setters call it alone, as `SetWide` and `SetTall` do.</remarks>
    protected virtual void OnSizeChanged(int newWide, int newTall) => _needsLayout = true;

    /// <summary>`zpos`: paint order among siblings, kept as a `short`.</summary>
    /// <remarks>
    /// `VPanel_SetZPos` (vgui2.dll 0x18001c610) stores it and bubbles the panel through the parent's children, past a
    /// neighbour only while strictly out of order.
    /// </remarks>
    public int ZPos
    {
        get => _zPos;
        set
        {
            _zPos = (short)value;

            if (Parent is null)
            {
                return;
            }

            List<VguiPanel> siblings = Parent._children;
            int index = siblings.IndexOf(this);

            while (index > 0 && siblings[index - 1]._zPos > _zPos)
            {
                (siblings[index - 1], siblings[index]) = (siblings[index], siblings[index - 1]);
                index--;
            }

            while (index < siblings.Count - 1 && siblings[index + 1]._zPos < _zPos)
            {
                (siblings[index + 1], siblings[index]) = (siblings[index], siblings[index + 1]);
                index++;
            }
        }
    }

    /// <summary>`VPanel::MoveToFront` (vgui2.dll 0x18001c0a0): last among its siblings, then back past any of a higher `zpos`.</summary>
    public void MoveToFront()
    {
        if (Parent is null || Parent._children[^1] == this)
        {
            return;
        }

        Parent._children.Remove(this);
        Parent._children.Add(this);
        ZPos = _zPos;
    }

    /// <summary>`GetInset`: left, top, right, bottom.</summary>
    public (int Left, int Top, int Right, int Bottom) Inset { get; set; }

    /// <summary>`GetAbsPos` X, as the last solve left it.</summary>
    public int AbsX { get; internal set; }

    /// <summary>`GetAbsPos` Y, as the last solve left it.</summary>
    public int AbsY { get; internal set; }

    /// <summary>`GetClipRect`: left, top, right, bottom in screen pixels, as the last solve left it.</summary>
    public (int X0, int Y0, int X1, int Y1) ClipRect { get; internal set; }

    /// <summary>The sibling `pin_to_sibling` resolved to — cached once found, as `m_pinSibling` is.</summary>
    internal VguiPanel? PinSibling
    {
        get
        {
            // `m_pinSibling` is a handle: one deleted since is looked for again (B1309).
            if (_pinSibling?.Parent is null && PinToSibling is { } name)
            {
                _pinSibling = FindSiblingByName(name);
            }

            return _pinSibling;
        }
    }

    /// <summary>`PinToSibling`: a new name drops the cached sibling; the same name keeps it.</summary>
    /// <param name="sibling">The sibling's name, or null to unpin.</param>
    /// <param name="ownCorner">`pin_corner_to_sibling`, as `GetPinCornerFromString` reads it.</param>
    /// <param name="siblingCorner">`pin_to_sibling_corner`, likewise.</param>
    public void PinTo(string? sibling, string? ownCorner, string? siblingCorner)
    {
        PinCornerToSibling = PinCornerFromString(ownCorner);
        PinToSiblingCorner = PinCornerFromString(siblingCorner);

        if (_pinSibling is not null && sibling is not null && string.Equals(PinToSibling, sibling, StringComparison.Ordinal))
        {
            return;
        }

        PinToSibling = sibling;
        _pinSibling = null;
    }

    /// <summary>`FindSiblingByName`: the parent's children in paint order, case-insensitive — this panel included.</summary>
    private VguiPanel? FindSiblingByName(string name) =>
        Parent?._children.Find(sibling => string.Equals(sibling.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>`IsVisible`, and `SetVisible`, which is virtual (Panel.h).</summary>
    public virtual bool Visible { get; set; } = true;

    /// <summary>`IsEnabled`.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>`IsProportional`: inherited from the parent when parented, and pushed to the children when set.</summary>
    public bool Proportional
    {
        get => _proportional;
        set
        {
            _proportional = value;

            foreach (VguiPanel child in _children)
            {
                child.Proportional = value;
            }
        }
    }

    /// <summary>`PAINT_BACKGROUND_ENABLED`, on by default.</summary>
    public bool PaintBackgroundEnabled { get; set; } = true;

    /// <summary>`PAINT_BORDER_ENABLED`, on by default.</summary>
    public bool PaintBorderEnabled { get; set; } = true;

    /// <summary>`PAINT_ENABLED`, on by default.</summary>
    public bool PaintEnabled { get; set; } = true;

    /// <summary>`RoundedCorners`: `PANEL_ROUND_CORNER_*` bits, all four by default.</summary>
    public int RoundedCorners { get; set; } = 0xF;

    /// <summary>`SetBorder` / `GetBorder`: setting one takes its inset and its background type, clamped to 0..2.</summary>
    public VguiBorder? Border
    {
        get => _border;
        set
        {
            _border = value;
            Inset = value?.GetInset() ?? default;

            if (value is not null)
            {
                SetAnimationValue("PaintBackgroundType", Math.Clamp(value.BackgroundType, 0, 2));
            }
        }
    }

    /// <summary>`GetFgColor`.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) FgColor { get; set; }

    /// <summary>`GetBgColor`.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) BgColor { get; set; }

    /// <summary>`pin_to_sibling`: the sibling's name, or null.</summary>
    public string? PinToSibling { get; private set; }

    /// <summary>`pin_corner_to_sibling`: this panel's corner.</summary>
    public VguiPinCorner PinCornerToSibling { get; private set; }

    /// <summary>`pin_to_sibling_corner`: the sibling's corner.</summary>
    public VguiPinCorner PinToSiblingCorner { get; private set; }

    /// <summary>`AutoResize`.</summary>
    public int AutoResize { get; private set; }

    /// <summary>`PinCorner`.</summary>
    public VguiPinCorner PinCorner { get; private set; }

    /// <summary>`SetAutoResize`'s offsets: pinned X and Y, unpinned X and Y.</summary>
    public (int PinnedX, int PinnedY, int UnpinnedX, int UnpinnedY) AutoResizeOffsets { get; private set; }

    /// <summary>Whether `delete` ran on this panel: a `PHandle` to it, as every build group holds, is null (BuildGroup.cpp:1254).</summary>
    internal bool Deleted { get; private set; }

    /// <summary>`~Panel`: this panel and its children deleted.</summary>
    internal void MarkDeleted()
    {
        Deleted = true;

        foreach (VguiPanel child in _children)
        {
            child.MarkDeleted();
        }
    }

    /// <summary>`SetParent`: moves the panel, inherits the parent's proportionality, and joins its build group.</summary>
    /// <param name="parent">The new parent, or null.</param>
    public void SetParent(VguiPanel? parent)
    {
        Parent?._children.Remove(this);
        Parent = parent;

        if (parent is null)
        {
            return;
        }

        parent._children.Add(this);

        // VPanel::SetParent (vgui2.dll 0x18001c3e0) re-runs SetZPos with the CURRENT z (B552): a z-0 newcomer sinks
        // behind any higher-z sibling, and the .res zpos applied afterwards stops in front of an equal one.
        ZPos = _zPos;
        Proportional = parent.Proportional;
        parent.OnChildAdded(this);
    }

    /// <summary>`OnChildAdded`.</summary>
    /// <param name="child">The child just parented here.</param>
    protected virtual void OnChildAdded(VguiPanel child)
    {
    }

    /// <summary>`ApplySettings` (Panel.cpp:4340): the `.res` block for this panel.</summary>
    /// <param name="block">The block.</param>
    /// <param name="context">The scheme and screen.</param>
    public virtual void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(context);

        if (_needsDefaultSettings)
        {
            InitDefaultValues(context);
        }

        // `InternalApplySettings`: each key that names an animation variable sets it.
        foreach (KeyValuesTree key in block.Children)
        {
            if (FindAnimationVar(key.Name) is { } variable)
            {
                variable.Value = Convert(variable, block.Find(variable.Name)?.Value ?? string.Empty, context);
            }
        }

        int parentWide = context.ScreenWide;
        int parentTall = context.ScreenTall;

        if (Int(block, "proportionalToParent", 0) == 1 && Parent is not null)
        {
            (parentWide, parentTall) = (Parent.Wide, Parent.Tall);
        }

        (int wide, int tall) = PanelLayout.Sizes(
            block.Find("wide")?.Value, block.Find("tall")?.Value, Wide, Tall, parentWide, parentTall, Proportional, context.Scale, context.Normalize);

        X = PanelLayout.Position(block.Find("xpos")?.Value, X, wide, parentWide, Proportional, context.Scale);
        Y = PanelLayout.Position(block.Find("ypos")?.Value, Y, tall, parentTall, Proportional, context.Scale);

        if (block.Find("zpos") is not null)
        {
            ZPos = Int(block, "zpos", 0);
        }

        SetSize(wide, tall);
        ApplyAutoResizeSettings(block, context);

        if (Int(block, "IgnoreScheme", 0) != 0)
        {
            ApplySchemeSettings(context);
        }

        int state = Int(block, "visible", 1);

        if (state is 0 or 1)
        {
            Visible = state == 1;
        }

        Enabled = Int(block, "enabled", 1) != 0;

        if (Int(block, "paintbackground", -1) is int background and >= 0)
        {
            PaintBackgroundEnabled = background != 0;
        }

        if (Int(block, "paintborder", -1) is int border and >= 0)
        {
            PaintBorderEnabled = border != 0;
        }

        if (block.Find("border")?.Value is { Length: > 0 } borderName)
        {
            Border = context.Borders.Get(borderName);
        }

        if (Int(block, "RoundedCorners", -1) is int rounded and >= 0)
        {
            RoundedCorners = rounded;
        }

        if (block.Find("fieldName")?.Value is { } fieldName)
        {
            Name = fieldName;
        }

        PinTo(block.Find("pin_to_sibling")?.Value, block.Find("pin_corner_to_sibling")?.Value, block.Find("pin_to_sibling_corner")?.Value);

        foreach ((string key, _) in _overridableColors)
        {
            ApplyColourOverride(block, key, context);
        }

        ApplyOverridableColors();
    }

    /// <summary>`ApplySchemeSettings`: `Panel.FgColor` and `Panel.BgColor`, then any `.res` override put back.</summary>
    /// <param name="context">The scheme.</param>
    public virtual void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        (byte, byte, byte, byte) white = (255, 255, 255, 255);

        FgColor = context.Scheme.GetColor("Panel.FgColor", white);
        BgColor = context.Scheme.GetColor("Panel.BgColor", white);
        _needsSchemeUpdate = false;
        ApplyOverridableColors();
    }

    /// <summary>The scheme a tree's root carries for an immediate pass: the viewport's context, or null.</summary>
    protected virtual VguiContext? RootScheme => null;

    /// <summary>`GetScheme()` for an immediate scheme pass: this panel's or a parent's own, else the root's; null with none.</summary>
    /// <returns>The scheme.</returns>
    private VguiContext? TreeScheme()
    {
        for (VguiPanel? at = this; at is not null; at = at.Parent)
        {
            if ((at.SchemeContext ?? at.RootScheme) is { } scheme)
            {
                return scheme;
            }
        }

        return null;
    }

    /// <summary>`SetScheme`: this panel's own scheme — a second scheme file, such as `ChatScheme.res` — or null to inherit.</summary>
    public VguiContext? SchemeContext { get; set; }

    /// <summary>`GetScheme` (Panel.cpp): this panel's scheme, else the nearest parent's, else the one the traversal carries.</summary>
    /// <param name="fallback">The traversal's scheme.</param>
    /// <returns>The scheme this panel applies.</returns>
    public VguiContext EffectiveScheme(VguiContext fallback)
    {
        for (VguiPanel? at = this; at is not null; at = at.Parent)
        {
            if (at.SchemeContext is { } own)
            {
                return own;
            }
        }

        return fallback;
    }

    /// <summary>`PerformApplySchemeSettings` (Panel.cpp): the defaults if still pending, then the scheme once.</summary>
    /// <param name="context">The scheme.</param>
    public void PerformApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context = EffectiveScheme(context);

        if (_needsDefaultSettings)
        {
            InitDefaultValues(context);
        }

        if (!_needsSchemeUpdate)
        {
            return;
        }

        ApplySchemeSettings(context);
        ApplyOverridableColors();
    }

    /// <summary>`Think`: a visible panel lays out when it needs to, then `OnThink`.</summary>
    public void Think()
    {
        if (Visible && _needsLayout && !_needsSchemeUpdate)
        {
            // `InternalPerformLayout`: never before the scheme is applied.
            _needsLayout = false;
            PerformLayout();
        }

        OnThink();
    }

    /// <summary>`InvalidateLayout( layoutNow = false, reloadScheme )` (Panel.cpp:3906): lay out again at the next think.</summary>
    /// <param name="reloadScheme">Whether this panel and every child applies its scheme again — at once, as Valve's does (:3924).</param>
    /// <remarks>
    /// A panel under no scheme yet — not parented to a tree that has one — has nothing to apply, so its reload waits for the
    /// first traversal; the engine's panels always have a scheme, so that wait is this port's.
    /// </remarks>
    public void InvalidateLayout(bool reloadScheme = false)
    {
        _needsLayout = true;

        if (!reloadScheme)
        {
            return;
        }

        if (TreeScheme() is { } context)
        {
            InvalidateLayout(layoutNow: false, reloadScheme: true, context);
            return;
        }

        _needsSchemeUpdate = true;

        foreach (VguiPanel child in _children)
        {
            child.InvalidateLayout(reloadScheme: true);
        }
    }

    /// <summary>
    /// `InvalidateLayout( layoutNow, reloadScheme )` (Panel.cpp:3906) as Valve runs it: a reload makes every child reload
    /// and applies this panel's scheme at once, and `layoutNow` lays out at once unless a scheme is still pending (:3891).
    /// </summary>
    /// <param name="layoutNow">Whether to lay out now.</param>
    /// <param name="reloadScheme">Whether this panel and every child applies its scheme again.</param>
    /// <param name="context">The scheme the immediate pass applies.</param>
    /// <remarks>
    /// The two-argument form above defers the scheme to the next traversal, which Valve's does not; only callers that need
    /// Valve's immediacy use this one, so the deferral elsewhere is unchanged.
    /// </remarks>
    public void InvalidateLayout(bool layoutNow, bool reloadScheme, VguiContext context)
    {
        _needsLayout = true;

        if (reloadScheme)
        {
            _needsSchemeUpdate = true;

            // By index over the live list, as Valve's (:3915): an apply may add a child, visited too, or take one away.
            for (int i = 0; i < _children.Count; i++)
            {
                _children[i].InvalidateLayout(layoutNow, reloadScheme: true, context);
            }

            PerformApplySchemeSettings(context);
        }

        if (layoutNow && !_needsSchemeUpdate)
        {
            _needsLayout = false;
            PerformLayout();
        }
    }

    /// <summary>
    /// `Panel::OnCommand` (Panel.cpp:3960): "performlayout" and "reloadscheme" invalidate the layout; anything else goes
    /// to the action-signal targets, which no HUD panel here registers.
    /// </summary>
    /// <param name="command">The command, as `FireCommand` (AnimationController.cpp:763) hands it.</param>
    public virtual void OnCommand(string command)
    {
        if (string.Equals(command, "performlayout", StringComparison.OrdinalIgnoreCase))
        {
            InvalidateLayout();
        }
        else if (string.Equals(command, "reloadscheme", StringComparison.OrdinalIgnoreCase))
        {
            InvalidateLayout(reloadScheme: true);
        }
    }

    /// <summary>`FindChildByName( name, bRecurseDown )` (Panel.cpp): each child in order, and with recursion its subtree before the next.</summary>
    /// <param name="name">The child's name, compared without case.</param>
    /// <param name="recurseDown">Whether to search below the direct children.</param>
    /// <returns>The panel, or null.</returns>
    /// <remarks>The engine caches answers by name; a cached miss is dropped and searched again, so the cache changes nothing.</remarks>
    public VguiPanel? FindChildByName(string name, bool recurseDown = false)
    {
        foreach (VguiPanel child in _children)
        {
            if (string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return child;
            }

            if (recurseDown && child.FindChildByName(name, recurseDown: true) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>`REGISTER_COLOR_AS_OVERRIDABLE`: a `.res` key that sets this colour and wins over the scheme afterwards.</summary>
    /// <param name="key">The script name, such as `fgcolor_override`.</param>
    /// <param name="set">What the colour sets.</param>
    protected void RegisterColorAsOverridable(string key, Action<(byte, byte, byte, byte)> set) => _overridableColors.Add((key, set));

    /// <summary>The `DialogVariables` message: nothing, unless a control maps it.</summary>
    /// <param name="variables">The sending panel's dialog variables, as strings.</param>
    public virtual void OnDialogVariablesChanged(IReadOnlyDictionary<string, string> variables)
    {
    }

    /// <summary>`PerformLayout`: empty — a control places its parts here.</summary>
    protected virtual void PerformLayout()
    {
    }

    /// <summary>`OnThink`: empty — a control updates itself each frame here.</summary>
    protected virtual void OnThink()
    {
    }

    /// <summary>Declares a `CPanelAnimationVar`: a value a `.res` key and the animation controller both set by name.</summary>
    /// <param name="scriptName">The key, matched case-insensitively.</param>
    /// <param name="type">The converter.</param>
    /// <param name="defaultValue">The default, converted on the first `ApplySettings`.</param>
    /// <param name="initial">The value before the defaults pass — what the constructor leaves; zero when not given.</param>
    protected void DeclareAnimationVar(string scriptName, VguiPanelVarType type, string defaultValue, object? initial = null) =>
        _animationVars.Add(new AnimationVar(scriptName, type, defaultValue) { Value = initial ?? Zero(type) });

    /// <summary>Sets an animation variable by name — what a `.res` key, the animation controller or code does.</summary>
    /// <param name="name">The script name.</param>
    /// <param name="value">The value, of the variable's type.</param>
    public void SetAnimationValue(string name, object? value) =>
        (FindAnimationVar(name) ?? throw new ArgumentException($"{ClassName} declares no animation variable {name}.", nameof(name))).Value = value;

    /// <summary>`RequestInfo` (Panel.cpp:5448): this panel's animation variable of that name, else its parent's.</summary>
    /// <param name="name">The variable, compared without case.</param>
    /// <param name="context">The scheme, for proportional values.</param>
    /// <returns>Whether any panel up the chain answered, and what its converter's `GetData` put in — null when it put nothing.</returns>
    /// <remarks>
    /// Each converter's `GetData`: a float as a float, a proportional float or int normalised back to 480 tall, an int
    /// or bool as an int, a colour as a colour, a string, font or texture as a string. The position and size
    /// converters assert and put nothing, yet the request still counts as answered.
    /// </remarks>
    public (bool Answered, VguiKeyValue? Value) RequestInfo(string name, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (FindAnimationVar(name) is not { } variable)
        {
            return Parent?.RequestInfo(name, context) ?? (false, null);
        }

        VguiKeyValue? value = variable.Type switch
        {
            VguiPanelVarType.Real => VguiKeyValue.FromReal((float)variable.Value!),
            VguiPanelVarType.ProportionalFloat => VguiKeyValue.FromReal(context.Normalize((int)(float)variable.Value!)),
            VguiPanelVarType.Whole => new VguiKeyValue(VguiKeyValueType.Whole, Whole: (int)variable.Value!),
            VguiPanelVarType.ProportionalInt => new VguiKeyValue(VguiKeyValueType.Whole, Whole: context.Normalize((int)variable.Value!)),
            VguiPanelVarType.Bool => new VguiKeyValue(VguiKeyValueType.Whole, Whole: (bool)variable.Value! ? 1 : 0),
            VguiPanelVarType.Color => VguiKeyValue.FromColour(((byte, byte, byte, byte))variable.Value!),
            VguiPanelVarType.Text => new VguiKeyValue(VguiKeyValueType.Text, Text: (string?)variable.Value ?? string.Empty),
            VguiPanelVarType.TextureId => new VguiKeyValue(VguiKeyValueType.Text, Text: (string?)variable.Value ?? string.Empty),
            VguiPanelVarType.Font => new VguiKeyValue(VguiKeyValueType.Text),
            _ => null,
        };

        return (true, value);
    }

    /// <summary>`SetInfo` (Panel.cpp:5466): this panel's animation variable set through its converter; never the parent's.</summary>
    /// <param name="name">The variable, compared without case.</param>
    /// <param name="value">The value, of whatever type the sender set.</param>
    /// <param name="context">The scheme, screen and fonts.</param>
    /// <returns>Whether this panel has the variable.</returns>
    /// <remarks>
    /// Each converter's `SetData` reads the value as its own type: a float or int through `GetFloat`/`GetInt` (a colour
    /// reading 0), a proportional one scaled; a colour from the value's `GetString` as a scheme colour name, or its
    /// `GetColor` when that string is empty — so a float sent to a colour becomes the name "255.000000", which is no
    /// colour; a string, font, texture, position or size from `GetString`.
    /// </remarks>
    public bool SetInfo(string name, VguiKeyValue value, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (FindAnimationVar(name) is not { } variable)
        {
            return false;
        }

        variable.Value = variable.Type switch
        {
            VguiPanelVarType.Real => value.AsReal,
            VguiPanelVarType.ProportionalFloat => (float)context.Scale((int)value.AsReal),
            VguiPanelVarType.Whole => value.AsWhole,
            VguiPanelVarType.ProportionalInt => context.Scale(value.AsWhole),
            VguiPanelVarType.Bool => value.AsWhole != 0,
            VguiPanelVarType.Color => value.AsText is { Length: > 0 } colourName
                ? context.Scheme.GetColor(colourName, default)
                : value.AsColour,
            _ => Convert(variable, value.AsText, context),
        };

        return true;
    }

    private static object? Zero(VguiPanelVarType type) => type switch
    {
        VguiPanelVarType.Real or VguiPanelVarType.ProportionalFloat => 0f,
        VguiPanelVarType.Bool => false,
        VguiPanelVarType.Color => ((byte)0, (byte)0, (byte)0, (byte)0),
        VguiPanelVarType.Text => string.Empty,
        VguiPanelVarType.Font or VguiPanelVarType.TextureId => null,
        _ => 0,
    };

    /// <summary>Told how long each direct child took to paint, children included — an instrument, null in production use.</summary>
    public Action<VguiPanel, long>? ChildPainted { get; set; }

    /// <summary>`PaintTraverse` (Panel.cpp:1128).</summary>
    /// <param name="surface">The surface.</param>
    /// <param name="context">The scheme manager's scale.</param>
    /// <param name="repaint">Whether this panel draws; its children are traversed either way.</param>

    public void PaintTraverse(IVguiSurface surface, VguiContext context, bool repaint = true)
    {
        ArgumentNullException.ThrowIfNull(surface);

        if (!Visible)
        {
            return;
        }

        context = EffectiveScheme(context);

        float oldAlpha = surface.AlphaMultiplier;
        float newAlpha = oldAlpha * GetFloat("alpha") * 1.0f / 255.0f;
        (int x0, int y0, int x1, int y1) = ClipRect;

        if (x1 <= x0 || y1 <= y0)
        {
            repaint = false;
        }

        surface.AlphaMultiplier = newAlpha;

        VguiBorder? border = PaintBorderEnabled ? Border : null;
        bool borderFirst = Border?.PaintFirst ?? false;

        if (borderFirst && repaint && border is not null)
        {
            surface.PushMakeCurrent(this, false);
            border.Paint(surface, this, context);
            surface.PopMakeCurrent(this);
        }

        if (repaint)
        {
            if (PaintBackgroundEnabled)
            {
                surface.PushMakeCurrent(this, false);
                PaintBackground(surface, context);
                surface.PopMakeCurrent(this);
            }

            if (PaintEnabled)
            {
                surface.PushMakeCurrent(this, true);
                Paint(surface, context);
                surface.PopMakeCurrent(this);
            }
        }

        foreach (VguiPanel child in _children)
        {
            if (child.Visible)
            {
                long paintingAt = ChildPainted is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

                child.PaintTraverse(surface, context, repaint);

                ChildPainted?.Invoke(child, System.Diagnostics.Stopwatch.GetTimestamp() - paintingAt);
            }
        }

        if (repaint && !borderFirst && border is not null)
        {
            surface.PushMakeCurrent(this, false);
            border.Paint(surface, this, context);
            surface.PopMakeCurrent(this);
        }

        surface.AlphaMultiplier = oldAlpha;
    }

    /// <summary>`Paint`: empty on purpose — a control draws its content here.</summary>
    /// <param name="surface">The surface, made current with the inset.</param>
    /// <param name="context">The scheme manager's scale.</param>
    public virtual void Paint(IVguiSurface surface, VguiContext context)
    {
    }

    /// <summary>`PaintBackground` (Panel.cpp:1301), by `PaintBackgroundType`.</summary>
    /// <param name="surface">The surface, made current without inset.</param>
    /// <param name="context">The scheme manager's scale.</param>
    public virtual void PaintBackground(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);

        switch (GetInt("PaintBackgroundType"))
        {
            case 1:
                DrawTexturedBox(surface, 0, 0, Wide, Tall, BgColor);
                break;
            case 2:
                DrawBox(surface, context, 0, 0, Wide, Tall, BgColor);
                break;
            case 3:
                DrawBoxFade(surface, context, 0, 0, Wide, Tall, BgColor, 255, 0, horizontal: true);
                break;
            default:
                surface.DrawSetColor(BgColor);
                surface.DrawFilledRect(0, 0, Wide, Tall);
                break;
        }
    }

    /// <summary>`GetCornerTextureSize` (Panel.cpp:6412).</summary>
    private (int Wide, int Tall) CornerTextureSize(VguiContext context)
    {
        if (GetString("Texture1") is null)
        {
            return (0, 0);
        }

        // "Do not use the scheme for this, so it's screen space that affects the rounding always."
        int size = Proportional ? Math.Max(context.Scale(8) / 2, 8) : 8;

        return (size, size);
    }

    /// <summary>`DrawTexturedBox` (Panel.cpp:6674).</summary>
    private void DrawTexturedBox(IVguiSurface surface, int x, int y, int wide, int tall, (byte, byte, byte, byte) color)
    {
        if (GetString("Texture1") is not { } texture)
        {
            return;
        }

        surface.DrawSetColor(color);
        surface.DrawSetTexture(texture);
        surface.DrawTexturedRect(x, y, x + wide, y + tall);
    }

    /// <summary>`DrawBox` (Panel.cpp:6438): three strips, then each corner rounded by its texture or filled square.</summary>
    private protected void DrawBox(IVguiSurface surface, VguiContext context, int x, int y, int wide, int tall, (byte, byte, byte, byte) color)
    {
        if (CornerTextures() is not { } textures)
        {
            return;
        }

        (int cornerWide, int cornerTall) = CornerTextureSize(context);

        surface.DrawSetColor(color);
        surface.DrawFilledRect(x + cornerWide, y, x + wide - cornerWide, y + cornerTall);
        surface.DrawFilledRect(x, y + cornerTall, x + wide, y + tall - cornerTall);
        surface.DrawFilledRect(x + cornerWide, y + tall - cornerTall, x + wide - cornerWide, y + tall);

        Corner(surface, 0x1, textures[0], x, y, x + cornerWide, y + cornerTall);
        Corner(surface, 0x2, textures[1], x + wide - cornerWide, y, x + wide, y + cornerTall);
        Corner(surface, 0x4, textures[3], x, y + tall - cornerTall, x + cornerWide, y + tall);
        Corner(surface, 0x8, textures[2], x + wide - cornerWide, y + tall - cornerTall, x + wide, y + tall);
    }

    private void Corner(IVguiSurface surface, int bit, string texture, int x0, int y0, int x1, int y1)
    {
        if ((RoundedCorners & bit) != 0)
        {
            surface.DrawSetTexture(texture);
            surface.DrawTexturedRect(x0, y0, x1, y1);
        }
        else
        {
            surface.DrawFilledRect(x0, y0, x1, y1);
        }
    }

    /// <summary>`DrawBoxFade` (Panel.cpp:6525), not hollow.</summary>
    private void DrawBoxFade(
        IVguiSurface surface, VguiContext context, int x, int y, int wide, int tall, (byte, byte, byte, byte Alpha) color, int alpha0, int alpha1, bool horizontal)
    {
        if (CornerTextures() is not { } textures || surface.AlphaMultiplier == 0f)
        {
            return;
        }

        (int cornerWide, int cornerTall) = CornerTextureSize(context);

        surface.DrawSetColor(color);

        if (!horizontal)
        {
            surface.DrawFilledRectFade(x + cornerWide, y, x + wide - cornerWide, y + cornerTall, alpha0, alpha0, horizontal);
            surface.DrawFilledRectFade(x, y + cornerTall, x + wide, y + tall - cornerTall, alpha0, alpha1, horizontal);
            surface.DrawFilledRectFade(x + cornerWide, y + tall - cornerTall, x + wide - cornerWide, y + tall, alpha1, alpha1, horizontal);
        }
        else
        {
            surface.DrawFilledRectFade(x, y + cornerTall, x + cornerWide, y + tall - cornerTall, alpha0, alpha0, horizontal);
            surface.DrawFilledRectFade(x + cornerWide, y, x + wide - cornerWide, y + tall, alpha0, alpha1, horizontal);
            surface.DrawFilledRectFade(x + wide - cornerWide, y + cornerTall, x + wide, y + tall - cornerTall, alpha1, alpha1, horizontal);
        }

        float oldAlpha = color.Alpha;
        (byte, byte, byte, byte) first = color with { Alpha = (byte)(int)(oldAlpha * (alpha0 / 255.0f)) };
        (byte, byte, byte, byte) second = color with { Alpha = (byte)(int)(oldAlpha * (alpha1 / 255.0f)) };

        surface.DrawSetColor(first);
        surface.DrawSetTexture(textures[0]);
        surface.DrawTexturedRect(x, y, x + cornerWide, y + cornerTall);

        if (!horizontal)
        {
            surface.DrawSetTexture(textures[1]);
            surface.DrawTexturedRect(x + wide - cornerWide, y, x + wide, y + cornerTall);
            surface.DrawSetColor(second);
            surface.DrawSetTexture(textures[2]);
            surface.DrawTexturedRect(x + wide - cornerWide, y + tall - cornerTall, x + wide, y + tall);
            surface.DrawSetTexture(textures[3]);
            surface.DrawTexturedRect(x, y + tall - cornerTall, x + cornerWide, y + tall);
        }
        else
        {
            surface.DrawSetTexture(textures[3]);
            surface.DrawTexturedRect(x, y + tall - cornerTall, x + cornerWide, y + tall);
            surface.DrawSetColor(second);
            surface.DrawSetTexture(textures[1]);
            surface.DrawTexturedRect(x + wide - cornerWide, y, x + wide, y + cornerTall);
            surface.DrawSetTexture(textures[2]);
            surface.DrawTexturedRect(x + wide - cornerWide, y + tall - cornerTall, x + wide, y + tall);
        }
    }

    /// <summary>`Texture1`..`Texture4`, or null when any is unset — every box draw checks all four.</summary>
    private string[]? CornerTextures() =>
        GetString("Texture1") is { } one && GetString("Texture2") is { } two && GetString("Texture3") is { } three && GetString("Texture4") is { } four
            ? [one, two, three, four]
            : null;

    /// <summary>`Panel::SetAlpha` (Panel.cpp:1533).</summary>
    /// <param name="alpha">`m_flAlpha`.</param>
    public void SetAlpha(float alpha) => FindAnimationVar("alpha")!.Value = alpha;

    /// <summary>An animation variable's value as a float.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The value.</returns>
    public float GetFloat(string name) => (float)Var(name)!;

    /// <summary>An animation variable's value as an int.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The value.</returns>
    public int GetInt(string name) => (int)Var(name)!;

    /// <summary>An animation variable's value as a bool.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The value.</returns>
    public bool GetBool(string name) => (bool)Var(name)!;

    /// <summary>An animation variable's value as a colour.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The value.</returns>
    public (byte Red, byte Green, byte Blue, byte Alpha) GetColor(string name) => ((byte, byte, byte, byte))Var(name)!;

    /// <summary>An animation variable's value as a string, texture name or null.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The value.</returns>
    public string? GetString(string name) => (string?)Var(name);

    /// <summary>An animation variable's value as a font handle.</summary>
    /// <param name="name">The script name.</param>
    /// <returns>The handle, or null for handle 0.</returns>
    public VguiFontAmalgam? GetFont(string name) => (VguiFontAmalgam?)Var(name);

    private object? Var(string name) =>
        (FindAnimationVar(name) ?? throw new ArgumentException($"{ClassName} declares no animation variable {name}.", nameof(name))).Value;

    /// <summary>`FindPanelAnimationEntry`: the most derived declaration first.</summary>
    private AnimationVar? FindAnimationVar(string name)
    {
        for (int index = _animationVars.Count - 1; index >= 0; index--)
        {
            if (string.Equals(_animationVars[index].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return _animationVars[index];
            }
        }

        return null;
    }

    /// <summary>`InternalInitDefaultValues`: every variable from its default, once.</summary>
    private void InitDefaultValues(VguiContext context)
    {
        _needsDefaultSettings = false;

        for (int index = _animationVars.Count - 1; index >= 0; index--)
        {
            AnimationVar variable = _animationVars[index];

            variable.Value = variable.Type switch
            {
                VguiPanelVarType.Bool => string.Equals(variable.Default, "true", StringComparison.OrdinalIgnoreCase)
                    || PanelLayout.Atoi(variable.Default) != 0,

                // `InitFromDefault` resolves the default as a colour name, never through the `kv->GetColor` branch.
                VguiPanelVarType.Color => context.Scheme.GetColor(variable.Default, default),
                _ => Convert(variable, variable.Default, context),
            };
        }
    }

    /// <summary>A converter's `SetData`, from the key's string.</summary>
    private object? Convert(AnimationVar variable, string text, VguiContext context)
    {
        (int parentWide, int parentTall) = Proportional && Parent is not null
            ? (Parent.Wide, Parent.Tall)
            : (context.ScreenWide, context.ScreenTall);

        return variable.Type switch
        {
            VguiPanelVarType.Real => PanelLayout.Atof(text),
            VguiPanelVarType.Whole => PanelLayout.Atoi(text),
            VguiPanelVarType.Bool => PanelLayout.Atoi(text) != 0,
            VguiPanelVarType.Text => text,
            VguiPanelVarType.Font => context.GetFont(text, Proportional),
            VguiPanelVarType.Color => context.Scheme.GetColor(text, default),
            VguiPanelVarType.ProportionalFloat => (float)context.Scale((int)PanelLayout.Atof(text)),
            VguiPanelVarType.ProportionalInt => context.Scale(PanelLayout.Atoi(text)),
            VguiPanelVarType.ProportionalXPos => PanelLayout.Position(text, 0, Wide, parentWide, Proportional, context.Scale),
            VguiPanelVarType.ProportionalYPos => PanelLayout.Position(text, 0, Tall, parentTall, Proportional, context.Scale),
            VguiPanelVarType.ProportionalWidth => IsOtherAxis(text)
                ? 0
                : PanelLayout.Sizes(text, null, Wide, Tall, parentWide, parentTall, Proportional, context.Scale, context.Normalize).Wide,
            VguiPanelVarType.ProportionalHeight => IsOtherAxis(text)
                ? 0
                : PanelLayout.Sizes(null, text, Wide, Tall, parentWide, parentTall, Proportional, context.Scale, context.Normalize).Tall,
            VguiPanelVarType.TextureId => text.Length > 0 ? text : null,
            _ => throw new ArgumentOutOfRangeException(nameof(variable), variable.Type, null),
        };
    }

    /// <summary>`CProportionalWidthProperty` asserts on `o` and answers 0.</summary>
    private static bool IsOtherAxis(string text) => text.Length > 0 && text[0] is 'o' or 'O';

    /// <summary>`ApplyAutoResizeSettings` (Panel.cpp): the pinned and unpinned corner offsets against the parent.</summary>
    private void ApplyAutoResizeSettings(KeyValuesTree block, VguiContext context)
    {
        int autoResize = Int(block, "AutoResize", 0);
        VguiPinCorner corner = (VguiPinCorner)Int(block, "PinCorner", 0);
        (int parentWide, int parentTall) = Parent is null ? (Wide, Tall) : (Parent.Wide, Parent.Tall);
        int right = X + Wide - parentWide;
        int bottom = Y + Tall - parentTall;

        (int pinnedX, int pinnedY, int unpinnedX, int unpinnedY) = corner switch
        {
            VguiPinCorner.TopLeft => (X, Y, right, bottom),
            VguiPinCorner.TopRight => (right, Y, X, bottom),
            VguiPinCorner.BottomLeft => (X, bottom, right, Y),
            VguiPinCorner.BottomRight => (right, bottom, X, Y),
            _ => (0, 0, 0, 0),
        };

        pinnedX = Offset(block, "PinnedCornerOffsetX", pinnedX, context);
        pinnedY = Offset(block, "PinnedCornerOffsetY", pinnedY, context);
        unpinnedX = Offset(block, "UnpinnedCornerOffsetX", unpinnedX, context);
        unpinnedY = Offset(block, "UnpinnedCornerOffsetY", unpinnedY, context);

        if (autoResize == 0)
        {
            (unpinnedX, unpinnedY) = (0, 0);
        }

        AutoResize = autoResize;
        PinCorner = corner;
        AutoResizeOffsets = (pinnedX, pinnedY, unpinnedX, unpinnedY);
    }

    /// <summary>An offset override: scaled on a proportional panel, as written otherwise.</summary>
    private int Offset(KeyValuesTree block, string key, int fallback, VguiContext context)
    {
        if (block.Find(key) is null)
        {
            return fallback;
        }

        int value = Int(block, key, 0);

        return Proportional ? context.Scale(value) : value;
    }

    /// <summary>The overridable-colour loop at the end of `ApplySettings`.</summary>
    private void ApplyColourOverride(KeyValuesTree block, string key, VguiContext context)
    {
        if (block.Find(key)?.Value is not { } text)
        {
            return;
        }

        if (text.Length > 0 && (text[0] == '.' || char.IsAsciiDigit(text[0])))
        {
            // `sscanf( "%f %f %f %f" )` into zeroed floats, each cast to `unsigned char`.
            Span<float> channels = stackalloc float[4];
            PanelLayout.ScanFloats(text, channels);

            _colourOverrides[key] = ((byte)channels[0], (byte)channels[1], (byte)channels[2], (byte)channels[3]);
        }
        else
        {
            _colourOverrides[key] = context.Scheme.GetColor(text, (255, 255, 255, 255));
        }
    }

    /// <summary>`ApplyOverridableColors`.</summary>
    private void ApplyOverridableColors()
    {
        foreach ((string key, Action<(byte, byte, byte, byte)> set) in _overridableColors)
        {
            if (_colourOverrides.TryGetValue(key, out (byte, byte, byte, byte) color))
            {
                set(color);
            }
        }
    }

    /// <summary>`GetPinCornerFromString`: one character is `atoi`, else one of the eight names, else top left.</summary>
    private static VguiPinCorner PinCornerFromString(string? text)
    {
        if (text is null)
        {
            return VguiPinCorner.TopLeft;
        }

        if (text.Length == 1)
        {
            return (VguiPinCorner)PanelLayout.Atoi(text);
        }

        int index = Array.FindIndex(PinCornerStrings, name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));

        return index < 0 ? VguiPinCorner.TopLeft : (VguiPinCorner)index;
    }

    /// <summary>`g_PinCornerStrings` (Panel.cpp:54).</summary>
    private static readonly string[] PinCornerStrings =
    [
        "PIN_TOPLEFT", "PIN_TOPRIGHT", "PIN_BOTTOMLEFT", "PIN_BOTTOMRIGHT",
        "PIN_CENTER_TOP", "PIN_CENTER_RIGHT", "PIN_CENTER_BOTTOM", "PIN_CENTER_LEFT",
    ];

    /// <summary>`KeyValues::GetInt` on a string value: `atoi`.</summary>
    private protected static int Int(KeyValuesTree block, string key, int fallback) =>
        block.Find(key)?.Value is { } value ? PanelLayout.Atoi(value) : fallback;

    private sealed class AnimationVar(string name, VguiPanelVarType type, string defaultValue)
    {
        public string Name { get; } = name;

        public VguiPanelVarType Type { get; } = type;

        public string Default { get; } = defaultValue;

        public object? Value { get; set; }

        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name} = {Value}");
    }
}

/// <summary>`Panel::PinCorner_e`, in `g_PinCornerStrings` order.</summary>
public enum VguiPinCorner
{
    /// <summary>`PIN_TOPLEFT`.</summary>
    TopLeft,

    /// <summary>`PIN_TOPRIGHT`.</summary>
    TopRight,

    /// <summary>`PIN_BOTTOMLEFT`.</summary>
    BottomLeft,

    /// <summary>`PIN_BOTTOMRIGHT`.</summary>
    BottomRight,

    /// <summary>`PIN_CENTER_TOP`.</summary>
    CenterTop,

    /// <summary>`PIN_CENTER_RIGHT`.</summary>
    CenterRight,

    /// <summary>`PIN_CENTER_BOTTOM`.</summary>
    CenterBottom,

    /// <summary>`PIN_CENTER_LEFT`.</summary>
    CenterLeft,
}
