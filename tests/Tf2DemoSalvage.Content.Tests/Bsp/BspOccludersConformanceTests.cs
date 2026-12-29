using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Bsp;

/// <summary>
/// `LUMP_OCCLUSION` (`public/bspfile.h:523-552`; B1229): a count and the occluders, a count and their faces, a count and the faces' corners, which are
/// numbers of the map's own.
/// </summary>
public sealed class BspOccludersConformanceTests
{
    private static readonly byte[] Planes = Bytes(9f, 9f, 9f, 9f, 0, /* the second: */ 0f, 0f, 1f, 64f, 2);
    private static readonly byte[] Vertices = Bytes(1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f);

    /// <summary>Two occluders of one face each. The first version has no area, and each is in area 1.</summary>
    [TestCase(1, 1, 1)]
    [TestCase(2, 5, 7)]
    public void FromLumps_TwoOccluders_AreTheirFacesByTheMapsOwnPlanesAndCorners(int version, int firstArea, int secondArea)
    {
        IReadOnlyList<BspOccluder> read = BspOccluders.FromLumps(Lump(version), version, Planes, Vertices);

        read.Select(static one => (one.Inactive, one.Area)).ShouldBe([(true, firstArea), (false, secondArea)]);
        BspOccluderPolygon first = read[0].Polygons.ShouldHaveSingleItem(), second = read[1].Polygons.ShouldHaveSingleItem();
        (first.Normal, first.Distance).ShouldBe((new Vector3(0f, 0f, 1f), 64f));
        first.Corners.ShouldBe([new Vector3(7f, 8f, 9f), new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f)]);
        second.Corners.ShouldBe([new Vector3(4f, 5f, 6f)]);
    }

    /// <summary>The engine reads versions 1 and 2, and says of another that it is not one; an empty lump has none.</summary>
    [TestCase(3)]
    [TestCase(0)]
    public void FromLumps_AnotherVersion_HasNone(int version) =>
        BspOccluders.FromLumps(Lump(2), version, Planes, Vertices).ShouldBeEmpty();

    /// <summary>A map is a stranger's file: what names a face, a corner, a plane or a place that is not there is refused, and so is a count past the end.</summary>
    [TestCase(0, 9, Description = "occluders")]
    [TestCase(2, 9, Description = "an occluder's first face")]
    [TestCase(3, -1, Description = "how many it has")]
    [TestCase(21, int.MaxValue, Description = "faces")]
    [TestCase(23, 9, Description = "a face's corners")]
    [TestCase(24, 9, Description = "its plane")]
    [TestCase(28, 5, Description = "corners")]
    [TestCase(29, 3, Description = "a corner's place")]
    public void FromLumps_ANumberPastWhatThereIs_IsRefused(int at, int value)
    {
        byte[] lump = Lump(2);
        BitConverter.GetBytes(value).CopyTo(lump, at * sizeof(int));

        Should.Throw<InvalidDataException>(() => BspOccluders.FromLumps(lump, 2, Planes, Vertices));
    }

    /// <summary>
    /// Faces may name the same corners and occluders the same faces, so a small lump could name any number: over 65,536 together is refused. Two faces of
    /// 40,000 corners each, and two occluders of 40,000 faces each.
    /// </summary>
    [TestCase(1, 2, 40_000)]
    [TestCase(2, 40_000, 1)]
    public void FromLumps_TheSameNamedOverAndOver_IsRefused(int occluders, int faces, int corners)
    {
        byte[] lump =
        [
            .. Bytes(occluders), .. Enumerable.Repeat(Bytes(0, 0, faces, 0f, 0f, 0f, 0f, 0f, 0f, 1), occluders).SelectMany(static one => one),
            .. Bytes(faces), .. Enumerable.Repeat(Bytes(0, corners, 1), faces).SelectMany(static one => one),
            .. Bytes(corners), .. new byte[corners * sizeof(int)],
        ];

        Should.Throw<InvalidDataException>(() => BspOccluders.FromLumps(lump, 2, Planes, Vertices)).Message.ShouldContain("more than 65536");
    }

    private static byte[] Lump(int version) =>
    [
        .. Bytes(2),
        .. Occluder(version, flags: 1, first: 0, area: 5), .. Occluder(version, flags: 0, first: 1, area: 7),
        .. Bytes(2, 0, 3, 1, 3, 1, 1),
        .. Bytes(4, 2, 0, 1, 1),
    ];

    private static byte[] Occluder(int version, int flags, int first, int area) =>
        [.. Bytes(flags, first, 1, 0f, 0f, 0f, 0f, 0f, 0f), .. version == 1 ? [] : Bytes(area)];

    private static byte[] Bytes(params object[] values) =>
        [.. values.SelectMany(static value => value is float number ? BitConverter.GetBytes(number) : BitConverter.GetBytes((int)value))];
}
