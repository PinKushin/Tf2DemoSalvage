using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// When <see cref="InterpolatedHistory.AnchoredCopy"/> answers that the stored history already IS the engine's list for a
/// view's reset (null), and when it builds the list (B879 reviews 2-4). The engine's list after `Reset()` is three
/// entries at the reset's `curtime` holding the value it seeded (`interpolatedvar.h:740-751`), then each later latch.
/// </summary>
public sealed class AnchoredCopyTests
{
    private static readonly float[] Seed = [0.35f, 0f];

    /// <summary>A history with one latch at 30 and then a stored `Reset()` at 35 seeding 0.35.</summary>
    private static InterpolatedHistory ResetAt35()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(30, 30, [0.30f, 0f]);
        history.Reset(35, Seed);

        return history;
    }

    /// <summary>**The stored reset is the engine's list**: three entries at 35 seeding 0.35, nothing after — no copy.</summary>
    [Test]
    public void AnchoredCopy_AStoredResetAtTheAnchor_IsNotBuilt()
    {
        InterpolatedHistory history = ResetAt35();

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldBeNull();
    }

    /// <summary>The control: the same history, anchored at a reset seeding another value, is copied.</summary>
    [Test]
    public void AnchoredCopy_AStoredResetWithAnotherSeed_IsBuilt()
    {
        InterpolatedHistory history = ResetAt35();

        history.AnchoredCopy(history.AnchorAt(35, new float[] { 0.36f, 0f })!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **An entry stored after the reset at its own tick is not in the engine's list** (review 3, the cavecrew reviewer):
    /// the anchor's seed is then that entry, not the reset's third, so the copy replays from it.
    /// </summary>
    [Test]
    public void AnchoredCopy_AnEntryReceivedAtTheResetsTickAfterIt_IsBuilt()
    {
        InterpolatedHistory history = ResetAt35();
        history.Add(36, 35, [0.36f, 0f]);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **Three latches received at the anchor's tick are not a reset** (review 3, Fable): a history's first entries start a
    /// generation too, but carry their animation times (30, 31, 32), where a reset's carry its arrival.
    /// </summary>
    [Test]
    public void AnchoredCopy_ThreeLatchesReceivedAtTheAnchorsTick_AreBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(30, 35, Seed);
        history.Add(31, 35, Seed);
        history.Add(32, 35, Seed);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **Each of the three entries is checked, not the first alone** (review 4, Fable): latches received at 35 with
    /// animation times 35, 36, 37 holding 0.35, 0.40, 0.35. The first and the last look like the reset's; the middle one is
    /// a change the engine's three-0.35 list never had.
    /// </summary>
    [Test]
    public void AnchoredCopy_LatchesWhoseFirstLooksLikeAReset_AreBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 35, Seed);
        history.Add(36, 35, [0.40f, 0f]);
        history.Add(37, 35, Seed);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }
}
