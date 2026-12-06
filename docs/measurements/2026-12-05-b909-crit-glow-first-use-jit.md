# B909: what the crit glow's first frames spend in the camera (2026-12-05)

Written after the runs, not before them. The measurement gate attached the runs to
`2026-10-24-b595-frame-stalls-and-jit.md`, whose instrument this reuses. This file records them because their question is
B909's, not B595's.

## Observation

B909 (RISKS), viewer log `viewer-20261205-121618-36976.log`: `SLOW FRAME 32 ms: sound 3.5, camera 27.3, ...` on the frame
the crit glow begins (`b903_local.dem`, tick 177). The next frame spends about 17 ms in its camera, and `weapons/crit_power.wav`
starts at tick 179 instead of 177.

## Question

What in the camera phase costs those milliseconds on the glow's first frames, and does it come only with first use?

## Method

`--measure` stall detail (`FrameCounters.Since` per slow frame: main-thread `JitInfo` count and time, the camera's pieces,
first-use counters for sound decodes, models, baked props, particle systems, archive reads). Its listing threshold
`PauseLedger.SlowMilliseconds` was lowered from 50 to 15 in a local build for these runs only, then restored, so the 20-35 ms
frames are listed. The method list came from `DOTNET_JitStdOutFile=<scratch> DOTNET_JitDisasmSummary=1` on one run. That
run's timings were not used, since writing the list slows the JIT.

```
TF2VIEW_AUTOPLAY=1 pwsh C:/Users/pinku/source/repos/PinKushin/run-exclusive.ps1 managed/Tf2DemoSalvage.Viewer3D/bin/Debug/net10.0-windows/tf2demoview.exe F:/Tf2DemoSalvage-lcor/b903_local.dem --tick 120 --measure 4 +developer 1
```

One longer run (`--measure 14`) reached the glow's second start at tick 829, to compare first and later use.

## Control

The per-thread JIT counter reads non-zero over every run (`main thread jit: 825 methods, 71.9 ms compiling` before). So it is
not zero by construction. The first-use counters read `particle systems +2` on the glow's second frame, so they can see a
new system. A frame with no first use (any frame after tick 182) lists no main-thread JIT.

## Environment

Debug viewer, windowed, same machine. Before: branch base `b83f4919a`, built clean. After: the same base plus
`ParticleEffects.WarmUp` called from `LoadedMap.Read`, built clean (0 warnings). Machine load not recorded. All runs were
warm (the demo and VPKs read by the run before).

## Result

Before, both glow frames (15 ms detail build):

```
slow at 0.860 s: 33 ms, mostly camera, gc paused 0 ms; between 0.2, sound 3.8, camera 27.7, project 0.0, advance 0.7, hud 0.2, draw 0.0, unaccounted 0.0; main jit 354 methods 28.2 ms (other threads 30.3 ms); camera view 0.0 setcamera 0.0 wait 0.0 pose 0.9 particles 26.8; first uses: sound decodes 0, models packed +0 0.0 ms, baked built +0 0.0 ms, static states +0 0.0 ms, styled lists +0, particle systems +0; log 16 writes, wait 0.0 ms, flush 0.0 ms, 0 over 5 ms; archive reads 0 reads 0.0 ms, 0 over 5 ms; page faults 151
slow at 0.886 s: 27 ms, mostly camera, gc paused 0 ms; between 3.1, sound 5.1, camera 17.7, project 0.0, advance 0.8, hud 0.2, draw 0.0, unaccounted 0.0; main jit 214 methods 18.4 ms (other threads 30.3 ms); camera view 0.0 setcamera 0.0 wait 0.0 pose 0.7 particles 17.0; first uses: sound decodes 0, models packed +0 0.0 ms, baked built +0 0.0 ms, static states +0 0.0 ms, styled lists +0, particle systems +2; log 19 writes, wait 0.0 ms, flush 0.0 ms, 0 over 5 ms; archive reads 0 reads 0.0 ms, 0 over 5 ms; page faults 1552
main thread jit: 825 methods, 71.9 ms compiling
```

Before, the glow's second start (`--measure 14`, `viewer-20261205-123248-35148.log`): `crit glow from tick 829` and
`sound start tick 829 weapons/crit_power.wav`, with no SLOW line between them.

Before, what compiled in the window from the glow's first run to its draw (JIT listing, counted by type, top rows):
`List 74, Dictionary 69, ParticleEffects 26, ParticleEffect 25, ParticleEffects+RunningBurst 24, ParticleStore 23, ...,
ParticleBurst 20, CritBoostEffects+Glow 15, CritBoostEffects 15, ParticleMaterial 14`.

