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

## Verdict
