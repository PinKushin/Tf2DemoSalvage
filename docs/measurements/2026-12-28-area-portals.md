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

Commit `ebc231f5c`. The load beside the runs was not recorded; other agents' shared builds and tests waited while each ran, by the lock. The first, cold (7.69 ms), is thrown away as the Method says. In order, each over 13 reports of a second:

| run | frames | mean frame | world: draws | CPU | GPU | models: draws | CPU | GPU | all passes, CPU |
|---|---|---|---|---|---|---|---|---|---|
| on | 2467 | 5.27 ms | 205.6 | 0.159 ms | 0.219 ms | 76.2 | 0.635 ms | 0.260 ms | 1.396 ms |
| off | 2188 | 5.94 ms | 228.2 | 0.196 ms | 0.224 ms | 92.5 | 0.812 ms | 0.329 ms | 1.712 ms |
| off | 2528 | 5.14 ms | 229.5 | 0.168 ms | 0.220 ms | 91.1 | 0.704 ms | 0.296 ms | 1.465 ms |
| on | 2202 | 5.90 ms | 201.4 | 0.185 ms | 0.220 ms | 76.4 | 0.687 ms | 0.260 ms | 1.520 ms |
| on | 2577 | 5.04 ms | 203.8 | 0.162 ms | 0.216 ms | 76.2 | 0.610 ms | 0.247 ms | 1.354 ms |
| off | 2537 | 5.12 ms | 232.2 | 0.166 ms | 0.221 ms | 92.9 | 0.688 ms | 0.298 ms | 1.446 ms |

## Verdict

The frame is not shorter: 5.40 ms on the mean of three either way, where one setting's runs differ by 0.8. A sixth fewer model draws and a ninth fewer world draws, beyond any spread, and about 0.05 ms less for the graphics card in the models' pass. The processor's
time in the passes is lower on the mean, but by no more than runs of one setting differ. It is kept because TF2 does it, not for speed.
