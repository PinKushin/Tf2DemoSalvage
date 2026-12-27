using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>`ParsePropFromKV`'s answers (`props_shared.h`).</summary>
public enum PropDataResult
{
    /// <summary>`PARSE_SUCCEEDED`.</summary>
    Succeeded,

    /// <summary>`PARSE_SUCCEEDED_ALLOWED_STATIC`.</summary>
    SucceededAllowedStatic,

    /// <summary>`PARSE_FAILED_BAD_DATA`.</summary>
    FailedBadData,

    /// <summary>`PARSE_FAILED_NO_DATA`.</summary>
    FailedNoData,
}

/// <summary>What a breakable prop's `prop_data` sets on it: `IBreakableWithPropData`'s members the client reads (`physpropclientside.h:53-85`).</summary>
public readonly record struct PropSettings()
{
    /// <summary>`m_iPhysicsMode`: `PHYSICS_MULTIPLAYER_AUTODETECT` 0, `SOLID` 1, `NON_SOLID` 2, `CLIENTSIDE` 3 (`props_shared.h`).</summary>
    public int PhysicsMode { get; init; }

    /// <summary>`m_iHealth`.</summary>
    public int Health { get; init; }

    /// <summary>`m_iszBreakableModel`: the section of `BreakableModels` its generic pieces come from; null for none.</summary>
    public string? BreakableModel { get; init; }

    /// <summary>`m_iBreakableSkin`.</summary>
    public int BreakableSkin { get; init; }

    /// <summary>`m_iBreakableCount`.</summary>
    public int BreakableCount { get; init; }

    /// <summary>`m_iMaxBreakableSize`: how far into the section a piece may be drawn from.</summary>
    public int MaxBreakableSize { get; init; }

    /// <summary>`m_iInteractions`, a bit to each of <see cref="PropData.Interactions"/>.</summary>
    public int Interactions { get; init; }
}

/// <summary>
/// `CPropData` (`props_shared.cpp:141-490`): the game's `scripts/propdata.txt`, and what a model's own `prop_data` block makes of a prop.
/// </summary>
/// <remarks>
/// *Not here:* what nothing on the client reads back: the damage table and its three modifiers, line of sight, walkability, the explosive's size,
/// and `multiplayer_break`, whose setter is empty for a client's prop (`physpropclientside.h:84`).
/// </remarks>
public sealed class PropData
{
    /// <summary>`sPropdataInteractionSections` (`props_shared.cpp:155-175`): section, key and value.</summary>
    internal static readonly (string Section, string Key, string Value)[] Interactions =
    [
        ("physgun_interactions", "onworldimpact", "stick"),
        ("physgun_interactions", "onfirstimpact", "break"),
        ("physgun_interactions", "onfirstimpact", "paintsplat"),
        ("physgun_interactions", "onfirstimpact", "impale"),
        ("physgun_interactions", "onlaunch", "spin_none"),
        ("physgun_interactions", "onlaunch", "spin_zaxis"),
        ("physgun_interactions", "onbreak", "explode_fire"),
        ("physgun_interactions", "damage", "none"),
        ("fire_interactions", "flammable", "yes"),
        ("fire_interactions", "explosive_resist", "yes"),
        ("fire_interactions", "ignite", "halfhealth"),
        ("physgun_interactions", "onpickup", "create_flare"),
        ("physgun_interactions", "allow_overhead", "yes"),
        ("world_interactions", "onworldimpact", "bloodsplat"),
    ];

    /// <summary>`PROPINTER_WORLD_BLOODSPLAT`: where it touches, it leaves blood (`physpropclientside.cpp:165-176`).</summary>
    public const int WorldBloodsplat = 13;

    private readonly KeyValuesTree? _root;

    private PropData(KeyValuesTree? root) => _root = root;

    /// <summary>`CPropData::ParsePropDataFile`: `scripts/propdata.txt`.</summary>
    /// <param name="open">Reads a game file, null for one absent.</param>
    /// <returns>It; with no file, one that knows no base and no piece.</returns>
    public static PropData Read(Func<string, byte[]?> open)
    {
        ArgumentNullException.ThrowIfNull(open);

        const string Path = "scripts/propdata.txt";
        return new PropData(open(Path) is { } file ? KeyValuesTree.Load(file, Path, open) : null);
    }

    /// <summary>
    /// `C_PhysPropClientside::ParsePropData` (`physpropclientside.cpp:211-231`): the `prop_data` block of a model's own key values, over what the
    /// map gave the prop.
    /// </summary>
    /// <param name="modelKeyValues">`GetModelKeyValueText`; empty for a model with none.</param>
    /// <param name="prop">The prop as the map made it, and after it as the block leaves it.</param>
    /// <param name="size">`OBBSize()`.</param>
    /// <returns>What came of it. A base the file does not have leaves the prop as it was.</returns>
    public PropDataResult Parse(ReadOnlySpan<byte> modelKeyValues, ref PropSettings prop, Vector3 size)
    {
        if (modelKeyValues.Length == 0)
        {
            return PropDataResult.FailedNoData;
        }

        KeyValuesTree model = KeyValuesTree.Load(modelKeyValues, string.Empty, static _ => null);
        return model.Find("prop_data") is { } section ? Parse(section, model, ref prop, size) : PropDataResult.FailedNoData;
    }

