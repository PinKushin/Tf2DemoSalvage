using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The builder's deep copy (D217): independent of the original, shaped like it, and sharing what it is told to.</summary>
public sealed class StateCopyTests
{
    private sealed class Holder
    {
        public List<int> First { get; set; } = [];

        public List<int> Second { get; set; } = [];

        public Dictionary<int, List<int>> BySlot { get; } = [];

        public (int Count, List<int>? Tail) Pair { get; set; }

        public string Name { get; set; } = "a";
    }

    private struct Claimed
    {
        public string Name;

        [StateCopy.NotCopied]
        public bool Mine;
    }

    /// <remarks>
    /// **What a demo states once is not copied for every snapshot** (B968): the precache entries, their tables' user data
    /// and the event schema were 23,000 of the 35,000 objects each of f12's copied. The control: the tables' own dictionary
    /// is a copy, so an entry read later does not reach it.
    /// </remarks>
    [Test]
    public void Of_PrecacheTablesArrivalsAndEventSchema_CopiesTheirContainersAlone()
    {
        PrecacheArrivals tables = new();
        List<PrecacheArrival> arrived = [.. tables.Read(ModelPrecache.TableName, [new(2, "models/a.mdl", [2, 3])], replace: true, 5)];
        List<GameEventDefinition> events = [new(3, "player_death", [new("userid", GameEventValueType.Short)])];
        Dictionary<Type, (long Objects, long Elements)> created = [];

        (PrecacheArrivals tables, List<PrecacheArrival> arrived, List<GameEventDefinition> events)[] copy = StateCopy.Of(
            new[] { (tables, arrived, events) }, new HashSet<object>(), prior: null, out _, created);

        arrived.Count.ShouldBe(1, "the control: an entry arrived");
        created.Keys.ShouldNotContain(typeof(byte[]));
        created.Keys.ShouldNotContain(typeof(PrecacheArrival));
        created.Keys.ShouldNotContain(typeof(GameEventDefinition));
        tables.Read(ModelPrecache.TableName, [new(3, "models/b.mdl", [])], replace: false, 6).Count.ShouldBe(1);
        copy[0].tables.Read(ModelPrecache.TableName, [new(3, "models/b.mdl", [])], replace: false, 6).Count.ShouldBe(1, "new to the copy too");
    }

    /// <remarks>
    /// **What a copy shares is still compared** (B968 review, Fable): a seek is judged by its host's digest against a
    /// playthrough's, so an entry read at another tick, other user data or another event field must change it. The control:
    /// the same three made again agree.
    /// </remarks>
    [Test]
    public void Digest_SharedArrivalsUserDataAndEventSchema_FollowsWhatTheyHold()
    {
        static string Of(int tick, byte data, string field)
        {
            PrecacheArrivals tables = new();
            IReadOnlyList<PrecacheArrival> arrived = tables.Read(ModelPrecache.TableName, [new(2, "models/a.mdl", [data])], replace: true, tick);
            return StateCopy.Digest(
                new object[] { tables, arrived, new GameEventDefinition(3, "player_death", [new(field, GameEventValueType.Short)]) },
                new HashSet<object>());
        }

        string same = Of(5, 1, "userid");

        Of(5, 1, "userid").ShouldBe(same, "the control");
        Of(6, 1, "userid").ShouldNotBe(same);
        Of(5, 5, "userid").ShouldNotBe(same, "neither byte sets the preload bit, so the table's data alone tells them apart");
        Of(5, 1, "attacker").ShouldNotBe(same);
    }

    /// <remarks>Nothing writes a heard event, its world or its players once made, so every snapshot holds the one (D292).</remarks>
    [Test]
    public void Of_AHeardGameEvent_IsSharedAndTheDigestStillFollowsWhatItHolds()
    {
        static SceneGameEvent Heard(int ammo, int item = 1) => new(5, "player_death", new Dictionary<string, object?> { ["userid"] = 3 }, new Dictionary<int, PlayerInfo>())
        {
            Read = 1,
            World = new EventWorld(1f, [new ScenePlayer { Ammo = [ammo], Items = [new SceneItem(7, "CTFKnife", item, new EconAttributeWire([], [], false), true)] }], SceneGameRules.Unsent, 1),
        };

        HashSet<object> none = [];
        List<SceneGameEvent> heard = [Heard(7)];

        List<SceneGameEvent> copy = StateCopy.Of(heard, none);

        copy.ShouldNotBeSameAs(heard);
        copy[0].ShouldBeSameAs(heard[0]);
        StateCopy.Digest(copy, none).ShouldBe(StateCopy.Digest(heard, none));
        StateCopy.Digest(new List<SceneGameEvent> { Heard(8) }, none).ShouldNotBe(StateCopy.Digest(heard, none));
        StateCopy.Digest(new List<SceneGameEvent> { Heard(7, item: 2) }, none).ShouldNotBe(StateCopy.Digest(heard, none));
    }

