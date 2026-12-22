# B920 port: what sampling costs where a latch cuts above the frame's target

## Observation

The B920 port (`fix/b920-on-b891`) makes a latch prune on its packet's clock (`docs/findings/54`, "A latch prunes on the
packet's clock"). Where the packet clock leads the frame clock by more than the extra 0.05 s (3.33 ticks at 66.67 a
second), `ScenePropTrack.TargetFor` asks `LatchCutAbove`, and on a yes computes the pruned floor (`PrunedFloor`) on a
frame that took the plain target on main `7dfaeb5b0`. Part 3 (`271b1aeee`) removed the floor query's per-call
allocation; what the path costs on a real recording that takes it was not measured.

`latch-lead` (this commit's probe) finds such recordings. Each prop keyframe's packet `curtime` less the frame clock at
its arrival, both carried from production:

| demo | keyframes | most lead | ticks with a keyframe leading by more than 3.33 |
|---|---|---|---|
| `rgl-pug-2026-08-10-pov` | 717,136 | 10 at 55421 | 92,874 (14821-143354) |
| `b903_pov` | 194,033 | 10 at 33852 | 37,138 |
| `movement-test-pov-cp_process` | 7,742 | 10 at 195 | 51 |
| `etf2l-12025-pov-2020-07-21` | 594,917 | 6 at 98246 | 7 |
| `hudref-cp_process_f12-2026-10-17-pov` | 451 | 6 at 2822 | 19 |
| `demostf-pl_upward_f12-1491354` (SourceTV) | 507,457 | 1 at 0 | 0 |

The SourceTV recording leads by at most one tick, as its writer keeps the offset constant (finding 106): the
instrument's negative control.

## Question

On `rgl-pug-2026-08-10-pov` over ticks 55000-56000, around its largest lead, does sampling every tick cost more on the
branch than on main, and by how much?

## Hypothesis

More on the branch: frames where a latch cut above the target now walk the arrivals and ask a pruned floor.

## Prediction

The branch's per-round median sample within 1.25 times main's. Falsified if more.

## Method

```
pwsh C:/Users/pinku/source/repos/PinKushin/run-exclusive.ps1 -Shared \
  dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- latch-lead <lcor>/rgl-pug-2026-08-10-pov.dem 55000 56000
```

`latch-lead` was deleted in D283 group H. Finding 118, "Group H, probes", gives the git command that restores it.

The probe builds the timeline afresh each round and calls `DemoTimeline.PropsAt` at every whole tick of the range in
playback order, as the viewer asks once a frame; one warm round, then three, each reported with its median, p90, p99,
max and total, and the round's first sample (the catch-up from the start; see Result) apart. `InterpolatedHistory.CountingCosts` is on in both builds, so both pay the same counting. Main runs the
same probe in a worktree at `7dfaeb5b0`, with the two reads main does not have (the lead table, which needs
`PacketCurtime`, and `LatchCutsAbove`) taken out. Branch then main, back to back.

## Control

`ScenePropTrack.LatchCutsAbove`, counted where `LatchCutAbove` answers yes, printed per round with the floors asked
and replayed: a branch run that counts no cut never took the path this measures, and is discarded. Main's floors asked
are the comparison for how many floors the path adds.

## Environment

The owner's Windows 11 workstation, 2026-12-07, Release, each run under `run-exclusive.ps1 -Shared`.

## Result

The first runs printed a round's first sample with the rest, and it is a catch-up from the recording's start: a fresh
timeline sampled first at 55000 walks the 55,000 ticks before it, 600 s, which made the totals and maxima meaningless.
The probe now reports it apart and measures one warm round and three after it. Branch `271b1aeee` plus this commit's
counter, then main `7dfaeb5b0`, back to back, 1000 samples a round after the catch-up:

| round | branch median / p90 / p99 / max | branch total | main median / p90 / p99 / max | main total |
|---|---|---|---|---|
| warm | 107.2 / 348.0 / 16,156 / 117,308 us | 802.5 ms | 70.9 / 192.7 / 6,178 / 15,002 us | 216.0 ms |
| 1 | 97.7 / 320.4 / 16,061 / 110,245 us | 774.0 ms | 66.7 / 188.1 / 6,296 / 16,153 us | 221.7 ms |
| 2 | 96.9 / 317.9 / 15,508 / 109,614 us | 768.5 ms | 63.3 / 171.3 / 5,999 / 15,723 us | 210.4 ms |
| 3 | 97.1 / 333.0 / 16,363 / 107,766 us | 781.6 ms | 68.9 / 215.0 / 7,248 / 23,217 us | 280.6 ms |

Catch-up per round: branch 610.7, 607.3, 604.9, 608.1 s; main 604.6, 669.7, 623.0, 623.4 s. Timeline build 122-160 s
on both.

**Control**: every branch round counted 17,567 latch cuts above the target, with 17,587 floors asked and 6,609
replayed; every main round asked 0 floors. The path ran on every branch round, and on main nothing asked a floor in
this range at all.

## Verdict

**Falsified.** The branch's median sample is 97.1 us against main's 66.7 us over the measured rounds, 1.46 times, past
the 1.25 predicted. The tail is worse than the median: a range costs 768-782 ms against 210-281 ms (about 3.5 times),
p99 is 15.5-16.4 ms against 6.0-7.2 ms, and the slowest sample 108-110 ms against 16-23 ms, which is a visible hitch at
any frame rate. Nearly every floor asked is one `LatchCutAbove` opened (17,567 of 17,587), and about a third of them
missed the memo and replayed. The seek's catch-up is unchanged within its spread.

What this does not change: the cut is the engine's (`docs/findings/54`), so the cost is not a reason to drop it. It
is a cost to bring down on the same path: the floors asked per sample (about 17.6) and the replays behind the 100 ms
samples are where to look first.
