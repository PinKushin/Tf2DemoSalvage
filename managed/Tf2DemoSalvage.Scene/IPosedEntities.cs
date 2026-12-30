using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// What an effect asks of the entities the last pass posed: where an attachment is, whether a ray meets a hitbox, and
/// whether the entity was posed at all (D214).
/// </summary>
/// <remarks>
/// **Narrow on purpose.** <see cref="EntityModelSet"/> answers a hundred questions; the particle effects, the bullet
/// traces, the decals, the impact effects and the beams and ropes that left the view and the client's own sounds ask
/// these, and a test can answer them without loading a model.
/// </remarks>
public interface IPosedEntities
{
    /// <summary>Where a named attachment of an entity's model is in the world, or null.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The position, or null when the entity is not posed or its model has no such attachment.</returns>
    public (float X, float Y, float Z)? AttachmentPosition(int entity, string name);

    /// <summary>Where an attachment of an entity's model is in the world, by the one-based number a dispatch carries.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment's number; 0 is none.</param>
    /// <returns>The position, or null when the entity is not posed or its model has no such attachment.</returns>
    public (float X, float Y, float Z)? AttachmentPosition(int entity, int number);

    /// <summary>
    /// The same, and of an entity no pass posed too, whose bones are set up as it is asked: `GetAttachment` does not ask whether it is
    /// drawn, nor whether it is dormant (`c_baseanimating.cpp:2088-2134`; B1259).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment's number; 0 is none.</param>
    /// <returns>The position, or null when the client does not hold the entity or its model has no such attachment.</returns>
    public (float X, float Y, float Z)? AttachmentPositionOnDemand(int entity, int number);

    /// <summary>An attachment by its one-based number, as a control point with the attachment's own axes.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment's number.</param>
    /// <returns>The point, or null.</returns>
    public ParticleControlPoint? AttachmentPoint(int entity, int number);

    /// <summary>An attachment by name, as a control point with the attachment's own axes.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The point, or null.</returns>
    public ParticleControlPoint? AttachmentPoint(int entity, string name);

    /// <summary><c>LookupAttachment( name )</c> on an entity's model this frame: one-based, 0 for none; no bones (B69 g).</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The index, or 0.</returns>
    public int AttachmentIndex(int entity, string name);

    /// <summary>
    /// <c>LookupAttachment( name )</c> on a model by its path: one-based, 0 for none — an entity the frame has not placed yet,
    /// such as an item's hands model made this frame (B69 review D).
    /// </summary>
    /// <param name="model">The model's path.</param>
    /// <param name="name">The attachment's name.</param>
    /// <returns>The index, or 0.</returns>
    public int ModelAttachmentIndex(string model, string name);

    /// <summary>An entity's abs origin and abs angles' axes, as a control point — <c>PATTACH_ABSORIGIN_FOLLOW</c> (B69 g).</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The point, or null when the frame holds no such entity.</returns>
    public ParticleControlPoint? AbsOrigin(int entity);

    /// <summary>
    /// An entity's head bone as a control point — the <c>particle_effect_use_head_origin</c> branch of
    /// <c>UpdateControlPoint</c> (particle_property.cpp:558-593, B69 review K): <c>bip_head</c>, else <c>prp_helmet</c>, else
    /// <c>prp_hat</c>, else bone 0, read as last set up (<c>GetBone</c>).
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>
    /// The point — the bone as last set up however old, the identity at the world origin when never set up (B69 review 2) —
    /// or null when the frame does not hold the entity.
    /// </returns>
    public ParticleControlPoint? HeadBone(int entity);

    /// <summary>
    /// Sets an entity's bones up if nothing has since it was made, for an effect a seek met running (B1014): playing to the
    /// moment, a view or a shadow had set them up before now.
    /// </summary>
    /// <param name="entity">The entity.</param>
    public void SetUpUnposed(int entity);

    /// <summary>An entity's <c>GetRootBone</c> as a control point — <c>PATTACH_ROOTBONE_FOLLOW</c> (B69).</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The point, or null when the entity is not posed here or a merge matched no bone.</returns>
    public ParticleControlPoint? RootBone(int entity);

    /// <summary>
    /// A point-attached control point of a view-model effect, taken back into the view model's projection —
    /// <c>FormatViewModelAttachment( vecOrigin, true )</c> (particle_property.cpp:625-628, c_baseviewmodel.cpp:49-93; B69).
    /// </summary>
    /// <param name="point">The attachment as <see cref="AttachmentPoint(int, string)"/> placed it in the world.</param>
    /// <returns>The point with only its position moved; unchanged when no view model is drawn.</returns>
    public ParticleControlPoint ViewModelEffectPoint(ParticleControlPoint point);

    /// <summary>How far along a ray an entity's posed hitboxes let it get.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="start">The ray's start.</param>
    /// <param name="delta">The ray's extent.</param>
    /// <param name="mask">The trace's contents mask.</param>
    /// <returns>The fraction, or null when it is not hit, not posed here, or has no hitboxes.</returns>
    public float? TraceHitboxes(int entity, Vector3 start, Vector3 delta, int mask);

    /// <summary>An entity's hitboxes as the last pass posed them, and the origin it had then.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The boxes and that origin, or null when it is not posed here or has none.</returns>
    public (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? PosedHitboxes(int entity);

    /// <summary>Whether a pass has posed this entity.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>True when it has.</returns>
    public bool IsPosed(int entity);

    /// <summary>The point of an entity's posed hitboxes nearest a viewer — a beam end on <c>FBEAM_USE_HITBOXES</c>.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The beam's attachment number, which picks the hitbox.</param>
    /// <param name="viewer">The view origin.</param>
    /// <returns>The point, or null when the client does not hold the entity or it has no such box; one no pass posed is set up as it is asked (B1259).</returns>
    public Vector3? HitboxPointNearest(int entity, int number, Vector3 viewer);

    /// <summary>The views the last world pass collated by — what a beam is culled by as the entities were; null before one.</summary>
    public CollationView? WorldView { get; }

    /// <summary>
    /// Where a prop stands in the world, through its move parents, drawn or not — <c>GetAbsOrigin()</c> and
    /// <c>GetAbsAngles()</c> (`CalcAbsolutePosition`, `c_baseentity.cpp:4350-4427`; B1254).
    /// </summary>
    /// <param name="prop">The prop.</param>
    /// <returns>Its pose there; null when the frame does not hold an entity it hangs from.</returns>
    public ScenePose? PlaceOf(SceneProp prop);

    /// <summary>A prop's world render box — <c>GetRenderBoundsWorldspace</c> — read from its model and placement, no bones.</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>The lower and upper corners; a point at its origin when its model carries no bounds.</returns>
    public (Vector3 Min, Vector3 Max) RenderBoundsWorldspace(SceneProp prop);
}
