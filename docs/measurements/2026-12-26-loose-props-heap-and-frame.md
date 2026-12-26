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

Base `53de019b2`, branch `d4e50aceb`. Every run, in the order made.

| scene | side | load | mean frame, ms | collector, ms a frame | GC heap, MB | largest copy, MB | spacing, s | last tick |
|---|---|---|---|---|---|---|---|---|
| gavle | base | 100% | 5.74 | 0.14 | 2172 | 7.1 | 1.0 | 1421 |
| gavle | branch | 100% | 6.64 | 0.15 | 2747 | 11.7 | 1.2 | 1402 |
| gavle | branch | 43% | 2.12 | 0.03 | 2914 | 12.2 | 1.3 | 1493 |
| gavle | base | 7% | 1.84 | 0.02 | 2303 | 7.1 | 1.8 | 1479 |
| granary | base | 23% | 9.46 | 0.13 | 2442 | 10.6 | 9.7 | 21003 |
| granary | branch | 29% | 9.86 | 0.22 | 2363 | 20.1 | 17.7 | 20995 |
| granary | branch | 34% | 8.55 | 0.13 | 2454 | 18.8 | 17.1 | 21004 |
| granary | base | 3% | 8.22 | 0.11 | 2467 | 11.0 | 10.0 | 21005 |
| granary | base | 3% | 8.49 | 0.10 | 2464 | 11.0 | 10.0 | 21007 |
| granary | branch | 6% | 9.63 | 0.24 | 2404 | 20.1 | 17.7 | 20999 |
| granary | branch | 43% | 10.46 | 0.16 | 2396 | 18.1 | 16.9 | 21004 |
| granary | base | 67% | 12.92 | 0.14 | 2364 | 11.1 | 9.8 | 21006 |
| granary | base | 100% | 16.98 | 0.19 | 2337 | 10.6 | 10.6 | 21002 |
| granary | branch | 51% | 8.48 | 0.14 | 2469 | 18.1 | 16.5 | 21002 |
| granary | branch | 37% | 29.35 | 0.42 | 2322 | 18.2 | 15.6 | 20779 |
| granary | base | 91% | 9.52 | 0.13 | 2454 | 11.4 | 9.8 | 21006 |

**The memory on gavle** (`walk-time gavle.dem [physics]`, Release, what is kept after a full collection): the walk's 74 snapshots keep 645 MB with the physics and 277 without. So 368 MB are the physics',
5.0 MB a snapshot, and `physics-copy` lists 5.05 MB: two in the cores of the map's own objects, which never move. The viewer showed 575 and 611 MB more. The record of what was played has 12 to 17 snapshots besides,
80 MB or so. That leaves 130 to 160, of which 90.6 MB may be the one environment the level makes to copy from (`2026-12-26-one-physics-environment.md` has what making it allocates); that it is, was not measured.

**What the spacing showed.** A snapshot on granary was 18 to 20 MB against 11, so they stood 16 to 18 seconds apart against 10, and a jump could have that much more to replay. `client-props-play` to tick 20789 says why:
of 15.03 MB a copy allocated, the physics were 5.87, and only 4.09 of those stayed in the copy. The rest was boxes: the copier read and wrote each struct through reflection, a dictionary's every entry among them, and the
spacing takes what a copy allocates for what it holds. With code made for each type (`StateCopy.FillOf`) the same copy allocates 9.80 MB, its physics 3.93. The first guess, that the copier's stack was the waste, was
wrong: with it kept from copy to copy the 15.05 became 15.03.

*The viewer again*, one pair at `91502e555`, branch first (load 20%, then 96% for the base): largest copy 12.7 MB and spacing 11.5 s, against the base's 11.3 and 8.9 with more memory free (13.0 GB to 11.3), or 9.7 to 10.6 in
its runs above. The frames, 14.11 ms against 8.58, say nothing of the branch: it replayed at 2.2 demo seconds a second where every other quiet run did 7 or more, so something else had the machine.

**Five thousand sleeping props** (`client-props-play b1023heavy 700 x5000`, Release, before the change above): a step took 2.58 ms, and 0.69 once only awake ones were asked for their place. 2.1 ms to hand them to
the scene, 114 ms and 19.4 MB to copy. 61 props took 0.06 ms, 0.006 ms, 18 ms and 5.9 MB.

