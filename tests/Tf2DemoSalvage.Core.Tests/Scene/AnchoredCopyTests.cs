using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// When <see cref="InterpolatedHistory.AnchoredCopy"/> answers that the stored history already IS the engine's list for a
/// view's reset (null), and when it builds the list (B879 reviews 2-6). The engine's list after `Reset()` is three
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
    /// **The copy's reset is stamped where the engine's was** (B891 lead review): `Reset()` stamps its three entries
    /// with `curtime` (`interpolatedvar.h:746-748`), which under a lagging client clock is not the arrival (B880), and
    /// the anchor carries it as its stamp. Stamped 33, arriving 35: the copy's reset entries change at 33. Control, an
    /// anchor with no stamp: 35.
    /// </summary>
    /// <param name="stamp">The anchor's stamp, or null.</param>
    /// <param name="expected">The changetime of the copy's first reset entry.</param>
    [TestCase(33, 33.0)]
    [TestCase(null, 35.0)]
    public void AnchoredCopy_AnAnchorStampedOffItsArrival_StampsTheResetEntries(int? stamp, double expected)
    {
        InterpolatedHistory history = ResetAt35();
        HistoryAnchor anchor = history.AnchorAt(35, new float[] { 0.36f, 0f }, stamp).ShouldNotBeNull();

        history.AnchoredCopy(anchor, arrivedBy: 40).ShouldNotBeNull().ChangeTimeAt(0).ShouldBe(expected);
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
    /// **More than the first entry is checked** (review 4, Fable): latches received at 35 with animation times 35, 36, 37
    /// holding 0.35, 0.40, 0.35. The first looks like a reset's entry; the middle one is a change the engine's three-0.35
    /// list never had.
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

    /// <summary>
    /// **The third entry is checked** (review 5, the cavecrew reviewer and Sonnet): three unflushed entries received and
    /// changed at 35, the first two holding the seed, the third another value — the reset's first two and something else.
    /// </summary>
    [Test]
    public void AnchoredCopy_AResetsFirstTwoAndAnotherThird_AreBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 35, Seed, flushNewer: false);
        history.Add(35, 35, Seed, flushNewer: false);
        history.Add(35, 35, [0.40f, 0f], flushNewer: false);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **The middle entry's value is checked** (review 5, Fable): three unflushed entries received and changed at 35, the
    /// first and the third holding the seed, the middle another value.
    /// </summary>
    [Test]
    public void AnchoredCopy_AnotherValueBetweenTwoResetEntries_IsBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 35, Seed, flushNewer: false);
        history.Add(35, 35, [0.40f, 0f], flushNewer: false);
        history.Add(35, 35, Seed, flushNewer: false);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **Fewer than three entries are not a reset** (review 5, Fable): one latch received and changed at 35 holding the
    /// seed; the anchor's seed is the generation's first entry, not its third. The seed clause is also the loop's bounds
    /// guard: weakened, this reads past the end and throws, which is how its sabotage reddens (review 6, Fable).
    /// </summary>
    [Test]
    public void AnchoredCopy_OneEntryAtTheAnchorsTick_IsBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 35, Seed);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **A stored reset a later latch flushed is still the engine's list** (review 6, Fable): a reset at 35, then a latch
    /// received at 36 with changetime 34, which flushes all three reset entries — at 36, after the anchor, as the engine's
    /// list flushes them too. Not copied.
    /// </summary>
    [Test]
    public void AnchoredCopy_AStoredResetALaterLatchFlushed_IsNotBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Reset(35, Seed);
        history.Add(34, 36, [0.40f, 0f]);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldBeNull();
    }

    /// <summary>
    /// **A trimmed reset whose remaining entries a same-tick latch flushed** (review 6, Fable; the case review 5's record
    /// names): a reset at 35, a latch received and changed at 35 holding the seed (flushing the three), and a trim that
    /// drops the reset's first entry. The generation is reset, reset, latch — the anchor's seed is its third, each is
    /// received and changed at 35 with the seed's bits, and only the two flushed at 35 tell it from a reset.
    /// </summary>
    [Test]
    public void AnchoredCopy_ATrimmedResetASameTickLatchFlushed_IsBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Reset(35, Seed);
        history.Add(35, 35, Seed);
        history.DropReceivedBefore(cut: 36, tail: 3);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **A reset a trim cut into is not the engine's three** (review 5, Fable): a stored reset at 35, a latch at 40, and a
    /// trim that drops the reset's first entry. The generation now starts at its second, so the anchor's seed is not its
    /// third (and the latch at 40 was not received at the anchor's tick either), and the copy rebuilds the three.
    /// </summary>
    [Test]
    public void AnchoredCopy_AStoredResetCutByATrim_IsBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Reset(35, Seed);
        history.Add(40, 40, [0.40f, 0f]);
        history.DropReceivedBefore(cut: 36, tail: 2);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **The arrival is checked** (review 5, Sonnet): three unflushed entries changed at 35 holding the seed, but received
    /// at 34 — not the reset at 35, whose entries carry its `curtime` as both.
    /// </summary>
    [Test]
    public void AnchoredCopy_ResetLikeEntriesReceivedBeforeTheAnchor_AreBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 34, Seed, flushNewer: false);
        history.Add(35, 34, Seed, flushNewer: false);
        history.Add(35, 34, Seed, flushNewer: false);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }

    /// <summary>
    /// **A flushed entry is not the reset's** (review 5, the cavecrew reviewer): three latches received and changed at 35
    /// holding the seed, each flushing the one before (`AddToHead`'s `bFlushNewer`), so one is live where the reset's
    /// `AddToHead( …, false )` keeps three (`interpolatedvar.h:746-748`).
    /// </summary>
    [Test]
    public void AnchoredCopy_ThreeSameTickLatchesEachFlushingTheLast_AreBuilt()
    {
        InterpolatedHistory history = new(width: 2);
        history.Add(35, 35, Seed);
        history.Add(35, 35, Seed);
        history.Add(35, 35, Seed);

        history.AnchoredCopy(history.AnchorAt(35, Seed)!.Value, arrivedBy: 40).ShouldNotBeNull();
    }
}
