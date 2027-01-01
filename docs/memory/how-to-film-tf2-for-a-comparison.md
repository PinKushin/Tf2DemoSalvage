---
name: how-to-film-tf2-for-a-comparison
description: "The steps that give a usable film or picture of TF2 playing a demo, what a film taken after a skip lacks, and what TF2 changes in the owner's settings each time."
metadata:
  type: reference
---

1. Exclusive lock, one for a whole batch of shots. Launch with `-nomouse -novid +exec frag-max`; read the settings back live.
2. `playdemo X`, wait for the map; close the "Advanced Options" dialog with Escape once the map shows; `hideconsole; gameui_hide`.
3. `demo_gototick T; demo_resume`, and at once `host_framerate 66.6667; startmovie pc/name raw`. A skip backwards reloads the demo.
4. SourceTV: `spec_autodirector 0; spec_mode 5; spec_player <name>`. A still: `demo_timescale 0.02` after the skip, then the screenshot.
5. After: `endmovie; host_framerate 0; spec_autodirector 1; cl_drawhud 1; demo_timescale 1`, quit.
6. TF2 rewrites the owner's `config.cfg` in every session, and demos change settings as well: compare with the copy taken before and put every line back until nothing differs.

**What such a film does not show:** a film begun after `demo_gototick` lacks the bodies and decals from before the skip, and for a while has the wrong light on models (B1316). It is no evidence against ours for these.
A remote player's absolute angles are zero in the client; do not read them as his view.

**Our own film, one image a tick: `+host_framerate 66.66`, never `66.6667`.** The latter is a hair shorter than a tick, so every frame is drawn just before the next tick's packet, and a fast shot's first places collapse (B1310: a comet's "shorter tail" that was only this). Give our `viewmodel_fov` TF2's value too: 54 when the demo's `viewmodel_fov` was refused.

**A demo from its very first frame** (2026-12-31): `hideconsole; host_framerate 10; startmovie name_ jpg; playdemo X` in one line. The first film frame is the demo's first, so TF2's frame n is ours n, with no offset to guess. When the demo ends the film goes on with the main menu, which shows the friends list: 2,450 ticks are 366 frames at 10 a second, so delete every later frame by number, unseen.

**TF2 keeps HUD state between games in one process** (B1357, B1358): the chat history, which items the "is carrying" card has shown, the bright clock. A difference in the HUD is evidence only from a freshly started TF2. The card was filed as our fault because TF2 had already shown those items while the demo was recorded; the fresh film showed a different, real fault.

**Our viewer runs the owner's own TF2 config, the test install does not** (B1374): give ours `+cl_interp 0.1 +hud_combattext 1 +hud_combattext_batching 0 +tf_dingalingaling_lasthit 1`, else damage numbers are missing and blood and blasts come three frames early at 30 a second. Use 30 frames a second for events; at 10 TF2 itself makes artefacts.

**TF2 is silent unless the sound is what is tested** (owner, 2027-01-01: *"sound is supposed to be mute if not foregrounded"*, *"the sound was coming through and I didn't want it too"*). The test install had `snd_mute_losefocus 0` left from a sound comparison, and TF2 starts in the foreground anyway: start it with `+volume 0`. For a sound comparison set `volume 1; snd_mute_losefocus 0`, and put both back after.

**`startmovie` shows the HUD twice in a freeze-frame** (B1386): TF2's fault, in no plain picture of its window.

**A staged kill beside other players finds more than the part it was staged for**: one minute with bots firing found five faults in an evening (B1374 to B1378). Look at the bystanders too.

See [[compare-with-tf2-at-its-best]], [[driving-tf2-demo-playback]], [[a-film-must-cover-the-moment]].
