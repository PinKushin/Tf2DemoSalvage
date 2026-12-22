using System;

namespace Tf2DemoSalvage.Core.Primitives;

/// <summary>
/// Valve's <c>matrix3x4_t</c> arithmetic from <c>mathlib_base.cpp</c>: <c>AngleMatrix</c>, <c>ConcatTransforms</c> and
/// <c>MatrixAngles</c>, on twelve floats row major with the translation in column three.
/// </summary>
/// <remarks>
/// One copy for every assembly. The host's eye angles (B936), a placed prop and a bone all compose through the same
/// three functions in the engine, so each has one transcription here rather than one per caller.
/// </remarks>
public static class ValveMatrix
{
    /// <summary>A <c>matrix3x4_t</c>'s length.</summary>
    public const int Length = 12;

    /// <summary><c>MatrixAngles</c>' gimbal test, <c>xyDist &gt; 0.001f</c>.</summary>
    private const float GimbalLimit = 0.001f;

    /// <summary>
    /// <c>AngleMatrix( const QAngle&amp;, matrix3x4_t&amp; )</c> (<c>mathlib_base.cpp:1194-1238</c>): the rotation, translation zero.
    /// </summary>
    /// <param name="pitch">Degrees about the side axis.</param>
    /// <param name="yaw">Degrees about the vertical axis.</param>
    /// <param name="roll">Degrees about the forward axis.</param>
    /// <param name="matrix">Twelve floats, written.</param>
    /// <remarks>
    /// <code>
    ///   m[0][0] = cp*cy;  m[1][0] = cp*sy;  m[2][0] = -sp;
    ///   crcy = cr*cy; crsy = cr*sy; srcy = sr*cy; srsy = sr*sy;
    ///   m[0][1] = sp*srcy-crsy;  m[1][1] = sp*srsy+crcy;  m[2][1] = sr*cp;
    ///   m[0][2] = sp*crcy+srsy;  m[1][2] = sp*crsy-srcy;  m[2][2] = cr*cp;
    /// </code>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="matrix"/> is shorter than twelve floats.</exception>
    public static void AngleMatrix(float pitch, float yaw, float roll, Span<float> matrix)
    {
        if (matrix.Length < Length)
        {
            throw new ArgumentException("a matrix3x4_t is twelve floats", nameof(matrix));
        }

        (float sy, float cy) = MathF.SinCos(Radians(yaw));
        (float sp, float cp) = MathF.SinCos(Radians(pitch));
        (float sr, float cr) = MathF.SinCos(Radians(roll));

        float crcy = cr * cy;
        float crsy = cr * sy;
        float srcy = sr * cy;
        float srsy = sr * sy;

        matrix[0] = cp * cy; matrix[1] = (sp * srcy) - crsy; matrix[2] = (sp * crcy) + srsy; matrix[3] = 0f;
        matrix[4] = cp * sy; matrix[5] = (sp * srsy) + crcy; matrix[6] = (sp * crsy) - srcy; matrix[7] = 0f;
        matrix[8] = -sp; matrix[9] = sr * cp; matrix[10] = cr * cp; matrix[11] = 0f;
    }

