using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One shot's players as the host stands when it fires.</summary>
/// <param name="Players">Every player in the PVS (<see cref="DemoHost.PlayersInto"/>).</param>
/// <param name="Appearance">What the installed game says they look like.</param>
/// <param name="Seconds">`gpGlobals->curtime`.</param>
public sealed record ShotPoses(IReadOnlyList<ScenePlayer> Players, IPlayerAppearance Appearance, double Seconds)
{
    /// <summary>Everyone and what he carries, as a host's frame has them now.</summary>
    /// <param name="host">The host.</param>
    /// <param name="appearance">What the installed game says they look like.</param>
    /// <returns>The poses.</returns>
    public static ShotPoses Of(DemoHost host, IPlayerAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(host);

        List<ScenePlayer> players = [];
        List<SceneProp> props = [];
        host.PlayersInto(players);
        host.PropsInto(props);
        return new ShotPoses(players, appearance, host.CurTime) { Equipment = props, Entity = index => BulletSolids.Placed(host, index) };
    }

    /// <summary>Any other entity where it stands in the world, drawn or not (<see cref="BulletSolids.Placed(DemoHost, int)"/>).</summary>
    public Func<int, SceneProp?> Entity { get; init; } = static _ => null;

    /// <summary>The props the host draws, whose worn items choose a player's body number; none for a trace, which reads no body.</summary>
    public IReadOnlyList<SceneProp> Equipment { get; init; } = [];
}

/// <summary>A player's model as `CModelRender::AddDecal` is handed it: its mesh, its bones now and its body.</summary>
/// <param name="Vertices">The model's corners, a triangle list.</param>
/// <param name="Bones">Its skinning matrices.</param>
/// <param name="Drawn">Whether a corner belongs to a body part `m_nBody` draws.</param>
public sealed record DecalSkin(IReadOnlyList<WorldVertex> Vertices, IReadOnlyList<float[]> Bones, Func<int, bool> Drawn);

/// <summary>
/// The hitboxes of a map's players as a host has them posed, for the traces a client makes while its events fire (D283
/// group G): `CEngineTrace::ClipRayToHitboxes` reaches `C_BaseAnimating::TestHitboxes`, which runs `SetupBones(
/// BONE_USED_BY_HITBOX )` on demand, whether or not a view will draw him.
/// </summary>
/// <param name="models">The level's models by path (<see cref="MapAssets.Geometry"/>).</param>
/// <remarks>
/// **Holds nothing from one shot to the next**: what a bone setup keeps between frames is the host's
/// (<see cref="PlayerBoneState"/>), so a pose is a function of the host's frame and a seek that resumes a checkpoint judges a
/// bullet as the playthrough did. A player is posed the first time a bullet asks for his hitboxes, most of a shot's being
/// decided on the partition box alone.
///
/// **Behind a lock because one map's is shared**: the walk ahead's host and the drawn one fire on two threads. A shot whose
/// poses the other thread replaced poses again.
/// </remarks>
public sealed class HostBodies(Func<string, PropModels.ModelFrames?> models)
{
    private readonly Lock _gate = new();
    private readonly EntityModelSet _bodies = new();
    private readonly HashSet<int> _asked = [];
    private readonly List<SceneProp> _made = [];
    private ShotPoses? _posed;

    /// <summary>A player's hitboxes against a ray, as <see cref="PlayerBulletTrace.ClipRayToEntity"/> asks for them.</summary>
    /// <param name="shot">The shot asking.</param>
    /// <param name="entity">The player.</param>
    /// <param name="from">The ray's start.</param>
    /// <param name="delta">Its extent.</param>
    /// <returns>The fraction; 1 for a miss; null for one with no model here, whose collision box then stands in.</returns>
    public float? Hitboxes(ShotPoses shot, int entity, Vector3 from, Vector3 delta)
    {
        ArgumentNullException.ThrowIfNull(shot);

        lock (_gate)
        {
            Ask(shot, entity);

            return _bodies.HitboxesOrUntested(entity, from, delta);
        }
    }

