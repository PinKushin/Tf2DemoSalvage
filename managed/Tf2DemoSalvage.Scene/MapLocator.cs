using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Finds a map's BSP: in the user's TF2 install first, then in this application's own folder.
/// </summary>
/// <remarks>
/// **The install path cannot be assumed.** Steam supports several library folders, and games
/// routinely live on a different drive from Steam itself — on this project's development machine
/// Steam is under Program Files while TF2 and its 233 maps are on <c>F:</c>. A locator that
/// guessed the default path would find nothing and be right about the guess.
///
/// So the libraries come from <c>steamapps/libraryfolders.vdf</c>, and the one holding TF2 is
/// identified by app id 440 appearing in its <c>apps</c> block rather than by looking for the
/// folder — a library can contain a leftover directory for a game that is no longer installed.
///
/// **The user's install is read-only to us**, per <c>DECISIONS.md</c> D32. Anything downloaded
/// lands in this application's own maps folder, so a parser bug cannot corrupt their game and a
/// malicious map cannot be planted where the game itself would load it.
/// </remarks>
public sealed partial class MapLocator
{
    /// <summary>TF2's Steam application id.</summary>
    private const string Tf2AppId = "440";

    /// <summary>Where a library keeps an installed TF2's maps.</summary>
    private static readonly string[] MapsUnderLibrary =
        ["steamapps", "common", "Team Fortress 2", "tf", "maps"];

    private readonly string _libraryFile;
    private readonly string _ownMaps;
    private readonly string[] _userFolders;

    /// <summary>Creates a locator.</summary>
    /// <param name="libraryFile">
    /// Path to Steam's <c>libraryfolders.vdf</c>, or empty when no Steam root is known. Empty searches no library and
    /// still searches every other folder (B890): refusing it lost the game folder's maps and our downloads with it.
    /// </param>
    /// <param name="ownMapsFolder">This application's own maps folder.</param>
    /// <param name="userFolders">
    /// Folders the user configured explicitly, searched before anything auto-detected.
    /// </param>
    /// <remarks>
    /// **A configured folder beats a detected one, always.** Someone only sets this when detection
    /// got it wrong or when their maps live somewhere the scheme does not cover — a portable
    /// install, a network share, a folder of community maps kept outside Steam entirely. Ordering
    /// it after the automatic search would make the setting look broken in exactly the situation
    /// it exists for.
    /// </remarks>
    public MapLocator(string libraryFile, string ownMapsFolder, params string[] userFolders)
    {
        ArgumentNullException.ThrowIfNull(libraryFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownMapsFolder);
        ArgumentNullException.ThrowIfNull(userFolders);

        _libraryFile = libraryFile;
        _ownMaps = ownMapsFolder;
        _userFolders = userFolders;
    }

    /// <summary>Every copy of a map, in the order the folders are searched (B894).</summary>
    /// <param name="mapName">Map name as a demo header carries it, without extension.</param>
    /// <param name="checksum">The version a demo recorded, whose kept download comes first; null for the plain name alone.</param>
    /// <returns>
    /// The full paths; two folders can hold two versions of one name. None rather than an exception for a map nobody has: a
    /// demo can name a community map that was never installed, and the viewer still plays the demo without one.
    /// </returns>
    /// <exception cref="ArgumentException">The name is empty or contains a path.</exception>
    public IEnumerable<string> FindAll(string mapName, IReadOnlyList<byte>? checksum = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapName);
        EnsureIsAName(mapName);

        string file = mapName + ".bsp";
        string[] versioned = checksum is { Count: > 0 }
            ? [Path.Combine(_ownMaps, MapDownloader.CacheName(new MapWanted(mapName, checksum)))]
            : [];

