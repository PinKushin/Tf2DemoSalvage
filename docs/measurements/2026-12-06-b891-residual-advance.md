# B891's residual advance cost after the listing fix

## Observation

After `39baece2d` (`docs/measurements/2026-12-06-b891-advance-regression.md`), f12 at tick 5000 measured `advance`
10-28 ms a frame (most intervals 11-16) against main's 8.4-12.5 ms back to back, `sample` 10-20 ms against 7.2-9.4 ms,
with 262 ms and 221 ms frames in the branch's first intervals that main does not show.

A four-minute trace of `9f23effb4` (`dotnet-trace collect --profile dotnet-sampled-thread-time --duration 00:00:04:00`,
`--measure 120`, read with `cpu-trace <file> 150 240 23824 45 under:AdvanceSample`): `AdvanceSample` held 4,829 of the
render thread's 38,400 samples in the window. Under it, `LastListingFrameAtOrBefore` 47.0% (the sealed track's forward
classification), `ListingStateChangesAfter` 20.3%, `TrackSlots.DescendantsStateChangesAfter` 20.1% (19.0% leaf),
`PollGC` 63.8% leaf, `Monitor.Enter_Slowpath` 14.0% leaf. `TrackSlots.Descendants` built a `HashSet` and a `Queue` for
every call, one call per stretch the classification crosses.

## Question

Does walking each slot's descendants once (a cached array per slot) bring the branch's `advance` and `sample` to
main's, and does it remove the first intervals' long frames?

## Method

`TrackSlots.Descendants` cached per slot in a `ConcurrentDictionary` (uncommitted on `9f23effb4`). The same command as
the earlier record, `--tick 5000 --first-person --measure 20 +fps_max 0`, f12, Debug, window off screen, branch then
main back to back under `run-exclusive.ps1`.

## Control

Main `b3c5e0399` in the same run. Prediction: `advance` within 2 ms of main's interval means; the first intervals'
frames under 100 ms.

## Result

Branch `7cb34b239` (`9f23effb4` plus a comment-only commit) plus the cache, then main, back to back; the viewer's own
lines, the `; parts:` tail cut and the moment-cost lines cut after their sample term:

