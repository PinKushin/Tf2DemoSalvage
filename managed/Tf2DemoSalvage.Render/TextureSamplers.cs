using System;
using System.Collections.Generic;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// The sampler each texture is read through, chosen by its own VTF flags: <c>CTexture::SetFilteringAndClampingMode</c>
/// (<c>materialsystem.dll</c> <c>0x18003ef90</c>) and the filter half it calls (<c>0x18003ee10</c>), B1003.
/// </summary>
/// <remarks>
/// **Address**: <c>TEXTUREFLAGS_BORDER</c> is border both ways, else <c>CLAMPS</c> and <c>CLAMPT</c> each clamp their own and a
/// texture with neither repeats. **Filter**, the first that holds: <c>POINTSAMPLE</c> is nearest; <c>NOMIP</c> is linear, with no
/// mips and no anisotropy; the rest are anisotropic, whatever <c>TRILINEAR</c> and <c>ANISOTROPIC</c> say, since the force-aniso
/// level is above 1 and dxlevel above 80.
///
/// **Sixteen**, `mat_forceaniso 16` in the owner's ultra profile, which the screenshots this project compares against were
/// taken with; D3D11's maximum too. **No `MipLODBias`**: the engine's is a streaming fade, 0 at rest (B680).
/// </remarks>
internal sealed unsafe class TextureSamplers : IDisposable
{
    /// <summary><c>TEXTUREFLAGS_CLAMPS</c> (`vtf.h:37`).</summary>
    public const uint ClampS = 0x4;

    /// <summary><c>TEXTUREFLAGS_CLAMPT</c> (`vtf.h:38`).</summary>
    public const uint ClampT = 0x8;

    private const uint PointSample = 0x1;
    private const uint NoMip = 0x100;
    private const uint Border = 0x20000000;

    /// <summary>
    /// A lightmap page's, which is no file's: its min and mag filter are both 1, or both 0 with `mat_filterlightmaps 0` (`materialsystem.dll` `0x180023ee0`,
    /// `0x180027e40`), the same two a `NOMIP` and a `POINTSAMPLE` texture get (B1084). *Interpolated*: the clamp, as no read goes past a page's edge.
    /// </summary>
    /// <param name="filtered">`mat_filterlightmaps`.</param>
    /// <returns>The flags of a texture sampled like it.</returns>
    public static uint OfLightmap(bool filtered) => ClampS | ClampT | (filtered ? NoMip : PointSample);

    /// <summary>The bits that choose a sampler.</summary>
    private const uint Choosing = ClampS | ClampT | PointSample | NoMip | Border;

    private const uint MaxAnisotropy = 16;

    /// <summary>What <see cref="Tag"/>'s number is filed under on a view.</summary>
    private static readonly Guid Filed = new("6b0c9d5e-3d0b-4f43-9a5b-0c1003b10030");

    private readonly Dictionary<uint, ComPtr<ID3D11SamplerState>> _made = [];

    /// <summary>The bits of a flags word that choose a sampler: textures alike in these share one.</summary>
    /// <param name="flags">The VTF's flags.</param>
    /// <returns>Those bits.</returns>
    public static uint Key(uint flags) => flags & Choosing;

    /// <summary>The sampler a texture with these flags is read through.</summary>
    /// <param name="device">The device to make it on, the first time.</param>
    /// <param name="flags">The VTF's flags.</param>
    /// <returns>The sampler, which this keeps.</returns>
    public ComPtr<ID3D11SamplerState> Of(ComPtr<ID3D11Device> device, uint flags)
    {
        uint key = Key(flags);

        if (!_made.TryGetValue(key, out ComPtr<ID3D11SamplerState> sampler))
        {
            SamplerDesc description = Description(key);

            SilkMarshal.ThrowHResult(device.CreateSamplerState(in description, ref sampler));
            _made[key] = sampler;
        }

        return sampler;
    }

    /// <summary>The state those flags ask for.</summary>
    /// <param name="flags">The VTF's flags.</param>
    /// <returns>The description.</returns>
    internal static SamplerDesc Description(uint flags)
    {
        bool mipped = (flags & (PointSample | NoMip)) == 0;

        return new SamplerDesc
        {
            Filter = (flags & (PointSample | NoMip)) switch
            {
                0 => Filter.Anisotropic,
                NoMip => Filter.MinMagMipLinear,
                _ => Filter.MinMagMipPoint,
            },
            MaxAnisotropy = mipped ? MaxAnisotropy : 1,
            AddressU = Address(flags, ClampS),
            AddressV = Address(flags, ClampT),
            AddressW = TextureAddressMode.Wrap,
            ComparisonFunc = ComparisonFunc.Never,

            // `TexMinFilter( 0 )` and `( 1 )` write D3D9's mip filter NONE: the top level alone.
            MaxLOD = mipped ? float.MaxValue : 0f,
        };
    }

    private static TextureAddressMode Address(uint flags, uint clamps)
    {
        if ((flags & Border) != 0)
        {
            return TextureAddressMode.Border;
        }

        return (flags & clamps) != 0 ? TextureAddressMode.Clamp : TextureAddressMode.Wrap;
    }

    /// <summary>Files a texture's flags on its view, for a renderer that is handed the view alone.</summary>
    /// <param name="view">The view.</param>
    /// <param name="flags">The VTF's flags.</param>
    public static void Tag(ComPtr<ID3D11ShaderResourceView> view, uint flags)
    {
        uint key = Key(flags);

        // One with none of the bits, which is nearly all of them, needs no note.
        if (key != 0 && view.Handle is not null)
        {
            Guid filed = Filed;
            SilkMarshal.ThrowHResult(view.Handle->SetPrivateData(&filed, sizeof(uint), &key));
        }
    }

    /// <summary>The flags <see cref="Tag"/> filed on a view.</summary>
    /// <param name="view">The view.</param>
    /// <returns>Those that choose a sampler; 0 for a view with none filed.</returns>
    public static uint TagOf(ComPtr<ID3D11ShaderResourceView> view)
    {
        uint key = 0;

        if (view.Handle is not null)
        {
            uint size = sizeof(uint);
            Guid filed = Filed;

            // DXGI_ERROR_NOT_FOUND, with nothing written, where none was filed.
            if (view.Handle->GetPrivateData(&filed, &size, &key) < 0)
            {
                return 0;
            }
        }

        return key;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        foreach (ComPtr<ID3D11SamplerState> sampler in _made.Values)
        {
            sampler.Dispose();
        }

        _made.Clear();
    }
}
