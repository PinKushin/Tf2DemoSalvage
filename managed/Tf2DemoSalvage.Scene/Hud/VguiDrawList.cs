using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>One screen-space quad for the renderer: a texture (or none, for a solid fill), its corners and colours.</summary>
/// <param name="Texture">The material, or null for a solid fill.</param>
/// <param name="X0">Left, in screen pixels.</param>
/// <param name="Y0">Top.</param>
/// <param name="X1">Right.</param>
/// <param name="Y1">Bottom.</param>
/// <param name="S0">Left texture coordinate.</param>
/// <param name="T0">Top texture coordinate.</param>
/// <param name="S1">Right texture coordinate.</param>
/// <param name="T1">Bottom texture coordinate.</param>
/// <param name="Red">Red.</param>
/// <param name="Green">Green.</param>
/// <param name="Blue">Blue.</param>
/// <param name="AlphaTopLeft">Alpha at the top-left corner.</param>
/// <param name="AlphaTopRight">Alpha at the top-right corner.</param>
/// <param name="AlphaBottomRight">Alpha at the bottom-right corner.</param>
/// <param name="AlphaBottomLeft">Alpha at the bottom-left corner.</param>
/// <param name="Additive">Whether it blends additively whatever its texture's material says — an additive font's glyph.</param>
/// <param name="Triangle">Set for one triangle of a polygon's fan: its three corners replace the rectangle, at <paramref name="AlphaTopLeft"/>.</param>
/// <param name="DetailUvs">The detail's own coordinates, left, top, right and bottom, where they are not the base's (`$separatedetailuvs`).</param>
/// <param name="BaseTransform">`$basetexturetransform` where a proxy moved it, for the base's coordinate and not the second's; null for none.</param>
public readonly record struct VguiQuad(
    string? Texture,
    float X0,
    float Y0,
    float X1,
    float Y1,
    float S0,
    float T0,
    float S1,
    float T1,
    byte Red,
    byte Green,
    byte Blue,
    byte AlphaTopLeft,
    byte AlphaTopRight,
    byte AlphaBottomRight,
    byte AlphaBottomLeft,
    bool Additive = false,
    (VguiVertex A, VguiVertex B, VguiVertex C)? Triangle = null,
    (float S0, float T0, float S1, float T1)? DetailUvs = null,
    TextureTransform? BaseTransform = null)
{
    /// <summary>The material's own `$color`, in linear light, and `$alpha`, over the panel's (B1326); null for one that has none.</summary>
    public System.Numerics.Vector4? Modulation { get; init; }
}

/// <summary>
/// A panel's 3D paint: `Begin3DPaint` … `End3DPaint` (vguimatsurface `CMatSystemSurface_Begin3DPaint`, 0x180008db0) with
/// the models drawn between them — placed in paint order before the quad at <paramref name="Before"/>.
/// </summary>
/// <param name="Before">How many quads were recorded before it: it draws after those and before the rest.</param>
/// <param name="X">The viewport's left, in screen pixels: the painting panel's origin plus the left it passed.</param>
/// <param name="Y">The viewport's top.</param>
/// <param name="Wide">The viewport's width — the whole panel, NOT clipped to its parent: `Begin3DPaint` calls
/// `Viewport( x + left, y + top, right - left, bottom - top )` with no scissor.</param>
/// <param name="Tall">The viewport's height.</param>
/// <param name="Camera">The panel's view-projection, row-major with the translation in the last row.</param>
/// <param name="Models">The posed, lit models to draw.</param>
/// <param name="Particles">The panel's particles, drawn after the models under the same camera (basemodel_panel.cpp:904-912); null for none.</param>
/// <param name="UpdatesRefract">Not a 3D paint: `UpdateRefractTexture()` was called here, and only <paramref name="Before"/> means anything.</param>
public readonly record struct VguiModelDraw(
    int Before, int X, int Y, int Wide, int Tall, float[] Camera, IReadOnlyList<ModelInstance> Models,
    IReadOnlyList<ParticleBatch>? Particles = null, bool UpdatesRefract = false);

