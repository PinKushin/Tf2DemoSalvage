# B920 port: the pruned floor replayed forward, once per frame

## Observation

`docs/measurements/2026-12-07-b920-port-latch-cut-cost.md` measured the B920 port on `rgl-pug-2026-08-10-pov`, ticks
55000-56000: the median sample 97.1 us against main's 66.7 us, a range 768-782 ms against 210-281 ms, the slowest
sample 108-110 ms against 16-23 ms. 17,587 floors asked and 6,609 replayed a round.

`InterpolatedHistory.PrunedFloor` memoized per `(schedule, variable, cutAt, threshold, generation)`. Since B920 the
threshold includes the packet-clock latch cut, which moves with each arrival, and `cutAt` moves each tick, so most
misses were on a key never seen and ran `StartBefore`, whose `CutBefore` walks frames back from `cutAt` for each
candidate entry.

This commit keys the memo on `(schedule, variable, generation, trim cut)` and replays every frame forward from the
generation's first frame (or a trim's cut), as the engine prunes its one list in place each frame
(`interpolatedvar.h:649`, `:667`, `:1057`). A sample replays only the frames since the last one asked.

## Question

Over the same range, what does sampling cost now, against main?

## Hypothesis

Each tick replays about one new frame per variable, so the branch's cost falls to main's or near it.

## Prediction

Median and slowest sample per round within main's spread measured in the record above (median 63.3-70.9 us,
slowest 15.0-23.2 ms). Falsified if either is above.

## Method

```
pwsh C:/Users/pinku/source/repos/PinKushin/run-exclusive.ps1 -Shared \
  dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- latch-lead <lcor>/rgl-pug-2026-08-10-pov.dem 55000 56000
```

`latch-lead` was deleted in D283 group H. Finding 118, "Group H, probes", gives the git command that restores it.

The probe as in the earlier record. Main is not rerun: its code is unchanged since `7dfaeb5b0`, and its numbers are
the earlier record's, taken the same day on the same machine.

## Control

The latch cuts above the target stay 17,567 a round: a run that counts a different number did not sample the same
frames.

## Environment

The owner's Windows 11 workstation, 2026-12-07, Release, under `run-exclusive.ps1 -Shared`.

## Result

Branch with the forward memo, every cold key replayed from its generation's first frame (or a trim's cut), four rounds
of 1000 samples after the catch-up:

| round | median / p90 / p99 / max | total | frames replayed after the catch-up |
|---|---|---|---|
| warm | 78.4 / 251.1 / 73,462 / 597,924 us | 3,377.0 ms | 5,829,179 |
| 1 | 78.1 / 261.6 / 74,232 / 598,129 us | 3,434.6 ms | 5,829,179 |
| 2 | 75.6 / 250.7 / 74,716 / 595,715 us | 3,389.2 ms | 5,829,179 |
| 3 | 76.5 / 230.7 / 74,850 / 617,804 us | 3,433.2 ms | 5,829,179 |

Catch-up 614.1-625.2 s; timeline build 125.0-125.8 s.

**Control: moved.** Every round counted 17,563 latch cuts above the target, 17,583 floors asked and 6,398 replayed,
against 17,567, 17,587 and 6,609 in the earlier record. Something the floor decides changed what later samples asked.

## Verdict

**Falsified.** The median fell below the earlier branch's (about 77 us against 97 us) but stays above main's spread,
and the slowest sample is 600 ms against main's 23 ms. The cause is in the frames count: a key first asked inside the
range replays its whole generation, tens of thousands of frames, where the old memo walked back from a bounded frame.

## Second attempt: a cold key starts at the furthest-aiming frame

### Change

A cold key's memo starts at `FloorQueryAt`'s furthest-aiming frame and its cut (`InterpolatedHistory.FloorSeed`), from
the list the old backward walk finds there (`StartBefore` with `CutBefore`), then replays forward and is kept. The key
stays free of the seed, so a later tick extends it. `PrunedFloor_SeededAtTheFurthestFrame_EqualsTheWholeReplay` holds
the seeded memo equal to a whole-generation replay on 200 histories whose delay steps up.

### Prediction

