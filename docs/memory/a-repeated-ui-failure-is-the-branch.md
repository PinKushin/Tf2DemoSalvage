---
name: a-repeated-ui-failure-is-the-branch
description: "A UI test that cannot flake (map fetch) gets no rerun: check the servers, then the wording; a repeated failure is the branch until its test is read (owner, B873, 2026-11-29)."
metadata:
  type: feedback
---

B873's gate phase 2 failed three UI tests, the same three twice. The lead first read them as flakes, the owner or the
fast-DL servers, leaning on [[local-ui-flakes-are-the-owner]]. Owner: *"check the servers, thats likely the case but it
might not be"*. The server was up. Each test predated a behaviour B873 itself changed in review 2 or 11 (the decode
waits for the map; read loops count commands; the overlay says "Fetching the map"). Eighteen review rounds ran without
phase 2, so no one met them until the gate.

**Why:** the flake rule covers ONE failure that clears on the next run. A failure that repeats, or a timeout, is
deterministic; blaming the desktop or the network skips the one read that finds it.

Owner, 2026-11-29, after: *"if it's a map fetch issue, even, that's not a test that can flake really. So first and
foremost, check the servers and then check the wording. Don't just rerun a failing UI test on something that can't be
flake."*

**How to apply:**
- First ask whether the test CAN flake: only one that depends on the owner's desktop or hand can. A map-fetch test
  cannot. One that cannot flake gets NO rerun.
- A map-fetch failure: check the servers first (`curl` the mirror's `maps/<map>.bsp`), then the wording — the test's
  expected text and order against what the branch now shows or waits on (`git log -S`).
- Any other UI failure that repeats: read the test and `git log -S` the string or behaviour it waits on, before any
  outside cause.
- A change to what the presenter shows or waits on (stages, load order, skip batching): run the UI tests that read it
  in the same round, under the lock, by filter.
- A timeout that repeats can be a real stall a person would feel. beta.75: full screen while paused took 3.5 to 5.4 s
  (B1060) and a file dialog 69 s, both first read as flakes. Time the step in the log before touching the test.
