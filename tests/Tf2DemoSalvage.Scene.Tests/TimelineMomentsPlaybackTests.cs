using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// One class drawn end to end by the demo player being rebuilt as TF2's (D283 step 5): <see cref="TimelineMoments.PropsAt"/>
/// runs the host to the drawn tick and hands the renderer that class's prop where the host draws it.
/// </summary>
/// <remarks>
/// The host here runs at two ticks of interpolation and the timeline at Valve's default eight, so the two draw a moving
/// prop in different places and the test can tell whose answer reached the renderer.
/// </remarks>
public sealed class TimelineMomentsPlaybackTests
{
    private const int Prop = SyntheticProp.PropEntityIndex;

    private static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    /// <summary>A prop stepping ten units a tick from tick 0, as a real recording's first packet follows its synctick.</summary>
    private static byte[] Stepping()
    {
        (int, int, int?, float?, bool)[] frames =
            [.. Enumerable.Range(0, 40).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * 10f), true))];
        return SyntheticProp.DemoWithMotion(frames);
    }

    private static (TimelineMoments Moments, DemoPlayback Playback) Moments(
        IReadOnlySet<string> played, byte[]? hosted = null, Func<int>? jumps = null)
    {
        byte[] demo = Stepping();
        DemoPlayback playback = new(
            SyntheticDemo.Synced(hosted ?? demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25);
        return (new TimelineMoments(DemoTimeline.Build(demo)) { Playback = playback, PlayedClasses = played, Jumps = jumps }, playback);
    }

    /// <summary>
    /// A dead player with a Pyro-override hat, recorded by a spectator so <c>tf_spectate_pyrovision</c> decides: a corpse at
    /// the first packet, deleted at 104, and a second made at 105, after a render, still held at the file's last packet, 110.
    /// The first has no render before it.
    /// </summary>
    private static byte[] SpectatedPyroHat() =>
        SyntheticPlayer.DemoOfACorpse(
            3, string.Empty, gear: true, pyroHat: true, recorderTeam: 1,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)], turnsLater: [(110, 0f)]);

    private const int SecondCorpseTick = 105;

    private static TimelineMoments Spectating(byte[] demo, Func<string?> pyrovision, DemoPlayback? playback = null) =>
        new(DemoTimeline.Build(demo, models: new StudioModelFacts(_ => null)))
        {
            Playback = playback,
            ClassModels = () => playerClass => $"models/class{playerClass}.mdl",
            WatcherConVar = name => name == "tf_spectate_pyrovision" ? pyrovision() : null,
        };

    /// <summary>The second corpse's worn models, drawn at a tick: the props hung on it, the second in the list.</summary>
    private static List<string> DrawnModels(TimelineMoments moments, double tick)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props);
        return [.. props.Where(prop => prop.AttachedTo == RagdollProps.FirstCorpseEntityIndex + 1).Select(prop => prop.ModelPath)];
    }

    /// <summary>
    /// **A corpse's hat is drawn as the flags of the render before it was made chose** (B873; `c_tf_player.cpp:10219`,
    /// `:10232`), the same whichever list draws it: a spectator with <c>tf_spectate_pyrovision 1</c> sees the Pyro override on
    /// the timeline's corpse and on the host's. The control: with 0, the wire's hat on both.
    /// </summary>
    /// <param name="pyrovision">The watcher's cvar.</param>
    /// <param name="hosted">Whether a host draws the corpse.</param>
    /// <param name="expected">The hat drawn.</param>
    [TestCase("1", false, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_ATimelineCorpseUnderSpectatePyrovision_WearsTheOverride")]
    [TestCase("1", true, SyntheticPlayer.CorpsePyroHat, TestName = "PropsAt_AHostCorpseUnderSpectatePyrovision_WearsTheOverride")]
    [TestCase("0", false, SyntheticPlayer.CorpseHat, TestName = "PropsAt_ATimelineCorpseWithoutPyrovision_WearsTheWiresHat")]
    [TestCase("0", true, SyntheticPlayer.CorpseHat, TestName = "PropsAt_AHostCorpseWithoutPyrovision_WearsTheWiresHat")]
    public void PropsAt_ACorpsesHat_WearsTheFlagsOfItsCreation(string pyrovision, bool hosted, string expected)
    {
        byte[] demo = SpectatedPyroHat();
        using DemoPlayback? playback = hosted
            ? new DemoPlayback(SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => false), 0.25)
            : null;
        TimelineMoments moments = Spectating(demo, () => pyrovision, playback);

        List<string> drawn = DrawnModels(moments, SecondCorpseTick + 1);

        (moments.CorpsesAt() == moments.Playback?.Host.Corpses.All).ShouldBe(hosted);
        drawn.ShouldBe([SyntheticPlayer.CorpseSecondHat, expected]);
    }

    /// <summary>
    /// **The render before the corpse's tick, baked at the first ask** (`c_tf_player.cpp:10219`, `:10232`: the gib keeps the
    /// model it was given): what an event at that tick finds (<see cref="TimelineMoments.VisionPlayedBefore"/>), kept when the
    /// cvar changes after; another tick asked after reads the cvar then. Without the install's facts, none.
    /// </summary>
    [Test]
    public void CorpseGearVision_AskedTwiceAcrossACvarChange_KeepsTheFirstAnswer()
    {
        byte[] demo = SpectatedPyroHat();
        string? store = "1";
        TimelineMoments moments = Spectating(demo, () => store);
        int? eventFinds = Spectating(demo, () => "1").VisionPlayedBefore(
            new SceneGameEvent(SecondCorpseTick, "player_death", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = 0 });

        (int Vision, int WeaponVision) first = moments.CorpseGearVision(SecondCorpseTick);
        store = "0";

        (first.Vision, eventFinds, moments.CorpseGearVision(SecondCorpseTick).Vision, moments.CorpseGearVision(SecondCorpseTick + 1).Vision)
            .ShouldBe((VisionModels.PyroFlag, (int?)VisionModels.PyroFlag, VisionModels.PyroFlag, 0));
        new TimelineMoments(DemoTimeline.Build(demo)).CorpseGearVision(SecondCorpseTick).ShouldBe((0, 0), "no facts");
    }

    /// <summary>
    /// **Asked for the corpse's first tick**, whatever tick is drawn: <see cref="RagdollProps.Fill"/> resolves the gear with
    /// the flags of the corpse's creation, not of the frame.
    /// </summary>
    [Test]
    public void Fill_ACorpseDrawnLater_AsksForItsFirstTicksFlags()
    {
        SceneRagdoll corpse = DemoTimeline.Build(SpectatedPyroHat()).Corpses[1];
        List<int> asked = [];
        List<SceneProp> props = [];

        RagdollProps.Fill([corpse], SecondCorpseTick + 2, playerClass => $"models/class{playerClass}.mdl", props, gearVision: tick =>
        {
            asked.Add(tick);
            return (VisionModels.PyroFlag, VisionModels.PyroFlag);
        });

        (string.Join(",", asked.Distinct()), corpse.FirstTick, props.Any(prop => prop.ModelPath == SyntheticPlayer.CorpsePyroHat))
            .ShouldBe(($"{SecondCorpseTick}", SecondCorpseTick, true));
    }

    /// <summary>
    /// **A vision override is loaded as worn too** (`c_baseentity.cpp:2494-2532`): it is drawn bone-merged on the same parent,
    /// a corpse's hat among them, so it needs its skeleton. The control: the wire's hat.
    /// </summary>
    [Test]
    public void From_AWearableWithAPyroOverride_ListsTheOverride()
    {
        HashSet<string> worn = WornModels.From(DemoTimeline.Build(SpectatedPyroHat()).Props, []);

        (worn.Contains(SyntheticPlayer.CorpseHat), worn.Contains(SyntheticPlayer.CorpsePyroHat)).ShouldBe((true, true));
    }

    private static bool Drawn(TimelineMoments moments, double tick)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props);
        return props.Any(prop => prop.EntityIndex == Prop);
    }

    private static float DrawnX(TimelineMoments moments, double tick, bool interpolating = true)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props, interpolating: interpolating);
        return props.Single(prop => prop.EntityIndex == Prop).Pose.X;
    }

    /// <summary>
    /// The corpses drawn are the ones the landed host's entity list created (D283 group F, finding 118), not the timeline's
    /// whole-demo list. The host plays a demo whose corpse is a scout's, the timeline one whose corpse is a soldier's, so
    /// the drawn model says whose list reached the renderer. The control: with no host, the timeline's soldier.
    /// </summary>
    [Test]
    public void PropsAt_ACorpseTheHostCreated_IsDrawnFromTheHostsList()
    {
        const int Scout = 1;
        const int Soldier = 3;
        byte[] drawnByTheTimeline = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty);
        static string? ClassModel(int playerClass) => $"models/class{playerClass}.mdl";

        string Drawn(TimelineMoments moments)
        {
            List<SceneProp> props = [];
            moments.PropsAt(101d, props);
            return props.Single(prop => prop.EntityIndex == RagdollProps.FirstCorpseEntityIndex).ModelPath;
        }

        Drawn(new TimelineMoments(DemoTimeline.Build(drawnByTheTimeline)) { ClassModels = () => ClassModel })
            .ShouldBe("models/class3.mdl", "the control: the timeline's corpse");

        using DemoPlayback playback = new(
            SyntheticDemo.Synced(SyntheticPlayer.DemoOfACorpse(Scout, string.Empty)),
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            0.25);
        Drawn(new TimelineMoments(DemoTimeline.Build(drawnByTheTimeline)) { Playback = playback, ClassModels = () => ClassModel })
            .ShouldBe("models/class1.mdl");
    }

    /// <summary>
    /// **The last landed host's corpses, wherever the drawn tick stands** (D283 group F review, item 4): past `dem_stop`, a
    /// frame held inside a tick, a fractional step back. The host's demo has a scout's corpse, the timeline's a soldier's.
    /// The control: before the host has read anything, the timeline's.
    /// </summary>
    /// <param name="drawn">The ticks drawn, in order.</param>
    /// <param name="expectedClass">The class of the first corpse then.</param>
    [TestCase(new double[0], 3, TestName = "CorpsesAt_BeforeAnyHostFrame_IsTheTimelines")]
    [TestCase(new[] { 101d, 1000d }, 1, TestName = "CorpsesAt_PastTheDemosStop_IsTheLastHosts")]
    [TestCase(new[] { 101d, 101.4d }, 1, TestName = "CorpsesAt_InsideATick_IsTheLastHosts")]
    [TestCase(new[] { 103d, 102.5d }, 1, TestName = "CorpsesAt_AStepBack_IsTheLastHosts")]
    public void CorpsesAt_OnceAHostHasRead_IsTheHostsWhereverTheTickStands(double[] drawn, int expectedClass)
    {
        ArgumentNullException.ThrowIfNull(drawn);

        // The corpse leaves at 110, so the host still plays at 101 to 103 and has stopped by 1000.
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(SyntheticPlayer.DemoOfACorpse(1, string.Empty, corpseLater: [(110, EntityUpdateType.Leave)])),
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false),
            0.25);
        TimelineMoments moments = new(DemoTimeline.Build(SyntheticPlayer.DemoOfACorpse(3, string.Empty))) { Playback = playback };

        foreach (double tick in drawn)
        {
            moments.PropsAt(tick, []);
        }

        moments.CorpsesAt().ShouldHaveSingleItem().PlayerClass.ShouldBe(expectedClass);
    }

    [Test]
    public void PropsAt_APlayedClass_IsDrawnWhereTheHostDrawsIt()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(new HashSet<string>(StringComparer.Ordinal) { "CDynamicProp" });
        using (playback)
        {
            List<(double Tick, float Drawn, float Host)> frames = [];
            for (double tick = 12d; tick < 30d; tick += 0.6)
            {
                float drawn = DrawnX(moments, tick);
                frames.Add((tick, drawn, playback.Host.Entities!.Get(Prop)!.Origin[0]));
            }

            frames.ShouldAllBe(frame => BitConverter.SingleToInt32Bits(frame.Drawn) == BitConverter.SingleToInt32Bits(frame.Host));
        }
    }

    /// <summary>
    /// The control for the test above: the host, two ticks behind, draws the prop six ticks (sixty units) ahead of the
    /// timeline's eight, so a drawn pose that is the host's cannot be the timeline's.
    /// </summary>
    [Test]
    public void PropsAt_APlayedClass_IsNotWhereTheTimelineDrawsIt()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(new HashSet<string>(StringComparer.Ordinal) { "CDynamicProp" });
        using (playback)
        {
            DemoTimeline timeline = DemoTimeline.Build(Stepping());
            List<SceneProp> props = [];
            timeline.PropsAt(20d, props);

            // A twentieth: the host's float render clock near 15 s (0.0102 units measured).
            (DrawnX(moments, 20d) - props.Single(prop => prop.EntityIndex == Prop).Pose.X).ShouldBe(60f, 0.05f);
        }
    }

    /// <summary>
    /// The host is the client's entity list: where it holds no entity of the class at that index, TF2 has none to draw,
    /// whatever the timeline's track says (f12 `cp_process`, door 428 whose index a `CSceneEntity` took at 34486).
    /// </summary>
    /// <param name="hostClass">
    /// The class the host's demo networks at the index; null for a demo whose one entity is at another index.
    /// </param>
    [TestCase("CSceneEntity")]
    [TestCase(null)]
    public void PropsAt_APlayedClassTheHostDoesNotHoldAtItsIndex_IsNotDrawn(string? hostClass)
    {
        byte[] hosted = hostClass is null
            ? SyntheticAnimatingProp.Demo(
                [string.Empty, SyntheticProp.ModelPath],
                [.. Enumerable.Range(0, 40).Select(tick => (tick, 1, Array.Empty<float>(), (float?)null, (int?)null))])
            : SyntheticProp.DemoWithMotionAs(
                hostClass,
                [.. Enumerable.Range(0, 40).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * 10f), true))]);

        (TimelineMoments moments, DemoPlayback playback) =
            Moments(new HashSet<string>(StringComparer.Ordinal) { SyntheticProp.PropClassName }, hosted);
        using (playback)
        {
            // The control: the same timeline with the class not played draws it.
            Drawn(new TimelineMoments(DemoTimeline.Build(Stepping())), 20d).ShouldBeTrue();

            Drawn(moments, 20d).ShouldBeFalse();
        }
    }

    /// <summary>
    /// Only an entity in the render list is drawn (`UpdateVisibility`, `c_baseentity.cpp:1370`): one the host has taken out,
    /// here by making it dormant (`SetDormant`, `:4015-4024`), is not, though the timeline's track still holds it.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void PropsAt_APlayedEntityOutOfTheRenderList_IsNotDrawn(bool dormant, bool drawn)
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(new HashSet<string>(StringComparer.Ordinal) { "CDynamicProp" });
        using (playback)
        {
            Drawn(moments, 12d).ShouldBeTrue();
            if (dormant)
            {
                ClientEntityList.NotifyShouldTransmit(playback.Host.Entities!.Get(Prop)!, transmit: false);
            }

            Drawn(moments, 12.6d).ShouldBe(drawn);
        }
    }

    [Test]
    public void PropsAt_AClassNotPlayed_IsDrawnOffTheTimeline()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(new HashSet<string>(StringComparer.Ordinal));
        using (playback)
        {
            DemoTimeline timeline = DemoTimeline.Build(Stepping());
            List<SceneProp> props = [];
            timeline.PropsAt(20d, props);

            DrawnX(moments, 20d).ShouldBe(props.Single(prop => prop.EntityIndex == Prop).Pose.X);
        }
    }

    /// <summary>
    /// D284: a jump the walk ahead has yet to reach draws the timeline's prop until the walk passes it, then the host's.
    /// The two differ by sixty units here (the control above), so each answer is told apart. B931: the same distance
    /// played, with no jump, is one frame, drawn by the host at once. The jump is kept until it lands, through a frame
    /// that waits and through a paused frame (which runs no playback), and taken once: the next frame, five ticks on, is
    /// one played frame, where a replay would run five (B931 review 1).
    /// </summary>
    [TestCase(true, false)]
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void PropsAt_FarAheadOfTheWalk_IsDrawnOffTheTimelineOnlyAfterAJump(bool jump, bool jumpWhilePaused)
    {
        int jumps = 0;
        (TimelineMoments moments, DemoPlayback playback) =
            Moments(new HashSet<string>(StringComparer.Ordinal) { "CDynamicProp" }, jumps: () => jumps);
        using (playback)
        {
            List<SceneProp> props = [];
            DemoTimeline.Build(Stepping()).PropsAt(30d, props);
            float timeline = props.Single(prop => prop.EntityIndex == Prop).Pose.X;
            DrawnX(moments, 5d);
            playback.WalkFrame().ShouldBeTrue();
            jumps += jump ? 1 : 0;

            if (!jump)
            {
                DrawnX(moments, 30d).ShouldBe(playback.Host.Entities!.Get(Prop)!.Origin[0]);
                DrawnX(moments, 30d).ShouldNotBe(timeline);
                return;
            }

            if (jumpWhilePaused)
            {
                DrawnX(moments, 30d, interpolating: false);
            }

            int waiting = playback.RecordedFrames;
            DrawnX(moments, 30d).ShouldBe(timeline);
            DrawnX(moments, 30d).ShouldBe(timeline, "still waiting: the jump is kept until it lands");
            playback.RecordedFrames.ShouldBe(waiting, "a waiting jump runs no frame");

            while (playback.WalkFrame())
            {
                // The walk, stepped to `dem_stop`.
            }

            DrawnX(moments, 30d).ShouldBe(playback.Host.Entities!.Get(Prop)!.Origin[0]);
            DrawnX(moments, 30d).ShouldNotBe(timeline);

            int landed = playback.RecordedFrames;
            DrawnX(moments, 35d);
            playback.RecordedFrames.ShouldBe(landed + 1, "the jump is taken once: the next frame is played");
        }
    }

    /// <summary>A paused frame draws the last received position (B399), which the host does not model: the timeline's.</summary>
    [Test]
    public void PropsAt_APausedFrame_IsDrawnOffTheTimeline()
    {
        (TimelineMoments moments, DemoPlayback playback) = Moments(new HashSet<string>(StringComparer.Ordinal) { "CDynamicProp" });
        using (playback)
        {
            DemoTimeline timeline = DemoTimeline.Build(Stepping());
            List<SceneProp> props = [];
            timeline.PropsAt(20d, props, interpolating: false);

            DrawnX(moments, 20d, interpolating: false).ShouldBe(props.Single(prop => prop.EntityIndex == Prop).Pose.X);
        }
    }
}
