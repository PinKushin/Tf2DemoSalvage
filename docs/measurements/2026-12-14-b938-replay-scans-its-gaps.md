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

## Verdict
