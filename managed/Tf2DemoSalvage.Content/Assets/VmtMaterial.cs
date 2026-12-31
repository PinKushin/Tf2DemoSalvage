using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One proxy a material runs, and the arguments it was written with.</summary>
/// <param name="Name">The proxy's name, as the engine registers it — <c>Sine</c>, <c>TextureScroll</c>.</param>
/// <remarks>
/// **Arguments are matched case-insensitively because KeyValues is, and TF2's own files rely on
/// it.** <c>cappoint_logo_blue</c> writes <c>Sineperiod</c> and <c>SineMax</c> where the engine's
/// <c>CSineProxy::Init</c> reads <c>"sinePeriod"</c> and <c>"sineMax"</c>. A case-sensitive reader
/// finds neither, silently takes the defaults, and oscillates at the wrong rate — a failure that
/// looks like a wrong number rather than a missing lookup.
/// </remarks>
public sealed record MaterialProxy(string Name)
{
    private readonly Dictionary<string, string> _arguments =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads one argument, or null when the material did not state it.</summary>
    /// <param name="key">The argument name, matched case-insensitively.</param>
    /// <returns>The raw text, or null.</returns>
    /// <remarks>
    /// Null rather than empty so a caller can tell "not stated" from "stated as nothing" and apply
    /// the engine's own default rather than parsing an empty string as zero.
    /// </remarks>
    public string? Argument(string key) =>
        _arguments.TryGetValue(key, out string? value) ? value : null;

    /// <summary>Records an argument while parsing.</summary>
    /// <remarks>Of two with one name the first is read: `KeyValues::FindKey` goes from the top.</remarks>
    internal void Add(string key, string value) => _arguments.TryAdd(key, value);
}

/// <summary>
/// A Valve Material file: which shader a surface uses, and which textures it names.
/// </summary>
/// <remarks>
/// A VMT is KeyValues text — the same brace-and-quoted-pairs format as the BSP entity lump:
///
/// <code>
/// "LightMappedGeneric"
/// {
///     "$basetexture" "concrete/concretefloor007b"
///     "$bumpmap"     "concrete/concretefloor007b_height-ssbump"
///     "$detail"      "overlays/detail001"
/// }
/// </code>
///
/// **Only what the renderer needs is interpreted.** The shader name and `$basetexture` decide what
/// is drawn; `$translucent` and `$alphatest` decide whether it needs blending. Everything else is
/// kept as raw key/values so a later pass can use it without this having to know about it first.
///
/// **`Patch` is the one indirection that has to be followed.** A patch material is a stub that
/// includes another VMT and overrides a few keys, and it is common in TF2 — a reader that does not
/// resolve it sees a material with no `$basetexture` and draws nothing.
/// </remarks>
public sealed class VmtMaterial
{
    private readonly Dictionary<string, string> _values;

    /// <summary>A patch's `insert` block, apart; its keys are among <see cref="_values"/> too.</summary>
    private readonly Dictionary<string, string> _inserts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A patch's `replace` block, apart; its keys are among <see cref="_values"/> too.</summary>
    private readonly Dictionary<string, string> _replaces = new(StringComparer.OrdinalIgnoreCase);

    private VmtMaterial(
        string shader, Dictionary<string, string> values, List<MaterialProxy>? proxies = null)
    {
        Shader = shader;
        _values = values;
        Proxies = proxies ?? [];
    }

    /// <summary>The proxies this material runs, in the order it declares them.</summary>
    /// <remarks>
    /// **Kept, but kept separate.** A proxy's arguments are not the material's keys — a
    /// <c>TextureScroll</c> names a <c>$basetexture</c> that is the texture it animates rather than
    /// the surface's — so folding them in would draw the wrong picture. That is the same rule the
    /// parser already applied by dropping the block; this keeps the contents without merging them.
    ///
    /// Order matters: two proxies writing the same variable resolve last-wins, which is only well
    /// defined if the order survives.
    /// </remarks>
    public IReadOnlyList<MaterialProxy> Proxies { get; }

    /// <summary>The shader the material uses, such as <c>LightMappedGeneric</c>.</summary>
    public string Shader { get; }

    /// <summary>Whether this is a patch that includes another material.</summary>
    public bool IsPatch => Shader.Equals("Patch", StringComparison.OrdinalIgnoreCase);

    /// <summary>The material a patch is based on, or null.</summary>
    public string? Include => Value("include");

    /// <summary>The texture drawn on the surface, without extension, or null.</summary>
    public string? BaseTexture => Value("$basetexture");

    /// <summary>The texture that carries this material's colour, whatever its shader calls it.</summary>
    /// <remarks>
    /// **Not every material has a <c>$basetexture</c>.** TF2 paints eyes with <c>EyeRefract</c>,
    /// which composes one from an iris, a cornea normal map, an occlusion map and a light warp:
    ///
    /// <code>
    /// "EyeRefract"
    /// {
    ///     "$Iris"          "models/player/shared/eye-iris-blue"
    ///     "$CorneaTexture" "models/player/shared/eye-cornea"
    /// }
    /// </code>
    ///
    /// Asking only for <c>$basetexture</c> finds nothing there and draws the missing-texture
    /// chequer, which is what put purple eyes on every player in the viewer.
    ///
    /// **This is not an implementation of those shaders and does not pretend to be.** It answers
    /// "if you can only draw one texture for this material, which one is the colour" — the iris for
    /// an eye. The <c>EyeRefract</c> port (B725) keeps it as the slot its iris is sampled from — the
    /// engine's sampler 1 — and projects it by <c>$irisu</c>/<c>$irisv</c>, not the mesh's coordinates.
    ///
    /// Ordered so <c>$basetexture</c> always wins when present: a material naming both should not
    /// have its wall repainted by whichever fallback happened to match.
    /// </remarks>
    public string? PrimaryTexture => BaseTexture ?? Fallback();

    /// <summary>Parameters that carry a material's colour when it names no base texture.</summary>
    /// <remarks>
    /// Deliberately short. Each entry is a shader whose output a viewer would otherwise lose
    /// entirely, and adding one is a claim that this parameter is the closest single texture to
    /// what the player sees.
    /// </remarks>
    private static readonly string[] ColourBearingParameters =
    [
        // EyeRefract: the iris is the eye's colour; the cornea is a normal map and the
        // ambient-occlusion texture is a mask.
        "$iris",
    ];

    private string? Fallback()
    {
        foreach (string parameter in ColourBearingParameters)
        {
            if (Value(parameter) is { Length: > 0 } named)
            {
                return named;
            }
        }

        return null;
    }

    /// <summary>Whether the surface is not simply opaque, by either route.</summary>
    /// <remarks>
    /// Kept for callers that only need to know a surface is not a solid. Anything that has to
    /// DRAW it wants <see cref="IsAlphaTested"/> or <see cref="IsTranslucent"/>, which are
    /// different operations and mutually exclusive.
    /// </remarks>
    public bool IsTransparent => IsAlphaTested || IsTranslucent;

    /// <summary>Whether the surface is cut out by a threshold rather than blended.</summary>
    /// <remarks>
    /// The cheap form, and what foliage and grates use: each pixel is drawn or discarded, nothing
    /// in between, so it needs no sorting and can be drawn in the opaque pass.
    /// </remarks>
    public bool IsAlphaTested => Flag("$alphatest");

    /// <summary>The alpha value at and above which an alpha-tested texel is kept.</summary>
    /// <remarks>
    /// **Zero means "use the hardware default", not "keep everything".** Valve applies the override
    /// only when the material's value is above zero — <c>vertexlitgeneric_dx9_helper.cpp:508</c>:
    ///
    /// <code>
    /// if( alphaTestReferenceVar != -1 &amp;&amp; params[alphaTestReferenceVar]->GetFloatValue() > 0.0f )
    ///     s_pShaderShadow->AlphaFunc( SHADER_ALPHAFUNC_GEQUAL, params[...]->GetFloatValue() );
    /// </code>
    ///
    /// and the parameter is declared with an EMPTY default (<c>depthwrite.cpp:23</c>), so an absent
    /// key leaves the API's own reference alone. Treating a missing value as a cutoff of zero would
    /// keep every texel and turn a grate into a solid sheet.
    ///
    /// The comparison is <c>GEQUAL</c>, so a texel exactly at the reference is KEPT.
    /// </remarks>
    public float AlphaTestReference => Number("$alphatestreference", 0f);

    /// <summary>Whether the surface is blended with what is behind it.</summary>
    /// <remarks>
    /// **Alpha test wins when a material declares both**, which is Valve's own clause rather than
    /// a tie-break invented here:
    ///
    /// <code>
    /// isTranslucent = ... || ( TextureIsTranslucent( textureVar, isBaseTexture ) &amp;&amp;
    ///                          !(CurrentMaterialVarFlags() &amp; MATERIAL_VAR_ALPHATEST ) );
    /// </code>
    ///
    /// **And <c>$translucent</c> is not the only route in.** Constant modulation through
    /// <c>$alpha</c>, and per-vertex alpha, both reach the same conclusion — so a material can be
    /// translucent without ever naming the key. Source also consults the texture's own alpha
    /// channel, which this cannot do without the texture; a caller holding one should add that.
    /// </remarks>
    public bool IsTranslucent => IsTranslucentOver(textureHasAlpha: true);

    /// <summary>
    /// <c>EvaluateBlendRequirements</c> with the texture in hand: <see cref="IsTranslucent"/>, except that
    /// <c>$translucent</c> counts only over a base texture that has alpha (<c>TextureIsTranslucent</c>,
    /// `docs/findings/17-translucency.md`; <see cref="VtfTexture.HasAlpha"/>).
    /// </summary>
    /// <param name="textureHasAlpha">Whether the base texture bound has alpha; false for the error texture.</param>
    /// <returns>Whether the material is blended.</returns>
    /// <remarks>
    /// **Read in disassembly** of TF2's <c>stdshader_dx9.dll</c> (2026-11-10): <c>TextureIsTranslucent</c> for the base
    /// texture (<c>0x180063420</c>) asks the texture only when the material is <c>$translucent</c> or <c>$alphatest</c>
    /// (<c>flags &amp; 0x200100</c>) and neither <c>$selfillum</c> nor <c>$basealphaenvmapmask</c> (<c>0x100040</c>) nor
    /// <c>$opaquetexture</c> (bit 24). <c>$alphatest</c> then cancels only that texture clause: <c>$alpha</c> below 1 and
    /// <c>$vertexalpha</c> still blend an alpha-tested material.
    /// </remarks>
    /// <param name="isBaseTexture">
    /// Whether the texture asked is the base texture. Any other (a shader with no base asks its <c>$envmapmask</c>,
    /// `lightmappedgeneric_dx9_helper.cpp:292-294`, `vertexlitgeneric_dx9_helper.cpp:441-447`) is asked for its alpha
    /// alone, with none of the base texture's flag gates.
    /// </param>
    /// <param name="detailHasAlpha">Whether <see cref="TranslucencyDetail"/> has alpha.</param>
    public bool IsTranslucentOver(bool textureHasAlpha, bool isBaseTexture = true, bool detailHasAlpha = false) =>

        // $alpha is a constant multiplier, so anything short of fully opaque blends. A missing value is not
        // translucency; any other is read as the engine's var reads it (`Number`, B728).
        IsTranslucentWhateverItsAlpha(textureHasAlpha, isBaseTexture, detailHasAlpha) || Number("$alpha", 1f) < 1f;

    /// <summary><see cref="IsTranslucentOver"/> without the <c>$alpha</c> clause, for a draw that writes the variable (B974).</summary>
    /// <param name="textureHasAlpha">Whether the texture bound has alpha.</param>
    /// <param name="isBaseTexture">Whether that is the base texture.</param>
    /// <param name="detailHasAlpha">Whether <see cref="TranslucencyDetail"/> has alpha.</param>
    /// <returns>Whether the material is blended at an <c>$alpha</c> of one.</returns>
    public bool IsTranslucentWhateverItsAlpha(bool textureHasAlpha, bool isBaseTexture = true, bool detailHasAlpha = false)
    {
        bool kept = !IsSelfIlluminated && !Flag("$basealphaenvmapmask") && !Flag("$opaquetexture");
        bool gates = !isBaseTexture || (Flag("$translucent") && kept && !TintIsTheBasesAlpha);
        bool textureClause = gates && !IsAlphaTested && textureHasAlpha;

        // The detail is asked as a base texture is, and `$alphatest` does not cancel it (BaseVSShader.cpp:1593-1596).
        bool detailClause = detailHasAlpha && kept && (Flag("$translucent") || IsAlphaTested);

        return Flag("$vertexalpha") || textureClause || detailClause;
    }

    /// <summary>Whether it is a VertexLitGeneric the skin shader does not draw, so <c>DrawVertexLitGeneric_DX9_Internal</c> does.</summary>
    private bool IsVertexLitOffTheSkinShader =>
        Shader.Equals("VertexLitGeneric", StringComparison.OrdinalIgnoreCase) && !UsesSkinShader;

    /// <summary>
    /// "if base alpha is used for tinting, ignore the base texture for computing translucency"
    /// (vertexlitgeneric_dx9_helper.cpp:442-443).
    /// </summary>
    /// <remarks>
    /// Not UnlitGeneric's, which never names the parameter to the helper (unlitgeneric_dx9.cpp:83-160), nor the skin shader's:
    /// that one asks the same question for its alpha writes alone and blends by the base (skin_dx9_helper.cpp:276, :344).
    /// </remarks>
    private bool TintIsTheBasesAlpha => IsVertexLitOffTheSkinShader && Flag("$blendtintbybasealpha");

    /// <summary>
    /// <c>nDetailTranslucencyTexture</c> (vertexlitgeneric_dx9_helper.cpp:419-433): the detail whose alpha makes the material
    /// translucent too, that of a mode which writes it; null for any other, and under VertexLitGeneric's <c>$treesway</c>, which
    /// drops the detail. UnlitGeneric passes on no <c>$treesway</c> (unlitgeneric_dx9.cpp:83-160).
    /// </summary>
    public string? TranslucencyDetail =>
        DetailBlendMode is 3 or 8 or 9 &&
        ((IsVertexLitOffTheSkinShader && !Flag("$treesway")) || Shader.Equals("UnlitGeneric", StringComparison.OrdinalIgnoreCase))
            ? Detail
            : null;

    /// <summary>Whether the material is drawn by ADDING its colour to what is behind it.</summary>
    /// <remarks>
    /// **Black contributes nothing under additive blending, which is the whole point.** Source
    /// returns BT_ADD for <c>$additive</c>, so a light cone under a lamp brightens what it covers
    /// and its dark parts disappear. Drawn opaque instead, the same cone is a solid black shape -
    /// measured on cp_process_f12, where <c>props_lights/light_cone_farm_32</c> carries baked
    /// lighting of exactly 0.000 and every lamp in the map wears one.
    /// </remarks>
    public bool IsAdditive => Flag("$additive");

    /// <summary>Whether the material MULTIPLIES what is already drawn, rather than covering it.</summary>
    /// <remarks>
    /// **The shader name is the whole declaration here.** <c>Modulate</c> has no
    /// <c>$translucent</c>, no <c>$additive</c> and often no <c>$alpha</c> below one, so every
    /// predicate this project had said "opaque" — and a material whose entire purpose is to darken
    /// what is behind it was then painted as solid geometry.
    ///
    /// Measured on the capture points: each sign is a coincident pair, a lit logo drawn additively
    /// and a <c>cappoint_logo_*_dark</c> drawn with this shader. Read as opaque, the dark one wins
    /// and the point renders as a dark slab — worst on BLU, whose <c>$modblend</c> is .63 against
    /// RED's .43, which is why one team looked broken and the other did not.
    ///
    /// <c>$mod2x</c> doubles the result, so a texel of mid grey leaves the destination unchanged
    /// and the material can brighten as well as darken. Reported separately because the two want
    /// different blend factors.
    ///
    /// **No `_DX9` alias is accepted, unlike `Sprite_DX9`, because none ships** (B635, measured 2026-10-31): `vmt-param
    /// $basetexture shader=Modulate_DX9` (and `DecalModulate_DX9`, `Modulate_DX8`, `DecalModulate_DX6`) find 0 of 30,994
    /// shipped materials, against 28 `Modulate` and 68 `DecalModulate`. Valve registers the alias
    /// (`DEFINE_FALLBACK_SHADER`, modulate_dx9.cpp:20); accept it here if a map's pakfile is ever seen naming it.
    /// </remarks>
    public bool IsModulate => IsModulateShader(Shader);

