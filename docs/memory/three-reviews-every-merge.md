---
name: three-reviews-every-merge
description: Every merge gets independent reviews on models other than the lead's (Opus lead - Sonnet, Gemini 4 Hydrogen, Fable, plus GLM), same brief, no shared findings, in parallel; then the lead's integration review; every fix is re-reviewed the same way, including "did the fix add anything" (D263).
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
- An independent review on every seat, each a distinct model, none the lead's. Opus lead: Sonnet (`delegate_task`,
  provider `claudeAgent`, model `claude-sonnet-5-5`, `role: "review"`; since 2026-12-08: the Agent tool's hooks refuse a
  `bounded-task` without worktree isolation and cap its effort at low, and the structure hook cannot see one), Gemini (`delegate_task`, provider `antigravity`, model `gemini-4-hydrogen`, thought_level medium —
  owner 2026-11-27: *"reviews always medium or low too"*; else Mistral Vibe — owner 2026-11-20: *"codex doesnt work
  well, use gemeni over it"*; *"mistral above codex, since codex found a bunch of fake shit"*; Codex not used for
  reviews; OpenCode dropped 2026-11-27, [[free-model-extra-review-seat]]), Fable (`delegate_task`, provider
  `claudeAgent`, model `claude-fable-5-2`; the Agent tool's hook refuses Fable). Fable lead: Opus replaces Fable.
  Check the lead's model first.
- **Grok holds the Sonnet seat while its quota lasts** (owner, 2026-12-01: *"we have grok now too, till it runs out,
  so change sonnet for grok, till it runs out i think"*). Run it headless per [[grok-reviews-and-docs]], diff and
  quotes inline. When Grok reports its quota spent, Sonnet takes the seat back. **Spent 2026-12-02** (B876 review 14:
  `402 Payment Required: Grok Build usage balance exhausted`); Sonnet holds the seat again until the owner says otherwise.
- Same brief to every seat, no other reviewer's findings, all started together.
- Then the lead: integration pass - merge the overlap (a finding reached by two or three alone is confirmed), settle
  conflicts, check each fix did exactly its finding and nothing more.
- Fixes for findings: every seat again on the fix diff, asked whether the fix added anything (behaviour, scope, a new
  defect). Repeat until a round finds nothing new; then gate, merge.

**Drift caught 2026-12-05.** B919, B909 and B905 merged with the lead's `/code-review` plus ONE
`caveman:cavecrew-reviewer` each — one outside seat instead of three, and cavecrew has no seat (owner, 2026-11-27:
*"cavecrew doesnt have a seat, its a waste i think"*). Owner, asked whether that was a newer decision: *"you drifted"*.
Seats today: Sonnet, Fable (`delegate_task`), Gemini 4 Hydrogen (D263's three), plus GLM, the free seat of
[[free-model-extra-review-seat]] — every merge and every fix round, whatever the diff's size; "small diff, one
reviewer" was never a rule. The three under-reviewed merges got all four seats after the fact (2026-12-05); their fixes
are `fix/b909-retro-review`.

**Hooks since 2026-12-05.** Cause found: `warn-unreviewed-merge.ps1`'s refusal still said "plus one
`caveman:cavecrew-reviewer`", the pre-D263 rule; it now names the four seats. `block-expensive-subagents.ps1` refuses
`caveman:cavecrew-reviewer` outright. Owner, asked: *"yes kinda, but i want caveman and ponytail to be used on every
reviews"* — every seat's prompt starts with the MODE line (`require-subagent-terse-mode.ps1`). The lead's own
`/code-review high` still runs on every merge (owner: *"your suppose to be using the code review tool for your own
independent reviews too, but with so many other reviews its less a problem"*); the MODE line is not forced on it.

**Structure check, since 2026-12-08 (D283).** Every review brief carries the STRUCTURE CHECK paragraph:
`build/structure-check.ps1` hits judged, engine function named per changed state, "every X goes through Y" claims
counted. The project hook `tf2-review-checks-structure.ps1` refuses a brief without it and reminds `/code-review`.
It sees a review only by a structural signal, never by words: `delegate_task` `role: "review"` (launch every seat
so), an Agent type ending -reviewer/-auditor (`instrument-auditor`), a `credits-queue/prompts/*review*.md` directly in
that folder, or `gemini_review` (its `instructions`). Anything else, and CLI seats (Grok,
Mistral Vibe), pass unchecked: paste the paragraph by hand there.

Related: [[review-before-gate]], [[review-for-recall]], [[grok-reviews-and-docs]], [[never-use-fable]], [[read-the-diff-before-merging-agent-work]].
