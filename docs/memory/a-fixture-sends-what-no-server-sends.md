---
name: a-fixture-sends-what-no-server-sends
description: "Hand-built demo data that spells out its zeros, or uses one era's field name, passes while every real demo fails; build a fixture as the writer writes it."
metadata:
  type: feedback
---

For four months most shots and, in recent demos, every reload of other players moved no one's body (B1377), with green tests all along. Each test built the event with `m_iEvent` 0 written out and the player as `m_iPlayerIndex`. A real server writes a temp entity against zero, so 0 is never there, and a recent one (the SDK of 2025-11) names the player by `m_hPlayer`.

**Why:** the reader had "absent = no event", a rule no fixture could break because no fixture left anything out. `z1800.dem`, the one real demo it was measured on, is one era, and the count "every one of 40,288 events names the player this way" says nothing of the events that were dropped.

**How to apply:**
- A fixture for anything delta-encoded leaves out what equals its baseline. Absent is the baseline's value, never "unknown", unless the schema lacks the field.
- Where two names of a field exist, one function reads both, and everyone asks it ([[one-place-or-it-drifts]]).
- Count what was refused as well as what was taken, in a demo of each era.
- The same shape twice on that evening: all frames of an animated texture had frame zero's small mips (B1376), under a comment that said only frame zero is ever read; true when written. A comment that gives a reason for leaving a term out is a thing to check when the caller changes.

See [[fixtures-are-the-weak-point]], [[compare-the-whole-frame-not-the-new-part]].
