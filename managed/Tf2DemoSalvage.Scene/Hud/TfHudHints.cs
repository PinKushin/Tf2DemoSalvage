using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>What `CHudHintDisplay` and `CHudHintKeyDisplay` (hud_hintdisplay.cpp) have in common: lines of a server's text, each a label made as it comes, B1309.</summary>
public abstract class TfHintPanel : VguiPanel, IHudElement
{
    /// <summary>Makes the panel, on the viewport.</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="name">Its name.</param>
    private protected TfHintPanel(HudViewport viewport, string name)
        : base(viewport, name)
    {
    }

    /// <summary>`m_Labels`.</summary>
    private protected List<VguiLabel> Labels { get; } = [];

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`CHudElement::ShouldDraw`.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public virtual bool ShouldDraw(HudState state) => HudVisibility.ShouldDraw(state, this);

    /// <summary>A seek: none until it is heard of again, and none that still goes out.</summary>
    /// <param name="shows">The animation that shows it.</param>
    /// <param name="hides">The one that takes it away.</param>
    private protected void SeekReset(string shows, string hides)
    {
        if (HudViewport.Of(this) is { } viewport)
        {
            viewport.Animations.StopAnimationSequence(viewport, shows);
            viewport.Animations.StopAnimationSequence(viewport, hides);
        }

        DropLabels();
    }

    /// <summary>`m_Labels[i]->MarkForDeletion()` for each.</summary>
    private protected void DropLabels()
    {
        Labels.ForEach(static label => label.SetParent(null));
        Labels.Clear();
    }

    /// <summary>A label with neither ground nor border, as wide as its text, in this panel's color (:154-161, :517-643).</summary>
    /// <param name="text">The text.</param>
    /// <param name="font">Its font.</param>
    /// <param name="context">The scheme.</param>
    private protected void AddLabel(string text, VguiFontAmalgam? font, VguiContext context)
    {
        VguiLabel label = new(this, null);
        label.PerformApplySchemeSettings(context);
        label.SetText(text, null);
        label.SetFont(font);
        (label.PaintBackgroundEnabled, label.PaintBorderEnabled) = (false, false);
        label.SizeToContents();
        label.ContentAlignment = VguiAlignment.West;
        label.FgColor = FgColor;
        Labels.Add(label);
    }

    /// <summary>`msg.ReadString`, as far as its room.</summary>
    /// <param name="body">The body.</param>
    /// <param name="room">`sizeof( szString )`.</param>
    /// <returns>The text.</returns>
    private protected static string Read(ReadOnlySpan<byte> body, int room)
    {
        int end = body.IndexOf((byte)0);

        return Encoding.UTF8.GetString(body[..Math.Min(end < 0 ? body.Length : end, room - 1)]);
    }
}

/// <summary>`CHudHintDisplay` (hud_hintdisplay.cpp:71-345): a line of a server's in a dark box below the middle, `HintText`, for ten seconds.</summary>
public sealed class TfHudHintDisplay : TfHintPanel
{
    /// <summary>The event that says one too (:87).</summary>
    public const string Tells = "player_hintmessage";

    private readonly VguiLabel _ground;
    private VguiFontAmalgam? _font;
    private bool _again = true;

    /// <summary>`CHudHintDisplay( pElementName )` (:71).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudHintDisplay(HudViewport viewport)
        : base(viewport, "HudHintDisplay")
    {
        DeclareAnimationVar("text_xpos", VguiPanelVarType.ProportionalInt, "8");
        DeclareAnimationVar("text_ypos", VguiPanelVarType.ProportionalInt, "8");
        DeclareAnimationVar("center_x", VguiPanelVarType.ProportionalInt, "0");
        DeclareAnimationVar("center_y", VguiPanelVarType.ProportionalInt, "0");
        DeclareAnimationVar("HintSize", VguiPanelVarType.Real, "0");
        _ground = new VguiLabel(this, "HudHintDisplayLabel");
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudHintDisplay";

    /// <summary>`Reset` (:93).</summary>
    public void Reset()
    {
        HudViewport.Of(this)?.Animations.StartAnimationSequence("HintMessageHide");
        _again = true;
    }

    /// <summary>A seek: none until it is heard of again.</summary>
    public void SeekReset()
    {
        SeekReset("HintMessageShow", "HintMessageHide");
        SetAnimationValue("HintSize", 0f);
        _again = true;
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        FgColor = context.Scheme.GetColor("HintMessageFg", FgColor);
        _font = context.GetFont("HudHintText", proportional: true);
        _ground.BgColor = context.Scheme.GetColor("HintMessageBg", _ground.BgColor);
        _ground.SetAnimationValue("PaintBackgroundType", 2);
        _ground.SetSize(0, Tall);
    }

    /// <summary>`MsgFunc_HintText` (:262).</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);
        Show(Read(message.Body.Span, 255), state);
    }

