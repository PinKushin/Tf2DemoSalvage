# B876 review 8 (part 2): the pass under the demo's own camera, and an approximate seek made exact while playing, drawn

## Observation

D272 makes the background checkpoint pass cull, set bones up and deal by the demo's own camera, and review 8 item 2 made a
playing approximate seek exact by adopting the first kept checkpoint it crosses, in place, instead of a spread rebuild. The
previous snap measurement (`2026-12-01-b876-snap-worst-frame.md`) drew nothing: its camera saw nothing and its played frames
were never posed, so it timed the posing of an empty view (review 8 item 6, Sonnet).

## Questions

1. What does the demo camera add to the pass's time and live heap on z1800?
2. With a camera that draws, what does a playing approximate seek to 30000 cost: the seek, the played frames while the pass
   catches up, the frame that adopts the checkpoint, and any stall?

## Method

`tools/Tf2DemoSalvage.Probe/Probes/CheckpointPassProbe.cs`, Release, each run under `run-exclusive.ps1` (exclusive), branch
`fix/b876-fix8b` at `7b66ffd72` plus the probe's camera changes (committed with this file). z1800 (ticks 0-57549, a point-of-view
recording), its map and the installed game. One run each; no prediction was written before them.

1. `checkpoint-pass <z1800> 30000 2000 heap` against the same with `nocamera`: the production `CheckpointPass` over a second
   whole timeline, its pipeline wired as the window's, with (default) or without `Posing.Camera` — a `DemoCamera` of its own
   (1280x720, default settings) and the level's view-leaf walk. `heap` takes the live heap after a forced compacting
   collection every five seconds, which pauses the pass in both runs alike, so both times include those collections.
2. `checkpoint-pass <z1800> 30000 0 snap`: a `FramePresenter` (`SkipsAcrossFrames`, `CameraAt` = the demo camera,
   `DemoCameraAt` = a second rig of its own, the view-leaf walk) follows a pass held at its start (the pass under the demo
   camera); the seek to 30000 is drawn approximately and posed under the camera; the pass is released; then frames run as the
   viewer's do, playing (`HostFrame`, `StepSkip`, the transport's show a tick on when no skip took the frame, **then the pose
   under the camera**), paced by a 15 ms join on the pass, until 66 ticks past the adoption. Each frame timed with
   `Stopwatch`; the presenter's own lines carried.

## Result

| the pass, z1800 | no camera | demo camera |
|---|---|---|
| whole pass | 84.7 s | **343.8 s** |
| of it decoding its own timeline | 30.3 s | 30.1 s |
| posing (the difference) | 54.4 s | 313.7 s (5.8×) |
| live heap before / sampled peak / after | 4542 / 5498 / 4552 MiB | 4542 / 5660 / 4554 MiB (+162 MiB at the peak) |
| checkpoints kept, size each | 433, 16.5 KiB | 433, 16.5 KiB |
| against the camera-free full step (16 checkpoints over 2000 ticks) | 0 differing | 16 differing — expected: the comparison steps without a camera, so its draw-dependent state and what it feeds differ |

| a playing approximate seek to 30000, drawn | z1800 |
|---|---|
| the seek's first call | 56 ms |
| its window (133 ticks), spread | 17 frames, 3456.8 ms posing in all, worst frame 1536.1 ms (the first after load: cold caches) |
| played frames while the pass caught up | 7571 frames (30000 to 37572), median 7.51 ms, worst 89.09 ms |
| the frame that made it exact | 19.00 ms, at 37506 (the first kept checkpoint a played frame crossed; the pass had reached 38140 at the end) |
| frames held or replayed after the seek's own window | none (no rebuild line after the seek's) |

## Verdict

**The adoption costs one ordinary frame** (19 ms against a 7.5 ms median and an 89 ms worst played frame) and nothing stalls
or replays: the playing case of item 2 is closed. The worst frame of the sequence is still the seek's own first frame after
load (cold caches).

**The demo camera makes the pass four times longer on z1800** (85 → 344 s; posing 5.8×), with 162 MiB more at the sampled
peak and nothing more retained. Its cost is the draw: every light tick now collates and sets up bones for what the recorder's
eyes see. Since a seek past the pass is approximate until the pass reaches it (D271), the approximate stretch after a load is
four times longer; a playing viewer reached the checkpoint at 37506 only after 7571 frames. **For the lead**: D272 was picked
without this number; whether to keep it at this cost, or to draw only what a checkpoint needs from the camera (the barrel and
the reset are two entities' worth of setup, not the whole view's), is a design question, not measured further here.

The played frames' median (7.51 ms) is not comparable with the earlier measurement's 1.08 ms: those frames were never posed,
and these pose under the camera while the camera-drawing pass runs beside them.

## Addendum: the pass sets up only what a checkpoint keeps (B876 fix 8c, 2026-12-01)

**Change** (`fix/b876-fix8c`, the lead's call): under the demo's camera a light tick still collates as a drawn frame does, but
calls `SetupBones` only for an entity whose setup can write a kept draw-dependent state (`EntityModelSet.WritesDrawnState`: a
sequence the model lacks, or a minigun state with a `barrel` bone); and (item 2) it hears the camera's bullet landings, whose
hitbox traces set up whom they test, into a second deck. No prediction was written down before the runs.

**Method**: `checkpoint-pass`, Release, under `run-exclusive.ps1`, one run each. The probe's compare now runs both sides under
the demo's own camera (each its own `DemoCamera`, 1280x720, default settings, the level's view-leaf walk), the full side a
played frame's pose (`MomentPresenter.PoseNow`, every drawn entity set up), the light side `LightStep`; both with the landings
of decals of their own (`DecalEffects.LandingSounds`). Equality: the whole demo (`<compare>` past the last tick), run with
another job on the machine, so its times are not quoted. Timing: a second run each with a one-tick compare, alone.

| | z1800 (0-57549) | f12, `demostf-cp_process_f12-2026-08-08-2207` (0-96628) |
|---|---|---|
| checkpoints compared, light step against the full pose under the demo camera | 433, **0 differing** | 727, **0 differing** |
| the pass against that full pose | 433, 0 differing | not run whole (the run was stopped by its time limit after the step compare) |
| ms a tick, full / light (the equality run, not alone) | 6.31 / 2.37 (before item 2's landings) | 6.75 / 4.51 |
| whole pass, demo camera | **154.4 s** (was 343.8 s; camera-free 84.7 s) | **535.7 s** |
| of it decoding its own timeline | 33.3 s | 118.2 s |
| posing | 121.1 s (was 313.7 s, 2.6× faster; camera-free 54.4 s) | 417.5 s |

**Verdict**: the setup cut is exact on both demos (0 of 1160 checkpoints differ from a full setup) and takes the z1800 pass from
343.8 s to 154.4 s, still 1.8× the camera-free pass: collation and the full simulate of every entity under the camera remain,
and on f12 the landings' hitbox traces add to the light step (4.5 against z1800's 2.4 ms a tick). f12's pass has no before
number on this branch's base; the approximate stretch after a load is ~9 minutes there. Not measured: which of collation,
simulate and the landings' setups dominates the remaining posing.