    /// <summary>Whether a shader name is `DecalModulate`: the one predicate every caller asks (B639 review).</summary>
    /// <param name="shader">The shader name as the VMT states it.</param>
    /// <returns>True for `DecalModulate`, case aside.</returns>
    /// <remarks>Shared by this material's flags, the renderer's polygon-offset set and the decal mesh's white-texel
    /// choice, so the texture flags and the shader-name tests cannot disagree.</remarks>
    public static bool IsDecalModulateShader(string? shader) =>
        string.Equals(shader, "DecalModulate", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a shader name is `Modulate` or `DecalModulate`, whose colour multiplies the framebuffer.</summary>
    /// <param name="shader">The shader name as the VMT states it.</param>
    /// <returns>True for either modulating shader, case aside.</returns>
    public static bool IsModulateShader(string? shader) =>
        string.Equals(shader, "Modulate", StringComparison.OrdinalIgnoreCase) || IsDecalModulateShader(shader);

    /// <summary>Whether this material is drawn from both sides.</summary>
    /// <remarks>
    /// **A material flag in the engine, not a global setting.** $nocull sets MATERIAL_VAR_NOCULL
    /// (<c>imaterial.h:369</c>, bit 13) and shaders test it per material — <c>depthwrite.cpp:93</c>
    /// calls <c>EnableCulling</c> with it inverted. Everything else culls, with front faces wound
    /// clockwise per MATERIAL_CULLMODE_CCW in <c>imaterialsystem.h:180</c>.
    /// </remarks>
    public bool IsNoCull => Flag("$nocull");

    /// <summary>Whether direct light wraps around the surface instead of stopping at the terminator.</summary>
    /// <remarks>
    /// **Valve's half-Lambert, from <c>common_vs_fxc.h:826</c>:**
    ///
    /// <code>
    /// NDotL = NDotL * 0.5 + 0.5;
    /// NDotL = NDotL * NDotL;
    /// </code>
    ///
    /// It maps −1..1 onto 0..1 and squares it, so a surface facing directly away from a light still
    /// receives a quarter of it rather than none. That is why TF2's characters read as solid shapes
    /// in shade instead of going black on their unlit side — 190 of cp_process's 1,034 prop and
    /// model materials ask for it.
    ///
    /// **It applies to DIRECT light only.** The routine is inside <c>DoLightInternal</c>, so the
    /// ambient cube is unaffected; a model in shade is lit by the cube either way.
    /// </remarks>
    public bool IsHalfLambert => Flag("$halflambert");

    /// <summary>Whether the material draws TWO textures multiplied together.</summary>
    /// <remarks>
    /// **Valve's UnLitTwoTexture, whose pixel shader is one line**
    /// (<c>stdshaders/unlittwotexture_ps2x.fxc</c>):
    ///
    /// <code>
    /// HALF4 result = baseColor * baseColor2 * g_DiffuseModulation;
    /// float alpha = 1.0f;
    /// </code>
    ///
    /// Two textures, each with its own coordinates, multiplied — and alpha forced to one. A
    /// renderer that samples only the base draws half the material, and because multiplication is
    /// commutative the AUTHOR is free to put either one first. TF2's capture point beams do exactly
    /// that: red and neutral name the colour first, blue names the stripes, so dropping the second
    /// texture is invisible on two of them and turns the third into a grey column.
    /// </remarks>
    public bool IsTwoTexture =>
        Shader.Equals("UnLitTwoTexture", StringComparison.OrdinalIgnoreCase) &&
        SecondTexture is { Length: > 0 };

    /// <summary>The material's second texture, without extension, or null.</summary>
    /// <summary>How a <c>SpriteCard</c> blends — <c>spritecard.cpp:255-270</c>.</summary>
    /// <remarks>
    /// **The branch order is the engine's**: `$addbasetexture2`, `$addself` and `$addoverblend` are tested before
    /// `$additive`, so a material setting both takes the first. The first was once measured as set by no material, under
    /// the name of the C++ variable it is read into, `$additive2ndtexture`; three set it (B1023).
    /// </remarks>
    public SpriteBlend SpriteBlending
    {
        get
        {
            if (Truthy("$addbasetexture2") || Truthy("$addself") || Truthy("$addoverblend"))
            {
                return SpriteBlend.AddOver;
            }

            return Truthy("$additive") ? SpriteBlend.Additive : SpriteBlend.Translucent;
        }
    }

    /// <summary>How an entity's sprite, beam, trail or rope material blends, by the shader it names.</summary>
    /// <remarks>
    /// **<c>Sprite</c> and <c>SpriteCard</c> take <see cref="SpriteBlending"/>**; every other shader blends by its own
    /// flags — <c>$additive</c>, then <c>$translucent</c>, else opaque — as <c>UnlitGeneric</c> and <c>Cable</c> do
    /// (`cable_dx9.cpp:55-60`: blending only under <c>MATERIAL_VAR_TRANSLUCENT</c>). Read through
    /// <see cref="SpriteBlending"/>, a rope's black <c>cable/cable</c> was drawn as a translucent strip (B477).
    /// </remarks>
    public SpriteBlend MaterialBlending
    {
        get
        {
            if (IsSpriteShader || Shader.Equals("SpriteCard", StringComparison.OrdinalIgnoreCase))
            {
                return SpriteBlending;
            }

            if (Truthy("$additive"))
            {
                return SpriteBlend.Additive;
            }

            return Truthy("$translucent") ? SpriteBlend.Translucent : SpriteBlend.Opaque;
        }
    }

    /// <summary>
    /// The <c>Sprite</c> shader's constant color, <c>$color</c> and <c>$alpha</c>, which
    /// <c>kRenderTransAdd</c> multiplies the texture by (B391).
    /// </summary>
    /// <remarks>
    /// **The shader's own packing**, `CBaseVSShader::SetPixelShaderConstant( 0, COLOR, ALPHA )`
    /// (`BaseVSShader.cpp:57-80`): the color as a vector, or one float broadcast to all three, and
    /// <c>val[3] = pPixelVar2-&gt;GetFloatValue()</c>, so the alpha is **not clamped**, unlike the
    /// <see cref="Modulation"/> every lit shader folds in. Neither default is a guess: <c>$color</c> is
    /// a standard variable that starts white, and `SHADER_INIT_PARAMS` sets an undefined <c>$alpha</c>
    /// to one (`sprite_dx9.cpp:53-56`). <c>$color2</c> takes no part; the Sprite shader never reads it.
    /// </remarks>
    public (float Red, float Green, float Blue, float Alpha) SpriteConstantColor
    {
        get
        {
            (float red, float green, float blue) = Colour("$color");

            return (red, green, blue, Number("$alpha", 1f));
        }
    }

    /// <summary>
    /// Whether <c>kRenderTransAdd</c> drops the vertex color — <c>$ignorevertexcolors</c>, false unless
    /// the material sets it (B391, corrected by B521).
    /// </summary>
    /// <remarks>
    /// The additive modes add the vertex color <c>if( !params[ IGNOREVERTEXCOLORS ]-&gt;GetIntValue() )</c>
    /// (`sprite_dx9.cpp:335`, `:361`), and a parameter no material set is ZERO: the <c>"1"</c> in
    /// <c>SHADER_PARAM( IGNOREVERTEXCOLORS, SHADER_PARAM_TYPE_BOOL, "1", … )</c> (`:39`) is a string the
    /// material system never applies — <c>CShaderSystem::InitShaderParameters</c> gives an undefined
    /// <c>BOOL</c> <c>SetIntValue( 0 )</c> (read in disassembly, `materialsystem.dll` `0x18004fe9d`), and
    /// the shader sets by hand every default it actually wants (`:53-67`). The vertex color is the entity's
    /// <c>m_clrRender</c> and brightness, so an additive sprite's tint and a beam's brightness, shade and
    /// axis fade all reach its pixels. B391 read the declaration as the default; a spotlight's shaft drew
    /// six times too bright for it (`docs/RISKS.md` B521).
    /// </remarks>
    public bool IgnoresVertexColors => Flag("$ignorevertexcolors");

    /// <summary>
    /// Whether a <c>Sprite</c> material reads and writes without the sRGB curve — <c>$nosrgb</c>, TRUE unless the
    /// material clears it (B521).
    /// </summary>
    /// <remarks>
    /// <c>if ( !params[NOSRGB]-&gt;IsDefined() ) params[NOSRGB]-&gt;SetIntValue( 1 )</c>, "Disable sRGB reads and writes
    /// by default" (`sprite_dx9.cpp:63-67`) — a default the shader sets itself, so unlike
    /// <see cref="IgnoresVertexColors"/>'s it is real. Set, the texture is bound with <c>EnableSRGBRead( false )</c>,
    /// the pixel shader scales by <c>TONEMAP_SCALE_GAMMA</c> and the write is <c>EnableSRGBWrite( false )</c>
    /// (`:124`, `:163`, `sprite_ps2x.fxc:51`): stored texel onto stored frame.
    /// </remarks>
    public bool SpriteNoSrgb => Value("$nosrgb") is null || Flag("$nosrgb");

    /// <summary>Whether it takes no fog — <c>$nofog</c>, <c>MATERIAL_VAR_NOFOG</c> (`imaterial.h`).</summary>
    public bool NoFog => Flag("$nofog");

    /// <summary>
    /// How a <c>Sprite</c> material's quad is turned — <c>$spriteorientation</c>, as the shader
    /// translates it (B390).
    /// </summary>
    /// <remarks>
    /// **Translated by NAME, and by the `Sprite` shader alone.** `Sprite` is a fallback name for three
    /// implementations — `DEFINE_FALLBACK_SHADER( Sprite, Sprite_DX9 )` and its DX8 and DX6 twins — and
    /// all three run the same block at material init. `sprite_dx9.cpp:73`, the one modern hardware
    /// takes:
    ///
    /// <code>
    /// if (params[SPRITEORIENTATION]-&gt;IsDefined())
    /// {
    ///     const char *orientationString = params[SPRITEORIENTATION]-&gt;GetStringValue();
    ///     if( stricmp( orientationString, "parallel_upright" ) == 0 )
    ///         params[SPRITEORIENTATION]-&gt;SetIntValue( SPR_VP_PARALLEL_UPRIGHT );
    ///     else if( stricmp( orientationString, "facing_upright" ) == 0 )
    ///         params[SPRITEORIENTATION]-&gt;SetIntValue( SPR_FACING_UPRIGHT );
    ///     ... and likewise vp_parallel, oriented and vp_parallel_oriented ...
    ///     else
    ///     {
    ///         Warning( "error with $spriteOrientation\n" );
    ///         params[SPRITEORIENTATION]-&gt;SetIntValue( SPR_VP_PARALLEL_UPRIGHT );
    ///     }
    /// }
    /// else
    ///     params[SPRITEORIENTATION]-&gt;SetIntValue( SPR_VP_PARALLEL_UPRIGHT );
    /// </code>
    ///
    /// **A NUMBER is rejected, although the parameter is declared an integer.** `SHADER_PARAM(
    /// SPRITEORIENTATION, SHADER_PARAM_TYPE_INTEGER, "0", ... )` reads as permission to write `"4"`, and
    /// nineteen shipped materials do — but the value is compared as a STRING, `"4"` names nothing, and
    /// the `else` makes it the default. The `else` also warns; nothing here does, because this layer
    /// has no logger and the warning changes nothing that draws.
    ///
    /// **Under any other shader there is no translation**, and `CEngineSprite::Init` reads the raw
    /// variable with <c>GetIntValue()</c> (`spritemodel.cpp:309`) — so `"4"` is four there, the opposite
    /// of the answer under `Sprite`. What `GetIntValue` makes of a string belongs to the closed material
    /// system; this reads it <c>atoi</c>-shaped, as <c>Flag</c> reads every integer parameter, and that
    /// is an INTERPOLATION. The nineteen shipped materials declaring the key under another shader are
    /// PASSTIME's HUD icons.
    /// </remarks>
    public SpriteOrientation SpriteOrientation
    {
        get
        {
            if (Value("$spriteorientation") is not { } declared)
            {
                return SpriteOrientation.ParallelUpright;
            }

            if (!IsSpriteShader)
            {
                return (SpriteOrientation)LeadingInteger(declared);
            }

            return SpriteOrientationNames.TryGetValue(declared, out SpriteOrientation named)
                ? named
                : SpriteOrientation.ParallelUpright;
        }
    }

    /// <summary>
    /// Where a sprite's origin sits in its texture — <c>$spriteorigin</c>, or null when the material
    /// declares no VECTOR (B390).
    /// </summary>
    /// <remarks>
    /// **Null for either of two reasons, both the engine's.** `CEngineSprite::Init` centres the quad on
    /// <c>if( !originVar || ( originVar-&gt;GetType() != MATERIAL_VAR_TYPE_VECTOR ) )</c>
    /// (`spritemodel.cpp:313`): the key absent, or present but not written as a vector. `"0.5"` is a
    /// FLOAT variable and is ignored rather than read as one component — the same type switch
    /// <c>Colour</c> honours for a colour, through the same bracket test.
    ///
    /// **X then Y, and nothing else**, because <c>GetVecValue( &amp;originVarValue[0], 3 )</c> is
    /// followed only by reads of <c>[0]</c> and <c>[1]</c> (`spritemodel.cpp:320-322`). Shipped
    /// materials write two components; a third is ignored.
    ///
    /// **A missing component reads as zero, and so does one that is not a number, rather than
    /// throwing.** This is read after the material has parsed, outside anything that would catch an
    /// exception, and a throw here would cost the map rather than one sprite's placement. Both are
    /// INTERPOLATED from <c>atof</c>, since the vector parse itself is in the closed material system;
    /// no shipped material exercises either.
    /// </remarks>
    public (float X, float Y)? SpriteOrigin
    {
        get
        {
            // Stryker disable once : removing TryVectorBody call leaves 'body'/'scale' undeclared, CS0165
            if (Value("$spriteorigin") is not { } text ||
                !TryVectorBody(text.Trim(), out string body, out float scale))
            {
                return null;
            }

            string[] parts = body.Split(
                [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return (Leniently(parts, 0) / scale, Leniently(parts, 1) / scale);
        }
    }

    /// <summary>The names the <c>Sprite</c> shader translates, compared the way <c>stricmp</c> compares.</summary>
    private static readonly Dictionary<string, SpriteOrientation> SpriteOrientationNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["parallel_upright"] = SpriteOrientation.ParallelUpright,
            ["facing_upright"] = SpriteOrientation.FacingUpright,
            ["vp_parallel"] = SpriteOrientation.Parallel,
            ["oriented"] = SpriteOrientation.Oriented,
            ["vp_parallel_oriented"] = SpriteOrientation.ParallelOriented,
        };

    /// <summary>Whether this material runs the <c>Sprite</c> shader, by its fallback name or one of the three it resolves to.</summary>
    private bool IsSpriteShader =>
        Shader.Equals("Sprite", StringComparison.OrdinalIgnoreCase) ||
        Shader.Equals("Sprite_DX9", StringComparison.OrdinalIgnoreCase) ||
        Shader.Equals("Sprite_DX8", StringComparison.OrdinalIgnoreCase) ||
        Shader.Equals("Sprite_DX6", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a key is present and not zero.</summary>
    /// <remarks>
    /// **Absent and "0" are the same answer** and both mean off, but they arrive differently: a flag
    /// left out is absent, and one explicitly disabled is the string "0". Treating presence alone as
    /// on makes `$additive 0` additive.
    /// </remarks>
    private bool Truthy(string key) =>
        Value(key) is { Length: > 0 } text &&
        !text.Trim().Equals("0", System.StringComparison.Ordinal);

    public string? SecondTexture => Value("$texture2");

    /// <summary>Whether a modulating material doubles its result.</summary>
    /// <remarks>`DecalModulate`, the bullet holes' shader, is a mod2x blend by construction (`DecalModulate_dx9.cpp:67`).</remarks>
    public bool IsModulateTwice => IsDecalModulateShader(Shader) || (IsModulate && Flag("$mod2x"));

    /// <summary>Whether the shader multiplies the vertex's alpha into its output (B329).</summary>
    /// <remarks>
    /// **Per shader, because each gates it on a different flag.** LightmappedGeneric passes
    /// <c>v.vColor</c> on only under its VERTEXCOLOR combo, set from <c>$vertexcolor</c>
    /// (<c>lightmappedgeneric_dx9_helper.cpp:539</c>, <c>lightmappedgeneric_vs20.fxc:213-232</c>).
    /// UnlitGeneric lerps alpha toward <c>alpha * i.color.a</c> by <c>$vertexalpha</c>
    /// (<c>vertexlitgeneric_dx9_helper.cpp:1472</c>, <c>vertexlit_and_unlit_generic_ps2x.fxc:419</c>).
    /// A lit VertexLitGeneric clears both (<c>vertexlitgeneric_dx9_helper.cpp:454-455</c>).
    /// Modulate takes both by either (<c>bVertexColorOrAlpha</c>, <c>modulate_dx9.cpp:134</c>, <c>unlitgeneric_vs20.fxc:82-84</c>; B1290).
    ///
    /// **A <c>Cable</c> does not, whatever its shader says** (B1211). `cable_ps2x.fxc:50` multiplies by it, and *measured* on TF2 none arrives: a rope's back strip
    /// alone (`rope_rendersolid 0`; <c>cable/cable_back</c>, `$Translucent 1`) is the same picture to the pixel with `rope_smooth_minalpha` and
    /// `rope_smooth_maxalpha` at 0.2 and 0.5, both at 0.25, and both at 0. Why is not read. It writes no depth all the same: a lamp's cone behind it shows over it.
    /// </remarks>
    public bool TakesVertexAlpha =>
        Shader.StartsWith("LightmappedGeneric", StringComparison.OrdinalIgnoreCase) ? Flag("$vertexcolor")
        : (Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase) && Flag("$vertexalpha")) ||
          (IsModulate && !IsDecalModulateShader(Shader) && (Flag("$vertexcolor") || Flag("$vertexalpha")));

    /// <summary>Whether an <c>UnlitGeneric</c> or <c>Cable</c> material multiplies its texture by the vertex colour.</summary>
    /// <remarks>
    /// The <c>VERTEXCOLOR</c> combo, from <c>$vertexcolor</c>: an unlit material has no diffuse lighting, so
    /// <c>if( bDiffuseLighting || bVertexColor ) diffuseLighting = i.color.rgb;</c> makes the vertex colour the whole of
    /// its "lighting" (`vertexlit_and_unlit_generic_ps2x.fxc:345-348`), multiplied into the albedo at `:421`. Without it
    /// <c>diffuseLighting</c> stays one. A sprite trail's ribbon is coloured only through this.
    ///
    /// **The <c>Cable</c> shader takes it unconditionally**: <c>resultColor.xyz = … textureColor.rgb *
    /// i.directionalLightColor.rgb</c> (`cable_ps2x.fxc:49`), whatever the material's flags say — a rope's light values
    /// reach the screen only through the vertex (B477).
    /// </remarks>
    public bool TakesVertexColour =>
        IsCable || (Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase) && Flag("$vertexcolor"));

    /// <summary>
    /// A <c>Cable</c> material's normal map — its <c>$bumpmap</c>, or the parameter's default <c>cable/cablenormalmap</c>
    /// (`cable_dx9.cpp:26`) — bound for every cable (`:111`); null for any other shader (B478).
    /// </summary>
    public string? CableBumpMap => IsCable ? Value("$bumpmap") ?? "cable/cablenormalmap" : null;

    /// <summary>Whether this is a rope's <c>Cable</c> shader, or one of its per-level fallbacks.</summary>
    private bool IsCable => Shader.StartsWith("Cable", StringComparison.OrdinalIgnoreCase);

    /// <summary>The detail texture tiled over the base, without extension, or null.</summary>
    public string? Detail => Value("$detail");

    /// <summary>How many times the detail texture tiles per tile of the base texture.</summary>
    /// <remarks>
    /// **Four by default, not one.** That is Valve's own default from the SHADER_PARAM declaration
    /// in <c>lightmappedgeneric_dx9.cpp</c>, and the helper's comment says the transform is set
    /// unconditionally because "you'll always have a detailscale". Reading the default as one puts
    /// the pattern at a quarter of its frequency on every material that omits the key, which is
    /// invisible without a side-by-side.
    /// </remarks>
    // **Two dimensional, and a scalar broadcasts.** Valve branches on the var's type: a vector supplies U and V
    // independently (a one-component vector's V is the zero the var was filled with), and anything else defined is read
    // as one float, the string var's every component (`VarOf`, B728).
    public (float U, float V) DetailScale => VarOf(Value("$detailscale")) is { } scale ? (scale.X, scale.Y) : (4f, 4f);

    /// <summary>How strongly the detail texture is applied, from zero to one.</summary>
    /// <remarks>
    /// One by default. Zero is the identity for eleven of the twelve combine modes, so reading the
    /// default as zero would disable detail everywhere while still loading the texture and
    /// reporting success.
    /// </remarks>
    public float DetailBlendFactor => Number("$detailblendfactor", 1f);

    /// <summary>Which of the twelve combine modes the detail texture uses.</summary>
    /// <remarks>
    /// **This is not the last word.** If the detail texture's own VTF carries the SSBUMP flag the
    /// engine overrides this with mode 10 or 11 regardless of what the material says, so a caller
    /// has to check the texture before trusting the number.
    /// </remarks>
    public int DetailBlendMode => Integer("$detailblendmode", 0);

    /// <summary>The colour the detail texture is multiplied by before it is combined.</summary>
    /// <remarks>
    /// White by default, which is the multiplicative identity. Both spellings appear in Valve's own
    /// defaults for the same white: <c>[1 1 1]</c> is floats and <c>{255 255 255}</c> is bytes.
    /// </remarks>
    public (float Red, float Green, float Blue) DetailTint => Colour("$detailtint");

    /// <summary>The texture whose red and green shape a two-texture material's blend edge, without extension, or null.</summary>
    /// <remarks>
    /// `$blendmodulatetexture` (`worldvertextransition.cpp:59`, `lightmappedgeneric_dx9.cpp:58`): see
    /// <see cref="BlendModulation"/>. Its companions `$maskedblending` and `$blendmasktransform` are not read: no
    /// shipped material declares either, and the engine only loads the transform when masked blending is on
    /// (`lightmappedgeneric_dx9_helper.cpp:627-631`).
    /// </remarks>
    public string? BlendModulateTexture => Value("$blendmodulatetexture");

    /// <summary>The normal or self-shadowing bump map, without extension, or null.</summary>
    public string? BumpMap => Value("$bumpmap");

    /// <summary>A blended surface's second bump map, without extension, or null — <c>$bumpmap2</c> (<see cref="SecondBumpMaps"/>).</summary>
    public string? BumpMap2 => Value("$bumpmap2");

    /// <summary>Whether the bump map stores three light weights rather than a direction.</summary>
    /// <remarks>
    /// **Two textures that look alike and decode completely differently.** An ordinary normal map
    /// stores a direction, decoded as <c>xyz * 2 - 1</c> and used in squared dot products against
    /// the basis. A self-shadowing one already holds three weights and is sampled raw. Applying the
    /// signed decode to an ssbump sends a flat 128 to zero and the surface goes black exactly where
    /// it should be evenly lit.
    ///
    /// **Not the last word**, the same way <c>$detailblendmode</c> is not: the texture's own
    /// <c>TEXTUREFLAGS_SSBUMP</c> says so as well, and on cp_process_final the two agree on all 13
    /// of the materials that use one. The flag is data and this is a declaration, so a caller that
    /// has the texture should prefer the flag.
    /// </remarks>
    public bool IsSelfShadowingBump => Flag("$ssbump");

    /// <summary>Whether parts of the surface light themselves.</summary>
    /// <remarks>
    /// **Masked by the base texture's alpha**, so a self-illuminated material must keep its alpha
    /// channel through upload even though it is otherwise opaque:
    ///
    /// <code>
    /// float3 selfIllumComponent = g_SelfIllumTint * albedo.xyz;
    /// diffuseComponent = lerp( diffuseComponent, selfIllumComponent, baseColor.a );
    /// </code>
    ///
    /// Alpha one is fully unlit, alpha zero is normally lit — so flattening the channel to opaque
    /// makes the whole surface glow rather than just the lamp in the middle of it.
    /// </remarks>
    public bool IsSelfIlluminated =>
        Flag("$selfillum") &&

        // `if ( bVertexLitGeneric ) … else CLEAR_FLAGS( MATERIAL_VAR_SELFILLUM )` (`vertexlitgeneric_dx9_helper.cpp:141-148`, B991).
        !Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase);

