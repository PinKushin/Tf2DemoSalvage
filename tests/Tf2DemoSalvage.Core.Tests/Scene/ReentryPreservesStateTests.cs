using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// An entity that leaves the visible set and comes back is the SAME entity.
/// </summary>
/// <remarks>
/// **Found from the owner's description, which named the shape exactly**: *"the things are showing
/// up at tick 0, but immedietly dissapearing when you hit play"*. A value that is present when an
/// entity enters and gone shortly after is not a value that never arrived — and two earlier
/// readings had concluded the second.
///
/// Measured on `cp_fulgur`, watching one spawn-door prop across the whole recording:
///
/// <code>
///   tick  9781: Enter, serial 91, 11 properties, moveparent 1587610
///   tick  9860: Leave
///   tick 14180: Enter, serial 91,  0 properties, moveparent not in this update
///   tick 14635: Leave
///   tick 15059: Enter, serial 91,  0 properties
/// </code>
///
/// **Same serial, zero properties.** `EntityStateTable.Apply` gets that right — a matching serial
/// keeps the existing state rather than building a new one — and then hands the update to
/// <c>EffectiveProperties</c>, which merges the class baseline for EVERY <c>Enter</c>. So the
/// accumulated state is overwritten by defaults the moment an entity re-enters the potentially
/// visible set, and a prop that has been parented since tick 9781 becomes unparented at 14180.
///
/// **The baseline belongs to CREATION, not to visibility.** `EffectiveProperties`' own remarks say
/// so — *"the engine merges the baseline in CL_CopyNewEntity before the entity exists at all"* —
/// and an entity that already exists has passed that point. An `Enter` carrying ZERO properties is
/// unreadable any other way: as "rebuild from baseline" it would mean the server discarding
/// everything it knows about a live, unchanged entity; as "this is visible again, nothing has
/// changed" it is exactly what a delta-compressed protocol should send.
///
/// **This is not a door bug.** It is every entity that leaves and re-enters the PVS — which on a
/// point-of-view recording is most of the map, repeatedly. Team, skin, parent, render mode and
/// anything else sent once are all reset to defaults each time.
/// </remarks>
public sealed class ReentryPreservesStateTests
{
    /// <summary><c>INVALID_NETWORKED_EHANDLE_VALUE</c> — 21 bits of ones, the "no parent" value.</summary>
    /// <remarks>
    /// Zero is NOT it: a handle of zero masks to slot 0, a real entity. That is the trap
    /// `EntityState.Slot` documents — masking before testing turns "no owner" into "owned by
    /// entity 2047" — and it caught this fixture on its first run.
    /// </remarks>
    private const int NoParent = (1 << 21) - 1;

    /// <summary>The class every entity here belongs to.</summary>
    private const int ClassId = 0;

    [Test]
    public void Apply_AnEntityReenteringWithTheSameSerial_KeepsWhatItAlreadyKnew()
    {
        // The measured sequence, reduced: a full enter, a leave, then an enter carrying nothing.
        //
        // **The outcome this asserts has not changed; the MECHANISM it models has** (B245). The
        // parent survives because the entity is decoded against its OWN checkpoint — the per-entity
        // baseline slot the snapshot names — and not because the reader kept what it had.
        // `CL_CopyNewEntity`, read out of `engine.dll`, prefers exactly that:
        //
        //     if ( !asDelta || (stored = LookupEntityBaseline(...)) == NULL
        //                   || stored->classId != thisClass )
        //         GetClassBaseline( classId, ... );        // fatal if missing
        //     else
        //         use stored;
        //
        // The fixture used to supply only a CLASS baseline, which is the one case where the parent
        // is genuinely lost — `CDynamicProp`'s real class baseline declares
        // `moveparent = 2097151`, the invalid-handle sentinel, which is precisely how B231's gate
        // came off its door. Modelling the checkpoint is what makes this test describe the
        // protocol rather than our old workaround.
        EntityStateTable table = new(
            new CheckpointingBaselines([Property("moveparent", NoParent)]));

        table.Apply(Enter(serial: 91, Property("moveparent", 1587610)));
        table.Apply(Leave(serial: 0));
        table.Apply(Enter(serial: 91));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        state.Attachment().ShouldBe(
            410,
            "the server checkpointed this entity WITH its parent, and that is what it re-enters against");
    }

