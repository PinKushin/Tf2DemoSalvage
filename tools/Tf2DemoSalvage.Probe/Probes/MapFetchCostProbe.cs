using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What a first open of a demo on an UNINSTALLED map costs, serial against overlapped (B883, B873 review 4 item 11): the
/// map's download, then the decode with the map's facts — the viewer's order since B873 part 2 — against the
/// max(download, decode) B507 had.
/// </summary>
/// <remarks>
/// **The production path for both halves**: <see cref="MapProvider.PrepareAsync"/> — the call the viewer's load makes —
/// over a provider whose own maps folder is a FRESH temporary one and that searches no install, so the map is downloaded
/// rather than found; then <see cref="DecodedDemo.Read"/> with the install's class scripts and
/// <see cref="GameContent.ModelFactsAt"/> over the fetched map, as the asynchronous load passes them. **The control** is
/// a second fetch through the same provider, which must find the map now on disk and cost almost nothing — a fetch that
/// cost the same twice was never a download. Under the machine-wide lock: it decodes a whole match.
/// <code>
///   map-fetch-cost demostf-cp_gullywash_f9-2026-08-09-0326
/// </code>
/// </remarks>
public sealed class MapFetchCostProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "map-fetch-cost";

    /// <inheritdoc/>
    public string Summary =>
        "a first open on an uninstalled map: download, decode, serial vs overlapped (B883): map-fetch-cost <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        MapLocator locator = new(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path || locator.FindGameFolder() is not { } folder)
        {
            output.WriteLine(Summary);
            return;
        }

        string fresh = Path.Combine(Path.GetTempPath(), "tf2ds-map-fetch-cost-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fresh);

        try
        {
            using MapProvider maps = new(string.Empty, fresh, () => MapDownloader.Create(fresh), static () => null);

            Stopwatch fetchClock = Stopwatch.StartNew();
            string? fetchedName = null;
            MapFetch fetched = maps.PrepareAsync(path, name => fetchedName = name, CancellationToken.None).GetAwaiter().GetResult();
            fetchClock.Stop();

            Stopwatch againClock = Stopwatch.StartNew();
            MapFetch again = maps.PrepareAsync(path, _ => { }, CancellationToken.None).GetAwaiter().GetResult();
            againClock.Stop();

            if (fetched.Path is null || fetchedName is null)
            {
                output.WriteLine($"no download happened: path {fetched.Path ?? "(none)"}, status \"{fetched.Status}\"");
                return;
            }

            GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);
            Stopwatch decodeClock = Stopwatch.StartNew();
            DecodedDemo decoded = DecodedDemo.Read(
                path, NullLogger.Instance, classes: game.ClassAnimation, models: game.ModelFactsAt(fetched.Path, NullLogger.Instance));
            decodeClock.Stop();

            double fetch = fetchClock.Elapsed.TotalSeconds;
            double decode = decodeClock.Elapsed.TotalSeconds;

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(path)} on {fetchedName}: {new FileInfo(fetched.Path).Length:N0} bytes fetched in {fetch:0.00} s; " +
                $"decode {decode:0.00} s ({(decoded.Timeline is null ? "no timeline" : "timeline built")})"));
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"serial {fetch + decode:0.00} s; overlapped max {Math.Max(fetch, decode):0.00} s; overlap would save {Math.Min(fetch, decode):0.00} s"));
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"CONTROL the second prepare found it on disk in {againClock.Elapsed.TotalSeconds:0.000} s ({(again.Path is null ? "NOT found" : "found")})"));
        }
        finally
        {
            Directory.Delete(fresh, recursive: true);
        }
    }
}
