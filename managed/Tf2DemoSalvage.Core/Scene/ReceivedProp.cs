using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What the wire alone says about a drawn prop, kept with its entity while the entity's state is unchanged: several frames
/// are drawn between two packets, and most entities change in none of them.
/// </summary>
/// <param name="State">The state it was read off.</param>
/// <param name="Version">That state's <see cref="EntityState.Version"/>.</param>
/// <param name="Clocks">The holder's chamber clock and sprite ramps it was built with.</param>
/// <param name="ParentHandle">`moveparent` as sent, resolved again each frame.</param>
/// <param name="HasOrigin">Whether an origin was ever sent.</param>
/// <param name="Associated">`m_hWeaponAssociatedWith` as sent, resolved again each frame.</param>
/// <param name="Facts">The identity, without what the holder keeps and what a handle resolves to.</param>
/// <param name="Pose">The pose as received.</param>
/// <param name="Beam">The pose's beam.</param>
/// <param name="LitAt">`m_hLightingOrigin` as sent, resolved again each frame; null for none.</param>
internal sealed record ReceivedProp(
    EntityState State,
    long Version,
    (double Chamber, SpriteRamp? Scale, SpriteRamp? Brightness) Clocks,
    int? ParentHandle,
    bool HasOrigin,
    (int Entity, int Serial)? Associated,
    ScenePropFacts Facts,
    ScenePose Pose,
    SceneBeam? Beam,
    int? LitAt)
{
    /// <summary>An entity's, handed back as last read while nothing it was read from has moved.</summary>
    /// <param name="entity">The entity, which keeps it.</param>
    /// <param name="state">Its state.</param>
    /// <param name="feed">The classes' own answers.</param>
    /// <param name="precache">The model precache, which names a beam's halo.</param>
    /// <param name="protocol">The network protocol.</param>
    /// <returns>What the wire says.</returns>
    internal static ReceivedProp Of(ClientEntity entity, EntityState state, PropFeed feed, ModelPrecache precache, int protocol)
    {
        // A beam's halo is named by the precache, which a string table update moves without touching the entity.
        if (entity.Received is { } held && ReferenceEquals(held.State, state) && held.Version == state.Version &&
            (held.Beam is null ||
             string.Equals(held.Beam.HaloPath, precache.Path(ModelPrecache.Unpack(held.Beam.HaloIndex, protocol)), StringComparison.Ordinal)) &&
            held.Clocks.Equals((entity.ChamberStartedSeconds, entity.SpriteScaleRamp, entity.SpriteBrightnessRamp)))
        {
            return held;
        }

        int classId = state.ClassId;
        EconAttributeWire? econ = ItemFields.EconWire(state);
        ScenePose pose = ReceivedPose.Of(
            state, precache, protocol, feed.CombatWeapons.Contains(classId), entity.ChamberStartedSeconds,
            entity.SpriteScaleRamp, entity.SpriteBrightnessRamp);
        ReceivedProp now = new(
            state,
            state.Version,
            (entity.ChamberStartedSeconds, entity.SpriteScaleRamp, entity.SpriteBrightnessRamp),
            state.AttachmentHandle(),
            state.Origin() is not null,
            state.WeaponAssociatedWith(),
            new ScenePropFacts(
                string.Empty,
                state.ItemDefinitionIndex(),
                state.ClassName ?? string.Empty,
                state.OfDisguise(),
                ClientReads.TeamOf(state),
                AttachedTo: null,
                state.IsBoneMerged || feed.MergesItself.Contains(classId),
                state.Owner(),
                state.ParentAttachment(),
                econ is { Local.Count: > 0 } or { NetworkedForDemos.Count: > 0 } ? ItemFields.Kept(entity.Received?.Facts.Econ, econ) : null,
                ItemTeam: state.Integer(ItemFields.ItemTeamProperty),
                RepurposedForTaunt: state.RepurposedForTaunt(),
                BoneMergeFastCull: state.IsBoneMergeFastCull || feed.MergesItself.Contains(classId),
                ExtraWearable: state.ExtraWearable(),
                ExtraWearableViewModel: state.ExtraWearableViewModel(),
                MoveType: state.MoveType ?? 0),
            pose,
            pose.Beam,
            state.LightingOriginHandle() is { } lit && EntityState.Slot(lit) is not null ? lit : null);
        entity.Received = now;
        return now;
    }
}
