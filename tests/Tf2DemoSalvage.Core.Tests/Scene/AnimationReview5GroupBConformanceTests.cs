using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 5, group B and group A's leftovers: every stamp of the client's clock evaluated on the frame's own clock,
/// two latches at one simulation time, facts per packet, and the paths review 5 found untested.
/// </summary>
public sealed class AnimationReview5GroupBConformanceTests
{
    /// <summary>The recording's `svc_ServerInfo` interval, a float, as every stamp multiplies by it.</summary>
    private const double Interval = (float)ScenePropTrack.Tf2TickInterval;

    /// <summary>
    /// **A creation's stamp is `gpGlobals->curtime` at the frame that created it, and is named a creation** (C1, Sonnet 4;
    /// <c>c_baseanimating.cpp:5480-5525</c>): a prop created client-side at 100, updated every tick to 260. Re-pointed at
    /// the playthrough by D270 — it asserted the stamp on a reload's own clock, which a seek no longer has.
    /// </summary>
    [Test]
    public void PropsAt_ACreation_StampsAndNamesItOnThePlaythroughsClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        pose.AnimationStartSeconds.ShouldBe(timeline.Clock.CurTickAt(100) * Interval);
        pose.ClockStart.ShouldBe(ClientClockStart.Creation);
    }

    /// <summary>
    /// **A flip's stamp is the flip frame's curtime** (C1): server-animated 100 to 196, flipped to client-side at 197, so
    /// its stamp is the client's curtime there (<see cref="ScenePropTrack.StampAt"/>). Re-pointed at the playthrough by
    /// D270 — it asserted the stamp on a reload's own clock.
    /// </summary>
    [Test]
    public void PropsAt_AFlip_StartsItsClockAtTheFlipFramesCurtime()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 197))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;

        played.ClockStart.ShouldBe(ClientClockStart.Flip);
        played.ClockStartSeconds.ShouldBe(timeline.Clock.CurTickAt(197) * Interval);
    }

    /// <summary>
    /// **A rate change's stamp is the curtime of the frame that read it** (C1): server-animated 100 to 149, flipped at 150
    /// and its rate raised from 1 to 2 at 170, so the clock has played rate 1 from the flip to 170 and rate 2 since. Re-pointed
    /// at the playthrough by D270 — it asserted one reload read loop drawing both at that loop's curtime.
    /// </summary>
    [Test]
    public void PropsAt_ARateChange_PlaysFromTheFrameThatReadIt()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 150))],
            [.. ticks.Select(tick => (float?)(tick >= 170 ? 2f : 1f))],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;

        played.PlayedSeconds!.Value.ShouldBe((170 * Interval) - played.FlipAnimTimeSeconds, 1e-9);
    }

    /// <summary>
    /// **Each latch of one tick asks under the model the update before it left** (C5): a crate with no model yet at 0
    /// (hidden by `kRenderNone`), then two packets at 14 — the first turning it `kRenderNormal` with still no model, the
    /// second setting its model. The second's `PostDataUpdate` latches before its `ValidateModelIndex` sets the model
    /// (<c>c_baseentity.cpp:2579-2609</c>), so its `ShouldInterpolate` meets <c>!GetModel()</c> and refuses (<c>:3034</c>);
    /// the first refuses too, under 0's. With the tick's facts stamped once, the second saw its own model and listed the
    /// crate. The control gives 0 the model: the second latch then lists, as `IsVisible()` holds under the first's state.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void OnTheListAt_TheSecondLatchOfATickUnderTheFirstsModel_IsAskedOfIt(bool modelAtZero, bool listed)
    {
        const string Crate = "models/props/crate.mdl";
        ScenePropTrack track = new(3, modelAtZero ? Crate : string.Empty);

        track.Stamp(0);
        track.Add(0, new ScenePose { X = 0f, RenderMode = RenderModes.None });
        track.Stamp(14);
        track.Add(14, new ScenePose { X = 100f }, 13);
        track.Follow(Crate);
        track.Stamp(14);
        track.Add(14, new ScenePose { X = 200f }, 14);

        _ = DemoTimeline.ForTracks([track]);

        track.FactsAt(14).ModelPath.ShouldBe(Crate, "the instrument: the tick's facts are the second packet's");
        track.OnTheListAt(14, track.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **`OnNewModel` asks its own `ShouldInterpolate`** (C5; <c>c_baseanimating.cpp:1156-1158</c>): a mover with no model
    /// at 0 and a visible crate hanging from it; at 14 the mover's update latches and then sets its model. The latch asks
    /// under 0's state and stops at <c>!GetModel()</c> (<c>c_baseentity.cpp:3034</c>); `OnNewModel` runs inside
    /// `SetModelPointer` once the model is set (<c>:1782-1791</c>), passes that clause, finds `IsVisible()` false (no render
    /// handle yet: `UpdateVisibility` comes after it) and walks to the crate, which is visible — listed. Asked as the latch
    /// it was not. The control is the same mover with nothing hanging from it.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void OnTheListAt_ANewModelWithAVisibleChild_ListsTheParent(bool childHangs, bool listed)
    {
        const string Crate = "models/props/crate.mdl";
        ScenePropTrack child = new(2, Crate) { AttachedTo = childHangs ? 5 : null };
        ScenePropTrack mover = new(5, string.Empty);

        child.Stamp(0);
        child.Add(0, new ScenePose { X = 0f });
        mover.Stamp(0);
        mover.Add(0, new ScenePose { X = 0f });
        mover.Follow(Crate);
        mover.Stamp(14);
        mover.Add(14, new ScenePose { X = 100f }, 14);
        mover.OnNewModel([], 14, staticPropModel: false);

        _ = DemoTimeline.ForTracks([child, mover]);

        mover.OnTheListAt(14, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **Every track's oldest kept listing is answered before any track is trimmed** (C5, A4's pre-pass in
    /// `Builder.Trim`): a `kRenderNone` mover at slot 7 latches at 40 and is silent after; a crate hanging from it at slot
    /// 6 is visible at 40 and hidden (`EF_NODRAW`) from 41. The mover's listing at 40 walks to the crate
    /// (<c>c_baseentity.cpp:3038-3045</c>), which — a lower index, already post-updated — is seen as 40 left it: visible,
    /// listed. The first checkpoint whose cut reaches 40 (42, cut 41) already drops the crate's 40 — two packets at 41 put
    /// two keyframes behind the cut — so trimmed first, the crate would answer for its 41 and the mover would fall off the
    /// list in the window. The whole timeline is the control.
    /// </summary>
    [Test]
    public void Window_AListingWhoseChildTheTrimDropped_StaysListed()
    {
        const int NoDraw = 0x020;
        byte[] demo = MoverAndCrate(
            (10, 0f, 2f, 0),
            (40, 10f, 3f, 0),
            (41, null, 4f, NoDraw),
            (41, null, 4.5f, NoDraw),
            (42, null, 5f, NoDraw),
            (44, null, 6f, NoDraw),
            (60, null, 7f, NoDraw));
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: 1)!;
        DemoTimeline window = checkpoints.Window(45, 46);
        ScenePropTrack wholeMover = whole.Props.Single(track => track.EntityIndex == MoverSlot);
        ScenePropTrack mover = window.Props.Single(track => track.EntityIndex == MoverSlot);

        window.Props.Single(track => track.EntityIndex == CrateSlot).Keyframes.Select(keyframe => keyframe.Tick)
            .ShouldNotContain(40, "the instrument: the trim dropped the crate's 40");
        wholeMover.OnTheListAt(45, wholeMover.Interpolation).ShouldBeTrue("the control: listed at 40 through the crate");
        mover.OnTheListAt(45, mover.Interpolation).ShouldBeTrue();
    }

    /// <summary>
    /// **The walk does not pass through a dormant child** (B5, Sonnet 6): `SHOULDTRANSMIT_END` unlinks it
    /// (<c>c_baseentity.cpp:2116-2122</c>), and only its own `PostDataUpdate` links it again. A `kRenderNone` mover at 7, a
    /// crate at 6 hanging from it, and a visible box at 5 hanging from the crate; the crate leaves the PVS at 30 and the
    /// mover latches at 40, with the crate not in that packet. The box is visible, but nothing links it to the mover any
    /// more: not listed. The control keeps the crate in the PVS at 30 (hidden by `EF_NODRAW`, so not visible itself): the
    /// walk reaches the box through it and lists the mover.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void OnTheListAt_AParentWhoseChildIsDormant_DoesNotReachThroughIt(bool crateLeaves, bool listed)
    {
        const int NoDraw = 0x020;
        byte[] demo = Family(
            grandchild: true,
            (10, 0f, 2f, 0, false),
            (30, null, crateLeaves ? null : 2f, NoDraw, crateLeaves),
            (40, 10f, null, 0, false),
            (60, null, null, 0, false));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == MoverSlot);

        mover.OnTheListAt(41, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **A dormant child a lower index re-links in the same packet is walked, hidden** (B5's untested path): entities'
    /// `PostDataUpdate`s run in index order before any `NotifyShouldTransmit` (`CL_ProcessPacketEntities`, engine.dll x64
    /// <c>0x180089550</c>), so the crate at 6, re-entering at 40, links itself under the mover again before the mover at 7
    /// latches — still dormant, so hidden. The walk passes through it to the visible box at 5 and lists the mover. The
    /// control is the crate left out at 40: unlinked since 30, the walk stops, not listed.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void OnTheListAt_ADormantChildALowerIndexRelinksInThePacket_IsWalked(bool crateReenters, bool listed)
    {
        byte[] demo = Family(
            grandchild: true,
            (10, 0f, 2f, 0, false),
            (30, null, null, 0, true),
            (40, 10f, crateReenters ? 2f : null, 0, false),
            (60, null, null, 0, false));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == MoverSlot);

        mover.OnTheListAt(41, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **A child leaving the PVS in the parent's own packet is still linked and visible at the parent's latch** (B876
    /// review 6, R4, Sonnet 4): `CL_ProcessPacketEntities` (engine.dll x64, PE stamp <c>0x6AC41507</c>,
    /// <c>0x180089550</c>) runs every `PostDataUpdate` before the loop that calls `NotifyShouldTransmit(
    /// SHOULDTRANSMIT_END )`, where `SetDormant( true )` hides the child and `UnlinkFromHierarchy` unlinks it
    /// (<c>c_baseentity.cpp:2116-2122</c>); a leaving entity carries no data, so it gets no `PostDataUpdate` of its own. A
    /// `kRenderNone` mover at 7 latches at 40 while the visible crate at 6 hanging from it leaves in that packet: the walk
    /// reaches the crate as 10 left it, visible — listed. The control is the crate leaving at 30, a packet before: unlinked.
    /// </summary>
    [TestCase(40, true)]
    [TestCase(30, false)]
    public void OnTheListAt_AChildLeavingInTheParentsPacket_IsWalkedAsItWas(int leaves, bool listed)
    {
        byte[] demo = Family(
            grandchild: false,
            (10, 0f, 2f, 0, false),
            (30, null, leaves == 30 ? null : 2f, 0, leaves == 30),
            (40, 10f, null, 0, leaves == 40),
            (60, null, null, 0, false));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == MoverSlot);

        mover.OnTheListAt(41, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **On SourceTV a later packet's latch walks through a child a leave unlinked** (B891 round 10, Sonnet, Fable):
    /// the crate at 6 leaves the PVS at 30, unlinked from the mover at 7 (<c>c_baseentity.cpp:2116-2122</c>); the box
    /// at 5 hangs from the crate and updates in every packet. Tick 40 holds two packets, the box's, then the mover's,
    /// whose latch walks its move children (<c>:3040-3050</c>). On a point-of-view recording the crate stays unlinked:
    /// not listed. On SourceTV the frames between ran `FixupMovmentParents` (<c>hltvcamera.cpp:494-517</c>), which
    /// relinked the crate, dormant: not visible itself, but walked to the visible box — listed. The control keeps the
    /// crate. **A leave in the first packet of 40 instead** (round 11, Sonnet) has no frame between to relink it, so
    /// even on SourceTV the mover's latch finds the crate unlinked: not listed.
    /// </summary>
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    [TestCase(false, false, true)]
    [TestCase(true, true, false, true)]
    public void ShouldInterpolateAt_ALaterPacketOverAChildALeaveUnlinked_WalksItOnlyOnSourceTv(
        bool crateLeaves, bool sourceTv, bool listed, bool inTheFirstPacket = false)
    {
        bool leavesAt30 = crateLeaves && !inTheFirstPacket;
        byte[] demo = Family(
            sourceTv,
            grandchild: true,
            [
                (10, 0f, 2f, 0, false),
                (30, null, leavesAt30 ? null : 2f, 0, leavesAt30),
                (40, null, null, 0, inTheFirstPacket),
                (40, 10f, null, 0, false),
                (60, null, null, 0, false),
            ]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == MoverSlot);

        (timeline.IsSourceTv, timeline.LocalVision.ReadsThrough(40) - timeline.LocalVision.ReadsThrough(39))
            .ShouldBe((sourceTv, 2), "the instrument: the recording, and two packets at 40");
        mover.ShouldInterpolateAt!(40, null).ShouldBe(listed);
    }

    /// <summary>
    /// **A holstered entity re-entering the PVS is still dormant at its latch** (B876 review 6, R7, Fable 5): dormancy is
    /// the PVS (`SetDormant`, `NotifyShouldTransmit`), not `!IsDrawn` without `EF_NODRAW`. The crate at 6 is `EF_NODRAW` at
    /// 10, leaves the PVS at 30 and re-enters at 40 with the flag cleared; its re-entry latch runs before
    /// `SHOULDTRANSMIT_START` (engine.dll <c>0x180089550</c>), so `IsVisible()` is false and, with nothing hanging from it,
    /// it is not listed. Read off `Hidden` and the flag, the left pose kept `EF_NODRAW` and was taken as drawn-off rather
    /// than dormant: listed. The control stays in the PVS at 30 and clears the flag at 40: visible at the latch, listed.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void OnTheListAt_AHolsteredEntityReenteringThePvs_IsAskedWhileDormant(bool leaves, bool listed)
    {
        const int NoDraw = 0x020;
        byte[] demo = Family(
            grandchild: false,
            (10, 0f, 2f, NoDraw, false),
            (30, null, leaves ? null : 2f, NoDraw, leaves),
            (40, null, 3f, 0, false),
            (60, null, null, 0, false));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack crate = timeline.Props.Single(track => track.EntityIndex == CrateSlot);

        crate.OnTheListAt(41, crate.Interpolation).ShouldBe(listed);
    }

    private const int MoverSlot = 7;

    private const int CrateSlot = 6;

    /// <summary>
    /// A `kRenderNone` mover at <see cref="MoverSlot"/> and a crate parented to it at <see cref="CrateSlot"/>: each frame
    /// the mover's X (null leaves it out of the packet), the crate's X and its `m_fEffects`.
    /// </summary>
    private static byte[] MoverAndCrate(params (int Tick, float? MoverX, float CrateX, int CrateEffects)[] frames) =>
        Family(grandchild: false, [.. frames.Select(frame => (frame.Tick, frame.MoverX, (float?)frame.CrateX, frame.CrateEffects, false))]);

    /// <summary>
    /// **A packet without `svc_PacketEntities` relinks nothing** (B891 round 12, Fable): only a read holding one runs
    /// `CL_ReadPreserveEnt` (engine.dll <c>0x1800a4b90</c>) and the `PostDataUpdate`s, and a point-of-view recording
    /// holds such packets (13 on `tf2-2007-build3258-spec-pov-cp_granary`, probe `packets-without-entities`). The
    /// crate leaves at 30; a packet at 35 holds only a `net_Tick`, and the mover's packet comes at 40. The build's
    /// grid names 40 as the read that relinks what the leave unlinked. The control adds a packet at 35 holding an
    /// empty delta: 35. **A window opened at a checkpoint** (round 13, Sonnet), ending at 32 with the leave inside it
    /// and the relink past it, names the same read: it is handed the recording's list (`EndFacts.EntityReads`).
    /// </summary>
    [TestCase(false, 40, false)]
    [TestCase(true, 35, false)]
    [TestCase(false, 40, true)]
    [TestCase(true, 35, true)]
    public void Build_APacketWithoutEntitiesAfterALeave_IsNotTheRelink(bool entities, int relinks, bool windowed)
    {
        byte[] demo = Family(
            sourceTv: false,
            grandchild: false,
            [(10, 0f, 2f, 0, false), (30, null, null, 0, true), (40, 10f, null, 0, false), (60, null, null, 0, false)],
            (35, entities));
        LocalVisionHistory grid = windowed
            ? DemoTimeline.Checkpoints.Walk(demo, 2, 16).ShouldNotBeNull().Window(31, 32).LocalVision
            : DemoTimeline.Build(demo).LocalVision;

        LocalVisionHistory.RelinkAfter(grid, 30, grid.ReadsThrough(30)).ShouldNotBeNull().Tick.ShouldBe(relinks);
    }

    private const int GrandchildSlot = 5;

    /// <summary>
    /// <see cref="MoverAndCrate"/> with the crate left out of a frame (null), sent out of the PVS (<c>Leaves</c>), and,
    /// with <paramref name="grandchild"/>, a visible box at slot 5 hanging from the crate in every frame.
    /// </summary>
    private static byte[] Family(
        bool grandchild, params (int Tick, float? MoverX, float? CrateX, int CrateEffects, bool Leaves)[] frames) =>
        Family(sourceTv: false, grandchild, frames);

    /// <summary>
    /// The family above, recorded through SourceTV or not (`svc_ServerInfo`'s `is_hltv`), with, at
    /// <paramref name="extra"/>, a packet holding a `net_Tick` and, if it says so, an empty entity delta.
    /// </summary>
    private static byte[] Family(
        bool sourceTv,
        bool grandchild,
        (int Tick, float? MoverX, float? CrateX, int CrateEffects, bool Leaves)[] frames,
        (int Tick, bool Entities)? extra = null)
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                    new SendProperty(SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Int, "moveparent", 1, string.Empty, 0f, 0f, 21, 0),
                    new SendProperty(SendPropType.Int, "m_nRenderMode", 1, string.Empty, 0f, 0f, 8, 0),
                    new SendProperty(SendPropType.Int, "m_fEffects", 1, string.Empty, 0f, 0f, 10, 0),
                ]),
                new SendTable("DT_DynamicProp", NeedsDecoder: true,
                    [new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0)]),
            ],
            [new ServerClass(0, "CDynamicProp", "DT_DynamicProp")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(1));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(0);
        const int Serial = 3;
        const int NoParent = (1 << 21) - 1;

        // One player slot, so the family's slots 5 to 7 stay entities, as without a ServerInfo; a packet after one is
        // written at its protocol (`PacketAfter`).
        ServerInfoMessage? info = sourceTv ? SyntheticViews.ServerInfo(1, true) : null;

        DemoCommand Send(int tick, INetMessage message) => info is { } server
            ? SyntheticDemo.PacketAfter(server, tick, message)
            : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, message);

        List<DemoCommand> commands =
        [
            .. info is { } signon
                ? new[] { SyntheticDemo.SignonFull(), SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, signon) }
                : [],
            Send(0, SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/a.mdl"], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < frames.Length; index++)
        {
            int frame = index;

            if (extra is { } bare && index > 0 && frames[index - 1].Tick < bare.Tick && bare.Tick < frames[index].Tick)
            {
                commands.Add(Send(bare.Tick, new NetTickMessage(bare.Tick, 0, 0)));

                if (bare.Entities)
                {
                    commands.Add(Send(bare.Tick, new PacketEntitiesMessage(
                        64, true, frames[index - 1].Tick, false, 0, 0, false, System.ReadOnlyMemory<byte>.Empty)));
                }
            }

            DecodedEntity Prop(int slot, float x, int parent, int renderMode, int effects) => new(
                slot,
                0,
                SerialNumber: Serial,
                frame == 0 || (slot == CrateSlot && frames[frame - 1].Leaves) ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                [
                    .. new (string Name, PropertyValue Value)[]
                    {
                        ("m_nModelIndex", PropertyValue.FromInt(1)),
                        ("m_vecOrigin", PropertyValue.FromVectorXY(x, 0f)),
                        ("m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
                        ("moveparent", PropertyValue.FromInt(parent)),
                        ("m_nRenderMode", PropertyValue.FromInt(renderMode)),
                        ("m_fEffects", PropertyValue.FromInt(effects)),
                    }
                    .Select(property =>
                    {
                        int at = flat.ToList().FindIndex(candidate => candidate.Property.Name == property.Name);
                        return new DecodedProperty(at, flat[at], property.Value);
                    })
                    .OrderBy(property => property.Index),
                ]);

            List<DecodedEntity> entities = [];

            if (grandchild)
            {
                entities.Add(Prop(GrandchildSlot, 1f, CrateSlot | (Serial << 11), RenderModes.Normal, 0));
            }

            if (frames[index].Leaves)
            {
                entities.Add(new DecodedEntity(CrateSlot, 0, SerialNumber: Serial, EntityUpdateType.Leave, []));
            }
            else if (frames[index].CrateX is { } crateX)
            {
                entities.Add(Prop(CrateSlot, crateX, MoverSlot | (Serial << 11), RenderModes.Normal, frames[index].CrateEffects));
            }

            if (frames[index].MoverX is { } moverX)
            {
                entities.Add(Prop(MoverSlot, moverX, NoParent, RenderModes.None, 0));
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(Send(frames[index].Tick, new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: index > 0,
                DeltaFromTick: index > 0 ? frames[index - 1].Tick : null,
                BaselineIndex: false,
                UpdatedEntries: entities.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>
    /// **An origin a refused latch changed is armed, not interpolated** (B1, Fable 2): `Interp_Interpolate` runs only for
    /// a listed entity (`ProcessInterpolatedList`), and a latch whose `ShouldInterpolate` refuses lists nothing
    /// (<c>c_baseentity.cpp:2829</c>). A sentry visible at 0, moved at 10 (listed, and turned `kRenderNone` by that
    /// update), moved again at 60 — a latch asked under 10's `kRenderNone`, refused — then resized at 62 by a refused
    /// latch too. The resize asks whether anything still interpolated on frame 61 (<c>:2925-2928</c>): the origin's 60
    /// change was never interpolated and 10's has long settled, so nothing did — element 0 keeps its live 0.8. Counted as
    /// interpolating from its change, the origin kept the sentry listed and the reset's 0.4 drew. The control leaves 10
    /// visible: 60 lists, the origin interpolates on 61, 0.4.
    /// </summary>
    [TestCase(RenderModes.None, 0.8f)]
    [TestCase(RenderModes.Normal, 0.4f)]
    public void At_AnOriginARefusedLatchChanged_DoesNotKeepTheEntityListed(int modeFromTen, float weight)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent sent = new(0, System.UInt128.One << 3);

        track.Add(0, AnimationReview3ConformanceTests.Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, AnimationReview3ConformanceTests.Layered(first) with { X = 1f, RenderMode = modeFromTen }, 10, 10, null, sent, predictable: false);
        track.Add(60, AnimationReview3ConformanceTests.Layered(first) with { X = 2f, RenderMode = modeFromTen }, 60, 10, null, sent, predictable: false);
        track.Add(
            62,
            AnimationReview3ConformanceTests.Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) with { X = 2f, RenderMode = modeFromTen },
            60, 62, null, sent, predictable: false);
        _ = DemoTimeline.ForTracks([track]);

        track.At(62)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(weight);
    }

    /// <summary>
    /// **An entity a pause took off the list draws its live members, not the wire's** (B2, Sonnet 3, Gemini 5): a crate's
    /// cycle 0 at 0 and 0.5 at 10; the server pauses at 12 and resumes at 20. Frame 11, the last interpolated one, aims at
    /// 3: 0.15. Each paused frame calls `MoveToLastReceivedPosition` (origin and angles only) and answers
    /// `INTERPOLATE_STOP` (<c>c_baseentity.cpp:2841-2849</c>), which leaves `m_flCycle` as frame 11 set it and takes the
    /// crate off the list (<c>:2927</c>) until its next latch. So at 25, with no latch since, it draws 0.15. Drawn from the
    /// stated pose it was the wire's 0.5. The control is frame 11 itself.
    /// </summary>
    [TestCase(11d, 0.15f)]
    [TestCase(25d, 0.15f)]
    public void PropsAt_AfterAPauseOffTheList_DrawsTheCycleTheLastInterpolatedFrameLeft(double at, float cycle)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Pause(12, paused: true);
        clock.Pause(20, paused: false);
        ScenePropTrack crate = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], Interval),
            Clock = clock,
        };

        crate.Add(0, new ScenePose { Cycle = 0f }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        crate.ResetLatched(0);
        crate.Add(10, new ScenePose { Cycle = 0.5f }, 10, 10, 10, AnimationSent.Everything, predictable: false);

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([crate]).PropsAt(at, props);

        crate.At(11)!.Value.Cycle.ShouldBe(0.15f, 1e-4f, "the instrument: the cycle interpolates");
        crate.OffTheListAfterAPause(25).ShouldBeTrue("the instrument: the pause took it off the list");
        props.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A re-entering entity latches while still dormant** (B5, Sonnet 5): `CL_ProcessPacketEntities` (engine.dll x64,
    /// PE stamp <c>0x6AC41507</c>, <c>0x180089550</c>, <em>disassembly</em>) calls every entity's `PostDataUpdate` first
    /// (the `CL_CallPostDataUpdates` loop, vtable +0x38) and only then walks the entity list, calling
    /// `NotifyShouldTransmit( SHOULDTRANSMIT_START )` (+0x18 with 0) for a dormant one the frame holds — which is where
    /// `SetDormant( false )` and its `UpdateVisibility` run (<c>c_baseentity.cpp:2082-2087</c>). So the latch's
    /// `ShouldInterpolate` meets `IsVisible()` false (`ShouldDraw() &amp;&amp; !IsDormant()`, <c>:1421</c>) and, with
    /// nothing hanging from it, lists nothing. A locker updated at 10, out of the PVS at 20, back at 30: off the list at 31.
    /// The control leaves it in the PVS at 20 (a plain update): 30's latch lists it.
    /// </summary>
    [TestCase(EntityUpdateType.Leave, false)]
    [TestCase(EntityUpdateType.Delta, true)]
    public void OnTheListAt_ALatchAtAPvsReentry_IsAskedWhileDormant(EntityUpdateType at20, bool listed)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            animationLag: 0,
            [EntityUpdateType.Enter, EntityUpdateType.Delta, at20, at20 == EntityUpdateType.Leave ? EntityUpdateType.Enter : EntityUpdateType.Delta],
            (0, 1, [], 0.1f, null),
            (10, 1, [], 0.2f, null),
            (20, 1, [], 0.3f, null),
            (30, 1, [], 0.4f, null)));
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();

        track.OnTheListAt(31, track.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **Two latches sharing one simulation time keep only the second** (C4): `NoteChanged` calls
    /// <c>AddToHead( changetime, m_pValue, true )</c> (<c>interpolatedvar.h:649</c>), whose flush removes every head entry
    /// with <c>changetime + 0.0001 &gt; changeTime</c> (<c>:701-712</c>) — the first latch's entry at 14 included. So the
    /// history `GetInterpolationInfo` walks (<c>:815-879</c>) is 0@0, 200@14, never 100@14: at 14 the target is 6, and the
    /// walk brackets 0@0 and 200@14, 200 × 6/14. Group A's note that the engine brackets the older of two entries at one
    /// changetime read the walk without the flush before it. The control is the first packet stamped 13, which no flush
    /// removes: 100 × 6/13.
    /// </summary>
    [TestCase(14, 200f * 6f / 14f)]
    [TestCase(13, 100f * 6f / 13f)]
    public void PropsAt_TwoLatchesAtOneSimulationTime_BracketsTheSecond(int firstSimulationTime, float expected)
    {
        ScenePropTrack track = new(3, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f });
        track.Add(14, new ScenePose { X = 100f }, firstSimulationTime);
        track.Add(14, new ScenePose { X = 200f }, 14);

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([track]).PropsAt(14d, props);

        props.ShouldHaveSingleItem().Pose.X.ShouldBe(expected, 1e-4f);
    }
}
