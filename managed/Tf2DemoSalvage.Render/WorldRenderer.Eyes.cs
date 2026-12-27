using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Render;

/// <summary>The <c>EyeRefract</c>, <c>Eyes</c> and <c>Teeth</c> shaders (B725).</summary>
/// <remarks>
/// **Their own vertex shader, as in the engine**: all three light per vertex, each with a normal of its own — the eye's from
/// its centre, the teeth's darkened by the mouth — and EyeRefract hands four lights' attenuation and cosine to the pixel
/// shader. The derivation and citations are <c>docs/RISKS.md</c> B725.
/// </remarks>
internal sealed unsafe partial class WorldRenderer
{
    /// <summary>The <c>cbuffer Eye</c> register.</summary>
    private const int EyeConstantsSlot = 8;

    /// <summary>Its size in floats: ten float4s.</summary>
    private const int EyeConstantFloats = 40;

    /// <summary>The cornea, occlusion and Eyes' iris slots.</summary>
    private const int EyeCorneaSlot = 17;

    private const int EyeOcclusionSlot = 18;

    private const int EyeIrisSlot = 19;

    /// <summary>Teeth's <c>$bumpmap</c> slot (<c>teeth_bump</c>, B725).</summary>
    private const int EyeBumpSlot = 21;

    /// <summary>Eyes' <c>$glint</c> slot: the glint target this eye draw rendered (B725 item 3).</summary>
    private const int EyeGlintSlot = 22;

    /// <summary>The shader code <c>VsEye</c> reads for <c>teeth_bump</c>, past the three <see cref="Scene.EyeShader"/> values.</summary>
    private const float TeethBumpCode = 4f;

