using System;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;

namespace Tf2DemoSalvage.Render;

/// <summary>`UpdateFullScreenDepthTexture` (`view_scene.cpp:117-134`): the frame as it stood when it was taken, for the depth in its alpha.</summary>
/// <remarks>
/// The opaque draws of the main view and its 3D sky leave their depth there (<see cref="WorldRenderer.DepthToAlpha"/>, B781), and what blends or is
/// alpha-tested does not: before a bush a particle fades against what was drawn behind the bush (B1081).
/// </remarks>
internal sealed unsafe class SceneDepthCopy : IDisposable
{
    /// <summary>
    /// `SoftParticleDepth` (`common_ps_fxc.h`), for the shaders that write the depth and the one that reads it: the range is 192, and 8192 under a float
    /// HDR this never has (*disassembled*, shaderapidx9.dll `0x18001ffaf`; one over it is c29.w, `0x180025cee`).
    /// </summary>
    public const string Shader = """
        static const float DestinationAlphaRange = 192.0f;

        float SoftParticleDepth(float projZ)
        {
            return projZ / DestinationAlphaRange;
        }

        """;

    private ComPtr<ID3D11Texture2D> _texture;
    private ComPtr<ID3D11ShaderResourceView> _view;
    private (uint Width, uint Height) _size;

    /// <summary>Takes it.</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">Its context.</param>
    /// <param name="frame">The target the view was drawn into, of the B8G8R8A8 family.</param>
    /// <returns>Its copy, to be read by a shader; its alpha is the scene's clip z over the range.</returns>
    public ComPtr<ID3D11ShaderResourceView> Take(ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11RenderTargetView> frame)
    {
        ComPtr<ID3D11Resource> resource = default;
        frame.GetResource(ref resource);

        ComPtr<ID3D11Texture2D> source = resource.QueryInterface<ID3D11Texture2D>();
        Texture2DDesc description = default;
        source.GetDesc(ref description);
        source.Dispose();

        if (_view.Handle is null || _size != (description.Width, description.Height))
        {
            Dispose();
            _size = (description.Width, description.Height);

            description.Format = Format.FormatB8G8R8A8Unorm;
            description.Usage = Usage.Default;
            description.BindFlags = (uint)BindFlag.ShaderResource;
            description.MiscFlags = 0;
            SilkMarshal.ThrowHResult(device.CreateTexture2D(in description, null, ref _texture));
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(_texture, null, ref _view));
        }

        context.CopyResource(_texture, resource);
        resource.Dispose();
        return _view;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _view.Dispose();
        _view = default;
        _texture.Dispose();
        _texture = default;
    }
}
