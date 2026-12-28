using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CBasePlayer::CalcPlayerView` (`baseplayer_shared.cpp:1582-1642`) and what it calls: `SmoothViewOnStairs` (`:1446-1498`), `CalcViewRoll`
/// (`:1761-1768`), the punch angle and `CViewEffects`' shakes (`view_effects.cpp:215-430`). B1106.
/// </summary>
/// <remarks>
/// `GetPredictionErrorSmoothingVector` is nothing while a demo plays (`c_baseplayer.cpp:2718-2722`), so it has no test and no code.
/// </remarks>
public sealed class RecorderEyesConformanceTests
{
    private const float Eye = 68f, Frame = 0.015f;

    private static RecorderEyesInput Input() => new(new Vector3(100f, 200f, 300f), 300f, Eye, (10f, 20f, 0f)) { FrameTime = Frame, CurTime = 50f };

    /// <summary>`EyePosition()`, `EyeAngles()`, and the punch added to all three (`:1599`, `:1609`, `:1619`).</summary>
    [Test]
    public void CalcPlayerView_APunch_TurnsTheEyesAndLeavesTheirPlace()
    {
        EyeView view = new RecorderEyes().CalcPlayerView(Input() with { PunchAngle = new Vector3(-3f, 0.5f, 4f) });

        (view.Origin, view.Angles).ShouldBe((new Vector3(100f, 200f, 368f), (7f, 20.5f, 4f)));
    }

    /// <summary>
    /// `CalcRoll` (`:1727-1754`): the speed to his right, in full at `sv_rollspeed` and by its share below, right positive; nothing at TF2's own
    /// `sv_rollangle` of 0, nor for a noclipping player.
    /// </summary>
    [TestCase(0f, -400f, false, 0f)]
    [TestCase(2f, -400f, false, 2f)]
    [TestCase(2f, -50f, false, 0.5f)]
    [TestCase(2f, 50f, false, -0.5f)]
    [TestCase(2f, -400f, true, 0f)]
    public void CalcPlayerView_AServersRollAngle_LeansHimByHisSpeedAside(float rollAngle, float left, bool noClip, float roll)
    {
        RecorderEyesInput input = Input() with
        {
            AbsVelocity = new Vector3(900f, left, 0f), RollAngle = rollAngle, RollSpeed = 200f, NoClip = noClip,
        };

        new RecorderEyes().CalcPlayerView(input).Angles.Roll.ShouldBe(roll, 0.0001f);
    }

    /// <summary>
    /// A step of 16 up or down is taken by 150 a second: 2.25 a frame at 0.015. One of more than 18 leaves 18 of it to take (`:1470-1489`).
    /// </summary>
    [TestCase(16f, 302.25f)]
    [TestCase(-16f, 297.75f)]
    [TestCase(30f, 312f)]
    [TestCase(-30f, 288f)]
    public void CalcPlayerView_AStep_IsClimbedAtItsOwnSpeed(float step, float feet)
    {
        RecorderEyes eyes = new();
        RecorderEyesInput input = Input() with { StandsStill = true };
        eyes.CalcPlayerView(input).Origin.Z.ShouldBe(300f + Eye, "the first frame has nothing to smooth");
        eyes.CalcPlayerView(input).Origin.Z.ShouldBe(300f + Eye);

        RecorderEyesInput stepped = input with { LocalZ = 300f + step, Origin = new Vector3(100f, 200f, 300f + step) };
        eyes.CalcPlayerView(stepped).Origin.Z.ShouldBe(feet + Eye, 0.001f);

        for (int frame = 0; frame < 20; frame++)
        {
            eyes.CalcPlayerView(stepped);
        }

        eyes.CalcPlayerView(stepped).Origin.Z.ShouldBe(300f + step + Eye, "and he is there");
    }

    /// <summary>What it asks first (`:1454-1456`): the ground under him, still; `smoothstairs`; and eyes that a duck is not moving.</summary>
    [TestCase(false, true, 0f)]
    [TestCase(true, false, 0f)]
    [TestCase(true, true, 1f)]
    public void CalcPlayerView_AStepInTheAirOrWhileDucking_IsNotSmoothed(bool standsStill, bool smooths, float ducked)
    {
        RecorderEyes eyes = new();
        RecorderEyesInput input = Input() with { StandsStill = true };
        eyes.CalcPlayerView(input);
        eyes.CalcPlayerView(input);

        EyeView view = eyes.CalcPlayerView(input with
        {
            LocalZ = 316f, Origin = new Vector3(100f, 200f, 316f), ViewOffsetZ = Eye - ducked, StandsStill = standsStill, SmoothStairs = smooths,
        });

        view.Origin.Z.ShouldBe(316f + Eye - ducked);
    }

    /// <summary>
    /// `CalcShake` (`view_effects.cpp:229-323`): an extent for each axis and a roll of a quarter of it from the client's stream, held for one over
    /// its frequency, by the square of what is left of it and a sine that quickens; then the amplitude loses a frame's share.
    /// </summary>
    [Test]
    public void Calc_AShake_IsItsExtentsByWhatIsLeftOfIt()
    {
        UniformRandomStream stream = new();
        Vector3 extent = new(stream.RandomFloat(-8f, 8f), stream.RandomFloat(-8f, 8f), stream.RandomFloat(-8f, 8f));
        float roll = stream.RandomFloat(-2f, 2f);
        ScreenShakes shakes = new();
        shakes.Shake(ScreenShakes.Start, amplitude: 8f, frequency: 5f, duration: 2f, curtime: 50f);

        shakes.Calc(50.5f, Frame);

        float share = 0.75f * 0.75f * MathF.Sin(50.5f * (5f / 0.75f));
        Vector3.Distance(shakes.Offset, extent * share).ShouldBeLessThan(0.0001f);
        shakes.Angle.ShouldBe(roll * share, 0.0001f);

        // The same extents until a fifth of a second is gone.
        shakes.Calc(50.625f, Frame);
        share = 0.6875f * 0.6875f * MathF.Sin(50.625f * (5f / 0.6875f));
        Vector3.Distance(shakes.Offset, extent * share).ShouldBeLessThan(0.001f);

        // Then new ones, of an amplitude two frames smaller.
        shakes.Calc(50.75f, Frame);
        float amplitude = 8f * (1f - (Frame / 10f)) * (1f - (Frame / 10f));
        extent = new(stream.RandomFloat(-amplitude, amplitude), stream.RandomFloat(-amplitude, amplitude), stream.RandomFloat(-amplitude, amplitude));
        share = 0.625f * 0.625f * MathF.Sin(50.75f * (5f / 0.625f));
        Vector3.Distance(shakes.Offset, extent * share).ShouldBeLessThan(0.001f);
    }

    /// <summary>Past its end it is gone and adds nothing (`:242-251`), as is one of no amplitude, frequency or duration.</summary>
    [TestCase(8f, 5f, 2f, 52.01f, 0)]
    [TestCase(8f, 5f, 2f, 52f, 1)]
    [TestCase(0f, 5f, 2f, 50.5f, 0)]
    [TestCase(8f, 0f, 2f, 50.5f, 0)]
    [TestCase(8f, 5f, 0f, 50f, 0)]
    public void Calc_AShakePastItsEnd_IsRetired(float amplitude, float frequency, float duration, float at, int left)
    {
        ScreenShakes shakes = new();
        shakes.Shake(ScreenShakes.Start, amplitude, frequency, duration, 50f);

        shakes.Calc(at, Frame);

        shakes.Count.ShouldBe(left);
    }

    /// <summary>
    /// `Shake` (`:395-431`): a start and a rumble alone make one, 32 at most; a stop, and a start that does not rumble, which it does not name, make
    /// none; a stop clears them; the other two change the longest.
    /// </summary>
    [TestCase(0, 2)]
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    [TestCase(3, 1)]
    [TestCase(4, 2)]
    [TestCase(5, 1)]
    public void Shake_ByItsCommand_StartsStopsOrChanges(int command, int count)
    {
        ScreenShakes shakes = new();
        shakes.Shake(ScreenShakes.Start, 8f, 5f, 2f, 50f);

        shakes.Shake(command, 4f, 9f, 1f, 50f);

        shakes.Count.ShouldBe(count);
    }

    [Test]
    public void Shake_MoreThanThirtyTwo_AreRefused()
    {
        ScreenShakes shakes = new();
        for (int each = 0; each < 40; each++)
        {
            shakes.Shake(ScreenShakes.Start, 8f, 5f, 2f, 50f);
        }

        shakes.Count.ShouldBe(32);
    }

    /// <summary>One whose end is at 0 is passed over and kept, whatever the time (`:235-240`).</summary>
    [Test]
    public void Calc_AShakeEndingAtZero_IsKeptAndAddsNothing()
    {
        ScreenShakes shakes = new();
        shakes.Shake(ScreenShakes.Start, 8f, 5f, 2f, -2f);

        shakes.Calc(-1f, Frame);
        shakes.Offset.ShouldBe(Vector3.Zero);
        shakes.Calc(50f, Frame);

        (shakes.Offset, shakes.Count).ShouldBe((Vector3.Zero, 1));
    }

    /// <summary>`SHAKE_FREQUENCY` 9 on the longest of two leaves the two that would be there had it started so.</summary>
    [Test]
    public void Shake_AFrequency_IsTheLongestOnes()
    {
        ScreenShakes changed = new(), started = new();
        foreach ((ScreenShakes shakes, float frequency) in ((ScreenShakes, float)[])[(changed, 5f), (started, 9f)])
        {
            shakes.Shake(ScreenShakes.Start, 8f, 5f, 1f, 50f);
            shakes.Shake(ScreenShakes.Start, 8f, frequency, 2f, 50f);
        }

        changed.Shake(3, 0f, 9f, 0f, 50f);
        changed.Calc(50.5f, Frame);
        started.Calc(50.5f, Frame);

        changed.Offset.Length().ShouldBeGreaterThan(0.01f, "the control");
        changed.Offset.ShouldBe(started.Offset);
    }

    /// <summary>`SHAKE_AMPLITUDE` 0 on the longest of two retires that one at the next frame.</summary>
    [Test]
    public void Shake_AnAmplitude_IsTheLongestOnes()
    {
        ScreenShakes shakes = new();
        shakes.Shake(ScreenShakes.Start, 8f, 5f, 1f, 50f);
        shakes.Shake(ScreenShakes.Start, 8f, 5f, 9f, 50f);

        shakes.Shake(2, 0f, 0f, 0f, 50f);
        shakes.Calc(50.5f, Frame);
        shakes.Count.ShouldBe(1);
        shakes.Calc(51.5f, Frame);
        shakes.Count.ShouldBe(0, "the short one was left");
    }

    /// <summary>One that only rumbles moves nothing (`:310`).</summary>
    [Test]
    public void Calc_ARumbleAlone_MovesNoView()
    {
        ScreenShakes shakes = new();
        shakes.Shake(4, 8f, 5f, 2f, 50f);

        shakes.Calc(50.5f, Frame);

        (shakes.Offset, shakes.Angle, shakes.Count).ShouldBe((Vector3.Zero, 0f, 1));
    }

    /// <summary>`ApplyShake( eyeOrigin, eyeAngles, 1.0 )`: its offset on the eyes' place and its angle on their roll.</summary>
    [Test]
    public void CalcPlayerView_AShake_MovesTheEyesAndRollsThem()
    {
        RecorderEyes eyes = new();
        eyes.Shakes.Shake(ScreenShakes.Start, 8f, 5f, 2f, 49.5f);

        EyeView view = eyes.CalcPlayerView(Input());

        eyes.Shakes.Offset.Length().ShouldBeGreaterThan(0.1f, "the control: it shakes");
        (view.Origin - new Vector3(100f, 200f, 368f) - eyes.Shakes.Offset).Length().ShouldBeLessThan(0.0001f);
        view.Angles.Roll.ShouldBe(eyes.Shakes.Angle);
    }

    /// <summary>A checkpoint's copy goes on as the original does, its shakes and its stairs with it (D270).</summary>
    [Test]
    public void Copy_OfEyesInAShakeOnAStep_GoesOnAsTheOriginal()
    {
        RecorderEyes eyes = new();
        RecorderEyesInput input = Input() with { StandsStill = true };
        eyes.CalcPlayerView(input);
        eyes.Shakes.Shake(ScreenShakes.Start, 8f, 50f, 2f, 50f);
        input = input with { LocalZ = 316f, Origin = new Vector3(100f, 200f, 316f) };
        eyes.CalcPlayerView(input);

        RecorderEyes copy = StateCopy.Of(eyes, new HashSet<object>());
        List<EyeView> played = Run(eyes);

        Run(copy).ShouldBe(played);

        List<EyeView> Run(RecorderEyes of)
        {
            List<EyeView> views = [];
            for (int frame = 1; frame < 10; frame++)
            {
                views.Add(of.CalcPlayerView(input with { CurTime = 50f + (frame * Frame) }));
            }

            return views;
        }
    }
}
