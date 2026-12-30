# What a map's color table costs a frame (B1253)

## Observation

Since B1253 the pass that adds the bloom also looks the picture up in the map's color tables. With a table it is one pass over the whole frame that samples four 3D textures, bound or not, where the bloom alone is a blended add; with the bloom off there was no pass at all.

## Question

How much longer is the graphics card in the bloom's pass with a table than without, with the bloom on and off; and how much longer is the mean frame? Above 0.05 ms at 1920 by 1080, the four samples are looked at.

## Method

`tf2demoview tour_cp_badlands.dem --tick 500 --first-person --measure 10 +fps_max 0 +mat_hdr_level 2` with `TF2VIEW_AUTOPLAY=1`, `TF2VIEW_VIEWPORT_SIZE=1920x1080` and the window off the screen, with `+mat_colorcorrection 0` or `1` and `+mat_disable_bloom 0` or `1`, all in one build. One cold run is thrown away; then
the four settings in order, and in the opposite order. Read: the closing table's `Bloom` row and the mean frame. The recorder stands within 6,000 units of `cp_badlands`' table, so it is on at full weight.

## Control

With the table off and the bloom off the `Bloom` row must be about nothing. The two runs of one setting: a difference counts only when it is larger than they differ by.

## Environment

The owner's machine, a Debug build, each run under the machine's exclusive lock.

## Result

**The method as written measured no table**: a first set of nine runs is thrown away. The owner's own config sets `mat_colcorrection_disableentities 1`, and the control showed it, 0 draws in the `Bloom` row with the table on and the bloom off. Every run below has `+exec frag-max` before its own settings, and the settings were read back from the viewer's log.
The window came out at 1639 by 931, the largest this desktop gives, and not 1920 by 1080.

The `Bloom` row on the graphics card, each setting's two runs, the cold one left out:

| bloom | table | four samples always (`fd848b6f7`) | only the tables there are (the commit that brings this result) |
|---|---|---|---|
| on | off | 0.095, 0.096 ms | 0.096, 0.096 ms |
| on | on | 0.143, 0.144 ms | 0.103, 0.104 ms |
| off | off | 0.006, 0.006 ms | 0.006, 0.006 ms |
| off | on | 0.095, 0.094 ms | 0.064, 0.066 ms |

The mean frame, in the same order of runs, table on against off:

| build | bloom on: on, on; off, off | bloom off: on, on; off, off |
|---|---|---|
| `fd848b6f7` | 2.35, 2.28; 2.30, 2.22 ms | 2.30, 2.08; 2.43, 2.32 ms |
| after | 2.00, 2.70; 2.12, 2.10 ms | 2.03, 2.72; 2.21, 2.17 ms |

The load beside the runs was not recorded. A still of the same spot has the same mean color before and after the change, 102.87 78.74 77.85, and 90.86 70.39 68.89 with the table off.

## Verdict

- **With the bloom on, as TF2 has it, a table costs 0.008 ms**; it was 0.048 while four tables were sampled for one.
- **With the bloom off it costs 0.059 ms**, what a copy of the frame and a pass over it take; it was 0.089. At 1920 by 1080, with 1.36 times the pixels, that is about 0.08 ms (*arithmetic*, not measured). It is over the 0.05 ms asked for, and only for who turns the bloom off.
- **The mean frame tells nothing**: one setting's two runs differ by up to 0.7 ms.
