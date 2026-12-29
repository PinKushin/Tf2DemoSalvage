using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// A corpse as it was made and stays: its body, an entity for each thing it wears, and what it threw (`CreateTFRagdoll`, `c_tf_player.cpp:681-993`;
/// `CreateBoneAttachmentsFromWearables`, `:10169-10251`; `CreateTFGibs`, `:1088-1107`; B1217). What a frame changes of it is <see cref="RagdollProps.Fill"/>'s.
/// </summary>
/// <param name="Body">Its body, whole in color; null for one blown to pieces, or of no class with a model.</param>
/// <param name="Worn">Its `C_EconWearableGib`s, each merged onto the body.</param>
/// <param name="Pieces">Its pieces or its head, each with its `fadetime`.</param>
[SharedByCopies]
public sealed record CorpseOutfit(SceneProp? Body, IReadOnlyList<SceneProp> Worn, IReadOnlyList<(SceneProp Piece, float FadeTime)> Pieces)
{
    /// <summary>One nothing is drawn of.</summary>
    public static CorpseOutfit None { get; } = new(null, [], []);
}

/// <summary>What the install says of the dead, which <see cref="RagdollProps.Dress"/> makes each of.</summary>
/// <param name="ModelForClass">The class table, an index in and a model name out.</param>
/// <param name="Items">The item schema; null keeps everything on the body.</param>
/// <param name="GibsOf">A model's break list.</param>
/// <param name="Appearance">What each item hides.</param>
/// <param name="Bodygroups">A model's parts.</param>
/// <param name="Skins">What each worn item's own `GetSkin()` says.</param>
/// <param name="IntervalPerTick">Seconds per tick; 0 without a clock.</param>
/// <param name="GearVision">The vision flags a corpse took its gear's models with; null for <see cref="SceneRagdoll.GearVision"/>.</param>
public readonly record struct CorpseWardrobe(
    Func<int, string?> ModelForClass,
    ItemSchema? Items = null,
    Func<string, IReadOnlyList<PhysicsBreakPiece>>? GibsOf = null,
    IPlayerAppearance? Appearance = null,
    IModelBodygroups? Bodygroups = null,
    ItemSkin? Skins = null,
    float IntervalPerTick = 0f,
    Func<SceneRagdoll, (int Vision, int WeaponVision)>? GearVision = null);

/// <summary>The parts of models by their files, whichever are loaded.</summary>
/// <param name="geometry">A model's frames by its path; null for none.</param>
public sealed class ModelBodygroups(Func<string, PropModels.ModelFrames?> geometry) : IModelBodygroups
{
    /// <inheritdoc/>
    public int FindBodygroup(string modelPath, string group) => Find(geometry(modelPath), group);

    /// <inheritdoc/>
    public int SetBodygroup(string modelPath, int group, int value, int body) => Set(geometry(modelPath), group, value, body);

    /// <summary>`FindBodygroupByName` (`shared/animation.cpp:927`): a search of the model's part names, whatever their case; -1 for none.</summary>
    internal static int Find(PropModels.ModelFrames? model, string group)
    {
        ArgumentNullException.ThrowIfNull(group);

        IReadOnlyList<string> names = model?.BodyPartNames ?? [];
        for (int part = 0; part < names.Count; part++)
        {
            if (string.Equals(names[part], group, StringComparison.OrdinalIgnoreCase))
            {
                return part;
            }
        }

        return -1;
    }

    /// <summary>`SetBodygroup` (`shared/animation.cpp:863`), whose arithmetic is <see cref="StudioModelInfo"/>'s; the body as it was for a part the model has not.</summary>
    internal static int Set(PropModels.ModelFrames? model, int group, int value, int body)
    {
        IReadOnlyList<(int Base, int Count)> parts = model?.BodyParts ?? [];
        if (group < 0 || group >= parts.Count)
        {
            return body;
        }

        (int place, int count) = parts[group];
        return StudioModelInfo.WithBodygroup(body, place, count, value);
    }
}
