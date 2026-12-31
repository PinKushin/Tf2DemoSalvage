using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// Draws the map's detail sprites — the grass — from geometry rebuilt for each view (B361).
/// </summary>
/// <remarks>
/// **Its own pass, because the engine has its own system.** `CDetailObjectSystem` owns one
/// material, one mesh and one draw; detail sprites are not surfaces, not props and not entities,
/// and they are not in any leaf's face list. Routing them through the world's static buffer is what
/// the first version did, and it could not fade them or turn them.
///
/// **A dynamic buffer, because a detail sprite's geometry depends on the eye.** Its alpha comes
/// from the distance to the view (`cl_detaildist` / `cl_detailfade`) and two of the three
/// orientations have their angles recomputed from the view origin every frame
/// (`CDetailModel::ComputeAngles`, `detailobjectsystem.cpp:950`). Nothing about that can be baked.
///
/// **The material is `UnlitGeneric` with `$translucent`, `$nocull`, `$vertexcolor` and
/// `$vertexalpha`**, read from the shipped `detail/detailsprites.vmt`, and the shader below is that
/// material and nothing else: the texture multiplied by the vertex colour, with the alphas
/// multiplied together. `$AlphaTestReference 0.4` is declared beside a **commented-out**
/// `$AlphaTest`, so there is no cut-out — the sheet blends.
/// </remarks>
public sealed unsafe class DetailSpriteRenderer : IDisposable
{
    /// <summary>
    /// Position, texture coordinate, colour with alpha, the frame being animated toward, the second sequence's two frames, and the card's middle.
    /// </summary>
    private const int Floats = 19;

    /// <summary>How many bytes one corner takes, which the layout offsets must agree with.</summary>
    private const int VertexStride = sizeof(float) * Floats;

    /// <summary>Sixteen floats of camera, in the slot the other renderers use.</summary>
    private const int CameraConstants = 16;

    /// <summary>The floats after the camera: the colour scale, `$addself`, the fade against the scene, and the fog and its eye.</summary>
    private const int SpriteConstants = 24;

    /// <summary>The scene's depth's slot.</summary>
    private const uint SceneDepthSlot = 4;

    /// <summary>The constant buffer slot, matching <c>WorldRenderer</c>'s.</summary>
    private const uint CameraSlot = 4;

