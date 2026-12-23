---
name: run-the-whole-object-in-the-shipped-dll
description: A port checked routine by routine can be wrong everywhere; put one whole real object in TF2's own DLL beside ours and compare each part.
metadata:
  type: feedback
---

Ragdoll joints were ported from the disassembly, tested routine by routine, and written up in finding 51 as read. A whole corpse
run in the shipped `vphysics.dll` beside ours (`vphysics-drop corpse`, B981) showed none of a heavy's 15 joints agreeing, and six
faults, five of which the finding said were read.

**Why:** each routine was right about what it was given. The faults were in what the callers hand it: units, the frame, a flag the
parser always sets, which class is built. A routine's own test supplies those, so it cannot see them.

**How to apply:** for any port of a closed DLL that can be called, build the comparison on one real object early, part by part,
before trusting a "read" claim. A cause found by reading is confirmed when the difference goes to zero, and not before. See
[[instrument-bugs-outnumber-decoder-bugs]], [[output-level-assertion-or-it-is-not-done]].
