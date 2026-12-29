using System.Numerics;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `C_HLTVCamera::CalcFixedView` and `SmoothCameraAngle` (`hltvcamera.cpp:469-487`, `:825-841`, B1108): the camera stays where the last view left it, and
/// turns to a living target by `clamp( deltaTime * m_flInertia, 0.01, 1 )` of the way a frame, `m_flInertia` being 3.
/// </summary>
public sealed class HeldCameraConformanceTests
{
    private const float Tolerance = 0.01f;

    /// <summary>Straight to the left of a camera that looks along world X: 90 degrees of yaw.</summary>
    private static readonly Vector3 ToTheLeft = new(0f, 100f, 0f);

    private static HeldCamera AfterAChaseFrame()
    {
        HeldCamera camera = new();
        camera.Follow(Vector3.Zero, (0f, 0f, 0f), turned: true, seconds: 0.01d);

        return camera;
    }

    /// <summary>The view is copied out before the camera turns (`:471-472`), so a frame shows the turn of the one before.</summary>
    [Test]
    public void Turn_InOneFrame_ShowsInTheNext()
    {
        HeldCamera camera = AfterAChaseFrame();

        camera.Turn(ToTheLeft, 0.1d);
        camera.Angles.Yaw.ShouldBe(0f);

        camera.Turn(ToTheLeft, 0.1d);
        camera.Angles.Yaw.ShouldBe(27f, Tolerance, "0.1 s at an inertia of 3 is 0.3 of 90 degrees");
        camera.Origin.ShouldBe(Vector3.Zero);
    }

    [TestCase(0.001d, 0.9f, Description = "never less than a hundredth of the way")]
    [TestCase(0.2d, 54f)]
    [TestCase(2d, 90f, Description = "never past him")]
    public void Turn_ByAFramesLength_IsItsShareOfTheWay(double seconds, float yaw)
    {
        HeldCamera camera = AfterAChaseFrame();

        camera.Turn(ToTheLeft, seconds);
        camera.Turn(null, 0d);

        camera.Angles.Yaw.ShouldBe(yaw, Tolerance);
    }

    /// <summary>`SetPrimaryTarget` puts `m_flLastAngleUpdateTime` to -1 (`:593`), and a time not above 0 looks at him at once (`:835-838`).</summary>
    [Test]
    public void Turn_ToATargetJustTaken_IsAllTheWay()
    {
        HeldCamera camera = AfterAChaseFrame();
        camera.Retarget();

        camera.Turn(ToTheLeft, 0.001d);
        camera.Turn(null, 0d);

        camera.Angles.Yaw.ShouldBe(90f, Tolerance);
    }

    /// <summary>`m_flLastAngleUpdateTime` is the chase camera's too and not the in-eye one's (`:305-370`), so time in his eyes counts as time since the last turn.</summary>
    [Test]
    public void Turn_AfterASecondInHisEyes_IsAllTheWay()
    {
        HeldCamera camera = AfterAChaseFrame();
        camera.Follow(Vector3.Zero, (0f, 0f, 0f), turned: false, seconds: 1d);

        camera.Turn(ToTheLeft, 0.001d);
        camera.Turn(null, 0d);

        camera.Angles.Yaw.ShouldBe(90f, Tolerance);
    }

    /// <summary>With nobody alive to look at it holds, and the wait counts towards the next turn (`:477-486`).</summary>
    [Test]
    public void Turn_WithNobodyToLookAt_HoldsAndCountsTheTime()
    {
        HeldCamera camera = AfterAChaseFrame();

        camera.Turn(null, 0.1d);
        camera.Angles.ShouldBe((0f, 0f, 0f));

        camera.Turn(ToTheLeft, 0.1d);
        camera.Turn(null, 0d);
        camera.Angles.Yaw.ShouldBe(54f, Tolerance, "0.2 s since the last turn");
    }

    /// <summary>`VectorAngles`: a target above is a negative pitch.</summary>
    [Test]
    public void Turn_ToATargetAbove_LooksUp()
    {
        HeldCamera camera = AfterAChaseFrame();
        camera.Retarget();

        camera.Turn(new Vector3(100f, 0f, 100f), 0d);
        camera.Turn(null, 0d);

        camera.Angles.Pitch.ShouldBe(-45f, Tolerance);
    }

    /// <summary>Above Valve, D279: a pause holds the camera, and is no time since the last turn; one just told to look at another still does.</summary>
    [Test]
    public void Hold_OverAPause_NeitherTurnsNorCounts()
    {
        HeldCamera camera = AfterAChaseFrame();
        camera.Turn(ToTheLeft, 0.1d);

        camera.Hold(ToTheLeft);
        float paused = camera.Angles.Yaw;
        camera.Hold(ToTheLeft);
        camera.Angles.Yaw.ShouldBe(paused);

        camera.Turn(null, 0d);
        camera.Angles.Yaw.ShouldBe(paused, "nothing turned it while paused");

        camera.Retarget();
        camera.Hold(-ToTheLeft);
        camera.Hold(-ToTheLeft);
        camera.Angles.Yaw.ShouldBe(-90f, Tolerance);
    }
}
