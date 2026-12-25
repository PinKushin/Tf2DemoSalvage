using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The order a collection's particles are drawn in (B1023): `CParticleCollection::GetRenderList`, read out of `particles.lib` x64.</summary>
/// <remarks>
/// <code>
/// key = |XYZ − camera|², sorted ascending by a renderer that asks and a definition whose "Sort particles" is not 0;  read from its end
/// camera inside the collection's box:  a particle whose centre is behind it has no alpha
/// </code>
/// The camera looks along +x, with y to its left; every card is one unit wide, so a card's x is its particle's.
/// </remarks>
public sealed class ParticleDrawOrderConformanceTests
{
    private static ParticleStore At(params float[] along)
    {
        ParticleStore particles = new();

        foreach (float x in along)
        {
            particles.Add(new Vector3(x, 0f, 0f), lives: 10f);
        }

        return particles;
    }

    private static IEnumerable<float> Drawn(ParticleStore particles, float camera, bool sorted)
    {
        List<DetailSpriteVertex> corners = [];
        ParticleSprites.Build(
            particles, -Vector3.UnitY, Vector3.UnitZ, corners, [], 0f, false, false, eye: new Vector3(camera, 0f, 0f), sorted: sorted);

        return corners.Where(static (_, at) => at % ParticleSprites.CornersPerParticle == 0).Select(static corner => corner.X);
    }

    [Test]
    public void Build_SortedCards_AreDrawnFarthestFirst() =>
        Drawn(At(50f, 200f, 100f), camera: 0f, sorted: true).ShouldBe([200f, 100f, 50f]);

    [Test]
    public void Build_SortedCardsSeenFromTheOtherEnd_TurnRound() =>
        Drawn(At(50f, 200f, 100f), camera: 300f, sorted: true).ShouldBe([50f, 100f, 200f]);

    [Test]
    public void Build_UnsortedCards_AreDrawnLastMadeFirst() =>
        Drawn(At(50f, 200f, 100f), camera: 0f, sorted: false).ShouldBe([100f, 200f, 50f]);

    /// <remarks>At −20 the camera is outside the box, whose nearest end is −11, and nothing is dropped; at 0 it is inside, and what is behind is.</remarks>
    [Test]
    public void Build_ACameraInsideTheCollection_DrawsNoneBehindIt()
    {
        Drawn(At(-10f, 50f), camera: 0f, sorted: true).ShouldBe([50f]);
        Drawn(At(-10f, 50f), camera: 60f, sorted: true).ShouldBe([-10f, 50f], "behind it, and outside");
    }

    [Test]
    public void Build_SortedTrails_AreDrawnFarthestFirst()
    {
        ParticleStore particles = At(50f, 200f, 100f);

        for (int index = 0; index < particles.Count; index++)
        {
            particles.Move(index, particles.PositionOf(index), particles.PositionOf(index) - Vector3.UnitY);
            particles.Stretch(index, 1f);
        }

        particles.Tick(0.1f);
        List<DetailSpriteVertex> corners = [];
        ParticleSpriteTrails.Build(particles, Vector3.Zero, corners, [], 0f, 0f, 2000f, 0f, Vector3.UnitX);

        corners.Where(static (_, at) => at % 6 == 0).Select(static corner => corner.X).ShouldBe([200f, 100f, 50f]);
    }
}