    /// <summary>
    /// **`row_major`, multiplied from the LEFT**, matching every other renderer here and
    /// `FreeCamera.ToMatrix`.
    /// </summary>
    private const string ShaderSource = SceneDepthCopy.Shader + """
        cbuffer Camera : register(b4)
        {
            row_major float4x4 viewProjection;
            float4 colourScale;     // sprite_ps2x.fxc's GAMMA_LIGHT_SCALE for a gamma-space batch, else one (B521)
            float4 adds;            // spritecard_ps2x.fxc's combo, 1 ADDSELF, 2 ADDBASETEXTURE2, and what the vertex alpha weighs in it (B1023);
                                    // 3 is ParticleSphere (B990), -1 an UnlitGeneric's DISTANCEALPHA (B1201)
            float4 soft;           // DEPTHBLEND (B1081): one over $depthblendscale, 0 for none; 1 for UnlitGeneric's reversed z
            float4 fog;             // FogConstants (B1109): start/range, the fog type (0 off, 1 range, 2 radial), max density, 1/range
            float4 fogEye;
            float4 fogColour;       // what it goes to: black for what adds
        };

        cbuffer DistanceAlphaShape : register(b9)
        {
        """ + DistanceAlphaShader.Fields + """
        };
        """ + DistanceAlphaShader.Source + """

        // CalcPixelFogFactor (common_ps_fxc.h:250), squared as BlendPixelFog takes it.
        float Fogged(float4 params, float type, float3 eye, float4 worldPosProjZ)
        {
            float projZ = type > 1.5f ? distance(eye, worldPosProjZ.xyz) : worldPosProjZ.w;
            float factor = saturate(min(params.z, (projZ * params.w) - params.x));
            return factor * factor;
        }

        // FinalOutput's fog for the batch's shader (B1109): by the pixel, since a beam is one quad from one end to the other.
        float3 InFog(float3 colour, float4 worldPosProjZ)
        {
            return fog.y > 0.5f ? lerp(colour, fogColour.rgb, Fogged(fog, fog.y, fogEye.xyz, worldPosProjZ)) : colour;
        }

        // The frame as the opaques left it, its alpha their clip z over the range (B781).
        Texture2D<float4> sceneDepth : register(t4);

        Texture2D sheet : register(t0);
        SamplerState sheetSampler : register(s0);

        struct VsIn
        {
            float3 pos : POSITION;
            float2 uv : TEXCOORD0;
            float4 col : COLOR;
            float3 next : TEXCOORD1;
            float4 second : TEXCOORD2;
            float3 middle : TEXCOORD3;
        };

        struct VsOut
        {
            float4 pos : SV_POSITION;
            float2 uv : TEXCOORD0;
            float4 col : COLOR;
            float3 next : TEXCOORD1;
            float3 refract : TEXCOORD2;
            float4 wpos : TEXCOORD3;
            float4 second : TEXCOORD4;
            float2 adds : TEXCOORD5;
            float3 soft : TEXCOORD6;
        };

        VsOut VsMain(VsIn input)
        {
            VsOut output;
            output.pos = mul(float4(input.pos, 1.0f), viewProjection);

            // One depth for a card in the view's plane (DetailSpriteVertex.Middle).
            if (any(input.middle))
            {
                output.pos.zw = mul(float4(input.middle, 1.0f), viewProjection).zw;
            }

            output.uv = input.uv;
            output.col = input.col * colourScale;
            output.next = input.next;
            output.second = input.second;
            output.adds = float2(adds.x, adds.y * input.col.a);
            output.soft = float3(soft.x, soft.y > 0.5f ? output.pos.w - output.pos.z : output.pos.z, 0.0f);

            // splinecard_vsxx.fxc:62, "o.vScreenPos = float4(0,0,0,0)" (DetailSpriteVertex.Spline).
            if (input.next.z > 3.5f)
            {
                output.next.z -= 4.0f;
                output.soft.yz = float2(0.0f, 1.0f);
            }

            // ParticleSphere's light is added to the vertex color before FinalOutput scales both.
            if (adds.x > 2.5f)
            {
                output.second.rgb *= colourScale.rgb;
            }

            // Refract_vs20.fxc: "Map projected position to the refraction texture", y inverted, divided per pixel.
            output.refract = float3(
                (output.pos.x + output.pos.w) * 0.5f, (-output.pos.y + output.pos.w) * 0.5f, output.pos.w);
            output.wpos = float4(input.pos, output.pos.z);
            return output;
        }

        // refract_ps2x.fxc for the combos a sprite trail selects: no CUBEMAP, FADEOUTONSILHOUETTE, MASKED or
        // SECONDARY_NORMAL; BLUR 0 or 1; REFRACTTINTTEXTURE and COLORMODULATE either way (B476). The frame and the tint
        // texture are read through the sRGB curve and the result written through it, as EnableSRGBRead/Write ask.
        cbuffer Refract : register(b5)
        {
            float4 refractTintAmount;   // linear $refracttint, $refractamount
            float4 refractFlags;        // BLUR, COLORMODULATE, REFRACTTINTTEXTURE, PIXELFOGTYPE on
            float4 refractFogColour;    // FogConstants: linear colour, w the fog type (0 off, 1 range, 2 radial)
            float4 refractFogParams;    // FogConstants: start/range, -, max density, 1/range
            float4 refractEye;
        };

        Texture2D normalMap : register(t1);
        Texture2D frameCopy : register(t2);
        Texture2D tintMap : register(t3);
        SamplerState clampLinear : register(s1);

        // Each file's own, by its flags (B1003).
        SamplerState normalSampler : register(s2);
        SamplerState tintSampler : register(s3);

        static const float g_BlurFraction = 1.0f / 512.0f;
        static const float g_HalfBlurFraction = 0.5f * g_BlurFraction;

        float4 PsRefract(VsOut input) : SV_TARGET
        {
            // DecompressNormal( NORMAL_DECODE_NONE ).
            float4 vNormal = normalMap.Sample(normalSampler, input.uv);
            vNormal.xyz = vNormal.xyz * 2.0f - 1.0f;

            float3 refractTintColor = refractFlags.z > 0.5f
                ? 2.0f * refractTintAmount.rgb * tintMap.Sample(tintSampler, input.uv).rgb
                : refractTintAmount.rgb;

            float4 colorModulate = refractFlags.y > 0.5f ? input.col : float4(1.0f, 1.0f, 1.0f, 1.0f);
            refractTintColor *= colorModulate.rgb;

            float ooW = 1.0f / input.refract.z;
            float2 vRefractTexCoordNoWarp = input.refract.xy * ooW;
            float2 vRefractTexCoord = vNormal.xy;
            float scale = vNormal.a * refractTintAmount.w * colorModulate.a;
            vRefractTexCoord *= scale;
            vRefractTexCoord += vRefractTexCoordNoWarp;

            // FADEOUTONSILHOUETTE is 0, so blend is 1.
            float3 result;

            if (refractFlags.x > 0.5f)
            {
                // "use polyphase magic to convert 9 lookups into 4"
                float2 upper_2x2_loc = vRefractTexCoord - float2(g_HalfBlurFraction, g_HalfBlurFraction);
                float2 right_1x2_loc = vRefractTexCoord + float2(g_BlurFraction, -g_HalfBlurFraction);
                float2 lower_2x1_loc = vRefractTexCoord + float2(-g_HalfBlurFraction, g_BlurFraction);
                float2 singleton_loc = vRefractTexCoord + float2(g_BlurFraction, g_BlurFraction);
                result  = frameCopy.Sample(clampLinear, upper_2x2_loc).rgb * 0.4444444f;
                result += frameCopy.Sample(clampLinear, right_1x2_loc).rgb * 0.2222222f;
                result += frameCopy.Sample(clampLinear, lower_2x1_loc).rgb * 0.2222222f;
                result += frameCopy.Sample(clampLinear, singleton_loc).rgb * 0.1111111f;

                float3 unblurredColor = frameCopy.Sample(clampLinear, vRefractTexCoordNoWarp).rgb;
                result = lerp(unblurredColor, result * refractTintColor, 1.0f);
            }
            else
            {
                float3 colorWarp = frameCopy.Sample(clampLinear, vRefractTexCoord).rgb;
                float3 colorNoWarp = frameCopy.Sample(clampLinear, vRefractTexCoordNoWarp).rgb;
                colorWarp *= refractTintColor;
                result = lerp(colorNoWarp, colorWarp, 1.0f);
            }

            // FinalOutput( …, TONEMAP_SCALE_NONE ) with CalcPixelFogFactor: the range or radial fog the world's PixelFog
            // runs, toward the fog colour by the squared factor. TONEMAP_SCALE_NONE leaves the result unscaled, but the
            // colour arrives already times the tone-map scale, as shaderapi uploads it (SetRefract; B653 review).
            if (refractFlags.w > 0.5f && refractFogColour.w > 0.5f)
            {
                // Refract_vs20.fxc's worldPos_projPosZ.
                result = lerp(result, refractFogColour.rgb, Fogged(refractFogParams, refractFogColour.w, refractEye.xyz, input.wpos));
            }

            return float4(result, colorModulate.a * vNormal.a);
        }

        // DepthFeathering (common_ps_fxc.h:769-816). "as the sprite approaches the edge of our compressed depth space, the math stops working".
        // A rope's screen position is all zeros, so its own depth is 0 and its lookup is at 0 / 0. **Where that looks is not known**: 0 times one over 0 is
        // no number, and what a card samples there is its own affair. The first texel is a guess (B1081), so a rope fades here all at once, by how near
        // the scene is in the picture's corner.
        float Feathered(VsOut input)
        {
            [branch]
            if (input.soft.x <= 0.0f)
            {
                return 1.0f;
            }

            float scene = sceneDepth.Load(input.soft.z > 0.5f ? int3(0, 0, 0) : int3(input.pos.xy, 0)).a;
            float sprite = SoftParticleDepth(input.soft.y);

            return saturate(max(smoothstep(0.75f, 1.0f, scene), abs(scene - sprite) * input.soft.x * DestinationAlphaRange));
        }

        float4 PsMain(VsOut input) : SV_TARGET
        {
            // "i.argbcolor.a *= fDepthBlend" (spritecard_ps2x.fxc:147-154), which the second image's share is weighed by too.
            float feathered = Feathered(input);
            input.col.a *= feathered;
            input.adds.y *= feathered;

            float4 first = sheet.Sample(sheetSampler, input.uv);
            float4 second = sheet.Sample(sheetSampler, input.next.xy);

            [branch]
            if (adds.x < -0.5f)
            {
                float glowAlpha = Switches.w > 0.5f ? sheet.Sample(sheetSampler, input.uv + GlowParams.xy).a : 0.0f;

                first = second = DistanceAlpha(first, first.a, glowAlpha, false);
            }

            // particlesphere_ps2x.fxc:41-78 (B990): the normal map less a half, by the way to the light, and a half; times the light there, on
            // the vertex color; the map's alpha is the puff's shape. What the vertex shader worked out is in the corner (ImpactDraw.OnSphere).
            if (input.adds.x > 2.5f)
            {
                float facing = dot(first.rgb - 0.5f, (input.next - 0.5f) * 2.0f) + 0.5f;
                return float4(InFog((facing * input.second.rgb) + input.col.rgb, input.wpos), first.a * input.col.a);
            }

            // spritecard_ps2x.fxc's DUALSEQUENCE (B984), for what every shipped material asks of it: SEQUENCE_BLEND_MODE 1, the
            // first sequence's alpha over the second's color, and MAXLUMFRAMEBLEND2, whichever of its two frames is the brighter,
            // each weighed by the FIRST sequence's blend, as Valve's writes it. A blend past 2 says so (DetailSpriteVertex.Dual).
            float blend = input.next.z;
            float4 across = ddx(input.second);
            float4 down = ddy(input.second);
            float4 texel;

            [branch]
            if (blend < 1.5f)
            {
                texel = lerp(first, second, blend);
            }
            else
            {
                blend -= 2.0f;
                texel = lerp(first, second, blend);

                float3 frame = sheet.SampleGrad(sheetSampler, input.second.xy, across.xy, down.xy).rgb;
                float3 later = sheet.SampleGrad(sheetSampler, input.second.zw, across.zw, down.zw).rgb;
                float3 weight = float3(0.3f, 0.59f, 0.11f);

                texel.rgb = dot(weight, frame * (1.0f - blend)) > dot(weight, later * blend) ? frame : later;
            }

            // spritecard_ps2x.fxc:155-186: "Premultiply the alpha for a ONE:INVALPHA blend", then $addself's share of that again, or
            // $addbasetexture2's of the frame's second image, which the overbright is already on through col. $addoverblend alone is the
            // return below, unmultiplied, as Valve's is (:188).
            if (input.adds.x > 0.5f)
            {
                float alpha = texel.a * input.col.a;
                float3 lit = texel.rgb * alpha;
                float3 added = input.adds.x > 1.5f ? sheet.SampleGrad(sheetSampler, input.second.xy, across.xy, down.xy).rgb : lit;
                return float4((lit + (added * input.adds.y)) * input.col.rgb, alpha);
            }

            return float4(InFog(texel.rgb * input.col.rgb, input.wpos), texel.a * input.col.a);
        }

        // cable_ps2x.fxc:40-49 (B478): the normal map, read raw, is expanded and dotted with +Z — its blue, 2b - 1 —
        // then half-Lambert squared, ( ( 2b - 1 ) * 0.5 + 0.5 )^2 = b^2, times texture times vertex colour. Both texture
        // coordinates are the strip's one (BeamSegDraw writes one set).
        float4 PsCable(VsOut input) : SV_TARGET
        {
            float4 texel = sheet.Sample(sheetSampler, input.uv);
            float3 normal = normalMap.Sample(normalSampler, input.uv).xyz * 2.0f - 1.0f;
            float lambert = dot(normal, float3(0.0f, 0.0f, 1.0f)) * 0.5f + 0.5f;
            return float4(InFog(lambert * lambert * (texel.rgb * input.col.rgb), input.wpos), texel.a * input.col.a);
        }
        """;