    /// <summary>The colour the self-illuminated part is tinted by.</summary>
    public (float Red, float Green, float Blue) SelfIllumTint => Colour("$selfillumtint");

    /// <summary>The colour and alpha the whole material's output is scaled by.</summary>
    /// <remarks>
    /// **The per-material modulation, from <c>CBaseVSShader::ColorVarsToVector</c>**
    /// (<c>BaseVSShader.cpp:677-698</c>). Every shader that draws anything folds this in; ignoring
    /// it renders a coloured glow as a white one and a half-faded haze at full strength.
    ///
    /// <code>
    /// color.Init( 1.0, 1.0, 1.0, 1.0 );
    /// if ( colorVar != -1 ) { ...vector, else broadcast the float... }
    /// if ( alphaVar != -1 ) color[3] = clamp( s_ppParams[alphaVar]->GetFloatValue(), 0.0f, 1.0f );
    /// </code>
    ///
    /// Three details that are each wrong under the obvious reading:
    ///
    /// - **Alpha is clamped and colour is not.** Deliberate rather than an oversight — the linear
    ///   space variant at line 652 reads <c>color[i] &gt; 1.0f ? color[i] : GammaToLinear(color[i])</c>,
    ///   which only has a meaning for a channel allowed above one. Over-bright modulation is how a
    ///   material is made to glow.
    /// - **<c>$color2</c> multiplies rather than replaces.** <c>BaseShader.h:271</c> states the
    ///   operation on the declaration itself: <c>ApplyColor2Factor( float* ) // (*pColorOut) *= COLOR2</c>.
    /// - **A scalar <c>$color</c> broadcasts.** See <see cref="Colour"/>.
    ///
    /// <c>ComputeModulationColor</c> itself is in the closed shaderlib, so what is reproduced here
    /// is the published conversion it is built on rather than the whole engine path — the render
    /// state it feeds (per-instance colour, alpha from a fading entity) is not a material property
    /// and does not belong here.
    /// </remarks>
    public (float Red, float Green, float Blue, float Alpha) Modulation
    {
        get
        {
            (float red, float green, float blue) = Colour("$color");
            (float red2, float green2, float blue2) = Colour("$color2");

            return (
                red * red2,
                green * green2,
                blue * blue2,
                Math.Clamp(Number("$alpha", 1f), 0f, 1f));
        }
    }

    /// <summary>Whether the tint lands only where the base texture's alpha says (B331).</summary>
    /// <remarks>
    /// <c>$blendtintbybasealpha</c>, which is what makes TF2's paint colour a hat's band and not the
    /// whole hat. The shader branches on it:
    ///
    /// <code>
    /// if (bBlendTintByBaseAlpha)
    /// {
    ///     float3 tintedColor = albedo * g_DiffuseModulation.rgb;
    ///     tintedColor = lerp(tintedColor, g_DiffuseModulation.rgb, g_fTintReplacementControl);
    ///     albedo = lerp(albedo, tintedColor, baseColor.a);
    /// }
    /// else
    ///     albedo = albedo * g_DiffuseModulation.rgb;
    /// </code>
    ///
    /// <c>skin_ps20b.fxc:317-326</c>. The mask is the base texture's OWN alpha rather than the
    /// modulated one, and the two differ as soon as a material names <c>$alpha</c>.
    ///
    /// **Self-illumination wins where both are asked for**, which is a shader limit rather than an
    /// art decision: <c>bBlendTintByBaseAlpha = IsBoolSet( … ) &amp;&amp; !bHasSelfIllum; // Pixel
    /// shader can't do both BLENDTINTBYBASEALPHA and SELFILLUM, so let selfillum win</c>
    /// (<c>skin_dx9_helper.cpp:269</c>), and the shader declares
    /// <c>SKIP: ( $BLENDTINTBYBASEALPHA ) &amp;&amp; ( $SELFILLUM )</c> so the combination cannot
    /// even be compiled. Reproduced here rather than left to the renderer, because a material
    /// asking for both is a question about the MATERIAL.
    /// </remarks>
    public bool TintsByBaseAlpha => Flag("$blendtintbybasealpha") && !IsSelfIlluminated;

    /// <summary>How much the tint REPLACES the albedo rather than multiplying into it.</summary>
    /// <remarks>
    /// <c>$blendtintcoloroverbase</c>, Valve's <c>g_fTintReplacementControl</c>, lerping between the
    /// two in the branch quoted on <see cref="TintsByBaseAlpha"/>. **Zero by default and zero on
    /// TF2's cosmetics**, which keeps the texture's detail visible under the colour; one paints the
    /// masked region flat.
    /// </remarks>
    public float TintOverBase => Number("$blendtintcoloroverbase", 0f);

    /// <summary><c>$color</c> alone, the factor <c>$color2</c> is multiplied against (B330).</summary>
    /// <remarks>
    /// **Carried separately because a proxy REPLACES `$color2` and not the product.** TF2's paint
    /// chain ends `SelectFirstIfNonZero( $colortint_tmp, $colortint_base ) -> $color2`, so the
    /// modulation a painted item draws with is `$color * paint` — and this project's
    /// <see cref="Modulation"/> is the resting product of the two, which cannot be taken apart
    /// afterwards without dividing by a value that is legally zero.
    ///
    /// White where the material names none, which is Valve's initialisation:
    /// <c>color.Init( 1.0, 1.0, 1.0, 1.0 )</c>.
    /// </remarks>
    public (float Red, float Green, float Blue) ColourFactor => Colour("$color");

    /// <summary><c>$color2</c> alone, or null where <see cref="Modulation"/> already is it, the material naming no <c>$color</c>.</summary>
    /// <remarks>What a model's draw keeps: it writes the entity's own color over <c>$color</c> (B974).</remarks>
    public (float Red, float Green, float Blue)? SecondColourFactor => ColourFactor is (1f, 1f, 1f) ? null : Colour("$color2");

    /// <summary>The colour a tintable item wears when it is NOT painted (B330).</summary>
    /// <remarks>
    /// <c>$colortint_base</c>, the second input to the `SelectFirstIfNonZero` every tintable TF2
    /// item pairs with `ItemTintColor`. Shipped materials initialise `$color2` to the same value, so
    /// the resting modulation already carries it — this is here so the proxy chain can be run as the
    /// chain rather than as an assumption about that initialisation holding.
    ///
    /// Null when the material names none, which is every material that is not tintable.
    /// </remarks>
    /// <summary>The transform a material applies to its base texture's coordinates (B332).</summary>
    /// <remarks>
    /// <c>$basetexturetransform</c>, whose packed string form the parameter's own declared default
    /// states: <c>"center .5 .5 scale 1 1 rotate 0 translate 0 0"</c>, in 53 shaders. Null when the
    /// material names none, which is nearly all of them — and null rather than the identity string
    /// so a census can tell "not asked for" from "asked for and neutral".
    /// </remarks>
    public string? BaseTextureTransform => Value("$basetexturetransform");

