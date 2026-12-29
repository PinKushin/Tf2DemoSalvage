using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// A <c>Patch</c> material's keys, which live inside a <c>replace</c> or <c>insert</c> block.
/// </summary>
/// <remarks>
/// **Every patch this project has ever resolved was a no-op, and a test said otherwise.** The
/// parser kept only keys at depth 1 — correct for a <c>Proxies</c> block, whose <c>$basetexture</c>
/// is not the surface's — and a patch's overrides sit at depth 2:
///
/// <code>
/// "patch"
/// {
///     "include"  "materials/ICARUS/GLASSCHROME001.vmt"
///     "replace"
///     {
///         "$envmap"  "maps/cp_process_final/c1568_1728_976"
///     }
/// }
/// </code>
///
/// So <c>Parse</c> returned a material carrying <c>include</c> and nothing else, and
/// <c>ApplyPatch</c> — which drops <c>include</c> and overlays the rest — overlaid nothing. The
/// merged result was the stock material, exactly, for every patch on every map.
///
/// **The existing test passed because its fixture put the keys at the top level of the patch**,
/// which is a shape real VMTs do not use. That is the second time in one session that a fixture
/// written from the same belief as the code confirmed it: see
/// <c>docs/findings/27-cubemap-placement.md</c> for the first. The real file above is what settled
/// it, pulled straight out of cp_process_final's pakfile.
///
/// The keys here are taken from that file rather than invented, so the shape cannot drift back.
/// </remarks>
public sealed class VmtPatchBlockTests
{
    /// <summary>A real patch VMT from cp_process_final's pakfile, byte for byte.</summary>
    private const string RealPatch = """
        "patch"
        {
        	"include"		"materials/ICARUS/GLASSCHROME001.vmt"
        	"replace"
        	{
        		"$envmap"		"maps/cp_process_final/c1568_1728_976"
        	}
        }
        """;

    [Test]
    public void VmtPatch_AReplaceBlocksKeys_BecomeTheMaterialsOwn()
    {
        Parse(RealPatch).EnvMap.ShouldBe("maps/cp_process_final/c1568_1728_976");
    }

    [Test]
    public void VmtPatch_AReplaceBlock_DoesNotHideTheInclude()
    {
        // The control on the fix: flattening must not lose what already worked.
        VmtMaterial patch = Parse(RealPatch);

        patch.IsPatch.ShouldBeTrue();
        patch.Include.ShouldBe("materials/ICARUS/GLASSCHROME001.vmt");
    }

    [Test]
    public void VmtPatch_AnInsertBlock_IsReadTheSameWay()
    {
        // vbsp writes `replace`; hand-authored VMTs use `insert` for a key the included material
        // does not have. Both are patch payloads and both were being dropped.
        Parse(
            """
            "patch"
            {
                "include" "materials/models/base.vmt"
                "insert"
                {
                    "$detail" "detail/metal"
                }
            }
            """)
            .Detail.ShouldBe("detail/metal");
    }

    [Test]
    public void VmtPatch_APatchCarryingBoth_AppliesBoth()
    {
        VmtMaterial patch = Parse(
            """
            "patch"
            {
                "include" "materials/models/base.vmt"
                "replace" { "$basetexture" "models/red" }
                "insert"  { "$detail" "detail/metal" }
            }
            """);

        patch.BaseTexture.ShouldBe("models/red");
        patch.Detail.ShouldBe("detail/metal");
    }

    [Test]
    public void VmtPatch_AReplacement_ReachesTheMergedMaterial()
    {
        // **The end-to-end claim, which is the one that was false.** Parsing the block is only
        // useful if ApplyPatch then overlays it — and ApplyPatch worked all along, having been
        // handed nothing to overlay.
        VmtMaterial merged = VmtMaterial.ApplyPatch(
            Parse(RealPatch),
            Parse("""
                "LightmappedGeneric"
                {
                    "$basetexture" "icarus/glasschrome001"
                    "$envmap" "env_cubemap"
                }
                """));

        merged.Shader.ShouldBe("LightmappedGeneric", "the shader comes from the included material");
        merged.BaseTexture.ShouldBe("icarus/glasschrome001", "the included material's own keys survive");
        merged.EnvMap.ShouldBe(
            "maps/cp_process_final/c1568_1728_976", "the patch replaces the stock env_cubemap");

        merged.WantsMapCubemap.ShouldBeFalse("a patched material names its baked cubemap");
    }

