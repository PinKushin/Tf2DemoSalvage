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

See [[compare-with-tf2-at-its-best]], [[driving-tf2-demo-playback]], [[a-film-must-cover-the-moment]].