/// <summary>`vgui::Vertex_t`: a position and a texture coordinate.</summary>
/// <param name="X">X.</param>
/// <param name="Y">Y.</param>
/// <param name="S">Texture S.</param>
/// <param name="T">Texture T.</param>
public readonly record struct VguiVertex(float X, float Y, float S, float T);

/// <summary>`CMatSystemSurface`'s draw calls, collected as screen-space quads in paint order — the portable half of the surface.</summary>
/// <remarks>
/// Closed code, `vguimatsurface.dll`, renamed in `tf2vguimatsurface`:
/// <list type="bullet">
/// <item>`PushMakeCurrent` (0x180011fb0): the origin is the panel's absolute position, plus its left and top inset when
/// asked; the clip is the panel's clip rectangle either way. Popping restores the panel beneath.</item>
/// <item>`DrawSetColor` (0x18000ca70): alpha is <c>(int)( a × multiplier )</c> at the moment the colour is set.</item>
/// <item>Every draw is skipped at zero alpha, translated, and clipped on the CPU (0x1800039a0): corners clamped to the
/// clip, a rectangle left inside out rejected, texture coordinates interpolated to the cut (the midpoint when the
/// rectangle has no extent).</item>
/// <item>`DrawFilledRect` (0x180009d20) carries zero texture coordinates; `DrawTexturedRect` (0x18000e070) the whole
/// texture; `DrawTexturedSubRect` (0x18000e1c0) the given part of it.</item>
/// <item>`DrawFilledRectFade` (0x18000a1f0): each alpha scaled by the colour's alpha / 255 and truncated, skipped only
/// when both are zero, top to bottom or left to right, and not re-interpolated when cut.</item>
/// <item>`DrawOutlinedRect` (0x18000b2e0): top, bottom, left, right, as filled rectangles.</item>
/// </list>
/// </remarks>
/// <param name="textureSize">Each texture's size in texels, zero when it did not load.</param>
/// <param name="fonts">The font manager text is drawn through, or null for a list that draws no text.</param>
/// <param name="materials">What the materials say of how they are drawn, or null for each as its panel says.</param>
public sealed class VguiDrawList(Func<string, (int Wide, int Tall)> textureSize, VguiFontManager? fonts = null, VguiMaterials? materials = null) : IVguiSurface
{
    private readonly List<VguiQuad> _quads = [];
    private readonly List<VguiModelDraw> _models = [];
    private readonly VguiGlyphCache _glyphs = new();
    private VguiFontAmalgam? _textFont;
    private (byte Red, byte Green, byte Blue, byte Alpha) _textColor;
    private int _textX;
    private int _textY;
    private readonly Stack<(int X, int Y, (int X0, int Y0, int X1, int Y1) Clip)> _current = new();
    private (byte Red, byte Green, byte Blue, byte Alpha) _color;
    private string? _texture;
    private int _offsetX;
    private int _offsetY;
    private (int X0, int Y0, int X1, int Y1) _clip;

    /// <summary>The quads, in paint order.</summary>
    public IReadOnlyList<VguiQuad> Quads => _quads;

    /// <summary>The 3D paints, in paint order, each marking where among <see cref="Quads"/> it falls.</summary>
    public IReadOnlyList<VguiModelDraw> Models => _models;

    /// <inheritdoc/>
    public float AlphaMultiplier { get; set; } = 1f;

    /// <summary>Empties the list for the next frame.</summary>
    public void Clear()
    {
        _quads.Clear();
        _models.Clear();
    }

    /// <inheritdoc/>
    public void Paint3D(
        int left, int top, int right, int bottom, float[] camera, IReadOnlyList<ModelInstance> models,
        IReadOnlyList<ParticleBatch>? particles = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(models);

        _models.Add(new VguiModelDraw(
            _quads.Count, _offsetX + left, _offsetY + top, right - left, bottom - top, camera, models, particles));
    }

