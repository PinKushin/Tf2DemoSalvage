using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// Decoding the game's own textures.
/// </summary>
/// <remarks>
/// **The mip ordering is the defect this file exists for.** A VTF stores its chain smallest first,
/// so reading at the start of the image section yields a 1x1 texture that decodes perfectly and
/// looks like a solid colour. That is an error which produces a picture rather than an exception,
/// and no amount of staring at a rendered map would identify it — every surface simply looks
/// flat-shaded.
///
/// The DXT fixtures are built by hand from the block layout, which is small enough to predict
/// exactly: two 16-bit endpoints and sixteen two-bit selectors. Every colour asserted below is
/// arithmetic, not an observation of what the decoder happened to produce.
/// </remarks>
public sealed class VtfTextureTests
{
    [Test]
    public void Decode_NotAVtf_IsRefused()
    {
        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(new byte[128]));
    }

    /// <remarks>Four bytes for each of 2³⁰ pixels is 2³², which wrapped to no bytes at all (B1046).</remarks>
    [Test]
    public void Expand_APictureNoArrayHolds_IsRefused() =>
        Should.Throw<InvalidDataException>(() => VtfTexture.Expand([], VtfFormat.Dxt1, 32768, 32768));

    [Test]
    public void Read_FormatTwenty_IsDxt1WithOneBitAlpha()
    {
        // `IMAGE_FORMAT_DXT1_ONEBITALPHA` is 20 by position in `imageformat.h`. The enum was corrected from 26 and the
        // reader's own number map was not, so every real one-bit-alpha texture was refused as unknown.
        byte[] file = Vtf(VtfFormat.Dxt1OneBitAlpha, width: 4, height: 4, mips: 1, images: Dxt1Block(0xF800, 0, 0));

        VtfTexture texture = VtfTexture.Read(file);

        texture.Format.ShouldBe(VtfFormat.Dxt1OneBitAlpha);
        texture.Levels[0].Length.ShouldBe(8);
    }

    [Test]
    public void Read_FormatTwentySix_IsRefused()
    {
        // 26 is `IMAGE_FORMAT_UVLX8888`, four bytes a texel: decoding it as DXT1 reads a picture out of the wrong bytes.
        byte[] file = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 1, images: new byte[64]);

        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(52), 26);

        Should.Throw<InvalidDataException>(() => VtfTexture.Read(file));
    }

    [Test]
    public void Read_Rgba16161616F_KeepsTheHalfFloatsUntouched()
    {
        // An HDR cubemap bake, `c<x>_<y>_<z>.hdr.vtf`, is format 24: eight bytes a texel, four halves. The GPU samples
        // half floats natively, so the reader hands the bytes over as it does DXT blocks (B149). 2.0 is 0x4000.
        byte[] texel = [0x00, 0x40, 0x00, 0x3C, 0x00, 0x38, 0x00, 0x3C];
        byte[] file = Vtf(VtfFormat.Rgba16161616F, width: 1, height: 1, mips: 1, images: texel);

        VtfTexture texture = VtfTexture.Read(file);

        texture.Format.ShouldBe(VtfFormat.Rgba16161616F);
        texture.Levels[0].ToArray().ShouldBe(texel);
    }

    [Test]
    public void Decode_Bgra_SwapsToRgba()
    {
        // BGRA is the common uncompressed format, and the swap is the whole content of reading it.
        // A test on a grey pixel could not tell swapped from unswapped, so the colour is lopsided.
        byte[] pixel = [0x10, 0x20, 0x30, 0xFF];
        byte[] file = Vtf(VtfFormat.Bgra8888, width: 1, height: 1, mips: 1, images: pixel);

        VtfTexture texture = VtfTexture.Decode(file);

        texture.Pixels[0].ShouldBe((byte)0x30, "red should come from the third byte");
        texture.Pixels[1].ShouldBe((byte)0x20);
        texture.Pixels[2].ShouldBe((byte)0x10, "blue should come from the first byte");
        texture.Pixels[3].ShouldBe((byte)0xFF);
    }

    [Test]
    public void Decode_Dxt1_ExpandsTheEndpointsExactly()
    {
        // One block, selector 0 everywhere, so every pixel is endpoint zero. Pure red in 565 is
        // 0xF800, and five bits of full scale expand to 255 rather than 248.
        byte[] block = Dxt1Block(first: 0xF800, second: 0x0000, indices: 0x00000000);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 1, images: block);

        VtfTexture texture = VtfTexture.Decode(file);

        texture.Width.ShouldBe(4);
        texture.Height.ShouldBe(4);
        texture.Pixels[0].ShouldBe((byte)255);
        texture.Pixels[1].ShouldBe((byte)0);
        texture.Pixels[2].ShouldBe((byte)0);
        texture.Pixels[3].ShouldBe((byte)255);
    }

    [Test]
    public void Decode_Dxt1_InterpolatesTheThirdColour()
    {
        // Selector 2 with first > second is the two-thirds mix, which is where a decoder that
        // used the one-bit-alpha halfway mix instead would differ: 170 rather than 128.
        byte[] block = Dxt1Block(first: 0xF800, second: 0x0000, indices: 0xAAAAAAAA);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 1, images: block);

        VtfTexture texture = VtfTexture.Decode(file);

        // (2 * 255 + 0) / 3 = 170.
        texture.Pixels[0].ShouldBe((byte)170);
    }

    [Test]
    public void Decode_Dxt1_WithoutOrderedEndpoints_MakesTheFourthIndexTransparent()
    {
        // first <= second selects the one-bit-alpha form, where index 3 is transparent black. A
        // decoder that ignored the comparison would return opaque colour here.
        byte[] block = Dxt1Block(first: 0x0000, second: 0xF800, indices: 0xFFFFFFFF);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 1, images: block);

        VtfTexture texture = VtfTexture.Decode(file);

        texture.Pixels[3].ShouldBe((byte)0, "index 3 must be transparent in the one-bit-alpha form");
    }

    [Test]
    public void Decode_ATwoMipTexture_ChoosesTheFullSizeMipByDefault()
    {
        // Two mips: 8x8 at level 0 and 4x4 at level 1, stored SMALLEST FIRST. The small one is
        // pure blue and the large one pure red, so reading the wrong level is unmistakable.
        byte[] small = Dxt1Block(first: 0x001F, second: 0x0000, indices: 0);
        byte[] large = Dxt1Blocks(count: 4, first: 0xF800, second: 0x0000);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 8, height: 8, mips: 2, images: [.. small, .. large]);

        VtfTexture texture = VtfTexture.Decode(file);

        texture.Width.ShouldBe(8);
        texture.Level.ShouldBe(0);
        texture.Pixels[0].ShouldBe((byte)255, "the full-size mip is red");
        texture.Pixels[2].ShouldBe((byte)0);
    }

    [Test]
    public void Decode_Dxt1_ExpandsEveryChannelByItsOwnWidth()
    {
        // **A colour where all three channels differ, which the rest of this file does not have.**
        // Everything else here is pure red, pure blue, black or white — and against those, the
        // green channel's arithmetic cannot be told apart from any other: green is zero in three of
        // them and saturated in the fourth, so a wrong divisor gives the same answer.
        //
        // Measured 2026-08-18: VtfTexture carried 43 surviving arithmetic mutants, concentrated on
        // this expansion, for exactly that reason. The formula was right and cited; the inputs
        // could not distinguish it from a wrong one.
        //
        // Red is 5 bits, green is 6, blue is 5, each expanded by repeating the high bits so full
        // scale reaches 255. Picking 10/20/30 of their ranges:
        //
        //   red   = 10 * 255 / 31 =  82  (integer division, 2550/31 = 82.2)
        //   green = 20 * 255 / 63 =  80  (5100/63 = 80.9)
        //   blue  = 30 * 255 / 31 = 246  (7650/31 = 246.7)
        //
        // The three land on different values, so a channel read at the wrong shift or divided by
        // the wrong constant shows up as a wrong number rather than as a coincidence.
        ushort colour = (ushort)((10 << 11) | (20 << 5) | 30);

        byte[] block = Dxt1Block(first: colour, second: 0x0000, indices: 0x00000000);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 1, images: block);

        VtfTexture texture = VtfTexture.Decode(file);

        texture.Pixels[0].ShouldBe((byte)82, "red is five bits over 31");
        texture.Pixels[1].ShouldBe((byte)80, "green is six bits over 63");
        texture.Pixels[2].ShouldBe((byte)246, "blue is five bits over 31");
        texture.Pixels[3].ShouldBe((byte)255, "DXT1 without one-bit alpha is opaque");
    }

    [Test]
    public void Decode_ARefusedSize_IsReportedRatherThanRead()
    {
        // The guard nothing reached: `width <= 0 || height <= 0 || mipCount <= 0`. Every other test
        // here supplies a sensible header, so mutating that comparison survived — not because the
        // check is wrong but because no case ever asked it anything.
        //
        // Each of the three separately, since one zero satisfies the whole condition and would
        // leave the other two untested.
        byte[] noWidth = Vtf(VtfFormat.Dxt1, width: 0, height: 4, mips: 1, images: Dxt1Block(0xF800, 0, 0));
        byte[] noHeight = Vtf(VtfFormat.Dxt1, width: 4, height: 0, mips: 1, images: Dxt1Block(0xF800, 0, 0));
        byte[] noMips = Vtf(VtfFormat.Dxt1, width: 4, height: 4, mips: 0, images: Dxt1Block(0xF800, 0, 0));

        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(noWidth));
        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(noHeight));
        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(noMips));
    }

    [Test]
    public void Decode_WithASizeLimit_TakesTheSmallerMip()
    {
        // The reason the limit exists: an overhead view of a whole map does not need 1024-pixel
        // textures, and Valve already generated the smaller ones.
        byte[] small = Dxt1Block(first: 0x001F, second: 0x0000, indices: 0);
        byte[] large = Dxt1Blocks(count: 4, first: 0xF800, second: 0x0000);
        byte[] file = Vtf(VtfFormat.Dxt1, width: 8, height: 8, mips: 2, images: [.. small, .. large]);

        VtfTexture texture = VtfTexture.Decode(file, maximumSize: 4);

        texture.Width.ShouldBe(4);
        texture.Level.ShouldBe(1);
        texture.Pixels[2].ShouldBe((byte)255, "the smaller mip is blue");
    }

    [Test]
    public void Decode_ATruncatedFile_FailsAsBadData()
    {
        byte[] file = Vtf(VtfFormat.Dxt1, width: 64, height: 64, mips: 1, images: new byte[8]);

        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(file));
    }

    [Test]
    public void Decode_AnUnknownFormat_IsRefusedRatherThanGuessed()
    {
        // A guess here decodes to plausible colours, which is worse than failing.
        byte[] file = Vtf((VtfFormat)63, width: 4, height: 4, mips: 1, images: new byte[64]);

        Should.Throw<InvalidDataException>(() => VtfTexture.Decode(file));
    }

    /// <summary>Builds a DXT1 block: two endpoints and sixteen two-bit selectors.</summary>
    [Test]
    public void Decode_ATextureWithNoFlags_ReportsNoneAndIsNotABumpMap()
    {
        // The control. Every other fixture in this file leaves the flags field zero, so this pins
        // what that means before the next test asserts a flag was seen.
        VtfTexture texture = VtfTexture.Decode(
            Vtf(VtfFormat.Dxt1, 4, 4, 1, Dxt1Blocks(1, 0xFFFF, 0xFFFF)));

        texture.Flags.ShouldBe(0u);
        texture.IsSelfShadowBump.ShouldBeFalse();
    }

    [Test]
    public void Decode_ATextureFlaggedAsASelfShadowBump_SaysSo()
    {
        // **The engine overrides a material's stated detail blend mode from this flag.** Valve's
        // helper reads the detail texture's flags and forces mode 10 or 11 regardless of what
        // $detailblendmode says, so a material that names mode 0 and points at an ssbump does not
        // draw as mode 0. Without this the surface gets a mod2x of a normal map, which is a
        // plausible-looking pattern rather than an error.
        VtfTexture texture = VtfTexture.Decode(
            Vtf(VtfFormat.Dxt1, 4, 4, 1, Dxt1Blocks(1, 0xFFFF, 0xFFFF), flags: 0x08000000));

        texture.IsSelfShadowBump.ShouldBeTrue();
    }

    [Test]
    public void Decode_ATextureWithOtherFlagsSet_IsNotMistakenForASelfShadowBump()
    {
        // A neighbouring bit rather than an arbitrary one: 0x04000000 sits directly below the
        // ssbump bit, so an off-by-one shift or a "flags are non-zero" test passes on it.
        VtfTexture texture = VtfTexture.Decode(
            Vtf(VtfFormat.Dxt1, 4, 4, 1, Dxt1Blocks(1, 0xFFFF, 0xFFFF), flags: 0x04000000));

        texture.Flags.ShouldBe(0x04000000u);
        texture.IsSelfShadowBump.ShouldBeFalse();
    }

    /// <remarks>
    /// Frames are stored within a mip, so frame 1 of a two-frame file is the second block. Read back against <c>Read</c>,
    /// which keeps the file: the two must hand the device the same bytes (B968).
    /// </remarks>
    [TestCase(VtfFormat.Dxt1, 8)]
    [TestCase(VtfFormat.Bgr888, 48)]
    public void Frames_ATwoFrameFile_GiveEachFramesOwnBytesAndReadTheFileOnlyWhenAsked(VtfFormat format, int frameBytes)
    {
        byte[] file = Vtf(format, 4, 4, 1, [.. Enumerable.Range(0, frameBytes * 2).Select(at => (byte)at)]);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 2);
        int rereads = 0;

        IReadOnlyList<VtfTexture> frames = VtfTexture.Frames(FileHead.Whole(file), 0, _ => { rereads++; return file; });

        frames.Count.ShouldBe(2);
        rereads.ShouldBe(0, "a load decides by the header");
        frames[1].Image.IsEmpty.ShouldBeFalse();
        rereads.ShouldBe(0, "nor to say there is something to upload");

        TextureImage image = frames[1].Image.Loaded();
        TextureImage kept = VtfTexture.Read(file, frame: 1).Image;

        rereads.ShouldBe(1);
        image.Format.ShouldBe(kept.Format);
        frames[1].Image.Levels.Count.ShouldBe(kept.Levels.Count);
        image.Top.ToArray().ShouldBe(kept.Top.ToArray());
        image.Top.ToArray().ShouldNotBe(VtfTexture.Read(file).Image.Top.ToArray(), "the control: frame 0 is another picture");
    }

    /// <remarks>The first version kept every file: its reader shared a closure with the file's bytes (B968).</remarks>
    [Test]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S1215:\"GC.Collect\" should not be called",
        Justification = "What a collection can free is the question asked.")]
    public void Frames_OnceRead_KeepNothingOfTheFile()
    {
        (IReadOnlyList<VtfTexture> frames, WeakReference file) = ReadAndLetGo();

        GC.Collect();

        file.IsAlive.ShouldBeFalse();
        frames.Count.ShouldBe(1);

        // Not inlined, so no local of the test's own keeps the file.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static (IReadOnlyList<VtfTexture> Frames, WeakReference File) ReadAndLetGo()
        {
            byte[] file = Vtf(VtfFormat.Dxt1, 4, 4, 1, Dxt1Block(0xF800, 0, 0));

            return (VtfTexture.Frames(FileHead.Whole(file), 0, _ => default), new WeakReference(file));
        }
    }

    /// <remarks>
    /// The header, its table and the thumbnail are all a load reads, so what it learns from them must be what the whole file
    /// says — and a thumbnail past the head is read from the file. The control: a file that long is refused where it is short.
    /// </remarks>
    [TestCase(88, 0, TestName = "Frames_FromAHeadHoldingTheThumbnail_SayWhatTheWholeFileDoes")]
    [TestCase(80, 1, TestName = "Frames_FromAHeadShortOfTheThumbnail_ReadItFromTheFile")]
    public void Frames_FromAHead_SayWhatTheWholeFileDoes(int held, int rereads)
    {
        byte[] file = Vtf(VtfFormat.Dxt1, 8, 8, 4, [.. Dxt1Block(0x07E0, 0, 0), .. Dxt1Blocks(7, 0xF800, 0)]);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(57), 13);
        (file[61], file[62]) = (4, 4);
        int read = 0;

        VtfTexture whole = VtfTexture.Read(file);
        VtfTexture head = VtfTexture.Frames(new FileHead(file.AsMemory(0, held), file.Length), 0, _ => { read++; return file; })[0];

        read.ShouldBe(rereads);
        head.LowResolutionPixels.ShouldBe(whole.LowResolutionPixels);
        head.LowResolutionPixels[1].ShouldBe((byte)255, "the control: a green thumbnail");
        head.Image.Levels.Count.ShouldBe(4);
        head.Image.Loaded().Levels.Select(level => level.ToArray()).ShouldBe(whole.Levels.Select(level => level.ToArray()));
        Should.Throw<InvalidDataException>(() => VtfTexture.Frames(new FileHead(file.AsMemory(0, 88), file.Length - 1), 0, _ => file));
    }

    [Test]
    public void Frames_AMipChain_CountsItsLevelsWithoutReadingThem()
    {
        byte[] file = Vtf(VtfFormat.Dxt1, 8, 8, 4, Dxt1Blocks(7, 0xF800, 0));

        VtfTexture.Frames(FileHead.Whole(file), 0, _ => file)[0].Image.Levels.Count.ShouldBe(4);
        VtfTexture.Read(file).Levels.Count.ShouldBe(4);
    }

    [Test]
    public void Frames_AFileThatEndsEarly_GivesTheFramesItHolds()
    {
        byte[] file = Vtf(VtfFormat.Dxt1, 4, 4, 1, Dxt1Blocks(2, 0xF800, 0));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 3);

        IReadOnlyList<VtfTexture> frames = VtfTexture.Frames(FileHead.Whole(file), 0, _ => file);

        (frames.Count, frames[0].FrameCount).ShouldBe((2, 3));
    }

    private static byte[] Dxt1Block(ushort first, ushort second, uint indices)
    {
        byte[] block = new byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(block, first);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), second);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), indices);
        return block;
    }

    private static byte[] Dxt1Blocks(int count, ushort first, ushort second)
    {
        byte[] blocks = new byte[count * 8];

        for (int index = 0; index < count; index++)
        {
            Dxt1Block(first, second, 0).CopyTo(blocks, index * 8);
        }

        return blocks;
    }

    /// <summary>Builds a VTF with no thumbnail, so the image data starts at the header's end.</summary>
    private static byte[] Vtf(
        VtfFormat format, int width, int height, int mips, byte[] images, uint flags = 0)
    {
        const int HeaderSize = 80;

        byte[] file = new byte[HeaderSize + images.Length];

        Encoding.ASCII.GetBytes("VTF\0").CopyTo(file, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 7);   // major version
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), 2);   // minor version
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), HeaderSize);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(16), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), (ushort)height);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(20), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 1);  // frames
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(52), (int)format);
        file[56] = (byte)mips;

        // No thumbnail: format -1, and zero dimensions.
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(57), -1);

        images.CopyTo(file, HeaderSize);
        return file;
    }
}
