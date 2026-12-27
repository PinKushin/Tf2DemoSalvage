using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The third-person camera of a taunt (B1042) against `C_TFPlayer::HandleTaunting` (`c_tf_player.cpp:5677-5791`), `CInput`
/// (`in_camera.cpp:192-711`), `CThirdPersonManager` (`cam_thirdperson.cpp:54-208`) and `ClientModeShared::OverrideView`
/// (`clientmode_shared.cpp:434-473`), and against TF2's film of a soldier's taunt on 2fort (2026-12-26).
/// </summary>
public sealed class TauntCameraConformanceTests
{
    private const float Frame = 1f / 30f;

    private static readonly PlayerConditions Taunting = new(1 << PlayerConditions.Taunting, 0, 0, 0, 0);

    /// <summary>The list that starts it (`:5684-5699`): neither Bonk nor the Thriller is on it.</summary>
    [TestCase(PlayerConditions.Taunting, true)]
    [TestCase(PlayerConditions.HalloweenBombHead, true)]
    [TestCase(PlayerConditions.HalloweenGiant, true)]
    [TestCase(PlayerConditions.HalloweenTiny, true)]
    [TestCase(PlayerConditions.HalloweenGhostMode, true)]
    [TestCase(PlayerConditions.HalloweenKart, true)]
    [TestCase(PlayerConditions.MeleeOnly, true)]
    [TestCase(PlayerConditions.SwimmingCurse, true)]
    [TestCase(PlayerConditions.Phase, false)]
    [TestCase(PlayerConditions.HalloweenThriller, false)]
    [TestCase(PlayerConditions.Burning, false)]
    public void HandleTaunting_AConditionAlone_StartsTheCameraWhereTheListNamesIt(int condition, bool starts)
    {
        TauntCamera camera = new();

        camera.CalcView(Input() with { Conditions = With(condition) });

        camera.IsThirdPerson.ShouldBe(starts);
    }

    /// <summary>The same list's four that are not conditions, and none of them for the control.</summary>
    [TestCase(false, false, false, 0, false)]
    [TestCase(true, false, false, 0, true)]
    [TestCase(false, true, false, 0, true)]
    [TestCase(false, false, true, 0, true)]
    [TestCase(false, false, false, 1, true)]
    public void HandleTaunting_AStunALossAHighFiveOrAForcedCamera_StartsTheCamera(bool stunned, bool loser, bool highFive, int force, bool starts)
    {
        TauntCamera camera = new();

        camera.CalcView(Input() with { ControlStunned = stunned, Loser = loser, ReadyToHighFive = highFive, ForceTauntCam = force });

        camera.IsThirdPerson.ShouldBe(starts);
    }

    /// <summary>The list that ends it (`:5711-5724`) is longer: Bonk and the Thriller keep a camera that is out.</summary>
    [TestCase(PlayerConditions.Taunting, true)]
    [TestCase(PlayerConditions.HalloweenKart, true)]
    [TestCase(PlayerConditions.Phase, true)]
    [TestCase(PlayerConditions.HalloweenThriller, true)]
    [TestCase(PlayerConditions.Burning, false)]
    public void HandleTaunting_AfterATaunt_KeepsTheCameraWhereTheSecondListNamesTheCondition(int condition, bool keeps)
    {
        TauntCamera camera = Out(frames: 5);

        camera.CalcView(Input() with { Conditions = With(condition) });

        camera.IsThirdPerson.ShouldBe(keeps);
    }

    /// <summary>The dead lose it but under `m_nForceTauntCam` 2 (`:5711`).</summary>
    [TestCase(1, false)]
    [TestCase(2, true)]
    public void HandleTaunting_TheDead_KeepItOnlyUnderAForcedCameraOfTwo(int force, bool keeps)
    {
        TauntCamera camera = new();
        Step(camera, Input() with { ForceTauntCam = force });

        Step(camera, Input() with { ForceTauntCam = force, Alive = false });

        camera.IsThirdPerson.ShouldBe(keeps);
    }

