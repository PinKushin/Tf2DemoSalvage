using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`ObjectType_t` as a demo has it and as TF2 has it now (tf_shareddefs.h:1366-1376, B1299).</summary>
/// <remarks>
/// **Measured** on demos of 2008 to 2010: a teleporter's entrance was 1 and its exit 2, a sentry 3 and a sapper 4, until the build that gave an object a mode
/// (`m_iObjectMode`); since then a teleporter is 1 in two modes, a sentry 2 and a sapper 3. The protocol did not change with it: a demo of June 2010 and one of November
/// have 15 both. So a schema without that mode has the old numbers, in its entities and in its events.
/// </remarks>
public static class ObjectNumbers
{
    /// <summary>Whether a demo has the old numbers.</summary>
    /// <param name="schema">Its schema.</param>
    /// <returns>Whether objects are in it and have no mode.</returns>
    public static bool AreOld(DemoSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return HaveMode(schema) is false;
    }

    /// <summary>Whether a demo's objects have a mode, as those of July 2010 on and of every converted demo (B1297) have; null for a schema without objects.</summary>
    internal static bool? HaveMode(DemoSchema schema) =>
        schema.FindTable("DT_BaseObject")?.Properties.Any(static property => property.Name == "m_iObjectMode");

    /// <summary>An old number as TF2 has it now.</summary>
    /// <param name="old">The number.</param>
    /// <returns>The object and its mode; a number of none, such as a builder's that builds nothing, stays.</returns>
    public static (int Type, int Mode) Now(int old) => old switch
    {
        1 => (SceneBuilding.Teleporter, SceneBuilding.TeleporterEntrance),
        2 => (SceneBuilding.Teleporter, SceneBuilding.TeleporterExit),
        3 => (SceneBuilding.Sentrygun, 0),
        4 => (SceneBuilding.Sapper, 0),
        _ => (old, 0),
    };

    /// <summary>What an event of a demo with old numbers says, with the new one of the object it is about.</summary>
    /// <param name="said">Its values.</param>
    /// <returns>Them; the same ones for an event without `objecttype`.</returns>
    /// <remarks>
    /// `object_destroyed`, `object_removed` and `object_detonated` have that. Those of building, carrying and sapping name it by `object`, and nothing here reads them.
    /// </remarks>
    internal static IReadOnlyDictionary<string, object?> Now(IReadOnlyDictionary<string, object?> said) =>
        said.TryGetValue("objecttype", out object? sent) && sent is IConvertible number
            ? new Dictionary<string, object?>(said) { ["objecttype"] = (short)Now(number.ToInt32(CultureInfo.InvariantCulture)).Type }
            : said;
}
