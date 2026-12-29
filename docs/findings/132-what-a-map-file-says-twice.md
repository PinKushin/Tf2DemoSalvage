# What terrain, a dark leaf and an `.ani` say where nobody looked

B1243, B1245, B1246, 2026-12-29. Three faults behind one picture: a tank breaking through the boards of a tunnel on `mvm_decoy`. TF2 had a hundred brown splinters and a tank that turned from dark to sunlit; ours had no splinters, then black ones,
and a tank that stayed dark.

## The wrong turn

The first guess was a message: `CTEPhysicsProp` and `CTEBreakModel` tell a client of pieces that fly, and nothing here reads them. True, and nothing to do with it: the splinters are one model playing one movement of 292 frames. *A gap that is known is not
thereby the cause.* Listing what the host held at that place and tick (`cl_showents` in TF2, our own dump beside it) named the model in one step.

## A second file with the movement

*Read in published source* (`studio.cpp:43-150`). A model may keep animations, or sections of one, in blocks of an `.ani` beside it. Block 0 is the model itself, block −1 an animation that was never compiled, and any other is asked of the cache, which may not have it yet: then
the engine goes back to the last section it has and holds that section's last frame. *Measured*: 73 of the 16,926 models TF2 installs name such a file, five of them its own, all of Mann vs. Machine. The boards' own file has 30 of the 292 frames, so a reader that stops there
shows them standing.

## A leaf that points at its neighbour's light

*Read in disassembly* (`Mod_LeafAmbientColorAtPos`, engine.dll `0x180102160`) and in the compiler that writes it (`leaf_ambient_lighting.cpp:486-511`, `:693-708`). A leaf inside a wall has no light of its own: its sample count is 0. But the first-sample field beside the count is
then another leaf's number, and the engine takes that leaf's samples, one step and no further. A count of 0 had been read as "no light here", so a model lit from inside a wall was black.

## Terrain that lets things through

*Read in published source*: a mapper can mark terrain as no obstacle to physics, to a box or to a line (`builddisp.h:737-739`). The marks are not in a field of their own. They are in the tessellation field, when its high bit is set (`builddisp.cpp:762-768`). A line asks one of them and a box the other
(`dispcoll_common.cpp:656`, `:896`).

*Read in disassembly*, engine.dll `0x1801694a0`, the trace through one leaf: terrain has contents as a brush has, and is skipped unless the trace asks for them. And a line, whatever it asks for, meets only terrain light cannot pass (`dispcoll_common.cpp:660`): not a window's, not a grate's.

*Measured* over the 256 maps on one machine, 177,728 pieces of terrain: 13,299 stop no line by their mark, and 5,378 without one by their contents, on 134 maps, nearly all of them a window's. Most of the marked ones are the hills behind the play area. To every ray traced here they had been
walls: the sun did not reach what stood behind them.
