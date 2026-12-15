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

Run at 18:32 on `f537a6377` (the record's commit on `36d702238`), nothing else holding the lock; the trace is in the
session's scratch directory, not committed. The run's log:

- `model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 48107 ms (lookback 168, skipped
  ticks 17, building 47352, posing 321 of which simulate 166, bones 1, skin 0; the rest placing decals); 67 held`
- `SLOW FRAME 51924 ms: … advance 51314.7 …; gc 3617/583/1 paused 12136 ms`

Control: the trace's `StepDecalWalk` holds 48,112 ms on the window thread against the log's 48,107; `MomentPresenter.ShowAs`
holds 47,259 ms against `building`'s 47,352. Both within a tenth. 834 posed ticks from 18374, as in the Observation.

Inclusive time inside `FramePresenter.StepDecalWalk` (48,112 ms):

| method | ms | share |
|---|---|---|
| `MomentScene.Pack` | 46,977 | 97.6% |
| `EntityModelSet.UpdateClientSideAnimations` | 46,943 | 97.6% |
| `EntityModelSet.MainSequence` | 46,881 | 97.4% |
| `EntityModelSet.ActivityBegan` | 46,881 | 97.4% |
| `Buffer.BulkMoveWithWriteBarrier` | 42,843 | 89.0% |
| `ScenePropTrack.Sample` | 20,785 | 43.2% |
| `PlayerProps.Add` | 16,898 | 35.1% |

`ActivityBegan` is reached only through `MainSequence`'s roll, and on a players-only show `MainSequence` writes no
entry (`EntityModels.Sequences.cs`, "A decal replay's show is no frame"). So each replayed tick compares with the last
DRAWN frame, before the seek, fails the hold, and rolls again through `ActivityBegan`'s 2,048-tick walk of the
timeline (`ActivityScanTicks`), one `PlayerPropAt` sample per tick walked, per player. The stack nesting under
`ActivityBegan` is as the sampler reports it; inlined frames may be missing from it
(`docs/memory/a-sampled-stack-omits-inlined-methods.md`).

The two runs held 75 and 67 model decals on the same tree and the same command, so the replay's outcome varies
between runs. Not explained here.

## Verdict

The Prediction section states none, so nothing is confirmed or falsified; the profile answers the question. Nearly all of `building` (97.4% of the replay) is
`ActivityBegan`'s timeline walk, which runs again on every replayed tick because the replay keeps no main-sequence
entry of its own. Garbage collection paused the slow frame for 12.1 s of its 51.9 s.
