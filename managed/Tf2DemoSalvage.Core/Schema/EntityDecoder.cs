using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Schema;

/// <summary>What a snapshot says happened to an entity.</summary>
[SuppressMessage("Design", "CA1028:Enum storage should be Int32",
    Justification = "byte matches the on-disk field, which is 2 bits wide.")]
public enum EntityUpdateType : byte
{
    /// <summary>Existing entity, properties changed.</summary>
    Delta = 0,

    /// <summary>Entity left the visible set but still exists.</summary>
    Leave = 1,

    /// <summary>Entity became visible; carries its class and serial number.</summary>
    Enter = 2,

    /// <summary>Entity was destroyed.</summary>
    Delete = 3,
}

/// <summary>One property read out of an entity update.</summary>
/// <param name="Index">Position in the class's flattened property list.</param>
/// <param name="Definition">The property that position addresses.</param>
/// <param name="Value">The decoded value.</param>
/// <param name="CoordShape">
/// Which components of a coordinate used the narrow integer field, one bit each. Zero for every
/// other kind of property, and carried for the same reason as the index width: the sender's
/// choice is not recoverable from the value.
/// </param>
/// <param name="IndexPayloadBits">
/// Payload width the property index delta was sent at, or 0 for the narrowest that holds it.
/// Carried for the same reason the entity index's is: the sender does not always choose the
/// narrowest bucket, and both widths decode to the same index (RISKS B25).
/// </param>
/// <param name="ElementShapes">
/// Each array element's coordinate shape, or <c>null</c> for a non-array property.
/// </param>
/// <remarks>
/// **An array's elements each carry their own encoding shape, and it is not recoverable from the
/// values.** A coordinate can arrive with an integer part, a fractional part, both or neither, and
/// the decoded number is identical across several of those forms — so re-encoding without the
/// shape produces a body of a different width that still says the same thing.
///
/// This was missed when shapes were first recorded, because `ReadArray` called the overload of
/// `ReadValue` that discards them. It went unnoticed for as long as the corpus contained no array
/// property whose elements varied: a 16-element `m_trackPoints` on a PASS Time map re-encoded
/// fifteen bits long, and a one-element `m_vecPoints` three bits long (RISKS B27).
/// </remarks>
public readonly record struct DecodedProperty(
    int Index,
    FlatProperty Definition,
    PropertyValue Value,
    int IndexPayloadBits = 0,
    int CoordShape = 0,
    IReadOnlyList<int>? ElementShapes = null);

/// <summary>One entity as a snapshot described it.</summary>
/// <param name="EntityIndex">Slot in the entity table.</param>
/// <param name="ClassId">Networked class, remembered from whichever snapshot it entered on.</param>
/// <param name="SerialNumber">Distinguishes a reused slot from the entity that held it before.</param>
/// <param name="UpdateType">What happened to it.</param>
/// <param name="Properties">Properties this snapshot changed, in wire order.</param>
/// <param name="IndexPayloadBits">
/// Payload width the entity index delta was sent at, or 0 when it was the narrowest that holds
/// the value. Carried because the sender does not always pick the narrowest, and which bucket it
/// used is not recoverable from the index - both decode to the same number (RISKS B25).
/// </param>
public sealed record DecodedEntity(
    int EntityIndex,
    int ClassId,
    int SerialNumber,
    EntityUpdateType UpdateType,
    IReadOnlyList<DecodedProperty> Properties,
    int IndexPayloadBits = 0);

/// <summary>One temp entity — a short-lived effect such as an explosion, tracer or impact.</summary>
/// <param name="ClassId">Networked class, which says what kind of effect it is.</param>
/// <param name="DelaySeconds">How long after the message the effect fires.</param>
/// <param name="Properties">What the WIRE carried for this effect — for re-encoding and the trace, not for reading the
/// effect. See <see cref="State"/>.</param>
/// <param name="IsReliable">Whether the message carried this effect as its single reliable event.</param>
/// <remarks>
/// No entity index and no serial number: a temp entity is fire-and-forget and never enters the
/// entity table, which is why it needs a record of its own rather than reusing
/// <see cref="DecodedEntity"/>.
/// </remarks>
public sealed record DecodedTempEntity(
    int ClassId,
    float DelaySeconds,
    IReadOnlyList<DecodedProperty> Properties,
    bool IsReliable = false)
{
    /// <summary>The effect as the client receives it: every field it holds, in property order.</summary>
    /// <remarks>
    /// **An effect that repeats the previous effect's class is a delta against that effect**, so its wire list
    /// omits every field the two share — a sentry's muzzle flash follows its tracer and carries neither the
    /// sentry nor the attachment. <see cref="EntityDecoder.DecodeTempEntities"/> lays it over the previous
    /// state; an effect built any other way is a full update, whose state is what it carries.
    /// </remarks>
    public IReadOnlyList<DecodedProperty> State { get; init; } = Properties;
}

/// <summary>
/// Walks a <c>svc_PacketEntities</c> body, producing entities and their changed properties.
/// </summary>
/// <remarks>
/// **Stateful by necessity, not by preference.** A delta update carries no class id — only an
/// entity index — so the class has to be remembered from the snapshot the entity entered on.
/// Without it there is no flattened property list to index into and no way to know how wide the
/// next value is, which is why an unknown entity is an error here rather than something to skip.
///
/// Two encodings dominate the risk, and they are the same shape: both entity indices and
/// property indices are transmitted as <c>previous + delta + 1</c>. Dropping the <c>+1</c>
/// yields indices that are still monotonic and still address real properties, so the demo
/// decodes into a coherent-looking match that is quietly wrong. The tests use consecutive
/// items throughout for that reason — with a single item the two behaviours agree.
///
/// Flattened property lists are cached per class. A demo has hundreds of classes and tens of
/// thousands of snapshots, and flattening walks the whole table hierarchy every time.
/// </remarks>
public sealed partial class EntityDecoder : IEntityBaselines
{
    /// <summary><c>MAX_EDICTS</c>: the engine's hard ceiling on entity slots.</summary>
    internal const int MaxEntities = 2048;

    /// <summary>Width of the serial number that distinguishes a reused entity slot.</summary>
    private const int SerialNumberBits = 10;

    /// <summary>Width of an entity index in the trailing removal list.</summary>
    private const int RemovedIndexBits = 11;

    private readonly DemoSchema _schema;
    private readonly int _classBits;
    private readonly Dictionary<int, int> _entityClasses = [];
    private readonly Dictionary<int, IReadOnlyList<FlatProperty>> _flattened = [];

