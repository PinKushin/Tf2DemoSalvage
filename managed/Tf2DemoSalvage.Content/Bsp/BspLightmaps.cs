using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using static Tf2DemoSalvage.Content.Bsp.BspStructLayout;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>One face's baked lighting.</summary>
/// <param name="Width">Samples across.</param>
/// <param name="Height">Samples down.</param>
/// <param name="Pixels">The samples, four bytes each, red first, alpha always 255.</param>
/// <remarks>
/// The pixels are a <see cref="ReadOnlyMemory{T}"/> rather than an array because they exist to be
/// copied into a lightmap atlas and uploaded; handing out a defensive copy of every face's samples
/// would allocate a second copy of the map's entire lighting for no reader that wants one.
/// </remarks>
public readonly record struct BspLightmap(int Width, int Height, ReadOnlyMemory<byte> Pixels)
{
    /// <summary>Whether the face had any lighting at all.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// The lighting <c>vrad</c> baked into a map.
/// </summary>
/// <remarks>
/// **This is why a TF2 map looks like a TF2 map.** The textures give a surface its colour; the
/// lightmap gives it the shadow under a ledge, the shaft of light through a doorway and the
/// darkness of an interior. Drawing the textures flat-lit produces something that reads as a
/// texture atlas rather than as a level.
///
/// It is entirely static: computed once when the map was compiled, stored in lump 8, and identical
/// for every player in every match on that map. So it can be decoded once at load and never
/// touched again, which is the cheapest possible lighting model — there is nothing to compute per
/// frame, per camera or per tick.
///
/// Each face states where its samples begin and how many there are:
///
/// <code>
///   dface_t offset 16: styles[4]                      which light styles are present
///   dface_t offset 20: lightofs                       byte offset into lump 8, or -1 for unlit
///   dface_t offset 28: LightmapTextureMinsInLuxels[2]
///   dface_t offset 36: LightmapTextureSizeInLuxels[2] samples are size + 1 in each direction
/// </code>
///
/// **Those offsets were established by arithmetic rather than from memory**, and the check is worth
/// keeping: with them, every lit face's samples land inside the lighting lump and the highest
/// sample ends at exactly 100.0% of its length — measured on cp_process_final (13,108 lit faces),
/// cp_badlands (13,154) and pl_upward (15,110). A wrong layout produces luxel counts in the
/// millions immediately.
///
/// **A sample is <c>ColorRGBExp32</c>: three bytes and a shared exponent**, which is an HDR format.
/// The exponent is signed and routinely negative, so treating the bytes as ordinary colour gives a
/// uniformly bright map with no shadows — a picture, not an error.
/// </remarks>
/// <summary>Everything one face's lighting carries, flat and directional.</summary>
/// <param name="Flat">The single lightmap every lit face has.</param>
/// <param name="Directional">Three more, in the bump basis and scaled to the flat one as the engine stores them: to average its light with HDR on (<see cref="BspLightmaps.NormalizeBumped"/>), its gamma value with HDR off (<see cref="LdrLightmap"/>). Empty when the face is not bump lit.</param>
/// <remarks>
/// **The flat set is not a base the other three add to.** When a face is bump lit Source's shader
/// reads sets 1, 2 and 3 and never touches set 0 - the three ARE the lighting, weighted per pixel
/// by which way the normal map says the surface faces. Set 0 is what an unbumped renderer draws,
/// and it is why bumped faces look plausible here today.
/// </remarks>
public readonly record struct BspFaceLighting(
    BspLightmap Flat, IReadOnlyList<BspLightmap> Directional)
{
    /// <summary>Whether the face carries directional lighting.</summary>
    public bool IsBumped => Directional.Count > 0;

    /// <summary>
    /// Every style slot's samples as vrad wrote them, for a bump-lit face, one lit by anything but style 0 alone, or any face with HDR off, whose
    /// stored light is past a curve; empty otherwise.
    /// </summary>
    /// <remarks>
    /// <see cref="Flat"/> and <see cref="Directional"/> are slot 0 as the engine would draw it alone. A face with styles
    /// draws as their sum by the styles' current values — <see cref="BspLightmaps.Compose"/> — which only a running light
    /// style can decide. **A bump-lit face carries them even for style 0 alone**, because <see cref="Directional"/> is
    /// normalized (<see cref="BspLightmaps.NormalizeBumped"/>) and a rebuild that adds a dynamic light has to normalize
    /// the raw sum again, which the stored sets cannot give back.
    /// </remarks>
    public IReadOnlyList<BspStyleLayer> Styles { get; init; } = [];
}

/// <summary>One style slot's lighting for one face: the style it answers to, and its samples.</summary>
/// <param name="Style">The light style, `dface_t.styles[k]`.</param>
/// <param name="Sets">One, or four for a bump-lit face: the flat one and three directional.</param>
/// <param name="Samples">`ColorRGBExp32` a luxel, set after set: a slice of the lighting lump itself, so a face costs no copy of its light.</param>
public sealed record BspStyleLayer(byte Style, int Sets, ReadOnlyMemory<byte> Samples)
{
    /// <summary>How the page these go to is written: <see cref="LdrLightmap"/> under <see cref="HdrType.None"/>.</summary>
    public HdrType Hdr { get; init; } = HdrType.IntegerHdr;
}

public static class BspLightmaps
{
    /// <summary>How many lightmaps a bump-lit face carries: one flat plus one per basis vector.</summary>
    /// <remarks>
    /// <c>NUM_BUMP_VECTS + 1</c> in Valve's own arithmetic, from <c>bumpvects.h</c>.
    /// </remarks>
    private const int BumpedSets = 4;

    /// <summary>Bytes per sample: red, green, blue, exponent.</summary>
    private const int SampleBytes = 4;

    /// <summary>Faces with no lighting use this offset.</summary>
    private const int Unlit = -1;

    /// <summary>A style slot that is not in use.</summary>
    private const byte NoStyle = 255;

    /// <summary>
    /// Largest lightmap a single face may claim, per side.
    /// </summary>
    /// <remarks>
    /// The engine's own limit is 32 luxels per side for a normal face, and displacements reach 128.
    /// 512 is far above anything real and bounds what a hostile map (D32) can make this allocate.
    /// </remarks>
    private const int MaximumLuxels = 512;

    /// <summary>Reads every face's baked lighting.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <returns>One entry per face, empty where the face is unlit.</returns>
    /// <exception cref="InvalidDataException">A face's samples fall outside the lighting lump.</exception>
    /// <remarks>
    /// **The HDR pair, as TF2 draws at its default HDR level** — see <see cref="Lit"/>. This used to prefer LDR, on
    /// the grounds that HDR "produced a map washed out to white"; the HDR fallback it kept read lump 53 through lump
    /// 7's offsets, and the two lightings measure identical on `koth_harvest_final` (the `lighting-lumps` probe,
    /// ratio 1.000 on 8,433 faces), so the wash-out was never the data.
    /// </remarks>
    public static IReadOnlyList<BspLightmap> Read(ReadOnlyMemory<byte> file)
    {
        HdrType hdr = BspHdr.ForTf2(file.Span);
        (ReadOnlyMemory<byte> facesLump, ReadOnlyMemory<byte> lightingLump) = Lit(file, hdr != HdrType.None);
        ReadOnlySpan<byte> faces = facesLump.Span;
        ReadOnlySpan<byte> lighting = lightingLump.Span;

        int count = faces.Length / FaceStride;
        List<BspLightmap> lightmaps = new(count);

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> face = faces.Slice(index * FaceStride, FaceStride);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLightOffset..]);

            if (offset == Unlit || lighting.Length == 0)
            {
                lightmaps.Add(default);
                continue;
            }

            int width = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLuxelSizeOffset..]) + 1;
            int height = BinaryPrimitives.ReadInt32LittleEndian(face[(FaceLuxelSizeOffset + 4)..]) + 1;

            if (width is < 1 or > MaximumLuxels || height is < 1 or > MaximumLuxels)
            {
                throw new InvalidDataException(
                    $"Face {index} claims a {width}x{height} lightmap, which is not a real size.");
            }

            long bytes = (long)width * height * SampleBytes;

            if (offset < 0 || offset + bytes > lighting.Length)
            {
                throw new InvalidDataException(
                    $"Face {index} needs {bytes} lighting bytes at {offset} of {lighting.Length}.");
            }

            lightmaps.Add(new BspLightmap(
                width, height, Decode(lighting.Slice(offset, (int)bytes), width * height, hdr)));
        }

        return lightmaps;
    }

    /// <summary>Where one set of one style's samples begins.</summary>
    /// <param name="lightOffset">The face's own <c>lightofs</c>.</param>
    /// <param name="style">Which light style, zero for the map's normal appearance.</param>
    /// <param name="set">Which bump set, zero for the flat one.</param>
    /// <param name="luxels">Samples in one set, which is width times height.</param>
    /// <param name="sets">Sets per style: four when bump lit, one otherwise.</param>
    /// <returns>A byte offset into the lighting lump.</returns>
    /// <remarks>
    /// **Style-major, then bump set, then luxels** - four contiguous full lightmaps rather than
    /// four values interleaved per luxel. Not inferred; <c>vrad</c>'s radial.cpp states it:
    ///
    /// <code>
    /// pdata[bumpSample] = &amp;(*pdlightdata)[f->lightofs +
    ///     (k * bumpSampleCount + bumpSample) * fl->numluxels * 4];
    /// </code>
    ///
    /// With one set the whole thing collapses to what the single-set reader always did, which is
    /// the property that keeps every unbumped face in the map exactly where it was.
    /// </remarks>
    public static long SetOffset(long lightOffset, int style, int set, int luxels, int sets) =>
        lightOffset + ((((long)style * sets) + set) * luxels * SampleBytes);

    /// <summary>Reads every face's baked lighting, directional sets included.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <returns>One entry per face.</returns>
    /// <exception cref="InvalidDataException">A face's samples fall outside the lighting lump.</exception>
    /// <remarks>
    /// **<see cref="Read"/> is not built on this, and that is deliberate.** The two run
    /// independently so a test can assert they agree on the flat set; if this one supplied that
    /// answer as well, the agreement would be a tautology. Set 0 of a bumped face sits at the same
    /// byte offset as an unbumped face's only set, so wrong arithmetic here still draws most of a
    /// map correctly and only a comparison against the older reader can see it.
    /// </remarks>
    public static IReadOnlyList<BspFaceLighting> ReadAll(ReadOnlyMemory<byte> file) => ReadAll(file, BspHdr.ForTf2(file.Span));

    /// <summary><see cref="ReadAll(ReadOnlyMemory{byte})"/> with the HDR type stated: which lumps are read, and how the page is written.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <param name="hdr">The type.</param>
    /// <returns>One entry per face.</returns>
    /// <exception cref="InvalidDataException">A face's samples fall outside the lighting lump.</exception>
    public static IReadOnlyList<BspFaceLighting> ReadAll(ReadOnlyMemory<byte> file, HdrType hdr)
    {
        BspHeader header = BspHeader.Parse(file.Span);

        ReadOnlySpan<byte> texinfo = BspLumpData
            .ReadStructures(file, header.Lump(BspLumpIndex.Texinfo), TexinfoStride, "texinfo").Span;

        (ReadOnlyMemory<byte> facesLump, ReadOnlyMemory<byte> lightingLump) = Lit(file, hdr != HdrType.None);
        ReadOnlySpan<byte> faces = facesLump.Span;
        ReadOnlySpan<byte> lighting = lightingLump.Span;

        int count = faces.Length / FaceStride;
        List<BspFaceLighting> read = new(count);

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> face = faces.Slice(index * FaceStride, FaceStride);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLightOffset..]);

            if (offset == Unlit || lighting.Length == 0)
            {
                read.Add(new BspFaceLighting(default, []));
                continue;
            }

            int width = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLuxelSizeOffset..]) + 1;
            int height = BinaryPrimitives.ReadInt32LittleEndian(face[(FaceLuxelSizeOffset + 4)..]) + 1;

            if (width is < 1 or > MaximumLuxels || height is < 1 or > MaximumLuxels)
            {
                throw new InvalidDataException(
                    $"Face {index} claims a {width}x{height} lightmap, which is not a real size.");
            }

            bool bumped = IsBumpLit(face, texinfo);
            int sets = bumped ? BumpedSets : 1;
            int luxels = width * height;

            BspLightmap flat = Set(lighting, offset, 0, luxels, sets, width, height, index, hdr);
            List<BspLightmap> directional = [];

            if (bumped)
            {
                float[] linear = new float[BumpedSets * luxels * 3];

                AddSamples(SlotSamples(lightingLump, offset, 0, luxels, sets, index).Span, 1f, linear);

                byte[] stored = new byte[BumpedSets * luxels * 4];

                StoreSets(linear, BumpedSets, stored, hdr);

                for (int set = 1; set < BumpedSets; set++)
                {
                    directional.Add(new BspLightmap(width, height, stored.AsMemory(set * luxels * 4, luxels * 4)));
                }
            }

            read.Add(new BspFaceLighting(flat, directional)
            {
                Styles = Layers(face, lightingLump, offset, luxels, sets, index, hdr),
            });
        }

        return read;
    }

    /// <summary>
    /// What the bumped lightmap page writer does to a face's three directional sets: scales them, per luxel and per
    /// channel, so that their average is the flat set.
    /// </summary>
    /// <param name="flat">The flat set's linear samples, left as they are.</param>
    /// <param name="bump1">The first directional set, scaled in place.</param>
    /// <param name="bump2">The second.</param>
    /// <param name="bump3">The third.</param>
    /// <remarks>
    /// *Read in disassembly*: <c>materialsystem.dll FUN_1800249c0</c>.
    ///
    /// <code>
    /// avg   = (bump1 + bump2 + bump3) * 0.33333334
    /// scale = avg != 0 ? flat / avg : 0
    /// </code>
    ///
    /// Each channel on its own, and a zero average zeroes that channel's three values — the flat value is still
    /// written. It runs on the float images `R_BuildLightMap` built, so AFTER the styles are summed and the dynamic
    /// lights added, and before the texel encoder clamps; hence on floats here, ahead of <see cref="Store"/>.
    ///
    /// **vrad's directional samples were drawn raw until B514 part 4**, and their average is not the flat set: 0.63 of
    /// it on cp_process_f12's outdoor ground (`bump-faces`), which is how dark every bump-lit face came out.
    /// </remarks>
    public static void NormalizeBumped(ReadOnlySpan<float> flat, Span<float> bump1, Span<float> bump2, Span<float> bump3)
    {
        for (int at = 0; at < flat.Length; at++)
        {
            float average = (bump1[at] + bump2[at] + bump3[at]) * 0.33333334f;
            float scale = average != 0f ? flat[at] / average : 0f;

            bump1[at] *= scale;
            bump2[at] *= scale;
            bump3[at] *= scale;
        }
    }

    /// <summary>
    /// A face's lighting as `R_BuildLightMap` builds it and the page writer stores it: each style slot's samples times
    /// its style's value over 264, summed; the dynamic light added; a bump-lit face's directional sets normalized
    /// (<see cref="NormalizeBumped"/>); then stored as every lightmap here is.
    /// </summary>
    /// <param name="layers">The face's <see cref="BspFaceLighting.Styles"/>; none writes nothing.</param>
    /// <param name="scale">`d_lightstylevalue[ style ] / 264`.</param>
    /// <param name="added">Light added on top, three floats a luxel, set after set, in the samples' units; empty for none.</param>
    /// <param name="into">Four bytes a luxel, set after set: every set the face has.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Compose(
        IReadOnlyList<BspStyleLayer> layers, Func<int, float> scale, ReadOnlySpan<float> added, Span<byte> into)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(scale);

        if (layers.Count == 0)
        {
            return;
        }

        float[] light = new float[into.Length / 4 * 3];

        foreach (BspStyleLayer layer in layers)
        {
            AddSamples(layer.Samples.Span, scale(layer.Style), light);
        }

        for (int at = 0; at < added.Length && at < light.Length; at++)
        {
            light[at] += added[at];
        }

        StoreSets(light, layers[0].Sets, into, layers[0].Hdr);
    }

    /// <summary>Two to each exponent byte, which is signed.</summary>
    private static readonly float[] Exponents = [.. Enumerable.Range(0, 256).Select(static at => MathF.Pow(2f, (sbyte)at))];

    /// <summary>Adds samples to linear light, three floats a luxel: the stored byte times two to its exponent, times a scale.</summary>
    private static void AddSamples(ReadOnlySpan<byte> samples, float scale, Span<float> light)
    {
        for (int luxel = 0; luxel < light.Length / 3; luxel++)
        {
            ReadOnlySpan<byte> sample = samples.Slice(luxel * SampleBytes, SampleBytes);
            float exponent = Exponents[sample[3]];

            light[luxel * 3] += sample[0] * exponent * scale;
            light[(luxel * 3) + 1] += sample[1] * exponent * scale;
            light[(luxel * 3) + 2] += sample[2] * exponent * scale;
        }
    }

    /// <summary>The page writer: a face's linear sets, set after set, normalized when there are four and stored.</summary>
    /// <remarks>The one place the static read of a bump-lit face and a rebuild go through, so neither can store a raw directional set.</remarks>
    private static void StoreSets(Span<float> light, int sets, Span<byte> into, HdrType hdr)
    {
        int floats = light.Length / sets;

        if (hdr == HdrType.None)
        {
            LdrLightmap.Apply(light, sets);
        }
        else if (sets == BumpedSets)
        {
            NormalizeBumped(light[..floats], light.Slice(floats, floats), light.Slice(2 * floats, floats), light.Slice(3 * floats, floats));
        }

        for (int luxel = 0; luxel < light.Length / 3; luxel++)
        {
            Store(into.Slice(luxel * 4, 4), light[luxel * 3], light[(luxel * 3) + 1], light[(luxel * 3) + 2]);
        }
    }

    /// <summary>Every style slot's samples, or none for an unbumped face lit by style 0 alone with HDR on.</summary>
    private static List<BspStyleLayer> Layers(
        ReadOnlySpan<byte> face, ReadOnlyMemory<byte> lighting, int offset, int luxels, int sets, int index, HdrType hdr)
    {
        List<BspStyleLayer> layers = [];

        if (hdr != HdrType.None && sets == 1 && face[FaceStylesOffset] == 0 && face[FaceStylesOffset + 1] == NoStyle)
        {
            return layers;
        }

        for (int slot = 0; slot < 4 && face[FaceStylesOffset + slot] != NoStyle; slot++)
        {
            layers.Add(new BspStyleLayer(
                face[FaceStylesOffset + slot], sets, SlotSamples(lighting, offset, slot, luxels, sets, index)) { Hdr = hdr });
        }

        return layers;
    }

    /// <summary>One style slot's samples in the lump, every set: <see cref="SetOffset"/> lays the sets of a style one after another.</summary>
    private static ReadOnlyMemory<byte> SlotSamples(ReadOnlyMemory<byte> lighting, int offset, int slot, int luxels, int sets, int index)
    {
        long at = SetOffset(offset, slot, 0, luxels, sets);
        long bytes = (long)sets * luxels * SampleBytes;

        if (at < 0 || at + bytes > lighting.Length)
        {
            throw new InvalidDataException(
                $"Face {index} needs {bytes} bytes for style slot {slot} at {at} of {lighting.Length}.");
        }

        return lighting.Slice((int)at, (int)bytes);
    }

    /// <summary>Where each lit face's lighting begins, and how many bytes it occupies.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <returns>One entry per lit face: its offset and its whole span, styles and sets included.</returns>
    /// <exception cref="InvalidDataException">A face claims a lightmap that is not a real size.</exception>
    /// <remarks>
    /// **Lengths are the only thing that can falsify the set count.** Set 0 sits at
    /// <c>lightofs + (0 * sets + 0) * luxels * 4</c>, so the set count cancels whenever the style
    /// is zero - which is every read this project makes. Comparing the flat set against the older
    /// single-set reader therefore cannot see a wrong set count at all, however obviously it looks
    /// like it should.
    ///
    /// A span can. vrad writes faces one after another with no padding, so a face's whole extent
    /// has to reach exactly the next face's offset. One face given the wrong number of sets and
    /// the arithmetic stops meeting its neighbour.
    ///
    /// Exposed rather than private because the test that uses it is the reason the numbers here
    /// are trustworthy, and a private version would have to be reached through something else that
    /// shares its assumptions.
    /// </remarks>
    public static IReadOnlyList<(int Offset, long Bytes, int Styles)> Spans(ReadOnlyMemory<byte> file)
    {
        BspHeader header = BspHeader.Parse(file.Span);

        ReadOnlySpan<byte> faces = BspLumpData
            .ReadStructures(file, header.Lump(BspLumpIndex.Faces), FaceStride, "faces").Span;

        ReadOnlySpan<byte> texinfo = BspLumpData
            .ReadStructures(file, header.Lump(BspLumpIndex.Texinfo), TexinfoStride, "texinfo").Span;

        int count = faces.Length / FaceStride;
        List<(int Offset, long Bytes, int Styles)> spans = new(count);

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> face = faces.Slice(index * FaceStride, FaceStride);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLightOffset..]);

            if (offset == Unlit)
            {
                continue;
            }

            int width = BinaryPrimitives.ReadInt32LittleEndian(face[FaceLuxelSizeOffset..]) + 1;
            int height = BinaryPrimitives.ReadInt32LittleEndian(face[(FaceLuxelSizeOffset + 4)..]) + 1;

            if (width is < 1 or > MaximumLuxels || height is < 1 or > MaximumLuxels)
            {
                throw new InvalidDataException(
                    $"Face {index} claims a {width}x{height} lightmap, which is not a real size.");
            }

            int sets = IsBumpLit(face, texinfo) ? BumpedSets : 1;

            int styles = StyleCount(face);

            spans.Add((offset, (long)styles * sets * width * height * SampleBytes, styles));
        }

        return spans;
    }

    /// <summary>Every face's raw samples, for reading the light at one luxel as the engine does.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <returns>The samples.</returns>
    /// <remarks>The same lump choice as <see cref="Read"/>, so the two agree on which light a map has.</remarks>
    public static BspLightSamples ReadSamples(ReadOnlyMemory<byte> file) => ReadSamples(file, BspHdr.On(file.Span));

    /// <summary><see cref="ReadSamples(ReadOnlyMemory{byte})"/> with HDR on or off stated (B537).</summary>
    /// <param name="file">The map's bytes.</param>
    /// <param name="hdr">Whether HDR is on.</param>
    /// <returns>The samples.</returns>
    public static BspLightSamples ReadSamples(ReadOnlyMemory<byte> file, bool hdr)
    {
        (ReadOnlyMemory<byte> facesLump, ReadOnlyMemory<byte> lighting) = Lit(file, hdr);
        ReadOnlySpan<byte> faces = facesLump.Span;

        int count = faces.Length / FaceStride;
        BspFaceLightLayout[] read = new BspFaceLightLayout[count];

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> face = faces.Slice(index * FaceStride, FaceStride);

            read[index] = new BspFaceLightLayout(
                BinaryPrimitives.ReadInt32LittleEndian(face[FaceLightOffset..]),
                (face[FaceStylesOffset], face[FaceStylesOffset + 1], face[FaceStylesOffset + 2], face[FaceStylesOffset + 3]));
        }

        return new BspLightSamples(lighting, read);
    }

    /// <summary>Whether a face's texinfo asks for bump lighting.</summary>
    /// <remarks>
    /// <c>SURF_BUMPLIGHT</c>, which vbsp sets from the material rather than from the map author. A
    /// face whose material has no bump map does not carry the extra sets at all, so this decides
    /// how many bytes the face occupies as well as how it is drawn.
    /// </remarks>
    private static bool IsBumpLit(ReadOnlySpan<byte> face, ReadOnlySpan<byte> texinfo)
    {
        int index = BinaryPrimitives.ReadInt16LittleEndian(face[FaceTexinfoOffset..]);

        if (index < 0 || ((index + 1) * TexinfoStride) > texinfo.Length)
        {
            // A face without usable texinfo cannot be bump lit, and saying so here keeps the byte
            // arithmetic honest rather than reading three sets that are not there.
            return false;
        }

        int flags = BinaryPrimitives.ReadInt32LittleEndian(
            texinfo[((index * TexinfoStride) + TexinfoFlagsOffset)..]);

        return ((SurfaceProperties)flags & SurfaceProperties.BumpLight) != SurfaceProperties.None;
    }

    private static BspLightmap Set(
        ReadOnlySpan<byte> lighting,
        int lightOffset,
        int set,
        int luxels,
        int sets,
        int width,
        int height,
        int face,
        HdrType hdr)
    {
        long at = SetOffset(lightOffset, 0, set, luxels, sets);
        long bytes = (long)luxels * SampleBytes;

        if (at < 0 || at + bytes > lighting.Length)
        {
            throw new InvalidDataException(
                $"Face {face} needs {bytes} lighting bytes at {at} of {lighting.Length} for set {set}.");
        }

        return new BspLightmap(width, height, Decode(lighting.Slice((int)at, (int)bytes), luxels, hdr));
    }

    /// <summary>How many light styles a face uses.</summary>
    /// <param name="face">The face's 56 bytes.</param>
    /// <returns>The count, at least one for a lit face.</returns>
    /// <remarks>
    /// A face's samples are repeated once per active style — a flickering or switchable light stores
    /// its own lightmap. <see cref="BspFaceLighting.Styles"/> carries them, and the face is drawn as
    /// their sum by each style's running value (<see cref="Compose"/>). The count also walks past them
    /// when reading anything that follows.
    /// </remarks>
    public static int StyleCount(ReadOnlySpan<byte> face)
    {
        int styles = 0;

        for (int slot = 0; slot < 4; slot++)
        {
            if (face[FaceStylesOffset + slot] != NoStyle)
            {
                styles++;
            }
        }

        return Math.Max(1, styles);
    }

    /// <summary>The faces and the lighting they index, as the engine pairs them: off reads the LDR pair whatever the map carries (B537).</summary>
    /// <param name="file">The map's bytes.</param>
    /// <param name="hdrEnabled">Whether HDR is on.</param>
    /// <returns>With HDR on, `LUMP_FACES_HDR` (58) when non-empty, else `LUMP_FACES`; `LUMP_LIGHTING_HDR` (53) when non-empty, else `LUMP_LIGHTING`.</returns>
    /// <remarks>
    /// **The pair matters, not only the lighting.** An HDR face's `lightofs` indexes the HDR lighting; reading lump 53
    /// through lump 7's offsets — the old fallback — only works while vrad happened to lay both out alike. vrad bakes
    /// the HDR pair from the lights' `_lightHDR`, which a map may set apart from `_light`; TF2 draws that one by default.
    /// </remarks>
    private static (ReadOnlyMemory<byte> Faces, ReadOnlyMemory<byte> Lighting) Lit(ReadOnlyMemory<byte> file, bool hdrEnabled)
    {
        BspHeader header = BspHeader.Parse(file.Span);
        ReadOnlyMemory<byte> hdrFaces = hdrEnabled
            ? BspLumpData.ReadStructures(file, header.Lump(BspLumpIndex.FacesHdr), FaceStride, "HDR faces")
            : default;
        ReadOnlyMemory<byte> hdrLighting = hdrEnabled ? BspLumpData.Read(file, header.Lump(BspLumpIndex.LightingHdr)) : default;

        return (
            hdrFaces.Length > 0 ? hdrFaces : BspLumpData.ReadStructures(file, header.Lump(BspLumpIndex.Faces), FaceStride, "faces"),
            hdrLighting.Length > 0 ? hdrLighting : BspLumpData.Read(file, header.Lump(BspLumpIndex.Lighting)));
    }

    /// <summary>Turns <c>ColorRGBExp32</c> samples into ordinary sRGB pixels.</summary>
    /// <remarks>
    /// **The exponent is signed, and usually negative.** A sample is
    /// <c>channel * 2^exponent</c> in linear light, so the stored bytes are not a colour: reading
    /// them directly gives a map lit uniformly at full brightness, with every shadow gone. That is
    /// a picture rather than an error, which is the failure this codebase keeps meeting.
    ///
    /// **Left LINEAR.** Light is not a picture: the gamma curve belongs at the end of the pipeline, applied once by the
    /// sRGB render target, so applying it here put every later multiply in the wrong space (B54). Stored with an
    /// integer-HDR lightmap's range, <see cref="Store"/> — it used to be halved into a byte, which clipped sunlight (B514).
    /// </remarks>
    private static byte[] Decode(ReadOnlySpan<byte> samples, int count, HdrType hdr)
    {
        byte[] pixels = new byte[count * 4];
        Span<float> light = stackalloc float[3];

        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> sample = samples.Slice(index * SampleBytes, SampleBytes);
            float scale = MathF.Pow(2f, (sbyte)sample[3]);

            (light[0], light[1], light[2]) = (sample[0] * scale, sample[1] * scale, sample[2] * scale);

            if (hdr == HdrType.None)
            {
                LdrLightmap.Apply(light, 1);
            }

            Store(pixels.AsSpan(index * 4, 4), light[0], light[1], light[2]);
        }

        return pixels;
    }

    /// <summary>Takes one linear sample into display space.</summary>
    /// <remarks>
    /// Normalised against a byte's range before the curve: a sample of 255 at exponent 0 is full
    /// brightness, and anything above it is over-range HDR to be clamped. The curve itself lives in
    /// <see cref="SourceGamma"/>, because static prop vertex lighting needs the same one and two
    /// copies would drift apart.
    /// </remarks>
    /// <summary>
    /// <c>LIGHT_MAP_SCALE</c> under <c>HDR_TYPE_INTEGER</c>: what <c>shaderapidx9.dll</c> loads into
    /// <c>cLightScale.y</c> (<c>0x18001be90</c>, called from <c>SetToneMappingScaleLinear</c> at <c>0x180023be0</c>).
    /// </summary>
    /// <remarks>
    /// *Read in disassembly* — 16 for integer HDR, 1 for float, the LDR overbright otherwise. A lightmap texel times it is
    /// the light, so an integer-HDR lightmap holds light up to sixteen; *interpolated*: that the page stores it divided by
    /// sixteen, which the material system's closed lightmap upload decides.
    /// </remarks>
    public const float HdrLightMapScale = 16f;

    /// <summary>Stores one luxel's linear light — <c>R11G11B10_FLOAT</c>, four bytes — clamped to <see cref="HdrLightMapScale"/>.</summary>
    /// <param name="into">Four bytes.</param>
    /// <param name="red">Red, in sample units: the stored byte times two to its exponent (255 is 1.0).</param>
    /// <param name="green">Green, likewise.</param>
    /// <param name="blue">Blue, likewise.</param>
    /// <remarks>
    /// **This replaced a byte holding half the light, which clipped everything above 2.0** (B514): 8.9% of
    /// cp_process_f12's HDR luxels — the sunlit outdoors, and nothing indoors (`lightmap-range`). TF2 keeps them, so
    /// the viewer drew sunlight at up to half its strength and interiors exactly. Four bytes a luxel still, so the atlas
    /// and its uploads keep their layout; the shader reads the light itself and multiplies by nothing.
    /// </remarks>
    public static void Store(Span<byte> into, float red, float green, float blue)
    {
        uint packed = Channel(red, 6) | (Channel(green, 6) << 11) | (Channel(blue, 5) << 22);

        BinaryPrimitives.WriteUInt32LittleEndian(into, packed);

        static uint Channel(float sample, int mantissa)
        {
            float light = Math.Clamp(sample / 255f, 0f, HdrLightMapScale);
            int shift = 10 - mantissa;
            uint half = BitConverter.HalfToUInt16Bits((Half)light) & 0x7FFFu;

            // Round to nearest by adding half the dropped ulp; a carry into the exponent is the correct rounding.
            return Math.Min((half + (1u << (shift - 1))) >> shift, (0x1Fu << mantissa) - 1u);
        }
    }

    /// <summary>Reads a luxel <see cref="Store"/> wrote, in sample units.</summary>
    /// <param name="luxel">Four bytes.</param>
    /// <returns>Red, green and blue; 255 is 1.0.</returns>
    public static (float Red, float Green, float Blue) Load(ReadOnlySpan<byte> luxel)
    {
        uint packed = BinaryPrimitives.ReadUInt32LittleEndian(luxel);

        return (Channel(packed & 0x7FF, 6), Channel((packed >> 11) & 0x7FF, 6), Channel(packed >> 22, 5));

        static float Channel(uint bits, int mantissa) =>
            (float)BitConverter.UInt16BitsToHalf((ushort)(bits << (10 - mantissa))) * 255f;
    }
}
