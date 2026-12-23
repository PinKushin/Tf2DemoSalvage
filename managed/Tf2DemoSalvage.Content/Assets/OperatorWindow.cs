using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>When in a collection's life a function runs, and how strongly: `CheckIfOperatorShouldRun` (B971).</summary>
/// <param name="StartIn">`operator start fadein`, in seconds of the collection's life.</param>
/// <param name="EndIn">`operator end fadein`.</param>
/// <param name="StartOut">`operator start fadeout`.</param>
/// <param name="EndOut">`operator end fadeout`; 0 for never.</param>
/// <param name="Period">`operator fade oscillate`; the clock starts again each such period, and the times are then fractions of it.</param>
/// <remarks>
/// Read in `particles.obj` (`CheckIfOperatorShouldRun` and `FadeInOut`, which `Simulate` has inlined for its operators and
/// emitters):
/// <code>
/// t = period &gt; 0 ? fmod( curtime / period, 1 ) : curtime
/// if ( startIn &gt; t  or  endOut &gt; 0 and endOut &lt; t ):  0
/// endIn = max( startIn, endIn );  startOut = max( endIn, startOut );  endOut = max( startOut, endOut )
/// s = 1;  if ( endIn &gt; t and endIn &gt; startIn ):      s = min( 1, ( t − startIn ) / ( endIn − startIn ) )
///         if ( t &gt; startOut and endOut &gt; startOut ):  s = min( s, ( t − endOut ) / ( startOut − endOut ) )
/// the function runs when s &gt; 0
/// </code>
/// Its first instant counts as not begun when it fades in: s is 0 there.
/// </remarks>
public readonly record struct OperatorWindow(float StartIn, float EndIn, float StartOut, float EndOut, float Period)
{
    /// <summary>The window a function's attributes state.</summary>
    /// <param name="parameters">The attributes.</param>
    /// <returns>The window; one that is always open when they state none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="parameters"/> is null.</exception>
    public static OperatorWindow Of(IReadOnlyDictionary<string, DmxValue> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        return new OperatorWindow(
            Stated("operator start fadein"),
            Stated("operator end fadein"),
            Stated("operator start fadeout"),
            Stated("operator end fadeout"),
            Stated("operator fade oscillate"));

        float Stated(string named) => parameters.TryGetValue(named, out DmxValue value) ? (float)value.Number : 0f;
    }

    /// <summary>The strength at a moment of the collection's life; the function does not run at 0 or below.</summary>
    /// <param name="time">`m_flCurTime`.</param>
    /// <returns>The strength, at most 1.</returns>
    public float Strength(float time)
    {
        float at = Period > 0f ? time / Period % 1f : time;

        if (StartIn > at || (EndOut > 0f && EndOut < at))
        {
            return 0f;
        }

        float endIn = MathF.Max(StartIn, EndIn);
        float startOut = MathF.Max(endIn, StartOut);
        float endOut = MathF.Max(startOut, EndOut);
        float strength = endIn > at && endIn > StartIn ? MathF.Min(1f, (at - StartIn) / (endIn - StartIn)) : 1f;

        return at > startOut && endOut > startOut ? MathF.Min(strength, (at - endOut) / (startOut - endOut)) : strength;
    }
}
