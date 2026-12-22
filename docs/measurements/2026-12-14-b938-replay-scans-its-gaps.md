# B938 — the decal replay once a replay entry holds unscanned only from the tick before (2026-12-14)

## Observation

The first form of B938's fix (`5527587fa`) took the replay of z1800's seek to 20000 to 1,200-1,211 ms
(`docs/measurements/2026-12-14-b938-replay-holds-its-sequence.md`). Review 1 changed it (`9f29156ea`): a replay entry
holds unscanned only from the tick before, and a longer gap scans its skipped ticks through `HoldsAcross`.

## Question

What does the replay cost with the second form, and does it land the same decals?

## Prediction

The replay's `in N ms` is below 2,000 ms, over 834 posed ticks from 18374: the added scan is at most one sample per
skipped tick per player, and 792 ticks were skipped (1,626 replayed less 834 posed; arithmetic). Falsified at 2,000 ms
or more. The held count and the `static prop decals by tick 20000:` counts are the first form's (67; 868, 91, 9, 30, 13).

## Method

`TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --first-person --measure 60 +fps_max 0` on `9f29156ea`, Debug,
under `run-exclusive.ps1`, once; read the `model decals: a seek to 20000` and `static prop decals by tick 20000:` lines.

## Control

The first form's two runs, 1,211 and 1,200 ms with 67 held, on the same command. The run must report 834 posed ticks
from 18374, or its workload is not theirs.

## Result

Run at 19:19 on `aeaecf33c` (the record's commit on `9f29156ea`; code as `9f29156ea`), after a build that reported
0 errors, nothing else holding the lock:

- `model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 1307 ms (lookback 159, skipped
  ticks 17, building 470, posing 286 of which simulate 149, bones 1, skin 0; the rest placing decals); 67 held`
- `static prop decals by tick 20000: 868 prop hits due, 91 props and 9 entities decaled, 67 model decals held in all;
  refused 30 took no triangle; 13 player or no decal material`

An earlier run at 19:13 (`in 1540 ms`, `building 560`, 67 held, the same static line) followed a build that reported
1 error, most likely a reviewer's build holding a file, so which binary it ran is not known; it is not counted.

## Verdict

**Confirmed**: 1,307 ms, below the predicted 2,000, over the same 834 posed ticks from 18374; against the first form's
1,200-1,211 ms, about 100 ms more (arithmetic, one run). The held count, 67, and every count on the static prop decals
line are the first form's.
