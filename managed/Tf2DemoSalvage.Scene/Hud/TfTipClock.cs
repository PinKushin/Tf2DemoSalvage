namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// When `UpdateKeyLabels` changes the spectator tip (tf_spectatorgui.cpp:466-490): `m_flNextTipChangeTime` and `m_iTipClass`.
/// One rule for the GUI that draws the tip and for the host's HUD carry that remembers each change (D293).
/// </summary>
public record struct TfTipClock
{
    /// <summary>`curtime + 10.0f` (:489).</summary>
    private const float Interval = 10f;

    private float _next;
    private int _class;

    /// <summary>
    /// "If it's time to change the tip, or the player has changed desired class, update the tip" (:470) — and, as the player
    /// panels' timer does, when a seek back left the next change further off than one step.
    /// </summary>
    /// <param name="step">The update's inputs.</param>
    /// <returns>Whether the tip changes now, the next change then timed from this one.</returns>
    public bool Changes(in HudStep step)
    {
        if (step.CurTime < _next && _next - step.CurTime <= Interval && step.DesiredClass == _class)
        {
            return false;
        }

        _next = step.CurTime + Interval;
        _class = step.DesiredClass;
        return true;
    }
}
