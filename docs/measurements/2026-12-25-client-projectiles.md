# What the projectiles the client makes itself cost a frame

## Observation

B1032 draws syringes, which fly, trace for what they hit and carry a trail each. A medic fires about ten a second.

## Question

What do they add to a played frame while medics are firing?

## Method

`TF2VIEW_AUTOPLAY=1 tf2demoview demostf-koth_product_final-2026-08-07 --tick 9263 --first-person --measure 10 +fps_max 0`, Debug, 984 by 551. Eight pairs in
three sittings, some with the base first and some with the branch. The particle counts are the same log's.

## Control

The base against itself: 17.07 to 24.18 ms a frame over eight runs, and it follows the processor's load.

## Environment

The owner's machine, Windows 11. Another agent was building and testing on it in the first two sittings, and little ran beside the third. The base is
`c9826f631`. The branch is `57972841c` in the first two sittings and `931951fef` in the third; between them, two lookups came to be made only when a shot needs
them.

## Result

In the order they ran, with the processor's load just before each:

| sitting | run | base | branch |
|---|---|---|---|
| 1, load not recorded | 1 | 21.70 ms | 32.13 ms |
| | 2 | 19.70 ms | 33.78 ms |
| 2, busy | 1 | 20.97 ms at 48 % | 25.46 ms at 60 % |
| | 2 | 24.18 ms at 84 % | 32.81 ms at 87 % |
| 3, final code | 1 | 21.70 ms at 11 % | 26.64 ms at 37 % |
| | 2 | 20.80 ms at 17 % | 18.42 ms at 6 % |
| | 3 | 17.07 ms at 4 % | 16.77 ms at 5 % |
| | 4 | 23.59 ms at 37 % | 20.13 ms at 1 % |

The final code with a load under 20 %: base 21.70, 20.80 and 17.07 ms, branch 18.42, 16.77 and 20.13 ms.

Effects alive a frame are 86 to 87 on the base and 123 to 124 on the branch, and steps 55 to 57 against 92. Stepping them takes 1.20 to 1.79 ms on the base
and 1.18 to 1.40 ms on the branch.

**The window is a poor one for flight.** It has 34 to 42 syringe trails alive nearly all through, but few syringes flying; none at tick 9741. Most of those
trails are empty ones that were stopped and not yet let go (B1036).

### With syringes in flight, after review 1

`20130518_0313_cp_granary_blu_blu --tick 33100`, the rest as above: 51 syringes in ten seconds from two medics, the most from two at once in the three demos
counted by tick. The branch is the code of `63ee8efce`, where a stopped trail ends as it empties (B1036). The processor's load was sampled each second *through* the run,
and what is not the viewer's own is given. A pair began only after ten seconds under 25 %, which did not last.

| pair | base | branch |
|---|---|---|
| 1, base first | 6.89 ms, others 36 % | 6.57 ms, others 35 % |
| 2, branch first | 5.66 ms, others 17 % | 7.14 ms, others 34 % |
| 3, base first | 6.71 ms, others 37 % | 7.74 ms, others 51 % |
| 4, branch first | 5.72 ms, others 20 % | 8.14 ms, others 46 % |

The base alone goes from 5.7 ms at 17 to 20 % to 6.8 ms at 36 to 37 %. At a like load, 34 to 37 %, the base is 6.89 and 6.71 ms and the branch 6.57 and
7.14 ms. Effects alive a frame are 35 against 36, and steps 16.6 against 17.5: the idle trails are gone.

Six runs before these, with one load reading taken before each, ranged from 10.50 to 14.73 ms on the base and 12.77 to 25.13 ms on the branch, and are not used: the
machine was at up to 98 % with another agent's builds, and one reading before a run does not say what it ran beside.

## Verdict

*Measured before the recorder's own syringes were each flown twice (`7a1cb20a7`), which is not measured.*

With syringes in flight and a like load, the base's two runs average 6.80 ms and the branch's two 6.86. Two runs a side, which differ among themselves by 0.2 and 0.6 ms,
show no large cost and cannot show a small one: a few tenths of a millisecond would not be seen. The branch was never measured as undisturbed as the base's two
best runs.

The first two sittings' 4.5 to 14 ms was seen once more, in the third's first pair: 4.9 ms, with a load of 37 % before the branch's run and 11 % before the base's.
In the pairs with a like load it was not. The base alone moves with load, by 1.1 ms between 18 and 36 % in the last table; whether load made all of the
earlier difference was not tested.
