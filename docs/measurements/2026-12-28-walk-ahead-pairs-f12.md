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

## Verdict
