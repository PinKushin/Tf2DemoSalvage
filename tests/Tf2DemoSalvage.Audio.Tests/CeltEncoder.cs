using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// libcelt 0.11.3's custom-mode encoder, for a test to author frames the decoder must accept. **Test-side on purpose**:
/// nothing in the viewer encodes, so the production assembly imports the decoder alone (<c>NativeCelt</c>).
/// </summary>
[SuppressMessage("Security", "CA5393:Use of unsafe DllImportSearchPath value",
    Justification = "As NativeCelt: AssemblyDirectory is exactly where the Audio project's build places celt.dll, beside this assembly.")]
internal static partial class CeltEncoder
{
    private const string Library = "celt";
    private const DllImportSearchPath SearchPath = DllImportSearchPath.AssemblyDirectory;

    [LibraryImport(Library, EntryPoint = "celt_encoder_create_custom")]
    [DefaultDllImportSearchPaths(SearchPath)]
    internal static partial nint CreateCustom(nint mode, int channels, out int error);

    [LibraryImport(Library, EntryPoint = "celt_encoder_destroy")]
    [DefaultDllImportSearchPaths(SearchPath)]
    internal static partial void Destroy(nint encoder);

    /// <returns>The bytes written, or a negative libcelt error.</returns>
    [LibraryImport(Library, EntryPoint = "celt_encode")]
    [DefaultDllImportSearchPaths(SearchPath)]
    internal static partial int Encode(nint encoder, short[] pcm, int frameSize, [Out] byte[] compressed, int maxCompressedBytes);
}
