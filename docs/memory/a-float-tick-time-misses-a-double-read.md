---
name: a-float-tick-time-misses-a-double-read
description: DemoTimeline's per-update `interval` is float; `tick * interval` stored and compared against a double `now × IntervalPerTick` misses at the exact tick (B876, z1800 entity 558).
metadata:
  type: project
---

`DemoTimeline`'s per-update code takes `float interval`, so `tick * interval` is a FLOAT product. Readers in
`ScenePropTrack` compute `now * IntervalPerTick` in double. For some ticks (2706 × 0.015f) the float rounds a hair above
the double, so an `<=` search at the change's own tick misses it — and a stepped timeline whose wake lands there keeps a
stale answer while a cold seek reads it (B438 break). Found by the z1800 corpus stepped-vs-cold assertion in B876
session 5b; a synthetic two-update fixture did NOT reproduce it (its wakes differ), so the corpus test is the pin.

**Why:** the bug looked like a missing wake; adding a wake "fixed" nothing, and only sabotage (restoring the float
product) proved the cause.

**How to apply:** store a time a double reader compares against as `tick * (double)interval`, or keep ticks and compare
ticks. The same float products remain for `AnimationStartSeconds`, `DiscontinuitySeconds`, `ChamberStartedSeconds` (filed
in RISKS B876). Relates to [[instrument-bugs-outnumber-decoder-bugs]].
