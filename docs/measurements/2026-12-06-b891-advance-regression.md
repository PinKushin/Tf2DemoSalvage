# B891's branches spend seconds a frame in advance

## Observation

`--measure 20` on `demostf-cp_process_f12-2026-08-08-2207.dem`, `--tick 5000 --first-person +fps_max 0`, Debug (which
`Directory.Build.props` optimizes, D176), `TF2VIEW_WINDOW_POS=-3000,100`, one locked run per side, 2026-12-06:

| side | commit | frames per 20 s interval | `advance` a frame | allocated a frame | GC pause a frame |
|---|---|---|---|---|---|
| main | `b3c5e0399` | 48-62 | 7.0-9.0 ms | 3.32 MB | 2.43 ms |
| `fix/b891-forward` | `7771cc16e` | 1 | 4,492-8,147 ms | 186.26 MB | 623.66 ms |
| `fix/b891-players` | `e5823bcd7` | 1 | 4,398-8,632 ms | 221.79 MB | 275.47 ms |

Raw lines, the `parts:` tail cut (main):

```
gc: paused 2.43 ms a frame; collections gen0 380, gen1 140, gen2 0; allocated 3.32 MB a frame; render thread 692,517 bytes a frame
frame rate 54 fps (0 worst, 20920 best), 20.0 ms; mean over 48 frames: sound 0.7, camera 11.8, project 0, advance 7.2, capture 0, hud 0.5, draw 0.1, unaccounted 0 ms
frame rate 47 fps (0 worst, 20920 best), 19.4 ms; mean over 51 frames: sound 0.6, camera 9.4, project 0, advance 8.9, capture 0, hud 0.6, draw 0, unaccounted 0 ms
```

`fix/b891-forward`:

```
gc: paused 623.66 ms a frame; collections gen0 84, gen1 10, gen2 1; allocated 186.26 MB a frame; render thread 105,618,338 bytes a frame
frame rate 242 fps (0 worst, 20661 best), 8701.7 ms; mean over 1 frames: sound 1.3, camera 32.6, project 0, advance 8147.3, capture 0, hud 0.7, draw 0, unaccounted 0 ms
frame rate 217 fps (0 worst, 20661 best), 4532.4 ms; mean over 1 frames: sound 5.9, camera 32.7, project 0, advance 4492.5, capture 0, hud 0.5, draw 0, unaccounted 0 ms
```

`fix/b891-players`:

```
gc: paused 275.47 ms a frame; collections gen0 160, gen1 26, gen2 0; allocated 221.79 MB a frame; render thread 126,961,496 bytes a frame
frame rate 250 fps (0 worst, 20661 best), 4472.0 ms; mean over 1 frames: sound 4.2, camera 26.6, project 0, advance 4398.2, capture 0, hud 2.2, draw 0, unaccounted 0 ms
frame rate 225 fps (0 worst, 20661 best), 4519.5 ms; mean over 1 frames: sound 13, camera 34.6, project 0, advance 4482.9, capture 0, hud 3.5, draw 0, unaccounted 0 ms
frame rate 203 fps (0 worst, 20661 best), 6059.8 ms; mean over 1 frames: sound 5.6, camera 28.7, project 0, advance 6008, capture 0, hud 3.9, draw 0, unaccounted 0 ms
frame rate 182 fps (0 worst, 20661 best), 8670.4 ms; mean over 1 frames: sound 6.1, camera 21.3, project 0, advance 8631.8, capture 0, hud 4.4, draw 0, unaccounted 0 ms
```

The "fps" figure on the branch lines disagrees with its own mean (one frame of seconds); the mean and the frame count
are the numbers to read.

## Question

1. Where does a branch frame's `advance` spend its seconds: which method, called how many times?
2. Which commit between `main` and `fix/b891-forward` brought it?

## Method

- CPU: `dotnet-trace collect --profile dotnet-sampled-thread-time --format Speedscope -- tf2demoview <f12> --tick 5000
  --first-person --measure 20 +fps_max 0` on `fix/b891-players`, under `run-exclusive.ps1`, read with the `cpu-trace`
  probe on the render thread over the measured window.
- If the trace does not name a single site, bisect `main..fix/b891-forward` with the same `--measure 20` command.

## Control

`main` measured the same way the same day (the table): 48-62 frames an interval, `advance` 7-9 ms. A cause found must
make a branch measure like that when undone, the same command and demo.

## Result

**The trace** (`dotnet-trace collect --profile dotnet-sampled-thread-time --duration 00:00:05:00`, `fix/b891-players`
`e4a836f66`, read with `cpu-trace <file> 200 300 <thread>`): the render thread (`MainForm.OnIdle`) spent 99.5% of its
samples in `ScenePropTrack.LastListingFrameAtOrBefore`, reached from `DemoTimeline.AdvanceSample`; 69.9% of them in
`List<ScenePropFacts>.get_Item` copying the facts struct and 70.2% in `PollGC`. It walked back one stretch of unchanged
state at a time to the last arrival `ShouldInterpolate()` accepted, allocating a `TrackSlots.Descendants` walk per step,
and every frame asked it of many earlier frames. A first attempt with a 10-minute timeout left a truncated `.nettrace`
TraceEvent could not read ("Read past end of stream"); `--duration` ends the session cleanly. The walk came in with
`8ccb381cc` (B891 round 6).

