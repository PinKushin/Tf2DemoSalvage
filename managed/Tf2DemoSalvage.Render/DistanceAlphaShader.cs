using System;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// `#if DISTANCEALPHA` of `vertexlit_and_unlit_generic_ps2x.fxc:281-329` as HLSL, shared by the two pixel shaders that draw an
/// `UnlitGeneric` whose alpha is a distance: the VGUI surface's and the world's (a spawn door's no-entry sign, B1099).
/// </summary>
internal static class DistanceAlphaShader
{
    /// <summary>The fields' floats: six float4s.</summary>
    internal const int Floats = 24;

    /// <summary>The constants, to stand first in the including shader's own buffer: c5 to c9 (:146-171), then which effects are on.</summary>
    internal const string Fields = """

            float4 GlowParams;     // GLOW_UV_OFFSET, OUTER_GLOW_MIN_DVALUE, OUTER_GLOW_MAX_DVALUE
            float4 GlowColour;     // OUTER_GLOW_COLOR
            float4 MaskRange;      // SOFT_MASK_MAX, SOFT_MASK_MIN
            float4 OutlineColour;  // g_OutlineColor
            float4 OutlineParams;  // g_OutlineParams
            float4 Switches;       // DISTANCEALPHA, SOFT_MASK, OUTLINE, OUTER_GLOW

        """;

    /// <summary>The function, `DistanceAlpha`: the base, the mask, the glow texel's alpha and `DETAILTEXTURE`.</summary>
    internal const string Source = """

        float4 DistanceAlpha(float4 baseColor, float distAlphaMask, float glowAlpha, bool detailed)
        {
            if (Switches.z > 0.5)
            {
                float4 oFactors = smoothstep(OutlineParams.xyzw, OutlineParams.wzyx, distAlphaMask);
                baseColor = lerp(baseColor, OutlineColour, oFactors.x * oFactors.y);
            }

            float mskUsed;

            if (Switches.y > 0.5)
            {
                mskUsed = smoothstep(MaskRange.y, MaskRange.x, distAlphaMask);
                baseColor.a *= mskUsed;
            }
            else
            {
                mskUsed = distAlphaMask >= 0.5;
                baseColor.a = detailed ? baseColor.a * mskUsed : mskUsed;
            }

            if (Switches.w > 0.5)
            {
                float4 glowc = GlowColour * smoothstep(GlowParams.z, GlowParams.w, glowAlpha);
                baseColor = lerp(glowc, baseColor, mskUsed);
            }

            return baseColor;
        }

        """;

    /// <summary>Writes <see cref="Fields"/> for a material.</summary>
    /// <param name="shape">Its distance alpha.</param>
    /// <param name="width">The back buffer's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="data">Where the first of the <see cref="Floats"/> goes.</param>
    internal static void Write(VguiDistanceAlpha shape, int width, int height, Span<float> data)
    {
        shape.Constants(width, height).CopyTo(data);
        (data[20], data[21], data[22], data[23]) = (1f, shape.SoftMask ? 1f : 0f, shape.Outline ? 1f : 0f, shape.Glow ? 1f : 0f);
    }
}
