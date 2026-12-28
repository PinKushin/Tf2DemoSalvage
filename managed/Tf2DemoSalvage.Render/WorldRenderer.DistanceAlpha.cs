using System;
using System.Collections.Generic;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>`$distancealpha` on a surface of the world or a model (B1099).</summary>
internal sealed unsafe partial class WorldRenderer
{
    /// <summary>The pixel shader's constant slot for <see cref="DistanceAlphaShader.Fields"/>.</summary>
    private const uint DistanceAlphaSlot = 9;

    /// <summary>The materials whose base texture's alpha is a distance, by table index.</summary>
    private readonly Dictionary<int, VguiDistanceAlpha> _distanceAlphas = [];

    private ComPtr<ID3D11Buffer> _distanceAlphaBuffer;

    /// <summary>Binds a material's c5 to c9, where it has them.</summary>
    /// <param name="context">The context.</param>
    /// <param name="material">The material.</param>
    /// <remarks>The shader reads them where <c>opaqueDraw.z</c> says so.</remarks>
    private void BindDistanceAlpha(ComPtr<ID3D11DeviceContext> context, int material)
    {
        if (_distanceAlphas.Count == 0 || !_distanceAlphas.TryGetValue(material, out VguiDistanceAlpha? shape))
        {
            return;
        }

        if (_distanceAlphaBuffer.Handle is null)
        {
            BufferDesc description = new()
            {
                ByteWidth = DistanceAlphaShader.Floats * sizeof(float),
                Usage = Usage.Dynamic,
                BindFlags = (uint)BindFlag.ConstantBuffer,
                CPUAccessFlags = (uint)CpuAccessFlag.Write,
            };

            SilkMarshal.ThrowHResult(_device.CreateBuffer(in description, null, ref _distanceAlphaBuffer));
        }

        uint viewports = 1;
        Viewport viewport = default;
        context.RSGetViewports(ref viewports, ref viewport);

        MappedSubresource mapped = default;
        SilkMarshal.ThrowHResult(context.Map(_distanceAlphaBuffer, 0, Map.WriteDiscard, 0, ref mapped));
        DistanceAlphaShader.Write(
            shape, Math.Max(1, (int)viewport.Width), Math.Max(1, (int)viewport.Height),
            new Span<float>(mapped.PData, DistanceAlphaShader.Floats));
        context.Unmap(_distanceAlphaBuffer, 0);
        context.PSSetConstantBuffers(DistanceAlphaSlot, 1, ref _distanceAlphaBuffer);
    }
}
