using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A deep copy of an object graph that keeps its shape: an object reached twice is copied once, so two references that
/// named one object name one copy (D217).
/// </summary>
/// <remarks>
/// **Why one generic copier rather than a <c>Clone</c> on every type.** The host's in-place state is dozens of
/// types — the entity table and every <c>EntityState</c>, the decoder's baselines, the feeds, every client entity
/// and its histories — and they reference each other: an entity sits in a dictionary by slot AND in
/// several lists. Hand-written clones would each have to agree on that sharing, and a field added later would
/// be silently left out of one. Copying by reflection copies every field there is, and the identity map keeps the
/// sharing. What it must NOT copy is said by the caller (the <c>share</c> set) and by <see cref="Immutable"/>.
///
/// **Held by a test of the whole thing, not by inspection:** a host snapshotted mid-demo and resumed must reach
/// what a straight play reaches (<c>DemoPlaybackConformanceTests</c>).
/// </remarks>
internal static partial class StateCopy
{
    /// <summary>
    /// The last copy's map from original to copy, emptied, for this thread's next: grown anew for each, it was half of what a
    /// full match's snapshot allocated, 27 MB of 51.
    /// </summary>
    [ThreadStatic]
    private static Dictionary<object, object>? _scratch;

    /// <summary>About what this thread's last copy allocated for its map, which the copy does not hold.</summary>
    [field: ThreadStatic]
    internal static long MapGrowth { get; private set; }

    /// <summary>Copies a graph.</summary>
    /// <typeparam name="T">The root's type.</typeparam>
    /// <param name="source">The root.</param>
    /// <param name="share">Instances handed over as they are rather than copied.</param>
    /// <param name="freeze">Whether to freeze every <see cref="PropertyBag"/> in the source first, so its copies share them.</param>
    /// <returns>The copy.</returns>
    public static T Of<T>(T source, IReadOnlySet<object> share, bool freeze = false)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(share);

        // Taken rather than read, so a copy within a copy would make its own.
        Dictionary<object, object> copies = _scratch ?? new(ReferenceEqualityComparer.Instance);
        _scratch = null;
        int capacity = copies.Capacity;

