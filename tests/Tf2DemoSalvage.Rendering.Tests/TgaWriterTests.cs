using System.IO;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>`startmovie`'s picture file, byte by byte (FUN_180248640; finding 122).</summary>
public sealed class TgaWriterTests
{
    /// <remarks>Two by two, its rows padded to 12 bytes as a driver pads them: the padding (99) and the alphas (9) are left out.</remarks>
    [Test]
    public void Write_ARowPaddedPicture_IsTheEnginesHeaderAndItsRowsFromTheTop()
    {
        using MemoryStream file = new();

        TgaWriter.Write(
            file,
            width: 2,
            height: 2,
            [1, 2, 3, 9, 4, 5, 6, 9, 99, 99, 99, 99, 7, 8, 10, 9, 11, 12, 13, 9],
            stride: 12);

        file.ToArray().ShouldBe(
        [
            0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 24, 0x20,
            1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13,
        ]);
    }

    [Test]
    public void Write_AWidthPast255_IsLittleEndian()
    {
        using MemoryStream file = new();

        TgaWriter.Write(file, 1920, 1, new byte[1920 * 4], 1920 * 4);

        byte[] bytes = file.ToArray();
        (bytes[12], bytes[13], bytes[14], bytes[15], bytes.Length).ShouldBe(((byte)0x80, (byte)0x07, (byte)1, (byte)0, 18 + (1920 * 3)));
    }
}
