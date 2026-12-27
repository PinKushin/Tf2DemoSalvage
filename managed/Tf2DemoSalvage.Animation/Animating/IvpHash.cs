using System.Threading;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>Numbers what the dictionaries of one environment are keyed by, for its hash code (B1037).</summary>
/// <remarks>
/// **An object's own hash code is where the runtime put it**, so a dictionary copied with its keys could not find the copies. A number is a field,
/// and goes with them. A copy shares its original's, which costs nothing: equality is still identity's.
///
/// **An environment counts its own** (B1037 review 2), so two plays of one demo hold the same state to the last bucket, whatever else the process
/// simulates beside them. What is made for none is numbered downward from zero by the process.
/// </remarks>
internal sealed class IvpHash
{
    private static int _loose;

    private int _last;

    /// <summary>A number for what is in no environment.</summary>
    /// <returns>It, below 0.</returns>
    public static int Loose() => Interlocked.Decrement(ref _loose);

    /// <summary>This environment's next.</summary>
    /// <returns>It, above 0.</returns>
    public int Next() => ++_last;
}
