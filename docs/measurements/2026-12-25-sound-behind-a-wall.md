# What a wall takes off a sound, in TF2 and here

B1039, 2026-12-25. `b1023pyrostv.dem`, a SourceTV demo of itemtest: one pyro at (224, -528, -192) who fires a flare gun (94 dB) at ticks 3457, 3593, 3725 and 3862, and again later. The
probe `sound-wall` names the places around him by what the ported rule gives (radius 80).

Each figure is an ear's gain: the least squares fit of the dry wave to that ear's recording. The wave is the viewer's own copy of the shot from a quiet place, both ears summed,
so 1 is that copy's level and only figures of this file compare. "Both" is the root of the two squares added.

**The device matters.** TF2 here plays to two speakers (`snd_surround_speakers 2`), the viewer to headphones unless told; the two share a sound between the ears by different laws. The
viewer's figures below are with `+snd_surround_speakers 2`.

## One place, TF2 and here

The closed side room at (748.5, -177.5, -146.9), looking at yaw -3.7: all four edges hidden, 0.394 by the rule. TF2 with `dsp_off 1`, by `startmovie` at `host_framerate 30`; here by
`--movie` over ticks 3400 to 4000.

| | left | right | both |
|---|---|---|---|
| TF2, shots 1 to 4 | 0.085, 0.096, 0.062, 0.056 | 0.448, 0.485, 0.433, 0.462 | 0.456, 0.494, 0.437, 0.465 |
| TF2, their mean | 0.075 | 0.457 | 0.463 |
| here, three shots | 0.073, 0.075, 0.076 | 0.459, 0.460, 0.460 | 0.466 |

TF2's shots scatter by 6 percent about their mean, since its recording has the room's hum at the shot's own level and the viewer's does not.

## The rule itself, in TF2 alone

The same place with `snd_obscured_gain_dB 0`, which turns the effect off:

| | left | right | both |
|---|---|---|---|
| shot 5, same view | 0.193 | 1.167 | 1.183 |
| shots 6 to 8, the view turned to yaw 12.8 | 0.717, 0.681, 0.635 | 1.027, 1.042, 1.028 | 1.253, 1.245, 1.208 |

**0.463 of 1.183 is 0.39; of the turned ones' mean 1.235, 0.375.** The rule gives 0.394. One shot has the same view, so this alone is good to about 6 percent; the table above is
the closer check.

## Three places here, by the rule

The shot's root mean square over the hum in the 0.4 s after it, headphones, build `e734b2c7f`:

| place | the rule | the rule and the distance | shot | of the open one |
|---|---|---|---|---|
| (224, -272, -90), in the open, 273 away | 1 | 1 | 5795 | |
| (-416, -336, -90), two edges hidden, 676 away | 0.733 | 0.720 | 4143 | 0.715 |
| (736, -144, -90), all four, 648 away | 0.394 | 0.388 | 2335 | 0.403 |

## With TF2's reverb on

At (788.1, -267.7, -137), yaw 0, `dsp_off 0`, TF2's direct sound is 0.084 and 0.187 an ear, and copies as strong or stronger come after it: 0.22 in the right ear 63 ms behind and
0.22 in the left 86 ms behind. The viewer's direct sound there is 0.200 and 0.416. With the reverb off the two agree (first table), so the reverb is what turns the direct sound down and puts the
rest in its place. The viewer has none (B1020), and a sound in a small room is louder and drier here than in TF2.

**Not measured:** the easing, a loop or a stream asked again, and a proximity voice; they are held by the disassembly and its tests. The shots that were compared are one sound on one map.
