using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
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

    private static (TimelineMoments Moments, DemoPlayback Playback) Moments(IReadOnlySet<string> played)
    {
        byte[] demo = Stepping();
        DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, TwoTicks, _ => new ClientEntityList(_ => true), 0.25);
        return (new TimelineMoments(DemoTimeline.Build(demo)) { Playback = playback, PlayedClasses = played }, playback);
    }

    private static float DrawnX(TimelineMoments moments, double tick, bool interpolating = true)
    {
        List<SceneProp> props = [];
        moments.PropsAt(tick, props, interpolating: interpolating);
        return props.Single(prop => prop.EntityIndex == Prop).Pose.X;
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