### With snapshots that keep what changed (B1064)

Branch `99b55fcd7`, base `f4034ddd7`, the same commands. `walk-time` in Release:

| | with the physics | without |
|---|---|---|
| gavle, the walk's 74 snapshots keep | 135 MB, from 645 | 55 MB, from 277 |
| gavle, a snapshot five seconds after another allocates | 0.6 MB | 0.4 MB |
| gavle, one is made in, the mean of forty | 19.0 ms | 4.0 ms |
| gavle, a resume from one, the middle of twenty | 18.0 ms | 2.1 ms |
| granary at tick 20000, a snapshot allocates | 2.6 MB | 2.2 MB |
| granary, one is made in | 17.6 ms | 20.3 ms, and 8.4 in a run before |
| granary, a resume | 17.0 ms | 11.4 ms |

They are made on the walk's and the recorder's threads, and resumed on the one that draws. The two times of granary without the physics say how far one run is to be trusted.

The viewer, every run, in the order made. The side that goes first changes with each pair. On the branch the "largest copy" is what the spacing goes by: the largest snapshot that holds a part, or the mean of all if that is
more, the whole ones among them.

| scene | side | load | mean frame, ms | GC heap, MB | largest copy, MB | spacing, s | replay, demo s a s |
|---|---|---|---|---|---|---|---|
| gavle | base | 15% | 1.86 | 2316 | 7.2 | 1.6 | 16.3 |
| gavle | branch | 37% | 1.90 | 2287 | 2.4 | 1.6 | 16.0 |
| gavle | branch | 63% | 1.65 | 2279 | 2.4 | 1.8 | 18.5 |
| gavle | base | 9% | 1.72 | 2333 | 7.3 | 1.8 | 18.2 |
| granary | base | 18% | 8.22 | 2455 | 10.7 | 9.4 | 9.2 |
| granary | branch | 11% | 8.09 | 2434 | 6.3 | 5.7 | 8.5 |
| granary | branch | 18% | 7.97 | 2370 | 6.3 | 5.4 | 7.3 |
| granary | base | 31% | 8.25 | 2505 | 11.0 | 9.2 | 8.5 |
| granary | base | 71% | 8.86 | 2506 | 11.0 | 9.2 | 8.6 |
| granary | branch | 28% | 22.24 | 2428 | 6.4 | 6.5 | 2.6 |
| granary | branch | 31% | 9.08 | 2404 | 6.4 | 6.0 | 3.7 |
| granary | base | 5% | 7.80 | 2501 | 11.3 | 10.3 | 8.7 |
| granary | base | 34% | 9.56 | 2468 | 11.3 | 9.4 | 7.6 |
| granary | branch | 17% | 8.34 | 2371 | 6.2 | 5.8 | 8.3 |
| granary | branch | 7% | 8.03 | 2410 | 6.4 | 6.4 | 7.8 |
| granary | base | 3% | 8.48 | 2479 | 10.6 | 9.7 | 9.3 |

The middle of granary's six is 8.4 ms for the base and 8.2 for the branch; the host's own share (`advance`) 1.75 and 1.79. Two of the branch's runs are slow, and both replayed at less than half of any other's speed. In the
22 ms one the sound, the camera and the HUD took 3, 2.5 and 1.6 times as long as in the others, and the branch does not touch the HUD. So the machine was busy, as in two of the base's runs above. *That
no run of the base was hit this time* is chance or it is not; the four quiet runs of the branch are all it rests on.

**The host alone** (Release, a scratch probe of ticks 4000 to 7000 of the granary demo at 0.55 ticks a frame, played with the physics and without, twice each, at `25de11a0e`): 0.369 ms a frame in the middle against 0.345, and
67.8 kB allocated against 59.2.

## Verdict

1. The snapshots held 368 of the 600 MB on gavle. Now all of them hold less than the base's do, and the viewer's heap is no larger than the base's (B1064).
2. On granary a frame costs no more with the branch than without, as far as six pairs can say; in the host it costs 0.024 ms. The 0.3 to 1.1 ms of the first pairs is not there any more. Those were made before the copier
   stopped boxing and with snapshots three times this size.
