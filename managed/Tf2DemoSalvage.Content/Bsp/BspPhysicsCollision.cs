using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>Where one collision hull lives inside the physics lump.</summary>
/// <param name="Offset">Its first byte, from the start of the lump.</param>
/// <param name="Length">How many bytes it occupies, excluding its own length prefix.</param>
/// <remarks>
/// **An extent rather than the bytes, and it is now the address a reader uses.** A hull is Ipion's
/// `IVPS` compact-ledge format — the same one a model's `.phy` carries — and this recorded where
/// each one sat while nothing here could read them. <see cref="PhysicsHull"/> can, so the extent
/// is what <see cref="MapPhysicsModel.Hulls"/> is decoded from.
/// </remarks>
public readonly record struct PhysicsBrushSolid(int Offset, int Length);

/// <summary>One brush model's baked physics collision.</summary>
/// <param name="ModelIndex">
/// Which brush model this belongs to. **Zero is the world**; the rest are `func_` brush entities,
/// named `*1`, `*2` and so on in the entity lump.
/// </param>
/// <param name="SolidCount">How many hulls the header declares.</param>
/// <param name="Solids">Where each of those hulls sits in the lump.</param>
/// <param name="Text">The KeyValues half, which is plain ASCII and fully readable.</param>
/// <param name="Hulls">
/// **The decoded geometry of each of those hulls, indexed the same way as <paramref name="Solids"/>.**
/// This is the surface a corpse actually lands on — the engine hands the identical bytes to
/// `CreatePolyObjectStatic` (`physics_shared.cpp:602-667`). Empty for a solid whose surface will not
/// read, so a caller collides against nothing rather than branching.
///
/// **In IVP metres, unconverted**, like every other hull this project reads — see
/// <see cref="PhysicsHull"/>.
/// </param>
public sealed record MapPhysicsModel(
    int ModelIndex,
    int SolidCount,
    IReadOnlyList<PhysicsBrushSolid> Solids,
    string Text,
    IReadOnlyList<IReadOnlyList<PhysicsLedge>> Hulls)
{
    /// <summary>Each solid's compact surface as its ledge tree, indexed as <see cref="Hulls"/> — what <c>CreatePolyObjectStatic</c> takes.</summary>
    /// <remarks>Null for a solid whose surface does not read as a tree. In IVP metres, like <see cref="Hulls"/>.</remarks>
    public IReadOnlyList<PhysicsLedgeTree?> Surfaces { get; init; } = [];
}

/// <summary>
/// The map's baked physics collision — <c>LUMP_PHYSCOLLIDE</c> (B58, B369).
/// </summary>
/// <remarks>
/// **This is what a corpse lands on.** A TF2 ragdoll is simulated by the client against the map's
/// own collision, which the compiler bakes into lump 29 (`bspfile.h:310`) and the engine feeds to
/// `CreatePolyObjectStatic` at level load (`physics_shared.cpp:602-667`).
///
/// **The layout is Valve's, taken from the loader rather than guessed** (`bsplib.cpp:1577-1600`):
///
/// <code>
/// // physics data is variable length.  The last physmodel is a NULL pointer
/// // with modelIndex -1, dataSize -1
/// struct dphysmodel_t { int modelIndex; int dataSize; int keydataSize; int solidCount; };
/// </code>
///
/// Each entry is a header, then `dataSize` bytes holding `solidCount` length-prefixed hulls, then
/// `keydataSize` bytes of KeyValues text.
///
/// **It splits exactly the way a model's `.phy` does**, which is the useful part: the hulls are the
/// closed `IVPS` format this project already skips there, and beside them is plain text carrying
/// contents flags and a surface-material table. **One closed format, needed in two places.**
///
/// **Measured over every installed map: 234 of 234 yield at least one model**, which is the control
/// that must hold because every compiled map has a world brush model with collision.
/// </remarks>
public static class BspPhysicsCollision
{
    /// <summary>Bytes of <c>dphysmodel_t</c> — four ints.</summary>
    private const int ModelHeaderSize = 16;

