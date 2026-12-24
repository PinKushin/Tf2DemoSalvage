# How long a long jump freezes on a machine with two cores and no video card (B1000)

## Observation

CI's Test run 51535464996 on `991f86d1b`: the playback UI test was killed after 420 s. The viewer's log shows a playback snapshot at
tick 0, then about 3,268 frames of 100 to 160 ms each, and no landing at tick 20,000. The runner has two logical cores, no
video card (the software rasterizer, WARP) and no TF2.

## Question

Does drawing the held picture over and over take the processor from the walk the jump waits for, and does leaving an unchanged
picture up, drawn twice a second while it waits, bring the landing forward?

## Method

The viewer as the UI test starts it, on this machine made like the runner: `TF2VIEW_WARP=1`, processor affinity 3, no game folder,
`z1800.dem --tick 20000 --autoplay --measure 20 +demo_timescale 8 +cl_showfps 0 +volume 0`, Release. Read from the log: the time from
`playback snapshot at tick 0` to `rebuilt entities from 800 ticks before 20000`, the landing. Main at `991f86d1b` against the
branch's head, one after the other, under the desktop lock, with no other build or test running.

## Control

Both runs must log both lines and exit 0, so a run that never landed is told from one that was not read. Main must take far longer than the walk
alone does on this machine (`2026-12-22-d292-jump-ahead.md`), or the conditions do not reproduce CI's.

## Environment

The owner's machine, Windows 11. An exploratory pair the same morning gave 284 s on main and 92 s with an
earlier form of the fix (the whole loop held to two frames a second), with builds running beside.

## Result

## Verdict
