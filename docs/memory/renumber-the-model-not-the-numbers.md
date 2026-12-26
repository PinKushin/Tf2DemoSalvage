---
name: renumber-the-model-not-the-numbers
description: "When a demo's indices mean another era's order, put the model's list in that order where it loads; translating each index at the draw misses every other reader (B380)."
metadata:
  type: project
---

B380: an old demo's sequence numbers name another order of the same animations. First built as a translation where the hands are
drawn, with green tests and a right picture. All three reviewers found the host and the prediction still reading the raw numbers.
The fix puts the model's sequence list in the demo's order once, at load, so every reader is right with no change.

**Why:** a number is read in many places and an index table in one.
**How to apply:** for any "this era numbers it differently", change the table the index goes into, never the index. Then count the
readers anyway. See [[one-builder-not-one-rule-two-callers]], [[a-check-is-a-test-or-it-is-not-in]].