    [Test]
    public void Apply_AnEntityReenteringAgainstOnlyItsClassBaseline_TakesTheClassBaselineValue()
    {
        // **The control, and it is the case B231 measured.** With no per-entity checkpoint — a full
        // snapshot, or an entity the server has not checkpointed for this client — the class
        // baseline is what applies, and a class baseline is one representative entity's state
        // rather than a table of defaults. For `CDynamicProp` on `cp_fulgur` that means
        // `moveparent = 2097151`: no parent.
        //
        // Without this case, "re-entry uses the checkpoint" and "re-entry keeps whatever we had"
        // predict the same observation, and the test above cannot tell them apart.
        EntityStateTable table = new(Baselines(Property("moveparent", NoParent)));

        table.Apply(Enter(serial: 91, Property("moveparent", 1587610)));
        table.Apply(Leave(serial: 0));
        table.Apply(Enter(serial: 91));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        state.Attachment().ShouldBeNull(
            "the class baseline says no parent, and with no checkpoint that is what it decodes against");
    }

    [Test]
    public void Apply_AnEntityReenteringWithADifferentSerial_TakesTheBaseline()
    {
        // **The control, and the reason the fix is not simply 'never merge on re-enter'.** A
        // different serial in the same slot is a DIFFERENT entity, and merging into the old one
        // leaves the newcomer holding whichever properties it has not happened to resend — the
        // failure `EntityStateTable` already documents as a player wearing the previous occupant's
        // team.
        EntityStateTable table = new(Baselines(Property("moveparent", NoParent)));

        table.Apply(Enter(serial: 91, Property("moveparent", 1587610)));
        table.Apply(Leave(serial: 0));
        table.Apply(Enter(serial: 92));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        state.Attachment().ShouldBeNull(
            "a new occupant of the slot starts from its class baseline, not from its predecessor");
    }

    [Test]
    public void Apply_TheFirstEnter_StillTakesTheBaseline()
    {
        // **The other control, and it is the case the baseline merge exists for** (B132). An entity
        // whose whole state IS its baseline — a fog controller entering once with fifteen
        // properties, none of them on the wire — must still receive them. A fix that stopped
        // merging on creation would trade this defect for that one.
        EntityStateTable table = new(Baselines(Property("m_nRenderMode", 10)));

        table.Apply(Enter(serial: 91));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        state.RenderMode().ShouldBe(
            10, "an entity being created has nothing but its baseline to be built from");
    }

    [Test]
    public void Apply_AnUpdateThatIsNotAnEnter_NeverTakesTheBaseline()
    {
        // A delta is a delta against what the entity already is, and merging a baseline into one
        // would undo every value the entity has been sent since it entered. Asserted because the
        // fix touches the branch that decides this.
        EntityStateTable table = new(Baselines(Property("moveparent", NoParent)));

        table.Apply(Enter(serial: 91, Property("moveparent", 1587610)));
        table.Apply(Delta(serial: 91, Property("m_nRenderMode", 3)));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        state.Attachment().ShouldBe(410);
        state.RenderMode().ShouldBe(3);
    }

