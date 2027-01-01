using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A demo carrying a schema and one player entity, without needing a recording.
/// </summary>
/// <remarks>
/// **The whole entity path, assembled from pieces that already existed.** The schema comes from
/// <see cref="SyntheticSchema"/>, the entity body from <c>EntityDecoder.EncodeEntities</c>, and
/// the container from <see cref="SyntheticDemo"/>. Nothing here is new decoding logic; what was
/// missing was only the ability to WRITE a schema, which is why every entity test needed a real
/// file.
///
/// **The tables are the ones EntityState actually looks in, and that is the fragile part.** A
/// property is found by its declaring table as well as its name, so <c>m_fFlags</c> in
/// <c>DT_TFPlayer</c> rather than <c>DT_BasePlayer</c> is silently not found — a fixture that gets
/// this wrong produces a player with no position and a test that fails for a reason unrelated to
/// what it measures. See <c>docs/memory/a-property-name-needs-its-declaring-table.md</c>.
///
/// This is a MINIMAL player, not a faithful one. It carries what the demo reads and nothing
/// else, which is the right trade for a fixture: a test that fails should point at the property it
/// names rather than at three hundred it does not.
/// </remarks>
internal static class SyntheticPlayer
{
    /// <summary>Class id the player entity is created with.</summary>
    public const int PlayerClassId = 0;

    private const string ClientSideAnimation = "DT_BaseAnimating.m_bClientSideAnimation";

    /// <summary>Which exclusive table carries a player's position.</summary>
    /// <remarks>
    /// **Not a property of the recording mode, and the corpus settled that.** The obvious rule —
    /// a point-of-view demo resolves through the local table and a SourceTV recording through the
    /// non-local one — is FALSE: the 2013 SourceTV demo is 21 non-local against 2 local, and a
    /// modern demos.tf SourceTV recording came back 12 local and 0 non-local. Any reader branching
    /// on POV-versus-SourceTV is wrong on some era.
    ///
    /// What matters is that the resolver reaches both, which is why this is a fixture axis: a
    /// synthetic demo can be written with either table rather than hoping the corpus contains one
    /// of each.
    /// </remarks>
    public enum OriginTable
    {
        /// <summary><c>DT_TFNonLocalPlayerExclusive</c>.</summary>
        NonLocal,

        /// <summary><c>DT_TFLocalPlayerExclusive</c>.</summary>
        Local,

        /// <summary>
        /// Both, as TF2's own schema always declares them (<c>tf_player.cpp:801</c>, <c>:804</c>) and as a
        /// point-of-view recorder's ENTER carries them (B442).
        /// </summary>
        Both,
    }

    /// <summary>A schema with the tables a player's position and pose are read from.</summary>
    /// <remarks>
    /// Nested through <c>DT_TFPlayer</c> by DataTable properties, because that is how inheritance
    /// is expressed on the wire and how <c>SchemaFlattener</c> reaches the parent tables. Listing
    /// them side by side without the nesting produces a flattened list with none of them in it.
    /// </remarks>
    public static DemoSchema Schema() => Schema(OriginTable.NonLocal);

    /// <summary>A schema carrying the player's position in the chosen exclusive table, or in both.</summary>
    /// <param name="origin">Which of the two exclusive tables to declare.</param>
    /// <returns>The schema.</returns>
    /// <remarks>
    /// **"Never both" was this comment's claim, and it was wrong** (B442). TF2's schema declares both for
    /// every player (<c>tf_player.cpp:801</c>, <c>:804</c>), and every player's ENTER carries both —
    /// measured on all thirteen of <c>demostf-cp_process_f12-2026-08-07</c> and on the recorder of
    /// <c>movement-test-pov-cp_process</c>, whose later updates carry the local one alone. A fixture that
    /// could only declare one could not write the demo that hid B442.
    /// </remarks>
    public static DemoSchema Schema(OriginTable origin) => new(
        [
            new SendTable("DT_BaseEntity", NeedsDecoder: true,
            [
                Int("m_nModelIndex", bits: 13),
                Int("m_fEffects", bits: 11),

                // **Team lives here and not on DT_TFPlayer**, which is where the first draft of
                // this fixture put it. The demo looks for "DT_BaseEntity.m_iTeamNum" by its
                // fully qualified name, so the wrong table is not a near miss — it is silently no
                // match, and the player comes back with a null team.
                // See docs/memory/a-property-name-needs-its-declaring-table.md.
                Int("m_iTeamNum", bits: 3),
            ]),
            new SendTable("DT_BaseAnimating", NeedsDecoder: true,
            [
                Int("m_nSequence", bits: 12),
                Float("m_flCycle", low: 0f, high: 1f, bits: 10),
                Int("m_nSkin", bits: 10),
                Table("baseentity", "DT_BaseEntity"),
                UnsignedInt("m_bClientSideAnimation", bits: 1),
            ]),
            new SendTable("DT_BasePlayer", NeedsDecoder: true,
            [
                Int("m_fFlags", bits: 11),
                Int("m_lifeState", bits: 3),
                UnsignedInt("m_iObserverMode", bits: 3),
                Table("baseanimating", "DT_BaseAnimating"),
            ]),

            // The exclusive tables the caller named, the local one first as tf_player.cpp:801 and :804
            // declare them.
            .. ExclusiveTables(origin).Select(exclusive => Exclusive(exclusive.Table)),
            new SendTable("DT_TFPlayer", NeedsDecoder: true,
            [
                // Unsigned, as `SendPropInt( SENDINFO( m_nWaterLevel ), 2, SPROP_UNSIGNED )` sends it (tf_player.cpp:792).
                // Declared signed it read waist deep, 2, back as -2, which no fixture noticed until one sent it (B112).
                UnsignedInt("m_nWaterLevel", bits: 2),
                Int("m_iTeamNum", bits: 3),

                // **The three per-BONE scales** (B312), on `DT_TFPlayer` exactly as
                // `c_tf_player.cpp:539` declares them — not on an exclusive table, so they arrive
                // for every player rather than only the recorder.
                //
                // **Declared here so a demo can carry a value other than 1**, which the corpus
                // cannot: every recording in it is ordinary play and reports all three at 1, so
                // the only way to observe the behaviour end to end is to author the specimen.
                Float("m_flHeadScale", low: 0f, high: 8f, bits: 16),
                Float("m_flTorsoScale", low: 0f, high: 8f, bits: 16),
                Float("m_flHandScale", low: 0f, high: 8f, bits: 16),

                // `m_flMvMLastDamageTime` and the name it was renamed from, `m_flLastDamageTime`: the client receives either
                // (c_tf_player.cpp:3803-3804), and a demo carries one. `GetSkin` reads it under
                // `TF_COND_INVULNERABLE_HIDE_UNLESS_DAMAGED` (B776).
                Float("m_flMvMLastDamageTime", low: 0f, high: 4096f, bits: 20),
                Float("m_flLastDamageTime", low: 0f, high: 4096f, bits: 20),

                // `m_bForcedSkin` and `m_nForcedSkin` (c_tf_player.cpp:3818-3819), which `GetSkin` returns first.
                UnsignedInt("m_bForcedSkin", bits: 1),
                UnsignedInt("m_nForcedSkin", bits: 8),

                // `SendPropBool( SENDINFO( m_bFlipViewModels ) )` — the player's `cl_flipviewmodels` (B515).
                UnsignedInt("m_bFlipViewModels", bits: 1),
                Table("baseplayer", "DT_BasePlayer"),
                .. ExclusiveTables(origin).Select(exclusive => Table(exclusive.Property, exclusive.Table)),
            ]),
        ],
        [new ServerClass(PlayerClassId, "CTFPlayer", "DT_TFPlayer")]);

    /// <summary>The exclusive tables a schema declares, with the names <c>DT_TFPlayer</c> gives them, in TF2's order.</summary>
    private static (string Property, string Table)[] ExclusiveTables(OriginTable origin) => origin switch
    {
        OriginTable.Local => [LocalExclusive],
        OriginTable.NonLocal => [NonLocalExclusive],
        _ => [LocalExclusive, NonLocalExclusive],
    };

    private static readonly (string Property, string Table) LocalExclusive =
        ("tflocaldata", "DT_TFLocalPlayerExclusive");

    private static readonly (string Property, string Table) NonLocalExclusive =
        ("tfnonlocaldata", "DT_TFNonLocalPlayerExclusive");