    private ComPtr<ID3D11VertexShader> _vertexShader;
    private ComPtr<ID3D11PixelShader> _pixelShader;
    private ComPtr<ID3D11InputLayout> _layout;
    private ComPtr<ID3D11Buffer> _vertices;
    private ComPtr<ID3D11Buffer> _camera;
    private ComPtr<ID3D11Buffer> _distanceAlpha;
    private readonly TextureSamplers _samplers = new();
    private ComPtr<ID3D11BlendState> _blend;
    private ComPtr<ID3D11BlendState> _additiveBlend;
    private ComPtr<ID3D11BlendState> _addOverBlend;
    private ComPtr<ID3D11BlendState> _inverseAlphaAddBlend;

    /// <summary>Which blend this pass draws with.</summary>
    private SpriteBlend _mode = SpriteBlend.Translucent;

    /// <summary>Which depth state this pass draws with.</summary>
    private SpriteDepth _depth = SpriteDepth.TestNoWrite;
    private ComPtr<ID3D11DepthStencilState> _testNoWrite;
    private ComPtr<ID3D11DepthStencilState> _testAndWrite;
    private ComPtr<ID3D11DepthStencilState> _depthOff;
    private ComPtr<ID3D11RasterizerState> _noCull;

    private ComPtr<ID3D11ShaderResourceView> _sheet;

    /// <summary>How many corners the buffer can hold, so it is grown rather than remade.</summary>
    private int _capacity;

    /// <summary>How many corners the last upload put in it.</summary>
    private int _corners;

    /// <summary>One blend state, since the three differ only in two fields. No alpha: `EnableAlphaWrites( false )` (`spritecard.cpp:228`).</summary>
    private static ComPtr<ID3D11BlendState> MakeBlend(
        ComPtr<ID3D11Device> device, Blend source, Blend destination)
    {
        BlendDesc description = default;

        description.RenderTarget[0].BlendEnable = 1;
        description.RenderTarget[0].SrcBlend = source;
        description.RenderTarget[0].DestBlend = destination;
        description.RenderTarget[0].BlendOp = BlendOp.Add;
        description.RenderTarget[0].SrcBlendAlpha = Blend.One;
        description.RenderTarget[0].DestBlendAlpha = Blend.InvSrcAlpha;
        description.RenderTarget[0].BlendOpAlpha = BlendOp.Add;
        description.RenderTarget[0].RenderTargetWriteMask = (byte)(ColorWriteEnable.Red | ColorWriteEnable.Green | ColorWriteEnable.Blue);

        ComPtr<ID3D11BlendState> blend = default;
        SilkMarshal.ThrowHResult(device.CreateBlendState(in description, ref blend));

        return blend;
    }