    /// <summary>The same for the second texture, where a shader has one.</summary>
    /// <remarks>
    /// <c>$texture2transform</c>. Both are applied to the SAME incoming coordinate, which is what
    /// lets one texture hold still while the other moves.
    /// </remarks>
    public string? SecondTextureTransform => Value("$texture2transform");

    public (float Red, float Green, float Blue)? TintBase =>
        Value("$colortint_base") is null ? null : Colour("$colortint_base");

    /// <summary>Whether the modulation is anything other than the identity.</summary>
    /// <remarks>
    /// Asked so a renderer can skip the work for the overwhelming majority of materials that name
    /// no colour, and so the census can report the parameter as consumed only where it is.
    /// </remarks>
    public bool IsModulated => Modulation is not (1f, 1f, 1f, 1f);

    /// <summary>The cubemap or texture this material reflects, or null.</summary>
    /// <remarks>
    /// **After a map is compiled this is a concrete texture name, never the literal
    /// <c>env_cubemap</c>.** vbsp's <c>PatchEnvmapForMaterialAndDependents</c>
    /// (<c>vbsp/cubemap.cpp:531</c>) rewrites it, and only for a material whose original value IS
    /// <c>env_cubemap</c>:
    ///
    /// <code>
    /// bool bShouldPatchEnvCubemap = DoesMaterialHaveKeyValuePair( pMaterialName, "$envmap", "env_cubemap" );
    /// ...
    /// pPatchInfo[nPatchCount].m_pKey = "$envmap";
    /// pPatchInfo[nPatchCount].m_pRequiredOriginalValue = "env_cubemap";
    /// pPatchInfo[nPatchCount].m_pValue = pCubemapTexture;
    /// </code>
    ///
    /// So the map has already done the assignment: a face's material names the exact baked cubemap
    /// it reflects, and no nearest-by-position search is needed at load. A material still reading
    /// <c>env_cubemap</c> after resolution was NOT patched — it sits where the compiler found no
    /// cubemap to bind, which is a real state rather than a decode failure.
    ///
    /// A material naming a specific texture is deliberately left alone by vbsp ("Do *NOT* patch the
    /// material if there is an $envmap specified and it's not 'env_cubemap'"), so a stock skybox
    /// reflection survives compilation unchanged.
    /// </remarks>
    public string? EnvMap => Value("$envmap");

    /// <summary>Whether the material asks for the map's own baked reflection.</summary>
    /// <remarks>
    /// True only for an UNPATCHED material, which on a compiled map means one the compiler bound to
    /// no cubemap. Distinguished from <see cref="EnvMap"/> being null, which means the material
    /// reflects nothing at all.
    /// </remarks>
    public bool WantsMapCubemap =>
        string.Equals(EnvMap, "env_cubemap", StringComparison.OrdinalIgnoreCase);

    /// <summary>The colour the reflection is multiplied by.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( ENVMAPTINT, SHADER_PARAM_TYPE_COLOR, "[1 1 1]", "envmap tint" )</c>. The
    /// default falls out of <see cref="Colour"/> returning white for an absent key, so a material
    /// naming no tint reflects the cubemap unchanged.
    /// </remarks>
    public (float Red, float Green, float Blue) EnvMapTint => Colour("$envmaptint");

    /// <summary>How much the reflection is pushed toward its own square.</summary>
    /// <remarks>
    /// **Zero is normal**, which is the opposite way round from <see cref="EnvMapSaturation"/> and
    /// is why the two are documented together. Valve's help text says it outright:
    /// <c>"contrast 0 == normal 1 == color*color"</c> (<c>lightmappedgeneric_dx9.cpp:42</c>), and
    /// the shader is a lerp toward the end that is not the default:
    ///
    /// <code>
    /// HALF3 specularLightingSquared = specularLighting * specularLighting;
    /// specularLighting = lerp( specularLighting, specularLightingSquared, g_EnvmapContrast );
    /// </code>
    /// </remarks>
    public float EnvMapContrast => Number("$envmapcontrast", 0f);

    /// <summary>How much colour the reflection keeps.</summary>
    /// <remarks>
    /// **One is normal**, where zero is greyscale — <c>"saturation 0 == greyscale 1 == normal"</c>
    /// (<c>lightmappedgeneric_dx9.cpp:43</c>). So this defaults high and
    /// <see cref="EnvMapContrast"/> defaults low, and an implementation defaulting both to the same
    /// number is wrong in one direction or the other for every material on the map.
    ///
    /// <code>
    /// HALF3 greyScale = dot( specularLighting, HALF3( 0.299f, 0.587f, 0.114f ) );
    /// specularLighting = lerp( greyScale, specularLighting, g_EnvmapSaturation );
    /// </code>
    ///
    /// The weights are Rec.601 luma rather than a third each. They sum to one, so a grey reflection
    /// is unchanged either way — which is exactly why an average passes a casual check and greens
    /// what should stay red.
    ///
    /// **A vector is legal** (B720 review): VertexLitGeneric reads it per channel, `GetVecValue( …, 3 )`
    /// (`vertexlitgeneric_dx9_helper.cpp:1088-1090`), and 23 shipped materials write one. The shader here takes one
    /// saturation, so the first channel stands for all three; every shipped vector is uniform.
    /// </remarks>
    public float EnvMapSaturation =>
        Value("$envmapsaturation") is { } text && TryVectorBody(text.Trim(), out _, out _)
            ? Colour("$envmapsaturation").Red
            : Number("$envmapsaturation", 1f);

    /// <summary>How much of the reflection survives at a head-on viewing angle.</summary>
    /// <remarks>
    /// **One is a mirror and means NO Fresnel falloff, which is the default.** Valve's own
    /// description is the clearest statement of it —
    /// <c>SHADER_PARAM( FRESNELREFLECTION, SHADER_PARAM_TYPE_FLOAT, "1.0", "1.0 == mirror,
    /// 0.0 == water" )</c> (<c>lightmappedgeneric_dx9.cpp:44</c>).
    ///
    /// The shader computes Schlick and then remaps it by this value
    /// (<c>lightmappedgeneric_ps2_3_x.h:530</c>):
    ///
    /// <code>
    /// HALF fresnel = 1.0 - dot( worldSpaceNormal, eyeVect );
    /// fresnel = pow( fresnel, 5.0 );
    /// fresnel = fresnel * g_OneMinusFresnelReflection + g_FresnelReflection;
    /// </code>
    ///
    /// with the pair packed as <c>[ 0, 0, 1-R(0), R(0) ]</c>
    /// (<c>lightmappedgeneric_dx9_helper.cpp:728</c>). So the whole term is
    /// <c>schlick * (1 - R) + R</c>, and at the default R = 1 it is the constant 1 — the Schlick
    /// factor is computed and discarded.
    ///
    /// **This is the parameter whose absence made every reflection here far too dark.** Applying
    /// Schlick unconditionally attenuates a surface viewed head-on to a few percent, which on a
    /// flat capture-point disc seen from standing height is indistinguishable from no reflection.
    ///
    /// **It does not apply to models at all.** <c>VertexLitGeneric</c>'s envmap block has no Fresnel
    /// term of any kind, so a model reflects at full strength whatever this says — see
    /// <c>EnvmapConformanceTests.Envmap_AModelsReflection_HasNoFresnelTermAtAll</c>.
    /// </remarks>
    public float FresnelReflection => Number("$fresnelreflection", 1f);

    /// <summary>Whether the material draws a specular highlight from the light.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( PHONG, SHADER_PARAM_TYPE_BOOL, "0", "enables phong lighting" )</c>. Setting
    /// it on a <c>VertexLitGeneric</c> material routes it to the <b>Skin</b> shader, which is where
    /// every phong parameter is actually read — which is why <c>$envmapfresnel</c> is declared on
    /// <c>VertexLitGeneric</c> and consumed by <c>skin_dx9_helper</c>.
    /// </remarks>
    public bool HasPhong => Flag("$phong");

    /// <summary>Whether a model drawing this material is flagged <c>STUDIOHDR_FLAGS_USES_BUMPMAPPING</c> when it loads.</summary>
    /// <remarks>
    /// *Read in disassembly*, <c>studiorender.dll FUN_180057da0</c>, once per texture of the model:
    ///
    /// <code>
    /// $bumpmap found, defined, and the material needs a tangent space   -> flags |= 0x80
    /// $phong   found, defined, and its integer value is not zero        -> flags |= 0x80
    /// </code>
    ///
    /// **The second line is why a phong prop with no bump map is not vertex lit**: the flag takes the whole model off
    /// its baked colours (<see cref="StudioModelFlags.UsesBumpmapping"/>). A defined <c>$bumpmap</c> is what gives a
    /// <c>VertexLitGeneric</c> or <c>UnlitGeneric</c> material its tangent space
    /// (<c>vertexlitgeneric_dx9_helper.cpp:173-178</c>); *interpolated* for any other shader that declares one.
    ///
    /// **This is the answer at the default settings; the switches move it for two kinds of material (B720).** The
    /// tangent-space question is the material's <c>MATERIAL_VAR2_NEEDS_TANGENT_SPACES</c> after its init
    /// (<c>materialsystem.dll</c> <c>FUN_180008ac0</c>, vtable +0xb8: <c>$flags2</c> bit 6). Under <c>mat_bumpmap 0</c> the
    /// generic params pass sets it only for a light warp (<c>:174-184</c>), so a bumped material with no warp and no
    /// <c>$phong</c> stops flagging the model. <c>$phong</c> survives <c>mat_phong 0</c> everywhere but
    /// <c>$basemapalphaphongmask 1</c>, because the params pass asks `WantsSkinShader` before any texture loads
    /// (<c>:105-116</c>). A switch change reloads every model, so the flag follows the switches live
    /// (<see cref="MarksModelBumpMappedUnder"/>).
    /// </remarks>
    public bool MarksModelBumpMapped => MarksModelBumpMappedUnder(bumpMapping: true, phong: true);

    /// <summary>
    /// <see cref="MarksModelBumpMapped"/> under <c>mat_bumpmap</c> and <c>mat_phong</c>: a defined <c>$bumpmap</c> marks the
    /// model while bump mapping is on or a light warp gives the material its tangent space anyway
    /// (<c>vertexlitgeneric_dx9_helper.cpp:174-184</c>); <c>$phong</c> marks it unless <c>mat_phong 0</c> meets
    /// <c>$basemapalphaphongmask 1</c> (<c>:105-116</c>).
    /// </summary>
    /// <param name="bumpMapping"><c>mat_bumpmap</c>.</param>
    /// <param name="phong"><c>mat_phong</c>.</param>
    /// <returns>Whether the model is flagged <c>STUDIOHDR_FLAGS_USES_BUMPMAPPING</c>.</returns>
    public bool MarksModelBumpMappedUnder(bool bumpMapping, bool phong) =>
        (BumpMap is not null && (bumpMapping || LightWarpTexture is not null))
        || (HasPhong && (phong || !BaseMapAlphaPhongMaskIsOne));

    /// <summary>Whether a <c>VertexLitGeneric</c> material is drawn by the skin shader rather than the generic one.</summary>
    /// <remarks>
    /// `WantsSkinShader`, <c>vertexlitgeneric_dx9_helper.cpp:38-59</c>: <c>$phong</c> on, and then either a light warp
    /// texture, or <c>$basemapalphaphongmask 1</c>, or a bump map to take the mask from. *Read from published source.*
    /// The textures are tested as declared here, where the engine asks whether they loaded.
    ///
    /// **It decides more than the highlight.** The skin shader's diffuse is always half-Lambert — the literal
    /// <c>true</c> in its <c>PixelShaderDoLighting</c> call (<c>skin_ps20b.fxc:220-222</c>) — whatever
    /// <c>$halflambert</c> says, and it reads no baked vertex colour at all (the zero and <c>false</c> on :221).
    /// </remarks>
    public bool UsesSkinShader =>
        HasPhong && (LightWarpTexture is not null || BaseMapAlphaPhongMaskIsOne || BumpMap is not null);

    /// <summary>
    /// <c>$basemapalphaphongmask</c> read as `WantsSkinShader` reads it, <c>GetIntValue() != 1</c>
    /// (<c>vertexlitgeneric_dx9_helper.cpp:49</c>): exactly one, where <see cref="UsesBaseMapAlphaAsPhongMask"/> is any non-zero.
    /// </summary>
    public bool BaseMapAlphaPhongMaskIsOne => Integer("$basemapalphaphongmask", 0) == 1;

    /// <summary>Whether this material marks a surface rather than being one.</summary>
    /// <remarks>
    /// <c>$decal</c> sets <c>MATERIAL_VAR_DECAL</c> (<c>imaterial.h:372</c>), and cp_process's wall
    /// stripes carry it — <c>concrete/stripe_blue</c>, <c>overlays/stripe_red</c> and
    /// <c>signs/team_blue</c> all declare <c>"$decal" "1"</c> on a <c>LightmappedGeneric</c> shader.
    ///
    /// **What the flag causes is not settled from published source.** Both places the SDK reads it
    /// — <c>lightmappedgeneric_dx9_helper.cpp:155</c> and <c>BaseVSShader.cpp:2134</c> — only set
    /// <c>MATERIAL_VAR_NO_DEBUG_OVERRIDE</c> with it, and whatever else the engine does with it is
    /// in the closed surface renderer. So this reports the flag; the renderer decides what a
    /// marking needs, and records its reasoning where it does (B135).
    /// </remarks>
    public bool IsDecal => Flag("$decal");

    /// <summary><c>$ignorez</c>, <c>MATERIAL_VAR_IGNOREZ</c>: drawn with no depth test and no depth write.</summary>
    /// <remarks>Read today only for the studio render's wireframe material (B788).</remarks>
    public bool IgnoresZ => Flag("$ignorez");

    /// <summary>Whether the material carries a rim light along its silhouette.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( RIMLIGHT, SHADER_PARAM_TYPE_BOOL, "0", "enables rim lighting" )</c>.
    ///
    /// **It only means anything alongside <see cref="HasPhong"/>**, and that is a property of the
    /// engine's dispatch rather than a simplification: rim lighting is implemented in the Skin
    /// shader, which <c>VertexLitGeneric</c> reaches only when <c>$phong</c> is set. A material
    /// asking for a rim and no phong gets neither. Measured on cp_process: 330 materials declare
    /// <c>$phong</c> and 301 declare <c>$rimlight</c>.
    /// </remarks>
    public bool HasRimLight => Flag("$rimlight");

    /// <summary>The authored lighting ramp this material reads instead of a linear falloff.</summary>
    /// <remarks>
    /// <c>$lightwarptexture</c>, a one-dimensional texture the engine looks up with the diffuse
    /// term. **308 of cp_process's materials name one**, and it is a large part of why TF2 reads as
    /// illustrated rather than photographed: the artist draws the falloff curve rather than
    /// accepting Lambert's.
    ///
    /// Two things about its use are easy to miss, both in <c>DiffuseTerm</c>
    /// (<c>common_vertexlitgeneric_dx9.h:86</c>): the half-Lambert SQUARE is skipped when a warp is
    /// present, because the ramp carries that curve already; and the lookup is DOUBLED, so a
    /// mid-grey ramp is neutral rather than a white one.
    /// </remarks>
    public string? LightWarpTexture => Value("$lightwarptexture");

