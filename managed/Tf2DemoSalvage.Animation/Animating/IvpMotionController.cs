using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>`IMotionEvent` (`vphysics_interface.h`), of one that answers `SIM_GLOBAL_ACCELERATION` and turns nothing.</summary>
public interface IPhysicsMotionEvent
{
    /// <summary>`Simulate`.</summary>
    /// <param name="velocity">The object's `GetVelocity`, inches a second.</param>
    /// <param name="deltaTime">The step, seconds.</param>
    /// <returns>`linear`, inches a second a second.</returns>
    public Vector3 Simulate(Vector3 velocity, float deltaTime);
}

/// <summary>What game code does to bodies at every step — `CPhysicsMotionController`, vtable <c>1800ec860</c> (B1303).</summary>
/// <param name="handler">`SetEventHandler`'s.</param>
/// <param name="environment">The environment, for its limits.</param>
/// <remarks>
/// **Read from the decompiler** (<c>vphysics.dll</c>): made by <c>FUN_1800198f0</c>, its slot 4 is <c>FUN_180019cc0</c> and its slot 5 answers
/// <c>+0x40</c>, which is 500 unless `SetPriority` says otherwise: after gravity, whose pass takes what was staged into the speed, and before the joints.
/// <code>
/// each core of the unit's, first to last, whose object `IsMoveable()`
///     Simulate( this, object, step, linear, angular ), its velocity what it has and what is staged (18001c1f0)
///     SIM_GLOBAL_ACCELERATION   core+0x140 += (x, −z, y) · 0.0254 · step
///     the limit every push ends with (FUN_180076710)
/// </code>
/// *Not carried*: the other three answers, and a turn, which nothing asked for here gives; and `IsMoveable`, which every body of the client's is.
/// </remarks>
internal sealed class IvpMotionController(IPhysicsMotionEvent handler, IvpImpactEnvironment environment) : IIvpUnitController
{
    /// <summary><c>+0x40</c>, as <c>FUN_1800198f0</c> makes it.</summary>
    public const int MotionPriority = 500;

    /// <inheritdoc/>
    public int Priority => MotionPriority;

    /// <inheritdoc/>
    public void Advance(IvpSimulationUnit unit, IReadOnlyList<IvpRigidBody> cores, float psiStep)
    {
        ArgumentNullException.ThrowIfNull(cores);

        for (int index = 0; index < cores.Count; index++)
        {
            IvpRigidBody core = cores[index];
            (float x, float y, float z) = IvpTransform.SourcePosition(
                core.Velocity.X + core.PendingVelocity.X, core.Velocity.Y + core.PendingVelocity.Y, core.Velocity.Z + core.PendingVelocity.Z);

            Vector3 linear = handler.Simulate(new Vector3(x, y, z), psiStep);
            (float ax, float ay, float az) = IvpTransform.Position(linear.X, linear.Y, linear.Z);

            core.Velocity = (core.Velocity.X + (ax * psiStep), core.Velocity.Y + (ay * psiStep), core.Velocity.Z + (az * psiStep));

            IvpPush.Limit(core, environment.Limits, environment.InverseStep);
        }
    }
}
