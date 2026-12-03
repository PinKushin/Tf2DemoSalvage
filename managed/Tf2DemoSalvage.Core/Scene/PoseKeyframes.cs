using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A track's keyframes, stored as the moving half inline and the rest shared with the keyframe before (D217).
/// </summary>
/// <remarks>
/// **Measured before it was built** (`prop-churn`, f12): of 1,492,310 consecutive keyframe pairs, X and Y change on 71%,
/// Z and yaw on 43%, pitch on 23%, roll on 6% — and nothing else on more than 1.3%. A whole <see cref="ScenePose"/> is
/// 336 bytes, so storing one per keyframe held 856 MB of f12's timeline to repeat values that had not changed.
///
/// **What it hands back is the pose it was given, by value.** The shared half is reused only when every value in it is
/// equal — lists element by element — so a list reference can differ from the caller's while its contents cannot.
///
/// **Not itself a list**: its indices are absolute across a trim, so its <see cref="Count"/> counts the dropped keyframes
/// its indexer refuses. The list readers get is <see cref="Held"/>, which keeps the contract.
/// </remarks>
internal sealed class PoseKeyframes
{
    private readonly List<Stored> _stored = [];

    /// <summary>How many keyframes from the front have been dropped by <see cref="DropBefore"/> (D217 step 3).</summary>
    /// <remarks>
    /// **Indices stay absolute**: keyframe <c>n</c> is the same keyframe whether or not earlier ones were dropped, so
    /// <c>AppliedAt(n)</c> and an index a sampler holds mean the same thing in a whole timeline and in a window. An index
    /// below this one throws rather than answering something else.
    /// </remarks>
    public int Dropped { get; private set; }

    /// <summary>The first keyframe's tick ever, kept when it is dropped: a track's birth (<c>Alive</c>, <c>Motion</c>).</summary>
    public int FirstTick => _first.Tick;

    /// <summary>The first keyframe's pose ever, kept when it is dropped: what <c>At</c> answers before any history.</summary>
    public ScenePose FirstPose => Materialise(_first);

    private Stored _first;

    /// <summary>One past the last keyframe's absolute index: every keyframe ever added, dropped ones included.</summary>
    public int Count => Dropped + _stored.Count;

    /// <summary>The keyframes still held, as a list indexed from 0 — what readers outside the track see.</summary>
    public IReadOnlyList<(int Tick, ScenePose Pose)> Held => new HeldKeyframes(this);

    /// <summary>Drops every keyframe before an absolute index; indices and <see cref="FirstTick"/> are unchanged.</summary>
    /// <param name="index">The first keyframe to keep; clamped so the last one is always kept.</param>
    public void DropBefore(int index)
    {
        int drop = Math.Min(index - Dropped, _stored.Count - 1);

        if (drop <= 0)
        {
            return;
        }

        _stored.RemoveRange(0, drop);
        // A copy copies a list's capacity, not its count; this runs before every checkpoint (D217 step 4).
        _stored.TrimIfSparse();
        Dropped += drop;
    }

    /// <summary>A keyframe by absolute index; one below <see cref="Dropped"/> throws.</summary>
    /// <param name="index">The absolute index.</param>
    public (int Tick, ScenePose Pose) this[int index]
    {
        get
        {
            Stored stored = _stored[index - Dropped];

            return (stored.Tick, Materialise(stored));
        }
    }

    private static ScenePose Materialise(Stored stored) =>
        stored.Rest.Pose with
        {
            X = stored.X, Y = stored.Y, Z = stored.Z,
            Pitch = stored.Pitch, Yaw = stored.Yaw, Roll = stored.Roll,
        };

    /// <summary>The tick of one keyframe, without rebuilding its pose.</summary>
    /// <param name="index">Which keyframe.</param>
    /// <returns>Its tick.</returns>
    public int TickAt(int index) => _stored[index - Dropped].Tick;

