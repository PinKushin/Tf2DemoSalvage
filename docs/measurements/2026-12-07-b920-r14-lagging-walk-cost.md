# B920 round 14: the lagging walk's cost, before and after

## Observation

Round 12 measured the viewer-reach window walk on a generated lagging demo (`docs/RISKS.md`, the B920 round 12 cost
table): 3.3 s at 20,000 ticks against round 10's 2.1 s, one run each, and at 40,000 ticks 8.3, 3.9 and 4.1 s against
3.9, 4.0 and 4.9 s. All four round-13 reviewers read the table as too thin to say "within the spread": one run at 20,000,
and the 8.3 s run dropped from the commit's Observed section. Round 14 adds work on the same path: a latch now prunes on
the packet's clock, and `TargetFor` computes the pruned floor on any frame a latch cut above its target
(`ScenePropTrack.LatchCutAbove`).

## Question

How long does the warm walk take on the 20,000- and 40,000-tick lagging demos at round 12's head (`733e13e59`) and with
round 14's changes, over several runs each, and does round 14 change it beyond the spread of the runs?

## Hypothesis

The walk is slower after round 14: `LatchCutAbove` opens `PrunedFloor`, whose `HeldFloor` (round 14's; since the port
onto B891 the floor is `InterpolatedHistory.PrunedFloor`'s memoized replay) walks every live entry of the
generation, on frames that took the plain target before.

## Prediction

Round 14 within 1.5 times round 12's median on both demos. Falsified if either median is more than 1.5 times round 12's.

## Method

The probe's cost mode on the demos `CheckpointWindowSweepConformanceTests.SweptDemo_ALaggingAndPausedTrack_WritesTheDemo`
wrote in round 12 (one dense prop; the clock 30 ticks behind for 150 of every 300; the server paused 40 ticks in every
1000), kept in the session scratchpad as `lag20000.dem` and `lag40000.dem`:

```
pwsh C:/Users/pinku/source/repos/PinKushin/run-exclusive.ps1 -Shared -TimeoutMinutes 60 \
  dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- timeline-windows <demo> 2 60 cost
```

Three runs per demo per build, alternating builds: before from a worktree at `733e13e59`, after from the round 14
working tree. The figure is the probe's warm walk line; the retained heap is read from the same output.

## Control

The probe prints the walk's tick count and the retained heap on every run; a run whose tick count is not the demo's
length, or whose heap differs from round 12's 37.6 and 112.5 MB by more than a megabyte, walked something else and is
discarded. Both builds read the same two files.

## Environment

The owner's Windows 11 workstation, 2026-12-07, each run under `run-exclusive.ps1 -Shared`, so other shared runs may
have run beside it; no viewer or UI suite ran. Before: a detached worktree at `733e13e59`. After: `fix/b920-r10` at
`513ef305f` with round 14's uncommitted changes (the commit that carries this Result). Both probes built in Release
just before the runs.

## Result

Warm walk, in run order (run 1, 2, 3); every run walked 150 checkpoints at 20,000 ticks and 299 at 40,000, with a
retained heap of 37.6 and 112.5 MB, so the control held on all twelve.

| demo | before (`733e13e59`) | after (round 14) | median before / after |
|---|---|---|---|
| lagging, 20,000 ticks | 1.9, 1.4, 1.3 s | 1.7, 1.4, 1.4 s | 1.4 / 1.4 s |
| lagging, 40,000 ticks | 4.4, 4.4, 4.3 s | 5.1, 4.3, 4.4 s | 4.4 / 4.4 s |

Cold walks, for the record: 20,000 before 4.0, 3.3, 3.4 s, after 4.5, 3.6, 3.3 s; 40,000 before 7.3, 6.0, 6.2 s,
after 5.7, 6.7, 6.3 s.

## Verdict

Confirmed: round 14 is within 1.5 times round 12 on both demos, and its medians are round 12's to the 0.1 s. Round
12's single 3.3 s run at 20,000 ticks did not recur (1.3 to 1.9 s here), so it is not evidence of a slowdown either;
items 13 and 14 need no change for this cost.
