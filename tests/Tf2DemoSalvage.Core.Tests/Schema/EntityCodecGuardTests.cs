using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Schema;

/// <summary>
/// The structural guards in the entity codec, and what each one is guarding against.
/// </summary>
/// <remarks>
/// **These cannot be reached from a demo, and that is the point.** Every one of them fires on a
/// property definition that no schema on the wire produces — a <c>DataTable</c> in a flattened
/// list, an array with no element template. They exist because the flattener is the highest-risk
/// code here (<c>RISKS.md</c> B4): entity updates address properties by POSITION, so a flattener
/// that emitted structure where values belong would shift every index after it and read real
/// numbers into the wrong fields. Nothing about that looks wrong afterwards.
///
/// So the guard is not defensive padding; it is the flattener's contract stated where it is used.
/// A test for it has to build the impossible input by hand, which is exactly why these lines sat
/// uncovered while the decoder itself was exercised on ten demos.
///
/// <c>docs/memory/most-of-a-decoder-is-untested.md</c> is the general form: real files take one
/// path, and the branches that matter are the ones they never take.
/// </remarks>
public sealed class EntityCodecGuardTests
{
    [Test]
    public void EncodeProperties_ADataTableInAFlattenedList_SaysItIsStructureRatherThanAValue()
    {
        // A DataTable property is a link to another table — it says where properties come from,
        // not what any of them holds. Reaching the value encoder with one means the flattener kept
        // a node it should have descended through, which shifts every index after it.
        InvalidDataException failure = Should.Throw<InvalidDataException>(
            () => EntityDecoder.EncodeProperties([Property(
                new SendProperty(
                    SendPropType.DataTable, "baseplayer", 0, "DT_BasePlayer", 0f, 0f, 0, 0),
                PropertyValue.FromInt(1))]));

        failure.Message.ShouldContain("baseplayer");
        failure.Message.ShouldContain("structure, not values");
    }

    [Test]
    public void EncodeProperties_AnArrayWithNoElementTemplate_SaysItCannotBeEncoded()
    {
        // **An array's width lives in its element template, not in the array property.** Without
        // it there is no way to know how many bits each element takes — and guessing would write a
        // body that decodes as the right count of the wrong numbers.
        InvalidDataException failure = Should.Throw<InvalidDataException>(
            () => EntityDecoder.EncodeProperties([Property(
                new SendProperty(SendPropType.Array, "m_iTeam", 0, "", 0f, 0f, 0, 4),
                PropertyValue.FromArray([PropertyValue.FromInt(2)]),
                element: null)]));

        failure.Message.ShouldContain("m_iTeam");
        failure.Message.ShouldContain("no element template");
    }

    [Test]
    public void EncodeProperties_AnArrayWithATemplate_StillEncodes()
    {
        // **The sensitivity control for the pair above.** An EncodeProperties that threw on every
        // array would satisfy the second test while breaking every player resource in the corpus.
        byte[] encoded = EntityDecoder.EncodeProperties([Property(
            new SendProperty(SendPropType.Array, "m_iTeam", 0, "", 0f, 0f, 0, 4),
            PropertyValue.FromArray([PropertyValue.FromInt(2), PropertyValue.FromInt(3)]),
            element: new SendProperty(SendPropType.Int, "000", 0, "", 0f, 0f, 3, 0))]);

        encoded.ShouldNotBeEmpty();
    }

    [Test]
    public void DecodeTempEntities_ABodyLongerThanTheStatedLength_SaysWhatItConsumed()
    {
        // **The message states its own length, so a correct reading lands on it.** Reading past it
        // means the layout is wrong for this demo rather than the demo being damaged, and the
        // numbers are what tell the two apart — so the message carries both.
        DemoSchema schema = SyntheticPlayer.SchemaWithProp();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        byte[] body = decoder.EncodeTempEntities(
            [new DecodedTempEntity(SyntheticPlayer.PropClassId, 0f, [])],
            reliable: false,
            lengthBits: 0);

        InvalidDataException failure = Should.Throw<InvalidDataException>(
            () => decoder.DecodeTempEntities(body, count: 1, lengthBits: 1));

        failure.Message.ShouldContain("stated 1");
    }

