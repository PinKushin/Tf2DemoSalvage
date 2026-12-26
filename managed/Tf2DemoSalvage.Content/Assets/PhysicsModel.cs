using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One rigid body of a model's collision definition, as its <c>.phy</c> declares it.</summary>
/// <param name="Index">Its position in the solid list, which the constraints refer to it by.</param>
/// <param name="Name">The BONE it is attached to — the field that maps the graph onto a skeleton.</param>
/// <param name="Parent">The parent bone the exporter recorded, empty for most.</param>
/// <param name="SurfaceProperty">Its material, e.g. <c>flesh</c>, which decides sounds and friction.</param>
/// <param name="Mass">Its mass in kilograms.</param>
/// <param name="Inertia">Valve's inertia SCALE, not a tensor — see the remarks on the type.</param>
/// <param name="Damping">Linear damping.</param>
/// <param name="RotationDamping">Angular damping.</param>
/// <param name="Volume">The hull's volume, which is not a shape but is not nothing.</param>
/// <param name="DragCoefficient">Air drag, defaulted by the engine when the file omits it.</param>
public readonly record struct PhysicsSolid(
    int Index,
    string Name,
    string Parent,
    string SurfaceProperty,
    float Mass,
    float Inertia,
    float Damping,
    float RotationDamping,
    float Volume,
    float DragCoefficient);

/// <summary>One piece a model breaks into — a <c>break</c> block of the <c>.phy</c> text (B371).</summary>
/// <param name="Model">
/// The gib's model, as the file writes it: no <c>models/</c> prefix and no <c>.mdl</c> suffix, with
/// backslashes. <see cref="PhysicsModel.GibPath"/> turns it into a path this project can open.
/// </param>
/// <param name="Health">
/// What the piece must take before it breaks further. **Zero on every TF2 player gib**, measured —
/// a gib that cannot be broken again.
/// </param>
/// <param name="FadeTime">
/// Seconds before the piece fades out. Ten on every TF2 player gib, measured, against
/// <c>cl_ragdoll_fade_time</c>'s fifteen for the body — so gibs leave BEFORE a corpse would.
/// </param>
/// <remarks>
/// **This is where gibs are declared, and it is not the model's own KeyValues** — a distinction
/// that cost a wrong entry in `docs/RISKS.md` before it was measured. `BuildGibList` is
/// `BreakModelList` is <c>BuildPropList( "break", … )</c>, and that reads
/// <c>modelinfo->GetVCollide( modelindex )->pKeyValues</c> (`props_shared.cpp:634-657`, `:660`,
/// `:1282`) — the `.phy`'s text section, which this reader was already walking and skipping.
/// </remarks>
public readonly record struct PhysicsBreakPiece(string Model, float Health, float FadeTime)
{
    /// <summary><c>velocity</c>: the piece's own throw in the model's space, zero where it takes its maker's.</summary>
    public (float X, float Y, float Z) Velocity { get; init; }

    /// <summary><c>offset</c>: where it starts from its maker's place, in the model's space.</summary>
    public (float X, float Y, float Z) Offset { get; init; }

    /// <summary><c>burst</c>: how fast it leaves its maker's place, over what it takes from it; null for its maker's own word.</summary>
    public float? Burst { get; init; }

    /// <summary><c>fademindist</c> and <c>fademaxdist</c>: a distance to fade over of its own, over its maker's.</summary>
    public (float Min, float Max) FadeDistances { get; init; }

    /// <summary><c>multiplayer_break</c> of <c>server</c>: no client makes it.</summary>
    public bool ServersOwn { get; init; }
}

/// <summary>One ragdoll joint, limiting how two solids may turn relative to each other.</summary>
/// <param name="Parent">The solid index this joint hangs from.</param>
/// <param name="Child">The solid index it moves.</param>
/// <param name="X">Limits about the first axis.</param>
/// <param name="Y">Limits about the second.</param>
/// <param name="Z">Limits about the third.</param>
public readonly record struct RagdollConstraint(
    int Parent,
    int Child,
    ConstraintAxis X,
    ConstraintAxis Y,
    ConstraintAxis Z);

/// <summary>One axis of a ragdoll joint.</summary>
/// <param name="Minimum">Least rotation, in degrees; negative.</param>
/// <param name="Maximum">Greatest rotation, in degrees.</param>
/// <param name="Friction">
/// Resistance to turning. **This is Valve's <c>torque</c>**, which
/// <c>constraint_axislimit_t::SetAxisFriction( rmin, rmax, friction )</c> assigns straight into the
/// torque field with the angular velocity left at zero (<c>constraints.h:68-74</c>) — a torque that
/// opposes motion is friction, and the file spells it that way.
/// </param>
public readonly record struct ConstraintAxis(float Minimum, float Maximum, float Friction);

