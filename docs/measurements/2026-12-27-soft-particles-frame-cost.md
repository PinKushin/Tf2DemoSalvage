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

## Verdict
