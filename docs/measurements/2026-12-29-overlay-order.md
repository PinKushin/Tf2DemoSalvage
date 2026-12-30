# What sorting a view's surfaces once for their overlays saves (B1217)

## Observation

2026-12-28-frame-cost-breakdown.md: `OverlayRenderLists.Order` walked every reached surface once for each of the four sort groups, with a dictionary lookup each time, 2.4 percent of the game thread's frame on f12. TF2 appends each surface once, to the list of the group its flags name.

## Question

How much shorter are the part `camera setcamera overlays` and the mean frame?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock; the demos `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000 (*stv*) and `20171113_2240_cp_badlands_red_blu.dem` from tick 20000 (*pov*). *After* is the commit that
brings this file, *before* the one under it. Three pairs on each, the order turned round each time. The part is the mean of the rate lines, weighted by their frames; it holds the queueing of translucent surfaces' overlays too, which did not change.

## Control

The three runs of one build. A part nobody touched, `camera setcamera batches`, is read beside it.

## Environment

The owner's machine, Debug builds.

## Result

*After* is `af5b14caf`, *before* `8f1959127`. The load beside the runs was not recorded. In the order they ran, each pair of a demo together:

| demo, pair (first run) | mean frame, before / after | overlays, before / after | batches (untouched), before / after |
|---|---|---|---|
| stv 1 (before) | 10.91 / 13.70 ms | 0.293 / 0.154 ms | 0.341 / 0.401 ms |
| stv 2 (after) | 10.59 / 10.00 ms | 0.285 / 0.121 ms | 0.336 / 0.329 ms |
| stv 3 (before) | 10.33 / 10.65 ms | 0.295 / 0.118 ms | 0.339 / 0.346 ms |
| pov 1 (before) | 5.00 / 5.34 ms | 0.069 / 0.030 ms | 0.139 / 0.155 ms |
| pov 2 (after) | 5.32 / 4.82 ms | 0.071 / 0.033 ms | 0.151 / 0.142 ms |
| pov 3 (before) | 7.51 / 5.04 ms | 0.082 / 0.027 ms | 0.190 / 0.139 ms |

**The picture**, not part of the question and filmed after the timing: `--movie` at 640 by 360, first person, of `b1074water.dem` (`ctf_2fort`'s moat), ticks 300 to 500. *Before* against *after*, and *before* against *before* again as the control: no picture of the 200 differs in a byte. A build that leaves these overlays out, never committed, differs in all 200, by
11,500 of 230,400 pixels on the mean, so overlays were in view in each. By that build's own print the overlays came from groups 3 and 0; none in this film was of group 1 or 2, which the test alone covers.

## Verdict

On the mean the part takes less than half of what it took: 0.29 to 0.13 ms on f12, 0.07 to 0.03 on badlands. It is shorter in every pair, by a little less than half in the first of f12. The mean frame does not show it: three pairs are shorter and three longer. No picture changed.
