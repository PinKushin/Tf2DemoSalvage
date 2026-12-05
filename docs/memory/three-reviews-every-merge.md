---
name: three-reviews-every-merge
description: Every merge gets three independent reviews on three models other than the lead's (Opus lead - Sonnet, Grok, Fable), same brief, no shared findings, in parallel; then the lead's integration review; every fix is re-reviewed the same way, including "did the fix add anything" (D263).
metadata:
  type: feedback
---

Owner, 2026-11-19, after Grok and Fable each found what a Sonnet review of B69 missed (3 and 6 findings, no overlap):
*"do those 3 reviews every time then, and make sure to run reviews on the fixes and make sure nothing has been added"*;
then *"or should we keep yours seperate so 4 reviews lol"*, confirming four; then *"its moreso we need models other than
the one you are owrking, say i use fable here, then the reviews would not use fable"*; then *"You probably shouldn't
tell any reviews what other reviews found though"* (reversing: earlier reviewers' findings were being passed on).

**Why:** three readers found disjoint sets on one diff. Diversity is the point: a reviewer on the lead's own model
shares its blind spots, and one told another's findings is anchored by them. The lead briefed the work, so it is not
one of the three.

**How to apply (D263):**
- Three independent reviews on three distinct models, none the lead's. Opus lead: Sonnet `bounded-task` (Agent tool),
  Gemini (`delegate_task`, provider `antigravity`, model `gemini-4-hydrogen`, thought_level medium; else OpenCode free model
  (`deepseek-v4.1-flash-free` first; OpenCode Gemini is not free, never use it), else Mistral Vibe — owner 2026-11-20: *"codex doesnt work well, use gemeni over it"*; *"mistral above
  codex, since codex found a bunch of fake shit"*; Codex not used for reviews; an OpenCode
  reviewer must be FREE, owner: *"the models have to be free"*), Fable (`delegate_task`, provider `claudeAgent`, model `claude-fable-5-2`; the Agent tool's hook refuses
  Fable). Fable lead: Opus replaces Fable. Check the lead's model first.
- **Grok holds the Sonnet seat while its quota lasts** (owner, 2026-12-01: *"we have grok now too, till it runs out,
  so change sonnet for grok, till it runs out i think"*). Run it headless per [[grok-reviews-and-docs]], diff and
  quotes inline. When Grok reports its quota spent, Sonnet takes the seat back. **Spent 2026-12-02** (B876 review 14:
  `402 Payment Required: Grok Build usage balance exhausted`); Sonnet holds the seat again until the owner says otherwise.
- Same brief to all three, no other reviewer's findings, all started together.
- Then the lead: integration pass - merge the overlap (a finding reached by two or three alone is confirmed), settle
  conflicts, check each fix did exactly its finding and nothing more.
- Fixes for findings: all four again on the fix diff, asked whether the fix added anything (behaviour, scope, a new
  defect). Repeat until a round finds nothing new; then gate, merge.

**Drift caught 2026-12-05.** B919, B909 and B905 merged with the lead's `/code-review` plus ONE
`caveman:cavecrew-reviewer` each — one outside seat instead of three, and cavecrew has no seat (owner, 2026-11-27:
*"cavecrew doesnt have a seat, its a waste i think"*). Owner, asked whether that was a newer decision: *"you drifted"*.
Seats today: Sonnet, Fable (`delegate_task`), Gemini 4 Hydrogen, GLM (D263's three plus the free seats of
[[free-model-extra-review-seat]]), every merge and every fix round,
whatever the diff's size; "small diff, one reviewer" was never a rule. The three under-reviewed merges got all four
seats after the fact (2026-12-05); their fixes are `fix/b909-retro-review`.

Related: [[review-before-gate]], [[review-for-recall]], [[grok-reviews-and-docs]], [[never-use-fable]], [[read-the-diff-before-merging-agent-work]].
