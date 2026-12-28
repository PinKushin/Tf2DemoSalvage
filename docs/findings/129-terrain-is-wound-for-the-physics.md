# Terrain is wound for the physics, not for the eye

B1208, 2026-12-28. It took four and a half months to see.

A triangle has a front and a back, told by whether its corners run clockwise on the screen. TF2 draws a wall's front alone (*read*:
`MATERIAL_CULLMODE_CCW`, "culls polygons with counterclockwise winding", `imaterialsystem.h:180`), so a camera that ends up inside a wall
looks out through it.

## The wrong turn

On 2026-08-12 (B41) the viewer first culled backs, and all the hills of a map vanished. The conclusion was that the map's triangles could
not be trusted, and the cull was taken off for the whole world. Every wall and floor has been drawn from both sides since.

It was only ever the terrain. *Read*: a hill is a bent grid, and `DisplacementTesselation.Build` makes its triangles the way vbsp hands them
to the physics engine, which counts corners the other way round. The renderer took the same list.

## What settled it

*Measured* on three maps (`WorldWindingConformanceTests`): of some 112,000 brush triangles every one runs clockwise as seen from its surface's side,
and of some 64,000 terrain triangles all but 133 ran the other way; those are grids folded over themselves in the map's own data. Slivers under a quarter of a unit high are passed over; rounding turns some of them.

So the terrain is turned round where the drawn world is built, and the cull is back, `$nocull` materials excepted. *Seen* beside TF2, from
inside a building of `koth_overcast_final`: the same view of the square, where the viewer had shown bricks.

## What it cost meanwhile

Two faults had been put right one at a time without the question behind them: a sign that read mirrored through its own silo (B135), and
2fort's river drawn in the color of its underside (B657). Each got a cull of its own. A cure that is needed three times is a cause not yet found.
