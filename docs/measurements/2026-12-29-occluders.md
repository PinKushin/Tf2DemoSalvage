# What a map's occluders save and cost (B1229)

## Observation

TF2 leaves out the models that stand wholly behind a map's `func_occluder`s; the viewer does since B1229. Each view cuts the occluders to a flat picture once and asks about every model its frustum kept.

## Question

Is the frame shorter with `r_occlusion 1`, as TF2 has it, than with 0, on maps that have occluders; and how much longer is `collate`, where they are asked?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0 +r_occlusion <0 or 1>` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock, one build, the commit that brings this file. The demos: `20130519_0130_cp_granary_red_-----.dem` from tick 30000 (*granary*, 10 occluders) and
`tf2-2026-pub-pov-cheater.dem` from tick 6000 (*goldrush*, 36 occluders). Three pairs on each, the order turned round each time. Read: the mean frame, the mean of the `collate` values printed, and the mean of `posed N of M`.

## Control

The three runs of one setting. `posed` must be no higher with 1 than with 0: if it is the same, nothing was hidden and the demo's stretch says nothing.

## Environment

The owner's machine, Debug builds.

## Result

In the order run; each pair is two runs one after the other. `posed` is the mean of the 10 to 13 lines printed.

| demo | pair | first | mean frame, 0 | mean frame, 1 | `collate`, 0 | `collate`, 1 | posed, 0 | posed, 1 |
|---|---|---|---|---|---|---|---|---|
| granary | 1 | 0 | 10.07 ms | 9.21 ms | 0.200 ms | 0.285 ms | 45 | 31 |
| granary | 2 | 1 | 12.03 ms | 10.28 ms | 0.210 ms | 0.292 ms | 27 | 24 |
| granary | 3 | 0 | 10.74 ms | 9.26 ms | 0.200 ms | 0.267 ms | not printed | 44 |
| goldrush | 1 | 0 | 5.51 ms | 5.56 ms | 0.108 ms | 0.100 ms | 12 | 10 |
| goldrush | 2 | 1 | 6.69 ms | 6.11 ms | 0.108 ms | 0.100 ms | 3 | 8 |
| goldrush | 3 | 0 | 5.75 ms | 5.59 ms | 0.100 ms | 0.123 ms | 8 | 21 |

Means: granary 10.95 against 9.58 ms, goldrush 5.98 against 5.75 ms. The runs of one setting differ by up to 1.96 ms on granary and 1.18 ms on goldrush.

## Verdict

- **`collate` is about 0.08 ms longer on granary**, in all three pairs, and no different on goldrush.
- **The frame is not longer on either.** On granary it was shorter in all three pairs, by 0.86, 1.75 and 1.48 ms, whichever ran first; the spread of one setting is as large as that, so the size of the saving is not known. On goldrush nothing can be told.
- **The control does not hold for `posed`**: on goldrush it was higher with 1 in two pairs. It is a dozen moments of some 2,500 frames, not taken at the same ticks, so it says nothing here of how many were hidden.
