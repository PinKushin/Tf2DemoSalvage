---
name: a-state-machine-is-ported-as-a-state-machine
description: "When the engine keeps state stepped per frame, port the stepper and get random access from checkpoints + replay; never answer as a function of the tick (B928)"
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-08T13:46:49.258Z
---

When the engine's behaviour is a state machine stepped once a frame (interpolation: arms, settles, the list, prunes,
back-step re-arms, pauses), port it AS a state machine and get seek/scrub/rewind from checkpoints of its state plus a
replay forward. Never compute its answer as a pure function of the tick.

**Why:** the interpolation sampler was built as a function of the tick for instant random access. Every parity bug that
followed (B860 to B927) was the engine's per-frame state leaking through, and each was patched with another rule that
reconstructed that state analytically: about 3,000 lines, all assuming one frame per whole tick. B928 (frames between
ticks change later frames, so the drawn value depends on the frame rate) broke that premise and forced a rewrite. B920's
seventeen review rounds were the warning sign and were read as ordinary bugs. The owner, 2026-12-08, on seeing the
size: "we fucked something up from the start didnt we?" Yes.

**How to apply:** before designing any port, ask whether the engine holds state across frames. If it does, the
design is a stepper plus snapshots; the engine's state is usually small (a pruned list), so snapshots are cheap. A
string of review rounds each adding a rule that "works out what the engine would hold" is the tell that the shape is
wrong ([[a-fifth-review-round-is-a-symptom]]).
