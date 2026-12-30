using System;
using System.Buffers.Binary;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// How much of a VTF the engine leaves out at a `mat_picmip` (B1262): <c>CTexture</c>'s size computation, `materialsystem.dll` of 2026-12-16,
/// `0x1800381d0`.
/// </summary>
public sealed class VtfLevelsLeftOutConformanceTests
{
    private const uint NoLod = 0x200;

    /// <remarks>
    /// The limit is two exponents: 9 is 512. A `mat_picmip` below 0 goes back up from the limit and never past the file; one above 0 goes on
    /// down from it, each step only while both sides are over 4.
    /// </remarks>
    [TestCase(2048, 2048, 0, 0, 0u, 0, 0)]
    [TestCase(2048, 2048, 9, 9, 0u, 0, 2)]
    [TestCase(2048, 2048, 9, 9, 0u, -1, 1)]
    [TestCase(2048, 2048, 9, 9, 0u, -2, 0)]
    [TestCase(2048, 2048, 9, 9, 0u, -10, 0)]
    [TestCase(2048, 2048, 9, 9, 0u, 1, 3)]
    [TestCase(1024, 1024, 0, 0, 0u, 2, 2)]
    [TestCase(1024, 1024, 0, 0, 0u, -10, 0)]
    [TestCase(256, 8, 0, 0, 0u, 4, 1, Description = "8 is over 4, and 4 is not")]
    [TestCase(4, 4, 0, 0, 0u, 4, 0)]
    [TestCase(256, 256, 11, 11, 0u, 0, 0, Description = "a limit over the file's size")]
    [TestCase(1024, 512, 9, 9, 0u, 0, 1, Description = "the file's shape is kept: 512 by 256")]
    [TestCase(1024, 512, 9, 9, 0u, -10, 1, Description = "a side at the file's own size stops the way up")]
    [TestCase(2048, 2048, 9, 9, NoLod, 0, 0)]
    [TestCase(2048, 2048, 9, 9, NoLod, 4, 0)]
    public void LevelsLeftOut_ByTheLimitTheFlagAndPicmip_IsTheEnginesCount(
        int width, int height, byte limitWide, byte limitTall, uint flags, int picmip, int expected) =>
        VtfTexture.LevelsLeftOut(width, height, (limitWide, limitTall), flags, picmip).ShouldBe(expected);

    /// <remarks>
    /// The resource is `{ 'L', 'O', 'D' }` with its data in the entry (`RSRCF_HAS_NO_DATA_CHUNK`, `vtf.h`): the width's exponent, then the
    /// height's. A file before 7.3 has no resources.
    /// </remarks>
    [TestCase(3, 9, 8)]
    [TestCase(2, 0, 0)]
    public void SizeLimit_AFilesLodResource_IsItsTwoExponents(int minor, byte wide, byte tall)
    {
        // The fixture's header, then room for a table of two entries, then the image.
        const int Header = 104, Image = 16;
        byte[] plain = VtfFixture.Build(VtfFormat.Rgba8888, 2, 2, 1, new byte[Image]);
        byte[] file = new byte[Header + Image];
        plain.AsSpan(0, plain.Length - Image).CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), minor);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), Header);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x44), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x50), 0x30);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x54), Header);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x58), 0x0244_4f4c);
        (file[0x5c], file[0x5d]) = (9, 8);

        VtfTexture.Read(file).SizeLimit.ShouldBe((wide, tall));
    }
}