        try
        {
            return (T)CopyWhole(source, share, copies, new Reuse(share, prior: null, created: null) { Freeze = freeze });
        }
        finally
        {
            // Each growth doubles it, so all of them made twice the difference; an entry is 24 bytes and a bucket 4.
            MapGrowth = 2L * (copies.Capacity - capacity) * 28;
            copies.Clear();
            _scratch = copies;
        }
    }

    /// <summary>
    /// Copies a graph, reusing any object of an EARLIER copy whose original has not changed since (D217 step 3).
    /// </summary>
    /// <typeparam name="T">The root's type.</typeparam>
    /// <param name="source">The root.</param>
    /// <param name="share">Instances handed over as they are rather than copied.</param>
    /// <param name="prior">The earlier copy's map from original to copy, or null for a full copy.</param>
    /// <param name="copies">This copy's map, to pass as <paramref name="prior"/> next time.</param>
    /// <returns>The copy.</returns>
    /// <remarks>
    /// **What makes checkpoints affordable**: consecutive checkpoints of one pass differ in a small part of their state —
    /// the decoder's baselines and string tables barely move — so each shares everything unchanged with the one before.
    /// An earlier copy is reused only when its original is still equal to it, field for field, floats bit for bit, and
    /// every reference in it still names the copy of the same original — so the shape of the graph is kept too. Copies
    /// are never written after they are made (a resume copies its checkpoint again), which is what makes sharing them
    /// between checkpoints safe.
    /// </remarks>
    /// <param name="created">When given, filled with what the copy CREATED rather than reused, by type — the diagnostic for
    /// what a checkpoint costs beyond the one before.</param>
    /// <param name="freeze">Whether to freeze every <see cref="PropertyBag"/> in the source first, so this copy and every
    /// copy of it share them (D217 step 4); a checkpoint does, nothing else.</param>
    public static T Of<T>(
        T source,
        IReadOnlySet<object> share,
        Dictionary<object, object>? prior,
        out Dictionary<object, object> copies,
        Dictionary<Type, (long Objects, long Elements)>? created = null,
        bool freeze = false)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(share);

        copies = new(ReferenceEqualityComparer.Instance);
        Reuse reuse = new(share, prior, created) { Freeze = freeze };

        T copy = (T)CopyWhole(source, share, copies, reuse);
        reuse.MapReused(copies);
        return copy;
    }

    /// <summary>Whether an original still equals its earlier copy, memoised over one copy.</summary>
    private sealed class Reuse(IReadOnlySet<object> share, Dictionary<object, object>? prior, Dictionary<Type, (long Objects, long Elements)>? created)
    {
        private readonly Dictionary<object, bool> _same = new(ReferenceEqualityComparer.Instance);

        /// <summary>The originals being compared now, each with its depth in the comparison.</summary>
        private readonly Dictionary<object, int> _comparing = new(ReferenceEqualityComparer.Instance);

        /// <summary>Originals found equal only while an assumption above them is still open.</summary>
        private readonly List<object> _pending = [];

        /// <summary>The shallowest open assumption the comparison in progress has leaned on.</summary>
        private int _leanedOn = int.MaxValue;

        /// <summary>
        /// The clones made and not yet gone into, each still naming what its original does; and the originals an earlier copy's object stands for, which are
        /// gone through and not written.
        /// </summary>
        public Stack<(object Of, bool Writes)> Unfilled { get; } = [];

        /// <summary>The graph's last whole copy, which this one is taken against (<see cref="Since"/>).</summary>
        public Whole? Last { get; init; }

        /// <summary>The graph's root, which is copied whether it changed or not: the copy is told of <see cref="Into"/> by it.</summary>
        public object? Root { get; init; }

        /// <summary>How many objects the copy made.</summary>
        public int Own { get; private set; }

        /// <summary>Where what changed since <see cref="Last"/> is noted.</summary>
        public Changes? Into { get; init; }

        /// <summary>What the snapshot being copied has in place of its whole one's objects (<see cref="Resume"/>).</summary>
        public Changes? From { get; init; }

        /// <summary>Whether the copy freezes every <see cref="PropertyBag"/> it reaches, in the ORIGINAL, before copying it.</summary>
        public bool Freeze { get; init; }

        /// <summary>Counts a NEW object (an array counts its elements), when the caller asked what a copy creates.</summary>
        public void Created(Type type, long elements)
        {
            Own++;
            if (created is not null)
            {
                (long objects, long count) = created.GetValueOrDefault(type);
                created[type] = (objects + 1, count + elements);
            }
        }

        /// <summary>The earlier copy of <paramref name="original"/>, when it can stand for a copy made now.</summary>
        public object? Unchanged(object original) =>
            prior is not null && prior.TryGetValue(original, out object? earlier) && Same(original, earlier) ? earlier : null;

        /// <summary>
        /// Adds every original found unchanged to this copy's map — the descendants of a reused object were never visited
        /// by the copy, and without them the NEXT copy could not recognise them and would copy them again.
        /// </summary>
        public void MapReused(Dictionary<object, object> copies)
        {
            foreach ((object original, bool same) in _same)
            {
                if (same && !copies.ContainsKey(original))
                {
                    copies[original] = prior![original];
                }
            }
        }

        /// <remarks>
        /// **A cycle is judged as one** (Tarjan's lowlink, applied to equality). An object being compared is assumed equal
        /// when a cycle leads back to it, so the recursion ends — but an object judged equal only BECAUSE of that
        /// assumption is not known equal until the assumption is settled: if the object the cycle leads back to turns out
        /// changed, reusing the other's earlier copy would close the copy's cycle on its stale copy. So such a judgement is
        /// held pending, and memoised only when the outermost assumption it leaned on holds; a "changed" is always final,
        /// since an assumption only ever adds equality. An acyclic graph leans on nothing and is memoised as it goes.
        /// </remarks>
        private bool Same(object original, object earlier)
        {
            if (_comparing.TryGetValue(original, out int at))
            {
                _leanedOn = Math.Min(_leanedOn, at);
                return true;
            }

            if (_same.TryGetValue(original, out bool known))
            {
                return known;
            }

            int depth = _comparing.Count;
            int pendingFrom = _pending.Count;
            int outer = _leanedOn;
            _comparing.Add(original, depth);
            _leanedOn = int.MaxValue;
            bool same = Compare(original, earlier);
            _comparing.Remove(original);
            int leanedOn = _leanedOn;
            _leanedOn = Math.Min(outer, leanedOn >= depth ? int.MaxValue : leanedOn);

            if (!same)
            {
                _same[original] = false;
            }
            else if (leanedOn < depth)
            {
                _pending.Add(original);
                return true;
            }
            else
            {
                _same[original] = true;
            }

            // Settled here: what was pending on this one holds with it, or is unknown again without it.
            for (int index = pendingFrom; same && index < _pending.Count; index++)
            {
                _same[_pending[index]] = true;
            }

            _pending.RemoveRange(pendingFrom, _pending.Count - pendingFrom);
            return same;
        }

        /// <summary>A one-dimensional array of primitives as its bytes.</summary>
        private static ReadOnlySpan<byte> Bytes(Array array) =>
            MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(array), Buffer.ByteLength(array));

        private bool Compare(object original, object earlier)
        {
            Type type = original.GetType();

            if (type != earlier.GetType())
            {
                return false;
            }

            if (original is Array array)
            {
                Array other = (Array)earlier;

                if (array.Length != other.Length || array.Rank != 1)
                {
                    return false;
                }

                Type element = type.GetElementType()!;

                // Primitives and enums byte for byte, unboxed: bit for bit is what Value asks of a float too, and these
                // have no padding to differ in. A struct may, so it stays element by element.
                if (element.IsPrimitive || element.IsEnum)
                {
                    return Bytes(array).SequenceEqual(Bytes(other));
                }

                for (int index = 0; index < array.Length; index++)
                {
                    if (!Value(array.GetValue(index), other.GetValue(index)))
                    {
                        return false;
                    }
                }

                return true;
            }

            return SameFields(original, earlier, type);
        }

        private bool SameFields(object original, object earlier, Type type)
        {
            for (Type? level = type; level is not null; level = level.BaseType)
            {
                foreach (FieldInfo field in StateCopy.Fields(level))
                {
                    if (!Value(field.GetValue(original), field.GetValue(earlier)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private bool Value(object? original, object? earlier)
        {
            if (original is null || earlier is null)
            {
                return original is null && earlier is null;
            }

            Type type = original.GetType();

            if (type != earlier.GetType())
            {
                return false;
            }

            // Bit for bit: `0f.Equals(-0f)` is true and the engine's comparisons can tell them apart.
            if (original is float single)
            {
                return BitConverter.SingleToInt32Bits(single) == BitConverter.SingleToInt32Bits((float)earlier);
            }

            if (original is double number)
            {
                return BitConverter.DoubleToInt64Bits(number) == BitConverter.DoubleToInt64Bits((double)earlier);
            }

            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal))
            {
                return original.Equals(earlier);
            }

            if (Immutable(type) || share.Contains(original))
            {
                return ReferenceEquals(original, earlier) || (type.IsValueType && original.Equals(earlier));
            }

            if (IsInline(type))
            {
                return InlineBytes(original).AsSpan().SequenceEqual(InlineBytes(earlier));
            }

            if (type.IsValueType)
            {
                return SameFields(original, earlier, type);
            }

            // A reference must still name the copy of the same original, and that original must be unchanged too.
            return prior!.TryGetValue(original, out object? copied) && ReferenceEquals(copied, earlier) && Same(original, earlier);
        }
    }

    /// <summary>Every object reachable from a root, the root included — what a copy may share when the root is immutable.</summary>
    /// <param name="root">The root, such as the demo's schema.</param>
    /// <returns>The objects, compared by identity.</returns>
    /// <remarks>
    /// **For the schema, which never changes once parsed**: a decoded property carries its <c>SendProperty</c> by value
    /// inside a struct, so sharing the schema's ROOT left every property definition an entity referred to copied again
    /// per snapshot (measured 4.2 MB on movement-test). Sharing everything under it stops that.
    /// </remarks>
    public static HashSet<object> Reachable(object root)
    {
        ArgumentNullException.ThrowIfNull(root);

        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        Stack<object> pending = new([root]);

        while (pending.TryPop(out object? next))
        {
            if (!seen.Add(next))
            {
                continue;
            }

            if (next is Array array)
            {
                if (HasReferences(array.GetType().GetElementType()!))
                {
                    foreach (object? item in array)
                    {
                        Visit(item, pending);
                    }
                }

                continue;
            }

            for (Type? type = next.GetType(); type is not null; type = type.BaseType)
            {
                foreach (FieldInfo field in Fields(type))
                {
                    Visit(field.GetValue(next), pending);
                }
            }
        }

        return seen;
    }

    private static void Visit(object? value, Stack<object> pending)
    {
        if (value is null || Immutable(value.GetType()))
        {
            return;
        }

        if (!value.GetType().IsValueType)
        {
            pending.Push(value);
            return;
        }

        if (HasReferences(value.GetType()))
        {
            // A struct's references are followed in place; the boxed struct itself is not an object to share.
            for (Type? type = value.GetType(); type is not null && type.IsValueType; type = type.BaseType)
            {
                foreach (FieldInfo field in Fields(type))
                {
                    Visit(field.GetValue(value), pending);
                }
            }
        }
    }

    /// <summary>Copies a root and all it reaches, one object at a time.</summary>
    /// <remarks>
    /// **Not by recursion** (B1037): a copy made waits in <see cref="Reuse.Unfilled"/> to be gone into, so a chain of any length, as the pairs of a
    /// physics environment are, needs no stack for it.
    /// </remarks>
    private static object CopyWhole(object source, IReadOnlySet<object> share, Dictionary<object, object> copies, Reuse reuse)
    {
        object copy = Copy(source, share, copies, reuse)!;
        Walk walk = new(share, copies, reuse);
        while (reuse.Unfilled.TryPop(out (object Of, bool Writes) next))
        {
            (next.Writes ? FillOf(next.Of.GetType()) : VisitOf(next.Of.GetType()))(next.Of, walk);
        }

        return copy;
    }

    /// <summary>
    /// A delegate that is a copied object's own method, or a lambda of one (<see cref="CopiesItsDelegatesAttribute"/>), made the copy's; any other is
    /// an input, and shared.
    /// </summary>
    private static Delegate Rebound(Delegate bound, IReadOnlySet<object> share, Dictionary<object, object> copies, Reuse reuse)
    {
        if (bound.Target is not { } target || !IsRebound(target.GetType()))
        {
            return bound;
        }

        return bound.HasSingleTarget
            ? Delegate.CreateDelegate(bound.GetType(), Copy(target, share, copies, reuse), bound.Method)
            : throw new NotSupportedException($"{bound.GetType()} has several targets; StateCopy cannot copy it.");
    }

    /// <summary>Whether a delegate's target is of a type that takes its delegates along: that type, or the class a lambda of it captures into.</summary>
    private static bool IsRebound(Type target) => ReboundTypes.GetOrAdd(target, static type =>
    {
        for (Type? at = type; at is not null; at = at.DeclaringType)
        {
            if (at.IsDefined(typeof(CopiesItsDelegatesAttribute), inherit: false))
            {
                return true;
            }
        }

        return false;
    });

    private static readonly ConcurrentDictionary<Type, bool> ReboundTypes = new();

    private static object? Copy(object? value, IReadOnlySet<object> share, Dictionary<object, object> copies, Reuse reuse)
    {
        if (value is null)
        {
            return null;
        }

        if (value is Delegate bound)
        {
            return Rebound(bound, share, copies, reuse);
        }

        Type type = value.GetType();

        if (Immutable(type) || share.Contains(value))
        {
            return value;
        }

        if (type.IsValueType)
        {
            // A struct is copied by value already; only references inside it need following, and one whose references
            // all stay the same is its own copy.
            if (!Follows(type))
            {
                return value;
            }

            object box = Shallow(value);
            FillOf(type)(box, new Walk(share, copies, reuse));
            return box;
        }

        // Nothing can be written into an empty array, and an empty List holds the runtime's one: a copy of it would make
        // two lists that share it look different from two that do not.
        if (value is Array { Length: 0 })
        {
            copies[value] = value;
            return value;
        }

        if (reuse.From is { } from && from.Instead.TryGetValue(value, out object? instead))
        {
            value = instead;
        }

        if (copies.TryGetValue(value, out object? done))
        {
            return done;
        }

        // A checkpoint freezes each entity's properties first, so the copy and every resume of it share them (D217 step 4).
        // A bag under a parent reused unchanged above never reaches here, and needs not: it is unchanged only if its
        // shell still names the same Frozen as the prior copy's, which means it is still frozen (StateCopyTests holds it).
        if (reuse.Freeze && value is PropertyBag bag)
        {
            bag.Freeze();
        }

        if (reuse.Unchanged(value) is { } earlier)
        {
            // Its children are the earlier copy's too; mapping them keeps a second reference to one of them on the same copy.
            copies[value] = earlier;
            return earlier;
        }

        object? kept = null;
        if (reuse.Last?.Copies.TryGetValue(value, out kept) == true && !ReferenceEquals(value, reuse.Root) && IsAsKept(value, kept, reuse.Last.Copies))
        {
            copies[value] = kept;
            if (value is not Array { } still || Follows(still.GetType().GetElementType()!))
            {
                reuse.Unfilled.Push((value, Writes: false));
            }

            return kept;
        }

        object made = Cloned(value, type, copies, reuse);
        if (kept is not null)
        {
            reuse.Into!.Instead[kept] = made;
        }

        return made;
    }

    /// <summary>A shallow copy, put by to be gone into.</summary>
    private static object Cloned(object value, Type type, Dictionary<object, object> copies, Reuse reuse)
    {
        if (value is Array array)
        {
            Type element = type.GetElementType()!;
            if (HasReferences(element) && array.Rank > 1)
            {
                // Copied element by element only in one dimension; a shallow copy here would share what looks copied.
                throw new NotSupportedException($"{type} has more than one dimension and holds references; StateCopy cannot copy it.");
            }

            // A clone holds every element already; only an element whose copy is another object is written (B933).
            Array copy = (Array)Shallow(array);
            reuse.Created(type, array.Length);
            copies[value] = copy;

            if (Follows(element))
            {
                reuse.Unfilled.Push((copy, Writes: true));
            }

            return copy;
        }

        object instance = Shallow(value);
        reuse.Created(type, 1);
        copies[value] = instance;
        reuse.Unfilled.Push((instance, Writes: true));
        return instance;
    }

    /// <summary>One copy under way, as a fill hands it each reference it meets.</summary>
    private sealed class Walk(IReadOnlySet<object> share, Dictionary<object, object> copies, Reuse reuse)
    {
        /// <summary>What stands in the copy for something the original names.</summary>
        public object? StandIn(object? value) => Copy(value, share, copies, reuse);
    }

    private delegate void StructFill<T>(ref T value, Walk walk);

    /// <summary>
    /// What fills a shallow clone of a type: each field holding a reference is copied in turn, and each <see cref="NotCopiedAttribute"/> field goes back
    /// to its default. An array's is that of each element.
    /// </summary>
    /// <remarks>
    /// **Why a clone first (B933).** Read and written one field at a time through reflection, every primitive field was
    /// boxed to be read: a playback snapshot took 258 to 334 ms and 23 to 28 generation 0 collections. A clone carries
    /// every field without references over in one copy, so only the fields that need following are left.
    ///
    /// **Why those are written by code made for the type** (B1064). Reflection boxes a struct to read it and again to write it, a dictionary's every entry
    /// among them. The boxes were near a third of what a physics copy allocated, and the snapshots' spacing counts what a copy allocates.
    /// </remarks>
    private static Action<object, Walk> FillOf(Type type) => Fills.GetOrAdd(type, static type =>
    {
        if (type.GetElementType() is { } element)
        {
            return element switch
            {
                { IsValueType: true } => Over(nameof(FillElements), element),
                { IsPointer: true } or { IsFunctionPointer: true } => throw new NotSupportedException($"{type} holds pointers; StateCopy cannot copy it."),
                _ => FillReferences,
            };
        }

        return type.IsValueType ? Over(nameof(FillBox), type) : Emit<Action<object, Walk>>(type, typeof(object), writes: true);
    });

    private static readonly ConcurrentDictionary<Type, Action<object, Walk>> Fills = new();

    // A reference type's one-dimensional array is an object[] (array covariance), read and written without
    // Array.SetValue, which was 30% of a playback checkpoint's own time (B933).
    private static void FillReferences(object array, Walk walk)
    {
        object?[] into = (object?[])array;
        for (int index = 0; index < into.Length; index++)
        {
            object? item = into[index];
            object? copied = walk.StandIn(item);
            if (!ReferenceEquals(copied, item))
            {
                into[index] = copied;
            }
        }
    }

    // Any value type, a `Nullable` too, which a `struct` constraint would refuse.
    private static void FillElements<T>(object array, Walk walk)
    {
        foreach (ref T element in ((T[])array).AsSpan())
        {
            StructPlan<T>.Fill(ref element, walk);
        }
    }

    private static void FillBox<T>(object box, Walk walk)
        where T : struct => StructPlan<T>.Fill(ref Unsafe.Unbox<T>(box), walk);

    private static void FillStruct<T>(ref T value, Walk walk) => StructPlan<T>.Fill(ref value, walk);

    private static class StructPlan<T>
    {
        public static readonly StructFill<T> Fill = Emit<StructFill<T>>(typeof(T), typeof(T).MakeByRefType(), writes: true);

        public static readonly StructFill<T> GoThrough = Emit<StructFill<T>>(typeof(T), typeof(T).MakeByRefType(), writes: false);
    }

#pragma warning disable S3011 // A deep copy reaches private fields by design.
    private static Action<object, Walk> Over(string fill, Type of) =>
        typeof(StateCopy).GetMethod(fill, BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(of).CreateDelegate<Action<object, Walk>>();

    /// <summary>Writes the code that fills one type, its bases' fields too.</summary>
    /// <typeparam name="TFill">The delegate.</typeparam>
    /// <param name="type">The type.</param>
    /// <param name="handed">What the code is handed it as: the object, or a struct by reference.</param>
    /// <param name="writes">Whether it writes what comes back; else it only goes through.</param>
    private static TFill Emit<TFill>(Type type, Type handed, bool writes)
        where TFill : Delegate
    {
        if (IsInline(type))
        {
            throw new NotSupportedException($"{type} is an inline array of references; StateCopy cannot follow it.");
        }

        DynamicMethod code = new($"Fill {type}", null, [handed, typeof(Walk)], typeof(StateCopy).Module, skipVisibility: true);
        ILGenerator write = code.GetILGenerator();
        MethodInfo copy = typeof(Walk).GetMethod(nameof(Walk.StandIn))!;
        MethodInfo inside = typeof(StateCopy).GetMethod(writes ? nameof(FillStruct) : nameof(VisitStruct), BindingFlags.Static | BindingFlags.NonPublic)!;

        for (Type? level = type; level is not null; level = level.BaseType)
        {
            FieldPlan plan = PlanOf(level);
            foreach (FieldInfo field in plan.References)
            {
                RefusePointer(level, field);
                if (field.FieldType.IsValueType)
                {
                    write.Emit(OpCodes.Ldarg_0);
                    write.Emit(OpCodes.Ldflda, field);
                    write.Emit(OpCodes.Ldarg_1);
                    write.Emit(OpCodes.Call, inside.MakeGenericMethod(field.FieldType));
                    continue;
                }

                if (writes)
                {
                    write.Emit(OpCodes.Ldarg_0);
                }

                write.Emit(OpCodes.Ldarg_1);
                write.Emit(OpCodes.Ldarg_0);
                write.Emit(OpCodes.Ldfld, field);
                write.Emit(OpCodes.Call, copy);

                if (writes)
                {
                    write.Emit(OpCodes.Stfld, field);
                }
                else
                {
                    write.Emit(OpCodes.Pop);
                }
            }

            foreach (FieldInfo field in writes ? plan.NotCopied : [])
            {
                write.Emit(OpCodes.Ldarg_0);
                write.Emit(OpCodes.Ldflda, field);
                write.Emit(OpCodes.Initobj, field.FieldType);
            }
        }

        write.Emit(OpCodes.Ret);
        return code.CreateDelegate<TFill>();
    }
#pragma warning restore S3011

    /// <summary>One type's own fields that a copy must follow, and those it must reset.</summary>
    /// <param name="References">The copied fields that hold references (every reference type does).</param>
    /// <param name="NotCopied">The <see cref="NotCopiedAttribute"/> fields.</param>
    private sealed record FieldPlan(FieldInfo[] References, FieldInfo[] NotCopied);

    private static readonly ConcurrentDictionary<Type, FieldPlan> Plans = new();

#pragma warning disable S3011 // A deep copy reaches private fields and the protected MemberwiseClone by design.
    private static FieldPlan PlanOf(Type type) => Plans.GetOrAdd(type, static type => new FieldPlan(
        [.. Fields(type).Where(field => Follows(field.FieldType))],
        [.. type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(LeftOut)]));

    // `object.MemberwiseClone`, which is protected: the runtime's own shallow copy, a boxed struct included.
    private static readonly Func<object, object> Shallow = typeof(object)
        .GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!
        .CreateDelegate<Func<object, object>>();
#pragma warning restore S3011

    /// <summary>
    /// A field a copy leaves at its default and a comparison ignores: an instance's claim on what it alone may write,
    /// which a copy must not inherit (<see cref="PropertyBag"/>'s ownership, D217 step 4).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class NotCopiedAttribute : Attribute;

    /// <summary>Whether a copy leaves a field at its default, and a comparison looks past it.</summary>
    internal static bool LeftOut(FieldInfo field) =>
        field.IsDefined(typeof(NotCopiedAttribute), inherit: false) || field.IsDefined(typeof(LeftOutOfCopiesAttribute), inherit: false);

    private static readonly ConcurrentDictionary<Type, FieldInfo[]> FieldsByType = new();

    // Reaching private fields is the whole of a deep copy: it copies what each type keeps to itself.
#pragma warning disable S3011
    private static FieldInfo[] Fields(Type type) => FieldsByType.GetOrAdd(type, static type =>
        [.. type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(static field => !LeftOut(field))]);
#pragma warning restore S3011

    /// <summary>
    /// The approximate bytes of every object reachable from a root that <paramref name="seen"/> has not met yet — what
    /// this root keeps beyond what was already counted (D217 step 4, part 3).
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="share">Shared inputs, counted as nothing: every checkpoint holds the same ones.</param>
    /// <param name="seen">Objects already counted, by identity; filled as this walks.</param>
    /// <returns>Bytes: a 16-byte header plus each field's size for an object, 24 plus the elements for an array.</returns>
    /// <remarks>
    /// **An estimate with a control**: the probe prints the sum over every owner beside the measured retained heap, and
    /// the two must agree to within the runtime's own overheads. It ranks owners; it is not an allocator's count.
    /// </remarks>
    /// <param name="byType">When given, filled with the same bytes by the type of the object that holds them.</param>
    public static long Footprint(object root, IReadOnlySet<object> share, HashSet<object> seen, Dictionary<Type, long>? byType = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(share);
        ArgumentNullException.ThrowIfNull(seen);

        long bytes = 0;
        Stack<object> pending = new([root]);

        while (pending.TryPop(out object? next))
        {
            Type type = next.GetType();

            // Strings and the shared write-once forms are state a checkpoint keeps, so they count; the other immutable
            // types (delegates, reflection, the demo's own bytes) are inputs.
            bool input = share.Contains(next)
                || (Immutable(type) && type != typeof(string) && !HeldState(type));

            if (input || !seen.Add(next))
            {
                continue;
            }

            long size = Size(next, type, pending);
            bytes += size;

            if (byType is not null)
            {
                byType[type] = byType.GetValueOrDefault(type) + size;
            }
        }

        return bytes;
    }

    /// <summary>One object's own bytes, pushing what it references.</summary>
    private static long Size(object next, Type type, Stack<object> pending)
    {
        if (next is string text)
        {
            return 22 + (2L * text.Length);
        }

        if (next is Array array)
        {
            Type element = type.GetElementType()!;

            if (HasReferences(element))
            {
                foreach (object? item in array)
                {
                    Follow(item, pending);
                }
            }

            return 24 + ((long)array.Length * SlotSize(element));
        }

        long size = 16;

        for (Type? level = type; level is not null; level = level.BaseType)
        {
            foreach (FieldInfo field in Fields(level))
            {
                size += SlotSize(field.FieldType);

                if (HasReferences(field.FieldType))
                {
                    Follow(field.GetValue(next), pending);
                }
            }
        }

        return size;
    }

    private static int SlotSize(Type type) =>
        type.IsValueType ? RuntimeHelpers.SizeOf(type.TypeHandle) : IntPtr.Size;

    /// <summary>Pushes the objects a value names: itself if a reference, or the references inside it if a struct.</summary>
    private static void Follow(object? value, Stack<object> pending)
    {
        if (value is null)
        {
            return;
        }

        Type type = value.GetType();

        if (!type.IsValueType)
        {
            pending.Push(value);
            return;
        }

        for (Type? level = type; level is not null && level.IsValueType; level = level.BaseType)
        {
            foreach (FieldInfo field in Fields(level))
            {
                if (HasReferences(field.FieldType))
                {
                    Follow(field.GetValue(value), pending);
                }
            }
        }
    }

    /// <summary>A hash of every VALUE reachable from a root, identity ignored except for the graph's shape.</summary>
    /// <param name="root">The root.</param>
    /// <param name="share">Instances hashed as a marker rather than followed, as a copy shares them.</param>
    /// <returns>The hash, as hex.</returns>
    /// <remarks>
    /// **The control for "nothing wrote the checkpoint"** (D217 step 4). Comparing a checkpoint with a copy of it cannot
    /// see a write into something they SHARE — a frozen bag's chunks are both of theirs — so this follows shared frozen
    /// state too, and two hashes of one checkpoint, before and after a window, must agree.
    /// </remarks>
    /// <param name="bagValues">
    /// Whether a <see cref="PropertyBag"/> is hashed by its keys, values and sequences in order rather than by its
    /// chunks: two runs to one state agree though a copy thaws its bags into chunks of its own (D283 step 4's seek).
    /// </param>
    /// <param name="changes">For a snapshot, what it has in place of its whole one's (<see cref="Since"/>).</param>
    public static string Digest(object root, IReadOnlySet<object> share, bool bagValues = false, Changes? changes = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(share);

        using System.Security.Cryptography.IncrementalHash hash =
            System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        Hash(root, new Hashing(share, new Dictionary<object, int>(ReferenceEqualityComparer.Instance), hash, bagValues) { Changes = changes });
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>
    /// A type copies share that is still what the client read, not an input: a digest follows it and a footprint counts it.
    /// </summary>
    private static bool HeldState(Type type) =>
        type == typeof(PropertyBag.Frozen) || type == typeof(Schema.DecodedProperties)
        || type == typeof(PrecacheArrival) || type == typeof(Net.GameEventDefinition)
        || type == typeof(SceneGameEvent) || type == typeof(ScenePlayerDetail) || type == typeof(SceneItem);

    private sealed record Hashing(
        IReadOnlySet<object> Share, Dictionary<object, int> Seen, System.Security.Cryptography.IncrementalHash Sha, bool BagValues)
    {
        /// <summary>The hash of each object copies share, taken by itself.</summary>
        public Dictionary<object, byte[]> Held { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>What a snapshot has in place of its whole one's objects.</summary>
        public Changes? Changes { get; init; }
    }

    private static void Hash(object? value, Hashing hashing)
    {
        (IReadOnlySet<object> share, Dictionary<object, int> seen, System.Security.Cryptography.IncrementalHash hash, _) = hashing;
        value = hashing.Changes is { } changes ? changes.Now(value) : value;
        if (value is null)
        {
            hash.AppendData("n"u8);
            return;
        }

        Type type = value.GetType();
        hash.AppendData(BitConverter.GetBytes(type.TypeHandle.Value));

        switch (value)
        {
            case float single:
                hash.AppendData(BitConverter.GetBytes(BitConverter.SingleToInt32Bits(single)));
                return;
            case double number:
                hash.AppendData(BitConverter.GetBytes(BitConverter.DoubleToInt64Bits(number)));
                return;
            case string text:
                hash.AppendData(BitConverter.GetBytes(text.Length));
                hash.AppendData(MemoryMarshal.AsBytes(text.AsSpan()));
                return;
            case ReadOnlyMemory<byte> bytes:
                hash.AppendData(BitConverter.GetBytes(bytes.Length));
                hash.AppendData(bytes.Span);
                return;
            default:
                break;
        }

        if (type.IsPrimitive || type.IsEnum || type == typeof(decimal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!));
            return;
        }

        // Shared inputs and the truly immutable are markers; a frozen bag is followed, being the state under test.
        if ((Immutable(type) && !HeldState(type)) || share.Contains(value))
        {
            hash.AppendData("s"u8);
            return;
        }

        // Which empty array it is says nothing (<see cref="Copy"/>).
        if (value is Array { Length: 0 })
        {
            hash.AppendData("e"u8);
            return;
        }

        // Hashed by itself, once: a copy shares it but copies the host's own references to the same lists, so a back-reference
        // across the two would tell a resumed host from the one that played on.
        if (!type.IsValueType && type.IsDefined(typeof(SharedByCopiesAttribute), inherit: false))
        {
            if (!hashing.Held.TryGetValue(value, out byte[]? alone))
            {
                // Named before it is gone into, so one that held itself would end.
                hashing.Held[value] = [];
                using System.Security.Cryptography.IncrementalHash own =
                    System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
                HashContents(value, type, hashing with { Seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance), Sha = own });
                alone = own.GetHashAndReset();
                hashing.Held[value] = alone;
            }

            hash.AppendData(alone);
            return;
        }

        if (!type.IsValueType)
        {
            if (seen.TryGetValue(value, out int at))
            {
                hash.AppendData(BitConverter.GetBytes(at));
                return;
            }

            seen[value] = seen.Count;
        }

        HashContents(value, type, hashing);
    }

    private static void HashContents(object value, Type type, Hashing hashing)
    {
        System.Security.Cryptography.IncrementalHash hash = hashing.Sha;

        if (IsInline(type))
        {
            hash.AppendData(InlineBytes(value));
            return;
        }

        if (hashing.BagValues && value is PropertyBag bag)
        {
            // Each value on its own: whether two values share an array is how they were decoded, not what they are.
            foreach ((string key, Schema.PropertyValue property) in bag)
            {
                Hash(key, hashing);
                Hash(property, hashing with { Seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance) });
                Hash(bag.Sequence(key), hashing);
            }

            return;
        }

        if (value is Array array)
        {
            hash.AppendData(BitConverter.GetBytes(array.Length));
            Type element = type.GetElementType()!;

            if ((element.IsPrimitive || element.IsEnum) && array.Rank == 1)
            {
                hash.AppendData(MemoryMarshal.CreateReadOnlySpan(ref MemoryMarshal.GetArrayDataReference(array), Buffer.ByteLength(array)));
                return;
            }

            foreach (object? item in array)
            {
                Hash(item, hashing);
            }

            return;
        }

        for (Type? level = type; level is not null; level = level.BaseType)
        {
            // A runtime collection's `_version` counts writes since it was made: how it got here, not what it holds.
            foreach (FieldInfo field in Fields(level).Where(static field =>
                field.Name != "_version" || field.DeclaringType?.Namespace != "System.Collections.Generic"))
            {
                Hash(field.GetValue(value), hashing);
            }
        }
    }

    // Memoised per type, as Immutable is (B933): asked for every field of every object copied, `IsPrimitive` and
    // `IsEnum` were 41% of a playback checkpoint's own time.
    private static bool HasReferences(Type type) => ContainsReferences.GetOrAdd(type, static type =>
        !type.IsPrimitive && !type.IsEnum && (!type.IsValueType || Ask(type)));

    /// <summary>Whether a copy must go into a value declared as this type, or has it whole from the clone it sits in.</summary>
    /// <remarks>
    /// **Text and the other immutable forms are references a copy shares** (B968): a table of names was unboxed entry by
    /// entry, 100,000 a snapshot on f12, to find nothing to copy. The declared type decides, so it must admit no other: an
    /// immutable class anyone may derive from is gone into still.
    /// </remarks>
    private static bool Follows(Type type) => Followed.GetOrAdd(type, static type =>
        HasReferences(type) && (typeof(Delegate).IsAssignableFrom(type) || !(Immutable(type) && type.IsSealed))
        && (!type.IsValueType || PlanOf(type) is { } plan && (plan.References.Length > 0 || plan.NotCopied.Length > 0)));

    private static readonly ConcurrentDictionary<Type, bool> Followed = new();

    private static readonly ConcurrentDictionary<Type, bool> ContainsReferences = new();

    private static bool Ask(Type type) =>
        (bool)typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.IsReferenceOrContainsReferences))!
            .MakeGenericMethod(type).Invoke(null, null)!;

    /// <summary>Types whose instances never change, so a copy may share them.</summary>
    /// <param name="type">The type.</param>
    /// <returns>Whether it is shared rather than copied.</returns>
    /// <remarks>
    /// **Only the ones that cannot change at all.** A record is NOT here: `init` stops reassignment of its members but
    /// a member can be a list someone appends to.
    ///
    /// **A <see cref="ReadOnlyMemory{T}"/> is here, and that is a decision about the input, not about the type.**
    /// `DemoCommandReader` slices the demo's own bytes, and nothing writes through a read-only view; following one would
    /// copy the backing array — the whole FILE if it is a slice of it — and would clone a `MemoryManager`'s handle (a
    /// mapped view). So the view and what it views are shared. *Measured* (2026-10-15, on the old timeline builder): the
    /// builder's state reaches no slice of the file at the half-way snapshot — following or sharing gave the same bytes
    /// on movement-test (103.6 vs 103.7 MB) and f12 (780.4 both) — so this guards a later field, not a present cost.
    /// </remarks>
    internal static bool Immutable(Type type) => ImmutableTypes.GetOrAdd(type, IsImmutable);

    private static readonly ConcurrentDictionary<Type, bool> ImmutableTypes = new();

    private static bool IsImmutable(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
        || typeof(Delegate).IsAssignableFrom(type) || typeof(MemberInfo).IsAssignableFrom(type)
        || type.IsPointer
        || type.IsDefined(typeof(SharedByCopiesAttribute), inherit: false)
        || type == typeof(PropertyBag.Frozen)
        || type == typeof(Schema.DecodedProperties)
        // Its arrays are private and written only by its constructor (B849): every track shares one.
        || type == typeof(InterpolationSchedule)
        || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>))
        || RuntimeComparer.GetOrAdd(type, IsRuntimeComparer);

    /// <summary>
    /// The runtime's own comparers — `StringComparer.Ordinal`, the dictionaries' default string comparers — are
    /// singletons nothing writes, so a copy shares them: a copied dictionary then shares a comparer with a new one, as two
    /// made fresh do, and a seek's digest of a restored host agrees with a straight play's (D283 step 4).
    /// </summary>
    private static readonly ConcurrentDictionary<Type, bool> RuntimeComparer = new();

    private static bool IsRuntimeComparer(Type type) =>
        type.Assembly == typeof(object).Assembly
        && type.GetInterfaces().Any(contract => contract == typeof(System.Collections.IEqualityComparer)
            || contract == typeof(System.Collections.IComparer)
            || (contract.IsGenericType && (contract.GetGenericTypeDefinition() == typeof(IEqualityComparer<>)
                || contract.GetGenericTypeDefinition() == typeof(IComparer<>))));
}
