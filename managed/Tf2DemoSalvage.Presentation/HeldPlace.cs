using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>`GetAbsOrigin()` of an entity that is not drawn, on its parent's attachment where it hangs from one (B1349).</summary>
/// <remarks>
/// The client's own <see cref="ClientEntity.AbsOrigin"/> has no bones, so there only a brush asks where an attachment is
/// (`ClientEntityList.PlaceOnAttachments`). Pass Time's ball in its carrier's hand is hung so
/// (`SetParent( pCarrier, pCarrier->LookupAttachment( "effect_hand_R" ) )`, tf_passtime_ball.cpp:702), undrawn, with its trail and beams on it.
/// ponytail: what stands off from its attachment is moved without the attachment's turn; the ball stands at 0.
/// </remarks>
internal static class HeldPlace
{
    private const int BoneMerge = 1;

    /// <summary>Where it stands.</summary>
    /// <param name="models">The posed entities.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>Its origin in the world.</returns>
    public static (float X, float Y, float Z) OriginOf(IPosedEntities models, ClientEntity entity)
    {
        if (entity is { ParentAttachment: > 0, MoveParent: { } parent } && (entity.Effects & BoneMerge) == 0 &&
            models.AttachmentPositionOnDemand(parent.Index, entity.ParentAttachment) is { } hand)
        {
            (float x, float y, float z) = entity.LocalOrigin;

            return (hand.X + x, hand.Y + y, hand.Z + z);
        }

        return entity.AbsOrigin;
    }
}
