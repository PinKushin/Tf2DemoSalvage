using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Core.Scene;

/// <content>
/// A copy that keeps only what changed since an earlier one (B1064). Above Valve, as the snapshots are.
/// </content>
/// <remarks>
/// **Every object is judged by itself.** One whose own fields are as the earlier copy has them is not copied again: the earlier copy's stands for it,
/// and what is behind it is gone through all the same, for what changed there. What did change is copied, and noted beside the object of the earlier copy
/// that it stands in for (<see cref="Changes"/>). A copy made from such a snapshot looks there first at each object it meets, so an object that names a
/// clock is shared by every snapshot though each has the clock at another time.
///
/// *Tried before* (`Reuse`, D217 step 3): an object was reused only when all it reaches was unchanged too. In a physics environment everything reaches the
/// clock, so nothing was.
/// </remarks>
internal static partial class StateCopy
{
    /// <summary>What a snapshot has of its own for objects of the whole one it was taken against, by those objects.</summary>
    internal sealed class Changes
    {
        /// <summary>The whole snapshot's object, and this one's in its place.</summary>
        public Dictionary<object, object> Instead { get; } = new(ReferenceEqualityComparer.Instance);

        /// <summary>What this snapshot has for something its objects name.</summary>
        /// <param name="named">What is named.</param>
        /// <returns>It, or what stands in its place.</returns>
        public object? Now(object? named) => named is not null && Instead.TryGetValue(named, out object? instead) ? instead : named;
    }

    /// <summary>A live graph's last whole copy: each object that was copied, and its copy.</summary>
    internal sealed class Whole
    {
        /// <summary>The live object, and the copy's.</summary>
        public required Dictionary<object, object> Copies { get; init; }

        /// <summary>How many objects the first snapshot against it had of its own: what changes from one to the next whatever they are taken against.</summary>
        private int _first = -1;

        /// <summary>How many more than that the later ones had, together.</summary>
        private long _spent;

        /// <summary>
        /// Whether the next should be whole: once the snapshots against this one have cost, for its age, as many objects as a new one would, or at once when one
        /// has half as many of its own, as after a round starts again. *A judgement*: a first one large for its age but under half is taken for what always changes.
        /// </summary>
        /// <param name="own">How many the last had of its own.</param>
        public bool WornBy(int own)
        {
            _first = _first < 0 ? own : _first;
            _spent += Math.Max(0, own - _first);
            return own > Copies.Count / 2 || _spent > Copies.Count;
        }
    }

    /// <summary>Copies a graph against its last whole copy.</summary>
    /// <typeparam name="T">The root's type.</typeparam>
    /// <param name="source">The root.</param>
    /// <param name="share">Instances handed over as they are rather than copied.</param>
    /// <param name="last">The last whole copy, or null for none, when this is one. Null after for a next that should be (<see cref="Whole.WornBy"/>).</param>
    /// <param name="changes">What the copy has in place of the last whole one's; null for a whole copy.</param>
    /// <returns>The copy, which is never written, only copied by <see cref="Resume"/>.</returns>
    public static T Since<T>(T source, IReadOnlySet<object> share, ref Whole? last, out Changes? changes)
        where T : class
    {
        Dictionary<object, object> copies = _scratch ?? new(ReferenceEqualityComparer.Instance);
        _scratch = null;
        int capacity = copies.Capacity;
        changes = last is null ? null : new Changes();
        Reuse reuse = new(share, prior: null, created: null) { Freeze = true, Root = source, Last = last, Into = changes };

        T copy = (T)CopyWhole(source, share, copies, reuse);
        MapGrowth = 2L * (copies.Capacity - capacity) * 28;

        if (last is null)
        {
            last = new Whole { Copies = copies };
        }
        else
        {
            if (last.WornBy(reuse.Own))
            {
                last = null;
            }

            copies.Clear();
            _scratch = copies;
        }

        return copy;
    }

    /// <summary>A whole, live copy of a snapshot <see cref="Since"/> made.</summary>
    /// <typeparam name="T">The root's type.</typeparam>
    /// <param name="snapshot">Its root.</param>
    /// <param name="share">Instances handed over as they are rather than copied.</param>
    /// <param name="changes">What it has in place of the whole one's; null for a whole one.</param>
    /// <returns>The copy.</returns>
    public static T Resume<T>(T snapshot, IReadOnlySet<object> share, Changes? changes)
        where T : class
    {
        Dictionary<object, object> copies = _scratch ?? new(ReferenceEqualityComparer.Instance);
        _scratch = null;

        try
        {
            return (T)CopyWhole(snapshot, share, copies, new Reuse(share, prior: null, created: null) { From = changes });
        }
        finally
        {
            copies.Clear();
            _scratch = copies;
        }
    }

