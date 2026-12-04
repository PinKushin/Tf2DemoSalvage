# B903: the frame cost of keeping every carried, undrawn weapon in the hidden pass (2026-12-04)

**Question.** B903 round 9-10 moved every weapon a player carries but does not draw (holstered, no-draw, control
stunned, dropped by a client visibility rule) into the hidden pass, so a crit glow can read its hitboxes
(`particlesystemquery.cpp:392-462`). Round 10 left "frame cost unmeasured". Does it cost anything measurable?

**Environment.** Debug viewer, `TF2VIEW_AUTOPLAY=1 TF2VIEW_WINDOW_POS=-3000,100`, under `run-exclusive.ps1`:

```
tf2demoview.exe tools/corpus/local/demostf-cp_process_f12-2026-08-08-2207.dem --tick 20000 --measure 20 +fps_max 0
```

- before: `068171ec2` (the branch's base), a separate worktree, built clean.
- after: `6aa6f9d94` (`fix/b903-crit-glow`, round 10), built clean (0 errors, 0 warnings).
- Same machine, run back to back; machine load not recorded.

**Raw, moment cost and pose per 100-rebuild interval (ms):**

```
before  moment 11.3 9.1 6.3 6.3 5.9 5.4 5.1 6.8 5.1 4.5 6.3 5.4 6.2 6.2 6.1 7.1
        pose    1.9 2.0 1.5 1.3 1.2 1.1 1.1 1.3 1.2 1.2 1.4 1.4 1.9 2.2 1.6 1.5
        measured 20 seconds of playback, 19 samples (17 rebuild reports), ending at tick 21310; 1621 frames, mean 12.34 ms
        gc: paused 0.94 ms a frame; collections gen0 327, gen1 112, gen2 0; allocated 1.61 MB a frame
after   moment  9.4 7.5 7.1 5.6 5.5 6.7 5.1 7.8 6.2 4.8 5.4 5.9 6.3 5.6 4.5
        pose    1.5 2.0 1.6 1.2 1.1 1.3 1.1 1.5 1.4 1.2 1.3 1.4 1.9 1.7 1.1
        measured 20 seconds of playback, 19 samples (16 rebuild reports), ending at tick 21315; 1758 frames, mean 11.38 ms
        gc: paused 0.90 ms a frame; collections gen0 361, gen1 125, gen2 0; allocated 1.64 MB a frame
```

**Reading** (*measured*, *arithmetic* for the means): moment cost 6.44 ms before against 6.23 after, pose 1.49 against
1.42, allocation 1.61 against 1.64 MB a frame. Every difference is inside the interval-to-interval spread of either run
(moment 4.5-11.3 ms within one run), so no cost is visible at this resolution. The first interval of each run carries the
model loads (`models 4.4` before), which is why it is the largest.

**Verdict.** No measurable frame cost on f12 from posing undrawn weapons in the hidden pass. Not measured: a demo with
many crit-boosted players at once, where more hidden weapons are posed on demand; how many glows were live in this
window was not counted.

**Not drawn in this measurement** (D129): skinning is on the GPU; muzzle flashes, shell ejection and `DoAnimationEvents`
are unchecked since D129.
