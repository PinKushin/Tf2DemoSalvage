---
name: find-the-voice-file-in-the-film
description: A new sound is done when its own wave file is found in a film of ours as loud as in TF2's; tests that it is asked for say nothing (B1341)
metadata:
  type: feedback
---

A sound added to the viewer is proved by looking for its wave file in the sound of two films, ours and TF2's, of the same
ticks (cross-correlation: where it starts, and its gain against the file).

**Why:** on 2026-12-31 the announcer's capture warning had passing tests at every step and three reviews, and was in our film
at 6 % of its loudness, where TF2's has 90 %. Every HUD sound with a soundlevel had come from the middle of the map since the
first one was added, dominations and kill streaks among them. A comparison of loudness over time showed only "no difference";
the correlation gave the start to a millisecond and the gain, and three tries of ours (0.45, 0.60, 0.93 against TF2's 0.90)
told which branch of the engine's panning it takes. Predict each try's gain by the mixer (`soundmixers.txt`, 0.72 for most).

**How to apply:** film both (`startmovie x wav`, `--movie`), start TF2's film well before the sound, or search for starts
before the film's own. Check the settings of both sides first (`volume`, `snd_surround_speakers`), and measure one other
sound that is in both as the control. Two more things found the same day: an event TF2's client makes itself, and a sound its
client plays itself, are in no demo, so ask of each listener who makes what it waits for; and a film at 5 frames a second is
no evidence for how fast light blends. Related: [[a-movie-is-the-sound-oracle]], [[output-level-assertion-or-it-is-not-done]].
