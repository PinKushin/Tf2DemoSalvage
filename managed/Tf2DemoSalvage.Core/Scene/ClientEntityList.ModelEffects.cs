using System;
using System.Globalization;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The effects a model's own key values start on the entity that has it (B1026).</summary>
public sealed partial class ClientEntityList
{
    /// <summary>The one a Halloween spell on the gun's owner changes, and what to (`c_baseanimating.cpp:1326-1349`).</summary>
    private const string SentryRocket = "sentry_rocket", HalloweenRocketTrail = "halloween_rockettrail";

    /// <summary>`InitModelEffects` (`c_baseanimating.cpp:1257-1264`), whose ropes no shipped TF2 model of a demo's lists.</summary>
    private void InitModelEffects(ClientEntity entity)
    {
        entity.ModelEffects = new ModelEffectsState(Initialized: true, Delayed: true, Attached: false);
        Particles.StopEmission(entity.Index, FrameTick);
    }

    /// <summary>
    /// `C_BaseAnimating::UpdateVisibility` after its base (`:3161-3182`), which asks `ShouldDraw` and not whether it is dormant: shown, an
    /// entity whose effects hiding it stopped has them again.
    /// </summary>
    private void UpdateModelEffects(ClientEntity entity)
    {
        if (!entity.IsAnimating)
        {
            return;
        }

        if (entity.ShouldDraw)
        {
            if (!entity.ModelEffects.Initialized)
            {
                InitModelEffects(entity);
            }
        }
        else if (entity.ModelEffects.Attached)
        {
            Particles.StopEmission(entity.Index, FrameTick);
            entity.ModelEffects = entity.ModelEffects with { Initialized = false, Attached = false };
        }
    }

    /// <summary>`DelayedInitModelEffects` (`:1269-1360`), as `Simulate` begins (`:5157-5160`).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="received">A player as his fields now stand, whom the Halloween spell is asked of.</param>
    private void StartModelEffects(ClientEntity entity, Func<ClientEntity, ScenePlayer?>? received)
    {
        if (!entity.ModelEffects.Delayed || !entity.ShouldDraw)
        {
            return;
        }

        entity.ModelEffects = entity.ModelEffects with { Delayed = false };
        CreateModelEffects(entity, received);
    }

    /// <summary>
    /// The same for a client entity no packet makes, a `C_PhysPropClientside`: a piece of one of the dead or of a prop, which bleeds, sparks or
    /// smokes as it flies.
    /// </summary>
    /// <param name="index">The index it is drawn under.</param>
    /// <param name="model">Its model.</param>
    /// <param name="made">When and where it was made.</param>
    /// <param name="angles">How it was turned.</param>
    /// <returns>It, holding what follows it; null for a model that lists nothing. To be given back to <see cref="EndPiece"/> as it goes.</returns>
    public ClientEntity? StartPiece(
        int index, string model, (float CurTime, float X, float Y, float Z) made, (float Pitch, float Yaw, float Roll) angles)
    {
        if (modelFacts?.Invoke(model) is not { Effects.Count: > 0 } facts)
        {
            return null;
        }

        ClientEntity piece = new(index, animating: true) { Model = facts, Created = made };

        // Where an effect that does not follow it stays.
        (piece.Origin[0], piece.Origin[1], piece.Origin[2]) = (made.X, made.Y, made.Z);
        (piece.Angles[0], piece.Angles[1], piece.Angles[2]) = angles;
        CreateModelEffects(piece, received: null);
        return piece;
    }

    /// <summary>`~CParticleProperty`: what a piece's effects have made lives on.</summary>
    /// <param name="piece">The piece.</param>
    public void EndPiece(ClientEntity piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        Particles.StopEmission(piece.Index, FrameTick);
    }

    /// <summary>The `Particles` block, started in its order (`:1296-1356`).</summary>
    private void CreateModelEffects(ClientEntity entity, Func<ClientEntity, ScenePlayer?>? received)
    {
        foreach (ModelEffect effect in entity.Model?.Effects ?? [])
        {
            int attach = AttachTypeOf(effect.AttachType);

            // Either failure is a `return`.
            if (attach < 0 || !FindAttachment(entity, effect.Attachment, out int attachment))
            {
                return;
            }

            string system = string.Equals(effect.System, SentryRocket, StringComparison.Ordinal) && OwnersSpell(entity, received, out _)
                ? HalloweenRocketTrail
                : effect.System;

            CreateOn(entity, system, attach, attachment);
            entity.ModelEffects = entity.ModelEffects with { Attached = true };
        }
    }

