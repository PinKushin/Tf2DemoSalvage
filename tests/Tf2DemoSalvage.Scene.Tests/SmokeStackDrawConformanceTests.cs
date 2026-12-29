using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`C_SmokeStack::RenderParticles` (`c_smokestack.cpp:396-424`) and `CParticleSphereRenderer` (`particlesphererenderer.h:90-190`), to a view's quads (B990).</summary>
public sealed class SmokeStackDrawConformanceTests
{
    /// <summary>A quarter and three quarters through its life of 4 seconds: half its alpha and, past the middle, that squared; its size from 8 to 16.</summary>
    [TestCase(1f, 0.5f, 10f)]
    [TestCase(3f, 0.25f, 14f)]
    public void Smoke_ByItsAge_FadesAndGrows(float age, float alpha, float half)
    {
        List<DetailSpriteVertex> corners = Drawn(Stack(age), sphere: false);

        corners.Count.ShouldBe(6);
        corners[0].Alpha.ShouldBe(alpha, 0.01f);
        (corners.Max(static corner => corner.Y) - corners.Min(static corner => corner.Y)).ShouldBe(half * 2f, 0.05f);
        (corners[0].Red, corners[0].Green, corners[0].Blue).ShouldBe((0.2f, 0.4f, 0f));
    }

    /// <summary>`AddLightColor`: both lights by the distance squared where the shader is not ParticleSphere, the ambient alone where it is; and `ClampColor`.</summary>
    [TestCase(false, 5000f, 0.7f, 0.9f)]
    [TestCase(true, 5000f, 0.2f, 0.4f)]
    [TestCase(false, 30000f, 1f, 1f)]
    public void Smoke_LitFromTheEye_AddsWhatTheShaderDoesNot(bool sphere, float intensity, float red, float green)
    {
        DetailSpriteVertex corner = Drawn(Stack(1f, intensity), sphere)[0];

        corner.Red.ShouldBe(red, 0.1f);
        corner.Green.ShouldBe(green, 0.1f);
    }

    /// <summary>
    /// `particlesphere_vs20.fxc:92-131`: a light at the eye is straight out of the normal map, `( 0.5, 0.5, 1 )`, its color by its intensity over the
    /// distance squared, and never more than its color.
    /// </summary>
    [TestCase(5000f, 0.5f, 0.25f)]
    [TestCase(90000f, 1f, 0.5f)]
    public void OnSphere_ALightAtTheEye_ComesStraightAndFallsBySquare(float intensity, float red, float green)
    {
        DetailSpriteVertex lit = ImpactDraw.OnSphere(
            new DetailSpriteVertex(100f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f),
            new ParticleLight(Vector3.Zero, new Vector3(1f, 0.5f, 0f), intensity),
            Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

        lit.NextU.ShouldBe(0.5f, 0.01f);
        lit.NextV.ShouldBe(0.5f, 0.01f);
        lit.Blend.ShouldBe(1f, 0.01f);
        (lit.SecondU, lit.SecondV, lit.SecondNextU).ShouldSatisfyAllConditions(
            light => light.SecondU.ShouldBe(red, 0.001f),
            light => light.SecondV.ShouldBe(green, 0.001f),
            light => light.SecondNextU.ShouldBe(0f));
    }

    /// <summary>One to the right of the puff is to the right in the map, one above it above; none adds nothing.</summary>
    [Test]
    public void OnSphere_ALightBeside_IsBesideInTheMap()
    {
        DetailSpriteVertex At(Vector3 place, float intensity) => ImpactDraw.OnSphere(
            new DetailSpriteVertex(100f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f),
            new ParticleLight(place, Vector3.One, intensity), Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

        At(new Vector3(100f, -50f, 0f), 1f).NextU.ShouldBe(1f, 0.01f);
        At(new Vector3(100f, 0f, 50f), 1f).NextV.ShouldBe(1f, 0.01f);
        At(new Vector3(100f, 0f, 50f), 0f).SecondU.ShouldBe(0f);
    }

    /// <summary>A stack is one renderable of its puffs' own box, by the material the server named; out of the view's leaves it is none.</summary>
    [Test]
    public void Add_AStack_IsPlacedByItsPuffsOrCulled()
    {
        ClientSmokeStackEntity stack = Stack(1f);
        Dictionary<string, ParticleMaterial> materials = new() { ["particle/torch"] = ParticleMaterial.None };
        ImpactRenderables renderables = new();

        ParticleBatch batch = Added(static _ => true).ShouldHaveSingleItem();

        TranslucentPlacement placement = batch.Placement!.Value;
        (placement.Place, placement.Origin, batch.Corners.Count).ShouldBe((3, (100f, 0f, 0f), 6));
        placement.Centre.X.ShouldBe(stack.Puffs[0].Position.X);
        Added(static _ => false).ShouldBeEmpty();
        renderables.Culled.ShouldBe(1);

        IReadOnlyList<ParticleBatch> Added(System.Func<(Vector3 Min, Vector3 Max), bool> sees)
        {
            renderables.Begin();
            renderables.Add(stack, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, sees, static _ => 3, sphere: false);
            return renderables.Batches(materials);
        }
    }

    private static List<DetailSpriteVertex> Drawn(ClientSmokeStackEntity stack, bool sphere)
    {
        List<DetailSpriteVertex> corners = [];

        stack.Puffs.Count.ShouldBe(1, "the control: there is one");
        ImpactDraw.Smoke(stack, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, sphere, corners);
        return corners;
    }

    /// <summary>A stack 100 units off whose one puff, of a speed near none, is this old; a directional light of this intensity at the eye.</summary>
    private static ClientSmokeStackEntity Stack(float age, float intensity = 0f)
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSmokeStackEntity.ClassName);
        DecodedEntity made = new(41, 1, 3, EntityUpdateType.Enter,
        [
            Float(0, "m_Speed", 0.001f),
            Float(1, "m_JetLength", 0.004f),
            Float(2, "m_StartSize", 8f),
            Float(3, "m_EndSize", 16f),
            Float(4, "m_Rate", 0.01f),
            Of(5, "m_bEmit", PropertyValue.FromInt(1), SendPropType.Int),
            Of(6, "m_DirLight.m_vColor", PropertyValue.FromVector(1f, 1f, 1f), SendPropType.Vector),
            Float(7, "m_DirLight.m_flIntensity", intensity),
            Of(8, "m_clrRender", PropertyValue.FromInt(unchecked((int)0xFF006633)), SendPropType.Int, "DT_BaseEntity"),
            Of(9, "m_vecOrigin", PropertyValue.FromVector(100f, 0f, 0f), SendPropType.Vector, "DT_BaseEntity"),
            Of(10, "m_iMaterialModel", PropertyValue.FromInt(10), SendPropType.Int),
        ]);
        ModelPrecache models = new();

        models.Replace([new StringTableEntry(9, "particle/torch.vmt", [])]);
        table.Apply(made);
        new ClientEntityPackets(list, _ => false, models: models, protocol: 24).Apply([made], table, new ClientFrameClock(10f, 0.1f, 10f));
        list.ProcessOnDataChangedEvents(10f);
        list.SimulateMapParticles(0f);

        for (float passed = 0f; passed < age - 0.01f; passed += 0.0625f)
        {
            list.SimulateMapParticles(0.0625f);
        }

        return list.Get(41)!.SmokeStack!;
    }

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSmokeStackEntity.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
