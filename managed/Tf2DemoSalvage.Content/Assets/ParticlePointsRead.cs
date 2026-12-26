using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Which control points a definition reads: its mask at +0x20, every function's `GetReadControlPointMask` together (B984).</summary>
/// <remarks>
/// Read function by function in the library's six objects. A number past 63 wraps, as the shift does. **Not every reader owns up**: the
/// twist about point 0, `Constrain distance to control point`, `Set Control Point Positions` and the child setter answer none, and the
/// curved cylinder's kin answer a whole range.
/// </remarks>
internal static class ParticlePointsRead
{
    private static readonly ConditionalWeakTable<ParticleSystem, StrongBox<ulong>> Known = [];

    /// <summary>The definition's mask, a bit a point.</summary>
    /// <param name="system">The definition.</param>
    /// <returns>The mask.</returns>
    public static ulong Of(ParticleSystem system) => Known.GetValue(system, static one => new StrongBox<ulong>(Asked(one))).Value;

    private static ulong Asked(ParticleSystem system)
    {
        ulong mask = 0;

        foreach (IReadOnlyList<ParticleFunction> functions in
            (IReadOnlyList<ParticleFunction>[])
            [
                system.Emitters, system.Initializers, system.Operators, system.Forces, system.Constraints, system.Renderers,
            ])
        {
            foreach (ParticleFunction one in functions)
            {
                mask |= Of(one);
            }
        }

        return mask;
    }

    private static ulong Of(ParticleFunction one) => one.Function switch
    {
        "Position Within Sphere Random" when one.Number("randomly distribute to highest supplied Control Point", 0d) != 0d =>
            ~(Bit(one, "control_point_number") - 1),
        "Position on Model Random" or "Position Within Sphere Random" or "Position Modify Offset Random" or "Remap Scalar to Vector" or
            "Movement Lock to Control Point" or ParticleFollows.Dampen or LockToBone.Named => Bit(one, "control_point_number"),
        "Velocity Random" => HasLocalSpeed(one) ? Bit(one, "control_point_number") : 0,
        "Position Within Box Random" or "Position Modify Warp Random" or "Velocity Inherit from Control Point" or "Pull towards control point" or
            ParticleConstraints.Plane => Bit(one, "control point number"),
        "Velocity Noise" => Bit(one, "Control Point Number"),
        "Color Random" => Bit(one, "tint control point"),
        "Move Particles Between 2 Control Points" => Bit(one, "end control point", 1),
        ParticleRemaps.PointToScalar or ParticleRemaps.PointToTint => Bit(one, "input control point number"),
        ParticleRemaps.InitialDistance or ParticleRemaps.Distance or ParticleRemaps.DistanceToTint => Bit(one, "control point"),
        ParticleRemaps.Between => Bit(one, "starting control point") | Bit(one, "ending control point", 1),
        ParticleRemaps.Facing => Bit(one, "first input control point") | Bit(one, "second input control point"),
        "Remap CP Speed to CP" => Bit(one, "input control point") | Bit(one, "output control point", -1),
        ParticleLights.Named => Bit(one, "Light 1 Control Point") | Bit(one, "Light 2 Control Point") |
            Bit(one, "Light 3 Control Point") | Bit(one, "Light 4 Control Point"),
        ParticleCulls.Plane => Bit(one, "Control Point for point on plane"),
        OrientToPoint.Named or RotateAroundAxis.Named => Bit(one, "Control Point"),
        PathConstraint.Named => Bit(one, PathConstraint.StartPoint) | Bit(one, PathConstraint.EndPoint),
        SequentialPath.Named => Pairs(one) ? ulong.MaxValue : Bit(one, PathConstraint.StartPoint) | Bit(one, PathConstraint.EndPoint),
        "Position Along Path Random" or ParticlePaths.Maintain => Range(one, PathConstraint.StartPoint, PathConstraint.EndPoint, 0),
        ParticlePaths.Lock => Range(one, PathConstraint.StartPoint, PathConstraint.EndPoint, 1) |
            (Pairs(one) ? ~(Bit(one, PathConstraint.StartPoint) - 1) : 0),
        ParticleFollows.AssignTarget or "Lifetime From Control Point Life Time" or ParticleFollows.Follow =>
            Range(one, "starting control point", "maximum end control point", 10),
        "Random position within a curved cylinder" =>
            Range(one, "starting control point for cylinder", "maximum end control point for cylinder", 10),
        ParticleConstraints.Collision => 1,
        "emit_instantaneously" => Stated(one, "emission count scale control point"),
        "render_animated_sprites" => Stated(one, "orientation control point"),
        _ => 0,
    };

    private static ulong Bit(ParticleFunction one, string named, int otherwise = 0) => 1UL << (int)one.Number(named, otherwise);

    private static ulong Stated(ParticleFunction one, string named) => (int)one.Number(named, -1d) is >= 0 and int number ? 1UL << number : 0;

    private static ulong Range(ParticleFunction one, string from, string to, int otherwise)
    {
        ulong mask = 0;

        for (int number = (int)one.Number(from, 0d); number <= (int)one.Number(to, otherwise) && number < 64; number++)
        {
            mask |= 1UL << number;
        }

        return mask;
    }

    private static bool Pairs(ParticleFunction one) => one.Number(ParticlePaths.Pairs, 0d) != 0d;

    private static bool HasLocalSpeed(ParticleFunction one) =>
        one.Axes("speed_in_local_coordinate_system_min", default) != default || one.Axes("speed_in_local_coordinate_system_max", default) != default;
}
