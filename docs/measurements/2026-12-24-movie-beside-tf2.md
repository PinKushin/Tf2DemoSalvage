# A movie beside TF2's own, and how fast it is made

## Observation

The viewer now writes what `startmovie` writes (finding 122). No sound of the viewer's had ever been compared with TF2's, and a
recording is the first thing both write as a file. The first clip also came slowly, a few pictures a second.

## Question

Over the same ticks of one point of view demo, do the two give the same number of pictures, the same length of sound and the same
level? And what does a clip cost in time?

Exploratory: this record was written after the runs, and nothing was predicted before them.

## Method

`hudref-cp_process_f12-2026-10-17-pov.dem`, ticks 2494 to 3625, a soldier standing in his spawn room: 30 frames a second, 1280x720.
TF2 (build 1007, `volume 1`, `snd_surround_speakers 0`, `snd_mute_losefocus 0`, `dsp_enhance_stereo 0`): `playdemo`, `host_framerate 30`,
`demo_gototick 2500 0 0`, `startmovie`; its first tick read from the demo panel in a later picture, 2.22 ticks a picture back. The viewer:
`--movie ours 2494 3625 --first-person +host_framerate 30 -w 1280 -h 720`, Release, the owner's configs. Levels by `ffmpeg volumedetect`.
To repeat it, add `raw` after the last tick: since 2026-12-25 `--movie` writes one AVI without it.

## Control

The mixer alone: a tone of known height played at a volume an ear must come out at that height times each
(`Render_AToneAtAVolumeAnEar_IsTheTonesLevelTimesEach`).

## Environment

The owner's machine, Windows 11, TF2 and the viewer not in focus.

## Result

One run each, on the working tree that became this commit.

| | pictures | sound | mean level | peak |
|---|---|---|---|---|
| TF2 | 509 | 16.94 s | -19.7 dB | -8.8 dB |
| viewer | 509 | 16.97 s | -15.4 dB | -4.3 dB |

The control holds to 0.003 of full scale. The viewer's 509 pictures took 4.0 seconds, 127 a second. An earlier clip, 540 pictures of
`demostf-cp_process_f12-2026-08-08-2207.dem` from 61000 to 61600 at 60 a second, is 9.000 seconds of sound for 9.0 of demo; it was
made with the no-focus sleep still on, at about 16 a second.

## Verdict

The same count, and the length to within a picture. **Not the same level**: the viewer is 4.3 dB louder in the mean and 4.5 at the peak, steadily, with a tone in
its spectrum that TF2's has not. The mixer is not the cause, so what it is told to play is: filed as B1019.
