using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

// Named one by one, not by namespace: Scene.Tests compiles this file too (D214) and already has the namespace as a
// global using, which a second `using` of it would collide with (CS8933).
using FiredAnimationEvent = Tf2DemoSalvage.Scene.FiredAnimationEvent;
using IPosedEntities = Tf2DemoSalvage.Scene.IPosedEntities;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Posed entities a test fills by hand: what is posed, where its attachments are, what a ray meets.</summary>
internal sealed class FakePosedEntities : IPosedEntities
{
    /// <summary>The entities a pass posed.</summary>
    public HashSet<int> Posed { get; } = [];

    /// <summary>Attachments by entity and name.</summary>
    public Dictionary<(int Entity, string Name), ParticleControlPoint> Named { get; } = [];

    /// <summary>Attachments by entity and one-based number.</summary>
    public Dictionary<(int Entity, int Number), ParticleControlPoint> Numbered { get; } = [];

    /// <summary>Hitbox trace fractions by entity.</summary>
    public Dictionary<int, float> Fractions { get; } = [];

    /// <summary>Posed hitboxes by entity.</summary>
    public Dictionary<int, (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)> Hitboxes { get; } = [];

    /// <summary>What a decal is skinned against, by entity.</summary>
    public Dictionary<int, (string Model, IReadOnlyList<float[]> Bones, int Body, IReadOnlyList<(int Base, int Count)>? Parts)> Skinning { get; } = [];

    /// <summary>The mask the last hitbox trace was asked with.</summary>
    public int? LastMask { get; private set; }

    public (float X, float Y, float Z)? AttachmentPosition(int entity, string name) =>
        Named.TryGetValue((entity, name), out ParticleControlPoint point) ? (point.At.X, point.At.Y, point.At.Z) : null;

    public (float X, float Y, float Z)? AttachmentPosition(int entity, int number) =>
        Numbered.TryGetValue((entity, number), out ParticleControlPoint point) ? (point.At.X, point.At.Y, point.At.Z) : null;

    public ParticleControlPoint? AttachmentPoint(int entity, int number) =>
        Numbered.TryGetValue((entity, number), out ParticleControlPoint point) ? point : null;

    public ParticleControlPoint? AttachmentPoint(int entity, string name) =>
        Named.TryGetValue((entity, name), out ParticleControlPoint point) ? point : null;

    /// <summary>Attachment indices by entity and name; one not listed takes its name's index when <see cref="Named"/> has it.</summary>
    public Dictionary<(int Entity, string Name), int> Indices { get; } = [];

    /// <summary>One index per name, the same on every entity, for an attachment only <see cref="Named"/> lists.</summary>
    private readonly Dictionary<string, int> _nameIndices = new(System.StringComparer.Ordinal);

    public int AttachmentIndex(int entity, string name)
    {
        if (Indices.TryGetValue((entity, name), out int index))
        {
            return index;
        }

        if (!Named.ContainsKey((entity, name)))
        {
            return 0;
        }

        if (!_nameIndices.TryGetValue(name, out index))
        {
            index = _nameIndices.Count + 1;
            _nameIndices[name] = index;
        }

        return index;
    }

    /// <summary>Head bones by entity.</summary>
    public Dictionary<int, ParticleControlPoint> Heads { get; } = [];

    /// <summary>How many times <see cref="HeadBone"/> was asked.</summary>
    public int HeadBoneCalls { get; private set; }

    public ParticleControlPoint? HeadBone(int entity)
    {
        HeadBoneCalls++;

        return Heads.TryGetValue(entity, out ParticleControlPoint point) ? point : null;
    }

    /// <summary>Attachment indices by model path and name.</summary>
    public Dictionary<(string Model, string Name), int> ModelIndices { get; } = [];

    public int ModelAttachmentIndex(string model, string name) => ModelIndices.GetValueOrDefault((model, name));

    /// <summary>Abs origins by entity.</summary>
    public Dictionary<int, ParticleControlPoint> Origins { get; } = [];

