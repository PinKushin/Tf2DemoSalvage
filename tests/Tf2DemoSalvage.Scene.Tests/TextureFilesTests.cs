using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A load's texture files are one file per name, however the name is spelled (finding 80).</summary>
/// <remarks>
/// **Both archives and the pakfile treat a path as one file whatever its case and slashes** (`PakFile.Normalise`), so the
/// table that shares reads between materials must too: two VMTs spelling `Water/TFWater001_normal` and
/// `water\tfwater001_normal` name one file, and the Fable review of 2026-10-18 found them read twice.
/// </remarks>
public sealed class TextureFilesTests
{
    [TestCase("materials/water/tfwater001_normal.vtf", TestName = "Frames_TheSameNameInTwoCases_IsReadOnce")]
    [TestCase("materials\\water\\tfwater001_normal.vtf", TestName = "Frames_TheSameNameWithBackslashes_IsReadOnce")]
    public void Frames_TheSameNameSpelledAnotherWay_IsReadOnce(string again)
    {
        TextureFiles files = new() { Hdr = true };
        int reads = 0;

        IReadOnlyList<VtfTexture>? first = files.Frames("materials/Water/TFWater001_normal.vtf", _ => { reads++; return [VtfTexture.Error()]; });
        IReadOnlyList<VtfTexture>? second = files.Frames(again, _ => { reads++; return [VtfTexture.Standard(9)]; });

        reads.ShouldBe(1);
        second.ShouldBeSameAs(first);
    }

    [Test]
    public void Frames_TwoDifferentNames_AreTwoReads()
    {
        TextureFiles files = new() { Hdr = true };
        int reads = 0;

        files.Frames("materials/water/a.vtf", _ => { reads++; return null; });
        files.Frames("materials/water/b.vtf", _ => { reads++; return null; });

        reads.ShouldBe(2);
    }

    [Test]
    public void Frames_TheFirstAskersSpelling_IsWhatTheReaderGets()
    {
        TextureFiles files = new() { Hdr = true };
        string? asked = null;

        files.Frames("materials\\Water\\A.vtf", path => { asked = path; return null; });

        asked.ShouldBe("materials\\Water\\A.vtf", "the reader is given the path as asked, the table only keys by the normalised one");
    }

    [Test]
    public void Frames_AFileThatWillNotDecode_IsReadOnceAndEveryAskerIsTold()
    {
        TextureFiles files = new() { Hdr = true };
        int reads = 0;

        for (int asker = 0; asker < 2; asker++)
        {
            Should.Throw<InvalidDataException>(() => files.Frames("a.vtf", _ => { reads++; throw new InvalidDataException("no"); }));
        }

        reads.ShouldBe(1);
    }
}
