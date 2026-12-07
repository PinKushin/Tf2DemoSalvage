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
    /// Slot 2 hangs from slot 1 from tick 10; slot 1 restates at 50 (hung from 9 from then). Slot 2 has no children,
    /// so before the fix nothing below it reported anything: <see cref="int.MinValue"/> and null.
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

        return new TrackSlots([ancestor, root]);
    }
}
