using System;
using Tf2DemoSalvage.Animation.Animating;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>
/// The per-body transform cache IVP's time-of-impact search reads its lattice times from (B369).
/// </summary>
/// <remarks>
/// **Read from the disassembly of `vphysics.dll`** — `docs/findings/51`, *Each object's motion cache*.
/// `FUN_1800a0800` builds it with 21 slots: an object whose movement-state byte at `object+0x78` is 8 or
/// more has every slot pointed at its current matrix, and any other has slot 0 pointed there and the rest
/// null. `FUN_1800b6210` and `FUN_1800b6590` then read slot `n` for their running tick total `n`, and fill
/// a null slot ONCE, with `FUN_1800734e0` at the time that first asked — **keyed by the index, not the
/// time**.
/// </remarks>
public sealed class IvpMotionCacheConformanceTests
{
    /// <summary>A current matrix no transform of <see cref="Rising"/> can produce, so a slot that computed instead of pointing at it fails.</summary>
    private static readonly IvpMatrix Marker = IvpMatrix.FromRotation((0f, 0f, 0f, 1f), (7d, 8d, 9d));

    private static IvpRigidBody Rising() => new()
    {
        Position = (1d, 2d, 3d),
        PreviousVelocity = (0f, 0f, 100f),
        Orientation = (0f, 0f, 0f, 1f),
        WorkingOrientation = (0f, 0f, 0f, 1f),
        LastStepped = 0d,
        InverseStep = 66f,
    };

    /// <remarks>
    /// **Slot 0 is the current matrix whatever time is asked** — the search's start reads it directly.
    /// </remarks>
    [Test]
    public void At_TickZero_IsTheCurrentMatrixAtAnyTime()
    {
        IvpMotionCache cache = new(Rising(), Marker, resting: false);

        cache.At(0, 0.05d).ShouldBe(Marker);
    }

    /// <remarks>
    /// **The current matrix is readable on its own**, because `FUN_1800a1b50` reads it straight from each cache
    /// object's `+0x40` — the matrix slot 0 points at — to take the face normal into the vertex's frame before any
    /// search runs.
    /// </remarks>
    [Test]
    public void Current_AfterConstruction_IsTheMatrixTheCacheWasBuiltWith() =>
        new IvpMotionCache(Rising(), Marker, resting: false).Current.ShouldBe(Marker);

    /// <remarks>
    /// **A resting object points every slot at the current matrix**, so a lattice time deep in the interval
    /// still reads it and nothing is computed.
    /// </remarks>
    [Test]
    public void At_ARestingBodyAtALaterTick_IsStillTheCurrentMatrix()
    {
        IvpMotionCache cache = new(Rising(), Marker, resting: true);

        cache.At(5, 0.025d).ShouldBe(Marker);
    }

    /// <remarks>
    /// A moving body's slot `n` is `FUN_1800734e0` at the time that filled it — here its transform at 0.02.
    /// </remarks>
    [Test]
    public void At_AMovingBodysEmptySlot_IsItsTransformAtThatTime()
    {
        IvpRigidBody body = Rising();
        IvpMotionCache cache = new(body, Marker, resting: false);

        ((double X, double Y, double Z) position, (double X, double Y, double Z, double W) rotation) =
            body.TransformAt(0.02d);

        cache.At(4, 0.02d).ShouldBe(IvpMatrix.FromRotation(rotation, position));
    }

    /// <remarks>
    /// **Keyed by the index.** Slot 3 filled at 0.015 holds the body at height `3 + 100 × 0.015` = 4.5, and
    /// asking slot 3 again at 0.05 gets that same matrix, not the height of 8 the later time would give.
    /// </remarks>
    [Test]
    public void At_TheSameTickAskedAtASecondTime_KeepsTheFirstFill()
    {
        IvpMotionCache cache = new(Rising(), Marker, resting: false);

        IvpMatrix first = cache.At(3, 0.015d);
        IvpMatrix second = cache.At(3, 0.05d);

        second.ShouldBe(first);
        second.Translation.Z.ShouldBe(4.5d, 1e-5d);
    }

