using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// `GetAchievementByID( id )->GetName()` (B1313): what each `DECLARE_ACHIEVEMENT` of TF2 names (`shared/tf/achievements_tf*.cpp`), by the number an
/// `achievement_earned` carries (`tf_shareddefs.h`, `hl2orange.spa.h`).
/// </summary>
/// <remarks>The names are data (`Data/achievements.txt`, "id name"); the words are the game's own, `#name_NAME`.</remarks>
public static class TfAchievements
{
    private const string ResourceName = "Tf2DemoSalvage.Scene.achievements.txt";

    private static readonly FrozenDictionary<int, string> Names = Load();

    /// <summary>How many there are.</summary>
    public static int Count => Names.Count;

    /// <summary>An achievement's name.</summary>
    /// <param name="id">Its number.</param>
    /// <returns>The name, or null for one TF2 has not.</returns>
    public static string? NameOf(int id) => Names.GetValueOrDefault(id);

    private static FrozenDictionary<int, string> Load()
    {
        using Stream stream = typeof(TfAchievements).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"{ResourceName} is not embedded");
        using StreamReader reader = new(stream);
        Dictionary<int, string> names = [];

        while (reader.ReadLine() is { Length: > 0 } line)
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            names.Add(int.Parse(line.AsSpan(0, space), CultureInfo.InvariantCulture), line[(space + 1)..]);
        }

        return names.ToFrozenDictionary();
    }
}
