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
fight's to `083759e6d`, the room played through to `0ea5ba2e5`, the seek to the commit of this file. **All four taken again at `bcbe9b8a1`**, after review 2's fixes: they gave the tables below again, to 0.1 dB in every
band of the left ear and 0.2 dB in every second of the fight.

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

TF2's own film with its room effect off (`tf2-dry.wav`) gives the shot by itself. Laid over each film at every delay (a matched filter, 700 to 9,000 Hz, one ear at a time), it says how loud the shot and
each copy of it is there, against the dry shot at 1, whatever else the film holds. The middle of four shots each, at `bcbe9b8a1`:

| | left, 85.7 ms | right, at once | right, 62.6 ms |
|---|---|---|---|
| TF2 | 0.148 (0.144 to 0.148) | 0.176 (0.174 to 0.179) | 0.137 (0.135 to 0.138) |
| viewer | 0.142 (0.141 to 0.142) | 0.177 | 0.132 |

The shot is as loud and its echo comes at the same moment in each ear, 0.3 dB quieter than TF2's in both (B1053). The left ear has no direct copy: the gun is on the right.

This table replaces one of the cepstrum, which gave the left echo as 12.3 deviations here against TF2's 24.6. That was the instrument: it needs a sound and its copy in the same ear, and the left ear has only the copy. TF2's film
has a loop of the map's soundscape in both ears, with its own echo at 85.7 ms, which is what stood out there.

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

### Gaps: how often the speaker is played dry

The viewer off the screen on f12, Release, unlimited frame rate, a script pressing its window; the log says each time the queue was empty as a frame came to paint. "Before" is `bcbe9b8a1`; "after" is `d0935e9b2`, which paints on between the
parts of a frame as TF2 does. One run each, but for the drag, the menu and the seek of the first row, which are two; other agents' work ran beside all of them, more beside "before".

| | 60 s of play | window dragged, 3 s | a menu open, 3 s | a seek, 8 s |
|---|---|---|---|---|
| the recorder's eyes, before | 2 | 0, 1 | 0 | 2, 2 |
| the recorder's eyes, after | 2 | 0 | 0 | 0 |
| SourceTV, one player's eyes, before | 15 (about 40 frames a second) | 0 | 1 | 3 |
| SourceTV, one player's eyes, after | 4 (about 70 frames a second) | 0 | 0 | 2 |

Opening the demo, reading its map and landing at the first tick left 5 to 10. Each gap in play followed a frame of 131 to 1,035 ms, against the 100 to 151 ms painted ahead. The fall from 15 to 4 may be the lighter load. **The "dragged" column of "before" is no
measurement**: no frame came while the window was held, and the count is made as a frame comes.

**With a thread for the paint** (`snd_mix_async 1`, the default), at `7ed5b6181`, one run each, by the same script, which now also resizes the window by its edge and opens the menu of its title bar. The load is the processor's mean over the minute of play:

| | load | opening | 60 s of play | dragged | resized by its edge | title bar's menu | a menu | a seek, 8 s |
|---|---|---|---|---|---|---|---|---|
| the recorder's eyes, thread | 28 % | 1 | **0** | 0 | 0 | 0 | 0 | 0 |
| the recorder's eyes, no thread | 33 % | 3 | 1 | 0 | 84 | 0 | 0 | 0 |
| SourceTV, thread | 41 % | 1 | **1** | 0 | 0 | 0 | 0 | 0 |
| SourceTV, no thread | 34 % | 5 | 2 | 0 | 1 | 0 | 0 | 2 |
| the recorder's eyes, thread | 99 % | 1 | 2 | 0 | 2 | 0 | 0 | 0 |
| SourceTV, thread | 96 % | 2 | 3 | 0 | 1 | 0 | 0 | 0 |