    private const string EyeShaderText = """

        // **The face shaders' constants** (B725): what the studio render writes into the material before the mesh draws,
        // and the material's own parameters.
        cbuffer Eye : register(b8)
        {
            float4 eyeOrigin;          // xyz `$eyeorigin`; w the shader: 1 EyeRefract, 2 Eyes, 3 Teeth, 4 Teeth with a
                                       // `$bumpmap` (teeth_bump)
            float4 eyeUp;              // xyz `$eyeup` (Eyes); w 1 for the HALFLAMBERT combo
            float4 eyeIrisU;           // `$irisu`
            float4 eyeIrisV;           // `$irisv`
            float4 eyeScalars;         // `$dilation`, `$glossiness` (teeth_bump: `$phongexponent`), z 1 for an 8-bit cube
                                       // (read through sRGB), `$corneabumpstrength`
            float4 eyeScalars2;        // x 1 under a `$lightwarptexture`, y `$eyeballradius`, z 1 `$raytracesphere`, 2 with
                                       // `$spheretexkillcombo`, w `$parallaxstrength`
            float4 eyeOcclusionColour; // `$ambientocclcolor`, raw (c5)
            float4 teethLighting;      // `$forward`, `$illumfactor` (teeth_vs20.fxc:22)
            float4 eyeGlintU;          // `$glintu` (Eyes, eyes_vs20.fxc:139)
            float4 eyeGlintV;          // `$glintv`
        };

        Texture2D eyeCornea    : register(t17);
        Texture2D eyeOcclusion : register(t18);
        Texture2D eyeIris      : register(t19);
        Texture2D teethBumpMap : register(t21);
        Texture2D eyeGlint     : register(t22);

        struct EyeVsOut
        {
            float4 pos             : SV_POSITION;
            float2 uv              : TEXCOORD0;
            float3 vertexLight     : TEXCOORD1;
            float3 tangentView     : TEXCOORD2;
            float3 wpos            : TEXCOORD3;
            float3 nrm             : TEXCOORD4;
            float3 tangent         : TEXCOORD5;
            float4 falloffCosine01 : TEXCOORD6;
            float4 falloffCosine23 : TEXCOORD7;
            float3 binormal        : TEXCOORD8;
            float2 irisUv          : TEXCOORD9;
            float2 glintUv         : TEXCOORD10;
            float  clip            : SV_ClipDistance0;
        };

        // **The light list these shaders walk: the sun first where the model sees it, then the lamps, four at most** — the
        // engine's four slots (`g_nLightCount`), which the sun takes one of (B170's remainder; its rank among them is not
        // read).
        int EyeLightCount()
        {
            return min((sunColour.w > 0.5f ? 1 : 0) + (int)(localLightFalloff[0].w + 0.5f), 4);
        }

        int EyeLamp(int light)
        {
            return sunColour.w > 0.5f ? light - 1 : light;
        }

        // `PixelShaderGetLightColor`, the light's colour.
        float3 EyeLightColour(int light)
        {
            int lamp = EyeLamp(light);
            return lamp < 0 ? sunColour.rgb : localLightColour[lamp].rgb;
        }

        // `VertexAttenInternal`: a directional light unattenuated.
        float EyeLightAtten(int light, float3 wpos)
        {
            int lamp = EyeLamp(light);
            return lamp < 0 ? 1.0f : LampAttenuation(lamp, wpos);
        }

        // `CosineTermInternal` (common_vs_fxc.h:811-832): toward a point, `-dir` for a directional light, clamped or wrapped.
        float EyeCosineTerm(int light, float3 wpos, float3 normal, bool halfLambert)
        {
            int lamp = EyeLamp(light);
            float3 toward = lamp < 0
                ? -normalize(sunDirection.xyz)
                : (localLightPosition[lamp].w > 0.5f
                    ? -normalize(localLightDirection[lamp].xyz)
                    : normalize(localLightPosition[lamp].xyz - wpos));
            float nDotL = dot(normal, toward);
            float wrapped = nDotL * 0.5f + 0.5f;
            return halfLambert ? wrapped * wrapped : max(0.0f, nDotL);
        }

        // `PixelShaderGetLightVector`: `normalize( pos - worldPos )`, a directional light's pos 10000 back (B721).
        float3 EyePixelToward(int light, float3 wpos)
        {
            int lamp = EyeLamp(light);
            return lamp < 0 ? DirectionalToward(sunDirection.xyz, wpos) : LampToward(lamp, wpos);
        }

        // `AmbientLight` (common_vs_fxc.h:749-758): the cube by the squared normal.
        float3 EyeAmbient(float3 normal)
        {
            float3 nSquared = normal * normal;
            int3 isNegative = (int3)(normal < 0.0f);

            return nSquared.x * ambientCube[isNegative.x].rgb +
                   nSquared.y * ambientCube[isNegative.y + 2].rgb +
                   nSquared.z * ambientCube[isNegative.z + 4].rgb;
        }

        // `DoLighting`'s dynamic half (common_vs_fxc.h:862-892), over this list. **Its static half is zero on all three**:
        // each hands it a static colour of `float3( 0, 0, 0 )` and reads no colour stream (eye_refract_vs20.fxc:157,
        // Eyes_vs20.fxc:128-130, teeth_vs20.fxc:109-111), so a baked prop's colour mesh never reaches a face (B725 5a).
        float3 EyeDoLighting(float3 wpos, float3 normal, bool halfLambert)
        {
            float3 light = EyeAmbient(normal);
            int count = EyeLightCount();

            [unroll]
            for (int i = 0; i < 4; i++)
            {
                if (i < count)
                {
                    light += EyeLightColour(i) * EyeCosineTerm(i, wpos, normal, halfLambert) * EyeLightAtten(i, wpos);
                }
            }

            return light;
        }

        // `GetAmbientLightCubeLuminance` (shaderapidx9.dll 0x18001afe0), saturated (eye_refract_helper.cpp:314).
        float EyeAverageAmbient()
        {
            float sum = 0.0f;

            [unroll]
            for (int face = 0; face < 6; face++)
            {
                sum += dot(ambientCube[face].rgb, float3(0.3f, 0.59f, 0.11f));
            }

            return saturate(sum / 6.0f);
        }

        EyeVsOut VsEye(VsIn input)
        {
            EyeVsOut output;

            float3 posed = lerp(input.pos, input.nextPos, frameBlend.x);

            // **The normal normalised BEFORE the bones and never after** (`teeth_vs20.fxc:84-89`): `SkinPositionAndNormal`
            // rotates it by the blended matrix only (`common_vs_fxc.h:661-697`), so a scaling bone or a blend of bones
            // leaves it unnormalised, and `DoLighting` takes it so. Only the teeth read it.
            float3 posedNormal = normalize(lerp(input.nrm, input.nextNrm, frameBlend.x));

            if (skinning.x >= 1.0f)
            {
                // `ApplyMorph` then the skinning, as VsMain.
                float3 flexedPos = input.pos + input.flexPos;
                float3 flexedNrm = normalize(input.nrm + input.flexNrm);
                posed = SkinPosition(flexedPos, input.bones, input.weights, skinning.x);
                float3 boneOrigin = SkinPosition(float3(0.0f, 0.0f, 0.0f), input.bones, input.weights, skinning.x);
                posedNormal = SkinPosition(flexedNrm, input.bones, input.weights, skinning.x) - boneOrigin;
            }

            float4 world = mul(float4(posed, 1.0f), model);
            float3 wpos = world.xyz;
            output.pos = mul(world, viewProjection);
            output.wpos = wpos;
            output.clip = dot(float4(wpos, 1.0f), clipPlane);

            // The artist's coordinate, untransformed (eye_refract_vs20.fxc:189, eyes_vs20.fxc:139, teeth_vs20.fxc:122).
            output.uv = input.uv;
            output.tangentView = float3(0.0f, 0.0f, 1.0f);
            output.nrm = float3(0.0f, 0.0f, 1.0f);
            output.tangent = float3(1.0f, 0.0f, 0.0f);
            output.binormal = float3(0.0f, 1.0f, 0.0f);
            output.falloffCosine01 = float4(0.0f, 0.0f, 0.0f, 0.0f);
            output.falloffCosine23 = float4(0.0f, 0.0f, 0.0f, 0.0f);
            output.irisUv = float2(0.0f, 0.0f);
            output.glintUv = float2(0.0f, 0.0f);

            bool halfLambert = eyeUp.w > 0.5f;
            float shader = eyeOrigin.w;

            if (shader > 3.5f)
            {
                // teeth_bump (teeth_bump_vs20.fxc:75-147): `ApplyMorph` adds the normal's delta to the tangent too
                // (common_vs_fxc.h:380-389), the skinning carries both and makes T = (N × S) · w (:740), and all three are
                // normalised after the bones (:97-101). The darkening on that normal (:117); each light's attenuation per
                // vertex (:136-139) for the pixel shader.
                float3 tangentS = input.tangent.xyz;
                float3 normal = posedNormal;

                if (skinning.x >= 1.0f)
                {
                    float3 boneOrigin = SkinPosition(float3(0.0f, 0.0f, 0.0f), input.bones, input.weights, skinning.x);
                    normal = SkinPosition(input.nrm + input.flexNrm, input.bones, input.weights, skinning.x) - boneOrigin;
                    tangentS = SkinPosition(input.tangent.xyz + input.flexNrm, input.bones, input.weights, skinning.x) - boneOrigin;
                }

                normal = mul(float4(normal, 0.0f), model).xyz;
                tangentS = mul(float4(tangentS, 0.0f), model).xyz;
                float3 tangentT = cross(normal, tangentS) * input.tangent.w;

                output.nrm = normalize(normal);
                output.tangent = normalize(tangentS);
                output.binormal = normalize(tangentT);
                output.vertexLight = float3(teethLighting.w * saturate(dot(output.nrm, teethLighting.xyz)), 0.0f, 0.0f);

                int bumpCount = EyeLightCount();
                output.falloffCosine01 = float4(
                    bumpCount > 0 ? EyeLightAtten(0, wpos) : 0.0f, bumpCount > 1 ? EyeLightAtten(1, wpos) : 0.0f, 0.0f, 0.0f);
                output.falloffCosine23 = float4(
                    bumpCount > 2 ? EyeLightAtten(2, wpos) : 0.0f, bumpCount > 3 ? EyeLightAtten(3, wpos) : 0.0f, 0.0f, 0.0f);
            }
            else if (shader > 2.5f)
            {
                // Teeth (teeth_vs20.fxc:84-121): the skinned normal as it is, DoLighting without half-Lambert, darkened.
                float3 normal = mul(float4(posedNormal, 0.0f), model).xyz;
                output.vertexLight = EyeDoLighting(wpos, normal, false) * teethLighting.w * saturate(dot(normal, teethLighting.xyz));
            }
            else if (shader > 1.5f)
            {
                // Eyes (eyes_vs20.fxc): `n = pos - origin`, less half its part along `$eyeup`, normalised.
                float3 normal = wpos - eyeOrigin.xyz;
                float normalDotUp = -dot(normal, eyeUp.xyz) * 0.5f;
                normal = normalize(normalDotUp * eyeUp.xyz + normal);
                output.vertexLight = EyeDoLighting(wpos, normal, halfLambert);
                output.irisUv = float2(dot(eyeIrisU, float4(wpos, 1.0f)), dot(eyeIrisV, float4(wpos, 1.0f)));
                output.glintUv = float2(dot(eyeGlintU, float4(wpos, 1.0f)), dot(eyeGlintV, float4(wpos, 1.0f)));
            }
            else
            {
                // EyeRefract (eye_refract_vs20.fxc:100-186).
                float3 socketUp = normalize(-eyeIrisV.xyz);
                float3 socketLeft = normalize(-eyeIrisU.xyz);
                float3 normal = normalize(wpos - eyeOrigin.xyz);
                float3 tangent = normalize(cross(socketUp, normal));
                float3 binormal = normalize(cross(normal, tangent));
                float3 view = normalize(wpos - eyePosition.xyz);

                output.nrm = normal;
                output.tangent = tangent;
                output.binormal = binormal;
                output.tangentView = normalize(float3(dot(view, tangent), dot(view, binormal), dot(view, normal)));

                float side = -dot(normal, socketLeft) * 0.5f;
                float3 bent = normalize(side * socketLeft + normal);

                // Under a warp only the ambient: the lights come per pixel through it (:159-171).
                output.vertexLight = eyeScalars2.x > 0.5f ? EyeAmbient(bent) : EyeDoLighting(wpos, bent, halfLambert);

                int count = EyeLightCount();
                output.falloffCosine01 = float4(
                    count > 0 ? EyeLightAtten(0, wpos) : 0.0f,
                    count > 1 ? EyeLightAtten(1, wpos) : 0.0f,
                    count > 0 ? EyeCosineTerm(0, wpos, normal, halfLambert) : 0.0f,
                    count > 1 ? EyeCosineTerm(1, wpos, normal, halfLambert) : 0.0f);
                output.falloffCosine23 = float4(
                    count > 2 ? EyeLightAtten(2, wpos) : 0.0f,
                    count > 3 ? EyeLightAtten(3, wpos) : 0.0f,
                    count > 2 ? EyeCosineTerm(2, wpos, normal, halfLambert) : 0.0f,
                    count > 3 ? EyeCosineTerm(3, wpos, normal, halfLambert) : 0.0f);
            }

            return output;
        }

        float EyeFalloff(EyeVsOut input, int light)
        {
            return light == 0 ? input.falloffCosine01.x
                : (light == 1 ? input.falloffCosine01.y : (light == 2 ? input.falloffCosine23.x : input.falloffCosine23.y));
        }

        float EyeCosine(EyeVsOut input, int light)
        {
            return light == 0 ? input.falloffCosine01.z
                : (light == 1 ? input.falloffCosine01.w : (light == 2 ? input.falloffCosine23.z : input.falloffCosine23.w));
        }

        // The sRGB curve's decode, which the D3D9 sampler applies to an 8-bit texture read with sRGB on.
        float3 EyeSrgbToLinear(float3 stored)
        {
            float3 low = stored / 12.92f;
            float3 high = pow(abs((stored + 0.055f) / 1.055f), 2.4f);
            return float3(
                stored.r <= 0.04045f ? low.r : high.r,
                stored.g <= 0.04045f ? low.g : high.g,
                stored.b <= 0.04045f ? low.b : high.b);
        }

        // `IntersectRaySphere` (eye_refract_ps2x.fxc:100-107).
        float EyeIntersectRaySphere(float3 cameraPos, float3 ray, float3 sphereCenter, float sphereRadius)
        {
            float3 dst = cameraPos - sphereCenter;
            float b = dot(dst, ray);
            float c = dot(dst, dst) - sphereRadius * sphereRadius;
            float d = b * b - c;
            return d > 0.0f ? (-b - sqrt(d)) : 0.0f;
        }

        // **`eye_refract_ps2x.fxc`, ps_2_b and later, without the flashlight** (this viewer has none).
        float4 PsEyeRefract(EyeVsOut input) : SV_TARGET
        {
            float3 vertexLight = input.vertexLight;
            float3 normal = input.nrm;
            float3 tangent = input.tangent;
            float3 binormal = input.binormal;
            float3 tangentView = input.tangentView;
            float3 wpos = input.wpos;
            float3 viewVector = normalize(wpos - eyePosition.xyz);
            int count = EyeLightCount();

            // TF NPR lighting (:146-179).
            if (eyeScalars2.x > 0.5f)
            {
                [unroll]
                for (int light = 0; light < 4; light++)
                {
                    if (light < count)
                    {
                        float3 warped = 2.0f * lightWarp.Sample(lightWarpSampler, float2(EyeCosine(input, light), 0.5f)).rgb;
                        vertexLight += EyeFalloff(input, light) * EyeLightColour(light) * warped;
                    }
                }
            }

            // The sphere ray cast (:184-196): off in every TF2 eye.
            if (eyeScalars2.z > 0.5f)
            {
                float distanceAlong = EyeIntersectRaySphere(eyePosition.xyz, viewVector, eyeOrigin.xyz, eyeScalars2.y);
                wpos = eyePosition.xyz + viewVector * distanceAlong;

                if (distanceAlong == 0.0f)
                {
                    if (eyeScalars2.z > 1.5f)
                    {
                        clip(-1.0f);
                    }

                    wpos = eyeOrigin.xyz + normal * eyeScalars2.y;
                }
            }

            // Sphere and cornea coordinates, the parallax and the cornea's normal (:201-252).
            float2 corneaUv = float2(dot(eyeIrisU, float4(wpos, 1.0f)), dot(eyeIrisV, float4(wpos, 1.0f)));
            float2 sphereUv = corneaUv * 0.5f + 0.25f;
            float4 corneaSample = eyeCornea.Sample(firstOwnSampler, corneaUv);
            float irisOffset = corneaSample.b;

            float2 parallax = (tangentView.xy * irisOffset * eyeScalars2.w) / (1.0f - tangentView.z);
            parallax.x = -parallax.x;

            float2 irisUv = sphereUv - parallax;
            float corneaNoise = albedoMap.Sample(baseSampler, sphereUv + parallax * 0.5f).a;

            float3 corneaTangentNormal = float3(corneaSample.rg - 0.5f, 1.0f);
            corneaTangentNormal.xy *= eyeScalars.w;
            corneaTangentNormal.xy += corneaNoise * 0.1f;
            corneaTangentNormal = normalize(corneaTangentNormal);

            float3 corneaWorldNormal = normalize(
                corneaTangentNormal.x * tangent + corneaTangentNormal.y * binormal + corneaTangentNormal.z * normal);

            // Pupil dilation (:306-311).
            irisUv -= 0.5f;
            float centreToBorder = saturate(length(irisUv) / 0.2f);
            irisUv *= lerp(1.0f, centreToBorder, saturate(eyeScalars.x) * 2.5f - 1.25f);
            irisUv += 0.5f;

            float4 irisColour = albedoMap.Sample(baseSampler, irisUv);

            // The iris's highlights per light, and its view-dependent ambient term (:324-377).
            float highlightMask = corneaSample.a;
            float3 irisTangentNormal = corneaTangentNormal;
            irisTangentNormal.xy *= -2.5f;
            float3 irisLighting = float3(0.0f, 0.0f, 0.0f);
            float3 highlights = float3(0.0f, 0.0f, 0.0f);
            float3 reflected = reflect(viewVector, corneaWorldNormal);

            [unroll]
            for (int j = 0; j < 4; j++)
            {
                if (j < count)
                {
                    float3 worldLight = EyePixelToward(j, input.wpos);
                    float3 tangentLight = float3(dot(worldLight, tangent), dot(worldLight, binormal), dot(worldLight, normal));
                    float3 flattened = -tangentLight;
                    flattened.xy *= -0.5f;
                    flattened.z = max(flattened.z, 0.5f);
                    flattened = normalize(flattened);

                    float facing = pow(abs(dot(irisTangentNormal, flattened)), 6.0f) * 0.5f;
                    float darkness = pow(1.0f - saturate((-tangentLight.z - 0.25f) / 0.75f), 4.0f);
                    float3 colour = EyeFalloff(input, j) * EyeLightColour(j);

                    irisLighting += facing * highlightMask * darkness * colour;

                    // The glint (:414-425).
                    highlights += pow(saturate(dot(reflected, worldLight)), 128.0f) * colour;
                }
            }

            irisLighting += saturate(dot(irisTangentNormal, -tangentView)) * EyeAverageAmbient() * highlightMask * 0.5f;

            // The occlusion colours the light (:386-388).
            float3 occlusion = eyeOcclusion.Sample(secondOwnSampler, input.uv).rgb;
            vertexLight *= lerp(eyeOcclusionColour.rgb, float3(1.0f, 1.0f, 1.0f), occlusion);

            // **No `ENV_MAP_SCALE`** (:395-396 — the scaled line is the commented one), and **read through sRGB**
            // (`EnableSRGBRead( SHADER_SAMPLER2, true )`, eye_refract_helper.cpp:217). This renderer uploads every cube
            // linear (`UploadCube`, for the generic paths' bakes), so an 8-bit one is decoded here; TF2's eye cube is 8-bit
            // only (`eye-reflection-cubemap-` ships no `.hdr`), and sRGB reading does not apply to a float one.
            float3 cubeSample = envMap.Sample(cubeSampler, reflected).rgb;
            float3 reflection = eyeScalars.y * (eyeScalars.z > 0.5f ? EyeSrgbToLinear(cubeSample) : cubeSample);

            // Combine (:430-445).
            float3 result = irisColour.rgb;
            result += corneaNoise * 0.1f;
            result *= vertexLight + irisLighting;
            result += reflection * vertexLight;
            result += highlights;

            // `FinalOutput( result, CalcPixelFogFactor( PIXELFOGTYPE, … ) )` (:450-451): the view's fog, a refraction view's
            // height fog included (B725 5b); alpha 1, the default `bWriteDepthToDestAlpha` false (common_ps_fxc.h:345, :364).
            return float4(ViewFog(result, input.wpos, tintControl.z, tintControl.w), 1.0f);
        }

        // `eyes_dx8_dx9_helper.cpp:445-453`: the ambient cube's luminance, saturated, and above 0.01 the glint at full;
        // below, that luminance times `SimpleSplineRemapVal( lum, 0, 0.01, 0, 1 )` (SimpleSpline: 3x² − 2x³).
        float EyeGlintDamping()
        {
            float luminance = EyeAverageAmbient();
            float x = luminance / 0.01f;
            return luminance > 0.01f ? 1.0f : luminance * (3.0f * x * x - 2.0f * x * x * x);
        }

        // **`eyes_ps2x.fxc:36-58`**: the iris over the base by its alpha, times the light, plus the glint target this eye
        // draw rendered (linear: no sRGB read on its sampler) times the damping (B725 item 3).
        float4 PsEyes(EyeVsOut input) : SV_TARGET
        {
            float4 baseSample = albedoMap.Sample(baseSampler, input.uv);
            float4 irisSample = eyeIris.Sample(firstOwnSampler, input.irisUv);
            float3 result = lerp(baseSample.rgb, irisSample.rgb, irisSample.a) * input.vertexLight;
            result += eyeGlint.Sample(clampSampler, input.glintUv).rgb * EyeGlintDamping();

            return float4(ViewFog(result, input.wpos, tintControl.z, tintControl.w), DestinationAlpha(input.wpos, tintControl.z, baseSample.a));
        }

        // **`teeth_bump_ps2x.fxc:54-101`, ps_2_b** (B725 open 4): the bump map's normal in the tangent frame, lit by
        // `PixelShaderDoLighting` with `bHalfLambert` TRUE (:74-78) — the ambient cube by that normal plus each light's
        // `color · atten · saturate( N · L · 0.5 + 0.5 )²` (common_vertexlitgeneric_dx9.h:86-136, :259-319) — and
        // `PixelShaderDoSpecularLighting` (:321-390) at `$phongexponent`, or from the bump's alpha where that is 0
        // (:69-71); `( specular · base.a + base.rgb · diffuse ) · darkening`, alpha 1 (:93, :100).
        float4 PsTeethBump(EyeVsOut input) : SV_TARGET
        {
            float4 baseSample = albedoMap.Sample(baseSampler, input.uv);
            float4 normalTexel = teethBumpMap.Sample(secondOwnSampler, input.uv);
            float3 tangentNormal = 2.0f * normalTexel.xyz - 1.0f;
            float3 normal = normalize(tangentNormal.x * input.tangent + tangentNormal.y * input.binormal + tangentNormal.z * input.nrm);

            float specularExponent = eyeScalars.y;

            if (specularExponent == 0.0f)
            {
                specularExponent = 1.0f * (1.0f - normalTexel.w) + 150.0f * normalTexel.w;
            }

            float3 eyeDir = normalize(eyePosition.xyz - input.wpos);
            float3 diffuse = EyeAmbient(normal);
            float3 specular = float3(0.0f, 0.0f, 0.0f);
            int count = EyeLightCount();

            [unroll]
            for (int light = 0; light < 4; light++)
            {
                if (light < count)
                {
                    float3 toward = EyePixelToward(light, input.wpos);
                    float3 colour = EyeLightColour(light) * EyeFalloff(input, light);
                    float wrapped = saturate(dot(normal, toward) * 0.5f + 0.5f);
                    diffuse += colour * wrapped * wrapped;

                    float3 reflected = 2.0f * normal * dot(normal, eyeDir) - eyeDir;
                    specular += pow(saturate(dot(reflected, toward)), specularExponent) * saturate(dot(normal, toward)) * colour;
                }
            }

            float3 result = (specular * baseSample.a + baseSample.rgb * diffuse) * input.vertexLight.x;

            return float4(ViewFog(result, input.wpos, tintControl.z, tintControl.w), DestinationAlpha(input.wpos, tintControl.z, 1.0f));
        }

        // **`teeth_ps2x.fxc:37-48`**: the base times the vertex's light.
        float4 PsTeeth(EyeVsOut input) : SV_TARGET
        {
            float4 baseSample = albedoMap.Sample(baseSampler, input.uv);

            return float4(ViewFog(baseSample.rgb * input.vertexLight, input.wpos, tintControl.z, tintControl.w), DestinationAlpha(input.wpos, tintControl.z, baseSample.a));
        }
        """;