    /// <summary>Any solid entity's hitboxes against a ray, with what a trace says of the one struck (B964).</summary>
    /// <param name="shot">The shot asking.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="from">The ray's start.</param>
    /// <param name="delta">Its extent.</param>
    /// <returns>The fraction, 1 for a miss, the side struck and its surface; null for one whose hitboxes cannot be tested.</returns>
    public (float Fraction, Vector3 Normal, string? SurfaceProp)? Strike(ShotPoses shot, int entity, Vector3 from, Vector3 delta)
    {
        ArgumentNullException.ThrowIfNull(shot);

        lock (_gate)
        {
            Ask(shot, entity);

            if (_bodies.HitboxHit(entity, from, delta, BulletStrikes.BulletMask) is { } hit)
            {
                return (hit.Fraction, hit.Normal, hit.Box.SurfaceProp);
            }

            return _bodies.TestsHitboxes(entity) ? (1f, default, null) : null;
        }
    }

    /// <summary>
    /// One of the dead against a ray, as its physics has it now: a ragdoll's hitboxes on its own bones, a piece's on its one place
    /// (`C_BaseAnimating::TestHitboxes`, `c_baseanimating.cpp:5206-5251`), with the body the hitbox struck belongs to, `tr.physicsbone`.
    /// </summary>
    /// <param name="body">It.</param>
    /// <param name="from">The ray's start.</param>
    /// <param name="delta">Its extent.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <returns>The fraction, 1 for a miss, the side struck and its surface, and the body; null for one whose hitboxes cannot be tested.</returns>
    internal (float Fraction, Vector3 Normal, string? SurfaceProp, int Element)? StrikeDead(CorpseBody body, Vector3 from, Vector3 delta, double seconds)
    {
        if (body is not { Prop.ModelPath: { } model, Ragdoll: { } ragdoll } || models(model) is not { } frames)
        {
            return null;
        }

        // The partition finds it by its bounds, a cube this far from its root either way (`CRagdoll::BuildRagdollBounds`, `ragdoll.cpp:80-91`).
        Vector3 root = ragdoll.State()[0].Position;
        Vector3 reach = new(frames.RagdollRadius);
        if ((frames.RagdollRadius > 0f && PlayerBulletTrace.SegmentHitsBox(from, from + delta, root - reach, root + reach) is null) ||
            body.Standing() is not { } prop)
        {
            return (1f, default, null, 0);
        }

        lock (_gate)
        {
            _posed = null;
            _asked.Clear();
            _bodies.BeginTracePoses();
            _bodies.PoseForTrace(prop, models, seconds);

            if (!body.Gib)
            {
                _bodies.PoseByRagdoll(prop.EntityIndex, ragdoll);
            }

            if (_bodies.HitboxHit(prop.EntityIndex, from, delta, BulletStrikes.BulletMask) is { } hit)
            {
                return (hit.Fraction, hit.Normal, hit.Box.SurfaceProp, ElementOf(body.Shape, frames.Skinned?.Bones, hit.Box.Bone));
            }

            return _bodies.TestsHitboxes(prop.EntityIndex) ? (1f, default, null, 0) : null;
        }
    }

    /// <summary>`mstudiobone_t::physicsbone`: a bone's own body, or the nearest above it that has one, as studiomdl numbers it.</summary>
    private static int ElementOf(Animation.Animating.RagdollBody? shape, IReadOnlyList<StudioBone>? bones, int bone)
    {
        for (; shape is not null && bones is not null && bone >= 0 && bone < bones.Count; bone = bones[bone].Parent)
        {
            for (int element = 0; element < shape.Elements.Count; element++)
            {
                if (shape.Elements[element].BoneIndex == bone)
                {
                    return element;
                }
            }
        }

        return 0;
    }

    /// <summary>
    /// A player's model for a decal: `CModelRender::AddDecal` sets up his bones itself, drawn or not, and hands
    /// `CStudioRender::AddDecal` his `m_nBody`.
    /// </summary>
    /// <param name="shot">The frame asking.</param>
    /// <param name="entity">The player.</param>
    /// <returns>His skin, the caller's own; null for one with no skinned model here.</returns>
    public DecalSkin? Skin(ShotPoses shot, int entity)
    {
        ArgumentNullException.ThrowIfNull(shot);

        lock (_gate)
        {
            Ask(shot, entity);

            // A model baked in its one pose: one bone, where it stands, moves every corner of it.
            if (_bodies.BakedOf(entity) is { } still && still.Frames.Geometry.Count > 0)
            {
                string path = still.ModelPath;
                WorldVertex[] rigid = CornersOf(path, still.Frames, rigid: true);
                IReadOnlyList<PropVertex> own = still.Frames.Geometry[0];

                return new DecalSkin(
                    rigid, [[.. still.Placement]],
                    at => EntityModelSet.Shows(still.Frames.BodyParts, own[at].BodyPart, own[at].BodyModel, still.Body));
            }

            if (_bodies.SkinningOf(entity) is not { } skin || models(skin.Model) is not { Geometry.Count: > 0 } frames)
            {
                return null;
            }

            IReadOnlyList<PropVertex> corners = frames.Geometry[0];
            WorldVertex[] vertices = CornersOf(skin.Model, frames, rigid: false);

            float[][] bones = new float[skin.Bones.Count][];

            for (int bone = 0; bone < bones.Length; bone++)
            {
                bones[bone] = [.. skin.Bones[bone]];
            }

            return new DecalSkin(
                vertices, bones, at => EntityModelSet.Shows(skin.Parts, corners[at].BodyPart, corners[at].BodyModel, skin.Body));
        }
    }

