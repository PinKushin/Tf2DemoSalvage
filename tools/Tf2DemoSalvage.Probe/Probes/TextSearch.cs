using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The text half of `game-file list` and `grep` (D280): the path pattern, which files are text, and the matching lines.</summary>
/// <remarks>
/// Apart from the probe so `Content.Tests` can link it and hold each rule to a fixture: the probe itself needs an install.
/// </remarks>
internal static class TextSearch
{
    /// <summary>Bound on one regex match, so a pathological pattern fails instead of hanging.</summary>
    public static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(5);

    /// <summary>A printed line is cut to this many characters around its match, so one long line cannot flood the output.</summary>
    public const int MaxShown = 200;

    /// <summary>
    /// Extensions grep skips without reading: archives, maps, demos, textures, models, sound, fonts and executables. A loose
    /// `tf/` walk reaches the numbered VPKs and the maps, each read in full otherwise only to be found binary.
    /// </summary>
    private static readonly HashSet<string> BinaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vpk", ".bsp", ".dem", ".vtf", ".mdl", ".vvd", ".vtx", ".phy", ".ani", ".wav", ".mp3", ".ogg", ".ttf", ".otf",
        ".dll", ".exe", ".so", ".dylib", ".png", ".jpg", ".jpeg", ".tga", ".bik", ".webm", ".cache", ".nav", ".lmp",
        ".ain", ".zip", ".7z", ".pcf", ".vcd", ".image",
    };

    /// <summary>A glob (`*`, `?`) matched whole, or with no wildcard a prefix; case-insensitive, either separator.</summary>
    public static Regex Glob(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        string normal = pattern.Replace('\\', '/');
        string escaped = Regex.Escape(normal);

        return new Regex(
            normal.IndexOfAny(['*', '?']) < 0
                ? "^" + escaped
                : "^" + escaped.Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
            MatchTimeout);
    }

    /// <summary>Whether the name alone says the file is binary, so it is not read.</summary>
    public static bool IsBinaryByName(string path) => BinaryExtensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// The text, or null for a binary. A byte-order mark decides the encoding (UTF-8, UTF-16 either way round) and is not
    /// part of the text; without one, a NUL anywhere makes the file binary and the rest is UTF-8.
    /// </summary>
    /// <remarks>
    /// The mark first because TF2's localization files are UTF-16 and full of NULs, and are the files most worth searching.
    /// </remarks>
    public static string? Decode(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        bool marked = content is [0xEF, 0xBB, 0xBF, ..] or [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..];

        if (!marked && Array.IndexOf(content, (byte)0) >= 0)
        {
            return null;
        }

        using StreamReader reader = new(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        return reader.ReadToEnd();
    }

    /// <summary>Each line the pattern matches, numbered from 1, without its line ending, cut to <see cref="MaxShown"/> around the match.</summary>
    public static IEnumerable<(int Line, string Text)> Matches(string text, Regex pattern)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(pattern);

        return Lines(text, pattern);
    }

    /// <summary>The iterator behind <see cref="Matches"/>, so its argument checks run at the call.</summary>
    private static IEnumerable<(int Line, string Text)> Lines(string text, Regex pattern)
    {
        using StringReader reader = new(text);
        int number = 0;

        while (reader.ReadLine() is { } line)
        {
            number++;

            if (pattern.Match(line) is { Success: true } match)
            {
                yield return (number, Snip(line, match.Index));
            }
        }
    }

    /// <summary>The line trimmed, or a window of <see cref="MaxShown"/> characters starting a little before the match.</summary>
    private static string Snip(string line, int at)
    {
        if (line.Length <= MaxShown)
        {
            return line.Trim();
        }

        int start = Math.Clamp(at - (MaxShown / 4), 0, line.Length - MaxShown);

        return "…" + line.Substring(start, MaxShown).Trim() + "…";
    }
}
