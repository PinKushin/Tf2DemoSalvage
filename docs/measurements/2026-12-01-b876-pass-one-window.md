# B876: the checkpoint pass one window at a time, against a second whole timeline

## Observation

D271's background pass decoded the demo a second time, whole, and `2026-12-01-d271-light-step-and-pass.md` recorded the heap
going from 5.5 to 12.7 GB on z1800 while it ran — "+7.2 GB" — and filed it open in B876. Branch `fix/b876-d271b` makes the
pass walk the demo into checkpoints (`TimelineWindows.Walk`, every `CheckpointPass.WindowTicks` = 1064 ticks) and pose one
window of it at a time, restoring its own checkpoint at each window's start as a seek does (D270).

## Question

Does the windowed pass keep exactly the checkpoints the whole-timeline pass keeps on a real demo, and what does each hold
and cost?

## Method

`checkpoint-pass <demo> <tick> 200 whole [heap]` (Release, `run-exclusive.ps1 -Shared`, the machine shared with other agents):
the production windowed pass, then the whole-timeline pass it replaced, every checkpoint fingerprint of the two compared.
`heap` samples the **live** heap — after a full compacting collection, as `timeline-windows` measures it — every 5 s while
each pass runs; the collections pause the pass, so a `heap` run's times are not the pass's. The times quoted are from a run
without `heap`.

**The instrument the D271 number came from was wrong.** It sampled `GCMemoryInfo.HeapSizeBytes` with no collection: the heap
as the last GC left it, garbage included. A decode allocates heavily, so that number is mostly garbage the collector had not
yet been asked for. Its control: the same probe's whole-timeline "before" read 7058-9149 MiB in three runs whose live
"before" is 4415-4425 MiB.

Diagnostics on the way (the same probe; `restore` = the windowed pass's spans and restores over one whole timeline, never
rebinding): the first windowed run differed at 423 of 433 checkpoints from tick 1330, the first after the first window. The
restores alone over one timeline differed at 0 of 32 (to tick 4219); `window-gestures z1800 17 1198 1340` found the window's
and the whole timeline's player gestures equal at all 143 ticks. The cause was the rebind: `DemoSystems.Bind` resets the
appearance and points it at the window, and `DemoAppearance.Ensure` gathers its weapon roles and scenes from the frames of the
timeline it is given — a window's lose a voice command's scene (entity 17's `Vcd` gesture at 1222). Keeping the appearance on
the whole recording: 0 of 35 differing to tick 4540, then 0 of 433 over the whole demo.

## Result

| z1800 (ticks 0-57549) | windowed (this branch) | whole (D271) |
|---|---|---|
| checkpoints | 433, **0 differing** from the whole pass's | 433 |
| pass time, no heap sampling, same run | 119.0 s, 36.0 s of it walking, 38.0 s building 54 windows | 73.0 s, 27.6 s of it decoding |
| live heap before, at its sampled peak | 4415 MiB, 5526 MiB (**+1.11 GB**) | 4425 MiB, 5765 MiB (**+1.34 GB**) |
| heap as D271 sampled it (garbage included), before and peak | 6176, 13003 MiB | 9149, 11053 MiB |

| f12 `demostf-cp_process_f12-2026-08-08-2207` (ticks 0-96628), one `heap` run | windowed | whole |
|---|---|---|
| checkpoints | 727, **0 differing** | 727 |
| live heap before, at its sampled peak | 7381 MiB, 8611 MiB (**+1.20 GB**) | 7389 MiB, 9413 MiB (**+1.98 GB**) |
| pass time, **paused by the heap samples** (not the pass's own) | 404.3 s, 150.3 s walking, 187.3 s building 91 windows | 228.0 s, 138.6 s decoding |

## Verdict

No prediction was written before the runs. The windowed pass is exact on both demos. **But the premise was an instrument
artifact**: the second whole timeline holds about 1.3 GB live on z1800 and 2.0 GB on f12, not 7.2 GB, and windowing saves
about 0.2 GB of that on z1800 and 0.8 GB on f12 at the sampled peak (a 5 s sample misses a window's own peak) while the pass
takes 63% longer on z1800 and about 77% on f12 — the walk and the windows decode the demo twice.

## Conclusion

Filed in B876 for the lead's decision: keep the windowed pass (a smaller live peak, a slower pass), or return to the
whole-timeline pass. A pass that decodes once and still holds one window would take a walk that finishes a copy of its
builder at each window's end instead of storing checkpoints to decode from again — Core work not done here.
