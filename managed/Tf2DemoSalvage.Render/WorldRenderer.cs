using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Diagnostics;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// Draws a map with its own textures and its own baked lighting.
/// </summary>
/// <remarks>
/// **Two samplers and a multiply, which is what Source itself does.** The base texture gives a
/// surface its colour and the lightmap gives it its light; multiplying them is the whole shading
/// model for world geometry in a Source map, because every light was baked at compile time.
///
/// **The lightmap is not doubled here, and that took a wrong turn to establish.** Source's shaders
/// multiply an LDR lightmap by two, so doing the same looked obviously right — and produced a map
/// washed out to white. That factor applies to the raw linear samples; by the time they reach this
/// shader <c>BspLightmaps</c> has already applied the exponent and the gamma curve, so the range is
/// spent. Doubling again is the same scaling twice.
///
/// **One draw call per material, not per face.** A map has thirteen thousand faces and two hundred
/// materials, so vertices are sorted into runs sharing a texture. The lightmap atlas is bound once
/// for all of them, which is the reason it is an atlas.
///
/// **Positions arrive already in clip space**, as they do for the point renderer, because projecting
/// them is the caller's job and is tested as ordinary arithmetic rather than through a GPU. That
/// caller was `TopDownCamera` until D98 removed it; the view matrix now comes from `ViewCamera`.
/// </remarks>
internal sealed unsafe partial class WorldRenderer : IDisposable
{
    /// <summary>Bytes per vertex: position, texture, lightmap, blend, colour, step and normal.</summary>
    /// <remarks>
    /// **The normal arrived for entity lighting**, since a model has no lightmap and is lit from
    /// its leaf's ambient cube evaluated against the surface normal. Brush surfaces carry theirs
    /// too rather than a placeholder: they already know it, and a free camera will want it.
    /// </remarks>
    /// <remarks>
    /// Twenty-one floats: fifteen for the vertex itself and six for where the same vertex sits in
    /// the NEXT animation frame, so the shader can blend between two baked frames. A model that
    /// does not animate carries its own position in both and blends to itself.
    /// </remarks>
    /// <remarks>
    /// Thirty-one since the model tangent (B170, B508): the `.vvd`'s `Vector4D` tangent S, w the binormal's sign,
    /// zero on every vertex that is not a studio model's.
    /// </remarks>
    private const int VertexStride = sizeof(float) * 31;

    /// <summary>Most bones one model may be skinned by.</summary>
    /// <remarks>
    /// TF2's player models carry between 73 and 92 bones, so 128 covers them with room to spare.
    /// Three float4 rows each is 384 constants, well inside a constant buffer's 4,096.
    /// </remarks>
    private const int MaxBones = 128;

    /// <summary>The reference an alpha-tested material gets when it names none.</summary>
    /// <remarks>
    /// *Read in disassembly*, <c>shaderapidx9.dll</c> of 2026-12-16: <c>SetDefaultState</c> calls <c>AlphaFunc( SHADER_ALPHAFUNC_GEQUAL, 0.7 )</c>
    /// (<c>0x18002e856</c>), and a shader calls it again only for a <c>$alphatestreference</c> above zero (<c>lightmappedgeneric_dx9_helper.cpp:412</c>,
    /// <c>vertexlitgeneric_dx9_helper.cpp:508</c>). It was 0.5 here, a guess. 250 of TF2's 281 materials with <c>$alphatest</c> name none: 112 are worn by
    /// players or are workshop items, 63 are plants.
    /// </remarks>
    private const float DefaultAlphaTestReference = 0.7f;

    /// <summary>Where the shader clips: <c>AlphaFunc</c> keeps <c>(int)( reference * 255 )</c> (<c>0x18002c8fd</c>), and GEQUAL compares an eight-bit alpha with it.</summary>
    /// <param name="stated">The material's <c>$alphatestreference</c>, 0 for none.</param>
    /// <returns>Half a step below the whole number, so an alpha that rounds to it stays. *Interpolated*: that the comparison rounds, as the device writes alpha.</returns>
    private static float AlphaCutoff(float stated) =>
        ((int)((stated > 0f ? stated : DefaultAlphaTestReference) * 255f) - 0.5f) / 255f;

    /// <summary>DecalModulate's `AlphaFunc( GREATER, 0 )` as a clip cutoff: half an 8-bit step, so alpha 1/255 survives.</summary>
    private const float DecalModulateAlphaCutoff = 0.5f / 255f;

    private static readonly string ShaderSource = (SceneDepthCopy.Shader + ShaderText + WaterShaderText + ShadowShaderText + GlowShaderText + EyeShaderText)
        .Replace("MaxBones", MaxBones.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private const string ShaderText = """
        struct VsIn
        {
            float3 pos : POSITION;
            float2 uv  : TEXCOORD0;
            float2 luv : TEXCOORD1;
            float  a   : TEXCOORD2;
            float3 vc  : TEXCOORD3;
            float3 nrm : TEXCOORD5;
            float  ls  : TEXCOORD4;

            // Where this same vertex sits one animation frame later. Blending toward it is what
            // turns thirty baked poses a second into continuous motion.
            float3 nextPos : TEXCOORD6;
            float3 nextNrm : TEXCOORD7;

            // Which bones move this vertex and by how much, for a model the GPU skins rather than
            // one whose frames were baked. A baked model carries zeroes and is not skinned.
            float3 bones   : TEXCOORD8;
            float3 weights : TEXCOORD9;

            // **A baked static prop's colour mesh, a second stream** (B426) — the engine's per-placement
            // colour mesh, bound beside the model's shared vertices for `engine.dll` `0x1800f1bd0`'s draw
            // of a prop with baked colours. Every other draw binds one white element at stride zero, so
            // this multiplies by one.
            float3 baked   : TEXCOORD11;

            // **A studio model's tangent S and, in w, the binormal's sign** — `mstudio_modelvertexdata_t::TangentS`
            // (studio.h:1485). w is zero on every vertex that has none, and that is the "no tangent frame" test.
            float4 tangent : TEXCOORD12;

            // **The face: a flex's position and normal deltas, a third stream** (B513). Zero at stride zero for every
            // draw without one, so it adds nothing.
            float3 flexPos : TEXCOORD13;
            float3 flexNrm : TEXCOORD14;
        };

        struct VsOut
        {
            float4 pos : SV_POSITION;
            float2 uv  : TEXCOORD0;

            // **The second texture's own coordinate**, because a material transforms its two
            // textures independently over one incoming coordinate — Valve's vertex shader writes
            // baseTexCoord and baseTexCoord2 from the same v.vTexCoord0 through different matrices
            // (unlittwotexture_vs20.fxc:63). A capture point beam holds its colour still while the
            // stripes scroll across it, which one shared coordinate cannot express.
            float2 uv2 : TEXCOORD6;
            float2 luv : TEXCOORD1;
            float  a   : TEXCOORD2;
            float3 vc  : TEXCOORD3;
            float3 nrm : TEXCOORD5;
            float  ls  : TEXCOORD4;

            // **World position, for the reflection vector.** The vertex shader already computes
            // this on the way to clip space; it was simply thrown away. A cubemap sample is the
            // direction from the eye to this point, mirrored about the normal, so the pixel shader
            // needs the point rather than only its depth.
            float3 wpos : TEXCOORD8;

            // **Each local light's attenuation, computed per VERTEX as the engine computes it.**
            // `VertexAttenInternal` (common_vs_fxc.h:762) runs in Valve's vertex shader and the
            // result is interpolated across the triangle; only the light DIRECTION and the N·L are
            // per pixel, in `PixelShaderDoGeneralDiffuseLight`. Four lights fit one float4, so
            // matching that split costs a single interpolant.
            //
            // **It is also the cheaper half, which is why it is not a trade.** The maths is the
            // same either way — a length, a dot and a reciprocal per light — but here it runs once
            // per vertex instead of once per covered pixel, which on an ordinary model is around
            // twenty times fewer, and it removes a per-pixel branch with it.
            //
            // The visible difference is that interpolation is LINEAR and attenuation is a curve, so
            // a large triangle near a lamp shades slightly flat across its middle. That is what
            // TF2 looks like, and a smoother result here would be this renderer diverging from the
            // game it is reproducing.
            float4 lampAtten : TEXCOORD10;

            // **The colour mesh, kept apart from the vertex colour** (B424): it multiplies the light where no cube is
            // supplied, and is ADDED to the cube and lamps in the static-plus-dynamic mode (ambientCube[1].w).
            float3 baked : TEXCOORD7;

            // The world tangent and its sign, from which the pixel shader rebuilds the binormal as
            // `cross( i.vWorldNormal, i.vWorldTangent.xyz ) * i.vWorldTangent.w` (vertexlit_and_unlit_generic_bump_ps2x.fxc:347).
            float4 tangent : TEXCOORD9;

            // **A vertex-lit material's diffuse light, the vertex shader's `DoLighting`** (B722): the ambient cube, the
            // sun and the lamps at this vertex, interpolated across the triangle as the engine's `o.color` is
            // (vertexlit_and_unlit_generic_vs20.fxc, `o.color.xyz = DoLighting( … )`). Zero where the model lights per
            // pixel (`LightsPerPixel`) or is not a cube-lit model.
            float3 vertexLight : TEXCOORD15;

            // **The water views' height clip** — `PushView`'s `SetHeightClipZ`/`SetHeightClipMode`
            // (viewrender.cpp:5307-5326) as a user clip plane: kept where the distance is not negative. The
            // resting plane is zero, which keeps everything.
            float clip : SV_ClipDistance0;
        };

        // **The water view and the water material** (B62). The first three rows are the VIEW's — its
        // height clip and, for a refraction view, the volume's height fog — and the rest the material's,
        // rewritten per water batch. See WorldRenderer.Water.cs.
        cbuffer WaterView : register(b4)
        {
            float4 clipPlane;
            float4 heightFog;       // x on, y water z, z whether the view asks for depth in alpha (B781), w 1 / (fogend - fogstart)
            float4 heightFogColour; // rgb linear; w the modulating grey under height fog
            float4 refractTint;
            float4 reflectTint;
            float4 reflectRefractScale;
            float4 waterFogColour;
            float4 waterFogParams;  // x start, y end - start, z reflect overbright
            float4 waterFlags;      // x REFLECT, y REFRACT, z ABOVEWATER, w MULTITEXTURE
            float4 waterFlags2;     // x BLURRY_REFRACT, y FRESNEL, z BLEND, w REFRACTALPHA
            float4 cheapParams;     // start, end, 1 / (end - start), start / (end - start)
            float4 bumpTransform0;
            float4 bumpTransform1;
            float4 texOffsets;      // time * $scroll1.xy, time * $scroll2.xy
            float4 cheapReflectTint; // rgb $reflecttint, w $reflectblendfactor
            float4 cheapFogColour;  // rgb $fogcolor, as the cheap shader's HDRTYPE 0 reads it
        };

        cbuffer Camera : register(b0)
        {
            row_major float4x4 viewProjection;

            // x: a debug view that replaces the texture with a flat category colour. Turning the
            //    map into "this is world, this is terrain, this is a prop, this is missing" answers
            //    in one glance what a textured picture hides.
            // y: reserved, always zero. Was a cutting plane in DEPTH, described as "world height
            //    inverted" — which it is only under an orthographic top-down projection, and that
            //    went with D98. Removed 2026-08-26 (B213); the slot remains so the register layout
            //    does not shift.
            float4 surfaceColours;

            // **Where the camera is, in world units.** Needed for the reflection vector and for
            // nothing else — a cubemap sample is the direction from the eye to the surface,
            // mirrored about the surface normal, so without this every reflective surface shows
            // the same texel wherever it is looked at from.
            //
            // Not plumbed from the cameras: it is recovered from the matrix above, which already
            // determines it. See EyePosition.
            float4 eyePosition;

            // **Every debug mode packed into one register, which is Valve's own discipline.**
            // `common_vs_fxc.h` gives a shader twelve float4s for everything it needs, so a
            // register per debug feature would run out long before the features do.
            //
            // x: mat_drawflat — the material's texture is replaced by flat white, leaving the
            //    lighting and the geometry. Answers "is that shape in the model or in the texture".
            // y: mat_luxels — Valve's luxel grid drawn at the LIGHTMAP coordinate, so one square is
            //    one baked lighting sample. Answers "how coarse is the light here", which is what
            //    a soft-edged shadow that should be sharp actually is.
            // z: mat_normalmaps — the surface normal drawn as colour, the standard tangent-space
            //    encoding, so a flat surface reads lilac and a wrongly-decoded one does not.
            // w: mat_bumpbasis — which of the three lightmap basis vectors the surface leans on,
            //    as red, green and blue. Grey means it leans evenly, which is what flat looks like.
            float4 debugModes;

            // **The fifth float4, and the budget says that is still Valve's shape.**
            // `common_vs_fxc.h` gives a shader twelve of its own; this is the fifth used here, so
            // there was no reason to conflate two independent cvars into one component to save a
            // register we have. The owner confirmed the ceiling: "the float4s can get up to 12 i
            // think before we are matching valve".
            //
            // x: mat_showlowresimage — the material is drawn from the tiny copy of itself that
            //    every VTF stores ahead of its mip chain, rather than from the texture.
            // y: LINEAR_LIGHT_SCALE, cLightScale.x (common_ps_fxc.h:50) — the tone-map scale FinalOutput multiplies
            //    every colour by. One except in a reflection view under HDR_TYPE_INTEGER, which draws at a quarter (B62).
            // z: r_lightmap_bicubic (B679) — every lightmap read through LightMapSample's bicubic branch.
            // w: unused, and left named rather than removed so the next debug mode costs an
            //    assignment instead of a constant-buffer change on both sides.
            float4 debugModes2;

            // **Range fog, Valve's two registers** (B139): `g_LinearFogColor` (common_ps_fxc.h:45)
            // with w the fog type — 0 off, 1 range, 2 radial — and `fogParams` as CalcRangeFog unpacks it — x start over
            // range, z max density, w one over range. FogConstants packs both.
            float4 fogColour;
            float4 fogParams;
        };

        // **The model transform, which is Valve's own shape.** IMaterialSystem::LoadBoneMatrix
        // hands bone matrices to the shader as constants and the GPU transforms model-space
        // vertices - which is why the engine draws a hundred animated models without noticing.
        // Rebuilding vertices on the processor every frame is the thing that path exists to avoid.
        //
        // A rigid entity is the one-bone case: one matrix for the whole model. Skinning adds more
        // matrices and a weight per vertex; nothing about this arrangement changes.
        //
        // Identity for the map's own geometry, which is already in world space.
        cbuffer Model : register(b2)
        {
            row_major float4x4 model;

            // **The ambient cube of the leaf this model stands in**, in the shader's own order:
            // +X, -X, +Y, -Y, +Z, -Z. A model has no lightmap, so this is the light it gets - and
            // without it every entity draws at full brightness, which is what made a medkit a pale
            // square instead of a teal case.
            //
            // w of the first entry is 1 when the cube is real. An unlit model is drawn at full
            // brightness deliberately, since a model lit by a cube nobody measured would be black.
            float4 ambientCube[6];

            // **The sun, and whether this model can see it.** rgb is the light's own intensity,
            // linear, straight from the map's emit_skylight; w is 1 when the model's position
            // traced to sky. Valve's own description of a sky light carries the condition in
            // parentheses - "surface must trace to SKY texture" - so applying it without the
            // trace lights the inside of every building.
            float4 sunColour;

            // xyz is the direction the light TRAVELS, as the map stores it, so a surface facing
            // into it takes the dot product against its negation.
            float4 sunDirection;

            // **How far between this baked frame and the next.** x is the blend, nought at the
            // frame itself and approaching one at the next. Baking gives a pose per frame and an
            // animation authored at ten frames a second would otherwise step ten times a second
            // against a sixty hertz display, which reads as a stutter rather than as animation.
            //
            // Valve blends in BONE space, slerping quaternions in CalcBoneQuaternion. This blends
            // positions, which is what a vertex-baked format can do; the two differ only where a
            // bone turns far enough in one frame for the chord to cut the arc, and a pickup
            // spinning at ten frames a second turns twelve degrees between frames.
            float4 frameBlend;

            // **How many bones this draw is skinned by, or zero for a model that is not.** A prop
            // has its frames baked and blends between them; a player has hundreds of animations
            // over ninety bones, which is gigabytes baked, so the GPU transforms it instead. Both
            // paths share one shader because the alternative is two that agree until one gains a
            // feature.
            float4 skinning;

            // **The direct lights near this model, at most four** — the engine's `locallight[]`.
            // `PixelShaderDoLightingLinear` adds an ambient cube and then up to four of these, each
            // shaded against the surface normal, and `PixelShaderDoSpecularLight` runs once per
            // light with that light's attenuation. So a lamp reaching a model this way gives it
            // shape and a highlight; the same lamp folded into the cube gives it neither, which is
            // the whole of B170's missing term.
            //
            // xyz is where the light is, world space. w is 1 for a directional light — Valve's
            // `color.w` type code, moved here because this colour's w carries the range.
            float4 localLightPosition[4];

            // rgb is the light's own intensity, linear and in the ambient cube's scale. w is the
            // cutoff range, squared, or zero for no cutoff at all — which is what every light on
            // cp_process carries, so reading zero as a real radius extinguishes the map.
            float4 localLightColour[4];

            // xyz is Valve's attenuation denominator, `a0 + a1*d + a2*d^2`, already carrying vrad's
            // all-zero rule so a light with no terms arrives as a constant one rather than as a
            // division by nothing.
            //
            // **[0].w is how many lights this draw has**, which is Valve's `nNumLights`. They get it
            // as a compile-time `NUM_LIGHTS` and build a shader permutation per count; this renderer
            // has no permutation system, so it arrives as a constant and the ifs are dynamic. That
            // is the one place this departs, and it is a departure in MECHANISM rather than in
            // result — the same lights contribute the same amounts either way.
            //
            // Packed into a spare channel rather than given a float4 of its own, which is Valve's
            // own idiom: `PixelShaderDoLightingLinear` unpacks its fourth light out of the .w
            // channels of the first three for exactly this reason.
            float4 localLightFalloff[4];

            // **A spotlight's cone — Valve's `LightInfo.dir` and `spotParams`** (common_vs_fxc.h:112).
            // Direction xyz is which way it points; w is 1 for a spot and 0 for a point light, the
            // `dir.w` type code `VertexAttenInternal` lerps on. Spot x is the exponent, z the outer
            // cosine and w one over the inner less the outer.
            float4 localLightDirection[4];
            float4 localLightSpot[4];

            // **The draw's lighting origin, xyz** (B721): `IShaderAPI::SetLightingOrigin`, which the pixel-shader light
            // commit (`shaderapidx9.dll` `FUN_180015a70`) uses to place a directional light at
            // `lightingOrigin - direction * 10000` (DirectionalToward). The model's illumination point; (0,0,0) in a panel.
            float4 lightingOrigin;
        };

        // **Per material rather than per frame.** A detail texture's scale, strength and combine
        // mode belong to the material, so this is rewritten between draws - around two hundred
        // times a frame, which is nothing next to the draw calls themselves.
        cbuffer Material : register(b1)
        {
            // x: how many times the detail tiles per tile of the base texture, across
            // y: how strongly it is applied
            // z: which of the twelve combine modes to use, or -1 for no detail at all
            // w: the same tiling, down - a material may scale the two independently
            float4 detail;

            // The colour the sampled detail is multiplied by before it is combined.
            float4 detailTint;

            // x: 1 when the material has a bump map, 0 otherwise
            // y: 1 when that bump map is self-shadowing rather than a normal map
            // z: 1 when parts of the surface light themselves
            // w: 1 when the material is ALPHA TESTED and its alpha is a cut-out
            float4 bump;

            // The colour the self-illuminated part is tinted by. w: how this draw's cube is read (`CubeReading`): 0 as it is,
            // 1 through the sRGB curve, 2 times 16.
            float4 selfIllumTint;

            // **The two texture coordinate transforms, two rows each.** Uploaded exactly as the
            // engine does — CBaseVSShader::SetVertexShaderTextureTransform sends mat[0] and mat[1]
            // (BaseVSShader.cpp:307) and the vertex shader dots each against the incoming
            // coordinate. The fourth component is the translation, which is what a scrolling
            // material writes and why the coordinate is extended to a float4 below.
            //
            // Identity is (1,0,0,0) and (0,1,0,0), which is Valve's own fallback for a material
            // with no transform. A zeroed row would send every coordinate to the first texel.
            float4 baseTransform0;
            float4 baseTransform1;
            float4 secondTransform0;
            float4 secondTransform1;

            // **The modulation colour**, which is $color and $alpha after their proxies have run.
            // Valve's pixel shader multiplies by g_DiffuseModulation; without it the capture point
            // signs never pulse, which reads as a dead scene rather than a missing feature.
            float4 modulation;

            // x: how the material's two textures combine.
            //    0 mixes them by the vertex alpha, which is what a WorldVertexTransition
            //      displacement is: dirt under grass, the vertices saying how much of each.
            //    1 MULTIPLIES them, which is UnLitTwoTexture — Valve's own pixel shader is
            //      `baseColor * baseColor2 * g_DiffuseModulation` with alpha forced to one
            //      (stdshaders/unlittwotexture_ps2x.fxc).
            //
            // The distinction has to reach the shader because the two look nothing alike: a
            // capture point's beam is stripes TIMES a colour, and mixed by alpha instead it is
            // whichever of the two the vertices happen to ask for.
            //
            // z: 1 when a `$blendmodulatetexture` shapes that mix (BlendModulation.Applies), 0 otherwise.
            //
            // w: 0 for a lit shader; otherwise the unlit diffuse it is drawn with (`UnlitDiffuseOf`): 1 for UnlitGeneric,
            //    UnlitTwoTexture, Modulate and DecalModulate (B641 removed the 2^2.2/2 mod2x compensation: the blend is
            //    exact on stored values). The shader tests it against 0.5 (`> 0.5` unlit, `< 0.5` lit), which assumes no
            //    unlit diffuse is ever below 0.5; one that is would be read as lit.
            float4 combine;

            // **The baked reflection's shading, xyz tint and w contrast.** Packed together because
            // a constant buffer is sized in whole float4s and these are three floats and one.
            //
            // Contrast is normal at ZERO — `lerp(reflection, reflection * reflection, contrast)` —
            // which is the opposite end from the saturation below. Getting the pair the same way
            // round greys out or squares every reflection on the map, and neither is an error.
            float4 envmapTint;

            // x: saturation, normal at ONE. `lerp(greyscale, reflection, saturation)`.
            // y: 1 when the base texture's alpha masks the reflection, INVERTED — an opaque texel
            //    reflects least, and Valve annotated their own line "Reversing alpha blows!"
            // z: 1 when this material has a cubemap bound at all, 0 otherwise. A material without
            //    one still gets a sampler bound, because the slot is set once per draw and a stale
            //    cube from the previous material would otherwise reflect on a matte surface.
            // w: $fresnelreflection, and ONE means no falloff. The Schlick term is remapped as
            //    `schlick * (1 - w) + w`, which is Valve's own arithmetic, and the parameter's
            //    declaration reads "1.0 == mirror, 0.0 == water". Applying raw Schlick instead made
            //    every reflection invisible head-on, which is B125.
            float4 envmapControl;

            // **The specular highlight, $phong.** 330 of cp_process's materials ask for it, and a
            // model without it reads as flat colour.
            //
            // x: the exponent, 5 by default — broad rather than tight, which is TF2's look.
            // y: $phongboost. One calibration with the mask: the parameter's own declaration says
            //    "specular mask channel should be authored to account for this".
            // z: 1 when this material has phong at all.
            // w: 1 when the mask is the BASE texture's alpha rather than the bump map's, which the
            //    flag's declaration also asserts means there is no normal map at all.
            float4 phongControl;

            // xyz: $phongfresnelranges, ALREADY ENCODED as ((mid-min)*2, mid, (max-mid)*2), which is
            //      what the shader's remap expects and is not the triple written in the VMT. Valve
            //      states the encoding in a comment beside their own code. Feeding the raw numbers
            //      returns 0.5 head-on instead of 0, so the highlight never fades and every model
            //      wears a uniform sheen.
            // w: 1 when the material carries a $lightwarptexture. It rides here rather than in a
            //    row of its own because a constant buffer is sized in whole float4s and this slot
            //    was spare — the warp is not otherwise related to phong.
            float4 phongFresnel;

            // xyz: $phongtint, white unless the material names one. w: unused.
            //
            // $phongalbedotint is NOT here, and deliberately: it does nothing without
            // $phongexponenttexture, because the tint is read from that texture's green channel.
            // Honouring the boolean alone tints every highlight by the base texture.
            float4 phongTint;

            // **The rim light, $rimlight.** 301 materials, and it is what separates a model from
            // the background it stands against.
            //
            // x: the exponent, 4 by default — a DIFFERENT default from phong's 5, applied to the
            //    same L.R.
            // y: $rimlightboost, which scales the half of the rim that comes from the ambient cube
            //    rather than from the light.
            // z: 1 when this material has a rim at all. Only ever set alongside phong, because the
            //    rim lives in the Skin shader and VertexLitGeneric reaches it on $phong alone.
            // w: unused.
            float4 rimControl;

            // **What this BATCH is, for the category view, and it is per batch rather than per
            // material** (B219). Written straight into the mapped buffer after the material's own
            // constants are copied, because two batches of the same material can be different
            // categories — a texture used on both a wall and a displacement.
            //
            // rgb is the colour, w says whether one was supplied at all.
            float4 categoryColour;

            // **How the modulation is applied to the albedo** (B331), which is a question TF2's
            // painted items make load-bearing.
            //
            // x: `$blendtintbybasealpha` — 1 to tint only where the base texture's ALPHA says,
            //    0 to multiply the tint across the whole surface, which is every other material.
            // y: `$blendtintcoloroverbase`, Valve's `g_fTintReplacementControl` — 0 multiplies the
            //    tint into the albedo and keeps its detail, 1 replaces the albedo with the flat
            //    colour. Zero is the common case and TF2's cosmetics use it.
            // z: the material's fog mode (B139) — 0 toward the fog colour, 1 toward black
            //    (additive), 2 no fog (modulating decals; see the C# side for the ceiling).
            // w: the tone-map type (B635) — 1 or 2 TONEMAP_SCALE_NONE (DecalModulate, Modulate; B1290), 0 TONEMAP_SCALE_LINEAR.
            //    Its own component so that giving a modulate decal Valve's grey fog cannot drop the exemption.
            //
            // **Appended rather than folded into an existing float4**, and every array feeding this
            // buffer had to grow with it. The comment on `SetMaterial`'s length check records what
            // happened the last time only two of three did.
            float4 tintControl;

            // **`$selfillumfresnelminmaxexp`, as the material states it or a proxy left it** (B991): xyz min, max, exponent.
            // w: 0 without `$selfillumfresnel`, 1 with it, 2 with it beside a `$detail`, which only the skin shader allows.
            float4 selfIllumFresnel;

            // x: 1 for a draw that does not use its own alpha, `bFullyOpaque`, whose alpha is the view's to use (B781).
            // y: what its shader writes there under a height fog (`AlphaUnderFog`): 0 the fog's factor, but its depth where the view asks for that,
            //    1 the fog's factor even so, 2 no fog's factor ever.
            // z: 1 where the base's alpha is a distance and b9 holds its shape (`$distancealpha`, B1099).
            // w: 1 where the alpha painted on terrain is the surface's own and not a mix (`TakesPaintedAlpha`, B1356).
            float4 opaqueDraw;
        };

        // **Valve's overbright, for the fullbright substitute only.** The lightmap itself is now stored as its light
        // (R11G11B10_FLOAT, BspLightmaps.Store), up to LIGHT_MAP_SCALE 16 as integer HDR holds it (B514); it used to be
        // halved into a byte and doubled here, which clipped every luxel above 2 — the sunlit outdoors.
        static const float OverbrightScale = 2.0f;
        static const float LightmapScale = 1.0f;

        Texture2D    albedoMap   : register(t0);
        Texture2D    lightMap    : register(t1);
        Texture2D    blendMap    : register(t2);
        Texture2D    detailMap   : register(t3);
        Texture2D    bumpMap     : register(t4);

        // The map's own baked reflection for this material, six faces in Valve's order — which is
        // +X, -X, +Y, -Y, +Z, -Z and therefore D3D's order unchanged.
        TextureCube  envMap      : register(t5);

        // **A ramp, not a picture**: one row of texels the diffuse term indexes. Sampled with the
        // CLAMP sampler, because wrapping would send a surface at the end of the curve back to the
        // other end of it.
        Texture2D    lightWarp   : register(t6);

        // **Valve's own measurement grid, for the category view.** Bound once for the whole frame
        // rather than per material: it replaces the material's texture instead of joining it, so
        // there is nothing per-batch to say about it.
        Texture2D    devMap      : register(t7);

        // **Valve's own luxel grid**, `debug/debugluxels`, which ships in the Half-Life 2 archives
        // TF2 mounts. Separate from devMap because they are sampled with different coordinates —
        // this one at the LIGHTMAP coordinate, so a cell is a baked sample rather than a texture
        // tile — and one texture cannot be both.
        Texture2D    luxelMap    : register(t8);

        // **The material's own thumbnail, for `mat_showlowresimage`.** Per material rather than per
        // frame, unlike devMap and luxelMap: every texture carries a different one, so this is the
        // only debug substitution that has to be rebound with the material.
        Texture2D    lowResMap   : register(t9);

        // **`$selfillummask`: which parts of the surface light themselves, where a texture says
        // so** (B327). Sampled on the BASE texture's coordinates, not a set of its own, and read
        // only where phongTint.w is 1 — otherwise the base map's alpha decides, which is what the
        // engine's own `lerp( baseColor.aaa, mask, control )` collapses to.
        Texture2D    selfIllumMask : register(t10);

        // **`$phongexponenttexture`: three unrelated controls in one image** (B334). Red is the
        // exponent as `1 + 149 * r`, green is how much of the albedo tints the highlight, and alpha
        // masks the rim. Sampled on the BASE texture's coordinates (`skin_ps20b.fxc:253`), not a
        // set of its own — and always bound, flat white where the material names none, which is
        // what the engine substitutes and is the neutral for all three.
        Texture2D    specExpMap  : register(t11);

        // **`$blendmodulatetexture`** (B514): red and green shape the edge between a WorldVertexTransition's two
        // base textures. Read raw, `EnableSRGBRead( SHADER_SAMPLER3, false )`
        // (lightmappedgeneric_dx9_helper.cpp:433), and only where combine.z says so. Slot 15 because 12-14 belong
        // to the refract and water passes.
        Texture2D    blendModulationMap : register(t15);

        // **`$bumpmap2`, a blended surface's second normal map** (B514, `SecondBumpMaps`): sampled where the first
        // is and mixed with it by the blend factor (lightmappedgeneric_ps2_3_x.h:345-384). Read only when bump.x is
        // 2 or 3; raw, as the first is.
        Texture2D    bumpMap2 : register(t16);

        // **`$envmapmask`** (B720 part 5): its colour multiplies the reflection, at the base texture's coordinate, read raw
        // (`vertexlit_and_unlit_generic_ps2x.fxc:333-337`). Read only where envmapControl.z is 2, 3, 4 or -4. Slot 20, after the eye and
        // shadow passes' 17-19.
        Texture2D    envmapMaskMap : register(t20);

        SamplerState wrapSampler : register(s0);
        SamplerState clampSampler: register(s1);

        // The lightmap page's own: one mip, linear and no anisotropy, or nearest (`TextureSamplers.OfLightmap`, B1084).
        SamplerState lightmapSampler : register(s2);

        // **Each file's texture through the sampler its own flags chose** (B1003, `TextureSamplers`): one register a texture,
        // since a draw's base may clamp where its detail repeats. `BindTexture` sets the pair, by `SamplerOf`.
        SamplerState cubeSampler : register(s3);
        SamplerState baseSampler : register(s4);
        SamplerState blendSampler : register(s5);
        SamplerState detailSampler : register(s6);
        SamplerState bumpSampler : register(s7);
        SamplerState selfIllumSampler : register(s8);
        SamplerState phongExponentSampler : register(s9);
        SamplerState blendModulationSampler : register(s10);
        SamplerState bump2Sampler : register(s11);
        SamplerState envmapMaskSampler : register(s12);
        SamplerState lightWarpSampler : register(s13);

        // Direct3D 11 has sixteen, so the shaders that read none of the others' share the last two: the refract's normal map
        // and tint, EyeRefract's cornea and occlusion, Eyes' iris, Teeth's bump map.
        SamplerState firstOwnSampler : register(s14);
        SamplerState secondOwnSampler : register(s15);
        """ + DetailCombineShader.Source + """

        // **Bone matrices, which is Valve's own arrangement.** IMaterialSystem::LoadBoneMatrix
        // hands these to the shader as constants and the GPU moves model-space vertices by them -
        // the reason the engine draws a hundred animated players without noticing. Three rows of
        // four, row major, the same 3x4 the studio format stores.
        cbuffer Bones : register(b3)
        {
            float4 boneRows[MaxBones * 3];
        };

        float3 SkinPosition(float3 position, float3 bones, float3 weights, float count)
        {
            if (count < 1.0f)
            {
                return position;
            }

            float3 moved = float3(0.0f, 0.0f, 0.0f);
            float total = weights.x + weights.y + weights.z;

            if (total <= 0.0f)
            {
                return position;
            }

            [unroll]
            for (int slot = 0; slot < 3; slot++)
            {
                float weight = slot == 0 ? weights.x : (slot == 1 ? weights.y : weights.z);

                if (weight <= 0.0f)
                {
                    continue;
                }

                int bone = (int)(slot == 0 ? bones.x : (slot == 1 ? bones.y : bones.z));

                if (bone < 0 || bone >= (int)count)
                {
                    continue;
                }

                float4 wide = float4(position, 1.0f);
                int row = bone * 3;

                moved += (weight / total) * float3(
                    dot(boneRows[row], wide),
                    dot(boneRows[row + 1], wide),
                    dot(boneRows[row + 2], wide));
            }

            return moved;
        }

        // **One local light's attenuation at a world point — Valve's VertexAttenInternal.**
        // `common_vs_fxc.h:762`, directional bypass included (:806): a model panel's second directional
        // light is a local one, flagged by its position's w.
        //
        // **No range here: Valve does not cull in the vertex shader** (`VertexAttenInternal` has no such term). The range is
        // `LightDesc_t::m_Range`, for the CPU path (`StudioPointLighting`). This had a cutoff, inert while a lump's radius of 0 reached it;
        // load gives every light its radius now (`BspWorldLights.AsLoaded`), and it would have cut a large model along its length.
        float LampAttenuation(int lamp, float3 world)
        {
            float3 toLamp = localLightPosition[lamp].xyz - world;
            float distanceSquared = dot(toLamp, toLamp);

            // **No clamp** (B722 review): `VertexAttenInternal` takes the raw `dot( lightDir, lightDir )`, and TF2's shipped
            // `vertexlit_and_unlit_generic_vs30` does too (`dp3`, `rsq`, no `max`). The `max( 1, d² )` this had is
            // `lightdesc.cpp`'s CPU path (`StudioPointLighting`), not the shader's.
            //
            // `1 / dot( atten.xyz, vDist )` where vDist is dst(dist2, 1/dist) = (1, d, d²). At d = 0 that is 1 / a0, infinite
            // when a0 is 0, in the engine as here.
            float distanceAtten = 1.0f / dot(
                localLightFalloff[lamp].xyz,
                float3(1.0f, sqrt(distanceSquared), distanceSquared));

            // `lightDir *= ooLightDist`: at d = 0 D3D9's legacy multiply makes 0 · ∞ zero (the rule DXVK emulates for D3D9
            // games), where IEEE makes NaN. Zero here, so the spot term reads a zero direction as the engine's does.
            float inverseDistance = distanceSquared > 0.0f ? rsqrt(distanceSquared) : 0.0f;

            // Spot attenuation, then "select between point and spot" on the type code.
            float cosTheta = dot(localLightDirection[lamp].xyz, -toLamp * inverseDistance);
            float spotAtten = (cosTheta - localLightSpot[lamp].z) * localLightSpot[lamp].w;
            spotAtten = saturate(pow(max(0.0001f, spotAtten), localLightSpot[lamp].x));

            float atten = lerp(distanceAtten, distanceAtten * spotAtten, localLightDirection[lamp].w);

            // "Select between above and directional (no attenuation)".
            return lerp(atten, 1.0f, localLightPosition[lamp].w);
        }

        // **Whether the direct term wraps** (B720): combine.y is 1 for `$halflambert`, 2 for the skin shader's own wrap,
        // which `mat_phong 0` (surfaceColours.y) takes away with the skin shader itself, and 3 for a skin-shader material
        // that also states `$halflambert`, which wraps on either path.
        bool HalfLambert()
        {
            return combine.y > 2.5f || (combine.y > 1.5f ? surfaceColours.y > 0.5f : combine.y > 0.5f);
        }

        // `WantsSkinShader` while `mat_phong` is on; `mat_bumpmap 0` lowers combine.y at the bind.
        bool SkinShades()
        {
            return combine.y > 1.5f && surfaceColours.y > 0.5f;
        }

        // **Whether the engine lights this material per pixel** (B722). VertexLitGeneric takes the bump shaders for
        // `bHasBump || bHasDiffuseWarp` (vertexlitgeneric_dx9_helper.cpp:611, :692, :1306) and the skin shader for
        // `WantsSkinShader` while `mat_phong` is on (combine.y 2 or 3); both light in the pixel shader. Every other model
        // material takes `vertexlit_and_unlit_generic_vs20/vs30`, whose `DoLighting` lights the VERTEX
        // (`o.color.xyz`) and whose pixel shader multiplies the interpolated result (`diffuseLighting = i.color.rgb`,
        // vertexlit_and_unlit_generic_ps2x.fxc:344-348). bump.x is already 0 under `mat_bumpmap 0` (`SetMaterial`).
        bool LightsPerPixel()
        {
            return bump.x > 0.5f || phongFresnel.w > 0.5f || SkinShades();
        }

        // **Whether the glow is by the angle seen at** (B991): in the skin shader always (`skin_dx9_helper.cpp:246`), in the bump
        // shader without a detail (`vertexlitgeneric_dx9_helper.cpp:467`), and never in the shader that has neither a bump
        // map nor a warp, whose combo is none (`vertexlit_and_unlit_generic_ps2x.fxc`).
        bool SelfIllumByFresnel()
        {
            return selfIllumFresnel.w > 0.5f && (SkinShades() || (selfIllumFresnel.w < 1.5f && LightsPerPixel()));
        }

        // `bHasDiffuseWarp && !bHasSelfIllumFresnel` in the bump shader (`vertexlitgeneric_dx9_helper.cpp:714`); the skin shader has both.
        bool WarpsDiffuse()
        {
            return phongFresnel.w > 0.5f && (SkinShades() || !SelfIllumByFresnel());
        }

        // **`CosineTermInternal`'s N·L and its wrap** (common_vs_fxc.h:819-831): clamped at zero, or half-Lambert's
        // `(N·L * 0.5 + 0.5)^2`. No warp on this path: a warp takes the bump shader.
        float VertexCosineTerm(float nDotL)
        {
            float wrapped = nDotL * 0.5f + 0.5f;
            return HalfLambert() ? wrapped * wrapped : max(0.0f, nDotL);
        }

        // **The vertex shader's `DoLighting`, dynamic half** (common_vs_fxc.h:862-892; TF2's shipped
        // `vertexlit_and_unlit_generic_vs30` disassembled to the same loop): `AmbientLight( worldNormal )`, the cube by
        // the VERTEX normal, plus each light's `DoLightInternal` — colour times `CosineTermInternal` times
        // `VertexAttenInternal`. A directional light is `-cLightInfo.dir`, infinitely far (:817); the sun is one,
        // unattenuated. The static half, the colour mesh, is already per vertex (`baked`) and is added in the pixel
        // shader, where a sum of interpolants is the interpolant of the sum.
        float3 VertexLighting(float3 wpos, float3 normal, float4 atten)
        {
            float3 nSquared = normal * normal;
            int3 isNegative = (int3)(normal < 0.0f);

            float3 light = nSquared.x * ambientCube[isNegative.x].rgb +
                           nSquared.y * ambientCube[isNegative.y + 2].rgb +
                           nSquared.z * ambientCube[isNegative.z + 4].rgb;

            if (sunColour.w > 0.5f)
            {
                light += sunColour.rgb * VertexCosineTerm(dot(normal, -normalize(sunDirection.xyz)));
            }

            float lamps = localLightFalloff[0].w;

            [unroll]
            for (int lamp = 0; lamp < 4; lamp++)
            {
                if (lamps > lamp + 0.5f)
                {
                    float3 toward = localLightPosition[lamp].w > 0.5f
                        ? -normalize(localLightDirection[lamp].xyz)
                        : normalize(localLightPosition[lamp].xyz - wpos);

                    float attenuation = lamp == 0 ? atten.x : (lamp == 1 ? atten.y : (lamp == 2 ? atten.z : atten.w));

                    light += localLightColour[lamp].rgb * VertexCosineTerm(dot(normal, toward)) * attenuation;
                }
            }

            return light;
        }

        VsOut VsMain(VsIn input)
        {
            VsOut output;
            // **World space in, clip space out.** The vertices are uploaded once in the map's own
            // coordinates and this matrix is the only thing that changes when the view does, so a
            // resize costs 64 bytes instead of rebuilding a couple of million vertices.
            // Model space to world, then world to clip. The map's geometry passes an identity
            // model matrix, so it costs one multiply and keeps a single path for both.
            // **Blend toward the next baked frame before anything else.** Baking stores a pose
            // per animation frame; without this the model steps between them at the animation's
            // own frame rate, which for a pickup authored at ten frames a second is a visible
            // stutter against a sixty hertz display. A still model carries the same position in
            // both and blends to itself.
            float3 posed = lerp(input.pos, input.nextPos, frameBlend.x);
            float3 posedNormal = lerp(input.nrm, input.nextNrm, frameBlend.x);

            // A baked frame's normals are the bind pose's (PropModels does not turn them), so the tangent is too.
            float3 posedTangent = input.tangent.xyz;

            // A skinned model is moved by its bones instead of blended between baked frames. The
            // two are exclusive: a model is either baked or skinned, never both.
            if (skinning.x >= 1.0f)
            {
                // **The flex first, in model space, before the bones** — `ApplyMorph` (common_vs_fxc.h:384-387): the
                // position takes its delta, and the normal AND the tangent take the normal's delta (B513).
                float3 flexedPos = input.pos + input.flexPos;
                float3 flexedNrm = input.nrm + input.flexNrm;
                float3 flexedTangent = input.tangent.xyz + input.flexNrm;

                posed = SkinPosition(flexedPos, input.bones, input.weights, skinning.x);

                // The normal turns with the bones but is not translated by them, so it is skinned
                // about the origin and normalised afterwards.
                float3 boneOrigin = SkinPosition(float3(0.0f, 0.0f, 0.0f), input.bones, input.weights, skinning.x);
                posedNormal = normalize(SkinPosition(
                    flexedNrm, input.bones, input.weights, skinning.x) - boneOrigin);

                // **The tangent by the same blend matrix, rotation only** — `worldTangentS = mul3x3(
                // ( float3 )modelTangentS, ( const float3x3 )blendMatrix )` (common_vs_fxc.h:738). Its w is never
                // skinned: it is the binormal's handedness, applied after (:740).
                posedTangent = SkinPosition(flexedTangent, input.bones, input.weights, skinning.x) - boneOrigin;
            }

            float4 world = mul(float4(posed, 1.0f), model);
            output.pos = mul(world, viewProjection);
            output.wpos = world.xyz;
            output.clip = dot(float4(world.xyz, 1.0f), clipPlane);

            // **Valve's own shape, transcribed from `cloak_vs20.fxc:105`:**
            //
            //     o.lightAtten = float4(0,0,0,0);
            //     #if ( NUM_LIGHTS > 0 )
            //         o.lightAtten.x = GetVertexAttenForLight( worldPos, 0, false );
            //     #endif
            //     ... and so on to .w
            //
            // Written out by swizzle with a literal light number, never a loop over an index. This
            // was written as a loop first and it does not compile — `output.lampAtten[i]` indexes a
            // vector by a variable, which HLSL cannot use as an l-value (X3500), and the early-out
            // inside stops the forced unroll (X3511). Reading Valve's shader first would have
            // skipped that entirely, which is the whole argument for reading it first.
            //
            // The count is dynamic here where theirs is a compile-time permutation; see the
            // `localLightFalloff` comment for why, and for what that does and does not change.
            float lamps = localLightFalloff[0].w;

            output.lampAtten = float4(0.0f, 0.0f, 0.0f, 0.0f);

            if (lamps > 0.5f)
            {
                output.lampAtten.x = LampAttenuation(0, world.xyz);

                if (lamps > 1.5f)
                {
                    output.lampAtten.y = LampAttenuation(1, world.xyz);

                    if (lamps > 2.5f)
                    {
                        output.lampAtten.z = LampAttenuation(2, world.xyz);

                        if (lamps > 3.5f)
                        {
                            output.lampAtten.w = LampAttenuation(3, world.xyz);
                        }
                    }
                }
            }
            // **Both coordinate sets, from one incoming pair, exactly as the engine builds them.**
            // The coordinate is extended to a float4 with w = 1 so the transform's fourth column
            // translates — that is what a scrolling material writes into, and with an identity
            // transform this is the coordinate unchanged.
            float4 coordinate = float4(input.uv, 0.0f, 1.0f);

            output.uv = float2(dot(coordinate, baseTransform0), dot(coordinate, baseTransform1));
            output.uv2 = float2(dot(coordinate, secondTransform0), dot(coordinate, secondTransform1));
            output.luv = input.luv;
            output.a = input.a;
            output.vc = input.vc;
            output.baked = input.baked;

            // The normal is in the model's own space, so it turns with the model. Rotation only:
            // the translation would move a direction, and the scale cancels once it is normalised.
            output.nrm = normalize(mul(float4(posedNormal, 0.0f), model).xyz);

            // Normalised, as skin_vs20.fxc:112 does — studiomdl leaves a degenerate-UV tangent short (0.135 measured,
            // StudioVerticesTests). A vertex with no tangent keeps w zero and a zero direction.
            float3 worldTangent = mul(float4(posedTangent, 0.0f), model).xyz;
            output.tangent = input.tangent.w != 0.0f && dot(worldTangent, worldTangent) > 0.0f
                ? float4(normalize(worldTangent), input.tangent.w)
                : float4(0.0f, 0.0f, 0.0f, 0.0f);
            output.ls = input.ls;

            // B722: a cube-lit model on the vertex-lit path takes its diffuse here, by the vertex normal. Skipped where PsMain
            // would not read it: no cube (world brushes, water), an unlit or modulating shader (combine.w, whose diffuse is
            // that constant), `mat_fullbright 1` (surfaceColours.w 1 replaces the light), and the two debug views that return
            // before lighting (debugModes.z, .w). The cloak and refract passes bind other pixel shaders over this one and
            // cannot be told apart here (same material constants); for them the sum is computed and unread.
            bool fullbright = surfaceColours.w > 0.5f && surfaceColours.w < 1.5f;
            bool returnsEarly = debugModes.z > 0.5f || debugModes.w > 0.5f;

            output.vertexLight = ambientCube[0].w > 0.5f && combine.w < 0.5f && !fullbright && !returnsEarly && !LightsPerPixel()
                ? VertexLighting(world.xyz, output.nrm, output.lampAtten)
                : float3(0.0f, 0.0f, 0.0f);
            return output;
        }

        // g_localBumpBasis from Valve's bumpvects.h, to the float. Hard-coded there rather than
        // computed, so copied rather than derived.
        static const float3 bumpBasis[3] =
        {
            float3( 0.81649661064147949f,  0.0f,                0.57735025882720947f),
            float3(-0.40824821591377258f,  0.70710676908493042f, 0.57735025882720947f),
            float3(-0.40824821591377258f, -0.70710676908493042f, 0.57735025882720947f),
        };

        // Mixes the three directional lightmaps for one surface normal. Transcribed from
        // lightmappedgeneric_ps2_3_x.h; the managed BumpedLight carries the same arithmetic and is
        // where it is actually tested.
        float3 CombineBumped(float3 normal, float3 first, float3 second, float3 third, bool ssbump)
        {
            if (ssbump)
            {
                // An ssbump texel already holds three weights: no dots, no squaring, and
                // deliberately no normalising, so weights summing to two give twice the light.
                return normal.x * first + normal.y * second + normal.z * third;
            }

            float3 weights;
            weights.x = saturate(dot(normal, bumpBasis[0]));
            weights.y = saturate(dot(normal, bumpBasis[1]));
            weights.z = saturate(dot(normal, bumpBasis[2]));
            weights *= weights;

            float total = weights.x + weights.y + weights.z;

            if (total <= 0.0f)
            {
                // Valve divides here unchecked and a GPU returns NaN, which spreads through the
                // frame as a pixel nothing explains. Costs one comparison.
                return float3(0.0f, 0.0f, 0.0f);
            }

            float3 mixed = weights.x * first + weights.y * second + weights.z * third;

            // **The division is what makes this a mix rather than a scale.** The three squared
            // weights come to a third for a normal straight out of the surface, so without it the
            // wall ripples with light rather than with shape.
            return mixed / total;
        }

        // **Which way a directional light is from a surface point, as TF2's pixel shader sees it** (B721). Not against its
        // travel: the shader API commits a directional light's position as `lightingOrigin - Direction * 10000.0`
        // (`shaderapidx9.dll` `FUN_180015a70`, the constant `0x461c4000`), and the pixel shader takes
        // `normalize( pos - worldPos )` for it as for any light (common_vertexlitgeneric_dx9.h:132, :149). So the light
        // turns by up to size/10000 radians across a model. The vertex shader's attenuation keeps it unattenuated.
        //
        // **Only the per-pixel path reaches this.** A material off `LightsPerPixel` takes its diffuse from the vertex shader
        // (B722, `VertexLighting`), whose `CosineTermInternal` takes a directional light as `-cLightInfo.dir`
        // (common_vs_fxc.h:814-817), infinitely far, as the engine's vertex-lit shader does.
        float3 DirectionalToward(float3 travel, float3 wpos)
        {
            return normalize(lightingOrigin.xyz - normalize(travel) * 10000.0f - wpos);
        }

        // **Which way a lamp is from a surface point.** `CosineTermInternal` (common_vs_fxc.h:814-817):
        // toward the light, or for a directional one DirectionalToward. One function for the diffuse and
        // the highlight, because the engine's pixel shader gives both the same
        // `normalize( pos - worldPos )` (common_vertexlitgeneric_dx9.h:132, :149) — a lamp lights and
        // shines from one direction.
        float3 LampToward(int lamp, float3 wpos)
        {
            return localLightPosition[lamp].w > 0.5f
                ? DirectionalToward(localLightDirection[lamp].xyz, wpos)
                : normalize(localLightPosition[lamp].xyz - wpos);
        }

        // **`LightMapSample`** (common_lightmappedgeneric_fxc.h:195-224, B679): one bilinear tap, or with r_lightmap_bicubic
        // (debugModes2.z) four bilinear taps placed and weighted to make a cubic B-spline. Valve's page size is the literal
        // 1024 x 512 its lightmap pages are; this atlas states its own, which is the same quantity.
        float BicubicW0(float a) { return (1.0f / 6.0f) * (a * (a * (-a + 3.0f) - 3.0f) + 1.0f); }
        float BicubicW1(float a) { return (1.0f / 6.0f) * (a * a * (3.0f * a - 6.0f) + 4.0f); }
        float BicubicW2(float a) { return (1.0f / 6.0f) * (a * (a * (-3.0f * a + 3.0f) + 3.0f) + 1.0f); }
        float BicubicW3(float a) { return (1.0f / 6.0f) * (a * a * a); }

        float3 LightMapSample(float2 uv)
        {
            if (debugModes2.z < 0.5f)
            {
                return lightMap.Sample(lightmapSampler, uv).rgb;
            }

            float width;
            float height;
            lightMap.GetDimensions(width, height);

            float2 size = float2(width, height);
            float2 texel = float2(1.0f, 1.0f) / size;
            float2 coord = uv * size + float2(0.5f, 0.5f);
            float2 iuv = floor(coord);
            float2 fuv = frac(coord);

            float g0x = BicubicW0(fuv.x) + BicubicW1(fuv.x);
            float g1x = BicubicW2(fuv.x) + BicubicW3(fuv.x);
            float h0x = -1.0f + BicubicW1(fuv.x) / (BicubicW0(fuv.x) + BicubicW1(fuv.x));
            float h1x = 1.0f + BicubicW3(fuv.x) / (BicubicW2(fuv.x) + BicubicW3(fuv.x));
            float h0y = -1.0f + BicubicW1(fuv.y) / (BicubicW0(fuv.y) + BicubicW1(fuv.y));
            float h1y = 1.0f + BicubicW3(fuv.y) / (BicubicW2(fuv.y) + BicubicW3(fuv.y));

            float2 p0 = (float2(iuv.x + h0x, iuv.y + h0y) - float2(0.5f, 0.5f)) * texel;
            float2 p1 = (float2(iuv.x + h1x, iuv.y + h0y) - float2(0.5f, 0.5f)) * texel;
            float2 p2 = (float2(iuv.x + h0x, iuv.y + h1y) - float2(0.5f, 0.5f)) * texel;
            float2 p3 = (float2(iuv.x + h1x, iuv.y + h1y) - float2(0.5f, 0.5f)) * texel;

            return ((BicubicW0(fuv.y) + BicubicW1(fuv.y)) *
                        (g0x * lightMap.Sample(lightmapSampler, p0).rgb + g1x * lightMap.Sample(lightmapSampler, p1).rgb)) +
                   ((BicubicW2(fuv.y) + BicubicW3(fuv.y)) *
                        (g0x * lightMap.Sample(lightmapSampler, p2).rgb + g1x * lightMap.Sample(lightmapSampler, p3).rgb));
        }

        // **One local light's diffuse contribution — Valve's PixelShaderDoGeneralDiffuseLight.**
        // `common_vertexlitgeneric_dx9.h:124`: normalise the direction here, take the DiffuseTerm
        // against the normal, and multiply by the attenuation the vertex shader handed over.
        //
        // Zero attenuation covers both an empty slot and a light culled by range, so this tests one
        // number rather than re-reading the flag and the cutoff.
        float3 LampDiffuse(int lamp, float attenuation, float3 wpos, float3 normal)
        {
            if (attenuation <= 0.0f)
            {
                return float3(0.0f, 0.0f, 0.0f);
            }

            float towards = dot(normal, LampToward(lamp, wpos));

            // The same DiffuseTerm the sun takes, so a half-Lambert material shades both the same
            // way — Valve applies it inside DoLightInternal for every light, warp included.
            bool warping = WarpsDiffuse();
            float wrapped = saturate(towards * 0.5f + 0.5f);

            float falloff = HalfLambert()
                ? (warping ? wrapped : wrapped * wrapped)
                : saturate(towards);

            float3 direct = warping
                ? 2.0f * lightWarp.Sample(lightWarpSampler, float2(falloff, 0.5f)).rgb
                : float3(falloff, falloff, falloff);

            return localLightColour[lamp].rgb * attenuation * direct;
        }

        // **One light's highlight and rim — Valve's SpecularAndRimTerms** (common_vertexlitgeneric_dx9.h:167),
        // given the light's colour already times its attenuation, which is how
        // `PixelShaderDoSpecularLight` hands it over (:255). The rim takes its own exponent on the same
        // L·R with the same N·L mask, and only for a material that has one (`bDoRimLighting`, :192).
        void SpecularAndRimTerms(
            float3 normal, float3 mirrored, float3 toward, float exponent, float3 colour,
            inout float3 specularLighting, inout float3 rimLighting)
        {
            float lDotR = saturate(dot(mirrored, toward));

            // **Masked by N·L, which is the half easy to drop.** Without it a highlight appears on the
            // side of the model facing AWAY from the light, which reads as a material property rather
            // than as a defect.
            float facing = saturate(dot(normal, toward));

            specularLighting += pow(lDotR, exponent) * facing * colour;

            if (rimControl.z > 0.5f)
            {
                rimLighting += pow(lDotR, rimControl.x) * facing * colour;
            }
        }

        // **Valve's FinalOutput fog, last of everything** (common_ps_fxc.h:366): CalcRangeFog on the PROJECTED
        // z — `saturate( min( maxdensity, z * OORange - startOverRange ) )` — then BlendPixelFog's lerp by the
        // factor SQUARED. Our projection is D3D's, as Source's is, so clip z is the same `flProjPosZ` the
        // engine's vertex shader writes. fogColour.w 2 is RANGE_RADIAL: CalcRadialFog_NonFixedFunction
        // (common_fxc.h:334) takes the straight-line distance from the eye instead. `mode` is the material's
        // fog mode — 0 toward the fog colour, 1 toward black, 2 none.
        //
        // **FinalOutput's TONEMAP_SCALE_LINEAR first** (:348-350): the colour times LINEAR_LIGHT_SCALE, then the fog. The
        // fog colour is taken at the same scale: shaderapi's c29 upload multiplies g_LinearFogColor by the tone-map scale
        // under HDR_TYPE_INTEGER unless the shader disabled fog gamma correction (shaderapidx9.dll 0x180025a50, B653).
        //
        // **`toneMapScaleNone` (tintControl.w), not the fog mode, decides the scale** (B635): `Modulate` and `DecalModulate`
        // both end in `FinalOutput( …, TONEMAP_SCALE_NONE )` (modulate_ps2x.fxc:37, decalmodulate_ps2x.fxc:44), which leaves
        // the colour alone (common_ps_fxc.h:356-358). Their output is a multiplier on the framebuffer, not light, so scaling
        // it multiplied the floor under every scorch's neutral surround by the exposure: straight-edged dark squares. It
        // was keyed on fog mode 2 first; the two are apart so the fog ponytail on the C# side cannot move the scale.
        float ToneMapScale(float toneMapScaleNone)
        {
            return toneMapScaleNone > 0.5f ? 1.0f : debugModes2.y;
        }

        // **A modulating material fogs toward a grey of 128/255** (B637): `FogToGrey()` under DecalModulate and `$mod2x`,
        // `FogToOOOverbright()` under plain Modulate (DecalModulate_dx9.cpp:79-80, modulate_dx9.cpp:201-209), both r = g = b
        // = 128. What reaches g_LinearFogColor (shaderapidx9.dll, read in the plan doc 2026-11-02-modulate-fog-plan.md):
        // range fog passes 128/255 as it is (these shaders write without sRGB); height fog ALWAYS takes it to linear, for
        // DecalModulate too (the conversion precedes the gamma-correction flag's only test); and either is multiplied by the
        // tone-map scale under integer HDR UNLESS the shader disabled fog gamma correction, which only DecalModulate does.
        // Mode 3 is Modulate (scaled), mode 4 DecalModulate (unscaled, and its factor first takes
        // `pow( saturate( fogFactor ), 0.4f )`, decalmodulate_ps2x.fxc:42). The output is a gamma value (B641), so the lerp
        // is in gamma as Valve's is. Mode 2, none, is `$nofog`'s (B1233) and the `Wireframe` shader's (B788).
        static const float StoredGrey = 128.0f / 255.0f;

        // Under height fog the grey is 128/255 through the height-fog branch's conversion, which follows `r_shader_srgb`
        // (the sRGB decode at 0, pow 2.2 at 1): uploaded in heightFogColour.w by WorldRenderer.PackHeightFog (fog-open-items).

        bool Fogs(float mode)
        {
            return mode < 1.5f || mode > 2.5f;
        }

        // `grey` is the grey as this fog type delivers it; `colour` the scene's or the volume's fog colour.
        float3 FogTarget(float mode, float3 colour, float grey)
        {
            float scaledGrey = mode > 3.5f ? grey : grey * debugModes2.y;

            return mode > 2.5f ? float3(scaledGrey, scaledGrey, scaledGrey)
                : mode > 0.5f ? float3(0.0f, 0.0f, 0.0f)
                : colour;
        }

        float ModulateFogFactor(float factor, float mode)
        {
            return mode > 3.5f ? pow(saturate(factor), 0.4f) : factor;
        }

        float3 PixelFog(float3 lit, float3 wpos, float mode, float toneMapScaleNone)
        {
            lit *= ToneMapScale(toneMapScaleNone);

            if (fogColour.w > 0.5f && Fogs(mode))
            {
                // Modulate (mode 3) never fogs radially: it calls the z-only CalcPixelFogFactor (modulate_ps2x.fxc:36),
                // which turns RANGE_RADIAL into RANGE (common_ps_fxc.h:272-273). DecalModulate's float3 call keeps it.
                bool radial = fogColour.w > 1.5f && abs(mode - 3.0f) > 0.5f;
                float projZ = radial
                    ? distance(eyePosition.xyz, wpos)
                    : mul(float4(wpos, 1.0f), viewProjection).z;
                float fogFactor = ModulateFogFactor(saturate(min(fogParams.z, (projZ * fogParams.w) - fogParams.x)), mode);
                lit = lerp(lit, FogTarget(mode, fogColour.rgb * debugModes2.y, StoredGrey), fogFactor * fogFactor);
            }

            return lit;
        }

        // `CalcWaterFogAlpha`, common_ps_fxc.h:213, verbatim: how much of the eye-to-point distance is under
        // the water, times the projected z over the fog range.
        float WaterFogAlpha(float3 wpos)
        {
            float depthFromWater = heightFog.y - wpos.z;
            float depthFromEye = eyePosition.z - wpos.z;
            float f = saturate(depthFromWater * (1.0f / depthFromEye));
            float projZ = mul(float4(wpos, 1.0f), viewProjection).z;

            return saturate(f * projZ * heightFog.w);
        }

        // FinalOutput's alpha (common_ps_fxc.h:364-367): in the main view and the 3D sky the depth, `DepthToDestAlpha`, and elsewhere what the shader made.
        // `Eyes`, `Teeth` and `Water` end so whatever they draw over; none of them knows a water fog factor.
        float DepthOr(float3 wpos, float own)
        {
            return heightFog.z > 0.5f ? saturate(SoftParticleDepth(mul(float4(wpos, 1.0f), viewProjection).z)) : own;
        }

        // The world's and the models' shaders have one more, `WRITEWATERFOGTODESTALPHA`: under a height fog its factor. Where a view asks for both, only
        // the water's intersection view, the world's and the skin shader keep the factor (lightmappedgeneric_ps2_3_x.h:570, skin_ps20b.fxc:377) and the
        // generic one writes its depth over it (vertexlit_and_unlit_generic_ps2x.fxc:502-504); UnlitTwoTexture knows no factor (:73). All for a
        // `bFullyOpaque` draw alone: "can't write a special value to dest alpha if we're actually using as-intended alpha"
        // (lightmappedgeneric_dx9_helper.cpp:907-918).
        float DestinationAlpha(float3 wpos, float mode, float own)
        {
            if (opaqueDraw.x < 0.5f)
            {
                return own;
            }

            bool fogged = heightFog.x > 0.5f && opaqueDraw.y < 1.5f;

            if (fogged && (opaqueDraw.y > 0.5f || heightFog.z < 0.5f))
            {
                // Asked of the scene's fog alone (`bWriteWaterFogToAlpha`, lightmappedgeneric_dx9_helper.cpp:914), so a material
                // with no fog writes its factor too, which is 0: `SetPixelShaderFogParams` hands it (0, fog z, 1, 0)
                // (shaderapidx9.dll 0x180022dc0, B1233).
                return Fogs(mode) ? WaterFogAlpha(wpos) : 0.0f;
            }

            return DepthOr(wpos, own);
        }

        // **FinalOutput's fog as the view sets it** (common_ps_fxc.h:345-373): in a refraction view under a water volume,
        // PIXEL_FOG_TYPE_HEIGHT — `CalcWaterFogAlpha` blended UNSQUARED toward the volume's colour (:295-298) — and the
        // range fog (PixelFog) otherwise. Every lit shader takes it, the faces included (B725 5b), so it is one function.
        float3 ViewFog(float3 lit, float3 wpos, float mode, float toneMapScaleNone)
        {
            if (heightFog.x > 0.5f && Fogs(mode))
            {
                return lerp(lit, FogTarget(mode, heightFogColour.rgb, heightFogColour.w), ModulateFogFactor(WaterFogAlpha(wpos), mode))
                    * ToneMapScale(toneMapScaleNone);
            }

            return PixelFog(lit, wpos, mode, toneMapScaleNone);
        }

        // **`refract_ps2x.fxc` for a model** (B506): the strip pass's port (DetailSpriteRenderer.PsRefract, B476) over
        // the model vertex shader. MODEL=1 changes only the vertex shader's skinning; with no CUBEMAP the pixel shader
        // never reads the tangent frame. vRefractXYW / w is the pixel's place in the frame, SV_POSITION over the
        // viewport. No $model material sets $vertexcolormodulate (refract-census), so COLORMODULATE is 0.
        cbuffer RefractModel : register(b5)
        {
            float4 refractModelTint;    // linear $refracttint, $refractamount
            float4 refractModelFlags;   // BLUR, REFRACTTINTTEXTURE, PIXELFOGTYPE on, -
            float4 refractModelFrame;   // viewport width, height, left, top
        };

        Texture2D refractNormalMap : register(t12);
        Texture2D refractFrameCopy : register(t13);
        Texture2D refractTintMap   : register(t14);

        float4 PsRefractModel(VsOut input) : SV_TARGET
        {
            float4 vNormal = refractNormalMap.Sample(firstOwnSampler, input.uv);
            vNormal.xyz = vNormal.xyz * 2.0f - 1.0f;

            float3 refractTintColor = refractModelFlags.y > 0.5f
                ? 2.0f * refractModelTint.rgb * refractTintMap.Sample(secondOwnSampler, input.uv).rgb
                : refractModelTint.rgb;

            float2 vRefractTexCoordNoWarp = (input.pos.xy - refractModelFrame.zw) / refractModelFrame.xy;
            float2 vRefractTexCoord = vNormal.xy * (vNormal.a * refractModelTint.w) + vRefractTexCoordNoWarp;
            float3 result;

            if (refractModelFlags.x > 0.5f)
            {
                const float blur = 1.0f / 512.0f;
                const float halfBlur = 0.5f * blur;
                result  = refractFrameCopy.Sample(clampSampler, vRefractTexCoord - float2(halfBlur, halfBlur)).rgb * 0.4444444f;
                result += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(blur, -halfBlur)).rgb * 0.2222222f;
                result += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-halfBlur, blur)).rgb * 0.2222222f;
                result += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(blur, blur)).rgb * 0.1111111f;
                result *= refractTintColor;
            }
            else
            {
                result = refractFrameCopy.Sample(clampSampler, vRefractTexCoord).rgb * refractTintColor;
            }

            // FinalOutput( …, TONEMAP_SCALE_NONE ): the RESULT takes no light scale, but the fog colour does. shaderapi
            // multiplies c29 by the tone-map scale on the CPU (0x180025c98-0x180025cd7) unless the shader disabled fog gamma
            // correction, and Refract does not (refract_dx9_helper.cpp:213, DefaultFog). B653 review.
            if (refractModelFlags.z > 0.5f && fogColour.w > 0.5f)
            {
                float projZ = fogColour.w > 1.5f
                    ? distance(eyePosition.xyz, input.wpos)
                    : mul(float4(input.wpos, 1.0f), viewProjection).z;
                float fogFactor = saturate(min(fogParams.z, (projZ * fogParams.w) - fogParams.x));
                result = lerp(result, fogColour.rgb * debugModes2.y, fogFactor * fogFactor);
            }

            return float4(result, vNormal.a);
        }

        // **`PerformScreenOverlay`'s power-of-two branch** (viewrender.cpp:1228-1240): `DrawScreenSpaceRectangle( mat,
        // 0, 0, w, h, 0, 0, sw - 1, sh - 1, sw, sh )` over the 1024² copy, so the rectangle's texcoords run from half a
        // texel step inside 0 to as far inside 1 (ScreenRectangle.Edges; 0 to 1023/1024 until 2026-11-10) — through
        // `$bumptransform` (refract_vs20's BUMPTRANSFORM) into the normal map. PsRefractModel then
        // places each pixel in the frame by SV_POSITION, which is the rectangle's own projection.
        // **Whether this draw's target view stores gamma values** (B641 review): x is 1 only while a modulating run, or water's reflection without HDR (B1223), is drawn
        // through the target's non-sRGB twin (`UseGammaTarget`). Unbound, it reads zero: the linear path, never a double
        // encode through an sRGB view.
        cbuffer GammaOutput : register(b7)
        {
            float4 gammaOutput;
        };

        // `$distancealpha`'s c5 to c9 (B1099), bound with a material that has it.
        cbuffer DistanceAlphaShape : register(b9)
        {
        """ + DistanceAlphaShader.Fields + """
        };
        """ + DistanceAlphaShader.Source + """

        cbuffer ScreenOverlay : register(b6)
        {
            float4 overlayBump0;
            float4 overlayBump1;
            // The texcoords at the screen's left, top, right and bottom edges: `DrawScreenSpaceRectangle`'s
            // (ScreenRectangle.Edges, materialsystem.dll 0x18007e980).
            float4 overlayEdges;
            // x: LINEAR_LIGHT_SCALE, for the one overlay that is light and not a picture of the frame (PsScreenProduct).
            float4 overlayScale;
        };

        VsOut VsScreenOverlay(uint id : SV_VertexID)
        {
            VsOut output = (VsOut)0;
            float2 corner = float2((id << 1) & 2, id & 2);

            output.pos = float4(corner * float2(2.0f, -2.0f) + float2(-1.0f, 1.0f), 0.0f, 1.0f);

            float4 texCoord = float4(overlayEdges.xy + corner * (overlayEdges.zw - overlayEdges.xy), 0.0f, 1.0f);

            output.uv = float2(dot(texCoord, overlayBump0), dot(texCoord, overlayBump1));
            output.uv2 = texCoord.xy;
            output.a = overlayScale.x;
            return output;
        }

        // A VGUI quad drawn with a `Refract` material (B998), from VguiRenderer's own vertex.
        struct VsVguiIn { float2 pos : POSITION; float2 uv : TEXCOORD0; float4 col : COLOR; float2 detailUv : TEXCOORD1; };

        VsOut VsVguiRefract(VsVguiIn input)
        {
            VsOut output = (VsOut)0;
            output.pos = float4(input.pos, 0.0f, 1.0f);

            // `$bumptransform`, which mirrors the scope's quarters (refract_vs20.fxc's vBumpTexCoord).
            float4 texCoord = float4(input.uv, 0.0f, 1.0f);

            output.uv = float2(dot(texCoord, overlayBump0), dot(texCoord, overlayBump1));
            return output;
        }

        // **`render->ViewDrawFade( white, material )`** (viewrender.cpp:1242-1246), for an overlay needing no frame copy:
        // the base texture over the screen, blended by its alpha. Only effects/stealth_overlay reaches it, whose base is
        // black throughout — so the engine's lighting of the fade quad, closed in engine.dll, multiplies zero.
        // Also **`DrawUnderwaterOverlay`'s plain rectangle** (viewrender.cpp:1332-1338, B660): an `UnlitGeneric` material's
        // base texture over the screen, its blend set by the draw; the error material is one (materialsystem.dll 0x180012b00).
        float4 PsScreenFade(VsOut input) : SV_TARGET
        {
            return albedoMap.Sample(baseSampler, input.uv);
        }

        // **`ViewDrawFade` with an `UnlitTwoTexture`** (unlittwotexture_ps2x.fxc:67-73, B1312): the two textures' product, in the white
        // the fade modulates by, then `FinalOutput( …, TONEMAP_SCALE_LINEAR )`; the first texture's coordinates scroll, the second's do not.
        // *Interpolated*: no fog, as over every other overlay here.
        float4 PsScreenProduct(VsOut input) : SV_TARGET
        {
            float3 product = albedoMap.Sample(baseSampler, input.uv).rgb * blendMap.Sample(blendSampler, input.uv2).rgb;

            return float4(product * input.a, 1.0f);
        }

        // **`cloak_blended_pass_ps2x.fxc`**, VertexLitGeneric's cloak pass, over the model vertex shader. It shares the
        // refract cbuffer: refractModelTint is $cloakcolortint (rgb, set raw — SetPixelShaderConstant, not the
        // gamma-to-linear variant) and $refractamount (w); refractModelFlags.x is $cloakfactor, .y the BUMPMAP combo.
        // **The tangent frame, Valve's `Vec3TangentToWorld`** (common_fxc.h:1135), with the binormal rebuilt as
        // `cross( i.vWorldNormal.xyz, i.vWorldTangent.xyz ) * i.vWorldTangent.w` (vertexlit_and_unlit_generic_bump_ps2x.fxc:347,
        // the same vector SkinPositionNormalAndTangentSpace builds at common_vs_fxc.h:740). Returned unnormalised, as theirs.
        float3 TangentToWorld(float3 tangentSpace, float3 normal, float4 tangent)
        {
            float3 binormal = cross(normal, tangent.xyz) * tangent.w;
            return tangentSpace.x * tangent.xyz + tangentSpace.y * binormal + tangentSpace.z * normal;
        }

        // The BUMPMAP combo rotates the normal map by the mesh's tangent frame (`mul( i.mTangentSpaceTranspose,
        // vTangentNormal.xyz )`, cloak_blended_pass_ps2x.fxc:56), as since B508's tangent leftover. A model whose `.vvd`
        // carries no tangent array keeps the screen-derivative cotangent frame of the same surface as its fallback.
        float4 PsCloakModel(VsOut input) : SV_TARGET
        {
            float cloakFactor = saturate(refractModelFlags.x);
            float3 vWorldNormal = normalize(input.nrm);

            if (refractModelFlags.y > 0.5f && input.tangent.w != 0.0f)
            {
                // Unnormalised, as Valve's: the frame's T, B, N are unit and the texel decodes to roughly unit.
                float3 vTangentNormal = bumpMap.Sample(bumpSampler, input.uv).xyz * 2.0f - 1.0f;
                vWorldNormal = TangentToWorld(vTangentNormal, vWorldNormal, input.tangent);
            }
            else if (refractModelFlags.y > 0.5f)
            {
                float3 vTangentNormal = bumpMap.Sample(bumpSampler, input.uv).xyz * 2.0f - 1.0f;
                float3 dp1 = ddx(input.wpos);
                float3 dp2 = ddy(input.wpos);
                float2 duv1 = ddx(input.uv);
                float2 duv2 = ddy(input.uv);
                float3 dp2perp = cross(dp2, vWorldNormal);
                float3 dp1perp = cross(vWorldNormal, dp1);
                float3 tangent = dp2perp * duv1.x + dp1perp * duv2.x;
                float3 binormal = dp2perp * duv1.y + dp1perp * duv2.y;
                float invmax = rsqrt(max(max(dot(tangent, tangent), dot(binormal, binormal)), 1e-20f));
                vWorldNormal = tangent * invmax * vTangentNormal.x + binormal * invmax * vTangentNormal.y +
                    vWorldNormal * vTangentNormal.z;
            }

            // c0/c1: the first two rows of ( View * Proj ) transposed — the normal's clip-space x and y.
            float2 vProjNormal = mul(float4(vWorldNormal, 0.0f), viewProjection).xy;

            float2 vRefractTexCoordNoWarp = (input.pos.xy - refractModelFrame.zw) / refractModelFrame.xy;
            float2 vRefractTexCoord = vProjNormal * lerp(refractModelTint.w, 0.0f, cloakFactor) + vRefractTexCoordNoWarp;

            float flBlurAmount = lerp(0.05f, 0.0f, cloakFactor);
            float3 cRefract = refractFrameCopy.Sample(clampSampler, vRefractTexCoord).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-0.0876f,  0.9703f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2( 0.4802f,  0.5651f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2( 0.1851f,  0.1580f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-0.2616f, -0.0617f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-0.5477f, -0.6603f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-0.5325f,  0.0711f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2(-0.0751f, -0.8954f) * flBlurAmount).rgb;
            cRefract += refractFrameCopy.Sample(clampSampler, vRefractTexCoord + float2( 0.6384f,  0.4054f) * flBlurAmount).rgb;
            cRefract /= 9.0f;

            // The Fresnel term reads the interpolated vertex normal, never the bumped one.
            float flFresnel = 1.0f - saturate(dot(input.nrm, normalize(eyePosition.xyz - input.wpos)));
            float flCloakLerpFactor = saturate(lerp(1.0f, flFresnel - 1.35f, cloakFactor));
            flCloakLerpFactor = 1.0f - smoothstep(0.4f, 0.425f, flCloakLerpFactor);

            cRefract *= lerp(flFresnel * 0.4f + 0.8f, 1.0f, cloakFactor * cloakFactor);

            float fColorTintStrength = saturate((cloakFactor - 0.75f) * 4.0f);
            cRefract *= lerp(refractModelTint.rgb, float3(1.0f, 1.0f, 1.0f), fColorTintStrength);

            // FinalOutput( result, 0, PIXEL_FOG_TYPE_NONE, TONEMAP_SCALE_NONE ).
            return float4(cRefract, flCloakLerpFactor);
        }

        // **A model's shading normal: the normal map through the mesh's tangent frame** (B170's tangent leftover).
        // Every lit term reads it — the ambient cube, the sun, the lamps, phong, the rim and the envmap — as
        // `worldSpaceNormal` feeds all of them in skin_ps20b.fxc:207-:220 and vertexlit_and_unlit_generic_bump_ps2x.fxc:177.
        //
        // The vertex normal, unchanged, where Valve's frame would return it or there is no frame:
        // - no $bumpmap (bump.x), or an ssbump (bump.y), which a model shader never decodes as a normal;
        // - $phong with $basemapalphaphongmask (phongControl.z, .w) — `lerp( normal, float3(0, 0, 1), g_fBaseMapAlphaPhongMask )`
        //   (skin_ps20b.fxc:199) is the flat normal, which the frame turns back into N;
        // - a vertex with no tangent (w zero): water, and a `.vvd` with no tangent array.
        float3 ModelShadingNormal(VsOut input)
        {
            if (input.tangent.w == 0.0f || bump.x < 0.5f || bump.y > 0.5f ||
                (phongControl.z > 0.5f && phongControl.w > 0.5f))
            {
                return input.nrm;
            }

            float3 tangentSpace = bumpMap.Sample(bumpSampler, input.uv).xyz * 2.0f - 1.0f;
            return normalize(TangentToWorld(tangentSpace, normalize(input.nrm), input.tangent));
        }

        // The bump texel a lightmapped surface lights and masks with. The second map is decoded exactly as the first
        // (`BUMPMAP == 2` raw, otherwise DecompressNormal, :353-356) and the decode is affine, so mixing the texels
        // and decoding once is `lerp( vNormal, vNormal2, blendfactor )`. Mode 3 mixes the alpha too:
        // `if ( FANCY_BLENDING && bNormalMapAlphaEnvmapMask ) vNormal = lerp( vNormal, vNormal2, blendfactor);` (:376-383).
        float4 BumpTexel(float2 uv, float blendfactor)
        {
            float4 texel = bumpMap.Sample(bumpSampler, uv);

            if (bump.x > 1.5f)
            {
                float4 second = bumpMap2.Sample(bump2Sampler, uv);

                texel.rgb = lerp(texel.rgb, second.rgb, blendfactor);

                if (bump.x > 2.5f)
                {
                    texel.a = lerp(texel.a, second.a, blendfactor);
                }
            }

            return texel;
        }

        float4 PsMain(VsOut input) : SV_TARGET
        {
            // **Two textures mixed by the vertex's alpha, which is what terrain is.** A
            // WorldVertexTransition material carries dirt and grass, and a displacement's vertices
            // say how much of each. Where a material has only one texture the second is bound to
            // the same image, so the mix is an identity and costs a sample.
            float4 first = albedoMap.Sample(baseSampler, input.uv);

            // Sampled with its OWN coordinate, which is the point of carrying two: the beam's
            // stripes scroll across a colour that stays put.
            float4 second = blendMap.Sample(blendSampler, input.uv2);
            // **The height cut was clipped here until 2026-08-26** (B213). Its own comment said
            // "the cut is on depth, which is height" — an equivalence that holds ONLY under the
            // orthographic top-down projection D98 deleted. Under a perspective camera `pos.z` is
            // distance from the eye, so the control cut away whatever was nearest rather than
            // whatever was highest, which is why the owner's verdict was that it "never worked in
            // the first place".
            //
            // `surfaceColours.y` is `mat_phong` now (B170). It was reserved and read by nothing when
            // the height cut went, and it is the right home for a material-feature switch because
            // this register already holds `mat_fullbright` (`.z`, once `mat_specular`, is reserved since
            // B720 part 5: the bind decides that per material). It is still always
            // WRITTEN rather than skipped: the tail of a mapped buffer holds whatever the last frame
            // put there (`docs/memory/padding-is-not-zero.md`), and a component that is sometimes
            // not written is a switch that sometimes turns itself on.

            // **Multiplied for UnLitTwoTexture, mixed by vertex alpha for everything else.** Valve's
            // shader is `baseColor * baseColor2 * g_DiffuseModulation`, and a capture point's beam
            // is exactly that: scrolling stripes times a team colour. Mixed by alpha instead, the
            // beam is whichever of the two the vertices ask for — which is how it came out as a
            // grey striped column on BLU, whose material happens to name the stripes first.
            // Valve's line is `baseColor * baseColor2 * g_DiffuseModulation`, so the modulation
            // colour belongs on the multiply — it is what $color and $alpha drive, and what a Sine
            // proxy pulses.
            //
            // **And the mix is not the vertex alpha where a `$blendmodulatetexture` is bound** (B514).
            // lightmappedgeneric_ps2_3_x.h:319-333, the managed BlendModulation.Factor carrying the same lines:
            //
            //     float4 modt=tex2D(BlendModulationSampler,i.lightmapTexCoord3.zw);
            //     float minb=saturate(modt.g-modt.r);
            //     float maxb=saturate(modt.g+modt.r);
            //     blendfactor=smoothstep(minb,maxb,blendfactor);
            //
            // `lightmapTexCoord3.zw` is the base texture coordinate on the vertex shader's fast path
            // (lightmappedgeneric_vs20.fxc:166-169), which is every shipped material but two.
            float blendfactor = saturate(input.a);

            // `PIXELFOGTYPE != PIXEL_FOG_TYPE_HEIGHT` (:319): under a water volume's height fog the mask is not read
            // and the mix is the raw vertex blend -- `BlendModulation.Applies`'s fourth guard, which is the draw's.
            if (combine.z > 0.5f && heightFog.x < 0.5f)
            {
                float4 modt = blendModulationMap.Sample(blendModulationSampler, input.uv);
                float minb = saturate(modt.g - modt.r);
                float maxb = saturate(modt.g + modt.r);
                blendfactor = smoothstep(minb, maxb, input.a);
            }

            float4 albedo = combine.x > 0.5f
                ? first * second
                : lerp(first, second, blendfactor);

            // `#if DISTANCEALPHA`, before `g_DiffuseModulation` (B1099). No shipped material but the HUD's has a `$detail` beside it,
            // so the combine that would come first is the HUD shader's alone.
            if (opaqueDraw.z > 0.5f)
            {
                float glowAlpha = Switches.w > 0.5f ? albedoMap.Sample(baseSampler, input.uv + GlowParams.xy).a : 0.0f;

                albedo = DistanceAlpha(albedo, first.a, glowAlpha, false);
            }

            // **Every material, not only the two-texture ones.** The multiply above used to carry
            // `* modulation` inside its branch, which meant $color and $alpha reached exactly the
            // materials drawn by UnLitTwoTexture and no others — so a tinted haze or a coloured
            // glow on any ordinary shader was decoded, uploaded, and then multiplied by nothing.
            //
            // g_DiffuseModulation is not a two-texture idea. LightmappedGeneric, VertexLitGeneric
            // and UnlitGeneric all fold it into albedo the same way, which is why it is applied
            // here, once, after whichever combine produced the colour. Alpha goes with it: the
            // alpha test below reads albedo.a, and in the engine the test sees the shader's OUTPUT
            // alpha, modulation included.
            // **`$blendtintbybasealpha` puts the tint only where the artist masked it** (B331), and
            // without it a painted hat is tinted end to end instead of on its tintable region.
            // Valve's branch, verbatim:
            //
            //   if (bBlendTintByBaseAlpha)
            //   {
            //       float3 tintedColor = albedo * g_DiffuseModulation.rgb;
            //       tintedColor = lerp(tintedColor, g_DiffuseModulation.rgb, g_fTintReplacementControl);
            //       albedo = lerp(albedo, tintedColor, baseColor.a);
            //   }
            //   else
            //       albedo = albedo * g_DiffuseModulation.rgb;
            //
            // `skin_ps20b.fxc:317-326`. Three things in it are easy to lose:
            //
            // - **The base's ALPHA is the mask, and it is the UNMODULATED alpha** — `baseColor.a`,
            //   the texture's own, not `albedo.a` after the multiply. They differ the moment a
            //   material's `$alpha` is anything but one.
            // - **`$blendtintcoloroverbase` lerps between MULTIPLYING the tint in and REPLACING the
            //   albedo with it**, which is `g_fTintReplacementControl`. Zero — the common case, and
            //   this hat's — keeps the texture's detail under the colour; one paints it flat.
            // - **Alpha is modulated either way.** Valve's branch touches `.rgb` only, and the
            //   alpha test below reads the shader's output alpha with modulation folded in.
            if (tintControl.x > 0.5f)
            {
                float3 tinted = albedo.rgb * modulation.rgb;

                tinted = lerp(tinted, modulation.rgb, tintControl.y);

                albedo = float4(lerp(albedo.rgb, tinted, first.a), albedo.a * modulation.a);
            }
            else
            {
                albedo *= modulation;
            }

            // `float alpha = 1.0f` whatever its textures and `$alpha` say (unlittwotexture_ps2x.fxc:70), so a blended one
            // is drawn whole (B976).
            if (combine.x > 0.5f)
            {
                albedo.a = 1.0f;
            }

            // `alpha *= i.vertexColor.a` (lightmappedgeneric_ps2_3_x.h:429), which the vertex shader fills from `vColor` for
            // `$vertexcolor` without a second texture (lightmappedgeneric_vs20.fxc:213-232, B1356). Of the output alone: a base alpha
            // that is a mask, `$selfillum`'s or the reflection's, is `baseColor.a` as it was (:410, :518).
            float painted = opaqueDraw.w > 0.5f && combine.x <= 0.5f ? input.a : 1.0f;

            // **The detail goes in before the lighting, as Valve's shader does it.** It modifies
            // the albedo - the surface's own colour - and the lightmap then multiplies the result.
            // Applied after the light instead, the pattern would sit on top of the shading rather
            // than in it, and would be as bright in shadow as in sun.
            int mode = (int)detail.z;
            float4 detailColour =
                detailTint * detailMap.Sample(detailSampler, input.uv * float2(detail.x, detail.w));

            if (mode >= 0)
            {
                albedo = CombineDetail(albedo, detailColour, mode, detail.y);
            }

            // **Alpha-tested foliage, which is what a bush IS.** Source draws leaves and grates as
            // flat cards whose texture alpha cuts out the shape. Drawn opaque, the cut-out region
            // renders as its RGB - which is black - so every bush and tree became a solid black
            // card the size of its quad. Opaque materials have their alpha forced to one on upload,
            // so this clip only ever fires on materials that asked for it.
            //
            // **After the combine, not before.** Four of the twelve modes write alpha, and alpha is
            // what this reads - so clipping first would test a value the material never asked to be
            // tested, and cut away pixels the engine keeps.
            // **Only when the material asked for it**, which is what the engine does: alpha
            // testing happens because a VMT says $alphatest, not because a texture happens to
            // carry an alpha channel.
            //
            // This used to clip unconditionally, relying on opaque textures having their alpha
            // flattened to 255 on upload. That holds for most of the map and fails for anything
            // whose alpha is kept for another reason - a self-illuminated material, or a model
            // texture with an unused alpha channel full of zeros. Every entity model in the demo
            // was discarded pixel by pixel while its geometry, transform and draw call were all
            // correct.
            // bump.w carries the alpha-test CUTOFF: zero for a surface that is not alpha tested,
            // otherwise the value to clip at. GEQUAL in the engine, so a texel exactly at the
            // reference is kept - which is why the subtraction is clipped rather than compared.
            if (bump.w > 0.0f)
            {
                clip((albedo.a * painted) - bump.w);
            }

            // **The category view draws Valve's dev grid, tinted by what the surface IS.**
            //
            // The owner's reasoning, and it is about comparison rather than looks: "if our
            // placeholders match valves, and our colors match valves then things become easily
            // compared and you only have one legend to remember". A capture from this viewer and a
            // shot of the same spot in Hammer or in the game's dev mode then read the same way, and
            // nobody has to hold two vocabularies at once.
            //
            // **The grid is what a flat colour cannot give.** A solid shape says a surface exists;
            // it says nothing about its scale, its orientation, or whether its texture coordinates
            // are sane — and a wrongly-scaled or mirrored surface is exactly the defect a category
            // view gets reached for. Valve's measure textures carry printed dimensions for that
            // reason.
            //
            // Multiplied rather than replaced, so the category tint survives: the grid says how
            // big and which way up, the tint says brushwork, terrain, prop, overlay or missing.
            if (surfaceColours.x > 0.5f)
            {
                float3 grid = devMap.Sample(wrapSampler, input.uv).rgb;

                // (the substitution and its reasoning continue below)

                // **The grid contributes STRUCTURE, the tint contributes COLOUR, and mixing those
                // two jobs is what the first attempt got wrong.** `dev_measuregeneric01` is orange,
                // so multiplying a tint by it dragged every category toward orange and the view
                // reported one thing where it should report five. Valve's dev set is not one hue —
                // Half-Life 2 ships twenty-four and TF2 adds blu and red variants — so picking a
                // "neutral" one would work until somebody's install resolved a different candidate.
                //
                // Taking luminance makes it independent of which texture was found. Rec.601, the
                // same weights the envmap saturation uses above, because a grid whose lines are
                // green should not read as brighter than one whose lines are blue.
                float ink = dot(grid, float3(0.299f, 0.587f, 0.114f));

                // Remapped rather than used raw: at full range the printed dimensions go black and
                // the tint disappears with them. This keeps the grid legible while leaving the
                // category colour the dominant reading, which is the order of importance here.
                //
                // **Substituted into the ALBEDO rather than returned, so the lighting still runs.**
                // This returned here, and the result was a flat picture: no shadow, no shading, so
                // a cylinder and a flat panel of the same category were the same shape on screen
                // and telling one piece of geometry from another was hard exactly where it matters.
                // The owner's words — "stuff stops having shadows so actually differentiating stuff
                // becomes kinda hard".
                //
                // Falling through costs nothing extra: the lighting path already ends in
                // `albedo.rgb * light * input.vc`, and in this view input.vc IS the category
                // colour. So grid times lighting times category comes out of the arithmetic that
                // is already there, and mat_fullbright still works on top of it.
                //
                // This is the same lesson as mat_fullbright's: substitute at the point the value is
                // USED, not one step later where it has stopped being the same quantity.
                albedo.rgb = 0.40f + (0.60f * ink);

                // **The category's own colour, applied HERE rather than baked into the vertices**
                // (B219). The grid says how big and which way up; this says what the surface IS.
                // Multiplied rather than replacing, so both survive — the arrangement the vertex
                // colour already had, moved to where changing it costs a constant write instead of
                // rebuilding every vertex in the map.
                //
                // `w` says whether a category was supplied at all, so without one this is an
                // identity rather than a black surface.
                if (categoryColour.w > 0.5f)
                {
                    albedo.rgb *= categoryColour.rgb;
                }
            }
            float3 light;

            // The normal every model lighting term below reads: the bump through the tangent frame, or the vertex's.
            float3 shadingNormal = ModelShadingNormal(input);

            if (bump.x > 0.5f && input.ls > 0.0f)
            {
                // **Set 0 is not read here, and that is the trap.** When a face is bump lit the
                // engine reads sets 1, 2 and 3 - the three ARE the lighting. Treating the flat set
                // as a base with the others adding to it gives a plausible picture that is roughly
                // twice as bright and flat where it should be shaped.
                float3 first  = LightMapSample(input.luv + float2(input.ls, 0)) * LightmapScale;
                float3 second = LightMapSample(input.luv + float2(input.ls * 2, 0)) * LightmapScale;
                float3 third  = LightMapSample(input.luv + float2(input.ls * 3, 0)) * LightmapScale;

                float4 texel = BumpTexel(input.uv, blendfactor);

                // An ssbump is sampled raw; an ordinary normal map is signed and needs decoding.
                // Applying the signed decode to an ssbump sends a flat 128 to zero and the surface
                // goes black exactly where it should be evenly lit.
                float3 normal = bump.y > 0.5f ? texel.rgb : texel.rgb * 2.0f - 1.0f;

                light = CombineBumped(normal, first, second, third, bump.y > 0.5f);
            }
            else
            {
                light = LightMapSample(input.luv) * LightmapScale;
            }

            // **No doubling here.** Source's own shaders multiply an LDR lightmap by two, but that
            // applies to the raw linear samples. BspLightmaps has already taken the sample through
            // its exponent and the gamma curve into display space, so doubling again is the second
            // half of a scaling that was already applied - measured as a map washed out to white.
            // **The vertex colour is a static prop's lightmap.** It is white for everything that
            // has a real one, so this multiply is an identity for brushwork and the whole map goes
            // through one shader rather than two.
            // **A model is lit by its leaf's ambient cube, not by a lightmap.** Valve's
            // VertexShaderAmbientLight, transcribed: the squared normal weights the three axis
            // pairs, so a surface facing along an axis takes that face alone and the sum is one
            // for a unit normal.
            //
            // ambientCube[0].w says whether a cube was supplied. Without one the model keeps its
            // full brightness rather than going black, because a model lit by a cube nobody
            // measured is worse than a model that is merely too bright.
            // **The colour mesh IS the static light** — already `GammaToLinear( colour * cOverbright )`
            // (PropModels.FromVertexByte; common_vs_fxc.h:870-874, common_vertexlitgeneric_dx9.h:272), so no
            // lightmap texel multiplies it. Where no cube is supplied it is the whole light; in the
            // static-plus-dynamic mode it is ADDED (below), `PixelShaderDoLightingLinear`'s first `+=`.
            // ambientCube[1].w says a colour mesh is bound; without one the white stream keeps the texel's light.
            bool colourMesh = ambientCube[1].w > 0.5f;
            float3 staticTerm = colourMesh ? input.baked : light * input.baked;
            bool staticPlusDynamic = colourMesh;

            if (ambientCube[0].w > 0.5f)
            {
                float3 nSquared = shadingNormal * shadingNormal;
                int3 isNegative = (int3)(shadingNormal < 0.0f);

                // **B722: only the bump and skin shaders light here.** Every other model material's cube, sun and lamps
                // were summed per vertex (`VertexLighting`) and arrive interpolated, which is the engine's
                // `diffuseLighting = i.color.rgb` (vertexlit_and_unlit_generic_ps2x.fxc:344-348): Gouraud, not per pixel.
                bool perPixel = LightsPerPixel();

                light = perPixel
                    ? nSquared.x * ambientCube[isNegative.x].rgb +
                      nSquared.y * ambientCube[isNegative.y + 2].rgb +
                      nSquared.z * ambientCube[isNegative.z + 4].rgb
                    : input.vertexLight;

                // **The direct term, added to the ambient one rather than replacing it.** The cube
                // is the shade; the sun is what makes daylight bright. istudiorender.h describes
                // the cube as "ambient, and lights that aren't in locallight[]", so the two are
                // meant to sum.
                //
                // Lambert against the surface: a face turned away from the sun takes none of it,
                // which is what gives a model its shape instead of a flat wash.
                if (perPixel && sunColour.w > 0.5f)
                {
                    float towardsSun = dot(shadingNormal, DirectionalToward(sunDirection.xyz, input.wpos));

                    // **Half-Lambert where the material asks for it**, which is Valve's own
                    // wrap from common_vs_fxc.h:826 — map −1..1 onto 0..1 and square it:
                    //
                    //     NDotL = NDotL * 0.5 + 0.5;
                    //     NDotL = NDotL * NDotL;
                    //
                    // A surface facing directly away from the sun then keeps a quarter of it
                    // instead of none, which is what stops a character's shaded side going black.
                    // Applied to the DIRECT term only: the routine sits inside DoLightInternal, so
                    // the ambient cube above is untouched.
                    float wrapped = saturate(towardsSun * 0.5f + 0.5f);

                    // **The half-Lambert square is SKIPPED when a light warp is present**, and this
                    // line used to square unconditionally. Valve's DiffuseTerm
                    // (common_vertexlitgeneric_dx9.h:97):
                    //
                    //     if ( bHalfLambert )
                    //     {
                    //         fResult = saturate(NDotL * 0.5 + 0.5);
                    //         if ( !bDoLightingWarp )
                    //             fResult *= fResult;          // Square
                    //     }
                    //
                    // The ramp is authored to carry that curve, so applying both squares the
                    // falloff twice — darkening every shaded side, uniformly enough to read as
                    // heavy art direction rather than as a defect.
                    //
                    // Changing a path that was correct for a year is D46: where this project's code
                    // diverges from Valve's, this project's code changes.
                    bool warping = WarpsDiffuse();

                    float falloff = HalfLambert()
                        ? (warping ? wrapped : wrapped * wrapped)
                        : saturate(towardsSun);

                    // **And the lookup is DOUBLED**, so a mid-grey ramp is neutral rather than a
                    // white one: `fOut = 2.0f * tex1D( lightWarpSampler, fResult )`. Missing the
                    // factor of two halves every model's diffuse — uniformly, so nothing looks
                    // wrong, only dim.
                    float3 direct = warping
                        ? 2.0f * lightWarp.Sample(lightWarpSampler, float2(falloff, 0.5f)).rgb
                        : float3(falloff, falloff, falloff);

                    light += sunColour.rgb * direct;
                }

                // **And the lamps, each shaded against the normal and added** — the other half of
                // what the engine gives a model. `PixelShaderDoLightingLinear` accumulates the cube
                // and then up to four of these, so a light is in exactly one of the two and never
                // both; `LevelLighting.LightingAt` is what keeps that true on the way in.
                //
                // **The split is Valve's**: attenuation came from the vertex shader and was
                // interpolated (`VertexAttenInternal`), and only the direction and the N·L are per
                // pixel — `PixelShaderDoGeneralDiffuseLight` normalises `vPosition - worldPos` here
                // and multiplies by the attenuation it was handed.
                // **`PixelShaderDoLightingLinear`'s own nesting**, which tests a COUNT rather than
                // a flag per light and so skips the whole tail in one branch:
                //
                //     if ( nNumLights > 0 ) { ... lightAtten.x ... cLightInfo[0] ...
                //         if ( nNumLights > 1 ) { ... lightAtten.y ... } }
                //
                // Explicit swizzles and literal light numbers throughout, as they have them.
                float lamps = localLightFalloff[0].w;

                if (perPixel && lamps > 0.5f)
                {
                    light += LampDiffuse(0, input.lampAtten.x, input.wpos, shadingNormal);

                    if (lamps > 1.5f)
                    {
                        light += LampDiffuse(1, input.lampAtten.y, input.wpos, shadingNormal);

                        if (lamps > 2.5f)
                        {
                            light += LampDiffuse(2, input.lampAtten.z, input.wpos, shadingNormal);

                            if (lamps > 3.5f)
                            {
                                light += LampDiffuse(3, input.lampAtten.w, input.wpos, shadingNormal);
                            }
                        }
                    }
                }

                // Static plus dynamic: the colours, then the cube, then each lamp, all summed.
                if (staticPlusDynamic)
                {
                    light += staticTerm;
                }
            }
            else
            {
                light = staticTerm;
            }

            // **An unlit shader's diffuse is one, whatever the draw carries** (B514). `hasDiffuseLighting =
            // bVertexLitGeneric` (vertexlitgeneric_dx9_helper.cpp:394) and the pixel shader's
            //
            //     float3 diffuseLighting = float3( 1.0f, 1.0f, 1.0f );
            //     if( bDiffuseLighting || bVertexColor )
            //         diffuseLighting = i.color.rgb;
            //
            // (vertexlit_and_unlit_generic_ps2x.fxc:344-348). No lightmap, no colour mesh, no cube, no sun, no lamp:
            // a static prop's baked colours multiplied into an UnlitGeneric card were light the engine never reads.
            // The vertex colour below is the `bVertexColor` half and still applies.
            //
            // **The diffuse is combine.w itself**: 1 for UnlitGeneric and plain Modulate, the gamma blend's compensation for
            // DecalModulate and `$mod2x` (B639, `UnlitDiffuseOf`).
            if (combine.w > 0.5f)
            {
                light = combine.www;
            }

            // **mat_fullbright, and it is a texture SUBSTITUTION in the engine rather than a
            // branch.** Valve replaces the lightmap with TEXTURE_LIGHTMAP_FULLBRIGHT for 1 and the
            // albedo with TEXTURE_GREY for 2 (BaseVSShader.cpp:1094, ishaderdynamic.h:60), which is
            // why both compose with everything else a material does — a substituted albedo still
            // gets its detail texture, its envmap and its alpha test. Substituting the VALUES here
            // rather than binding replacement textures reaches the same place without shipping two
            // more textures to look up per draw.
            //
            // **mat_drawflat: the texture goes, the lighting and the geometry stay.** Applied
            // before the fullbright substitutions below because it is the same KIND of thing — a
            // replacement of the albedo — and two of them fighting over the same channel would be a
            // silent precedence bug. Flat white rather than grey, which is what distinguishes it
            // from mat_fullbright 2: this one keeps the surface at full brightness so the shape
            // reads, that one dims it so the lighting reads.
            //
            // **Not for a modulating material (tintControl.w)** (B639 review). DecalModulate sets
            // MATERIAL_VAR_NO_DEBUG_OVERRIDE (DecalModulate_dx9.cpp:43), which exempts it from the debug views. Whitened
            // here, its mod2x output clamped and doubled the floor. *Unread, and a choice:* plain Modulate does not set the
            // flag, and what the closed shader system draws in its place is unread. Ours keeps its texture rather than
            // inventing a multiply.
            if (debugModes.x > 0.5f && tintControl.w < 0.5f)
            {
                albedo.rgb = float3(1.0f, 1.0f, 1.0f);
            }

            // **mat_showlowresimage: the material drawn from its own thumbnail.** Sampled at the
            // ordinary texture coordinate, so it tiles exactly as the material does and the picture
            // differs only in resolution — which is the comparison the view exists to make.
            //
            // After mat_drawflat rather than before, so that with both on the more specific one
            // wins. Valve's are independent cvars and says nothing about the combination; the
            // choice is ours, and "the one carrying real data beats flat white" is the useful way
            // round.
            //
            // A material with no thumbnail keeps its texture rather than turning black. Every
            // shipped VTF measured carries one, but a VTF is allowed not to, and a debug view that
            // silently blanks a surface would be reporting a defect it invented.
            if (debugModes2.x > 0.5f)
            {
                float4 thumbnail = lowResMap.Sample(wrapSampler, input.uv);

                if (thumbnail.a > 0.0f)
                {
                    albedo.rgb = thumbnail.rgb;
                }
            }

            // **mat_normalmaps: the normal drawn as colour instead of lit with.** The standard
            // tangent-space encoding, so a flat surface is lilac (0.5, 0.5, 1) and a wrongly
            // decoded one is not — which is the whole value of it, because a wrong decode produces
            // plausible shading rather than an error.
            // **mat_bumpbasis: which of Valve's three basis vectors a surface leans on.** The
            // weights are already computed for bumped lighting — `saturate(dot(normal, bumpBasis[i]))`
            // squared and normalised — so this shows the quantity the lighting actually uses rather
            // than a separate calculation that could disagree with it.
            //
            // Red, green and blue are basis 0, 1 and 2 (`bumpvects.h`). A flat surface leans evenly
            // and comes out grey; a strongly bumped one takes a hue. It answers whether a normal
            // map is doing anything at all, which a lit picture cannot separate from the lighting
            // simply being uneven.
            if (debugModes.w > 0.5f)
            {
                float4 texel = BumpTexel(input.uv, blendfactor);
                float3 normal = bump.y > 0.5f ? texel.rgb : texel.rgb * 2.0f - 1.0f;

                float3 weights;
                weights.x = saturate(dot(normal, bumpBasis[0]));
                weights.y = saturate(dot(normal, bumpBasis[1]));
                weights.z = saturate(dot(normal, bumpBasis[2]));
                weights *= weights;

                float total = weights.x + weights.y + weights.z;

                // The same guard the lighting path carries: Valve divides here unchecked and a GPU
                // answers NaN, which spreads through a frame as pixels nothing explains.
                return float4(total > 0.0f ? weights / total : float3(0.0f, 0.0f, 0.0f), 1.0f);
            }

            if (debugModes.z > 0.5f)
            {
                // **Shown as STORED, for both kinds, and the ternary that was here was a no-op** —
                // both of its branches returned the same expression. Raw is right either way, and
                // for opposite reasons: a normal map read raw is the lilac that says "flat", and an
                // ssbump holds three light weights rather than a direction, so decoding it would
                // send a flat 128 to zero and read as black. Neither wants the signed decode the
                // lighting path applies, which is the point of looking at it.
                return float4(bumpMap.Sample(bumpSampler, input.uv).rgb, 1.0f);
            }

            // **mat_luxels: Valve's grid at the LIGHTMAP coordinate, so a square is a sample.**
            // Sampled with input.luv rather than input.uv — that is the entire difference between
            // this and the category view's grid, and it is what makes it report lightmap density
            // instead of texture scale.
            if (debugModes.y > 0.5f)
            {
                // **Scaled by the ATLAS's own size, so one grid cell is exactly one luxel.** The
                // first version multiplied by a flat 64, which draws a grid of no particular
                // meaning — and a debug view whose squares do not correspond to the thing being
                // measured is worse than none, because it looks like a measurement.
                //
                // The size is asked of the texture rather than passed in a constant: the shader
                // already has the lightmap bound, and a second source of truth for the atlas
                // dimensions is one that can disagree with the first.
                float2 atlas;
                lightMap.GetDimensions(atlas.x, atlas.y);

                albedo.rgb = luxelMap.Sample(wrapSampler, input.luv * atlas).rgb;
            }

            // Grey is 128/255, which is what TEXTURE_GREY holds — bound on the base sampler, which reads sRGB
            // (lightmappedgeneric_dx9_helper.cpp:423, :773), so it is 0.2158 as light. Taken as 0.502 a
            // lighting-only frame was 2.3 times TF2's (B539).
            //
            // **Neither substitution reaches an unlit material (combine.w), and both are Valve's.** The grey is bound only by
            // shaders that ask for it: LightmappedGeneric, and VertexLitGeneric gated on `bVertexLitGeneric`
            // (vertexlitgeneric_dx9_helper.cpp:1188), so UnlitGeneric keeps its texture. DecalModulate binds its base
            // unconditionally (DecalModulate_dx9.cpp:161) under MATERIAL_VAR_NO_DEBUG_OVERRIDE (:43), and modulate_dx9.cpp
            // never reads the cvar. Greyed here, a scorch at the B639 diffuse went neutral and vanished. mat_fullbright 1
            // substitutes the LIGHTMAP, which no unlit shader samples. Forcing 2.0 here drew UnlitGeneric at twice its
            // texel and undid the mod2x compensation (B639 review).
            if (surfaceColours.w > 1.5f && combine.w < 0.5f)
            {
                albedo.rgb = float3(0.2158605f, 0.2158605f, 0.2158605f);
            }
            else if (surfaceColours.w > 0.5f && combine.w < 0.5f)
            {
                // **OverbrightScale, not one, and the measurement is what said so.** Substituting
                // the RESULT with 1 made a lit wall DARKER — (255,180,4) against (255,255,8) —
                // because a Source lightmap texel is scaled by 2 after sampling, so a fully lit
                // surface already sits above unity. Valve replaces the TEXTURE
                // (TEXTURE_LIGHTMAP_FULLBRIGHT) and the shader's own arithmetic still runs over it,
                // so the equivalent here is a white sample carried through the same scale.
                //
                // The general form: when copying a substitution, substitute at the point Valve does.
                // One step later is a different quantity that happens to have the same name.
                light = float3(OverbrightScale, OverbrightScale, OverbrightScale);
            }

            float3 lit = albedo.rgb * light * input.vc;

            // **Not in the category view.** Four of the twelve detail modes are applied AFTER the
            // lighting, so they run past the albedo substitution above and put texture back into a
            // picture whose whole job is to have none — which is what left the floors of cp_process
            // showing concrete while the buildings showed the grid. A detail texture is texture
            // information by definition, so the category view wants none of it.
            //
            // The pre-lighting combine needs no guard: the substitution happens after it and
            // overwrites the result.
            //
            // The generic shader does it before the glow (`vertexlit_and_unlit_generic_ps2x.fxc:425-443`) and the skin shader after
            // (`skin_ps20b.fxc:330-348`), so there a burning player's flames show on a surface that glows (B991 review).
            if (mode >= 0 && surfaceColours.x < 0.5f && !SkinShades())
            {
                lit = CombineDetailAfterLighting(lit, detailColour, mode, detail.y);
            }

            // **The base texture's alpha decides which parts light themselves**, one being fully
            // unlit and zero normally lit. Applied after the lightmap, because the whole point is
            // that these parts ignore it.
            // Suppressed in the category view for the same reason as the detail combine: this
            // replaces the lit colour with the MATERIAL's own tint, so a self-illuminated surface
            // would report its material instead of its category — a lamp housing reading as
            // something other than the prop it is.
            //
            // **`$selfillummask` REPLACES that alpha where a material names one** (B327), which is
            // Valve's own arrangement written as one lerp rather than a branch:
            //
            //   float3 vSelfIllumMask = tex2D( SelfIllumMaskSampler, i.baseTexCoord.xy );
            //   vSelfIllumMask = lerp( baseColor.aaa, vSelfIllumMask, g_SelfIllumMaskControl );
            //   diffuseComponent = lerp( diffuseComponent, g_SelfIllumTint * albedo, vSelfIllumMask );
            //
            // `vertexlit_and_unlit_generic_ps2x.fxc:441-443`. Two details are Valve's and both are
            // easy to lose: the mask is sampled on the BASE coordinates rather than a set of its
            // own, and it is a full RGB rather than one channel — a mask can tint which parts glow
            // per channel, so collapsing it to a scalar would be a different effect.
            if (bump.z > 0.5f && surfaceColours.x < 0.5f && SelfIllumByFresnel())
            {
                // **`$selfillumfresnel`: the glow by the angle seen at, on the vertex normal and not the bumped one**
                // (`skin_ps20b.fxc:331-343`, `vertexlit_and_unlit_generic_bump_ps2x.fxc:252-259`, B991):
                //
                //   fresnel = pow( saturate( dot( vertexNormal, eyeDir ) ), exp ) * ( 1 - min / max ) + min / max;
                //   diffuse = lerp( diffuse, tint * albedo * max, baseColor.a * saturate( fresnel ) );
                //
                // the constants from `skin_dx9_helper.cpp:755-768`. The mask texture is not read, and a tint below zero, which the
                // resist bubble rests at, takes the lit color away: the skin shader ends at `max( 0, … )`, and the other leaves it
                // to the target. The alpha is the base texture's own, before `$alpha` or a fade.
                float bias = selfIllumFresnel.y != 0.0f ? selfIllumFresnel.x / selfIllumFresnel.y : 0.0f;
                float facing = saturate(dot(normalize(input.nrm), normalize(eyePosition.xyz - input.wpos)));
                float fresnel = pow(facing, selfIllumFresnel.z) * (1.0f - bias) + bias;

                lit = lerp(lit, selfIllumTint.rgb * albedo.rgb * selfIllumFresnel.y, first.a * saturate(fresnel));
                lit = SkinShades() ? max(0.0f, lit) : lit;
            }
            else if (bump.z > 0.5f && surfaceColours.x < 0.5f)
            {
                float3 illumMask = lerp(
                    albedo.aaa,
                    selfIllumMask.Sample(selfIllumSampler, input.uv).rgb,
                    phongTint.w);

                lit = lerp(lit, selfIllumTint.rgb * albedo.rgb, illumMask);
                lit = SkinShades() ? max(0.0f, lit) : lit;
            }
            else if (abs(envmapControl.z) > 3.5f && surfaceColours.x < 0.5f)
            {
                // **`$selfillum_envmapmask_alpha`: the mask's alpha lights the surface, past one for a glow** (B720):
                //   HALF3 selfIllumComponent = g_SelfIllumTint * albedo;
                //   half Adj_Alpha = 8 * envmapMaskTexel.a;
                //   diffuseComponent = ( max( 0, 1 - Adj_Alpha ) * diffuseComponent ) + Adj_Alpha * selfIllumComponent;
                // (`vertexlit_and_unlit_generic_ps2x.fxc:431-437`), the mask read where the base is (`:335`). Not beside
                // `$selfillum`, which the shader SKIPs (`:46`).
                float glow = 8.0f * envmapMaskMap.Sample(envmapMaskSampler, input.uv).a;

                lit = max(0.0f, 1.0f - glow) * lit + glow * selfIllumTint.rgb * albedo.rgb;
            }

            if (mode >= 0 && surfaceColours.x < 0.5f && SkinShades())
            {
                lit = CombineDetailAfterLighting(lit, detailColour, mode, detail.y);
            }

            // **The specular highlight, added like the reflection and for the same reason.** Valve's
            // line is `result = specularLighting*vSpecularTint + envMapColor + diffuseComponent`
            // (skin_ps20b.fxc:365).
            //
            // **Summed over every light the model is given, the sun and the four lamps alike** (B170).
            // `PixelShaderDoSpecularLighting` (common_vertexlitgeneric_dx9.h:321) runs
            // `SpecularAndRimTerms` once per light and adds, so a model out of the sun and under a lamp
            // keeps its highlight. This was gated on the sun, from when no lamp reached a model, and
            // every $phong model indoors drew none.
            // `surfaceColours.y` is mat_phong, and it gates the whole term rather than scaling it:
            // Valve's switch removes the feature, it does not attenuate it.
            if (surfaceColours.y > 0.5f && phongControl.z > 0.5f && eyePosition.w > 0.5f)
            {
                float3 toEye = normalize(eyePosition.xyz - input.wpos);
                float3 phongNormal = normalize(shadingNormal);

                // **The EYE reflected through the normal, dotted with the light** — Valve's own
                // form, with `reflect( -vEyeDir, vWorldNormal )` left commented out beside it:
                //
                //     float3 vReflect = 2 * vWorldNormal * dot( vWorldNormal , vEyeDir ) - vEyeDir;
                //     float LdotR = saturate(dot( vReflect, vLightDir ));
                //     specularLighting = pow( LdotR, fSpecularExponent );
                float3 mirrored = (2.0f * phongNormal * dot(phongNormal, toEye)) - toEye;

                // **The exponent map, and its three sentinels** (B334). Sampled once on the base
                // coordinates and read three ways, exactly as `skin_ps20b.fxc:253-276` does.
                float4 specExp = specExpMap.Sample(phongExponentSampler, input.uv);

                // A NEGATIVE constant is the request to read the map, and its magnitude is the
                // scale — 149 ordinarily, or `$phongexponentfactor` where the material states one:
                //
                //     fSpecExp = (g_EyePos_SpecExponent.w >= 0.0) ? g_EyePos_SpecExponent.w
                //                                                 : (1.0f + 149.0f * vSpecExpMap.r);
                //
                // With no exponent texture the slot holds flat white, so this is `1 + 149` = 150 —
                // which is the engine's effective default for a phong material that states no
                // exponent, and NOT the 5 the parameter declares.
                float specularExponent = phongControl.x >= 0.0f
                    ? phongControl.x
                    : (1.0f + (-phongControl.x * specExp.r));

                float3 specularLighting = float3(0.0f, 0.0f, 0.0f);
                float3 rimLighting = float3(0.0f, 0.0f, 0.0f);

                // **The sun is one of those lights in the engine** — a `MATERIAL_LIGHT_DIRECTIONAL` among
                // the four `LightDesc_t` a model is drawn with (istudiorender.h:217). Here it rides beside
                // the four lamps rather than in a slot, so it is added once, unattenuated as a directional
                // light is (common_vs_fxc.h:806); no lamp slot carries it, because `LocalLights.IsLocal`
                // leaves `emit_skylight` out. sunDirection is the way the light travels; DirectionalToward places it
                // 10000 units back from the lighting origin, as the engine does (B721).
                if (sunColour.w > 0.5f)
                {
                    SpecularAndRimTerms(
                        phongNormal, mirrored, DirectionalToward(sunDirection.xyz, input.wpos), specularExponent, sunColour.rgb,
                        specularLighting, rimLighting);
                }

                // **The lamps, nested on the count as the diffuse is**, each with the attenuation the
                // vertex shader worked out for it (skin_vs20.fxc:155-158) — `lightAtten.x` for light 0,
                // and so on, exactly as `PixelShaderDoSpecularLighting` reads them.
                float lamps = localLightFalloff[0].w;

                if (lamps > 0.5f)
                {
                    SpecularAndRimTerms(
                        phongNormal, mirrored, LampToward(0, input.wpos), specularExponent,
                        localLightColour[0].rgb * input.lampAtten.x, specularLighting, rimLighting);

                    if (lamps > 1.5f)
                    {
                        SpecularAndRimTerms(
                            phongNormal, mirrored, LampToward(1, input.wpos), specularExponent,
                            localLightColour[1].rgb * input.lampAtten.y, specularLighting, rimLighting);

                        if (lamps > 2.5f)
                        {
                            SpecularAndRimTerms(
                                phongNormal, mirrored, LampToward(2, input.wpos), specularExponent,
                                localLightColour[2].rgb * input.lampAtten.z, specularLighting, rimLighting);

                            if (lamps > 3.5f)
                            {
                                SpecularAndRimTerms(
                                    phongNormal, mirrored, LampToward(3, input.wpos), specularExponent,
                                    localLightColour[3].rgb * input.lampAtten.w, specularLighting, rimLighting);
                            }
                        }
                    }
                }

                // The mask: the bump map's alpha, or the base texture's when the material says it
                // has no normal map. Valve selects both the mask and the normal with one lerp.
                float phongMask = phongControl.w > 0.5f
                    ? albedo.a
                    : bumpMap.Sample(bumpSampler, input.uv).a;

                // $phongfresnelranges, whose triple arrives pre-encoded. The expression is Valve's:
                //     f = saturate(1 - dot(N, V)); f = f*f - 0.5;
                //     ranges.y + (f >= 0 ? ranges.z : ranges.x) * f
                float edge = saturate(1.0f - dot(phongNormal, toEye));
                edge = (edge * edge) - 0.5f;

                phongMask *= phongFresnel.y +
                    ((edge >= 0.0f ? phongFresnel.z : phongFresnel.x) * edge);

                // **A NEGATIVE red is the request to tint by the albedo**, through the map's green
                // channel — `vSpecularTint = (g_SpecularTint.r >= 0.0) ? g_SpecularTint.rgb :
                // lerp( float3(1,1,1), baseColor.rgb, vSpecExpMap.g )`, `skin_ps20b.fxc:275-276`.
                // The lerp runs against the ALBEDO before any lighting, which is what makes a gold
                // weapon's highlight gold rather than white.
                float3 specularTint = phongTint.r >= 0.0f
                    ? phongTint.rgb
                    : lerp(float3(1.0f, 1.0f, 1.0f), albedo.rgb, specExp.g);

                // Mask and boost once, over the sum: `specularLighting *= fSpecMask * g_SpecularBoost`
                // (skin_ps20b.fxc:315).
                specularLighting *= phongMask * phongControl.y;

                // **The rim, folded in with MAX rather than added** — Valve's own line and their own
                // reason (skin_ps20b.fxc:359): "Fold rim lighting into specular term by using the
                // max so that we don't really add light twice". Adding double-counts on the
                // silhouette of anything shiny, which is precisely where both terms peak, and it
                // reads as a blown edge rather than as a wrong operator.
                if (rimControl.z > 0.5f)
                {
                    // **Fresnel4, not the ranged one**, and Valve annotates the difference:
                    // "modulated with tint, mask and traditional Fresnel (not using Fresnel
                    // ranges)". A material's $phongfresnelranges must not widen its silhouette
                    // light, because that is not a control the artist has.
                    float edging = saturate(1.0f - dot(phongNormal, toEye));
                    edging = edging * edging;
                    edging = edging * edging;

                    // **$rimmask times Fresnel4, ONE factor for both halves of the rim** —
                    // `float fRimMultiply = fRimMask * fRimFresnel;` (skin_ps20b.fxc:353). The mask is
                    // the exponent map's ALPHA, selected by a control that is zero unless all three
                    // conditions hold — `fRimMask = lerp( 1.0f, vSpecExpMap.a, g_RimMaskControl )`,
                    // `:257` — and at zero the lerp is 1, which is why the parameter was inert rather
                    // than missing for as long as no exponent texture was read.
                    float rimMultiply = lerp(1.0f, specExp.a, rimControl.w) * edging;

                    specularLighting = max(specularLighting, rimLighting * rimMultiply);

                    // **And the half that needs no direct light at all**: the ambient cube sampled
                    // along the direction TO the eye — `PixelShaderAmbientLight(vEyeDir, cAmbientCube)`
                    // (:186), vEyeDir being `cEyePos - worldPos` (skin_vs20.fxc:135) — biased upward by
                    // the normal's height and masked by the same factor (:362). This is what lets a
                    // model catch its surroundings on the edge with no light on it at all. It was read
                    // along the view ray instead, away from the eye, and without the mask.
                    float3 viewSquared = toEye * toEye;
                    int3 negative = toEye < 0.0f;

                    float3 surroundings =
                        viewSquared.x * ambientCube[negative.x].rgb +
                        viewSquared.y * ambientCube[negative.y + 2].rgb +
                        viewSquared.z * ambientCube[negative.z + 4].rgb;

                    specularLighting += surroundings * rimControl.y * saturate(rimMultiply * phongNormal.z);
                }

                // **The tint LAST, over the rim as well** — `specularLighting*vSpecularTint` (:365) comes
                // after the fold and the cube, so a tinted material's rim is tinted too.
                lit += specularLighting * specularTint;
            }

            // **The baked reflection, ADDED rather than blended.** Valve's line is
            // `result = diffuseComponent + specularLighting` (lightmappedgeneric_ps2_3_x.h:548) —
            // not a lerp and not a multiply. A reflection makes a surface brighter; blending
            // instead darkens every reflective surface toward the cubemap's average, which reads as
            // a wash rather than as shine and is the failure that looks almost right.
            //
            // Addition is also what makes "no cubemap" correct rather than merely absent: the term
            // starts black, so a material without one adds nothing.
            if (envmapControl.z > 0.5f && eyePosition.w > 0.5f)
            {
                float3 toEye = eyePosition.xyz - input.wpos;
                float3 eyeDirection = normalize(toEye);

                // **Mode 5: a world face's `$normalmapalphaenvmapmask` under `mat_bumpmap 0`** (B720). The bump map was never
                // loaded (`lightmappedgeneric_dx9_helper.cpp:195-198`), so the string var binds the error texture to sampler 4
                // (`:814-818`; `CMaterialVar::GetTextureValue` returns it for a non-texture var, `materialsystem.dll`
                // 0x180021480), and the non-bump shader still fetches it as the normal, at the base coordinate, undecoded
                // (`lightmappedgeneric_ps2_3_x.h:214-219`), masks by its alpha (`:396-399`) and turns it through the tangent
                // frame unnormalised (`:479`), which the Fresnel then reads as it stands (`:530`).
                float4 checker = float4(0.0f, 0.0f, 1.0f, 1.0f);
                float3 envmapNormal = shadingNormal;

                if (envmapControl.y > 4.5f)
                {
                    checker = bumpMap.Sample(bumpSampler, input.uv);
                    envmapNormal = TangentToWorld(checker.rgb, normalize(input.nrm), input.tangent);
                }

                float3 surfaceNormal = normalize(envmapNormal);

                // The mirrored view direction, the engine's way: `2 * dot( n, v ) * n - dot( n, n ) * v`, nothing divided
                // (`CalcReflectionVectorUnnormalized`, common_fxc.h:60-68). The same direction as reflecting about the unit
                // normal, and a finite zero for mode 5's zero normal, where a normalize would give NaN.
                float3 reflection = (2.0f * dot(envmapNormal, toEye) * envmapNormal) - (dot(envmapNormal, envmapNormal) * toEye);

                float3 specular = envMap.Sample(cubeSampler, reflection).rgb;

                // **`ENV_MAP_SCALE` and the sampler's sRGB read, for an 8-bit cube** (B993, `CubeReading`). A half-float bake is
                // light as it stands: TF2 stores it over 16 in integer HDR and the scale gives it back.
                if (selfIllumTint.w > 1.5f)
                {
                    specular *= 16.0f;
                }
                else if (selfIllumTint.w > 0.5f)
                {
                    specular = specular <= 0.04045f ? specular / 12.92f : pow((specular + 0.055f) / 1.055f, 2.4f);
                }

                // **The mask comes FIRST, before the tint and therefore before contrast.** Both of
                // Valve's shaders order it `specularLighting *= specularFactor` and only then the
                // tint (lightmappedgeneric_ps2_3_x.h:535, vertexlit_and_unlit_generic_ps2x.fxc:457).
                // Contrast squares, and squaring is not linear, so masking after it is a different
                // picture -- this used to mask last.
                //
                // **envmapControl.y is a MODE, not a flag, because the two masks pull opposite
                // ways.** 1 is $basealphaenvmapmask and 2 is $normalmapalphaenvmapmask. They are
                // mutually exclusive by construction -- the shader declares
                // `SKIP: $NORMALMAPALPHAENVMAPMASK && $BASEALPHAENVMAPMASK` -- so a mode is exactly
                // the right shape and a pair of flags would admit a state Valve forbids.
                // **3 and 4 are the skin shader's** (B521, `EnvMapMask`): a $phong material's reflection is
                // always masked -- `lerp( baseColor.a, fSpecMask, w )`, then inverted by $invertphongmask
                // (skin_ps20b.fxc:228-242) -- so 3 is the base alpha as it is and 4 the bump alpha inverted.
                if (envmapControl.y > 4.5f)
                {
                    specular *= checker.a;
                }
                else if (envmapControl.y > 3.5f)
                {
                    specular *= 1.0f - bumpMap.Sample(bumpSampler, input.uv).a;
                }
                else if (envmapControl.y > 2.5f)
                {
                    specular *= albedo.a;
                }
                else if (envmapControl.y > 1.5f)
                {
                    // **NOT inverted**, which is the whole reason this is a separate branch:
                    // `specularFactor = normalTexel.a`, assigned rather than subtracted from one
                    // (vertexlit_and_unlit_generic_bump_ps2x.fxc:169). An alpha of 1 reflects MOST.
                    //
                    // Sampled here rather than reused from the bumped-lighting branch above,
                    // because that branch only runs for a world face with three lightmap sets --
                    // and this mask is on MODELS, which have none. Valve samples the bump once and
                    // takes .a for the mask regardless of whether it lights with it.
                    specular *= BumpTexel(input.uv, blendfactor).a;
                }
                else if (envmapControl.y > 0.5f)
                {
                    // **Inverted, and Valve said so: "Reversing alpha blows!"** An opaque texel
                    // reflects LEAST. Getting this backwards puts the shine exactly where the
                    // artist masked it out.
                    specular *= 1.0f - albedo.a;
                }

                // **`$envmapmask`, its colour and not its alpha** (B720 part 5): `specularFactor *= envmapMaskTexel.xyz`
                // (`vertexlit_and_unlit_generic_ps2x.fxc:333-337`), sampled where the base is (TF2's shipped
                // `vertexlit_and_unlit_generic_ps20b`: `texld r2, t0, s4`, `texld r4, t0, s0`). The shader SKIPs it beside
                // `$basealphaenvmapmask` (`:44`); both here multiply, as the code would.
                if (envmapControl.z > 2.5f && envmapControl.z < 3.5f)
                {
                    // **A world material's mask, at its own coordinate** (B720): `specularFactor *= tex2D( EnvmapMaskSampler,
                    // envmapMaskTexCoord ).xyz` (`lightmappedgeneric_ps2_3_x.h:402-405`), the coordinate the incoming one run
                    // through `$envmapmasktransform` (`lightmappedgeneric_vs20.fxc:196-205`), carried in the second set.
                    specular *= envmapMaskMap.Sample(envmapMaskSampler, input.uv2).rgb;
                }
                else if (envmapControl.z > 1.5f)
                {
                    specular *= envmapMaskMap.Sample(envmapMaskSampler, input.uv).rgb;
                }

                specular *= envmapTint.rgb;

                // **Contrast then saturation, in that order.** Squaring is not linear, so the order
                // is part of the specification rather than an implementation detail (lines 537-544).
                specular = lerp(specular, specular * specular, envmapTint.w);

                // Rec.601 luma, not a third each. The weights sum to one, so a grey reflection is
                // unchanged either way -- which is why an average passes a casual check and greens
                // what should stay red.
                float grey = dot(specular, float3(0.299f, 0.587f, 0.114f));
                specular = lerp(float3(grey, grey, grey), specular, envmapControl.x);

                // **Schlick, and then Valve throws most of it away.** The engine computes the same
                // fifth power and immediately remaps it (lightmappedgeneric_ps2_3_x.h:532):
                //
                //     fresnel = fresnel * g_OneMinusFresnelReflection + g_FresnelReflection;
                //
                // packed from ONE material parameter as [0, 0, 1-R, R]
                // (lightmappedgeneric_dx9_helper.cpp:728), so the term is `schlick * (1 - R) + R`
                // for R = $fresnelreflection. **R defaults to 1** -- "1.0 == mirror, 0.0 == water"
                // -- which collapses the whole thing to a constant.
                //
                // **This shader applied raw Schlick, and that was the reason nothing looked
                // reflective.** A surface viewed anywhere near head-on keeps a few percent of its
                // reflection under it, so a flat capture-point disc seen from standing height
                // reflected essentially nothing -- while every assertion about the cube being
                // sampled passed, because at a grazing angle it is.
                //
                // envmapControl.w is R. It is 1 for every model material regardless of the VMT,
                // because VertexLitGeneric's envmap block has no Fresnel term at all.
                //
                // **From 5 up it is the skin shader's instead** (B521): w is 10 + $envmapfresnel, and the term is
                // `lerp(1, fFresnelRanges, g_EnvMapFresnel.x)` (skin_ps20b.fxc:238) with the phong pass's own
                // Fresnel( normal, eye, $phongfresnelranges ) -- `ModelMaterialShading.SkinEnvMapFresnel`.
                if (envmapControl.w > 5.0f)
                {
                    float skinEdge = saturate(1.0f - dot(surfaceNormal, eyeDirection));
                    skinEdge = (skinEdge * skinEdge) - 0.5f;

                    float skinFresnel = phongFresnel.y + ((skinEdge >= 0.0f ? phongFresnel.z : phongFresnel.x) * skinEdge);

                    specular *= 1.0f + ((skinFresnel - 1.0f) * (envmapControl.w - 10.0f));
                }
                else
                {
                    // Mode 5 reads its normal as the engine does, unnormalised and unclamped (`:530`); for a unit normal the
                    // two agree. The base can fall below zero there, and TF2's compiled shader keeps its sign: `pow( f, 5 )`
                    // is `mul r1.x, f, f; mul r1.x, r1.x, r1.x; mul f, r1.x, f` (lightmappedgeneric_ps20b.vcs, a CUBEMAP
                    // static combo), so it is spelled out here rather than left to a `pow` that is NaN below zero.
                    float edge = 1.0f - dot(envmapNormal, eyeDirection);
                    float edgeSquared = edge * edge;
                    float schlick = envmapControl.y > 4.5f
                        ? edgeSquared * edgeSquared * edge
                        : pow(saturate(1.0f - dot(surfaceNormal, eyeDirection)), 5.0f);
                    specular *= (schlick * (1.0f - envmapControl.w)) + envmapControl.w;
                }

                // **mat_specular is not read here** (B720 part 5). Valve's "get rid of envmap" is a params-pass undefinition
                // in two passes only, beside a base texture (vertexlitgeneric_dx9_helper.cpp:214-218,
                // lightmappedgeneric_dx9_helper.cpp:166-170), so a material whose pass keeps it still reflects. The bind
                // zeroes envmapControl.z per material instead (SetMaterial); this used to drop every reflection.
                // **Not in the category view**, now that it is lit rather than returning early. A
                // reflection is a picture of somewhere else added on top, which is noise in a view
                // whose whole job is to say what a surface IS — and a strongly reflective prop
                // would read as a different category. The lighting is wanted for shape; the
                // reflection is not.
                if (surfaceColours.x < 0.5f)
                {
                    lit += specular;
                }
            }

            // The world's fog, last of everything — PixelFog, above. **Under a water volume's height fog instead, in a refraction view** (B62): PIXEL_FOG_TYPE_HEIGHT,
            // `CalcWaterFogAlpha` (common_ps_fxc.h:213) blended unsquared (:297), and the factor written to
            // alpha — `WRITEWATERFOGTODESTALPHA` (lightmappedgeneric_ps2_3_x.h:575), which is the depth the
            // water shader reads back out of `_rt_WaterRefraction`.
            // A modulating material reaches the height fog since B637 and keeps its scale exemption through ToneMapScale.

            // **The base's alpha is no coverage where the material uses it as a mask** (B973): the output is then
            // g_DiffuseModulation.a alone — self-illumination, $blendtintbybasealpha, $basealphaenvmapmask
            // (vertexlit_and_unlit_generic_ps2x.fxc:374-378) and $basemapalphaphongmask (skin_ps20b.fxc:370-374).
            bool alphaIsMask = bump.z > 0.5f || tintControl.x > 0.5f || (phongControl.z > 0.5f && phongControl.w > 0.5f) ||
                (envmapControl.y > 0.5f && envmapControl.y < 1.5f);

            // **`Modulate` goes to a gray of 0.5 as its alpha does to nothing** (B1290): `lerp( g_WhiteGrayMix.rgb, resultColor.rgb, resultColor.a )`
            // (modulate_ps2x.fxc:34), 0.5 for `$mod2x`, where it leaves what is behind alone, and for plain Modulate too, whose constant is
            // called white (modulate_dx9.cpp:226-237). DecalModulate asks no alpha.
            if (tintControl.w > 1.5f)
            {
                lit = lerp(float3(0.5f, 0.5f, 0.5f), saturate(lit), saturate(albedo.a * painted));
            }

            float4 result = float4(
                ViewFog(lit, input.wpos, tintControl.z, tintControl.w),
                DestinationAlpha(input.wpos, tintControl.z, (alphaIsMask ? modulation.a : albedo.a) * painted));

            // **A modulating material works in GAMMA values from sample to blend, on every path** (B641). Valve's
            // DecalModulate and Modulate read their texture and write the target with sRGB off
            // (DecalModulate_dx9.cpp:74-75), so the blend multiplies stored values: dst · 2s, or dst · s. Its texture is
            // uploaded without the sRGB view, so `albedo` is already the stored texel, filtered in gamma as Valve's sampler
            // filters it (B641 review). The renderer draws these runs through a non-sRGB twin of the bound target
            // (`UseGammaTarget`), and gammaOutput.x says the twin is bound: the value goes out as it is. A target without
            // one gets the texel DECODED to linear instead, the linear blend, rather than a gamma value through an sRGB view.
            // One exit, so the water-fog branch above is covered too, which a modulating material reaches since B637. Both
            // fog branches lerp toward their grey BEFORE this decode, so the fallback decodes a fogged gamma value.
            if (tintControl.w > 0.5f && gammaOutput.x < 0.5f)
            {
                float3 stored = saturate(result.rgb);
                result.rgb = stored <= 0.04045f
                    ? stored / 12.92f
                    : pow((stored + 0.055f) / 1.055f, 2.4f);
            }

            return result;
        }
        """;

    private ComPtr<ID3D11VertexShader> _vertexShader;
    private ComPtr<ID3D11PixelShader> _pixelShader;
    private ComPtr<ID3D11InputLayout> _layout;
    private ComPtr<ID3D11Buffer> _vertices;
    private ComPtr<ID3D11Buffer> _camera;
    private ComPtr<ID3D11Buffer> _model;

    /// <summary>The bone matrices skinning the current draw.</summary>
    private ComPtr<ID3D11Buffer> _bones;

    private Dictionary<string, IReadOnlyList<IReadOnlyList<WorldBatch>>> _modelBatches =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What every sampler here comes from, and what releases them.</summary>
    private readonly TextureSamplers _samplers;
    private ComPtr<ID3D11SamplerState> _wrapSampler;
    private ComPtr<ID3D11SamplerState> _clampSampler;

    /// <summary>The first and the last of the registers <see cref="SamplerOf"/> gives out; below them are the shared ones.</summary>
    private const uint FirstTextureSampler = 3;
    private const uint LastTextureSampler = 15;

    /// <summary>`envMap`'s register.</summary>
    private const uint CubeSlot = 5;

    /// <summary>The sampler register the shader reads a texture register through, for each one that holds a file's texture.</summary>
    /// <param name="slot">The texture's register.</param>
    /// <returns>Its sampler's.</returns>
    internal static uint SamplerOf(uint slot) => slot switch
    {
        CubeSlot => FirstTextureSampler,
        0 => 4,
        2 => 5,
        3 => 6,
        4 => 7,
        10 => 8,
        11 => 9,
        15 => 10,
        16 => 11,
        EnvmapMaskTextureSlot => 12,
        6 => 13,
        RefractNormalSlot or EyeCorneaSlot or EyeIrisSlot => 14,
        RefractTintSlot or EyeOcclusionSlot or EyeBumpSlot => LastTextureSampler,
        _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, "no file's texture is read there"),
    };

    /// <summary>The flags of each of the table's textures that has any a sampler reads, by its view (B1003).</summary>
    /// <remarks>Beside <see cref="TextureSamplers.TagOf"/>, which asks the driver: this is read some eight times a draw.</remarks>
    private readonly Dictionary<nint, uint> _samplingFlags = [];

    /// <summary>What each register holds, so a run of textures alike sets none again; true only between two <see cref="ResetSampling"/>.</summary>
    private readonly uint[] _boundSampling = new uint[LastTextureSampler + 1];

    /// <summary>Binds one of the table's textures and the sampler its flags chose: `BindTexture` and the `SetFilteringAndClampingMode` it runs.</summary>
    /// <param name="context">The context.</param>
    /// <param name="slot">The texture's register.</param>
    /// <param name="view">The texture; a null one empties the slot and leaves the sampler.</param>
    private void BindTexture(ComPtr<ID3D11DeviceContext> context, uint slot, ComPtr<ID3D11ShaderResourceView> view)
    {
        context.PSSetShaderResources(slot, 1, ref view);

        if (view.Handle is not null)
        {
            SetSampling(context, slot, _samplingFlags.GetValueOrDefault((nint)view.Handle));
        }
    }

    private void SetSampling(ComPtr<ID3D11DeviceContext> context, uint slot, uint flags)
    {
        uint sampler = SamplerOf(slot);

        if (_boundSampling[sampler] == flags)
        {
            return;
        }

        ComPtr<ID3D11SamplerState> chosen = _samplers.Of(_device, flags);

        context.PSSetSamplers(sampler, 1, ref chosen);
        _boundSampling[sampler] = flags;
    }

    /// <summary>Every texture's register back to the plain sampler, at each way into this renderer: others share the context.</summary>
    /// <param name="context">The context.</param>
    private void ResetSampling(ComPtr<ID3D11DeviceContext> context)
    {
        const uint Count = LastTextureSampler - FirstTextureSampler + 1;

        ID3D11SamplerState** plain = stackalloc ID3D11SamplerState*[(int)Count];

        new Span<nint>(plain, (int)Count).Fill((nint)_wrapSampler.Handle);
        context.PSSetSamplers(FirstTextureSampler, Count, plain);
        Array.Clear(_boundSampling);
    }

    /// <summary>
    /// Uploads one texture, forcing an opaque material to be opaque.
    /// </summary>
    /// <remarks>
    /// **The shader clips on alpha, so a material that never asked for that must not carry it.** A
    /// VTF's alpha channel is only meaningful when the material says <c>$alphatest</c> or
    /// <c>$translucent</c>; plenty of opaque textures store something else there, or nothing, and
    /// clipping on it would punch holes through solid walls. Forcing it here means one shader path
    /// serves both without a per-batch switch.
    /// </remarks>
    /// <summary>Uploads one texture, for a caller outside this type's material table.</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">The device context.</param>
    /// <param name="texture">The image, or null for no texture.</param>
    /// <param name="srgb">Whether it is read through the sRGB curve — not for a sky's RGBS face (B461).</param>
    /// <returns>A view, or a default handle when there was nothing to upload.</returns>
    /// <remarks>
    /// **Exposed for the 2D skybox, whose materials are not in the map's table at all** — sky
    /// brushes carry `tools/toolsskybox` and the sky itself comes from `worldspawn`'s `skyname`
    /// (B303). Sharing this rather than copying it keeps one answer to what a VTF becomes.
    /// </remarks>
    internal static ComPtr<ID3D11ShaderResourceView> UploadTexture(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapTexture? texture, bool srgb = true)
    {
        if (texture is not { } present)
        {
            return default;
        }

        // **Alpha is uploaded as it was authored, and nothing is flattened.**
        //
        // This used to force alpha to 255 for anything not transparent or self-illuminated, and
        // the reason was a workaround: the pixel shader clipped on alpha unconditionally, so an
        // opaque material whose texture carried a stray alpha channel would have been cut away
        // entirely.
        //
        // That clip is now gated on the material's own $alphatest flag, which is what the engine
        // does - EnableAlphaTest( IS_FLAG_SET(MATERIAL_VAR_ALPHATEST) ) - so the workaround
        // protects nothing and costs the alpha that decals and translucent materials need to blend
        // with. A decal drawn against a flattened alpha paints its whole quad as solid colour,
        // which is what made the patch under a health pack look like a placeholder marker.
        ComPtr<ID3D11ShaderResourceView> view = CreateTexture(
            device, context, present.Width, present.Height, present.Image, present.Flags, srgb, present.LevelsLeftOut(Picmip.Of(device)));

        TextureSamplers.Tag(view, present.Flags);

        return view;
    }

    /// <summary>What one upload of the material table has put on the device, by its levels and what reads them.</summary>
    /// <remarks>Each holds a reference of its own, so a slot that lets go of a view leaves it good for the next.</remarks>
    private readonly Dictionary<(object Levels, UploadedAs As), ComPtr<ID3D11ShaderResourceView>> _shared = [];

    /// <summary>Whether an upload of the table is running, the only time <see cref="_shared"/> is used (<see cref="Sharing"/>).</summary>
    private bool _sharing;

    /// <summary>How many textures the last upload left for it to let go of: none, always. For a test.</summary>
    internal int StillShared => _shared.Count;

    private enum UploadedAs
    {
        Raw,
        Srgb,

        /// <summary>The thumbnail of the texture whose levels these are.</summary>
        Thumbnail,

        /// <summary>The cube whose first face these are.</summary>
        Cube,
    }

    /// <summary>
    /// One texture on the device for every material slot that reads one file the same way (B968): the engine finds a texture
    /// by name and hands every material the one (<c>IMaterialSystem::FindTexture</c>, `imaterialsystem.h:948`).
    /// </summary>
    /// <param name="levels">The image's levels, which a load's materials share (<c>TextureFiles</c>).</param>
    /// <param name="read">How it is read.</param>
    /// <param name="create">Uploads it the first time.</param>
    /// <returns>A view the caller releases.</returns>
    private ComPtr<ID3D11ShaderResourceView> Shared(
        object levels, UploadedAs read, Func<ComPtr<ID3D11ShaderResourceView>> create)
    {
        // A first draw's own upload, a screen overlay's: nothing would let go of the table's reference (B968 review, Grok).
        if (!_sharing)
        {
            return create();
        }

        if (!_shared.TryGetValue((levels, read), out ComPtr<ID3D11ShaderResourceView> view))
        {
            view = create();

            if (view.Handle is null)
            {
                return view;
            }

            _shared.Add((levels, read), view);
        }

        view.AddRef();
        return view;
    }

    private ComPtr<ID3D11ShaderResourceView> Upload(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapTexture? texture, bool srgb = true)
    {
        if (texture is not { } present)
        {
            return default;
        }

        ComPtr<ID3D11ShaderResourceView> view = Shared(
            present.Image.Levels, srgb ? UploadedAs.Srgb : UploadedAs.Raw, () => UploadTexture(device, context, present, srgb));

        // From the texture rather than its view's tag: one read ahead (`ShareAhead`) carries none.
        NoteSampling(view, present.Flags);

        return view;
    }

    /// <summary>Files a view's flags for <see cref="BindTexture"/>, over whatever a released view at the same address left.</summary>
    private void NoteSampling(ComPtr<ID3D11ShaderResourceView> view, uint flags)
    {
        uint key = TextureSamplers.Key(flags);

        if (key == 0)
        {
            _samplingFlags.Remove((nint)view.Handle);
        }
        else if (view.Handle is not null)
        {
            _samplingFlags[(nint)view.Handle] = key;
        }
    }

    /// <summary>
    /// Puts the base textures and bump maps on the device from every core, before the table is walked on one (B968): each is
    /// read from its file here, and the walk then finds them shared.
    /// </summary>
    /// <param name="device">The device, which makes a texture on any thread; the context, which does not, is not used.</param>
    /// <param name="assets">The map's assets.</param>
    /// <param name="from">The first material to upload.</param>
    private void ShareAhead(ComPtr<ID3D11Device> device, MapAssets assets, int from)
    {
        (MapTexture Texture, bool Srgb)[] wanted =
        [
            .. assets.Textures.Skip(from).OfType<MapTexture>().Select(texture => (texture, !Modulates(texture)))
                .Concat(assets.Bumps.Skip(from).OfType<MapBump>().Select(bump => (bump.Texture, SamplerSrgb.ReadsAsSrgb(MaterialSampler.Bump))))

                // Mips for anything else are made on the context.
                .Where(asked => asked.Item1.Image.IsNative)
                .DistinctBy(asked => (asked.Item1.Image.Levels, asked.Item2)),
        ];
        ComPtr<ID3D11ShaderResourceView>[] views = new ComPtr<ID3D11ShaderResourceView>[wanted.Length];
        int? picmip = Picmip.Of(device);

        // One array a core rather than one a file, which was 1.2 GB of garbage on f12: creation copies what it is given.
        System.Collections.Concurrent.ConcurrentBag<byte[]> buffers = [];

        try
        {
            System.Threading.Tasks.Parallel.For(0, wanted.Length, index =>
            {
                (MapTexture texture, bool srgb) = wanted[index];

                byte[]? buffer = null;

                byte[] Into(int bytes)
                {
                    if (!buffers.TryTake(out buffer) || buffer.Length < bytes)
                    {
                        buffer = new byte[System.Numerics.BitOperations.RoundUpToPowerOf2((uint)bytes)];
                    }

                    return buffer;
                }

                try
                {
                    views[index] = CreateBlockTexture(
                        device, texture.Width, texture.Height, texture.Image.Loaded(Into), srgb, texture.Flags, texture.LevelsLeftOut(picmip));
                }
                catch (Exception failure) when (failure is System.IO.IOException or System.IO.InvalidDataException)
                {
                    // Left to the walk, which asks again and says what it draws instead (`CreateTexture`).
                    _render.LogDebug(failure, "a texture's file did not read ahead");
                }

                if (buffer is not null)
                {
                    buffers.Add(buffer);
                }
            });
        }
        catch (AggregateException failure) when (failure.InnerException is { } first)
        {
            // As the walk would throw it, which is what its caller answers.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first);
        }
        finally
        {
            for (int index = 0; index < wanted.Length; index++)
            {
                if (views[index].Handle is not null)
                {
                    _shared[(wanted[index].Texture.Image.Levels, wanted[index].Srgb ? UploadedAs.Srgb : UploadedAs.Raw)] = views[index];
                }
            }
        }
    }

    /// <summary>Runs one upload of the table, whose slots share, and lets go of what they shared through.</summary>
    /// <param name="upload">The upload.</param>
    private void Sharing(Action upload)
    {
        _sharing = true;

        try
        {
            upload();
        }
        finally
        {
            _sharing = false;

            foreach (ComPtr<ID3D11ShaderResourceView> view in _shared.Values)
            {
                view.Dispose();
            }

            _shared.Clear();
        }
    }


    /// <summary>Rasteriser state that draws both sides of a triangle.</summary>
    /// <remarks>
    /// **D3D culls back faces by default, and displacement terrain wound the other way.** The
    /// quads that come straight out of the BSP wind one way; the grid this project builds when it
    /// subdivides a displacement winds the other, so every terrain triangle was discarded and the
    /// ground of mid and second rendered as background. It looked exactly like a black texture.
    ///
    /// Culling is turned off rather than the winding corrected, because the winding is not the
    /// thing being relied on: which faces to draw is already decided by their NORMAL, in
    /// BspGeometry and MapWorldBuilder, where a downward-facing surface is dropped. Asking the
    /// rasteriser to make the same decision from vertex order is a second source of truth that can
    /// disagree with the first - and did.
    /// </remarks>
    private ComPtr<ID3D11RasterizerState> _bothSides;

    /// <summary>Back faces culled, for models — Source culls them and their materials expect it.</summary>
    private ComPtr<ID3D11RasterizerState> _modelCull;

    /// <summary>Back faces culled for the world's surfaces (B1208), water's first (B657); no model-cull experiment reaches it.</summary>
    private ComPtr<ID3D11RasterizerState> _waterCull;

    /// <summary>The same state wound the other way, for a mirrored viewmodel.</summary>
    private ComPtr<ID3D11RasterizerState> _viewmodelCull;

    private readonly List<ComPtr<ID3D11ShaderResourceView>> _textures = [];

    /// <summary>Which table index each whole-model override material took, by VMT path.</summary>
    /// <remarks>
    /// **A path in and an ordinary material index out**, so an override needs no second bind path of
    /// its own — see <see cref="MapAssets.OverrideMaterials"/>, which appends them to the same table
    /// every face and every model batch indexes. `DrawModel` substitutes the index and everything
    /// downstream follows: textures, detail, bump, cubemap, light warp, constants, proxies, blend
    /// and depth.
    /// </remarks>
    private IReadOnlyDictionary<string, int> _overrideMaterials =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The studio render's wireframe material, which every model mesh draws with under <c>mat_wireframe</c>, or null (B788).</summary>
    private WireframeMaterial? _modelWireframe;

    /// <summary>The engine's debug wireframe materials, by path (B803); see <see cref="MapAssets.EngineWireframes"/>.</summary>
    private IReadOnlyDictionary<string, WireframeMaterial> _engineWireframes = new Dictionary<string, WireframeMaterial>();

    /// <summary>No depth test and no depth write: <c>MATERIAL_VAR_IGNOREZ</c>, for the wireframe material (B788).</summary>
    private ComPtr<ID3D11DepthStencilState> _depthIgnored;

    /// <summary>Which materials the engine adds rather than paints, by index.</summary>
    /// <remarks>
    /// **Drawn in a second pass with additive blending, which is what the engine does.** Source
    /// returns BT_ADD for <c>$additive</c>, so a light cone brightens what it covers and its dark
    /// parts contribute nothing. Drawn opaque it is a solid black cone; skipped entirely - which
    /// this did first - the glow is simply missing. Neither is what the map says.
    ///
    /// Five of cp_process_f12's 285 materials are additive.
    /// </remarks>
    private readonly HashSet<int> _additive = [];

    /// <summary>The additive ones that are translucent too: <c>BT_BLENDADD</c>, weighed by their alpha (B976).</summary>
    private readonly HashSet<int> _blendAdded = [];

    /// <summary>Those translucent by their own <c>$alpha</c> alone, so opaque on a draw that writes it to one (B974).</summary>
    private readonly HashSet<int> _opaqueAtFullAlpha = [];

    /// <summary>Those with a proxy that writes <c>$alpha</c>; whether after the draw has or before, <see cref="_modelWritesLast"/>.</summary>
    private readonly HashSet<int> _alphaDriven = [];

    /// <summary>
    /// `MATERIAL_SINGLE_THREADED`, `mat_queue_mode 0`'s: a model's proxies then run in its bind, after its draw has written `$color` and `$alpha`
    /// (`CMatRenderContext::Bind`, materialsystem.dll `0x18003079c`). Threaded, that bind runs none.
    /// </summary>
    public bool SingleThreaded { get; set; }

    /// <summary>
    /// Whether the model being drawn writes `$color` and `$alpha` over what its proxies wrote (B1266): with the materials threaded they run first
    /// (`InvokeBindProxies`, studiorender.dll `0x180057be0`), and the draw is queued behind them. A brush entity's run in its bind either way.
    /// </summary>
    private bool _modelWritesLast;

    /// <summary><c>EvaluateBlendRequirements</c>' <c>isTranslucent</c> for one draw.</summary>
    /// <param name="material">The material index.</param>
    /// <param name="alpha">The draw's own alpha, `IsAlphaModulating()` below one.</param>
    /// <param name="writes">Whether the draw writes `$alpha` with it, so the material's own is not read.</param>
    /// <remarks>One a proxy drives is taken as below one throughout: at the moment it reaches one, only its depth write differs.</remarks>
    private bool IsTranslucent(int material, float alpha, bool writes) =>
        alpha < 1f || (writes && !_modelWritesLast && _alphaDriven.Contains(material)) ||
        ((_translucent.Contains(material) || _blendAdded.Contains(material)) && !(writes && _opaqueAtFullAlpha.Contains(material)));

    /// <summary>Materials blended with what is behind them, drawn last and sorted.</summary>
    private readonly HashSet<int> _translucent = [];

    /// <summary>Those of <see cref="_translucent"/> whose draw leaves the picture as it is (<see cref="MapTexture.IsClear"/>), so it is left out (B1352).</summary>
    private readonly HashSet<int> _clear = [];

    /// <summary>Alpha-tested materials (<c>$alphatest</c>, <c>IsAlphaTested()</c>), which a shadow caster draws by their texture's alpha.</summary>
    private readonly HashSet<int> _alphaTested = [];

    /// <summary>Each model <c>Refract</c> material by index, with its uploaded normal map and tint (B506).</summary>
    private readonly Dictionary<int, (RefractMaterial Material, ComPtr<ID3D11ShaderResourceView> Normal, ComPtr<ID3D11ShaderResourceView> Tint)> _refracts = [];

    private ComPtr<ID3D11PixelShader> _refractModelShader;
    private ComPtr<ID3D11Buffer> _refractModelConstants;

    /// <summary>Each model material's cloak pass by index — <c>$cloakpassenabled</c>.</summary>
    private readonly Dictionary<int, CloakPass> _cloaks = [];

    private ComPtr<ID3D11PixelShader> _cloakShader;

    /// <summary><c>EnableDepthWrites( true )</c> over the default test, as <c>DrawCloakBlendedPass</c> leaves it.</summary>
    private ComPtr<ID3D11DepthStencilState> _cloakDepth;

    /// <summary>Materials that mark a surface rather than being one — <c>$decal</c>.</summary>
    /// <remarks>
    /// **The key that makes depth state a property of the MATERIAL (B135).** In Source every shader
    /// declares its own render state in a <c>SHADOW_STATE</c> block and the material system applies
    /// it on bind, so passes can be reordered freely and none inherits anything. This project set
    /// state per pass instead, and the same defect appeared twice from opposite directions: a
    /// translucent pass leaving a read-only depth state behind, so models drew without depth writes
    /// (B72); and an overlay pass leaving the same state behind, so static props did (B135).
    ///
    /// <c>SetMaterial</c> now chooses the depth state from this and the blend sets above, which is
    /// the engine's arrangement rather than a rule about who tidies up.
    /// </remarks>
    private readonly HashSet<int> _decalMaterials = [];

    /// <summary>Materials whose shader reads vertex alpha, so an overlay's fade ramp shows (B329).</summary>
    private readonly HashSet<int> _vertexAlphaMaterials = [];

    /// <summary>Materials that multiply what is behind them; the value says whether it doubles.</summary>
    private readonly Dictionary<int, bool> _modulate = [];

    /// <summary>
    /// Materials drawn with <c>SHADER_POLYOFFSET_DECAL</c> — `DecalModulate`, which asks in its SHADOW_STATE
    /// (DecalModulate_dx9.cpp:67), and every one that says `$decal`, for which shaderlib's <c>SetInitialShadowState</c> asks (B1364) — on
    /// every bind, a brush face's as much as a decal's (B635 review).
    /// </summary>
    private readonly HashSet<int> _decalPolyOffsetMaterials = [];

    /// <summary>Materials that draw from both sides — the engine's MATERIAL_VAR_NOCULL.</summary>
    private readonly HashSet<int> _noCull = [];

    /// <summary>The translucent batches, farthest first.</summary>
    private IReadOnlyList<WorldBatch> _sortedTranslucent = [];

    /// <summary>The overlay draws for this view, in the engine's order; null until a view queues them.</summary>
    /// <remarks>
    /// **Set per view by the caller, from <c>OverlayRenderLists</c>** (B457): the engine queues overlays each frame from the
    /// surfaces its walk reached, so the order is the view's and not the build's. Null after a material upload, like
    /// <see cref="TranslucentLeaves"/>, because which surfaces are translucent decides it.
    /// </remarks>
    public IReadOnlyList<WorldBatch>? Overlays { get; set; }

    /// <summary>The view origin from the last <see cref="SetCamera"/>, for overlay fade; null with no eye.</summary>
    private (float X, float Y, float Z)? _eye;

    /// <summary>Depth state for an opaque pass: tested and written, nearer wins.</summary>
    /// <remarks>
    /// **Owned here because the props pass has to ESTABLISH it, not inherit it (B135).** The overlay
    /// pass immediately before sets depth writes off — correctly, a marking must not occlude — and
    /// the props pass then ran with that state, so static props stopped writing depth altogether.
    /// Two props no longer occluded each other, and whichever drew last won per pixel: on
    /// cp_process's mid, the rocks behind a shipping container drew straight through it.
    ///
    /// Exactly the defect B72 records, in the other direction — there a translucent pass left a
    /// read-only state behind and the model pass inherited it. The rule it produced is the one that
    /// was broken here: **a pass that depends on a state establishes it.**
    /// </remarks>
    private ComPtr<ID3D11DepthStencilState> _depthWrite;

    /// <summary>Depth state for the overlay pass, built from <see cref="DecalState"/>.</summary>
    /// <remarks>
    /// Tested, never written, compared <c>LessEqual</c>. The values and the reasoning behind each
    /// are on <see cref="DecalState"/>, which is also what
    /// <c>DecalRenderStateConformanceTests</c> compares against Valve's — deliberately one place,
    /// so a number and its justification cannot drift apart.
    ///
    /// Valve's decal shaders set this for sprayed decals rather than for overlays, so applying it
    /// here is an interpolation (D44) rather than a transcription. The reasoning stands on its own:
    /// nothing that marks a surface should occlude what stands in front of it.
    /// </remarks>
    private ComPtr<ID3D11DepthStencilState> _decalDepth;

    /// <summary>Rasteriser state for the overlay pass, built from <see cref="DecalState"/>.</summary>
    /// <remarks>
    /// Back faces culled, no constant bias, Valve's slope-scaled term. Each of those three and its
    /// reason are on <see cref="DecalState"/>.
    ///
    /// **The history worth keeping here is what the constant bias did when it was applied.** At
    /// 262144/2²⁴ it is 1.6% of the depth range, and this projection is orthographic over a whole
    /// map's height — so 1.6% of a 1,600-unit range is **twenty-five world units**, taller than a
    /// health pack. The visible result was a marking painted over the pickup standing on it, with
    /// the pack's shape faintly showing through, reported as "the health packs are not drawing" and
    /// chased through the model pipeline for an evening. Comparing against TF2 itself is what
    /// settled it: in game the pack sits clearly on top of a much smaller patch.
    /// </remarks>
    private ComPtr<ID3D11RasterizerState> _decalOffset;

    /// <summary>The marking rasteriser plus <c>SHADER_POLYOFFSET_DECAL</c>, for a shader that requests it (DecalModulate).</summary>
    private ComPtr<ID3D11RasterizerState> _decalPolyOffset;

    /// <summary>Each draw state's twin with <c>SHADER_POLYOFFSET_DECAL</c> added and its culling kept, by the state's handle.</summary>
    private Dictionary<nint, ComPtr<ID3D11RasterizerState>> _polyOffsetFor = [];

    /// <summary>The state a run draws with: <paramref name="drawn"/>, plus the decal polygon offset for a shader that asks.</summary>
    /// <param name="drawn">The state the draw would use: its culling is kept.</param>
    /// <param name="material">The material index.</param>
    /// <returns>The offset twin of <paramref name="drawn"/> for DecalModulate, else <paramref name="drawn"/> itself.</returns>
    private ComPtr<ID3D11RasterizerState> WithDecalOffset(ComPtr<ID3D11RasterizerState> drawn, int material) =>
        _decalPolyOffsetMaterials.Contains(material) && _polyOffsetFor.TryGetValue((nint)drawn.Handle, out ComPtr<ID3D11RasterizerState> twin)
            ? twin
            : drawn;

    /// <summary>Blend state that ADDS a fragment to what is already there.</summary>
    private ComPtr<ID3D11BlendState> _addBlend;

    /// <summary><c>BT_BLENDADD</c>: an additive material that is translucent (B976), or whose entity is fading (B973).</summary>
    private ComPtr<ID3D11BlendState> _blendAddBlend;
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _blendTextures = [];
    private ComPtr<ID3D11ShaderResourceView> _lightmap;
    private ComPtr<ID3D11ShaderResourceView> _white;

    /// <summary>A genuinely white 1x1, for a material that legitimately has no base texture.</summary>
    /// <remarks>
    /// **<see cref="_white"/> is the magenta chequer despite its name**, so anything wanting a
    /// neutral has to use this instead. See B62: a `Water` material declares no `$basetexture` and
    /// binding the chequer for it drew a broken-content marker on a healthy map.
    /// </remarks>
    private ComPtr<ID3D11ShaderResourceView> _flatWhite;

    /// <summary>Materials with no base texture whose SHADER does not want one.</summary>
    /// <remarks>
    /// Water, today. Kept apart from <see cref="_chequered"/> because the two mean opposite things:
    /// one is content that failed to load, the other is content that was never supposed to be there.
    /// </remarks>
    private readonly HashSet<int> _untextured = [];

    /// <summary>Material indices seen outside the table, so each is reported once.</summary>
    private readonly HashSet<int> _unindexed = [];

    /// <summary>Valve's measurement grid, drawn under the category tint.</summary>
    private ComPtr<ID3D11ShaderResourceView> _devGrid;

    /// <summary>Materials that resolved to nothing and draw as the missing-material chequer.</summary>
    /// <remarks>
    /// **Kept so the category view can show Valve's chequer rather than a colour standing in for
    /// it.** An unresolved material is magenta-and-black chequered in the engine and in every Source
    /// tool, and that pattern is the signal — a flat colour saying "missing" is a translation of it,
    /// and the owner's rule is that where Valve has a real appearance we use it: "if valves stuff is
    /// suppose to be checkered then we need to do that".
    /// </remarks>
    private readonly HashSet<int> _chequered = [];

    /// <summary>Valve's luxel grid, sampled at lightmap coordinates for mat_luxels.</summary>
    private ComPtr<ID3D11ShaderResourceView> _luxelGrid;

    /// <summary>The detail pattern for each material, empty where it has none.</summary>
    /// <summary>Each material's VTF thumbnail, for <c>mat_showlowresimage</c>.</summary>
    /// <remarks>
    /// Indexed by material like <see cref="_textures"/>, with a default handle where the file
    /// carried no thumbnail. Kept as its own list rather than folded into the texture list because
    /// the two are bound to different slots and only one of them is ever drawn.
    /// </remarks>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _thumbnails = [];

    private readonly List<ComPtr<ID3D11ShaderResourceView>> _details = [];

    /// <summary>The bump map for each material, empty where it has none.</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _bumps = [];

    /// <summary>The baked reflection for each material, as a cube view, or a null handle.</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _cubemaps = [];

    /// <summary>
    /// Every cubemap the map baked, uploaded, in the same order as <see cref="_placements"/>.
    /// </summary>
    /// <remarks>
    /// **Indexed by PLACEMENT, not by material**, which is the whole difference between this and
    /// <see cref="_cubemaps"/>. A brush face reflects the cube vbsp named in its material; a model
    /// reflects whichever placement it stands nearest, so the same material on two props in two
    /// rooms takes two different cubes and neither can be attached to the material.
    /// </remarks>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _placedCubemaps = [];

    /// <summary>Where each of <see cref="_placedCubemaps"/> stands, in world units.</summary>
    private readonly List<BspCubemap> _placements = [];

    /// <summary>Model paths whose chosen cubemap has been reported, so each is said once.</summary>
    private readonly HashSet<string> _reportedCubemap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Material indices whose reflection parameters have been reported (B170).</summary>
    private readonly HashSet<int> _reportedEnvmap = [];


    /// <summary>Model paths whose drawn material indices have been reported (B170).</summary>
    private readonly HashSet<string> _reportedBatchMaterials =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The same, drawn under <c>mat_wireframe</c>, whose bound material differs (B788).</summary>
    private readonly HashSet<string> _reportedWireframeBatchMaterials =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The materials that reflect the map's own cubemap rather than one of their own.
    /// </summary>
    /// <remarks>
    /// These asked for the literal <c>env_cubemap</c>. <c>LightmappedGeneric</c> refuses that on
    /// brushwork and <c>VertexLitGeneric</c> keeps it, so in practice this is every reflective
    /// model material on the map — and the reason a prop needs a search a wall does not.
    /// </remarks>
    private readonly HashSet<int> _usesLocalCubemap = [];

    /// <summary>What <c>envmapControl.w</c> is offset by for a skin-shader material; the pixel shader's 10.</summary>
    private const float SkinFresnelBase = 10f;

    /// <summary>The authored lighting ramp for each material, empty where there is none.</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _lightWarps = [];

    /// <summary>
    /// Whether each material's shader sends its modulation colour to the pixel shader in linear space
    /// (<see cref="ModelMaterialShading.ConvertsModulation"/>, B514).
    /// </summary>
    private readonly List<bool> _convertsModulation = [];

    /// <summary>
    /// A skin material's reflection as the generic path draws it (<see cref="MapGenericReflection"/>), one per setting in
    /// <see cref="SkinOffSetting"/>'s order; null for every other material (B720).
    /// </summary>
    private readonly List<SkinOffReflection[]?> _genericReflections = [];

    /// <summary>One setting's generic reflection: eight constants from <see cref="EnvmapSlot"/>, and whether the base is <c>TEXTURE_BLACK</c>.</summary>
    /// <param name="Constants">Tint, contrast, saturation, mask, presence and Fresnel.</param>
    /// <param name="BlackBase">No <c>$basetexture</c> beside a defined envmap (`vertexlitgeneric_dx9_helper.cpp:938-941`).</param>
    /// <param name="UndefinedWithoutSpecular">That setting's params pass undefines the envmap under <c>mat_specular 0</c> (B720 part 5).</param>
    private sealed record SkinOffReflection(float[] Constants, bool BlackBase, bool UndefinedWithoutSpecular = false)
    {
        /// <summary>The constants for one setting, or none at all where its params pass undefined the envmap (and the base stays white).</summary>
        public static SkinOffReflection Of(MapGenericReflection? generic, bool bumped)
        {
            if (generic is not { } value)
            {
                return new([1f, 1f, 1f, 0f, 1f, 0f, 0f, 1f], BlackBase: false);
            }

            float mask = value.MaskedByNormalMapAlpha && bumped ? 2f : MaskOf(value.MaskedByBaseAlpha);

            return new(
                [value.Tint.Red, value.Tint.Green, value.Tint.Blue, value.Contrast, value.Saturation, mask, Presence(value.MaskedByMaskTexture), 1f],
                value.BlackBase,
                value.UndefinedWithoutSpecular);

            static float MaskOf(bool baseAlpha) => baseAlpha ? 1f : 0f;
        }
    }

    /// <summary>
    /// Which of a skin material's generic reflections this bind draws: 0 <c>mat_phong 0</c>, 1 <c>mat_bumpmap 0</c>, 2 both;
    /// meaningful only while <see cref="SkinOffAtBind"/>.
    /// </summary>
    private int SkinOffSetting
    {
        get
        {
            if (_cameraSwitches.Phong)
            {
                return 1;
            }

            return DrawBumped ? 0 : 2;
        }
    }

    /// <summary>
    /// Model-shader materials (VertexLitGeneric, UnlitGeneric) that mask a reflection by the bump map's alpha, which
    /// <c>mat_bumpmap 0</c> reads from <c>TEXTURE_NORMALMAP_FLAT</c> instead (B720). A world face is not here: the
    /// lightmapped helper binds the unloaded <c>$bumpmap</c> itself (`lightmappedgeneric_dx9_helper.cpp:814-819`), which is
    /// the error texture (<see cref="ReadsTheErrorTextureAsItsBump"/>).
    /// </summary>
    private readonly HashSet<int> _normalAlphaMaskedModels = [];

    /// <summary>Where <c>envmapControl.y</c>, the reflection's mask mode, sits in a material's constants.</summary>
    private const int EnvmapMaskSlot = 45;

    /// <summary>The engine's <c>TEXTURE_BLACK</c>, 1 × 1 BGRX, so its alpha reads 1 (<c>materialsystem.dll</c> <c>0x1800550e0</c>).</summary>
    private ComPtr<ID3D11ShaderResourceView> _flatBlack;

    /// <summary>Where the reflection's eight constants (tint, contrast, saturation, mask, presence, Fresnel) start.</summary>
    private const int EnvmapSlot = 40;

    /// <summary>Where <c>envmapControl.z</c>, the reflection's presence, sits: <see cref="Presence"/>, <see cref="WithoutTheCube"/>, or 0 for none.</summary>
    private const int EnvmapPresenceSlot = 46;

    /// <summary>The texture slot <c>$envmapmask</c> is bound to (B720 part 5); 17-19 belong to the eye and shadow passes.</summary>
    private const uint EnvmapMaskTextureSlot = 20;

    /// <summary>
    /// The presence a drawn reflection carries: 2 where it samples <c>$envmapmask</c> at the base's coordinate (the model
    /// shaders), 3 where at its own (the lightmapped ones, carried in the second coordinate, B720), else 1.
    /// </summary>
    /// <remarks>
    /// 4: a model mask whose alpha also lights the surface (<c>$selfillum_envmapmask_alpha</c>, B720). <see cref="WithoutTheCube"/>
    /// is the same where nothing is reflected.
    /// </remarks>
    private static float Presence(bool maskedByMaskTexture, bool ownCoordinate = false, bool selfIllumFromAlpha = false) =>
        (maskedByMaskTexture, ownCoordinate, selfIllumFromAlpha) switch
        {
            (false, _, _) => 1f,
            (true, true, _) => 3f,
            (true, false, true) => 4f,
            (true, false, false) => 2f,
        };

    /// <summary>
    /// What is left of a <see cref="Presence"/> when no envmap is drawn: -4 for a mask that lights the surface, which asks for
    /// the mask and not for the cube (<c>vertexlitgeneric_dx9_helper.cpp:812</c>; B1255), else 0.
    /// </summary>
    private static float WithoutTheCube(float presence) => MathF.Abs(presence) > 3.5f ? -4f : 0f;

    /// <summary>
    /// Materials whose envmap <c>mat_specular 0</c> undefines on their default draw (<see cref="MapEnvmapShading.UndefinedWithoutSpecular"/>);
    /// a skin material off the skin shader takes its setting's <see cref="SkinOffReflection.UndefinedWithoutSpecular"/> instead.
    /// </summary>
    private readonly HashSet<int> _undefinedWithoutSpecular = [];

    /// <summary>Each material's <see cref="MapEnvmapShading.UndefinedBySwitches"/>, 0 where none or no reflection (B720).</summary>
    private readonly List<int> _undefinedBySwitches = [];

    /// <summary>Each material's <c>$envmapmask</c>, or a null handle where no setting samples one (B720 part 5).</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _envmapMasks = [];

    /// <summary>The generic path's reflection mask mode: 2 the bump map's alpha where one is bound, 1 the base alpha inverted, 0 none.</summary>
    /// <param name="shading">The material's reflection, or null for none.</param>
    /// <param name="bumped">Whether the material has a bump map to read.</param>
    /// <returns>The mode <c>envmapControl.y</c> carries.</returns>
    private static float GenericEnvmapMask(MapEnvmapShading? shading, bool bumped)
    {
        if (shading is { MaskedByNormalMapAlpha: true } && bumped)
        {
            return 2f;
        }

        return shading is { MaskedByBaseAlpha: true } ? 1f : 0f;
    }

    /// <summary>
    /// Lightmapped materials whose reflection is masked by the bump map's alpha (<c>$normalmapalphaenvmapmask</c>), which the
    /// lightmapped params pass never clears (<c>lightmappedgeneric_dx9_helper.cpp:142-152</c>), B720.
    /// </summary>
    private readonly HashSet<int> _normalAlphaMaskedWorld = [];

    /// <summary>The engine's error texture, the 32 × 32 checker a non-texture var binds (<see cref="ErrorTexture"/>).</summary>
    private ComPtr<ID3D11ShaderResourceView> _errorTexture;

    /// <summary>
    /// Whether a lightmapped material's bump slot holds the error texture (B720): its <c>$normalmapalphaenvmapmask</c> binds
    /// <c>$bumpmap</c> to sampler 4 whether or not one loaded (<c>:814-818</c>), and a var that is not a texture — none
    /// named, or one <c>mat_bumpmap 0</c> left unloaded (<c>:195-198</c>) — hands over the error texture
    /// (<c>CMaterialVar::GetTextureValue</c>, <c>materialsystem.dll</c> 0x180021480, never null).
    /// </summary>
    /// <param name="material">The material.</param>
    /// <returns>Whether it does.</returns>
    private bool ReadsTheErrorTextureAsItsBump(int material) =>
        _normalAlphaMaskedWorld.Contains(material) &&
        _errorTexture.Handle is not null &&
        (!DrawBumped || material >= _bumps.Count || _bumps[material].Handle is null);

    /// <summary>What a material binds to slot 4: its bump map, the error texture (<see cref="ReadsTheErrorTextureAsItsBump"/>), or white.</summary>
    /// <param name="material">The material, or negative for none.</param>
    /// <returns>The view.</returns>
    private ComPtr<ID3D11ShaderResourceView> BumpOf(int material)
    {
        if (material < 0)
        {
            return _white;
        }

        if (ReadsTheErrorTextureAsItsBump(material))
        {
            return _errorTexture;
        }

        // `BindTexture( SHADER_SAMPLER3, info.m_nBumpmap, info.m_nBumpFrame )`, on the frame the proxies left (B991).
        if (material < _bumpAnimation.Count && _bumpAnimation[material] is { } path &&
            _detailAnimations.TryGetValue(path, out ComPtr<ID3D11ShaderResourceView>[]? frames) && frames.Length > 0)
        {
            return frames[_boundFrames.Bump % frames.Length];
        }

        return material < _bumps.Count && _bumps[material].Handle is not null ? _bumps[material] : _white;
    }

    /// <summary>Whether this bind draws skin materials with the generic path: <c>mat_bumpmap 0</c> or <c>mat_phong 0</c> (`:1515`, B720).</summary>
    private bool SkinOffAtBind => !DrawBumped || !_cameraSwitches.Phong;

    /// <summary>Each material's <c>$blendmodulatetexture</c>, or a null handle where it has none or the shader would not read it.</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _blendModulations = [];

    /// <summary>Each lightmapped material's <c>$bumpmap2</c>, or a null handle where it has none (B514).</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _bumps2 = [];

    /// <summary>Each material's <c>$selfillummask</c>, or a null handle where it has none.</summary>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _selfIllumMasks = [];

    /// <summary>The fixed multiplier the exponent map's red channel is scaled by.</summary>
    /// <remarks>
    /// <c>fSpecExp = 1.0f + 149.0f * vSpecExpMap.r</c> (<c>skin_ps20b.fxc:268</c>), so the map's
    /// 0..1 spans exponents 1 to 150. <c>$phongexponentfactor</c> replaces this number for the 60
    /// materials that state one.
    /// </remarks>
    private const float ExponentFromMapScale = 149f;

    /// <summary>Each material's <c>$phongexponenttexture</c>, or a null handle (B334).</summary>
    /// <remarks>
    /// **A null handle here means WHITE, not "skip"**, because that is what the engine binds when a
    /// material names no exponent texture (<c>skin_dx9_helper.cpp:565</c>). The shader reads the
    /// slot unconditionally and its three channels all rest at 1, which is exactly the neutral the
    /// arithmetic wants — an exponent of 150, an untouched tint and an unmasked rim. A sampler read
    /// with no view bound returns ZERO in D3D11, which would give an exponent of 1 and a flooded
    /// highlight, so <see cref="_flatWhite"/> is bound in its place.
    ///
    /// **<c>_flatWhite</c> and not <c>_white</c>**, which despite its name is Valve's magenta
    /// chequer — <c>docs/memory/a-neutral-default-must-be-neutral.md</c> is about exactly this
    /// substitution going wrong once already.
    /// </remarks>
    private readonly List<ComPtr<ID3D11ShaderResourceView>> _phongExponentMaps = [];

    /// <summary>Each material's <c>$colortint_base</c>, null where it is not tintable (B330).</summary>
    /// <remarks>
    /// **Non-null is what marks a material as running TF2's paint chain**, so this doubles as the
    /// gate: a material with no `$colortint_base` never builds the variable table and its proxies
    /// cost nothing.
    /// </remarks>
    private readonly List<(float Red, float Green, float Blue)?> _tintBases = [];

    /// <summary>Each material's declared numeric parameters, for its proxy chain (B340).</summary>
    /// <remarks>
    /// Null for the great majority — a material running no proxy has nothing to look up. What this
    /// buys is that a proxy reading a declared CONSTANT finds it, which the engine's `FindVar`
    /// does and a table seeded from proxy outputs alone does not.
    /// </remarks>
    private readonly List<IReadOnlyDictionary<string, (float Red, float Green, float Blue)>?>
        _variables = [];

    /// <summary>The variable table one proxy chain runs against, reused across binds.</summary>
    private readonly Dictionary<string, (float Red, float Green, float Blue)> _proxyVariables =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A writable copy of a material's constants, reused across binds.</summary>
    private float[] _contentsScratch = [];

    /// <summary>One model's packed floats on their way into its immutable buffer; grown only (finding 80).</summary>
    private float[] _modelPackScratch = [];

    /// <summary>Copies a material's constants into the reused buffer, unless they are already there.</summary>
    /// <remarks>
    /// **The stored array is the material's resting state and must never be written**, which is
    /// why every writer copies first; the copy lived only until the buffer was mapped, so one reused
    /// array serves every bind. Copying the scratch onto itself is skipped, so the second writer in
    /// one bind keeps what the first wrote — as the second copy of a copy did.
    /// </remarks>
    private float[] Scratch(float[] contents)
    {
        if (ReferenceEquals(contents, _contentsScratch))
        {
            return contents;
        }

        if (_contentsScratch.Length != contents.Length)
        {
            _contentsScratch = new float[contents.Length];
        }

        contents.CopyTo(_contentsScratch, 0);

        return _contentsScratch;
    }

    /// <summary>Each material's base-texture animation frames, empty where it has none (B341).</summary>
    /// <remarks>
    /// **Uploaded per material rather than per texture path, and that is a deliberate limit.** The
    /// 152 materials animating `$basetexture` mostly animate their own texture, so the duplication
    /// is small; the 6,735 animating `$detail` nearly all animate ONE file — 121 frames of TF2's
    /// fire sheet — and doing those this way would decode it thousands of times. Those need a cache
    /// keyed by path, which B338 records as the design and this is not.
    /// </remarks>
    private readonly List<ComPtr<ID3D11ShaderResourceView>[]> _animationFrames = [];

    /// <summary>Each material's animation rate, from its <c>AnimatedTexture</c> proxy (B341).</summary>
    private readonly List<float> _animationRates = [];

    /// <summary>The frames of every animated DETAIL texture, keyed by path (B342).</summary>
    /// <remarks>
    /// **One upload per FILE, which is the engine's arrangement and the reason this is a
    /// dictionary rather than another per-material list.** 6,735 shipped materials animate
    /// `effects/tiledfire/fireLayeredSlowTiled512.vtf` — 121 frames — and TF2 loads it once.
    /// </remarks>
    private readonly Dictionary<string, ComPtr<ID3D11ShaderResourceView>[]> _detailAnimations =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which animated detail each material uses, and how fast (B342).</summary>
    private readonly List<(string? Path, float Rate)> _detailAnimation = [];

    /// <summary>The frame variables the last bind's proxy chain produced (B343).</summary>
    /// <remarks>
    /// **This is the engine's actual model and the previous one was a shortcut.** A texture's frame
    /// is not computed where it is bound; it is a MATERIAL VARIABLE — `$frame` for the base and
    /// `$detailframe` for the detail — that a proxy writes and the bind then reads, which is why
    /// `BindTexture` takes a frame var index beside the texture var index.
    ///
    /// **Routing through the variable is what makes any chain work, not just `AnimatedTexture`.**
    /// Ten shipped materials compute a frame with `Subtract` and `Clamp` and write `$frame`
    /// directly — no `AnimatedTexture` in sight — and a renderer computing the frame itself can
    /// never honour those. That was the INT-path divergence B339 recorded and could not close.
    ///
    /// Published here rather than returned because `SetMaterial` already runs the chain and the
    /// binds happen around it; the alternative was running the chain twice.
    /// </remarks>
    private (int Base, int Detail, int Bump) _boundFrames;

    /// <summary>The path each material's <c>$bumpmap</c> plays, frames in <c>_detailAnimations</c>; null for a still one (B991).</summary>
    private readonly List<string?> _bumpAnimation = [];

    /// <summary>Each material's shader and whether it is the skin shader's, which decide the space of a proxy's <c>$envmaptint</c> (B904).</summary>
    private readonly List<(string Shader, bool IsSkin)> _reflectsAs = [];

    /// <summary>Each material's <c>$color</c> alone, which <c>$color2</c> multiplies against.</summary>
    private readonly List<(float Red, float Green, float Blue)> _colourFactors = [];

    /// <summary>Each material's <c>$color2</c> alone, or null where its resting modulation already is that (B974).</summary>
    private readonly List<(float Red, float Green, float Blue)?> _secondColourFactors = [];

    /// <summary>What <c>$color</c> holds for the draw being set up, when the draw or a proxy wrote it; null when it is the material's.</summary>
    private (float Red, float Green, float Blue)? _writtenColour;

    /// <summary>What <c>$color2</c> holds for the draw being set up.</summary>
    private (float Red, float Green, float Blue) _secondColour;

    /// <summary>The proxies each material runs, empty for the great majority.</summary>
    private IReadOnlyList<IReadOnlyList<MaterialProxy>> _proxies = [];

    /// <summary>The engine's <c>gpGlobals-&gt;curtime</c> for the frame drawn, in seconds.</summary>
    /// <remarks>
    /// **The one input every time-driven proxy takes** (B914). The client's clock, `CurTickAt` times the
    /// tick interval: not demo time, since a slam steps it and a server pause holds it, and never wall
    /// clock, so a paused viewer holds its beams still and a seek moves them to where they were. The
    /// live device sets it from `ProxySeconds` each frame; an offscreen target from its own `Seconds`.
    /// </remarks>
    public double Seconds { get; set; }

    /// <summary>The shader API's <c>CurrentTime()</c> for the frame drawn, in seconds: wall time, not curtime (B916).</summary>
    /// <remarks>
    /// `CShaderAPIDx8::CurrentTime` is `jmp [Plat_FloatTime]` (disassembly, `shaderapidx9.dll` `180018be0`), and
    /// `Water_DX90` scrolls `$scroll1`/`$scroll2` by it in both its paths (`water.cpp:317-326`, `:499-509`), so the scroll
    /// runs at one speed at any `demo_timescale` and through a recorded pause. Held while the viewer is paused (D279, above
    /// Valve). The live device sets it from `ShaderSeconds` each frame; an offscreen target from its own clock.
    /// </remarks>
    public double ShaderSeconds { get; set; }

    /// <summary>Scale, blend factor, mode and tint per material, in the shader's own layout.</summary>
    /// <remarks>
    /// **Eight floats each, built once at upload.** A mode of -1 means the material has no detail,
    /// which is what the shader tests; packing it into the same buffer keeps the draw loop free of
    /// a branch and the shader free of a second constant.
    /// </remarks>
    private readonly List<float[]> _detailParameters = [];

    /// <summary>The per-material constants, rewritten between draws.</summary>
    private ComPtr<ID3D11Buffer> _material;

    /// <summary>Source-alpha blending, for translucent materials.</summary>
    private ComPtr<ID3D11BlendState> _alphaBlend;

    /// <summary>Multiplies the framebuffer by the texture, for Source's Modulate shader.</summary>
    private ComPtr<ID3D11BlendState> _modulateBlend;

    /// <summary>The same, doubled, for $mod2x.</summary>
    private ComPtr<ID3D11BlendState> _modulateTwiceBlend;

    /// <summary>Depth tested but not written, so a blended surface does not occlude.</summary>
    private ComPtr<ID3D11DepthStencilState> _depthReadOnly;

    private IReadOnlyList<WorldBatch> _batches = [];

    /// <summary>The world runs this view can see, or null to draw every one.</summary>
    /// <remarks>
    /// **Null and empty mean different things here, and conflating them is a black screen.** Null is
    /// "nobody culled" — no map visibility, or a camera set through the matrix overload — and falls
    /// back to the batches built at load. Empty is "this eye sees no world", which is a real answer
    /// for a camera pointed into the void.
    ///
    /// Set on a view change, like the camera, because it is a function of the camera.
    ///
    /// **The OPAQUE world pass only.** The translucent and additive runs of a culled view are
    /// <see cref="TranslucentLeaves"/>, per leaf (B426).
    /// </remarks>
    public IReadOnlyList<WorldBatch>? VisibleBatches { get; set; }

    /// <summary>What the world pass will actually draw.</summary>
    private IReadOnlyList<WorldBatch> Drawn => VisibleBatches ?? _batches;

    /// <summary>How many world batches were uploaded, for the cull's report to compare against.</summary>
    public int BatchCount => _batches.Count;

    /// <summary>Where this reports what it drew, and what it silently could not.</summary>
    /// <remarks>
    /// **Two categories rather than one, because this writes to two areas (D83).** Most of what it
    /// says is `render`; the cubemap refusal is an `assets` fact and was written as one. A logger's
    /// category is the old area string, so keeping both preserves the file exactly — and merging
    /// them would quietly reclassify a line that somebody may be grepping for.
    /// </remarks>
    private readonly ILogger _render;

    private readonly ILogger _assets;

    private WorldRenderer(
        ILoggerFactory loggers,
        ComPtr<ID3D11VertexShader> vertexShader,
        ComPtr<ID3D11PixelShader> pixelShader,
        ComPtr<ID3D11InputLayout> layout,
        ComPtr<ID3D11Device> device)
    {
        ArgumentNullException.ThrowIfNull(loggers);

        _render = loggers.CreateLogger("render");
        _assets = loggers.CreateLogger("assets");
        _vertexShader = vertexShader;
        _pixelShader = pixelShader;
        _layout = layout;
        _device = device;
        _samplers = new TextureSamplers();
        _wrapSampler = _samplers.Of(device, 0);
        _clampSampler = _samplers.Of(device, TextureSamplers.ClampS | TextureSamplers.ClampT);
    }

    /// <summary>Whether a map has been uploaded.</summary>
    public bool HasMap => _batches.Count > 0;

    /// <summary>Compiles the shaders and creates the samplers.</summary>
    /// <param name="device">Device to create resources on.</param>
    /// <param name="loggers">Where to report what was drawn, and what silently was not.</param>
    /// <returns>The renderer.</returns>
    public static WorldRenderer Create(ComPtr<ID3D11Device> device, ILoggerFactory loggers)
    {
        using D3DCompiler compiler = D3DCompiler.GetApi();

        ComPtr<ID3D10Blob> vertexBytecode = Compile(compiler, "VsMain", "vs_5_0");
        ComPtr<ID3D10Blob> pixelBytecode = Compile(compiler, "PsMain", "ps_5_0");

        ComPtr<ID3D11VertexShader> vertexShader = default;
        SilkMarshal.ThrowHResult(device.CreateVertexShader(
            vertexBytecode.GetBufferPointer(),
            vertexBytecode.GetBufferSize(),
            ref Unsafe.NullRef<ID3D11ClassLinkage>(),
            ref vertexShader));

        ComPtr<ID3D11PixelShader> pixelShader = default;
        SilkMarshal.ThrowHResult(device.CreatePixelShader(
            pixelBytecode.GetBufferPointer(),
            pixelBytecode.GetBufferSize(),
            ref Unsafe.NullRef<ID3D11ClassLinkage>(),
            ref pixelShader));

        byte* position = (byte*)SilkMarshal.StringToPtr("POSITION");
        byte* texcoord = (byte*)SilkMarshal.StringToPtr("TEXCOORD");

        InputElementDesc[] elements =
        [
            new()
            {
                SemanticName = position,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = 0,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 0,
                Format = Silk.NET.DXGI.Format.FormatR32G32Float,
                AlignedByteOffset = sizeof(float) * 3,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 1,
                Format = Silk.NET.DXGI.Format.FormatR32G32Float,
                AlignedByteOffset = sizeof(float) * 5,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 2,
                Format = Silk.NET.DXGI.Format.FormatR32Float,
                AlignedByteOffset = sizeof(float) * 7,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 3,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 8,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 4,
                Format = Silk.NET.DXGI.Format.FormatR32Float,
                AlignedByteOffset = sizeof(float) * 11,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 5,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 12,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 6,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 15,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 7,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 18,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 8,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 21,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 9,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 24,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 12,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32A32Float,
                AlignedByteOffset = sizeof(float) * 27,
                InputSlotClass = InputClassification.PerVertexData,
            },

            // The baked colour stream, slot 1 (B426).
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 11,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                InputSlot = 1,
                AlignedByteOffset = 0,
                InputSlotClass = InputClassification.PerVertexData,
            },

            // The flex stream, slot 2 (B513): position delta, then normal delta.
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 13,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                InputSlot = FlexSlot,
                AlignedByteOffset = 0,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texcoord,
                SemanticIndex = 14,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                InputSlot = FlexSlot,
                AlignedByteOffset = sizeof(float) * 3,
                InputSlotClass = InputClassification.PerVertexData,
            },
        ];

        ComPtr<ID3D11InputLayout> layout = default;

        fixed (InputElementDesc* first = elements)
        {
            SilkMarshal.ThrowHResult(device.CreateInputLayout(
                first,
                (uint)elements.Length,
                vertexBytecode.GetBufferPointer(),
                vertexBytecode.GetBufferSize(),
                ref layout));
        }

        SilkMarshal.Free((nint)position);
        SilkMarshal.Free((nint)texcoord);
        vertexBytecode.Dispose();
        pixelBytecode.Dispose();

        // **Wrap for the texture, clamp for the lightmap.** A wall repeats its texture, so its
        // coordinates run well outside 0..1 and must wrap. A lightmap coordinate never should, and
        // wrapping one would pull in a completely unrelated face's light from the far side of the
        // atlas.
        //
        // **What is nearer than the near plane is cut away** (B1212), as Direct3D 9 does unless told not to; every state below is made from this one.
        RasterizerDesc rasterizer = new()
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthClipEnable = 1,
        };

        ComPtr<ID3D11RasterizerState> bothSides = default;
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in rasterizer, ref bothSides));

        // **Models cull their back faces, and the winding is read from the engine rather than
        // guessed.** `imaterialsystem.h:180` defines MATERIAL_CULLMODE_CCW as "this culls polygons
        // with counterclockwise winding", and it is the mode the engine restores to after
        // temporarily flipping for a mirrored view (c_baseviewmodel.cpp:375-379,
        // econ_entity.cpp:862-868). Front faces are therefore CLOCKWISE, which is D3D's default
        // FrontCounterClockwise = false with the back faces culled.
        //
        // Drawn both-sided, a capture point's hologram shows the far side of its disc through the
        // near side and the sign is unreadable — which is what remained once the blending was
        // right.
        //
        // TF2VIEW_MODEL_CULL overrides it for experiments only. The default is what the engine
        // does; the override exists to test a hypothesis by eye, never to stand in for reading
        // what the engine does.
        RasterizerDesc modelRasterizer = rasterizer;

        modelRasterizer.CullMode = Environment.GetEnvironmentVariable("TF2VIEW_MODEL_CULL") switch
        {
            "none" => CullMode.None,
            "front" => CullMode.Front,
            _ => CullMode.Back,
        };

        ComPtr<ID3D11RasterizerState> culled = default;
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in modelRasterizer, ref culled));

        // **The Water shader's own back-cull, apart from the models'** (B657 review): TF2VIEW_MODEL_CULL is an experiment
        // on models and must not flip water. Same convention as Valve's default MATERIAL_CULLMODE_CCW; D3D11 hands back
        // the model cull's object while the experiment is off, which the wireframe twin below tolerates.
        RasterizerDesc waterRasterizer = rasterizer;

        waterRasterizer.CullMode = CullMode.Back;

        ComPtr<ID3D11RasterizerState> waterCull = default;
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in waterRasterizer, ref waterCull));

        // **The mirror of the above, for a viewmodel.** Same state with the winding reversed,
        // created once rather than switched per draw: a rasterizer state is immutable in D3D11 and
        // building one mid-frame would be the expensive way to say the same thing.
        RasterizerDesc mirroredRasterizer = modelRasterizer;
        mirroredRasterizer.CullMode = CullMode.Front;

        ComPtr<ID3D11RasterizerState> mirrored = default;
        SilkMarshal.ThrowHResult(
            device.CreateRasterizerState(in mirroredRasterizer, ref mirrored));

        // **The overlay pass's rasteriser, entirely from DecalState.** Back faces culled, no
        // constant bias, Valve's slope-scaled term — each value's reasoning, its citation and the
        // measurement behind it live on that type, which is also what the conformance test compares
        // against Valve's own numbers. Nothing here is a literal, deliberately: a value the test
        // reads and a value the state is built from have to be the same value.
        RasterizerDesc biased = rasterizer;

        biased.CullMode = DecalState.Cull;
        biased.DepthBias = DecalState.ConstantBias;
        biased.SlopeScaledDepthBias = DecalState.SlopeScaledBias;

        ComPtr<ID3D11RasterizerState> decalOffset = default;
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in biased, ref decalOffset));

        // **The decal shaders' own polygon offset**, for the materials whose shader requests
        // SHADER_POLYOFFSET_DECAL (DecalModulate) — Valve's terms as shaderapidx9 applies them.
        RasterizerDesc polyOffset = biased;

        polyOffset.DepthBias = DecalState.PolyOffsetDepthBias;
        polyOffset.SlopeScaledDepthBias = DecalState.PolyOffsetSlopeScaledBias;

        ComPtr<ID3D11RasterizerState> decalPolyOffset = default;
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in polyOffset, ref decalPolyOffset));

        // **A wireframe twin of every state, for the fill.** The fill is the DRAWN MATERIAL's `MATERIAL_VAR_WIREFRAME`
        // (`wireframe_dx9.cpp:37`), so `Raster` takes a pass's twin only for a `Wireframe` material (B808): the debug
        // materials `mat_wireframe` binds (B788, B803) and a map's own. Each pass keeps its own
        // culling and its own depth bias and differs only in fill. Building
        // one shared wireframe state instead would quietly answer a different question — "what is
        // in the vertex buffer" rather than "what is being drawn" — and the difference between
        // those two is exactly what a missing-geometry hunt turns on.
        //
        // Created up front because a D3D11 rasteriser state is immutable; making one mid-frame is
        // the expensive way to say the same thing.
        Dictionary<nint, ComPtr<ID3D11RasterizerState>> wireframe = [];

        void AddWire(ComPtr<ID3D11RasterizerState> solid, RasterizerDesc description)
        {
            description.FillMode = FillMode.Wireframe;

            ComPtr<ID3D11RasterizerState> wire = default;
            SilkMarshal.ThrowHResult(device.CreateRasterizerState(in description, ref wire));

            // **D3D11 returns the SAME object for an identical description**, so a twin can be a state already keyed
            // here (the model cull's offset twin is the overlays' poly-offset state). Overwriting leaked the first wire
            // (Dispose_After…_LeavesNoDeviceReference, B635 review 4); the duplicate reference is released instead.
            // That default-cull collision exists only while the model cull's offset twin equals decalPolyOffset's
            // description (DecalState.Cull is Back and the same bias); ModelCullOverrideReleaseTests pins the
            // collisions TF2VIEW_MODEL_CULL=none and =front make, which do not depend on DecalState.
            if (!wireframe.TryAdd((nint)solid.Handle, wire))
            {
                wire.Dispose();
            }
        }

        AddWire(bothSides, rasterizer);
        AddWire(culled, modelRasterizer);
        AddWire(waterCull, waterRasterizer);
        AddWire(mirrored, mirroredRasterizer);
        AddWire(decalOffset, biased);
        AddWire(decalPolyOffset, polyOffset);

        // **The decal polygon offset as a TWIN of each draw state, culling untouched** (B635 review 4). Valve keeps the
        // two apart: DecalModulate's shadow state asks for `EnablePolyOffset( SHADER_POLYOFFSET_DECAL )`
        // (DecalModulate_dx9.cpp:67) and says nothing of culling, which is the material's (`MATERIAL_VAR_NOCULL`,
        // imaterial.h:369). So the offset is added to whatever state the draw would use, both-sided, back-culled (with
        // TF2VIEW_MODEL_CULL's experiment) or mirrored, rather than swapping in the overlays' back-culled state.
        Dictionary<nint, ComPtr<ID3D11RasterizerState>> polyOffsetFor = [];

        void AddPolyOffset(ComPtr<ID3D11RasterizerState> solid, RasterizerDesc description)
        {
            description.DepthBias = DecalState.PolyOffsetDepthBias;
            description.SlopeScaledDepthBias = DecalState.PolyOffsetSlopeScaledBias;

            ComPtr<ID3D11RasterizerState> twin = default;
            SilkMarshal.ThrowHResult(device.CreateRasterizerState(in description, ref twin));

            // Two draw states can be ONE D3D11 object (TF2VIEW_MODEL_CULL=none makes the model cull both-sided's
            // description, =front makes it the mirror's), and then so are their twins: the duplicate reference is released
            // rather than overwritten, as AddWire does (B635 review 5).
            if (!polyOffsetFor.TryAdd((nint)solid.Handle, twin))
            {
                twin.Dispose();
                return;
            }

            AddWire(twin, description);
        }

        AddPolyOffset(bothSides, rasterizer);
        AddPolyOffset(culled, modelRasterizer);
        AddPolyOffset(waterCull, waterRasterizer);
        AddPolyOffset(mirrored, mirroredRasterizer);

        return new WorldRenderer(
            loggers,
            vertexShader,
            pixelShader,
            layout,
            device)
        {
            _bothSides = bothSides,
            _modelCull = culled,
            _waterCull = waterCull,
            _viewmodelCull = mirrored,
            _decalOffset = decalOffset,
            _decalPolyOffset = decalPolyOffset,
            _polyOffsetFor = polyOffsetFor,
            _wireframeFor = wireframe,
            _whiteColour = ColourStream(device, [1f, 1f, 1f]),
            _noFlex = ColourStream(device, new float[FlexFloats]),
        };
    }

    /// <summary>The vertex buffer slot the flex stream binds to (B513).</summary>
    private const uint FlexSlot = 2;

    /// <summary>Floats per vertex in the flex stream: a position delta and a normal delta.</summary>
    private const int FlexFloats = 6;

    /// <summary>Six zeros, bound at stride zero on slot 2 for every draw without a face (B513).</summary>
    private ComPtr<ID3D11Buffer> _noFlex;

    /// <summary>Per model, its flex stream on the device, zero wherever no flex of the model reaches (B597).</summary>
    private readonly Dictionary<string, (ComPtr<ID3D11Buffer> Buffer, int Floats)> _faceStreams = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The face last written into the stream it was drawn with.</summary>
    private float[]? _flexUploaded;

    /// <summary>Binds a draw's face to slot 2, or the zero element at stride zero.</summary>
    /// <remarks>
    /// **One stream per model, and only the flexed range sent** (B597; measurements/2026-10-26-b597-flex-extent.md). The
    /// slots a flex of the model can move run from its first flexed slot to its last, 25-55% of a class model's buffer;
    /// everything outside is zero for every face of that model, so the buffer is made zero and only the range is
    /// written, per draw, with <c>UpdateSubresource</c>. That is the engine's shape: `R_StudioFlexMeshGroup` writes a
    /// flex stream for the flexed mesh groups, not the model (studiorender `0x1800124f0`). The context orders the
    /// update after the draws already submitted, so two faces of one model in one frame each draw their own.
    /// A face with no range (a hand-built one) sends the whole array.
    /// </remarks>
    /// <param name="context">The context drawing.</param>
    /// <param name="modelPath">Whose stream.</param>
    /// <param name="flex">The face, or null.</param>
    /// <param name="range">The slots of <paramref name="flex"/> that can be non-zero, or null for all of it.</param>
    /// <returns>The bytes uploaded: zero for the null stream or a face already on the device.</returns>
    private long BindFlex(ComPtr<ID3D11DeviceContext> context, string modelPath, float[]? flex, FlexSlots? range)
    {
        uint offset = 0;

        if (flex is null || flex.Length == 0)
        {
            uint none = 0;
            context.IASetVertexBuffers(FlexSlot, 1, ref _noFlex, in none, in offset);

            // Every model draw starts here (BindPipeline), so the skip below holds within one draw only. A face array is
            // reused across frames and rewritten in place (finding 80), so the same array can hold a new face next draw.
            _flexUploaded = null;
            return 0;
        }

        uint stride = sizeof(float) * FlexFloats;

        if (!_faceStreams.TryGetValue(modelPath, out (ComPtr<ID3D11Buffer> Buffer, int Floats) stream) ||
            stream.Floats != flex.Length)
        {
            stream.Buffer.Dispose();
            stream = (CreateZeroStream(flex.Length), flex.Length);
            _faceStreams[modelPath] = stream;
            _flexUploaded = null;
        }

        // A refract copy rebinds the face mid-model; the same face goes back on without a second upload.
        if (ReferenceEquals(flex, _flexUploaded))
        {
            context.IASetVertexBuffers(FlexSlot, 1, ref stream.Buffer, in stride, in offset);
            return 0;
        }

        _flexUploaded = flex;

        int first = range?.First ?? 0;
        int count = range?.Count ?? flex.Length / FlexFloats;
        Box box = new((uint)(first * stride), 0, 0, (uint)((first + count) * stride), 1, 1);

        SubmitCounters.Upload();

        fixed (float* from = flex)
        {
            context.UpdateSubresource(stream.Buffer, 0, in box, from + (first * FlexFloats), 0, 0);
        }

        context.IASetVertexBuffers(FlexSlot, 1, ref stream.Buffer, in stride, in offset);

        return (long)count * stride;
    }

    /// <summary>A default-usage vertex buffer of this many floats, all zero.</summary>
    private ComPtr<ID3D11Buffer> CreateZeroStream(int floats)
    {
        BufferDesc description = new()
        {
            ByteWidth = (uint)(floats * sizeof(float)),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.VertexBuffer,
        };

        float[] zeros = new float[floats];
        ComPtr<ID3D11Buffer> buffer = default;

        fixed (float* first = zeros)
        {
            SubresourceData initial = new() { PSysMem = first };
            SilkMarshal.ThrowHResult(_device.CreateBuffer(in description, in initial, ref buffer));
        }

        return buffer;
    }

    /// <summary>The device, kept to create a baked prop's colour stream the first time it is drawn.</summary>
    private ComPtr<ID3D11Device> _device;

    /// <summary>One white colour, bound at stride zero on slot 1 for every draw without a colour mesh (B426).</summary>
    private ComPtr<ID3D11Buffer> _whiteColour;

    /// <summary>Each baked static prop's colour stream, by the colour array it was built from (B426).</summary>
    private readonly Dictionary<float[], ComPtr<ID3D11Buffer>> _colourStreams = new(ReferenceEqualityComparer.Instance);

    /// <summary>An immutable vertex buffer of red, green, blue triples.</summary>
    private static ComPtr<ID3D11Buffer> ColourStream(ComPtr<ID3D11Device> device, float[] colours)
    {
        BufferDesc description = new()
        {
            ByteWidth = (uint)(colours.Length * sizeof(float)),
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.VertexBuffer,
        };

        ComPtr<ID3D11Buffer> buffer = default;

        fixed (float* first = colours)
        {
            SubresourceData initial = new() { PSysMem = first };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, in initial, ref buffer));
        }

        return buffer;
    }

    /// <summary>Binds a colour stream to slot 1: a baked prop's own, or the white element at stride zero.</summary>
    private void BindColours(ComPtr<ID3D11DeviceContext> context, float[]? colours)
    {
        uint offset = 0;

        if (colours is null)
        {
            uint none = 0;
            context.IASetVertexBuffers(1, 1, ref _whiteColour, in none, in offset);
            return;
        }

        if (!_colourStreams.TryGetValue(colours, out ComPtr<ID3D11Buffer> stream))
        {
            stream = ColourStream(_device, colours);
            _colourStreams[colours] = stream;
        }

        uint stride = sizeof(float) * 3;
        context.IASetVertexBuffers(1, 1, ref stream, in stride, in offset);
    }

    /// <summary>Valve's <c>mat_wireframe</c>: which debug wireframe materials the passes bind, 0 for none (B788, B803).</summary>
    /// <remarks>
    /// **The instrument that separates "not drawn" from "drawn invisibly".** Those two produce the
    /// identical picture — an absent surface — and every other diagnostic in this renderer answers
    /// one of them at a time. A wireframe answers it directly: an edge on screen means the triangle
    /// reached the rasteriser, whatever the material then did with it.
    ///
    /// `FCVAR_CHEAT` in the engine, gated behind `sv_cheats` by `WireFrameMode()`
    /// (<c>game/client/view.h:68</c>). The gate is the console's, not this property's: a config's, a bind's or a
    /// launch option's <c>mat_wireframe</c> is refused without <c>sv_cheats</c> (D253, B791), the menu's is not.
    ///
    /// **The value, not a switch** (B803): `engine.dll` `FUN_1800dc720` binds `debugworldwireframezbuffer` for 2 and draws face
    /// outlines for 3 (`FUN_1800e6780`), `debugworldwireframe` for any other non-zero value. Zero is off.
    /// </remarks>
    public int Wireframe { get; set; }

    /// <summary>Whether world surfaces and their overlays draw — Valve's <c>r_drawworld</c>.</summary>
    /// <remarks>
    /// Overlays are governed by this rather than by <c>r_drawentities</c>, because the engine
    /// draws them inside `DrawWorld` alongside the surfaces they mark, before any renderable.
    /// </remarks>
    public bool DrawWorld { get; set; } = true;

    /// <summary>The wireframe twin of each solid rasteriser state, by handle.</summary>
    private Dictionary<nint, ComPtr<ID3D11RasterizerState>> _wireframeFor = [];

    /// <summary>Picks the wireframe twin of a state for a material that draws in line fill (B808).</summary>
    /// <param name="solid">The pass's state.</param>
    /// <param name="material">The material drawn with it, or -1 for a pass-level bind before any material.</param>
    /// <returns>The twin for a <see cref="_lineFill"/> material, else <paramref name="solid"/>.</returns>
    /// <remarks>
    /// **The fill is the drawn material's own flag, not <c>mat_wireframe</c>'s** (B808): the `Wireframe` shader sets
    /// `MATERIAL_VAR_WIREFRAME` (`wireframe_dx9.cpp:37`), `MaterialSystem_Config_t` has no wireframe field
    /// (`materialsystem_config.h`), and the engine draws `mat_wireframe` by binding its debug materials, a dozen sites (B803,
    /// findings 113) — so a forced material, or a brush's own, draws solid under it. Until B803 every pass drew its twin.
    /// </remarks>
    private ComPtr<ID3D11RasterizerState> Raster(ComPtr<ID3D11RasterizerState> solid, int material = -1) =>
        DrawsLines(material) && _wireframeFor.TryGetValue((nint)solid.Handle, out ComPtr<ID3D11RasterizerState> wire)
            ? wire
            : solid;

    /// <summary>Whether a material draws in line fill (B808): one of <see cref="_lineFill"/>, while it can be drawn at all.</summary>
    /// <param name="material">The material, or -1.</param>
    /// <returns>True for a <c>Wireframe</c> material that can reach a draw now.</returns>
    /// <remarks>
    /// **The off path reads two fields, not the set** (review 1, corrected in review 3: before B803 it was one): the debug
    /// materials draw only under <c>mat_wireframe</c>, so with it 0 the set is read only when a map's own material is
    /// <c>Wireframe</c> (<see cref="_mapLineFill"/>), which no shipped map is known to have.
    /// </remarks>
    private bool DrawsLines(int material) => (Wireframe != 0 || _mapLineFill) && _lineFill.Contains(material);

    /// <summary>The materials whose shader draws in line fill: <c>Wireframe</c> and its fallbacks (B808).</summary>
    /// <remarks>
    /// A VMT's own <c>$wireframe 1</c> sets the same flag (`stdshader_dx9.dll` `0x180063340`, bit 28) and is not read here:
    /// of the 31,020 VMTs the install's archives hold, none declares it, where the same search finds 3,113 declaring
    /// <c>$ignorez</c> (the <c>vmt-param</c> probe, 2026-11-23). A map's pakfile was not searched.
    /// </remarks>
    private readonly HashSet<int> _lineFill = [];

    /// <summary>Whether a material of the map's own, not a debug one, is in <see cref="_lineFill"/>.</summary>
    private bool _mapLineFill;

    /// <summary>The debug wireframe materials (B788, B803), each with its <c>$ignorez</c>.</summary>
    /// <remarks>
    /// `$ignorez` draws with no depth test (`MATERIAL_VAR_IGNOREZ`); the others test <c>LessEqual</c> without writing, so an
    /// edge drawn over the surface it outlines passes at that surface's own depth. *Interpolated*: the default depth function
    /// is set in the closed shaderapi's shadow state; a strict test would hide `mat_wireframe 2`'s every edge.
    /// </remarks>
    private readonly Dictionary<int, bool> _wireframeIgnoresZ = [];

    /// <summary>Uploads a map's geometry, textures and lighting.</summary>
    /// <param name="device">Device to create resources on.</param>
    /// <param name="context">Context, for filling the vertex buffer.</param>
    /// <param name="vertices">Every triangle corner, sorted into material runs.</param>
    /// <param name="batches">The runs.</param>
    /// <param name="assets">The map's textures and lightmap atlas.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// Uploaded once per map rather than per frame. The geometry does not move, the lighting is
    /// baked and the textures do not change, so a frame is a handful of draw calls over resources
    /// that are already resident.
    /// </remarks>
    public void UploadMap(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        MapAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        UploadTextures(device, context, assets);
        UploadGeometry(device, vertices, batches);
    }

    /// <summary>Uploads a map's textures, replacing anything already there.</summary>
    /// <param name="device">Device to create the textures on.</param>
    /// <param name="context">Context to generate their mip chains on.</param>
    /// <param name="assets">The map's textures and lightmap atlas.</param>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> is null.</exception>
    /// <remarks>
    /// **Separated from the geometry because only the geometry depends on the camera.** The
    /// projection is baked into the vertices, so a resize rebuilds them - and it used to rebuild
    /// these as well: 208 textures decoded, uploaded and mipped, every time the viewport changed
    /// size. Entering full screen fires several resizes in a row, which is how a map that loads in
    /// two seconds turned into a viewer redrawing itself once a second.
    /// </remarks>
    public void UploadTextures(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        // Under the late load's gate, so a model the walk ahead's client loads for a corpse on its own thread appends to no list mid-read
        // (review 4, Fable F3, Gemini).
        assets.UnderLateGate(() => Sharing(() => UploadTextures(device, context, assets, from: 0)));
    }

    /// <summary>How many materials the device holds a base texture slot for.</summary>
    internal int UploadedMaterials => _textures.Count;

    /// <summary>The first material's base texture view, so a test can tell a tail upload from a full one.</summary>
    internal unsafe nint FirstMaterialView => _textures.Count > 0 ? (nint)_textures[0].Handle : 0;

    /// <summary>
    /// Every texture put up again as `mat_picmip` now has it, each read from its file, as TF2's re-download does at once and without
    /// reading the map again (`materialsystem.dll` `0x1800192d0`, B1262).
    /// </summary>
    /// <param name="device">Device to create the textures on.</param>
    /// <param name="context">Context to generate their mips on.</param>
    /// <param name="assets">The map's assets.</param>
    public void ReuploadTextures(ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        assets.Reupload(() => UploadTextures(device, context, assets));

        // Uploaded at its first draw, which asks whether it is there.
        _shadowBlobView.Dispose();
        _shadowBlobView = default;
    }

    /// <summary>How many references a material's base texture view has: one a slot, so a test can tell a leak.</summary>
    /// <param name="material">The material.</param>
    /// <returns>The count.</returns>
    internal uint ReferencesTo(int material)
    {
        _textures[material].AddRef();

        return _textures[material].Release();
    }

    /// <summary>The largest level a material's base texture is read from, and how many follow it, itself counted: for a test.</summary>
    internal (int Width, int Height, int Levels) SizeOnDevice(int material) => SizeOf(_textures[material]);

    /// <summary>The same of any view of a flat texture.</summary>
    internal static (int Width, int Height, int Levels) SizeOf(ComPtr<ID3D11ShaderResourceView> seen)
    {
        ShaderResourceViewDesc view = default;
        seen.GetDesc(ref view);
        ComPtr<ID3D11Resource> resource = default;
        seen.GetResource(ref resource);
        ComPtr<ID3D11Texture2D> texture = resource.QueryInterface<ID3D11Texture2D>();
        Texture2DDesc made = default;
        texture.GetDesc(ref made);
        texture.Dispose();
        resource.Dispose();

        int first = (int)view.Texture2D.MostDetailedMip;

        // A view of all of them says so with the largest number.
        return ((int)made.Width >> first, (int)made.Height >> first, (int)made.MipLevels - first);
    }

    /// <summary>Every material's base texture view, so a test can tell which share one.</summary>
    internal unsafe IReadOnlyList<nint> MaterialViews
    {
        get
        {
            nint[] views = new nint[_textures.Count];

            for (int index = 0; index < views.Length; index++)
            {
                views[index] = (nint)_textures[index].Handle;
            }

            return views;
        }
    }

    /// <summary>
    /// Uploads the materials a model loaded after the level appended to the table (D283 group D, the loader port), keeping
    /// everything already on the device.
    /// </summary>
    /// <param name="device">Device to create textures on.</param>
    /// <param name="context">Context to upload through.</param>
    /// <param name="assets">The map's assets, whose table has grown since the last upload.</param>
    /// <remarks>
    /// The engine's materials are separate objects, so a late model's load adds its own and touches no other
    /// (`GetModelForName`, finding 118). Here the per-material lists are index-aligned, so the tail is the same loops
    /// run over the new indices only.
    /// </remarks>
    public void UploadAppendedTextures(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapAssets assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        // **Under the late load's gate** (D283 group D review 3, Sonnet, Gemini, Fable): the walk ahead's client loads corpses' models on
        // its own thread (B1037) and appends to these lists, so a read outside it could see them torn, and a release after it
        // would bare a tail appended between the upload and the release, never to be uploaded.
        // Only over a level already up: with none, a tail from 0 would be the whole upload, which is the level's to make.
        // Asked outside the gate, so a model upload's frame with no tail never waits on a late model's whole read (review 4,
        // Fable F4); the level's upload (`WorldPresenter.Project`) calls this already holding the gate. A load only appends,
        // so a tail seen here is still there inside the gate. That one read outside it is a count, which a concurrent append
        // can only make stale-low, never torn: a tail missed here goes up with the next upload.
        if (_textures.Count == 0 || assets.Textures.Count <= _textures.Count)
        {
            return;
        }

        assets.UnderLateGate(() =>
        {
            Sharing(() => UploadTextures(device, context, assets, from: _textures.Count));

            // **The tail's pixels go as the level's did** (B407): a level already released holds the late model's images only
            // until they are up. One not yet released is released by the level's own upload (`WorldPresenter.Project`), which
            // calls this first under the same hold of the gate. **A late model that is never packed is never uploaded**, so
            // its tail keeps its pixels: one model's textures at most (review 6, Sonnet, Fable; ponytail: release on
            // unload if that ever measures).
            if (assets.Released)
            {
                assets.ReleaseUploaded();
            }
        });
    }

    private void UploadTextures(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, MapAssets assets, int from)
    {
        ArgumentNullException.ThrowIfNull(assets);

        bool full = from == 0;

        if (full)
        {
            ReleaseTextures();
            TextureUploads++;
        }

        ShareAhead(device, assets, from);

        if (_addBlend.Handle is null)
        {
            // SRC_ONE, DEST_ONE: exactly what the engine's BT_ADD does.
            BlendDesc description = BlendStates.Additive;

            ComPtr<ID3D11BlendState> state = default;

            SilkMarshal.ThrowHResult(device.CreateBlendState(in description, ref state));

            _addBlend = state;

            BlendDesc opaque = BlendStates.OpaqueColour;
            SilkMarshal.ThrowHResult(device.CreateBlendState(in opaque, ref _opaqueColour));

            BlendDesc addColour = BlendStates.AdditiveColour;
            SilkMarshal.ThrowHResult(device.CreateBlendState(in addColour, ref _addColour));

            BlendDesc blendAdd = BlendStates.BlendAdd;
            SilkMarshal.ThrowHResult(device.CreateBlendState(in blendAdd, ref _blendAddBlend));
        }

        if (_alphaBlend.Handle is null)
        {
            // Source-alpha over one-minus-source-alpha, which is what BT_BLEND means — and the
            // equation is PUBLISHED rather than interpolated, which this comment used to deny.
            // SetDefaultBlendingShadowState is indeed closed, but BlendType_t is declared in
            // public/shaderlib/BaseShader.h with `src * srcAlpha + dst * (1-srcAlpha)` written
            // beside BT_BLEND. See BlendStates and docs/findings/17-translucency.md.
            BlendDesc description = BlendStates.Translucent;

            ComPtr<ID3D11BlendState> blend = default;

            SilkMarshal.ThrowHResult(device.CreateBlendState(in description, ref blend));

            _alphaBlend = blend;
        }

        if (_modulateBlend.Handle is null)
        {
            // **DEST_COLOR times zero-source: the framebuffer multiplied by the texture.** That is
            // what Source's Modulate shader does, and it is the one blend mode this project had no
            // state for — so every Modulate material was drawn opaque and covered what it was meant
            // to shade. White leaves the destination alone and black blacks it out.
            BlendDesc description = BlendStates.Modulate;

            ComPtr<ID3D11BlendState> blend = default;

            SilkMarshal.ThrowHResult(device.CreateBlendState(in description, ref blend));

            _modulateBlend = blend;
        }

        if (_modulateTwiceBlend.Handle is null)
        {
            // **$mod2x, which doubles the product** — which is the whole reason a mapper reaches for it.
            BlendDesc description = BlendStates.ModulateTwice;

            ComPtr<ID3D11BlendState> blend = default;

            SilkMarshal.ThrowHResult(device.CreateBlendState(in description, ref blend));

            _modulateTwiceBlend = blend;
        }

        if (_depthReadOnly.Handle is null)
        {
            // **Test against depth, do not write it.** A translucent surface must not stop what is
            // behind it from drawing, which is the same reason the engine turns off alpha writes
            // for one. Writing depth here is what makes a pane of glass erase the room beyond it.
            DepthStencilDesc depth = default;

            depth.DepthEnable = 1;
            depth.DepthWriteMask = DepthWriteMask.Zero;
            depth.DepthFunc = DefaultDepth.Func;

            ComPtr<ID3D11DepthStencilState> state2 = default;

            SilkMarshal.ThrowHResult(device.CreateDepthStencilState(in depth, ref state2));

            _depthReadOnly = state2;
        }

        if (_depthWrite.Handle is null)
        {
            // Tested and written, nearer or equal wins — what an opaque pass needs, so the props pass can
            // establish it rather than inherit whatever the overlay pass left behind.
            DepthStencilDesc writing = default;

            writing.DepthEnable = 1;
            writing.DepthWriteMask = DepthWriteMask.All;
            writing.DepthFunc = DefaultDepth.Func;

            ComPtr<ID3D11DepthStencilState> writingState = default;

            SilkMarshal.ThrowHResult(
                device.CreateDepthStencilState(in writing, ref writingState));

            _depthWrite = writingState;
        }

        if (_decalDepth.Handle is null)
        {
            // Tested but never written, compared with DecalState.DepthFunc — see its remarks.
            DepthStencilDesc overlayDepth = default;

            overlayDepth.DepthEnable = 1;

            overlayDepth.DepthWriteMask =
                DecalState.WritesDepth ? DepthWriteMask.All : DepthWriteMask.Zero;

            overlayDepth.DepthFunc = DecalState.DepthFunc;

            ComPtr<ID3D11DepthStencilState> overlayState = default;

            SilkMarshal.ThrowHResult(
                device.CreateDepthStencilState(in overlayDepth, ref overlayState));

            _decalDepth = overlayState;
        }

        if (_depthIgnored.Handle is null)
        {
            DepthStencilDesc ignored = default;

            ignored.DepthEnable = 0;
            ignored.DepthWriteMask = DepthWriteMask.Zero;
            ignored.DepthFunc = ComparisonFunc.Always;

            ComPtr<ID3D11DepthStencilState> ignoredState = default;

            SilkMarshal.ThrowHResult(device.CreateDepthStencilState(in ignored, ref ignoredState));

            _depthIgnored = ignoredState;
        }

        // **The engine's own convention: what is missing looks wrong on purpose.** Source draws an
        // unresolved material as a magenta and black chequer, and it is the right call - a surface
        // that quietly falls back to white or to nothing is a surface nobody investigates. Several
        // defects in this project hid for hours behind exactly that: a hole and a dark patch look
        // like art, while a magenta chequer looks like a bug and gets reported.
        // **The texture manager's own `error` texture** (B713, `ErrorTexture`): squares of four texels, the black ones at alpha
        // 128 — this drew squares of eight, opaque, until 2026-11-10.
        if (full)
        {
            _white = CreateTexture(device, context, ErrorTexture.Size, ErrorTexture.Size, ErrorTexture.Image(), VtfTexture.NoMip);
        }

        // **An actually white texture, because `_white` is not one** (B62). The field above is
        // Valve's magenta-and-black chequer and has been since it was written; the name is the trap
        // `docs/memory/a-neutral-default-must-be-neutral.md` is about, and the comment beside
        // `mat_showlowresimage` already warns against binding it as a neutral.
        //
        // Needed once a material could legitimately have no base texture: a `Water` shader declares
        // none by design, and Valve's fallback for water it cannot shade is `Draw()` — plain lit
        // geometry, which is white times the lightmap. Binding `_white` there produced the chequer
        // the owner reported, and removing the material from `_chequered` did not help because the
        // fallback bind is what draws it.
        // **Every animated detail texture, once each** (B342). Keyed by path because thousands of
        // materials share one file, so this loop runs a handful of times where a per-material
        // upload would run thousands.
        // Read raw or through the curve by the first material that animates it (SamplerSrgb.DetailReadsAsSrgb).
        // ponytail: one read per file; a file animated by both a mod2x and an additive material would need two uploads.
        Dictionary<string, bool> detailSrgb = new(StringComparer.OrdinalIgnoreCase);

        for (int index = 0; index < assets.DetailAnimations.Count; index++)
        {
            if (assets.DetailAnimations[index] is { } animated &&
                index < assets.Details.Count && assets.Details[index] is { } uses &&
                index < assets.Shaders.Count)
            {
                detailSrgb.TryAdd(animated, SamplerSrgb.DetailReadsAsSrgb(assets.Shaders[index], uses.Mode));
            }
        }

        // A bump map's frames are raw, as its still is (B991).
        foreach (MapBump? bump in assets.Bumps)
        {
            if (bump?.Animation is { } played)
            {
                detailSrgb.TryAdd(played, SamplerSrgb.ReadsAsSrgb(MaterialSampler.Bump));
            }
        }

        foreach ((string path, IReadOnlyList<MapTexture> frames) in assets.AnimatedDetails)
        {
            // A late model's materials may name a file the level did not; one the device holds already stays.
            if (!full && _detailAnimations.ContainsKey(path))
            {
                continue;
            }

            bool srgb = detailSrgb.GetValueOrDefault(path, true);

            _detailAnimations[path] = [.. frames.Select(frame => Upload(device, context, frame, srgb))];
        }

        if (full)
        {
            _flatWhite = CreateTexture(
                device, context, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, 255 }), VtfTexture.NoMip);
            _flatBlack = CreateTexture(
                device, context, 1, 1, TextureImage.Rgba(new byte[] { 0, 0, 0, 255 }), VtfTexture.NoMip);
            // Raw, one level: the engine's is BGRA8888 with NOMIP (`0x40100`, `materialsystem.dll` 0x1800550e0), and a bump
            // sampler reads no sRGB.
            _errorTexture = CreatePixelTexture(
                device, context, ErrorTexture.Size, ErrorTexture.Size, ErrorTexture.Rgba(), srgb: false, VtfTexture.NoMip);

            if (assets.DevGrid is { } grid)
            {
                _devGrid = CreateTexture(device, context, grid.Width, grid.Height, grid.Image, grid.Flags);
            }

            if (assets.LuxelGrid is { } luxels)
            {
                _luxelGrid = CreateTexture(device, context, luxels.Width, luxels.Height, luxels.Image, luxels.Flags);
            }
        }

        // **Which materials will draw as the chequer, said once, by index.** A batch whose texture
        // handle is null silently binds the missing-material chequer at draw time — which is the
        // right thing to draw and the wrong thing to say nothing about. The asset census reports
        // "MISSING 0 with no base texture resolved", and that is a different question from "did the
        // upload produce a handle": every player in a capture came out magenta while that line read
        // zero. Cross-reference these indices against the `pairing` lines, which carry the names.
        List<int> chequered = [];

        // **The map's own cubemaps, uploaded before the materials that will ask for them.** These
        // are indexed by PLACEMENT rather than by material: a model's `$envmap "env_cubemap"` is
        // resolved per draw from where the model stands, so no material can own one.
        foreach (MapPlacedCubemap placed in full ? assets.PlacedCubemaps : [])
        {
            ComPtr<ID3D11ShaderResourceView> uploadedCube = UploadCube(_assets, device, placed.Faces);

            if (uploadedCube.Handle is null)
            {
                // Dropped from BOTH lists together, so the positions stay parallel to the textures.
                // A placement kept with no texture would be chosen as nearest and then bind
                // nothing, which draws the previous model's reflection on this one.
                continue;
            }

            NoteSampling(uploadedCube, placed.Faces[0].Flags);
            _placedCubemaps.Add(uploadedCube);
            _placedByteCubes.Add(IsByteCube(placed.Faces));
            _placements.Add(placed.Placement);
        }

        for (int index = from; index < assets.Textures.Count; index++)
        {
            MapTexture? texture = assets.Textures[index];

            // **A modulating material's texture is read as stored, without the sRGB curve** (B641 review): Valve's
            // `EnableSRGBRead( SHADER_SAMPLER0, false )` (DecalModulate_dx9.cpp:74), so the sampler filters gamma texels,
            // and the shader hands them to the gamma blend untouched.
            ComPtr<ID3D11ShaderResourceView> uploaded = Upload(device, context, texture, srgb: !Modulates(texture));

            // `$basetexture _rt_Camera` samples the monitor target, not the stand-in image (B511).
            if (texture is { IsCameraTarget: true })
            {
                uploaded.Dispose();
                uploaded = CameraTargetReference();
            }

            // **A `Water` material declares no `$basetexture` and is not missing** (B62). Water
            // refracts against `_rt_WaterRefraction` and takes its surface from a normal map;
            // `IsErrorMaterial` is false and the engine has never failed to draw one. Chequering it
            // was this project answering "nothing drawable here" for a material TF2 draws every
            // time — the owner found it on `cp_fulgur` and said the real game shows no chequer
            // anywhere on that map.
            //
            // **Valve's answer for a water material it cannot shade is `Draw()`** — its own comment
            // is *"draw something so that we won't go into wireframe-land"* (`water.cpp:578`). A
            // plain white bind is that: untextured geometry taking the lightmap, rather than a
            // marker saying the content is broken. `WaterShader.Pass` transcribes which pass the
            // engine would take, and none of its answers is "nothing".
            //
            // Shading it properly is still to come. What this removes is the false REPORT.
            bool water = index < assets.Shaders.Count &&
                assets.Shaders[index].Equals("Water", StringComparison.OrdinalIgnoreCase);

            if (uploaded.Handle is null)
            {
                if (water)
                {
                    _untextured.Add(index);
                }
                else
                {
                    chequered.Add(index);
                    _chequered.Add(index);
                }
            }
            else if (texture is { IsErrorTexture: true })
            {
                // A texture that did not load, drawn as the engine's error texture (B713): still chequered for the
                // category view and the count, though it has an upload of its own.
                chequered.Add(index);
                _chequered.Add(index);
            }

            _textures.Add(uploaded);


            // **The material's thumbnail, for `mat_showlowresimage`.** Uploaded beside the texture
            // rather than lazily when the mode is first switched on: the mode is a debug view and
            // building a few hundred 16x16 textures at that moment would stall the frame it was
            // asked for, which is the frame somebody is looking at.
            //
            // A default handle when the VTF carried none — every shipped texture measured has one,
            // but the format allows its absence, and the shader keeps the material's own texture
            // rather than blanking the surface.
            _thumbnails.Add(
                texture is { Thumbnail: { } thumbnail } whole
                    ? Shared(whole.Image.Levels, UploadedAs.Thumbnail, () => CreateTexture(
                        device, context, thumbnail.Width, thumbnail.Height, thumbnail.Image, VtfTexture.AllMips))
                    : default);

            if (texture is { IsNoCull: true })
            {
                _noCull.Add(index);
            }

            // A model's Refract material (B506): its normal map raw, its tint through the sRGB curve.
            if (texture is { Refract: { } refract })
            {
                _refracts[index] = (
                    refract,
                    Upload(device, context, refract.NormalMap, srgb: false),
                    refract.RefractTintTexture is { } tint ? Upload(device, context, tint) : default);
            }

            if (texture is { Cloak: { } cloak })
            {
                _cloaks[index] = cloak;
            }

            // A face material (B725): its cornea raw, its occlusion map and Eyes' iris through the sRGB curve.
            if (texture is { Eye: { } eye })
            {
                UploadEye(device, context, index, eye);
            }

            if (index < assets.NeedsFrameBuffer.Count && assets.NeedsFrameBuffer[index])
            {
                _frameBufferMaterials.Add(index);
            }

            // **Modulate first** (B635): its blend comes from `$mod2x` alone (modulate_dx9.cpp:141-148; DecalModulate's is
            // fixed, DecalModulate_dx9.cpp:78), so a Modulate material declaring `$additive 1` still multiplies.
            if (Modulates(texture))
            {
                // **Its own kind, not translucency.** A Modulate material declares neither
                // $translucent nor $additive, so it fell through every test here and was drawn
                // opaque — a shader whose entire job is to darken what is behind it, painting over
                // it instead. It belongs in the blended pass with a blend state of its own.
                _modulate[index] = texture!.Value.IsModulateTwice;

                // DecalModulate asks for the decal polygon offset in its shadow state; plain Modulate does not.
                if (index < assets.Shaders.Count && VmtMaterial.IsDecalModulateShader(assets.Shaders[index]))
                {
                    _decalPolyOffsetMaterials.Add(index);
                }
            }
            else if (texture is { IsAdditive: true })
            {
                _additive.Add(index);

                if (texture is { IsTranslucent: true })
                {
                    _blendAdded.Add(index);
                }
            }
            else if (texture is { IsTranslucent: true })
            {
                _translucent.Add(index);

                // Neither a second picture nor a proxy could give it any alpha.
                if (texture.Value.IsClear && !(index < assets.BlendTextures.Count && assets.BlendTextures[index] is not null) &&
                    !(index < assets.Proxies.Count && assets.Proxies[index].Count > 0))
                {
                    _clear.Add(index);
                }
            }

            if (texture is { IsTranslucent: true, IsOpaqueAtFullAlpha: true })
            {
                _opaqueAtFullAlpha.Add(index);
            }

            if (index < assets.Proxies.Count && assets.Proxies[index].Any(static proxy =>
                    proxy.Argument("resultVar") is { Length: > 0 } result &&
                    MaterialProxies.Reference(result).Name.Equals("$alpha", StringComparison.OrdinalIgnoreCase)))
            {
                _alphaDriven.Add(index);
            }

            if (texture is { IsTransparent: true })
            {
                _alphaTested.Add(index);
            }

            if (texture is { DistanceAlpha: { } shape })
            {
                _distanceAlphas[index] = shape;
            }

            string named = index < assets.Shaders.Count ? assets.Shaders[index] : string.Empty;

            if (named.StartsWith("LightmappedGeneric", StringComparison.OrdinalIgnoreCase) ||
                named.StartsWith("WorldVertexTransition", StringComparison.OrdinalIgnoreCase))
            {
                _lightmapped.Add(index);
            }
            else if (named.StartsWith("EyeRefract", StringComparison.OrdinalIgnoreCase))
            {
                _eyeRefracts.Add(index);
            }
            else if (named.StartsWith("UnlitTwoTexture", StringComparison.OrdinalIgnoreCase))
            {
                _twoTextures.Add(index);
            }

            // **Recorded separately from the blend kinds, because it decides DEPTH rather than
            // colour (B135).** A marking is drawn where its surface already is, so it must not write
            // depth — Valve's decal shaders say `EnableDepthWrites( false )` — and it needs a
            // slope-scaled offset to stop it fighting the surface it lies on. Whether it is also
            // translucent is a separate question its material answers separately.
            if (texture is { IsDecal: true })
            {
                _decalMaterials.Add(index);

                // `SetInitialShadowState` turns the offset on for the flag, whatever the shader (B1364; see WireframeRaster).
                _decalPolyOffsetMaterials.Add(index);
            }

            if (texture is { TakesVertexAlpha: true })
            {
                _vertexAlphaMaterials.Add(index);
            }
        }

        string chequeredAt = chequered.Count > 0
            ? " at " + string.Join(", ", chequered.Take(40))
            : string.Empty;

        _render.LogInformation(
            "textures: {Materials} materials, {Chequered} will draw as the missing-material chequer{At}",
            assets.Textures.Count,
            chequered.Count,
            chequeredAt);

        // **By INDEX, because that is what the draw actually tests.** The material ledger in
        // MapAssets names these by material NAME, which is the right form for reading and the
        // wrong form for matching: the prop log identifies a model's material as `mat 340`, and a
        // name cannot be joined to that. A surface drawn with the wrong blend state is invisible in
        // exactly the way missing geometry is, so the two lists have to be comparable.
        // **Guarded, because every one of these joins allocates.** Four `string.Join` calls over
        // material sets are real work, and CA1873 is right that doing it before the level is
        // consulted is work for nothing. The old static logger had no level to consult.
        if (_render.IsEnabled(LogLevel.Information))
        {
            _render.LogInformation(
                "blend classes by material index — additive [{Additive}] translucent [{Translucent}]" +
                " modulate [{Modulate}] decal [{Decal}]",
                string.Join(" ", _additive.Order()),
                string.Join(" ", _translucent.Order()),
                string.Join(" ", _modulate.Keys.Order()),
                string.Join(" ", _decalMaterials.Order()));
        }

        // **Kept rather than baked into the constants, because a proxy is a function of time.**
        // Everything else in the material buffer is decided once at load; these are the values that
        // have to be recomputed each time the material is bound.
        _proxies = assets.Proxies;

        for (int index = from; index < assets.BlendTextures.Count; index++)
        {
            _blendTextures.Add(Upload(device, context, assets.BlendTextures[index]));
        }

        // **Where the two whole-model override materials landed in the table** (B325). Nothing is
        // uploaded here: they were appended to `assets` alongside every other material, so the loops
        // above and below have already uploaded them. This is only the path-to-index map a draw
        // needs, since a corpse asks for gold by name and knows no index.
        _overrideMaterials = assets.OverrideMaterials;
        _modelWireframe = assets.Wireframe;
        _engineWireframes = assets.EngineWireframes;
        _lineFill.Clear();
        _wireframeIgnoresZ.Clear();

        for (int index = 0; index < assets.Shaders.Count; index++)
        {
            // `Wireframe`, or a fallback of it (`Wireframe_DX9`), as FogModeOf reads the name.
            if (assets.Shaders[index].StartsWith("Wireframe", StringComparison.OrdinalIgnoreCase))
            {
                _lineFill.Add(index);
            }
        }

        foreach (WireframeMaterial wire in assets.EngineWireframes.Values)
        {
            _wireframeIgnoresZ[wire.Material] = wire.IgnoresZ;
        }

        if (assets.Wireframe is { } studio)
        {
            _wireframeIgnoresZ[studio.Material] = studio.IgnoresZ;
        }

        _mapLineFill = _lineFill.Any(material => !_wireframeIgnoresZ.ContainsKey(material));

        // Which materials run `WeaponSkin`, at what size, and what their composites read (B754).
        UploadWeaponSkins(assets, from);

        for (int index = from; index < assets.Details.Count; index++)
        {
            MapDetail? detail = assets.Details[index];
            MapBump? bump = index < assets.Bumps.Count ? assets.Bumps[index] : null;

            // **Raw for mod2x**, so its 0.5 grey doubles to a neutral (SamplerSrgb.DetailReadsAsSrgb).
            string shader = index < assets.Shaders.Count ? assets.Shaders[index] : string.Empty;

            _details.Add(detail is { } present
                ? Upload(device, context, present.Texture, SamplerSrgb.DetailReadsAsSrgb(shader, present.Mode))
                : default);
            // **Not sRGB**: an ssbump texel is three light weights and a normal map is a direction (SamplerSrgb).
            _bumps.Add(bump is { } mapped ? Upload(device, context, mapped.Texture, SamplerSrgb.ReadsAsSrgb(MaterialSampler.Bump)) : default);
            _bumpAnimation.Add(bump?.Animation);

            // **`$bumpmap2`** (B514): raw like the first, and only where there is a first — `hasBump2 = hasBump && …`.
            MapTexture? bump2 = bump is not null && index < assets.Bumps2.Count ? assets.Bumps2[index] : null;

            _bumps2.Add(bump2 is { } second2 ? Upload(device, context, second2, SamplerSrgb.ReadsAsSrgb(MaterialSampler.Bump)) : default);

            // **Mode -1 is "no detail", and it has to be a value rather than an absence.** The
            // shader reads the same constant buffer for every draw, so a material without a detail
            // texture needs something in it that says so; leaving the previous material's numbers
            // there would apply one material's grain to the next one's surface.
            // Pulled out of the array initialisers: the analyser rejects a ternary inside one, and
            // the two values are the same whichever branch builds the rest.
            //
            // **1, 2 or 3 with a bump map**: one map, two mixed by the blend, or two with their alphas mixed as well
            // (`SecondBumpMaps.Mode`). Every reader but `BumpTexel` asks only whether it is above a half.
            float hasBump = (float)SecondBumpMaps.Mode(
                bump is not null,
                bump2 is not null,
                index < assets.BlendModulations.Count && assets.BlendModulations[index] is not null,
                index < assets.Cubemaps.Count && assets.Cubemaps[index] is { Shading.MaskedByNormalMapAlpha: true });
            float isSelfShadowing = bump is { IsSelfShadowing: true } ? 1f : 0f;

            MapTexture? surface = index < assets.Textures.Count ? assets.Textures[index] : null;
            (float Red, float Green, float Blue)? glow = surface?.SelfIllum;
            float hasGlow = glow is null ? 0f : 1f;
            float glowRed = glow?.Red ?? 1f;
            float glowGreen = glow?.Green ?? 1f;
            float glowBlue = glow?.Blue ?? 1f;
            (float Min, float Max, float Exponent) glowRange = surface?.SelfIllumFresnel ?? (0f, 1f, 1f);
            float glowByAngle = (surface?.SelfIllumFresnel, detail) switch
            {
                (null, _) => 0f,
                (_, null) => 1f,
                _ => 2f,
            };

            // **Alpha testing is a material property, which is what the engine treats it as.**
            // A material keeps its alpha channel when it is transparent or self-illuminated; only
            // an ALPHA-TESTED one wants that channel used as a cut-out. Translucent materials keep
            // alpha for blending and must not be clipped by it.
            // **The CUTOFF rather than a flag, which is what lets a material choose one.** This
            // used to be 1 or 0 and the shader clipped at a hardcoded half. Valve enables alpha
            // testing from MATERIAL_VAR_ALPHATEST and then overrides the reference only when the
            // material states one above zero (lightmappedgeneric_dx9_helper.cpp:412), leaving the API default
            // otherwise — so zero here keeps its old meaning of "not alpha tested" and any other
            // value is the threshold to clip at.
            //
            // A material asking for 0.9 keeps only its most opaque texels; clipping everything at
            // half instead thickens every alpha-tested edge, which is visible on exactly the
            // surfaces that make a map read as a map — foliage, grates, chain-link, ladders.
            float alphaTested = 0f;

            // **DecalModulate first, unconditionally: it alpha-tests in its own shadow state, GREATER 0**
            // (DecalModulate_dx9.cpp:64-65), whatever the VMT's `$alphatest` says, so the VMT branch below must not reach it
            // (B641 review). An 8-bit alpha passes from 1/255, so the clip keeps anything rounding there: half a step. A
            // scorch's alpha-0 surround is RGB 120-131, and drawn it stored 1.4% bright once the blend was exact (B641).
            if (VmtMaterial.IsDecalModulateShader(shader))
            {
                alphaTested = DecalModulateAlphaCutoff;
            }
            else if (surface is { IsTransparent: true, IsTranslucent: false })
            {
                alphaTested = AlphaCutoff(surface.Value.AlphaTestReference);
            }

            // **Which of the two combines the shader should use.** UnLitTwoTexture multiplies its
            // two textures; a WorldVertexTransition displacement mixes them by vertex alpha. Both
            // arrive in the same slot, so the material has to say which it is.
            float multiplies = surface is { MultipliesTextures: true } ? 1f : 0f;

            // **`$blendmodulatetexture`, uploaded only where the shader would read it** (B514): inside
            // `bBaseTexture2` and behind `SELFILLUM == 0`. Raw, not sRGB — its channels are a threshold and a width.
            MapTexture? blendModulation =
                index < assets.BlendModulations.Count &&
                BlendModulation.Applies(
                    assets.BlendModulations[index] is not null,
                    index < assets.BlendTextures.Count && assets.BlendTextures[index] is not null,
                    glow is not null)
                    ? assets.BlendModulations[index]
                    : null;

            _blendModulations.Add(blendModulation is { } edgeMask
                ? Upload(device, context, edgeMask, SamplerSrgb.ReadsAsSrgb(MaterialSampler.BlendModulation))
                : default);

            float hasBlendModulation = blendModulation is null ? 0f : 1f;

            // **$halflambert, which 190 of this map's 1,034 model materials ask for.** It wraps the
            // direct term so a surface facing away from a light keeps a quarter of it rather than
            // going black, and it is the difference between a character reading as a solid shape in
            // shade and reading as a silhouette.
            //
            // **2 is the skin shader's own wrap** (`skin_ps20b.fxc:222`, B514), which holds only while `mat_phong` is on:
            // off, `$phong` is cleared and the generic path reads the flag alone (`vertexlitgeneric_dx9_helper.cpp:105-109`,
            // `:504`; B720). The shader decides against surfaceColours.y, because TF2 reloads every material on that change.
            // `mat_bumpmap 0` takes it out too, at the bind (`DrawBumped`, `SetMaterial`).
            //
            // **3 is both** (B722): the skin shader wraps either way, but the shader also reads combine.y > 1.5 as "the
            // skin shader lights this per pixel" (`LightsPerPixel`), so `$halflambert` must not hide the skin shader.
            float wrapsLight = surface switch
            {
                { IsSkinShader: true, IsHalfLambert: true } => 3f,
                { IsSkinShader: true } => 2f,
                { IsHalfLambert: true } => 1f,
                _ => 0f,
            };

            // **An unlit shader reads no light, and a model shader's `$color` is a gamma colour** (B514;
            // `ModelMaterialShading`). The first rides to the pixel shader in combine.w; the second is applied where
            // the constants are written, after the proxies, since a proxy writes the same gamma colour.
            // A modulating material is unlit too, at a diffuse of 1: its blend runs on stored values (B639, B638, B641).
            float unlit = UnlitDiffuseOf(surface, shader);

            _convertsModulation.Add(ModelMaterialShading.ConvertsModulation(shader));
            _reflectsAs.Add((shader, surface is { IsSkinShader: true }));

            // **The material's own $color and $alpha, which is the rest value of the same slot a
            // proxy animates.** White and opaque for a material naming neither, which is the great
            // majority — so this changes nothing for them and is the whole effect for a tinted
            // haze or a coloured glow.
            (float Red, float Green, float Blue, float Alpha) tint =
                surface?.Modulation ?? (1f, 1f, 1f, 1f);

            // **The baked reflection's shading, resting at "no reflection".** The defaults matter
            // and point opposite ways: contrast is normal at ZERO and saturation at ONE, so a
            // resting value of zero for both would grey out every reflection the moment one was
            // bound.
            MapCubemap? reflection = index < assets.Cubemaps.Count ? assets.Cubemaps[index] : null;

            // **Two ways a material can reflect, and only one of them knows its cube at load.** A
            // brush face's was chosen by vbsp and baked into the material name, so it is uploaded
            // here alongside the material. A model's material says the literal `env_cubemap`, which
            // VertexLitGeneric keeps to runtime — so it carries the shading and takes its cube from
            // the map's placements, chosen per draw by where the model stands.
            MapEnvmapShading? local =
                index < assets.LocalReflections.Count ? assets.LocalReflections[index] : null;

            // A material asking for the map's own cubemap on a map that bakes none reflects
            // nothing, which is what the engine does: with no local cubemap bound the sample has
            // nothing to read. Guarded here rather than in the shader so the flag stays truthful.
            // A mask that lights the surface stands without one (B1255).
            bool reflectsLocal = local is { MaskAlone: false } && assets.PlacedCubemaps.Count > 0;

            if (local is { SelfIllumFromMaskAlpha: false } && !reflectsLocal)
            {
                local = null;
            }

            MapEnvmapShading? shading = reflection?.Shading ?? local;

            if (reflectsLocal)
            {
                _usesLocalCubemap.Add(index);
            }

            if (reflection is { } own && IsByteCube(own.Faces))
            {
                _ownByteCubes.Add(index);
            }

            (float Red, float Green, float Blue) envmapTint = shading?.Tint ?? (1f, 1f, 1f);
            float envmapContrast = shading?.Contrast ?? 0f;
            float envmapSaturation = shading?.Saturation ?? 1f;
            // **A mode rather than two flags**, because the two masks are mutually exclusive by
            // construction and pull opposite ways: 1 is the base texture's alpha INVERTED, 2 is the
            // bump map's alpha as-is. Encoding them as independent flags would admit a state the
            // shader's own SKIP directives forbid, and would leave open which wins.
            //
            // A MODEL asking for the normal-map mask without a bump map gets no mask: its params pass clears the flag
            // without a tangent space. A world face keeps the flag and reads the error texture (mode 5 at the bind,
            // `ReadsTheErrorTextureAsItsBump`, B720).
            // The skin shader's own rule reads neither flag (B521). With no bump map the slot holds flat white, as the
            // engine's holds TEXTURE_NORMALMAP_FLAT.
            float envmapMask = shading is { SkinMask: { } skinMask } ? (float)skinMask : GenericEnvmapMask(shading, bump is not null);

            float hasEnvmap = shading is null or { SkinMask: EnvMapMask.Nothing }
                ? 0f
                : Presence(shading.Value.MaskedByMaskTexture, shading.Value.MaskAtItsOwnCoordinate, shading.Value.SelfIllumFromMaskAlpha);

            if (reflection is null && !reflectsLocal)
            {
                hasEnvmap = WithoutTheCube(hasEnvmap);
            }

            // **`$envmapmask` and `mat_specular 0`** (B720 part 5): the mask is uploaded where some setting samples it, and
            // `envmapControl.z` 2 says this draw does; whether `mat_specular 0` undefines the envmap is read at the bind.
            _envmapMasks.Add(shading is { MaskTexture: { } maskTexture }
                ? Upload(device, context, maskTexture, SamplerSrgb.ReadsAsSrgb(MaterialSampler.EnvMapMask))
                : default);

            if (shading is { UndefinedWithoutSpecular: true })
            {
                _undefinedWithoutSpecular.Add(index);
            }

            _undefinedBySwitches.Add(shading?.UndefinedBySwitches ?? 0);

            if (shading is { LightmappedNormalMapAlpha: true })
            {
                _normalAlphaMaskedWorld.Add(index);
            }

            // **What each reflecting material actually got, said once** (B170). Fixing which CUBE a
            // skinned model reflects did not fix the wash, and the owner's manipulation is
            // unambiguous — `mat_specular 0` makes the weapon look right. So the next thing to read
            // is the strength the material is being given, which no offscreen measurement of a
            // material chosen BY THE TEST can answer: this reports the ones the map and its models
            // actually carry.
            if (hasEnvmap > 0.5f && index < assets.Materials.Count && _reportedEnvmap.Add(index))
            {
                _render.LogInformation(
                    "{Message}",
                    $"{assets.Materials[index].Name} reflects: tint " +
                    $"({envmapTint.Red:0.###}, {envmapTint.Green:0.###}, {envmapTint.Blue:0.###}), " +
                    $"mask {envmapMask:0}, contrast {envmapContrast:0.###}, " +
                    $"saturation {envmapSaturation:0.###}, " +
                    $"{(hasEnvmap > 1.5f ? "$envmapmask sampled, " : string.Empty)}" +
                    $"source {(reflection is null ? "local env_cubemap" : "BAKED")}");
            }

            // **The highlight's parameters, carrying their declared defaults when absent.** Zero is
            // the wrong resting value for two of these: an exponent of 0 makes `pow(x, 0)` return 1
            // for every pixel, and a boost of 0 erases the term the mask was authored against.
            MapPhong? phong = index < assets.Phong.Count ? assets.Phong[index] : null;

            // **Valve's own sentinel, kept as a sentinel** (B334). The engine does not carry a
            // separate "use the map" flag: it writes a NEGATIVE exponent and lets the shader choose,
            //
            //   fSpecExp = (g_EyePos_SpecExponent.w >= 0.0) ? g_EyePos_SpecExponent.w
            //                                               : (1.0f + 149.0f * vSpecExpMap.r);
            //
            // `skin_ps20b.fxc:268`. Encoding it the same way costs no constant-buffer slot, and
            // appending a float4 to this struct is the regression that has landed FOUR times here —
            // every one of them silent, because the per-batch write is addressed from the array's
            // end. A parity-faithful encoding that also cannot cause that is the whole argument.
            //
            // When `$phongexponentfactor` is stated it replaces the 149 rather than the branch, so
            // the negative constant carries the factor: -f, read back as `1 + f * r`.
            float phongExponent = phong switch
            {
                { ExponentFromMap: true, ExponentFactor: { } factor } => -factor,
                { ExponentFromMap: true } => -ExponentFromMapScale,
                { } stated => stated.Exponent,
                null => 5f,
            };

            float phongBoost = phong?.Boost ?? 1f;

            // **Only in the skin shader** (B722 review): `$phong 1` without a bump map, a light warp or
            // `$basemapalphaphongmask` fails `WantsSkinShader` (`vertexlitgeneric_dx9_helper.cpp:38-59`) and is drawn by
            // `vertexlit_and_unlit_generic`, which has no highlight, no rim and no skin envmap mask. It was drawn with all three.
            float hasPhong = phong is not null && surface is { IsSkinShader: true } ? 1f : 0f;

            // A material asking for the base-alpha mask, or one with phong and no bump map to read.
            // The second is not a fallback for convenience — the flag's own declaration says
            // $basemapalphaphongmask means "there is no normal map", so a material without one is
            // in that state whether or not it says so.
            float phongBaseAlphaMask =
                phong is { MaskedByBaseAlpha: true } || (phong is not null && bump is null) ? 1f : 0f;

            (float Low, float Mid, float High) phongFresnel = phong?.Fresnel ?? (1f, 0.5f, 1f);

            // **The tint's own sentinel, and it is the RED component that carries it.** Valve packs
            // the request to read the map's green channel as `vSpecularTint[0] = -1`
            // (`skin_dx9_helper.cpp:867`), tested as `g_SpecularTint.r >= 0.0`. Same reasoning as
            // the exponent above: the engine's encoding, and no new constant.
            (float Red, float Green, float Blue) phongTint =
                phong is { TintFromAlbedo: true }
                    ? (-1f, 1f, 1f)
                    : phong?.Tint ?? (1f, 1f, 1f);

            // **The exponent map, and WHITE when there is none** — which is not a convenience, it is
            // what the engine binds (`skin_dx9_helper.cpp:565`, `BindStandardTexture( SHADER_SAMPLER7,
            // TEXTURE_WHITE )`). The arithmetic runs either way: white gives `1 + 149 x 1 = 150` for
            // a material stating no exponent, an albedo tint of `lerp(white, albedo, 1)` for one
            // that asks, and a rim mask of 1.
            MapTexture? exponentMap =
                index < assets.PhongExponentMaps.Count ? assets.PhongExponentMaps[index] : null;

            _phongExponentMaps.Add(
                exponentMap is { } exponents
                    ? Upload(device, context, exponents, SamplerSrgb.ReadsAsSrgb(MaterialSampler.PhongExponent))
                    : default);

            // The rim, which only exists inside phong. Its exponent defaults to 4 rather than the
            // highlight's 5, so the resting value is its own.
            // The authored lighting ramp. Independent of phong — plenty of materials warp their
            // diffuse and carry no highlight — and it rides in phongFresnel.w only because a
            // constant buffer is sized in whole float4s and that slot was spare.
            MapTexture? warp = index < assets.LightWarps.Count ? assets.LightWarps[index] : null;

            _lightWarps.Add(warp is { } ramp
                ? Upload(device, context, ramp, SamplerSrgb.ReadsAsSrgb(MaterialSampler.DiffuseWarp))
                : default);

            float hasLightWarp = warp is null ? 0f : 1f;

            // **`$selfillummask`, which REPLACES the base map's alpha rather than adding anything**
            // (B327). The engine writes both cases as one lerp whose control is 1 exactly when a
            // mask is bound — `vSelfIllumMask = lerp( baseColor.aaa, vSelfIllumMask,
            // g_SelfIllumMaskControl )`, `vertexlit_and_unlit_generic_ps2x.fxc:442` — so this
            // uploads a texture for 53 of TF2's materials and changes nothing for the rest.
            MapTexture? illumMask =
                index < assets.SelfIllumMasks.Count ? assets.SelfIllumMasks[index] : null;

            _selfIllumMasks.Add(illumMask is { } mask
                ? Upload(device, context, mask, SamplerSrgb.ReadsAsSrgb(MaterialSampler.SelfIllumMask))
                : default);

            float hasSelfIllumMask = illumMask is null ? 0f : 1f;

            // **Where the modulation lands** (B331). Off the BASE texture — `surface`, declared
            // above — because that is the only entry carrying a material's own flags: a bump map's
            // `MapTexture` has them at their defaults, and reading the wrong one would turn the
            // branch off for every painted item.
            // **The material's own coordinate transforms** (B332), identity where it states none —
            // which is Valve's fallback for a variable that is not a matrix
            // (`BaseVSShader.cpp:317-321`) and not a zeroed row, since a zeroed one collapses every
            // coordinate onto the first texel.
            TextureTransform baseTransform = surface?.BaseTransform ?? TextureTransform.Identity;
            TextureTransform secondTransform = surface?.SecondTransform ?? TextureTransform.Identity;

            float tintByBaseAlpha = surface is { TintsByBaseAlpha: true } ? 1f : 0f;
            float tintOverBase = surface?.TintOverBase ?? 0f;

            // **Which colour this material fogs toward** (B139), the shader's SHADOW_STATE fog mode:
            // 0 the scene's fog colour (`DefaultFog`, vertexlitgeneric_dx9_helper.cpp:913), 1 black
            // for an additive material — fog that ADDS the fog colour would brighten the haze where
            // the material should fade out (`DefaultFog`, `stdshader_dx9.dll` 0x180062b70: none for `$nofog`,
            // black for `$additive`, else the fog colour) — and 3 or 4, the stored grey, for a
            // modulating material (B637, `FogModeOf`). Changing this mode does NOT change the tone map: that is
            // `toneMapScaleNone` below, its own constant (B635).
            //
            // **Modulate before additive** (B635): `Modulate` picks its blend from `$mod2x` alone
            // (modulate_dx9.cpp:141-148) and `DecalModulate`'s is fixed (DecalModulate_dx9.cpp:78), so `$additive` changes
            // neither. Five shipped Modulate materials declare `$additive 1` (vmt-param $additive shader=Modulate).
            float fogMode = FogModeOf(surface, shader);
            float toneMapScaleNone = ToneMapScaleNoneOf(surface, shader);

            // **The two colours TF2's paint chain works on, kept apart from their product** (B330).
            // `$colortint_base` non-null is also what marks a material as tintable at all, so a
            // material without one never builds the proxy variable table.
            _tintBases.Add(surface?.TintBase);

            // Parallel to every other per-material list, and null wherever the material runs no
            // proxy — which is nearly all of them.
            _variables.Add(
                index < assets.Variables.Count ? assets.Variables[index] : null);

            // **The base texture's animation frames** (B341). Empty for all but the 152 shipped
            // materials that animate `$basetexture`, and those animate unconditionally.
            IReadOnlyList<MapTexture>? animation =
                index < assets.AnimationFrames.Count ? assets.AnimationFrames[index] : null;

            _animationFrames.Add(
                animation is null
                    ? []
                    : [.. animation.Select(frame => Upload(device, context, frame, srgb: !Modulates(surface)))]);

            // **The rate is per material, from its own proxy**, and the engine's default when a
            // material states none is 15 rather than the 30 TF2's own files almost all say.
            _animationRates.Add(RateOf(
                index < assets.Proxies.Count ? assets.Proxies[index] : [], "$basetexture"));

            // **The animated DETAIL, by path** (B342) — the frames themselves are uploaded once
            // below, not once per material.
            _detailAnimation.Add((
                index < assets.DetailAnimations.Count ? assets.DetailAnimations[index] : null,
                RateOf(index < assets.Proxies.Count ? assets.Proxies[index] : [], "$detail")));
            _colourFactors.Add(surface?.ColourFactor ?? (1f, 1f, 1f));
            _secondColourFactors.Add(surface?.SecondColourFactor);

            float rimExponent = phong?.Rim?.Exponent ?? 4f;
            float rimBoost = phong?.Rim?.Boost ?? 1f;
            float hasRim = phong?.Rim is null ? 0f : 1f;

            // **`g_RimMaskControl`, and it is a float rather than a flag** (B334). The helper writes
            // `$rimmask`'s VALUE when all three conditions hold and 0 otherwise
            // (`skin_dx9_helper.cpp:856`), and the shader lerps with it — so a material stating
            // `$rimmask 0.5` gets half the mask rather than all or none. 1,942 materials state one;
            // 1,643 of those say 1.
            float rimMaskControl = phong?.Rim?.MaskControl ?? 0f;

            // **One is the resting value and it means NO Fresnel falloff**, which is the opposite of
            // what a term called "fresnel" resting at zero would suggest. $fresnelreflection is
            // "1.0 == mirror, 0.0 == water" and defaults to 1; a model is always 1 because
            // VertexLitGeneric has no Fresnel term. Resting at zero would apply full Schlick to
            // every reflective surface on the map, which is the state this replaced.
            //
            // **A skin-shader material rides the same slot ten higher** (B521): 10 + `$envmapfresnel`, which the
            // pixel shader reads as the degree of the phong Fresnel term rather than as $fresnelreflection.
            float envmapFresnel = shading is { SkinMask: not null } skin
                ? SkinFresnelBase + skin.SkinFresnel
                : shading?.Fresnel ?? 1f;

            // **The reflection again, as the generic path draws it**, for a skin material that `mat_phong 0` or
            // `mat_bumpmap 0` sends there (B720): one per setting, swapped in at the bind (`SkinOffAtBind`). No Fresnel,
            // the material's own mask flags, and nothing at all where that setting's params pass undefines the envmap.
            SkinOffReflection[]? genericReflection = null;

            if (shading is { SkinMask: not null } skinned)
            {
                // Each setting's own mask (B720 review): its params pass leaves its own flags.
                genericReflection =
                [
                    SkinOffReflection.Of(skinned.Generic, bump is not null),
                    SkinOffReflection.Of(skinned.GenericWithBumpMapOff, bump is not null),
                    SkinOffReflection.Of(skinned.GenericWithBothOff, bump is not null),
                ];
            }

            _genericReflections.Add(genericReflection);

            if (GenericEnvmapMask(shading, bump is not null) is > 1.5f &&
                (shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase) ||
                 shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase)))
            {
                _normalAlphaMaskedModels.Add(index);
            }

            ComPtr<ID3D11ShaderResourceView> ownCube = default;

            if (reflection is { Faces: [{ } front, ..] faces })
            {
                ownCube = Shared(front.Image.Levels, UploadedAs.Cube, () => UploadCube(_assets, device, faces));
                NoteSampling(ownCube, front.Flags);
            }

            _cubemaps.Add(ownCube);

            _detailParameters.Add(detail is { } values
                ?
                [
                    values.Scale.U,
                    values.BlendFactor,
                    values.Mode,
                    values.Scale.V,
                    values.Tint.Red,
                    values.Tint.Green,
                    values.Tint.Blue,
                    1f,
                    hasBump,
                    isSelfShadowing,
                    hasGlow,
                    alphaTested,
                    glowRed, glowGreen, glowBlue, 0f,

                    // The two texture transforms and the modulation colour, at rest. A material
                    // whose proxies move them has them overwritten per frame by SetMaterial; these
                    // are the values for one that does not, and they have to be the identity rather
                    // than zero.
                    //
                    // **The modulation's rest value is the material's own $color and $alpha**, not
                    // a hardcoded white — that was the gap: a material declaring a tint and no
                    // proxy had it decoded and then overwritten with one here.
                    // **The material's OWN transform at rest, not the identity** (B332). A
                    // `TextureScroll` proxy overwrites these rows per frame, so they used to be
                    // identity and nothing noticed; a material stating a static
                    // `$basetexturetransform` runs no proxy and had its transform decoded and then
                    // replaced with one here — the same gap the modulation note below records.
                    baseTransform.Row0.X, baseTransform.Row0.Y, baseTransform.Row0.Z, baseTransform.Row0.W,
                    baseTransform.Row1.X, baseTransform.Row1.Y, baseTransform.Row1.Z, baseTransform.Row1.W,
                    secondTransform.Row0.X, secondTransform.Row0.Y, secondTransform.Row0.Z, secondTransform.Row0.W,
                    secondTransform.Row1.X, secondTransform.Row1.Y, secondTransform.Row1.Z, secondTransform.Row1.W,
                    tint.Red, tint.Green, tint.Blue, tint.Alpha,

                    multiplies, wrapsLight, hasBlendModulation, unlit,

                    // The baked reflection's tint and contrast, then its saturation, mask and
                    // whether there is one at all. White, zero, one and zero is "reflect nothing",
                    // which is what the great majority of materials want.
                    envmapTint.Red, envmapTint.Green, envmapTint.Blue, envmapContrast,
                    envmapSaturation, envmapMask, hasEnvmap, envmapFresnel,

                    // The specular highlight. Exponent and boost carry their declared defaults even
                    // when there is no phong, so the resting state is a valid material rather than
                    // zeros — an exponent of 0 would raise every dot product to the power zero and
                    // return 1 everywhere the moment the flag was set.
                    phongExponent, phongBoost, hasPhong, phongBaseAlphaMask,
                    phongFresnel.Low, phongFresnel.Mid, phongFresnel.High, hasLightWarp,
                    // phongTint's spare w carries `$selfillummask`'s presence (B327), the same way
                    // phongFresnel's carries the light warp's and for the same reason: a constant
                    // buffer is sized in whole float4s and this slot was already there.
                    phongTint.Red, phongTint.Green, phongTint.Blue, hasSelfIllumMask,
                    // rimControl's spare w carries `g_RimMaskControl` (B334) — the same
                    // already-there-slot argument, and the reason no float4 was appended for the
                    // exponent texture's three controls: two of them ride Valve's own sentinels.
                    rimExponent, rimBoost, hasRim, rimMaskControl,

                    // categoryColour, a placeholder: it is per BATCH, so SetMaterial overwrites it
                    // in the mapped buffer after this array is copied in. Present so the array
                    // stays the length the shader's struct declares (B219).
                    1f, 1f, 1f, 0f,

                    // tintControl: `$blendtintbybasealpha` and `$blendtintcoloroverbase` (B331), the fog mode and the
                    // tone-map type (B635).
                    tintByBaseAlpha, tintOverBase, fogMode, toneMapScaleNone,

                    glowRange.Min, glowRange.Max, glowRange.Exponent, glowByAngle,

                    // opaqueDraw, a placeholder: per draw, so SetMaterial writes it (B781).
                    0f, 0f, 0f, 0f,
                ]
                :
                [
                    0f, 0f, -1f, 0f,
                    1f, 1f, 1f, 1f,
                    hasBump,
                    isSelfShadowing,
                    hasGlow,
                    alphaTested,
                    glowRed, glowGreen, glowBlue, 0f,

                    // The two texture transforms and the modulation colour, at rest. A material
                    // whose proxies move them has them overwritten per frame by SetMaterial; these
                    // are the values for one that does not, and they have to be the identity rather
                    // than zero.
                    //
                    // **The modulation's rest value is the material's own $color and $alpha**, not
                    // a hardcoded white — that was the gap: a material declaring a tint and no
                    // proxy had it decoded and then overwritten with one here.
                    // **The material's OWN transform at rest, not the identity** (B332). A
                    // `TextureScroll` proxy overwrites these rows per frame, so they used to be
                    // identity and nothing noticed; a material stating a static
                    // `$basetexturetransform` runs no proxy and had its transform decoded and then
                    // replaced with one here — the same gap the modulation note below records.
                    baseTransform.Row0.X, baseTransform.Row0.Y, baseTransform.Row0.Z, baseTransform.Row0.W,
                    baseTransform.Row1.X, baseTransform.Row1.Y, baseTransform.Row1.Z, baseTransform.Row1.W,
                    secondTransform.Row0.X, secondTransform.Row0.Y, secondTransform.Row0.Z, secondTransform.Row0.W,
                    secondTransform.Row1.X, secondTransform.Row1.Y, secondTransform.Row1.Z, secondTransform.Row1.W,
                    tint.Red, tint.Green, tint.Blue, tint.Alpha,

                    multiplies, wrapsLight, hasBlendModulation, unlit,

                    // The baked reflection's tint and contrast, then its saturation, mask and
                    // whether there is one at all. White, zero, one and zero is "reflect nothing",
                    // which is what the great majority of materials want.
                    envmapTint.Red, envmapTint.Green, envmapTint.Blue, envmapContrast,
                    envmapSaturation, envmapMask, hasEnvmap, envmapFresnel,

                    // The specular highlight. Exponent and boost carry their declared defaults even
                    // when there is no phong, so the resting state is a valid material rather than
                    // zeros — an exponent of 0 would raise every dot product to the power zero and
                    // return 1 everywhere the moment the flag was set.
                    phongExponent, phongBoost, hasPhong, phongBaseAlphaMask,
                    phongFresnel.Low, phongFresnel.Mid, phongFresnel.High, hasLightWarp,
                    // phongTint's spare w carries `$selfillummask`'s presence (B327), the same way
                    // phongFresnel's carries the light warp's and for the same reason: a constant
                    // buffer is sized in whole float4s and this slot was already there.
                    phongTint.Red, phongTint.Green, phongTint.Blue, hasSelfIllumMask,
                    // rimControl's spare w carries `g_RimMaskControl` (B334) — the same
                    // already-there-slot argument, and the reason no float4 was appended for the
                    // exponent texture's three controls: two of them ride Valve's own sentinels.
                    rimExponent, rimBoost, hasRim, rimMaskControl,

                    // categoryColour, a placeholder: it is per BATCH, so SetMaterial overwrites it
                    // in the mapped buffer after this array is copied in. Present so the array
                    // stays the length the shader's struct declares (B219).
                    1f, 1f, 1f, 0f,

                    // tintControl: `$blendtintbybasealpha` and `$blendtintcoloroverbase` (B331), the fog mode and the
                    // tone-map type (B635).
                    tintByBaseAlpha, tintOverBase, fogMode, toneMapScaleNone,

                    glowRange.Min, glowRange.Max, glowRange.Exponent, glowByAngle,

                    // opaqueDraw, a placeholder: per draw, so SetMaterial writes it (B781).
                    0f, 0f, 0f, 0f,
                ]);
        }

        // **Linear, not sRGB.** A lightmap is light rather than a picture: linearising it on
        // sampling would apply the curve to values that never had it, darkening every shadow.
        // Four bytes a luxel of R11G11B10_FLOAT, as BspLightmaps.Store packs them (B514).
        // The lightmap and the water are the level's, so a late model's tail stops here.
        if (!full)
        {
            return;
        }

        _lightmap = CreatePixelTexture(
            device,
            context,
            assets.Lightmaps.Width,
            assets.Lightmaps.Height,
            assets.Lightmaps.Pixels,
            srgb: false,

            // One level, as TF2's page has (`materialsystem.dll` `0x180023ee0`): smaller ones would blend a face with its neighbours past its border (B1084).
            VtfTexture.NoMip,
            format: Silk.NET.DXGI.Format.FormatR11G11B10Float);

        // Counted, because "we now skip additive materials" is a capability and this is the output.
        _render.LogInformation(
            "{Additive} of {Materials} materials are additive, drawn in a second pass",
            _additive.Count,
            assets.Textures.Count);

        _render.LogInformation(
            "{Translucent} of {Materials} materials are translucent, blended and sorted",
            _translucent.Count,
            assets.Textures.Count);

        // **The output, not the capability.** A detail chain that resolves nothing draws a map that
        // looks entirely reasonable, so the count of textures actually bound is the only thing that
        // distinguishes "implemented" from "working".
        //
        // Guarded because each of these counts walks a collection — cheap individually, and exactly
        // the kind of work CA1873 exists to keep out of a disabled log.
        if (_render.IsEnabled(LogLevel.Information))
        {
            _render.LogInformation(
                "{Details} materials draw with a detail texture",
                _details.Count(detail => detail.Handle is not null));

            _render.LogInformation(
                "{Bumps} materials draw with a bump map",
                _bumps.Count(bump => bump.Handle is not null));

            _render.LogInformation(
                "{SelfIllum} materials light themselves",
                assets.Textures.Count(texture => texture is { SelfIllum: not null }));
        }

        UploadWaters(device, context, assets);
    }

    /// <summary>Uploads a map's projected triangles, replacing anything already there.</summary>
    /// <param name="device">Device to create the vertex buffer on.</param>
    /// <param name="vertices">Every triangle corner, already in clip space.</param>
    /// <param name="batches">The runs, one per material.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void UploadGeometry(
        ComPtr<ID3D11Device> device,
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);

        ReleaseGeometry();

        if (vertices.Count == 0)
        {
            return;
        }

        float[] data = Pack(vertices);

        CreateVertexBuffer(device, data);
        _worldOutline = CreateOutline(device, vertices, "the world");

        _batches = batches;

        // Modulating runs sort with the translucent ones (B635): blended by their shader, so back to front with the rest.
        _sortedTranslucent = SortTranslucent(
            vertices, batches, _modulate.Count == 0 ? _translucent : new HashSet<int>(_translucent.Concat(_modulate.Keys)));

        _render.LogInformation(
            "{Message}",
            $"{_sortedTranslucent.Count} translucent world batches sorted back to front");
    }

    /// <summary>Whether to combine each material's detail texture, on by default.</summary>
    /// <remarks>
    /// **Turning it off is how the feature is measured.** A detail texture is a subtle multiply, and
    /// "the map has grain now" is not something a picture can be asserted against on its own. Two
    /// renders that differ only in this switch can be, and the same switch answers the question a
    /// person asks when they cannot tell whether it is working: what does it look like without.
    /// </remarks>
    public bool DrawDetail { get; set; } = true;

    /// <summary>Valve's <c>mat_bumpmap</c>, default 1: whether bump maps are read at all (B720).</summary>
    /// <remarks>
    /// Off, no material reads its bump map, as no init loads it (`vertexlitgeneric_dx9_helper.cpp:312-322`,
    /// `skin_dx9_helper.cpp:189-203`, `lightmappedgeneric_dx9_helper.cpp:195-208`): a world face takes its flat lightmap
    /// set, a model its vertex normal, and a skin-shader model the generic path (`SetMaterial`). Decided at the bind,
    /// because TF2 reloads every material when the flag changes.
    /// </remarks>
    public bool DrawBumped { get; set; } = true;

    /// <summary>Where <c>combine.y</c>, the light wrap (0, 1 <c>$halflambert</c>, 2 the skin shader's, 3 both), sits in a material's constants.</summary>
    private const int SkinWrapSlot = 37;

    /// <summary>Where <c>phongControl.z</c>, whether the material draws a highlight and rim, sits in a material's constants.</summary>
    private const int PhongSlot = 50;

    /// <summary>Whether textures have been uploaded for a map.</summary>
    public bool HasTextures => _lightmap.Handle is not null;

    /// <summary>How many times a map's textures have been decoded and uploaded.</summary>
    /// <remarks>
    /// **Counted because the defect it guards against is invisible.** Re-uploading 208 textures on
    /// every viewport resize is correct in every respect except speed: the same picture comes out,
    /// and nothing but a clock or a counter says it happened more than once. A clock measures the
    /// machine; this measures the code.
    /// </remarks>
    public int TextureUploads { get; private set; }

    /// <summary>Binds the shaders, layout, samplers and camera every draw path needs.</summary>
    /// <param name="context">Context to bind on.</param>
    /// <remarks>
    /// **Extracted because <see cref="DrawModel"/> was relying on <see cref="Draw"/> having run,
    /// and nothing said so.** In an ordinary frame the world is drawn first and leaves the pipeline
    /// bound, so a model draw inherited it and worked. Two cases do not: a frame with no map, where
    /// <c>Draw</c> returns before binding anything, and an offscreen test that poses a model
    /// without a world. Both issue a draw with no vertex shader bound, which does not fail — it
    /// removes the device, and surfaces later as
    /// <c>"The GPU device instance has been suspended"</c> from whatever reads back next.
    ///
    /// Called by both paths rather than once per frame: the redundant binds are a handful of calls
    /// that D3D11 filters, against an ordering dependency that had no way to be discovered except
    /// by hitting it.
    /// </remarks>
    private void BindPipeline(ComPtr<ID3D11DeviceContext> context)
    {
        context.IASetInputLayout(_layout);
        context.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);

        // The layout reads slot 1 on every draw; only a baked static prop binds a colour mesh there (B426).
        BindColours(context, null);

        // And slot 2; only a flexing face binds a stream there (B513).
        BindFlex(context, string.Empty, null, null);
        context.VSSetShader(_vertexShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetShader(_pixelShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetSamplers(0, 1, ref _wrapSampler);
        context.PSSetSamplers(1, 1, ref _clampSampler);

        ComPtr<ID3D11SamplerState> lightmaps = _samplers.Of(_device, TextureSamplers.OfLightmap(FilterLightmaps));
        context.PSSetSamplers(2, 1, ref lightmaps);
        ResetSampling(context);

        // **Bound to BOTH stages, because both read it.** The vertex shader takes the matrix and
        // the pixel shader takes the category switch and the height cut. Binding it to the vertex
        // stage alone is not an error - D3D simply hands the pixel shader zeros - so the cut sat at
        // zero however hard it was pressed, and the category view drew nothing. Found by a test
        // that renders offscreen and reads a pixel, which is the only instrument that could see it.
        context.VSSetConstantBuffers(0, 1, ref _camera);
        context.PSSetConstantBuffers(0, 1, ref _camera);
        context.PSSetShaderResources(1, 1, ref _lightmap);

        // **Frame-constant, so it binds here with the lightmap rather than per batch.** The
        // category view replaces every material's texture with this one grid, so there is nothing
        // per-material to say about it — and binding it in the draw loop would be re-stating the
        // same resource thirteen thousand times to no effect.
        //
        // Falls back to the chequer when the game has no dev texture, which keeps the shader's
        // multiply well defined: white would be invisible in the tint, and the chequer at least
        // says out loud that the grid is missing.
        ComPtr<ID3D11ShaderResourceView> grid =
            _devGrid.Handle is not null ? _devGrid : _white;

        context.PSSetShaderResources(7, 1, ref grid);

        EnsureMaterialBuffer(context);
        BindWaterView(context);
    }

    /// <summary>Draws the uploaded map.</summary>
    /// <param name="context">Context to issue the draws on.</param>
    /// <remarks>
    /// The caller binds the render target and viewport, as with every renderer here, so the same
    /// code serves the swap chain and an offscreen texture without knowing which it has.
    /// </remarks>
    public void Draw(ComPtr<ID3D11DeviceContext> context)
    {
        if (_batches.Count == 0)
        {
            return;
        }

        // Falls through to BindPipeline below. The early return above is deliberate and safe now
        // that DrawModel binds its own state: before, a frame with no map left the pipeline
        // entirely unbound, and any model drawn after it went to a context with no vertex shader.

        BindPipeline(context);

        context.RSSetState(Raster(_bothSides));
        BindVertices(context, ref _vertices);

        // The map's own geometry is already in world space, so it draws with an identity model
        // matrix. Set every frame rather than once: an entity draw leaves its own matrix behind,
        // and inheriting it would move the whole map to wherever the last rocket was.
        SetModel(context, Identity);

        // **The engine's pass order, transcribed (B135).** `CBaseWorldView::DrawExecute` at
        // game/client/viewrender.cpp:5487:
        //
        //     DrawWorld( waterZAdjust );            // world surfaces AND their overlay fragments
        //     DrawOpaqueRenderables( DepthMode );   // static props, brush models, studio models
        //     DrawTranslucentRenderables( false, false );
        //
        // So overlays go with the world, and props come after them. They used to be batched into
        // _batches and drawn with the surfaces, which put a pipe in the depth buffer before the
        // overlay pass — and a biased overlay then painted over it. The pipes, the light fixtures
        // and the overlay seen through a wall were one symptom of this order, not of the bias.
        //
        // **Additive last**, which is unchanged: an additive fragment brightens whatever is behind
        // it, so anything drawn later would be added to nothing.
        // **No pass sets a depth state here any more; SetMaterial does, on bind.** That is the
        // engine's arrangement and the reason this ordering is safe to change at all — see the
        // remarks there. A first fix established the writing state at the top of the props pass,
        // which worked and left the next reordering to break the same way again.
        // **`r_drawworld` and `r_drawentities`, which are pass switches rather than shader ones.**
        // Both are engine cvars defaulting to 1 (`view.cpp:296` looks up `r_drawentities`), and what
        // they answer is "which pass owns this surface" — the question that comes up the moment
        // something is drawn twice, drawn in the wrong order, or drawn by code nobody expected.
        //
        // Overlays go with the world rather than with entities, because that is where the engine
        // draws them: `DrawWorld` renders world surfaces AND their overlay fragments before
        // `DrawOpaqueRenderables` runs at all.
        if (DrawWorld)
        {
            // **The visible runs when a cull produced some, else everything.** Decals are not
            // culled with them: an overlay fragment is clipped to the surface it marks and is not
            // named by any leaf's face list, so leaving them whole is the conservative direction.
            DrawOpaqueBatches(context, Drawn);
            DrawDecals(context);

            // **Then the shadows on it** (B702): `R_DrawWorldLists` calls `RenderShadows` after the decals and overlays
            // (`engine.dll` `FUN_1800e7010`, vtable slot 0xd8).
            DrawShadowDecals(context);
        }

        // Static props are model draws now, after this (B426, D198) — `DrawOpaqueRenderables`.
        // The translucent world is NOT drawn here: see DrawTranslucentWorld.
    }

    /// <summary>The world's translucent and additive surfaces, drawn after the opaque renderables.</summary>
    /// <param name="context">Context to issue the draws on.</param>
    /// <remarks>
    /// **After <c>DrawOpaqueRenderables</c>, in <c>DrawTranslucentRenderables</c>** (<c>viewrender.cpp:4465</c>):
    /// the world's translucent surfaces are drawn leaf by leaf, back to front, by
    /// <c>DrawTranslucentWorldAndDetailPropsInLeaves</c> (<c>:4298</c>), interleaved with the translucent entities
    /// (<c>:4577-4601</c>) and finished after the loop (<c>:4694</c>). Drawn inside <see cref="Draw"/> they went
    /// before every model, so an opaque prop behind glass painted over it (B426).
    ///
    /// **The fallback for a map that cannot be culled**: with no leaves there is nothing to interleave by, so
    /// the whole translucent world is drawn before the translucent models. A culled map draws it leaf by leaf
    /// between them instead — <see cref="DrawTranslucentLeaf"/>.
    /// </remarks>
    public void DrawTranslucentWorld(ComPtr<ID3D11DeviceContext> context)
    {
        if (_batches.Count == 0)
        {
            return;
        }

        // A model draw bound its own buffer, shaders and matrix; take the world's back.
        BindPipeline(context);
        context.RSSetState(Raster(_bothSides));
        BindVertices(context, ref _vertices);
        SetModel(context, Identity);

        DrawTranslucent(context);
        DrawAdditive(context);
        DrawQueuedWireframes(context, _worldOutline);
    }

    /// <summary>The 3D skybox room's runs, drawn by <see cref="DrawSky"/> before the world.</summary>
    /// <remarks>
    /// **Set from the cull, which is the only thing that knows which leaves are the sky's** — see
    /// <c>WorldCulling.SkyRunsFrom</c>. Empty for a map with no <c>sky_camera</c>, where the eye sees no
    /// 3D sky, and for a room of models alone, whose view is drawn all the same (B1252).
    /// </remarks>
    public IReadOnlyList<WorldBatch> SkyBatches { get; set; } = [];

    /// <summary>Draws the 3D skybox room, with whatever camera is currently set.</summary>
    /// <param name="context">The device context.</param>
    /// <remarks>
    /// **<c>CSkyboxView::DrawInternal</c> in the order it runs them** (<c>viewrender.cpp:4922</c>):
    /// <c>DrawWorld</c>, then <c>DrawOpaqueRenderables</c>, then the translucent passes. Only the
    /// world half is here; the room's models, props and entities alike, and its effects follow in
    /// <c>Device3D.DrawSkyRenderables</c>.
    ///
    /// **The caller owns the camera and the depth clear, not this.** The sky is drawn from a
    /// compressed view and the world is drawn over it with depth reset; both are frame-level
    /// decisions, and this draws the runs it is handed.
    /// </remarks>
    public void DrawSky(ComPtr<ID3D11DeviceContext> context)
    {
        if (SkyBatches.Count == 0)
        {
            return;
        }

        BindPipeline(context);

        context.RSSetState(Raster(_bothSides));
        BindVertices(context, ref _vertices);

        // The room's geometry is in world space like the rest of the map, so it draws with an
        // identity model matrix for the same reason the world does.
        SetModel(context, Identity);

        DrawOpaqueBatches(context, SkyBatches);

        if (DrawWorld)
        {
            // Its own overlays, queued from the surfaces its walk drew (B711), installed as <see cref="Overlays"/> while it
            // draws; the game's decals are the main view's, placed in its world.
            if (Overlays is { Count: > 0 } overlays && _decalOffset.Handle is not null)
            {
                DrawOverlayList(context, overlays);

                // Back to the ordinary rasteriser, as `DrawDecals` leaves it, or the sky's models are pulled forward too.
                context.RSSetState(Raster(_bothSides));
            }

            // The sky's own shadows on the surfaces its walk drew (B702) — `RenderShadows` in the sky view's `DrawWorld`.
            DrawSkyShadowDecals(context);
        }
    }

    /// <summary>Draws one run of opaque batches with the world shader.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="batches">The batches to draw; translucent and additive materials are skipped.</param>
    /// <remarks>
    /// **Extracted so the world and the props share it rather than agreeing by copy.** They differ
    /// only in when they are drawn, which is the whole of B135 — and two loops that must stay
    /// identical are exactly how the material binding above would drift out of step.
    /// </remarks>
    private void DrawOpaqueBatches(
        ComPtr<ID3D11DeviceContext> context, IReadOnlyList<WorldBatch> batches)
    {
        // **An opaque pass establishes that it is opaque. It does not inherit it.**
        //
        // This is the bug B135's reordering created and nobody connected to it. `DrawDecals` turns
        // alpha blending ON and never turns it off; the next reset is inside `DrawTranslucent`,
        // two passes later. The old order was world → props → decals, so nothing ran between the
        // decals and the reset and the leak had nowhere to land. `e7b95cf` moved the props to
        // AFTER the overlays — correctly, because that is `CBaseWorldView::DrawExecute`'s order —
        // and every static prop in every map has been alpha-blended ever since.
        //
        // **What made it invisible rather than obviously wrong**: the alpha it blended against is
        // the base texture's alpha channel, and in a TF2 model material that channel is usually an
        // ENVMAP MASK rather than opacity ($basealphaenvmapmask). Shiny metal masks to near zero,
        // so pipes ghosted, the observatory dome went glassy, a sign showed the wall through it and
        // a silo's collar vanished outright — while props with an opaque alpha channel looked
        // perfect. It reads as four unrelated art faults, and it is one line of state.
        //
        // The owner found it by looking: the same triangles were present in the category view and
        // absent in the textured one, which is only possible after the fragment survives the clip.
        //
        // This project has already written down the rule this violates — "let a pass establish the
        // state it needs rather than trusting the previous pass to have restored it" — after
        // DrawTranslucent leaked a depth state onto models. Same failure, same file, other state.
        float[] factor = [1f, 1f, 1f, 1f];

        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
        bool keeping = false;

        foreach (WorldBatch batch in batches)
        {
            // **A modulating run is blended too** (B635): `Modulate` enables blending in its shadow state
            // (modulate_dx9.cpp:141-148), so it draws in the translucent world, not here with no blend at all.
            if (IsBlendedMaterial(batch.MaterialIndex))
            {
                continue;
            }

            // **Only the sort groups this view's DF_ flags name** (viewrender.cpp:696, B62); a run nobody grouped draws.
            if (batch.SortGroup >= 0 && !WaterViews.DrawsSortGroup(ViewDraws, batch.SortGroup))
            {
                continue;
            }

            // **Under `mat_wireframe` a displacement draws `debug/debugwireframe` and nothing else** (B803): `engine.dll`
            // `FUN_1800c2140` binds `0x18069b3c8` and draws the displacement's mesh when `sv_cheats && mat_wireframe`, then
            // returns without queuing its own draw (`FUN_1800c73a0`). Every other surface draws solid, outlined after the pass.
            if (batch.Category is SurfaceCategory.Terrain && EngineWireframe(MapAssets.DisplacementWireframePath) is { } terrain)
            {
                _wireframeQueue.Add((batch with { MaterialIndex = terrain }, batch.MaterialIndex));
                continue;
            }

            QueueSurfaceWireframe(batch);

            // **A water surface draws with the Water shader, and only in a view that draws water** (B62) —
            // DF_RENDER_WATER, `MAT_SORT_GROUP_WATERSURFACE`. Its Plain fallback falls through to the white below.
            if (WaterBatch(context, batch))
            {
                // Its passes hand the plain state back, but a surface this view does not draw leaves what was there.
                if (keeping)
                {
                    ResetBlend(context);
                    keeping = false;
                }

                continue;
            }

            // An alpha-tested face leaves alpha alone, but where that takes the depth (B781).
            if (KeepsAlpha(batch.MaterialIndex) != keeping)
            {
                keeping = !keeping;
                context.OMSetBlendState(keeping ? _opaqueColour : default, factor, 0xFFFFFFFF);
            }

            // **The fallback is the chequer for a MISSING texture and plain white for a shader that
            // wants none** (B62). Those look identical from here — both are "the handle is null" —
            // and telling them apart is the whole fix: water drew Valve's broken-content marker on
            // a map the real game renders without one.
            ComPtr<ID3D11ShaderResourceView> absent =
                _untextured.Contains(batch.MaterialIndex) ? _flatWhite : _white;

            // **Says WHY a batch is about to draw as the chequer, once per index** (B62 follow-on).
            // The material inventory reports 1192 of 1193 resolved and the renderer reports 0
            // chequered, and yet pipe elbows and skybox panels draw magenta on cp_fulgur — so the
            // chequer is being reached by a route the counts cannot see. There are only two: a null
            // texture, which the inventory would have named, and an index outside the table, which
            // nothing reports at all. This separates them.
            //
            // Bounded by identity rather than by a count, as every diagnostic here is.
            if (_render.IsEnabled(LogLevel.Debug) &&
                (batch.MaterialIndex < 0 || batch.MaterialIndex >= _textures.Count) &&
                _unindexed.Add(batch.MaterialIndex))
            {
                _render.LogDebug(
                    "{Message}",
                    $"batch names material {batch.MaterialIndex}, outside the table of "
                    + $"{_textures.Count}; it will draw as the missing-material chequer");
            }

            ComPtr<ID3D11ShaderResourceView> still =
                batch.MaterialIndex >= 0 && batch.MaterialIndex < _textures.Count &&
                _textures[batch.MaterialIndex].Handle is not null
                    ? _textures[batch.MaterialIndex]
                    : absent;

            // **The frame is chosen AFTER `SetMaterial`, not before** (B343). `SetMaterial` runs
            // the proxy chain — that is the engine's `OnBind` — and the chain is what writes
            // `$frame`. Selecting the handle first read the previous draw's value, which on a
            // material whose neighbours animate is a frame from somebody else's texture.
            ComPtr<ID3D11ShaderResourceView> texture = still;

            // The second layer, or the first again where a material has only one - so the
            // shader's mix becomes an identity rather than needing a branch.
            ComPtr<ID3D11ShaderResourceView> blend =
                batch.MaterialIndex >= 0 && batch.MaterialIndex < _blendTextures.Count &&
                _blendTextures[batch.MaterialIndex].Handle is not null
                    ? _blendTextures[batch.MaterialIndex]
                    : texture;

            // The detail pattern, or white with the mode set to "none" - the shader skips the
            // combine entirely rather than multiplying by an identity, because several of the modes
            // have no identity to multiply by.
            ComPtr<ID3D11ShaderResourceView> stillDetail =
                batch.MaterialIndex >= 0 && batch.MaterialIndex < _details.Count &&
                _details[batch.MaterialIndex].Handle is not null
                    ? _details[batch.MaterialIndex]
                    : _white;

            SetMaterial(context, batch.MaterialIndex, batch.Category);

            ComPtr<ID3D11ShaderResourceView> bump = BumpOf(batch.MaterialIndex);

            // **After the chain has run, because the chain is what writes the frame** (B343).
            texture = AnimationFrame(batch.MaterialIndex, texture);

            ComPtr<ID3D11ShaderResourceView> detail =
                DetailFrame(batch.MaterialIndex, stillDetail);

            BindTexture(context, 0, texture);
            BindTexture(context, 2, blend);
            BindTexture(context, 3, detail);
            BindTexture(context, 4, bump);
            BindOwnCube(context, batch.MaterialIndex);
            BindBlendModulation(context, batch.MaterialIndex);

            // Set for each run: a `$nocull` one shows both sides, a face whose own material is `Wireframe` draws in its line fill (B808), and
            // a water material's Plain fallback comes with the Water shader's (WaterBatch).
            context.RSSetState(WorldRaster(batch.MaterialIndex));
            DrawCorners(context, batch.VertexCount, batch.FirstVertex);
        }

        context.RSSetState(Raster(_bothSides));

        if (keeping)
        {
            ResetBlend(context);
        }

        DrawQueuedWireframes(context, _worldOutline);
    }

    /// <summary>Sets the view for the frames that follow.</summary>
    /// <param name="device">Device to create the buffer on, the first time.</param>
    /// <param name="context">Context to upload through.</param>
    /// <param name="matrix">Sixteen floats, row major, from <c>ViewCamera.Matrix</c>.</param>
    /// <param name="surfaceColours">Whether to draw flat category colours instead of textures.</param>
    /// <param name="specular">
    /// Valve's <c>mat_specular</c>. Off, the bind drops the reflection of each material whose params pass undefines its
    /// envmap under it, not every reflection (B720 part 5, <see cref="MapEnvmapShading.UndefinedWithoutSpecular"/>).
    /// </param>
    /// <param name="fullbright">
    /// Which of Valve's <c>mat_fullbright</c> substitutions to apply; see <see cref="Fullbright"/>
    /// for why there are three of them rather than two.
    /// </param>
    /// <param name="debug">
    /// Valve's per-surface debug visualisations — <c>mat_drawflat</c>, <c>mat_luxels</c> and
    /// <c>mat_normalmaps</c>. Packed into one shader register, as Valve packs its own.
    /// </param>
    /// <param name="phong">
    /// Valve's <c>mat_phong</c>, default 1 — whether materials declaring <c>$phong</c> get their
    /// specular highlight at all. The same kind of switch as <paramref name="specular"/>: a
    /// material feature turned off wholesale, not a debug visualisation.
    /// </param>
    /// <param name="fog">
    /// The fog this view draws through, or null for <c>MATERIAL_FOG_NONE</c> — the world's from the
    /// local player's controller, or the 3D skybox's own (B139).
    /// </param>
    /// <param name="fogDistanceScale">
    /// What fog distances are multiplied by: one, or <c>1 / m_skybox3d.scale</c> for the sky view.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="matrix"/> is not sixteen floats.</exception>
    /// <remarks>
    /// **This is what a resize costs now.** The geometry is uploaded in world coordinates and never
    /// moves; changing the view rewrites one 64-byte buffer. Before this, the projection was baked
    /// into every vertex, so a new viewport meant rebuilding 2.9 million of them - 0.33 seconds,
    /// and the reason the free camera and per-player views could not exist.
    /// </remarks>
    public void SetCamera(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        float[] matrix,
        bool surfaceColours = false,
        bool specular = true,
        Fullbright fullbright = Fullbright.Off,
        DebugModes debug = default,
        bool phong = true,
        Tf2DemoSalvage.Core.Scene.SceneFog? fog = null,
        float fogDistanceScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        if (matrix.Length != 16)
        {
            throw new ArgumentException("A camera matrix is sixteen floats.", nameof(matrix));
        }

        _cameraSwitches = (surfaceColours, specular, fullbright, debug, phong);

        if (_camera.Handle is null)
        {
            BufferDesc description = new()
            {
                ByteWidth = sizeof(float) * CameraConstants,
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.ConstantBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            ComPtr<ID3D11Buffer> buffer = default;

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref buffer));

            _camera = buffer;
        }

        // **Recovered rather than passed.** The matrix determines where the camera is, so asking
        // every caller for it as well would be two sources for one fact — and one of the two camera
        // types does not hold a position to give. A degenerate projection has no eye; the zero
        // below leaves reflections at map centre, which is why EyePosition returns null rather than
        // guessing and the shader is told there is no cubemap in that case.
        (float X, float Y, float Z)? found = EyePosition.From(matrix);
        (float X, float Y, float Z) eye = found ?? (0f, 0f, 0f);
        _eye = found;
        float hasEye = found is null ? 0f : 1f;

        // The matrix, then a float4 whose first component is the category-view switch, then the
        // eye. Constant buffers are sized in whole sixteen-byte registers, so the padding is not
        // optional.
        float[] contents =
        [
            .. matrix,
            surfaceColours ? 1f : 0f,

            // **`mat_phong`, which took the slot the height cut left** (B213 reserved it, B170 used
            // it). It sits beside `mat_fullbright` because it is the same kind of switch — a material
            // feature turned off wholesale, not a debug view.
            phong ? 1f : 0f,

            // **Reserved, written zero** (B720 part 5): `mat_specular` was here and the pixel shader no longer reads it;
            // the bind decides per material (`SetMaterial`). Written rather than skipped, as padding must be.
            0f,
            (float)fullbright,
            eye.X, eye.Y, eye.Z, hasEye,
            debug.DrawFlat ? 1f : 0f,
            debug.Luxels ? 1f : 0f,
            debug.NormalMaps ? 1f : 0f,
            debug.BumpBasis ? 1f : 0f,

            // debugModes2: mat_showlowresimage, then three spare components. Written even when off
            // for the reason the comment below gives — the tail of a mapped buffer holds whatever
            // the last frame put there, so a component that is sometimes not written is a mode that
            // sometimes turns itself on.
            debug.ShowLowResImage ? 1f : 0f,
            LinearLightScale,

            // `r_lightmap_bicubic` (B679): `LightMapSample`'s bicubic branch for every lightmap read.
            BicubicLightmap ? 1f : 0f,
            0f,

            // fogColour and fogParams (B139); all zero, fog off, when there is none.
            .. FogConstants.For(fog, fogDistanceScale),
        ];

        // Kept whole: `SetToneMappingScaleLinear` rewrites the buffer with only the scale changed (B636).
        contents.CopyTo(_cameraContents, 0);
        UploadCamera(context);
    }

    /// <summary>Sends <see cref="_cameraContents"/> into the camera buffer, whole: a discard map keeps nothing.</summary>
    private void UploadCamera(ComPtr<ID3D11DeviceContext> context)
    {
        MappedSubresource mapped = default;

        SubmitCounters.Upload();
        SilkMarshal.ThrowHResult(
            context.Map(_camera, 0, Map.WriteDiscard, 0, ref mapped));

        fixed (float* source = _cameraContents)
        {
            // **Sized from the array, not from a literal.** This was a hardcoded twenty and the
            // buffer has now grown by a float4 — the same edit that gets forgotten and leaves the
            // tail holding whatever the previous frame wrote.
            System.Buffer.MemoryCopy(
                source,
                mapped.PData,
                sizeof(float) * CameraConstants,
                sizeof(float) * _cameraContents.Length);
        }

        context.Unmap(_camera, 0);
    }

    /// <summary>
    /// <c>SetToneMappingScaleLinear</c>: sets <see cref="LinearLightScale"/> AND writes it into the camera constants now,
    /// for whatever draws next (B636).
    /// </summary>
    /// <param name="context">The context the constants are written on.</param>
    /// <param name="scale">The scale.</param>
    /// <remarks>
    /// **Valve's is a shader constant written when it is called** (shaderapidx9.dll 0x180023be0, B514), not part of the
    /// view. Setting only the property left the constants at the last <see cref="SetCamera"/>'s scale, so a frame that
    /// sent no camera after it drew the world at the previous upload's: 1 after the HUD's reset, or the last frame's.
    /// Before any camera there are no constants, and the first <see cref="SetCamera"/> reads the property.
    /// </remarks>
    public void SetToneMappingScaleLinear(ComPtr<ID3D11DeviceContext> context, float scale)
    {
        LinearLightScale = scale;

        if (_camera.Handle is null)
        {
            return;
        }

        // The array mirrors the last full upload, so an unchanged scale is already on the GPU: no second discard map.
        if (BitConverter.SingleToInt32Bits(_cameraContents[LinearLightScaleSlot]) == BitConverter.SingleToInt32Bits(scale))
        {
            return;
        }

        _cameraContents[LinearLightScaleSlot] = scale;
        UploadCamera(context);
    }

    /// <summary>
    /// The scale the camera constants last carried to the GPU (B243: the value the shaders read, not the property). Before
    /// any camera there are no constants, and the first <see cref="SetCamera"/> reads the property, so that is the answer.
    /// </summary>
    public float UploadedLinearLightScale => _camera.Handle is null ? LinearLightScale : _cameraContents[LinearLightScaleSlot];

    /// <summary>The per-material constants a material without a detail texture gets.</summary>
    /// <remarks>
    /// Mode -1, which is the value the shader tests to skip the combine entirely. The tint is white
    /// so that a stale sample can never darken anything even if the mode were somehow read.
    /// </remarks>
    /// <remarks>
    /// **The tail is not padding and cannot be zeroed.** After the detail, tint, bump and
    /// self-illum groups come the two texture transforms, the modulation colour and the combine
    /// mode — and each has a non-zero resting value. Identity rows are (1,0,0,0) and (0,1,0,0);
    /// zeroing them sends every coordinate to the texture's first texel, and zeroing the modulation
    /// multiplies every surface by black.
    /// </remarks>
    /// <summary>The material constant buffer's resting values, and its size.</summary>
    /// <remarks>
    /// Exposed so a test can hold this against the shader's own declaration. The two fell out of
    /// step once and nothing noticed, because the mismatch produced a correct picture on this
    /// driver.
    /// </remarks>
    internal static IReadOnlyList<float> MaterialRestingValues => NoDetail;

    /// <summary>The shader source, so a test can read what the pipeline actually declares.</summary>
    internal static string ShaderSourceText => ShaderText;

    /// <summary>The shader source as compiled, after its placeholders are written.</summary>
    internal static string CompiledShaderSourceText => ShaderSource;

    private static readonly float[] NoDetail =
    [
        0f, 0f, -1f, 0f,
        1f, 1f, 1f, 1f,
        0f, 0f, 0f, 0f,
        1f, 1f, 1f, 0f,

        // baseTransform0, baseTransform1, secondTransform0, secondTransform1: identity.
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,

        // modulation: white, opaque.
        1f, 1f, 1f, 1f,

        // combine: mixed by vertex alpha rather than multiplied.
        0f, 0f, 0f, 0f,

        // **envmapTint and envmapControl, and their absence here was a real defect.** This array
        // sizes the constant buffer (see EnsureMaterialBuffer), whose comment claims it cannot
        // disagree with the shader because "NoDetail is that struct". It disagreed: the shader's
        // Material block grew two float4s when $envmap landed and this did not, so the buffer was
        // created 160 bytes wide while the shader declared 192 and SetMaterial copied 192 into it.
        //
        // An out-of-bounds write into a mapped constant buffer and an out-of-bounds read by the
        // shader, and it WORKED — reflections drew and their pixels measured correctly — because
        // this driver tolerated it. Nothing in the suite could see it; the symptom on a stricter
        // driver is reflections silently vanishing, because a read past a constant buffer returns
        // zero and `hasEnvmap` is in the part that fell off.
        //
        // Resting values, which are not all zero and that is the point: white tint, contrast 0,
        // saturation 1, no mask, no cubemap, and Fresnel 1 — which means NO falloff, the engine's
        // own default.
        1f, 1f, 1f, 0f,
        1f, 0f, 0f, 1f,

        // phongControl: exponent 5 (the declared default), boost 1, no phong, mask from the bump.
        // phongFresnel: [0 0.5 1] ENCODED, which is (1, 0.5, 1) and not the triple itself.
        // phongTint: white.
        5f, 1f, 0f, 0f,

        // phongFresnel: the encoded [0 0.5 1], and w = 0 for "no light warp".
        1f, 0.5f, 1f, 0f,

        // phongTint: white, and w = 0 for "no $selfillummask" — which means the base map's alpha
        // decides which parts light themselves, the engine's own fallback (B327).
        1f, 1f, 1f, 0f,

        // rimControl: exponent 4 (its own declared default, not phong's 5), boost 1, no rim.
        4f, 1f, 0f, 0f,

        // categoryColour: white, and w = 0 for "no category was supplied" (B219). Always written
        // rather than skipped, and this array must stay the same length as the shader's struct —
        // the comment above records what happened the last time it did not.
        1f, 1f, 1f, 0f,

        // tintControl: no `$blendtintbybasealpha`, so the modulation multiplies across the whole
        // surface — the branch every material but TF2's tintable items takes (B331).
        0f, 0f, 0f, 0f,

        // selfIllumFresnel: the declared 0, 1, 1, and w = 0 for no `$selfillumfresnel` (B991).
        0f, 1f, 1f, 0f,

        // opaqueDraw: written per draw (B781).
        0f, 0f, 0f, 0f,
    ];

    /// <summary>The model matrix for geometry already in world space.</summary>
    private static readonly float[] Identity =
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];

    /// <summary>Sets the transform applied to the vertices before the camera sees them.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="matrix">Sixteen floats, row major.</param>
    /// <param name="light">The ambient cube lighting this model, or null to leave it unlit.</param>
    /// <param name="blend">How far toward the next baked animation frame, from nought to one.</param>
    /// <param name="sun">The sun reaching this model, or null when it stands in shade.</param>
    /// <param name="bones">How many bones skin this draw, or zero for a baked model.</param>
    /// <param name="locals">
    /// The direct lights near this model, at most four. Null or empty where none reach it, which
    /// the shader reads as "no lamp" rather than as a black one at the origin.
    /// </param>
    /// <param name="staticLight">A colour mesh is bound: the whole static light, ADDED to the cube and lamps when there is a cube (B424).</param>
    /// <exception cref="ArgumentException"><paramref name="matrix"/> is not sixteen floats.</exception>
    /// <remarks>
    /// **Valve's arrangement, and the reason it matters here.**
    /// <c>IMaterialSystem::LoadBoneMatrix</c> hands bone matrices to the shader as constants and
    /// the GPU transforms model-space vertices — which is how the engine draws a great many
    /// animated models without noticing. Rebuilding vertices on the processor each frame is
    /// precisely what that path avoids, and a viewer that did it would feel slow where TF2 does
    /// not.
    ///
    /// A rigid entity is the one-bone case. Skinning adds more matrices and a weight per vertex;
    /// this arrangement does not change.
    /// </remarks>
    public void SetModel(
        ComPtr<ID3D11DeviceContext> context,
        float[] matrix,
        AmbientCube? light = null,
        SunLight? sun = null,
        float blend = 0f,
        int bones = 0,
        IReadOnlyList<LocalLight>? locals = null,
        bool staticLight = false)
    {
        ArgumentNullException.ThrowIfNull(matrix);

        if (matrix.Length != 16)
        {
            throw new ArgumentException("A model matrix is sixteen floats.", nameof(matrix));
        }

        SubmitSpans.Restart();
        EnsureModelBuffer(context);

        // **Written straight into the mapped buffer, because the engine does not build a managed
        // array per draw** (the outside audit's finding 3). This staged through a fresh
        // `new float[ModelConstants]` every call — one allocation per model per frame, in the
        // inner draw loop — and then memcpy'd the lot; Valve locks the constant buffer and writes
        // into it. WriteDiscard memory arrives UNDEFINED, so the clear below is load-bearing: the
        // layout relies on unwritten slots reading as zero — the cube's "is this real" flag, the
        // sun's, and every lamp slot past what was supplied.
        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_model, 0, Map.WriteDiscard, 0, ref mapped));

        Span<float> contents = new(mapped.PData, ModelConstants);

        contents.Clear();

        matrix.AsSpan(0, 16).CopyTo(contents);

        if (light is { } cube)
        {
            WriteFace(contents, 16, cube.PositiveX);
            WriteFace(contents, 20, cube.NegativeX);
            WriteFace(contents, 24, cube.PositiveY);
            WriteFace(contents, 28, cube.NegativeY);
            WriteFace(contents, 32, cube.PositiveZ);
            WriteFace(contents, 36, cube.NegativeZ);

            contents[19] = 1f;
        }

        // ambientCube[1].w: a colour mesh is bound — the whole static light, and with a cube ADDED to it and the lamps,
        // the studio render's static-plus-dynamic mode, `param_8 + 0x40` in `engine.dll` `0x1800f1bd0` (B424).
        contents[23] = staticLight ? 1f : 0f;

        // The sun follows the cube: colour and "is it reaching this model", then the direction it
        // travels. Left at zero when the map has no sun or this model stands in shade, which the
        // shader reads as "no direct light" rather than as black.
        if (sun is { } direct)
        {
            contents[40] = direct.Red;
            contents[41] = direct.Green;
            contents[42] = direct.Blue;
            contents[43] = 1f;
            contents[44] = direct.DirectionX;
            contents[45] = direct.DirectionY;
            contents[46] = direct.DirectionZ;
        }

        // How far between this baked frame and the next, clamped because a cycle interpolated
        // between packets can overshoot and a blend past one extrapolates rather than smooths.
        contents[48] = Math.Clamp(blend, 0f, 1f);

        // How many bones skin this draw, or zero for a baked model. The shader reads this as the
        // switch between the two paths, so leaving it stale would skin a health pack by whatever
        // skeleton was last uploaded.
        contents[52] = bones;

        // **The lamps near this model.** Written into three parallel float4 arrays because that is
        // what the constant buffer holds; the slot's own w flag says whether it is live, and every
        // slot past what was supplied stays zero, which reads as "no light" rather than as a black
        // one at the origin.
        //
        // 56 is where the fixed part ends: sixteen for the matrix, twenty-four for the cube, and
        // four each for the sun, its direction, the frame blend and the skinning switch.
        WriteLocalLights(contents, locals);

        // Every bind, after the clear: the directional lights' place (B721).
        contents[LightingOriginSlot] = _lightingOrigin.X;
        contents[LightingOriginSlot + 1] = _lightingOrigin.Y;
        contents[LightingOriginSlot + 2] = _lightingOrigin.Z;

        context.Unmap(_model, 0);

        // **Both stages, because both read it now.** The vertex shader takes the matrix and the
        // pixel shader takes the ambient cube. This was bound to the vertex stage alone, with a
        // comment saying the pixel shader had no use for it - true when the buffer held only a
        // matrix, and false the moment lighting arrived.
        //
        // The failure is silent in the worst way: D3D hands the pixel shader zeros, so the cube's
        // "is this real" flag reads false and every model draws exactly as it did before. Two
        // captures of the same view came back byte for byte identical, which is the only reason
        // it was noticed. The camera buffer made this same mistake once and cost a session.
        context.VSSetConstantBuffers(2, 1, ref _model);
        context.PSSetConstantBuffers(2, 1, ref _model);
        SubmitSpans.Lap(SubmitSpan.ModelConstants, sizeof(float) * ModelConstants);
    }

    /// <summary>Where the lamp arrays start in the model constants.</summary>
    public const int LocalLightBase = 56;

    /// <summary>The lamps' slots in the model constants, cleared beforehand.</summary>
    /// <param name="contents">The model constants.</param>
    /// <param name="locals">The lamps, in the engine's slot order (B170), or null.</param>
    /// <remarks>
    /// A directional lamp — a model panel's second directional light — carries `color.w = 1`, Valve's type code
    /// (`VertexAttenInternal`, `CosineTermInternal`, common_vs_fxc.h:806, :817), in its position's w; its position is
    /// `m_Direction * 2.0e6` (lightdesc.cpp:41-42).
    /// </remarks>
    public static void WriteLocalLights(Span<float> contents, IReadOnlyList<LocalLight>? locals)
    {
        if (locals is { Count: > 0 })
        {
            int lamps = Math.Min(locals.Count, LocalLightSlots);

            // **Valve's `nNumLights`, in a spare channel.** The shader nests its ifs on this rather
            // than testing a flag per light, so it is what decides whether a slot is read at all —
            // and writing it AFTER the slots would be the kind of ordering nobody can see. Written
            // first, deliberately.
            contents[LocalLightBase + (LocalLightSlots * 8) + 3] = lamps;

            for (int slot = 0; slot < lamps; slot++)
            {
                LocalLight lamp = locals[slot];

                int position = LocalLightBase + (slot * 4);
                int colour = LocalLightBase + (LocalLightSlots * 4) + (slot * 4);
                int falloff = LocalLightBase + (LocalLightSlots * 8) + (slot * 4);

                contents[position] = lamp.X;
                contents[position + 1] = lamp.Y;
                contents[position + 2] = lamp.Z;

                contents[colour] = lamp.Red;
                contents[colour + 1] = lamp.Green;
                contents[colour + 2] = lamp.Blue;

                contents[falloff] = lamp.Constant;
                contents[falloff + 1] = lamp.Linear;
                contents[falloff + 2] = lamp.Quadratic;

                if (lamp.Spot)
                {
                    int direction = LocalLightBase + (LocalLightSlots * 12) + (slot * 4);
                    int spot = LocalLightBase + (LocalLightSlots * 16) + (slot * 4);
                    float spread = lamp.SpotInner - lamp.SpotOuter;

                    contents[direction] = lamp.Direction.X;
                    contents[direction + 1] = lamp.Direction.Y;
                    contents[direction + 2] = lamp.Direction.Z;
                    contents[direction + 3] = 1f;

                    // **An exponent of 0 goes up as 1.** Both Valve CPU paths that could be read skip the
                    // power for 0 as for 1 (`engine.dll` 0x1800efbf0, `studiorender.dll` 0x180021b20); what
                    // shaderapi uploads for it was not found, and `pow( x, 0 )` would light the whole
                    // outside of the cone. 137 of 45,586 spotlights on the installed maps carry 0.
                    contents[spot] = lamp.SpotExponent == 0f ? 1f : lamp.SpotExponent;
                    contents[spot + 2] = lamp.SpotOuter;

                    // `LightDesc_t::RecalculateDerivedValues` (lightdesc.cpp:25): a hard edge rather than
                    // a division by nothing.
                    contents[spot + 3] = spread > 1.0e-10f ? 1f / spread : 1f;
                }
                else if (lamp.Directional)
                {
                    int direction = LocalLightBase + (LocalLightSlots * 12) + (slot * 4);

                    contents[position] = lamp.Direction.X * 2.0e6f;
                    contents[position + 1] = lamp.Direction.Y * 2.0e6f;
                    contents[position + 2] = lamp.Direction.Z * 2.0e6f;
                    contents[position + 3] = 1f;
                    contents[direction] = lamp.Direction.X;
                    contents[direction + 1] = lamp.Direction.Y;
                    contents[direction + 2] = lamp.Direction.Z;
                }
            }
        }
    }

    /// <summary>Floats in the model constant buffer: a matrix, six cube faces, the sun, four lamps.</summary>
    /// <remarks>
    /// **This number and the <c>cbuffer Model</c> above must agree, and nothing at runtime can
    /// check it.** A buffer smaller than the declared struct leaves D3D reading past it; larger
    /// and the tail is ignored. `ModelConstantsMatchTheShader` counts the float4s in the HLSL and
    /// asserts they come to this, which is a generated denominator rather than a number somebody
    /// remembers to update — the same instrument the material buffer needed after a replace-all
    /// grew two of three arrays and turned the scene into a strobe.
    /// </remarks>
    private const int ModelConstants =
        16 + (6 * 4) + 4 + 4 + 4 + 4 + (LocalLightSlots * 4 * 5) + 4;

    /// <summary>Where <c>lightingOrigin</c> sits in the model constants: after the lamp arrays (B721).</summary>
    private const int LightingOriginSlot = LocalLightBase + (LocalLightSlots * 4 * 5);

    /// <summary>
    /// The lighting origin the next <see cref="SetModel"/> sends, the shader API's <c>SetLightingOrigin</c> state
    /// (<c>shaderapidx9.dll</c> <c>this+0x12e0</c>, B721): set per model draw and reset by nothing, so a model's decals, drawn
    /// after it, inherit it as they do in the engine. (0,0,0) until a model sets one.
    /// </summary>
    private (float X, float Y, float Z) _lightingOrigin;

    /// <summary>How many local lights a model draw carries, matching the engine's four.</summary>
    private const int LocalLightSlots = 4;

    /// <summary>Floats in the camera buffer: the matrix, the view switches, and the eye.</summary>
    /// <remarks>
    /// **Named rather than written twice**, because it appears in the buffer's size and in the copy
    /// that fills it, and those two disagreeing is the exact failure the material buffer already
    /// hit: a short copy leaves the tail holding whatever was there before, which reads as one
    /// frame borrowing the previous one's state rather than as an error.
    /// </remarks>
    /// <summary>Floats in the camera buffer: the matrix, the view switches, the eye, the debug modes.</summary>
    /// <remarks>
    /// **Kept as arithmetic rather than a literal**, because the shader's struct and this number
    /// have to agree and a mismatch is not an error — D3D hands the shader zeros past the end of a
    /// short buffer, so a mode simply never turns on. That has happened here once already: the
    /// buffer was two float4s shorter than the shader (d561b14) and the constants it should have
    /// carried read as off.
    ///
    /// **Seven float4s, against Valve's budget of twelve for an entire shader.** `common_vs_fxc.h`
    /// reserves c0–c37 for the engine — fog, the view and model matrices, the ambient cube at
    /// c21–c26, four lights at c27–c36, the modulation colour at c37 — and gives the shader
    /// `SHADER_SPECIFIC_CONST_0..9` at c38–c47, with c14 and c15 borrowed for two more.
    ///
    /// That is the ceiling to design against, and it implies the shape as well as the size: Valve
    /// fits a whole shader's parameters into twelve registers by PACKING several values into the
    /// components of one, which is what `bump` and `envmapControl` below already do. So a new debug
    /// mode takes a component of the existing word rather than a register of its own — a register
    /// per feature would run out at a dozen features, and Valve never needed to.
    /// </remarks>
    // The last two float4s are fog's, which Valve keeps in the engine's own registers rather than
    // the shader's twelve (B139).
    private const int CameraConstants = 16 + 4 + 4 + 4 + 4 + 4 + 4;

    /// <summary>
    /// Valve's <c>r_lightmap_bicubic</c>, the dynamic combo `BICUBIC_LIGHTMAP` (`lightmappedgeneric_dx9_helper.cpp:932`): read at the next
    /// <see cref="SetCamera"/>, into <c>debugModes2.z</c> (B679). What it starts at is the settings' (B1084).
    /// </summary>
    public bool BicubicLightmap { get; set; }

    /// <summary>Valve's <c>mat_filterlightmaps</c>, 1 by default: a lightmap page's two filters, linear, or nearest at 0 (`materialsystem.dll` `0x180027e40`, B1084).</summary>
    public bool FilterLightmaps { get; set; } = true;

    /// <summary>Where <c>LINEAR_LIGHT_SCALE</c> sits in the camera constants: <c>debugModes2.y</c>, after the matrix and three float4s.</summary>
    private const int LinearLightScaleSlot = 16 + 4 + 4 + 4 + 1;

    /// <summary>The camera constants as last sent, zero before any camera (B636).</summary>
    private readonly float[] _cameraContents = new float[CameraConstants];

    /// <summary>Floats in the bone buffer: three rows of four per bone.</summary>
    private const int BoneConstants = MaxBones * 3 * 4;

    /// <summary>Lays vertices out for the input layout.</summary>
    /// <remarks>
    /// **One writer, because there were two and they drifted.** The world buffer and the model
    /// buffer each had their own copy of this loop, and adding the next-frame fields to the vertex
    /// updated the stride and neither loop — so every vertex was written fifteen floats into a
    /// twenty-one float layout and the whole map sheared. Caught by the offscreen render tests
    /// rather than by anything reading this code.
    ///
    /// The order here IS the input layout above; the two are one decision written twice, and this
    /// is the half that can be checked by counting.
    /// </remarks>
    internal static float[] Pack(IReadOnlyList<WorldVertex> vertices)
    {
        float[] data = new float[vertices.Count * (VertexStride / sizeof(float))];
        PackInto(vertices, data);
        return data;
    }

    /// <summary>The same layout written into memory the caller owns — a mapped buffer, so a per-frame pass allocates nothing.</summary>
    /// <param name="vertices">The vertices.</param>
    /// <param name="data">At least <c>Count × stride</c> floats.</param>
    /// <remarks>
    /// **Indexed, not <c>foreach</c>**: enumerating an <see cref="IReadOnlyList{T}"/> boxes its enumerator. The shot decals
    /// packed a new array every frame and copied it: 161 MB of large-object <c>float[]</c> per 20 s of f12 (finding 80).
    /// </remarks>
    internal static void PackInto(IReadOnlyList<WorldVertex> vertices, Span<float> data)
    {
        int at = 0;

        for (int index = 0; index < vertices.Count; index++)
        {
            WorldVertex vertex = vertices[index];
            data[at++] = vertex.X;
            data[at++] = vertex.Y;
            data[at++] = vertex.Depth;
            data[at++] = vertex.U;
            data[at++] = vertex.V;
            data[at++] = vertex.LightU;
            data[at++] = vertex.LightV;
            data[at++] = vertex.Alpha;
            data[at++] = vertex.Red;
            data[at++] = vertex.Green;
            data[at++] = vertex.Blue;
            data[at++] = vertex.LightStep;
            data[at++] = vertex.NormalX;
            data[at++] = vertex.NormalY;
            data[at++] = vertex.NormalZ;
            data[at++] = vertex.NextX;
            data[at++] = vertex.NextY;
            data[at++] = vertex.NextZ;
            data[at++] = vertex.NextNormalX;
            data[at++] = vertex.NextNormalY;
            data[at++] = vertex.NextNormalZ;
            data[at++] = vertex.BoneA;
            data[at++] = vertex.BoneB;
            data[at++] = vertex.BoneC;
            data[at++] = vertex.WeightA;
            data[at++] = vertex.WeightB;
            data[at++] = vertex.WeightC;
            data[at++] = vertex.TangentX;
            data[at++] = vertex.TangentY;
            data[at++] = vertex.TangentZ;
            data[at++] = vertex.TangentW;
        }
    }

    /// <summary>Writes one cube face, leaving its w alone.</summary>
    private static void WriteFace(Span<float> into, int at, (float Red, float Green, float Blue) face)
    {
        into[at] = face.Red;
        into[at + 1] = face.Green;
        into[at + 2] = face.Blue;
    }

    private void EnsureModelBuffer(ComPtr<ID3D11DeviceContext> context)
    {
        if (_model.Handle is not null)
        {
            return;
        }

        ComPtr<ID3D11Device> device = default;

        context.GetDevice(ref device);

        BufferDesc description = new()
        {
            ByteWidth = sizeof(float) * ModelConstants,
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };

        ComPtr<ID3D11Buffer> buffer = default;

        SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref buffer));

        _model = buffer;
        device.Dispose();
    }

    /// <summary>Uploads the bone matrices for one skinned model.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="matrices">Row-major 3x4 matrices, twelve floats each, one per bone.</param>
    /// <exception cref="ArgumentNullException"><paramref name="matrices"/> is null.</exception>
    /// <remarks>
    /// **This is the per-draw cost that baking avoids and skinning accepts.** A prop's frames are
    /// baked once and drawn by picking a vertex range; a player has too many animations for that,
    /// so its pose arrives as matrices instead. Roughly ninety bones is 4.3 kilobytes a draw,
    /// against the alternative of gigabytes of baked geometry.
    ///
    /// Bones past the buffer's room are dropped rather than allowed to overrun it. A model with
    /// more bones than this draws by the ones that fit, which is visibly wrong at an extremity and
    /// far better than a corrupt constant buffer - and TF2's models are well inside it.
    /// </remarks>
    public void SetBones(ComPtr<ID3D11DeviceContext> context, IReadOnlyList<float[]> matrices)
    {
        ArgumentNullException.ThrowIfNull(matrices);

        SubmitSpans.Restart();
        EnsureBoneBuffer(context);

        if (_bones.Handle is null)
        {
            return;
        }

        // **Straight into the mapped buffer** (the outside audit's finding 3). This staged through
        // `new float[BoneConstants]` — 1,536 floats, about six kilobytes, allocated once per
        // SKINNED draw — where the engine locks and writes. The clear is load-bearing twice over:
        // WriteDiscard memory is undefined, a model's unused bone slots must not carry the
        // previous model's skeleton, and the short-matrix `continue` below has always meant "this
        // slot stays zero".
        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_bones, 0, Map.WriteDiscard, 0, ref mapped));

        Span<float> contents = new(mapped.PData, BoneConstants);

        contents.Clear();

        for (int bone = 0; bone < matrices.Count && bone < MaxBones; bone++)
        {
            float[] matrix = matrices[bone];

            if (matrix.Length < 12)
            {
                continue;
            }

            matrix.AsSpan(0, 12).CopyTo(contents.Slice(bone * 12, 12));
        }

        context.Unmap(_bones, 0);
        context.VSSetConstantBuffers(3, 1, ref _bones);
        SubmitSpans.Lap(SubmitSpan.Bones, sizeof(float) * BoneConstants);
    }

    private void EnsureBoneBuffer(ComPtr<ID3D11DeviceContext> context)
    {
        if (_bones.Handle is not null)
        {
            return;
        }

        ComPtr<ID3D11Device> device = default;

        context.GetDevice(ref device);

        BufferDesc description = new()
        {
            ByteWidth = sizeof(float) * BoneConstants,
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };

        ComPtr<ID3D11Buffer> buffer = default;

        SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref buffer));

        _bones = buffer;
        device.Dispose();
    }

    private void EnsureMaterialBuffer(ComPtr<ID3D11DeviceContext> context)
    {
        if (_material.Handle is not null)
        {
            return;
        }

        ComPtr<ID3D11Device> device = default;

        context.GetDevice(ref device);

        BufferDesc description = new()
        {
            // **Sized from the resting values, so the buffer and the shader cannot disagree** —
            // which is what this comment claimed while they disagreed by two float4s for as long
            // as $envmap has existed. NoDetail did not grow with the shader's Material block, so
            // the buffer was 160 bytes against a declared 192 and SetMaterial wrote past the end.
            // It drew correctly, because the driver tolerated it.
            //
            // The invariant is now CHECKED rather than asserted in prose:
            // `MaterialBufferTests` counts the float4s in the shader source and compares. A comment
            // stating an invariant is not an invariant.
            ByteWidth = (uint)(sizeof(float) * NoDetail.Length),
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };

        ComPtr<ID3D11Buffer> buffer = default;

        SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref buffer));

        _material = buffer;
        device.Dispose();
    }

    /// <summary>Uploads one material's detail constants before its draw.</summary>
    /// <remarks>
    /// **Bound to the pixel stage only**, because only the pixel shader reads it - unlike the camera
    /// buffer, which both stages read and which spent a session bound to one of them.
    /// </remarks>
    /// <summary>Where each proxy-writable value sits in the material constant buffer.</summary>
    /// <remarks>
    /// Named rather than written as literals at the write sites, because these are offsets into an
    /// array whose layout is declared somewhere else entirely — the <c>cbuffer Material</c> in the
    /// shader — and a silent disagreement between the two is a material borrowing another's scroll.
    /// </remarks>
    private const int SelfIllumTintRed = 12;
    private const int CubeReadingSlot = 15;

    /// <summary>How a shader but EyeRefract reads a cube, <c>selfIllumTint.w</c> (B993).</summary>
    /// <param name="isByte">Whether the cube is 8-bit (<see cref="IsByteCube"/>).</param>
    /// <param name="hdr">The map's HDR type.</param>
    /// <returns>0 for the texel as it is, 1 for the sRGB curve, 2 for 16 times the texel.</returns>
    /// <remarks>
    /// `EnableSRGBRead` on the cube's sampler is for `HDR_TYPE_NONE` alone (`skin_dx9_helper.cpp:350-353`,
    /// `vertexlitgeneric_dx9_helper.cpp:589-592`, `lightmappedgeneric_dx9_helper.cpp:443-446`), and `ENV_MAP_SCALE` is 16 in integer
    /// HDR (finding 76). So an 8-bit `.hdr` file holds light over 16, and a cube with no `.hdr` file draws far too bright there: TF2
    /// loads it unconverted, warning "This really should have a HDR version" (materialsystem.dll `0x18003acf0`).
    /// </remarks>
    internal static float CubeReading(bool isByte, Content.Bsp.HdrType hdr)
    {
        if (!isByte)
        {
            return 0f;
        }

        return hdr switch
        {
            Content.Bsp.HdrType.None => 1f,
            Content.Bsp.HdrType.IntegerHdr => 2f,
            _ => 0f,
        };
    }
    private const int BaseTransformRow0 = 16;
    private const int BaseTransformRow1 = 20;
    private const int SecondTransformRow0 = 24;
    private const int SecondTransformRow1 = 28;
    private const int ModulationRed = 32;

    /// <summary>Where <c>categoryColour</c> starts, in floats from the struct's front.</summary>
    /// <remarks>
    /// **Named because addressing it from the END of the array was wrong the moment the struct
    /// grew** (B331). It was written as `contents.Length - 4` while `categoryColour` happened to be
    /// the last float4; appending `tintControl` after it sent the per-batch category colour into the
    /// tint controls, whose x is read as `$blendtintbybasealpha` — so every reflective model took
    /// the tint branch against a garbage mask and drew pure white.
    ///
    /// Seventeenth float4 of eighteen, counted from the shader's own struct: four uninterpreted,
    /// four transform rows, modulation, combine, two envmap, three phong, rim, category, tint.
    /// </remarks>
    private const int CategoryColourRed = SelfIllumFresnelMin - 8;
    private const int ModulationAlpha = 35;
    private const int PhongTintRed = 56;

    /// <summary>Where <c>selfIllumFresnel</c> starts: min, max, exponent (B991).</summary>
    private const int SelfIllumFresnelMin = 72;

    /// <summary>Where <c>opaqueDraw</c>, the struct's last float4, starts (B781).</summary>
    private const int OpaqueDrawSlot = SelfIllumFresnelMin + 4;

    /// <summary>Runs a material's proxies for the current playback time.</summary>
    /// <param name="contents">The material's constants, already copied.</param>
    /// <param name="proxies">What the VMT declared, in declaration order.</param>
    /// <param name="materialIndex">
    /// Which material, so a proxy can read the material's own variables — <c>$colortint_base</c> and
    /// the <c>$color</c> factor — rather than only the constants (B330).
    /// </param>
    /// <param name="paint">
    /// The colour the ENTITY being drawn is painted, or null for an unpainted one. TF2's
    /// <c>ItemTintColor</c> is a per-entity proxy, which is why it arrives at the bind rather than
    /// being folded into the material at load.
    /// </param>
    /// <param name="burn">
    /// How alight the entity is, 0 to 1, for TF2's <c>BurnLevel</c> proxy (B336). Per entity for
    /// the same reason the paint is.
    /// </param>
    /// <param name="urine">
    /// The jarate multiplier for this entity, for <c>YellowLevel</c> (B336). White where nobody is
    /// hit, which is a multiply by one.
    /// </param>
    /// <param name="glow">The crit, hype or buff multiplier for this entity, for <c>ModelGlowColor</c> (B903); white for none.</param>
    /// <param name="conditions">What <c>InvulnLevel</c> and <c>ShieldFalloff</c> write for this entity (B991); null for both at 1.</param>
    /// <remarks>
    /// **In order, because last wins.** Two proxies writing the same variable is legal and the
    /// engine resolves it by running them in the order the file lists them.
    ///
    /// **Only the time-driven ones.** A proxy reading entity state — team colour, health, a
    /// player's item — needs the entity, which this layer does not have. An unrecognised proxy is
    /// skipped rather than guessed at, which leaves the material at its resting value: the same
    /// picture as before proxies existed, rather than a wrong one.
    /// </remarks>
    private void ApplyProxies(
        float[] contents,
        IReadOnlyList<MaterialProxy> proxies,
        int materialIndex,
        (float Red, float Green, float Blue)? paint,
        float burn,
        (float Red, float Green, float Blue) urine,
        (float Red, float Green, float Blue) glow,
        ConditionProxies? conditions)
    {
        // **A material variable table, because TF2's paint chain writes one proxy's output into
        // another's input** (B330). `ItemTintColor` produces `$colortint_tmp` and
        // `SelectFirstIfNonZero` consumes it — neither is a shader constant, and running the second
        // without the first's result would be running half a mechanism.
        //
        // Seeded from the material rather than left empty: `$colortint_base` is what an UNPAINTED
        // item wears, and a `SelectFirstIfNonZero` reading a missing variable as zero would paint
        // every unpainted cosmetic black.
        // **Created for EVERY material that runs a proxy, not only tintable ones** (B337). It used
        // to exist only where `$colortint_base` did, because the paint chain was the only chain —
        // and `YellowLevel` writes `$yellow` on 7,570 materials, most of which carry no paint at
        // all. Gating the table on the paint would have left every one of those evaluating nothing
        // while looking implemented.
        // **Seeded from the material's OWN declared parameters** (B340), because that is what the
        // engine's lookup finds: `CFunctionProxy::Init` calls `pMaterial->FindVar( name, … )`,
        // which sees every parameter the VMT declares and not only what an earlier proxy wrote.
        //
        // **Seeding from proxy outputs alone drops whole operations**, and `dec18_dumb_bell.vmt` is
        // the worked example: it multiplies `$saturatedTint` by `$tintMulti`, and `$tintMulti` is
        // the declared constant `"10"`. With no seed the source is absent, the refusal below fires,
        // and the item's phong and envmap tints never get their multiplier.
        // **One table, cleared and reseeded per bind** rather than a new dictionary per bind, which
        // measured 7 MB a second of garbage. Only lookups read it, so reuse changes nothing else.
        Dictionary<string, (float Red, float Green, float Blue)> variables = _proxyVariables;

        variables.Clear();

        if (materialIndex >= 0 && materialIndex < _variables.Count &&
            _variables[materialIndex] is { } declared)
        {
            foreach ((string name, (float Red, float Green, float Blue) value) in declared)
            {
                variables[name] = value;
            }
        }

        // `$color` as the draw left it, which a proxy that reads it is given (B974).
        if (_writtenColour is { } written)
        {
            variables["$color"] = written;
        }

        if (Tintable(materialIndex) is { } tintBase)
        {
            // `$colortint_base` is what an UNPAINTED item wears. It is normally among the declared
            // parameters above; this keeps the resolved value, which has been through the same
            // brace-versus-bracket rule and is what the rest of the renderer draws with.
            variables["$colortint_base"] = tintBase;
        }

        foreach (MaterialProxy proxy in proxies)
        {
            if (proxy.Name.Equals("Sine", StringComparison.OrdinalIgnoreCase))
            {
                ApplySine(contents, variables, proxy, materialIndex);
            }
            else if (proxy.Name.Equals("TextureScroll", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTextureScroll(contents, proxy);
            }
            else if (proxy.Name.Equals("ItemTintColor", StringComparison.OrdinalIgnoreCase))
            {
                ApplyItemTintColor(variables, proxy, paint);
            }
            else if (proxy.Name.Equals("SelectFirstIfNonZero", StringComparison.OrdinalIgnoreCase))
            {
                ApplySelectFirstIfNonZero(contents, variables, proxy, materialIndex);
            }
            else if (proxy.Name.Equals("BurnLevel", StringComparison.OrdinalIgnoreCase))
            {
                ApplyBurnLevel(contents, proxy, burn);
            }
            else if (proxy.Name.Equals("AnimatedTexture", StringComparison.OrdinalIgnoreCase))
            {
                ApplyAnimatedTexture(variables, proxy, materialIndex);
            }
            else if (proxy.Name.Equals("YellowLevel", StringComparison.OrdinalIgnoreCase))
            {
                // **It writes a VARIABLE and nothing else.** `$yellow` reaches the picture only
                // because two `Equals` proxies copy it into `$color2` and `$selfillumtint`, which
                // is why implementing this without the arithmetic below would be half a mechanism.
                if (proxy.Argument("resultVar") is { Length: > 0 } yellow)
                {
                    Publish(contents, variables, yellow, urine, materialIndex);
                }
            }
            else if (proxy.Name.Equals("ModelGlowColor", StringComparison.OrdinalIgnoreCase))
            {
                // The same shape (B903): `$glowcolor`, which `Equals` copies into `$selfillumtint` and `$color2`.
                if (proxy.Argument("resultVar") is { Length: > 0 } glowing)
                {
                    Publish(contents, variables, glowing, glow, materialIndex);
                }
            }
            else if (proxy.Name.Equals("InvulnLevel", StringComparison.OrdinalIgnoreCase))
            {
                PublishResult(contents, variables, proxy, conditions?.InvulnLevel ?? 1f, materialIndex);
            }
            else if (proxy.Name.Equals("ShieldFalloff", StringComparison.OrdinalIgnoreCase))
            {
                PublishResult(contents, variables, proxy, conditions?.ShieldFalloff ?? 1f, materialIndex);
            }
            else if (proxy.Name.Equals("PlayerProximity", StringComparison.OrdinalIgnoreCase))
            {
                if (conditions?.WatcherDistance is { } distance)
                {
                    PublishResult(contents, variables, proxy, distance * MaterialProxies.Number(proxy.Argument("scale"), 0.002f), materialIndex);
                }
            }
            else if (proxy.Name.Equals("PlayerTeamMatch", StringComparison.OrdinalIgnoreCase))
            {
                if (conditions?.WatcherDistance is not null)
                {
                    PublishResult(contents, variables, proxy, conditions.OnWatchersTeam ? 1f : 0f, materialIndex);
                }
            }
            else if (proxy.Name.Equals("LessOrEqual", StringComparison.OrdinalIgnoreCase))
            {
                ApplyLessOrEqual(contents, variables, proxy, materialIndex);
            }
            else if (Arithmetic(proxy.Name) is { } operation)
            {
                ApplyArithmetic(contents, variables, proxy, operation, materialIndex);
            }
            else if (proxy.Name.Equals("Clamp", StringComparison.OrdinalIgnoreCase))
            {
                ApplyClamp(contents, variables, proxy, materialIndex);
            }
        }

        // **The frame variables the chain produced, read once at the end** (B343). Whichever proxy
        // wrote them — `AnimatedTexture` on most materials, `Subtract` and `Clamp` on the ten that
        // compute a frame themselves — the bind reads the same variables the engine reads.
        _boundFrames = (FrameOf(variables, "$frame"), FrameOf(variables, "$detailframe"), FrameOf(variables, "$bumpframe"));
    }

    /// <summary>A value every component of a proxy's result takes.</summary>
    private void PublishResult(
        float[] contents, Dictionary<string, (float Red, float Green, float Blue)> variables, MaterialProxy proxy, float value, int materialIndex)
    {
        if (proxy.Argument("resultVar") is { Length: > 0 } result)
        {
            Publish(contents, variables, result, (value, value, value), materialIndex);
        }
    }

    /// <summary><c>CLessOrEqualProxy</c> (`mathproxy.cpp:870-950`, B991): one variable or another, by two compared.</summary>
    private void ApplyLessOrEqual(
        float[] contents, Dictionary<string, (float Red, float Green, float Blue)> variables, MaterialProxy proxy, int materialIndex)
    {
        // A source the material does not declare fails `Init`, and the proxy never runs.
        if (Read(variables, proxy.Argument("srcVar1") ?? string.Empty) is not { } first ||
            Read(variables, proxy.Argument("srcVar2") ?? string.Empty) is not { } second ||
            Read(variables, proxy.Argument("lessEqualVar") ?? string.Empty) is not { } less ||
            Read(variables, proxy.Argument("greaterVar") ?? string.Empty) is not { } greater ||
            proxy.Argument("resultVar") is not { Length: > 0 } result)
        {
            return;
        }

        Publish(contents, variables, result, first.Red <= second.Red ? less : greater, materialIndex);
    }

    /// <summary><c>CFloatInput</c>: a number, or the variable an argument names (`functionproxy.cpp`, B991).</summary>
    /// <param name="variables">The table.</param>
    /// <param name="argument">What the VMT wrote, or null for the default.</param>
    /// <param name="fallback">The default.</param>
    /// <returns>The value; null for a variable the material does not declare, which fails the proxy's `Init`.</returns>
    private static float? FloatInput(
        Dictionary<string, (float Red, float Green, float Blue)> variables, string? argument, float fallback)
    {
        if (argument is null)
        {
            return fallback;
        }

        float number = MaterialProxies.Number(argument, float.NaN);

        return float.IsNaN(number) ? Read(variables, argument)?.Red : number;
    }

    /// <summary>One frame variable, truncated as an integer variable is (B343).</summary>
    /// <param name="variables">The material's variable table.</param>
    /// <param name="name">The variable, <c>$frame</c> or <c>$detailframe</c>.</param>
    /// <returns>The frame index, or 0 when no proxy wrote one.</returns>
    /// <remarks>
    /// **Truncated, and this is the INT path B339 recorded and could not close.** `$frame` is an
    /// integer material variable, so the engine reads it with `GetIntValue()` — a chain that
    /// computes 12.7 selects frame 12. Holding every proxy variable as a float is what made that
    /// divergence unreachable before; taking the truncation HERE, where the value is used as an
    /// index, closes it without typing the whole table.
    ///
    /// **Negative is clamped rather than wrapped**, because an index is not a modulo: a chain
    /// subtracting past zero — `$frameminusten` on ten shipped materials does exactly that — would
    /// otherwise read off the front of the frame list.
    /// </remarks>
    private static int FrameOf(
        Dictionary<string, (float Red, float Green, float Blue)> variables, string name) =>
        variables.TryGetValue(name, out (float Red, float Green, float Blue) value)
            ? Math.Max((int)value.Red, 0)
            : 0;

    /// <summary>The frame read, for a test that cannot reach the private one.</summary>
    /// <param name="variables">A material's variable table.</param>
    /// <param name="name">The variable, <c>$frame</c> or <c>$detailframe</c>.</param>
    /// <returns>The frame index.</returns>
    /// <remarks>
    /// **A seam rather than making the reader public**, because the reader is a detail of how the
    /// bind works and only its ARITHMETIC is worth pinning — the truncation and the clamp, both of
    /// which are the engine's and neither of which any test could otherwise reach without a device.
    /// </remarks>
    internal static int FrameOfForTesting(
        Dictionary<string, (float Red, float Green, float Blue)> variables, string name) =>
        FrameOf(variables, name);

    /// <summary><c>CBaseAnimatedTextureProxy</c>, writing the frame VARIABLE (B343).</summary>
    /// <param name="variables">The material's variable table.</param>
    /// <param name="proxy">The proxy, naming the texture and the frame variable.</param>
    /// <param name="materialIndex">Which material, for the frame count.</param>
    /// <remarks>
    /// **It writes `animatedTextureFrameNumVar` and stops**, which is the whole of what the engine's
    /// proxy does: `m_AnimatedTextureFrameNumVar->SetIntValue( intFrame )`
    /// (`baseanimatedtextureproxy.cpp:135`). Selecting the image is the BIND's job, reading that
    /// variable — which is why routing through it makes a chain that writes `$frame` by other means
    /// work too.
    ///
    /// **The frame count comes from the texture this material actually animates**, because the
    /// modulo is taken against `GetNumAnimationFrames()` of that texture and two materials animating
    /// different files wrap at different counts.
    /// </remarks>
    private void ApplyAnimatedTexture(
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        MaterialProxy proxy,
        int materialIndex)
    {
        if (proxy.Argument("animatedTextureFrameNumVar") is not { Length: > 0 } result)
        {
            return;
        }

        int frames = FrameCount(materialIndex, proxy.Argument("animatedTextureVar"));

        if (frames <= 1)
        {
            return;
        }

        float rate = MaterialProxies.Number(
            proxy.Argument("animatedTextureFrameRate"), MaterialProxies.DefaultAnimationRate);

        float frame = MaterialProxies.AnimationFrame(Seconds, rate, frames);

        variables[MaterialProxies.Reference(result).Name] = (frame, frame, frame);
    }

    /// <summary>How many frames the texture a proxy animates has (B343).</summary>
    private int FrameCount(int materialIndex, string? variable)
    {
        if (string.Equals(variable, "$detail", StringComparison.OrdinalIgnoreCase))
        {
            return materialIndex >= 0 && materialIndex < _detailAnimation.Count &&
                _detailAnimation[materialIndex].Path is { } path &&
                _detailAnimations.TryGetValue(path, out ComPtr<ID3D11ShaderResourceView>[]? detail)
                    ? detail.Length
                    : 0;
        }

        if (string.Equals(variable, "$bumpmap", StringComparison.OrdinalIgnoreCase))
        {
            return materialIndex >= 0 && materialIndex < _bumpAnimation.Count &&
                _bumpAnimation[materialIndex] is { } path &&
                _detailAnimations.TryGetValue(path, out ComPtr<ID3D11ShaderResourceView>[]? bump)
                    ? bump.Length
                    : 0;
        }

        return materialIndex >= 0 && materialIndex < _animationFrames.Count
            ? _animationFrames[materialIndex].Length
            : 0;
    }

    /// <summary>Which arithmetic proxy a name is, or null for anything else.</summary>
    private static MaterialProxies.MathProxy? Arithmetic(string name) => name.ToUpperInvariant() switch
    {
        "EQUALS" => MaterialProxies.MathProxy.Equals,
        "ADD" => MaterialProxies.MathProxy.Add,
        "SUBTRACT" => MaterialProxies.MathProxy.Subtract,
        "MULTIPLY" => MaterialProxies.MathProxy.Multiply,
        "DIVIDE" => MaterialProxies.MathProxy.Divide,
        _ => null,
    };

    /// <summary>One of Valve's arithmetic proxies over the material's variables (B337).</summary>
    /// <param name="contents">The material constants for this draw.</param>
    /// <param name="variables">The table these proxies read and write.</param>
    /// <param name="proxy">The proxy, naming its sources and its result.</param>
    /// <param name="operation">Which arithmetic it is.</param>
    /// <param name="materialIndex">Which material, for the colour factor.</param>
    /// <remarks>
    /// **A missing source reads as zero, which is what an undefined material variable is.** The
    /// engine would refuse the proxy at `Init` for a variable the material does not declare —
    /// `FindVar( …, &amp;foundVar, false )` — and a proxy that never initialised never runs. Reading
    /// zero and running anyway differs only for a chain whose first link is absent, where the
    /// engine leaves the result alone and this writes a zero into it. Recorded rather than fixed:
    /// distinguishing them needs the material's declared variable list at bind, which this layer
    /// does not carry.
    /// </remarks>
    private void ApplyArithmetic(
        float[] contents,
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        MaterialProxy proxy,
        MaterialProxies.MathProxy operation,
        int materialIndex)
    {
        if (proxy.Argument("srcVar1") is not { Length: > 0 } first ||
            proxy.Argument("resultVar") is not { Length: > 0 } result)
        {
            return;
        }

        // **A source no earlier proxy wrote is a variable the material does not declare**, and the
        // engine refuses such a proxy at `Init` rather than reading zero from it. See the longer
        // note in `ApplySelectFirstIfNonZero`, where relaxing exactly this reddened five pixel
        // tests.
        if (Read(variables, first) is not { } a)
        {
            return;
        }

        (float Red, float Green, float Blue) b = default;

        if (proxy.Argument("srcVar2") is { Length: > 0 } second)
        {
            b = Read(variables, second) ?? default;
        }
        else if (operation is not MaterialProxies.MathProxy.Equals)
        {
            // **Every one but `Equals` requires two arguments**, and the engine refuses the proxy
            // outright when the second is missing: `ok = ok && m_pSrc2` in each `Init`.
            return;
        }

        Publish(contents, variables, result, MaterialProxies.Apply(operation, a, b), materialIndex);
    }

    /// <summary><c>CClampProxy</c>, with its bounds (B337).</summary>
    /// <param name="contents">The material constants for this draw.</param>
    /// <param name="variables">The table it reads and writes.</param>
    /// <param name="proxy">The proxy, naming its source, its result and its bounds.</param>
    /// <param name="materialIndex">Which material, for the colour factor.</param>
    /// <remarks>
    /// Valve's defaults, from `CClampProxy::Init`: `min` 0 and `max` 1. Both are read through
    /// `CFloatInput`, so a material may state either as a number or omit it.
    /// </remarks>
    private void ApplyClamp(
        float[] contents,
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        MaterialProxy proxy,
        int materialIndex)
    {
        if (proxy.Argument("srcVar1") is not { Length: > 0 } source ||
            proxy.Argument("resultVar") is not { Length: > 0 } result ||
            Read(variables, source) is not { } value ||
            FloatInput(variables, proxy.Argument("min"), 0f) is not { } least ||
            FloatInput(variables, proxy.Argument("max"), 1f) is not { } most)
        {
            return;
        }

        Publish(contents, variables, result, MaterialProxies.Clamp(value, least, most), materialIndex);
    }

    /// <summary>One of a proxy's sources, or null when the material declares no such variable.</summary>
    /// <param name="variables">The table.</param>
    /// <param name="reference">What the VMT wrote, possibly naming one component.</param>
    /// <returns>The value, with a named component broadcast; null when there is no variable.</returns>
    /// <remarks>
    /// **Null and zero are different answers**, which is the whole reason this returns a nullable:
    /// a variable the material never declared means the engine refused the proxy at `Init`, and a
    /// variable holding zero means it ran on a zero. Collapsing them is what reddened five
    /// reflection tests in B337.
    /// </remarks>
    private static (float Red, float Green, float Blue)? Read(
        Dictionary<string, (float Red, float Green, float Blue)> variables, string reference)
    {
        (string name, int component) = MaterialProxies.Reference(reference);

        return variables.TryGetValue(name, out (float Red, float Green, float Blue) value)
            ? MaterialProxies.ReadComponent(value, component)
            : null;
    }

    /// <summary>Stores a proxy's result, and pushes it to the constants when it is drawn.</summary>
    /// <param name="contents">The material constants for this draw.</param>
    /// <param name="variables">The table.</param>
    /// <param name="reference">
    /// Which variable the proxy named, possibly naming one component — <c>$envmaptint[1]</c>.
    /// </param>
    /// <param name="value">What it computed.</param>
    /// <param name="materialIndex">Which material, for the colour factor.</param>
    /// <remarks>
    /// **<c>$color</c>, <c>$color2</c>, <c>$alpha</c>, <c>$selfillumtint</c> and the four of B904 reach shader constants here**; the other
    /// outputs this method sees are intermediates that another proxy reads, which is why the table exists.
    ///
    /// **Either colour is multiplied by the other as it stands**, since the constant is their product and a proxy replaces one.
    /// </remarks>
    private void Publish(
        float[] contents,
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        string reference,
        (float Red, float Green, float Blue) value,
        int materialIndex)
    {
        // **A proxy may name ONE component of a vector variable, and 150 shipped materials do**
        // (B339) — `$envmaptint[1]`, `$selfillumfresnelminmaxexp[2]`, `$temp[1]`. The engine writes
        // that component alone and leaves the rest (`functionproxy.cpp:141-160`); writing all three
        // turns a reflection tint or a self-illumination ramp into a grey of itself.
        (string result, int component) = MaterialProxies.Reference(reference);

        // `$color` as this draw holds it: what the draw or an earlier proxy wrote, else the material's.
        bool isColour = result.Equals("$color", StringComparison.OrdinalIgnoreCase);
        bool isSecond = result.Equals("$color2", StringComparison.OrdinalIgnoreCase);
        (float Red, float Green, float Blue) colour =
            _writtenColour ??
            (materialIndex >= 0 && materialIndex < _colourFactors.Count ? _colourFactors[materialIndex] : (1f, 1f, 1f));

        if (component >= 0)
        {
            // The operation is float-typed when a component is named, so the value arrives
            // broadcast and any of its components is the scalar the engine computed.
            _ = variables.TryGetValue(result, out (float Red, float Green, float Blue) current);

            // The two colours as this draw holds them, not as the file declares them.
            if (isColour)
            {
                current = colour;
            }
            else if (isSecond)
            {
                current = _secondColour;
            }

            value = MaterialProxies.WriteComponent(current, component, value.Red);
        }

        variables[result] = value;

        // **Uploaded raw, with no colour factor** (B903 part 3): `SetPixelShaderConstant_W( 4, info.m_nSelfIllumTint, … )`
        // (`vertexlitgeneric_dx9_helper.cpp:1214`). 808 shipped materials copy a crit glow or jarate into it with `Equals`.
        if (result.Equals("$selfillumtint", StringComparison.OrdinalIgnoreCase))
        {
            contents[SelfIllumTintRed] = value.Red;
            contents[SelfIllumTintRed + 1] = value.Green;
            contents[SelfIllumTintRed + 2] = value.Blue;
            return;
        }

        if (result.Equals("$alpha", StringComparison.OrdinalIgnoreCase))
        {
            // As `VmtMaterial.Modulation` clamps the resting one: the no-entry sign's chain reaches 2 close by (B1099).
            contents[ModulationAlpha] = Math.Clamp(value.Red, 0f, 1f);
            return;
        }

        // Min, max and exponent, one component at a time as the übercharge skins write them (B904).
        if (result.Equals("$selfillumfresnelminmaxexp", StringComparison.OrdinalIgnoreCase))
        {
            if (component is >= 0 and < 3)
            {
                contents[SelfIllumFresnelMin + component] = MaterialProxies.ReadComponent(value, component).Red;
            }
            else if (component < 0)
            {
                (contents[SelfIllumFresnelMin], contents[SelfIllumFresnelMin + 1], contents[SelfIllumFresnelMin + 2]) = value;
            }

            return;
        }

        if (result.Equals("$phongboost", StringComparison.OrdinalIgnoreCase))
        {
            contents[PhongSlot - 1] = value.Red;
            return;
        }

        // All zeros is no tint: the exponent map's where there is one to ask, else white (`skin_dx9_helper.cpp:864-876`).
        if (result.Equals("$phongtint", StringComparison.OrdinalIgnoreCase))
        {
            if (value is not (0f, 0f, 0f))
            {
                (contents[PhongTintRed], contents[PhongTintRed + 1], contents[PhongTintRed + 2]) = value;
            }
            else if (contents[PhongTintRed] >= 0f)
            {
                (contents[PhongTintRed], contents[PhongTintRed + 1], contents[PhongTintRed + 2]) = (1f, 1f, 1f);
            }

            return;
        }

        if (result.Equals("$envmaptint", StringComparison.OrdinalIgnoreCase) && materialIndex >= 0 && materialIndex < _reflectsAs.Count)
        {
            (string shader, bool isSkin) = _reflectsAs[materialIndex];

            (contents[EnvmapSlot], contents[EnvmapSlot + 1], contents[EnvmapSlot + 2]) =
                ModelMaterialShading.EnvMapTint(shader, isSkin && !SkinOffAtBind, value);
            return;
        }

        if (isColour)
        {
            _writtenColour = value;
        }
        else if (isSecond)
        {
            _secondColour = value;
        }
        else
        {
            return;
        }

        (float Red, float Green, float Blue) first = _writtenColour ?? colour;

        contents[ModulationRed] = first.Red * _secondColour.Red;
        contents[ModulationRed + 1] = first.Green * _secondColour.Green;
        contents[ModulationRed + 2] = first.Blue * _secondColour.Blue;
    }

    /// <summary>How alight the entity is, written where the proxy says (B336).</summary>
    /// <param name="contents">The material constants for this draw.</param>
    /// <param name="proxy">The proxy, whose <c>resultVar</c> names its output.</param>
    /// <param name="burn">The value <c>CProxyBurnLevel</c> computed, 0 to 1.</param>
    /// <remarks>
    /// **`$detailblendfactor` and nothing else, because that is what the game asks for.** Measured
    /// with `vmt-proxy BurnLevel` over the 30,684 shipped materials: 6,715 of the 6,718 running
    /// this proxy name `$detailblendfactor` as their result. The other three name `$burnlevel` and
    /// the literal `1`, neither of which any shader here reads — so they are left alone rather than
    /// guessed at, which is what an unrecognised proxy already does.
    ///
    /// **The value REPLACES the material's own factor rather than scaling it**, and that is the
    /// engine: `m_pResult->SetFloatValue( flResult )`. A player material rests at
    /// `$detailblendfactor .01` — the fire is all but invisible — and the proxy writes over it, so
    /// multiplying instead would leave a burning player at a hundredth of the fire they should
    /// have.
    /// </remarks>
    private static void ApplyBurnLevel(float[] contents, MaterialProxy proxy, float burn)
    {
        if (!string.Equals(
            proxy.Argument("resultVar"), "$detailblendfactor", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        contents[DetailBlendFactor] = burn;
    }

    /// <summary>Where <c>$detailblendfactor</c> sits in the material constants.</summary>
    /// <remarks>
    /// **Named rather than written as 1**, because the four regressions this buffer has had were
    /// all a literal index that stopped meaning what it said. The guard on
    /// <see cref="CategoryColourRed"/> is the same idea from the other end.
    /// </remarks>
    private const int DetailBlendFactor = 1;

    /// <summary>The material a model batch draws with: its skin's, then a forced override, then the wireframe (B788).</summary>
    /// <param name="batch">The batch.</param>
    /// <param name="skin">The skin family's swaps by SKINREF slot, or null for family zero.</param>
    /// <param name="overrideMaterial">The whole-model override's VMT path, or null.</param>
    /// <param name="modelPath">The model's name, a brush entity's <c>*N</c> included.</param>
    /// <returns>The material index the draw binds.</returns>
    /// <remarks>
    /// **One route for the draw and its diagnostic lines**, so a log names the material bound rather than recomputing it
    /// (B243; B788 review 3, Fable: the logs ignored the override and the wireframe).
    ///
    /// **A whole-model override replaces the resolved material outright, which is what makes it different from a skin**
    /// (B325). A skin picks another entry from the model's own table, and this ignores the table:
    /// `modelrender->ForcedMaterialOverride( pOverrideMaterial )` (`c_baseanimating.cpp:3438`) binds ONE material for the
    /// whole draw, so a gold corpse's hands, coat and boots all paint from it. Substituted before anything reads the
    /// material, so the override is a material rather than a texture: gold's look is mostly `$envmap
    /// cubemaps/cubemap_gold001` with `$envmaptint [1.5 1.2 .2]` and a rim term, and ice adds a bump, a phong warp and a
    /// light warp. **An override that did not resolve leaves the model's own**, rather than falling to the white chequer —
    /// what the engine shows when `m_MaterialOverride.Init` fails.
    ///
    /// **Under `mat_wireframe` the studio render draws every mesh with its own wireframe material** (B788):
    /// `R_StudioSetupSkinAndLighting` (`studiorender.dll` `0x1800041ec`) takes it when `bWireframe` is set and no material is
    /// forced (`+0x250`), so a forced one, tested first, wins. Every mesh, a face's too: the eye shaders never see their
    /// material. Not loaded (no TF2 install), the model keeps its own. A STUDIO model only: a brush entity (a `*N` model)
    /// is the world renderer's, which the studio render never draws (B803).
    /// </remarks>
    private int DrawnMaterial(WorldBatch batch, IReadOnlyDictionary<int, int>? skin, string? overrideMaterial, string modelPath)
    {
        // The skin's swap and the forced override are `Resolved`'s, which the war-paint composite also asks: TF2 builds a
        // composite when the item is set up (`c_tf_player.cpp:3488`), drawn or not, so it does not ask the wireframe swap.
        int material = Resolved(batch, skin, overrideMaterial);
        bool forced = overrideMaterial is not null && _overrideMaterials.ContainsKey(overrideMaterial);

        return !forced && Wireframe != 0 && _modelWireframe is { } wireframe && !modelPath.StartsWith('*') ? wireframe.Material : material;
    }

    /// <summary>The animation frame a material shows now, or a null handle (B341).</summary>
    /// <param name="materialIndex">Which material.</param>
    /// <param name="still">What to bind when the material animates nothing.</param>
    /// <returns>The frame's view, or <paramref name="still"/>.</returns>
    /// <remarks>
    /// **`CAnimatedTextureProxy` runs off ABSOLUTE time**, not per entity:
    /// `GetAnimationStartTime` returns 0 (`animatedtextureproxy.cpp:25-28`). So the frame is a
    /// function of the playback clock alone and every draw of a material shows the same one, which
    /// is why this needs no entity and belongs beside `Sine` rather than beside the paint.
    /// </remarks>
    private ComPtr<ID3D11ShaderResourceView> AnimationFrame(
        int materialIndex, ComPtr<ID3D11ShaderResourceView> still)
    {
        if (materialIndex < 0 || materialIndex >= _animationFrames.Count)
        {
            return still;
        }

        ComPtr<ID3D11ShaderResourceView>[] frames = _animationFrames[materialIndex];

        if (frames.Length == 0)
        {
            return still;
        }

        // **`$frame`, whatever wrote it** (B343) — the modulo is here because the variable is an
        // index into THIS texture and a chain that computed it by other means knows nothing about
        // how many frames this file has.
        return frames[_boundFrames.Base % frames.Length];
    }

    /// <summary>The detail frame a material shows now, or a null handle (B342).</summary>
    /// <param name="materialIndex">Which material.</param>
    /// <param name="still">What to bind when the material's detail animates nothing.</param>
    /// <returns>The frame's view, or <paramref name="still"/>.</returns>
    /// <remarks>
    /// **The frames come from the shared table**, so this looks up a path rather than an index —
    /// which is what lets 6,735 materials animate one file without 6,735 uploads.
    /// </remarks>
    private ComPtr<ID3D11ShaderResourceView> DetailFrame(
        int materialIndex, ComPtr<ID3D11ShaderResourceView> still)
    {
        if (materialIndex < 0 || materialIndex >= _detailAnimation.Count)
        {
            return still;
        }

        (string? path, _) = _detailAnimation[materialIndex];

        if (path is null ||
            !_detailAnimations.TryGetValue(path, out ComPtr<ID3D11ShaderResourceView>[]? frames) ||
            frames.Length == 0)
        {
            return still;
        }

        return frames[_boundFrames.Detail % frames.Length];
    }

    /// <summary>A material's base-texture animation rate, or the engine's default (B341).</summary>
    /// <param name="proxies">The material's proxies.</param>
    /// <param name="variable">Which variable's animation — <c>$basetexture</c> or <c>$detail</c>.</param>
    /// <returns><c>animatedTextureFrameRate</c>, or 15.</returns>
    /// <remarks>
    /// **Only the proxy animating the NAMED variable counts.** A material may run several
    /// `AnimatedTexture` proxies at different rates — one for the base and one for the detail — and
    /// taking the first would give one of them the other's rate. TF2's own files make that a real
    /// risk rather than a theoretical one: the detail animations state 30 and the base ones vary.
    /// </remarks>
    private static float RateOf(IReadOnlyList<MaterialProxy> proxies, string variable)
    {
        foreach (MaterialProxy proxy in proxies)
        {
            if (proxy.Name.Equals("AnimatedTexture", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(
                    proxy.Argument("animatedTextureVar"),
                    variable,
                    StringComparison.OrdinalIgnoreCase))
            {
                return MaterialProxies.Number(
                    proxy.Argument("animatedTextureFrameRate"),
                    MaterialProxies.DefaultAnimationRate);
            }
        }

        return MaterialProxies.DefaultAnimationRate;
    }

    /// <summary>The colour an unpainted tintable item wears, or null for anything else.</summary>
    private (float Red, float Green, float Blue)? Tintable(int materialIndex) =>
        materialIndex >= 0 && materialIndex < _textures.Count &&
        materialIndex < _tintBases.Count
            ? _tintBases[materialIndex]
            : null;

    /// <summary>TF2's paint, written into whichever variable the proxy names (B330).</summary>
    /// <remarks>
    /// <c>CProxyItemTintColor::OnBind</c> (<c>econ_wearable.cpp:465-543</c>). **Zero when the item
    /// is unpainted, and that is the mechanism rather than a fallback** — the result starts at
    /// <c>Vector( 0, 0, 0 )</c> and is left there, which is precisely what makes the
    /// <c>SelectFirstIfNonZero</c> beside it choose the material's own colour instead. Writing
    /// white here, or skipping the write, would break the pair.
    ///
    /// The value itself — the attribute, the old-team sentinel, the alt fallback — is
    /// <c>ItemPaint</c>, computed where the item's econ attributes are.
    /// </remarks>
    private static void ApplyItemTintColor(
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        MaterialProxy proxy,
        (float Red, float Green, float Blue)? paint)
    {
        if (proxy.Argument("resultVar") is not { Length: > 0 } result)
        {
            return;
        }

        variables[result] = paint ?? (0f, 0f, 0f);
    }

    /// <summary>Valve's <c>CSelectFirstIfNonZeroProxy</c>, over vectors (B330).</summary>
    /// <remarks>
    /// <code>
    /// if ( !a.IsZero() ) m_pResult->SetVecValue( a.Base(), vecSize );
    /// else               m_pResult->SetVecValue( b.Base(), vecSize );
    /// </code>
    ///
    /// <c>mathproxy.cpp:1050-1062</c>. **`IsZero` is all three channels**, so a paint of pure black
    /// would be indistinguishable from no paint — which is Valve's own behaviour and is reproduced
    /// rather than improved on.
    ///
    /// **The result reaches the shader only for `$color2`**, which is where every shipped tintable
    /// material sends it. The modulation constant holds `$color * $color2`, so the factor is
    /// multiplied back in here — writing the selected colour raw would drop a material's own
    /// `$color` on the floor.
    /// </remarks>
    private void ApplySelectFirstIfNonZero(
        float[] contents,
        Dictionary<string, (float Red, float Green, float Blue)> variables,
        MaterialProxy proxy,
        int materialIndex)
    {
        if (proxy.Argument("srcVar1") is not { Length: > 0 } first ||
            proxy.Argument("srcVar2") is not { Length: > 0 } second ||
            proxy.Argument("resultVar") is not { Length: > 0 } result)
        {
            return;
        }

        // **A proxy whose sources do not exist does not RUN**, which is the engine's own refusal:
        // `Init` calls `FindVar( name, &foundVar, false )` and returns false when the material does
        // not declare the variable, and a proxy that failed to initialise is never bound.
        //
        // **This was learned by breaking it** (B337). Widening the variable table to every material
        // — needed because `YellowLevel` writes `$yellow` on materials carrying no paint — made this
        // proxy run on materials where `$colortint_base` is absent, read it as zero, take the other
        // branch and OVERWRITE the modulation. Five reflection pixel tests went red, which is the
        // fourth time that family has caught a change to this buffer. The gate it replaced was
        // load-bearing, and the comment beside it said so: *"a SelectFirstIfNonZero reading a
        // missing variable as zero would paint every unpainted cosmetic black"*.
        if (Read(variables, first) is not { } a && Read(variables, second) is null)
        {
            return;
        }

        a = Read(variables, first) ?? default;

        (float Red, float Green, float Blue) b = Read(variables, second) ?? default;

        (float Red, float Green, float Blue) chosen = a is (0f, 0f, 0f) ? b : a;

        // **Through the shared publish**, which is where the `$color2` step lived when this was the
        // only chain. Extracted for B337 rather than copied: five more proxies now write variables,
        // and any of them may be the one a material ends its chain on.
        Publish(contents, variables, result, chosen, materialIndex);
    }

    /// <summary>Oscillates whichever variable the proxy names.</summary>
    /// <remarks>
    /// Valve's defaults, from <c>CSineProxy::Init</c>: period 1, max 1, min 0. A period of zero
    /// becomes one rather than holding still — see <see cref="MaterialProxies.Sine"/>.
    /// </remarks>
    /// <param name="contents">The material constants for this draw.</param>
    /// <param name="variables">The table it writes.</param>
    /// <param name="proxy">The proxy, naming its result, its period and its bounds.</param>
    /// <param name="materialIndex">Which material, for the colour factor.</param>
    private void ApplySine(
        float[] contents, Dictionary<string, (float Red, float Green, float Blue)> variables, MaterialProxy proxy, int materialIndex)
    {
        if (proxy.Argument("resultVar") is not { Length: > 0 } result)
        {
            return;
        }

        if (FloatInput(variables, proxy.Argument("timeOffset"), 0f) is not { } offset ||
            FloatInput(variables, proxy.Argument("sinePeriod"), 1f) is not { } period ||
            FloatInput(variables, proxy.Argument("sineMin"), 0f) is not { } least ||
            FloatInput(variables, proxy.Argument("sineMax"), 1f) is not { } most)
        {
            return;
        }

        float value = MaterialProxies.Sine(Seconds - offset, period, least, most);

        // `CResultProxy::SetFloatResult` (functionproxy.cpp:141-160): every component of a vector, or the one named.
        Publish(contents, variables, result, (value, value, value), materialIndex);
    }

    /// <summary>Scrolls whichever texture transform the proxy names.</summary>
    /// <remarks>
    /// **A texture scroll does NOT use <c>resultVar</c>.** It reads <c>textureScrollVar</c>
    /// (<c>texturescrollmaterialproxy.cpp:54</c>), because what it writes is a matrix rather than a
    /// number and it is not a <c>CResultProxy</c> at all. Reading the wrong key silently disables
    /// it.
    /// </remarks>
    private void ApplyTextureScroll(float[] contents, MaterialProxy proxy)
    {
        TextureTransform transform = MaterialProxies.TextureScroll(
            Seconds,
            MaterialProxies.Number(proxy.Argument("textureScrollRate"), 1f),
            MaterialProxies.Number(proxy.Argument("textureScrollAngle"), 0f),
            MaterialProxies.Number(proxy.Argument("textureScale"), 1f));

        // Which of the material's two transforms this drives. The second texture's is named
        // differently by different shaders, so both spellings are accepted.
        int row0 = proxy.Argument("textureScrollVar") switch
        {
            { } name when name.Contains('2', StringComparison.Ordinal) => SecondTransformRow0,
            _ => BaseTransformRow0,
        };

        int row1 = row0 == SecondTransformRow0 ? SecondTransformRow1 : BaseTransformRow1;

        contents[row0] = transform.Row0.X;
        contents[row0 + 1] = transform.Row0.Y;
        contents[row0 + 2] = transform.Row0.Z;
        contents[row0 + 3] = transform.Row0.W;

        contents[row1] = transform.Row1.X;
        contents[row1 + 1] = transform.Row1.Y;
        contents[row1 + 2] = transform.Row1.Z;
        contents[row1 + 3] = transform.Row1.W;
    }

    /// <summary>Valve's dev-texture colour for a category, chosen at draw time (B219).</summary>
    /// <param name="category">What the batch is.</param>
    /// <returns>The colour the category view tints it.</returns>
    /// <remarks>
    /// **These numbers were baked into vertices until 2026-08-27**, which is why switching the view
    /// rebuilt every vertex in the map — and why `ClearWorld` then discarded the models with them.
    /// They are a bounded set, so nothing about them ever needed to be per-vertex: the owner,
    /// correcting the assumption that they might be arbitrary, *"the colors match valves dev texture
    /// colors"*.
    ///
    /// **White for Missing, so Valve's chequer shows in its own colours.** The renderer binds the
    /// magenta-and-black missing-material chequer under that category rather than the measurement
    /// grid, and a tint would only muddy the most recognisable "this is broken" signal in Source.
    /// Magenta belongs to Hammer's uncoloured entity; an unresolved material is a PATTERN, and the
    /// two are told apart by that rather than by hue.
    /// </remarks>
    private static (float Red, float Green, float Blue) CategoryColour(SurfaceCategory category) =>
        category switch
        {
            SurfaceCategory.Terrain => (0.25f, 0.85f, 0.35f),
            SurfaceCategory.Prop => (1f, 0.6f, 0.15f),

            // Violet, chosen to sit away from all four of the others rather than to look nice: an
            // overlay lies ON brushwork and next to props, so it has to be told from grey-blue and
            // orange at a glance and at a distance.
            SurfaceCategory.Overlay => (0.62f, 0.4f, 0.92f),
            SurfaceCategory.Missing => (1f, 1f, 1f),
            _ => (0.55f, 0.6f, 0.72f),
        };

    private void SetMaterial(
        ComPtr<ID3D11DeviceContext> context,
        int materialIndex,
        SurfaceCategory? category = null,
        (float Red, float Green, float Blue)? tint = null,
        (float Red, float Green, float Blue)? paint = null,
        float burn = 0f,
        (float Red, float Green, float Blue)? urine = null,
        float alpha = 1f,
        (float Red, float Green, float Blue)? glow = null,
        (float Red, float Green, float Blue)? modulate = null,
        ConditionProxies? conditions = null,
        bool? byteCube = null)
    {
        SubmitSpans.Restart();

        // **The category view's underlay, chosen per material because that is what decides it.**
        // A material that resolved to nothing draws Valve's magenta-and-black chequer; everything
        // else draws Valve's measurement grid. Bound to one slot either way, so the shader has no
        // branch to keep in step, and set HERE rather than at the three call sites for the reason
        // the depth state below is — three copies of one decision is how they drift apart.
        ComPtr<ID3D11ShaderResourceView> underlay =
            _chequered.Contains(materialIndex) || _devGrid.Handle is null ? _white : _devGrid;

        context.PSSetShaderResources(7, 1, ref underlay);

        // The luxel grid rides along on the same per-material bind: it is frame-constant, but it
        // costs nothing here and one binding site is easier to keep correct than two.
        ComPtr<ID3D11ShaderResourceView> luxels =
            _luxelGrid.Handle is not null ? _luxelGrid : _white;

        context.PSSetShaderResources(8, 1, ref luxels);

        // **The material's own thumbnail, which is why this one is per material at all.** devMap
        // and luxelMap are the same image for every surface; this differs per texture, so
        // `mat_showlowresimage` is the only debug substitution that has to be rebound here.
        //
        // **Falls back to an unbound slot, and NOT to `_white`.** `_white` in this renderer is
        // Valve's magenta-and-black chequer, so binding it here would chequer every material whose
        // VTF carried no thumbnail — a defect the debug view would have invented, and exactly the
        // trap `docs/memory/a-neutral-default-must-be-neutral.md` was written about.
        //
        // A null SRV samples as (0,0,0,0) in D3D11, so alpha is zero, and the shader's alpha test
        // keeps the material's own texture. "No thumbnail" therefore reads as "nothing to
        // substitute" rather than as any colour at all.
        ComPtr<ID3D11ShaderResourceView> thumbnail =
            materialIndex >= 0 && materialIndex < _thumbnails.Count
                ? _thumbnails[materialIndex]
                : default;

        context.PSSetShaderResources(9, 1, ref thumbnail);

        // **The material carries its own depth state, which is the engine's arrangement (B135).**
        // A shader in Source declares its render state in a SHADOW_STATE block and the material
        // system applies it when the material is bound — `EnableDepthWrites( false )` in
        // DecalModulate_dx9.cpp:66 is the plain case — so no pass inherits anything and the order
        // of passes is free.
        //
        // Setting it per PASS instead produced the same defect twice from opposite ends: a
        // translucent pass left a read-only state behind and models drew with no depth writes (B72),
        // and an overlay pass left the same state behind and static props did, so the rocks behind
        // a shipping container drew through it (B135). Both were fixed by making some pass tidy up
        // after another; this is the fix that stops the class.
        //
        // **Every clause below is Valve's, and B137 was filed saying otherwise (see its entry).**
        // The rule is one flag test per kind, each with a shader that states it:
        //
        //   $translucent  cable_dx9.cpp:55   if ( IS_FLAG_SET( MATERIAL_VAR_TRANSLUCENT ) )
        //                                    { EnableDepthWrites( false ); EnableBlending( true ); }
        //   $additive     cloud_dx9.cpp:52   EnableDepthWrites( false ); EnableBlending( true );
        //                                    then the flag picks ONE/ONE over SRC_ALPHA/INV
        //   a marking     DecalModulate_dx9.cpp:66   EnableDepthWrites( false )
        //   $alphatest    excluded, and that is the important one — EvaluateBlendRequirements
        //                 (BaseVSShader.cpp:1580) drops texture alpha from its translucency test
        //                 when MATERIAL_VAR_ALPHATEST is set, so foliage writes depth like any
        //                 opaque surface. VmtMaterial.IsTranslucent returns false for it.
        //
        // So blending and depth writing ARE one decision for these kinds in Valve's own shaders,
        // which is what this project does. Pinned by DepthWriteConformanceTests against the clauses
        // above rather than left as an assertion in a comment.
        //
        // The $decal key itself is no longer inferred: materialsystem.dll holds the flag-name table
        // as a `const char *` array INDEXED BY BIT POSITION, and $decal sits at index 16 — exactly
        // MATERIAL_VAR_DECAL = (1 << 16) from imaterial.h:372. Confirmed alongside $additive (7),
        // $alphatest (8) and $translucent (21), all from one base. See
        // DecalRenderStateConformanceTests.
        bool marks = _decalMaterials.Contains(materialIndex);

        // `IsAlphaModulating()` makes any of them BT_BLEND (BaseVSShader.cpp, EvaluateBlendRequirements), B973.
        bool blends = Blends(
            marks,
            IsTranslucent(materialIndex, alpha, writes: modulate is not null),
            _additive.Contains(materialIndex),
            _modulate.ContainsKey(materialIndex));

        // A debug wireframe material (B788, B803): `$ignorez` draws with no test and no write, the rest test `LessEqual`.
        ComPtr<ID3D11DepthStencilState> depth = blends ? _decalDepth : _depthWrite;

        if (Wireframe != 0 && _wireframeIgnoresZ.TryGetValue(materialIndex, out bool ignoresZ))
        {
            depth = ignoresZ ? _depthIgnored : _decalDepth;
        }

        if (depth.Handle is not null)
        {
            context.OMSetDepthStencilState(depth, 0);
        }

        SubmitSpans.Lap(SubmitSpan.MaterialBinds);

        if (_material.Handle is null)
        {
            return;
        }

        float[] contents = materialIndex >= 0 && materialIndex < _detailParameters.Count
            ? _detailParameters[materialIndex]
            : NoDetail;

        SkinOffReflection? offSetting =
            materialIndex >= 0 && materialIndex < _genericReflections.Count && SkinOffAtBind
                ? _genericReflections[materialIndex]?[SkinOffSetting]
                : null;

        float[]? genericReflection = offSetting?.Constants;

        if (!DrawDetail || !DrawBumped || genericReflection is not null)
        {
            // Copied rather than mutated: the stored array is the material's, and turning a switch
            // off for one frame must not edit it for every frame after.
            contents = Scratch(contents);

            // **A skin material off the skin shader reflects the generic way** (B720): its tint in linear space, its own
            // contrast, saturation and mask flags, no Fresnel (`vertexlitgeneric_dx9_helper.cpp:1515`, `:717`, `:816-817`,
            // `:1096`). TF2 reloads every material on either switch (`FUN_180018fd0`), so this follows the current value,
            // and takes that setting's own params pass (`SkinOffSetting`).
            genericReflection?.CopyTo(contents, EnvmapSlot);

            if (!DrawDetail)
            {
                contents[2] = -1f;
            }

            if (!DrawBumped)
            {
                contents[8] = 0f;

                // **`mat_bumpmap 0` takes the model out of the skin shader** (B720): `DrawSkin_DX9` only while
                // `UseBumpmapping()` (`vertexlitgeneric_dx9_helper.cpp:1515`), so the generic path draws it, with
                // `$halflambert` alone (`:504`) and no phong or rim, which ride phongControl.z. TF2 reloads every material
                // when the flag changes (`materialsystem.dll` `FUN_180018fd0`, bit 8), so this follows the current value.
                // 3 is skin with `$halflambert` (B722), which keeps the generic path's wrap: 1.
                if (contents[SkinWrapSlot] > 1.5f)
                {
                    contents[SkinWrapSlot] = contents[SkinWrapSlot] > 2.5f ? 1f : 0f;
                }

                contents[PhongSlot] = 0f;

                // **And no bump map's alpha masks the reflection**: with none loaded the bump shader samples
                // TEXTURE_NORMALMAP_FLAT (`:1077`), BGRX `ff 7f 7f` (`materialsystem.dll` 0x18001057f), whose alpha
                // reads 1 (`vertexlit_and_unlit_generic_bump_ps2x.fxc:165-170`), and the non-bump shader has no such mask.
                if (_normalAlphaMaskedModels.Contains(materialIndex) && contents[EnvmapMaskSlot] is > 1.5f and < 2.5f)
                {
                    contents[EnvmapMaskSlot] = 0f;
                }
            }
        }

        // **`mat_specular 0` undefines the envmap only where this setting's params pass tests it** (B720 part 5): the generic
        // VertexLitGeneric and the lightmapped passes, beside a base texture (`vertexlitgeneric_dx9_helper.cpp:214-218`,
        // `lightmappedgeneric_dx9_helper.cpp:166-170`). TF2 reloads every material on the change (`materialsystem.dll`
        // `FUN_180018fd0`, 0x180019429-0x180019477, bit 7), so this follows the current value.
        if (!_cameraSwitches.Specular &&
            (offSetting?.UndefinedWithoutSpecular ?? _undefinedWithoutSpecular.Contains(materialIndex)) &&
            contents[EnvmapPresenceSlot] > 0.5f)
        {
            contents = Scratch(contents);
            contents[EnvmapPresenceSlot] = WithoutTheCube(contents[EnvmapPresenceSlot]);
        }

        // **Mode 5: the error texture is this world face's bump** (B720, `ReadsTheErrorTextureAsItsBump`): the non-bump
        // shader takes it as the normal and its alpha as the mask (`lightmappedgeneric_ps2_3_x.h:214-219`, `:396-399`).
        if (ReadsTheErrorTextureAsItsBump(materialIndex) && contents[EnvmapPresenceSlot] > 0.5f)
        {
            contents = Scratch(contents);
            contents[EnvmapMaskSlot] = 5f;
        }

        // **A model the skin shader never draws loses its envmap where that setting's params pass undefines it** (B720):
        // `mat_bumpmap 0` clears `$normalmapalphaenvmapmask` from a bump map with no warp, and a second mask beside the bump
        // map then undefines the envmap (`vertexlitgeneric_dx9_helper.cpp:173-211`); TF2 reloads on the change (`FUN_180018fd0`).
        if (materialIndex >= 0 && materialIndex < _undefinedBySwitches.Count &&
            (_undefinedBySwitches[materialIndex] & new MaterialSwitches(DrawBumped, _cameraSwitches.Phong).Bit) != 0 &&
            contents[EnvmapPresenceSlot] > 0.5f)
        {
            contents = Scratch(contents);
            contents[EnvmapPresenceSlot] = 0f;
        }

        float cubeReading = CubeReading(byteCube ?? _ownByteCubes.Contains(materialIndex), HdrType);

        if (cubeReading > 0f && contents[EnvmapPresenceSlot] > 0.5f)
        {
            contents = Scratch(contents);
            contents[CubeReadingSlot] = cubeReading;
        }

        // Bound only for a draw that reads it (presence 2 and past it, or -4): the shader samples t20 nowhere else, so a stale
        // view in the slot is never read, and the 123 shipped materials that sample one are all that pay the call.
        if (MathF.Abs(contents[EnvmapPresenceSlot]) > 1.5f && materialIndex >= 0 && materialIndex < _envmapMasks.Count)
        {
            BindTexture(context, EnvmapMaskTextureSlot, _envmapMasks[materialIndex]);
        }

        // **`AlphaModulate` and `ColorModulate` write `$alpha` and `$color` before the bind** (B974; materialsystem.dll
        // `0x1800059d0`, `0x180005e90`), so on such a draw the material's own values are not read: `$color2` is what tints a
        // model, and a proxy below that writes either has the last word on a brush, and on a model only single-threaded.
        _writtenColour = modulate;

        (float Red, float Green, float Blue) resting =
            (contents[ModulationRed], contents[ModulationRed + 1], contents[ModulationRed + 2]);
        _secondColour =
            (materialIndex >= 0 && materialIndex < _secondColourFactors.Count ? _secondColourFactors[materialIndex] : null) ?? resting;

        if (modulate is { } entityColor)
        {
            (float Red, float Green, float Blue, float Alpha) written = (
                _secondColour.Red * entityColor.Red, _secondColour.Green * entityColor.Green, _secondColour.Blue * entityColor.Blue, alpha);

            if (!written.Equals((resting.Red, resting.Green, resting.Blue, contents[ModulationAlpha])))
            {
                contents = Scratch(contents);
                (contents[ModulationRed], contents[ModulationRed + 1], contents[ModulationRed + 2], contents[ModulationAlpha]) = written;
            }
        }

        // **This is the engine's OnBind.** IMaterialProxy has Init, OnBind and Release and no tick,
        // so a proxy runs when its material is bound for a draw — which is here. A material drawn
        // twice evaluates twice; one nothing draws evaluates never.
        if (materialIndex >= 0 && materialIndex < _proxies.Count && _proxies[materialIndex].Count > 0)
        {
            // Copied before writing, for the same reason as the switches above: the stored array is
            // the material's resting state, and a proxy must not bake this frame's value into it.
            contents = Scratch(contents);

            ApplyProxies(
                contents,
                _proxies[materialIndex],
                materialIndex,
                paint,
                burn,

                // **White, not the default triple.** An unset multiplier of (0,0,0) would draw
                // every player black — the neutral-default trap `_white` already sprang once.
                urine ?? (1f, 1f, 1f),
                glow ?? (1f, 1f, 1f),
                conditions);

            if (_modelWritesLast && modulate is { } last)
            {
                (contents[ModulationRed], contents[ModulationRed + 1], contents[ModulationRed + 2], contents[ModulationAlpha]) =
                    (_secondColour.Red * last.Red, _secondColour.Green * last.Green, _secondColour.Blue * last.Blue, alpha);
            }
        }

        // **`SetModulationPixelShaderDynamicState_LinearColorSpace`** (B514, `BaseVSShader.cpp:652-661`): a model
        // shader's modulation colour is a gamma colour, converted per channel as it is handed to the pixel shader —
        // after the proxies above, which write `$color` and `$color2` in the same gamma space. The lightmapped
        // shaders send theirs as it is.
        if (materialIndex >= 0 && materialIndex < _convertsModulation.Count && _convertsModulation[materialIndex])
        {
            contents = Scratch(contents);

            for (int channel = 0; channel < 3; channel++)
            {
                contents[ModulationRed + channel] = ModelMaterialShading.ModulationToLinear(contents[ModulationRed + channel]);
            }
        }

        SubmitSpans.Lap(SubmitSpan.Proxies);

        // **Every array feeding this buffer must be exactly the shader struct's length, and this is
        // the third time that has mattered.** The file already records a buffer created 160 bytes
        // wide against a declared 192 — written and read out of bounds, and it WORKED, because this
        // driver tolerated it.
        //
        // It happened again on 2026-08-27 adding `categoryColour`. Three arrays needed the extra
        // float4 and only two got it: `NoDetail` and the no-detail branch end with `]);` while the
        // WITH-detail branch ends with a bare `]`, so a replace-all matched two of three. Materials
        // carrying a detail texture then copied 64 floats into a 68-float buffer, leaving a tail of
        // whatever the last frame put there — and `Map.WriteDiscard` makes that different every
        // frame. The owner saw it immediately: *"the colors are kinda doing a disco now"*, and
        // *"it actually looks like it might be trying to do more than one debug view at once"*,
        // which is what a garbage float4 read as flags looks like.
        //
        // A comparison per batch is nothing next to a silent corruption that only some drivers
        // punish. Checked here rather than at load because this is the one place every array
        // arrives.
        if (contents.Length != NoDetail.Length)
        {
            throw new InvalidOperationException(
                $"material {materialIndex} carries {contents.Length} constants where the shader " +
                $"declares {NoDetail.Length}; a short array leaves the buffer's tail undefined");
        }

        // **And that the named offsets still point where they say** (B331). The length check above
        // catches an array that grew without the struct; this catches the struct growing without
        // the offsets — which is what happened when `tintControl` was appended after
        // `categoryColour` and the per-batch write, addressed from the END, landed in it.
        //
        // Cheap, and it is a comparison against the one array that IS the struct's shape rather
        // than a second hardcoded number that could drift the same way.
        if (OpaqueDrawSlot + 4 != NoDetail.Length)
        {
            throw new InvalidOperationException(
                $"categoryColour is declared at float {CategoryColourRed} and opaqueDraw at {OpaqueDrawSlot} of {NoDetail.Length}, "
                + "which are no longer the fourth float4 from the end and the last; the shader struct has changed "
                + "and the named offsets have not");
        }

        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_material, 0, Map.WriteDiscard, 0, ref mapped));

        // **Sized from the array rather than from a literal.** It was a hardcoded sixteen floats,
        // which silently truncates the moment the buffer grows — and it grew, by five float4s of
        // texture transform and modulation. A short copy leaves the tail as whatever the previous
        // material wrote, which is the kind of fault that looks like one surface borrowing
        // another's scroll.
        fixed (float* source = contents)
        {
            System.Buffer.MemoryCopy(
                source,
                mapped.PData,
                sizeof(float) * contents.Length,
                sizeof(float) * contents.Length);
        }

        // **The category goes in after the copy, because it belongs to the BATCH** (B219). Two
        // batches of the same material can be different categories — a texture on a wall and on a
        // displacement — so it cannot live in the material's own array, and writing it here rather
        // than into a copy of that array keeps the per-batch cost at four floats instead of an
        // allocation.
        //
        // The last float4 of the struct, which is what `NoDetail` and both built arrays end with.
        if (category is { } which)
        {
            (float Red, float Green, float Blue) colour = CategoryColour(which);

            // **A brush entity's class colour goes on top of its category** (B219, B156). It is
            // brushwork, so it reads grey-blue like any other; the class colour is what says door,
            // lift, areaportal or trigger. Multiplied for the same reason the grid is: each says
            // something the other cannot, and replacing would throw one away.
            if (tint is { } entity)
            {
                colour = (colour.Red * entity.Red, colour.Green * entity.Green, colour.Blue * entity.Blue);
            }

            // **Addressed from a NAMED offset, not from the end of the array** (B331). This read
            // `contents.Length - 4` on the assumption that `categoryColour` is the struct's last
            // float4 — true when it was written, and false the moment `tintControl` was appended
            // after it. The category colour then landed in the tint controls, whose x is read as
            // `$blendtintbybasealpha`: every reflective model took the tint branch with a garbage
            // mask and drew pure white, which the two reflection render tests caught.
            //
            // The offset is derived from the struct rather than from the array's length, so
            // appending another float4 cannot move it again.
            float* target = (float*)mapped.PData;

            target[CategoryColourRed] = colour.Red;
            target[CategoryColourRed + 1] = colour.Green;
            target[CategoryColourRed + 2] = colour.Blue;
            target[CategoryColourRed + 3] = 1f;
        }

        // **An overlay's distance fade, per draw** (lump 60). The engine writes it into the
        // fragment's vertex alpha; this multiplies it into the same `modulation.a` that `$alpha`
        // drives, which the shader already folds into the output alpha. A draw that wrote `$alpha` did so above.
        if (modulate is null)
        {
            ((float*)mapped.PData)[ModulationAlpha] *= alpha;
        }

        // Nothing blends for being a decal (B976), so a marking that is not translucent writes alpha as the wall does.
        ((float*)mapped.PData)[OpaqueDrawSlot] = UsesItsAlpha(materialIndex, alpha, writes: modulate is not null) ? 0f : 1f;
        ((float*)mapped.PData)[OpaqueDrawSlot + 1] = AlphaUnderFog(materialIndex, skin: contents[PhongSlot] > 0.5f);
        ((float*)mapped.PData)[OpaqueDrawSlot + 2] = _distanceAlphas.ContainsKey(materialIndex) ? 1f : 0f;
        ((float*)mapped.PData)[OpaqueDrawSlot + 3] = TakesPaintedAlpha(materialIndex, category) ? 1f : 0f;

        context.Unmap(_material, 0);
        BindDistanceAlpha(context, materialIndex);
        context.PSSetConstantBuffers(1, 1, ref _material);

        // **And to the vertex stage, which now reads it too.** The texture transforms are applied
        // to the coordinate in the vertex shader, as they are in the engine. The remark above this
        // method said this buffer was pixel-only and named the session that cost — so it is bound
        // to both rather than left to be discovered again.
        context.VSSetConstantBuffers(1, 1, ref _material);
        SubmitSpans.Lap(SubmitSpan.MaterialMap, sizeof(float) * contents.Length);
    }

    /// <summary>Draws the additive materials over everything already painted.</summary>
    /// <summary>Draws the translucent materials over the opaque ones, back to front.</summary>
    /// <remarks>
    /// **Sorted per batch, and that is a real limitation rather than an oversight.** A batch is one
    /// material, so two translucent materials overlapping each other resolve by material order
    /// instead of by depth. Sorting per triangle would mean rebuilding the translucent geometry
    /// whenever the camera moves, which is exactly what the camera-matrix design removed - and the
    /// common case here is glass on a wall seen from above, which one ordering handles.
    ///
    /// Far to near means LARGEST depth first: height is inverted into depth, so the ground is far
    /// and a roof is near.
    /// </remarks>
    /// <summary>Does this material blend, and therefore write no depth?</summary>
    /// <param name="marks">It carries <c>$decal</c>.</param>
    /// <param name="translucent">
    /// <see cref="Content.Assets.VmtMaterial.IsTranslucent"/> — <c>$translucent</c>,
    /// <c>$vertexalpha</c> or a fractional <c>$alpha</c>, and NOT <c>$alphatest</c>.
    /// </param>
    /// <param name="additive"><c>$additive</c>.</param>
    /// <param name="modulate">The shader is <c>Modulate</c>.</param>
    /// <remarks>
    /// **Extracted so a conformance test can compare it against Valve's clauses without a GPU.**
    /// The four kinds and their citations are listed at the call site in <c>SetMaterial</c>; the
    /// reason it is one decision rather than two is that Valve's own shaders make it one decision —
    /// <c>cable_dx9.cpp:55</c> sets <c>EnableDepthWrites( false )</c> and <c>EnableBlending( true )</c>
    /// inside a single <c>IS_FLAG_SET( MATERIAL_VAR_TRANSLUCENT )</c>.
    ///
    /// **The clause that carries the weight is the one that is absent**: alpha-tested materials are
    /// not here, so foliage and grates write depth like any opaque surface. Getting that wrong is
    /// invisible on a screenshot and wrecks everything drawn behind a fence.
    /// </remarks>
    internal static bool Blends(bool marks, bool translucent, bool additive, bool modulate) =>
        marks || translucent || additive || modulate;

    /// <summary>Every translucent world run, farthest first.</summary>
    /// <param name="vertices">The uploaded corners, which carry the depth each batch is sorted by.</param>
    /// <param name="batches">The world's own runs.</param>
    /// <param name="translucent">Which material indices blend.</param>
    /// <returns>The runs to issue in <c>DrawTranslucent</c>, back to front.</returns>
    /// <remarks>
    /// **The world's alone.** Static prop runs joined this list for B362 — a blended prop run fell
    /// between the opaque skip and this pass and drew nowhere — until static props became model
    /// draws (B426, D198), whose translucent parts the model passes draw.
    ///
    /// **Sorted once, at upload**, as the world's own were: the order does not depend on the
    /// camera, because a batch's mean depth is a property of its geometry.
    /// </remarks>
    internal static IReadOnlyList<WorldBatch> SortTranslucent(
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        IReadOnlySet<int> translucent)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(translucent);

        return
        [
            .. batches
                .Where(batch => translucent.Contains(batch.MaterialIndex))
                .OrderByDescending(batch => MeanDepth(vertices, batch)),
        ];
    }

    /// <summary>A batch's average depth, for ordering.</summary>
    private static float MeanDepth(IReadOnlyList<WorldVertex> vertices, WorldBatch batch)
    {
        if (batch.VertexCount <= 0)
        {
            return 0f;
        }

        double total = 0;

        for (int at = batch.FirstVertex; at < batch.FirstVertex + batch.VertexCount; at++)
        {
            total += vertices[at].Depth;
        }

        return (float)(total / batch.VertexCount);
    }

    /// <summary>Draws the map's decals over the surfaces they lie on.</summary>
    /// <remarks>
    /// Before the translucent pass, because a decal is part of the surface it sits on rather than
    /// something in front of it: a window should blend over a sign painted on the wall behind it,
    /// not the other way round.
    /// </remarks>
    private void DrawDecals(ComPtr<ID3D11DeviceContext> context)
    {
        IReadOnlyList<WorldBatch> overlays = Overlays ?? [];

        if ((overlays.Count == 0 && _shotDecals.Count == 0) || _decalOffset.Handle is null)
        {
            return;
        }

        DrawOverlayList(context, overlays);

        // **The decals the game put there — bullet holes and the demo's own decal events — after the map's overlays**
        // (B415), from their own buffer because they change while the map plays. *Interpolated order:* both are drawn by
        // the engine's world pass, and which of the two it draws first was not read.
        if (_shotDecals.Count > 0 && _shotDecalBuffer.Handle is not null)
        {
            BindVertices(context, ref _shotDecalBuffer);

            foreach (WorldBatch batch in _shotDecals)
            {
                DrawDecalBatch(context, WireframeDecal(batch));
            }

            EndGammaRun(context);
            BindVertices(context, ref _vertices);
        }

        // Back to the ordinary rasteriser, or everything after this is pulled forward too.
        context.RSSetState(Raster(_bothSides));
    }

    /// <summary>Draws one list of overlay runs from the world buffer with the overlay pass's state — one
    /// <c>RenderOverlays</c> (B457).</summary>
    private void DrawOverlayList(ComPtr<ID3D11DeviceContext> context, IReadOnlyList<WorldBatch> overlays)
    {
        context.RSSetState(Raster(_decalOffset));

        // **Tested, never written (B135).** Set here rather than left to the opaque pass's state,
        // which writes: an overlay that writes depth makes everything drawn afterwards test against
        // a surface that is not there. Nothing after this needs restoring — DrawTranslucent
        // establishes its own state and so does the model pass (B72).
        if (_decalDepth.Handle is null)
        {
            // **Reported, not skipped.** A missing state here silently inherits the opaque pass's
            // — writing depth, comparing with Less — which is the exact defect this pass exists to
            // avoid, and it would look like an overlay bug rather than a wiring one. The first
            // version of this guard returned quietly and cost an evening of reading screenshots.
            DecodeLog.Lost("render", "the overlay depth state was never created; overlays will "
                + "inherit the opaque pass's writing state and occlude what stands in front of them");
        }
        else
        {
            context.OMSetDepthStencilState(_decalDepth, 0);
        }

        // **Blended, because a decal is a stain on a surface rather than a surface of its own.**
        // This pass set the depth bias and no blend state, so every overlay drew fully opaque: a
        // flat coloured square painted over the ground instead of tinting it. The patch under a
        // health pack looked like a placeholder marker, and was read as one for an evening.
        //
        // The engine blends them too - a decal material is translucent, and its alpha is the shape
        // of the stain. Drawn opaque, the transparent surround is painted as solid colour, which
        // is why the squares had hard edges no decal in the game has. The state is set per batch, in
        // DrawDecalBatch, because a modulating decal wants a different one.
        foreach (WorldBatch batch in overlays)
        {
            // **Faded per overlay from the view origin** (lump 60, engine.dll 0x18010a580): past its
            // maximum the engine never queues it. Without an eye there is no distance, so it draws.
            // The ramp itself rides on vertex alpha, so only a shader that reads it shows one (B329).
            float? alpha = batch.Fade is { } fade && _eye is { } eye
                ? fade.DrawnAlpha(eye.X, eye.Y, eye.Z, _vertexAlphaMaterials.Contains(batch.MaterialIndex))
                : 1f;

            if (alpha is { } drawn)
            {
                DrawDecalBatch(context, batch, drawn);
            }
        }

        EndGammaRun(context);
    }

    /// <summary>The diffuse an unlit material is drawn with, the shader's <c>combine.w</c>; zero for a lit one.</summary>
    /// <param name="surface">The material's base texture and flags, or null.</param>
    /// <param name="shader">The material's shader name.</param>
    /// <returns>1 for Modulate, DecalModulate, UnlitGeneric, UnlitTwoTexture and Wireframe (B788); 0 otherwise.</returns>
    /// <remarks>
    /// Modulating shaders read no light (B639, B638): `Modulate` draws through `unlitgeneric_vs20` (modulate_dx9.cpp:186)
    /// and `DecalModulate` sets every light combo to zero (DecalModulate_dx9.cpp:184-191). **One, and no compensation**
    /// (B641). The mod2x arithmetic is the blend's own: these runs draw through a non-sRGB twin of the target, and the
    /// shader writes the gamma texel, so `DST_COLOR, SRC_COLOR` stores `dst · 2s` exactly as Valve's does. The 2^2.2/2
    /// figure this replaced reproduced that on the 2.2 curve only, 2 to 6 levels off toward black.
    /// </remarks>
    internal static float UnlitDiffuseOf(MapTexture? surface, string shader) =>
        Modulates(surface) || !ModelMaterialShading.TakesDiffuseLighting(shader) ? 1f : 0f;

    /// <summary>The non-sRGB twin of each sRGB target view a modulating run may land on, by the view's address.</summary>
    /// <remarks>
    /// **Non-owning** (B641): the owner of each view registers and clears its pair, so a swap chain's back buffer can still
    /// be resized (`ResizeBuffers` fails while any view of the buffer lives). The water and camera targets are this
    /// renderer's own and their twins are in <see cref="_ownedGammaTwins"/>.
    /// </remarks>
    private readonly Dictionary<nint, nint> _gammaTwins = [];

    /// <summary>The twins this renderer created for its own targets, released with it.</summary>
    private readonly List<ComPtr<ID3D11RenderTargetView>> _ownedGammaTwins = [];

    /// <summary>Whether a modulating run found no gamma twin, so the warning is said once.</summary>
    private bool _reportedMissingTwin;

    /// <summary>How many modulating runs found no gamma twin and drew through the sRGB view: a test's tripwire.</summary>
    internal int MissingGammaTwins { get; private set; }

    /// <summary>Registers the non-sRGB twin of an sRGB target view, for modulating runs drawn into it (B641).</summary>
    /// <param name="srgb">The sRGB view the frame is drawn through.</param>
    /// <param name="gamma">A UNORM view of the same resource.</param>
    internal void SetGammaTwin(ComPtr<ID3D11RenderTargetView> srgb, ComPtr<ID3D11RenderTargetView> gamma)
    {
        if (srgb.Handle is not null && gamma.Handle is not null)
        {
            _gammaTwins[(nint)srgb.Handle] = (nint)gamma.Handle;
        }
    }

    /// <summary>Forgets a view's twin, before its owner releases either.</summary>
    /// <param name="srgb">The sRGB view.</param>
    internal void ClearGammaTwin(ComPtr<ID3D11RenderTargetView> srgb)
    {
        if (srgb.Handle is not null)
        {
            _gammaTwins.Remove((nint)srgb.Handle);
        }
    }

    /// <summary>Forgets and releases a twin this renderer created, before its target is replaced (B641 review).</summary>
    /// <param name="srgb">The sRGB view whose twin goes.</param>
    private void ReleaseOwnedGammaTwin(ComPtr<ID3D11RenderTargetView> srgb)
    {
        if (srgb.Handle is null || !_gammaTwins.Remove((nint)srgb.Handle, out nint twin))
        {
            return;
        }

        int at = _ownedGammaTwins.FindIndex(owned => (nint)owned.Handle == twin);

        if (at >= 0)
        {
            _ownedGammaTwins[at].Dispose();
            _ownedGammaTwins.RemoveAt(at);
        }
    }

    /// <summary>The registered non-sRGB twin of a target view, non-owning; a null view where it has none (B711).</summary>
    /// <param name="srgb">The sRGB view a pass draws through.</param>
    /// <returns>The twin, which the caller must not release.</returns>
    internal ComPtr<ID3D11RenderTargetView> GammaTwinOf(ComPtr<ID3D11RenderTargetView> srgb) =>
        srgb.Handle is not null && _gammaTwins.TryGetValue((nint)srgb.Handle, out nint twin)
            ? new ComPtr<ID3D11RenderTargetView> { Handle = (ID3D11RenderTargetView*)twin }
            : default;

    /// <summary>How many gamma twins this renderer holds and maps: its own leak check (B641 review).</summary>
    internal (int Owned, int Mapped) GammaTwinCounts => (_ownedGammaTwins.Count, _gammaTwins.Count);

    /// <summary>The views bound before the open gamma run, or null when none is open (B641).</summary>
    private BoundTarget? _gammaRun;

    /// <summary>Whether a gamma run is still open: false after every public draw, or a later renderer draws into the twin.</summary>
    internal bool GammaRunOpen => _gammaRun is not null;

    /// <summary>The shader's <c>gammaOutput</c>, 1 or 0: immutable, bound to b7 as a run opens and closes.</summary>
    private ComPtr<ID3D11Buffer> _gammaOutputOn;

    private ComPtr<ID3D11Buffer> _gammaOutputOff;

    /// <summary>
    /// Puts a draw of <paramref name="material"/> on the right view (B641): a modulating material on the bound target's
    /// non-sRGB twin, opening a run if none is open; anything else on the original view, closing an open run.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="material">The draw's material.</param>
    /// <remarks>
    /// **A run, not a switch per draw** (B641 review). Consecutive modulating draws share one bind, so a list of overlays
    /// costs one `OMGetRenderTargets` and two `OMSetRenderTargets` rather than that per overlay. Every caller closes the
    /// run with <see cref="EndGammaRun"/> before returning. **The shader encodes only while the twin is bound**
    /// (`gammaOutput`, b7). A target with no twin draws the linear blend, which is too dark toward black by B641's
    /// measure, rather than an sRGB-encoded value through an sRGB view, which would be far too bright. It is counted in
    /// <see cref="MissingGammaTwins"/>.
    /// </remarks>
    private void UseGammaTarget(ComPtr<ID3D11DeviceContext> context, int material)
    {
        if (!_modulate.ContainsKey(material))
        {
            EndGammaRun(context);
            return;
        }

        OpenGammaRun(context);
    }

    /// <summary>Puts what is drawn next on the bound target's non-sRGB twin, if it has one and is not there already.</summary>
    private void OpenGammaRun(ComPtr<ID3D11DeviceContext> context)
    {
        if (_gammaRun is not null)
        {
            return;
        }

        ComPtr<ID3D11RenderTargetView> target = default;
        ComPtr<ID3D11DepthStencilView> depth = default;

        context.OMGetRenderTargets(1u, ref target, ref depth);

        if (target.Handle is null || !_gammaTwins.TryGetValue((nint)target.Handle, out nint twin))
        {
            MissingGammaTwins++;

            if (!_reportedMissingTwin)
            {
                _reportedMissingTwin = true;
                _render.LogWarning("A draw of stored values found no gamma twin for its target and drew the linear blend (B641, B1223)");
            }

            target.Dispose();
            depth.Dispose();
            return;
        }

        // `Handle` set directly: `new ComPtr(pointer)` would take a reference nothing releases.
        context.OMSetRenderTarget(new ComPtr<ID3D11RenderTargetView> { Handle = (ID3D11RenderTargetView*)twin }, depth);
        context.PSSetConstantBuffers(GammaOutputSlot, 1, ref GammaOutputBuffer(on: true));
        _gammaRun = new BoundTarget(target, depth);
    }

    /// <summary>Closes an open gamma run: the original views back, their references released, the encode off.</summary>
    private void EndGammaRun(ComPtr<ID3D11DeviceContext> context)
    {
        if (_gammaRun is not { } restore)
        {
            return;
        }

        context.OMSetRenderTarget(restore.Target, restore.Depth);
        context.PSSetConstantBuffers(GammaOutputSlot, 1, ref GammaOutputBuffer(on: false));
        restore.Target.Dispose();
        restore.Depth.Dispose();
        _gammaRun = null;
    }

    /// <summary>The pixel shader's constant slot for <c>gammaOutput</c>.</summary>
    private const uint GammaOutputSlot = 7;

    /// <summary>One of the two immutable <c>gammaOutput</c> buffers, made on first use.</summary>
    private ref ComPtr<ID3D11Buffer> GammaOutputBuffer(bool on)
    {
        ref ComPtr<ID3D11Buffer> buffer = ref on ? ref _gammaOutputOn : ref _gammaOutputOff;

        if (buffer.Handle is null)
        {
            float* value = stackalloc float[4] { on ? 1f : 0f, 0f, 0f, 0f };
            BufferDesc description = new()
            {
                ByteWidth = 16,
                Usage = Usage.Immutable,
                BindFlags = (uint)BindFlag.ConstantBuffer,
            };
            SubresourceData data = new() { PSysMem = value };

            SilkMarshal.ThrowHResult(_device.CreateBuffer(in description, in data, ref buffer));
        }

        return ref buffer;
    }

    /// <summary>The views bound before a gamma run, holding the references <c>OMGetRenderTargets</c> added.</summary>
    private readonly record struct BoundTarget(ComPtr<ID3D11RenderTargetView> Target, ComPtr<ID3D11DepthStencilView> Depth);

    /// <summary>Whether a material is drawn by `Modulate` or `DecalModulate`, whose colour multiplies the framebuffer.</summary>
    /// <param name="surface">The material's base texture and flags, or null.</param>
    /// <returns>True for either modulating shader, whatever else the material declares (B635).</returns>
    private static bool Modulates(MapTexture? surface) => surface is { IsModulate: true } or { IsModulateTwice: true };

    /// <summary>Fog mode 2: no fog, <c>MATERIAL_VAR_NOFOG</c>: <c>$nofog</c> (B1233) and the <c>Wireframe</c> shader (B788).</summary>
    internal const float FogModeNone = 2f;

    /// <summary>Fog mode 3: toward the grey times the tone-map scale, the factor as it is (`Modulate`, B637).</summary>
    internal const float FogModeGrey = 3f;

    /// <summary>Fog mode 4: toward the grey unscaled, the factor through `pow( f, 0.4 )` first (`DecalModulate`, B637).</summary>
    internal const float FogModeDecalGrey = 4f;

    /// <summary>
    /// A material's fog mode (B139), the shader constant's <c>tintControl.z</c>: 0 fog colour, 1 black, 2 none, 3 Modulate's
    /// grey, 4 DecalModulate's (B637).
    /// </summary>
    /// <param name="surface">The material's base texture and flags, or null.</param>
    /// <param name="shader">The material's shader name, which tells `DecalModulate` from `Modulate`.</param>
    /// <returns><see cref="FogModeNone"/> for one with <c>$nofog</c>, <see cref="FogModeDecalGrey"/> for DecalModulate,
    /// <see cref="FogModeGrey"/> for any other modulating material, <see cref="FogModeNone"/> for the <c>Wireframe</c> shader, 1 for an additive one, else 0.</returns>
    /// <remarks>
    /// **Both fog branches take a modulating material now**, the water's height fog included, and each scales by
    /// <see cref="ToneMapScaleNoneOf"/>, not by the mode: <c>ModulateFogConformanceTests</c> holds the height branch unscaled.
    /// </remarks>
    internal static float FogModeOf(MapTexture? surface, string? shader) => surface switch
    {
        // `DefaultFog` and every `FogTo…` ask `MATERIAL_VAR_NOFOG` first (`stdshader_dx9.dll` 0x180062b70, 0x180062d90 to 0x180062e90, B1233).
        { IsNoFog: true } => FogModeNone,
        _ when Modulates(surface) => VmtMaterial.IsDecalModulateShader(shader) ? FogModeDecalGrey : FogModeGrey,

        // The `Wireframe` shader sets `MATERIAL_VAR_NOFOG` (`wireframe_dx9.cpp:36`, B788).
        _ when shader?.StartsWith("Wireframe", StringComparison.OrdinalIgnoreCase) == true => FogModeNone,
        { IsAdditive: true } => 1f,
        _ => 0f,
    };

    /// <summary>A material's tone-map type, <c>tintControl.w</c>: 1 or 2 <c>TONEMAP_SCALE_NONE</c>, 0 <c>TONEMAP_SCALE_LINEAR</c> (B635).</summary>
    /// <param name="surface">The material's base texture and flags, or null.</param>
    /// <param name="shader">Its shader.</param>
    /// <returns>1 for DecalModulate and 2 for Modulate, whose colour multiplies the framebuffer rather than lighting it; Modulate's goes to a gray by its alpha (B1290).</returns>
    /// <remarks>Both modulating shaders end in <c>FinalOutput( …, TONEMAP_SCALE_NONE )</c> (modulate_ps2x.fxc:37,
    /// decalmodulate_ps2x.fxc:44).</remarks>
    internal static float ToneMapScaleNoneOf(MapTexture? surface, string? shader)
    {
        if (!Modulates(surface))
        {
            return 0f;
        }

        return VmtMaterial.IsDecalModulateShader(shader) ? 1f : 2f;
    }

    /// <summary>The world's placed decals, drawn after the overlays; rebuilt when the decal list changes.</summary>
    private IReadOnlyList<WorldBatch> _shotDecals = [];

    /// <summary>The placed decals on brush entities, in the same buffer, drawn after the props pass that draws those entities.</summary>
    private IReadOnlyList<WorldBatch> _shotEntityDecals = [];

    /// <summary>
    /// The decals on brush entities, after the entities — `R_DrawBrushModel` draws a model's decals right after its surfaces, so
    /// a door drawn in the model pass would cover them if they went with the world's. The caller restores its own depth state.
    /// </summary>
    /// <param name="context">The device context, after the opaque models.</param>
    public void DrawEntityDecals(ComPtr<ID3D11DeviceContext> context)
    {
        if (_shotEntityDecals.Count == 0 || _shotDecalBuffer.Handle is null || _decalOffset.Handle is null || _decalDepth.Handle is null)
        {
            return;
        }

        // The frame's ropes and opaque sprites are drawn before these, by a renderer that binds its own shaders (B1007).
        BindPipeline(context);

        // Their corners are already where the entity stands, so no model transform — and no ambient cube, so a lit one
        // keeps the lightmap.
        SetModel(context, ModelIdentity);

        context.RSSetState(Raster(_decalOffset));
        context.OMSetDepthStencilState(_decalDepth, 0);

        BindVertices(context, ref _shotDecalBuffer);

        foreach (WorldBatch batch in _shotEntityDecals)
        {
            DrawDecalBatch(context, WireframeDecal(batch));
        }

        EndGammaRun(context);
        BindVertices(context, ref _vertices);
        context.RSSetState(Raster(_bothSides));
    }

    /// <summary>The placed decals' corners, a dynamic buffer grown as the pool fills.</summary>
    private ComPtr<ID3D11Buffer> _shotDecalBuffer;

    /// <summary>How many corners <see cref="_shotDecalBuffer"/> holds.</summary>
    private int _shotDecalCapacity;

    /// <summary>Replaces the world's placed decals — `r_decals` of them at most, so the buffer stays small.</summary>
    /// <param name="device">Device to grow the buffer on.</param>
    /// <param name="context">Context to write it through.</param>
    /// <param name="vertices">Every placed decal's triangles, grouped by material.</param>
    /// <param name="batches">One run per material, into <paramref name="vertices"/>.</param>
    /// <param name="entityBatches">The runs on brush entities, into <paramref name="vertices"/>, drawn after the props pass.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void UploadShotDecals(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        IReadOnlyList<WorldBatch> entityBatches)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(entityBatches);

        _shotDecals = vertices.Count == 0 ? [] : batches;
        _shotEntityDecals = vertices.Count == 0 ? [] : entityBatches;

        if (vertices.Count == 0)
        {
            return;
        }

        if (vertices.Count > _shotDecalCapacity)
        {
            if (_shotDecalBuffer.Handle is not null)
            {
                _shotDecalBuffer.Dispose();
                _shotDecalBuffer = default;
            }

            // Doubled, so a filling pool reallocates a handful of times rather than on every new decal.
            _shotDecalCapacity = Math.Max(vertices.Count, _shotDecalCapacity * 2);

            BufferDesc description = new()
            {
                ByteWidth = (uint)(_shotDecalCapacity * VertexStride),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.VertexBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref _shotDecalBuffer));
        }

        MappedSubresource mapped = default;

        // Packed straight into the mapped buffer: no array per frame (finding 80).
        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_shotDecalBuffer, 0, Map.WriteDiscard, 0, ref mapped));
        PackInto(vertices, new Span<float>(mapped.PData, _shotDecalCapacity * (VertexStride / sizeof(float))));
        context.Unmap(_shotDecalBuffer, 0);
    }

    /// <summary>The model decals being drawn, a dynamic buffer shared by every model and grown as needed.</summary>
    private ComPtr<ID3D11Buffer> _modelDecalBuffer;

    /// <summary>Whether the first model decal draw has been reported.</summary>
    private bool _reportedModelDecals;

    /// <summary>How many corners <see cref="_modelDecalBuffer"/> holds.</summary>
    private int _modelDecalCapacity;

    /// <summary>Draws one model's decals, right after the model and with its bones — `CStudioRender::DrawModel`'s order.</summary>
    /// <param name="device">Device to grow the buffer on.</param>
    /// <param name="context">The device context; the model's bones must already be set.</param>
    /// <param name="vertices">The decal's corners: the model's own vertices, carrying the decal's UV and material.</param>
    /// <param name="batches">One run per decal material, into <paramref name="vertices"/>.</param>
    /// <param name="bones">How many bones skin the model, or zero.</param>
    /// <param name="light">The cube the decals are lit by: the model's own, or a static prop's decal light (B642).</param>
    /// <param name="sun">The sun reaching them, or null.</param>
    /// <param name="locals">The lamps reaching them, or null.</param>
    /// <param name="placement">Where a model with no bones stands, for decals held in its own space; null where bones or the world place them.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The world decal pass's state** — the decal depth bias, tested and never written, and each material's own blend
    /// (`DrawDecalBatch`) — with the model path's skinning. The caller restores its own depth and raster state after.
    /// </remarks>
    public void DrawModelDecals(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        int bones,
        AmbientCube? light = null,
        SunLight? sun = null,
        IReadOnlyList<LocalLight>? locals = null,
        float[]? placement = null)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);

        if (vertices.Count == 0 || _decalOffset.Handle is null || _decalDepth.Handle is null)
        {
            return;
        }

        if (vertices.Count > _modelDecalCapacity)
        {
            if (_modelDecalBuffer.Handle is not null)
            {
                _modelDecalBuffer.Dispose();
                _modelDecalBuffer = default;
            }

            _modelDecalCapacity = Math.Max(vertices.Count, _modelDecalCapacity * 2);

            BufferDesc description = new()
            {
                ByteWidth = (uint)(_modelDecalCapacity * VertexStride),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.VertexBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, null, ref _modelDecalBuffer));
        }

        MappedSubresource mapped = default;

        // Packed straight into the mapped buffer: no array per model per frame (finding 80).
        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_modelDecalBuffer, 0, Map.WriteDiscard, 0, ref mapped));
        PackInto(vertices, new Span<float>(mapped.PData, _modelDecalCapacity * (VertexStride / sizeof(float))));
        context.Unmap(_modelDecalBuffer, 0);

        BindVertices(context, ref _modelDecalBuffer);
        context.RSSetState(Raster(_decalOffset));
        context.OMSetDepthStencilState(_decalDepth, 0);

        // **Lit by the model's cube and lamps** (B642): studiorender lights a decal with the draw's cube and local lights
        // (`studiorender.dll` `0x18000a880`), or under the state the engine set for it (`engine.dll` `0x1800eb5e0`), and
        // its corners are white (`0x1800096c0`). Without a cube a VertexLitGeneric decal took the atlas's white texel.
        // DecalModulate ignores all of it: an unlit material's light is `combine.w`.
        SetModel(context, placement ?? ModelIdentity, light, sun, bones: bones, locals: locals);

        if (!_reportedModelDecals)
        {
            _reportedModelDecals = true;

            WorldBatch first = batches[0];

            _render.LogInformation(
                "{Message}",
                $"model decals drawn: {vertices.Count} corners in {batches.Count} runs over {bones} bones; material " +
                $"{first.MaterialIndex} of {_textures.Count}, modulating {_modulate.GetValueOrDefault(first.MaterialIndex)}, " +
                $"textured {first.MaterialIndex < _textures.Count && _textures[first.MaterialIndex].Handle is not null}");
        }

        // The B597 cap reaches these too, because they draw inside the model pass; world decals share DrawDecalBatch
        // and are not the control's.
        foreach (WorldBatch batch in batches)
        {
            DrawDecalBatch(context, batch, cap: ModelVertexCap);
        }

        EndGammaRun(context);
        context.RSSetState(Raster(_bothSides));
    }

    /// <summary>The identity placement a skinned model's decal draws with, its bones carrying it.</summary>
    private static readonly float[] ModelIdentity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];

    /// <summary>Draws one decal run with its material's textures, in whatever vertex buffer is bound.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="batch">The run.</param>
    /// <param name="alpha">The overlay fade.</param>
    /// <param name="cap">The B597 vertex cap, model decals only; null draws the run whole (<see cref="ModelVertexClamp"/>).</param>
    private void DrawDecalBatch(ComPtr<ID3D11DeviceContext> context, WorldBatch batch, float alpha = 1f, int? cap = null)
    {
        // **And its polygon offset, which is the shader's too**: DecalModulate requests
        // SHADER_POLYOFFSET_DECAL (DecalModulate_dx9.cpp:67); plain Modulate does not (no EnablePolyOffset in
        // modulate_dx9.cpp's shadow state, :139-211), nor does LightmappedGeneric (shaderapidx9 0x180014600 applies it).
        // Until B635's review 4 every modulating material took it here, plain Modulate included.
        ComPtr<ID3D11RasterizerState> raster =
            _decalPolyOffsetMaterials.Contains(batch.MaterialIndex) && _decalPolyOffset.Handle is not null ? _decalPolyOffset : _decalOffset;

        if (!BindDecalRun(context, batch, raster, alpha) || ModelVertexClamp.Suppresses(cap))
        {
            return;
        }

        // The caller closes the run (EndGammaRun), so consecutive modulating batches share one bind.
        UseGammaTarget(context, batch.MaterialIndex);
        DrawCorners(context, ModelVertexClamp.Apply(batch.VertexCount, cap), batch.FirstVertex);
    }

    /// <summary>Binds one decal-style run's material, textures, blend and rasteriser, for the caller to draw.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="batch">The run.</param>
    /// <param name="raster">The solid state the run draws with; its wireframe twin for a line-fill material.</param>
    /// <param name="alpha">The overlay fade.</param>
    /// <returns>False for a material outside the table, which binds and draws nothing.</returns>
    private bool BindDecalRun(
        ComPtr<ID3D11DeviceContext> context, WorldBatch batch, ComPtr<ID3D11RasterizerState> raster, float alpha)
    {
        if (batch.MaterialIndex < 0 || batch.MaterialIndex >= _textures.Count)
        {
            return false;
        }

        // **Per material, as the shader declares it on bind**: a bullet hole is `DecalModulate`, whose
        // `BlendFunc( DST_COLOR, SRC_COLOR )` doubles the product (`DecalModulate_dx9.cpp:67`). **Nothing blends for being a
        // decal** (B976): an additive one adds, and one that is not translucent is painted whole.
        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        context.RSSetState(Raster(raster, batch.MaterialIndex));
        context.OMSetBlendState(BlendOf(batch.MaterialIndex), factor, 0xFFFFFFFF);

        ComPtr<ID3D11ShaderResourceView> still =
            _textures[batch.MaterialIndex].Handle is not null
                ? _textures[batch.MaterialIndex]
                : _white;

        ComPtr<ID3D11ShaderResourceView> texture = still;

        SetMaterial(context, batch.MaterialIndex, batch.Category, alpha: alpha);

        // A decal's second texture, on the same rule as everything else: the real one when the
        // material names it, and the base otherwise so a mix stays an identity.
        ComPtr<ID3D11ShaderResourceView> second =
            batch.MaterialIndex < _blendTextures.Count &&
            _blendTextures[batch.MaterialIndex].Handle is not null
                ? _blendTextures[batch.MaterialIndex]
                : texture;

        // The same lookup as every other path, for the same reason models needed it: `_white`
        // is the missing-material chequer, so binding it as a detail paints magenta squares
        // onto any material whose combine mode is not −1. No decal in the corpus has been seen
        // to declare one — this is the second instance of one fault, fixed with it rather than
        // left to be found again from a screenshot.
        ComPtr<ID3D11ShaderResourceView> stillDetail =
            batch.MaterialIndex < _details.Count &&
            _details[batch.MaterialIndex].Handle is not null
                ? _details[batch.MaterialIndex]
                : _white;

        // **The animated frame outranks the still one** (B342): for a material running
        // `AnimatedTexture` on `$detail`, the still texture IS frame zero.
        ComPtr<ID3D11ShaderResourceView> detail =
            DetailFrame(batch.MaterialIndex, stillDetail);

        ComPtr<ID3D11ShaderResourceView> bump = BumpOf(batch.MaterialIndex);

        texture = AnimationFrame(batch.MaterialIndex, texture);

        BindTexture(context, 0, texture);
        BindTexture(context, 2, second);
        BindTexture(context, 3, detail);
        BindTexture(context, 4, bump);
        BindOwnCube(context, batch.MaterialIndex);
        BindBlendModulation(context, batch.MaterialIndex);

        return true;
    }

    /// <summary>An engine debug wireframe material while <c>mat_wireframe</c> is on, or null when off or not loaded (B803).</summary>
    /// <param name="path">One of <see cref="MapAssets.EngineWireframes"/>' paths.</param>
    /// <returns>Its index in the material table.</returns>
    private int? EngineWireframe(string path) =>
        Wireframe != 0 && _engineWireframes.TryGetValue(path, out WireframeMaterial wire) ? wire.Material : null;

    /// <summary>The material a world or brush surface is outlined with under <c>mat_wireframe</c>, or null (B803).</summary>
    /// <remarks>
    /// `engine.dll` `FUN_1800dc720`: `debugworldwireframezbuffer` (`0x18069b3e8`) when the value is 2, else
    /// `debugworldwireframe` (`0x18069b3e0`). The value 3 draws each face's polygon outline with the latter instead
    /// (`FUN_1800e6780`, a line list of the face's own edges), which <see cref="DrawQueuedWireframes"/> draws from the outline.
    /// </remarks>
    private int? SurfaceWireframe() =>
        EngineWireframe(Wireframe == 2 ? MapAssets.WorldWireframeZBufferPath : MapAssets.WorldWireframePath);

    /// <summary>The run to draw for a world decal: itself, or under <c>mat_wireframe</c> the same run with <c>debugdecalwireframe</c> (B803).</summary>
    /// <remarks>
    /// `engine.dll` `FUN_1800c6210` (`0x1800c62fe`-`0x1800c631f`, `0x1800c6a21`) and `FUN_18011aa60` (`0x18011abf0`-`0x18011ac22`,
    /// `0x18011b07b`) record the decal's material as `0x18069b3f8` in place of its own when `sv_cheats` and `mat_wireframe` are set:
    /// replaced, not overlaid.
    /// </remarks>
    private WorldBatch WireframeDecal(WorldBatch batch) =>
        EngineWireframe(MapAssets.DecalWireframePath) is { } wire ? batch with { MaterialIndex = wire } : batch;

    /// <summary>Queues a drawn world or brush run for its wireframe outline (B803); nothing while <c>mat_wireframe</c> is off.</summary>
    private void QueueSurfaceWireframe(WorldBatch batch)
    {
        // The off path is this one comparison per surface (B803 review 1, cost).
        if (Wireframe != 0 && SurfaceWireframe() is { } wire)
        {
            _wireframeQueue.Add((batch with { MaterialIndex = wire }, batch.MaterialIndex));
        }
    }

    /// <summary>Draws the queued wireframe runs over what the pass drew, then hands the pass's state back (B803).</summary>
    /// <remarks>
    /// **After every surface of the pass, as the engine overlays a whole list** (`Shader_DrawChains`, `FUN_1800e39d0`, calls
    /// `FUN_1800dc720` after the chains; the brush model and translucent paths likewise), so a later surface never covers an
    /// earlier one's edges. Each run binds as a decal run does, its material's own blend and depth (<c>SetMaterial</c>), its
    /// line fill from <see cref="Raster"/>, and its own rasteriser: <see cref="WireframeRaster"/>. Under 3 a world or brush
    /// run draws its faces' outline instead (<see cref="DrawsOutline"/>).
    /// </remarks>
    /// <param name="context">The device context.</param>
    /// <param name="outline">The bound vertex buffer's face outline, or a null handle where it has none.</param>
    /// <param name="faces">The buffer's faces, to leave a brush entity's back faces out of its outline, or null.</param>
    /// <param name="placement">The model's placement, to move the eye into the faces' space; read only with <paramref name="faces"/>.</param>
    /// <param name="cap">The B597 vertex cap the pass's own draws took, or null.</param>
    /// <remarks>
    /// The eye is moved into the model's space once, and only when an outline with faces draws (review 3, Grok): the
    /// inverse is a 4×4 one, and the values 1 and 2, and every run without an outline, need none.
    /// </remarks>
    private void DrawQueuedWireframes(
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<ID3D11Buffer> outline,
        FacePlane[]? faces = null,
        float[]? placement = null,
        int? cap = null)
    {
        if (_wireframeQueue.Count == 0)
        {
            return;
        }

        System.Numerics.Vector3? eye = null;
        bool eyeRead = false;

        foreach ((WorldBatch batch, int source) in _wireframeQueue)
        {
            if (!BindDecalRun(context, batch, WireframeRaster(batch.MaterialIndex), 1f) || ModelVertexClamp.Suppresses(cap))
            {
                continue;
            }

            UseGammaTarget(context, batch.MaterialIndex);

            if (DrawsOutline(batch) && outline.Handle is not null)
            {
                if (!eyeRead && faces is not null && placement is not null)
                {
                    eye = ModelEye(placement, _eye);
                    eyeRead = true;
                }

                DrawOutline(context, batch, outline, faces, eye, cap, IsBlendedMaterial(source), _noCull.Contains(source));
            }
            else
            {
                DrawCorners(context, ModelVertexClamp.Apply(batch.VertexCount, cap), batch.FirstVertex);
            }
        }

        _wireframeQueue.Clear();
        EndGammaRun(context);

        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
        context.RSSetState(Raster(_bothSides));
    }

    /// <summary>
    /// The runs <see cref="DrawQueuedWireframes"/> draws next, each already carrying its wireframe material, beside the
    /// surface's own material (review 3: a translucent or <c>$nocull</c> face is culled by the other rule).
    /// </summary>
    /// <remarks>
    /// **The surface's own, not the one drawn** (review 4, Fable): the cull reads the surface's flags (`FUN_1800dbdb0`
    /// reads `0x20`, `0x200` and `0x40` off the surface record, `FUN_1800df1a0` the same `0x20`), which the engine sets
    /// from the surface's own material when the map loads, so a skin or an entity's material override, which changes only
    /// what is bound, does not move a surface between the rules. The pass filter's choice of material is a separate
    /// question this does not answer. *Read*: `0x200` is NOCULL, set from the material's <c>$nocull</c> (B457,
    /// `0x1800fa3d0`). *Not read*: that `0x20` (translucent) and `0x40` (plane-back) are set at load the same way, from
    /// the surface's own material and plane.
    /// </remarks>
    private readonly List<(WorldBatch Run, int Source)> _wireframeQueue = [];

    /// <summary>The rasteriser a debug wireframe material draws with: its own shader's, not a decal pass's (B803 review 1).</summary>
    /// <param name="material">The debug wireframe material.</param>
    /// <returns>
    /// Back faces culled, with <c>SHADER_POLYOFFSET_DECAL</c>'s terms for a <c>$decal</c> material and no bias for the rest.
    /// </returns>
    /// <remarks>
    /// **Read** (`stdshader_dx9.dll` of the 2026-10-07 install, `0x180063340`, shaderlib's `SetInitialShadowState`, which every
    /// shader's shadow pass starts from): the material's flags word drives it, `MATERIAL_VAR_IGNOREZ` (bit 15) turning the
    /// depth test and writes off, `MATERIAL_VAR_DECAL` (bit 16) calling `EnablePolyOffset( 1 )` (`SHADER_POLYOFFSET_DECAL`)
    /// and turning writes off, `MATERIAL_VAR_NOCULL` (bit 13) turning culling off, and `MATERIAL_VAR_WIREFRAME` (bit 28)
    /// `PolyMode( FRONT_AND_BACK, LINE )` — the `IShaderShadow` slots `+0x18`, `+0x10`, `+0x20`, `+0xa0` and `+0x98`, in
    /// `ishadershadow.h`'s order. No debug wireframe VMT says `$nocull`, so every one culls its back faces; the shader is
    /// VertexLitGeneric's helper, which requests no offset of its own. Until review 1 every queued run took the overlay
    /// pass's slope-only bias (<see cref="DecalState.SlopeScaledBias"/>), which none of them asks for. The unbiased state is
    /// <c>_waterCull</c>, which is the plain back cull, apart from the model cull's <c>TF2VIEW_MODEL_CULL</c> experiment.
    /// </remarks>
    private ComPtr<ID3D11RasterizerState> WireframeRaster(int material) =>
        _decalMaterials.Contains(material) && _decalPolyOffset.Handle is not null ? _decalPolyOffset : _waterCull;

    /// <summary>Binds a brush material's own cube to slot 5, null handle included (B669).</summary>
    /// <remarks>
    /// `BindTexture( SHADER_SAMPLER2, info.m_nEnvmap )` runs on every draw of the shader (lightmappedgeneric_dx9_helper.cpp:876).
    /// The blended and decal passes bound none, so a translucent pane reflected the cube of whichever run drew last: on the
    /// far pane its neighbour's, and a fit of the frame says so to three digits.
    ///
    /// **Bound for every draw, not only the reflecting ones.** A slot keeps what was set last, and a null view makes it empty, not stale.
    /// </remarks>
    private void BindOwnCube(ComPtr<ID3D11DeviceContext> context, int material)
    {
        ComPtr<ID3D11ShaderResourceView> reflection =
            material >= 0 && material < _cubemaps.Count ? _cubemaps[material] : default;

        BindTexture(context, CubeSlot, reflection);
    }

    /// <summary>Binds a material's <c>$blendmodulatetexture</c> to slot 15, null handle included.</summary>
    /// <remarks>
    /// Every path that draws a material sets it, so one whose <c>combine.z</c> is 1 never samples the previous draw's
    /// mask; the shader reads the slot only under that flag.
    /// </remarks>
    private void BindBlendModulation(ComPtr<ID3D11DeviceContext> context, int material)
    {
        ComPtr<ID3D11ShaderResourceView> mask =
            material >= 0 && material < _blendModulations.Count ? _blendModulations[material] : default;

        BindTexture(context, 15, mask);

        // `$bumpmap2` rides with it, to slot 16, for the same reason: the three world draws that bind one bind the other.
        ComPtr<ID3D11ShaderResourceView> second =
            material >= 0 && material < _bumps2.Count ? _bumps2[material] : default;

        BindTexture(context, 16, second);
    }

    private void DrawTranslucent(ComPtr<ID3D11DeviceContext> context)
    {
        if (_sortedTranslucent.Count == 0 || _alphaBlend.Handle is null)
        {
            return;
        }

        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        if (_depthReadOnly.Handle is not null)
        {
            context.OMSetDepthStencilState(_depthReadOnly, 0);
        }

        // Per run, since B635 sorted modulating runs in among the translucent ones, each with its own blend.
        foreach (WorldBatch batch in _sortedTranslucent)
        {
            // No water sort-group filter here: every uploaded world run has SortGroup -1, so it could never fire; the engine
            // does filter by group (0x1800e4fd0) and this fallback does not, B640.
            context.OMSetBlendState(BlendOf(batch.MaterialIndex), factor, 0xFFFFFFFF);
            context.RSSetState(BlendedRaster(batch.MaterialIndex));
            DrawBlendedBatch(context, batch);
        }

        EndGammaRun(context);
        context.RSSetState(Raster(_bothSides));

        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
    }

    private void DrawAdditive(ComPtr<ID3D11DeviceContext> context)
    {
        if (_additive.Count == 0 || _addBlend.Handle is null)
        {
            return;
        }

        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        foreach (WorldBatch batch in _batches)
        {
            if (_additive.Contains(batch.MaterialIndex))
            {
                context.OMSetBlendState(BlendOf(batch.MaterialIndex), factor, 0xFFFFFFFF);
                context.RSSetState(BlendedRaster(batch.MaterialIndex));
                DrawBlendedBatch(context, batch);
            }
        }

        // Back to ordinary painting, or every later frame keeps adding.
        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
        context.RSSetState(Raster(_bothSides));
    }

    /// <summary>Binds one blended world run's material and textures and draws it; the caller set the blend state.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="batch">The run.</param>
    private void DrawBlendedBatch(ComPtr<ID3D11DeviceContext> context, WorldBatch batch)
    {
        // **A translucent displacement draws `debug/debugwireframe` alone too** (B803 review 1, Sonnet): the translucent
        // path `FUN_1800e61d0` hands its displacements to `FUN_1800c73a0` with its last argument 0, which asks
        // `FUN_1800c1240` for the debug flag and reaches `FUN_1800c2140`, the same per-displacement draw as the opaque one.
        // The surfaces it hands `FUN_1800dc720` are its list before the displacements are added, so no outline either.
        if (batch.Category is SurfaceCategory.Terrain && EngineWireframe(MapAssets.DisplacementWireframePath) is { } terrain)
        {
            _wireframeQueue.Add((batch with { MaterialIndex = terrain }, batch.MaterialIndex));
            return;
        }

        if (_clear.Contains(batch.MaterialIndex))
        {
            QueueSurfaceWireframe(batch);
            return;
        }

        if (batch.MaterialIndex >= _textures.Count ||
            _textures[batch.MaterialIndex].Handle is null)
        {
            return;
        }

        ComPtr<ID3D11ShaderResourceView> texture = _textures[batch.MaterialIndex];

        ComPtr<ID3D11ShaderResourceView> stillDetail =
            batch.MaterialIndex < _details.Count &&
            _details[batch.MaterialIndex].Handle is not null
                ? _details[batch.MaterialIndex]
                : _white;

        SetMaterial(context, batch.MaterialIndex, batch.Category);

        // **The animated frame outranks the still one** (B342), and is chosen AFTER the chain
        // has run (B343): for a material running `AnimatedTexture` on `$detail`, the still
        // texture IS frame zero, and the frame itself is a variable the chain writes.
        ComPtr<ID3D11ShaderResourceView> detail =
            DetailFrame(batch.MaterialIndex, stillDetail);

        texture = AnimationFrame(batch.MaterialIndex, texture);

        BindTexture(context, 0, texture);
        BindTexture(context, 2, texture);
        BindTexture(context, 3, detail);

        // **Every run, additive too**: a brush face's frame now has `tangent.w != 0` (B669), so the shader reads slot 4, and an additive run
        // that skipped this read the last run's bump: the same fault as the cube.
        ComPtr<ID3D11ShaderResourceView> bump = BumpOf(batch.MaterialIndex);

        BindTexture(context, 4, bump);

        BindOwnCube(context, batch.MaterialIndex);

        // The caller closes the run (EndGammaRun), so consecutive modulating runs share one bind.
        UseGammaTarget(context, batch.MaterialIndex);
        DrawCorners(context, batch.VertexCount, batch.FirstVertex);

        // Outlined after the pass, as the translucent surfaces are (`FUN_1800e61d0` calls `FUN_1800dc720`, B803).
        QueueSurfaceWireframe(batch);
    }

    /// <summary>The visible translucent and additive world runs by leaf place, or null to draw them all at once.</summary>
    /// <remarks>
    /// Set by <c>Device3D</c> from <c>WorldCulling.BlendedRuns</c> beside <see cref="VisibleBatches"/>; null for a map
    /// that cannot be culled, which keeps <see cref="DrawTranslucentWorld"/> (B426).
    /// </remarks>
    public TranslucentLeafRuns? TranslucentLeaves { get; set; }

    /// <summary>Whether a material draws in the translucent pass — translucent, additive or modulating.</summary>
    /// <param name="material">The material index.</param>
    /// <returns>True for a blended material.</returns>
    /// <remarks>Modulating since B635: a `Modulate` brush was skipped by neither pass and drew opaque.</remarks>
    public bool IsBlendedMaterial(int material) =>
        _translucent.Contains(material) || _additive.Contains(material) || _modulate.ContainsKey(material);

    /// <summary>The rasteriser a translucent-world run draws with: the decal polygon offset for a shader that asks for it.</summary>
    /// <param name="material">The material index.</param>
    /// <returns>The run's cull (<see cref="SideOf"/>) with `SHADER_POLYOFFSET_DECAL` added for DecalModulate (DecalModulate_dx9.cpp:67).</returns>
    /// <remarks>
    /// **A DecalModulate brush face** (B635 review): the shader's own offset is what keeps a face flush with another in
    /// front of it. Only DecalModulate asks for it; plain Modulate does not, on this path or the overlay path.
    /// </remarks>
    private ComPtr<ID3D11RasterizerState> BlendedRaster(int material) => Raster(WithDecalOffset(SideOf(material), material), material);

    /// <summary>The rasteriser an opaque world run draws with (B1208).</summary>
    /// <param name="material">The material index.</param>
    private ComPtr<ID3D11RasterizerState> WorldRaster(int material) => Raster(WithDecalOffset(SideOf(material), material), material);

    /// <summary>
    /// Which sides of a world surface show: the one it faces, as `MATERIAL_CULLMODE_CCW` leaves it (`imaterialsystem.h:180`) and `R_DrawLeaf`'s plane
    /// test does before it, or both for `$nocull` (`MATERIAL_VAR_NOCULL`, `imaterial.h:369`). A camera inside a wall sees out through it.
    /// </summary>
    /// <param name="material">The material index.</param>
    private ComPtr<ID3D11RasterizerState> SideOf(int material) => _noCull.Contains(material) ? _bothSides : _waterCull;

    /// <summary>The blend a material declares, on every path that draws one: world, model, overlay and decal (B976).</summary>
    /// <param name="material">The material index.</param>
    /// <param name="alpha">The entity's own alpha, `IsAlphaModulating()` below one.</param>
    /// <param name="writes">Whether the draw writes `$alpha` with it, so the material's own is not read.</param>
    /// <returns>
    /// <c>DST_COLOR, SRC_COLOR</c> for `$mod2x` and <c>DST_COLOR, ZERO</c> without (modulate_dx9.cpp:141-148), whatever else it
    /// says; else <c>EvaluateBlendRequirements</c>' answer (BaseVSShader.cpp:1580-1606), the default state for <c>BT_NONE</c>.
    /// </returns>
    private ComPtr<ID3D11BlendState> BlendOf(int material, float alpha = 1f, bool writes = false)
    {
        bool translucent = IsTranslucent(material, alpha, writes);

        if (_modulate.TryGetValue(material, out bool twice))
        {
            return twice ? _modulateTwiceBlend : _modulateBlend;
        }

        if (_additive.Contains(material))
        {
            if (translucent)
            {
                return _blendAddBlend;
            }

            return KeepsAlpha(material) ? _addColour : _addBlend;
        }

        if (translucent)
        {
            return _alphaBlend;
        }

        return KeepsAlpha(material) ? _opaqueColour : default;
    }

    /// <summary>Whether a draw blends by its own alpha or multiplies, so its alpha is its own. **Not a plain additive one**: `BT_ADD` is
    /// <c>bFullyOpaque</c> too (`vertexlitgeneric_dx9_helper.cpp:449`), and adds the view's value to alpha as it adds its light.</summary>
    /// <param name="material">The material index.</param>
    /// <param name="alpha">As for <see cref="BlendOf"/>.</param>
    /// <param name="writes">As for <see cref="BlendOf"/>.</param>
    private bool UsesItsAlpha(int material, float alpha, bool writes) =>
        _modulate.ContainsKey(material) || IsTranslucent(material, alpha, writes);

    /// <summary>Whether the alpha painted on terrain is the surface's own, <c>opaqueDraw.w</c> (B1356).</summary>
    /// <remarks>
    /// With a second texture or a second bump map it is the mix between the two (<c>VERTEXALPHATEXBLENDFACTOR</c>,
    /// lightmappedgeneric_dx9_helper.cpp:540, lightmappedgeneric_vs20.fxc:219-223).
    /// </remarks>
    private bool TakesPaintedAlpha(int materialIndex, SurfaceCategory? category)
    {
        return category is SurfaceCategory.Terrain && _vertexAlphaMaterials.Contains(materialIndex) && !Has(_blendTextures) && !Has(_bumps2);

        bool Has(List<ComPtr<ID3D11ShaderResourceView>> seconds) => materialIndex < seconds.Count && seconds[materialIndex].Handle is not null;
    }

    /// <summary>What a material's shader writes to alpha under a height fog, <c>opaqueDraw.y</c> (B781).</summary>
    /// <param name="material">The material index.</param>
    /// <param name="skin">Whether the skin shader draws it, `$phong` on a bump map with both on.</param>
    /// <returns>0 for the generic shader, 1 for the world's and the skin shader, 2 for <c>UnlitTwoTexture</c>.</returns>
    private float AlphaUnderFog(int material, bool skin)
    {
        if (_twoTextures.Contains(material))
        {
            return 2f;
        }

        return skin || _lightmapped.Contains(material) ? 1f : 0f;
    }

    /// <summary>The <c>UnlitTwoTexture</c> ones.</summary>
    private readonly HashSet<int> _twoTextures = [];

    /// <summary>Whether a draw that does not use its own alpha leaves the target's as it was all the same (B781).</summary>
    /// <param name="material">The material index.</param>
    /// <remarks>
    /// An alpha-tested one, whose alpha is its shape: `EnableAlphaWrites( bFullyOpaque )` (`vertexlitgeneric_dx9_helper.cpp:449`, `:918`,
    /// `lightmappedgeneric_dx9_helper.cpp:612`). **Not one of the map's where alpha takes the depth**: `DrawEqualDepthToDestAlpha` draws those a
    /// second time for it (`:1001-1009`), which writing it at once equals. And <c>EyeRefract</c>, which asks for nothing
    /// (`eye_refract_helper.cpp:111-235`), where the default is no alpha (`SetDefaultState`, shaderapidx9.dll `0x18002e770`).
    /// </remarks>
    private bool KeepsAlpha(int material) =>
        (_alphaTested.Contains(material) && !(DepthToAlpha && _lightmapped.Contains(material))) || _eyeRefracts.Contains(material);

    /// <summary>
    /// Whether the views drawn are a main view and its 3D sky, whose opaque draws leave their depth in alpha
    /// (`INT_RENDERPARM_WRITE_DEPTH_TO_DESTALPHA`, `viewrender.cpp:893`, B781). A water view or a monitor turns it off for itself.
    /// </summary>
    public bool DepthToAlpha { get; set; }

    /// <summary>Those of the shaders the map's own surfaces have, `DrawLightmappedGeneric_DX9`'s.</summary>
    private readonly HashSet<int> _lightmapped = [];

    /// <summary>The <c>EyeRefract</c> ones.</summary>
    private readonly HashSet<int> _eyeRefracts = [];

    /// <summary><c>BT_NONE</c> with the target's alpha left alone.</summary>
    private ComPtr<ID3D11BlendState> _opaqueColour;

    /// <summary><c>BT_ADD</c> with the target's alpha left alone.</summary>
    private ComPtr<ID3D11BlendState> _addColour;

    /// <summary>Whether a material is <c>$nocull</c> — the engine's NOCULL surface bit (0x1800fa3d0, B457).</summary>
    /// <param name="material">The material index.</param>
    /// <returns>True for a two-sided material.</returns>
    public bool IsTwoSidedMaterial(int material) => _noCull.Contains(material);

    /// <summary>One leaf's translucent and additive world runs — <c>DrawTranslucentSurfaces</c> for one leaf.</summary>
    /// <param name="context">Context to issue the draws on.</param>
    /// <param name="position">The leaf's place in the world list.</param>
    /// <returns>Whether anything was drawn, so the caller knows the world's state is bound now.</returns>
    /// <remarks>
    /// Called between translucent models by the interleave (<c>viewrender.cpp:4313</c>, B426). Each run takes its own
    /// blend, alpha or additive, in the leaf's order; an empty leaf binds nothing, as
    /// <c>LeafContainsTranslucentSurfaces</c> skips it (<c>:4306</c>).
    /// </remarks>
    public bool DrawTranslucentLeaf(ComPtr<ID3D11DeviceContext> context, int position)
    {
        if (TranslucentLeaves is not { } leaves || _alphaBlend.Handle is null || _addBlend.Handle is null)
        {
            return false;
        }

        (int first, int count) = leaves.Leaf(position);

        if (count == 0)
        {
            return false;
        }

        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        // A model draw bound its own buffer, shaders and matrix; take the world's back.
        BindPipeline(context);
        context.RSSetState(Raster(_bothSides));
        BindVertices(context, ref _vertices);
        SetModel(context, Identity);

        if (_depthReadOnly.Handle is not null)
        {
            context.OMSetDepthStencilState(_depthReadOnly, 0);
        }

        for (int at = first; at < first + count; at++)
        {
            WorldBatch batch = leaves.Runs[at];

            // The translucent world draws group by group too, `1 << n` (0x1800e4fd0) — only the view's (B62).
            if (at < leaves.RunGroup.Count && !WaterViews.DrawsSortGroup(ViewDraws, leaves.RunGroup[at]))
            {
                continue;
            }

            context.OMSetBlendState(BlendOf(batch.MaterialIndex), factor, 0xFFFFFFFF);
            context.RSSetState(BlendedRaster(batch.MaterialIndex));
            DrawBlendedBatch(context, batch);

            // **The surface's overlays straight after it** (0x1800e4fd0, B457), with the overlay pass's own state;
            // then the translucent state back for the next run.
            if (at < leaves.OverlaysAfter.Count && leaves.OverlaysAfter[at].Count > 0)
            {
                DrawOverlayList(context, leaves.OverlaysAfter[at]);
                context.RSSetState(Raster(_bothSides));

                if (_depthReadOnly.Handle is not null)
                {
                    context.OMSetDepthStencilState(_depthReadOnly, 0);
                }
            }
        }

        EndGammaRun(context);
        DrawQueuedWireframes(context, _worldOutline);
        context.RSSetState(Raster(_bothSides));
        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);

        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _addBlend.Dispose();
        _blendAddBlend.Dispose();
        _opaqueColour.Dispose();
        _addColour.Dispose();
        _alphaBlend.Dispose();
        _depthReadOnly.Dispose();
        _decalDepth.Dispose();
        _depthIgnored.Dispose();
        _depthWrite.Dispose();
        ReleaseMap();
        _material.Dispose();
        _camera.Dispose();
        _model.Dispose();
        ReleaseModelBuffers();
        _whiteColour.Dispose();
        _noFlex.Dispose();
        _decalOffset.Dispose();
        _decalPolyOffset.Dispose();

        foreach (ComPtr<ID3D11RasterizerState> twin in _polyOffsetFor.Values)
        {
            twin.Dispose();
        }

        // Cleared as the wireframe twins are, so a second Dispose releases nothing twice.
        _polyOffsetFor.Clear();
        _bothSides.Dispose();
        _modelCull.Dispose();
        _waterCull.Dispose();

        // **Made on first use and never released, until 2026-10-18**: each kept the device alive, and the device every
        // texture uploaded through it — the render suite's private bytes reached 26 GB from targets like this one.
        _bones.Dispose();
        _modelDecalBuffer.Dispose();
        _modulateBlend.Dispose();
        _modulateTwiceBlend.Dispose();

        // The wireframe twins are states like any other and leak exactly as loudly if forgotten.
        foreach (ComPtr<ID3D11RasterizerState> wire in _wireframeFor.Values)
        {
            wire.Dispose();
        }

        _wireframeFor.Clear();
        _viewmodelCull.Dispose();
        _samplers.Dispose();
        _layout.Dispose();
        _pixelShader.Dispose();
        _vertexShader.Dispose();
        DisposeWater();
        DisposeEyes();
    }

    private void ReleaseMap()
    {
        ReleaseTextures();
        ReleaseGeometry();

        // Not with the geometry: a resize re-uploads that and keeps the decals the map has gathered.
        if (_shotDecalBuffer.Handle is not null)
        {
            _shotDecalBuffer.Dispose();
            _shotDecalBuffer = default;
        }

        _shotDecalCapacity = 0;
        _shotDecals = [];
    }

    private void ReleaseTextures()
    {
        foreach (ComPtr<ID3D11ShaderResourceView> texture in
                 _textures.Concat(_blendTextures).Concat(_details).Concat(_bumps).Concat(_cubemaps)
                     .Concat(_placedCubemaps).Concat(_lightWarps).Concat(_blendModulations).Concat(_bumps2).Concat(_selfIllumMasks)
                     .Concat(_envmapMasks).Concat(_phongExponentMaps).Concat(_animationFrames.SelectMany(frames => frames))
                     .Concat(_detailAnimations.Values.SelectMany(frames => frames))
                     .Concat(_thumbnails)
                     .Where(texture => texture.Handle is not null))
        {
            texture.Dispose();
        }

        ReleaseWeaponSkins();

        // Made afresh by every texture upload and released by none, until 2026-10-18.
        _flatWhite.Dispose();
        _flatWhite = default;
        _flatBlack.Dispose();
        _flatBlack = default;
        _errorTexture.Dispose();
        _errorTexture = default;
        _normalAlphaMaskedWorld.Clear();

        // Each names a view let go of here, and a later one can be given its address.
        _samplingFlags.Clear();

        _textures.Clear();
        _genericReflections.Clear();
        _normalAlphaMaskedModels.Clear();
        _undefinedWithoutSpecular.Clear();
        _undefinedBySwitches.Clear();
        _envmapMasks.Clear();
        _thumbnails.Clear();
        _blendTextures.Clear();
        _details.Clear();
        _bumps.Clear();
        _cubemaps.Clear();
        _placedCubemaps.Clear();
        _placedByteCubes.Clear();
        _placements.Clear();
        _usesLocalCubemap.Clear();
        _lightWarps.Clear();
        _convertsModulation.Clear();
        _blendModulations.Clear();
        _bumps2.Clear();
        _selfIllumMasks.Clear();
        _phongExponentMaps.Clear();
        _tintBases.Clear();
        _variables.Clear();
        _animationFrames.Clear();
        _animationRates.Clear();
        _detailAnimations.Clear();
        _detailAnimation.Clear();
        _bumpAnimation.Clear();
        _reflectsAs.Clear();
        _colourFactors.Clear();
        _secondColourFactors.Clear();
        _sortedTranslucent = [];
        Overlays = null;
        _detailParameters.Clear();
        _additive.Clear();
        _blendAdded.Clear();
        _opaqueAtFullAlpha.Clear();
        _alphaDriven.Clear();
        _translucent.Clear();
        _clear.Clear();
        _alphaTested.Clear();
        _lightmapped.Clear();
        _eyeRefracts.Clear();
        _twoTextures.Clear();
        _distanceAlphas.Clear();

        // **Every per-material class, not only two** (B635 review): these were kept across a re-upload, so after a second
        // map an index the old map had as a Modulate or $nocull was still one, now routed into the blended pass.
        _modulate.Clear();
        _noCull.Clear();
        _decalPolyOffsetMaterials.Clear();
        _decalMaterials.Clear();
        _vertexAlphaMaterials.Clear();
        ReleaseWaters();
        ReleaseOverlayTextures();

        foreach ((RefractMaterial _, ComPtr<ID3D11ShaderResourceView> normal, ComPtr<ID3D11ShaderResourceView> tint) in _refracts.Values)
        {
            normal.Dispose();
            tint.Dispose();
        }

        _refracts.Clear();
        ReleaseEyes();
        _cloaks.Clear();
        _frameBufferMaterials.Clear();

        // Gathered against the material kinds just cleared; Device3D gathers again on its next camera (B426).
        TranslucentLeaves = null;

        if (_lightmap.Handle is not null)
        {
            _lightmap.Dispose();
            _lightmap = default;
        }

        if (_white.Handle is not null)
        {
            _white.Dispose();
            _devGrid.Dispose();
            _luxelGrid.Dispose();
            _white = default;
        }
    }

    private void ReleaseGeometry()
    {
        if (_vertices.Handle is not null)
        {
            _vertices.Dispose();
            _vertices = default;
        }

        ReleaseWorldOutline();
        _batches = [];
    }

    /// <summary>One static vertex buffer per model, as the engine keeps one mesh per model.</summary>
    /// <remarks>
    /// **Never rebuilt once created.** That is the whole fix, and the reason the buffers are
    /// `Immutable`: a model's geometry in model space genuinely does not change after it is packed,
    /// so the strongest usage flag is also the correct one.
    /// </remarks>
    private readonly Dictionary<string, ComPtr<ID3D11Buffer>> _modelBuffers =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Uploads any entity model that has not been uploaded yet, in model space.</summary>
    /// <param name="device">The device.</param>
    /// <param name="models">Each model's own vertices and its runs, keyed by path.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/> is null.</exception>
    /// <remarks>
    /// **This used to pack and upload EVERY model on every addition, and the comment here said that
    /// was "rare and bounded — every one of them is known within a few seconds of playback". Both
    /// halves were false, and the log said so the first time anyone looked.** Instrumented
    /// 2026-08-24 against a real match: 25 full rebuilds spread over 1 minute 43 seconds, five of
    /// them inside two seconds, each 193 to 231 ms. At 27 floats a vertex, 2,067,354 vertices is
    /// 223 MB — packed into a fresh array and pushed to the GPU to add ONE model.
    ///
    /// The owner saw it as *"everything freezes for a half a second to maybe a second"* while the
    /// frame rate never dropped, and no counter named it: this sits outside both `_posingTicks` and
    /// `_drawTicks`, so every performance investigation was reading numbers structurally incapable
    /// of seeing it.
    ///
    /// **It was not wrong when it was written.** The commit that introduced it (`a54e61e`,
    /// 2026-08-13) says "uploaded once", and one buffer uploaded once is a good design. Lazy
    /// on-sight model loading grew in around it afterwards, turning "once" into "on every addition",
    /// and the buffer was never revisited to match — instead a comment was written asserting the new
    /// behaviour was cheap. Nobody measured it, and because the assertion was confident and specific
    /// it read as though somebody had, which is what stopped the question being asked again. Same
    /// family as `docs/memory/per-item-apis-hide-quadratic-reads.md`, and the same shape as any
    /// unfalsifiable comment: it outlives the bug it excuses.
    ///
    /// **Now done the way the engine does it**, on the owner's direction — *"so we switch to valves,
    /// which is what we should have been using in the first place, becasue valves imp is blazingly
    /// fast"*. `IMaterialSystem` publishes the shape: `CreateStaticMesh` / `DestroyStaticMesh` give
    /// every model its own mesh, with a separate shared `GetDynamicMesh` for transient geometry. So
    /// adding a model allocates one small buffer and touches no other model's, and the cost is
    /// O(the model added) rather than O(the entire set).
    ///
    /// **An assistant proposal to keep the single packed buffer and only append to it was
    /// overruled, and rightly.** It would have fixed the cost while preserving the architecture that
    /// produced it — and would have left behind a second confident comment explaining why the
    /// arrangement was fine.
    ///
    /// Valve also loads models at level load rather than on sight: `CBaseEntity::PrecacheModel` sits
    /// behind `IsPrecacheAllowed()` and warns on an out-of-order precache. Matching that timing —
    /// packing from the demo's own `modelprecache` table before playback starts — is the remaining
    /// half and is filed rather than done here.
    /// </remarks>
    public void UploadModels(
        ComPtr<ID3D11Device> device,
        IReadOnlyDictionary<string, PackedModel> models)
    {
        ArgumentNullException.ThrowIfNull(models);

        Dictionary<string, IReadOnlyList<IReadOnlyList<WorldBatch>>> batches =
            new(StringComparer.OrdinalIgnoreCase);

        foreach ((string path, PackedModel model) in models)
        {
            batches[path] = model.Frames;

            // **Already uploaded means already correct**, because a model's geometry in model space
            // never changes. This one line is the difference between O(added) and O(total).
            if (_modelBuffers.ContainsKey(path))
            {
                continue;
            }

            if (model.Vertices.Count == 0)
            {
                continue;
            }

            UploadModel(device, path, model);
        }

        _modelBatches = batches;
    }

    /// <summary>Uploads one model not yet uploaded: its vertex buffer, and a brush entity's outline (B803).</summary>
    /// <param name="device">The device.</param>
    /// <param name="path">The model's path.</param>
    /// <param name="model">Its vertices, with at least one.</param>
    /// <remarks>
    /// Its own method so that only a model uploaded pays for the closures below (review 10, Fable): in the loop, they were
    /// allocated at the top of every iteration, a model already uploaded included.
    /// </remarks>
    private void UploadModel(ComPtr<ID3D11Device> device, string path, PackedModel model)
    {
        // A brush entity's outline faces, made before anything of the model is registered (review 7); they own nothing.
        FacePlane[]? faces = path.StartsWith(BrushModels.SubmodelPrefix) ? OutlineFaces(path, model) : null;

        // **Packed into one grow-only scratch array** (finding 80): a fresh one per model was 54 MB of large-object
        // garbage per 20 s of f12. The immutable buffer copies its initial data, so the array is free again at once.
        // A rented one was tried first and measured worse, since the pool rounds each model up to a power of two.
        int floats = model.Vertices.Count * (VertexStride / sizeof(float));

        if (_modelPackScratch.Length < floats)
        {
            _modelPackScratch = new float[floats];
        }

        float[] data = _modelPackScratch;
        PackInto(model.Vertices, data);

        BufferDesc description = new()
        {
            ByteWidth = (uint)((long)floats * sizeof(float)),

            // Immutable is now the ACCURATE flag rather than an obstacle. It promises the
            // contents never change after creation, which is true of one model's geometry and
            // was never true of a buffer holding every model.
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.VertexBuffer,
        };

        // The outline buffer, then the vertex buffer, and only then is anything of the model registered (reviews 7-10):
        // nothing that can throw runs between the outline's creation and the step that releases it on a failure. A
        // brush entity's faces are outlined under `mat_wireframe 3` as the world's are (B803); a studio model swaps to
        // `debugmrmwireframe` instead (B788) and needs none, and its default outline's release is a no-op (Silk's
        // null-handle Dispose, pinned by CreateAndRegisterTests).
        //
        // The indices go first of all, on their own: a model that fails after them keeps none, and the next upload makes them
        // again.
        if (!model.Indices.IsEmpty)
        {
            _modelIndices[path] = CreateIndices(device, model.Indices.Span);
        }

        try
        {
            CreateAndRegisterModel(
                _modelBuffers,
                _modelOutlines,
                path,
                faces,
                () => faces is not null ? CreateOutline(device, model.Vertices, path) : default,
                () => CreateImmutableVertexBuffer(device, description, data));
        }
        catch
        {
            if (_modelIndices.Remove(path, out ComPtr<ID3D11Buffer> made))
            {
                made.Dispose();
            }

            throw;
        }
    }

    /// <summary>The indices of a model whose corners share vertices, beside its <see cref="_modelBuffers"/> entry (B968).</summary>
    private readonly Dictionary<string, ComPtr<ID3D11Buffer>> _modelIndices = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the vertices bound last are drawn through indices.</summary>
    private bool _indexed;

    private static ComPtr<ID3D11Buffer> CreateIndices(ComPtr<ID3D11Device> device, ReadOnlySpan<int> indices)
    {
        BufferDesc description = new()
        {
            ByteWidth = (uint)((long)indices.Length * sizeof(int)),
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.IndexBuffer,
        };
        ComPtr<ID3D11Buffer> buffer = default;

        fixed (int* first = indices)
        {
            SubresourceData initial = new() { PSysMem = first };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, in initial, ref buffer));
        }

        return buffer;
    }

    /// <summary>Binds the vertices the draws after it read, and a model's indices with them.</summary>
    /// <param name="context">The context.</param>
    /// <param name="vertices">The vertices.</param>
    /// <param name="model">The model they are, or null for a list of corners.</param>
    /// <remarks>
    /// **The one way this renderer binds slot 0**, so <see cref="DrawCorners"/> always knows whether what is bound is indexed.
    /// </remarks>
    private void BindVertices(ComPtr<ID3D11DeviceContext> context, ref ComPtr<ID3D11Buffer> vertices, string? model = null)
    {
        uint stride = VertexStride;
        uint offset = 0;

        context.IASetVertexBuffers(0, 1, ref vertices, in stride, in offset);

        ComPtr<ID3D11Buffer> indices = default;
        _indexed = model is not null && _modelIndices.TryGetValue(model, out indices);

        if (_indexed)
        {
            context.IASetIndexBuffer(indices, Silk.NET.DXGI.Format.FormatR32Uint, 0);
        }
    }

    /// <summary>Draws a run of corners of what <see cref="BindVertices"/> bound.</summary>
    /// <param name="context">The context.</param>
    /// <param name="count">How many.</param>
    /// <param name="first">The first.</param>
    private void DrawCorners(ComPtr<ID3D11DeviceContext> context, int count, int first)
    {
        SubmitCounters.Draw();

        if (_indexed)
        {
            context.DrawIndexed((uint)count, (uint)first, 0);
        }
        else
        {
            context.Draw((uint)count, (uint)first);
        }
    }

    /// <summary>
    /// Makes a model's outline and vertex buffer and registers them by <paramref name="path"/> in the renderer's two
    /// dictionaries, or, on a failure, neither (B803 reviews 9-11).
    /// </summary>
    /// <param name="buffers">The vertex buffers by path, <c>_modelBuffers</c>.</param>
    /// <param name="outlines">The brush entities' outlines and faces by path, <c>_modelOutlines</c>.</param>
    /// <param name="path">The model's path.</param>
    /// <param name="faces">A brush entity's outline faces, or null for a model with no outline.</param>
    /// <param name="createOutline">Makes the outline; a default one when <paramref name="faces"/> is null.</param>
    /// <param name="createVertices">Makes the vertex buffer, or throws.</param>
    /// <remarks>
    /// Takes the dictionaries so the undo can be tested without a device (review 11, Fable): a registration that throws
    /// after its first insert removes the path from both, so neither names a buffer that is then released.
    /// </remarks>
    internal static void CreateAndRegisterModel<TBuffer>(
        Dictionary<string, TBuffer> buffers,
        Dictionary<string, (TBuffer Buffer, FacePlane[] Faces)> outlines,
        string path,
        FacePlane[]? faces,
        Func<TBuffer> createOutline,
        Func<TBuffer> createVertices)
        where TBuffer : IDisposable =>
        CreateAndRegister(
            createOutline,
            createVertices,
            (outline, buffer) =>
            {
                buffers[path] = buffer;

                if (faces is not null)
                {
                    outlines[path] = (outline, faces);
                }
            },
            () =>
            {
                buffers.Remove(path);
                outlines.Remove(path);
            });

    /// <summary>Makes a model's outline, then its vertex buffer, and registers both; on a failure, neither (B803 reviews 9-10).</summary>
    /// <param name="createOutline">Makes the outline, which this owns until it is registered.</param>
    /// <param name="createVertices">Makes the vertex buffer, or throws.</param>
    /// <param name="register">Registers both; called only once both exist.</param>
    /// <param name="unregister">Removes whatever <paramref name="register"/> wrote, if it throws part way.</param>
    /// <remarks>
    /// The outline is released when the vertex buffer throws; both are released, and the registration undone, when the
    /// registration throws (review 10, Grok: a dictionary insert out of memory after the first had left the model half
    /// registered). Either way the failure goes on to the caller unchanged, nothing of the model stays registered, and the
    /// next upload tries it again (reviews 8-10).
    /// </remarks>
    internal static void CreateAndRegister<TOutline, TBuffer>(
        Func<TOutline> createOutline,
        Func<TBuffer> createVertices,
        Action<TOutline, TBuffer> register,
        Action unregister)
        where TOutline : IDisposable
        where TBuffer : IDisposable
    {
        TOutline outline = createOutline();
        TBuffer vertices;

        try
        {
            vertices = createVertices();
        }
        catch
        {
            // Not registered yet, so the outline is this method's alone to release; the failure is rethrown unchanged.
            outline.Dispose();
            throw;
        }

        try
        {
            register(outline, vertices);
        }
        catch
        {
            // Undone before release, so no dictionary is left naming a released buffer; then rethrown unchanged.
            unregister();
            vertices.Dispose();
            outline.Dispose();
            throw;
        }
    }

    /// <summary>An immutable vertex buffer holding <paramref name="data"/>, as <paramref name="description"/> sizes it.</summary>
    private static ComPtr<ID3D11Buffer> CreateImmutableVertexBuffer(
        ComPtr<ID3D11Device> device,
        BufferDesc description,
        float[] data)
    {
        ComPtr<ID3D11Buffer> buffer = default;

        fixed (float* first = data)
        {
            SubresourceData initial = new() { PSysMem = first };

            SilkMarshal.ThrowHResult(
                device.CreateBuffer(in description, in initial, ref buffer));
        }

        return buffer;
    }

    /// <summary>A brush entity's outline faces, on its stored planes where they fit its faces (B803 reviews 6-7).</summary>
    /// <param name="path">The model's <c>*N</c> path, for the report.</param>
    /// <param name="model">Its vertices and stored planes.</param>
    /// <returns>The faces; on the triangles' planes, reported once a map, where the stored planes are absent or do not fit.</returns>
    /// <remarks>
    /// Never throws (review 7): this runs at every brush entity's upload whatever <c>mat_wireframe</c> is, and a throw
    /// there stopped every brush entity drawing. <see cref="FaceFan.Faces"/> keeps the invariant, and is handed the
    /// planes only when they fit.
    /// </remarks>
    private FacePlane[] OutlineFaces(string path, PackedModel model)
    {
        if (model.FacePlanes is { } stored && stored.Count == FaceFan.CountFaces(model.Vertices))
        {
            return FaceFan.Faces(model.Vertices, stored);
        }

        if (!_derivedPlanesReported)
        {
            _derivedPlanesReported = true;
            _render.LogWarning(
                "{Message}",
                $"{path}: {(model.FacePlanes is null ? "no stored face planes" : $"{model.FacePlanes.Count} stored face planes for {FaceFan.CountFaces(model.Vertices)} faces")}, "
                + "so mat_wireframe 3 culls its outline by its triangles' planes; any more in this map are not reported");
        }

        return FaceFan.Faces(model.Vertices);
    }

    /// <summary>Whether this map has already said a brush entity's outline fell back to its triangles' planes.</summary>
    private bool _derivedPlanesReported;

    /// <summary>Forgets every uploaded model, so the next upload rebuilds them.</summary>
    /// <remarks>
    /// **For a caller that reuses a model NAME for different geometry**, which the production path
    /// never does — a model path maps to fixed vertices for the life of a map, and that is exactly
    /// what lets <see cref="UploadModels"/> skip anything it already holds.
    ///
    /// The offscreen target is the exception and needs this: it renders one posed model at a time
    /// under a fixed name, with different geometry each call. Three rendering tests failed the
    /// moment per-model buffers arrived, because the second render drew the first one's model —
    /// which is the assumption failing loudly rather than silently, and worth keeping as the reason
    /// this method exists.
    /// </remarks>
    public void ClearModels() => ReleaseModelBuffers();

    /// <summary>Drops every model buffer. Called when the world goes.</summary>
    private void ReleaseModelBuffers()
    {
        foreach (ComPtr<ID3D11Buffer> buffer in _modelBuffers.Values)
        {
            buffer.Dispose();
        }

        _modelBuffers.Clear();

        foreach (ComPtr<ID3D11Buffer> indices in _modelIndices.Values)
        {
            indices.Dispose();
        }

        _modelIndices.Clear();
        ReleaseModelOutlines();

        // A baked prop's colour stream is per placement of a model, so it goes with the models (B426).
        foreach (ComPtr<ID3D11Buffer> stream in _colourStreams.Values)
        {
            stream.Dispose();
        }

        _colourStreams.Clear();

        // A face stream is zero outside its model's flexed range, which holds only for the model whose faces wrote it.
        foreach ((ComPtr<ID3D11Buffer> stream, int _) in _faceStreams.Values)
        {
            stream.Dispose();
        }

        _faceStreams.Clear();
        _flexUploaded = null;
    }

    /// <summary>The packed batches for one model, or empty when it is not loaded.</summary>
    /// <param name="modelPath">The model's path.</param>
    /// <returns>Its runs, indexing into the model buffer.</returns>
    public IReadOnlyList<WorldBatch> ModelBatches(string modelPath) => ModelBatches(modelPath, 0);

    /// <summary>The runs for one model at one baked animation frame.</summary>
    /// <param name="modelPath">Which model.</param>
    /// <param name="index">Which baked frame; clamped into what was uploaded.</param>
    /// <returns>Its runs, or empty when the model is not packed.</returns>
    /// <remarks>
    /// **A frame is a different range of the same buffer.** Every frame of an animated model was
    /// skinned at load and packed end to end, so choosing one costs an index rather than any
    /// transform work at draw time.
    /// </remarks>
    public IReadOnlyList<WorldBatch> ModelBatches(string modelPath, int index)
    {
        if (!_modelBatches.TryGetValue(
                modelPath, out IReadOnlyList<IReadOnlyList<WorldBatch>>? frames) ||
            frames.Count == 0)
        {
            return [];
        }

        return frames[Math.Clamp(index, 0, frames.Count - 1)];
    }

    /// <summary>
    /// The B597 control, read from the environment when the renderer is made: null (the default) draws every model batch
    /// and model decal run whole. Settable so its tests can draw under a cap. See <see cref="ModelVertexClamp"/>.
    /// </summary>
    internal int? ModelVertexCap { get; set; } =
        ModelVertexClamp.Parse(Environment.GetEnvironmentVariable(ModelVertexClamp.Variable));

    /// <summary>Draws one posed model.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="modelPath">Which model, so its own static mesh can be bound (D86).</param>
    /// <param name="matrix">Where it stands: sixteen floats, row major.</param>
    /// <param name="batches">Its runs, indexing into that model's own vertices.</param>
    /// <param name="light">The ambient cube of the leaf it stands in, or null.</param>
    /// <param name="sun">The sun reaching it, or null when it traced to solid rather than sky.</param>
    /// <param name="blend">How far toward the next baked animation frame, from nought to one.</param>
    /// <param name="bones">How many bones skin this draw, or zero for a baked model.</param>
    /// <param name="skin">Which material replaces which for a team colour; null for the model's own.</param>
    /// <param name="pass">
    /// Which half of the model to draw, or all of it — <c>STUDIORENDER_DRAW_*</c>. The default is
    /// Valve's: a model is drawn whole unless something says it is two-pass.
    /// </param>
    /// <param name="bodyParts">The model's body parts, for reading the body number.</param>
    /// <param name="body">Which alternative each part shows, packed as m_nBody.</param>
    /// <param name="mirrored">
    /// Whether the model is drawn mirrored, as a viewmodel is. That reverses its winding, so the
    /// faces needing culling are the opposite ones — <c>C_BaseViewModel::InternalDrawModel</c>
    /// sets <c>MATERIAL_CULLMODE_CW</c> around exactly this and puts it back afterwards.
    /// </param>
    /// <param name="bothSides">
    /// Draw every face regardless of winding, as <c>$nocull</c> does per material. A diagnostic
    /// lever: it separates "this model is culled away" from "this model is not where it seems".
    /// </param>
    /// <param name="origin">
    /// Where the model actually stands, for choosing which of the map's cubemaps it reflects.
    /// Defaults to the translation of <paramref name="matrix"/>, which is right for a BAKED model
    /// and wrong for a skinned one — a skinned model's placement travels in its bones and leaves
    /// the matrix at identity, so the translation reads as the map origin (B170).
    /// </param>
    /// <param name="tint">
    /// Valve's colour for a brush entity's class, applied in the category view only (B219, B156).
    /// Null for anything that is not a brush entity.
    /// </param>
    /// <param name="locals">
    /// The direct lights near this model, at most four (B170). Empty where none reach it.
    /// </param>
    /// <param name="overrideMaterial">
    /// One material's VMT path replacing EVERY one of the model's own, or null for the ordinary
    /// case (B325) — the engine's <c>ForcedMaterialOverride</c>, which a corpse uses to turn gold
    /// or to ice. Not a skin: a skin picks another entry from the model's own table, and this
    /// ignores the table. An unresolved path falls back to the model's own materials.
    /// </param>
    /// <param name="paint">
    /// The colour this ENTITY's item is painted, or null for an unpainted one (B330). Feeds TF2's
    /// <c>ItemTintColor</c> proxy at the bind, which is where the engine runs it — a proxy is
    /// per entity per draw, so this cannot be folded into the material at load.
    /// </param>
    /// <param name="burn">
    /// How alight this ENTITY is, 0 to 1 (B336). Feeds TF2's <c>BurnLevel</c> proxy, which writes
    /// <c>$detailblendfactor</c> and so blends in the fire overlay the material already carries.
    /// Zero for everything not on fire, which is the proxy's own resting value.
    /// </param>
    /// <param name="urine">
    /// The jarate multiplier for this ENTITY, or null for white (B336). Feeds <c>YellowLevel</c>,
    /// whose result two <c>Equals</c> proxies copy into <c>$color2</c> and <c>$selfillumtint</c>.
    /// </param>
    /// <param name="glow">The crit, hype or buff multiplier for this ENTITY, or null for white (B903); feeds <c>ModelGlowColor</c>.</param>
    /// <param name="bakedColours">
    /// A baked static prop's colour mesh in the model buffer's order, or null (B426). Bound as a second
    /// stream. With no cube it is the light; with one (zero, B424) the shader ADDS it to the cube and the lamps.
    /// </param>
    /// <param name="cloak">
    /// What <c>spy_invis</c> and <c>invis</c> write into <c>$cloakfactor</c> for this ENTITY; each material with a cloak
    /// pass draws by it.
    /// </param>
    /// <param name="flex">
    /// The face's position and normal deltas per vertex of the model's buffer, or null (B513).
    /// </param>
    /// <param name="flexRange">The slots of <paramref name="flex"/> that can be non-zero, or null for all (B597).</param>
    /// <param name="eyes">Each eyeball's material values, by <see cref="WorldBatch.Eyeball"/>, or null (B725).</param>
    /// <param name="mouth">The teeth's <c>$forward</c> and <c>$illumfactor</c>, or null for the material's own (B725).</param>
    /// <param name="weaponSkin">The entity's war paint, which a <c>WeaponSkin</c> material binds as its base, or null (B754).</param>
    /// <param name="alpha">`render->SetBlend`'s: the entity's `GetFxBlend() / 255` (B973).</param>
    /// <param name="modulate">`render->SetColorModulation`'s: the entity's own color, or null for white (B974).</param>
    /// <param name="conditions">What <c>InvulnLevel</c> and <c>ShieldFalloff</c> write for this ENTITY (B991), or null for both at 1.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **One matrix and one draw per entity, which is the engine's shape.** The vertices were
    /// uploaded once and never move; only this constant changes between instances. Callers set the
    /// map's identity matrix back afterwards — see <see cref="Draw"/>, which does so every frame
    /// precisely because an entity draw leaves its own matrix behind.
    /// </remarks>
    public void DrawModel(
        ComPtr<ID3D11DeviceContext> context,
        string modelPath,
        float[] matrix,
        IReadOnlyList<WorldBatch> batches,
        AmbientCube? light = null,
        SunLight? sun = null,
        float blend = 0f,
        int bones = 0,
        IReadOnlyDictionary<int, int>? skin = null,
        ModelPass pass = ModelPass.EntireModel,
        // See the bind site: one material replacing every one of the model's own, by VMT path.
        IReadOnlyList<(int Base, int Count)>? bodyParts = null,
        int body = 0,
        bool mirrored = false,
        bool bothSides = false,
        (float X, float Y, float Z)? origin = null,
        (float Red, float Green, float Blue)? tint = null,
        IReadOnlyList<LocalLight>? locals = null,
        string? overrideMaterial = null,
        (float Red, float Green, float Blue)? paint = null,
        float burn = 0f,
        (float Red, float Green, float Blue)? urine = null,
        (float Red, float Green, float Blue)? glow = null,
        float[]? bakedColours = null,
        CloakBind cloak = default,
        float[]? flex = null,
        FlexSlots? flexRange = null,
        IReadOnlyList<EyeShading>? eyes = null,
        MouthShading? mouth = null,
        WeaponSkin? weaponSkin = null,
        float alpha = 1f,
        (float Red, float Green, float Blue)? modulate = null,
        ConditionProxies? conditions = null)
    {
        SubmitSpans.Restart();
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(batches);

        ArgumentNullException.ThrowIfNull(modelPath);

        // **UpdateRefractTexture() once, before the renderable** (`viewrender.cpp:4609-4635`): a cloaking material's
        // `NeedsPowerOfTwoFrameBufferTexture` answers true for the frame, so the copy is of the frame WITHOUT this model,
        // and every cloaking batch of it warps that same copy.
        bool frameCopied = cloak.Cloaking && _cloaks.Count > 0;

        if (frameCopied)
        {
            CopyFrameForRefract(context);
        }

        // **Named now that each model owns its buffer.** "Nothing was uploaded" used to be one
        // question about one shared buffer; it is now a question about THIS model, and saying which
        // one is the difference between a lead and a shrug.
        if (!_modelBuffers.TryGetValue(modelPath, out ComPtr<ID3D11Buffer> vertexBuffer) ||
            vertexBuffer.Handle is null)
        {
            // Not silent: a caller asking to draw a model when nothing was uploaded is a wiring
            // fault, and it looks exactly like a model that is correctly invisible.
            DecodeLog.Lost(
                "render", $"{modelPath} was posed before its geometry was uploaded");
            return;
        }

        if (batches.Count == 0)
        {
            // Not silent either. A posed model with no batches means the renderer's copy of the
            // packed set is older than the caller's, which draws nothing and reports nothing.
            DecodeLog.Lost("render", "a model was posed but the renderer has no geometry for it");
            return;
        }

        // **A war paint composited before any of this draw's state is set** (B754), since a composite is passes of its own, and
        // after the returns above, which would leave its shaders and samplers bound.
        if (weaponSkin is not null)
        {
            PrepareWeaponSkins(context, batches, weaponSkin, skin, overrideMaterial);
        }

        // Hoisted out of the batch loop: one blend factor serves every batch, and allocating it
        // per iteration grows the stack frame without bound (CA2014).
        float* blendFactor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        SubmitSpans.Lap(SubmitSpan.InstanceSetup);
        SubmitSpans.Lap(SubmitSpan.TimerOverhead);

        // **Its own state, rather than whatever the world left behind.** See BindPipeline: this
        // path used to inherit the bindings from Draw, which works in an ordinary frame and does
        // not when the map is absent or when a test poses a model on its own.
        BindPipeline(context);

        // One bind per model instance, which is what per-model meshes cost and what the engine pays
        // too. It buys the buffer never being rebuilt, which was 200 ms a time.
        BindVertices(context, ref vertexBuffer, modelPath);

        // **A baked static prop's colour mesh beside the shared vertices** (B426, `engine.dll` `0x1800f1bd0`),
        // unbound again at the end so no later draw reads it.
        BindColours(context, bakedColours);
        SubmitSpans.Lap(SubmitSpan.PipelineBinds);

        // **The face's deltas beside the model's vertices** (B513), added before skinning by the shader.
        SubmitSpans.Lap(SubmitSpan.Flex, BindFlex(context, modelPath, flex, flexRange));

        // **The lighting origin, the engine's per-model `SetLightingOrigin`** (B721): the illumination point the cube was
        // sampled at (`ModelInstance.Origin`: `illumposition` placed, a flagged static prop's lump point, a wearer's), or
        // the matrix's translation, which is (0,0,0) for a model panel's identity draw — the origin a panel never sets and
        // measured (0,0,0) for the HUD portrait.
        (float X, float Y, float Z) where = origin ?? (matrix[12], matrix[13], matrix[14]);

        _lightingOrigin = where;
        SetModel(context, matrix, light, sun, blend, bones, locals, staticLight: bakedColours is not null);

        // **Which of the map's cubemaps this model reflects, chosen once for the whole model.** A
        // model's material says the literal `env_cubemap`, which VertexLitGeneric keeps to runtime
        // and resolves against whatever the engine has bound as local; the choice is by position,
        // so it belongs to the model rather than to any of its materials or batches. Valve's rule
        // is `Cubemap_FindClosestCubemap`, vbsp/cubemap.cpp:835 — see BspCubemaps.Closest for which
        // half of it applies to something with no surface plane, and for the evidence class.
        //
        // The translation of a row-vector model matrix is row three, indices 12 to 14 — see
        // MatrixConvention, which is the one place that crosses between the two conventions here.
        // **Where the model IS, which is not always what its matrix says** (B170). A baked model is
        // put in the world by its matrix, so the translation is its position. A SKINNED model is put
        // there by its bones and its matrix stays at identity — so reading the translation asks for
        // the cubemap nearest the map ORIGIN, and every skinned model on the map reflects the same
        // wrong cube.
        //
        // Measured in the viewer with the eye at (-4816, -1280, 648): `c_scattergun at (0, 0, 0)`,
        // `scout at (0, 0, 0)`, `soldier at (0, 0, 0)`, all reflecting cubemap 39 at (0, 0, 608).
        // It shows on weapons and not on arms or player skins because TF2's `c_` weapon materials
        // declare `$envmap` and those do not.
        //
        // The same mistake, in the same shape, as the one `EntityModels` already records for
        // LIGHTING: "a merged item's own pose is (0,0,0) by construction, so sampling the ambient
        // cube from it asks the leaf at the map origin". That was fixed by sampling at the wearer's
        // illumination point; this is the cubemap half of it, and it never got the same treatment. `where` is the lighting
        // origin set above, before SetModel.

        ComPtr<ID3D11ShaderResourceView> local = default;
        bool localByte = false;

        if (_placements.Count > 0 &&
            BspCubemaps.Closest(_placements, where.X, where.Y, where.Z) is >= 0 and int nearest)
        {
            local = _placedCubemaps[nearest];
            localByte = _placedByteCubes[nearest];

            // **Which cube a model reflects, said once per model path** (B170). Every offscreen
            // measurement of the reflection came back within its material's tint, so what is left is
            // the state the VIEWMODEL PASS supplies — and the cube it picks is half of that. Said
            // once rather than per draw: the answer is about a model, and this runs for every model
            // every frame.
            //
            // Information rather than Debug deliberately. The question this answers cannot be asked
            // of a normal run otherwise, and a `developer 1` requirement is exactly why the
            // viewmodel position line was unreadable when it was needed.
            if (_reportedCubemap.Add(modelPath))
            {
                BspCubemap placement = _placements[nearest];

                _render.LogInformation(
                    "{Message}",
                    $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} at " +
                    $"({where.X:0.#}, {where.Y:0.#}, {where.Z:0.#}) reflects cubemap " +
                    $"{nearest} of {_placements.Count} at " +
                    $"({placement.X:0.#}, {placement.Y:0.#}, {placement.Z:0.#})");
            }
        }

        // **A ledger of why each batch did or did not draw, counted on the way OUT** (B?). The
        // symptom this exists for is "the weapon sometimes is not there", and the three candidate
        // causes are indistinguishable from the picture: the pass filter kept nothing, the body
        // number selected nothing, or there was nothing offered in the first place. Counting only
        // the survivors would report "0 drawn" for all three.
        int kept = 0;
        int drawn = 0;
        int filteredByPass = 0;
        int filteredByBody = 0;

        SubmitSpans.Lap(SubmitSpan.Cubemap);

        foreach (WorldBatch batch in batches)
        {
            // **A skin is one lookup at draw time, which is how the engine does it.** Valve resolve
            // a mesh's material through the skin table - pSkinref(skin * numskinref + material) -
            // rather than keeping a second copy of anything. A RED player and a BLU one share their
            // geometry, their batching and their vertex ranges exactly; only which material paints
            // each run differs, so duplicating batches per team would be memory spent for nothing.
            //
            // Resolving here also means a player who switches teams is right on the very next
            // frame, with nothing repacked.
            // **Looked up by the batch's SKINREF, not by the material it already resolved to**
            // (B229). `MaterialIndex` is family zero's answer; keying on it asks what one family's
            // material becomes in another, which has two answers as soon as two meshes share it and
            // no answer at all when family zero's texture is the one the map does not ship. The
            // engine indexes by the mesh's own reference, which is what `MaterialSlot` carries.
            int material = DrawnMaterial(batch, skin, overrideMaterial, modelPath);

            // **Culling per material, because that is where the engine keeps it.** $nocull sets
            // MATERIAL_VAR_NOCULL and shaders test it per material (imaterial.h:369,
            // depthwrite.cpp:93); everything else culls back faces, front wound clockwise
            // (imaterialsystem.h:180). Set inside the loop rather than once per model because two
            // batches of one model can disagree — a sign that culls and a flag that does not.
            ComPtr<ID3D11RasterizerState> raster = CullFor(mirrored, bothSides || _noCull.Contains(material)) switch
            {
                ModelCull.None => _bothSides,
                ModelCull.Front => _viewmodelCull,
                _ => _modelCull,
            };

            // **A DecalModulate brush entity takes its shader's polygon offset** (B635 review): SHADER_POLYOFFSET_DECAL is
            // set in DecalModulate's SHADOW_STATE (DecalModulate_dx9.cpp:67), so on every bind. `ctf_crasher`'s scorch
            // `func_brush`es are drawn here, as brush entities, at z 0 and -0.25 on the floor they mark. Added to the cull
            // CullFor chose, not in place of it: $nocull, mirroring and TF2VIEW_MODEL_CULL all survive.
            context.RSSetState(Raster(WithDecalOffset(raster, material), material));

            // **A model's materials are sorted into the same two passes the world's are.** Until
            // now every model batch drew opaque, whatever its material said, which is why a capture
            // point's hologram came out as a solid ribbed slab rather than something to see
            // through. The classification is already done, at upload, for the map's textures — a
            // model's materials live in the same table, so it is the same lookup.
            //
            // **studiorender writes `$alpha` and `$color` on every draw, white and opaque included**
            // (`R_StudioSetupSkinAndLighting`, studiorender.dll `0x1800041c0`), except on its own wireframe material. A brush
            // entity's materials are written only where its blend or color is not one (engine.dll `0x18012e5b0`,
            // `0x1800e13e0`, `0x1800dcaa0`).
            (float Red, float Green, float Blue) color = modulate ?? (1f, 1f, 1f);
            bool writes = modelPath.StartsWith('*')
                ? alpha < 1f || !color.Equals((1f, 1f, 1f))
                : Wireframe == 0 || overrideMaterial is not null || material != _modelWireframe?.Material;
            _modelWritesLast = !SingleThreaded && !modelPath.StartsWith('*');

            // `render->SetBlend( GetFxBlend() / 255 )`: a fading entity's materials are `IsAlphaModulating()`, so BT_BLEND, and
            // BT_BLENDADD where additive (`EvaluateBlendRequirements`, BaseVSShader.cpp:1580-1606). **Not a face's**: EyeRefract,
            // Eyes and Teeth ask nothing of the kind, blend only under a flashlight, write depth and state their own alpha
            // (eye_refract_helper.cpp:111-235, eyes_dx8_dx9_helper.cpp:320-340, teeth.cpp:93-201), so the eyes of a fading
            // corpse stay whole (B973).
            float modulated = _eyes.ContainsKey(material) ? 1f : alpha;
            bool wantsBlending = _additive.Contains(material) || IsTranslucent(material, modulated, writes) || _modulate.ContainsKey(material);

            // **And which HALF is drawn is now the caller's to say, because most models have no
            // halves.** This used to filter unconditionally, which is `STUDIORENDER_DRAW_OPAQUE_ONLY`
            // and `_TRANSLUCENT_ONLY` applied to every model in the scene — correct machinery
            // pointed at everything. `EntireModel` is Valve's default and what a model without
            // `$mostlyopaque` gets; see `RenderGroups` for who decides.
            if (pass is ModelPass.OpaqueOnly && wantsBlending)
            {
                filteredByPass++;
                continue;
            }

            if (pass is ModelPass.TranslucentOnly && !wantsBlending)
            {
                filteredByPass++;
                continue;
            }

            // **The body part's chosen alternative, per entity.** Every alternative is packed once
            // and the choice is made here, which is how three capture points sharing one model show
            // three different signs. Batches never span two alternatives, so skipping is whole runs
            // rather than triangles.
            if (bodyParts is { Count: > 0 } &&
                !Shows(bodyParts, batch.BodyPart, batch.BodyModel, body))
            {
                filteredByBody++;
                continue;
            }

            kept++;

            // **A brush entity is outlined after its surfaces, as the world is** (B803): `R_DrawBrushModel`'s paths
            // (`FUN_1800dcb20`, `FUN_1800ddca0`, `FUN_1800e0920`) end in `FUN_1800dc720`. A studio model swapped instead (B788).
            // The integer first, so the off path costs one comparison per batch (B803 review 2).
            if (Wireframe != 0 && modelPath.StartsWith('*'))
            {
                QueueSurfaceWireframe(batch);
            }

            // **A brush entity's water face draws with the Water shader, as any other surface of its model does** (B659).
            // R_DrawBrushModel batches a model's surfaces by their own material, testing no water flag (engine.dll
            // 0x1800ddfa0, 0x1800dabb0), and binds each batch's material to draw it (0x1800db920, 0x1800dcaa0); water.cpp
            // reads only its parameters, so the face samples _rt_WaterRefraction/_rt_WaterReflection as they stand. No
            // DF_RENDER_WATER gate: that is the world's sort group, and a renderable draws whenever entities do. The Plain
            // fallback falls through under the water raster to the ordinary draw, its untextured white.
            if (material >= 0 && material < _waters.Count && _waters[material] is { } water)
            {
                int waterVertices = ModelVertexClamp.Apply(batch.VertexCount, ModelVertexCap);

                if (!ModelVertexClamp.Suppresses(ModelVertexCap) &&
                    DrawWaterPasses(context, water, material, batch.Category, waterVertices, batch.FirstVertex))
                {
                    drawn += waterVertices;
                    continue;
                }
            }

            // **UpdateRefractTexture() before the renderable, as DrawTranslucentRenderables does per renderable**
            // (`viewrender.cpp:4609-4635`, B506). The copy rebinds the world pipeline, so this model's own vertex
            // streams go back on after it.
            bool refracting = material >= 0 && _refracts.ContainsKey(material);

            if (refracting)
            {
                CopyFrameForRefract(context);
                BindVertices(context, ref vertexBuffer, modelPath);
                BindColours(context, bakedColours);
                BindFlex(context, modelPath, flex, flexRange);
            }

            // **Chosen per MATERIAL rather than per pass, which is the engine's arrangement and the
            // other half of B135.** A shader in Source declares `EnableBlending` in its own
            // SHADOW_STATE block, so the material system sets it on bind and no pass inherits
            // anything — `SetMaterial` below already does exactly this for the DEPTH state, for
            // reasons its comment spells out at length. Blending was still per pass, which worked
            // only because each pass happened to hold materials of one kind.
            //
            // `EntireModel` is what broke that: one draw now carries a model's solid and blended
            // meshes together, so "the pass knows" is no longer true of anything. Set unconditionally
            // — including the null state that means ordinary painting — so an opaque batch cannot
            // inherit the blend of whatever drew before it.
            //
            // Per batch, because a model can carry every kind at once: additive ADDS light to what
            // is behind it, which is what a hologram does; modulate multiplies it; alpha blends.
            context.OMSetBlendState(BlendOf(material, modulated, writes), blendFactor, 0xFFFFFFFF);


            // Plain white for a shader that wants no texture, the chequer only for a missing one, as the world draws (B62).
            ComPtr<ID3D11ShaderResourceView> absent = _untextured.Contains(material) ? _flatWhite : _white;
            ComPtr<ID3D11ShaderResourceView> texture =
                material >= 0 && material < _textures.Count &&
                _textures[material].Handle is not null
                    ? _textures[material]
                    : absent;

            // **`CWeaponSkinProxy` sets `$basetexture` to the entity's composite** (c_tf_player.cpp:3540-3546), and leaves the
            // material's own where there is none (`TextureVarSetter` restores the original, :3474).
            if (weaponSkin is not null && WeaponSkinTexture(material, weaponSkin) is { Handle: not null } composite)
            {
                texture = composite;
            }

            // **A skin material naming no base is white on the skin shader and black off it** (B720): the generic path
            // binds TEXTURE_BLACK for its envmap (`vertexlitgeneric_dx9_helper.cpp:938-941`), the skin white
            // (`skin_dx9_helper.cpp:527-530`). Models only: the skin shader is VertexLitGeneric's. Per setting, since one
            // whose params pass undefined the envmap binds white.
            if (SkinOffAtBind &&
                material >= 0 && material < _genericReflections.Count &&
                _genericReflections[material] is { } offSettings && offSettings[SkinOffSetting].BlackBase)
            {
                texture = _flatBlack;
            }

            // **The material's second texture, where it has one.** Binding the base to both slots
            // was right while the only combine was a vertex-alpha mix, since mixing a texture with
            // itself is an identity — but UnLitTwoTexture MULTIPLIES, and multiplying a texture by
            // itself squares it. A model with a real $texture2 needs the real one.
            ComPtr<ID3D11ShaderResourceView> second =
                material >= 0 && material < _blendTextures.Count &&
                _blendTextures[material].Handle is not null
                    ? _blendTextures[material]
                    : texture;

            // **The detail and the bump, looked up the way every other draw path looks them up.**
            // This bound `_white` unconditionally, and `_white` is not white — it is the
            // missing-material chequer, magenta and black. The shader combines a detail whenever
            // the material's mode is not −1, so every model material declaring `$detail` had a
            // magenta chequer multiplied into its albedo: a medic's coat came out in purple and
            // grey squares while the texture itself decodes perfectly.
            //
            // The three paths that draw the world, the translucent pass and the blended pass all do
            // the lookup below. This one did not, which is why the fault was confined to models —
            // and why the map, the props and the world looked right in the same frame.
            ComPtr<ID3D11ShaderResourceView> detail =
                material >= 0 && material < _details.Count &&
                _details[material].Handle is not null
                    ? _details[material]
                    : _white;

            // **The reflection, which this path never bound at all.** t5 was set only by the world
            // pass, so a model material with a cubemap raised the shader's "there is one" flag and
            // then sampled whatever texture the last brush face happened to leave in the slot.
            // Inert until now only because no model material ever resolved a cubemap: vbsp patches
            // brush faces and cannot patch a prop, so every one of them arrived as `env_cubemap`
            // and was discarded on the way in.
            //
            // Bound unconditionally, including the null handle for a material that reflects
            // nothing, so no draw can inherit its predecessor's cube.
            ComPtr<ID3D11ShaderResourceView> reflection = default;

            // Whether that cube is 8-bit, for a face material's sRGB read of it (B725 review): keyed on the cube bound.
            bool reflectionByte = false;

            if (material >= 0 && _usesLocalCubemap.Contains(material))
            {
                reflection = local;
                reflectionByte = localByte;
            }
            else if (material >= 0 && material < _cubemaps.Count)
            {
                reflection = _cubemaps[material];
                reflectionByte = _ownByteCubes.Contains(material);
            }

            // **Which material each batch of a model actually DRAWS with, said once per model**
            // (B170).
            //
            // **Keyed by MaterialSlot, and it was keyed by MaterialIndex until 2026-08-31** (B243).
            // A skin row is `skinref -> resolved material`, which is what the DRAW uses forty lines
            // up (`skin.TryGetValue( batch.MaterialSlot, … )`); looking it up by the resolved index
            // instead misses every time and reports family zero's material. So this line said
            // `soldier_sleeves_red` while the draw was correctly binding `soldier_sleeves_blue`,
            // and an hour went into chasing a fix that was already working. Third lying diagnostic
            // of the night, after the illumination point and the cull census. Everything read so far was the material table at BUILD time, where
            // `c_shotgun` carries a tint of 0.05 — and the screenshots show the weapon changing by
            // far more than that tint can produce. The gap between those two facts is which
            // material index the draw resolves to, after the skin swap, which nothing has reported.
            // Once per model AND wireframe state, so the line names what is bound after `mat_wireframe` toggles (B788 review 4).
            if ((Wireframe != 0 ? _reportedWireframeBatchMaterials : _reportedBatchMaterials).Add(modelPath))
            {
                // **The matrix this draw actually uses, said once per model** (B241). The line
                // above it — `<model> at (x, y, z) reflects cubemap N` — is the ILLUMINATION point,
                // sampled from the entity's local pose to choose a cubemap, and for a PARENTED prop
                // that is its offset from its parent rather than where it is drawn. It reads
                // (0, 0, 0) whether the placement works or not, and an evening of the gates was
                // argued from it as though it were the position.
                //
                // So the one number that cannot lie about where a model is drawn is the one handed
                // to the draw call. Translation lives in the last row of the shader's row-vector
                // matrix; the diagonal is printed with it because a matrix with a correct
                // translation and a zero rotation collapses every vertex onto that point, which is
                // a model that is placed, bounded, batched and invisible.
                _render.LogInformation(
                    "{Message}",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} draws at " +
                        $"({matrix[12]:0.#}, {matrix[13]:0.#}, {matrix[14]:0.#}) " +
                        $"diag ({matrix[0]:0.###}, {matrix[5]:0.###}, {matrix[10]:0.###}) " +
                        $"bones {bones.ToString(System.Globalization.CultureInfo.InvariantCulture)} " +

                        // **Whether a skin row arrived at all, and how big it is.** A model drawn in
                        // the wrong team's colours has three possible causes and the picture cannot
                        // tell them apart: no row (the entity's skin never reached here), family
                        // zero's row (the skin was zero), or a row whose keys do not match what the
                        // batch carries. The first two are distinguishable here; the third shows as
                        // a row present and the materials unchanged.
                        $"skinrow {(skin is null
                            ? "none"
                            : string.Join(
                                ",",
                                skin.Select(pair => $"{pair.Key}->{pair.Value}")))}"));

                _render.LogInformation(
                    "{Message}",
                    $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} draws materials: " +
                    string.Join(
                        ", ",
                        batches
                            .Select(each =>
                            {
                                int drawn = DrawnMaterial(each, skin, overrideMaterial, modelPath);

                                // **The classification, because its absence made an ASSUMPTION
                                // load-bearing.** This line named the material indices and nothing
                                // else, so "are the arms opaque?" was answered from the material's
                                // NAME — `demoman_hands` sounds opaque — rather than from the table
                                // that decides which pass it draws in. That is the difference
                                // between a measurement and a guess, and the guess was steering a
                                // regression hunt.
                                return $"{drawn}:{DescribeMaterial(drawn)}" +
                                    $"{(drawn != each.MaterialIndex ? $"(from {each.MaterialIndex})" : string.Empty)}" +
                                    $"{(drawn >= 0 && _usesLocalCubemap.Contains(drawn) ? " REFLECTS-LOCAL" : string.Empty)}";
                            })
                            .Distinct()));
            }

            BindTexture(context, 2, second);
            BindTexture(context, 3, detail);
            BindTexture(context, CubeSlot, reflection);

            // Bound unconditionally, including the null handle, so a material with no ramp cannot
            // inherit the previous draw's. The shader reads it only when phongFresnel.w says so.
            ComPtr<ID3D11ShaderResourceView> ramp =
                material >= 0 && material < _lightWarps.Count ? _lightWarps[material] : default;

            BindTexture(context, 6, ramp);
            BindBlendModulation(context, material);

            // **`$selfillummask`, bound the same way and for the same reason** (B327): every draw
            // sets it, including the null handle, so a material without one cannot sample whatever
            // the previous draw left in the slot. The shader reads it only when phongTint.w says
            // so, and takes the base map's alpha otherwise — which is the engine's own fallback,
            // written as one lerp rather than a branch.
            ComPtr<ID3D11ShaderResourceView> illumMask =
                material >= 0 && material < _selfIllumMasks.Count
                    ? _selfIllumMasks[material]
                    : default;

            BindTexture(context, 10, illumMask);

            // **The exponent map, or flat white — never nothing** (B334). The engine's own
            // substitution is `BindStandardTexture( SHADER_SAMPLER7, TEXTURE_WHITE )`
            // (`skin_dx9_helper.cpp:565`), and it matters that it is WHITE rather than an unbound
            // slot: D3D11 reads zero from an unbound view, which would give `1 + 149 x 0 = 1` and
            // put a full-strength highlight on every unlit face of every material with no exponent
            // texture. Every draw sets it, for the same reason the mask above does.
            ComPtr<ID3D11ShaderResourceView> exponents =
                material >= 0 && material < _phongExponentMaps.Count &&
                _phongExponentMaps[material].Handle is not null
                    ? _phongExponentMaps[material]
                    : _flatWhite;

            BindTexture(context, 11, exponents);

            // A model's own batches carry their category too — `Prop`, or `Missing` where the
            // material did not resolve. A brush entity adds its class colour on top (B219).
            SubmitSpans.Lap(SubmitSpan.BatchState);
            SetMaterial(context, material, batch.Category, tint, paint, burn, urine, modulated, glow, writes ? color : null, conditions, reflectionByte);

            ComPtr<ID3D11ShaderResourceView> bump = BumpOf(material);
            BindTexture(context, 4, bump);

            // **The frame after the chain has run, because the chain is what writes `$frame`** (B343; B788 review 3: read
            // before it, the frame was the previous draw's). The frame of the material DRAWN — a skin's swap, a forced one or
            // the wireframe — not the batch's own (B788).
            texture = AnimationFrame(material, texture);
            BindTexture(context, 0, texture);

            if (refracting)
            {
                BindRefractModel(context, _refracts[material]);
            }

            // **The cloak pass's two decisions, per material as SHADER_DRAW makes them** (`vertexlitgeneric_dx9.cpp:464-519`):
            // past 4/9 the standard pass is skipped outright, and strictly inside (0, 1) the cloak pass follows it.
            CloakPass? cloakPass = material >= 0 && _cloaks.TryGetValue(material, out CloakPass? found) ? found : null;
            IReadOnlyList<MaterialProxy> materialProxies = material >= 0 && material < _proxies.Count ? _proxies[material] : [];
            (float Factor, (float Red, float Green, float Blue) Tint) cloaked = cloakPass is null
                ? (0f, (1f, 1f, 1f))
                : cloak.For(cloakPass, materialProxies);

            // The B597 cap: with none this is the batch's own count. Only a cap of zero skips a draw; every other cap draws
            // every batch, an empty one included, as the default does.
            int submitted = ModelVertexClamp.Apply(batch.VertexCount, ModelVertexCap);

            drawn += submitted;

            if ((cloakPass is null || CloakPass.DrawsStandardPass(cloaked.Factor)) && !ModelVertexClamp.Suppresses(ModelVertexCap))
            {
                // **A face material draws with its own shaders** (B725), set over the material's ordinary binds, which they
                // read (base, light warp, cube, fog), and taken off again before anything else draws.
                bool face = material >= 0 && _eyes.Count > 0 && BindEye(context, material, batch.Eyeball, eyes, mouth, reflectionByte, sun, locals);

                // Closed at once rather than left open: a later batch's refract copy reads the bound target.
                UseGammaTarget(context, material);
                DrawCorners(context, submitted, batch.FirstVertex);
                EndGammaRun(context);

                if (face)
                {
                    UnbindEye(context);
                }
            }

            SubmitSpans.Lap(SubmitSpan.DrawCall);

            if (cloakPass is not null && frameCopied && CloakPass.DrawsCloakPass(cloaked.Factor))
            {
                DrawCloakPass(
                    context, cloakPass, cloaked, material < _bumps.Count && _bumps[material].Handle is not null, batch);
            }

            if (refracting)
            {
                // The copy is drawn into again before the next refracting batch; a bound input cannot be an output.
                ComPtr<ID3D11ShaderResourceView> none = default;

                context.PSSetShaderResources(13, 1, ref none);
                context.PSSetShader(_pixelShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
            }
        }

        // A brush entity's outline leaves out its back faces by plane, and takes the cap its solid draw took (B803 review 1).
        if (_wireframeQueue.Count != 0)
        {
            // Looked up only for 3, the one value that draws it (review 4): the path's hash is a case-insensitive one.
            (ComPtr<ID3D11Buffer> outline, FacePlane[]? faces) = Wireframe == 3 ? _modelOutlines.GetValueOrDefault(modelPath) : default;

            DrawQueuedWireframes(context, outline, faces, matrix, ModelVertexCap);
        }

        // **What was actually SUBMITTED, reported when it changes** (B222). `kept` counts batches
        // that survived the filters and says nothing about their size — a batch of zero vertices is
        // "kept" and draws nothing at all, so every claim tonight that "the batches really are being
        // drawn" rested on a counter that could not tell those apart. This is the vertex total, and
        // it is the last thing between the scene's numbers, which all measure healthy, and the
        // picture, which is missing.
        //
        // Signature rather than a count, because the interesting change may be WHICH materials are
        // bound rather than how many corners went in.
        // **Capped PER MODEL, not globally, and the first version got that wrong in a way that
        // wasted a reproduction.** A global budget of 200 was consumed entirely by
        // `cappoint_hologram` (120) and `demo_scotchbonnet` (80) — two animating props that change
        // their submission constantly — before the viewmodel, the only subject this was built for,
        // reported anything at all. This method runs for every one of 250 props a frame, so a
        // shared budget is a budget the noisiest model spends.
        //
        // Same shape as every other blind instrument tonight: the resolution was chosen without
        // asking what had to remain visible through it.
        // **Keyed by model AND PASS, because one model is drawn in both** (B264). A weapon is a
        // world model for other players and a viewmodel for the followed one, with entirely
        // different geometry — `c_proto_medigun` submits 1,008 vertices in one pass and 14,976 in
        // the other. Sharing one slot made each pass overwrite the other's, so the change guard
        // below saw a change on EVERY frame and this line fired forever: measured on the UI
        // suite's own log, 21,745 lines for that one model out of 37,897, and two models between
        // them 80% of the whole file.
        //
        // The rule was already written down one file over, on `DrawTally.Report`: *"A change guard
        // against a value that oscillates is not a guard."* Same trap, same week, same shape — a
        // per-pass quantity keyed as though it were per-model.
        // **And by BODY, which is the third thing that decides what gets submitted** (B355).
        // `Shown` filters batches against the body number, so two players in different cosmetics
        // submit different counts from the same model in the same pass. Keyed without it they
        // overwrite each other's slot every frame and the guard below fires on every draw: measured
        // at 181,693 lines of 202,977 in one two-minute UI run, 90% of the file, all of it the
        // eight class models. Invisible until B352, when every player's body number was zero.
        (string Model, ModelPass Pass, int Body) subject = (modelPath, pass, body);

        _reportedDraw.TryGetValue(subject, out (int Kept, int Drawn, int Reports) last);

        // **Guarded on the work.** The message below joins and de-duplicates a description of every
        // batch, which is real allocation on a path that runs for 250 props a frame. A diagnostic
        // must cost nothing when nobody is reading it.
        // **And rate limited, because the cap this comment block promised was never written**
        // (B355). `Reports` is incremented below and read only for `> 0`, so "capped per model" was
        // a description of an intention. `DrawTally.Report` had already settled the shape — *"A
        // change guard against a value that oscillates is not a guard. Paired with a rate limit"* —
        // and a rate limit is the right half of that pair rather than a count: a budget spent early
        // goes silent for the run where the interesting thing happens late.
        long now = Stopwatch.GetTimestamp();

        _reportedDrawAt.TryGetValue(subject, out long lastAt);

        if (last.Reports > 0 && (last.Kept != kept || last.Drawn != drawn) &&
            now - lastAt >= Stopwatch.Frequency &&
            _render.IsEnabled(LogLevel.Debug))
        {
            _reportedDrawAt[subject] = now;

            // **Skin and body are printed because they are what is LEFT.** During a sticky charge
            // the weapon is built, submitted, drawn, correctly sized, and merged onto the same
            // bones as the arms — so it cannot be somewhere the arms are not, or they would vanish
            // together. The arms are visible and the weapon is not, and the only thing that differs
            // between the two models at that point is which materials each binds. Skin family, body
            // number, and the resolved material indices are the whole of that.
            _render.LogDebug(
                "{Message}",
                $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} submitted: " +
                $"{last.Kept} batches/{last.Drawn} vertices -> {kept} batches/{drawn} vertices " +
                $"in the {pass} pass, body {body}, " +
                $"skin {(skin is null ? "own" : $"{skin.Count} swaps")}, " +
                $"materials [{string.Join(", ", batches.Select(each =>
                    DrawnMaterial(each, skin, overrideMaterial, modelPath) is int bound && bound != each.MaterialIndex
                        ? $"{bound}<-{each.MaterialIndex}:{DescribeMaterial(bound)}"
                        : $"{each.MaterialIndex}:{DescribeMaterial(each.MaterialIndex)}").Distinct())}]");
        }

        _reportedDraw[subject] = (
            kept,
            drawn,
            last.Kept != kept || last.Drawn != drawn || last.Reports == 0
                ? last.Reports + 1
                : last.Reports);

        // **A model asked to draw that drew nothing, said once per model and pass.** This is the
        // instrument for "the weapon is sometimes not there" — a symptom that looks identical
        // whether the pass filter kept nothing, the body number selected nothing, or the frame
        // offered nothing, and which no component test can see, because every component did exactly
        // what it was told.
        //
        // **Warning, not Debug.** A model the renderer was told to draw and did not draw is a defect
        // in something; only which thing is open. The offered count is included because "nothing
        // offered" is a different fault from "all filtered", and the guard at the top of this method
        // already returns early for a model with no batches at all — so reaching here with zero kept
        // means the filtering did it.
        //
        // Once per (model, pass), because the condition is frame-dependent: unguarded it would
        // repeat sixty times a second, and guarding on the model alone would hide whichever pass is
        // the one that matters.
        if (kept == 0 && _reportedEmptyDraw.Add((modelPath, pass)))
        {
            _render.LogDebug(
                "{Message}",
                $"{System.IO.Path.GetFileNameWithoutExtension(modelPath)} drew NOTHING in the " +
                $"{pass} pass: {batches.Count} batches offered, {filteredByPass} filtered by the " +
                $"pass, {filteredByBody} by body {body}");
        }

        if (bakedColours is not null)
        {
            BindColours(context, null);
        }

        // Unbound again so no later draw reads this face (B513).
        if (flex is not null)
        {
            BindFlex(context, modelPath, null, null);
        }

        SubmitSpans.Lap(SubmitSpan.Bookkeeping);
    }

    /// <summary>Which models have already reported drawing nothing, per pass.</summary>
    private readonly HashSet<(string Model, ModelPass Pass)> _reportedEmptyDraw = [];

    /// <summary>What each model last submitted, and how many changes it has reported.</summary>
    /// <remarks>
    /// **Keyed by BODY as well, because the body number decides which batches survive** (B355).
    /// Two players wearing different cosmetics are the same model in the same pass submitting
    /// different counts, so one slot per (model, pass) has them overwriting each other and the
    /// change guard fires on every draw. That is B264's fault exactly — a per-INSTANCE quantity
    /// keyed as though it were per-model — and it stayed hidden until B352 gave players a body
    /// number that was not always zero.
    /// </remarks>
    private readonly Dictionary<
        (string Model, ModelPass Pass, int Body), (int Kept, int Drawn, int Reports)>
        _reportedDraw = [];

    /// <summary>When each subject last reported, so an oscillating one is rate limited.</summary>
    private readonly Dictionary<(string Model, ModelPass Pass, int Body), long>
        _reportedDrawAt = [];


    /// <summary>Whether a batch is the alternative its body part shows.</summary>
    /// <remarks>GetBodygroup, shared/animation.cpp:876, applied to a packed run.</remarks>
    /// <summary>Whether any material this model currently shows is blended.</summary>
    /// <param name="batches">
    /// The model's runs, as <see cref="ModelBatches(string, int)"/> returns them.
    /// </param>
    /// <param name="skin">Which material replaces which for its team, or null for its own.</param>
    /// <param name="bodyParts">The model's body parts, for reading the body number.</param>
    /// <param name="body">The entity's <c>m_nBody</c>.</param>
    /// <returns>Whether the engine would call this model translucent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="batches"/> is null.</exception>
    /// <remarks>
    /// **<c>IVModelInfo::IsTranslucent</c>, and the answer is ANY rather than ALL.** The evidence is
    /// <c>STUDIOHDR_FLAGS_FORCE_OPAQUE</c>, whose whole job is to override this answer for a model
    /// that *"[has] translucent parts … but we're not going to sort it"*. A flag that suppresses an
    /// answer would be pointless if the answer were "every material".
    ///
    /// **Skin and body are parameters because Valve's are.**
    /// <c>RecomputeTranslucency( model, nSkin, nBody, pClientRenderable, … )</c>
    /// (<c>ivmodelinfo.h:125</c>) takes both, so translucency is a property of the materials a model
    /// is CURRENTLY showing, not of every material in its file. A hidden bodygroup with a glass
    /// visor must not drag the whole model into the translucent pass while it is hidden.
    ///
    /// **Walked per model per frame rather than cached, deliberately.** Valve caches and recomputes
    /// on change; the equivalent here would key on the model, the skin table's identity and the body
    /// number, which is a dictionary probe to save a walk of a few dozen hash lookups. Measure
    /// before adding it — a per-frame recompute in `SetCamera` was the last real cost in this
    /// renderer, and it was found by the UI suite's duration rather than by reasoning about it.
    /// </remarks>
    public bool IsTranslucent(
        IReadOnlyList<WorldBatch> batches,
        IReadOnlyDictionary<int, int>? skin = null,
        IReadOnlyList<(int Base, int Count)>? bodyParts = null,
        int body = 0)
    {
        ArgumentNullException.ThrowIfNull(batches);

        return AnyShownMaterial(
            batches, skin, bodyParts, body,
            _isBlendedMaterial ??= material =>
                _additive.Contains(material) || _translucent.Contains(material) || _modulate.ContainsKey(material));
    }

    private Func<int, bool>? _isBlendedMaterial;
    private Func<int, bool>? _isFrameBufferMaterial;

    /// <summary>Whether any material a model currently shows answers the question, over its skin and body.</summary>
    /// <param name="batches">The model's runs.</param>
    /// <param name="skin">Which material replaces which for its skin, or null for its own.</param>
    /// <param name="bodyParts">The model's body parts, for reading the body number.</param>
    /// <param name="body">The entity's <c>m_nBody</c>.</param>
    /// <param name="matches">The question, of a material index.</param>
    /// <returns>True when a shown batch's material matches.</returns>
    internal static bool AnyShownMaterial(
        IReadOnlyList<WorldBatch> batches,
        IReadOnlyDictionary<int, int>? skin,
        IReadOnlyList<(int Base, int Count)>? bodyParts,
        int body,
        Func<int, bool> matches)
    {
        foreach (WorldBatch batch in batches)
        {
            if (bodyParts is { Count: > 0 } &&
                !Shows(bodyParts, batch.BodyPart, batch.BodyModel, body))
            {
                continue;
            }

            // **Looked up by the batch's SKINREF, not by the material it already resolved to**
            // (B229). `MaterialIndex` is family zero's answer; keying on it asks what one family's
            // material becomes in another, which has two answers as soon as two meshes share it and
            // no answer at all when family zero's texture is the one the map does not ship. The
            // engine indexes by the mesh's own reference, which is what `MaterialSlot` carries.
            int material = skin is not null && skin.TryGetValue(batch.MaterialSlot, out int swapped)
                ? swapped
                : batch.MaterialIndex;

            if (matches(material))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The model materials that need the frame-buffer copy whatever their cloak (B711).</summary>
    private readonly HashSet<int> _frameBufferMaterials = [];

    /// <summary>
    /// Whether any material this model shows needs the frame-buffer copy apart from its cloak: the material half of
    /// <c>IsUsingFBTexture</c> (B711).
    /// </summary>
    /// <param name="batches">The model's runs.</param>
    /// <param name="skin">Which material replaces which for its skin, or null for its own.</param>
    /// <param name="bodyParts">The model's body parts.</param>
    /// <param name="body">The entity's body number.</param>
    /// <returns>True for a sheen pass or a frame-buffer shader among the shown materials.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="batches"/> is null.</exception>
    /// <remarks>Over the skin and body the entity shows, as <c>IsUsingFBTexture( model, skin, body, … )</c> takes them.</remarks>
    public bool UsesFrameBuffer(
        IReadOnlyList<WorldBatch> batches,
        IReadOnlyDictionary<int, int>? skin = null,
        IReadOnlyList<(int Base, int Count)>? bodyParts = null,
        int body = 0)
    {
        ArgumentNullException.ThrowIfNull(batches);

        return AnyShownMaterial(batches, skin, bodyParts, body, _isFrameBufferMaterial ??= _frameBufferMaterials.Contains);
    }

    /// <summary>How a material was classified, for the log.</summary>
    /// <param name="material">Its index in the uploaded table.</param>
    /// <returns>"additive", "translucent" or "opaque".</returns>
    /// <remarks>
    /// **Because which PASS a batch lands in decides whether it is seen.** The capture point shows
    /// the right sign for RED and neutral and every beam for BLU, while the selection was measured
    /// as keeping exactly three of nine batches for every team — so the difference is not which
    /// meshes are drawn but how the three that are drawn are shaded, and that is this table.
    /// </remarks>
    internal string DescribeMaterial(int material)
    {
        if (_additive.Contains(material))
        {
            return "additive";
        }

        if (_modulate.TryGetValue(material, out bool twice))
        {
            return twice ? "modulate2x" : "modulate";
        }

        return _translucent.Contains(material) ? "translucent" : "opaque";
    }

    /// <summary>Whether a material has a real texture, or falls back to the chequer.</summary>
    /// <param name="material">The material index a batch binds.</param>
    /// <returns>A short description of what will actually be sampled.</returns>
    /// <remarks>
    /// **The fact the per-model census was missing, and its absence cost three wrong diagnoses.**
    /// That census reported which material index a model binds and whether the material is opaque —
    /// both of which were correct for a door drawing as grey rock. What it never said is whether the
    /// index resolves to a TEXTURE, and `_white` is not white: it is the grey chequer this project
    /// uses for a missing one. A model falling back to it looks like untextured stone, which is
    /// exactly what the owner reported and what "material 480, opaque" cannot distinguish.
    /// </remarks>
    internal string DescribeTexture(int material)
    {
        if (material < 0)
        {
            return "no-material";
        }

        if (material >= _textures.Count)
        {
            return $"past-the-table({_textures.Count})";
        }

        return _textures[material].Handle is null ? "CHEQUER" : "textured";
    }

    /// <summary>Which faces to cull for one batch of a model.</summary>
    /// <param name="mirrored">Whether the model is drawn mirrored, as a viewmodel is.</param>
    /// <param name="noCull">Whether the material set <c>$nocull</c>.</param>
    /// <returns>The cull mode.</returns>
    /// <remarks>
    /// **Pulled out as a function so the three-way choice can be tested**, because it is written
    /// from two booleans and that is the shape that loses a case. The case it loses draws a weapon
    /// inside out rather than failing.
    ///
    /// <c>$nocull</c> is checked first and outranks the flip. The flag says the material's faces
    /// are meant to be visible from behind — a chain-link fence, a flat blade — which is true
    /// whichever way the model carrying it is wound, so culling its front faces would hide exactly
    /// what it asked to keep.
    /// </remarks>
    internal static ModelCull CullFor(bool mirrored, bool noCull)
    {
        if (noCull)
        {
            return ModelCull.None;
        }

        return mirrored ? ModelCull.Front : ModelCull.Back;
    }

    internal static bool Shows(
        IReadOnlyList<(int Base, int Count)> parts, int part, int model, int body)
    {
        if (part < 0 || part >= parts.Count)
        {
            return model == 0;
        }

        (int place, int count) = parts[part];

        return place <= 0 || count <= 0 ? model == 0 : model == (body / place) % count;
    }

    /// <summary>Puts blending back to opaque after a blended pass.</summary>
    /// <param name="context">The device context.</param>
    /// <remarks>
    /// **Because a leaked state is what caused the last defect.** DrawTranslucent left a read-only
    /// depth state set and every model after it drew without depth writes, which put a medkit over
    /// a medic and a player's eyes through the back of his head. A pass that changes a state hands
    /// it back rather than leaving the next one to discover it.
    /// </remarks>
    public static void ResetBlend(ComPtr<ID3D11DeviceContext> context)
    {
        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
    }

    private void CreateVertexBuffer(ComPtr<ID3D11Device> device, float[] data)
    {
        BufferDesc description = new()
        {
            ByteWidth = (uint)(data.Length * sizeof(float)),
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.VertexBuffer,
        };

        fixed (float* first = data)
        {
            SubresourceData initial = new() { PSysMem = first };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, in initial, ref _vertices));
        }

    }

    /// <summary>Creates a texture with the mips its flags give it (<see cref="VtfTexture.LevelsOnDevice"/>, B1256) and a view onto it.</summary>
    /// <remarks>
    /// **The mip chain is the whole point, and its absence was visible.** Uploaded with a single
    /// level, a 512-pixel texture is sampled at one texel per pixel however small the triangle is —
    /// and an overhead view of a whole map draws terrain triangles a few pixels across. Each pixel
    /// then takes an arbitrary texel, which aliases into dark noise rather than into an average.
    /// It got conspicuously worse the moment displacements were subdivided into real terrain,
    /// because that turned a handful of large quads into thousands of tiny ones.
    ///
    /// Generated by the GPU rather than uploaded from the VTF's own chain. Valve's chain is right
    /// there in the file and using it would save the generation, but it needs every level uploaded
    /// separately and the decoder currently returns one; this is the smaller change and the
    /// difference is a few milliseconds at load.
    ///
    /// The cost is that the texture can no longer be immutable — generating mips writes to it — so
    /// it is Default usage with a render-target bind, which is what GenerateMips requires.
    /// </remarks>
    /// <remarks>
    /// **The sRGB flag decides whether the hardware linearises on sampling**, which is what makes
    /// the shader's arithmetic linear (B54). A texture is a picture and wants it; a lightmap is
    /// light and does not, since linearising values that never carried the curve darkens every
    /// shadow in the map.
    /// </remarks>
    /// <remarks>
    /// **Two shapes, because block-compressed textures cannot be treated like pixels (B149).**
    ///
    /// A DXT image goes up exactly as it sits in the file: `BC1`, `BC2` or `BC3` is what Direct3D
    /// samples, so there is nothing to convert. Its mips come from the file too — `GenerateMips`
    /// needs a render target and a BC format cannot be one, and Valve's chain is already there and
    /// already filtered.
    ///
    /// Anything else is RGBA with one level, and keeps the old arrangement: an empty texture whose
    /// mips the driver generates from level zero.
    ///
    /// **The pitch is the detail that decides whether this works.** For a block format Direct3D
    /// wants bytes per row of BLOCKS, not of pixels — `ceil(width / 4) * blockBytes`. Give it a
    /// pixel pitch and the image skews rather than failing.
    /// </remarks>
    private static ComPtr<ID3D11ShaderResourceView> CreateTexture(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        int width,
        int height,
        TextureImage image,
        uint flags,
        bool srgb = true,
        int leftOut = 0)
    {
        // Read from its file here, one at a time, if it is still there (B968).
        try
        {
            image = image.Loaded();
        }
        catch (Exception failure) when (failure is System.IO.IOException or System.IO.InvalidDataException)
        {
            // **One texture's file gone or changed since the load costs that texture**, as it does at the load: the error
            // texture stands in (B714).
            DecodeLog.Lost("render", "a texture's file could not be read again; the error texture stands in", failure);
            (width, height, image, leftOut) = (ErrorTexture.Size, ErrorTexture.Size, ErrorTexture.Image(), 0);
        }

        // An image let go and not taken back (`TextureImage.LetGo`): the driver would read past nothing.
        if (image.IsEmpty)
        {
            throw new InvalidOperationException($"a texture of {width} by {height} has no image to put on the device");
        }

        return image.IsNative
            ? CreateBlockTexture(device, width, height, image, srgb, flags, leftOut)
            : CreatePixelTexture(device, context, width, height, image.Top.Span, srgb, flags, leftOut);
    }

    /// <summary>How many of the largest levels stay off the device: no more than leave a level of a block each way, the least Direct3D makes.</summary>
    internal static int WithinBlocks(int leftOut, int width, int height, int levels)
    {
        while (leftOut > 0 && (leftOut >= levels || Math.Min(width, height) >> leftOut < 4))
        {
            leftOut--;
        }

        return leftOut;
    }

    /// <summary>Uploads DXT blocks untouched, with as many of the file's own levels as its flags give it (<see cref="VtfTexture.LevelsOnDevice"/>).</summary>
    private static ComPtr<ID3D11ShaderResourceView> CreateBlockTexture(
        ComPtr<ID3D11Device> device, int width, int height, TextureImage image, bool srgb, uint flags, int leftOut)
    {
        leftOut = WithinBlocks(leftOut, width, height, image.Levels.Count);
        (width, height) = (width >> leftOut, height >> leftOut);

        int levels = Math.Min(image.Levels.Count - leftOut, VtfTexture.LevelsOnDevice(width, height, flags));
        Texture2DDesc description = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = (uint)levels,
            ArraySize = 1,
            Format = BlockFormat(image.Format, srgb),
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.ShaderResource,
        };

        // **Pinned together and supplied at creation**, because an immutable texture takes its data
        // once. One entry per mip, in the order Direct3D numbers them: subresource zero is the top.
        //
        // **Pinned where they lie, not copied first** (finding 80): a copy of every level of every block texture was
        // 89 MB of large-object garbage per 20 s of f12, made only to have an array to pin.
        System.Buffers.MemoryHandle[] pins = new System.Buffers.MemoryHandle[levels];
        SubresourceData[] data = new SubresourceData[levels];

        try
        {
            for (int level = 0; level < levels; level++)
            {
                pins[level] = image.Levels[leftOut + level].Pin();

                data[level] = new SubresourceData
                {
                    PSysMem = pins[level].Pointer,
                    SysMemPitch = (uint)BlockPitch(image.Format, width, level),
                };
            }

            ComPtr<ID3D11Texture2D> texture = default;

            fixed (SubresourceData* first = data)
            {
                SilkMarshal.ThrowHResult(device.CreateTexture2D(in description, first, ref texture));
            }

            ComPtr<ID3D11ShaderResourceView> view = default;
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(
                texture, ref Unsafe.NullRef<ShaderResourceViewDesc>(), ref view));

            texture.Dispose();
            return view;
        }
        finally
        {
            foreach (System.Buffers.MemoryHandle pin in pins)
            {
                pin.Dispose();
            }
        }
    }

    /// <summary>Uploads a baked reflection's six faces as a compressed cube texture.</summary>
    /// <remarks>
    /// **The same treatment every other texture gets, which is what Valve does (B149).** A baked
    /// cubemap is a DXT VTF, and the engine samples it with `texCUBE` off a hardware cube texture —
    /// so the blocks belong on the device untouched.
    ///
    /// **Subresources are indexed face-major**: `face * mips + mip`. Getting that order backwards
    /// assembles a reflection out of the wrong images, which is the same failure mode as reading six
    /// faces where the file has seven — a picture rather than an error.
    ///
    /// **The file's mip chain is used rather than one level.** The RGBA path above takes only the
    /// top, on the grounds that a 32-pixel cube gains little from a chain; here the chain costs
    /// nothing to carry — it is already in the file, and a BC texture cannot have mips generated
    /// for it anyway.
    /// </remarks>
    private static ComPtr<ID3D11ShaderResourceView> UploadCompressedCube(
        ComPtr<ID3D11Device> device, int size, IReadOnlyList<MapTexture> cubeFaces)
    {
        TextureImage first = cubeFaces[0].Image;

        // Every face of a cube is the same size and format, so the shortest chain governs — a face
        // that somehow carried fewer levels would otherwise leave a subresource unwritten.
        int mips = first.Levels.Count;

        for (int face = 1; face < 6; face++)
        {
            mips = Math.Min(mips, cubeFaces[face].Image.Levels.Count);
        }

        // As any texture (B1256, B1262): a baked cube of 32 has no smaller level.
        int leftOut = WithinBlocks(cubeFaces[0].LevelsLeftOut(Picmip.Of(device)), size, size, mips);
        size >>= leftOut;
        mips = Math.Min(mips - leftOut, VtfTexture.LevelsOnDevice(size, size, cubeFaces[0].Flags));

        Texture2DDesc description = new()
        {
            Width = (uint)size,
            Height = (uint)size,
            MipLevels = (uint)mips,
            ArraySize = 6,

            // **Linear, not sRGB, exactly as the uncompressed path is.** A cubemap is light rather
            // than a picture: it is added to the lit result, so it belongs in the same space as the
            // lightmap. Treating it as sRGB darkens every reflection by the gamma curve.
            Format = BlockFormat(first.Format, srgb: false),
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.ShaderResource,
            MiscFlags = (uint)ResourceMiscFlag.Texturecube,
        };

        GCHandle[] pins = new GCHandle[6 * mips];
        SubresourceData[] data = new SubresourceData[6 * mips];

        try
        {
            for (int face = 0; face < 6; face++)
            {
                IReadOnlyList<ReadOnlyMemory<byte>> levels = cubeFaces[face].Image.Levels;

                for (int mip = 0; mip < mips; mip++)
                {
                    int at = (face * mips) + mip;

                    byte[] bytes = levels[leftOut + mip].ToArray();
                    pins[at] = GCHandle.Alloc(bytes, GCHandleType.Pinned);

                    data[at] = new SubresourceData
                    {
                        PSysMem = (void*)pins[at].AddrOfPinnedObject(),
                        SysMemPitch = (uint)BlockPitch(first.Format, size, mip),
                    };
                }
            }

            ComPtr<ID3D11Texture2D> texture = default;

            fixed (SubresourceData* firstData = data)
            {
                SilkMarshal.ThrowHResult(
                    device.CreateTexture2D(in description, firstData, ref texture));
            }

            ShaderResourceViewDesc view = new()
            {
                Format = description.Format,
                ViewDimension = Silk.NET.Core.Native.D3DSrvDimension.D3D11SrvDimensionTexturecube,
            };

            view.TextureCube.MipLevels = (uint)mips;
            view.TextureCube.MostDetailedMip = 0;

            ComPtr<ID3D11ShaderResourceView> resource = default;
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(texture, in view, ref resource));

            texture.Dispose();
            return resource;
        }
        finally
        {
            foreach (GCHandle pin in pins)
            {
                if (pin.IsAllocated)
                {
                    pin.Free();
                }
            }
        }
    }

    /// <summary>The DXGI format a VTF's block format maps onto.</summary>
    /// <remarks>
    /// **DXT1, DXT3 and DXT5 ARE BC1, BC2 and BC3** — the same bits under two names, which is the
    /// whole reason none of this needs decoding.
    ///
    /// **sRGB matters and gets no error if it is wrong.** A colour texture uploaded as `BC1_UNORM`
    /// rather than `BC1_UNORM_SRGB` samples too bright everywhere, uniformly, and looks like a
    /// lighting choice rather than a mistake.
    /// </remarks>
    internal static Silk.NET.DXGI.Format BlockFormat(VtfFormat format, bool srgb) => format switch
    {
        // An HDR bake is linear light; there is no sRGB half-float format and none is wanted.
        VtfFormat.Rgba16161616F => Silk.NET.DXGI.Format.FormatR16G16B16A16Float,

        VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha => srgb
            ? Silk.NET.DXGI.Format.FormatBC1UnormSrgb
            : Silk.NET.DXGI.Format.FormatBC1Unorm,

        VtfFormat.Dxt3 => srgb
            ? Silk.NET.DXGI.Format.FormatBC2UnormSrgb
            : Silk.NET.DXGI.Format.FormatBC2Unorm,

        _ => srgb
            ? Silk.NET.DXGI.Format.FormatBC3UnormSrgb
            : Silk.NET.DXGI.Format.FormatBC3Unorm,
    };

    /// <summary>Bytes per row of BLOCKS for one mip level of a block-compressed texture.</summary>
    /// <param name="format">Which block format.</param>
    /// <param name="width">The full texture width.</param>
    /// <param name="level">Which mip; zero is the top.</param>
    /// <returns>The pitch Direct3D wants.</returns>
    /// <remarks>
    /// **Separated out so it can be tested without a device.** A wrong pitch does not fail — it
    /// skews the image — and CI has no GPU, so this arithmetic is the only part of the upload that
    /// can be checked where the suite actually runs.
    /// </remarks>
    internal static int BlockPitch(VtfFormat format, int width, int level)
    {
        int blockBytes = format is VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha ? 8 : 16;
        int levelWidth = Math.Max(1, width >> level);

        // Half floats are a row of texels, eight bytes each, not a row of 4x4 blocks.
        if (format is VtfFormat.Rgba16161616F)
        {
            return levelWidth * 8;
        }

        return Math.Max(1, (levelWidth + 3) / 4) * blockBytes;
    }

    /// <summary>Uploads RGBA and lets the driver build as many levels as the flags give it (<see cref="VtfTexture.LevelsOnDevice"/>).</summary>
    private static ComPtr<ID3D11ShaderResourceView> CreatePixelTexture(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        int width,
        int height,
        ReadOnlySpan<byte> pixels,
        bool srgb,
        uint flags,
        int leftOut = 0,
        Silk.NET.DXGI.Format? format = null)
    {
        // The driver makes those left out too, on the way down to the first one read: the file's own are not kept, and few textures of
        // these formats have any to leave out (B1262: 9 of TF2's own).
        int levels = leftOut + VtfTexture.LevelsOnDevice(width >> leftOut, height >> leftOut, flags);
        bool mips = levels > 1;
        Texture2DDesc description = new()
        {
            Width = (uint)width,
            Height = (uint)height,

            // The driver fills in all but the first.
            MipLevels = (uint)levels,
            ArraySize = 1,
            Format = format ?? (srgb
                ? Silk.NET.DXGI.Format.FormatR8G8B8A8UnormSrgb
                : Silk.NET.DXGI.Format.FormatR8G8B8A8Unorm),
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)(mips ? BindFlag.ShaderResource | BindFlag.RenderTarget : BindFlag.ShaderResource),
            MiscFlags = mips ? (uint)ResourceMiscFlag.GenerateMips : 0u,
        };

        ComPtr<ID3D11Texture2D> texture = default;
        SilkMarshal.ThrowHResult(device.CreateTexture2D(
            in description, ref Unsafe.NullRef<SubresourceData>(), ref texture));

        // Level zero is uploaded; the rest are generated from it.
        fixed (byte* first = pixels)
        {
            SubmitCounters.Upload(); context.UpdateSubresource(texture, 0, (Box*)null, first, (uint)(width * 4), 0u);
        }

        ComPtr<ID3D11ShaderResourceView> view = default;
        SilkMarshal.ThrowHResult(device.CreateShaderResourceView(
            texture, ref Unsafe.NullRef<ShaderResourceViewDesc>(), ref view));

        if (mips)
        {
            context.GenerateMips(view);
        }

        if (leftOut > 0)
        {
            ComPtr<ID3D11ShaderResourceView> whole = view;
            view = Smaller(device, texture, whole, leftOut);
            whole.Dispose();
        }

        texture.Dispose();
        return view;
    }

    /// <summary>A second view of a texture, without its largest levels (B1262).</summary>
    internal static ComPtr<ID3D11ShaderResourceView> Smaller(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11Texture2D> texture, ComPtr<ID3D11ShaderResourceView> whole, int leftOut)
    {
        ShaderResourceViewDesc description = default;
        whole.GetDesc(ref description);
        description.Texture2D.MostDetailedMip = (uint)leftOut;
        description.Texture2D.MipLevels = uint.MaxValue;

        ComPtr<ID3D11ShaderResourceView> smaller = default;
        SilkMarshal.ThrowHResult(device.CreateShaderResourceView(texture, in description, ref smaller));

        return smaller;
    }

    /// <summary>Uploads the lightmap atlas's rebuilt regions — faces whose light styles changed.</summary>
    /// <param name="context">The device context.</param>
    /// <param name="pixels">The whole atlas, four bytes a texel.</param>
    /// <param name="width">The atlas's width in texels.</param>
    /// <param name="regions">The regions rebuilt since the last upload.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void UpdateLightmap(
        ComPtr<ID3D11DeviceContext> context, byte[] pixels, int width, IReadOnlyList<AtlasRegion> regions)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentNullException.ThrowIfNull(regions);

        if (regions.Count == 0 || _lightmap.Handle is null)
        {
            return;
        }

        ComPtr<ID3D11Resource> texture = default;

        _lightmap.GetResource(ref texture);

        fixed (byte* atlas = pixels)
        {
            foreach ((int x, int y, int regionWidth, int regionHeight) in regions)
            {
                Box box = new((uint)x, (uint)y, 0u, (uint)(x + regionWidth), (uint)(y + regionHeight), 1u);

                SubmitCounters.Upload(); context.UpdateSubresource(texture, 0, in box, atlas + (((y * width) + x) * 4), (uint)(width * 4), 0u);
            }
        }

        texture.Dispose();
    }

    /// <summary>Uploads a baked reflection's six faces as a cube texture.</summary>
    /// <remarks>
    /// **The faces go up in file order because that order is already D3D's.** Valve's names read
    /// RIGHT, LEFT, BACK, FRONT, UP, DOWN and are misleading — <c>LookDir_t</c>, declared beside
    /// them in the same header, gives the real order as <c>+X, −X, +Y, −Y, +Z, −Z</c>, which is
    /// what a <c>TextureCube</c> wants. The seventh face in the file is a fallback spheremap and
    /// was dropped when the cubemap was decoded.
    ///
    /// **Not sRGB, unlike every other texture here.** A cubemap is light rather than a picture: it
    /// is added to the lit result, so it belongs in the same space as the lightmap, which is also
    /// uploaded linear. Treating it as sRGB darkens every reflection by the gamma curve — a
    /// plausible-looking result rather than an obviously wrong one.
    /// </remarks>
    // The `assets` logger is threaded in because this is STATIC (D83): a static method has no
    // injected logger, and the alternatives were making it an instance method for the sake of one
    // warning, or reaching for a static logger — which is the thing being removed.
    private static ComPtr<ID3D11ShaderResourceView> UploadCube(
        ILogger assets, ComPtr<ID3D11Device> device, IReadOnlyList<MapTexture> cubeFaces)
    {
        if (cubeFaces.Count != 6)
        {
            // A cube has six faces and nothing else can be uploaded as one. Reported rather than
            // padded: a short list means the decode changed shape, and inventing a face would draw
            // a seam that looks like a texture bug.
            assets.LogWarning(
                "a cubemap carries {Faces} faces rather than six and was not uploaded",
                cubeFaces.Count);

            return default;
        }

        try
        {
            cubeFaces = [.. cubeFaces.Select(face => face with { Image = face.Image.Loaded() })];
        }
        catch (Exception failure) when (failure is System.IO.IOException or System.IO.InvalidDataException)
        {
            // It costs its surfaces their shine and nothing else, as a cubemap that will not decode does.
            assets.LogWarning(failure, "a cubemap's file could not be read again");

            return default;
        }

        int size = cubeFaces[0].Width;

        // **A cubemap goes up compressed like everything else (B149).** Valve's shaders sample one
        // with `texCUBE( envmapSampler, reflect )` — a hardware cube texture — and the material
        // system hands it to the device in whatever format the VTF stored, which for a baked
        // reflection is DXT. Expanding it first was this viewer's own invention.
        //
        // **The owner asked for these specifically**: *"dont skip the cubemaps, cubemap bugs are
        // some of the most common map bugs in tf2, there may not be a lot of them but they are
        // heavy, and they break easily, so they need to be on the gpu like valve has them."*
        TextureImage first = cubeFaces[0].Image;

        if (first.IsNative)
        {
            return UploadCompressedCube(device, size, cubeFaces);
        }

        Texture2DDesc description = new()
        {
            Width = (uint)size,
            Height = (uint)size,

            // One level. A 32-pixel cube reflected on a wall does not benefit from a mip chain,
            // and generating one would need the render-target binding every face.
            MipLevels = 1,
            ArraySize = 6,
            Format = Silk.NET.DXGI.Format.FormatR8G8B8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.ShaderResource,
            MiscFlags = (uint)ResourceMiscFlag.Texturecube,
        };

        // **One contiguous buffer, pinned once.** D3D wants six pointers that stay put for the
        // duration of the call; six separate pins would need six nested `fixed` blocks, and
        // copying into one array makes it a single pin over memory that is already a copy.
        int faceBytes = size * size * 4;
        byte[] all = new byte[faceBytes * 6];

        for (int face = 0; face < 6; face++)
        {
            cubeFaces[face].Image.Top.Span.CopyTo(all.AsSpan(face * faceBytes));
        }

        SubresourceData[] faces = new SubresourceData[6];

        fixed (byte* pixels = all)
        {
            for (int face = 0; face < 6; face++)
            {
                faces[face] = new SubresourceData
                {
                    PSysMem = pixels + (face * faceBytes),
                    SysMemPitch = (uint)(size * 4),
                };
            }

            ComPtr<ID3D11Texture2D> texture = default;

            fixed (SubresourceData* data = faces)
            {
                SilkMarshal.ThrowHResult(device.CreateTexture2D(in description, data, ref texture));
            }

            ShaderResourceViewDesc view = new()
            {
                Format = description.Format,
                ViewDimension = Silk.NET.Core.Native.D3DSrvDimension.D3D11SrvDimensionTexturecube,
            };

            view.TextureCube.MipLevels = 1;
            view.TextureCube.MostDetailedMip = 0;

            ComPtr<ID3D11ShaderResourceView> resource = default;
            SilkMarshal.ThrowHResult(
                device.CreateShaderResourceView(texture, in view, ref resource));

            texture.Dispose();

            return resource;
        }
    }

    /// <summary>Compiles one entry point of the world shader.</summary>
    private static ComPtr<ID3D10Blob> Compile(D3DCompiler compiler, string entry, string profile) =>
        ShaderBytecode.Of(compiler, ShaderSource, entry, profile);
}
