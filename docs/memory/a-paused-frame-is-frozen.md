---
name: a-paused-frame-is-frozen
description: D279 — while paused, nothing drawn moves, even effects TF2 keeps running; above Valve, for video making
metadata:
  type: project
---

While playback is paused, every effect freezes — particles, animations, materials — even where TF2 keeps one running
through a demo pause. This is an above-Valve rule (D279, owner 2026-12-03: "i kinda want our everything to pause, go above
valve on that, make video making easier", confirmed "its a decision, too, its an above valve rule").

**Why:** a pause that holds still makes video making easier.

**How to apply:** never port an engine behaviour that keeps something moving while paused; a parity fix may not unfreeze
anything ([[an-addition-above-valve-is-allowed]], D246). **Not yet true** (audit 2026-12-05): the jiggle bones (B912),
the HUD's real-time clock (B913) and the bloom walk (B915) still move a paused frame, each filed with the trade its freeze
needs decided; everything else drawn steps on the client's clocks, which hold. `PausedFrameUiTests` holds the rule (two
paused captures 2 s apart, pixel for pixel, controlled by two playing ones) and is `[Explicit]` until those close.
Related: [[a-paused-frame-is-two-moments]], [[a-paused-frame-walks-no-animation-event]].
