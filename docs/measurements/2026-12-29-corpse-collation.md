# What filing a moving body anew each update costs (B1219)

## Observation

Before B1219 a corpse or a piece was filed among the map's leaves once, where it died, so it cost a look-up a frame. Now `EntityModelSet.Collate` asks where the physics has it, and files it again after each of its updates. `2026-12-29-corpse-outfit.md` has B1219 on both of its sides, so it does not show that.

## Question

How much longer is the frame's `collate` part, and does the mean frame show it?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock; the demos `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000 (*stv*) and `20171113_2240_cp_badlands_red_blu.dem` from tick 20000 (*pov*). *After* is the commit that
brings this file. *Before* is `f2add4ec9`, the last without B1219; it also dresses each corpse every frame (B1217), which is in another part. Read: `collate` of the line `moment cost`, and the mean frame. Three pairs on each, the order turned round each time.

## Control

The three runs of one build. The part `collate` holds every prop's cull, so it is not zero in either.

## Environment

The owner's machine, Debug builds.

## Result

## Verdict