After, 15 ms detail build (`viewer-20261205-124731-29100.log`):

```
slow at 0.834 s: 21 ms, mostly camera, gc paused 0 ms; between 0.1, sound 3.8, camera 16.3, project 0.0, advance 0.6, hud 0.3, draw 0.0, unaccounted 0.0; main jit 229 methods 17.3 ms (other threads 21.8 ms); camera view 0.0 setcamera 0.0 wait 0.0 pose 0.8 particles 15.4; ...
main thread jit: 591 methods, 55.6 ms compiling
```

A second after run with the same build listed `21 ms ... camera 16.0 ... main jit 229 methods 17.0 ms ... particles 15.3`.
In both, the glow's second frame was not listed.

After, the restored build (two runs, `viewer-20261205-125554-34276.log`, `viewer-20261205-125611-3108.log`): no `SLOW FRAME`
between `crit glow from tick 177` and the late start. `main thread jit: 527 methods, 44.1 ms compiling` and `44.6 ms`.
`warming the particle systems took 0.04s` and `0.05s`.

```
12:56:06.497      [audio] waiting for 'weapons/crit_power.wav' (tick 177)
12:56:06.503      [render] particle batch effects/electric1 at 178: 1 quads, first corner (-10 -514 -133) rgba (1.00 0.43 0.01 1.00)
12:56:06.503      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 0.6 ms, read 0.7 ms, decode 0.3 ms, taken in 5.4 ms after; 363864 frames)
12:56:06.508      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 178
```

After, what still compiles in the glow's first frame (JIT listing): the crit-only path. That is `CritBoostEffects.Update`,
`Create`, `EffectAt`, the collections over `CritBoostEffects.Glow` and `CritBoostRun`, `EntityModelSet.PosedHitboxes` and
`AbsOrigin`, `BurstEffects.CritPowerAt`, `FrameParticles.BuildOver`'s material lookup, and the sound side's
`ScriptWaveDeck.Deal` and `EntitySounds.Emit`.

## Verdict

The glow's first-frame camera cost was first-use tier-0 JIT of the particle runtime, not a load. With every precached
system run once at level load, the two frames went from 33 and 27 ms to 21 ms and under 15 ms. The crit sound now starts at
tick 178, on the first frame after its load, where it started at 179 before. About 17 ms of crit-only JIT is left in the
first frame.

## Second step: the crit path warmed too (2026-12-05, branch fix/b909-finish)

**Change.** `BurstEffects.WarmUpCritBoosts`, called from `LevelSystems.Load` for a demo, runs the crit path for three ticks
on scratch state: a new `BurstEffects` over a new `ParticleEffects` and an empty `EntityModelSet`, one crit-boosted player,
`AddCritBoosts`, `StepCritPower` with the level's scripts, `ParticleEffects.Bursts`, and a new `ScriptWaveDeck` dealing the
loop. The particle warm-up now also keeps its births out of `ParticleEffect.BirthsBySystem`.

**Environment.** Debug viewer, base `08dac9246` plus this branch's working tree, built clean (0 warnings, 0 errors). The
listing threshold `PauseLedger.SlowMilliseconds` was NOT lowered: the stock 50 ms build. Other agents' gate and UI runs
were on the machine before and between these runs (the lock serialised the desktop, not the CPU); load not recorded.
Same command as above.

**Result, two runs of the first version** (the merged code is measured in the third step below;
`viewer-20261205-140200-36040.log`, `viewer-20261205-140319-35364.log`):

```
14:02:07.419      [assets] warmed 12 of 12 precached particle systems
14:02:07.500      [assets] warmed the crit glow's path (1 glows, 1 sounds dealt) in 53.5 ms
14:02:15.651      [audio] waiting for 'weapons/crit_power.wav' (tick 177)
14:02:15.655      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 0.6 ms, read 0.7 ms, decode 0.4 ms, taken in 1.9 ms after; 363864 frames)
14:02:15.656      [audio] sound start tick 177 weapons/crit_power.wav : src 1 : channel 6 : gain 1
14:02:15.660      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  main thread jit: 314 methods, 36.2 ms compiling

14:03:25.775      [assets] warmed 12 of 12 precached particle systems
14:03:25.830      [assets] warmed the crit glow's path (1 glows, 1 sounds dealt) in 37.8 ms
14:03:33.862      [audio] waiting for 'weapons/crit_power.wav' (tick 177)
14:03:33.865      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 0.5 ms, read 0.6 ms, decode 0.4 ms, taken in 1.2 ms after; 363864 frames)
14:03:33.870      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  main thread jit: 314 methods, 30.7 ms compiling
```

