using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CDustEffect::RenderParticles` (`c_func_dust.cpp:44-86`) from a volume's motes to a view's quads (B990).</summary>
public sealed class MapDustDrawConformanceTests
{
    private const int On = 1, ScaleMotes = 2, Frozen = 4;

    /// <summary>
    /// A frozen mote 100 units off, seen to 400: its alpha the color's 200 by a quarter off, its size 4 each way in the view's plane, or its 4 ten
    /// thousandths by the depth where the volume scales its motes.
    /// </summary>
    [TestCase(On | Frozen, 4f)]
    [TestCase(On | Frozen | ScaleMotes, 0.04f)]
    public void Dust_AFrozenMote_FadesByDepthAlone(int flags, float half)
    {
        List<DetailSpriteVertex> corners = Drawn(flags, 400, new Vector3(100f, 10f, 20f));

        corners.Count.ShouldBe(6);
        corners[0].Alpha.ShouldBe(150f / 255f, 0.0001f);
        (corners[0].Red, corners[0].Green, corners[0].Blue).ShouldBe((1f, 128f / 255f, 0f));
        (corners.Max(static corner => corner.Y) - 10f).ShouldBe(half, 0.0001f);
        (corners.Max(static corner => corner.Z) - 20f).ShouldBe(half, 0.0001f);
        corners.Select(static corner => corner.X).Distinct().ShouldBe([100f]);
    }

    /// <summary>Deeper than `m_DistMax`, behind the eye, or a mote not yet lit: nothing.</summary>
    [TestCase(On | Frozen, 99)]
    [TestCase(On, 400)]
    public void Dust_TooDeepOrJustMade_IsNotDrawn(int flags, int distMax) =>
        Drawn(flags, distMax, new Vector3(100f, 0f, 0f)).ShouldBeEmpty();

    /// <summary>The control's twin: behind the eye.</summary>
    [Test]
    public void Dust_BehindTheEye_IsNotDrawn() => Drawn(On | Frozen, 400, new Vector3(-100f, 0f, 0f)).ShouldBeEmpty();

    /// <summary>A volume is a translucent renderable of its own box (`particlemgr.cpp:220`), and none where the view collates it not.</summary>
    [Test]
    public void Add_AVolume_IsPlacedByItsBoxOrCulled()
    {
        ClientFuncDust dust = Dust(On | Frozen, 400, new Vector3(100f, 10f, 20f));
        Dictionary<string, ParticleMaterial> materials = new() { [ClientFuncDust.Material] = new ParticleMaterial(null, [], SpriteBlend.Translucent) };
        ImpactRenderables renderables = new();

        renderables.Begin();
        renderables.Add(dust, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, static _ => 1f, null, static _ => 3);

        ParticleBatch batch = renderables.Batches(materials).ShouldHaveSingleItem();
        TranslucentPlacement placement = batch.Placement!.Value;
        (placement.Place, placement.Centre).ShouldBe((3, (100f, 10f, 20f)));

        renderables.Begin();
        renderables.Add(dust, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, static _ => 1f, static _ => false, static _ => 3);
        renderables.Batches(materials).ShouldBeEmpty();
        renderables.Culled.ShouldBe(1);
    }

    private static List<DetailSpriteVertex> Drawn(int flags, int distMax, Vector3 at)
    {
        List<DetailSpriteVertex> corners = [];
        ClientFuncDust dust = Dust(flags, distMax, at);

        dust.Motes.Count.ShouldBe(1, "the control: there is one");
        ImpactDraw.Dust(dust, Vector3.Zero, Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, 1f, corners);
        return corners;
    }

    /// <summary>A volume of no size at a place, so its one mote is there, 4 in size, or 4 ten thousandths where they scale.</summary>
    private static ClientFuncDust Dust(int flags, int distMax, Vector3 at)
    {
        ClientEntityList list = new(_ => true) { SolidInModel = static (_, _) => true };
        ModelPrecache models = new();
        models.Replace([new StringTableEntry(9, "*3", [])]);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientFuncDust.ClassName);
        PropertyValue place = PropertyValue.FromVector(at.X, at.Y, at.Z);
        DecodedEntity volume = new(40, 1, 3, EntityUpdateType.Enter,
        [
            Of(0, "m_Color", PropertyValue.FromInt(unchecked((int)0xC80080FF)), SendPropType.Int),
            Of(1, "m_SpawnRate", PropertyValue.FromInt(1), SendPropType.Int),
            Of(2, "m_DistMax", PropertyValue.FromInt(distMax), SendPropType.Int),
            Of(3, "m_DustFlags", PropertyValue.FromInt(flags), SendPropType.Int),
            Of(4, "m_LifetimeMin", PropertyValue.FromInt(4), SendPropType.Int),
            Of(5, "m_LifetimeMax", PropertyValue.FromInt(4), SendPropType.Int),
            Of(6, "m_nModelIndex", PropertyValue.FromInt(9), SendPropType.Int),
            Of(7, "m_flSizeMin", PropertyValue.FromFloat(4f), SendPropType.Float),
            Of(8, "m_flSizeMax", PropertyValue.FromFloat(4f), SendPropType.Float),
            Of(9, "m_vecMins", place, SendPropType.Vector, "DT_CollisionProperty"),
            Of(10, "m_vecMaxs", place, SendPropType.Vector, "DT_CollisionProperty"),
        ]);

        table.Apply(volume);
        new ClientEntityPackets(list, _ => false, models: models, protocol: 24).Apply([volume], table, new ClientFrameClock(10f, 0.1f, 10f));
        list.ProcessOnDataChangedEvents(10f);
        list.PerformThinkFunctions(10f, 0.015f);

        return list.Get(40)!.Dust.ShouldNotBeNull();
    }

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientFuncDust.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