```
== branch
  gc: paused 2.78 ms a frame; collections gen0 207, gen1 76, gen2 0; allocated 3.05 MB a frame; render thread 716,718 bytes a frame
  frame rate 31 fps (0 worst, 21321 best), 55.0 ms; mean over 23 frames: sound 1.6, camera 23.9, project 0, advance 17.6, capture 0, hud 1.2, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 29.2 ms = sample 1.6 (players 0.32), …
  frame rate 26 fps (0 worst, 21321 best), 25.4 ms; mean over 22 frames: sound 1.4, camera 22.8, project 0, advance 17.9, capture 0, hud 1.6, draw 0, unaccounted 0 ms
  frame rate 34 fps (0 worst, 21321 best), 31.5 ms; mean over 35 frames: sound 1.3, camera 14, project 0, advance 12.5, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 44 fps (0 worst, 21321 best), 19.9 ms; mean over 40 frames: sound 1, camera 11.6, project 0, advance 11.4, capture 0, hud 0.8, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 19.9 ms = sample 12.6 (players 0.11), …
  frame rate 32 fps (0 worst, 21321 best), 38.5 ms; mean over 36 frames: sound 1.8, camera 13.4, project 0, advance 12, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 36 fps (0 worst, 21321 best), 34.8 ms; mean over 39 frames: sound 1.6, camera 12.2, project 0, advance 11.2, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 26 fps (0 worst, 21321 best), 51.5 ms; mean over 30 frames: sound 1.7, camera 17.8, project 0, advance 14.3, capture 0, hud 1, draw 0.1, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 15.7 ms = sample 9.7 (players 0.1), …
  frame rate 17 fps (0 worst, 21321 best), 70.0 ms; mean over 11 frames: sound 3.7, camera 23.6, project 0, advance 46.6, capture 0, hud 16.6, draw 0, unaccounted 0 ms
  frame rate 28 fps (0 worst, 21321 best), 26.9 ms; mean over 26 frames: sound 2.2, camera 17.8, project 0, advance 16.8, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 33 fps (0 worst, 21321 best), 27.2 ms; mean over 32 frames: sound 2, camera 15.8, project 0, advance 12.7, capture 0, hud 1.1, draw 0, unaccounted 0 ms
  frame rate 44 fps (0 worst, 21321 best), 22.8 ms; mean over 39 frames: sound 2, camera 13.2, project 0, advance 10.1, capture 0, hud 0.7, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 23.7 ms = sample 15.6 (players 0.11), …
  frame rate 25 fps (0 worst, 21321 best), 72.3 ms; mean over 27 frames: sound 1.9, camera 14.8, project 0, advance 20.5, capture 0, hud 1.2, draw 0, unaccounted 0 ms
  frame rate 25 fps (0 worst, 21321 best), 39.1 ms; mean over 27 frames: sound 2, camera 15, project 0, advance 19.4, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 36 fps (0 worst, 21321 best), 33.9 ms; mean over 39 frames: sound 1.2, camera 10.7, project 0, advance 13.5, capture 0, hud 0.7, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 19.9 ms = sample 14.3 (players 0.08), …
  frame rate 24 fps (0 worst, 21321 best), 32.8 ms; mean over 20 frames: sound 1.1, camera 13.5, project 0, advance 34.9, capture 0, hud 0.9, draw 0.1, unaccounted 0 ms
  frame rate 31 fps (0 worst, 21321 best), 422.9 ms; mean over 22 frames: sound 0.7, camera 8.6, project 0, advance 17.4, capture 0, hud 18.6, draw 0, unaccounted 0 ms
  frame rate 35 fps (0 worst, 21321 best), 20.7 ms; mean over 30 frames: sound 2, camera 15, project 0, advance 15, capture 0, hud 0.8, draw 0, unaccounted 0 ms
  frame rate 35 fps (0 worst, 21321 best), 33.8 ms; mean over 38 frames: sound 1.1, camera 10.5, project 0, advance 13.8, capture 0, hud 0.8, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 23.2 ms = sample 16.6 (players 0.12), …
== main b3c5e0399
  gc: paused 3.68 ms a frame; collections gen0 240, gen1 75, gen2 0; allocated 3.25 MB a frame; render thread 766,637 bytes a frame
  frame rate 41 fps (0 worst, 20703 best), 47.5 ms; mean over 18 frames: sound 2.2, camera 33.2, project 0, advance 16.6, capture 0, hud 1.2, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 22.3 ms = sample 1.8 (players 0.17), …
  frame rate 31 fps (0 worst, 20703 best), 36.2 ms; mean over 25 frames: sound 1.1, camera 24.5, project 0, advance 11.9, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 23 fps (0 worst, 20703 best), 44.9 ms; mean over 21 frames: sound 2.6, camera 26.7, project 0, advance 15.5, capture 0, hud 1.4, draw 0.3, unaccounted 0 ms
  frame rate 38 fps (0 worst, 20703 best), 29.9 ms; mean over 34 frames: sound 1.6, camera 13.1, project 0, advance 13.8, capture 0, hud 1, draw 0, unaccounted 0 ms
  frame rate 43 fps (0 worst, 20703 best), 19.1 ms; mean over 40 frames: sound 1.6, camera 11.7, project 0, advance 11, capture 0, hud 0.7, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 20.3 ms = sample 11.1 (players 0.2), …
  frame rate 30 fps (0 worst, 20703 best), 64.9 ms; mean over 35 frames: sound 1.8, camera 14.4, project 0, advance 11, capture 0, hud 1.4, draw 0.1, unaccounted 0 ms
  frame rate 43 fps (0 worst, 20703 best), 37.2 ms; mean over 40 frames: sound 1.2, camera 11.7, project 0, advance 10.8, capture 0, hud 1.2, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 15.1 ms = sample 9.3 (players 0.08), …
  frame rate 29 fps (0 worst, 20703 best), 46.3 ms; mean over 23 frames: sound 2.5, camera 20, project 0, advance 13.1, capture 0, hud 9.3, draw 0, unaccounted 0 ms
  frame rate 38 fps (0 worst, 20703 best), 25.2 ms; mean over 36 frames: sound 1.4, camera 14.7, project 0, advance 11.1, capture 0, hud 0.7, draw 0, unaccounted 0 ms
  frame rate 30 fps (0 worst, 20703 best), 26.4 ms; mean over 29 frames: sound 2.1, camera 17.1, project 0, advance 13.8, capture 0, hud 1.7, draw 0, unaccounted 0 ms
  frame rate 45 fps (0 worst, 20703 best), 32.9 ms; mean over 45 frames: sound 1.4, camera 11.1, project 0, advance 9.4, capture 0, hud 0.8, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 17.4 ms = sample 10.4 (players 0.24), …
  frame rate 32 fps (0 worst, 20703 best), 37.2 ms; mean over 31 frames: sound 2.1, camera 17.5, project 0, advance 12.2, capture 0, hud 0.9, draw 0, unaccounted 0 ms
  frame rate 46 fps (0 worst, 20703 best), 32.6 ms; mean over 47 frames: sound 1, camera 10.6, project 0, advance 8.9, capture 0, hud 0.6, draw 0, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 14.1 ms = sample 8.2 (players 0.08), …
  frame rate 29 fps (0 worst, 20703 best), 32.7 ms; mean over 30 frames: sound 2.1, camera 15.3, project 0, advance 14.2, capture 0, hud 1.2, draw 0.3, unaccounted 0 ms
  frame rate 32 fps (0 worst, 20703 best), 31.7 ms; mean over 30 frames: sound 2.1, camera 17.3, project 0, advance 12.9, capture 0, hud 0.8, draw 0.1, unaccounted 0 ms
  frame rate 23 fps (0 worst, 20703 best), 102.5 ms; mean over 23 frames: sound 3.1, camera 25.2, project 0, advance 16.9, capture 0, hud 1.5, draw 0.2, unaccounted 0 ms
      moment cost, mean over 100 rebuilds: 19.6 ms = sample 10.8 (players 0.12), …
  frame rate 27 fps (0 worst, 20703 best), 32.1 ms; mean over 25 frames: sound 2.6, camera 20.4, project 0, advance 14.8, capture 0, hud 1, draw 0.1, unaccounted 0 ms
  frame rate 28 fps (0 worst, 20703 best), 48.7 ms; mean over 29 frames: sound 1.5, camera 19.1, project 0, advance 13.7, capture 0, hud 1, draw 0, unaccounted 0 ms
```

