# B933 — the opening stall on z1800, before and after classifying in chunks (2026-12-13)

**Question:** where do the opening seconds of `z1800.dem` opened at `--tick 20000` go, and does the classification of
B932 cause them?

## Environment

- Machine: the owner's desktop, every run under `run-exclusive.ps1`, nothing else holding the lock. Load before and
  after each run not recorded.
- Before: `cdf5f42d4` (d283-merge, B937 merged). After: branch `fix/b933-classify-in-chunks` on top of it.
- Viewer: Debug build, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --measure 10` (run 5: `--measure 60`).
- Probe: Release, `classify-contention z1800 6`.

## Raw output

Viewer log, before (`viewer-20261213-154319-26984.log`):

```
15:45:01.342 WARN [render] SLOW MOMENT 26131 ms: sample 13320.3, drawlist 502.8, models 1.9, pose 14.2 ...
15:45:01.377      [render] rewind rebuilt entities from 6 ticks before 6 in 18357.5 ms over 0 frames
15:45:03.507 WARN [render] SLOW FRAME 20503 ms: sound 61.1, camera 461, project 0, advance 18624.6, capture 0.1, hud 1356.1, draw 0; unaccounted 0 ms; gc 1407/337/1 paused 4969 ms
15:45:05.689      [render] rewind rebuilt entities from 133 ticks before 20000 in 1454.6 ms over 25 frames
```

Probe, before (whole tracks under the sampling lock):

```
control: PropsAt(6) with no classifier in 73.2 ms
  PropsAt(853) waited 1922.7 ms, 14528 ms into classification
classification: 19114 ms; 1008 PropsAt calls meanwhile, worst 1922.7 ms
```

Probe, chunks of 256 ticks, no giving way:

```
control: PropsAt(6) with no classifier in 78.3 ms
classification: 19180 ms; 5656 PropsAt calls meanwhile, worst 121.0 ms
```

Viewer, chunks of 256 ticks, with the drawlist parts now logged (`viewer-20261213-161651-15800.log`):

```
16:18:05.552 WARN [render] SLOW MOMENT 1988 ms: sample 72.4, drawlist 1913 (prepare 1912.2, players 0.2, place 0, filters 0.6), ...
16:18:12.697      [render] rewind rebuilt entities from 6 ticks before 6 in 14903.2 ms over 0 frames
```

`dotnet-trace` of that build (speedscope, time under each frame summed over every thread): 12,280 ms under
`DemoTimeline.HiddenPropAt`, of it 10,300 ms in `Lock.TryEnterSlow`.

Probe, chunks of 32 ticks and the classifier giving way to a waiting frame:

```
control: PropsAt(6) with no classifier in 76.3 ms
classification: 683822 ms; 694726430 PropsAt calls meanwhile, worst 76.0 ms
```

Viewer, the same build (`viewer-20261213-164904-30336.log`, then `viewer-20261213-165236-31504.log` at `--measure 60`):

```
16:50:16.679 WARN [render] SLOW MOMENT 2135 ms: sample 67, drawlist 66.7 (prepare 22.6, players 11, place 0.3, filters 32.8), models 1800.9, pose 174.7 ...
16:50:17.409      [render] rewind rebuilt entities from 6 ticks before 6 in 4247.2 ms over 0 frames
16:53:49.541      [render] rewind rebuilt entities from 6 ticks before 6 in 3684.9 ms over 0 frames
16:53:51.224 WARN [render] SLOW FRAME 5384 ms: sound 63.6, camera 451.3, project 0, advance 3781.3, capture 0.1, hud 1087.1, draw 0; ...
16:53:57.116      [render] rewind rebuilt entities from 133 ticks before 20000 in 4979.1 ms over 25 frames
16:54:05.447      [demo] timeline listings classified in 25813 ms
```

## Verdict

- The 18 s stall was the **opening rewind to tick 6**, not the seek to 20000, and it was B932's classifier holding
  the sampling lock: first for a whole track at a time (`sample`), then, in chunks, for each holstered weapon's
  `HiddenPropAt` (`drawlist` → `prepare`), because `Lock` lets the releasing thread re-enter ahead of a waiter.
- After: the opening rewind 3.7 to 4.2 s, down from 18.4 s (14.9 s with chunks alone), the frame holding it 5.4 s, down from
  20.5 s. What remains is mostly the first model upload (`models 1800.9`) and not lock waiting.
- The giving way starves the classifier under a frame thread that never pauses (the probe, 684 s). In the viewer it
  finishes in 25.8 s, against 19.1 s with nothing else running.
- The jump to 20000 took 5.0 s over 25 frames, against 1.5 s before: *not traced*, one run each.
