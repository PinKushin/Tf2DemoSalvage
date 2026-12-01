using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A real match's client-side-animated props draw the same cycle and clock stepped tick by tick as a cold seek does (B876
/// review 4, item 6).
/// </summary>
/// <remarks>
/// **The output-level assertion for the client-side cycle** (CLAUDE.md, Fable): `FrameAdvance` runs every frame for every
/// entity on the client-side animation list (<c>c_baseanimating.cpp:5134-5146</c>), so what a frame draws depends on the
/// demo time only, never on which frames were sampled before it (B438). Review 4's item 1 broke exactly that — a settled
/// prop stepped forward kept its last wake's clock — with every synthetic test but the one written for it green.
/// `z1800`, a real match: sentries, dispensers and teleporters animate client-side.
/// </remarks>
public sealed class ClientSideCycleCorpusTests
{
    private const int Window = 3000;

    private const int Every = 250;

    /// <summary>
    /// One timeline sampled every tick of the window, a fresh one only at every 250th: each client-side-animated prop at
    /// those ticks hands the same seed, clock and moment, bit for bit. The control: such props are drawn at all, and some
    /// has played a nonzero clock, so the comparison reads the client's own cycle rather than two empty answers.
    /// </summary>
    [Test]
    public void PropsAt_ClientSideAnimatedPropsSteppedThroughARealMatch_DrawAsAColdSeekDoes()
    {
        byte[] bytes = File.ReadAllBytes(Corpus.Demo("z1800"));
        DemoTimeline stepped = DemoTimeline.Build(bytes);
        DemoTimeline cold = DemoTimeline.Build(bytes);
        List<SceneProp> steppedProps = [];
        List<SceneProp> coldProps = [];
        int compared = 0;
        int played = 0;

        for (int tick = stepped.FirstTick; tick < stepped.FirstTick + Window; tick++)
        {
            stepped.PropsAt(tick, steppedProps);

            if ((tick - stepped.FirstTick) % Every != Every - 1)
            {
                continue;
            }

            cold.PropsAt(tick, coldProps);
            Dictionary<int, ScenePose> coldByEntity = coldProps.ToDictionary(prop => prop.EntityIndex, prop => prop.Pose);

            foreach (SceneProp prop in steppedProps.Where(prop => prop.Pose.PlayedSeconds is not null))
            {
                coldByEntity.ShouldContainKey(prop.EntityIndex);
                ScenePose coldPose = coldByEntity[prop.EntityIndex];
                (prop.Pose.Cycle, prop.Pose.PlayedSeconds, prop.Pose.PlayedAtSeconds).ShouldBe(
                    (coldPose.Cycle, coldPose.PlayedSeconds, coldPose.PlayedAtSeconds),
                    $"entity {prop.EntityIndex} at {tick}");

                // The clock the frame plays, as the scene extends it: on the skip grid (B876) the track measures from the
                // grid frame its creation stamped at, so `PlayedSeconds` alone is 0 until a later change.
                // On curtime, as the scene extends it (item 5(e)).
                double now = stepped.Clock.HighestCurTickBetween(prop.Pose.AnimationJoinTick, tick) * (double)stepped.IntervalPerTick;
                double clock = prop.Pose.PlayedSeconds!.Value +
                    (System.Math.Max(0d, now - prop.Pose.PlayedAtSeconds) * prop.Pose.PlaybackRate);

                compared++;
                played += clock > 0d ? 1 : 0;
            }
        }

        TestContext.Out.WriteLine($"B876 z1800: {compared} client-side props compared, {played} with a played clock");

        compared.ShouldBeGreaterThan(0, "the control: the window draws client-side-animated props");
        played.ShouldBeGreaterThan(0, "the control: some has played its clock");
    }
}