    [Test]
    public void VmtPatch_AProxiesBlock_IsNotFlattened()
    {
        // **The control that keeps the fix honest, and the reason depth-1-only existed.** A Proxies
        // block carries its own keys that are NOT the surface's — a proxy animating a texture names
        // a $basetexture that must never become the material's. Flattening every nested block
        // would fix patches and break this.
        VmtMaterial material = Parse(
            """
            "VertexLitGeneric"
            {
                "$basetexture" "models/real"
                "Proxies"
                {
                    "TextureScroll"
                    {
                        "$basetexture" "models/decoy"
                    }
                }
            }
            """);

        material.BaseTexture.ShouldBe("models/real");
    }

    [Test]
    public void VmtPatch_AReplaceNestedInProxies_IsIgnored()
    {
        // The two rules meet here: `replace` is only a patch payload at the material's top level.
        // A block of that name deeper in is somebody else's, and a fix keyed on the NAME alone
        // rather than on the depth would take it.
        Parse(
            """
            "VertexLitGeneric"
            {
                "$basetexture" "models/real"
                "Proxies"
                {
                    "replace"
                    {
                        "$basetexture" "models/decoy"
                    }
                }
            }
            """)
            .BaseTexture.ShouldBe("models/real");
    }

    /// <remarks>
    /// **A patched sprite is a sprite** (B390). Unpatched, this reads as shader <c>Patch</c>, whose
    /// <c>$spriteorientation</c> is not translated, so the included material's <c>vp_parallel</c> is lost
    /// and the default upright orientation takes its place. Patched, the shader is the included
    /// <c>Sprite</c>, its orientation survives, and the patch's own origin is laid over it.
    /// </remarks>
    [Test]
    public void Load_APatchOfASpriteMaterial_DrawsAsTheSpriteWithThePatchsKeys()
    {
        const string Included = """
            "Sprite"
            {
                "$basetexture" "sprites/light_glow03"
                "$spriteorientation" "vp_parallel"
                "$spriteorigin" "[ 0.50 0.50 ]"
            }
            """;

        VmtMaterial material = VmtMaterial.Load(
            Bytes("""
                "patch"
                {
                    "include" "materials/sprites/light_glow03.vmt"
                    "replace" { "$spriteorigin" "[ 0.50 0.00 ]" }
                }
                """),
            path => path == "materials/sprites/light_glow03.vmt" ? Bytes(Included) : null);

        material.Shader.ShouldBe("Sprite");
        material.SpriteOrientation.ShouldBe(SpriteOrientation.Parallel);
        material.SpriteOrigin.ShouldBe((0.5f, 0f));
    }

    /// <remarks>
    /// **A patch of a patch**, which is what vbsp makes of a map's water (B1220): ctf_2fort's faces name the outer one, for the depth, and it includes the one that
    /// names the baked cube. The engine follows up to ten and lays each one's keys over those before it, so where two say the same the inner one stands
    /// (materialsystem.dll `0x180005670`, `0x180008740`).
    /// </remarks>
    [Test]
    public void Load_APatchOfAPatch_IsTheMaterialAtItsEndWithBothLaidOver()
    {
        Dictionary<string, string> files = new()
        {
            ["materials/maps/ctf_2fort/water/water_2fort_-528_-1520_-128.vmt"] = """
                "patch"
                {
                	"include"		"materials/WATER/WATER_2FORT.vmt"
                	"replace"
                	{
                		"$envmap"		"maps/ctf_2fort/c-528_-1520_-128"
                		"Proxies"
                		{
                		}
                	}
                }
                """,
            ["materials/WATER/WATER_2FORT.vmt"] = "\"Water\"\n{\n\"$envmap\" \"env_cubemap\"\n\"$fogend\" \"400\"\n}",
        };

        VmtMaterial material = VmtMaterial.Load(
            Bytes("""
                "patch"
                {
                	"include"		"materials/maps/ctf_2fort/water/water_2fort_-528_-1520_-128.vmt"
                	"insert"
                	{
                		"$waterdepth"		"132"
                		"$envmap"		"the outer one's"
                	}
                }
                """),
            path => files.TryGetValue(path, out string? text) ? Bytes(text) : null);

        material.Shader.ShouldBe("Water");
        material.EnvMap.ShouldBe("maps/ctf_2fort/c-528_-1520_-128");
        material.Value("$waterdepth").ShouldBe("132");
        material.Value("$fogend").ShouldBe("400");
    }

