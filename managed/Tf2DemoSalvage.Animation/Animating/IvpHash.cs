using System.Threading;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>Numbers what a dictionary of the environment is keyed by, for its hash code (B1037).</summary>
/// <remarks>
/// **An object's own hash code is where the runtime put it**, so a dictionary copied with its keys could not find the copies. A number is a field,
/// and goes with them. A copy shares its original's, which costs nothing: equality is still identity's.
/// </remarks>
internal static class IvpHash
{
    private static int _last;

    /// <summary>The next number.</summary>
    /// <returns>It.</returns>
    public static int Next() => Interlocked.Increment(ref _last);
}
