using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>How `C_PointWorldText` lays its text out and draws it (`c_point_worldtext.cpp:647-923`, B1201).</summary>
internal static class WorldTextDraw
{
    /// <summary>A rainbow's hue at a time, and what each letter adds, in degrees (`:785-786`, `:857`).</summary>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <param name="conVars">The watcher's console variables, or null for their defaults, 100 a second and 15 a letter.</param>
    internal static (float First, float Each) HueAt(float seconds, Func<string, string?>? conVars)
    {
        return (seconds * Number("pointworldtext_rainbowspeed_time", 100f), Number("pointworldtext_rainbowspeed_char", 15f));

        float Number(string name, float unset) => conVars?.Invoke(name) is { } set ? ConVarNumber.GetFloat(set) : unset;
    }

    /// <summary>`CalcTextTotalSize` (`:731-767`): the widest line, and all of them.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Its width and height, in units; none for no text.</returns>
    /// <remarks>
    /// The first line's height is the font's size in TEXELS, 64 or 128, whatever the text's own size: `outHeight += font->size` has no scale, as the
    /// later lines' has. It makes the box alone, so a small text is drawn from further out of view than it needs.
    /// </remarks>
    internal static (float Width, float Height) SizeOf(ClientWorldText text)
    {
        ReadOnlySpan<byte> letters = text.Text.Span;

        if (letters.IsEmpty)
        {
            return default;
        }

        WorldTextFont font = WorldTextFonts.Of(text.Font);
        float scale = text.Size / font.Size;
        float width = 0f, height = font.Size, line = 0f;

        foreach (byte letter in letters)
        {
            if (letter == '\n')
            {
                width = MathF.Max(width, line);
                line = 0f;
                height += (font.Size + text.Spacing.Y) * scale;
                continue;
            }

            line += (WorldTextFonts.Letter(font, letter).Advance + text.Spacing.X) * scale;
        }

        return (MathF.Max(width, line), height);
    }

    /// <summary>`UpdateRenderBounds` (`:668-691`): its box about its origin.</summary>
    /// <param name="text">The text.</param>
    /// <remarks>
    /// One of its own direction has it from a unit to the left and below, `origin - ( ViewRight + ViewUp )`, and UP from there by the height, where the
    /// text goes down. Kept as it is: a view that sees the lower lines alone does not draw it, in TF2 too.
    /// </remarks>
    internal static StudioBox BoxOf(ClientWorldText text)
    {
        (float width, float height) = SizeOf(text);

        if (text.Orientation != 0)
        {
            float half = width * 0.5f;
            return new StudioBox(-half, -half, -half, half, half, half);
        }

        // Unturned: right is −Y and up +Z. `Max` and `Min`, for a spacing that makes the text narrower than nothing.
        return new StudioBox(0f, MathF.Min(1f, 1f - width), MathF.Min(-1f, height - 1f), 0f, MathF.Max(1f, 1f - width), MathF.Max(-1f, height - 1f));
    }

    /// <summary>`DrawModel` (`:788-923`): a quad for each letter but the space.</summary>
    /// <param name="text">The text.</param>
    /// <param name="origin">`GetAbsOrigin()`.</param>
    /// <param name="angles">`GetAbsAngles()`.</param>
    /// <param name="right">The view's right.</param>
    /// <param name="up">The view's up.</param>
    /// <param name="hue">What the rainbow's first letter has, in degrees, and what each after it adds.</param>
    /// <param name="into">The material's corners, added to.</param>
    internal static void Build(
        ClientWorldText text, Vector3 origin, (float Pitch, float Yaw, float Roll) angles, Vector3 right, Vector3 up, (float First, float Each) hue,
        List<DetailSpriteVertex> into)
    {
        WorldTextFont font = WorldTextFonts.Of(text.Font);
        float scale = text.Size / font.Size;
        Vector3 pen = origin;

        switch (text.Orientation)
        {
            case 1:
                pen -= SizeOf(text).Width * 0.5f * right;
                break;
            case 2:
                up = Vector3.UnitZ;
                pen -= SizeOf(text).Width * 0.5f * right;
                break;
            default:
                (_, right, up) = ClientShells.Axes(angles.Pitch, angles.Yaw, angles.Roll);
                break;
        }

        Vector3 line = pen;
        ReadOnlySpan<byte> letters = text.Text.Span;
        (byte red, byte green, byte blue, byte alpha) = text.Color;

        for (int at = 0; at < letters.Length; at++)
        {
            if (letters[at] == '\n')
            {
                line -= up * ((font.Size + text.Spacing.Y) * scale);
                pen = line;
                continue;
            }

            WorldTextLetter letter = WorldTextFonts.Letter(font, letters[at]);

            if (letters[at] != ' ')
            {
                if (text.Rainbow)
                {
                    (red, green, blue) = RainbowOf((hue.First + (at * hue.Each)) % 360f);
                }

                Quad(font, letter, pen, right * scale, up * scale, (red / 255f, green / 255f, blue / 255f, alpha / 255f), into);
            }

            pen += right * ((letter.Advance + text.Spacing.X) * scale);
        }
    }

    private static void Quad(
        WorldTextFont font, WorldTextLetter letter, Vector3 pen, Vector3 right, Vector3 up, (float R, float G, float B, float A) color,
        List<DetailSpriteVertex> into)
    {
        DetailSpriteVertex topLeft = Corner(0, 0), bottomLeft = Corner(0, letter.Height);
        DetailSpriteVertex bottomRight = Corner(letter.Width, letter.Height), topRight = Corner(letter.Width, 0);

        into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[topLeft, bottomLeft, bottomRight, topLeft, bottomRight, topRight]);

        DetailSpriteVertex Corner(int x, int y)
        {
            Vector3 at = pen + (right * (x - letter.OriginX)) - (up * (y - letter.OriginY));
            float u = (letter.X + x) / (float)font.Width, v = (letter.Y + y) / (float)font.Height;

            return new DetailSpriteVertex(at.X, at.Y, at.Z, u, v, color.R, color.G, color.B, color.A, u, v, 0f);
        }
    }

    /// <summary>`hsv2rgb( { hue, 0.7, 1 } )`, each cut to a byte (`:558-590`, `:857-862`); past the sixth or below the first it is black.</summary>
    private static (byte Red, byte Green, byte Blue) RainbowOf(float hue)
    {
        const double Saturation = 0.7;
        double sixth = hue / 60.0;
        double part = sixth - Math.Floor(sixth);
        byte low = Cut(1.0 - Saturation), falling = Cut(1.0 - (Saturation * part)), rising = Cut(1.0 - (Saturation * (1.0 - part)));

        return Math.Floor(sixth) switch
        {
            0.0 => (255, rising, low),
            1.0 => (falling, 255, low),
            2.0 => (low, 255, rising),
            3.0 => (low, falling, 255),
            4.0 => (rising, low, 255),
            5.0 => (255, low, falling),
            _ => (0, 0, 0),
        };

        static byte Cut(double channel) => (byte)(channel * 255f);
    }
}