    /// <summary>Each face material by index, with its cornea, occlusion map and Eyes' iris uploaded.</summary>
    private readonly Dictionary<int, (Scene.EyeMaterial Material, ComPtr<ID3D11ShaderResourceView> Cornea, ComPtr<ID3D11ShaderResourceView> Occlusion, ComPtr<ID3D11ShaderResourceView> Iris, ComPtr<ID3D11ShaderResourceView> Bump)> _eyes = [];

    private ComPtr<ID3D11VertexShader> _eyeVertex;
    private ComPtr<ID3D11PixelShader> _eyeRefractPixel;
    private ComPtr<ID3D11PixelShader> _eyesPixel;
    private ComPtr<ID3D11PixelShader> _teethPixel;
    private ComPtr<ID3D11PixelShader> _teethBumpPixel;
    private ComPtr<ID3D11Buffer> _eyeConstants;

    /// <summary>
    /// <c>_rt_eyeglint</c> or <c>proc_eyeglint</c>: 32×32, eight bits a channel, linear (<c>studiorender.dll</c>
    /// <c>0x18001dcb0</c>), rewritten for each Eyes draw that has a glint into <see cref="_glintTexels"/>.
    /// </summary>
    private ComPtr<ID3D11Texture2D> _glintTexture;

    private ComPtr<ID3D11ShaderResourceView> _glintView;

