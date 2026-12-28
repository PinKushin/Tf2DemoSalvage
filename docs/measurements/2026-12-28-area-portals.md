# What asking the area portals saves a frame (B1214)

## Observation

Since B1214 the viewer culls by the map's area portals in the recorder's own view, as TF2 does. An exploratory run by the author, the same day, was made before this file, from inside a script the hook does not see; it showed fewer draws and
no faster frame. Its figures are not quoted.

## Question

How much shorter is a mean frame of a player's match demo with the portals asked than without, and how many draws and how much processor time do the world's and the models' passes save?

## Method

`tf2demoview 20171113_2240_cp_badlands_red_blu.dem --tick 20000 --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1` and the window off the screen, the whole output kept. *On* is that; *off* adds `+sv_cheats 1 +r_portalsopenall 1`, in the same
build. One cold run thrown away, then on, off, off, on, on, off, each under the machine's exclusive lock. The mean frame is the seconds reported over the frames in them; the passes are the closing table's.

## Control

The three runs of one setting: a difference between the settings counts only when it is larger than those differ by among themselves. And *off* must report more model draws than *on*, or the switch did nothing.

## Environment

The owner's machine, a Debug build of this commit, the viewer's own size for this command.

## Result

## Verdict