    /// <summary>`LocalizeAndDisplay` (:288), which `FireGameEvent` (:275) asks for too.</summary>
    /// <param name="raw">The text as sent.</param>
    /// <param name="state">The game state.</param>
    public void Show(string raw, HudState state)
    {
        ArgumentNullException.ThrowIfNull(raw);

        if (HudViewport.Of(this) is not { Context: { } context } viewport)
        {
            return;
        }

        // `szBuf[128]` (:290) holds what is not one of the game's own words.
        string text = context.Localize?.Invoke(raw.TrimStart('#')) ?? raw[..Math.Min(raw.Length, 127)];

        if (text.Length == 0)
        {
            viewport.Animations.StartAnimationSequence("HintMessageHide");
            return;
        }

        DropLabels();

        // `SetHintText` (:117).
        for (int at = 0; at <= text.Length;)
        {
            int end = text.IndexOf('\n', at) is >= 0 and int found ? found : text.Length;

            // An empty line has a length of 0, which `UTIL_ReplaceKeyBindings` takes for none given (cdll_util.cpp:879): all the rest.
            string line = end > at ? text[at..end] : text[at..];
            AddLabel(TfKeyBindings.Replace(line, state.KeyLookupBinding, context.Localize), _font, context);
            at = end + 1;
        }

        PerformLayout();
        viewport.Animations.StartAnimationSequence("HintMessageShow");

        if (state.HasLocalPlayer && state.ConVars.GetBool("sv_hudhint_sound") && state.ConVars.GetBool("cl_hudhint_sound"))
        {
            viewport.SoundEmitter?.Invoke("Hud.Hint");
        }
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:172): the ground about the lines, as wide as `HintSize` lets it.</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();

        int widest = 0;

        foreach (VguiLabel label in Labels)
        {
            widest = Math.Max(widest, label.Wide);
        }

        int fontTall = _font?.Height ?? 0;
        int tall = (fontTall * Labels.Count) + (GetInt("text_ypos") * 2);
        int wide = (int)((widest + (GetInt("text_xpos") * 2)) * GetFloat("HintSize"));
        int x = Math.Max(Math.Sign(GetInt("center_x")) switch { < 0 => 0, > 0 => Wide - wide, _ => (Wide - wide) / 2 }, 0);
        int y = Math.Max(Math.Sign(GetInt("center_y")) switch { > 0 => 0, < 0 => Tall - tall, _ => (Tall - tall) / 2 }, 0);
        (_ground.X, _ground.Y) = (x, y);
        _ground.SetSize(Math.Min(wide, Wide), tall);

        for (int at = 0; at < Labels.Count; at++)
        {
            (Labels[at].X, Labels[at].Y) = ((int)((Wide - Labels[at].Wide) * 0.5), y + GetInt("text_ypos") + (at * fontTall));
        }
    }

    /// <inheritdoc/>
    /// <remarks>`OnThink` (:241): a layout for each frame its size is on its way, and one more.</remarks>
    protected override void OnThink()
    {
        Labels.ForEach(label => label.FgColor = FgColor);
        bool moves = GetFloat("HintSize") is not (0f or 1f);

        if (moves || _again)
        {
            _again = moves;
            InvalidateLayout();
        }
    }
}

/// <summary>`CHudHintKeyDisplay` (hud_hintdisplay.cpp:383-792): keys and what they do, at the right, `KeyHintText`, which a map's `env_hudhint` sends.</summary>
/// <remarks>*Limit*: it is gone after thirteen seconds, the last of them fading; a seek hears back twelve, so one that lands in that last second has none.</remarks>
public sealed class TfHudHintKeyDisplay : TfHintPanel
{
    private VguiFontAmalgam? _small, _large;
    private bool _fromRight, _fromBottom;
    private int _baseY;

