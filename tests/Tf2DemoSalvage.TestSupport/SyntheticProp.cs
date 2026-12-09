using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A demo carrying one animated prop, told to play chosen sequences at chosen ticks.
/// </summary>
/// <remarks>
/// **Chosen rather than found** (D38). A real recording has to be searched for a cabinet somebody
/// walked into, and the assertion then becomes whatever that search turned up; here the sequence
/// changes are the ones under test.
///
/// The schema mirrors the shape `cp_fulgur`'s own does, measured from its `dem_datatables`:
/// <c>m_nSequence</c> and <c>m_nNewSequenceParity</c> on <c>DT_BaseAnimating</c>, the cycle on
/// <c>DT_ServerAnimationData</c>, and <c>m_flAnimTime</c> in its own <c>DT_AnimTimeMustBeFirst</c> —
/// which is Valve's trick to force that field first on the wire, and the reason asking for it under
/// <c>DT_BaseEntity</c> silently matches nothing.
/// </remarks>
internal static class SyntheticProp
{
    /// <summary>Class id of the prop this fixture networks.</summary>
    public const int PropClassId = 0;

    /// <summary>The prop's server class name, unless a demo names another.</summary>
    public const string PropClassName = "CDynamicProp";

    /// <summary>The prop's own send table, unless a demo names another.</summary>
    public const string PropTableName = "DT_DynamicProp";

    /// <summary>Entity slot the prop occupies.</summary>
    public const int PropEntityIndex = 9;

    /// <summary>Precache index of the prop's model.</summary>
    public const int Model = 1;

    /// <summary>What that index names.</summary>
    public const string ModelPath = "models/props_gameplay/resupply_locker.mdl";

    /// <summary>The prop's <c>m_clrRender</c>, sent on every frame (B391).</summary>
    /// <remarks>
    /// **`0xFF3366CC`: alpha 255, and three color bytes that differ from each other and from 255.**
    /// Opaque so every other test on this fixture keeps an opaque prop; distinct so a field dropped
    /// anywhere between the wire and the pose reads back as white rather than as a plausible color.
    /// Red is the LOW byte of a <c>color32</c>, so this is red <c>0xCC</c>, green <c>0x66</c>, blue
    /// <c>0x33</c>.
    /// </remarks>
    public const int RenderColor = unchecked((int)0xFF3366CC);

    /// <summary>The prop's <c>m_fEffects</c>, sent on every frame: <c>EF_NOSHADOW | EF_NORECEIVESHADOW</c> (B702).</summary>
    /// <remarks>
    /// `0x050`, the two bits either side of <c>EF_NODRAW</c> (`const.h:288-290`), so the prop stays drawn for every other
    /// test here while a dropped field reads back as a prop that casts and receives — see `ShadowEffectsWiringTests`.
    /// </remarks>
    public const int Effects = 0x050;

    /// <summary>The prop's pose at a tick, read the way the renderer reads it.</summary>
    /// <param name="timeline">A timeline built from one of this fixture's demos.</param>
    /// <param name="at">The tick to sample.</param>
    /// <returns>The prop's pose.</returns>
    /// <exception cref="InvalidOperationException">The prop was not drawn at that tick.</exception>
    /// <remarks>
    /// **Shared rather than copied**: `MinigunStateWiringTests` carried this as a private helper until
    /// a second wiring suite needed exactly the same lookup (B391).
    /// </remarks>
    public static ScenePose PoseAt(DemoTimeline timeline, double at)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        List<SceneProp> drawn = [];
        timeline.PropsAt(at, drawn);

        foreach (SceneProp prop in drawn)
        {
            if (prop.EntityIndex == PropEntityIndex)
            {
                return prop.Pose;
            }
        }

