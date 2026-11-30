---
name: a-fifth-review-round-is-a-symptom
description: More than 3-4 review rounds before clean means the work arriving at review is wrong; stop at round 5 and name the cause (D269)
metadata:
  type: feedback
---

More than three or four review rounds before the seats come back clean means something is going wrong upstream of
review. Some bugs legitimately take longer; it must not be the usual case (owner, 2026-11-30, after B876 reached round 7).

**Why:** on B876 the rounds kept finding the same class: a timeline re-expression of an engine rule that held on the path
the finding named and not on a sibling path or a seek clock; and the lead removing code because no test reddened when no
test could reach its case (`newClock` resync, `Builder.HistoryCut`), plus fix rounds that added new defects.

**How to apply:**
- Before writing a round-5 brief, write down why rounds 1-4 did not come back clean and change the method, not just the fix.
- Test a re-expressed engine rule on every path at once (playback, reload seek, forward skip, rewind, window, seek clock)
  when it is written: [[an-above-valve-rule-holds-on-every-path]].
- Never remove code as redundant until a test that reaches its case reddens without it.
- Related: [[three-reviews-every-merge]], [[review-before-gate]].
