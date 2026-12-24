---
name: push-when-work-piles-up
description: Push a branch before a large amount of work sits on one machine — crash safety outranks "push sparingly"; commit a building, green state first, never one with a sabotage applied.
metadata:
  type: feedback
---

Owner, 2026-09-13, seeing ~10,000 unpushed lines on `fix/b369-ivp-narrow-phase`: *"make sure to push so we dont lose a
massive amount of work if the computer crashes or windows goes tits up."*

**Why:** the standing rule is push sparingly (a push costs CI). A multi-day port — B369 runs for days
— piles commits onto one disk, and a crash loses all of it — that costs more than any CI run.

**How to apply:** when a branch carries a large amount of unpushed/uncommitted work, commit a state
that builds and passes and push, without waiting for a logical unit to finish. **Never commit while a
sabotage run has its edits applied** — wait for it to restore first. Pushing a feature branch is not
merging: the gate still runs once before merge ([[gate-once-per-merge-not-per-commit]]).

**Said again 2026-12-23**, with 723 commits unpushed: *"im fine with pushing on branches too, we need the backup"* and
*"like pushing has never been stopped, not purposfully at least, releasing was"*. The lead had read D285's no-release
rule as no push. It stops tags and releases only: push gated main after its merge, and a working branch for backup,
unasked. The repo is public and only `main` and tags run CI, so scan for secrets first and make no tag.
