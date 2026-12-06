# B905: precaching every `ParticleEffectNames` entry, measured (2026-12-05)

**What changed:** `LoadedMap.ParticleSystemsUsed` lists every name the demo's `ParticleEffectNames` table holds, where
before it listed only the indices a dispatch or `TFParticleEffect` named. The engine precaches each entry as it arrives
(`OnParticleSystemStringTableChanged`, `cdll_client_int.cpp:1854-1858`).

**Environment:** `F:/Tf2DemoSalvage-lcor/b903_local.dem`, Debug build, `TF2VIEW_AUTOPLAY=1 … --tick 150 --measure 5
+fps_max 0`, run through `run-exclusive.ps1`. Two pairs of runs. The re-runs, which the table below takes: before
`8129505f9` (one run), after main `9d0547170` (two runs), described above the table. The first pair: before the
`fix/b909-crit-power-first-start` build at `5797142ac`, which equals `8129505f9` in content, after
`fix/b905-precached-particles`, one run each, back to back. Other agents may have been running at the same time.

**The table's size** (*measured* with `stringtable-entries b903_local ParticleEffectNames`): 6,054 server-side entries
in the first block, including `healthgained_*` (636, 637, 832, 833, 856, 857) and `critgun_weaponmodel_*` (1989-1992).

**The 6,054 is reached by two routes, and they agree by measurement.** The probe above reads the table's first
`dem_stringtables` block. The viewer's `warmed 6054 of 6054` is the distinct names of `LoadedMap.ParticleSystemsUsed`:
the table, as the timeline routes it (`DemoTimeline`, `DemoStringTables.MessagesOf`), joined with the demo's explosion
effects and tracers and the hand lists (the crit glows, blood, sentry muzzle flashes, bullet water, heal beams, muzzle
flashes; `LoadedMap.cs:177-194`). Neither number is computed from the other. Their equality on this demo says, by
arithmetic and assuming both routes read the same table and its 6,054 entries are distinct ignoring case, that the
table holds every other listed system, so the union adds nothing; it is not a separate count of the table. Every run
here printed the old line, `warmed N of M precached particle systems`; this branch's head prints `warmed X of Y loaded
particle systems among N listed names` instead, where N counts the list with its repeats, and that line has not been
run in the viewer.

**Table, as re-measured 2026-12-05 in B909's retro review** (the first runs had no raw memory lines). Before:
`8129505f9`, detached, one run. After: main `9d0547170` (B905 merged, and B909 as merged), two runs. Same command with
`TF2VIEW_WINDOW_POS=-3000,100`, through `run-exclusive.ps1`, back to back. Machine load not recorded; the before run's
frames just ahead of the glow show 37-41 ms `SLOW CAMERA` frames, nearly all of it waiting on the device; between
the first frame and the start neither after run has a `SLOW CAMERA` frame (after run 2 has one 384 ms frame, a 380 ms
GC pause, 222 ms before its start). Where the new runs differ from the first runs' numbers, the table takes the new
runs and the first runs' figure is kept in brackets.

| | before | after |
|---|---|---|
| systems precached (`warmed N of M`, the old line) | 12 | 6,054, 6,054 |
| `reading textures` | 3.71 s (first run 6.29 s) | 4.96 s, 6.34 s (first run 9.77 s) |
| `warming the particle systems` | 0.07 s (0.06 s) | 0.94 s, 0.77 s (0.45 s) |
| `Main entered` to the first frame (log stamps) | 24.4 s (first run 20.1 s) | 22.8 s, 22.1 s (first run 20.8 s) |
| private memory | 2,562 MB (2,532 MB) | 3,208 MB, 3,235 MB (3,237 MB) |
| GC heap | 1,420 MB | 2,101 MB, 2,102 MB (2,100 MB) |
| large object heap | 1,109 MB | 1,783 MB, 1,783 MB |
| first `crit_power` start | stamped 181, started 182 (first run 177 at 177) | 177 at 177, 177 at 177 |

The re-run's before run drew the glow from tick 177, stamped the sound 181 and started it at 182. It is also the run
with the 37-41 ms `SLOW CAMERA` device waits; whether those waits are the cause was not separated. One run; not
investigated, and not B905's (the before build is the one without B905).

Raw lines of the re-runs. Before, `viewer-20261205-175230-25980.log` and its stdout:

```
17:52:30.895      [viewer] startup: Main entered 1231 ms after the process started
17:52:38.986      [assets] reading textures took 3.71s
17:52:39.055      [assets] warmed 12 of 12 precached particle systems
17:52:39.056      [assets] warming the particle systems took 0.07s
17:52:55.337      [viewer] first frame after the opening state draws the camera placed at tick 151
17:52:55.813      [audio] waiting for 'weapons/crit_power.wav' (tick 181)
17:52:55.845      [audio] late start 'weapons/crit_power.wav' (tick 181) at tick 182
  memory: private 2562 MB, working set 1783 MB; GC heap 1420 MB, committed 1434 MB, fragmented 0 MB, slack 13 MB; generations 0, 1, 310, LOH 1109, POH 0 MB; entity model vertices on the CPU 0 in 0 MB
