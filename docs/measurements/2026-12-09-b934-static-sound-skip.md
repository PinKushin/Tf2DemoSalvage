# B934: a skip's static sounds, before and after (2026-12-09)

## Environment

- Commit: `f9856409c` (main after B932) for "before"; the B934 working tree on top of it for "after".
- Viewer: Debug build, `tf2demoview.exe tools/corpus/demos/z1800.dem --tick 57500 --measure 2 +fps_max 0`,
  `TF2VIEW_AUTOPLAY=1`, under `run-exclusive.ps1`, sampled by `dotnet-trace collect --profile dotnet-sampled-thread-time`.
- The trace slows the run; numbers are comparable to each other, not to an untraced run.
- Load: the machine-wide lock held, no other agent's desktop run; other background work not recorded.

## Raw output

Viewer log, before (`viewer-20261209-185552-33528.log`):

```
18:57:49.031 WARN [audio] SLOW SOUND 2726 ms: advance 7.3, reclaim 0, loops 0, soundscape 0.2, starting 2717.4, voice 0.7
18:57:49.203 WARN [render] SLOW FRAME 4876 ms: sound 2725.7, camera 348.3, project 0, advance 1629.7, capture 0, hud 172.2, draw 0
```

Trace, time under `SoundPresenter.Update`, before: total 2875.9 ms; `AudioOutput.Play` 2681.1 (93.2%), of which
`StaticVoices` 555.4, `Source` 450.0, `ToStereo16` 366.0, `Mix` 256.9.

Viewer log, after (`viewer-20261209-190359-10248.log`):

```
19:05:32.322 WARN [audio] SLOW SOUND 409 ms: advance 6.9, reclaim 0, loops 0, soundscape 0.2, starting 401.2, voice 0.7
19:05:32.324 WARN [render] SLOW FRAME 2718 ms: sound 409, camera 472.1, project 0, advance 1834.8, capture 0, hud 2.1, draw 0
```

Trace, after: total 581.0 ms under `SoundPresenter.Update`; `AudioOutput.Play` 378.2, `StaticChannelsFull` 231.1,
`IsPlaying` 62.0, `Source` 59.6, `ToStereo16` 58.3.

UI gate phase 2 on B932 (`eea5381a4`), the failing run's viewer log (`viewer-20261209-183448-32840.log`): `SLOW SOUND
1912 ms` and `SLOW SOUND 1612 ms` at the two end jumps; 5,838 `NoStaticChannel` refusals after the second. Earlier logs
the same day, 16:07 to 17:09, each show one `SLOW SOUND` of 1874 to 3663 ms.

## Verdict

Sound "starting" on the opening skip to tick 57500 fell from 2717 ms to 401 ms under the same trace. The remaining
cost is the channel check while all 64 static channels are full (`StaticChannelsFull`, 231 ms of the run).