    /// <summary>
    /// **A re-entry keeps every property its held baseline and its wire both omit** (B880 review 7, B895), one case per
    /// field kind B880 reads or B245 measured. Read in the installed engine.dll (x64, PE stamp `0x6AC41507`):
    /// `CL_CopyNewEntity` (`FUN_180088f40`) keeps a same-serial object and decodes the chosen baseline and the wire into
    /// it with `RecvTable_Decode` (`FUN_18018b740`), which writes only the indices its buffer names — no zeroing pass.
    /// The control is the same `Enter` with a new serial: a new object, zeroed, so the field is unknown. Review 7 forgot
    /// on a baseline this reader "did not hold" (B896) as well; through the demo's route every `Enter` has one (B880
    /// review 8), and the engine forgets on none.
    ///
    /// **And `IsNoInterpolationFrame()` follows what is kept** (B880 review 8, the cavecrew reviewer): the old parity is
    /// copied before the update (`c_baseentity.cpp:2198`), so a kept 2 against a kept 2 is no frame, and a new object's
    /// first sighting is none either (B346). An `Old` taken from the held value before a forget, against a forgotten
    /// current, would read a snap.
    /// </summary>
    /// <param name="table">The declaring send table.</param>
    /// <param name="name">The networked field.</param>
    [TestCase("DT_BaseAnimating", "m_nNewSequenceParity")]
    [TestCase("DT_BaseAnimating", "m_nSequence")]
    [TestCase("DT_BaseCombatWeapon", "m_iState")]
    [TestCase("DT_BaseEntity", "m_ubInterpolationFrame")]
    public void Apply_AReEntryOmittingAField_KeepsItOnTheSameObject(string table, string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (int serial in new[] { 91, 92 })
        {
            EntityStateTable states = new(Baselines());

            states.Apply(Enter(serial: 91, Property(table, name, 2)));
            states.Apply(Leave(serial: 0));
            states.Apply(Enter(serial, Property("moveparent", NoParent)));
            states.TryGet(1, out EntityState? state).ShouldBeTrue();

            bool same = serial == 91;
            state.Integer($"{table}.{name}").ShouldBe(same ? 2 : null, $"serial {serial}");
            state.IsNoInterpolationFrame().ShouldBeFalse($"serial {serial}: nothing toggled");
        }
    }

    /// <summary>
    /// **An entity a full packet omits is destroyed, so its next same-serial `Enter` is a NEW object** (B880 review 9,
    /// B877 half 1): the engine destroys every client entity on an uncompressed update and recreates what it lists
    /// (`iclientnetworkable.h:99-101`), and a full packet carries no removal list. Entity 1 states a field, entity 2 is
    /// listed, then a full packet lists entity 2 alone and entity 1 re-enters by delta with its old serial: the field is
    /// unknown, its old parity null. The control is the same sequence with entity 1 restated in the full packet — the
    /// recreated object then holds what the restatement stated, and the delta re-entry keeps it.
    /// </summary>
    [Test]
    public void WithFullPacketReleases_AnEntityTheFullPacketOmits_ReEntersAsANewObject()
    {
        foreach (bool listed in new[] { false, true })
        {
            EntityStateTable states = new(Baselines());
            DecodedEntity other = new(2, ClassId, 7, EntityUpdateType.Enter, []);

            foreach (DecodedEntity entity in states.WithFullPacketReleases(
                [Enter(serial: 91, Property("DT_BaseEntity", "m_ubInterpolationFrame", 2), Property("m_iTeamNum", 3)), other],
                isDelta: false))
            {
                states.Apply(entity, inFullPacket: true);
            }

            DecodedEntity restated = Enter(serial: 91, Property("DT_BaseEntity", "m_ubInterpolationFrame", 2), Property("m_iTeamNum", 3));
            IReadOnlyList<DecodedEntity> full = states.WithFullPacketReleases(listed ? [restated, other] : [other], isDelta: false);

            full.Count.ShouldBe(2, listed ? "the control: both listed, nothing released" : "entity 1 released, entity 2 restated");
            full[0].UpdateType.ShouldBe(listed ? EntityUpdateType.Enter : EntityUpdateType.Delete);

            foreach (DecodedEntity entity in full)
            {
                states.Apply(entity, inFullPacket: true);
            }

            states.TryGet(1, out _).ShouldBe(listed, listed ? "restated, so held" : "released, so gone");
            states.Apply(Enter(serial: 91), inFullPacket: false);
            states.TryGet(1, out EntityState? state).ShouldBeTrue();

            state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBe(listed ? 3 : null, listed ? "the control: kept" : "a new object holds none");
            state.JustCreated.ShouldBe(!listed);
            state.OldNoInterpolationParity.ShouldBe(listed ? 2 : null);
        }
    }

    /// <summary>A delta packet is applied as listed: nothing released (B880 review 9).</summary>
    [Test]
    public void WithFullPacketReleases_ADeltaPacket_IsTheListItself()
    {
        EntityStateTable states = new(Baselines());
        states.Apply(Enter(serial: 91));
        IReadOnlyList<DecodedEntity> listed = [new DecodedEntity(2, ClassId, 7, EntityUpdateType.Enter, [])];

        states.WithFullPacketReleases(listed, isDelta: true).ShouldBeSameAs(listed);
    }

