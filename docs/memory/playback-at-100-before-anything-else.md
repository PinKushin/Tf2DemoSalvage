---
name: playback-at-100-before-anything-else
description: "D277: playback must match TF2 completely before the Dear ImGui frontend or any other new direction; the visible-gap audit and open parity entries come first."
metadata:
  type: feedback
---

Owner, 2026-12-02: *"if we have basically everything we need to properly and 100% match tf2 in playback, then we can go to
adding the dear imgui frontend soon. but i want playback at 100% before we move to anything else really"*.

**Why:** the owner's priority; no further reasoning given (D277).

**How to apply:**
- The Dear ImGui frontend, roadmap features (free-cam player tags, compressed demos, fastdl maps) and anything else new wait
  until playback is at 100%.
- "100%" is decided by evidence, not by a feeling: the visible-gap audit (`F:\credits-queue\prompts\visible-gap-audit.md`)
  ranked and closed, RISKS' open playback divergences closed, captures compared with TF2's.
- When asked "are we there", answer with that evidence and the open list, never "basically".
- Bugs and parity, then measured fps/memory, still order the work inside playback ([[how-to-prioritize-the-work]]).
