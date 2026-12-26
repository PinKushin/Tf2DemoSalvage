# What a wall takes off a sound, in TF2 and here

B1039, 2026-12-25. `b1023pyrostv.dem`, a SourceTV demo of itemtest: one pyro at (224, -528, -192) who fires a flare gun every two seconds. The probe
`sound-wall` names the places around him by what the ported rule gives.

## The rule itself, in TF2 alone

TF2's `snd_obscured_gain_dB` turns the effect off at 0, so one place and one demo answer the question with nothing of ours in it. The camera stood in the
closed side room at (748.5, -177.5, -146.9), where the rule gives 0.394: all four edges hidden. `dsp_off 1`, `startmovie` at `host_framerate 30`. Each shot's
own part of the recording is a least squares fit of the dry wave, left and right ear:

| `snd_obscured_gain_dB` | left | right | both |
|---|---|---|---|
| -2.70 (default), shot 1 | 0.085 | 0.448 | 0.456 |
| shot 2 | 0.096 | 0.485 | 0.494 |
| shot 3 | 0.062 | 0.433 | 0.437 |
| shot 4 | 0.056 | 0.462 | 0.465 |
| 0, shot 5 | 0.193 | 1.167 | 1.183 |

**The four average 0.463, which is 0.392 of 1.183; the ported rule gives 0.394.** The view turned after shot 5, which moves a sound between the ears, so the three shots after it are not used:
their both-ear figures are 1.25, 1.24 and 1.21.

## Here

`--movie` over ticks 3400 to 4000, the shot's power over the hum in the 0.4 s after it, 16-bit samples, build `e734b2c7f`:

| place | the rule | shot | of the open one |
|---|---|---|---|
| (224, -272, -90), in the open, 273 away | 1 | 5795 | |
| (-416, -336, -90), two edges hidden, 676 away | 0.733 | 4143 | 0.715 |
| (736, -144, -90), all four, 648 away | 0.394 | 2335 | 0.403 |

By the rule and the distance the last column would be 0.720 and 0.388.

## Beside each other, and what is left

At the map's origin TF2's shot is 6000 and ours 5871. In the closed room at (788.1, -267.7, -137), with TF2's reverb on, TF2's is 1422 and ours 2219. The dry wave is in TF2's
recording at 0.21 there, and later copies of it, 69 and 80 ms behind, are as loud: that is the room's reverb, which mixes the dry sound down and which this viewer has not got (B1020). So
a sound in a small room is louder and drier here than in TF2.

**Not measured:** the easing, a loop or a stream asked again, and a proximity voice; they are held by the disassembly and its tests.
