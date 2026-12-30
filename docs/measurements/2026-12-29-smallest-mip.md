# What ending a texture's mips at 32 costs a frame (B1256)

## Observation

Since B1256 a texture has no mip below the first whose smaller side is 32 or less, as in TF2. What is far away is read from a larger level than before: more texels lie between the reads of two pixels beside each other, so the graphics card finds fewer of them in its cache. Nobody has measured it; that it costs anything is a guess.

## Question

How much longer is the graphics card in the world's and the models' passes with the mips ended than with the whole chain, and is the mean frame longer?

## Method

`tf2demoview 20171113_2240_cp_badlands_red_blu.dem --tick 20000 --first-person --measure 15 +exec frag-max +fps_max 0` with `TF2VIEW_AUTOPLAY=1` and the window off the screen. *Before* is a build of `612972a8c`, *after* one of `acd21714d`, which is that and B1256 alone. One cold run of each is thrown away, then before, after,
after, before, before, after, each under the machine's exclusive lock. Read: the closing table's `World` and `Models` rows for the graphics card, all passes together, and the mean frame.

## Control

The three runs of one build: a difference counts only when it is larger than those differ by. The two builds must draw as many draws and primitives, within what two runs of one build differ by, or it is not the same scene.

## Environment

The owner's machine, Debug builds, `tools/frag-max.cfg` and not the owner's own settings.

## Result

At 979 by 551, 15 seconds of playback a run, in the order they ran, the two cold runs left out:

| run | frame, ms | world, GPU ms | models, GPU ms | all passes, GPU ms | draws |
|---|---|---|---|---|---|
| before | 4.75 | 0.173 | 0.246 | 4.831 | 410.4 |
| after | 4.83 | 0.173 | 0.252 | 4.910 | 413.4 |
| after | 5.04 | 0.175 | 0.246 | 5.128 | 412.0 |
| before | 5.55 | 0.177 | 0.266 | 5.646 | 422.3 |
| before | 5.06 | 0.172 | 0.251 | 5.152 | 407.4 |
| after | 5.46 | 0.173 | 0.261 | 5.417 | 412.8 |

The means: 5.12 before and 5.11 after for the frame, 0.174 and 0.174 for the world, 0.254 and 0.253 for the models.

## Verdict

On `cp_badlands` it costs nothing that can be seen: every after lies among the befores, and the runs of one build differ by 0.005 ms in the world and 0.020 ms in the models. The guess was wrong there. A map of foliage and fences may be another matter, which is the second scene below.

## Second scene, planned after the first was read

*Method*: `pl_upward`, whose far trees and wire fences are cut by their alpha. `tf2demoview demostf-pl_upward_f12-1491354.dem --tick 20000 --measure 15 +exec frag-max +fps_max 0` with `TF2VIEW_CAMERA="-64 -2784 512 6 43"`, B1256's own spot, and the rest as above. *After* is the head that carries the review's round on `acd21714d`. The same order, the same control, the same rows.
