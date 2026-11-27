---
name: a-reentry-keeps-what-its-buffer-omits
description: A same-serial Enter in a delta packet keeps every property its baseline and wire omit; forget only for a new object, a full packet, or a buffer this reader lacks (B880 review 7, B895, B896).
metadata:
  type: project
---

`CL_CopyNewEntity` (installed engine.dll, PE stamp `0x6AC41507`, `FUN_180088f40`) keeps a same-serial client object and
`RecvTable_Decode` (`FUN_18018b740`) writes only the property indices its buffer names — no zeroing pass. Real class
baselines omit fields (94 of `z1800`'s 109: `m_flCycle`, `m_flAnimTime`, `m_PredictableID`), so those are KEPT on a
re-entry. `EntityState.Forget` runs only for a new object, a full packet's restatement (recreated, B877), and a re-entry
whose buffer this reader does not hold (`IEntityBaselines.HoldsTheBaselineOf`, B896).

**Why:** B245 concluded "an Enter forgets" from a bonesaw drawn ACTIVE across re-entries. The real cause was this reader
missing the bonesaw's `instancebaseline` entry (the engine errors fatally without one), so its re-entries decoded from a
wire-only slot. Where the buffer is held, no re-entry on three recordings omits `m_iState`, `m_nNewSequenceParity`,
`m_nSequence` or `m_ubInterpolationFrame`.

**How to apply:** before reading "absent after an Enter" as "default", ask whether the buffer was held; a new "an Enter
resets X" fix is the B245 wrong turn again. See [[instrument-bugs-outnumber-decoder-bugs]].
