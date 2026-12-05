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
anything ([[an-addition-above-valve-is-allowed]], D246). **Key every freeze on the VIEWER's pause**
(`WindowFrame.ViewerPaused`, `!_transport.Playing`), never on a pause recorded in the demo (`ClientFrameTime.Running`),
which TF2 plays through and playback must keep byte for byte. Three freezes that do (2026-12-05): the jiggle solver holds
its last swing on the goal behind `HoldsJiggle` (B912, no integration, not a step clamp); the HUD splits its clocks, the
animation clock (`HudState.RealTime`: fades, model panels) holding while the tick clock (`HudState.TickTime`: the 250 ms
`OnTick`s) runs so a camera switch and `+showscores` still reach the HUD (B913); and the bloom amount holds through the
device's `BloomHold` feed, a paused seek landing on the playthrough's amount (`BloomAmount.Walked`, D270) (B915).
Everything else drawn steps on the client's clocks, which hold. `PausedFrameUiTests` holds the rule in the UI gate (two
paused captures 2 s apart, pixel for pixel, controlled by two playing ones).
Related: [[a-paused-frame-is-two-moments]], [[a-paused-frame-walks-no-animation-event]].
