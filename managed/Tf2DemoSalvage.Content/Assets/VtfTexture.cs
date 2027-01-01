using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Pixel formats a VTF stores its images in.</summary>
/// <remarks>
/// Valve's full list is longer; these are the ones TF2's world materials actually use. An unknown
/// format is reported rather than guessed, because a wrong guess decodes to plausible colours.
/// </remarks>
public enum VtfFormat
{
    /// <summary>Not a format this reader understands.</summary>
    Unknown = -2,

    /// <summary>No image at this slot.</summary>
    None = -1,

    /// <summary>32-bit RGBA.</summary>
    Rgba8888 = 0,

    /// <summary>32-bit ABGR: 78 of the installed textures, map signs and menu thumbnails among them (B977).</summary>
    Abgr8888 = 1,

    /// <summary>24-bit RGB.</summary>
    Rgb888 = 2,

    /// <summary>24-bit BGR.</summary>
    Bgr888 = 3,

    /// <summary>8 bits of luminance, opaque.</summary>
    I8 = 5,

    /// <summary>8 bits of alpha, black.</summary>
    A8 = 8,

    /// <summary>24-bit RGB with pure blue as a transparency key — five of TF2's sky faces (B461).</summary>
    Rgb888BlueScreen = 9,

    /// <summary>24-bit BGR with pure blue as a transparency key.</summary>
    Bgr888BlueScreen = 10,

    /// <summary>32-bit BGRA.</summary>
    Bgra8888 = 12,

    /// <summary>Block compressed, 4 bits per pixel, one-bit alpha.</summary>
    Dxt1 = 13,

    /// <summary>Block compressed, 8 bits per pixel, explicit alpha.</summary>
    Dxt3 = 14,

    /// <summary>Block compressed, 8 bits per pixel, interpolated alpha.</summary>
    Dxt5 = 15,

    /// <summary>32-bit BGR whose fourth byte is nothing: two of TF2's own skies (B977).</summary>
    Bgrx8888 = 16,

    /// <summary>16-bit BGR, blue in the low five bits (`BGR565_t`, imageformat.h).</summary>
    Bgr565 = 17,

    /// <summary>DXT1 with one bit of alpha.</summary>
    /// <remarks>
    /// **This was 26, and 26 is <c>IMAGE_FORMAT_UVLX8888</c>.** The real value is 20, counted by
    /// position in <c>public/bitmap/imageformat.h</c> — the enum assigns a number to only two of its
    /// forty members, so every other format is defined by where it sits in the list and cannot be
    /// checked by reading one line.
    ///
    /// The error cost both directions. A VTF declaring 20 — a genuine DXT1-with-alpha texture — fell
    /// through to <c>Unknown</c> and was reported unsupported, so the surface went untextured. A VTF
    /// declaring 26 would have had a 32-bit uncompressed image decoded as 4-bit block compression,
    /// which is not a subtle difference but is also not an error.
    ///
    /// Found by <c>ImageFormatConformanceTests</c> the first time it ran.
    /// </remarks>
    Dxt1OneBitAlpha = 20,

    /// <summary>Four half floats a texel, linear light: the format of an HDR cubemap bake.</summary>
    /// <remarks>
    /// **What TF2 reflects at its default `mat_hdr_level 2`**: vbsp packs `c&lt;x&gt;_&lt;y&gt;_&lt;z&gt;.hdr.vtf` beside the LDR
    /// bake, and this is its format (`pak` probe, `koth_harvest_final`). Kept as bytes for the GPU, which samples
    /// half floats natively, as DXT is (B149).
    /// </remarks>
    Rgba16161616F = 24,
}

/// <summary>
/// Reads a Valve Texture File, compressed for the GPU or expanded to RGBA.
/// </summary>
/// <remarks>
/// **The game's own textures, at the game's own resolution.** A VTF holds a mip chain, smallest
/// first, and the renderer picks a level: full size for a close camera, a smaller mip for an
/// overhead view of a whole map. That choice is what makes drawing 13,000 textured faces
/// affordable, and it is Valve's own data doing the work rather than anything downsampled here.
///
/// <code>
///   header: "VTF\0", version, headerSize, width, height, flags, frames,
///           firstFrame, reflectivity, bumpScale, highResFormat, mipCount,
///           lowResFormat, lowResWidth, lowResHeight
///   then:   the low-res thumbnail, then every mip of every frame, SMALLEST FIRST
/// </code>
///
/// **Mips are stored smallest first, and that ordering is the thing to get right.** Reading the
/// data at the start of the image section gives a 1x1 texture that decodes perfectly and looks
/// like a solid colour — an error that produces a picture rather than an exception.
///
/// **There are two ways in, and the difference is who is going to look at the pixels.**
/// <see cref="VtfTexture.Read"/> keeps DXT compressed and hands the blocks over;
/// <see cref="VtfTexture.Decode(System.ReadOnlyMemory{byte},int,int,int)"/> expands them to RGBA for a
/// caller that needs texels.
///
/// **This file used to say the compressed path was "a later optimisation" and that the decode "runs
/// once per texture", and both parts of that were wrong (B149).** It runs once per texture per
/// *load*, and a map load is 3,208 of them — 16.87 s of CPU measured on one `cp_badlands` open,
/// which was essentially the whole load time. DXT1/3/5 are BC1/2/3, a format Direct3D sample
/// natively, so the expansion produced something four to eight times larger to upload and bought
/// nothing on the way.
/// </remarks>
public sealed class VtfTexture
{
    /// <summary>The four bytes a VTF starts with.</summary>
    private static ReadOnlySpan<byte> Magic => "VTF\0"u8;

    /// <summary>The bit that marks a texture as a self-shadowing bump map.</summary>
    /// <remarks>
    /// <c>TEXTUREFLAGS_SSBUMP</c> from <c>src/public/vtf/vtf.h</c>.
    /// </remarks>
    internal const uint SelfShadowBumpFlag = 0x08000000;

    /// <summary>The bit that marks a texture as a cubemap.</summary>
    /// <remarks><c>TEXTUREFLAGS_ENVMAP</c>, <c>vtf.h:53</c>.</remarks>
    internal const uint EnvmapFlag = 0x00004000;

    /// <summary>Faces a cubemap stores, the seventh being a fallback spheremap.</summary>
    /// <remarks>
    /// **Seven, not six**, and <c>vtf.h:147</c> says so in as many words:
    ///
    /// <code>
    /// CUBEMAP_FACE_SPHEREMAP,   // This is the fallback for low-end
    /// // NOTE: Cubemaps have *7* faces; the 7th is the fallback spheremap
    /// </code>
    ///
    /// That comment is old enough to be worth checking rather than trusting — the spheremap served
    /// hardware that has not shipped in twenty years — so it was confirmed by arithmetic on real
    /// files. All 43 baked cubemaps of cp_process_final divide exactly by seven faces and leave a
    /// remainder on six, in both the LDR and HDR bakes.
    ///
    /// The seventh is not a cube face and must be dropped before upload; six read as seven, or the
    /// reverse, puts every offset wrong and assembles a reflection out of parts of the wrong
    /// images.
    /// </remarks>
    public const int CubeFaceCount = 7;

