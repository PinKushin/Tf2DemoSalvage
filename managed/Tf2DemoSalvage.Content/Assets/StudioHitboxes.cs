using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One hitbox, <c>mstudiobbox_t</c>, with its bone's contents beside it.</summary>
/// <param name="Bone">The bone it rides.</param>
/// <param name="Group">`group`, the hit group — head, chest, a limb.</param>
/// <param name="Min">`bbmin`, in the bone's space.</param>
/// <param name="Max">`bbmax`.</param>
/// <param name="Contents">That bone's `contents`, which `TraceToStudio` tests against the trace's mask.</param>
public readonly record struct StudioHitbox(int Bone, int Group, Vector3 Min, Vector3 Max, int Contents)
{
    /// <summary>That bone's `pszSurfaceProp()`, the surface a trace stopped by the box reports; null for none.</summary>
    public string? SurfaceProp { get; init; }
}

/// <summary>What `TraceToStudio` says of a ray a hitbox stopped.</summary>
/// <param name="Fraction">How far along the ray.</param>
/// <param name="Box">The hitbox.</param>
/// <param name="Normal">`tr.plane.normal`: the struck side's, along the bone's axis; the bone's +x for a ray begun inside.</param>
public readonly record struct StudioHit(float Fraction, StudioHitbox Box, Vector3 Normal);

/// <summary>A model's hitbox sets, and a ray against them — <c>TraceToStudio</c> (B415).</summary>
/// <remarks>
/// **What a bullet hits on a player**: `UTIL_PlayerBulletTrace` traces with `MASK_SOLID | CONTENTS_HITBOX`, so the
/// client clips each bullet against the posed hitboxes rather than the player's box. The set is `m_nHitboxSet`'s,
/// which every TF2 player leaves at 0.
///
/// **A ray only.** `TraceToStudio` hands a swept box to `SweepBoxToStudio`, which a bullet never is.
/// </remarks>
public static class StudioHitboxes
{
    /// <summary>`flProjEpsilon` in `ClipRayToHitbox`.</summary>
    private const float ProjectionEpsilon = 0.01f;

    /// <summary>Reads every hitbox set a model declares.</summary>
    /// <param name="model">The whole <c>.mdl</c>.</param>
    /// <returns>The sets, by index; each is its boxes in file order.</returns>
    /// <remarks>A count or offset that points outside the file ends the read with what was whole, as the other readers do.</remarks>
    public static IReadOnlyList<IReadOnlyList<StudioHitbox>> Read(ReadOnlySpan<byte> model)
    {
        if (model.Length < StudioLayout.HeaderHitboxSetIndexOffset + 4)
        {
            return [];
        }

        int bones = BinaryPrimitives.ReadInt32LittleEndian(model[StudioLayout.HeaderBoneCountOffset..]);
        int boneIndex = BinaryPrimitives.ReadInt32LittleEndian(model[StudioLayout.HeaderBoneIndexOffset..]);
        int count = BinaryPrimitives.ReadInt32LittleEndian(model[StudioLayout.HeaderHitboxSetCountOffset..]);
        int index = BinaryPrimitives.ReadInt32LittleEndian(model[StudioLayout.HeaderHitboxSetIndexOffset..]);

        List<IReadOnlyList<StudioHitbox>> sets = [];

        for (int set = 0; set < count; set++)
        {
            int at = index + (set * StudioLayout.HitboxSetStride);

            if (at < 0 || at + StudioLayout.HitboxSetStride > model.Length)
            {
                break;
            }

            int boxes = BinaryPrimitives.ReadInt32LittleEndian(model[(at + StudioLayout.HitboxSetCountOffset)..]);
            int first = at + BinaryPrimitives.ReadInt32LittleEndian(model[(at + StudioLayout.HitboxSetIndexOffset)..]);

            List<StudioHitbox> read = [];

            for (int box = 0; box < boxes; box++)
            {
                int from = first + (box * StudioLayout.HitboxStride);

                if (from < 0 || from + StudioLayout.HitboxStride > model.Length)
                {
                    break;
                }

                int bone = BinaryPrimitives.ReadInt32LittleEndian(model[from..]);
                int contentsAt = boneIndex + (bone * StudioLayout.BoneStride) + StudioLayout.BoneContentsOffset;
                int contents = bone >= 0 && bone < bones && contentsAt >= 0 && contentsAt + 4 <= model.Length
                    ? BinaryPrimitives.ReadInt32LittleEndian(model[contentsAt..])
                    : 0;

                read.Add(new StudioHitbox(
                    bone,
                    BinaryPrimitives.ReadInt32LittleEndian(model[(from + 4)..]),
                    Vector(model, from + StudioLayout.HitboxMinOffset),
                    Vector(model, from + StudioLayout.HitboxMinOffset + 12),
                    contents)
                {
                    SurfaceProp = bone >= 0 && bone < bones ? SurfaceProp(model, boneIndex + (bone * StudioLayout.BoneStride)) : null,
                });
            }

            sets.Add(read);
        }

        return sets;
    }

