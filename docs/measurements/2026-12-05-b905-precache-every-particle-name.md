# B905: precaching every `ParticleEffectNames` entry, measured (2026-12-05)

**What changed:** `LoadedMap.ParticleSystemsUsed` lists every name the demo's `ParticleEffectNames` table holds, where
before it listed only the indices a dispatch or `TFParticleEffect` named. The engine precaches each entry as it arrives
(`OnParticleSystemStringTableChanged`, `cdll_client_int.cpp:1854-1858`).

**Environment:** `F:/Tf2DemoSalvage-lcor/b903_local.dem`, Debug build, `TF2VIEW_AUTOPLAY=1 … --tick 150 --measure 5
+fps_max 0`, run through `run-exclusive.ps1`. Before: the `fix/b909-crit-power-first-start` build at `5797142ac`, which
equals main `8129505f9` in content. After: `fix/b905-precached-particles`. One run each, on the same machine, back to back.
Other agents may have been running at the same time.

**The table's size** (*measured* with `stringtable-entries b903_local ParticleEffectNames`): 6,054 server-side entries
in the first block, including `healthgained_*` (636, 637, 832, 833, 856, 857) and `critgun_weaponmodel_*` (1989-1992).

| | before | after |
|---|---|---|
| systems precached (`warmed N of M`) | 12 | 6,054 |
| `reading textures` | 6.29 s | 9.77 s |
| `warming the particle systems` | 0.06 s | 0.45 s |
| process start to first frame (log stamps) | 20.6 s | 20.8 s |
| private memory | 2,532 MB | 3,237 MB |
| GC heap | 1,420 MB | 2,100 MB |
| large object heap | 1,109 MB | 1,783 MB |
| first `crit_power` start | tick 177 | tick 177 |

Raw log lines, before (`viewer-20261205-154910-26876.log`):

```
[assets] reading textures took 6.29s
[assets] warmed 12 of 12 precached particle systems
[assets] warming the particle systems took 0.06s
[audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
```

After (`viewer-20261205-154938-34224.log`):

```
[assets] reading textures took 9.77s
[assets] warmed 6054 of 6054 precached particle systems
[assets] warming the particle systems took 0.45s
[audio] late start 'weapons/crit_power.wav' (tick 177) at tick 177
```

**Verdict:** the load reads 3.5 s more textures and holds about 680 MB more managed heap, almost all of it on the large
object heap. Time from process start to the first frame rose only 0.2 s, which the 3.9 s of extra texture reading and
warm-up cannot explain if the stages run one after another. Either they overlap with another stage or another stage
was shorter in the second run. One run each, with other work possibly on the machine, cannot tell which, so this is
not a claim that the change costs no load time. That the engine precaches the same materials is *read* from
`particles.h:405-406`, not measured. The heap growth's cause is not investigated here; decoded texture bytes kept on
the CPU after upload is a guess.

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
