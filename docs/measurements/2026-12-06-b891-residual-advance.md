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
