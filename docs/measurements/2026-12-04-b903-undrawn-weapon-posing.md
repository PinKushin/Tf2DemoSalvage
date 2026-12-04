# B903: the frame cost of keeping every carried, undrawn weapon in the hidden pass (2026-12-04)

**Question.** B903 rounds 9-12 put every weapon a player carries but does not draw (holstered, no-draw, control
stunned, dropped by a client visibility rule, out of the PVS) into the hidden pass, so a crit glow can read its hitboxes
(`particlesystemquery.cpp:392-462`). The hidden pass sets bones up only when a query asks, so this measures the cost of
KEEPING those weapons in the pass (collecting, resolving, validating and packing them every frame), plus whatever glows
were live in the window, which were not counted.

**Environment.** Debug viewer, `TF2VIEW_AUTOPLAY=1 TF2VIEW_WINDOW_POS=-3000,100`, under `run-exclusive.ps1`:

```
tf2demoview.exe tools/corpus/local/demostf-cp_process_f12-2026-08-08-2207.dem --tick 20000 --measure 20 +fps_max 0
```

- before: `068171ec2` (the branch's base), a separate worktree, built clean.
- round 10: `6aa6f9d94`, built clean.
- round 12: `bcca7d4ca` (round 11, which packs the monitor's list) plus round 12's fixes before their commit,
  `8d41afae7` (out-of-PVS weapons posed again, the indexed collection loop), built clean (0 errors, 0 warnings).
- Same machine. Before and round 10 ran back to back; round 12 ran later in the same day. Machine load not recorded.

**Raw, moment cost and pose per 100-rebuild report (ms).** In every run the summary line counts one more rebuild report
than prints a `moment cost` line; every printed line is listed, the missing one was not investigated.

```
before    moment 11.3 9.1 6.3 6.3 5.9 5.4 5.1 6.8 5.1 4.5 6.3 5.4 6.2 6.2 6.1 7.1
          pose    1.9 2.0 1.5 1.3 1.2 1.1 1.1 1.3 1.2 1.2 1.4 1.4 1.9 2.2 1.6 1.5
          measured 20 seconds of playback, 19 samples (17 rebuild reports), ending at tick 21310; 1621 frames, mean 12.34 ms
          gc: paused 0.94 ms a frame; collections gen0 327, gen1 112, gen2 0; allocated 1.61 MB a frame
round 10  moment  9.4 7.5 7.1 5.6 5.5 6.7 5.1 7.8 6.2 4.8 5.4 5.9 6.3 5.6 4.5
          pose    1.5 2.0 1.6 1.2 1.1 1.3 1.1 1.5 1.4 1.2 1.3 1.4 1.9 1.7 1.1
          measured 20 seconds of playback, 19 samples (16 rebuild reports), ending at tick 21315; 1758 frames, mean 11.38 ms
          gc: paused 0.90 ms a frame; collections gen0 361, gen1 125, gen2 0; allocated 1.64 MB a frame
round 12  moment  7.5 7.1 6.0 4.7 4.6 5.3 4.7 4.9 6.3 5.3 4.3 4.9 4.3 5.0 5.0 6.8 5.8 5.3
          pose    1.2 1.9 1.4 1.3 1.2 1.2 1.0 1.3 1.3 1.2 1.0 1.4 1.3 1.7 1.6 2.1 1.5 1.2
          measured 20 seconds of playback, 19 samples (19 rebuild reports), ending at tick 21321; 1958 frames, mean 10.22 ms
          gc: paused 0.78 ms a frame; collections gen0 377, gen1 126, gen2 0; allocated 1.53 MB a frame
```

**Reading** (*measured*; means are *arithmetic* over the printed lines): moment cost 6.44 ms before, 6.23 at round 10,
5.43 at round 12; pose 1.49, 1.42, 1.38. The moment differences (at most 1.01 ms) are smaller than the spread inside
every run (4.5-11.3, 4.5-9.4 and 4.3-7.5 ms). The round-12 run is the fastest of the three, and it ran in a later
session; that difference is not attributed.
Allocation is 1.61, 1.64 and 1.53 MB a frame; the run-to-run spread of that figure was not measured, so the +0.03 MB at
round 10 and the -0.08 MB at round 12 are reported, not attributed. The first report of each run carries the first
model reads, which is why it is the largest.

**Verdict.** No measurable frame cost on f12 from keeping undrawn weapons in the hidden pass. Not measured: a demo with
many crit-boosted players at once, where more of them are posed on demand.

**Not drawn in this measurement** (D129): skinning is on the GPU; muzzle flashes, shell ejection and `DoAnimationEvents`
are unchecked since D129.