    /// <summary>What this decoder derives from the schema alone: caches that are a pure function of it (D217).</summary>
    /// <returns>The class map, the flattened-property cache and each flattened list.</returns>
    /// <remarks>
    /// **For a host's snapshot, which shares these instead of copying them.** A cache entry is computed
    /// the same way whichever host adds it, so a live host and a resumed one can share the dictionaries.
    /// </remarks>
    internal IEnumerable<object> SchemaDerived() => [_flattened, _classesById, _keys, .. _flattened.Values, .. _keys.Values];
    private readonly Dictionary<int, ServerClass> _classesById = [];
    private readonly List<int> _removed = [];

    // One entity's properties as they are read, reused: ReadProperties compacts them into their own array before it
    // returns, so the list never escapes, and growing a fresh one per entity was 4 GB of the f12 decode (B613). Empty
    // between reads, because checkpoints copy it. NOT [StateCopy.NotCopied]: a copy skips field initializers, so a
    // resumed decoder would have no list at all.
    private readonly List<DecodedProperty> _reading = [];

    /// <summary>How many properties the reused read list holds — zero between reads, which is what lets checkpoints share it.</summary>
    internal int PropertiesBeingRead => _reading.Count;

    /// <summary>Creates a decoder bound to one demo's schema.</summary>
    /// <param name="schema">The schema the demo carries.</param>
    /// <param name="classBits">
    /// Width of a class id, derived from the class count rather than transmitted.
    /// </param>
    public EntityDecoder(DemoSchema schema, int classBits)
    {
        ArgumentNullException.ThrowIfNull(schema);

        _schema = schema;
        _classBits = classBits;

        foreach (ServerClass serverClass in schema.ServerClasses)
        {
            _classesById[serverClass.Id] = serverClass;
        }
    }

    /// <summary>
    /// Bits the most recent snapshot's entity section occupied, before any removals.
    /// </summary>
    /// <remarks>
    /// Exposed so a re-encoder can be compared against what the decoder consumed. Comparing
    /// against the body's stated length instead conflates three different things: the entities,
    /// the removal list, and whatever the sender left after them.
    /// </remarks>
    public int EntitySectionBits { get; private set; }

    /// <summary>Bit offset each entity finished at, parallel to the decoded entities.</summary>
    /// <remarks>
    /// **Attribution, for a mismatch too small to find any other way.** When the encoder and the
    /// decoder disagree about a snapshot's width, the difference is a single number for the whole
    /// section — and a snapshot can hold three hundred entities. Subtracting consecutive entries
    /// here gives each entity's decoded width, which can be compared against re-encoding a prefix,
    /// so the disagreement narrows to one entity and then to one property.
    ///
    /// Reported as data rather than logged, like every other diagnostic in this parser: a caller
    /// that wants it can assert on it, and one that does not pays an int per entity.
    /// </remarks>
    public IReadOnlyList<int> EntityEndBits => _entityEndBits;

    private readonly List<int> _entityEndBits = [];

    /// <summary>The two per-entity baseline arrays this decoder maintains across snapshots.</summary>
    /// <remarks>
    /// The one piece of decoder state that genuinely spans snapshots, and deliberately so: the
    /// point of <c>update_baseline</c> is that a checkpoint taken now is read back later.
    /// </remarks>
    private readonly EntityBaselineSlots _baselineSlots = new();

    /// <summary>
    /// For each entering entity of the last snapshot, the per-entity baseline that applied.
    /// </summary>
    /// <remarks>
    /// **Per-snapshot scratch, cleared at the top of every <see cref="Decode"/>**, alongside
    /// <see cref="_removed"/> and <see cref="_entityEndBits"/> which work the same way.
    ///
    /// It exists because <see cref="EffectiveProperties"/> is handed one entity and the answer
    /// depends on two things only the snapshot carries — which baseline array it names, and whether
    /// it is a delta. Resolving at read time and remembering the result keeps that decision where
    /// the information is.
    ///
    /// **The class id is stored beside the properties and checked on the way out.** Without it, an
    /// entry left by one entity could be handed to a different entity in the same slot, which is
    /// the failure this whole mechanism is careful about everywhere else.
    /// </remarks>
    private readonly Dictionary<int, EntityBaselineSlots.Stored> _snapshotBaselines = [];

    /// <summary>
    /// Entity indices the most recent delta snapshot reported as removed.
    /// </summary>
    public IReadOnlyList<int> RemovedEntities => _removed;

    /// <summary>What each slot of <see cref="RemovedEntities"/> held, by slot; an empty one, which a server lists all the same, is not in it.</summary>
    private readonly Dictionary<int, int> _removedClasses = [];

    /// <summary>The slots an entity is in: entered, and neither deleted nor removed since.</summary>
    private readonly HashSet<int> _occupied = [];

    /// <summary>The class of what the last snapshot's removal list took out of a slot, which the list does not state.</summary>
    /// <param name="entityIndex">The slot.</param>
    /// <returns>Its class id; null for a slot that was empty.</returns>
    public int? RemovedClass(int entityIndex) => _removedClasses.TryGetValue(entityIndex, out int known) ? known : null;

    /// <summary>Bits a class id occupies, given how many classes the server declared.</summary>
    /// <param name="classCount">Number of networked classes.</param>
    /// <returns>The width used for class ids on the wire.</returns>
    /// <remarks>
    /// Derived, never transmitted. A wrong width here does not fail — it misreads the class of
    /// every entering entity, and therefore every property they carry.
    ///
    /// It is <c>floor(log2(count)) + 1</c>, not <c>ceil</c>. The two agree except on exact powers
    /// of two, which is why fixtures with a handful of classes cannot tell them apart — the first
    /// evidence came from a real demo, where 362 classes must be 9 bits and the ceiling form said
    /// 10. Kept as the entity decoder's own entry point because that is where callers look for it,
    /// but the implementation lives in <see cref="WireWidths.ClassId"/> so it cannot drift from
    /// the copy <c>svc_ClassInfo</c> needs.
    /// </remarks>
    public static int ClassIdBits(int classCount) => WireWidths.ClassId(classCount);