    /// <summary>Bytes of a hull's own length prefix.</summary>
    private const int SolidPrefixSize = 4;

    /// <summary>Reads every brush model's collision out of the lump.</summary>
    /// <param name="lump">The lump's bytes, already decompressed.</param>
    /// <returns>One entry per brush model, in file order; empty when the lump is absent.</returns>
    /// <remarks>
    /// **Every length is checked against the lump before it is used**, because a `.bsp` is a
    /// stranger's file (D32): maps arrive from fastdl, supplied by whoever runs the server and
    /// reviewed by nobody, and this walk is driven entirely by sizes the file itself declares. A
    /// declaration that overruns stops the walk and keeps what was read, rather than throwing —
    /// a truncated map should draw what it has, the way the rest of this reader treats damage.
    ///
    /// **The terminator is tested before the sizes are trusted for anything.** Valve's final entry
    /// carries `modelIndex -1, dataSize -1`, and a reader that missed it would take that entry's
    /// own fields as lengths.
    /// </remarks>
    public static IReadOnlyList<MapPhysicsModel> Read(ReadOnlyMemory<byte> lump)
    {
        ReadOnlySpan<byte> bytes = lump.Span;

        List<MapPhysicsModel> models = [];

        int at = 0;

        while (at + ModelHeaderSize <= bytes.Length)
        {
            int modelIndex = BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
            int dataSize = BinaryPrimitives.ReadInt32LittleEndian(bytes[(at + 4)..]);
            int keydataSize = BinaryPrimitives.ReadInt32LittleEndian(bytes[(at + 8)..]);
            int solidCount = BinaryPrimitives.ReadInt32LittleEndian(bytes[(at + 12)..]);

            at += ModelHeaderSize;

            // **Valve's terminator, and it is currently EQUIVALENT to the bounds guard below.**
            // Sabotage confirmed it: breaking this test reddens nothing, because a terminator
            // declares `dataSize -1` and the `dataSize < 0` check rejects it anyway. No input
            // distinguishes the two — a terminator written with a non-negative `dataSize` would be
            // read as a model by both readings alike.
            //
            // **Kept because it is what the engine tests**, not because it is load-bearing today. It
            // becomes load-bearing the moment the bounds guard is loosened or reordered, and a
            // reader that had only the guard would be relying on an accident of Valve's chosen
            // sentinel value.
            if (modelIndex == -1 && dataSize == -1)
            {
                break;
            }

            if (dataSize < 0 || keydataSize < 0 || solidCount < 0 ||
                (long)at + dataSize + keydataSize > bytes.Length)
            {
                break;
            }

            List<PhysicsBrushSolid> solids = Hulls(bytes, at, dataSize, solidCount);

            List<IReadOnlyList<PhysicsLedge>> ledges = new(solids.Count);
            List<PhysicsLedgeTree?> surfaces = new(solids.Count);

            foreach (PhysicsBrushSolid solid in solids)
            {
                ReadOnlySpan<byte> blob = bytes.Slice(solid.Offset, solid.Length);

                // **A solid vphysics refuses ends the walk before its model** (B404). A map's solids are what
                // `VCollideLoad` takes — Valve's own lump swapper hands them to it (`bsplib.cpp:1681`) — and its loader
                // meets an untagged solid under 0x30 bytes with `Error("Corrupt physics model")`. What came before is
                // kept, as for every other damage here (D32); a NULL collide is not damage, and keeps its slot.
                if (PhysicsHull.Load(blob) == PhysicsSolidLoad.Corrupt)
                {
                    return models;
                }

                ledges.Add(PhysicsHull.Read(blob));
                surfaces.Add(PhysicsHull.Tree(PhysicsHull.Surface(blob)));
            }

            models.Add(new MapPhysicsModel(
                modelIndex,
                solidCount,
                solids,
                Encoding.ASCII.GetString(bytes.Slice(at + dataSize, keydataSize)),
                ledges)
            {
                Surfaces = surfaces,
            });

            at += dataSize + keydataSize;
        }

        return models;
    }

