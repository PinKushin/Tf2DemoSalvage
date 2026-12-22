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

Run started 19:45 on `08d7ee8e6` (code as `dbccda848`), after a build reporting 0 errors, nothing else holding the lock:

- `model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 1206 ms (lookback 150, skipped
  ticks 17, building 434, posing 234 of which simulate 126, bones 1, skin 0; the rest placing decals); 67 held`
- `static prop decals by tick 20000: 868 prop hits due, 91 props and 9 entities decaled, 67 model decals held in all;
  refused 30 took no triangle; 13 player or no decal material`

## Verdict

**Confirmed**: 1,206 ms, below 2,000, over the same 834 posed ticks from 18374, with 67 held and the second form's
static prop decal counts.