    /// <summary>
    /// 300 units a second to 150 (`:5751-5755`), 10 a frame at 30. The first frame is at the eyes, as `m_flTargetFraction` is 0 until
    /// the first `PositionCamera`, which waits for the next frame's `CAM_Think`.
    /// </summary>
    [Test]
    public void CalcView_ATauntInTheOpen_SlidesOutAtTheConVarsSpeedToItsDistance()
    {
        TauntCamera camera = new();

        float[] distances = [.. Enumerable.Range(0, 17).Select(_ => Distance(Step(camera, Input() with { Conditions = Taunting })))];

        distances.ShouldBe([0f, 20f, 30f, 40f, 50f, 60f, 70f, 80f, 90f, 100f, 110f, 120f, 130f, 140f, 150f, 150f, 150f], 0.001f);
    }

    /// <summary>
    /// TF2's film: the distances over the settled one are 0, .488, .851 and 1 in the first four pictures. Two flag arrows paint on 2fort,
    /// each a `CalcView` of its own (`tf_hud_flagstatus.cpp:180`), and a wall 96 units behind stops the 14 unit hull at 82.
    /// </summary>
    [Test]
    public void CalcView_TwoFlagArrowsPaintedAndAWallBehind_GivesTheFilmsPictures()
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Conditions = Taunting, Trace = WallBehind(96f) };
        List<float> distances = [];
        for (int picture = 0; picture < 6; picture++)
        {
            distances.Add(Distance(Step(camera, input)));
            camera.HandleTaunting(input);
            camera.HandleTaunting(input);
        }

        distances[5].ShouldBe(82f, 0.001f);
        distances.Select(distance => distance / 82f).ShouldBe([0f, 0.488f, 0.851f, 1f, 1f, 1f], 0.005f);
    }

    /// <summary>His own trace is of `COLLISION_GROUP_DEBRIS` (`c_tf_player.cpp:5773`), `PositionCamera`'s two of `COLLISION_GROUP_NONE` (`cam_thirdperson.cpp:165`).</summary>
    [Test]
    public void CalcView_AWallBehind_IsAskedForByTheGroupOfEachTrace()
    {
        List<(float Half, bool Debris)> asked = [];
        TauntCameraTrace wall = WallBehind(40f);
        TauntCamera camera = new();
        TauntCameraInput input = Input() with
        {
            Conditions = Taunting,
            Trace = (from, to, half, debris) =>
            {
                asked.Add((half, debris));
                return wall(from, to, half, debris);
            },
        };

        for (int frame = 0; frame < 6; frame++)
        {
            Step(camera, input);
        }

        asked.Distinct().Order().ShouldBe([(9f, true), (14f, false)]);
        asked.Count(static trace => !trace.Debris).ShouldBeGreaterThan(asked.Count(static trace => trace.Debris), "the third, straight back, was asked too");
    }

    /// <summary>The way back is one step, by `clamp( cur, cur, 0 )` (`:5754`, `mathlib.h:130`): the film's picture 238.</summary>
    [Test]
    public void CalcView_TheTauntOver_IsBackInHisHeadInTheSameFrame()
    {
        TauntCamera camera = Out(frames: 30);
        Distance(camera.View).ShouldBe(150f, 0.001f);

        Step(camera, Input()).ShouldBeNull();

        camera.IsThirdPerson.ShouldBeFalse();
    }

    /// <summary>
    /// The camera's angles go half the way to the view's each frame (`flLag` 2, `in_camera.cpp:622-630`), whatever a frame lasts, and all
    /// of it within a degree.
    /// </summary>
    [Test]
    public void Think_TheViewTurned_FollowsHalfTheWayAFrame()
    {
        TauntCamera camera = Out(frames: 3);
        TauntCameraInput turned = Input() with { Conditions = Taunting, ViewAngles = (16f, 350f) };

        (float Pitch, float Yaw)[] angles = [.. Enumerable.Range(0, 6).Select(_ => Step(camera, turned)!.Value.Angles).Select(at => (at.Pitch, at.Yaw))];

        // From 0 to 350 is ten degrees the short way. `ClampRange180` leaves each in -180 to 180.
        angles.Select(at => at.Pitch).ShouldBe([8f, 12f, 14f, 15f, 16f, 16f], 0.001f);
        angles.Select(at => at.Yaw).ShouldBe([-5f, -7.5f, -8.75f, -9.375f, -10f, -10f], 0.001f);
    }

    /// <summary>Behind him and level with where he looks: down 90 degrees, the camera is above him.</summary>
    [TestCase(0f, 0f, -150f, 0f, 0f)]
    [TestCase(0f, 90f, 0f, -150f, 0f)]
    [TestCase(90f, 0f, 0f, 0f, 150f)]
    public void CalcView_ByWhereHeLooks_StandsBehindThat(float pitch, float yaw, float x, float y, float z)
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Conditions = Taunting, ViewAngles = (pitch, yaw) };
        TauntCameraView? view = null;
        for (int frame = 0; frame < 20; frame++)
        {
            view = Step(camera, input);
        }

        Vector3.Distance(view!.Value.Offset, new Vector3(x, y, z)).ShouldBeLessThan(0.001f);
    }

    /// <summary>`tf_taunt_first_person 1` (`:5565`) stays in his head.</summary>
    [Test]
    public void CalcView_UnderTheFirstPersonConVar_StaysAtTheEyes()
    {
        TauntCamera camera = new();

        Step(camera, Input() with { Conditions = Taunting, ConVars = name => name == "tf_taunt_first_person" ? "1" : null }).ShouldBeNull();
    }

    /// <summary>
    /// A taunt item's own distances (`tf_player_shared.cpp:13183-13194`), which its `OnDataChanged` hands over after the view: the one item
    /// shipped with any is 10 units lower. A distance of 0 leaves what stands.
    /// </summary>
    [TestCase(0f, -10f, 150f, -10f)]
    [TestCase(60f, 0f, 60f, 0f)]
    public void TakeItemDistances_ATauntItem_SettlesAtItsOwn(float back, float up, float behind, float above)
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Conditions = Taunting };
        Step(camera, input);
        camera.TakeItemDistances(back, up);
        TauntCameraView? view = null;
        for (int frame = 0; frame < 20; frame++)
        {
            view = Step(camera, input);
        }

        view!.Value.Offset.ShouldBe(new Vector3(-behind, 0f, above));
    }

    /// <summary>A kart's 225 (`tf_player_shared.cpp:5518-5520`).</summary>
    [Test]
    public void SetTargets_AKart_SettlesAtTheKartsDistance()
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Conditions = With(PlayerConditions.HalloweenKart) };
        Step(camera, input);
        camera.SetTargets(225f, 0f);
        for (int frame = 0; frame < 30; frame++)
        {
            Step(camera, input);
        }

        Distance(camera.View).ShouldBe(225f, 0.001f);
    }

    /// <summary>`RecvProxy_MatchSummary` puts it back as the summary arrives, and `TurnOnTauntCam` starts none while it shows.</summary>
    [Test]
    public void ReceiveMatchSummary_WhileTheCameraIsOut_PutsItBackForGood()
    {
        TauntCamera camera = Out(frames: 5);
        TauntCameraInput input = Input() with { Conditions = Taunting, ShowMatchSummary = true };
        camera.ReceiveMatchSummary(input with { ShowMatchSummary = false });
        camera.IsThirdPerson.ShouldBeTrue("the control: no summary yet");

        camera.ReceiveMatchSummary(input);
        bool arrived = camera.IsThirdPerson;
        Step(camera, input);

        (arrived, camera.IsThirdPerson).ShouldBe((false, false));
    }

    /// <summary>`TurnOnTauntCam`'s first test (`c_tf_player.cpp:5545`): a taunt begun while the summary shows takes no camera out.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void HandleTaunting_ATauntBegunInTheMatchSummary_StaysAtTheEyes(bool summary)
    {
        TauntCamera camera = new();

        Step(camera, Input() with { Conditions = Taunting, ShowMatchSummary = summary });

        camera.IsThirdPerson.ShouldBe(!summary);
    }

    /// <summary>`tf_tauntcam_dist` and `tf_tauntcam_speed` are read, not taken at their defaults: 600 a second is 20 a frame, to 75.</summary>
    [Test]
    public void CalcView_UnderTheWatchersDistanceAndSpeed_GoesByThem()
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with
        {
            Conditions = Taunting,
            ConVars = static name => name switch { "tf_tauntcam_dist" => "75", "tf_tauntcam_speed" => "600", _ => null },
        };

        float[] distances = [.. Enumerable.Range(0, 5).Select(_ => Distance(Step(camera, input)))];

        distances.ShouldBe([0f, 40f, 60f, 75f, 75f], 0.001f);
    }

    /// <summary>`UpdateOnRemove` (`c_tf_player.cpp:4196-4206`): a new local player starts in first person, and his own taunt from nothing.</summary>
    [Test]
    public void Follow_ANewLocalPlayer_StartsAfresh()
    {
        TauntCamera camera = new();
        ClientEntityList list = new(_ => false);
        camera.Follow(list.Create(1), Input());
        for (int frame = 0; frame < 5; frame++)
        {
            Step(camera, Input() with { Conditions = Taunting });
        }

        camera.Follow(list.Create(2), Input());
        bool removed = camera.IsThirdPerson;
        Step(camera, Input() with { Conditions = Taunting });

        removed.ShouldBeFalse();
        Distance(Step(camera, Input() with { Conditions = Taunting })).ShouldBe(20f, 0.001f);
    }

    /// <summary>
    /// `tf_medieval_thirdperson 1` in medieval mode (`:427-439`): 125 behind and 25 to the right of the VIEW's angles, reached over half a
    /// second (`GetDistanceFraction`), where the 10 down is multiplied by `1 - 1` and never seen.
    /// </summary>
    [Test]
    public void SetAppropriate_MedievalForAWatcherWhoAskedForIt_StandsAtItsOwnOffset()
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Medieval = true, ConVars = name => name == "tf_medieval_thirdperson" ? "1" : null };
        camera.SetAppropriate(input);

        Vector3 first = Step(camera, input)!.Value.Offset;
        Vector3 half = Step(camera, input with { CurTime = 10.25f })!.Value.Offset;
        Vector3 whole = Step(camera, input with { CurTime = 10.5f })!.Value.Offset;

        (first, half, whole).ShouldBe((Vector3.Zero, new Vector3(-62.5f, -12.5f, 0f), new Vector3(-125f, -25f, 0f)));
    }

    /// <summary>The same map for a watcher who did not: `tf_medieval_thirdperson` is 0.</summary>
    [Test]
    public void SetAppropriate_MedievalByDefault_StaysInFirstPerson()
    {
        TauntCamera camera = new();
        TauntCameraInput input = Input() with { Medieval = true };
        camera.SetAppropriate(input);

        Step(camera, input).ShouldBeNull();
    }

    /// <summary>A ghost is forced (`:429`), and `TurnOffTauntCam_Finish`'s own `SetAppropriateCamera` lets go once he is none.</summary>
    [Test]
    public void SetAppropriate_AGhostNoLonger_IsBackInFirstPerson()
    {
        TauntCamera camera = new();
        TauntCameraInput ghost = Input() with { Conditions = With(PlayerConditions.HalloweenGhostMode) };
        Step(camera, ghost);
        camera.SetAppropriate(ghost);
        Step(camera, ghost);
        bool out_ = camera.IsThirdPerson;

        Step(camera, Input());
        Step(camera, Input());

        (out_, camera.IsThirdPerson).ShouldBe((true, false));
    }

    private static TauntCamera Out(int frames)
    {
        TauntCamera camera = new();
        for (int frame = 0; frame < frames; frame++)
        {
            Step(camera, Input() with { Conditions = Taunting });
        }

        return camera;
    }

    /// <summary>One frame in the engine's order: `CAM_Think`, then `SetUpViews`.</summary>
    private static TauntCameraView? Step(TauntCamera camera, TauntCameraInput input)
    {
        camera.Think(input);
        camera.CalcView(input);
        return camera.View;
    }

    private static float Distance(TauntCameraView? view) => view?.Offset.Length() ?? -1f;

    private static TauntCameraInput Input() =>
        new(Alive: true, default, ControlStunned: false, Loser: false, ReadyToHighFive: false, ForceTauntCam: 0, new Vector3(0f, 0f, 68f), (0f, 0f), 10f, Frame);

    private static PlayerConditions With(int condition) => (condition / 32) switch
    {
        0 => new(1 << condition, 0, 0, 0, 0),
        1 => new(0, 1 << (condition - 32), 0, 0, 0),
        _ => new(0, 0, 1 << (condition - 64), 0, 0),
    };

    /// <summary>A wall across the way back, <paramref name="distance"/> units behind the eye, which a hull meets with its side.</summary>
    private static TauntCameraTrace WallBehind(float distance) =>
        (from, to, half, _) => from.X - to.X <= distance - half ? 1f : (distance - half) / (from.X - to.X);
}
