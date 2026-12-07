using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// The send properties and the flattened-property lookup the hand-built entity fixtures share, so each fixture states
/// only its schema and its values.
/// </summary>
internal static class SyntheticSendProps
{
    /// <summary>
    /// An unsigned integer, `SPROP_UNSIGNED` (`dt_common.h:42`), as a real demo sends a handle or a flag set.
    /// </summary>
    /// <param name="name">The property's name.</param>
    /// <param name="bits">Its width.</param>
    /// <returns>The property.</returns>
    public static SendProperty UnsignedInt(string name, int bits) =>
        new(SendPropType.Int, name, SendPropDecoder.UnsignedFlag, string.Empty, 0f, 0f, bits, 0);

    /// <summary>A vector over the map's range.</summary>
    /// <param name="name">The property's name.</param>
    /// <param name="bits">Its width per component.</param>
    /// <returns>The property.</returns>
    public static SendProperty Vector(string name, int bits = 32) =>
        new(SendPropType.Vector, name, 0, string.Empty, -16384f, 16384f, bits, 0);

    /// <summary>A reference to another table.</summary>
    /// <param name="name">The property's name.</param>
    /// <param name="referenced">The table it names.</param>
    /// <returns>The property.</returns>
    public static SendProperty Table(string name, string referenced) =>
        new(SendPropType.DataTable, name, 0, referenced, 0f, 0f, 0, 0);

    /// <summary>A value placed at its flattened index, found by name.</summary>
    /// <param name="flat">The class's flattened properties.</param>
    /// <param name="name">The property's name.</param>
    /// <param name="value">The value.</param>
    /// <returns>The decoded property.</returns>
    /// <exception cref="InvalidOperationException">No flattened property has that name.</exception>
    public static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal))
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"no flattened property named '{name}'");
    }
}
