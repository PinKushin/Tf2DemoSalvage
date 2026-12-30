---
name: old-demos-number-their-lists-otherwise
description: "Before July 2010 TF2 numbered buildings and weapons otherwise; converted 2008 demos already carry today's numbers under the old protocol, so check a fix on original AND converted copy"
metadata:
  node_type: memory
  type: project
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-30T08:55:14.450Z
---

TF2 inserted into the middle of its lists until July 2010, whatever the header comments say: buildings (B1299), weapons (B1300), conditions suspected (B1301).
A bare number from an entity, temp entity or event of such a demo names another thing than today.

**Why:** Protocol does not tell the order (15 on both sides of three changes); the schema's classes and properties do. Demos of 2008 that somebody
converted for today's TF2 (B1297) keep protocol 14 and the old classes but have today's numbers; `m_iObjectMode` in `DT_BaseObject` tells them. The first
B1300 fix passed its tests and three reviews and still numbered converted demos twice; listing the blasts of a real converted demo showed it.

**How to apply:** Convert in one place as the host reads, never at a reader. Read the old order in the old clients' own name lists (`F:/tf2-builds`), confirm it with a name and a
number that stand side by side on the wire (`weapon` and `weaponid` in `player_death`). Run original and converted copy of one demo and expect the same answer.
See [[era-axis-is-measured]], [[a-protocol-can-hide-two-builds]].
