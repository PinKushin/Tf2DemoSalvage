using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The sprite sheet a particle texture carries — VTF resource <c>0x10</c> (B373).
/// </summary>
/// <remarks>
/// **Synthetic, because a synthetic fixture HAS ground truth** (D38): the numbers asserted below are
/// the numbers this file wrote, where a test against `smokelit.vtf` could only compare one reading of
/// it against another. The real file is measured by the `particles sheet` probe, which is where the
/// structure came from and where a wrong reading shows up as tiles that do not tile.
/// </remarks>
[TestFixture]
public sealed class VtfSheetConformanceTests
{
    /// <summary>Where <c>numResources</c> sits in a 7.3 header.</summary>
    private const int CountAt = 0x44;

    /// <summary>Where the resource entries begin.</summary>
    private const int EntriesAt = 0x50;

    /// <summary>The sheet resource's id — <c>VTF_RSRC_SHEET</c>.</summary>
    private const uint Sheet = 0x10;

    [Test]
    public void Read_ASheetResource_ReturnsTheSequencesItDeclares()
    {
        // Two sequences of two frames each, at coordinates chosen so every field is distinguishable
        // from every other: a reader off by one field returns 0.25 where 0.75 is expected rather
        // than something that merely looks wrong.
        byte[] file = Vtf(Sheet, flags: 0, Payload(
        [
            (Id: 4, Clamp: 1, Frames: new[]
            {
                (Duration: 1f, U0: 0f, V0: 0f, U1: 0.25f, V1: 0.5f),
                (Duration: 2f, U0: 0.25f, V0: 0f, U1: 0.5f, V1: 0.5f),
            }),
            (Id: 9, Clamp: 0, Frames: new[]
            {
                (Duration: 3f, U0: 0.5f, V0: 0.5f, U1: 0.75f, V1: 1f),
                (Duration: 4f, U0: 0.75f, V0: 0.5f, U1: 1f, V1: 1f),
            }),
        ]));

        IReadOnlyList<SheetSequence> read = VtfSheet.Read(file);

        read.Count.ShouldBe(2);

        read[0].Id.ShouldBe(4);
        read[0].Clamp.ShouldBeTrue();
        read[0].Frames.Count.ShouldBe(2);
        read[0].Frames[1].U0.ShouldBe(0.25f);
        read[0].Frames[1].U1.ShouldBe(0.5f);
        read[0].Frames[1].Duration.ShouldBe(2f);
        read[0].Frames[1].Second.ShouldBe((10.25f, 10f, 10.5f, 10.5f), "the second image, which `$addbasetexture2` adds (B1023)");
        VtfSheet.Whole.Second.ShouldBe((0f, 0f, 1f, 1f), "a frame that says no other is its own second");

        read[1].Id.ShouldBe(9);
        read[1].Clamp.ShouldBeFalse();
        read[1].Frames[0].V0.ShouldBe(0.5f);
        read[1].Frames[1].U1.ShouldBe(1f);
    }

    [Test]
    public void Read_AResourceWhoseDataIsInline_IsNotFollowedAsAnOffset()
    {
        // **The trap the container's own header sets.** `RSRCF_HAS_NO_DATA_CHUNK` (0x02 in the HIGH
        // byte of `eType`) means `resData` IS the four bytes of data, so following it as a file
        // offset reads whatever happens to be at 0x40000000. `smokelit` ships two such resources —
        // its CRC and its LOD — and a reader that ignores the flag walks off into the pixels.
        byte[] file = Vtf(Sheet, flags: 0x02, Payload(
        [
            (Id: 0, Clamp: 0, Frames: new[] { (1f, 0f, 0f, 1f, 1f) }),
        ]));

        VtfSheet.Read(file).ShouldBeEmpty();
    }

