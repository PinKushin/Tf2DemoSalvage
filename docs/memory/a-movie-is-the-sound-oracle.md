---
name: a-movie-is-the-sound-oracle
description: "TF2's startmovie WAV beside our --movie over the same ticks of a POV demo compares sound; the first try found a whole missing system and a loop that never stopped (B1019)."
metadata:
  type: project
---

First time any sound here was compared with TF2's (2026-12-25): 17 s of a quiet room, ours 4.3 dB louder, with a tone TF2's lacks.
Two faults and a filed gap came out of it: `scripts/soundmixers.txt` never read (all played at 1 where TF2 plays 0.72), a soundscape's
first loop numbered 0 (`CHAN_AUTO`) and so never stopped, and no room reverb (B1020).

**Why:** sound had been checked by reading and by unit tests; none could see a system nobody had looked for. A steady ratio points at a
gain table; a tone of its own points at an extra sound.

**How to apply:**
- TF2: `playdemo`, `host_framerate 30`, `demo_gototick`, `startmovie x`, `endmovie`. `snd_mute_losefocus 0` BEFORE `playdemo` (refused
  during one; archived, put it back) or the WAV is silent. A short demo ends while you wait: chain it all at once.
- First tick: `demoui` open, read it in a later picture, count back 66.67/rate a picture.
- Ours: `--movie x <from> <to> raw +host_framerate 30`; without `raw` it is one AVI (D300). Pictures repeat to the byte; the WAV does not (random picks).
- Compare with `ffmpeg volumedetect` and `showspectrumpic`; then find each known loop in the recording by cross-correlation and solve for
  its gain. A second copy of a loop a few hundredths of a second behind is an echo. Control: our own gains are known.
- Review rounds on the recorder found what tests with a stand-in window and device could not: `+startmovie` before the window exists, a
  picture read after the swap, a write failure swallowed one level down. Run the real exe once per entry point.
- **Record the demo to compare yourself** (B945): `+map itemtest`, `record`, fire each weapon at a wall by `+attack; wait 8; -attack`, then
  `playdemo` and `startmovie` from tick 0. Quiet, no voice, every shot known. Today's TF2 refuses 2021 demos (`healing_array`), and a
  demo replays the menu commands its player typed, so dialogs cover the picture; `demoui` brings them up too.
- `wait` counts FRAMES: at hundreds a second `wait 10` is under a tick and the press is lost. A `cfg` run by `exec` over RCON ran every wait in
  one frame (B1023). Simplest: no waits, `host_framerate 0`, one console call per press; the demo holds the exact ticks.
- `mp_idledealmethod 0` or the server kicks you mid-take. `tv_enable 1` before the map, then `tv_record` beside `record`: the same minutes from
  another player's side. `impulse 101` refills ammo between takes.
- The welcome, team and class panels eat the first commands: real keys Return, Return, 4 (red), then the class number.
- The class settings can hide the view model on spawn, its animation sounds with it: `alias vmloop "r_drawviewmodel 1; wait 1; vmloop"`,
  `sv_allow_wait_command 1`, `vmloop` after `playdemo`. Look at the contact sheet before calling a film good.
- A movie runs on past the demo's end; `startmovie` refuses a name whose WAV exists. Without a movie `host_framerate 30` races through the demo.
- **Pictures caught what tests and three reviews had not** (B1023): the flame far too bright, no airblast swirl, an airblast missing, no dip in
  the flame's sound. Film before the review, not after.
- **Compare at 30 pictures a second, not a tick a frame**: a probe at one tick a frame counted 48 of 48 shots, and the export lost some.
- The first such film also showed rockets popping in mid-flight (B1024) and, in review, that no other projectile has a trail (B1025).
- Only the whole gate builds every test project: a new argument to a view record left one that did not compile for two days of reviews.
- Compare both programs on the same output device: the device's rate and speaker layout change what each one mixes.

Related: [[measure-tf2-first-then-the-viewer-at-its-tick]], [[tf2-is-a-shared-fixture]], [[output-level-assertion-or-it-is-not-done]].
