# Shapes that hide the props

B1210 and B1229, 2026-12-29.

With the camera inside a wall of `koth_overcast_final`, TF2 drew the walls and hills of the map and hardly a prop. The viewer drew them all.

## The wrong turns

The day before, the question had been put to what was known: the area portals, the list of leaves, how a leaf's surfaces are drawn. Each was read in the engine and each was ruled out, and the note ended with a breakpoint as the next step. The
answer was one line of TF2's own published client that nobody had looked at twice: after the view's volume has kept a model, `engine->IsOccluded` is asked (`clientleafsystem.cpp:1655`). `r_occlusion 0` in the console brought every prop back. *Ask the game's own switches before its machine code.*

Two smaller ones. The port read the world's two sizes from a table named `DT_World`, as the client's file spells it; the server's spells it `DT_WORLD`, and the demo is the server's. Nothing failed: the sizes came back as 0, which means "the engine's own", and most of the picture was right. A big rock that would not go gave it away. And a counter
that printed as an object was cleaned up had said the props asked about were 954 to TF2's 709; it had left out that TF2 does not ask about what has already faded with distance.

## What it is

A mapper stands a `func_occluder` inside a building or a hill: a shape that is never drawn. It is no solid: only its faces are kept, in lump 9, each with a plane and corners from the map's own lists. Of the 246 maps on this PC 149 have some, 2,207 in all.

*Read in disassembly* (`OcclusionSystem.cpp` of the engine is closed; the addresses are in `ViewOccluders` and `OccluderEdges`). For each view, at the first question:

1. Every face turned to the eye is cut at the near plane and projected. Those that take too little of the screen are dropped.
2. A line is swept over the screen from the bottom up. Along it hang the edges it crosses, in order. Where two edges cross, or one begins or ends, the sweep stops. At each stop the faces are ordered by depth, and an edge is written only where the nearest one changes. What is left is a flat picture of the nearest faces.
3. A model's box is projected too, as the edges of the three faces or fewer that look at the eye, and swept against the picture. It is hidden if at every stop, and at every edge along it, the picture is the nearer.

Depth over the screen is linear on a flat face, which is why a few points decide for all of it.

## Three things of Valve's

**The last row is not asked.** The sweep ends when the box's last edge does, and "no edges left" is answered with "hidden". A box whose top alone pokes over a slanted edge is left out. It was found by a test: 8,000 random boxes against lines from the eye disagreed in this and in nothing else. It is kept.

**The right of the screen has no end.** What of a box is over the top, under the foot or past the left of the screen is not asked about. Past the right it is: along a row only the first edge is held against that side (`0x18010b4e0`). A box half off the right is drawn unless the shape before it goes as far. A review asked for a test with a
turned camera on a wide screen, and the test found this.

**"Percent" is two things.** A box may take up to 5 percent of the screen and be asked about, and that is a share of 1. A face must take 5 percent to count, and that is held against twice its area on a screen 2 by 2, so it is about 1 percent. The console help says "X% of the screen" for both.

## An eye that is nowhere

A wall's inside is in no part of the map that has a list of what can be seen from it. The engine then marks the whole world to be drawn and leaves the list as the last place left it (`0x1801ccd43`). So whatever asks by the list, a lamp's glow (`c_lightglow.cpp:205`), goes by the last view that stood somewhere. That is where the camera was before it entered the wall,
unless the 3D sky is drawn: its view is set up just before the main one (`viewrender.cpp:4901`), so the list is the sky's little room's, from which no lamp is seen. A recording that begins in the wall
has no glows at all.
