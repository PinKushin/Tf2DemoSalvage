using System;
using System.Collections.Frozen;
using System.Threading;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Something dear to make, made once and copied for each client that wants one of its own (<see cref="StateCopy"/>, B1037).</summary>
/// <typeparam name="T">What it is.</typeparam>
/// <param name="make">Makes the one, on whichever thread first asks.</param>
public sealed class Prototype<T>(Func<T> make)
    where T : class
{
    private readonly Lazy<T> _made = new(make, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>A copy nobody else holds; what its types share between copies is shared.</summary>
    /// <returns>It.</returns>
    public T Copy() => StateCopy.Of(_made.Value, FrozenSet<object>.Empty);
}
