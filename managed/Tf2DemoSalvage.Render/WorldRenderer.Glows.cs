using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// `CGlowObjectManager::RenderGlowEffects` (glow_outline_effect.cpp, B1228): each outlined thing in its one color into a picture the size of the
/// frame, then that color two pixels round each shape, over the frame.
/// </summary>
/// <remarks>
/// The engine marks every shape in the stencil, whatever hides it, and draws the edge where there is no mark (:160-370); the picture's alpha is
/// that mark here. `dev/glow_color` is `UnlitGeneric` over white with `$ignorez`, `$linearwrite`: the color taken from gamma to linear, times the
/// tone-map scale, written as it is. `dev/halo_add_to_screen` is `haloaddoutline_ps20` with `$linearread_basetexture`, `$linearwrite`: read and
/// written as it is, so the edge is blended in stored values.
/// </remarks>
internal sealed unsafe partial class WorldRenderer
{
    /// <summary>The shape's color, by the caster's vertex shader and constants, and the edge.</summary>
    private const string GlowShaderText = """

        float4 PsGlow() : SV_TARGET
        {
            return shadowColour;
        }

        struct GlowEdge
        {
            float4 pos : SV_POSITION;
            float2 uv  : TEXCOORD0;
        };

        // casterTransform0: the rectangle's left, top, right and bottom texture coordinates (`DrawScreenSpaceRectangle`).
        GlowEdge VsGlowEdge(uint id : SV_VertexID)
        {
            float2 along = float2(id == 2 ? 2.0f : 0.0f, id == 1 ? 2.0f : 0.0f);
            GlowEdge output;

            output.pos = float4((along.x * 2.0f) - 1.0f, 1.0f - (along.y * 2.0f), 0.0f, 1.0f);
            output.uv = lerp(casterTransform0.xy, casterTransform0.zw, along);
            return output;
        }

        // `haloaddoutline_ps2x.fxc`: the most of four samples two pixels off each way, its own most the share it takes; none where a shape is.
        float4 PsGlowEdge(GlowEdge input) : SV_TARGET
        {
            if (shadowAtlas.Load(int3(input.pos.xy, 0)).a > 0.0f)
            {
                discard;
            }

            float2 off = 2.0f * shadowTexel.xy;
            float3 result = shadowAtlas.Sample(shadowSampler, input.uv + off).rgb;

            result = max(result, shadowAtlas.Sample(shadowSampler, input.uv + float2(off.x, -off.y)).rgb);
            result = max(result, shadowAtlas.Sample(shadowSampler, input.uv + float2(-off.x, off.y)).rgb);
            result = max(result, shadowAtlas.Sample(shadowSampler, input.uv - off).rgb);
            return float4(result, max(result.r, max(result.g, result.b)));
        }
        """;

    private (int Width, int Height) _glowSize;
    private ComPtr<ID3D11Texture2D> _glowPicture;
    private ComPtr<ID3D11RenderTargetView> _glowTarget;
    private ComPtr<ID3D11ShaderResourceView> _glowView;
    private ComPtr<ID3D11PixelShader> _glowPixel;
    private ComPtr<ID3D11VertexShader> _glowEdgeVertex;
    private ComPtr<ID3D11PixelShader> _glowEdgePixel;
    private ComPtr<ID3D11BlendState> _glowBlend;
    private ComPtr<ID3D11BlendState> _glowEdgeBlend;

