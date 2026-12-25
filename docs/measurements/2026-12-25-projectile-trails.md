# What every projectile's trail costs a frame

## Observation

B1025 gives every projectile the effects TF2's client starts on it. A sticky trap is many of them at once, and a sticky lives for minutes.

## Question

What do they add to a played frame, and to the frame a seek lands on?

## Method

`20210804_1932_cp_snakewater_final1_red_blu.dem` holds up to 17 pipebombs at once between ticks 24406 and 24825, the most in that demo, counted in its
decompiled trace. `TF2VIEW_AUTOPLAY=1 tf2demoview <demo> --tick 24200 --first-person --measure 12 +fps_max 0`, Debug, 984 by 551, run as
main, branch, main, branch. The seek is `--tick 24464 --shot`, once each, read from the log line the landing writes.

## Control

Main's two runs against each other: 8.10 and 8.33 ms a frame, and 1.44 and 1.54 ms in the three particle parts added below.

## Environment

The owner's machine, Windows 11, with the desktop's other programs open; the machine's load was not recorded. Main is `823be8214`, which has the same
code as main's merge of B945; the branch is `1720198bf`.

## Result

| | main | branch |
|---|---|---|
| mean frame | 8.10, 8.33 ms | 8.41, 9.34 ms |
| particles: `trails` + `bursts` + `build` | 1.44, 1.54 ms | 1.63, 1.79 ms |
| effects alive a frame | 30.7, 30.4 | 38.8, 39.0 |
| effects stepped a frame | 24.8, 24.5 | 32.9, 33.2 |
| the seek's landing, its effects stepped | 171.1 ms | 172.0 ms |

The branch's second run was slower in every phase, sound and the host's step among them, and had one 117 ms frame.

A landing on an old trap, added after review: tick 23750 of the same demo has 15 pipebombs, 14 of them older than 400 ticks and the oldest 1182 (from
the trace). A trail replays from its own tick whatever its age. Main and the branch alternated, three times each, with review 2's code, while another
agent's builds and probes ran on the machine:

| | main | branch |
|---|---|---|
| the landing's effects stepped | 168.1, 199.8, 204.1 ms | 271.5, 250.9, 199.4 ms |
| every tick before the landing, played and posed | 4671, 3777, 3367 ms | 4584, 3911, 4862 ms |

A single pair the same day, with review 1's code, read 177.9 ms on main and 178.8 ms on the branch for the effects.

Both sides play the same 667 ticks before the landing, the HUD's reach, so keeping projectiles for 267 ticks adds none where there is a HUD.
The three longest replays are other effects on both: an ornament's smash, a wall blast and rocket jumps' smoke.

## Verdict

About eight more effects a frame, and about 0.2 ms for them, of 8. At tick 24464 the
seek's landing cost the same. On the old trap the branch's effects took about 50 ms more on average, in a seek of 3.5 to 5 seconds; the runs differ
among themselves by as much, so that is neither a cost found nor a limit on one. The whole
frame's difference is not read from these runs, whose spread is as large.
