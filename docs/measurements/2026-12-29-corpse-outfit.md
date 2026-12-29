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

*After* is `56d5a133f`, *before* `8c7072f9c`. The load beside the runs was not recorded. The stopwatch printed the mean of each 200 calls; below is the mean of those that end more than 50 ticks into the demo's stretch, 5 to 15 a run. The host's list held 59 to 66 corpses. In the order they ran, each pair of a demo together:

| demo, pair (first run) | `Fill`, before / after | props added a call, before / after | mean frame, before / after |
|---|---|---|---|
| stv 1 (before) | 71.8 / 20.4 µs | 15.65 / 16.59 | 11.14 / 15.98 ms |
| stv 2 (after) | 62.6 / 19.5 µs | 15.79 / 16.10 | 10.53 / 12.95 ms |
| stv 3 (before) | 67.6 / 17.6 µs | 16.05 / 15.97 | 10.88 / 10.38 ms |
| pov 1 (before) | 104.3 / 21.9 µs | 11.19 / 13.46 | 9.06 / 7.41 ms |
| pov 2 (after) | 71.2 / 18.5 µs | 11.20 / 11.36 | 5.00 / 5.26 ms |
| pov 3 (before) | 71.2 / 18.1 µs | 11.29 / 11.43 | 5.08 / 4.98 ms |

The props added differ because the blocks of 200 calls end at other ticks from run to run; on *pov*, blocks that lie in the same stretch between two deaths add the same number in both builds (24.23, 25.21, 19.82, 27, 14 and 1).

**What is shown**, not part of the question and taken after the timing: each build filmed 1,500 ticks of each demo and printed every prop with a death or a start of its own that differed from all before in its index, class, model, skin, body groups, forced material, what it hangs on, item, death sequence or blow. The two lists are the same line for line. *pov*: 14 bodies, 19 things worn, 48 pieces and 8 fallen hats, and one
projectile. *stv*: 11, 16, 94 and 16, and 23 shells and projectiles. Six and three lines have a body group set. Of all, 36 and 58 were in view at some time. A film of *pov*, 400 ticks at 640 by 360, differs from *before*'s by 236 of 230,400 pixels a picture on the mean, and *before*'s own second film by 222.

## Verdict

`Fill` takes about a quarter of what it took, in every run: 67 to 19 µs on f12, 82 to 20 on badlands, on the mean. The mean frame does not show it: three pairs are shorter and three longer. Nothing a corpse is made of changed in these two stretches.
