using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// Pushing a body, and the staging the engine pushes into — <c>FUN_180077950</c> (B58, D146).
/// </summary>
/// <remarks>
/// **Valve's own header settles the arithmetic, and it is not what the names suggest.**
/// `ApplyForceCenter` and `ApplyForceOffset` are commented *"force vector is direction &amp;
/// magnitude of impulse kg in / s"* (`vphysics_interface.h:803`) — impulses, not forces, so a push
/// divides by mass once and does not integrate over time. `AddVelocity` two lines above says the
/// opposite in its own comment: *"These are velocities, not forces. i.e. They will have the same
/// effect regardless of the object's mass or inertia"*.
///
/// **Nothing here reaches a velocity directly.** Everything stages into
/// <see cref="IvpRigidBody.PendingVelocity"/>, which `FUN_180077950` drains at the start of the
/// next step — see <see cref="Flush(IvpRigidBody)"/>. That is the engine's arrangement rather than a buffer
/// invented here, and it is why a corpse's creation force shows up one step after it is applied.
/// </remarks>
public static class IvpPush
{
    /// <summary>Drains every body's staged velocity into its real one — <c>FUN_180077950</c>.</summary>
    /// <param name="bodies">The bodies to flush.</param>
    /// <exception cref="ArgumentNullException"><paramref name="bodies"/> is null.</exception>
    /// <remarks>
    /// **Cleared after the add, in the same routine.** A stage that survived its flush would apply
    /// the same push every step for the life of the corpse.
    /// </remarks>
    public static void Flush(IReadOnlyList<IvpRigidBody> bodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);

