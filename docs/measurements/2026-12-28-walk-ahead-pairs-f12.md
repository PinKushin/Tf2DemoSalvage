# The walk ahead against the frame on f12, pair by pair (B1217)

## Observation

2026-12-28-walk-ahead-and-the-frame.md: on the busy SourceTV demo the frame was shorter in all three rounds with the walk held, by less than its walking runs differ among themselves. Three rounds did not settle it.

## Question

In a pair of runs next to each other, is the mean frame shorter with the walk held, in enough pairs and by enough to call it the walk's doing? And in which phases does the difference lie?

## Method

That file's, on `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000 alone, with the same switch (the walk asleep once it is at tick 31200, never committed): five new pairs, the order within a pair turned round from one to the next, the whole of each closing report kept. The two runs of a pair are compared with each other,
never the means of all. Its three pairs are counted beside these, not mixed in.

Decided before the runs: the walk costs the frame if the mean of the five differences is more than twice its standard error and at least four of the five have the same sign.

## Control

The switch's own line in each held run, and the ticks advanced, about 1,000 in every run. The render thread's draw, which the walk does not feed, is read beside the game thread's phases: a walk that costs by memory or by the collector would slow both, one that costs by a lock only the game thread.

## Environment

The owner's machine, a Debug build of the commit that holds this file, with the switch. The machine's exclusive lock keeps builds and tests out of a run; other programs are not kept out.

## Result

Commit `5b79ba800` with the switch. The load beside the runs was not recorded. Every held run said it held at tick 31200. The difference is walking less held:

| pair | walking | held | difference | render thread's draw, difference | collector's pause a frame, walking / held | gen1 collections, walking / held |
|---|---|---|---|---|---|---|
| 1 | 12.23 ms | 9.78 ms | 2.45 ms | 0.57 ms | 0.25 / 0.08 ms | 11 / 5 |
| 2 | 10.69 ms | 9.76 ms | 0.93 ms | 0.26 ms | 0.22 / 0.08 ms | 12 / 4 |
| 3 | 10.55 ms | 16.02 ms | -5.47 ms | -1.01 ms | 0.22 / 0.13 ms | 11 / 2 |
| 4 | 11.85 ms | 10.02 ms | 1.83 ms | 0.34 ms | 0.24 / 0.09 ms | 12 / 3 |
| 5 | 12.06 ms | 11.30 ms | 0.76 ms | 0.25 ms | 0.23 / 0.11 ms | 10 / 4 |

Mean difference 0.10 ms, standard error 1.43 ms. In the third pair's held run every phase was slower, the render thread's too, as when another program takes the machine; what it was is not known, and the run is not left out.

## Verdict

By the rule set before the runs, not shown: four of five pairs have the same sign, but the mean is far within twice its standard error. With the three pairs of the first file, counted beside these, seven of eight favor the held walk, by 0.8 to 3.0 ms.

One part is shown, since it holds in all five pairs, the third too: the collector stops the frame about 0.13 ms longer a frame while the walk runs, with two to five times the gen1 collections. Where the draw is slower along with the game thread, a lock the game thread alone waits on does not explain it; memory traffic, or
processors shared between more busy threads, would. That is reasoned, not measured.
