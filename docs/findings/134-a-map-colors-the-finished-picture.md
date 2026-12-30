# A map colors the finished picture

B1253, 2026-12-29. A map can carry a table that says what each color of the finished picture becomes: `cp_badlands` is warmer and lighter by it, `cp_snakewater_final1` less blue. 69 of 246 maps have one on at the start. The viewer read none until now. The
difference does not name itself: 1.2 in linear light, the same at two spots far apart, is what a wrong exposure looks like too. *What settled it*: `mat_colorcorrection 0` in TF2 made the two pictures equal, but only after the map was loaded again. Turned off alone it changed nothing, which
reads as "it is not that" and is not.

*Read in published source*: `color_correction` and `color_correction_volume` send a weight, which the server fades. The client takes the first by the player's distance (`c_colorcorrection.cpp:107-146`), and `Engine_Post_ps2x.fxc:113-142` looks the color up after the bloom is added and before the HUD, on gamma values.

*Read in `materialsystem.dll`* of 2026-12-16, which is closed. None of this is in the SDK:

- **The file is 98,304 bytes and nothing else** (`0x180003cb0`): 32 by 32 by 32 entries of red, green and blue, red fastest. Any other size is a warning, and the table stays what it was made as: each color itself. So a map with a broken table looks like one without, whatever weight it has.
- **A name can be had once** (`0x1800037e0`). A second entity of the same file gets a handle that does nothing, and keeps it when the first is gone.
- **At most four count, the heaviest** (`0x180003a00`, `0x180004ae0`). What their weights leave of one is the picture's own share; past 0.999 they are divided by their sum and the picture has none.
- **The sum is not held at white before it is looked up.** The place in the table is, by the texture's own edge, but the picture's own share is taken of the whole. White with a full bloom at half a black table stays white, where a sum held first would be half gray.

**The switch's default is not in the code.** `mat_colorcorrection` is 0 there, and `bin/dxsupport.cfg` sets it to 1 at DirectX levels 90, 95 and 98 and to 0 below, so it is on for anyone who changed nothing.

*Measured* beside TF2 on Direct3D 9 at five spots of the two maps: the middle of TF2 over ours, in linear light, was up to 1.217, 1.198 and 1.184 for red, green and blue on Badlands and 1.000, 0.982 and 0.866 on Snakewater. It is 1.000 in each at all five.
