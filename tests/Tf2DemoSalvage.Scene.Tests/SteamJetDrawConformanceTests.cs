using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`C_SteamJet::RenderParticles` and `UpdateLightingRamp` (`c_steamjet.cpp:389-434`, `:465-523`), to a view's quads (B990).</summary>
public sealed class SteamJetDrawConformanceTests
{
    private static readonly Vector3[] White = [.. Enumerable.Repeat(Vector3.One, 5)];

    /// <summary>
    /// `sin( π · life / die )` of its alpha, and its size by the seconds it lived: 8 to 16 over a life of 4 seconds is 16 after one and 32 after three.
    /// </summary>
    [TestCase(1f, 0.7071f, 16f)]
    [TestCase(2f, 1f, 24f)]
    [TestCase(3f, 0.7071f, 32f)]
    public void Steam_ByItsAge_FadesAndGrowsByTheSecond(float age, float alpha, float half)
    {
        List<DetailSpriteVertex> corners = Drawn(Jet(age), White);

        corners.Count.ShouldBe(6);
        corners[0].Alpha.ShouldBe(alpha * 0.5f, 0.01f, "half of it is the entity's alpha");

        // The corner of a square of this half width, whichever way it is turned.
        Vector3.Distance(Place(corners[0]), Place(corners[2])).ShouldBe(2f * half * MathF.Sqrt(2f), 0.1f);
    }

    /// <summary>Its roll, as it is, is in radians: `RenderParticle_ColorSizeAngle` hands it to `SinCos` (`particle_util.h:325-328`); a heat wave has none.</summary>
    [TestCase(0)]
    [TestCase(1)]
    public void Steam_ByItsKind_IsTurnedOrUpright(int type)
    {
        ClientSteamJet jet = Jet(1f, type);
        float angle = type == 1 ? 0f : jet.Puffs[0].Roll;
        DetailSpriteVertex corner = Drawn(jet, White)[0];

        // Right is −Y.
        (corner.Y - jet.Puffs[0].Position.Y).ShouldBe(-(-MathF.Cos(angle) + MathF.Sin(angle)) * 16f, 0.02f);
        (corner.Z - jet.Puffs[0].Position.Z).ShouldBe((-MathF.Sin(angle) - MathF.Cos(angle)) * 16f, 0.02f);
        jet.Material.ShouldBe(type == 1 ? "sprites/heatwave" : "particle/particle_smokegrenade");
    }

    /// <summary>Hot air is as wide as the jet says and steam as the byte its puff kept: 700 to 600 after a second is 600, and 188 to 88 is 88 (`:419`, `:428`).</summary>
    [TestCase(0, 88f)]
    [TestCase(1, 600f)]
    public void Steam_OfMoreThanAByte_IsCutForSteamAlone(int type, float half)
    {
        List<DetailSpriteVertex> corners = Drawn(Jet(1f, type, (700f, 600f)), White);

        Vector3.Distance(Place(corners[0]), Place(corners[2])).ShouldBe(2f * half * MathF.Sqrt(2f), 0.5f);
    }

    /// <summary>A quarter of its life on it is the second of the five colors, and between two it is between.</summary>
    [TestCase(1f, 0.25f)]
    [TestCase(1.5f, 0.375f)]
    [TestCase(3f, 0.75f)]
    public void Steam_AlongTheJet_HasTheLightThere(float age, float red)
    {
        Vector3[] ramp = [.. Enumerable.Range(0, 5).Select(static at => new Vector3(at * 0.25f, 0f, 0f))];

        Drawn(Jet(age), ramp)[0].Red.ShouldBe(red, 0.005f);
    }

    /// <summary>Five places from the jet to its end; times the color, or plus it and no more than 1; then down to 1 at its most (`:488-522`).</summary>
    [Test]
    public void SteamColors_OfAPlainAndAnEmissiveJet_AreMultipliedOrAdded()
    {
        SteamRamp plain = new(Vector3.Zero, new Vector3(100f, 0f, 0f), new Vector3(1f, 0.5f, 0.25f), Emissive: false);
        List<float> asked = [];

        ImpactDraw.SteamColors(plain, at =>
        {
            asked.Add(at.X);
            return new Vector3(4f, 4f, 4f);
        }).ShouldAllBe(static color => color == new Vector3(1f, 0.5f, 0.25f), "4, 2, 1 by the 4");
        asked.ShouldBe([0f, 25f, 50f, 75f, 100f]);

        ImpactDraw.SteamColors(plain, static _ => new Vector3(0.5f))[0].ShouldBe(new Vector3(0.5f, 0.25f, 0.125f));
        ImpactDraw.SteamColors(plain with { Emissive = true }, static _ => new Vector3(0.5f))[0].ShouldBe(new Vector3(1f, 1f, 0.75f));
    }

