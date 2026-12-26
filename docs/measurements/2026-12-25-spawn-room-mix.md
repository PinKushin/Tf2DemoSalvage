# A spawn room's hum, loop by loop, beside TF2's

## Observation

The same 17 seconds of a spawn room, recorded by both, came out 4.3 dB louder in the viewer, with a tone near 15 kHz that TF2's has not
(`2026-12-24-movie-beside-tf2.md`, B1019). Reading the engine gave a cause for part of it: a volume per mix group, 0.72 here.

## Question

With the mix groups ported, what is left between the two recordings, and which sounds make it?

Exploratory: this record was written after the runs, and nothing was predicted before them.

## Method

TF2's recording is the one of 2026-12-24, not made again. Ours was made again twice, on ticks 2494 to 3625 of
`hudref-cp_process_f12-2026-10-17-pov.dem`: `--movie ours 2494 3625 --first-person +host_framerate 30 -w 640 -h 360`, Release.
To repeat it, add `raw` after the last tick: since 2026-12-25 `--movie` writes one AVI without it.

Two instruments, each a script of its own over the WAV files (NumPy, not kept in the repository):

- **Levels**: the RMS of each ear, and the median spectrum in bands.
- **Loops**: `underground.wav`, `machine_hum2.wav`, `machine_hum.wav` and `indoors.wav` were taken from TF2's archives, brought to 44,100 a second,
  and found in 8 seconds of a recording by cross-correlation between 40 and 2,500 Hz, strongest first. All copies found are then solved
  for together, so each has a gain an ear. A copy of the same loop at another place in it is an echo.

## Control

Ours has no echo and its gains are known: the soundscape plays `underground.wav` at 0.6, each ear's share of a sound at the listener is 0.9
and the mix is 0.72, which is 0.389. The instrument read 0.387 and 0.388, and in the last run found no second copy above 0.0001.

## Environment

The owner's machine, Windows 11, build 1007 of TF2. The first run of ours is the working tree with the mix groups and without the
soundscape's stop; the second has both, and is what became d1ca95a57.

## Result

One run each.

| | mean level | against TF2 | 15,734 Hz |
|---|---|---|---|
| TF2 | -19.7 dB | | -101.7 dB |
| viewer, 2026-12-24 | -15.4 dB | +4.3 | -71.8 dB |
| viewer, mix groups | -18.3 dB | +1.5 | -74.7 dB |
| viewer, mix groups and the stop | -18.4 dB | +1.3 | -106.6 dB |

The loops, as gains (left, right):

| | `underground.wav` | `machine_hum2.wav` | echoes of `underground.wav` | not explained by the loops |
|---|---|---|---|---|
| TF2 | 0.296, 0.296 | 0.146, 0.142 | 0.128, 58 ms behind, then nine of 0.013 to 0.029 | -15.3 dB |
| viewer, mix groups | 0.387, 0.387 | 0.190, 0.194 | none above 0.008 | -14.2, -13.1 dB |
| viewer, mix groups and the stop | 0.388, 0.388 | 0.192, 0.192 | none above 0.0001 | -77.6 dB |

By band, the last run is 1.0 to 2.8 dB above TF2 from 0 to 11 kHz, and 10 dB below it from 16 to 22 kHz.

The tone is in one file of those the two soundscapes near the room play: `outdoors_quiet_birds.wav` holds it at -67.9 dB, 43 over what is
around it. At that loop's own gain (0.75 x 0.9 x 0.72) it would be -74.2 dB in the recording, and ours had it at -74.7.

## Verdict

The mix groups account for 2.8 dB of the 4.3. The tone was a loop of the soundscape outside the room, at full gain, that should have
stopped (fixed with B1019). Our recording is now four known loops and nothing else. TF2 plays the same two at 0.76 of ours (0.296 of 0.388,
0.146 of 0.192) and sends copies of them after: its room reverb, which the viewer has not got (B1020). Why TF2 has more above 16 kHz was not
looked into.
