# What one physics environment, copied with the client, costs

## Observation

Exploratory runs of B1037's branch on `cppl_gavle`, the installed map with the most loose props (61), held several hundred megabytes more than its base and paused for the
collector more often. They were run before this file existed, from a script the measurement gate does not look into, so no figure of theirs is used here or anywhere. They led
to two changes on the branch: a level makes its environment once and copies it for each client, and a map's object makes its lists when they are first used.

## Question

With both changes: what does a frame cost on that map, and on a match with corpses, against the base; how much more is held; and what does one copy of the environment cost?

## Method

The viewer's own `--measure`, which counts 15 seconds of playback, two runs a side, turn about, base first:

    TF2VIEW_AUTOPLAY=1 tf2demoview.exe <demo> --tick <n> --measure 15 +fps_max 0

- gavle: no demo of the map is at hand. The demo is `b1023heavy`, recorded on itemtest, with `cppl_gavle` written over the map's name in its header, from tick 500, watched from
  `TF2VIEW_CAMERA="-2200 -1200 250 15 0"`. Its players walk where that map has no floor, so it says what the props cost and nothing of a match.
- granary: `20130518_0313_cp_granary_blu_blu`, `--tick 20000 --first-person`. 44 loose props, and corpses.

`physics-copy <map>` for one copy and for making an environment, on `cp_snakewater_final1` and `cppl_gavle`.

## Control

- The base's cost line must say 0 steps on gavle, where nobody dies, and the branch's 1 a frame or so: the props are there on one side alone.
- The ticks each run covers must be near 1000, or it measured something else than 15 seconds of play.

## Environment

Windows 11, 12 logical processors. Base `4dc1d6fb2`; branch `224238934` with the two changes above, committed after this. Debug builds, window 984x551. Other work runs on the machine, so
the processor's load is noted before each run, and a pair with unlike loads says little.

## Result

Every run, in the order made. Load is the processor's just before; it was 37% after the first batch.

| scene | side | load | mean frame, ms | frames over 100 ms | collector, ms a frame | GC heap, MB | last tick |
|---|---|---|---|---|---|---|---|
| gavle | base | 26% | 2.00 | 2 | 0.02 | 2343 | 1494 |
| gavle | branch | 10% | 1.97 | 2 | 0.03 | 2989 | 1497 |
| gavle | base | 23% | 1.75 | 1 | 0.02 | 2342 | 1498 |
| gavle | branch | 10% | 1.60 | 1 | 0.02 | 2912 | 1499 |
| granary | base | 12% | 8.25 | 1 | 0.10 | 2514 | 21006 |
| granary | branch | 16% | 9.10 | 1 | 0.16 | 2562 | 21003 |
| granary | base | 47% | 8.68 | 2 | 0.11 | 2529 | 21000 |
| granary | branch | 37% | crashed, exit 139 | | | | |
| granary | base | 43% | 9.09 | 1 | 0.11 | 2528 | 21007 |
| granary | branch | 10% | 11.23 | 2 | 0.46 | 2308 | 20983 |
| granary | base | 31% | 8.12 | 0 | 0.09 | 2458 | 21008 |
| granary | branch | 8% | 9.56 | 1 | 0.21 | 2395 | 21001 |
| granary | branch | 27% | 9.43 | 1 | 0.16 | 2516 | 21003 |
| granary | base | 21% | 8.82 | 2 | 0.10 | 2459 | 21001 |
| granary | branch | 93% | 9.72 | 1 | 0.21 | 2333 | 21000 |
| granary | base | 73% | 10.40 | 2 | 0.11 | 2409 | 21001 |

**The runs past the plan's two a side were added after seeing the first.** The crash cost one, so the pair was repeated. The branch was then the slower in every pair, and the base had
always gone first; so the last four were made with the branch first.

The physics, from the cost line: 0 to 0.1 ms a frame on the branch, one step a frame. The base says 0 steps on gavle. In the granary pairs every part of the frame was slower alike, the
HUD's and the graphics card's too, which the branch does not touch.

**The crash** is an `AccessViolationException` in `GdiVgui.DrawGlyph` under `TfHudVoiceStatus.Paint`, in play, 87 seconds after the viewer opened, with nothing in its log about closing.
The branch has no change there. B1027 has the same stack and puts it down to a window that had closed.

One copy, and making an environment (`physics-copy`):

| map | made for a client | held by a copy | copied in, at best |
|---|---|---|---|
| `cp_snakewater_final1` (12) | 149 to 227 ms, 62.4 MB allocated | 1.41 to 1.55 MB | 8 to 9 ms |
| `cppl_gavle` (61) | 344 to 383 ms, 90.6 MB allocated | 4.16 to 5.60 MB | 30 to 40 ms |

With gavle's 61 all asleep, 300 steps took 25.6 ms.

## Verdict

On gavle the props cost nothing that shows in a frame, and about 600 MB is held, most of it (*reasoned, not measured*) the walk's snapshots of the whole demo, which the spacing rule keeps under a
quarter of the free memory. On granary the branch reads 9.8 ms over five runs and the base 8.9 over six, but the last four, in the other order, read the same on both sides (9.6): whether it costs
up to a millisecond there or nothing **is not settled** by these runs. Its heap is no larger. The collector takes more on granary, by 0.05 to 0.35 ms a frame. Making an environment once and copying it
is worth its while: a client's own costs a tenth of the time.
