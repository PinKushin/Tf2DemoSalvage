---
name: a-timeline-workaround-is-deleted-not-ported
description: "D283/D295: machinery the timeline needed only because it is built ahead of time (vision replay, per-read input records) is deleted when the host takes the state, never moved onto the host."
metadata:
  type: feedback
---

On 2026-12-18 the owner asked whether the group G work was the right refactoring. The lead said it was: state is moving
to where TF2's client keeps it (the stun on the player, the deploy time on the weapon, `m_Providers` on each player, the
item on every econ entity). The lead also named the one way it would go wrong: carrying the timeline's workarounds onto
the host. The owner: "ok good, lets go and make note of that stuff so you don't forget it". Recorded in D295's addendum.

**Why:** much of the timeline's code exists only because it is built before playback and cannot know the watcher's
frames. That covers `ConVarPlayback`, `VisionRenders`, `LocalVisionHistory`'s per-render replay and the per-read input
record (B882). The host runs one frame per render, as the engine's client does, so it computes the same answers
directly. Porting the replay would keep the timeline's shape under a new owner, which is exactly what D283 removes.

**How to apply:**
- When moving a piece of state to the host, ask: does the host now hold it where the engine's client holds it, and did
  the timeline's copy of it go? A host-side copy of a timeline workaround is the wrong turn.
- The next step is vision flags and weapon models. The host's flags are its `VisionStep`'s at its own frame. A weapon's
  model is translated at its own update with that frame's flags and `tf_spectate_pyrovision` (`UpdateModelIndex`).
  The replay classes go with their last reader.
- Running both systems is interim only. Delete each timeline builder as soon as its readers read the host; group G
  merges whole (D261).

Related: [[the-valve-design-is-the-point]], [[one-builder-not-one-rule-two-callers]], [[the-timeline-is-coming-out]].
