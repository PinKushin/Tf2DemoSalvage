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
