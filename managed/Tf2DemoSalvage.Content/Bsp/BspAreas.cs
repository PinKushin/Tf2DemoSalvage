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
/// <param name="Corners">
/// <c>LUMP_CLIPPORTALVERTS</c> from its first corner on, <see cref="BspAreas.MostCorners"/> or to the lump's end: the engine's mirrored pass reads as
/// many as the clipped opening had, which can be past its own.
/// </param>
/// <param name="CornerCount">How many of those are its opening.</param>
public sealed record BspAreaPortal(
    int Key,
    int OtherArea,
    (float X, float Y, float Z) Normal,
    float Distance,
    IReadOnlyList<(float X, float Y, float Z)> Corners,
    int CornerCount);

/// <summary>A map's areas, <c>LUMP_AREAS</c> and <c>LUMP_AREAPORTALS</c>: each area's portals (B1214).</summary>
/// <param name="Portals">By area, in the file's order.</param>
public sealed record BspAreas(IReadOnlyList<IReadOnlyList<BspAreaPortal>> Portals)
{
    /// <summary>A map with none.</summary>
    public static BspAreas None { get; } = new([]);

    /// <summary>The most corners the engine takes of an opening (engine.dll <c>0x180115d99</c>).</summary>
    public const int MostCorners = 32;

    /// <summary>`MAX_MAP_AREAS` (`bspfile.h:70`).</summary>
    private const int MostAreas = 256;

    /// <summary>`MAX_MAP_AREAPORTALS` (`bspfile.h:72`).</summary>
    private const int MostPortals = 1024;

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
    /// <exception cref="InvalidDataException">One names what another does not have, or there are more areas or portals than a map may have.</exception>
    public static BspAreas FromLumps(
        ReadOnlyMemory<byte> areas, ReadOnlyMemory<byte> portals, ReadOnlyMemory<byte> corners, ReadOnlyMemory<byte> planes)
    {
        int areaCount = areas.Length / AreaStride;
        int portalCount = portals.Length / PortalStride;

        if (areaCount > MostAreas || portalCount > MostPortals)
        {
            throw new InvalidDataException($"The map has {areaCount} areas and {portalCount} area portals; {MostAreas} and {MostPortals} are the most.");
        }

        // Each read once, however many areas name it.
        BspAreaPortal[] all = new BspAreaPortal[portalCount];

        for (int at = 0; at < portalCount; at++)
        {
            all[at] = Portal(portals.Span.Slice(at * PortalStride, PortalStride), corners.Span, planes.Span);

            if (all[at].OtherArea >= areaCount)
            {
                throw new InvalidDataException($"An area portal looks into area {all[at].OtherArea} of {areaCount}.");
            }
        }

        IReadOnlyList<BspAreaPortal>[] read = new IReadOnlyList<BspAreaPortal>[areaCount];

        for (int area = 0; area < areaCount; area++)
        {
            ReadOnlySpan<byte> own = areas.Span[(area * AreaStride)..];
            int count = BinaryPrimitives.ReadInt32LittleEndian(own);
            int first = BinaryPrimitives.ReadInt32LittleEndian(own[4..]);
            Require(first, count, portalCount);

            read[area] = new ArraySegment<BspAreaPortal>(all, first, count);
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

        (float X, float Y, float Z)[] opening = new (float, float, float)[Math.Min(MostCorners, (corners.Length / CornerStride) - first)];

        for (int at = 0; at < opening.Length; at++)
        {
            opening[at] = Vector(corners[((first + at) * CornerStride)..]);
        }

        ReadOnlySpan<byte> on = planes[(plane * PlaneStride)..];

        return new BspAreaPortal(
            BinaryPrimitives.ReadUInt16LittleEndian(portal),
            BinaryPrimitives.ReadUInt16LittleEndian(portal[2..]),
            Vector(on),
            BinaryPrimitives.ReadSingleLittleEndian(on[12..]),
            opening,
            Math.Min(count, MostCorners));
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