    /// <remarks>
    /// **Every insert of every patch, then every replace** (`0x180005a50`), and a replace only of what the material has by then (`0x180008080`, its third argument).
    /// So the outer patch's replace stands over the inner one's insert, and a replace of what nobody declares is nothing.
    /// </remarks>
    [Test]
    public void Load_InsertsAndReplacesAcrossPatches_AreAllInsertsThenAllReplaces()
    {
        Dictionary<string, string> files = new()
        {
            ["inner.vmt"] = """
                "patch" { "include" "base.vmt" "insert" { "$a" "inner insert" "$b" "inner insert" } "replace" { "$c" "inner replace" } }
                """,
            ["base.vmt"] = """
                "Water" { "$c" "base" }
                """,
        };

        VmtMaterial material = VmtMaterial.Load(
            Bytes("""
                "patch" { "include" "inner.vmt" "insert" { "$b" "outer insert" } "replace" { "$a" "outer replace" "$c" "outer replace" "$none" "outer replace" } }
                """),
            path => files.TryGetValue(path, out string? text) ? Bytes(text) : null);

        material.Value("$a").ShouldBe("outer replace");
        material.Value("$b").ShouldBe("inner insert");
        material.Value("$c").ShouldBe("inner replace");
        material.Value("$none").ShouldBeNull();
    }

    /// <remarks>
    /// **A patched material keeps its proxies** (B1222): vbsp's patch says `"Proxies" { }` under `replace`, which goes through the block and changes nothing in it
    /// (`0x180008080`). 2fort's water turned its waves with them in TF2, and stood still here.
    /// </remarks>
    [Test]
    public void Load_APatchWithAnEmptyProxiesBlock_KeepsTheMaterialsProxies()
    {
        VmtMaterial material = VmtMaterial.Load(
            Bytes("\"patch\"\n{\n\"include\" \"base.vmt\"\n\"replace\"\n{\n\"$envmap\" \"maps/x/c0_0_0\"\n\"Proxies\"\n{\n}\n}\n}"),
            _ => Bytes("""
                "Water"
                {
                    "$envmap" "env_cubemap"
                    "Proxies"
                    {
                        "AnimatedTexture" { "animatedtexturevar" "$normalmap" "animatedtextureframerate" 30.00 }
                        "WaterLOD" { "dummy" 0 }
                    }
                }
                """));

        material.EnvMap.ShouldBe("maps/x/c0_0_0");
        material.Proxies.Select(static proxy => proxy.Name).ShouldBe(["AnimatedTexture", "WaterLOD"]);
    }

    /// <remarks>The engine gives up after ten, with "Infinite recursion in patch file?", and does not hang.</remarks>
    [Test]
    public void Load_APatchThatIncludesItself_StopsAfterTen()
    {
        int asked = 0;

        VmtMaterial.Load(Bytes(RealPatch), _ =>
        {
            asked++;
            return Bytes(RealPatch);
        }).IsPatch.ShouldBeTrue();

        asked.ShouldBe(10);
    }

    [Test]
    public void Load_APatchWhoseIncludeIsMissing_IsThePatchItself()
    {
        VmtMaterial material = VmtMaterial.Load(Bytes(RealPatch), _ => null);

        material.IsPatch.ShouldBeTrue();
        material.EnvMap.ShouldBe("maps/cp_process_final/c1568_1728_976");
    }

    /// <remarks>
    /// **The control on the gate**: only a <c>Patch</c> follows <c>include</c>. A material of any other
    /// shader carrying the key is read as it is, and nothing is asked for.
    /// </remarks>
    [Test]
    public void Load_AMaterialThatIsNotAPatch_NeverAsksForItsInclude()
    {
        List<string> asked = [];

        VmtMaterial material = VmtMaterial.Load(
            Bytes("""
                "LightmappedGeneric"
                {
                    "include" "materials/models/base.vmt"
                    "$basetexture" "models/real"
                }
                """),
            path =>
            {
                asked.Add(path);
                return null;
            });

        asked.ShouldBeEmpty();
        material.BaseTexture.ShouldBe("models/real");
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static VmtMaterial Parse(string text) => VmtMaterial.Parse(Encoding.UTF8.GetBytes(text));
}
