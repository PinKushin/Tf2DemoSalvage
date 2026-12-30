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
