---
name: never-release-a-worse-product
description: "D285: no release of any kind until D283 is done (main carries the part-way player, no cage); fixes to code that stays merge and ship with it; a known regression blocks the tag. 'We haven't had a release in a while' is an observation, not a release order."
metadata:
  type: feedback
---

Owner, 2026-12-09: *"you need to finish and fix all that to parity with what we got, before any sort of release, we
do not release a worse product, i wasnt trying to rush a release earlier, i was making a observation, and trying to
make you work faster and longer"*.

Then: *"i mean if there a real fixes to code that in already used and will be used, fine you can merge and release
them, but do not let this refactor out of its cage till its done"*.

Then, narrowing it: *"i also dont think releaseing bug fixes for code we are pulling out is good time management. and
i want this refactor done since its huge, and a major problem…"*.

**Why:** the lead read *"we havent had a release in a while"* as an order, wrote and merged beta.72's notes with D283
half done (new player drawing doors only, doors off the timeline by up to 332 units, untraced) and CI timing out.

**How to apply:**
- No release of any kind until D283 is done: main carries step 5, so every tag reaches the part-way player, and no
  cage is built (work on replaced code). Fixes to code that stays merge and ship with D283.
- A fix to code D283 removes (timeline core, samplers, checkpoint trim carries) is not released; it goes with step 6.
- Before tagging, ask: does a release build reach anything part-way, and is anything worse than the last release?
  Either one blocks it. A regression is fixed, never shipped as a known gap.
- **Frame time is the exception (D298, 2026-12-24):** *"i wont block on a small fps drop"*. Its target is TF2, not the last
  beta: *"it is parity with tf2, not with the old beta"*. Keep trimming, state the cost in the notes, tag anyway.
- An owner remark about release cadence means work faster and longer, not cut a release.
- beta.72's notes and version bump sit untagged on main (`b37add1ed`); rewrite the block when D283 is done.

Related: [[the-lead-publishes-releases]], [[owner-narration-is-not-an-instruction]], [[playback-at-100-before-anything-else]].
