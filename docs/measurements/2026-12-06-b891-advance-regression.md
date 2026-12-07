# B891's branches spend seconds a frame in advance

## Observation

`--measure 20` on `demostf-cp_process_f12-2026-08-08-2207.dem`, `--tick 5000 --first-person +fps_max 0`, Debug (which
`Directory.Build.props` optimizes, D176), `TF2VIEW_WINDOW_POS=-3000,100`, one locked run per side, 2026-12-06:

| side | commit | frames per 20 s interval | `advance` a frame | allocated a frame | GC pause a frame |
|---|---|---|---|---|---|
| main | `b3c5e0399` | 48-62 | 7.0-9.0 ms | 3.32 MB | 2.43 ms |
| `fix/b891-forward` | `7771cc16e` | 1 | 4,492-8,147 ms | 186.26 MB | 623.66 ms |
| `fix/b891-players` | `e5823bcd7` | 1 | 4,398-8,632 ms | 221.79 MB | 275.47 ms |

Raw lines, the `parts:` tail cut (main):

```
gc: paused 2.43 ms a frame; collections gen0 380, gen1 140, gen2 0; allocated 3.32 MB a frame; render thread 692,517 bytes a frame
frame rate 54 fps (0 worst, 20920 best), 20.0 ms; mean over 48 frames: sound 0.7, camera 11.8, project 0, advance 7.2, capture 0, hud 0.5, draw 0.1, unaccounted 0 ms
frame rate 47 fps (0 worst, 20920 best), 19.4 ms; mean over 51 frames: sound 0.6, camera 9.4, project 0, advance 8.9, capture 0, hud 0.6, draw 0, unaccounted 0 ms
```

`fix/b891-forward`:

```
gc: paused 623.66 ms a frame; collections gen0 84, gen1 10, gen2 1; allocated 186.26 MB a frame; render thread 105,618,338 bytes a frame
frame rate 242 fps (0 worst, 20661 best), 8701.7 ms; mean over 1 frames: sound 1.3, camera 32.6, project 0, advance 8147.3, capture 0, hud 0.7, draw 0, unaccounted 0 ms
frame rate 217 fps (0 worst, 20661 best), 4532.4 ms; mean over 1 frames: sound 5.9, camera 32.7, project 0, advance 4492.5, capture 0, hud 0.5, draw 0, unaccounted 0 ms
```

`fix/b891-players`:

```
gc: paused 275.47 ms a frame; collections gen0 160, gen1 26, gen2 0; allocated 221.79 MB a frame; render thread 126,961,496 bytes a frame
frame rate 250 fps (0 worst, 20661 best), 4472.0 ms; mean over 1 frames: sound 4.2, camera 26.6, project 0, advance 4398.2, capture 0, hud 2.2, draw 0, unaccounted 0 ms
frame rate 225 fps (0 worst, 20661 best), 4519.5 ms; mean over 1 frames: sound 13, camera 34.6, project 0, advance 4482.9, capture 0, hud 3.5, draw 0, unaccounted 0 ms
frame rate 203 fps (0 worst, 20661 best), 6059.8 ms; mean over 1 frames: sound 5.6, camera 28.7, project 0, advance 6008, capture 0, hud 3.9, draw 0, unaccounted 0 ms
frame rate 182 fps (0 worst, 20661 best), 8670.4 ms; mean over 1 frames: sound 6.1, camera 21.3, project 0, advance 8631.8, capture 0, hud 4.4, draw 0, unaccounted 0 ms
```

The "fps" figure on the branch lines disagrees with its own mean (one frame of seconds); the mean and the frame count
are the numbers to read.

## Question

1. Where does a branch frame's `advance` spend its seconds: which method, called how many times?
2. Which commit between `main` and `fix/b891-forward` brought it?

## Method

- CPU: `dotnet-trace collect --profile dotnet-sampled-thread-time --format Speedscope -- tf2demoview <f12> --tick 5000
  --first-person --measure 20 +fps_max 0` on `fix/b891-players`, under `run-exclusive.ps1`, read with the `cpu-trace`
  probe on the render thread over the measured window.
- If the trace does not name a single site, bisect `main..fix/b891-forward` with the same `--measure 20` command.

## Control

`main` measured the same way the same day (the table): 48-62 frames an interval, `advance` 7-9 ms. A cause found must
make a branch measure like that when undone, the same command and demo.

## Verdict

Pending.