    /// <summary><c>vgui/black</c>, which the engine binds for an eye with no glint (<c>0x18001e0a1</c>, <c>0x18001f55a</c>).</summary>
    private ComPtr<ID3D11Texture2D> _glintBlackTexture;

    private ComPtr<ID3D11ShaderResourceView> _glintBlack;

    private readonly byte[] _glintTexels = new byte[Scene.EyeGlint.Size * Scene.EyeGlint.Size * 4];

    /// <summary><c>r_glint_alwaysdraw</c> and <c>r_glint_procedural</c> (B725 glint review 1, 2).</summary>
    internal Scene.GlintSwitches Glint { get; set; }

    /// <summary>The materials whose own cube is 8-bit (<see cref="IsByteCube"/>), which the eye shader reads through sRGB and the others by <see cref="CubeReading"/>.</summary>
    private readonly HashSet<int> _ownByteCubes = [];

    /// <summary>Uploads a face material's extra textures, and compiles the face shaders the first time one loads (B725).</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">The context.</param>
    /// <param name="index">The material's index.</param>
    /// <param name="eye">Its parameters.</param>
    /// <remarks>
    /// **At load, not at the first face drawn**: the engine's shaders are compiled offline and bound by the material's
    /// snapshot when the material is precached; compiling three here at the first eye was a stall mid-playback.
    /// </remarks>
    private void UploadEye(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, int index, Scene.EyeMaterial eye)
    {
        EnsureEyeShaders();

        _eyes[index] = (
            eye,
            eye.Cornea is { } cornea ? Upload(device, context, cornea, srgb: false) : default,
            eye.AmbientOcclusion is { } occlusion ? Upload(device, context, occlusion) : default,
            eye.Iris is { } iris ? Upload(device, context, iris) : default,
            eye.BumpMap is { } bump ? Upload(device, context, bump, srgb: false) : default);
    }

