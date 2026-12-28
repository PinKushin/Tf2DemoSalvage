using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>Where one face's lightmap sits inside the atlas, in 0..1.</summary>
/// <param name="U">Left edge.</param>
/// <param name="V">Top edge.</param>
/// <param name="Width">Width.</param>
/// <param name="Height">Height.</param>
public readonly record struct AtlasRect(float U, float V, float Width, float Height);

/// <summary>A region of the atlas that changed, in texels.</summary>
/// <param name="X">Left.</param>
/// <param name="Y">Top.</param>
/// <param name="Width">Width.</param>
/// <param name="Height">Height.</param>
public readonly record struct AtlasRegion(int X, int Y, int Width, int Height);

/// <summary>
/// Every face's baked lighting packed into one texture.
/// </summary>
/// <remarks>
/// **One texture, because the alternative is thirteen thousand draw calls.** A map's lighting
/// arrives as one small image per face — typically 16x16 luxels, often far less — and binding each
/// one separately would mean a draw call per face. Packed into a single atlas, the whole map's
/// lighting is one bind, and faces can be batched by material instead.
///
/// The packing is a shelf: rows filled left to right, a new row started when the current one runs
/// out. That is not the tightest possible packing and does not need to be — lightmaps are tiny and
/// similar in size, which is the case shelf packing handles well.
///
/// **Each face's rectangle is inset by half a texel.** A lightmap sample sits at the centre of its
/// texel, so sampling at exactly 0 or 1 lands on the boundary and bilinear filtering pulls in the
/// neighbouring face's lighting — a bright seam along every edge in the map. The inset is the
/// standard fix and the reason the atlas stores rectangles rather than just offsets.
/// </remarks>
public sealed class LightmapAtlas
{
    /// <summary>
    /// How many texels each way, from (0,0), are kept white for unlit faces.
    /// </summary>
    /// <remarks>
    /// **A face with no baked light must not come out black.** Its rectangle is empty, so it
    /// samples the atlas at (0,0), and black there drew every unlit surface in the map as a dark blob over otherwise
    /// correct geometry.
    ///
    /// Reserving the first texels and pointing empty rectangles at them means an unlit face is drawn
    /// at full texture brightness, which is what "no lightmap" should look like, and it needs no
    /// branch in the shader. Two each way, because `r_lightmap_bicubic` at (0,0) reads the second as well.
    /// </remarks>
    private const int WhiteSize = 2;

    /// <summary>How many texels of its own edge each lightmap carries around it.</summary>
    /// <remarks>
    /// `r_lightmap_bicubic` reads one texel past the outermost luxel, so the page writers write each lightmap from -1 to its size, the source clamped, and put
    /// a bump-lit face's four sets a width plus two apart (`materialsystem.dll` of 2026-12-16, `0x1800290f0` flat, `0x180026130` and `0x180024420` bump lit,
    /// *read in disassembly*; the SDK's `PAD_LIGHTMAP_ATLAS`, `platform.h:1910`). Without it a face's edge takes its neighbour's light (B1084).
    /// </remarks>
    private const int Border = 1;

    /// <summary>The longest side Direct3D 11 makes a texture with (`D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION`).</summary>
    private const int LongestSide = 16384;

    /// <summary>Where a lit face's lightmaps lie: the first one's top left luxel, one one's size, how many, and the face's style layers (<see cref="BspFaceLighting.Styles"/>).</summary>
    private readonly record struct Placed(int X, int Y, int SetWidth, int Height, int Sets, IReadOnlyList<BspStyleLayer> Layers);

    /// <summary>Every lit face by index; null where it has no lightmap.</summary>
    private readonly Placed?[] _faces;

    /// <summary>The scale each of a face's style slots was last built at, four a face; packed, the first alone is lit.</summary>
    /// <remarks>
    /// The first frame reports every style as changed, and with HDR off every face has layers: without this it composed and uploaded the whole map
    /// again to the bytes it holds (B514's review).
    /// </remarks>
    private readonly float[] _built;

    /// <summary>The atlas as packed, the base an unstyled face is rebuilt from; copied before the first dlight rebuild.</summary>
    private byte[]? _baked;

    private LightmapAtlas(
        int width,
        int height,
        byte[] pixels,
        IReadOnlyList<AtlasRect> rectangles,
        IReadOnlyList<float> directionalSteps,
        Placed?[] faces)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
        Rectangles = rectangles;
        DirectionalSteps = directionalSteps;
        _faces = faces;
        _built = new float[faces.Length * StyleSlots];