    /// <summary>A model's corners as a decal copies them, read once a model.</summary>
    /// <param name="path">The model.</param>
    /// <param name="frames">It.</param>
    /// <param name="rigid">Whether it is baked, its corners naming no bone: each is then the first bone's whole.</param>
    private WorldVertex[] CornersOf(string path, PropModels.ModelFrames frames, bool rigid)
    {
        if (_corners.TryGetValue(path, out WorldVertex[]? vertices))
        {
            return vertices;
        }

        IReadOnlyList<PropVertex> corners = frames.Geometry[0];
        IReadOnlyList<PropVertex> onward = frames.NextOf(0);
        vertices = new WorldVertex[corners.Count];

        for (int at = 0; at < vertices.Length; at++)
        {
            WorldVertex packed = EntityModelSet.Packed(corners[at], at < onward.Count ? onward[at] : corners[at]);
            vertices[at] = rigid ? packed with { BoneA = 0, BoneB = 0, BoneC = 0, WeightA = 1f, WeightB = 0f, WeightC = 0f } : packed;
        }

        return _corners[path] = vertices;
    }

    /// <summary>
    /// An attachment of an entity that is no player, for a brush hung from it (<see cref="ClientEntityList.AttachmentToWorld"/>, B942).
    /// </summary>
    /// <param name="host">The host, at the frame asking.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="number">The attachment's number, from 1.</param>
    /// <returns>Its place in the world, 3×4 row-major; null for an entity with no model here, or whose model has none of that number.</returns>
    public float[]? AttachmentToWorld(DemoHost host, int entity, int number)
    {
        ArgumentNullException.ThrowIfNull(host);

        lock (_gate)
        {
            // Its own pose, not a shot's: the shot after it poses again.
            _posed = null;
            _asked.Clear();
            _bodies.BeginTracePoses();

            return BulletSolids.Placed(host, entity) is { } prop && _bodies.PoseForTrace([prop], models, host.CurTime)
                ? _bodies.AttachmentToWorld(entity, number)
                : null;
        }
    }

    /// <summary>An attachment of a player as his animation event finds it: `LookupAttachment`, then `GetAttachment`.</summary>
    /// <param name="shot">The frame asking.</param>
    /// <param name="entity">The player.</param>
    /// <param name="name">The attachment.</param>
    /// <returns>The point; null for one with no model here, or whose model has none of that name.</returns>
    public ParticleControlPoint? PlayerPoint(ShotPoses shot, int entity, string name)
    {
        ArgumentNullException.ThrowIfNull(shot);

        lock (_gate)
        {
            Ask(shot, entity);

            return _bodies.AttachmentPoint(entity, name);
        }
    }

    /// <summary>
    /// An attachment of a player no view draws, `C_BaseAnimating::GetAttachment`, which sets up his bones whoever draws him: one just killed keeps what
    /// follows his head, his `crit_text`, while his corpse lies elsewhere (B1374).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="appearance">What the installed game says he looks like.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <param name="number">The attachment's number, from 1.</param>
    /// <returns>The point; null for one with no model here, or whose model has none of that number.</returns>
    public ParticleControlPoint? UndrawnPlayerPoint(ScenePlayer player, IPlayerAppearance appearance, double seconds, int number)
    {
        ShotPoses alone = new([player with { Drawn = true }], appearance, seconds);

        lock (_gate)
        {
            Ask(alone, player.EntityIndex);

            return _bodies.AttachmentPoint(player.EntityIndex, number);
        }
    }