    /// <summary>
    /// Whether a cube is stored eight bits a channel, which the eye shader reads through sRGB (B725 review): EyeRefract's
    /// cube sampler is an sRGB read whatever is bound (`eye_refract_helper.cpp:217`), and ours uploads byte cubes linear
    /// (<c>UploadCube</c>). Named formats only, so a half-float bake — or any wider format added later — is sampled raw.
    /// </summary>
    /// <param name="faces">The cube's faces.</param>
    /// <returns>Whether the first face's format is an 8-bit one.</returns>
    internal static bool IsByteCube(IReadOnlyList<MapTexture> faces) =>
        faces is [{ Image.Format: VtfFormat.Rgba8888 or VtfFormat.Rgb888 or VtfFormat.Bgr888 or VtfFormat.Rgb888BlueScreen
            or VtfFormat.Bgr888BlueScreen or VtfFormat.Bgra8888 or VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha or VtfFormat.Dxt3
            or VtfFormat.Dxt5 }, ..];

    /// <summary>Whether each of <c>_placedCubemaps</c> is a byte cube (<see cref="IsByteCube"/>), by the same index.</summary>
    private readonly List<bool> _placedByteCubes = [];

    /// <summary>Whether the face shaders are compiled, for the test that they are at load.</summary>
    internal bool EyeShadersCompiled => _eyeVertex.Handle is not null;

