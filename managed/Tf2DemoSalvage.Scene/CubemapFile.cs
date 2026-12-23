using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which file a cubemap loads from: the HDR bake, then the LDR one.</summary>
/// <remarks>
/// **`materialsystem.dll`'s own order at TF2's default `mat_hdr_level 2`.** `CShaderSystem_LoadCubeMap` (0x180050530)
/// appends `.hdr` to the name when the HDR type is not `HDR_TYPE_NONE`, and `CTexture_ReadTextureFromFile_HdrFallback`
/// (0x18003acf0) strips it again when that file is missing. Our defaults are the game's highest quality, which is HDR.
///
/// The HDR bake is `RGBA16161616F`, linear light; the LDR one is DXT1 carrying the gamma curve. Reading the LDR bake
/// through the linear cube path — what this project did before — drew every reflection brighter than TF2 draws it.
/// </remarks>
public static class CubemapFile
{
    /// <summary>The paths to try, in order.</summary>
    /// <param name="name">The texture name as a material or the map states it, without `materials/` or an extension.</param>
    /// <returns>The HDR bake's path, then the LDR one's.</returns>
    public static IReadOnlyList<string> Candidates(string name) => Candidates(name, Content.Bsp.BspHdr.Enabled);

    /// <summary><see cref="Candidates(string)"/> with HDR on or off stated: off is the LDR file alone, no `.hdr` being appended (B537).</summary>
    /// <param name="name">The texture name.</param>
    /// <param name="hdr">Whether the HDR type is not `HDR_TYPE_NONE` — `mat_hdr_level` at least 2.</param>
    /// <returns>The paths to try, in order.</returns>
    public static IReadOnlyList<string> Candidates(string name, bool hdr) =>
        hdr ? ["materials/" + name + ".hdr.vtf", "materials/" + name + ".vtf"] : ["materials/" + name + ".vtf"];

    /// <summary>The first candidate that exists.</summary>
    /// <param name="name">The texture name.</param>
    /// <param name="find">Reads a path, or null when it is absent.</param>
    /// <returns>What was read, or null when neither exists.</returns>
    /// <typeparam name="T">What reading a path gives: its bytes, or its faces.</typeparam>
    public static T? Find<T>(string name, Func<string, T?> find)
        where T : class =>
        Find(name, find, Content.Bsp.BspHdr.Enabled);

    /// <summary><see cref="Find{T}(string, Func{string, T})"/> with HDR on or off stated.</summary>
    /// <param name="name">The texture name.</param>
    /// <param name="find">Reads a path, or null when it is absent.</param>
    /// <param name="hdr">Whether the HDR type is not `HDR_TYPE_NONE`.</param>
    /// <returns>What was read, or null when neither exists.</returns>
    /// <typeparam name="T">What reading a path gives: its bytes, or its faces.</typeparam>
    public static T? Find<T>(string name, Func<string, T?> find, bool hdr)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(find);

        foreach (string path in Candidates(name, hdr))
        {
            if (find(path) is { } file)
            {
                return file;
            }
        }

        return null;
    }
}
