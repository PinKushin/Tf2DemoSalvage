using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// The zip a map carries inside itself, holding the materials and models it ships with.
/// </summary>
/// <remarks>
/// **This is where a community map's own content lives.** Of the 211 materials
/// <c>cp_process_final</c> paints its surfaces with, 54 are not in the game's archives at all —
/// they are in lump 40, a zip embedded in the map. A reader that only looks in the game's VPKs
/// draws a quarter of a community map untextured and has no idea it is missing anything.
///
/// **A hand-written zip reader rather than <see cref="ZipArchive"/>, and for a measured reason.**
/// Valve compresses pakfile entries with LZMA — zip method 14 — and .NET refuses it outright:
///
/// <code>
///   System.IO.InvalidDataException: The archive entry was compressed using LZMA
///                                   and is not supported.
/// </code>
///
/// Deflate and stored entries go through the framework; LZMA entries go through the same decoder
/// the compressed BSP lumps use. The zip variant wraps the stream in a small header of its own:
/// two bytes of SDK version, two of property length, then the five property bytes.
///
/// **The pakfile is hostile input (D32).** It comes from whoever built the map, which for a
/// downloaded map is a stranger, so every offset is checked against the lump and every declared
/// size against a cap before anything is allocated.
/// </remarks>
public sealed class PakFile
{
    /// <summary>Index of the pakfile lump.</summary>
    public const int LumpIndex = BspLumpIndex.PakFile;

    /// <summary>Largest file this will extract, in bytes.</summary>
    /// <remarks>
    /// A zip states its own uncompressed size, so that number is the attacker's choice. 128 MB is
    /// far above any real material or model and well below anything that hurts.
    /// </remarks>
    private const int MaximumEntryBytes = 128 * 1024 * 1024;

    private const uint CentralDirectorySignature = 0x02014B50;
    private const uint EndOfCentralDirectorySignature = 0x06054B50;
    private const uint LocalHeaderSignature = 0x04034B50;

    private const ushort MethodStored = 0;
    private const ushort MethodDeflate = 8;
    private const ushort MethodLzma = 14;

    /// <summary>Reads <c>length</c> bytes of the zip at <c>at</c>, both already checked against <see cref="_length"/>.</summary>
    private readonly Func<long, int, ReadOnlyMemory<byte>> _slice;
    private readonly long _length;
    private readonly Dictionary<string, PakEntry> _entries;

    private PakFile(ReadOnlyMemory<byte> zip, Dictionary<string, PakEntry> entries)
        : this((at, length) => zip.Slice((int)at, length), zip.Length, entries, directoryBytes: 0)
    {
    }

    private PakFile(
        Func<long, int, ReadOnlyMemory<byte>> slice, long length, Dictionary<string, PakEntry> entries, long directoryBytes)
    {
        _slice = slice;
        _length = length;
        _entries = entries;
        DirectoryBytes = directoryBytes;
    }

    /// <summary>How many files the pakfile holds.</summary>
    public int Count => _entries.Count;

    /// <summary>The lump's size in bytes: the whole zip.</summary>
    public long LumpBytes => _length;

    /// <summary>
    /// The central directory's size as <see cref="ReadDirectory"/> read it — the bytes it took to list the pakfile; 0 for
    /// a pakfile read whole.
    /// </summary>
    public long DirectoryBytes { get; }

    /// <summary>Every path inside it.</summary>
    public IEnumerable<string> Paths => _entries.Keys;

    /// <summary>Reads the pakfile out of a map.</summary>
    /// <param name="file">The map's bytes.</param>
    /// <returns>The pakfile, which may be empty.</returns>
    /// <exception cref="InvalidDataException">The lump is not a readable zip.</exception>
    public static PakFile ReadFrom(ReadOnlyMemory<byte> file)
    {
        BspHeader header = BspHeader.Parse(file.Span);

        return Read(BspLumpData.Read(file, header.Lump(LumpIndex)));
    }

