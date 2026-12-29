using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// Reading a material file.
/// </summary>
/// <remarks>
/// The fixtures here are real VMT shapes, including the one taken verbatim from
/// <c>concrete/concretefloor007b.vmt</c> in TF2's own archives — tabs, mixed indentation and all.
/// A parser tested only on tidy input meets none of what a shipped material actually looks like.
/// </remarks>
public sealed class VmtMaterialTests
{
    [Test]
    public void Parse_AShippedMaterial_FindsItsShaderAndBaseTexture()
    {
        // Verbatim from the game, whitespace included.
        VmtMaterial material = Parse(
            "\"LightMappedGeneric\"\n" +
            "{\n" +
            "\t\"$basetexture\"\t\"concrete/concretefloor007b\"\n" +
            "\t\"$bumpmap\" \"Concrete/concretefloor007b_height-ssbump\"\n" +
            "        \"$ssbump\" \"1\"\n" +
            "\t\"%keywords\" \"tf\"\n" +
            "}\n");

        material.Shader.ShouldBe("LightMappedGeneric");
        material.BaseTexture.ShouldBe("concrete/concretefloor007b");
    }

    /// <remarks>
    /// **The flags and the name test are one predicate** (B639 review). The renderer's polygon-offset set and the decal
    /// mesh's white-texel choice ask <see cref="VmtMaterial.IsDecalModulateShader"/> by name. The unlit diffuse reads the
    /// flags. Each flag here must agree with the name test.
    /// </remarks>
    [TestCase("DecalModulate", true, true, true)]
    [TestCase("decalmodulate", true, true, true)]
    [TestCase("Modulate", false, true, false)]
    [TestCase("UnlitGeneric", false, false, false)]
    public void IsDecalModulateShader_AShaderName_AgreesWithTheParsedFlags(string shader, bool decalModulate, bool modulate, bool twice)
    {
        VmtMaterial material = Parse($"\"{shader}\"{{\"$basetexture\" \"a/b\"}}");

        VmtMaterial.IsDecalModulateShader(shader).ShouldBe(decalModulate);
        VmtMaterial.IsModulateShader(shader).ShouldBe(modulate);
        material.IsModulate.ShouldBe(modulate);
        material.IsModulateTwice.ShouldBe(twice, "DecalModulate is mod2x by construction; plain Modulate without $mod2x is not");
    }

    [Test]
    public void Parse_AMixedCaseKey_IsRead()
    {
        // Map compilers and hand-written materials disagree about case constantly.
        Parse("\"x\"{\"$BaseTexture\" \"a/b\"}").BaseTexture.ShouldBe("a/b");
    }

    [Test]
    public void Parse_ALeadingComment_IsSkipped()
    {
        VmtMaterial material = Parse(
            "// a leading comment\n" +
            "\"LightMappedGeneric\"\n{\n" +
            "  // \"$basetexture\" \"wrong/one\"\n" +
            "  \"$basetexture\" \"right/one\"\n}\n");

        material.BaseTexture.ShouldBe("right/one");
    }

    [Test]
    public void Parse_KeysInNestedBlocks_AreIgnored()
    {
        // A Proxies block carries its own keys, and a $basetexture inside one is not the surface's.
        // Without this the wrong texture is drawn, which looks like a decode bug rather than a
        // parse bug.
        VmtMaterial material = Parse(
            "\"LightMappedGeneric\"\n{\n" +
            "  \"$basetexture\" \"surface/real\"\n" +
            "  \"Proxies\"\n  {\n" +
            "    \"TextureScroll\"\n    {\n" +
            "      \"$basetexture\" \"proxy/wrong\"\n" +
            "    }\n  }\n}\n");

        material.BaseTexture.ShouldBe("surface/real");
    }

    [Test]
    public void Parse_UnquotedTokens_AreAccepted()
    {
        // Real materials mix quoted and bare tokens freely.
        Parse("LightMappedGeneric\n{\n$basetexture metal/wall\n}\n").BaseTexture.ShouldBe("metal/wall");
    }

    [Test]
    public void Parse_ATruncatedFile_KeepsWhatItRead()
    {
        // A pakfile cut short. Everything before the cut is still a usable material.
        VmtMaterial material = Parse("\"x\"\n{\n\"$basetexture\" \"a/b\"\n\"$bumpmap\" \"unterm");

        material.BaseTexture.ShouldBe("a/b");
    }

    [Test]
    public void IsTransparent_TranslucentOrAlphaTest_IsFlaggedByEitherKey()
    {
        Parse("\"x\"{\"$translucent\" \"1\"}").IsTransparent.ShouldBeTrue();
        Parse("\"x\"{\"$alphatest\" \"1\"}").IsTransparent.ShouldBeTrue();
    }

