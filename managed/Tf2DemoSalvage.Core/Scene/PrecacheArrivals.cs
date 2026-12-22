using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One precache entry a table callback fired on, as the engine's would have (D283 group D).</summary>
/// <param name="Table">The table's name.</param>
/// <param name="Index">The entry's index in the table.</param>
/// <param name="Name">The entry's string: a model, sound, decal, particle system or material name.</param>
/// <param name="Preload">
/// Whether its user data carries <c>RES_PRELOAD</c> (flag 2), which <c>SetModel</c> (engine.dll x64 <c>0x1800a3d10</c>)
/// and <c>SetSound</c> (<c>0x1800a4290</c>) read as "load now". Only those two tables read it; false for the rest.
/// </param>
/// <param name="Tick">The tick the message carrying it was read at.</param>
/// <param name="Signon">
/// Whether it arrived in a signon command, while the level loads: the engine's preload then is the level load's
/// (<c>SetModel</c> inside the signon read), and a later arrival loads in the frame that reads it.
/// </param>
[SharedByCopies]
public sealed record PrecacheArrival(string Table, int Index, string Name, bool Preload, int Tick, bool Signon = false);

/// <summary>
/// The precache string tables as the client holds them, and which entries each read fires a callback on (finding 118,
/// "Group D, precache").
/// </summary>
/// <remarks>
/// <c>DataChanged</c> (<c>0x1801e6810</c>) fires inside the message read, with no queue: <c>AddString</c>
/// (<c>0x1801e61a0</c>) for a new string or an existing one whose user data changed, and <c>SetStringUserData</c>
/// (<c>0x1801e8dd0</c>) when the data changed. The engine installs one callback per precache table
/// (<c>CClientState::InstallStringTableCallback</c>, <c>0x1800a3270</c>), each with its own index guard; the client DLL
/// installs <c>Materials</c> and <c>ParticleEffectNames</c> (<c>cdll_client_int.cpp:1900-1926</c>, callbacks at
/// <c>:1843-1859</c>) with none. Both match a table's name without regard to case, and an arrival carries the installed name. Any other
/// table fires nothing here. A create, and the <c>dem_stringtables</c> block read as one, starts its table empty
/// (<c>DeleteAllStrings</c>, <c>0x1801e6880</c>), so every entry it carries is new.
/// </remarks>
public sealed class PrecacheArrivals
{
    // The data read-only, so a snapshot shares it (`StateCopy`, B968): a changed entry takes new bytes, never these again.
    private readonly Dictionary<string, Dictionary<int, (string Name, ReadOnlyMemory<byte> Data)>> _tables = new(StringComparer.Ordinal);

    /// <summary>Every table with a callback, by the name it is installed under.</summary>
    private static readonly string[] CallbackTables =
    [
        ModelPrecache.TableName, SoundNames.TableName, GenericTableName, DecalTableName, ModelPrecache.DynamicTableName,
        ParticleTableName, MaterialsTableName,
    ];

    /// <summary>
    /// The installed name a table's callback answers to, compared without regard to case as the engine's
    /// <c>Q_stricmp</c> (<c>InstallStringTableCallback</c>, <c>0x1800a3270</c>) and the client's <c>Q_strcasecmp</c>
    /// (<c>cdll_client_int.cpp:1900-1926</c>) compare it; null for a table with no callback.
    /// </summary>
    /// <param name="table">The table's name as the demo sent it.</param>
    /// <returns>The installed name.</returns>
    private static string? Installed(string table) =>
        Array.Find(CallbackTables, name => string.Equals(name, table, StringComparison.OrdinalIgnoreCase));

    /// <summary>The lowest index a table's callback acts on.</summary>
    /// <param name="table">The table's installed name.</param>
    /// <returns>The guard.</returns>
    private static int FirstIndex(string table) => table switch
    {
        ModelPrecache.TableName => 2,
        SoundNames.TableName or GenericTableName => 1,
        _ => 0,
    };

    /// <summary>The generic precache table's name.</summary>
    public const string GenericTableName = "genericprecache";

    /// <summary>The decal precache table's name.</summary>
    public const string DecalTableName = "decalprecache";

    /// <summary>The particle system names table's name.</summary>
    public const string ParticleTableName = "ParticleEffectNames";

    /// <summary>The materials table's name.</summary>
    public const string MaterialsTableName = "Materials";

    /// <summary>Whether a command's table reads are the level load's: a signon's, or the <c>dem_stringtables</c> block's.</summary>
    /// <param name="type">The command carrying the read.</param>
    /// <returns>True for a read the engine makes while the level loads.</returns>
    /// <remarks>
    /// The block is the tables as they stood when recording began, written into the signon section: f12 (2026) carries it
    /// between the signon commands at signon states 3 and 4, and a 2011 POV right after <c>dem_synctick</c> at tick 0, before
    /// any packet. Either way <c>ReadStringTables</c> (<c>0x1801e86a0</c>) fires <c>SetModel</c> before the first frame draws.
    /// </remarks>
    public static bool AtLevelLoad(DemoCommandType type) => type is DemoCommandType.Signon or DemoCommandType.StringTables;

    /// <summary>Reads one message's entries into a table and returns those its callback fires on, in the order read.</summary>
    /// <param name="table">The table's name.</param>
    /// <param name="entries">The message's entries.</param>
    /// <param name="replace">True for a create or a <c>dem_stringtables</c> block, which start the table empty.</param>
    /// <param name="tick">The tick the message is read at.</param>
    /// <param name="signon">Whether the message is a signon command's, read while the level loads.</param>
    /// <returns>The arrivals; empty for a table with no callback.</returns>
    public IReadOnlyList<PrecacheArrival> Read(
        string table, IReadOnlyList<StringTableEntry> entries, bool replace, int tick, bool signon = false)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(entries);

        if (Installed(table) is not { } installed)
        {
            return [];
        }

        table = installed;
        int first = FirstIndex(table);
        if (!_tables.TryGetValue(table, out Dictionary<int, (string Name, ReadOnlyMemory<byte> Data)>? held))
        {
            held = [];
            _tables[table] = held;
        }

        if (replace)
        {
            held.Clear();
        }

        bool readsPreload = table is ModelPrecache.TableName or SoundNames.TableName;
        List<PrecacheArrival> arrived = [];
        foreach (StringTableEntry entry in entries)
        {
            // `ParseUpdate` (0x1801e7b60): an existing index runs `SetStringUserData` alone, which drops the string sent and
            // fires only when the data changed (`SetUserData`, 0x1801ea350, no data counting as a change from some); a new
            // index runs `AddString`.
            bool known = held.TryGetValue(entry.Index, out (string Name, ReadOnlyMemory<byte> Data) was);
            if ((known ? was.Name : entry.Text) is not { } name)
            {
                continue;
            }

            byte[] data = [.. entry.UserData];
            if (known && was.Data.Span.SequenceEqual(data))
            {
                continue;
            }

            held[entry.Index] = (name, data);
            if (entry.Index >= first)
            {
                arrived.Add(new PrecacheArrival(table, entry.Index, name, readsPreload && data.Length > 0 && (data[0] & 2) != 0, tick, signon));
            }
        }

        return arrived;
    }
}