    /// <summary>Decodes one snapshot body.</summary>
    /// <param name="body">Buffer holding the body's bits, starting at bit zero.</param>
    /// <param name="header">The message header, which says how many entities to expect.</param>
    /// <param name="lengthBits">How many bits of <paramref name="body"/> the body occupies.</param>
    /// <returns>The entities this snapshot described.</returns>
    /// <exception cref="InvalidDataException">
    /// The stream desynchronised: an impossible entity index, a property index past the end of
    /// its class, or a delta for an entity that never entered.
    /// </exception>
    public IReadOnlyList<DecodedEntity> Decode(
        ReadOnlySpan<byte> body, PacketEntitiesMessage header, int lengthBits)
    {
        ArgumentNullException.ThrowIfNull(header);

        // Asked before anything is taken from it: a snapshot that goes wrong half way leaves classes behind that nothing has.
        if (_cameSince is not null && header.IsDelta && !ReadsToItsEnd(body, header, lengthBits))
        {
            throw new InvalidDataException("One recording has gone over into another here, and no class makes this snapshot read.");
        }

        BitReader reader = new(body);
        List<DecodedEntity> entities = new(header.UpdatedEntries);
        _removed.Clear();
        _removedClasses.Clear();

        // A full snapshot destroys every entity before it lists its own.
        if (!header.IsDelta)
        {
            _occupied.Clear();
        }

        _entityEndBits.Clear();
        _snapshotBaselines.Clear();

        int entityIndex = -1;

        for (int i = 0; i < header.UpdatedEntries; i++)
        {
            // Stryker disable all : a mutant that removes this statement removes the declaration
            // of 'indexPayloadBits' along with it, so its use below no longer names anything
            // (CS0103), and Safe Mode then drops every mutation in this method — B410.
            entityIndex += (int)UBitVar.Read(ref reader, out int indexPayloadBits) + 1;

            // Stryker restore all

            if (entityIndex is < 0 or >= MaxEntities)
            {
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Entity index {entityIndex} is outside 0..{MaxEntities - 1}, so the entity " +
                    $"stream has desynchronised."));

                // Stryker restore all
            }

            DecodedEntity entity = ReadEntity(ref reader, entityIndex, indexPayloadBits);

            entities.Add(entity);
            _entityEndBits.Add(reader.BitsRead);

            // What was found to be another thing did not come in play, and is no more likely for it.
            if (header.IsDelta && entity.UpdateType == EntityUpdateType.Enter && _cameSince?.Contains(entityIndex) != false)
            {
                _madeInPlay.Add(entity.ClassId);
            }

            // **Which baseline this entity actually deltas against, resolved while the snapshot is
            // still in hand.** `EffectiveProperties` is handed one entity and cannot know the named
            // slot or whether the snapshot was a delta, and both decide the answer. Recorded here
            // for the same reason `_removed` and `_entityEndBits` are: per-snapshot scratch the
            // caller reads back immediately, cleared at the top of every Decode.
            if (entity.UpdateType == EntityUpdateType.Enter &&
                _baselineSlots.For(
                    header.BaselineIndex, entityIndex, entity.ClassId, header.IsDelta)
                    is { } stored)
            {
                _snapshotBaselines[entityIndex] = stored;
            }

            // Above Valve, whose client ends here: a weapon's class the recording never gave a baseline gets one made (B1320), which a real one replaces.
            if (LacksBuffer(entity) && LostBaseline.Of(this, entity, entities, KnownBaselines()) is { } made)
            {
                _decodedBaselines[entity.ClassId] = made;

                if (_cameSince is null)
                {
                    _madeBaselines[entity.ClassId] = made;
                }

                Diagnostics.DecodeLog.Lost(
                    "entities",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{ClassName(entity.ClassId)} has no baseline in this recording; one was made of the rest, for entity {entityIndex} and all after it."));
            }
        }

        // **The other half of the pair, and it runs after every entity is read** because what gets
        // stored is the merged state of the whole snapshot, not of one entity at a time.
        if (header.UpdateBaseline)
        {
            // **`EffectiveProperties` is what the engine stores**, not the update alone: its
            // `RecvTable_MergeDeltas( table, fromBuf, update, newBuf )` merges against whichever
            // buffer the entity was decoded from, and that is the class baseline whenever no
            // per-entity slot applied. Handed as a delegate because the resolution lives here —
            // `_snapshotBaselines` is filled above and cleared on the next `Decode`.
            _baselineSlots.Update(header.BaselineIndex, entities, EffectiveProperties);
        }

        // Where the entity section ended, so an encoder can be checked against what the decoder
        // actually consumed rather than against the whole body.
        EntitySectionBits = reader.BitsRead;

        // Removals are listed only on a delta. Reading them unconditionally would consume bits
        // belonging to whatever follows a full snapshot.
        if (header.IsDelta)
        {
            ReadRemovals(ref reader, lengthBits);
        }