    /// <summary>What goes through a type's references without writing any: for an object another copy's stands for.</summary>
    private static Action<object, Walk> VisitOf(Type type) => Visits.GetOrAdd(type, static type =>
    {
        if (type.GetElementType() is { } element)
        {
            return element.IsValueType ? Over(nameof(VisitElements), element) : VisitReferences;
        }

        return type.IsValueType ? Over(nameof(VisitBox), type) : Emit<Action<object, Walk>>(type, typeof(object), writes: false);
    });

    private static readonly ConcurrentDictionary<Type, Action<object, Walk>> Visits = new();

    private static void VisitReferences(object array, Walk walk)
    {
        foreach (object? item in (object?[])array)
        {
            walk.StandIn(item);
        }
    }

    private static void VisitElements<T>(object array, Walk walk)
    {
        foreach (ref T element in ((T[])array).AsSpan())
        {
            StructPlan<T>.GoThrough(ref element, walk);
        }
    }

    private static void VisitBox<T>(object box, Walk walk)
        where T : struct => StructPlan<T>.GoThrough(ref Unsafe.Unbox<T>(box), walk);

    private static void VisitStruct<T>(ref T value, Walk walk) => StructPlan<T>.GoThrough(ref value, walk);

    private delegate bool StructSame<T>(ref T live, ref T kept, Dictionary<object, object> copies);

    private static class SameStructPlan<T>
    {
        public static readonly StructSame<T> AreSame = EmitSame<StructSame<T>>(typeof(T), typeof(T).MakeByRefType());
    }

    /// <summary>Whether a live object is, itself, as its copy was made: every field bit for bit, and each reference to the live object whose copy the copy's names.</summary>
    private static bool IsAsKept(object live, object kept, Dictionary<object, object> copies) =>
        Sames.GetOrAdd(live.GetType(), static type =>
        {
            if (type.GetElementType() is { } element)
            {
                return element.IsValueType ? Compares(nameof(SameElements), element) : SameReferences;
            }

            return EmitSame<Func<object, object, Dictionary<object, object>, bool>>(type, typeof(object));
        })(live, kept, copies);

