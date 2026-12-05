namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// A running clock the viewer's own pause holds (D279, above Valve): the clock less the time spent held, standing still while
/// held, so what it drives stops with the picture and goes on from where it stood.
/// </summary>
/// <remarks>
/// Two readers: the HUD's animation clock over its tick clock (B913), and the shader API's `CurrentTime()` over the window's
/// wall clock (B916). Never paused, it is the clock itself.
/// </remarks>
public sealed class HeldClock
{
    /// <summary>The time spent held so far.</summary>
    private double _heldFor;

    /// <summary>While held, the value it holds at; null while it runs.</summary>
    private double? _heldAt;

    /// <summary>The held clock for this frame.</summary>
    /// <param name="clock">The running clock now.</param>
    /// <param name="held">Whether the viewer holds it this frame.</param>
    /// <returns>The clock less the time held, or the value the hold began at.</returns>
    public double At(double clock, bool held)
    {
        if (!held)
        {
            _heldAt = null;

            return clock - _heldFor;
        }

        _heldAt ??= clock - _heldFor;
        _heldFor = clock - _heldAt.Value;

        return _heldAt.Value;
    }
}
