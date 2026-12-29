# What keeping a beam's leaves saves (B1217)

## Observation

2026-12-28-frame-cost-breakdown.md: on f12 each beam's box walks the map's tree every frame, for the main view and again for the sky, 4.2 percent of the game thread's frame. TF2 links a renderable to its leaves only when it changed.

## Question

How much shorter are the parts `camera particles/build/entities/beams` and `.../sky`, and the mean frame, with a beam's leaves kept by the leaf system?

## Method

`tf2demoview demostf-cp_process_f12-2026-08-08-2207.dem --tick 30000 --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock. *After* is the commit that brings this file, *before* the one under it. Three pairs, the order turned round each time. The parts are the means of the
rate lines, weighted by their frames; those two hold the drawing of the beams and their halos' queries as well, which did not change.

## Control

The three runs of one build. A part nobody touched, `camera particles/build/systems`, is read beside them.

## Environment

The owner's machine, Debug builds.

## Result

*After* is `3bbb8a794`, *before* `f73f86441`. The load beside the runs was not recorded. In the order they ran:

| run | mean frame | beams | sky | systems (untouched) |
|---|---|---|---|---|
| before | 12.24 ms | 0.414 ms | 0.325 ms | 0.428 ms |
| after | 11.50 ms | 0.156 ms | 0.068 ms | 0.424 ms |
| after | 11.40 ms | 0.157 ms | 0.069 ms | 0.421 ms |
| before | 10.70 ms | 0.374 ms | 0.307 ms | 0.380 ms |
| before | 10.88 ms | 0.381 ms | 0.305 ms | 0.388 ms |
| after | 10.33 ms | 0.150 ms | 0.077 ms | 0.388 ms |

**The picture**, not part of the question above and filmed after the timing. *Method*: `--movie` at 640 by 360, first person, a picture a tick, of *before*, *after*, *before* again as the control, and, for `b1209storm.dem`, a build that leaves every beam out, never committed. A pixel counts as differing where its brightness does. How many beams
the main view drew was printed by another build that is never committed.

| demo, ticks | pictures | before against after | before against before | before against no beams |
|---|---|---|---|---|
| `b1209storm.dem` (the lighthouse's searchlight of `koth_overcast_final`), 200 to 800 | 600 | no pixel differs in any | no pixel differs in any | every picture differs, by 19,443 of 230,400 pixels on the mean |
| f12, 30000 to 30150; 29 to 69 beams drawn in each | 150 | 181 pixels on the mean, 3.5 of them by 8 steps of 255 or more | 208, and 5.1 | not filmed |

The f12 film is of a fight, which two runs of one build do not draw alike.

## Verdict

The two parts together take 0.23 ms where they took 0.70, in every run, and the untouched part stands where it stood. The mean frame does not show it: the pairs differ by +0.74, -0.70 and +0.55 ms, more than what is saved. No picture changed: where the scene is drawn alike twice, not a pixel in 600 pictures with beams in every one.
