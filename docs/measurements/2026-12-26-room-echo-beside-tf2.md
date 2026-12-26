# The echo of a room, beside TF2's films (2026-12-26)

## Observation

TF2 plays nearly every sound partly through an effect for the room (B1020), which the viewer had not got. A spawn room's hum was 1.3 dB louder here with no echo
(`2026-12-25-spawn-room-mix.md`), a shot in a closed room was louder and drier (`2026-12-25-sound-behind-a-wall.md`), and a fight was up to 0.7 dB a second louder
(`2026-12-26-a-whole-fight.md` on `fix/b1045-hostile-map-files`).

## Question

With the effect ported from the engine's disassembly, do the same recordings now agree? And what does it cost?

## Method

TF2 was not run: its films are those of the three records named above. Ours are `--movie ... raw`, Release, 640 by 360, the owner's configs (which set `dsp_enhance_stereo 1`, `dsp_slow_cpu 0`), off the screen:

- **Spawn room**: `hudref-cp_process_f12-2026-10-17-pov.dem`, ticks 2494 to 3625, `--first-person +host_framerate 30`. Twice: a seek to four seconds before the first tick, and **played through** from tick 10, of which the last 16.97 s are used.
- **One shot in a closed room**: `b1023pyrostv.dem`, a SourceTV demo of itemtest, ticks 3400 to 4000, `TF2VIEW_CAMERA="788.1 -267.7 -137 0 0"`, `+host_framerate 30 +snd_surround_speakers 2 +cl_interp 0 +cl_interp_ratio 1 +cl_updaterate 66 +dsp_room 1`.
  The last is because TF2's camera had passed the map's one kind of soundscape on its way there, which sets it; a camera that begins in that room never does.
- **A fight**: `demostf-cp_process_f12-2026-08-08-2207.dem`, `--movie ... 1500 4300 --first-person --spectate peniferous +host_framerate 60 +snd_surround_speakers 2`.

Three instruments, scripts of their own over the WAV files, not kept in the repository:

- **Bands**: the median power spectrum of 65,536-sample windows, summed over seven bands, an ear at a time.
- **Echoes**: the cepstrum of the same spectrum, whitened, between 40 and 2,500 Hz: a copy of the sound some time behind it is a peak at that time, whatever the sound is. Given in standard deviations of the rest.
- **The fight**: the earlier record's: TF2's stretch found in ours by the loudness of each 10 ms, then the level a second.

Cost: `MixerCostDiagnostic`, Release, the least of 12 renders of a second of sound after a warm-up.

## Control

The recording of 2026-12-25, made before the effect, has no peak above 4.2 deviations at any time, and is 1.4 to 3.5 dB louder than TF2's in every band but the last.

## Environment

The owner's machine, i5-10600K, Windows 11, other agents' work running beside it (59 percent of the processor in use at the cost run). Branch `fix/b1020-room-echo`. Each film is of a working tree on its way to a commit: the
fight's to `083759e6d`, the room played through and the shot to `0ea5ba2e5`, the seek to the commit of this file.

## Result

One run each.

### The spawn room, played through

| dB, left ear | all | 20 Hz | 100 | 300 | 1,000 | 3,000 | 6,000 | 12,000 to 20,000 |
|---|---|---|---|---|---|---|---|---|
| TF2 | -19.7 | -22.8 | -25.5 | -40.3 | -45.4 | -55.8 | -63.2 | -70.0 |
| viewer | -19.8 | -22.9 | -25.4 | -40.4 | -45.5 | -55.9 | -63.3 | -70.1 |
| viewer, before | -18.4 | -21.4 | -24.3 | -38.6 | -43.5 | -53.3 | -60.4 | -71.9 |

The right ear is within 0.2 dB of TF2's in every band. Echoes, the strongest two an ear:

| | left | right |
|---|---|---|
| TF2 | 58.0 ms (19.1), 72.2 ms (14.5) | 58.0 ms (19.2), 43.7 ms (13.2) |
| viewer | 58.0 ms (18.0), 72.2 ms (13.9) | 58.0 ms (18.3), 43.7 ms (12.5) |

### The spawn room, after a seek

| dB, left ear | all | 20 Hz | 100 | 300 | 1,000 | 3,000 | 6,000 | 12,000 to 20,000 |
|---|---|---|---|---|---|---|---|---|
| TF2 | -19.7 | -22.8 | -25.5 | -40.3 | -45.4 | -55.8 | -63.2 | -70.0 |
| viewer, landing room's share | -19.5 | -22.7 | -25.1 | -40.9 | -46.3 | -56.7 | -64.1 | -71.0 |
| viewer, the loops' own | -19.8 | -22.9 | -25.5 | -40.4 | -45.6 | -55.9 | -63.3 | -70.1 |

The second row is what a seek gave before B1051 was fixed: 0.4 of each loop through the room, where TF2 and playing through have 0.24. Four films in a row came out the same while fixes were tried, since the seek was one ahead, which stops no sound, and
each fix was where a sound is stopped.

### One shot in a closed room

| | left | right |
|---|---|---|
| TF2 | 85.7 ms (24.6) | 62.6 ms (23.5) |
| viewer | 85.7 ms (12.3) | 62.6 ms (22.4) |

The levels do not compare: TF2's film has a loop of the map's soundscape in it and ours has none.

### The fight

| second | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|
| ours less TF2's, dB | +2.5 | +0.6 | +0.1 | 0.0 | +0.2 | -0.3 | +0.3 | 0.0 | 0.0 | +0.1 | -0.1 | +0.2 |
| before the effect | +2.8 | +0.9 | +0.3 | +0.3 | +0.6 | +0.1 | +0.6 | +0.2 | +0.5 | +0.5 | +0.2 | +0.7 |

The whole: TF2 -6.8 dB with 5.25 percent of its samples at the limit, ours -6.5 dB with 6.18 (before: -6.2, 7.37). Second 0 is TF2's film beginning in the middle of sounds.

### Cost, in milliseconds for a second of sound

| voices asked for | no room | a room |
|---|---|---|
| 0 | 0.50 | 3.75 |
| 1 | 0.74 | 3.99 |
| 32 | 5.41 | 8.98 |
| 128 | 10.73 | 14.47 |

## Verdict

**They agree.** The hum of a room, played through or after a seek, is TF2's to 0.2 dB from 20 Hz to 20 kHz, with the same echoes to a tenth of a millisecond. A shot's echo is TF2's in each ear to the same, which holds `dsp_enhance_stereo`. A fight is within 0.3 dB
from the third second on, where every second had been louder. The least a film can show is that no part of the chain is missing or loud; it does not say which preset a room of another kind gets, and only two rooms and
one fight were compared.

The mixer and the effect take under 1.5 percent of one core here.

**Not measured**: water, a fixed preset, a map's own soundscape that names one, an open place, the stages of B1052's list, and how any of it sounds to a person. No frame rate was measured with and without it.
