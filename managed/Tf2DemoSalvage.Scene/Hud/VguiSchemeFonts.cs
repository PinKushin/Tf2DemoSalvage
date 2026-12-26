using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>A scheme's fonts as handles: `vgui2.dll`'s `CScheme_LoadFonts` (0x18000e040) and `ReloadFontGlyphs` (0x18000ebf0).</summary>
/// <remarks>
/// <list type="bullet">
/// <item>`CustomFontFiles`: an entry with a value is a font file; an entry that is a block names its file in `font`, its
/// face in `name`, and — under a sub-block named for the current language — a `range` scanned as <c>%x %x</c> and put in
/// order. Every named file goes to `AddCustomFontFile` (the surface resolves it on disk through the GAME, then PLATFORM,
/// search paths); a range is registered against the face only when one was found.</item>
/// <item>`Fonts`: each entry makes a `-no` handle unless `isproportional` is `only`, then a `-p` handle, keyed without case
/// (`GetFont`, 0x18000d0c0).</item>
/// <item>`ReloadFontGlyphs`: each handle gets the glyph set <see cref="VguiFonts.Resolve"/> chooses and its face's range; a
/// handle nothing covers is left empty and draws nothing. Bitmap fonts are not modelled.</item>
/// </list>
/// </remarks>
public sealed class VguiSchemeFonts
{
    private readonly Dictionary<(string Name, bool Proportional), VguiFontAmalgam> _handles = new(Comparer.Instance);
    private readonly Dictionary<string, (int Min, int Max)> _ranges = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The font files given to Windows, once each.</summary>
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _language;
    private KeyValuesTree _block;

    private VguiSchemeFonts(KeyValuesTree block, string language)
    {
        _block = block;
        _language = language;
    }

    /// <summary>Loads the fonts of a scheme file.</summary>
    /// <param name="root">The scheme file's root.</param>
    /// <param name="manager">The font manager.</param>
    /// <param name="fullPath">A game path to the file on disk, or null when there is none.</param>
    /// <param name="language">The game's language.</param>
    /// <param name="screenTall">The screen tall, for glyph set choice and proportional scaling.</param>
    /// <returns>The handles.</returns>
    public static VguiSchemeFonts Load(KeyValuesTree root, VguiFontManager manager, Func<string, string?> fullPath, string language, int screenTall)
    {
        ArgumentNullException.ThrowIfNull(root);

        VguiSchemeFonts fonts = new(root.FindOrCreate("Fonts"), language);
        fonts.Reload(root, manager, fullPath, screenTall);

        return fonts;
    }

    /// <summary>The scheme file read again, which may be another HUD's by now (D193): its fonts as it has them, a name it had before keeping its handle.</summary>
    /// <param name="root">The scheme file's root.</param>
    /// <param name="manager">The font manager the handles are of.</param>
    /// <param name="fullPath">A game path to the file on disk, or null when there is none.</param>
    /// <param name="screenTall">The screen tall.</param>
    /// <remarks>
    /// *Read in the binary* (`vgui2.dll` of 2026-12, x64): `LoadSchemeFromFileEx` (0x18000e6e0) reads a loaded scheme no more, it refills its glyphs;
    /// only `ReloadSchemes` (0x18000f460), a developer's key, does, and it throws every scheme away and makes new handles. TF2 changes its HUD by a
    /// restart. With new handles here a panel that asked for its font once would draw nothing in the new HUD, so the names keep theirs.
    /// </remarks>
    public void Reload(KeyValuesTree root, VguiFontManager manager, Func<string, string?> fullPath, int screenTall)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(fullPath);

        _block = root.FindOrCreate("Fonts");
        _ranges.Clear();

        foreach (KeyValuesTree entry in root.FindOrCreate("CustomFontFiles").Children)
        {
            AddCustomFontFile(entry, manager, fullPath, _language);
        }

        HashSet<(string, bool)> named = new(Comparer.Instance);

        foreach (KeyValuesTree font in _block.Children)
        {
            if (!string.Equals(font.Find("isproportional")?.Value, "only", StringComparison.Ordinal))
            {
                named.Add((font.Name, false));
            }

            named.Add((font.Name, true));
        }

