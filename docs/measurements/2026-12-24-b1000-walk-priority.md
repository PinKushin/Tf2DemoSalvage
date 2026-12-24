# Whether a busy program beside the viewer holds a long jump up (B1000)

## Observation

CI's Test run 51574845473 on `fa4d2c402`, which leaves the held picture up (`2026-12-24-b1000-held-seek-redraw.md`): the playback UI test was
killed at 420 s again. In the viewer logs it uploaded, the playback viewer took 2.19 s to pre-read `z1800.dem` and 13.71 s to collect the items
worn, where the suite's shared viewer had taken 0.22 s and 2.37 s for the same file minutes before. The shared viewer was still open, paused, drawing about
9 frames a second of 100 ms and more each on the software rasterizer. The walk a jump waits on runs at below-normal priority
(`DemoPlayback.Walk`); the rasterizer's threads run at normal.

## Question

With another viewer drawing on the same two cores, does the jump never land with the walk below normal, and does it land with
the walk at normal priority while the jump waits?

## Method

`2026-12-24-b1000-held-seek-redraw.md`'s run (WARP, processor affinity 3, no game folder, `z1800.dem --tick 20000 --autoplay --measure 20
+demo_timescale 8`, Release), with a second viewer of the same build beside it, opened first with `--tick 20000`, left
paused there and put on the same two cores. A run is stopped at 420 s, the test's own limit. `fa4d2c402` against the fix, one after the other,
under the desktop lock, with no build or test running beside.

## Control

The second viewer must have landed before the first starts, and must use processor time during the run, or it was no busy program.
The first run must fail as CI's did, or the condition is not the runner's.

## Environment

The owner's machine, Windows 11.

## Result

One run of each, `fa4d2c402` first, then `7d4c2ff4c`. Times are from the viewers' logs.

| | `fa4d2c402`, walk below normal | `7d4c2ff4c`, walk normal while a jump waits |
|---|---|---|
| second viewer landed before the first started | yes | yes |
| second viewer's processor time during the run | 380 s | 284 s |
| the picture at the opening tick | 07:17:08 | 07:23:40 |
| the walk's last snapshot before tick 19650 or so | 07:21:15, at 19289 | 07:24:51, at 19651 |
| the jump landed on tick 20000 | 07:21:59 | 07:25:19 |
| from the first viewer's start to landing | 317 s | 127 s |
| whole run | 359 s | 223 s |

## Verdict

**The jump lands in 127 s and not 317 s with the walk at normal priority while it waits**, one run of each, beside another busy viewer.

**The control that the first run must fail as CI's did was not met**: it landed, 61 s under the limit, so this machine's condition is lighter than the
runner's, and "never lands" was not reproduced.

**From the landing to the end of the run is 42 s on the first and 96 s on the second** (whole run less landing), and why was not measured. The
walk is below normal in both by then, read from the code and not recorded.

Whether the fix is enough on the runner is for a CI run to say. One did: run 51585090713 on `99d6176af`, whose UI suite ended with 73 passed, 24
skipped and none failed in 8 m 45 s, the playback test among them in 131 s (its `viewer-ui.trx`). The change after the measured build (`WaitsFor` forgetting a jump that no longer waits)
was not measured here again.
