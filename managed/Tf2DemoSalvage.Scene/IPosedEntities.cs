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

    /// <summary>What a decal is skinned against: an entity's model, its bones as posed, and the body its model pass drew.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>The pose, or null when it is not posed here.</returns>
    public (string Model, IReadOnlyList<float[]> Bones, int Body, IReadOnlyList<(int Base, int Count)>? Parts)? SkinningOf(int entity);

    /// <summary>A model's own vertices as packed, which its batches index — what a decal on it projects onto (B415).</summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The vertices, or null for a model not packed.</returns>
    public IReadOnlyList<WorldVertex>? PackedVertices(string modelPath);

    /// <summary>
    /// A model's first frame's runs, indexing <see cref="PackedVertices"/> — which body parts a decal may take; the model set's
    /// own, so a decal placed where nothing draws (the checkpoint pass) takes what a drawn frame's would.
    /// </summary>
    /// <param name="modelPath">The model.</param>
    /// <returns>The runs, or empty for a model not packed.</returns>
    public IReadOnlyList<WorldBatch> PackedBatches(string modelPath);

    /// <summary>How far a point is from one of an entity's hitboxes, for a log that says why a ray missed.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="box">The hitbox's index.</param>
    /// <param name="point">The point, in the world.</param>
    /// <returns>The distance outside the box and the point in its bone's frame, or null when it is not posed here.</returns>
    public (float Outside, Vector3 FromCentre)? HitboxGap(int entity, int box, Vector3 point);

    /// <summary>The sequence and cycle an entity was posed at, for the same log.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <returns>The cycle, or null.</returns>
    public (int Sequence, float Cycle)? CycleOf(int entityIndex);

    /// <summary>The duck-jump offset an entity's pose was built with, for the same log.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <returns>The offset, or null.</returns>
    public float? DuckJumpOffsetOf(int entityIndex);

    /// <summary>The point of an entity's posed hitboxes nearest a viewer — a beam end on <c>FBEAM_USE_HITBOXES</c>.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The beam's attachment number, which picks the hitbox.</param>
    /// <param name="viewer">The view origin.</param>
    /// <returns>The point, or null when the entity is not posed.</returns>
    public Vector3? HitboxPointNearest(int entity, int number, Vector3 viewer);

    /// <summary>The views the last world pass collated by — what a beam is culled by as the entities were; null before one.</summary>
    public CollationView? WorldView { get; }

    /// <summary>A prop's world render box — <c>GetRenderBoundsWorldspace</c> — read from its model and placement, no bones.</summary>
    /// <param name="prop">The prop.</param>
    /// <returns>The lower and upper corners; a point at its origin when its model carries no bounds.</returns>
    public (Vector3 Min, Vector3 Max) RenderBoundsWorldspace(SceneProp prop);

    /// <summary>Takes the animation events the last pose crossed: each is handed over once.</summary>
    /// <param name="into">Where they go.</param>
    public void TakeFiredEvents(ICollection<FiredAnimationEvent> into);
}
