using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using static Tf2DemoSalvage.Content.Assets.StudioLayout;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One drawable run of a model's vertices, all sharing a material.</summary>
/// <param name="MaterialIndex">Which of the model's materials paints it.</param>
/// <param name="FirstVertex">Where its vertices begin in the model's vertex array.</param>
/// <param name="VertexCount">How many it has.</param>
/// <param name="BodyPart">Which body part it belongs to.</param>
/// <param name="BodyModel">Which of that part's alternatives it belongs to.</param>
/// <remarks>
/// **The part and alternative travel with the mesh so the choice can be made at DRAW time.** A body
/// part offers alternatives — a capture point sign reading A, B or C — and one is shown per entity,
/// selected by <c>m_nBody</c>. Three capture points share one model and need three different signs,
/// so the selection cannot be made when the model is read: every entity would get the same one.
///
/// This is the arrangement the team skins already use. One copy of the geometry, and a per-instance
/// decision at bind time.
/// </remarks>
/// <param name="Eyeball">
/// The eyeball this mesh draws, an index into <see cref="StudioModelInfo.Eyeballs"/>, or −1 (B725): a mesh whose
/// <c>materialtype</c> is 1 names its submodel's eyeball by <c>materialparam</c> (<c>studio.h:1381-1383</c>), and the
/// engine draws it through its eyeball path (<c>studiorender.dll</c> <c>0x180011bab</c>).
/// </param>
public readonly record struct StudioMesh(
    int MaterialIndex, int FirstVertex, int VertexCount, int BodyPart = 0, int BodyModel = 0, int Eyeball = -1);

/// <summary>One eyeball, <c>mstudioeyeball_t</c> (<c>studio.h:1240-1273</c>), the fields the eye shaders are set from.</summary>
/// <param name="Bone">The bone it rides on.</param>
/// <param name="Origin">Its centre, in that bone's space.</param>
/// <param name="ZOffset">How far its aim is turned off the target, along its right.</param>
/// <param name="Radius">Its radius.</param>
/// <param name="Up">Its up, in the bone's space.</param>
/// <param name="Forward">Its forward, in the bone's space.</param>
/// <param name="IrisScale">The iris's scale, which the projection divides by.</param>
public readonly record struct StudioEyeball(
    int Bone,
    (float X, float Y, float Z) Origin,
    float ZOffset,
    float Radius,
    (float X, float Y, float Z) Up,
    (float X, float Y, float Z) Forward,
    float IrisScale);

/// <summary>A mouth, <c>mstudiomouth_t</c>: the bone it rides on, its forward in that bone's space and its flex.</summary>
/// <param name="Bone">The bone.</param>
/// <param name="Forward">Its forward, in the bone's space.</param>
/// <param name="FlexDescriptor">The flex descriptor whose weight is the teeth's <c>$illumfactor</c>.</param>
public readonly record struct StudioMouth(int Bone, (float X, float Y, float Z) Forward, int FlexDescriptor);