    /// <summary>
    /// **An `Enter` with no buffer is refused, as the engine refuses it** (B880 review 9, Sonnet): `CL_CopyNewEntity`
    /// (engine.dll x64 PE stamp `0x6AC41507`, `FUN_180088f40`) ends in a fatal `Error` when `GetClassBaseline` fails. The
    /// viewer refuses the entity and counts it; the control is the same `Enter` once its class baseline exists.
    /// </summary>
    [Test]
    public void Apply_AnEnterWithNoBuffer_IsRefused()
    {
        LackingBaselines source = new();
        EntityStateTable states = new(source);

        states.Apply(Enter(serial: 91, Property("m_iTeamNum", 3))).ShouldBeFalse("refused, and the caller told");

        states.TryGet(1, out _).ShouldBeFalse("refused: nothing created from the wire alone");

        source.Holds = true;
        states.Apply(Enter(serial: 91, Property("m_iTeamNum", 3))).ShouldBeTrue();

        states.TryGet(1, out EntityState? state).ShouldBeTrue("the control: with a buffer it enters");
        state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBe(3);
    }

    /// <summary>
    /// **A refusal holds until an `Enter` lands** (B880 review 10, Fable, Sonnet): the engine's
    /// `CL_CopyExistingEntity: missing client entity %d.` creates nothing from a delta, so a delta or a leave for a refused
    /// index is refused too, and the caller is told (false) so its observers skip it. The control is the `Enter` that
    /// lands once the buffer exists.
    /// </summary>
    [Test]
    public void Apply_ADeltaAfterARefusedEnter_IsRefusedUntilAnEnterLands()
    {
        LackingBaselines source = new();
        EntityStateTable states = new(source);

        states.Apply(Enter(serial: 91)).ShouldBeFalse();
        states.Apply(Delta(serial: 0, Property("m_iTeamNum", 3))).ShouldBeFalse("a delta for a refused index");
        states.Apply(Leave(serial: 0)).ShouldBeFalse("a leave likewise");
        states.TryGet(1, out _).ShouldBeFalse("nothing built from the wire alone");

        source.Holds = true;
        states.Apply(Enter(serial: 91)).ShouldBeTrue("the control: an Enter with a buffer lands");
        states.Apply(Delta(serial: 0, Property("m_iTeamNum", 3))).ShouldBeTrue();
        states.TryGet(1, out EntityState? state).ShouldBeTrue();
        state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBe(3);
    }

    /// <summary>
    /// **The route every walker shares drops the refused `Enter` and keeps its release** (B880 review 12b, item 7; the
    /// control review 12 asked for): `ApplySnapshot`, which `EntityWalk.ApplySnapshot` calls. Entity 1 held at serial 91; a
    /// delta lists serial 92 with no buffer: what is applied is the delete of 91 alone, and the slot is empty. With a
    /// buffer, the `Enter` of 92 alone.
    /// </summary>
    [Test]
    public void ApplySnapshot_ARefusedEnterOverAHeldEntity_AppliesTheReleaseAlone()
    {
        foreach (bool holds in new[] { false, true })
        {
            LackingBaselines source = new() { Holds = true };
            EntityStateTable states = new(source);
            states.Apply(Enter(serial: 91)).ShouldBeTrue();
            source.Holds = holds;

            states.ApplySnapshot([Enter(serial: 92)], [], isDelta: true)
                .Select(entity => (entity.UpdateType, entity.SerialNumber))
                .ShouldBe(holds ? [(EntityUpdateType.Enter, 92)] : [(EntityUpdateType.Delete, 91)], $"buffer {holds}");
            states.TryGet(1, out _).ShouldBe(holds);
        }
    }

    /// <summary>
    /// The packet's deletion list ends what it names, one that leaves in the same packet included, after the entities, and passes over an empty
    /// slot (`ReadDeletions`, engine.dll x64 `0x1800a3620`; B997).
    /// </summary>
    [Test]
    public void ApplySnapshot_ASlotOnTheDeletionList_IsDeletedAfterTheEntities()
    {
        EntityStateTable states = new(new LackingBaselines { Holds = true });
        states.Apply(Enter(serial: 91)).ShouldBeTrue();

        states.ApplySnapshot([Leave(serial: 0)], [1, 7], isDelta: true)
            .Select(entity => (entity.UpdateType, entity.EntityIndex))
            .ShouldBe([(EntityUpdateType.Leave, 1), (EntityUpdateType.Delete, 1)]);
        states.TryGet(1, out _).ShouldBeFalse();
    }

