using System;
using System.Collections.Generic;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A map's color table: what each of 32 by 32 by 32 colors becomes (B1253).</summary>
/// <remarks>
/// A `.raw` as `LoadLookup` reads it (`materialsystem.dll` of 2026-12-16, `0x180003cb0`): 98,304 bytes and nothing else, red, green
/// and blue of each entry, red running fastest and blue slowest.
/// </remarks>
public sealed class ColorTable
{
    /// <summary>`COLOR_CORRECTION_TEXTURE_SIZE`.</summary>
    public const int Edge = 32;

    /// <summary>The bytes of a file.</summary>
    public const int Bytes = Edge * Edge * Edge * 3;

    private ColorTable(ReadOnlyMemory<byte> rgb) => Rgb = rgb;

    /// <summary>The entries.</summary>
    public ReadOnlyMemory<byte> Rgb { get; }

    /// <summary>
    /// The table a lookup has until its file is read (`0x1800046e0`): each color itself, its five bits widened to eight.
    /// </summary>
    public static ColorTable Identity { get; } = Plain();

    /// <summary>Reads a table.</summary>
    /// <param name="file">The file, or null for none.</param>
    /// <returns>The table, or null when the file is no table.</returns>
    public static ColorTable? Read(byte[]? file) => file?.Length == Bytes ? new ColorTable(file) : null;

    private static ColorTable Plain()
    {
        byte[] rgb = new byte[Bytes];

        for (int at = 0; at < Edge * Edge * Edge; at++)
        {
            rgb[at * 3] = Widened(at % Edge);
            rgb[(at * 3) + 1] = Widened(at / Edge % Edge);
            rgb[(at * 3) + 2] = Widened(at / (Edge * Edge));
        }

        return new ColorTable(rgb);
    }

    private static byte Widened(int five) => (byte)((five << 3) | (five >> 2));
}

/// <summary>A frame's color tables, read, as `Engine_Post` takes them (B1253).</summary>
/// <param name="Unchanged">How much of the picture's own color stays.</param>
/// <param name="Tables">At most four, with their weights.</param>
public sealed record ColorCorrectionDraw(float Unchanged, IReadOnlyList<(ColorTable Table, float Weight)> Tables)
{
    /// <summary>No table: the picture as it is.</summary>
    public static ColorCorrectionDraw None { get; } = new(1f, []);
}

/// <summary>The color tables of a level, from its pakfile first (B1253).</summary>
/// <remarks>
/// **A file that is missing or no table leaves the identity in its place**, with its weight: `AddLookup` fills it first and
/// `LoadLookup` only warns (`0x1800037e0`, `0x180003cb0`).
/// </remarks>
public sealed class ColorTables
{
    private readonly Dictionary<string, ColorTable> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, byte[]?> _game;
    private readonly ILogger _log;

    private SceneColorCorrection _of = SceneColorCorrection.None;
    private ColorCorrectionDraw _drawn = ColorCorrectionDraw.None;

    /// <summary>Reads each table the map's own entities name.</summary>
    /// <param name="entities">The map's entities.</param>
    /// <param name="level">A file of the level: its pakfile, then the game.</param>
    /// <param name="game">A file of the game, for a table no entity of the map names.</param>
    /// <param name="log">Where a missing one is said.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public ColorTables(IReadOnlyList<BspEntity> entities, Func<string, byte[]?> level, Func<string, byte[]?> game, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(log);
        _game = game;
        _log = log;

        foreach (BspEntity entity in entities)
        {
            if (entity.ClassName is "color_correction" or "color_correction_volume" &&
                entity.TryGetValue("filename", out string file) && file.Length > 0)
            {
                _ = TableOf(file.Replace('\\', '/'), level);
            }
        }
    }

    /// <summary>A frame's tables, read.</summary>
    /// <param name="correction">What the client's entities weigh.</param>
    /// <returns>The tables and weights.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="correction"/> is null.</exception>
    public ColorCorrectionDraw Of(SceneColorCorrection correction)
    {
        ArgumentNullException.ThrowIfNull(correction);

        if (!ReferenceEquals(correction, _of))
        {
            List<(ColorTable, float)> tables = [];

            foreach ((string file, float weight) in correction.Tables)
            {
                tables.Add((TableOf(file, _game), weight));
            }

            _of = correction;
            _drawn = tables.Count == 0 ? ColorCorrectionDraw.None : new ColorCorrectionDraw(correction.Unchanged, tables);
        }

        return _drawn;
    }

    private ColorTable TableOf(string file, Func<string, byte[]?> read)
    {
        if (_tables.TryGetValue(file, out ColorTable? known))
        {
            return known;
        }

        ColorTable? table = null;

        try
        {
            table = ColorTable.Read(read(file));
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            _log.LogWarning(failure, "{Message}", $"reading the color table {file}");
        }

        if (table is null)
        {
            _log.LogWarning("{Message}", $"{file} is missing or no color table of {ColorTable.Bytes} bytes; colors stay as they are where it is used");
        }

        return _tables[file] = table ?? ColorTable.Identity;
    }
}
