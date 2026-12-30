using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A texture goes up at the size its file and `mat_picmip` give it (B1262; `materialsystem.dll` of 2026-12-16, `0x1800381d0`).</summary>
public sealed class PicmipRenderTests
{
    private const int Edge = 256;

    /// <remarks>
    /// A file of 256 by 256 that asks to be held to 64: two sizes down at 0, TF2's default, one at -1, none from -2 on. A quality of the viewer's own that
    /// left the largest level in the file is not counted twice. The levels end at 32 as ever (B1256).
    /// </remarks>
    [TestCase(false, null, 256, 4)]
    [TestCase(false, 0, 64, 2)]
    [TestCase(false, -1, 128, 3)]
    [TestCase(false, -10, 256, 4)]
    [TestCase(false, 1, 32, 1)]
    [TestCase(false, 4, 4, 1)]
    [TestCase(true, 0, 64, 2)]
    [TestCase(true, -10, 256, 4)]
    [TestCase(true, 4, 4, 1)]
    public void UploadTextures_AFileWithASizeLimit_GoesUpAtItsSizeForPicmip(bool widened, int? picmip, int size, int levels)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(8, 8), "no Direct3D");

        target.SetPicmip(picmip);
        target.UploadMaterials(MapAssets.ForMaterials([Limited(widened)], ["UnlitGeneric"]), appended: false);

        target.SizeOnDevice(0).ShouldBe((size, size, levels));
    }

    /// <remarks>
    /// **Nothing stated is no value of the engine's** (B1262 review): at its lowest a file of 1024 by 512 that asks for 512 by 512 still loses a level, since the way up ends
    /// where one side is the file's. 67 of TF2's own textures are so, `wood/wall005` one of them; unstated they are whole, as they always were here.
    /// </remarks>
    [TestCase(null, 0)]
    [TestCase(-10, 1)]
    public void LevelsLeftOut_OfAFileThatAsksForAnotherShape_IsNoneOnlyUnstated(int? picmip, int expected) =>
        (Limited(widened: true) with { Width = 1024, Height = 512, MappingWidth = 1024, MappingHeight = 512, SizeLimit = (9, 9) })
            .LevelsLeftOut(picmip).ShouldBe(expected);

    /// <remarks>A long thin texture's short side is 1 on several levels, so what is left in its file is told by the long one.</remarks>
    [Test]
    public void LevelsLeftOut_OfAThinTextureLeftInItsFile_CountsByItsLongerSide() =>
        (Limited(widened: true) with { Width = 1, Height = 64, MappingWidth = 2, MappingHeight = 1024, SizeLimit = (1, 4) }).LevelsLeftOut(0).ShouldBe(2);

    /// <remarks>What was left in the file already is part of what the engine would leave out: 128 by 128 is held of a file of 256.</remarks>
    [Test]
    public void LevelsLeftOut_WithTheLargestLevelUnread_CountsItOnce()
    {
        MapTexture whole = Limited(widened: true);

        (whole.LevelsLeftOut(0), (whole with { Width = 128, Height = 128 }).LevelsLeftOut(0), (whole with { Width = 32, Height = 32 }).LevelsLeftOut(0))
            .ShouldBe((2, 1, 0));
    }

    /// <remarks>
    /// **The picture is of the right level, not only the right size**: a file whose largest level alone is black, seen near by, is black with
    /// all of it on the device and white with that level left out.
    /// </remarks>
    [TestCase(-10, 0)]
    [TestCase(0, 255)]
    public void DrawVgui_AFileWithASizeLimit_ShowsTheLevelItIsHeldTo(int picmip, int expected)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(64, 64), "no Direct3D");
        MapTexture texture = TextureSamplersRenderTests.BlackThenWhite(64, black: 1, flags: 0) with { SizeLimit = (5, 5) };

        target.SetPicmip(picmip);
        target.Clear(0.4f, 0.4f, 0.4f);
        target.DrawVgui(TextureSamplersRenderTests.ARectangle("near", 64), _ => texture);

        target.PixelAt(32, 32).Red.ShouldBe(expected);
    }

    /// <remarks>
    /// The window's own device, whose map has let its images go (B407): a set in play takes each from its file again and lets it go again, and the
    /// map is not read anew. The sky's, the grass's and the HUD's go with them. The control: the same value once more asks for nothing.
    /// </remarks>
    [Test]
    public void PicMip_ChangedInPlay_PutsEveryTextureUpAgainFromItsFile()
    {
        if (!OperatingSystem.IsWindows() || !Direct3DApi.IsAvailable)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        nint window = Device3DSoftParticleTests.CreateWindowEx(0, "STATIC", string.Empty, 0, 0, 0, 8, 8, 0, 0, 0, 0);
        window.ShouldNotBe(0, "a hidden window to bind the swap chain to");

        try
        {
            using Device3D device = Device3D.Create(window, 8, 8, NullLoggerFactory.Instance);
            byte[] file = LimitedFile();
            int read = 0;
            MapTexture texture = MapTexture.Of(VtfTexture.Frames(FileHead.Whole(file), 0, _ => { read++; return file; })[0]);
            MapAssets assets = MapAssets.ForMaterials([texture, texture], ["UnlitGeneric", "UnlitGeneric"]);

            MapTexture elsewhere = Limited(widened: false);

            device.UploadWorldTextures(assets);
            assets.ReleaseUploaded();
            device.SetSkyFaces([elsewhere, elsewhere, elsewhere, elsewhere, elsewhere, elsewhere]);
            device.SetDetailProps(
                [new BspDetailProp((60f, 0f, 0f), default, 0, Leaf: 0, DetailPropType.Sprite, Orientation: 2, SwayAmount: 0, ShapeAngle: 0, ShapeSize: 0, Scale: 1f)],
                [new BspDetailSprite((-200f, 200f), (200f, -200f), (0f, 0f), (1f, 1f))],
                elsewhere,
                null,
                []);
            device.SetVguiResolver(_ => elsewhere);
            ((IViewerDevice)device).DrawScene(0f, 0f, 0f, [], null, null, null, TextureSamplersRenderTests.ARectangle("near", 8));
            (int, int, int) before = device.SizeOnDevice(1);
            device.SizesOnDevice().ShouldBe((Edge, Edge, true, 0));
            int first = read;

            device.PicMip = 0;
            (int, int, int) after = device.SizeOnDevice(1);
            int second = read - first;
            device.SizesOnDevice().ShouldBe((64, 64, false, 0), "the HUD's go up again at its next draw");
            device.PicMip = 0;

            (before, after).ShouldBe(((Edge, Edge, 4), (64, 64, 2)));
            (first, second, read - first - second).ShouldBe((1, 1, 0), "one read each time for the two materials, and none for the same value");
            assets.Textures.ShouldAllBe(held => held!.Value.Image.IsEmpty, "let go again");
        }
        finally
        {
            Device3DSoftParticleTests.DestroyWindow(window);
        }
    }

    /// <summary>A texture of 256 by 256 that asks to be held to 64: blocks with the file's own levels, or one level of texels.</summary>
    private static MapTexture Limited(bool widened) => widened
        ? new MapTexture(Edge, Edge, Edge, Edge, TextureImage.Rgba(new byte[Edge * Edge * 4]), IsTransparent: false) { SizeLimit = (6, 6) }
        : TextureSamplersRenderTests.BlackThenWhite(Edge, black: 1, flags: 0) with { SizeLimit = (6, 6) };

    /// <summary>The same as a DXT1 file of version 7.3 with its `LOD` resource, no thumbnail.</summary>
    private static byte[] LimitedFile()
    {
        const int Header = 96;
        List<int> sizes = [];

        for (int edge = 1; edge <= Edge; edge *= 2)
        {
            int blocks = Math.Max(1, edge / 4);
            sizes.Add(blocks * blocks * 8);
        }

        int image = 0;
        sizes.ForEach(size => image += size);
        byte[] file = new byte[Header + image];

        "VTF\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), Header);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(16), Edge);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), Edge);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 1);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(52), (int)VtfFormat.Dxt1);
        file[56] = (byte)sizes.Count;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(57), -1);
        file[63] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x44), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x50), 0x30);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x54), Header);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(0x58), 0x0244_4f4c);
        (file[0x5c], file[0x5d]) = (6, 6);

        return file;
    }
}
