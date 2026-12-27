using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.GameSystems;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Answers what a frame's particles ask of the game: `CParticleSystemQuery` (`particlesystemquery.cpp`, B984).</summary>
/// <remarks>
/// **Steps run on workers, so what a trace walks is fixed for the frame**: the map, the doors as they stand and the players' boxes, the
/// last two gathered when the first trace asks. The light is asked under one lock, as the engine's `s_LightMutex` has it.
/// </remarks>
internal static class ParticleWorld
{
    private static readonly System.Threading.Lock LightLock = new();

    /// <summary>Points a query at one frame.</summary>
    /// <param name="query">What the effects read.</param>
    /// <param name="level">The map's collision, or null with none loaded.</param>
    /// <param name="lighting">The map's light, or null.</param>
    /// <param name="host">The drawn client, or null.</param>
    /// <param name="players">The players as drawn.</param>
    public static void Take(
        ParticleQuery query, MapLevel? level, LevelLighting? lighting, DemoHost? host, IReadOnlyList<ScenePlayer> players)
    {
        query.LocalPlayer = LocalPlayer(host, players);
        query.Trace = level is null ? null : Tracing(level, host, players, debris: false);
        query.DebrisTrace = level is null ? null : Tracing(level, host, players, debris: true);
        query.Light = lighting is null ? null : Lighting(lighting);
    }

    private static Func<Vector3, Vector3, int, BspTrace> Tracing(MapLevel level, DemoHost? host, IReadOnlyList<ScenePlayer> players, bool debris)
    {
        Lazy<Obstacles> around = new(() => new Obstacles(level, host, players, debris));

        return (from, to, mask) => around.Value.Trace(from, to, mask);
    }

    private static Func<Vector3, Vector3> Lighting(LevelLighting lighting) => at =>
    {
        lock (LightLock)
        {
            return EffectEntities.LightAt(lighting, at) * 255f;
        }
    };

    /// <summary>`WorldSpaceCenter()` and `EyeVectors` of `C_BasePlayer::GetLocalPlayer()`: a point of view's recorder, or SourceTV's own player.</summary>
    /// <param name="host">The drawn client, or null.</param>
    /// <param name="players">The players as drawn.</param>
    /// <returns>The place and axes, or null for no local player.</returns>
    internal static ParticleControlPoint? LocalPlayer(DemoHost? host, IReadOnlyList<ScenePlayer> players)
    {
        if (host?.LocalPlayer is not { } local)
        {
            return null;
        }

        foreach (ScenePlayer player in players)
        {
            if (player.EntityIndex == local)
            {
                (Vector3 low, Vector3 high) = Box(player);
                (float pitch, float yaw) = player.ViewAngles ?? (player.EyePitch ?? 0f, player.EyeYaw ?? player.Yaw);

                return Facing((low + high) * 0.5f, pitch, yaw);
            }
        }

        return EffectEntities.LocalPlayerOrigin(host) is { } at ? Facing(at, 0f, 0f) : null;
    }

    private static ParticleControlPoint Facing(Vector3 at, float pitch, float yaw)
    {
        (float fx, float fy, float fz) = AngleVectors.Forward(pitch, yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(pitch, yaw, 0f);
        (float ux, float uy, float uz) = AngleVectors.Up(pitch, yaw, 0f);

        return new ParticleControlPoint(at, new Vector3(fx, fy, fz), new Vector3(rx, ry, rz), new Vector3(ux, uy, uz));
    }

    /// <summary>A player's collision box where they are drawn.</summary>
    private static (Vector3 Low, Vector3 High) Box(ScenePlayer player)
    {
        SceneCollision hull = PlayerHull.Collision(player.Flags, player.ModelScale ?? 1f);
        Vector3 at = new(player.X, player.Y, player.Z);

        return (at + new Vector3(hull.Mins.X, hull.Mins.Y, hull.Mins.Z), at + new Vector3(hull.Maxs.X, hull.Maxs.Y, hull.Maxs.Z));
    }

    /// <summary>What a particle can run into this frame.</summary>
    private sealed class Obstacles
    {
        private readonly MapLevel _level;
        private readonly IReadOnlyList<SolidBrush> _doors;
        private readonly List<(Vector3 Low, Vector3 High, int Contents)> _boxes = [];

        public Obstacles(MapLevel level, DemoHost? host, IReadOnlyList<ScenePlayer> players, bool debris)
        {
            _level = level;
            SolidBrushEntities brushes = DemoMoments.DoorsOf(host, level.BrushModels);
            _doors = debris ? brushes.MetByDebris : brushes.Standing;

            // `CGameRules::ShouldCollide` (`gamerules.cpp:676-717`): debris meets the groups NONE and PUSHAWAY alone, and a player and a
            // building (`tf_obj.cpp:3375`) are of others.
            if (debris)
            {
                return;
            }

            foreach (ScenePlayer player in players)
            {
                if (player.IsAlive)
                {
                    (Vector3 low, Vector3 high) = Box(player);

                    _boxes.Add((low, high, ContentsMonster));
                }
            }

            foreach (SceneBuilding building in host?.Frame?.Buildings ?? [])
            {
                if (building is { IsSolid: true, Position: { } at, Mins: { } mins, Maxs: { } maxs })
                {
                    Vector3 origin = new(at.X, at.Y, at.Z);

                    _boxes.Add((origin + new Vector3(mins.X, mins.Y, mins.Z), origin + new Vector3(maxs.X, maxs.Y, maxs.Z), ContentsSolid));
                }
            }
        }

        /// <summary>`UTIL_TraceLine` with nothing ignored: a trace that starts inside a player ends there, their own effects' too.</summary>
        /// <remarks>
        /// A model is asked for its `$contents` first: a player's is monster, which "brush only" leaves out, and *interpolated*, a
        /// building's is solid. *Not met*: any other solid entity, such as a dropped weapon.
        /// </remarks>
        public BspTrace Trace(Vector3 from, Vector3 to, int mask)
        {
            BspTrace nearest = _level.Trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (0f, 0f, 0f), mask, _doors);

            if (nearest.StartSolid)
            {
                return nearest;
            }

            foreach ((Vector3 low, Vector3 high, int contents) in _boxes)
            {
                if ((mask & contents) != 0 && PlayerBulletTrace.EnterBox(from, to, low, high) is { } hit && hit.Fraction < nearest.Fraction)
                {
                    nearest = new BspTrace(
                        hit.Fraction, -1, (hit.Normal.X, hit.Normal.Y, hit.Normal.Z), false, StartSolid: hit.Normal == Vector3.Zero);
                }
            }

            return nearest;
        }

        private const int ContentsSolid = 1, ContentsMonster = 0x2000000;
    }
}
