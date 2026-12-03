using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>An entity's <c>m_AnimOverlay</c> layers, read from its path-shaped state keys.</summary>
/// <remarks>
/// **Written to pin behaviour before B407's rewrite** of the reader, which allocated a string per property per call — 98 GB of
/// them across one f12 load. The fixture mirrors the real vector shape (`_ST_` / `lengthproxy` / numbered elements, all
/// referencing one element table), because the reader rides on that shape.
/// </remarks>
public sealed class AnimationLayerStateTests
{
    private const int ClassId = 0;
    private const int EntityIndex = 1;
    private const int Serial = 3;

    /// <summary>Every element's `m_flPrevCycle` in the fixture.</summary>
    private const float PrevCycle = 0.05f;

    [Test]
    public void AnimationLayers_TwoLayersOutOfOrder_ComeBackSortedByOrder()
    {
        EntityState state = Apply(
            length: 2,
            (0, Sequence: 7, Cycle: 0.25f, Weight: 1f, Order: 1),
            (1, Sequence: 9, Cycle: 0.5f, Weight: 0.75f, Order: 0));

        IReadOnlyList<SceneAnimationLayer> layers = state.AnimationLayers();

        layers.Count.ShouldBe(2);
        layers[0].ShouldBe(new SceneAnimationLayer(0, 9, 0.5f, 0.75f, Element: 1, PrevCycle: 0.05f));
        layers[1].ShouldBe(new SceneAnimationLayer(1, 7, 0.25f, 1f, Element: 0, PrevCycle: 0.05f));
    }

    /// <summary>
    /// **Every element, unused ones included** (B876): the engine keeps one interpolated variable per element
    /// (`c_baseanimatingoverlay.cpp:103-108`) whatever its order says, so an element at order 15 is still element 0 of the
    /// vector, with its own prev cycle.
    /// </summary>
    [Test]
    public void AnimationLayerElements_AnUnusedSlot_IsKeptAtItsElement()
    {
        EntityState state = Apply(
            length: 2,
            (0, Sequence: 7, Cycle: 0.25f, Weight: 1f, Order: 15),
            (1, Sequence: 9, Cycle: 0.5f, Weight: 0.75f, Order: 2));

        state.AnimationLayerElements().ShouldBe(
        [
            new SceneAnimationLayer(15, 7, 0.25f, 1f, Element: 0, PrevCycle: 0.05f),
            new SceneAnimationLayer(2, 9, 0.5f, 0.75f, Element: 1, PrevCycle: 0.05f),
        ]);
    }

    /// <summary>
    /// **Two elements claiming one order: the lower element is drawn** — `AccumulateLayers` gives the slot to the first
    /// and rewrites the other's order to `MAX_OVERLAYS` (`c_baseanimatingoverlay.cpp:313-321`).
    /// </summary>
    [Test]
    public void AnimationLayers_TwoElementsSharingAnOrder_KeepsTheLowerElement()
    {
        EntityState state = Apply(
            length: 2,
            (0, Sequence: 7, Cycle: 0f, Weight: 1f, Order: 1),
            (1, Sequence: 9, Cycle: 0f, Weight: 1f, Order: 1));

        state.AnimationLayers().ShouldHaveSingleItem().Sequence.ShouldBe(7);
    }

    [Test]
    public void AnimationLayers_AnElementPastTheLength_IsAStaleSlot()
    {
        EntityState state = Apply(
            length: 1,
            (0, Sequence: 7, Cycle: 0.25f, Weight: 1f, Order: 0),
            (1, Sequence: 9, Cycle: 0.5f, Weight: 0.75f, Order: 1));

        state.AnimationLayers().ShouldHaveSingleItem().Sequence.ShouldBe(7);
    }

    [Test]
    public void AnimationLayers_AnOrderAtMaxOverlays_IsNoLayer()
    {
        // `if (m_AnimOverlay[i].m_nOrder < MAX_OVERLAYS)` — fifteen marks an unused slot.
        EntityState state = Apply(
            length: 2,
            (0, Sequence: 7, Cycle: 0f, Weight: 1f, Order: 15),
            (1, Sequence: 9, Cycle: 0f, Weight: 1f, Order: 2));

        state.AnimationLayers().ShouldHaveSingleItem().Order.ShouldBe(2);
    }

