---
name: a-latch-prunes-on-the-packet-clock
description: B920 r14 — NoteChanged's prune reads curtime = the packet's net_Tick, not the frame's client clock
metadata:
  type: project
---

During a packet's entity read, `gpGlobals->curtime` is the packet's server tick: `CClientState::ProcessTick`
(engine.dll x64 `0x1801fb8c0`) writes it before the entities unpack, slam frame or not. So a latch's
`RemoveEntriesPreviousTo` (`interpolatedvar.h:667`) cuts at `net_Tick − amount − 0.05 s`; only the listed frame's prune
after interpolating (`:1057`) uses the frame's own clock.

**Why it matters:** with the server ahead of the client (up to ten ticks unslammed) a latch's cut sits ABOVE the
frame's target, so it can delete the spline's third sample or every entry the target brackets. Any "nothing pruned is
that recent" shortcut keyed on frame targets alone is wrong (`ScenePropTrack.LatchCutAbove`).

**How to apply:** in production a latch's cut is `PacketCurtime(frame) − delay − extra`, the drawn frame's own latch
counts before its interpolation, and `EngineInterpolationModel` prunes latches on the packet stamp. Full account:
`docs/findings/54-a-variable-owns-its-own-history.md`.

Also from the same round: `OnNewModel` writes each bone controller's ENCODED zero AFTER the creation's unpack
(`c_baseanimating.cpp:1148`, `bone_setup.cpp:5030-5032`: the 0-1 value that maps to angle 0 over the controller's
range, not 0 itself), so a new entity draws that until the server changes them (`ModelBoneController.EncodedZero`;
[[a-seek-rebuilds-what-playing-accumulated]] for the creation path). Corrected in round 16: this said "at 0".
