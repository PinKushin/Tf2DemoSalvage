---
name: read-the-engine-while-the-bisect-runs
description: A failing parity test — read the engine path for the symptom at once, beside any bisect; and ask whether the expectation predates a parity fix
metadata:
  type: feedback
---

When a parity test fails, read the engine for the symptom's mechanism immediately, in parallel with mechanical tools (bisect,
probes) — not after them. Then ask whether the test's expected value predates a later parity fix before blaming the code.

**Why:** B876, 2026-12-01: z1800 `KeptSimulationTimeCorpusTests` drew 660.031 for 660.256. The owner asked whether the test
was stale under the new behaviour, then: *"why dont you look at the engine now… maybe youll see the problem outright, while
the bisect is happenening"*. Reading `OnLatchInterpolatedVariables` (`ShouldInterpolate` decides listing) named the
mechanism before the bisect ended; an instrument in `AtTheLatch` then showed a PVS re-entry latched dormant — the engine's
answer (B5). The test was stale. Owner afterwards: *"See, I told you just looking at the engine would help you find it."*

**The trap:** a bisect names the commit that changed the value and treats the old expectation as truth. Here, disabling the
named commit's dormancy check turned the test green — "fixing" the regression that way would have reverted an engine-correct
parity fix. Owner: *"if you just left it to the bisect, you might have reverted an engine parity fix too"*. A bisect result
says WHERE the value changed, never WHICH side is right; only the engine says that.

**How to apply:** on any red parity test: (1) read the engine function that decides the observed value; (2) instrument the
deciding input on the real case; (3) bisect only to name the commit. A value that equals an endpoint (here the network
origin) usually means a list/flag decision, not arithmetic. Related: [[a-test-can-outlive-its-design]],
[[instrument-bugs-outnumber-decoder-bugs]], [[research-before-code]].
