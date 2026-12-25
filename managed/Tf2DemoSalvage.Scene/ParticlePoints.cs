using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>What an effect's maker sets on it each frame beside points 0 and 1: a flame's points, with what each carries (B1023).</summary>
/// <param name="Target">`SetControlPointIndex`: the point a new particle is given.</param>
/// <param name="Points">Each point's number, place, and velocity, radius, density and duration.</param>
public sealed record ParticlePoints(int Target, IReadOnlyList<(int Point, Vector3 At, CarriedPoint Carried)> Points)
{
    /// <summary>Sets them.</summary>
    /// <param name="effect">The effect.</param>
    internal void On(ParticleEffect effect)
    {
        foreach ((int point, Vector3 at, CarriedPoint carried) in Points)
        {
            // Point 0's place is the step's own.
            if (point != 0)
            {
                effect.SetControlPoint(point, ParticleControlPoint.Unoriented(at));
            }

            effect.Carry(point, carried);
        }

        effect.SetTargetPoint(Target);
    }
}
