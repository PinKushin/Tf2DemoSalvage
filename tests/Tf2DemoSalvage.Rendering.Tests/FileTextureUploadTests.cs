using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Textures the device takes from their files at the upload (B968).</summary>
public sealed class FileTextureUploadTests
{
    /// <summary>
    /// Three materials, the first and last naming one file, the middle one's file gone since the load: the first and last
    /// share a view, the middle draws the error texture rather than ending the upload, and the table keeps no reference of
    /// its own. The control: both files were asked for again.
    /// </summary>
    [Test]
    public void UploadTextures_AFileGoneSinceTheLoad_CostsThatTextureAlone()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] file = Vtf();
        int read = 0;
        int refused = 0;
        MapTexture here = MapTexture.Of(VtfTexture.Frames(FileHead.Whole(file), 0, _ => { read++; return file; })[0]);
        MapTexture gone = MapTexture.Of(VtfTexture.Frames(
            FileHead.Whole(file), 0, _ => { refused++; throw new InvalidDataException("gone"); })[0]);

        (int materials, nint _, int _) = target.UploadMaterials(
            MapAssets.ForMaterials([here, gone, here], [.. Enumerable.Repeat("VertexLitGeneric", 3)]), appended: false);

        nint[] views = [.. target.MaterialViews];

        materials.ShouldBe(3);
        views.ShouldNotContain((nint)0);
        views[2].ShouldBe(views[0]);
        views[1].ShouldNotBe(views[0]);
        target.StillShared.ShouldBe(0);
        (target.ReferencesTo(0), target.ReferencesTo(1)).ShouldBe((2u, 1u), "one a slot, and none left by the sharing");
        (read, refused).ShouldBe((1, 2), "the control: read ahead once for both, and the gone one asked for ahead and in the walk");
    }

    /// <summary>
    /// Two effects on one sheet, one on a sheet whose file is gone, one with none: the shared file is read once, the gone
    /// one costs nothing else, and what was read is not kept, so the draw's own ask reads again.
    /// </summary>
    [Test]
    public void ReadSheetsAhead_EffectsSharingASheet_ReadsEachFileOnceAndKeepsNone()
    {
        byte[] file = Vtf();
        int read = 0;
        MapTexture here = MapTexture.Of(VtfTexture.Frames(FileHead.Whole(file), 0, _ => { read++; return file; })[0]);
        MapTexture gone = MapTexture.Of(VtfTexture.Frames(FileHead.Whole(file), 0, _ => throw new InvalidDataException("gone"))[0]);
        MapAssets assets = MapAssets.ForMaterials([], [], particleMaterials: new Dictionary<string, ParticleMaterial>
        {
            ["gone"] = new(gone, [], SpriteBlend.Additive),
            ["smoke"] = new(here, [], SpriteBlend.Additive),
            ["trail"] = new(here, [], SpriteBlend.Translucent),
            ["none"] = new(null, [], SpriteBlend.Additive),
        });

        assets.ReadSheetsAhead().ShouldBe(1);
        read.ShouldBe(1);
        here.Image.Loaded().Top.Length.ShouldBe(8);
        read.ShouldBe(2);
    }

    /// <summary>A 4 by 4 DXT1 texture of one red block, no thumbnail.</summary>
    private static byte[] Vtf()
    {
        byte[] file = new byte[88];

        "VTF\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 7);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), 80);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(16), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(24), 1);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(52), (int)VtfFormat.Dxt1);
        file[56] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(57), -1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(80), 0xF800);

        return file;
    }
}
