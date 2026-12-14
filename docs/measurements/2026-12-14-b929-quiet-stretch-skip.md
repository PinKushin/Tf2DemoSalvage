# B929: skipping a settled variable's quiet stretches in the floor's replay

## Observation

B929 (`docs/RISKS.md`) filed the cost of a cold pruned-floor memo key: it replays every frame forward from its seed,
up to about 23,000 frames back on `rgl-pug-2026-08-10-pov`, and a settled variable at rest asked `Listed` on each
(`docs/measurements/2026-12-07-b920-port-linear-floor-memo.md`). On 2026-12-07 the range below cost 355-369 ms with a
slowest sample of 26-31 ms, against main's 210-281 ms and 15-23 ms.

## Change tried

Branch `fix/b929-pruned-floor-cost`, `7a1244f6b` (code) to `53c087fa0` (tests and an overflow guard), not merged. On a
stretch of frames the history receives nothing in, no latch prunes, no flush moves the live entries, and a frame off
the list never runs `Interpolate`'s prune (`interpolatedvar.h:1057`), so those frames replay nothing.
`IPruneCuts.UnlistedFrom` named the first frame from which no frame to the stretch's end is listed (the frame after
`SettleFrame` from the arming latch; never the cycle), and `LinearStart` skipped from there to the stretch's end on
stretches of nine frames or more. Four review seats found it exact; the tests compared every floor with the
frame-by-frame replay.

## Question

Does sampling the range cost less with the skip, against the same day's base?

## Prediction

Fewer frames replayed after the catch-up, and a lower total and slowest sample per round. Falsified if the totals and
slowest samples are not below the base's.

## Method

`latch-lead` (deleted in D283 group H; restored untracked from `3619572f7^:tools/Tf2DemoSalvage.Probe/Probes/LatchLeadProbe.cs`
with its lead report removed, and deleted again after), Release, under `run-exclusive.ps1 -Shared`:

```
dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- latch-lead <lcor>/rgl-pug-2026-08-10-pov.dem 55000 56000
```

Base `36d702238` (the D283 merge branch after B935) and the branch, each four rounds of 1000 samples on a freshly built
timeline. The branch's first run (`7a1244f6b`) shared the machine with test builds and is not used for time; it was
re-run alone on `53c087fa0`, whose production code differs only in the overflow guard.

## Control

Latch cuts above the target, floors asked and floors replayed: 17,567, 17,587 and 6,400 in every round of both, the
2026-12-07 record's, so both sampled the same frames and asked the same floors.

## Environment

The owner's Windows 11 workstation, 2026-12-14, Release.

## Result

| run | round | median / p90 / p99 / max | total | frames replayed after the catch-up |
|---|---|---|---|---|
| base `36d702238` | warm | 99.6 / 256.1 / 10,449.5 / 20,867.5 us | 356.4 ms | 975,982 |
| | 1 | 78.2 / 214.7 / 9,510.8 / 19,369.6 us | 303.6 ms | 975,982 |
| | 2 | 84.1 / 212.1 / 9,712.9 / 20,887.1 us | 337.0 ms | 975,982 |
| | 3 | 84.3 / 210.1 / 9,883.0 / 19,008.7 us | 326.6 ms | 975,982 |
| branch `53c087fa0`, alone | warm | 101.6 / 257.6 / 13,060.7 / 20,568.0 us | 370.4 ms | 656,250 |
| | 1 | 84.3 / 216.6 / 10,355.3 / 20,332.8 us | 344.2 ms | 656,250 |
| | 2 | 88.5 / 248.2 / 9,677.3 / 19,386.7 us | 328.4 ms | 656,250 |
| | 3 | 101.0 / 294.2 / 11,067.9 / 29,761.1 us | 397.5 ms | 656,250 |

## Verdict

**Falsified.** The skip removes 319,732 of 975,982 frames replayed (a third, arithmetic), and the time does not fall:
the branch's totals are 328-398 ms against the base's 304-356, its medians 84-101 us against 78-84, its slowest samples
19.4-29.8 ms against 19.0-20.9. So the replayed frames are no longer where the range's time goes. The asks the skip adds
(`SettleFrame` through the stretch's end, once a stretch) may cost about what they save; not separated.

Also measured: the base's slowest sample, 19.0-20.9 ms, is inside main's 2026-12-07 spread of 15-23 ms, where B929's
record had 26-31 ms on that day's branch; its total, 304-356 ms, is still above main's 210-281. What made the slowest
sample fall between 2026-12-07 and today is not identified.