    /// <summary>Draws the frame's outlines over it.</summary>
    /// <param name="context">The context; its targets, viewport and depth state are the caller's to put back.</param>
    /// <param name="draws">The outlines.</param>
    /// <param name="instances">Each entity's models as posed this frame.</param>
    /// <param name="camera">The view's matrix.</param>
    /// <param name="gammaTarget">The frame, written with no curve.</param>
    /// <param name="width">Its width.</param>
    /// <param name="height">Its height.</param>
    public void DrawGlows(
        ComPtr<ID3D11DeviceContext> context,
        IReadOnlyList<GlowDraw> draws,
        IReadOnlyDictionary<int, List<ModelInstance>> instances,
        float[] camera,
        ComPtr<ID3D11RenderTargetView> gammaTarget,
        int width,
        int height)
    {
        EnsureShadowPipeline();
        EnsureGlowPipeline(width, height);

        float* clear = stackalloc float[4] { 0f, 0f, 0f, 0f };
        float* factor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        // `RenderGlowModels` (:88-154): no depth, `$ignorez`; back faces culled whatever the model's own materials say, `dev/glow_color` stating no `$nocull`.
        context.OMSetRenderTarget(_glowTarget, default(ComPtr<ID3D11DepthStencilView>));
        context.ClearRenderTargetView(_glowTarget, clear);

        Viewport scene = PixelCentre.Scene(0, 0, width, height);
        context.RSSetViewports(1, in scene);
        BindShadowBuild(context);
        context.RSSetState(_modelCull);
        context.PSSetShader(_glowPixel, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.OMSetBlendState(_glowBlend, factor, 0xFFFFFFFF);
        camera.AsSpan(0, 16).CopyTo(_shadowContents);

        foreach (GlowDraw draw in draws)
        {
            (_shadowContents[24], _shadowContents[25], _shadowContents[26]) =
                (GlowChannel(draw.Color.X), GlowChannel(draw.Color.Y), GlowChannel(draw.Color.Z));
            _shadowContents[27] = draw.Alpha;
            UploadShadowConstants(context);

            foreach (int entity in draw.Entities)
            {
                if (!instances.TryGetValue(entity, out List<ModelInstance>? models))
                {
                    continue;
                }

                foreach (ModelInstance instance in models)
                {
                    if (instance.Bones is { Count: > 0 } bones)
                    {
                        SetBones(context, bones);
                    }

                    DrawSilhouette(context, instance, instance.ModelPath, ownAlpha: false);
                }
            }
        }

        // The edge (:340-368): the rectangle's texels are counted against `_rt_SmallFB1`, a quarter of the frame each way, though it is the whole
        // frame's picture that is read; so the edge is drawn up to a pixel and a half off toward the picture's rim, as in TF2.
        (int smallWidth, int smallHeight) = (Math.Max(width / 4, 1), Math.Max(height / 4, 1));
        (_shadowContents[16], _shadowContents[17], _shadowContents[18], _shadowContents[19]) =
            ScreenRectangle.Edges(width, height, 0f, -0.5f, smallWidth - 1, smallHeight - 1, smallWidth, smallHeight);
        (_shadowContents[28], _shadowContents[29]) = (1f / width, 1f / height);
        UploadShadowConstants(context);

        Viewport whole = new(0f, 0f, width, height, 0f, 1f);
        context.RSSetViewports(1, in whole);
        context.OMSetRenderTarget(gammaTarget, default(ComPtr<ID3D11DepthStencilView>));
        context.IASetInputLayout(default(ComPtr<ID3D11InputLayout>));
        context.RSSetState(_bothSides);
        context.VSSetShader(_glowEdgeVertex, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetShader(_glowEdgePixel, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.OMSetBlendState(_glowEdgeBlend, factor, 0xFFFFFFFF);
        BindTexture(context, ShadowAtlasSlot, _glowView);
        context.PSSetSamplers(ShadowSamplerSlot, 1, ref _shadowSampler);
        SubmitCounters.Draw();
        context.Draw(3, 0);
        BindTexture(context, ShadowAtlasSlot, default);
        EndShadowTextures(context);
    }

    /// <summary>`SetModulationPixelShaderDynamicState_LinearColorSpace` and the pixel shader's `TONEMAP_SCALE_LINEAR`, as eight bits hold it.</summary>
    private float GlowChannel(float gamma) => Math.Clamp(Linear(gamma) * LinearLightScale, 0f, 1f);

    private void EnsureGlowPipeline(int width, int height)
    {
        if (_glowPixel.Handle is null)
        {
            using D3DCompiler compiler = D3DCompiler.GetApi();

            _glowPixel = PixelShader(_device, compiler, "PsGlow");
            _glowEdgeVertex = VertexShader(compiler, "VsGlowEdge", out ComPtr<ID3D10Blob> bytecode);
            bytecode.Dispose();
            _glowEdgePixel = PixelShader(_device, compiler, "PsGlowEdge");

            // A color under one of alpha blends over what is there; the mark only grows.
            _glowBlend = GlowBlend(Blend.SrcAlpha);

            // `$ALPHA_BLEND_COLOR_OVERLAY`: one, and one less the source's alpha (screenspace_general.cpp:198-201).
            _glowEdgeBlend = GlowBlend(Blend.One);
        }

        if (_glowSize == (width, height))
        {
            return;
        }

        ReleaseGlowPicture();
        _glowSize = (width, height);

        // `_rt_FullFrameFB`, read and written with no curve.
        Texture2DDesc picture = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Silk.NET.DXGI.Format.FormatR8G8B8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)(BindFlag.RenderTarget | BindFlag.ShaderResource),
        };

        SilkMarshal.ThrowHResult(_device.CreateTexture2D(in picture, null, ref _glowPicture));
        SilkMarshal.ThrowHResult(_device.CreateRenderTargetView(_glowPicture, null, ref _glowTarget));
        SilkMarshal.ThrowHResult(_device.CreateShaderResourceView(_glowPicture, null, ref _glowView));
    }

    private ComPtr<ID3D11BlendState> GlowBlend(Blend source)
    {
        BlendDesc blend = default;

        blend.RenderTarget[0] = new RenderTargetBlendDesc
        {
            BlendEnable = 1,
            SrcBlend = source,
            DestBlend = Blend.InvSrcAlpha,
            BlendOp = BlendOp.Add,
            SrcBlendAlpha = Blend.One,
            DestBlendAlpha = Blend.One,
            BlendOpAlpha = BlendOp.Add,
            RenderTargetWriteMask = (byte)ColorWriteEnable.All,
        };

        ComPtr<ID3D11BlendState> state = default;

        SilkMarshal.ThrowHResult(_device.CreateBlendState(in blend, ref state));
        return state;
    }

    private void ReleaseGlowPicture()
    {
        _glowView.Dispose();
        _glowTarget.Dispose();
        _glowPicture.Dispose();
        _glowView = default;
        _glowTarget = default;
        _glowPicture = default;
        _glowSize = default;
    }

    private void DisposeGlows()
    {
        ReleaseGlowPicture();
        _glowPixel.Dispose();
        _glowEdgeVertex.Dispose();
        _glowEdgePixel.Dispose();
        _glowBlend.Dispose();
        _glowEdgeBlend.Dispose();
    }
}
