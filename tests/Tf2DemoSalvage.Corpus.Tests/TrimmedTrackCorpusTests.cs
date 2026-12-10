using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **A trimmed track answers as the untrimmed one, on a real match** (B920 round 4, item 2): a window resumed from a
/// checkpoint holds tracks trimmed at the checkpoint, and every answer it gives in the second after the cut must be the
/// whole timeline's — every prop's and player's drawn pose (`At`, which reads `Motion` and `OnTheListAt` for each
/// variable), at every tick and half tick.
/// </summary>
/// <remarks>
/// **Why `z1800`**: a real match, so the cut falls across players running, players standing still, and props at
/// rest. The era specimens are solo recordings with nobody else to trim. Two checkpoints, a third and two thirds of
/// the way in, both mid-round; the spacing is the viewer's (<see cref="TimelineWindows.SpacingSeconds"/>).
///
/// **A regression guard only: it cannot see the carry** (B920 round 5, item 5). The carry matters only after the
/// delay rises or the clock steps back, and the round-5 review found neither near either checkpoint of z1800 (read
/// from the walk, not measured here). `CheckpointSettleCarryConformanceTests` is the test that reddens without it.
///
/// **A guard, not a red-first test** (*sabotaged*): it passed before the round-4 carry and passes with the simulation
/// prime keyed 1,000 ticks off, since a variable at rest draws one value whichever target it samples. It reddens at
/// the first answered tick (the players, at 19182) when the simulation history keeps no tail before the cut. Moving
/// the track cut 10 or 200 ticks later reddened nothing: a checkpoint trims at its own tick, when the newest entry is
/// already older than any later cut, so the kept tail is the same.
/// </remarks>
public sealed class TrimmedTrackCorpusTests
{
    private const double AnsweredSeconds = 1d;

    [Test]
    [Explicit("Walks all of z1800 into checkpoints: past CI's 45-minute corpus job since B920, and unfinished after 21 minutes and 17 GB locally (2026-12-09). Guards TimelineWindows, which D283 step 6 deletes; until then CI loses its tail-trim witness, accepted (D285: no work on code D283 removes).")]
    public void Window_ACheckpointCutAcrossARealMatch_AnswersAsTheWholeTimeline()
    {
        string path = Corpus.Demo("z1800");
        DemoTimeline whole = TimelineCache.For(path);
        int spacing = (int)(TimelineWindows.SpacingSeconds / whole.IntervalPerTick);
        TimelineWindows walk = TimelineWindows.Walk(File.ReadAllBytes(path), spacing, new WindowSettings())
            .ShouldNotBeNull();
        int answered = (int)(AnsweredSeconds / whole.IntervalPerTick);
        long values = 0;

        foreach (int index in (int[])[walk.Ticks.Count / 3, walk.Ticks.Count * 2 / 3])
        {
            int start = walk.Ticks[index];
            DemoTimeline window = walk.Window(start, start + answered);

            for (double tick = start; tick <= start + answered; tick += 0.5)
            {
                List<(string Question, object? Answer)> expected = TimelineAnswers.At(whole, tick);
                List<(string Question, object? Answer)> actual = TimelineAnswers.At(window, tick);

                for (int question = 0; question < expected.Count; question++)
                {
                    (string hash, long count) = TimelineFingerprint.OfAnswer(expected[question].Answer);
                    values += count;
                    TimelineFingerprint.OfAnswer(actual[question].Answer).Hash
                        .ShouldBe(hash, $"{expected[question].Question} at {tick}, checkpoint {start}");
                }
            }
        }

        values.ShouldBeGreaterThan(answered * 1000L, "the control: a real match answers thousands of values a tick");
    }
}