    /// <summary>
    /// **What a delta carried, from the decoder's own list** (B876 review 1, B885): element 1's weight and nothing else,
    /// a re-sent equal value as much as a change — field 3 of element 1, the bit the track writes from.
    /// </summary>
    [Test]
    public void AnimationSentBy_ADeltaCarryingOneLayerWeight_MarksThatFieldAlone()
    {
        EntityDecoder decoder = Decoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ClassId);
        DecodedEntity delta = new(
            EntityIndex, ClassId, 0, EntityUpdateType.Delta, [At(flat, "m_flWeight", 1, PropertyValue.FromFloat(1f))]);

        AnimationSent sent = EntityState.AnimationSentBy(delta);

        sent.Layer(1, 3).ShouldBeTrue();
        sent.Layers.ShouldBe(UInt128.One << ((1 * AnimationSent.LayerFields) + 3));
        sent.Controllers.ShouldBe(0);
    }

    /// <summary>**An `Enter` writes every field** — it decodes from a baseline (`EntityStateTable.Apply`).</summary>
    [Test]
    public void AnimationSentBy_AnEnter_IsEverything()
    {
        EntityState.AnimationSentBy(new DecodedEntity(EntityIndex, ClassId, Serial, EntityUpdateType.Enter, []))
            .ShouldBe(AnimationSent.Everything);
    }

    /// <summary>
    /// **A controller element sets its own bit** (review 2): controller 1 carried is bit 1 and nothing else — the positive
    /// case of `NoteSent`'s controller arm.
    /// </summary>
    [Test]
    public void AnimationSentBy_ADeltaCarryingController1_MarksThatBitAlone()
    {
        AnimationSent sent = EntityState.AnimationSentBy(AnimationDelta(("m_flEncodedController", "001", PropertyValue.FromFloat(0.5f))));

        sent.Controllers.ShouldBe(0b10);
        sent.Layers.ShouldBe(UInt128.Zero);
        (sent.Cycle, sent.AnimationTime, sent.PoseParameters).ShouldBe((false, false, 0));
    }

    /// <summary>**The ordinal is three digits** (`IndexOfController`): an element named `0001` is not controller 1.</summary>
    [Test]
    public void AnimationSentBy_AFourDigitOrdinal_IsNoController()
    {
        EntityState.AnimationSentBy(AnimationDelta(("m_flEncodedController", "0001", PropertyValue.FromFloat(0.5f))))
            .Controllers.ShouldBe(0);
    }

    /// <summary>**The cycle, a pose parameter and the animation time** each set their own mark (review 2).</summary>
    [Test]
    public void AnimationSentBy_ACyclePoseParameterAndAnimationTime_MarksEach()
    {
        AnimationSent sent = EntityState.AnimationSentBy(AnimationDelta(
            ("DT_AnimTimeMustBeFirst", "m_flAnimTime", PropertyValue.FromInt(3)),
            ("m_flPoseParameter", "001", PropertyValue.FromFloat(0.5f)),
            ("DT_ServerAnimationData", "m_flCycle", PropertyValue.FromFloat(0.5f))));

        (sent.Cycle, sent.AnimationTime, sent.PoseParameters, sent.Controllers).ShouldBe((true, true, 0b10, 0));
    }

    /// <summary>
    /// **Both list shapes answer alike**: the decoder's own <see cref="DecodedProperties"/> (read by key) and a plain list
    /// (read through each property's definition) — the same delta, the same marks.
    /// </summary>
    [Test]
    public void AnimationSentBy_ADecodedPropertiesList_AnswersAsAPlainListDoes()
    {
        DecodedEntity plain = AnimationDelta(
            ("m_flEncodedController", "000", PropertyValue.FromFloat(0.5f)),
            ("DT_ServerAnimationData", "m_flCycle", PropertyValue.FromFloat(0.5f)));
        DecodedEntity decoded = new(
            plain.EntityIndex, plain.ClassId, 0, EntityUpdateType.Delta, new DecodedProperties([.. plain.Properties]));

        AnimationSent fromPlain = EntityState.AnimationSentBy(plain);

        fromPlain.ShouldBe(new AnimationSent(1, UInt128.Zero) { Cycle = true });
        EntityState.AnimationSentBy(decoded).ShouldBe(fromPlain);
    }

    /// <summary>
    /// **Only a carried animation time is converted** (review 2; `RecvProxy_AnimTime` runs for a property the delta
    /// carries, <c>c_baseentity.cpp:316</c>): stated as 1230 at server tick 1234 (base 1200), then a delta at 1305 — base
    /// 1300 — carrying only the cycle keeps 1230. Re-decoding the retained offset against the new base read 1330, a change
    /// the engine never sees, and a latch. The control: the same offset carried at 1305 does decode to 1330.
    /// </summary>
    [TestCase(false, 1230)]
    [TestCase(true, 1330)]
    public void Apply_ABaseRolloverWithTheAnimationTimeCarriedOrNot_ConvertsOnlyACarriedOne(bool carried, int expected)
    {
        EntityDecoder decoder = AnimationDecoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ClassId);
        int offset = (1230 - EntityState.NetworkBase(1234, EntityIndex)) & 0xff;
        EntityStateTable table = new(decoder) { PacketTick = 1234 };

        table.Apply(new DecodedEntity(
            EntityIndex, ClassId, Serial, EntityUpdateType.Enter, [Named(flat, "DT_AnimTimeMustBeFirst", "m_flAnimTime", PropertyValue.FromInt(offset))]));

        table.PacketTick = 1305;

        List<DecodedProperty> delta = [Named(flat, "DT_ServerAnimationData", "m_flCycle", PropertyValue.FromFloat(0.5f))];

        if (carried)
        {
            delta.Insert(0, Named(flat, "DT_AnimTimeMustBeFirst", "m_flAnimTime", PropertyValue.FromInt(offset)));
        }

        table.Apply(new DecodedEntity(EntityIndex, ClassId, 0, EntityUpdateType.Delta, delta));
        table.TryGet(EntityIndex, out EntityState? state).ShouldBeTrue();

        state.AnimatedAtTick.ShouldBe(expected);
    }

    /// <summary>A delta carrying these (table, property) values of the animation fixture, in schema order.</summary>
    private static DecodedEntity AnimationDelta(params (string Table, string Name, PropertyValue Value)[] carried)
    {
        IReadOnlyList<FlatProperty> flat = AnimationDecoder().FlattenedFor(ClassId);
        List<DecodedProperty> properties = [.. carried.Select(entry => Named(flat, entry.Table, entry.Name, entry.Value))];

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedEntity(EntityIndex, ClassId, 0, EntityUpdateType.Delta, properties);
    }

    /// <summary>The property of a table by name.</summary>
    private static DecodedProperty Named(IReadOnlyList<FlatProperty> flat, string table, string name, PropertyValue value)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal) &&
                string.Equals(flat[index].OwnerTable, table, StringComparison.Ordinal))
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"the animation fixture has no {table}.{name}");
    }

    /// <summary>The animation fields an animating entity sends: the time, the cycle, controllers and pose parameters.</summary>
    private static EntityDecoder AnimationDecoder()
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_AnimTimeMustBeFirst", NeedsDecoder: false,
                [
                    new SendProperty(SendPropType.Int, "m_flAnimTime", 1, string.Empty, 0f, 0f, 8, 0),
                ]),
                new SendTable("DT_ServerAnimationData", NeedsDecoder: false,
                [
                    new SendProperty(SendPropType.Float, "m_flCycle", 1, string.Empty, 0f, 1f, 11, 0),
                ]),
                new SendTable("m_flEncodedController", NeedsDecoder: false,
                [
                    new SendProperty(SendPropType.Float, "000", 1, string.Empty, 0f, 1f, 11, 0),
                    new SendProperty(SendPropType.Float, "001", 1, string.Empty, 0f, 1f, 11, 0),
                    new SendProperty(SendPropType.Float, "0001", 1, string.Empty, 0f, 1f, 11, 0),
                ]),
                new SendTable("m_flPoseParameter", NeedsDecoder: false,
                [
                    new SendProperty(SendPropType.Float, "000", 1, string.Empty, 0f, 1f, 11, 0),
                    new SendProperty(SendPropType.Float, "001", 1, string.Empty, 0f, 1f, 11, 0),
                ]),
                new SendTable("DT_Animating", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "m_flEncodedController", 1, "m_flEncodedController", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                ]),
            ],
            [new ServerClass(ClassId, "CAnimating", "DT_Animating")]);

        return new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
    }

    /// <summary>Applies one Enter carrying the given layers, and the vector's length.</summary>
    private static EntityState Apply(
        int length, params (int Element, int Sequence, float Cycle, float Weight, int Order)[] layers)
    {
        EntityDecoder decoder = Decoder();
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(ClassId);
        List<DecodedProperty> properties = [At(flat, "lengthprop15", 0, PropertyValue.FromInt(length))];

        foreach ((int element, int sequence, float cycle, float weight, int order) in layers)
        {
            properties.Add(At(flat, "m_nSequence", element, PropertyValue.FromInt(sequence)));
            properties.Add(At(flat, "m_flCycle", element, PropertyValue.FromFloat(cycle)));
            properties.Add(At(flat, "m_flWeight", element, PropertyValue.FromFloat(weight)));
            properties.Add(At(flat, "m_nOrder", element, PropertyValue.FromInt(order)));
            properties.Add(At(flat, "m_flPrevCycle", element, PropertyValue.FromFloat(PrevCycle)));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        EntityStateTable table = new(decoder);
        table.Apply(new DecodedEntity(EntityIndex, ClassId, Serial, EntityUpdateType.Enter, properties));
        table.TryGet(EntityIndex, out EntityState? state).ShouldBeTrue();

        return state;
    }

    /// <summary>The Nth occurrence of a property name — the element, since one vector holds every occurrence.</summary>
    private static DecodedProperty At(IReadOnlyList<FlatProperty> flat, string name, int element, PropertyValue value)
    {
        int seen = 0;

        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal) && seen++ == element)
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema has no occurrence {element} of {name}");
    }

    private static EntityDecoder Decoder()
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_Animationlayer", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "m_nSequence", 1, string.Empty, 0f, 0f, 11, 0),
                    new SendProperty(SendPropType.Float, "m_flCycle", 1, string.Empty, 0f, 1f, 11, 0),
                    new SendProperty(SendPropType.Float, "m_flWeight", 1, string.Empty, 0f, 1f, 11, 0),
                    new SendProperty(SendPropType.Int, "m_nOrder", 1, string.Empty, 0f, 0f, 5, 0),
                    new SendProperty(SendPropType.Float, "m_flPrevCycle", 1, string.Empty, 0f, 1f, 11, 0),
                ]),
                new SendTable("_LPT_m_AnimOverlay_15", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "lengthprop15", 1, string.Empty, 0f, 0f, 4, 0),
                ]),
                new SendTable("_ST_m_AnimOverlay_15", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "lengthproxy", 1, "_LPT_m_AnimOverlay_15", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "000", 1, "DT_Animationlayer", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "001", 1, "DT_Animationlayer", 0f, 0f, 0, 0),
                ]),
                new SendTable("DT_OverlayVars", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.DataTable, "m_AnimOverlay", 1, "_ST_m_AnimOverlay_15", 0f, 0f, 0, 0),
                ]),
                new SendTable("DT_Thing", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                    new SendProperty(SendPropType.DataTable, "overlay_vars", 1, "DT_OverlayVars", 0f, 0f, 0, 0),
                ]),
            ],
            [new ServerClass(ClassId, "CThing", "DT_Thing")]);

        return new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
    }
}