    /// <summary>A texture replacing the base map's alpha as the self-illumination mask.</summary>
    /// <remarks>
    /// <c>$selfillummask</c>, and Valve's own description of it is the whole definition:
    /// <c>"If we bind a texture here, it overrides base alpha (if any) for self illum"</c>
    /// (<c>vertexlitgeneric_dx9.cpp:62</c>). The shader states it as one line —
    ///
    /// <code>
    /// float3 vSelfIllumMask = tex2D( SelfIllumMaskSampler, i.baseTexCoord.xy );
    /// vSelfIllumMask = lerp( baseColor.aaa, vSelfIllumMask, g_SelfIllumMaskControl );
    /// diffuseComponent = lerp( diffuseComponent, g_SelfIllumTint * albedo, vSelfIllumMask );
    /// </code>
    ///
    /// (<c>vertexlit_and_unlit_generic_ps2x.fxc:441-443</c>) — so the mask is not a new mechanism,
    /// it is the base alpha's replacement in one that already exists. Sampled on the BASE texture's
    /// coordinates, not its own set.
    ///
    /// **It has no effect without <c>$selfillum</c>**, which the helper gates on explicitly
    /// (<c>vertexlitgeneric_dx9_helper.cpp:289</c>). 53 of the 30,684 materials TF2 ships declare
    /// one, and every one of those declares it inside a <c>&gt;=DX90</c> block — which is why it
    /// became visible only once those blocks were read (B326, B327).
    /// </remarks>
    public string? SelfIllumMask => Value("$selfillummask");

    /// <summary>How tightly the rim hugs the silhouette; higher is a thinner edge.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( RIMLIGHTEXPONENT, SHADER_PARAM_TYPE_FLOAT, "4.0", … )</c>, which nothing applies: unset it is 0 (<see cref="PhongBoost"/>),
    /// so 1 by the clamp below.
    ///
    /// **Clamped to at least one, which we were not doing** (B334). The helper is explicit about
    /// it and says why in as many words:
    ///
    /// <code>
    /// vSpecularTint[3] = params[info.m_nRimLightPower]-&gt;GetFloatValue();
    /// vSpecularTint[3] = max(vSpecularTint[3], 1.0f);	// Make sure this is at least 1
    /// </code>
    ///
    /// (<c>skin_dx9_helper.cpp:843-844</c>.) Below one the exponent opens the rim out into a wash
    /// across the whole lit side rather than a line along the silhouette, and at zero
    /// <c>pow(x, 0)</c> is 1 — a uniform flood of rim colour over the entire model.
    /// </remarks>
    public float RimLightExponent => Math.Max(Number("$rimlightexponent", 0f), 1f);

    /// <summary>How much of the surroundings the rim picks up.</summary>
    /// <remarks>
    /// `$rimlightboost`, 0 where unset (<see cref="PhongBoost"/>). It scales the half
    /// of the rim that comes from the ambient cube rather than from the light —
    /// <c>(vRimAmbientCubeColor * g_fRimBoost) * saturate(fRimMultiply * worldSpaceNormal.z)</c> —
    /// so it is what makes a model pick up its surroundings on the edge with no direct light on it.
    /// </remarks>
    public float RimLightBoost => Number("$rimlightboost", 0f);

    /// <summary>How tight the highlight is; higher is smaller and sharper.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( PHONGEXPONENT, SHADER_PARAM_TYPE_FLOAT, "5.0", … )</c>, and **that declared
    /// default is not the one the shader uses** (B334). This answered 5 for a material stating no
    /// exponent, which is what the parameter declares and what nothing reads.
    ///
    /// The helper writes <c>-1</c> and replaces it only when the VMT states a value ABOVE zero
    /// (<c>skin_dx9_helper.cpp:815-828</c>), and with no <c>$phongexponenttexture</c> it binds
    /// <c>TEXTURE_WHITE</c> to that sampler (<c>:560-567</c>). The shader then takes its other
    /// branch:
    ///
    /// <code>
    /// fSpecExp = (g_EyePos_SpecExponent.w &gt;= 0.0) ? g_EyePos_SpecExponent.w
    ///                                              : (1.0f + 149.0f * vSpecExpMap.r);
    /// </code>
    ///
    /// With white in the sampler that is <c>1 + 149 × 1</c>, so the effective default is **150** —
    /// a tight point where 5 is a broad wash, a factor of thirty apart. Seven of cp_process's 330
    /// phong materials state no exponent and were all being drawn with the wrong one.
    ///
    /// **A declared default is what the material system would answer, not what the shader uses**,
    /// and the neighbouring <c>$phongtint</c> proves the general point: its declared default is the
    /// nonsensical <c>"5.0"</c> for a VEC3, so if declared defaults reached the shader every phong
    /// material would carry a fivefold white tint.
    ///
    /// See <see cref="PhongExponentFromTexture"/> for the case where a texture supplies it instead.
    /// </remarks>
    public float PhongExponent =>
        StatesAPositivePhongExponent ? Number("$phongexponent", 0f) : ExponentFromWhite;

    /// <summary>What the shader computes when the exponent sampler holds white.</summary>
    /// <remarks>
    /// <c>1.0f + 149.0f * 1.0f</c>. Named rather than written as 150 so the arithmetic that
    /// produces it stays visible beside the branch that produces it.
    /// </remarks>
    private const float ExponentFromWhite = 1f + (149f * 1f);

    /// <summary>Whether the VMT states an exponent the helper would honour.</summary>
    /// <remarks>
    /// Both halves matter. The helper tests <c>IsDefined()</c>, so an absent parameter is not the
    /// declared default here; and it tests <c>fValue &gt; 0.f</c>, so a stated zero is NOT an
    /// exponent of zero but a request for the map.
    /// </remarks>
    private bool StatesAPositivePhongExponent =>
        Value("$phongexponent") is not null && Number("$phongexponent", 0f) > 0f;

    /// <summary>The per-texel exponent map, or null for a material without one.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( PHONGEXPONENTTEXTURE, SHADER_PARAM_TYPE_TEXTURE, … )</c>. Three channels,
    /// three unrelated jobs: red is the exponent, green selects how much of the albedo tints the
    /// highlight, and alpha masks the rim. Sampled on the BASE texture's coordinates
    /// (<c>skin_ps20b.fxc:253</c>), not a set of its own.
    /// </remarks>
    public string? PhongExponentTexture => Value("$phongexponenttexture");

    /// <summary>The multiplier <c>$phongexponentfactor</c> applies to the map, or null.</summary>
    /// <remarks>
    /// <c>fSpecExp = ( 1.0f + g_EyePos_SpecExponent.w * vSpecExpMap.r )</c> under the
    /// <c>PHONG_USE_EXPONENT_FACTOR</c> combo (<c>skin_ps20b.fxc:266</c>) — the material's own
    /// multiplier in place of the fixed 149.
    ///
    /// **It is gated on being non-zero, not on being stated**:
    /// <c>const bool bHasPhongExponentFactor = flPhongExponentFactor != 0.0f;</c>
    /// (<c>skin_dx9_helper.cpp:274</c>), which matters because its declared default IS <c>"0.0"</c>.
    ///
    /// **And it overrides `$phongexponent` outright** rather than losing to it: the helper's
    /// `if ( bHasPhongExponentFactor )` takes the whole branch, so a material stating both a factor
    /// and an exponent uses the factor and the map (<c>:815-817</c>). 60 of the 30,684 materials
    /// TF2 ships state one; the values run to 255 and 75.
    /// </remarks>
    public float? PhongExponentFactor =>
        Number("$phongexponentfactor", 0f) is float factor && factor != 0f ? factor : null;

    /// <summary>Whether the exponent comes from the map's red channel rather than a constant.</summary>
    /// <remarks>
    /// **The constant wins when it is positive**, which is the way round a naive implementation
    /// gets backwards — *"Nonzero value in material overrides map channel"*
    /// (<c>skin_dx9_helper.cpp:825</c>).
    ///
    /// **A stated <see cref="PhongExponentFactor"/> takes the map whatever the exponent says**,
    /// because the helper branches on it first.
    /// </remarks>
    public bool PhongExponentFromTexture =>
        PhongExponentTexture is not null &&
        (PhongExponentFactor is not null || !StatesAPositivePhongExponent);

    /// <summary>Whether the highlight is tinted by the albedo through the map's green channel.</summary>
    /// <remarks>
    /// <c>bHasPhongTintMap = bHasSpecularExponentTexture &amp;&amp; $phongalbedotint != 0</c>
    /// (<c>skin_dx9_helper.cpp:252</c>), and then only when the stated tint is all zeros:
    ///
    /// <code>
    /// if ( (vSpecularTint[0] == 0.0f) &amp;&amp; (vSpecularTint[1] == 0.0f) &amp;&amp; (vSpecularTint[2] == 0.0f) )
    /// {
    ///     if ( bHasPhongTintMap ) vSpecularTint[0] = -1;   // tell the shader to read the map
    ///     else                    vSpecularTint[0..2] = 1; // otherwise just tint with white
    /// }
    /// </code>
    ///
    /// **An all-zero <c>$phongtint</c> is a REQUEST, not a colour**, and one the material leaves out is all zeros (<see cref="PhongBoost"/>):
    /// 371 of the 396 materials TF2 ships that ask this way write none (B1054).
    /// </remarks>
    public bool PhongTintFromAlbedo =>
        PhongExponentTexture is not null &&
        Flag("$phongalbedotint") &&
        PhongTint is null;

    /// <summary>Whether the rim term is masked by the exponent map's alpha.</summary>
    /// <remarks>
    /// <c>bHasRimMaskMap = bHasSpecularExponentTexture &amp;&amp; bHasRimLight &amp;&amp;
    /// $rimmask != 0</c> (<c>skin_dx9_helper.cpp:263</c>). Any one missing leaves
    /// <c>g_RimMaskControl</c> at zero, and <c>lerp(1, a, 0)</c> is 1 — which is why
    /// <c>$rimmask</c> has counted as inert rather than unimplemented for as long as there was no
    /// exponent texture to read.
    /// </remarks>
    public bool MasksRimByExponentAlpha =>
        PhongExponentTexture is not null && HasRimLight && Flag("$rimmask");

    /// <summary>How much of the rim the exponent map's alpha masks — <c>g_RimMaskControl</c>.</summary>
    /// <remarks>
    /// **A float, not a flag**, and the difference is Valve's: the gate is an INTEGER test and the
    /// value written is a FLOAT.
    ///
    /// <code>
    /// bHasRimMaskMap = … &amp;&amp; ( params[info.m_nRimMask]-&gt;GetIntValue() != 0 );
    /// …
    /// vRimMaskControl[0] = bHasRimMaskMap ? params[info.m_nRimMask]-&gt;GetFloatValue() : 0.0f;
    /// </code>
    ///
    /// (<c>skin_dx9_helper.cpp:263, 856</c>), and the shader lerps with it —
    /// <c>lerp( 1.0f, vSpecExpMap.a, g_RimMaskControl )</c>. So <c>$rimmask 2</c> is a legal
    /// over-mask past the alpha, while <c>$rimmask 0.5</c> fails the integer gate outright and
    /// masks nothing. Reading it as a boolean would collapse the first case and get the second
    /// right by accident.
    ///
    /// 1,942 of the shipped materials state one; 1,643 of those say 1.
    /// </remarks>
    public float RimMaskControl =>
        MasksRimByExponentAlpha ? Number("$rimmask", 0f) : 0f;

    /// <summary>How far the highlight is pushed past the light's own brightness.</summary>
    /// <remarks>
    /// <c>SHADER_PARAM( PHONGBOOST, SHADER_PARAM_TYPE_FLOAT, "1.0", "Phong overbrightening factor
    /// (specular mask channel should be authored to account for this)" )</c>. The parenthesis is
    /// the important half: boost and mask are ONE calibration, so applying a mask without its boost
    /// is not "half of the effect", it is a different material.
    ///
    /// **Unset it is 0, and so is every phong parameter here** (B1054): the declared "1.0" is a string for tools, and after the shader's own init
    /// `CShaderSystem::InitShaderParameters` gives each float and vector still undefined a zero (TF2's `materialsystem.dll` of 2026-12-16, loop
    /// <c>0x1800504ae</c>, jump table <c>0x1800505d4</c>). The helper's own "else 1.0f" (`skin_dx9_helper.cpp:910`) is never reached.
    /// </remarks>
    public float PhongBoost => Number("$phongboost", 0f);

    /// <summary>Whether the phong mask is the base texture's alpha rather than the bump map's.</summary>
    /// <remarks>
    /// <c>"indicates that there is no normal map and that the phong mask is in base alpha"</c>
    /// (<c>vertexlitgeneric_dx9.cpp:59</c>) — so the flag means more than which channel to read.
    /// The shader selects both at once with a lerp (<c>skin_ps20b.fxc:199</c>):
    ///
    /// <code>
    /// tangentSpaceNormal = lerp( 2.0f * normalTexel.xyz - 1.0f, float3(0, 0, 1), g_fBaseMapAlphaPhongMask );
    /// fSpecMask = lerp( normalTexel.a, baseColor.a, g_fBaseMapAlphaPhongMask );
    /// </code>
    ///
    /// **Reading the wrong channel gives a plausible sheen in the wrong places**, which is worse
    /// than no highlight: a base texture's alpha usually holds opacity or a self-illum mask, so the
    /// model shines in whatever pattern that channel happens to carry.
    /// </remarks>
    public bool UsesBaseMapAlphaAsPhongMask => Flag("$basemapalphaphongmask");

    /// <summary>The colour the highlight is multiplied by, or null for none: white, or the albedo's by <see cref="PhongTintFromAlbedo"/>.</summary>
    /// <remarks>
    /// <c>$phongtint</c>. All zeros is none, written or not: "If it's all zeros, there was no constant tint in the vmt"
    /// (<c>skin_dx9_helper.cpp:863-874</c>).
    /// </remarks>
    public (float Red, float Green, float Blue)? PhongTint =>
        Value("$phongtint") is null || Colour("$phongtint") is (0f, 0f, 0f) ? null : Colour("$phongtint");

    /// <summary>
    /// <c>$phongfresnelranges</c>, already encoded the way the shader wants it.
    /// </summary>
    /// <remarks>
    /// **The three numbers in the VMT are not the three the shader reads**, and Valve says so beside
    /// the code (<c>common_vertexlitgeneric_dx9.h:229</c>):
    ///
    /// <code>
    /// // note: vRanges is now encoded as ((mid-min)*2, mid, (max-mid)*2) to optimize math
    /// float f = saturate( 1 - dot( vNormal, vEyeDir ) );
    /// f = f*f - 0.5;
    /// return vRanges.y + (f >= 0.0 ? vRanges.z : vRanges.x) * f;
    /// </code>
    ///
    /// Encoded here rather than in the renderer because it is a property of the parameter, and
    /// because passing the raw triple is silently wrong rather than obviously wrong: at the default
    /// <c>[0 0.5 1]</c> a head-on surface returns 0.5 instead of 0, so the highlight never fades out
    /// and every model wears a uniform sheen.
    /// </remarks>
    public (float Low, float Mid, float High) PhongFresnelRanges
    {
        get
        {
            // Zeros where unset, and so no highlight (B1054, `PhongBoost`): "[0  0.5  1]" is the declaration's.
            (float Red, float Green, float Blue) ranges = Value("$phongfresnelranges") is null
                ? (0f, 0f, 0f)
                : Colour("$phongfresnelranges");

            return ((ranges.Green - ranges.Red) * 2f, ranges.Green, (ranges.Blue - ranges.Green) * 2f);
        }
    }

    /// <summary>Whether the base texture's alpha masks the reflection instead of blending.</summary>
    /// <remarks>
    /// **Inverted, and Valve annotated it:** <c>specularFactor *= 1.0 - blendedAlpha; // Reversing
    /// alpha blows!</c> An opaque texel reflects LEAST.
    ///
    /// It also costs the material its transparency, which is the half that is easy to miss — three
    /// lines below, <c>alpha *= baseColor.a</c> is guarded by <c>!bBaseAlphaEnvmapMask</c>, because
    /// the alpha channel has been spent on the mask and cannot also mean opacity.
    /// </remarks>
    public bool UsesBaseAlphaAsEnvMapMask =>
        Flag("$basealphaenvmapmask") && !UsesNormalMapAlphaAsEnvMapMask;

