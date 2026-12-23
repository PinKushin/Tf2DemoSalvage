using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>The formats few textures are stored in, each once drawn as the error texture (B977).</summary>
/// <remarks>
/// A format names its bytes in the order they lie in the file, as `BGRA8888_t`, `BGRX8888_t` and `RGBA8888_t` lay them
/// (`public/bitmap/imageformat.h`), and `BGR565_t` puts blue in the low bits. Two texels each, so a wrong stride shows.
/// </remarks>
public sealed class VtfUncommonFormatTests
{
    [TestCase(VtfFormat.Abgr8888, new byte[] { 40, 30, 20, 10, 80, 70, 60, 50 }, new byte[] { 10, 20, 30, 40, 50, 60, 70, 80 })]
    [TestCase(VtfFormat.Bgrx8888, new byte[] { 30, 20, 10, 0, 70, 60, 50, 9 }, new byte[] { 10, 20, 30, 255, 50, 60, 70, 255 })]
    [TestCase(VtfFormat.I8, new byte[] { 10, 200 }, new byte[] { 10, 10, 10, 255, 200, 200, 200, 255 })]
    [TestCase(VtfFormat.A8, new byte[] { 10, 200 }, new byte[] { 0, 0, 0, 10, 0, 0, 0, 200 })]
    [TestCase(VtfFormat.Bgr565, new byte[] { 0x1F, 0x00, 0xE0, 0xFF }, new byte[] { 0, 0, 255, 255, 255, 255, 0, 255 })]
    public void Decode_AFormatFewTexturesUse_ReadsItsBytesInTheirOrder(VtfFormat format, byte[] stored, byte[] expected)
    {
        System.ArgumentNullException.ThrowIfNull(stored);

        VtfTexture.Decode(VtfFixture.Build(format, 2, 1, 1, stored)).Pixels.ShouldBe(expected);
    }
}