    /// <summary>
    /// An attachment as a model's key values and an animation event name one (`:1318-1331`, `:3903-3916`): `atoi`, and where that is 0 and the text
    /// does not begin with a 0, `LookupAttachment`, which finds none or fails.
    /// </summary>
    /// <remarks>`atoi` reads the digits a name begins with, so `1abc` is attachment 1.</remarks>
    private static bool FindAttachment(ClientEntity entity, string named, out int attachment)
    {
        ReadOnlySpan<char> text = named.AsSpan().TrimStart();
        int digits = text is ['-' or '+', ..] ? 1 : 0;
        while (digits < text.Length && char.IsAsciiDigit(text[digits]))
        {
            digits++;
        }

        _ = int.TryParse(text[..digits], CultureInfo.InvariantCulture, out attachment);
        if (attachment != 0 || named.StartsWith('0'))
        {
            return true;
        }

        attachment = entity.Model?.LookupAttachment?.Invoke(named) ?? 0;
        return attachment > 0;
    }

    /// <summary>
    /// `ParticleProp()->Create( system, attach, attachment )` on an entity, or what comes of one whose control point has no attachment to be
    /// at: `UpdateControlPoint` stops every effect of the name (`particle_property.cpp:608-617`).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="system">The system.</param>
    /// <param name="attach">`ParticleAttachment_t`, by its place among `GetAttachTypeFromString`'s names.</param>
    /// <param name="attachment">The attachment, one-based; null for none named.</param>
    /// <param name="keeps">Whether where it is is kept, for the particles that outlive the entity and for a seek (`DrawnPlayerHistory`).</param>
    /// <param name="viewModel">What a view model's needs, else null.</param>
    /// <returns>Its place in <see cref="EffectDispatchFeed.Created"/>; null for none.</returns>
    internal int? CreateOn(
        ClientEntity entity, string system, int attach, int? attachment, bool keeps = true, ViewModelEffect? viewModel = null)
    {
        // A view model's is its weapon's, asked where the effect is placed.
        if (attach is AttachPoint or AttachPointFollow &&
            (viewModel is { } held ? held.Attachment is null : !(attachment >= 1 && attachment <= entity.Model?.AttachmentCount)))
        {
            // One that stays is not updated after it is made, unless its entity is parented (`:544-547`).
            Particles.Orphan(entity.Index, system, FrameTick, updates: attach == AttachPointFollow || entity.MoveParent is not null);
            return null;
        }

        // "unless we're parented to something, in which case we should always update" (`:544-547`).
        if (attach is AttachAbsOrigin or AttachPoint && entity.MoveParent is not null)
        {
            attach++;
        }

        // Not a player's: what he wears and what is on him has its own rule for his own eyes, and its own history.
        keeps = keeps && !entity.IsPlayer && attach is AttachAbsOriginFollow or AttachPointFollow;
        if (keeps)
        {
            entity.EffectPoints ??= [];
            if (attach == AttachPointFollow && !entity.EffectPoints.Contains(attachment!.Value))
            {
                entity.EffectPoints = [.. entity.EffectPoints, attachment.Value];
            }
        }

        // `iAttachment = -1` until one is named (`c_baseanimating.cpp:3895`).
        return Particles.Create(
            entity.Index, system, attach, attachment ?? -1, FrameTick, viewModel,
            at: attach == AttachAbsOrigin ? (entity.LocalOrigin, entity.LocalAngles) : default,
            bearer: entity.IsPlayer ? null : BodyOwnerOf(entity)?.Index,
            projectile: keeps ? entity.Created : null);
    }

    /// <summary>
    /// Whether a rocket's owner, or the builder of the sentry that is, has `halloween_pumpkin_explosions` while Halloween runs
    /// (`c_baseanimating.cpp:1329-1349`, `c_tf_projectile_rocket.cpp:75-95`).
    /// </summary>
    /// <param name="rocket">The rocket.</param>
    /// <param name="received">A player as his fields now stand.</param>
    /// <param name="built">`GetOwnerEntity()->IsBaseObject()`.</param>
    /// <returns>Whether he has.</returns>
    internal bool OwnersSpell(ClientEntity rocket, Func<ClientEntity, ScenePlayer?>? received, out bool built)
    {
        int? owner = rocket.Shot.Owner;
        built = Get(owner ?? ClientEntity.NoParent) is { ClassName: SceneBuilding.SentrygunClass };
        return HalloweenOrFullMoon() &&
            PlayerHook(built ? Get(owner!.Value)!.Builder : owner, "halloween_pumpkin_explosions", received) > 0;
    }

    /// <summary>`CALL_ATTRIB_HOOK_INT_ON_OTHER` on a player, from 0.</summary>
    internal int PlayerHook(int? player, string attributeClass, Func<ClientEntity, ScenePlayer?>? received) =>
        PlayerAt(player) is { } him && received?.Invoke(him) is { } standing
            ? (int)MathF.Round(PlayerAttribute?.Invoke(standing, attributeClass) ?? 0f, MidpointRounding.ToEven)
            : 0;
}

/// <summary>What `C_BaseAnimating` keeps of its model's own effects (`c_baseanimating.h:624-626`, B1026).</summary>
/// <param name="Initialized">`m_bInitModelEffects`.</param>
/// <param name="Delayed">`m_bDelayInitModelEffects`.</param>
/// <param name="Attached">`m_bHasAttachedParticles`.</param>
public readonly record struct ModelEffectsState(bool Initialized, bool Delayed, bool Attached);
