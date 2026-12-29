using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Content.Tests.Assets;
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

    /// <summary>
    /// A material's own `$alpha` weighs each puff, whoever loaded it: `particle/particle_smokegrenade` states .27, and is a particle system's
    /// too, whose loading left it at one, so 2fort's smoke was four times as thick (measured beside TF2).
    /// </summary>
    [TestCase("\"UnlitGeneric\" { \"srgb?$alpha\" \".27\" }", 0.27f)]
    [TestCase("\"UnlitGeneric\" { \"$alpha\" \".5\" }", 0.5f)]
    [TestCase("\"UnlitGeneric\" { }", 1f)]
    public void ParticleMaterialOf_AMaterialsAlpha_IsAsItStates(string vmt, float alpha) =>
        ParticleMaterial.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(vmt)), null, [], SpriteBlend.Translucent).Alpha.ShouldBe(alpha);

    /// <summary>
    /// `GammaToLinear( v.vColor.rgb )` for each corner's own color (`vertexlit_and_unlit_generic_vs20.fxc:238`), though the power is worked out once
    /// for a run of one color: another in between, the first again, and white, which is where it starts.
    /// </summary>
    [Test]
    public void ToShader_CornersOfSeveralColors_EachTakeTheirOwn()
    {
        ParticleMaterial material = ParticleMaterial.Of(
            VmtMaterial.Parse("\"UnlitGeneric\" { \"$vertexcolor\" \"1\" \"$vertexalpha\" \"1\" }"u8.ToArray()), null, [], SpriteBlend.Translucent);
        float[] reds = [1f, 0.5f, 0.5f, 0.25f, 0.5f];
        List<DetailSpriteVertex> corners = [.. reds.Select(static red => new DetailSpriteVertex(0f, 0f, 0f, 0f, 0f, red, 1f, 0f, 0.5f, 0f, 0f, 0f))];

        material.ToShader(corners);

        corners.Select(static corner => corner.Red).ShouldBe([1f, 0.21764f, 0.21764f, 0.04737f, 0.21764f], 0.0001);
        corners.Select(static corner => (corner.Green, corner.Blue, corner.Alpha)).Distinct().ShouldBe([(1f, 0f, 0.5f)]);
    }

    /// <summary>
    /// `g_DiffuseModulation.a`, which is `$alpha`, weighs an `UnlitGeneric` with `$vertexalpha` or without it (`vertexlit_and_unlit_generic_ps2x.fxc:374-377`,
    /// `:419`), a particle system's too (B1105). `SpriteCard` reads none.
    /// </summary>
    [TestCase("\"UnlitGeneric\" { \"$vertexalpha\" \"1\" \"$alpha\" \".5\" }", 0.4f)]
    [TestCase("\"UnlitGeneric\" { \"$alpha\" \".5\" }", 0.5f)]
    [TestCase("\"UnlitGeneric\" { \"$vertexalpha\" \"1\" }", 0.8f)]
    [TestCase("\"SpriteCard\" { \"$alpha\" \".5\" }", 0.8f)]
    public void ToShader_AMaterialsAlpha_WeighsAnUnlitGenericAlways(string vmt, float alpha)
    {
        List<DetailSpriteVertex> corners = [new(0f, 0f, 0f, 0f, 0f, 1f, 1f, 1f, 0.8f, 0f, 0f, 0f)];

        ParticleMaterial.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(vmt)), null, [], SpriteBlend.Translucent).ToShader(corners);

        corners[0].Alpha.ShouldBe(alpha, 0.0001f);
    }

    /// <summary>
    /// The one maker of a particle material, a particle system's and a smoke stack's (D293): a `ParticleSphere` is its `$bumpmap` for either, so
    /// which of them asks first is nothing to the other; and an `UnlitGeneric` is its base texture.
    /// </summary>
    [TestCase("\"ParticleSphere\" { \"$basetexture\" \"test/base\" \"$bumpmap\" \"test/bumps\" }", true, 4)]
    [TestCase("\"ParticleSphere\" { \"$basetexture\" \"test/base\" }", true, null)]
    [TestCase("\"UnlitGeneric\" { \"$basetexture\" \"test/base\" \"$bumpmap\" \"test/bumps\" }", false, 2)]
    public void ParticleMaterialOf_AShader_IsItsOwnTexture(string vmt, bool sphere, int? width)
    {
        PakFile pak = PakFile.Read(MaterialFallbackConformanceTests.Zip(new Dictionary<string, byte[]>
        {
            ["materials/test/smoke.vmt"] = Encoding.UTF8.GetBytes(vmt),
            ["materials/test/base.vtf"] = VtfFixture.Build(VtfFormat.Rgba8888, 2, 2, 1, new byte[16]),
            ["materials/test/bumps.vtf"] = VtfFixture.Build(VtfFormat.Rgba8888, 4, 4, 1, new byte[64]),
        }));

        ParticleMaterial material = MapAssets.ParticleMaterialOf(NullLogger.Instance, "test/smoke", pak, GameArchives.Open(null), 0);

        (material.Adds.Sphere, material.Sheet?.Width).ShouldBe((sphere, width));
    }

    /// <summary>`SF_EMISSIVE`: the light is added to its color and cut at one, not its color by the light (`c_func_smokevolume.cpp:503-519`).</summary>
    [Test]
    public void Volume_Emissive_AddsItsLight()
    {
        ClientSmokeVolume volume = Volume(color: 0x33333333, flags: 1);
        List<DetailSpriteVertex> corners = [];

        volume.Emissive.ShouldBeTrue();
        ImpactDraw.Volume(volume, [new SmokeCell(255, 51, 0, 1f)], new Vector3(-100f, 5f, 5f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, corners);

        (corners[0].Red, corners[0].Green, corners[0].Blue).ShouldSatisfyAllConditions(
            static lit => lit.Red.ShouldBe(1f),
            static lit => lit.Green.ShouldBe(0.4f, 0.005f),
            static lit => lit.Blue.ShouldBe(0.2f, 0.005f));
    }

    /// <summary>A volume is one renderable, of its box where its entity is; out of the view's leaves or of no density it is none.</summary>
    [Test]
    public void Add_AVolume_IsPlacedByItsBoxWhereItIsOrCulled()
    {
        ClientSmokeVolume volume = Volume(material: "particle/smoke");
        Dictionary<string, ParticleMaterial> materials = new() { ["particle/smoke"] = ParticleMaterial.None };
        ImpactRenderables renderables = new();
        (Vector3 Min, Vector3 Max) asked = default;

        ParticleBatch batch = Added(_ => true).ShouldHaveSingleItem();

        asked.ShouldBe((new Vector3(920f, -80f, -80f), new Vector3(1090f, 90f, 90f)), "10 units at 1000, its radius of 40 twice");
        (batch.Placement!.Value.Place, batch.Placement.Value.Centre, batch.Corners.Count).ShouldBe((3, (1005f, 5f, 5f), 6));
        batch.Corners.Average(static corner => corner.X).ShouldBe(5f, 0.01f, "its puffs stay by the map's origin");
        Added(_ => false).ShouldBeEmpty();
        renderables.Culled.ShouldBe(1);

        IReadOnlyList<ParticleBatch> Added(System.Func<(Vector3 Min, Vector3 Max), bool> sees)
        {
            renderables.Begin();
            renderables.Add(
                volume, new Vector3(1000f, 0f, 0f), [new SmokeCell(255, 255, 255, 1f)], new Vector3(-100f, 5f, 5f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ,
                Asked, static _ => 3);
            return renderables.Batches(materials);

            bool Asked((Vector3 Min, Vector3 Max) box)
            {
                asked = box;
                return sees(box);
            }
        }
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

    /// <summary>A map's stacks and volumes name their own materials; a stack with none has the server's, and a steam jet's server precaches the heat wave (`steamjet.cpp:87`).</summary>
    [Test]
    public void SmokeMaterials_OfAMap_AreItsStacksAndVolumes() =>
        ImpactEffects.SmokeMaterials(BspEntities.Parse(Encoding.UTF8.GetBytes("""
            { "classname" "env_smokestack" "SmokeMaterial" "particle/a.vmt" }
            { "classname" "env_smokestack" }
            { "classname" "func_smokevolume" "Material" "particle/b" }
            { "classname" "func_smokevolume" "Material" "particle/B.vmt" }
            { "classname" "env_steam" "Type" "0" }
            { "classname" "env_steamjet" }
            { "classname" "info_target" "Material" "particle/c" }
            """))).ShouldBe(["particle/a", "particle/SmokeStack", "particle/b", "sprites/heatwave"]);

    private static List<DetailSpriteVertex> Drawn(float eye, SmokeCell cell)
    {
        List<DetailSpriteVertex> corners = [];

        ImpactDraw.Volume(Volume(), [cell], new Vector3(eye, 5f, 5f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ, corners);
        return corners;
    }

    /// <summary>One white cell of 10 units at the map's origin, its puff 80 wide, at half density.</summary>
    private static ClientSmokeVolume Volume(int color = -1, int flags = 0, string material = "")
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSmokeVolume.ClassName);
        DecodedEntity made = new(42, 1, 3, EntityUpdateType.Enter,
        [
            Of(0, "m_Color1", PropertyValue.FromInt(color), SendPropType.Int),
            Of(1, "m_Color2", PropertyValue.FromInt(color), SendPropType.Int),
            Of(6, "m_spawnflags", PropertyValue.FromInt(flags), SendPropType.Int),
            Of(7, "m_MaterialName", PropertyValue.FromString(material), SendPropType.String),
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