    /// <remarks>The host keeps the roster an event was heard with, and a player's items, beside the event and the detail.</remarks>
    [Test]
    public void Digest_AListHeldByASharedEventAndByTheHost_IsTheSameForACopy()
    {
        HashSet<object> none = [];
        Dictionary<int, PlayerInfo> roster = [];
        object[] played = [roster, new SceneGameEvent(5, "player_death", new Dictionary<string, object?>(), roster) { Read = 1 }];

        object[] resumed = StateCopy.Of(played, none);

        resumed[0].ShouldNotBeSameAs(roster, "the control: the copy holds two rosters where the original held one");
        StateCopy.Digest(resumed, none).ShouldBe(StateCopy.Digest(played, none));
    }

    [Test]
    public void MapGrowth_ASecondCopyOfTheSameGraph_IsNothing()
    {
        HashSet<object> none = [];
        List<object> held = [.. Enumerable.Range(0, 20_000).Select(static _ => (object)new List<int>())];

        long first = 0;
        long second = -1;

        // A thread of its own: the map is the thread's, and an earlier test may have grown this one's.
        Thread copier = new(() =>
        {
            StateCopy.Of(held, none);
            first = StateCopy.MapGrowth;
            StateCopy.Of(held, none);
            second = StateCopy.MapGrowth;
        });
        copier.Start();
        copier.Join();

        first.ShouldBeGreaterThan(20_000 * 28, "the control: an entry an object");
        second.ShouldBe(0);
    }

    /// <remarks>
    /// **An array whose elements hold nothing a copy could write is cloned whole** (B968), and one with a field a copy must
    /// reset is still gone through, text or not.
    /// </remarks>
    [Test]
    public void Of_ArraysOfText_KeepTheTextAndResetWhatIsNotCopied()
    {
        KeyValuePair<int, string>[] text = [new(1, "a"), new(2, "b")];
        Claimed[] claimed = [new() { Name = "a", Mine = true }];

        KeyValuePair<int, string>[] textCopy = StateCopy.Of(text, new HashSet<object>());
        Claimed[] claimedCopy = StateCopy.Of(claimed, new HashSet<object>());

        textCopy.ShouldNotBeSameAs(text);
        textCopy.ShouldBe(text);
        (claimedCopy[0].Name, claimedCopy[0].Mine).ShouldBe(("a", false));
    }

    /// <remarks>**Independence**: a change to the original after the copy does not reach the copy, through a list in a struct either.</remarks>
    [Test]
    public void Of_OriginalChangedAfterwards_CopyKeepsTheOldValues()
    {
        Holder original = new() { First = [1], Pair = (1, [7]) };
        Holder copy = StateCopy.Of(original, new HashSet<object>());

        original.First.Add(2);
        original.Pair.Tail.Add(8);

        (copy.First.Count, copy.Pair.Tail!.Count).ShouldBe((1, 1));
    }

    /// <remarks>**Shape**: one object reached twice is one copy, as a track in both the slot map and the track list is.</remarks>
    [Test]
    public void Of_OneListReachedTwice_IsOneCopy()
    {
        List<int> shared = [3];
        Holder original = new() { First = shared, Second = shared };
        original.BySlot[5] = shared;

        Holder copy = StateCopy.Of(original, new HashSet<object>());

        copy.First.ShouldBeSameAs(copy.Second);
        copy.BySlot[5].ShouldBeSameAs(copy.First);
        copy.First.ShouldNotBeSameAs(shared);
    }

    private class Rooted(List<int> kept)
    {
        private readonly List<int> _kept = kept;

        public List<int> Kept => _kept;
    }

    private sealed class Branched(List<int> kept, (int At, List<int>? Of)? maybe, IReadOnlyList<int> read) : Rooted(kept)
    {
        public (int At, List<int>? Of)? Maybe { get; } = maybe;

        public IReadOnlyList<int> Read { get; } = read;
    }

    /// <summary>What a type hides is followed too: a base's private field, one only its constructor writes, a struct that may be absent and an interface.</summary>
    [Test]
    public void Of_FieldsOfEveryKind_AreEachTheCopys()
    {
        List<int> list = [1];
        Branched original = new(list, (2, list), list);

        Branched copy = StateCopy.Of(original, new HashSet<object>());
        Branched without = StateCopy.Of(new Branched(list, null, list), new HashSet<object>());

        copy.Kept.ShouldNotBeSameAs(list);
        copy.Kept.ShouldBe([1]);
        (copy.Maybe!.Value.At, ReferenceEquals(copy.Maybe.Value.Of, copy.Kept), ReferenceEquals(copy.Read, copy.Kept)).ShouldBe((2, true, true));
        without.Maybe.ShouldBeNull();

        (int, List<int>)?[] slots = StateCopy.Of(new (int, List<int>)?[] { null, (3, list) }, new HashSet<object>());
        (slots[0] is null, slots[1]!.Value.Item1, ReferenceEquals(slots[1]!.Value.Item2, list)).ShouldBe((true, 3, false));
    }

