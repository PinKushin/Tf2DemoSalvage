using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Logging;

namespace Tf2DemoSalvage.Scene;

/// <summary>A debug wireframe material in the material table: the studio render's (B788) or the engine's (B803).</summary>
/// <param name="Material">Its index in the table every model's materials share.</param>
/// <param name="IgnoresZ">
/// Its <c>$ignorez</c>, <c>MATERIAL_VAR_IGNOREZ</c>: drawn with no depth test and no depth write. *Interpolated*: the
/// flag's render state is set in the closed shaderlib; the skybox is a precedent for that render state only — its shader
/// sets `MATERIAL_VAR_IGNOREZ` itself rather than reading the VMT (`SkyboxRenderer`; B788 review 8).
/// </param>
public readonly record struct WireframeMaterial(int Material, bool IgnoresZ);

/// <summary>A decoded texture ready to upload.</summary>
/// <param name="Width">Width in pixels.</param>
/// <param name="Height">Height in pixels.</param>
/// <param name="MappingWidth">
/// The width the texture was AUTHORED at — its VTF header's, whichever level was decoded. What the
/// engine's <c>GetMappingWidth</c> returns, and what it sizes a sprite by (B390).
/// </param>
/// <param name="MappingHeight">The header's height, likewise.</param>
/// <param name="Image">The image and its format, ready for the GPU.</param>
/// <param name="IsTransparent">Whether the material is cut out by a threshold.</param>
/// <param name="IsAdditive">Whether the engine ADDS this material rather than painting it.</param>
/// <param name="IsTranslucent">Whether it is BLENDED with what is behind it instead.</param>
/// <param name="SelfIllum">Tint for the self-illuminated part, or null when there is none.</param>
/// <param name="IsModulate">
/// Whether the material MULTIPLIES what is behind it rather than covering it — Source's Modulate
/// shader, which declares neither $translucent nor $additive and so was read as opaque, painting
/// over exactly what it exists to shade.
/// </param>
/// <param name="IsModulateTwice">Whether that multiply doubles, so mid grey changes nothing.</param>
/// <param name="Thumbnail">
/// The VTF's own low-resolution copy of itself, which <c>mat_showlowresimage</c> draws in place of
/// the material. Null when the file carried none, which is legal.
/// </param>
/// <param name="TintsByBaseAlpha">
/// <c>$blendtintbybasealpha</c>: whether the modulation lands only where the base texture's ALPHA
/// says, which is what colours a painted hat's band rather than the whole hat (B331).
/// </param>
/// <param name="TintOverBase">
/// <c>$blendtintcoloroverbase</c>, Valve's <c>g_fTintReplacementControl</c> — 0 multiplies the tint
/// into the albedo and keeps its detail, 1 replaces the masked region with the flat colour.
/// </param>
/// <param name="ColourFactor">
/// <c>$color</c> on its own — the factor <c>$color2</c> multiplies against — because TF2's paint
/// proxy REPLACES <c>$color2</c> and <see cref="MapTexture.Modulation"/> is their product (B330).
/// </param>
/// <param name="TintBase">
/// <c>$colortint_base</c>: the colour a tintable item wears unpainted, and the second input to the
/// <c>SelectFirstIfNonZero</c> every one of them pairs with <c>ItemTintColor</c>. Null for a
/// material that is not tintable.
/// </param>
/// <param name="BaseTransform">
/// <c>$basetexturetransform</c>, already composed into the two rows a shader is given (B332). Null
/// when the material names none.
/// </param>
/// <param name="SecondTransform"><c>$texture2transform</c>, the same for the second texture.</param>
/// <param name="TakesVertexAlpha">
/// Whether the shader reads vertex alpha — the only route an overlay's distance fade has to the
/// screen (B329, <see cref="VmtMaterial.TakesVertexAlpha"/>).
/// </param>
/// <param name="IsDecal">
/// Whether the material MARKS a surface rather than being one — <c>$decal</c>,
/// <c>MATERIAL_VAR_DECAL</c>. Carried per material because that is where the engine keeps render
/// state: a shader declares its own in a <c>SHADOW_STATE</c> block and the material system applies
/// it when the material is bound, so no pass inherits anything from the pass before it (B135).
/// </param>
/// <param name="IsNoCull">
/// Whether the material draws from both sides. $nocull sets MATERIAL_VAR_NOCULL in the engine
/// (imaterial.h:369) and shaders test it per material; everything else culls back faces.
/// </param>
/// <param name="MultipliesTextures">
/// Whether the material's two textures are MULTIPLIED rather than mixed by vertex alpha. That is
/// UnLitTwoTexture, whose pixel shader is baseColor * baseColor2 * g_DiffuseModulation.
/// </param>
/// <param name="IsHalfLambert">
/// Whether DIRECT light wraps around the surface -- Valve's (N.L * 0.5 + 0.5) squared, which keeps
/// a surface facing away from a light from going black. The ambient cube is unaffected.
/// </param>
/// <param name="AlphaTestReference">
/// The alpha value at and above which an alpha-tested texel is kept, or 0 when the material named
/// none and the shader API's own default of 0.7 applies. Valve overrides the reference only when
/// the material states one above zero.
/// </param>
/// <param name="Modulation">
/// The colour and alpha the whole material is scaled by — <c>$color</c> times <c>$color2</c>, and
/// <c>$alpha</c>. White and opaque for the great majority of materials, which name neither. This is
/// the REST value of the modulation a material proxy animates, so a material with a proxy has it
/// overwritten each frame and one without keeps this.
/// </param>
/// <param name="Sky">A 2D sky face's shader, constant and sRGB read (B461); null for any other texture.</param>
/// <param name="Refract">A model's <c>Refract</c> material, drawn by warping the frame (B506); null for any other.</param>
/// <param name="Cloak">A model material's cloak pass (<c>$cloakpassenabled</c>); null for one without.</param>
/// <param name="IsCameraTarget">Whether the slot is <c>_rt_Camera</c>, the monitor target (B511).</param>
/// <param name="IsErrorTexture">Whether the texture is the error texture standing in for one that did not load (B713).</param>
/// <param name="IsSkinShader">Whether the material wants the skin shader, whose light wraps while <c>mat_phong</c> is on (B720).</param>
/// <param name="Vgui">A VGUI material's detail and distance alpha (the HUD's backgrounds); null for any other.</param>
/// <param name="Eye">A face material's <c>EyeRefract</c>, <c>Eyes</c> or <c>Teeth</c> parameters (B725); null for any other.</param>
/// <remarks>
/// **Alpha tested and translucent are different operations and never both.** A cut-out surface is
/// drawn in the opaque pass and needs no ordering; a blended one has to be drawn afterwards, back
/// to front, without writing depth. Source decides between them explicitly, and alpha test wins.
/// </remarks>
public readonly record struct MapTexture(
    int Width,
    int Height,
    int MappingWidth,
    int MappingHeight,
    TextureImage Image,
    bool IsTransparent,
    bool IsAdditive = false,
    bool IsTranslucent = false,
    (float Red, float Green, float Blue)? SelfIllum = null,

    bool IsModulate = false,
    bool IsModulateTwice = false,
    bool IsNoCull = false,
    bool MultipliesTextures = false,
    bool IsHalfLambert = false,
    float AlphaTestReference = 0f,
    (float Red, float Green, float Blue, float Alpha)? Modulation = null,

    // **Whether this material MARKS a surface rather than being one.** $decal, MATERIAL_VAR_DECAL.
    // Carried per material because that is where the engine keeps render state — a shader declares
    // its own in a SHADOW_STATE block and the material system applies it on bind, so no pass ever
    // inherits anything (B135).
    bool IsDecal = false,

    // **The VTF's own thumbnail, for `mat_showlowresimage`.** Present only on a base texture and
    // only when the file carried one — a VTF is allowed not to, so null means "nothing to show"
    // rather than "not loaded yet".
    MapThumbnail? Thumbnail = null,

    // **Where the modulation lands, which TF2's paint makes load-bearing** (B331).
    // `$blendtintbybasealpha` tints only where the base texture's ALPHA says — a hat's band rather
    // than the whole hat — and `$blendtintcoloroverbase` lerps between multiplying the tint in and
    // replacing the albedo with it. Both default to the branch every other material takes.
    bool TintsByBaseAlpha = false,
    float TintOverBase = 0f,

    // **`$color` alone and `$colortint_base`, for TF2's paint proxies** (B330). The chain ends by
    // REPLACING `$color2`, and `Modulation` above is the resting product of the two colours — which
    // cannot be taken apart afterwards without dividing by a legally zero value. Null tint base
    // means the material is not tintable, which is nearly all of them.
    (float Red, float Green, float Blue) ColourFactor = default,
    (float Red, float Green, float Blue)? TintBase = null,

    // **The coordinate transforms a material states for itself** (B332). Null is "names none",
    // which is nearly every material, and is kept distinct from the identity so the census can tell
    // the two apart. A scrolling proxy overwrites these rows per frame; a material that only states
    // a static transform has no proxy and would otherwise draw untransformed.
    TextureTransform? BaseTransform = null,
    TextureTransform? SecondTransform = null,
    bool TakesVertexAlpha = false,

    // **A 2D sky face's shader, constant and sRGB read** (B461) — null for every texture that is not one.
    SkyFaceShading? Sky = null,

    // **A model's `Refract` material** (B506): this slot is then its normal map, blended, and the draw warps the frame.
    RefractMaterial? Refract = null,

    // **A model material's cloak pass** (`$cloakpassenabled`): the frame warped over the model as `$cloakfactor` rises.
    CloakPass? Cloak = null,

    // **`_rt_Camera`, the monitor target** (B511): the renderer binds the point_camera view here, not this image.
    bool IsCameraTarget = false,

    // **A VGUI material's `$detail` and `$distancealpha`** — TF2's HUD backgrounds; null for any other.
    VguiShading? Vgui = null,

    // **The texture manager's error texture stands in for one that did not load** (B713): drawn, as the engine draws it,
    // and still counted and named as missing by every inventory, which reads this rather than a null.
    bool IsErrorTexture = false,

    // **The material wants the skin shader** (`WantsSkinShader`, B720), which then wraps its light whatever `$halflambert`
    // says. Kept apart from IsHalfLambert because `mat_phong 0` takes the material out of that shader again, and TF2
    // reloads every material when the flag changes, so the draw decides with the flag's current value.
    bool IsSkinShader = false,

    // **A face material, drawn by `EyeRefract`, `Eyes` or `Teeth`** (B725); null for every other.
    EyeMaterial? Eye = null)
{
    /// <summary><c>$color2</c> alone where the material names a <c>$color</c>, which a model's draw writes over (B974); else null.</summary>
    public (float Red, float Green, float Blue)? SecondColourFactor { get; init; }

    /// <summary><c>$selfillumfresnelminmaxexp</c> of a material whose glow is by the angle seen at (<c>$selfillumfresnel</c>, B991); else null.</summary>
    public (float Min, float Max, float Exponent)? SelfIllumFresnel { get; init; }

    /// <summary><c>$distancealpha</c> of a surface of the world or a model (B1099); null without it. The HUD's is <c>Vgui</c>'s.</summary>
    public VguiDistanceAlpha? DistanceAlpha { get; init; }

    /// <summary><c>$nofog</c>: no fog reaches it, whatever its blend (B1233).</summary>
    public bool IsNoFog { get; init; }

    /// <summary>Whether <c>IsTranslucent</c>, where it is so, comes of the material's own <c>$alpha</c> alone, which a model's draw writes over (B974).</summary>
    public bool IsOpaqueAtFullAlpha { get; init; }

    /// <summary>
    /// Whether blending it changes nothing: one texel of alpha 0, as `tools/toolsinvisibledisplacement` has (B1352). TF2 draws it for nothing.
    /// ponytail: a larger clear picture is not looked for; none is known.
    /// </summary>
    public bool IsClear =>
        IsTranslucent && !IsAdditive && (Width, Height) == (1, 1) &&
        Image.TakenBack().Loaded() is { Format: VtfFormat.Rgba8888 or VtfFormat.Bgra8888, Levels: [{ Length: >= 4 } texel, ..] } && texel.Span[3] == 0;

    /// <summary>
    /// The VTF's flags word (<see cref="VtfTexture.Flags"/>), whose clamp, border, point and no-mip bits choose the sampler the
    /// texture is read through (<c>CTexture::SetFilteringAndClampingMode</c>, B1003). 0, a texture no file states: it repeats.
    /// </summary>
    public uint Flags { get; init; }

    /// <summary>The size the VTF asks to be held to (<see cref="VtfTexture.SizeLimit"/>, B1262); none for a texture no file states.</summary>
    public (byte Width, byte Height) SizeLimit { get; init; }

    /// <summary>How many of its largest levels stay off the device at a `mat_picmip` (<see cref="VtfTexture.LevelsLeftOut"/>, B1262).</summary>
    /// <param name="picmip">`mat_picmip`, or null where nobody states it: none stays off, whatever the file asks.</param>
    /// <returns>The count, less what the viewer's own texture quality left in the file.</returns>
    public int LevelsLeftOut(int? picmip)
    {
        if (picmip is not { } stated)
        {
            return 0;
        }

        // By the larger side, which no level has clamped to 1 before its last.
        int held = Math.Max(Width, Height);
        int unread = 0;

        while (held > 0 && held << (unread + 1) <= Math.Max(MappingWidth, MappingHeight))
        {
            unread++;
        }

        return Math.Max(0, VtfTexture.LevelsLeftOut(MappingWidth, MappingHeight, SizeLimit, Flags, stated) - unread);
    }

    /// <summary>The render target <c>CTFRenderTargets</c> creates for monitors (`baseclientrendertargets.cpp:37-46`).</summary>
    public const string CameraTargetName = "_rt_Camera";

    /// <summary>A decoded VTF as a plain slot: cut out by nothing, blended with nothing.</summary>
    /// <param name="decoded">The texture as read.</param>
    /// <returns>The texture, carrying both the size decoded and the size authored.</returns>
    /// <remarks>
    /// **The one place a <see cref="VtfTexture"/>'s two sizes are copied** (B390), so no slot can take
    /// the decoded size and drop the mapping one. Ten call sites built this by hand from the decoded
    /// size alone.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="decoded"/> is null.</exception>
    public static MapTexture Of(VtfTexture decoded)
    {
        ArgumentNullException.ThrowIfNull(decoded);

        return new MapTexture(
            decoded.Width,
            decoded.Height,
            decoded.MappingWidth,
            decoded.MappingHeight,
            decoded.Image,
            IsTransparent: false,
            IsErrorTexture: decoded.IsError)
        {
            Flags = decoded.Flags,
            SizeLimit = decoded.SizeLimit,
        };
    }
}

/// <summary>The tiny copy of itself that a VTF stores ahead of its mip chain.</summary>
/// <param name="Width">From <c>lowResImageWidth</c>; 16 or less in every shipped texture measured.</param>
/// <param name="Height">From <c>lowResImageHeight</c>.</param>
/// <param name="Image">Decoded to RGBA, like every other texture here.</param>
/// <remarks>
/// **What <c>mat_showlowresimage</c> draws in place of the material.** It is a distinct asset rather
/// than the smallest mip: a separate DXT1 image the compiler wrote, always DXT1 whatever the
/// texture's own format is (`VtfLowResolutionConformanceTests` measures a Dxt5 texture with a Dxt1
/// thumbnail). Showing the last mip instead would look similar and answer a different question.
/// </remarks>
public readonly record struct MapThumbnail(int Width, int Height, TextureImage Image);

/// <summary>A material's detail texture and the numbers that say how to combine it.</summary>
/// <param name="Texture">The detail pattern itself.</param>
/// <param name="Scale">How many times it tiles per tile of the base texture, across and down.</param>
/// <param name="BlendFactor">How strongly it is applied.</param>
/// <param name="Mode">Which of the twelve combine modes to use.</param>
/// <param name="Tint">The colour the sampled detail is multiplied by first.</param>
/// <remarks>
/// **The mode here is the engine's, not the material's.** If the detail texture's own VTF carries
/// the self-shadowing bump flag, the engine overrides <c>$detailblendmode</c> — so this is resolved
/// once, at load, rather than left for the renderer to work out per frame.
/// </remarks>
public readonly record struct MapDetail(
    MapTexture Texture,
    (float U, float V) Scale,
    float BlendFactor,
    int Mode,
    (float Red, float Green, float Blue) Tint);

/// <summary>A material's bump map and how to read it.</summary>
/// <param name="Texture">The normal map, or the self-shadowing weights.</param>
/// <param name="IsSelfShadowing">Whether it stores three light weights rather than a direction.</param>
/// <param name="Animation">The path an <c>AnimatedTexture</c> on <c>$bumpmap</c> plays, a key of <c>AnimatedDetails</c>; null for a still one (B991).</param>
/// <remarks>
/// **The two are indistinguishable by looking and combine completely differently.** A normal map is
/// decoded as <c>xyz * 2 - 1</c> and drives squared dot products against the bump basis; a
/// self-shadowing one is sampled raw and its channels ARE the weights. On cp_process_final it is 14
/// against 13, so neither can be treated as the special case.
/// </remarks>
public readonly record struct MapBump(MapTexture Texture, bool IsSelfShadowing, string? Animation = null);

/// <summary>How a material shades whatever cubemap it reflects.</summary>
/// <param name="Tint">The colour the sample is multiplied by; white unless <c>$envmaptint</c>.</param>
/// <param name="Contrast">
/// How far the reflection is pushed toward its own square. **Zero is normal**, which is the
/// opposite end from <paramref name="Saturation"/>.
/// </param>
/// <param name="Saturation">
/// How much colour the reflection keeps. **One is normal**, zero is greyscale.
/// </param>
/// <param name="MaskedByBaseAlpha">
/// Whether the base texture's alpha masks the reflection — <c>inverted</c>, so an opaque texel
/// reflects least, and the material then has no transparency because the channel is spent.
/// </param>
/// <remarks>
/// **Separate from the cube itself because the engine keeps them separate**, and because a model
/// needs exactly this half without the other. <c>$envmap</c> names WHICH cubemap and
/// <c>$envmaptint</c>, <c>$envmapcontrast</c> and <c>$envmapsaturation</c> say how to shade it —
/// four distinct <c>SHADER_PARAM</c>s. A brush face knows both at load, because vbsp patched the
/// texture name into its material; a model knows only the shading, because <c>$envmap</c> still
/// says the literal <c>env_cubemap</c> and which cube that means depends on where the model stands.
/// </remarks>
/// <param name="Fresnel">
/// How much of the reflection survives head-on. **One is a mirror and is the default**, which makes
/// the Schlick term a constant; zero is water. Always one for a model, because
/// <c>VertexLitGeneric</c> has no Fresnel term at all.
/// </param>
/// <param name="MaskedByNormalMapAlpha">
/// Whether the bump map's alpha masks the reflection — **not inverted**, so an alpha of 1 reflects
/// most. The opposite sense from <paramref name="MaskedByBaseAlpha"/>, and mutually exclusive with
/// it: a bumped material cannot use the base-alpha mask at all, so this is the one TF2's models use.
/// </param>
/// <param name="SkinMask">
/// The mask for a material the skin shader draws (<c>VmtMaterial.SkinEnvMapMask</c>), which overrides the two flags;
/// null on every other shader.
/// </param>
/// <param name="SkinFresnel">
/// <c>$envmapfresnel</c>, the degree to which the skin shader's reflection takes the phong Fresnel term
/// (<c>skin_ps20b.fxc:238</c>); read only beside a <paramref name="SkinMask"/>.
/// </param>
/// <param name="Generic">
/// Beside a <paramref name="SkinMask"/>, what the generic path reflects with when <c>mat_phong 0</c> (with
/// <c>mat_bumpmap 1</c>) takes the material out of the skin shader (B720); null there means that setting's
/// <c>InitParams</c> undefines the envmap. Its mask is <paramref name="MaskedByBaseAlpha"/> and
/// <paramref name="MaskedByNormalMapAlpha"/>.
/// </param>
/// <param name="GenericWithBumpMapOff">The same under <c>mat_bumpmap 0</c> with <c>mat_phong 1</c>.</param>
/// <param name="GenericWithBothOff">The same under <c>mat_bumpmap 0</c> and <c>mat_phong 0</c>.</param>
/// <param name="UndefinedWithoutSpecular">
/// Whether <c>mat_specular 0</c> undefines the envmap on this draw at <c>mat_phong 1</c> (B720 part 5): only the generic
/// VertexLitGeneric/UnlitGeneric and the LightmappedGeneric/WorldVertexTransition params passes test it, each only beside a
/// defined <c>$basetexture</c> (<c>vertexlitgeneric_dx9_helper.cpp:214-218</c>, <c>lightmappedgeneric_dx9_helper.cpp:166-170</c>).
/// </param>
/// <param name="MaskTexture">
/// <c>$envmapmask</c>, loaded where some setting samples it, else null. Read raw (<c>:620</c> enables sampler 4 with no
/// sRGB read; <c>:351</c> loads it with no <c>TEXTUREFLAGS_SRGB</c>).
/// </param>
/// <param name="MaskedByMaskTexture">
/// Whether this draw multiplies the reflection by <paramref name="MaskTexture"/>'s colour, sampled at the base texture's
/// coordinate: <c>specularFactor *= tex2D( EnvmapMaskSampler, i.baseTexCoord.xy ).xyz</c>
/// (<c>vertexlit_and_unlit_generic_ps2x.fxc:333-337</c>; TF2's shipped <c>vertexlit_and_unlit_generic_ps20b</c> samples s4 at
/// <c>t0</c>, as it samples the base). <c>$envmapmasktransform</c> is declared and read by nothing in the helper.
/// </param>
/// <param name="MaskAtItsOwnCoordinate">
/// Whether the mask is sampled at a coordinate of its own rather than the base's (B720): the lightmapped shaders run the
/// incoming base coordinate through <c>$envmapmasktransform</c> for it (<c>lightmappedgeneric_vs20.fxc:196-205</c>), not
/// through <c>$basetexturetransform</c>; the renderer carries it in the second coordinate (<c>SecondTransform</c>).
/// </param>
/// <param name="SelfIllumFromMaskAlpha">
/// Whether the model shader lights the surface from <paramref name="MaskTexture"/>'s alpha (<c>$selfillum_envmapmask_alpha</c>,
/// B720): <c>a = 8 * mask.a</c>, <c>diffuse = max( 0, 1 - a ) * diffuse + a * selfIllumTint * albedo</c>
/// (<c>vertexlit_and_unlit_generic_ps2x.fxc:431-437</c>), set where the value is not zero and the mask is sampled
/// (<c>vertexlitgeneric_dx9_helper.cpp:466-472</c>, <c>:812</c>).
/// </param>
/// <param name="UndefinedBySwitches">
/// The switch states (<see cref="MaterialSwitches.Bit"/>) whose params pass undefines this envmap, for a material the skin
/// shader never draws (B720); a skin material's states are its generic reflections. Under <c>mat_bumpmap 0</c> the generic
/// pass clears <c>$normalmapalphaenvmapmask</c> from a bump map with no warp (<c>vertexlitgeneric_dx9_helper.cpp:173-187</c>),
/// and an <c>$envmapmask</c> or <c>$basealphaenvmapmask</c> beside the bump map then undefines the envmap (<c>:197-211</c>).
/// </param>
/// <param name="LightmappedNormalMapAlpha">
/// A LightmappedGeneric or WorldVertexTransition material masked by <c>$normalmapalphaenvmapmask</c>, which its params pass
/// never clears (<c>lightmappedgeneric_dx9_helper.cpp:142-152</c>): its draw binds <c>$bumpmap</c> to sampler 4 whether or
/// not one loaded (<c>:814-818</c>), so with none named, or under <c>mat_bumpmap 0</c>, it reads the error texture (B720).
/// </param>
/// <param name="MaskAlone">
/// There is no reflection here, only a mask whose alpha lights the surface (<paramref name="SelfIllumFromMaskAlpha"/>): the
/// shader asks for <c>$envmapmask</c> and not for <c>$envmap</c> (<c>vertexlitgeneric_dx9_helper.cpp:466-472</c>, <c>:812</c>; B1255).
/// </param>
/// <remarks>
/// **Three, because the switches change which <c>InitParams</c> ran and what it left** (B720 remainder). TF2 reloads every
/// material on a change of either (<c>materialsystem.dll</c> <c>FUN_180018fd0</c> calls <c>ReloadMaterials( NULL )</c>,
/// <c>FUN_18001b050</c>, which uncaches every material without keeping its vars, <c>FUN_18000a600</c>), so each reload
/// re-parses the VMT and runs <c>InitShaderParams</c> over string vars (<c>FUN_1800095e0</c> → <c>FUN_180007a40</c> →
/// <c>FUN_180008d20</c>, then <c>FUN_18004fd60</c>). `WantsSkinShader` there sees no texture (`IsTexture()` is the var's
/// type, <c>imaterialvar.h:143-146</c>), so only <c>$phong</c> with <c>$basemapalphaphongmask 1</c> under
/// <c>mat_phong 1</c> takes <c>InitParamsSkin_DX9</c>; every other material runs the generic one, whose
/// <c>$normalmapalphaenvmapmask</c> survives only with a tangent space, which <c>mat_bumpmap 0</c> withdraws from a
/// bump map with no light warp (<c>vertexlitgeneric_dx9_helper.cpp:173-187</c>).
/// </remarks>
public readonly record struct MapEnvmapShading(
    (float Red, float Green, float Blue) Tint,
    float Contrast,
    float Saturation,
    bool MaskedByBaseAlpha,
    float Fresnel,
    bool MaskedByNormalMapAlpha,
    EnvMapMask? SkinMask = null,
    float SkinFresnel = 0f,
    MapGenericReflection? Generic = null,
    MapGenericReflection? GenericWithBumpMapOff = null,
    MapGenericReflection? GenericWithBothOff = null,
    bool UndefinedWithoutSpecular = false,
    MapTexture? MaskTexture = null,
    bool MaskedByMaskTexture = false,
    bool MaskAtItsOwnCoordinate = false,
    bool SelfIllumFromMaskAlpha = false,
    int UndefinedBySwitches = 0,
    bool LightmappedNormalMapAlpha = false,
    bool MaskAlone = false);

/// <summary>A skin material's reflection as <c>DrawVertexLitGeneric_DX9_Internal</c> draws it instead (B720).</summary>
/// <param name="Tint"><c>$envmaptint</c> converted gamma to linear, as the generic path sends it (<c>:1096</c>).</param>
/// <param name="Contrast"><c>$envmapcontrast</c>, which the skin shader does not read.</param>
/// <param name="Saturation">
/// <c>$envmapsaturation</c>, which the skin shader does not read. **Zero where the VMT names none and
/// <c>InitParamsSkin_DX9</c> ran**: it initialises neither envmap float (<c>skin_dx9_helper.cpp:48-121</c>), and the shader
/// system then fills an undefined <c>SHADER_PARAM_TYPE_FLOAT</c> with 0, not with its declared "1.0"
/// (<c>materialsystem.dll</c> <c>FUN_18004fd60</c>, case 7, <c>SetFloatValue( 0 )</c>).
/// </param>
/// <param name="BlackBase">
/// No <c>$basetexture</c>, so the generic path binds <c>TEXTURE_BLACK</c> for its envmap (<c>:938-941</c>) where the
/// skin shader binds white (<c>skin_dx9_helper.cpp:527-530</c>).
/// </param>
/// <param name="MaskedByBaseAlpha">That setting's base-alpha mask (non-bump shader only), as the flags its params pass and init leave.</param>
/// <param name="MaskedByNormalMapAlpha">That setting's bump-alpha mask (bump shader, bump map loaded).</param>
/// <param name="UndefinedWithoutSpecular">Whether <c>mat_specular 0</c> undefines that setting's envmap (its params pass, B720 part 5).</param>
/// <param name="MaskedByMaskTexture">Whether that setting samples <see cref="MapEnvmapShading.MaskTexture"/>: the generic init loaded it.</param>
public readonly record struct MapGenericReflection(
    (float Red, float Green, float Blue) Tint,
    float Contrast,
    float Saturation,
    bool BlackBase,
    bool MaskedByBaseAlpha = false,
    bool MaskedByNormalMapAlpha = false,
    bool UndefinedWithoutSpecular = false,
    bool MaskedByMaskTexture = false);

/// <summary>A material's specular highlight, <c>$phong</c>.</summary>
/// <param name="Exponent">How tight the highlight is; 5 by default, which is broad.</param>
/// <param name="Boost">
/// How far it is pushed past the light's own brightness. **One calibration with the mask**, which
/// the parameter's own declaration says: "specular mask channel should be authored to account for
/// this".
/// </param>
/// <param name="Fresnel">
/// <c>$phongfresnelranges</c>, **already encoded** as <c>((mid-min)*2, mid, (max-mid)*2)</c> the way
/// the shader wants it. The raw triple is silently wrong rather than obviously wrong.
/// </param>
/// <param name="Tint">The colour the highlight is multiplied by; white unless <c>$phongtint</c>.</param>
/// <param name="MaskedByBaseAlpha">
/// Whether the mask is the base texture's alpha rather than the bump map's. The flag also asserts
/// there is no normal map at all.
/// </param>
/// <remarks>
/// **330 materials on cp_process ask for this, and it is why every model reads dull.** TF2's
/// characters and weapons take most of their definition from a highlight that moves with the light,
/// and a viewer without it draws them as flat colour.
/// </remarks>
/// <param name="Rim">The rim light along the silhouette, or null for a material without one.</param>
/// <param name="ExponentFromMap">
/// Whether <see cref="Exponent"/> is superseded by the exponent map's RED channel (B334). The
/// engine encodes this as a negative constant and lets the shader choose —
/// <c>fSpecExp = (g_EyePos_SpecExponent.w &gt;= 0.0) ? w : (1.0f + 149.0f * vSpecExpMap.r)</c> — so
/// the flag travels as its own boolean here and is turned back into Valve's sentinel at the buffer.
/// </param>
/// <param name="ExponentFactor">
/// <c>$phongexponentfactor</c>, which replaces the fixed 149 with the material's own multiplier:
/// <c>fSpecExp = 1.0f + factor * vSpecExpMap.r</c> under the <c>PHONG_USE_EXPONENT_FACTOR</c>
/// combo. Null for the great majority; 60 of the 30,684 materials TF2 ships state one.
/// </param>
/// <param name="TintFromAlbedo">
/// Whether the highlight is tinted by the albedo through the exponent map's GREEN channel, which
/// an all-zero <c>$phongtint</c> beside <c>$phongalbedotint</c> REQUESTS rather than states.
/// </param>
public readonly record struct MapPhong(
    float Exponent,
    float Boost,
    (float Low, float Mid, float High) Fresnel,
    (float Red, float Green, float Blue) Tint,
    bool MaskedByBaseAlpha,
    MapRimLight? Rim = null,
    bool ExponentFromMap = false,
    float? ExponentFactor = null,
    bool TintFromAlbedo = false);

