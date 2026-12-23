using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>How a <c>.phy</c> joint's three axes are given their roles — twist, narrower swing, wider swing (B306, B403).</summary>
/// <remarks>
/// **The engine picks which axis is the twist by MECHANICS, not by declared range**: `FUN_1800393d0` takes the axis whose rotation
/// moves the two anchors most, weighted by inverse mass, and then orders the other two by declared range.
///
/// **Guessing it from the range alone is what contorted a corpse** (B306). The departure was once written down as unobservable, and
/// that was wrong: the permutation decides WHICH LIMIT CLAMPS WHICH MOTION, so a wrong one lets an elbow swing where it should twist
/// and a knee twist where it should bend. The owner, looking at the first corpse to draw above ground: *"thats contorted as hell,
/// theres some other parity point you havent noticed"*. This was it.
/// </remarks>
internal static class RagdollJointAxes
{
    /// <summary>One bone-to-bone rotation, in the permutation this joint's limits are in.</summary>
    /// <remarks>
    /// **The SAME indices select on both frames, and that is the whole invariant.** The pair exists so that
    /// `R_ref · (toReference · e_k)` and `R_att · (toAttached · e_k)` are one world vector at the bind pose; permuting one side and
    /// not the other breaks it silently, and a corpse built that way looks like a joint with the wrong limits rather than like a
    /// wiring error. **`constraintToReference` IS the identity for a TF2 ragdoll** — `SetIdentityMatrix`, `ragdoll_shared.cpp:245` —
    /// but it is the identity PERMUTED, because the engine selects each role by column index rather than by name.
    /// </remarks>
    internal static IvpConstraintFrame Frame(RagdollAxes axes, int primary, int narrower, int wider) =>
        new(Axis(axes[primary]), Axis(axes[narrower]), Axis(axes[wider]));

    /// <summary>Which axis a joint actually turns about — <c>FUN_1800393d0</c>'s choice.</summary>
    /// <param name="attached">The attached body's constraint frame, whose columns are its candidate axes.</param>
    /// <param name="reference">The reference body — the child.</param>
    /// <param name="attachedBody">The attached body — the parent.</param>
    /// <param name="referenceAnchor">The joint, in the reference body's core frame.</param>
    /// <param name="attachedAnchor">The joint, in the attached body's core frame.</param>
    /// <returns>The axis index, 0 for x through 2 for z.</returns>
    /// <remarks>
    /// **Read from the disassembly** (`docs/findings/51`, *The joint's twist axis*). For each candidate axis the engine scores
    ///
    /// <code>
    ///   invMass_A · |r_A × a_A|²  +  (Σ a_A,k² · invInertia_A,k  +  Σ a_B,k² · invInertia_A,k)  +  invMass_B · |r_B × a_B|²
    /// </code>
    ///
    /// **Both sums are weighed by the REFERENCE body's inertia**: the engine hands `FUN_18003d320` the same core twice, where a second
    /// body's was plainly meant. It is carried (B981); the attached body's own picked another twist for a heavy's hands.
    /// with `a_A` the reference frame's axis — the identity for a TF2 ragdoll — `a_B` the attached frame's, and each `r` its anchor
    /// from its own core; the best starts at −1 and an axis wins only by scoring strictly higher (`CMOVBE`). The bracketed sums are
    /// `FUN_18003d320` accumulating a purely angular row.
    ///
    /// **This project used to score one anchor, unsquared, measured from the bone, by the element's raw mass** (B306), which agreed
    /// while the reference anchor sat at the core. Once the core moved to the hull's mass center (B403) it could not.
    ///
    /// **The engine takes the arms and axes into the world and the axes back into each core**; a rotation changes neither the length
    /// of a cross product nor a vector's components in its own frame, so this scores in each body's frame and can differ only in the
    /// last bits that round trip adds.
    /// </remarks>
    internal static int Turning(
        RagdollAxes attached,
        IvpRigidBody reference,
        IvpRigidBody attachedBody,
        (float X, float Y, float Z) referenceAnchor,
        (float X, float Y, float Z) attachedAnchor)
    {
        int turning = 0;
        float best = -1f;

        for (int axis = 0; axis < 3; axis++)
        {
            Vector3 referenceAxis = RagdollAxes.Identity[axis];
            (double X, double Y, double Z) seen = attachedBody.CoreMatrix.RotateInverse(
                reference.CoreMatrix.Rotate((referenceAxis.X, referenceAxis.Y, referenceAxis.Z)));

            float score = (ArmSquared(referenceAnchor, referenceAxis) * reference.InverseMass)
                + (Turn(referenceAxis, reference.InverseInertia) + Turn(new Vector3((float)seen.X, (float)seen.Y, (float)seen.Z), reference.InverseInertia))
                + (ArmSquared(attachedAnchor, attached[axis]) * attachedBody.InverseMass);

            if (score > best)
            {
                best = score;
                turning = axis;
            }
        }

        return turning;
    }

