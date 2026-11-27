using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The overlay layers a real demo's props are drawn with are interpolated through the production build (B876 review 1).</summary>
/// <remarks>
/// **The output-level assertion the synthetic tests cannot make** (CLAUDE.md): `DemoTimeline`'s build hands each update's
/// overlay elements to the track (`LayerElements`) and the timeline samples it. Dropping that wiring turns the feature off
/// with every synthetic test green, and this fails. `z1800`, a real match: sentries carry two to four layers.
/// </remarks>
public sealed class LayerInterpolationCorpusTests
{
    private const int Window = 3000;

    /// <summary>
    /// Played tick by tick, some drawn layer's weight or cycle lies STRICTLY between the values the recording stated for that
    /// element at the two keyframes around the drawn moment — a value no keyframe holds, which only interpolation makes. And
    /// some element states a nonzero `m_flPrevCycle`: the property is decoded under that name from the real send table, or
    /// every guard's cycle would come from 0.
    /// </summary>
    [Test]
    public void PropsAt_ARealMatchsLayers_DrawBetweenTheirKeyframes()
    {
        byte[] bytes = File.ReadAllBytes(Corpus.Demo("z1800"));
        DemoTimeline timeline = DemoTimeline.Build(bytes);
        List<SceneProp> props = [];
        int between = 0;
        int layered = 0;
        bool prevCycleStated = false;

        for (int tick = timeline.FirstTick; tick < timeline.FirstTick + Window; tick++)
        {
            timeline.PropsAt(tick, props);

            foreach (SceneProp prop in props.Where(prop => prop.Pose.Layers.Count > 0))
            {
                layered++;

                ScenePropTrack track = timeline.Props.First(candidate =>
                    candidate.EntityIndex == prop.EntityIndex && candidate.AtKeyframe(tick) is not null);

                // The keyframe at or before the drawn moment, and the next whose element differs from it — under the
                // schedule the frame sampled with (review 2), not a constant delay.
                int target = tick - track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick)).TicksAt(tick);

                if (track.AtKeyframe(target) is not { } before)
                {
                    continue;
                }

                prevCycleStated |= before.LayerElements.Any(element => element.PrevCycle.CompareTo(0f) != 0);

                foreach (SceneAnimationLayer drawn in prop.Pose.Layers)
                {
                    if (drawn.Element >= before.LayerElements.Count)
                    {
                        continue;
                    }

                    SceneAnimationLayer from = before.LayerElements[drawn.Element];

                    if (NextDiffering(track, target, tick, drawn.Element, from) is not { } to || to.Sequence != from.Sequence)
                    {
                        continue;
                    }

                    if (Strictly(drawn.Weight, from.Weight, to.Weight) || Strictly(drawn.Cycle, from.Cycle, to.Cycle))
                    {
                        between++;
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"B876 z1800: {layered} layered props drawn, {between} layers strictly between keyframes");

        layered.ShouldBeGreaterThan(0, "the control: the window draws layered props");
        prevCycleStated.ShouldBeTrue("m_flPrevCycle is decoded from the real send table");
        // A floor, not "any" (review 2): 29 measured at review 1; a drop below 25 is a lost interpolation, not noise.
        between.ShouldBeGreaterThanOrEqualTo(25);
    }

    /// <summary>The element as the first keyframe after <paramref name="from"/> stated it differently, up to <paramref name="until"/>.</summary>
    private static SceneAnimationLayer? NextDiffering(ScenePropTrack track, int from, int until, int element, SceneAnimationLayer stated)
    {
        for (int tick = from + 1; tick <= until; tick++)
        {
            if (track.AtKeyframe(tick) is { } pose && element < pose.LayerElements.Count && pose.LayerElements[element] != stated)
            {
                return pose.LayerElements[element];
            }
        }

        return null;
    }

    private static bool Strictly(float value, float one, float other) =>
        (value > one && value < other) || (value < one && value > other);
}
