using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One `func_precipitation` of snowfall, `SnowFall_t`.</summary>
/// <param name="Model">Its brush model, `*N`.</param>
/// <param name="Origin">Where its entity stands, which its brushes are about and its box is not.</param>
/// <param name="Min">`m_vecMin`.</param>
/// <param name="Max">`m_vecMax`.</param>
public readonly record struct SnowVolume(string? Model, Vector3 Origin, Vector3 Min, Vector3 Max);

/// <summary>The one it snows round, the engine's local player.</summary>
/// <param name="Eye">`EyePosition()`.</param>
/// <param name="Pitch">How far down he looks, in degrees: his client gives himself his view's angles, pitch and all (`prediction.cpp:1754`, `:1791`).</param>
/// <param name="Yaw">The way he looks.</param>
/// <param name="Velocity">`GetAbsVelocity()`.</param>
/// <param name="Fov">`GetFOV()`.</param>
/// <param name="DefaultFov">`GetDefaultFOV()`.</param>
public readonly record struct SnowWatcher(Vector3 Eye, float Pitch, float Yaw, Vector3 Velocity, float Fov, float DefaultFov);

/// <summary>What the snow asks of the map.</summary>
/// <param name="InAir">`IsInAir`.</param>
/// <param name="Stands">Whether a point is in a volume's brushes (`UTIL_TraceModel`'s `startsolid`).</param>
/// <param name="InPvs">`IsRenderableInPVS` of a volume, from a point.</param>
public readonly record struct SnowWorld(
    Func<Vector3, bool> InAir, Func<SnowVolume, Vector3, bool> Stands, Func<SnowVolume, Vector3, bool> InPvs);

/// <summary>`CSnowFallManager` and its `SnowFallEffect` (`c_effects.cpp:1522-2224`): the falling snow of every volume of a map (B990).</summary>
/// <remarks>
/// <code>
/// CreateSnowFall:  origin = eye + facing · (64 + 0.4 · speed) + heading · (1.25 · speed)
///                  6 times a second: standing in a volume → AROUND_PLAYER, 256 + speed / 2;  else 1024
///                                    active = volumes in the PVS that the sphere meets, or the way he faces within 8192 (→ rays);  any → IN_ENTITY
///                  500 times a second, while under 500 flakes:
///                    IN_ENTITY      the next active volume, a place in it, kept if within the radius
///                    AROUND_PLAYER  a place in the cube about the origin, kept if in an active volume;  with rays, one more down the way he faces
/// flake:           falls 37.5 to 52.5 a second to the volume's floor, 1 unit across to 0, alpha 25 to 255
/// Simulate:        speed −= dt;  heading wanders;  + 0.0035 · wind;  moved;  gone at its end or in a solid
/// </code>
/// **The view's, not the host's**: it is made round whoever looks and nothing of it is the demo's, so no checkpoint holds it. A seek
/// therefore has <see cref="Settle"/> fill the air as playing there would have (D270).
///
/// **Its random stream is its own**, where the engine draws from the one the whole client shares.
/// </remarks>
public sealed class Snowfall
{
    /// <summary>What it draws with (`c_effects.cpp:1766`).</summary>
    public const string Material = "particle/snow";

    /// <summary>`r_SnowParticles`, and `MAX_SNOW_PARTICLES`.</summary>
    private const int MostFlakes = 500;

    /// <summary>`MAX_SNOW_LIST`.</summary>
    private const int MostActive = 32;

    /// <summary>`r_SnowInsideRadius`, `r_SnowOutsideRadius`, `r_SnowRayLength` and `r_SnowRayRadius`.</summary>
    private const float InsideRadius = 256f, OutsideRadius = 1024f, RayLength = 8192f, RayRadius = 256f;

    /// <summary>`r_SnowFallSpeed` and `r_SnowWindScale`.</summary>
    private const float FallSpeed = 1.5f, WindScale = 0.0035f;

    /// <summary>What `UpdateAllEffects` cuts a frame to (`particlemgr.cpp:1947-1948`).</summary>
    private const float LongestStep = 0.1f;

    /// <summary>How long <see cref="Settle"/> lets it snow, and how many frames each of its steps stands for in the wind, which is added by the frame.</summary>
    private const int SettleSteps = 50;
    private const float SettleFrames = LongestStep * 200f / 3f;

