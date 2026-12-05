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
