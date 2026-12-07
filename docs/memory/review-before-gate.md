---
name: review-before-gate
description: Order is review, fix, then ONE gate — never start the gate alongside or before the review
metadata:
  type: feedback
---

The order of a change's last steps is: unit tests green, **review, apply the review's fixes, then run the gate once**, then commit
and push. Never start the gate in parallel with the review or before it.

**Why:** owner, 2026-11-06, after the gate was started beside a review for the third time and then had to be re-run on the
review's fixes: *"wait to run the gate until after you get the review, jesus christ"*. A gate started before the review is almost
always wasted (the review finds something, the code changes, the gate must run again), it costs ~15 minutes of desktop lock,
and editing source while it runs invalidates it anyway (twice this session).

**How to apply:** while writing, only filtered tests (a new test red, then green) and a build. Then the four review seats
and the lead's `/code-review high`; fix and re-review until clean; `echo review-done <sha>`; only then whole test projects
and gate phases 1 and 2. No source edits while the gate runs.

**Tightened 2026-12-05.** Owner: *"btw running the test suite comes after the reviews"*, after the lead ran Presentation
and Rendering between review rounds and asked implementers for suite counts before review. Whole projects between rounds
(once allowed by [[gate-once-per-batch]]) are now out too. Held by `~/.claude/hooks/tests-after-review.ps1`: refuses
`dotnet test` without `--filter`, and `build/gate.sh`, on a Tf2DemoSalvage branch whose head is not marked reviewed.
Owner, confirming it the same day: *"you were correct about the testing, good job. I wanted you to stop doing it so
much, there is no point in running the tests 20 times, then testing them right before the merge"*. So the rule is
about how often, not whether: the suites still run once, before the merge.
Related:
[[gate-once-per-merge-not-per-commit]], [[gate-once-per-batch]].
