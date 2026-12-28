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

    /// <remarks>
    /// The box is the one the collection keeps, −20 to 55 here, its ends included, and no particle's radius is asked: at 55 the camera is inside, and what is
    /// behind it is dropped; at 56 it is outside, and nothing is.
    /// </remarks>
    [TestCase(0f, new[] { 50f })]
    [TestCase(55f, new float[0])]
    [TestCase(56f, new[] { -10f, 50f })]
    public void Build_ACameraInsideTheCollectionsBox_DrawsNoneBehindIt(float camera, float[] drawn)
    {
        ParticleStore particles = At(-10f, 50f);
        particles.Bounds = (new Vector3(-20f, -1f, -1f), new Vector3(55f, 1f, 1f));

        Drawn(particles, camera, sorted: true).ShouldBe(drawn);
    }

    /// <summary>The definition's own say, by both renderers that ask: "Sort particles", 1 by default.</summary>
    [TestCase(null, true)]
    [TestCase(0d, false)]
    public void Build_AnEffect_SortsAsItsDefinitionSays(double? stated, bool sorted)
    {
        Dictionary<string, DmxValue> parameters = new(System.StringComparer.Ordinal);

        if (stated is { } says)
        {
            parameters["Sort particles"] = new DmxValue(DmxAttributeType.Boolean, says);
        }

        ParticleSystem system = new(
            Name: "spread",
            Emitters: [Function("emit_instantaneously", ("num_to_emit", 40d))],
            Initializers:
            [
                Function("Lifetime Random", ("lifetime_min", 10d), ("lifetime_max", 10d)),
                Function("Position Within Sphere Random", ("distance_min", 1d), ("distance_max", 100d)),
            ],
            Operators: [],
            Renderers: [Function("render_animated_sprites")],
            Children: [],
            Parameters: parameters);
        Dictionary<string, ParticleMaterial> materials = new(System.StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(system)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };
        ParticleEffects effects = new();
        ParticleBurst burst = new(1, system, new ParticleControlPoint(new Vector3(500f, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);
        effects.Bursts([burst], 0.015f, null, 101);

        IReadOnlyList<DetailSpriteVertex> corners = effects.Build(Vector3.Zero, -Vector3.UnitY, Vector3.UnitZ, materials).ShouldHaveSingleItem().Corners;
        List<float> away = [.. corners.Chunk(ParticleSprites.CornersPerParticle).Select(static card =>
            new Vector3(card.Average(static one => one.X), card.Average(static one => one.Y), card.Average(static one => one.Z)).Length())];

        away.Count.ShouldBe(40);
        away.SequenceEqual(away.OrderByDescending(static one => one)).ShouldBe(sorted);

        static ParticleFunction Function(string named, params (string Name, double Value)[] numbers) => new(
            named, named, numbers.ToDictionary(static one => one.Name, static one => new DmxValue(DmxAttributeType.Real, one.Value), System.StringComparer.Ordinal));
    }

    /// <remarks>The world's origin is inside these, with one behind it: it is nobody's eye.</remarks>
    [Test]
    public void Build_WithNoEye_DrawsThemAllUnsorted()
    {
        List<DetailSpriteVertex> corners = [];
        ParticleSprites.Build(At(-10f, 200f, 50f), -Vector3.UnitY, Vector3.UnitZ, corners, [], 0f, false, false);

        corners.Where(static (_, at) => at % ParticleSprites.CornersPerParticle == 0).Select(static corner => corner.X).ShouldBe([50f, 200f, -10f]);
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