    /// <summary>
    /// B1064: the snapshots' spacing takes what a copy allocates for what it holds, so ten thousand entries of a table are their 240 KB and the list they all name,
    /// and no box for any.
    /// </summary>
    [Test]
    public void Of_AnArrayOfStructsThatNameSomething_AllocatesWhatItHolds()
    {
        List<int> named = [1];
        (long, List<int>, long)[] table = [.. Enumerable.Repeat((1L, named, 2L), 10_000)];
        HashSet<object> none = [];
        StateCopy.Of(table, none);

        long before = GC.GetAllocatedBytesForCurrentThread();
        (long, List<int>, long)[] copy = StateCopy.Of(table, none);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        copy[9_999].Item2.ShouldBeSameAs(copy[0].Item2);
        copy[0].Item2.ShouldNotBeSameAs(named);

        // A box each would be 400,000 more; the runtime compiling a method on this thread can be some hundreds.
        allocated.ShouldBeInRange(240_000, 300_000);
    }

    private sealed class Link
    {
        public Link? Next { get; set; }

        public int At { get; init; }
    }

    /// <remarks>
    /// **A chain is copied however long it is** (B1037): a physics environment's pairs lead from one to the next, and a copier that called itself for
    /// each ran out of stack.
    /// </remarks>
    [Test]
    public void Of_AChainOfTwoHundredThousand_CopiesItToTheEnd()
    {
        Link first = new() { At = 0 };
        for (Link last = first; last.At < 200_000; last = last.Next)
        {
            last.Next = new Link { At = last.At + 1 };
        }

        Link end = StateCopy.Of(first, new HashSet<object>());
        while (end.Next is { } next)
        {
            next.At.ShouldBe(end.At + 1);
            end = next;
        }

        end.At.ShouldBe(200_000);
    }

    [CopiesItsDelegates]
    private sealed class Teller
    {
        public int Told { get; set; }

        public Action? Ask { get; set; }

        public void Tell() => Told++;
    }

    private sealed class Outsider
    {
        public int Told { get; set; }

        public void Tell() => Told++;
    }

    /// <remarks>
    /// **A copy's delegate calls the copy where its type says so, and the original's owner where it does not** (B1037): one handed in from outside,
    /// as a presenter hands one in, is an input.
    /// </remarks>
    [Test]
    public void Of_ADelegateToAPartOfTheCopy_CallsTheCopysPart()
    {
        Outsider outsider = new();
        Teller first = new();
        Teller second = new() { Ask = first.Tell };
        first.Ask = outsider.Tell;

        Teller[] copy = StateCopy.Of(new[] { first, second }, new HashSet<object>());
        copy[1].Ask!();
        copy[0].Ask!();

        (first.Told, copy[0].Told, outsider.Told).ShouldBe((0, 1, 1));
    }

    private sealed class Viewer
    {
        public ReadOnlyMemory<byte> Slice { get; set; }

        public Array? Grid { get; set; }
    }

    /// <remarks>
    /// **The demo's bytes are input, not state**: a read-only slice is shared with what it views, so a snapshot does not
    /// copy the whole file the decoder's slices point into.
    /// </remarks>
    [Test]
    public void Of_ReadOnlyMemorySlice_SharesItsBackingArray()
    {
        byte[] file = [1, 2, 3, 4];
        Viewer copy = StateCopy.Of(new Viewer { Slice = file.AsMemory(1, 2) }, new HashSet<object>());

        System.Runtime.InteropServices.MemoryMarshal.TryGetArray(copy.Slice, out ArraySegment<byte> segment).ShouldBeTrue();
        segment.Array.ShouldBeSameAs(file);
    }

    /// <remarks>**No silent shallow copy**: a multi-dimensional array of references is refused rather than shared.</remarks>
    [Test]
    public void Of_TwoDimensionalArrayOfReferences_Throws()
    {
        Should.Throw<NotSupportedException>(() =>
            StateCopy.Of(new Viewer { Grid = Array.CreateInstance(typeof(object), 1, 1) }, new HashSet<object>()));
    }

    private sealed class Clock
    {
        public int Now { get; set; }
    }

    private sealed class Stone(Clock clock)
    {
        public Clock Clock { get; } = clock;

