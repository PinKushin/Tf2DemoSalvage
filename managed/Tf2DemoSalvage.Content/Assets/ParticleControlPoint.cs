using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>A control point's fields beside its place and axes, which a parent's particles set (B984) and a flame's points do (B1023).</summary>
/// <param name="Velocity">`m_flVelocity`-like, +0xb4 of the collection's point: units a second.</param>
/// <param name="Radius">+0xc0.</param>
/// <param name="Density">+0xc4.</param>
/// <param name="Duration">+0xc8, `SetControlPointDuration`: how long a particle born to it lives.</param>
public readonly record struct CarriedPoint(Vector3 Velocity, float Radius, float Density, float Duration = 0f)
{
    /// <summary>What the constructor leaves: no speed, no radius, a density of 1, no duration.</summary>
    public static CarriedPoint Unset => new(Vector3.Zero, 0f, 1f);
}

/// <summary>
/// Where a particle system is attached, and which way it faces (B373).
/// </summary>
/// <param name="At">The point itself, in world space.</param>
/// <param name="Forward">Its local +X, from the entity's angles.</param>
/// <param name="Right">Its local +Y.</param>
/// <param name="Up">Its local +Z.</param>
/// <remarks>
/// **A control point has an ORIENTATION and not just a position**, which is the whole reason this
/// type exists rather than a bare <see cref="Vector3"/>. A rocket's trail is created with
/// <c>PATTACH_POINT_FOLLOW</c> (`c_tf_projectile_rocket.cpp:67`), so the point carries the
/// projectile's own frame — and `rockettrail` asks for
/// <c>speed_in_local_coordinate_system_min/max = (0 0 -10)</c>, which is ten units per second down
/// the point's local Z. Read in world space instead, every trail in the game would blow the same
/// direction regardless of where its rocket was pointing.
///
/// **The basis is passed in rather than derived from angles here**, because the angle convention
/// belongs to the layer that already owns it: `AngleVectors` is Source's own decomposition and this
/// assembly has no business holding a second copy of it
/// (`docs/memory/two-matrix-conventions-on-purpose.md`).
/// </remarks>
public readonly record struct ParticleControlPoint(
    Vector3 At, Vector3 Forward, Vector3 Right, Vector3 Up)
{
    /// <summary>A point with no orientation, for a caller that has none to give.</summary>
    /// <param name="at">Where it is.</param>
    /// <returns>The point, with the world axes as its own.</returns>
    /// <remarks>
    /// **The identity basis is a STATED fallback, not a neutral one.** A system whose initializers
    /// use the local frame will spray along world axes through this, which is wrong — but it is
    /// wrong in a way that draws, and the alternative is refusing to draw a trail because a caller
    /// did not have angles. Callers that have them should pass them.
    /// </remarks>
    public static ParticleControlPoint Unoriented(Vector3 at) =>
        new(at, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>A point on what only yaws, as what is merged onto a player does; not one that follows his origin, whose entity does not turn (B1265).</summary>
    /// <param name="at">Where it is.</param>
    /// <param name="yaw">The entity's yaw in degrees.</param>
    /// <returns>The point, with `AngleVectors`' forward, right and up.</returns>
    public static ParticleControlPoint Facing(Vector3 at, float yaw)
    {
        (float sine, float cosine) = System.MathF.SinCos(yaw * (System.MathF.PI / 180f));

        return new(at, new Vector3(cosine, sine, 0f), new Vector3(sine, -cosine, 0f), Vector3.UnitZ);
    }

    /// <summary>A control point nothing has set: the origin, facing +Y.</summary>
    /// <remarks>
    /// **`CParticleCollection`'s constructor writes the axes twice** (`??0CParticleCollection`, `particles.obj`): a first loop
    /// stores every vector of all 64 points from `vec3_origin`, which is all B496 read, and a second, at +0x2110, then stores
    /// forward (0, 1, 0), up (0, 0, 1) and right (1, 0, 0) (B985). So "right" is world X and "forward" world Y.
    /// </remarks>
    public static ParticleControlPoint Unset => new(Vector3.Zero, Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);

    /// <summary>`VectorVectors( forward, right, up )` (`mathlib_base.cpp`): the two axes that go with a unit forward.</summary>
    /// <param name="forward">The forward, a unit.</param>
    /// <returns>The right and the up.</returns>
    public static (Vector3 Right, Vector3 Up) AxesOf(Vector3 forward)
    {
        // `forward[0] == 0 && forward[1] == 0`: pointing straight up or down.
        if (forward is { X: 0f, Y: 0f })
        {
            return (new Vector3(0f, -1f, 0f), new Vector3(-forward.Z, 0f, 0f));
        }

        Vector3 right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));

        return (right, Vector3.Normalize(Vector3.Cross(right, forward)));
    }

    /// <summary>A direction in the point's `GetControlPointTransformAtTime` matrix, whose columns are forward, LEFT and up.</summary>
    /// <param name="local">The direction in the point's frame.</param>
    /// <returns>The direction in the world.</returns>
    internal Vector3 Turned(Vector3 local) => (Forward * local.X) - (Right * local.Y) + (Up * local.Z);

    /// <summary>A direction by `TransformAxis` (`particles.h:1642-1654`), whose x is the point's RIGHT and y its forward.</summary>
    /// <param name="local">The direction in the point's frame.</param>
    /// <returns>The direction in the world.</returns>
    internal Vector3 Framed(Vector3 local) => (Right * local.X) + (Forward * local.Y) + (Up * local.Z);

    /// <summary>`VectorITransform` by the same matrix: a world place in the point's frame.</summary>
    /// <param name="world">The place.</param>
    /// <returns>The place in the frame.</returns>
    internal Vector3 Within(Vector3 world)
    {
        Vector3 from = world - At;

        return new Vector3(Vector3.Dot(from, Forward), -Vector3.Dot(from, Right), Vector3.Dot(from, Up));
    }
}
