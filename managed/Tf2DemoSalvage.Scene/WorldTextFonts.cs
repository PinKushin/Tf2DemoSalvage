using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A letter on its font's sheet, in texels (`Character`, `c_point_worldtext.cpp:16-18`).</summary>
/// <param name="X">Its left.</param>
/// <param name="Y">Its top.</param>
/// <param name="Width">Its width.</param>
/// <param name="Height">Its height.</param>
/// <param name="OriginX">How far left of the pen it begins.</param>
/// <param name="OriginY">How far above the line it begins.</param>
/// <param name="Advance">How far the pen goes on.</param>
internal readonly record struct WorldTextLetter(int X, int Y, int Width, int Height, int OriginX, int OriginY, int Advance);

/// <summary>A font of `point_worldtext` (`Font`, `:20-24`).</summary>
/// <param name="Size">Its size, in texels.</param>
/// <param name="Width">Its sheet's width, as the table says and not the texture.</param>
/// <param name="Height">Its sheet's height.</param>
/// <param name="Letters">Its letters.</param>
internal sealed record WorldTextFont(int Size, int Width, int Height, short[] Letters);

/// <summary>`point_worldtext`'s fonts (`c_point_worldtext.cpp:16-543`, B1201); their letters are <see cref="WorldTextLetters"/>.</summary>
internal static class WorldTextFonts
{
    /// <summary>A letter's numbers in the tables.</summary>
    private const int Stride = 8;

    /// <summary>The space.</summary>
    private const int First = 32;

    /// <summary>`ARRAYSIZE( characters_TF2_Build )`, which every font is held to.</summary>
    internal const int Count = 95;

    private static readonly WorldTextFont Build = new(64, 1024, 512, WorldTextLetters.BuildLetters);
    private static readonly WorldTextFont Tf2 = new(64, 1024, 256, WorldTextLetters.Tf2Letters);
    private static readonly WorldTextFont LiberationSans = new(64, 859, 290, WorldTextLetters.LiberationSansLetters);
    private static readonly WorldTextFont Professor = new(128, 1024, 512, WorldTextLetters.ProfessorLetters);
    private static readonly WorldTextFont RobotoMono = new(128, 2048, 512, WorldTextLetters.RobotoMonoLetters);

    /// <summary>`g_mapfonts` (`:527-543`): the font of each number, whose material is `editor/worldtext_` and the number after it.</summary>
    private static readonly WorldTextFont[] Fonts =
    [
        Build, Build, Tf2, Tf2, LiberationSans, LiberationSans, Professor, Professor, RobotoMono, RobotoMono, RobotoMono, RobotoMono, Build,
    ];

    /// <summary>The font of a number.</summary>
    /// <param name="number">The number (<see cref="ClientWorldText.Font"/>).</param>
    internal static WorldTextFont Of(int number) => Fonts[number];

    /// <summary>Its material, without its `.vmt`.</summary>
    /// <param name="number">The number.</param>
    internal static string MaterialOf(int number) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"editor/worldtext_{number + 1}");

    /// <summary>A byte's letter: one below the space, or past the `~`, is the `~`, since the engine takes its `char` for an unsigned number (`:843`).</summary>
    /// <param name="font">The font.</param>
    /// <param name="letter">The byte.</param>
    internal static WorldTextLetter Letter(WorldTextFont font, byte letter)
    {
        uint number = Math.Min(unchecked((uint)((sbyte)letter - First)), Count - 1);
        ReadOnlySpan<short> of = font.Letters.AsSpan((int)number * Stride, Stride);

        return new WorldTextLetter(of[1], of[2], of[3], of[4], of[5], of[6], of[7]);
    }
}
