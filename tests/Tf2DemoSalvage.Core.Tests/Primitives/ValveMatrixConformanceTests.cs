using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Primitives;

/// <summary><c>AngleMatrix</c> and <c>ConcatTransforms</c> as <c>mathlib_base.cpp</c> writes them (B936).</summary>
/// <remarks><c>MatrixAngles</c>' two branches are held by <c>RagdollVelocityConformanceTests</c> in Animation.Tests.</remarks>
public sealed class ValveMatrixConformanceTests
{
    private const float Close = 0.000001f;

    /// <summary>
    /// Each angle alone, so each column is told apart: yaw 90 turns forward to +Y, pitch 90 turns it to −Z (`m[2][0] =
    /// -sp`), and roll 90 turns left to +Z and up to −Y (`m[2][1] = sr*cp`, `m[1][2] = sp*crsy - srcy`).
    /// </summary>
    [TestCase(0f, 90f, 0f, 0, 0f)]
    [TestCase(0f, 90f, 0f, 4, 1f)]
    [TestCase(90f, 0f, 0f, 8, -1f)]
    [TestCase(0f, 0f, 90f, 9, 1f)]
    [TestCase(0f, 0f, 90f, 6, -1f)]
    public void AngleMatrix_OneAngleOfNinety_TurnsItsColumns(float pitch, float yaw, float roll, int cell, float expected)
    {
        Span<float> matrix = stackalloc float[ValveMatrix.Length];

        ValveMatrix.AngleMatrix(pitch, yaw, roll, matrix);

        matrix[cell].ShouldBe(expected, Close);
        (matrix[3], matrix[7], matrix[11]).ShouldBe((0f, 0f, 0f));
    }

    /// <summary>
    /// The shipped SIMD form adds `mul0 + (mul1 + mul2)` (`mathlib_base.cpp:686`), not left to right: with products of
    /// 100 000 000, −100 000 000 and 1, the engine's order loses the 1 inside the bracket and answers 0, where left to
    /// right answers 1.
    /// </summary>
    [Test]
    public void ConcatTransforms_ThreeProductsThatCancel_AddTheLastTwoFirst()
    {
        float[] parent = [1f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f];
        float[] child = [1e8f, 0f, 0f, 0f, -1e8f, 0f, 0f, 0f, 1f, 0f, 0f, 0f];
        float[] result = new float[ValveMatrix.Length];

        ValveMatrix.ConcatTransforms(parent, child, result);

        result[0].ShouldBe(0f);
    }

    /// <summary>
    /// The translation is added as the parent's row masked to its last lane (`:706-712`), so the rotation lanes take
    /// `+ 0.0f`, which turns a sum of three −0 products into +0, and the last lane takes the parent's translation, 5, plus
    /// the child's carried through the parent's rotation, −2.
    /// </summary>
    [Test]
    public void ConcatTransforms_ANegativeZeroSum_LeavesPositiveZeroAndAddsTheTranslation()
    {
        float[] parent = [-1f, -1f, -1f, 5f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f];
        float[] child = [0f, 0f, 0f, 2f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f];
        float[] result = new float[ValveMatrix.Length];

        ValveMatrix.ConcatTransforms(parent, child, result);

        (BitConverter.SingleToInt32Bits(result[0]), result[3]).ShouldBe((0, 3f));
    }
}