        throw new InvalidOperationException($"the fixture drew no prop {PropEntityIndex} at {at}");
    }

    /// <summary>A demo of one prop over several snapshots.</summary>
    /// <param name="frames">Tick, sequence and parity for each snapshot; the first creates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(params (int Tick, int Sequence, int Parity)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        (int, int, int, int)[] widened = new (int, int, int, int)[frames.Length];

        for (int index = 0; index < frames.Length; index++)
        {
            // Frame reset held at zero: a server-animated prop's restart signal is the parity, and
            // a fixture that moved both could not tell which one the code under test read.
            widened[index] =
                (frames[index].Tick, frames[index].Sequence, frames[index].Parity, 0);
        }

        return Demo(clientSideAnimation: false, widened);
    }

    /// <summary>The same, saying whether the CLIENT advances the cycle.</summary>
    /// <param name="clientSideAnimation">
    /// <c>m_bClientSideAnimation</c>. Measured 1 on `cp_fulgur`'s spawn cabinets, which send no
    /// server cycle at all — so their restart signal is the frame-reset toggle rather than the
    /// sequence parity (`c_baseanimating.cpp:5021`).
    /// </param>
    /// <param name="frames">Tick, sequence and parity for each snapshot.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        bool clientSideAnimation,
        params (int Tick, int Sequence, int Parity, int FrameReset)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        (int, int, int, int, int)[] widened = new (int, int, int, int, int)[frames.Length];

        for (int index = 0; index < frames.Length; index++)
        {
            // No-interp parity held at zero, for the reason the frame reset is held at zero above:
            // a fixture that moved two signals at once could not say which one the code read.
            widened[index] = (
                frames[index].Tick,
                frames[index].Sequence,
                frames[index].Parity,
                frames[index].FrameReset,
                0);
        }

        return Demo(clientSideAnimation, widened);
    }

    /// <summary>The same, plus the discontinuity parity — <c>m_ubInterpolationFrame</c>.</summary>
    /// <param name="clientSideAnimation">Whether the client advances the cycle.</param>
    /// <param name="frames">
    /// Tick, sequence, sequence parity, frame reset and no-interp parity for each snapshot.
    /// </param>
    /// <returns>The demo's bytes.</returns>
    /// <remarks>
    /// **Its own knob, deliberately separable from the sequence parity** (B346). The engine treats
    /// them as different signals — one creates a transition, the other destroys the queue — so a
    /// fixture that could only move both together could not test either.
    /// </remarks>
    public static byte[] Demo(
        bool clientSideAnimation,
        params (int Tick, int Sequence, int Parity, int FrameReset, int NoInterp)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        (int, int, int, int, int, int)[] widened = new (int, int, int, int, int, int)[frames.Length];

        for (int index = 0; index < frames.Length; index++)
        {
            // The chamber held settled — goal equal to the fixed current tube of zero — for the
            // reason the two knobs above are held still: a fixture that moved everything at once
            // could not say which signal the code read.
            widened[index] = (
                frames[index].Tick,
                frames[index].Sequence,
                frames[index].Parity,
                frames[index].FrameReset,
                frames[index].NoInterp,
                0);
        }

        return Demo(clientSideAnimation, widened);
    }

    /// <summary>The same, plus the grenade launcher's GOAL tube — <c>m_iGoalTube</c>.</summary>
    /// <param name="clientSideAnimation">Whether the client advances the cycle.</param>
    /// <param name="frames">
    /// Tick, sequence, sequence parity, frame reset, no-interp parity and goal tube per snapshot.
    /// </param>
    /// <returns>The demo's bytes.</returns>
    /// <remarks>
    /// **The current tube is fixed at zero and only the GOAL varies** (B348), because the signal
    /// under test is the moment the two stop being equal — which is what `OnDataChanged` stamps a
    /// clock on (<c>tf_weapon_grenadelauncher.cpp:626</c>). Varying both would let a reader that
    /// watched the wrong one still pass.
    /// </remarks>
    public static byte[] Demo(
        bool clientSideAnimation,
        params (int Tick, int Sequence, int Parity, int FrameReset, int NoInterp, int GoalTube)[]
            frames) => Demo(clientSideAnimation, nextBot: false, unplacedFull: null, leaves: null, frames);

    /// <summary>
    /// A server-animated prop whose packets at <paramref name="unplacedFull"/> restate it — a same-serial `Enter` in a delta
    /// packet — with model index 0 and its no-interp parity (B880 reviews 4, 7 and 8).
    /// </summary>
    /// <param name="unplacedFull">The ticks whose packet is such a restatement.</param>
    /// <param name="frames">Tick and no-interp parity per snapshot; sequence, parity and frame reset held at zero.</param>
    /// <returns>The demo's bytes.</returns>
    /// <remarks>
    /// **The engine keeps the object and the restatement names no model** (B880 review 8): `CL_CopyNewEntity` keeps a
    /// same-serial object and decodes only what its buffers name (installed engine.dll, PE stamp `0x6AC41507`,
    /// `FUN_180088f40`, `RecvTable_Decode` `FUN_18018b740`), so the prop keeps its origin, and model index 0 is no model
    /// (`ModelPrecache.Path(0)` is null). `DemoTimeline.RecordProp` returns before recording a pose — an update the engine
    /// still runs `PreDataUpdate` for (`c_baseentity.cpp:2198`). Review 7's version restated the model and relied on this
    /// reader forgetting the origin from a baseline it did not hold (B896), a forget the engine never makes; until review 7
    /// it was a FULL packet, whose `Enter` is a new object and compares no parity (B877, B346). The parameter keeps its
    /// name.
    /// </remarks>
    public static byte[] Demo(IReadOnlySet<int> unplacedFull, params (int Tick, int NoInterp)[] frames) =>
        Demo(unplacedFull, new HashSet<int>(), frames);

    /// <summary>
    /// The same, with the packets at <paramref name="leaves"/> carrying the prop's <c>Leave</c> — no data, so no
    /// <c>PreDataUpdate</c> (B880 review 5). A leaving frame's no-interp parity is not sent.
    /// </summary>
    /// <param name="unplacedFull">The ticks whose packet restates the prop with only its model and parity.</param>
    /// <param name="leaves">The ticks whose packet says the prop left the visible set.</param>
    /// <param name="frames">Tick and no-interp parity per snapshot; sequence, parity and frame reset held at zero.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlySet<int> unplacedFull, IReadOnlySet<int> leaves, params (int Tick, int NoInterp)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        return Demo(
            clientSideAnimation: false,
            nextBot: false,
            unplacedFull,
            leaves,
            [.. frames.Select(frame => (frame.Tick, 0, 0, 0, frame.NoInterp, 0))]);
    }

    /// <summary>A one-frame demo of the prop as a NextBot: its class's base chain reaches <c>DT_NextBot</c> (B739).</summary>
    /// <returns>The demo's bytes.</returns>
    public static byte[] NextBotDemo() =>
        Demo(clientSideAnimation: false, nextBot: true, unplacedFull: null, leaves: null, (1, 0, 0, 0, 0, 0));

    private static byte[] Demo(
        bool clientSideAnimation,
        bool nextBot,
        IReadOnlySet<int>? unplacedFull,
        IReadOnlySet<int>? leaves,
        params (int Tick, int Sequence, int Parity, int FrameReset, int NoInterp, int GoalTube)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        DemoSchema schema = Schema(nextBot ? SchemaClasses.NextBotTable : null);

        EntityDecoder decoder = new(
            schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable(
                    ModelPrecache.TableName, [string.Empty, ModelPath], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PropClassId);

        for (int index = 0; index < frames.Length; index++)
        {
            (int tick, int sequence, int parity, int frameReset, int noInterp, int goalTube) =
                frames[index];

            List<DecodedProperty> properties =
            [
                Property(flat, "m_nModelIndex", PropertyValue.FromInt(Model)),
                Property(flat, "m_ubInterpolationFrame", PropertyValue.FromInt(noInterp)),

                // **A render color on every frame** (B391): alpha 255 so the prop stays opaque for
                // every other test here, and three different color bytes, none 255, so a dropped field
                // reads back as white — see `RenderColorWiringTests`.
                Property(flat, "m_clrRender", PropertyValue.FromInt(RenderColor)),
                Property(flat, "m_fEffects", PropertyValue.FromInt(Effects)),

                // **A minigun state on every frame** (B347). Three is `AC_STATE_SPINNING`, chosen
                // because it is not the default: a zero would be indistinguishable from the value
                // never arriving, which is the case this fixture exists to tell apart.
                Property(flat, "m_iWeaponState", PropertyValue.FromInt(3)),

                // **The chamber's current tube is fixed at zero; only the goal varies** (B348), so
                // the moment they stop being equal is unambiguous.
                Property(flat, "m_iCurrentTube", PropertyValue.FromInt(0)),
                Property(flat, "m_iGoalTube", PropertyValue.FromInt(goalTube)),
                Property(flat, "m_nSequence", PropertyValue.FromInt(sequence)),
                Property(flat, "m_nNewSequenceParity", PropertyValue.FromInt(parity)),
                Property(
                    flat,
                    "m_bClientSideAnimation",
                    PropertyValue.FromInt(clientSideAnimation ? 1 : 0)),

                // **Its own knob, not derived from the parity.** A first version computed it as
                // `parity & 1`, which coupled the two signals — and the control that needed the
                // toggle to stay still while the parity moved could not be written at all.
                Property(flat, "m_bClientSideFrameReset", PropertyValue.FromInt(frameReset)),

                // **Cycle zero every time, because that is what the recording carries.** Measured
                // on `cp_fulgur`: every cabinet keyframe reads 0.00. The server states where the
                // animation begins and leaves the advancing to the client.
                Property(flat, "m_flCycle", PropertyValue.FromFloat(0f)),

                // A position, so the prop is placed and reaches the scene rather than being
                // dropped for having nowhere to be.
                Property(flat, "m_vecOrigin", PropertyValue.FromVectorXY(64f, 0f)),
                Property(flat, "m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
            ];

            bool unplaced = unplacedFull?.Contains(tick) == true;
            bool leaving = leaves?.Contains(tick) == true;

            // A restatement is an `Enter` in a DELTA packet (B880 review 7): a full packet's `Enter` is a new object, whose
            // parity is a first sighting (B877, B346), where these tests need the kept object's `PreDataUpdate`.
            bool full = index == 0;
            bool entering = full || unplaced;

            if (unplaced)
            {
                // **The engine's shape of a pose-less restatement** (B880 review 10, item 9): a same-serial `Enter` in a
                // delta packet that omits the model index and the pose, so the held object's non-zero index and place stand
                // (`CL_CopyNewEntity` decodes into the kept object, B880 review 7). It stated `m_nModelIndex 0` until then,
                // which no TF2 server networks for a tracked prop (`baseentity.cpp:404` is the constructor).
                properties =
                [
                    Property(flat, "m_ubInterpolationFrame", PropertyValue.FromInt(noInterp)),
                ];
            }

            if (leaving)
            {
                properties = [];
            }

            properties.Sort((left, right) => left.Index.CompareTo(right.Index));

            EntityUpdateType kind = entering ? EntityUpdateType.Enter : EntityUpdateType.Delta;

            if (leaving)
            {
                kind = EntityUpdateType.Leave;
            }

            DecodedEntity prop = new(PropEntityIndex, PropClassId, SerialNumber: leaving ? 0 : 3, kind, properties);

            byte[] body = decoder.EncodeEntities(
                [prop], [], isDelta: !full, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: !full,
                    DeltaFromTick: full ? null : frames[index - 1].Tick,
                    BaselineIndex: false,
                    UpdatedEntries: 1,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// The prop entering once, its model a precache index, with a <c>dem_stringtables</c> block between the schema and
    /// the snapshot — the order a point-of-view recording writes them (B452).
    /// </summary>
    /// <param name="modelIndex">The prop's <c>m_nModelIndex</c> on the wire, or <c>null</c> to leave it to a baseline.</param>
    /// <param name="block">The block's payload, or <c>null</c> to write none.</param>
    /// <returns>The demo's bytes.</returns>
    /// <remarks>
    /// The signon's <c>svc_CreateStringTable</c> states only <c>""</c> and <see cref="ModelPath"/>, indices 0 and 1, so
    /// any higher index is one only the block can name — the shape the 2011 viaduct POV had, whose block alone held
    /// <c>modelprecache</c> entry 552 (<c>stringtables-block</c> probe, 2026-10-29).
    /// </remarks>
    public static byte[] DemoAfterABlock(int? modelIndex, byte[]? block)
    {
        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PropClassId);

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, ModelPath], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        if (block is not null)
        {
            commands.Add(new DemoCommand(DemoCommandType.StringTables, 0, block));
        }

        List<DecodedProperty> properties =
        [
            Property(flat, "m_vecOrigin", PropertyValue.FromVectorXY(64f, 0f)),
            Property(flat, "m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
        ];

        if (modelIndex is { } stated)
        {
            properties.Add(Property(flat, "m_nModelIndex", PropertyValue.FromInt(stated)));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        byte[] body = decoder.EncodeEntities(
            [new DecodedEntity(PropEntityIndex, PropClassId, SerialNumber: 3, EntityUpdateType.Enter, properties)],
            [],
            isDelta: false,
            0,
            out int bits);

        commands.Add(SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            66,
            new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: false,
                DeltaFromTick: null,
                BaselineIndex: false,
                UpdatedEntries: 1,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body)));

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// The prop, still, over several packets that each carry their server tick, stating <c>m_flSimulationTime</c> only
    /// where a frame gives it (B880 review 9).
    /// </summary>
    /// <param name="frames">Demo tick, the server's <c>net_Tick</c>, and the absolute simulation tick to encode — or null
    /// for a packet whose update omits it.</param>
    /// <returns>The demo's bytes.</returns>
    /// <remarks>
    /// The first is a full packet's <c>Enter</c> with the model and origin; the rest are deltas carrying the effects word
    /// and, where given, the time — encoded as <c>SendProxy_SimulationTime</c> does against the frame's server tick
    /// (<c>baseentity.cpp:132-146</c>). The demo clock and the server's are the caller's to make drift.
    /// </remarks>
    public static byte[] DemoWithSimulationTimes(params (int Tick, int ServerTick, int? Simulated)[] frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        return DemoWithMotion([.. frames.Select(frame => (frame.Tick, frame.ServerTick, frame.Simulated, (float?)null, true))]);
    }

    /// <summary>
    /// <see cref="DemoWithSimulationTimes"/> with the prop's X stated where a frame gives it, so it moves (B880 review 11).
    /// </summary>
    /// <param name="frames">Demo tick, the server's <c>net_Tick</c>, the absolute simulation tick (or null), X (or null to
    /// leave the origin unsent; the first frame's null is 64), and whether the packet lists the prop at all — one that does
    /// not is an empty delta, a <c>net_Tick</c> and nothing of the prop.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithMotion(params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames);

    /// <summary><see cref="DemoWithMotion"/> with the prop's server class named <paramref name="className"/>.</summary>
    /// <param name="className">The server class's name.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>'s.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithMotionAs(
        string className, params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, className: className);

    /// <summary><see cref="DemoWithMotion"/> with the prop's own send table named <paramref name="tableName"/>.</summary>
    /// <param name="tableName">The table's name, such as <c>DT_BaseViewModel</c>.</param>
    /// <param name="baseTable">The table's <c>baseclass</c>, empty, or null for none.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>'s.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithMotionInTable(
        string tableName, string? baseTable, params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, tableName: tableName, baseTable: baseTable);

    /// <summary>
    /// <see cref="DemoWithMotion"/> after a signon carrying a <c>net_Tick</c>, stamped as a real recording stamps its
    /// signon: with the server's tick when recording began, not a playback tick (B880 review 11, item 9).
    /// </summary>
    /// <param name="signons">Each signon block's tick and its <c>net_Tick</c>.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithSignonClock(
        (int Tick, int ServerTick)[] signons, params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames)
    {
        ArgumentNullException.ThrowIfNull(signons);

        return Motion(
            [
                .. signons.Select(signon =>
                    SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, signon.Tick, new NetTickMessage(signon.ServerTick, 0, 0))
                        with { Type = DemoCommandType.Signon }),
            ],
            frames);
    }

    /// <summary>
    /// <see cref="DemoWithMotion"/> with a <c>svc_SetPause</c> after the packets at given ticks (B880 review 13, item 1).
    /// </summary>
    /// <param name="pauses">Each pause message's demo tick (one of the frames') and its <c>m_bPaused</c>.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithMotionAndPauses(
        (int Tick, bool Paused)[] pauses, params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, pauses);

    /// <summary>
    /// <see cref="DemoWithMotionAndPauses"/> for a client-animated prop (<c>m_bClientSideAnimation</c> 1) whose
    /// <c>m_bClientSideFrameReset</c> each frame states (B880 review 13d): a toggle restarts its animation.
    /// </summary>
    /// <param name="pauses">As <see cref="DemoWithMotionAndPauses"/>.</param>
    /// <param name="frameResets">The frame reset each frame's tick states.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithFrameResetsAndPauses(
        (int Tick, bool Paused)[] pauses,
        IReadOnlyDictionary<int, int> frameResets,
        params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, pauses, frameResets);

    /// <summary>
    /// <see cref="DemoWithMotion"/> whose first full <c>PacketEntities</c> is frame <paramref name="firstFull"/>: every
    /// earlier packet is a delta, the first entering the prop (B880 review 14, item 7). Past the last frame, none is full.
    /// </summary>
    /// <param name="firstFull">The index of the frame carrying the first full snapshot.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithFullAt(
        int firstFull, params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, firstFull: firstFull, asRecorded: true);

    /// <summary>
    /// <see cref="DemoWithMotion"/> for a prop the server animates until <paramref name="clientSideFrom"/>, when it sets
    /// <c>m_bClientSideAnimation</c> (B880 review 16, item 7), optionally networking an <c>m_flAnimTime</c> before then.
    /// </summary>
    /// <param name="clientSideFrom">The frame tick from which the client animates it.</param>
    /// <param name="animTime">The frame tick that networks an animation time, and that time as a server tick; null for none.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoTurningClientAnimated(
        int clientSideFrom,
        (int Tick, int AnimatedAt)? animTime,
        params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        DemoTogglingClientAnimated(
            tick => tick >= clientSideFrom, animTime is { } at ? new Dictionary<int, int> { [at.Tick] = at.AnimatedAt } : [], frames);

    /// <summary>
    /// <see cref="DemoWithMotion"/> for a prop whose <c>m_bClientSideAnimation</c> each frame states, networking
    /// <c>m_flAnimTime</c> at given frames (B880 review 17, item 6: a client → server → client prop).
    /// </summary>
    /// <param name="clientSide">Whether the client animates it at a frame's tick.</param>
    /// <param name="animTimes">The frame ticks that network an animation time, to that time as a server tick.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoTogglingClientAnimated(
        Func<int, bool> clientSide,
        IReadOnlyDictionary<int, int> animTimes,
        params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, clientSide: clientSide, animTimes: animTimes);

    /// <summary>
    /// <see cref="DemoWithMotion"/> with a <c>net_SetConVar</c> after the packets at given ticks (B920 round 5): the
    /// server's interpolation bounds changing mid-recording.
    /// </summary>
    /// <param name="conVars">Each message's demo tick (one of the frames') and the message.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithMotionAndConVars(
        (int Tick, SetConVarMessage Message)[] conVars,
        params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, conVars: conVars);

    /// <summary>
    /// <see cref="DemoWithMotion"/> for a server-animated prop networking <c>m_flCycle</c> and <c>m_flAnimTime</c> at
    /// given frames (B920 round 5): a cycle sent without a new time is a write that latches nothing.
    /// </summary>
    /// <param name="conVars">As <see cref="DemoWithMotionAndConVars"/>.</param>
    /// <param name="cycles">The frame ticks that network a cycle, to that cycle.</param>
    /// <param name="animTimes">The frame ticks that network an animation time, to that time as a server tick.</param>
    /// <param name="frames">As <see cref="DemoWithMotion"/>.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] DemoWithCycles(
        (int Tick, SetConVarMessage Message)[] conVars,
        IReadOnlyDictionary<int, float> cycles,
        IReadOnlyDictionary<int, int> animTimes,
        params (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames) =>
        Motion(null, frames, animTimes: animTimes, conVars: conVars, cycles: cycles);

    private static byte[] Motion(
        DemoCommand[]? signons,
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames,
        (int Tick, bool Paused)[]? pauses = null,
        IReadOnlyDictionary<int, int>? frameResets = null,
        int firstFull = 0,
        bool asRecorded = false,
        Func<int, bool>? clientSide = null,
        IReadOnlyDictionary<int, int>? animTimes = null,
        (int Tick, SetConVarMessage Message)[]? conVars = null,
        IReadOnlyDictionary<int, float>? cycles = null,
        string className = PropClassName,
        string tableName = PropTableName,
        string? baseTable = null)
    {
        ArgumentNullException.ThrowIfNull(frames);

        DemoSchema schema = Schema(baseTable, className, tableName);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PropClassId);

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(),
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, ModelPath], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        commands.AddRange(signons ?? []);

        for (int index = 0; index < frames.Length; index++)
        {
            (int tick, int serverTick, int? simulated, float? x, bool listed) = frames[index];
            bool full = index == firstFull;

            // The prop enters in the first packet whatever it is, and again in the full one, which recreates it.
            bool enters = full || index == 0;

            List<DecodedProperty> properties = [Property(flat, "m_fEffects", PropertyValue.FromInt(Effects))];

            if (enters)
            {
                properties.Add(Property(flat, "m_nModelIndex", PropertyValue.FromInt(Model)));
                properties.Add(Property(flat, "m_vecOrigin[2]", PropertyValue.FromFloat(0f)));
            }

            if (enters || x is not null)
            {
                properties.Add(Property(flat, "m_vecOrigin", PropertyValue.FromVectorXY(x ?? 64f, 0f)));
            }

            if (simulated is { } time)
            {
                int tickbase = EntityState.NetworkBase(serverTick, PropEntityIndex);
                properties.Add(Property(
                    flat, "m_flSimulationTime", PropertyValue.FromInt(time >= tickbase ? (time - tickbase) & 0xff : 0)));
            }

            if (frameResets is not null)
            {
                if (enters)
                {
                    properties.Add(Property(flat, "m_bClientSideAnimation", PropertyValue.FromInt(1)));
                }

                properties.Add(Property(flat, "m_bClientSideFrameReset", PropertyValue.FromInt(frameResets[tick])));
            }

            if (clientSide is not null)
            {
                properties.Add(Property(flat, "m_bClientSideAnimation", PropertyValue.FromInt(clientSide(tick) ? 1 : 0)));
            }

            // Encoded against the tick base as `SendProxy_AnimTime` does (baseentity.cpp:104-130): a time at or past the base.
            if (animTimes is not null && animTimes.TryGetValue(tick, out int animatedAt))
            {
                int tickbase = EntityState.NetworkBase(serverTick, PropEntityIndex);
                properties.Add(Property(
                    flat,
                    "m_flAnimTime",
                    PropertyValue.FromInt(animatedAt >= tickbase ? (animatedAt - tickbase) & 0xff : 0)));
            }

            if (cycles is not null && cycles.TryGetValue(tick, out float cycle))
            {
                properties.Add(Property(flat, "m_flCycle", PropertyValue.FromFloat(cycle)));
            }

            properties.Sort((left, right) => left.Index.CompareTo(right.Index));

            EntityUpdateType update = enters ? EntityUpdateType.Enter : EntityUpdateType.Delta;
            byte[] body = decoder.EncodeEntities(
                listed || enters ? [new DecodedEntity(PropEntityIndex, PropClassId, SerialNumber: 3, update, properties)] : [],
                [],
                isDelta: !full,
                0,
                out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new NetTickMessage(serverTick, 0, 0),
                new PacketEntitiesMessage(
                    MaxEntries: 64,
                    IsDelta: !full,
                    DeltaFromTick: full ? null : DeltaFrom(frames, index),
                    BaselineIndex: false,
                    UpdatedEntries: listed || enters ? 1 : 0,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));

            foreach ((int _, bool paused) in (pauses ?? []).Where(pause => pause.Tick == tick))
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, new SetPauseMessage(paused)));
            }

            foreach ((int _, SetConVarMessage message) in (conVars ?? []).Where(set => set.Tick == tick))
            {
                commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, message));
            }
        }

        // As recorded, with no empty full snapshot ahead of the frames, when the test is about which packet is the first full.
        return asRecorded
            ? SyntheticDemo.AsRecorded(SyntheticDemo.DefaultProtocol, [.. commands])
            : SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>The tick a delta frame names as its base: the frame before, or the tick before a delta first frame.</summary>
    private static int DeltaFrom((int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames, int index) =>
        index == 0 ? frames[0].Tick - 1 : frames[index - 1].Tick;

    /// <summary>The prop class's <c>instancebaseline</c> entry data, stating one integer property.</summary>
    /// <param name="name">The property's networked name.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The entry's user data, encoded as the server writes a baseline.</returns>
    public static byte[] Baseline(string name, int value)
    {
        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        return EntityDecoder.EncodeProperties([Property(decoder.FlattenedFor(PropClassId), name, PropertyValue.FromInt(value))]);
    }

    private static DecodedProperty Property(
        IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
    {
        for (int index = 0; index < flat.Count; index++)
        {
            if (string.Equals(flat[index].Property.Name, name, StringComparison.Ordinal))
            {
                return new DecodedProperty(index, flat[index], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema declares no {name}");
    }

    private static ServerInfoMessage ServerInfo() => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: true,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: 1,
        MapHash: new byte[16],
        PlayerSlot: 0,
        MaxPlayers: 24,
        IntervalPerTick: 1f / 66.67f,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "cp_fulgur",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    /// <summary>One prop class, with the tables a real <c>CDynamicProp</c> declares.</summary>
    /// <param name="baseTable">The class's <c>baseclass</c>, empty, or none: <c>DT_NextBot</c> as <c>NextBot.cpp:72</c>'s is.</param>
    /// <param name="className">The server class's name.</param>
    /// <param name="tableName">The class's own table's name.</param>
    private static DemoSchema Schema(string? baseTable = null, string className = PropClassName, string tableName = PropTableName) => new(
        [
            .. PropTables(),
            .. baseTable is null ? Array.Empty<SendTable>() : [new SendTable(baseTable, NeedsDecoder: false, [])],
            new SendTable(tableName, NeedsDecoder: true,
            [
                .. baseTable is null
                    ? Array.Empty<SendProperty>()
                    : [new SendProperty(SendPropType.DataTable, "baseclass", 0, baseTable, 0f, 0f, 0, 0)],
                new SendProperty(
                    SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(
                    SendPropType.DataTable, "minigun", 1, "DT_WeaponMinigun", 0f, 0f, 0, 0),
                new SendProperty(
                    SendPropType.DataTable, "launcher", 1, "DT_WeaponGrenadeLauncher",
                    0f, 0f, 0, 0),
            ]),
        ],
        [new ServerClass(PropClassId, className, tableName)]);

    /// <summary>The tables below the prop's own.</summary>
    private static SendTable[] PropTables() =>
        [
            new SendTable("DT_AnimTimeMustBeFirst", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_flAnimTime", 1, string.Empty, 0f, 0f, 8, 0),
            ]),
            new SendTable("DT_BaseEntity", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(
                    SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                new SendProperty(
                    SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
                // **The discontinuity parity, on DT_BaseEntity where the engine puts it** — a
                // teleport is a fact about the entity rather than about its animation (B346).
                // `NOINTERP_PARITY_MAX_BITS` is 3, matching `SendPropInt(SENDINFO(
                // m_ubInterpolationFrame), NOINTERP_PARITY_MAX_BITS, SPROP_UNSIGNED)`
                // (`baseentity.cpp:273`).
                new SendProperty(
                    SendPropType.Int, "m_ubInterpolationFrame", 1, string.Empty, 0f, 0f, 3, 0),
                // **The render color, on DT_BaseEntity with the rest of the render state** (B391):
                // `SendPropInt(SENDINFO(m_clrRender), 32, SPROP_UNSIGNED)` (`baseentity.cpp:279`).
                new SendProperty(
                    SendPropType.Int, "m_clrRender", 1, string.Empty, 0f, 0f, 32, 0),
                // `SendPropInt( SENDINFO( m_fEffects ), EF_MAX_BITS, SPROP_UNSIGNED )` (`baseentity.cpp:278`), ten bits.
                new SendProperty(
                    SendPropType.Int, "m_fEffects", 1, string.Empty, 0f, 0f, 10, 0),
                new SendProperty(
                    SendPropType.DataTable, "animtime", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                // `SendPropInt( SENDINFO(m_flSimulationTime), SIMULATION_TIME_WINDOW_BITS, SPROP_UNSIGNED|…)`
                // (`baseentity.cpp:265`), eight bits of offset from the network base (B880 review 9).
                new SendProperty(
                    SendPropType.Int, "m_flSimulationTime", 1, string.Empty, 0f, 0f, 8, 0),
            ]),
            // **The minigun's wind-up state** (B347), four bits unsigned as the engine sends it
            // (`tf_weapon_minigun.cpp:51`). On this fixture's one prop class because the question is
            // whether the value reaches a POSE, which is the same hop for every entity — not
            // whether a minigun is classified as one.
            new SendTable("DT_WeaponMinigun", NeedsDecoder: true,
            [
                new SendProperty(
                    SendPropType.Int, "m_iWeaponState", 1, string.Empty, 0f, 0f, 4, 0),
            ]),
            // **The grenade launcher's two tube numbers** (B348), both networked as the engine
            // sends them (`tf_weapon_grenadelauncher.cpp:59`). On this fixture's one prop class for
            // the same reason as the minigun's state above.
            new SendTable("DT_WeaponGrenadeLauncher", NeedsDecoder: true,
            [
                new SendProperty(
                    SendPropType.Int, "m_iCurrentTube", 1, string.Empty, 0f, 0f, 4, 0),
                new SendProperty(
                    SendPropType.Int, "m_iGoalTube", 1, string.Empty, 0f, 0f, 4, 0),
            ]),
            new SendTable("DT_ServerAnimationData", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Float, "m_flCycle", 0, string.Empty, 0f, 1f, 15, 0),
            ]),
            new SendTable("DT_BaseAnimating", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_nSequence", 1, string.Empty, 0f, 0f, 12, 0),
                new SendProperty(
                    SendPropType.Int, "m_nNewSequenceParity", 1, string.Empty, 0f, 0f, 3, 0),
                new SendProperty(
                    SendPropType.Int, "m_bClientSideAnimation", 1, string.Empty, 0f, 0f, 1, 0),
                new SendProperty(
                    SendPropType.Int, "m_bClientSideFrameReset", 1, string.Empty, 0f, 0f, 1, 0),
                new SendProperty(
                    SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(
                    SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
            ]),
        ];
}
