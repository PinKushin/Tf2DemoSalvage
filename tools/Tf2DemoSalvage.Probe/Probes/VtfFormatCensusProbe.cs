using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which pixel formats the installed game's textures and its maps' own are stored in (B977).</summary>
/// <remarks>
/// The number at offset 52 of the header, <c>VTFFileHeaderV7_1_t::imageFormat</c>, as the file says it, not as this project reads
/// it. The control is DXT1, 13, and DXT5, 15, which most are.
/// </remarks>
public sealed class VtfFormatCensusProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "vtf-formats";

    /// <inheritdoc/>
    public string Summary => "how many of the installed textures, the maps' own included, are stored in each pixel format: vtf-formats";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } || ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine("The game is not installed.");
            return;
        }

        SortedDictionary<int, (int Game, int Maps, List<string> Names)> formats = [];

        void Count(string name, ReadOnlySpan<byte> file, bool map)
        {
            if (file.Length < 56 || !file[..4].SequenceEqual("VTF\0"u8))
            {
                return;
            }

            int format = BinaryPrimitives.ReadInt32LittleEndian(file[52..]);
            (int game, int maps, List<string>? names) = formats.GetValueOrDefault(format);
            names ??= [];

            if (names.Count < 8)
            {
                names.Add(name);
            }

            formats[format] = (game + (map ? 0 : 1), maps + (map ? 1 : 0), names);
        }

        static bool IsTexture(string path) => path.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase);

        foreach (string path in archives.Paths().Where(IsTexture).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (archives.ReadHead(path, 64) is { } head)
            {
                Count(path, head.Bytes.Span, map: false);
            }
        }

        foreach (string file in Directory.EnumerateFiles(Path.Combine(folder, "maps"), "*.bsp"))
        {
            PakFile pak = PakFile.ReadFrom(File.ReadAllBytes(file));

            foreach (string path in pak.Paths.Where(IsTexture))
            {
                Count(Path.GetFileNameWithoutExtension(file) + ":" + path, pak.ReadFile(path), map: true);
            }
        }

        foreach ((int format, (int game, int maps, List<string> names)) in formats)
        {
            output.WriteLine($"{format}: {game} of the game's, {maps} of the maps' own; {string.Join(", ", names)}");
        }
    }
}