    /// <summary>
    /// **A refused new serial over a held entity releases the old occupant** (B880 review 10): the slot's object is gone
    /// in the engine's last frame either way, so the table drops it and the snapshot's list carries a delete for it just
    /// before the refused `Enter`, which the demo's observers end as any delete. Control: the same `Enter` with a
    /// buffer, which replaces it without a release.
    /// </summary>
    [Test]
    public void Apply_ARefusedNewSerialOverAHeldEntity_ReleasesTheOldOccupant()
    {
        LackingBaselines source = new() { Holds = true };
        EntityStateTable states = new(source);
        states.Apply(Enter(serial: 91)).ShouldBeTrue();

        IReadOnlyList<DecodedEntity> listed = [Enter(serial: 92)];
        states.WithFullPacketReleases(listed, isDelta: true).ShouldBeSameAs(listed, "the control: a buffer, no release");

        source.Holds = false;
        IReadOnlyList<DecodedEntity> applied = states.WithFullPacketReleases(listed, isDelta: true);

        applied.Select(entity => (entity.UpdateType, entity.SerialNumber))
            .ShouldBe([(EntityUpdateType.Delete, 91), (EntityUpdateType.Enter, 92)]);
        states.Apply(applied[0]).ShouldBeTrue();
        states.Apply(applied[1]).ShouldBeFalse();
        states.TryGet(1, out _).ShouldBeFalse("neither the old occupant nor the refused one");

        // Without the list's release, `Apply` drops the held entity itself.
        source.Holds = true;
        states.Apply(Enter(serial: 93)).ShouldBeTrue();
        source.Holds = false;
        states.Apply(Enter(serial: 94)).ShouldBeFalse();
        states.TryGet(1, out _).ShouldBeFalse("the held 93 is dropped by the refusal");
    }

    /// <summary>
    /// **A delete does not end a refusal, nor does a full packet that omits the index** (B880 review 11, GLM): the engine has
    /// no client entity at the index after either, so the next delta is `CL_CopyExistingEntity: missing client entity`.
    /// Round 10 ended the refusal at a delete and built the delta's entity from the wire alone.
    /// </summary>
    [Test]
    public void Apply_ADeltaAfterARefusedIndexIsDeletedOrOmitted_IsStillRefused()
    {
        LackingBaselines source = new();
        EntityStateTable states = new(source);

        states.Apply(Enter(serial: 91)).ShouldBeFalse();
        states.Apply(new DecodedEntity(1, ClassId, 0, EntityUpdateType.Delete, [])).ShouldBeFalse();
        states.Apply(Delta(serial: 0, Property("m_iTeamNum", 3))).ShouldBeFalse("a delta after the delete");

        states.WithFullPacketReleases([], isDelta: false).ShouldBeEmpty("nothing held to release");
        states.Apply(Delta(serial: 0, Property("m_iTeamNum", 3))).ShouldBeFalse("a delta after a full packet omitting it");
        states.TryGet(1, out _).ShouldBeFalse();
    }

    /// <summary>
    /// **A wire delete and a refused `Enter` for one index release it once** (B880 review 11, GLM): the delete ends the held
    /// entity, so the refused `Enter` after it in the same list finds nothing held. Round 10 decided "held" before the
    /// packet applied and listed two deletes.
    /// </summary>
    [Test]
    public void WithFullPacketReleases_AWireDeleteThenARefusedEnter_ReleasesOnce()
    {
        LackingBaselines source = new() { Holds = true };
        EntityStateTable states = new(source);
        states.Apply(Enter(serial: 91)).ShouldBeTrue();
        source.Holds = false;

        DecodedEntity delete = new(1, ClassId, 91, EntityUpdateType.Delete, []);

        states.WithFullPacketReleases([delete, Enter(serial: 92)], isDelta: true)
            .Select(entity => (entity.UpdateType, entity.SerialNumber))
            .ShouldBe([(EntityUpdateType.Delete, 91), (EntityUpdateType.Enter, 92)]);
        states.WithFullPacketReleases([Enter(serial: 92)], isDelta: true).Count
            .ShouldBe(2, "the control: with no wire delete, the refusal releases the held entity");
    }