/// <summary>Two of a ragdoll's own solids that are allowed to collide with each other.</summary>
/// <param name="First">One solid index.</param>
/// <param name="Second">The other.</param>
public readonly record struct PhysicsCollisionPair(int First, int Second);

/// <summary>
/// A <c>.phy</c>'s <c>collisionrules</c> block — which of a ragdoll's bodies may touch (B58).
/// </summary>
/// <param name="SelfCollisions">
/// Whether the ragdoll's own parts collide at all. **True unless the file says otherwise, and the
/// key's VALUE is never read**: `CRagdollCollisionRules` starts it true in its constructor and any
/// `selfcollisions` key sets it false, the value reaching only an `Assert( atoi(pValue) == 0 )`
/// that a release build compiles away (`ragdoll_shared.cpp:82-87`).
/// </param>
/// <param name="Pairs">
/// The pairs the file enables, in file order. **Only those declared while
/// <paramref name="SelfCollisions"/> was still true**, because the engine's handler is a stream and
/// tests the flag as each pair arrives.
/// </param>
/// <remarks>
/// **Absent is not the same as empty**, and the caller has to branch on which it got. With no block
/// at all `RagdollSetupCollisions` builds Valve's own fallback — *"these are the default rules -
/// each piece collides with everything except immediate parent/constrained object"*
/// (`ragdoll_shared.cpp:348-369`) — so treating a missing block as an empty rule set selects
/// "nothing collides", the opposite of what the engine does.
///
/// **That fallback is also what proves the underlying set starts EMPTY.** It enables every pair
/// explicitly before disabling the parent ones, which would be pointless if an untouched set already
/// collided with everything.
/// </remarks>
public sealed record PhysicsCollisionRules(
    bool SelfCollisions, IReadOnlyList<PhysicsCollisionPair> Pairs);

/// <summary>
/// A model's <c>.phy</c>: its rigid bodies and the joints between them (B58).
/// </summary>
/// <remarks>
/// **A `.phy` is two halves and only one of them is closed.** The file opens with `phyheader_t` —
/// four ints, sixteen bytes —
///
/// <code>
/// typedef struct phyheader_s
/// {
///     DECLARE_BYTESWAP_DATADESC();
///     int    size;
///     int    id;
///     int    solidCount;
///     int32  checkSum;   // checksum of source .mdl file
/// } phyheader_t;
/// </code>
///
/// `phyfile.h:14-21` — then `solidCount` collision hulls in Havok's `IVPS` format, which is closed,
/// and then **a plain-text KeyValues block carrying everything else**. This type reads the header
/// and that text; the hulls are skipped over, and the reasons that is not fatal are recorded in
/// B58. Masses, inertias, damping, per-axis joint limits, joint friction, surface properties and —
/// crucially — the solid-to-BONE mapping are all in the text.
///
/// **The engine reads the same two block names this does**, dispatching on them by name:
///
/// <code>
/// if ( !strcmpi( pBlock, "solid" ) )                  { … ParseSolid( &amp;solid, &amp;g_SolidSetup ); … }
/// else if ( !strcmpi( pBlock, "ragdollconstraint" ) ) { … ParseRagdollConstraint( &amp;constraint, NULL ); … }
/// </code>
///
/// `ragdoll_shared.cpp:283-293`. Read-from-source. `collisionrules` is the third block Valve handles
/// and is not read here; it turns collision between specific pairs off, which needs a collision
/// system to mean anything.
///
/// **`"name"` is the load-bearing field**, because the constraints refer to solids by INDEX and an
/// index without a bone name is a number about an unknown ordering.
///
/// **Every class model carries a complete definition, and always a tree** — one fewer constraint
/// than solids: demo and pyro 15/14, heavy 16/15, scout and sniper 17/16, engineer 18/17, medic
/// 24/23.
/// </remarks>
public sealed class PhysicsModel
{
    /// <summary>The solids, in the order the file declares them.</summary>
    public IReadOnlyList<PhysicsSolid> Solids { get; }

    /// <summary>The joints between them, empty for a model that is not a ragdoll.</summary>
    public IReadOnlyList<RagdollConstraint> Constraints { get; }

    /// <summary>The header's <c>solidCount</c> — how many HULLS the binary section holds.</summary>
    /// <remarks>
    /// **Read separately from <see cref="Solids"/> and compared against it deliberately.** The
    /// header counts hulls in the closed binary section; the text counts `solid` blocks. They are
    /// the same number in every file measured, and a disagreement would mean this reader had found
    /// the text at the wrong offset — which is exactly the failure that produces a plausible,
    /// wrong answer rather than an error.
    /// </remarks>
    public int DeclaredSolidCount { get; }

