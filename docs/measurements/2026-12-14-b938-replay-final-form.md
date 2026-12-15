# B938 — the decal replay in the form that merges (2026-12-14)

## Observation

Review 2 (`dbccda848`) made a replay's first tick scan its gap from the drawn frame too. The last measured form was
`9f29156ea`, 1,307 ms (`docs/measurements/2026-12-14-b938-replay-scans-its-gaps.md`); `dbccda848` is unmeasured.

## Question

What does the replay of z1800's seek to 20000 cost in the form that merges, and does it land the same decals?

## Prediction

Below 2,000 ms over 834 posed ticks from 18374, 67 held, and the static prop decals line 868, 91, 9, 30, 13, as the
second form's. Falsified at 2,000 ms or more.

## Method

`TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --first-person --measure 60 +fps_max 0` on the branch head (code
as `dbccda848`), Debug, after a build reporting 0 errors, under `run-exclusive.ps1`, once.

## Control

The second form's run, 1,307 ms and 67 held. The run must report 834 posed ticks from 18374.

## Result

## Verdict
