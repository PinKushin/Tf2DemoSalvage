---
name: play-one-particle-effect-alone-in-tf2
description: "TF2 can play one effect by itself on a listen server (`particle_test_start`), and `cl_particle_show_bbox 1` names and boxes the running ones; both settled B1098/B1205 after an hour of reading our own numbers."
metadata:
  node_type: memory
  type: reference
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-28T13:37:43.996Z
---

On a map with `sv_cheats 1`: `ent_create prop_dynamic model models/weapons/w_models/w_bullet.mdl targetname ptest solid 0`, then `particle_test_file <system>`, `particle_test_attach_mode follow_origin`, `startmovie x tga`, `particle_test_start ptest`. In a demo: `cl_particle_show_bbox 1`.

**Why:** B1098's dust was drawn, simulated and lit right, and every number of ours was correct, because we were looking at the wrong child. TF2's picture of the effect alone showed 24 puffs where ours had two. The cause, B1205: a `.pcf` child is the system its `child` attribute points at; the entry's own name is a leftover in one child of ten.

**How to apply:** an effect that looks unlike TF2's: first see TF2's alone, count its parts, then ask which definitions ours takes. The SDK's `particles.lib` has whole symbols: `dumpbin /disasm` on `D:/ghidra-proj/particles/particles.obj`, no Ghidra needed. See [[ask-which-input-differs-before-bisecting]], [[nothing-is-closed]].