        return entities;
    }

    /// <summary>Re-encodes a decoded snapshot back into a <c>svc_PacketEntities</c> body.</summary>
    /// <param name="entities">The entities, in the order they were decoded.</param>
    /// <param name="removed">Entity indices the snapshot reported as removed.</param>
    /// <param name="isDelta">Whether the snapshot was a delta, which is what carries removals.</param>
    /// <param name="lengthBits">The body length to pad out to.</param>
    /// <returns>The body's bits.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="entities"/> or <paramref name="removed"/> is <c>null</c>.
    /// </exception>
    /// <remarks>
    /// **Here rather than in a class of its own, because the flattened schema is what both
    /// directions need** and a second copy of the flattening would be free to disagree with the
    /// first — which is the one mistake this code cannot afford, since the flattening order is
    /// what decides which value lands in which field.
    ///
    /// Nothing here is a guess. An entity index is a delta from the previous one, a property index
    /// likewise, and both are determined by the indices themselves; the update type, the class and
    /// the serial number are all recorded. That is what makes comparing the result against the
    /// demo a real experiment rather than a tautology: every bit written comes from a value the
    /// decoder produced, so a value it got wrong cannot come back right.
    ///
    /// The trailing padding matters more than it looks. A body is measured in bits and stated in
    /// bits, but the sender rounds, so a snapshot routinely ends a few bits early. Those bits are
    /// zeros, and the removal loop reads a clear bit as "no more removals" — which is exactly why
    /// they can be padding at all.
    /// </remarks>
    public byte[] EncodeEntities(
        IReadOnlyList<DecodedEntity> entities,
        IReadOnlyList<int> removed,
        bool isDelta,
        int lengthBits) =>
        EncodeEntities(entities, removed, isDelta, lengthBits, out _);

    /// <summary>Re-encodes a snapshot, reporting the exact bit count.</summary>
    /// <param name="entities">The entities, in the order they were decoded.</param>
    /// <param name="removed">Entity indices the snapshot reported as removed.</param>
    /// <param name="isDelta">Whether the snapshot was a delta, which is what carries removals.</param>
    /// <param name="lengthBits">The body length to pad out to.</param>
    /// <param name="bitCount">Bits written, before any padding to a byte boundary.</param>
    /// <returns>The body's bits.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="entities"/> or <paramref name="removed"/> is <c>null</c>.
    /// </exception>
    /// <remarks>
    /// The count is not recoverable from the returned array: the last byte is padded to a
    /// boundary, so a caller comparing against an original would be comparing up to seven bits of
    /// slack it invented. That slack is enough to attribute a mismatch to the wrong entity.
    /// </remarks>
    public byte[] EncodeEntities(
        IReadOnlyList<DecodedEntity> entities,
        IReadOnlyList<int> removed,
        bool isDelta,
        int lengthBits,
        out int bitCount)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(removed);

        BitWriter writer = new();
        int previousIndex = -1;

        foreach (DecodedEntity entity in entities)
        {
            UBitVar.Write(
                writer,
                (uint)(entity.EntityIndex - previousIndex - 1),
                entity.IndexPayloadBits);
            previousIndex = entity.EntityIndex;

            writer.Write((uint)entity.UpdateType, 2);

            if (entity.UpdateType == EntityUpdateType.Enter)
            {
                writer.Write((uint)entity.ClassId, _classBits)
                    .Write((uint)entity.SerialNumber, SerialNumberBits);
            }
            else if (entity.UpdateType != EntityUpdateType.Delta)
            {
                // Leave and Delete carry nothing beyond the update type itself.
                continue;
            }

            WriteProperties(writer, entity.Properties);
        }

        if (isDelta)
        {
            // Mirrors bf_write, including its refusal to write a field that will not fit. A demo
            // whose sender overflowed here has a set flag bit and nothing behind it, and
            // reproducing that is the difference between a byte-exact re-encode and one that is
            // two bits long.
            foreach (int index in removed)
            {
                writer.WriteBit(true);
                writer.Write((uint)index, RemovedIndexBits);
            }

            if (lengthBits <= 0 || writer.BitCount < lengthBits)
            {
                writer.WriteBit(false);
            }
        }

        bitCount = writer.BitCount;

        for (int bit = writer.BitCount; bit < lengthBits; bit++)
        {
            writer.WriteBit(false);
        }

        return writer.Build();
    }

    /// <summary>Encodes a property list on its own, which is what a baseline is.</summary>
    /// <param name="properties">The properties, in ascending flattened index.</param>
    /// <returns>The bytes, as <see cref="SetBaseline"/> takes them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="properties"/> is <c>null</c>.</exception>
    /// <remarks>
    /// **The inverse of what <see cref="Baseline"/> reads, and it exists so a baseline can be
    /// WRITTEN rather than only found.** An instance baseline is encoded exactly like an entity
    /// delta's property block — no separate codec — so this is the same
    /// <see cref="WriteProperties"/> the snapshot encoder uses, with nothing around it.
    ///
    /// Internal rather than public: nothing in the decode path needs it, and the one caller is a
    /// test fixture building an <c>instancebaseline</c> table. If a demo is ever written with
    /// baselines it becomes public and gains a conformance test of its own.
    /// </remarks>
    internal static byte[] EncodeProperties(IReadOnlyList<DecodedProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);

        BitWriter writer = new();
        WriteProperties(writer, properties);
        return writer.Build();
    }

    private static void WriteProperties(
        BitWriter writer, IReadOnlyList<DecodedProperty> properties)
    {
        int previous = -1;

        // A one-bit continuation flag before each property rather than a count, so the list ends
        // with a clear bit rather than being sized up front.
        foreach (DecodedProperty property in properties)
        {
            writer.WriteBit(true);
            UBitVar.Write(
                writer, (uint)(property.Index - previous - 1), property.IndexPayloadBits);
            previous = property.Index;

            WriteValue(
                writer, property.Definition, property.Value, property.CoordShape,
                property.ElementShapes);
        }

        writer.WriteBit(false);
    }

    private static void WriteValue(
        BitWriter writer, FlatProperty flat, PropertyValue value, int shape = 0,
        IReadOnlyList<int>? elementShapes = null)
    {
        SendProperty property = flat.Property;

        switch (property.Type)
        {
            case SendPropType.Int:
                SendPropEncoder.WriteInt(writer, property, value.AsInt);
                break;

            case SendPropType.Float:
                SendPropEncoder.WriteFloat(writer, property, value.AsFloat, (shape & 1) != 0);
                break;

            case SendPropType.Vector:
                SendPropEncoder.WriteVector(writer, property, value.AsVector, shape);
                break;

            case SendPropType.VectorXY:
                SendPropEncoder.WriteVectorXY(writer, property, value.AsVectorXY, shape);
                break;

            case SendPropType.String:
                SendPropEncoder.WriteString(writer, value.AsString);
                break;

            case SendPropType.Array:
                WriteArray(writer, flat, value, elementShapes);
                break;

            default:
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Property '{property.Name}' has type {property.Type}, which never appears " +
                    $"in a flattened list - DataTable properties are structure, not values."));

                // Stryker restore all
        }
    }

    private static void WriteArray(
        BitWriter writer, FlatProperty flat, PropertyValue value,
        IReadOnlyList<int>? elementShapes)
    {
        if (flat.ArrayElement is not SendProperty element)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"Array property '{flat.Property.Name}' has no element template, so its " +
                $"elements cannot be encoded."));

            // Stryker restore all
        }

        IReadOnlyList<PropertyValue> values = value.AsArray;

        // Sized from the declared maximum, exactly as on the way in - a fixed width here would be
        // right for one array and wrong for every other.
        writer.Write((uint)values.Count, ClassIdBits(flat.Property.ElementCount));

        FlatProperty elementFlat = new(element, flat.OwnerTable, null);
        for (int i = 0; i < values.Count; i++)
        {
            // **Each element has its own coordinate shape, and it must be carried.** Writing
            // shape 0 for every element re-encodes a float that arrived in one coordinate form
            // as another, which is the same width only by luck - RISKS B27, where a 16-element
            // array came out fifteen bits long.
            WriteValue(
                writer, elementFlat, values[i],
                elementShapes is not null && i < elementShapes.Count ? elementShapes[i] : 0);
        }
    }

    private DecodedEntity ReadEntity(ref BitReader reader, int entityIndex, int indexPayloadBits)
    {
        EntityUpdateType updateType = (EntityUpdateType)reader.ReadUInt32(2);

        if (updateType == EntityUpdateType.Enter)
        {
            int classId = (int)reader.ReadUInt32(_classBits);
            int serial = (int)reader.ReadUInt32(SerialNumberBits);
            _entityClasses[entityIndex] = classId;
            _occupied.Add(entityIndex);
            _cameSince?.Add(entityIndex);

            return new DecodedEntity(
                entityIndex, classId, serial, updateType,
                ReadProperties(ref reader, classId), indexPayloadBits);
        }

        if (updateType != EntityUpdateType.Delta)
        {
            // Leave and Delete carry nothing beyond the update type itself.
            _entityClasses.TryGetValue(entityIndex, out int knownClass);
            if (updateType == EntityUpdateType.Delete)
            {
                _occupied.Remove(entityIndex);
            }

            return new DecodedEntity(
                entityIndex, knownClass, 0, updateType, [], indexPayloadBits);
        }

        if (!_entityClasses.TryGetValue(entityIndex, out int existingClass))
        {
            if (UnmetPlayer(entityIndex) is { } player)
            {
                _entityClasses[entityIndex] = player;
                _occupied.Add(entityIndex);

                return new DecodedEntity(
                    entityIndex, player, 0, EntityUpdateType.Enter,
                    ReadProperties(ref reader, player), indexPayloadBits);
            }

            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"Entity {entityIndex} was updated without ever entering, so its class is " +
                $"unknown and its properties cannot be sized."));

            // Stryker restore all
        }

        // One found to be another thing than before begins anew.
        return new DecodedEntity(
            entityIndex, existingClass, 0, _foundAnew.Remove(entityIndex) ? EntityUpdateType.Enter : updateType,
            ReadProperties(ref reader, existingClass), indexPayloadBits);
    }

    /// <summary>Decodes a <c>svc_TempEntities</c> body into its effects.</summary>
    /// <param name="body">The message's body bytes.</param>
    /// <param name="count">How many effects the message declares.</param>
    /// <param name="lengthBits">The body's stated length in bits.</param>
    /// <returns>The effects, in order.</returns>
    /// <remarks>
    /// **Temp entities are entities, which is why this lives here.** Each effect is a class id and
    /// a property list read exactly as a <c>svc_PacketEntities</c> update reads one, against the
    /// same flattened schema. Explosions, tracers, impacts and shell casings all arrive this way,
    /// and until now the whole body was consumed by length and discarded — 761,828 of z1800's
    /// 1,226,354 opaque payload bits, and the single largest undeciphered part of the codec.
    ///
    /// Layout taken from <c>demostf/parser</c> rather than guessed. Two details are the ones a
    /// guess gets wrong:
    ///
    /// * the class id is stored **one higher than it is**, so a raw zero means "no class"
    /// * an effect may omit the class entirely and **repeat the previous effect's**, so a decoder
    ///   that treats each effect independently desynchronises at the second one
    ///
    /// The delay is eight bits of hundredths of a second, not a float.
    /// </remarks>
    public IReadOnlyList<DecodedTempEntity> DecodeTempEntities(
        ReadOnlySpan<byte> body, int count, int lengthBits)
    {
        BitReader reader = new(body);

        // A count byte of zero means one effect, sent reliably - not an empty message. The engine
        // spends the unused zero on the case it can infer, so a decoder that loops `count` times
        // drops a real effect and leaves the body unread with nothing reporting a problem.
        bool reliable = count == 0;
        int effectCount = reliable ? 1 : count;

        List<DecodedTempEntity> effects = new(effectCount);
        int classId = -1;
        IReadOnlyList<DecodedProperty> previous = [];

        for (int i = 0; i < effectCount; i++)
        {
            float delay = reader.ReadBit()
                ? reader.ReadUInt32(DelayBits) / DelayScale
                : 0f;

            // A class on the wire is a full update, against zero; no class is a delta against the effect before
            // (`WriteAllDeltaProps( lastEvent->pData, … )`), so its state starts from that effect's.
            bool full = reader.ReadBit();

            if (full)
            {
                // Stored one higher than the real id, so that zero can mean "unset" on the wire.
                classId = (int)reader.ReadUInt32(_classBits) - 1;
            }

            if (classId < 0)
            {
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Temp entity {i} carries no class and none preceded it, so there is no " +
                    $"schema to read its properties against."));

                // Stryker restore all
            }

            IReadOnlyList<DecodedProperty> wire = ReadProperties(ref reader, classId);
            IReadOnlyList<DecodedProperty> state = full || previous.Count == 0 ? wire : BaselineMerge.Overlay(previous, wire);

            effects.Add(new DecodedTempEntity(classId, delay, wire, reliable) { State = state });
            previous = state;
        }

        // The message states its own body length, so a correct reading lands on it. Anything else
        // means the layout above is wrong for this demo rather than the demo being damaged.
        if (reader.BitsRead > lengthBits)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"Decoding {effectCount} temp entities consumed {reader.BitsRead} bits of a stated " +
                $"{lengthBits}."));

            // Stryker restore all
        }

        return effects;
    }

    /// <summary>Re-encodes decoded temp entities back into a <c>svc_TempEntities</c> body.</summary>
    /// <param name="effects">The effects, in order.</param>
    /// <param name="reliable">Whether the message carried a single reliable effect.</param>
    /// <param name="lengthBits">The body length to pad out to.</param>
    /// <returns>The body's bits.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="effects"/> is <c>null</c>.</exception>
    /// <remarks>
    /// One guess here, and it is checked rather than trusted: the class id is written only when it
    /// differs from the previous effect's, because that is what makes a burst of the same effect
    /// cheap on the wire. Whether the sender always omits a repeat is not something the decoded
    /// values can say - a repeated class and an omitted class look identical afterwards - so the
    /// assembly writer compares the result against the demo and falls back to raw if it differs.
    /// </remarks>
    public byte[] EncodeTempEntities(
        IReadOnlyList<DecodedTempEntity> effects, bool reliable, int lengthBits)
    {
        ArgumentNullException.ThrowIfNull(effects);

        BitWriter writer = new();
        int previousClass = -1;

        foreach (DecodedTempEntity effect in effects)
        {
            if (effect.DelaySeconds == 0f)
            {
                writer.WriteBit(false);
            }
            else
            {
                writer.WriteBit(true)
                    .Write((uint)MathF.Round(effect.DelaySeconds * DelayScale), DelayBits);
            }

            if (effect.ClassId == previousClass)
            {
                writer.WriteBit(false);
            }
            else
            {
                // Stored one higher than it is, so that a raw zero can mean "no class".
                writer.WriteBit(true).Write((uint)(effect.ClassId + 1), _classBits);
                previousClass = effect.ClassId;
            }

            WriteProperties(writer, effect.Properties);
        }

        _ = reliable;

        for (int bit = writer.BitCount; bit < lengthBits; bit++)
        {
            writer.WriteBit(false);
        }

        return writer.Build();
    }

    /// <summary>Width of a temp entity's fire delay.</summary>
    private const int DelayBits = 8;

    /// <summary>The delay is sent in hundredths of a second.</summary>
    private const float DelayScale = 100f;

    private DecodedProperties ReadProperties(ref BitReader reader, int classId)
    {
        IReadOnlyList<FlatProperty> flat = FlattenedFor(classId);
        List<DecodedProperty> properties = _reading;

        // Already empty unless the last read threw part-way through a desynchronised stream.
        properties.Clear();
        int index = -1;

        // A one-bit continuation flag before each property, rather than a count. The list ends
        // when the flag is clear.
        //
        // **Read as `bf_read` reads it, for a buffer the engine decodes unchecked** (B880 review 9): `RecvTable_Decode`
        // (engine.dll x64 PE stamp `0x6AC41507`, `FUN_18018b740`) reads the flag and the index's six bits as one seven-bit
        // read, and with fewer than seven bits left it ends the list — overflowing if the flag was set. Equivalent for a
        // whole list (a set flag always has an index behind it), so it applies to that mode alone, where the stream is cut.
        const int FlagAndShortIndexBits = 7;

        while (!(reader.ZeroPastEnd && reader.BitsRemaining < FlagAndShortIndexBits) && reader.ReadBit())
        {
            // Stryker disable all : a mutant that removes this statement removes the declaration
            // of 'indexPayloadBits' along with it, so its use below no longer names anything
            // (CS0103), and Safe Mode then drops every mutation in this method — B410.
            index += (int)UBitVar.Read(ref reader, out int indexPayloadBits) + 1;

            // Stryker restore all

            // **A baseline past its class's properties ends the list, decoding what it held** (B880 review 10, Gemini):
            // `RecvTable_Decode` (`FUN_18018b740`) ends only past index 0xfff and indexes its tables unchecked below it, so the
            // engine has no defined answer for such an index and `CL_CopyNewEntity` ignores the result; the viewer stops
            // there, as it does at the end of a cut entry, rather than throw out of the packet.
            if (index < 0 || index >= flat.Count)
            {
                if (reader.ZeroPastEnd)
                {
                    break;
                }

                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Property index {index} is past the {flat.Count} properties of class " +
                    $"{classId}, so the entity stream has desynchronised."));

                // Stryker restore all
            }

            PropertyValue value = ReadValue(ref reader, flat[index], out int coordShape, out int[]? elementShapes);

            // An array over its maximum writes nothing (`ReadArray`): the held elements stand.
            if (flat[index].Property.Type == SendPropType.Array && elementShapes is null)
            {
                continue;
            }

            properties.Add(new DecodedProperty(
                index,
                flat[index],
                value,
                indexPayloadBits,
                coordShape,
                elementShapes));
        }

        // Every definition here IS flat[index], so the list is built against the class without comparing each one.
        DecodedProperties read = DecodedProperties.OfClass(flat, KeysFor(classId), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(properties));

        // **Emptied before returning, not only before the next read** (B613 review): the decoder is inside every
        // checkpoint's copy, and a list still holding the last entity's properties would be copied element by element,
        // with their element-shape arrays, at every checkpoint. Empty, its backing array is all defaults, which the next
        // checkpoint finds unchanged and shares.
        properties.Clear();
        return read;
    }

    private static PropertyValue ReadValue(
        ref BitReader reader, FlatProperty flat, out int coordShape) =>
        ReadValue(ref reader, flat, out coordShape, out _);

    private static PropertyValue ReadValue(
        ref BitReader reader, FlatProperty flat, out int coordShape, out int[]? elementShapes)
    {
        coordShape = 0;
        elementShapes = null;
        SendProperty property = flat.Property;

        switch (property.Type)
        {
            case SendPropType.Int:
                return PropertyValue.FromInt(SendPropDecoder.ReadInt(ref reader, property));

            case SendPropType.Float:
            {
                float value = SendPropDecoder.ReadFloat(ref reader, property, out bool inBounds);
                coordShape = inBounds ? 1 : 0;
                return PropertyValue.FromFloat(value);
            }

            case SendPropType.Vector:
            {
                (float x, float y, float z) =
                    SendPropDecoder.ReadVector(ref reader, property, out coordShape);
                return PropertyValue.FromVector(x, y, z);
            }

            case SendPropType.VectorXY:
            {
                (float x, float y) =
                    SendPropDecoder.ReadVectorXY(ref reader, property, out coordShape);
                return PropertyValue.FromVectorXY(x, y);
            }

            case SendPropType.String:
                return PropertyValue.FromString(SendPropDecoder.ReadString(ref reader));

            case SendPropType.Array:
                return ReadArray(ref reader, flat, out elementShapes);

            default:
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                throw new InvalidDataException(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Property '{property.Name}' has type {property.Type}, which never appears " +
                    $"in a flattened list - DataTable properties are structure, not values."));

                // Stryker restore all
        }
    }

    private static PropertyValue ReadArray(
        ref BitReader reader, FlatProperty flat, out int[]? elementShapes)
    {
        if (flat.ArrayElement is not SendProperty element)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"Array property '{flat.Property.Name}' has no element template, so its " +
                $"elements cannot be decoded."));

            // Stryker restore all
        }

        // The count is sized from the declared maximum, not transmitted at a fixed width.
        int countBits = ClassIdBits(flat.Property.ElementCount);
        int count = (int)reader.ReadUInt32(countBits);

        // **A count over the maximum decodes no element, in every packet** (B880 reviews 10 and 11), as `Array_Decode`
        // (engine.dll x64 PE stamp `0x6AC41507`, `FUN_180186120`, decompiled) does: it reads the count, hands the RAW count
        // to the RecvProp's array-length proxy (`+0x28`) if it has one, then runs the element loop only when there is no
        // RecvProp or `count <= m_nElements` (`+0x50`) — no error, and the next property is read from the bits after the
        // count. **Nothing is written** (B880 review 12, item 8): the elements already held stand, so the property is not
        // stored at all (`elementShapes` null tells the caller). Where ours differs, and why it cannot matter (D259): (1)
        // the bound is the SendProp's element count, the only table a demo carries — the client's RecvProp is compiled into
        // whichever client plays it, and TF2's match its SendProps; (2) with no RecvProp (a prop the client does not
        // receive) the engine's loop is unbounded but limited by the count's own width, while ours stops at the maximum — a
        // client that lacks the prop discards it, and the bits it consumes are the server's, which never writes past the
        // maximum (`Array_Encode`); (3) a `CUtlVector`'s length proxy resizes it to the raw count, which we do not model.
        // All three need a count the server never sends, so only a corrupt stream reaches them.
        if (count > flat.Property.ElementCount)
        {
            elementShapes = null;
            return default;
        }

        List<PropertyValue> values = new(count);
        int[] shapes = new int[count];
        FlatProperty elementFlat = new(element, flat.OwnerTable, null);

        for (int i = 0; i < count; i++)
        {
            values.Add(ReadValue(ref reader, elementFlat, out shapes[i]));
        }

        elementShapes = shapes;
        return PropertyValue.FromArray(values);
    }

    private void ReadRemovals(ref BitReader reader, int lengthBits)
    {
        // **The sender's buffer can run out mid-list, and the flag is written before the index.**
        // bf_write::WriteUBitLong refuses to write when fewer bits remain than the field needs:
        // it consumes the rest of the buffer, sets an overflow flag and writes nothing. So a body
        // can legitimately end with a set flag bit and no index behind it - the engine intended a
        // removal, ran out of room, and gave up.
        //
        // Reading an index there invents one out of unwritten buffer. It is silent: the value is
        // a plausible entity number, nothing overruns, and the only visible trace is that
        // re-encoding the message comes out two bits longer than the demo. That is how this was
        // found, and the engine's own guard says the same thing: when the bits remaining are
        // fewer than the field is wide, the write position jumps to the end of the buffer, an
        // overflow flag is raised, and no value is stored.
        //
        // The order matters and is why an earlier guard here was wrong: refusing to read the flag
        // unless a whole entry fits also discards the last legitimate removal of a body that ends
        // exactly after it.
        while (reader.BitsRead < lengthBits && reader.ReadBit())
        {
            if (lengthBits - reader.BitsRead < RemovedIndexBits)
            {
                break;
            }

            int removed = (int)reader.ReadUInt32(RemovedIndexBits);

            _removed.Add(removed);
            if (_occupied.Remove(removed))
            {
                _removedClasses[removed] = _entityClasses[removed];
            }
        }
    }

    /// <summary>Raw baseline bits per class, exactly as the string table carried them.</summary>
    private readonly Dictionary<int, byte[]> _rawBaselines = [];

    /// <summary>Decoded baselines, dropped whenever the raw bits are rewritten.</summary>
    private readonly Dictionary<int, IReadOnlyList<DecodedProperty>> _decodedBaselines = [];

    /// <summary>Records a class's baseline, as carried by the <c>instancebaseline</c> table.</summary>
    /// <param name="classId">The networked class the baseline belongs to.</param>
    /// <param name="raw">The entry's user data — an encoded property list.</param>
    /// <remarks>
    /// **Stored raw and decoded on demand**, because a demo carries a baseline for every class
    /// while a match instantiates only some of them, and one of them ran to 7,669 bytes in the
    /// corpus. The reference implementation makes the same choice for the same reason.
    ///
    /// Rewriting a baseline drops its decoded copy. Baselines are updated mid-match through
    /// <c>svc_UpdateStringTable</c>, so a memo kept against a class id would otherwise serve a
    /// stale parse for the rest of the demo.
    /// </remarks>
    public void SetBaseline(int classId, ReadOnlySpan<byte> raw)
    {
        _rawBaselines[classId] = raw.ToArray();
        _decodedBaselines.Remove(classId);

    }

    /// <summary>Forgets every class baseline, as a freshly created <c>instancebaseline</c> table holds none.</summary>
    public void ClearBaselines()
    {
        _rawBaselines.Clear();
        _decodedBaselines.Clear();
        _baselineTableCreated = true;
    }

    /// <summary>Whether the recording has created its <c>instancebaseline</c> table — every real one does.</summary>
    private bool _baselineTableCreated;

    /// <inheritdoc/>
    /// <remarks>
    /// The engine's buffer choice, as <see cref="EffectiveProperties"/> makes it: the per-entity slot the snapshot named
    /// for this class, else the class baseline — and with neither, `GetClassBaseline` fails and `CL_CopyNewEntity` ends
    /// in a fatal <c>Error</c> (engine.dll x64 PE stamp `0x6AC41507`, `FUN_180088f40`, `FUN_1800696d0`; B880 review 9).
    /// A decoder whose recording never created the table (a fixture) is not asked: no recording the engine plays lacks it.
    /// </remarks>
    public bool LacksBuffer(DecodedEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return entity.UpdateType == EntityUpdateType.Enter
            && _baselineTableCreated
            && !(_snapshotBaselines.TryGetValue(entity.EntityIndex, out EntityBaselineSlots.Stored slot) && slot.ClassId == entity.ClassId)
            && !_rawBaselines.ContainsKey(entity.ClassId)
            && !_decodedBaselines.ContainsKey(entity.ClassId);
    }

    /// <summary>The baselines made for classes the recording gave none (B1320), by class, whatever came later; of two recordings in one file, the first's.</summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<DecodedProperty>> MadeBaselines => _madeBaselines;

    private readonly Dictionary<int, IReadOnlyList<DecodedProperty>> _madeBaselines = [];

    /// <summary>The classes the recording gave a baseline, in order of their numbers.</summary>
    private int[] KnownBaselines()
    {
        int[] known = [.. _rawBaselines.Keys];
        Array.Sort(known);
        return known;
    }

    /// <summary>A class's baseline properties, or <c>null</c> if it has none.</summary>
    /// <param name="classId">The networked class.</param>
    /// <returns>The decoded properties, or <c>null</c>.</returns>
    /// <remarks>
    /// Null rather than an empty list, deliberately: "this class has no baseline" and "this
    /// class's baseline is empty" are different facts, and an entity seeded from silence that
    /// looks like a decoded answer is the harder of the two to notice.
    /// </remarks>
    public IReadOnlyList<DecodedProperty>? Baseline(int classId)
    {
        if (_decodedBaselines.TryGetValue(classId, out IReadOnlyList<DecodedProperty>? cached))
        {
            return cached;
        }

        if (!_rawBaselines.TryGetValue(classId, out byte[]? raw))
        {
            return null;
        }

        // A baseline is encoded exactly like an entity delta, so the ordinary property loop
        // reads it - no separate codec, which is the whole reason this was cheap to add.
        //
        // **A cut entry decodes as far as it goes, as the engine's does** (B880 review 9). `CL_CopyNewEntity` (engine.dll
        // x64 PE stamp `0x6AC41507`, `FUN_180088f40`) decodes the baseline with `RecvTable_Decode` (`FUN_18018b740`) and
        // ignores its result, then decodes the wire: every property read before the end stands, a read past the end is
        // `bf_read`'s 0 (`bitbuf.h:766-773`), and the list ends there. No error, no abandoned entity — so not a throw that
        // ends playback either (decode-must-be-total).
        BitReader reader = new(raw, zeroPastEnd: true);
        IReadOnlyList<DecodedProperty> decoded = ReadProperties(ref reader, classId);
        _decodedBaselines[classId] = decoded;
        return decoded;
    }

    /// <summary>
    /// An entity's full state: its class baseline overlaid with what the snapshot sent.
    /// </summary>
    /// <param name="entity">The decoded entity.</param>
    /// <returns>
    /// The merged properties for an entering entity, ordered by flattened index; the entity's
    /// own properties unchanged for every other update type, and whenever its class has no
    /// baseline.
    /// </returns>
    /// <remarks>
    /// **An entity entering the PVS is a delta against its class baseline, not against zero**, so
    /// everything equal to the baseline is omitted from the wire. The engine does this in
    /// <c>CL_CopyNewEntity</c>, which fetches the instance baseline and applies the incoming
    /// update on top of it; a client that skipped the first half would hold a partly-zero entity.
    ///
    /// This is separate from <see cref="DecodedEntity.Properties"/> rather than folded into it,
    /// and the reason is the assembler. `Properties` is what the bitstream actually carried, and
    /// re-encoding it has to reproduce the original bits — merging baseline values into it would
    /// make the writer emit properties the server never sent, so a demo would not survive a round
    /// trip. One member is wire-faithful, the other is state-faithful, and the two questions are
    /// genuinely different.
    ///
    /// **Ordered by flattened index because that is the order the wire uses**, so a merged list
    /// reads the same way an unmerged one does and a delta value replaces the baseline value at
    /// the same position rather than being appended after it.
    /// </remarks>
    public IReadOnlyList<DecodedProperty> EffectiveProperties(DecodedEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (entity.UpdateType != EntityUpdateType.Enter)
        {
            return entity.Properties;
        }

        // **The entity's OWN stored baseline first, and the class baseline only when none applies.**
        // `svc_PacketEntities` names one of two per-entity baseline arrays and periodically asks the
        // client to rebuild the other; an entity re-entering the visible set is a delta against its
        // own last checkpoint, which is how two properties can describe a door completely.
        //
        // Read against the class baseline instead — one representative entity's state, shared by
        // the whole class — those two properties leave the entity holding a stranger's values.
        // Measured on `cp_fulgur`: the BLU spawn door was created with the class baseline's model
        // index 1154 (`resupply_locker.mdl`) and its origin (3440 -2096 240), which is
        // `prop_locker_blu_5`'s world position out of the map's entity lump.
        //
        // Resolved in `Decode`, where the named slot and the delta flag are still in hand. An
        // entity with no entry — a hand-built one, or one the server has not checkpointed yet —
        // falls through to the class baseline, which is what this method always did.
        IReadOnlyList<DecodedProperty>? baseline = Baseline(entity.ClassId);

        // **One buffer is CHOSEN, exactly as the engine chooses one** — the per-entity checkpoint
        // when the snapshot named a slot holding this class, and the class baseline otherwise.
        //
        // **This briefly layered the two instead** (B248), because a checkpoint here used to be
        // stored as the bare update and so could shadow a class baseline that knew more. That was a
        // defect at the STORE, and it is fixed there now (B250): a checkpoint is written as the
        // merged state the entity was decoded to, which is what
        // `RecvTable_MergeDeltas( table, fromBuf, update, newBuf )` produces before
        // `SetEntityBaseline` in `CL_CopyNewEntity`'s tail. With the source correct, layering and
        // choosing give identical results — measured on `cp_fulgur` at tick 14000, 560 props either
        // way, the doors `kRenderNone` either way — so the divergence was removed rather than kept
        // as insurance.
        if (_snapshotBaselines.TryGetValue(entity.EntityIndex, out EntityBaselineSlots.Stored resolved)
            && resolved.ClassId == entity.ClassId)
        {
            baseline = resolved.Properties;
        }

        // Null and empty are treated alike here, unlike in Baseline itself: for this question
        // "no baseline" and "a baseline that sets nothing" produce the same merged state.
        return baseline is null || baseline.Count == 0
            ? entity.Properties
            : BaselineMerge.Overlay(baseline, entity.Properties);
    }

    /// <summary>Flattens every class now, so <see cref="FlattenedFor"/> only reads its cache from then on.</summary>
    /// <remarks>
    /// **For a decoder whose cache is shared** — every checkpoint of a play and every host resumed from one
    /// share it (D217 step 3), and two hosts decoding at once would otherwise both write one dictionary.
    /// </remarks>
    internal void FlattenEveryClass()
    {
        foreach (int classId in _classesById.Keys)
        {
            KeysFor(classId);
        }
    }

    /// <summary>The flattened property list a class's updates index into.</summary>
    /// <param name="classId">The networked class.</param>
    /// <returns>Its properties, in the order the wire numbers them.</returns>
    /// <remarks>
    /// Public because the assembly text addresses properties by index, so reading that text back
    /// means resolving an index against the same list the decoder used. Recomputing the
    /// flattening on the reading side would be a second implementation of the one thing that
    /// cannot be allowed to differ: the order decides which value lands in which field.
    /// </remarks>
    public IReadOnlyList<FlatProperty> FlattenedFor(int classId)
    {
        // Stryker disable once Block: this is a cache. Removing it recomputes the same list
        // and returns the same answer, only slower - nothing observable changes.
        if (_flattened.TryGetValue(classId, out IReadOnlyList<FlatProperty>? cached))
        {
            return cached;
        }

        // An id the schema has none of is not cached: the cache is filled for every known id before a copy shares it
        // (`FlattenEveryClass`), so a write here would race a decode on another thread holding the same cache (D284).
        if (!_classesById.TryGetValue(classId, out ServerClass found))
        {
            return [];
        }

        IReadOnlyList<FlatProperty> flat = SchemaFlattener.Flatten(_schema, found);
        _flattened[classId] = flat;
        return flat;
    }

    /// <summary>
    /// The key each of a class's flattened properties is stored under in an entity, by flattened index — one string per
    /// key for as long as this decoder lives (D217 step 4, part 3).
    /// </summary>
    /// <param name="classId">The networked class.</param>
    /// <returns>The keys, parallel to <see cref="FlattenedFor"/>.</returns>
    /// <remarks>
    /// **Scoped to the decoder**, so a corpus sweep holds one demo's keys at a time; schema-derived, so every checkpoint
    /// and window shares it (<see cref="SchemaDerived"/>) and <see cref="FlattenEveryClass"/> fills it.
    /// </remarks>
    internal string[] KeysFor(int classId)
    {
        if (_keys.TryGetValue(classId, out string[]? cached))
        {
            return cached;
        }

        // Not cached for an unknown id, as `FlattenedFor` is not.
        if (!_classesById.ContainsKey(classId))
        {
            return [];
        }

        IReadOnlyList<FlatProperty> flat = FlattenedFor(classId);
        string[] keys = new string[flat.Count];

        for (int index = 0; index < keys.Length; index++)
        {
            keys[index] = Scene.PropertyKeys.Of(flat[index]);
        }

        _keys[classId] = keys;
        return keys;
    }

    /// <summary>Each class's property keys, built once: <see cref="KeysFor"/>.</summary>
    private readonly Dictionary<int, string[]> _keys = [];

    /// <summary>The networked class's name, or an empty string if the schema has no such id.</summary>
    /// <param name="classId">The class id read from an entering entity.</param>
    /// <returns>The name, e.g. <c>CTFPlayer</c>.</returns>
    /// <remarks>
    /// Lives here rather than being threaded through every caller because the decoder already
    /// holds the schema — a class id is only ever meaningful against the schema that produced it,
    /// and passing a separate lookup alongside the decoder invites the two coming from different
    /// demos.
    ///
    /// Empty rather than a placeholder for an unknown id: the caller prints the number too, so
    /// there is nothing to invent, and a fabricated name would be indistinguishable from a real
    /// one in a trace.
    /// </remarks>
    public string ClassName(int classId) =>
        _classesById.TryGetValue(classId, out ServerClass found) ? found.ClassName : string.Empty;
}