    [Test]
    public void DecodeTempEntities_ABodyOfItsStatedLength_IsAccepted()
    {
        // The control again: an overrun check that fired unconditionally would look identical from
        // the test above and would refuse every effect in every demo.
        DemoSchema schema = SyntheticPlayer.SchemaWithProp();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        byte[] body = decoder.EncodeTempEntities(
            [new DecodedTempEntity(SyntheticPlayer.PropClassId, 0f, [])],
            reliable: false,
            lengthBits: 0);

        decoder.DecodeTempEntities(body, count: 1, lengthBits: body.Length * 8)
            .ShouldHaveSingleItem().ClassId.ShouldBe(SyntheticPlayer.PropClassId);
    }

    /// <remarks>
    /// **In a BASELINE the engine's answer stands instead** (B880 review 10, Gemini): `Array_Decode` (engine.dll x64 PE
    /// stamp `0x6AC41507`, `FUN_180186120`) runs its element loop only for a count within `m_nElements` and raises nothing,
    /// and `CL_CopyNewEntity` ignores the baseline decode's result — so the array decodes empty and the build goes on.
    /// The guard below is the live packet's.
    /// </remarks>
    [Test]
    public void Baseline_AnArrayLongerThanItsDefinitionAllows_DecodesNoElement()
    {
        EntityDecoder decoder = ArrayDecoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ArrayClassId);

        decoder.SetBaseline(ArrayClassId, EntityDecoder.EncodeProperties(
        [
            new DecodedProperty(0, flat[0], PropertyValue.FromArray([.. Enumerable.Range(1, 5).Select(value => PropertyValue.FromInt(value))])),
        ]));

