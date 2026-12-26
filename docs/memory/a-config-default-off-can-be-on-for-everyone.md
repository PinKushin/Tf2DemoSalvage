---
name: a-config-default-off-can-be-on-for-everyone
description: "B1020 — a ConVar whose default is 0 was filed as unreachable; the user's own archived config and mastercomfig had it on, and TF2's film showed it. Read config.cfg and the demo's own dem_consolecmd before calling an engine path dead."
metadata:
  type: project
---

`dsp_enhance_stereo` defaults to 0, so the first reading of the room effect left it out as nothing TF2 reaches. It is archived, the user's
`config.cfg` and mastercomfig hold 1, and TF2's film had an echo of another length in each ear, which the ported part could not make.

And a point-of-view demo opens with a `dem_consolecmd` for every `FCVAR_DEMO` ConVar, which TF2 runs, so the recorder's value and not the
default is what plays (`dsp_water 0`, `dsp_mix_max 0.8`). SourceTV demos have none.

**Why:** "off by default" was read from the engine, and it answers what a fresh install does, not what is on when a film is made.

**How to apply:** before filing an engine path as unreachable, look up its ConVar in the user's `cfg/`, in mastercomfig, and in the demo's own
commands; and film both kinds of demo, since they do not play under the same settings. Related: [[a-default-is-not-a-constant]],
[[a-movie-is-the-sound-oracle]], [[record-both-points-of-view]].