/// <summary>The light along a model's silhouette, <c>$rimlight</c>.</summary>
/// <param name="Exponent">How tightly it hugs the edge; 4 by default, against phong's 5.</param>
/// <param name="Boost">
/// How much of the surroundings the rim picks up. It scales the half that comes from the ambient
/// cube rather than from the light, which is what lets a model catch its surroundings on the edge
/// with no direct light on it.
/// </param>
/// <remarks>
/// **Nested inside <see cref="MapPhong"/> because it cannot exist without it**, and that is the
/// engine's own dispatch rather than a simplification here: rim lighting lives in the Skin shader,
/// which <c>VertexLitGeneric</c> reaches only when <c>$phong</c> is set. A material asking for a rim
/// and no phong gets neither.
///
/// **It is folded in with <c>max</c>, not added** — Valve's comment says why: *"Fold rim lighting
/// into specular term by using the max so that we don't really add light twice"*. Adding
/// double-counts on the silhouette of anything shiny, which is exactly where both terms peak.
/// </remarks>
/// <param name="MaskControl">
/// How much of the rim the exponent map's ALPHA masks — <c>g_RimMaskControl</c>, zero for a
/// material that does not ask (B334). Three conditions gate it at once:
/// <c>bHasRimMaskMap = bHasSpecularExponentTexture &amp;&amp; bHasRimLight &amp;&amp; $rimmask != 0</c>
/// (<c>skin_dx9_helper.cpp:263</c>). With any one missing it is zero and <c>lerp(1, a, 0)</c> is 1,
/// which is why <c>$rimmask</c> counted as inert for as long as no exponent texture was read.
///
/// **A float rather than a flag**, because the engine gates on the integer and writes the float.
/// </param>
public readonly record struct MapRimLight(
    float Exponent,
    float Boost,
    float MaskControl = 0f);

/// <summary>A material's baked reflection: six cube faces and how to shade them.</summary>
/// <param name="Faces">
/// The six cube directions in Valve's order, which is <c>+X, −X, +Y, −Y, +Z, −Z</c> — the same
/// order D3D's <c>TextureCube</c> wants, so this uploads as-is. The file's seventh face is a
/// fallback spheremap and is not here.
/// </param>
/// <param name="Shading">The material's <c>$envmap*</c> parameters.</param>
/// <remarks>
/// **Not deduplicated, deliberately.** 51 of cp_process_final's materials reference 43 cubemaps, so
/// interning would save eight copies of a 24 KB image — under 200 KB against a lightmap atlas of
/// 2048x3485. Keeping one per material makes this list parallel to every other in
/// <see cref="MapAssets"/>, which is the property the renderer indexes on.
/// </remarks>
public readonly record struct MapCubemap(
    IReadOnlyList<MapTexture> Faces,
    MapEnvmapShading Shading);

/// <summary>One cubemap the map baked, and where it stands.</summary>
/// <param name="Placement">The lump's own record, carried whole.</param>
/// <param name="Faces">The six cube directions, in the same order as <see cref="MapCubemap"/>.</param>
/// <remarks>
/// **The map's cubemaps as PLACEMENTS rather than as one material's reflection**, which is what a
/// model needs. A brush face's cubemap was chosen by vbsp and baked into its material name, so the
/// renderer never has to know where any of them are. A model's is chosen at draw time from where it
/// stands, so it does — see <c>BspCubemaps.Closest</c>.
///
/// The lump record is carried rather than copied out into loose coordinates, so nothing downstream
/// has to rebuild one — and rebuilding one means inventing a <c>Size</c>, where 0 is an escape value
/// meaning "the default" rather than a size.
/// </remarks>
public readonly record struct MapPlacedCubemap(
    BspCubemap Placement,
    IReadOnlyList<MapTexture> Faces);

/// <summary>Everything one material resolved to.</summary>
/// <param name="Texture">The base texture, or null when it could not be found.</param>
/// <param name="Blend">The second layer of a blend material, or null.</param>
/// <param name="Detail">The detail pattern, or null.</param>
/// <param name="Bump">The bump map, or null.</param>
/// <param name="Proxies">The proxies the material runs, evaluated per bind.</param>
/// <param name="Declared">Every parameter the VMT named, for reporting the unimplemented ones.</param>
/// <param name="Shader">
/// The shader the material names. Carried for the census: a shader decides what its parameters
/// MEAN, and Modulate declared nothing unfamiliar while drawing entirely differently.
/// </param>
/// <param name="Cubemap">The baked reflection this material names, or null.</param>
/// <param name="LocalReflection">
/// How to shade the map's own cubemap, for a material that asks for the literal <c>env_cubemap</c>
/// and so has no cubemap of its own; or a mask that lights a material reflecting nothing
/// (<see cref="MapEnvmapShading.MaskAlone"/>). Null for every other material.
/// </param>
/// <param name="Phong">The specular highlight this material asks for, or null.</param>
/// <param name="LightWarp">The authored lighting ramp, or null for a linear falloff.</param>
/// <param name="SelfIllumMask">
/// Which parts light themselves, or null — in which case the base map's ALPHA says, which is the
/// engine's own fallback rather than "nothing glows" (B327).
/// </param>
/// <param name="PhongExponentMap">
/// The per-texel exponent, albedo tint and rim mask, or null — in which case the engine binds WHITE
/// and the arithmetic still runs (B334).
/// </param>
/// <param name="Variables">
/// Every numeric parameter the material declares, for the proxy chain to read (B340). A proxy's
/// source is looked up on the MATERIAL — <c>FindVar</c> — not only among what earlier proxies
/// wrote, so a chain seeded from proxy outputs alone drops any operation reading a declared
/// constant. Null for a material that declares none.
/// </param>
/// <param name="AnimationFrames">
/// Every frame of the base texture, for a material whose <c>AnimatedTexture</c> proxy animates
/// <c>$basetexture</c> (B341); null for everything else. 152 shipped materials do, and they animate
/// UNCONDITIONALLY — unlike the 6,735 that animate <c>$detail</c>, whose blend factor is gated
/// behind <c>BurnLevel</c>.
/// </param>
/// <param name="DetailAnimation">
/// The texture PATH whose frames this material's <c>$detail</c> animates, or null (B342). A path
/// rather than the frames themselves, because 6,735 materials animate one file and holding the
/// frames per material would decode 121 images thousands of times — the engine loads it once and
/// points every material at the same <c>ITexture</c>.
/// </param>
/// <param name="Water">A <c>Water</c> material's shading parameters, null for every other shader (B62).</param>
/// <param name="BlendModulation">The <c>$blendmodulatetexture</c>, null for a material that names none (B514).</param>
/// <param name="Bump2">The <c>$bumpmap2</c> of a lightmapped material that has a first one; null otherwise (B514).</param>
/// <param name="BumpMarks">
/// The switch states (<see cref="MaterialSwitches.Bit"/>) under which a model drawing it is flagged bump mapped and loses
/// its baked colours: <see cref="VmtMaterial.MarksModelBumpMappedUnder"/> at each (B514, B720).
/// </param>
/// <param name="NeedsFrameBuffer">A model material that needs the frame-buffer copy whatever its cloak (<see cref="FrameBufferUse"/>, B711).</param>
/// <remarks>
/// A record rather than a longer and longer tuple: at four members the positional form stops
/// saying which is which at the call site, and two of these are the same type.
/// </remarks>
public readonly record struct ResolvedMaterial(
    MapTexture? Texture,
    MapTexture? Blend,
    MapDetail? Detail,
    MapBump? Bump,
    IReadOnlyList<MaterialProxy>? Proxies = null,
    IReadOnlyCollection<string>? Declared = null,
    string Shader = "",
    MapCubemap? Cubemap = null,
    MapEnvmapShading? LocalReflection = null,
    MapPhong? Phong = null,
    MapTexture? LightWarp = null,
    MapTexture? SelfIllumMask = null,
    MapTexture? PhongExponentMap = null,
    IReadOnlyDictionary<string, (float Red, float Green, float Blue)>? Variables = null,
    IReadOnlyList<MapTexture>? AnimationFrames = null,
    string? DetailAnimation = null,
    MapWater? Water = null,
    MapTexture? BlendModulation = null,
    int BumpMarks = 0,
    MapTexture? Bump2 = null,
    bool NeedsFrameBuffer = false);

// GameArchives moved to Tf2DemoSalvage.Content.Assets on 2026-08-22 (D53's sibling): every other
// reader of the game's files already lived there, and sound needs it now as well as the renderer.

/// <summary>
/// Everything needed to draw one map as the game draws it.
/// </summary>
/// <remarks>
/// **Resolution order is the map first, then the game.** A community map ships overrides of stock
/// materials in its own pakfile, and the game's copy is not the one it was built against.
///
/// **A missing texture is normal and must stay cheap.** Of cp_process_final's 211 materials, three
/// resolve to nothing even with the game installed — and on a machine without TF2, most would.
/// Those faces draw with the material's <c>reflectivity</c> instead, which is the average colour the
/// map compiler recorded from the texture: not the texture, but the right colour, and free.
/// </remarks>
public sealed class MapAssets
{
    private MapAssets(
        IReadOnlyList<MapTexture?> textures,
        IReadOnlyList<MapTexture?> blendTextures,
        IReadOnlyList<MapDetail?> details,
        IReadOnlyList<MapBump?> bumps,
        IReadOnlyList<MapCubemap?> cubemaps,
        IReadOnlyList<IReadOnlyList<MaterialProxy>> proxies,
        IReadOnlyList<BspMaterial> materials,
        IReadOnlyList<string> shaders,
        LightmapAtlas lightmaps,
        int resolved,
        int missing)
    {
        Shaders = shaders;
        Textures = textures;
        BlendTextures = blendTextures;
        Details = details;
        Bumps = bumps;
        Cubemaps = cubemaps;
        Proxies = proxies;
        Materials = materials;
        Lightmaps = lightmaps;
        Resolved = resolved;
        Missing = missing;
    }

    /// <summary>A table of hand-built materials and nothing else: no map, no game install (B635's synthetic guard).</summary>
    /// <param name="textures">Each material's base texture and flags, by table index.</param>
    /// <param name="shaders">Each material's shader name, by the same index.</param>
    /// <param name="waters">Each material's <c>Water</c> parameters by the same index, or null for none (B657's synthetic water).</param>
    /// <param name="hdr">The map's HDR type, which decides whether loading it recreates the water targets (B662).</param>
    /// <param name="bumps">Each material's bump map by the same index, or null for none.</param>
    /// <param name="cubemaps">Each material's baked cube by the same index, or null for none.</param>
    /// <param name="phong">Each material's highlight by the same index, or null for none (B720's synthetic skin).</param>
    /// <param name="lightWarps">Each material's <c>$lightwarptexture</c> by the same index, or null for none (B725).</param>
    /// <param name="localReflections">Each material's <c>env_cubemap</c> shading by the same index, or null for none (B725).</param>
    /// <param name="placedCubemaps">The map's placed cubes, which an <c>env_cubemap</c> material reflects (B725).</param>
    /// <param name="proxies">Each material's proxies by the same index, or none (B754's <c>WeaponSkin</c>).</param>
    /// <param name="compositorTextures">What a war paint composite reads, by name (B754); none when null.</param>
    /// <param name="wireframe">The studio render's wireframe material among these (B788), or null for none.</param>
    /// <param name="overrideMaterials">Whole-model override materials among these, by VMT path (B325); none when null.</param>
    /// <param name="animationFrames">Each material's <c>$basetexture</c> frames by the same index, or null for none (B788).</param>
    /// <param name="engineWireframes">The engine's debug wireframe materials among these, by path (B803); none when null.</param>
    /// <param name="particleMaterials">The particle materials, by name; none when null.</param>
    /// <param name="variables">What each material declares for its proxies to read, by the same index (B904); none when null.</param>
    /// <param name="details">Each material's <c>$detail</c> by the same index, or null for none (B991).</param>
    /// <param name="lightmaps">The lightmap page, or null for one that holds only the reserved white texels (B1084).</param>
    /// <param name="water">The map's water, or null for none (B1229).</param>
    /// <param name="blends">Each material's second texture by the same index, or null for none (B1356).</param>
    /// <returns>Assets whose every other per-material slot is empty.</returns>
    internal static MapAssets ForMaterials(
        IReadOnlyList<MapTexture?> textures,
        IReadOnlyList<string> shaders,
        IReadOnlyList<MapWater?>? waters = null,
        Content.Bsp.HdrType hdr = Content.Bsp.HdrType.None,
        IReadOnlyList<MapBump?>? bumps = null,
        IReadOnlyList<MapCubemap?>? cubemaps = null,
        IReadOnlyList<MapPhong?>? phong = null,
        IReadOnlyList<MapTexture?>? lightWarps = null,
        IReadOnlyList<MapEnvmapShading?>? localReflections = null,
        IReadOnlyList<MapPlacedCubemap>? placedCubemaps = null,
        IReadOnlyList<IReadOnlyList<MaterialProxy>>? proxies = null,
        IReadOnlyDictionary<string, MapTexture>? compositorTextures = null,
        WireframeMaterial? wireframe = null,
        IReadOnlyDictionary<string, int>? overrideMaterials = null,
        IReadOnlyList<IReadOnlyList<MapTexture>?>? animationFrames = null,
        IReadOnlyDictionary<string, WireframeMaterial>? engineWireframes = null,
        IReadOnlyDictionary<string, ParticleMaterial>? particleMaterials = null,
        IReadOnlyList<IReadOnlyDictionary<string, (float Red, float Green, float Blue)>?>? variables = null,
        IReadOnlyList<MapDetail?>? details = null,
        LightmapAtlas? lightmaps = null,
        BspWater? water = null,
        IReadOnlyList<MapTexture?>? blends = null)
    {
        ArgumentNullException.ThrowIfNull(textures);
        ArgumentNullException.ThrowIfNull(shaders);

        int count = textures.Count;

        return new MapAssets(
            textures,
            blends ?? new MapTexture?[count],
            details ?? new MapDetail?[count],
            bumps ?? new MapBump?[count],
            cubemaps ?? new MapCubemap?[count],
            proxies ?? [.. Enumerable.Repeat<IReadOnlyList<MaterialProxy>>([], count)],
            [.. Enumerable.Range(0, count).Select(index => new BspMaterial($"synthetic/{index}", (1f, 1f, 1f), 1, 1))],
            shaders,
            lightmaps ?? LightmapAtlas.Pack([]),
            count,
            0)
        {
            Waters = waters ?? [],
            Water = water ?? new BspWater([], []),
            Hdr = hdr,
            Phong = phong ?? [],
            LightWarps = lightWarps ?? [],
            LocalReflections = localReflections ?? [],
            PlacedCubemaps = placedCubemaps ?? [],
            CompositorTextures = compositorTextures ?? new Dictionary<string, MapTexture>(),
            ParticleMaterials = particleMaterials ?? EmptyMaterials,
            Wireframe = wireframe,
            EngineWireframes = engineWireframes ?? new Dictionary<string, WireframeMaterial>(StringComparer.OrdinalIgnoreCase),
            OverrideMaterials = overrideMaterials ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            AnimationFrames = animationFrames ?? [],
            Variables = variables ?? [],
        };
    }

    /// <summary>Each drawn static prop's model shape and placement, by its index in the map's lump — for its decals (B421).</summary>
    public IReadOnlyDictionary<int, PlacedProp> PlacedProps { get; init; } = new Dictionary<int, PlacedProp>();

    /// <summary>Every static prop, drawn as a model (B426, D198).</summary>
    public IReadOnlyList<Core.Scene.SceneProp> StaticModels { get; init; } = [];

    /// <summary>The baked static props' colours per corner, by their model draw's entity index (B426).</summary>
    public IReadOnlyDictionary<int, float[]> StaticModelColours { get; init; } = new Dictionary<int, float[]>();

    /// <summary>
    /// Materials that replace a whole model's own, keyed by their VMT path (B325).
    /// </summary>
    /// <remarks>
    /// **The engine's `ForcedMaterialOverride`, which is not a skin swap.** A skin picks a different
    /// entry from the model's OWN material table; this replaces every one of them with a single
    /// material the model never mentions —
    /// <c>m_MaterialOverride.Init( materialOverrideFilename, TEXTURE_GROUP_CLIENT_EFFECTS )</c> in
    /// `C_TFRagdoll::CreateTFRagdoll` (`c_tf_player.cpp:972`), bound by
    /// `modelrender->ForcedMaterialOverride( pOverrideMaterial )`
    /// (`c_baseanimating.cpp:3438`).
    ///
    /// **Resolved at map load rather than on demand, and the reason is where the loaders live.**
    /// `Resolve` needs the pakfile and the game archives, which exist only while a map is being
    /// read — `MapAssets` keeps neither. Two textures is a negligible eager cost against retaining
    /// both readers for the life of a map, and it avoids a lazy cache whose first READ is a write
    /// (`docs/memory/a-lazy-cache-makes-reading-a-write.md`).
    ///
    /// **A missing entry is normal.** These live in the game install, so a machine without TF2
    /// resolves none of them and a corpse keeps its own materials — which is the same thing the
    /// engine does when `m_MaterialOverride` fails to init.
    ///
    /// **An INDEX into the ordinary material table, not a texture, and the difference is the whole
    /// point.** A material is not its base map: gold's look is mostly
    /// `$envmap cubemaps/cubemap_gold001` with `$envmaptint [1.5 1.2 .2]`, `$phongboost` and a rim
    /// term, and ice adds a bump, a phong warp and a light warp. The first version of this held a
    /// <c>MapTexture</c> per path and swapped only slot 0, so a golden corpse would have drawn a
    /// flat 32-pixel swatch with the PLAYER material's cubemap, phong and detail still applied —
    /// the shape of a divergence that looks implemented. Appending them to the table the map's own
    /// and every model's materials already share means the whole material follows: every texture
    /// slot, every shader constant, the proxies, the blend state and the depth state.
    /// </remarks>
    public IReadOnlyDictionary<string, int> OverrideMaterials { get; init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The studio render's own wireframe material, which draws every model mesh under <c>mat_wireframe</c> (B788); null when it did not load.</summary>
    /// <remarks>
    /// **Read** (`studiorender.dll`, disassembled): `R_StudioSetupSkinAndLighting` (`0x1800041c0`) tests
    /// `StudioRenderConfig_t::bWireframe` (`0x1800041ec`) and no forced material (`+0x250`), then binds `+0x8b0` under
    /// `bDrawZBufferedWireframe` and `+0x8a8` otherwise, in place of the mesh's own. The two names sit together in the
    /// binary, `//platform/materials/debug/debugmrmwireframe` (`0x180080b18`) and `…zbuffer` (`0x180080b48`); the load at
    /// `0x1800527eb` puts the first in `+0x8a8` (B788 review 1). `engine.dll` `UpdateStudioRenderConfig` (`0x1800f56c0`) zeroes the config
    /// (`0x1800f5703`-`0x1800f571d`) and never sets `bDrawZBufferedWireframe`, so a demo's view takes `debugmrmwireframe`: shader
    /// <c>Wireframe</c>, <c>$color [0 1 1]</c>, <c>$ignorez 1</c> (the VMT `platform_misc` and `hl2_misc` both ship).
    /// </remarks>
    public WireframeMaterial? Wireframe { get; init; }

    /// <summary>The material the studio render draws every model mesh with under <c>mat_wireframe</c> (B788).</summary>
    public const string WireframeMaterialPath = "debug/debugmrmwireframe";

    /// <summary>The engine's own debug wireframe materials that loaded, by path (B803); a path that did not load is absent.</summary>
    /// <remarks>
    /// **Read** (`engine.dll` of 2026-10-07, disassembled; findings 113): `FUN_1800f6f80` loads them into globals whatever the
    /// dxlevel (the `CMP 0x5a` at `0x1800f71bb` skips only the render targets after them), and the world, brush, displacement
    /// and decal passes bind them under <c>mat_wireframe</c> — <see cref="WorldWireframePath"/> and its <c>zbuffer</c> twin,
    /// <see cref="DisplacementWireframePath"/>, <see cref="DecalWireframePath"/>.
    /// </remarks>
    public IReadOnlyDictionary<string, WireframeMaterial> EngineWireframes { get; init; } =
        new Dictionary<string, WireframeMaterial>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Overlaid on every world and brush surface under every non-zero <c>mat_wireframe</c> but 2, `0x18069b3e0`: as their
    /// triangles, or under 3 as each face's own outline (`FUN_1800e6780` binds it too).
    /// </summary>
    public const string WorldWireframePath = "debug/debugworldwireframe";

    /// <summary>Overlaid in its place under <c>mat_wireframe</c> 2, `0x18069b3e8` (`FUN_1800dc720`).</summary>
    public const string WorldWireframeZBufferPath = "debug/debugworldwireframezbuffer";

    /// <summary>A displacement draws with this alone under <c>mat_wireframe</c>, `0x18069b3c8` (`FUN_1800c2140`).</summary>
    public const string DisplacementWireframePath = "debug/debugwireframe";

    /// <summary>A world decal draws with this in place of its own under <c>mat_wireframe</c>, `0x18069b3f8` (`FUN_1800c6210`).</summary>
    public const string DecalWireframePath = "debug/debugdecalwireframe";

    /// <summary>The five wireframe VMTs as `platform_misc` ships them, read only when the archives lack them (B833).</summary>
    /// <remarks>
    /// **Above Valve** (`docs/ABOVE-VALVE.md`): TF2 cannot run without its archives, but this viewer must, and without these
    /// `mat_wireframe` drew nothing on a machine with no install. The text is the shipped files' (`game-file` probe,
    /// 2026-11-24) less their comment lines; only the shader, `$color` and `$ignorez` are read.
    /// </remarks>
    private static readonly Dictionary<string, byte[]> BuiltInWireframes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["materials/" + WorldWireframePath + ".vmt"] =
            "\"Wireframe\" { \"$color\" \"[ 0.90 0.50 0.50 ]\" \"$ignorez\" 1 \"$decal\" 1 \"%noToolTexture\" 1 }"u8.ToArray(),
        ["materials/" + WorldWireframeZBufferPath + ".vmt"] =
            "\"Wireframe\" { \"$color\" \"[0 1 .5]\" \"$ignoreZ\" 0 \"%noToolTexture\" 1 }"u8.ToArray(),
        ["materials/" + DisplacementWireframePath + ".vmt"] =
            "\"Wireframe\" { \"$color\" \"[ 1.00 1.00 1.00 ]\" \"$ignorez\" 0 \"$decal\" 1 \"%noToolTexture\" 1 }"u8.ToArray(),
        ["materials/" + DecalWireframePath + ".vmt"] =
            "\"Wireframe\" { \"$color\" \"[ 1.00 1.00 0.00 ]\" \"$ignorez\" 1 \"$decal\" 1 \"%noToolTexture\" 1 }"u8.ToArray(),
        ["materials/" + WireframeMaterialPath + ".vmt"] =
            "\"Wireframe\" { \"$color\" \"[ 0.00 1.00 1.00 ]\" \"$ignorez\" 1 \"$decal\" 1 \"$model\" 1 \"%noToolTexture\" 1 }"u8.ToArray(),
    };

    /// <summary>A file from the archives, or the built-in copy of a wireframe VMT when they lack it (B833).</summary>
    private static byte[]? ReadGameFile(GameArchives archives, string path) =>
        archives.Read(path) ?? BuiltInWireframes.GetValueOrDefault(path);

    /// <summary>
    /// The textures the demo's war paint composites read, by their name under `materials/` (B754); a name that did not
    /// load is absent, which fails its composite as the engine's does (findings 111 §3.1).
    /// </summary>
    public IReadOnlyDictionary<string, MapTexture> CompositorTextures { get; init; } =
        new Dictionary<string, MapTexture>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Reads every particle and sprite texture's file once and keeps none, so that the draw that first needs one finds it in
    /// Windows' own file cache (B968).
    /// </summary>
    /// <returns>How many files' textures were read.</returns>
    /// <remarks>
    /// Not parity: TF2 has a precached particle system's textures on the device. Ours go up at their first draw, as before
    /// B968, when the load held them all in memory: on f12 they are 0.9 GB there or on the device, for effects most of which
    /// no demo shows.
    /// </remarks>
    public int ReadSheetsAhead()
    {
        byte[] buffer = [];
        int read = 0;

        byte[] Into(int bytes)
        {
            if (buffer.Length < bytes)
            {
                buffer = new byte[System.Numerics.BitOperations.RoundUpToPowerOf2((uint)bytes)];
            }

            return buffer;
        }

        foreach (TextureImage image in ParticleMaterials.Values.Concat(SpriteMaterials.Values.Select(sprite => sprite.Material))
            .SelectMany(material => new[] { material.Sheet, material.CableBump, material.Refract?.NormalMap, material.Refract?.RefractTintTexture })
            .OfType<MapTexture>()
            .Select(texture => texture.Image)
            .DistinctBy(image => image.Levels))
        {
            try
            {
                _ = image.Loaded(Into);
                read++;
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                // The draw asks again and says what it draws instead.
                Core.Diagnostics.DecodeLog.Lost("assets", "an effect's texture did not read ahead", failure);
            }
        }

        return read;
    }

    /// <summary>A texture with its pixels in memory, for one the device first takes in the middle of play: no draw reads a disk.</summary>
    /// <remarks>One whose file has gone since its header was read is left as it is: its draw says what it draws instead.</remarks>
    private static MapTexture Held(MapTexture texture)
    {
        try
        {
            return texture with { Image = texture.Image.Loaded() };
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            Core.Diagnostics.DecodeLog.Lost("assets", "a texture's file could not be read again", failure);

            return texture;
        }
    }

    /// <summary>Every compositor source, read from the map's pakfile first and then the game's, as any texture is.</summary>
    private static Dictionary<string, MapTexture> LoadCompositorTextures(
        ILogger assets, GameArchives archives, PakFile pak, int maximumTextureSize, IReadOnlyCollection<string> names)
    {
        Dictionary<string, MapTexture> loaded = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in names)
        {
            if (LoadPackedTexture(assets, archives, pak, maximumTextureSize, $"materials/{name}.vtf") is { IsErrorTexture: false } texture)
            {
                loaded[name] = Held(texture);
            }
        }

        if (names.Count > 0)
        {
            assets.LogInformation("{Message}", $"{loaded.Count} of {names.Count} war paint compositor textures read");
        }

