using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>One map load's textures, by file name, so every material naming a file shares one (finding 80).</summary>
/// <remarks>
/// **Keyed by name, as the engine keys a texture.** `IMaterialSystem::FindTexture( char const* pTextureName, ... )` and
/// `IsTextureLoaded( char const* pTextureName )` (`imaterialsystem.h:948-951`) find a texture by its name alone; the
/// creation flags are applied at the first load. What is kept depends on the file and the load's size cap; nothing a material
/// decides changes it, so no case needs a wider key.
///
/// **It keeps headers, not files** (B968, <see cref="VtfTexture.Frames"/>): a file is read once for all its frames, and again
/// when the device takes it. Concurrent because the brushwork resolve is a <c>Parallel.For</c>.
/// </remarks>
internal sealed class TextureFiles
{
    private readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<VtfTexture>?>> _files = new(StringComparer.Ordinal);

    /// <summary>Whether the map being loaded runs HDR, so a cube is asked for by its `.hdr` name (<see cref="CubemapFile"/>, B993).</summary>
    public bool Hdr { get; init; } = Content.Bsp.BspHdr.Enabled;

    /// <summary>The key one file goes by, however its name is spelled.</summary>
    /// <remarks>
    /// **As `PakFile.Normalise` and the archives treat a path**: case does not matter and `\` is `/`, so two materials
    /// spelling one file two ways share one read (the review of 2026-10-18 found them read twice). The reader is still given
    /// the path as asked.
    /// </remarks>
    private static string Key(string path) => path.Replace('\\', '/').ToUpperInvariant();

    /// <summary>A file's frames, read once.</summary>
    /// <param name="path">The path.</param>
    /// <param name="read">How to read it the first time; null for a file that does not exist.</param>
    /// <returns>The frames, or null when the file does not exist.</returns>
    /// <remarks>
    /// **A lazy value, because `GetOrAdd`'s factory can run twice in a race**, and two materials of the brushwork's
    /// `Parallel.For` asking for one file at once is the common case: measured, two files were still read twice without it.
    /// It keeps a failure too, so a file that will not decode is read once and every material naming it is told.
    /// </remarks>
    public IReadOnlyList<VtfTexture>? Frames(string path, Func<string, IReadOnlyList<VtfTexture>?> read) =>
        _files.GetOrAdd(Key(path), _ => new Lazy<IReadOnlyList<VtfTexture>?>(() => read(path))).Value;

    /// <summary>A cubemap file's six faces, read once, as <see cref="Frames"/>.</summary>
    /// <param name="path">The path.</param>
    /// <param name="read">How to read it the first time; null for a file that does not exist.</param>
    /// <returns>The faces, or null when the file does not exist.</returns>
    public IReadOnlyList<VtfTexture>? Cube(string path, Func<string, IReadOnlyList<VtfTexture>?> read) =>
        _files.GetOrAdd(Key(path) + "#cube", _ => new Lazy<IReadOnlyList<VtfTexture>?>(() => read(path))).Value;
}
