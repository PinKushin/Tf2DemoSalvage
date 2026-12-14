# B938 — the model decals' replay once it holds its own main sequence (2026-12-14)

## Observation

The replay of z1800's seek to 20000 spends 97.4% of its 48.1 s in `EntityModelSet.ActivityBegan`, because a
players-only show writes no main-sequence entry and so re-rolls on every replayed tick
(`docs/measurements/2026-12-14-b938-decal-replay-profile.md`). The branch now keeps the replay's own entry
(`_replaySequences`), read only by players-only shows.

## Question

How long does the replay take with the change, and does it land the same decals?

## Prediction

The replay's `in N ms` falls below 5,000 ms (from 43,428 and 48,107 on the base), with 834 posed ticks from 18374.
Falsified if it is 5,000 ms or more. The `model decals:` line's held count is within the base's 67-75, and the
`static prop decals by tick 20000:` line reads 868 prop hits due, 91 props and 9 entities decaled and 30 refused, as
on the base (its player count varied there, 11 and 13, with the held count).

## Method

- Tree: branch `fix/b938-decal-replay`, the fix's commit, Debug build.
- `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --first-person --measure 60 +fps_max 0`, under
  `run-exclusive.ps1`, twice.
- Read the `model decals: a seek to 20000` line, the `static prop decals by tick 20000:` line and the slow frame that
  holds the replay from each run's log.

## Control

The same lines from the base's two runs, the profile record's and the 18:19 run's: replays of 43,428 and 48,107 ms,
67 and 75 held. Each run's replay must report 834 posed ticks from 18374, or its workload is not the base's.

## Result

## Verdict
