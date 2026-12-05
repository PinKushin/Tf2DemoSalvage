---
name: an-above-valve-rule-holds-on-every-path
description: "An above-Valve choice must apply on playback, a reload seek, a forward skip and a rewind at once — seek to T must draw what playing to T draws"
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-11-30T13:06:19.461Z
---

An above-Valve behaviour (D268: feet start under the eyes) is applied on EVERY path in the same change — normal playback,
a reload seek's replay, a forward skip, a rewind — with a test that a seek to T equals a playthrough to T.

**Why:** owner, 2026-11-30, as D268 was applied: *"i think above valve at least, if you dont do shit right, right now,
you are going to fuck up seeking"*. A rule applied to playback alone makes a seek draw something a playthrough never does.

**How to apply:** when recording an above-Valve choice, list every path that builds the state (seek replay, skip frames,
checkpoint windows) in the brief, and require the seek-equals-playthrough test before anything else. See [[a-whole-timeline-can-leak-the-future]].