    [Test]
    public void Read_ATextureBelow73_CarriesNoResourcesAtAll()
    {
        // The control for every "no sheet" answer: a 7.2 file has no resource table, so returning
        // empty must be a decision rather than a failed parse of a table that was never there.
        byte[] file = Vtf(Sheet, flags: 0, Payload(
        [
            (Id: 0, Clamp: 0, Frames: new[] { (1f, 0f, 0f, 1f, 1f) }),
        ]));

        BitConverter.GetBytes(2).CopyTo(file, 8);

        VtfSheet.Read(file).ShouldBeEmpty();
    }

    [Test]
    public void Read_AResourceThatIsNotTheSheet_IsSkipped()
    {
        // A 7.3 VTF's resources are mostly not sheets — the high-res image, the low-res image, the
        // CRC. Returning the first resource's payload as a sheet would give plausible garbage.
        byte[] file = Vtf(type: 0x30, flags: 0, Payload(
        [
            (Id: 0, Clamp: 0, Frames: new[] { (1f, 0f, 0f, 1f, 1f) }),
        ]));

        VtfSheet.Read(file).ShouldBeEmpty();
    }

    /// <summary>
    /// **Each frame for as long as the sheet says** (`CSheet::CSheet`, `GetInterpolationData`, B1240): of 1, 1, 2 and 4, once a second, they begin at
    /// 0, 1/8, 1/4 and 1/2; half way between two it is half of each. After the last comes the first again, or in a clamped one the last for good.
    /// </summary>
    [TestCase(0f, false, 0, 1, 0f)]
    [TestCase(0.0625f, false, 0, 1, 0.5f)]
    [TestCase(0.125f, false, 1, 2, 0f)]
    [TestCase(0.1875f, false, 1, 2, 0.5f)]
    [TestCase(0.375f, false, 2, 3, 0.5f)]
    [TestCase(0.75f, false, 3, 0, 0.5f)]
    [TestCase(1.0625f, false, 0, 1, 0.5f)]
    [TestCase(0.375f, true, 2, 3, 0.5f)]
    [TestCase(0.75f, true, 3, 3, 0f)]
    [TestCase(1.0625f, true, 3, 3, 0f)]
    [TestCase(0.0009f, false, 0, 1, 0f, Description = "a sample is a whole number of 1,024")]
    public void At_FramesOfUnequalLength_ShowsEachForItsOwn(float age, bool clamp, int frame, int next, float blend) =>
        Shown(VtfSheet.At(Uneven(clamp), age, 1f, false, 10f, false)).ShouldBe((frame, next, blend));

    /// <summary>As frames a second, the rate is by all their lengths together: 8 a second play these once, whose lengths make 8.</summary>
    [Test]
    public void At_ByFramesPerSecond_IsByTheLengthsTogether()
    {
        Shown(VtfSheet.At(Uneven(false), 0.375f, 8f, true, 10f, false)).ShouldBe((2, 3, 0.5f));
        Shown(VtfSheet.At(Uneven(false), 0.375f, 16f, true, 10f, false)).ShouldBe((3, 0, 0.5f));
    }

    /// <summary>Fitted to a life it plays once in it, whatever the rate; a particle that never dies stands at the first.</summary>
    [TestCase(2f, 2, 0.5f)]
    [TestCase(0f, 0, 0f)]
    public void At_FittedToALife_PlaysOnceInIt(float lifetime, int frame, float blend) =>
        Shown(VtfSheet.At(Uneven(false), 0.75f, 999f, true, lifetime, fitLifetime: true)).ShouldBe((frame, frame + 1, blend));

    /// <summary>One frame, or a sequence whose whole length is under 1, stands still.</summary>
    [Test]
    public void At_WithNothingToPlay_IsTheFirstFrame()
    {
        SheetSequence uneven = Uneven(false);

        Shown(VtfSheet.At(uneven with { Frames = [uneven.Frames[2]] }, 0.4f, 1f, false, 1f, false)).ShouldBe((2, 2, 0f));
        Shown(VtfSheet.At(uneven with { TotalTime = 0.5f }, 0.4f, 1f, false, 1f, false)).ShouldBe((0, 0, 0f));
    }

