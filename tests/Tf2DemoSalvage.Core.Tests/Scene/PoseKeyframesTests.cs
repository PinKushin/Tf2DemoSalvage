using System;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A track's keyframes store the moving half inline and share the rest with the keyframe before (D217); a reader must
/// get back exactly the values it stored, and the repeat test must keep the answers it always gave.
/// </summary>
/// <remarks>
/// **Why it exists**: one 336-byte `ScenePose` per keyframe was 856 MB of f12's timeline, while `prop-churn` measured
/// nothing but position and angles changing on more than 1.3% of keyframes.
/// </remarks>
public sealed class PoseKeyframesTests
{
    private static ScenePose Pose(float x, int sequence, params float[] parameters) =>
        new() { X = x, Y = 2f, Z = 3f, Yaw = 90f, Sequence = sequence, Cycle = 0.25f, PoseParameters = parameters };

    /// <remarks>**The sharing**: an equal rest is handed over by reference, lists included, with the position kept.</remarks>
    [Test]
    public void Keyframes_RestEqualByValueOnly_SharesTheEarlierListAndKeepsEachPosition()
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        track.Add(10, Pose(1f, 4, 0.5f, 0.75f));
        track.Add(11, Pose(5f, 4, 0.5f, 0.75f));

        (int _, ScenePose first) = track.Keyframes[0];
        (int tick, ScenePose second) = track.Keyframes[1];

        (tick, first.X, second.X, second.Y, second.Yaw, second.Sequence).ShouldBe((11, 1f, 5f, 2f, 90f, 4));
        second.PoseParameters.ShouldBeSameAs(first.PoseParameters);
        second.PoseParameters.ShouldBe([0.5f, 0.75f]);
    }

    /// <remarks>
    /// **A +0 stated after a −0 reads back as the +0** (B876 review 3, second round): the record's equality calls them
    /// equal, so the scalars and the layer records shared the −0. Each field kind: a float scalar (the cycle), a nullable
    /// float (the speed), a double (the animation start) and a layer record's weight. The first keyframe keeps its −0, the
    /// control that the store kept what it was given.
    /// </remarks>
    [TestCase("cycle")]
    [TestCase("speed")]
    [TestCase("start")]
    [TestCase("layer")]
    public void Keyframes_APositiveZeroAfterANegativeZero_ReadsBackThePositiveZero(string field)
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        ScenePose Stated(float zero) => field switch
        {
            "cycle" => new ScenePose { Cycle = zero },
            "speed" => new ScenePose { Speed = zero },
            "start" => new ScenePose { AnimationStartSeconds = zero },
            _ => new ScenePose { LayerElements = [new SceneAnimationLayer(Order: 1, Sequence: 7, Cycle: 0.5f, Weight: zero)] },
        };

        long Read(int index)
        {
            ScenePose pose = track.Keyframes[index].Pose;

            return field switch
            {
                "cycle" => BitConverter.SingleToInt32Bits(pose.Cycle),
                "speed" => BitConverter.SingleToInt32Bits(pose.Speed!.Value),
                "start" => BitConverter.DoubleToInt64Bits(pose.AnimationStartSeconds),
                _ => BitConverter.SingleToInt32Bits(pose.LayerElements[0].Weight),
            };
        }

        track.Add(10, Stated(-0f) with { X = 1f });
        track.Add(11, Stated(0f) with { X = 2f });

        bool wide = field == "start";
        (Read(0), Read(1)).ShouldBe((wide ? BitConverter.DoubleToInt64Bits(-0d) : BitConverter.SingleToInt32Bits(-0f), 0L));
    }

    /// <remarks>**No sharing across a change**: a rest that differs anywhere reads back as its own.</remarks>
    [Test]
    public void Keyframes_RestDiffersInOneListValue_ReadsBackItsOwnValues()
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        track.Add(10, Pose(1f, 4, 0.5f));
        track.Add(11, Pose(1f, 4, 0.6f));
        track.Add(12, Pose(1f, 7, 0.6f));

        track.Keyframes.Select(keyframe => (keyframe.Pose.Sequence, keyframe.Pose.PoseParameters[0]))
            .ShouldBe([(4, 0.5f), (4, 0.6f), (7, 0.6f)]);
    }

    /// <remarks>
    /// **The repeat test is unchanged**: it compares the pose last GIVEN, so the same pose twice is one keyframe even
    /// though the stored one now holds a list shared from before it.
    /// </remarks>
    [Test]
    public void Add_SamePoseAfterASharedOne_IsDroppedAsARepeat()
    {
        ScenePropTrack track = new(1, "models/a.mdl");
        ScenePose second = Pose(5f, 4, 0.5f);

        track.Add(10, Pose(1f, 4, 0.5f));
        track.Add(11, second);
        track.Add(12, second);

        track.KeyframeCount.ShouldBe(2);
    }
}
