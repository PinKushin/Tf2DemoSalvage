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
anything ([[an-addition-above-valve-is-allowed]], D246). Owed after B903: an audit of what still moves while paused, a test
that renders one paused frame twice some time apart and finds them identical, and the `docs/ABOVE-VALVE.md` row naming it.
Related: [[a-paused-frame-is-two-moments]], [[a-paused-frame-walks-no-animation-event]].
