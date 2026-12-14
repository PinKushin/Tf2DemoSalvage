# B938 — the model decals' replay once it holds its own main sequence (2026-12-14)

## Observation

The replay of z1800's seek to 20000 spends 97.4% of its 48.1 s in `EntityModelSet.ActivityBegan`, because a
players-only show writes no main-sequence entry and so re-rolls on every replayed tick
(`docs/measurements/2026-12-14-b938-decal-replay-profile.md`). The branch now keeps the replay's own entry
(`_replaySequences`), read only by players-only shows.

## Question

How long does the replay take with the change, and does it land the same decals?

## Prediction

The replay's `in N ms` falls below 5,000 ms (from 43,428 and 48,107 on the base), with 834 posed ticks from 18374.
Falsified if it is 5,000 ms or more. The `model decals:` line's held count is within the base's 67-75, and the
`static prop decals by tick 20000:` line reads 868 prop hits due, 91 props and 9 entities decaled and 30 refused, as
on the base (its player count varied there, 11 and 13, with the held count).

## Method

- Tree: branch `fix/b938-decal-replay`, the fix's commit, Debug build.
- `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --first-person --measure 60 +fps_max 0`, under
  `run-exclusive.ps1`, twice.
- Read the `model decals: a seek to 20000` line, the `static prop decals by tick 20000:` line and the slow frame that
  holds the replay from each run's log.

## Control

The same lines from the base's two runs, the profile record's and the 18:19 run's: replays of 43,428 and 48,107 ms,
67 and 75 held. Each run's replay must report 834 posed ticks from 18374, or its workload is not the base's.

## Result

Two runs at 18:48 and 18:51 on `5527587fa`, nothing else holding the lock. From each run's log:

| run | replay | building | posed | held | static prop decals line |
|---|---|---|---|---|---|
| base 18:19 (`36d702238`) | 43,428 ms | 42,659 | 834 from 18374 | 75 | 868 due, 91 props, 9 entities, 30 refused, 11 player |
| base 18:32 (profile) | 48,107 ms | 47,352 | 834 from 18374 | 67 | 868 due, 91 props, 9 entities, 30 refused, 13 player |
| fix 18:48 | 1,211 ms | 434 | 834 from 18374 | 67 | 868 due, 91 props, 9 entities, 30 refused, 13 player |
| fix 18:51 | 1,200 ms | 427 | 834 from 18374 | 67 | 868 due, 91 props, 9 entities, 30 refused, 13 player |

Raw lines, run 18:48:

- `model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 1211 ms (lookback 158, skipped
  ticks 17, building 434, posing 249 of which simulate 134, bones 3, skin 0; the rest placing decals); 67 held`
- `SLOW FRAME 3734 ms: sound 165.1, camera 736.9, project 0, advance 2416.8, capture 0, hud 415.6, draw 0; unaccounted 0 ms; gc 278/50/0 paused 992 ms`

Run 18:51: `… in 1200 ms (lookback 133, skipped ticks 21, building 427, posing 245 …); 67 held`, and
`SLOW FRAME 3270 ms: … advance 2371 …; gc 255/44/0 paused 876 ms`.

The window thread's longest silence around the landing fell from 45,201 and 51,705 ms to 3,735 and 3,270 ms. Each fix
run still has a slow frame later in playback (1,909 ms at 18:50:19, 3,098 ms at 18:52:25, all `advance`), which the
base runs' logs were not read for; it is outside this question.

## Verdict

**Confirmed**: the replay takes 1,200-1,211 ms, below the predicted 5,000 and from 43,428-48,107 on the base, over the
same 834 posed ticks from 18374. `building` fell from 42,659-47,352 to 427-434 ms. The held count, 67, is inside the
base's 67-75, and the static prop decals line matches the base's 18:32 run in every count. Where the base's two runs
differ (75 and 67 held, 11 and 13 players) is not explained, so the decals' equality is to one base run, not to a
single base answer.
