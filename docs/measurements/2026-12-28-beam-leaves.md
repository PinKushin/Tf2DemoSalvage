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

## Verdict
