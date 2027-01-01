using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Where an entity stands and, for an animating one, how it is posed: what a frame can change with no packet read.</summary>
internal readonly record struct PlacedAt(
    float X, float Y, float Z, float Pitch, float Yaw, float Roll, (int Sequence, float Cycle, float Rate, float? Barrel)? Animating,
    IReadOnlyList<(string Group, int Value)> BodyEdits, RootBone? Root = null);

/// <summary>An entity's last prop with all it was made from, kept to hand it back while none of that has moved.</summary>
/// <param name="Received">What the wire said.</param>
/// <param name="Facts">Its identity.</param>
/// <param name="At">Where it stood.</param>
/// <param name="RecorderTeam">The recorder's team.</param>
/// <param name="Prop">The prop.</param>
internal sealed record DrawnProp(ReceivedProp Received, ScenePropFacts Facts, PlacedAt At, int? RecorderTeam, SceneProp Prop)
{
    private readonly IReadOnlyList<float> _parameters = Prop.Pose.PoseParameters;
    private readonly IReadOnlyList<float> _controllers = Prop.Pose.BoneControllers;

    /// <summary>The entity table's <see cref="EntityStateTable.Edits"/> when <see cref="Facts"/>' handles were last resolved.</summary>
    internal long Edits { get; set; }

    /// <summary>
    /// Whether the prop is still what the entity makes, asked before its facts are built: with the table unedited every handle
    /// resolves as it did, so only what the client itself keeps is compared. Never for one lit at another entity, which may have moved (B272).
    /// </summary>
    internal bool Stands(ClientEntity entity, ReceivedProp received, long edits, in PlacedAt at, int? recorderTeam) =>
        Edits == edits && received.LitAt is null && HoldsStill(entity, received, at, recorderTeam) &&
        ReferenceEquals(Facts.ModelPath, entity.WorldViewModelPath) && ReferenceEquals(Facts.Vision, entity.Vision) &&
        Facts.EffectsReceived == entity.EffectsReceived && Facts.Collision == entity.Collision && Facts.Follows == entity.IsFollowingEntity &&
        (received.Facts.ItemDefinitionIndex is null || Facts.Received == entity.ItemReceived);

    /// <summary>Whether the prop is still what these make.</summary>
    internal bool Holds(ClientEntity entity, ReceivedProp received, in ScenePropFacts facts, in PlacedAt at, int? recorderTeam) =>
        HoldsStill(entity, received, at, recorderTeam) && Facts == facts;

    private bool HoldsStill(ClientEntity entity, ReceivedProp received, in PlacedAt at, int? recorderTeam) =>
        ReferenceEquals(Received, received) && At == at && RecorderTeam == recorderTeam &&
        (at.Animating is null || (Same(_parameters, entity.PoseParameters) && Same(_controllers, entity.EncodedControllers)));

    private static bool Same(IReadOnlyList<float> held, float[] now)
    {
        for (int at = 0; at < held.Count; at++)
        {
            if (BitConverter.SingleToInt32Bits(held[at]) != BitConverter.SingleToInt32Bits(now[at]))
            {
                return false;
            }
        }

        return true;
    }
}