**The fix**: a finished timeline seals its tracks, which then classify the per-frame latch's listings forward once and
answer both walks (`LastListingFrameAtOrBefore`, `NextListingFrameAfter`) by binary search. `ListingWalkTests`: the
sealed answers equal the unsealed ones for every frame in three orders and forward for 1,075 (tick, through) pairs; the
step count over 1,500 frames was 51,368,547 unsealed (a keyframe a tick) and stays under 6,000 sealed. Each of the three
sabotages (no index; a run starting a frame late; the forward answer a frame late) reddened its test.

**After the fix**, the same command, both builds back to back under the lock, the branch first (`tf2demoview` from
`fix/b891-players` with the fix uncommitted on `522ac7a78`; main `b3c5e0399`):

```
== fix/b891-players + fix
  gc: paused 6.74 ms a frame; collections gen0 204, gen1 75, gen2 1; allocated 3.58 MB a frame; render thread 800,581 bytes a frame
  frame rate 77 fps (0 worst, 21276 best), 67.7 ms; mean over 9 frames: sound 3.1, camera 71.9, project 0, advance 24.6, capture 0, hud 1.2, draw 0, unaccounted 0 ms
  frame rate 52 fps (0 worst, 21276 best), 447.7 ms; mean over 4 frames: sound 2.1, camera 221.2, project 0, advance 51.5, capture 0, hud 1.7, draw 0, unaccounted 0 ms
  frame rate 39 fps (0 worst, 21276 best), 143.8 ms; mean over 3 frames: sound 6.5, camera 78.2, project 0, advance 262.1, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 22 fps (0 worst, 21276 best), 59.7 ms; mean over 11 frames: sound 2, camera 67.1, project 0, advance 22.2, capture 0, hud 2.4, draw 0, unaccounted 0 ms
  frame rate 22 fps (0 worst, 21276 best), 41.5 ms; mean over 20 frames: sound 2.3, camera 30.4, project 0, advance 13.1, capture 0, hud 1.5, draw 0.2, unaccounted 0 ms
  frame rate 31 fps (0 worst, 21276 best), 30.4 ms; mean over 27 frames: sound 2, camera 19.7, project 0, advance 13.9, capture 0, hud 1, draw 0, unaccounted 0 ms
  frame rate 35 fps (0 worst, 21276 best), 32.7 ms; mean over 36 frames: sound 1.6, camera 13.1, project 0, advance 12.1, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 40 fps (0 worst, 21276 best), 34.7 ms; mean over 39 frames: sound 1.5, camera 12, project 0, advance 11.1, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 36 fps (0 worst, 21276 best), 39.9 ms; mean over 38 frames: sound 1.2, camera 12.1, project 0, advance 11.8, capture 0, hud 1, draw 0, unaccounted 0 ms
  frame rate 21 fps (0 worst, 21276 best), 49.2 ms; mean over 21 frames: sound 2.2, camera 17, project 0, advance 28.4, capture 0, hud 1.6, draw 0, unaccounted 0 ms
  frame rate 39 fps (0 worst, 21276 best), 23.2 ms; mean over 36 frames: sound 1.4, camera 12.3, project 0, advance 13.1, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  frame rate 36 fps (0 worst, 21276 best), 22.4 ms; mean over 34 frames: sound 1.6, camera 15, project 0, advance 12, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 42 fps (0 worst, 21276 best), 18.5 ms; mean over 41 frames: sound 1.4, camera 12.1, project 0, advance 9.9, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 30 fps (0 worst, 21276 best), 41.0 ms; mean over 30 frames: sound 1.5, camera 12.6, project 0, advance 18.6, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 29 fps (0 worst, 21276 best), 43.5 ms; mean over 34 frames: sound 1.3, camera 11.3, project 0, advance 16.4, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  frame rate 40 fps (0 worst, 21276 best), 23.0 ms; mean over 35 frames: sound 1.4, camera 11.2, project 0, advance 15.3, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 29 fps (0 worst, 21276 best), 31.8 ms; mean over 30 frames: sound 1, camera 9.6, project 0, advance 21.9, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  moment cost means over 100 rebuilds: 28.3, 37.3, 19.4, 15.8, 19.9 ms; sample 2, 20.3, 12.8, 10.2, 14.8 ms
== main b3c5e0399
  gc: paused 2.80 ms a frame; collections gen0 333, gen1 121, gen2 2; allocated 3.28 MB a frame; render thread 709,670 bytes a frame
  frame rate 32 fps (0 worst, 21008 best), 35.4 ms; mean over 24 frames: sound 1.7, camera 25.4, project 0, advance 12.5, capture 0, hud 1, draw 0, unaccounted 0 ms
  frame rate 34 fps (0 worst, 21008 best), 26.0 ms; mean over 31 frames: sound 0.9, camera 18.1, project 0, advance 12.2, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 45 fps (0 worst, 21008 best), 22.0 ms; mean over 41 frames: sound 0.9, camera 11.9, project 0, advance 10.6, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 53 fps (0 worst, 21008 best), 27.3 ms; mean over 56 frames: sound 0.7, camera 8.1, project 0, advance 8.4, capture 0, hud 0.5, draw 0, unaccounted 0 ms
  frame rate 47 fps (0 worst, 21008 best), 27.3 ms; mean over 47 frames: sound 1.2, camera 10, project 0, advance 9.4, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 42 fps (0 worst, 21008 best), 23.9 ms; mean over 42 frames: sound 1, camera 11.5, project 0, advance 10.7, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 44 fps (0 worst, 21008 best), 26.4 ms; mean over 45 frames: sound 1.1, camera 10.3, project 0, advance 10.2, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 45 fps (0 worst, 21008 best), 20.6 ms; mean over 38 frames: sound 1, camera 11.6, project 0, advance 9, capture 0, hud 5, draw 0, unaccounted 0 ms
  frame rate 50 fps (0 worst, 21008 best), 16.7 ms; mean over 49 frames: sound 0.8, camera 9.6, project 0.1, advance 9.3, capture 0, hud 0.5, draw 0, unaccounted 0 ms
  frame rate 49 fps (0 worst, 21008 best), 27.6 ms; mean over 47 frames: sound 1, camera 10, project 0, advance 9.4, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 44 fps (0 worst, 21008 best), 31.3 ms; mean over 45 frames: sound 1.5, camera 11.3, project 0, advance 9.1, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  frame rate 53 fps (0 worst, 21008 best), 18.7 ms; mean over 46 frames: sound 0.9, camera 10.1, project 0, advance 9.5, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 44 fps (0 worst, 21008 best), 29.3 ms; mean over 46 frames: sound 1, camera 10.5, project 0, advance 9.5, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  frame rate 48 fps (0 worst, 21008 best), 27.5 ms; mean over 47 frames: sound 1.3, camera 10.1, project 0, advance 9.4, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 57 fps (0 worst, 21008 best), 24.6 ms; mean over 55 frames: sound 0.5, camera 8.7, project 0, advance 8.4, capture 0, hud 0.6, draw 0, unaccounted 0 ms
  frame rate 45 fps (0 worst, 21008 best), 24.9 ms; mean over 45 frames: sound 1.2, camera 9.5, project 0, advance 10.9, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 46 fps (0 worst, 21008 best), 21.4 ms; mean over 49 frames: sound 0.9, camera 9.9, project 0, advance 9.1, capture 0, hud 0.5, draw 0, unaccounted 0 ms
  frame rate 35 fps (0 worst, 21008 best), 33.4 ms; mean over 36 frames: sound 1.3, camera 13.6, project 0, advance 11.7, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  moment cost means over 100 rebuilds: 16.2, 12.1, 13.8, 12.3, 12.5, 12.4, 12.5 ms; sample 9.4, 7.2, 8.7, 7.5, 7.7, 7.6, 7.9 ms
```

