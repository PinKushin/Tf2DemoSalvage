---
name: never-release-a-worse-product
description: "D285: no release that touches playback until D283 is finished; fixes to code that stays may release, fixes to code D283 removes may not; a known regression blocks the tag. 'We haven't had a release in a while' is an observation, not a release order."
metadata:
  type: feedback
---

Owner, 2026-12-09: *"you need to finish and fix all that to parity with what we got, before any sort of release, we
do not release a worse product, i wasnt trying to rush a release earlier, i was making a observation, and trying to
make you work faster and longer"*.

Then: *"i mean if there a real fixes to code that in already used and will be used, fine you can merge and release
them, but do not let this refactor out of its cage till its done"*.

Then, narrowing it: *"i also dont think releaseing bug fixes for code we are pulling out is good time management. and
i want this refactor done since its huge, and a major problem"*.

**Why:** the lead read *"we havent had a release in a while"* as an order, wrote and merged beta.72's notes with D283
half done (new player drawing doors only, doors off the timeline by up to 332 units, untraced) and CI timing out.

**How to apply:**
- The next release that touches playback is D283 finished. Do not build a cage for a part-way player; finish it.
- A fix to code that stays may release meanwhile. A fix to code D283 removes (the timeline and its samplers) does not
  get released or polished; it goes away with step 6.
- Before tagging, ask: does a release build reach anything part-way, and is anything worse than the last release?
  Either one blocks it. A regression is fixed, never shipped as a known gap.
- An owner remark about release cadence means work faster and longer, not cut a release.
- beta.72's notes and version bump sit untagged on main (`b37add1ed`); rewrite the block when step 6 is done.

Related: [[the-lead-publishes-releases]], [[owner-narration-is-not-an-instruction]], [[playback-at-100-before-anything-else]].
