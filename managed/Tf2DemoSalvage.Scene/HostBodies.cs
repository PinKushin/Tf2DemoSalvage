using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One shot's players as the host stands when it fires.</summary>
/// <param name="Players">Every player in the PVS (<see cref="DemoHost.PlayersInto"/>).</param>
/// <param name="Appearance">What the installed game says they look like.</param>
/// <param name="Seconds">`gpGlobals->curtime`.</param>
public sealed record ShotPoses(IReadOnlyList<ScenePlayer> Players, IPlayerAppearance Appearance, double Seconds);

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

            return _bodies.HitboxesOrUntested(entity, from, delta);
        }
    }

    private void Pose(ShotPoses shot, int entity)
    {
        foreach (ScenePlayer player in shot.Players)
        {
            if (player.EntityIndex != entity)
            {
                continue;
            }

            _made.Clear();
            PlayerProps.Add([player], _made, shot.Appearance, NoBodygroups.Instance, curTime: (float)shot.Seconds);
            foreach (SceneProp prop in _made)
            {
                _bodies.PoseForTrace(
                    prop with { Pose = prop.Pose with { HostBones = player.HostPose?.Bones } }, models, shot.Seconds);
            }

            return;
        }
    }
}