**What is left is .NET's collector**, which stops every thread, this one too. The log says for how long: 115 to 573 ms of the frame before each gap in play or a resize, 133 to 1,250 ms in opening. The one gap in play at 41 percent was such a stop of 121 ms. Without the thread most gaps
have no such stop: the frame itself was long, 135 to 790 ms, most of all while the HUD is built again for a new size. TF2 has no collector, so none of its gaps are of this kind.

**With those stops cut short** (B1069, `2026-12-26-collector-stops.md`), at `5f2de09b6`, one run each by the same script:

| | load | opening | 60 s of play | dragged | resized by its edge | title bar's menu | a menu | a seek, 8 s |
|---|---|---|---|---|---|---|---|---|
| the recorder's eyes | 75 % | 0 | **0** | 0 | 0 | 0 | 0 | 0 |
| SourceTV | 68 % | 0 | **0** | 0 | 0 | 0 | 0 | 0 |

**That count is worth nothing by itself**: it took silence for what comes after the volume, and the window, off the screen, may have been muted. Counted before the volume, at `a8939640b`, one run each:

| | load | opening | 60 s of play | dragged | resized by its edge | title bar's menu | a menu | a seek, 8 s |
|---|---|---|---|---|---|---|---|---|
| the recorder's eyes | 29 % | 0 | **0** | 0 | 0 | 0 | 0 | 0 |
| SourceTV | 79 % | 0 | **0** | 0 | 0 | 0 | 0 | 0 |

A control that has to gap, the same code with two threads' priorities put back, on four processors held busy, has 21 in a minute, and as shipped none there (the other file). The opening's gaps above are no longer counted: *inferred* to be silence, since the log names the demo's
first soundscape only after them and the counter, which leaves out silence alone, finds none.

### Frame cost, `--measure 20`

`hudref-cp_process_f12-2026-10-17-pov.dem` from tick 2500, `--first-person +fps_max 0 +dsp_enhance_stereo 1`, main at `53de019b2` and this branch at `d0935e9b2` in turn:

| run | main, ms a frame | its sound step | branch, ms a frame | its sound step |
|---|---|---|---|---|
| 1 | 2.05 | 0.08 | 2.04 | 0.12 |
| 2 | 7.14 | 0.12 | 1.81 | 0.11 |
| 3 | 3.00 | 0.11 | 2.55 | 0.15 |
| 4 | 1.98 | 0.08 | 6.30 | 0.28 |

Runs 2 (main) and 4 (branch) had something else on the machine. Of the rest the branch's sound step is 0.03 to 0.04 ms longer and the whole frame no longer. The landing's worst frame was 1.31 and 1.97 s on main, of which sound was 55 and 56 ms, and
0.77 to 1.74 s here in four openings, of which sound was 36 to 93.

The same with the paint's thread and without it, at `7ed5b6181`, in turn: 1.87 and 1.84 ms a frame with it, of which sound is 0.09; 2.03 and 1.91 without, of which sound is 0.12 and 0.11. So the frame's sound step is again what it was on main.

## Verdict

**They agree but for 0.3 dB of a shot's echo.** The hum of a room, played through or after a seek, is TF2's to 0.2 dB from 20 Hz to 20 kHz, with the same echoes to a tenth of a millisecond. A shot's echo comes when TF2's does in each ear,
which holds `dsp_enhance_stereo`, and is 0.3 dB quieter than TF2's in both, for a reason not found (B1053). A fight is within 0.3 dB
from the third second on, where every second had been louder. The least a film can show is that no part of the chain is missing or loud; it does not say which preset a room of another kind gets, and only two rooms and
one fight were compared.

The mixer and the effect take under 1.5 percent of one core here, and no frame rate was seen to fall. **No gap in the sound is left in these runs**, as in the version before, where OpenAL played on by itself: it took a thread for the paint and shorter stops of .NET's collector. The whole program standing still for more than a tenth of a second would
still leave one.

**Not measured**: water, a fixed preset, a map's own soundscape that names one, an open place, the stages of B1052's list, how any of it sounds to a person, and how often TF2 itself leaves a gap on the same machine.