    /// <summary>`CHudHintKeyDisplay( pElementName )` (:383).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudHintKeyDisplay(HudViewport viewport)
        : base(viewport, "HudHintKeyDisplay")
    {
        DeclareAnimationVar("text_xpos", VguiPanelVarType.ProportionalFloat, "8");
        DeclareAnimationVar("text_ypos", VguiPanelVarType.ProportionalFloat, "8");
        DeclareAnimationVar("text_xgap", VguiPanelVarType.ProportionalFloat, "8");
        DeclareAnimationVar("text_ygap", VguiPanelVarType.ProportionalFloat, "8");
        DeclareAnimationVar("YOffset", VguiPanelVarType.ProportionalFloat, "0");
        SetAnimationValue("alpha", 0f);
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudHintKeyDisplay";

    /// <summary>`Reset` (:402).</summary>
    public void Reset() => SetAnimationValue("alpha", 0f);

    /// <summary>A seek: none until it is heard of again.</summary>
    public void SeekReset()
    {
        SeekReset("KeyHintMessageShow", "KeyHintMessageHide");
        Reset();
    }

    /// <summary>`ShouldDraw` (:424): while there is any of it to see.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public override bool ShouldDraw(HudState state) => GetFloat("alpha") > 0f && base.ShouldDraw(state);

    /// <inheritdoc/>
    /// <remarks>`IsRightAligned` and `IsBottomAligned` are what the layout's places begin with (Panel.cpp).</remarks>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        base.ApplySettings(block, context);
        _fromRight = From(block, "xpos");
        _fromBottom = From(block, "ypos");
        _baseY = Y;

        static bool From(KeyValuesTree block, string key) => block.Find(key)?.Value is { Length: > 0 } place && place[0] is 'r' or 'R';
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        _small = context.GetFont("HudHintTextSmall", proportional: true);
        _large = context.GetFont("HudHintTextLarge", proportional: true);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`MsgFunc_KeyHintText` (:763): one string and no other number of them.</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.ByteAt(0) == 1 && HudViewport.Of(this) is { Context: { } context } viewport)
        {
            bool shows = SetHintText(Read(message.Body.Span[1..], 2048), state, context);
            viewport.Animations.StartAnimationSequence(shows ? "KeyHintMessageShow" : "KeyHintMessageHide");
        }
    }

    /// <inheritdoc/>
    /// <remarks>`OnThink` (:432).</remarks>
    protected override void OnThink()
    {
        Labels.ForEach(label => label.FgColor = FgColor);
        Y = (int)(_baseY + GetFloat("YOffset"));
    }

    /// <summary>`SetHintText` (:455): the text cut at each `%`, every other piece the name of a command and drawn as its key, in two columns.</summary>
    private bool SetHintText(string raw, HudState state, VguiContext context)
    {
        if (raw.Length == 0)
        {
            return false;
        }

        DropLabels();

        string? found = context.Localize?.Invoke(raw.TrimStart('#'));

        if (string.IsNullOrEmpty(found) && raw[0] == '#')
        {
            return false;
        }

        string text = string.IsNullOrEmpty(found) ? raw[..Math.Min(raw.Length, 255)] : found;

        for (int at = 0; at < text.Length;)
        {
            bool command = text[at] == '%';
            at += command ? 1 : 0;
            int end = text.IndexOf('%', at) is >= 0 and int next ? next : text.Length;
            string piece = text[at..end];
            at = end + (command ? 1 : 0);
            AddLabel(command ? TfKeyBindings.Replace($"%{piece}%", state.KeyLookupBinding, context.Localize) : piece, command ? _large : _small, context);
        }

        Place();
        return true;
    }

    /// <summary>The two columns, and the panel about them, held at the side the layout holds it by (:682-757).</summary>
    private void Place()
    {
        int first = 0, second = 0;

        for (int at = 0; at < Labels.Count; at++)
        {
            (first, second) = at % 2 == 0 ? (Math.Max(first, Labels[at].Wide), second) : (first, Math.Max(second, Labels[at].Wide));
        }

        float left = GetFloat("text_xpos"), gap = GetFloat("text_ygap");
        int one = (int)left, two = (int)(left + first + GetFloat("text_xgap")), y = (int)GetFloat("text_ypos");

        for (int at = 0; at < Labels.Count; at += 2)
        {
            VguiLabel? beside = at + 1 < Labels.Count ? Labels[at + 1] : null;
            int row = Math.Max(Labels[at].Tall, beside?.Tall ?? 0);

            if (beside is not null)
            {
                (beside.X, beside.Y) = (two, y + ((row - beside.Tall) / 2));
            }

            (Labels[at].X, Labels[at].Y) = (one, y + ((row - Labels[at].Tall) / 2));
            y = (int)(y + (row + gap));
        }

        int wide = (int)(left + two + second);
        X -= _fromRight ? wide - Wide : 0;
        _baseY = Y - (_fromBottom ? y - Tall : 0);
        Y = _baseY;
        SetSize(wide, y);
    }
}
