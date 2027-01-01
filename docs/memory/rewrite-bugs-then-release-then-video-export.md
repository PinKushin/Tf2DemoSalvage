---
name: rewrite-bugs-then-release-then-video-export
description: "D297, 2026-12-24: order of work = what the rewrite made worse than beta.71 + the scrub, release, raw video export, then bugs with a release at least weekly, at most daily"
metadata:
  node_type: memory
  type: project
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-24T18:38:42.862Z
---

Order (D297, owner 2026-12-24): 1. regressions of the rewrite against beta.71, and scrubbing. 2. Release. 3. Raw video export for
video editors (frag videos). 4. Bugs, release at least once a week, never more than one a day.

**Why:** owner: *"lets focus on any new from the rewrite bugs and making sure the scrub works, then we can do a release"*; *"at least
weekly not a hard cap on cadence, but i dont want more than like 1 a day either"*; export *"needs done like as the next thing"*.

**How to apply:** an old gap found on the way is filed, not worked, until the release is out. A new finding: ask first whether
beta.71 has it. B1008 (hats thrown off a corpse) parked on `fix/b1008-dropped-hats`. Bar for the tag: [[never-release-a-worse-product]].

**A release is not rushed** (owner 2026-12-27: *"releases dont need to be rushed if we can quickly put more in them"*): fixes that are nearly done go into
the one being made; what needs long work waits for the next.

**One a day gathers, never holds** (owner 2026-12-31: *"dont hold a release like that, just release fucking 80 if its ready"*; *"it means put everything in a days work in one release"*):
ready = released; the day's release carries all that is ready when it is made. Never wait for a date or midnight.

**State 2026-12-25:** 1 and 2 done; export (D300 step 1) on main `0399c7594`. **Answer key for D300 step 2** (find the moments): about 35
lcor demos carry a person's own tick and find in the file name (`11500_vocey_sollyAirshot_process`, `27000_Morni_doubleair`,
`6000+89000_vocey_4k+doubleAirpipe_snakewater`). A finder is right when it lists those.
