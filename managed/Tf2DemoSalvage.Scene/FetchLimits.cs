using System;
using System.Threading;

namespace Tf2DemoSalvage.Scene;

/// <summary>How long one download may take, in every way it can take long (B894).</summary>
/// <param name="Headers">From the request to its answer's headers, redirects included.</param>
/// <param name="Silence">How long a body may send nothing.</param>
/// <param name="SlowAfter">How long a body has before its average rate is asked about.</param>
/// <param name="SlowestBytesPerSecond">The average rate below which it is given up on.</param>
/// <remarks>
/// **Ours, and each closes what the others leave open**: a load waits for its map, so a host that connects and says nothing, a
/// byte every few seconds, or a steady trickle must each end. The engine downloads outside the load and has no such wait.
///
/// **No total**: a body above the floor ends by itself, since the downloader's size cap over the floor bounds it. A total cut a
/// slow line's steady download near its end and kept none of it.
/// </remarks>
public sealed record FetchLimits(TimeSpan Headers, TimeSpan Silence, TimeSpan SlowAfter, int SlowestBytesPerSecond)
{
    /// <summary>What the viewer uses.</summary>
    public static FetchLimits Default { get; } = new(
        Headers: TimeSpan.FromSeconds(10),
        Silence: TimeSpan.FromSeconds(15),
        SlowAfter: TimeSpan.FromSeconds(15),
        SlowestBytesPerSecond: 64 * 1024);

    /// <summary>No limit, for a test's own mirror, which holds a request for as long as its test needs (B707).</summary>
    public static FetchLimits None { get; } = new(
        Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan, TimeSpan.MaxValue, 0);

    /// <summary>
    /// How long a host has to accept a connection: an old demo's own server is usually long gone, where Windows' connect tries
    /// for about twenty seconds. A reachable host answers in well under one.
    /// </summary>
    public static TimeSpan Connect { get; } = TimeSpan.FromSeconds(5);

    /// <summary>How many redirects are followed. The archive and the release assets each take one or two.</summary>
    public const int Redirects = 5;
}