        foreach ((string, bool) gone in _handles.Keys.Where(one => !named.Contains(one)).ToList())
        {
            manager.Forget(_handles[gone]);
            _handles.Remove(gone);
        }

        foreach ((string, bool) name in named.Where(one => !_handles.ContainsKey(one)))
        {
            _handles[name] = manager.CreateFont();
        }

        ReloadFontGlyphs(manager, screenTall);
    }

    /// <summary>`ReloadFontGlyphs`: every handle filled for a screen, the same handles however often (B1060).</summary>
    /// <param name="manager">The font manager that made them, its fonts cleared (<see cref="VguiFontManager.ClearAllFonts"/>).</param>
    /// <param name="screenTall">The screen tall.</param>
    public void ReloadFontGlyphs(VguiFontManager manager, int screenTall)
    {
        ArgumentNullException.ThrowIfNull(manager);

        foreach (((string name, bool proportional), VguiFontAmalgam handle) in _handles)
        {
            if (VguiFonts.Resolve(_block, name, proportional, screenTall, _language) is not { } glyphSet)
            {
                handle.Clear();
                continue;
            }

            (int min, int max) = _ranges.TryGetValue(glyphSet.Name, out (int, int) range) ? range : (0, 0);

            manager.SetFontGlyphSet(handle, glyphSet, min, max);
        }
    }

    /// <summary>`GetFont`.</summary>
    /// <param name="name">The scheme font's name.</param>
    /// <param name="proportional">Whether the proportional handle is asked for.</param>
    /// <returns>The handle, or null — handle 0 — when there is none.</returns>
    public VguiFontAmalgam? GetFont(string name, bool proportional) =>
        _handles.TryGetValue((name, proportional), out VguiFontAmalgam? handle) ? handle : null;

    private void AddCustomFontFile(KeyValuesTree entry, VguiFontManager manager, Func<string, string?> fullPath, string language)
    {
        if (entry.Value is { Length: > 0 } file)
        {
            Add(file);
            return;
        }

        string? font = null;
        string? face = null;
        (int Min, int Max)? range = null;

        foreach (KeyValuesTree child in entry.Children)
        {
            if (string.Equals(child.Name, "font", StringComparison.OrdinalIgnoreCase))
            {
                font = child.Value;
            }
            else if (string.Equals(child.Name, "name", StringComparison.OrdinalIgnoreCase))
            {
                face = child.Value;
            }
            else if (string.Equals(child.Name, language, StringComparison.OrdinalIgnoreCase) && child.Find("range")?.Value is { } text)
            {
                (int low, int high) = ScanHexPair(text);

                range = low <= high ? (low, high) : (high, low);
            }
        }

        if (font is not { Length: > 0 })
        {
            return;
        }

        Add(font);

        if (range is { } found && face is not null)
        {
            _ranges[face] = found;
        }

        void Add(string path)
        {
            if (fullPath(path) is { } onDisk && _files.Add(onDisk))
            {
                manager.AddCustomFontFile(onDisk);
            }
        }
    }

    /// <summary>`sscanf( "%x %x" )` into zeroed ints; a `0x` prefix is accepted, as `%x` accepts it.</summary>
    private static (int Low, int High) ScanHexPair(string text)
    {
        string[] parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        return (Hex(parts, 0), Hex(parts, 1));

        static int Hex(string[] parts, int index)
        {
            if (index >= parts.Length)
            {
                return 0;
            }

            ReadOnlySpan<char> digits = parts[index];

            if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                digits = digits[2..];
            }

            int length = 0;

            while (length < digits.Length && char.IsAsciiHexDigit(digits[length]))
            {
                length++;
            }

            return int.TryParse(digits[..length], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) ? value : 0;
        }
    }

    /// <summary>The handle key compared as the scheme's dictionary compares it: name without case, then proportionality.</summary>
    private sealed class Comparer : IEqualityComparer<(string Name, bool Proportional)>
    {
        public static Comparer Instance { get; } = new();

        public bool Equals((string Name, bool Proportional) x, (string Name, bool Proportional) y) =>
            x.Proportional == y.Proportional && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Name, bool Proportional) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Name), obj.Proportional);
    }
}