Environment: the machine was busier than at the first record's run, main's own `advance` rising from 8.4-12.5 ms to
8.9-16.9 ms; the B920 implementer agent ran tests in another worktree throughout, unlocked.

## Verdict

**Advance: within the prediction on the median, 14.65 ms against main's 13.0 ms**, with two branch intervals far above
any of main's (46.6 and 34.9 ms); what held them is not located. **The early intervals' long frames are gone**: the
branch's first three intervals measured 17.6, 17.9 and 12.5 ms `advance` against main's 16.6, 11.9 and 15.5 ms, where the
earlier run's third interval had 262.1 ms. **`sample` stays above main's**: median 14.3 ms against 10.4 ms over the five
moment-cost samples after each side's first. That it is the B891 branches' own added work per sample (the listing and
move-child questions) is interpolated, not measured, and it is recorded open against the B891 merge.

**Corrections to the Observation** (B891 round 26 review; it may not be edited after the run): the earlier record's
lines put the branch's `advance` at 9.9-262.1 ms (interval means; 8 of 17 intervals at 11-16), not "10-28 ms", and its
262 and 221 ms figures are interval means over 3 and 4 frames (`advance` and `camera`), not single frames. The Method
names base `9f23effb4`; the run was `7cb34b239`, which adds a docs-only commit (this record) to it.