    private static readonly ConcurrentDictionary<Type, Func<object, object, Dictionary<object, object>, bool>> Sames = new();

#pragma warning disable S3011 // As the copy, it reads what each type keeps to itself.
    private static Func<object, object, Dictionary<object, object>, bool> Compares(string how, Type of) =>
        typeof(StateCopy).GetMethod(how, BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(of)
            .CreateDelegate<Func<object, object, Dictionary<object, object>, bool>>();
#pragma warning restore S3011

    private static bool SameReferences(object live, object kept, Dictionary<object, object> copies)
    {
        (object?[] now, object?[] then) = ((object?[])live, (object?[])kept);
        for (int index = 0; index < now.Length; index++)
        {
            if (!SameReference(now[index], then[index], copies))
            {
                return false;
            }
        }

        return now.Length == then.Length;
    }

    private static bool SameElements<T>(object live, object kept, Dictionary<object, object> copies)
    {
        // One of more dimensions is copied each time: none is in the host.
        if (live is not T[] now || kept is not T[] then)
        {
            return false;
        }

        if (!HasReferences(typeof(T)))
        {
            return Bits(ref MemoryMarshal.GetArrayDataReference(now), now.Length)
                .SequenceEqual(Bits(ref MemoryMarshal.GetArrayDataReference(then), then.Length));
        }

        for (int index = 0; index < now.Length; index++)
        {
            if (!SameStructPlan<T>.AreSame(ref now[index], ref then[index], copies))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A value without references as its bytes. Padding is among them: one that differs there alone is copied, and nothing is lost.</summary>
    private static ReadOnlySpan<byte> Bits<T>(ref T first, int count) =>
        MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref first), checked(count * Unsafe.SizeOf<T>()));

    /// <summary>Whether a struct is an `[InlineArray]`, whose one field is only the first of its elements.</summary>
    private static bool IsInline(Type type) => type.IsValueType && type.IsDefined(typeof(InlineArrayAttribute), inherit: false);

    /// <summary>A boxed `[InlineArray]`'s every element, as bytes. One of references is refused: its fields would show the first alone.</summary>
    private static byte[] InlineBytes(object box) => InlineReads.GetOrAdd(box.GetType(), static type =>
        HasReferences(type)
            ? throw new NotSupportedException($"{type} is an inline array of references; StateCopy cannot follow it.")
#pragma warning disable S3011 // Its own method.
            : typeof(StateCopy).GetMethod(nameof(BoxBytes), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(type)
                .CreateDelegate<Func<object, byte[]>>())(box);
#pragma warning restore S3011

    private static readonly ConcurrentDictionary<Type, Func<object, byte[]>> InlineReads = new();

    private static byte[] BoxBytes<T>(object box)
        where T : struct => Bits(ref Unsafe.Unbox<T>(box), 1).ToArray();

    private static bool SameBits<T>(ref T live, ref T kept) => Bits(ref live, 1).SequenceEqual(Bits(ref kept, 1));

    private static bool SameStruct<T>(ref T live, ref T kept, Dictionary<object, object> copies) => SameStructPlan<T>.AreSame(ref live, ref kept, copies);

    [SuppressMessage("Major Code Smell", "S1067", Justification = "One question, asked of a delegate.")]
    private static bool SameReference(object? live, object? kept, Dictionary<object, object> copies)
    {
        if (ReferenceEquals(live, kept))
        {
            return true;
        }

        if (live is null || kept is null)
        {
            return false;
        }

        // A delegate is made anew for the copy's own target (`Rebound`), so it is known by that and its method.
        return live is Delegate told
            ? kept is Delegate was && told.GetType() == was.GetType() && told.HasSingleTarget && was.HasSingleTarget && told.Method == was.Method &&
                told.Target is { } target && copies.TryGetValue(target, out object? its) && ReferenceEquals(its, was.Target)
            : copies.TryGetValue(live, out object? copy) && ReferenceEquals(copy, kept);
    }

    /// <summary>Writes the code that asks of one type, its bases' fields too, whether two of it are the same (<see cref="IsAsKept"/>).</summary>
    /// <typeparam name="TAsk">The delegate.</typeparam>
    /// <param name="type">The type.</param>
    /// <param name="handed">What the code is handed them as: objects, or structs by reference.</param>
    private static TAsk EmitSame<TAsk>(Type type, Type handed)
        where TAsk : Delegate
    {
        DynamicMethod code = new($"Same {type}", typeof(bool), [handed, handed, typeof(Dictionary<object, object>)], typeof(StateCopy).Module, skipVisibility: true);
        ILGenerator write = code.GetILGenerator();
        Label differs = write.DefineLabel();

        for (Type? level = type; level is not null; level = level.BaseType)
        {
            foreach (FieldInfo field in Fields(level))
            {
                RefusePointer(level, field);
                bool follows = HasReferences(field.FieldType);
                OpCode load = field.FieldType.IsValueType ? OpCodes.Ldflda : OpCodes.Ldfld;
                write.Emit(OpCodes.Ldarg_0);
                write.Emit(load, field);
                write.Emit(OpCodes.Ldarg_1);
                write.Emit(load, field);

                if (follows)
                {
                    write.Emit(OpCodes.Ldarg_2);
                }

                write.Emit(OpCodes.Call, Asks(field.FieldType, follows));
                write.Emit(OpCodes.Brfalse, differs);
            }
        }

        write.Emit(OpCodes.Ldc_I4_1);
        write.Emit(OpCodes.Ret);
        write.MarkLabel(differs);
        write.Emit(OpCodes.Ldc_I4_0);
        write.Emit(OpCodes.Ret);
        return code.CreateDelegate<TAsk>();
    }

#pragma warning disable S3011 // Its own methods.
    private static MethodInfo Asks(Type of, bool follows)
    {
        if (!of.IsValueType)
        {
            return typeof(StateCopy).GetMethod(nameof(SameReference), BindingFlags.Static | BindingFlags.NonPublic)!;
        }

        return typeof(StateCopy).GetMethod(follows ? nameof(SameStruct) : nameof(SameBits), BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(of);
    }
#pragma warning restore S3011

    // Not an object, so `StandIn` cannot be handed it, and what it points at would be shared without a word.
    private static void RefusePointer(Type level, FieldInfo field)
    {
        if (field.FieldType.IsPointer || field.FieldType.IsFunctionPointer)
        {
            throw new NotSupportedException($"{level}.{field.Name} is a pointer; StateCopy cannot copy it.");
        }
    }
}