Environment: one desktop, both runs back to back under `run-exclusive.ps1`, window off screen; the B920 implementer
agent was running in another worktree throughout, unlocked (tests only), so both sides carry its load alike. The first
moment-cost line of the earlier, filtered run of the fix (12.1 to 27.1 ms) agrees.

## Verdict

**The seconds-a-frame regression is the listing walk, and the fix removes it**: `advance` went from 4,398-8,632 ms a
frame to 9.9-262.1 ms (interval means), frames per interval from 1 to 3-41, allocation from 222 MB to 3.58 MB a frame.

**A residual remains against main and is open**: `advance` 9.9-262.1 ms (8 of 17 intervals at 11-16) against main's
8.4-12.5 ms; `sample` 2, 20.3, 12.8, 10.2 and 14.8 ms against 7.2-9.4 ms; frames per interval 3-41 against 24-56. The
branch's first three intervals also show `advance` means of 262.1 ms (3 frames) and `camera` 221.2 ms (4 frames), which
main does not. That the forward classification's first use pays for a track's whole history there is interpolated, not
traced. The residual's site is not measured yet; a second trace is next.

**Corrections to the sections above** (B891 round 26 review, which may not be edited after the run): main's shown
lines measure 48 and 51 frames an interval and `advance` 7.2 and 8.9 ms, not the table's "48-62" and "7.0-9.0", which
no shown line supports. The Result's "stays under 6,000 sealed" was the first fixture's bound; on the round-26
fixture (facts-only stretches, an end, a changing move child) the sealed walk asks 370 steps, asserted exactly.