    private void ReleaseEyes()
    {
        foreach ((Scene.EyeMaterial _, ComPtr<ID3D11ShaderResourceView> cornea, ComPtr<ID3D11ShaderResourceView> occlusion, ComPtr<ID3D11ShaderResourceView> iris, ComPtr<ID3D11ShaderResourceView> bump) in _eyes.Values)
        {
            cornea.Dispose();
            occlusion.Dispose();
            iris.Dispose();
            bump.Dispose();
        }

        _eyes.Clear();
        _ownByteCubes.Clear();
    }

    private void DisposeEyes()
    {
        ReleaseEyes();
        _eyeVertex.Dispose();
        _eyeRefractPixel.Dispose();
        _eyesPixel.Dispose();
        _teethPixel.Dispose();
        _teethBumpPixel.Dispose();
        _eyeConstants.Dispose();
        _glintView.Dispose();
        _glintTexture.Dispose();
        _glintBlack.Dispose();
        _glintBlackTexture.Dispose();
    }

    /// <summary>
    /// Binds a face material's shaders and constants over the batch's ordinary binds, or answers false where it draws the
    /// ordinary way: an eye with no state from the draw (a caller that sets none).
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="material">The batch's material.</param>
    /// <param name="eyeball">The batch's eyeball, or −1.</param>
    /// <param name="eyes">The draw's eyeball states.</param>
    /// <param name="mouth">The draw's mouth, or null for the material's own <c>$forward</c> and <c>$illumfactor</c>.</param>
    /// <param name="byteCube">Whether the cube bound for this batch — its own, or the placed one an <c>env_cubemap</c>
    /// material takes — is a byte cube (<see cref="IsByteCube"/>).</param>
    /// <param name="sun">The draw's sun, for an Eyes glint.</param>
    /// <param name="locals">The draw's lamps, for an Eyes glint.</param>
    /// <returns>Whether the face shaders are bound; the caller then calls <see cref="UnbindEye"/> after the draw.</returns>
    private bool BindEye(
        ComPtr<ID3D11DeviceContext> context,
        int material,
        int eyeball,
        IReadOnlyList<Scene.EyeShading>? eyes,
        Scene.MouthShading? mouth,
        bool byteCube,
        SunLight? sun,
        IReadOnlyList<LocalLight>? locals)
    {
        if (!_eyes.TryGetValue(material, out (Scene.EyeMaterial Material, ComPtr<ID3D11ShaderResourceView> Cornea, ComPtr<ID3D11ShaderResourceView> Occlusion, ComPtr<ID3D11ShaderResourceView> Iris, ComPtr<ID3D11ShaderResourceView> Bump) eye))
        {
            return false;
        }

        Scene.EyeShading state = default;

        if (eye.Material.Shader != Scene.EyeShader.Teeth)
        {
            if (eyes is null || eyeball < 0 || eyeball >= eyes.Count)
            {
                return false;
            }

            state = eyes[eyeball];
        }

        EnsureEyeShaders();

        Scene.EyeMaterial parameters = eye.Material;

        // **Eyes renders its glint for this draw first** (B725 item 3): `0x18000f7c1` sets `$glintu`/`$glintv` and binds
        // `$glint` as the mesh's material is set up.
        (((float X, float Y, float Z, float W) U, (float X, float Y, float Z, float W) V) glint,
            ComPtr<ID3D11ShaderResourceView> glintTexture) =
            parameters.Shader == Scene.EyeShader.Eyes ? WriteGlint(context, state, sun, locals) : (default, _glintBlack);

        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_eyeConstants, 0, Map.WriteDiscard, 0, ref mapped));

        float* into = (float*)mapped.PData;

        // **Only a material flagged `$clientShader MouthShader` takes the draw's mouth** (B725 5e): studiorender's
        // `R_StudioSetupSkinAndLighting` sets the mouth up where that per-material flag is set and the model has a mouth
        // (0x1800045be-0x1800045d8, 0x180004666); any other keeps its own `$forward` and `$illumfactor`.
        Scene.MouthShading? drawn = parameters.MouthShader ? mouth : null;
        (float X, float Y, float Z) forward = drawn?.Forward ?? parameters.Forward;

        // `teeth_bump` (`hasBump = params[BUMPMAP]->IsTexture()`, teeth.cpp:88): the shader code 4, and `$phongexponent` in
        // the glossiness slot, which Teeth otherwise leaves unread.
        bool teethBump = parameters.Shader == Scene.EyeShader.Teeth && eye.Bump.Handle is not null;

        Put(into, 0, state.Origin.X, state.Origin.Y, state.Origin.Z, teethBump ? TeethBumpCode : (float)parameters.Shader);
        Put(into, 4, state.Up.X, state.Up.Y, state.Up.Z, parameters.HalfLambert ? 1f : 0f);
        Put(into, 8, state.IrisU.X, state.IrisU.Y, state.IrisU.Z, state.IrisU.W);
        Put(into, 12, state.IrisV.X, state.IrisV.Y, state.IrisV.Z, state.IrisV.W);
        Put(
            into, 16, parameters.Dilation, teethBump ? parameters.PhongExponent : parameters.Glossiness, byteCube ? 1f : 0f,
            parameters.CorneaBumpStrength);
        float rayCast = parameters.SphereTexKill ? 2f : 1f;

        Put(
            into, 20,
            material < _lightWarps.Count && _lightWarps[material].Handle is not null ? 1f : 0f,
            parameters.EyeballRadius,
            parameters.RaytraceSphere ? rayCast : 0f,
            parameters.ParallaxStrength);
        Put(
            into, 24,
            parameters.AmbientOcclusionColour.Red, parameters.AmbientOcclusionColour.Green, parameters.AmbientOcclusionColour.Blue, 0f);
        Put(into, 28, forward.X, forward.Y, forward.Z, drawn?.IllumFactor ?? parameters.IllumFactor);
        Put(into, 32, glint.U.X, glint.U.Y, glint.U.Z, glint.U.W);
        Put(into, 36, glint.V.X, glint.V.Y, glint.V.Z, glint.V.W);

        context.Unmap(_eyeConstants, 0);

        ComPtr<ID3D11PixelShader> pixel = parameters.Shader switch
        {
            Scene.EyeShader.Eyes => _eyesPixel,
            Scene.EyeShader.Teeth when teethBump => _teethBumpPixel,
            Scene.EyeShader.Teeth => _teethPixel,
            _ => _eyeRefractPixel,
        };

        context.VSSetShader(_eyeVertex, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetShader(pixel, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.VSSetConstantBuffers(EyeConstantsSlot, 1, ref _eyeConstants);
        context.PSSetConstantBuffers(EyeConstantsSlot, 1, ref _eyeConstants);

        // A material has only its own shader's (`MapAssets`' ResolveEye), so the samplers they share are asked for once.
        BindTexture(context, EyeCorneaSlot, eye.Cornea);
        BindTexture(context, EyeOcclusionSlot, eye.Occlusion);
        BindTexture(context, EyeIrisSlot, eye.Iris);
        BindTexture(context, EyeBumpSlot, eye.Bump);
        context.PSSetShaderResources(EyeGlintSlot, 1, ref glintTexture);

        return true;
    }

    /// <summary>The world's own shaders back after a face batch.</summary>
    private void UnbindEye(ComPtr<ID3D11DeviceContext> context)
    {
        context.VSSetShader(_vertexShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetShader(_pixelShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
    }

    private static void Put(float* into, int at, float x, float y, float z, float w)
    {
        into[at] = x;
        into[at + 1] = y;
        into[at + 2] = z;
        into[at + 3] = w;
    }

    private void EnsureEyeShaders()
    {
        if (_eyeVertex.Handle is not null)
        {
            return;
        }

        using D3DCompiler compiler = D3DCompiler.GetApi();
        ComPtr<ID3D10Blob> vertex = Compile(compiler, "VsEye", "vs_5_0");

        SilkMarshal.ThrowHResult(_device.CreateVertexShader(
            vertex.GetBufferPointer(), vertex.GetBufferSize(), ref Unsafe.NullRef<ID3D11ClassLinkage>(), ref _eyeVertex));
        vertex.Dispose();

        _eyeRefractPixel = PixelShader(_device, compiler, "PsEyeRefract");
        _eyesPixel = PixelShader(_device, compiler, "PsEyes");
        _teethPixel = PixelShader(_device, compiler, "PsTeeth");
        _teethBumpPixel = PixelShader(_device, compiler, "PsTeethBump");

        BufferDesc buffer = new()
        {
            ByteWidth = EyeConstantFloats * sizeof(float),
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };

        SilkMarshal.ThrowHResult(_device.CreateBuffer(in buffer, null, ref _eyeConstants));

        Texture2DDesc glint = new()
        {
            Width = Scene.EyeGlint.Size,
            Height = Scene.EyeGlint.Size,
            MipLevels = 1,
            ArraySize = 1,
            Format = Silk.NET.DXGI.Format.FormatR8G8B8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ShaderResource,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };

        SilkMarshal.ThrowHResult(_device.CreateTexture2D(in glint, null, ref _glintTexture));
        SilkMarshal.ThrowHResult(_device.CreateShaderResourceView(_glintTexture, null, ref _glintView));

        // `vgui/black`: one black texel, made once.
        Texture2DDesc black = glint with { Width = 1, Height = 1, Usage = Usage.Immutable, CPUAccessFlags = 0 };
        uint opaqueBlack = 0xFF000000u;
        SubresourceData initial = new() { PSysMem = &opaqueBlack, SysMemPitch = 4 };

        SilkMarshal.ThrowHResult(_device.CreateTexture2D(in black, in initial, ref _glintBlackTexture));
        SilkMarshal.ThrowHResult(_device.CreateShaderResourceView(_glintBlackTexture, null, ref _glintBlack));
    }

    /// <summary>
    /// <c>studiorender.dll</c> <c>0x18001e020</c> and <c>0x18001f510</c> for one Eyes draw: the glints of this eye under this
    /// draw's lights through the current view, drawn into the glint target — black where the eye is under
    /// <c>r_eyeglintlodpixels</c> wide or no light makes a glint, as <c>vgui/black</c> is — and <c>$glintu</c>/<c>$glintv</c>.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="eye">The eye's state.</param>
    /// <param name="sun">The draw's sun, the first of its lights where it reaches the model.</param>
    /// <param name="locals">Its lamps, after the sun, four lights in all as the face shaders take them.</param>
    /// <returns>The projection, and the texture <c>$glint</c> takes: the filled target, or <c>vgui/black</c>.</returns>
    /// <remarks>
    /// **Not parity in mechanism: the CPU fills the target** that the engine renders with a quad per glint through
    /// <c>eyeglint_ps2x</c>. <see cref="Scene.EyeGlint.Rasterise"/> evaluates that pixel shader at the texels D3D9's
    /// rasteriser covers and blends each quad into eight bits before the next, so the target's bytes are the engine's to
    /// within one on a rare rounding tie (the normalises, B725). Under <c>r_glint_procedural</c> the engine's own CPU
    /// regenerator, <see cref="Scene.EyeGlint.RegenerateProcedural"/>, fills it instead.
    /// </remarks>
    private (((float X, float Y, float Z, float W) U, (float X, float Y, float Z, float W) V) Projection,
        ComPtr<ID3D11ShaderResourceView> Texture) WriteGlint(
        ComPtr<ID3D11DeviceContext> context, Scene.EyeShading eye, SunLight? sun, IReadOnlyList<LocalLight>? locals)
    {
        (float X, float Y, float Z) origin = _eye ?? (0f, 0f, 0f);
        float viewportHeight = 0f;

        // The viewport only for the level of detail, which `r_glint_alwaysdraw` skips.
        if (!Glint.AlwaysDraw)
        {
            uint viewports = 1;
            Viewport viewport = default;

            context.RSGetViewports(ref viewports, ref viewport);
            viewportHeight = viewport.Height;
        }

        ((float X, float Y, float Z) right, Core.Scene.ScreenFadeView screen) =
            Scene.EyeGlint.View(_cameraContents.AsSpan(0, 16), origin, viewportHeight);
        ((float X, float Y, float Z, float W) U, (float X, float Y, float Z, float W) V) projection =
            Scene.EyeGlint.Projection(eye.Origin, eye.Radius, right, screen.Up);

        // **`mat_wireframe` (with `sv_cheats`, engine.dll `0x1800f5855`-`0x1800f5873`) sets the config's `bWireframe`, and
        // the mesh setup skips the glint under it** (`0x18000f7d1`). The engine then draws the model with studiorender's
        // own wireframe material (`R_StudioSetupSkinAndLighting`, `0x1800041c0`), not this shader at all, which `DrawModel`
        // does (B788) — so an eye reaches here under it only when that material did not load, and its glint is black. The
        // menu and the viewer's default keys are ungated by `sv_cheats` (D253, D246; B792); a config's, a bind's or a launch
        // option's set is refused without it (B791).
        if (Wireframe != 0 || (!Glint.AlwaysDraw && !Scene.EyeGlint.Drawn(screen, eye.Origin, eye.Radius)))
        {
            return (projection, _glintBlack);
        }

        Span<Scene.EyeGlintPoint> glints = stackalloc Scene.EyeGlintPoint[Scene.EyeGlint.MaxGlints];
        Span<Scene.GlintLight> lights = stackalloc Scene.GlintLight[LocalLightSlots];
        int lit = GlintLights(sun, locals, lights);
        int count = Scene.EyeGlint.Glints(eye.Origin, eye.Forward, eye.Radius, right, screen.Up, origin, lights[..lit], glints);

        if (Glint.Procedural)
        {
            // `CGlintTextureRegenerator`: the procedural texture, cleared and drawn even with no glint.
            Scene.EyeGlint.RegenerateProcedural(glints[..count], _glintTexels);
        }
        else if (count == 0)
        {
            // `0x18001f55a`: no glint, `vgui/black`, and nothing rendered.
            return (projection, _glintBlack);
        }
        else
        {
            Scene.EyeGlint.Rasterise(glints[..count], _glintTexels);
        }

        MappedSubresource mapped = default;
        const int rowBytes = Scene.EyeGlint.Size * 4;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_glintTexture, 0, Map.WriteDiscard, 0, ref mapped));

        for (int row = 0; row < Scene.EyeGlint.Size; row++)
        {
            _glintTexels.AsSpan(row * rowBytes, rowBytes).CopyTo(new Span<byte>((byte*)mapped.PData + (row * mapped.RowPitch), rowBytes));
        }

        context.Unmap(_glintTexture, 0);

        return (projection, _glintView);
    }

    /// <summary>
    /// The draw's lights as the glint reads them, in the face shaders' order (<c>EyeLightCount</c>): the sun first,
    /// <c>MATERIAL_LIGHT_DIRECTIONAL</c> with the all-zero rule's <c>a0 = 1</c> and the range the engine gives it, which
    /// cuts nothing (<c>engine.dll</c> <c>0x1800f229c</c>, <c>0x1800f2196</c>, <c>0x1800f22cd</c>); then the lamps.
    /// </summary>
    /// <param name="sun">The draw's sun, or null.</param>
    /// <param name="locals">Its lamps, or null.</param>
    /// <param name="into">Where they go; its length is the most taken.</param>
    /// <returns>How many.</returns>
    internal static int GlintLights(SunLight? sun, IReadOnlyList<LocalLight>? locals, Span<Scene.GlintLight> into)
    {
        int count = 0;

        if (sun is { } direct)
        {
            into[count++] = new Scene.GlintLight(
                true, default, (direct.DirectionX, direct.DirectionY, direct.DirectionZ), (direct.Red, direct.Green, direct.Blue),
                0f, 1f, 0f, 0f);
        }

        for (int index = 0; locals is not null && index < locals.Count && count < into.Length; index++)
        {
            LocalLight lamp = locals[index];

            into[count++] = new Scene.GlintLight(
                lamp.Directional, (lamp.X, lamp.Y, lamp.Z), lamp.Direction, (lamp.Red, lamp.Green, lamp.Blue), lamp.Range,
                lamp.Constant, lamp.Linear, lamp.Quadratic);
        }

        return count;
    }
}