        return loaded;
    }

    /// <summary>Every material the scene may ask for by name rather than by index.</summary>
    /// <remarks>
    /// **A fixed list, because the engine's are fixed.** `CreateTFRagdoll` and `InitInvulnerableMaterial` name two paths each
    /// as string literals; nothing computes one. Keeping the list here rather than accepting an
    /// arbitrary path means a map load cannot be made to read whatever a demo asks for.
    /// </remarks>
    private static readonly string[] OverrideMaterialPaths =
    [
        "models/player/shared/gold_player",
        "models/player/shared/ice_player",
        "models/effects/invulnfx_red",
        "models/effects/invulnfx_blue",
    ];

    /// <summary>One texture transform, composed, or null when the material states none.</summary>
    /// <remarks>
    /// **Null and the identity are kept apart on purpose.** A material naming
    /// <c>"center .5 .5 scale 1 1 rotate 0 translate 0 0"</c> HAS asked for a transform that happens
    /// to change nothing, and a census counting the parameter as consumed needs to see that; a
    /// material naming none has not asked at all. Collapsing them would report the parameter as
    /// unused on every map that states it neutrally (B332).
    /// </remarks>
    private static TextureTransform? Transform(string? text) =>
        text is null ? null : MaterialProxies.TextureTransformFrom(text);

    /// <summary>Reads the map's detail props and the one sheet they are drawn from (B360, B361).</summary>
    /// <param name="assets">Where the counts and any refusal are reported.</param>
    /// <param name="map">The map's bytes, which carry the <c>dprp</c> game lump.</param>
    /// <param name="entities">The map's entity lump, which names the sheet they are cut from.</param>
    /// <param name="pak">The map's own pakfile, searched before the game's archives.</param>
    /// <param name="archives">The game's archives.</param>
    /// <param name="maximumTextureSize">The upload limit, as for every other material.</param>
    /// <returns>The props, the rectangles they index, and the sheet — all empty when there are none.</returns>
    /// <remarks>
    /// **The grass, and it is why a Source outdoor map reads as ground rather than as a texture.**
    /// `vbsp` scatters thousands of these from a material's `%detailtype`; `koth_harvest_final`
    /// carries 28,699 and this project drew none of them until B360.
    ///
    /// **Read, not built.** A detail sprite's geometry depends on where the eye is — its alpha comes
    /// from the distance and two of the three orientations have their angles recomputed from the
    /// view every frame — so there is nothing to bake at load and the quads are built per view by
    /// <see cref="DetailSprites"/>. The first version of this DID bake them, and drew NONE of
    /// `cp_granary`'s grass as a result: every one of that map's 19,189 sprites is screen-aligned.
    ///
    /// **The sheet does NOT join the material table**, and that is the change B361 made. It is not
    /// indexed by any face or batch — one dedicated pass draws every detail sprite through it — so
    /// putting it in the shared table would add an entry nothing indexes and shift nothing else,
    /// which is a needless disturbance of an order that is load-bearing everywhere else.
    /// </remarks>
    /// <param name="textures">The load's shared texture files (finding 80).</param>
    private static (IReadOnlyList<BspDetailProp> Props, IReadOnlyList<BspDetailSprite> Rectangles,
        MapTexture? Sheet, IReadOnlyList<string> Models) LoadDetailSprites(
        ILogger assets,
        ReadOnlyMemory<byte> map,
        IReadOnlyList<BspEntity> entities,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        TextureFiles? textures)
    {
        IReadOnlyList<BspDetailProp> objects;
        IReadOnlyList<BspDetailSprite> sprites;

        // **The model dictionary, which this discarded until B363.** It is the first of the lump's
        // three arrays and the only thing that can turn a model-type prop's index into a path.
        IReadOnlyList<string> models;

        try
        {
            (models, sprites, objects) = BspDetailProps.Read(map);
        }
        catch (InvalidDataException failure)
        {
            // Named rather than swallowed: a map whose detail lump this reader cannot walk is a
            // map drawn without its grass, and that is a difference somebody would report as
            // "the ground looks bare" with nothing in the log to point at.
            assets.LogWarning(failure, "reading the map's detail props");
            return ([], [], null, []);
        }

        if (objects.Count == 0)
        {
            return ([], [], null, []);
        }

        // **The map picks the sheet, and nearly every map picks a different one** (B364). All 234
        // installed maps set `worldspawn`'s `detailmaterial`; only 49 set it to the default. Using
        // the default regardless drew `_2fort`'s desert grass on `koth_harvest_final`, whose own
        // sheet is a different colour entirely.
        string name = BspEntities.DetailSpriteMaterial(entities);

        ResolvedMaterial material = Resolve(assets, name, pak, archives, maximumTextureSize, textures: textures);

        if (material.Texture is not { } sheet)
        {
            // The machine without TF2 reaches this on every map (`docs/memory/ci-is-the-machine-
            // without-tf2.md`), so it is a warning about the install rather than about the map.
            // **A map naming a sheet that does not exist reaches it too** — `tow_dynamite` asks for
            // `detailsprites`, which is not in the game's content — and that is a fault in the map
            // rather than in the install, so the name is reported either way.
            assets.LogWarning(
                "{Message}",
                $"{objects.Count} detail props will not be drawn: " +
                $"{name} resolved to no texture");

            // **The MODELS survive a missing sprite sheet** (B363). They are drawn through the
            // studio path with their own materials and owe nothing to `detail/detailsprites`, so
            // dropping them here would lose granary's 324 grass models because a texture the
            // sprites need did not resolve.
            return (objects, [], null, models);
        }

        // **Valve's correction for a non-square sheet, `detailobjectsystem.cpp:1481`.** The engine
        // scales the dictionary's V coordinates by the material's aspect ratio when it is wider
        // than it is tall:
        //
        //   float flRatio = (float)( pMat->GetMappingWidth() ) / pMat->GetMappingHeight();
        //   if ( flRatio > 1.0 ) { ... m_TexUL.y *= flRatio; m_TexLR.y *= flRatio; ... }
        //
        // **Every sheet TF2 ships is 512x512, so this fires on none of them** — measured on the
        // default and on `_harvest`, `_granary`, `_trainyard`, `_2fort`, `_sawmill`, `_dustbowl`
        // and `_viaduct_event`. It is transcribed because the material is the MAP's choice: a
        // community map naming a 512x256 sheet would otherwise draw every sprite from the top half
        // of its own texture.
        //
        // **The MAPPING size, as the engine asks for it**, not the level decoded: the two ratios differ
        // once a dimension of the dropped level clamps at one texel (B390).
        sprites = DetailSprites.ScaleForSheet(sprites, (float)sheet.MappingWidth / sheet.MappingHeight);

        // ASKED FOR / HAVE / PRODUCED / MISSING, as every other stage of the load reports. What is
        // PRODUCED here is the input to a per-view build rather than geometry, so the count of
        // quads is reported per frame by the renderer instead.
        assets.LogInformation(
            "{Message}",
            $"ASKED FOR {objects.Count} detail props across {sprites.Count} sprite rectangles; " +
            $"HAVE the {name} sheet at {sheet.Width}x{sheet.Height}" +
            $"{(name == BspEntities.DefaultDetailSpriteMaterial ? " (the default; this map names none)" : " (the map's own)")}; " +
            $"PRODUCED nothing yet — the quads are built per view; " +
            $"MISSING nothing at load");

        return (objects, sprites, sheet, models);
    }


    /// <summary>Appends the whole-model override materials to the table, if the install has them.</summary>
    /// <param name="assets">Where resolution is reported.</param>
    /// <param name="table">The material table every face and every model already indexes into.</param>
    /// <param name="pak">The map's own pakfile, which is searched first.</param>
    /// <param name="archives">The game's archives.</param>
    /// <param name="maximumTextureSize">The upload limit, as for every other material.</param>
    /// <returns>The table index each path took, keyed by the name the scene asks with.</returns>
    /// <remarks>
    /// **Appended last, after the brushwork and after every model**, because the table's order is
    /// load-bearing for everything before it: a face indexes it and a model's batches index it. Two
    /// entries on the end change nothing already in it.
    ///
    /// **A `BspMaterial` is fabricated for each, and its reflectivity is not read from anywhere.**
    /// That field is the map's own radiosity input, taken from the BSP's texdata lump; an override
    /// bounces no light because it is never on a brush face. Zero is the honest value rather than a
    /// guess — see `docs/memory/sentinels-conflate-unknown-with-answer.md` for the case against
    /// inventing one.
    /// </remarks>
    /// <param name="textures">The load's shared texture files (finding 80).</param>
    /// <param name="items">An item's own forced materials, with their extension (B754).</param>
    private static Dictionary<string, int> LoadOverrideMaterials(
        ILogger assets,
        MaterialTable table,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        TextureFiles? textures,
        IReadOnlyCollection<string> items)
    {
        Dictionary<string, int> loaded = new(StringComparer.OrdinalIgnoreCase);
        List<string> paths = [.. OverrideMaterialPaths];

        foreach (string item in items)
        {
            paths.Add(item.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ? item[..^4] : item);
        }

        foreach (string path in paths)
        {
            // `report: false` because a machine without TF2 misses all of them, and one warning per
            // map load per material would bury the failures that matter.
            ResolvedMaterial material =
                Resolve(assets, path, pak, archives, maximumTextureSize, report: false, textures: textures);

            if (material.Texture is null)
            {
                continue;
            }

            loaded[path + ".vmt"] = table.Add(
                new BspMaterial(path, (0f, 0f, 0f), material.Texture.Value.Width,
                    material.Texture.Value.Height),
                material);
        }

        assets.LogInformation(
            "{Message}",
            $"{loaded.Count} of {paths.Count} whole-model override materials " +
            $"resolved{(loaded.Count == 0 ? string.Empty : $" at {string.Join(", ", loaded.Select(entry => $"{entry.Key}={entry.Value}"))}")}");

        return loaded;
    }

    /// <summary>Appends the studio render's wireframe material to the table (B788), or null when it does not load.</summary>
    /// <remarks>
    /// It resolves to the standard white: the <c>Wireframe</c> shader reads no <c>$basetexture</c> at all (its vars are all
    /// -1, <c>wireframe_dx9.cpp:32</c>), and this VMT names none either (B807 is a map's <c>Wireframe</c> VMT that does). **Not
    /// from the map's pakfile**: the studio render names it <c>//platform/materials/debug/debugmrmwireframe</c>, the
    /// <c>PLATFORM</c> search path, which a map's pakfile (mounted on <c>GAME</c>) is not on (B788 review 3, Fable; the string
    /// is the closed binary's, the search-path reading is the filesystem's convention, *interpolated*).
    /// </remarks>
    /// <remarks>
    /// <c>name</c> is <see cref="WireframeMaterialPath"/> or one of the engine's (B803). The engine's own are read from the archives too (B803): `engine.dll` names them bare, `debug/debugworldwireframe`, so a
    /// map's pakfile could in principle override one; no map is known to, and that case is *not handled* (interpolated
    /// harmless: every shipped copy is the platform's).
    /// </remarks>
    private static WireframeMaterial? LoadWireframeMaterial(
        ILogger assets, MaterialTable table, GameArchives archives, int maximumTextureSize, TextureFiles? textures,
        string name = WireframeMaterialPath)
    {
        PakFile pak = PakFile.Read(ReadOnlyMemory<byte>.Empty);
        ResolvedMaterial material =
            Resolve(assets, name, pak, archives, maximumTextureSize, report: false, model: true, textures: textures);
        string path = "materials/" + name + ".vmt";

        if (material.Texture is not { } texture || ReadGameFile(archives, path) is not { } vmt)
        {
            // A warning, one per material at load (B803 review 1): mat_wireframe then does nothing where it would bind this
            // one, and that reads as the switch being broken. Every install ships all five in `platform_misc`, and without an
            // install the built-in copies stand in (B833), so this is reached only when a material that was found does not resolve.
            assets.LogWarning(
                "{Message}", $"{name} did not load: mat_wireframe draws nothing in its place, and what it replaces keeps its own material");
            return null;
        }

        int index = table.Add(new BspMaterial(name, (0f, 0f, 0f), texture.Width, texture.Height), material);

        return new WireframeMaterial(index, VmtMaterial.Load(vmt, _ => null).IgnoresZ);
    }

    /// <summary>Entity models and the static props' models, in their own coordinates, keyed by path.</summary>
    /// <remarks>
    /// Model space: every one is posed by a matrix in the shader, a static prop included (B426, D198).
    /// Their materials continue the map's own table, so a model's material index indexes
    /// <see cref="Textures"/> exactly like a brush face's.
    /// </remarks>
    public IReadOnlyDictionary<string, PropModels.ModelFrames> EntityModels
    {
        get => _entityModels;
        private init => _entityModels = new ConcurrentDictionary<string, PropModels.ModelFrames>(value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Concurrent because the walk ahead's client (<see cref="CorpseBodies"/>) reads and loads models over these assets on its own thread while the
    /// window's frame does (D283 group D); its lookups read here unlocked.
    /// </summary>
    private readonly ConcurrentDictionary<string, PropModels.ModelFrames> _entityModels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Serialises <see cref="LoadModel"/>, whose reads append to one material table, and <see cref="ReleaseUploaded"/>, which releases it.</summary>
    private readonly System.Threading.Lock _lateGate = new();

    /// <summary>The demo's <c>DynamicModels</c> entries: what an entity names through the dynamic loader (finding 118).</summary>
    private HashSet<string> DynamicModelNames { get; init; } = [];

    /// <summary>The models bone-merged onto another entity, which load skinned.</summary>
    private HashSet<string> WornModelNames { get; init; } = [];

    /// <summary>Whether a model is one of the demo's <c>DynamicModels</c> entries, which the engine loads through its queue.</summary>
    /// <param name="path">The model path.</param>
    /// <returns>True for a dynamic model.</returns>
    public bool IsDynamic(string path) => DynamicModelNames.Contains(path);

    /// <summary>Whether a model is worn, and so loads with its bones (<see cref="LoadModel"/>'s <c>mustSkin</c>).</summary>
    /// <param name="path">The model path.</param>
    /// <returns>True for a worn model.</returns>
    public bool IsWorn(string path) => WornModelNames.Contains(path);

    /// <summary>The models the level load read, before any later load (<see cref="LoadModel"/>) joined them.</summary>
    private HashSet<string> LevelModelNames { get; init; } = [];

    /// <summary>Whether the level load read a model: resident for the level, as D287 holds its look-ahead's.</summary>
    /// <param name="path">The model path.</param>
    /// <returns>True for a model the level load read.</returns>
    public bool HeldFromLevelLoad(string path) => LevelModelNames.Contains(path);

    /// <summary>Reads one studio model into the level's table after the level loaded, or null when this load cannot.</summary>
    private Func<string, bool, PropModels.ModelFrames?>? LateModel { get; init; }

    /// <summary>The table every per-material list grows from, held for a late model's materials.</summary>
    private MaterialTable? Table { get; init; }

    /// <summary>The animated detail frames by file, which a late model's materials add to.</summary>
    private ConcurrentDictionary<string, IReadOnlyList<MapTexture>>? LiveAnimatedDetails { get; init; }

    private PropModels.ModelFrames? _lateError;
    private bool _triedLateError;

    /// <summary>
    /// Loads a studio model after the level loaded, appending its materials to the table, as the engine's
    /// <c>GetModelForName</c> does on a precache entry's first ask or a dynamic model's load (D283 group D, finding 118).
    /// </summary>
    /// <param name="path">The model path, as the demo names it.</param>
    /// <param name="mustSkin">Whether it is bone-merged onto a wearer, which keeps its bones (as at level load).</param>
    /// <returns>Its frames, already held or just read; <see cref="ErrorModel"/>'s when it would not read; null when
    /// neither is available or these assets were not made by <see cref="Load"/>.</returns>
    /// <remarks>
    /// The appended materials reach the device in the next model upload (<c>Device3D.UploadModels</c>, which uploads the
    /// table's tail first), and a prop drawing the model finds it through <see cref="Geometry"/>. After
    /// <see cref="ReleaseUploaded"/>, the released lists are extended with the new materials' images, and the tail upload
    /// releases them again once the device holds them (B407).
    ///
    /// The error model stands in at the load, as the engine's does: datacache.dll x64's studio header load
    /// (<c>0x18000b750</c>) sets the handle's error flag on a failed read and loads <c>models/error.mdl</c> in the same call.
    /// </remarks>
    public PropModels.ModelFrames? LoadModel(string path, bool mustSkin)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (_entityModels.TryGetValue(path, out PropModels.ModelFrames? held))
        {
            return held;
        }

        lock (_lateGate)
        {
            return LoadUnderGate(path, mustSkin);
        }
    }

    /// <summary>The late model read: the level's own table and readers, and nothing else of the level load.</summary>
    /// <remarks>
    /// **A static method, so its closure holds only these.** A lambda written inside <see cref="Load"/> shares that method's
    /// closure class with every other lambda there, the material resolve's <c>found</c> array included, so it kept every
    /// image the level load decoded reachable after the upload released it: about 1.6 GB of peak working set on f12 (B407).
    /// A late material decodes its own textures rather than through the level load's shared cache, which went with it.
    /// </remarks>
    private static Func<string, bool, PropModels.ModelFrames?> LateLoader(
        ILoggerFactory factory,
        ILogger assets,
        PakFile pak,
        GameArchives archives,
        MaterialTable table,
        int maximumTextureSize,
        ConcurrentDictionary<string, IReadOnlyList<MapTexture>> animatedDetails,
        bool hdr)
    {
        // Its own files for the one material: the map's HDR type is what they carry (B993).
        ResolvedMaterial? ResolveLate(string path) =>
            Resolve(
                assets, path, pak, archives, maximumTextureSize, report: false, animatedDetails, model: true, textures: new TextureFiles { Hdr = hdr });

        return (path, mustSkin) => PropModels.LoadFrames(
            factory.CreateLogger("props"), path, pak, archives, table, ResolveLate, mustSkin);
    }

    /// <summary><see cref="LoadModel"/>'s read, one thread at a time.</summary>
    private PropModels.ModelFrames? LoadUnderGate(string path, bool mustSkin)
    {
        // Another thread may have read it while this one waited.
        if (_entityModels.TryGetValue(path, out PropModels.ModelFrames? held))
        {
            return held;
        }

        if (LateModel is not { } load || Table is not { } table)
        {
            return null;
        }

        PropModels.ModelFrames? frames = load(path, mustSkin);

        // The same substitution as the level's own load: Valve's error model, read once (props.cpp:245).
        if (!PropModels.ModelFrames.Loaded(frames))
        {
            if (!_triedLateError)
            {
                _triedLateError = true;
                _lateError = StandIn(load(ErrorModel, false));
            }

            frames = _lateError;
        }

        if (frames is null)
        {
            return null;
        }

        _entityModels[path] = frames;

        if (Released)
        {
            // **Appended, not copied** (B933 round 8): copying all five whole on every late model was 2.8 GB of the
            // opening's allocation per 20 s over 1,390 models, and its collections paused the frame. A reader holds a view
            // of a fixed count, so the entries written past it never race it.
            Textures = Appended<MapTexture?>.Grow(ref _appendedTextures, Textures, table.Textures);
            BlendTextures = Appended<MapTexture?>.Grow(ref _appendedBlendTextures, BlendTextures, table.BlendTextures);
            Bumps = Appended<MapBump?>.Grow(ref _appendedBumps, Bumps, table.Bumps);
            Details = Appended<MapDetail?>.Grow(ref _appendedDetails, Details, table.Details);
            Cubemaps = Appended<MapCubemap?>.Grow(ref _appendedCubemaps, Cubemaps, table.Cubemaps);

            if (LiveAnimatedDetails is { } live && live.Keys.Any(key => !AnimatedDetails.ContainsKey(key)))
            {
                Dictionary<string, IReadOnlyList<MapTexture>> grown = new(AnimatedDetails, StringComparer.OrdinalIgnoreCase);

                foreach ((string key, IReadOnlyList<MapTexture> frames2) in live)
                {
                    grown.TryAdd(key, frames2);
                }

                AnimatedDetails = grown;
            }
        }

        return frames;
    }

    private Appended<MapTexture?>? _appendedTextures;

    private Appended<MapTexture?>? _appendedBlendTextures;

    private Appended<MapBump?>? _appendedBumps;

    private Appended<MapDetail?>? _appendedDetails;

    private Appended<MapCubemap?>? _appendedCubemaps;

    /// <summary>One model's triangles, or null for anything this load did not find.</summary>
    /// <param name="path">The model path, as the demo names it.</param>
    /// <returns>The frames, or null.</returns>
    /// <remarks>
    /// **The lookup lives with the dictionary it reads**, which is the whole of why it moved:
    /// <c>MainForm.ModelGeometry</c> knew that geometry is <see cref="EntityModels"/> keyed by path,
    /// and a second frontend would have had to know it too (D90).
    ///
    /// A miss answers null rather than throwing, and <see cref="EntityModelSet"/> remembers it
    /// rather than asking again every frame — the miss was already reported once, at load, where a
    /// missing asset is worth reading.
    /// </remarks>
    public PropModels.ModelFrames? Geometry(string path) =>
        EntityModels.TryGetValue(path, out PropModels.ModelFrames? frames) ? frames : null;

    /// <summary>Each material's VMT shader name, e.g. <c>LightmappedGeneric</c> or <c>Water</c>.</summary>
    /// <remarks>
    /// **Carried so "no base texture" can be read correctly** (B62). For most shaders a null texture
    /// is a failure and the engine's magenta chequer is the right answer; for <c>Water</c> it is not,
    /// because water declares none by design. Only the shader name distinguishes them.
    /// </remarks>
    public IReadOnlyList<string> Shaders { get; }

    /// <summary>One decoded texture per material, null where none was found.</summary>
    public IReadOnlyList<MapTexture?> Textures { get; private set; }

    /// <summary>The second layer of a blend material, null for the great majority that have none.</summary>
    /// <remarks>
    /// **This is where grass comes from.** A <c>WorldVertexTransition</c> material names two
    /// textures — on cp_process_final, <c>dirtground009</c> and <c>grass_07</c> — and a
    /// displacement's per-vertex alpha mixes them. Sampling only the first draws every outdoor
    /// surface as bare dirt, which is exactly how the map looked.
    /// </remarks>
    public IReadOnlyList<MapTexture?> BlendTextures { get; private set; }

    /// <summary>The detail pattern for each material, null for those without one.</summary>
    /// <remarks>
    /// **A detail texture is what stops a wall looking like a flat colour.** It is a small tiling
    /// pattern - concrete grain, brick speckle, noise - multiplied into the base texture at four
    /// times its frequency by default, and it is the difference between a surface and a swatch.
    /// </remarks>
    public IReadOnlyList<MapDetail?> Details { get; private set; }

    /// <summary>The bump map for each material, null for those without one.</summary>
    /// <remarks>
    /// **A bump map does not change a surface's colour, it changes which of its four lightmaps are
    /// read.** vrad stored light arriving from three directions; the normal map says which way each
    /// pixel of the surface faces, and the three are mixed accordingly. That is what makes a flat
    /// wall look like brick rather than like a photograph of one.
    /// </remarks>
    public IReadOnlyList<MapBump?> Bumps { get; private set; }

    /// <summary>Whether <see cref="ReleaseUploaded"/> has run — pixels are gone, and a re-upload reads the map again.</summary>
    public bool Released { get; private set; }

    /// <summary>Lets go of what the device now holds — texture pixels — keeping every other field (B407).</summary>
    /// <remarks>
    /// **1.3 GB of an f12 load was texture mips** until a load left them in their files (B968); a model loaded later holds its
    /// own still, which is what goes here. They were kept for a re-upload only a failed upload asks for. Everything else is still
    /// read — the world build asks whether a material is translucent — so only the images go. A caller that needs them again
    /// reads the map again, as the engine rebuilds a texture from its file. (The 416 MB of static props baked into world space
    /// that also went here no longer exists: static props are model draws, B426.)
    /// </remarks>
    public void ReleaseUploaded()
    {
        // With the late load's gate, which appends to the same lists.
        lock (_lateGate)
        {
            ReleaseUnderGate();
        }
    }

    /// <summary>Runs <paramref name="action"/> holding the late load's gate, so no late load appends to the lists meanwhile.</summary>
    /// <param name="action">What reads and releases the lists, as the tail upload does.</param>
    public void UnderLateGate(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_lateGate)
        {
            action();
        }
    }

    /// <summary>
    /// Puts every texture up again, each read from its file anew, and lets them go as before: what TF2's own re-download does to them
    /// when a setting of theirs changes (`materialsystem.dll` `0x1800192d0`, B1262).
    /// </summary>
    /// <param name="upload">Takes the lists to the device.</param>
    public void Reupload(Action upload)
    {
        ArgumentNullException.ThrowIfNull(upload);

        lock (_lateGate)
        {
            // Nothing let go yet, and the lists are still the table's own, which a late model grows.
            if (!Released)
            {
                upload();
                return;
            }

            EachImage(static image => image.TakenBack());

            try
            {
                upload();
            }
            finally
            {
                ReleaseUnderGate();
            }
        }
    }

    /// <summary><see cref="ReleaseUploaded"/>, under the late load's gate.</summary>
    private void ReleaseUnderGate()
    {
        // Materials that name one file go on sharing one image, by which the device shares the texture (`WorldRenderer.Sharing`).
        Dictionary<object, TextureImage> let = new(ReferenceEqualityComparer.Instance);

        EachImage(image =>
        {
            if (!let.TryGetValue(image.Levels, out TextureImage gone))
            {
                let[image.Levels] = gone = image.LetGo();
            }

            return gone;
        });

        // The table and the animated frames a later model appends to hold the same images (D283 group D); the device has
        // them too, and a later load uploads only a file not already in AnimatedDetails.
        Table?.ReleaseImages();

        if (LiveAnimatedDetails is { } live)
        {
            foreach (string key in live.Keys)
            {
                live[key] = [.. live[key].Select(static frame => frame with { Image = TextureImage.None })];
            }
        }

        Released = true;
    }

    /// <summary>
    /// Reads the images of the materials' lists from their files now and keeps them, where an upload reads each as the device takes it and lets it go
    /// (B968); the sky's, the particles', the sprites' and the compositors' stay in theirs. For the render tests, which give one level to many devices: each read all of them anew, one device at a time.
    /// </summary>
    internal void HoldImages()
    {
        lock (_lateGate)
        {
            // Materials that name one file hold one image, by which the device shares the texture (`WorldRenderer.Sharing`).
            Dictionary<object, TextureImage> read = new(ReferenceEqualityComparer.Instance);

            EachImage(image =>
            {
                if (read.TryGetValue(image.Levels, out TextureImage held))
                {
                    return held;
                }

                try
                {
                    return read[image.Levels] = image.Loaded();
                }
                catch (Exception failure) when (failure is IOException or InvalidDataException)
                {
                    // Left in its file, for the upload to answer as it does.
                    Core.Diagnostics.DecodeLog.Lost("assets", "a texture's file could not be read to be held", failure);
                    return image;
                }
            });
        }
    }

    /// <summary>Puts another image in the place of each the lists hold, under the late load's gate.</summary>
    private void EachImage(Func<TextureImage, TextureImage> of)
    {
        MapTexture? Bare(MapTexture? texture) =>
            texture is { } present ? present with { Image = of(present.Image) } : null;

        Textures = [.. Textures.Select(Bare)];
        BlendTextures = [.. BlendTextures.Select(Bare)];
        Bumps = [.. Bumps.Select(bump => bump is { } present ? present with { Texture = Bare(present.Texture)!.Value } : (MapBump?)null)];
        Details = [.. Details.Select(detail => detail is { } present ? present with { Texture = Bare(present.Texture)!.Value } : (MapDetail?)null)];

        // Uploaded in the same pass as the base textures (`UploadWorldTextures`), so the device holds them too (finding 80).
        AnimatedDetails = AnimatedDetails.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<MapTexture>)[.. pair.Value.Select(frame => Bare(frame)!.Value)],
            StringComparer.OrdinalIgnoreCase);
        Cubemaps = [.. Cubemaps.Select(cubemap => cubemap is { } present
            ? present with { Faces = [.. present.Faces.Select(face => Bare(face)!.Value)] }
            : (MapCubemap?)null)];
    }

    /// <summary>The baked reflection for each material, null for those without one.</summary>
    /// <remarks>
    /// **The map already decided which cubemap each surface reflects**, so this needs no
    /// nearest-by-position search. vbsp patched every reflecting brush face's material at compile
    /// time to name the exact cubemap it baked; this reads that name.
    ///
    /// Null covers three different situations that all draw the same: a material that reflects
    /// nothing, a material asking for the literal <c>env_cubemap</c> (which is
    /// <see cref="LocalReflections"/> instead, chosen per draw), and a cubemap that failed to
    /// decode. The first is much the commonest — on cp_process_final, 51 of 410.
    /// </remarks>
    public IReadOnlyList<MapCubemap?> Cubemaps { get; private set; }

    /// <summary>
    /// How each material shades the map's own cubemap, or is lit by its mask alone (<see cref="MapEnvmapShading.MaskAlone"/>); null for the rest.
    /// </summary>
    /// <remarks>
    /// **The model half of <c>$envmap</c>, and it is a different question from
    /// <see cref="Cubemaps"/> rather than a variant of it.** A brush face's cubemap was chosen by
    /// vbsp at compile time and baked into the material's name, so the name is the whole answer. A
    /// model's material still says the literal <c>env_cubemap</c>, which <c>VertexLitGeneric</c>
    /// keeps and resolves at runtime against whatever the engine has bound as local — so the
    /// material supplies only the shading, and the cube comes from <see cref="PlacedCubemaps"/> by
    /// where the model stands.
    /// </remarks>
    public IReadOnlyList<MapEnvmapShading?> LocalReflections { get; private init; } = [];

    /// <summary>Every cubemap the map baked, decoded, with where each one stands.</summary>
    /// <remarks>
    /// Empty when the map bakes none, when it packs none of the bakes, or when nothing could be
    /// decoded — all of which are legal and draw matte.
    /// </remarks>
    public IReadOnlyList<MapPlacedCubemap> PlacedCubemaps { get; private init; } = [];

    /// <summary>The map's detail props, for the per-view sprite build (B361).</summary>
    /// <remarks>
    /// **Held rather than turned into geometry, because their geometry depends on the eye.** A
    /// detail sprite's alpha comes from its distance to the view and two of the three orientations
    /// have their angles recomputed from it every frame, so there is nothing to bake — see
    /// <see cref="DetailSprites"/>. Empty for a map with no `dprp` lump, which is ordinary:
    /// `cp_badlands` has none.
    /// </remarks>
    public IReadOnlyList<BspDetailProp> DetailProps { get; private init; } = [];

    /// <summary>The sprite rectangles those props index.</summary>
    public IReadOnlyList<BspDetailSprite> DetailSpriteRectangles { get; private init; } = [];

    /// <summary>The sheet every detail sprite is drawn from, or null when it did not resolve.</summary>
    /// <remarks>
    /// **One material for all of them**, because the engine has exactly one:
    /// <c>#define DETAIL_SPRITE_MATERIAL "detail/detailsprites"</c>
    /// (<c>detailobjectsystem.cpp:44</c>). Null on a machine without TF2 installed, where nothing
    /// resolves; the sprites are then not drawn rather than drawn in the chequer, because a field
    /// of magenta quads is worse than bare ground.
    /// </remarks>
    public MapTexture? DetailSpriteSheet { get; private init; }

    /// <summary>Every particle system declared, by name, so a child can be resolved.</summary>
    /// <remarks>
    /// **A child is referred to BY NAME**, which is why the whole file is kept rather than the one
    /// system: `rockettrail` names `rockettrail_burst` and `rockettrail_fire`, and the reference
    /// could point outside this file entirely.
    /// </remarks>
    public IReadOnlyDictionary<string, ParticleSystem> ParticleSystemsByName
    { get; private init; } = new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every material those systems name, by its normalised path.</summary>
    /// <remarks>
    /// **One entry per MATERIAL rather than per system**, because that is what a draw call costs and
    /// what the sheet and the blend belong to. `smokelit` holds four sequences, each a different
    /// permutation of the same five 128×128 tiles, which is what stops every puff of one trail
    /// animating in lockstep — and 304 of TF2's 697 `SpriteCard` materials are additive, so the
    /// blend cannot be a constant either.
    /// </remarks>
    public IReadOnlyDictionary<string, ParticleMaterial> ParticleMaterials
    { get; private init; } = new Dictionary<string, ParticleMaterial>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// `decals/simpleshadow`'s base texture: the blob a render-to-texture shadow falls back to past its budget
    /// (<c>m_SimpleShadow</c>, `clientshadowmgr.cpp:1285`; B702, finding 107). Null without an install.
    /// </summary>
    public MapTexture? ShadowBlob { get; private init; }

    /// <summary>Each entity sprite's material, keyed by the path the demo names (B378).</summary>
    /// <remarks>
    /// **Keyed by the MODEL path rather than the material name, because that is the question the
    /// draw asks** (`docs/memory/key-a-lookup-on-the-question.md`). A sprite prop arrives holding
    /// `materials/Sprites/light_glow03.vmt` and the caller has nothing else to look it up by;
    /// storing it under `Sprites/light_glow03`, which is what the resolver wanted, would make every
    /// consumer repeat the same strip-and-trim and eventually one of them would get it wrong.
    ///
    /// **An <see cref="EngineSprite"/> around a `ParticleMaterial`**, because a sprite's texture and
    /// blend resolve exactly as a particle's do and draw through the same batch — but a sprite also has
    /// an orientation and an origin that a particle's material does not (B390). This held the particle
    /// material alone until then, so both keys were read by nothing.
    /// </remarks>
    public IReadOnlyDictionary<string, EngineSprite> SpriteMaterials
    { get; private init; } = new Dictionary<string, EngineSprite>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The local player's screen overlays by material name (<c>ScreenOverlay.All</c>); absent where none ships.</summary>
    public IReadOnlyDictionary<string, ScreenOverlayMaterial> ScreenOverlays
    { get; private init; } = new Dictionary<string, ScreenOverlayMaterial>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The materials the game's decals draw with, by name, at their index in the material table (B415).</summary>
    /// <remarks>
    /// **In the world's own table**, after everything else, because a decal draws in the world's overlay pass and binds
    /// its textures the way an overlay's do. Loaded with the map for the reason every model is: a material added
    /// during playback would grow the table and re-upload it mid-match.
    /// </remarks>
    public IReadOnlyDictionary<string, int> DecalMaterials
    { get; private init; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The map's detail model dictionary — one path per entry (B363).</summary>
    /// <remarks>
    /// **Read and discarded until 2026-09-06.** `BspDetailProps.Read` has always returned it as the
    /// first of three lists and this loader took `(_, sprites, objects)`, so a map's detail MODELS
    /// had nowhere to resolve their paths from. `cp_granary` names one — 324 instances of
    /// `models/props_foliage/grass_02_detailmodel.mdl`.
    ///
    /// **Empty is the common answer.** Most maps scatter only sprites, and a map with no `dprp`
    /// lump at all has neither.
    /// </remarks>
    public IReadOnlyList<string> DetailModelNames { get; private init; } = [];

    /// <summary>Valve's measurement grid, drawn under the category colours, or null.</summary>
    public MapTexture? DevGrid { get; private init; }

    /// <summary>Valve's luxel grid, drawn at lightmap coordinates for <c>mat_luxels</c>, or null.</summary>
    public MapTexture? LuxelGrid { get; private init; }

    /// <summary>What Valve draws in place of a model that will not load.</summary>
    /// <remarks>
    /// <c>game/server/props.cpp:245</c> — <c>SetModelName( AllocPooledString( "models/error.mdl" ) )</c>
    /// — and <c>detailobjectsystem.cpp:1603</c> loads the same for a detail prop. A solid mesh
    /// rather than a chequer, because a chequer needs a surface and a missing model has none.
    /// </remarks>
    public const string ErrorModel = "models/error.mdl";

    /// <summary>The error model as loaded, when it can stand in for a model that did not load, else null.</summary>
    /// <param name="errorModel">What loading <see cref="ErrorModel"/> returned.</param>
    /// <returns>It, judged by the same <see cref="PropModels.ModelFrames.Loaded"/> every other model is (B158).</returns>
    internal static PropModels.ModelFrames? StandIn(PropModels.ModelFrames? errorModel) =>
        PropModels.ModelFrames.Loaded(errorModel) ? errorModel : null;

    /// <summary>The specular highlight for each material, null for those without one.</summary>
    /// <remarks>
    /// **330 of cp_process's materials ask for this**, which made it the largest single unimplemented
    /// parameter for as long as it was one. A model without it reads as flat colour, because TF2's
    /// characters take most of their shape from a highlight that moves with the light rather than
    /// from their diffuse texture.
    /// </remarks>
    public IReadOnlyList<MapPhong?> Phong { get; private init; } = [];

    /// <summary>The authored lighting ramp for each material, null for a linear falloff.</summary>
    /// <remarks>
    /// **308 of cp_process's materials name one.** It is a one-dimensional texture indexed by the
    /// diffuse term, and it is much of why TF2 reads as illustrated rather than photographed — the
    /// artist draws the falloff instead of accepting Lambert's.
    /// </remarks>
    public IReadOnlyList<MapTexture?> LightWarps { get; private init; } = [];

    /// <summary>Each material's <c>$blendmodulatetexture</c>, null for those that name none.</summary>
    /// <remarks>
    /// Red and green shape the edge between a WorldVertexTransition's two base textures
    /// (<see cref="BlendModulation"/>): 87 shipped materials, every one a terrain blend.
    /// </remarks>
    public IReadOnlyList<MapTexture?> BlendModulations { get; private init; } = [];

    /// <summary>Each lightmapped material's <c>$bumpmap2</c>, null for those without one (<see cref="SecondBumpMaps"/>).</summary>
    public IReadOnlyList<MapTexture?> Bumps2 { get; private init; } = [];

    /// <summary>Which parts of each material light themselves, where a texture says so.</summary>
    /// <remarks>
    /// <c>$selfillummask</c>, null for every material that has none — which is nearly all of them,
    /// and for those the BASE MAP'S ALPHA decides it instead. That fallback is the important half:
    /// the engine writes the two as one expression,
    ///
    /// <code>
    /// vSelfIllumMask = lerp( baseColor.aaa, vSelfIllumMask, g_SelfIllumMaskControl );
    /// </code>
    ///
    /// (<c>vertexlit_and_unlit_generic_ps2x.fxc:442</c>), where the control is 1 exactly when a mask
    /// texture is bound. So this list does not add a feature so much as replace an input to one that
    /// already worked (B327).
    ///
    /// **53 of the 30,684 materials TF2 ships declare one**, every single one inside a
    /// <c>&gt;=DX90</c> block — so none of them was visible at all until those blocks were read
    /// (B326). The census tripwire is what surfaced it, in the same run.
    /// </remarks>
    public IReadOnlyList<MapTexture?> SelfIllumMasks { get; private init; } = [];

    /// <summary>The per-texel phong exponent map for each material, where it has one.</summary>
    /// <remarks>
    /// <c>$phongexponenttexture</c>, and it is three unrelated controls sharing one image (B334):
    /// RED is the exponent, scaled <c>1 + 149 × r</c>; GREEN says how much of the albedo tints the
    /// highlight; ALPHA masks the rim. Sampled on the BASE texture's coordinates
    /// (<c>skin_ps20b.fxc:253</c>), not a set of its own.
    ///
    /// **Null and white are the same picture but not the same fact.** With no exponent texture the
    /// engine binds <c>TEXTURE_WHITE</c> to that sampler (<c>skin_dx9_helper.cpp:560-567</c>), which
    /// is why a phong material stating no <c>$phongexponent</c> ends up at <c>1 + 149 × 1 = 150</c>
    /// rather than at the parameter's declared default of 5. Keeping null here rather than
    /// substituting a white texture leaves that substitution where it belongs — in the renderer,
    /// once, instead of in a texture upload per material.
    ///
    /// **1,862 of the 30,684 materials TF2 ships name one**, every one `VertexLitGeneric`, and they
    /// are overwhelmingly cosmetics, weapons and bots — which is to say, the things a demo draws on
    /// every player. Measured with <c>vmt-param $phongexponenttexture</c>.
    /// </remarks>
    public IReadOnlyList<MapTexture?> PhongExponentMaps { get; private init; } = [];

    /// <summary>Each material's declared numeric parameters, for its proxy chain (B340).</summary>
    /// <remarks>
    /// **A proxy's source is looked up on the MATERIAL, and this is what that lookup sees.**
    /// `CFunctionProxy::Init` calls `pMaterial->FindVar( name, … )`, which finds any parameter the
    /// material declares — not only the ones an earlier proxy in the same block wrote. Seeding a
    /// chain from proxy outputs alone drops every operation whose source is a declared constant,
    /// and `dec18_dumb_bell.vmt` has one: it multiplies `$saturatedTint` by `$tintMulti`, which is
    /// the constant `"10"`.
    ///
    /// Null for the great majority — a material running no proxy has nothing to look up.
    /// </remarks>
    public IReadOnlyList<IReadOnlyDictionary<string, (float Red, float Green, float Blue)>?>
        Variables { get; private init; } = [];

    /// <summary>Each material's base-texture animation frames, null where it has none (B341).</summary>
    /// <remarks>
    /// **The 152 materials that animate `$basetexture` are the ones a viewer can SEE moving**,
    /// because nothing gates them — unlike the 6,735 animating `$detail`, whose blend factor is
    /// `BurnLevel` and therefore zero unless somebody is on fire.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<MapTexture>?> AnimationFrames { get; private init; } = [];

    /// <summary>Which animated detail texture each material uses, by path (B342).</summary>
    public IReadOnlyList<string?> DetailAnimations { get; private init; } = [];

    /// <summary>Each <c>Water</c> material's parameters, null for every other material (B62).</summary>
    public IReadOnlyList<MapWater?> Waters { get; private init; } = [];

    /// <summary>Whether each material needs the frame-buffer copy whatever its cloak (<see cref="FrameBufferUse"/>, B711).</summary>
    public IReadOnlyList<bool> NeedsFrameBuffer { get; private init; } = [];

    /// <summary>The HDR type TF2 runs on this map — <c>HDR_TYPE_INTEGER</c> on an HDR map, else none (B62).</summary>
    public Content.Bsp.HdrType Hdr { get; private init; }

    /// <summary>Whether the engine blooms this map: <c>mat_hdr_level</c> 1 or more with HDR lighting, so also at LDR's level 1 (B537).</summary>
    public bool Bloom { get; private init; }

    /// <summary>The map's water volumes and per-leaf distances to them, for <see cref="VisibleFogVolume"/>.</summary>
    public BspWater Water { get; private init; } = new([], []);

    /// <summary>This map's <c>water_lod_control</c> distances, or null — <see cref="BspEntities.WaterLod"/>.</summary>
    public (float Start, float End)? WaterLod { get; private init; }

    /// <summary>The frames of every animated detail texture, keyed by path (B342).</summary>
    /// <remarks>
    /// **One entry per FILE, not per material**, which is the engine's own arrangement: TF2 loads
    /// `effects/tiledfire/fireLayeredSlowTiled512.vtf` once and points every material at the same
    /// `ITexture`. 6,735 shipped materials animate that one file, so a per-material table would
    /// decode 121 images thousands of times.
    /// </remarks>
    public IReadOnlyDictionary<string, IReadOnlyList<MapTexture>> AnimatedDetails
    {
        get;
        private set;
    } = new Dictionary<string, IReadOnlyList<MapTexture>>();

    /// <summary>The proxies each material runs, empty for the great majority that run none.</summary>
    /// <remarks>
    /// **Evaluated per BIND rather than per frame**, which is what the engine does:
    /// <c>IMaterialProxy</c> has <c>Init</c>, <c>OnBind</c> and <c>Release</c> and no tick at all.
    /// So a material drawn twice evaluates twice and one that is off screen evaluates never — the
    /// cost follows what is drawn rather than what the map contains.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<MaterialProxy>> Proxies { get; }

    /// <summary>The map's texture table, for reflectivity where a texture is missing.</summary>
    public IReadOnlyList<BspMaterial> Materials { get; }

    /// <summary>What this map asked for that is not implemented, and how many materials want it.</summary>
    /// <remarks>
    /// **Covers brushwork AND props**, which is the distinction B81 was: the census reported clean
    /// for months while never examining a prop material. Exposed so a test can assert the set rather
    /// than a person noticing a log line — the failure that cost B55 an hour and B83 four
    /// hypotheses was never missing information, it was information nothing acted on.
    /// </remarks>
    public IReadOnlyDictionary<string, int> UnimplementedParameters { get; private init; } =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Shaders this map names that this project does not reproduce.</summary>
    public IReadOnlyCollection<string> UnimplementedShaders { get; private init; } = [];

    /// <summary>How many of <see cref="Materials"/> came from the map's own brushwork.</summary>
    /// <remarks>Everything past this index is a prop or model material, appended after them.</remarks>
    public int BrushMaterialCount { get; private init; }

    /// <summary>Placements whose baked lighting existed and this project would not apply.</summary>
    /// <remarks>
    /// **Empty is the only acceptable state, and a test says so rather than a log.** A refusal means
    /// a map shipped baked lighting for a prop and this project declined it, so the prop draws with
    /// white vertex colours and is indistinguishable from one the compiler never lit.
    ///
    /// **On the result rather than in a static, and that was a real bug.** The first version was a
    /// static on <c>PropModels</c> written by every load. The full-suite run has these fixtures in
    /// parallel, so the value belonged to whichever map finished last and a test asserting on it
    /// was reading another test's map — passing alone and failing in the gate, which is the shape
    /// of every shared-mutable-state defect.
    /// </remarks>
    public IReadOnlyList<string> RefusedPropLighting { get; private init; } = [];

    /// <summary>Every face's baked lighting, packed into one image.</summary>
    public LightmapAtlas Lightmaps { get; }

    /// <summary>How many materials resolved to a texture.</summary>
    public int Resolved { get; }

    /// <summary>How many did not.</summary>
    public int Missing { get; }

    /// <summary>Loads a map's textures and lighting.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="archives">The game's archives.</param>
    /// <param name="entityModels">Model paths the demo uses, loaded with the map so the textures upload once.</param>
    /// <param name="wornModels">Of those, the ones bone-merged onto another entity, which must be skinned.</param>
    /// <param name="spriteMaterials">
    /// Every entity sprite's model path (B378) — a `.vmt` or a `.spr`, which is a MATERIAL rather
    /// than a model and so resolves by a different route from <paramref name="entityModels"/>.
    /// </param>
    /// <param name="maximumTextureSize">Largest texture edge to decode; zero for full size.</param>
    /// <param name="particleSystemsUsed">
    /// The particle systems whose MATERIALS to upload (B415): the demo's precached systems, as
    /// <c>LoadedMap.ParticleSystemsUsed</c> lists them (B905). Definitions for every system the manifest names are read
    /// regardless. Null means none.
    /// </param>
    /// <param name="brushModels">
    /// The map's own brush entities, keyed <c>*N</c>, already built from its models lump. Passed
    /// in rather than read here because they are cut from the same surface list the world is built
    /// from, and reading that list twice is the expensive half of loading a map.
    /// </param>
    /// <param name="loggers">Where loading reports what it could not use, or null for nowhere.</param>
    /// <param name="decalMaterials">The materials the game's decals draw with — a Subrect's atlas, not the Subrect (B415).</param>
    /// <param name="effectMaterials">Sprite materials the legacy impact effects draw with, loaded as particle materials.</param>
    /// <param name="shareTextures">Whether materials naming one texture file share its read and decode; false only for a test.</param>
    /// <param name="mapName">The level's name, the engine's <c>MapName()</c>, for its own particle manifest (B554); null reads none.</param>
    /// <param name="painted">The demo's war painted items' forced materials and composite textures (B754); null for none.</param>
    /// <param name="dynamicModels">The demo's <c>DynamicModels</c> entries (<see cref="IsDynamic"/>); null for none.</param>
    /// <returns>The assets.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidDataException">The map's lumps are malformed.</exception>
    public static MapAssets Load(
        ReadOnlyMemory<byte> map,
        GameArchives archives,
        int maximumTextureSize,
        IReadOnlyCollection<string>? entityModels = null,
        IReadOnlyCollection<string>? wornModels = null,

        // **Entity sprite materials, which no other list carries** (B378). A sprite's "model" is a
        // `.vmt` or a `.spr` and the model loader draws nothing from one, so `DemoModels.Sprites`
        // collects them separately and they are resolved as MATERIALS here — the same route a
        // particle's sheet takes, because a sprite is the same thing: one quad and a texture.
        IReadOnlyCollection<string>? spriteMaterials = null,

        // **The particle systems whose materials to upload, which is not all of them** (B415). The manifest's
        // 106 files declare 9,050 systems naming 910 distinct materials, and a `.vtf` decode plus a GPU upload
        // each is a load-time cost nothing here can afford — measured with `particles manifest`. The DEFINITIONS
        // are all read, so any effect can be resolved; only the ones the demo actually reaches get a texture.
        // Null means none.
        IReadOnlyCollection<string>? particleSystemsUsed = null,
        Func<LightmapAtlas, IReadOnlyDictionary<string, PropModels.ModelFrames>>? brushModels = null,
        ILoggerFactory? loggers = null,
        IReadOnlyCollection<string>? decalMaterials = null,
        IReadOnlyCollection<string>? effectMaterials = null,

        // **False only for the test that holds sharing to byte-identical** (finding 80): each material then reads and
        // decodes its own textures, as before.
        bool shareTextures = true,

        // **The level's name, the engine's `MapName()`**, for its own particle manifest (B554). Null reads none.
        string? mapName = null,

        // **What the demo's war painted items need** (B754, `WeaponModels.PaintedIn`): the materials an item is forced to,
        // and the textures its composites read. Named by the game's own schema and `proto_defs.vpd`, never by the demo, which
        // sends only an index — so a load still cannot be made to read a path a demo chose.
        (IReadOnlyCollection<string> Materials, IReadOnlyCollection<string> Textures)? painted = null,

        // **The demo's `DynamicModels` entries** (D283 group D): what an entity names through the engine's dynamic loader,
        // which `ModelLoader` queues rather than reads in the asking frame. Null for none.
        IReadOnlyCollection<string>? dynamicModels = null)
    {
        ArgumentNullException.ThrowIfNull(archives);

        using IDisposable folders = archives.HoldFolders();
        TextureFiles? textures = shareTextures
            ? new TextureFiles { Hdr = Content.Bsp.BspHdr.ForTf2(map.Span) != Content.Bsp.HdrType.None }
            : null;

        // **A factory rather than a logger, because this reaches into PropModels and EntityModels**
        // and both report under their own areas (D83). Optional with a null-object default: most
        // callers of this are tests that want the assets and not the commentary.
        ILoggerFactory factory = loggers ?? NullLoggerFactory.Instance;
        ILogger assets = factory.CreateLogger("assets");

        // **Packed here rather than at the constructor call, because the brush entities need it.**
        // A door's faces are lit by vrad exactly as the world's are (vrad.cpp:703) and their samples
        // sit in this same atlas, so the geometry cannot be built until the atlas exists — which is
        // why `brushModels` is a factory taking one rather than a finished dictionary (B131).
        LightmapAtlas lightmaps = PackLighting(assets, map);

        PakFile pak = PakFile.ReadFrom(map);
        List<BspMaterial> materials = [.. BspMaterials.Read(map)];

        // **One table rather than six parallel lists**, because they kept getting out of step. A
        // prop's materials continue this same table, and PropModels appended to three of the six —
        // so every model material lost its detail texture, bump map, cubemap and proxies, padded
        // afterwards with nulls. See MaterialTable.
        MaterialTable table = new();
        int resolved = 0;
        int missing = 0;

        IDisposable materialTiming = assets.Time("resolving materials");

        // What the map asked for that this project does not implement, accumulated across both
        // sources so a test can assert the whole picture rather than reading two log lines.
        Dictionary<string, int> census = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> shaderCensus = new(StringComparer.OrdinalIgnoreCase);

        // **Resolved in parallel, written by index.** Each material is an independent chain of
        // VMT, patch and VTF, and both content sources are read-only once opened: VpkArchive opens
        // a fresh stream per read and PakFile reads an in-memory buffer, so neither has shared
        // mutable state.
        //
        // Index-addressed rather than appended, because the material table's ORDER is load-bearing
        // - every face in the map indexes into it. Appending from several threads would shuffle it
        // and repaint the map with the wrong textures, differently on each run.
        ResolvedMaterial[] found = new ResolvedMaterial[materials.Count];

        // **One table of animated detail frames for the whole map** (B342), shared by every
        // material that animates the same file. 6,735 shipped materials animate ONE 121-frame
        // texture; per material that is thousands of decodes of the same bytes, and the engine
        // does it once.
        ConcurrentDictionary<string, IReadOnlyList<MapTexture>> animatedDetails =
            new(StringComparer.OrdinalIgnoreCase);

        Parallel.For(0, materials.Count, index =>
            found[index] = Resolve(
                assets, materials[index].Name, pak, archives, maximumTextureSize,
                report: true, animatedDetails, textures: textures));

        for (int index = 0; index < found.Length; index++)
        {
            ResolvedMaterial material = found[index];

            table.Add(materials[index], material);

            if (material.Texture is not { IsErrorTexture: false })
            {
                missing++;
            }
            else
            {
                resolved++;
            }
        }

        // **What the map asked for that this renderer does not do.** Logged unconditionally,
        // because the alternative was measured: every material on cp_process resolved, so the log
        // stayed silent while every control point drew as a black disc, and the one gap that
        // mattered - $envmap on 43 of 189 materials, B55 - took an hour of throwaway probes.
        //
        // A report built only from failures reads clean while every instance quietly falls back.
        // **And the SHADERS, which the census never counted.** A material's shader decides what its
        // parameters mean, so a shader this project does not reproduce is a bigger gap than any
        // single parameter — and it hides better, because it need not declare anything unfamiliar.
        // Modulate is the case that proved it: it multiplies the framebuffer purely by being
        // Modulate, passed the parameter census in silence, and drew every capture point as a dark
        // slab until someone stood in front of one.
        //
        // Both halves are reported per SOURCE — brushwork, then props and models — because they are
        // drawn by different paths and a combined number would hide which of them is missing what.
        void ReportCensus(string source, IReadOnlyCollection<ResolvedMaterial> resolved)
        {
            IReadOnlyList<(string Parameter, int Materials)> parameters = MaterialCensus.Unimplemented(
                resolved.Select(material => material.Declared ?? []));

            // **Kept, not just printed.** The census answered this question correctly for months
            // and the answer only ever reached a log, so B55 spent an hour rediscovering it and
            // B83 four hypotheses. A number a test can assert is a different thing from a number
            // someone might read.
            foreach ((string parameter, int count) in parameters)
            {
                census[parameter] = census.GetValueOrDefault(parameter) + count;
            }

            foreach (string shader in MaterialCensus
                .UnimplementedShaders(resolved.Select(material => material.Shader))
                .Select(entry => entry.Shader))
            {
                shaderCensus.Add(shader);
            }

            assets.LogInformation(
                "{Message}",
                parameters.Count == 0
                    ? $"every parameter the {source} materials declare is implemented"
                    : $"{parameters.Count} unimplemented parameters across {resolved.Count} " +
                        $"{source} materials: " +
                        string.Join(", ", parameters.Select(entry => $"{entry.Parameter} x{entry.Materials}")));

            IReadOnlyList<(string Shader, int Materials)> shaders = MaterialCensus.UnimplementedShaders(
                resolved.Select(material => material.Shader));

            assets.LogInformation(
                "{Message}",
                shaders.Count == 0
                    ? $"every shader the {source} materials name is implemented"
                    : $"{shaders.Count} unimplemented shaders across {resolved.Count} " +
                        $"{source} materials: " +
                        string.Join(", ", shaders.Select(entry => $"{entry.Shader} x{entry.Materials}")));
        }
        ReportCensus("brushwork", found);

        // **Each water's `$bottommaterial`, loaded by name as the material system does** (B62): engine.dll
        // 0x1800dffd0 finds it with `FindMaterial` whether or not any face wears it, and from inside the volume it is
        // the material the view decides with and the fog comes from. Appended after the brushwork, so no face's
        // index moves.
        HashSet<string> named = new(materials.Select(material => material.Name.Replace('\\', '/')), StringComparer.OrdinalIgnoreCase);

        foreach (string bottom in found
                     .Select(material => material.Water?.BottomMaterial)
                     .OfType<string>()
                     .Select(name => (name.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name).Replace('\\', '/'))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .ToList())
        {
            if (named.Add(bottom))
            {
                table.Add(
                    new BspMaterial(bottom, (1f, 1f, 1f), 0, 0),
                    Resolve(assets, bottom, pak, archives, maximumTextureSize, report: true, animatedDetails, textures: textures));
            }
        }

        // **Props after the brushwork, deliberately.** They extend the same material table, so
        // every index the BSP already handed out keeps its meaning and the new ones continue from
        // the end. Inserting them first would renumber every face in the map.
        int brushMaterials = materials.Count;

        materialTiming.Dispose();

        // **Every material a prop or a model resolves, gathered for the census.** The census above
        // covers the BRUSHWORK only, because props register their materials afterwards through
        // their own path — and the two shaders that cost this project a session and a half,
        // Modulate and UnLitTwoTexture, are prop materials on cappoint_hologram.mdl. The report
        // therefore read clean while a capture point drew as a dark slab, which is the one failure
        // a census exists to prevent (B81).
        //
        // Collected in the closure rather than by threading a list through five signatures: the
        // resolver already returns the shader and the declared keys, and this is the one place both
        // prop paths pass through.
        List<ResolvedMaterial> propMaterials = [];

        ResolvedMaterial? ResolveProp(string path)
        {
            ResolvedMaterial? resolved = Resolve(
                assets, path, pak, archives, maximumTextureSize, report: false, animatedDetails, model: true, textures: textures);

            if (resolved is { } material)
            {
                propMaterials.Add(material);
            }

            return resolved;
        }

        IDisposable propTiming = assets.Time("loading props");

        // **Carried on the result rather than in a static**, which is the second time that
        // distinction has bitten in this file. A static written by every map load is meaningless
        // the moment two loads overlap: the full suite runs these fixtures in parallel and the
        // value belonged to whichever load finished last, so a test asserting on it was reading
        // another test's map. Found by the gate rather than by any individual run, which is what a
        // full-suite run is for.
        List<string> refusedLighting = [];

        // **The logger, which this call omitted from the day it was written (B229).** It was the
        // only caller of an `ILogger? props = null` overload, so the entire static-prop path — four
        // categories of finding, every refused lighting file by name, and the two warnings that
        // name a model whose mesh cannot resolve a material — went to a `NullLogger`. The same
        // area is handed to `LoadFrames` twenty lines below for entity models, which is why the
        // viewer log looked populated while the half being investigated was silent.
        Dictionary<int, PlacedProp> placedProps = [];
        List<Core.Scene.SceneProp> staticModels = [];
        Dictionary<int, float[]> staticColours = [];
        Dictionary<string, PropModels.ModelFrames> staticFrames = new(StringComparer.OrdinalIgnoreCase);

        PropModels.Load(
            factory.CreateLogger("props"),
            map,
            pak,
            archives,
            table,
            ResolveProp,
            refusedLighting,
            placedProps,
            staticModels,
            staticColours,
            staticFrames);

        // **Read once and shared, because two consumers ask the same lump different questions.**
        // The 2D sky wants `worldspawn`'s `skyname` and the grass wants its `detailmaterial`;
        // parsing the lump twice would let one of them be given a different map's answer after a
        // future edit, which is the shape B196 has already cost once.
        IReadOnlyList<BspEntity> entities = BspEntities.ReadFrom(map);

        (IReadOnlyList<BspDetailProp> detailProps, IReadOnlyList<BspDetailSprite> detailRectangles,
            MapTexture? detailSheet, IReadOnlyList<string> detailModelNames) =
            LoadDetailSprites(assets, map, entities, pak, archives, maximumTextureSize, textures);

        propTiming.Dispose();

        // **The particle systems, read once with everything else** (B373). `rockettrail.pcf` alone is 118 KB of
        // definitions and reading it when the first rocket spawns would hitch mid-match, which is
        // the cost the up-front pass exists to avoid (D86).
        //
        // **A missing install or a missing file costs the effects and nothing else** — this is every
        // CI run, where there is no TF2 to read, and a rocket must still draw its model.
        (IReadOnlyDictionary<string, ParticleSystem> particleSystems,
         IReadOnlyDictionary<string, ParticleMaterial> particleMaterials) =
            LoadParticles(assets, pak, archives, maximumTextureSize, particleSystemsUsed ?? [], textures, mapName);

        IReadOnlyDictionary<string, EngineSprite> sprites =
            LoadSpriteMaterials(assets, spriteMaterials ?? [], pak, archives, maximumTextureSize, textures);

        // **The legacy impact effects' materials join the particle materials** (B415): flecks, dust and sparks are
        // sprite quads drawn through the same batches, and a material there is looked up by the same name.
        Dictionary<string, ParticleMaterial> allParticleMaterials = new(particleMaterials, StringComparer.OrdinalIgnoreCase);

        foreach (string name in effectMaterials ?? [])
        {
            if (!allParticleMaterials.ContainsKey(name))
            {
                allParticleMaterials[name] = ParticleMaterialOf(assets, name, pak, archives, maximumTextureSize, textures);
            }
        }

        // The decal materials continue the same table; a name that resolves to no texture is left out and draws nothing.
        Dictionary<string, int> decals = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in decalMaterials ?? [])
        {
            if (!decals.ContainsKey(name) && ResolveProp(name) is { Texture: not null } decal)
            {
                decals[name] = table.Count;
                table.Add(new BspMaterial(name, (1f, 1f, 1f), 0, 0), decal);
            }
        }

        assets.LogInformation(
            "{Message}",
            $"decal materials: {decalMaterials?.Count ?? 0} asked for, {decals.Count} resolved");

        // **Entity models are loaded here, with the map's own props, and that is the point.**
        // Their materials go into the same table, so the textures upload once with everything in
        // them. Loading a model during playback instead would mean growing the texture array
        // mid-match and re-uploading it, which is a hitch exactly where the viewer is trying to
        // look smooth.
        //
        // Every model the demo uses is already known: the demo is pre-read before anything is
        // drawn, which is the same trade this project makes everywhere - know it all up front,
        // and playback costs nothing. TF2 launches a listen server to play a demo, so the budget
        // here is generous.
        Dictionary<string, PropModels.ModelFrames> models = new(StringComparer.OrdinalIgnoreCase);

        // **The map's own brush entities, which have no file to load.** A door is `*12`, a run of
        // faces in this same BSP, so its geometry is built from the map rather than resolved
        // through the archives — but once built it is a model like any other, and joins the table
        // the entity path already looks in. That is the whole of the wiring: no second lookup, no
        // second draw path.
        //
        // Added before the studio loop rather than after, so a demo that somehow names `*12` as a
        // model path cannot have a failed file load overwrite real geometry with an empty entry.
        if (brushModels?.Invoke(lightmaps) is { Count: > 0 } brushes)
        {
            foreach ((string name, PropModels.ModelFrames geometry) in brushes)
            {
                models[name] = PropModels.WearsAWatchersMaterial(geometry.Geometry[0].Select(static corner => corner.MaterialIndex), table)
                    ? geometry with { AsksTheWatcher = true }
                    : geometry;
            }

            assets.LogInformation(
                "{Message}",
                $"{brushes.Count} brush entities built from the map's models lump");
        }

        // **The map's own detail MODELS are loaded with the demo's** (B363). `MapAssets.Geometry` is
        // a LOOKUP in this dictionary rather than an on-demand loader, so a model nothing else asked
        // for is not merely slow to appear — it never appears at all, and the renderer says only
        // *"was posed before its geometry was uploaded"*. They belong here for the same reason the
        // brush entities above do: they are the MAP's models, and the engine reads them at level
        // load in `UnserializeModelDict`.
        //
        // **Deduplicated against the demo's list**, because granary names one its static props also
        // use, and loading it twice would read the file twice for one entry.
        IReadOnlyCollection<string>? toLoad = entityModels;

        if (detailModelNames.Count > 0)
        {
            HashSet<string> combined = new(entityModels ?? [], StringComparer.OrdinalIgnoreCase);

            foreach (string name in detailModelNames)
            {
                combined.Add(name);
            }

            toLoad = combined;
        }

        if (toLoad is { Count: > 0 })
        {
            using IDisposable modelTiming = assets.Time("loading entity models");

            int loaded = 0;

            // **Loaded lazily, and only if something is actually missing.** A map where every model
            // resolves should not pay for reading one it will never draw, and an install that lacks
            // error.mdl should not have that reported until the moment it would have mattered.
            PropModels.ModelFrames? error = null;
            bool triedError = false;

            // **A batch's files are read ahead on every core, then its models are made one at a time** (B968): nine tenths of
            // this loop was waiting on the disk, and the table's order is the order the models are made in. A batch, so the
            // raw files held at once are a few dozen models' and not all of them.
            ConcurrentDictionary<string, byte[]?> ahead = new(StringComparer.OrdinalIgnoreCase);
            ConcurrentDictionary<string, bool> resolvedAhead = new(StringComparer.OrdinalIgnoreCase);

            foreach (string[] batch in toLoad.Chunk(ModelsReadAhead))
            {
                if (textures is not null)
                {
                    Parallel.ForEach(batch, path => ReadModelAhead(
                        path, pak, archives, maximumTextureSize, animatedDetails, textures, ahead, resolvedAhead));
                }

                foreach (string path in batch)
                {
                    LoadEntityModel(path);
                }

                ahead.Clear();
            }

            void LoadEntityModel(string path)
            {
                PropModels.ModelFrames? frames = PropModels.LoadFrames(
                    factory.CreateLogger("props"),
                    path,
                    pak,
                    archives,
                    table,
                    ResolveProp,

                    // **Worn models are skinned regardless of how cheap they are.** A bone-merged
                    // item has no transform of its own; it is placed entirely by its wearer's
                    // skeleton, so baking away its bones leaves nothing to hang it from.
                    mustSkin: wornModels?.Contains(path) == true,
                    ahead);

                // **A meshless model that loaded is kept, drawing nothing** (B158): the substitution below is for a
                // model that could not be read, and a rig with no meshes was read fine.
                if (PropModels.ModelFrames.Loaded(frames))
                {
                    models[path] = frames;
                    loaded++;
                    return;
                }

                // **Valve substitutes a model rather than drawing nothing, and so does this now.**
                // `game/server/props.cpp:245` does `SetModelName( AllocPooledString(
                // "models/error.mdl" ) )` when a prop's model is missing, and
                // `detailobjectsystem.cpp:1603` loads the same. The asymmetry against a missing
                // MATERIAL is deliberate on Valve's part: an unresolved material has a surface to
                // put a chequer on, and a model that failed to load has no surface at all, so the
                // only way to report it is to put something there.
                //
                // Drawing nothing is the failure mode this project already has a memory about — a
                // hole reads as art direction and nobody investigates it, while something wrong and
                // loud gets reported. Until now the count was logged and the screen said nothing.
                if (!triedError)
                {
                    triedError = true;

                    error = StandIn(PropModels.LoadFrames(
                        factory.CreateLogger("props"),
                        ErrorModel, pak, archives, table, ResolveProp, mustSkin: false));

                    if (error is null)
                    {
                        assets.LogWarning(
                            "{Message}",
                            $"{ErrorModel} did not load either, so a missing model draws nothing");
                    }
                }

                if (error is { } stand)
                {
                    models[path] = stand;

                    assets.LogWarning(
                        "{Model} did not load; drawing Valve's error model in its place", path);
                }
            }

            // Four categories again. "N of M loaded" answers HAVE and nothing else — it does not
            // name which of the M are missing, and an entity model that fails to load is a player
            // or a weapon that simply is not drawn, which looks like the demo not containing one.
            assets.LogInformation(
                "{Message}",
                $"ASKED FOR {toLoad.Count} entity models " +
                $"({detailModelNames.Count} of them the map's own detail models); HAVE {loaded}; " +
                $"MISSING {toLoad.Count - loaded}");

            foreach (string absent in toLoad.Where(path => !models.ContainsKey(path)))
            {
                assets.LogInformation("entity model not loaded: {Model}", absent);
            }
        }

        // **The static props' own models, read once by the prop loader** (B426). The engine loads them at
        // level load from the lump's model dictionary whatever the demo precaches, and the model draw finds
        // geometry only here — a static prop whose model the demo never named drew nothing without this.
        foreach ((string path, PropModels.ModelFrames frames) in staticFrames)
        {
            models.TryAdd(path, frames);
        }

        // **The two whole-model overrides, appended after everything that indexes the table** — a
        // corpse's gold and ice, which no map and no model names, so nothing above would ever pull
        // them in (B325).
        Dictionary<string, int> overrides =
            LoadOverrideMaterials(assets, table, pak, archives, maximumTextureSize, textures, painted?.Materials ?? []);

        // The engine's debug wireframe materials (B803), then the studio render's (B788), each loaded at its init whatever is
        // drawn. The studio render's stays last in the table, which `OcclusionQueriesRenderTests` relies on.
        Dictionary<string, WireframeMaterial> engineWireframes = new(StringComparer.OrdinalIgnoreCase);

        foreach (string name in (string[])[WorldWireframePath, WorldWireframeZBufferPath, DisplacementWireframePath, DecalWireframePath])
        {
            if (LoadWireframeMaterial(assets, table, archives, maximumTextureSize, textures, name) is { } loaded)
            {
                engineWireframes[name] = loaded;
            }
        }

        WireframeMaterial? wireframe = LoadWireframeMaterial(assets, table, archives, maximumTextureSize, textures);

        // **And now the props and models, which the census could not see (B81).** Reported
        // separately from the brushwork rather than merged into it: the two are drawn by different
        // paths and a gap in one says nothing about the other, so a combined number would hide
        // which half is missing what.
        ReportCensus("prop and model", propMaterials);

        // **Five padding loops used to stand here and they were the bug.** Each filled a list with
        // nulls up to the texture count, because prop materials were appended to three lists and
        // not the rest — so the padding was not padding, it was every model material's detail,
        // bump, cubemap and proxies being thrown away and replaced with nothing. The comments even
        // said so: "prop materials are appended after the brushwork, so their detail slots have to
        // be too".
        //
        // MaterialTable.Add appends all seven at once, so there is nothing left to pad and no way
        // for a caller to create the gap again.

        // **One inventory line covering all four questions**, because the individual counts below
        // each answer a different one and none of them says whether the whole stage worked. The
        // shape is deliberate and standing: ASKED FOR / HAVE / PRODUCED / MISSING. A log reporting
        // only what failed reads clean while every material quietly falls back to its base texture,
        // which is how 42 of 189 materials declaring an unimplemented $envmap went unnoticed for an
        // hour (B55), and how four refused prop lighting files hid inside an ordinary total (B83).
        int textured = table.Textures.Count(texture => texture is { IsErrorTexture: false });

        // **Counted apart, so the MISSING figure means "broken"** (B62). A `Water` material has no
        // base texture and never should; folding it into the missing count makes a healthy map read
        // as a faulty one, and leaves the count disagreeing with the named list below it — which is
        // an instrument contradicting itself, the fault this same line was just fixed for.
        int water = 0;

        for (int index = 0; index < table.Count; index++)
        {
            if (table.Textures[index] is null &&
                table.Shaders[index].Equals("Water", StringComparison.OrdinalIgnoreCase))
            {
                water++;
            }
        }

        string byDesign = water switch
        {
            0 => string.Empty,
            1 => ", and 1 Water material that declares none by design",
            _ => $", and {water} Water materials that declare none by design",
        };

        assets.LogInformation(
            "{Message}",
            $"ASKED FOR {table.Count} materials ({brushMaterials} the map's own, " +
            $"{table.Count - brushMaterials} from props); " +
            $"HAVE {textured} with a base texture; " +
            $"PRODUCED {table.Details.Count(detail => detail is not null)} with a detail texture, " +
            $"{table.Bumps.Count(bump => bump is not null)} with a bump map; " +
            $"MISSING {table.Count - textured - water} with no base texture resolved" + byDesign);

        // **NAMES the ones that failed, because the count alone cost an hour.** The inventory above
        // said "MISSING 1" and the renderer said "1 will draw as the missing-material chequer at
        // 377"; between them they gave a number, an index and no way to reach the material — so the
        // only route to it was to guess from a warning that had stopped being printed. A count says
        // a thing is wrong and a name says what to open.
        //
        // Unbounded on purpose: a map with forty broken materials wants forty lines, and capping a
        // diagnostic by a report count is the rule this project already keeps.
        if (table.Count != textured)
        {
            for (int index = 0; index < table.Count; index++)
            {
                // **`Water` is exempt, because it declares no `$basetexture` by design** (B62).
                // Reporting it as missing is the same false claim the chequer made, one layer up:
                // an inventory that names a healthy material as broken teaches a reader to
                // disbelieve the line.
                if (table.Textures[index] is not { IsErrorTexture: false } &&
                    !table.Shaders[index].Equals("Water", StringComparison.OrdinalIgnoreCase))
                {
                    assets.LogWarning(
                        "{Message}",
                        $"material {index} '{table.Materials[index].Name}' resolved no base " +
                        "texture, so it will draw as the missing-material chequer");
                }
            }
        }

        // **Measured rather than assumed.** A detail chain that loads nothing still draws a
        // perfectly reasonable map, so the count is the only thing that says it is working.
        assets.LogInformation(
            "{Count} materials carry a detail texture",
            table.Details.Count(detail => detail is not null));

        // **Measured, not assumed.** A bump chain that resolves nothing still draws a perfectly
        // reasonable map, because every bumped face already has a correct flat lightmap.
        assets.LogInformation(
            "{Message}",
            $"{table.Bumps.Count(bump => bump is not null)} materials carry a bump map, " +
            $"{table.Bumps.Count(bump => bump is { IsSelfShadowing: true })} of them self-shadowing");

        // **Measured, not assumed**, for the same reason as the detail and bump lines above: a
        // cubemap chain that resolves nothing still draws a perfectly reasonable map, just a matte
        // one — which is the state this has been in since the project started (B55).
        assets.LogInformation(
            "{Count} materials carry a baked cubemap",
            table.Cubemaps.Count(cubemap => cubemap is not null));

        // **The model half, reported separately because it fails separately.** A material asking for
        // the literal `env_cubemap` has no cubemap of its own and takes one of the map's placements
        // by where it stands, so it is absent from the count above however well it is working. The
        // line above read 123 on cp_badlands while every reflective PROP on the map — the capture
        // points included — silently reflected nothing, and no number said so.
        assets.LogInformation(
            "{Message}",
            $"{table.LocalReflections.Count(shading => shading is { MaskAlone: false })} materials reflect the " +
            "map's own cubemap, chosen per draw by position");

        // **Measured for the same reason, and this is the number that says the entity path works.**
        // Model materials used to arrive with none, because they were appended to three lists and
        // padded into the rest.
        assets.LogInformation(
            "{Count} materials run a proxy",
            table.Proxies.Count(list => list.Count > 0));

        // **The exponent map, reported for the reason the cubemap line above was split in two**
        // (B334). 1,862 of the 30,684 materials TF2 ships name one and NONE of them is on
        // cp_process_final — they are cosmetics, weapons and bots, which enter this table through
        // the PROP path when a demo loads them. So a map-level test can only ever see zero, and the
        // number that says whether the feature does anything is this one, on a real demo.
        //
        // Both halves are printed because they fail separately: a material can claim to take its
        // exponent from a map that failed to load, and the two counts diverging is exactly that.
        assets.LogInformation(
            "{Message}",
            $"{table.PhongExponentMaps.Count(map => map is not null)} materials carry a phong " +
            $"exponent map, {table.Phong.Count(phong => phong is { ExponentFromMap: true })} of " +
            "them taking the exponent from it");

        // **Both halves, because they fail separately** (B341): a material can run the proxy on a
        // texture with one frame — 292 shipped ones do, the proxy written once for a whole family —
        // and that is a legitimate no-op rather than a fault. A count of materials with frames but
        // no proxy, or the reverse, is what a broken resolve looks like.
        // Stryker disable all : the Linq mutators rewrite these counts into a call whose result no
        // longer converts (CS1503), and Safe Mode then drops every mutation in this method — B410.
        assets.LogInformation(
            "{Message}",
            $"{table.AnimationFrames.Count(frames => frames is not null)} materials animate their " +
            $"base texture, {table.AnimationFrames.Sum(frames => frames?.Count ?? 0)} frames in all");

        // Stryker restore all

        // **Materials against FILES, because the gap between them is the whole design** (B342).
        // Thousands of materials sharing one 121-frame texture is the case a per-material table
        // would decode thousands of times, and these two numbers are what say the sharing works.
        // Stryker disable all : same as above — a mutated Linq call's result no longer converts
        // (CS1503), which puts the whole method into Safe Mode — B410.
        assets.LogInformation(
            "{Message}",
            $"{table.DetailAnimations.Count(path => path is not null)} materials animate a detail " +
            $"texture, across {animatedDetails.Count} files and " +
            $"{animatedDetails.Values.Sum(frames => frames.Count)} frames");

        // Stryker restore all

        // The HDR type the engine runs this map under (B62), which the water and the sky branch on.
        Content.Bsp.HdrType hdr = Content.Bsp.BspHdr.ForTf2(map.Span);
        string skyName = BspEntities.SkyName(entities);
        MapTexture?[] skyFaces = LoadSky(assets, archives, pak, maximumTextureSize, skyName, hdr);

        // One that is not to be had is followed by `sky_urb01`, as `R_LoadSkys` does (B1066).
        if (skyFaces.Length == 0 && skyName != BspEntities.DefaultSkyName)
        {
            skyFaces = LoadSky(assets, archives, pak, maximumTextureSize, BspEntities.DefaultSkyName, hdr);
        }

        return new MapAssets(
            table.Textures,
            table.BlendTextures,
            table.Details,
            table.Bumps,
            table.Cubemaps,
            table.Proxies,
            table.Materials,
            table.Shaders,
            lightmaps,
            resolved,
            missing)
        {
            OverrideMaterials = overrides,
            Wireframe = wireframe,
            EngineWireframes = engineWireframes,
            CompositorTextures = LoadCompositorTextures(assets, archives, pak, maximumTextureSize, painted?.Textures ?? []),
            DetailProps = detailProps,
            DetailSpriteRectangles = detailRectangles,
            DetailSpriteSheet = detailSheet,
            ParticleSystemsByName = particleSystems,
            ParticleMaterials = allParticleMaterials,
            ShadowBlob = Resolve(assets, ShadowBlobMaterial, pak, archives, maximumTextureSize).Texture,
            SpriteMaterials = sprites,
            ScreenOverlays = LoadScreenOverlays(
                assets, pak, archives, maximumTextureSize, table.Waters.Select(water => water?.UnderwaterOverlay).OfType<string>()),
            DecalMaterials = decals,
            DetailModelNames = detailModelNames,
            EntityModels = models,

            // **A model asked for after the level loaded reads through the level's own table and readers** (D283 group
            // D): the engine's `GetModelForName` runs whenever a precache slot or a dynamic model first needs one.
            LateModel = LateLoader(
                factory, assets, pak, archives, table, maximumTextureSize, animatedDetails, hdr != Content.Bsp.HdrType.None),
            Table = table,
            LiveAnimatedDetails = animatedDetails,
            DynamicModelNames = new HashSet<string>(dynamicModels ?? [], StringComparer.OrdinalIgnoreCase),
            WornModelNames = new HashSet<string>(wornModels ?? [], StringComparer.OrdinalIgnoreCase),
            LevelModelNames = new HashSet<string>(models.Keys, StringComparer.OrdinalIgnoreCase),
            UnimplementedParameters = census,
            UnimplementedShaders = shaderCensus,
            BrushMaterialCount = brushMaterials,
            RefusedPropLighting = refusedLighting,
            PlacedProps = placedProps,
            StaticModels = staticModels,
            StaticModelColours = staticColours,
            LocalReflections = table.LocalReflections,
            PlacedCubemaps = LoadPlacedCubemaps(assets, map, pak, maximumTextureSize),
            Phong = table.Phong,
            LightWarps = table.LightWarps,
            BlendModulations = table.BlendModulations,
            Bumps2 = table.Bumps2,
            SelfIllumMasks = table.SelfIllumMasks,
            PhongExponentMaps = table.PhongExponentMaps,
            Variables = table.Variables,
            AnimationFrames = table.AnimationFrames,
            DetailAnimations = table.DetailAnimations,
            Waters = table.Waters,
            NeedsFrameBuffer = table.NeedsFrameBuffer,
            Hdr = hdr,
            Bloom = Content.Bsp.BspHdr.BloomOn(map.Span, Content.Bsp.BspHdr.MatHdrLevel),
            Water = BspWater.Read(map),
            WaterLod = BspEntities.WaterLod(entities),
            AnimatedDetails = animatedDetails,
            DevGrid = LoadDevGrid(assets, archives, maximumTextureSize),

            SkyName = skyName,

            // The 2D skybox, from worldspawn's `skyname` — every map has one, because `sv_skyname`
            // carries a default and a map silent on the key inherits it (B303).
            SkyFaces = skyFaces,

            // Valve's own luxel grid, for mat_luxels. Same loader, different candidates — it ships
            // only in the Half-Life 2 archives, which TF2's gameinfo.txt mounts after its own.
            LuxelGrid = LoadDebugTexture(
                assets,
                archives, maximumTextureSize, "materials/debug/debugluxels.vtf"),
        };
    }

    /// <summary>Valve's measurement grid, for the category view, or null if the game lacks it.</summary>
    /// <remarks>
    /// **Valve's own texture rather than one generated here**, on the owner's direction: "if our
    /// placeholders match valves, and our colors match valves then things become easily compared and
    /// you only have one legend to remember". A capture from this viewer and a shot of the same
    /// place in Hammer or in the game's dev mode then read the same way.
    ///
    /// **Candidates in order, and the order is deliberate.** `dev_measuregeneric01` is the classic
    /// orange-and-grey grid and ships with Half-Life 2, whose archives TF2's own `gameinfo.txt`
    /// mounts after its own — so it is reachable without TF2 shipping it. TF2 ships team-coloured
    /// variants, which are the fallback: they carry the same printed dimensions and differ only in
    /// hue, and the hue is overwritten by the category tint anyway.
    ///
    /// Null when none of them resolve, which the renderer treats as "flat colours, as before". A
    /// missing debug texture must not stop a map drawing.
    /// </remarks>
    /// <summary>The map's 2D skybox, six faces in <c>SkyboxGeometry</c>'s order.</summary>
    /// <remarks>
    /// **Loaded apart from the map's material table because a sky material is not IN it.** The
    /// BSP's texdata names what the brushes are textured with — sky brushes carry
    /// <c>tools/toolsskybox</c> — and the sky itself comes from <c>worldspawn</c>'s <c>skyname</c>,
    /// which is a keyvalue rather than a surface.
    ///
    /// **Through the VMT, not by guessing the VTF's name.** `sky_harvest_01up` declares
    /// <c>$basetexture "skybox/sky_harvest_01_up"</c> — an extra underscore the material name does
    /// not have — and its four sides all declare the SAME texture, `sky_harvest_01_side`. A loader
    /// that appended the suffix to a texture path would miss every one of them.
    /// </remarks>
    public IReadOnlyList<MapTexture?> SkyFaces { get; private init; } = [];

    /// <summary>The sky the map names, whether or not it was to be had: what <see cref="SkySwitch"/> starts from.</summary>
    public string SkyName { get; private init; } = BspEntities.DefaultSkyName;

    /// <summary>Reads another sky for a map that is up, as `R_LoadNamedSkys` does when `sv_skyname` changes (B1066).</summary>
    /// <param name="assets">Where a sky that will not load is said.</param>
    /// <param name="archives">The install's files.</param>
    /// <param name="mapFile">The map's file, whose own pakfile is searched first; null for none.</param>
    /// <param name="maximumTextureSize">The texture quality, as the map was loaded with.</param>
    /// <param name="skyName">The sky.</param>
    /// <param name="hdr">The lighting the map was loaded with.</param>
    /// <returns>Six faces in <c>SkyboxGeometry</c>'s order, or none.</returns>
    /// <remarks>Only the pakfile's directory and these faces are read: the map's bytes went when its load ended.</remarks>
    public static IReadOnlyList<MapTexture?> ReadSky(
        ILogger assets, GameArchives archives, string? mapFile, int maximumTextureSize, string skyName, Content.Bsp.HdrType hdr)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(archives);
        ArgumentNullException.ThrowIfNull(skyName);
        PakFile pak = PakFile.Read(ReadOnlyMemory<byte>.Empty);

        try
        {
            if (mapFile is not null)
            {
                pak = PakFile.ReadDirectory(mapFile);
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // The map's file went after it was read: its packed skies are out of reach and the install's are not.
            assets.LogWarning(failure, "reading {Map} for a sky", mapFile);
        }

        try
        {
            return LoadSky(assets, archives, pak, maximumTextureSize, skyName, hdr);
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // In the frame, where nothing above would catch it: a stranger's broken sky is no sky, and `SkySwitch` goes on from there.
            assets.LogWarning(failure, "the sky {Name} could not be read", skyName);
            return [];
        }
    }

    /// <summary>Whether a sky's name stays in `materials/skybox/`: a server may name any, and `..` would read from elsewhere. Ours, not TF2's.</summary>
    private static bool StaysInItsFolder(string skyName) =>
        !skyName.Contains(':', StringComparison.Ordinal) && !skyName.Replace('\\', '/').Split('/').Contains("..", StringComparer.Ordinal);

    /// <summary>Reads the six sky faces, or an empty list when the map's sky will not load.</summary>
    /// <remarks>
    /// **All six or none.** A box missing a face shows the clear colour through a hole, which reads
    /// as a rendering fault rather than as a missing asset — and a partial sky is not something the
    /// engine can produce.
    /// </remarks>
    private static MapTexture?[] LoadSky(
        ILogger assets,
        GameArchives archives,
        PakFile pak,
        int maximumTextureSize,
        string skyName,
        Content.Bsp.HdrType hdr)
    {
        if (!StaysInItsFolder(skyName))
        {
            assets.LogWarning("the sky {Name} is not in the skybox folder, so it is not read", skyName);
            return [];
        }

        string[] materials = BspEntities.SkyFaces(skyName);
        MapTexture?[] faces = new MapTexture?[materials.Length];

        for (int face = 0; face < materials.Length; face++)
        {
            byte[]? vmt;

            try
            {
                // **The map's OWN archive first, because a community map ships its own sky.**
                // `cp_fulgur` names `sky_island_02`, which is not in TF2's content at all — it is
                // packed into the BSP. Reading only the game's VPKs answered "no sky" for it, and
                // the all-six-or-none rule then drew nothing: a correct refusal to a question asked
                // in the wrong place.
                vmt = pak.ReadFile($"materials/{materials[face]}.vmt")
                    ?? archives.Read($"materials/{materials[face]}.vmt");
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                assets.LogWarning(failure, "reading the sky material {Name}", materials[face]);
                return [];
            }

            VmtMaterial? material = vmt is null ? null : VmtMaterial.Parse(vmt);

            // Stryker disable once : a mutant that empties the guard body leaves 'texture'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (material?.PrimaryTexture is not { } texture)
            {
                assets.LogWarning(
                    "the sky material {Name} is missing or names no texture", materials[face]);

                return [];
            }

            // **The shader and texture `Sky_HDR_DX9` / `Sky_DX9` take under this map's HDR type** (B461, SkySurface):
            // RGBS `$hdrcompressedtexture`, then `$hdrcompressedtexture0`, then `$hdrbasetexture` under HDR, else
            // `$basetexture` — loaded as the file is, and decoded in the sky's own shader as Valve's is.
            // **Both archives again, and for the same map.** A community sky's VMT and its VTF are
            // packed together, so finding the material in the pak and then looking for its texture
            // only in the game's VPKs would fail on the second half of every custom sky.
            SkyChoice choice = SkySurface.Choose(material, hdr) ?? new SkyChoice(SkyPixelShader.Sky, texture);
            MapTexture? read = LoadPackedTexture(assets, archives, pak, maximumTextureSize, $"materials/{choice.Texture}.vtf");

            // `$basetexturetransform`, which `sky_vs20.fxc` applies to the face's coordinate: harvest's sides stretch v by two.
            faces[face] = read is { } loaded
                ? loaded with
                {
                    BaseTransform = Transform(material.BaseTextureTransform),
                    Sky = SkySurface.Shading(material, choice.Shader, loaded.Image.Format, hdr),
                }
                : null;

            if (faces[face] is null)
            {
                assets.LogWarning(
                    "the sky texture {Texture} for {Name} would not load",
                    texture,
                    materials[face]);

                return [];
            }
        }

        // **Said on SUCCESS, because a silent success and a call that never happened look the
        // same** — which is exactly how the first run of this was read. The sizes are here because
        // they are what says the six are DIFFERENT images: `sky_harvest_01` shares one texture
        // across all four sides and uses a 1x1 for its floor, so a face-order fault is invisible on
        // that map and would need a sky with four distinct sides to show.
        assets.LogInformation(
            "2D skybox '{Sky}': {Faces} faces, {Sizes}",
            skyName,
            faces.Length,
            string.Join(
                ", ",
                Array.ConvertAll(
                    faces,
                    // The format the loader USED says whether the HDR face was taken (Rgba16161616F) or the LDR one.
                    face => face is { } present
                        ? $"{present.Width}x{present.Height} {present.Image.Format}"
                        : "missing")));

        return faces;
    }

    private static MapTexture? LoadDevGrid(
        ILogger assets, GameArchives archives, int maximumTextureSize) =>
        LoadDebugTexture(
            assets,
            archives,
            maximumTextureSize,
            "materials/dev/dev_measuregeneric01.vtf",
            "materials/dev/dev_measuregeneric01blu.vtf",
            "materials/dev/dev_measurewall01blu.vtf");

    /// <summary>Loads the first of Valve's debug textures that resolves, or null.</summary>
    /// <remarks>
    /// **Absent is not a failure.** These are editor and developer assets: a game install has them,
    /// a content-only or dedicated-server copy may not. Losing one costs a diagnostic view, so it
    /// must not interrupt opening a demo — but a file that exists and will not decode is a different
    /// thing and says so.
    /// </remarks>
    private static MapTexture? LoadDebugTexture(
        ILogger assets, GameArchives archives, int maximumTextureSize, params string[] candidates)
    {
        foreach (string name in candidates)
        {
            byte[]? file;

            try
            {
                file = archives.Read(name);
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                assets.LogWarning(failure, "reading {Name}", name);
                continue;
            }

            if (file is null)
            {
                continue;
            }

            try
            {
                VtfTexture decoded = VtfTexture.Read(file, maximumTextureSize);

                assets.LogInformation(
                    "{Message}",
                    $"debug texture {name} ({decoded.Width}x{decoded.Height} {decoded.Format})");

                return MapTexture.Of(decoded);
            }
            catch (InvalidDataException failure)
            {
                assets.LogWarning(failure, "decoding {Name}", name);
            }
        }

        assets.LogWarning(
            "{Message}",
            $"none of {candidates.Length} debug textures resolved ({string.Join(", ", candidates)}); " +
            "the view that uses it falls back");

        return null;
    }

    /// <summary>Reads one texture from the map's own archive first, then the game's.</summary>
    /// <remarks>
    /// **The order matters and it is the game's own.** `gameinfo.txt` mounts the map's pakfile
    /// ahead of the VPKs, which is what lets a community map override a stock asset — and what lets
    /// it ship a sky the game has never heard of. `cp_fulgur` names `sky_island_02`, absent from
    /// TF2's content entirely.
    /// </remarks>
    private static MapTexture? LoadPackedTexture(
        ILogger assets, GameArchives archives, PakFile pak, int maximumTextureSize, string path) =>
        DecodePacked(
            assets, archives, pak, path, file => MapTexture.Of(VtfTexture.Frames(FileHead.Whole(file), maximumTextureSize, Again(path, pak, archives))[0]));

    /// <summary>Reads a texture from the map's own archive first, then the game's, and decodes it; null when it will not.</summary>
    private static MapTexture? DecodePacked(
        ILogger assets, GameArchives archives, PakFile pak, string path, Func<byte[], MapTexture> decode)
    {
        byte[]? file;

        try
        {
            file = pak.ReadFile(path) ?? archives.Read(path);
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            assets.LogWarning(failure, "reading {Name}", path);
            return null;
        }

        if (file is null)
        {
            return null;
        }

        try
        {
            return decode(file);
        }
        catch (InvalidDataException failure)
        {
            assets.LogWarning(failure, "decoding {Name}", path);

            return null;
        }
    }

    private static LightmapAtlas PackLighting(ILogger assets, ReadOnlyMemory<byte> map)
    {
        using (assets.Time("reading and packing lightmaps"))
        {
            return LightmapAtlas.PackAll(BspLightmaps.ReadAll(map));
        }
    }

    /// <summary>Follows a material to its texture.</summary>
    /// <remarks>
    /// The chain is VMT, then a patch's included VMT if there is one, then the VTF. Any step
    /// failing yields null, because a half-resolved material has nothing to draw.
    /// </remarks>
    /// <summary>One of a map's own cubemaps as found: which candidate, and its bytes.</summary>
    private sealed record CubeFile(string Path, byte[] Bytes);

    /// <summary>What reads a texture's file again when the device takes it (B968).</summary>
    /// <param name="path">The file.</param>
    /// <param name="pak">The map's own files, searched first.</param>
    /// <param name="archives">The game's, or null for a file only the map has.</param>
    /// <returns>The reader, which holds neither the material nor the load, and the file only weakly: an animated texture's frames go up together.</returns>
    private static FileReader Again(string path, PakFile pak, GameArchives? archives)
    {
        WeakReference<byte[]?> last = new(null);

        return into =>
        {
            if (last.TryGetTarget(out byte[]? held))
            {
                return held;
            }

            byte[]? packed = pak.ReadFile(path);

            // Not remembered: the array is the caller's to write over.
            if (into is not null && packed is null && archives?.ReadHead(path, int.MaxValue, into) is { } read)
            {
                return read.Bytes;
            }

            // As a file that will not decode, which every asker of a texture already answers.
            byte[] file = packed ?? (archives is null ? null : ReadGameFile(archives, path)) ??
                throw new InvalidDataException($"{path} is gone since the map was read");

            last.SetTarget(file);
            return file;
        };
    }

    /// <summary>Every cubemap the map baked, decoded and placed.</summary>
    /// <param name="assets">Where a refusal is reported; a parameter because this is static (D83).</param>
    /// <param name="map">The map's bytes.</param>
    /// <param name="pak">The map's own archive, where vbsp wrote the bakes.</param>
    /// <param name="maximumTextureSize">Largest edge to decode; zero for full size.</param>
    /// <returns>The placements that decoded, in lump order minus any that did not.</returns>
    /// <remarks>
    /// **This is the half of <c>$envmap</c> that a brush face never needs.** vbsp chose each brush
    /// face's cubemap at compile time and wrote the texture's name into a patched material, so the
    /// world path resolves a name and never asks where anything is. A model's material still says
    /// the literal <c>env_cubemap</c>, so the choice happens at draw time from where the model
    /// stands — which needs the positions, and therefore this.
    ///
    /// **Every placement is decoded, not only the ones something reflects.** Which cubemap a model
    /// takes depends on where it stands, and entities move; picking a subset at load would mean
    /// deciding in advance which parts of the map anything will ever walk into. Measured on
    /// cp_process_final: 43 placements at 32 pixels a face is about a megabyte, against a lightmap
    /// atlas of 2048×3485.
    /// </remarks>
    // The logger is a parameter because this is static (D83).
    private static List<MapPlacedCubemap> LoadPlacedCubemaps(
        ILogger assets,
        ReadOnlyMemory<byte> map,
        PakFile pak,
        int maximumTextureSize)
    {
        IReadOnlyList<BspCubemap> placements = BspCubemaps.Read(map);

        if (placements.Count == 0)
        {
            return [];
        }

        // **The map's name, taken from the archive rather than from a filename**, because that is
        // where the answer has to agree. vbsp wrote `maps/<name>/c<x>_<y>_<z>.vtf` into this pak
        // using the name it compiled under, and a caller's idea of the map's name — from a path, a
        // download, a rename — need not match it. Reading it back from a packed path cannot drift.
        if (MapNameIn(pak) is not { } mapName)
        {
            assets.LogWarning(
                "{Message}",
                $"the map bakes {placements.Count} cubemaps but packs no maps/<name>/ path to " +
                "name them from, so no model will reflect");

            return [];
        }

        bool hdr = BspHdr.On(map.Span);
        List<MapPlacedCubemap> loaded = new(placements.Count);
        int absent = 0;
        int refused = 0;

        foreach (BspCubemap placement in placements)
        {
            // Stryker disable all : a mutant that empties the guard body leaves 'file' unassigned
            // at the CubeFaces call below (CS0165), and Safe Mode then drops every mutation in
            // this method — B410. The range form rather than 'disable once', which reaches only
            // the 'if' and left this one still triggering — the use is several statements later.
            // The HDR bake first, as TF2 loads it at its default HDR level (CubemapFile).
            if (CubemapFile.Find(BspCubemaps.TextureName(mapName, placement), path => pak.ReadFile(path) is { } bytes ? new CubeFile(path, bytes) : null, hdr) is not { } file)
            {
                // **Expected on some maps rather than a defect.** `Cubemap_AddUnreferencedCubemaps`
                // keeps an env_cubemap entity in the lump even when nothing reflects it, and a map
                // shipped without a cubemap build has the lump and none of the bakes.
                absent++;
                continue;
            }

            try
            {
                loaded.Add(new MapPlacedCubemap(
                    placement,
                    [.. VtfTexture.Faces(FileHead.Whole(file.Bytes), maximumTextureSize, Again(file.Path, pak, archives: null)).Select(MapTexture.Of)]));
            }
            catch (Exception failure) when (failure is InvalidDataException or ArgumentOutOfRangeException)
            {
                // One placement that will not decode costs the models near it their reflection and
                // nothing else. Counted rather than logged per file: a map missing its cubemap
                // build would otherwise print hundreds of identical lines.
                refused++;
            }

            // Stryker restore all
        }

        assets.LogInformation(
            "{Message}",
            $"ASKED FOR {placements.Count} baked cubemaps of {mapName}; " +
            $"HAVE {loaded.Count} decoded, as {string.Join('/', loaded.Select(cube => cube.Faces[0].Image.Format).Distinct())}; " +
            $"MISSING {absent} unpacked, {refused} that would not decode");

        return loaded;
    }

    /// <summary>The name vbsp compiled a map under, read back from what it packed.</summary>
    /// <remarks>
    /// Every path vbsp writes into the pakfile for a cubemap or a patched material begins
    /// <c>materials/maps/&lt;name&gt;/</c> (<c>vbsp/cubemap.cpp:511</c>), lowercased. Taking the
    /// name from there rather than from the file on disk means the two cannot disagree.
    /// </remarks>
    private static string? MapNameIn(PakFile pak)
    {
        const string prefix = "materials/maps/";

        foreach (string path in pak.Paths)
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int end = path.IndexOf('/', prefix.Length);

            if (end > prefix.Length)
            {
                return path[prefix.Length..end];
            }
        }

        return null;
    }

    /// <summary>Every particle definition the install's manifest names, read once per install (finding 80).</summary>
    /// <remarks>
    /// **One copy per process, not one per map: the INSTALL's definitions.** Keyed by the archives instance, so a different
    /// install is a different set, dropped with it. **A map's own `maps/&lt;name&gt;_particles.txt` (B554, closed) is layered per
    /// map in `LoadParticles`** by `ParticleManifest.Layer`, into a copy and never into this set; a map with no manifest
    /// gets this instance itself. The definitions are immutable (`ParticleParameterDictionary`), so no map can write into
    /// another's.
    /// </remarks>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameArchives, DefinitionSet> ParticleDefinitions = new();

    /// <summary>The definitions and how many files they came from.</summary>
    /// <summary>The definitions, how many manifest entries named them, and what the read warned about.</summary>
    private sealed record DefinitionSet(IReadOnlyDictionary<string, ParticleSystem> Systems, int Files, IReadOnlyList<string> Warnings);

    /// <remarks>
    /// **Later files win** (B555): `ReadParticleConfigFile` runs down the manifest and each `AddParticleSystem` REPLACES a
    /// name it holds (`particles.obj` `000dcd90`, disassembled). This said "earlier files win", an interpolation the
    /// disassembly killed. The same <see cref="ParticleManifest.Layer"/> a map's own files go through, over an empty base.
    /// </remarks>
    private static DefinitionSet ReadDefinitions(GameArchives archives)
    {
        List<string> warnings = [];
        IReadOnlyList<string> named = ParticleManifest.Files(archives.Read);

        return new DefinitionSet(ParticleManifest.Layer(EmptySystems, named, archives.Read, warnings.Add), named.Count, warnings);
    }

    /// <summary>Reads every particle system the game precaches, and the materials they name (B373, B415).</summary>
    /// <param name="assets">Where the load is reported.</param>
    /// <param name="pak">The map's own embedded files, searched before the game's.</param>
    /// <param name="archives">The install.</param>
    /// <param name="maximumTextureSize">The device's limit, as every other material load takes.</param>
    /// <param name="used">
    /// The systems whose materials to resolve. Their children come with them.
    /// </param>
    /// <param name="textures">The load's shared texture files (finding 80).</param>
    /// <param name="mapName">The level's name, for its own particle manifest (B554); null reads none.</param>
    /// <returns>Every system by name, and every material the used ones need.</returns>
    /// <remarks>
    /// **Driven by `particles/particles_manifest.txt`, which is Valve's own list.** `GetParticleManifest`
    /// (`particle_parse.cpp:65`) walks every `"file"` subkey of it and `ParseParticleEffects` (`:94`) reads each
    /// one. This used to open `particles/rockettrail.pcf` alone, which was right while a rocket's trail was the
    /// only effect drawn — and meant `explosion.pcf` was absent, so every explosion in a demo resolved to a system
    /// that had never been loaded.
    ///
    /// **A `!` prefix is a precache marker, not part of the path**, and the engine strips it before reading:
    /// `if ( pFile[0] == '!' ) pFile++;` (`particle_parse.cpp:130`). Ninety-odd of the hundred entries carry it,
    /// so a reader that did not strip it would find nothing at all.
    ///
    /// **Every half can fail independently and none takes the map down.** No install means no manifest, which is
    /// every CI run; a file the manifest names and the archives lack is skipped; a definition that resolves with a
    /// material that does not is an effect with nothing to draw with. In each case the rocket still draws its
    /// model, which is the behaviour a missing sprite sheet already has for the grass.
    ///
    /// **The material comes from each DEFINITION rather than from a constant here.**
    /// `rockettrail_!` declares `effects\rocketrailsmoke.vmt`, and reading it means a community file replacing the
    /// effect is honoured rather than overridden — the same reason the detail sheet is read from `worldspawn`.
    /// </remarks>
    private static (
        IReadOnlyDictionary<string, ParticleSystem> Systems,
        IReadOnlyDictionary<string, ParticleMaterial> Materials) LoadParticles(
        ILogger assets,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        IReadOnlyCollection<string> used,
        TextureFiles? textures,
        string? mapName)
    {
        (IReadOnlyDictionary<string, ParticleSystem> shared, int files, IReadOnlyList<string> stockWarnings) =
            ParticleDefinitions.GetValue(archives, ReadDefinitions);

        void Warn(string message) => assets.LogWarning("{Message}", message);

        // The stock read's warnings, on every load: the engine re-reads the manifest per level (`ReloadParticleEffects`).
        foreach (string warning in stockWarnings)
        {
            Warn(warning);
        }

        // **The map's own definitions on top, per map** (B554, finding 81): `ParseParticleEffectsMap` runs after the stock
        // reload. With no manifest this is `shared` itself, so a map without custom particles copies nothing.
        Func<string, byte[]?> game = pak.AheadOf(archives.Read);

        IReadOnlyDictionary<string, ParticleSystem> systems = mapName is { Length: > 0 }
            ? ParticleManifest.Level(shared, mapName, pak.ReadFile, game, Warn)
            : shared;

        if (systems.Count == 0)
        {
            return (EmptySystems, EmptyMaterials);
        }

        // **The materials of the systems this demo PRECACHES, not of every definition.** Every definition is read
        // above, so any effect can be resolved by name; a texture, though, is a `.vtf` decode and a GPU upload. The
        // set is the demo's `ParticleEffectNames` table, whose every name the client precaches (B905). That the
        // client also reads and uploads each one's textures then is interpolated from "Cache/uncache materials used
        // by particle systems" (`particles.h:405-406`), as RISKS B905 says. What it costs on `b903_local` is in
        // `docs/measurements/2026-12-05-b905-precache-every-particle-name.md`.
        //
        // **Each wanted system pulls its CHILDREN with it**, because a child is named rather than embedded:
        // `rockettrail` declares `rockettrail_burst` and `rockettrail_fire`, each with its own material, and a
        // rocket without them has smoke and no glow. Resolving them here is what keeps playback free of file
        // reads (D86).
        Dictionary<string, ParticleMaterial> materials =
            new(StringComparer.OrdinalIgnoreCase);

        HashSet<string> wanted = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> asked = new(StringComparer.OrdinalIgnoreCase);
        List<string> inOrder = [];
        SortedSet<string> unknown = new(StringComparer.Ordinal);
        Queue<string> pending = new();

        foreach (string one in used)
        {
            pending.Enqueue(one);
        }

        while (pending.Count > 0)
        {
            string name = pending.Dequeue();

            // Stryker disable all : 'one' is declared by the TryGetValue after a '||' and read below, so the
            // Logical mutator's switch leaves it unassigned (CS0165) and Safe Mode drops the method — B410.
            if (!wanted.Add(name) || !systems.TryGetValue(name, out ParticleSystem? one))
            {
                continue;
            }

            // Stryker restore all

            unknown.UnionWith(ParticleInitializers.Unknown(one.Initializers));

            foreach (ParticleChild child in one.Children)
            {
                pending.Enqueue(child.Name);
            }

            string named = ParticleEffects.MaterialOf(one);

            if (named.Length > 0 && asked.Add(named))
            {
                inOrder.Add(named);
            }
        }

        if (unknown.Count > 0)
        {
            Warn($"particle initializers nothing here runs, so what they would hold back runs as well: {string.Join(", ", unknown)}");
        }

        // Their textures read ahead on every core, then the materials made in the order asked (B968).
        if (textures is not null)
        {
            Parallel.ForEach(inOrder, name => Resolve(
                NullLogger.Instance, name, pak, archives, maximumTextureSize, report: false, textures: textures));
        }

        foreach (string named in inOrder)
        {
            materials[named] = ParticleMaterialOf(assets, named, pak, archives, maximumTextureSize, textures);
        }

        // Stryker disable all : the String mutator wraps the interpolated literal in a
        // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
        // and Safe Mode then drops every mutation in this method — B410.
        assets.LogInformation(
            "{Message}",
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"particles: {files} manifest entries, {systems.Count} systems, " +
                $"{wanted.Count} wanted, {wanted.Count(name => !systems.ContainsKey(name))} of them not declared, {materials.Count} materials"));

        // Stryker restore all

        return (systems, materials);
    }

    /// <summary>How many models' files are read ahead at once (<see cref="ReadModelAhead"/>).</summary>
    private const int ModelsReadAhead = 64;

    /// <summary>
    /// Reads a model's files into <paramref name="ahead"/> and its materials' textures into <paramref name="textures"/>, for
    /// the load that follows on the one thread which hands out the table's places (B968). It makes nothing itself.
    /// </summary>
    /// <param name="path">The <c>.mdl</c>.</param>
    /// <param name="pak">The map's own files.</param>
    /// <param name="archives">The game's.</param>
    /// <param name="maximumTextureSize">The load's size cap.</param>
    /// <param name="animatedDetails">The load's animated detail frames.</param>
    /// <param name="textures">The load's texture files and decodes.</param>
    /// <param name="ahead">The files read, by name.</param>
    /// <param name="resolved">Each material name already asked for, and whether it has a shader.</param>
    private static void ReadModelAhead(
        string path,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        ConcurrentDictionary<string, IReadOnlyList<MapTexture>> animatedDetails,
        TextureFiles textures,
        ConcurrentDictionary<string, byte[]?> ahead,
        ConcurrentDictionary<string, bool> resolved)
    {
        foreach (string file in PropModels.FilesOf(path))
        {
            ahead[file] = PropModels.FindFile(file, pak, archives);
        }

        if (!ahead.TryGetValue(path, out byte[]? model) || model is null)
        {
            return;
        }

        try
        {
            StudioModelInfo read = StudioModel.Read(model);

            for (int material = 0; material < read.Materials.Count; material++)
            {
                // The first name with a VMT is the material, and the load looks no further (`PropModels.Register`).
                _ = read.MaterialPaths(material).Any(name => resolved.GetOrAdd(name, one => Resolve(
                    NullLogger.Instance, one, pak, archives, maximumTextureSize, report: false, animatedDetails, model: true,
                    textures: textures).Shader is not null));
            }
        }
        catch (Exception failure) when (failure is InvalidDataException or IOException or ArgumentException)
        {
            // The load meets the same fault on its own read of the model, and says so there.
            return;
        }
    }

    /// <summary>What a machine with no TF2 gets: no systems and no materials.</summary>
    private static readonly IReadOnlyDictionary<string, ParticleSystem> EmptySystems =
        new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The same for materials.</summary>
    private static readonly IReadOnlyDictionary<string, ParticleMaterial> EmptyMaterials =
        new Dictionary<string, ParticleMaterial>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The sprite-sheet sequences a particle material's texture carries.</summary>
    /// <remarks>
    /// **The `.vtf` is opened a second time here rather than the sheet coming out of
    /// <see cref="Resolve"/>**, because the sheet is not a texture: it is a resource chunk beside the
    /// pixels, which the upload path has no reason to know about and every other material would pay
    /// to check for.
    ///
    /// **The path is the material's `$basetexture`, not a name derived from the `.vmt`'s.**
    /// `effects/rocketrailsmoke.vmt` points at `effects/smoke/smokelit` — a different folder — so
    /// looking for a `.vtf` beside the `.vmt` finds nothing and reports a texture that ships as
    /// absent (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`).
    /// </remarks>
    /// <summary>Resolves every entity sprite's material, keyed by its model path (B378).</summary>
    /// <param name="assets">Where the count is reported.</param>
    /// <param name="paths">The sprite model paths the demo names, from <c>DemoModels.Sprites</c>.</param>
    /// <param name="pak">The map's own embedded files, which win over the game's.</param>
    /// <param name="archives">The install.</param>
    /// <param name="maximumTextureSize">The decode cap the rest of the load uses.</param>
    /// <returns>A material per path; a path that would not resolve is absent rather than empty.</returns>
    /// <remarks>
    /// **The path arrives as the demo names it and the resolver wants it another way**, so the
    /// conversion lives here, once: `materials/Sprites/light_glow03.vmt` is stripped of its
    /// `materials/` prefix and its extension to become `Sprites/light_glow03`, which is the same
    /// shape a `.pcf`'s `material` parameter has. A `.spr` reference — the Quake-descended format
    /// Source inherited, which the corpus carries on a 2026 demo — is trimmed the same way and will
    /// find nothing, since there is no `.vmt` beside it; that is a real absence and it is left as
    /// one rather than guessed at.
    ///
    /// **Absent rather than a chequer for a material that will not resolve.** An unreadable sprite is
    /// a missing glow, not a missing surface — the same judgement `ParticleEffects` already makes,
    /// and the opposite of what a world brush wants.
    /// </remarks>
    /// <param name="textures">The load's shared texture files (finding 80).</param>
    private static Dictionary<string, EngineSprite> LoadSpriteMaterials(
        ILogger assets,
        IReadOnlyCollection<string> paths,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        TextureFiles? textures)
    {
        Dictionary<string, EngineSprite> sprites =
            new(StringComparer.OrdinalIgnoreCase);

        if (paths.Count == 0)
        {
            return sprites;
        }

        foreach (string path in paths)
        {
            string named = path.Replace('\\', '/');

            if (named.StartsWith("materials/", StringComparison.OrdinalIgnoreCase))
            {
                named = named["materials/".Length..];
            }

            int dot = named.LastIndexOf('.');

            if (dot > 0)
            {
                named = named[..dot];
            }

            // Stryker disable once : a mutant that empties the guard body leaves 'texture'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            ResolvedMaterial spriteMaterial = Resolve(assets, named, pak, archives, maximumTextureSize, textures: textures);

            // A `Refract` material is that shader whatever its `$basetexture` resolved to, a missing one included (B713).
            if (spriteMaterial.Texture is not { } texture ||
                (spriteMaterial.Shader ?? string.Empty).Equals("Refract", StringComparison.OrdinalIgnoreCase))
            {
                // A `Refract` material names no colour texture: it warps the frame through its normal map (B476).
                if (RefractSprite(assets, named, pak, archives, maximumTextureSize) is { } refract)
                {
                    sprites[path] = refract;
                }

                continue;
            }

            // **The material's text is read once, here, and every fact about the sprite comes out of
            // it** — the blend and the sheet for the particle material, and the orientation and origin
            // `CEngineSprite::Init` reads at load and never again (B390). `Resolve` above has already
            // parsed this same file, so this read cannot be the first to meet a malformed one.
            VmtMaterial? vmt = ReadVmt(named, pak, archives);

            (IReadOnlyList<SheetSequence> frames, SpriteBlend how) = Sequences(vmt, pak, archives);

            sprites[path] = EngineSprite.Init(
                texture,
                frames,
                vmt?.MaterialBlending ?? how,
                vmt?.SpriteOrientation ?? SpriteOrientation.ParallelUpright,
                vmt?.SpriteOrigin,
                vmt?.SpriteConstantColor ?? (1f, 1f, 1f, 1f),
                vmt?.IgnoresVertexColors ?? false,
                vmt?.Shader ?? EngineSprite.SpriteShader,
                vmt?.Modulation,
                vmt?.TakesVertexColour ?? false,
                vmt?.TakesVertexAlpha ?? false,
                vmt?.SpriteNoSrgb ?? true);

            if (vmt is { NoFog: true })
            {
                sprites[path] = sprites[path] with { Material = sprites[path].Material with { NoFog = true } };
            }

            if (vmt is { IgnoresZ: true })
            {
                sprites[path] = sprites[path] with { Material = sprites[path].Material with { Depth = SpriteDepth.Off } };
            }

            // **A rope's `Cable` material shades by its normal map** (`cable_ps2x.fxc:40-49`, B478), loaded raw beside it.
            if (vmt?.CableBumpMap is { } bump &&
                LoadPackedTexture(assets, archives, pak, maximumTextureSize, "materials/" + bump.Replace('\\', '/') + ".vtf")
                    is { } normal)
            {
                EngineSprite loaded = sprites[path];

                sprites[path] = loaded with { Material = loaded.Material with { CableBump = normal } };
            }
        }

        // Stryker disable all : the String mutator wraps the interpolated literal in a
        // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
        // and Safe Mode then drops every mutation in this method — B410.
        assets.LogInformation(
            "{Message}",
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"entity sprites: {paths.Count} materials asked for, {sprites.Count} resolved"));

        // Stryker restore all

        foreach (string absent in paths.Where(one => !sprites.ContainsKey(one)))
        {
            assets.LogInformation("entity sprite material not loaded: {Material}", absent);
        }

        return sprites;
    }

    /// <summary>A <c>Refract</c> material's parameters with its textures loaded, or null when it is not one this port draws.</summary>
    private static RefractMaterial? ReadRefract(
        ILogger assets, string named, VmtMaterial vmt, PakFile pak, GameArchives archives, int maximumTextureSize)
    {
        if (!vmt.Shader.Equals("Refract", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        MapTexture? Texture(string name) =>
            LoadPackedTexture(assets, archives, pak, maximumTextureSize, "materials/" + name + ".vtf");

        if (Texture(vmt.Value("$normalmap") ?? DefaultRefractNormalMap) is not { } normal)
        {
            assets.LogWarning("refract material {Material} has no readable $normalmap", named);
            return null;
        }

        MapTexture? tint = vmt.Value("$refracttinttexture") is { } tinted ? Texture(tinted) : null;

        if (RefractMaterial.Read(vmt, normal, tint) is not { } refract)
        {
            assets.LogInformation("refract material {Material} selects a combination this viewer does not draw", named);
            return null;
        }

        return refract;
    }

    /// <summary>The local player's screen overlays (<c>ScreenOverlay.All</c>), loaded with the map for the reason every
    /// material is: the first jarate of a match must not hitch.</summary>
    /// <remarks>
    /// **Every one is recorded, drawable or not**, because the slot is history: an overlay this port does not draw still
    /// displaces the one before it.
    /// </remarks>
    /// <param name="assets">The asset log.</param>
    /// <param name="pak">The map's pakfile, read first.</param>
    /// <param name="archives">The game's archives.</param>
    /// <param name="maximumTextureSize">Largest texture edge to decode.</param>
    /// <param name="underwater">Each water material's <c>$underwateroverlay</c>, which <c>DrawUnderwaterOverlay</c> draws the
    /// same way (<c>viewrender.cpp:1300-1340</c>, B658).</param>
    private static Dictionary<string, ScreenOverlayMaterial> LoadScreenOverlays(
        ILogger assets, PakFile pak, GameArchives archives, int maximumTextureSize, IEnumerable<string> underwater)
    {
        Dictionary<string, ScreenOverlayMaterial> overlays = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> underwaterNames = new(underwater, StringComparer.OrdinalIgnoreCase);

        foreach (string named in Core.Scene.ScreenOverlay.All.Concat(underwaterNames).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (ReadVmt(named, pak, archives) is not { } vmt)
            {
                // **`FindMaterial` answers the error material for one it cannot load** (`materialsystem.dll` `0x180015750`),
                // and `CUnderWaterView::Setup` sets whatever it answers (`viewrender.cpp:6124-6125`). The player's overlay
                // slot tests `IsErrorMaterial` and keeps nothing (`Core.Scene.ScreenOverlay`), so only an under-water name
                // takes it.
                if (underwaterNames.Contains(named))
                {
                    overlays[named] = ScreenOverlayMaterial.Error;
                }

                continue;
            }

            RefractMaterial? refract = ReadRefract(assets, named, vmt, pak, archives, maximumTextureSize);

            if (refract is { RefractTintTexture: { } tint })
            {
                refract = refract with { RefractTintTexture = Held(tint) };
            }

            if (refract is not null)
            {
                refract = refract with { NormalMap = Held(refract.NormalMap) };
            }

            overlays[named] = new ScreenOverlayMaterial(named, refract, vmt.Proxies, vmt.NumericValues())
            {
                NormalFrames = refract is null
                    ? []
                    : OverlayNormalFrames(assets, archives, pak, maximumTextureSize, vmt.Value("$normalmap") ?? DefaultRefractNormalMap, refract.NormalMap),

                // ViewDrawFade's branch: no frame copy, translucent, not additive (see ScreenOverlayMaterial.Fade).
                Fade = refract is null && vmt.Value("$translucent") is { } translucent && translucent.Trim() != "0" &&
                    !vmt.IsAdditive && vmt.Value("$basetexture") is { } basetexture &&
                    LoadPackedTexture(assets, archives, pak, maximumTextureSize, "materials/" + basetexture + ".vtf") is { } fade
                    ? Held(fade)
                    : null,

                // The same branch's `UnlitTwoTexture` that adds (B1312).
                Product = vmt.IsTwoTexture && vmt.IsAdditive &&
                    AllFrames(assets, archives, pak, maximumTextureSize, vmt.Value("$basetexture")) is { Count: > 0 } first &&
                    AllFrames(assets, archives, pak, maximumTextureSize, vmt.SecondTexture) is { Count: > 0 } second
                    ? (first, second)
                    : null,

                // `DrawUnderwaterOverlay`'s plain rectangle (B660), decoded only for the under-water slot that draws it.
                Plain = underwaterNames.Contains(named)
                    ? PlainOf(vmt, path =>
                    {
                        VtfTexture? read = null;

                        DecodePacked(assets, archives, pak, path, file =>
                        {
                            read = VtfTexture.Read(file, maximumTextureSize);

                            return MapTexture.Of(read);
                        });

                        return read;
                    })
                    : null,
            };
        }

        return overlays;
    }

    /// <summary>
    /// What <c>DrawUnderwaterOverlay</c>'s plain rectangle draws for a material that is not <c>Refract</c>: its base
    /// texture under <c>SetDefaultBlendingShadowState</c>'s blend (B660); null for a <c>Refract</c> one, which takes the
    /// frame-copy branch whether or not this port could read it, and for one with no base texture.
    /// </summary>
    /// <param name="vmt">The material.</param>
    /// <param name="load">Reads a texture by path, or null when it will not.</param>
    /// <returns>The texture with its blend flags, or null.</returns>
    /// <remarks>
    /// **The blend is `EvaluateBlendRequirements`'s** (<see cref="VmtMaterial.IsTranslucentOver"/>); `$additive` makes it
    /// `BT_BLENDADD` when translucent, else `BT_ADD`. A base texture that does not load is the error texture, whose
    /// procedural flags carry alpha (<see cref="ErrorTexture.HasAlpha"/>; this said the opposite until the B713 review).
    /// </remarks>
    internal static MapTexture? PlainOf(VmtMaterial vmt, Func<string, VtfTexture?> load)
    {
        ArgumentNullException.ThrowIfNull(vmt);
        ArgumentNullException.ThrowIfNull(load);

        if (vmt.Shader.Equals("Refract", StringComparison.OrdinalIgnoreCase) ||
            vmt.Value("$basetexture") is not { } basetexture)
        {
            return null;
        }

        VtfTexture? texture = load("materials/" + basetexture + ".vtf");

        return (texture is null ? ScreenOverlayMaterial.Error.Plain!.Value : MapTexture.Of(texture)) with
        {
            IsTranslucent = vmt.IsTranslucentOver(texture?.HasAlpha ?? ErrorTexture.HasAlpha),
            IsAdditive = vmt.IsAdditive,
        };
    }

    /// <summary>Every frame of an overlay's texture by its name in the material, with or without <c>.vtf</c>; empty for one that will not load.</summary>
    private static List<MapTexture> AllFrames(ILogger assets, GameArchives archives, PakFile pak, int maximumTextureSize, string? named)
    {
        const string Extension = ".vtf";

        if (named is null)
        {
            return [];
        }

        string name = named.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? named[..^Extension.Length] : named;

        return LoadPackedTexture(assets, archives, pak, maximumTextureSize, $"materials/{name}.vtf") is { IsErrorTexture: false } first
            ? OverlayNormalFrames(assets, archives, pak, maximumTextureSize, name, Held(first))
            : [];
    }

    /// <summary>Every frame of an overlay's <c>$normalmap</c>, frame 0 the one already read.</summary>
    private static List<MapTexture> OverlayNormalFrames(
        ILogger assets, GameArchives archives, PakFile pak, int maximumTextureSize, string normal, MapTexture first)
    {
        string path = "materials/" + normal + ".vtf";
        List<MapTexture> frames = [first];

        // **One read of the file for every frame** (2026-10-18). This fetched and decoded the whole file once for its
        // count and again for each frame — 2.8 GB allocated for cp_process_f12's overlays alone, the biggest transient
        // of the whole map load. The count is the file's; DecodePacked hands back a MapTexture, so frames 1 onward are
        // read inside the same decode.
        _ = DecodePacked(assets, archives, pak, path, file =>
        {
            frames.AddRange(VtfTexture.Frames(FileHead.Whole(file), maximumTextureSize, _ => file).Skip(1).Select(frame => Held(MapTexture.Of(frame))));

            // Frame 0 is the one already read; the result is discarded, so nothing is built for it.
            return first;
        });

        return frames;
    }

    /// <summary><c>SHADER_PARAM( NORMALMAP, …, "models/shadertest/shader1_normal", … )</c> (`refract.cpp:21`).</summary>
    private const string DefaultRefractNormalMap = "models/shadertest/shader1_normal";

    /// <summary>A <c>Refract</c> sprite material — <c>effects/beam001_*</c> — or null when it is not one this port draws.</summary>
    /// <remarks>
    /// **Its blend is the shader's, not the text's alone**: <c>InitParamsRefract_DX9</c> sets
    /// <c>MATERIAL_VAR_TRANSLUCENT</c> on every Refract material (`refract_dx9_helper.cpp:22`), and
    /// <c>SetDefaultBlendingShadowState</c> then blends by alpha, or adds under <c>$additive</c>.
    /// </remarks>
    private static EngineSprite? RefractSprite(
        ILogger assets, string named, PakFile pak, GameArchives archives, int maximumTextureSize)
    {
        if (ReadVmt(named, pak, archives) is not { } vmt ||
            ReadRefract(assets, named, vmt, pak, archives, maximumTextureSize) is not { } refract)
        {
            return null;
        }

        MapTexture normal = refract.NormalMap;

        EngineSprite sprite = EngineSprite.Init(
            normal,
            [],
            vmt.IsAdditive ? SpriteBlend.Additive : SpriteBlend.Translucent,
            SpriteOrientation.ParallelUpright,
            origin: null,
            (1f, 1f, 1f, 1f),
            ignoresVertexColors: false,
            vmt.Shader);

        return sprite with { Material = sprite.Material with { Refract = refract } };
    }

    /// <summary>A material as it draws, parsed and patched, or null when there is no file.</summary>
    /// <remarks>
    /// **Patched, through the same <see cref="VmtMaterial.Load"/> the world's path uses** (B390). This
    /// returned the patch itself until then, so a patched sprite or particle material reported the
    /// shader `Patch` and read its orientation and its sheet from the wrong file.
    /// </remarks>
    internal static VmtMaterial? ReadVmt(string material, PakFile pak, GameArchives archives)
    {
        if (material.Length == 0)
        {
            return null;
        }

        string vmtPath = $"materials/{material}.vmt";

        return (pak.ReadFile(vmtPath) ?? archives.Read(vmtPath)) is { Length: > 0 } vmt
            ? VmtMaterial.Load(vmt, path => pak.ReadFile(path) ?? archives.Read(path), vmtPath)
            : null;
    }

    /// <summary>A material of the particle materials' one list, made one way for a particle system and for a legacy effect: whichever asks first (B990).</summary>
    internal static ParticleMaterial ParticleMaterialOf(
        ILogger assets, string named, PakFile pak, GameArchives archives, int maximumTextureSize, TextureFiles? textures = null)
    {
        VmtMaterial? vmt = ReadVmt(named, pak, archives);

        // An airblast's rings and their like: a `Refract` has no colour of its own but the frame it warps (B1023), as a sprite's (B476).
        if (RefractSprite(assets, named, pak, archives, maximumTextureSize) is { Material: { Refract: { } warps } warping })
        {
            return warping with
            {
                Depth = warps.Depth,
                Shader = vmt?.Shader,
            };
        }

        // A smoke stack's own shader (B990), which draws its normal map: its base texture is only what a card without pixel shaders drew
        // (`particlesphere_dx9.cpp:67-80`).
        if (string.Equals(vmt?.Shader, ParticleMaterial.SphereShader, StringComparison.OrdinalIgnoreCase))
        {
            return ParticleMaterial.OfSphere(
                vmt?.Value("$bumpmap") is { } bumps
                    ? LoadPackedTexture(assets, archives, pak, maximumTextureSize, "materials/" + bumps.Replace('\\', '/') + ".vtf")
                    : null,
                vmt);
        }

        (IReadOnlyList<SheetSequence> frames, SpriteBlend how) = Sequences(vmt, pak, archives);

        return ParticleMaterial.Of(
            vmt, Resolve(assets, named, pak, archives, maximumTextureSize, textures: textures).Texture, frames, how);
    }

    private static (IReadOnlyList<SheetSequence> Sequences, SpriteBlend Blend) Sequences(
        VmtMaterial? parsed, PakFile pak, GameArchives archives)
    {
        if (parsed is null)
        {
            return ([], SpriteBlend.Translucent);
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'texture'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (parsed.PrimaryTexture is not { Length: > 0 } texture)
        {
            return ([], parsed.SpriteBlending);
        }

        string vtfPath = $"materials/{texture.Replace('\\', '/')}.vtf";

        return (
            (pak.ReadFile(vtfPath) ?? archives.Read(vtfPath)) is { Length: > 0 } bytes
                ? VtfSheet.Read(bytes)
                : [],
            parsed.SpriteBlending);
    }

    /// <summary>When set, every texture file a material resolve reads is counted here, at the read (finding 80); null by default.</summary>
    /// <remarks>
    /// A measurement hook for the texture-reads probe, not a feature: nothing in the viewer sets it. **Async-local**, so a
    /// load counts only into the tally its own caller set, and another load running at the same time cannot add to it;
    /// a static field let a concurrent test's load inflate the counts.
    /// </remarks>
    public static TextureReadTally? TextureReads
    {
        get => TextureReadsHere.Value;
        set => TextureReadsHere.Value = value;
    }

    private static readonly System.Threading.AsyncLocal<TextureReadTally?> TextureReadsHere = new();

    /// <summary>The blob shadow's material, as <c>m_SimpleShadow.Init</c> names it (`clientshadowmgr.cpp:1285`).</summary>
    public const string ShadowBlobMaterial = "decals/simpleshadow";

    /// <summary>A VGUI material's texture, as `CMatSystemSurface::DrawSetTextureFile` finds it.</summary>
    /// <param name="assets">Where an unresolved material is reported.</param>
    /// <param name="material">The name under `materials/`, such as `vgui/hud/8x800corner1`.</param>
    /// <param name="pak">The loaded map's pakfile — on the engine's search path like any other — or an empty one.</param>
    /// <param name="archives">The install.</param>
    /// <param name="maximumTextureSize">The decode cap.</param>
    /// <returns>The texture, or null when the material does not resolve.</returns>
    /// <remarks>A name of <see cref="Hud.VguiMaterials.FrameName"/>'s is that frame of the material's texture (B1326).</remarks>
    public static MapTexture? ResolveVguiMaterial(ILogger assets, string material, PakFile pak, GameArchives archives, int maximumTextureSize)
    {
        (material, int frame) = Hud.VguiMaterials.FrameOf(material);
        MapTexture? first = ResolveVguiMaterialWhole(assets, material, pak, archives, maximumTextureSize);

        if (frame == 0 || first is not { } whole)
        {
            return first;
        }

        // ponytail: the file is read and unpacked anew for each of its frames, once each; keep them together if a HUD's first digits stutter.
        return ReadVguiMaterial(material, pak, archives)?.PrimaryTexture is { } texture &&
            DecodePacked(
                assets, archives, pak, TexturePath(texture),
                file => MapTexture.Of(VtfTexture.Read(file, maximumTextureSize, face: 0, frame))) is { } picture
            ? whole with { Image = picture.Image, Width = picture.Width, Height = picture.Height }
            : null;
    }

    /// <summary>A VGUI material as its file says it, laid over its `#base` files; null for none (B1326).</summary>
    /// <param name="material">The name under `materials/`.</param>
    /// <param name="pak">The loaded map's pakfile.</param>
    /// <param name="archives">The install.</param>
    /// <returns>The material.</returns>
    public static VmtMaterial? ReadVguiMaterial(string material, PakFile pak, GameArchives archives)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(pak);
        ArgumentNullException.ThrowIfNull(archives);

        string path = "materials/" + (material.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ? material[..^4] : material) + ".vmt";
        byte[]? Find(string name) => pak.ReadFile(name) ?? archives.Read(name);

        try
        {
            return Find(path) is { } vmt ? VmtMaterial.Load(vmt, Find, path) : null;
        }
        catch (InvalidDataException)
        {
            // `Resolve` reads the same file for its picture, and logs it.
            return null;
        }
    }

    /// <summary>How many frames a texture has; 0 for none, or a file that is no texture.</summary>
    /// <param name="texture">Its name as a material gives it.</param>
    /// <param name="pak">The loaded map's pakfile.</param>
    /// <param name="archives">The install.</param>
    /// <returns>The count.</returns>
    public static int TextureFrames(string texture, PakFile pak, GameArchives archives)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ArgumentNullException.ThrowIfNull(pak);
        ArgumentNullException.ThrowIfNull(archives);

        string path = TexturePath(texture);

        try
        {
            return (pak.ReadFile(path) ?? archives.Read(path)) is { } file ? VtfTexture.Read(file, 1).FrameCount : 0;
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            // Asked while the HUD paints. `Resolve` reads the same file for its picture, and logs it.
            return 0;
        }
    }

    /// <summary>A texture's file by the name a material gives it, which may have the extension already.</summary>
    private static string TexturePath(string texture) =>
        "materials/" + (texture.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase) ? texture[..^4] : texture).Replace('\\', '/') + ".vtf";

    private static MapTexture? ResolveVguiMaterialWhole(ILogger assets, string material, PakFile pak, GameArchives archives, int maximumTextureSize)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(pak);
        ArgumentNullException.ThrowIfNull(archives);

        // Read here and again by `Resolve`, which gives out textures, not values; a VGUI material is resolved once per name.
        VmtMaterial? read = ReadVguiMaterial(material, pak, archives);

        // A `Refract` material names no base texture; it draws blended by its normal map's alpha (refract_dx9_helper.cpp, B998).
        if (read is not null && ReadRefract(assets, material, read, pak, archives, maximumTextureSize) is { } refract)
        {
            TextureTransform bump = MapWater.BumpTransformAt(
                read.Proxies, read.NumericValues(), MaterialProxies.TextureTransformFrom(read.Value("$bumptransform")), seconds: 0d);

            return refract.NormalMap with
            {
                IsTranslucent = true,
                Vgui = new VguiShading(null, null) { Refract = refract, BumpTransform = bump },
            };
        }

        ResolvedMaterial resolved = Resolve(assets, material, pak, archives, maximumTextureSize);

        if (resolved.Texture is not { } texture)
        {
            return null;
        }

        if (read is not null && read.Shader.Equals("UnlitTwoTexture", StringComparison.OrdinalIgnoreCase) && read.SecondTexture is { } second)
        {
            MapTexture? other = LoadPackedTexture(assets, archives, pak, maximumTextureSize, "materials/" + second.Replace('\\', '/') + ".vtf");

            return texture with { Vgui = new VguiShading(null, null) { SecondTexture = other } };
        }

        // A `$detail` or `$distancealpha` material — the HUD's backgrounds — carries how it combines and its shape, edge,
        // outline and glow.
        return read is not null && VguiShading.Read(read, resolved.Detail?.Texture) is { } shading
            ? texture with { Vgui = shading }
            : texture;
    }

    internal static ResolvedMaterial Resolve(
        ILogger assets,
        string materialName,
        PakFile pak,
        GameArchives archives,
        int maximumTextureSize,
        bool report = true,

        // **Concurrent, because the brushwork resolve is a `Parallel.For`** — several materials
        // decode at once and they share this table by design. An ordinary Dictionary written from
        // several threads corrupts silently, and the symptom would be a map whose textures differ
        // between runs.
        ConcurrentDictionary<string, IReadOnlyList<MapTexture>>? animatedDetails = null,

        // **Only the model path draws a `Refract` slot** (B506); every other caller keeps what it had.
        bool model = false,

        // **One load's texture files and decodes, shared by every material that names them** (finding 80).
        TextureFiles? textures = null)
    {
        byte[]? Find(string path) => FindFor(path, laterFrame: false);

        byte[]? ReadNow(string path, bool laterFrame)
        {
            byte[]? found = pak.ReadFile(path) ?? ReadGameFile(archives, path);

            if (found is not null && TextureReads is { } tally && path.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase))
            {
                tally.Record(path, found.Length, laterFrame);
            }

            return found;
        }

        // One frame of a texture's file, null where there is no such file or frame. Through the load's table when there is
        // one, which leaves the pixels in the file until the device takes them (B968); a lone resolve holds its own.
        VtfTexture? Decoded(string path, int frame)
        {
            if (textures is null)
            {
                return FindFor(path, laterFrame: frame > 0) is { } own ? VtfTexture.Read(own, maximumTextureSize, face: 0, frame) : null;
            }

            IReadOnlyList<VtfTexture>? frames = textures.Frames(path, FramesOf);

            return frames is not null && frame < frames.Count ? frames[frame] : null;
        }

        // Its header, which is all a load decides by; a file of the map's own is unpacked whole either way.
        FileHead? HeadOf(string path)
        {
            try
            {
                FileHead? found = pak.ReadFile(path) is { } packed
                    ? FileHead.Whole(packed)
                    : archives.ReadHead(path, VtfTexture.HeadBytes);

                if (found is { } head && TextureReads is { } tally)
                {
                    // What was read, which is not the file: the upload reads that.
                    tally.Record(path, head.Bytes.Length, laterFrame: false);
                }

                return found;
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                assets.LogWarning(failure, "reading {Path}", path);

                return null;
            }
        }

        IReadOnlyList<VtfTexture>? FramesOf(string path)
        {
            if (HeadOf(path) is not { } file)
            {
                return null;
            }

            IReadOnlyList<VtfTexture> frames = VtfTexture.Frames(file, maximumTextureSize, Again(path, pak, archives));

            if (frames.Count < frames[0].FrameCount)
            {
                assets.LogWarning("{Path} holds {Count} of the {Claimed} frames its header claims", path, frames.Count, frames[0].FrameCount);
            }

            return frames;
        }

        IReadOnlyList<VtfTexture>? CubeOf(string path) =>
            HeadOf(path) is { } file ? VtfTexture.Faces(file, maximumTextureSize, Again(path, pak, archives)) : null;

        byte[]? FindFor(string path, bool laterFrame)
        {
            try
            {
                return ReadNow(path, laterFrame);
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                // **Reported rather than swallowed.** An unreadable archive entry is a defect in
                // this reader until shown otherwise; the engine opens all of these.
                assets.LogWarning(failure, "reading {Path}", path);

                return null;
            }
        }

        // **A texdata name may already carry `.vmt`, and appending a second one asks for a path that
        // cannot exist.** `cp_fulgur` stores `water/water_well_beneath.vmt`, so the lookup below
        // would ask an archive for `materials/water/water_well_beneath.vmt.vmt` — no archive
        // contains that, whatever the engine does internally. The bug is in the path this builds and
        // needs no appeal to Valve to see.
        //
        // **The engine additionally NORMALISES such a name rather than erroring**, which is a
        // separate fact and is measured rather than read: `IMaterialSystem::FindMaterial`'s comment
        // says the name is *"a full path to the vmt file ... without a file extension"* and the
        // SDK's tools pass the texdata string straight through (`utilmatlib.cpp:75`), so the header
        // suggests the map is malformed. It is not — the owner, on this map: *"the real tf2 doesnt
        // show the purple and black texture anywhere on this map, its not a new map"*. The material
        // system is closed, so the running game is the only source that could settle that half.
        string name = materialName.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)
            ? materialName[..^4]
            : materialName;

        if (Find("materials/" + name + ".vmt") is not { } vmt)
        {
            // **Silent only when the caller is guessing.** A model's material can be reached by
            // several candidate paths and all but one are expected to miss; reporting each would
            // bury the real failures, which the caller logs once it has run out of candidates.
            if (report)
            {
                assets.LogWarning("material materials/{Material}.vmt was not found", materialName);
            }

            return default;
        }

        VmtMaterial material;

        try
        {
            material = VmtMaterial.Load(vmt, Find, "materials/" + name + ".vmt");
        }
        catch (InvalidDataException failure)
        {
            assets.LogWarning(failure, "parsing materials/{Material}.vmt", materialName);

            return default;
        }

        // **PrimaryTexture, not BaseTexture**, because a material need not have a base one. TF2's
        // eyes use EyeRefract, which names an iris, a cornea and an occlusion map and no
        // $basetexture at all - so asking for the base drew the missing-texture chequer on every
        // player's eyes while the material itself resolved perfectly (B62).
        MapTexture? first = ResolveRefract() ?? Decode(
            material.PrimaryTexture, material.IsAlphaTested, material.IsAdditive) ?? StandardBase();

        // **Two shaders reach this slot and they combine differently.** A WorldVertexTransition
        // names $basetexture2 and MIXES by vertex alpha; UnLitTwoTexture names $texture2 and
        // MULTIPLIES. Both are "the material's second texture", so they share the slot, and the
        // material carries which operation to use — a capture point's beam is stripes times a
        // colour, and mixed by alpha instead it is whichever the vertices happen to ask for.
        MapTexture? second = Decode(
            material.Value("$basetexture2") ?? material.SecondTexture,
            material.IsAlphaTested,
            material.IsAdditive);

        // **The material's blend is the base texture's question, never the second's** (B714): `EvaluateBlendRequirements`
        // asks `TextureIsTranslucent( BASETEXTURE, true )` alone, so the second slot carries the base's answer.
        // **No base, no second base** on the lightmapped shaders: `hasBaseTexture2 = hasBaseTexture && …`
        // (`lightmappedgeneric_dx9_helper.cpp:308`), so a WorldVertexTransition with no `$basetexture` blends nothing in.
        if (material.PrimaryTexture is null &&
            (material.Shader.StartsWith("LightmappedGeneric", StringComparison.OrdinalIgnoreCase) ||
             material.Shader.StartsWith("WorldVertexTransition", StringComparison.OrdinalIgnoreCase)))
        {
            second = null;
        }

        if (second is { } other)
        {
            second = other with { IsTranslucent = first?.IsTranslucent ?? material.IsTranslucentOver(textureHasAlpha: false) };
        }

        // **The parameters carried out alongside the textures**, so the caller can report what
        // the map asked for rather than only what failed. Gathered here because this is the one
        // place the parsed VMT exists; the census itself runs on the single-threaded side.
        // **The cloak pass rides on the model path's slot** — only a model draws one (`MATERIAL_VAR_MODEL` is set by
        // `InitParamsCloakBlendedPass`), and every player, weapon and cosmetic material declares it.
        if (model && first is { } colour && CloakPass.Read(material) is { } cloak)
        {
            first = colour with { Cloak = cloak };
        }

        // **The face shaders** (B725): only on a model's path, which is the only one with eyeballs and a mouth. A Teeth
        // material with a `$bumpmap` draws `teeth_bump`, lit per pixel (`teeth.cpp:88`).
        if (model && first is { } face && EyeMaterial.ShaderOf(material.Shader) is { } eyeShader)
        {
            first = face with { Eye = ResolveEye(eyeShader) };
        }

        return new ResolvedMaterial(
            first,
            second,
            ResolveDetail(),
            ResolveBump(),
            material.Proxies,
            material.Keys,
            material.Shader,
            ResolveCubemap(),
            ResolveLocalReflection(),
            ResolvePhong(),
            ResolveLightWarp(),
            ResolveSelfIllumMask(),
            ResolvePhongExponentMap(),

            // **Only for a material that runs a proxy**, because nothing else reads them and a
            // dictionary per material across a whole map is a real cost for a table nobody opens.
            material.Proxies.Count > 0 ? material.NumericValues() : null,
            ResolveAnimationFrames(),
            AnimatedFile("$detail", material.Detail),
            ResolveWater(),
            ResolveBlendModulation(),
            MaterialSwitches.MarksOf(material.MarksModelBumpMappedUnder),
            ResolveBump2(),

            // The sheen pass and the frame-buffer shaders, which a water target skips a model for (B711). On the material,
            // not its texture: a Core or Portal material is flagged exactly when it names no `$basetexture`.
            NeedsFrameBuffer: model && FrameBufferUse.Needs(material));

        // `hasBump2 = hasBump && params[info.m_nBumpmap2]->IsTexture()` (`lightmappedgeneric_dx9_helper.cpp:310`), on
        // the lightmapped shaders alone: the one VertexLitGeneric material that names a `$bumpmap2` has it read by nothing.
        MapTexture? ResolveBump2()
        {
            if (!Lightmapped() || material.BumpMap is null || material.BumpMap2 is not { } name)
            {
                return null;
            }

            return MapTexture.Of(Load(name, "second bump map"));
        }

        // The cornea is a normal and read raw; the occlusion map and Eyes' iris through the sRGB curve
        // (`eye_refract_helper.cpp:92-95`, `:216-218`; `eyes_dx8_dx9_helper.cpp:379-380`).
        EyeMaterial ResolveEye(EyeShader shader)
        {
            MapTexture? Named(string key, string what) =>
                material.Value(key) is { } name ? MapTexture.Of(Load(name, what)) : null;

            return EyeMaterial.Read(
                material,
                shader,
                shader == EyeShader.EyeRefract ? Named("$corneatexture", "cornea texture") : null,
                shader == EyeShader.EyeRefract ? Named("$ambientoccltexture", "eye occlusion texture") : null,
                shader == EyeShader.Eyes ? Named("$iris", "iris") : null,
                shader == EyeShader.Teeth && material.BumpMap is { } bump ? MapTexture.Of(Load(bump, "teeth bump map")) : null);
        }

        MapTexture? ResolveBlendModulation()
        {
            // `LoadTexture( info.m_nBlendModulateTexture )` whenever it is defined
            // (`lightmappedgeneric_dx9_helper.cpp:231-235`); whether the shader then reads it is the renderer's
            // question (`BlendModulation.Applies`).
            if (material.BlendModulateTexture is not { } name)
            {
                return null;
            }

            VtfTexture decoded = Load(name, "blend modulation texture");

            return MapTexture.Of(decoded);
        }

        // **A `Refract` material names no colour: it warps the frame through its normal map** (B506). The slot is
        // that normal map, translucent — `InitParamsRefract_DX9` sets MATERIAL_VAR_TRANSLUCENT on every one
        // (`refract_dx9_helper.cpp:22`) — carrying the parameters the model draw binds. A combination the port does
        // not draw ($envmap, $basetexture) returns null and keeps the old path. Only `$model` ones: the world's
        // brush pass has no refract draw, and a brush-drawn Refract would otherwise paint its normal map.
        MapTexture? ResolveRefract()
        {
            if (!model || !material.Shader.Equals("Refract", StringComparison.OrdinalIgnoreCase) ||
                material.Value("$model") is not { } isModel || isModel.Trim() is "0" or "")
            {
                return null;
            }

            VtfTexture normal = Load(material.Value("$normalmap") ?? DefaultRefractNormalMap, "refract normal map");
            MapTexture? tint = material.Value("$refracttinttexture") is { } tinted
                ? MapTexture.Of(Load(tinted, "refract tint texture"))
                : null;

            return RefractMaterial.Read(material, MapTexture.Of(normal), tint) is { } refract
                ? MapTexture.Of(normal) with { IsTranslucent = normal.HasAlpha || !material.IsAdditive, IsAdditive = material.IsAdditive, Refract = refract }
                : null;
        }

        MapWater? ResolveWater()
        {
            // **`Water` and the names its fallback chain answers to** (water.cpp: Water → Water_DX9_HDR → Water_DX90).
            if (!material.Shader.StartsWith("Water", StringComparison.OrdinalIgnoreCase) ||
                material.Shader.StartsWith("WaterCheap", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string normal = material.Value("$normalmap") ?? MapWater.DefaultNormalMap;
            VtfTexture decoded = Load(normal, "water normal map");

            // Every frame: an AnimatedTexture on $normalmap picks one per bind (water.cpp binds NORMALMAP at BUMPFRAME).
            List<MapTexture> normalFrames = [MapTexture.Of(decoded)];

            for (int frame = 1; frame < decoded.FrameCount && LoadFrame(normal, frame) is { } next; frame++)
            {
                normalFrames.Add(MapTexture.Of(next));
            }

            return MapWater.From(material, normalFrames);
        }

        // The path an `AnimatedTexture` on this variable plays, its frames in the shared table; null for a still texture.
        string? AnimatedFile(string variable, string? named)
        {
            // **Keyed by texture PATH, and that is the whole design** (B342). 6,735 shipped
            // materials animate `$detail`, and they nearly all animate ONE file — 121 frames of
            // `effects/tiledfire/fireLayeredSlowTiled512.vtf`. Decoding that per material is
            // thousands of decodes of the same bytes; the engine loads it once and every material
            // points at the same `ITexture`. So the material carries the KEY and the frames live
            // in one table.
            if (animatedDetails is null || named is not { } detail)
            {
                return null;
            }

            bool animates = false;

            foreach (MaterialProxy proxy in material.Proxies)
            {
                if (proxy.Name.Equals("AnimatedTexture", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        proxy.Argument("animatedTextureVar"),
                        variable,
                        StringComparison.OrdinalIgnoreCase))
                {
                    animates = true;
                    break;
                }
            }

            if (!animates)
            {
                return null;
            }

            if (animatedDetails.TryGetValue(detail, out IReadOnlyList<MapTexture>? already))
            {
                // **Already decoded, so this material costs nothing** — which is the point, and is
                // measurable: without the table the same file is read once per material.
                return already.Count > 1 ? detail : null;
            }

            if (LoadFrame(detail, 0) is not { } probe || probe.FrameCount <= 1)
            {
                return null;
            }

            List<MapTexture> frames = [];

            for (int frame = 0; frame < probe.FrameCount; frame++)
            {
                // Stryker disable once : a mutant that empties the guard body leaves 'decoded'
                // unassigned (CS0165), and Safe Mode then drops every mutation in this method —
                // B410.
                if (LoadFrame(detail, frame) is not { } decoded)
                {
                    break;
                }

                frames.Add(MapTexture.Of(decoded));
            }

            if (frames.Count <= 1)
            {
                return null;
            }

            // **`TryAdd`, and losing the race is fine**: two threads decoding the same file produce
            // the same frames, so whichever lands first is as good as the other. Locking to make
            // one of them wait would cost more than the occasional duplicate decode.
            _ = animatedDetails.TryAdd(detail, frames);

            return detail;
        }

        IReadOnlyList<MapTexture>? ResolveAnimationFrames()
        {
            // **Only the BASE texture's animation, and only where a proxy asks for it** (B341).
            // 152 of the shipped materials animate `$basetexture` through `$frame`, and those
            // animate unconditionally — nothing gates them, so they are the ones a viewer can
            // actually see moving. The 6,735 that animate `$detail` need the same machinery keyed
            // by texture PATH, because they nearly all animate one file (B338); doing that per
            // material would decode 121 frames thousands of times.
            MaterialProxy? animator = null;

            foreach (MaterialProxy proxy in material.Proxies)
            {
                if (proxy.Name.Equals("AnimatedTexture", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(
                        proxy.Argument("animatedTextureVar"),
                        "$basetexture",
                        StringComparison.OrdinalIgnoreCase))
                {
                    animator = proxy;
                    break;
                }
            }

            // Stryker disable once : a mutant that empties the guard body leaves 'texture'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (animator is null || material.BaseTexture is not { } texture)
            {
                return null;
            }

            if (LoadFrame(texture, 0) is not { } probe || probe.FrameCount <= 1)
            {
                // **A material can animate a still texture and 292 of them do** — the proxy is
                // written once and applied to a whole family. The engine refuses it at bind
                // (`if ( numFrames <= 0 )`) and one frame needs no animating, so this is a
                // legitimate no-op rather than a fault to report.
                return null;
            }

            List<MapTexture> frames = [];

            for (int frame = 0; frame < probe.FrameCount; frame++)
            {
                // Stryker disable once : a mutant that empties the guard body leaves 'decoded'
                // unassigned (CS0165), and Safe Mode then drops every mutation in this method —
                // B410.
                if (LoadFrame(texture, frame) is not { } decoded)
                {
                    break;
                }

                frames.Add(MapTexture.Of(decoded));
            }

            return frames.Count > 1 ? frames : null;
        }

        MapTexture? ResolvePhongExponentMap()
        {
            // **Only where the material has phong**, which is the engine's own gate: the sampler is
            // bound `if ( bHasSpecularExponentTexture && bHasPhong )` and otherwise takes
            // `TEXTURE_WHITE` (`skin_dx9_helper.cpp:560-567`). A material naming an exponent texture
            // with no `$phong`, or a `$phong` the skin shader refuses (`DrawsPhong`, B720), reaches no shader that samples it.
            if (!DrawsPhong() || material.PhongExponentTexture is not { } name)
            {
                return null;
            }

            // **Five of the 1,862 materials that name one set it to the literal `"1"`**, which is not a path and never
            // loads: a fact about TF2's own data. The engine then binds the error texture as the exponent map, and so
            // does `Load` (B714).
            return MapTexture.Of(Load(name, "phong exponent texture"));
        }

        MapTexture? ResolveSelfIllumMask()
        {
            // **Only where the material actually lights itself**, which is the engine's own gate:
            //
            //   bool bHasSelfIllumMask = IS_FLAG_SET( MATERIAL_VAR_SELFILLUM ) &&
            //       (info.m_nSelfIllumMask != -1) && params[info.m_nSelfIllumMask]->IsDefined();
            //
            // `vertexlitgeneric_dx9_helper.cpp:289`. A mask on a material with no `$selfillum` is
            // inert in TF2 and is inert here, so resolving it would load a texture nothing samples.
            if (!material.IsSelfIlluminated || material.SelfIllumMask is not { } name)
            {
                return null;
            }

            VtfTexture decoded = Load(name, "self-illumination mask");

            return MapTexture.Of(decoded);
        }

        MapPhong? ResolvePhong()
        {
            // **A boolean, not a texture**, so there is nothing to fail to load: a material either
            // asks for a highlight or does not. Everything else has a declared default, and two of
            // those defaults matter — the exponent is 5 (broad) and the boost is 1.
            //
            // **And only where the skin shader draws it** (B720): a VertexLitGeneric `$phong` with no light warp, no
            // `$basemapalphaphongmask 1` and no bump map is not one `WantsSkinShader` takes (`:38-59`), so every draw is
            // `DrawVertexLitGeneric_DX9_Internal` (`:1515`), which has no phong and no rim.
            if (!DrawsPhong())
            {
                return null;
            }

            return new MapPhong(
                material.PhongExponent,
                material.PhongBoost,
                material.PhongFresnelRanges,

                // White where there is none (`skin_dx9_helper.cpp:869-873`), unless `TintFromAlbedo` beside it says it is the
                // albedo's.
                material.PhongTint ?? (1f, 1f, 1f),
                material.UsesBaseMapAlphaAsPhongMask,

                // **Only reachable through phong**, which is the engine's dispatch: the rim lives in
                // the Skin shader and VertexLitGeneric routes there on $phong alone. A material with
                // $rimlight and no $phong gets neither, so it is resolved inside this branch.
                material.HasRimLight
                    ? new MapRimLight(
                        material.RimLightExponent,
                        material.RimLightBoost,
                        material.RimMaskControl)
                    : null,
                material.PhongExponentFromTexture,
                material.PhongExponentFactor,
                material.PhongTintFromAlbedo);
        }

        MapEnvmapShading? ResolveLocalReflection()
        {
            // **On a MODEL the literal `env_cubemap` is the request, not a compile leftover**, and
            // the two shaders are where that splits. LightmappedGeneric throws it away outright —
            // "env_cubemap used on world geometry without rebuilding map. . ignoring",
            // lightmappedgeneric_dx9_helper.cpp:83 — so a brush face reflects only what vbsp
            // patched in. VertexLitGeneric carries no such rejection and calls
            // LoadCubeMap( info.m_nEnvmap ) on whatever the material says, where `env_cubemap`
            // resolves to the cubemap the engine has bound as local (BindLocalCubemap,
            // imaterialsystem.h:1200).
            //
            // So this half is the model's, and it carries only the SHADING. Which cube depends on
            // where the model stands and is chosen per draw; see WorldRenderer.DrawModel.
            //
            // vbsp does patch a brush face's material rather than leaving the literal, so a
            // brushwork material reaching here with `env_cubemap` means an unrebuilt map — the
            // exact case the engine warns about. Shading it anyway is closer to the engine than
            // dropping it, because the engine only drops it for the LightmappedGeneric shader.
            //
            // **Unless the params pass undefined it at the default settings** (B720): a skin material runs the generic one
            // too, unless `$basemapalphaphongmask 1` (`SkinParamsRan`), and `InitSkin_DX9` then loads no cube.
            if (material.WantsMapCubemap && !EnvmapUndefined(bumpMapOn: true, phongOn: true) && !DrawsNoEnvmap())
            {
                return Shading();
            }

            // **A mask may light a surface that reflects nothing** (B1255): `SELFILLUM_ENVMAPMASK_ALPHA` asks for the mask alone
            // (`vertexlitgeneric_dx9_helper.cpp:812`). A cube the material names itself comes with its own shading, which goes first.
            return LitByItsMask() ? Shading() with { MaskAlone = true } : null;
        }

        // `GetFloatValue() != 0.0` on a parameter VertexLitGeneric declares (`vertexlitgeneric_dx9.cpp:39`, `:191`) and UnlitGeneric, which runs
        // the same helper, has as -1 (`unlitgeneric_dx9.cpp:122`).
        bool LitByItsMask() =>
            VertexLitGeneric() && EnvMapMaskSampled(phongOn: true) && material.Number("$selfillum_envmapmask_alpha", 0f) != 0f;

        // **LightmappedGeneric_Decal has no envmap** (B720 part 5 review): it declares no parameter of its own
        // (`lightmappedgeneric_decal.cpp:21-22`), so `$envmap` is no shader param, and `DrawDecal` binds the base and the
        // bumped lightmap only (`:99-114`). A `$envmap` in its VMT reflects nothing.
        bool DrawsNoEnvmap() => material.Shader.Equals("LightmappedGeneric_Decal", StringComparison.OrdinalIgnoreCase);

        MapEnvmapShading Shading() =>
            new(
                // In the space the shader sends it: gamma-to-linear on VertexLitGeneric off the skin shader (B521, B720).
                ModelMaterialShading.EnvMapTint(material.Shader, material.UsesSkinShader, material.EnvMapTint),

                // **The skin shader has neither** (`skin_ps20b.fxc:237-241`: mask, Fresnel, cube and tint, nothing after),
                // so a `$phong` material's `$envmapcontrast` and `$envmapsaturation` are read by no one.
                //
                // **And a lightmapped material with a `$blendmodulatetexture` has neither** (B514): `FANCY_BLENDING`
                // compiles the block out (`BlendModulation.EnvMapShaping`).
                Shaping().Contrast,
                Shaping().Saturation,
                ModelShader() ? GenericMask(bumpMapOn: true, phongOn: true).BaseAlpha : BaseAlphaMasksEnvmap(),
                Fresnel(),
                ModelShader() ? GenericMask(bumpMapOn: true, phongOn: true).NormalMapAlpha : material.UsesNormalMapAlphaAsEnvMapMask,
                material.SkinEnvMapMask,
                material.EnvMapFresnel,
                GenericReflection(bumpMapOn: true, phongOn: false),
                GenericReflection(bumpMapOn: false, phongOn: true),
                GenericReflection(bumpMapOn: false, phongOn: false),
                UndefinedWithoutSpecular: SpecularOffUndefines(phongOn: true),
                MaskTexture: ResolveEnvMapMask(),
                MaskedByMaskTexture: EnvMapMaskSampled(phongOn: true),
                // *Interpolated* beside a `$basetexture2`, whose sampling needs the second set: the mask then reads the base's
                // coordinate, exact while neither `$basetexturetransform` nor `$envmapmasktransform` moves it (0 shipped do).
                MaskAtItsOwnCoordinate: Lightmapped() && EnvMapMaskSampled(phongOn: true) && material.Value("$basetexture2") is null,

                SelfIllumFromMaskAlpha: LitByItsMask(),

                // A skin material's other settings are its generic reflections above; any other model material's are these.
                UndefinedBySwitches: material.SkinEnvMapMask is null ? MaterialSwitches.MarksOf(EnvmapUndefined) : 0,
                LightmappedNormalMapAlpha: Lightmapped() && material.UsesNormalMapAlphaAsEnvMapMask);

        // **`mat_specular 0` undefines `$envmap` in two params passes, each only beside a defined `$basetexture`** (B720 part 5):
        // the generic VertexLitGeneric one (`vertexlitgeneric_dx9_helper.cpp:214-218`), which UnlitGeneric runs too
        // (`unlitgeneric_dx9.cpp:166`), and the lightmapped one (`lightmappedgeneric_dx9_helper.cpp:166-170`), which
        // WorldVertexTransition runs (`worldvertextransition.cpp:135`). TF2's `stdshader_dx9.dll` tests the config bit
        // (+0x34, bit 7, `MATSYS_VIDCFG_FLAGS_DISABLE_SPECULAR`) at those two places alone (0x180054994, 0x18002feca).
        // `InitParamsSkin_DX9` and every other shader's pass test nothing, so their envmap stands (LightmappedGeneric_Decal
        // has none to keep, `DrawsNoEnvmap`).
        bool SpecularOffUndefines(bool phongOn)
        {
            if (material.Value("$basetexture") is null)
            {
                return false;
            }

            if (ModelShader())
            {
                return !SkinParamsRan(phongOn);
            }

            return Lightmapped();
        }

        // **Whether a setting's draw samples `$envmapmask`** (B720 part 5). `InitVertexLitGeneric_DX9` loads it (`:349-352`) and
        // `InitSkin_DX9` does not, so the generic init must have run: no `$phong`, or a `$basemapalphaphongmask 1` one the
        // generic params pass cleared under `mat_phong 0` (`:105-109`); any other `$phong` survives the params pass (it sees
        // no texture) and takes the skin init. The generic params pass undefines the mask beside a bump map (`:204-206`) or a
        // kept `$normalmapalphaenvmapmask` (`:190-193`, kept only with a bump map or a warp, `:174-188`), and only the
        // non-bump shader samples it (`ENVMAPMASK`, `:816`), which a warp forgoes (`:611`). UnlitGeneric declares no
        // bump map, warp or `$phong` (`unlitgeneric_dx9.cpp:103`). None of it depends on `mat_bumpmap`.
        bool EnvMapMaskSampled(bool phongOn)
        {
            if (material.Value("$envmapmask") is null)
            {
                return false;
            }

            // The lightmapped pass undefines it beside a bump map (`lightmappedgeneric_dx9_helper.cpp:149-152`) and the
            // draw samples it otherwise (`:269-272`, `:498-501`); no switch reaches it.
            if (Lightmapped())
            {
                return material.Value("$bumpmap") is null;
            }

            if (!ModelShader())
            {
                return false;
            }

            if (!VertexLitGeneric())
            {
                return true;
            }

            bool genericInit = !material.HasPhong || (!phongOn && material.BaseMapAlphaPhongMaskIsOne);

            return genericInit && material.Value("$bumpmap") is null && material.LightWarpTexture is null;
        }

        // `$envmapmaskframe` is not read: frame 0 (the census counts it).
        MapTexture? ResolveEnvMapMask() =>
            (EnvMapMaskSampled(phongOn: true) || EnvMapMaskSampled(phongOn: false)) && material.Value("$envmapmask") is { } name
                ? MapTexture.Of(Load(name, "envmap mask"))
                : null;

        // **What `mat_phong 0` or `mat_bumpmap 0` draws instead of the skin shader** (B720): the generic path's tint,
        // contrast and saturation, and its black base for an envmap with no `$basetexture`, per setting, because TF2
        // re-runs `InitParams` on a change of either (`materialsystem.dll` `FUN_180018fd0` → `FUN_18001b050`) and which
        // init ran and what it undefined depend on both (see `MapEnvmapShading`). The skin init initialises neither
        // envmap float, and the shader system zero-fills an undefined float (`FUN_18004fd60`, case 7).
        MapGenericReflection? GenericReflection(bool bumpMapOn, bool phongOn)
        {
            if (material.SkinEnvMapMask is null || EnvmapUndefined(bumpMapOn, phongOn))
            {
                return null;
            }

            (bool baseAlpha, bool normalMapAlpha) = GenericMask(bumpMapOn, phongOn);

            return new MapGenericReflection(
                ModelMaterialShading.EnvMapTint(material.Shader, phong: false, material.EnvMapTint),
                material.EnvMapContrast,
                GenericSaturation(phongOn),
                BlackBase: material.Value("$basetexture") is null,
                baseAlpha,
                normalMapAlpha,
                SpecularOffUndefines(phongOn),
                EnvMapMaskSampled(phongOn));
        }

        bool VertexLitGeneric() => material.Shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase);

        bool ModelShader() => VertexLitGeneric() || material.Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase);

        // **The generic draw's reflection mask at a setting** (B720 review): what the flags are after that setting's params
        // pass, init and snapshot, and which shader then reads them. UnlitGeneric has no bump map or warp parameter
        // (`unlitgeneric_dx9.cpp:103`, and declares no `LIGHTWARPTEXTURE`).
        //
        // - The generic params pass keeps `$normalmapalphaenvmapmask` only with a tangent space, a bump map under
        //   `mat_bumpmap 1` or a warp (`vertexlitgeneric_dx9_helper.cpp:174-188`); kept, it clears `$basealphaenvmapmask`
        //   (`:190-195`), which no base clears too (`:162-166`), with `$selfillum` (and UnlitGeneric clears `$selfillum`
        //   always, `:141-148`). The skin params pass keeps the normal-map flag for any `$phong` and clears the base-alpha
        //   flag only with no base (`skin_dx9_helper.cpp:73-97`), and leaves `$selfillum` alone.
        // - Both inits clear the base-alpha flag over a base with no alpha flags (`:292-303`, `skin_dx9_helper.cpp:149-160`)
        //   and keep `$selfillum` under `$selfillumfresnel`.
        // - The snapshot clears the normal-map flag under `$selfillumfresnel` with no detail (`:465-467`, `:489-493`).
        // - A loaded bump map or a warp draws the bump shader (`:611`, `:692`), whose only mask is the normal map's alpha
        //   (`:717`), which reads 1 from the flat map without a loaded bump map; otherwise the non-bump shader, whose mask
        //   here is `BASEALPHAENVMAPMASK` (`:817`; `vertexlit_and_unlit_generic_ps2x.fxc:339-342`).
        (bool BaseAlpha, bool NormalMapAlpha) GenericMask(bool bumpMapOn, bool phongOn)
        {
            bool bumpDefined = VertexLitGeneric() && material.Value("$bumpmap") is not null;
            bool warp = VertexLitGeneric() && material.LightWarpTexture is not null;
            bool baseDefined = material.Value("$basetexture") is not null;
            bool skinParams = SkinParamsRan(phongOn);

            bool normalMapAlpha = material.UsesNormalMapAlphaAsEnvMapMask && (skinParams || (bumpDefined && bumpMapOn) || warp);
            bool baseAlpha = material.HasBaseAlphaEnvMapMaskFlag && baseDefined && (skinParams || !normalMapAlpha);
            bool selfIllum = material.IsSelfIlluminated && VertexLitGeneric() && (skinParams || baseDefined);

            if (selfIllum && material.HasSelfIllumFresnel && material.Detail is null)
            {
                normalMapAlpha = false;
            }

            bool bumpLoaded = bumpDefined && bumpMapOn;
            bool bumpShader = bumpLoaded || warp;

            return (baseAlpha && !bumpShader && BaseHasAlpha(), normalMapAlpha && bumpLoaded);
        }

        // A base that does not load is the error texture, whose flags carry alpha (B713).
        bool BaseHasAlpha() =>
            material.Value("$basetexture") is { } name && (LoadFrame(name, 0) ?? VtfTexture.Error()).HasAlpha;

        float GenericSaturation(bool phongOn) =>
            SkinParamsRan(phongOn) && material.Value("$envmapsaturation") is null ? 0f : material.EnvMapSaturation;

        // **Which params pass ran** (B720 remainder). `InitParamsVertexLitGeneric_DX9` asks `WantsSkinShader` (`:105`)
        // before any texture is loaded, every reload included (`FUN_18001b050` uncaches without keeping the vars,
        // `FUN_18000a600`), so a warp or bump map is still a string there and `IsTexture()` is false
        // (`imaterialvar.h:143-146`); only `$basemapalphaphongmask 1` (`:38-59`) routes `$phong` to `InitParamsSkin_DX9`,
        // and only while `mat_phong` is on (`:105-116`).
        bool SkinParamsRan(bool phongOn) =>
            phongOn &&
            material.HasPhong &&
            material.BaseMapAlphaPhongMaskIsOne &&
            material.Shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase);

        // `$envmap` after the params pass at a setting: the generic one's undefinitions (`GenericInitUndefinesEnvmap`),
        // which the skin one does not make. VertexLitGeneric only: UnlitGeneric runs the same pass
        // (`unlitgeneric_dx9.cpp:166`) with no bump map parameter (`:103`), and both undefinitions need one (`:197-198`, `:204`).
        // `mat_specular 0`'s undefinition (`:214-218`) is `SpecularOffUndefines`, applied at the bind.
        bool EnvmapUndefined(bool bumpMapOn, bool phongOn) =>
            VertexLitGeneric() &&
            !SkinParamsRan(phongOn) &&
            GenericInitUndefinesEnvmap(bumpMapOn);

        float Fresnel()
        {
            // **The shader decides, and the two disagree.** LightmappedGeneric computes Schlick and
            // remaps it by $fresnelreflection, which defaults to 1 — "1.0 == mirror, 0.0 == water" —
            // so the term is a constant unless the material asks otherwise. VertexLitGeneric's
            // envmap block has no Fresnel of any kind, so a model reflects at full strength whatever
            // its VMT says; forcing 1 here is what says so, rather than trusting a key nothing reads.
            //
            // Decided by the shader NAME rather than by whether the material came from the map or a
            // model, because that is what the engine dispatches on. A brush face painted with a
            // VertexLitGeneric material gets the model's rule, which is right.
            return Lightmapped() ? material.FresnelReflection : 1f;
        }

        bool Lightmapped() =>
            material.Shader.StartsWith("LightmappedGeneric", StringComparison.OrdinalIgnoreCase) ||
            material.Shader.StartsWith("WorldVertexTransition", StringComparison.OrdinalIgnoreCase);

        (float Contrast, float Saturation) Shaping()
        {
            if (material.SkinEnvMapMask is not null)
            {
                return (0f, 1f);
            }

            // The arrangement of registers and constants is LightmappedGeneric's; a model's shader reads its VMT's pair.
            return Lightmapped()
                ? BlendModulation.EnvMapShaping(
                    material.BlendModulateTexture is not null,
                    material.EnvMapContrast,
                    material.EnvMapSaturation,
                    material.FresnelReflection,
                    material.IsSelfIlluminated && material.SelfIllumTint != (1f, 1f, 1f))
                : (material.EnvMapContrast, material.EnvMapSaturation);
        }

        MapCubemap? ResolveCubemap()
        {
            // **A compiled map names a concrete texture here, never `env_cubemap`.** vbsp rewrites
            // the key at compile time for every brush face it binds; a material still carrying the
            // literal was never patched — which on this map is every static prop's material,
            // because Cubemap_CreateTexInfo works on texinfo and a prop has none. Those go to
            // ResolveLocalReflection above and are bound per draw.
            // A vertex-lit material whose params pass undefines the envmap at the default settings loads no cube (B720).
            if (material.EnvMap is not { } name || material.WantsMapCubemap || EnvmapUndefined(bumpMapOn: true, phongOn: true) ||
                DrawsNoEnvmap())
            {
                return null;
            }

            string bare = name.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)
                ? name[..^4]
                : name;

            // Stryker disable once : a mutant that empties the guard body leaves 'file'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            // The HDR bake first, as TF2 loads it at its default HDR level (CubemapFile).
            try
            {
                if (CubemapFile.Find(
                    bare,
                    path => textures is null ? CubeOf(path) : textures.Cube(path, CubeOf),
                    textures?.Hdr ?? Content.Bsp.BspHdr.Enabled) is not { } faces)
                {
                    assets.LogWarning(
                        "{Message}",
                        $"cubemap materials/{bare}.vtf, named by materials/{materialName}.vmt, was not found, nor its .hdr bake");

                    return null;
                }

                return new MapCubemap([.. faces.Select(MapTexture.Of)], Shading());
            }
            catch (InvalidDataException failure)
            {
                // **The surface survives this.** A cubemap that will not decode costs the material
                // its shine and nothing else; it must never take the base texture with it.
                assets.LogWarning(failure, "cubemap for materials/{Material}.vmt", materialName);

                return null;
            }
            catch (ArgumentOutOfRangeException failure)
            {
                // A VTF that declares the envmap flag and holds fewer than seven faces. Reported
                // rather than swallowed: it means either a malformed file or a wrong face count,
                // and both are worth seeing.
                assets.LogWarning(failure, "cubemap for materials/{Material}.vmt", materialName);

                return null;
            }
        }

        MapTexture? ResolveLightWarp()
        {
            // **A ramp, not a picture.** One row of texels indexed by the diffuse term, so it is
            // loaded like any other texture and sampled with a CLAMP sampler — wrapping it would
            // send a surface at the very edge of the ramp back to the other end of the curve.
            if (material.LightWarpTexture is not { } name)
            {
                return null;
            }

            return MapTexture.Of(Load(name, "light warp"));
        }

        MapBump? ResolveBump()
        {
            if (material.BumpMap is not { } name)
            {
                return null;
            }

            VtfTexture decoded = Load(name, "bump map");

            // **The texture's own flag outranks the material's declaration**, the same way it does
            // for a detail texture's blend mode. On cp_process_final the two agree on all 13
            // materials that use one, but the flag is data and $ssbump is a statement about it.
            return new MapBump(
                MapTexture.Of(decoded),
                decoded.IsSelfShadowBump || material.IsSelfShadowingBump,
                AnimatedFile("$bumpmap", name));
        }

        // **A texture a material names and that does not load is the error texture** (B714): `FindTexture` answers it, and
        // the shader still sees its parameter defined — a missing `$detail` details with the chequer, a missing
        // `$bumpmap` bumps by it. Only a later animation frame stays null, which ends that animation's frames.
        // A file that is present but will not decode is this reader's defect (`LoadFrame` names it); the chequer then makes
        // it visible rather than dropping the slot.
        VtfTexture Load(string name, string slot)
        {
            if (LoadFrame(name, 0) is { } loaded)
            {
                return loaded;
            }

            assets.LogWarning(
                "{Message}",
                $"{slot} {name}, named by materials/{materialName}.vmt, did not load; the error texture stands in");

            return VtfTexture.Error();
        }

        VtfTexture? LoadFrame(string name, int frame)
        {
            string bare = name.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)
                ? name[..^4]
                : name;

            try
            {
                return Decoded("materials/" + bare + ".vtf", frame);
            }
            catch (InvalidDataException failure)
            {
                // Reported, never silent: the engine reads every one of these, so anything that
                // will not decode is a defect here until shown otherwise.
                assets.LogWarning(failure, "decoding materials/{Texture}.vtf", bare);

                return null;
            }
        }

        MapDetail? ResolveDetail()
        {
            if (material.Detail is not { } name)
            {
                return null;
            }

            // A detail texture that does not load is the error texture (`Load`, B714).
            VtfTexture decoded = Load(name, "detail texture");

            try
            {
                // **The texture's own flag outranks the material's mode.** Valve's helper forces
                // 10 or 11 when the detail is a self-shadowing bump map, whatever
                // $detailblendmode asked for. Mode 10 needs a bump map we do not have yet, so
                // ssbump detail resolves to 11, which is what the engine does without one.
                int mode = decoded.IsSelfShadowBump
                    ? DetailCombine.SelfShadowBumpNoBump
                    : material.DetailBlendMode;

                return new MapDetail(
                    MapTexture.Of(decoded),
                    material.DetailScale,
                    material.DetailBlendFactor,
                    mode,
                    material.DetailTint);
            }
            catch (InvalidDataException failure)
            {
                // **The base texture survives this.** A detail texture that will not decode, or a
                // $detailscale that is not a number, costs the surface its grain and nothing else
                // - it must never take the base texture with it and turn the surface purple.
                assets.LogWarning(failure, "detail for materials/{Material}.vmt", materialName);

                return null;
            }
        }

        // **A generic shader with no `$basetexture` binds a standard texture, not the chequer** (B714):
        // `BindStandardTexture( SHADER_SAMPLER0, TEXTURE_WHITE )`, or `TEXTURE_BLACK` when the material has an envmap
        // (`lightmappedgeneric_dx9_helper.cpp:380-391`, `vertexlitgeneric_dx9_helper.cpp:936-947`, which UnlitGeneric
        // shares). The standard textures are 1 × 1 BGRX, no alpha (`materialsystem.dll` `0x1800550e0`, format 0x10).
        //
        // **"Has an envmap" is `$envmap` after `InitParams`, which undefines it in three cases** (B714 review): a
        // lightmapped shader's literal `env_cubemap` (`lightmappedgeneric_dx9_helper.cpp:81-87`); a vertex-lit one with a
        // bump map and `$basealphaenvmapmask`, or with a bump map and an `$envmapmask` but no `$normalmapalphaenvmapmask`
        // (`vertexlitgeneric_dx9_helper.cpp:197-211`). And the skin shader (VertexLitGeneric with `$phong`) binds white
        // with no envmap branch at all (`skin_dx9_helper.cpp:527-530`). With no base, the blend asks `$envmapmask` as a
        // non-base texture (`:292-294`, `:441-447`).
        MapTexture? StandardBase()
        {
            string shader = material.Shader;
            bool lightmapped = shader.StartsWith("LightmappedGeneric", StringComparison.OrdinalIgnoreCase) ||
                shader.StartsWith("WorldVertexTransition", StringComparison.OrdinalIgnoreCase);
            // `Wireframe` is VertexLitGeneric's init and draw under another name (`wireframe_dx9.cpp:30-50`, B788), with a
            // default `VertexLitGeneric_DX9_Vars_t` (`:32`, `:42`, `:48`), every index -1 (`vertexlitgeneric_dx9_helper.h:28`):
            // it reads no `$basetexture` and no `$envmap`, so its base is white whatever the VMT says (ours still reads them, B807).
            bool vertexLit = shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase) ||
                shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase) ||
                shader.StartsWith("Wireframe", StringComparison.OrdinalIgnoreCase);

            if (!lightmapped && !vertexLit)
            {
                return null;
            }

            // UnlitGeneric has no bump map parameter (`unlitgeneric_dx9.cpp:103`), so neither undefinition touches it
            // (B720 review); a VertexLitGeneric `$envmapmask` goes beside a bump map or a kept normal-map flag (`:191-193`,
            // `:204-206`), which a warp keeps without one (`:181-184`).
            bool bumped = VertexLitGeneric() && material.Value("$bumpmap") is not null;
            bool envmapUndefined =
                (lightmapped && string.Equals(material.Value("$envmap"), "env_cubemap", StringComparison.OrdinalIgnoreCase)) ||
                EnvmapUndefined(bumpMapOn: true, phongOn: true);
            bool hasEnvmap = material.Value("$envmap") is not null && !envmapUndefined && !(vertexLit && material.UsesSkinShader);
            bool maskUndefined = bumped ||
                (VertexLitGeneric() && material.UsesNormalMapAlphaAsEnvMapMask && material.LightWarpTexture is not null);
            bool maskHasAlpha = material.Value("$envmapmask") is { } mask && !maskUndefined && Load(mask, "envmap mask").HasAlpha;

            return Compose(
                VtfTexture.Standard(hasEnvmap ? (byte)0 : (byte)255),
                "(standard)",
                material.IsAlphaTested,
                material.IsAdditive,
                material.IsTranslucentOver(maskHasAlpha, isBaseTexture: false)) with
            {
                IsOpaqueAtFullAlpha = !material.IsTranslucentWhateverItsAlpha(maskHasAlpha, isBaseTexture: false),
            };
        }

        // **`$phong` drawn at all**: only where the skin shader draws it, for VertexLitGeneric (B720). One that
        // `WantsSkinShader` refuses (`vertexlitgeneric_dx9_helper.cpp:38-59`) is always `DrawVertexLitGeneric_DX9_Internal`
        // (`:1515`), which has no phong, no rim and samples no exponent texture.
        bool DrawsPhong() =>
            material.HasPhong &&
            (!material.Shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase) || material.UsesSkinShader);

        // **`$basealphaenvmapmask` as the inits leave it** (B720 review). Each clears `MATERIAL_VAR_BASEALPHAENVMAPMASK` over
        // a base texture with no alpha flags (`IsTranslucent()`): `InitVertexLitGeneric_DX9` (`:290-303`, UnlitGeneric's too,
        // `unlitgeneric_dx9.cpp:182`), `InitSkin_DX9` (`skin_dx9_helper.cpp:149-160`), `InitLightmappedGeneric_DX9`
        // (`lightmappedgeneric_dx9_helper.cpp:210-219`, WorldVertexTransition's too, `worldvertextransition.cpp:141`),
        // LightmappedGeneric_Decal (`lightmappedgeneric_decal.cpp:57-66`). And every params pass clears it with no base at
        // all (`:160-166`, `skin_dx9_helper.cpp:73-77`, `lightmappedgeneric_dx9_helper.cpp:142-147`,
        // `lightmappedgeneric_decal.cpp:36-41`). A VertexLitGeneric light warp draws the generic path through the bump
        // shader (`:611`, `:692-724`), which has no base-alpha mask (`vertexlit_and_unlit_generic_bump_ps2x.fxc:165-170`).
        // Other shaders keep the flag as written (not read).
        bool BaseAlphaMasksEnvmap()
        {
            if (!material.UsesBaseAlphaAsEnvMapMask)
            {
                return false;
            }

            // VertexLitGeneric and UnlitGeneric take `GenericMask` instead, which knows which params pass ran.
            return !Lightmapped() || BaseHasAlpha();
        }

        // `InitParamsVertexLitGeneric_DX9`'s two undefinitions of `$envmap` (`vertexlitgeneric_dx9_helper.cpp:197-212`): a
        // bump map with `$basealphaenvmapmask`, or with an `$envmapmask`, either one only where `$normalmapalphaenvmapmask`
        // did not survive. It survives only with a tangent space, a bump map under `mat_bumpmap 1` or a light warp
        // (`:174-188`), and where it does it clears both the envmap mask and the base-alpha flag first (`:190-195`). The
        // base-alpha flag is gone with no base (`:162-166`). A light warp is VertexLitGeneric's alone.
        bool GenericInitUndefinesEnvmap(bool bumpMapOn)
        {
            if (!VertexLitGeneric() || material.Value("$bumpmap") is null)
            {
                return false;
            }

            bool warp = material.LightWarpTexture is not null;
            bool normalMapAlpha = IsSet("$normalmapalphaenvmapmask") && (bumpMapOn || warp);
            bool baseAlpha = IsSet("$basealphaenvmapmask") && material.Value("$basetexture") is not null;

            return !normalMapAlpha && (baseAlpha || material.Value("$envmapmask") is not null);

            bool IsSet(string key) => material.Value(key) is { } value && value.Trim() != "0";
        }

        MapTexture? Decode(string? name, bool transparent, bool additive)
        {
            if (name is null)
            {
                return null;
            }

            // **Some materials name the texture WITH its extension.** Valve's own script-generated
            // VMTs do it - the props_hydro pipes carry
            // `$baseTexture "models/props_hydro/2pipe.vtf"` - and appending .vtf to that asks for
            // 2pipe.vtf.vtf, which exists nowhere. The engine tolerates both spellings, so this
            // must too; 19 of cp_process_final's prop materials resolved to nothing over it.
            string bare = name.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)
                ? name[..^4]
                : name;

            // **A named render target is no file** (B511): the material system finds `_rt_Camera` among the targets
            // `CTFRenderTargets::InitClientRenderTargets` created, and the monitor pass draws into it. A black stand-in
            // until the first camera view, as a target nothing has drawn reads.
            if (bare.Equals(MapTexture.CameraTargetName, StringComparison.OrdinalIgnoreCase))
            {
                return new MapTexture(
                    // `_rt_Camera` is created with no texture flags (`baseclientrendertargets.cpp:37-46`) and a render target
                    // is not given alpha flags: the only OR of `EIGHTBITALPHA` in `materialsystem.dll` is the procedural
                    // init (`0x18003a700`). So it has no alpha (B714; *interpolated* from that absence).
                    1, 1, 1, 1, TextureImage.Rgba(new byte[] { 0, 0, 0, 255 }), transparent, additive,
                    material.IsTranslucentOver(textureHasAlpha: false),
                    IsNoCull: material.IsNoCull, Modulation: material.IsModulated ? material.Modulation : null,
                    IsCameraTarget: true)
                {
                    IsNoFog = material.NoFog,
                    SecondColourFactor = material.SecondColourFactor,
                    IsOpaqueAtFullAlpha = !material.IsTranslucentWhateverItsAlpha(textureHasAlpha: false),
                };
            }

            VtfTexture? decoded = null;

            try
            {
                decoded = Decoded("materials/" + bare + ".vtf", frame: 0);

                if (decoded is null)
                {
                    assets.LogWarning("texture materials/{Texture}.vtf was not found", bare);
                }
            }
            catch (InvalidDataException failure)
            {
                // **Reported, never silent.** A texture that cannot be decoded is a defect in this
                // reader until shown otherwise - the engine reads every one of these.
                assets.LogWarning(failure, "decoding materials/{Texture}.vtf", bare);
            }

            // **A texture that does not load is the texture manager's `error` texture, and the material keeps its own
            // shader and flags** (B713): `FindTexture` answers it, as `FindMaterial` answers the error material for a VMT
            // that does not load. Its procedural flags carry alpha (`ErrorTexture.HasAlpha`).
            decoded ??= VtfTexture.Error();

            bool detailHasAlpha = material.TranslucencyDetail is { } detail && Load(detail, "detail texture").HasAlpha;

            return Compose(
                decoded, bare, transparent, additive, material.IsTranslucentOver(decoded.HasAlpha, detailHasAlpha: detailHasAlpha)) with
            {
                IsOpaqueAtFullAlpha = !material.IsTranslucentWhateverItsAlpha(decoded.HasAlpha, detailHasAlpha: detailHasAlpha),
            };
        }

        // The material's own state over the texture its base slot binds: a decoded one, the error texture, or a standard
        // one (`StandardBase`). `translucent` is `EvaluateBlendRequirements`' answer, decided once, logged and carried.
        MapTexture Compose(VtfTexture decoded, string bare, bool transparent, bool additive, bool translucent)
        {
            // **Names every material that will be BLENDED, and which key decided it.** A prop
            // drawn with alpha blending when it should be opaque looks like a lighting fault,
            // not like a classification fault — the pipes on cp_process read through to the
            // wall behind them and nothing in any log said the word "translucent". Whether a
            // surface blends is decided once, here, from three separate keys, so this is the
            // one place that can answer "why is that see-through" without a debugger.
            // **Alpha test is in here as well as blending, because it is the OTHER way a
            // material's alpha decides whether a surface appears.** A blended surface at the
            // wrong alpha looks faint; an alpha-tested one at the wrong alpha is `clip`ped away
            // pixel by pixel and is simply gone — the same defect, at two severities, and no
            // count anywhere distinguishes "invisible" from "never drawn".
            if (translucent || additive || material.IsModulate || material.IsAlphaTested)
            {
                string why = string.Concat(
                    translucent ? " translucent" : string.Empty,
                    additive ? " additive" : string.Empty,
                    material.IsModulate ? " modulate" : string.Empty,
                    material.IsAlphaTested ? " alphatest" : string.Empty);

                assets.LogInformation(
                    "{Message}",
                    $"blended '{bare}' shader '{material.Shader}':{why}" +
                    $" $translucent='{material.Value("$translucent") ?? "-"}'" +
                    $" $vertexalpha='{material.Value("$vertexalpha") ?? "-"}'" +
                    $" $alpha='{material.Value("$alpha") ?? "-"}'" +
                    $" $alphatest='{material.Value("$alphatest") ?? "-"}'" +
                    $" ref='{material.Value("$alphatestreference") ?? "-"}'" +
                    $" fmt={(decoded.IsError ? "error" : decoded.Format.ToString())}");
            }

            return new MapTexture(
                decoded.Width,
                decoded.Height,
                decoded.MappingWidth,
                decoded.MappingHeight,
                decoded.Image,
                transparent,
                additive,

                translucent,
                material.SelfIlluminatesOver(decoded.HasAlpha) ? material.SelfIllumTint : null,
                material.IsModulate,
                material.IsModulateTwice,
                material.IsNoCull,
                material.IsTwoTexture,

                // What the material asks for; the skin shader's own wrap rides in IsSkinShader (B514, B720).
                material.IsHalfLambert,
                material.AlphaTestReference,

                // **Null rather than white when the material names neither**, so the renderer
                // can tell "no modulation" from "modulation that happens to be the identity"
                // and the census can report the parameter as consumed only where it is.
                material.IsModulated ? material.Modulation : null,
                material.IsDecal,

                // **The thumbnail Valve's mat_showlowresimage draws.** Carried only on the base
                // texture, because that is the one the debug view substitutes for — a bump map
                // or a detail texture has a thumbnail too and nothing ever shows it.
                decoded.LowResolutionPixels.Length > 0
                    ? new MapThumbnail(
                        decoded.LowResolutionWidth,
                        decoded.LowResolutionHeight,
                        TextureImage.Rgba(decoded.LowResolutionPixels))
                    : null,

                // Where the tint lands, for a material that names one (B331).
                material.TintsByBaseAlpha,
                material.TintOverBase,

                // The two colours the paint proxies work on, kept apart (B330).
                material.ColourFactor,
                material.TintBase,

                // **Composed here rather than carried as a string** (B332), so the renderer is
                // handed the two rows a shader takes and nothing downstream has to parse.
                Transform(material.BaseTextureTransform),

                // **A world mask's coordinate rides the second set** (B720): the lightmapped vertex shader builds it from
                // the incoming coordinate and `$envmapmasktransform` (`lightmappedgeneric_vs20.fxc:196-205`), and a material
                // that samples one draws no second texture here (the census: 41 shipped, none with `$basetexture2`).
                // Guarded: only where the mask is drawn (an envmap beside it, `:269-277`) and no second base needs the set.
                Transform(Lightmapped() && EnvMapMaskSampled(phongOn: true) && material.Value("$envmap") is not null &&
                    material.Value("$basetexture2") is null
                    ? material.Value("$envmapmasktransform")
                    : material.SecondTextureTransform),
                material.TakesVertexAlpha,
                IsErrorTexture: decoded.IsError,
                IsSkinShader: material.UsesSkinShader)
            {
                Flags = decoded.Flags,
                SizeLimit = decoded.SizeLimit,
                IsNoFog = material.NoFog,
                SecondColourFactor = material.SecondColourFactor,
                SelfIllumFresnel = VertexLitGeneric() && material.HasSelfIllumFresnel ? material.SelfIllumFresnelMinMaxExp : null,

                // `UnlitGeneric` alone declares it (`unlitgeneric_dx9.cpp:47`).
                DistanceAlpha = material.Shader.Equals("UnlitGeneric", StringComparison.OrdinalIgnoreCase) ? VguiDistanceAlpha.Read(material.Value) : null,
            };
        }
    }
}
