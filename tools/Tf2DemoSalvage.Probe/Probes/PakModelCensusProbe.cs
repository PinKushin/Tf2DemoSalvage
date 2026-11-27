using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>How many installed maps pack a <c>.mdl</c>, and what reading their pakfile directory costs (B873 part 2).</summary>
/// <remarks>
/// **Reads each map the way the decode does** — <see cref="PakFile.ReadDirectory"/>, the BSP header, the zip's end record
/// and its central directory — so the bytes it reports are the decode's, not a whole-lump read. The control is the
/// entry count: a map whose directory lists nothing while its lump is large is an instrument failure, and is printed.
/// </remarks>
public sealed class PakModelCensusProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "pak-models";

    /// <inheritdoc/>
    public string Summary => "every installed map: pakfile entries, packed .mdl count, directory and lump bytes: pak-models";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);

        MapLocator locator = new(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder);
        List<string> folders = [MapProvider.OwnMapsFolder];

        if (locator.FindGameFolder() is { } game)
        {
            folders.Add(Path.Combine(game, "maps"));
            folders.Add(Path.Combine(game, "download", "maps"));
        }

        int maps = 0;
        int withModels = 0;
        int models = 0;
        long directoryBytes = 0;
        long largestDirectory = 0;
        long lumpBytes = 0;
        long elapsedTicks = 0;
        long modelMapDirectoryBytes = 0;
        int readWhole = 0;
        long readWholeBytes = 0;

        foreach (string map in folders.Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.bsp"))
            .Order(StringComparer.OrdinalIgnoreCase))
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            PakFile pak;

            try
            {
                pak = PakFile.ReadDirectory(map);
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                output.WriteLine($"  {Path.GetFileName(map)}: unreadable, {failure.Message}");
                continue;
            }

            elapsedTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
            maps++;

            int packed = pak.Paths.Count(path => path.EndsWith(".MDL", StringComparison.OrdinalIgnoreCase));

            if (pak.Count == 0 && pak.LumpBytes > 1024)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"  CONTROL: {Path.GetFileName(map)} lists nothing in a {pak.LumpBytes:N0}-byte lump"));
            }

            if (pak.ReadWhole)
            {
                // The decode reads an LZMA lump whole, which `PakFile` says where it chose the read (review 3, item 15).
                readWhole++;
                readWholeBytes += pak.LumpBytes;
            }

            if (packed > 0)
            {
                withModels++;
                models += packed;
                modelMapDirectoryBytes += pak.DirectoryBytes;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {Path.GetFileName(map)}: {packed} .mdl of {pak.Count} entries, directory {pak.DirectoryBytes:N0} B, lump {pak.LumpBytes:N0} B{(pak.ReadWhole ? ", LZMA, read whole" : string.Empty)}"));
            }

            directoryBytes += pak.DirectoryBytes;
            largestDirectory = Math.Max(largestDirectory, pak.DirectoryBytes);
            lumpBytes += pak.LumpBytes;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{maps} maps; {withModels} pack a .mdl ({models} in all); directories {directoryBytes:N0} B in all, largest " +
            $"{largestDirectory:N0} B; lumps {lumpBytes:N0} B in all; listing every directory took " +
            $"{System.Diagnostics.Stopwatch.GetElapsedTime(0, elapsedTicks).TotalMilliseconds:F0} ms"));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"over the {withModels} that pack a .mdl, directories {modelMapDirectoryBytes:N0} B, " +
            $"{(withModels == 0 ? 0 : modelMapDirectoryBytes / withModels):N0} B a map; {readWhole} lumps LZMA, read whole, " +
            $"{readWholeBytes:N0} B"));
    }
}
