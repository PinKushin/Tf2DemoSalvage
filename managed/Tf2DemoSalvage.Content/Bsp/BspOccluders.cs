using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>One flat face of an occluder, <c>doccluderpolydata_t</c> (`public/bspfile.h:547`), its plane and corners looked up (B1229).</summary>
/// <param name="Normal">Its plane's normal: it hides what is behind it from an eye before it.</param>
/// <param name="Distance">Its plane's distance.</param>
/// <param name="Corners">Its corners in order.</param>
public sealed record BspOccluderPolygon(Vector3 Normal, float Distance, IReadOnlyList<Vector3> Corners);

/// <summary>One `func_occluder`, <c>doccluderdata_t</c> (`public/bspfile.h:527`).</summary>
/// <param name="Inactive">`OCCLUDER_FLAGS_INACTIVE`, until its entity says otherwise.</param>
/// <param name="Area">The area whose bit it counts by.</param>
/// <param name="Polygons">Its faces.</param>
public sealed record BspOccluder(bool Inactive, int Area, IReadOnlyList<BspOccluderPolygon> Polygons);

/// <summary>A map's occluders, <c>LUMP_OCCLUSION</c> (B1229).</summary>
/// <remarks>
/// Three counted arrays, one after the other: the occluders, their faces, and the faces' corners as numbers of the map's own (`bspfile.h:523-552`). Its
/// first version has no area, and the engine gives each area 1 (`Mod_LoadOcclusion`, engine.dll x64 of 2026-12-23, <c>0x1801060e0</c>).
/// </remarks>
public static class BspOccluders
{
    /// <summary>`MAX_MAP_OCCLUDERS` and the like are the compiler's; this is ours, against a stranger's file (D32).</summary>
    private const int Most = 1 << 16;

    private const int OccluderStride = 40;
    private const int OccluderStrideV1 = 36;
    private const int PolygonStride = 12;
    private const int PlaneStride = 20;
    private const int VertexStride = 12;
    private const int AreaOfV1 = 1;

    /// <summary>Reads them from a map.</summary>
    /// <param name="file">The whole BSP.</param>
    /// <returns>The occluders by number; none for a map without.</returns>
    /// <exception cref="InvalidDataException">The lump is malformed, or names what the file does not have.</exception>
    public static IReadOnlyList<BspOccluder> Read(ReadOnlyMemory<byte> file)
    {
        BspHeader header = BspHeader.Parse(file.Span);
        BspLump lump = header.Lump(BspLumpIndex.Occlusion);

        return FromLumps(
            BspLumpData.Read(file, lump),
            lump.Version,
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Planes)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Vertexes)));
    }

    /// <summary>Reads them from the three lumps.</summary>
    /// <param name="occlusion"><c>LUMP_OCCLUSION</c>.</param>
    /// <param name="version">Its version, 1 or 2; the engine reads no other.</param>
    /// <param name="planes"><c>LUMP_PLANES</c>.</param>
    /// <param name="vertices"><c>LUMP_VERTEXES</c>.</param>
    /// <returns>The occluders by number.</returns>
    /// <exception cref="InvalidDataException">One names what another does not have.</exception>
    public static IReadOnlyList<BspOccluder> FromLumps(
        ReadOnlyMemory<byte> occlusion, int version, ReadOnlyMemory<byte> planes, ReadOnlyMemory<byte> vertices)
    {
        if (occlusion.Length == 0 || version is not (1 or 2))
        {
            return [];
        }

        ReadOnlySpan<byte> rest = occlusion.Span;
        int stride = version == 1 ? OccluderStrideV1 : OccluderStride;
        ReadOnlySpan<byte> occluders = Counted(ref rest, stride);
        ReadOnlySpan<byte> polygons = Counted(ref rest, PolygonStride);
        ReadOnlySpan<byte> corners = Counted(ref rest, sizeof(int));

        // Two occluders may name the same faces and two faces the same corners, so what they name together is held to the same number: 65,536 faces of
        // the same 65,536 corners would be 50 GB.
        int named = 0;

        BspOccluderPolygon[] faces = new BspOccluderPolygon[polygons.Length / PolygonStride];
        for (int at = 0; at < faces.Length; at++)
        {
            Name(ref named, Int(polygons, (at * PolygonStride) + 4));
            faces[at] = Polygon(polygons[(at * PolygonStride)..], corners, planes.Span, vertices.Span);
        }

        named = 0;
        BspOccluder[] read = new BspOccluder[occluders.Length / stride];
        for (int at = 0; at < read.Length; at++)
        {
            ReadOnlySpan<byte> own = occluders[(at * stride)..];
            int first = Int(own, 4), count = Int(own, 8);
            Require(first, count, faces.Length);
            Name(ref named, count);
            read[at] = new BspOccluder((Int(own, 0) & 1) != 0, version == 1 ? AreaOfV1 : Int(own, 36), new ArraySegment<BspOccluderPolygon>(faces, first, count));
        }

        return read;
    }

    private static BspOccluderPolygon Polygon(
        ReadOnlySpan<byte> polygon, ReadOnlySpan<byte> corners, ReadOnlySpan<byte> planes, ReadOnlySpan<byte> vertices)
    {
        int first = Int(polygon, 0), count = Int(polygon, 4), plane = Int(polygon, 8);
        Require(first, count, corners.Length / sizeof(int));
        Require(plane, 1, planes.Length / PlaneStride);

        Vector3[] at = new Vector3[count];
        for (int corner = 0; corner < count; corner++)
        {
            int vertex = Int(corners, (first + corner) * sizeof(int));
            Require(vertex, 1, vertices.Length / VertexStride);
            at[corner] = Vector(vertices[(vertex * VertexStride)..]);
        }

        ReadOnlySpan<byte> on = planes[(plane * PlaneStride)..];
        return new BspOccluderPolygon(Vector(on), BinaryPrimitives.ReadSingleLittleEndian(on[12..]), at);
    }

    /// <summary>Counts what is named so far, up to the most there may be.</summary>
    private static void Name(ref int named, int count)
    {
        if (count < 0 || count > Most - named)
        {
            throw new InvalidDataException($"The map's occluders name more than {Most} faces or corners.");
        }

        named += count;
    }

    /// <summary>The next array: a count, then so many of a size.</summary>
    private static ReadOnlySpan<byte> Counted(ref ReadOnlySpan<byte> rest, int stride)
    {
        int count = rest.Length < sizeof(int) ? -1 : Int(rest, 0);
        if (count is < 0 or > Most || count * stride > rest.Length - sizeof(int))
        {
            throw new InvalidDataException($"The map's occlusion lump names {count} of {stride} bytes with {rest.Length} left.");
        }

        ReadOnlySpan<byte> array = rest.Slice(sizeof(int), count * stride);
        rest = rest[(sizeof(int) + array.Length)..];
        return array;
    }

    private static int Int(ReadOnlySpan<byte> from, int at) => BinaryPrimitives.ReadInt32LittleEndian(from[at..]);

    private static Vector3 Vector(ReadOnlySpan<byte> at) => new(
        BinaryPrimitives.ReadSingleLittleEndian(at),
        BinaryPrimitives.ReadSingleLittleEndian(at[4..]),
        BinaryPrimitives.ReadSingleLittleEndian(at[8..]));

    private static void Require(int first, int count, int length)
    {
        if (first < 0 || count < 0 || count > length - first)
        {
            throw new InvalidDataException($"The map's occluders name {count} from {first} of {length}.");
        }
    }
}