    /// <summary>Reads a zip.</summary>
    /// <param name="zip">The zip's bytes.</param>
    /// <returns>The pakfile.</returns>
    /// <exception cref="InvalidDataException">The bytes are not a readable zip.</exception>
    public static PakFile Read(ReadOnlyMemory<byte> zip)
    {
        Dictionary<string, PakEntry> entries = new(StringComparer.OrdinalIgnoreCase);

        if (zip.Length < 22)
        {
            // Too short to hold an end-of-central-directory record, so there is nothing in it.
            return new PakFile(zip, entries);
        }

        ReadOnlySpan<byte> span = zip.Span;
        int end = FindEndOfCentralDirectory(span);

        if (end < 0)
        {
            return new PakFile(zip, entries);
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(span[(end + 10)..]);
        int start = (int)BinaryPrimitives.ReadUInt32LittleEndian(span[(end + 16)..]);

        return new PakFile(zip, Entries(span, start, count));
    }

    /// <summary>
    /// Lists a map's pakfile from its file, reading only the BSP header, the zip's end record and its central directory;
    /// each entry is read from the file when it is asked for (B873 part 2).
    /// </summary>
    /// <param name="mapFile">The map's path.</param>
    /// <param name="most">The most bytes the map may have.</param>
    /// <returns>The pakfile, which may be empty.</returns>
    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="InvalidDataException">The header or the lump does not fit the file, or the map is past <paramref name="most"/>.</exception>
    /// <remarks>
    /// **What the engine has before any entity packet**: the client loads the level, and mounts its pakfile at the head of
    /// <c>"GAME"</c> (<see cref="AheadOf"/>), while it signs on — before the first entity update — so every model it sets
    /// is read through it. A whole lump runs to tens of megabytes on a custom map; the directory averages 263 KB over the 151
    /// installed maps that pack a model (223 KB over all 242) and reaches 699 KB
    /// (`docs/measurements/2026-11-26-b873-pakfile-models.md`). An LZMA-compressed lump has no directory without decompressing
    /// it, so that one is read whole (<see cref="ReadWhole"/>) — none of the 242, measured.
    ///
    /// **A directory that does not fit is <see cref="Rejected"/>, never silent** (B873 review 2): a downloaded map is
    /// untrusted, and an empty listing with no reason reads as a map that packs nothing.
    /// </remarks>
    public static PakFile ReadDirectory(string mapFile, int most = FileLimits.Map)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mapFile);

        using FileStream file = File.OpenRead(mapFile);
        FileLimits.Check(mapFile, file.Length, most);
        byte[] headerBytes = ReadAt(file, 0, BspHeader.SizeBytes);
        // Every lump is validated against the file's length there, the pakfile's included.
        BspLump lump = BspHeader.Parse(headerBytes, file.Length).Lump(LumpIndex);

        Dictionary<string, PakEntry> none = new(StringComparer.OrdinalIgnoreCase);

        if (lump.Length < 22)
        {
            return new PakFile(ReadOnlyMemory<byte>.Empty, none);
        }

        if (ReadAt(file, lump.Offset, 4).AsSpan().SequenceEqual("LZMA"u8))
        {
            byte[] raw = ReadAt(file, lump.Offset, lump.Length);
            PakFile whole = Read(BspLumpData.Read(raw, new BspLump(0, raw.Length, lump.Version)));

            whole.ReadWhole = true;
            return whole;
        }

        int tailLength = Math.Min(lump.Length, 22 + 0xFFFF);
        byte[] tail = ReadAt(file, (long)lump.Offset + lump.Length - tailLength, tailLength);
        int end = FindEndOfCentralDirectory(tail);
        long offset = lump.Offset;
        long length = lump.Length;

        Func<long, int, ReadOnlyMemory<byte>> slice = (at, count) =>
        {
            using FileStream entry = File.OpenRead(mapFile);

            return ReadAt(entry, offset + at, count);
        };

