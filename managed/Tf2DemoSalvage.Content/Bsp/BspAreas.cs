using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>One side of an area portal, <c>dareaportal_t</c> (`public/bspfile.h:913`), its plane and corners looked up (B1214).</summary>
/// <param name="Key"><c>m_PortalKey</c>: the bit that says it is open.</param>
/// <param name="OtherArea"><c>otherarea</c>: the area it looks into.</param>
/// <param name="Normal">Its plane's normal, toward the area it is in.</param>
/// <param name="Distance">Its plane's distance.</param>
/// <param name="Corners">Its opening, from <c>LUMP_CLIPPORTALVERTS</c>.</param>
public sealed record BspAreaPortal(
    int Key,
    int OtherArea,
    (float X, float Y, float Z) Normal,
    float Distance,
    IReadOnlyList<(float X, float Y, float Z)> Corners);

/// <summary>A map's areas, <c>LUMP_AREAS</c> and <c>LUMP_AREAPORTALS</c>: each area's portals (B1214).</summary>
/// <param name="Portals">By area, in the file's order.</param>
public sealed record BspAreas(IReadOnlyList<IReadOnlyList<BspAreaPortal>> Portals)
{
    /// <summary>A map with none.</summary>
    public static BspAreas None { get; } = new([]);

    /// <summary><c>sizeof( darea_t )</c>.</summary>
    private const int AreaStride = 8;

    /// <summary><c>sizeof( dareaportal_t )</c>: four shorts and an int.</summary>
    private const int PortalStride = 12;

    /// <summary><c>sizeof( dplane_t )</c>.</summary>
    private const int PlaneStride = 20;

    /// <summary>A corner's three floats.</summary>
    private const int CornerStride = 12;

    /// <summary>Reads them from a map.</summary>
    /// <param name="file">The whole BSP.</param>
    /// <returns>The areas.</returns>
    /// <exception cref="InvalidDataException">A lump is malformed, or names what the file does not have.</exception>
    public static BspAreas Read(ReadOnlyMemory<byte> file)
    {
        BspHeader header = BspHeader.Parse(file.Span);

        return FromLumps(
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Areas)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.AreaPortals)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.ClipPortalVerts)),
            BspLumpData.Read(file, header.Lump(BspLumpIndex.Planes)));
    }

    /// <summary>Reads them from the four lumps.</summary>
    /// <param name="areas"><c>LUMP_AREAS</c>.</param>
    /// <param name="portals"><c>LUMP_AREAPORTALS</c>.</param>
    /// <param name="corners"><c>LUMP_CLIPPORTALVERTS</c>.</param>
    /// <param name="planes"><c>LUMP_PLANES</c>.</param>
    /// <returns>The areas.</returns>
    /// <exception cref="InvalidDataException">One names what another does not have.</exception>
    public static BspAreas FromLumps(
        ReadOnlyMemory<byte> areas, ReadOnlyMemory<byte> portals, ReadOnlyMemory<byte> corners, ReadOnlyMemory<byte> planes)
    {
        ReadOnlySpan<byte> from = areas.Span;
        IReadOnlyList<BspAreaPortal>[] read = new IReadOnlyList<BspAreaPortal>[from.Length / AreaStride];

        for (int area = 0; area < read.Length; area++)
        {
            int count = BinaryPrimitives.ReadInt32LittleEndian(from[(area * AreaStride)..]);
            int first = BinaryPrimitives.ReadInt32LittleEndian(from[((area * AreaStride) + 4)..]);
            Require(first, count, portals.Length / PortalStride);

            BspAreaPortal[] own = new BspAreaPortal[count];

            for (int at = 0; at < count; at++)
            {
                own[at] = Portal(portals.Span.Slice((first + at) * PortalStride, PortalStride), corners.Span, planes.Span);

                if (own[at].OtherArea >= read.Length)
                {
                    throw new InvalidDataException($"An area portal looks into area {own[at].OtherArea} of {read.Length}.");
                }
            }

            read[area] = own;
        }

        return new BspAreas(read);
    }

    private static BspAreaPortal Portal(ReadOnlySpan<byte> portal, ReadOnlySpan<byte> corners, ReadOnlySpan<byte> planes)
    {
        int first = BinaryPrimitives.ReadUInt16LittleEndian(portal[4..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(portal[6..]);
        int plane = BinaryPrimitives.ReadInt32LittleEndian(portal[8..]);
        Require(first, count, corners.Length / CornerStride);
        Require(plane, 1, planes.Length / PlaneStride);

        (float X, float Y, float Z)[] opening = new (float, float, float)[count];

        for (int at = 0; at < count; at++)
        {
            opening[at] = Vector(corners[((first + at) * CornerStride)..]);
        }

        ReadOnlySpan<byte> on = planes[(plane * PlaneStride)..];

        return new BspAreaPortal(
            BinaryPrimitives.ReadUInt16LittleEndian(portal),
            BinaryPrimitives.ReadUInt16LittleEndian(portal[2..]),
            Vector(on),
            BinaryPrimitives.ReadSingleLittleEndian(on[12..]),
            opening);
    }

    private static (float X, float Y, float Z) Vector(ReadOnlySpan<byte> at) => (
        BinaryPrimitives.ReadSingleLittleEndian(at),
        BinaryPrimitives.ReadSingleLittleEndian(at[4..]),
        BinaryPrimitives.ReadSingleLittleEndian(at[8..]));

    /// <summary>Refuses a range outside an array of <paramref name="length"/>; a map is a stranger's file (D32).</summary>
    private static void Require(int first, int count, int length)
    {
        if (first < 0 || count < 0 || count > length - first)
        {
            throw new InvalidDataException($"The map's areas name {count} from {first} of {length}.");
        }
    }
}
