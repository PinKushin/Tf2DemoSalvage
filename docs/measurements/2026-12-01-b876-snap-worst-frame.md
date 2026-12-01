# B876 review 7: the worst frame of an approximate seek's exact rebuild, during playback

## Observation

D271 draws a seek the background pass has not reached approximately and owes it the exact rebuild once the pass gets
there. Review 7 (Fable H1, Sonnet) found that rebuild ran in one call — up to ~265 ticks, an estimated 0.3-0.7 s hitch
mid-playback — and the lead made it reachable and spread it across frames as a cold seek's pre-roll is (`FramePresenter.Snap`,
`RewindTicksPerFrame` = 8).

## Question

On z1800, an approximate seek to 30000 while playing, the pass then catching up: what is the worst frame while the exact
rebuild is spread?

## Method

`checkpoint-pass <z1800> 30000 0 snap` (new mode, `tools/Tf2DemoSalvage.Probe/Probes/CheckpointPassProbe.cs`), Release, under
`run-exclusive.ps1` (exclusive), branch `fix/b876-fix7b` at `24d32de9a` plus the probe. Two pipelines bound by the window's own
methods, as the probe's other modes: the window's, and the pass's over a second timeline of the same file. A `FramePresenter`
with `SkipsAcrossFrames = true`, as `ViewerSession.Window` sets it, follows a `CheckpointPass` held at its start; the seek to
30000 is drawn approximately; the pass is released; then frames run as the viewer's do (`HostFrame`, `StepSkip` first, the
transport's show a tick on when no skip took the frame), paced by a 15 ms join on the pass while it runs. Each frame timed
with `Stopwatch`; frames split into the approximate seek's (skips before the first played frame), played frames, and the
exact rebuild's (from the frame that begins it — `Approximate` turning false — to its landing). The presenter's own
`rewind rebuilt` lines carried. No device: windows pose with the view that sees nothing. One run.

**No prediction was written before the run.** The first run had `SkipsAcrossFrames` false (the probe's omission, not
production's), and drew the exact rebuild in one frame: 233 ticks, 301.8 ms, which matches the review's estimate.

## Result

| | z1800, seek to 30000 |
|---|---|
| approximate seek (133 ticks, nothing restored) | 17 frames, 2496.7 ms posing in all, **worst frame 1876.6 ms** (the first: cold model and archive caches) |
| played frames while the pass caught up | 2181 frames (30000 to 32182), median 1.08 ms, worst 49.1 ms |
| pass reached when the rebuild began | ≥ 32181 (33557 at the end of the run) |
| exact rebuild (260 ticks, from the checkpoint at 31920) | 34 frames (33 batches and the landing), 300.5 ms posing, median 10.24 ms, **worst frame 16.03 ms** |

## Verdict

Spread, the exact rebuild's worst frame is 16.0 ms against 300.5 ms in one call: the snap no longer hitches. The worst
frame of the whole sequence is the approximate seek's first, 1.9 s, which is cold caches on the first seek after load and
not the snap. Played frames reach 49 ms while the pass runs beside them on the same machine (one run; the cause, pass
contention or a collection, is not separated).
