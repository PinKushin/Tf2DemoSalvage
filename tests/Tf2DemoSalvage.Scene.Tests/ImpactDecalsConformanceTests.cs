using System.Text;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`UTIL_ImpactTrace` through `Impact` for a bullet into the world (B415).</summary>
/// <remarks>
/// Texinfo 0 is metal, 1 the sky, 2 nodraw, 3 a surface marked `-`, 4 concrete, 5 a texdata past the table. The
/// groups hold one file each so the pick is decided by the group alone.
/// </remarks>
public sealed class ImpactDecalsConformanceTests
{
    private const string Script = """
        "TranslationData" { "-" "" "C" "Impact.Concrete" "M" "Impact.Metal" "F" "Impact.Flesh" }
        "Impact.Concrete" { "decals/concrete/shot1" "1" }
        "Impact.Metal" { "decals/metal/shot1" "1" }
        "Impact.Flesh" { "decals/flesh/blood1" "1" }
        """;

    private static readonly BspTexinfo[] Texinfo =
    [
        new(SurfaceProperties.None, 0),
        new(SurfaceProperties.Sky, 0),
        new(SurfaceProperties.NoDraw, 0),
        new(SurfaceProperties.None, 2),
        new(SurfaceProperties.None, 1),
        new(SurfaceProperties.None, 9),
    ];

    [TestCase(0, "decals/metal/shot1", TestName = "For_AMetalSurface_IsTheMetalGroup")]
    [TestCase(4, "decals/concrete/shot1", TestName = "For_AConcreteSurface_IsImpactConcrete")]
    [TestCase(5, "decals/concrete/shot1", TestName = "For_ATexdataPastTheTable_IsUntranslated")]
    public void For_ASurface_PicksItsGroupsDecal(int texinfo, string expected)
    {
        Decals().For(Impact(texinfo), static (_, _) => 0f).ShouldNotBeNull().Name.ShouldBe(expected);
    }

    [TestCase(1, TestName = "For_TheSky_IsNoDecal")]
    [TestCase(2, TestName = "For_ANodrawSurface_IsNoDecal")]
    [TestCase(3, TestName = "For_ASurfaceMarkedDash_IsNoDecal")]
    [TestCase(-1, TestName = "For_Terrain_IsNoDecal")]
    public void For_ASurfaceThatTakesNone_IsNull(int texinfo)
    {
        Decals().For(Impact(texinfo), static (_, _) => 0f).ShouldBeNull();
    }

    /// <remarks>`Impact` asks for a decal and not whether the surface can show it (`fx_impact.cpp:127-146`): only a dash has none.</remarks>
    [TestCase(0, false, true, TestName = "Takes_AMetalSurface_IsTrue")]
    [TestCase(2, false, true, TestName = "Takes_ANodrawSurface_IsTrueThoughItShowsNone")]
    [TestCase(3, false, false, TestName = "Takes_ASurfaceMarkedDash_IsFalse")]
    [TestCase(-1, false, false, TestName = "Takes_NoSurface_IsFalse")]
    public void Takes_ASurface_IsWhetherImpactHasADecalForIt(int texinfo, bool bloodless, bool takes) =>
        Decals().Takes(Impact(texinfo), bloodless).ShouldBe(takes);

    /// <remarks>A flesh decal is skipped in Pyrovision and a truce (`fx_impact.cpp:138-143`).</remarks>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Takes_Flesh_IsNotWhereNothingBleeds(bool bloodless, bool takes) =>
        Decals().Takes(Impact(-1) with { StudioSurfaceProp = 7, StaticProp = 0 }, bloodless).ShouldBe(takes);

    /// <remarks>
    /// A static prop's surface is `**studio**`, whose flags are zero and whose surfaceprop is the model's `$surfaceprop`:
    /// the world's `DamageDecal` answer, translated by that surfaceprop's game material.
    /// </remarks>
    [Test]
    public void For_AStaticProp_IsTranslatedByItsModelsSurfaceprop()
    {
        Decals().For(Impact(-1) with { StudioSurfaceProp = 7, StaticProp = 0 }, static (_, _) => 0f)
            .ShouldNotBeNull().Name.ShouldBe("decals/flesh/blood1");
    }

    /// <remarks>
    /// Terrain's surface is `**displacement**`: flags zero (`FUN_18016f290`), and its material's surfaceprop slot — none in
    /// this fixture, which reads as surface zero and so leaves `Impact.Concrete` untranslated.
    /// </remarks>
    [Test]
    public void For_ADisplacement_IsItsSurfacepropsDecal()
    {
        Decals().For(Impact(-1) with { DisplacementTexdata = 0 }, static (_, _) => 0f)
            .ShouldNotBeNull().Name.ShouldBe("decals/concrete/shot1");
    }

    /// <remarks>A model with no `$surfaceprop` is surface −1, which `GetSurfaceData` reads as surface zero: not terrain.</remarks>
    [Test]
    public void For_AStaticPropWithNoSurfaceprop_IsTheDefaultSurfacesDecal()
    {
        Decals().For(Impact(-1) with { StaticProp = 0 }, static (_, _) => 0f).ShouldNotBeNull().Name.ShouldBe("decals/concrete/shot1");
    }

    [Test]
    public void ForEntity_AFleshSurfaceprop_IsItsTranslatedGroup()
    {
        // `DamageDecal` answers "Impact.Concrete" for a normal entity, translated by the surfaceprop's game material:
        // surfaceprop 7 is flesh here, and `F` translates to "Impact.Flesh".
        Decals().ForEntity(7, 0, 0, static (_, _) => 0f).ShouldNotBeNull().Name.ShouldBe("decals/flesh/blood1");
    }

    /// <remarks>`Impact` skips a decal whose group is flesh in Pyrovision or a truce (fx_impact.cpp:137-146), and no other.</remarks>
    [TestCase(7, null)]
    [TestCase(0, "decals/concrete/shot1")]
    public void ForEntity_Bloodless_SkipsTheFleshGroupAlone(int surfaceProp, string? expected) =>
        (Decals().ForEntity(surfaceProp, 0, 0, static (_, _) => 0f, bloodless: true)?.Name).ShouldBe(expected);

    [Test]
    public void ForEntity_ATransAlphaEntity_IsNoDecal()
    {
        // `if ( m_nRenderMode == kRenderTransAlpha ) return "";`
        Decals().ForEntity(7, 0, 4, static (_, _) => 0f).ShouldBeNull();
    }

    [Test]
    public void Drawn_EveryGroupFile_IsItsDrawnMaterial()
    {
        Decals().Drawn().ShouldBe(["decals/concrete/shot1", "decals/metal/shot1", "decals/flesh/blood1"], ignoreOrder: true);
    }

    private static ImpactDecals Decals() =>
        new(
            DecalEmitters.Parse(Encoding.UTF8.GetBytes(Script)),
            new DecalMaterials(
                path => path.StartsWith("materials/decals/", System.StringComparison.Ordinal)
                    ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" }")
                    : null,
                _ => (64, 64)),
            Texinfo,
            ['M', 'C', '-'],
            surfaceProp => surfaceProp == 7 ? 'F' : '\0');

    private static ShotImpact Impact(int texinfo) =>
        new(0, 0, 1, 5, 2, (0f, 0f, 0f), (1f, 0f, 0f), (2f, 0f, 0f), texinfo);
}