    /// <summary>One depth state; the three differ in whether the test runs and whether depth is written.</summary>
    private static ComPtr<ID3D11DepthStencilState> MakeDepth(
        ComPtr<ID3D11Device> device, bool enable, DepthWriteMask write)
    {
        DepthStencilDesc description = new()
        {
            DepthEnable = enable,
            DepthWriteMask = write,
            DepthFunc = DefaultDepth.Func,
        };

        ComPtr<ID3D11DepthStencilState> depth = default;
        SilkMarshal.ThrowHResult(device.CreateDepthStencilState(in description, ref depth));

        return depth;
    }

    private DetailSpriteRenderer(
        ComPtr<ID3D11VertexShader> vertexShader,
        ComPtr<ID3D11PixelShader> pixelShader,
        ComPtr<ID3D11PixelShader> refractShader,
        ComPtr<ID3D11InputLayout> layout)
    {
        _vertexShader = vertexShader;
        _pixelShader = pixelShader;
        _refractShader = refractShader;
        _layout = layout;
    }

    private ComPtr<ID3D11PixelShader> _refractShader;
    private ComPtr<ID3D11PixelShader> _cableShader;
    private ComPtr<ID3D11ShaderResourceView> _cableBump;
    private ComPtr<ID3D11Buffer> _refractConstants;
    private ComPtr<ID3D11SamplerState> _clampSampler;
    private ComPtr<ID3D11ShaderResourceView> _refractNormal;
    private ComPtr<ID3D11ShaderResourceView> _refractFrame;
    private ComPtr<ID3D11ShaderResourceView> _refractTint;
    private Tf2DemoSalvage.Scene.RefractMaterial? _refract;

    /// <summary>
    /// Draws the next batches through the <c>Refract</c> shader instead of the sheet — or, with null, the sheet again
    /// (B476).
    /// </summary>
    /// <param name="refract">The material's parameters, or null.</param>
    /// <param name="normal">Its normal map, uploaded raw.</param>
    /// <param name="frame">The copy of the frame it warps, <c>_rt_PowerOfTwoFB</c>.</param>
    /// <param name="tint">Its tint texture, uploaded through the sRGB curve; a null handle when it has none.</param>
    /// <param name="fog">The fog in force, or null for none.</param>
    /// <param name="eye">Where the camera is, for radial fog.</param>
    /// <param name="toneMapScale">
    /// The view's tone-map scale, folded into the fog colour as shaderapi folds it into c29 under integer HDR
    /// (0x180025c98-0x180025cd7); Refract never disables that (refract_dx9_helper.cpp:213). B653 review.
    /// </param>
    public void SetRefract(
        Tf2DemoSalvage.Scene.RefractMaterial? refract,
        ComPtr<ID3D11ShaderResourceView> normal = default,
        ComPtr<ID3D11ShaderResourceView> frame = default,
        ComPtr<ID3D11ShaderResourceView> tint = default,
        Tf2DemoSalvage.Core.Scene.SceneFog? fog = null,
        System.Numerics.Vector3 eye = default,
        float toneMapScale = 1f)
    {
        _refract = refract;
        _refractNormal = normal;
        _refractFrame = frame;
        _refractTint = tint;
        _refractFog = FogConstants.For(fog);

        for (int channel = 0; channel < 3; channel++)
        {
            _refractFog[channel] *= toneMapScale;
        }
        _refractEye = eye;
    }

    /// <summary>
    /// Draws the next batches through the <c>Cable</c> shader's bump term with this normal map, uploaded raw — or, with a
    /// null handle, without it (B478).
    /// </summary>
    /// <param name="bump">The material's <c>$bumpmap</c>.</param>
    public void SetCableBump(ComPtr<ID3D11ShaderResourceView> bump) => _cableBump = bump;

    private float[] _refractFog = new float[8];
    private System.Numerics.Vector3 _refractEye;

    /// <summary>Binds the refract pass's inputs: <c>c1</c> linear, <c>c5.x</c>, and the three combos as flags.</summary>
    private void BindRefract(ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, Tf2DemoSalvage.Scene.RefractMaterial refract)
    {
        if (_refractConstants.Handle is null)
        {
            BufferDesc description = new()
            {
                ByteWidth = 20 * sizeof(float),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.ConstantBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            SilkMarshal.ThrowHResult(device.CreateBuffer(in description, ref Unsafe.NullRef<SubresourceData>(), ref _refractConstants));

            // _rt_PowerOfTwoFB is created clamped in s and t (texture flags 0xc, engine.dll 0x1800f69cb).
            SamplerDesc clamp = new()
            {
                Filter = Filter.MinMagMipLinear,
                AddressU = TextureAddressMode.Clamp,
                AddressV = TextureAddressMode.Clamp,
                AddressW = TextureAddressMode.Clamp,
                ComparisonFunc = ComparisonFunc.Never,
                MaxLOD = float.MaxValue,
            };

            SilkMarshal.ThrowHResult(device.CreateSamplerState(in clamp, ref _clampSampler));
        }

        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_refractConstants, 0, Map.WriteDiscard, 0, ref mapped));

        float* into = (float*)mapped.PData;

        // SetPixelShaderConstantGammaToLinear( 1, REFRACTTINT ) (refract_dx9_helper.cpp:282).
        into[0] = WorldRenderer.Linear(refract.RefractTint.Red);
        into[1] = WorldRenderer.Linear(refract.RefractTint.Green);
        into[2] = WorldRenderer.Linear(refract.RefractTint.Blue);
        into[3] = refract.RefractAmount;
        into[4] = refract.BlurAmount;
        into[5] = refract.VertexColorModulate ? 1f : 0f;
        into[6] = _refractTint.Handle is not null ? 1f : 0f;
        into[7] = refract.Fogged ? 1f : 0f;

        for (int at = 0; at < 8; at++)
        {
            into[8 + at] = _refractFog[at];
        }

        into[16] = _refractEye.X;
        into[17] = _refractEye.Y;
        into[18] = _refractEye.Z;
        into[19] = 0f;

        context.Unmap(_refractConstants, 0);

        context.PSSetShader(_refractShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetConstantBuffers(5, 1, ref _refractConstants);
        context.PSSetSamplers(1, 1, ref _clampSampler);
        BindTexture(device, context, 1, 2, _refractNormal);
        context.PSSetShaderResources(2, 1, ref _refractFrame);
        BindTexture(device, context, 3, 3, _refractTint);
    }

