using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// On a real recording, every drawn no-interpolation flag is "the newest update toggled the parity" (B880 review 3).
/// </summary>
/// <remarks>
/// **The output-level assertion for the update-scoped test**: `IsNoInterpolationFrame()` holds from the toggling update
/// until the entity's next (`c_baseentity.h:2164-2167`, `c_baseentity.cpp:2198`). The synthetic suite proves the rule;
/// this proves the production build reaches it on a real file, for both routes — a prop track's keyframes and a player's
/// frames. Counts are printed beside the assertions, so a zero denominator is visible.
/// </remarks>
public sealed class NoInterpolationFrameCorpusTests
{
    /// <summary>gcor's demo, the one `CLAUDE.md` names for end-to-end validation.</summary>
    private const string Specimen = "z1800";

    /// <summary>
    /// **A prop keyframe is flagged exactly when its discontinuity stamp moved from the keyframe before.** A toggling update
    /// stamps a new time, so it is always its own keyframe; a later update with no toggle keeps the stamp and clears the
    /// flag, so it is a new keyframe too; between them the track answers with the toggling keyframe.
    /// </summary>
    [Test]
    public void Build_OnARealRecording_FlagsAPropKeyframeExactlyWhenItsUpdateToggled()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo(Specimen));
        int flagged = 0;
        int keyframes = 0;

        foreach (ScenePropTrack track in timeline.Props)
        {
            IReadOnlyList<(int Tick, ScenePose Pose)> frames = track.Keyframes;

            for (int index = 0; index < frames.Count; index++)
            {
                keyframes++;
                ScenePose pose = frames[index].Pose;

                // Exact: a stamp the timeline wrote once and copied verbatim (B346).
#pragma warning disable S1244
                bool toggled = index > 0 && pose.DiscontinuitySeconds != frames[index - 1].Pose.DiscontinuitySeconds;
#pragma warning restore S1244

                pose.NoInterpolationFrame.ShouldBe(
                    toggled, $"entity {track.EntityIndex}'s keyframe at {frames[index].Tick}");

                flagged += pose.NoInterpolationFrame ? 1 : 0;
            }
        }

        TestContext.Out.WriteLine($"{Specimen}: {flagged} of {keyframes} prop keyframes flagged");
    }

    /// <summary>
    /// **A player frame is flagged on the packet its parity toggled**, and a flagged frame names a toggle at or before it.
    /// What a player's frames cannot show is whether the player was in a later packet's update, so the hold to the next
    /// update is the synthetic suite's (`NoInterpolationFrameConformanceTests`).
    /// </summary>
    [Test]
    public void Build_OnARealRecording_FlagsEveryTogglingPlayerUpdate()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo(Specimen));
        float interval = timeline.IntervalPerTick;
        int toggles = 0;
        int flagged = 0;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            foreach (ScenePlayer player in timeline.PlayersAt(tick))
            {
                double here = tick * interval;

                if (player.DiscontinuitySeconds > 0d && System.Math.Abs(player.DiscontinuitySeconds - here) < 1e-6)
                {
                    toggles++;
                    player.NoInterpolationFrame.ShouldBeTrue($"player {player.EntityIndex} toggled at {tick}");
                }

                if (player.NoInterpolationFrame)
                {
                    flagged++;
                    player.DiscontinuitySeconds.ShouldBeGreaterThan(0d, $"player {player.EntityIndex} at {tick}");
                    player.DiscontinuitySeconds.ShouldBeLessThanOrEqualTo(here + 1e-6, $"player {player.EntityIndex} at {tick}");
                }
            }
        }

        TestContext.Out.WriteLine($"{Specimen}: {toggles} toggling player frames, {flagged} flagged player frames");
    }
}
