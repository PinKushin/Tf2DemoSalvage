# What the minigun's and flamethrower's client halves cost a frame

B1023, 2026-12-25. Debug build of `6845badfb` (the branch, B1025 merged) against `b7a280fda` (main), in turn, three pairs, under one hold of the
machine-wide lock. `Demo1_117000_HeavyKritz`, first person, from tick 2276, 10 seconds of playback:

`TF2VIEW_AUTOPLAY=1 tf2demoview Demo1_117000_HeavyKritz.dem --tick 2276 --first-person --measure 10 +fps_max 0`

The recorder's minigun fires for the whole stretch and one pyro's flame comes and goes: up to 6 `new_flame` effects in a census, the weapon's own and the
manager's, the last ones fading. No demo at hand has several of each firing at once, so several is not measured.

| pair | main, mean ms a frame | branch, mean ms a frame |
|---|---|---|
| 1 | 18.16 | 11.92 |
| 2 | 13.33 | 14.38 |
| 3 | 14.64 | 14.09 |

**No cost found, and no limit on one either.** The same build differs by up to 4.8 ms between runs (the machine was in use), so a cost of a
millisecond would not show here. The parts of the frame that this change adds to (`bursts/dispatches`, `bursts/players` and `bursts/step`) sum to 1.57, 1.01 and
1.09 ms on main and 1.06, 1.35 and 1.20 ms on the branch.

## Again after review 2, on the merged branch

2026-12-26, the same command, Debug builds of `99d7a72bb` (the branch, main merged) and `4dc1d6fb2` (that main), in the order main, branch, branch, main,
main, branch, and again from tick 15600, where rockets explode. **The machine was never quiet**: other agents' builds and films took 23 to 98 % of the
processor, sampled beside each run's last twelve seconds. "Bursts" is the whole step of the particle effects, which holds everything this branch adds.

| tick | build | others' load | mean ms a frame | bursts, ms |
|---|---|---|---|---|
| 2276 | main | 94 % | 36.20 | 3.95 |
| 2276 | branch | 41 % | 14.78 | 0.79 |
| 2276 | branch | 75 % | 28.67 | 2.86 |
| 2276 | main | 98 % | 74.30 | 14.85 |
| 2276 | main | 47 % | 15.78 | 0.81 |
| 2276 | branch | 91 % | 41.48 | 3.93 |
| 15600 | main | 66 % | 11.67 | 2.15 |
| 15600 | branch | 54 % | 8.64 | 0.80 |
| 15600 | branch | 74 % | 15.88 | 3.54 |
| 15600 | main | 54 % | 7.99 | 0.80 |
| 15600 | main | 47 % | 7.23 | 0.64 |
| 15600 | branch | 23 % | 5.86 | 0.53 |

**The frame follows the others' load and not the build.** Where the loads are nearest, the bursts are the same: 0.79 beside 0.81 ms at tick 2276 (41 and 47 %),
0.80 beside 0.80 ms at tick 15600 (54 and 54 %). The whole frame of that last pair is 0.65 ms longer on the branch, which one pair under load cannot tell
from chance. So still no cost found, and a cost below a millisecond is not ruled out.
