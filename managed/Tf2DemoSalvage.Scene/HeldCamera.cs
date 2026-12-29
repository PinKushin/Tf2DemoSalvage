using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// What `C_HLTVCamera` keeps from view to view, `m_vCamOrigin`, `m_aCamAngle` and `m_flLastAngleUpdateTime`, and its fixed view over them (B1108).
/// </summary>
/// <remarks>
/// <code>
/// every other view   → its place and angles are kept
/// CalcFixedView      → they are the view; then, with a living target,
/// SmoothCameraAngle  → turn by clamp( time since the last turn * m_flInertia, 0.01, 1 ) of the way; all of it where there was none
/// </code>
/// (`hltvcamera.cpp:469-487`, `:817-841`.) *Not carried*: the `m_flInertia` an `hltv_chase` event sends, as nothing here takes that event.
/// Time is given as each frame's length, where the engine subtracts its `realtime`.
/// </remarks>
public sealed class HeldCamera
{
    /// <summary>`m_flInertia` as `Reset` leaves it (`hltvcamera.cpp:94`).</summary>
    private const double Inertia = 3d;

    private const double LeastTurn = 0.01d;

    private (float Pitch, float Yaw, float Roll) _next;

    /// <summary>Seconds since the angles were last set; null where they never were for this target.</summary>
    private double? _since;

    /// <summary>Where the camera is.</summary>
    public Vector3 Origin { get; private set; }

    /// <summary>What this frame looks along: the angles as they were before its turn.</summary>
    public (float Pitch, float Yaw, float Roll) Angles { get; private set; }

    /// <summary>A frame drawn through another view, which this camera would go on from.</summary>
    /// <param name="origin">That view's place.</param>
    /// <param name="angles">Its angles.</param>
    /// <param name="turned">Whether it is the chase camera's, which sets the time as a turn does (`SetCameraAngle`).</param>
    /// <param name="seconds">How long the frame was.</param>
    public void Follow(Vector3 origin, (float Pitch, float Yaw, float Roll) angles, bool turned, double seconds)
    {
        Origin = origin;
        Angles = angles;
        _next = angles;
        _since = turned ? 0d : _since + seconds;
    }

    /// <summary>Another target was taken: the next turn is all the way (`SetPrimaryTarget`, `hltvcamera.cpp:593`).</summary>
    public void Retarget() => _since = null;

    /// <summary>A frame that shows and turns nothing of this camera, in a mode `CalcView` has no case for (`:531-545`): only its time passes.</summary>
    /// <param name="seconds">How long it was.</param>
    public void Wait(double seconds) => _since += seconds;

    /// <summary>One frame of the fixed view.</summary>
    /// <param name="at">The living target's eyes, or null for nobody to look at.</param>
    /// <param name="seconds">How long the frame was.</param>
    public void Turn(Vector3? at, double seconds)
    {
        Angles = _next;
        _since += seconds;

        if (at is not { } point)
        {
            return;
        }

        Vector3 to = point - Origin;
        (float Pitch, float Yaw) facing = ChaseCamera.Facing(to.X, to.Y, to.Z);
        (float, float, float) target = (facing.Pitch, facing.Yaw, 0f);

        _next = _since is { } since
            ? ValveQuaternion.InterpolateAngles(_next, target, (float)Math.Clamp(since * Inertia, LeastTurn, 1d))
            : target;
        _since = 0d;
    }

    /// <summary>One frame of the fixed view while the viewer is paused: it holds, but looks at a target just taken (above Valve, D279).</summary>
    /// <param name="at">The living target's eyes, or null for nobody to look at.</param>
    public void Hold(Vector3? at)
    {
        if (_since is null)
        {
            Turn(at, 0d);
            return;
        }

        Angles = _next;
    }
}
