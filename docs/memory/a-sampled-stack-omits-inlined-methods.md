---
name: a-sampled-stack-omits-inlined-methods
description: "cpu-trace \"under:X\" on a one-line method the JIT inlined matches nothing; filter on its caller, and control the filter first"
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-14T03:56:45.480Z
---

`DemoHost.Checkpoint()` is a one-line expression body (`=> StateCopy.Of(this, Shared())`). In a Release trace the JIT
inlined it, so `cpu-trace … "under:Tf2DemoSalvage.Core.Scene.DemoHost.Checkpoint"` reported **0 samples** over a window
that held five 260 ms snapshots, and I briefly concluded the hitch was not the snapshot (B940, 2026-12-13). Filtering
on the caller (`DemoPlayback.Recorded`) found 407 samples.

**Why:** a sampled stack shows only real frames; an inlined method has none. An empty filter is an absence, and an
absence needs a control ([[instrument-bugs-outnumber-decoder-bugs]]).

**How to apply:** before believing "0 samples under X", run the same filter on a method that must be there (X's
caller, or X in an earlier trace where it was seen). Prefer filtering on a non-trivial caller of a one-liner. When the
question is "how long does X take", add a timed log line carried from X itself rather than inferring from samples.