    /// <summary>Binds a texture and the sampler its own flags chose, which its upload filed on the view (B1003).</summary>
    private void BindTexture(
        ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, uint slot, uint sampler, ComPtr<ID3D11ShaderResourceView> view)
    {
        ComPtr<ID3D11SamplerState> chosen = _samplers.Of(device, TextureSamplers.TagOf(view));

        context.PSSetShaderResources(slot, 1, ref view);
        context.PSSetSamplers(sampler, 1, ref chosen);
    }

    /// <summary>Compiles the shaders and builds the input layout.</summary>
    /// <param name="device">The device to create against.</param>
    /// <returns>A renderer ready to be given geometry.</returns>
    public static DetailSpriteRenderer Create(ComPtr<ID3D11Device> device)
    {
        using D3DCompiler compiler = D3DCompiler.GetApi();

        ComPtr<ID3D10Blob> vertexBytecode = ShaderBytecode.Of(compiler, ShaderSource, "VsMain", "vs_5_0");
        ComPtr<ID3D10Blob> pixelBytecode = ShaderBytecode.Of(compiler, ShaderSource, "PsMain", "ps_5_0");
        ComPtr<ID3D10Blob> refractBytecode = ShaderBytecode.Of(compiler, ShaderSource, "PsRefract", "ps_5_0");

        ComPtr<ID3D11PixelShader> refractShader = default;
        SilkMarshal.ThrowHResult(device.CreatePixelShader(
            refractBytecode.GetBufferPointer(),
            refractBytecode.GetBufferSize(),
            ref Unsafe.NullRef<ID3D11ClassLinkage>(),
            ref refractShader));
        refractBytecode.Dispose();

        ComPtr<ID3D10Blob> cableBytecode = ShaderBytecode.Of(compiler, ShaderSource, "PsCable", "ps_5_0");
        ComPtr<ID3D11PixelShader> cableShader = default;
        SilkMarshal.ThrowHResult(device.CreatePixelShader(
            cableBytecode.GetBufferPointer(),
            cableBytecode.GetBufferSize(),
            ref Unsafe.NullRef<ID3D11ClassLinkage>(),
            ref cableShader));
        cableBytecode.Dispose();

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
        byte* texture = (byte*)SilkMarshal.StringToPtr("TEXCOORD");
        byte* colour = (byte*)SilkMarshal.StringToPtr("COLOR");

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
                SemanticName = texture,
                Format = Silk.NET.DXGI.Format.FormatR32G32Float,
                AlignedByteOffset = sizeof(float) * 3,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = colour,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32A32Float,
                AlignedByteOffset = sizeof(float) * 5,
                InputSlotClass = InputClassification.PerVertexData,
            },

            // **`SemanticIndex = 1` is what makes this `TEXCOORD1` rather than a second
            // `TEXCOORD0`.** It defaults to zero, and two elements claiming the same semantic and
            // index is a layout the runtime refuses — which shows up as a failed `CreateInputLayout`
            // and nothing drawn, not as a wrong picture.
            new()
            {
                SemanticName = texture,
                SemanticIndex = 1,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 9,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texture,
                SemanticIndex = 2,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32A32Float,
                AlignedByteOffset = sizeof(float) * 12,
                InputSlotClass = InputClassification.PerVertexData,
            },
            new()
            {
                SemanticName = texture,
                SemanticIndex = 3,
                Format = Silk.NET.DXGI.Format.FormatR32G32B32Float,
                AlignedByteOffset = sizeof(float) * 16,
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
        SilkMarshal.Free((nint)texture);
        SilkMarshal.Free((nint)colour);

        vertexBytecode.Dispose();
        pixelBytecode.Dispose();

        return new DetailSpriteRenderer(vertexShader, pixelShader, refractShader, layout) { _cableShader = cableShader };
    }

    /// <summary>The one sheet every detail sprite is drawn from.</summary>
    /// <param name="sheet">Its texture, or a null handle for a map with no detail props.</param>
    /// <remarks>
    /// **One material for all of them**, because the engine has exactly one:
    /// <c>#define DETAIL_SPRITE_MATERIAL "detail/detailsprites"</c>
    /// (<c>detailobjectsystem.cpp:44</c>). The dictionary's entries are sub-rectangles of it.
    /// </remarks>
    public void SetSheet(ComPtr<ID3D11ShaderResourceView> sheet) => _sheet = sheet;

    /// <summary>Which blend this pass draws with — the material's, not a fixed one.</summary>
    /// <param name="mode">The blend the material selects.</param>
    /// <remarks>
    /// **Read from published source**, `spritecard.cpp:255-270`, and it is a three-way choice rather
    /// than a flag:
    ///
    /// <code>
    /// if ( bAdditive2ndTexture || bAddOverBlend || bAddSelf )
    ///     EnableAlphaBlending( SHADER_BLEND_ONE, SHADER_BLEND_ONE_MINUS_SRC_ALPHA );
    /// else if ( IS_FLAG_SET(MATERIAL_VAR_ADDITIVE) )
    ///     EnableAlphaBlending( SHADER_BLEND_SRC_ALPHA, SHADER_BLEND_ONE );
    /// else
    ///     EnableAlphaBlending( SHADER_BLEND_SRC_ALPHA, SHADER_BLEND_ONE_MINUS_SRC_ALPHA );
    /// </code>
    ///
    /// **It is not a rare case: 304 of TF2's 697 `SpriteCard` materials set `$additive`**, measured
    /// with `particles materials`. Drawing all of them translucent makes every spark, glow and muzzle
    /// flash in the game darker than the engine draws it and lets them occlude what is behind them
    /// instead of adding to it.
    ///
    /// **A detail sprite comes here through <see cref="SetGrass"/>**: the pass is shared, the material's choice is not.
    /// </remarks>
    /// <param name="adds">What `SpriteCard` adds to the texel, none for a material without (`spritecard.cpp:438-440`): with the blend, as they are one combo.</param>
    /// <param name="overbright">`fOverbrightFactor`, which the material's own share takes a second time.</param>
    public void SetBlend(SpriteBlend mode, SpriteAdds adds, float overbright)
    {
        _mode = mode;
        _adds = adds switch
        {
            { Sphere: true } => (3f, 0f),
            { Second: not 0f } => (2f, adds.Second),
            { Self: not 0f } => (1f, adds.Self * overbright),
            { DistanceAlpha: not null } => (-1f, 0f),
            _ => default,
        };
        _feather = (adds.Feather, adds.FeathersBySceneAlone ? 1f : 0f);
        _fogs = adds;
    }

