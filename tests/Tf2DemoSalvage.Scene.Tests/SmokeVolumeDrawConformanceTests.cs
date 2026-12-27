using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What `C_FuncSmokeVolume` takes of the map (`c_func_smokevolume.cpp:603-629`) and draws of a puff (`:489-543`), to a view's quads (B990).</summary>
public sealed class SmokeVolumeDrawConformanceTests
{
    /// <summary>The cube of how near a wall is, for one nearer than a puff's radius of 40; none for one farther, and nothing from behind it.</summary>
    [TestCase(20f, 0.125f)]
    [TestCase(60f, 1f)]
    [TestCase(-5f, 0f)]
    public void Of_AWallBeside_FadesByTheCubeOfItsDistance(float away, float fade)
    {
        BspTrace Wall(Vector3 from, Vector3 to) =>
            to.X > from.X ? new BspTrace(0.5f, 0, (-1f, 0f, 0f), false, Distance: -(from.X + away)) : new BspTrace(1f, -1, default, false);

        SmokeCell cell = SmokeVolumeCells.Of(Volume(), static _ => new Vector3(1f, 0f, 0.25f), Wall).ShouldHaveSingleItem();

        cell.Fade.ShouldBe(fade, 0.0001f);
        (cell.Red, cell.Green, cell.Blue).ShouldBe(((byte)255, (byte)0, (byte)135), "as a texture stores it: 0.25 is 0.532 of 255");
    }

    /// <summary>Its color by the light, its alpha by the density of a half, the cell's fade and the depth from 10 to 30 units.</summary>
    [TestCase(-100f, 1f, 0.5f)]
    [TestCase(-15f, 1f, 0.25f)]
    [TestCase(-100f, 0.5f, 0.25f)]
    public void Volume_APuff_IsLitAndFaded(float eye, float fade, float alpha)
    {
        List<DetailSpriteVertex> corners = Drawn(eye, new SmokeCell(255, 128, 0, fade));

        corners.Count.ShouldBe(6);
        corners[0].Alpha.ShouldBe(alpha, 0.005f);
        corners[0].Red.ShouldBe(1f, 0.005f);
        corners[0].Green.ShouldBe(128f / 255f, 0.005f);
        corners[0].Blue.ShouldBe(0f);

        // Turned about its middle, a square of 40 each way has its corners 56.6 from it.
        corners.ShouldAllBe(static corner => System.MathF.Abs(new Vector3(corner.X - 5f, corner.Y - 5f, corner.Z - 5f).Length() - 56.57f) < 0.01f);
    }

    /// <summary>Nearer than 10 units, or behind a wall, it is not there.</summary>
    [TestCase(0f, 1f)]
    [TestCase(-100f, 0f)]
    public void Volume_TooNearOrWalledIn_IsNotDrawn(float eye, float fade) => Drawn(eye, new SmokeCell(255, 255, 255, fade)).ShouldBeEmpty();

    /// <summary>A map's stacks and volumes name their own materials; a stack with none has the server's.</summary>
    [Test]
    public void SmokeMaterials_OfAMap_AreItsStacksAndVolumes() =>
        ImpactEffects.SmokeMaterials(BspEntities.Parse(Encoding.UTF8.GetBytes("""
            { "classname" "env_smokestack" "SmokeMaterial" "particle/a.vmt" }
            { "classname" "env_smokestack" }
            { "classname" "func_smokevolume" "Material" "particle/b" }
            { "classname" "func_smokevolume" "Material" "particle/B.vmt" }
            { "classname" "info_target" "Material" "particle/c" }
            """))).ShouldBe(["particle/a", "particle/SmokeStack", "particle/b"]);

    private static List<DetailSpriteVertex> Drawn(float eye, SmokeCell cell)
    {
        List<DetailSpriteVertex> corners = [];

        ImpactDraw.Volume(Volume(), [cell], new Vector3(eye, 5f, 5f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, 1f, corners);
        return corners;
    }

    /// <summary>One white cell of 10 units at the map's origin, its puff 80 wide, at half density.</summary>
    private static ClientSmokeVolume Volume()
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSmokeVolume.ClassName);
        DecodedEntity made = new(42, 1, 3, EntityUpdateType.Enter,
        [
            Of(0, "m_Color1", PropertyValue.FromInt(-1), SendPropType.Int),
            Of(1, "m_Color2", PropertyValue.FromInt(-1), SendPropType.Int),
            Of(2, "m_ParticleDrawWidth", PropertyValue.FromFloat(80f), SendPropType.Float),
            Of(3, "m_ParticleSpacingDistance", PropertyValue.FromFloat(10f), SendPropType.Float),
            Of(4, "m_Density", PropertyValue.FromFloat(0.5f), SendPropType.Float),
            Of(5, "m_vecMaxs", PropertyValue.FromVector(10f, 10f, 10f), SendPropType.Vector, "DT_CollisionProperty"),
        ]);

        table.Apply(made);
        new ClientEntityPackets(list, _ => false).Apply([made], table, new ClientFrameClock(10f, 0.1f, 10f));
        list.ProcessOnDataChangedEvents(10f);

        ClientSmokeVolume volume = list.Get(42)!.SmokeVolume!;
        volume.Puffs.Count.ShouldBe(1, "the control: there is one");
        return volume;
    }

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSmokeVolume.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
