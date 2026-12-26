# What one physics environment, copied with the client, costs

## Observation

Exploratory runs of B1037's branch on `cppl_gavle`, the installed map with the most loose props (61), held several hundred megabytes more than its base and paused for the
collector more often. They were run before this file existed, from a script the measurement gate does not look into, so no figure of theirs is used here or anywhere. They led
to two changes on the branch: a level makes its environment once and copies it for each client, and a map's object makes its lists when they are first used.

## Question

With both changes: what does a frame cost on that map, and on a match with corpses, against the base; how much more is held; and what does one copy of the environment cost?

## Method

The viewer's own `--measure`, which counts 15 seconds of playback, two runs a side, turn about, base first:

    TF2VIEW_AUTOPLAY=1 tf2demoview.exe <demo> --tick <n> --measure 15 +fps_max 0

- gavle: no demo of the map is at hand. The demo is `b1023heavy`, recorded on itemtest, with `cppl_gavle` written over the map's name in its header, from tick 500, watched from
  `TF2VIEW_CAMERA="-2200 -1200 250 15 0"`. Its players walk where that map has no floor, so it says what the props cost and nothing of a match.
- granary: `20130518_0313_cp_granary_blu_blu`, `--tick 20000 --first-person`. 44 loose props, and corpses.

`physics-copy <map>` for one copy and for making an environment, on `cp_snakewater_final1` and `cppl_gavle`.

## Control

- The base's cost line must say 0 steps on gavle, where nobody dies, and the branch's 1 a frame or so: the props are there on one side alone.
- The ticks each run covers must be near 1000, or it measured something else than 15 seconds of play.

## Environment

Windows 11, 12 logical processors. Base `4dc1d6fb2`; branch `224238934` with the two changes above, committed after this. Debug builds, window 984x551. Other work runs on the machine, so
the processor's load is noted before each run, and a pair with unlike loads says little.

## Result

## Verdict
