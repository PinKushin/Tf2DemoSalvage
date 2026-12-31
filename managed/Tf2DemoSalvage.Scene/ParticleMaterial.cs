using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Everything drawing one particle system's material needs (B373).
/// </summary>
/// <param name="Sheet">Its texture, or null when it did not resolve.</param>
/// <param name="Sequences">The animation sequences that texture declares, empty when it has none.</param>
/// <param name="Blend">How it blends, from its own <c>$additive</c> and friends.</param>
/// <param name="Alpha">
/// Its own <c>$alpha</c>, which scales every vertex's of an <c>UnlitGeneric</c> (<see cref="ToShader"/>): `particle/particle_smokegrenade`
/// states <c>srgb?$alpha .27</c>, and TF2 on the PC takes the sRGB branch. One for a material that states none.
/// </param>
/// <param name="Depth">
/// The depth state. Tested and unwritten for every particle and detail sprite; an entity sprite's render
/// mode can choose otherwise (B391).
/// </param>
/// <param name="Refract">
/// A <c>Refract</c> material's parameters, which warp a copy of the frame instead of drawing <see cref="Sheet"/>;
/// null for every other shader (B476).
/// </param>
/// <remarks>
/// **One of these per MATERIAL, not per system**, because that is what a draw call costs. A rocket
/// runs three systems — `rockettrail`, `rockettrail_burst`, `rockettrail_fire` — on three materials,
/// and the sheet and the blend are properties of the material rather than of the effect.
/// </remarks>
public readonly record struct ParticleMaterial(
    MapTexture? Sheet,
    IReadOnlyList<SheetSequence> Sequences,
    SpriteBlend Blend,
    float Alpha = 1f,
    SpriteDepth Depth = SpriteDepth.TestNoWrite,
    RefractMaterial? Refract = null)
{
    /// <summary>
    /// A <c>Cable</c> material's <c>$bumpmap</c>, whose blue squared shades the strip across its width
    /// (`cable_ps2x.fxc:40-49`); null for every other shader (B478).
    /// </summary>
    public MapTexture? CableBump { get; init; }

    /// <summary>
    /// Whether the material is drawn in GAMMA space: its texture read as stored, its colour scaled by the gamma light
    /// scale, and the result blended onto the frame's stored values — the <c>Sprite</c> shader under <c>$nosrgb</c>,
    /// which is its default (`sprite_dx9.cpp:63-67`, `:124`, `:163`; B521). False for every other shader, which work
    /// in linear light.
    /// </summary>
    /// <remarks>
    /// **Why it is a property of the material and not a detail of the draw**: adding a glow in gamma space and adding
    /// it in linear light are different pictures. Over a dark surface the stored sum is far brighter — a lamp's halo
    /// read 47-77% of TF2's until this was carried.
    /// </remarks>
    public bool GammaSpace { get; init; }

    /// <summary>
    /// <c>SpriteCard</c>'s <c>$overbrightfactor</c>, which multiplies the texel before the vertex colour
    /// (`spritecard_ps2x.fxc:143-144`); one for a material that states none and for every other shader (B523).
    /// </summary>
    public float Overbright { get; init; } = 1f;

    /// <summary>
    /// What <c>SpriteCard</c> adds to its texel (B1023), blended as premultiplied; none for a material that states none and for every other
    /// shader.
    /// </summary>
    public SpriteAdds Adds { get; init; }

    /// <summary>SpriteCard's size clamps and fades by distance (B529); the shader's defaults, which touch nothing, unless stated.</summary>
    public SpriteCardSize Size { get; init; } = SpriteCardSize.Default;

    /// <summary>
    /// Whether a particle's tint is a GAMMA colour the shader converts to linear light: <c>SpriteCard</c>'s vertex
    /// shader does, `float4 tint = GammaToLinear( v.vTint )` (`spritecard_vsxx.fxc:182`), before its size fade (B538).
    /// <c>UnlitGeneric</c>'s is <see cref="Unlit"/>.
    /// </summary>
    public bool TintIsGamma { get; init; }

    /// <summary>
    /// For an <c>UnlitGeneric</c> material, whether it states <c>$vertexcolor</c> and <c>$vertexalpha</c>; null for any other shader (B1030).
    /// </summary>
    public (bool Color, bool Alpha)? Unlit { get; init; }

    /// <summary>
    /// An <c>UnlitGeneric</c>'s <c>$color</c>, in linear light: `g_DiffuseModulation.rgb`, which it multiplies by whether or not it takes its
    /// corners' color (`vertexlit_and_unlit_generic_ps2x.fxc:374-377`; B1201). One for a material that states none.
    /// </summary>
    public (float Red, float Green, float Blue) UnlitColor { get; init; } = (1f, 1f, 1f);

    /// <summary>Makes corners what the shader takes of them, whatever built them: once each, as they are handed to be drawn.</summary>
    /// <param name="corners">The corners, their colors as the particle has them.</param>
    /// <param name="from">The first to take.</param>
    /// <remarks>
    /// <c>UnlitGeneric</c>'s vertex shader takes the color from gamma, `GammaToLinear( v.vColor.rgb )`
    /// (`vertexlit_and_unlit_generic_vs20.fxc:238`), and leaves the alpha; without `$vertexcolor` or `$vertexalpha` it takes neither
    /// (`vertexlit_and_unlit_generic_ps2x.fxc:345-348`, `:419`). `$alpha` weighs it either way, as `g_DiffuseModulation.a` (`:374-377`; B1105).
    /// A sprite's is <see cref="EntitySprites.ShaderInput"/>'s (B995).
    /// </remarks>
    internal void ToShader(List<DetailSpriteVertex> corners, int from = 0)
    {
        for (int at = from; IgnoresCorners && at < corners.Count; at++)
        {
            corners[at] = corners[at] with { Red = 1f, Green = 1f, Blue = 1f, Alpha = 1f };
        }

        if (Constant is { } times && times != (1f, 1f, 1f, 1f))
        {
            for (int at = from; at < corners.Count; at++)
            {
                DetailSpriteVertex corner = corners[at];

                corners[at] = corner with
                {
                    Red = corner.Red * times.Red,
                    Green = corner.Green * times.Green,
                    Blue = corner.Blue * times.Blue,
                    Alpha = corner.Alpha * times.Alpha,
                };
            }
        }

        if (Unlit is not { } takes)
        {
            return;
        }

        // A quad's corners share their color, and three powers each for the 3,240 of cp_steel's smoke are a good part of drawing it (B990).
        (float R, float G, float B) color = (1f, 1f, 1f), linear = color;

        for (int at = from; at < corners.Count; at++)
        {
            DetailSpriteVertex corner = corners[at];

            if (takes.Color && !color.Equals((corner.Red, corner.Green, corner.Blue)))
            {
                color = (corner.Red, corner.Green, corner.Blue);
                linear = (Linear(color.R), Linear(color.G), Linear(color.B));
            }

            corners[at] = corner with
            {
                Red = linear.R * UnlitColor.Red,
                Green = linear.G * UnlitColor.Green,
                Blue = linear.B * UnlitColor.Blue,
                Alpha = (takes.Alpha ? corner.Alpha : 1f) * Alpha,
            };
        }
    }

    /// <summary>
    /// A `$dualsequence` card's `$zoomanimateseq2` — 0 for none (`spritecard.cpp:116`) — or null for a card that plays one sequence
    /// (B984). Six shipped materials play two, all smoke, and all with `$sequence_blend_mode` 1 and `$maxlumframeblend2` 1.
    /// </summary>
    public float? SecondSequenceZoom { get; init; }

    /// <summary>What a material states of a second sequence.</summary>
    /// <param name="shader">The material's shader name, or null when it did not resolve.</param>
    /// <param name="value">What the material declares for a parameter, or null.</param>
    /// <returns>Its zoom, or null for one sequence.</returns>
    public static float? SecondSequenceZoomOf(string? shader, System.Func<string, string?> value)
    {
        System.ArgumentNullException.ThrowIfNull(value);

        return TintIsGammaOf(shader) && Stated("$dualsequence") != 0f ? Stated("$zoomanimateseq2") : null;

        float Stated(string named) =>
            float.TryParse(
                value(named), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float stated)
                ? stated
                : 0f;
    }

    /// <summary>Whether a shader is <c>SpriteCard</c>, which converts a card's tint from gamma as <see cref="TintIsGamma"/> says.</summary>
    /// <param name="shader">The material's shader name, or null when it did not resolve.</param>
    /// <returns>True for <c>SpriteCard</c>, in any case.</returns>
    public static bool TintIsGammaOf(string? shader) =>
        string.Equals(shader, "SpriteCard", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>The factor a material draws with, from its shader and what it states.</summary>
    /// <param name="shader">The material's shader name, or null when it did not resolve.</param>
    /// <param name="stated">Its <c>$overbrightfactor</c> as text — the <c>srgb?</c> form first, as for <c>$alpha</c> — or null.</param>
    /// <returns>The factor; one unless a <c>SpriteCard</c> material states a number.</returns>
    /// <remarks>
    /// `spritecard.cpp:81` declares the parameter and `:110` sets it to 1.0 when unset; no other shader this pass draws
    /// through reads it. The medigun's beam (<c>effects/medicbeam_curl</c>) states 3.
    /// </remarks>
    public static float OverbrightOf(string? shader, string? stated) =>
        string.Equals(shader, "SpriteCard", System.StringComparison.OrdinalIgnoreCase) &&
        float.TryParse(
            stated,
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out float factor)
            ? factor
            : 1f;

    /// <summary>A material with its own texture, as its VMT states it: one builder for every effect's, whoever loads it.</summary>
    /// <param name="vmt">The material, or null when it did not resolve.</param>
    /// <param name="sheet">Its texture.</param>
    /// <param name="sequences">What the texture declares.</param>
    /// <param name="blend">How it blends.</param>
    /// <returns>The material.</returns>
    public static ParticleMaterial Of(VmtMaterial? vmt, MapTexture? sheet, IReadOnlyList<SheetSequence> sequences, SpriteBlend blend)
    {
        ParticleMaterial built = Stating(vmt, sheet, sequences, blend);

        if (vmt is null)
        {
            return built;
        }

        built = vmt.Shader.Equals(EngineSprite.SpriteShader, System.StringComparison.OrdinalIgnoreCase) ? built.AsSprite(vmt) : built;

        // `MATERIAL_VAR_IGNOREZ` turns the test off before any shader's own state, and none of them turns it on again (B1344).
        return vmt.IgnoresZ ? built with { Depth = SpriteDepth.Off } : built;
    }

    /// <summary>
    /// What the <c>Sprite</c> shader makes of it (B1202): blended and tested by its own <c>$spriterendermode</c>, 0 where it states none
    /// (`sprite_dx9.cpp:21`, `:227-441`), and in gamma space unless it clears <c>$nosrgb</c> (`:63-67`).
    /// </summary>
    /// <remarks>
    /// *Not built*: the second draw of mode 8, <c>kRenderTransAlphaAdd</c>, whose seven shipped materials no particle system uses.
    /// </remarks>
    private ParticleMaterial AsSprite(VmtMaterial vmt)
    {
        int mode = int.TryParse(vmt.Value("$spriterendermode"), out int stated) ? stated : RenderModes.Normal;
        IReadOnlyList<SpritePass> passes = EntitySprites.PassesFor(mode);
        bool adds = mode is RenderModes.TransAdd or RenderModes.TransAddFrameBlend;

        if (passes.Count == 0)
        {
            return this with { Sheet = null };
        }

        (float Red, float Green, float Blue, float Alpha) constant = vmt.SpriteConstantColor;

        // `flFade * frameBlendAlpha` in the color and 1 in the alpha (`:409-415`): a particle's `$frame` is 0, so the whole of its first draw.
        if (mode == RenderModes.TransAddFrameBlend)
        {
            constant = (constant.Alpha, constant.Alpha, constant.Alpha, 1f);
        }

        // `SetPixelShaderConstantGammaToLinear` (`:203-206`), the color alone.
        if (!vmt.SpriteNoSrgb)
        {
            constant = (Linear(constant.Red), Linear(constant.Green), Linear(constant.Blue), constant.Alpha);
        }

        return this with
        {
            Blend = passes[0].Blend,
            Depth = passes[0].Depth,
            GammaSpace = vmt.SpriteNoSrgb,
            Constant = adds ? constant : null,
            IgnoresCorners = mode == RenderModes.Normal || (adds && vmt.IgnoresVertexColors),
        };
    }

    /// <summary>What a <c>Sprite</c>'s additive modes multiply by (`sprite_dx9.cpp:334`, `sprite_ps2x.fxc:39-41`), of <c>$color</c> and <c>$alpha</c>; null elsewhere.</summary>
    public (float Red, float Green, float Blue, float Alpha)? Constant { get; init; }

    /// <summary>
    /// Whether a <c>Sprite</c> draws without its corners' color: in mode 0, `SetSpriteCommonShadowState( 0 )` (`sprite_dx9.cpp:229-241`), and
    /// under <c>$ignorevertexcolors</c> in the additive two (`:335`, `:361`).
    /// </summary>
    public bool IgnoresCorners { get; init; }

    private static float Linear(float gamma) => System.MathF.Pow(gamma, 2.2f);

    private static ParticleMaterial Stating(VmtMaterial? vmt, MapTexture? sheet, IReadOnlyList<SheetSequence> sequences, SpriteBlend blend) =>
        new(sheet, sequences, blend, AlphaOf(vmt))
        {
            // The `srgb?` form first, as TF2 on the PC does; the medigun's beam states 3 (B523).
            Overbright = OverbrightOf(vmt?.Shader, vmt?.Value("srgb?$overbrightfactor") ?? vmt?.Value("$overbrightfactor")),
            Adds = SpriteAdds.Of(vmt),
            Size = vmt is null ? SpriteCardSize.Default : SpriteCardSize.Of(vmt.Shader, vmt.Value),
            TintIsGamma = TintIsGammaOf(vmt?.Shader),
            Unlit = vmt is not null && vmt.Shader.StartsWith("UnlitGeneric", System.StringComparison.OrdinalIgnoreCase)
                ? (Stated(vmt, "$vertexcolor"), Stated(vmt, "$vertexalpha"))
                : null,
            UnlitColor = UnlitColorOf(vmt),
            SecondSequenceZoom = vmt is null ? null : SecondSequenceZoomOf(vmt.Shader, vmt.Value),
            Shader = vmt?.Shader,
            NoFog = vmt is { NoFog: true },

            // Whether an effect on it is a translucent renderable (B734).
            IsTranslucent = IsTranslucentOf(vmt, sheet?.IsTransparent ?? false),
        };

    private static (float Red, float Green, float Blue) UnlitColorOf(VmtMaterial? vmt)
    {
        (float red, float green, float blue, float _) = vmt?.Modulation ?? (1f, 1f, 1f, 1f);

        return (Lit(red), Lit(green), Lit(blue));

        // One above 1 is a brightness and stays as it is (`BaseVSShader.cpp:656-658`).
        static float Lit(float stated) => stated > 1f ? stated : Linear(stated);
    }

    /// <summary>Its `$alpha`, the `srgb?` form first; one for a material that states none.</summary>
    private static float AlphaOf(VmtMaterial? vmt) =>
        float.TryParse(
            vmt?.Value("srgb?$alpha") ?? vmt?.Value("$alpha"),
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out float stated)
            ? stated
            : 1f;

    /// <summary>A `ParticleSphere` material, a smoke stack's (`particlesphere_dx9.cpp`; B990).</summary>
    /// <param name="normals">Its `$bumpmap`, which it reads as stored, and whose alpha is the puff's shape.</param>
    /// <param name="vmt">What it states of its fade near what is behind it; null for a hard edge.</param>
    /// <returns>The material.</returns>
    /// <remarks>
    /// Blended by alpha and written with no curve: its shadow state asks for neither `EnableSRGBRead` nor `EnableSRGBWrite` (`:85-118`), so it
    /// draws on the stored values, as the Sprite shader does under `$nosrgb`; but its scale is `TONEMAP_SCALE_LINEAR` (`particlesphere_ps2x.fxc:77`).
    /// </remarks>
    public static ParticleMaterial OfSphere(MapTexture? normals, VmtMaterial? vmt = null) =>
        new(normals, [], SpriteBlend.Translucent)
        {
            Adds = vmt is null ? new SpriteAdds(0f, Sphere: true) : SpriteAdds.Of(vmt),
            GammaSpace = true,
            Shader = SphereShader,
            NoFog = vmt is { NoFog: true },
        };

    /// <summary>The shader's name.</summary>
    public const string SphereShader = "ParticleSphere";

    /// <summary>The material's shader name, or null when its VMT did not resolve.</summary>
    public string? Shader { get; init; }

    /// <summary><c>$nofog</c>, or drawn where the view has its fog off.</summary>
    public bool NoFog { get; init; }

    /// <summary>
    /// What the pixel shader makes of the texel beside its color: <see cref="Adds"/>, and the fog it takes (B1109).
    /// </summary>
    /// <remarks>
    /// To black where it adds, else to the fog's color: `FogToBlack()` and `FogToFogColor()` by the pass (`sprite_dx9.cpp:232-371`,
    /// `cable_dx9.cpp:95`, `particlesphere_dx9.cpp:115`), `DefaultFog()` for the unlit ones (`vertexlitgeneric_dx9_helper.cpp:913`,
    /// `unlittwotexture_dx9.cpp:208`). <c>SpriteCard</c> takes none (`spritecard_ps2x.fxc:192`), and a <c>Refract</c> has its own.
    /// By the distance itself, where the fog is radial, for those that ask `GetPixelFogCombo1( true )` (`cable_dx9.cpp:128`,
    /// `vertexlitgeneric_dx9_helper.cpp:1398`); the others ask `GetPixelFogCombo()`, which never says radial (shaderapidx9.dll `0x18001c360`),
    /// so by the depth. *Not carried*: the first draw of a <c>Sprite</c>'s mode 9 asks as those do (`sprite_dx9.cpp:391`).
    /// </remarks>
    public SpriteAdds ShaderAdds
    {
        get
        {
            bool radial = Is("Cable") || Shader?.StartsWith("UnlitGeneric", System.StringComparison.OrdinalIgnoreCase) == true;
            bool fogs = !NoFog && Refract is null &&
                (radial || Is(EngineSprite.SpriteShader) || Is(SphereShader) || Is("UnlitTwoTexture"));

            if (!fogs)
            {
                return Adds;
            }

            return Adds with
            {
                Fog = Blend is SpriteBlend.Additive or SpriteBlend.InverseAlphaAdd && !Is("Cable") && !Is(SphereShader) ? SpriteFog.ToBlack : SpriteFog.ToColor,
                FogsByDistance = radial,
                FogsAsStored = GammaSpace,
            };
        }
    }

    private bool Is(string shader) => string.Equals(Shader, shader, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <c>IMaterial::IsTranslucent()</c>, which decides whether a particle definition's effect is a translucent renderable
    /// (B734, <see cref="IsTranslucentOf"/>); true unless the material was read and found opaque.
    /// </summary>
    public bool IsTranslucent { get; init; } = true;

    /// <summary>Whether a material is translucent to <c>IMaterial::IsTranslucent()</c> (B734).</summary>
    /// <param name="vmt">The material as read, or null when it did not resolve.</param>
    /// <param name="baseTextureHasAlpha">Whether its base texture has an alpha channel.</param>
    /// <returns>The answer; true for a material that did not resolve.</returns>
    /// <remarks>
    /// <c>CMaterial::IsTranslucentInternal</c> (materialsystem.dll build 11191711, <c>0x180008440</c>) answers true when the
    /// shader's render state is translucent (flag bit 6 at <c>+0x60</c>), when the alpha modulation is below one, or when
    /// the shader's own <c>IsTranslucent</c> does — <c>MATERIAL_VAR_TRANSLUCENT</c>. Per shader, from published source:
    /// <c>SpriteCard</c> enables alpha blending in every branch (`spritecard.cpp:255-267`); <c>Refract</c> sets
    /// <c>MATERIAL_VAR_TRANSLUCENT</c> on every material (`refract_dx9_helper.cpp:22`); <c>Sprite</c> blends in every
    /// render mode but <c>kRenderNormal</c> (`sprite_dx9.cpp:229-330`); the rest take <c>EvaluateBlendRequirements</c> —
    /// alpha modulation, <c>$vertexalpha</c>, or a base texture with alpha that is not alpha-tested, with <c>$additive</c>
    /// blending too (`BaseVSShader.cpp:1580-1606`).
    ///
    /// ***Interpolated:*** that render-state bit 6 is "the shader enabled blending in its snapshot" — its writer is in
    /// the closed shader system; every case above is consistent with it. A material that did not resolve is the engine's
    /// error material, whose translucency is not read here; it stays translucent, as every material was before B734.
    /// </remarks>
    public static bool IsTranslucentOf(VmtMaterial? vmt, bool baseTextureHasAlpha)
    {
        if (vmt is null)
        {
            return true;
        }

        if (Stated(vmt, "$translucent") || Stated(vmt, "$additive") ||
            (float.TryParse(
                vmt.Value("srgb?$alpha") ?? vmt.Value("$alpha"),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out float alpha) && alpha < 1f))
        {
            return true;
        }

        if (vmt.Shader.Equals("SpriteCard", System.StringComparison.OrdinalIgnoreCase) ||
            vmt.Shader.Equals("Refract", System.StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (vmt.Shader.Equals("Sprite", System.StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(vmt.Value("$spriterendermode"), out int mode) && mode != 0;
        }

        return Stated(vmt, "$vertexalpha") || (baseTextureHasAlpha && !Stated(vmt, "$alphatest"));
    }

    /// <summary>Whether a flag is stated and not zero.</summary>
    private static bool Stated(VmtMaterial vmt, string key) => vmt.Value(key) is { Length: > 0 } value && value.Trim() != "0";

    /// <summary>Whether the material's linear path ends in <c>TONEMAP_SCALE_LINEAR</c> (B378), from its shader.</summary>
    /// <remarks>
    /// Each shader's <c>FinalOutput</c>, read in published source:
    /// <code>
    /// SpriteCard     spritecard_ps2x.fxc:192                     TONEMAP_SCALE_LINEAR
    /// UnlitGeneric   vertexlit_and_unlit_generic_ps2x.fxc:498,504 TONEMAP_SCALE_LINEAR
    /// Cable          cable_ps2x.fxc:54                           TONEMAP_SCALE_LINEAR
    /// Sprite         sprite_ps2x.fxc:49 (SRGB; :51 is the gamma path, GammaSpace)  TONEMAP_SCALE_LINEAR
    /// UnlitTwoTexture unlittwotexture_ps2x.fxc:73                TONEMAP_SCALE_LINEAR
    /// Refract        refract_ps2x.fxc:207,249                    TONEMAP_SCALE_NONE
    /// </code>
    /// A shader not in the table, or none, keeps the linear scale: that was every sprite's behaviour before this was
    /// keyed, and the table holds every shader this pass is known to draw through.
    /// </remarks>
    public bool ScalesByToneMap => ScalesByToneMapOf(Shader) && Refract is null;

    /// <summary>The same question of a shader name alone.</summary>
    /// <param name="shader">The shader, or null.</param>
    /// <returns>False for <c>Refract</c> alone.</returns>
    public static bool ScalesByToneMapOf(string? shader) =>
        !string.Equals(shader, "Refract", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>A material that did not resolve, which draws nothing.</summary>
    public static ParticleMaterial None => new(null, [], SpriteBlend.Translucent);
}

/// <summary>What fog takes a sprite's color to (B1109).</summary>
public enum SpriteFog
{
    /// <summary>It takes no fog.</summary>
    None = 0,

    /// <summary>Black, `FogToBlack()`: what adds light adds less of it.</summary>
    ToBlack = 1,

    /// <summary>The fog's own color, `FogToFogColor()`.</summary>
    ToColor = 2,
}

/// <summary>The light a <c>SpriteCard</c> material adds to its texel, each a weight, 0 for none (B1023).</summary>
/// <param name="Self"><c>$addself</c>: the texel by its own alpha, and that again by this and the vertex's alpha (`spritecard_ps2x.fxc:182-186`).</param>
/// <param name="Second">
/// <c>$addbasetexture2</c>: the frame's second image from the same texture (<see cref="SheetFrame.Second"/>), by this and the vertex's alpha
/// (`:157-178`). It has the pixel before <paramref name="Self"/> does.
/// </param>
/// <param name="Sphere">
/// Not SpriteCard's: `ParticleSphere` (B990), whose texture is a normal map and which adds the light on it to the vertex color
/// (`particlesphere_ps2x.fxc:41-78`), from what <see cref="ImpactDraw.OnSphere"/> left in the corner. Here as one more way to make the pixel.
/// </param>
public readonly record struct SpriteAdds(float Self, float Second = 0f, bool Sphere = false)
{
    /// <summary>`INIT_FLOAT_PARM( DEPTHBLENDSCALE, 50.0 )` (`spritecard.cpp:109`).</summary>
    private const float DepthBlendScale = 50f;

    /// <summary>
    /// How far from what is behind it a card is whole again, in units: <c>$depthblendscale</c> where <c>$depthblend</c> is on, as it is for a
    /// <c>SpriteCard</c> that does not state it (`spritecard.cpp:36-60`, `:115-118`); 0 for a hard edge (B1081).
    /// </summary>
    public float Feather { get; init; }

    /// <summary>
    /// Whether it fades by the scene's depth alone, wherever it is itself: an <c>UnlitGeneric</c> with <c>$depthblend</c> on hands its own depth over
    /// as clip w less clip z (`vertexlit_and_unlit_generic_ps2x.fxc:489`), the console's reversed one, which on a PC is the near plane whatever
    /// the card's distance. Six shipped materials do, five of them unusual effects'.
    /// </summary>
    public bool FeathersBySceneAlone { get; init; }

    /// <summary>
    /// An <c>UnlitGeneric</c>'s <c>$distancealpha</c>, whose texture's alpha is how far a texel is from the shape's edge (B1201); null elsewhere. It adds
    /// nothing, but is one more way to make the pixel.
    /// </summary>
    public VguiDistanceAlpha? DistanceAlpha { get; init; }

    /// <summary>What fog takes it to; as the next two, set by <see cref="ParticleMaterial.ShaderAdds"/>.</summary>
    public SpriteFog Fog { get; init; }

    /// <summary>Whether radial fog is asked of its distance; else of its depth.</summary>
    public bool FogsByDistance { get; init; }

    /// <summary>Whether it is written with no curve, so the fog's color is taken as stored (shaderapidx9.dll, the upload of c29; B653).</summary>
    public bool FogsAsStored { get; init; }

    /// <summary>What a material states.</summary>
    /// <param name="vmt">The material, or null when it did not resolve.</param>
    /// <returns>Its weights.</returns>
    public static SpriteAdds Of(VmtMaterial? vmt)
    {
        // Off unless it says so, `InitIntParam( info.m_nDepthBlend, params, 0 )` (`vertexlitgeneric_dx9_helper.cpp:225`).
        if (vmt is not null && vmt.Shader.StartsWith("UnlitGeneric", System.StringComparison.OrdinalIgnoreCase))
        {
            float feather = FeatherOf(vmt.Value("$depthblend") ?? "0", vmt.Value("$depthblendscale"));
            return new SpriteAdds(0f) { Feather = feather, FeathersBySceneAlone = feather > 0f, DistanceAlpha = VguiDistanceAlpha.Read(vmt.Value) };
        }

        // On unless it says not, as SpriteCard's (`particlesphere_dx9.cpp:36-45`).
        if (vmt is not null && string.Equals(vmt.Shader, ParticleMaterial.SphereShader, System.StringComparison.OrdinalIgnoreCase))
        {
            return new SpriteAdds(0f, Sphere: true) { Feather = FeatherOf(vmt.Value("$depthblend"), vmt.Value("$depthblendscale")) };
        }

        return vmt is not null && ParticleMaterial.TintIsGammaOf(vmt.Shader)
            ? new SpriteAdds(Stated(vmt.Value("$addself")), Stated(vmt.Value("$addbasetexture2")))
            {
                Feather = FeatherOf(vmt.Value("$depthblend"), vmt.Value("$depthblendscale")),
            }
            : default;

        static float FeatherOf(string? on, string? scale)
        {
            if (on is not null && (int)Stated(on) == 0)
            {
                return 0f;
            }

            return scale is null ? DepthBlendScale : Stated(scale);
        }

        static float Stated(string? text) =>
            float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float weight)
                ? weight
                : 0f;
    }
}

/// <summary>How a sprite pass uses the depth buffer — the <c>Sprite</c> shader's per-mode state (B391).</summary>
public enum SpriteDepth
{
    /// <summary>Tested, not written: <c>EnableDepthWrites( false )</c>, every blended mode but the glows.</summary>
    TestNoWrite,

    /// <summary>Tested and written: <c>kRenderNormal</c>, which changes nothing from the initial shadow state.</summary>
    TestAndWrite,

    /// <summary>Neither: the glow modes' <c>EnableDepthTest( false )</c> (`sprite_dx9.cpp:265`).</summary>
    Off,
}

/// <summary>One draw of a sprite — the blend and depth state of one <c>Draw()</c> in the shader (B391).</summary>
/// <param name="Blend">The blend.</param>
/// <param name="Depth">The depth state.</param>
public readonly record struct SpritePass(SpriteBlend Blend, SpriteDepth Depth);

/// <summary>
/// One draw's worth of particle quads: the corners, and the material they belong to.
/// </summary>
/// <param name="Corners">Six per particle, camera-facing.</param>
/// <param name="Material">What to draw them with.</param>
/// <param name="Placement">Where in the translucent walk it draws, or null for after it (B734).</param>
/// <param name="Pass">Which of the view's passes draws it (B734).</param>
/// <remarks>
/// **A batch per material is not an optimisation, it is the minimum.** The quads of an additive
/// glow and a translucent smoke cannot share a draw call, because the blend state differs — and
/// `Device3D.SetParticles` used to take exactly one sheet, which is the limit its own remarks
/// flagged as *"a batching question to answer when a second effect exists rather than now"*. A
/// second effect now exists.
/// </remarks>
public readonly record struct ParticleBatch(
    IReadOnlyList<DetailSpriteVertex> Corners,
    ParticleMaterial Material,
    TranslucentPlacement? Placement = null,
    ParticlePass Pass = ParticlePass.Translucent);

/// <summary>Which of a view's passes draws a batch (B734).</summary>
public enum ParticlePass
{
    /// <summary>
    /// The translucent walk at its <see cref="ParticleBatch.Placement"/> (<c>DrawTranslucentRenderables</c>); with no placement,
    /// after the view, unsorted — the sun's overlay and the client effects (<c>DrawEffects</c>, `viewrender.cpp:1462-1463`).
    /// </summary>
    Translucent,

    /// <summary>
    /// The end of the view's opaque pass, after its opaque models (<c>DrawOpaqueRenderables</c>): an opaque renderable — a
    /// <c>kRenderNormal</c> sprite, whose sprite model is never translucent to <c>IsTranslucent</c> — and the rope cache
    /// (`viewrender.cpp:4267-4271`).
    /// </summary>
    Opaque,

    /// <summary>
    /// <c>DrawNoZBufferTranslucentRenderables</c> after the walk (`viewrender.cpp:4427-4458`): a translucent renderable whose
    /// <c>IgnoresZBuffer</c> is true — a glow-mode sprite or trail, any beam — drawn in the walk's order by its placement.
    /// </summary>
    IgnoresDepth,

    /// <summary>
    /// The main view's <c>DrawViewModels</c>, after the viewmodels, through their camera (`viewrender.cpp:1117-1150`): a
    /// particle effect whose definition is a <c>view model effect</c>, filed <c>RENDER_GROUP_VIEW_MODEL_TRANSLUCENT</c>
    /// (`particlemgr.cpp:1277-1280`). No other view draws it.
    /// </summary>
    ViewModel,

    /// <summary>
    /// <c>DrawParticleSingletons</c>, at the start of a view's translucent pass and before its leaf walk, uncollated
    /// (`viewrender.cpp:4570`, `particles_ez.cpp:138-159`): the simple singleton's particles, which <c>AddSimpleParticle</c>
    /// feeds (B734).
    /// </summary>
    Singletons,
}

/// <summary>Where a translucent renderable draws in its view's translucent walk (B734).</summary>
/// <param name="Place">Its nearest listed leaf's place in the view's world list — <c>ComputeTranslucentRenderLeaf</c>.</param>
/// <param name="Centre">Its world box centre, the key <c>SortEntities</c> dots with the view forward.</param>
/// <param name="Renderable">
/// Which renderable it is, so one effect's batches on several materials draw as one entry: <c>DrawModel</c> renders an
/// effect whole (<c>particles_new.cpp:509</c>).
/// </param>
/// <param name="Origin">
/// Its render origin, <c>m_vSortOrigin</c> (<c>particles_new.h:224-227</c>): the detail sprites of its leaf farther than
/// this draw before it (<c>viewrender.cpp:4605-4607</c>).
/// </param>
/// <remarks>
/// A batch with none draws after the walk: the sun's overlay, which the engine draws there, and what ignores the depth
/// buffer — the beams and the glow-mode sprites and trails — which <c>DrawNoZBufferTranslucentRenderables</c> draws there
/// (`viewrender.cpp:4427-4458`). The sub-views' sprites and trails, and the impacts, are unplaced and open (B734).
/// </remarks>
public readonly record struct TranslucentPlacement(
    int Place, (float X, float Y, float Z) Centre, int Renderable, (float X, float Y, float Z) Origin);
