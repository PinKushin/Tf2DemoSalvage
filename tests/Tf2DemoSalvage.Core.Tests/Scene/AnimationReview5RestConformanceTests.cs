using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 5, the rest: the paths groups A and B left untested, and the extra history a checkpoint keeps so a window
/// draws what the whole timeline draws.
/// </summary>
public sealed class AnimationReview5RestConformanceTests
{
    /// <summary>The recording's `svc_ServerInfo` interval, a float, as every stamp multiplies by it.</summary>
    private const double Interval = (float)ScenePropTrack.Tf2TickInterval;

    /// <summary>
    /// **A creation after a slam is stamped at its curtime, not its demo tick** (B6; session 5m 5(e)): the server runs 30
    /// ticks ahead from 150, so the client's clock slams there (`ClientClock.Note`), and a client-side prop created at 200
    /// takes `m_flAnimTime = curtime` at its first `FrameAdvance` (<c>c_baseanimating.cpp:5487-5490</c>) — 230's, not 200's.
    /// The creation is still named a creation, which compares that stamp with the frame's curtime.
    /// </summary>
    [Test]
    public void PropsAt_ACreationAfterASlam_StampsItsCurtime()
    {
        int[] ticks = [.. Enumerable.Range(200, 61)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedSlammedDemo(
            100,
            tick => tick < 150 ? tick : tick + 30,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        timeline.Clock.CurTickAt(200).ShouldNotBe(200d, "the instrument: the clock slammed before the creation");
        pose.AnimationStartSeconds.ShouldBe(timeline.Clock.CurTickAt(200) * Interval);
        pose.ClockStart.ShouldBe(ClientClockStart.Creation);
    }

    /// <summary>
    /// **A player a pause took off the list keeps the eyes the last interpolated frame left** (B2's open half): a paused
    /// frame's `MoveToLastReceivedPosition` moves only the origin and angles before `INTERPOLATE_STOP`
    /// (<c>c_baseentity.cpp:2841-2849</c>), and `m_angEyeAngles` is an interpolated member of its own
    /// (`m_iv_angEyeAngles`), so it keeps what frame 19 — the last before the pause read at 20 — set, until a latch lists
    /// the player again. Eyes turn 4.5 a tick to 19, the pause is read at 20 and ended at 60 in packets without him, and
    /// nothing he states after changes. At 65 he is drawn at the received X and frame 19's eyes; the control is frame 19 itself.
    /// **With him in the paused packet the eyes are the wire's** (B876 review 6, R5): that update's `PreDataUpdate`
    /// restores every member to the last networked value and unpacks over it (`Interp_RestoreToLastNetworked`,
    /// <c>c_baseentity.cpp:2164-2167</c>), so 90 — what this test asserted otherwise until review 6.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void PlayersAt_AfterAPauseOffTheList_KeepsTheEyesTheLastInterpolatedFrameLeft(bool inThePausedPacket)
    {
        // Out of the paused packet, nothing of his changes after 19, so no later packet is an arrival either.
        float x = inThePausedPacket ? 20f : 19f;
        float yaw = inThePausedPacket ? 90f : 19 * 4.5f;
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfAServerPauseWithEyes(
            0.015f,
            [
                .. Enumerable.Range(0, 20).Select(tick => (tick, 1000 + tick, (float)tick, tick * 4.5f, (bool?)null)),
                (20, 1020, inThePausedPacket ? x : float.NaN, yaw, true),
                (60, 1021, inThePausedPacket ? x : float.NaN, yaw, false),
                .. Enumerable.Range(61, 10).Select(tick => (tick, 961 + tick, x, yaw, (bool?)null)),
            ]));
        ScenePropTrack player = timeline.PlayerTracks.Single();
        float lastInterpolated = Drawn(timeline, 19).EyeYaw.ShouldNotBeNull();

        player.OffTheListAfterAPause(65).ShouldBeTrue("the instrument: the pause took him off the list");
        lastInterpolated.ShouldBeLessThan(85f, "the control: frame 19 interpolates behind the stated eyes");
        ScenePlayer drawn = Drawn(timeline, 65);

        drawn.X.ShouldBe(x);
        // The wire's 90 is an encoded angle: 89.978.
        drawn.EyeYaw.ShouldNotBeNull().ShouldBe(inThePausedPacket ? 90f : lastInterpolated, inThePausedPacket ? 0.05f : 1e-3f);
    }

    /// <summary>
    /// **A seek's clock reads the recording's last read loop, which no later command has closed** (C1's branch of
    /// `ClientClock.SkipCurTickAfter`): a grid frame's curtime is the drift test over its loop's packets, the same on every
    /// clock. A packet a tick, server 1000 ahead, sized so the file's reads end exactly at the second loop's 198th: a
    /// reload's clock answers that frame as the recording's does. Without the branch the seek's clock answered nothing.
    /// </summary>
    [Test]
    public void SkipCurTickAfter_TheRecordingsUnclosedLastLoopOnASeeksClock_IsTheRecordingsAnswer()
    {
        static DemoTimeline Of(int packets) => DemoTimeline.Build(SyntheticPlayer.DemoOfAServerPause(
            0.015f, [.. Enumerable.Range(0, packets).Select(tick => (tick, 1000 + tick, (float)tick, (bool?)null))]));

        int other = Of(198).LocalVision.Reads - 198;
        DemoTimeline timeline = Of(198 - other);
        timeline.LocalVision.Reads.ShouldBe(198, "the instrument: the file's reads end at the second loop's last");
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 190, skipping: true);

        double recording = timeline.Clock.SkipCurTickAfter(198).ShouldNotBeNull("the control: the recording's own clock");
        seek.SkipCurTickAfter(198).ShouldBe(recording);
    }