    private VtfTexture(
        int width,
        int height,
        (int Width, int Height) mapping,
        VtfFormat format,
        int mipCount,
        byte[] pixels,
        int level,
        uint flags,
        IReadOnlyList<ReadOnlyMemory<byte>> levels,
        int frameCount = 1,
        int frame = 0,
        VtfFormat lowResolutionFormat = VtfFormat.None,
        int lowResolutionWidth = 0,
        int lowResolutionHeight = 0,
        byte[]? lowResolutionPixels = null)
    {
        Width = width;
        Height = height;
        (MappingWidth, MappingHeight) = mapping;
        Format = format;
        MipCount = mipCount;
        Pixels = pixels;
        Level = level;
        Flags = flags;
        Levels = levels;
        FrameCount = frameCount;
        Frame = frame;
        LowResolutionFormat = lowResolutionFormat;
        LowResolutionWidth = lowResolutionWidth;
        LowResolutionHeight = lowResolutionHeight;
        LowResolutionPixels = lowResolutionPixels ?? [];
    }

    /// <summary>
    /// The texture manager's <c>error</c> texture as a decoded VTF (<see cref="ErrorTexture"/>), which <c>FindTexture</c>
    /// answers for a texture that does not load (B714): 32 × 32 RGBA, one level, its flags as created and as
    /// <c>InitProceduralTexture</c> completes them (<c>NOMIP | SINGLECOPY | PROCEDURAL | EIGHTBITALPHA</c>).
    /// </summary>
    /// <returns>A fresh instance, marked <see cref="IsError"/>.</returns>
    public static VtfTexture Error()
    {
        byte[] pixels = ErrorTexture.Rgba();

        return new VtfTexture(
            ErrorTexture.Size,
            ErrorTexture.Size,
            (ErrorTexture.Size, ErrorTexture.Size),
            VtfFormat.Rgba8888,
            1,
            pixels,
            0,
            0x40100u | 0x800u | 0x2000u,
            [pixels])
        {
            IsError = true,
        };
    }

    /// <summary>
    /// A standard texture a shader binds when a material has no base texture: <c>TEXTURE_WHITE</c> or
    /// <c>TEXTURE_BLACK</c>, 1 × 1 BGRX (<c>materialsystem.dll</c> <c>0x1800550e0</c>, format 0x10), so no alpha flag.
    /// </summary>
    /// <param name="level">255 for white, 0 for black.</param>
    /// <returns>The texture.</returns>
    public static VtfTexture Standard(byte level)
    {
        byte[] pixels = [level, level, level, 255];

        return new VtfTexture(1, 1, (1, 1), VtfFormat.Rgba8888, 1, pixels, 0, 0u, [pixels]);
    }

    /// <summary>Whether this is <see cref="Error"/>, standing in for a texture that did not load.</summary>
    public bool IsError { get; private init; }

    /// <summary>Format the thumbnail is stored in, or <see cref="VtfFormat.None"/> when absent.</summary>
    /// <remarks>
    /// **Always DXT1 in practice, and the reader depends on it.** The skip past the thumbnail is
    /// sized as DXT1 unconditionally, so a file storing one in any other format would put every mip
    /// after it at the wrong offset — a picture assembled from the wrong bytes rather than an error.
    /// `VtfLowResolutionConformanceTests` checks that against shipped textures rather than leaving
    /// it on a comment.
    /// </remarks>
    public VtfFormat LowResolutionFormat { get; }

    /// <summary>Width of the thumbnail, from <c>lowResImageWidth</c>.</summary>
    public int LowResolutionWidth { get; }

    /// <summary>Height of the thumbnail, from <c>lowResImageHeight</c>.</summary>
    public int LowResolutionHeight { get; }