    /// <summary>A frame of no length shows on its own sample alone; a file's total that is not the sum moves where the frames stand and not the pace.</summary>
    [Test]
    public void At_AnOddSheet_StandsWhereTheEngineHasIt()
    {
        SheetSequence uneven = Uneven(false);
        SheetSequence empty = uneven with { Frames = [uneven.Frames[0], uneven.Frames[1] with { Duration = 0f }, uneven.Frames[2], uneven.Frames[3]] };

        Shown(VtfSheet.At(empty, 0.125f, 1f, false, 1f, false)).ShouldBe((1, 2, 0f));
        Shown(VtfSheet.At(empty, 0.25f, 1f, false, 1f, false)).ShouldBe((2, 3, 0.5f));
        Shown(VtfSheet.At(empty with { Frames = [uneven.Frames[0] with { Duration = 0f }, .. uneven.Frames.Skip(1)] }, 0f, 1f, false, 1f, false)).ShouldBe((0, 1, 0f));

        // Twice the sum: at half of the total the last frame has long begun, a quarter in.
        Shown(VtfSheet.At(uneven with { TotalTime = 16f }, 0.4375f, 8f, true, 1f, false)).ShouldBe((3, 0, 0.25f));
    }

    /// <summary>Backwards it wraps; clamped, the sample below 0 is the last, as the engine compares it without a sign.</summary>
    [TestCase(false, 3, 0, 0.5f)]
    [TestCase(true, 3, 3, 0f)]
    public void At_ARateBelowZero_PlaysFromTheEnd(bool clamp, int frame, int next, float blend) =>
        Shown(VtfSheet.At(Uneven(clamp), 0.25f, -1f, false, 1f, false)).ShouldBe((frame, next, blend));

    /// <summary>A sequence numbered past 63 ends the reading, and a sheet said to lie past the file's end is none.</summary>
    [Test]
    public void Read_ADamagedSheet_IsWhatCameBefore()
    {
        (float, float, float, float, float)[] frame = [(1f, 0f, 0f, 1f, 1f)];

        VtfSheet.Read(Vtf(Sheet, flags: 0, Payload([(2, 0, frame), (64, 0, frame), (3, 0, frame)]))).ShouldHaveSingleItem().Id.ShouldBe(2);

        byte[] past = Vtf(Sheet, flags: 0, Payload([(2, 0, frame)]));
        BitConverter.GetBytes(0xFFFFFFF8).CopyTo(past, EntriesAt + 4);
        VtfSheet.Read(past).ShouldBeEmpty();
    }

    /// <summary>`CSheet` has 64 places and fills those the sheet leaves empty with its lowest sequence.</summary>
    [TestCase(9, 9)]
    [TestCase(4, 4)]
    [TestCase(0, 4)]
    [TestCase(12, 4)]
    public void Numbered_ASequenceTheSheetLacks_IsItsLowest(int number, int expected) =>
        VtfSheet.Numbered([Uneven(false) with { Id = 9 }, Uneven(false) with { Id = 4 }], number).Id.ShouldBe(expected);

    /// <summary>Version 0 has one set of coordinates a frame (`explosionfiresmoke.vtf` is one), which stands for its second as well.</summary>
    [Test]
    public void Read_AVersion0Sheet_HasOneSetOfCoordinatesAFrame()
    {
        List<byte> payload = [];

        foreach (int whole in new[] { 0, 0, 1, 3, 1, 2 })
        {
            payload.AddRange(BitConverter.GetBytes(whole));
        }

        foreach (float real in new[] { 3f, 1f, 0f, 0f, 0.5f, 1f, 2f, 0.5f, 0f, 1f, 1f })
        {
            payload.AddRange(BitConverter.GetBytes(real));
        }

        SheetSequence read = VtfSheet.Read(Vtf(Sheet, flags: 0, [.. payload])).ShouldHaveSingleItem();

        (read.Id, read.Clamp, read.TotalTime).ShouldBe((3, true, 3f));
        read.Frames.ShouldBe([new SheetFrame(1f, 0f, 0f, 0.5f, 1f), new SheetFrame(2f, 0.5f, 0f, 1f, 1f)]);
        read.Frames[1].Second.ShouldBe((0.5f, 0f, 1f, 1f));
    }