        public float Weight { get; set; }

        public Stone? Next { get; set; }

        public Stone?[] Near { get; set; } = [];

        public (int Many, Stone? Which) Leaning { get; set; }
    }

    private sealed class Quarry
    {
        public Clock Clock { get; } = new();

        public List<Stone> Stones { get; } = [];

        public Dictionary<int, (Stone Stone, double At)> Marked { get; } = [];
    }

    private static readonly HashSet<object> None = [];

    /// <remarks>
    /// B1064: everything in a physics environment names its clock, which each step moves. What names it and is itself unchanged is the whole snapshot's in
    /// every later one, and each still resumes to its own time. The control is the stone that did change.
    /// </remarks>
    [Test]
    public void Since_AStoneWhoseClockAloneMoved_IsTheWholeOnesAndResumesToItsOwnTime()
    {
        Quarry quarry = new();
        quarry.Stones.AddRange([new Stone(quarry.Clock) { Weight = 1f }, new Stone(quarry.Clock) { Weight = 2f }]);
        StateCopy.Whole? whole = null;
        Quarry first = StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? none);
        quarry.Clock.Now = 7;
        quarry.Stones[1].Weight = 3f;

        Quarry second = StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? changes);

        none.ShouldBeNull("the first is whole");
        second.ShouldNotBeSameAs(first);
        second.Stones.ShouldBeSameAs(first.Stones);
        changes.ShouldNotBeNull().Instead.Keys.ShouldBe([first, first.Clock, first.Stones[1]], ignoreOrder: true);
        (Quarry then, Quarry now) = (StateCopy.Resume(first, None, none), StateCopy.Resume(second, None, changes));
        (then.Clock.Now, now.Clock.Now).ShouldBe((0, 7));
        then.Stones.Select(static stone => stone.Weight).ShouldBe([1f, 2f]);
        now.Stones.Select(static stone => stone.Weight).ShouldBe([1f, 3f]);
        now.Stones.ShouldAllBe(stone => ReferenceEquals(stone.Clock, now.Clock));
        now.Stones[0].ShouldNotBeSameAs(quarry.Stones[0]);
    }

    /// <remarks>
    /// The oracle, over whatever happens to a graph: three hundred rounds of changes at random, a snapshot after each. Every one hashes as the graph it was
    /// taken of did, and so does what is resumed from it, then and at the end, when all the others have been taken. The controls: most are not whole, more
    /// than one is, and the graph's hash changes from round to round.
    /// </remarks>
    [Test]
    public void Since_AGraphChangedAtRandom_HoldsEachMomentToTheEnd()
    {
        Random random = new(1064);
        Quarry quarry = new();
        quarry.Stones.AddRange(Enumerable.Range(0, 60).Select(_ => new Stone(quarry.Clock)));
        StateCopy.Whole? whole = null;
        List<(string Hash, Quarry Snapshot, StateCopy.Changes? Changes)> taken = [];

        for (int round = 0; round < 300; round++)
        {
            quarry.Clock.Now++;
            for (int change = random.Next(5); change > 0; change--)
            {
                Change(quarry, random);
            }

            string hash = StateCopy.Digest(quarry, None);
            Quarry snapshot = StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? changes);
            taken.Add((hash, snapshot, changes));
            StateCopy.Digest(StateCopy.Resume(snapshot, None, changes), None).ShouldBe(hash, $"round {round}");
        }

        foreach ((string hash, Quarry snapshot, StateCopy.Changes? changes) in taken)
        {
            StateCopy.Digest(snapshot, None, changes: changes).ShouldBe(hash);
            StateCopy.Digest(StateCopy.Resume(snapshot, None, changes), None).ShouldBe(hash);
        }

        taken.Count(static one => one.Changes is null).ShouldBeInRange(2, 100, "the control: a new whole one when the old is worn, and seldom");
        taken.Select(static one => one.Hash).Distinct().Count().ShouldBe(300, "the control");
    }

    /// <remarks>
    /// B1037 review 3: all of it changes right after a whole one, as when a round starts again. The next is whole, and those after it small once more,
    /// where that first large one was taken for what always changes and was paid again each time. The control: a small first one leaves the whole one be.
    /// </remarks>
    [TestCase(1, false)]
    [TestCase(60, true)]
    public void Since_MostOfItChangedAtOnce_TakesTheNextWhole(int changed, bool renewed)
    {
        Quarry quarry = new();
        quarry.Stones.AddRange(Enumerable.Range(0, 60).Select(_ => new Stone(quarry.Clock)));
        StateCopy.Whole? whole = null;
        StateCopy.Since(quarry, None, ref whole, out _);
        quarry.Stones.Take(changed).ToList().ForEach(static stone => stone.Weight = 5f);

        StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? large);
        large.ShouldNotBeNull("the control: this one is a part").Instead.Count.ShouldBe(changed + 1);
        StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? next);
        (next is null).ShouldBe(renewed);
        StateCopy.Since(quarry, None, ref whole, out StateCopy.Changes? after);
        after.ShouldNotBeNull().Instead.Count.ShouldBeLessThan(3);
    }

    /// <remarks>An `[InlineArray]` shows reflection its first element alone, so the digest saw one of a player's 32 ammo counts (B1037 review 3).</remarks>
    [Test]
    public void Digest_OfAnInlineArray_SeesEverySlot()
    {
        AmmoCounts none = default;
        HashSet<string> seen = [StateCopy.Digest(new object[] { none }, None)];

        for (int slot = 0; slot < ClientEntity.MaxAmmoSlots; slot++)
        {
            AmmoCounts one = default;
            one[slot] = 1;
            object[] held = [one];
            seen.Add(StateCopy.Digest(held, None)).ShouldBeTrue($"slot {slot}");
            StateCopy.Digest(StateCopy.Of(held, None), None).ShouldBe(StateCopy.Digest(held, None));
        }
    }

    private static void Change(Quarry quarry, Random random)
    {
        Stone Any() => quarry.Stones[random.Next(quarry.Stones.Count)];

        switch (random.Next(8))
        {
            case 0:
                Any().Weight = random.NextSingle();
                break;
            case 1:
                Any().Next = random.Next(3) == 0 ? null : Any();
                break;
            case 2:
                Any().Near = [.. Enumerable.Range(0, random.Next(4)).Select(_ => Any())];
                break;
            case 3 when Any() is { Near.Length: > 0 } stone:
                stone.Near[^1] = random.Next(3) == 0 ? null : Any();
                break;
            case 4:
                Any().Leaning = (random.Next(3), Any());
                break;
            case 5:
                quarry.Stones.Add(new Stone(quarry.Clock) { Next = Any() });
                break;
            case 6:
                quarry.Stones.RemoveAt(random.Next(quarry.Stones.Count));
                break;
            default:
                quarry.Marked[random.Next(6)] = (Any(), random.NextDouble());
                break;
        }
    }

    /// <remarks>
    /// **A pointer is no object** (B1037 review 2): handed to the copier as one it would be read as one. No field of the host's is a pointer; this says
    /// so of the first that is. The runtime's own box for a pointer has one, `_ptr`.
    /// </remarks>
    [Test]
    public void Of_AFieldThatIsAPointer_ThrowsAndNamesIt()
    {
        object pointer = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(System.Reflection.Pointer));
        Array pointers = Array.CreateInstance(typeof(int).MakePointerType(), 1);

        Should.Throw<NotSupportedException>(() => StateCopy.Of(pointer, new HashSet<object>())).Message.ShouldContain("Pointer._ptr");
        Should.Throw<NotSupportedException>(() => StateCopy.Of(pointers, new HashSet<object>())).Message.ShouldContain("Int32*[]");
    }

    /// <remarks>
    /// **An immutable graph shared whole**: everything under a root the caller names as unchanging — the schema — is
    /// shared, including what is reached only through a struct, as a decoded property reaches its definition.
    /// </remarks>
    [Test]
    public void Of_ShareEverythingReachable_SharesObjectsUnderTheRoot()
    {
        List<int> inner = [5];
        Holder schema = new() { Pair = (1, inner) };
        Holder state = new() { Pair = (2, inner) };

        Holder copy = StateCopy.Of(state, StateCopy.Reachable(schema));

        copy.Pair.Tail.ShouldBeSameAs(inner);
        copy.First.ShouldNotBeSameAs(state.First);
    }

    /// <remarks>**Sharing on request**: what the caller names is handed over, not copied — the builder's output lists.</remarks>
    [Test]
    public void Of_ListNamedAsShared_IsTheSameInstance()
    {
        Holder original = new() { First = [1] };

        Holder copy = StateCopy.Of(original, new HashSet<object>(ReferenceEqualityComparer.Instance) { original.First });

        copy.First.ShouldBeSameAs(original.First);
        copy.Second.ShouldNotBeSameAs(original.Second);
    }

    /// <remarks>
    /// **Checkpoints share what did not change** (D217 step 3): of two lists, the one left alone is the earlier copy's own
    /// object, the one changed is a new copy holding the new values.
    /// </remarks>
    [Test]
    public void Of_WithPrior_SharesTheUnchangedListAndCopiesTheChangedOne()
    {
        Holder original = new() { First = [1], Second = [2] };
        Holder earlier = StateCopy.Of(original, new HashSet<object>(), prior: null, out Dictionary<object, object> map);

        original.Second.Add(3);
        Holder later = StateCopy.Of(original, new HashSet<object>(), map, out _);

        later.First.ShouldBeSameAs(earlier.First);
        later.Second.ShouldNotBeSameAs(earlier.Second);
        later.Second.ShouldBe([2, 3]);
        earlier.Second.ShouldBe([2]);
    }

    private sealed class Signed
    {
        public List<float> Values { get; } = [0f];
    }

    /// <remarks>**Bit for bit**: +0 and −0 compare equal as floats, and an earlier copy holding the other is not the same state.</remarks>
    [Test]
    public void Of_WithPriorAndAZeroThatChangedSign_CopiesAgain()
    {
        Signed original = new();
        Signed earlier = StateCopy.Of(original, new HashSet<object>(), prior: null, out Dictionary<object, object> map);

        original.Values[0] = -0f;
        Signed later = StateCopy.Of(original, new HashSet<object>(), map, out _);

        later.Values.ShouldNotBeSameAs(earlier.Values);
        BitConverter.SingleToInt32Bits(later.Values[0]).ShouldBe(BitConverter.SingleToInt32Bits(-0f));
    }

    /// <remarks>
    /// **Three copies, not two**: an object inside a reused one was never visited by the second copy, so it has to be put
    /// in that copy's map — or the third copy cannot recognise it, and copies the whole unchanged list again.
    /// </remarks>
    [Test]
    public void Of_ThirdCopyOfAnUnchangedNestedList_StillSharesIt()
    {
        Holder original = new();
        original.BySlot[1] = [4];
        Holder first = StateCopy.Of(original, new HashSet<object>(), prior: null, out Dictionary<object, object> map);
        StateCopy.Of(original, new HashSet<object>(), map, out map);

        original.First.Add(9);
        Holder third = StateCopy.Of(original, new HashSet<object>(), map, out _);

        third.BySlot.ShouldBeSameAs(first.BySlot);
        third.First.ShouldNotBeSameAs(first.First);
    }

    /// <remarks>
    /// **A primitive array is compared bit for bit**: one element of a float array going from 0 to −0 is a change, the
    /// engine's comparisons can tell them apart; an unchanged int array is reused.
    /// </remarks>
    [Test]
    public void Of_WithPriorAFloatArrayWhoseZeroChangedSign_CopiesItAndReusesTheUnchangedOne()
    {
        float[] floats = [1f, 0f, 2f];
        object[] root = [floats, new[] { 1, 2, 3 }];
        object[] first = StateCopy.Of(root, new HashSet<object>(), prior: null, out Dictionary<object, object> map);

        floats[1] = -0f;
        object[] second = StateCopy.Of(root, new HashSet<object>(), map, out _);

        second[0].ShouldNotBeSameAs(first[0]);
        BitConverter.SingleToInt32Bits(((float[])second[0])[1]).ShouldBe(BitConverter.SingleToInt32Bits(-0f));
        second[1].ShouldBeSameAs(first[1]);
    }

    /// <remarks>
    /// **An enum array is compared byte for byte too**: one element changing is a change and copies the array again; the
    /// other, unchanged, is reused.
    /// </remarks>
    [Test]
    public void Of_WithPriorAnEnumArrayWithOneElementChanged_CopiesItAndReusesTheUnchangedOne()
    {
        DayOfWeek[] changed = [DayOfWeek.Monday, DayOfWeek.Tuesday];
        object[] root = [changed, new[] { DayOfWeek.Friday }];
        object[] first = StateCopy.Of(root, new HashSet<object>(), prior: null, out Dictionary<object, object> map);

        changed[1] = DayOfWeek.Sunday;
        object[] second = StateCopy.Of(root, new HashSet<object>(), map, out _);

        second[0].ShouldNotBeSameAs(first[0]);
        ((DayOfWeek[])second[0]).ShouldBe([DayOfWeek.Monday, DayOfWeek.Sunday]);
        second[1].ShouldBeSameAs(first[1]);
    }

    /// <summary>A node of a cycle: the reference is declared first, so a comparison follows it before reading the value.</summary>
    private sealed class Node
    {
        public Node? Other { get; set; }

        public int Value { get; set; }
    }

    /// <remarks>
    /// **A cycle must not reuse what was judged against an assumption that failed**: A and B name each other; A's value
    /// changes. Comparing A assumes it equal while it follows the cycle, so B is judged unchanged — and once A is found
    /// changed, the earlier B, which names the earlier A, must not be reused, or the copy's cycle closes on stale A.
    /// </remarks>
    [Test]
    public void Of_WithPriorACycleWhoseOtherEndChanged_ClosesTheCycleOnTheNewCopy()
    {
        Node a = new() { Value = 1 };
        Node b = new() { Other = a, Value = 2 };
        a.Other = b;
        StateCopy.Of(a, new HashSet<object>(), prior: null, out Dictionary<object, object> map);

        a.Value = 10;
        Node copy = StateCopy.Of(a, new HashSet<object>(), map, out _);

        copy.Value.ShouldBe(10);
        copy.Other!.Other.ShouldBeSameAs(copy);
    }

    private static Core.Schema.DecodedProperty Property(int index, long value) =>
        new(index, new Core.Schema.FlatProperty(
                new Core.Schema.SendProperty(Core.Schema.SendPropType.Int, $"m_iValue{index}", 0, string.Empty, 0f, 0f, 32, 0), "DT_Test", null),
            Core.Schema.PropertyValue.FromInt(value));

    /// <remarks>
    /// **A decoded list owns its storage** (D217 step 4): a checkpoint shares it on the promise that nothing writes it,
    /// so the list the maker built is copied in, and a later write to that list cannot reach it.
    /// </remarks>
    [Test]
    public void DecodedProperties_MakersListWrittenAfterwards_KeepsItsValues()
    {
        List<Core.Schema.DecodedProperty> made = [Property(0, 1), Property(1, 2)];
        Core.Schema.DecodedProperties list = new(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(made));

        made[0] = Property(0, 99);
        made.Add(Property(2, 3));

        (list.Count, list[0].Value.AsInt, list[1].Value.AsInt).ShouldBe((2, 1L, 2L));
    }

    /// <remarks>
    /// **A merged baseline is shared by a copy, not copied** (D217 step 4): the decoder's baselines and slots hold
    /// what <c>BaselineMerge.Overlay</c> makes, and a resume copied each element by element.
    /// </remarks>
    [Test]
    public void Of_AMergedBaseline_IsTheSameInstance()
    {
        IReadOnlyList<Core.Schema.DecodedProperty> merged = Core.Schema.BaselineMerge.Overlay([Property(0, 1), Property(2, 3)], [Property(1, 5), Property(2, 7)]);
        List<IReadOnlyList<Core.Schema.DecodedProperty>> holder = [merged];
        Dictionary<Type, (long Objects, long Elements)> created = [];

        List<IReadOnlyList<Core.Schema.DecodedProperty>> copy = StateCopy.Of(holder, new HashSet<object>(), prior: null, out _, created);

        copy[0].ShouldBeSameAs(merged);
        created.Keys.ShouldBe([typeof(List<IReadOnlyList<Core.Schema.DecodedProperty>>), typeof(IReadOnlyList<Core.Schema.DecodedProperty>[])], ignoreOrder: true);
        System.Linq.Enumerable.Select(merged, property => property.Value.AsInt).ShouldBe([1L, 5L, 7L]);
    }

    private sealed class Sized
    {
        public int[] Numbers { get; } = new int[10];

        public string Text { get; } = "abcd";
    }

    /// <remarks>
    /// **The footprint arithmetic** (D217 step 4, part 3): an object of two references is 16 + 8 + 8 = 32, an int[10] is
    /// 24 + 40 = 64 and a four-character string 22 + 8 = 30, so 126; walked again with the same seen set, nothing is new.
    /// </remarks>
    [Test]
    public void Footprint_AnObjectWithAnArrayAndAString_Is126ThenNothing()
    {
        Sized root = new();
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);

        long first = StateCopy.Footprint(root, new HashSet<object>(), seen);
        long again = StateCopy.Footprint(root, new HashSet<object>(), seen);

        (first, again, root.Numbers.Length, root.Text.Length).ShouldBe((126L, 0L, 10, 4));
    }

    private static PropertyBag Bag()
    {
        PropertyBag bag = new();

        for (int key = 0; key < 100; key++)
        {
            bag.Set($"k{key}", Core.Schema.PropertyValue.FromInt(key), key);
        }

        return bag;
    }

    /// <remarks>
    /// **A frozen bag is shared, not copied** (D217 step 4): copying it with no prior creates the bag's shell and nothing
    /// under it — no key map, no chunk list, no chunk.
    /// </remarks>
    [Test]
    public void Of_FrozenBag_CreatesOnlyItsShell()
    {
        PropertyBag bag = Bag();
        bag.Freeze();
        Dictionary<Type, (long Objects, long Elements)> created = [];

        PropertyBag copy = StateCopy.Of(bag, new HashSet<object>(), prior: null, out _, created);

        created.Keys.ShouldBe([typeof(PropertyBag)]);
        copy["k99"].AsInt.ShouldBe(99);
    }

    /// <remarks>
    /// **A thawed bag copies only the chunk it wrote** (D217 step 4, part 3): the other three are still read from the
    /// packed frozen form, which is shared, so one 32-slot chunk is created and the unwritten keys still read back.
    /// </remarks>
    [Test]
    public void Of_ThawedBag_CopiesOnlyItsWrittenChunk()
    {
        PropertyBag bag = Bag();
        bag.Freeze();
        bag.Set("k0", Core.Schema.PropertyValue.FromInt(-1), 101);
        Dictionary<Type, (long Objects, long Elements)> created = [];

        PropertyBag copy = StateCopy.Of(bag, new HashSet<object>(), prior: null, out _, created);

        created[typeof((Core.Schema.PropertyValue, long)[])].ShouldBe((1, 32));
        (copy["k0"].AsInt, copy["k99"].AsInt, copy.Sequence("k99")).ShouldBe((-1L, 99L, 99L));
    }

    /// <remarks>
    /// **Packing is lossless** (D217 step 4, part 3): every kind, a negative zero, a NaN's payload and the default value
    /// come back equal field for field, bits included — the digest hashes the fields themselves.
    /// </remarks>
    [Test]
    public void Unpack_EveryKind_IsTheValuePacked()
    {
        Core.Schema.PropertyValue[] values =
        [
            Core.Schema.PropertyValue.FromInt(-5_000_000_000), Core.Schema.PropertyValue.FromFloat(-0f),
            Core.Schema.PropertyValue.FromFloat(BitConverter.Int32BitsToSingle(0x7FC0_1234)),
            Core.Schema.PropertyValue.FromVector(BitConverter.Int32BitsToSingle(0x7F80_1234), 0f, BitConverter.Int32BitsToSingle(0x7F80_1234)),
            Core.Schema.PropertyValue.FromVector(1.5f, -0f, 3f), Core.Schema.PropertyValue.FromVectorXY(-2f, 7f),
            Core.Schema.PropertyValue.FromString("scout"), Core.Schema.PropertyValue.FromArray([Core.Schema.PropertyValue.FromInt(9)]),
            default,
        ];

        string[] unpacked = [.. System.Linq.Enumerable.Select(values, value => StateCopy.Digest(Core.Schema.PropertyValue.Unpack(value.Pack()), new HashSet<object>()))];

        unpacked.ShouldBe([.. System.Linq.Enumerable.Select(values, value => StateCopy.Digest(value, new HashSet<object>()))]);
        Core.Schema.PropertyValue.Unpack(values[7].Pack()).AsArray.ShouldBeSameAs(values[7].AsArray);
    }

    /// <remarks>
    /// **A copy owns nothing it did not make**: copy 2 of a thawed bag reuses copy 1's chunk 0 (unchanged), and a write
    /// to copy 2 must copy that chunk first. An inherited "owned" would write straight into copy 1.
    /// </remarks>
    [Test]
    public void Set_OnACopyReusingAPriorChunk_LeavesThePriorCopyUnchanged()
    {
        PropertyBag bag = Bag();
        bag.Freeze();
        bag.Set("k0", Core.Schema.PropertyValue.FromInt(-1), 101);
        PropertyBag first = StateCopy.Of(bag, new HashSet<object>(), prior: null, out Dictionary<object, object> map);
        bag.Set("k40", Core.Schema.PropertyValue.FromInt(-40), 102);
        PropertyBag second = StateCopy.Of(bag, new HashSet<object>(), map, out _);

        second.Set("k1", Core.Schema.PropertyValue.FromInt(-2), 103);

        (first["k1"].AsInt, second["k1"].AsInt).ShouldBe((1L, -2L));
    }

    private sealed class BagHolder
    {
        public PropertyBag Properties { get; } = Bag();
    }

    /// <remarks>
    /// **The freeze site skips a bag under a parent reused unchanged, and that bag is still frozen** — the second
    /// checkpoint shares the first one's bag; a bag written between them is frozen again by the second.
    /// </remarks>
    [Test]
    public void Of_FreezingAgainOverAnUnchangedParent_LeavesItsBagFrozen()
    {
        BagHolder still = new();
        BagHolder written = new();
        List<BagHolder> both = [still, written];
        List<BagHolder> first = StateCopy.Of(both, new HashSet<object>(), prior: null, out Dictionary<object, object> map, freeze: true);
        written.Properties.Set("k0", Core.Schema.PropertyValue.FromInt(-1), 101);

        List<BagHolder> second = StateCopy.Of(both, new HashSet<object>(), map, out _, freeze: true);

        (still.Properties.IsFrozen, written.Properties.IsFrozen).ShouldBe((true, true));
        second[0].ShouldBeSameAs(first[0]);
        second[1].Properties["k0"].AsInt.ShouldBe(-1);
    }
}
