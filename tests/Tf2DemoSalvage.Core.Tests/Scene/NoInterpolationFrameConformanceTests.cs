using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `IsNoInterpolationFrame()` holds from the update that toggled the parity until the entity's NEXT update (B880 review 3).
/// </summary>
/// <remarks>
/// **The engine's test is update-scoped**: `IsNoInterpolationFrame()` is `m_ubOldInterpolationFrame !=
/// m_ubInterpolationFrame` (`c_baseentity.h:2164-2167`), and the old is copied only in `PreDataUpdate`
/// (`c_baseentity.cpp:2198`) — so it is true from the update that changed the networked parity until that entity's next
/// update arrives, however many frames lie between. `CheckForSequenceChange` reads it as `!bInterpolate`
/// (`c_baseanimating.cpp:1832`, `sequence_Transitioner.cpp:43-47`). Each case below states which update is the newest at
/// the tick read, and the expected value follows from that alone.
/// </remarks>
public sealed class NoInterpolationFrameConformanceTests
{
    /// <summary>Entity slot the synthetic prop occupies.</summary>
    private const int Prop = 9;

    /// <summary>Seconds per tick for the player demos.</summary>
    private const float Interval = 0.015f;

    /// <summary>
    /// A prop toggled at 660, updated again at 1320 with the same parity: at 1000 the newest update is 660's, which
    /// toggled (true); at 1320 the newest is 1320's, which did not (false); at 300 the newest is the entering one (false).
    /// </summary>
    [Test]
    public void At_APropBetweenItsTogglingUpdateAndItsNext_IsANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            clientSideAnimation: false,
            (Tick: 0, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 0),
            (Tick: 660, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 1),
            (Tick: 1320, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.At(300d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("the entering update carries no change");
        track.At(660d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("660's update toggled the parity");
        track.At(1000d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("no update since 660's");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update restated the parity");
    }

    /// <summary>
    /// A player toggled at 100, not in the packet at 200, updated with the same parity at 300 (a bystander keeps every
    /// packet carrying a player): true at 100 and 200, false at 300.
    /// </summary>
    [Test]
    public void PlayersAt_APlayerBetweenItsTogglingUpdateAndItsNext_IsANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1), new(200, false, null), new(300, true, 1)));

