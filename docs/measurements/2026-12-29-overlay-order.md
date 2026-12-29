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

## Verdict