/// <summary>A model's structure, from its <c>.mdl</c>.</summary>
/// <param name="Name">The model's own name, as the compiler recorded it.</param>
/// <param name="Checksum">Must match the <c>.vvd</c> and <c>.vtx</c> that go with it.</param>
/// <param name="Materials">Material names, without a directory.</param>
/// <param name="MaterialFolders">Where to look for them, relative to <c>materials/</c>.</param>
/// <param name="Meshes">The runs, in the order the index data walks them.</param>
/// <param name="BodyParts">
/// Each body part's place value and how many alternatives it offers, for reading <c>m_nBody</c>.
/// </param>
/// <param name="BodyPartNames">
/// Each body part's name, in the same order — how <c>FindBodygroupByName</c> addresses one.
/// </param>
/// <param name="Flags">
/// The header's <c>STUDIOHDR_FLAGS_*</c> word — see <see cref="StudioModelFlags"/>.
/// </param>
/// <remarks>
/// **Every alternative is read and none is chosen here.** The choice is per ENTITY — three capture
/// points share one model and show three different signs — so it belongs at draw time, and
/// <see cref="Shows"/> makes it.
///
/// Choosing at read time was tried and is worth recording, because it fails in a way that does not
/// look like itself: the <c>.vtx</c> mirrors this structure part by part and model by model, so a
/// reader that picks one model here and walks all of them there desynchronises the two, and the
/// symptom is "an index file's strip groups do not fit either known layout" — a corrupt-file
/// message for two walks disagreeing about one structure.
/// </remarks>
public sealed record StudioModelInfo(
    string Name,
    int Checksum,
    IReadOnlyList<string> Materials,
    IReadOnlyList<string> MaterialFolders,
    IReadOnlyList<StudioMesh> Meshes,
    IReadOnlyList<(int Base, int Count)> BodyParts,
    IReadOnlyList<string> BodyPartNames,
    int Flags)
{
    /// <summary>Whether the model asks to be drawn in two passes — <c>$mostlyopaque</c>.</summary>
    /// <remarks>
    /// <c>IVModelInfo::IsTranslucentTwoPass</c>, which <c>C_BaseEntity::IsTwoPass</c> forwards to
    /// verbatim (<c>c_baseentity.cpp:1831</c>). It is a property of the MODEL alone; whether the
    /// entity is drawn translucent at all is a separate question its render mode and alpha answer.
    /// </remarks>
    public bool IsTranslucentTwoPass =>
        (Flags & StudioModelFlags.TranslucentTwoPass) != 0;

    /// <summary>Whether the model declares no meshes at all (B158) — a rig with bones and sequences and nothing to draw.</summary>
    public bool DeclaresNoMeshes => Meshes.Count == 0;

    /// <summary>Whether the model was compiled <c>$staticprop</c>: no bones, no transforms.</summary>
    public bool IsStaticProp => (Flags & StudioModelFlags.StaticProp) != 0;

    /// <summary><c>constdirectionallightdot</c> (`studio.h:2373`), read under <see cref="StudioModelFlags.ConstantDirectionalLightDot"/>.</summary>
    public byte ConstantDirectionalLightDot { get; init; }

    /// <summary>Every submodel's eyeballs, one list: <see cref="StudioMesh.Eyeball"/> indexes it (B725).</summary>
    public IReadOnlyList<StudioEyeball> Eyeballs { get; init; } = [];

    /// <summary>The model's mouths (<c>nummouths</c>); the studio render reads the first (B725).</summary>
    public IReadOnlyList<StudioMouth> Mouths { get; init; } = [];

    /// <summary><c>CStudioHdr::MaxEyeDeflection</c>: <c>studiohdr2_t.flMaxEyeDeflection</c>, or 0.866 when unset (<c>studio.h:2109</c>).</summary>
    public float MaxEyeDeflection { get; init; } = DefaultMaxEyeDeflection;

    /// <summary>cos 30°, the default <c>MaxEyeDeflection</c> takes.</summary>
    public const float DefaultMaxEyeDeflection = 0.866f;

    /// <summary>Whether a mesh is the one its body part shows for a given body number.</summary>
    /// <param name="mesh">The mesh, carrying the part and alternative it belongs to.</param>
    /// <param name="body">The entity's <c>m_nBody</c>.</param>
    /// <returns>Whether to draw it.</returns>
    /// <remarks>
    /// <c>GetBodygroup</c>, <c>shared/animation.cpp:876</c>: a part's choice is the body number
    /// divided by that part's base, modulo how many alternatives it has. The parts divide
    /// <c>m_nBody</c> between them like digits of a mixed-radix number.
    ///
    /// A part this model does not describe, or one with a base of zero, shows its first
    /// alternative — a malformed part costs itself and nothing else.
    /// </remarks>
    public bool Shows(StudioMesh mesh, int body)
    {
        if (mesh.BodyPart < 0 || mesh.BodyPart >= BodyParts.Count)
        {
            return mesh.BodyModel == 0;
        }

        (int place, int count) = BodyParts[mesh.BodyPart];

        return place <= 0 || count <= 0
            ? mesh.BodyModel == 0
            : mesh.BodyModel == (body / place) % count;
    }

    /// <summary>Which body part carries a name, or −1.</summary>
    /// <param name="name">The part's name, compared case-insensitively.</param>
    /// <returns>Its index, or −1 when the model has no such part.</returns>
    /// <remarks>
    /// <c>FindBodygroupByName</c>, <c>shared/animation.cpp:927</c>, which compares with
    /// <c>Q_strcasecmp</c>. **−1 rather than an exception**: the engine's own callers keep the
    /// answer and test it, because a model legitimately may not have the part — TF2 asks every
    /// player model for <c>spyMask</c> and only the spy has one.
    /// </remarks>
    public int FindBodygroup(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        for (int part = 0; part < BodyPartNames.Count; part++)
        {
            if (string.Equals(BodyPartNames[part], name, StringComparison.OrdinalIgnoreCase))
            {
                return part;
            }
        }

        return -1;
    }

    /// <summary>A body number with one part set to one of its alternatives.</summary>
    /// <param name="body">The body number to start from.</param>
    /// <param name="group">Which part, as <see cref="FindBodygroup"/> gives it.</param>
    /// <param name="value">Which alternative.</param>
    /// <returns>The new body number, or the old one when the request cannot be honoured.</returns>
    /// <remarks>
    /// <c>SetBodygroup</c>, <c>shared/animation.cpp:863</c>:
    ///
    /// <code>
    ///   int iCurrent = ( body / pbodypart-&gt;base ) % pbodypart-&gt;nummodels;
    ///   body = ( body - ( iCurrent * pbodypart-&gt;base ) + ( iValue * pbodypart-&gt;base ) );
    /// </code>
    ///
    /// **The parts share one integer like digits of a mixed-radix number**, so setting one has to
    /// subtract what it currently holds rather than OR a bit in. Doing that wrongly corrupts every
    /// OTHER part's digit, which draws as a model quietly missing a different piece.
    ///
    /// Valve returns early for an out-of-range group or value; this returns the body unchanged,
    /// which is the same behaviour written as an expression.
    /// </remarks>
    public int WithBodygroup(int body, int group, int value)
    {
        if (group < 0 || group >= BodyParts.Count || value < 0)
        {
            return body;
        }

        (int place, int count) = BodyParts[group];

        return WithBodygroup(body, place, count, value);
    }

    /// <summary>The same, for a caller that already holds the part's place and alternatives.</summary>
    /// <param name="body">The body number to start from.</param>
    /// <param name="place">The part's <c>base</c>, its digit's weight in the mixed-radix number.</param>
    /// <param name="count">How many alternatives the part has, its digit's radix.</param>
    /// <param name="value">Which alternative.</param>
    /// <returns>The new body number, or the old one when the request cannot be honoured.</returns>
    /// <remarks>
    /// **Extracted so the arithmetic has one home** (B352). The scene resolves a body part by NAME
    /// against a model it holds as <c>(base, count)</c> pairs rather than as a
    /// <see cref="StudioModel"/>, and a second copy of the subtraction is exactly the duplicate
    /// that drifts: getting it wrong corrupts a DIFFERENT part's digit, so the symptom appears on
    /// a piece the mistaken line never mentions.
    /// </remarks>
    public static int WithBodygroup(int body, int place, int count, int value)
    {
        if (place <= 0 || value < 0 || value >= count)
        {
            return body;
        }

        int current = (body / place) % count;

        return body - (current * place) + (value * place);
    }

    /// <summary>Where a material might be, in the order worth trying.</summary>
    /// <param name="materialIndex">Which of <see cref="Materials"/>.</param>
    /// <returns>Paths under <c>materials/</c>, forward-slashed, without an extension.</returns>
    /// <exception cref="ArgumentOutOfRangeException">No such material.</exception>
    /// <remarks>
    /// **A name is not always a name.** Measured across 200 shipped props: most texture entries are
    /// bare, like <c>rock_02</c>, and are found by joining one of the model's folders to them. But
    /// fourteen of them carry a full relative path instead — <c>models/props_2fort/window005</c> —
    /// and those models list an EMPTY folder alongside their real ones. The empty string is not
    /// corruption; it is the compiler saying "the name is already the path", and a reader that
    /// discards empty folders loses exactly those models.
    ///
    /// **Separators are mixed within a single model.** The same file lists
    /// <c>models\props_2fort\</c> and <c>models\props_2fort/</c>. Both are normalised here, so
    /// nothing downstream has to care which the author's tools produced.
    ///
    /// **A path that climbs out is refused.** A model arrives inside a downloaded map (D32), so a
    /// folder of <c>../../../windows/system32/</c> is input, not a mistake. Candidates containing a
    /// <c>..</c> segment are dropped rather than returned for a caller to open.
    /// </remarks>
    public IEnumerable<string> MaterialPaths(int materialIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(materialIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(materialIndex, Materials.Count);

        string name = Normalise(Materials[materialIndex]);

        foreach (string folder in MaterialFolders)
        {
            if (Resolve(Normalise(folder) + name) is { } candidate)
            {
                yield return candidate;
            }
        }

        // The name alone, last. A model with no usable folder still names something, and for the
        // entries that carry a full path this is the candidate that actually resolves.
        if (Resolve(name) is { } bare)
        {
            yield return bare;
        }
    }

    /// <summary>Forward slashes, and no leading one.</summary>
    private static string Normalise(string path) =>
        path.Replace((char)92, '/').TrimStart('/');

    /// <summary>
    /// Resolves a candidate's <c>.</c> and <c>..</c> segments, or refuses it.
    /// </summary>
    /// <returns>The resolved path, or null if it climbs above the materials folder.</returns>
    /// <remarks>
    /// **`..` in a material name is legitimate, and Valve uses it.** bot_medic.mdl names
    /// <c>..\..\effects\invulnfx_red</c>, which is relative to the model's own material folder
    /// and resolves to <c>effects/invulnfx_red</c>. A reader that refuses any candidate containing
    /// <c>..</c> loses those materials, so the surface draws untextured.
    ///
    /// **And a model arrives inside a downloaded map (D32), so it is untrusted input.** Allowing
    /// <c>..</c> unresolved would let a hostile file name anything on disk.
    ///
    /// Both are satisfied by resolving rather than by matching: walk the segments, pop on
    /// <c>..</c>, and refuse only when the stack would go empty — which is the point at which the
    /// path has actually left the folder rather than merely mentioned leaving it.
    /// </remarks>
    private static string? Resolve(string candidate)
    {
        if (candidate.Length == 0 || candidate.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        List<string> segments = [];

        foreach (string segment in candidate.Split('/'))
        {
            switch (segment)
            {
                case "" or ".":
                    break;

                case "..":
                    if (segments.Count == 0)
                    {
                        return null;
                    }

                    segments.RemoveAt(segments.Count - 1);
                    break;

                default:
                    segments.Add(segment);
                    break;
            }
        }

        return segments.Count == 0 ? null : string.Join('/', segments);
    }
}

/// <summary>
/// A model's structure: which vertices belong to which material.
/// </summary>
/// <remarks>
/// **Read from Valve's published <c>studio.h</c>** — offsets and their derivation are in
/// <c>docs/findings/11-models.md</c>. Nothing here came from a decompiler.
///
/// The nesting is body part, then model, then mesh, and only the last level matters for drawing:
/// a mesh names a material and a run of vertices. The two levels above it exist for bodygroups —
/// swapping a soldier's helmet for a hat — which a static prop never uses.
///
/// **Three offset conventions appear in one file and nothing marks which is which.**
///
/// - Every <c>...index</c> field is relative to **the struct that contains it**. This is the one
///   that bites, because <c>studiohdr_t</c> sits at offset zero, so at the top level the two
///   readings agree and a reader that assumes file-relative works perfectly until it reaches a mesh.
/// - <c>cdtextureindex</c> points at an array of ints that ARE file-relative, because the strings
///   they name are addressed from the header.
/// - <c>mstudiomodel_t.vertexindex</c> is a **byte** offset into the vertex data, while
///   <c>mstudiomesh_t.vertexoffset</c> is a **vertex** count relative to it. Mixing them up scales
///   an index by 48 and lands inside the model, on real vertices, drawing the wrong surface.
///
/// **A material name carries no directory and there is more than one candidate folder.** The
/// texture entry is a bare name like <c>rock_02</c>, and the model separately lists the folders to
/// search — usually one, sometimes several. Resolution is left to the caller, which is the layer
/// that knows about archives.
/// </remarks>
public static class StudioModel
{
    /// <summary>'IDST', the identifier at the front of a model file.</summary>
    private const int Identifier = 0x54534449;

    /// <summary>The oldest and newest versions this reader accepts.</summary>
    /// <remarks>
    /// TF2 ships 44 to 49. The bound is a sanity check rather than a compatibility claim: the
    /// fields read here have been in the same places for the whole range, and a file declaring
    /// version 3,000 is not a model.
    /// </remarks>
    private const int MinimumVersion = 44;
    private const int MaximumVersion = 49;

    private const int NameBytes = 64;

    /// <summary>The most of anything this reader will build from one file.</summary>
    /// <remarks>A model from a downloaded map is untrusted input (D32).</remarks>
    private const int MaximumCount = 65_536;

    /// <summary>Reads a model's structure.</summary>
    /// <param name="file">The <c>.mdl</c>'s bytes.</param>
    /// <param name="body">
    /// The entity's <c>m_nBody</c>, which selects one model from each body part. Zero takes each
    /// part's first, which is what the engine shows for an entity that never sets it.
    /// </param>
    /// <returns>Its materials and the runs of vertices they paint.</returns>
    /// <exception cref="InvalidDataException">The file is not a readable model.</exception>
    public static StudioModelInfo Read(ReadOnlyMemory<byte> file, int body = 0)
    {
        ReadOnlySpan<byte> bytes = file.Span;

        if (bytes.Length < HeaderBodyPartIndexOffset + sizeof(int))
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"A model of {bytes.Length:N0} bytes is too short to hold its header."));

            // Stryker restore all
        }

        if (BinaryPrimitives.ReadInt32LittleEndian(bytes) != Identifier)
        {
            throw new InvalidDataException("This is not a model: it does not begin 'IDST'.");
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]);

        if (version is < MinimumVersion or > MaximumVersion)
        {
            throw new InvalidDataException(
                $"A model declares version {version}, outside the {MinimumVersion} to " +
                $"{MaximumVersion} this reader knows.");
        }

        List<StudioEyeball> eyeballs = [];
        (List<StudioMesh> meshes, List<(int Base, int Count)> parts, List<string> names) =
            ReadMeshes(bytes, eyeballs);

        return new StudioModelInfo(
            ReadFixedString(bytes.Slice(HeaderNameOffset, NameBytes)),
            BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]),
            ReadMaterials(bytes),
            ReadFolders(bytes),
            meshes,
            parts,
            names,

            // **Last in the parameter list on purpose.** `Checksum` is the only other int here, so
            // placing this beside it would let a transposition compile silently; separated by four
            // list parameters, it cannot.
            BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderFlagsOffset..]))
        {
            ConstantDirectionalLightDot =
                bytes.Length > HeaderConstantDirectionalLightDotOffset ? bytes[HeaderConstantDirectionalLightDotOffset] : (byte)0,
            Eyeballs = eyeballs,
            Mouths = ReadMouths(bytes),
            MaxEyeDeflection = ReadMaxEyeDeflection(bytes),
        };
    }

    /// <summary>The header's mouths: <c>nummouths</c> and <c>mouthindex</c>, file-relative (B725).</summary>
    private static List<StudioMouth> ReadMouths(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderMouthIndexOffset + sizeof(int))
        {
            return [];
        }

        int count = Count(file, HeaderMouthCountOffset, "mouths");
        int at = Offset(file, HeaderMouthIndexOffset, count, MouthStride, "mouths");
        List<StudioMouth> mouths = new(count);

        for (int index = 0; index < count; index++)
        {
            int mouth = at + (index * MouthStride);

            mouths.Add(new StudioMouth(
                BinaryPrimitives.ReadInt32LittleEndian(file[mouth..]),
                Vector(file, mouth + MouthForwardOffset),
                BinaryPrimitives.ReadInt32LittleEndian(file[(mouth + MouthFlexDescriptorOffset)..])));
        }

        return mouths;
    }

    /// <summary><c>MaxEyeDeflection()</c>: the second header's value, or the default where it is zero or absent.</summary>
    private static float ReadMaxEyeDeflection(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeaderSecondHeaderIndexOffset + sizeof(int))
        {
            return StudioModelInfo.DefaultMaxEyeDeflection;
        }

        int second = BinaryPrimitives.ReadInt32LittleEndian(file[HeaderSecondHeaderIndexOffset..]);

        if (second <= 0 || (long)second + SecondHeaderMaxEyeDeflectionOffset + sizeof(float) > file.Length)
        {
            return StudioModelInfo.DefaultMaxEyeDeflection;
        }

        float stated = BinaryPrimitives.ReadSingleLittleEndian(file[(second + SecondHeaderMaxEyeDeflectionOffset)..]);

        return stated != 0f ? stated : StudioModelInfo.DefaultMaxEyeDeflection;
    }

    private static (float X, float Y, float Z) Vector(ReadOnlySpan<byte> file, int at) => (
        BinaryPrimitives.ReadSingleLittleEndian(file[at..]),
        BinaryPrimitives.ReadSingleLittleEndian(file[(at + 4)..]),
        BinaryPrimitives.ReadSingleLittleEndian(file[(at + 8)..]));

    private static List<string> ReadMaterials(ReadOnlySpan<byte> file)
    {
        int count = Count(file, HeaderTextureCountOffset, "textures");
        int at = Offset(file, HeaderTextureIndexOffset, count, TextureStride, "textures");

        List<string> materials = new(count);

        for (int index = 0; index < count; index++)
        {
            int entry = at + (index * TextureStride);

            // Relative to the texture entry, not to the file. The distinction is invisible for the
            // first entry of a file whose textures happen to start at zero, and wrong everywhere
            // else.
            materials.Add(ReadStringAt(
                file, entry + BinaryPrimitives.ReadInt32LittleEndian(file[entry..])));
        }

        return materials;
    }

    /// <summary>The folders to search for this model's materials.</summary>
    /// <remarks>
    /// **These offsets are file-relative, unlike everything else in the file**, because the engine
    /// addresses the strings from the header rather than from the array. Reading them as relative
    /// to the array lands a little way into the file, usually inside another string, and produces
    /// a folder name that is a plausible-looking fragment of a different path.
    /// </remarks>
    private static List<string> ReadFolders(ReadOnlySpan<byte> file)
    {
        int count = Count(file, HeaderFolderCountOffset, "material folders");
        int at = Offset(file, HeaderFolderIndexOffset, count, sizeof(int), "material folders");

        List<string> folders = new(count);

        for (int index = 0; index < count; index++)
        {
            folders.Add(ReadStringAt(
                file, BinaryPrimitives.ReadInt32LittleEndian(file[(at + (index * sizeof(int)))..])));
        }

        return folders;
    }

    private static (List<StudioMesh> Meshes, List<(int Base, int Count)> Parts, List<string> Names)
        ReadMeshes(ReadOnlySpan<byte> file, List<StudioEyeball> eyeballs)
    {
        List<(int Base, int Count)> chosen = [];
        List<string> names = [];

        int parts = Count(file, HeaderBodyPartCountOffset, "body parts");
        int partsAt = Offset(file, HeaderBodyPartIndexOffset, parts, BodyPartStride, "body parts");

        List<StudioMesh> meshes = [];

        for (int part = 0; part < parts; part++)
        {
            int partAt = partsAt + (part * BodyPartStride);

            int models = Count(file, partAt + BodyPartModelCountOffset, "models");
            int modelsAt = Relative(
                file, partAt, partAt + BodyPartModelIndexOffset, models, ModelStride, "models");

            // **Every alternative is read, and TAGGED with which one it is.** A body part offers
            // alternatives — a capture point sign reading A, B or C — and one is shown per entity,
            // chosen by m_nBody. Choosing here would give every entity sharing this model the same
            // one, and cp_process's three capture points share a model.
            //
            // So the choice belongs at draw time, and the tag is what lets it be made there. This
            // is what the team skins already do: one copy of the geometry, a per-instance decision
            // at bind time, and nothing repacked when it changes.
            //
            // Reading them all and drawing them all is what put three labels in one place, which
            // also made the hologram read as far more opaque than it should — three translucent
            // signs blended where one belongs.
            chosen.Add((
                BinaryPrimitives.ReadInt32LittleEndian(file[(partAt + BodyPartBaseOffset)..]),
                models));

            // **The name, because the code that matters addresses a part by name.** TF2's spy mask
            // is `FindBodygroupByName( "spyMask" )` and the index differs per model, so an index
            // alone cannot say which part that is. Relative to the part, like every other index in
            // this format.
            int nameAt = partAt + BinaryPrimitives.ReadInt32LittleEndian(
                file[(partAt + BodyPartNameOffset)..]);

            names.Add(nameAt > 0 && nameAt < file.Length
                ? ReadFixedString(file[nameAt..])
                : string.Empty);

            for (int model = 0; model < models; model++)
            {
                ReadModelMeshes(file, modelsAt + (model * ModelStride), meshes, eyeballs, part, model);
            }
        }

        return (meshes, chosen, names);
    }

    private static void ReadModelMeshes(
        ReadOnlySpan<byte> file, int modelAt, List<StudioMesh> into, List<StudioEyeball> eyeballs, int part, int model)
    {
        // **This submodel's eyeballs join one list for the model** (B725): a mesh names its submodel's by
        // `materialparam`, so its index here is that plus how many came before.
        int firstEyeball = eyeballs.Count;
        int eyeballCount = Count(file, modelAt + ModelEyeballCountOffset, "eyeballs");
        int eyeballsAt = Relative(
            file, modelAt, modelAt + ModelEyeballIndexOffset, eyeballCount, EyeballStride, "eyeballs");

        for (int eyeball = 0; eyeball < eyeballCount; eyeball++)
        {
            int at = eyeballsAt + (eyeball * EyeballStride);

            eyeballs.Add(new StudioEyeball(
                BinaryPrimitives.ReadInt32LittleEndian(file[(at + EyeballBoneOffset)..]),
                Vector(file, at + EyeballOriginOffset),
                BinaryPrimitives.ReadSingleLittleEndian(file[(at + EyeballZOffsetOffset)..]),
                BinaryPrimitives.ReadSingleLittleEndian(file[(at + EyeballRadiusOffset)..]),
                Vector(file, at + EyeballUpOffset),
                Vector(file, at + EyeballForwardOffset),
                BinaryPrimitives.ReadSingleLittleEndian(file[(at + EyeballIrisScaleOffset)..])));
        }

        // **A byte offset, not a vertex index.** Dividing is what makes the mesh offsets below
        // line up with the .vvd; using it directly multiplies every index by 48 and still lands
        // inside the model, on real vertices, drawing a wrong surface rather than failing.
        int firstVertex =
            BinaryPrimitives.ReadInt32LittleEndian(file[(modelAt + ModelVertexIndexOffset)..]) /
            VertexStride;

        int vertices = BinaryPrimitives.ReadInt32LittleEndian(
            file[(modelAt + ModelVertexCountOffset)..]);

        int meshes = Count(file, modelAt + ModelMeshCountOffset, "meshes");
        int meshesAt = Relative(
            file, modelAt, modelAt + ModelMeshIndexOffset, meshes, MeshStride, "meshes");

        for (int mesh = 0; mesh < meshes; mesh++)
        {
            int meshAt = meshesAt + (mesh * MeshStride);

            int material = BinaryPrimitives.ReadInt32LittleEndian(file[(meshAt + MeshMaterialOffset)..]);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(file[(meshAt + MeshVertexOffset)..]);
            int count = BinaryPrimitives.ReadInt32LittleEndian(file[(meshAt + MeshVertexCountOffset)..]);

            if (offset < 0 || count < 0 || offset + count > vertices)
            {
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
                // and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"A mesh claims vertices {offset:N0} to {offset + count:N0} of a model with " +
                    $"{vertices:N0}."));

                // Stryker restore all
            }

            int materialType = BinaryPrimitives.ReadInt32LittleEndian(file[(meshAt + MeshMaterialTypeOffset)..]);
            int materialParameter = BinaryPrimitives.ReadInt32LittleEndian(file[(meshAt + MeshMaterialParameterOffset)..]);
            int eye = materialType == EyeballMaterialType && materialParameter >= 0 && materialParameter < eyeballCount
                ? firstEyeball + materialParameter
                : -1;

            into.Add(new StudioMesh(material, firstVertex + offset, count, part, model, eye));
        }
    }

    private static int Count(ReadOnlySpan<byte> file, int at, string what)
    {
        if (at + sizeof(int) > file.Length)
        {
            throw new InvalidDataException($"A model ends before its {what} count.");
        }

        int count = BinaryPrimitives.ReadInt32LittleEndian(file[at..]);

        if (count is < 0 or > MaximumCount)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture, $"A model declares {count:N0} {what}."));

            // Stryker restore all
        }

        return count;
    }

    /// <summary>An index field read as file-relative, checked to hold what it claims.</summary>
    private static int Offset(
        ReadOnlySpan<byte> file, int at, int count, int stride, string what) =>
        Relative(file, 0, at, count, stride, what);

    /// <summary>An index field read as relative to a base, checked to hold what it claims.</summary>
    private static int Relative(
        ReadOnlySpan<byte> file, int origin, int at, int count, int stride, string what)
    {
        if (at + sizeof(int) > file.Length)
        {
            throw new InvalidDataException($"A model ends before its {what} offset.");
        }

        long start = origin + BinaryPrimitives.ReadInt32LittleEndian(file[at..]);

        if (count == 0)
        {
            return 0;
        }

        if (start < 0 || start + ((long)count * stride) > file.Length)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"A model puts {count:N0} {what} at {start:N0} of {file.Length:N0} bytes."));

            // Stryker restore all
        }

        return (int)start;
    }

    /// <summary>`studiohdr_t::KeyValueText()` (`studio.h:2310`): the text a modeler's `$keyvalues` left in the model.</summary>
    /// <param name="file">The <c>.mdl</c> bytes.</param>
    /// <returns>It, to its terminator; empty for a model with none, or one that puts it outside itself.</returns>
    public static ReadOnlyMemory<byte> KeyValueText(ReadOnlyMemory<byte> file)
    {
        ReadOnlySpan<byte> bytes = file.Span;
        if (bytes.Length < HeaderKeyValueSizeOffset + 4)
        {
            return default;
        }

        int at = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderKeyValueIndexOffset..]);
        int size = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderKeyValueSizeOffset..]);
        if (size <= 0 || at <= 0 || (long)at + size > bytes.Length)
        {
            return default;
        }

        int end = bytes.Slice(at, size).IndexOf((byte)0);
        return file.Slice(at, end < 0 ? size : end);
    }

    /// <summary>A null-terminated string somewhere in the file.</summary>
    private static string ReadStringAt(ReadOnlySpan<byte> file, int at)
    {
        if (at < 0 || at >= file.Length)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"A model names a string at {at:N0} of {file.Length:N0} bytes."));

            // Stryker restore all
        }

        return ReadFixedString(file[at..]);
    }

    /// <summary>Reads up to a null terminator, as UTF-8.</summary>
    /// <remarks>
    /// UTF-8 rather than ASCII, as every string in this project is. A path is a path whatever the
    /// author's keyboard produced, and ASCII replaces what it cannot read with a question mark -
    /// which turns a name into a plausible wrong one rather than failing.
    /// </remarks>
    private static string ReadFixedString(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }
}
