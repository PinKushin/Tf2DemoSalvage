# Does the walk ahead of a demo slow the frame while it runs? (B1218)

## Observation

A thread of its own plays the whole demo ahead of playback for rewind and seeks (D284). In a kernel capture of playback it kept a processor busy for the whole 41 seconds (2026-12-28-frame-cost-breakdown.md's captures). Whether the frame pays for that is not known.

## Question

Is a mean frame shorter when the walk is not running than while it runs, by more than runs of one kind differ?

## Method

`tf2demoview <demo> --tick <n> --first-person --measure 15 +fps_max 0` with `TF2VIEW_AUTOPLAY=1`, the window off the screen, each run under the machine's exclusive lock. The demos: `20171113_2240_cp_badlands_red_blu.dem` from tick 20000 and
`demostf-cp_process_f12-2026-08-08-2207.dem` from tick 30000. *Walking* is the viewer as it is. *Held* is the same build with a switch that is never committed: the walk stops, its thread asleep, once it is 1,200 ticks past the start, beyond where the measurement ends. That stands for a walk that has finished, without the
minutes a whole demo takes; what it does not show is the memory the finished walk's snapshots hold. Three rounds, the order turned round each time.

## Control

The three runs of one kind. And the viewer says, when it holds the walk, at which tick it did.

## Environment

The owner's machine, a Debug build of `fix/b1217-frame-cost` on `ab8efd74d` with the switch.

## Result

The load beside the runs was not recorded. Mean frame, each round in the order it ran; every held run said at which tick it held, 31200 or 21200:

| round | stv walking | stv held | pov walking | pov held |
|---|---|---|---|---|
| 1 (walking first) | 11.13 ms | 9.94 ms | 5.05 ms | 4.54 ms |
| 2 (held first) | 14.26 ms | 11.28 ms | 5.25 ms | 5.70 ms |
| 3 (walking first) | 11.63 ms | 10.42 ms | 5.02 ms | 5.63 ms |
| mean | 12.34 ms | 10.55 ms | 5.11 ms | 5.29 ms |

## Verdict

Not shown. In the player's demo the held walk is no faster. In the SourceTV demo it was faster in all three rounds, by 1.8 ms on the mean, but its walking runs differ by 3.1 ms among themselves and the slowest held run is slower than the fastest walking one. So a cost there is possible and three rounds do not settle it.
