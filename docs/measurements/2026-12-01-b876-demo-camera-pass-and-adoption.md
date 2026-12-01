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
