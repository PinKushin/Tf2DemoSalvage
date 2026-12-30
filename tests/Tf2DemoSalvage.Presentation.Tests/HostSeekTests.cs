using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A seek lands its host from a snapshot of the walk and plays on to its target** (D283 group G, D270 above Valve): what it
/// shows, hears and holds on the way, over a synthetic demo of one scout.
/// </summary>
public sealed partial class HostSeekTests
{
    private const int Looping = 1;

    /// <summary>The tick the scout enters at, the first a playthrough has anyone to draw.</summary>
    private const int Entered = 100;

    /// <summary>A red scout from tick 100 to 1000, walking back and forth, jumping at 300 and landing at 320.</summary>
    private static readonly byte[] Bytes = SyntheticPlayer.DemoOfGestures(
        0.015f,
        SceneTeams.Red,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(100, 901).Select(tick =>
            {
                int? jumped = tick is >= 300 and < 320 ? 300 : null;

                return new SyntheticPlayer.GestureSnapshot(
                    tick,
                    jumped is { } at ? tick - at + 1f : 0f,
                    jumped is not null ? 0 : PlayerActivityState.OnGround)
                {
                    // Someone else's body, with a class to draw and animate him by: a recorder is not drawn in his own eyes.
                    RecorderSlot = 1,
                    PlayerResource = true,
                    X = 64f + (tick % 200),
                    Events = tick == 300 ? [PlayerAnimEvent.Jump] : [],
                    Blasts = tick >= FirstBlast && (tick - FirstBlast) % BlastEvery == 0 ? 1 : 0,
                };
            }),
        ]);

    /// <summary>
    /// **A seek's HUD hears each tick of its reach on the host standing on that tick** (D275, D283 group G): the HUD's
    /// listeners read the world as the frame at that tick left it, so its pre-roll is frames of the one walk, which starts
    /// at a snapshot before the reach. Seeking to 1000, every tick the HUD asks the window for,
    /// from a reach before the target, has the walk's host landed on it. Before group G the HUD's ticks before the scene's
    /// window ran ahead of the walk, with no host on them.
    /// </summary>
    [Test]
    public void Seek_WithAHud_HearsEachTickOfItsReachOnTheHostStandingOnIt()
    {
        using DemoPlayback playback = Walked();
        Seeker seek = new(playback: playback) { Playing = true };
        List<(int Tick, int? Landed)> asked = WithAHud(seek);
        seek.Frames.BuildOverlay(
            new OverlayFrame(seek.Timeline, null, "cp_test", seek.Timeline.FirstTick, 1280, 720, new CrosshairSettings(), 0, false, 0.016d, false, null), null);
        asked.Clear();

        seek.Show(1000d);

        ShouldHaveHeardTheReachOnTheHost(asked, seek.Timeline, 1000);
    }

    /// <summary>
    /// **An overlay's reset that no seek led to walks too** (D275, D283 group G): a seek run before the HUD existed leaves the
    /// first overlay to reset, which is a seek to its own tick run to its landing — each tick of the reach heard on the host
    /// standing on it. Before group G the overlay heard those ticks on its own, with no walk and no host.
    /// </summary>
    [Test]
    public void BuildOverlay_AResetNoSeekLedTo_HearsEachTickOfItsReachOnTheHostStandingOnIt()
    {
        using DemoPlayback playback = Walked();
        Seeker seek = new(playback: playback) { Playing = true };
        seek.Show(1000d);

        List<(int Tick, int? Landed)> asked = WithAHud(seek);
        seek.Frames.BuildOverlay(
            new OverlayFrame(seek.Timeline, null, "cp_test", 1000, 1280, 720, new CrosshairSettings(), 0, false, 0.016d, false, null), null);

        ShouldHaveHeardTheReachOnTheHost(asked, seek.Timeline, 1000);
    }

    /// <summary>Every tick of the HUD's reach before <paramref name="target"/> asked once, in order, each on a host landed there.</summary>
    private static void ShouldHaveHeardTheReachOnTheHost(List<(int Tick, int? Landed)> asked, DemoMoments whole, int target)
    {
        int reach = WindowReach.HudTicks(new WindowSettings(), whole.IntervalPerTick);
        int from = Math.Max(whole.FirstTick, target - reach);
        List<(int Tick, int? Landed)> heard = [.. asked.Where(pair => pair.Tick < target)];

        heard.Select(pair => pair.Tick).ShouldBe(Enumerable.Range(from, target - from), "the control: the HUD heard its reach");
        heard.Where(pair => pair.Landed != pair.Tick).ShouldBeEmpty();
    }

    /// <summary>Attaches a HUD whose window records each tick asked and the tick the walk's host had landed on then.</summary>
    private static List<(int Tick, int? Landed)> WithAHud(Seeker seek)
    {
        List<(int Tick, int? Landed)> asked = [];
        DemoMoments moments = (DemoMoments)seek.Moments.Source!;

        seek.Frames.AttachHud(new HudWindow(
            new FpsPanelTests.SolidGdi(),
            static () => GameContent.Open(null, NullLoggerFactory.Instance),
            static () => "cp_test",
            tick =>
            {
                asked.Add((tick, moments.Host?.PlaybackTick));

                return (new HudView(seek.Timeline, tick, null, null, null, null, 1f, 90f, ObserverModes.Roaming, null), [], seek.Frame(tick));
            },
            static () => default,
            static () => 2.5d,
            static () => null,
            static () => null));

        return asked;
    }

    /// <summary>
    /// **A pre-roll's window is posed through the camera the view would have at each of its ticks** (D271, the lead's design):
    /// the camera is asked for 250 to 449 and no tick before, and each tick's world pass collates under that camera's frustum
    /// (the models' own record of the view they collated by, `EntityModelSet.WorldView`), where with no camera it collates
    /// under the view that sees nothing — the control.
    /// </summary>
    [Test]
    public void Seek_TheWindowsTicks_ArePosedThroughTheCameraAtEach()
    {
        Seeker blind = new();

        blind.Show(450d);

        blind.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeTrue("the control: with no camera the window draws nothing");

        Seeker seek = new();
        List<int> asked = [];
        List<bool> collatedByACamera = [];

        seek.Frames.CameraAt = tick =>
        {
            collatedByACamera.Add(seek.Models.WorldView is { Frustum: { IsBuilt: true, SeesNothing: false } });
            asked.Add((int)tick);

            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Show(450d);

        // Paused: the window runs through the target (review 7 C).
        asked.ShouldBe([.. Enumerable.Range(450 - FramePresenter.CameraTicks, FramePresenter.CameraTicks + 1)]);
        collatedByACamera.Skip(FramePresenter.CameraTicks - FramePresenter.PreRollTicks + 1)
            .ShouldAllBe(static camera => camera, "every window tick after the first collated by its camera");
        seek.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeFalse();
    }

    /// <summary>
    /// **A seek into a wall asks its lamps from where the view last stood** (B1210, D270): the window's ticks stand where their camera is, so a view that
    /// goes into the wall ten ticks before the landing goes by the room it left, as playing there would. One in the wall throughout has no room.
    /// </summary>
    [TestCase(440, true)]
    [TestCase(0, false)]
    public void Seek_IntoAWall_IsSeenFromWhereTheViewLastStood(int enters, bool sees)
    {
        // A map in two at z = 0: a room above, in cluster 0 which sees itself, and a wall below, in none. A leaf of a version 0 lump is 56 bytes.
        byte[] plane = new byte[20], node = new byte[32], leaves = new byte[56 * 3], pvs = new byte[4 + 8 + 1];
        BitConverter.TryWriteBytes(plane.AsSpan(8), 1f);
        BitConverter.TryWriteBytes(node.AsSpan(4), -2);
        BitConverter.TryWriteBytes(node.AsSpan(8), -3);
        BitConverter.TryWriteBytes(leaves.AsSpan(4), (short)-1);
        BitConverter.TryWriteBytes(leaves.AsSpan((56 * 2) + 4), (short)-1);
        BitConverter.TryWriteBytes(pvs.AsSpan(0), 1);
        BitConverter.TryWriteBytes(pvs.AsSpan(4), 12);
        BitConverter.TryWriteBytes(pvs.AsSpan(8), 12);
        pvs[12] = 1;
        const int Planes = 1, Visibility = 4, Nodes = 5, Leafs = 10; // LUMP_PLANES and the like, `bspfile.h`
        LoadedMap map = SyntheticMap.Read(lumps: new Dictionary<int, byte[]> { [Planes] = plane, [Nodes] = node, [Leafs] = leaves, [Visibility] = pvs });
        map.Level.Visibility.ShouldNotBeNull().HasData.ShouldBeTrue("the control");

        Seeker seek = new() { Loaded = map };
        seek.Frames.CameraAt = tick => new FreeCamera { Origin = (-400f, 0f, tick < enters ? 40f : -40f), Aspect = 16f / 9f };
        seek.Show(450d);

        seek.Frames.Vis.Sees(new System.Numerics.Vector3(0f, 0f, 40f)).ShouldBe(sees);
    }

    /// <summary>
    /// **A paused seek's window asks its camera as the played frame it is** (D270; Sonnet, B944 review 4): the camera is asked
    /// while the window's show still plays through, so a first-person or chase camera that reads the moment's `Playing`
    /// follows the bodies just shown, rather than asking paused and holding the host at its last received for the pose and
    /// sounds after it. The control is the transport, paused throughout.
    /// </summary>
    [Test]
    public void Seek_PausedTheWindowsCamera_IsAskedWhileTheWindowPlaysThrough()
    {
        Seeker seek = new();
        List<bool> playsThrough = [];
        seek.Frames.CameraAt = tick =>
        {
            playsThrough.Add(seek.Moments.PlaysThrough);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };

        seek.Show(450d);

        seek.Playing.ShouldBeFalse("the control: a seek made paused");
        playsThrough.Count.ShouldBe(FramePresenter.CameraTicks + 1);
        playsThrough.ShouldAllBe(static through => through);
        seek.Moments.PlaysThrough.ShouldBeFalse("given back once the window is posed");
    }

    /// <summary>
    /// **A paused seek spread over frames stays played through between its window's batches** (D270; Fable, B944 review 6):
    /// a frame between batches draws the window tick posed last, so its camera, asked paused, would compute that tick's view
    /// again and step the observer camera once more than the same seek in one call. The control: window ticks ran on
    /// several frames before the landing gave the flag back.
    /// </summary>
    [Test]
    public void StepSkip_PausedBetweenTheWindowsBatches_StaysPlayedThroughToTheLanding()
    {
        Seeker seek = new();
        int windowTicks = 0;
        seek.Frames.CameraAt = _ =>
        {
            windowTicks++;
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(450d);

        int betweenBatches = 0;

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            if (windowTicks > 0)
            {
                betweenBatches++;
                seek.Moments.PlaysThrough.ShouldBeTrue($"between batches with {windowTicks} window ticks posed");
            }

            seek.Frames.StepSkip(seek.Window(450d));
        }

        seek.Frames.Skipping.ShouldBeFalse("the control: the seek landed");
        betweenBatches.ShouldBeGreaterThan(1, "the control: the window spread over frames");
        seek.Moments.PlaysThrough.ShouldBeFalse("given back by the landing");
    }

    /// <summary>
    /// **A jump the walk has yet to reach freezes the frame drawn, as TF2's skip does** (D292): a spread seek holds before its
    /// window's first tick, showing nothing new, while the host's jump there would wait on the walk, and enters it once the
    /// walk can land it. Each held frame is read as a playing frame at the tick it draws, as a first-person camera and the
    /// client sounds read it: taken there, the jump would land where it started and end the hold (Sonnet, the lead, step 2a
    /// review 1). The control: the walk is under way and the jump waited over several frames.
    /// </summary>
    [Test]
    public void StepSkip_AJumpTheWalkHasYetToReach_HoldsTheFrameDrawnUntilItCanLand()
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        int drawn = seek.Timeline.FirstTick + 20;

        for (int frame = 0; frame < 400 && playback.WaitsFor(drawn); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        for (int tick = seek.Timeline.FirstTick; tick <= drawn; tick++)
        {
            moments.Run(tick, playing: true);
        }

        // Shown, so the frame drawn is this demo's (review 5): a demo's first show is a seek, in one call here.
        seek.Play(drawn);
        playback.Host.DrawnTick.ShouldBe(drawn, "the control: the host drew the frame shown");
        int windowFirst = 450 - FramePresenter.ShotTicks;
        long hostDrawn = BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick);
        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        FrameSkip? before = seek.Frames.Skip;
        seek.Show(450d);
        int held = 0;

        for (int frame = 0; frame < 400 && windowTicks.Count == 0; frame++)
        {
            int shown = seek.Shown.Count;

            bool waits = moments.JumpWaits(windowFirst);

            // What lets the picture stand (B1000): it must end with the wait, or the landing would not be drawn.
            seek.Frames.AwaitsWalk.ShouldBe(waits);
            seek.Frames.StepSkip(seek.Window(450d));

            if (windowTicks.Count == 0)
            {
                seek.Frames.Holding.ShouldBe(waits, "held exactly while the jump waits (the lead, review 3)");
            }

            if (seek.Frames.Holding)
            {
                windowTicks.ShouldBeEmpty("held before the window while the jump waits");
                seek.Shown.Count.ShouldBe(shown, "nothing new shown while held");
                seek.Frames.Skip.ShouldBe(before, "the skip is the landing's, not a held frame's (review 2)");
                moments.SeekHolds.ShouldBeTrue("the frame drawn, its corpses included, holds (review 4)");
                moments.Run(drawn, playing: true);
                BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick).ShouldBe(hostDrawn, "the host holds the frame drawn");
                held++;
                playback.WalkFrame().ShouldBeTrue("the walk reaches the window before dem_stop");
            }
        }

        held.ShouldBeGreaterThan(1, "the control: the jump waited over several frames");
        windowTicks.ShouldNotBeEmpty();
        windowTicks[0].ShouldBe(450 - FramePresenter.CameraTicks);
        moments.SeekHolds.ShouldBeFalse("a begun seek's ticks are its own frames");
        seek.Frames.Skip.ShouldNotBeNull().Skipped.ShouldBeTrue("the begun seek publishes its jump");
        seek.Frames.Skip.Tick.ShouldBe(450);
    }

    /// <summary>
    /// **A seek freezes while its jump waits** (D292): it waits to begin, so the frame drawn holds until the walk can land it,
    /// and it publishes no skip until then (the lead, Gemini, step 2a review 1; every seat, review 2). The control: the jump
    /// waits when asked.
    /// </summary>
    [Test]
    public void Show_ASeekWhoseJumpWaits_HoldsBeforeItBegins()
    {
        Seeker seek = new();
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        int target = 450;
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        FrameSkip? before = seek.Frames.Skip;

        moments.JumpWaits(target).ShouldBeTrue("the control: the jump waits");
        seek.Show(target);

        seek.Frames.Holding.ShouldBeTrue("held, not landed in the call");
        seek.Shown.ShouldBeEmpty();
        moments.SeekHolds.ShouldBeTrue("the host holds its frame drawn and its jump");
        seek.Frames.Skip.ShouldBe(before, "nothing published while held (review 2)");

        seek.Frames.DropSkip();

        seek.Frames.Holding.ShouldBeFalse("a dropped seek holds nothing");
        moments.SeekHolds.ShouldBeFalse();
        seek.Frames.Skip.ShouldBe(before, "a dropped hold published nothing");
    }

    /// <summary>
    /// A HUD reset run while a seek is held begins its own seek and then the held one, which replaces it before it lands
    /// (Fable, group G review): the corpses the first held for its pre-roll are given back as they were before either, not
    /// held for the rest of the session.
    /// </summary>
    [Test]
    public void HudPreRollBefore_WhileASeekIsHeld_LandsWithTheCorpsesAsTheyWere()
    {
        Seeker seek = new();
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        seek.Show(450);
        seek.Frames.Holding.ShouldBeTrue("the control: held");

        System.Threading.Tasks.Task walk = System.Threading.Tasks.Task.Run(() =>
        {
            while (playback.WalkFrame())
            {
                // Walks the demo to its end, which every jump waits on.
            }
        });
        seek.Frames.HudPreRollBefore(moments, 300);
        walk.Wait();

        (seek.Frames.Holding, seek.Frames.Skipping).ShouldBe((false, false));
    }

    /// <summary>
    /// **A jump that drops a seek under way begins at once, even while it would wait** (D292; Fable, step 2a review 3): the
    /// dropped seek has restored the scene and published its skip, so the frame drawn is no longer the last landed one. The
    /// control: the second jump waits when asked, and the first seek was under way.
    /// </summary>
    [Test]
    public void Show_AJumpDroppingASeekUnderWay_BeginsWithoutHolding()
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.Run(tick, playing: true);
        }

        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");

        // The first seek's window starts at the demo's first tick.
        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        seek.Show(near);
        seek.Frames.Skipping.ShouldBeTrue("the control: the first seek is under way");
        seek.Frames.Holding.ShouldBeFalse();
        moments.JumpWaits(450 - FramePresenter.ShotTicks).ShouldBeTrue("the control: the second jump waits where the hold asks");

        jumps = 2;
        seek.Show(450d);

        seek.Frames.Holding.ShouldBeFalse("a seek dropped under way leaves nothing to hold");
        seek.Frames.Skipping.ShouldBeTrue("the second seek begins");

        // And it poses nothing off the demo while its jump waits: its first tick is the host's.
        seek.Shown.Clear();
        int waited = 0;

        for (int frame = 0; frame < 400 && moments.JumpWaits(450 - FramePresenter.ShotTicks); frame++)
        {
            seek.Frames.AwaitsWalk.ShouldBeTrue("a seek begun waits as a held one does (B1000)");
            seek.Frames.StepSkip(seek.Window(450d)).ShouldBeTrue("the seek takes the frame");
            seek.Shown.ShouldBeEmpty("nothing posed while the jump waits");
            playback.WalkFrame().ShouldBeTrue("the walk reaches the window before dem_stop");
            waited++;
        }

        waited.ShouldBeGreaterThan(1, "the control: the jump waited over several frames");

        // Stepped to its first shown batch.
        for (int frame = 0; frame < 400 && seek.Shown.Count == 0; frame++)
        {
            seek.Frames.StepSkip(seek.Window(450d)).ShouldBeTrue();
        }

        seek.Shown.ShouldNotBeEmpty("the window poses once the walk can land it");
        playback.Host.PlaybackTick.ShouldBe((int)seek.Shown[^1], "on the host");
    }

    /// <summary>
    /// **A seek wanted in one call waits for the walk and lands on the host** (D292): `demo_gototick` returns with its target
    /// reached. The walk is held before its first command until the seek waits on it; held or spread first, the seek ends on
    /// the host standing at its target. The control: the jump waits when asked, and nothing of the demo was walked.
    /// </summary>
    /// <param name="spread">Whether the seek was made spread over frames, so held, and then wanted now.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void FinishSkip_AJumpTheWalkHasYetToReach_WaitsAndLandsOnTheHost(bool spread)
    {
        using ManualResetEventSlim walks = new();
        Thread asking = Thread.CurrentThread;
        Seeker seek = new();
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ =>
            {
                if (Thread.CurrentThread != asking)
                {
                    walks.Wait();
                }

                return new ClientEntityList(_ => false);
            },
            0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        playback.WalkAhead();
        seek.Frames.SkipsAcrossFrames = spread;
        jumps = 1;

        // Let go once the seek waits on it, or after a bound for a seek that never does.
        Thread release = new(() =>
        {
            SpinWait.SpinUntil(() => asking.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(20));
            walks.Set();
        });

        try
        {
            moments.JumpWaits(450).ShouldBeTrue("the control: the walk has read nothing");
            seek.Frames.Holding.ShouldBeFalse();

            if (spread)
            {
                seek.Show(450d);
                seek.Frames.Holding.ShouldBeTrue("the control: held");
                release.Start();
                seek.Frames.FinishSkip();
            }
            else
            {
                release.Start();
                seek.Show(450d);
            }

            (playback.Host.PlaybackTick, (int)seek.Shown[^1]).ShouldBe((450, 450));
        }
        finally
        {
            walks.Set();
        }
    }

    /// <summary>
    /// **A seek's window keeps where each of its ticks drew the players** (D270): the landing's beams and glows are stepped
    /// again over those ticks, as playing stepped them. A paused landing's target is one of them; a playing one's is its own
    /// frame's to keep.
    /// </summary>
    /// <param name="playing">Whether the transport plays.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_ASeek_KeepsWhereItsWindowDrewThePlayers(bool playing)
    {
        Seeker seek = new() { Playing = playing };

        seek.Show(450d);

        int landing = playing ? 0 : 1;
        Enumerable.Range(0, 600).Where(tick => seek.Frames.Bursts.Drawn.PlayersAt(tick).Count > 0).ShouldBe(
            Enumerable.Range(450 - FramePresenter.PreRollTicks, FramePresenter.PreRollTicks + landing));

        // The ticks before it, which draw nobody, keep the projectiles alone (B1025).
        Enumerable.Range(0, 600).Where(seek.Frames.Bursts.Drawn.Holds).ShouldBe(
            Enumerable.Range(450 - FramePresenter.ShotTicks, FramePresenter.ShotTicks + landing));
    }

    /// <summary>
    /// **A seek keeps where a projectile was on the ticks before its window** (B1025, D270), which pose nothing: a rocket flying 10 units a
    /// tick is 10 units on at every tick, across the window's edge as either side of it, so its places there are the interpolated ones.
    /// </summary>
    [Test]
    public void Show_ASeek_KeepsWhereARocketWasBeforeItsWindow()
    {
        const int Target = 450, Speed = 10;
        Seeker seek = new(demo: SyntheticRocket.DemoOverTicks(
            0.015f, [.. Enumerable.Range(0, 101).Select(static step => (100 + (step * 5), step * 5f * Speed, 0f, 64f))]))
        {
            Playing = true,
        };

        seek.Show(Target);

        ClientEntity rocket = seek.Host.ShouldNotBeNull().Entities.ShouldNotBeNull().Get(SyntheticRocket.RocketEntityIndex).ShouldNotBeNull();
        (float CurTime, float X, float Y, float Z) born = rocket.Created.ShouldNotBeNull();
        float At(int tick) => seek.Frames.Bursts.Drawn.ShotAt(tick, rocket.Index, born).ShouldNotBeNull($"tick {tick}").Stands.At.X;

        At(Target - FramePresenter.ShotTicks).ShouldBeInRange(500f, 900f, "the control: well into its flight");
        for (int tick = Target - FramePresenter.ShotTicks + 1; tick < Target; tick++)
        {
            (At(tick) - At(tick - 1)).ShouldBe(Speed, 0.5f, $"tick {tick}");
        }
    }

    /// <summary>
    /// **A jump that ends a hold lands with the transport's pause, not the held frames'** (D292; every seat, step 2a review 4;
    /// Fable, reviews 5-7): a held frame covers no demo time and its client clock is stopped whatever the transport does, so
    /// the seek reads the transport's own pause (`ViewFrame.TransportPaused`). A paused seek's window plays its target, and
    /// its landing shows it again; a playing one's stops short of it (D270). The control: the held seek was made while
    /// playing.
    /// </summary>
    /// <param name="pausedWhileHeld">Whether the transport is paused while the seek is held.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_AJumpEndingAHold_LandsWithTheTransportsPause(bool pausedWhileHeld)
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.Run(tick, playing: true);
        }

        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");

        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        seek.Show(450d);
        seek.Frames.Holding.ShouldBeTrue("the control: held while playing");

        seek.Playing = !pausedWhileHeld;
        seek.DemoSeconds = 0d;
        seek.Frames.StepSkip(seek.Window(450d));
        seek.Frames.Holding.ShouldBeTrue("still held");
        jumps = 2;
        seek.Show(near);
        seek.DemoSeconds = null;

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            seek.Frames.StepSkip(seek.Window(near));
        }

        windowTicks.Contains(near).ShouldBe(pausedWhileHeld, "a paused seek's window plays its target (End = target + 1)");
    }

    /// <summary>
    /// **Over the window's frames as production fills them, a seek plays and lands as the transport** (D270, D292; Fable,
    /// step 2a review 7, whose test this is): a show's frame carries the client's running clock as last placed, a frame
    /// behind the transport and stopped while held, so the seek reads the transport's own pause. Cases: a jump ending a hold
    /// while playing, a pause then a seek before a frame is placed, a pause or a play pressed in the landing frame, and two
    /// controls.
    /// </summary>
    /// <param name="what">The case.</param>
    [TestCase("rejumpPlaying")]
    [TestCase("pauseThenSeek")]
    [TestCase("pauseInLandingFrame")]
    [TestCase("playInLandingFrame")]
    [TestCase("controlPlaying")]
    [TestCase("controlPaused")]
    public void StepSkip_OverProductionWindowFrames_LandsAsTheTransport(string what)
    {
        ArgumentNullException.ThrowIfNull(what);
        Seeker seek = new() { Playing = what is not ("playInLandingFrame" or "controlPaused") };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(Bytes, playback);
        moments.Jumps = () => jumps;
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.Run(tick, playing: true);
        }

        playback.WalkFrame().ShouldBeTrue();

        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;

        // `FlyCamera`: the client's clock, running as the transport is and not while held, once a frame is placed.
        void Placed() => seek.Client = seek.Playing && !seek.Frames.Holding;

        Placed();

        if (what == "rejumpPlaying")
        {
            jumps = 1;
            seek.Show(450d);
            seek.Frames.StepSkip(seek.Window(450d));
            Placed();
            seek.Frames.Holding.ShouldBeTrue("the control: still held");
            jumps = 2;
        }
        else
        {
            seek.Playing = what != "pauseThenSeek" && seek.Playing;
            jumps = 1;
        }

        bool beganPaused = !seek.Playing;

        seek.Show(near);
        Placed();
        seek.Frames.Skipping.ShouldBeTrue("the control: spread over frames");
        bool pressInLanding = what.EndsWith("InLandingFrame", StringComparison.Ordinal);

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            if (pressInLanding && seek.Frames.PreRollLeft <= FramePresenter.RewindTicksPerFrame)
            {
                seek.Playing = what == "playInLandingFrame";
            }

            seek.Frames.StepSkip(seek.Window(near));

            if (seek.Frames.Skipping)
            {
                Placed();
            }
        }

        // A pause or a play pressed while the window is under way is the landing's (Fable, step 2a review 9): the window plays
        // its target when the landing is paused, however it began.
        bool landsPaused = !seek.Playing;
        landsPaused.ShouldBe(pressInLanding ? !beganPaused : beganPaused, "the control: the press turned the transport");
        windowTicks.Contains(near).ShouldBe(landsPaused, "a seek landing paused plays its target in its window (End = target + 1)");
    }

    /// <summary>
    /// **A paused seek dropped inside its window gives the played-through flag back** (Fable, Sonnet, B944 review 7): no
    /// batch's `finally` does any more, so a drop that left it would sample every later paused show and camera as playing.
    /// The control: the flag held before the drop.
    /// </summary>
    [Test]
    public void DropSkip_APausedSeekInsideItsWindow_GivesThePlayedThroughFlagBack()
    {
        Seeker seek = new();
        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(450d);

        for (int frame = 0; frame < 400 && windowTicks.Count == 0; frame++)
        {
            seek.Frames.StepSkip(seek.Window(450d));
        }

        seek.Frames.Skipping.ShouldBeTrue("the control: dropped before its landing");
        seek.Moments.PlaysThrough.ShouldBeTrue("the control: inside its window");

        seek.Frames.DropSkip();

        seek.Moments.PlaysThrough.ShouldBeFalse();
    }

    /// <summary>
    /// **The pre-roll's cull is the draw's** (B876): each window tick collates over the leaves its camera's main view lists
    /// (`ViewLeaves`, the PVS walk the draw's world list comes from), not every leaf, so a leaf the camera's cluster cannot see
    /// is never collated, inside the frustum or not. The control: with no map's walk the window collates over every leaf.
    /// </summary>
    [Test]
    public void Seek_TheWindowsTicks_CollateOverTheCamerasWorldList()
    {
        Seeker everyLeaf = new();

        everyLeaf.Frames.CameraAt = static _ => OneWayLeaves.Camera(300f);
        everyLeaf.Show(450d);

        everyLeaf.Models.WorldView.ShouldNotBeNull().Views.MainLeaves.ShouldBeNull("the control: no map's walk, every leaf");

        Seeker seek = new();

        seek.Frames.ViewLeaves = new ViewLeaves(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), skyArea: -1);
        seek.Frames.CameraAt = static _ => OneWayLeaves.Camera(300f);
        seek.Show(450d);

        seek.Models.WorldView.ShouldNotBeNull().Views.MainLeaves.ShouldBe([OneWayLeaves.Above], "the leaf below is out of the camera's PVS");
    }

    /// <summary>The jumping demo's first blast (<see cref="SyntheticPlayer.GestureSnapshot.Blasts"/>).</summary>
    private const int FirstBlast = 110;

    /// <summary>The ticks from one of the jumping demo's blasts to the next.</summary>
    private const int BlastEvery = 20;

    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f);

    private static readonly (float X, float Y, float Z) EarsRight = (0f, -1f, 0f);

    /// <summary>A sound presenter with a demo open, its catalog one script of three waves.</summary>
    private static SoundPresenter DeckPresenter()
    {
        SoundPresenter sound = ScriptWaveDeckConformanceTests.Presenter([], ScriptWaveDeckConformanceTests.Entry(0, "a.wav", "b.wav", "c.wav"));

        sound.DemoOpen = true;

        return sound;
    }

    /// <summary>
    /// **A seek's deck is a function of its tick alone** (D270; B876 review 7 H, the lead's design): the same seek to 450
    /// twice in one session, with the HUD dealing a script at 800 in between, lands the same deck — a fresh one with the
    /// window's view deals (none here). The control: the HUD sound moved the deck.
    /// </summary>
    [Test]
    public void Seek_TheSameTwiceWithAHudSoundHeardBetween_LandsTheSameDeck()
    {
        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound);

        string Land(double tick)
        {
            seek.Show(tick);
            sound.Update(new ScriptWaveDeckConformanceTests.Silent(), (int)tick, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard());

            return sound.DeckFingerprint;
        }

        string first = Land(450d);
        string before = Land(800d);

        seek.Frames.HudSound(800, ScriptWaveDeckConformanceTests.Script, hudReplaying: false);
        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), 800, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard());
        sound.DeckFingerprint.ShouldNotBe(before, "the control: the HUD's sound was dealt");

        Land(450d).ShouldBe(first);
    }

    /// <summary>
    /// **The presenter-level oracle, the whole frame** (D270, above Valve; B876 item 4): a cold seek to 450, a forward skip to
    /// 800 and a rewind to 450, each through the production <see cref="FramePresenter"/> with a playing transport, land on
    /// the frame a playthrough one frame a tick — the same presenter, played frames, the same camera — draws there: the
    /// host's whole state (<c>DemoHost.Digest</c>, the scout's cycle and feet in it), the props drawn from it, the vision flags
    /// and the view's sound deck after the frame's update. The control: the two targets' frames differ.
    /// </summary>
    /// <remarks>
    /// Not here: corpses (no death), the HUD feed's entries (no HUD scheme outside an install; `FramePresenterHudTests` holds its
    /// events and flags), vision flags that move (the scout demo is built without the install's facts, so both sides draw none),
    /// B878's camera-dependent bone setups and `r_lightaverage` (no map with leaves and lighting).
    /// </remarks>
    [Test]
    public void Seek_ColdForwardAndRewind_LandOnThePlaythroughsWholeFrame()
    {
        SoundPresenter playedSound = DeckPresenter();
        using DemoPlayback playedWalk = Walked();
        Seeker played = new(playedSound, playedWalk) { Playing = true };
        Dictionary<int, string> drew = [];

        played.EntitiesOnly();

        // Every frame inside a host frame, as production's are (review 7 D).
        for (int tick = Entered; tick <= 800; tick++)
        {
            played.Frames.HostFrame(true);

            if (tick == Entered)
            {
                played.Show(tick);
            }
            else
            {
                played.Play(tick);
            }

            drew[tick] = Landed(played, playedSound, tick);
            played.Frames.HostFrame(false);
        }

        SoundPresenter sound = DeckPresenter();
        using DemoPlayback walk = Walked();
        Seeker seek = new(sound, walk) { Playing = true };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();

        string Seek(int tick)
        {
            seek.Frames.HostFrame(true);

            try
            {
                seek.Show(tick);

                return Landed(seek, sound, tick);
            }
            finally
            {
                seek.Frames.HostFrame(false);
            }
        }

        drew[450].ShouldNotBe(drew[800], "the control: the two targets' frames differ");

        Seek(450).ShouldBe(drew[450], "a cold seek to 450");
        Seek(800).ShouldBe(drew[800], "a forward skip to 800");
        Seek(450).ShouldBe(drew[450], "a rewind to 450");
    }

    /// <summary>
    /// **A forward seek forgets what the view built up on an entity before it** (D270): the window poses the playthrough's
    /// frames from nothing, so a light history kept from the ticks jumped from would be averaged into the target's, which
    /// playing there never drew. The control: a played frame keeps it.
    /// </summary>
    [Test]
    public void Seek_Forward_ForgetsTheLightHistoryOfTheEntitiesDrawnBefore()
    {
        using DemoPlayback playback = Walked();
        Seeker seek = new(playback: playback) { Playing = true };

        seek.EntitiesOnly();
        seek.Show(200d);
        seek.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
        LitAt(1f).ShouldBe(1f, "the first draw stores what it is given");

        seek.Play(201d);
        LitAt(5f).ShouldBe(1f, "the control: a played frame keeps the history, and no time has passed to blend");

        seek.Show(800d);
        LitAt(5f).ShouldBe(5f);

        // One instant throughout, so a kept history answers what it stored and a forgotten one what it is given.
        float LitAt(float grey)
        {
            (float, float, float) face = (grey, grey, grey);

            return seek.Models.LightAverage.Draw(
                1, "model", null, new AmbientCube(face, face, face, face, face, face), null, [], 0f, 0f, 0f, 1d, 0, null).Cube.PositiveX.Red;
        }
    }

    /// <summary>
    /// **A playing seek to a fraction draws its whole tick as its own frame first** (B876 review 8, 5b; Fable L2): the
    /// playthrough's frames are one a tick, so the one before 450.5 is 450's; the window poses 450 as a played frame and the
    /// landing is 450.5's. The control: a playthrough that went from 449 straight to 450.5 lands another frame.
    /// </summary>
    [Test]
    public void Seek_PlayingToAFraction_LandsOnThePlaythroughThroughItsWholeTick()
    {
        string Played(bool throughTheWholeTick)
        {
            SoundPresenter playedSound = DeckPresenter();
            using DemoPlayback playedWalk = Walked();
            Seeker played = new(playedSound, playedWalk) { Playing = true };
            string drew = string.Empty;

            played.EntitiesOnly();

            for (int tick = Entered; tick <= (throughTheWholeTick ? 450 : 449); tick++)
            {
                played.Frames.HostFrame(true);

                if (tick == Entered)
                {
                    played.Show(tick);
                }
                else
                {
                    played.Play(tick);
                }

                Landed(played, playedSound, tick);
                played.Frames.HostFrame(false);
            }

            played.Frames.HostFrame(true);
            played.Play(450.5d);
            drew = Landed(played, playedSound, 450);
            played.Frames.HostFrame(false);

            return drew;
        }

        SoundPresenter sound = DeckPresenter();
        using DemoPlayback walk = Walked();
        Seeker seek = new(sound, walk) { Playing = true };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();
        seek.Frames.HostFrame(true);
        seek.Show(450.5d);
        string sought = Landed(seek, sound, 450);
        seek.Frames.HostFrame(false);

        string expected = Played(throughTheWholeTick: true);

        Played(throughTheWholeTick: false).ShouldNotBe(expected, "the control: the frame at 450 is part of the picture");
        sought.ShouldBe(expected);
    }

    /// <summary>
    /// **A seek made paused lands on what playing to the tick and then pausing draws** (D270; B876 review 7 C): the window's
    /// ticks are the playthrough's played frames, so they sample as playing whatever the transport says, and only the landing
    /// is paused. Each side in host frames, as production's are. The control: the paused frame differs from the played one.
    /// </summary>
    [Test]
    public void Seek_WhilePaused_LandsOnPlayingToItThenPausing()
    {
        SoundPresenter playedSound = DeckPresenter();
        using DemoPlayback playedWalk = Walked();
        Seeker played = new(playedSound, playedWalk) { Playing = true };
        string playedFrame = string.Empty;

        played.EntitiesOnly();

        for (int tick = Entered; tick <= 450; tick++)
        {
            played.Frames.HostFrame(true);

            if (tick == Entered)
            {
                played.Show(tick);
            }
            else
            {
                played.Play(tick);
            }

            playedFrame = Landed(played, playedSound, tick);
            played.Frames.HostFrame(false);
        }

        played.Playing = false;
        played.Frames.HostFrame(true);
        played.Play(450);
        string paused = Landed(played, playedSound, 450);
        played.Frames.HostFrame(false);

        SoundPresenter sound = DeckPresenter();
        using DemoPlayback walk = Walked();
        Seeker seek = new(sound, walk) { Playing = false };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();
        seek.Frames.HostFrame(true);
        seek.Show(450);
        string sought = Landed(seek, sound, 450);
        seek.Frames.HostFrame(false);

        paused.ShouldNotBe(playedFrame, "the control: a paused frame is another frame");
        sought.ShouldBe(paused);
    }

    /// <summary>The camera both sides watch through: behind the scout, looking along x at him.</summary>
    private static readonly FreeCamera Watching = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>One frame's pose and sound update after its show, and everything the oracle compares.</summary>
    private static string Landed(Seeker seeker, SoundPresenter sound, int tick)
    {
        seeker.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
        seeker.Drawn.ShouldNotBeEmpty("the instrument: the scout is drawn");

        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, move: seeker.Frames.Skip, host: seeker.Heard());

        return $"{seeker.Host?.PlaybackTick} {seeker.Host?.Digest()} {string.Join(' ', seeker.Drawn)} " +
            $"vision {(seeker.Moments.Source as DemoMoments)?.Vision?.Vision} deck {sound.DeckFingerprint}";
    }

    /// <summary>A pipeline of the test's own, wired as the window's is.</summary>
    private sealed class Pipe
    {
        private Pipe(DemoMoments whole)
        {
            PropModels.ModelFrames frames = ScoutFrames();

            Models = new() { Geometry = _ => frames };
            Moment = new MomentScene(Models, new ViewmodelScene(), NullLogger.Instance) { Appearance = new Scout() };
            Moments = new MomentPresenter(Moment, new FrameLedger(), NullLogger.Instance) { Source = whole };
            Moments.Hear(Models);
            Timeline = whole;
        }

        public EntityModelSet Models { get; }

        public MomentScene Moment { get; }

        public MomentPresenter Moments { get; }

        public DemoMoments Timeline { get; }

        public static Pipe Over(DemoMoments whole) => new(whole);

        /// <summary>A stand, a run and a float, each one cycle a second (as `SeekDrawsThePlaythroughTests`).</summary>
        private static PropModels.ModelFrames ScoutFrames()
        {
            PropModels.SkinnedModel model = SyntheticSkinnedModel.WithFlags(
                ("ACT_MP_RUN_PRIMARY", Looping),
                ("ACT_MP_RELOAD_STAND_PRIMARY", 0),
                ("ACT_MP_STAND_PRIMARY", Looping),
                ("ACT_MP_JUMP_FLOAT_PRIMARY", Looping));

            return new(
                [
                    new PropVertex[]
                    {
                        new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                        new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                        new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                    },
                ],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true],
                Skinned: model with
                {
                    Models = [AnimatedStudioBytes.OneSecondLoop(animations: 4)],
                })
            {
                HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
            };
        }
    }

    /// <summary>
    /// A playback of <see cref="Bytes"/> as the window's, its walk run to the end so no jump waits on it.
    /// </summary>
    private static DemoPlayback Walked()
    {
        DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => new ClientEntityList(_ => false), 0);

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        return playback;
    }

    /// <summary>A frame presenter over a pipeline of the window's, whose show builds the moment as the window's does.</summary>
    /// <remarks>
    /// Given a playback (<see cref="Walked"/>), its moments run that host as the window's do: a frame shown lands it, and what
    /// it read is what the frame hears (D283).
    /// </remarks>
    private sealed class Seeker
    {
        private readonly Pipe _pipe;
        private int _jumps;

        public Seeker(SoundPresenter? sound = null, DemoPlayback? playback = null, byte[]? demo = null)
        {
            _pipe = Pipe.Over(Hosted.Build(demo ?? Bytes));

            if (playback is not null)
            {
                _pipe.Moments.Source = new DemoMoments(playback, DemoPreRead.Read(Bytes)) { Jumps = () => _jumps };
            }

            Frames = new FramePresenter(
                _pipe.Models,
                _pipe.Moment,
                _pipe.Moments,
                sound ?? new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
                Render,
                NullLogger.Instance);
        }

        public DemoMoments Timeline => (_pipe.Moments.Source as DemoMoments) ?? _pipe.Timeline;

        /// <summary>The host the last frame was drawn from, or null with no playback.</summary>
        public DemoHost? Host => (_pipe.Moments.Source as DemoMoments)?.Playback?.Host;

        /// <summary>What the last frame drew, a prop each: who, on what model, posed how.</summary>
        public IEnumerable<string> Drawn => _pipe.Moment.Drawn.Select(static prop => $"{prop.EntityIndex} {prop.ModelPath} {prop.Pose}");

        public EntityModelSet Models => _pipe.Models;

        public MomentPresenter Moments => _pipe.Moments;

        /// <summary>What the host has read, as production's sound pass asks it (`ViewerPresenter.Sound`).</summary>
        public HostReads? Heard() => HostReads.Of(Host);

        /// <summary>
        /// Entities only on every frame (no effects or HUD to build without an install). **Not simulating only** (B876 review
        /// 7 A): the played frames set bones up as production's do, and the seek's pre-roll sets its own flags.
        /// </summary>
        public void EntitiesOnly() => _pipe.Moment.EntitiesOnly = true;

        public FramePresenter Frames { get; }

        public RecordingLogger Render { get; } = new();

        public List<double> Shown { get; } = [];

        /// <summary>Whether the transport plays: each frame then covers a tick of demo time, and its moment is a playing one.</summary>
        public bool Playing { get; set; }

        public void Show(double tick) => Frames.ShowMomentOver(Window(tick), tick, Shows, ++_jumps);

        /// <summary>
        /// The client's running clock as production's window last placed it (`FlyCamera`), a frame behind the transport, or
        /// null for the transport's own; every frame production gives reads it, `StepSkip`'s too (Fable, step 2a reviews 7, 9).
        /// </summary>
        public bool? Client { get; set; }

        public ViewFrame Window(double shown)
        {
            if (Client is not { } running)
            {
                return Frame(shown);
            }

            double seconds = running ? Timeline.IntervalPerTick : 0d;

            return Frame(shown) with { Playing = running, DemoFrameSeconds = seconds };
        }

        /// <summary>A played frame: the transport moved without a jump (D221).</summary>
        public void Play(double tick) => Frames.ShowMomentOver(Window(tick), tick, Shows, _jumps);

        /// <summary>The map on, or null for none.</summary>
        public LoadedMap? Loaded { get; init; }

        /// <summary>The frame's demo time, when not the transport's: a held frame's is zero while playing (D292).</summary>
        public double? DemoSeconds { get; set; }

        /// <summary>
        /// A frame as production's window gives it: its <see cref="ViewFrame.Playing"/> the client's running clock, stopped
        /// while a seek is held, and the transport's own pause beside it (step 2a review 7).
        /// </summary>
        public ViewFrame Frame(double shown) =>
            new(Timeline, Loaded, null, (int)shown, shown, Playing && !Frames.Holding, false, null, 1280, 720, 0.016f, DemoSeconds ?? (Playing && !Frames.Holding ? Timeline.IntervalPerTick : 0d), true, true, true) { TransportPaused = !Playing };

        private ViewFrame Shows(double shown)
        {
            Shown.Add(shown);
            _pipe.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: Playing));

            return Window(shown);
        }
    }

    private sealed class Scout : IPlayerAppearance
    {
        public string? ModelOf(int playerClass) => "models/player/scout.mdl";

        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => "PRIMARY";

        public string? Hands(int playerClass) => null;

        public SceneTaunt? TauntForScene(string scene) => null;

        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
    }
}