        for (int face = 0; face < faces.Length; face++)
        {
            _built[face * StyleSlots] = 1f;
        }
    }

    /// <summary>`MAXLIGHTMAPS`: how many styles a face can answer to.</summary>
    private const int StyleSlots = 4;

    /// <summary>How many lightmaps a face carries: four when bump lit, one otherwise, zero when it has none.</summary>
    /// <param name="face">The face's index.</param>
    /// <returns>The set count.</returns>
    public int SetsOf(int face) => face >= 0 && face < _faces.Length && _faces[face] is { } placed ? placed.Sets : 0;

    /// <summary>`R_BuildLightMap` for one face: its styles at their values, plus light added on top, stored and reported.</summary>
    /// <param name="face">The face's index.</param>
    /// <param name="scale">Each style's value over 264.</param>
    /// <param name="added">Three floats a luxel per set, in the samples' units; empty for none.</param>
    /// <param name="dirty">The face's region, added to.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Rebuild(int face, Func<int, float> scale, ReadOnlySpan<float> added, ICollection<AtlasRegion> dirty)
    {
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(dirty);

        if (face < 0 || face >= _faces.Length || _faces[face] is not { } placed)
        {
            return;
        }

        _baked ??= (byte[])Pixels.Clone();

        (int x, int y, int setWidth, int height, int sets, IReadOnlyList<BspStyleLayer> layers) = placed;
        int luxels = setWidth * height;

        if (layers.Count > 0)
        {
            // Every bump-lit face `BspLightmaps.ReadAll` reads comes this way, so the added light is inside the
            // page writer's normalization, as it is in the engine.
            Write(face, placed, scale, added);
            dirty.Add(WithBorder(placed));

            return;
        }

        // An unbumped face lit by style 0 alone, with HDR on: what is stored is the light, so it takes more on top. (A hand-packed
        // bump-lit face with no layers also lands here and gets the light added raw; nothing in production builds one.)
        for (int set = 0; set < sets; set++)
        {
            for (int luxel = 0; luxel < luxels; luxel++)
            {
                int at = ((((y + (luxel / setWidth)) * Width) + x + (set * StepOf(setWidth)) + (luxel % setWidth)) * 4);

                (float red, float green, float blue) = BspLightmaps.Load(_baked.AsSpan(at, 4));

                if (!added.IsEmpty)
                {
                    int from = ((set * luxels) + luxel) * 3;

                    red += added[from];
                    green += added[from + 1];
                    blue += added[from + 2];
                }

                BspLightmaps.Store(Pixels.AsSpan(at, 4), red, green, blue);
            }
        }

        CopyEdges(Pixels, Width, placed);
        dirty.Add(WithBorder(placed));
    }

    /// <summary>How far one set of a face is from the next, its own border and the next one's between them.</summary>
    private static int StepOf(int setWidth) => setWidth + (2 * Border);

    /// <summary>A face's strip with the border around it: what one rebuild changes.</summary>
    private static AtlasRegion WithBorder(Placed placed) =>
        new(placed.X - Border, placed.Y - Border, StepOf(placed.SetWidth) * placed.Sets, placed.Height + (2 * Border));

    /// <summary>Writes the border of each of a face's sets from the set's own outermost luxels.</summary>
    private static void CopyEdges(byte[] pixels, int atlasWidth, Placed placed)
    {
        for (int set = 0; set < placed.Sets; set++)
        {
            int left = placed.X + (set * StepOf(placed.SetWidth)) - Border;

            for (int line = 0; line < placed.Height; line++)
            {
                Span<byte> row = Row(placed.Y + line);

                row.Slice(4, 4).CopyTo(row);
                row.Slice(placed.SetWidth * 4, 4).CopyTo(row[^4..]);
            }

            // The rows after the columns, so the corners are copied with them.
            Row(placed.Y).CopyTo(Row(placed.Y - Border));
            Row(placed.Y + placed.Height - 1).CopyTo(Row(placed.Y + placed.Height));

            Span<byte> Row(int y) => pixels.AsSpan(((y * atlasWidth) + left) * 4, StepOf(placed.SetWidth) * 4);
        }
    }

    /// <summary>Composes a layered face — styles, added light, bump normalization — and writes its strip into the atlas.</summary>
    private void Write(int face, Placed placed, Func<int, float> scale, ReadOnlySpan<float> added)
    {
        int stride = placed.SetWidth * 4;
        byte[] built = new byte[placed.Sets * placed.Height * stride];

        BspLightmaps.Compose(placed.Layers, scale, added, built);

        for (int slot = 0; slot < placed.Layers.Count; slot++)
        {
            _built[(face * StyleSlots) + slot] = scale(placed.Layers[slot].Style);
        }

        for (int set = 0; set < placed.Sets; set++)
        {
            for (int line = 0; line < placed.Height; line++)
            {
                built.AsSpan((((set * placed.Height) + line) * stride), stride)
                    .CopyTo(Pixels.AsSpan((((placed.Y + line) * Width) + placed.X + (set * StepOf(placed.SetWidth))) * 4));
            }
        }

        CopyEdges(Pixels, Width, placed);
    }

    /// <summary>Rebuilds every face with a changed style it does not already hold at that value — `R_BuildLightMap` for a stamped style.</summary>
    /// <param name="scale">Each style's value over 264.</param>
    /// <param name="changed">The styles whose values changed.</param>
    /// <param name="dirty">Each rebuilt face's region, added to, for upload.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void Recompose(Func<int, float> scale, IReadOnlyCollection<int> changed, ICollection<AtlasRegion> dirty)
    {
        ArgumentNullException.ThrowIfNull(scale);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(dirty);

        if (changed.Count == 0)
        {
            return;
        }

        for (int face = 0; face < _faces.Length; face++)
        {
            if (_faces[face] is not { } placed || !Answers(face, placed.Layers))
            {
                continue;
            }

            Write(face, placed, scale, []);
            dirty.Add(WithBorder(placed));
        }

        bool Answers(int face, IReadOnlyList<BspStyleLayer> layers)
        {
            for (int slot = 0; slot < layers.Count; slot++)
            {
                // The very value it was built at, so equality is the question.
                if (changed.Contains(layers[slot].Style) &&
                    BitConverter.SingleToInt32Bits(scale(layers[slot].Style)) != BitConverter.SingleToInt32Bits(_built[(face * StyleSlots) + slot]))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>How far along to step for each directional lightmap, in texture coordinates.</summary>
    /// <remarks>
    /// **Valve's own layout.** lightmappedgeneric_vs20.fxc builds the three directional coordinates
    /// by adding a per-vertex offset to the base one, once, twice and three times, so the four sets
    /// sit side by side in a page, each with its own <see cref="Border"/>, and the shader walks them.
    ///
    /// Zero for a face that is not bump lit, which is most of them.
    /// </remarks>
    public IReadOnlyList<float> DirectionalSteps { get; }

    /// <summary>Atlas width in texels.</summary>
    public int Width { get; }

    /// <summary>Atlas height in texels.</summary>
    public int Height { get; }

    /// <summary>The atlas image, four bytes per texel, red first.</summary>
    public byte[] Pixels { get; }

    /// <summary>Where each face's lightmap sits, indexed by face.</summary>
    public IReadOnlyList<AtlasRect> Rectangles { get; }

    /// <summary>Packs every face's lightmap into one image.</summary>
    /// <param name="lightmaps">One entry per face; empty entries are skipped.</param>
    /// <param name="maximumWidth">Width to pack into.</param>
    /// <returns>The atlas.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lightmaps"/> is null.</exception>
    /// <remarks>
    /// A face with no lighting gets a zero rectangle, and the renderer draws it unlit. That is
    /// correct rather than a fallback: a face with <c>lightofs</c> of -1 genuinely has no baked
    /// light.
    /// </remarks>
    public static LightmapAtlas Pack(IReadOnlyList<BspLightmap> lightmaps, int maximumWidth = 2048)
    {
        ArgumentNullException.ThrowIfNull(lightmaps);

        return PackAll(
            [.. lightmaps.Select(map => new BspFaceLighting(map, []))], maximumWidth);
    }

    /// <summary>Packs every face's lighting, directional sets included, into one image.</summary>
    /// <param name="lighting">One entry per face; empty entries are skipped.</param>
    /// <param name="maximumWidth">Width to pack into; doubled while the atlas would be higher than a texture can be.</param>
    /// <returns>The atlas.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="lighting"/> is null.</exception>
    /// <remarks>
    /// A bump-lit face occupies a strip four lightmaps wide rather than one, and its entry in
    /// <see cref="DirectionalSteps"/> says how far along each set sits. The rectangle still covers
    /// set 0 alone, so every existing caller keeps the coordinates it always had.
    /// </remarks>
    public static LightmapAtlas PackAll(
        IReadOnlyList<BspFaceLighting> lighting, int maximumWidth = 2048)
    {
        ArgumentNullException.ThrowIfNull(lighting);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWidth);

        List<BspLightmap> lightmaps = [.. lighting.Select(face => face.Flat)];
        List<AtlasRect> rectangles = new(lightmaps.Count);
        List<float> steps = new(lightmaps.Count);
        Placed?[] faces = new Placed?[lightmaps.Count];

        // The reserved white texels sit at (0,0), so packing starts past them.
        int shelfX = WhiteSize;
        int shelfY = 0;
        int shelfHeight = 0;
        int usedWidth = 0;

        for (int face = 0; face < lightmaps.Count; face++)
        {
            BspLightmap lightmap = lightmaps[face];

            if (lightmap.IsEmpty)
            {
                // Points at the reserved white texels rather than at nothing: see WhiteSize.
                rectangles.Add(new AtlasRect(0f, 0f, 0f, 0f));
                steps.Add(0f);
                continue;
            }

            // **A bump-lit face is four lightmaps wide.** Reserving one face's width and then
            // writing four is how the next face on the shelf gets overwritten - and the damage
            // reads as a lighting artefact on a neighbour rather than as a packing bug.
            int sets = 1 + lighting[face].Directional.Count;
            int width = StepOf(lightmap.Width) * sets;
            int height = lightmap.Height + (2 * Border);

            if (shelfX + width > maximumWidth)
            {
                // Start a new shelf. The row's height is whatever the tallest entry in it needed, and never less than the white texels'.
                shelfX = 0;
                shelfY += Math.Max(shelfHeight, WhiteSize);
                shelfHeight = 0;
            }

            faces[face] = new Placed(shelfX + Border, shelfY + Border, lightmap.Width, lightmap.Height, sets, lighting[face].Styles);
            rectangles.Add(default);
            steps.Add(sets > 1 ? StepOf(lightmap.Width) : 0f);

            shelfHeight = Math.Max(shelfHeight, height);
            usedWidth = Math.Max(usedWidth, shelfX + width);
            shelfX += width;
        }

        int atlasWidth = Math.Max(WhiteSize, usedWidth);
        int atlasHeight = Math.Max(WhiteSize, shelfY + shelfHeight);

        // TF2 takes another page of 1024 by 512 for what does not fit; this is one page, so a map with too much light for it gets a wider one:
        // `pl_redwood` packs to 23,801 high at 2048 across (docs/measurements/2026-12-27-b1084-smooth-lightmaps.md).
        if (atlasHeight > LongestSide && maximumWidth <= LongestSide / 2)
        {
            return PackAll(lighting, maximumWidth * 2);
        }

        byte[] pixels = new byte[atlasWidth * atlasHeight * 4];

        // The reserved texels for faces with no baked light: light 2.0, what a full byte times the old overbright gave.
        for (int white = 0; white < WhiteSize * WhiteSize; white++)
        {
            BspLightmaps.Store(pixels.AsSpan((((white / WhiteSize) * atlasWidth) + (white % WhiteSize)) * 4, 4), 510f, 510f, 510f);
        }

        for (int face = 0; face < faces.Length; face++)
        {
            if (faces[face] is not { } placed)
            {
                continue;
            }

            (int x, int y, int setWidth, int height, int _, IReadOnlyList<BspStyleLayer> _) = placed;
            int set = 0;

            // Set 0 first, then each directional set one lightmap further along, which is the
            // order the shader's stepped coordinates expect to find them in.
            foreach (BspLightmap source in
                     new[] { lightmaps[face] }.Concat(lighting[face].Directional))
            {
                ReadOnlySpan<byte> bytes = source.Pixels.Span;

                for (int row = 0; row < height; row++)
                {
                    bytes.Slice(row * setWidth * 4, setWidth * 4)
                        .CopyTo(pixels.AsSpan(
                            (((y + row) * atlasWidth) + x + (set * StepOf(setWidth))) * 4));
                }

                set++;
            }

            CopyEdges(pixels, atlasWidth, placed);

            // **Half a texel in from each edge.** A sample sits at its texel's centre, so a
            // coordinate of exactly 0 or 1 lands on the boundary and bilinear filtering reaches the
            // neighbouring face - a bright seam along every edge in the map.
            rectangles[face] = new AtlasRect(
                (x + 0.5f) / atlasWidth,
                (y + 0.5f) / atlasHeight,
                Math.Max(0f, setWidth - 1f) / atlasWidth,
                Math.Max(0f, height - 1f) / atlasHeight);

            // Held in texels until now so the packing arithmetic stays whole numbers.
            steps[face] = steps[face] / atlasWidth;
        }

        return new LightmapAtlas(atlasWidth, atlasHeight, pixels, rectangles, steps, faces);
    }
}