        Subject(timeline, 0).NoInterpolationFrame.ShouldBeFalse("the entering update carries no change");
        Subject(timeline, 100).NoInterpolationFrame.ShouldBeTrue("100's update toggled the parity");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeTrue("the packet at 200 did not update this player");
        Subject(timeline, 300).NoInterpolationFrame.ShouldBeFalse("300's update restated the parity");
    }

    /// <summary>
    /// **A later update that OMITS the parity ends the frame too** (B880 review 4, Fable): toggled at 100, then at 200 a
    /// position-only delta. The update's `PreDataUpdate` copies the old value (`c_baseentity.cpp:2198`) whatever fields it
    /// carries, so `IsNoInterpolationFrame()` is false at 200. A copy made only when the parity is sent keeps 100's answer.
    /// </summary>
    [Test]
    public void PlayersAt_ALaterUpdateOmittingTheParity_IsNotANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1), new(200, true, null)));

        Subject(timeline, 100).NoInterpolationFrame.ShouldBeTrue("the control: 100's update toggled the parity");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeFalse("200's update moved the player and kept the parity");
    }

    /// <summary>
    /// **A toggle on an update the player loop skips still advances the old value** (B880 review 4, Fable and the cavecrew
    /// reviewer): at 100 a full packet restates the player with parity 1 and no origin, so the loop's origin guard skips it
    /// that packet; at 200 a delta places it again without the parity. The engine ran `PreDataUpdate` at 100 and again at
    /// 200 (`c_baseentity.cpp:2198`), so 200's frame is not a no-interpolation one. A parity history advanced only where
    /// the loop reaches compared 200's 1 against 0's 0 and flagged it.
    /// </summary>
    [Test]
    public void PlayersAt_AToggleOnAnUpdateTheLoopSkips_DoesNotFlagTheNextUpdate()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1, UnplacedFull: true), new(200, true, null)));

        timeline.PlayersAt(100).ShouldNotContain(
            player => player.EntityIndex == 1, "the control on the skip: no origin at 100, so no frame");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeFalse("200's update copied 100's parity as the old value");
    }

    /// <summary>
    /// **The same for a prop: a toggle on an update `RecordProp` returns early for** (B880 review 4): at 660 a full packet
    /// restates the prop with parity 1 and no origin or parent, so no pose is recorded; at 1320 a delta places it with
    /// parity 1. The engine's `PreDataUpdate` ran at 660, so 1320's pose is not flagged. A parity kept on the track, past
    /// those returns, compared 1320's 1 against 0's 0.
    /// </summary>
    [Test]
    public void At_APropToggledOnAnUpdateWithNoPose_IsNotFlaggedAtItsNextUpdate()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            new HashSet<int> { 660 }, (Tick: 0, NoInterp: 0), (Tick: 660, NoInterp: 1), (Tick: 1320, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.Keyframes.ShouldNotContain(
            frame => frame.Tick == 660, "the control on the early return: 660 recorded no pose");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update copied 660's parity");
    }

    /// <summary>
    /// **A `Leave` copies nothing** (B880 review 5): entered with parity 0, toggled to 1 by a delta, then left. A `Leave`
    /// runs only `NotifyShouldTransmit( SHOULDTRANSMIT_END )` (`c_baseentity.cpp:2073-2134`), no `PreDataUpdate`, so
    /// `IsNoInterpolationFrame()` still holds after it; the next delta, omitting the parity, copies 1 over 1 (`:2198`).
    /// </summary>
    [Test]
    public void IsNoInterpolationFrame_AfterALeave_HoldsUntilTheNextDataUpdate()
    {
        EntityStateTable table = new(EntityBaselines.None);

        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, [Parity(0)]));
        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Delta, [Parity(1)]));
        table.TryGet(Prop, out EntityState? state).ShouldBeTrue();
        state.IsNoInterpolationFrame().ShouldBeTrue("the control: the delta toggled 0 to 1");

        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Leave, []));
        state.IsNoInterpolationFrame().ShouldBeTrue("a Leave runs no PreDataUpdate");

        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Delta, []));
        state.IsNoInterpolationFrame().ShouldBeFalse("the delta's PreDataUpdate copied 1 as the old value");
    }

    /// <summary>
    /// **The same through the timeline**: toggled at 660, left at 990 (the pose `RecordProp` records on a `Leave` keeps the
    /// flag), updated without the parity at 1320 (not flagged).
    /// </summary>
    [Test]
    public void At_APropAtItsLeave_KeepsTheTogglingUpdatesFlag()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            new HashSet<int>(), new HashSet<int> { 990 },
            (Tick: 0, NoInterp: 0), (Tick: 660, NoInterp: 1), (Tick: 990, NoInterp: 1), (Tick: 1320, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.At(990d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("the Leave at 990 ran no PreDataUpdate");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update copied 660's parity");
    }

    /// <summary>
    /// **A flag ends at an update that records no pose** (B880 review 5): toggled at 660 (a pose), restated at 1320 by a
    /// full packet with no origin (no pose, asserted) and the same parity. 1320's `PreDataUpdate` (`c_baseentity.cpp:2198`)
    /// ended the flag; the keyframe drawn at 1320 is still 660's, which carried it.
    /// </summary>
    [Test]
    public void At_AnUpdateThatRecordsNoPoseAfterAToggle_EndsTheFlag()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            new HashSet<int> { 1320 }, (Tick: 0, NoInterp: 0), (Tick: 660, NoInterp: 1), (Tick: 1320, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.Keyframes.ShouldNotContain(frame => frame.Tick == 1320, "the control: 1320 recorded no pose");
        track.At(1000d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("the control: 660 toggled");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update restated the parity");
    }

    /// <summary>
    /// **And a toggle on an update that records no pose is flagged from it** (B880 review 5): placed at 660 with parity 0,
    /// restated at 1320 by a full packet with no origin and parity 1. The engine's test is 1320's update's: true.
    /// </summary>
    [Test]
    public void At_AToggleOnAnUpdateThatRecordsNoPose_IsFlaggedFromIt()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            new HashSet<int> { 1320 }, (Tick: 0, NoInterp: 0), (Tick: 660, NoInterp: 0), (Tick: 1320, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.Keyframes.ShouldNotContain(frame => frame.Tick == 1320, "the control: 1320 recorded no pose");
        track.At(1000d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("the control: no toggle before 1320");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("1320's update toggled 0 to 1");
    }

    /// <summary>
    /// **What the renderer reads, stepped and cold, both no-pose directions** (B880 review 6): `PropsAt` stepped forward
    /// a tick at a time, playing and paused, against a fresh timeline asked cold at each tick, reading
    /// `SceneProp.Pose.NoInterpolationFrame` (what `EntityModels.Autoplay` hands the transitioner). The update at 1320
    /// records no pose: after a toggle at 660 it ends the flag; on its own it starts one. A stationary prop's blended track
    /// settles, so only a wake re-samples it at 1320, and a paused frame draws it from `Held`, not `At`.
    /// </summary>
    /// <param name="togglesAt660">Whether 660's update toggles (then 1320's restates) rather than 1320's toggling.</param>
    /// <param name="interpolating">False for a paused client, which samples every track through `Held`.</param>
    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void PropsAt_SteppedAcrossAnUpdateThatRecordsNoPose_MatchesColdAndTheNewestUpdatesFlag(
        bool togglesAt660, bool interpolating)
    {
        byte[] demo = SyntheticProp.Demo(
            new HashSet<int> { 1320 },
            (Tick: 0, NoInterp: 0),
            (Tick: 660, NoInterp: togglesAt660 ? 1 : 0),
            (Tick: 1320, NoInterp: 1));

        DemoTimeline stepped = DemoTimeline.Build(demo);
        stepped.Props.Single(one => one.EntityIndex == Prop).Keyframes
            .ShouldNotContain(frame => frame.Tick == 1320, "the control: 1320 recorded no pose");

        List<SceneProp> props = [];
        List<SceneProp> cold = [];
        int compared = 0;

        for (int tick = 600; tick <= 1400; tick++)
        {
            stepped.PropsAt(tick, props, interpolating: interpolating);

            bool expected = togglesAt660 ? tick is >= 660 and < 1320 : tick >= 1320;
            bool drawn = props.Single(prop => prop.EntityIndex == Prop).Pose.NoInterpolationFrame;

            drawn.ShouldBe(expected, $"stepped at tick {tick}");

            // Cold at the ticks either side of each update; a build per tick is the cost of a fresh timeline.
            if (tick is 659 or 660 or 661 or 1000 or 1319 or 1320 or 1321 or 1400)
            {
                DemoTimeline.Build(demo).PropsAt(tick, cold, interpolating: interpolating);
                cold.Single(prop => prop.EntityIndex == Prop).Pose.NoInterpolationFrame
                    .ShouldBe(drawn, $"cold against stepped at tick {tick}");
                compared++;
            }
        }

        compared.ShouldBe(8, "the control: every cold tick was compared");
    }

    /// <summary>
    /// **The flag is keyed by arrival, not stamp** (B880 review 6, B881): toggled at 10 (a pose), restated at 12 with no
    /// pose, then a packet stamped 11 — behind the newest — ends it. `PreDataUpdate` runs when the packet is read, and the
    /// player reads to the running maximum of packet ticks, so the end arrives at 12: still flagged at 11.
    /// </summary>
    [Test]
    public void Held_AnUpdateStampedBehindTheNewest_CountsAtItsArrival()
    {
        ScenePropTrack track = new(Prop, "models/a.mdl");

        track.Add(10, new ScenePose { X = 1f, NoInterpolationFrame = true });
        track.NoInterpolationUpdate(12, noInterpolationFrame: true);
        track.NoInterpolationUpdate(11, noInterpolationFrame: false);

        track.Held(11d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("the update stamped 11 arrived at 12");
        track.Held(12d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("it ended the flag at its arrival");
    }

    /// <summary>
    /// **A same-serial re-entry keeps a parity its wire and baseline omit** (B880 review 6, reversing review 5's zero):
    /// `CL_CopyNewEntity` (engine.dll `FUN_180087c40`, PE stamp `0x6A0CF620`) keeps the object and decodes the baseline and
    /// the wire into it with `RecvTable_Decode` (`FUN_18018a080`), which writes only the properties its buffer names. So
    /// with no baseline field the held 1 stays (no toggle); a baseline stating 1 gives 1 to 1, one stating 0 toggles. A
    /// NEW object's first sighting never toggles (B346).
    /// </summary>
    [Test]
    public void IsNoInterpolationFrame_AReEntryOmittingTheParity_ComparesTheBaselinesValue()
    {
        IsNoInterpolationFrameAtReEntry(EntityBaselines.None).ShouldBeFalse("no baseline field: the held 1 is kept");
        IsNoInterpolationFrameAtReEntry(new ParityBaseline(1)).ShouldBeFalse("the baseline states 1: 1 to 1");
        IsNoInterpolationFrameAtReEntry(new ParityBaseline(0)).ShouldBeTrue("the baseline states 0: 1 to 0");

        EntityStateTable table = new(EntityBaselines.None);
        // A new object entering with 1, where its zeroed allocation held 0: the engine would toggle (B875), B346 does not.
        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, [Parity(0)]));
        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 4, EntityUpdateType.Enter, [Parity(1)]));
        table.TryGet(Prop, out EntityState? created).ShouldBeTrue();
        created.IsNoInterpolationFrame().ShouldBeFalse("a new serial is a new object: no toggle on its first sighting");
    }

    /// <summary>Enter with 1, leave, re-enter the same serial with nothing on the wire; the flag after.</summary>
    private static bool IsNoInterpolationFrameAtReEntry(IEntityBaselines baselines)
    {
        EntityStateTable table = new(baselines);

        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, [Parity(1)]));
        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Leave, []));
        table.Apply(new DecodedEntity(Prop, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, []));
        table.TryGet(Prop, out EntityState? state).ShouldBeTrue();

        return state.IsNoInterpolationFrame();
    }

    /// <summary>`m_ubInterpolationFrame` on `DT_BaseEntity`.</summary>
    private static DecodedProperty Parity(int value) =>
        new(0, new FlatProperty(
                new SendProperty(SendPropType.Int, "m_ubInterpolationFrame", 0, string.Empty, 0f, 0f, 3, 0),
                "DT_BaseEntity",
                null),
            PropertyValue.FromInt(value));

    /// <summary>A baseline stating only the parity, under an entering entity's own properties.</summary>
    private sealed class ParityBaseline(int parity) : IEntityBaselines
    {
        public IReadOnlyList<DecodedProperty> EffectiveProperties(DecodedEntity entity) =>
            entity.UpdateType == EntityUpdateType.Enter && entity.Properties.Count == 0 ? [Parity(parity)] : entity.Properties;
    }

    /// <summary>Player 1 in the frame at a tick.</summary>
    private static ScenePlayer Subject(DemoTimeline timeline, int tick) =>
        timeline.PlayersAt(tick).Single(player => player.EntityIndex == 1);
}