    /// <summary>The thumbnail decoded to RGBA, or empty when the file carries none.</summary>
    /// <remarks>
    /// What <c>mat_showlowresimage</c> draws in place of the texture. Empty rather than null so a
    /// caller can bind it without a branch, and so "no thumbnail" reads as nothing to draw rather
    /// than as a failure — a VTF is allowed not to have one.
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1819:Properties should not return arrays",
        Justification = "Uploaded to the GPU like Pixels, and for the same reason: a defensive " +
                        "copy would exist only to be copied again into a texture.")]
    public byte[] LowResolutionPixels { get; }

    /// <summary>Width of the decoded image.</summary>
    public int Width { get; }

    /// <summary>Height of the decoded image.</summary>
    public int Height { get; }

    /// <summary>The header's own width, whichever level was decoded — <c>GetMappingWidth</c> (B390).</summary>
    /// <remarks>
    /// **Two sizes, because the engine keeps two.** In TF2's x64 `materialsystem.dll`,
    /// `SLoadTextureBitsFromFile` reads the header alone, with no mips skipped, and copies its width,
    /// height, mip count and depth into `CTexture`'s mapping dimensions; `GetMappingWidth` returns that
    /// field and `GetActualWidth` a different one, the size that survived the skip. `CEngineSprite::Init`
    /// sizes a sprite by the MAPPING width (`spritemodel.cpp:294`), so a sprite stays the same size in
    /// the world at every texture quality.
    ///
    /// **Carried, never derived.** <c>Width &lt;&lt; Level</c> recovers it only for a power of two: a
    /// 6x3 file's level 1 is 3x1, and shifting back gives 6x2.
    /// </remarks>
    public int MappingWidth { get; }

    /// <summary>The header's own height; see <see cref="MappingWidth"/>.</summary>
    public int MappingHeight { get; }

    /// <summary>Format the image was stored in.</summary>
    public VtfFormat Format { get; }

    /// <summary>How many mip levels the file holds.</summary>
    public int MipCount { get; }

    /// <summary>Which mip was decoded; 0 is full size.</summary>
    public int Level { get; }

    /// <summary>How many animation frames the file holds; 1 for a still texture (B338).</summary>
    /// <remarks>
    /// **The header's <c>numFrames</c>, which this reader has always read and never exposed.** It
    /// was needed for the offset arithmetic — a mip stores every frame before the next mip — and
    /// the value itself was dropped, so a caller could not tell an animated texture from a still
    /// one.
    ///
    /// **`CBaseAnimatedTextureProxy` needs it and asks the texture for it**:
    /// `int numFrames = pTexture->GetNumAnimationFrames();`, and it refuses to run when that is
    /// zero or less (`baseanimatedtextureproxy.cpp:93`). The frame it computes is taken modulo this.
    /// </remarks>
    public int FrameCount { get; }

    /// <summary>Which animation frame was decoded; 0 unless one was asked for.</summary>
    public int Frame { get; }

    /// <summary>The header's flags word, as written.</summary>
    /// <remarks>
    /// Kept whole rather than unpacked into properties. The clamp, border, point and no-mip bits choose the sampler the
    /// texture is read through, and the renderer reads them from here (B1003).
    /// </remarks>
    public uint Flags { get; }

    /// <summary>`TEXTUREFLAGS_NOMIP` (`vtf.h`).</summary>
    public const uint NoMip = 0x100;

    /// <summary>The size the file asks to be held to, its `LOD` resource: an exponent of 2 for each side, or (0, 0) for none (B1262).</summary>
    public (byte Width, byte Height) SizeLimit { get; private init; }

    /// <summary>`TEXTUREFLAGS_NOLOD` (`vtf.h`).</summary>
    private const uint NoLodFlag = 0x200;

    /// <summary>`mat_picmip`'s lowest (`materialsystem.dll` `0x180001bb0`: 0 by default, from -10 to 4).</summary>
    public const int LowestPicmip = -10;

    /// <summary>`mat_picmip`'s highest.</summary>
    public const int HighestPicmip = 4;

    /// <summary>How many of a file's largest levels the engine leaves out (B1262).</summary>
    /// <param name="width">The file's width.</param>
    /// <param name="height">Its height.</param>
    /// <param name="limit">The file's `LOD` resource, two exponents of 2; (0, 0) for none.</param>
    /// <param name="flags">The VTF's flags word.</param>
    /// <param name="picmip">`mat_picmip`.</param>
    /// <returns>The count, 0 for the whole file.</returns>
    /// <remarks>
    /// <c>CTexture</c>'s size computation (`materialsystem.dll` of 2026-12-16, `0x1800381d0`), before it counts the levels
    /// (<see cref="LevelsOnDevice"/>): the size the file's resource says, then a halving for each `mat_picmip` above 0 while both sides are over
    /// 4, or a doubling for each below 0 up to where a side is the file's. <c>NOLOD</c> passes over the first two.
    ///
    /// *Not carried*, as neither does anything in TF2 as it ships: a texture's own limit between the two (`+0x4a`), which the exclude lists of a map set
    /// (`//MOD/maps/%s_exclude.lst`; TF2 has four) only under the cheat `mat_excludetextures 1`; and the exponents added by name (`0x180102680`), which the developers'
    /// `mat_texture_list_txlod_sync` keeps for a session. The card's own limit comes last, and no texture of TF2's is over it.
    /// </remarks>
    public static int LevelsLeftOut(int width, int height, (byte Width, byte Height) limit, uint flags, int picmip)
    {
        bool bound = (flags & NoLodFlag) == 0;
        (int wide, int tall) = bound && limit is { Width: > 0 and < 31, Height: > 0 and < 31 }
            ? (Math.Min(width, 1 << limit.Width), Math.Min(height, 1 << limit.Height))
            : (width, height);

        for (int step = 0; step < picmip && bound && wide > 4 && tall > 4; step++)
        {
            (wide, tall) = (wide >> 1, tall >> 1);
        }

        for (int step = 0; step < -picmip && wide < width && tall < height; step++)
        {
            (wide, tall) = (wide * 2, tall * 2);
        }

        int leftOut = 0;

        while (width >> leftOut > wide || height >> leftOut > tall)
        {
            leftOut++;
        }

        return leftOut;
    }

    /// <summary>`TEXTUREFLAGS_ALL_MIPS` (`vtf.h:45`).</summary>
    public const uint AllMips = 0x400;

    /// <summary>How many mip levels the engine puts on the device for a texture of a size (B1256).</summary>
    /// <param name="width">The width of the largest level used.</param>
    /// <param name="height">Its height.</param>
    /// <param name="flags">The VTF's flags word.</param>
    /// <returns>The count, the largest level included.</returns>
    /// <remarks>
    /// **The chain ends with the first level whose smaller side is 32 or less**, unless the texture has <c>ALL_MIPS</c>
    /// (<c>CTexture</c>'s size computation, `materialsystem.dll` of 2026-12-16, `0x1800381d0`): 256 by 256 has four levels, and one
    /// of 32 by 32 has itself alone. So a far fence keeps its wire, where the levels below have none left past the material's
    /// <c>$alphatestreference</c>. *Not carried*: the launch option <c>-forceallmips</c> (`0x180017410`), which gives every texture its whole chain.
    /// </remarks>
    public static int LevelsOnDevice(int width, int height, uint flags)
    {
        if ((flags & NoMip) != 0)
        {
            return 1;
        }

        if ((flags & AllMips) != 0)
        {
            return System.Numerics.BitOperations.Log2((uint)Math.Max(1, Math.Max(width, height))) + 1;
        }

        int levels = 1;

        for (int smaller = Math.Min(width, height); smaller > 32; smaller >>= 1)
        {
            levels++;
        }

        return levels;
    }

    /// <summary>Whether the texture stores cube faces rather than one image.</summary>
    public bool IsCubeMap => (Flags & EnvmapFlag) != 0;

    /// <summary>
    /// <c>ITexture::IsTranslucent</c>: <c>TEXTUREFLAGS_ONEBITALPHA | TEXTUREFLAGS_EIGHTBITALPHA</c> (`vtf.h:49-50`), the
    /// flags vtex sets from the texture's alpha. Read in disassembly of <c>materialsystem.dll</c>: the leaf at
    /// <c>0x18003acd0</c> is <c>( m_nFlags &amp; 0x3000 ) != 0</c>.
    /// </summary>
    public bool HasAlpha => (Flags & AlphaFlags) != 0;

    /// <summary><c>TEXTUREFLAGS_ONEBITALPHA | TEXTUREFLAGS_EIGHTBITALPHA</c>.</summary>
    internal const uint AlphaFlags = 0x00001000 | 0x00002000;

    /// <summary>How many faces the file stores: seven for a cubemap, one otherwise.</summary>
    public int FaceCount => IsCubeMap ? CubeFaceCount : 1;

    /// <summary>Whether the texture is a self-shadowing bump map rather than a colour.</summary>
    /// <remarks>
    /// **This overrides what a material says.** Valve's own helper reads the detail texture's flags
    /// and forces the combine mode to 10 or 11 whatever <c>$detailblendmode</c> asked for:
    ///
    /// <code>
    /// if ( pDetailTexture-&gt;GetFlags() &amp; TEXTUREFLAGS_SSBUMP )
    ///     nDetailBlendMode = hasBump ? 10 : 11;
    /// </code>
    ///
    /// So an absent <c>$detailblendmode</c> does not mean mode 0, and a caller that trusts the
    /// material alone applies a mod2x to what is actually a normal map — a pattern that looks like
    /// grain rather than like a defect.
    /// </remarks>
    public bool IsSelfShadowBump => (Flags & SelfShadowBumpFlag) != 0;

    /// <summary>The decoded image, four bytes per pixel, red first.</summary>
    /// <remarks>
    /// An array rather than a copy-returning property on purpose: this is a megabyte or more per
    /// texture and its whole reason for existing is to be handed to <c>UpdateSubresource</c>.
    /// Copying it defensively would double the cost of the one operation it exists for.
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1819:Properties should not return arrays",
        Justification = "The pixel buffer is uploaded to the GPU; a defensive copy would double the cost.")]
    public byte[] Pixels { get; }

    /// <summary>Whether this texture is DXT, and therefore already in a format the GPU samples.</summary>
    /// <remarks>
    /// DXT1, DXT3 and DXT5 are BC1, BC2 and BC3. Everything else here — `BGR888`, `RGBA8888` and
    /// friends — has no block form and takes the decoding path.
    /// </remarks>
    public bool IsBlockCompressed => Format is
        VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha or VtfFormat.Dxt3 or VtfFormat.Dxt5;

    /// <summary>The compressed mip chain for this face, largest level first.</summary>
    /// <remarks>
    /// **Empty unless <see cref="IsBlockCompressed"/>**, because there is nothing to hand over
    /// otherwise.
    ///
    /// **Largest first, which is the opposite of the file (B149).** A VTF stores the smallest mip
    /// first — level `MipCount - 1` is 1x1 — and Direct3D numbers subresource zero as the top level.
    /// Uploading in file order puts a 1x1 image in as the full-size mip, which draws as a flat
    /// colour over everything and reads like a missing texture rather than a reversed list.
    ///
    /// **The whole chain rather than one level**, because block-compressed textures cannot have
    /// their mips generated on the GPU — `GenerateMips` needs a render target, and BC formats are
    /// not one. Valve's chain is already in the file and already properly filtered, so this is both
    /// the cheap answer and the better-looking one.
    ///
    /// Slices of the caller's file rather than copies: nothing here is mutated, and the point of
    /// the exercise is to stop moving texture bytes around. From <see cref="Frames"/> they are read from the file each time
    /// they are asked for (<see cref="FileLevels"/>).
    /// </remarks>
    public IReadOnlyList<ReadOnlyMemory<byte>> Levels { get; }

    /// <summary>This texture as the renderer wants it: a format and its mip levels.</summary>
    /// <remarks>
    /// **The single shape everything bound for the GPU travels in (B149).** A block format reports
    /// itself and hands over <see cref="Levels"/>; anything widened to RGBA reports
    /// <see cref="VtfFormat.Rgba8888"/> and hands over the one image, because no GPU format matches a
    /// 24-bit VTF and it has to be expanded whatever happens.
    ///
    /// The renderer switches on the format and never asks which of those it got.
    /// </remarks>
    public TextureImage Image
    {
        get
        {
            // Half floats are handed over as blocks are: the GPU samples both as stored.
            if (IsBlockCompressed || (Format is VtfFormat.Rgba16161616F && Levels.Count > 0))
            {
                return new TextureImage(Format, Levels);
            }

            // Still in its file, and widened when it is read (`Frames`).
            if (Levels is FileLevels)
            {
                return new TextureImage(VtfFormat.Rgba8888, Levels);
            }

            if (Pixels.Length > 0)
            {
                return TextureImage.Rgba(Pixels);
            }

            return TextureImage.Rgba(Expand(Levels[0].Span, Format, Width, Height));
        }
    }

    /// <summary>Every frame of a file, each with its levels left in the file until something asks for them (B968).</summary>
    /// <param name="file">The VTF, of which <see cref="HeadBytes"/> are enough and none are kept.</param>
    /// <param name="maximumSize">Largest edge to read, as <see cref="Read"/>.</param>
    /// <param name="reread">Gives the file's bytes again, when a frame's levels are asked for.</param>
    /// <returns>
    /// The frames in order. Fewer than <see cref="FrameCount"/> when the file ends early: a frame past the first that is not
    /// there ends the list, where the first throws.
    /// </returns>
    /// <exception cref="InvalidDataException">The file is not a VTF, or its first frame is not readable.</exception>
    public static IReadOnlyList<VtfTexture> Frames(FileHead file, int maximumSize, FileReader reread)
    {
        ArgumentNullException.ThrowIfNull(reread);

        List<VtfTexture> frames = [Frame(0)];

        for (int frame = 1; frame < frames[0].FrameCount; frame++)
        {
            try
            {
                frames.Add(Frame(frame));
            }
            catch (InvalidDataException)
            {
                // The caller has the count the header claims beside the frames there are.
                break;
            }
        }

        return frames;

        VtfTexture Frame(int frame) => DecodeCore(file, maximumSize, face: 0, expand: false, frame, reread);
    }

    /// <summary>
    /// How much of a file's start holds everything but its images: the header, its resource table and the thumbnail that
    /// follows them. A file laid out otherwise has its thumbnail read from the whole.
    /// </summary>
    public const int HeadBytes = 4096;

    /// <summary>The six cube directions of an <c>$envmap</c> file, left in the file as <see cref="Frames"/> leaves a frame.</summary>
    /// <param name="file">The VTF, of which <see cref="HeadBytes"/> are enough and none are kept.</param>
    /// <param name="maximumSize">Largest edge to read; zero for full size.</param>
    /// <param name="reread">Gives the file's bytes again.</param>
    /// <returns>Six faces in Valve's order.</returns>
    /// <exception cref="InvalidDataException">The file is not a VTF, or a face is not readable.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The file is no cubemap.</exception>
    /// <remarks>
    /// **Six of the seven, in file order.** Valve's face names read RIGHT/LEFT/BACK/FRONT/UP/DOWN
    /// and are misleading; <c>LookDir_t</c> declared beside them gives the real order as
    /// <c>+X, -X, +Y, -Y, +Z, -Z</c>, which is D3D's <c>TextureCube</c> order exactly. The seventh
    /// is a fallback spheremap — a different projection, not a seventh direction — and is dropped.
    ///
    /// One routine for a material's own cubemap and a map's placements: a face order that drifted between them would put a
    /// reflection on backwards for props alone.
    /// </remarks>
    public static IReadOnlyList<VtfTexture> Faces(FileHead file, int maximumSize, FileReader reread)
    {
        ArgumentNullException.ThrowIfNull(reread);

        List<VtfTexture> faces = new(6);

        for (int face = 0; face < 6; face++)
        {
            faces.Add(DecodeCore(file, maximumSize, face, expand: false, frame: 0, reread));
        }

        return faces;
    }

    // Its own method, because a lambda in its caller would share a closure with `file` and so keep it.
    private static Func<Func<int, byte[]>?, IReadOnlyList<ReadOnlyMemory<byte>>> Later(int maximumSize, int face, int frame, FileReader reread) =>
        into => Read(reread(into), maximumSize, face, frame).Image.Levels;

    /// <summary>Reads a texture, keeping DXT blocks compressed for the GPU.</summary>
    /// <param name="file">The VTF's bytes.</param>
    /// <param name="maximumSize">
    /// Largest edge to read; the smallest mip at least this size is chosen. Zero means full size.
    /// </param>
    /// <param name="face">
    /// Which cube face to read, 0 to 6. Ignored for a flat texture, which has only face 0. Face 6
    /// is the fallback spheremap rather than a cube face; see <see cref="CubeFaceCount"/>.
    /// </param>
    /// <returns>
    /// The texture: <see cref="Levels"/> for a block format, <see cref="Pixels"/> for anything else.
    /// </returns>
    /// <exception cref="InvalidDataException">The file is not a VTF, or uses a format not read here.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The face is not one this texture has.</exception>
    /// <remarks>
    /// **What everything bound for the GPU should call (B149).** DXT1/3/5 are BC1/2/3, which Direct3D
    /// samples natively, so expanding them to RGBA first spends time to produce something four to
    /// eight times larger to upload. Measured before this existed: 16.87 s of CPU across 3,208
    /// textures on one `cp_badlands` open.
    ///
    /// **The size limit picks a mip rather than resampling.** Valve already generated the chain, so
    /// asking for a 256-pixel version of a 2048-pixel texture is a smaller read and a smaller
    /// upload, not a downscale of something already paid for.
    ///
    /// Use <see cref="Decode(System.ReadOnlyMemory{byte},int,int,int)"/> when the caller actually needs texels.
    /// </remarks>
    /// <param name="frame">
    /// Which animation frame, 0 for a still texture (B338). Clamped into the file's own frame count
    /// the way <c>CBaseAnimatedTextureProxy</c> takes its frame modulo
    /// <c>GetNumAnimationFrames()</c> — a caller asking past the end gets a real frame rather than
    /// a read off the end of the file.
    /// </param>
    public static VtfTexture Read(
        ReadOnlyMemory<byte> file, int maximumSize = 0, int face = 0, int frame = 0)
    {
        long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            return DecodeCore(FileHead.Whole(file), maximumSize, face, expand: false, frame);
        }
        finally
        {
            System.Threading.Interlocked.Add(
                ref DecodeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - startedAt);
            System.Threading.Interlocked.Increment(ref DecodeCount);
        }
    }

    /// <summary>Reads a texture, expanding it to RGBA even when it is block compressed.</summary>
    /// <param name="file">The VTF's bytes.</param>
    /// <param name="maximumSize">
    /// Largest edge to decode; the smallest mip at least this size is chosen. Zero means full size.
    /// </param>
    /// <param name="face">Which cube face, as <see cref="Read"/>.</param>
    /// <returns>The decoded image, always with <see cref="Pixels"/> filled.</returns>
    /// <remarks>
    /// **For callers that genuinely need pixels on the CPU** — measuring a texture's average colour
    /// against a map's stated reflectivity, or anything that inspects texels. Everything bound for
    /// the GPU should use <see cref="Read"/> instead and hand the blocks over untouched (B149).
    /// </remarks>
    /// <param name="frame">Which animation frame, 0 for a still texture (B338).</param>
    public static VtfTexture Decode(
        ReadOnlyMemory<byte> file, int maximumSize = 0, int face = 0, int frame = 0)
    {
        long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();

        try
        {
            return DecodeCore(FileHead.Whole(file), maximumSize, face, expand: true, frame);
        }
        finally
        {
            System.Threading.Interlocked.Add(
                ref DecodeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - startedAt);
            System.Threading.Interlocked.Increment(ref DecodeCount);
        }
    }

    private static long DecodeTicks;

    private static long DecodeCount;

    /// <summary>How long VTF decoding has taken this run, and over how many textures.</summary>
    /// <remarks>
    /// **Measured because it turned out to be the whole load.** One `cp_badlands` open:
    /// **20.12 s over 3,208 textures**, against a total asset phase of 18.04 s — the two overlap
    /// because decoding also happens inside prop and entity-model loading, but the shape is not in
    /// doubt. Decoding textures is what makes opening a demo slow.
    ///
    /// **And almost all of it is avoidable.** DXT1/3/5 are not an archive format to be unpacked —
    /// they are `BC1`/`BC2`/`BC3`, which Direct3D samples natively. Expanding them to RGBA on the
    /// CPU spends this time to produce something four to eight times larger to upload. The owner
    /// had asked for exactly this to be on the GPU and it was not done:
    ///
    /// > *"i told the AI that was doing the decompressing to unload everything it could on the gpu
    /// > and it must have ignored me … thats fning source SDK and video game dev 101 though"*
    ///
    /// Kept as a permanent counter rather than removed after the measurement, because this is the
    /// number any future change to the texture path has to move.
    /// </remarks>
    public static (double Seconds, long Count) DecodeCost =>
        (DecodeTicks / (double)System.Diagnostics.Stopwatch.Frequency, DecodeCount);

    /// <summary>Where a file says its thumbnail and its pixels are.</summary>
    /// <param name="span">The whole file.</param>
    /// <param name="headerSize">The header's own declared size, used when there is no table.</param>
    /// <returns>The thumbnail's offset, and the images' offset or -1 when the file does not say.</returns>
    /// <remarks>
    /// **Read from source** (`src/public/vtf/vtf.h`): a 7.3 header carries `numResources` at `0x44`
    /// followed by `ResourceEntryInfo { uint32 eType; uint32 resData; }` from `0x50`, and the two
    /// image entries are `VTF_LEGACY_RSRC_LOW_RES_IMAGE` (`0x01`) and `VTF_LEGACY_RSRC_IMAGE`
    /// (`0x30`).
    ///
    /// **The high byte of `eType` is FLAGS, not part of the id.** `RSRCF_HAS_NO_DATA_CHUNK`
    /// (`0x02 &lt;&lt; 24`) means `resData` IS four bytes of data rather than an offset — `smokelit`
    /// stores its CRC and its LOD clamp that way — so matching an id without masking, or following
    /// such an entry as an offset, reads from wherever those four bytes happen to point.
    ///
    /// **Returning -1 rather than a computed guess** when the table has no image entry: a 7.2 file
    /// genuinely has no table and the caller's legacy arithmetic is right for it, while a 7.3 file
    /// that omits the entry is something this reader has never seen and should not invent an answer
    /// for.
    /// </remarks>
    /// <param name="length">The whole file's length.</param>
    private static (int Thumbnail, int Image, (byte Width, byte Height) Limit) Images(ReadOnlySpan<byte> span, int headerSize, long length)
    {
        const int CountAt = 0x44;
        const int EntriesAt = 0x50;

        if (span.Length < EntriesAt || BinaryPrimitives.ReadInt32LittleEndian(span[8..]) < 3)
        {
            return (headerSize, -1, default);
        }

        int resources = BinaryPrimitives.ReadInt32LittleEndian(span[CountAt..]);

        if (resources is < 0 or > 32)
        {
            return (headerSize, -1, default);
        }

        int thumbnail = headerSize;
        int image = -1;
        (byte Width, byte Height) limit = default;

        for (int index = 0; index < resources; index++)
        {
            int at = EntriesAt + (index * 8);

            if (at + 8 > span.Length)
            {
                break;
            }

            uint type = BinaryPrimitives.ReadUInt32LittleEndian(span[at..]);
            uint payload = BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 4)..]);

            // `VTF_RSRC_TEXTURE_LOD_SETTINGS`, 'L' 'O' 'D' (`0x444f4c`): its four bytes are the data (B1262).
            if ((type & 0x00FFFFFF) == 0x444F4C)
            {
                limit = (span[at + 4], span[at + 5]);
                continue;
            }

            // An entry whose data is inline carries no offset to follow.
            if (((type >> 24) & 0x02) != 0 || payload > length)
            {
                continue;
            }

            switch (type & 0x00FFFFFF)
            {
                case 0x01:
                    thumbnail = (int)payload;
                    break;

                case 0x30:
                    image = (int)payload;
                    break;

                default:
                    break;
            }
        }

        return (thumbnail, image, limit);
    }

    private static VtfTexture DecodeCore(
        FileHead head,
        int maximumSize,
        int face,
        bool expand,
        int frame = 0,

        // Gives the whole file; given, the levels are read through it when asked for and the texture keeps none of the file.
        FileReader? reread = null)
    {
        ReadOnlyMemory<byte> file = head.Bytes;
        ReadOnlySpan<byte> span = file.Span;

        if (span.Length < 64 || !span[..4].SequenceEqual(Magic))
        {
            throw new InvalidDataException("This is not a VTF: the file does not start with 'VTF'.");
        }

        int headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[12..]);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(span[16..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(span[18..]);
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
        int frames = BinaryPrimitives.ReadUInt16LittleEndian(span[24..]);

        // **Taken modulo the file's own count, as the proxy takes it** (B338):
        // `int intFrame = ((int)frame) % numFrames;` (`baseanimatedtextureproxy.cpp:110`). A caller
        // asking for frame 40 of a 16-frame texture gets frame 8 rather than a read past the end —
        // and the guard matters because the frame comes from a clock, not from a bound.
        //
        // A file declaring zero frames is treated as one. The engine refuses the proxy outright
        // there (`if ( numFrames <= 0 )`), but this reader is also the one every still texture goes
        // through, and a still texture's own header says 1.
        frame = frames > 0 ? frame % frames : 0;
        VtfFormat format = ToFormat(BinaryPrimitives.ReadInt32LittleEndian(span[52..]));
        int mipCount = span[56];
        VtfFormat lowResFormat = ToFormat(BinaryPrimitives.ReadInt32LittleEndian(span[57..]));
        int lowResWidth = span[61];
        int lowResHeight = span[62];

        if (width <= 0 || height <= 0 || mipCount <= 0)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"A VTF of {width}x{height} with {mipCount} mips is not readable."));

            // Stryker restore all
        }

        if (format is VtfFormat.Unknown)
        {
            throw new InvalidDataException(
                $"VTF pixel format {BinaryPrimitives.ReadInt32LittleEndian(span[52..])} is not supported.");
        }

        // The thumbnail sits between the header and the images, and is always DXT1 when present.
        //
        // **Kept now rather than skipped, because `mat_showlowresimage` draws it** — Valve's own
        // debug view for which image is resident, and a retail cvar rather than a Hammer facility
        // (the string is in the shipped materialsystem.dll; D79). It is the one debug draw that
        // needed data instead of a shader branch, which is why it was last of B153.
        //
        // Decoded eagerly and unconditionally: a thumbnail is at most 16x16, so 1 KiB expanded
        // against a texture measured in megabytes. Deferring it would mean holding the file alive
        // to decode from later, which costs far more than the pixels do.
        // **A 7.3 file says where its images ARE; only 7.2 and below can be computed.** From
        // version 7.3 the header is followed by a resource table, and the images are two entries in
        // it — `VTF_LEGACY_RSRC_LOW_RES_IMAGE` and `VTF_LEGACY_RSRC_IMAGE` (`vtf.h`). Anything else
        // the file carries sits BETWEEN them, so "header, then thumbnail, then pixels" is only true
        // when there is nothing else.
        //
        // **`smokelit.vtf` is the case that proves it and it was drawn wrong for weeks.** Its sheet
        // resource is 1,432 bytes at offset 184 and its pixels start at 1,620; the computed offset
        // lands on the sheet, so the decoder read a table of UV floats as DXT blocks. Mips are
        // stored smallest first, so the LARGEST one is barely shifted — the smoke puffs kept their
        // silhouettes and filled with rainbow noise, which reads as a texture-format bug rather than
        // an offset one and sent this project looking at the DXT decoder (B373).
        (int thumbnailAt, int imageAt, (byte Width, byte Height) limit) = Images(span, headerSize, head.Length);

        int at = thumbnailAt;
        byte[] thumbnail = [];

        if (lowResFormat is not VtfFormat.None && lowResWidth > 0 && lowResHeight > 0)
        {
            int thumbnailBytes = SizeOf(VtfFormat.Dxt1, lowResWidth, lowResHeight);

            // Bounds-checked rather than assumed. A truncated VTF is input here, not a mistake —
            // D32 puts a model inside a downloaded map — and the thumbnail is the first thing after
            // a header whose own size field the file supplied.
            if (at >= 0 && (long)at + thumbnailBytes <= head.Length)
            {
                ReadOnlySpan<byte> holding = at + thumbnailBytes <= span.Length || reread is null ? span : reread(null).Span;

                thumbnail = Expand(
                    holding.Slice(at, thumbnailBytes), VtfFormat.Dxt1, lowResWidth, lowResHeight);
            }

            at += thumbnailBytes;
        }

        // The table's answer wins where it gave one; the computed offset stays the fallback for a
        // 7.2 file, which has no table to ask.
        if (imageAt >= 0)
        {
            at = imageAt;
        }

        // **Seven faces when the envmap flag is set, one otherwise**, and the count multiplies every
        // mip's stride as well as selecting within the chosen one. A reader that skipped mips by
        // frames alone lands six faces early on any cubemap with a chain — 5,220 bytes on a real
        // 32x32 one, and a picture assembled out of the wrong images rather than an error.
        int faces = (flags & EnvmapFlag) != 0 ? CubeFaceCount : 1;

        if (face < 0 || face >= faces)
        {
            // Not clamped: a caller asking for face 7 of seven has an off-by-one, and quietly
            // returning face 6 hides it behind a picture that is merely wrong.
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new ArgumentOutOfRangeException(
                nameof(face),
                face,
                string.Create(CultureInfo.InvariantCulture, $"This VTF has {faces} face(s)."));

            // Stryker restore all
        }

        int level = ChooseLevel(width, height, mipCount, maximumSize);

        // **Smallest mip first.** Level mipCount-1 is 1x1, level 0 is full size, so the wanted
        // level's data sits after every level below it — all of its frames and all of their faces.
        //
        // **The skipped levels are recorded rather than merely counted (B149).** They are this
        // face's smaller mips, and a block-compressed texture needs them: `GenerateMips` cannot
        // build a chain for a BC format, and Valve's chain is already here and already filtered.
        List<ReadOnlyMemory<byte>> smallerLevels = [];
        int smallerHeld = 0;

        for (int smaller = mipCount - 1; smaller > level; smaller--)
        {
            int smallerBytes = SizeOf(format, MipSize(width, smaller), MipSize(height, smaller));

            // Within a mip: frame, then face — the same arithmetic the chosen level uses below. **Without the frame** every
            // frame had frame zero's small mips, so an animated texture stood still wherever it was drawn small (B1376).
            int faceAt = Fits(at + ((((long)frame * faces) + face) * smallerBytes));

            if (faceAt >= 0 && (long)faceAt + smallerBytes <= head.Length)
            {
                smallerHeld++;

                if (reread is null)
                {
                    smallerLevels.Add(file.Slice(faceAt, smallerBytes));
                }
            }

            at = Fits(at + ((long)smallerBytes * frames * faces));
        }

        int levelWidth = MipSize(width, level);
        int levelHeight = MipSize(height, level);
        int bytes = SizeOf(format, levelWidth, levelHeight);

        // **Within one mip: frame, then face** — so a frame's stride is every face of it (B338).
        // This carried the arithmetic with the frame term hardcoded to zero and said so; the
        // 7,027 shipped materials running `AnimatedTexture` are why it is now a parameter.
        at = Fits(at + ((((long)frame * faces) + face) * bytes));

        if (at < 0 || (long)at + bytes > head.Length)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"Mip {level} of a VTF needs {bytes} bytes at {at} in a {head.Length}-byte file."));

            // Stryker restore all
        }

        // Half floats pass through as blocks do: the GPU samples both natively.
        bool blocks = !expand && format is
            VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha or VtfFormat.Dxt3 or VtfFormat.Dxt5 or VtfFormat.Rgba16161616F;

        if (reread is not null)
        {
            // What is widened has the one level.
            return new VtfTexture(
                levelWidth, levelHeight, (width, height), format, mipCount, [], level, flags,
                new FileLevels(blocks ? smallerHeld + 1 : 1, Later(maximumSize, face, frame, reread)),
                frames, frame,
                lowResFormat, lowResWidth, lowResHeight, thumbnail) { SizeLimit = limit };
        }

        if (blocks)
        {
            // **Nothing is expanded, which is the entire point (B149).** The chosen level goes
            // first because Direct3D numbers subresource zero as the top, and the smaller ones
            // follow in the order they were skipped, reversed out of the file's smallest-first
            // layout.
            List<ReadOnlyMemory<byte>> chain = new(smallerLevels.Count + 1) { file.Slice(at, bytes) };

            for (int smaller = smallerLevels.Count - 1; smaller >= 0; smaller--)
            {
                chain.Add(smallerLevels[smaller]);
            }

            return new VtfTexture(
                levelWidth, levelHeight, (width, height), format, mipCount, [], level, flags, chain,
                frames, frame,
                lowResFormat, lowResWidth, lowResHeight, thumbnail) { SizeLimit = limit };
        }

        byte[] pixels = Expand(span.Slice(at, bytes), format, levelWidth, levelHeight);

        return new VtfTexture(
            levelWidth, levelHeight, (width, height), format, mipCount, pixels, level, flags, [],
            frames, frame,
            lowResFormat, lowResWidth, lowResHeight, thumbnail) { SizeLimit = limit };
    }

    /// <summary>Picks the smallest mip whose longest edge still reaches a size.</summary>
    private static int ChooseLevel(int width, int height, int mipCount, int maximumSize)
    {
        if (maximumSize <= 0)
        {
            return 0;
        }

        for (int level = mipCount - 1; level > 0; level--)
        {
            if (Math.Max(MipSize(width, level), MipSize(height, level)) >= maximumSize)
            {
                return level;
            }
        }

        return 0;
    }

    /// <summary>Size of one dimension at a mip level, never below one.</summary>
    private static int MipSize(int size, int level) => Math.Max(1, size >> level);

    private static int SizeOf(VtfFormat format, int width, int height) => Fits(format switch
    {
        VtfFormat.Dxt1 or VtfFormat.Dxt1OneBitAlpha => BlockCount(width, height) * 8,
        VtfFormat.Dxt3 or VtfFormat.Dxt5 => BlockCount(width, height) * 16,
        VtfFormat.Rgba16161616F => (long)width * height * 8,
        VtfFormat.Rgba8888 or VtfFormat.Bgra8888 or VtfFormat.Abgr8888 or VtfFormat.Bgrx8888 => (long)width * height * 4,
        VtfFormat.Bgr565 => (long)width * height * 2,
        VtfFormat.I8 or VtfFormat.A8 => (long)width * height,
        VtfFormat.Rgb888 or VtfFormat.Bgr888 or VtfFormat.Rgb888BlueScreen or VtfFormat.Bgr888BlueScreen => (long)width * height * 3,
        _ => throw new InvalidDataException($"VTF format {format} has no known size."),
    });

    /// <summary>
    /// A size or an offset as an index into a file, or the error for a header that states one no file reaches: 32768 by 32768 at
    /// four bytes is 2³², which wrapped to 0 and let a file of a few bytes pass for it.
    /// </summary>
    private static int Fits(long bytes) =>
        bytes <= int.MaxValue ? (int)bytes : throw new InvalidDataException($"A VTF states {bytes} bytes of image.");

    /// <summary>Blocks in a DXT image; a 1x1 image still costs one whole 4x4 block.</summary>
    private static long BlockCount(int width, int height) =>
        (long)Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4);

    /// <summary>Expands one level of image data to RGBA.</summary>
    /// <param name="source">The stored bytes for one mip level.</param>
    /// <param name="format">What those bytes are.</param>
    /// <param name="width">The level's width.</param>
    /// <param name="height">The level's height.</param>
    /// <returns>Four bytes per pixel, red first.</returns>
    /// <remarks>
    /// **Not part of drawing anything (B149).** The GPU samples DXT natively, so production hands
    /// blocks over untouched; this is for callers that have to read texel values.
    /// </remarks>
    internal static byte[] Expand(
        ReadOnlySpan<byte> source, VtfFormat format, int width, int height)
    {
        byte[] pixels = new byte[Fits((long)width * height * 4)];

        switch (format)
        {
            case VtfFormat.Rgba8888:
                source.CopyTo(pixels);
                break;

            case VtfFormat.Bgra8888:
                for (int index = 0; index < width * height; index++)
                {
                    pixels[(index * 4) + 0] = source[(index * 4) + 2];
                    pixels[(index * 4) + 1] = source[(index * 4) + 1];
                    pixels[(index * 4) + 2] = source[(index * 4) + 0];
                    pixels[(index * 4) + 3] = source[(index * 4) + 3];
                }

                break;

            case VtfFormat.Abgr8888:
            case VtfFormat.Bgrx8888:
            case VtfFormat.Bgr565:
            case VtfFormat.I8:
            case VtfFormat.A8:
                ExpandUncommon(source, format, pixels);
                break;

            case VtfFormat.Rgb888:
            case VtfFormat.Bgr888:
            case VtfFormat.Rgb888BlueScreen:
            case VtfFormat.Bgr888BlueScreen:
                bool swap = format is VtfFormat.Bgr888 or VtfFormat.Bgr888BlueScreen;
                bool keyed = format is VtfFormat.Rgb888BlueScreen or VtfFormat.Bgr888BlueScreen;

                for (int index = 0; index < width * height; index++)
                {
                    byte first = source[(index * 3) + 0];
                    byte third = source[(index * 3) + 2];
                    byte red = swap ? third : first;
                    byte green = source[(index * 3) + 1];
                    byte blue = swap ? first : third;

                    pixels[(index * 4) + 0] = red;
                    pixels[(index * 4) + 1] = green;
                    pixels[(index * 4) + 2] = blue;

                    // The blue screen: pure blue is the transparency key; its colour after the closed bitmap library's
                    // conversion is not known here and is left as stored.
                    pixels[(index * 4) + 3] = keyed && red == 0 && green == 0 && blue == 255 ? (byte)0 : (byte)255;
                }

                break;

            case VtfFormat.Dxt1:
            case VtfFormat.Dxt1OneBitAlpha:
                DecodeDxt(source, pixels, width, height, blockBytes: 8, hasAlphaBlock: false, dxt5: false);
                break;

            case VtfFormat.Dxt3:
                DecodeDxt(source, pixels, width, height, blockBytes: 16, hasAlphaBlock: true, dxt5: false);
                break;

            case VtfFormat.Dxt5:
                DecodeDxt(source, pixels, width, height, blockBytes: 16, hasAlphaBlock: true, dxt5: true);
                break;

            // Linear light clamped to a byte, for a caller reading texels; drawing keeps the halves (Read).
            case VtfFormat.Rgba16161616F:
                for (int channel = 0; channel < width * height * 4; channel++)
                {
                    float linear = (float)BinaryPrimitives.ReadHalfLittleEndian(source[(channel * 2)..]);

                    pixels[channel] = (byte)Math.Clamp(linear * 255f, 0f, 255f);
                }

                break;

            default:
                throw new InvalidDataException($"VTF format {format} cannot be decoded.");
        }

        return pixels;
    }

    /// <summary>Expands DXT blocks into RGBA.</summary>
    /// <remarks>
    /// Each 4x4 block stores two 16-bit endpoint colours and sixteen two-bit indices. DXT1 gets a
    /// one-bit alpha when the first endpoint is not greater than the second, which is why the
    /// comparison decides the interpolation rather than the format alone.
    /// </remarks>
    private static void DecodeDxt(
        ReadOnlySpan<byte> source,
        byte[] pixels,
        int width,
        int height,
        int blockBytes,
        bool hasAlphaBlock,
        bool dxt5)
    {
        int blocksAcross = Math.Max(1, (width + 3) / 4);
        int blocksDown = Math.Max(1, (height + 3) / 4);
        Span<byte> alpha = stackalloc byte[16];
        Span<int> reds = stackalloc int[4];
        Span<int> greens = stackalloc int[4];
        Span<int> blues = stackalloc int[4];
        Span<int> alphas = stackalloc int[4];

        for (int blockY = 0; blockY < blocksDown; blockY++)
        {
            for (int blockX = 0; blockX < blocksAcross; blockX++)
            {
                int at = ((blockY * blocksAcross) + blockX) * blockBytes;
                ReadOnlySpan<byte> block = source.Slice(at, blockBytes);

                alpha.Fill(255);

                if (hasAlphaBlock)
                {
                    ReadAlpha(block[..8], alpha, dxt5);
                    block = block[8..];
                }

                ushort first = BinaryPrimitives.ReadUInt16LittleEndian(block);
                ushort second = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
                uint indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);

                Unpack565(first, out reds[0], out greens[0], out blues[0]);
                Unpack565(second, out reds[1], out greens[1], out blues[1]);
                alphas[0] = 255;
                alphas[1] = 255;

                if (first > second || hasAlphaBlock)
                {
                    reds[2] = ((2 * reds[0]) + reds[1]) / 3;
                    greens[2] = ((2 * greens[0]) + greens[1]) / 3;
                    blues[2] = ((2 * blues[0]) + blues[1]) / 3;
                    reds[3] = (reds[0] + (2 * reds[1])) / 3;
                    greens[3] = (greens[0] + (2 * greens[1])) / 3;
                    blues[3] = (blues[0] + (2 * blues[1])) / 3;
                    alphas[2] = 255;
                    alphas[3] = 255;
                }
                else
                {
                    // The one-bit-alpha form: index 3 is transparent black.
                    reds[2] = (reds[0] + reds[1]) / 2;
                    greens[2] = (greens[0] + greens[1]) / 2;
                    blues[2] = (blues[0] + blues[1]) / 2;
                    alphas[2] = 255;
                    reds[3] = 0;
                    greens[3] = 0;
                    blues[3] = 0;
                    alphas[3] = 0;
                }

                for (int row = 0; row < 4; row++)
                {
                    for (int column = 0; column < 4; column++)
                    {
                        int x = (blockX * 4) + column;
                        int y = (blockY * 4) + row;

                        if (x >= width || y >= height)
                        {
                            // A block at the edge of a non-multiple-of-four image runs past it.
                            continue;
                        }

                        int pixel = (row * 4) + column;
                        int selector = (int)((indices >> (pixel * 2)) & 3);
                        int destination = ((y * width) + x) * 4;

                        pixels[destination + 0] = (byte)reds[selector];
                        pixels[destination + 1] = (byte)greens[selector];
                        pixels[destination + 2] = (byte)blues[selector];
                        pixels[destination + 3] = (byte)Math.Min(alphas[selector], alpha[pixel]);
                    }
                }
            }
        }
    }

    /// <summary>Reads a block's alpha, either four-bit explicit or interpolated.</summary>
    private static void ReadAlpha(ReadOnlySpan<byte> block, Span<byte> alpha, bool dxt5)
    {
        if (!dxt5)
        {
            // DXT3: sixteen four-bit values, expanded to eight bits.
            for (int pixel = 0; pixel < 16; pixel++)
            {
                int nibble = (block[pixel / 2] >> ((pixel % 2) * 4)) & 0xF;
                alpha[pixel] = (byte)((nibble << 4) | nibble);
            }

            return;
        }

        Span<int> table = stackalloc int[8];
        table[0] = block[0];
        table[1] = block[1];

        if (table[0] > table[1])
        {
            for (int step = 1; step < 7; step++)
            {
                table[step + 1] = (((7 - step) * table[0]) + (step * table[1])) / 7;
            }
        }
        else
        {
            for (int step = 1; step < 5; step++)
            {
                table[step + 1] = (((5 - step) * table[0]) + (step * table[1])) / 5;
            }

            table[6] = 0;
            table[7] = 255;
        }

        // Sixteen three-bit indices packed into six bytes, read as two 24-bit runs.
        long packed = block[2] | ((long)block[3] << 8) | ((long)block[4] << 16) |
            ((long)block[5] << 24) | ((long)block[6] << 32) | ((long)block[7] << 40);

        for (int pixel = 0; pixel < 16; pixel++)
        {
            alpha[pixel] = (byte)table[(int)((packed >> (pixel * 3)) & 7)];
        }
    }

    /// <summary>The formats few textures are stored in (B977), each texel's bytes in the order its name gives.</summary>
    private static void ExpandUncommon(ReadOnlySpan<byte> source, VtfFormat format, byte[] pixels)
    {
        for (int index = 0; index < pixels.Length / 4; index++)
        {
            (byte red, byte green, byte blue, byte alpha) = format switch
            {
                VtfFormat.Abgr8888 => (source[(index * 4) + 3], source[(index * 4) + 2], source[(index * 4) + 1], source[index * 4]),
                VtfFormat.Bgrx8888 => (source[(index * 4) + 2], source[(index * 4) + 1], source[index * 4], byte.MaxValue),
                VtfFormat.I8 => (source[index], source[index], source[index], byte.MaxValue),
                VtfFormat.A8 => ((byte)0, (byte)0, (byte)0, source[index]),
                _ => Texel565(BinaryPrimitives.ReadUInt16LittleEndian(source[(index * 2)..])),
            };

            (pixels[index * 4], pixels[(index * 4) + 1], pixels[(index * 4) + 2], pixels[(index * 4) + 3]) = (red, green, blue, alpha);
        }
    }

    private static (byte Red, byte Green, byte Blue, byte Alpha) Texel565(ushort color)
    {
        Unpack565(color, out int red, out int green, out int blue);

        return ((byte)red, (byte)green, (byte)blue, byte.MaxValue);
    }

    private static void Unpack565(ushort colour, out int red, out int green, out int blue)
    {
        // Five and six-bit channels expanded to eight by repeating the high bits, so full-scale
        // values reach 255 rather than 248.
        red = ((colour >> 11) & 0x1F) * 255 / 31;
        green = ((colour >> 5) & 0x3F) * 255 / 63;
        blue = (colour & 0x1F) * 255 / 31;
    }

    private static VtfFormat ToFormat(int value) => value switch
    {
        -1 => VtfFormat.None,
        0 => VtfFormat.Rgba8888,
        (int)VtfFormat.Abgr8888 => VtfFormat.Abgr8888,
        2 => VtfFormat.Rgb888,
        3 => VtfFormat.Bgr888,
        (int)VtfFormat.I8 => VtfFormat.I8,
        (int)VtfFormat.A8 => VtfFormat.A8,
        (int)VtfFormat.Bgrx8888 => VtfFormat.Bgrx8888,
        (int)VtfFormat.Bgr565 => VtfFormat.Bgr565,
        (int)VtfFormat.Rgb888BlueScreen => VtfFormat.Rgb888BlueScreen,
        (int)VtfFormat.Bgr888BlueScreen => VtfFormat.Bgr888BlueScreen,
        12 => VtfFormat.Bgra8888,
        13 => VtfFormat.Dxt1,
        14 => VtfFormat.Dxt3,
        15 => VtfFormat.Dxt5,

        // By the enum rather than by a second literal: this said 26, `IMAGE_FORMAT_UVLX8888`, after the enum was
        // corrected to 20, so a real one-bit-alpha texture was refused and a UVLX one would have decoded as DXT1.
        (int)VtfFormat.Dxt1OneBitAlpha => VtfFormat.Dxt1OneBitAlpha,
        (int)VtfFormat.Rgba16161616F => VtfFormat.Rgba16161616F,
        _ => VtfFormat.Unknown,
    };
}