The glow's particle batch draws from tick 178 (`particle batch effects/electric1 at 178`), as before. No `SLOW FRAME` between
`crit glow from tick 177` and the late start in either run. The opening frame's `SLOW FRAME 2019 ms` and `1273 ms` (the
first rendered frame after the load) is present in the earlier runs too (`1167` and `1285 ms` at 12:56) and is not this
change's. Whole-run main-thread JIT 314 methods, 36.2 and 30.7 ms, against 527 methods, 44.1 and 44.6 ms for the restored
build before this step; same threshold, but a busier machine, so the milliseconds are indicative only and the method count
is the comparison.

**Two other runs of this build crashed** before tick 177 (`viewer-20261205-135006-32200.log`,
`viewer-20261205-140251-32668.log`) with `InvalidOperationException: Operations that change non-concurrent collections must
have exclusive access`. The same crash is in three logs from before this branch (`viewer-20261205-124647-35124.log`,
`-125016-11516.log`, `-125406-31924.log`), whose stack is `WeaponModels.WeaponSkinFor`'s dictionary write
(`WeaponModels.PaintKits.cs:114`) under `FramePresenter.FinishSkip`. Not this change's: filed as B919 (the paint-kit
caches written from two threads) and fixed on its own branch, `fix/b919-weapon-skins-race`.

**Verdict.** With the crit path warmed at load, the first `crit_power` start lands on its own tick, 177, in both runs that
reached it (n = 2 of 4 launches; the other 2 crashed before tick 177 on B919): the off-frame load is taken in 1.2 to
1.9 ms, inside the start's frame.

## Third step: the merged code, measured (2026-12-05, B909's retro review)

