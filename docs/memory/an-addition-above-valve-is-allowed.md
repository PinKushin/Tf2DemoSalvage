---
name: an-addition-above-valve-is-allowed
description: A feature added on top of engine behaviour is OK; dropping or changing what Valve does is not
metadata:
  node_type: memory
  type: feedback
  originSessionId: 124d1a9c-39d8-407f-871a-adb7c8b92a98
  modified: 2026-10-14T20:51:45.012Z
---

Parity rule refined: everything the engine does must be done as it does. An ADDITION beyond it (e.g. D217's team/class backfill table, filling ticks before the demo states them) is allowed when the owner wants it.

**Why:** owner, 2026-10-14, on keeping Backfill under checkpoints: "i dont really mind a divergence if its a added feature, we cant drop anything valve does, adding to it to be better is OK, but can come with own problems down the road,, because theres probably a reason valve doesnt do it".

**How to apply:** never remove or alter engine behaviour to make an addition fit. Record each addition as one (DECISIONS, owner's words) with the open question of why Valve does not do it. Prefer off-switchable. An addition that conflicts with engine behaviour is a divergence and the engine wins.

**Build an addition as ONE step on top of the ported engine structure, never as a parallel structure** (D287, owner 2026-12-12: *"make sure this extra isnt going to cost us downt he line, like the timeline stuff did"*). The timeline was an above-Valve convenience that grew into a second model of the game, and D283 is the cost of removing it. Worked example: worn-item preload = port the engine's dynamic-model loader whole, then add one look-ahead that references and holds every `DynamicModels` name at level load. Removing the extra = removing that step. Check that an addition reads no structure that is being removed (the old preload read the timeline). Related: [[valve-parity-is-the-first-principle]], [[rewind-is-ours-parity-first]].
