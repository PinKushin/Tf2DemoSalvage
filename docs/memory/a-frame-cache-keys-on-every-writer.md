---
name: a-frame-cache-keys-on-every-writer
description: A value kept for a host frame goes stale when something writes the entities after the frame (the viewer's pause hold); check it against a cache-free copy and a screenshot, and count misses by reason.
metadata:
  type: feedback
---

Three lessons from the D283 frame caches (2026-12-21, `ba856cb63`, `d17fac1b3`):

1. **"Nothing moves the entities between two frames" was false.** `ClientEntityList.HoldPaused` moves every interpolated
   entity to its last received origin AFTER the frame has run, and `ReleasePaused` puts it back. The players kept for the
   frame missed it, and a paused seek landing drew the camera half a degree off. Before keeping anything per frame, list
   every writer of what it reads, the ones outside `RunFrame` included.

2. **The oracle is a copy with no memory.** `StateCopy.NotCopied` caches start empty in `host.Checkpoint()`, so comparing
   the live host's players and props with the copy's, frame by frame on a real demo, checks every cache at once
   (`CorpusDrawnFrameTests`). It cannot see a writer that runs outside the frame, as the pause hold did: that one was caught
   by a screenshot compared with the build before the cache, byte for byte.

3. **Count a cache's misses by reason before believing it works.** The first prop cache excluded beams, and a match has
   about 280: 509,574 misses in 520,000 asks, and no speed gained. Downstream caches here (`DrawTally`) key on the
   `SceneProp` OBJECT, so an unchanged prop must be handed back as the same object.

4. **A change key keeps each thing apart; a sum does not.** The decal mesh asked whether any door moved by summing their
   origins, and a pair of doors sliding apart sums to the same, so their decals stayed behind (B964, 2026-12-23). Hash each
   `(entity, value)`.

Related: [[count-the-changes-before-caching-on-unchanged]], [[a-paused-frame-is-frozen]], [[a-lazy-cache-makes-reading-a-write]].