    /// <summary>One exclusive table: where a player's position and eye angles arrive.</summary>
    /// <remarks>
    /// **VectorXY, not Vector, and the two are different ERAS rather than a style choice.** A
    /// three-component vector is the launch shape and carries height inside itself; the modern shape
    /// sends the horizontal pair here and height in m_vecOrigin[2]. EntityState branches on which
    /// arrived, so a fixture declaring a full Vector *and* a separate Z describes a demo that has never
    /// existed — the vector wins, the separate height is never read, and the test fails on a coordinate
    /// the fixture never sent.
    /// </remarks>
    private static SendTable Exclusive(string name) => new(name, NeedsDecoder: true,
    [
        VectorXy("m_vecOrigin", bits: 32),
        Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32),
        Float("m_angEyeAngles[0]", low: -90f, high: 90f, bits: 12),
        Float("m_angEyeAngles[1]", low: -180f, high: 180f, bits: 12),
    ]);

    /// <summary>Class id of the <c>CTFPlayerResource</c> entity, when the schema declares one.</summary>
    public const int ResourceClassId = 1;

    /// <summary>Entity slot the resource occupies. Real demos put it low and it never moves.</summary>
    public const int ResourceEntityIndex = 30;

    /// <summary>How many player slots the resource's arrays cover.</summary>
    private const int ResourceSlots = 34;

    /// <summary>
    /// A schema that also declares <c>CTFPlayerResource</c>, where team and class really live.
    /// </summary>
    /// <param name="origin">Which exclusive table carries player positions.</param>
    /// <returns>The schema.</returns>
    /// <remarks>
    /// **The array naming here is the whole point of the fixture, and it is not obvious.** Source's
    /// <c>SendPropArray</c> does not emit one property with an element count — it generates a
    /// **sub-table named after the array**, whose properties are named <c>000</c>, <c>001</c> and
    /// so on. Flattened, that makes the owner table <c>m_iTeam</c> and the property <c>001</c>, so
    /// the key a reader looks up is <c>m_iTeam.001</c> with no <c>DT_</c> prefix anywhere in it.
    ///
    /// Reading the code without knowing that leads straight to the wrong conclusion: the flattener
    /// emits one <c>FlatProperty</c> per array, <c>EntityStateTable</c> keys everything as
    /// <c>OwnerTable.Name</c>, and nothing in the repository expands an array into indexed keys —
    /// from which it follows that <c>m_iTeam.001</c> can never match and the resource path is dead.
    /// It is not dead; every corpus demo reports 100% of sightings with a class through it. The
    /// missing piece is that the sub-table supplies the prefix.
    ///
    /// **Team and health have a fallback to the player entity and class does not**, which is why
    /// class is the one worth asserting: if this lookup broke, team would quietly keep working and
    /// only the class would go null.
    /// </remarks>
    public static DemoSchema SchemaWithResource(OriginTable origin = OriginTable.NonLocal)
    {
        DemoSchema baseline = Schema(origin);

        return new DemoSchema(
            [
                .. baseline.Tables,
                ArrayTable("m_iTeam"),
                ArrayTable("m_iPlayerClass"),
                new SendTable("DT_TFPlayerResource", NeedsDecoder: true,
                [
                    Table("m_iTeam", "m_iTeam"),
                    Table("m_iPlayerClass", "m_iPlayerClass"),
                ]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(ResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
            ]);
    }

    /// <summary>
    /// A schema that also declares <c>DT_TFPlayerShared</c>, where the conditions live (B336).
    /// </summary>
    /// <returns>The schema.</returns>
    /// <remarks>
    /// **A variant rather than a change to <see cref="Schema()"/>, deliberately.** Adding a
    /// property to the shared schema shifts every flattened index for every test that uses it —
    /// the shared-helper hazard `docs/memory/instrument-bugs-outnumber-decoder-bugs.md` is about,
    /// where a change to what a helper MEANS passes every targeted check.
    ///
    /// **`DT_TFPlayer` has to be rebuilt rather than appended to**, which is the difference from
    /// <see cref="SchemaWithResource"/>: the conditions are reached through a link from the player
    /// table, and the flattened key a reader looks up is <c>DT_TFPlayerShared.m_nPlayerCond</c> —
    /// the OWNER table supplies the prefix. A table nothing links to is flattened into nothing, and
    /// the player comes back with no conditions and no error.
    ///
    /// **32 bits unsigned, because the conditions are a bitfield and bit 31 is a real condition.**
    /// A signed 32-bit read makes the top bit negative, and `InCond` tests it by mask.
    /// </remarks>
    /// <param name="bits">How wide <c>m_nPlayerCond</c> is.</param>
    public static DemoSchema SchemaWithConditions(int bits = 32)
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);

        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_TFPlayer"
                    ? table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            Table("playershared", "DT_TFPlayerShared"),
                        ],
                    }
                    : table);
        }

        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            UnsignedInt("m_nPlayerCond", bits),
            UnsignedInt("m_nPlayerCondEx", bits: 32),
            UnsignedInt("m_nPlayerCondEx2", bits: 32),
            UnsignedInt("m_nPlayerCondEx3", bits: 32),
            UnsignedInt("m_nPlayerCondEx4", bits: 32),
            Table("m_ConditionList", "DT_TFPlayerConditionListExclusive"),
        ]));

        // `SendPropInt( SENDINFO( _condition_bits ), MIN( TF_COND_LAST, 32 ), SPROP_UNSIGNED )` (tf_condition.cpp:32).
        tables.Add(new SendTable("DT_TFPlayerConditionListExclusive", NeedsDecoder: false,
        [
            UnsignedInt("_condition_bits", bits: 32),
        ]));

        return new DemoSchema(tables, baseline.ServerClasses);
    }

    /// <summary>
    /// Player 1 whose `m_ubInterpolationFrame` is sent on some snapshots only, beside player 2 sent on every one (B880 review 3).
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">One per packet; the first must update player 1 and carry its parity.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    /// <remarks>
    /// **The bystander is what makes an omitted update expressible**: every packet still carries a player, so the demo
    /// records a frame where player 1 had no update — the frame the engine's `IsNoInterpolationFrame()` still holds on
    /// (`c_baseentity.h:2164-2167`). `SendPropInt( SENDINFO( m_ubInterpolationFrame ), NOINTERP_PARITY_MAX_BITS,
    /// SPROP_UNSIGNED )` (`baseentity.cpp:273`), two bits.
    /// </remarks>
    public static byte[] DemoOfInterpolationFrames(float intervalPerTick, params InterpolationSnapshot[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(table => table.Name == "DT_BaseEntity"
                    ? table with { Properties = [.. table.Properties, UnsignedInt("m_ubInterpolationFrame", bits: 2)] }
                    : table),
            ],
            baseline.ServerClasses);

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(intervalPerTick)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < snapshots.Length; index++)
        {
            (int tick, bool updated, int? noInterp, bool unplacedFull) = snapshots[index];
            List<DecodedEntity> entities = [];

            // A full packet restates every entity as an Enter, whose bag is rebuilt (`EntityStateTable.Apply`'s `Forget`).
            bool full = index == 0 || unplacedFull;

            if (updated || full)
            {
                Dictionary<string, PropertyValue> values = [];

                if (!unplacedFull)
                {
                    values["m_vecOrigin"] = PropertyValue.FromVectorXY(64f + tick, 0f);
                    values["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f);
                }

                if (noInterp is { } parity)
                {
                    values["m_ubInterpolationFrame"] = PropertyValue.FromInt(parity);
                }

                if (full)
                {
                    values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                    values["m_lifeState"] = PropertyValue.FromInt(0);
                }

                entities.Add(Entity(decoder, PlayerClassId, 1, values) with
                {
                    SerialNumber = 1,
                    UpdateType = full ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            Dictionary<string, PropertyValue> bystander = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(-64f - tick, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            };

            if (full)
            {
                bystander["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Blu);
                bystander["m_lifeState"] = PropertyValue.FromInt(0);
            }

            entities.Add(Entity(decoder, PlayerClassId, 2, bystander) with
            {
                SerialNumber = 2,
                UpdateType = full ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            });

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: !full, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: !full,
                    DeltaFromTick: full ? null : snapshots[index - 1].Tick,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>One packet of <see cref="DemoOfInterpolationFrames"/> (B880 reviews 3 and 4).</summary>
    /// <param name="Tick">The packet's tick.</param>
    /// <param name="Updated">Whether it updates player 1, with a new position; false leaves player 1 out of the packet.</param>
    /// <param name="NoInterp">Player 1's parity, or null where the update omits it as an unchanged field.</param>
    /// <param name="UnplacedFull">
    /// A full packet restating both players, player 1 with no origin: its rebuilt bag has none, so the demo's player loop
    /// skips it on that packet (`DemoHost`'s origin guard).
    /// </param>
    public readonly record struct InterpolationSnapshot(int Tick, bool Updated, int? NoInterp, bool UnplacedFull = false);

    /// <summary>The server's tick as the recording of <see cref="DemoOfConditionsOverTicks"/> began: 53 seconds in.</summary>
    private const int ConditionsServerStart = 3546;

    /// <summary>One player whose conditions change over several snapshots (B336).</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="states">One entry per snapshot: the tick and the <c>m_nPlayerCond</c> word.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="states"/> is null.</exception>
    /// <remarks>
    /// **The corpus cannot answer what this asks.** A burn clock is derived from the TICK a
    /// condition bit turns on, so testing it needs a recording where that tick is known — and the
    /// demos that contain burning at all are on maps this machine does not have (B336). Authoring
    /// the specimen is the only way to predict the answer rather than compare two readings of it.
    /// </remarks>
    public static byte[] DemoOfConditionsOverTicks(
        float intervalPerTick, params (int Tick, int Conditions)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        return DemoOfConditionListOverTicks(intervalPerTick, [.. states.Select(state => (state.Tick, state.Conditions, 0))]);
    }

    /// <summary>
    /// One player whose `m_nPlayerCond` and `m_ConditionList._condition_bits` change over several snapshots (B902): the list
    /// is where `AddCond` puts `TF_COND_CRITBOOSTED`, never in the bitfield (`tf_player_shared.cpp:1135-1139`).
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="states">One entry per snapshot: the tick, the <c>m_nPlayerCond</c> word and the list's bits.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="states"/> is null.</exception>
    public static byte[] DemoOfConditionListOverTicks(
        float intervalPerTick, params (int Tick, int Conditions, int List)[] states) =>
        DemoOfConditionListOverTicks(intervalPerTick, SourceTvSlot, states);

    /// <inheritdoc cref="DemoOfConditionListOverTicks(float, ValueTuple{int, int, int}[])"/>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="playerSlot">The recording's slot, 0 for the player's own.</param>
    /// <param name="states">One entry per snapshot: the tick, the <c>m_nPlayerCond</c> word and the list's bits.</param>
    public static byte[] DemoOfConditionListOverTicks(
        float intervalPerTick, byte playerSlot, params (int Tick, int Conditions, int List)[] states) =>
        DemoOfConditionListOverTicks(intervalPerTick, playerSlot, sourceTv: true, states);

    /// <inheritdoc cref="DemoOfConditionListOverTicks(float, byte, ValueTuple{int, int, int}[])"/>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="playerSlot">The recording's slot, 0 for the player's own.</param>
    /// <param name="sourceTv">Whether <c>svc_ServerInfo</c> says SourceTV recorded it.</param>
    /// <param name="states">One entry per snapshot: the tick, the <c>m_nPlayerCond</c> word and the list's bits.</param>
    public static byte[] DemoOfConditionListOverTicks(
        float intervalPerTick, byte playerSlot, bool sourceTv, params (int Tick, int Conditions, int List)[] states) =>
        DemoOfConditionsByWidth(32, intervalPerTick, playerSlot, sourceTv, states);

    /// <summary>The same with <c>m_nPlayerCond</c> as wide as a demo of its time had it (B1301).</summary>
    /// <param name="width">How many bits it has.</param>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="playerSlot">The recording's slot, 0 for the player's own.</param>
    /// <param name="sourceTv">Whether <c>svc_ServerInfo</c> says SourceTV recorded it.</param>
    /// <param name="states">One entry per snapshot: the tick, the <c>m_nPlayerCond</c> word and the list's bits.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfConditionsByWidth(
        int width, float intervalPerTick, byte playerSlot, bool sourceTv, params (int Tick, int Conditions, int List)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        DemoSchema schema = SchemaWithConditions(width);
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 0, ServerInfo(intervalPerTick, playerSlot: playerSlot, sourceTv: sourceTv)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < states.Length; index++)
        {
            (int tick, int conditions, int list) = states[index];

            Dictionary<string, PropertyValue> values = new()
            {
                // A position every snapshot, because a player with nowhere to be is declined
                // before becoming a frame at all.
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_nPlayerCond"] = PropertyValue.FromInt(conditions),
                ["_condition_bits"] = PropertyValue.FromInt(list),
            };

            if (index == 0)
            {
                values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                values["m_lifeState"] = PropertyValue.FromInt(0);
            }

            DecodedEntity player = Entity(decoder, PlayerClassId, 1, values) with
            {
                UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            };

            byte[] body = decoder.EncodeEntities(
                [player], [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,

                // The server ran before it was recorded, as every real one had, and is a little ahead of its client after the first
                // packet: neither the demo's ticks nor the client's clock are its own (B1092).
                new NetTickMessage(ServerTickOf(index), 0, 0),
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? ServerTickOf(index - 1) : null,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));

            if (!sourceTv)
            {
                // A player's own recording has his view.
                commands[^1] = commands[^1] with { Prologue = ViewPrologue((64f, 0f, 64f), 0f) };
            }
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);

        int ServerTickOf(int state) => ConditionsServerStart + states[state].Tick + (state > 0 ? 3 : 0);
    }

    /// <summary>
    /// A recorder in medieval mode, whose class, spawn counter, taunt item and third word of conditions a test changes (B1042): what
    /// `C_TFPlayer::OnDataChanged` moves his camera by.
    /// </summary>
    /// <param name="values">What he sends beside a place at each tick, by property.</param>
    /// <param name="ticks">The snapshots' ticks, one after another.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static byte[] DemoOfAMedievalRecorder(Func<int, IEnumerable<(string Property, int Value)>> values, IEnumerable<int> ticks)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(ticks);

        const int RulesClassId = 1;
        DemoSchema baseline = SchemaWithConditions();
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(static table => table.Name == "DT_TFPlayer"
                    ? table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            Table("m_PlayerClass", "DT_TFPlayerClassShared"),
                            UnsignedInt("m_iSpawnCounter", bits: 8),
                            Int("m_nActiveTauntSlot", bits: 8),
                            UnsignedInt("m_iTauntItemDefIndex", bits: 16),
                            UnsignedInt("m_iKartState", bits: 8),
                            UnsignedInt("m_iKartHealth", bits: 16),
                            NoScaleFloat("m_flCurrentTauntMoveSpeed"),
                        ],
                    }
                    : table),
                new SendTable("DT_TFPlayerClassShared", NeedsDecoder: true, [UnsignedInt("m_iClass", bits: 4)]),
                new SendTable("DT_TFGameRules", NeedsDecoder: true, [UnsignedInt("m_bPlayingMedieval", bits: 1)]),
                new SendTable("DT_TFGameRulesProxy", NeedsDecoder: true, [Table("tf_gamerules_data", "DT_TFGameRules")]),
            ],
            [.. baseline.ServerClasses, new ServerClass(RulesClassId, "CTFGameRulesProxy", "DT_TFGameRulesProxy")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(0.015f, playerSlot: 0, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
        ];
        int? before = null;

        foreach (int tick in ticks)
        {
            Dictionary<string, PropertyValue> sent = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            };

            if (before is null)
            {
                sent["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                sent["m_lifeState"] = PropertyValue.FromInt(0);
            }

            foreach ((string property, int value) in values(tick))
            {
                sent[property] = property.StartsWith("m_fl", StringComparison.Ordinal) ? PropertyValue.FromFloat(value) : PropertyValue.FromInt(value);
            }

            List<DecodedEntity> entities =
            [
                Entity(decoder, PlayerClassId, 1, sent) with { UpdateType = before is null ? EntityUpdateType.Enter : EntityUpdateType.Delta },
            ];

            if (before is null)
            {
                entities.Add(Entity(decoder, RulesClassId, 40, new Dictionary<string, PropertyValue> { ["m_bPlayingMedieval"] = PropertyValue.FromInt(1) }));
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: before is not null, 0, out int bits);
            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: before is not null,
                    DeltaFromTick: before,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
            before = tick;
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>Class id of the <c>CTFGameRulesProxy</c> in <see cref="DemoOfGestures"/>.</summary>
    private const int GestureRulesClassId = 1;

    /// <summary>Class id of <c>CTEPlayerAnimEvent</c> in <see cref="DemoOfGestures"/>.</summary>
    private const int AnimEventClassId = 2;

    /// <summary>Class id of the weapon a <see cref="GestureSnapshot.WeaponItem"/> puts in the player's hands.</summary>
    private const int GestureWeaponClassId = 3;

    /// <summary>Class id of the sniper rifle a <see cref="GestureSnapshot.SniperRifle"/> snapshot holds instead.</summary>
    private const int GestureSniperRifleClassId = 4;

    /// <summary>That weapon's server class.</summary>
    public const string GestureWeaponClass = "CTFRocketLauncher";

    /// <summary>That weapon's entity slot.</summary>
    private const int GestureWeaponEntityIndex = 30;

    /// <summary>
    /// The game rules entity's slot in <see cref="DemoOfGestures"/> — and an entity that exists, for a grappling
    /// hook to name.
    /// </summary>
    public const int GestureRulesEntityIndex = 40;

    /// <summary>`INVALID_NETWORKED_EHANDLE_VALUE`: eleven index bits and ten serial bits, all set.</summary>
    private const int InvalidNetworkedHandle = (1 << 21) - 1;

    /// <summary>One snapshot of the player <see cref="DemoOfGestures"/> describes (B112).</summary>
    /// <param name="Tick">The snapshot's tick.</param>
    /// <param name="Z">The player's height.</param>
    /// <param name="Flags"><c>m_fFlags</c>: <c>FL_ONGROUND</c> 1, <c>FL_DUCKING</c> 2.</param>
    /// <remarks>
    /// **Every field is sent on every snapshot**, including the ones at their default, so a test that changes one
    /// for a single tick changes it back the next without relying on the delta decoder to do it.
    /// </remarks>
    internal sealed record GestureSnapshot(int Tick, float Z, int Flags)
    {
        /// <summary><c>m_lifeState</c>: 0 alive, 2 dead.</summary>
        public int LifeState { get; init; }

        /// <summary><c>m_fEffects</c>; <c>EF_NODRAW</c> is 0x020.</summary>
        public int Effects { get; init; }

        /// <summary><c>m_nWaterLevel</c>: 2 is waist deep.</summary>
        public int WaterLevel { get; init; }

        /// <summary><c>m_nPlayerCond</c>; <c>TF_COND_AIMING</c> is bit 0.</summary>
        public int PlayerCond { get; init; }

        /// <summary><c>m_nPlayerCondEx2</c>, conditions 64 to 95; <c>TF_COND_HALLOWEEN_GHOST_MODE</c> is bit 13.</summary>
        public int PlayerCondEx2 { get; init; }

        /// <summary><c>m_nDisguiseClass</c>; null leaves it unsent, as every fixture before B766 did.</summary>
        public int? DisguiseClass { get; init; }

        /// <summary><c>m_vecCustomModelOffset</c>.</summary>
        public (float X, float Y, float Z) CustomModelOffset { get; init; }

        /// <summary><c>m_angCustomModelRotation</c>.</summary>
        public (float Pitch, float Yaw, float Roll) CustomModelRotation { get; init; }

        /// <summary><c>m_bCustomModelRotates</c>; true, as <c>Reset</c> sets it (tf_playerclass_shared.cpp:84).</summary>
        public bool CustomModelRotates { get; init; } = true;

        /// <summary><c>m_bCustomModelRotationSet</c>.</summary>
        public bool CustomModelRotationSet { get; init; }

        /// <summary><c>m_bCustomModelVisibleToSelf</c>; true, as <c>Reset</c> sets it.</summary>
        public bool CustomModelVisibleToSelf { get; init; } = true;

        /// <summary>The player's eye yaw, <c>m_angEyeAngles[1]</c>, or null for none sent.</summary>
        public float? EyeYaw { get; init; }

        /// <summary><c>m_iszCustomModel</c>, empty for none.</summary>
        public string CustomModel { get; init; } = string.Empty;

        /// <summary><c>m_bUseClassAnimations</c>.</summary>
        public bool UsesClassAnimations { get; init; }

        /// <summary>The entity <c>m_hGrapplingHookTarget</c> names, or null for the invalid handle.</summary>
        public int? GrapplingHookTarget { get; init; }

        /// <summary>
        /// The serial the handle carries above its index: 1, the one every entity in this fixture enters with, unless
        /// a test names a slot that has since changed hands.
        /// </summary>
        public int GrapplingHookSerial { get; init; } = 1;

        /// <summary>Leaves the PVS at this snapshot: a LEAVE update and nothing else, then an ENTER after it.</summary>
        public bool Dormant { get; init; }

        /// <summary>
        /// The player entity's serial: 1 unless a test makes a newcomer take the slot, which arrives as an ENTER with the
        /// new serial — another <c>C_TFPlayer</c> on the same index (B727).
        /// </summary>
        public int Serial { get; init; } = 1;

        /// <summary>The item definition of the weapon in hand (<see cref="GestureWeaponClass"/>), or null for none.</summary>
        public int? WeaponItem { get; init; }

        /// <summary>Holds a <c>CTFSniperRifle</c> instead of the rocket launcher, when a weapon is held.</summary>
        public bool SniperRifle { get; init; }

        /// <summary>The player's X, for horizontal motion.</summary>
        public float X { get; init; } = 64f;

        /// <summary><c>m_Shared.m_iAirDash</c>.</summary>
        public int AirDash { get; init; }

        /// <summary>The events the player raises in this snapshot's packet, after its entities, in order.</summary>
        public IReadOnlyList<PlayerAnimEvent> Events { get; init; } = [];

        /// <summary>
        /// The <c>CTETFExplosion</c> blasts in this snapshot's packet, after its events, each a world blast at the player's
        /// feet: the host's blast feed, whose sounds the client makes (D283).
        /// </summary>
        public int Blasts { get; init; }

        /// <summary>A <c>svc_SetPause</c> in this snapshot's packet, after its entities, or null for none (B880 review 14).</summary>
        public bool? SetPause { get; init; }

        /// <summary>
        /// `svc_ServerInfo`'s player slot, read from the FIRST snapshot only, since the signon is sent once: 0 makes this
        /// player (entity 1) the recorder, any other slot someone else, as the SourceTV client's is.
        /// </summary>
        public byte RecorderSlot { get; init; } = SourceTvSlot;

        /// <summary>
        /// Read from the FIRST snapshot only: whether a <c>CTFPlayerResource</c> names the player's team and class, which is
        /// where a drawn player's class is read (`DemoHost`), so the player has a model and is posed (B876 review 8).
        /// </summary>
        public bool PlayerResource { get; init; }
    }

    /// <summary>Class id of the <c>CTFPlayerResource</c> a <see cref="GestureSnapshot.PlayerResource"/> demo sends.</summary>
    private const int GestureResourceClassId = 5;

    /// <summary>Class id of the <c>CTETFExplosion</c> a <see cref="GestureSnapshot.Blasts"/> snapshot sends.</summary>
    private const int GestureExplosionClassId = 6;

    /// <summary>That resource's entity slot, above every other entity the gesture demo sends.</summary>
    private const int GestureResourceEntityIndex = 50;

    /// <summary>`TF_CLASS_SCOUT`, the class whose script is <c>scout.txt</c>.</summary>
    public const int ScoutClass = 1;

    /// <summary>
    /// A red scout who jumps at tick 101 and rises one unit a tick, too slowly to air-walk, until tick 130: a jump whose
    /// activity the class script decides (`DontDoNewJump`, B437) and the interpolation window delays.
    /// </summary>
    /// <returns>A demo's bytes.</returns>
    public static byte[] ScoutJump() =>
        DemoOfGestures(
            0.015f,
            SceneTeams.Red,
            ScoutClass,
            rules: null,
            alwaysLoser: false,
            [
                new GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
                new GestureSnapshot(101, 1f, 0) { Events = [PlayerAnimEvent.Jump] },
                .. Enumerable.Range(102, 29).Select(tick => new GestureSnapshot(tick, tick - 100f, 0)),
            ]);

    /// <summary>
    /// A player whose height, flags and state change over several snapshots and who raises gesture events,
    /// beside a game rules entity (B112).
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="team">The player's <c>m_iTeamNum</c>.</param>
    /// <param name="playerClass">The player's <c>m_iClass</c>.</param>
    /// <param name="rules">
    /// <c>m_iRoundState</c>, <c>m_iWinningTeam</c> and <c>m_nMatchGroupType</c> (-1 for none), or null for a demo with
    /// no game rules.
    /// </param>
    /// <param name="alwaysLoser">Whether the server sends <c>tf_always_loser 1</c> at signon.</param>
    /// <param name="snapshots">The snapshots, in tick order.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    /// <remarks>
    /// **The corpus cannot give ground truth for this, and a synthetic demo can.** Whether a reload is the
    /// air-walking one depends on a latch the demo never carries — it is the client's, rebuilt from the height
    /// and the flags — so the only way to predict the answer rather than compare two readings is to author the
    /// rise, the landing and the event at known ticks. The events travel as the wire carries them, as
    /// <c>CTEPlayerAnimEvent</c> temp entities after the snapshot in the same packet.
    /// </remarks>
    public static byte[] DemoOfGestures(
        float intervalPerTick,
        int team,
        int playerClass,
        (int RoundState, int WinningTeam, int MatchGroup)? rules,
        bool alwaysLoser,
        params GestureSnapshot[] snapshots) =>
        DemoOfGesturesSendingAlwaysLoser(intervalPerTick, team, playerClass, rules, alwaysLoser ? "1" : null, snapshots);

    /// <summary>As <c>DemoOfGestures</c>, with the text the server sends for <c>tf_always_loser</c>, or null for none.</summary>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="team">The player's <c>m_iTeamNum</c>.</param>
    /// <param name="playerClass">The player's <c>m_iClass</c>.</param>
    /// <param name="rules">The game rules, or null.</param>
    /// <param name="alwaysLoser">The <c>tf_always_loser</c> value sent at signon, or null to send none.</param>
    /// <param name="snapshots">The snapshots, in tick order.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfGesturesSendingAlwaysLoser(
        float intervalPerTick,
        int team,
        int playerClass,
        (int RoundState, int WinningTeam, int MatchGroup)? rules,
        string? alwaysLoser,
        params GestureSnapshot[] snapshots) =>
        DemoOfGesturesSendingAlwaysLoserAt(intervalPerTick, team, playerClass, rules, alwaysLoser, atTick: null, snapshots);

    /// <summary>As <c>DemoOfGestures</c>, with <c>tf_always_loser</c> sent in the snapshot of <paramref name="atTick"/>, or at signon when null.</summary>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="team">The player's <c>m_iTeamNum</c>.</param>
    /// <param name="playerClass">The player's <c>m_iClass</c>.</param>
    /// <param name="rules">The game rules, or null.</param>
    /// <param name="alwaysLoser">The <c>tf_always_loser</c> value sent, or null to send none.</param>
    /// <param name="atTick">The snapshot whose packet carries it; null for the signon.</param>
    /// <param name="snapshots">The snapshots, in tick order.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfGesturesSendingAlwaysLoserAt(
        float intervalPerTick,
        int team,
        int playerClass,
        (int RoundState, int WinningTeam, int MatchGroup)? rules,
        string? alwaysLoser,
        int? atTick,
        params GestureSnapshot[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        DemoSchema schema = SchemaWithGestures();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        ServerInfoMessage serverInfo = ServerInfo(intervalPerTick) with
        {
            PlayerSlot = snapshots.Length == 0 ? SourceTvSlot : snapshots[0].RecorderSlot,
        };
        // `sv_client_min_interp_ratio -1` leaves the window to the client (`ClientInterp.Amount`), so a test can decode
        // with no window at all and have an event fire on the tick it arrives (B437) — or with the default, a tenth late.
        List<INetMessage> signon =
        [
            serverInfo,
            new SetConVarMessage([new KeyValuePair<string, string>("sv_client_min_interp_ratio", "-1")]),
        ];

        if (alwaysLoser is not null && atTick is null)
        {
            signon.Add(new SetConVarMessage([new KeyValuePair<string, string>("tf_always_loser", alwaysLoser)]));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, [.. signon]),
            SyntheticDemo.DataTables(schema),
        ];

        bool present = false;
        bool weaponPresent = false;
        int lastSerial = 1;

        for (int index = 0; index < snapshots.Length; index++)
        {
            GestureSnapshot snapshot = snapshots[index];
            List<DecodedEntity> entities = [];

            if (snapshot.Dormant)
            {
                entities.Add(new DecodedEntity(1, PlayerClassId, lastSerial, EntityUpdateType.Leave, []));
                present = false;
            }
            else
            {
                entities.Add(Entity(decoder, PlayerClassId, 1, GesturePlayerValues(snapshot, team, playerClass)) with
                {
                    SerialNumber = snapshot.Serial,
                    UpdateType = present && snapshot.Serial == lastSerial ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                });
                present = true;
                lastSerial = snapshot.Serial;
            }

            if (snapshot.WeaponItem is { } weaponItem)
            {
                entities.Add(Entity(
                    decoder,
                    snapshot.SniperRifle ? GestureSniperRifleClassId : GestureWeaponClassId,
                    GestureWeaponEntityIndex,
                    new Dictionary<string, PropertyValue>
                    {
                        ["DT_ScriptCreatedItem.m_iItemDefinitionIndex"] = PropertyValue.FromInt(weaponItem),
                    }) with
                {
                    SerialNumber = 1,
                    UpdateType = weaponPresent ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                });
                weaponPresent = true;
            }

            if (index == 0 && rules is { } round)
            {
                entities.Add(Entity(
                    decoder,
                    GestureRulesClassId,
                    GestureRulesEntityIndex,
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_iRoundState"] = PropertyValue.FromInt(round.RoundState),
                        ["m_iWinningTeam"] = PropertyValue.FromInt(round.WinningTeam),
                        ["m_nMatchGroupType"] = PropertyValue.FromInt(round.MatchGroup),
                        ["m_pszTeamGoalStringRed"] = PropertyValue.FromString("#Goal"),
                    }) with { SerialNumber = 1 });
            }

            if (index == 0 && snapshot.PlayerResource)
            {
                entities.Add(Entity(
                    decoder,
                    GestureResourceClassId,
                    GestureResourceEntityIndex,
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_iTeam.001"] = PropertyValue.FromInt(team),
                        ["m_iPlayerClass.001"] = PropertyValue.FromInt(playerClass),
                    }) with { SerialNumber = 1 });
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            List<INetMessage> messages =
            [
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? snapshots[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body),
            ];

            if (alwaysLoser is not null && atTick == snapshot.Tick)
            {
                messages.Insert(0, new SetConVarMessage([new KeyValuePair<string, string>("tf_always_loser", alwaysLoser)]));
            }

            if (snapshot.Events.Count + snapshot.Blasts > 0)
            {
                List<DecodedTempEntity> sent = [.. snapshot.Events.Select(anEvent => AnimEvent(decoder, 1, anEvent))];

                for (int blast = 0; blast < snapshot.Blasts; blast++)
                {
                    sent.Add(new DecodedTempEntity(
                        GestureExplosionClassId,
                        DelaySeconds: 0f,
                        SyntheticEffects.Properties(decoder, GestureExplosionClassId, new Dictionary<string, PropertyValue>
                        {
                            ["m_vecOrigin[0]"] = PropertyValue.FromFloat(snapshot.X),
                            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(snapshot.Z),
                            ["m_iWeaponID"] = PropertyValue.FromInt(22),
                            ["entindex"] = PropertyValue.FromInt(-1),
                            ["m_iCustomParticleIndex"] = PropertyValue.FromInt(-1),
                        })));
                }

                byte[] effects = decoder.EncodeTempEntities(sent, reliable: false, lengthBits: 0);

                messages.Add(new TempEntitiesMessage(Count: sent.Count, BodyBits: effects.Length * 8, Body: effects));
            }

            // As every real packet opens. Without it the client's clock during each read stands still, so every sample of a
            // history takes one stamp and replaces the last.
            messages.Insert(0, new NetTickMessage(snapshot.Tick, 0, 0));

            if (snapshot.SetPause is { } paused)
            {
                messages.Add(new SetPauseMessage(paused));
            }

            // After the signon's server info, as the reader reads it: the temp entities' length field is a VarInt at this
            // protocol and a 17-bit field before ServerInfo, and a packet written without it is read nine bits out.
            commands.Add(SyntheticDemo.PacketAfter(serverInfo, snapshot.Tick, [.. messages]));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// A point-of-view recording whose recorder (entity 1, red) is dominated by entity 2 (blu), both connected by the player
    /// resource, with the server's <c>mp_tournament</c> and <c>tf_tournament_hide_domination_icons</c> sent at signon
    /// (B823 review 4): the nemesis icon over entity 2 is what those two decide.
    /// </summary>
    /// <param name="tournament">The text sent for <c>mp_tournament</c>.</param>
    /// <param name="hide">The text sent for <c>tf_tournament_hide_domination_icons</c>.</param>
    /// <returns>A demo's bytes, one snapshot at tick 100.</returns>
    public static byte[] DemoOfANemesis(string tournament, string hide)
    {
        DemoSchema gestures = SchemaWithGestures();

        // The gesture schema's own resource, with `m_bConnected` appended.
        int resourceClassId = GestureResourceClassId;
        DemoSchema schema = new(
            [
                .. gestures.Tables.Select(table => table.Name switch
                {
                    "DT_TFPlayerShared" => table with { Properties = [.. table.Properties, Table("m_bPlayerDominatingMe", "m_bPlayerDominatingMe")] },
                    "DT_TFPlayerResource" => table with { Properties = [.. table.Properties, Table("m_bConnected", "m_bConnected")] },
                    _ => table,
                }),

                // tf_player_shared.cpp:523: one bool per player slot, `MAX_PLAYERS_ARRAY_SAFE` (102) of them.
                new SendTable("m_bPlayerDominatingMe", NeedsDecoder: true,
                    [.. Enumerable.Range(0, 102).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 1))]),
                ArrayTable("m_bConnected", bits: 2),
            ],
            gestures.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        ServerInfoMessage serverInfo = ServerInfo(0.015f, playerSlot: 0, sourceTv: false);
        GestureSnapshot standing = new(100, 0f, PlayerActivityState.OnGround);

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>(GesturePlayerValues(standing, SceneTeams.Red, 1))
            {
                ["m_bPlayerDominatingMe.002"] = PropertyValue.FromInt(1),
            }),
            Entity(decoder, PlayerClassId, 2, GesturePlayerValues(standing, SceneTeams.Blu, 1)),
            Entity(decoder, resourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue>
            {
                ["m_iTeam.001"] = PropertyValue.FromInt(SceneTeams.Red),
                ["m_iTeam.002"] = PropertyValue.FromInt(SceneTeams.Blu),
                ["m_bConnected.001"] = PropertyValue.FromInt(1),
                ["m_bConnected.002"] = PropertyValue.FromInt(1),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                serverInfo,
                new SetConVarMessage(
                [
                    new KeyValuePair<string, string>("mp_tournament", tournament),
                    new KeyValuePair<string, string>("tf_tournament_hide_domination_icons", hide),
                ])),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.PacketAfter(
                serverInfo,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>What <see cref="DemoOfGestures"/> sends for its player on one snapshot.</summary>
    private static Dictionary<string, PropertyValue> GesturePlayerValues(GestureSnapshot snapshot, int team, int playerClass)
    {
        Dictionary<string, PropertyValue> values = GesturePlayerFields(snapshot, team, playerClass);

        if (snapshot.EyeYaw is { } eyeYaw)
        {
            values["m_angEyeAngles[1]"] = PropertyValue.FromFloat(eyeYaw);
        }

        if (snapshot.DisguiseClass is { } disguiseClass)
        {
            values["m_nDisguiseClass"] = PropertyValue.FromInt(disguiseClass);
        }

        return values;
    }

    private static Dictionary<string, PropertyValue> GesturePlayerFields(GestureSnapshot snapshot, int team, int playerClass) =>
        new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(snapshot.X, 0f),
            ["m_iAirDash"] = PropertyValue.FromInt(snapshot.AirDash),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(snapshot.Z),
            ["m_fFlags"] = PropertyValue.FromInt(snapshot.Flags),
            ["m_lifeState"] = PropertyValue.FromInt(snapshot.LifeState),
            ["m_fEffects"] = PropertyValue.FromInt(snapshot.Effects),
            ["m_nWaterLevel"] = PropertyValue.FromInt(snapshot.WaterLevel),

            // Qualified, because the fixture's DT_TFPlayer declares an m_iTeamNum too and the demo reads this one.
            ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(team),
            ["m_iClass"] = PropertyValue.FromInt(playerClass),
            ["m_iszCustomModel"] = PropertyValue.FromString(snapshot.CustomModel),
            ["m_bUseClassAnimations"] = PropertyValue.FromInt(snapshot.UsesClassAnimations ? 1 : 0),
            ["m_vecCustomModelOffset"] = PropertyValue.FromVector(
                snapshot.CustomModelOffset.X, snapshot.CustomModelOffset.Y, snapshot.CustomModelOffset.Z),
            ["m_angCustomModelRotation"] = PropertyValue.FromVector(
                snapshot.CustomModelRotation.Pitch, snapshot.CustomModelRotation.Yaw, snapshot.CustomModelRotation.Roll),
            ["m_bCustomModelRotates"] = PropertyValue.FromInt(snapshot.CustomModelRotates ? 1 : 0),
            ["m_bCustomModelRotationSet"] = PropertyValue.FromInt(snapshot.CustomModelRotationSet ? 1 : 0),
            ["m_bCustomModelVisibleToSelf"] = PropertyValue.FromInt(snapshot.CustomModelVisibleToSelf ? 1 : 0),
            ["m_nPlayerCond"] = PropertyValue.FromInt(snapshot.PlayerCond),
            ["m_nPlayerCondEx2"] = PropertyValue.FromInt(snapshot.PlayerCondEx2),

            // The serial above the eleven index bits: 1 unless the test says otherwise.
            ["m_hGrapplingHookTarget"] = PropertyValue.FromInt(
                snapshot.GrapplingHookTarget is { } target
                    ? target | (snapshot.GrapplingHookSerial << 11)
                    : InvalidNetworkedHandle),
            ["DT_BaseCombatCharacter.m_hActiveWeapon"] = PropertyValue.FromInt(
                snapshot.WeaponItem is not null ? GestureWeaponEntityIndex | (1 << 11) : InvalidNetworkedHandle),
        };

    /// <summary>One <c>CTEPlayerAnimEvent</c>, carrying every field as a full update.</summary>
    private static DecodedTempEntity AnimEvent(EntityDecoder decoder, int player, PlayerAnimEvent anEvent)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(AnimEventClassId);

        List<DecodedProperty> properties =
        [
            new(IndexOf(flat, "m_iPlayerIndex"), flat[IndexOf(flat, "m_iPlayerIndex")], PropertyValue.FromInt(player)),
            new(IndexOf(flat, "m_iEvent"), flat[IndexOf(flat, "m_iEvent")], PropertyValue.FromInt((int)anEvent)),
            new(IndexOf(flat, "m_nData"), flat[IndexOf(flat, "m_nData")], PropertyValue.FromInt(0)),
        ];

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedTempEntity(ClassId: AnimEventClassId, DelaySeconds: 0f, Properties: properties);
    }

    /// <summary>
    /// The player schema with the tables <see cref="DemoOfGestures"/> needs: the class and its custom model, the
    /// conditions, the grappling hook, the round, and the temp entity a gesture travels in.
    /// </summary>
    /// <remarks>
    /// **A variant rather than a change to <see cref="Schema()"/>**, for the reason
    /// <see cref="SchemaWithConditions"/> gives: a property added to the shared schema shifts every flattened index
    /// for every test that uses it. The round state is reached through
    /// <c>teamplayroundbased_gamerules_data</c> as TF2's proxy reaches it, so the key the demo reads is
    /// <c>DT_TeamplayRoundBasedRules.m_iRoundState</c>.
    /// </remarks>
    private static DemoSchema SchemaWithGestures()
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);

        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name switch
                {
                    "DT_TFPlayer" => table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            UnsignedInt("m_hGrapplingHookTarget", bits: 21),
                            Table("playerclass", "DT_TFPlayerClassShared"),
                            Table("playershared", "DT_TFPlayerShared"),
                            Table("bcc", "DT_BaseCombatCharacter"),
                        ],
                    },
                    _ => table,
                });
        }

        // The held weapon (B437): its handle on the player, its item on the weapon.
        tables.Add(new SendTable("DT_BaseCombatCharacter", NeedsDecoder: true, [UnsignedInt("m_hActiveWeapon", bits: 21)]));
        tables.Add(new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true, [UnsignedInt("m_iItemDefinitionIndex", bits: 16)]));
        tables.Add(new SendTable("DT_GestureWeapon", NeedsDecoder: true, [Table("m_Item", "DT_ScriptCreatedItem")]));

        tables.Add(new SendTable("DT_TFPlayerClassShared", NeedsDecoder: true,
        [
            UnsignedInt("m_iClass", bits: 4),
            String("m_iszCustomModel"),
            UnsignedInt("m_bUseClassAnimations", bits: 1),
            NoScaleVector("m_vecCustomModelOffset"),
            NoScaleVector("m_angCustomModelRotation"),
            UnsignedInt("m_bCustomModelRotates", bits: 1),
            UnsignedInt("m_bCustomModelRotationSet", bits: 1),
            UnsignedInt("m_bCustomModelVisibleToSelf", bits: 1),
        ]));
        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            UnsignedInt("m_nPlayerCond", bits: 32),
            UnsignedInt("m_iAirDash", bits: 4),
            UnsignedInt("m_nPlayerCondEx2", bits: 32),
            UnsignedInt("m_nDisguiseClass", bits: 4),
        ]));
        tables.Add(new SendTable("DT_TeamplayRoundBasedRules", NeedsDecoder: true,
        [
            Int("m_iRoundState", bits: 5),
            Int("m_iWinningTeam", bits: 8),
        ]));
        // `SendPropInt( SENDINFO( m_nMatchGroupType ) )` (tf_gamerules.cpp:1536): the default width, 32 bits and
        // signed, so "no match group", -1, travels as itself.
        tables.Add(new SendTable("DT_TFGameRules", NeedsDecoder: true, [Int("m_nMatchGroupType", bits: 32), String("m_pszTeamGoalStringRed")]));
        tables.Add(new SendTable("DT_TFGameRulesProxy", NeedsDecoder: true,
        [
            Table("teamplayroundbased_gamerules_data", "DT_TeamplayRoundBasedRules"),
            Table("tf_gamerules_data", "DT_TFGameRules"),
        ]));
        tables.Add(new SendTable("DT_TEPlayerAnimEvent", NeedsDecoder: true,
        [
            UnsignedInt("m_iPlayerIndex", bits: 7),
            UnsignedInt("m_iEvent", bits: 6),
            Int("m_nData", bits: 32),
        ]));

        // The resource a `PlayerResource` demo sends, as `SchemaWithResource` declares it; listed last, so no other class
        // or table moves.
        tables.Add(ArrayTable("m_iTeam"));
        tables.Add(ArrayTable("m_iPlayerClass"));
        tables.Add(new SendTable("DT_TFPlayerResource", NeedsDecoder: true,
        [
            Table("m_iTeam", "m_iTeam"),
            Table("m_iPlayerClass", "m_iPlayerClass"),
        ]));
        tables.Add(SyntheticEffects.ExplosionTable);

        return new DemoSchema(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(GestureRulesClassId, "CTFGameRulesProxy", "DT_TFGameRulesProxy"),
                new ServerClass(AnimEventClassId, "CTEPlayerAnimEvent", "DT_TEPlayerAnimEvent"),
                new ServerClass(GestureWeaponClassId, GestureWeaponClass, "DT_GestureWeapon"),
                new ServerClass(GestureSniperRifleClassId, "CTFSniperRifle", "DT_GestureWeapon"),
                new ServerClass(GestureResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
                new ServerClass(GestureExplosionClassId, "CTETFExplosion", "DT_TETFExplosion"),
            ]);
    }

    /// <summary>The hat <see cref="DemoOfACorpse"/>'s dead player wears with <c>gear</c>, model index 1.</summary>
    public const string CorpseHat = "models/player/items/soldier/soldier_hat.mdl";

    /// <summary>The gun he carries with <c>gear</c>, model index 2.</summary>
    public const string CorpseGun = "models/weapons/w_models/w_shotgun.mdl";

    /// <summary>His second hat with <c>gear</c>, model index 3.</summary>
    public const string CorpseSecondHat = "models/player/items/soldier/soldier_helmet.mdl";

    /// <summary>The first hat's <c>VISION_MODE_PYRO</c> override with <c>pyroHat</c>, model index 4.</summary>
    public const string CorpsePyroHat = "models/player/items/pyro/pyro_hat_pyrovision.mdl";

    /// <summary>The second hat with <c>bombs</c>, model index 5: a row of the <c>"weapons"</c> translation block.</summary>
    public const string CorpseBombs = "models/player/items/demo/demo_bombs.mdl";

    /// <summary><see cref="CorpseBombs"/> translated under <c>TF_VISION_FILTER_PYRO</c>, model index 6.</summary>
    public const string CorpseBombsPyro = "models/player/items/all_class/mtp_bottle_demo.mdl";

    /// <summary>The B.A.S.E. Jumper's closed pack, the first hat with <c>parachute</c>, model index 7.</summary>
    public const string CorpsePackClosed = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack.mdl";

    /// <summary>Its open pack, model index 8.</summary>
    public const string CorpsePackOpen = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack_open.mdl";

    /// <summary>
    /// The recorder, entity 1 on RED, and a BLU player, entity 2, entering with the corpse that names him; then, on a
    /// second tick, the same three again (B763).
    /// </summary>
    /// <param name="playerClass">The dead player's <c>m_iClass</c>, and the corpse's.</param>
    /// <param name="customModel">His <c>m_iszCustomModel</c> at death; empty for none.</param>
    /// <param name="disguised">Whether he died disguised, so drawn as his disguise to the RED recorder.</param>
    /// <param name="laterCustomModel">His custom model on the second tick, after the corpse was made.</param>
    /// <param name="disguiseClass">His <c>m_nDisguiseClass</c>; null leaves it unsent.</param>
    /// <param name="ghost">Whether he died in <c>TF_COND_HALLOWEEN_GHOST_MODE</c>.</param>
    /// <param name="deadTeam">His team: BLU, an enemy of the RED recorder, unless a test says otherwise.</param>
    /// <param name="recorderSlot">`svc_ServerInfo`'s player slot: 0 is the RED player; 9 names nobody in the demo.</param>
    /// <param name="dispenser">Whether he died in <c>TF_COND_DISGUISED_AS_DISPENSER</c>.</param>
    /// <param name="crouched">Whether he died crouched, `FL_DUCKING`.</param>
    /// <param name="onGround">Whether his <c>m_hGroundEntity</c> names an entity rather than the invalid handle.</param>
    /// <param name="groundSerial">The serial his ground handle carries; the recorder it names is serial 1.</param>
    /// <param name="standsAfter">Whether, on the second tick, he is out of the condition, standing and off the ground.</param>
    /// <param name="resourceTeam">
    /// His team as a <c>CTFPlayerResource</c> states it, beside his entity's <paramref name="deadTeam"/>; null sends no resource.
    /// </param>
    /// <param name="eyeYaw">His eye yaw at death, which the corpse faces; null sends none.</param>
    /// <param name="laterEyeYaw">His eye yaw on the second tick, after the corpse was made; null repeats <paramref name="eyeYaw"/>.</param>
    /// <param name="corpseLater">
    /// What happens to the corpse after the second tick, one packet each: a <c>Leave</c>, an <c>Enter</c> back with the same
    /// serial, or a <c>Delete</c> (D283 group F).
    /// </param>
    /// <param name="turnsLater">The dead player's eye yaw sent again at later ticks, merged with <paramref name="corpseLater"/>.</param>
    /// <param name="replacedAt">A tick at which a <c>CTFPlayerResource</c> with a new serial takes the corpse's slot.</param>
    /// <param name="fullPacketAt">A tick at which a full packet sends the two players and not the corpse, after everything else.</param>
    /// <param name="gear">
    /// Whether the dead player wears <see cref="CorpseHat"/> (item 30, a <c>CTFWearable</c> at 10) and
    /// <see cref="CorpseSecondHat"/> (item 31, at 13), and carries <see cref="CorpseGun"/> as two <c>CTFShotgun</c>s (item 199
    /// at 11, item 200 at 12), each bone-merged under his <c>moveparent</c>. His lists disagree with entity order:
    /// <c>m_hMyWeapons</c> is 12 then 11, <c>m_hMyWearables</c> 10 then 13. A third hat (item 32, at 14) hangs off him in
    /// neither list.
    /// </param>
    /// <param name="gearLists">Whether the schema has his <c>m_hMyWeapons</c> and <c>m_hMyWearables</c> at all, with <c>gear</c>.</param>
    /// <param name="dataTablesAgain">Whether a second <c>dem_datatables</c> follows every packet.</param>
    /// <param name="pyroHat">Whether the hat at 10 sends <see cref="CorpsePyroHat"/> as its <c>VISION_MODE_PYRO</c> override.</param>
    /// <param name="recorderTeam">The recorder's team; 1 makes him a spectator.</param>
    /// <param name="wearablesList">With <c>gearLists</c>, whether <c>m_hMyWearables</c> is in the schema beside <c>m_hMyWeapons</c>.</param>
    /// <param name="parachute">
    /// Whether the hat at 10 is a B.A.S.E. Jumper (<see cref="CorpsePackClosed"/>, owned by the dead player), and he holds
    /// <c>TF_COND_PARACHUTE_ACTIVE</c> on the first two ticks; every later update of him clears it, as the death does.
    /// </param>
    /// <param name="bombs">Whether the hat at 13 is <see cref="CorpseBombs"/>.</param>
    /// <param name="gearAt">A tick at which every piece of gear is sent again, as a delta.</param>
    /// <param name="gearOnce">Whether the gear is sent only by the first packet, so no later update reaches it.</param>
    /// <param name="gearAfterCorpse">Whether the gear sent at <paramref name="gearAt"/> is a second packet of its command.</param>
    /// <param name="undisguisedLater">Whether his updates at <paramref name="turnsLater"/> clear <c>TF_COND_DISGUISED</c>, as a death does.</param>
    /// <param name="gearCommandAfterCorpse">
    /// With <paramref name="gearAfterCorpse"/>, whether that second packet is a command of its own at the same tick.
    /// </param>
    /// <param name="updatedTwiceAt">
    /// A tick whose command sends him first alone, `TF_COND_DISGUISED` as its first value says, then again in a second packet
    /// with that tick's other entities, as its second says.
    /// </param>
    /// <param name="gearUpdatedAtCreation">Whether the first entities' command sends the gear again, as a second packet.</param>
    /// <param name="corpseAfterFullPacket">
    /// With <paramref name="fullPacketAt"/>, whether a new corpse follows the full packet in a second packet of its command; the
    /// full packet's players clear `TF_COND_DISGUISED` with <paramref name="undisguisedLater"/>.
    /// </param>
    /// <param name="asRecorded">
    /// Whether the first entities' packet, at 100, is the recording's first full one, read at playback start
    /// (<see cref="SyntheticDemo.AsRecorded"/>), rather than after <see cref="SyntheticDemo.SignonFull"/>.
    /// </param>
    /// <param name="corpseRemadeAt">
    /// A tick at which a new corpse, with a new serial, takes the first's slot beside that tick's other entities; with its
    /// second value, a packet before them updates the first corpse.
    /// </param>
    /// <param name="gearRemadeAt">
    /// A tick at which every piece of gear is made again, with new serials: beside that tick's other entities, or, with its
    /// second value, in a packet of its own before them.
    /// </param>
    /// <param name="ownerLate">
    /// Whether the dead player first arrives in the second packet, after his gear, whose parent handle the first packet
    /// cannot resolve; the first packet sends no corpse either, so one needs <paramref name="corpseLater"/>.
    /// </param>
    /// <param name="madeTwiceAt">
    /// A tick whose command makes a corpse in the first's slot, then, in a second packet, another with a new serial there.
    /// </param>
    /// <param name="damageCustom">Each corpse's <c>m_iDamageCustom</c>, in the schema only when given.</param>
    /// <param name="playerHandle">Whether the corpse names its player by <c>m_hPlayer</c>, the newer era's handle (B319).</param>
    /// <param name="ownerReturnsAt">
    /// A tick the dead player is deleted the tick before and made again, in a second packet after that tick's own.
    /// </param>
    /// <param name="feignDeath">Whether each corpse is a feign death (<c>m_bFeignDeath</c>), in the schema only when set.</param>
    /// <param name="disguiseTeam">The dead player's <c>m_nDisguiseTeam</c>, in the schema only when set.</param>
    /// <param name="wasDisguised">
    /// Whether each corpse says <c>m_bWasDisguised</c>, and the second hat is the disguise's; both in the schema only when set.
    /// </param>
    /// <param name="corpseFlags">More of `DT_TFRagdoll`'s flags, each in the schema and set on each corpse (B1092).</param>
    /// <param name="corpseClass">The corpse's <c>m_iClass</c> where the player is of another by now (B1392); null for his.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **The capture is what this specimen exists for**: <c>CreateTFRagdoll</c> asks the PLAYER for the model when the
    /// corpse is made (`c_tf_player.cpp:688-691`), so the corpse alone cannot carry it, and asks once. The corpse names
    /// its player by <c>m_iPlayerIndex</c>, the older era's field, which is an entity index as it stands (B319).
    /// </remarks>
    public static byte[] DemoOfACorpse(
        int playerClass, string customModel, bool disguised = false, string? laterCustomModel = null, int? disguiseClass = null,
        bool ghost = false, int deadTeam = SceneTeams.Blu, byte recorderSlot = 0, bool dispenser = false, bool crouched = false,
        bool onGround = true, int groundSerial = 1, bool standsAfter = false, int? resourceTeam = null, float? eyeYaw = null,
        float? laterEyeYaw = null, IReadOnlyList<(int Tick, EntityUpdateType Update)>? corpseLater = null,
        IReadOnlyList<(int Tick, float EyeYaw)>? turnsLater = null, int? replacedAt = null, int? fullPacketAt = null,
        bool gear = false, bool dataTablesAgain = false, bool pyroHat = false, bool gearLists = true, int recorderTeam = SceneTeams.Red,
        bool wearablesList = true, bool parachute = false, bool bombs = false, int? gearAt = null, bool gearOnce = false,
        bool undisguisedLater = false, bool gearAfterCorpse = false, bool gearCommandAfterCorpse = false,
        (int Tick, bool FirstDisguised, bool SecondDisguised)? updatedTwiceAt = null, bool gearUpdatedAtCreation = false,
        bool corpseAfterFullPacket = false, bool asRecorded = false, (int Tick, bool TouchedFirst)? corpseRemadeAt = null,
        (int Tick, bool Alone)? gearRemadeAt = null, bool ownerLate = false, int? madeTwiceAt = null, int? damageCustom = null,
        bool playerHandle = false, int? ownerReturnsAt = null, bool feignDeath = false, int? disguiseTeam = null,
        bool wasDisguised = false, IReadOnlyList<string>? corpseFlags = null, int? corpseClass = null)
    {
        const int RagdollClassId = 5;
        const int CorpseResourceClassId = 6;
        const int WearableClassId = 7;
        const int ShotgunClassId = 8;
        const int HatEntityIndex = 10;
        const int GunEntityIndex = 11;
        const int SecondGunEntityIndex = 12;
        const int SecondHatEntityIndex = 13;
        const int UnlistedHatEntityIndex = 14;
        const int BoneMergeEffect = 1;
        const int RagdollEntityIndex = 40;
        const int Dead = 2;
        const int DisguisedCondition = 1 << PlayerConditions.Disguised;
        const int Ducking = 2;
        const int OnGroundFlag = 1;
        // The fixture has no worldspawn, so he stands on the recorder (entity 1): any entity the handle resolves to is a
        // ground entity, and only whether there is one is read.
        const int GroundSerial = 1;
        DemoSchema gestures = SchemaWithGestures();
        // The dead player's lists, as `DemoWithLoadout` sends them.
        bool lists = gear && gearLists;
        // Protocols 11 and 14 send `m_hMyWeapons` alone (finding 118).
        bool wearing = lists && wearablesList;
        SendProperty[] loadout =
        [
            .. lists ? [Table("m_hMyWeapons", "m_hMyWeapons")] : Array.Empty<SendProperty>(),
            .. wearing ? [Table("m_hMyWearables", "_ST_m_hMyWearables_8")] : Array.Empty<SendProperty>(),
        ];
        SendTable[] loadoutTables =
        [
            .. lists
                ? [new SendTable("m_hMyWeapons", NeedsDecoder: true,
                    [.. Enumerable.Range(0, 48).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 21))])]
                : Array.Empty<SendTable>(),
            .. wearing
                ?
                [
                    new SendTable("_ST_m_hMyWearables_8", NeedsDecoder: true,
                    [
                        Table("lengthproxy", "_LPT_m_hMyWearables_8"),
                        .. Enumerable.Range(0, 8).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 21)),
                    ]),
                    new SendTable("_LPT_m_hMyWearables_8", NeedsDecoder: true, [UnsignedInt("lengthprop8", bits: 4)]),
                ]
                : Array.Empty<SendTable>(),
        ];
        DemoSchema schema = new(
            [
                .. gestures.Tables.Select(table => table.Name switch
                {
                    // The dispenser's inputs (B766): `m_nPlayerCondEx` holds conditions 32 to 63, and the ground entity is
                    // `DT_LocalPlayerExclusive`'s (player.cpp:8117-8138).
                    "DT_TFPlayer" => table with
                    {
                        Properties = [.. table.Properties, Table("localdata", "DT_LocalPlayerExclusive"), .. loadout],
                    },
                    "DT_TFPlayerShared" => table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            UnsignedInt("m_nPlayerCondEx", bits: 32),
                            .. disguiseTeam is null ? Array.Empty<SendProperty>() : [UnsignedInt("m_nDisguiseTeam", bits: 3)],
                        ],
                    },

                    // The gear's parent (`SENDINFO_NAME( m_hMoveParent, moveparent )`, `baseentity.cpp:287`), appended.
                    "DT_BaseEntity" => table with
                    {
                        Properties = [.. table.Properties, UnsignedInt("moveparent", bits: 21), UnsignedInt("m_hOwnerEntity", bits: 21)],
                    },
                    _ => table,
                }),
                new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true, [UnsignedInt("m_hGroundEntity", bits: 21)]),
                new SendTable("DT_TFWearable", NeedsDecoder: true,
                [
                    Table("baseclass", "DT_BaseEntity"),
                    Table("m_Item", "DT_ScriptCreatedItem"),
                    Table("m_nModelIndexOverrides", "m_nModelIndexOverrides"),
                    UnsignedInt("m_hWeaponAssociatedWith", bits: 21),
                    .. wasDisguised ? [UnsignedInt("m_bDisguiseWearable", bits: 1)] : Array.Empty<SendProperty>(),
                ]),
                // `MAX_VISION_MODES` elements, keyed as the real trace keys them.
                new SendTable("m_nModelIndexOverrides", NeedsDecoder: true,
                    [.. Enumerable.Range(0, 4).Select(mode => UnsignedInt(mode.ToString("D3", CultureInfo.InvariantCulture), bits: 13))]),
                .. loadoutTables,
                new SendTable("DT_CorpseShotgun", NeedsDecoder: true,
                    [Table("baseclass", "DT_BaseEntity"), Table("m_Item", "DT_ScriptCreatedItem")]),
                new SendTable("DT_TFRagdoll", NeedsDecoder: true,
                [
                    UnsignedInt("m_iClass", bits: 4),
                    UnsignedInt("m_iTeam", bits: 3),
                    playerHandle ? UnsignedInt("m_hPlayer", bits: 21) : UnsignedInt("m_iPlayerIndex", bits: 7),
                    .. damageCustom is null ? Array.Empty<SendProperty>() : [UnsignedInt("m_iDamageCustom", bits: 8)],
                    .. feignDeath ? [UnsignedInt("m_bFeignDeath", bits: 1)] : Array.Empty<SendProperty>(),
                    .. wasDisguised ? [UnsignedInt("m_bWasDisguised", bits: 1)] : Array.Empty<SendProperty>(),
                    .. (corpseFlags ?? []).Select(static flag => UnsignedInt(flag, bits: 1)),
                ]),
                ArrayTable("m_iTeam"),
                new SendTable("DT_TFPlayerResource", NeedsDecoder: true, [Table("m_iTeam", "m_iTeam")]),
            ],
            [
                .. gestures.ServerClasses,
                new ServerClass(RagdollClassId, "CTFRagdoll", "DT_TFRagdoll"),
                new ServerClass(CorpseResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
                new ServerClass(WearableClassId, "CTFWearable", "DT_TFWearable"),
                new ServerClass(ShotgunClassId, "CTFShotgun", "DT_CorpseShotgun"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        ServerInfoMessage serverInfo = ServerInfo(0.015f) with { PlayerSlot = recorderSlot };

        // Bone-merged under the dead player, entity 2, whose serial is his index (`Entity`).
        DecodedEntity Gear(int classId, int index, int model, int item, EntityUpdateType update, int pyroModel = 0)
        {
            Dictionary<string, PropertyValue> values = new()
            {
                ["m_nModelIndex"] = PropertyValue.FromInt(model),
                ["m_fEffects"] = PropertyValue.FromInt(BoneMergeEffect),
                ["moveparent"] = PropertyValue.FromInt(Dead | (Dead << 11)),
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(item),
            };
            if (pyroModel > 0)
            {
                values["m_nModelIndexOverrides.001"] = PropertyValue.FromInt(pyroModel);
            }

            // The first hat is the first gun's, and the second names a serial that slot no longer holds (B1002).
            if (index is HatEntityIndex or SecondHatEntityIndex)
            {
                int serial = index == HatEntityIndex ? GunEntityIndex : GunEntityIndex + 1;
                values["m_hWeaponAssociatedWith"] = PropertyValue.FromInt(GunEntityIndex | (serial << 11));
            }

            // The second hat states a team, RED's, and no other gear does (B1002).
            if (index == SecondHatEntityIndex)
            {
                values["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);

                if (wasDisguised)
                {
                    values["m_bDisguiseWearable"] = PropertyValue.FromInt(1);
                }
            }

            // The pack's owner, whose condition opens it (`tf_item_wearable.cpp:476-494`).
            if (parachute && index == HatEntityIndex)
            {
                values["m_hOwnerEntity"] = PropertyValue.FromInt(Dead | (Dead << 11));
            }

            return Entity(decoder, classId, index, values) with { UpdateType = update };
        }
        int hatOverride = pyroHat ? 4 : 0;
        int hatModel = parachute ? 7 : 1;
        int secondHatModel = bombs ? 5 : 3;
        IEnumerable<DecodedEntity> Worn(EntityUpdateType update) => gear && (update == EntityUpdateType.Enter || !gearOnce)
            ?
            [
                Gear(WearableClassId, HatEntityIndex, hatModel, 30, update, hatOverride),
                Gear(ShotgunClassId, GunEntityIndex, 2, 199, update),
                Gear(ShotgunClassId, SecondGunEntityIndex, 2, 200, update),
                Gear(WearableClassId, SecondHatEntityIndex, secondHatModel, 31, update),
                Gear(WearableClassId, UnlistedHatEntityIndex, 3, 32, update),
            ]
            : [];
        Dictionary<string, PropertyValue> listed = [];
        if (disguiseTeam is { } posedAs)
        {
            listed["m_nDisguiseTeam"] = PropertyValue.FromInt(posedAs);
        }

        if (lists)
        {
            listed["m_hMyWeapons.000"] = LoadoutHandle(SecondGunEntityIndex);
            listed["m_hMyWeapons.001"] = LoadoutHandle(GunEntityIndex);
        }

        if (wearing)
        {
            listed["_LPT_m_hMyWearables_8.lengthprop8"] = PropertyValue.FromInt(2);
            listed["_ST_m_hMyWearables_8.000"] = LoadoutHandle(HatEntityIndex);
            listed["_ST_m_hMyWearables_8.001"] = LoadoutHandle(SecondHatEntityIndex);
        }

        // A player resource, between the players and the corpse in index order, when the test states his team there too.
        IEnumerable<DecodedEntity> Resource(EntityUpdateType update) => resourceTeam is { } stated
            ?
            [
                Entity(decoder, CorpseResourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue>
                {
                    ["m_iTeam.001"] = PropertyValue.FromInt(SceneTeams.Red),
                    ["m_iTeam.002"] = PropertyValue.FromInt(stated),
                }) with
                {
                    UpdateType = update,
                },
            ]
            : [];

        DecodedEntity Corpse(EntityUpdateType update)
        {
            Dictionary<string, PropertyValue> sent = new()
            {
                ["m_iClass"] = PropertyValue.FromInt(corpseClass ?? playerClass),
                ["m_iTeam"] = PropertyValue.FromInt(deadTeam),
                [playerHandle ? "m_hPlayer" : "m_iPlayerIndex"] = PropertyValue.FromInt(playerHandle ? Dead | (Dead << 11) : Dead),
            };
            if (damageCustom is { } how)
            {
                sent["m_iDamageCustom"] = PropertyValue.FromInt(how);
            }

            if (feignDeath)
            {
                sent["m_bFeignDeath"] = PropertyValue.FromInt(1);
            }

            foreach (string flag in corpseFlags ?? [])
            {
                sent[flag] = PropertyValue.FromInt(1);
            }

            if (wasDisguised)
            {
                sent["m_bWasDisguised"] = PropertyValue.FromInt(1);
            }

            return Entity(decoder, RagdollClassId, RagdollEntityIndex, sent) with { UpdateType = update };
        }

        // `TF_COND_PARACHUTE_ACTIVE` is condition 80, bit 16 of `m_nPlayerCondEx2`.
        List<DecodedEntity> Entities(
            string worn, EntityUpdateType update, bool asDied, float? yaw, bool parachuting = false, bool undisguised = false,
            bool? disguisedNow = null) =>
        [
            Entity(decoder, PlayerClassId, 1, GesturePlayerValues(new GestureSnapshot(100, 0f, 0), recorderTeam, 3)) with
            {
                UpdateType = update,
                SerialNumber = GroundSerial,
            },
            Entity(decoder, PlayerClassId, Dead, new Dictionary<string, PropertyValue>(GesturePlayerValues(
                new GestureSnapshot(100, 0f, OnGroundFlag | (crouched && asDied ? Ducking : 0))
                {
                    CustomModel = worn,
                    PlayerCond = (disguisedNow ?? (disguised && !undisguised)) ? DisguisedCondition : 0,
                    DisguiseClass = disguiseClass,
                    PlayerCondEx2 = (ghost ? 1 << (PlayerConditions.HalloweenGhostMode - 64) : 0) | (parachuting ? 1 << (80 - 64) : 0),
                    EyeYaw = yaw,
                },
                deadTeam,
                playerClass))
            {
                ["m_nPlayerCondEx"] = PropertyValue.FromInt(
                    dispenser && asDied ? 1 << (PlayerConditions.DisguisedAsDispenser - 32) : 0),
                ["m_hGroundEntity"] = PropertyValue.FromInt(
                    onGround && asDied ? 1 | (groundSerial << 11) : InvalidNetworkedHandle),
            }.Concat(listed).ToDictionary()) with
            {
                UpdateType = update,
            },
            .. Worn(update),
            .. Resource(update),
            Corpse(update),
        ];

        List<DecodedEntity> first = Entities(customModel, EntityUpdateType.Enter, asDied: true, eyeYaw, parachute);
        List<DecodedEntity> second = Entities(
            laterCustomModel ?? customModel, EntityUpdateType.Delta, asDied: !standsAfter, laterEyeYaw ?? eyeYaw, parachute);

        // With `ownerLate`, the first packet holds neither him nor the corpse, and the second makes him and not it.
        List<DecodedEntity> firstSent = ownerLate
            ? [.. first.Where(entity => entity.EntityIndex is not (Dead or RagdollEntityIndex))]
            : first;
        List<DecodedEntity> secondSent = ownerLate
            ?
            [
                .. second.Where(entity => entity.EntityIndex != RagdollEntityIndex)
                    .Select(entity => entity.EntityIndex == Dead ? first[1] : entity),
            ]
            : second;
        byte[] firstBody = decoder.EncodeEntities(firstSent, [], isDelta: false, 0, out int firstBits);
        byte[] secondBody = decoder.EncodeEntities(secondSent, [], isDelta: true, 0, out int secondBits);

        INetMessage Delta(List<DecodedEntity> entities, int from)
        {
            byte[] body = decoder.EncodeEntities(entities, [], isDelta: true, 0, out int bits);
            return new PacketEntitiesMessage(
                MaxEntries: 64, IsDelta: true, DeltaFromTick: from, BaselineIndex: false,
                UpdatedEntries: entities.Count, LengthBits: bits, UpdateBaseline: false, Body: body);
        }

        List<DemoCommand> commands =
        [
            gear
                ? SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol, 0, serverInfo,
                    SyntheticDemo.StringTable(
                        ModelPrecache.TableName,
                        [
                            string.Empty, CorpseHat, CorpseGun, CorpseSecondHat, CorpsePyroHat, CorpseBombs, CorpseBombsPyro,
                            CorpsePackClosed, CorpsePackOpen,
                        ],
                        maxEntries: 16))
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, serverInfo),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.PacketAfter(
                serverInfo,
                100,
                [
                    new PacketEntitiesMessage(
                        MaxEntries: 64, IsDelta: false, DeltaFromTick: null, BaselineIndex: false,
                        UpdatedEntries: firstSent.Count, LengthBits: firstBits, UpdateBaseline: false, Body: firstBody),
                    .. gearUpdatedAtCreation ? [Delta([.. Worn(EntityUpdateType.Delta)], 100)] : Array.Empty<INetMessage>(),
                ]),
            SyntheticDemo.PacketAfter(
                serverInfo,
                101,
                new PacketEntitiesMessage(
                    MaxEntries: 64, IsDelta: true, DeltaFromTick: 100, BaselineIndex: false,
                    UpdatedEntries: secondSent.Count, LengthBits: secondBits, UpdateBaseline: false, Body: secondBody)),
        ];

        int previous = 101;
        SortedSet<int> ticks = [.. (corpseLater ?? []).Select(later => later.Tick), .. (turnsLater ?? []).Select(turn => turn.Tick)];
        if (replacedAt is { } replacing)
        {
            ticks.Add(replacing);
        }

        if (gearAt is { } regearing)
        {
            ticks.Add(regearing);
        }

        if (updatedTwiceAt is { } twice)
        {
            ticks.Add(twice.Tick);
        }

        if (corpseRemadeAt is { } remaking)
        {
            ticks.Add(remaking.Tick);
        }

        if (gearRemadeAt is { } regearingAnew)
        {
            ticks.Add(regearingAnew.Tick);
        }

        if (madeTwiceAt is { } makingTwice)
        {
            ticks.Add(makingTwice);
        }

        if (ownerReturnsAt is { } returning)
        {
            ticks.Add(returning - 1);
            ticks.Add(returning);
        }

        foreach (int tick in ticks)
        {
            List<DecodedEntity> later =
            [
                .. (turnsLater ?? []).Where(turn => turn.Tick == tick)
                    .Select(turn => Entities(customModel, EntityUpdateType.Delta, asDied: true, turn.EyeYaw, undisguised: undisguisedLater)[1]),
                .. tick == gearAt ? Worn(EntityUpdateType.Delta) : [],
                .. (corpseLater ?? []).Where(entry => entry.Tick == tick).Select(entry => entry.Update == EntityUpdateType.Enter
                    ? Corpse(entry.Update)
                    : new DecodedEntity(RagdollEntityIndex, RagdollClassId, first[^1].SerialNumber, entry.Update, [])),
            ];
            if (tick == replacedAt)
            {
                later.Add(Entity(decoder, CorpseResourceClassId, RagdollEntityIndex, new Dictionary<string, PropertyValue>
                {
                    ["m_iTeam.001"] = PropertyValue.FromInt(SceneTeams.Red),
                }) with
                {
                    SerialNumber = RagdollEntityIndex + 1,
                });
            }

            // With `gearAfterCorpse`, the gear's deltas are a second packet of the same command, after the corpse's.
            List<DecodedEntity> regear = tick == gearAt && gearAfterCorpse ? [.. Worn(EntityUpdateType.Delta)] : [];
            later.RemoveAll(entity => regear.Any(gearing => gearing.EntityIndex == entity.EntityIndex));
            List<INetMessage> messages = [];
            if (updatedTwiceAt is { } both && both.Tick == tick)
            {
                // Him alone first, then again beside the tick's other entities.
                messages.Add(Delta(
                    [Entities(customModel, EntityUpdateType.Delta, asDied: true, eyeYaw, disguisedNow: both.FirstDisguised)[1]], previous));
                later.RemoveAll(entity => entity.EntityIndex == Dead);
                later.Insert(0, Entities(customModel, EntityUpdateType.Delta, asDied: true, eyeYaw, disguisedNow: both.SecondDisguised)[1]);
            }

            if (corpseRemadeAt is { } remade && remade.Tick == tick)
            {
                if (remade.TouchedFirst)
                {
                    messages.Add(Delta(
                        [new DecodedEntity(RagdollEntityIndex, RagdollClassId, first[^1].SerialNumber, EntityUpdateType.Delta, [])], previous));
                }

                later.Add(Corpse(EntityUpdateType.Enter) with { SerialNumber = RagdollEntityIndex + 1 });
            }

            if (gearRemadeAt is { } anew && anew.Tick == tick)
            {
                List<DecodedEntity> made = [.. Worn(EntityUpdateType.Enter).Select(piece => piece with { SerialNumber = piece.EntityIndex + 1 })];
                if (anew.Alone)
                {
                    messages.Add(Delta(made, messages.Count == 0 ? previous : tick));
                }
                else
                {
                    later.AddRange(made);
                    later.Sort((one, other) => one.EntityIndex.CompareTo(other.EntityIndex));
                }
            }

            if (tick == madeTwiceAt)
            {
                messages.Add(Delta([Corpse(EntityUpdateType.Enter)], messages.Count == 0 ? previous : tick));
                later.Add(Corpse(EntityUpdateType.Enter) with { SerialNumber = RagdollEntityIndex + 1 });
            }

            // With `ownerReturnsAt`, the dead player leaves the table the tick before, and comes back in a second packet of
            // that tick, after the corpse's.
            if (tick == ownerReturnsAt - 1)
            {
                later.Add(new DecodedEntity(Dead, PlayerClassId, first[1].SerialNumber, EntityUpdateType.Delete, []));
                later.Sort((one, other) => one.EntityIndex.CompareTo(other.EntityIndex));
            }

            messages.Add(Delta(later, messages.Count == 0 ? previous : tick));
            if (tick == ownerReturnsAt)
            {
                messages.Add(Delta([first[1]], tick));
            }

            if (regear.Count > 0 && !gearCommandAfterCorpse)
            {
                messages.Add(Delta(regear, tick));
            }

            commands.Add(SyntheticDemo.PacketAfter(serverInfo, tick, [.. messages]));
            if (regear.Count > 0 && gearCommandAfterCorpse)
            {
                commands.Add(SyntheticDemo.PacketAfter(serverInfo, tick, Delta(regear, tick)));
            }

            previous = tick;
        }

        if (fullPacketAt is { } full)
        {
            List<DecodedEntity> players =
                [.. Entities(customModel, EntityUpdateType.Enter, asDied: true, eyeYaw, undisguised: undisguisedLater).Take(2)];
            byte[] body = decoder.EncodeEntities(players, [], isDelta: false, 0, out int bits);
            commands.Add(SyntheticDemo.PacketAfter(
                serverInfo,
                full,
                [
                    new PacketEntitiesMessage(
                        MaxEntries: 64, IsDelta: false, DeltaFromTick: null, BaselineIndex: false,
                        UpdatedEntries: players.Count, LengthBits: bits, UpdateBaseline: false, Body: body),
                    .. corpseAfterFullPacket ? [Delta([Corpse(EntityUpdateType.Enter)], full)] : Array.Empty<INetMessage>(),
                ]));
        }

        if (dataTablesAgain)
        {
            commands.Add(SyntheticDemo.DataTables(schema));
        }

        return asRecorded
            ? SyntheticDemo.AsRecorded(SyntheticDemo.DefaultProtocol, [.. commands])
            : SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>One of Valve's generated array sub-tables: properties named 000, 001, …</summary>
    private static SendTable ArrayTable(string name, int bits = 5) => new(
        name,
        NeedsDecoder: true,
        [
            .. Enumerable.Range(0, ResourceSlots).Select(
                slot => Int(slot.ToString("D3", CultureInfo.InvariantCulture), bits: bits)),
        ]);

    /// <summary>The recorder (entity 1) holding weapons and wearing wearables, each an item with a definition index.</summary>
    /// <param name="weapons">Each weapon: its entity slot and item definition, in `m_hMyWeapons` order.</param>
    /// <param name="wearables">Each wearable, in `m_hMyWearables` order.</param>
    /// <param name="staleWearable">A wearable handle left in the vector past its length, which must not be read.</param>
    /// <param name="activeWeaponSerial">
    /// The serial `m_hActiveWeapon` carries for the first weapon, or null for that weapon's own — so a test can name a
    /// slot whose occupant has changed.
    /// </param>
    /// <param name="second">
    /// When given, a second player (entity 2) holding these weapons, both on RED, and SourceTV's own client entity 10, so its
    /// camera can follow either.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithLoadout(
        (int Entity, int Definition)[] weapons,
        (int Entity, int Definition)[] wearables,
        int? staleWearable = null,
        int? activeWeaponSerial = null,
        (int Entity, int Definition)[]? second = null)
    {
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(wearables);

        const int ItemClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            Table("m_hMyWeapons", "m_hMyWeapons"),
                            Table("m_hMyWearables", "_ST_m_hMyWearables_8"),
                            Table("bcc", "DT_BaseCombatCharacter"),
                        ],
                    }
                    : table);
        }

        tables.Add(new SendTable("m_hMyWeapons", NeedsDecoder: true,
            [.. Enumerable.Range(0, 48).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 21))]));
        // As `SendPropUtlVector` builds it: the length under a `lengthproxy` member, then the elements.
        tables.Add(new SendTable("_ST_m_hMyWearables_8", NeedsDecoder: true,
        [
            Table("lengthproxy", "_LPT_m_hMyWearables_8"),
            .. Enumerable.Range(0, 8).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 21)),
        ]));
        tables.Add(new SendTable("_LPT_m_hMyWearables_8", NeedsDecoder: true, [UnsignedInt("lengthprop8", bits: 4)]));
        tables.Add(new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true, [UnsignedInt("m_iItemDefinitionIndex", bits: 16)]));
        tables.Add(new SendTable("DT_BaseCombatCharacter", NeedsDecoder: true, [UnsignedInt("m_hActiveWeapon", bits: 21)]));
        tables.Add(new SendTable("DT_LocalWeaponData", NeedsDecoder: true, [UnsignedInt("m_iClip1", bits: 8)]));
        tables.Add(new SendTable("DT_TestItem", NeedsDecoder: true, [Table("m_Item", "DT_ScriptCreatedItem"), Table("local", "DT_LocalWeaponData")]));

        DemoSchema schema = new(tables, [.. baseline.ServerClasses, new ServerClass(ItemClassId, "CTFScatterGun", "DT_TestItem")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> player = new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            ["m_lifeState"] = PropertyValue.FromInt(0),
            ["_LPT_m_hMyWearables_8.lengthprop8"] = PropertyValue.FromInt(wearables.Length),
        };

        if (weapons.Length > 0)
        {
            player["DT_BaseCombatCharacter.m_hActiveWeapon"] = LoadoutHandle(weapons[0].Entity, activeWeaponSerial);
        }

        for (int slot = 0; slot < weapons.Length; slot++)
        {
            player[$"m_hMyWeapons.{slot:D3}"] = LoadoutHandle(weapons[slot].Entity);
        }

        for (int slot = 0; slot < wearables.Length; slot++)
        {
            player[$"_ST_m_hMyWearables_8.{slot:D3}"] = LoadoutHandle(wearables[slot].Entity);
        }

        if (staleWearable is { } stale)
        {
            player[$"_ST_m_hMyWearables_8.{wearables.Length:D3}"] = LoadoutHandle(stale);
        }

        List<DecodedEntity> entities = [];

        if (second is null)
        {
            entities.Add(Entity(decoder, PlayerClassId, 1, player));
        }
        else
        {
            player["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2);

            Dictionary<string, PropertyValue> other = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(2),
            };

            for (int slot = 0; slot < second.Length; slot++)
            {
                other[$"m_hMyWeapons.{slot:D3}"] = LoadoutHandle(second[slot].Entity);
            }

            entities.Add(Entity(decoder, PlayerClassId, 1, player));
            entities.Add(Entity(decoder, PlayerClassId, 2, other));
        }

        foreach ((int entity, int definition) in weapons.Concat(wearables).Concat(second ?? []).OrderBy(item => item.Entity))
        {
            // Every weapon's clip is 5 on the wire: `SendProxy_IntAddOne` of a clip of 4.
            entities.Add(Entity(decoder, ItemClassId, entity, new Dictionary<string, PropertyValue>
            {
                ["DT_ScriptCreatedItem.m_iItemDefinitionIndex"] = PropertyValue.FromInt(definition),
                ["DT_LocalWeaponData.m_iClip1"] = PropertyValue.FromInt(5),
            }));
        }

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(playerSlot: (byte)(second is null ? 0 : 9))),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The recorder with a sticky launcher and what its counter reads: `m_iPipebombCount`, his class and `m_bShieldEquipped` (B1309), at tick 100.</summary>
    /// <param name="pipebombs">How many he has out.</param>
    /// <param name="playerClass">His class.</param>
    /// <param name="shield">Whether he wears a shield.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfASticky(int pipebombs, int playerClass, bool shield)
    {
        const int LauncherClassId = 2;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(static table => table.Name switch
                {
                    "DT_TFPlayer" => table with { Properties = [.. table.Properties, Table("m_Shared", "DT_TFPlayerShared")] },
                    "DT_BasePlayer" => table with { Properties = [.. table.Properties, Table("m_hMyWeapons", "m_hMyWeapons")] },
                    _ => table,
                }),
                new SendTable("DT_TFPlayerShared", NeedsDecoder: true, [UnsignedInt("m_bShieldEquipped", bits: 1), UnsignedInt("m_nArenaNumChanges", bits: 5)]),
                new SendTable("m_hMyWeapons", NeedsDecoder: true, [UnsignedInt("000", bits: 21)]),
                ArrayTable("m_iPlayerClass"),
                new SendTable("DT_TFPlayerResource", NeedsDecoder: true, [Table("m_iPlayerClass", "m_iPlayerClass")]),
                new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true, [UnsignedInt("m_iItemDefinitionIndex", bits: 16)]),
                new SendTable("DT_BaseCombatWeapon", NeedsDecoder: true, [UnsignedInt("m_hOwner", bits: 21), Table("m_Item", "DT_ScriptCreatedItem")]),
                new SendTable("DT_TFWeaponBase", NeedsDecoder: true, [Table("baseclass", "DT_BaseCombatWeapon")]),
                new SendTable("DT_PipebombLauncherLocalData", NeedsDecoder: true, [UnsignedInt("m_iPipebombCount", bits: 5)]),
                new SendTable("DT_WeaponPipebombLauncher", NeedsDecoder: true,
                    [Table("baseclass", "DT_TFWeaponBase"), Table("PipebombLauncherLocalData", "DT_PipebombLauncherLocalData")]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(ResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
                new ServerClass(LauncherClassId, "CTFPipebombLauncher", "DT_WeaponPipebombLauncher"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_bShieldEquipped"] = PropertyValue.FromInt(shield ? 1 : 0),
                ["m_nArenaNumChanges"] = PropertyValue.FromInt(3),
                ["m_hMyWeapons.000"] = LoadoutHandle(OwnedWeaponEntityIndex + 1),
            }),
            Entity(decoder, ResourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue> { ["m_iPlayerClass.001"] = PropertyValue.FromInt(playerClass) }),
            Entity(decoder, LauncherClassId, OwnedWeaponEntityIndex + 1, new Dictionary<string, PropertyValue>
            {
                ["DT_BaseCombatWeapon.m_hOwner"] = LoadoutHandle(1),
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(20),
                ["m_iPipebombCount"] = PropertyValue.FromInt(pipebombs),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 100, new PacketEntitiesMessage(
                MaxEntries: 64, IsDelta: false, DeltaFromTick: null, BaselineIndex: false, UpdatedEntries: entities.Count, LengthBits: bits,
                UpdateBaseline: false, Body: body)));
    }

    /// <summary>The entity slot <see cref="DemoWithOwnedWeapon"/>'s weapon occupies.</summary>
    public const int OwnedWeaponEntityIndex = 30;

    /// <summary>
    /// The recorder (entity 1) and a weapon at <see cref="OwnedWeaponEntityIndex"/> whose `DT_BaseCombatWeapon.m_hOwner` names
    /// <paramref name="owner"/>, in one full packet at tick 100.
    /// </summary>
    /// <param name="owner">The entity the weapon's owner handle names, with that entity's own serial.</param>
    /// <param name="tfWeapon">Whether the weapon's table descends from `DT_TFWeaponBase`, or only from `DT_BaseCombatWeapon`.</param>
    /// <param name="carriedModel">
    /// When given, the weapon hangs off that entity (`moveparent`) with this model as its `m_iWorldModelIndex`, and has no item, as one of 2007 or
    /// 2008 has none.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithOwnedWeapon(int owner, bool tfWeapon, string? carriedModel = null)
    {
        const int WeaponClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        bool carried = carriedModel is not null;
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(table => carried && table.Name == "DT_BaseEntity"
                    ? table with { Properties = [.. table.Properties, UnsignedInt("moveparent", bits: 21)] }
                    : table),
                new SendTable("DT_BaseCombatWeapon", NeedsDecoder: true,
                [
                    UnsignedInt("m_hOwner", bits: 21),
                    .. carried ? [Table("baseclass", "DT_BaseEntity"), UnsignedInt("m_iWorldModelIndex", bits: 13)] : Array.Empty<SendProperty>(),
                ]),
                new SendTable("DT_TFWeaponBase", NeedsDecoder: true, [Table("baseclass", "DT_BaseCombatWeapon")]),
                new SendTable("DT_TestWeapon", NeedsDecoder: true,
                    [Table("baseclass", tfWeapon ? "DT_TFWeaponBase" : "DT_BaseCombatWeapon")]),
            ],
            [.. baseline.ServerClasses, new ServerClass(WeaponClassId, "CTFShotgun", "DT_TestWeapon")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        Dictionary<string, PropertyValue> weapon = new() { ["DT_BaseCombatWeapon.m_hOwner"] = LoadoutHandle(owner) };

        if (carried)
        {
            weapon["moveparent"] = LoadoutHandle(owner);
            weapon["m_iWorldModelIndex"] = PropertyValue.FromInt(1);
        }

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, WeaponClassId, OwnedWeaponEntityIndex, weapon),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            carriedModel is null
                ? SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo())
                : SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol, 0, ServerInfo(),
                    SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, carriedModel], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// The recorder (entity 1) with every field `CHudItemEffectMeter` reads (tf_hud_itemeffectmeter.cpp): the rage, hype,
    /// revenge, rune and item charge meters, the kart and the spawn counter, and weapon 30 carrying every per-weapon field.
    /// </summary>
    /// <param name="levelAt200">When given, a delta at tick 200 sets the weapon's `m_iEntityLevel` to it, and nothing else.</param>
    /// <param name="sourceTv">Whether SourceTV recorded it.</param>
    /// <param name="resource">Whether there is a player resource, which has him connected.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithItemEffectMeterFields(int? levelAt200 = null, bool sourceTv = true, bool resource = false)
    {
        const int MeterResourceClassId = 2;
        const int ItemClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name switch
            {
                "DT_TFPlayer" => table with
                {
                    Properties =
                    [
                        .. table.Properties, Table("playershared", "DT_TFPlayerShared"),
                        NoScaleFloat("m_flKartNextAvailableBoost"), Int("m_iKartHealth", bits: 10), Int("m_iSpawnCounter", bits: 8),
                        UnsignedInt("m_bUsingVRHeadset", bits: 1),
                        Table("tflocaldata", "DT_TFLocalPlayerExclusive"),
                    ],
                },
                "DT_BasePlayer" => table with { Properties = [.. table.Properties, Table("m_hMyWeapons", "m_hMyWeapons")] },

                // `m_flGravity` (baseentity.cpp's DT_BaseEntity; on the wire in a 2026 demo, absent from 2009–2019 ones).
                "DT_BaseEntity" => table with { Properties = [.. table.Properties, NoScaleFloat("m_flGravity")] },
                _ => table,
            });
        }

        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            NoScaleFloat("m_flHypeMeter"), UnsignedInt("m_iRevengeCrits", bits: 7), NoScaleFloat("m_flRuneCharge"),
            Table("tfsharedlocaldata", "DT_TFPlayerSharedLocal"),

            // `DT_TFPlayerShared.m_iDesiredPlayerClass` in 4 bits, as the 2007, 2013 and live gcor schemas declare it (B733).
            UnsignedInt("m_iDesiredPlayerClass", bits: 4),
        ]));
        tables.Add(new SendTable("DT_TFPlayerSharedLocal", NeedsDecoder: true,
        [
            NoScaleFloat("m_flRageMeter"), UnsignedInt("m_bRageDraining", bits: 1), Table("m_flItemChargeMeter", "m_flItemChargeMeter"),
            Table("m_bPlayerDominatingMe", "m_bPlayerDominatingMe"), Table("m_bPlayerDominated", "m_bPlayerDominated"),
        ]));
        tables.Add(new SendTable("m_bPlayerDominated", NeedsDecoder: true,
            [.. Enumerable.Range(0, 102).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 1))]));
        tables.Add(new SendTable("m_flItemChargeMeter", NeedsDecoder: true,
            [.. Enumerable.Range(0, 11).Select(slot => NoScaleFloat(slot.ToString("D3", CultureInfo.InvariantCulture)))]));

        // tf_player_shared.cpp:523: `SendPropArray3( SENDINFO_ARRAY3( m_bPlayerDominatingMe ), SendPropBool( ... ) )`, one per
        // player slot, `MAX_PLAYERS_ARRAY_SAFE` (102) of them.
        tables.Add(new SendTable("m_bPlayerDominatingMe", NeedsDecoder: true,
            [.. Enumerable.Range(0, 102).Select(slot => UnsignedInt(slot.ToString("D3", CultureInfo.InvariantCulture), bits: 1))]));
        tables.Add(new SendTable("m_hMyWeapons", NeedsDecoder: true, [UnsignedInt("000", bits: 21)]));

        // The coaching pair, local-exclusive (B733): `m_hStudent` names entity 30 so a resolved handle is an index here.
        tables.Add(new SendTable("DT_TFLocalPlayerExclusive", NeedsDecoder: true,
            [UnsignedInt("m_bIsCoaching", bits: 1), UnsignedInt("m_hStudent", bits: 21)]));
        tables.Add(new SendTable("DT_LocalTFWeaponData", NeedsDecoder: true, [NoScaleFloat("m_flEffectBarRegenTime"), NoScaleFloat("m_flLastFireTime")]));
        tables.Add(new SendTable("DT_TFWeaponBase", NeedsDecoder: true,
        [
            Table("LocalActiveTFWeaponData", "DT_LocalTFWeaponData"), NoScaleFloat("m_flEnergy"),
            UnsignedInt("m_nKillComboClass", bits: 4), UnsignedInt("m_nKillComboCount", bits: 2),
        ]));
        tables.Add(new SendTable("DT_TFWeaponKnife", NeedsDecoder: true,
        [
            UnsignedInt("m_bKnifeExists", bits: 1), NoScaleFloat("m_flKnifeRegenerateDuration"), NoScaleFloat("m_flKnifeMeltTimestamp"),
        ]));
        tables.Add(new SendTable("DT_WeaponChargedSMG", NeedsDecoder: true, [NoScaleFloat("m_flMinicritCharge")]));
        tables.Add(new SendTable("DT_TFWeaponRocketPack", NeedsDecoder: true, [UnsignedInt("m_bEnabled", bits: 1)]));
        tables.Add(new SendTable("DT_ParticleCannon", NeedsDecoder: true, [NoScaleFloat("m_flChargeBeginTime")]));
        tables.Add(new SendTable("DT_TFPowerupBottle", NeedsDecoder: true, [UnsignedInt("m_usNumCharges", bits: 8)]));

        // tf_weapon_sword.cpp:41 and tf_wearable_campaign_item.cpp (B1002).
        tables.Add(new SendTable("DT_TFWeaponKatana", NeedsDecoder: true, [UnsignedInt("m_bIsBloody", bits: 1)]));
        tables.Add(new SendTable("DT_TFWearableCampaignItem", NeedsDecoder: true, [UnsignedInt("m_nState", bits: 4)]));
        tables.Add(new SendTable("DT_TestItem", NeedsDecoder: true,
        [
            Table("katana", "DT_TFWeaponKatana"), Table("badge", "DT_TFWearableCampaignItem"),
            Table("base", "DT_TFWeaponBase"), Table("knife", "DT_TFWeaponKnife"), Table("smg", "DT_WeaponChargedSMG"),
            Table("pack", "DT_TFWeaponRocketPack"), Table("cannon", "DT_ParticleCannon"), Table("bottle", "DT_TFPowerupBottle"),
            Table("LocalWeaponData", "DT_LocalWeaponData"), Table("flamethrower", "DT_WeaponFlameThrower"),
            Table("medigun", "DT_WeaponMedigun"), Table("m_Item", "DT_ScriptCreatedItem"),

            // Where it is, so the builder gives it a track (B860 review 21: the prediction flag is set there).
            Table(NonLocalExclusive.Property, NonLocalExclusive.Table),
        ]));

        // econ_item_view.cpp:183, :187: `m_iEntityLevel` in 8 signed bits, `m_iAccountID` in 32 unsigned.
        // The item index too, so the knife gets a track of its own as a weapon with no model on the wire does (B231, B860).
        tables.Add(new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true,
            [Int("m_iEntityLevel", bits: 8), UnsignedInt("m_iAccountID", bits: 32), UnsignedInt("m_iItemDefinitionIndex", bits: 16)]));

        // tf_weapon_medigun.cpp:124-157: the charge in the owner's local table, the release and resist on the weapon's.
        tables.Add(new SendTable("DT_LocalTFWeaponMedigunData", NeedsDecoder: true, [NoScaleFloat("m_flChargeLevel")]));
        tables.Add(new SendTable("DT_WeaponMedigun", NeedsDecoder: true,
        [
            UnsignedInt("m_bChargeRelease", bits: 1), UnsignedInt("m_nChargeResistType", bits: 2),
            Table("LocalTFWeaponMedigunData", "DT_LocalTFWeaponMedigunData"),
        ]));
        tables.Add(new SendTable("DT_LocalWeaponData", NeedsDecoder: true, [Int("m_iPrimaryAmmoType", bits: 8)]));

        // tf_weapon_flamethrower.cpp:206: SendPropInt( SENDINFO( m_iWeaponState ), 4, SPROP_UNSIGNED | SPROP_CHANGES_OFTEN ).
        tables.Add(new SendTable("DT_WeaponFlameThrower", NeedsDecoder: true, [UnsignedInt("m_iWeaponState", bits: 4)]));

        List<ServerClass> classes = [.. baseline.ServerClasses, new ServerClass(ItemClassId, "CTFKnife", "DT_TestItem")];

        if (resource)
        {
            tables.Add(ArrayTable("m_bConnected"));
            tables.Add(new SendTable("DT_TFPlayerResource", NeedsDecoder: true, [Table("m_bConnected", "m_bConnected")]));
            classes.Add(new ServerClass(MeterResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"));
        }

        DemoSchema schema = new(tables, classes);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> player = new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            ["m_lifeState"] = PropertyValue.FromInt(0),
            ["m_flHypeMeter"] = PropertyValue.FromFloat(41.5f),
            ["m_flGravity"] = PropertyValue.FromFloat(0.5f),
            ["m_iRevengeCrits"] = PropertyValue.FromInt(6),
            ["m_flRuneCharge"] = PropertyValue.FromFloat(62.5f),
            ["m_flRageMeter"] = PropertyValue.FromFloat(88.25f),
            ["m_bRageDraining"] = PropertyValue.FromInt(1),
            ["m_flItemChargeMeter.001"] = PropertyValue.FromFloat(12.75f),
            ["m_flItemChargeMeter.010"] = PropertyValue.FromFloat(99.5f),
            ["m_bPlayerDominatingMe.003"] = PropertyValue.FromInt(1),
            ["m_bPlayerDominatingMe.064"] = PropertyValue.FromInt(1),
            ["m_bPlayerDominated.007"] = PropertyValue.FromInt(1),
            ["m_flKartNextAvailableBoost"] = PropertyValue.FromFloat(203.5f),
            ["m_iKartHealth"] = PropertyValue.FromInt(137),
            ["m_iSpawnCounter"] = PropertyValue.FromInt(1),
            ["m_bUsingVRHeadset"] = PropertyValue.FromInt(1),
            ["m_iDesiredPlayerClass"] = PropertyValue.FromInt(4),
            ["m_bIsCoaching"] = PropertyValue.FromInt(1),
            ["m_hStudent"] = LoadoutHandle(30),
            ["m_hMyWeapons.000"] = LoadoutHandle(30),
        };

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, player),
            Entity(decoder, ItemClassId, 30, new Dictionary<string, PropertyValue>
            {
                ["m_flEffectBarRegenTime"] = PropertyValue.FromFloat(311.25f),
                ["m_flLastFireTime"] = PropertyValue.FromFloat(297.5f),
                ["m_flEnergy"] = PropertyValue.FromFloat(15f),
                ["m_nKillComboClass"] = PropertyValue.FromInt(7),
                ["m_nKillComboCount"] = PropertyValue.FromInt(2),
                ["m_bKnifeExists"] = PropertyValue.FromInt(1),
                ["m_flKnifeRegenerateDuration"] = PropertyValue.FromFloat(15.5f),
                ["m_flKnifeMeltTimestamp"] = PropertyValue.FromFloat(290.75f),
                ["m_flMinicritCharge"] = PropertyValue.FromFloat(64.5f),
                ["m_bEnabled"] = PropertyValue.FromInt(1),
                ["DT_ParticleCannon.m_flChargeBeginTime"] = PropertyValue.FromFloat(301.5f),
                ["m_usNumCharges"] = PropertyValue.FromInt(3),
                ["m_bIsBloody"] = PropertyValue.FromInt(1),
                ["m_nState"] = PropertyValue.FromInt(2),
                ["m_iPrimaryAmmoType"] = PropertyValue.FromInt(4),
                ["m_iWeaponState"] = PropertyValue.FromInt(2),
                ["m_flChargeLevel"] = PropertyValue.FromFloat(0.625f),
                ["m_bChargeRelease"] = PropertyValue.FromInt(1),
                ["m_nChargeResistType"] = PropertyValue.FromInt(2),
                ["m_iEntityLevel"] = PropertyValue.FromInt(37),
                ["m_iAccountID"] = PropertyValue.FromInt(123456789),
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(4),
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            }),
        ];

        if (resource)
        {
            entities.Add(Entity(decoder, MeterResourceClassId, 40, new Dictionary<string, PropertyValue> { ["m_bConnected.001"] = PropertyValue.FromInt(1) }));
        }

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);
        List<Core.Container.DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(sourceTv: sourceTv)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)),
        ];

        // A delta at tick 200 that changes only the weapon's level: what an item list remembered between frames must see.
        if (levelAt200 is { } level)
        {
            DecodedEntity changed = Entity(decoder, ItemClassId, 30, new Dictionary<string, PropertyValue>
            {
                ["m_iEntityLevel"] = PropertyValue.FromInt(level),
            }) with { UpdateType = EntityUpdateType.Delta };
            byte[] delta = decoder.EncodeEntities([changed], [], isDelta: true, 0, out int deltaBits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                200,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: true,
                    DeltaFromTick: 100,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: deltaBits,
                    UpdateBaseline: false,
                    Body: delta)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// The recorder (entity 1) with the movement state prediction restores: <c>DT_Local</c>'s duck and jump fields
    /// (playerlocaldata.cpp:30-35, :49, :59), <c>DT_LocalPlayerExclusive</c>'s base velocity and tick base
    /// (c_baseplayer.cpp:236, :246), and <c>DT_TFPlayerShared</c>'s duck timer, air ducks and air dash.
    /// </summary>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithLocalMovementFields()
    {
        DemoSchema baseline = Schema(OriginTable.Local);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name switch
            {
                "DT_TFPlayer" => table with { Properties = [.. table.Properties, Table("m_Shared", "DT_TFPlayerShared")] },
                "DT_BasePlayer" => table with { Properties = [.. table.Properties, Table("localdata", "DT_LocalPlayerExclusive")] },
                _ => table,
            });
        }

        tables.Add(new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true,
        [
            Table("m_Local", "DT_Local"), NoScaleVector("m_vecBaseVelocity"), Int("m_nTickBase", bits: 32),
        ]));
        tables.Add(new SendTable("DT_Local", NeedsDecoder: true,
        [
            UnsignedInt("m_bDucked", bits: 1), UnsignedInt("m_bDucking", bits: 1), UnsignedInt("m_bInDuckJump", bits: 1),
            NoScaleFloat("m_flDucktime"), NoScaleFloat("m_flDuckJumpTime"), NoScaleFloat("m_flJumpTime"),
            NoScaleFloat("m_flFallVelocity"), UnsignedInt("m_bAllowAutoMovement", bits: 1),
        ]));
        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            NoScaleFloat("m_flDuckTimer"), UnsignedInt("m_nAirDucked", bits: 2), UnsignedInt("m_iAirDash", bits: 8),
        ]));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> player = new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            ["m_lifeState"] = PropertyValue.FromInt(0),
            ["m_bDucked"] = PropertyValue.FromInt(1),
            ["m_bDucking"] = PropertyValue.FromInt(0),
            ["m_bInDuckJump"] = PropertyValue.FromInt(1),
            ["m_flDucktime"] = PropertyValue.FromFloat(812.5f),
            ["m_flDuckJumpTime"] = PropertyValue.FromFloat(3.5f),
            ["m_flJumpTime"] = PropertyValue.FromFloat(7.5f),
            ["m_flFallVelocity"] = PropertyValue.FromFloat(120.25f),
            ["m_bAllowAutoMovement"] = PropertyValue.FromInt(0),
            ["m_vecBaseVelocity"] = PropertyValue.FromVector(1f, 2f, 3f),
            ["m_nTickBase"] = PropertyValue.FromInt(4000),
            ["m_flDuckTimer"] = PropertyValue.FromFloat(55.5f),
            ["m_nAirDucked"] = PropertyValue.FromInt(2),
            ["m_iAirDash"] = PropertyValue.FromInt(1),
        };

        List<DecodedEntity> entities = [Entity(decoder, PlayerClassId, 1, player)];
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// Brush entity 3 (<c>*3</c>, a <c>CBaseDoor</c>) stating its solidity at each tick: <c>m_Collision</c>'s solid type and
    /// flags (collisionproperty.cpp:388-389) and <c>DT_BaseEntity.m_CollisionGroup</c> (c_baseentity.cpp:459).
    /// </summary>
    /// <param name="states">Each update's tick, solid type, solid flags and collision group.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfBrushCollision(params (int Tick, int SolidType, int SolidFlags, int Group)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        const int DoorClassId = 1;
        DemoSchema baseline = Schema();
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: true,
                [
                    Int("m_nModelIndex", bits: 13),
                    Int("m_fEffects", bits: 11),
                    Int("m_iTeamNum", bits: 3),
                    VectorXy("m_vecOrigin", bits: 32),
                    Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32),
                    UnsignedInt("m_CollisionGroup", bits: 5),
                    Table("m_Collision", "DT_CollisionProperty"),
                ]),
                new SendTable("DT_CollisionProperty", NeedsDecoder: true,
                [
                    UnsignedInt("m_nSolidType", bits: 3), UnsignedInt("m_usSolidFlags", bits: 10),
                ]),
                .. baseline.Tables.Where(table => !string.Equals(table.Name, "DT_BaseEntity", StringComparison.Ordinal)),
                new SendTable("DT_BaseDoor", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity")]),
            ],
            [.. baseline.ServerClasses, new ServerClass(DoorClassId, "CBaseDoor", "DT_BaseDoor")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        List<string> models = [string.Empty, "maps/test.bsp", "*1", "*2", "*3"];

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable("modelprecache", models, maxEntries: 1024)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < states.Length; index++)
        {
            (int tick, int solidType, int solidFlags, int group) = states[index];

            Dictionary<string, PropertyValue> values = new()
            {
                ["m_nSolidType"] = PropertyValue.FromInt(solidType),
                ["m_usSolidFlags"] = PropertyValue.FromInt(solidFlags),
                ["m_CollisionGroup"] = PropertyValue.FromInt(group),
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 64f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            };

            if (index == 0)
            {
                values["m_nModelIndex"] = PropertyValue.FromInt(4);
            }

            DecodedEntity door = Entity(decoder, DoorClassId, 3, values) with
            {
                UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            };

            byte[] body = decoder.EncodeEntities([door], [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? states[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>Player 1 holding medigun 30 that heals player 2, and player 2 with no weapon.</summary>
    /// <param name="charge">The medigun's `DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel`.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithMedigun(float charge)
    {
        const int MedigunClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Table("bcc", "DT_BaseCombatCharacter")] }
                    : table);
        }

        tables.Add(new SendTable("DT_BaseCombatCharacter", NeedsDecoder: true, [UnsignedInt("m_hActiveWeapon", bits: 21)]));
        tables.Add(new SendTable("DT_TFWeaponMedigunDataNonLocal", NeedsDecoder: true, [NoScaleFloat("m_flChargeLevel")]));
        tables.Add(new SendTable("DT_WeaponMedigun", NeedsDecoder: true,
        [
            UnsignedInt("m_hHealingTarget", bits: 21),
            Table("NonLocalTFWeaponMedigunData", "DT_TFWeaponMedigunDataNonLocal"),
        ]));

        DemoSchema schema = new(tables, [.. baseline.ServerClasses, new ServerClass(MedigunClassId, "CWeaponMedigun", "DT_WeaponMedigun")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["DT_BaseCombatCharacter.m_hActiveWeapon"] = LoadoutHandle(30),
            }),
            Entity(decoder, PlayerClassId, 2, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, MedigunClassId, 30, new Dictionary<string, PropertyValue>
            {
                ["DT_WeaponMedigun.m_hHealingTarget"] = LoadoutHandle(2),
                ["DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel"] = PropertyValue.FromFloat(charge),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>A handle: the slot with a serial above it — `NUM_ENT_ENTRY_BITS` is 11 — so the decoder has to mask.</summary>
    /// <param name="entity">The slot.</param>
    /// <param name="serial">
    /// The serial the handle carries: by default the one <see cref="Entity"/> gives the occupant — its own index — so the
    /// handle dereferences as `RecvProxy_IntToEHandle` keeps it (client/recvproxy.cpp:80); any other names a slot that has
    /// changed hands, which resolves to nothing (B231).
    /// </param>
    private static PropertyValue LoadoutHandle(int entity, int? serial = null) =>
        PropertyValue.FromInt(entity | ((serial ?? entity) << 11));

    /// <summary>The recorder with `pl.deadflag`, `DT_PlayerState` nested in `DT_BasePlayer` as `pl` (player.cpp).</summary>
    /// <param name="deadFlag">`pl.deadflag`.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithDeadFlag(bool deadFlag)
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Table("pl", "DT_PlayerState")] }
                    : table);
        }

        tables.Add(new SendTable("DT_PlayerState", NeedsDecoder: true, [UnsignedInt("deadflag", bits: 1)]));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["deadflag"] = PropertyValue.FromInt(deadFlag ? 1 : 0),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The recorder with `m_Shared.m_nPlayerState` (tf_player_shared.cpp:543) and `m_bIsMiniBoss` (c_tf_player.cpp:3779).</summary>
    /// <param name="playerState">`TF_STATE_*`.</param>
    /// <param name="miniBoss">`m_bIsMiniBoss`.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithPlayerState(int playerState, bool miniBoss)
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_TFPlayer"
                    ? table with
                    {
                        Properties =
                        [
                            .. table.Properties,
                            Table("playershared", "DT_TFPlayerShared"),
                            UnsignedInt("m_bIsMiniBoss", bits: 1),
                            Table("TFSendHealersDataTable", "DT_TFSendHealersDataTable"),
                        ],
                    }
                    : table);
        }

        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true, [UnsignedInt("m_nPlayerState", bits: 3)]));
        tables.Add(new SendTable("DT_TFSendHealersDataTable", NeedsDecoder: true, [UnsignedInt("m_nActiveWpnClip", bits: 8)]));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_nPlayerState"] = PropertyValue.FromInt(playerState),
                ["m_bIsMiniBoss"] = PropertyValue.FromInt(miniBoss ? 1 : 0),
                ["m_nActiveWpnClip"] = PropertyValue.FromInt(6),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The recorder (slot 0, entity 1) with what the HUD reads: its own health, its `m_iHideHUD`, the resource's maxima.</summary>
    /// <param name="health">`DT_BasePlayer.m_iHealth`.</param>
    /// <param name="hideHud">`DT_Local.m_iHideHUD`.</param>
    /// <param name="maxHealth">The resource's `m_iMaxHealth` for the recorder.</param>
    /// <param name="maxBuffedHealth">The resource's `m_iMaxBuffedHealth`, which is the buffing base.</param>
    /// <param name="residentHealth">The resource's own `m_iHealth`, which the scoreboard reads and the HUD does not.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithHudHealth(int health, int hideHud, int maxHealth, int maxBuffedHealth, int residentHealth)
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Int("m_iHealth", bits: 10), Table("localdata", "DT_Local")] }
                    : table);
        }

        tables.Add(new SendTable("DT_Local", NeedsDecoder: true, [Int("m_iHideHUD", bits: 14)]));
        tables.Add(ArrayTable("m_iHealth", bits: 10));
        tables.Add(ArrayTable("m_iMaxHealth", bits: 10));
        tables.Add(ArrayTable("m_iMaxBuffedHealth", bits: 10));
        tables.Add(new SendTable("DT_TFPlayerResource", NeedsDecoder: true,
        [
            Table("m_iHealth", "m_iHealth"),
            Table("m_iMaxHealth", "m_iMaxHealth"),
            Table("m_iMaxBuffedHealth", "m_iMaxBuffedHealth"),
            Int("m_iPartyLeaderRedTeamIndex", bits: 8), Int("m_iPartyLeaderBlueTeamIndex", bits: 8), Int("m_iEventTeamStatus", bits: 3),
        ]));

        DemoSchema schema = new(
            tables, [.. baseline.ServerClasses, new ServerClass(ResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        const string Slot = "001";

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_iHealth"] = PropertyValue.FromInt(health),
                ["m_iHideHUD"] = PropertyValue.FromInt(hideHud),
            }),
            Entity(decoder, ResourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue>
            {
                [$"m_iHealth.{Slot}"] = PropertyValue.FromInt(residentHealth),
                [$"m_iMaxHealth.{Slot}"] = PropertyValue.FromInt(maxHealth),
                [$"m_iMaxBuffedHealth.{Slot}"] = PropertyValue.FromInt(maxBuffedHealth),
                ["m_iPartyLeaderRedTeamIndex"] = PropertyValue.FromInt(3),
                ["m_iPartyLeaderBlueTeamIndex"] = PropertyValue.FromInt(7),
                ["m_iEventTeamStatus"] = PropertyValue.FromInt(2),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The recorder beside a `CTFGameRulesProxy` holding the two rules the HUD tests, and optionally a player-destruction logic.</summary>
    /// <param name="mannVsMachine">`m_bPlayingMannVsMachine`.</param>
    /// <param name="halloweenScenario">`m_halloweenScenario`.</param>
    /// <param name="playerDestruction">Whether a `CTFPlayerDestructionLogic` exists.</param>
    /// <param name="inTraining">`m_bIsInTraining` (1 bit, as the 2009-and-later gcor schemas declare it).</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithGameRules(bool mannVsMachine, int halloweenScenario, bool playerDestruction, bool inTraining = false)
    {
        const int RulesClassId = 1;
        const int LogicClassId = 2;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables =
        [
            .. baseline.Tables,
            new SendTable("DT_TFGameRules", NeedsDecoder: true,
                [UnsignedInt("m_bPlayingMannVsMachine", bits: 1), Int("m_halloweenScenario", bits: 4), UnsignedInt("m_bIsInTraining", bits: 1)]),
            new SendTable("DT_TFGameRulesProxy", NeedsDecoder: true, [Table("tf_gamerules_data", "DT_TFGameRules")]),
            new SendTable("DT_TFPlayerDestructionLogic", NeedsDecoder: true, [Int("m_nMaxPoints", bits: 8)]),
        ];

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(RulesClassId, "CTFGameRulesProxy", "DT_TFGameRulesProxy"),
                new ServerClass(LogicClassId, "CTFPlayerDestructionLogic", "DT_TFPlayerDestructionLogic"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, RulesClassId, 40, new Dictionary<string, PropertyValue>
            {
                ["m_bPlayingMannVsMachine"] = PropertyValue.FromInt(mannVsMachine ? 1 : 0),
                ["m_halloweenScenario"] = PropertyValue.FromInt(halloweenScenario),
                ["m_bIsInTraining"] = PropertyValue.FromInt(inTraining ? 1 : 0),
            }),
        ];

        if (playerDestruction)
        {
            entities.Add(Entity(decoder, LogicClassId, 41, new Dictionary<string, PropertyValue> { ["m_nMaxPoints"] = PropertyValue.FromInt(5) }));
        }

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// The recorder beside the rules the time panel reads, all set, a `CTFObjectiveResource` naming timer 42 for the HUD,
    /// and that `CTeamRoundTimer`.
    /// </summary>
    /// <param name="paused">`m_bTimerPaused`.</param>
    /// <param name="redReady">Whether RED has said it is ready, `m_bTeamReady[ 2 ]`.</param>
    /// <param name="sides">Whether RED, 2, defends with two points and BLU, 3, attacks with none.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithRoundTimer(bool paused, bool redReady = false, bool sides = false)
    {
        const int TeamClassId = 4;
        const int RulesClassId = 1;
        const int ObjectiveClassId = 2;
        const int TimerClassId = 3;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables =
        [
            .. baseline.Tables,
            new SendTable(
                "DT_TeamplayRoundBasedRules",
                NeedsDecoder: true,
                [
                    UnsignedInt("m_bInWaitingForPlayers", bits: 1), UnsignedInt("m_bInOvertime", bits: 1),
                    UnsignedInt("m_bInSetup", bits: 1), UnsignedInt("m_bStopWatch", bits: 1), Table("m_bTeamReady", "m_bTeamReady"),
                ]),
            ArrayTable("m_bTeamReady"),
            new SendTable("DT_Team", NeedsDecoder: true, [UnsignedInt("m_iTeamNum", bits: 5), Int("m_iScore", bits: 32)]),
            new SendTable("DT_TFTeam", NeedsDecoder: true, [Table("baseclass", "DT_Team"), Int("m_iRole", bits: 4)]),
            new SendTable(
                "DT_TFGameRules",
                NeedsDecoder: true,
                [
                    UnsignedInt("m_nGameType", bits: 4), UnsignedInt("m_bPlayingKoth", bits: 1), UnsignedInt("m_bShowMatchSummary", bits: 1),
                    UnsignedInt("m_hRedKothTimer", bits: 21), UnsignedInt("m_hBlueKothTimer", bits: 21),
                    UnsignedInt("m_bMapHasMatchSummaryStage", bits: 1),
                ]),
            new SendTable(
                "DT_TFGameRulesProxy",
                NeedsDecoder: true,
                [Table("teamplayroundbased_gamerules_data", "DT_TeamplayRoundBasedRules"), Table("tf_gamerules_data", "DT_TFGameRules")]),
            new SendTable("DT_BaseTeamObjectiveResource", NeedsDecoder: true, [UnsignedInt("m_iTimerToShowInHUD", bits: 11)]),
            new SendTable("DT_TFObjectiveResource", NeedsDecoder: true, [Table("baseclass", "DT_BaseTeamObjectiveResource")]),
            new SendTable(
                "DT_TeamRoundTimer",
                NeedsDecoder: true,
                [
                    UnsignedInt("m_bTimerPaused", bits: 1), NoScaleFloat("m_flTimeRemaining"), NoScaleFloat("m_flTimerEndTime"),
                    Int("m_nTimerMaxLength", bits: 32), UnsignedInt("m_bIsDisabled", bits: 1), UnsignedInt("m_bShowInHUD", bits: 1),
                    Int("m_nTimerLength", bits: 32), Int("m_nSetupTimeLength", bits: 32), Int("m_nState", bits: 32),
                    UnsignedInt("m_bShowTimeRemaining", bits: 1), UnsignedInt("m_bInCaptureWatchState", bits: 1),
                    UnsignedInt("m_bStopWatchTimer", bits: 1), NoScaleFloat("m_flTotalTime"),
                ]),
        ];

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(RulesClassId, "CTFGameRulesProxy", "DT_TFGameRulesProxy"),
                new ServerClass(ObjectiveClassId, "CTFObjectiveResource", "DT_TFObjectiveResource"),
                new ServerClass(TimerClassId, "CTeamRoundTimer", "DT_TeamRoundTimer"),
                new ServerClass(TeamClassId, "CTFTeam", "DT_TFTeam"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, RulesClassId, 40, new Dictionary<string, PropertyValue>
            {
                ["m_bInWaitingForPlayers"] = PropertyValue.FromInt(1),
                ["m_bInOvertime"] = PropertyValue.FromInt(1),
                ["m_bInSetup"] = PropertyValue.FromInt(1),
                ["m_bStopWatch"] = PropertyValue.FromInt(1),
                ["m_bTeamReady.002"] = PropertyValue.FromInt(redReady ? 1 : 0),
                ["m_nGameType"] = PropertyValue.FromInt(4),
                ["m_bPlayingKoth"] = PropertyValue.FromInt(1),
                ["m_bShowMatchSummary"] = PropertyValue.FromInt(1),

                // A handle is the slot in the low 11 bits and a serial above; all 21 bits set is none.
                ["m_hRedKothTimer"] = PropertyValue.FromInt((1 << 21) - 1),
                ["m_hBlueKothTimer"] = PropertyValue.FromInt(42 | (5 << 11)),
                ["m_bMapHasMatchSummaryStage"] = PropertyValue.FromInt(1),
            }),
            Entity(decoder, TimerClassId, 42, new Dictionary<string, PropertyValue>
            {
                ["m_bTimerPaused"] = PropertyValue.FromInt(paused ? 1 : 0),
                ["m_flTimeRemaining"] = PropertyValue.FromFloat(95.5f),
                ["m_flTimerEndTime"] = PropertyValue.FromFloat(300.25f),
                ["m_nTimerMaxLength"] = PropertyValue.FromInt(600),
                ["m_bIsDisabled"] = PropertyValue.FromInt(0),
                ["m_bShowInHUD"] = PropertyValue.FromInt(1),
                ["m_nTimerLength"] = PropertyValue.FromInt(240),
                ["m_nSetupTimeLength"] = PropertyValue.FromInt(60),
                ["m_nState"] = PropertyValue.FromInt(1),
                ["m_bShowTimeRemaining"] = PropertyValue.FromInt(1),
                ["m_bInCaptureWatchState"] = PropertyValue.FromInt(0),
                ["m_bStopWatchTimer"] = PropertyValue.FromInt(0),
                ["m_flTotalTime"] = PropertyValue.FromFloat(12.5f),
            }),
            Entity(decoder, ObjectiveClassId, 43, new Dictionary<string, PropertyValue> { ["m_iTimerToShowInHUD"] = PropertyValue.FromInt(42) }),
            .. sides ? new[] { Side(2, score: 2, role: 1), Side(3, score: 0, role: 2) } : [],
        ];

        DecodedEntity Side(int team, int score, int role) => Entity(decoder, TeamClassId, 48 + team, new Dictionary<string, PropertyValue>
        {
            ["m_iTeamNum"] = PropertyValue.FromInt(team), ["m_iScore"] = PropertyValue.FromInt(score), ["m_iRole"] = PropertyValue.FromInt(role),
        });

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// A point-of-view recorder on RED (entity 1) and a `CTFObjectiveResource` whose one point BLU is capping, created in
    /// one full update at <paramref name="tick"/> after a `net_Tick` naming <paramref name="serverTick"/>: the capping
    /// team's arrival runs `SetCappingTeam`, which stamps `gpGlobals->curtime` (`c_team_objectiveresource.cpp:324-343`).
    /// </summary>
    /// <param name="tick">The demo's tick for the packet.</param>
    /// <param name="serverTick">The server's tick the packet's `net_Tick` names.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithCapping(int tick, int serverTick)
    {
        const int ObjectiveClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables,
                ArrayTable("m_iCappingTeam"),
                new SendTable(
                    "DT_BaseTeamObjectiveResource",
                    NeedsDecoder: true,
                    [UnsignedInt("m_iNumControlPoints", bits: 4), Table("m_iCappingTeam", "m_iCappingTeam")]),
                new SendTable("DT_TFObjectiveResource", NeedsDecoder: true, [Table("baseclass", "DT_BaseTeamObjectiveResource")]),
            ],
            [.. baseline.ServerClasses, new ServerClass(ObjectiveClassId, "CTFObjectiveResource", "DT_TFObjectiveResource")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, ObjectiveClassId, 43, new Dictionary<string, PropertyValue>
            {
                ["m_iNumControlPoints"] = PropertyValue.FromInt(1),
                ["m_iCappingTeam.000"] = PropertyValue.FromInt(SceneTeams.Blu),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(sourceTv: false)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new NetTickMessage(serverTick, 0, 0),
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>A demo carrying one player (the builder) and one `CObjectSentrygun`, every field of the object set to a distinctive value.</summary>
    /// <param name="rebuilt">
    /// When set, a delta at that tick re-creates the sentry at the same index with a new serial, moved along X, and an empty
    /// delta ten ticks later carries the demo past it: a new object at a reused index.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    /// <param name="old">Whether objects have no mode and a sentry is 3, as before July 2010 (B1299); where it is said at all one is also said to be destroyed, as 3.</param>
    /// <param name="own">The entities whose handles are in the builder's own `player_object_array`, who is then an Engineer; null sends neither.</param>
    /// <param name="wrangled">
    /// The ticks a Wrangler has the sentry from and till, its shield 20 ticks longer, its enemy the builder himself; the sentry is then finished and at
    /// level 1, the demo ends 100 ticks on; null for a demo that has no such fields.
    /// </param>
    public static byte[] DemoWithBuilding(
        (int Tick, float X)? rebuilt = null, bool? old = null, IReadOnlyList<int>? own = null, (int From, int Till)? wrangled = null)
    {
        string mode = old == true ? "m_iNoMode" : "m_iObjectMode";
        const int BuilderClassId = PlayerClassId;
        const int SentrygunClassId = 1;

        // `SPROP_INSIDEARRAY`, and the array's name as `SendPropArray2` writes it (B1311).
        const int InsideArray = 1 << 8;
        const string Objects = "\"player_object_array\"";
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables =
        [
            .. baseline.Tables.Select(table => own is not null && table.Name == "DT_TFPlayer"
                ? table with { Properties = [.. table.Properties, Table("m_PlayerClass", "DT_TFPlayerClassShared"), Table("tflocaldata", "DT_TFLocalPlayerExclusive")] }
                : table),
            new SendTable("DT_TFPlayerClassShared", NeedsDecoder: true, [UnsignedInt("m_iClass", bits: 4)]),
            new SendTable(
                "DT_TFLocalPlayerExclusive",
                NeedsDecoder: true,
                [
                    UnsignedInt("player_object_array_element", bits: 21) with { Flags = SendPropDecoder.UnsignedFlag | InsideArray },
                    new SendProperty(SendPropType.Array, Objects, 0, string.Empty, 0f, 0f, 0, 6),
                ]),
            new SendTable(
                "DT_BaseObject",
                NeedsDecoder: true,
                [
                    Int("m_iHealth", bits: 16), Int("m_iMaxHealth", bits: 16), UnsignedInt("m_bHasSapper", bits: 1),
                    UnsignedInt("m_iObjectType", bits: 8), UnsignedInt("m_bBuilding", bits: 1), UnsignedInt("m_bPlacing", bits: 1),
                    UnsignedInt("m_bCarried", bits: 1), UnsignedInt("m_bMiniBuilding", bits: 1), UnsignedInt("m_bDisabled", bits: 1),
                    UnsignedInt("m_hBuilder", bits: 21), UnsignedInt("m_iUpgradeLevel", bits: 3), UnsignedInt("m_iUpgradeMetal", bits: 10),
                    UnsignedInt("m_iUpgradeMetalRequired", bits: 10), UnsignedInt(mode, bits: 2),
                    UnsignedInt("m_bDisposableBuilding", bits: 1), NoScaleFloat("m_flPercentageConstructed"),
                    VectorXy("m_vecOrigin", bits: 32), Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32),
                    Table("baseclass", "DT_BaseEntity"), Table("m_Collision", "DT_CollisionProperty"),
                ]),
            new SendTable("DT_CollisionProperty", NeedsDecoder: true,
            [
                NoScaleVector("m_vecMins"), NoScaleVector("m_vecMaxs"), UnsignedInt("m_nSolidType", bits: 3), UnsignedInt("m_usSolidFlags", bits: 10),
            ]),
            new SendTable(
                "DT_ObjectSentrygun",
                NeedsDecoder: true,
                [
                    Int("m_iAmmoShells", bits: 16), Int("m_iAmmoRockets", bits: 16), Table("baseclass", "DT_BaseObject"),
                    .. wrangled is null
                        ? (SendProperty[])[]
                        : [UnsignedInt("m_bPlayerControlled", bits: 1), UnsignedInt("m_nShieldLevel", bits: 4), UnsignedInt("m_hEnemy", bits: 21)],
                ]),
        ];

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(SentrygunClassId, "CObjectSentrygun", "DT_ObjectSentrygun"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> builder = new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            ["m_lifeState"] = PropertyValue.FromInt(0),
        };

        if (own is not null)
        {
            builder["m_iClass"] = PropertyValue.FromInt(9);
            builder[Objects] = PropertyValue.FromArray([.. own.Select(static entity => LoadoutHandle(entity))]);
        }

        List<DecodedEntity> entities = [Entity(decoder, BuilderClassId, 1, builder), Sentry(128.5f)];

        DecodedEntity Sentry(float x) => Entity(decoder, SentrygunClassId, 55, new Dictionary<string, PropertyValue>
            {
                ["m_iHealth"] = PropertyValue.FromInt(111),
                ["m_iMaxHealth"] = PropertyValue.FromInt(150),
                ["m_bHasSapper"] = PropertyValue.FromInt(1),
                ["m_iObjectType"] = PropertyValue.FromInt(old == true ? 3 : 2), // OBJ_SENTRYGUN
                ["m_bBuilding"] = PropertyValue.FromInt(1),
                ["m_bPlacing"] = PropertyValue.FromInt(0),
                ["m_bCarried"] = PropertyValue.FromInt(1),
                ["m_bMiniBuilding"] = PropertyValue.FromInt(0),
                ["m_bDisabled"] = PropertyValue.FromInt(1),

                // A handle is the slot in the low 11 bits and a serial above; entity 1's serial is 0.
                ["m_hBuilder"] = wrangled is null ? PropertyValue.FromInt(1) : LoadoutHandle(1),
                ["m_iUpgradeLevel"] = PropertyValue.FromInt(wrangled is null ? 3 : 1),
                ["m_iUpgradeMetal"] = PropertyValue.FromInt(197),
                ["m_iUpgradeMetalRequired"] = PropertyValue.FromInt(200),
                [mode] = PropertyValue.FromInt(1),
                ["m_bDisposableBuilding"] = PropertyValue.FromInt(1),
                ["m_flPercentageConstructed"] = PropertyValue.FromFloat(0.75f),
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(x, -64.25f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(32.75f),
                ["m_iAmmoShells"] = PropertyValue.FromInt(140),
                ["m_iAmmoRockets"] = PropertyValue.FromInt(6),
                ["m_vecMins"] = PropertyValue.FromVector(-20f, -20f, 0f),
                ["m_vecMaxs"] = PropertyValue.FromVector(20f, 20f, 66f),
                ["m_nSolidType"] = PropertyValue.FromInt(2), // SOLID_BBOX
                ["m_usSolidFlags"] = PropertyValue.FromInt(4), // FSOLID_NOT_SOLID
                ["m_nModelIndex"] = PropertyValue.FromInt(1),
            });

        PacketEntitiesMessage Snapshot(IReadOnlyList<DecodedEntity> changed, int? deltaFrom)
        {
            byte[] body = decoder.EncodeEntities(changed, [], isDelta: deltaFrom is not null, 0, out int bits);
            return new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: deltaFrom is not null,
                DeltaFromTick: deltaFrom,
                BaselineIndex: false,
                UpdatedEntries: changed.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body);
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/buildables/sentry1.mdl"], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 100, Snapshot(entities, null)),
        ];

        if (rebuilt is { } again)
        {
            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, again.Tick, Snapshot([Sentry(again.X) with { SerialNumber = 56 }], 100)));
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, again.Tick + 10, Snapshot([], again.Tick)));
        }

        if (wrangled is { } held)
        {
            // Entity 1's serial is its index, as every entity's of `Entity`.
            int before = 100;
            foreach ((int tick, int controlled, int shield) in
                ((int, int, int)[])[(held.From, 1, 1), (held.Till, 0, 1), (held.Till + 20, 0, 0), (held.Till + 100, 0, 0)])
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, Snapshot(
                    [
                        Entity(decoder, SentrygunClassId, 55, new Dictionary<string, PropertyValue>
                        {
                            ["m_bPlayerControlled"] = PropertyValue.FromInt(controlled),
                            ["m_nShieldLevel"] = PropertyValue.FromInt(shield),
                            ["m_hEnemy"] = LoadoutHandle(1),
                        }) with { UpdateType = EntityUpdateType.Delta },
                    ],
                    before)));
                before = tick;
            }
        }

        if (old is not null)
        {
            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 101,
                new GameEventListMessage([new GameEventDefinition(1, "object_destroyed", [new GameEventField("objecttype", GameEventValueType.Short)])]),
                new GameEventMessage(1, "object_destroyed", new Dictionary<string, object?> { ["objecttype"] = (short)3 })));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// A player, a `CTFDroppedWeapon` (entity 60), a `CTFReviveMarker` (61), and game rules carrying the respawn-wave arrays
    /// and a robot destruction logic — every field the target ID's generic branch reads, set to a distinctive value.
    /// </summary>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>The dropped weapon's model, index 2 in the model precache.</remarks>
    public static byte[] DemoWithIdEntities()
    {
        const int WeaponClassId = 1;
        const int MarkerClassId = 2;
        const int RulesClassId = 3;
        const int RobotLogicClassId = 4;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables =
        [
            .. baseline.Tables,
            new SendTable("DT_CollisionProperty", NeedsDecoder: true,
            [
                NoScaleVector("m_vecMins"), NoScaleVector("m_vecMaxs"), UnsignedInt("m_nSolidType", bits: 3), UnsignedInt("m_usSolidFlags", bits: 10),
            ]),
            new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true,
            [
                UnsignedInt("m_iItemDefinitionIndex", bits: 16), UnsignedInt("m_iEntityQuality", bits: 8), UnsignedInt("m_iAccountID", bits: 32),
                UnsignedInt("m_bInitialized", bits: 1),
            ]),
            new SendTable("DT_TFDroppedWeapon", NeedsDecoder: true,
            [
                Table("m_Item", "DT_ScriptCreatedItem"), NoScaleFloat("m_flChargeLevel"),
                VectorXy("m_vecOrigin", bits: 32), Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32), NoScaleVector("m_angRotation"),
                Table("baseclass", "DT_BaseEntity"), Table("m_Collision", "DT_CollisionProperty"),
            ]),
            new SendTable("DT_TFReviveMarker", NeedsDecoder: true,
            [
                UnsignedInt("m_hOwner", bits: 21), Int("m_iHealth", bits: 16), Int("m_iMaxHealth", bits: 16),
                VectorXy("m_vecOrigin", bits: 32), Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32),
                Table("baseclass", "DT_BaseEntity"), Table("m_Collision", "DT_CollisionProperty"),
            ]),
            new SendTable("m_flNextRespawnWave", NeedsDecoder: false, [NoScaleFloat("000"), NoScaleFloat("001"), NoScaleFloat("002"), NoScaleFloat("003")]),
            new SendTable("m_TeamRespawnWaveTimes", NeedsDecoder: false, [NoScaleFloat("000"), NoScaleFloat("001"), NoScaleFloat("002"), NoScaleFloat("003")]),
            new SendTable("DT_TeamplayRoundBasedRules", NeedsDecoder: true,
            [
                Table("m_flNextRespawnWave", "m_flNextRespawnWave"), Table("m_TeamRespawnWaveTimes", "m_TeamRespawnWaveTimes"),
            ]),
            new SendTable("DT_TFGameRulesProxy", NeedsDecoder: true, [Table("teamplayroundbased_gamerules_data", "DT_TeamplayRoundBasedRules")]),
            new SendTable("DT_TFRobotDestructionLogic", NeedsDecoder: true, [NoScaleFloat("m_flBlueTeamRespawnScale"), NoScaleFloat("m_flRedTeamRespawnScale")]),
        ];

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(WeaponClassId, "CTFDroppedWeapon", "DT_TFDroppedWeapon"),
                new ServerClass(MarkerClassId, "CTFReviveMarker", "DT_TFReviveMarker"),
                new ServerClass(RulesClassId, "CTFGameRulesProxy", "DT_TFGameRulesProxy"),
                new ServerClass(RobotLogicClassId, "CTFRobotDestructionLogic", "DT_TFRobotDestructionLogic"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, WeaponClassId, 60, new Dictionary<string, PropertyValue>
            {
                ["m_nModelIndex"] = PropertyValue.FromInt(2),
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(211),
                ["m_iEntityQuality"] = PropertyValue.FromInt(11),
                ["m_iAccountID"] = PropertyValue.FromInt(123456789),
                ["m_bInitialized"] = PropertyValue.FromInt(1),
                ["m_flChargeLevel"] = PropertyValue.FromFloat(0.625f),
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(10.5f, -20.25f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(4.75f),
                ["m_angRotation"] = PropertyValue.FromVector(0f, 90f, 0f),
                ["m_vecMins"] = PropertyValue.FromVector(-30f, -4f, -2f),
                ["m_vecMaxs"] = PropertyValue.FromVector(30f, 4f, 6f),
                ["m_nSolidType"] = PropertyValue.FromInt(6), // SOLID_VPHYSICS
                ["m_usSolidFlags"] = PropertyValue.FromInt(0x200), // FSOLID_NOT_STANDABLE
            }),
            Entity(decoder, MarkerClassId, 61, new Dictionary<string, PropertyValue>
            {
                ["m_hOwner"] = PropertyValue.FromInt(1),
                ["m_iHealth"] = PropertyValue.FromInt(37),
                ["m_iMaxHealth"] = PropertyValue.FromInt(85),
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(-100f, 50f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(8f),
                ["m_vecMins"] = PropertyValue.FromVector(-12f, -12f, 0f),
                ["m_vecMaxs"] = PropertyValue.FromVector(12f, 12f, 48f),
                ["m_nSolidType"] = PropertyValue.FromInt(2), // SOLID_BBOX
                ["m_usSolidFlags"] = PropertyValue.FromInt(8), // FSOLID_TRIGGER
            }),
            Entity(decoder, RulesClassId, 40, new Dictionary<string, PropertyValue>
            {
                ["m_flNextRespawnWave.002"] = PropertyValue.FromFloat(120.5f),
                ["m_flNextRespawnWave.003"] = PropertyValue.FromFloat(131.25f),
                ["m_TeamRespawnWaveTimes.002"] = PropertyValue.FromFloat(6f),
                ["m_TeamRespawnWaveTimes.003"] = PropertyValue.FromFloat(-1f),
            }),
            Entity(decoder, RobotLogicClassId, 41, new Dictionary<string, PropertyValue>
            {
                ["m_flRedTeamRespawnScale"] = PropertyValue.FromFloat(0.25f),
                ["m_flBlueTeamRespawnScale"] = PropertyValue.FromFloat(0.5f),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/a.mdl", DroppedWeaponModel], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The model <see cref="DemoWithIdEntities"/>'s dropped weapon names.</summary>
    public const string DroppedWeaponModel = "models/weapons/w_models/w_shotgun.mdl";

    /// <summary>A decoder over the default schema, which the encoder also needs.</summary>
    public static EntityDecoder Decoder()
    {
        DemoSchema schema = Schema();
        return new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
    }

    /// <summary>
    /// A demo whose single snapshot creates one player at a position, with the given properties.
    /// </summary>
    /// <param name="values">Property names and values, e.g. <c>["m_iHealth"] = 125</c>.</param>
    /// <param name="entityIndex">Which entity slot the player occupies.</param>
    /// <param name="tick">The tick the snapshot is stamped with.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentException">A named property is not in the flattened list.</exception>
    public static byte[] Demo(
        IReadOnlyDictionary<string, PropertyValue> values, int entityIndex = 1, int tick = 66) =>
        Demo(OriginTable.NonLocal, tick, (entityIndex, values));

    /// <summary>A demo whose single snapshot creates several players at once.</summary>
    /// <param name="origin">Which exclusive table carries their positions.</param>
    /// <param name="tick">The tick the snapshot is stamped with.</param>
    /// <param name="players">One entry per player: its slot and its properties.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="players"/> is null.</exception>
    /// <remarks>
    /// **Several entities in one snapshot is a different code path from one repeated.** Entity
    /// indices are delta-coded, so the encoder writes the GAP to the next slot rather than the slot
    /// itself — a demo with players in slots 1, 2 and 5 exercises that, and three separate
    /// single-player demos do not.
    /// </remarks>
    public static byte[] Demo(
        OriginTable origin,
        int tick,
        params (int EntityIndex, IReadOnlyDictionary<string, PropertyValue> Values)[] players) =>
        Demo(origin, tick, serverTick: null, players);

    /// <summary>A demo whose one packet at tick 10 carries these messages, after the usual signon.</summary>
    /// <param name="messages">The messages.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithMessages(params INetMessage[] messages) =>
        SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(Schema()),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 10, messages));

    /// <summary>A demo whose packets carry these messages at these ticks, after the usual signon.</summary>
    /// <param name="packets">Each packet's tick and messages, in stream order.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithMessagesAt(params (int Tick, INetMessage[] Messages)[] packets) =>
        SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
                SyntheticDemo.DataTables(Schema()),
                .. packets.Select(packet => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, packet.Tick, packet.Messages)),
            ]);

    /// <summary>One player standing at the origin, each packet carrying its `net_Tick`, these messages and his snapshot.</summary>
    /// <param name="packets">Each packet's tick and messages, in stream order.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfOnePlayerWithMessagesAt(params (int Tick, INetMessage[] Messages)[] packets) =>
        DemoOfOnePlayerAtProtocol(SyntheticDemo.DefaultProtocol, packets);

    /// <summary><see cref="DemoOfOnePlayerWithMessagesAt"/>, recorded at a network protocol.</summary>
    /// <param name="protocol">The protocol.</param>
    /// <param name="packets">Each packet's tick and messages, in stream order.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfOnePlayerAtProtocol(ushort protocol, params (int Tick, INetMessage[] Messages)[] packets) =>
        DemoOfSnapshots(
            Schema(),
            intervalPerTick: 0.015f,
            [.. packets.Select(static packet => (packet.Tick, (IReadOnlyDictionary<string, PropertyValue>)new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            }))],
            preludes: [.. packets.Select(static packet => (INetMessage[])[new NetTickMessage(packet.Tick, 0, 0), .. packet.Messages])],
            protocol: protocol);

    /// <summary>A demo whose snapshot follows a `net_Tick` naming the server's own tick.</summary>
    /// <param name="tick">The demo's tick for the snapshot.</param>
    /// <param name="serverTick">`gpGlobals->tickcount` on the recording server.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoAtServerTick(int tick, int serverTick) =>
        Demo(OriginTable.NonLocal, tick, serverTick, (1, new Dictionary<string, PropertyValue>()));

    private static byte[] Demo(
        OriginTable origin,
        int tick,
        int? serverTick,
        params (int EntityIndex, IReadOnlyDictionary<string, PropertyValue> Values)[] players)
    {
        ArgumentNullException.ThrowIfNull(players);

        DemoSchema schema = Schema(origin);
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PlayerClassId);
        List<DecodedEntity> entities = [];

        // Ascending, because a snapshot's entity indices are delta-coded and the encoder writes the
        // gap to the next slot. Out of order it encodes negative gaps, which is not a stream any
        // server produces.
        foreach ((int entityIndex, IReadOnlyDictionary<string, PropertyValue> values) in
            players.OrderBy(player => player.EntityIndex))
        {
            ArgumentNullException.ThrowIfNull(values);

            List<DecodedProperty> properties = [];
            foreach ((string name, PropertyValue value) in values)
            {
                int index = IndexOf(flat, name);
                properties.Add(new DecodedProperty(index, flat[index], value));
            }

            // Sorted by property index, for the same reason: properties are delta-coded against
            // the previous index. Out of order they encode to a stream that decodes to different
            // properties entirely.
            properties.Sort((left, right) => left.Index.CompareTo(right.Index));

            entities.Add(new DecodedEntity(
                entityIndex,
                PlayerClassId,

                // A distinct serial per slot, so two players are two tracks rather than one slot
                // being reused. TrackIdentity keys on the pair.
                SerialNumber: entityIndex,
                EntityUpdateType.Enter,
                properties));
        }

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);
        PacketEntitiesMessage snapshot = new(
            MaxEntries: 64,
            IsDelta: false,
            DeltaFromTick: null,
            BaselineIndex: false,
            UpdatedEntries: entities.Count,
            LengthBits: bits,
            UpdateBaseline: false,
            Body: body);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(playerSlot: SourceTvSlot)),
            SyntheticDemo.DataTables(schema),
            serverTick is { } server
                ? SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, new NetTickMessage(server, 0, 0), snapshot)
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, snapshot));
    }

    /// <summary>
    /// A demo carrying players and a <c>CTFPlayerResource</c> stating each one's team and class.
    /// </summary>
    /// <param name="tick">The tick the snapshot is stamped with.</param>
    /// <param name="players">Player slot, team and class for each.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="players"/> is null.</exception>
    /// <remarks>
    /// The players themselves carry a position and nothing else about their identity, which is the
    /// modern shape: a reader taking team off the player entity gets it from the fallback and a
    /// reader taking class off it gets nothing at all.
    /// </remarks>
    public static byte[] DemoWithResource(
        int tick, params (int EntityIndex, int Team, int PlayerClass)[] players)
    {
        ArgumentNullException.ThrowIfNull(players);

        return DemoWithResourceAndOwnTeams(
            tick, [.. players.Select(player => (player.EntityIndex, player.Team, (int?)null, player.PlayerClass))]);
    }

    /// <summary>
    /// <see cref="DemoWithResource"/> with each player entity also carrying its own <c>m_iTeamNum</c>, which may
    /// disagree with the resource's <c>m_iTeam</c> — as it does for up to a resource think after a team switch (B65).
    /// </summary>
    /// <param name="tick">The tick the snapshot is stamped with.</param>
    /// <param name="players">Player slot, the resource's team, the entity's own team (null: not sent), and class.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="players"/> is null.</exception>
    public static byte[] DemoWithResourceAndOwnTeams(
        int tick, params (int EntityIndex, int ResourceTeam, int? OwnTeam, int PlayerClass)[] players)
    {
        ArgumentNullException.ThrowIfNull(players);

        DemoSchema schema = SchemaWithResource();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities = [];

        foreach ((int entityIndex, _, int? ownTeam, _) in players.OrderBy(player => player.EntityIndex))
        {
            Dictionary<string, PropertyValue> values = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(entityIndex * 64f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            };

            if (ownTeam is { } own)
            {
                values["m_iTeamNum"] = PropertyValue.FromInt(own);
            }

            entities.Add(Entity(decoder, PlayerClassId, entityIndex, values));
        }

        // The resource sits after the players, because entity indices are delta-coded and the
        // encoder writes ascending gaps.
        Dictionary<string, PropertyValue> arrays = [];
        foreach ((int entityIndex, int team, _, int playerClass) in players)
        {
            string slot = entityIndex.ToString("D3", CultureInfo.InvariantCulture);
            arrays[$"m_iTeam.{slot}"] = PropertyValue.FromInt(team);
            arrays[$"m_iPlayerClass.{slot}"] = PropertyValue.FromInt(playerClass);
        }

        entities.Add(Entity(decoder, ResourceClassId, ResourceEntityIndex, arrays));

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// A schema whose <c>CTFPlayerResource</c> also carries the scoreboard's own fields —
    /// connected, valid, alive, score, total score, deaths, ping and active dominations — on top
    /// of the team and class <see cref="SchemaWithResource"/> already declares.
    /// </summary>
    /// <remarks>
    /// A rebuild of <see cref="SchemaWithResource"/>'s own tables rather than an edit to it, the
    /// same reasoning as <see cref="SchemaWithConditions"/>: appending to a table every other
    /// fixture shares would shift flattened indices under tests that never asked for these fields.
    /// </remarks>
    public static DemoSchema SchemaWithScoreboard()
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);

        return new DemoSchema(
            [
                .. baseline.Tables,

                // Every array's own sub-table declared BEFORE the table that references it,
                // matching SchemaWithResource's own order exactly.
                ArrayTable("m_iTeam"),
                ArrayTable("m_iPlayerClass"),
                // bits: 2, not 1 — ArrayTable's elements are SIGNED (`Int`), and a 1-bit signed
                // field can only hold -1 and 0; writing 1 into it corrupts the whole entity's
                // decode, not just this property.
                ArrayTable("m_bConnected", bits: 2),
                ArrayTable("m_bValid", bits: 2),
                ArrayTable("m_bAlive", bits: 2),
                ArrayTable("m_iScore", bits: 10),
                ArrayTable("m_iTotalScore", bits: 10),
                ArrayTable("m_iDeaths", bits: 10),
                ArrayTable("m_iPing", bits: 10),
                ArrayTable("m_iActiveDominations", bits: 5),
                ArrayTable("m_iStreaks", bits: 10),
                new SendTable("DT_TFPlayerResource", NeedsDecoder: true,
                [
                    Table("m_iTeam", "m_iTeam"),
                    Table("m_iPlayerClass", "m_iPlayerClass"),
                    Table("m_bConnected", "m_bConnected"),
                    Table("m_bValid", "m_bValid"),
                    Table("m_bAlive", "m_bAlive"),
                    Table("m_iScore", "m_iScore"),
                    Table("m_iTotalScore", "m_iTotalScore"),
                    Table("m_iDeaths", "m_iDeaths"),
                    Table("m_iPing", "m_iPing"),
                    Table("m_iActiveDominations", "m_iActiveDominations"),
                    Table("m_iStreaks", "m_iStreaks"),
                ]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(ResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
            ]);
    }

    /// <summary>
    /// A demo carrying only a <c>CTFPlayerResource</c>, stating every field
    /// <c>CTFClientScoreBoardDialog::UpdatePlayerList</c> reads for each slot.
    /// </summary>
    /// <param name="players">Each connected or valid slot's resource fields.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="players"/> is null.</exception>
    /// <remarks>
    /// **A camera entity carries the only position, at an index no scoreboard slot uses.** The
    /// scoreboard's own loop reads the resource for every slot that is connected or valid, whether
    /// or not that slot has a positioned <c>CTFPlayer</c> this tick — this fixture's resource slots
    /// carry no position at all, the same as a spectator or a mid-connect player. A frame is only
    /// recorded when the packet moved something, so one positioned entity is what makes the frame
    /// exist for <see cref="Core.Scene.HostFrame.ScoreboardPlayers"/> to find, exactly as
    /// <see cref="DemoWithBuilding"/> pairs its building with a player entity for the same reason.
    /// </remarks>
    public static byte[] DemoWithScoreboard(
        params (int EntityIndex, bool Connected, bool Valid, int Team, bool Alive, int Score, int TotalScore, int Deaths, int Ping, int PlayerClass, int ActiveDominations)[] players)
    {
        ArgumentNullException.ThrowIfNull(players);

        const int CameraEntityIndex = 90;

        DemoSchema schema = SchemaWithScoreboard();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> arrays = [];

        foreach ((int entityIndex, bool connected, bool valid, int team, bool alive, int score, int totalScore, int deaths, int ping, int playerClass, int activeDominations) in players)
        {
            string slot = entityIndex.ToString("D3", CultureInfo.InvariantCulture);
            arrays[$"m_bConnected.{slot}"] = PropertyValue.FromInt(connected ? 1 : 0);
            arrays[$"m_bValid.{slot}"] = PropertyValue.FromInt(valid ? 1 : 0);
            arrays[$"m_iTeam.{slot}"] = PropertyValue.FromInt(team);
            arrays[$"m_bAlive.{slot}"] = PropertyValue.FromInt(alive ? 1 : 0);
            arrays[$"m_iScore.{slot}"] = PropertyValue.FromInt(score);
            arrays[$"m_iTotalScore.{slot}"] = PropertyValue.FromInt(totalScore);
            arrays[$"m_iDeaths.{slot}"] = PropertyValue.FromInt(deaths);
            arrays[$"m_iPing.{slot}"] = PropertyValue.FromInt(ping);
            arrays[$"m_iPlayerClass.{slot}"] = PropertyValue.FromInt(playerClass);
            arrays[$"m_iActiveDominations.{slot}"] = PropertyValue.FromInt(activeDominations);

            // Four streaks of each player, his kills' first (c_tf_playerresource.cpp:133): here as many as his score, and one more of the next kind.
            arrays[$"m_iStreaks.{(entityIndex * 4).ToString("D3", CultureInfo.InvariantCulture)}"] = PropertyValue.FromInt(score);
            arrays[$"m_iStreaks.{((entityIndex * 4) + 1).ToString("D3", CultureInfo.InvariantCulture)}"] = PropertyValue.FromInt(score + 1);
        }

        // Ascending entity index, because entities are delta-coded and the encoder writes
        // ascending gaps (the same reasoning DemoWithResource's own comment gives).
        List<DecodedEntity> entities =
        [
            Entity(decoder, ResourceClassId, ResourceEntityIndex, arrays),
            Entity(decoder, PlayerClassId, CameraEntityIndex, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
        ];
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// A wave of Mann vs. Machine as its scoreboard needs it (B1235): the recorder, connected and with no team yet, has done 100 damage as a snapshot at 100
    /// says; at 110 he spends 400 on an upgrade and the wave is over; at 120 the player resource says 30 damage.
    /// </summary>
    /// <param name="account">His Steam account.</param>
    /// <param name="spentMessage">The id of `MVMLocalPlayerWaveSpendingValue`.</param>
    /// <param name="newLevelAt">A tick at which the server starts a level anew and sends the first snapshot again, or null.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfAWave(uint account, int spentMessage, int? newLevelAt = null)
    {
        const int Rules = 2, Stats = 3, Objectives = 4;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(static table => table.Name == "DT_TFPlayer"
                    ? table with { Properties = [.. table.Properties, Table("m_Shared", "DT_TFPlayerSharedLocal")] }
                    : table),
                new SendTable("DT_TFPlayerSharedLocal", NeedsDecoder: true,
                    [Table("m_ScoreData", "DT_TFPlayerScoringDataExclusive"), Table("m_RoundScoreData", "DT_TFPlayerScoringDataExclusive")]),
                new SendTable("DT_TFPlayerScoringDataExclusive", NeedsDecoder: true, [UnsignedInt("m_iCaptures", bits: 10), UnsignedInt("m_iKillAssists", bits: 12)]),
                ArrayTable("m_bConnected", bits: 2),
                ArrayTable("m_iTeam"),
                ArrayTable("m_iDamage", bits: 10),
                new SendTable("DT_TFPlayerResource", NeedsDecoder: true,
                    [Table("m_bConnected", "m_bConnected"), Table("m_iTeam", "m_iTeam"), Table("m_iDamage", "m_iDamage")]),
                new SendTable("DT_TFGameRules", NeedsDecoder: true, [UnsignedInt("m_bPlayingMannVsMachine", bits: 1)]),
                new SendTable("DT_TFGameRulesProxy", NeedsDecoder: true, [Table("tf_gamerules_data", "DT_TFGameRules")]),
                new SendTable("DT_MannVsMachineStats", NeedsDecoder: true, [UnsignedInt("m_iCurrentWaveIdx", bits: 5)]),
                new SendTable("DT_TFObjectiveResource", NeedsDecoder: true, [Int("m_nMannVsMachineWaveCount", bits: 8)]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(ResourceClassId, "CTFPlayerResource", "DT_TFPlayerResource"),
                new ServerClass(Rules, "CTFGameRulesProxy", "DT_TFGameRulesProxy"),
                new ServerClass(Stats, "CMannVsMachineStats", "DT_MannVsMachineStats"),
                new ServerClass(Objectives, "CTFObjectiveResource", "DT_TFObjectiveResource"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        byte[] record = new byte[PlayerInfo.RecordBytes];
        "Nemo"u8.CopyTo(record);
        BitConverter.GetBytes(2u).CopyTo(record, 32);
        BitConverter.GetBytes(account).CopyTo(record, 72);

        INetMessage[] level =
        [
            ServerInfo(sourceTv: false),
            SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", (IReadOnlyList<byte>)record)], maxEntries: 64),
        ];
        PacketEntitiesMessage whole = Snapshot(
            null,
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_iCaptures"] = PropertyValue.FromInt(3),
                ["m_iKillAssists"] = PropertyValue.FromInt(11),
            }),
            Entity(decoder, ResourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue>
            {
                ["m_bConnected.001"] = PropertyValue.FromInt(1),
                ["m_iTeam.001"] = PropertyValue.FromInt(0),
                ["m_iDamage.001"] = PropertyValue.FromInt(100),
            }),
            Entity(decoder, Rules, 40, new Dictionary<string, PropertyValue> { ["m_bPlayingMannVsMachine"] = PropertyValue.FromInt(1) }),
            Entity(decoder, Stats, 41, new Dictionary<string, PropertyValue> { ["m_iCurrentWaveIdx"] = PropertyValue.FromInt(0) }),
            Entity(decoder, Objectives, 42, new Dictionary<string, PropertyValue> { ["m_nMannVsMachineWaveCount"] = PropertyValue.FromInt(1) }));

        // The SteamID in eight bytes, the wave, `MVMEvent_BoughtUpgrade` and the cost in two.
        byte[] spent = [.. BitConverter.GetBytes(0x0110000100000000UL | account), 0, 5, .. BitConverter.GetBytes((short)400)];

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, level),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 100, whole),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 110,
                new GameEventListMessage([new GameEventDefinition(1, "mvm_wave_complete", [])]),
                new UserMessage(spentMessage, "MVMLocalPlayerWaveSpendingValue", spent.Length * 8, Body: spent),
                new GameEventMessage(1, "mvm_wave_complete", new Dictionary<string, object?>())),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 120, Snapshot(100, Entity(
                decoder, ResourceClassId, ResourceEntityIndex, new Dictionary<string, PropertyValue> { ["m_iDamage.001"] = PropertyValue.FromInt(30) })
                with { UpdateType = EntityUpdateType.Delta })),
        ];

        if (newLevelAt is { } at)
        {
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, at, level));
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, at + 1, whole));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);

        PacketEntitiesMessage Snapshot(int? from, params DecodedEntity[] entities)
        {
            byte[] body = decoder.EncodeEntities(entities, [], isDelta: from is not null, 0, out int bits);

            return new PacketEntitiesMessage(
                MaxEntries: 64, IsDelta: from is not null, DeltaFromTick: from, BaselineIndex: false, UpdatedEntries: entities.Length, LengthBits: bits,
                UpdateBaseline: false, Body: body);
        }
    }

    /// <summary>
    /// The one-player demo, synced, on a map, that plays to a tick: a snapshot at 0 and one at the tick, and a header whose
    /// count says the same. A demo plays to the tick it reads `dem_stop` on, not to its header's count (B937).
    /// </summary>
    /// <param name="map">The map the header names.</param>
    /// <param name="ticks">The last tick.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoPlayedTo(string map, int ticks)
    {
        byte[] demo = DemoOverTicks(0.015f, (0, 0f, 0f), (ticks, 0f, 0f));
        DemoHeader header = DemoHeader.Parse(demo.AsSpan(0, DemoHeader.SizeBytes)) with
        {
            MapName = map,
            PlaybackTicks = ticks,
            PlaybackFrames = ticks,
            PlaybackTimeSeconds = ticks * 0.015f,
        };

        return DemoWriter.Write(header, SyntheticDemo.Synced(demo));
    }

    /// <summary>
    /// A demo whose one player is at a different place on each of several ticks.
    /// </summary>
    /// <param name="intervalPerTick">
    /// The server's tick interval, recorded in <c>svc_ServerInfo</c>. Never a constant in real
    /// demos — early servers ran 33 tick — so it is a parameter here rather than a fixture default.
    /// </param>
    /// <param name="positions">One entry per snapshot: the tick, and where the player is on it.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="positions"/> is null.</exception>
    /// <remarks>
    /// **Each snapshot after the first is a DELTA, which is what a real demo sends.** A stream of
    /// full snapshots would decode correctly and exercise none of the delta path — and the delta
    /// path is where an entity keeps the properties an update does not mention.
    /// </remarks>
    public static byte[] DemoOverTicks(
        float intervalPerTick, params (int Tick, float X, float Y)[] positions) =>
        DemoOverTicks(intervalPerTick, model: null, positions);

    /// <summary>
    /// The one-player demo over ticks, the player's entering update giving him <paramref name="model"/> as his
    /// <c>m_iszCustomModel</c> when given: the model `C_TFPlayer::ValidateModelIndex` takes with no install's class models
    /// to name one (`tf_playerclass_shared.cpp:136`), and the client interpolates only an entity with a model
    /// (`C_BaseEntity::ShouldInterpolate`, `!GetModel()`).
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="model">The player's custom model path, or null for none.</param>
    /// <param name="positions">One entry per snapshot: the tick, and where the player is on it.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="positions"/> is null.</exception>
    public static byte[] DemoOverTicks(
        float intervalPerTick, string? model, params (int Tick, float X, float Y)[] positions)
    {
        ArgumentNullException.ThrowIfNull(positions);

        return DemoOfSnapshots(
            model is null ? Schema() : SchemaWithGestures(),
            intervalPerTick,
            [
                .. positions.Select((position, index) =>
                {
                    Dictionary<string, PropertyValue> values = new()
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(position.X, position.Y),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                    };

                    if (model is not null && index == 0)
                    {
                        values["m_iszCustomModel"] = PropertyValue.FromString(model);
                    }

                    return (position.Tick, (IReadOnlyDictionary<string, PropertyValue>)values);
                }),
            ],
            preludes: model is null ? null : [.. positions.Select(static position => new INetMessage[] { new NetTickMessage(position.Tick, 0, 0) })]);
    }

    /// <summary>A demo whose one player moves along X and turns his eyes, a snapshot per entry (B749).</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Each snapshot's tick, X position, eye yaw and eye pitch.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    public static byte[] DemoOfEyesOverTicks(
        float intervalPerTick, params (int Tick, float X, float EyeYaw, float EyePitch)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select(snapshot => (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(snapshot.X, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                        ["m_angEyeAngles[0]"] = PropertyValue.FromFloat(snapshot.EyePitch),
                        ["m_angEyeAngles[1]"] = PropertyValue.FromFloat(snapshot.EyeYaw),
                    })),
            ]);
    }

    /// <summary>A demo whose one player moves only along Z and turns his eyes, a snapshot per entry (B876 review 5, B6).</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Each snapshot's tick, Z position and eye yaw.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    public static byte[] DemoOfARiseOverTicks(float intervalPerTick, params (int Tick, float Z, float EyeYaw)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select(snapshot => (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(snapshot.Z),
                        ["m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f),
                        ["m_angEyeAngles[1]"] = PropertyValue.FromFloat(snapshot.EyeYaw),
                    })),
            ]);
    }

    /// <summary>
    /// One player moving along X, each snapshot stating his `m_fEffects` (B891 round 21): `EF_NODRAW` is 0x020.
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="recorder">Whether he is the point-of-view recorder (slot 0); otherwise the local slot is 32.
    /// </param>
    /// <param name="snapshots">Each snapshot's tick, X position and effect flags.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    public static byte[] DemoOfEffectsOverTicks(
        float intervalPerTick, bool recorder, params (int Tick, float X, int Effects)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select(snapshot => (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(snapshot.X, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                        ["m_fEffects"] = PropertyValue.FromInt(snapshot.Effects),
                    })),
            ],
            playerSlot: recorder ? (byte)0 : SourceTvSlot);
    }

    /// <summary>A player who enters stating no team and states teams on later ticks (D217's first-stated table).</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Each snapshot's tick and the team it states, or null for none; the first enters.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfALateTeam(float intervalPerTick, params (int Tick, int? Team)[] snapshots) =>
        DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select((snapshot, index) =>
                {
                    Dictionary<string, PropertyValue> values = new()
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(index * 8f, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                    };

                    if (snapshot.Team is { } team)
                    {
                        values["m_iTeamNum"] = PropertyValue.FromInt(team);
                    }

                    return (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)values);
                }),
            ],
            teamOnEnter: false);

    /// <summary>
    /// A point-of-view recorder running in a straight line, entering facing one way and looking another (B442).
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="ticks">The ENTER's tick, and the last delta's.</param>
    /// <param name="enter">Where the ENTER puts them, and the eye yaw it carries in BOTH exclusive tables.</param>
    /// <param name="perTick">How far each later tick moves them.</param>
    /// <param name="eyeYaw">The eye yaw every later update carries, in the local table alone.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **The shape <c>movement-test-pov-cp_process</c> recorded for its recorder**: the tick-0 ENTER wrote
    /// <c>DT_TFLocalPlayerExclusive</c> and then <c>DT_TFNonLocalPlayerExclusive</c> with the same values,
    /// and each of the 2,033 eye-angle writes after it came through the local table alone. Entity 1, because
    /// the synthetic <c>svc_ServerInfo</c> names player slot 0 — the recorder.
    /// </remarks>
    public static byte[] DemoOfARecorder(
        float intervalPerTick,
        (int First, int Last) ticks,
        (float X, float Y, float EyeYaw) enter,
        (float X, float Y) perTick,
        float eyeYaw)
    {
        List<(int Tick, IReadOnlyDictionary<string, PropertyValue> Values)> snapshots = [];

        for (int tick = ticks.First; tick <= ticks.Last; tick++)
        {
            int moved = tick - ticks.First;

            Dictionary<string, PropertyValue> values = ExclusiveValues(
                LocalExclusive.Table,
                enter.X + (perTick.X * moved),
                enter.Y + (perTick.Y * moved),
                moved == 0 ? enter.EyeYaw : eyeYaw);

            if (moved == 0)
            {
                // The local table and THEN the non-local one, as the flattened order sends them.
                foreach ((string key, PropertyValue value) in
                    ExclusiveValues(NonLocalExclusive.Table, enter.X, enter.Y, enter.EyeYaw))
                {
                    values[key] = value;
                }
            }

            snapshots.Add((tick, values));
        }

        return DemoOfSnapshots(Schema(OriginTable.Both), intervalPerTick, snapshots);
    }

    /// <summary>
    /// A recorder (entity 1) and a bystander (entity 2), both running four units a tick along X from tick 100 to
    /// <c>lastTick</c>, eye yaw zero — the recorder's networked <c>m_vecVelocity</c> saying (0, 300, 0) all the while (B56).
    /// </summary>
    /// <remarks>
    /// **The velocity disagrees with the motion on purpose**: a body animated from differenced positions runs along X
    /// at 267 units a second, one animated from <c>GetAbsVelocity()</c> runs along Y at 300, so the two routes cannot
    /// pass the same assertion.
    /// </remarks>
    /// <param name="viewed">
    /// Give every packet a <c>democmdinfo_t</c> at the recorder's own origin, eye height up, so a demo player hands him a
    /// viewpoint; false leaves the default, which hands none.
    /// </param>
    /// <param name="localYawPerTick">
    /// How far the recorded LOCAL view yaw (<c>democmdinfo_t.localViewAngles</c>, his <c>pl.v_angle</c>) turns each tick
    /// from zero at tick 100, when <paramref name="viewed"/>. Zero holds it still, as before.
    /// </param>
    /// <param name="lastTick">The last snapshot's tick; 110 as before, later for a demo a seek's skip frames cross (B876).</param>
    /// <param name="recorderVelocityY">The recorder's networked <c>m_vecVelocity[1]</c>; 300 as before.</param>
    /// <param name="recorderTickBaseLead">
    /// Network the recorder's <c>m_nTickBase</c> (c_baseplayer.cpp:403) as each snapshot's tick plus this; null sends none,
    /// as before (B949).
    /// </param>
    /// <param name="animated">
    /// Send what his anim state runs on: `m_bClientSideAnimation` 1, a class (soldier) and each packet's `net_Tick`.
    /// </param>
    /// <exception cref="ArgumentException">A turn is asked for without a view to carry it (B611).</exception>
    public static byte[] DemoOfARecorderAndABystander(
        bool viewed = false, float localYawPerTick = 0f, int lastTick = 110, float recorderVelocityY = 300f, int? recorderTickBaseLead = null, bool animated = false)
    {
        if (!viewed && localYawPerTick != 0f)
        {
            throw new ArgumentException("the local yaw rides on democmdinfo_t, which only a viewed demo carries", nameof(localYawPerTick));
        }

        DemoSchema baseline = Schema(OriginTable.NonLocal);
        SendProperty[] playerClass = animated ? [Table("m_PlayerClass", "DT_TFPlayerClassShared")] : [];
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name == "DT_BasePlayer"
                ? table with
                {
                    Properties =
                    [
                        .. table.Properties,
                        Table("localdata", "DT_LocalPlayerExclusive"),
                        .. playerClass,
                    ],
                }
                : table);
        }

        if (animated)
        {
            tables.Add(new SendTable("DT_TFPlayerClassShared", NeedsDecoder: true, [UnsignedInt("m_iClass", bits: 4)]));
        }

        List<SendProperty> exclusive = [NoScaleFloat("m_vecVelocity[0]"), NoScaleFloat("m_vecVelocity[1]"), NoScaleFloat("m_vecVelocity[2]")];
        if (recorderTickBaseLead is not null)
        {
            exclusive.Add(Int("m_nTickBase", bits: 32));
        }

        tables.Add(new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true, exclusive));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            // A viewed demo is a point-of-view recording; under is_hltv nothing draws its view (B775).
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(0.015f, sourceTv: !viewed)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int tick = 100; tick <= lastTick; tick++)
        {
            bool enter = tick == 100;
            List<DecodedEntity> players = [];

            foreach (int entity in new[] { 1, 2 })
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(tick * 4f, entity * 100f),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                    ["m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f),
                    ["m_angEyeAngles[1]"] = PropertyValue.FromFloat(0f),
                };

                if (enter)
                {
                    values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                    values["m_lifeState"] = PropertyValue.FromInt(0);

                    if (entity == 1)
                    {
                        values["m_vecVelocity[0]"] = PropertyValue.FromFloat(0f);
                        values["m_vecVelocity[1]"] = PropertyValue.FromFloat(recorderVelocityY);
                        values["m_vecVelocity[2]"] = PropertyValue.FromFloat(0f);
                    }
                }

                if (enter && animated)
                {
                    values["m_bClientSideAnimation"] = PropertyValue.FromInt(1);
                    values["m_iClass"] = PropertyValue.FromInt(3);
                }

                if (entity == 1 && recorderTickBaseLead is { } lead)
                {
                    values["m_nTickBase"] = PropertyValue.FromInt(tick + lead);
                }

                players.Add(Entity(decoder, PlayerClassId, entity, values) with
                {
                    UpdateType = enter ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            byte[] body = decoder.EncodeEntities(players, [], isDelta: !enter, 0, out int bits);

            PacketEntitiesMessage snapshot = new(
                MaxEntries: 64,
                IsDelta: !enter,
                DeltaFromTick: enter ? null : tick - 1,
                BaselineIndex: false,
                UpdatedEntries: players.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body);
            DemoCommand packet = animated
                ? SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, new NetTickMessage(tick, 0, 0), snapshot)
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, snapshot);

            commands.Add(viewed
                ? packet with { Prologue = ViewPrologue((tick * 4f, 100f, 64f), (tick - 100) * localYawPerTick) }
                : packet);
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// A point-of-view recorder (entity 1) standing at <paramref name="x"/> facing +X, who dies at <paramref name="deathTick"/>
    /// and watches his death cam from then to <paramref name="lastTick"/>: `m_lifeState` 2, `m_iObserverMode`
    /// `OBS_MODE_DEATHCAM`, `m_flDeathTime` the death's (B876 fix 8d item 3). Every packet carries his recorded view at his eye,
    /// local yaw zero. No corpse entity: what the death cam aims at is the test's to give (`SpectatorView.RagdollOf`).
    /// </summary>
    /// <param name="x">Where he stands along X.</param>
    /// <param name="deathTick">The tick he dies.</param>
    /// <param name="lastTick">The last packet's tick; the first is 1.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfADeathCam(float x, int deathTick, int lastTick)
    {
        const float Interval = 0.015f;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name == "DT_BasePlayer"
                ? table with
                {
                    Properties =
                    [
                        .. table.Properties,
                        Table("localdata", "DT_LocalPlayerExclusive"),
                        UnsignedInt("m_iObserverMode", bits: 3),
                    ],
                }
                : table);
        }

        tables.Add(new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true, [NoScaleFloat("m_flDeathTime")]));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(Interval, sourceTv: false)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int tick = 1; tick <= lastTick; tick++)
        {
            bool enter = tick == 1;
            Dictionary<string, PropertyValue> values = [];

            if (enter)
            {
                values["m_vecOrigin"] = PropertyValue.FromVectorXY(x, 0f);
                values["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f);
                values["m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f);
                values["m_angEyeAngles[1]"] = PropertyValue.FromFloat(0f);
                values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                values["m_lifeState"] = PropertyValue.FromInt(0);
            }

            if (tick == deathTick)
            {
                values["m_lifeState"] = PropertyValue.FromInt(2);
                values["m_iObserverMode"] = PropertyValue.FromInt(ObserverModes.DeathCam);
                values["m_flDeathTime"] = PropertyValue.FromFloat(deathTick * Interval);
            }

            EntityUpdateType update = enter ? EntityUpdateType.Enter : EntityUpdateType.Delta;
            DecodedEntity[] updated = values.Count == 0 ? [] : [Entity(decoder, PlayerClassId, 1, values) with { UpdateType = update }];
            byte[] body = decoder.EncodeEntities(updated, [], isDelta: !enter, 0, out int bits);

            commands.Add(
                SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    tick,
                    new PacketEntitiesMessage(
                        MaxEntries: 64,
                        IsDelta: !enter,
                        DeltaFromTick: enter ? null : tick - 1,
                        BaselineIndex: false,
                        UpdatedEntries: updated.Length,
                        LengthBits: bits,
                        UpdateBaseline: false,
                        Body: body)) with
                {
                    Prologue = ViewPrologue((x, 0f, 64f)),
                });
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// What a recorder's eyes hang off (B1106): from tick 1 a packet a tick with his `m_vecViewOffset[2]`, `m_Local.m_vecPunchAngle`,
    /// height and observer mode as given, his recorded view at (100, 200) with a local yaw of 20, and what messages a tick has.
    /// </summary>
    /// <param name="lastTick">The last packet's tick.</param>
    /// <param name="sourceTv">Whether the same is a SourceTV recording.</param>
    /// <param name="at">Each tick's state.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="at"/> is null.</exception>
    public static byte[] DemoOfRecorderEyes(int lastTick, bool sourceTv, Func<int, RecorderEyesTick> at)
    {
        const int WorldClassId = PlayerClassId + 1;
        ArgumentNullException.ThrowIfNull(at);
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(static table => table.Name switch
                {
                    "DT_BasePlayer" => table with
                    {
                        Properties = [.. table.Properties, Table("localdata", "DT_LocalPlayerExclusive"), UnsignedInt("m_iObserverMode", bits: 3)],
                    },
                    "DT_BaseEntity" => table with
                    {
                        Properties = [.. table.Properties, UnsignedInt("m_flSimulationTime", bits: 8), UnsignedInt("movetype", bits: 4)],
                    },
                    _ => table,
                }),
                new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true,
                [
                    Table("m_Local", "DT_Local"), NoScaleFloat("m_vecViewOffset[2]"), UnsignedInt("m_hGroundEntity", bits: 21),
                ]),
                new SendTable("DT_Local", NeedsDecoder: true, [NoScaleVector("m_vecPunchAngle")]),
            ],
            [.. baseline.ServerClasses, new ServerClass(WorldClassId, "CWorld", "DT_BaseEntity")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(0.015f, playerSlot: 0, sourceTv: sourceTv)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int tick = 1; tick <= lastTick; tick++)
        {
            bool enter = tick == 1;
            RecorderEyesTick now = at(tick);
            Dictionary<string, PropertyValue> values = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(100f, 200f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(now.Z),
                ["m_vecViewOffset[2]"] = PropertyValue.FromFloat(now.ViewOffset),
                ["m_vecPunchAngle"] = PropertyValue.FromVector(now.Punch.Pitch, now.Punch.Yaw, now.Punch.Roll),
                ["m_iObserverMode"] = PropertyValue.FromInt(now.ObserverMode),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["movetype"] = PropertyValue.FromInt(now.MoveType),

                // He simulated this tick, which is what latches an entity that has not moved.
                ["m_flSimulationTime"] = PropertyValue.FromInt((tick - EntityState.NetworkBase(tick, 1)) & 0xff),
            };
            DecodedEntity him = Entity(decoder, PlayerClassId, 1, values) with { UpdateType = enter ? EntityUpdateType.Enter : EntityUpdateType.Delta };

            // The world's handle is 0, its serial being 0 here; another entity to stand on the fixture has only in himself.
            values["m_hGroundEntity"] = PropertyValue.FromInt(now.Ground switch { 0 => 0, 1 => 1 | (him.SerialNumber << 11), _ => (1 << 21) - 1 });
            him = Entity(decoder, PlayerClassId, 1, values) with { UpdateType = him.UpdateType };
            DecodedEntity[] updated = enter
                ? [Entity(decoder, WorldClassId, 0, new() { ["movetype"] = PropertyValue.FromInt(0) }), him]
                : [him];
            byte[] body = decoder.EncodeEntities(updated, [], isDelta: !enter, 0, out int bits);
            PacketEntitiesMessage entities = new(
                MaxEntries: 64, IsDelta: !enter, DeltaFromTick: enter ? null : tick - 1, BaselineIndex: false, UpdatedEntries: updated.Length, LengthBits: bits,
                UpdateBaseline: false, Body: body);
            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, tick, [new NetTickMessage(tick, 0, 0), .. now.Messages ?? [], entities]) with
            {
                Prologue = ViewPrologue((100f, 200f, now.Z), localYaw: 20f),
            });
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>A tick of <see cref="DemoOfRecorderEyes"/>.</summary>
    /// <param name="ViewOffset">`m_vecViewOffset[2]`.</param>
    /// <param name="Punch">`m_vecPunchAngle`.</param>
    /// <param name="Z">How high he stands.</param>
    /// <param name="ObserverMode">`m_iObserverMode`.</param>
    /// <param name="Messages">What else the packet carries, before its entities.</param>
    /// <param name="Ground">Whom `m_hGroundEntity` names: 0 the world, 1 himself, who is all there is besides; null for no one.</param>
    /// <param name="MoveType">His own `movetype`, and so his ground's where he stands on himself.</param>
    public readonly record struct RecorderEyesTick(
        float ViewOffset, (float Pitch, float Yaw, float Roll) Punch = default, float Z = 0f, int ObserverMode = 0,
        IReadOnlyList<INetMessage>? Messages = null, int? Ground = null, int MoveType = 0);

    /// <summary>A `Shake` user message that starts one (`view_effects.cpp:147-157`).</summary>
    /// <param name="amplitude">How far, in units.</param>
    /// <param name="frequency">How often, a second.</param>
    /// <param name="duration">How long, in seconds.</param>
    /// <returns>The message.</returns>
    public static UserMessage ShakeStart(float amplitude, float frequency, float duration)
    {
        byte[] body = [0, .. BitConverter.GetBytes(amplitude), .. BitConverter.GetBytes(frequency), .. BitConverter.GetBytes(duration)];
        return new UserMessage(10, "Shake", body.Length * 8, Body: body);
    }

    /// <summary>A packet prologue whose <c>democmdinfo_t</c> is a view at an origin, angles derived from it.</summary>
    /// <remarks>
    /// Flags zero, so the ORIGINAL copy is the live one rather than the resampled; see <see cref="DemoWithRecordedViews"/>.
    /// The local view angles follow at offset 28 (pitch, yaw, roll); only the yaw is ever set.
    /// </remarks>
    internal static byte[] ViewPrologue((float X, float Y, float Z) origin, float localYaw = 0f)
    {
        byte[] prologue = new byte[PrologueBytes];

        BitConverter.GetBytes(origin.X).CopyTo(prologue, 4);
        BitConverter.GetBytes(origin.Y).CopyTo(prologue, 8);
        BitConverter.GetBytes(origin.Z).CopyTo(prologue, 12);
        BitConverter.GetBytes(origin.X / 10f).CopyTo(prologue, 16);
        BitConverter.GetBytes(origin.Y / 10f).CopyTo(prologue, 20);
        BitConverter.GetBytes(localYaw).CopyTo(prologue, 32);

        return prologue;
    }

    /// <summary>One exclusive table's position and eye angles, keyed by table so two tables can travel together.</summary>
    private static Dictionary<string, PropertyValue> ExclusiveValues(string table, float x, float y, float eyeYaw) => new()
    {
        [$"{table}.m_vecOrigin"] = PropertyValue.FromVectorXY(x, y),
        [$"{table}.m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
        [$"{table}.m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f),
        [$"{table}.m_angEyeAngles[1]"] = PropertyValue.FromFloat(eyeYaw),
    };

    /// <summary>The SourceTV client's slot in a single-subject recording: no entity this writer sends (B860).</summary>
    private const byte SourceTvSlot = 32;

    /// <summary>Entity 1 over several snapshots: the first an ENTER, the rest deltas carrying only what they name.</summary>
    /// <remarks>
    /// Team and life state ride on the entering update and are retained, which is the delta behaviour a
    /// viewer depends on.
    /// </remarks>
    private static byte[] DemoOfSnapshots(
        DemoSchema schema,
        float intervalPerTick,
        List<(int Tick, IReadOnlyDictionary<string, PropertyValue> Values)> snapshots,
        bool teamOnEnter = true,
        IReadOnlyList<INetMessage[]>? preludes = null,
        byte playerSlot = SourceTvSlot,
        ushort protocol = SyntheticDemo.DefaultProtocol)
    {
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            // **A SourceTV recording's local player is the SourceTV client, not the one it films** (B860): the client
            // predicts its local player (`C_BasePlayer::ShouldPredict`), so a subject in that slot would be drawn as the
            // engine draws a predicted player. Slot 32 is where the SourceTV client sits on a full server.
            SyntheticDemo.Packet(
                protocol, 0, ServerInfo(intervalPerTick, playerSlot: playerSlot) with { NetworkProtocol = protocol }),
            SyntheticDemo.DataTables(schema, protocol),
        ];

        for (int index = 0; index < snapshots.Count; index++)
        {
            (int tick, IReadOnlyDictionary<string, PropertyValue> stated) = snapshots[index];

            Dictionary<string, PropertyValue> values = new(stated);

            if (index == 0)
            {
                if (teamOnEnter)
                {
                    values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                }

                values["m_lifeState"] = PropertyValue.FromInt(0);
            }

            DecodedEntity player = Entity(decoder, PlayerClassId, 1, values) with
            {
                UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            };

            // A later snapshot stating nothing leaves the player out of its packet (B876 review 6, R5).
            DecodedEntity[] updated = index > 0 && stated.Count == 0 ? [] : [player];
            byte[] body = decoder.EncodeEntities(
                updated, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                protocol,
                tick,
                [
                    .. preludes?[index] ?? [new NetTickMessage(tick, 0, 0)],
                    new PacketEntitiesMessage(
                        MaxEntries: 64,
                        IsDelta: index > 0,
                        DeltaFromTick: index > 0 ? snapshots[index - 1].Tick : null,
                        BaselineIndex: false,
                        UpdatedEntries: updated.Length,
                        LengthBits: bits,
                        UpdateBaseline: false,
                        Body: body),
                ]));
        }

        return SyntheticDemo.From(protocol, [.. commands]);
    }

    /// <summary>
    /// One player moving along X, each packet carrying its server's <c>net_Tick</c> and, where given, a
    /// <c>svc_SetPause</c> (B880 review 12c, item 2): a server pause written as SourceTV writes one.
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Demo tick, the server's tick, the player's X, and the pause message's <c>m_bPaused</c>, or
    /// null for none.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    public static byte[] DemoOfAServerPause(
        float intervalPerTick, params (int Tick, int ServerTick, float X, bool? Paused)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select(snapshot => (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)
                    new Dictionary<string, PropertyValue>
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(snapshot.X, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                    })),
            ],
            preludes:
            [
                .. snapshots.Select(snapshot => snapshot.Paused is { } paused
                    ? new INetMessage[] { new NetTickMessage(snapshot.ServerTick, 0, 0), new SetPauseMessage(paused) }
                    : [new NetTickMessage(snapshot.ServerTick, 0, 0)]),
            ]);
    }

    /// <summary>
    /// <see cref="DemoOfAServerPause"/> with the player's eye yaw stated in every packet (B876 review 5, B2): what a pause
    /// leaves of `m_angEyeAngles`, an interpolated member `MoveToLastReceivedPosition` does not move.
    /// </summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Demo tick, the server's tick, the player's X (NaN leaves him out of that packet) and eye
    /// yaw, and the pause message's <c>m_bPaused</c>, or null for none.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="snapshots"/> is null.</exception>
    public static byte[] DemoOfAServerPauseWithEyes(
        float intervalPerTick, params (int Tick, int ServerTick, float X, float EyeYaw, bool? Paused)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        return DemoOfSnapshots(
            Schema(),
            intervalPerTick,
            [
                .. snapshots.Select(snapshot => (snapshot.Tick, (IReadOnlyDictionary<string, PropertyValue>)(float.IsNaN(snapshot.X)
                    ? new Dictionary<string, PropertyValue>()
                    : new Dictionary<string, PropertyValue>
                    {
                        ["m_vecOrigin"] = PropertyValue.FromVectorXY(snapshot.X, 0f),
                        ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                        ["m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f),
                        ["m_angEyeAngles[1]"] = PropertyValue.FromFloat(snapshot.EyeYaw),
                    }))),
            ],
            preludes:
            [
                .. snapshots.Select(snapshot => snapshot.Paused is { } paused
                    ? new INetMessage[] { new NetTickMessage(snapshot.ServerTick, 0, 0), new SetPauseMessage(paused) }
                    : [new NetTickMessage(snapshot.ServerTick, 0, 0)]),
            ]);
    }

    /// <summary>Several players moving across several snapshots, each with a life state.</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="states">
    /// One entry per snapshot: the tick, and each player's slot, X position and <c>m_lifeState</c>.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="states"/> is null.</exception>
    /// <remarks>
    /// **<see cref="DemoOverTicks(float, string?, ValueTuple{int, float, float}[])"/> moves one player and fixes their life state at alive**, which
    /// is the right shape for testing movement and the wrong one for testing anything that
    /// branches on being dead: with a single subject, "held the position" and "interpolated
    /// nothing at all" are the same observation.
    ///
    /// This carries a bystander, so a behaviour that applies to one player can be distinguished
    /// from one that applies to the frame.
    /// </remarks>
    public static byte[] DemoOfPlayersOverTicks(
        float intervalPerTick,
        params (int Tick, (int EntityIndex, float X, int LifeState)[] Players)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        DemoSchema schema = Schema();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 0, ServerInfo(intervalPerTick)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < states.Length; index++)
        {
            (int tick, (int EntityIndex, float X, int LifeState)[] players) = states[index];

            List<DecodedEntity> entities = [];

            // Ascending, because entity indices are delta-coded and the encoder writes the gap to
            // the next slot rather than the slot itself.
            foreach ((int entityIndex, float x, int lifeState) in players.OrderBy(player => player.EntityIndex))
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(x, 0f),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),

                    // Sent on every snapshot rather than only the first, because a life state that
                    // changes mid-demo is the case this fixture exists for and retaining an
                    // entering value would make that unexpressible.
                    ["m_lifeState"] = PropertyValue.FromInt(lifeState),
                };

                if (index == 0)
                {
                    values["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red);
                }

                entities.Add(Entity(decoder, PlayerClassId, entityIndex, values) with
                {
                    SerialNumber = entityIndex,
                    UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            byte[] body = decoder.EncodeEntities(
                entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new NetTickMessage(tick, 0, 0),
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? states[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>One player slot over ticks, its occupant named by a serial: a serial change re-creates the slot.</summary>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Each snapshot's tick, X position and occupant serial, in slot 1.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **A reused slot** (B548's `TrackFor(entity, tick)`): the edict is recycled, so the slot holds two tracks and
    /// "the track for slot 1" names neither until a tick is given.
    /// </remarks>
    public static byte[] DemoOfAReusedSlot(float intervalPerTick, params (int Tick, float X, int Serial)[] snapshots) =>
        DemoOfAReusedSlot(intervalPerTick, eyeYawOfSerial: null, snapshots);

    /// <inheritdoc cref="DemoOfAReusedSlot(float, ValueTuple{int, float, int}[])"/>
    /// <param name="intervalPerTick">Seconds per tick, as <c>svc_ServerInfo</c> declares it.</param>
    /// <param name="snapshots">Each snapshot's tick, X position and occupant serial, in slot 1.</param>
    /// <param name="eyeYawOfSerial">Each occupant's eye yaw, sent in every snapshot, by serial; null sends none.</param>
    public static byte[] DemoOfAReusedSlot(
        float intervalPerTick, Func<int, float>? eyeYawOfSerial, params (int Tick, float X, int Serial)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            // The SourceTV client's slot, so neither occupant of slot 1 is the predicted local player (B860).
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(intervalPerTick, playerSlot: SourceTvSlot)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < snapshots.Length; index++)
        {
            (int tick, float x, int serial) = snapshots[index];
            bool enters = index == 0 || snapshots[index - 1].Serial != serial;

            Dictionary<string, PropertyValue> values = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(x, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_iTeamNum"] = PropertyValue.FromInt(SceneTeams.Red),
            };

            if (eyeYawOfSerial is not null)
            {
                values["m_angEyeAngles[0]"] = PropertyValue.FromFloat(0f);
                values["m_angEyeAngles[1]"] = PropertyValue.FromFloat(eyeYawOfSerial(serial));
            }

            DecodedEntity player = Entity(decoder, PlayerClassId, 1, values) with
            {
                SerialNumber = serial,
                UpdateType = enters ? EntityUpdateType.Enter : EntityUpdateType.Delta,
            };

            byte[] body = decoder.EncodeEntities([player], [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? snapshots[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// Several players each carrying `m_audio.soundscapeIndex` in `DT_Local`, sent once on entry and held, over ticks.
    /// </summary>
    /// <param name="ticks">The ticks of the snapshots; the first enters everyone.</param>
    /// <param name="players">Each player's entity index and soundscape index.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **The SourceTV shape D217 found**: more than one entity carries `m_audio`, so the demo's sampler meets a
    /// different soundscape at every entity it walks within a single tick.
    /// </remarks>
    public static byte[] DemoOfSoundscapes(int[] ticks, params (int EntityIndex, int Soundscape)[] players) =>
        DemoOfSoundscapes(ticks, recorderSlot: 0, players);

    /// <inheritdoc cref="DemoOfSoundscapes(int[], ValueTuple{int, int}[])"/>
    /// <param name="ticks">The ticks of the snapshots; the first enters everyone.</param>
    /// <param name="recorderSlot">The recording's slot: the local player is this plus one.</param>
    /// <param name="players">Each player's entity index and soundscape index.</param>
    public static byte[] DemoOfSoundscapes(int[] ticks, byte recorderSlot, params (int EntityIndex, int Soundscape)[] players)
    {
        ArgumentNullException.ThrowIfNull(players);
        return LocalData(ticks, null, recorderSlot, [.. players.Select(player => (player.EntityIndex, player.Soundscape, 0))]);
    }

    /// <summary>A recorder (entity 1) whose soundscape and observer mode change as given, one packet a tick from 1.</summary>
    /// <param name="ticks">
    /// What he carries at each tick: `m_audio.soundscapeIndex`, null to send no `m_audio`; `m_audio.entIndex`; and
    /// `m_iObserverMode`, -1 for him made again (another serial in his slot) and alive.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfSoundMixers(params (int? Soundscape, int Setter, int ObserverMode)[] ticks)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        DemoSchema schema = new(
            [
                .. baseline.Tables.Select(table => table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Table("localdata", "DT_Local"), UnsignedInt("m_iObserverMode", bits: 3)] }
                    : table),
                new SendTable("DT_Local", NeedsDecoder: true, [Int("m_audio.soundscapeIndex", bits: 17), Int("m_audio.entIndex", bits: 17)]),
            ],
            baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(playerSlot: 0)),
            SyntheticDemo.DataTables(schema),
        ];

        int serial = 0;

        for (int index = 0; index < ticks.Length; index++)
        {
            Dictionary<string, PropertyValue> values = new()
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(index, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_iObserverMode"] = PropertyValue.FromInt(Math.Max(0, ticks[index].ObserverMode)),
            };

            if (ticks[index].Soundscape is { } soundscape)
            {
                values["m_audio.soundscapeIndex"] = PropertyValue.FromInt(soundscape);
                values["m_audio.entIndex"] = PropertyValue.FromInt(ticks[index].Setter);
            }

            bool made = index == 0 || ticks[index].ObserverMode < 0;
            serial += made ? 1 : 0;

            byte[] body = decoder.EncodeEntities(
                [
                    Entity(decoder, PlayerClassId, 1, values) with
                    {
                        SerialNumber = serial,
                        UpdateType = made ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                    },
                ],
                [],
                isDelta: index > 0,
                0,
                out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                index + 1,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? index : null,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// Several players each carrying `DT_Local`'s `m_audio.soundscapeIndex` and `m_iHideHUD`, sent on entry and held over
    /// ticks; optionally every `m_iHideHUD` changes on the last tick.
    /// </summary>
    /// <param name="ticks">The ticks of the snapshots; the first enters everyone.</param>
    /// <param name="hideHudAtLast">The `m_iHideHUD` everyone sends on the last tick, or null to send nothing new.</param>
    /// <param name="players">Each player's entity index, soundscape index and `m_iHideHUD`.</param>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoOfLocalData(
        int[] ticks, int? hideHudAtLast, params (int EntityIndex, int Soundscape, int HideHud)[] players) =>
        LocalData(ticks, hideHudAtLast, recorderSlot: 0, players);

    private static byte[] LocalData(
        int[] ticks, int? hideHudAtLast, byte recorderSlot, (int EntityIndex, int Soundscape, int HideHud)[] players)
    {
        ArgumentNullException.ThrowIfNull(ticks);
        ArgumentNullException.ThrowIfNull(players);

        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Table("localdata", "DT_Local")] }
                    : table);
        }

        tables.Add(new SendTable("DT_Local", NeedsDecoder: true, [Int("m_audio.soundscapeIndex", bits: 17), Int("m_iHideHUD", bits: 14)]));
        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(playerSlot: recorderSlot)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < ticks.Length; index++)
        {
            List<DecodedEntity> entities = [];

            foreach ((int entityIndex, int soundscape, int hideHud) in players.OrderBy(player => player.EntityIndex))
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(index, 0f),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                };

                if (index == 0)
                {
                    values["m_lifeState"] = PropertyValue.FromInt(0);
                    values["m_audio.soundscapeIndex"] = PropertyValue.FromInt(soundscape);
                    values["m_iHideHUD"] = PropertyValue.FromInt(hideHud);
                }
                else if (index == ticks.Length - 1 && hideHudAtLast is { } changed)
                {
                    values["m_iHideHUD"] = PropertyValue.FromInt(changed);
                }

                entities.Add(Entity(decoder, PlayerClassId, entityIndex, values) with
                {
                    SerialNumber = entityIndex,
                    UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                ticks[index],
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? ticks[index - 1] : null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// Two players whose soundscapes contend within every tick, and two <c>CSceneEntity</c> slots (40 and 41) starting
    /// and stopping scenes over the ticks given (D217's resume test).
    /// </summary>
    /// <param name="snapshots">
    /// Each packet's tick (two packets may share one), the scene string index each scene slot plays then or null for
    /// stopped, and the local player's (entity 1's) soundscape; the second player's is always 3.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **What it is for**: the demo's choreography list has a run's stop written into it when the scene ends —
    /// at whatever index that run sits — and the soundscape sampler drops its last sample when another arrives in the
    /// same tick, including from a second packet on that tick. Those are the rewrites a resumed build must not inherit
    /// from a run that went on.
    /// </remarks>
    public static byte[] DemoOfScenes(params (int Tick, int? First, int? Second, int Soundscape)[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        const int SceneClassId = 1;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(
                table.Name == "DT_BasePlayer"
                    ? table with { Properties = [.. table.Properties, Table("localdata", "DT_Local")] }
                    : table);
        }

        tables.Add(new SendTable("DT_Local", NeedsDecoder: true, [Int("m_audio.soundscapeIndex", bits: 17)]));
        tables.Add(new SendTable("DT_SceneEntity", NeedsDecoder: true,
            [Int("m_nSceneStringIndex", bits: 12), Int("m_bIsPlayingBack", bits: 1)]));

        DemoSchema schema = new(tables, [.. baseline.ServerClasses, new ServerClass(SceneClassId, "CSceneEntity", "DT_SceneEntity")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < snapshots.Length; index++)
        {
            (int tick, int? first, int? second, int heard) = snapshots[index];
            List<DecodedEntity> entities = [];

            // Entity 1 is the local player (slot 0), whose soundscape is the one heard (B544); entity 2 holds 3 throughout.
            foreach ((int entityIndex, int soundscape) in new[] { (1, heard), (2, 3) })
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(index, entityIndex),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                };

                if (index == 0)
                {
                    values["m_lifeState"] = PropertyValue.FromInt(0);
                }

                if (index == 0 || soundscape != (entityIndex == 2 ? 3 : snapshots[index - 1].Soundscape))
                {
                    values["m_audio.soundscapeIndex"] = PropertyValue.FromInt(soundscape);
                }

                entities.Add(Entity(decoder, PlayerClassId, entityIndex, values) with
                {
                    SerialNumber = entityIndex,
                    UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            foreach ((int entityIndex, int? scene) in new[] { (40, first), (41, second) })
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_nSceneStringIndex"] = PropertyValue.FromInt(scene ?? 0),
                    ["m_bIsPlayingBack"] = PropertyValue.FromInt(scene is null ? 0 : 1),
                };

                entities.Add(Entity(decoder, SceneClassId, entityIndex, values) with
                {
                    SerialNumber = entityIndex,
                    UpdateType = index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                });
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? snapshots[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>Class id of the ordinary prop entity, when the schema declares one.</summary>
    public const int PropClassId = 2;

    /// <summary>
    /// A demo whose one non-player entity changes its effects flags from tick to tick.
    /// </summary>
    /// <param name="intervalPerTick">The server's tick interval.</param>
    /// <param name="states">One entry per snapshot: the tick, and the effects value on it — null for an update that does not
    /// carry <c>m_fEffects</c> at all.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="states"/> is null.</exception>
    /// <remarks>
    /// **A prop rather than a player, because the two land in different lists.** A player goes to
    /// <c>PlayerTracks</c> and everything else to <c>Props</c>, so a fixture that used a
    /// <c>CTFPlayer</c> here would leave <c>PropsAt</c> empty and the test would assert nothing.
    ///
    /// The entity carries a model index, which is what earns it a track: a prop with no model is
    /// nothing a viewer can draw.
    /// </remarks>
    public static byte[] DemoOfEffects(
        float intervalPerTick, params (int Tick, int? Effects)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        return DemoOfEffectUpdates(
            intervalPerTick,
            [.. states.Select((state, index) => (state.Tick, state.Effects, index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta))]);
    }

    /// <summary>The same, each snapshot's update type chosen: a Leave and a later Enter is a PVS exit and re-entry.</summary>
    /// <param name="intervalPerTick">The server's tick interval.</param>
    /// <param name="states">The tick, the effects value or null for none, and the update type; the first must be an Enter.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="states"/> is null.</exception>
    public static byte[] DemoOfEffectUpdates(
        float intervalPerTick, params (int Tick, int? Effects, EntityUpdateType Update)[] states)
    {
        ArgumentNullException.ThrowIfNull(states);

        DemoSchema schema = SchemaWithProp();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        // **A prop earns a track by resolving its model index through the precache**, so without
        // this table the entity decodes correctly, gets no model, and never becomes a prop the
        // demo can report. Index 7 is what the entity below names.
        List<string> models = [.. Enumerable.Repeat(string.Empty, 7), "models/props_gameplay/resupply_locker.mdl"];

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(intervalPerTick),
                SyntheticDemo.StringTable("modelprecache", models, maxEntries: 1024)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < states.Length; index++)
        {
            (int tick, int? effects, EntityUpdateType update) = states[index];

            Dictionary<string, PropertyValue> values = update == EntityUpdateType.Leave
                ? []
                : new()
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(64f, 64f),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                };

            if (effects is { } sent)
            {
                values["m_fEffects"] = PropertyValue.FromInt(sent);
            }

            // Every entry names its model, as an Enter decoded over a baseline that carries it does.
            if (update == EntityUpdateType.Enter)
            {
                values["m_nModelIndex"] = PropertyValue.FromInt(7);
            }

            DecodedEntity prop = Entity(decoder, PropClassId, 3, values) with { UpdateType = update };

            byte[] body = decoder.EncodeEntities(
                [prop], [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: index > 0,
                    DeltaFromTick: index > 0 ? states[index - 1].Tick : null,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>A demo carrying a schema and <c>svc_TempEntities</c> effects that share a class.</summary>
    /// <param name="count">How many effects the message carries.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **A temp entity is a one-shot effect and never enters the entity table**, so it exercises a
    /// decode path a snapshot does not reach: no entity index, no serial number, and a class id
    /// that an effect may omit to repeat the previous one. Two effects rather than one for exactly
    /// that reason — the repeat is only expressible from the second onwards, and a decoder that
    /// treats each effect independently desynchronises there rather than at the first.
    ///
    /// The effects carry one property each, because "an effect with fields" and "an effect with
    /// none" render differently and both are worth having available.
    /// </remarks>
    public static byte[] DemoWithTempEntities(int count = 2)
    {
        DemoSchema schema = SchemaWithProp();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PropClassId);
        int effects = IndexOf(flat, "m_fEffects");

        DecodedTempEntity effect = new(
            ClassId: PropClassId,
            DelaySeconds: 0f,
            Properties: [new DecodedProperty(effects, flat[effects], PropertyValue.FromInt(3))]);

        byte[] body = decoder.EncodeTempEntities(
            [.. Enumerable.Repeat(effect, count)], reliable: false, lengthBits: 0);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                66,
                new TempEntitiesMessage(
                    Count: count, BodyBits: body.Length * 8, Body: body)));
    }

    /// <summary>A demo whose packets carry chosen recorded views in their prologues.</summary>
    /// <param name="views">One entry per packet: the tick, and the view origin to record.</param>
    /// <returns>A demo's bytes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="views"/> is null.</exception>
    /// <remarks>
    /// **The prologue is normally zeroed by <see cref="SyntheticDemo.Packet"/>**, which is right
    /// for every other fixture — the bytes are opaque to this project and writing them back as
    /// read is what makes a demo reproduce. Here they are the subject, so they are filled in.
    ///
    /// Angles are derived from the origin rather than passed separately, because no test so far
    /// needs to choose them independently and a parameter nothing varies is a parameter that gets
    /// passed wrongly. <c>democmdinfo_t</c>'s layout is int flags, then viewOrigin, viewAngles and
    /// localViewAngles, then a resampled copy of all three.
    /// </remarks>
    public static byte[] DemoWithRecordedViews(
        params (int Tick, (float X, float Y, float Z) Origin)[] views)
    {
        ArgumentNullException.ThrowIfNull(views);

        DemoSchema schema = Schema();
        List<DemoCommand> commands =
        [
            // A point-of-view recording: under is_hltv the engine never draws the recorded view (B775).
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo(sourceTv: false)),
            SyntheticDemo.DataTables(schema),
        ];

        foreach ((int tick, (float X, float Y, float Z) origin) in views)
        {
            // Pitch and yaw are scaled off the origin so two packets differ in both, which is what
            // catches a lookup that finds the right tick and reads the wrong field.
            commands.Add(
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick) with
                {
                    Prologue = ViewPrologue(origin),
                });
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>Bytes of <c>democmdinfo_t</c> and the sequence numbers before a packet's body.</summary>
    private const int PrologueBytes = 76 + 8;

    /// <summary>Class id of the viewmodel entity, when the schema declares one.</summary>
    public const int ViewmodelClassId = 3;

    /// <summary>Entity slot the viewmodel occupies.</summary>
    private const int ViewmodelEntityIndex = 8;

    /// <summary>Entity slot the off-hand viewmodel occupies, when the fixture carries one.</summary>
    /// <remarks>
    /// **After the main hand, deliberately.** The defect this fixture exists to catch is a lookup
    /// that keeps whichever viewmodel it saw last, so an off hand recorded FIRST would let the
    /// broken reader answer correctly by accident. See
    /// <c>docs/memory/fixtures-are-the-weak-point.md#real-data-hides-bugs-small-inputs-expose</c> — the condition has to be one
    /// where correct and broken disagree.
    /// </remarks>
    private const int OffHandEntityIndex = 9;

    /// <summary>Source's <c>SPROP_UNSIGNED</c>.</summary>
    private const int UnsignedFlag = 1 << 0;

    /// <summary>The later tick at which <c>offHandHiddenLater</c> flags the off hand.</summary>
    /// <remarks>
    /// **A second tick is what separates two designs that both pass on one.** Recording a hidden
    /// viewmodel as hidden and skipping it at record time are indistinguishable when the demo has
    /// only ever described it once. They differ the moment a watch is put away: skipping leaves the
    /// last recorded sample saying "visible", and the lookup keeps answering with it for ever.
    /// </remarks>
    internal const int HiddenTick = 132;

    /// <summary>A demo carrying a player and the weapon they see in their own hands.</summary>
    /// <param name="owner">
    /// The entity the viewmodel names as its owner, or <c>null</c> for the point-of-view shape
    /// where the demo names nobody.
    /// </param>
    /// <param name="offHandModelIndex">
    /// A second viewmodel in slot 1, or <c>null</c> for the one-viewmodel shape.
    /// </param>
    /// <param name="offHandOwner">Who owns that second one, defaulting to the first's owner.</param>
    /// <param name="secondUnowned">
    /// Make the second viewmodel a main hand naming NO owner, which is the SourceTV shape that
    /// broke the lookup: a demo carrying owned viewmodels and one whose owner did not decode.
    /// </param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>
    /// **Both shapes are real and the corpus has both.** A point-of-view recording carries exactly
    /// one viewmodel and never names an owner, because a client only ever receives its own; a
    /// modern SourceTV recording carries one per player and names each. A fixture offering only the
    /// second would let a lookup that requires an owner pass, and that lookup finds nothing on
    /// eight of the nine corpus demos.
    /// </remarks>
    /// <param name="offHandHidden">Flag the off hand <c>EF_NODRAW</c> from the first tick.</param>
    /// <param name="offHandHiddenLater">
    /// Describe the scene a second time at <see cref="HiddenTick"/> with the off hand flagged, which
    /// is a watch being put away.
    /// </param>
    /// <param name="offHandStowedLater">
    /// The same second tick, but with the off hand's MODEL cleared to index 0 rather than flagged.
    /// The other way a viewmodel leaves the screen, and a separate chance to get it wrong.
    /// </param>
    /// <param name="ownerFlips">Send the player's <c>m_bFlipViewModels</c> as 1 (B515).</param>
    /// <param name="parityOmittedLater">
    /// Restate the player and main hand whole at <see cref="HiddenTick"/>, the main hand without `m_nNewSequenceParity`.
    /// </param>
    /// <param name="playerSlot">Who records: 0 the player (entity 1), whose own view model the client predicts.</param>
    /// <param name="modelAloneLater">When given, a delta at <see cref="HiddenTick"/> sends the main hand this model index and nothing else.</param>
    public static byte[] DemoWithViewmodel(
        int? owner,
        int? offHandModelIndex = null,
        int? offHandOwner = null,
        bool secondUnowned = false,
        bool offHandHidden = false,
        bool offHandHiddenLater = false,
        bool offHandStowedLater = false,
        bool ownerFlips = false,
        bool parityOmittedLater = false,
        byte playerSlot = 0,
        int? modelAloneLater = null)
    {
        DemoSchema schema = SchemaWithViewmodel();
        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        Dictionary<string, PropertyValue> playerProperties = new()
        {
            ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
            ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
            ["m_lifeState"] = PropertyValue.FromInt(0),
        };

        // Sent only when set, as a delta-compressed false is never sent at all.
        if (ownerFlips)
        {
            playerProperties["m_bFlipViewModels"] = PropertyValue.FromInt(1);
        }

        DecodedEntity player = Entity(decoder, PlayerClassId, 1, playerProperties);

        List<DecodedEntity> entities =
        [
            player,
            Entity(
                decoder,
                ViewmodelClassId,
                ViewmodelEntityIndex,
                Viewmodel(modelIndex: 4, slot: 0, owner)),
        ];

        // The off hand, when the fixture is the two-viewmodel shape. TF2 gives it to the spy's
        // watch and to grenades — `CTFWeaponInvis::Spawn` calls `SetViewModelIndex( 1 )`.
        if (offHandModelIndex is { } offHand)
        {
            entities.Add(Entity(
                decoder,
                ViewmodelClassId,
                OffHandEntityIndex,
                Viewmodel(
                    offHand,
                    slot: secondUnowned ? 0 : 1,
                    secondUnowned ? null : offHandOwner ?? owner,
                    hidden: offHandHidden)));
        }

        byte[] body = decoder.EncodeEntities(
            [.. entities], [], isDelta: false, 0, out int bits);

        // **The same scene again with the watch put away**, sent whole rather than as a delta so
        // the fixture exercises the demo rather than the delta decoder.
        List<DemoCommand> later = [];

        if ((offHandHiddenLater || offHandStowedLater) && offHandModelIndex is { } present)
        {
            // Stowing clears the MODEL; hiding sets EF_NODRAW. Two different ways the engine takes
            // a viewmodel off screen, and a reader can get one right and the other wrong.
            int stowed = offHandStowedLater ? 0 : present;

            later.Add(SecondTick(decoder, owner, offHandOwner, stowed, hidden: offHandHiddenLater));
        }

        // **The main hand restated whole without its parity** (B880 review 3, Fable): a full packet re-enters the entity
        // with a rebuilt property bag (B877), so the demo's carry of the earlier record's parity is all that keeps it.
        if (parityOmittedLater)
        {
            Dictionary<string, PropertyValue> restated = Viewmodel(modelIndex: 4, slot: 0, owner);
            restated.Remove("m_nNewSequenceParity");

            List<DecodedEntity> again =
            [
                Entity(decoder, PlayerClassId, 1, playerProperties),
                Entity(decoder, ViewmodelClassId, ViewmodelEntityIndex, restated),
            ];

            byte[] againBody = decoder.EncodeEntities([.. again], [], isDelta: false, 0, out int againBits);

            later.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                HiddenTick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: again.Count,
                    LengthBits: againBits,
                    UpdateBaseline: false,
                    Body: againBody)));
        }

        // The next weapon's model and nothing else, as when its first animation has the last one's number (B1070).
        if (modelAloneLater is { } next)
        {
            DecodedEntity changed = Entity(
                decoder, ViewmodelClassId, ViewmodelEntityIndex, new Dictionary<string, PropertyValue> { ["m_nModelIndex"] = PropertyValue.FromInt(next) })
                with
            {
                UpdateType = EntityUpdateType.Delta,
            };
            byte[] changedBody = decoder.EncodeEntities([changed], [], isDelta: true, 0, out int changedBits);

            later.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                HiddenTick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: true,
                    DeltaFromTick: 66,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: changedBits,
                    UpdateBaseline: false,
                    Body: changedBody)));
        }

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(playerSlot: playerSlot, sourceTv: owner is not null),

                // The precache is what turns the model index into a path, and without it the
                // viewmodel decodes perfectly and resolves to nothing.
                SyntheticDemo.StringTable(
                    "modelprecache",
                    ["", "a.mdl", "b.mdl", "models/weapons/v_watch.mdl",
                     "models/weapons/v_scattergun.mdl"],
                    maxEntries: 1024)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                66,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)),
            .. later,
        ];

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>The same scene at <see cref="HiddenTick"/>, with the off hand flagged EF_NODRAW.</summary>
    /// <remarks>
    /// Whole rather than a delta, because what is under test is what the TIMELINE does with a
    /// viewmodel that stops being drawn — routing it through the delta decoder would put a second
    /// subject in an experiment that already has one.
    /// </remarks>
    private static DemoCommand SecondTick(
        EntityDecoder decoder, int? owner, int? offHandOwner, int offHandModelIndex, bool hidden)
    {
        List<DecodedEntity> entities =
        [
            Entity(
                decoder,
                PlayerClassId,
                1,
                new Dictionary<string, PropertyValue>
                {
                    ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                    ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                    ["m_lifeState"] = PropertyValue.FromInt(0),
                }),
            Entity(
                decoder,
                ViewmodelClassId,
                ViewmodelEntityIndex,
                Viewmodel(modelIndex: 4, slot: 0, owner)),
            Entity(
                decoder,
                ViewmodelClassId,
                OffHandEntityIndex,
                Viewmodel(offHandModelIndex, slot: 1, offHandOwner ?? owner, hidden)),
        ];

        byte[] body = decoder.EncodeEntities(
            [.. entities], [], isDelta: false, 0, out int bits);

        return SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            HiddenTick,
            new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: false,
                DeltaFromTick: null,
                BaselineIndex: false,
                UpdatedEntries: entities.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body));
    }

    /// <summary>One viewmodel's properties, as <c>DT_BaseViewModel</c> carries them.</summary>
    /// <param name="modelIndex">Index into <c>modelprecache</c>.</param>
    /// <param name="slot">0 for the weapon in hand, 1 for the off hand.</param>
    /// <param name="owner">
    /// The owning player, or <c>null</c> for the point-of-view shape where the demo names nobody.
    /// </param>
    /// <param name="hidden">
    /// Whether to set <c>EF_NODRAW</c>, as <c>CTFWeaponInvis::SetWeaponVisible</c> does on the
    /// watch's viewmodel when it is not deployed.
    /// </param>
    private static Dictionary<string, PropertyValue> Viewmodel(
        int modelIndex, int slot, int? owner, bool hidden = false)
    {
        Dictionary<string, PropertyValue> properties = new()
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(modelIndex),
            ["m_nSequence"] = PropertyValue.FromInt(7),
            ["m_flPlaybackRate"] = PropertyValue.FromFloat(1f),
            ["m_nViewModelIndex"] = PropertyValue.FromInt(slot),

            // A value no default reads as (B880 review 2): the counter `SendViewModelMatchingSequence` bumps.
            ["m_nNewSequenceParity"] = PropertyValue.FromInt(5),
            ["m_nSkin"] = PropertyValue.FromInt(6),

            // Always sent, hidden or not, because the engine sends the whole field and a fixture
            // that omitted it when clear would not distinguish "no flags" from "never said".
            ["m_fEffects"] = PropertyValue.FromInt(hidden ? 0x020 : 0),
        };

        // Absent rather than zero: an unset handle is how a POV demo says "mine", and zero would
        // be entity slot zero, which is the world.
        if (owner is { } entity)
        {
            properties["m_hOwner"] = PropertyValue.FromInt(entity);
        }

        return properties;
    }

    /// <summary>A schema that also declares a viewmodel class, with no base table.</summary>
    /// <remarks>
    /// **<c>DT_BaseViewModel</c> and nothing else, which is the point.** The real table is declared
    /// <c>BEGIN_NETWORK_TABLE_NOBASE</c>, so a viewmodel inherits no <c>DT_BaseEntity</c> — no
    /// origin, no angles, and an owner under <c>m_hOwner</c> rather than <c>m_hOwnerEntity</c>. A
    /// fixture that gave it a base table would let a reader looking in the wrong place pass.
    /// </remarks>
    private static DemoSchema SchemaWithViewmodel()
    {
        DemoSchema baseline = Schema();

        return new DemoSchema(
            [
                .. baseline.Tables,
                new SendTable("DT_BaseViewModel", NeedsDecoder: true,
                [
                    Int("m_nModelIndex", bits: 13),
                    Int("m_nSequence", bits: 8),
                    Float("m_flPlaybackRate", low: -4f, high: 12f, bits: 8),
                    Int("m_hOwner", bits: 21),

                    // One bit unsigned, as `VIEWMODEL_INDEX_BITS` declares it — signed would make
                    // slot 1 arrive as -1 and the fixture would agree with a reader that never
                    // matched it.
                    UnsignedInt("m_nViewModelIndex", bits: 1),

                    // `EF_PARITY_BITS`, three, as `baseviewmodel_shared.cpp` sends it.
                    UnsignedInt("m_nNewSequenceParity", bits: 3),
                    Int("m_nSkin", bits: 10),

                    // **Ten bits unsigned, and the reason this table needed correcting.** NOBASE
                    // means a viewmodel inherits no DT_BaseEntity, and this project read that as
                    // "so it has no m_fEffects" — but the table declares its own
                    // (`baseviewmodel_shared.cpp:565`), and EF_NODRAW on it is how the engine hides
                    // the spy's watch. A fixture without it would agree with the wrong reader.
                    UnsignedInt("m_fEffects", bits: 10),
                ]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(ViewmodelClassId, "CTFViewModel", "DT_BaseViewModel"),
            ]);
    }

    /// <summary>A schema that also declares an ordinary drawable prop class.</summary>
    internal static DemoSchema SchemaWithProp()
    {
        DemoSchema baseline = Schema();

        return new DemoSchema(
            [
                // **A prop's origin lives on DT_BaseEntity, and the first draft of this fixture put
                // it on the prop's own table.** EntityState.Origin() searches exactly three tables
                // — the two player exclusives and DT_BaseEntity — so an origin anywhere else is
                // not a near miss, it is no match at all.
                //
                // The consequence is silent and total: RecordProp returns early for an entity with
                // neither an origin nor an attachment, so the prop decoded perfectly, carried its
                // model index, and produced no track. Props came back empty and it read as a
                // broken precache. See docs/memory/a-property-name-needs-its-declaring-table.md.
                new SendTable("DT_BaseEntity", NeedsDecoder: true,
                [
                    Int("m_nModelIndex", bits: 13),
                    Int("m_fEffects", bits: 11),
                    Int("m_iTeamNum", bits: 3),
                    VectorXy("m_vecOrigin", bits: 32),
                    Float("m_vecOrigin[2]", low: -16384f, high: 16384f, bits: 32),
                ]),
                .. baseline.Tables.Where(
                    table => !string.Equals(table.Name, "DT_BaseEntity", StringComparison.Ordinal)),
                new SendTable("DT_BaseAnimatingProp", NeedsDecoder: true,
                [
                    Table("baseanimating", "DT_BaseAnimating"),
                ]),
            ],
            [
                .. baseline.ServerClasses,
                new ServerClass(PropClassId, "CBaseAnimating", "DT_BaseAnimatingProp"),
            ]);
    }

    /// <summary>Builds one entity's update from named property values.</summary>
    private static DecodedEntity Entity(
        EntityDecoder decoder,
        int classId,
        int entityIndex,
        Dictionary<string, PropertyValue> values)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);
        List<DecodedProperty> properties = [];

        foreach ((string name, PropertyValue value) in values)
        {
            int index = IndexOf(flat, name);
            properties.Add(new DecodedProperty(index, flat[index], value));
        }

        // Every TF2 player animates on the client (`UseClientSideAnimation`, tf_player.cpp:953). Without it his anim state
        // does not run: no move parameters, no angles, no gestures (B876 review 8).
        if (classId == PlayerClassId && !values.ContainsKey(ClientSideAnimation))
        {
            int index = IndexOf(flat, ClientSideAnimation);
            properties.Add(new DecodedProperty(index, flat[index], PropertyValue.FromInt(1)));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedEntity(
            entityIndex, classId, entityIndex, EntityUpdateType.Enter, properties);
    }

    /// <summary>The flattened index of a property, or a failure naming what was available.</summary>
    /// <remarks>
    /// Throws rather than returning -1 on purpose. A missing property silently encodes nothing,
    /// and the test then fails on an assertion about a value that was never sent — which reads as
    /// a decoder bug. Listing what the class does hold is the useful half of the message, because
    /// the usual cause is a property declared in the wrong table.
    ///
    /// **Matches the qualified name as well as the bare one, and an array is why.** Valve's
    /// <c>SendPropArray</c> generates a sub-table named after the array, so an element's own name
    /// is only <c>001</c> while the key everything else uses is <c>m_iTeam.001</c>. Matching the
    /// bare name alone finds nothing for those, and matching it alone would also make <c>001</c>
    /// ambiguous across two arrays.
    /// </remarks>
    private static int IndexOf(IReadOnlyList<FlatProperty> flat, string name)
    {
        for (int i = 0; i < flat.Count; i++)
        {
            string qualified = $"{flat[i].OwnerTable}.{flat[i].Property.Name}";

            if (string.Equals(flat[i].Property.Name, name, StringComparison.Ordinal) ||
                string.Equals(qualified, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        throw new ArgumentException(
            $"'{name}' is not in the flattened list. It holds: " +
            string.Join(", ", flat.Select(entry => $"{entry.OwnerTable}.{entry.Property.Name}")),
            nameof(name));
    }

    /// <summary>A SourceTV <c>svc_ServerInfo</c> whose recording slot is 0 unless named, so the local player is entity 1.</summary>
    /// <param name="intervalPerTick">Seconds per tick.</param>
    /// <param name="playerSlot">The recording's slot; the local player is this plus one.</param>
    /// <param name="sourceTv"><c>is_hltv</c>; false for a point-of-view recording.</param>
    /// <returns>The message.</returns>
    public static ServerInfoMessage ServerInfo(
        float intervalPerTick = 1f / 66.67f, byte playerSlot = 0, bool sourceTv = true) => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: sourceTv,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: 1,
        // The hash of a map with nothing in its lumps, which is the map a test writes beside this demo (B894): MD5 of no bytes.
        MapHash: Convert.FromHexString("D41D8CD98F00B204E9800998ECF8427E"),
        PlayerSlot: playerSlot,
        MaxPlayers: 24,
        IntervalPerTick: intervalPerTick,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "cp_process_final",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    private static SendProperty Int(string name, int bits) =>
        new(SendPropType.Int, name, 0, string.Empty, 0f, 0f, bits, 0);

    private static SendProperty UnsignedInt(string name, int bits) =>
        new(SendPropType.Int, name, UnsignedFlag, string.Empty, 0f, 0f, bits, 0);

    private static SendProperty Float(string name, float low, float high, int bits) =>
        new(SendPropType.Float, name, 0, string.Empty, low, high, bits, 0);

    // `SendPropTime` is `SPROP_NOSCALE` (1 << 2): the float's 32 bits as they are.
    private static SendProperty NoScaleFloat(string name) =>
        new(SendPropType.Float, name, 1 << 2, string.Empty, 0f, 0f, 32, 0);

    // `SendPropVector` with `SPROP_NOSCALE`: three 32-bit floats as they are.
    private static SendProperty NoScaleVector(string name) =>
        new(SendPropType.Vector, name, 1 << 2, string.Empty, 0f, 0f, 32, 0);

    private static SendProperty VectorXy(string name, int bits) =>
        new(SendPropType.VectorXY, name, 0, string.Empty, -16384f, 16384f, bits, 0);

    private static SendProperty Table(string name, string referenced) =>
        new(SendPropType.DataTable, name, 0, referenced, 0f, 0f, 0, 0);

    private static SendProperty String(string name) =>
        new(SendPropType.String, name, 0, string.Empty, 0f, 0f, 0, 0);

    /// <summary>A demo whose single snapshot carries RED and BLU team entities, each with a score.</summary>
    /// <param name="redScore">RED's `m_iScore`.</param>
    /// <param name="blueScore">BLU's `m_iScore`.</param>
    /// <param name="redRoundsWon">RED's `m_iRoundsWon`.</param>
    /// <param name="blueRoundsWon">BLU's `m_iRoundsWon`.</param>
    /// <param name="redPlayers">`player_array` entity indices for RED; empty when not asserted.</param>
    /// <param name="bluePlayers">`player_array` entity indices for BLU; empty when not asserted.</param>
    public static byte[] DemoWithTeams(
        int redScore,
        int blueScore,
        int redRoundsWon = 0,
        int blueRoundsWon = 0,
        IReadOnlyList<int>? redPlayers = null,
        IReadOnlyList<int>? bluePlayers = null)
    {
        const int TeamClassId = 2;
        const int PlayerArraySlots = 4;

        // `SPROP_INSIDEARRAY` (`dt_common.h`), and the array's name as `SendPropArray2` writes it, marks and all (B1311).
        const int InsideArray = 1 << 8;
        const string PlayerArray = "\"player_array\"";
        redPlayers ??= [];
        bluePlayers ??= [];
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables =
        [
            .. baseline.Tables,
            new SendTable(
                "DT_Team",
                NeedsDecoder: true,
                [
                    UnsignedInt("m_iTeamNum", bits: 5), Int("m_iScore", bits: 32),
                    Int("m_iRoundsWon", bits: 8), String("m_szTeamname"),
                    UnsignedInt("player_array_element", bits: 10) with { Flags = SendPropDecoder.UnsignedFlag | InsideArray },
                    new SendProperty(SendPropType.Array, PlayerArray, 0, string.Empty, 0f, 0f, 0, PlayerArraySlots),
                ]),
            new SendTable("DT_TFTeam", NeedsDecoder: true, [Table("baseclass", "DT_Team")]),
        ];

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(TeamClassId, "CTFTeam", "DT_TFTeam"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
            }),
            Entity(decoder, TeamClassId, 2, PlayerArrayEntity(2, redScore, redRoundsWon, "Red", redPlayers)),
            Entity(decoder, TeamClassId, 3, PlayerArrayEntity(3, blueScore, blueRoundsWon, "Blue", bluePlayers)),
        ];

        static Dictionary<string, PropertyValue> PlayerArrayEntity(int teamNum, int score, int roundsWon, string name, IReadOnlyList<int> players) => new()
        {
            ["m_iTeamNum"] = PropertyValue.FromInt(teamNum),
            ["m_iScore"] = PropertyValue.FromInt(score),
            ["m_iRoundsWon"] = PropertyValue.FromInt(roundsWon),
            ["m_szTeamname"] = PropertyValue.FromString(name),
            [PlayerArray] = PropertyValue.FromArray([.. players.Select(static player => PropertyValue.FromInt(player))]),
        };

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>The recorder's `m_flDeathTime` in <see cref="DemoWithPlayerClassHud"/>.</summary>
    public const float DeathTime = 77.25f;

    /// <summary>
    /// The recorder (entity 1) with what `CTFHudPlayerClass::OnThink` reads (tf_hud_playerstatus.cpp:184): the spy fields of
    /// `DT_TFPlayerShared` (tf_player_shared.cpp:576-586), its own `m_vecVelocity` (player.cpp:8140), and weapon 30 in hand
    /// carrying `m_iAccountID` and `m_iEntityQuality` (econ_item_view.cpp:187-188).
    /// </summary>
    /// <param name="invisChangeCompleteTime">`m_flInvisChangeCompleteTime`.</param>
    /// <param name="cloakMeter">`m_flCloakMeter`.</param>
    /// <param name="disguiseWeapon">The slot `m_hDisguiseWeapon` names.</param>
    /// <param name="velocity">`m_vecVelocity[0..2]`.</param>
    /// <param name="accountId">The held item's `m_iAccountID`.</param>
    /// <param name="quality">The held item's `m_iEntityQuality`.</param>
    /// <returns>A demo's bytes.</returns>
    /// <remarks>Its `m_flDeathTime` is <see cref="DeathTime"/>.</remarks>
    public static byte[] DemoWithPlayerClassHud(
        float invisChangeCompleteTime, float cloakMeter, int disguiseWeapon, (float X, float Y, float Z) velocity, uint accountId, int quality)
    {
        const int WeaponClassId = 1;
        const int FlagClassId = 2;
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name switch
            {
                "DT_TFPlayer" => table with
                {
                    Properties = [.. table.Properties, Table("playershared", "DT_TFPlayerShared"), UnsignedInt("m_hItem", bits: 21)],
                },
                "DT_BasePlayer" => table with
                {
                    Properties = [.. table.Properties, Table("localdata", "DT_LocalPlayerExclusive"), Table("bcc", "DT_BaseCombatCharacter")],
                },
                _ => table,
            });
        }

        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            NoScaleFloat("m_flInvisChangeCompleteTime"), NoScaleFloat("m_flCloakMeter"), UnsignedInt("m_hDisguiseWeapon", bits: 21),
        ]));
        tables.Add(new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true,
        [
            NoScaleFloat("m_vecVelocity[0]"), NoScaleFloat("m_vecVelocity[1]"), NoScaleFloat("m_vecVelocity[2]"), NoScaleFloat("m_flDeathTime"),
        ]));
        tables.Add(new SendTable("DT_BaseCombatCharacter", NeedsDecoder: true, [UnsignedInt("m_hActiveWeapon", bits: 21)]));
        tables.Add(new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true,
        [
            UnsignedInt("m_iItemDefinitionIndex", bits: 20), UnsignedInt("m_iAccountID", bits: 32), Int("m_iEntityQuality", bits: 5),
        ]));
        tables.Add(new SendTable("DT_PipebombLauncherLocalData", NeedsDecoder: true, [NoScaleFloat("m_flChargeBeginTime")]));
        tables.Add(new SendTable("DT_TestWeapon", NeedsDecoder: true,
        [
            Table("m_Item", "DT_ScriptCreatedItem"), Table("PipebombLauncherLocalData", "DT_PipebombLauncherLocalData"),
        ]));
        tables.Add(new SendTable("DT_CaptureFlag", NeedsDecoder: true, [Int("m_nFlagStatus", bits: 3)]));

        DemoSchema schema = new(
            tables,
            [
                .. baseline.ServerClasses,
                new ServerClass(WeaponClassId, "CTFScatterGun", "DT_TestWeapon"),
                new ServerClass(FlagClassId, "CCaptureFlag", "DT_CaptureFlag"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_flInvisChangeCompleteTime"] = PropertyValue.FromFloat(invisChangeCompleteTime),
                ["m_flCloakMeter"] = PropertyValue.FromFloat(cloakMeter),
                ["m_hDisguiseWeapon"] = LoadoutHandle(disguiseWeapon),
                ["m_vecVelocity[0]"] = PropertyValue.FromFloat(velocity.X),
                ["m_vecVelocity[1]"] = PropertyValue.FromFloat(velocity.Y),
                ["m_vecVelocity[2]"] = PropertyValue.FromFloat(velocity.Z),
                ["m_flDeathTime"] = PropertyValue.FromFloat(DeathTime),
                ["DT_BaseCombatCharacter.m_hActiveWeapon"] = LoadoutHandle(30),
                ["m_hItem"] = LoadoutHandle(31),
            }),
            Entity(decoder, WeaponClassId, 30, new Dictionary<string, PropertyValue>
            {
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(13),
                ["m_iAccountID"] = PropertyValue.FromInt(unchecked((int)accountId)),
                ["m_iEntityQuality"] = PropertyValue.FromInt(quality),
                ["m_flChargeBeginTime"] = PropertyValue.FromFloat(3.5f),
            }),
            Entity(decoder, FlagClassId, 31, new Dictionary<string, PropertyValue> { ["m_nFlagStatus"] = PropertyValue.FromInt(1) }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }

    /// <summary>
    /// The recorder (entity 1) with every networked field the movement modes read (B450): the view offset, the legacy
    /// movement stun, the taunt and kart speeds, and a grappling hook on entity 2.
    /// </summary>
    /// <returns>A demo's bytes.</returns>
    public static byte[] DemoWithMovementModeFields()
    {
        DemoSchema baseline = Schema(OriginTable.NonLocal);
        List<SendTable> tables = [];

        foreach (SendTable table in baseline.Tables)
        {
            tables.Add(table.Name switch
            {
                "DT_TFPlayer" => table with
                {
                    Properties =
                    [
                        .. table.Properties, Table("playershared", "DT_TFPlayerShared"),
                        UnsignedInt("m_bAllowMoveDuringTaunt", bits: 1), NoScaleFloat("m_flCurrentTauntMoveSpeed"),
                        NoScaleFloat("m_flVehicleReverseTime"), UnsignedInt("m_hGrapplingHookTarget", bits: 21),
                        Int("m_iTauntItemDefIndex", bits: 17), Int("m_nActiveTauntSlot", bits: 5),
                    ],
                },
                "DT_BasePlayer" => table with { Properties = [.. table.Properties, Table("localdata", "DT_LocalPlayerExclusive")] },
                _ => table,
            });
        }

        tables.Add(new SendTable("DT_TFPlayerShared", NeedsDecoder: true,
        [
            NoScaleFloat("m_flMovementStunTime"), UnsignedInt("m_iMovementStunAmount", bits: 8),
            UnsignedInt("m_iMovementStunParity", bits: 2),
        ]));
        tables.Add(new SendTable("DT_LocalPlayerExclusive", NeedsDecoder: true, [NoScaleFloat("m_vecViewOffset[2]")]));

        DemoSchema schema = new(tables, baseline.ServerClasses);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DecodedEntity> entities =
        [
            Entity(decoder, PlayerClassId, 1, new Dictionary<string, PropertyValue>
            {
                ["m_vecOrigin"] = PropertyValue.FromVectorXY(0f, 0f),
                ["m_vecOrigin[2]"] = PropertyValue.FromFloat(0f),
                ["m_lifeState"] = PropertyValue.FromInt(0),
                ["m_vecViewOffset[2]"] = PropertyValue.FromFloat(68f),
                ["m_flMovementStunTime"] = PropertyValue.FromFloat(2.5f),
                ["m_iMovementStunAmount"] = PropertyValue.FromInt(153),
                ["m_iMovementStunParity"] = PropertyValue.FromInt(3),
                ["m_bAllowMoveDuringTaunt"] = PropertyValue.FromInt(1),
                ["m_flCurrentTauntMoveSpeed"] = PropertyValue.FromFloat(212.5f),
                ["m_flVehicleReverseTime"] = PropertyValue.FromFloat(104.25f),
                ["m_hGrapplingHookTarget"] = LoadoutHandle(2),
                ["m_iTauntItemDefIndex"] = PropertyValue.FromInt(1157),
                ["m_nActiveTauntSlot"] = PropertyValue.FromInt(-1),
            }),
        ];

        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, ServerInfo()),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                100,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: false,
                    DeltaFromTick: null,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
    }
}
