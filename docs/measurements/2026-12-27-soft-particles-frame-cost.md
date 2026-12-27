# What fading particles by the scene's depth costs a frame (B1081, B781)

## Observation

B1081 copies the main view's picture once a frame, after its opaque things, whenever it has particle cards to draw, and B781 has every opaque draw write its depth in alpha. Neither cost was known. An exploratory
run of the two builds by the author, the same day, showed no difference; it was made before this file and dropped the particles' row, so its figures are not quoted.

## Question

How much longer is a mean frame of a match, and how much more does the graphics card work in the particles' pass, with the two changes than without?

## Method

`tf2demoview demostf-cp_process_f12-2026-08-08-2207.dem --tick 30000 --first-person --measure 20 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, window off the screen, the whole output kept. One cold run thrown away, then before, after, after, before.
*Before* is `a0418eb3f`, *after* `9ce6f24f2`, both Debug builds. Under the machine's exclusive lock, which every build waits for, and only once no `csc` or `MSBuild` runs.

## Control

The two runs of one build: a difference between builds counts only when it is larger than that between two runs of the same one. And the particles' pass must report draws in both builds, or it has measured no particles.

## Environment

The owner's machine; the viewer's own size for this command (979 by 551). Running compilers are counted before each run and kept with the output.

## Result

No compiler ran at the start of any run. The first, a cold *before* (13.99 ms), is thrown away as the Method says. In order:

| run | frames | mean frame | render thread's draw | Translucent, GPU | Translucent, CPU | its draws | its buffer writes |
|---|---|---|---|---|---|---|---|
| before | 1711 | 11.69 ms | 3.04 ms | 0.181 ms | 0.363 ms | 137.0 | 172.9 |
| after | 1777 | 11.26 ms | 2.98 ms | 0.191 ms | 0.330 ms | 139.5 | 192.3 |
| after | 1869 | 10.71 ms | 2.83 ms | 0.192 ms | 0.326 ms | 138.3 | 191.0 |
| before | 1866 | 10.72 ms | 2.80 ms | 0.176 ms | 0.312 ms | 137.7 | 173.5 |

The particles are in the Translucent pass, about 480,000 pixels of it a frame in every run.

## Verdict

About 0.013 ms more work for the graphics card in the translucent pass, more than its two runs of one build differ by (0.005 and 0.001 ms); nothing in the mean frame, where two runs of *before* differ by 1 ms and the runs got faster in the order they were made.
The size measured is 979 by 551; the copy is of the whole picture, so it grows with it, and a larger one was not measured. Nothing changes because of it.