```

After, run 1, `viewer-20261205-174549-19516.log` and its stdout:

```
17:45:49.617      [viewer] startup: Main entered 1329 ms after the process started
17:45:58.778      [assets] reading textures took 4.96s
17:45:59.716      [assets] warmed 6054 of 6054 precached particle systems
17:45:59.716      [assets] warming the particle systems took 0.94s
17:46:12.451      [viewer] first frame after the opening state draws the camera placed at tick 151
17:46:12.850      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  memory: private 3208 MB, working set 2433 MB; GC heap 2101 MB, committed 2116 MB, fragmented 0 MB, slack 16 MB; generations 0, 0, 317, LOH 1783, POH 0 MB; entity model vertices on the CPU 0 in 0 MB
```

After, run 2, `viewer-20261205-174704-34180.log` and its stdout:

```
17:47:04.999      [viewer] startup: Main entered 343 ms after the process started
17:47:15.383      [assets] reading textures took 6.34s
17:47:16.156      [assets] warmed 6054 of 6054 precached particle systems
17:47:16.156      [assets] warming the particle systems took 0.77s
17:47:27.076      [viewer] first frame after the opening state draws the camera placed at tick 151
17:47:27.768      [audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
  memory: private 3235 MB, working set 2459 MB; GC heap 2102 MB, committed 2117 MB, fragmented 0 MB, slack 14 MB; generations 0, 0, 319, LOH 1783, POH 0 MB; entity model vertices on the CPU 0 in 0 MB
```

The first runs' log lines, before (`viewer-20261205-154910-26876.log`; its memory line was not kept; the two `[viewer]`
stamps were read from the log in the retro review, and the first table's "20.6 s, process start to first frame" is
replaced by this pair's 20.1 s, `Main entered` to first frame; the 20.6 s cannot be reproduced from these stamps, which
give 20.116 + 0.161 = 20.28 s from process start):

```
15:49:10.118      [viewer] startup: Main entered 161 ms after the process started
15:49:30.234      [viewer] first frame after the opening state draws the camera placed at tick 151
[assets] reading textures took 6.29s
[assets] warmed 12 of 12 precached particle systems
[assets] warming the particle systems took 0.06s
[audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
```

After (`viewer-20261205-154938-34224.log`; its memory line was not kept; the first table said 20.8 s):

```
15:49:38.427      [viewer] startup: Main entered 1022 ms after the process started
15:49:59.245      [viewer] first frame after the opening state draws the camera placed at tick 151
[assets] reading textures took 9.77s
[assets] warmed 6054 of 6054 precached particle systems
[assets] warming the particle systems took 0.45s
[audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
```

**Verdict:** the load holds about 680 MB more managed heap, almost all of it on the large object heap (1,420 to
2,101-2,102 MB GC heap, 1,109 to 1,783 MB LOH). Each before figure has one raw line, the re-run's; the first pair's
before run is in the first table for private memory only (2,532 MB). The after GC heap figure is 2,100 to 2,102 MB in
all three after runs (two raw lines, the third from the first table), and the after LOH figure 1,783 MB in the two raw
lines that print it. Texture reading grew by 3.5 s in the first pair and by 1.3 to 2.6 s in the re-runs; across
these two pairs the same build's times moved by 2.6 to 4.8 s (before 6.29 and 3.71 s, after 9.77 against 4.96 and
6.34 s), so the size of that cost is not settled by these runs. One more launch of B905's code (by its 6,054-system
warm-up), `viewer-20261205-170207-32832.log`, read textures in 20.84 s and warmed in 0.85 s; its commit and command
were not recorded, so it is not counted here. Time from `Main entered` to the first frame rose 0.7 s in the
first pair (20.1 to 20.8 s) and fell 1.6 to 2.4 s in the re-runs. That basis leaves out the startup before `Main`;
from process start the first pair rose 1.6 s (20.28 to 21.84 s) and the re-runs fell 1.5 to 3.3 s (25.67 against
24.16 and 22.42 s). The re-runs' before run had the slower device waits, so neither pair supports a claim about load
time either way. That the engine precaches the same materials is *read* from `particles.h:405-406`, not measured. The
heap growth's owner is measured in the next section.

## The heap's owner, measured (2026-12-05)

**Environment:** the same demo and command at `9d0547170` (main after the B905 merge), `--measure 90`, the window off
screen. A full dump was written by `dotnet-dump collect --type Full` during playback, to `D:/heapdumps/` (outside the
repository), and read by `heap-owners <dump> 30`.

```
2,108,723 objects reachable from 5750 owners; 1705.5 MB (control: the dump's live total)
    681.8 MB  Scene.LoadedMap.<Assets>k__BackingField > Scene.MapAssets.<ParticleMaterials>k__BackingField
    362.9 MB  Presentation.ViewerPresenter._sounds > Audio.SoundCache._cache
    103.7 MB  Presentation.ViewerPresenter._models > Scene.EntityModelSet._raw
     84.4 MB  Content.Assets.GameArchives._sources > Content.Assets.VpkArchive._entries
```

**Verdict:** the particle materials retain 681.8 MB, consistent in size with the growth above; the old load was not
dumped, so this is a size match, not a before-and-after of the owner. *Read* in the code: a `MapTexture` carries every
mip level's bytes (`TextureImage.Levels`), and `Device3D.AddDrawable` uploads a sheet on its first draw, keyed by the
whole `MapTexture`, so the bytes are held for the session. They are not duplicates: materials are keyed by name
(`LoadRocketTrail`), decodes by `(path, frame)` (`TextureFiles`, on except in a test), and each `MapTexture` holds the
decode's own `TextureImage`, not a copy (`MapAssets.cs` ~:4405). B407's `MapAssets.ReleaseUploaded` releases the
world's texture bytes after upload and does not reach the particle materials. Releasing them needs the sheets uploaded
in that pass and a key that survives the release.
