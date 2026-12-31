using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A surface that records text calls, where every glyph is 10 wide (a 1, b 8, c 1), '.' 4, and a font 12 tall.</summary>
internal sealed class TextRecorder : IVguiSurface
{
    public List<string> Calls { get; } = [];

    public float AlphaMultiplier { get; set; } = 1f;

    /// <summary>Just the characters drawn with where each went: "a@5,6".</summary>
    public List<string> Glyphs { get; } = [];

    private (int X, int Y) _pen;

    public void PushMakeCurrent(VguiPanel panel, bool useInset) => Calls.Add($"push {panel.Name} {useInset}");

    public void PopMakeCurrent(VguiPanel panel) => Calls.Add($"pop {panel.Name}");

    public void DrawSetColor((byte Red, byte Green, byte Blue, byte Alpha) color) =>
        Calls.Add($"color {color.Red} {color.Green} {color.Blue} {color.Alpha}");

    public void DrawFilledRect(int x0, int y0, int x1, int y1) => Calls.Add(Text($"fill {x0} {y0} {x1} {y1}"));

    public void DrawFilledRectFade(int x0, int y0, int x1, int y1, int alpha0, int alpha1, bool horizontal) => Calls.Add("fade");

    public void DrawOutlinedRect(int x0, int y0, int x1, int y1) => Calls.Add(Text($"outline {x0} {y0} {x1} {y1}"));

    public void DrawSetTexture(string? texture) => Calls.Add($"texture {texture}");

    public void DrawTexturedRect(int x0, int y0, int x1, int y1) => Calls.Add(Text($"textured {x0} {y0} {x1} {y1}"));

    public void DrawTexturedSubRect(int x0, int y0, int x1, int y1, float s0, float t0, float s1, float t1)
    {
        Calls.Add(Text($"subrect {x0} {y0} {x1} {y1}"));
        SubRects.Add(Text($"{x0} {y0} {x1} {y1} uv {s0} {t0} {s1} {t1}"));
    }

    public void DrawTexturedQuad(float x0, float y0, float x1, float y1, float s0, float t0, float s1, float t1)
    {
        Calls.Add(Text($"quad {x0} {y0} {x1} {y1}"));
        SubRects.Add(Text($"{x0} {y0} {x1} {y1} uv {s0} {t0} {s1} {t1}"));
    }

    /// <summary>Each textured sub-rectangle or quad with its texture coordinates: "0 0 8 8 uv 0 0 0.25 0.25".</summary>
    public List<string> SubRects { get; } = [];

    public void DrawTexturedPolygon(ReadOnlySpan<VguiVertex> vertices)
    {
        List<string> corners = [];
        List<string> textured = [];

        foreach (VguiVertex vertex in vertices)
        {
            corners.Add(Text($"{vertex.X},{vertex.Y}"));
            textured.Add(Text($"{vertex.X:0.##},{vertex.Y:0.##}/{vertex.S:0.###},{vertex.T:0.###}"));
        }

        Calls.Add("polygon " + string.Join(" ", corners));
        Polygons.Add(string.Join(" ", textured));
    }

    /// <summary>Each polygon's corners with their texture coordinates, rounded: "50,0/0.5,0 100,0/1,0".</summary>
    public List<string> Polygons { get; } = [];

    public (int Wide, int Tall) DrawGetTextureSize(string texture)
    {
        SizesAsked.Add(texture);

        return TextureSize;
    }

    /// <summary>What <see cref="DrawGetTextureSize"/> answers for every texture.</summary>
    public (int Wide, int Tall) TextureSize { get; set; } = (64, 64);

    /// <summary>Every texture <see cref="DrawGetTextureSize"/> was asked for, in order.</summary>
    public List<string> SizesAsked { get; } = [];

    public void DrawSetTextFont(VguiFontAmalgam font)
    {
        Calls.Add("font");
        FontsUsed.Add(font);
    }

    /// <summary>Every font a cell was drawn with, one entry per <see cref="DrawSetTextFont"/> call, in order.</summary>
    public List<VguiFontAmalgam> FontsUsed { get; } = [];

    public void DrawSetTextColor((byte Red, byte Green, byte Blue, byte Alpha) color)
    {
        _glyphColor = color;
        _textColor = $"{color.Red} {color.Green} {color.Blue} {color.Alpha}";
        Calls.Add("text color " + _textColor);
    }

    private string _textColor = string.Empty;

    private (byte Red, byte Green, byte Blue, byte Alpha) _glyphColor;

    /// <summary>The color each of <see cref="Glyphs"/> was drawn in.</summary>
    public List<(byte Red, byte Green, byte Blue, byte Alpha)> TextColors { get; } = [];

    /// <summary>Each `DrawPrintText` with the text colour it was drawn in.</summary>
    public List<(string Text, string Colour)> Runs { get; } = [];

    public void DrawSetTextPos(int x, int y) => _pen = (x, y);

    public (int X, int Y) DrawGetTextPos() => _pen;

    public void DrawUnicodeChar(char character, VguiFontDrawType drawType = VguiFontDrawType.Default)
    {
        Glyphs.Add(Text($"{character}@{_pen.X},{_pen.Y}"));
        TextColors.Add(_glyphColor);
        _pen = (_pen.X + GetCharacterWidth(null!, character), _pen.Y);
    }

    public void DrawPrintText(string text, VguiFontDrawType drawType = VguiFontDrawType.Default)
    {
        Runs.Add((text, _textColor));

        foreach (char character in text)
        {
            DrawUnicodeChar(character, drawType);
        }
    }

    /// <summary>Every glyph's b width and the font's tall: set, the fonts are another screen size's under the same handles.</summary>
    public (int Wide, int Tall) Glyph { get; set; } = (8, 12);

    public int GetFontTall(VguiFontAmalgam font) => Glyph.Tall;

    public (int A, int B, int C) GetCharAbcWide(VguiFontAmalgam font, char character) => character == '.' ? (0, 4, 0) : (1, Glyph.Wide, 1);

    public int GetCharacterWidth(VguiFontAmalgam font, char character)
    {
        if (char.IsControl(character))
        {
            return 0;
        }

        (int a, int b, int c) = GetCharAbcWide(font, character);

        return a + b + c;
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
