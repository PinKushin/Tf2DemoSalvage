using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 6: the cases the four seats found on <c>0291f6108</c>. (The window-on-a-seek's-clock tests went with the
/// per-seek clock, D270.)
/// </summary>
public sealed class AnimationReview6ConformanceTests
{
    /// <summary>
    /// **A TF weapon's `OnNewModel` question reads the state before its update** (R9, Fable 8; C5): `CTFWeaponBase::
    /// PostDataUpdate` runs `UpdateModelIndex` first (`tf_weaponbase.cpp:3455-3484`), whose `SetModelPointer` asks
    /// `OnNewModel`'s `ShouldInterpolate` with the new model set and before its own `UpdateVisibility`
    /// (<c>c_baseentity.cpp:1782-1791</c>, <c>c_baseanimating.cpp:1156-1158</c>) — so `IsVisible()` is still the update
    /// before's. A weapon drawn at 0 takes a new model before its latch at 14 and turns `kRenderNone` there: the latch,
    /// after that `UpdateVisibility`, refuses; `OnNewModel` found it visible and listed it. Asked of this update's pose it
    /// refused too. The control is `kRenderNone` at 0 as well: neither lists.
    /// </summary>
    [TestCase(RenderModes.Normal, true)]
    [TestCase(RenderModes.None, false)]
    public void OnTheListAt_AWeaponsNewModelBeforeItsLatch_IsAskedOfTheStateBefore(int modeAtZero, bool listed)
    {
        const string Before = "models/weapons/w_models/w_rocketlauncher.mdl";
        const string After = "models/weapons/w_models/w_shotgun.mdl";
        ScenePropTrack weapon = new(3, Before);

        weapon.Stamp(0);
        weapon.Add(0, new ScenePose { X = 0f, RenderMode = modeAtZero });
        weapon.Follow(After);
        weapon.Stamp(14);
        weapon.ModelSetBeforeLatch(14);
        weapon.OnNewModel([], 14, staticPropModel: false);
        weapon.Add(14, new ScenePose { X = 100f, RenderMode = RenderModes.None }, 14);

        _ = DemoTimeline.ForTracks([weapon]);

        weapon.OnTheListAt(14, weapon.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **A window's grid answers past its own decode end** (R6, Fable 4): a window's reads are the whole recording's
    /// (B876 "Window vs whole"), but its inputs are its own, so a vision replay reading past the window's last command
    /// indexed past them; inputs the window never decoded are none. Re-pointed by D270: it also asserted a reload's own
    /// clock past the decode end was the walk's, and a seek has no clock of its own now.
    /// </summary>
    [Test]
    public void InputsOf_ReadsPastTheWindowsDecodeEnd_AreNone()
    {
        int[] ticks = [.. Enumerable.Range(100, 400)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick < 300 ? tick : tick + 30,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)0.5f, (int?)0))]);

        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, 2, 16)!.Window(150, 151);

        window.LocalVision.ReadsThrough(450).ShouldBeGreaterThan(window.LocalVision.Reads, "the instrument: past the window's own reads");
        window.LocalVision.InputsOf(window.LocalVision.Reads + 5).Length.ShouldBe(0);
    }

    /// <summary>
    /// **A frame-reset toggle is asked once per frame, after every packet of it** (R10, GLM F1): `OnPreDataChanged` saves
    /// `m_bLastClientSideFrameReset` at the frame's first update (`PreDataUpdate` registers the event once,
    /// <c>c_baseentity.cpp:2153-2157</c>; <c>c_baseanimating.cpp:4756-4761</c>) and `OnDataChanged` runs from
    /// `ProcessOnDataChangedEvents` once the frame's packets are read (<c>cdll_client_int.cpp:2051-2067</c>, <c>:2194</c>),
    /// so it tests the frame's last `m_bClientSideAnimation` and toggle against the value before the frame
    /// (<c>c_baseanimating.cpp:5021-5028</c>). A locker server-animated at 100 (0.3); at 120 one packet toggles
    /// `m_bClientSideFrameReset` while still server-animated (0.6), a second flips it client-side. `ResetClientsideFrame`
    /// zeroes the cycle after the second's `SetCycle( m_flOldCycle )`: the clock is the reset's, from 0. Consumed by the
    /// first packet, the toggle was lost and the flip seeded 0.6. The control toggles nothing: a flip, 0.6.
    /// </summary>
    [TestCase(true, ClientClockStart.FrameReset, 0f)]
    [TestCase(false, ClientClockStart.Flip, 0.6f)]
    public void PropsAt_AFrameResetToggledWhileServerAnimatedThenFlippedInOneFrame_Resets(
        bool toggles, ClientClockStart start, float cycle)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [false, false, true],
            [1f, 1f, 1f],
            [false, toggles, toggles],
            (100, 1, [], 0.3f, null),
            (120, 1, [], 0.6f, null),
            (120, 1, [], null, null)));
        List<SceneProp> props = [];

        timeline.PropsAt(120, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        pose.ClockStart.ShouldBe(start);
        pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A later packet of the frame toggling back undoes the reset** (R10's ceiling, GLM F1): `OnDataChanged` runs once,
    /// after the frame's packets, and compares the frame's LAST `m_bClientSideFrameReset` against the value saved at its
    /// first `PreDataUpdate` (<c>c_baseanimating.cpp:5021-5028</c>, <c>:4756-4761</c>; <c>cdll_client_int.cpp:2052-2067</c>),
    /// so two toggles in one frame are none. A locker at 100, then two packets at 120: the first toggles, the second
    /// toggles back. Client-side throughout, the clock is the creation's; flipped client-side by the first packet, the flip
    /// seeds as if nothing toggled. Noted at the first packet, the reset stood and owned the clock. The control toggles
    /// nothing; the instrument leaves the toggle standing: a reset.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PropsAt_AFrameResetToggledAndBackInOneFrame_DoesNotReset(bool clientSideBefore)
    {
        ScenePose Drawn(bool first, bool second)
        {
            DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
                ["", "models/props_gameplay/resupply_locker.mdl"],
                [clientSideBefore, true, true],
                [1f, 1f, 1f],
                [false, first, second],
                (100, 1, [], 0.3f, null),
                (120, 1, [], 0.6f, null),
                (120, 1, [], null, null)));
            List<SceneProp> props = [];
            timeline.PropsAt(130, props);
            return props.ShouldHaveSingleItem().Pose;
        }

        ScenePose control = Drawn(first: false, second: false);
        ScenePose back = Drawn(first: true, second: false);

        Drawn(first: true, second: true).ClockStart.ShouldBe(ClientClockStart.FrameReset, "the instrument: a toggle that stands resets");
        back.ClockStart.ShouldBe(control.ClockStart);
        back.ClockStartSeconds.ShouldBe(control.ClockStartSeconds);
        back.Cycle.ShouldBe(control.Cycle);
    }

    /// <summary>
    /// **An update landing on a paused frame makes the members the wire's** (R5, Fable 3): `PreDataUpdate` restores every
    /// interpolated member to its last networked value (`Interp_RestoreToLastNetworked`, <c>c_baseentity.cpp:2164-2167</c>)
    /// and the update unpacks over it; the paused frames after it only move the origin and angles
    /// (<c>:2841-2849</c>). The crate of
    /// <see cref="AnimationReview5GroupBConformanceTests.PropsAt_AfterAPauseOffTheList_DrawsTheCycleTheLastInterpolatedFrameLeft"/>
    /// — 0 at 0, 0.5 at 10, paused 12 to 20 — with an update at 15 stating 0.7: at 25, still off the list (no latch since
    /// the unpause), it draws 0.7, not frame 11's 0.15. The control has no update in the pause: frame 11's 0.15.
    /// </summary>
    [TestCase(15, 0.7f)]
    [TestCase(null, 0.15f)]
    public void PropsAt_AnUpdateOnAPausedFrame_DrawsTheWiresMembers(int? arrival, float cycle)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Pause(12, paused: true);
        clock.Pause(20, paused: false);
        ScenePropTrack crate = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], ScenePropTrack.Tf2TickInterval),
            Clock = clock,
        };

        crate.Add(0, new ScenePose { Cycle = 0f }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        crate.ResetLatched(0);
        crate.Add(10, new ScenePose { Cycle = 0.5f }, 10, 10, 10, AnimationSent.Everything, predictable: false);

        if (arrival is { } at)
        {
            crate.Add(at, new ScenePose { Cycle = 0.7f }, at, at, at, AnimationSent.Everything, predictable: false);
        }

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([crate]).PropsAt(25d, props);

        crate.OffTheListAfterAPause(25).ShouldBeTrue("the instrument: no latch since the unpause");
        props.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A client-side-animated entity is back on the list for the first frame after a pause** (B920 lead's review, item
    /// 10): `UpdateClientSideAnimations` runs every frame after `InterpolateServerEntities`, paused or not
    /// (<c>cdll_client_int.cpp:2156</c>, <c>:2189</c>), and its `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )`
    /// (<c>c_baseanimating.cpp:5137-5145</c>) re-adds what the paused frame's `INTERPOLATE_STOP` removed
    /// (<c>c_baseentity.cpp:2832-2835</c>). Paused 12 to 20, no update after 10: at 25 the client-side crate is listed; the
    /// control, animated by the server, is still off the list.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void OffTheListAfterAPause_AClientSideAnimatedEntity_IsListedByItsPerFrameLatch(bool clientSide, bool off)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Pause(12, paused: true);
        clock.Pause(20, paused: false);
        ScenePropTrack crate = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], ScenePropTrack.Tf2TickInterval),
            Clock = clock,
            ClientSideAnimated = clientSide,
        };

        crate.Add(0, new ScenePose { Cycle = 0f }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        crate.Stamp(0);
        crate.Add(10, new ScenePose { X = 1f, Cycle = 0.5f }, 10, 10, 10, AnimationSent.Everything, predictable: false);
        crate.Stamp(10);

        crate.OffTheListAfterAPause(25).ShouldBe(off);
    }

    /// <summary>
    /// **A parent's latch walks a higher-index child as of the parent's own packet** (R9's child-walk half, Fable 8):
    /// `CL_ProcessPacketEntities` (engine.dll x64 <c>0x180089550</c>) finishes one packet — its `PostDataUpdate`s, then its
    /// `NotifyShouldTransmit`s — before the next is read, and inside a packet a higher index has decoded only its draw flag
    /// when a lower one latches. A `kRenderNone` mover at 5 and a crate at 6 hanging from it, `EF_NODRAW` at 10; at 40 the
    /// first packet moves the mover (its latch asks `ShouldInterpolate`, <c>c_baseentity.cpp:2829</c>) and a second shows
    /// the crate. The mover's latch saw the crate still hidden: not listed. Walked as the tick's newest update left it, the
    /// crate was visible and listed the mover. The control shows the crate in the first packet: listed. **And a lower index
    /// the same** (mover at 7): its later packet's update has not been read at the mover's latch, which read it as the
    /// tick's newest.
    /// </summary>
    [TestCase(5, true, false)]
    [TestCase(5, false, true)]
    [TestCase(7, true, false)]
    [TestCase(7, false, true)]
    public void OnTheListAt_AChildShownInALaterPacketOfTheParentsTick_IsWalkedAsThePacketBefore(int moverSlot, bool shownLater, bool listed)
    {
        const int NoDraw = 0x020;
        byte[] demo = Siblings(
            moverSlot,
            (10, 0f, 2f, NoDraw),
            (40, 10f, shownLater ? null : 2f, 0),
            (40, null, shownLater ? 2f : null, 0),
            (60, null, null, 0));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == moverSlot);

        timeline.LocalVision.ReadsThrough(40).ShouldBe(timeline.LocalVision.ReadsThrough(39) + 2, "the instrument: two packets at 40");
        mover.OnTheListAt(41, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// A `kRenderNone` mover at <paramref name="mover"/> and a crate at 6 parented to it, one packet per frame — two frames
    /// may share a tick: each frame the mover's X and the crate's X (null leaves either out) and the crate's `m_fEffects`.
    /// </summary>
    private static byte[] Siblings(int mover, params (int Tick, float? MoverX, float? CrateX, int CrateEffects)[] frames)
    {
        const int Crate = 6;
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

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0,
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/a.mdl"], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < frames.Length; index++)
        {
            bool entering = index == 0;

            DecodedEntity Prop(int slot, float x, int parent, int renderMode, int effects) => new(
                slot,
                0,
                SerialNumber: Serial,
                entering ? EntityUpdateType.Enter : EntityUpdateType.Delta,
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

            if (frames[index].MoverX is { } moverX)
            {
                entities.Add(Prop(mover, moverX, NoParent, RenderModes.None, 0));
            }

            if (frames[index].CrateX is { } crateX)
            {
                entities.Add(Prop(Crate, crateX, mover | (Serial << 11), RenderModes.Normal, frames[index].CrateEffects));
            }

            // A packet lists its entities in index order.
            entities.Sort((left, right) => left.EntityIndex.CompareTo(right.EntityIndex));
            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, frames[index].Tick, new PacketEntitiesMessage(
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
}