    /// <inheritdoc/>
    public void PushMakeCurrent(VguiPanel panel, bool useInset)
    {
        ArgumentNullException.ThrowIfNull(panel);

        (int left, int top, _, _) = useInset ? panel.Inset : default;

        _current.Push((panel.AbsX + left, panel.AbsY + top, panel.ClipRect));
        (_offsetX, _offsetY, _clip) = _current.Peek();
    }

    /// <inheritdoc/>
    public void PopMakeCurrent(VguiPanel panel)
    {
        _current.Pop();

        if (_current.Count > 0)
        {
            (_offsetX, _offsetY, _clip) = _current.Peek();
        }
    }

    /// <inheritdoc/>
    public void DrawSetColor((byte Red, byte Green, byte Blue, byte Alpha) color) =>
        _color = color with { Alpha = (byte)(int)(color.Alpha * AlphaMultiplier) };

    /// <inheritdoc/>
    public void DrawFilledRect(int x0, int y0, int x1, int y1)
    {
        if (_color.Alpha != 0)
        {
            Add(null, x0, y0, x1, y1, 0f, 0f, 0f, 0f, (_color.Alpha, _color.Alpha, _color.Alpha, _color.Alpha), interpolate: true);
        }
    }

    /// <inheritdoc/>
    public void DrawFilledRectFade(int x0, int y0, int x1, int y1, int alpha0, int alpha1, bool horizontal)
    {
        float scale = _color.Alpha * 0.003921569f;
        byte first = (byte)(uint)(long)(alpha0 * scale);
        byte second = (byte)(uint)(long)(alpha1 * scale);

        if (first == 0 && second == 0)
        {
            return;
        }

        (byte, byte, byte, byte) corners = horizontal ? (first, second, second, first) : (first, first, second, second);

        Add(null, x0, y0, x1, y1, 0f, 0f, 0f, 0f, corners, interpolate: false);
    }

    /// <inheritdoc/>
    public void DrawOutlinedRect(int x0, int y0, int x1, int y1)
    {
        if (_color.Alpha == 0)
        {
            return;
        }

        DrawFilledRect(x0, y0, x1, y0 + 1);
        DrawFilledRect(x0, y1 - 1, x1, y1);
        DrawFilledRect(x0, y0 + 1, x0 + 1, y1 - 1);
        DrawFilledRect(x1 - 1, y0 + 1, x1, y1 - 1);
    }

    /// <inheritdoc/>
    public void DrawSetTexture(string? texture) => _texture = texture;

    /// <inheritdoc/>
    /// <remarks>`DrawTexturedRect` (0x18000e070) takes the bound texture's own coordinates as they are, half a texel in (B553).</remarks>
    public void DrawTexturedRect(int x0, int y0, int x1, int y1)
    {
        if (_color.Alpha != 0)
        {
            (float s0, float t0, float s1, float t1) = TexCoords(_texture);

            Add(_texture, x0, y0, x1, y1, s0, t0, s1, t1, (_color.Alpha, _color.Alpha, _color.Alpha, _color.Alpha), interpolate: true);
        }
    }

    /// <inheritdoc/>
    public void DrawTexturedRect(int x0, int y0, int x1, int y1, TextureTransform baseTransform)
    {
        int before = _quads.Count;

        DrawTexturedRect(x0, y0, x1, y1);

        if (_quads.Count > before)
        {
            _quads[^1] = _quads[^1] with { BaseTransform = baseTransform };
        }
    }

    /// <inheritdoc/>
    public void UpdateRefractTexture() => _models.Add(new VguiModelDraw(_quads.Count, 0, 0, 0, 0, [], [], UpdatesRefract: true));