    /// <summary>
    /// An attachment of the weapon a player holds, merged onto him: `GetActiveWeapon()->GetAttachment( name )` as an effect asks it
    /// (`tf_projectile_base.cpp:304-330`, B1032).
    /// </summary>
    /// <param name="shot">The frame asking.</param>
    /// <param name="player">The player.</param>
    /// <param name="weapon">The weapon.</param>
    /// <param name="name">The attachment.</param>
    /// <returns>
    /// The point; null for a weapon with no model here, or whose model has none of that name, or whose holder has none: alone it would stand
    /// at the map's origin.
    /// </returns>
    public ParticleControlPoint? WeaponPoint(ShotPoses shot, int player, int weapon, string name)
    {
        ArgumentNullException.ThrowIfNull(shot);

        lock (_gate)
        {
            Ask(shot, player);

            if (_asked.Add(weapon))
            {
                foreach (SceneProp held in shot.Equipment)
                {
                    if (held.EntityIndex == weapon)
                    {
                        // A follower is placed by the pass that has whom it follows in it, so he comes first in this one.
                        _made.Clear();
                        if (Dress(shot, player) && _made.Count > shot.Equipment.Count)
                        {
                            _made.RemoveRange(0, shot.Equipment.Count);
                            _made.Add(held);
                            _bodies.PoseForTrace(_made, models, shot.Seconds);
                        }

                        break;
                    }
                }
            }

            return _bodies.AttachmentPoint(weapon, name);
        }
    }

    /// <summary>
    /// An attachment of a viewmodel as its event finds it (B963): by name on the weapon attached to the hands when there is
    /// one, else on the viewmodel itself (`CBaseViewModel::GetAttachment`, `baseviewmodel_shared.cpp:638-677`), else by number.
    /// </summary>
    /// <param name="props">The viewmodel's props (<see cref="ViewmodelScene.Build"/>).</param>
    /// <param name="view">The view they are seen in.</param>
    /// <param name="name">The attachment.</param>
    /// <param name="number">The one to take when the model has none of that name; 0 for none.</param>
    /// <param name="seconds">`gpGlobals->curtime`.</param>
    /// <returns>The point; null when it cannot be placed.</returns>
    public ParticleControlPoint? HandsPoint(
        IReadOnlyList<SceneProp> props, ViewmodelProjection view, string name, int number, double seconds)
    {
        ArgumentNullException.ThrowIfNull(props);

        lock (_gate)
        {
            _posed = null;
            _asked.Clear();
            _bodies.BeginTracePoses();
            _bodies.ViewmodelProjection = view;

            try
            {
                if (props.Count == 0 || !_bodies.PoseForTrace(props, models, seconds))
                {
                    return null;
                }

                int entity = props[^1].EntityIndex;
                return _bodies.AttachmentPoint(entity, name) ?? _bodies.AttachmentPoint(entity, number);
            }
            finally
            {
                _bodies.ViewmodelProjection = null;
            }
        }
    }

    /// <summary>Each struck model's corners as a decal copies them, once a model: a rebuild per decal was large-object garbage (finding 80).</summary>
    private readonly Dictionary<string, WorldVertex[]> _corners = new(StringComparer.OrdinalIgnoreCase);

    private void Ask(ShotPoses shot, int entity)
    {
        if (!ReferenceEquals(_posed, shot))
        {
            _posed = shot;
            _asked.Clear();
            _bodies.BeginTracePoses();
        }

        if (_asked.Add(entity))
        {
            Pose(shot, entity);
        }
    }

    private void Pose(ShotPoses shot, int entity)
    {
        _made.Clear();

        if (Dress(shot, entity))
        {
            for (int at = shot.Equipment.Count; at < _made.Count; at++)
            {
                _bodies.PoseForTrace(_made[at], models, shot.Seconds);
            }

            return;
        }

        if (shot.Entity(entity) is { } prop)
        {
            _bodies.PoseForTrace(prop, models, shot.Seconds);
        }
    }

    /// <summary>Fills <see cref="_made"/>, empty, with a frame's props and then a player's own; false for one who is no player there.</summary>
    private bool Dress(ShotPoses shot, int entity)
    {
        foreach (ScenePlayer player in shot.Players)
        {
            if (player.EntityIndex != entity)
            {
                continue;
            }

            // His model first: his body number is counted off its parts.
            if (PlayerProps.ModelFor(player, shot.Appearance) is { } model)
            {
                _bodies.HoldForTrace(model, models);
            }

            _made.AddRange(shot.Equipment);
            PlayerProps.Add([player], _made, shot.Appearance, _bodies, curTime: (float)shot.Seconds);
            return true;
        }

        return false;
    }
}
