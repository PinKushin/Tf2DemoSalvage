using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// Where two object graphs first differ, by the rules <see cref="StateCopy.Digest"/> hashes with: what a digest that disagrees cannot say (B1037).
/// </summary>
public static class GraphDifference
{
    /// <summary>The first few places two hosts differ.</summary>
    /// <param name="left">One.</param>
    /// <param name="right">The other.</param>
    /// <returns>Each path with both values, nearest the root first; empty where they agree.</returns>
    public static IReadOnlyList<string> Of(DemoHost left, DemoHost right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        const int Enough = 12;
        HashSet<object> share = left.Shared();
        share.UnionWith(right.Shared());
        List<string> found = [];
        Dictionary<object, object> paired = new(ReferenceEqualityComparer.Instance);
        Queue<(object? Left, object? Right, string Path)> waiting = new([(left, right, "host")]);

        while (found.Count < Enough && waiting.TryDequeue(out (object? Left, object? Right, string Path) next))
        {
            (object? a, object? b, string path) = (left.InPlace(next.Left), right.InPlace(next.Right), next.Path);
            if (a is null || b is null || a.GetType() != b.GetType())
            {
                if (a is not null || b is not null)
                {
                    found.Add($"{path}: {a?.ToString() ?? "null"} | {b?.ToString() ?? "null"}");
                }

                continue;
            }

            Type type = a.GetType();
            // An inline array's one field is its first element alone.
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
                type.IsDefined(typeof(System.Runtime.CompilerServices.InlineArrayAttribute), inherit: false))
            {
                if (!a.Equals(b))
                {
                    found.Add($"{path}: {a} | {b}");
                }

                continue;
            }

            if (share.Contains(a) || StateCopy.Immutable(type))
            {
                continue;
            }

            if (!type.IsValueType)
            {
                if (paired.TryGetValue(a, out object? known))
                {
                    if (!ReferenceEquals(known, b))
                    {
                        found.Add($"{path}: the same {type.Name} as elsewhere on the left, another on the right");
                    }

                    continue;
                }

                paired[a] = b;
            }

            if (a is PropertyBag bag)
            {
                (string, string)[] one = [.. bag.Select(static pair => (pair.Key, pair.Value.ToString() ?? string.Empty))];
                (string, string)[] other = [.. ((PropertyBag)b).Select(static pair => (pair.Key, pair.Value.ToString() ?? string.Empty))];
                found.AddRange(one.Except(other).Take(2).Select(pair => $"{path}[{pair.Item1}]: {pair.Item2} | otherwise"));
                continue;
            }

            if (a is Array array)
            {
                Array against = (Array)b;
                if (array.Length != against.Length)
                {
                    found.Add($"{path}: {array.Length} | {against.Length} long");
                    continue;
                }

                for (int index = 0; index < array.Length && array.Rank == 1; index++)
                {
                    waiting.Enqueue((array.GetValue(index), against.GetValue(index), $"{path}[{index}]"));
                }

                continue;
            }

            for (Type? level = type; level is not null; level = level.BaseType)
            {
#pragma warning disable S3011 // It looks where the digest does, at what each type keeps to itself.
                foreach (FieldInfo field in level.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
#pragma warning restore S3011
                {
                    if (!StateCopy.LeftOut(field) &&
                        (field.Name != "_version" || field.DeclaringType?.Namespace != "System.Collections.Generic"))
                    {
                        waiting.Enqueue((field.GetValue(a), field.GetValue(b), $"{path}.{field.Name.Split('>')[0].TrimStart('<')}"));
                    }
                }
            }
        }

        return found;
    }
}
