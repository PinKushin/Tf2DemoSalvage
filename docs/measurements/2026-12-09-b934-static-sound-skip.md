# B934: a skip's static sounds, before and after (2026-12-09)

## Environment

- Commit: `f9856409c` (main after B932) for "before"; the working tree that became `643a842b3` for "after". One run each.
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
`IsPlaying` 62.0, `Source` 59.6, `ToStereo16` 58.3. Inclusive times, so `IsPlaying` is counted inside
`StaticChannelsFull` where it is called from there (and from `Reclaim` otherwise).

UI gate phase 2 on B932 (`eea5381a4`), the failing run's viewer log (`viewer-20261209-183448-32840.log`):

```
18:46:32.579 WARN [audio] SLOW SOUND 1912 ms: advance 1.1, reclaim 0, loops 0, soundscape 0, starting 1910.7, voice 0
18:46:36.508 WARN [audio] SLOW SOUND 1612 ms: advance 0.7, reclaim 0, loops 0, soundscape 0, starting 1610.9, voice 0
18:46:36.508 WARN [render] SLOW FRAME 2132 ms: sound 1611.7, camera 7.4, project 0, advance 512.9, capture 0, hud 0.2, draw 0
```

From the second end jump (`seek to 57551`, 18:46:34.886) to the log's end (18:46:44): 6,722 `sound start tick` lines
(each a start that reached the sink), 5,838 `sound started no voice (NoStaticChannel)`, 749 `sound started no voice
(NoSource)`, 8,057 `sound stop tick`. Counted with `grep -c` over the log from that line. The starts fall between
18:46:34.905 and 18:46:36.508. The first end jump, log lines 619858 to 650983, counted the same way: 6,723
`sound start tick`, 5,308 `NoStaticChannel`, 1,278 `NoSource` (each phrase matched whole; the bare word also matches
the separate `a sound was not started` line). The log has eight `SLOW SOUND` lines in all; the two above are the end jumps' (the
others include 782 ms at 18:37:09, not an end jump).

Earlier logs the same day, 16:07 to 17:09 (`viewer-20261209-160754-30980`, `-161247-21992`, `-161752-42552`,
`-162232-2900`, `-165835-27232`, `-170110-34636`, `-170357-3052`, `-170636-4532`): each has three `SLOW SOUND` lines, of
which one is over 1,000 ms (1874 to 3663 ms) and follows a `seek to 57551` (checked by Sonnet, review round 2). The
three other logs in that span (`-161036-27516`, `-162017-39984`, `-162457-40836`) never seek to 57551; their largest
`SLOW SOUND` is 706, 667 and 673 ms (Fable, review round 3).

The gate's summary line for that run: `Failed!  - Failed: 1, Passed: 85, Skipped: 9, Total: 95`, the failure
`Transport_JumpToEnd_MovesTheScrubBar`, `COMException : Operation timed out` at `TransportUiTests.cs:164`.

## Verdict

Sound "starting" on the opening skip to tick 57500 fell from 2717 ms to 401 ms under the same trace. The remaining
cost is the channel check while all 64 static channels are full (`StaticChannelsFull`, 231 ms of the run).