    /// <summary>Appends a keyframe, sharing the unmoving half with the one before when its values are all equal.</summary>
    /// <param name="tick">The keyframe's tick.</param>
    /// <param name="pose">The pose.</param>
    public void Add(int tick, ScenePose pose)
    {
        ScenePose rest = pose with { X = 0f, Y = 0f, Z = 0f, Pitch = 0f, Yaw = 0f, Roll = 0f };

        Shared shared = _stored.Count > 0 && SameValues(_stored[^1].Rest.Pose, rest)
            ? _stored[^1].Rest
            : new Shared(rest);

        Stored stored = new(tick, pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll, shared);

        if (Count == 0)
        {
            _first = stored;
        }

        _stored.Add(stored);
    }

    /// <summary>Whether two poses hold the same values, comparing every list — the pose parameters, the drawn layers, the
    /// overlay elements, the controllers and the gestures — element by element.</summary>
    /// <param name="left">One pose.</param>
    /// <param name="right">The other.</param>
    /// <returns>True when nothing differs but list identity.</returns>
    /// <remarks>
    /// **Every list the pose carries, or no two poses share** (B876 review 1): a list left out compares by reference in
    /// <see cref="WithoutLists"/>, and each update builds its own, so a layered prop's rest was never shared (D217).
    /// </remarks>
    /// <remarks>
    /// **The float lists by their bits** (B876 review 3, item 11): `float`'s equality calls −0 and +0 equal, so a stated +0
    /// after a −0 was stored as the −0, and a live value merged over it compared against the wrong list.
    /// </remarks>
    /// <remarks>
    /// **And the scalars and the layer records by their bits too** (B876 review 3, second round): the record's own equality
    /// compares a float field with `float.Equals`, the same −0/+0 fault. Every float, double and float-or-double tuple
    /// property of the pose is compared by bits on top of the record's equality, found by reflection once, so a field added
    /// later is covered. **Nested too** (B876 item 8): a property whose type is a record of this assembly, a value tuple, a
    /// nullable or a list is compared member by member by its own compiled comparer (<see cref="Bits{T}"/>), and a type
    /// that carries a float the builder cannot reach throws at the first comparison, so a new one cannot slip by.
    /// </remarks>
    internal static bool SameValues(ScenePose left, ScenePose right) =>
        WithoutLists(left) == WithoutLists(right) && Bits<ScenePose>.Same(left, right);

    /// <summary>Every float a value of <typeparamref name="T"/> carries, however deep, compared by bits; built once per type.</summary>
    internal static class Bits<T>
    {
        public static readonly Func<T, T, bool> Same = Build();

        private static Func<T, T, bool> Build()
        {
            // A float or a double is its own bits — a nullable or a list of them reaches here.
            if (typeof(T) == typeof(float))
            {
                return (Func<T, T, bool>)(object)(Func<float, float, bool>)SameBit;
            }

            if (typeof(T) == typeof(double))
            {
                return (Func<T, T, bool>)(object)(Func<double, double, bool>)SameBit;
            }

            ParameterExpression left = Expression.Parameter(typeof(T), "left");
            ParameterExpression right = Expression.Parameter(typeof(T), "right");
            Expression all = Expression.Constant(true);

            foreach (MemberInfo member in MembersOf(typeof(T)))
            {
                Type type = member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;

                if (ComparerFor(type) is { } same)
                {
                    all = Expression.AndAlso(
                        all,
                        Expression.Call(same, Expression.MakeMemberAccess(left, member), Expression.MakeMemberAccess(right, member)));
                }
            }

            return Expression.Lambda<Func<T, T, bool>>(all, left, right).Compile();
        }
    }