    /// <summary>The two swings of a joint whose twist is chosen: the narrower range, then the wider.</summary>
    /// <param name="limits">Each axis's limit.</param>
    /// <param name="primary">The twist axis.</param>
    /// <returns>The two indices.</returns>
    /// <remarks>
    /// The axis after the twist, cyclically, is the wider only when its range is strictly greater: `FUN_1800393d0` gives a tie to the
    /// one after that.
    /// </remarks>
    internal static (int Narrower, int Wider) Swings(IvpAxisLimit[] limits, int primary)
    {
        int next = (primary + 1) % 3;
        int last = (primary + 2) % 3;

        return limits[next].Maximum - limits[next].Minimum <= limits[last].Maximum - limits[last].Minimum ? (next, last) : (last, next);
    }

    /// <summary>A frame turned about one of its own axes — <c>FUN_18003dde0</c>.</summary>
    /// <param name="axes">The frame.</param>
    /// <param name="axis">The axis it turns about.</param>
    /// <param name="angle">How far, in radians.</param>
    /// <returns>The turned frame.</returns>
    /// <remarks>
    /// What puts the middle of the wider swing's range into the reference frame, so its limit can be one symmetric cone. *Never applied
    /// until B981*, so a joint that bends 79 degrees one way and 35 the other was centered on straight. *Interpolated:* the binary
    /// takes both sines from its vector library, `sin( x )` and `sin( x + 1.5707964f )`, whose last bit can differ from the runtime's.
    /// </remarks>
    internal static RagdollAxes Turned(RagdollAxes axes, int axis, float angle)
    {
        Vector3 first = axes[(axis + 1) % 3];
        Vector3 second = axes[(axis + 2) % 3];
        float sine = System.MathF.Sin(angle);
        float cosine = System.MathF.Sin(angle + 1.5707964f);
        Vector3[] turned = new Vector3[3];

        turned[axis] = axes[axis];
        turned[(axis + 1) % 3] = (first * cosine) + (second * sine);
        turned[(axis + 2) % 3] = (second * cosine) - (first * sine);

        return new RagdollAxes(turned[0], turned[1], turned[2]);
    }

    /// <summary>A frame axis, in the tuple the constraint's own arithmetic uses.</summary>
    private static (float X, float Y, float Z) Axis(Vector3 axis) => (axis.X, axis.Y, axis.Z);

    /// <summary><c>|anchor × axis|²</c> — how far turning about the axis carries the anchor, squared.</summary>
    private static float ArmSquared((float X, float Y, float Z) anchor, Vector3 axis)
    {
        float x = (anchor.Y * axis.Z) - (anchor.Z * axis.Y);
        float y = (anchor.Z * axis.X) - (anchor.X * axis.Z);
        float z = (anchor.X * axis.Y) - (anchor.Y * axis.X);

        return (x * x) + (y * y) + (z * z);
    }

    /// <summary><c>Σ a_k · (a_k · invInertia_k)</c> — <c>FUN_18003d320</c>'s diagonal for a purely angular row.</summary>
    private static float Turn(Vector3 axis, (float X, float Y, float Z) inverseInertia) =>
        (axis.X * (axis.X * inverseInertia.X))
        + (axis.Y * (axis.Y * inverseInertia.Y))
        + (axis.Z * (axis.Z * inverseInertia.Z));
}