    [Test]
    public void AlphaTestAndTranslucent_EachKeyAlone_SetsOnlyItsOwnFlag()
    {
        // **Collapsing these draws glass as a cutout.** An alpha-tested surface is clipped - a
        // grate is either there or it is not - while a translucent one is blended. Both used to
        // answer the same question here, so a window was drawn with its own texture punched into
        // holes wherever its alpha fell below the clip.
        VmtMaterial grate = Parse("\"x\"{\"$alphatest\" \"1\"}");

        grate.IsAlphaTested.ShouldBeTrue();
        grate.IsTranslucent.ShouldBeFalse();

        VmtMaterial glass = Parse("\"x\"{\"$translucent\" \"1\"}");

        glass.IsAlphaTested.ShouldBeFalse();
        glass.IsTranslucent.ShouldBeTrue();
    }

    [Test]
    public void IsTranslucent_WithAlphaTestToo_IsCancelled()
    {
        // **Valve's own clause, and it is explicit.** EvaluateBlendRequirements counts a
        // texture's alpha only when the alpha-test flag is absent, so a material declaring both
        // is alpha tested rather than blended. Reading it the other way puts
        // every grate into the sorted pass, where it blends with whatever is behind it instead of
        // cutting out.
        VmtMaterial both = Parse("\"x\"{\"$translucent\" \"1\" \"$alphatest\" \"1\"}");

        both.IsAlphaTested.ShouldBeTrue();
        both.IsTranslucent.ShouldBeFalse("alpha test wins; the two are alternatives");
    }

    [Test]
    public void IsTranslucent_AlphaOrVertexAlpha_IsSetWithoutTheKey()
    {
        // $alpha is constant modulation and reaches BT_BLEND through IsAlphaModulating, so a
        // material can be translucent without ever naming $translucent. A reader that keys only on
        // $translucent draws these opaque.
        Parse("\"x\"{\"$alpha\" \"0.5\"}").IsTranslucent.ShouldBeTrue();
        Parse("\"x\"{\"$vertexalpha\" \"1\"}").IsTranslucent.ShouldBeTrue();

        // The control: a fully opaque $alpha is not translucency, and treating it as such would
        // move an ordinary material into the sorted pass for nothing.
        Parse("\"x\"{\"$alpha\" \"1\"}").IsTranslucent.ShouldBeFalse();

        // The control: a material with neither must be opaque, or every surface blends.
        Parse("\"x\"{\"$basetexture\" \"a/b\"}").IsTransparent.ShouldBeFalse();
    }

    [Test]
    public void Parse_APatchMaterial_TakesTheIncludedTextureAndTheOverriddenKeys()
    {
        // Patch materials are everywhere in TF2. A reader that does not resolve them sees no
        // $basetexture and draws nothing at all.
        VmtMaterial patch = Parse(
            "\"Patch\"\n{\n" +
            "  \"include\" \"materials/models/base.vmt\"\n" +
            "  \"$alpha\" \"0.5\"\n" +
            "  \"replace\"\n  {\n    \"$color\" \"[1 0 0]\"\n  }\n}\n");

        VmtMaterial included = Parse(
            "\"VertexLitGeneric\"\n{\n" +
            "  \"$basetexture\" \"models/base\"\n" +
            "  \"$color\" \"[1 1 1]\"\n}\n");

        patch.IsPatch.ShouldBeTrue();
        patch.Include.ShouldBe("materials/models/base.vmt");

        VmtMaterial merged = VmtMaterial.ApplyPatch(patch, included);

        merged.Shader.ShouldBe("VertexLitGeneric", "the shader comes from the included material");
        merged.BaseTexture.ShouldBe("models/base");
        merged.Value("$color").ShouldBe("[1 0 0]", "the patch's value must win");
        merged.Value("$alpha").ShouldBeNull("a patch's key outside its two blocks is read by nobody (B1220)");
    }

    [Test]
    public void Parse_AMaterialWithNoBaseTexture_ReportsNone()
    {
        Parse("\"UnlitGeneric\"\n{\n\"%compilenodraw\" \"1\"\n}\n").BaseTexture.ShouldBeNull();
    }

    /// <remarks>
    /// `$ignorez`, as `debugmrmwireframe.vmt` states it (B788): read from the VMT, false when absent. Without an install the
    /// real-file test skips, so this is the only test CI runs on the flag (B788 review 8, Sonnet).
    /// </remarks>
    [TestCase("\"Wireframe\"\n{\n\"$color\" \"[0 1 1]\"\n\"$ignorez\" \"1\"\n}\n", true)]
    [TestCase("\"Wireframe\"\n{\n\"$color\" \"[0 1 1]\"\n}\n", false)]
    public void IgnoresZ_TheVmtsIgnoreZ_IsTheFlag(string text, bool ignores) =>
        Parse(text).IgnoresZ.ShouldBe(ignores);

    private static VmtMaterial Parse(string text) => VmtMaterial.Parse(Encoding.UTF8.GetBytes(text));
}