    private readonly ImpactEmitter _emitter = new(ImpactEmitterKind.Simple) { FixedBox = true };

    /// <summary>`m_aActiveSnow`, the volumes themselves and not their places in a list, which here is made anew each frame.</summary>
    private readonly List<SnowVolume> _active = [];
    private UniformRandomStream _random = new();
    private TimedEvent _flakes = new(500f);
    private TimedEvent _looks = new(6f);
    private Area _area;
    private float _radius;
    private bool _rays;

    /// <summary>`m_iSnowFallArea`.</summary>
    private enum Area
    {
        None,
        AroundPlayer,
        InEntity,
    }

    /// <summary>Makes one with nothing in the air.</summary>
    public Snowfall()
    {
        Effect.Emitters.Add(_emitter);
        Clear();
    }

    /// <summary>The flakes, as the effect a view draws.</summary>
    public ImpactEffect Effect { get; } = new();

    /// <summary>Empties the air, as a level's start does.</summary>
    public void Clear()
    {
        _emitter.Particles.Clear();
        _active.Clear();
        _random = new UniformRandomStream();
        _random.SetSeed(0);
        _flakes = new TimedEvent(500f);
        _looks = new TimedEvent(6f);
        _area = Area.None;
        _rays = false;
    }

    /// <summary>The air as playing up to now would have left it, above Valve: TF2 starts a seek with none in it (D270).</summary>
    /// <param name="volumes">The map's volumes of snowfall.</param>
    /// <param name="watcher">The one it snows round.</param>
    /// <param name="wind">`GetWindspeedAtTime`.</param>
    /// <param name="world">The map.</param>
    public void Settle(IReadOnlyList<SnowVolume> volumes, in SnowWatcher watcher, Vector3 wind, in SnowWorld world)
    {
        Clear();

        for (int each = 0; each < SettleSteps; each++)
        {
            Step(LongestStep, volumes, watcher with { Velocity = Vector3.Zero }, wind * SettleFrames, world);
        }
    }

    /// <summary>One frame: `ClientThink`, then the particle manager's pass.</summary>
    /// <param name="seconds">`gpGlobals->frametime`.</param>
    /// <param name="volumes">The map's volumes of snowfall.</param>
    /// <param name="watcher">The one it snows round.</param>
    /// <param name="wind">`GetWindspeedAtTime`.</param>
    /// <param name="world">The map.</param>
    /// <exception cref="ArgumentNullException"><paramref name="volumes"/> is null.</exception>
    public void Step(float seconds, IReadOnlyList<SnowVolume> volumes, in SnowWatcher watcher, Vector3 wind, in SnowWorld world)
    {
        ArgumentNullException.ThrowIfNull(volumes);

        Bound(volumes);
        CreateSnowFall(seconds, volumes, watcher, world);
        Simulate(MathF.Min(seconds, LongestStep), wind, world.InAir);
    }

    /// <summary>`UpdateBounds`: every volume's box, whose upper corner starts at `FLT_MIN`, which is above 0 and not below everything (`:1678`).</summary>
    private void Bound(IReadOnlyList<SnowVolume> volumes)
    {
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(1.17549435e-38f);

        for (int each = 0; each < volumes.Count; each++)
        {
            min = Vector3.Min(min, volumes[each].Min);
            max = Vector3.Max(max, volumes[each].Max);
        }

        (_emitter.Mins, _emitter.Maxs) = (min, max);
    }

