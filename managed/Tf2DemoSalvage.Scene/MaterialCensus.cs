using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Counts what a map's materials ask for that this renderer does not do.
/// </summary>
/// <remarks>
/// **Written because the log went silent while a control point drew as a black disc.** Every
/// material on cp_process resolved successfully, so nothing was reported — the viewer logs what
/// fails to LOAD and never what a surface resolved TO. The gap that mattered, 43 of 189 materials
/// declaring <c>$envmap</c> (B55), took an hour of throwaway probes to find and is one line here.
///
/// **A report built only from failures reads clean while every instance quietly falls back.** That
/// is the same finding as <c>measure-the-output-not-the-capability</c>, and this is the general
/// fix for it: state what was asked for, not only what went wrong.
///
/// The three sets below are the whole design. Anything not named in either list is unimplemented
/// and gets counted, so a parameter this project has never heard of appears the first time a map
/// uses it rather than being silently lumped in with the ones deliberately skipped.
/// </remarks>
internal static class MaterialCensus
{
    /// <summary>Parameters the renderer actually reads.</summary>
    /// <remarks>
    /// Kept beside the code that reads them: every entry here is consumed in <c>MapAssets</c>,
    /// <c>VmtMaterial</c> or <c>WorldRenderer</c>. Adding a feature means moving its parameter into
    /// this set, which is a one-line change that makes the census stop reporting it.
    /// </remarks>
    private static readonly HashSet<string> Implemented = new(StringComparer.OrdinalIgnoreCase)
    {
        "$basetexture",
        "$basetexture2",

        // The edge between the two (B514): `VmtMaterial.BlendModulateTexture`, `BlendModulation`, WorldRenderer.
        "$blendmodulatetexture",

        // Implemented together with UnLitTwoTexture and the Modulate blend: the second texture is
        // decoded and multiplied, $nocull turns culling off for its material, and $mod2x selects
        // the doubled modulate factors. Moved here the moment they were consumed, which is what
        // keeps this census worth reading.
        //
        // **$modblend and $decalscale were listed here and read by NOTHING**, which is the failure
        // this list can have that no other test would catch: a census stops reporting a name the
        // moment it appears here, so a wrong entry silences the very report meant to find it. Both
        // were caught by cross-checking this set against the SDK's own declarations, which also
        // showed that neither appears in source-sdk-2013 at all — $modblend is in TF2's shipped
        // VMTs and in no published shader, so what the engine does with it is not knowable from
        // the SDK.
        "$texture2",
        "$nocull",
        "$nofog",
        "$mod2x",
        "$halflambert",
        "$bumpmap",

        // The second normal map of a blended surface (B514): `VmtMaterial.BumpMap2`, `SecondBumpMaps`, WorldRenderer.
        "$bumpmap2",

        // The skin shader's reflection (B521): `VmtMaterial.EnvMapFresnel` and `SkinEnvMapMask`.
        "$envmapfresnel",
        "$invertphongmask",
        "$ssbump",
        "$detail",
        "$detailscale",
        "$detailblendfactor",
        "$detailblendmode",
        "$detailtint",
        "$translucent",

        // A sign whose alpha is a distance, with its soft edge and its outline (B1099): `VguiDistanceAlpha`, `DistanceAlphaShader`.
        "$distancealpha",
        "$softedges",
        "$edgesoftnessstart",
        "$edgesoftnessend",
        "$outline",
        "$outlinecolor",
        "$outlinealpha",
        "$outlinestart0",
        "$outlinestart1",
        "$outlineend0",
        "$outlineend1",

        // Whether the shader reads vertex alpha, which carries an overlay's fade (B329,
        // `VmtMaterial.TakesVertexAlpha`); the colour itself is white on every world vertex.
        "$vertexcolor",
        "$vertexalpha",

        // The map's baked reflection. $envmap on a compiled map names a concrete texture rather
        // than the literal env_cubemap — vbsp rewrote it at compile time for every brush face it
        // bound — and the three shading parameters are read with Valve's own defaults, which point
        // opposite ways: contrast normal at 0, saturation normal at 1.
        "$envmap",
        "$envmaptint",
        "$envmapcontrast",
        "$envmapsaturation",
        "$basealphaenvmapmask",

        // **The mask TF2's models actually use, and its sense is the opposite of the one above.**
        // $basealphaenvmapmask is `specularFactor *= 1.0 - blendedAlpha`; this one is
        // `specularFactor = normalTexel.a`, assigned rather than inverted. They are mutually
        // exclusive by construction and a BUMPED material cannot use the base-alpha one at all, so
        // implementing only that covered none of TF2's reflective props.
        "$normalmapalphaenvmapmask",

        // Read but deliberately not applied: $fresnelreflection defaults to 1, which is "mirror",
        // and at 1 the Schlick term collapses to a constant. Counted as implemented because the
        // renderer reads the value and uses it — the fact that the default is the identity is the
        // engine's design, not a gap. B125.
        "$fresnelreflection",

        // **The model specular highlight**, which was the largest single unimplemented parameter on
        // this map at 330 materials.
        "$phong",
        "$phongexponent",
        "$phongboost",
        "$phongfresnelranges",
        "$phongtint",
        "$basemapalphaphongmask",

        // **The per-texel exponent, and the two parameters that could not act without it** (B334).
        // One image, three unrelated jobs: red is the exponent as `1 + 149 * r`, green is how much
        // of the albedo tints the highlight, alpha masks the rim. 1,862 of the 30,684 materials TF2
        // ships name one, every single one `VertexLitGeneric`, and they are overwhelmingly
        // cosmetics, weapons and bots — which is to say what a demo draws on every player.
        "$phongexponenttexture",
        "$phongexponentfactor",
        "$phongalbedotint",

        // The silhouette light, folded into the specular with max rather than added.
        "$rimlight",
        "$rimlightexponent",
        "$rimlightboost",

        // **$rimmask, which stopped being inert the moment there was an alpha to select** (B334).
        // It was left out of this set for exactly as long as no exponent texture was read, because
        // `lerp(1, a, 0)` is 1 and the control was always zero.
        "$rimmask",

        // The authored lighting ramp, indexed by the diffuse term. It REPLACES the half-Lambert
        // square rather than scaling the result, and the lookup is doubled — both stated in
        // DiffuseTerm and both silent if missed.
        "$lightwarptexture",

        // **The face shaders** (B725): EyeRefract's iris, cornea and occlusion and their scalars, and Teeth's two.
        "$iris",
        "$corneatexture",
        "$ambientoccltexture",
        "$ambientocclcolor",
        "$dilation",
        "$glossiness",
        "$corneabumpstrength",
        "$eyeballradius",
        "$parallaxstrength",
        "$raytracesphere",
        "$spheretexkillcombo",
        "$forward",
        "$illumfactor",

        // The per-material modulation. $color2 MULTIPLIES $color rather than replacing it
        // (BaseShader.h:271 states the operation on the helper's declaration), and $alpha is
        // clamped to 0..1 where the colour channels deliberately are not. All three reach the
        // shader through the same constant a material proxy animates.
        "$color",
        "$color2",
        "$alpha",
        "$alphatest",
        "$alphatestreference",
        "$additive",
        "$selfillum",
        "$selfillumtint",

        // **The mask that replaces the base map's alpha for self-illumination** (B327). It became
        // visible to this census only when the `>=DX90` blocks started being read (B326) — all 53
        // of the shipped materials that declare one declare it in there — and the census firing on
        // it in that same run is what the tripwire is for.
        "$selfillummask",

        // **Where a tint LANDS, which TF2's painted items make load-bearing** (B331).
        // `$blendtintbybasealpha` confines the modulation to the region the base texture's alpha
        // marks — a hat's band rather than the whole hat — and `$blendtintcoloroverbase` lerps
        // between multiplying the colour in and replacing the albedo with it. On brushwork neither
        // appears at all; they arrive with the first cosmetic loaded.
        "$blendtintbybasealpha",
        "$blendtintcoloroverbase",

        // **The coordinate transforms a material states for itself** (B332). The packed string form
        // is `"center .5 .5 scale 1 1 rotate 0 translate 0 0"`, which 53 shaders declare as the
        // parameter's own default, and the composition is `CTextureTransformProxy::OnBind`'s.
        "$basetexturetransform",
        "$texture2transform",
        "$decal",
        "%compilenodraw",
        "include",
    };

