using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A viewmodel's head bob, `CTFViewModel::m_BobState` with `CalcViewModelBobHelper` (`tf_weaponbase.h:70-85`,
/// `tf_weaponbase.cpp:4713-4788`, B525).
/// </summary>
/// <remarks>
/// **State the engine steps once a frame and keeps on the viewmodel**: the speed of its owner, slewed at 320 units a second per
/// second and integrated into a bob time, and two sines read off it. So it is the sum of all he has walked since the viewmodel was
/// made, which no window before a seek's landing can make again; the host steps it and its checkpoints hold it (B1216).
///
/// **`cl_bobcycle` 0.8 and `cl_bobup` 0.5 are constants here**: both are `FCVAR_CHEAT` (`:4707-4708`), which a demo
/// resets to its default.
/// </remarks>
/// <param name="Time">`m_flBobTime`.</param>
/// <param name="LastTime">`m_flLastBobTime`.</param>
/// <param name="LastSpeed">`m_flLastSpeed`.</param>
/// <param name="Vertical">`m_flVerticalBob`.</param>
/// <param name="Lateral">`m_flLateralBob`.</param>
public readonly record struct ViewModelBob(float Time, float LastTime, float LastSpeed, float Vertical, float Lateral)
{
    /// <summary>`cl_bobcycle`.</summary>
    private const float BobCycle = 0.8f;

    /// <summary>`cl_bobup`.</summary>
    private const float BobUp = 0.5f;

    /// <summary>The speed the bob is full at, and its slew rate per second.</summary>
    private const float FullSpeed = 320f;

    /// <summary>`CalcViewModelBobHelper` for a frame that advanced (`gpGlobals->frametime` not zero).</summary>
    /// <param name="speed">The owner's horizontal speed.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <returns>The state after it.</returns>
    public ViewModelBob Step(float speed, float curtime)
    {
        float most = MathF.Max(0f, (curtime - LastTime) * FullSpeed);

        // `clamp( val, min, max )` is `val < min ? min : ( val > max ? max : val )`, written out because the two
        // bounds cross when time runs backwards and `Math.Clamp` would throw.
        float moving = ClampAsTheEngine(speed, LastSpeed - most, LastSpeed + most);
        moving = ClampAsTheEngine(moving, -FullSpeed, FullSpeed);

        // `RemapVal( speed, 0, 320, 0, 1 )`.
        float time = Time + ((curtime - LastTime) * (moving / FullSpeed));
        float cycle = time - ((int)(time / BobCycle) * BobCycle);
        float vertical = Swing(moving, cycle / BobCycle);

        // Valve's precedence, kept: twice the quotient, not the quotient by twice the cycle.
        cycle = time - ((int)(time / BobCycle * 2f) * BobCycle * 2f);

        return new ViewModelBob(time, curtime, moving, vertical, Swing(moving, cycle / (BobCycle * 2f)));
    }

    /// <summary>One bob from a cycle fraction: the up half and the down half, then the sine and the clamp.</summary>
    private static float Swing(float speed, float cycle)
    {
        double angle = cycle < BobUp
            ? Math.PI * cycle / BobUp
            : Math.PI + (Math.PI * (cycle - BobUp) / (1.0 - BobUp));

        float bob = speed * 0.005f;

        bob = (float)((bob * 0.3) + (bob * 0.7 * Math.Sin((float)angle)));

        return ClampAsTheEngine(bob, -7f, 4f);
    }

    private static float ClampAsTheEngine(float value, float least, float most)
    {
        if (value < least)
        {
            return least;
        }

        return value > most ? most : value;
    }
}
