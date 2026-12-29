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

*After* is `cd5fa4627`. The line prints `collate` to a tenth of a millisecond; below is the mean of the 11 to 13 lines of a run. The load beside the runs was not recorded; two test runs of another branch waited their turn and did not run beside them. A first start of the script was stopped after one run, whose output had been cut before `collate`; it is
left out.

| demo, pair (first run) | `collate`, before / after | mean frame, before / after |
|---|---|---|
| stv 1 (before) | 0.25 / 0.30 ms | 11.36 / 13.12 ms |
| stv 2 (after) | 0.20 / 0.28 ms | 10.22 / 11.48 ms |
| stv 3 (before) | 0.23 / 0.24 ms | 10.43 / 10.07 ms |
| pov 1 (before) | 0.10 / 0.10 ms | 5.03 / 4.97 ms |
| pov 2 (after) | 0.11 / 0.10 ms | 5.29 / 4.86 ms |
| pov 3 (before) | 0.11 / 0.10 ms | 6.13 / 4.91 ms |

## Verdict

On f12 `collate` is longer in all three pairs, by 0.01 to 0.08 ms, 0.05 on the mean; its runs of one build differ by as much, so that is a direction and no figure. On badlands nothing is seen. The mean frame does not show it: two pairs are longer and four shorter.
