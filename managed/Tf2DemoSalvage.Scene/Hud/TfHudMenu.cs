using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudMenu` (menu.cpp): the list at the left a server's plugin has the recorder choose from, `ShowMenu`, B1309.</summary>
/// <remarks>
/// It is gone five seconds after it came, whatever the server asks (:112, menu.h:18), so a seek hears of it again. *Not here*: what he chose, which his own keys tell
/// (`SelectMenuItem`, :248) and running those is B901's question; the list goes as the server's next word says, or in time; and the names of `titles.txt` in it (:494), a file TF2 has not. *Differs*: it closes by the demo's clock
/// where TF2's asks the wall's, so a paused picture keeps it (D279).
/// </remarks>
public sealed class TfHudMenu : VguiPanel, IHudElement
{
    /// <summary>`MAX_MENU_STRING` (menu.cpp:25), of bytes there, and `MENU_SELECTION_TIMEOUT` (menu.h:18).</summary>
    private const int MostCharacters = 512;

    private const float Timeout = 5f;

    private readonly List<(string Text, bool Item)> _lines = [];
    private readonly StringBuilder _text = new();
    private bool _more, _shows;
    private float _since, _shutsAt = -1f;

    /// <summary>`CHudMenu( pElementName )` (:57).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudMenu(HudViewport viewport)
        : base(viewport, "HudMenu")
    {
        DeclareAnimationVar("OpenCloseTime", VguiPanelVarType.Real, "1");
        DeclareAnimationVar("Blur", VguiPanelVarType.Real, "0");
        DeclareAnimationVar("TextScane", VguiPanelVarType.Real, "1");
        DeclareAnimationVar("SelectionAlpha", VguiPanelVarType.Real, "255.0");
        DeclareAnimationVar("TextFont", VguiPanelVarType.Font, "MenuTextFont");
        DeclareAnimationVar("ItemFont", VguiPanelVarType.Font, "MenuItemFont");
        DeclareAnimationVar("MenuColor", VguiPanelVarType.Color, "MenuColor");
        DeclareAnimationVar("MenuItemColor", VguiPanelVarType.Color, "ItemColor");
        DeclareAnimationVar("MenuBoxColor", VguiPanelVarType.Color, "MenuBoxBg");
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudMenu";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`Reset` (:87): what came of a text whose rest is to come. It leaves the menu up.</summary>
    public void Reset()
    {
        _text.Clear();
        _more = false;
    }

    /// <summary>A seek: not up until it is heard of again.</summary>
    public void SeekReset()
    {
        Reset();
        _shows = false;
    }

    /// <summary>`ShouldDraw` (:126) and `OnThink` (:112).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state)
    {
        _shows = _shows && state.CurTime - _since <= Timeout && (_shutsAt <= 0f || _shutsAt > state.CurTime);
        return _shows && HudVisibility.ShouldDraw(state, this);
    }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:519): the whole screen.</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        base.ApplySchemeSettings(context);
        PaintBackgroundEnabled = false;
        X = 0;
        SetSize(context.ScreenWide, context.ScreenTall - Y);
    }

    /// <summary>`MsgFunc_ShowMenu` (:460): the keys that choose, for how long, whether more of the text is to come, and the text.</summary>
    /// <param name="message">The message.</param>
    /// <param name="state">The game state.</param>
    public void HandleUserMessage(SceneUserMessage message, HudState state)
    {
        ArgumentNullException.ThrowIfNull(message);

        VguiAnimationController? animations = HudViewport.Of(this)?.Animations;
        int seconds = (sbyte)message.ByteAt(2);
        bool more = message.ByteAt(3) != 0;
        _shutsAt = seconds > 0 ? GetFloat("OpenCloseTime") + seconds + state.CurTime : -1f;

        if ((message.ByteAt(0) | message.ByteAt(1)) == 0)
        {
            // `HideMenu` (:364).
            _shutsAt = state.CurTime + GetFloat("OpenCloseTime");
            animations?.StartAnimationSequence("MenuClose");
        }
        else
        {
            if (!_more)
            {
                _text.Clear();
            }

            ReadOnlySpan<byte> body = message.Body.Span[Math.Min(4, message.Body.Length)..];
            int end = body.IndexOf((byte)0);
            _text.Append(Encoding.UTF8.GetString(body[..(end < 0 ? body.Length : end)]));
            _text.Length = Math.Min(_text.Length, MostCharacters - 1);

            if (!more)
            {
                animations?.StartAnimationSequence("MenuOpen");
                Process(_text.ToString().Replace('\r', '\n'));
            }

            _shows = true;
            _since = state.CurTime;
        }

        _more = more;
    }

    /// <inheritdoc/>
    /// <remarks>`Paint` (:166).</remarks>
    public override void Paint(IVguiSurface surface, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(context);

        const int Left = 20, Border = 20;

        if (!_shows || GetFont("TextFont") is not { } words || GetFont("ItemFont") is not { } items)
        {
            return;
        }

        int widest = 0, height = 0;

        foreach ((string text, bool item) in _lines)
        {
            int width = 0;

            foreach (char letter in text)
            {
                width += surface.GetCharacterWidth(item ? items : words, letter);
            }

            widest = Math.Max(widest, width);
            height += surface.GetFontTall(item ? items : words);
        }

        float shown = GetFloat("SelectionAlpha") / 255f;
        int y = (int)((context.ScreenTall - height - Border) * 0.5f);
        DrawBox(surface, context, Left - (Border / 2), y - (Border / 2), widest + Border, height + Border, Faded(GetColor("MenuBoxColor"), shown));

        foreach ((string text, bool item) in _lines)
        {
            surface.DrawSetTextColor(Faded(GetColor(item ? "MenuItemColor" : "MenuColor"), shown));
            surface.DrawSetTextFont(item ? items : words);
            surface.DrawSetTextPos(Left, y);

            foreach (char letter in item ? text[..(int)(text.Length * Math.Clamp(GetFloat("TextScane"), 0f, 1f))] : text)
            {
                surface.DrawUnicodeChar(letter);
            }

            y += surface.GetFontTall(item ? items : words);
        }

        static (byte, byte, byte, byte) Faded((byte Red, byte Green, byte Blue, byte Alpha) color, float by) => color with { Alpha = (byte)(color.Alpha * by) };
    }

    /// <summary>`ProcessText` (:268): a line for each that has a letter; one that begins "->" and a number is an item.</summary>
    private void Process(string all)
    {
        _lines.Clear();

        foreach (string whole in all.Split('\n'))
        {
            string line = whole;
            bool item = false;

            while (line.StartsWith("->", StringComparison.Ordinal))
            {
                line = line[2..];
                item = Number(line) != 0;
            }

            if (line.Length > 0)
            {
                _lines.Add((line, item));
            }
        }

        // `swscanf( …, L"%d" )`.
        static int Number(string text)
        {
            string trimmed = text.TrimStart();
            int digits = 0;

            while (digits < trimmed.Length && (char.IsAsciiDigit(trimmed[digits]) || (digits == 0 && trimmed[digits] is '-' or '+')))
            {
                digits++;
            }

            return int.TryParse(trimmed[..digits], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : 0;
        }
    }
}
