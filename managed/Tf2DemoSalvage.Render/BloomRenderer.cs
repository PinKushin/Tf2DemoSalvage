using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D.Compilers;
using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>TF2's bloom: <c>Generate8BitBloomTexture</c> and the post pass that adds it, over the finished 3D view (B514).</summary>
/// <remarks>
/// **Every step is Valve's** (`viewpostprocess.cpp:1522-1598`), read with sRGB off as each shader asks on Windows
/// (`EnableSRGBRead( false )`, `downsample_nohdr.cpp:61-63`, `BlurFilterY.cpp:56-58`), so the arithmetic is on GAMMA
/// values:
///
/// 1. <c>dev/downsample_non_hdr</c> to a quarter-size target: four taps, each <c>pow( c, 2.2 ) · dot( c, (0.3, 0.59,
///    0.11) )</c> — <c>r_bloomtint*</c> and <c>r_bloomtintexponent</c> (`Downsample_nohdr_ps2x.fxc:24-44`,
///    `downsample_nohdr.cpp:18-21, 97-112`), averaged. Bright pixels survive it; dark ones vanish.
/// 2. <c>dev/blurfilterx_nohdr</c>: thirteen taps at ±1.3366 … ±11.4401 texels with weights 0.2013, 0.2185 …
///    (`BlurFilter_ps2x.fxc:56-79`, `BlurFilterX.cpp:85-105`), scale 1.
/// 3. <c>dev/blurfiltery_nohdr</c>: the same taps vertically, times <c>$bloomamount</c> — **and its texel step is one
///    over the target's WIDTH** (`BlurFilterY.cpp:88-89`, <c>int height = src_texture->GetActualWidth()</c>), so the
///    vertical blur is narrower than the horizontal by the aspect ratio. Kept, because it is what TF2 draws.
/// 4. The add: the bloom target, bilinearly upsampled, added to the frame.
///
/// **The add is in gamma, and that is read, not inferred**: <c>outColor.rgb += BloomFactor * bloom</c> with the factor
/// 1 and sRGB read and write both off (`Engine_Post_ps2x.fxc:420-421`, `Engine_Post_dx9.cpp:78-84, 99-104`, which says
/// why: it emulates pre-DX10 hardware adding sRGB values directly). Without software AA or colour correction the engine
/// draws <c>dev/bloomadd</c> instead — additive, <c>$linearread_basetexture</c> and <c>$linearwrite</c> — the same sum.
/// Checked against the client: this arithmetic over TF2's own bloom-off capture gives TF2's bloom-on capture to 0-5%
/// (findings 76, "B514 part 4").
///
/// **Interpolated: the tap positions within a block.** The downsample's four taps sit 0.5 and 2.5 texels into each
/// 4×4 block; where the quad's half-texel offset lands them is D3D9 rasterisation this does not reproduce to the
/// fraction of a texel. The blur that follows spreads ±45 full-size pixels, so a sub-texel shift is not visible.
///
/// **A map's color tables go on in the same pass** (B1253), after the add and on the unclamped sum, as `Engine_Post_ps2x.fxc`'s
/// <c>PerformColorCorrection</c> has it: <c>offset = c · 31/32 + 0.5/32</c>, then
/// <c>c = c · default weight + Σ tex3D( table, offset ) · weight</c>, all of gamma values.
/// </remarks>
public sealed unsafe class BloomRenderer : IDisposable
{
    private const string ShaderSource = """
        cbuffer Bloom : register(b0)
        {
            float4 source;   // xy one over the source size, z the blur scale
            float4 step;     // xy one blur texel step in uv, z the picture's own weight under the color tables, w the bloom's
            float4 tables;   // each table's weight
        };

        Texture2D input : register(t0);
        Texture2D picture : register(t1);
        Texture3D table0 : register(t2);
        Texture3D table1 : register(t3);
        Texture3D table2 : register(t4);
        Texture3D table3 : register(t5);
        SamplerState linearClamp : register(s0);

        struct VsOut { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

        VsOut VsFull(uint id : SV_VertexID)
        {
            VsOut o;
            float2 corner = float2((id << 1) & 2, id & 2);
            o.uv = corner;
            o.pos = float4(corner * float2(2.0f, -2.0f) + float2(-1.0f, 1.0f), 0.0f, 1.0f);
            return o;
        }

        float3 Shape(float2 uv)
        {
            float3 c = input.Sample(linearClamp, uv).rgb;
            return pow(c, 2.2f) * dot(c, float3(0.3f, 0.59f, 0.11f));
        }

        float4 PsDownsample(VsOut i) : SV_TARGET
        {
            // The block's top-left texel corner, then Valve's taps at 0.5 and 2.5 texels — between texel centres.
            float2 corner = i.uv - 2.0f * source.xy;
            float3 sum = Shape(corner + float2(1.0f, 1.0f) * source.xy) + Shape(corner + float2(3.0f, 1.0f) * source.xy)
                       + Shape(corner + float2(1.0f, 3.0f) * source.xy) + Shape(corner + float2(3.0f, 3.0f) * source.xy);
            return float4(sum * 0.25f, 1.0f);
        }

        static const float Offsets[6] = { 1.3366f, 3.4295f, 5.4264f, 7.4359f, 9.4436f, 11.4401f };
        static const float Weights[6] = { 0.2185f, 0.0821f, 0.0461f, 0.0262f, 0.0162f, 0.0102f };

        float4 PsBlur(VsOut i) : SV_TARGET
        {
            float3 c = input.Sample(linearClamp, i.uv).rgb * 0.2013f;

            [unroll]
            for (int k = 0; k < 6; k++)
            {
                float2 o = step.xy * Offsets[k];
                c += (input.Sample(linearClamp, i.uv + o).rgb + input.Sample(linearClamp, i.uv - o).rgb) * Weights[k];
            }

            return float4(c * source.z, 1.0f);
        }

        float4 PsAdd(VsOut i) : SV_TARGET
        {
            return float4(input.Sample(linearClamp, i.uv).rgb, 0.0f);
        }

        float4 PsCorrect(VsOut i) : SV_TARGET
        {
            float4 was = picture.Load(int3(i.pos.xy, 0));
            float3 c = was.rgb;

            // Valve compiles one shader for each number of tables (`COL_CORRECT_NUM_LOOKUPS`); the weights fall, so past the first zero there is none.
            [branch] if (step.w > 0.0f) { c += input.SampleLevel(linearClamp, i.uv, 0).rgb * step.w; }

            float3 at = c * (31.0f / 32.0f) + 0.5f / 32.0f;

            c = c * step.z + table0.SampleLevel(linearClamp, at, 0).rgb * tables.x;
            [branch] if (tables.y > 0.0f)
            {
                c += table1.SampleLevel(linearClamp, at, 0).rgb * tables.y;
                [branch] if (tables.z > 0.0f)
                {
                    c += table2.SampleLevel(linearClamp, at, 0).rgb * tables.z + table3.SampleLevel(linearClamp, at, 0).rgb * tables.w;
                }
            }

            return float4(c, was.a);
        }
        """;

