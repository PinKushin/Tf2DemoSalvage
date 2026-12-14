# B938 — where the model decals' replay spends its `building` time (2026-12-14)

## Observation

On `36d702238` (d283-merge, B935 merged), `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --first-person
--measure 60 +fps_max 0` logged (viewer log of 2026-12-14 18:19:04):

- `model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 43428 ms (lookback 189, skipped
  ticks 15, building 42659, posing 337 of which simulate 197, bones 4, skin 0; the rest placing decals); 75 held`
- `window thread dispatched nothing for 45201 ms, until now`
- `SLOW FRAME 45839 ms: … advance 44791.7 …; gc 3521/541/1 paused 11177 ms`

So B938 reproduces on the base: `building`, the `ShowOnly(tick)` call made for each of the 834 posed ticks in
`FramePresenter.StepDecalWalk` (`managed/Tf2DemoSalvage.Presentation/FramePresenter.Seek.cs:1070-1074`), is 42.7 s of
the 43.4 s replay, about 51 ms a tick (arithmetic), and the frame it sits in paused 11.2 s for the collector.

## Question

Which methods under `ShowOnly` take the replay's `building` time, and how much of it is garbage collection?

## Prediction

None: this is a profile, run to find where the time goes, not to test a guess.

## Method

- Tree: branch `fix/b938-decal-replay` at `36d702238`, Debug build (what the owner runs).
- `dotnet-trace collect --profile dotnet-sampled-thread-time --format Speedscope -o <scratch>/b938.nettrace --
  tf2demoview.exe z1800.dem --tick 20000 --first-person --measure 60 +fps_max 0`, with `TF2VIEW_AUTOPLAY=1`, under
  `run-exclusive.ps1`.
- Read the window thread's samples inside `FramePresenter.StepDecalWalk`, and inside it the inclusive time of each
  method under the `ShowOnly` delegate, down to where the time splits. GC time is the samples in the runtime's
  collection frames on that thread.

## Control

- The trace's inclusive time in `StepDecalWalk` must come within a tenth of the same run's logged replay figure (the
  `in N ms` of its `model decals:` line), and the `ShowOnly` share within a tenth of its `building` figure. If not,
  the sampler is not seeing that thread and nothing below is read.
- The same run's `model decals:` line must again report about 834 posed ticks from 18374, so the workload is the
  Observation's.

## Result

## Verdict
