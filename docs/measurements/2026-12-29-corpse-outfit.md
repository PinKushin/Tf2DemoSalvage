# What dressing a corpse once saves (B1217)

## Observation

2026-12-28-frame-cost-breakdown.md, "`DemoMoments.PropsInto`, taken apart" (on the branch fix/b1217-overlay-order until both are merged): `RagdollProps.Fill` works out each corpse's gear, body groups and pieces every frame, about 0.07 ms on f12 and 0.10 on badlands, from some 50 and 140 kernel samples. TF2 does it as the corpse is made.

## Question

How much shorter is `RagdollProps.Fill`, and does the mean frame show it?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock; the demos `demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000 (*stv*) and `20171113_2240_cp_badlands_red_blu.dem` from tick 20000 (*pov*). *After* is the commit that
brings this file, *before* the one under it. Both have a stopwatch round the call of `Fill` in `DemoMoments.PropsInto`, never committed, which prints at the end the mean time a call, the corpses in the host's list, and the props it added. Three pairs on each, the order turned round each time.

## Control

The three runs of one build; the props added a call, which must be alike before and after.

## Environment

The owner's machine, Debug builds.

## Result

## Verdict
