using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Bsp;

/// <summary>
/// What TF2 draws of a lightmap with HDR off: a gamma byte at half strength, read back through sRGB and multiplied by 2^2.2 (B514).
/// </summary>
/// <remarks>
/// *Read in disassembly*, x64 <c>materialsystem.dll</c> of 2026-12-16, the shape being the public <c>BuildGammaTable</c>
/// (<c>color_conversion.cpp</c>) with gamma 2.2 and overbright 2:
/// <code>
/// table      g[ i ] = min( 1, pow( i / 1024, 1 / 2.2 ) * 0.5 ), 4096 long            0x180036b30, 0x180072910
/// flat       byte = round( g[ round( light * 1024 ) ] * 255 )                        0x1800290f0
/// bumped     scale = g[ flat ] / average( b1, b2, b3 ), each channel its own, 0 for none    0x180026130
///            b * scale; brightest set first, what is above 1 is taken off it and half given to each other set;
///            a color still above 1 is divided by its largest channel; byte = round( b * 255 )
/// </code>
/// The bumped writer scales LINEAR sets to a GAMMA average, so the sampler's curve then spreads them apart: the lit direction gains more
/// than the others lose. The sampler reads sRGB only under <c>HDR_TYPE_NONE</c> (<c>lightmappedgeneric_dx9_helper.cpp</c>), and
/// <c>LIGHT_MAP_SCALE</c> is then <c>pow( 2, 2.2 )</c> (<c>shaderapidx9.dll 0x18001c090</c>).
/// </remarks>
public sealed class LdrLightmapConformanceTests
{
    /// <remarks>0.5: 93 of 255. 0.02: 21, where the sRGB curve is far above a power of 2.2. 4 is the most the table holds.</remarks>
    [TestCase(0.5f, 0.50296f)]
    [TestCase(0.02f, 0.03446f)]
    [TestCase(0f, 0f)]
    [TestCase(16f, 3.9679f)]
    public void ReadAll_AFlatFaceWithHdrOff_IsAGammaByteReadBackThroughSrgb(float light, float drawn)
    {
        BspFaceLighting face = BspLightmaps.ReadAll(Map([Sample(light)], bumped: false), HdrType.None)[0];

        Light(face.Flat.Pixels.Span).ShouldBe(drawn, MathF.Max(drawn * 0.02f, 0.00001f));
    }

    /// <remarks>Flat 0.25 is 0.26626 in gamma; the sets 0.05, 0.1 and 0.45 average 0.2, so they become 17, 34 and 153: their light averages twice the flat one.</remarks>
    [Test]
    public void ReadAll_ABumpLitFaceWithHdrOff_ScalesItsSetsToTheFlatOnesGamma()
    {
        BspFaceLighting face = BspLightmaps.ReadAll(
            Map([Sample(0.25f), Sample(0.05f), Sample(0.1f), Sample(0.45f)], bumped: true), HdrType.None)[0];

        Light(face.Directional[0].Pixels.Span).ShouldBe(0.02576f, 0.0008f);
        Light(face.Directional[1].Pixels.Span).ShouldBe(0.0735f, 0.002f);
        Light(face.Directional[2].Pixels.Span).ShouldBe(1.4637f, 0.03f);
    }

    /// <remarks>Flat 2 is 0.68518; sets 1, 1 and 10 average 4, so 0.1713, 0.1713 and 1.71295; the last keeps 1 and gives 0.35648 to each other.</remarks>
    [Test]
    public void ReadAll_ABumpLitSetAboveOneWithHdrOff_GivesHalfOfTheRestToEachOther()
    {
        BspFaceLighting face = BspLightmaps.ReadAll(
            Map([Sample(2f), Sample(1f), Sample(1f), Sample(10f)], bumped: true), HdrType.None)[0];

        Light(face.Directional[0].Pixels.Span).ShouldBe(1.1099f, 0.02f);
        Light(face.Directional[1].Pixels.Span).ShouldBe(1.1099f, 0.02f);
        Light(face.Directional[2].Pixels.Span).ShouldBe(4.5948f, 0.08f);
    }

    /// <summary>A light on an unbumped face goes into the light, not onto the stored byte: 0.01 and 0.01 draw as 0.02 does.</summary>
    [Test]
    public void Compose_LightAddedToAFlatFaceWithHdrOff_IsAddedBeforeTheCurve()
    {
        BspFaceLighting face = BspLightmaps.ReadAll(Map([Sample(0.01f)], bumped: false), HdrType.None)[0];
        byte[] built = new byte[4];

        BspLightmaps.Compose(face.Styles, static _ => 1f, [2.55f, 2.55f, 2.55f], built);

        Light(built).ShouldBe(0.03446f, 0.0007f);
    }

