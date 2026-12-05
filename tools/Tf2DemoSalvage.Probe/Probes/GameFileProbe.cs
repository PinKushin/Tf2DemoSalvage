using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>One file out of the game's content, by the path the engine would ask for.</summary>
/// <remarks>
/// **The game's shipped data is a source, and it is the one nobody thinks of** — `CLAUDE.md` names it as the fifth,
/// and it has already answered two questions filed as needing a decompiler. But every existing probe that reaches
/// it does so for a particular KIND of file: `vmt` prefixes `materials/` and appends `.vmt`, `particles` only walks
/// `.pcf`s, `weapon-script` only looks under `scripts/`. Asking "what does `particles/particles_manifest.txt`
/// contain" had no answer that was not a one-off edit to one of them.
///
/// **Through `GameArchives`, which is the production search path** — `gameinfo.txt` order, `custom/` and loose
/// files ahead of the VPKs — so this answers what the install's search path resolves, not what happens to be in one
/// archive. It is the install as `gameinfo.txt` declares it: the viewer's own HUD choice (`WithHud`), its own custom
/// folder and a map's pakfile are not in it, and `custom/` is, so a hit can be the user's content and says which source.
///
/// <code>
///   game-file particles/particles_manifest.txt      — print it as text
///   game-file &lt;path&gt; hex [bytes]                    — print it as hex, for a binary
///   game-file list &lt;glob-or-prefix&gt;                 — every path the search would resolve, with its winning source (D280)
///   game-file grep &lt;regex&gt; [path-glob]              — `path:line: text  [source]` in text files (first 50, then counts); binaries skipped
/// </code>
///
/// **list and grep walk loose folders too** (`GameArchives.Entries`), unlike the VPK-only `Paths()` census.
/// </remarks>
public sealed class GameFileProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "game-file";

    /// <inheritdoc/>
    public string Summary =>
        "one file out of the game's content, or list/grep the shipped data without extracting: game-file <path> [hex [bytes]] | list <glob-or-prefix> | grep <regex> [path-glob]";

    /// <summary>How much of a binary to dump when no length is given.</summary>
    private const int DefaultHexBytes = 256;

    /// <summary>Grep prints this many matches, then counts the rest.</summary>
    private const int MaxMatches = 50;

    /// <summary>The usage line, for no arguments and for a list or grep without its pattern.</summary>
    private const string Usage = "Usage: game-file <path> [hex [bytes]] | list <glob-or-prefix> | grep <regex> [path-glob]";

    /// <summary>Bytes per hex row.</summary>
    private const int Row = 16;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        bool list = arguments.Count > 0 && arguments[0].Equals("list", StringComparison.OrdinalIgnoreCase);
        bool grep = arguments.Count > 0 && arguments[0].Equals("grep", StringComparison.OrdinalIgnoreCase);

        if (arguments.Count == 0 || ((list || grep) && arguments.Count < 2))
        {
            output.WriteLine(Usage);
            return;
        }

        if (ProbeInstall.Folder(output) is not { } game)
        {
            output.WriteLine("No TF2 install found, so there is nothing to read.");
            return;
        }

        GameArchives archives = GameArchives.Open(game);

        // Sources print relative to the install, so `tf` and each `custom/<name>` are told apart.
        string install = Path.GetDirectoryName(Path.GetFullPath(game).TrimEnd('/', '\\')) ?? game;

        try
        {
            if (list)
            {
                int count = 0;

                foreach ((string path, string source) in Winners(archives, arguments[1]))
                {
                    count++;
                    output.WriteLine($"{path}  [{Path.GetRelativePath(install, source)}]");
                }

                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{count} paths"));

                return;
            }

            if (grep)
            {
                Grep(output, archives, install,
                    new Regex(arguments[1], RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TextSearch.MatchTimeout),
                    arguments.Count > 2 ? arguments[2] : "*");

                return;
            }
        }
        catch (Exception failure) when (failure is ArgumentException or RegexMatchTimeoutException)
        {
            // A pattern that does not parse, or one too slow to finish, is the asker's to fix: one line, not a trace.
            output.WriteLine($"Bad pattern: {failure.Message}");

            return;
        }

        if (archives.Read(arguments[0]) is not { Length: > 0 } content)
        {
            output.WriteLine($"'{arguments[0]}' is not in the game's content.");

            // **The control an absence needs.** A miss is far more likely to be a mistyped path than a file the
            // game does not ship (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`).
            output.WriteLine(
                archives.Read("scripts/items/items_game.txt") is null
                    ? "  and neither is items_game.txt, so the SEARCH PATH is broken, not the path asked for."
                    : "  items_game.txt reads, so the search path works and this file is absent or misspelled.");

            return;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"{arguments[0]}  ({content.Length} bytes)"));
        output.WriteLine();

        if (arguments.Count > 1 && arguments[1].Equals("hex", StringComparison.OrdinalIgnoreCase))
        {
            Hex(output, content, arguments.Count > 2
                ? int.Parse(arguments[2], CultureInfo.InvariantCulture)
                : DefaultHexBytes);

            return;
        }

        output.WriteLine(Encoding.UTF8.GetString(content).TrimEnd('\0'));
    }

    /// <summary>Paths matching a glob (`*`, `?`) or, with no wildcard, a prefix; first source in search order wins a path.</summary>
    private static IEnumerable<(string Path, string Source)> Winners(GameArchives archives, string pattern)
    {
        Regex match = TextSearch.Glob(pattern);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string path, string source) in archives.Entries(true))
        {
            if (match.IsMatch(path) && seen.Add(path))
            {
                yield return (path, source);
            }
        }
    }

    /// <summary>
    /// First <see cref="MaxMatches"/> matching lines as `path:line: text  [source]`, then a count of everything, so an
    /// empty answer can be told from a glob that matched nothing or files that were all binary.
    /// </summary>
    private static void Grep(TextWriter output, GameArchives archives, string install, Regex pattern, string glob)
    {
        int searched = 0;
        int binary = 0;
        int matches = 0;

        foreach ((string path, string source) in Winners(archives, glob))
        {
            if (TextSearch.IsBinaryByName(path) || archives.Read(path) is not { } content || TextSearch.Decode(content) is not { } text)
            {
                binary++;
                continue;
            }

            searched++;

            foreach ((int line, string shown) in TextSearch.Matches(text, pattern))
            {
                if (++matches <= MaxMatches)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture, $"{path}:{line}: {shown}  [{Path.GetRelativePath(install, source)}]"));
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"searched {searched} text files, skipped {binary} binary or unreadable, {matches} matches ({Math.Min(matches, MaxMatches)} shown)"));
    }

    /// <summary>The first bytes, as hex and printable text.</summary>
    private static void Hex(TextWriter output, byte[] content, int bytes)
    {
        int limit = Math.Min(bytes, content.Length);

        for (int at = 0; at < limit; at += Row)
        {
            int run = Math.Min(Row, limit - at);

            StringBuilder hex = new();
            StringBuilder text = new();

            for (int one = 0; one < run; one++)
            {
                byte value = content[at + one];

                hex.Append(value.ToString("x2", CultureInfo.InvariantCulture)).Append(' ');
                text.Append(value is >= 0x20 and < 0x7F ? (char)value : '.');
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"  {at:x6}  {hex,-48} {text}"));
        }
    }
}
