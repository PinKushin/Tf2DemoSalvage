using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.AnimatedPlayer;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The two poses of a dead player `GetRagdollInitBoneArrays` takes, at `curtime` and 0.05 seconds before (`c_baseanimating.cpp:4774-4793`,
/// `c_tf_player.cpp:890-911`; B1227).
/// </summary>
public sealed class PoseOfTheDeadConformanceTests
{
    private const float FrameTime = 0.015f, Interpolation = 0.1f;

    /// <summary>He looks ever further down, by 1.8 degrees a frame, which `body_pitch` on −90 to 90 has as 0.01 less.</summary>
    private static AnimatedPlayer Looking(bool recorder, out float curTime)
    {
        AnimatedPlayer player = new(
            new ModelFacts([false], StaticProp: false, SequenceLoops: null) { PoseParameters = [new("body_pitch", -90f, 90f, 0f)] }, recorder);
        curTime = 1f;

        for (int frame = 0; frame < 30; frame++)
        {
            curTime += FrameTime;
            player.Receive(Property("DT_TFNonLocalPlayerExclusive", "m_angEyeAngles[0]", 1.8f * frame));
            player.Frame(curTime, FrameTime);
        }

        return player;
    }

    /// <summary>
    /// `Interpolate( flTime )` takes his pose parameters too, from the interpolation's 0.1 seconds back, less the frame each is stamped early by, latched
    /// before `FrameAdvance` moves `m_flAnimTime` (`c_baseanimating.cpp:5134-5146`): 5.67 frames behind the one drawn, and 9 for the pose before. His
    /// cycle is the same in both.
    /// </summary>
    [Test]
    public void PoseOfTheDead_AManWhoTurnsHisAim_HasItAtBothTimes()
    {
        AnimatedPlayer player = Looking(recorder: false, out float now);
        float drawn = player.Entity.PoseParameters[0];

        HostPlayerPose pose = player.List.PoseOfTheDead(AnimatedPlayer.Index, new ClientFrameClock(now, Interpolation, now)).ShouldNotBeNull();

        drawn.ShouldBeLessThan(0.3f, "the control: he looks down");
        pose.PoseParameters[0].ShouldBe(drawn + (0.01f * (Interpolation - FrameTime) / FrameTime), 0.0005f);
        LimbSwing swing = pose.Bones.Swing.ShouldNotBeNull();
        swing.PoseParameters[0].ShouldBe(drawn + (0.01f * (Interpolation - FrameTime + LimbSwing.Seconds) / FrameTime), 0.0005f);
        swing.Cycle.ShouldBe(pose.Cycle);
    }

    /// <summary>`LimbSwing` is `with`-made: the living's shared state stays without one.</summary>
    [Test]
    public void PlayerPose_OfTheLiving_HasNoSwing()
    {
        AnimatedPlayer player = Looking(recorder: false, out float now);
        _ = player.List.PoseOfTheDead(AnimatedPlayer.Index, new ClientFrameClock(now, Interpolation, now));

        player.Entity.PlayerPose().ShouldNotBeNull().Bones.Swing.ShouldBeNull();
    }
}
