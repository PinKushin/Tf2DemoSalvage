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

    private static ScenePropTrack Trimmed()
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        track.Add(10, Pose(1f, 4));
        track.Add(11, Pose(2f, 4));
        track.Add(12, Pose(3f, 4));
        track.Add(13, Pose(4f, 4));
        track.TrimBefore(13);

        return track;
    }

    /// <remarks>
    /// **After a trim, Keyframes is the list of what is held, and keeps the list contract** (D217 step 3): of four
    /// keyframes, a cut at 13 drops two; Count, the indexer and enumeration agree on the two held, ticks 12 and 13, and
    /// AppliedAt is indexed the same way.
    /// </remarks>
    [Test]
    public void Keyframes_AfterATrim_AreTheHeldOnesUnderOneContract()
    {
        ScenePropTrack track = Trimmed();

        track.HeldKeyframeCount.ShouldBe(2, "the control: the trim dropped two");
        track.Keyframes.Count.ShouldBe(2);
        track.Keyframes.Select(keyframe => keyframe.Tick).ShouldBe([12, 13]);
        (track.Keyframes[0].Tick, track.AppliedAt(0)).ShouldBe((12, 12));
        Should.Throw<ArgumentOutOfRangeException>(() => track.Keyframes[2]);
    }

    /// <remarks>**The birth survives a trim**: the first keyframe's tick and pose, which `Alive` and a projectile's age read.</remarks>
    [Test]
    public void TrimBefore_FirstTwoDropped_KeepsTheFirstTickAndPose()
    {
        ScenePropTrack track = Trimmed();

        (track.FirstTick, track.FirstPose.X).ShouldBe((10, 1f));
    }

    /// <remarks>
    /// **A trim keeps the no-interpolation flag in force at the cut and drops the older ones** (B880 review 6): eight
    /// updates at 10..17 alternate the flag, false first, so each is a change held; a cut at 15 keeps 15 (true, in force
    /// there), 16 and 17 — three of eight.
    /// </remarks>
    [Test]
    public void TrimBefore_AfterSeveralToggles_KeepsTheFlagInForceAndDropsTheOlder()
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        for (int tick = 10; tick <= 17; tick++)
        {
            track.Add(tick, Pose(tick, 4) with { NoInterpolationFrame = tick % 2 == 1 });
        }

        track.NoInterpolationFlagsHeld.ShouldBe(8, "the control: every update changed the flag");

        track.TrimBefore(15);

        track.NoInterpolationFlagsHeld.ShouldBe(3, "15, 16 and 17 are kept; 10 to 14 are dropped");
        track.Held(15d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("15's update, in force at the cut");
        track.Held(16d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("16's update");
    }

    /// <remarks>
    /// **A trim gives back the capacity** (D217 step 4): a track grown to 1,000 keyframes and trimmed near its end copies
    /// one stored array exactly as long as the keyframes it kept, not the 1,024 it grew to.
    /// </remarks>
    [Test]
    public void TrimBefore_AfterAThousand_CopiesOnlyTheKeptKeyframes()
    {
        ScenePropTrack track = new(1, "models/a.mdl");

        for (int tick = 1; tick <= 1000; tick++)
        {
            track.Add(tick, Pose(tick, 4, 0.5f));
        }

        track.TrimBefore(999);
        System.Collections.Generic.Dictionary<Type, (long Objects, long Elements)> created = [];
        StateCopy.Of(track, new System.Collections.Generic.HashSet<object>(), prior: null, out _, created);

        // Keyframe 999 is index 998; the trim keeps one before it, so 997 of 1,000 go and 3 stay.
        track.Keyframes.Count.ShouldBe(3);
        created.Single(entry => entry.Key.Name == "Stored[]").Value.ShouldBe((1L, 3L));
        // The ints, by arithmetic: three applied-at lists of 3 (one per kept keyframe) = 9, and four histories — origin,
        // cycle, pose parameters, bone controllers (B876) — of five int lists, each keeping 2 + HistoryTail (8) = 10 entries
        // = 200; 209 in 23 arrays, plus one empty array (an int list holding nothing, not traced to its field); and the
        // arming lists of the cycle, the pose parameters and the controllers (B876 review 2), one entry each — the creation,
        // since the latches change nothing after it: 212 in 27. And the interpolation-list arrivals (B876 review 3), every
        // update a latch, kept from the last at or before the cut — 999 and 1000: 214 in 28; and the settle cursor each of the
        // three armed variables carries across the trim (item 5), one dictionary entry whose buckets are a 3-slot int array:
        // 223 in 31. Untrimmed, each would be its 1,024-slot capacity. Less each history's changetimes, a float list since
        // B876 session 5g (four lists of 10): 183 in 27. Plus the no-interpolation flag's tick list (B880 review 5): one change
        // ever, so a list's first capacity of 4 — 28 and 187. Plus the packet curtimes (B880 review 12b item 5): one
        // difference ever, its tick list and its value list at capacity 4 — 30 and 195. Plus each history's latest
        // change per component across the trim (B920), one slot per component: 6 + 2 + 24 + 4 = 36 in 4 — 34 and 231.
        // Plus the simulation history's settle cursors carried across the trim (B920 round 4), the origin's and the
        // angles' in one dictionary, whose buckets are a 3-slot int array: 35 and 234. Plus the var map's arms carried
        // across the trim (B920 round 8, item 3), the creation's and the origin's latest in one dictionary: 36 and 237.
        // Plus the pruned floor each interpolated variable held at the cut (B920 round 12), the var map's four and the
        // controllers', five entries in one dictionary, whose buckets are a 7-slot int array: 37 and 244. Plus every entry the
        // engine's list still held at the cut (B920 lead's review): the latch at 999 prunes below 999 − 8 − 3.33 = 987.67 and
        // keeps the first entry under it and two more (`interpolatedvar.h:782-795`), so 985-1,000 stay, 16 where the tail
        // kept 10 — six more in each history's four int lists: 37 and 340. The seeds a view's unseen reset reads (B920 lead's
        // review) are no int array: one cycle and sequence held from 985 to 997, so one entry.
        created[typeof(int[])].ShouldBe((37L, 340L));
        created.Single(entry => entry.Key == typeof(ValueTuple<int, float, int>[])).Value.ShouldBe((1L, 1L));
    }
}
