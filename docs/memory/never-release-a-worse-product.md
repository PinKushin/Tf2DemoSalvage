---
name: never-release-a-worse-product
description: "D285: a part-way rebuild stays caged (no release build reaches it); fixes to code users run may release; a known regression blocks the tag. 'We haven't had a release in a while' is an observation, not a release order."
metadata:
  type: feedback
---

Owner, 2026-12-09: *"you need to finish and fix all that to parity with what we got, before any sort of release, we
do not release a worse product, i wasnt trying to rush a release earlier, i was making a observation, and trying to
make you work faster and longer"*.

Then: *"i mean if there a real fixes to code that in already used and will be used, fine you can merge and release
them, but do not let this refactor out of its cage till its done"*.

**Why:** the lead read *"we havent had a release in a while"* as an order, wrote and merged beta.72's notes with D283
half done (new player drawing doors only, doors off the timeline by up to 332 units, untraced) and CI timing out.

**How to apply:**
- A part-way rebuild is caged: no release build reaches it. Fixes to code users already run may release meanwhile.
- Before tagging, ask: does a release build reach anything part-way, and is anything worse than the last release?
  Either one blocks it.
- A regression is fixed, never shipped as a known gap.
- An owner remark about release cadence means work faster and longer, not cut a release.
- beta.72's notes and version bump sit untagged on main (`b37add1ed`); keep the block current as D283 lands.

Related: [[the-lead-publishes-releases]], [[owner-narration-is-not-an-instruction]], [[playback-at-100-before-anything-else]].