    /// <summary>The floats of the constant buffer.</summary>
    private const int ConstantFloats = 12;

    /// <summary>`COLOR_CORRECTION_MAX_TABLES`.</summary>
    private const int MostTables = 4;

    private ComPtr<ID3D11VertexShader> _vertex;
    private ComPtr<ID3D11PixelShader> _downsample;
    private ComPtr<ID3D11PixelShader> _blur;
    private ComPtr<ID3D11PixelShader> _add;
    private ComPtr<ID3D11PixelShader> _correct;

    /// <summary>Each table on the device, made when it is first drawn with. A map names a handful, and another map's are let go.</summary>
    private readonly Dictionary<ColorTable, ComPtr<ID3D11ShaderResourceView>> _tables = [];

    private ComPtr<ID3D11Buffer> _constants;
    private ComPtr<ID3D11SamplerState> _sampler;
    private ComPtr<ID3D11BlendState> _additive;
    private ComPtr<ID3D11DepthStencilState> _noDepth;
    private ComPtr<ID3D11RasterizerState> _noCull;

    private (int Width, int Height) _size;
    private ComPtr<ID3D11Texture2D> _frame;
    private ComPtr<ID3D11ShaderResourceView> _frameView;
    private readonly ComPtr<ID3D11Texture2D>[] _small = new ComPtr<ID3D11Texture2D>[2];
    private readonly ComPtr<ID3D11ShaderResourceView>[] _smallView = new ComPtr<ID3D11ShaderResourceView>[2];
    private readonly ComPtr<ID3D11RenderTargetView>[] _smallTarget = new ComPtr<ID3D11RenderTargetView>[2];

    private BloomRenderer()
    {
    }

    /// <summary>Compiles the passes and makes the fixed state.</summary>
    /// <param name="device">The device.</param>
    /// <returns>The renderer.</returns>
    public static BloomRenderer Create(ComPtr<ID3D11Device> device)
    {
        BloomRenderer? bloom = new();

        try
        {
            bloom.Build(device);
            BloomRenderer built = bloom;
            bloom = null;
            return built;
        }
        finally
        {
            bloom?.Dispose();
        }
    }