    private static DecodedEntity Enter(int serial, params DecodedProperty[] properties) =>
        new(1, ClassId, serial, EntityUpdateType.Enter, properties);

    private static DecodedEntity Delta(int serial, params DecodedProperty[] properties) =>
        new(1, ClassId, serial, EntityUpdateType.Delta, properties);

    private static DecodedEntity Leave(int serial) =>
        new(1, ClassId, serial, EntityUpdateType.Leave, []);

    /// <summary>A baseline source holding one class's defaults.</summary>
    private static FixedBaselines Baselines(params DecodedProperty[] properties) =>
        new FixedBaselines(properties);

    private static DecodedProperty Property(string name, int value) => Property("DT_BaseEntity", name, value);

    private static DecodedProperty Property(string table, string name, int value) =>
        new(StablePropertyIndex.Of(name),
            new FlatProperty(
                new SendProperty(SendPropType.Int, name, 1, string.Empty, 0f, 0f, 32, 0),
                table,
                null),
            PropertyValue.FromInt(value));

    /// <summary>One class baseline, for a table that needs nothing else.</summary>
    /// <summary>A baseline source that checkpoints each entity, as the server does.</summary>
    /// <remarks>
    /// **Models the per-entity baseline slots rather than only the class baseline.** The real
    /// `svc_PacketEntities` names one of two per-entity arrays and periodically asks the client to
    /// rebuild the other, so an entity re-entering the visible set is described against its own
    /// last checkpoint — which is why two properties can describe a door completely.
    ///
    /// Kept deliberately simple: one checkpoint per entity, updated from every update it carries,
    /// and the class baseline when there is none. That is enough to tell "decoded against its own
    /// checkpoint" apart from "kept what the reader had", which is the distinction the tests using
    /// it exist to make.
    /// </remarks>
    private sealed class CheckpointingBaselines(IReadOnlyList<DecodedProperty> classBaseline)
        : IEntityBaselines
    {
        private readonly Dictionary<int, Dictionary<int, DecodedProperty>> _checkpoints = [];

        public IReadOnlyList<DecodedProperty> EffectiveProperties(DecodedEntity entity)
        {
            ArgumentNullException.ThrowIfNull(entity);

            if (!_checkpoints.TryGetValue(
                entity.EntityIndex, out Dictionary<int, DecodedProperty>? checkpoint))
            {
                checkpoint = [];

                foreach (DecodedProperty property in classBaseline)
                {
                    checkpoint[property.Index] = property;
                }

                _checkpoints[entity.EntityIndex] = checkpoint;
            }

            foreach (DecodedProperty property in entity.Properties)
            {
                checkpoint[property.Index] = property;
            }

            return entity.UpdateType == EntityUpdateType.Enter
                ? [.. checkpoint.Values]
                : entity.Properties;
        }
    }

    /// <summary>A source whose recording carries the baseline table but no entry for the class until told.</summary>
    private sealed class LackingBaselines : IEntityBaselines
    {
        public bool Holds { get; set; }

        public IReadOnlyList<DecodedProperty> EffectiveProperties(DecodedEntity entity)
        {
            ArgumentNullException.ThrowIfNull(entity);

            return entity.Properties;
        }

        public bool LacksBuffer(DecodedEntity entity)
        {
            ArgumentNullException.ThrowIfNull(entity);

            return entity.UpdateType == EntityUpdateType.Enter && !Holds;
        }
    }

    private sealed class FixedBaselines(IReadOnlyList<DecodedProperty> baseline) : IEntityBaselines
    {
        public IReadOnlyList<DecodedProperty> EffectiveProperties(DecodedEntity entity)
        {
            ArgumentNullException.ThrowIfNull(entity);

            if (entity.UpdateType != EntityUpdateType.Enter)
            {
                return entity.Properties;
            }

            Dictionary<int, DecodedProperty> merged = [];

            foreach (DecodedProperty property in baseline)
            {
                merged[property.Index] = property;
            }

            foreach (DecodedProperty property in entity.Properties)
            {
                merged[property.Index] = property;
            }

            return [.. merged.Values];
        }
    }
}