    /// <summary>How many bases a prop's data may stand on, one on the other.</summary>
    private const int MostBases = 32;

    /// <summary>`ParsePropFromKV` (`props_shared.cpp:263-419`).</summary>
    /// <remarks>
    /// The engine follows bases for ever, one that names itself too. A map can carry its own `propdata.txt`, and a stack that runs out ends the program, so
    /// here a chain past <see cref="MostBases"/> is a base the file does not have. TF2's own is at most a few long.
    /// </remarks>
    private PropDataResult Parse(KeyValuesTree section, KeyValuesTree interactions, ref PropSettings prop, Vector3 size, int bases = 0)
    {
        PropDataResult based = PropDataResult.Succeeded;

        // "Do we have a base?"
        if (section.Find("base")?.Value is { Length: > 0 } named)
        {
            // `ParsePropFromBase`: its interactions are inside its own section, the model's beside it.
            if (_root is null)
            {
                return PropDataResult.FailedNoData;
            }

            if (bases == MostBases || _root.Find(named) is not { } parent)
            {
                return PropDataResult.FailedBadData;
            }

            based = Parse(parent, parent, ref prop, size, bases + 1);
            if (based is PropDataResult.FailedBadData or PropDataResult.FailedNoData)
            {
                return based;
            }
        }

        string? breakable = section.Find("breakable_model")?.Value ?? prop.BreakableModel;
        int mask = prop.Interactions;

        for (int index = 0; index < Interactions.Length; index++)
        {
            (string block, string key, string value) = Interactions[index];
            if (string.Equals(interactions.Find(block)?.Find(key)?.Value, value, StringComparison.OrdinalIgnoreCase))
            {
                mask |= 1 << index;
            }
        }

        prop = prop with
        {
            // `SetPhysicsMode`: "if not set by map", and so not where a base has set it either.
            PhysicsMode = prop.PhysicsMode == 0 ? Integer(section, "physicsmode", 0) : prop.PhysicsMode,
            Health = Integer(section, "health", prop.Health),
            BreakableModel = string.IsNullOrEmpty(breakable) ? null : breakable,
            BreakableSkin = Integer(section, "breakable_skin", prop.BreakableSkin),
            BreakableCount = Integer(section, "breakable_count", prop.BreakableCount),
            MaxBreakableSize = LargestPiece(size),
            Interactions = mask,
        };

        return based == PropDataResult.SucceededAllowedStatic || Integer(section, "allowstatic", 0) != 0
            ? PropDataResult.SucceededAllowedStatic
            : PropDataResult.Succeeded;
    }

    /// <summary>`SetMaxBreakableSize`: the area of the two largest sides over 32 by 32, rounded down (`props_shared.cpp:382-389`).</summary>
    private static int LargestPiece(Vector3 size)
    {
        size[SmallestAxis(size)] = 1f;
        return (int)MathF.Floor((float)(size.X * size.Y * size.Z / (32.0 * 32.0)));
    }

    /// <summary>`SmallestAxis` (`props_shared.cpp:66-77`).</summary>
    /// <param name="size">The sides.</param>
    /// <returns>The axis.</returns>
    public static int SmallestAxis(Vector3 size)
    {
        int smaller = size.X < size.Y ? 0 : 1;
        return size[smaller] < size.Z ? smaller : 2;
    }

    /// <summary>`GetRandomChunkModel` (`props_shared.cpp:461-490`): the models a prop's generic pieces are drawn from, smallest first.</summary>
    /// <param name="breakable">`GetBreakableModel()`: the section, met by how it begins.</param>
    /// <param name="largest">`GetMaxBreakableSize()`, −1 for any.</param>
    /// <returns>Those a piece may be; none for a section the file does not have.</returns>
    public IReadOnlyList<string> Pieces(string breakable, int largest)
    {
        ArgumentNullException.ThrowIfNull(breakable);

        foreach (KeyValuesTree chunk in _root?.Find("BreakableModels")?.Children ?? [])
        {
            // `Q_strncmp( type, section, strlen( section ) )`.
            if (chunk.Name.StartsWith(breakable, StringComparison.Ordinal))
            {
                int count = largest == -1 ? chunk.Children.Count : Math.Min(Math.Max(largest, 0) + 1, chunk.Children.Count);
                List<string> models = new(count);
                for (int index = 0; index < count; index++)
                {
                    models.Add(chunk.Children[index].Name);
                }

                return models;
            }
        }

        return [];
    }

    private static int Integer(KeyValuesTree section, string key, int fallback) =>
        section.Find(key)?.Value is { } value ? CStdlib.Atoi(value) : fallback;
}
