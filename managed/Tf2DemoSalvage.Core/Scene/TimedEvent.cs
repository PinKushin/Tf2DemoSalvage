using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`TimedEvent` (`timedevent.h:25-69`): how many of so many a second fall in a step, the rest carried to the next.</summary>
public record struct TimedEvent
{
    /// <summary>Above Valve: a demo that sends an endless or a negative rate would hold the engine in its loop for good.</summary>
    private const float MostRate = 1_000_000f;

    private readonly float _between;
    private float _next;

    /// <summary>`Init`.</summary>
    /// <param name="rate">Events a second: the first is due at once, and a rate of 0 is that one and no more.</param>
    public TimedEvent(float rate) => _between = rate > 0f ? 1f / MathF.Min(rate, MostRate) : float.PositiveInfinity;

    /// <summary>`NextEvent`, to be asked until it answers false.</summary>
    /// <param name="left">What is left of the step.</param>
    /// <returns>Whether one falls in it.</returns>
    public bool Next(ref float left)
    {
        if (left >= _next)
        {
            left -= _next;
            _next = _between;
            return true;
        }

        _next -= left;
        return false;
    }
}