Median and slowest sample within main's spread (median 63.3-70.9 us, slowest 15.0-23.2 ms). The control returns to
17,567 latch cuts if the first attempt's change in it came from the whole-generation replay; if it stays at 17,563,
the old memo's floors differed from the engine's on this demo, and the difference is reported.

### Result

| round | median / p90 / p99 / max | total | frames replayed after the catch-up |
|---|---|---|---|
| warm | 93.6 / 274.1 / 15,052 / 107,690 us | 676.3 ms | 975,982 |
| 1 | 84.0 / 257.8 / 14,481 / 103,821 us | 643.3 ms | 975,982 |
| 2 | 89.0 / 268.5 / 14,608 / 107,089 us | 664.7 ms | 975,982 |
| 3 | 88.2 / 257.0 / 14,631 / 106,249 us | 652.8 ms | 975,982 |

**Control**: 17,567 latch cuts, 17,587 floors asked, 6,400 replayed every round: the earlier record's cuts and asks.

### Verdict

**Falsified.** The slowest sample stays at about 105 ms. The first attempt's control (17,563) is not explained by this
run and is not pursued: that code is gone, and the instrumented run below holds this one equal to a whole replay.

## Instrumented run (no prediction; a diagnosis)

Two temporary instruments, removed before the commit: for the slowest sample, the keys made cold, the frames replayed
forward and the frames the cold start walked back; and in the warm round, every seeded floor compared with a
whole-generation replay under a fresh key.

- **Seed mismatches: 0** of 17,587 floors asked in the warm round. The seeded memo answers the whole replay on this demo.
- The slowest sample (111.5 ms at 55258): 14 cold keys, 323,354 frames forward, 1,979 back. A seed's furthest-aiming
  frame lies about 23,000 frames back, and each replayed frame asked `Listed`, the costly question, before knowing
  whether its prune would remove anything.

## Third attempt: `Listed` asked only when the prune would remove something

### Change

`Replay` computes the listed prune first and asks whether the frame interpolated the variable only when the prune would
remove an entry. The answer is unchanged; the order of two pure questions is.

### Prediction

Median and slowest sample within main's spread, as above.

### Result

The warm round still carried the seed check, so its numbers are not comparable; it counted 0 mismatches again.

| round | median / p90 / p99 / max | total | slowest sample |
|---|---|---|---|
| 1 | 89.5 / 308.1 / 11,769 / 30,702 us | 399.3 ms | 41 cold keys, 223,163 frames forward, 6,772 back |
| 2 | 84.7 / 266.5 / 11,436 / 28,555 us | 367.5 ms | the same |
| 3 | 86.2 / 264.5 / 11,215 / 28,398 us | 367.8 ms | the same |

Control: 17,567 latch cuts, 17,587 floors asked, 6,400 replayed every round.

### Verdict

**Falsified, narrowly.** The slowest sample fell from about 110 ms to 28-31 ms, against main's 15-23 ms; the range costs
368-399 ms against 210-281 ms, and the median 85-90 us against 63-71 us. What remains is the forward replay of cold keys
from a furthest-aiming frame far back, which main never ran on this range because it asked no floor here. Filed in
`docs/RISKS.md` as B929 with these numbers.

### After the merge review's fixes (2026-12-07)

The four-seat review changed `LinearStart`: an ask before a memo's origin now replaces the memo with one from its own
seed (it was answered and not kept), and the second look re-checks the memo's end under the lock. Re-run on the same
command, range and demo, so forward playback is what it measures, not the rewind the change is for:

| round | median / p90 / p99 / max | total | catch-up |
|---|---|---|---|
| warm | 113.6 / 365.2 / 12,273 / 30,557 us | 443.5 ms | 633.7 s |
| 1 | 85.5 / 282.1 / 11,457 / 26,152 us | 369.3 ms | 641.9 s |
| 2 | 86.1 / 267.0 / 10,635 / 25,739 us | 357.9 ms | 645.2 s |
| 3 | 85.1 / 263.6 / 10,546 / 25,694 us | 354.6 ms | 636.3 s |

Control unchanged: 17,567 latch cuts, 17,587 floors asked, 6,400 replayed; 975,982 frames replayed in each catch-up.
Forward cost is the same within the run-to-run spread. The rewind's cost was not measured: the probe plays forward only.
