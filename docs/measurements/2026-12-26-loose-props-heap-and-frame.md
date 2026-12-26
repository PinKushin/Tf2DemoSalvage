# What holds the memory on `cppl_gavle`, and what a frame of a match costs

## Observation

`2026-12-26-one-physics-environment.md` left two things open. On `cppl_gavle` the branch's heap was about 600 MB over the base's, put down by reasoning to the walk's snapshots. On a granary match its
frame was up to a millisecond longer in the runs where the base went first, and no longer in the four where the branch did.

## Question

1. Is the memory the snapshots: does their number times one copy's added size come to what is added? If so, which objects of a copy never change from one snapshot to the next?
2. Does a frame of the granary match cost more with the branch, and by how much?

## Method

1. `physics-copy cppl_gavle` lists a copy's bytes by type. The viewer's own `--measure` run on gavle says each snapshot's size (`largest copy`), their spacing, and the heap at the end, for the base and the
   branch, two runs a side:

       TF2VIEW_AUTOPLAY=1 tf2demoview.exe gavle.dem --tick 500 --measure 15 +fps_max 0

   `gavle.dem` is `b1023heavy` with the map's name written over in its header, as before.
2. The same command on `20130518_0313_cp_granary_blu_blu` with `--tick 20000 --first-person`, at least four runs a side, turn about, the side that goes first changed after every pair.

Both off screen (`TF2VIEW_WINDOW_POS=-3000,100`), one at a time under the machine's lock, with `+engine_no_focus_sleep 0`, since a window without the focus sleeps 50 ms a frame. A snapshot's size and
spacing are the last `playback snapshot at tick` line of the run's log.

## Control

- The base holds no loose prop and its log line says so: 0 steps of physics on gavle.
- Every run covers near 1000 ticks, or it measured something else than 15 seconds of play.
- The part of the frame the branch does not touch (the HUD, the graphics card) is read beside the whole. Where that part moved as much as the whole did, the pair says something of the machine and nothing of the branch.

## Environment

Windows 11, 12 logical processors, Debug builds, window 984x551. The processor's load is noted before each run.

## Result