    /// <summary>`CreateSnowFall` (`:1893-1985`).</summary>
    private void CreateSnowFall(float left, IReadOnlyList<SnowVolume> volumes, in SnowWatcher watcher, in SnowWorld world)
    {
        // Its z is dropped and it is not made whole again, so one who looks up or down has it nearer (`:1911-1915`).
        (float x, float y, _) = AngleVectors.Forward(watcher.Pitch, watcher.Yaw);
        Vector3 facing = new(x, y, 0f);
        float speed = watcher.Velocity.Length();
        Vector3 heading = speed > 0f ? watcher.Velocity / speed : Vector3.Zero;
        Vector3 origin = watcher.Eye + (facing * (64f + (speed * 0.4f))) + (heading * (speed * 1.25f));

        // `bZoomed`: the two fields of view differ. One with neither is not zoomed.
        float ratio = watcher.DefaultFov / watcher.Fov;
        bool zoomed = ratio is < 1f or > 1f;
        float zoom = zoomed ? ratio * 0.5f : 1f;

        // The frame's time is handed on by reference, so what a look takes of it is gone for the flakes.
        if (_looks.Next(ref left))
        {
            Look(volumes, watcher.Eye, facing, origin, speed, zoomed ? zoom : null, world);
        }

        if (_area == Area.None)
        {
            return;
        }

        _emitter.SortOrigin = origin;

        if (_area == Area.InEntity)
        {
            CreateOutside(ref left, origin, _radius * zoom);
        }
        else
        {
            CreateInside(ref left, watcher.Eye, facing, zoom);
        }
    }

    /// <summary>Six times a second: whether he stands in a volume, and which are near (`:1928-1975`, `FindSnowVolumes`, `:1823-1886`).</summary>
    private void Look(
        IReadOnlyList<SnowVolume> volumes, Vector3 eye, Vector3 facing, Vector3 origin, float speed, float? zoom, in SnowWorld world)
    {
        bool stands = false;

        for (int each = 0; each < volumes.Count && !stands; each++)
        {
            stands = world.Stands(volumes[each], eye);
        }

        _area = stands ? Area.AroundPlayer : Area.None;
        _radius = stands ? InsideRadius + (speed * 0.5f) : OutsideRadius;

        // Zoomed, both are the outer radius by the zoom.
        float radius = zoom is { } scale ? OutsideRadius * scale : _radius;

        _active.Clear();
        _rays = false;

        for (int each = 0; each < volumes.Count && _active.Count < MostActive; each++)
        {
            SnowVolume volume = volumes[each];

            if (!world.InPvs(volume, eye))
            {
                continue;
            }

            if (Vector3.DistanceSquared(origin, Vector3.Clamp(origin, volume.Min, volume.Max)) < radius * radius)
            {
                _active.Add(volume);
            }
            else if (Meets(eye, facing * RayLength, volume))
            {
                _active.Add(volume);

                // The one that fills the list leaves the loop before this (`:1859-1867`).
                _rays |= _active.Count < MostActive;
            }
        }

        if (_active.Count != 0 && !stands)
        {
            _area = Area.InEntity;
        }
    }

    /// <summary>`IntersectRayWithBox` at a tolerance of 0.325 (`collisionutils.cpp:1130-1259`), asked only for a fraction under 1.</summary>
    private static bool Meets(Vector3 start, Vector3 delta, in SnowVolume volume)
    {
        const float tolerance = 0.325f;
        float enter = -1f;
        float leave = 1f;
        bool startsInside = true;

        for (int face = 0; face < 6; face++)
        {
            int axis = face % 3;
            float from = face >= 3 ? start[axis] - volume.Max[axis] : volume.Min[axis] - start[axis];
            float to = face >= 3 ? from + delta[axis] : from - delta[axis];

            if (from > 0f && to > 0f)
            {
                return false;
            }

            if (from <= 0f && to <= 0f)
            {
                continue;
            }

            startsInside &= from <= 0f;

            if (from > to)
            {
                enter = MathF.Max(enter, MathF.Max(from - tolerance, 0f) / (from - to));
            }
            else
            {
                leave = MathF.Min(leave, (from + tolerance) / (from - to));
            }
        }

        return startsInside || (enter < leave && enter >= 0f && enter < 1f);
    }

    /// <summary>`CreateOutsideVolumeSnowParticles` (`:2009-2037`): the active volumes in turn, each frame from the first.</summary>
    private void CreateOutside(ref float left, Vector3 origin, float radius)
    {
        int turn = 0;

        while (_flakes.Next(ref left))
        {
            if (_emitter.Particles.Count >= MostFlakes)
            {
                continue;
            }

            SnowVolume volume = _active[turn];
            float x = _random.RandomFloat(volume.Min.X, volume.Max.X);
            float y = _random.RandomFloat(volume.Min.Y, volume.Max.Y);
            Vector3 at = new(x, y, _random.RandomFloat(volume.Min.Z, volume.Max.Z));

            if (Vector3.DistanceSquared(origin, at) < radius * radius)
            {
                CreateFlake(at, volume);
            }

            turn = (turn + 1) % _active.Count;
        }
    }

