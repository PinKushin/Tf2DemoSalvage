using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>A model's `Particles` block (`c_baseanimating.cpp:1296-1306`, B1026).</summary>
public static class StudioModelEffects
{
    /// <summary>The effects a model lists, in its order.</summary>
    /// <param name="keyValues">`GetModelKeyValueText`; empty for a model with none.</param>
    /// <returns>They, a key left out being empty (`GetString( key, "" )`); none for a model with no such block.</returns>
    public static IReadOnlyList<ModelEffect> Read(ReadOnlySpan<byte> keyValues) =>
        keyValues.Length > 0 && KeyValuesTree.Load(keyValues, string.Empty, static _ => null).Find("Particles") is { } block
            ? [.. block.Children.Select(static effect => new ModelEffect(Text(effect, "name"), Text(effect, "attachment_type"), Text(effect, "attachment_point")))]
            : [];

    private static string Text(KeyValuesTree effect, string key) => effect.Find(key)?.Value ?? string.Empty;
}
