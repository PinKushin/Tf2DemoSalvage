# The sound of a whole fight, beside TF2's (2026-12-26)

**Question**: before beta.74 every comparison was of one sound or a quiet room. Its first clip of a fight averaged -8.4 dB and reached full scale. Too loud?

**Answer**: no. TF2's own film of a match's opening fight is as loud, and clips as much.

| | mean | samples at the limit |
|---|---|---|
| TF2 | -6.8 dB | 5.25 % |
| beta.74 | -6.2 dB | 7.37 % |

Second by second, ours less TF2's: +2.8, +0.9, +0.3, +0.3, +0.6, +0.1, +0.6, +0.2, +0.5, +0.5, +0.2, +0.7 dB. The first second is TF2's film beginning in the
middle of sounds. The rest is on the side the missing room echo would put it (B1020), which was not shown to be the cause.

**How**: `demostf-cp_process_f12-2026-08-08-2207.dem`, a SourceTV demo of 6v6, through `peniferous`' eyes. TF2 (the build of 2026-12-23, `snd_surround_speakers 2`,
`volume 1`, no seek, `snd_mute_losefocus 0`): `spec_mode 4; spec_player peniferous; host_framerate 60; startmovie`, 12.76 s from 3:30 on the round's clock. Ours, the
published zip: `--movie midfight 1500 4300 --first-person --spectate peniferous +host_framerate 60 +snd_surround_speakers 2`. TF2's stretch was found in ours by the
loudness of each 10 ms: a correlation of 0.791 at 12.11 s, 0.371 at the best other place.

**Not shown**: which sounds make it up, the first-person view of a point-of-view demo, and how it sounds to a person. One fight, one listener's place.

**A take that was thrown away**: `demo_gototick` right before `startmovie` films TF2 reading ahead, a frame of film for each 99 ticks, ten minutes in six seconds. Film
without a seek, or wait until it has landed.
