---
name: a-seek-draws-the-playthrough
description: D270 — seek/scrub to tick T draws exactly what playing to T draws (video-file scrubbing), above Valve; no per-seek client clock
metadata:
  type: project
---

A seek, scrub, skip, rewind or checkpoint window at tick T draws what playing through to T draws. Video-file behaviour,
above Valve: TF2's `SkipToTick` leaves a lagging clock; this viewer does not reproduce it (D270, owner 2026-11-30).

**Why:** owner wants to "scrub over the demo like it was a raw video file in adobe"; calls TF2's seek drift "honestly a
tf2 bug... i want our seeks to be determinite"; third change of seek behaviour
(whole timeline, 32+ GB → checkpoints D217 → TF2's seek clock B873/B876). Per-seek clocks cost B876 rounds 3-7 ([[a-fifth-review-round-is-a-symptom]]).

**How to apply:**
- Oracle for any seek path = the playthrough at T. Test seek == playthrough, not seek == "TF2's seek".
- Code that exists only to give a seek its own clock or frame grouping is removed, each removal with a seek == playthrough test.
- Playback rules stay at full parity. Memory is not a reason either way: checkpoints serve both.
- Related: [[an-above-valve-rule-holds-on-every-path]], [[a-whole-timeline-can-leak-the-future]].
