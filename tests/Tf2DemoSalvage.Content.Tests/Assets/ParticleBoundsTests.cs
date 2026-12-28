using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// An effect's world box, which the leaf system files and collates it by (finding 84, D1): the particles' places with the definition's
/// `bounding_box_min` and `bounding_box_max` added, and none of their radius (`CParticleCollection::RecomputeBounds`, particles.obj `0xe52f0`, read in Ghidra; B1209);
/// an effect with no particles is its control point alone (particles_new.cpp:354-357).
/// </summary>
[TestFixture]
public sealed class ParticleBoundsTests
{
    [Test]
    public void Bounds_AParticle_IsItsPlaceAndTenUnitsRoundIt()
    {
        ParticleEffect effect = new(Once());
        effect.Step(Point(new Vector3(10f, 0f, 0f)), 1f / 66f);

        Vector3 at = effect.Particles.PositionOf(0);

        effect.Particles.RadiusOf(0).ShouldBe(4f, "the control: it has a radius, which the box leaves out");
        effect.Bounds().ShouldBe((at - new Vector3(10f), at + new Vector3(10f)));
    }

    [Test]
    public void Bounds_ADefinitionWithABoxOfItsOwn_TakesThat()
    {
        ParticleEffect effect = new(Once() with
        {
            Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["bounding_box_min"] = new(DmxAttributeType.Vector3, Vector: new Vector4(-1f, -2f, -3f, 0f)),
                ["bounding_box_max"] = new(DmxAttributeType.Vector3, Vector: new Vector4(4f, 5f, 6f, 0f)),
            },
        });
        effect.Step(Point(new Vector3(10f, 0f, 0f)), 1f / 66f);

        Vector3 at = effect.Particles.PositionOf(0);

        effect.Bounds().ShouldBe((at + new Vector3(-1f, -2f, -3f), at + new Vector3(4f, 5f, 6f)));
    }

    [Test]
    public void Bounds_NoParticles_IsTheControlPointAlone()
    {
        ParticleEffect effect = new(Once() with { Emitters = [] });
        effect.SetControlPoint(0, Point(new Vector3(5f, 6f, 7f)));

        effect.Bounds().ShouldBe((new Vector3(5f, 6f, 7f), new Vector3(5f, 6f, 7f)));
    }

    private static ParticleControlPoint Point(Vector3 at) => new(at, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    private static ParticleSystem Once() => new(
        Name: "test_once",
        Emitters:
        [
            new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["num_to_emit"] = new(DmxAttributeType.Whole, 1d),
            }),
        ],
        Initializers:
        [
            new ParticleFunction("Radius Random", "radius", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["radius_min"] = new(DmxAttributeType.Real, 4d),
                ["radius_max"] = new(DmxAttributeType.Real, 4d),
            }),
        ],
        Operators: [],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));
}
