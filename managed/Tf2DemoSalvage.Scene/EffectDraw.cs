using System;
using System.Numerics;

namespace Tf2DemoSalvage.Scene;

/// <summary>`random->RandomFloat` and `RandomInt` over one draw.</summary>
internal readonly struct EffectDraw(Func<float, float, float> random)
{
    public float Float(float least, float most) => random(least, most);

    /// <summary>`RandomInt`, inclusive of both ends.</summary>
    public int Int(int least, int most) =>
        Math.Min(most, least + (int)random(0f, most - least + 1));

    /// <summary>A vector each of whose components is `RandomFloat( −spread, spread )`.</summary>
    public Vector3 Spread(float spread) =>
        new(random(-spread, spread), random(-spread, spread), random(-spread, spread));
}
