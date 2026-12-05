---
name: merge-gated-parts-as-they-land
description: A bug branch merges each finished, gated part to main as it lands; never hold days of gated work on one branch, and rule review findings outside a feature's scope out instead of briefing fixes (D278).
metadata:
  type: feedback
---

Owner, 2026-12-03, after B876 ran seven days and 313 commits on `fix/b876-d270` and its HUD seek reached fix round 26:
*"that real work should have been folded into main before/already, my god. horrible git commit discipline from you lately."*
And on the HUD rounds: *"the hud only really gives a fuck about the last 5-10 seconds anyway"*.

**Why:** gated world-side work sat off main while later rounds chased HUD state older than the pre-roll's fade window, so
the only clean way out was a branch reset (D278), and the good work was at risk with the bad.

**How to apply:**
- When a part of a bug is finished and gated, merge it to main then; D258/D261 do not mean holding a large bug's finished
  parts until every part is done.
- Before briefing a fix for a review finding, ask whether it is inside the feature's stated scope. A seek's HUD rebuilds
  its fade window (`WindowSettings.HudSeconds`) only; older HUD state is out of scope and is not briefed (D278).
- At round 5 (D269) the question is not only "what method failed" but "is this class of finding in scope at all".

Related: [[a-fifth-review-round-is-a-symptom]], [[a-bug-branch-merges-when-the-bug-is-done]], [[a-filed-part-is-not-split-off-to-merge]], [[three-reviews-every-merge]].