**Why.** Every run above was of the first version of the second step. The code that merged (review 2: the glow offered
drawn through `OneWeaponPosed`, so the scratch scene builds it, and the particle warm-up's forked lane) had been run in
the viewer only in B905's first pair (`viewer-20261205-154910-26876.log` at `5797142ac`, equal in content to
`8129505f9`, and `viewer-20261205-154938-34224.log` on B905's branch), both 177 at 177, both for B905's question and not
recorded here; and in one launch of unrecorded purpose (`viewer-20261205-170207-32832.log`, 177 at 178).
These runs are of it for B909's, with B905 merged too, so 6,054 systems are warmed rather than 12.

**Environment.** Debug viewer at main `9d0547170`, a detached checkout, `Tf2DemoSalvage.Viewer3D` built clean in the
same command (0 warnings, 0 errors). The stock 50 ms listing threshold. Machine load not recorded.

```
TF2VIEW_AUTOPLAY=1 TF2VIEW_WINDOW_POS=-3000,100 pwsh C:/Users/pinku/source/repos/PinKushin/run-exclusive.ps1 managed/Tf2DemoSalvage.Viewer3D/bin/Debug/net10.0-windows/tf2demoview.exe F:/Tf2DemoSalvage-lcor/b903_local.dem --tick 150 --measure 5 +fps_max 0
```

**Result, two runs at main, both reached tick 177, neither crashed** (`viewer-20261205-174549-19516.log`,
`viewer-20261205-174704-34180.log`):

```
17:45:59.716      [assets] warmed 6054 of 6054 precached particle systems
17:45:59.716      [assets] warming the particle systems took 0.94s
17:45:59.815      [assets] warmed the crit glow's path (1 glows, 1 built, 1 sounds dealt) in 59.1 ms
17:46:12.835      [render] crit glow from tick 177 on player 1, weapon 4096: loaded, player drawn, 46 boxes posed at <-59.875, -515.875, -123.875>, ...
17:46:12.838      [audio] waiting for 'weapons/crit_power.wav' (tick 177)
17:46:12.842      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 2.2 ms, read 0.8 ms, decode 0.4 ms, taken in 1.2 ms after; 363864 frames)
17:46:12.850      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  main thread jit: 275 methods, 42.6 ms compiling
  memory: private 3208 MB, working set 2433 MB; GC heap 2101 MB, committed 2116 MB, fragmented 0 MB, slack 16 MB; generations 0, 0, 317, LOH 1783, POH 0 MB; entity model vertices on the CPU 0 in 0 MB

17:47:16.156      [assets] warmed 6054 of 6054 precached particle systems
17:47:16.156      [assets] warming the particle systems took 0.77s
17:47:16.248      [assets] warmed the crit glow's path (1 glows, 1 built, 1 sounds dealt) in 66.0 ms
17:47:27.751      [render] crit glow from tick 177 on player 1, weapon 4096: loaded, player drawn, 46 boxes posed at <-59.875, -515.875, -123.875>, ...
17:47:27.754      [audio] waiting for 'weapons/crit_power.wav' (tick 177)
17:47:27.760      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 1.0 ms, read 1.0 ms, decode 1.0 ms, taken in 3.6 ms after; 363864 frames)
17:47:27.768      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  main thread jit: 422 methods, 59.1 ms compiling
  memory: private 3235 MB, working set 2459 MB; GC heap 2102 MB, committed 2117 MB, fragmented 0 MB, slack 14 MB; generations 0, 0, 319, LOH 1783, POH 0 MB; entity model vertices on the CPU 0 in 0 MB
```

No `SLOW FRAME` between `crit glow from tick 177` and the late start in either run. The whole-run main-thread JIT is not
comparable with the second step's 314 methods: 6,054 systems are warmed here, and the playback window differs (`--tick
150 --measure 5` here, `--tick 120 --measure 4` there).

**A third run of the merged B909 code** — `8129505f9`, main just before B905, so the same crit warm-up with 12
particle systems warmed rather than 6,054 — run for B905's before row, **drew the glow from tick 177, stamped the
sound 181 and started it at 182** (`viewer-20261205-175230-25980.log`; raw lines in
`docs/measurements/2026-12-05-b905-precache-every-particle-name.md`):

```
17:52:39.137      [assets] warmed the crit glow's path (1 glows, 1 built, 1 sounds dealt) in 56.3 ms
17:52:55.571 WARN [render] SLOW CAMERA 37 ms: fly 0, view 0, device 35.9, particles 0.6
17:52:55.632 WARN [render] SLOW CAMERA 37 ms: fly 0, view 0, device 36.4, particles 0.8
17:52:55.734 WARN [render] SLOW CAMERA 41 ms: fly 0, view 0, device 40.8, particles 0.7
17:52:55.810      [render] crit glow from tick 177 on player 1, weapon 4096: loaded, player drawn, ...
17:52:55.813      [audio] waiting for 'weapons/crit_power.wav' (tick 181)
17:52:55.836      [audio] loaded off the frame 'weapons/crit_power.wav' (queued 1.8 ms, read 0.9 ms, decode 0.6 ms, taken in 20.7 ms after; 363864 frames)
17:52:55.845      [audio] late start 'weapons/crit_power.wav' (tick 181) at tick 182
  main thread jit: 348 methods, 53.5 ms compiling
```

Its frames before the glow were 37-41 ms `SLOW CAMERA` frames, nearly all of it waiting on the device; between the first
frame and the start neither run above has a `SLOW CAMERA` frame (run 2 has one `SLOW FRAME 384 ms`, `gc 1/0/0 paused
380 ms`, at 17:47:27.546, 222 ms before its start, and started on time), and the take-in took 20.7 ms. Whether the
slower device waits, something the 12-system warm-up leaves cold, or something else moved the stamp is not separated
by one run; not investigated.

**Every run here is of a 3-tick crit loop.** The retro review's first round changed it to 4 ticks (`<=` for `<`); that
version was never run in the viewer. Its second round put it back to 3, now bounded by `ParticleEffects.WarmUpTicks`:
3 steps, which `CritBoostWarmUpTests` now pins, *read* from the code rather than run: a replay step on the first
tick, since the scratch scene has shown no earlier tick, then 2 played steps. That matches the particle warm-up's
count, not its mechanism, which is a frame before the burst fires, a creation frame and then 3 played steps; both go
through the same `Step`. The code at this branch's head therefore runs the loop the measured runs ran.

**Verdict, from a census of the log folder** (every `viewer-20261205-*.log` on `b903_local` that warmed the drawn glow,
`(1 glows, 1 built`; logs from before 15:27:57, the oldest surviving (`viewer-20261205-152757-3640.log`), had
rotated out of the folder's fifty, so the second step's runs above cannot be recounted). Six runs reached the start:
on its own tick, 177, in 4 (`154910`, `154938`, `174549`, `174704`); one tick late
in `viewer-20261205-170207-32832.log` (6,054 systems warmed, so B905's code; its build and command are
not recorded, and it ran about two minutes, so not this file's `--measure 5`), started at 178; and `175230`, at
`8129505f9` with the slower device waits, stamped 181 and started at 182. At `8129505f9`'s content it is 1 of 2; with
B905, 3 of 4. Adding the second step's first version (2 on time, 2 crashed on B919 before tick 177, since fixed):
6 on time, 2 late, 2 crashed. The late runs are not investigated.
