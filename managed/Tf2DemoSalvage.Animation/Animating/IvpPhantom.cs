using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>What a phantom tells of the cores inside it — <c>IVP_Listener_Phantom</c>'s slots 2 and 3 (B1302).</summary>
public interface IIvpPhantomListener
{
    /// <summary>A core came in: the first of its objects' pairs with the phantom reached into it.</summary>
    /// <param name="core">The core.</param>
    public void CoreEntered(IvpRigidBody core);

    /// <summary>A core went out: the last such pair is clear or gone, and the core is awake.</summary>
    /// <param name="core">The core.</param>
    public void CoreLeft(IvpRigidBody core);
}

/// <summary>
/// An object nothing strikes, which knows what is inside it — <c>IVP_Controller_Phantom</c>, <c>object+0x38</c>, which <c>BecomeTrigger</c> makes
/// (<c>FUN_18001ab20</c>, <c>FUN_180073690</c>, <c>FUN_18008a320</c>; B1302).
/// </summary>
/// <remarks>
/// **Read from the decompiler and the disassembly** (<c>vphysics.dll</c>, the build of `docs/findings/51`). A pair with one is made and minimized like
/// any other and never collides: the scheduler leaves it alone. Instead, as it becomes exact (<see cref="Become"/>) and at each PSI
/// (<see cref="Recheck"/>):
/// <code>
/// not frozen and length &gt; 0 (COMISS/JBE, a NaN is not)  →  clear: flags &amp; 0xc00 → flags &amp;= 0xfffcf3ff, each phantom told it left
/// else  gap = −length, or the extra radius of a frozen pair;  the phantom's own gap added
///       flags &amp; 0xc00 clear → flags &amp; 0xfffdf7ff | 0x10400, each phantom told it reached in;  unlinked;  filed at the next PSI over that gap
/// </code>
/// So one that is inside is looked at again only when its hulls have moved as far as it is deep.
///
/// **A larger mindist counts as it is**: slot 6, which says so, is called and its answer thrown away (`TEST EAX,EAX` at `180098828`, with no jump behind
/// it), so what reaches into the hull round several pieces is inside, though it touch none of them.
///
/// **A core that falls asleep inside stays**: its pairs go with the broad phase, but it is set aside (`+0x70`) and nobody is told, until it is revived
/// and has no pair inside (`FUN_18008ad40`).
/// </remarks>
/// <param name="listener">Who is told.</param>
/// <param name="extraGap"><c>+0x10</c>: 0.1 metres from <c>BecomeTrigger</c>.</param>
public sealed class IvpPhantom(IIvpPhantomListener listener, float extraGap = 0.1f)
{
    /// <summary>The flags of a pair inside a phantom.</summary>
    private const int InsideBits = 0xc00;
    private const int LeavingKeeps = unchecked((int)0xfffcf3ff);
    private const int EnteringKeeps = unchecked((int)0xfffdf7ff);
    private const int EnteringSets = 0x10400;
    private const int FrozenBits = 0xC000;
    private const int AsleepState = 8;

    /// <summary><c>+0x60</c>: how many pairs of each core are inside.</summary>
    private readonly Dictionary<IvpRigidBody, int> _inside = [];

    /// <summary><c>+0x70</c>: the cores that fell asleep inside.</summary>
    private readonly HashSet<IvpRigidBody> _asleep = [];

    /// <summary>A pair with a phantom becoming exact or filed — <c>FUN_180097940</c>.</summary>
    /// <param name="mindist">The pair, on no list.</param>
    /// <param name="environment">The environment.</param>
    /// <param name="minimize">The minimize with no step budget, <c>FUN_180095ad0</c>.</param>
    /// <param name="examine">The scheduler in mode 2, asked for a far pair's removal.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    internal static void Become(IvpMindist mindist, IvpCollisionEnvironment environment, Action<IvpMindist> minimize, Action<IvpMindist> examine)
    {
        ArgumentNullException.ThrowIfNull(mindist);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(minimize);
        ArgumentNullException.ThrowIfNull(examine);

        minimize(mindist);

        (IvpCollisionObject first, IvpCollisionObject second) = mindist.Objects;

        if (IsClear(mindist))
        {
            Leave(mindist);
            environment.MindistManager.LinkExact(mindist, first, second);
            examine(mindist);
            return;
        }

        Enter(mindist);
        File(mindist, environment, first, second, Depth(mindist) + ((first.Phantom ?? second.Phantom)?.ExtraGap ?? 0f));
    }