    public ParticleControlPoint? AbsOrigin(int entity) => Origins.TryGetValue(entity, out ParticleControlPoint point) ? point : null;

    /// <summary>Root bones by entity.</summary>
    public Dictionary<int, ParticleControlPoint> Roots { get; } = [];

    public ParticleControlPoint? RootBone(int entity) => Roots.TryGetValue(entity, out ParticleControlPoint point) ? point : null;

    /// <summary>What <see cref="ViewModelEffectPoint"/> does to a point; unchanged by default.</summary>
    public System.Func<ParticleControlPoint, ParticleControlPoint> ViewModelFormat { get; set; } = static point => point;

    public ParticleControlPoint ViewModelEffectPoint(ParticleControlPoint point) => ViewModelFormat(point);

    public float? TraceHitboxes(int entity, Vector3 start, Vector3 delta, int mask)
    {
        LastMask = mask;

        return Fractions.TryGetValue(entity, out float fraction) ? fraction : null;
    }

    public (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? PosedHitboxes(int entity) =>
        Hitboxes.TryGetValue(entity, out (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt) posed) ? posed : null;

    public bool IsPosed(int entity) => Posed.Contains(entity);

    public (string Model, IReadOnlyList<float[]> Bones, int Body, IReadOnlyList<(int Base, int Count)>? Parts)? SkinningOf(int entity) =>
        Skinning.TryGetValue(entity, out (string, IReadOnlyList<float[]>, int, IReadOnlyList<(int Base, int Count)>?) pose) ? pose : null;

    /// <summary>Packed model vertices by path, for a decal on a model.</summary>
    public Dictionary<string, IReadOnlyList<Tf2DemoSalvage.Scene.WorldVertex>> Vertices { get; } = [];

    public IReadOnlyList<Tf2DemoSalvage.Scene.WorldVertex>? PackedVertices(string modelPath) => Vertices.GetValueOrDefault(modelPath);

    /// <summary>Models' first frames' runs by path, which body parts a decal may take.</summary>
    public Dictionary<string, IReadOnlyList<Tf2DemoSalvage.Scene.WorldBatch>> Batches { get; } = [];

    public IReadOnlyList<Tf2DemoSalvage.Scene.WorldBatch> PackedBatches(string modelPath) => Batches.GetValueOrDefault(modelPath) ?? [];

    public (float Outside, Vector3 FromCentre)? HitboxGap(int entity, int box, Vector3 point) =>
        Posed.Contains(entity) ? (7.5f, new Vector3(1f, 2f, 3f)) : null;

    public (int Sequence, float Cycle)? CycleOf(int entityIndex) => null;

    public float? DuckJumpOffsetOf(int entityIndex) => null;

    /// <summary>The hitbox point nearest a viewer, by entity and attachment number.</summary>
    public Dictionary<(int Entity, int Number), Vector3> Nearest { get; } = [];

    /// <summary>The viewer the last nearest-point question was asked from.</summary>
    public Vector3? LastViewer { get; private set; }

    /// <summary>The animation events the next take hands over.</summary>
    public List<FiredAnimationEvent> Fired { get; } = [];

    public void TakeFiredEvents(ICollection<FiredAnimationEvent> into)
    {
        foreach (FiredAnimationEvent fired in Fired)
        {
            into.Add(fired);
        }

        Fired.Clear();
    }

    public Tf2DemoSalvage.Scene.CollationView? WorldView { get; set; }

    /// <summary>Every prop's render box: its origin padded by this much each way.</summary>
    public float RenderReach { get; set; } = 16f;

    public (Vector3 Min, Vector3 Max) RenderBoundsWorldspace(Tf2DemoSalvage.Core.Scene.SceneProp prop)
    {
        Vector3 at = new(prop.Pose.X, prop.Pose.Y, prop.Pose.Z);
        return (at - new Vector3(RenderReach), at + new Vector3(RenderReach));
    }

    public Vector3? HitboxPointNearest(int entity, int number, Vector3 viewer)
    {
        LastViewer = viewer;

        return Nearest.TryGetValue((entity, number), out Vector3 point) ? point : null;
    }
}
