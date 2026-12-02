using System.Collections.Generic;
using System.Linq;


namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Counting what a map's materials ask for that the renderer does not do.
/// </summary>
/// <remarks>
/// **Written because the log went silent through an hour of searching.** Every control point on
/// cp_process drew as a black disc while every material resolved successfully, so nothing was
/// logged: the viewer reports what fails to LOAD and never what a surface resolved TO. The gap
/// that mattered — 43 of 189 materials declaring <c>$envmap</c>, which is not implemented — was
/// found by writing a throwaway probe, and would have been one line of startup log.
///
/// Same shape as <c>measure-the-output-not-the-capability</c>: a report built only from failures
/// reads clean while every instance quietly falls back.
/// </remarks>
public sealed class MaterialCensusTests
{
    [Test]
    public void Unimplemented_AParameterTheRendererIgnores_IsCountedByHowManyMaterialsAskForIt()
    {
        // The real finding this was written for, in miniature: two materials want an authored
        // lighting curve and one wants a rim light, and neither is implemented.
        //
        // **These examples were $envmap and $phong, and BOTH have now graduated** — $envmap first,
        // then $phong on 2026-08-21 — so the census correctly stopped reporting them and this test
        // correctly failed, twice. That churn is the feature rather than a nuisance: an example here
        // is a claim about what this project does NOT do, and it should stop compiling the moment
        // that stops being true.
        //
        // The comment above this one predicted its own second failure almost word for word —
        // "whoever implements phong will land in this file" — and that is what happened. Written to
        // be found, and found.
        //
        // **This has now broken four times in one session** — $envmap, then $phong, then $rimlight
        // which replaced $phong an hour before being implemented, then $lightwarptexture which
        // replaced $rimlight the same way. The lesson is about which example to pick: reach for
        // something NOT next on the list, or this file is a chore rather than a signal.
        //
        // **Five times now.** $phongexponenttexture was picked LAST time as the example that could
        // not graduate soon — *"each needs a pipeline nothing here has"* — and it graduated in
        // B334, in the same session that the comment above was written about $lightwarptexture.
        // The prediction keeps failing in the same direction: whatever is chosen as "far off" is
        // chosen because it is interesting, and interesting is what gets built.
        //
        // So these two are picked on a different basis: each needs something that is not a
        // rendering feature at all. $outline is a TF2 shader this project does not dispatch to, and
        // $iris needed the EyeRefract shader and per-eye state from the closed CStudioRender — and graduated
        // anyway, in B725: six times. Its replacement is $glint, the procedural glint render target the
        // studio render draws per eye for the `Eyes` shader, which no TF2 model names.
        IReadOnlyList<(string Parameter, int Materials)> census = MaterialCensus.Unimplemented(
        [
            ["$basetexture", "$outline"],
            ["$basetexture", "$outline", "$glint"],
        ]);

        census.Count.ShouldBe(2);

        census[0].Parameter.ShouldBe(
            "$outline", "the commonest unimplemented parameter comes first");

        census[0].Materials.ShouldBe(2);

        census[1].Parameter.ShouldBe("$glint");
        census[1].Materials.ShouldBe(1);
    }

    [Test]
    public void Unimplemented_AParameterTheRendererImplements_IsNotReported()
    {
        // **The control, and without it the census is worthless.** A report that named every
        // parameter would list $basetexture at the top of every map and bury the one that matters.
        MaterialCensus.Unimplemented(
        [
            ["$basetexture", "$bumpmap", "$detail", "$translucent", "$alphatest", "$selfillum"],
        ]).ShouldBeEmpty();
    }

    [Test]
    public void Unimplemented_AParameterWithNoRenderingEffect_IsNotReportedEither()
    {
        // $surfaceprop picks a footstep sound and %keywords is a search tag for Hammer. Neither is
        // unimplemented in any sense worth a line of log - they are not ours to implement - and
        // listing them would put two entries above $envmap on every TF2 map.
        MaterialCensus.Unimplemented([["$surfaceprop", "%keywords", "$basetexture"]]).ShouldBeEmpty();
    }

    [Test]
    public void Unimplemented_AParameterDeclaredThrice_IsCountedOncePerMaterial()
    {
        // A patched material can name the same key in the patch and in what it includes. Counting
        // declarations rather than materials would report more materials than the map contains,
        // which is the kind of number that gets quoted into a document and then disbelieved.
        IReadOnlyList<(string Parameter, int Materials)> census =
            MaterialCensus.Unimplemented(
                [["$outline", "$outline", "$OUTLINE"]]);

        census.Single().Materials.ShouldBe(1);
    }

    [Test]
    public void UnimplementedShaders_AShaderTheRendererDoesNotReproduce_IsCounted()
    {
        // **The case the parameter census could not see.** Modulate multiplies the framebuffer
        // purely by BEING Modulate — it declares nothing the renderer did not already know — so it
        // passed a census of parameters in silence while every capture point drew as a dark slab
        // for a session and a half.
        //
        // A material's shader decides what its parameters mean, so an unhandled shader is the
        // larger gap and the better-hidden one.
        IReadOnlyList<(string Shader, int Materials)> census = MaterialCensus.UnimplementedShaders(
            ["Refract", "Refract", "Water", "LightmappedGeneric", "VertexLitGeneric"]);

        census.Count.ShouldBe(2, "the two implemented shaders should not be reported");
        census[0].ShouldBe(("Refract", 2), "commonest first");
        census[1].ShouldBe(("Water", 1));
    }

    [Test]
    public void UnimplementedShaders_TheShadersThisProjectImplements_AreNotReported()
    {
        // **The control, and it is the assertion that decays.** Every entry here is a shader whose
        // behaviour is actually reproduced; when one stops being reproduced, or a new one is
        // implemented and not added, this is what says so. Modulate and UnLitTwoTexture are in the
        // list because they were implemented — before that they belonged in the test above.
        MaterialCensus.UnimplementedShaders(
        [
            "LightmappedGeneric",
            "VertexLitGeneric",
            "UnlitGeneric",
            "WorldVertexTransition",
            "UnLitTwoTexture",
            "Modulate",
            "Patch",
        ]).ShouldBeEmpty();
    }

    [Test]
    public void UnimplementedShaders_AMaterialWithNoShaderName_IsNotCounted()
    {
        // A material that failed to parse has no shader, and reporting it as an unimplemented one
        // named "" would put a blank entry at the top of a log people are meant to read.
        MaterialCensus.UnimplementedShaders([""]).ShouldBeEmpty();
    }
}