    /// <summary>`CreateInsideVolumeSnowParticles` (`:2047-2088`): zoomed, two of three are at the zoom's radius.</summary>
    /// <remarks>`vecZoomEmitOrigin` is worked out and never read (`:2054-2058`), so it is not here: a zoom widens the snow and does not move it.</remarks>
    private void CreateInside(ref float left, Vector3 eye, Vector3 facing, float zoom)
    {
        bool zoomed = zoom > 1f;
        int turn = 0;

        while (_flakes.Next(ref left))
        {
            if (_emitter.Particles.Count >= MostFlakes)
            {
                continue;
            }

            float radius = turn > 0 ? _radius * zoom : _radius;
            float x = _emitter.SortOrigin.X + _random.RandomFloat(-radius, radius);
            float y = _emitter.SortOrigin.Y + _random.RandomFloat(-radius, radius);

            CreateIn(new Vector3(x, y, _emitter.SortOrigin.Z + _random.RandomFloat(-radius, radius)));

            if (_rays)
            {
                Vector3 along = eye + (facing * _random.RandomFloat(radius, RayLength));
                float up = _random.RandomFloat(72f, RayRadius);

                x = along.X + _random.RandomFloat(-RayRadius, RayRadius);
                y = along.Y + _random.RandomFloat(-RayRadius, RayRadius);
                CreateIn(new Vector3(x, y, along.Z + up));
            }

            if (zoomed)
            {
                turn = (turn + 1) % 3;
            }
        }
    }

    /// <summary>A flake of the first active volume whose box holds a place; none outside them all.</summary>
    private void CreateIn(Vector3 at)
    {
        for (int each = 0; each < _active.Count; each++)
        {
            SnowVolume volume = _active[each];

            if (Vector3.Clamp(at, volume.Min, volume.Max) == at)
            {
                CreateFlake(at, volume);
                return;
            }
        }
    }

    /// <summary>`CreateSnowFallParticle` (`:2165-2194`).</summary>
    private void CreateFlake(Vector3 at, in SnowVolume volume)
    {
        float x = _random.RandomFloat(-5f, 5f);
        float y = _random.RandomFloat(-5f, 5f);
        Vector3 velocity = new(x, y, _random.RandomFloat(-25f, -35f) * FallSpeed);

        _emitter.Particles.Add(new ImpactParticle(Material, at, velocity, MathF.Abs((at.Z - volume.Min.Z) / (velocity.Z - 0.1f)))
        {
            Colour = (150, 175, 200),
            StartSize = 1,
            EndSize = 0,
            StartAlpha = 25,
            EndAlpha = 255,
            Roll = _random.RandomInt(0, 360),
            RollDelta = _random.RandomFloat(-0.15f, 0.15f),
        });
    }

    /// <summary>`SnowFallEffect::SimulateParticles`, with its `UpdateVelocity` (`:1531-1576`).</summary>
    private void Simulate(float seconds, Vector3 wind, Func<Vector3, bool> inAir)
    {
        IList<ImpactParticle> flakes = _emitter.Particles;

        for (int each = flakes.Count - 1; each >= 0; each--)
        {
            ImpactParticle flake = flakes[each];
            float speed = flake.Velocity.Length();
            Vector3 heading = speed > 0f ? flake.Velocity / speed : Vector3.Zero;

            heading.X += _random.RandomFloat(-0.025f, 0.025f);
            heading.Y += _random.RandomFloat(-0.025f, 0.025f);
            flake.Velocity = (Vector3.Normalize(heading) * (speed - seconds)) + (wind * WindScale);
            flake.Position += flake.Velocity * seconds;
            flake.Lifetime += seconds;
            flake.Roll += flake.RollDelta * seconds;

            if (flake.Lifetime >= flake.DieTime || !inAir(flake.Position))
            {
                flakes.RemoveAt(each);
            }
            else
            {
                flakes[each] = flake;
            }
        }
    }
}