    /// <summary>
    /// **A refused latch's change prunes only on the frame that reads it** (B1's prune walk): `Interpolate` prunes a listed
    /// variable (<c>interpolatedvar.h:1057</c>), and a latch `ShouldInterpolate` refuses lists nothing
    /// (<c>c_baseentity.cpp:2829</c>), so until a later latch lists the crate only `NoteChanged` at the latch prunes it
    /// (<c>interpolatedvar.h:667</c>). The crate slides one tick at a time to 400 at 40, where it also turns `kRenderNone`;
    /// the latch at 49 moves it to 490 under that mode, refused; 55 restores the mode (refused too), 56 lists it. The delay
    /// rises from 8 to 34 at 50. The furthest prune is frame 49's, aiming at 41: cut at 41 − 3.33, keeping 37, 36, 35, so
    /// frame 60, aiming at 26, draws 35: 350. Counted listed from its change, frame 50 (still on the old delay) pruned at 42
    /// and drew 36: 360 — the control, a visible crate whose 49 latch lists it.
    /// </summary>
    [TestCase(RenderModes.None, 350f)]
    [TestCase(RenderModes.Normal, 360f)]
    public void At_ARiseAfterARefusedLatchMovedASettledCrate_PrunesOnlyAtTheLatch(int modeFromForty, float x)
    {
        ScenePropTrack crate = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick < 40; tick++)
        {
            crate.Add(tick, new ScenePose { X = tick * 10f });
        }

        crate.Add(40, new ScenePose { X = 400f, RenderMode = modeFromForty });
        crate.Add(49, new ScenePose { X = 490f, RenderMode = modeFromForty });
        crate.Add(55, new ScenePose { X = 490f });
        crate.Add(56, new ScenePose { X = 490f });
        _ = DemoTimeline.ForTracks([crate]);

        crate.At(60)!.Value.X.ShouldBe(x);
    }

    /// <summary>
    /// **A window answers a creation's clock as the whole timeline does** (B876 "Window vs whole"; z1800's entity 656): a
    /// client-side prop created at 100 is first advanced by the frame ending the read loop that reads it
    /// (<c>c_baseanimating.cpp:5487-5490</c> on the skip grid), which has not been read at 102. The whole timeline knows that
    /// loop's end (tick 188, 2.82 s) from the commands after 102; a window decoded to 103 said +∞, "the file ends first".
    /// The walk read the whole file, so its windows take the whole recording's loop ends. (A rule keyed on the moment asked
    /// was tried and refused: the clock is fixed from one update to the next, and `ClientSideCycleCorpusTests` caught a
    /// stepped timeline answering differently from a cold one.)
    /// </summary>
    [Test]
    public void Window_ACreationWhoseLoopEndsAfterTheMoment_AnswersTheClockAsTheWholeTimeline()
    {
        int[] ticks = [.. Enumerable.Range(100, 201)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0))]);

        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, 16)!;
        List<SceneProp> drawn = [];

        whole.PropsAt(102.37, drawn);
        ScenePose expected = drawn.ShouldHaveSingleItem().Pose;
        checkpoints.Window(102, 103).PropsAt(102.37, drawn);

        double.IsFinite(expected.PlayedAtSeconds).ShouldBeTrue("the instrument: the whole timeline knows the loop's end");
        drawn.ShouldHaveSingleItem().Pose.PlayedAtSeconds.ShouldBe(expected.PlayedAtSeconds);
    }

    private static ScenePlayer Drawn(DemoTimeline timeline, double moment)
    {
        List<ScenePlayer> players = [];
        timeline.PlayersAt(moment, players, interpolating: true, viewpoint: null);

        return players.ShouldHaveSingleItem();
    }

    /// <summary>
    /// **A window draws a flip's seed under a view's unseen reset as the whole timeline does** (C2, A3's view half): a prop
    /// server-animated 100 to 196, cycle (tick − 100) / 200, silent until it flips to client-side at 290, so its seed is the
    /// cycle drawn at the grid frame 196 (<c>c_baseanimating.cpp:4648</c>), 94 ticks back. A view that never set the entity
    /// up has every update reset its cycle history (B878), so the seed is sampled under that view's setup, which a trim
    /// cannot answer ahead. The checkpoint at 292 trims to 16 ticks of track reach, 276. The control is the view-less draw.
    /// **An equality, not a proof of the extra history**: the seed under the reset is 196's own update, which a trim's
    /// eight-entry tail keeps — which is why the extra checkpoint history built for this (+168.5 MB on z1800) was removed by
    /// the lead: with it or without it this holds (B876 review 5, the rest).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Window_AFlipAfterACheckpointUnderAnUnseenReset_SeedsWhatTheWholeTimelineSeeds(bool view)
    {
        int[] ticks = [.. Enumerable.Range(100, 97), .. Enumerable.Range(290, 11)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 290))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);

        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, 16)!;
        List<SceneProp> drawn = [];

        whole.Props.ShouldHaveSingleItem().FrameBefore(290).ShouldBe(196d, "the instrument: the grid frame before 290's loop");
        whole.PropsAt(293, drawn, setups: view ? new BoneSetups() : null);
        float expected = drawn.ShouldHaveSingleItem().Pose.Cycle;
        whole.PropsAt(293, drawn);
        float plain = drawn.ShouldHaveSingleItem().Pose.Cycle;
        (MathF.Abs(expected - plain) > 1e-4f).ShouldBe(view, "the instrument: the unseen reset seeds another cycle");
        checkpoints.Window(293, 294).PropsAt(293, drawn, setups: view ? new BoneSetups() : null);

        drawn.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(expected);
    }
}