    /// <summary>The view's fog, which the next draws take where their material does (B1109).</summary>
    /// <param name="fog">The fog in force, or null for none.</param>
    /// <param name="eye">Where the camera is, for radial fog.</param>
    /// <param name="toneMapScale">The view's tone-map scale, which the fog's color is uploaded times (<see cref="SetRefract"/>).</param>
    public void SetFog(Tf2DemoSalvage.Core.Scene.SceneFog? fog, System.Numerics.Vector3 eye, float toneMapScale)
    {
        if (fog != _fogged)
        {
            float[] packed = FogConstants.For(fog);
            _fogged = fog;
            _fog = new(packed[4], packed[3], packed[6], packed[7]);
            _fogLinear = new(packed[0], packed[1], packed[2]);
            _fogStored = fog is { } on
                ? new(FogConstants.StoredChannel(on.Red), FogConstants.StoredChannel(on.Green), FogConstants.StoredChannel(on.Blue))
                : default;
        }

        _fogEye = eye;
        _fogScale = toneMapScale;
    }

    /// <summary>
    /// The grass's material and the view's fog: `detail/detailsprites` is an <c>UnlitGeneric</c>, translucent and without `$nofog`, so it goes to the
    /// fog's color, by its distance in radial fog (`vertexlit_and_unlit_generic_ps2x.fxc`, B1109).
    /// </summary>
    /// <param name="fog">The fog in force, or null for none.</param>
    /// <param name="eye">Where the camera is.</param>
    /// <param name="toneMapScale">The view's tone-map scale.</param>
    public void SetGrass(Tf2DemoSalvage.Core.Scene.SceneFog? fog, System.Numerics.Vector3 eye, float toneMapScale)
    {
        SetBlend(SpriteBlend.Translucent, new SpriteAdds(0f) { Fog = SpriteFog.ToColor, FogsByDistance = true }, overbright: 1f);
        SetFog(fog, eye, toneMapScale);

        // It ends in `TONEMAP_SCALE_LINEAR` (`:504`), the vertex color's light times the view's exposure as the ground's is (B1226).
        SetColourScale(toneMapScale);
    }

    private SpriteAdds _fogs;
    private Tf2DemoSalvage.Core.Scene.SceneFog? _fogged;
    private System.Numerics.Vector4 _fog;
    private System.Numerics.Vector3 _fogLinear;
    private System.Numerics.Vector3 _fogStored;
    private System.Numerics.Vector3 _fogEye;
    private float _fogScale = 1f;

    /// <summary>What the next draw is fogged by; nothing where its material takes none.</summary>
    private (System.Numerics.Vector4 Fog, System.Numerics.Vector3 Eye, System.Numerics.Vector3 Color) Fog
    {
        get
        {
            if (_fogs.Fog == SpriteFog.None || _fog.Y < 0.5f)
            {
                return default;
            }

            System.Numerics.Vector3 color = _fogs.FogsAsStored ? _fogStored : _fogLinear;

            return (
                _fogs.FogsByDistance ? _fog : _fog with { Y = 1f },
                _fogEye,
                _fogs.Fog == SpriteFog.ToColor ? color * _fogScale : default);
        }
    }

    private (System.Numerics.Vector4 Fog, System.Numerics.Vector3 Eye, System.Numerics.Vector3 Color) _lastFog;

    /// <summary>What the next draws fade against, or none: no view but the main one has any (`viewrender.cpp:4511-4529`, B1081).</summary>
    /// <param name="scene">The frame as its opaques left it, depth in its alpha (<see cref="SceneDepthCopy"/>).</param>
    public void SetSceneDepth(ComPtr<ID3D11ShaderResourceView> scene) => _scene = scene;

    private ComPtr<ID3D11ShaderResourceView> _scene;
    private (float Units, float Reversed) _feather;

    /// <summary>
    /// `SetDepthFeatheringPixelShaderConstant` (shaderapidx9.dll `0x180021c50`), one over the scale, which the shader multiplies by the range; nothing
    /// where there is no scene or no scale.
    /// </summary>
    private (float Slope, float Reversed) Soft =>
        _scene.Handle is not null && _feather.Units > 0f ? (1f / _feather.Units, _feather.Reversed) : default;

    private (float Slope, float Reversed) _lastSoft;

    /// <summary>Which depth state this pass draws with — an entity sprite's render mode's (B391).</summary>
    /// <param name="depth">The depth state; particles and detail sprites keep the default, tested and unwritten.</param>
    public void SetDepth(SpriteDepth depth) => _depth = depth;

    /// <summary>What every corner's colour is multiplied by — the gamma light scale for a gamma-space batch, else one (B521).</summary>
    /// <param name="scale"><c>FinalOutput( …, TONEMAP_SCALE_GAMMA )</c>'s factor; see <see cref="GammaLightScale"/>.</param>
    public void SetColourScale(float scale) => _colourScale = scale;

    private float _colourScale = 1f;

    private (float Combo, float Weight) _adds;
    private (float Combo, float Weight) _lastAdds;

    /// <summary>Whether there is anything to draw.</summary>
    public bool HasSprites => _sheet.Handle is not null && _corners > 0;

