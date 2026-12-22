---
name: a-fifth-review-round-is-a-symptom
description: More than 3-4 review rounds before clean means the work arriving at review is wrong; stop at round 5 and name the cause (D269)
metadata:
  type: feedback
---

More than three or four review rounds before the seats come back clean means something is going wrong upstream of
review. Some bugs legitimately take longer; it must not be the usual case (owner, 2026-11-30, after B876 reached round 7).

**Why:** on B876 the rounds kept finding the same class: a timeline re-expression of an engine rule that held on the path
the finding named and not on a sibling path or a seek clock; and the lead removing code because no test reddened when no
test could reach its case (`newClock` resync, `Builder.HistoryCut`), plus fix rounds that added new defects.

**It happened again on B903 (rounds 7-12, 2026-12-04)** — owner: *"just try to catch that sooner next time please. we
were doing good, then this"*. Each round found one more weapon a glow reads that no pass posed (holstered, stunned,
followed, monitor list), because the case set was grown a round at a time instead of enumerated from the engine first;
round 11 then added a wrong engine reading of its own. The enumeration brief (round 11) is what shrank the findings — it
belonged in round 1.

**And on B891 (rounds 9-11, 2026-12-06)**: three rounds each read one more relink path for a move child
(`PostDataUpdate`, SourceTV's per-frame fixup, then the packet read's `OnDataUnchangedInPVS`). The list that ended it
was every caller of the state primitive (`HierarchySetParent`, `UnlinkFromHierarchy`) in the SDK plus the engine; a
virtual with no SDK caller is an engine entry point (`docs/findings/104-when-the-engine-judges-visibility.md`).

**And on B862 (18 rounds, 2026-12-16)**: rounds 1-13 each found one more piece of client state the rebuilt
`ClientEntityList` lost; the engine keeps it in globals a second `dem_datatables` does not touch. The method change
came at round 14, not 5: a reflection test sorting every field of the list into carried or rebuilt
(`ClientEntityListClientStateConformanceTests`). Rounds 15-18 were wording: each fix round's comments listed some
members of that set, and the next round found the list incomplete.

**How to apply:**
- When the findings are "one more member of a set", stop and write the test that enumerates the whole set (reflection
  over the fields, every caller), then fix against it.
- In a comment or doc, point to the test that holds a set; never list its members.
- For a rule about engine STATE (a link, a flag, a list membership), list every caller of every function that sets or
  clears it, SDK and engine, before the first design.
- For any "which X does the engine still touch" fix, enumerate every engine path that reaches X BEFORE the first commit,
  and put that table in the round-1 brief, not round 11's.
- Before writing a round-5 brief, write down why rounds 1-4 did not come back clean and change the method, not just the fix.
- Test a re-expressed engine rule on every path at once (playback, reload seek, forward skip, rewind, window, seek clock)
  when it is written: [[an-above-valve-rule-holds-on-every-path]].
- Never remove code as redundant until a test that reaches its case reddens without it.
- Related: [[three-reviews-every-merge]], [[review-before-gate]].