    /// <summary>How far along a ray it gets before a hitbox stops it — <c>TraceToStudio</c>'s ray branch.</summary>
    /// <param name="set">The boxes.</param>
    /// <param name="bone">Each bone's world matrix, 3×4 in Valve's layout (translation in column 3).</param>
    /// <param name="start">`ray.m_Start`.</param>
    /// <param name="delta">`ray.m_Delta`.</param>
    /// <param name="mask">The trace's contents mask.</param>
    /// <returns>The fraction of the ray, or null when no box is hit.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static float? Trace(
        IReadOnlyList<StudioHitbox> set, Func<int, IReadOnlyList<float>> bone, Vector3 start, Vector3 delta, int mask) =>
        Hit(set, bone, start, delta, mask)?.Fraction;

    /// <summary>The same, with the hitbox struck and the side of it (`bone_setup.cpp:5320-5440`).</summary>
    /// <param name="set">The boxes.</param>
    /// <param name="bone">Each bone's world matrix, 3×4 in Valve's layout (translation in column 3).</param>
    /// <param name="start">`ray.m_Start`.</param>
    /// <param name="delta">`ray.m_Delta`.</param>
    /// <param name="mask">The trace's contents mask.</param>
    /// <param name="scale">`GetModelScale()`, which the bones carry.</param>
    /// <param name="origin">`GetRenderOrigin()`, the point the model is scaled about.</param>
    /// <returns>The hit, or null when no box is.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **A scaled model is tested unscaled** (`bone_setup.cpp:5348-5385`): its bones and the ray are brought down by the scale
    /// about its origin, because the box test's inverse expects a rotation. The fraction is the same; the plane is read off
    /// the bones as they are.
    /// </remarks>
    public static StudioHit? Hit(
        IReadOnlyList<StudioHitbox> set, Func<int, IReadOnlyList<float>> bone, Vector3 start, Vector3 delta, int mask,
        float scale = 1f, Vector3 origin = default)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(bone);

        bool scaled = MathF.Abs(scale - 1f) > MathF.BitIncrement(1f) - 1f && scale > 0f;
        float inverse = scaled ? 1f / scale : 1f;

        if (scaled)
        {
            start = ((start - origin) * inverse) + origin;
            delta *= inverse;
        }

        float fraction = 1f;
        StudioHit? hit = null;

        foreach (StudioHitbox box in set)
        {
            if ((box.Contents & mask) == 0)
            {
                continue;
            }

            IReadOnlyList<float> matrix = bone(box.Bone);

            if (Clip(start, delta, box, scaled ? Unscaled(matrix, inverse, origin) : matrix, ref fraction, out int side))
            {
                // Sides 0 to 2 are the box's minimum faces and 3 to 5 its maximum, each along its bone's axis.
                Vector3 axis = new(matrix[side % 3], matrix[4 + (side % 3)], matrix[8 + (side % 3)]);
                hit = new StudioHit(fraction, box, side < 3 ? -axis : axis);
            }
        }

        return hit;
    }

    /// <summary>A bone's matrix with the model's scale about an origin taken out.</summary>
    private static float[] Unscaled(IReadOnlyList<float> m, float inverse, Vector3 origin) =>
    [
        m[0] * inverse, m[1] * inverse, m[2] * inverse, ((m[3] - origin.X) * inverse) + origin.X,
        m[4] * inverse, m[5] * inverse, m[6] * inverse, ((m[7] - origin.Y) * inverse) + origin.Y,
        m[8] * inverse, m[9] * inverse, m[10] * inverse, ((m[11] - origin.Z) * inverse) + origin.Z,
    ];

    /// <summary>A bone's surface property's name, null where the file does not hold one.</summary>
    private static string? SurfaceProp(ReadOnlySpan<byte> model, int bone)
    {
        if (bone < 0 || bone + StudioLayout.BoneSurfacePropOffset + 4 > model.Length)
        {
            return null;
        }

        int offset = BinaryPrimitives.ReadInt32LittleEndian(model[(bone + StudioLayout.BoneSurfacePropOffset)..]);
        int at = offset > 0 && offset < model.Length - bone ? bone + offset : model.Length;
        int length = model[at..].IndexOf((byte)0);

        return length > 0 ? System.Text.Encoding.ASCII.GetString(model.Slice(at, length)) : null;
    }

    /// <summary>`ClipRayToHitbox` (`bone_setup.cpp:5153`): true when the ray, already shortened to <paramref name="fraction"/>, meets the box.</summary>
    private static bool Clip(Vector3 start, Vector3 delta, StudioHitbox box, IReadOnlyList<float> m, ref float fraction, out int side)
    {
        side = -1;

        // "scale by current t so hits shorten the ray and increase the likelihood of early outs"
        Vector3 half = delta * (0.5f * fraction);

        Vector3 centreLocal = (box.Min + box.Max) * 0.5f;
        Vector3 centre = Transform(centreLocal, m);
        Vector3 extents = box.Max - centreLocal;

        Vector3 segment = start + half - centre;
        Vector3 extent = default;
        Vector3 absolute = default;

        for (int j = 0; j < 3; j++)
        {
            float along = (half.X * m[j]) + (half.Y * m[4 + j]) + (half.Z * m[8 + j]);
            float coord = MathF.Abs((segment.X * m[j]) + (segment.Y * m[4 + j]) + (segment.Z * m[8 + j]));

            Set(ref extent, j, along);
            Set(ref absolute, j, MathF.Abs(along));

            if (coord > Get(extents, j) + MathF.Abs(along))
            {
                return false;
            }
        }

        Vector3 cross = Vector3.Cross(half, segment);

        if (Separated(cross, m, 0, (extents.Y * absolute.Z) + (extents.Z * absolute.Y)) ||
            Separated(cross, m, 1, (extents.X * absolute.Z) + (extents.Z * absolute.X)) ||
            Separated(cross, m, 2, (extents.X * absolute.Y) + (extents.Y * absolute.X)))
        {
            return false;
        }

        // Hit: the ray start into bone space, and the (pre-scaled) delta back to its full shortened length.
        Vector3 local = InverseTransform(start, m);

        if (!IntersectRayWithBox(local, extent * 2f, box.Min, box.Max, out float t, out side))
        {
            return false;
        }

        fraction *= t;

        return true;
    }

    /// <summary>One cross-axis test: `cextent > MAX( tmp, flProjEpsilon )`.</summary>
    private static bool Separated(Vector3 cross, IReadOnlyList<float> m, int column, float bound) =>
        MathF.Abs((cross.X * m[column]) + (cross.Y * m[4 + column]) + (cross.Z * m[8 + column])) >
        MathF.Max(bound, ProjectionEpsilon);

    /// <summary>
    /// `IntersectRayWithBox` (`collisionutils.cpp:1130`) with a tolerance of zero, as `ClipRayToHitbox` calls it, and the
    /// `CBaseTrace` overload's reading of the result (`:1208`): the entry fraction, or zero from inside.
    /// </summary>
    private static bool IntersectRayWithBox(Vector3 start, Vector3 delta, Vector3 mins, Vector3 maxs, out float fraction, out int side)
    {
        side = -1;
        float t1 = -1f;
        float t2 = 1f;
        bool startSolid = true;

        fraction = 1f;

        for (int i = 0; i < 6; i++)
        {
            float d1;
            float d2;

            if (i >= 3)
            {
                d1 = Get(start, i - 3) - Get(maxs, i - 3);
                d2 = d1 + Get(delta, i - 3);
            }
            else
            {
                d1 = -Get(start, i) + Get(mins, i);
                d2 = d1 - Get(delta, i);
            }

            if (d1 > 0 && d2 > 0)
            {
                return false;
            }

            if (d1 <= 0 && d2 <= 0)
            {
                continue;
            }

            if (d1 > 0)
            {
                startSolid = false;
            }

            if (d1 > d2)
            {
                float f = MathF.Max(d1, 0f) / (d1 - d2);

                if (f > t1)
                {
                    t1 = f;
                    side = i;
                }
            }
            else
            {
                t2 = MathF.Min(t2, d1 / (d1 - d2));
            }
        }

        if (!startSolid && !(t1 < t2 && t1 >= 0f))
        {
            return false;
        }

        if (t1 < t2 && t1 >= 0f)
        {
            fraction = t1;
            return true;
        }

        // Starting inside: `pTrace->fraction = 0`, with the plane (1, 0, 0) of type 0, which `ClipRayToHitbox` reads as side 3
        // (`collisionutils.cpp:1247`, `bone_setup.cpp:5242-5246`).
        side = 3;
        fraction = 0f;
        return true;
    }

    /// <summary>`VectorTransform`: bone space to world.</summary>
    private static Vector3 Transform(Vector3 v, IReadOnlyList<float> m) =>
        new(
            (v.X * m[0]) + (v.Y * m[1]) + (v.Z * m[2]) + m[3],
            (v.X * m[4]) + (v.Y * m[5]) + (v.Z * m[6]) + m[7],
            (v.X * m[8]) + (v.Y * m[9]) + (v.Z * m[10]) + m[11]);

    /// <summary>`VectorITransform`: world to bone space, the transpose of the rotation.</summary>
    private static Vector3 InverseTransform(Vector3 v, IReadOnlyList<float> m)
    {
        Vector3 d = v - new Vector3(m[3], m[7], m[11]);

        return new Vector3(
            (d.X * m[0]) + (d.Y * m[4]) + (d.Z * m[8]),
            (d.X * m[1]) + (d.Y * m[5]) + (d.Z * m[9]),
            (d.X * m[2]) + (d.Y * m[6]) + (d.Z * m[10]));
    }

    private static float Get(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static void Set(ref Vector3 v, int axis, float value)
    {
        switch (axis)
        {
            case 0: v.X = value; break;
            case 1: v.Y = value; break;
            default: v.Z = value; break;
        }
    }

    private static Vector3 Vector(ReadOnlySpan<byte> bytes, int at) =>
        new(
            BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[(at + 4)..]),
            BinaryPrimitives.ReadSingleLittleEndian(bytes[(at + 8)..]));
}
