using System.Numerics;

namespace Tf2DemoSalvage.Scene;

/// <summary>A box a view is asked to collate, and whose it is.</summary>
/// <param name="Min">The box's lower corner, in world space.</param>
/// <param name="Max">The box's upper corner, in world space.</param>
/// <param name="Renderable">
/// The entity it is the renderable of, whose leaves the leaf system keeps until the box changes (`m_hRender`, B1217); or -1 for a box asked for by
/// itself, linked anew each time.
/// </param>
public readonly record struct CollatedBox(Vector3 Min, Vector3 Max, int Renderable = -1)
{
    /// <summary>A box asked for by itself.</summary>
    /// <param name="box">The box.</param>
    public static implicit operator CollatedBox((Vector3 Min, Vector3 Max) box) => FromValueTuple(box);

    /// <summary>The box alone.</summary>
    /// <param name="box">The box and whose it is.</param>
    public static implicit operator (Vector3 Min, Vector3 Max)(CollatedBox box) => box.ToValueTuple();

    /// <summary>A box asked for by itself.</summary>
    /// <param name="box">The box.</param>
    /// <returns>It, no entity's.</returns>
    public static CollatedBox FromValueTuple((Vector3 Min, Vector3 Max) box) => new(box.Min, box.Max);

    /// <summary>The box alone.</summary>
    /// <returns>Its corners.</returns>
    public (Vector3 Min, Vector3 Max) ToValueTuple() => (Min, Max);
}