        // Explicitly configured folders first: the user set them because the automatic search was
        // wrong, so letting detection win would defeat the setting.
        //
        // Then the game's own copy: it is the one the game would load, and the one nobody
        // downloaded from a stranger. Then ours.
        return versioned
            .Concat(_userFolders.Select(folder => Path.Combine(folder, file)))
            .Concat(ReadLibrariesWithTf2().Select(library => Path.Combine([library, .. MapsUnderLibrary, file])))
            .Append(Path.Combine(_ownMaps, file))
            .Where(File.Exists);
    }

    /// <summary>Refuses a name that is really a path.</summary>
    /// <param name="mapName">The name, from a demo header.</param>
    /// <exception cref="ArgumentException">The name contains a path, or is a Windows device's.</exception>
    /// <remarks>
    /// **The name comes from a demo header, which is untrusted.** Without this, a header naming
    /// `..\..\Windows\System32\config\SAM` would send the search wherever its author liked -
    /// the classic path traversal, arriving through a file the user was told is just a replay. Nor may it choose where a
    /// downloaded file lands, or what is requested from a mirror, so <see cref="MapDownloader"/> asks this too.
    /// </remarks>
    internal static void EnsureIsAName(string mapName)
    {
        if (mapName.Contains('/', StringComparison.Ordinal) ||
            mapName.Contains('\\', StringComparison.Ordinal) ||
            mapName.Contains("..", StringComparison.Ordinal) ||
            Path.IsPathRooted(mapName) ||
            mapName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException(
                $"'{mapName}' is not a map name; it contains a path.", nameof(mapName));
        }

        // What Windows looks at: the name up to its first dot, without trailing spaces, whatever the ending.
        if (DeviceNames.Contains(mapName.Split('.')[0].TrimEnd(' ')))
        {
            throw new ArgumentException(
                $"'{mapName}' is not a map name; it names a Windows device.", nameof(mapName));
        }
    }

    /// <summary>Names Windows opens as a device in any folder and with any ending: <c>con.bsp</c> is the console.</summary>
    private static readonly HashSet<string> DeviceNames = new(
        [
            "con", "nul", "aux", "prn",
            .. Enumerable.Range(1, 9).SelectMany(static port => new[] { $"com{port}", $"lpt{port}" }),
        ],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Finds the game's <c>tf</c> folder, where its content archives live.</summary>
    /// <returns>The folder, or null when the game is not installed.</returns>
    /// <remarks>
    /// The same Steam library search that finds a map, stopping one level higher: a map lives in
    /// <c>tf/maps</c>, and the materials, textures and the <c>custom</c> folder live in <c>tf</c>.
    ///
    /// Null is a normal answer. Without the game a demo still opens, the map's own content still
    /// resolves, and the surfaces the game would have textured fall back to their recorded colour.
    /// </remarks>
    public string? FindGameFolder()
    {
        foreach (string library in ReadLibrariesWithTf2())
        {
            // MapsUnderLibrary ends in "maps"; the folder wanted here is its parent.
            string maps = Path.Combine([library, .. MapsUnderLibrary]);
            string? game = Path.GetDirectoryName(maps);

            if (game is not null && Directory.Exists(game))
            {
                return game;
            }
        }

        return null;
    }

    /// <summary>Reads the library folders that have TF2 installed.</summary>
    /// <remarks>
    /// A deliberately small VDF reader rather than a general one. The file is a nest of quoted
    /// key/value pairs, and all that is needed is each block's <c>path</c> and whether its
    /// <c>apps</c> list mentions 440 - so this tracks brace depth and the most recent path,
    /// which is enough and has no format surprises to get wrong.
    ///
    /// Any failure to read yields an empty list rather than throwing: Steam may not be installed,
    /// and this application is a demo viewer rather than a game launcher. An empty or whitespace
    /// library file names no library, so it yields an empty list without reading (B890).
    /// </remarks>
    private List<string> ReadLibrariesWithTf2()
    {
        List<string> libraries = [];

        if (string.IsNullOrWhiteSpace(_libraryFile))
        {
            return libraries;
        }

        string content;

        try
        {
            content = File.ReadAllText(_libraryFile);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return libraries;
        }

        string? currentPath = null;

        foreach (GroupCollection groups in KeyValue().Matches(content).Select(match => match.Groups))
        {
            string key = groups["key"].Value;
            string value = groups["value"].Value;

            if (string.Equals(key, "path", StringComparison.OrdinalIgnoreCase))
            {
                // A VDF escapes backslashes. Reading them literally gives a path that exists
                // nowhere, and a locator that silently finds nothing.
                currentPath = value.Replace(@"\\", @"\", StringComparison.Ordinal);
                continue;
            }

            if (string.Equals(key, Tf2AppId, StringComparison.Ordinal) && currentPath is not null)
            {
                libraries.Add(currentPath);
                currentPath = null;
            }
        }

        return libraries;
    }

    /// <summary>Matches one quoted key and its quoted value.</summary>
    [GeneratedRegex("\"(?<key>[^\"]+)\"\\s+\"(?<value>[^\"]*)\"")]
    private static partial Regex KeyValue();
}