    /// <summary>Parameters with no bearing on how a surface is drawn.</summary>
    /// <remarks>
    /// **Not "unimplemented" in any sense worth a line of log** — these are not ours to implement.
    /// <c>$surfaceprop</c> picks a footstep sound, <c>%keywords</c> is a search tag for Hammer, and
    /// the compile flags are instructions to vbsp that were obeyed before the map shipped.
    ///
    /// Separated rather than folded into <see cref="Implemented"/> because the two mean different
    /// things, and a later reader deciding whether a parameter is safe to ignore needs to know
    /// which list it was put in and why.
    /// </remarks>
    private static readonly HashSet<string> NoRenderingEffect = new(StringComparer.OrdinalIgnoreCase)
    {
        "$surfaceprop",
        "$surfaceprop2",

        // **Dead in the engine, not merely unimplemented here — and the distinction is the whole
        // reason it belongs in this list rather than in a backlog.** `$modblend` is declared by
        // three shipped TF2 VMTs and read by NOTHING: zero published shaders mention it, no shipped
        // binary contains the string, and its only would-be consumer is an `Equals` proxy commented
        // out four lines below its declaration.
        //
        // So the correct implementation is nothing, and a census that goes on reporting it is
        // asking for work that cannot be done. It was moved out of `Implemented` when that entry
        // was found to be false and then sat in neither set, which meant every map load reported it
        // for ever. Measured by `DeadShaderParameterConformanceTests` against the SDK rather than
        // asserted here — see `docs/findings/12-shader-parity.md`.
        "$modblend",

        // UnlitGeneric's `$vertexalphatest` sets bHasVertexAlpha only while snapshotting
        // (`vertexlitgeneric_dx9_helper.cpp:482`), so it widens the vertex format and never reaches
        // the dynamic `g_fVertexAlpha` (:1472): no pixel it draws changes (B329).
        "$vertexalphatest",
    };