    private void Build(ComPtr<ID3D11Device> device)
    {
        BloomRenderer bloom = this;
        using D3DCompiler compiler = D3DCompiler.GetApi();

        bloom._vertex = Vertex(device, compiler, ShaderSource, "VsFull");
        bloom._downsample = Pixel(device, compiler, ShaderSource, "PsDownsample");
        bloom._blur = Pixel(device, compiler, ShaderSource, "PsBlur");
        bloom._add = Pixel(device, compiler, ShaderSource, "PsAdd");
        bloom._correct = Pixel(device, compiler, ShaderSource, "PsCorrect");

        BufferDesc buffer = new()
        {
            ByteWidth = ConstantFloats * sizeof(float),
            Usage = Usage.Dynamic,
            BindFlags = (uint)BindFlag.ConstantBuffer,
            CPUAccessFlags = (uint)CpuAccessFlag.Write,
        };
        SilkMarshal.ThrowHResult(device.CreateBuffer(in buffer, null, ref bloom._constants));

        SamplerDesc sampler = new()
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue,
        };
        SilkMarshal.ThrowHResult(device.CreateSamplerState(in sampler, ref bloom._sampler));

        BlendDesc blend = default;
        blend.RenderTarget[0] = new RenderTargetBlendDesc
        {
            BlendEnable = 1,
            SrcBlend = Blend.One,
            DestBlend = Blend.One,
            BlendOp = BlendOp.Add,
            SrcBlendAlpha = Blend.Zero,
            DestBlendAlpha = Blend.One,
            BlendOpAlpha = BlendOp.Add,
            RenderTargetWriteMask = (byte)ColorWriteEnable.All,
        };
        SilkMarshal.ThrowHResult(device.CreateBlendState(in blend, ref bloom._additive));

        DepthStencilDesc depth = default;
        SilkMarshal.ThrowHResult(device.CreateDepthStencilState(in depth, ref bloom._noDepth));