    /// <summary>A value tuple's fields, else the public instance properties without an indexer.</summary>
    private static IEnumerable<MemberInfo> MembersOf(Type type) =>
        IsValueTuple(type)
            ? type.GetFields(BindingFlags.Public | BindingFlags.Instance)
            : type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.GetIndexParameters().Length == 0);

    private static bool IsValueTuple(Type type) =>
        type.IsGenericType && type.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true;

    /// <summary>The bit comparer for a member's type; null for one that carries no float.</summary>
    /// <exception cref="InvalidOperationException">A float-carrying type this builder cannot reach.</exception>
    internal static MethodInfo? ComparerFor(Type type)
    {
        if (type == typeof(float))
        {
            return ((Func<float, float, bool>)SameBit).Method;
        }

        if (type == typeof(double))
        {
            return ((Func<double, double, bool>)SameBit).Method;
        }

        if (!CarriesFloat(type, []))
        {
            return null;
        }

        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return ((Func<int?, int?, bool>)SameNullable).Method.GetGenericMethodDefinition().MakeGenericMethod(inner);
        }

        if (ListElement(type) is { } element)
        {
            return ((Func<IReadOnlyList<int>?, IReadOnlyList<int>?, bool>)SameList).Method.GetGenericMethodDefinition()
                .MakeGenericMethod(element);
        }

        if (IsValueTuple(type) || type.Assembly == typeof(ScenePose).Assembly)
        {
            return ((Func<string?, string?, bool>)SameMembers).Method.GetGenericMethodDefinition().MakeGenericMethod(type);
        }

        throw new InvalidOperationException($"{type} carries a float no bit comparer reaches (B876 item 8).");
    }

    /// <summary>Whether a type holds a float or a double anywhere a comparer would have to look.</summary>
    private static bool CarriesFloat(Type type, HashSet<Type> seen)
    {
        if (type == typeof(float) || type == typeof(double))
        {
            return true;
        }

        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || !seen.Add(type))
        {
            return false;
        }

        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            return CarriesFloat(inner, seen);
        }

        if (ListElement(type) is { } element)
        {
            return CarriesFloat(element, seen);
        }

        if (type.IsArray || (type.IsGenericType && !IsValueTuple(type) && type.Assembly != typeof(ScenePose).Assembly))
        {
            return type.GetGenericArguments().Append(type.GetElementType()).Any(argument => argument is not null && CarriesFloat(argument, seen));
        }

        return (IsValueTuple(type) || type.Assembly == typeof(ScenePose).Assembly) && MembersOf(type)
            .Any(member => CarriesFloat(member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType, seen));
    }

    /// <summary>The element of an <c>IReadOnlyList&lt;E&gt;</c> or an <c>E[]</c>, else null.</summary>
    private static Type? ListElement(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) ? type.GetGenericArguments()[0] : null;
    }

    private static bool SameBit(float left, float right) =>
        BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);

    private static bool SameBit(double left, double right) =>
        BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);

    private static bool SameNullable<TValue>(TValue? left, TValue? right)
        where TValue : struct =>
        left is { } value ? right is { } other && Bits<TValue>.Same(value, other) : right is null;

    /// <summary>A nested value's floats by bits; the record's own equality compares the rest.</summary>
    private static bool SameMembers<TValue>(TValue left, TValue right) =>
        left is null ? right is null : right is not null && Bits<TValue>.Same(left, right);

    /// <summary>Element by element: the element's equality, then its floats by bits.</summary>
    private static bool SameList<TElement>(IReadOnlyList<TElement>? left, IReadOnlyList<TElement>? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (!EqualityComparer<TElement>.Default.Equals(left[index], right[index]) || !Bits<TElement>.Same(left[index], right[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static ScenePose WithoutLists(ScenePose pose) =>
        pose with
        {
            PoseParameters = NoFloats, Layers = NoLayers, LayerElements = NoLayers, BoneControllers = NoFloats, Gestures = null,
        };

    // One instance each, because the record compares lists by reference.
    private static readonly float[] NoFloats = [];

    private static readonly SceneAnimationLayer[] NoLayers = [];

    /// <summary>The held keyframes as a list from 0: Count, the indexer and enumeration agree.</summary>
    private sealed class HeldKeyframes(PoseKeyframes keyframes) : IReadOnlyList<(int Tick, ScenePose Pose)>
    {
        public int Count => keyframes._stored.Count;

        public (int Tick, ScenePose Pose) this[int index] =>
            (uint)index < (uint)Count
                ? keyframes[keyframes.Dropped + index]
                : throw new ArgumentOutOfRangeException(nameof(index), index, $"{Count} keyframes are held.");

        public IEnumerator<(int Tick, ScenePose Pose)> GetEnumerator()
        {
            for (int index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>The half that rarely changes, held once for a run of keyframes.</summary>
    private sealed record Shared(ScenePose Pose);

    private readonly record struct Stored(int Tick, float X, float Y, float Z, float Pitch, float Yaw, float Roll, Shared Rest);
}