    /// <summary>
    /// <c>$basealphaenvmapmask</c> as written, before any init clears it; whether it survives depends on the params pass
    /// (B720 review), which <see cref="UsesBaseAlphaAsEnvMapMask"/> approximates for one of them.
    /// </summary>
    public bool HasBaseAlphaEnvMapMaskFlag => Flag("$basealphaenvmapmask");

    /// <summary>Whether the bump map's alpha masks the reflection.</summary>
    /// <remarks>
    /// **The mask TF2's models use, and its sense is the OPPOSITE of
    /// <see cref="UsesBaseAlphaAsEnvMapMask"/>.** Not inverted:
    ///
    /// <code>
    /// if ( bNormalMapAlphaEnvmapMask )
    ///     specularFactor = normalTexel.a;
    /// </code>
    ///
    /// (<c>vertexlit_and_unlit_generic_bump_ps2x.fxc:169</c>, and
    /// <c>specularFactor *= vNormal.a</c> in <c>lightmappedgeneric_ps2_3_x.h</c>).
    /// An alpha of 1 reflects MOST, where an opaque texel
    /// under the base-alpha mask reflects least. Implementing this with the other's sense puts the
    /// shine exactly where the artist masked it out.
    ///
    /// **A bumped material cannot use the base-alpha mask at all**, which is why models use this
    /// one. <c>lightmappedgeneric_dx9_helper.cpp:197</c> warns and drops the envmap outright when a
    /// material has a normal map and <c>$basealphaenvmapmask</c>, and clears that flag when this one
    /// is set — which is what the guard on the property above reproduces. The three masks are
    /// mutually exclusive by construction: the shader declares
    /// <c>SKIP: $NORMALMAPALPHAENVMAPMASK &amp;&amp; $BASEALPHAENVMAPMASK</c>.
    /// </remarks>
    public bool UsesNormalMapAlphaAsEnvMapMask => Flag("$normalmapalphaenvmapmask");

    /// <summary>
    /// <c>$envmapfresnel</c> — "Degree to which Fresnel should be applied to env map" (<c>vertexlitgeneric_dx9.cpp:61</c>),
    /// zero unless set (<c>skin_dx9_helper.cpp:114-117</c>). Read by the skin shader alone; not clamped, and three
    /// shipped materials write it negative.
    /// </summary>
    public float EnvMapFresnel => Number("$envmapfresnel", 0f);

