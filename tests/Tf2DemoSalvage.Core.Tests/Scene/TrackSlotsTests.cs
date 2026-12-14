using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The change points the per-frame latch's walks step over (B891 round 26, Gemini, Sonnet, Fable): the move-child clause
/// of `ShouldInterpolate()` walks up the root's ancestors as well as down its children (`DemoTimeline.AMoveChildInterpolates`
/// reads each ancestor's parent and occupant at the tick), so an ancestor's own state change is a change point too.
/// </summary>
public sealed class TrackSlotsTests
{
    /// <summary>
    /// Slot 2 hangs from slot 1 from tick 10 and slot 3 from slot 2; slot 1 restates at 50 (hung from 9 from then).
    /// Nothing below slot 2 changes after 10, so before the fix only 10 was reported, and nothing after 20.
    /// </summary>
    [Test]
    public void DescendantsStateSetAt_AnAncestorChangedAtFifty_ReportsFifty()
    {
        TrackSlots slots = Hierarchy();

        slots.DescendantsStateSetAt(2, 60).ShouldBe(50);
    }

    /// <summary>The forward question of the same fixture: from 20, the ancestor's change at 50 is the next.</summary>
    [Test]
    public void DescendantsStateChangesAfter_AnAncestorChangingAtFifty_ReportsFifty()
    {
        TrackSlots slots = Hierarchy();

        slots.DescendantsStateChangesAfter(2, 20).ShouldBe(50);
    }

    private static TrackSlots Hierarchy()
    {
        ScenePropTrack ancestor = new(entityIndex: 1, "models/props_gameplay/door.mdl");
        ancestor.Add(10, new ScenePose { X = 1f }, appliedAt: 10);
        ancestor.Stamp(10);
        ancestor.AttachedTo = 9;
        ancestor.Add(50, new ScenePose { X = 2f }, appliedAt: 50);
        ancestor.Stamp(50);

        ScenePropTrack root = new(entityIndex: 2, "models/props_gameplay/door.mdl") { AttachedTo = 1 };
        root.Add(10, new ScenePose { X = 3f }, appliedAt: 10);
        root.Stamp(10);

        ScenePropTrack child = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        child.Add(10, new ScenePose { X = 4f }, appliedAt: 10);
        child.Stamp(10);

        return new TrackSlots([ancestor, root, child]);
    }

    /// <summary>
    /// A finished set's index answers as the walk over every occupant does, at every tick (B933 round 8: the walk over a
    /// player slot's thousands of occupants held the classifier 1.1 s a chunk). The occupants cover what the index
    /// treats apart: ended before the tick, born after it, alive across it, never ended, a keyframe stamped behind the one
    /// before it, a lone far keyframe spanning buckets, and facts changing on their own.
    /// </summary>
    [Test]
    public void DescendantsStateChangesAfter_AFinishedSet_AnswersAsTheWalkAtEveryTick()
    {
        List<ScenePropTrack> tracks = [];
        ScenePropTrack root = new(entityIndex: 2, "models/props_gameplay/door.mdl") { AttachedTo = 1 };
        root.Add(10, new ScenePose { X = 1f }, appliedAt: 10);
        root.Stamp(10);
        tracks.Add(root);

        for (int life = 0; life < 40; life++)
        {
            int born = life * 70;
            ScenePropTrack child = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
            child.Add(born, new ScenePose { X = life }, appliedAt: born);
            child.Stamp(born);
            child.Add(born + 30, new ScenePose { X = life + 0.5f }, appliedAt: born + 30);
            child.AttachedTo = life % 2 == 0 ? 2 : 4;
            child.Stamp(born + 45);

            if (life % 5 != 4)
            {
                child.End(born + 60);
            }

            tracks.Add(child);
        }

        ScenePropTrack regressing = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        regressing.Add(1500, new ScenePose { X = 7f }, appliedAt: 1500);
        regressing.Add(1400, new ScenePose { X = 8f }, appliedAt: 1500);
        regressing.Add(1600, new ScenePose { X = 9f }, appliedAt: 1600);
        regressing.Stamp(1500);
        regressing.End(1700);
        tracks.Add(regressing);

        ScenePropTrack far = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        far.Add(100, new ScenePose { X = 5f }, appliedAt: 100);
        far.Stamp(100);
        far.Add(5000, new ScenePose { X = 6f }, appliedAt: 5000);
        far.End(5100);
        tracks.Add(far);

        TrackSlots walked = new(tracks);
        TrackSlots indexed = new(tracks) { Finished = true };

        HashSet<int?> answers = [];

        for (int tick = -5; tick < 5200; tick++)
        {
            int? expected = walked.DescendantsStateChangesAfter(2, tick);
            answers.Add(expected);
            indexed.DescendantsStateChangesAfter(2, tick).ShouldBe(expected, $"at {tick}");
        }

        // The control: the walk answers many different ticks, so agreeing is not agreeing on one answer.
        answers.Count.ShouldBeGreaterThan(100);
    }

    /// <summary>
    /// A slot nothing ever hung from reports nothing, its ancestors' changes included: the move-child clause answers
    /// false for it without reading them (round 27, Sonnet).
    /// </summary>
    [Test]
    public void DescendantsStateSetAt_ASlotWithNoChildren_ReportsNothing()
    {
        TrackSlots slots = Hierarchy();

        slots.DescendantsStateSetAt(3, 60).ShouldBe(int.MinValue);
        slots.DescendantsStateChangesAfter(3, 20).ShouldBeNull();
    }
}