    /// <summary>The source <c>.mdl</c>'s checksum, which ties this file to that model.</summary>
    public int Checksum { get; }

    /// <summary>Each solid's collision hull, in file order — empty for a model built by hand.</summary>
    /// <remarks>
    /// **The binary section this reader used to skip entirely** (B58). See <see cref="PhysicsHull"/>
    /// for the format and the evidence; what matters here is that a hull is indexed by the SAME
    /// position as its <see cref="PhysicsSolid"/>, because the text block and the binary blob are
    /// two halves of one solid and nothing in the file cross-references them.
    ///
    /// **Empty rather than null when the section will not read**, so a caller collides against
    /// nothing instead of branching — which is also what happens for a `MOPP` surface.
    /// </remarks>
    public IReadOnlyList<IReadOnlyList<PhysicsLedge>> Hulls { get; }

    /// <summary>Each solid's mass center and rotation inertia, in file order — empty for a model built by hand.</summary>
    /// <remarks>
    /// **Indexed like <see cref="Hulls"/>, and read from the same blob** (B403): the compact surface that holds
    /// a solid's ledges leads with these six floats, which the engine's surface manager hands to the object
    /// initializer. Null for a solid whose surface will not read, where <see cref="Hulls"/> is empty.
    /// </remarks>
    public IReadOnlyList<PhysicsMassProperties?> MassProperties { get; }

    /// <summary>The <c>collisionrules</c> block, or null when the file declares none.</summary>
    /// <remarks>
    /// **Null and empty mean opposite things here** — see <see cref="PhysicsCollisionRules"/>. A
    /// model with no block gets Valve's default rules, which collide everything except each
    /// parent/child pair; a model with an empty block has asked for nothing to collide.
    ///
    /// **Measured over every `.phy` in `tf2_misc_dir.vpk`: 36 of the 37 models that carry ragdoll
    /// joints declare this block**, the exception being a hinged door. So for every corpse TF2
    /// draws, this is not null.
    /// </remarks>
    public PhysicsCollisionRules? CollisionRules { get; }

    /// <summary>A physics model assembled from parts rather than read from a file.</summary>
    /// <param name="solids">The rigid bodies, in the order a <c>.phy</c> would declare them.</param>
    /// <param name="constraints">The joints between them.</param>
    /// <param name="declaredSolidCount">What the header would claim; the solid count for a synthetic one.</param>
    /// <param name="checksum">The <c>.mdl</c> checksum this belongs to, or zero.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **So a ragdoll can be built without a file** (D38). A hand-built two-solid body has ground
    /// truth — the test chose the masses and the bind positions — where a real `.phy` can only be
    /// compared against a second reading of itself, and writing a whole Havok section to exercise
    /// the joint arithmetic would test the reader rather than the ragdoll.
    ///
    /// **The reader is not routed through it**, so this cannot become a second parsing path that
    /// disagrees with <see cref="Read"/>.
    /// </remarks>
    public static PhysicsModel From(
        IReadOnlyList<PhysicsSolid> solids,
        IReadOnlyList<RagdollConstraint> constraints,
        int declaredSolidCount,
        int checksum) =>
        From(solids, constraints, declaredSolidCount, checksum, null);