    /// <summary>Whether a key is a tool or compile keyword rather than a shader parameter.</summary>
    /// <remarks>
    /// **A rule, because the list was always going to trail.** This used to enumerate the compile
    /// flags one at a time — <c>%compiletrigger</c>, <c>%compileclip</c>, fourteen of them — and
    /// <c>AssetCoverageConformanceTests</c> immediately turned up four more on one map
    /// (<c>%compileDetail</c>, <c>%compileNoChop</c>, <c>%compileNoLight</c>, <c>%detailtype</c>),
    /// each reported as an unimplemented rendering parameter it is not.
    ///
    /// <c>%</c> is Valve's own prefix for keys aimed at the tools rather than the shader: vbsp obeys
    /// them at compile time and Hammer reads them in its browser. None of them survives into the
    /// material the engine draws with, so none is this project's to implement. That makes the prefix
    /// a principled rule rather than a guess — unlike the enumeration, which could only ever be
    /// complete for maps someone had already looked at.
    /// </remarks>
    private static bool IsToolKeyword(string name) =>
        name.StartsWith('%');

    /// <summary>Which SHADERS the map's materials name that this project does not implement.</summary>
    /// <param name="shaders">Each material's shader name.</param>
    /// <returns>Each unimplemented shader with how many materials use it, commonest first.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shaders"/> is null.</exception>
    /// <remarks>
    /// **The census counted parameters and never the shader, which is a declaration in itself.**
    /// <c>Modulate</c> names no parameter this project did not already know — it multiplies the
    /// framebuffer purely by being <c>Modulate</c> — so it passed the parameter census in silence
    /// while every capture point drew as a dark slab. A material's shader decides what its
    /// parameters MEAN, so it is the first thing that should be reported as unhandled, not the one
    /// thing that never was.
    ///
    /// Names only what changes the picture. A shader this project treats as its generic case is
    /// not "unimplemented" in the sense that matters, so the list below is the set whose behaviour
    /// is actually reproduced rather than every string TF2 ships.
    /// </remarks>
    public static IReadOnlyList<(string Shader, int Materials)> UnimplementedShaders(
        IEnumerable<string?> shaders)
    {
        ArgumentNullException.ThrowIfNull(shaders);

        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);

