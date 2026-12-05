---
name: ui-tests-share-the-main-viewer
description: "A UI test launches its own viewer only when it needs isolation (it plays the demo, changes launch-only state); otherwise it runs on the shared ViewerSession window."
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-05T02:40:13.899Z
---

Owner, 2026-12-04, after the UI suite took 20 min (z1800 loads 121-147 s per launch, ~6 launches): *"the tests that are loading a demo probably need to run the demo and thats why they are loading a new viewer, if they do not need isolation they really should be done on the main viewer window"*.

**Why:** each private launch pays the full demo + map load; the shared session pays it once.

**How to apply:** for every UI test that calls `ViewerApplication.Launch` or starts `ViewerApplication.ExecutablePath`, name what it needs isolation for (plays and moves off `ViewerSession.OpeningTick`, a launch-only flag, a different demo, a process exit it asserts). No reason, then move it onto `ViewerSession`. Also: making the load itself faster helps the owner too; see [[a-win-above-0-01-ms-counts-the-target-is-1000-fps]]. Cases needing the same launch share one (HudGoldenImageUiTests: one capture per tick). Full rule: D281.