    /// <summary>Finds each length-prefixed hull inside one model's data block.</summary>
    /// <param name="lump">The whole lump.</param>
    /// <param name="at">Where this model's data begins.</param>
    /// <param name="dataSize">How long that data is.</param>
    /// <param name="solidCount">How many hulls the header declares.</param>
    /// <returns>The extents, which may be fewer than declared on a damaged map.</returns>
    /// <remarks>
    /// **The declared count is a bound, not a promise.** Valve's own loop reads `solidCount` sizes
    /// and trusts them; here the running offset is checked against the block as well, so a count
    /// that disagrees with the bytes yields what is actually there.
    /// </remarks>
    private static List<PhysicsBrushSolid> Hulls(
        ReadOnlySpan<byte> lump, int at, int dataSize, int solidCount)
    {
        List<PhysicsBrushSolid> solids = [];

        int end = at + dataSize;
        int cursor = at;

        for (int solid = 0; solid < solidCount; solid++)
        {
            if (cursor + SolidPrefixSize > end)
            {
                break;
            }

            int size = BinaryPrimitives.ReadInt32LittleEndian(lump[cursor..]);

            cursor += SolidPrefixSize;

            // Zero is an extent: the loader refuses a zero-byte solid rather than skipping it (B404).
            if (size < 0 || cursor + size > end)
            {
                break;
            }

            solids.Add(new PhysicsBrushSolid(cursor, size));

            cursor += size;
        }

        return solids;
    }
}