    /// <summary>
    /// <c>ConcatTransforms</c> (<c>mathlib_base.cpp:657-718</c>): <paramref name="parent"/> ∘ <paramref name="child"/>, the
    /// rotations multiplied and the child's translation carried through the parent's rotation before the parent's own is added.
    /// </summary>
    /// <param name="parent">The first matrix, <c>in1</c>.</param>
    /// <param name="child">The second, <c>in2</c>, expressed in the first's space.</param>
    /// <param name="result">Twelve floats, written; may not alias either input.</param>
    /// <exception cref="ArgumentException">Any span is shorter than twelve floats.</exception>
    public static void ConcatTransforms(ReadOnlySpan<float> parent, ReadOnlySpan<float> child, Span<float> result)
    {
        if (parent.Length < Length || child.Length < Length || result.Length < Length)
        {
            throw new ArgumentException("a matrix3x4_t is twelve floats");
        }

        // The shipped SIMD form (`:669-712`): `mul0 + (mul1 + mul2)` per lane, then the row masked to its translation added
        // to every lane, so columns 0-2 take `+ 0.0f`, which turns a -0 into +0.
        for (int row = 0; row < 3; row++)
        {
            float a0 = parent[(row * 4) + 0];
            float a1 = parent[(row * 4) + 1];
            float a2 = parent[(row * 4) + 2];
            for (int column = 0; column < 4; column++)
            {
                float translation = column == 3 ? parent[(row * 4) + 3] : 0f;
                result[(row * 4) + column] =
                    ((a0 * child[column]) + ((a1 * child[4 + column]) + (a2 * child[8 + column]))) + translation;
            }
        }
    }

    /// <summary><c>MatrixAngles( const matrix3x4_t&amp;, QAngle&amp; )</c> (<c>mathlib_base.cpp:208</c>), both branches.</summary>
    /// <param name="matrix">Twelve floats.</param>
    /// <returns>Pitch, yaw and roll, in degrees.</returns>
    /// <exception cref="ArgumentException"><paramref name="matrix"/> is shorter than twelve floats.</exception>
    /// <remarks>
    /// <code>
    ///   forward = ( m[0][0], m[1][0], m[2][0] );  left = ( m[0][1], m[1][1], m[2][1] );
    ///   xyDist  = sqrt( forward.x^2 + forward.y^2 );
    ///   if ( xyDist &gt; 0.001f ) {
    ///       yaw = atan2( forward.y, forward.x ); pitch = atan2( -forward.z, xyDist );
    ///       roll = atan2( left.z, up.z );
    ///   } else {                       // forward is mostly Z, gimbal lock
    ///       yaw = atan2( -left.x, left.y ); pitch = atan2( -forward.z, xyDist ); roll = 0;
    ///   }
    /// </code>
    ///
    /// **The second branch is not an edge case to skip.** It DISCARDS roll and re-reads yaw from a
    /// different column, so for a matrix pointing at the sky it returns a different answer from the
    /// general formula rather than a slightly worse one. On a ragdoll that bone is a spine.
    ///
    /// The <c>QAngle</c> overload, not the <c>Quaternion</c> one (<c>StudioBones.ToQuaternion</c>):
    /// <c>CalcBoneDerivatives</c> takes this one and converts back through <c>StudioBones.FromAngles</c>, a lossy round
    /// trip reproduced because it is lossy exactly where the second branch exists.
    /// </remarks>
    public static (float Pitch, float Yaw, float Roll) MatrixAngles(ReadOnlySpan<float> matrix)
    {
        if (matrix.Length < Length)
        {
            throw new ArgumentException("a matrix3x4_t is twelve floats", nameof(matrix));
        }

        // Valve reads COLUMNS: forward is column 0, left is column 1, and only `up.z` is needed.
        float forwardX = matrix[0];
        float forwardY = matrix[4];
        float forwardZ = matrix[8];
        float leftX = matrix[1];
        float leftY = matrix[5];
        float leftZ = matrix[9];
        float upZ = matrix[10];

        float xyDist = MathF.Sqrt((forwardX * forwardX) + (forwardY * forwardY));

        float pitch = Degrees(MathF.Atan2(-forwardZ, xyDist));

        return xyDist > GimbalLimit
            ? (pitch, Degrees(MathF.Atan2(forwardY, forwardX)), Degrees(MathF.Atan2(leftZ, upZ)))
            : (pitch, Degrees(MathF.Atan2(-leftX, leftY)), 0f);
    }

    private static float Radians(float degrees) => degrees * (MathF.PI / 180f);

    private static float Degrees(float radians) => radians * (180f / MathF.PI);
}