    /// <inheritdoc/>
    /// <remarks>Nothing at zero draw alpha; the corners at the offset plus the float positions; clipped like the rest.</remarks>
    public void DrawTexturedQuad(float x0, float y0, float x1, float y1, float s0, float t0, float s1, float t1)
    {
        if (_color.Alpha != 0)
        {
            Add(_texture, x0, y0, x1, y1, s0, t0, s1, t1, (_color.Alpha, _color.Alpha, _color.Alpha, _color.Alpha), interpolate: true);
        }
    }

    /// <inheritdoc/>
    /// <remarks>Unclipped detail coordinates: the callers, the capture arrow and a building's alarm, stay inside what holds them.</remarks>
    public void DrawTexturedQuadSeparateDetail(
        float x0, float y0, float x1, float y1, float s0, float t0, float s1, float t1, (float S0, float T0, float S1, float T1) detail)
    {
        int before = _quads.Count;

        DrawTexturedQuad(x0, y0, x1, y1, s0, t0, s1, t1);

        if (_quads.Count > before)
        {
            _quads[^1] = _quads[^1] with { DetailUvs = detail };
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// `DrawTexturedSubRect` (0x18000e1c0) rescales the coordinates into the bound texture's own, `(s1 − s0)·s + s0`, before the clip.
    /// Those are half a texel in from each edge (B553): `SetMaterial` (0x1800151f0) stores `0.5 / width` and `1 − 0.5 / width`, read
    /// back by `GetTextureTexCoords` (0x1800149a0); a texture of no size, or none bound, keeps 0 and 1.
    /// </remarks>
    public void DrawTexturedSubRect(int x0, int y0, int x1, int y1, float s0, float t0, float s1, float t1)
    {
        if (_color.Alpha != 0)
        {
            (float left, float top, float right, float bottom) = TexCoords(_texture);

            Add(
                _texture,
                x0, y0, x1, y1,
                ((right - left) * s0) + left,
                ((bottom - top) * t0) + top,
                ((right - left) * s1) + left,
                ((bottom - top) * t1) + top,
                (_color.Alpha, _color.Alpha, _color.Alpha, _color.Alpha),
                interpolate: true);
        }
    }

    /// <summary>`GetTextureTexCoords`: a texture's coordinates half a texel in from each edge, as `SetMaterial` stored them.</summary>
    private (float S0, float T0, float S1, float T1) TexCoords(string? texture)
    {
        if (texture is null)
        {
            return (0f, 0f, 1f, 1f);
        }

        (int wide, int tall) = textureSize(texture);
        float across = 0f;
        float down = 0f;

        if (wide > 0 && tall > 0)
        {
            across = 0.5f / wide;
            down = 0.5f / tall;
        }

        return (across, down, 1f - across, 1f - down);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// 0x18000d640 with clipping: nothing at zero draw alpha; the corners translated, then clipped by 0x180003520 — top,
    /// bottom, left, right in turn (0x180002c30, 0x180002630, 0x180002840, 0x180002a40), each skipped below three corners
    /// and each with its own form of the crossing — and drawn as a fan when three or more survive.
    /// </remarks>
    public void DrawTexturedPolygon(ReadOnlySpan<VguiVertex> vertices)
    {
        if (vertices.IsEmpty || _color.Alpha == 0)
        {
            return;
        }

        List<VguiVertex> polygon = new(vertices.Length);

        foreach (VguiVertex vertex in vertices)
        {
            polygon.Add(vertex with { X = _offsetX + vertex.X, Y = _offsetY + vertex.Y });
        }

        polygon = Clip(polygon, _clip.X0, _clip.Y0, _clip.X1, _clip.Y1);

        if (polygon.Count < 3)
        {
            return;
        }

        VguiQuad drawn = Dressed(new VguiQuad(
            _texture, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, _color.Red, _color.Green, _color.Blue, _color.Alpha, _color.Alpha, _color.Alpha, _color.Alpha));

        for (int index = 1; index + 1 < polygon.Count; index++)
        {
            _quads.Add(drawn with { Triangle = (polygon[0], polygon[index], polygon[index + 1]) });
        }
    }

    /// <summary>
    /// The draw call's material is bound: its proxies run, and what it says of its color, its picture and the panel's color goes on what is
    /// drawn (B1326). `UnlitGeneric` multiplies by the vertex color only with `$vertexcolor`, and its alpha only with `$vertexalpha`
    /// (vertexlit_and_unlit_generic_ps2x.fxc:345, :419), and by its own `$color` and `$alpha` always (:371-374).
    /// </summary>
    private VguiQuad Dressed(VguiQuad quad)
    {
        if (quad.Texture is not { } name || materials?.Bind(name) is not { } look)
        {
            return quad;
        }

        if (!look.VertexColor)
        {
            quad = quad with { Red = 255, Green = 255, Blue = 255 };
        }

        if (!look.VertexAlpha)
        {
            quad = quad with { AlphaTopLeft = 255, AlphaTopRight = 255, AlphaBottomRight = 255, AlphaBottomLeft = 255 };
        }

        // With no such frame the sampler keeps what was bound before it.
        return quad with
        {
            Texture = materials.FrameName(name, look.Frame) ?? (_quads.Count > 0 ? _quads[^1].Texture : name),
            BaseTransform = look.Transform,
            Modulation = look.Modulation == System.Numerics.Vector4.One ? null : look.Modulation,
        };
    }

    /// <summary>What of a polygon is in a rectangle (0x180003520), a fan of three corners or more; fewer are nothing.</summary>
    /// <param name="polygon">The corners.</param>
    /// <param name="left">The rectangle's left.</param>
    /// <param name="top">Its top.</param>
    /// <param name="right">Its right.</param>
    /// <param name="bottom">Its bottom.</param>
    internal static List<VguiVertex> Clip(List<VguiVertex> polygon, float left, float top, float right, float bottom)
    {
        polygon = ClipStage(polygon, vertex => top <= vertex.Y, (previous, current) => (top - previous.Y) / (current.Y - previous.Y));
        polygon = ClipStage(polygon, vertex => vertex.Y < bottom, (previous, current) => (previous.Y - bottom) / (previous.Y - current.Y));
        polygon = ClipStage(polygon, vertex => left <= vertex.X, (previous, current) => (previous.X - left) / (previous.X - current.X));
        return ClipStage(polygon, vertex => vertex.X < right, (previous, current) => (right - previous.X) / (current.X - previous.X));
    }

    /// <summary>One Sutherland–Hodgman stage: a crossing where the edge is crossed, then each inside corner; under three corners, untouched.</summary>
    private static List<VguiVertex> ClipStage(List<VguiVertex> polygon, Func<VguiVertex, bool> inside, Func<VguiVertex, VguiVertex, float> crossing)
    {
        if (polygon.Count < 3)
        {
            return polygon;
        }

        List<VguiVertex> output = new(polygon.Count + 4);
        VguiVertex previous = polygon[^1];
        bool previousInside = inside(previous);

        foreach (VguiVertex current in polygon)
        {
            bool currentInside = inside(current);

            if (currentInside != previousInside)
            {
                float at = crossing(previous, current);

                output.Add(new VguiVertex(
                    ((current.X - previous.X) * at) + previous.X,
                    ((current.Y - previous.Y) * at) + previous.Y,
                    ((current.S - previous.S) * at) + previous.S,
                    ((current.T - previous.T) * at) + previous.T));
            }

            if (currentInside)
            {
                output.Add(current);
            }

            (previous, previousInside) = (current, currentInside);
        }

        return output;
    }

    /// <inheritdoc/>
    public (int Wide, int Tall) DrawGetTextureSize(string texture) => textureSize(texture);

    /// <inheritdoc/>
    public void DrawSetTextFont(VguiFontAmalgam font) => _textFont = font;

    /// <inheritdoc/>
    public void DrawSetTextColor((byte Red, byte Green, byte Blue, byte Alpha) color) =>
        _textColor = color with { Alpha = (byte)(int)(color.Alpha * AlphaMultiplier) };

    /// <inheritdoc/>
    public void DrawSetTextPos(int x, int y) => (_textX, _textY) = (x, y);

    /// <inheritdoc/>
    public (int X, int Y) DrawGetTextPos() => (_textX, _textY);

    /// <inheritdoc/>
    public int GetFontTall(VguiFontAmalgam font) => Fonts.GetFontTall(font);

    /// <inheritdoc/>
    public (int A, int B, int C) GetCharAbcWide(VguiFontAmalgam font, char character) => Fonts.GetCharAbcWide(font, character);

    /// <inheritdoc/>
    public int GetCharacterWidth(VguiFontAmalgam font, char character) => Fonts.GetCharacterWidth(font, character);

    /// <inheritdoc/>
    /// <remarks>
    /// `DrawGetUnicodeCharRenderInfo` (0x18000ab20) then `DrawRenderCharFromInfo` (0x18000c940): nothing at zero text
    /// alpha or without a font; the quad at pen + a (pen − a + … for an underlined font), `b + 2` wide (plus a + c when
    /// underlined) by `tall + 2`; the pen then moves to that x plus b + c. A glyph the cache cannot place draws nothing and
    /// does not advance.
    /// </remarks>
    public void DrawUnicodeChar(char character, VguiFontDrawType drawType = VguiFontDrawType.Default)
    {
        if (_textColor.Alpha == 0 || _textFont is not { } font)
        {
            return;
        }

        int tall = Fonts.GetFontTall(font);
        (int a, int b, int c) = Fonts.GetCharAbcWide(font, character);
        bool underline = IsUnderlined(font);
        int x = underline ? _textX : _textX + a;

        if (_glyphs.Get(font, character) is not (string texture, float s0, float t0, float s1, float t1))
        {
            return;
        }

        int wide = b + 2;

        if (underline)
        {
            wide += c + a;
            x -= a;
        }

        byte alpha = _textColor.Alpha;

        Add(texture, x, _textY, x + wide, _textY + tall + 2, s0, t0, s1, t1, (_textColor.Red, _textColor.Green, _textColor.Blue),
            (alpha, alpha, alpha, alpha), interpolate: true, IsAdditive(font, drawType));
        _textX = x + b + c;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// `DrawPrintText` (0x18000b990): each glyph at <c>floor( a + 0.6 )</c> past the pen, `b + 2` by `tall + 2`; the pen
    /// moves <c>floor( a + b + c + 0.6 )</c>. Whitespace moves the pen and draws nothing — unless the font is underlined. An
    /// underlined font also pulls the base left by each character's a, cumulatively, as the engine does. A glyph the cache
    /// cannot place neither draws nor moves the pen. Additive glyphs are white at the text's alpha.
    /// </remarks>
    public void DrawPrintText(string text, VguiFontDrawType drawType = VguiFontDrawType.Default)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0 || _textFont is not { } font)
        {
            return;
        }

        int baseX = _textX;
        int tall = Fonts.GetFontTall(font) + 2;
        bool underline = IsUnderlined(font);
        bool additive = IsAdditive(font, drawType);
        (byte, byte, byte) colour = additive ? ((byte)255, (byte)255, (byte)255) : (_textColor.Red, _textColor.Green, _textColor.Blue);
        byte alpha = _textColor.Alpha;
        int pen = 0;

        foreach (char character in text)
        {
            (int a, int b, int c) = Fonts.GetCharAbcWide(font, character);
            int wide = b + 2;

            if (underline)
            {
                wide += a + c;
                baseX -= a;
            }

            if (!char.IsWhiteSpace(character) || underline)
            {
                if (_glyphs.Get(font, character) is not (string texture, float s0, float t0, float s1, float t1))
                {
                    continue;
                }

                int x = (int)Math.Floor(a + 0.6) + baseX + pen;

                Add(texture, x, _textY, x + wide, _textY + tall, s0, t0, s1, t1, colour, (alpha, alpha, alpha, alpha), interpolate: true, additive);
            }

            pen = (int)(Math.Floor(a + b + c + 0.6) + pen);
        }

        _textX += pen;
    }

    /// <summary>The glyph pages, for the renderer to upload.</summary>
    public IReadOnlyDictionary<string, (int Wide, int Tall, byte[] Rgba, int Version)> Pages => _glyphs.Pages;

    private VguiFontManager Fonts => fonts ?? throw new InvalidOperationException("This draw list was made without a font manager.");

    /// <summary>The underline test at 0x18001c640: the handle's first font.</summary>
    private static bool IsUnderlined(VguiFontAmalgam font) => ((font.First?.GlyphSet.Flags ?? 0) & VguiFont.Underline) != 0;

    /// <summary>`FontDrawType_t` resolved: the default is the handle's first font's `additive`.</summary>
    private static bool IsAdditive(VguiFontAmalgam font, VguiFontDrawType drawType) => drawType switch
    {
        VguiFontDrawType.Additive => true,
        VguiFontDrawType.NonAdditive => false,
        _ => ((font.First?.GlyphSet.Flags ?? 0) & VguiFont.Additive) != 0,
    };

    /// <summary>Translates, clips (0x1800039a0) and records one quad.</summary>
    private void Add(
        string? texture, float x0, float y0, float x1, float y1, float s0, float t0, float s1, float t1, (byte, byte, byte, byte) alphas, bool interpolate) =>
        Add(texture, x0, y0, x1, y1, s0, t0, s1, t1, (_color.Red, _color.Green, _color.Blue), alphas, interpolate, additive: false);

    private void Add(
        string? texture,
        float x0,
        float y0,
        float x1,
        float y1,
        float s0,
        float t0,
        float s1,
        float t1,
        (byte Red, byte Green, byte Blue) colour,
        (byte, byte, byte, byte) alphas,
        bool interpolate,
        bool additive)
    {
        float left = _offsetX + x0;
        float top = _offsetY + y0;
        float right = _offsetX + x1;
        float bottom = _offsetY + y1;

        float clippedLeft = Math.Max(_clip.X0, left);
        float clippedRight = Math.Min(_clip.X1, right);
        float clippedTop = Math.Max(_clip.Y0, top);
        float clippedBottom = Math.Min(_clip.Y1, bottom);

        if (clippedLeft > clippedRight || clippedBottom < clippedTop)
        {
            return;
        }

        if (interpolate)
        {
            (s0, s1) = (Lerp(clippedLeft, left, right, s0, s1), Lerp(clippedRight, left, right, s0, s1));
            (t0, t1) = (Lerp(clippedTop, top, bottom, t0, t1), Lerp(clippedBottom, top, bottom, t0, t1));
        }

        (byte topLeft, byte topRight, byte bottomRight, byte bottomLeft) = alphas;

        _quads.Add(Dressed(new VguiQuad(
            texture, clippedLeft, clippedTop, clippedRight, clippedBottom, s0, t0, s1, t1,
            colour.Red, colour.Green, colour.Blue, topLeft, topRight, bottomRight, bottomLeft, additive)));
    }

    /// <summary>0x180003ca0: where <paramref name="at"/> falls between two edges, carried to their coordinates.</summary>
    private static float Lerp(float at, float from, float to, float valueFrom, float valueTo) =>
        (to - from) is 0f ? ((valueTo - valueFrom) * 0.5f) + valueFrom : ((valueTo - valueFrom) * ((at - from) / (to - from))) + valueFrom;
}