        RasterizerDesc raster = new() { FillMode = FillMode.Solid, CullMode = CullMode.None, DepthClipEnable = 1 };
        SilkMarshal.ThrowHResult(device.CreateRasterizerState(in raster, ref bloom._noCull));
    }

    /// <summary>Blooms the back buffer in place: downsample, blur twice, add; and colors it by the map's tables.</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">The context; its render target and viewport are left for the caller to restore.</param>
    /// <param name="backBuffer">The frame, <c>B8G8R8A8_UNORM</c>.</param>
    /// <param name="gammaTarget">A NON-sRGB view of the frame, so the add happens on the stored gamma values.</param>
    /// <param name="width">The frame's width.</param>
    /// <param name="height">The frame's height.</param>
    /// <param name="amount"><c>GetBloomAmount()</c>, the vertical blur's <c>$bloomamount</c>; 0 for no bloom.</param>
    /// <param name="correction">The map's color tables; <see cref="ColorCorrectionDraw.None"/> for none.</param>
    public void Draw(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<ID3D11Texture2D> backBuffer,
        ComPtr<ID3D11RenderTargetView> gammaTarget,
        int width,
        int height,
        float amount,
        ColorCorrectionDraw correction)
    {
        ArgumentNullException.ThrowIfNull(correction);

        if ((amount <= 0f && correction.Tables.Count == 0) || width < 4 || height < 4)
        {
            return;
        }

        EnsureTargets(device, width, height);
        context.CopyResource(_frame, backBuffer);

        int smallWidth = width / 4;
        int smallHeight = height / 4;
        float* blendFactor = stackalloc float[4] { 1f, 1f, 1f, 1f };

        context.IASetInputLayout(default(ComPtr<ID3D11InputLayout>));
        context.IASetPrimitiveTopology(D3DPrimitiveTopology.D3DPrimitiveTopologyTrianglelist);
        context.VSSetShader(_vertex, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetConstantBuffers(0, 1, ref _constants);
        context.PSSetSamplers(0, 1, ref _sampler);
        context.OMSetDepthStencilState(_noDepth, 0);
        context.RSSetState(_noCull);
        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), blendFactor, 0xFFFFFFFF);

        Viewport small = new(0f, 0f, smallWidth, smallHeight, 0f, 1f);
        context.RSSetViewports(1, in small);

        if (amount > 0f)
        {
            Pass(context, _downsample, _frameView, _smallTarget[0], (1f / width, 1f / height, 0f), (0f, 0f));
            Pass(context, _blur, _smallView[0], _smallTarget[1], (0f, 0f, 1f), (1f / smallWidth, 0f));
            Pass(context, _blur, _smallView[1], _smallTarget[0], (0f, 0f, amount), (0f, 1f / smallWidth));
        }

        Viewport full = new(0f, 0f, width, height, 0f, 1f);
        context.RSSetViewports(1, in full);

        ComPtr<ID3D11ShaderResourceView> none = default;

        if (correction.Tables.Count > 0)
        {
            Correct(device, context, gammaTarget, amount > 0f, correction);
        }
        else
        {
            context.OMSetBlendState(_additive, blendFactor, 0xFFFFFFFF);
            Pass(context, _add, _smallView[0], gammaTarget, (0f, 0f, 0f), (0f, 0f));
        }

        context.PSSetShaderResources(0, 1, ref none);
        context.OMSetBlendState(default(ComPtr<ID3D11BlendState>), blendFactor, 0xFFFFFFFF);
    }

    /// <summary>The add and the tables in one pass, over the frame's copy.</summary>
    private void Correct(
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<ID3D11RenderTargetView> target,
        bool blooms,
        ColorCorrectionDraw correction)
    {
        int count = Math.Min(correction.Tables.Count, MostTables);
        Span<float> weights = stackalloc float[MostTables];
        weights.Clear();

        // Another map's tables are let go once this many are held.
        if (_tables.Count > 4 * MostTables)
        {
            ReleaseTables();
        }

        context.PSSetShaderResources(1, 1, ref _frameView);

        for (int at = 0; at < count; at++)
        {
            (ColorTable table, weights[at]) = correction.Tables[at];

            if (!_tables.TryGetValue(table, out ComPtr<ID3D11ShaderResourceView> view))
            {
                view = Upload(device, table);
                _tables[table] = view;
            }

            context.PSSetShaderResources((uint)(2 + at), 1, ref view);
        }

        Pass(
            context, _correct, _smallView[0], target, (0f, 0f, 0f), (0f, 0f), (correction.Unchanged, blooms ? 1f : 0f),
            (weights[0], weights[1], weights[2], weights[3]));

        ComPtr<ID3D11ShaderResourceView> none = default;

        for (uint slot = 1; slot < 2 + MostTables; slot++)
        {
            context.PSSetShaderResources(slot, 1, ref none);
        }
    }

    /// <summary>A table as a 32 by 32 by 32 texture, linear between its entries and clamped, read as the bytes are.</summary>
    private static ComPtr<ID3D11ShaderResourceView> Upload(ComPtr<ID3D11Device> device, ColorTable table)
    {
        const int Edge = ColorTable.Edge;
        ReadOnlySpan<byte> rgb = table.Rgb.Span;
        byte[] texels = new byte[Edge * Edge * Edge * 4];

        for (int from = 0, to = 0; to < texels.Length; from += 3, to += 4)
        {
            (texels[to], texels[to + 1], texels[to + 2], texels[to + 3]) = (rgb[from], rgb[from + 1], rgb[from + 2], 255);
        }

        Texture3DDesc desc = new()
        {
            Width = Edge,
            Height = Edge,
            Depth = Edge,
            MipLevels = 1,
            Format = Silk.NET.DXGI.Format.FormatR8G8B8A8Unorm,
            Usage = Usage.Immutable,
            BindFlags = (uint)BindFlag.ShaderResource,
        };
        ComPtr<ID3D11Texture3D> texture = default;
        ComPtr<ID3D11ShaderResourceView> view = default;

        fixed (byte* data = texels)
        {
            SubresourceData initial = new() { PSysMem = data, SysMemPitch = Edge * 4, SysMemSlicePitch = Edge * Edge * 4 };
            SilkMarshal.ThrowHResult(device.CreateTexture3D(in desc, in initial, ref texture));
        }

        try
        {
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(texture, null, ref view));
        }
        finally
        {
            // The view holds it.
            texture.Dispose();
        }

        return view;
    }

    private void ReleaseTables()
    {
        foreach (ComPtr<ID3D11ShaderResourceView> view in _tables.Values)
        {
            view.Dispose();
        }

        _tables.Clear();
    }

    private void Pass(
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<ID3D11PixelShader> shader,
        ComPtr<ID3D11ShaderResourceView> input,
        ComPtr<ID3D11RenderTargetView> output,
        (float X, float Y, float Scale) source,
        (float X, float Y) step,
        (float Unchanged, float Bloom) share = default,
        (float X, float Y, float Z, float W) tables = default)
    {
        // Unbind the input before it can be an output of the next pass, then bind this pass's pair.
        ComPtr<ID3D11ShaderResourceView> none = default;
        context.PSSetShaderResources(0, 1, ref none);
        context.OMSetRenderTarget(output, default);

        MappedSubresource mapped = default;
        SubmitCounters.Upload(); SilkMarshal.ThrowHResult(context.Map(_constants, 0, Map.WriteDiscard, 0, ref mapped));
        float* into = (float*)mapped.PData;
        (into[0], into[1], into[2], into[3]) = (source.X, source.Y, source.Scale, 0f);
        (into[4], into[5], into[6], into[7]) = (step.X, step.Y, share.Unchanged, share.Bloom);
        (into[8], into[9], into[10], into[11]) = tables;
        context.Unmap(_constants, 0);

        context.PSSetShader(shader, ref Unsafe.NullRef<ComPtr<ID3D11ClassInstance>>(), 0);
        context.PSSetShaderResources(0, 1, ref input);
        SubmitCounters.Draw(); context.Draw(3, 0);
    }

    private void EnsureTargets(ComPtr<ID3D11Device> device, int width, int height)
    {
        if (_size == (width, height))
        {
            return;
        }

        ReleaseTargets();
        _size = (width, height);

        // The copy of the frame: the back buffer's own format, read WITHOUT the sRGB curve.
        Texture2DDesc frame = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.ShaderResource,
        };
        SilkMarshal.ThrowHResult(device.CreateTexture2D(in frame, null, ref _frame));
        SilkMarshal.ThrowHResult(device.CreateShaderResourceView(_frame, null, ref _frameView));

        // `_rt_SmallFB0/1`: a quarter of the frame each way, eight bits per channel.
        Texture2DDesc small = frame with
        {
            Width = (uint)(width / 4),
            Height = (uint)(height / 4),
            BindFlags = (uint)(BindFlag.ShaderResource | BindFlag.RenderTarget),
        };

        for (int i = 0; i < 2; i++)
        {
            SilkMarshal.ThrowHResult(device.CreateTexture2D(in small, null, ref _small[i]));
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(_small[i], null, ref _smallView[i]));
            SilkMarshal.ThrowHResult(device.CreateRenderTargetView(_small[i], null, ref _smallTarget[i]));
        }
    }

    private void ReleaseTargets()
    {
        _frameView.Dispose();
        _frame.Dispose();
        _frameView = default;
        _frame = default;

        for (int i = 0; i < 2; i++)
        {
            _smallTarget[i].Dispose();
            _smallView[i].Dispose();
            _small[i].Dispose();
            _smallTarget[i] = default;
            _smallView[i] = default;
            _small[i] = default;
        }

        _size = default;
    }

    /// <summary>Compiles one vertex shader out of an HLSL source.</summary>
    internal static ComPtr<ID3D11VertexShader> Vertex(ComPtr<ID3D11Device> device, D3DCompiler compiler, string hlsl, string entry)
    {
        ComPtr<ID3D10Blob> code = ShaderBytecode.Of(compiler, hlsl, entry, "vs_5_0");
        ComPtr<ID3D11VertexShader> shader = default;
        SilkMarshal.ThrowHResult(device.CreateVertexShader(
            code.GetBufferPointer(), code.GetBufferSize(), ref Unsafe.NullRef<ID3D11ClassLinkage>(), ref shader));
        code.Dispose();
        return shader;
    }

    /// <summary>Compiles one pixel shader out of an HLSL source.</summary>
    internal static ComPtr<ID3D11PixelShader> Pixel(ComPtr<ID3D11Device> device, D3DCompiler compiler, string hlsl, string entry)
    {
        ComPtr<ID3D10Blob> code = ShaderBytecode.Of(compiler, hlsl, entry, "ps_5_0");
        ComPtr<ID3D11PixelShader> shader = default;
        SilkMarshal.ThrowHResult(device.CreatePixelShader(
            code.GetBufferPointer(), code.GetBufferSize(), ref Unsafe.NullRef<ID3D11ClassLinkage>(), ref shader));
        code.Dispose();
        return shader;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        ReleaseTargets();
        ReleaseTables();
        _vertex.Dispose();
        _downsample.Dispose();
        _blur.Dispose();
        _add.Dispose();
        _correct.Dispose();
        _constants.Dispose();
        _sampler.Dispose();
        _additive.Dispose();
        _noDepth.Dispose();
        _noCull.Dispose();
    }
}
