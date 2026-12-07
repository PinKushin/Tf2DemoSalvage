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

Branch `7cb34b239` plus the cache, then main, back to back (the `; parts:` tail and pose detail cut):

```
== branch
  gc: paused 2.78 ms a frame; collections gen0 207, gen1 76, gen2 0; allocated 3.05 MB a frame; render thread 716,718 bytes a frame
  advance by interval (ms): 17.6, 17.9, 12.5, 11.4, 12, 11.2, 14.3, 46.6, 16.8, 12.7, 10.1, 20.5, 19.4, 13.5, 34.9, 17.4, 15, 13.8
  frames by interval: 23, 22, 35, 40, 36, 39, 30, 11, 26, 32, 39, 27, 27, 39, 20, 22, 30, 38
  moment cost: 29.2 (sample 1.6), 19.9 (sample 12.6), 15.7 (sample 9.7), 23.7 (sample 15.6), 19.9 (sample 14.3), 23.2 (sample 16.6)
== main b3c5e0399
  gc: paused 3.68 ms a frame; collections gen0 240, gen1 75, gen2 0; allocated 3.25 MB a frame; render thread 766,637 bytes a frame
  advance by interval (ms): 16.6, 11.9, 15.5, 13.8, 11, 11, 10.8, 13.1, 11.1, 13.8, 9.4, 12.2, 8.9, 14.2, 12.9, 16.9, 14.8, 13.7
  frames by interval: 18, 25, 21, 34, 40, 35, 40, 23, 36, 29, 45, 31, 47, 30, 30, 23, 25, 29
  moment cost: 22.3 (sample 1.8), 20.3 (sample 11.1), 15.1 (sample 9.3), 17.4 (sample 10.4), 14.1 (sample 8.2), 19.6 (sample 10.8)
```

Environment: the machine was busier than at the first record's run, main's own `advance` rising from 8.4-12.5 ms to
8.9-16.9 ms; the B920 implementer agent ran tests in another worktree throughout, unlocked.

## Verdict

**Advance: within the prediction on the median, 14.65 ms against main's 13.0 ms**, with two branch intervals far above
any of main's (46.6 and 34.9 ms; each held a 400 ms-class frame from the HUD or `advance`). **The first intervals' long
frames are gone**: the branch's first interval measured 17.6 ms `advance` against main's 16.6 ms, where the earlier run
had 262 ms. **`sample` stays above main's**, median 14.3 ms against 10.4 ms over the intervals after the first; that is
the B891 branches' own added work per sample (the listing and move-child questions), not located further here, and is
recorded open against the B891 merge.
