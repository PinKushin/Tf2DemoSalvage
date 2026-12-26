using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Scene;

/// <summary>One map version this project hosts, and everywhere it is hosted.</summary>
/// <param name="Name">The map, without extension, as a demo header names it.</param>
/// <param name="Hash">The version, as the hex of what <c>svc_ServerInfo</c> recorded.</param>
/// <param name="From">Its addresses, asked in order.</param>
public sealed record ShippedMap(string Name, string Hash, IReadOnlyList<Uri> From);

/// <summary>The map versions no public source has any more, hosted by this project: D162's fourth source (D299, B894).</summary>
/// <remarks>
/// **Two hosts for every file, one of them the owner's own archive** (owner, 2026-12-24, on fetching from the Internet
/// Archive's copy of somebody else's server: *"and if the archive goes down? im not in control of them then"*). A host that is
/// down, or holds the wrong bytes, falls through to the next.
///
/// **To add a version**: host <c>NAME.HASH.bsp.bz2</c> on both, then add its line to <see cref="Versions"/>. The hash is the
/// check, so a wrong upload is refused rather than drawn.
/// </remarks>
public static class ShippedMaps
{
    /// <summary>The owner's archive.org item.</summary>
    public const string Archive = "https://archive.org/download/tf2-demo-salvage-maps/";

    /// <summary>The assets of this repository's <c>maps</c> release.</summary>
    public const string Release = "https://github.com/PinKushin/Tf2DemoSalvage/releases/download/maps/";

    private static readonly (string Name, string Hash)[] Versions =
    [
        // Revision 1394, before the 2017 update: the Internet Archive's copy of fakkelbrigade.eu's, 2017-02-09.
        ("cp_snakewater_final1", "12E3302401B7AFA988A43AC419E04858"),

        // Six more of its versions (an eighth, 88EFA6EC…, is not found, B1018), from Grape Juice's snakewater archive, passed on by Beater (2026-12-25): the map's revision,
        // and the date the archive's folder gives it. TF2 still ships the last, which is here for when it does not (D301).
        ("cp_snakewater_final1", "1A7798CACF6844769B9E4E884740A85D"), // 2137, 2017
        ("cp_snakewater_final1", "6A960319435BAE179AA5C591499B56A3"), // 2363, to October 2018
        ("cp_snakewater_final1", "6C5B7728D0338448CD35323BB11976E9"), // 2917, to September 2021
        ("cp_snakewater_final1", "A7C606C556213452C94F94A3C08DC945"), // 2954, to September 2022
        ("cp_snakewater_final1", "8306D7ED13DFC8C301222DC18FF77C33"), // 3272, to December 2022
        ("cp_snakewater_final1", "89CC5B258F77BF4CC95DFA30CAAF8EB7"), // 3281, today's
    ];

    /// <summary>Every version, on the hosts the program uses.</summary>
    public static IReadOnlyList<ShippedMap> All { get; } = At(Archive, Release);

    /// <summary>Every version, on these hosts.</summary>
    /// <param name="hosts">Addresses ending in a slash, asked in order.</param>
    /// <returns>The list.</returns>
    public static IReadOnlyList<ShippedMap> At(params string[] hosts) =>
    [
        .. Versions.Select(version => new ShippedMap(
            version.Name,
            version.Hash,
            [.. hosts.Select(host => new Uri(host + version.Name + "." + version.Hash + ".bsp.bz2"))])),
    ];
}