        if (end < 0)
        {
            return new PakFile(slice, length, none, directoryBytes: 0)
            {
                Rejected = "no end-of-central-directory record in the pakfile lump's last 64 KB",
            };
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 12));
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));

        if ((long)start + size > length)
        {
            return new PakFile(slice, length, none, directoryBytes: 0)
            {
                Rejected = string.Create(
                    CultureInfo.InvariantCulture,
                    $"the central directory claims {size:N0} bytes at {start:N0} of a {length:N0}-byte lump"),
            };
        }

        byte[] directory = ReadAt(file, offset + start, (int)size);
        Dictionary<string, PakEntry> entries = Entries(directory, 0, count, out int walked);

        return new PakFile(slice, length, entries, size)
        {
            Rejected = walked < count
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"the central directory names {count:N0} entries and its {size:N0} bytes hold {walked:N0}")
                : null,
        };
    }

    /// <summary>
    /// Whether <see cref="ReadDirectory"/> read the whole lump — an LZMA-compressed one, which has no directory without
    /// decompressing it — rather than its directory alone; an instrument, set where the read was chosen (B873 review 3).
    /// </summary>
    public bool ReadWhole { get; private set; }

    /// <summary>
    /// Why <see cref="ReadDirectory"/> listed less than the zip claims, or null when it listed all of it: no end record, a
    /// directory past the lump, or one whose bytes stop before its count of entries.
    /// </summary>
    public string? Rejected { get; private init; }

    /// <summary>Reads exactly <paramref name="count"/> bytes at <paramref name="at"/>.</summary>
    private static byte[] ReadAt(FileStream file, long at, int count)
    {
        byte[] bytes = new byte[count];

        file.Position = at;
        file.ReadExactly(bytes);

        return bytes;
    }

    /// <summary>The central directory's entries, from <paramref name="start"/> in <paramref name="span"/>.</summary>
    private static Dictionary<string, PakEntry> Entries(ReadOnlySpan<byte> span, int start, int count) =>
        Entries(span, start, count, out _);

    /// <summary>The same, saying how many of <paramref name="count"/> records the bytes held.</summary>
    private static Dictionary<string, PakEntry> Entries(ReadOnlySpan<byte> span, int start, int count, out int walked)
    {
        Dictionary<string, PakEntry> entries = new(StringComparer.OrdinalIgnoreCase);
        int at = start;

        for (walked = 0; walked < count; walked++)
        {
            // Subtracted, never added: the zip's own number for its start can be next to the largest int.
            if (at < 0 || at > span.Length - 46 ||
                BinaryPrimitives.ReadUInt32LittleEndian(span[at..]) != CentralDirectorySignature)
            {
                break;
            }

            ushort method = BinaryPrimitives.ReadUInt16LittleEndian(span[(at + 10)..]);
            uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 20)..]);
            uint uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 24)..]);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(span[(at + 28)..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(span[(at + 30)..]);
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(span[(at + 32)..]);
            uint localHeader = BinaryPrimitives.ReadUInt32LittleEndian(span[(at + 42)..]);

            if (nameLength > span.Length - 46 - at)
            {
                break;
            }

            // UTF-8: community maps carry non-English asset paths.
            string name = Encoding.UTF8.GetString(span.Slice(at + 46, nameLength));

            if (name.Length > 0 && !name.EndsWith('/'))
            {
                entries[Normalise(name)] = new PakEntry(method, localHeader, compressed, uncompressed);
            }

            at += 46 + nameLength + extraLength + commentLength;
        }

        return entries;
    }

    /// <summary>Whether the pakfile holds a path.</summary>
    /// <param name="path">Path inside the zip.</param>
    /// <returns>Whether it is there.</returns>
    public bool Contains(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return _entries.ContainsKey(Normalise(path));
    }

    /// <summary>The level's <c>"GAME"</c> search path: this pakfile first, then <paramref name="game"/>.</summary>
    /// <param name="game">Opens a file from the install, or answers null when absent.</param>
    /// <returns>A reader that tries this pakfile, then the install.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="game"/> is null.</exception>
    /// <remarks>
    /// **One place for the order, because every per-level reader needs the same one** (B465 soundscapes, B485 sounds
    /// and level sound scripts): the engine mounts the loaded map's pakfile at the head of <c>"GAME"</c>, so a file the
    /// map ships shadows the install's copy and a file only the map ships extends it.
    /// </remarks>
    public Func<string, byte[]?> AheadOf(Func<string, byte[]?> game)
    {
        ArgumentNullException.ThrowIfNull(game);

        return path => ReadFile(path) ?? game(path);
    }

    /// <summary>Extracts a file.</summary>
    /// <param name="path">Path inside the zip.</param>
    /// <returns>The file's bytes, or null if it is not there.</returns>
    /// <exception cref="InvalidDataException">The entry is malformed or too large.</exception>
    public byte[]? ReadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!_entries.TryGetValue(Normalise(path), out PakEntry entry))
        {
            return null;
        }

        if (entry.Uncompressed > MaximumEntryBytes)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"'{path}' declares {entry.Uncompressed:N0} bytes, beyond the " +
                $"{MaximumEntryBytes:N0}-byte limit."));

            // Stryker restore all
        }

        long at = entry.LocalHeader;

        if (at + 30 > _length ||
            BinaryPrimitives.ReadUInt32LittleEndian(_slice(at, 4).Span) != LocalHeaderSignature)
        {
            throw new InvalidDataException($"'{path}' does not start with a local file header.");
        }

        // The local header repeats the name and extra lengths, and they are NOT required to match
        // the central directory's - the data starts after the local copies.
        ReadOnlySpan<byte> local = _slice(at, 30).Span;
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(local[26..]);
        int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(local[28..]);
        long data = at + 30 + nameLength + extraLength;

        if (data + entry.Compressed > _length)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"'{path}' claims {entry.Compressed:N0} bytes at {data} of a {_length:N0}-byte zip."));

            // Stryker restore all
        }

        ReadOnlyMemory<byte> payload = _slice(data, (int)entry.Compressed);

        return entry.Method switch
        {
            MethodStored when entry.Compressed != entry.Uncompressed =>
                throw new InvalidDataException($"'{path}' is stored whole and declares two sizes."),
            MethodStored => payload.ToArray(),
            MethodDeflate => Inflate(payload, (int)entry.Uncompressed),
            MethodLzma => Unpack(payload, (int)entry.Uncompressed),
            _ => throw new InvalidDataException(
                $"'{path}' uses zip compression method {entry.Method}, which is not supported."),
        };
    }

    /// <remarks>No further than the size declared, which is what <see cref="MaximumEntryBytes"/> was asked of: a map is a stranger's file (D32, B1045).</remarks>
    private static byte[] Inflate(ReadOnlyMemory<byte> payload, int size)
    {
        // Deflate makes at most 1,032 bytes of one, so a few bytes that declare a hundred million are refused before there is room made for them.
        if (size > (payload.Length + 1L) * 1032)
        {
            throw new InvalidDataException($"A deflated zip entry of {payload.Length} bytes cannot hold the {size} it declares.");
        }

        using MemoryStream source = new(payload.ToArray(), writable: false);
        using DeflateStream stream = new(source, CompressionMode.Decompress);
        byte[] output = new byte[size];

        if (stream.ReadAtLeast(output, size, throwOnEndOfStream: false) != size || stream.ReadByte() >= 0)
        {
            throw new InvalidDataException($"A deflated zip entry is not the {size.ToString("N0", CultureInfo.InvariantCulture)} bytes it declares.");
        }

        return output;
    }

    /// <summary>Decompresses a zip LZMA entry.</summary>
    /// <remarks>
    /// The zip variant is the raw LZMA stream behind a four-byte preamble: two bytes of SDK
    /// version, then a two-byte property length which is always five. That preamble is why feeding
    /// the entry straight to an LZMA decoder produces nonsense rather than an error.
    /// </remarks>
    private static byte[] Unpack(ReadOnlyMemory<byte> payload, int size)
    {
        const int PreambleBytes = 4;
        const int PropertyBytes = 5;

        if (payload.Length < PreambleBytes + PropertyBytes)
        {
            throw new InvalidDataException(
                $"An LZMA zip entry needs {PreambleBytes + PropertyBytes} bytes of header.");
        }

        int properties = BinaryPrimitives.ReadUInt16LittleEndian(payload.Span[2..]);

        if (properties != PropertyBytes)
        {
            throw new InvalidDataException(
                $"An LZMA zip entry declares {properties} property bytes rather than {PropertyBytes}.");
        }

        return ValveLzma.Decode(
            payload.Span.Slice(PreambleBytes, PropertyBytes),
            payload.Span[(PreambleBytes + PropertyBytes)..],
            size);
    }

    /// <summary>Finds the end-of-central-directory record, which is at the end of the file.</summary>
    /// <remarks>
    /// Scanned backwards because the record carries a variable-length comment after it, so its
    /// position is not fixed. The comment can be 64 KB, which bounds the search.
    /// </remarks>
    private static int FindEndOfCentralDirectory(ReadOnlySpan<byte> span)
    {
        int earliest = Math.Max(0, span.Length - 22 - 0xFFFF);

        for (int at = span.Length - 22; at >= earliest; at--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(span[at..]) == EndOfCentralDirectorySignature)
            {
                return at;
            }
        }

        return -1;
    }

    /// <remarks>
    /// An open's `V_RemoveDotSlashes` too, as <see cref="GameArchives"/> has it: a panel asks for `vgui/../hud/x` (B1350). Asked first whether there is a `..` at
    /// all, for a map load looks up thousands.
    /// </remarks>
    private static string Normalise(string path) =>
        ((path.Contains("..", StringComparison.Ordinal) ? GameArchives.RemoveDotSlashes(path) : null) ?? path).Replace('\\', '/').Trim('/').ToUpperInvariant();

    private readonly record struct PakEntry(
        ushort Method, uint LocalHeader, uint Compressed, uint Uncompressed);
}
