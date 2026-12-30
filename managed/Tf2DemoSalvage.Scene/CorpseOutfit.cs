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
/// <param name="install">Reads the files.</param>
public sealed class FileBodygroups(IModelFacts install) : IModelBodygroups
{
    /// <inheritdoc/>
    public int FindBodygroup(string modelPath, string group) => install.FactsOf(modelPath)?.FindBodygroup?.Invoke(group) ?? -1;

    /// <inheritdoc/>
    public int SetBodygroup(string modelPath, int group, int value, int body) =>
        install.FactsOf(modelPath)?.SetBodygroup?.Invoke(group, value, body) ?? body;
}