    /// <summary>Uploads one view's quads, replacing the last view's.</summary>
    /// <param name="device">The device to create the buffer on.</param>
    /// <param name="context">The device context.</param>
    /// <param name="corners">The quads, farthest first — three corners per triangle.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corners"/> is null.</exception>
    /// <remarks>
    /// **The order is load-bearing and is not re-established here.** These blend against whatever
    /// is already in the frame buffer, so they must arrive sorted back to front;
    /// <see cref="DetailSprites.Build"/> does that and this writes them in the order it is given.
    ///
    /// **The buffer grows and is never shrunk.** A view looking across a field holds far more
    /// sprites than one facing a wall, and a buffer resized on every camera move would create and
    /// destroy a megabyte of GPU memory several times a second.
    /// </remarks>
    public void Upload(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        IReadOnlyList<DetailSpriteVertex> corners)
    {
        ArgumentNullException.ThrowIfNull(corners);

        _corners = corners.Count;

        if (_corners == 0)
        {
            return;
        }

        EnsureBuffers(device, _corners);

        MappedSubresource mapped = default;

        SubmitCounters.Upload();
        SilkMarshal.ThrowHResult(
            context.Map(_vertices, 0, Map.WriteDiscard, 0, ref mapped));

        float* into = (float*)mapped.PData;

        for (int at = 0; at < _corners; at++)
        {
            DetailSpriteVertex corner = corners[at];

            into[0] = corner.X;
            into[1] = corner.Y;
            into[2] = corner.Z;
            into[3] = corner.U;
            into[4] = corner.V;
            into[5] = corner.Red;
            into[6] = corner.Green;
            into[7] = corner.Blue;
            into[8] = corner.Alpha;
            into[9] = corner.NextU;
            into[10] = corner.NextV;
            into[11] = corner.Blend;
            into[12] = corner.SecondU;
            into[13] = corner.SecondV;
            into[14] = corner.SecondNextU;
            into[15] = corner.SecondNextV;
            into[16] = corner.Middle.X;
            into[17] = corner.Middle.Y;
            into[18] = corner.Middle.Z;

            into += Floats;
        }

        context.Unmap(_vertices, 0);
    }

    /// <summary>Draws the uploaded quads.</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">The device context.</param>
    /// <param name="viewProjection">The camera, row major, sixteen floats.</param>
    /// <exception cref="ArgumentNullException"><paramref name="viewProjection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="viewProjection"/> is not sixteen floats.</exception>
    /// <remarks>
    /// **Every piece of state this pass needs is set here rather than inherited.** That rule is
    /// written in this project's own comments twice over — a translucent pass once left a depth
    /// state on the model pass (B72) and a decal pass once left alpha blending on the props (B135)
    /// — and a pass that inherits is a pass that breaks when its neighbour is reordered.
    ///
    /// **Depth tested, never written**, which is what `$translucent` means in Valve's own shaders:
    /// `cable_dx9.cpp:55` sets `EnableDepthWrites( false )` and `EnableBlending( true )` inside one
    /// `IS_FLAG_SET( MATERIAL_VAR_TRANSLUCENT )`. Writing depth would make each blade of grass
    /// occlude the ones behind it in the buffer order rather than blending with them.
    ///
    /// **No culling, from `$nocull 1` in the shipped material.** A sprite is a flat quad seen from
    /// both sides, and half of them face away from any given eye.
    /// </remarks>
    public void Draw(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        float[] viewProjection) =>
        Draw(device, context, viewProjection, 0, _corners);

