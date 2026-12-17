---
name: a-status-question-does-not-stop-the-work
description: Owner asking "how's X coming" mid-work wants a short update AND the work to continue in the same turn; never end the turn on the update.
metadata:
  type: feedback
---

Owner, 2026-12-16, after a status answer ended the turn: "keep going i wanted an update not for you to stop".

**Why:** the update is a side question. The standing instruction ("keep going") still holds, so ending the turn on it
costs a round trip.

**How to apply:** answer a mid-work status question briefly with `send_to_user` (or a short text), then carry on with
the next tool call in the same turn. End the turn only when the work is done or blocked on the owner. Related:
[[no-interim-status-replies]].
