---
name: an-early-gate-finds-what-filtered-tests-miss
description: "Run the whole gate once in the middle of a release day, and one build of the whole solution with analyzers before every merge; filtered tests and FAST builds hide both kinds of fault."
metadata:
  type: feedback
---

On 2026-12-30 a gate run hours before the release's last merge found three failures that every branch's own filtered tests had passed: two tests that list every member of a state type (a new field has to be named there), and one that holds every shader reads a texture through its own sampler. The same day three merges broke the whole build on S3358 and S4136, because trial builds leave the analyzers out.

**Why:** a filter picks the tests one thinks of; the lists of members and the shader checks are the ones nobody thinks of. Found in the last gate, each costs a whole gate again.

**How to apply:** one build of the whole solution WITH analyzers before each merge, tools included; one early gate as soon as most of a release is in. See [[gate-once-per-batch]], [[read-the-trx-total-not-the-console]].
