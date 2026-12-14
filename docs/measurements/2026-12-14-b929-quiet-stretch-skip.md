# B929: skipping a settled variable's quiet stretches in the floor's replay

## Observation

B929 (`docs/RISKS.md`) filed the cost of a cold pruned-floor memo key: it replays every frame forward from its seed,
up to about 23,000 frames back on `rgl-pug-2026-08-10-pov`, and a settled variable at rest asked `Listed` on each
(`docs/measurements/2026-12-07-b920-port-linear-floor-memo.md`). That record's last table ("After the merge review's
fixes", rounds 1-3) has the range below at 354.6-369.3 ms with a slowest sample of 25.7-26.2 ms. The floor-memo
record's own Observation and Prediction give main at 210-281 ms and 15.0-23.2 ms, which are the Result table of
`docs/measurements/2026-12-07-b920-port-latch-cut-cost.md` with its warm round; rounds 1-3 alone are 210-281 ms and
15.7-23.2 ms.

## Change tried

Branch `fix/b929-pruned-floor-cost`, `7a1244f6b` (code) to `53c087fa0` (tests and an overflow guard), not merged. On a
stretch of frames the history receives nothing in, no latch prunes, no flush moves the live entries, and a frame off
the list never runs `Interpolate`'s prune (`interpolatedvar.h:1057`), so those frames replay nothing.
`IPruneCuts.UnlistedFrom` named the first frame from which no frame to the stretch's end is listed (the frame after
`SettleFrame` from the arming latch; never the cycle), and `LinearStart` skipped from there to the stretch's end on
stretches of nine frames or more. Two property tests compare every floor with the frame-by-frame replay (one
through the test's own cuts, one through the track's answer) and a third checks the track's answer against `Listed`;
the branch's review round reported no inexact floor (its commit messages; not re-checked here).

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
timeline, one run after the other, not interleaved. The branch ran twice: first on `7a1244f6b` while test builds ran
beside it, then alone on `53c087fa0`, whose production code differs only in the overflow guard. Both are reported.

**The instrument is not 2026-12-07's**: the restored probe drops the lead report, and the catch-up (every round's first sample,
a seek from the start) took 104-138 s today against 634-645 s then (the floor-memo record's last table; main's was
604.6-669.7 s in the latch-cut-cost record), so a figure compared across the two days is
compared across a changed workload as well as a changed tree.

## Control

Latch cuts above the target, floors asked and floors replayed: 17,567, 17,587 and 6,400 in every round of all three runs, the
2026-12-07 record's, so all sampled the same frames and asked the same floors.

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
| branch `7a1244f6b`, beside builds | warm | 106.0 / 241.4 / 5,531.2 / 20,674.4 us | 268.6 ms | 656,250 |
| | 1 | 83.2 / 199.0 / 5,051.7 / 19,907.4 us | 229.5 ms | 656,250 |
| | 2 | 82.5 / 207.7 / 10,219.0 / 21,853.3 us | 318.8 ms | 656,250 |
| | 3 | 91.3 / 302.4 / 9,944.5 / 40,548.7 us | 399.7 ms | 656,250 |

## Verdict

**Falsified** by the prediction's own test: fewer frames were replayed, as predicted, but the totals and slowest
samples are not below every base round's, and
**inconclusive** on whether the skip saves time at all (*measured*, rounds 1-3 unless said). The skip removes 319,732 of 975,982 frames
replayed (a third; *arithmetic*), but no fall in time is resolved. The run alone has totals of 328.4-397.5 ms against
the base's 303.6-337.0, medians of 84.3-101.0 us against 78.2-84.3, and slowest samples of 19.4-29.8 ms against
19.0-20.9. The run beside builds has totals of 229.5-399.7 ms and slowest samples of 19.9-40.5 ms, and round 1's 229.5 (with the warm round's 268.6) sits below every base round: a run with
contention would be expected to read slower, and why it read faster is not known. So the branch's two runs span
229.5-399.7 ms, and one base run spans 303.6-337.0. A difference of the size a third fewer replayed frames could make
is inside that run-to-run spread, so this measurement cannot say whether the skip saves time or costs it. The asks the
skip adds (`SettleFrame` through the stretch's end, once a stretch) may cost about what they save (*interpolated*, not
separated). A code change that cannot be shown to pay is not merged.

Also *measured*: the base's slowest sample, 19.0-20.9 ms, is inside main's 2026-12-07 rounds 1-3 spread of 15.7-23.2 ms, and its
total, 303.6-337.0 ms, is still above main's 210-281. The two days differ in tree and in workload (Method), so what
made the slowest sample fall is not identified.