        for (int index = 0; index < bodies.Count; index++)
        {
            Flush(bodies[index]);
        }
    }

    /// <summary>One body's staged velocity drained into its real one — <c>FUN_180077950(core)</c>.</summary>
    /// <param name="body">The body to flush.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <remarks>
    /// **Its `x` lanes add the real velocity to the staged one, its `y` and `z` lanes the staged to the real** —
    /// `MOVSS XMM1,[+0x110]; ADDSS XMM1,[+0x130]` against `MOVSS XMM0,[+0x134]; ADDSS XMM0,[+0x114]` — which decides
    /// which NaN survives two, so each lane names the binary's destination first (`docs/findings/51`).
    /// </remarks>
    public static void Flush(IvpRigidBody body)
    {
        ArgumentNullException.ThrowIfNull(body);

        body.AngularVelocity = (
            IvpMath.Addss(body.PendingAngularVelocity.X, body.AngularVelocity.X),
            IvpMath.Addss(body.AngularVelocity.Y, body.PendingAngularVelocity.Y),
            IvpMath.Addss(body.AngularVelocity.Z, body.PendingAngularVelocity.Z));

        body.Velocity = (
            IvpMath.Addss(body.PendingVelocity.X, body.Velocity.X),
            IvpMath.Addss(body.Velocity.Y, body.PendingVelocity.Y),
            IvpMath.Addss(body.Velocity.Z, body.PendingVelocity.Z));

        Drop(body);
    }

    /// <summary>
    /// A body's speed and spin, and their staged changes, held to the environment's limits — <c>FUN_180076710(core)</c>, which
    /// the heap solve calls after every push.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <param name="limits">The environment's limits, <c>env+0x48</c>: <c>+0xc</c> the fastest speed, <c>+0x14</c> the fastest turn per step.</param>
    /// <param name="inverseStep">The environment's inverse step, <c>env+0x110</c>.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// limit+0xc > 0 (NaN too):  |v| > it → v ·= (d)(limit/|v|);  then |staged v| > it → staged v scaled the same way
    /// limit+0x14 > 0:  w = (f)inverse step · limit+0x14;  |ω| > w → ω scaled;
    ///                  then |staged v| > w → STAGED ω ·= (d)(w/|staged v|)
    /// </code>
    /// **The last test measures the staged velocity and scales the staged spin** — `LEA RCX,[RBX+0x120]` before the length,
    /// `[RBX+0x110]` after — so a staged spin is held by how fast the staged push would move the body, not how fast it would
    /// turn it. That is the binary; it is carried.
    /// </remarks>
    internal static void Limit(IvpRigidBody body, IvpAnomalyLimits limits, double inverseStep)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(limits);

        float fastest = limits.MaximumVelocity;

        if (!(0f >= fastest))
        {
            body.Velocity = Held(body.Velocity, fastest, body.Velocity);
            body.PendingVelocity = Held(body.PendingVelocity, fastest, body.PendingVelocity);
        }

        if (!(0f >= limits.MaximumAngularVelocityPerPsi))
        {
            float turning = IvpMath.Mulss((float)inverseStep, limits.MaximumAngularVelocityPerPsi);

            body.AngularVelocity = Held(body.AngularVelocity, turning, body.AngularVelocity);
            body.PendingAngularVelocity = Held(body.PendingVelocity, turning, body.PendingAngularVelocity);
        }
    }

    /// <summary>A body's staged velocity discarded — <c>FUN_180076670(core)</c>.</summary>
    /// <param name="body">The body whose staged changes are dropped.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    public static void Drop(IvpRigidBody body)
    {
        ArgumentNullException.ThrowIfNull(body);

        body.PendingAngularVelocity = (0f, 0f, 0f);
        body.PendingVelocity = (0f, 0f, 0f);
    }

    /// <summary>
    /// <paramref name="scaled"/> times <c>(double)(limit/|measured|)</c> when <paramref name="measured"/> is longer than
    /// <paramref name="limit"/>; otherwise unchanged. The length is <c>FUN_18006e120</c>'s, narrowed; each lane
    /// <c>(float)((double)lane · share)</c> with the lane as destination.
    /// </summary>
    private static (float X, float Y, float Z) Held(
        (float X, float Y, float Z) measured, float limit, (float X, float Y, float Z) scaled)
    {
        float length = (float)IvpVector.Length(measured);

        if (!(length > limit))
        {
            return scaled;
        }

        double share = limit / length;

        return (
            (float)IvpMath.Mulsd(scaled.X, share),
            (float)IvpMath.Mulsd(scaled.Y, share),
            (float)IvpMath.Mulsd(scaled.Z, share));
    }

    /// <summary>Stages a velocity change directly — <c>AddVelocity</c>.</summary>
    /// <param name="body">The body to push.</param>
    /// <param name="velocity">The world-space velocity to add.</param>
    /// <param name="angular">The angular velocity to add.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <remarks>
    /// **Mass-independent, on Valve's own instruction**: *"These are velocities, not forces"*
    /// (`vphysics_interface.h:784`). Dividing by mass here would be the same mistake in reverse as
    /// treating an impulse as a force.
    /// </remarks>
    public static void AddVelocity(
        IvpRigidBody body, (float X, float Y, float Z) velocity, (float X, float Y, float Z) angular)
    {
        ArgumentNullException.ThrowIfNull(body);

        body.PendingVelocity = (
            body.PendingVelocity.X + velocity.X,
            body.PendingVelocity.Y + velocity.Y,
            body.PendingVelocity.Z + velocity.Z);

        body.PendingAngularVelocity = (
            body.PendingAngularVelocity.X + angular.X,
            body.PendingAngularVelocity.Y + angular.Y,
            body.PendingAngularVelocity.Z + angular.Z);
    }

    /// <summary>Stages an impulse through the centre of mass — <c>ApplyForceCenter</c>.</summary>
    /// <param name="body">The body to push.</param>
    /// <param name="impulse">The impulse, in kg·in/s.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <remarks>
    /// **Through the centre, so it adds no spin.** That is the whole difference from
    /// <see cref="ApplyForceOffset"/>, and it is why the engine gives the force bone this one and
    /// every other body the offset version.
    /// </remarks>
    public static void ApplyForceCenter(IvpRigidBody body, (float X, float Y, float Z) impulse)
    {
        ArgumentNullException.ThrowIfNull(body);

        AddVelocity(
            body,
            (impulse.X * body.InverseMass,
             impulse.Y * body.InverseMass,
             impulse.Z * body.InverseMass),
            (0f, 0f, 0f));
    }

    /// <summary>Stages an impulse at a point, which also spins the body — <c>ApplyForceOffset</c>.</summary>
    /// <param name="body">The body to push.</param>
    /// <param name="impulse">The impulse, in kg·in/s.</param>
    /// <param name="at">Where it is applied, in world space.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <remarks>
    /// `FUN_180076a90`, called by vphysics' own `ApplyForceOffset` (`FUN_18001a8b0`): the arm is taken from the core matrix's
    /// translation, **`r × J` is turned into the body's own axes** before the inverse inertia, because that is where a body's spin
    /// is kept, and the push is summed in double. *It was not turned* (B980), so a body lying at an angle spun about a wrong axis.
    /// </remarks>
    public static void ApplyForceOffset(
        IvpRigidBody body, (float X, float Y, float Z) impulse, (double X, double Y, double Z) at)
    {
        ArgumentNullException.ThrowIfNull(body);

        (double X, double Y, double Z) center = body.CoreMatrix.Translation;
        (float X, float Y, float Z) arm = ((float)(at.X - center.X), (float)(at.Y - center.Y), (float)(at.Z - center.Z));

        (float X, float Y, float Z) turn = body.CoreMatrix.RotateInverseNarrowed((
            (arm.Y * impulse.Z) - (arm.Z * impulse.Y),
            (arm.Z * impulse.X) - (arm.X * impulse.Z),
            (arm.X * impulse.Y) - (arm.Y * impulse.X)));

        AddVelocity(
            body,
            (0f, 0f, 0f),
            (turn.X * body.InverseInertia.X,
             turn.Y * body.InverseInertia.Y,
             turn.Z * body.InverseInertia.Z));

        body.PendingVelocity = (
            (float)(((double)impulse.X * body.InverseMass) + body.PendingVelocity.X),
            (float)(((double)impulse.Y * body.InverseMass) + body.PendingVelocity.Y),
            (float)(((double)impulse.Z * body.InverseMass) + body.PendingVelocity.Z));
    }
}
