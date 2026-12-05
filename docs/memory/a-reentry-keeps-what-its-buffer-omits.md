---
name: a-reentry-keeps-what-its-buffer-omits
description: A same-serial Enter in a delta packet keeps every property its baseline and wire omit; forget only for a new object or a full packet's restatement; a full packet's omission is a destroy (B880 reviews 7-9, B895; B896 closed).
metadata:
  type: project
---

`CL_CopyNewEntity` (installed engine.dll, PE stamp `0x6AC41507`, `FUN_180088f40`) keeps a same-serial client object and
`RecvTable_Decode` (`FUN_18018b740`) writes only the property indices its buffer names — no zeroing pass. Real class
baselines omit fields (94 of `z1800`'s 109: `m_flCycle`, `m_flAnimTime`, `m_PredictableID`), so those are KEPT on a
re-entry. `EntityState.Forget` runs only for a new object and a full packet's restatement (recreated, B877). An entity
a full packet OMITS is destroyed (`EntityStateTable.WithFullPacketReleases`, B880 review 9), so it comes back new. A kept
tick-encoded time (`m_flAnimTime`, `m_flSimulationTime`) keeps its decoded tick AND its place on the demo clock, which
is set once at the write that changed it (`SimulationStampTick`); the latch compares the time, not the stamp. An
`Enter` with no buffer is refused (the engine's fatal `Error`); a cut baseline decodes as far as it goes (the engine
ignores that decode's result).

**Why:** B245 concluded "an Enter forgets" from a bonesaw drawn ACTIVE across re-entries. Review 7 then blamed a missing
`instancebaseline` entry (B896) and forgot wherever the reader "lacked" one. Both wrong. The `reentry-fields` probe
walked packets and signons and SKIPPED the `dem_stringtables` block (B452), so it reported 68 of 363 baselines on
`tf2-2026-pub-pov-clean`; through the timeline's route it is 107, `CTFBonesaw`'s among them, no `Enter` lacks one, and
the bonesaw's baseline states `m_iState 1` (carried) on its re-entries.

**How to apply:** an instrument that restates production's walk must call production's route
(`DemoStringTables.MessagesOf`, `BaselineBuilder.Route`), and before believing "no baseline" ask it for `CTFPlayer`'s on
a POV demo, which lives only in the block. A new "an Enter resets X" fix is the B245 wrong turn again. Harnesses that
want only the entity table use `EntityWalk.Apply` (tools/Tf2DemoSalvage.Probe), which is that route. See
[[instrument-bugs-outnumber-decoder-bugs]].