    /// <summary>One that has just left, or lies behind the eye, is not drawn.</summary>
    [Test]
    public void Steam_NewOrBehindTheEye_IsNotDrawn()
    {
        Drawn(Jet(0f), White).ShouldBeEmpty();
        ImpactDraw.Steam(Jet(1f), White, new Vector3(500f, 0f, 0f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, _corners);
        _corners.ShouldBeEmpty();
    }

    private readonly List<DetailSpriteVertex> _corners = [];

    /// <summary>A jet is one renderable of its own box; out of the view's leaves it is none.</summary>
    [Test]
    public void Add_AJet_IsPlacedByItsBoxOrCulled()
    {
        ClientSteamJet jet = Jet(1f);
        Dictionary<string, ParticleMaterial> materials = new() { [ClientSteamJet.Steam] = ParticleMaterial.None };
        ImpactRenderables renderables = new();

        ParticleBatch batch = Added(static _ => true).ShouldHaveSingleItem();

        (batch.Placement!.Value.Place, batch.Placement.Value.Origin, batch.Corners.Count).ShouldBe((3, (100f, 0f, 0f), 6));
        Added(box => box == jet.Box).ShouldHaveSingleItem();
        Added(static _ => false).ShouldBeEmpty();
        renderables.Culled.ShouldBe(1);

        IReadOnlyList<ParticleBatch> Added(Func<(Vector3 Min, Vector3 Max), bool> sees)
        {
            renderables.Begin();
            renderables.Add(jet, White, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, sees, static _ => 3);
            return renderables.Batches(materials);
        }
    }

    private static Vector3 Place(DetailSpriteVertex corner) => new(corner.X, corner.Y, corner.Z);

    private static List<DetailSpriteVertex> Drawn(ClientSteamJet jet, IReadOnlyList<Vector3> colors)
    {
        List<DetailSpriteVertex> corners = [];

        jet.Puffs.Count.ShouldBe(1, "the control: there is one");
        ImpactDraw.Steam(jet, colors, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, corners);
        return corners;
    }

    /// <summary>A jet 100 units off, half transparent, whose one puff, of a speed near none, is this old.</summary>
    private static ClientSteamJet Jet(float age, int type = 0, (float Start, float End)? size = null)
    {
        (float start, float end) = size ?? (8f, 16f);
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSteamJet.ClassName);
        DecodedEntity made = new(41, 1, 3, EntityUpdateType.Enter,
        [
            Float(0, "m_Speed", 0.001f),
            Float(1, "m_JetLength", 0.004f),
            Float(2, "m_StartSize", start),
            Float(3, "m_EndSize", end),
            Float(4, "m_Rate", 0.01f),
            Float(5, "m_SpreadSpeed", 0f),
            Of(6, "m_nType", PropertyValue.FromInt(type), SendPropType.Int),
            Of(7, "m_clrRender", PropertyValue.FromInt(unchecked((int)0x80FFFFFF)), SendPropType.Int, "DT_BaseEntity"),
            Of(8, "m_vecOrigin", PropertyValue.FromVector(100f, 0f, 0f), SendPropType.Vector, "DT_BaseEntity"),
        ]);

        table.Apply(made);
        new ClientEntityPackets(list, _ => false, protocol: 24).Apply([made], table, new ClientFrameClock(10f, 0.1f, 10f));
        list.ProcessOnDataChangedEvents(10f);
        list.SimulateMapParticles(0f);

        for (float passed = 0f; passed < age - 0.01f; passed += 0.0625f)
        {
            list.SimulateMapParticles(0.0625f);
        }

        return list.Get(41)!.SteamJet!;
    }

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSteamJet.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
