using System;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;

namespace Tf2DemoSalvage.Render;

/// <summary>The depth of what the main view's opaques drew, which its particles fade against (B1081).</summary>
/// <param name="View">The depth buffer's copy; a null handle where a view has none, as every view but the main one, and nothing fades.</param>
/// <param name="Scale">Clip z over clip w is this and <paramref name="Offset"/> over w (<see cref="Of"/>).</param>
/// <param name="Offset">See <paramref name="Scale"/>.</param>
public readonly record struct SceneDepth(ComPtr<ID3D11ShaderResourceView> View, float Scale, float Offset)
{
    /// <summary>What turns a stored depth back into a clip z, from the camera it was drawn through.</summary>
    /// <param name="view">The copy.</param>
    /// <param name="viewProjection">The camera, row major. Its clip z is its clip w by a scale and an offset, whatever way it looks.</param>
    /// <returns>It, or none for a camera with no perspective.</returns>
    public static SceneDepth Of(ComPtr<ID3D11ShaderResourceView> view, ReadOnlySpan<float> viewProjection)
    {
        float along = (viewProjection[3] * viewProjection[3]) + (viewProjection[7] * viewProjection[7]) + (viewProjection[11] * viewProjection[11]);

        if (along <= 0f)
        {
            return default;
        }

        float scale = ((viewProjection[2] * viewProjection[3]) + (viewProjection[6] * viewProjection[7]) + (viewProjection[10] * viewProjection[11])) / along;
        return new SceneDepth(view, scale, viewProjection[14] - (scale * viewProjection[15]));
    }
}

/// <summary>`UpdateFullScreenDepthTexture` (`view_scene.cpp:117-134`): a depth buffer as it stood when it was taken.</summary>
/// <remarks>
/// TF2 copies the frame buffer, whose alpha its opaque shaders write their depth to; this copies the depth buffer, which holds the same. **A copy and
/// not the buffer itself**, since the view model writes to that afterwards and its own effects fade against the world behind the gun.
/// An alpha-tested surface of the map is in both: TF2 draws it a second time for that alone (`DrawEqualDepthToDestAlpha`,
/// `lightmappedgeneric_dx9_helper.cpp:1001-1009`). *Not carried* (B781): an alpha-tested model's mesh writes nothing to that alpha
/// (`vertexlitgeneric_dx9_helper.cpp:449`, `:918`), so in TF2 a particle before a bush fades against what was drawn behind the bush.
/// </remarks>
internal sealed unsafe class SceneDepthCopy : IDisposable
{
    private ComPtr<ID3D11Texture2D> _texture;
    private ComPtr<ID3D11ShaderResourceView> _view;
    private (uint Width, uint Height) _size;

    /// <summary>Takes it.</summary>
    /// <param name="device">The device.</param>
    /// <param name="context">Its context.</param>
    /// <param name="depth">A depth buffer of <see cref="Device3D.DepthFormat"/>.</param>
    /// <returns>Its copy, to be read by a shader.</returns>
    public ComPtr<ID3D11ShaderResourceView> Take(ComPtr<ID3D11Device> device, ComPtr<ID3D11DeviceContext> context, ComPtr<ID3D11Texture2D> depth)
    {
        Texture2DDesc description = default;
        depth.GetDesc(ref description);

        if (_view.Handle is null || _size != (description.Width, description.Height))
        {
            Dispose();
            _size = (description.Width, description.Height);

            // The depth buffer's own family, so the two may be copied, and one a shader may read.
            description.Format = Format.FormatR24G8Typeless;
            description.BindFlags = (uint)BindFlag.ShaderResource;
            SilkMarshal.ThrowHResult(device.CreateTexture2D(in description, null, ref _texture));

            ShaderResourceViewDesc read = new()
            {
                Format = Format.FormatR24UnormX8Typeless,
                ViewDimension = D3DSrvDimension.D3DSrvDimensionTexture2D,
            };
            read.Anonymous.Texture2D.MipLevels = 1;
            SilkMarshal.ThrowHResult(device.CreateShaderResourceView(_texture, in read, ref _view));
        }

        context.CopyResource(_texture, depth);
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
