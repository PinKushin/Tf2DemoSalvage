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