    /// <summary>
    /// The reflection mask the skin shader applies, or null where the material does not draw with it —
    /// <c>VertexLitGeneric</c> draws with it where <see cref="UsesSkinShader"/> (<c>vertexlitgeneric_dx9_helper.cpp:1515</c>).
    /// </summary>
    /// <remarks>
    /// The rule and its citation: <see cref="ModelMaterialShading.SkinEnvMapMask"/> (B521). A <c>$phong</c> material the
    /// skin shader does not want is drawn by the generic path at every setting, so its own flags mask it (B720).
    /// </remarks>
    public EnvMapMask? SkinEnvMapMask =>
        UsesSkinShader && Shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase)
            ? ModelMaterialShading.SkinEnvMapMask(
                UsesNormalMapAlphaAsEnvMapMask,
                UsesBaseMapAlphaAsPhongMask,
                Flag("$invertphongmask"),
                IsSelfIlluminated && HasSelfIllumFresnel)
            : null;

    /// <summary><c>$selfillumfresnel</c> set, as written; whether <c>$selfillum</c> survives the inits beside it is the caller's.</summary>
    public bool HasSelfIllumFresnel => Flag("$selfillumfresnel");

    /// <summary><c>$selfillumfresnelminmaxexp</c>, whose default is 0, 1, 1 (`skin_dx9_helper.cpp:104-107`, B991).</summary>
    public (float Min, float Max, float Exponent) SelfIllumFresnelMinMaxExp =>
        Value("$selfillumfresnelminmaxexp") is null ? (0f, 1f, 1f) : Colour("$selfillumfresnelminmaxexp");

    /// <summary>Whether <c>$selfillum</c> survives the shader's init over its base texture (B991).</summary>
    /// <param name="baseHasAlpha">Whether the base texture carries alpha flags.</param>
    /// <returns>False where the init clears it.</returns>
    /// <remarks>
    /// "No alpha channel in any of the textures? No self illum": the model shader keeps it over a base with none only for a
    /// Fresnel or a mask of its own (`vertexlitgeneric_dx9_helper.cpp:290-303`, `skin_dx9_helper.cpp:146-160`), and
    /// LightmappedGeneric never does (`lightmappedgeneric_dx9_helper.cpp:211-218`).
    /// </remarks>
    public bool SelfIlluminatesOver(bool baseHasAlpha) =>
        IsSelfIlluminated &&
        (baseHasAlpha ||
            (Shader.StartsWith("VertexLitGeneric", StringComparison.OrdinalIgnoreCase) && (HasSelfIllumFresnel || SelfIllumMask is not null)));

    /// <summary>Whether this is a tool material the player never sees.</summary>
    /// <remarks>
    /// A second line of defence behind the surface flags. A map can paint a nodraw-ish material
    /// without the flag, and drawing one puts a solid slab across the map.
    /// </remarks>
    public bool IsTool => Shader.StartsWith("UnlitGeneric", StringComparison.OrdinalIgnoreCase) &&
        Value("%compilenodraw") is "1";

    /// <summary>Reads any key.</summary>
    /// <param name="key">Key name, matched case-insensitively, including the leading <c>$</c>.</param>
    /// <returns>The value, or null.</returns>
    public string? Value(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return _values.TryGetValue(key, out string? value) ? value : null;
    }

    /// <summary>Every parameter this material declares.</summary>
    /// <remarks>
    /// **For reporting what a material asked for**, which is a different question from what it
    /// got. A viewer that logs only failures reads clean while every material quietly falls back
    /// on an effect nobody implemented — the case that hid <c>$envmap</c> on a quarter of a map
    /// (B55) behind an hour of searching.
    ///
    /// The shader name is deliberately not in here: it is <see cref="Shader"/>, and folding it in
    /// would make a census of parameters count something that is not one.
    /// </remarks>
    public IReadOnlyCollection<string> Keys => _values.Keys;

    /// <summary>Every declared parameter that reads as a number, for the proxy chain (B340).</summary>
    /// <returns>Name to value, with a single number broadcast across three components.</returns>
    /// <remarks>
    /// **A proxy's source is looked up on the MATERIAL, not only among what earlier proxies
    /// wrote** — `pMaterial->FindVar( name, &amp;foundVar, … )` — and a material's declared constants
    /// are exactly what that finds. `dec18_dumb_bell.vmt` multiplies `$saturatedTint` by
    /// `$tintMulti`, and `$tintMulti` is the declared constant `"10"`: a chain seeded only from
    /// proxy outputs cannot find it and drops the operation.
    ///
    /// **The value's SHAPE is its type, which is Source's own rule.** `{ 111 78 41 }` is a
    /// 0-255 colour and is divided by 255; `[0 0 0]` is a float vector used as written; a bare
    /// number is a float var, and `CBaseVSShader::ColorVarsToVector` broadcasts it across three
    /// components rather than treating it as red alone (`BaseVSShader.cpp:681-690`). All three
    /// forms appear in that one material.
    ///
    /// **Textures and flags are skipped rather than guessed at.** A value that is not a number —
    /// a path, a shader name — has no numeric meaning, and including it as zero would let a proxy
    /// read a texture path as a colour.
    /// </remarks>
    public IReadOnlyDictionary<string, (float Red, float Green, float Blue)> NumericValues()
    {
        Dictionary<string, (float Red, float Green, float Blue)> values =
            new(StringComparer.OrdinalIgnoreCase);

        foreach (string key in _values.Keys)
        {
            // Not a number — a texture path, a shader name, anything else a VMT carries — is left out: a texture var is
            // not a string var once its shader loads it, and a proxy reading it as a float gets nothing useful. A vector
            // the engine makes a var of, or text that starts with a number, is in (`VarOf`, B728).
            string text = _values[key];

            if (VarOf(text) is not { } value)
            {
                continue;
            }

            LeadingDouble(text, out int consumed);

            if (consumed > 0 || text.AsSpan().TrimStart(" \t") is ['[' or '{', ..])
            {
                values[key] = (value.X, value.Y, value.Z);
            }
        }

        return values;
    }

    /// <summary>Strips a platform condition from a key, leaving the parameter it qualifies.</summary>
    /// <remarks>
    /// **A VMT key may be prefixed with the platform it applies to** — <c>360?$color2</c> sets
    /// <c>$color2</c> on Xbox 360 and nothing anywhere else. Reading the whole string as a name
    /// invents a parameter that no shader has ever declared, and loses the real one: five materials
    /// on cp_process_final carry <c>360?$color2</c>, and their <c>$color2</c> was simply not there.
    ///
    /// Found by <c>AssetCoverageConformanceTests</c> on its first run, which reported
    /// <c>360?$color2</c> as an unimplemented parameter. It is not unimplemented; it was misparsed.
    /// A census is only as good as the names going into it, and this is the second time a
    /// substring problem has produced a plausible wrong number here — the first was counting
    /// <c>$envmaptint</c> as <c>$envmap</c> (B55).
    ///
    /// **The test is evaluated, as the material system evaluates it** (B524). *Read in disassembly*, the material-var
    /// parse in `materialsystem.dll` (`0x180008d20`, the function holding the strings `lowfill`, `hdr`, `srgb`, `ldr`,
    /// `360` and "unrecognized conditional test %s in %s"):
    ///
    /// <code>
    /// name before '?', a leading '!' negates;  a '?' at the very start is no test
    /// fails = true
    /// lowfill: fails = !config.reduceFillrate        hdr:  fails = !GetHDREnabled()
    /// srgb:    fails = !hardware-&gt;[vtable 0x1f8]()    ldr:  fails =  GetHDREnabled()
    /// 360:     fails stays true                      else: Warning( unrecognized ), fails stays true
    /// skip the var when negated != fails
    /// </code>
    ///
    /// This kept every conditioned key whatever its test, on the reasoning that the plain form "usually" follows and
    /// wins. It does not always: 83 shipped keys are a `360?` twin stated AFTER the plain one, so the console's value
    /// was the one drawn — `brutal_eddiehair`'s paint colour among them (`kv-census vmt`).
    ///
    /// *Interpolated:* that the `srgb` call is `UsesSRGBCorrectBlending()` and true on a PC — the name from the same
    /// function as other Source branches publish it, the value from this project's earlier reading of `srgb?$alpha`
    /// (B415). **Fixed here, not asked of a setting:** HDR on, which is how this viewer renders, and
    /// `mat_reducefillrate` off, its default; no shipped material states `hdr?` or `ldr?`.
    /// </remarks>
    /// <param name="key">The key as written, such as <c>360?$color2</c>.</param>
    /// <returns>The parameter it sets, or null when its test fails here and the engine skips it.</returns>
    private static string? Conditioned(string key)
    {
        int question = key.IndexOf('?', StringComparison.Ordinal);

        if (question <= 0)
        {
            return key;
        }

        bool negated = key[0] == '!';
        string test = key[(negated ? 1 : 0)..question];

        // On an HDR PC with the fill rate not reduced, `hdr` and `srgb` hold; `lowfill`, `ldr`, `360` and anything
        // unrecognised fail.
        bool fails = !test.Equals("hdr", StringComparison.OrdinalIgnoreCase) &&
                     !test.Equals("srgb", StringComparison.OrdinalIgnoreCase);

        return negated != fails ? null : key[(question + 1)..];
    }

    /// <summary>Parses a VMT.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <returns>The material.</returns>
    /// <remarks>
    /// **A hand-written scanner, not a regular expression.** A material file is untrusted content
    /// once maps carry their own, and nothing here needs backtracking.
    ///
    /// Comments (<c>//</c>) are skipped, unquoted tokens are accepted — real VMTs contain both —
    /// and nested blocks such as <c>Proxies</c> are read but their keys are not merged, since a
    /// proxy's <c>$basetexture</c> is not the surface's.
    /// </remarks>
    public static VmtMaterial Parse(ReadOnlyMemory<byte> content)
    {
        // **`KeyValues`' own tokens** (B524): a material is loaded by `LoadFromBuffer` before any material rule reads it.
        // The scanner that stood here ended the whole parse at an empty quoted value — `"$detail" ""` — and lost every
        // key after it (200 keys in the shipped materials), and ran a bare token through a quote.
        KeyValuesTokens tokens = new(KeyValuesTokens.Decode(content.Span));

        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        string shader = string.Empty;
        string? pendingKey = null;
        bool pendingHolds = true;
        bool named = false;

        // **The name of every block currently open, not just how many.** Depth alone cannot tell a
        // patch's `replace` block from a `Proxies` block, and the two need opposite treatment: a
        // patch's overrides ARE the material's keys, and a proxy's are emphatically not.
        List<string> blocks = [];

        List<MaterialProxy> proxies = [];
        List<KeyValuePair<string, string>> inserts = [];
        List<KeyValuePair<string, string>> replaces = [];

        // **A parameter written twice keeps its first value** (B1326): "Error! Variable "%s" is multiply defined", and the second is
        // passed over (materialsystem.dll `0x180008d70`). The block for this DirectX level is read before the rest and stands
        // over it, a key with a condition takes the place of one without, and a flag is no variable: each `$translucent` sets it anew.
        HashSet<string> own = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> levels = new(StringComparer.OrdinalIgnoreCase);

        bool Stands(string parameter)
        {
            if (MaterialFlagNames.Contains(parameter) ||
                (blocks.Count == 2 && (blocks[1].Equals("insert", StringComparison.OrdinalIgnoreCase) || blocks[1].Equals("replace", StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }

            bool conditioned = !parameter.Equals(pendingKey, StringComparison.OrdinalIgnoreCase);
            bool first = blocks.Count > 1 ? levels.Add(parameter) : own.Add(parameter) && !levels.Contains(parameter);

            return first || conditioned;
        }

        while (tokens.Next() is { } token)
        {
            if (token.Opens)
            {
                // A block whose key carried a tag that fails here is read and thrown away, as
                // `RecursiveLoadFromBuffer` does.
                if (!pendingHolds)
                {
                    SkipBlock(tokens);
                    pendingKey = null;
                    pendingHolds = true;
                    continue;
                }

                blocks.Add(pendingKey ?? string.Empty);

                // A block opening directly inside Proxies IS a proxy, and its name is the key that
                // introduced it. Created here rather than when its first argument appears, so a
                // proxy written with no arguments still exists — the engine would run it on its
                // defaults.
                if (IsAProxyName(blocks))
                {
                    proxies.Add(new MaterialProxy(blocks[^1]));
                }

                pendingKey = null;
            }
            else if (token.Closes)
            {
                if (blocks.Count > 0)
                {
                    blocks.RemoveAt(blocks.Count - 1);
                }

                pendingKey = null;
                pendingHolds = true;
            }
            else if (blocks.Count == 0)
            {
                // Outside any block: this is the shader name — the first token, empty or not.
                if (!named)
                {
                    shader = token.Text;
                    named = true;
                }
            }
            else if (pendingKey is null)
            {
                pendingKey = token.Text;
                pendingHolds = true;
            }
            else if (token.Conditional)
            {
                // A tag between a key and its value or block.
                pendingHolds = KeyValuesTree.EvaluateConditional(token.Text);
            }
            else
            {
                // A tag straight after the value decides the pair it follows.
                int after = tokens.Position;

                if (tokens.Next() is { Conditional: true } tag)
                {
                    pendingHolds = KeyValuesTree.EvaluateConditional(tag.Text);
                }
                else
                {
                    tokens.Position = after;
                }

                // A pair whose tag fails was dropped by `KeyValues` before the material ever saw it.
                bool surface = pendingHolds && (DescribesTheSurface(blocks) || TakesThisFallback(blocks, shader));

                if (surface && Conditioned(pendingKey) is { } parameter)
                {
                    if (Stands(parameter))
                    {
                        values[parameter] = token.Text;
                    }

                    if (blocks.Count == 2 && blocks[1].Equals("insert", StringComparison.OrdinalIgnoreCase))
                    {
                        inserts.Add(new(parameter, token.Text));
                    }
                    else if (blocks.Count == 2 && blocks[1].Equals("replace", StringComparison.OrdinalIgnoreCase))
                    {
                        replaces.Add(new(parameter, token.Text));
                    }
                }
                else if (pendingHolds && !surface && IsAProxyArgument(blocks))
                {
                    // The block one level up is the proxy's name, and it was created when its
                    // brace opened — so there is always one to add to here.
                    proxies[^1].Add(pendingKey, token.Text);
                }

                pendingKey = null;
                pendingHolds = true;
            }
        }

        VmtMaterial material = new(shader, values, proxies);
        Lay(material._inserts, inserts);
        Lay(material._replaces, replaces);

        return material;
    }

    /// <summary>Reads past a block whose opening brace has just been read.</summary>
    private static void SkipBlock(KeyValuesTokens tokens)
    {
        int open = 1;

        while (open > 0 && tokens.Next() is { } token)
        {
            if (token.Opens)
            {
                open++;
            }
            else if (token.Closes)
            {
                open--;
            }
        }
    }

    /// <summary>Whether the key currently being read is one of the material's own.</summary>
    /// <param name="blocks">The names of every block open right now, outermost first.</param>
    /// <remarks>
    /// **Two rules, and each one exists because of a bug the other would cause.**
    ///
    /// The material's top-level block is the obvious case. Anything deeper is somebody else's by
    /// default — a <c>Proxies</c> block carries its own <c>$basetexture</c> naming the texture a
    /// proxy animates, and taking that as the surface's draws the wrong picture.
    ///
    /// **The exception is a patch's <c>replace</c> and <c>insert</c> blocks, whose keys ARE the
    /// material's**, and missing it made every patch on every map a silent no-op. <c>Parse</c>
    /// returned a patch carrying <c>include</c> and nothing else; <c>ApplyPatch</c> drops
    /// <c>include</c> and overlays the rest, so it overlaid nothing and the merged material was the
    /// stock one exactly. On cp_process_final that is 51 materials, every cubemap reflection among
    /// them.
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
    /// **Keyed on depth AND name rather than on the name alone**, because a <c>replace</c> block
    /// nested inside <c>Proxies</c> is a proxy's, not a patch's. Matching the name anywhere would
    /// swap one bug for a rarer one.
    /// </remarks>
    /// <summary>Whether the block just opened is a proxy: one level inside <c>Proxies</c>.</summary>
    private static bool IsAProxyName(List<string> blocks) =>
        blocks.Count == 3 && blocks[1].Equals("Proxies", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the key being read is an argument of the proxy currently open.</summary>
    private static bool IsAProxyArgument(List<string> blocks) => IsAProxyName(blocks);

    private static bool DescribesTheSurface(List<string> blocks) =>
        blocks.Count == 1 ||
        (blocks.Count == 2 &&
            (blocks[1].Equals("replace", StringComparison.OrdinalIgnoreCase) ||
                blocks[1].Equals("insert", StringComparison.OrdinalIgnoreCase) ||
                SatisfiesTheDirectXCondition(blocks[1])));

    /// <summary>Whether a block name is a DirectX-level condition this renderer meets.</summary>
    /// <param name="block">The block's name, as the file spells it.</param>
    /// <returns>True to merge its keys; false for anything else, condition or not.</returns>
    /// <remarks>
    /// **A block named for a DirectX support level gates its keys on that level** (B326):
    ///
    /// <code>
    /// "VertexlitGeneric"
    /// {
    ///     "$envmaptint" "[1.5 1.2 .2]"
    ///
    ///     "&gt;=DX90" { "$envmap" "cubemaps/cubemap_gold001" }
    /// }
    /// </code>
    ///
    /// This project draws through Direct3D 11, so every `&gt;=` condition TF2 ships is met and every
    /// `&lt;` one is not. Dropping the lot was not neutral: **5,415 of the 30,684 materials TF2
    /// ships declare `$selfillum` inside a `&gt;=DX90` block**, a parameter this reader implements
    /// and was reading in none of them, and 59 gate their `$envmap` the same way — which is how the
    /// gap was found, on a corpse carrying the tint of a reflection it had no cubemap for.
    ///
    /// <code>
    /// dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- vmt-blocks "&gt;=DX90"
    /// </code>
    ///
    /// **Evidence class: shipped data plus convention, NOT read-from-source, and that matters.**
    /// `source-sdk-2013` publishes `shaderapidx9` and `stdshaders` but not the material system's
    /// VMT loader, so the merge cannot be quoted from Valve. What IS measured is which spellings
    /// exist and what they contain; that `&gt;=` means "at least this level" is the convention the
    /// files are written against. Flagged every time, because an interpolation that reads like a
    /// measurement is how a wrong conclusion gets repeated.
    ///
    /// **The suffixed forms are shader models at the same level.** `dx90_20b` is shader model 2.0b
    /// on dxlevel 90, and TF2 ships ten materials gating on it; the number is what orders them and
    /// the suffix rides along. Parsed as digits-then-anything rather than matched literally, so a
    /// spelling this corpus does not happen to contain still lands on the right side.
    ///
    /// **A name that is not a condition at all answers false**, which is what keeps `Proxies`, a
    /// proxy's own name, and every `&lt;Shader&gt;_DX&lt;n&gt;` fallback block out — the last of
    /// those is a different mechanism (a whole substitute shader for a level) and stays unhandled
    /// deliberately, since all 800-odd that TF2 ships are low-end.
    /// </remarks>
    private static bool SatisfiesTheDirectXCondition(string block)
    {
        bool atLeast = block.StartsWith(">=", StringComparison.Ordinal);

        if (!atLeast && !block.StartsWith('<'))
        {
            return false;
        }

        ReadOnlySpan<char> rest = block.AsSpan(atLeast ? 2 : 1);

        if (!rest.StartsWith("dx", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        rest = rest[2..];

        int digits = 0;

        while (digits < rest.Length && char.IsAsciiDigit(rest[digits]))
        {
            digits++;
        }

        // No digits is not a condition — it is some other block whose name happens to begin "<dx".
        if (digits == 0 ||
            !int.TryParse(rest[..digits], NumberStyles.None, CultureInfo.InvariantCulture,
                out int level))
        {
            return false;
        }

        return atLeast ? DirectXLevel >= level : DirectXLevel < level;
    }

    /// <summary>Whether a block names the shader FALLBACK this renderer would actually be using.</summary>
    /// <param name="blocks">The open block names; only a depth-two block can be one.</param>
    /// <param name="shader">The material's own shader, which the block's name must extend.</param>
    /// <returns>True to merge its keys.</returns>
    /// <remarks>
    /// **A block named for a shader supplies the material's parameters for when THAT shader draws
    /// it** (B328). The mechanism is the fallback chain, and the SDK states it plainly:
    ///
    /// <code>
    /// SHADER_FALLBACK
    /// {
    ///     if( g_pHardwareConfig->GetDXSupportLevel() &lt; 90 )
    ///         return "LightmappedGeneric_DX8";
    ///     return 0;
    /// }
    /// </code>
    ///
    /// `lightmappedgeneric_dx9.cpp:139-145`, with `DEFINE_FALLBACK_SHADER( LightmappedGeneric,
    /// LightmappedGeneric_DX8 )` at `lightmappedgeneric_dx8.cpp:21`.
    ///
    /// **This is NOT the same test as the `&gt;=DX90` conditions** — see
    /// <see cref="SatisfiesTheDirectXCondition"/>. Those gate parameters inside one shader; these
    /// name another shader entirely, and the difference decides the comparison. **A `_DX8` block is
    /// refused even though 80 is below this renderer's 95**, because it belongs to the substitute
    /// the engine uses below 90 and we are not using it. "At or below our level" is the wrong rule
    /// and would paint the cheap path on expensive hardware.
    ///
    /// **Measured, and it corrected a claim made without looking inside one.** These blocks were
    /// first written off as low-end fallbacks in their entirety. Over TF2's 30,684 materials,
    /// `LightmappedGeneric_DX9` appears in 403 — and 89 of those declare `$bumpmap` ONLY there, 49
    /// `$envmap`, 8 `$parallaxmap`. `tile/tilefloor018a_c17.vmt` keeps its whole bump-and-reflection
    /// setup in one, so it drew flat and matte.
    ///
    /// **The HDR variants are refused because this renderer is LDR**, by the decision recorded on
    /// `BspLightmaps.Read`: it reads lump 8 in preference to lump 53 because the two are scaled
    /// differently and preferring HDR washed the map out.
    ///
    /// **Both spellings of a level are the same level.** TF2 ships `Water_DX90` beside
    /// `Water_DX80`, and `LightmappedGeneric_DX9` beside `LightmappedGeneric_DX8`, so a single
    /// digit is a major version and reads as ninety.
    ///
    /// **What is NOT established**, and it is recorded rather than smoothed over: no shader is
    /// registered as `LightmappedGeneric_DX9` anywhere in `source-sdk-2013` — only helper types and
    /// functions carry the spelling — yet 403 materials name a block for it. Either TF2's engine
    /// registers it and this SDK snapshot omits it, or the material system matches these by some
    /// other rule. The BEHAVIOUR is settled by the shipped data either way: Valve did not author a
    /// bump map that draws on no hardware.
    /// </remarks>
    private static bool TakesThisFallback(List<string> blocks, string shader)
    {
        if (blocks.Count != 2 || shader.Length == 0)
        {
            return false;
        }

        string block = blocks[1];

        // The block must extend the material's own shader — `VertexLitGeneric_DX9` inside a
        // `LightmappedGeneric` material names somebody else's.
        if (block.Length <= shader.Length ||
            !block.StartsWith(shader, StringComparison.OrdinalIgnoreCase) ||
            block[shader.Length] != '_')
        {
            return false;
        }

        ReadOnlySpan<char> suffix = block.AsSpan(shader.Length + 1);

        // LDR, deliberately: `BspLightmaps.Read` prefers the LDR lump, so the HDR fallback is not
        // the shader this renderer would be running.
        if (suffix.Contains("HDR", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        int marker = suffix.LastIndexOf("DX", StringComparison.OrdinalIgnoreCase);

        // `LightmappedGeneric_NoBump_DX8` reaches here and is refused by its LEVEL below, not by
        // its infix — the rule is about which shader is drawing, and DX8's is not.
        if (marker < 0)
        {
            return false;
        }

        ReadOnlySpan<char> digits = suffix[(marker + 2)..];

        if (digits.Length == 0 ||
            !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int level))
        {
            return false;
        }

        // `_DX9` and `_DX90` are one level in two spellings; a single digit is a major version.
        if (level < 10)
        {
            level *= 10;
        }

        // **90 and above only**, which is the whole difference from the condition blocks: below it
        // the engine is running a different shader, and its parameters are not ours to take.
        return level >= 90 && level <= DirectXLevel;
    }

    /// <summary>The DirectX support level this renderer reports to a material's conditions.</summary>
    /// <remarks>
    /// **95, which is Direct3D 11 in Source's own numbering** — the same scale `mat_dxlevel` prints,
    /// where 90 is DX9 shader model 2.0, 92 is 2.0b, 95 is 3.0 and 98 is DX10-class. A constant
    /// rather than a query, because this renderer has one backend and every capability the shipped
    /// conditions gate on is unconditionally available in D3D11; a machine-dependent value would
    /// make a material's parameters vary by GPU, which is a source of "it looks different on my
    /// computer" that nothing here needs.
    /// </remarks>
    private const int DirectXLevel = 95;

    /// <summary>Merges a patch over the material it includes.</summary>
    /// <param name="patch">The patch material.</param>
    /// <param name="included">The material it includes.</param>
    /// <returns>The included material with the patch's replacements applied.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// A patch's own keys sit under <c>replace</c> or <c>insert</c> blocks in the original format;
    /// <see cref="Parse"/> flattens those into the top level and keeps each block apart as well, for here:
    /// inserts go in first. The shader comes from the included material, because that is what actually draws.
    ///
    /// **This comment claimed that flattening for months while the parser did not do it**, and the
    /// consequence was invisible from here: a patch parsed to <c>include</c> and nothing else, this
    /// method dropped <c>include</c> and overlaid the remaining zero keys, and the merged material
    /// was the stock one exactly. Every patch on every map, silently. Nothing in this method was
    /// wrong — it faithfully applied what it was given — which is why the bug survived a test of
    /// it: the test's fixture put the keys at the patch's top level, a shape real VMTs never use.
    /// <c>VmtPatchBlockTests</c> now uses a byte-for-byte real one.
    /// </remarks>
    public static VmtMaterial ApplyPatch(VmtMaterial patch, VmtMaterial included)
    {
        ArgumentNullException.ThrowIfNull(patch);
        ArgumentNullException.ThrowIfNull(included);

        Dictionary<string, string> merged = new(included._values, StringComparer.OrdinalIgnoreCase);

        // Every insert, then every replace of what is there by then (materialsystem.dll `0x180005a50`, `0x180008080`; B1220). What a patch says outside the
        // two blocks nobody reads, its `include` apart (`0x180005670`).
        Lay(merged, patch._inserts);
        Lay(merged, patch._replaces.Where(pair => merged.ContainsKey(pair.Key)));

        // **Its proxies are the included material's** (B1222): what a map's patch says of them is an empty block, which changes nothing.
        return new VmtMaterial(included.Shader, merged, [.. included.Proxies]);
    }

    private static void Lay(Dictionary<string, string> over, IEnumerable<KeyValuePair<string, string>> pairs)
    {
        foreach (KeyValuePair<string, string> pair in pairs)
        {
            over[pair.Key] = pair.Value;
        }
    }

    /// <summary>Parses a VMT and, if it is a <c>Patch</c>, merges it over the material it includes.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="find">Reads a file by its path from wherever materials live, or null when it is absent.</param>
    /// <returns>The material as it draws: patched when it is a patch whose include was found.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="find"/> is null.</exception>
    /// <exception cref="InvalidDataException">The file or its include is not a readable VMT.</exception>
    /// <remarks>
    /// **The one place a patch's <c>include</c> is followed** (B390). The world's material path did it
    /// and the sprite and particle path did not, so a patched sprite reported the shader <c>Patch</c>,
    /// took the untranslated branch of <see cref="SpriteOrientation"/>, and read its sheet from the
    /// patch's texture instead of the one it draws with. The material system applies a patch on every
    /// load; a reader that can skip it answers for a material no game ever draws.
    ///
    /// **An include that is not found leaves the patch as it is**, the same answer the world path gave
    /// before this was shared, so nothing it resolved changes.
    /// </remarks>
    /// <param name="path">The file's own path, which its `#base` files are found beside.</param>
    public static VmtMaterial Load(ReadOnlyMemory<byte> content, Func<string, byte[]?> find, string path = "")
    {
        ArgumentNullException.ThrowIfNull(find);
        ArgumentNullException.ThrowIfNull(path);

        VmtMaterial material = Parse(OverItsBases(content, find, path));

        for (int followed = 0; followed < MostPatches && material.IsPatch && material.Include is { } include && find(include) is { } file; followed++)
        {
            VmtMaterial based = Parse(OverItsBases(file, find, include));

            material = based.IsPatch ? Accumulated(material, based) : ApplyPatch(material, based);
        }

        return material;
    }

    /// <summary>
    /// A file with its `#base` files laid under it (B1326), as custom HUDs build one material out of several: `KeyValues` does so before the material
    /// system reads a key. No file of TF2's own has one, so one with no `#` in it is given back as it is.
    /// </summary>
    private static ReadOnlyMemory<byte> OverItsBases(ReadOnlyMemory<byte> content, Func<string, byte[]?> find, string path) =>
        content.Span.Contains((byte)'#') && KeyValuesTokens.Decode(content.Span).Contains("#base", StringComparison.OrdinalIgnoreCase)
            ? Encoding.UTF8.GetBytes(KeyValuesTree.Load(content.Span, path, find).ToText())
            : content;

    /// <summary>How many patches of patches the engine follows before "Infinite recursion in patch file?" (materialsystem.dll `0x180005670`).</summary>
    private const int MostPatches = 10;

    /// <summary>A patch with the keys of the patch it includes laid over its own, block by block, and that one's `include` (`0x180008740`; B1220).</summary>
    private static VmtMaterial Accumulated(VmtMaterial outer, VmtMaterial inner)
    {
        Dictionary<string, string> merged = new(outer._values, StringComparer.OrdinalIgnoreCase);
        VmtMaterial both = new(inner.Shader, merged);

        Lay(merged, inner._values);
        Lay(both._inserts, outer._inserts);
        Lay(both._inserts, inner._inserts);
        Lay(both._replaces, outer._replaces);
        Lay(both._replaces, inner._replaces);

        return both;
    }

    /// <summary>Reads a float parameter.</summary>
    /// <param name="key">The parameter, with its <c>$</c>.</param>
    /// <param name="fallback">What an undeclared parameter reads as.</param>
    /// <returns>The value: <c>GetFloatValue()</c> of the var the engine makes of it (<see cref="VarOf"/>).</returns>
    /// <remarks>
    /// **Total, as the engine's read is** (B728): a value that is no clean number still makes a var — `"[.05]"` is a
    /// one-component vector reading .05, `"abc"` a string var reading 0 — and only one the engine makes no var of (`""`,
    /// a vector element <c>strtod</c> cannot start) reads as undeclared. It threw here, which cost the whole material.
    /// </remarks>
    public float Number(string key, float fallback) => VarOf(Value(key))?.X ?? fallback;

    /// <summary><c>GetIntValue()</c>: the var's first component truncated toward zero, as <c>(int)</c> does.</summary>
    /// <remarks>`".1"` is 0 (TF2's `models/props_mining/ingot001` has `$basemapalphaphongmask ".1"`).</remarks>
    private int Integer(string key, int fallback) =>
        VarOf(Value(key)) is { } value ? (int)Math.Clamp(MathF.Truncate(value.X), int.MinValue, int.MaxValue) : fallback;

    /// <summary>The four components of a material var.</summary>
    /// <param name="X">The first, which is also <c>GetFloatValue()</c>.</param>
    /// <param name="Y">The second; zero past a vector's last component.</param>
    /// <param name="Z">The third.</param>
    /// <param name="W">The fourth.</param>
    internal readonly record struct MaterialVarValue(float X, float Y, float Z, float W);

    /// <summary>The var the material system makes of a VMT value, or null where it makes none (B728).</summary>
    /// <param name="text">The value as written, or null when the key is absent.</param>
    /// <returns>Its components, or null for no var.</returns>
    /// <remarks>
    /// **Read in disassembly** (TF2 x64 <c>materialsystem.dll</c>, <c>FUN_180005f80</c>, the VMT key-to-var step of
    /// <c>FUN_180008d20</c>): an empty string makes no var. After spaces and tabs, a <c>[</c> or <c>{</c> starts a vector:
    /// up to four elements read by <c>strtod</c> (so <c>".5.1"</c> is .5 then .1), stopping at <c>]</c>, <c>}</c> or the
    /// end; an element <c>strtod</c> cannot start makes no var, and so do no elements; braces are divided by 255. The
    /// vector var (<c>FUN_180020630</c>) zero-fills the components past the last. Anything else is a string var
    /// (<c>FUN_180020040</c>) whose four components are all <c>atof</c> of the text and whose integer is <c>(int)</c> of
    /// that. KeyValues' int and float types give the same numbers. Not modelled: the CRT's <c>inf</c>/<c>nan</c>/hex forms.
    /// </remarks>
    private static MaterialVarValue? VarOf(string? text) => Components(text, out _);

    /// <summary><see cref="VarOf"/>, with how many elements a vector was written with; 0 for what is none.</summary>
    internal static MaterialVarValue? Components(string? text, out int count)
    {
        count = 0;

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        ReadOnlySpan<char> scan = text.AsSpan().TrimStart(" \t");

        if (scan.IsEmpty || scan[0] is not ('[' or '{'))
        {
            float scalar = (float)LeadingDouble(text, out _);

            return new MaterialVarValue(scalar, scalar, scalar, scalar);
        }

        float scale = scan[0] == '{' ? 1f / 255f : 1f;
        Span<float> components = stackalloc float[4];

        scan = scan[1..];

        while (count < 4)
        {
            scan = scan.TrimStart(" \t");

            if (scan.IsEmpty || scan[0] is '\n' or ']' or '}')
            {
                break;
            }

            double element = LeadingDouble(scan, out int consumed);

            if (consumed == 0)
            {
                return null;
            }

            components[count++] = (float)element * scale;
            scan = scan[consumed..];
        }

        return count == 0 ? null : new MaterialVarValue(components[0], components[1], components[2], components[3]);
    }

    /// <summary>The C library's <c>strtod</c> on a span: leading whitespace, a sign, digits, a point, an exponent.</summary>
    /// <param name="text">The text.</param>
    /// <param name="consumed">How many characters the number took, whitespace included; zero when there is none.</param>
    /// <returns>The number, or zero when there is none (what <c>atof</c> answers).</returns>
    internal static double LeadingDouble(ReadOnlySpan<char> text, out int consumed)
    {
        int start = 0;

        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        int end = start;

        if (end < text.Length && text[end] is '+' or '-')
        {
            end++;
        }

        int digits = 0;

        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
            digits++;
        }

        if (end < text.Length && text[end] == '.')
        {
            end++;

            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
                digits++;
            }
        }

        if (digits == 0)
        {
            consumed = 0;

            return 0d;
        }

        // An exponent counts only with a digit after its optional sign, as strtod reads it.
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            int exponent = end + 1;

            if (exponent < text.Length && text[exponent] is '+' or '-')
            {
                exponent++;
            }

            if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
            {
                while (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    exponent++;
                }

                end = exponent;
            }
        }

        consumed = end;

        return double.Parse(text[start..end], NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a boolean-valued parameter the way the engine reads one.</summary>
    /// <param name="key">The parameter name, including its leading <c>$</c>.</param>
    /// <returns>Whether the parameter is set to a non-zero value.</returns>
    /// <remarks>
    /// **Non-zero rather than equal to one, because that is what the material system does.** These
    /// parameters are declared <c>SHADER_PARAM_TYPE_INTEGER</c> — <c>$ssbump</c> is the visible
    /// example (<c>"whether or not to use alternate bumpmap format with height"</c>, default
    /// <c>"0"</c>) — and the flag-valued ones become <c>MATERIAL_VAR_*</c> bits set from an integer
    /// read. Nothing in that path compares against the string <c>"1"</c>.
    ///
    /// This used to be <c>Value(key) is "1"</c> for nine parameters, which agreed with the engine
    /// on every material Valve ships and disagreed on anything else: <c>"$translucent" "2"</c>
    /// draws translucent in TF2 and drew opaque here. A custom map's materials are parsed by the
    /// same code as Valve's, so "Valve always writes 1" is a statement about Valve rather than
    /// about the input this reader is given.
    ///
    /// **Read as <c>KeyValues::GetInt</c> reads it, not through the material var** (<c>materialsystem.dll</c>
    /// <c>FUN_180008b40</c> calls <c>FUN_180079bf0( kv, NULL, 0 )</c>): the value's KeyValues type decides
    /// (<see cref="KeyValuesInt"/>).
    /// </remarks>
    private bool Flag(string key) =>
        Value(key) is { } text && (MaterialFlagNames.Contains(key) ? KeyValuesInt(text) : Integer(key, 0)) != 0;

    /// <summary>
    /// The material flags: the names <c>FUN_180008b40</c> matches against the shader system's flag table
    /// (<c>materialsystem.dll</c>, the strings from 0x1800c1d18). Any other key <see cref="Flag"/> reads — <c>$phong</c>,
    /// <c>$ssbump</c>, <c>$selfillumfresnel</c> — is a shader parameter, a material var read by <c>GetIntValue()</c>
    /// (<see cref="Integer"/>), whose string form reads <c>"[1]"</c> as 1 where the flag path reads it as 0 (B728 review).
    /// </summary>
    private static readonly HashSet<string> MaterialFlagNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "$debug", "$no_fullbright", "$no_draw", "$use_in_fillrate_mode", "$vertexcolor", "$vertexalpha", "$selfillum",
        "$additive", "$alphatest", "$multipass", "$znearer", "$model", "$flat", "$nocull", "$nofog", "$ignorez", "$decal",
        "$envmapsphere", "$noalphamod", "$envmapcameraspace", "$basealphaenvmapmask", "$translucent",
        "$normalmapalphaenvmapmask", "$softwareskin", "$opaquetexture", "$envmapmode", "$nodecal", "$halflambert",
        "$wireframe", "$allowalphatocoverage",
    };

    /// <summary>Whether a key is one of the material's flags, which are no variables.</summary>
    internal static bool IsFlag(string key) => MaterialFlagNames.Contains(key);

    /// <summary><c>KeyValues::GetInt</c> of a value as the text loader typed it (<c>tier1/KeyValues.cpp:2519-2572</c>, <c>:1290</c>).</summary>
    /// <param name="text">The value as written.</param>
    /// <returns>
    /// A token <c>strtol</c> reads whole is an int; one <c>strtod</c> reads whole and further than <c>strtol</c> is a float,
    /// truncated toward zero; anything else, the empty string included, is a string, read by <c>atoi</c>.
    /// </returns>
    /// <remarks>
    /// So <c>"2e-1"</c> is the float 0.2 and reads 0, where <c>atoi</c> reads 2; <c>"[1]"</c> is a string and reads 0.
    /// An int token past <c>int</c>'s range is a string to the loader (<c>bOverflow</c>, <c>:2526</c>), and <c>atoi</c>
    /// saturates it. An 18-character <c>0x</c> token is a <c>TYPE_UINT64</c>, which <c>GetInt</c> reads as 0 — as
    /// <c>atoi</c> reads it. *Not modelled:* the CRT's hex and <c>inf</c>/<c>nan</c> forms of <c>strtod</c> (as
    /// <see cref="LeadingDouble"/>).
    /// </remarks>
    private static int KeyValuesInt(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        int integerEnd = LeadingIntegerEnd(text);
        double asFloat = LeadingDouble(text, out int floatEnd);

        if (floatEnd > integerEnd && floatEnd == text.Length)
        {
            return (int)Math.Clamp(Math.Truncate((float)asFloat), int.MinValue, int.MaxValue);
        }

        // An int token (an overflowing one too, which the loader makes a string) or a string: `atoi`, which saturates.
        return SaturatingAtoi(text);
    }

    /// <summary>The CRT's <c>atoi</c>: past whitespace, a sign and digits, saturating at <c>INT_MAX</c>/<c>INT_MIN</c>.</summary>
    private static int SaturatingAtoi(string text)
    {
        int at = LeadingIntegerEnd(text);

        if (at == 0)
        {
            return 0;
        }

        ReadOnlySpan<char> number = text.AsSpan(0, at).TrimStart();
        bool negative = number[0] == '-';
        long value = 0;

        foreach (char digit in number.TrimStart("+-"))
        {
            value = Math.Min((value * 10) + (digit - '0'), (long)int.MaxValue + 1);
        }

        return (int)Math.Clamp(negative ? -value : value, int.MinValue, int.MaxValue);
    }

    /// <summary>Where <c>strtol( text, &amp;end, 10 )</c> stops: past whitespace, a sign and digits; 0 when it reads none.</summary>
    internal static int LeadingIntegerEnd(string text)
    {
        int start = 0;

        while (start < text.Length && char.IsWhiteSpace(text[start]))
        {
            start++;
        }

        int end = start;

        if (end < text.Length && text[end] is '+' or '-')
        {
            end++;
        }

        int digitsFrom = end;

        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return end > digitsFrom ? end : 0;
    }

    /// <summary>The integer the engine's <c>atoi</c>-shaped read makes of a value, or zero.</summary>
    /// <param name="text">The value as written.</param>
    /// <returns>A leading optional sign and its digits, after any leading whitespace.</returns>
    /// <remarks>
    /// Shared by <c>Flag</c> and <c>SpriteOrientation</c>, which both read an integer the way the
    /// material system does: surrounding whitespace does not stop it and trailing text does not
    /// either. A value with no digits, or too many for an int, is zero.
    /// </remarks>
    private static int LeadingInteger(string text)
    {
        ReadOnlySpan<char> digits = text.AsSpan().TrimStart();
        int end = 0;

        if (end < digits.Length && (digits[end] is '-' or '+'))
        {
            end++;
        }

        while (end < digits.Length && char.IsAsciiDigit(digits[end]))
        {
            end++;
        }

        return int.TryParse(digits[..end], CultureInfo.InvariantCulture, out int value) ? value : 0;
    }

    /// <summary>
    /// The inside of a vector-typed value — <c>[x y z]</c> in floats or <c>{r g b}</c> in bytes — or
    /// false when the text is not a vector at all.
    /// </summary>
    /// <param name="trimmed">The value, already trimmed.</param>
    /// <param name="body">What lies between the brackets, or the whole text when there are none.</param>
    /// <param name="scale">What each component is divided by: 255 for bytes, otherwise one.</param>
    /// <returns>Whether the text is a vector — the material system's <c>MATERIAL_VAR_TYPE_VECTOR</c>.</returns>
    /// <remarks>
    /// Two spellings of the same thing, both of which appear in Valve's own SHADER_PARAM defaults:
    /// brackets are floats, braces are bytes. Reading a brace form as floats gives a tint of 255 and
    /// saturates the surface to white. Shared by <c>Colour</c> and <c>SpriteOrigin</c>, which both
    /// switch on whether a value is a vector at all.
    /// </remarks>
    private static bool TryVectorBody(string trimmed, out string body, out float scale)
    {
        bool isBytes = trimmed.StartsWith('{');

        if (!isBytes && !trimmed.StartsWith('['))
        {
            body = trimmed;
            scale = 1f;

            return false;
        }

        body = trimmed[1..^(trimmed.Length > 1 && (trimmed[^1] is '}' or ']') ? 1 : 0)];
        scale = isBytes ? 255f : 1f;

        return true;
    }

    /// <summary>One component of a vector, read as <c>atof</c> would: zero when missing or not a number.</summary>
    /// <param name="parts">The vector's components.</param>
    /// <param name="index">Which one.</param>
    /// <returns>Its value, or zero.</returns>
    private static float Leniently(string[] parts, int index) =>
        index < parts.Length &&
        float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            ? value
            : 0f;

    /// <summary>Reads a colour parameter, white when undeclared.</summary>
    /// <param name="key">The parameter, with its <c>$</c>.</param>
    /// <returns>The colour as written (gamma).</returns>
    /// <remarks>
    /// **A single number is legal and means all three channels**, which is the engine's own branch.
    /// CBaseVSShader::ColorVarsToVector (BaseVSShader.cpp:681-690) switches on the material var's TYPE:
    ///
    ///     if ( pColorVar->GetType() == MATERIAL_VAR_TYPE_VECTOR )
    ///         pColorVar->GetVecValue( color.Base(), 3 );
    ///     else
    ///         color[0] = color[1] = color[2] = pColorVar->GetFloatValue();
    ///
    /// A non-vector var's components are all its float (<see cref="VarOf"/>), so both branches are its first three. A
    /// vector short of three is zero-filled (`"[.5]"` is red), and one the engine makes no var of reads as undeclared,
    /// white (B728; TF2's `models/items/target_duck` writes `"[.1 .5.1]"`, which <c>strtod</c> reads as .1 .5 .1).
    /// </remarks>
    public (float Red, float Green, float Blue) Colour(string key) =>
        VarOf(Value(key)) is { } colour ? (colour.X, colour.Y, colour.Z) : (1f, 1f, 1f);
}
