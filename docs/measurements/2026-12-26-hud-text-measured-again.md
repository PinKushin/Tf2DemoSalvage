# What measuring a HUD text again at each `SetFont` costs, and what another HUD takes to begin

## Observation

Review 2 of B1060: `VguiTextImage.Font` now has its text measured again whenever it is set, the same font too, as `TextImage::SetFont` does (`TextImage.cpp:289-293`). A panel that sets its font every frame
pays for that every frame. Nobody has measured it. Nor what the frame after a HUD is picked from the menu takes (B1062).

## Question

1. Does a played frame of f12 in first person take longer, in the `hud` phase or whole, than before the branch's reviews?
2. How long is the frame that begins another HUD?

## Method

1. `78682c7a1` (before) against the branch's head (after), a Release build of each in its own worktree, four runs a side in turn, off screen:
   `TF2VIEW_AUTOPLAY=1 TF2VIEW_NO_CONFIGS=1 TF2VIEW_WINDOW_POS=-3000,100 tf2demoview demostf-cp_process_f12-2026-08-08-2207.dem --tick 26900 --first-person --measure 15 +fps_max 0`,
   the `hud` phase's mean, the frame's mean and the bytes a frame.
2. The viewer's own line, `another hud begun and drawn in … ms`, from a snakewater match with a second HUD picked from the menu, once.

## Control

The two builds report their own commits' behavior: only the later one has the line of question 2. The runs alternate, so a load that comes and goes falls on both; a difference counts only if it is larger than
the runs of one side differ among themselves.

## Environment

The development machine with other agents building and testing on it: the processor at 100% before the runs and 94% after. Viewport 984x551 for question 1, 1004x691 for question 2. Release builds of
`78682c7a1` and `230089ffd`.

## Result

1. Four runs a side in turn, means over 15 seconds of playback:

| run | before: frame, `hud`, a frame's bytes | after |
|---|---|---|
| 1 | 38.67 ms, 0.38 ms, 1.11 MB | 11.52 ms, 0.23 ms, 1.21 MB |
| 2 | 25.79 ms, 0.45 ms, 1.16 MB | 11.79 ms, 0.24 ms, 1.26 MB |
| 3 | 12.12 ms, 0.24 ms, 1.22 MB | 17.51 ms, 0.35 ms, 1.21 MB |
| 4 | 16.17 ms, 0.31 ms, 1.20 MB | 12.79 ms, 0.36 ms, 1.23 MB |

The best `hud` of each side is 0.24 ms before and 0.23 ms after.

2. One pick at tick 2982: 5,280 ms, of which the HUD's pre-roll, 667 ticks, 4,288 ms. The same log's opening seek took 5,013 ms for as many ticks.

## Verdict

1. No cost shows: the two sides overlap, and one side's runs differ by 0.2 ms in `hud`, so anything under that would not be seen here. The whole frame's means say nothing, on a machine this busy.
2. Another HUD takes a seek's time, in one frame: the picture stands still for it. Under a second is the HUD's own beginning. On a machine at rest it was not timed.
