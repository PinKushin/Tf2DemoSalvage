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

## Verdict

With the final code on a quiet machine no cost is seen, inside a spread of about 4 ms. The branch was slower in all four pairs of the first two sittings, by 4.5
to 14 ms. The load was uneven or not recorded there and the code was the one before, and these runs do not say which of the two made it. A window full of
syringes in flight has not been measured.