/// <summary>
/// What a brush model's collision text declares — its solids and its surface materials.
/// </summary>
/// <param name="StaticSolids">Each hull's index and its <c>BSPFlags.h</c> contents mask.</param>
/// <param name="Materials">
/// **Keyed by the INDEX a hull references, giving the surface property NAME** — that direction and
/// not the other, which real data settled. `koth_harvest_final` maps both slot 2 and slot 8 to
/// `default`, so a name-keyed table loses one of them; slots are unique and names are not, because
/// the table exists to resolve what a hull stores.
///
/// **This is what says whether a corpse landed on wood or metal**, which decides both the friction
/// it settles with and the impact sound the engine would play.
/// </param>
/// <param name="HasVirtualTerrain">
/// Whether the model carries a <c>virtualterrain</c> block. **An empty block whose presence is the
/// fact** — it has no keys at all, so a reader gathering only key/value pairs loses it.
/// </param>
public sealed record MapSurfaceTable(
    IReadOnlyList<(int Index, int Contents)> StaticSolids,
    IReadOnlyDictionary<int, string> Materials,
    bool HasVirtualTerrain)
{
    /// <summary>Each `fluid` block, the map's water volumes, in the text's order (B1302).</summary>
    public IReadOnlyList<MapFluid> Fluids { get; init; } = [];

    /// <summary>Parses one brush model's collision text.</summary>
    /// <param name="text">The KeyValues half of a <see cref="MapPhysicsModel"/>.</param>
    /// <returns>What it declares.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <remarks>
    /// **A separate parser from a `.phy`'s, because the block names are different.** A model's
    /// `.phy` opens `solid` and `ragdollconstraint`; a map's collision opens `staticsolid`,
    /// `virtualterrain` and `materialtable`. Sharing one reader would mean one of them silently
    /// accepting the other's vocabulary.
    /// </remarks>
    public static MapSurfaceTable Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        List<(int Index, int Contents)> solids = [];
        List<MapFluid> fluids = [];
        MapFluid fluid = MapFluid.Unsaid;
        Dictionary<int, string> materials = [];

        bool virtualTerrain = false;

        string block = string.Empty;

        int index = 0;
        int contents = 0;
        bool hasIndex = false;

        void Close()
        {
            if (hasIndex && block.Equals("staticsolid", StringComparison.OrdinalIgnoreCase))
            {
                solids.Add((index, contents));
            }

            if (block.Equals("fluid", StringComparison.OrdinalIgnoreCase))
            {
                fluids.Add(fluid);
            }

            fluid = MapFluid.Unsaid;
            block = string.Empty;
            index = 0;
            contents = 0;
            hasIndex = false;
        }

        KeyValuesReader.Read(Encoding.ASCII.GetBytes(text), (key, value, depth) =>
        {
            if (value is null)
            {
                Close();

                block = key;

                // **`virtualterrain` carries no keys**, so it is noticed when it OPENS or it is not
                // noticed at all.
                if (key.Equals("virtualterrain", StringComparison.OrdinalIgnoreCase))
                {
                    virtualTerrain = true;
                }

                return true;
            }

            if (depth <= 0)
            {
                return true;
            }

            if (block.Equals("materialtable", StringComparison.OrdinalIgnoreCase))
            {
                // **Slot to name, because a name repeats and a slot does not.** `koth_harvest_final`
                // writes `"default" "2"` and `"default" "8"`; keyed the other way round, the first
                // of those disappears.
                if (int.TryParse(
                    value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slot))
                {
                    materials[slot] = key;
                }
            }
            else if (block.Equals("staticsolid", StringComparison.OrdinalIgnoreCase))
            {
                if (key.Equals("index", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(
                        value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int read))
                {
                    index = read;
                    hasIndex = true;
                }
                else if (key.Equals("contents", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(
                             value,
                             NumberStyles.Integer,
                             CultureInfo.InvariantCulture,
                             out int mask))
                {
                    contents = mask;
                }
            }
            else if (block.Equals("fluid", StringComparison.OrdinalIgnoreCase))
            {
                fluid = fluid.With(key, value);
            }

            return true;
        });

        // **The last block has no successor to close it**, the same trap a `.phy` has.
        Close();

        return new MapSurfaceTable(solids, materials, virtualTerrain) { Fluids = fluids };
    }
}

/// <summary>A `fluid` block: a solid that is water — `fluid_t`, as `ParseFluid` reads it (`vphysics.dll`, `utils/vbsp/ivp.cpp:359-372`; B1302).</summary>
/// <param name="Index">Its solid; −1 unsaid.</param>
/// <param name="SurfaceProp">Its surface property.</param>
/// <param name="Damping">`damping`.</param>
/// <param name="Plane">`surfaceplane`: the way up from it, and how far along that it stands, in Source's inches.</param>
/// <remarks>Its `contents` and its `currentvelocity`, which `vbsp` always writes as zero, are not read.</remarks>
public readonly record struct MapFluid(int Index, string SurfaceProp, float Damping, System.Numerics.Vector4 Plane)
{
    /// <summary>One that says nothing.</summary>
    internal static MapFluid Unsaid { get; } = new(-1, "water", 0f, default);

    /// <summary>It with one more key read.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">Its value.</param>
    /// <returns>It.</returns>
    internal MapFluid With(string key, string value)
    {
        if (key.Equals("surfaceprop", StringComparison.OrdinalIgnoreCase))
        {
            return this with { SurfaceProp = value };
        }

        if (key.Equals("index", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ? this with { Index = index } : this;
        }

        float[] numbers = Array.ConvertAll(
            value.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            static word => float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ? number : 0f);

        if (key.Equals("damping", StringComparison.OrdinalIgnoreCase) && numbers.Length > 0)
        {
            return this with { Damping = numbers[0] };
        }

        return key.Equals("surfaceplane", StringComparison.OrdinalIgnoreCase) && numbers.Length >= 4
            ? this with { Plane = new(numbers[0], numbers[1], numbers[2], numbers[3]) }
            : this;
    }
}