    /// <summary>Draws a run of the uploaded corners — one leaf's sprites, or part of them (B434).</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">The device context.</param>
    /// <param name="viewProjection">The camera, row major, sixteen floats.</param>
    /// <param name="firstCorner">The first corner to draw.</param>
    /// <param name="cornerCount">How many; clamped to what was uploaded.</param>
    /// <exception cref="ArgumentNullException"><paramref name="viewProjection"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="viewProjection"/> is not sixteen floats.</exception>
    public void Draw(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        float[] viewProjection,
        int firstCorner,
        int cornerCount)
    {
        ArgumentNullException.ThrowIfNull(viewProjection);

        cornerCount = Math.Min(cornerCount, _corners - firstCorner);

        if (viewProjection.Length != CameraConstants)
        {
            throw new ArgumentException(
                "A camera matrix is sixteen floats.", nameof(viewProjection));
        }

        if (!HasSprites || firstCorner < 0 || cornerCount <= 0)
        {
            return;
        }

        UploadCamera(device, context, viewProjection);

        uint stride = VertexStride;
        uint offset = 0;

        float[] factor = BlendFactor;

        context.IASetInputLayout(_layout);
        context.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
        context.IASetVertexBuffers(0, 1, ref _vertices, in stride, in offset);
        context.VSSetShader(_vertexShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.VSSetConstantBuffers(CameraSlot, 1, ref _camera);
        context.PSSetConstantBuffers(CameraSlot, 1, ref _camera);
        context.PSSetShader(_pixelShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        BindTexture(device, context, 0, 0, _sheet);

        if (_fogs.DistanceAlpha is { } shape)
        {
            DistanceAlphaShader.Bind(device, context, shape, ref _distanceAlpha);
        }

        if (Soft.Slope > 0f)
        {
            ComPtr<ID3D11ShaderResourceView> behind = _scene;
            context.PSSetShaderResources(SceneDepthSlot, 1, ref behind);
        }

        if (_refract is { } refract)
        {
            BindRefract(device, context, refract);
        }
        else if (_cableBump.Handle is not null)
        {
            context.PSSetShader(_cableShader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
            BindTexture(device, context, 1, 2, _cableBump);
        }

        context.OMSetBlendState(
            _mode switch
            {
                SpriteBlend.Additive => _additiveBlend,
                SpriteBlend.AddOver => _addOverBlend,
                SpriteBlend.InverseAlphaAdd => _inverseAlphaAddBlend,

                // **`kRenderNormal` enables no blending at all** (`sprite_dx9.cpp:229-241`, B391).
                SpriteBlend.Opaque => default,
                _ => _blend,
            },
            factor,
            0xFFFFFFFF);
        context.OMSetDepthStencilState(
            _depth switch
            {
                SpriteDepth.TestAndWrite => _testAndWrite,
                SpriteDepth.Off => _depthOff,
                _ => _testNoWrite,
            },
            0);
        context.RSSetState(_noCull);

        SubmitCounters.Draw(); context.Draw((uint)cornerCount, (uint)firstCorner);

        if (_refract is not null)
        {
            // The frame copy is drawn into again before the next refracting draw; a bound input cannot be an output.
            ComPtr<ID3D11ShaderResourceView> none = default;

            context.PSSetShaderResources(2, 1, ref none);
        }

        // **The depth state goes back to what every pass before B391 left**, for the same reason the
        // blend is turned off below: a pass that follows may inherit it, and a glow's depth-off state
        // inherited by the next pass would draw it through the world.
        context.OMSetDepthStencilState(_testNoWrite, 0);

        // **Blending is turned back OFF here, and this is not tidiness.** The model pass that
        // follows binds its own shaders, layout and camera through `BindPipeline` — but it does
        // NOT bind a blend state, so it inherits whatever the last pass left. Leaving alpha
        // blending on makes every model blend against its base texture's alpha channel, which in a
        // TF2 model material is usually an envmap mask rather than opacity: shiny metal masks to
        // near zero, so pipes ghost, a dome goes glassy and a silo's collar vanishes.
        //
        // That is B135 exactly, and it is written up in `DrawOpaqueBatches` as a defect that took
        // the owner looking at it to find, because it reads as four unrelated art faults. This pass
        // is newer than that note and re-created it within the hour.
        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), factor, 0xFFFFFFFF);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _vertices.Dispose();
        _camera.Dispose();
        _distanceAlpha.Dispose();
        _samplers.Dispose();
        _blend.Dispose();
        _additiveBlend.Dispose();
        _addOverBlend.Dispose();
        _inverseAlphaAddBlend.Dispose();
        _testNoWrite.Dispose();
        _testAndWrite.Dispose();
        _depthOff.Dispose();
        _noCull.Dispose();
        _layout.Dispose();
        _refractConstants.Dispose();
        _clampSampler.Dispose();
        _refractShader.Dispose();
        _cableShader.Dispose();
        _pixelShader.Dispose();
        _vertexShader.Dispose();

        GC.SuppressFinalize(this);
    }

    private void EnsureBuffers(ComPtr<ID3D11Device> device, int corners)
    {
        if (_capacity < corners)
        {
            _vertices.Dispose();
            _vertices = default;

            // **Doubled rather than fitted, so a camera panning across a field does not reallocate
            // every frame.** The sprite count changes continuously as the view moves, and a buffer
            // sized exactly to each view would be created and destroyed sixty times a second.
            _capacity = Math.Max(corners, _capacity * 2);

            BufferDesc description = new()
            {
                ByteWidth = (uint)(_capacity * VertexStride),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.VertexBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            ComPtr<ID3D11Buffer> buffer = default;
            SilkMarshal.ThrowHResult(device.CreateBuffer(
                in description, ref Unsafe.NullRef<SubresourceData>(), ref buffer));

            _vertices = buffer;
        }

        if (_camera.Handle is null)
        {
            BufferDesc description = new()
            {
                ByteWidth = (CameraConstants + SpriteConstants) * sizeof(float),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.ConstantBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            ComPtr<ID3D11Buffer> buffer = default;
            SilkMarshal.ThrowHResult(device.CreateBuffer(
                in description, ref Unsafe.NullRef<SubresourceData>(), ref buffer));

            _camera = buffer;
        }

        if (_blend.Handle is null)
        {
            _blend = MakeBlend(device, Blend.SrcAlpha, Blend.InvSrcAlpha);
        }

        if (_additiveBlend.Handle is null)
        {
            _additiveBlend = MakeBlend(device, Blend.SrcAlpha, Blend.One);
        }

        if (_addOverBlend.Handle is null)
        {
            _addOverBlend = MakeBlend(device, Blend.One, Blend.InvSrcAlpha);
        }

        if (_inverseAlphaAddBlend.Handle is null)
        {
            _inverseAlphaAddBlend = MakeBlend(device, Blend.InvSrcAlpha, Blend.One);
        }

        if (_testNoWrite.Handle is null)
        {
            _testNoWrite = MakeDepth(device, enable: true, DepthWriteMask.Zero);
        }

        if (_testAndWrite.Handle is null)
        {
            _testAndWrite = MakeDepth(device, enable: true, DepthWriteMask.All);
        }

        if (_depthOff.Handle is null)
        {
            _depthOff = MakeDepth(device, enable: false, DepthWriteMask.Zero);
        }

        if (_noCull.Handle is null)
        {
            RasterizerDesc description = new()
            {
                FillMode = FillMode.Solid,
                CullMode = CullMode.None,
                DepthClipEnable = 1,
            };

            ComPtr<ID3D11RasterizerState> raster = default;
            SilkMarshal.ThrowHResult(device.CreateRasterizerState(in description, ref raster));

            _noCull = raster;
        }
    }

    /// <summary>The camera and scale last written to <see cref="_camera"/>.</summary>
    private readonly float[] _lastCamera = new float[CameraConstants];

    private float _lastScale = float.NaN;

    /// <summary>The blend factor every draw passes, unread by the modes used; one array rather than one per draw.</summary>
    private static readonly float[] BlendFactor = [1f, 1f, 1f, 1f];

    private void UploadCamera(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        float[] viewProjection)
    {
        bool created = _camera.Handle is null;

        EnsureBuffers(device, 0);

        // **Mapped only when it changes** (B734): a frame's sprite draws share one camera and nearly always one scale, and
        // each effect is now a draw of its own. The buffer is this renderer's alone, so what it holds is what was last
        // written here.
        // Identity, not nearness: whether the buffer already holds these very floats (`float.Equals` per element, which
        // calls +0 and −0 the same — the same matrix to the GPU).
        if (!created &&
            BitConverter.SingleToInt32Bits(_colourScale) == BitConverter.SingleToInt32Bits(_lastScale) && _adds == _lastAdds && Soft == _lastSoft && Fog == _lastFog &&
            viewProjection.AsSpan().SequenceEqual(_lastCamera))
        {
            return;
        }

        MappedSubresource mapped = default;

        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_camera, 0, Map.WriteDiscard, 0, ref mapped));

        fixed (float* first = viewProjection)
        {
            Unsafe.CopyBlock(mapped.PData, first, CameraConstants * sizeof(float));
        }

        // `colourScale`, after the matrix: rgb the scale, alpha untouched. Then `adds`, `soft` and the fog's three.
        (float Slope, float Reversed) soft = Soft;
        (System.Numerics.Vector4 fog, System.Numerics.Vector3 eye, System.Numerics.Vector3 color) = Fog;
        Span<float> scale =
        [
            _colourScale, _colourScale, _colourScale, 1f, _adds.Combo, _adds.Weight, 0f, 0f, soft.Slope, soft.Reversed, 0f, 0f,
            fog.X, fog.Y, fog.Z, fog.W, eye.X, eye.Y, eye.Z, 0f, color.X, color.Y, color.Z, 0f,
        ];

        fixed (float* first = scale)
        {
            Unsafe.CopyBlock((float*)mapped.PData + CameraConstants, first, SpriteConstants * sizeof(float));
        }

        context.Unmap(_camera, 0);

        // Remembered only once written: a `Map` that threw leaves the buffer as it was.
        viewProjection.AsSpan().CopyTo(_lastCamera);
        _lastScale = _colourScale;
        _lastAdds = _adds;
        _lastSoft = soft;
        _lastFog = (fog, eye, color);
    }
}
