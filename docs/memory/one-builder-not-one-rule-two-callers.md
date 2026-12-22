---
name: one-builder-not-one-rule-two-callers
description: Shared code called by two paths that each build the same state is still built twice; SOLID here means one builder runs.
metadata:
  type: feedback
---

Sharing a rule (one function, one feed class) between two paths that each RUN it is still two builds of the same state.
The owner flagged "one feed object both paths use" (2026-12-17, D293): *"anything we build should be built once, not in
multiple places, single responsibility"*, and *"that rule was already a thing, we have been building SOLID and MVP, its
inherent to the design."*

**Why:** two runs of one rule drift exactly as two copies do: different inputs, different timing, different threads.
The corpse's five review rounds came from two paths building one lifecycle.

**How to apply:** before proposing "path B calls the same code", ask whether path B should exist at all. Move the
consumers to the one builder and delete the second in the same change. Not a new rule: it is the standing SOLID/DRY
one ([[one-place-or-it-drifts]]).