    /// <summary>A map without HDR lighting is drawn this way at any level, as `Map_CheckForHDR` leaves HDR off for it.</summary>
    [Test]
    public void ReadAll_AMapWithoutHdrLighting_IsDrawnWithHdrOff()
    {
        byte[] map = Map([Sample(0.02f)], bumped: false);

        Light(BspLightmaps.ReadAll(map)[0].Flat.Pixels.Span).ShouldBe(0.03446f, 0.0007f);
        Light(BspLightmaps.Read(map)[0].Pixels.Span).ShouldBe(0.03446f, 0.0007f);
        Light(BspLightmaps.ReadAll(map, HdrType.IntegerHdr)[0].Flat.Pixels.Span).ShouldBe(0.02f, 0.0004f, "the control: with HDR on it is the light");
    }

    /// <summary>
    /// The output on a real map: itemtest's two lightings are the same to the byte, so what differs is the page alone. TF2 draws its supply room's floor 1.5 to 1.8 times
    /// as light with HDR off as with HDR on at an exposure of 1 (live, 2026-12-27), and that floor is bump lit.
    /// </summary>
    [Test]
    public void ReadAll_ItemtestWithHdrOffAndOn_LiftsItsBumpLitFacesAsMuchAsTf2Does()
    {
        string map = Path.Combine(GameInstall.Require(), "maps", "itemtest.bsp");

        if (!File.Exists(map))
        {
            Assert.Ignore("itemtest is not installed");
            return;
        }

        byte[] file = File.ReadAllBytes(map);
        IReadOnlyList<BspFaceLighting> off = BspLightmaps.ReadAll(file, HdrType.None);
        IReadOnlyList<BspFaceLighting> on = BspLightmaps.ReadAll(file, HdrType.IntegerHdr);
        List<float> bumped = [];
        List<float> flat = [];

        for (int face = 0; face < off.Count; face++)
        {
            for (int at = 0; at < off[face].Flat.Pixels.Length; at += 4)
            {
                float light = Light(on[face].Flat.Pixels.Span[at..]);

                // Light the floor's own range has, 0.05 to 1: below it the page's curve lifts far more, above it nothing.
                if (light is < 0.05f or > 1f)
                {
                    continue;
                }

                if (off[face].IsBumped)
                {
                    bumped.Add(off[face].Directional.Sum(set => Light(set.Pixels.Span[at..])) / 3f / light);
                }
                else
                {
                    flat.Add(Light(off[face].Flat.Pixels.Span[at..]) / light);
                }
            }
        }

        bumped.Sort();
        flat.Sort();
        TestContext.Out.WriteLine($"bump lit {bumped.Count} median {bumped[bumped.Count / 2]:F3}; flat {flat.Count} median {flat[flat.Count / 2]:F3}");
        bumped.Count.ShouldBeGreaterThan(5000);
        bumped[bumped.Count / 2].ShouldBeInRange(1.2f, 1.9f);
        flat[flat.Count / 2].ShouldBeInRange(1f, 1.4f);
    }

    private static float Light(ReadOnlySpan<byte> luxel) => BspLightmaps.Load(luxel).Red / 255f;

    /// <summary>One gray `ColorRGBExp32` of a light, to one part in 128 or better.</summary>
    private static byte[] Sample(float light)
    {
        if (light <= 0f)
        {
            return [0, 0, 0, 0];
        }

        int exponent = (int)MathF.Ceiling(MathF.Log2(light));
        byte mantissa = (byte)MathF.Round(light * 255f / MathF.Pow(2f, exponent));

        return [mantissa, mantissa, mantissa, unchecked((byte)(sbyte)exponent)];
    }

    private static byte[] Map(byte[][] sets, bool bumped)
    {
        byte[] face = new byte[56];
        byte[] texinfo = new byte[72];

        (face[17], face[18], face[19]) = (255, 255, 255);
        BinaryPrimitives.WriteInt32LittleEndian(texinfo.AsSpan(64), bumped ? 0x800 : 0);

        return SyntheticBsp.Build(new Dictionary<int, byte[]>
        {
            [6] = texinfo,
            [7] = face,
            [8] = [.. sets[0], .. sets.Length > 1 ? (byte[])[.. sets[1], .. sets[2], .. sets[3]] : []],
        });
    }
}
