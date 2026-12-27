namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`TimedEvent` (`timedevent.h:25-69`): how many of so many a second fall in a step, the rest carried to the next.</summary>
internal struct TimedEvent
{
    private float _between;
    private float _next;

    /// <summary>`Init`: the next one is due at once. A rate of 0 is that one and no more.</summary>
    /// <param name="rate">Events a second.</param>
    public void Init(float rate)
    {
        _between = 1f / rate;
        _next = 0f;
    }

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