    /// <summary>A physics model assembled from parts, with collision rules.</summary>
    /// <param name="solids">The rigid bodies, in the order a <c>.phy</c> would declare them.</param>
    /// <param name="constraints">The joints between them.</param>
    /// <param name="declaredSolidCount">What the header would claim.</param>
    /// <param name="checksum">The <c>.mdl</c> checksum this belongs to, or zero.</param>
    /// <param name="collisionRules">The rules, or null for a model that declares none.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PhysicsModel From(
        IReadOnlyList<PhysicsSolid> solids,
        IReadOnlyList<RagdollConstraint> constraints,
        int declaredSolidCount,
        int checksum,
        PhysicsCollisionRules? collisionRules) =>
        From(solids, constraints, declaredSolidCount, checksum, collisionRules, null);

    /// <summary>A physics model assembled from parts, with collision rules and hulls.</summary>
    /// <param name="solids">The rigid bodies, in the order a <c>.phy</c> would declare them.</param>
    /// <param name="constraints">The joints between them.</param>
    /// <param name="declaredSolidCount">What the header would claim.</param>
    /// <param name="checksum">The <c>.mdl</c> checksum this belongs to, or zero.</param>
    /// <param name="collisionRules">The rules, or null for a model that declares none.</param>
    /// <param name="hulls">One hull per solid, or null for a model with no collision geometry.</param>
    /// <param name="massProperties">One mass center and inertia per solid, or null for a model whose surfaces carry none.</param>
    /// <returns>The model.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **So a test can state which SPACE a hull is in**, which is the thing a synthetic ragdoll
    /// could not express before and the thing that was got wrong: a hull authored at the origin
    /// beside a bone bound far from it tells the two readings apart, and nothing else does.
    /// </remarks>
    public static PhysicsModel From(
        IReadOnlyList<PhysicsSolid> solids,
        IReadOnlyList<RagdollConstraint> constraints,
        int declaredSolidCount,
        int checksum,
        PhysicsCollisionRules? collisionRules,
        IReadOnlyList<IReadOnlyList<PhysicsLedge>>? hulls,
        IReadOnlyList<PhysicsMassProperties?>? massProperties = null)
    {
        ArgumentNullException.ThrowIfNull(solids);
        ArgumentNullException.ThrowIfNull(constraints);

        return new PhysicsModel(
            solids, constraints, declaredSolidCount, checksum, collisionRules, hulls, null, massProperties);
    }

    private PhysicsModel(
        IReadOnlyList<PhysicsSolid> solids,
        IReadOnlyList<RagdollConstraint> constraints,
        int declaredSolidCount,
        int checksum,
        PhysicsCollisionRules? collisionRules,
        IReadOnlyList<IReadOnlyList<PhysicsLedge>>? hulls = null,
        IReadOnlyList<PhysicsBreakPiece>? pieces = null,
        IReadOnlyList<PhysicsMassProperties?>? massProperties = null)
    {
        Solids = solids;
        Constraints = constraints;
        DeclaredSolidCount = declaredSolidCount;
        Checksum = checksum;
        CollisionRules = collisionRules;
        Hulls = hulls ?? [];
        BreakPieces = pieces ?? [];
        MassProperties = massProperties ?? [];
    }

    /// <summary>The pieces this model comes apart into — its <c>break</c> blocks (B371).</summary>
    /// <remarks>
    /// **Empty for almost everything and nine long for a TF2 player**, measured on
    /// `models/player/medic.mdl`: `medicgib001` through `medicgib008` and `random_organ`, each with
    /// `health 0` and `fadetime 10`. `InitPlayerGibs` builds exactly this list —
    /// <c>BuildGibList( m_aGibs, nModelIndex, 1.0f, COLLISION_GROUP_NONE )</c>
    /// (`c_tf_player.cpp:7363`) — and `CreatePlayerGibs` spawns from it when a death gibs.
    /// </remarks>
    public IReadOnlyList<PhysicsBreakPiece> BreakPieces { get; }

    /// <summary>The pieces it throws off while whole — its <c>spawn</c> blocks, <c>BuildPropList( "spawn", … )</c> (B963).</summary>
    public IReadOnlyList<PhysicsBreakPiece> SpawnPieces { get; private init; } = [];

    /// <summary>Turns a <c>break</c> block's model into a path the content layer can open.</summary>
    /// <param name="declared">The name as the <c>.phy</c> writes it.</param>
    /// <returns>A forward-slashed <c>models/…/….mdl</c> path.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="declared"/> is null.</exception>
    /// <remarks>
    /// **A `.phy` writes a gib the way a QC did**: `player\gibs\medicgib001`, with backslashes, no
    /// `models/` in front and no `.mdl` on the end. Everything that opens a model here takes the
    /// full forward-slashed path, so the conversion belongs beside the thing that produced it
    /// rather than at each future call site.
    /// </remarks>
    public static string GibPath(string declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        return GibName(declared.Trim()).Replace('\\', '/');
    }

    /// <summary>`FixupModelName` (`props_shared.cpp:495-514`): the name a server precaches a piece under, its slashes as they were written.</summary>
    /// <param name="declared">The name as the <c>.phy</c> writes it.</param>
    /// <returns>It.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="declared"/> is null.</exception>
    public static string GibName(string declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        string path = declared.Replace('\\', '/').StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? declared : "models/" + declared;
        return path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) ? path : path + ".mdl";
    }

    /// <summary>Every solid's hull, walked out of the binary section.</summary>
    /// <param name="bytes">The whole file.</param>
    /// <param name="solidCount">What the header declares.</param>
    /// <remarks>
    /// **The section is a chain of length-prefixed blobs and cannot be indexed**, so this walks it:
    /// a `uint32` size, then that many bytes of solid, `solidCount` times. That is
    /// the same walk the text scan deliberately avoids — see <see cref="Read"/>, where the reason
    /// was that nothing needed to understand these bytes. Something does now.
    ///
    /// **A blob whose size runs past the file ends the walk rather than throwing.** A `.phy` is a
    /// stranger's file (D32), and a truncated one should collide against the solids it does carry.
    ///
    /// **A solid vphysics refuses does throw** (B404): `FUN_18000a100` meets an untagged solid under 0x30 bytes with
    /// `Error("Corrupt physics model")`, which does not return, so the file is not loaded at all. A NULL collide is
    /// the opposite case — it keeps its slot, with no hull and no mass properties, and the walk goes on.
    /// </remarks>
    /// <exception cref="InvalidDataException">A solid is one vphysics refuses.</exception>
    private static (List<IReadOnlyList<PhysicsLedge>> Hulls, List<PhysicsMassProperties?> Masses, List<PhysicsLedgeTree?> Surfaces) Hull(
        ReadOnlySpan<byte> bytes, int solidCount)
    {
        List<IReadOnlyList<PhysicsLedge>> hulls = [];
        List<PhysicsMassProperties?> masses = [];
        List<PhysicsLedgeTree?> surfaces = [];

        int at = HeaderSize;

        for (int solid = 0; solid < solidCount; solid++)
        {
            if (at + 4 > bytes.Length)
            {
                break;
            }

            int size = BitConverter.ToInt32(bytes[at..]);

            if (size < 0 || (long)at + 4 + size > bytes.Length)
            {
                break;
            }

            ReadOnlySpan<byte> blob = bytes.Slice(at + 4, size);

            if (PhysicsHull.Load(blob) == PhysicsSolidLoad.Corrupt)
            {
                throw new InvalidDataException(
                    $"solid {solid} of this .phy has no VPHY tag and {size} bytes, under a compact surface's 0x30; " +
                    "vphysics refuses the file with \"Corrupt physics model\"");
            }

            hulls.Add(PhysicsHull.Read(blob));
            masses.Add(PhysicsHull.MassProperties(blob));
            PhysicsLedgeTree? tree = PhysicsHull.Tree(PhysicsHull.Surface(blob));

            if (tree is not null && PhysicsHull.DragAxisAreas(blob) is { } areas)
            {
                tree.DragAxisAreas = areas;
            }

            surfaces.Add(tree);

            at += 4 + size;
        }

        return (hulls, masses, surfaces);
    }

    /// <summary>Reads a <c>.phy</c>.</summary>
    /// <param name="file">The whole file.</param>
    /// <returns>Its solids and constraints, both possibly empty.</returns>
    /// <exception cref="InvalidDataException">
    /// The file is shorter than its header, declares a header size other than <c>sizeof(phyheader_t)</c>, or carries a
    /// solid vphysics refuses (B404). **One type for every malformed `.phy`** (B405), because it is the one each Scene
    /// reader catches to cost a model its physics rather than the load.
    /// </exception>
    /// <remarks>
    /// **The text is found by scanning for the first block name rather than by arithmetic**, and
    /// that is a deliberate choice against the tidier one. `phyheader_t.size` is the size of the
    /// HEADER (16), not an offset to the text, and the `IVPS` section's length is the sum of the
    /// solids' own leading sizes — walkable, but only by trusting a closed format's internals to
    /// find something that announces itself in ASCII. A scan cannot be thrown off by a hull layout
    /// this project has no other reason to understand.
    /// </remarks>
    public static PhysicsModel Read(ReadOnlyMemory<byte> file)
    {
        ReadOnlySpan<byte> bytes = file.Span;

        if (bytes.Length < HeaderSize)
        {
            throw new InvalidDataException(
                $"a .phy is at least {HeaderSize} bytes of header; this one is {bytes.Length}");
        }

        int size = BitConverter.ToInt32(bytes[..4]);
        int solidCount = BitConverter.ToInt32(bytes[8..12]);
        int checksum = BitConverter.ToInt32(bytes[12..16]);

        // **Valve writes `sizeof(phyheader_t)` here**, so anything else means this is not one — a
        // guard rather than a use, since nothing below needs the value. Valve's own tools refuse it the
        // same way: `if ( header->size != sizeof(*header) || header->solidCount <= 0 ) return false;`
        // (`vradstaticprops.cpp:520`). What the game's loader in datacache.dll does is not read (B405).
        if (size != HeaderSize)
        {
            throw new InvalidDataException(
                $"a .phy header declares size {HeaderSize}; this one declares {size}");
        }

        int text = FindText(bytes);

        (List<IReadOnlyList<PhysicsLedge>> hulls, List<PhysicsMassProperties?> masses, List<PhysicsLedgeTree?> surfaces) =
            Hull(bytes, solidCount);

        PhysicsModel model = text < 0
            ? new PhysicsModel([], [], solidCount, checksum, null, hulls, null, masses)
            : Parse(file[text..], solidCount, checksum, hulls, masses);

        model.Surfaces = surfaces;

        return model;
    }

    /// <summary>Each solid's compact surface as a ledge tree, in file order — null for a solid whose surface will not read.</summary>
    /// <remarks>
    /// **What vphysics builds the object from**: the tree its surface manager walks and the header its radius comes from
    /// (<see cref="PhysicsLedgeTree.Radius"/>). Indexed like <see cref="Hulls"/>; empty for a model built by hand.
    /// </remarks>
    public IReadOnlyList<PhysicsLedgeTree?> Surfaces { get; private set; } = [];

    /// <summary>Where the KeyValues section starts, or -1.</summary>
    /// <remarks>
    /// **Anchored on a block NAME at the start of a line**, because the bytes before it are
    /// arbitrary and could contain anything. `solid` and `ragdollconstraint` are the only two names
    /// a ragdoll's text begins with, and a model with neither has no text worth finding.
    /// </remarks>
    private static int FindText(ReadOnlySpan<byte> bytes)
    {
        int earliest = -1;

        // **Every block name this reader understands, because any of them can come first.** Valve's
        // own files put `solid` first and `collisionrules` near the end, so on shipped content this
        // is the same answer as looking for two names — but the format does not require that order,
        // and an authored specimen carrying only rules has to be findable.
        foreach (int at in (ReadOnlySpan<int>)
            [
                IndexOf(bytes, "solid"u8),
                IndexOf(bytes, "ragdollconstraint"u8),
                IndexOf(bytes, "collisionrules"u8),

                // A breakable prop's text can open with its pieces and carry no ragdoll at all, so
                // this name has to be findable on its own (B371).
                IndexOf(bytes, "break"u8),
            ])
        {
            if (at >= 0 && (earliest < 0 || at < earliest))
            {
                earliest = at;
            }
        }

        return earliest;
    }

    private static int IndexOf(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> marker)
    {
        for (int at = HeaderSize; at + marker.Length <= bytes.Length; at++)
        {
            if (bytes.Slice(at, marker.Length).SequenceEqual(marker))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>Reads the KeyValues half.</summary>
    private static PhysicsModel Parse(
        ReadOnlyMemory<byte> text,
        int solidCount,
        int checksum,
        IReadOnlyList<IReadOnlyList<PhysicsLedge>> hulls,
        IReadOnlyList<PhysicsMassProperties?> masses)
    {
        List<PhysicsSolid> solids = [];
        List<RagdollConstraint> constraints = [];
        List<PhysicsBreakPiece> pieces = [];
        List<PhysicsBreakPiece> spawned = [];
        PhysicsCollisionRules? rules = null;

        // The block being read, and the keys gathered for it so far. A block's fields are flat, so
        // one dictionary per block is the whole state.
        string block = string.Empty;
        Dictionary<string, string> fields = new(StringComparer.OrdinalIgnoreCase);

        // **`collisionrules` needs the keys IN ORDER and needs the repeats**, which the dictionary
        // above cannot supply: `collisionpair` appears many times in one block and a last-wins map
        // keeps one of them, while `selfcollisions` changes the meaning of every pair that follows
        // it. Kept alongside rather than instead, because `solid` and `ragdollconstraint` genuinely
        // are last-wins — that is what `ParseSolid` does with a repeated key.
        List<(string Key, string Value)> ordered = [];

        void Close()
        {
            if (block.Equals("solid", StringComparison.OrdinalIgnoreCase))
            {
                solids.Add(SolidFrom(fields));
            }
            else if (block.Equals("ragdollconstraint", StringComparison.OrdinalIgnoreCase))
            {
                constraints.Add(ConstraintFrom(fields));
            }
            else if (block.Equals("collisionrules", StringComparison.OrdinalIgnoreCase))
            {
                rules = RulesFrom(ordered);
            }
            else if (block.Equals("break", StringComparison.OrdinalIgnoreCase))
            {
                pieces.Add(BreakFrom(fields));
            }
            else if (block.Equals("spawn", StringComparison.OrdinalIgnoreCase))
            {
                spawned.Add(BreakFrom(fields));
            }

            block = string.Empty;
            fields.Clear();
            ordered.Clear();
        }

        // **vphysics' own parser, not KeyValues** (B532) — `IVPhysicsKeyParser`, read in `vphysics.dll`. `NextBlock`
        // (`FUN_18002e160`) reads lowered key and value pairs until a value is exactly `{` and names the block by its key;
        // a block parser (`FUN_18002eeb0` is one) reads pairs until a key BEGINS with `}`. This went through the KeyValues
        // stream reader, which keeps case, knows no `/* */` and evaluates conditionals the format does not have.
        ReadOnlySpan<byte> bytes = text.Span;
        int at = 0;

        while (at >= 0)
        {
            (string name, string opens) = VphysicsTokens.ParseKeyValue(bytes, ref at);

            if (opens != "{")
            {
                continue;
            }

            // A new block opens: whatever was being gathered is finished.
            Close();

            block = name;

            while (at >= 0)
            {
                (string key, string value) = VphysicsTokens.ParseKeyValue(bytes, ref at);

                if (key.StartsWith('}'))
                {
                    break;
                }

                // The text ending inside a block hands the handler what it had read, and an empty pair is not one.
                if (key.Length > 0)
                {
                    fields[key] = value;
                    ordered.Add((key, value));
                }
            }
        }

        // **The last block has no successor to close it.** Every `.phy` TF2 ships happens to end
        // with a trailing block — `editparams` — so on those files the last constraint is closed by
        // that one opening, and removing this line changes no measured count. It is kept because
        // that is an accident of Valve's exporter rather than a property of the format: a text
        // ending on its final `ragdollconstraint` would lose it silently. Exercised by an authored
        // specimen, since no shipped file supplies the case
        // (`docs/memory/author-the-specimen-the-corpus-lacks.md`).
        Close();

        return new PhysicsModel(solids, constraints, solidCount, checksum, rules, hulls, pieces, masses) { SpawnPieces = spawned };
    }

    /// <summary>Replays a <c>collisionrules</c> block the way the engine's handler consumes it.</summary>
    /// <param name="keys">Every key and value of the block, in file order, repeats included.</param>
    /// <returns>The rules.</returns>
    /// <remarks>
    /// **A STREAM, not a record**, and that is the whole of why this exists. `CRagdollCollisionRules`
    /// is an `IVPhysicsKeyHandler` fed one key at a time, so the flag it holds changes the meaning of
    /// every later key:
    ///
    /// <code>
    /// if ( !strcmpi( pKey, "selfcollisions" ) )
    /// {
    ///     Assert( atoi(pValue) == 0 );      // compiled out of a release build
    ///     m_bSelfCollisions = false;        // unconditional
    /// }
    /// else if ( !strcmpi( pKey, "collisionpair" ) )
    /// {
    ///     if ( m_bSelfCollisions ) { … m_pSet-&gt;EnableCollisions( index0, index1 ); }
    /// }
    /// </code>
    ///
    /// **Two traps in eight lines.** The `selfcollisions` VALUE is never read — the assert is the
    /// only thing that looks at it, and a release build removes it — so a file saying `"1"` turns
    /// self-collisions OFF. And a pair is kept or dropped by whether it arrives BEFORE that key, so
    /// gathering the block and deciding afterwards gives a different answer.
    /// </remarks>
    private static PhysicsCollisionRules RulesFrom(List<(string Key, string Value)> keys)
    {
        // `CRagdollCollisionRules( IPhysicsCollisionSet *pSet ) { … m_bSelfCollisions = true; }`
        bool selfCollisions = true;
        List<PhysicsCollisionPair> pairs = [];

        foreach ((string key, string value) in keys)
        {
            if (key.Equals("selfcollisions", StringComparison.OrdinalIgnoreCase))
            {
                selfCollisions = false;
            }
            else if (key.Equals("collisionpair", StringComparison.OrdinalIgnoreCase) &&
                     selfCollisions &&
                     Pair(value) is { } pair)
            {
                pairs.Add(pair);
            }
        }

        return new PhysicsCollisionRules(selfCollisions, pairs);
    }

    /// <summary>Splits a <c>collisionpair</c> value into its two solid indices.</summary>
    /// <param name="value">The value, two integers separated by a comma.</param>
    /// <returns>The pair, or null when it does not hold two.</returns>
    /// <remarks>
    /// **`nexttoken( szToken, pValue, ',' )` then `atoi`**, twice. `atoi` skips leading whitespace,
    /// which is why `"4, 11"` is an ordinary value rather than a malformed one, and returns zero for
    /// anything unparseable — but a value carrying no comma at all yields one token, and the engine
    /// then reads an index out of an untouched buffer. That is undefined rather than a behaviour, so
    /// it is refused here instead of reproduced.
    /// </remarks>
    private static PhysicsCollisionPair? Pair(string value)
    {
        int comma = value.IndexOf(',', StringComparison.Ordinal);

        // `int index0 = atoi(szToken)` (`ragdoll_shared.cpp:94,96`) — the C runtime's, so `CStdlib`'s.
        return comma < 0
            ? null
            : new PhysicsCollisionPair(CStdlib.Atoi(value.AsSpan(0, comma)), CStdlib.Atoi(value.AsSpan(comma + 1)));
    }

    private static PhysicsSolid SolidFrom(Dictionary<string, string> fields) =>
        new(
            Integer(fields, "index"),
            Text(fields, "name"),
            Text(fields, "parent"),
            Text(fields, "surfaceprop"),
            Number(fields, "mass"),

            // **Valve's declared defaults, and they are not zero.** `objectparams_t` carries
            // inertia, damping, rotdamping, volume and dragCoefficient
            // (`vphysics_interface.h:1062-1075`); a file omitting one means "the engine's value",
            // not "none of it". Inertia at 1 is the identity scale and drag at 1 is the engine's
            // own.
            Number(fields, "inertia", 1f),
            Number(fields, "damping"),
            Number(fields, "rotdamping"),
            Number(fields, "volume"),
            Number(fields, "drag", 1f));

    /// <summary>One <c>break</c> block: a gib this model comes apart into (B371).</summary>
    /// <remarks>
    /// **Three keys, measured rather than assumed** — every TF2 player `.phy` writes exactly
    /// `model`, `health` and `fadetime`, nine times over. `CBreakParser` accepts more than that
    /// (burst, offset, placementname, a collision group), so the defaults here are the engine's for
    /// a block that omits them rather than an assertion that nothing else can appear.
    /// </remarks>
    private static PhysicsBreakPiece BreakFrom(Dictionary<string, string> fields) =>
        new(
            Text(fields, "model"),
            // `CBreakParser::SetDefaults` (`props_shared.cpp:607-626`).
            Number(fields, "health", 1f),
            Number(fields, "fadetime", 20f))
        {
            Velocity = Vector(fields, "velocity"),
            Offset = Vector(fields, "offset"),
            Burst = fields.ContainsKey("burst") ? Number(fields, "burst") : null,
            FadeDistances = (Number(fields, "fademindist"), Number(fields, "fademaxdist")),
            ServersOwn = string.Equals(Text(fields, "multiplayer_break"), "server", StringComparison.OrdinalIgnoreCase),
        };

    private static (float X, float Y, float Z) Vector(Dictionary<string, string> fields, string key) =>
        Text(fields, key).Split(' ', StringSplitOptions.RemoveEmptyEntries) is [string x, string y, string z]
            ? (Parsed(x), Parsed(y), Parsed(z))
            : default;

    private static float Parsed(string value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ? number : 0f;

    private static RagdollConstraint ConstraintFrom(Dictionary<string, string> fields) =>
        new(
            Integer(fields, "parent", -1),
            Integer(fields, "child", -1),
            Axis(fields, 'x'),
            Axis(fields, 'y'),
            Axis(fields, 'z'));

    /// <summary>One axis's three fields, named <c>xmin</c>, <c>xmax</c> and <c>xfriction</c>.</summary>
    private static ConstraintAxis Axis(Dictionary<string, string> fields, char axis) =>
        new(
            Number(fields, axis + "min"),
            Number(fields, axis + "max"),
            Number(fields, axis + "friction"));

    private static string Text(Dictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out string? value) ? value : string.Empty;

    /// <remarks>
    /// **Not <see cref="CStdlib"/>, because the reader is not known to be `atoi`.** These keys are parsed inside
    /// vphysics (`IVPhysicsKeyParser::ParseSolid`/`ParseRagdollConstraint`, `vcollide_parse.h`), whose source is not
    /// published and whose number reader has not been disassembled; the collision pair above is game code that calls
    /// `atoi` in the open. On the decimals a `.phy` writes (`"-35.000000"`) the two agree.
    /// </remarks>
    private static int Integer(Dictionary<string, string> fields, string key, int fallback = 0) =>
        fields.TryGetValue(key, out string? value) &&
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;

    /// <remarks>
    /// **Invariant culture, and this is not pedantry.** A `.phy` writes `"-35.000000"` with a full
    /// stop, and a machine whose locale uses a comma would parse every joint limit as zero under
    /// the current culture — every ragdoll perfectly rigid, on somebody else's computer, with no
    /// error anywhere.
    /// </remarks>
    private static float Number(Dictionary<string, string> fields, string key, float fallback = 0f) =>
        fields.TryGetValue(key, out string? value) &&
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)
            ? parsed
            : fallback;

    /// <summary>Bytes of <c>phyheader_t</c> — four ints.</summary>
    private const int HeaderSize = 16;
}
