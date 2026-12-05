# D271: the light step, the background checkpoint pass and the approximate seek

## Observation

D270's exact seek posed every tick from the newest checkpoint, or from the demo's first tick, through the full scene build:
42-55 s for a first seek mid-match (`2026-11-30-d270-seek-checkpoints.md`). D271 (branch `fix/b876-d271`) adds a light step
before the target's own 133-tick window, a background pass that keeps every checkpoint after a load, and an approximate seek
for a target the pass has not reached.

## Question

What does a light tick cost against a full one, and do their checkpoints agree on a real demo? How long does the pass take
on z1800 and f12, what does it hold, and what does it cost while it runs? What does a seek ahead of the pass cost?

## Method

All Release, `run-exclusive.ps1 -Shared`, the machine shared with other agents (CPU load sampled 2-48% around the runs), so
absolute times are inflated where they overlapped.

- `checkpoint-pass <demo> <tick> 3000` (new): two pipelines bound by the window's own methods (`LevelSystems.Bind`,
  `BindGame`, `MomentPresenter.Hear`; the map's tree among it), over two timelines of the same file, stepped from tick 0 for
  3000 ticks — one in full (entities only, the view that sees nothing: the pre-roll step before D271), one through
  `LightStep`. Each tick's two steps timed apart; every checkpoint's fingerprints (`SavedEntityState.Fingerprint`,
  `SavedFeet.Fingerprint`, round-trip text) compared. Then an approximate seek to the tick (a pass held unstarted), timed by
  the presenter's own line; then a real `CheckpointPass` to the end, its own line carried, the heap sampled each half second.
  Its source is a bare `TimelineMoments`, as `rewind-cost`'s (no recorder prediction or corpse delegates).
- `rewind-cost z1800 30000 600 5 30 20`, now bound by `LevelSystems.Bind` (the map's tree; before, it had none, so every
  renderable was unplaced and the pre-roll set up every entity's bones — see the caveat below).

**Caveat on the comparison with D270's 42 s**: D270's probe set no tree, and an unplaced renderable was collated even under
the view that sees nothing, so its pre-roll built bones for every entity. Both changed here (the tree is bound, and nothing is
collated under `ViewFrustum.Nothing`), so part of the drop from 42 s is the probe, not the light step. The light step's own
share is the full-against-light row, measured in one run over the same ticks.

**Bias**: the full step runs first each tick; both pipelines own their model sets, but the install's weapon and schema caches
are shared, so the light step finds them warm. That favours light.

## Result

| | z1800 (ticks 0-57549) | f12 `demostf-cp_process_f12-2026-08-08-2207` |
|---|---|---|
| full step, ticks 0-3000 | 2.579 ms a tick | 1.708 ms a tick |
| light step, same ticks | 1.944 ms a tick | 1.026 ms a tick |
| checkpoints compared, differing | 23 (23 distinct), 0 | 23 (23 distinct), 0 |
| approximate seek (133 ticks, no restore) | to 30000: 1353 ms in all, 1278 ms posing | to 60000: 737 ms in all, 707 ms posing |
| pass to the last tick | 76.3 s, 27.7 s of it decoding its own timeline; 433 checkpoints | 171.8 s, 102.9 s of it decoding; 727 checkpoints |
| checkpoints held | 18.1 KiB each, 7.66 MiB | 11.5 KiB each, 8.18 MiB |
| heap while the pass runs (**corrected**: no collection before each sample, so garbage included; live, +1.34 GB on z1800 — `2026-12-01-b876-pass-one-window.md`) | 5472 MiB before, 12666 MiB at the sampled peak | 12103 MiB before, 14304 MiB at the sampled peak |
| cold seek, `rewind-cost` (no pass: light from 0, window full) | 30 716 ms at 30000 (1.02 ms a tick) | — |
| rewind 600 back, median | 240 ms (1.8 ms a pre-roll tick, 191-262 ticks) | — |

## Verdict

No prediction was written before the runs. The light step keeps what the full step keeps on both demos' first 3000 ticks (23
checkpoints each, 0 differing) and costs 75% of it on z1800 and 60% on f12 (the "before" heap on f12 holds the two compare
pipelines and the seek's, not yet collected, so its peak says less than z1800's): the profile of a light step (`dotnet-trace`,
`cpu-trace … under:LightStep.Step`) is still the scene build — model packing (`PackModels`, the packed vertex list growing,
22%), players into props (15%), sampling (13%) — of which a step that draws nothing needs only the resolution, not the
vertices. The pass removes the cold seek once it has run, at the price of a second decoded timeline while it runs.

## Conclusion

A seek behind the pass poses at most two windows; a seek ahead of it draws the approximate window at once (about 1.3 s on
z1800 here, against 3.4 s for D270's base window, which collated every entity) and the exact frame when the pass arrives. The
pass's transient heap — a second timeline and pipeline, about 7 GB on z1800 — is the open cost; `B876` records it.