        foreach (string? shader in shaders)
        {
            // **Null, not just empty.** ResolvedMaterial is a record STRUCT, so a defaulted one has
            // a null Shader however the positional parameter's `= ""` reads — a material that could
            // not be resolved at all arrives that way. Same shape as every other default this
            // project has been bitten by: the value is legal, nothing reports it, and here it threw
            // rather than lying, which is the better half of the bargain.
            if (string.IsNullOrEmpty(shader) || ImplementedShaders.Contains(shader))
            {
                continue;
            }

            counts[shader] = counts.TryGetValue(shader, out int seen) ? seen + 1 : 1;
        }

        return
        [
            .. counts
                .Select(entry => (Shader: entry.Key, Materials: entry.Value))
                .OrderByDescending(entry => entry.Materials)
                .ThenBy(entry => entry.Shader, StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>The parameters this project reads, for a test that checks the claim.</summary>
    /// <remarks>
    /// **Exposed because a wrong entry in this set silences the report meant to catch it.** A name
    /// listed here stops being censused, so a parameter claimed and never read is invisible for
    /// ever — which is exactly what happened to <c>$modblend</c> and <c>$decalscale</c>, both listed
    /// and read by nothing. They were caught by diffing this set against the SDK's own declarations,
    /// and that diff needs to see the set.
    /// </remarks>
    internal static IReadOnlyCollection<string> ImplementedParameters => Implemented;

    /// <summary>Parameters the census stays silent about because drawing ignores them.</summary>
    /// <remarks>
    /// Exposed so <c>DeadShaderParameterConformanceTests</c> can compare a measurement of the SDK
    /// against this classification: a parameter no published shader declares must be in here, or
    /// the census asks for work that cannot be done.
    /// </remarks>
    internal static IReadOnlyCollection<string> IgnoredParameters => NoRenderingEffect;

    /// <summary>The shaders this project reproduces, for the same check.</summary>
    internal static IReadOnlyCollection<string> ImplementedShaderNames => ImplementedShaders;

    /// <summary>The shaders whose behaviour this project actually reproduces.</summary>
    /// <remarks>
    /// Everything else falls back to a lit or unlit base texture, which is right often enough to
    /// hide a wrong one — <c>Modulate</c> looked exactly like an opaque material until someone
    /// stood in front of a capture point.
    /// </remarks>
    private static readonly HashSet<string> ImplementedShaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "LightmappedGeneric",
        "VertexLitGeneric",
        "UnlitGeneric",
        "WorldVertexTransition",
        "UnLitTwoTexture",
        "Modulate",
        "DecalModulate",
        "Patch",
    };

    /// <summary>Which unimplemented parameters a map's materials ask for, commonest first.</summary>
    /// <param name="declared">Each material's declared parameter names, one collection per material.</param>
    /// <returns>Parameter and the number of materials declaring it, descending by count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="declared"/> is null.</exception>
    /// <remarks>
    /// **Counted once per material, not once per declaration.** A patched material can name the
    /// same key in the patch and in what it includes, and counting declarations would report more
    /// materials than the map contains — a number that gets quoted into a document and then
    /// disbelieved.
    ///
    /// Ties break by name so the same map always logs the same order; a census that reshuffles
    /// between runs cannot be diffed, which is most of what it is for.
    /// </remarks>
    public static IReadOnlyList<(string Parameter, int Materials)> Unimplemented(
        IEnumerable<IReadOnlyCollection<string>> declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);

        foreach (IReadOnlyCollection<string> material in declared)
        {
            if (material is null)
            {
                continue;
            }

            foreach (string parameter in material
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name.Trim())
                .Where(name =>
                    !Implemented.Contains(name) &&
                    !NoRenderingEffect.Contains(name) &&
                    !IsToolKeyword(name))
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                counts[parameter] = counts.TryGetValue(parameter, out int seen) ? seen + 1 : 1;
            }
        }

        return
        [
            .. counts
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                .Select(pair => (pair.Key, pair.Value)),
        ];
    }
}
