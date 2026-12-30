using System;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Render;

/// <summary>`mat_picmip` as the device holds it, where everything that makes a texture on it asks (B1262).</summary>
/// <remarks>
/// The engine's is one number of its material system, which every texture's size is computed by (`materialsystem.dll` `0x1800381d0`). Filed on
/// the device, so the HUD's, the sky's and the paint kits' textures need not be handed it one by one, and any thread may ask.
/// </remarks>
internal static unsafe class Picmip
{
    private static readonly Guid Filed = new("6b0c9d5e-3d0b-4f43-9a5b-0c1262b12620");

    /// <summary>Files it.</summary>
    /// <param name="device">The device.</param>
    /// <param name="value">`mat_picmip`.</param>
    public static void Set(ComPtr<ID3D11Device> device, int value)
    {
        Guid filed = Filed;
        SilkMarshal.ThrowHResult(device.Handle->SetPrivateData(&filed, sizeof(int), &value));
    }

    /// <summary>The value filed.</summary>
    /// <param name="device">The device.</param>
    /// <returns>It, or the lowest, every texture at its full size, where none was.</returns>
    public static int Of(ComPtr<ID3D11Device> device)
    {
        int value = VtfTexture.LowestPicmip;
        uint size = sizeof(int);
        Guid filed = Filed;

        // DXGI_ERROR_NOT_FOUND, with nothing written, where none was filed.
        return device.Handle->GetPrivateData(&filed, &size, &value) < 0 ? VtfTexture.LowestPicmip : value;
    }
}