    /// <summary>An exact pair with a phantom looked at, once minimized — the phantom's half of <c>FUN_1800983e0</c> and <c>FUN_180098710</c>.</summary>
    /// <param name="mindist">The pair.</param>
    /// <param name="queue">The time manager's queue.</param>
    /// <exception cref="ArgumentNullException"><paramref name="mindist"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The pair has no phantom, where the engine reads through null, or no environment.</exception>
    internal static void Recheck(IvpMindist mindist, IvpMinList<IIvpTimeEvent> queue)
    {
        ArgumentNullException.ThrowIfNull(mindist);

        if (IsClear(mindist))
        {
            Leave(mindist);
            return;
        }

        (IvpCollisionObject first, IvpCollisionObject second) = mindist.Objects;

        if (first.Phantom is not null && second.Phantom is not null)
        {
            return;
        }

        IvpPhantom phantom = first.Phantom ?? second.Phantom ?? throw new InvalidOperationException("A phantom's pair has no phantom.");

        if ((mindist.Flags & InsideBits) != 0)
        {
            return;
        }

        IvpCollisionEnvironment environment = first.Environment ?? throw new InvalidOperationException("A phantom's pair has no environment.");
        float gap = Depth(mindist) + phantom.ExtraGap;

        Enter(mindist);
        environment.MindistManager.Unlink(mindist, queue);
        File(mindist, environment, first, second, gap);
    }

    /// <summary>A pair no longer inside, or deleted: each phantom told — <c>FUN_18008b0a0</c>.</summary>
    /// <param name="mindist">The pair.</param>
    internal static void Leave(IvpMindist mindist)
    {
        if ((mindist.Flags & InsideBits) == 0)
        {
            return;
        }

        mindist.Flags &= LeavingKeeps;

        (IvpCollisionObject first, IvpCollisionObject second) = mindist.Objects;
        first.Phantom?.PairLeft(second);
        second.Phantom?.PairLeft(first);
    }

    /// <summary>A core revived, its pairs made again — the listener's slot 2, <c>FUN_18008ad40</c>.</summary>
    /// <param name="core">The core.</param>
    internal void Revived(IvpRigidBody core)
    {
        if (_asleep.Remove(core) && !_inside.ContainsKey(core))
        {
            listener.CoreLeft(core);
        }
    }

    /// <summary>Whether a core is inside, or fell asleep there.</summary>
    /// <param name="core">The core.</param>
    /// <returns>Whether it is.</returns>
    public bool Holds(IvpRigidBody core) => _inside.ContainsKey(core) || _asleep.Contains(core);

    private float ExtraGap => extraGap;

    private static bool IsClear(IvpMindist mindist) => (mindist.Flags & FrozenBits) == 0 && mindist.Length > 0f;

    private static float Depth(IvpMindist mindist) => (mindist.Flags & FrozenBits) == 0 ? -mindist.Length : mindist.ExtraRadius;

    /// <summary>A pair reaching in: each phantom told — <c>FUN_180097ea0</c>, <c>FUN_18008ae50</c>.</summary>
    private static void Enter(IvpMindist mindist)
    {
        if ((mindist.Flags & InsideBits) != 0)
        {
            return;
        }

        mindist.Flags = (mindist.Flags & EnteringKeeps) | EnteringSets;

        (IvpCollisionObject first, IvpCollisionObject second) = mindist.Objects;
        first.Phantom?.PairEntered(second);
        second.Phantom?.PairEntered(first);
    }

    private static void File(IvpMindist mindist, IvpCollisionEnvironment environment, IvpCollisionObject first, IvpCollisionObject second, float gap) =>
        IvpMindistHull.FileRecursive(
            mindist,
            new IvpFarFiling(
                environment.MindistManager, first, second,
                environment.HullPassed ?? throw new InvalidOperationException("A phantom's pair is filed in an environment with no hull-passed handler.")),
            IvpRangeManager.Bounds(CoreOf(first)),
            IvpRangeManager.Bounds(CoreOf(second)),
            gap);

    private void PairEntered(IvpCollisionObject other)
    {
        IvpRigidBody core = CoreOf(other);

        if (_inside.TryGetValue(core, out int pairs))
        {
            _inside[core] = pairs + 1;
            return;
        }

        _inside[core] = 1;

        // One that fell asleep in here was never told to have left.
        if (!_asleep.Remove(core))
        {
            listener.CoreEntered(core);
        }
    }

    private void PairLeft(IvpCollisionObject other)
    {
        IvpRigidBody core = CoreOf(other);
        int pairs = _inside.GetValueOrDefault(core);

        if (pairs > 1)
        {
            _inside[core] = pairs - 1;
            return;
        }

        _inside.Remove(core);

        if (other.MovementState == AsleepState)
        {
            _asleep.Add(core);
            return;
        }

        listener.CoreLeft(core);
    }

    private static IvpRigidBody CoreOf(IvpCollisionObject collisionObject) =>
        collisionObject.Core ?? throw new InvalidOperationException("An object in a phantom has no core.");
}