    [Test]
    public void At_ASequenceWithNoFrames_TakesTheWholeTexture()
    {
        (SheetFrame frame, _, float blend) =
            VtfSheet.At(new SheetSequence(0, false, 0f, []), 1f, 3f, true, 1f, false);

        frame.ShouldBe(VtfSheet.Whole);
        blend.ShouldBe(0f);
    }

    /// <summary>Four frames of 1, 1, 2 and 4, told apart by their left edge.</summary>
    private static SheetSequence Uneven(bool clamp) => new(
        0, clamp, 8f, [new SheetFrame(1f, 0f, 0f, 1f, 1f), new SheetFrame(1f, 1f, 0f, 1f, 1f), new SheetFrame(2f, 2f, 0f, 1f, 1f), new SheetFrame(4f, 3f, 0f, 1f, 1f)]);

    private static (int Frame, int Next, float Blend) Shown((SheetFrame Frame, SheetFrame Next, float Blend) at) => ((int)at.Frame.U0, (int)at.Next.U0, at.Blend);

    /// <summary>The bytes a sheet payload is made of.</summary>
    private static byte[] Payload(
        IReadOnlyList<(int Id, int Clamp,
            (float Duration, float U0, float V0, float U1, float V1)[] Frames)> sequences)
    {
        List<byte> bytes = [];

        void Whole(int value) => bytes.AddRange(BitConverter.GetBytes(value));
        void Real(float value) => bytes.AddRange(BitConverter.GetBytes(value));

        Whole(0);                        // size, which the reader deliberately does not trust
        Whole(1);                        // version
        Whole(sequences.Count);

        foreach ((int id,
                  int clamp,
                  (float Duration, float U0, float V0, float U1, float V1)[] frames) in sequences)
        {
            Whole(id);
            Whole(clamp);
            Whole(frames.Length);
            Real(frames.Length);         // total time

            foreach ((float duration, float u0, float v0, float u1, float v1) in frames)
            {
                Real(duration);

                // **Four coordinate sets per frame, which is what makes the stride 68 rather than
                // 20** — `spritecard.cpp:271` gives the vertex format eight texcoords. The second is the
                // first ten further on; the other two, which nothing reads, are values a reader that took the
                // wrong one would return.
                for (int set = 0; set < 4; set++)
                {
                    float on = set == 1 ? 10f : 0f;
                    Real(set < 2 ? u0 + on : -1f);
                    Real(set < 2 ? v0 + on : -1f);
                    Real(set < 2 ? u1 + on : -1f);
                    Real(set < 2 ? v1 + on : -1f);
                }
            }
        }

        return [.. bytes];
    }

    /// <summary>A 7.3 header with one resource entry pointing at a payload.</summary>
    private static byte[] Vtf(uint type, uint flags, byte[] payload)
    {
        byte[] file = new byte[EntriesAt + 8 + payload.Length];

        BitConverter.GetBytes(3).CopyTo(file, 8);           // version minor
        BitConverter.GetBytes(1).CopyTo(file, CountAt);     // numResources

        BitConverter.GetBytes(type | (flags << 24)).CopyTo(file, EntriesAt);
        BitConverter.GetBytes((uint)(EntriesAt + 8)).CopyTo(file, EntriesAt + 4);

        payload.CopyTo(file, EntriesAt + 8);

        return file;
    }
}