        // Nothing written for the array (B880 review 12, item 8); what follows is read from the element bits, as the
        // engine reads it, so whatever they spell may be listed after.
        decoder.Baseline(ArrayClassId).ShouldNotBeNull().ShouldNotContain(property => property.Definition.Property.Name == "m_iTeam");
    }

    /// <summary>
    /// **The engine reads on from right after the count, and writes nothing** (B880 review 12, item 8): `Array_Decode`
    /// (`FUN_180186120`) skips the element loop for a count over `m_nElements`, so the next property's index and value
    /// come from the bits after the count, and the array keeps the elements it held. Built from a body with an empty
    /// array then <c>m_iNext</c> 77, whose 3-bit count (found as the first bit that differs from the same body with one
    /// element) is set to 5: the decode lists <c>m_iNext</c> 77 alone.
    /// </summary>
    [Test]
    public void Decode_AnArrayLongerThanItsDefinitionAllows_ReadsTheNextPropertyAndWritesNothing()
    {
        EntityDecoder decoder = ArrayDecoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ArrayClassId);

        byte[] Encode(int elements, out int bits) => decoder.EncodeEntities(
            [new DecodedEntity(1, ArrayClassId, 1, EntityUpdateType.Enter,
            [
                new DecodedProperty(0, flat[0], PropertyValue.FromArray([.. Enumerable.Repeat(PropertyValue.FromInt(0), elements)])),
                new DecodedProperty(1, flat[1], PropertyValue.FromInt(77)),
            ])],
            [], isDelta: true, 0, out bits);

        byte[] packet = Encode(0, out int length);
        byte[] oneElement = Encode(1, out _);
        int count = Enumerable.Range(0, length).First(bit => Bit(packet, bit) != Bit(oneElement, bit));

        // 5 = 0b101, least significant bit first, as `bf_write` writes it.
        packet[count >> 3] |= (byte)(1 << (count & 7));
        packet[(count + 2) >> 3] |= (byte)(1 << ((count + 2) & 7));
        PacketEntitiesMessage header = new(
            MaxEntries: 64, IsDelta: true, DeltaFromTick: 0, BaselineIndex: false, UpdatedEntries: 1, LengthBits: length,
            UpdateBaseline: false, Body: packet);

        DecodedProperty only = decoder.Decode(packet, header, length).ShouldHaveSingleItem().Properties.ShouldHaveSingleItem();
        (only.Definition.Property.Name, only.Value.AsInt).ShouldBe(("m_iNext", 77));

        static int Bit(byte[] bytes, int bit) => (bytes[bit >> 3] >> (bit & 7)) & 1;
    }

    [Test]
    public void Decode_ALivePacketsArrayLongerThanItsDefinitionAllows_DecodesNoElement()
    {
        // **An array's count is sized from its declared maximum, not sent at a fixed width**, so a count larger than the
        // maximum still fits in the field — 5 in a 3-bit count for a four-element array.
        //
        // **In a live packet too the engine decodes no element and raises nothing** (B880 review 11, item 10):
        // `Array_Decode` (engine.dll x64 PE stamp `0x6AC41507`, `FUN_180186120`) runs its loop only for a count within
        // `m_nElements`, then reads the next property from the bits after the count. The elements written here are zeros,
        // so the first is a clear continuation flag and the list ends where the engine's would. Encoded through the writer,
        // which takes the caller's word for the count — a body a buggy sender could genuinely produce.
        EntityDecoder decoder = ArrayDecoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ArrayClassId);

        DecodedEntity entering = new(
            1, ArrayClassId, 1, EntityUpdateType.Enter,
            [new DecodedProperty(0, flat[0], PropertyValue.FromArray([.. Enumerable.Repeat(PropertyValue.FromInt(0), 5)]))]);
        byte[] packet = decoder.EncodeEntities([entering], [], isDelta: true, 0, out int bits);
        PacketEntitiesMessage header = new(
            MaxEntries: 64, IsDelta: true, DeltaFromTick: 0, BaselineIndex: false, UpdatedEntries: 1, LengthBits: bits,
            UpdateBaseline: false, Body: packet);

        decoder.Decode(packet, header, bits).ShouldHaveSingleItem().Properties.ShouldBeEmpty("nothing written (item 8)");
    }

    [Test]
    public void Decode_AnArrayOfTheLengthItsDefinitionAllows_IsAccepted()
    {
        // The control: a guard that refused every array would satisfy the test above and break the
        // player resource, which is where team and class live for every modern demo.
        EntityDecoder decoder = ArrayDecoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ArrayClassId);

        byte[] body = EntityDecoder.EncodeProperties(
        [
            new DecodedProperty(
                0,
                flat[0],
                PropertyValue.FromArray(
                    [PropertyValue.FromInt(1), PropertyValue.FromInt(2)])),
        ]);

        decoder.SetBaseline(ArrayClassId, body);

        decoder.Baseline(ArrayClassId).ShouldNotBeNull()
            .ShouldHaveSingleItem().Value.AsArray.Count.ShouldBe(2);
    }

    /// <summary>Class id of the array-bearing class below.</summary>
    private const int ArrayClassId = 0;

    /// <summary>Flag marking the element template that precedes an array property.</summary>
    /// <remarks>
    /// <c>SPROP_INSIDEARRAY</c>. Source emits the template as an ordinary property immediately
    /// before the array and marks it with this, which is how the flattener tells the two apart —
    /// the template is skipped in its own right and attached to the array that follows it.
    /// </remarks>
    private const int InsideArray = 1 << 8;

    /// <summary>A decoder whose one class carries a four-element array.</summary>
    private static EntityDecoder ArrayDecoder()
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_Test", NeedsDecoder: true,
                [
                    new SendProperty(
                        SendPropType.Int, "000", InsideArray, "", 0f, 0f, 8, 0),
                    new SendProperty(SendPropType.Array, "m_iTeam", 0, "", 0f, 0f, 0, 4),
                    new SendProperty(SendPropType.Int, "m_iNext", 0, "", 0f, 0f, 8, 0),
                ]),
            ],
            [new ServerClass(ArrayClassId, "CTest", "DT_Test")]);

        return new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
    }

    /// <summary>One decoded property standing on a definition built by hand.</summary>
    private static DecodedProperty Property(
        SendProperty definition, PropertyValue value, SendProperty? element = null) =>
        new(0, new FlatProperty(definition, "DT_Test", element), value);
}