    /// <remarks>
    /// **A slot holds the OBJECT's transform, not the core's** (B403): `FUN_1800734e0` builds the core's
    /// matrix at the time and then, unless bit `0x800` says the offset is zero, replaces its translation with
    /// the object offset put through that matrix (`FUN_180070b20`). A core at `(10, 20, 30)` turned a quarter
    /// about Z, with the object a unit back along the core's X, has its object at `(10, 19, 30)` — which is
    /// where the time-of-impact evaluators measure the hull's object-frame points from.
    /// </remarks>
    [Test]
    public void Fresh_ABodyWithAnObjectOffset_IsTheObjectsTransform()
    {
        IvpRigidBody body = new()
        {
            Position = (10d, 20d, 30d),
            Orientation = (0f, 0f, 0.70710677f, 0.70710677f),
            WorkingOrientation = (0f, 0f, 0.70710677f, 0.70710677f),
            ObjectOffset = (-1f, 0f, 0f),
            LastStepped = 0d,
            InverseStep = 66f,
        };

        IvpMatrix matrix = new IvpMotionCache(body, Marker, resting: false).Fresh(0d);

        matrix.Translation.X.ShouldBe(10d, 1e-5d);
        matrix.Translation.Y.ShouldBe(19d, 1e-5d);
        matrix.Translation.Z.ShouldBe(30d, 1e-5d);
    }

    /// <remarks>
    /// **A rebuilt cache is a new search's cache** (B574): the engine's slots sit in the searcher's own storage and
    /// `FUN_1800a0800` nulls them for every search, so a slot filled by the last search must not be read by the next.
    /// Slot 3 filled at 0.015 is height 4.5; after a rebuild, slot 3 asked at 0.05 is height 8.
    /// </remarks>
    [Test]
    public void Rebuild_AfterASlotWasFilled_FillsItAgainAtTheNewTime()
    {
        IvpRigidBody body = Rising();
        IvpMotionCache cache = new(body, Marker, resting: false);
        cache.At(3, 0.015d);

        cache.Rebuild(body, Marker, resting: false);

        cache.At(3, 0.05d).Translation.Z.ShouldBe(8d, 1e-5d);
    }

    /// <remarks>A rebuild takes the new current matrix and the new resting state.</remarks>
    [Test]
    public void Rebuild_WithANewCurrentAndResting_ReadsTheNewCurrentAtEveryTick()
    {
        IvpMatrix other = IvpMatrix.FromRotation((0f, 0f, 0f, 1f), (4d, 5d, 6d));
        IvpMotionCache cache = new(Rising(), Marker, resting: false);
        cache.At(3, 0.015d);

        cache.Rebuild(Rising(), other, resting: true);

        cache.Current.ShouldBe(other);
        cache.At(3, 0.015d).ShouldBe(other);
    }

    /// <remarks>
    /// **A search reuses its storage, as the engine's searcher does** (B574): a cache built per search was 265 MB of
    /// slot arrays per 20 s on the corpse worker of f12 (measurements/2026-10-21-corpse-and-beam-allocations.md).
    /// </remarks>
    [Test]
    public void Rebuild_ThenFill_AllocatesNothing()
    {
        IvpRigidBody body = Rising();
        IvpMotionCache cache = new(body, Marker, resting: false);
        cache.At(3, 0.015d);

        long before = GC.GetAllocatedBytesForCurrentThread();
        cache.Rebuild(body, Marker, resting: false);
        IvpMatrix filled = cache.At(3, 0.05d);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBe(0);
        filled.Translation.Z.ShouldBe(8d, 1e-5d);
    }

    /// <remarks>
    /// **The engine does not bound the index**; its interval is a single simulation step, a handful of
    /// ticks, so slot 21 is never asked for. Past the last slot the engine's storage would be overrun, and
    /// the port refuses instead of reading beside the cache.
    /// </remarks>
    [Test]
    public void At_PastTheTwentyFirstSlot_Throws()
    {
        IvpMotionCache cache = new(Rising(), Marker, resting: false);

        Should.Throw<ArgumentOutOfRangeException>(() => cache.At(21, 0.105d));
    }
}
