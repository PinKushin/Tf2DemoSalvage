# B933 — the opening stall on z1800, before and after classifying in chunks (2026-12-13)

**Question:** where do the opening seconds of `z1800.dem` opened at `--tick 20000` go, and does the classification of
B932 cause them?

## Environment

- Machine: the owner's desktop, every run under `run-exclusive.ps1`, nothing else holding the lock. Load before and
  after each run not recorded.
- Before: `cdf5f42d4` (d283-merge, B937 merged). After: branch `fix/b933-classify-in-chunks` on top of it.
- Viewer: Debug build, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --measure 10`, or `--measure 60` where
  marked.
- Probe: Release, `classify-contention z1800 6`, and `classify-contention z1800 6 20000` for the jump.

## Raw output

Viewer log, before (`viewer-20261213-154319-26984.log`):

```
15:45:01.342 WARN [render] SLOW MOMENT 26131 ms: sample 13320.3, drawlist 502.8, models 1.9, pose 14.2 ...
15:45:01.377      [render] rewind rebuilt entities from 6 ticks before 6 in 18357.5 ms over 0 frames
15:45:03.507 WARN [render] SLOW FRAME 20503 ms: sound 61.1, camera 461, project 0, advance 18624.6, capture 0.1, hud 1356.1, draw 0; unaccounted 0 ms; gc 1407/337/1 paused 4969 ms
15:45:05.689      [render] rewind rebuilt entities from 133 ticks before 20000 in 1454.6 ms over 25 frames
```

Probe, before (whole tracks under the sampling lock):

```
control: PropsAt(6) with no classifier in 73.2 ms
  PropsAt(853) waited 1922.7 ms, 14528 ms into classification
classification: 19114 ms; 1008 PropsAt calls meanwhile, worst 1922.7 ms
```

Probe, chunks of 256 ticks, no giving way:

```
control: PropsAt(6) with no classifier in 78.3 ms
classification: 19180 ms; 5656 PropsAt calls meanwhile, worst 121.0 ms
```

Viewer, chunks of 256 ticks, with the drawlist parts now logged (`viewer-20261213-161651-15800.log`):

```
16:18:05.552 WARN [render] SLOW MOMENT 1988 ms: sample 72.4, drawlist 1913 (prepare 1912.2, players 0.2, place 0, filters 0.6), ...
16:18:12.697      [render] rewind rebuilt entities from 6 ticks before 6 in 14903.2 ms over 0 frames
```

`dotnet-trace` of that build (speedscope, time under each frame summed over every thread): 12,280 ms under
`DemoTimeline.HiddenPropAt`, of it 10,300 ms in `Lock.TryEnterSlow`.

Probe, chunks of 32 ticks and the classifier giving way to a waiting frame:

```
control: PropsAt(6) with no classifier in 76.3 ms
classification: 683822 ms; 694726430 PropsAt calls meanwhile, worst 76.0 ms
```

Viewer, the same build (`viewer-20261213-164904-30336.log`, then `viewer-20261213-165236-31504.log` at `--measure 60`):

```
16:50:16.679 WARN [render] SLOW MOMENT 2135 ms: sample 67, drawlist 66.7 (prepare 22.6, players 11, place 0.3, filters 32.8), models 1800.9, pose 174.7 ...
16:50:17.409      [render] rewind rebuilt entities from 6 ticks before 6 in 4247.2 ms over 0 frames
16:53:49.541      [render] rewind rebuilt entities from 6 ticks before 6 in 3684.9 ms over 0 frames
16:53:51.224 WARN [render] SLOW FRAME 5384 ms: sound 63.6, camera 451.3, project 0, advance 3781.3, capture 0.1, hud 1087.1, draw 0; ...
16:53:57.116      [render] rewind rebuilt entities from 133 ticks before 20000 in 4979.1 ms over 25 frames
16:54:05.447      [demo] timeline listings classified in 25813 ms
```

Viewer, adding a 1 ms gap after each frame's release before the classifier takes the lock
(`viewer-20261213-171546-9200.log`, `--measure 60`):

```
17:17:07.788      [render] rewind rebuilt entities from 6 ticks before 6 in 4047.0 ms over 0 frames
17:17:15.718      [render] rewind rebuilt entities from 133 ticks before 20000 in 5239.8 ms over 25 frames
17:17:25.159      [demo] timeline listings classified in 27109 ms
```

Viewer, the control on `cdf5f42d4` at `--measure 60` (`viewer-20261213-171951-35956.log`):

```
17:21:05.336 WARN [render] STALL (moment) uploading 11068755 vertices took 882 ms because the model set grew to 1390
17:21:05.469 WARN [render] SLOW MOMENT 2906 ms: sample 226, drawlist 1311.1, models 1218.5, pose 123.5 ...
17:21:19.359 WARN [render] SLOW MOMENT 14389 ms: sample 732.7, drawlist 13125.4, models 2.4, pose 7.1 ...
17:21:19.432      [render] rewind rebuilt entities from 6 ticks before 6 in 18146.8 ms over 0 frames
17:21:23.468      [render] rewind rebuilt entities from 133 ticks before 20000 in 1461.6 ms over 25 frames
17:22:09.235      [render] model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 44641 ms (lookback 154, skipped ticks 24, building 43918, ...
17:22:10.896 WARN [render] SLOW FRAME 47465 ms: sound 165, camera 531.5, project 0, advance 46356, capture 0, hud 412.5, draw 0; unaccounted 0 ms; gc 3835/775/4 paused 12821 ms
```

Probe, `classify-contention z1800 6 20000`: the jump's `PropsAt` on a fresh timeline, then on one classified to the end:

```
control: PropsAt(6) with no classifier in 75.4 ms
jump: PropsAt(20000) unclassified in 2915 ms
jump: PropsAt(20000) classified in 9 ms
```

Viewer, classifying every track through the opening `--tick` first, then the rest (`viewer-20261213-174142-23340.log`,
`--measure 60`):

```
17:43:03.529 WARN [render] SLOW MOMENT 2017 ms: sample 155.9, drawlist 59.2 (prepare 16.2, players 7.9, place 0.2, filters 34.8), models 1554.9, pose 123.4 ...
17:43:04.087 WARN [render] SLOW MOMENT 1039 ms: sample 510.7, drawlist 5.2 (prepare 3.5, players 0.8, place 0, filters 0.8), models 2.1, pose 13.4 ...
17:43:04.132      [render] rewind rebuilt entities from 6 ticks before 6 in 3826.6 ms over 0 frames
17:43:05.791 WARN [render] SLOW FRAME 5501 ms: sound 72.8, camera 422.7, project 0, advance 3922, capture 0.1, hud 1083.4, draw 0; unaccounted 0 ms; gc 407/94/0 paused 1468 ms
17:43:08.021      [render] rewind rebuilt entities from 133 ticks before 20000 in 1508.2 ms over 25 frames
17:43:20.296      [demo] timeline listings classified in 26131 ms
17:43:59.162      [render] model decals: a seek to 20000 replayed ticks 18374-19999, posing 834 of them, in 49968 ms (lookback 143, skipped ticks 19, building 48952, ...
17:44:00.420 WARN [render] SLOW FRAME 52438 ms: sound 164.1, camera 602.6, project 0, advance 51653.1, capture 0, hud 18.2, draw 0; unaccounted 0 ms; gc 4275/859/3 paused 13797 ms
```

Viewer, review 2's build: the 1 ms gap deleted, the first tick asked of the session (`viewer-20261213-182007-30112.log`,
`--measure 60`):

```
18:21:14.531      [demo] timeline listings classified through tick 20000 first
18:21:23.933 WARN [render] STALL (moment) uploading 11068755 vertices took 1384 ms because the model set grew to 1390
18:21:24.143 WARN [render] SLOW MOMENT 2454 ms: sample 178.7, drawlist 63.9 (prepare 22.3, players 10.6, place 0.2, filters 30.8), models 1890.2, pose 183.8 ...
18:21:25.056 WARN [render] SLOW MOMENT 1743 ms: sample 867.8, drawlist 3.3 (prepare 0.9, players 1.2, place 0, filters 1.2), models 2.2, pose 7.9 ...
18:21:25.345 WARN [render] SLOW MOMENT 398 ms: sample 196.3, drawlist 1 (prepare 0.3, players 0.2, place 0, filters 0.5), models 0.2, pose 4.8 ...
18:21:25.452 WARN [render] SLOW MOMENT 210 ms: sample 103.2, drawlist 1.3 (prepare 0.4, players 0.3, place 0, filters 0.6), models 0.4, pose 1.8 ...
18:21:25.453      [render] rewind rebuilt entities from 6 ticks before 6 in 5120.7 ms over 0 frames
18:21:27.546 WARN [render] SLOW FRAME 7231 ms: sound 67.4, camera 515.4, project 0, advance 5243.1, capture 0.2, hud 1405.1, draw 0; unaccounted 0.1 ms; gc 437/103/0 paused 1836 ms
18:21:30.233      [render] rewind rebuilt entities from 133 ticks before 20000 in 1851.8 ms over 25 frames
18:21:41.905      [demo] timeline listings classified in 27374 ms
measured 60 seconds of playback, 58 samples (38 rebuild reports), ending at tick 23790; 3747 frames, mean 16.02 ms
```

Viewer, round 8: the longest classifier hold logged (`viewer-20261213-191535-23288.log`, then with the track named,
`viewer-20261213-192418-35168.log`):

```
19:17:17.039      [demo] timeline listings classified in 25788 ms, longest hold 1109.5 ms
19:26:03.499      [demo] timeline listings classified in 29647 ms, longest hold 1378.3 ms (entity 9 frames 18283 to 18315)
```

Probe trace (`dotnet-trace collect` over `classify-contention z1800 6 20000`, Release, `dotnet-trace report topN
--inclusive`): classification 18.98% of the run, of it `ScenePropTrack.ClassifyListingsThrough` 14.74%, and
`TrackSlots.DescendantsStateChangesAfter` 7.54% inclusive, 7.42% exclusive.

Viewer, round 8 with the hierarchy's change index (`viewer-20261213-194915-29804.log`, `--measure 60`):

```
19:50:29.920      [demo] timeline listings classified through tick 20000 first
19:50:35.120      [demo] timeline listings classified in 5200 ms, longest hold 18.7 ms (entity 168 frames -2147483647 to 1)
19:50:35.972 WARN [render] STALL (moment) uploading 11068755 vertices took 1158 ms because the model set grew to 1390
19:50:36.511 WARN [render] SLOW MOMENT 2141 ms: sample 72.2, drawlist 61.5 (prepare 14.3, players 14.6, place 0.3, filters 32.3), models 1450.8, pose 527 ...
19:50:37.098 WARN [render] SLOW MOMENT 1107 ms: sample 549.4, drawlist 3 (prepare 0.6, players 1.1, place 0, filters 1.3), models 2.8, pose 11.7 ...
19:50:37.140      [render] rewind rebuilt entities from 6 ticks before 6 in 4061.4 ms over 0 frames
19:50:41.319      [render] rewind rebuilt entities from 133 ticks before 20000 in 1498.0 ms over 25 frames
measured 60 seconds of playback, 57 samples (37 rebuild reports), ending at tick 23785; 3688 frames, mean 16.27 ms
```

Viewer, the same build in Release (`viewer-20261213-195809-15384.log`, `--measure 60`):

```
19:59:25.837      [demo] timeline listings classified in 4931 ms, longest hold 1191.8 ms (entity 15 frames 17515 to 17547)
19:59:26.228 WARN [render] STALL (moment) uploading 11068755 vertices took 1142 ms because the model set grew to 1390
19:59:26.375 WARN [render] SLOW MOMENT 1802 ms: sample 60.2, drawlist 54.8 (prepare 15.5, players 9.6, place 0.2, filters 29.5), models 1529.6, pose 135.5 ...
19:59:27.010 WARN [render] SLOW MOMENT 1216 ms: sample 603.2, drawlist 2.3 (prepare 0.6, players 0.8, place 0, filters 0.8), models 2, pose 9.2 ...
19:59:27.053      [render] rewind rebuilt entities from 6 ticks before 6 in 3803.0 ms over 0 frames
19:59:28.716 WARN [render] SLOW FRAME 5481 ms: sound 77.1, camera 435, project 0, advance 3891.1, capture 0.2, hud 1077.3, draw 0; unaccounted 0.1 ms; gc 456/106/0 paused 1578 ms
measured 60 seconds of playback, 58 samples (37 rebuild reports), ending at tick 23777; 3746 frames, mean 16.02 ms
```

Allocation trace of the Release opening (`dotnet-trace collect --providers Microsoft-Windows-DotNETRuntime:0x1:5`, then
`alloc-trace <trace> 6 all <from> <to> any`), before (window 60 to 69 s, `viewer-20261213-200623-17264.log`):

```
34687 large ticks over 9.0 s; 6913 MB, 15371 MB per 20 s
    3106 MB/20s  Tf2DemoSalvage.Scene.WorldVertex[]
            3011 MB/20s  Tf2DemoSalvage.Scene.EntityModelSet.PackModels(...)
    1004 MB/20s  System.Nullable`1[Tf2DemoSalvage.Scene.MapTexture][]
             992 MB/20s  Tf2DemoSalvage.Scene.MapAssets.LoadUnderGate(class System.String,bool) <- Tf2DemoSalvage.Scene.ModelLoader.Geometry(...)
     788 MB/20s  System.Nullable`1[Tf2DemoSalvage.Scene.MapCubemap][]
     549 MB/20s  System.Nullable`1[Tf2DemoSalvage.Scene.MapDetail][]
     513 MB/20s  System.Nullable`1[Tf2DemoSalvage.Scene.MapBump][]
20:07:30.271 WARN [render] SLOW FRAME 5540 ms: ... gc 420/98/0 paused 1540 ms
```

After the material lists are appended (`Appended<T>`; window 50 to 75 s, `viewer-20261213-202536-24800.log`): the four
nullable array types are gone from the top types.

```
85157 large ticks over 25.0 s; 14423 MB, 11543 MB per 20 s
    3353 MB/20s  Tf2DemoSalvage.Scene.WorldVertex[]
     768 MB/20s  System.Single[]
     646 MB/20s  System.Byte[]
     506 MB/20s  Tf2DemoSalvage.Core.Scene.SceneProp
20:26:39.494 WARN [render] SLOW MOMENT 1191 ms: sample 590.1, drawlist 3.2 (prepare 0.6, players 1.2, place 0, filters 1.3), models 7, pose 5.9 ...
20:26:41.289 WARN [render] SLOW FRAME 5450 ms: ... gc 400/88/0 paused 1467 ms
```

After `PackModels` reserves `PackHeadroom` (65,536 vertices) past what it needs (window 54 to 60 s,
`viewer-20261213-204737-28152.log`, commit 147f88ac7 plus the change): `WorldVertex[]` is gone from the top types, and
`PackModels` allocates 30 MB per 20 s of `Int32[]`, where it allocated 3,011 MB per 20 s of `WorldVertex[]`.

```
24923 large ticks over 5.8 s; 2955 MB, 10275 MB per 20 s
    2224 MB/20s  thread 3236 under Tf2DemoSalvage.Core.Scene.StateCopy.Of
    1761 MB/20s  thread 19956 under Tf2DemoSalvage.Scene.EntityModelSet.AdvanceCorpses
    1750 MB/20s  thread 28444 under Tf2DemoSalvage.Presentation.ViewerSession.RenderFrame
    1510 MB/20s  thread 31144 under Tf2DemoSalvage.Core.Scene.DemoTimeline.BuildTimeline
    1022 MB/20s  thread 19956 under Tf2DemoSalvage.Scene.EntityModelSet.Add
     832 MB/20s  thread 3236 under Tf2DemoSalvage.Core.Scene.ClientEntityList.UpdateClientSideAnimations
     708 MB/20s  thread 36580 under Tf2DemoSalvage.Core.Scene.DemoTimeline.InterpolatesAfterTheFrame
    1093 MB/20s  System.Byte[]
     514 MB/20s  System.ValueTuple`3[System.Int32,Tf2DemoSalvage.Core.Scene.ScenePropTrack,System.Nullable`1[System.ValueTuple`2[System.Int32,System.Int32]]][]
              30 MB/20s  Tf2DemoSalvage.Scene.EntityModelSet.PackModels(...)
20:48:34.541 WARN [render] STALL (moment) uploading 11068755 vertices took 1211 ms because the model set grew to 1390
20:48:35.308 WARN [render] SLOW MOMENT 1144 ms: sample 565.7, drawlist 2.3 (prepare 0.5, players 0.8, place 0, filters 0.9), models 3.3, pose 13.5 ...
20:48:35.351      [render] rewind rebuilt entities from 6 ticks before 6 in 3565.1 ms over 0 frames
20:48:37.142 WARN [render] SLOW FRAME 5376 ms: ... gc 396/90/0 paused 1398 ms
```

The same build untraced (`viewer-20261213-204139-12556.log`, `--measure 60`):

```
20:42:50.833 WARN [render] STALL (moment) uploading 11068755 vertices took 1321 ms because the model set grew to 1390
20:42:51.556 WARN [render] SLOW MOMENT 1084 ms: sample 537, drawlist 2.1 (prepare 0.5, players 0.8, place 0, filters 0.8), models 2.1, pose 13.5 ...
20:42:53.170 WARN [render] SLOW FRAME 5275 ms: ... gc 420/95/0 paused 1415 ms
```

The pause barely moved (1,467 to 1,398 and 1,415 ms) with about 1.35 GB less allocated in the frame (arithmetic, from
the rates): the collections are paid for the rest of the list above, mostly `StateCopy.Of` and the corpse advance, and
`sample` stays 537 to 566 ms. Every run today, the 17:19 control included, also holds the seek to 20000 for 46 to 58 s
(`window thread dispatched nothing for 46377 ms`): that is B938, not this branch.

### The playback snapshot (B940)

A CPU trace of the opening (`dotnet-trace collect`, default profile; `cpu-trace <trace> 64.8 66 <render thread> 45`)
put the rewind's `sample` moment under `TimelineMoments.PlayersAt`, `DemoPlayback.Replay` and then `Recorded`, which calls
`DemoHost.Checkpoint`, a whole `StateCopy.Of` of the host:

```
thread 15652: 419 samples in 1.2 s
  57.3%  Tf2DemoSalvage.Core.Scene.DemoPlayback.AdvanceTo(float64,bool)
  56.3%  Tf2DemoSalvage.Core.Scene.DemoPlayback.Replay(...)
  32.2%  Tf2DemoSalvage.Core.Scene.StateCopy.Of(!!0,class System.Collections.Generic.IReadOnlySet`1<class System.Object>)
  32.2%  Tf2DemoSalvage.Core.Scene.DemoHost.Checkpoint()
  32.2%  Tf2DemoSalvage.Core.Scene.DemoPlayback.Recorded()
```

The same copy runs every 5 demo seconds while playing (`ViewerPresenter.SnapshotSeconds`), and every one is a camera
hitch. Before (`viewer-20261213-204139-12556.log`, the slow frames whose `camera` is over 100 ms, after the seek):

```
20:43:43.675 WARN [render] SLOW FRAME 292 ms: sound 1.2, camera 287.5
20:43:48.890 WARN [render] SLOW FRAME 303 ms: sound 3.1, camera 288.1
20:43:54.193 WARN [render] SLOW FRAME 282 ms: sound 1.3, camera 277.4
20:43:59.405 WARN [render] SLOW FRAME 311 ms: sound 2.3, camera 296.2
```

The new line timing each snapshot (`viewer-20261213-213306-34488.log`, the copier as it was):

```
21:34:17.444      [render] playback snapshot at tick 0 took 291.6 ms, 24 generation 0 collections
21:35:10.750      [render] playback snapshot at tick 20041 took 263.5 ms, 28 generation 0 collections
21:35:15.983      [render] playback snapshot at tick 20376 took 282.2 ms, 23 generation 0 collections
21:35:21.195      [render] playback snapshot at tick 20710 took 269.4 ms, 27 generation 0 collections
21:35:26.380      [render] playback snapshot at tick 21044 took 258.3 ms, 28 generation 0 collections
21:35:31.606      [render] playback snapshot at tick 21378 took 280.4 ms, 26 generation 0 collections
21:35:36.894      [render] playback snapshot at tick 21714 took 333.5 ms, 25 generation 0 collections
```

Tried and not kept: memoising `Immutable` and `HasReferences` alone (hitches 264 to 313 ms,
`viewer-20261213-211148-24356.log`), and the reuse of an earlier copy (`prior`, D217 step 3): the second snapshot then
created about 10,000 objects instead of about 100,000, and still took 284.7 to 355.5 ms
(`viewer-20261213-213927-34608.log`), because comparing reads every field through reflection as copying did.

After the copier clones each object and array whole and writes back only a reference whose copy is another object
(`viewer-20261213-223053-8756.log`, then `viewer-20261213-224112-34216.log` with the pause added to the line):

```
22:31:51.537      [render] rewind rebuilt entities from 6 ticks before 6 in 2846.7 ms over 0 frames
22:31:51.462 WARN [render] SLOW MOMENT 943 ms: sample 462.8, drawlist 7.4 (prepare 0.7, players 6, place 0, filters 0.8), models 2.1, pose 1...
22:31:52.866 WARN [render] SLOW FRAME 4196 ms: sound 69.8, camera 420.1, project 0, advance 2962.6, capture 0.1, hud 743.6, draw 0; unaccounted 0.1 ms; gc 294/70/0 paused 1089 ms
22:31:51.708      [render] playback snapshot at tick 0 took 185.7 ms, 20 generation 0 collections
22:32:44.284      [render] playback snapshot at tick 20042 took 187.9 ms, 13 generation 0 collections
22:32:49.458      [render] playback snapshot at tick 20376 took 236.2 ms, 16 generation 0 collections
22:32:54.583      [render] playback snapshot at tick 20710 took 181.5 ms, 17 generation 0 collections
22:32:59.697      [render] playback snapshot at tick 21044 took 181.1 ms, 14 generation 0 collections
22:33:04.813      [render] playback snapshot at tick 21378 took 202.4 ms, 18 generation 0 collections
22:33:09.910      [render] playback snapshot at tick 21713 took 151.9 ms, 10 generation 0 collections
22:42:07.171      [render] playback snapshot at tick 0 took 186.0 ms, 19 generation 0 collections paused 71.1 ms
22:43:00.273      [render] playback snapshot at tick 20042 took 186.2 ms, 12 generation 0 collections paused 57.3 ms
22:43:05.380      [render] playback snapshot at tick 20376 took 175.0 ms, 13 generation 0 collections paused 60.2 ms
22:43:10.518      [render] playback snapshot at tick 20710 took 201.0 ms, 17 generation 0 collections paused 80.4 ms
22:43:15.630      [render] playback snapshot at tick 21045 took 165.4 ms, 13 generation 0 collections paused 62.7 ms
```

Under `DemoPlayback.Recorded` after the change (`cpu-trace <trace> 0 143 <render thread> 12
under:Tf2DemoSalvage.Core.Scene.DemoPlayback.Recorded`), leaves: `MemberwiseClone` 37.8%, the identity map's hashing
16.5%, `FieldAccessor.SetValue` 15.2%, `Array.InternalGetValue` 14.6%. The pause is 57 to 80 ms of each.

After the snapshots move off the render thread to the recorder behind playback (B940; working tree on `18ae36035`,
Release, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --measure 60` under `run-exclusive.ps1`, nothing else
holding the lock; `viewer-20261213-233055-30564.log`). The `playback snapshot` line is logged by the render thread when
it sees a new snapshot, so its time is when the frame read it, not when the recorder copied it:

```
23:32:41.569      [render] playback snapshot at tick 20041 took 251.3 ms, 20 generation 0 collections paused 104.7 ms
23:32:46.610      [render] playback snapshot at tick 20375 took 231.3 ms, 19 generation 0 collections paused 100.6 ms
23:32:51.975      [render] playback snapshot at tick 20709 took 223.3 ms, 19 generation 0 collections paused 106.2 ms
23:32:57.436      [render] playback snapshot at tick 21043 took 260.1 ms, 20 generation 0 collections paused 117.9 ms
23:33:02.353      [render] playback snapshot at tick 21378 took 218.7 ms, 16 generation 0 collections paused 100.4 ms
23:33:07.336      [render] playback snapshot at tick 21713 took 185.0 ms, 11 generation 0 collections paused 69.2 ms
23:33:12.345      [render] playback snapshot at tick 22047 took 178.4 ms, 11 generation 0 collections paused 70.1 ms
23:33:17.631      [render] playback snapshot at tick 22381 took 201.8 ms, 11 generation 0 collections paused 73.8 ms
23:33:22.684      [render] playback snapshot at tick 22715 took 232.4 ms, 11 generation 0 collections paused 82.8 ms
23:33:27.646      [render] playback snapshot at tick 23049 took 199.6 ms, 11 generation 0 collections paused 77.1 ms
23:33:32.656      [render] playback snapshot at tick 23383 took 195.0 ms, 12 generation 0 collections paused 82.5 ms
23:33:37.735      [render] playback snapshot at tick 23717 took 189.0 ms, 11 generation 0 collections paused 75.8 ms
```

Every slow frame of 100 ms or more after the jump's 46 s frame (B938), 23:32:41 to 23:33:40:

```
23:32:44.071 WARN [render] SLOW FRAME 143 ms: sound 0.6, camera 4.5, project 0, advance 137.3, capture 0, hud 0.5, draw 0; unaccounted 0 ms; gc 10/3/0 paused 37 ms
23:32:49.510 WARN [render] SLOW CAMERA 445 ms: fly 0, view 0, device 440.8, particles 4.4
23:32:49.520 WARN [render] SLOW FRAME 474 ms: sound 9.3, camera 445.2, project 0, advance 18.7, capture 0, hud 0.5, draw 0; unaccounted 0 ms; gc 16/5/0 paused 114 ms
23:32:57.424 WARN [render] SLOW FRAME 442 ms: sound 2.6, camera 11, project 0, advance 19.7, capture 0, hud 408.4, draw 0; unaccounted 0 ms; gc 22/5/0 paused 117 ms
23:33:14.450 WARN [render] SLOW FRAME 208 ms: sound 3, camera 22, project 0, advance 3.2, capture 0, hud 179.7, draw 0; unaccounted 0 ms; gc 4/3/0 paused 25 ms
23:33:14.696 WARN [render] SLOW CAMERA 239 ms: fly 0, view 0, device 219.2, particles 19.7
23:33:14.700 WARN [render] SLOW FRAME 250 ms: sound 3.9, camera 238.9, project 0, advance 6.5, capture 0, hud 0.5, draw 0; unaccounted 0 ms; gc 4/0/0 paused 23 ms
23:33:33.362 WARN [render] SLOW FRAME 188 ms: sound 3.8, camera 3.8, project 0, advance 5.9, capture 0, hud 174.4, draw 0; unaccounted 0 ms; gc 3/1/0 paused 23 ms
```

The same window on the build before (`viewer-20261213-224112-34216.log`) had a slow frame with `camera` 176.5 to 205.5 ms
at each snapshot (22:43:00.293, 05.404, 10.524, 15.652). Now 12 snapshots in that window and no camera over 100 ms at one:
the two left are `device` (a model's first draw, the c_flamethrower's at 49.5 s), the three `hud` ones unexplained.
One of those, 408.4 ms at 23:32:57.424, carries a 117 ms pause and comes 12 ms before the snapshot at tick 21043 is
read, whose copy paused 117.9 ms: the copy's collections stop every thread, so that pause plausibly lands in the frame.
That is *not established*; the other two `hud` frames fall at no snapshot.

### The first model upload, moved to the load (B933 part 1)

Before, the B940 build above (`viewer-20261213-233055-30564.log`):

```
23:31:41.754      [render] precached models in 2593 ms (1372 packed of 1283 offered, 83 of them item attachments, 11068275 vertices)
23:31:46.382      [render] precached models in 486 ms (1372 packed of 1283 offered, 83 of them item attachments, 11068275 vertices)
23:31:49.978 WARN [render] STALL (moment) uploading 11068755 vertices took 1252 ms because the model set grew to 1390
23:31:50.128 WARN [render] SLOW MOMENT 1598 ms: sample 57.4, drawlist 71.5 (prepare 26.3, players 8.5, place 0.3, filters 36.3), models 1308, pose 137.1 ...
23:31:50.504      [render] rewind rebuilt entities from 6 ticks before 6 in 2845.5 ms over 0 frames
23:31:52.198 WARN [render] SLOW FRAME 4555 ms: sound 63.2, camera 487.9, project 0, advance 2957, capture 0.1, hud 1047.2, draw 0; unaccounted 0.1 ms; gc 375/88/0 paused 1297 ms
```

After `MomentScene.UploadPrecached` (working tree on `46254f05e`, Release, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem
--tick 20000 --measure 30` under `run-exclusive.ps1`; `viewer-20261213-235453-36108.log`):

```
23:55:39.675      [render] precached models in 2780 ms (1372 packed of 1283 offered, 83 of them item attachments, 11068275 vertices)
23:55:44.401      [render] precached models in 493 ms (1372 packed of 1283 offered, 83 of them item attachments, 11068275 vertices)
23:55:44.941 WARN [render] STALL (precache) uploading 11068275 vertices took 539 ms because the model set grew to 1372
23:55:47.924 WARN [render] STALL (moment) uploading 480 vertices took 153 ms because the model set grew to 1390
23:55:48.065 WARN [render] SLOW MOMENT 481 ms: sample 57.9, drawlist 63.6 (prepare 20.9, players 12.6, place 0.3, filters 29.8), models 208, pose 128.1 ...
23:55:48.516      [render] rewind rebuilt entities from 6 ticks before 6 in 2200.5 ms over 0 frames
23:55:49.986 WARN [render] SLOW FRAME 3688 ms: sound 64.5, camera 460.3, project 0, advance 2321.1, capture 0.2, hud 841.5, draw 0; unaccounted 0 ms; gc 333/82/0 paused 1158 ms
measured 30 seconds of playback, 29 samples (19 rebuild reports), ending at tick 21965; 1880 frames, mean 15.96 ms
```

Verdict, one run each: the whole set's upload moved out of the first moment to the load, and took 539 ms there against
1,252 in the frame. Whether the difference is the frame's collections is *not established*. The first moment still
uploads 18 models the precache did not pack (1,372 to 1,390), 153 ms for 480 vertices. Which models those are, and
whether the engine precaches them, is *not read*.

The `--measure` summaries (stdout) of the control run (`viewer-20261213-171951-35956.log`), then of the run classifying
through the opening tick first (`viewer-20261213-174142-23340.log`):

```
measured 60 seconds of playback, 58 samples (43 rebuild reports), ending at tick 23761; 4222 frames, mean 14.21 ms
measured 60 seconds of playback, 58 samples (38 rebuild reports), ending at tick 23728; 3883 frames, mean 15.45 ms
```

## Verdict

- The 18 s stall was the **opening rewind to tick 6**, not the seek to 20000, and it was B932's classifier holding
  the sampling lock: first for a whole track at a time (`sample`), then, in chunks, for each holstered weapon's
  `HiddenPropAt` (`drawlist` → `prepare`), because `Lock` lets the releasing thread re-enter ahead of a waiter.
- After: the opening rewind 3.7 to 5.1 s, down from 18.1 to 18.4 s (14.9 s with chunks alone), the frame holding it
  5.4 to 7.2 s, down from 20.5 s (the one control slow frame quoted here). Inside it, one slow moment of about 2 s is
  mostly `models` (1,554.9 to 1,890.2 ms), the first model upload; the rest of the rewind is not broken down by these
  lines.
- The giving way starves the classifier under a frame thread that never pauses (the probe, 684 s). In the viewer it
  finishes in 25.8 to 27.4 s. The probe's 19.1 s is a Release build calling back to back, not the Debug viewer, so the
  two are not a like-for-like cost of giving way.
- The jump to 20000 took 5.0 to 5.2 s over 25 frames with giving way alone, against 1.46 s on the control: the jump
  arrived before classification reached tick 20000, and the window thread classified what it asked for (the probe:
  2,915 ms unclassified, 9 ms classified). The 1 ms gap did not change it, and was deleted in review 2. Classifying every track through the opening
  tick first brought it back to 1.51 s.
- Not this bug: the last slow frame of the control and of the run classifying through the opening tick first, 47.5 s
  and 52.4 s, coincides with the model
  decals' seek replay of 44.6 and 50.0 s (B938). The frame counts cannot say whether that frame is inside the 60 s:
  `--measure` counts playback seconds, and 3,883 frames at a mean of 15.45 ms is 60 s either way. The slow frame,
  logged at 17:44:00.420 and 52,438 ms long with `advance` 51,653.1, began at 17:43:07.98, 39 ms before the jump's
  line, so the replay's line (17:43:59.162) lies inside it; that its `advance` ran the replay is inferred. The window
  thread dispatched no message from 17:43:07.92 to 17:44:00.09 (52,165 ms back from the line below, arithmetic), which
  covers the replay's line; on the control, 47,465 ms back from 17:22:10.896, covering its replay line at 17:22:09.235.
  (Withdrawn in review 4: that no per-second `frame rate N fps` line falls in that window; in both logs the first such
  line comes only after the replay, below.)

  ```
  viewer-20261213-174142-23340.log  17:44:00.086 [viewer] window thread dispatched nothing for 52165 ms, until now
  viewer-20261213-174142-23340.log  17:44:01.466 [render] frame rate 61 fps (0 worst, 17636 best), 19.3 ms; ...
  viewer-20261213-171951-35956.log  17:22:10.896 [viewer] window thread dispatched nothing for 47465 ms, until now
  viewer-20261213-171951-35956.log  17:22:11.934 [render] frame rate 99 fps (0 worst, 17361 best), 504.3 ms; ...
  ```
- Review 2's build, one run: the jump 1,851.8 ms, against 1,508.2 with the gap and 1,461.6 on the control; the opening
  rewind 5,120.7 ms, against 3,684.9 to 4,247.2 on the earlier builds, with a second slow moment of 867.8 ms in `sample`.
  One run each, so whether the gap's removal or the first pass running during the rewind costs that is *not
  established*; it is still under a third of the control's 18 s.

## The 18 models that joined in the first moment (2026-12-14)

**Question:** which models joined after the precache, and does packing the level's inline models with it remove the
first moment's upload?

- Environment: Debug build, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --measure 5` (no `--tick`), through
  `run-exclusive.ps1`. Before: commit `335f6da3c`, `UploadNow`'s packed-path line raised to Warning for this one run and then
  reverted. After: `335f6da3c` plus the change that adds every `*N` the table names to `DemoModels.Precache`.
  Load before and after not recorded.
- Before, one run (`viewer-20261214-015112-27876.log`): the moment packed `*1` to `*9` and `*27` to `*35`, the level's
  inline brush models, and a later moment `*16` to `*26`.

  ```
  STALL (precache) uploading 11068275 vertices took 689 ms because the model set grew to 1372
  STALL (moment) uploading 480 vertices took 152 ms because the model set grew to 1390
  ```

- After, one run (`viewer-20261214-021206-33156.log`): no `STALL (moment)` line in the log.

  ```
  precached models in 480 ms (1411 packed of 1322 offered, 83 of them item attachments, 11069235 vertices)
  STALL (precache) uploading 11069235 vertices took 556 ms because the model set grew to 1411
  ```

**Verdict:** the late models were the level's inline models, which the engine builds with the world
(`Map_LoadModel`, engine-2011.dll `0x1013ab80`) and we packed only when a moment first showed one. Packed with the
precache, the first moment uploads nothing on this run. One run on one demo. The precache's own upload time (556 against
689 ms) is not compared: one run each.

## The rewind's residual `sample` after B940's recorder (2026-12-14)

**Question:** with the snapshot copied on the recorder's thread, what is left in the opening rewind's `sample`?

- Environment: Debug build, `TF2VIEW_AUTOPLAY=1 tf2demoview z1800.dem --tick 20000 --measure 10` through
  `run-exclusive.ps1`; traces with `dotnet-trace collect` (default profile), read with the `cpu-trace` probe on the
  render thread over the rewind's window. Before: `9d3aaabc1`. After: `9d3aaabc1` plus `DemoSchema.FindTable` by a name
  index. Load not recorded.
- Before, untraced (`viewer-20261214-024440-22456.log`) and traced (`viewer-20261214-025024-23976.log`):

  ```
  SLOW MOMENT 531 ms: sample 264, ...
  rewind rebuilt entities from 6 ticks before 6 in 2019.5 ms over 0 frames
  playback snapshot at tick 0 took 183.8 ms, 19 generation 0 collections paused 78.0 ms   (logged after the rewind)
  SLOW MOMENT 627 ms: sample 301.5, ...
  rewind rebuilt entities from 6 ticks before 6 in 2093.4 ms over 0 frames
  ```

  The traced run's render thread (`cpu-trace rewind.nettrace 60 70 728 60 under:DemoPlayback.Replay`), about 3.6 ms a
  sample:

  ```
  thread 728: 89 samples in 10 s
    71.9%  DemoHost.ReadDataTables
    39.3%  SchemaClasses.Inherits
    21.3%  EntityDecoder.FlattenEveryClass
  ```

  `DemoSchema.FindTable` was a `FirstOrDefault` over every table, and `Inherits` asks it once per table it visits, for
  every class, about ten times a class.
- After, two untraced runs (`viewer-20261214-030553-10352.log`, `viewer-20261214-030805-23496.log`) and one traced
  (`viewer-20261214-031032-35624.log`, `rewind2.nettrace`):

  ```
  SLOW MOMENT 406 ms: sample 194.8, ...   rewind ... in 1639.3 ms
  SLOW MOMENT 714 ms: sample 347.2, ...   rewind ... in 2240.7 ms
  SLOW MOMENT 459 ms: sample 229.6, ...   rewind ... in 2041.3 ms   (traced)

  thread 20140: 56 samples in 12 s   (under:DemoPlayback.Replay)
    57.1%  DemoHost.ReadDataTables      (32 samples)
     7.1%  SchemaClasses.Inherits    (two leaf lines of 2 samples each, 4 of 56, summed here)
  ```

  Inside `ReadDataTables` now: `BulkMoveWithWriteBarrier` 40.6% and `StateCopy.Reachable` 34.4% (the schema's shared
  set) as leaves.
- The frame holding the rewind, in the same runs (filed as B941 for its `hud`):

  ```
  viewer-20261214-024440-22456.log  SLOW FRAME 4107 ms: sound 68.5, camera 488.4, project 0, advance 2116.6, capture 0.1, hud 1433.1, draw 0; unaccounted 0 ms; gc 350/79/0 paused 1217 ms
  viewer-20261214-030553-10352.log  SLOW FRAME 3566 ms: sound 63.6, camera 450.4, project 0, advance 1743.2, capture 0.1, hud 1308.1, draw 0
  viewer-20261214-030805-23496.log  SLOW FRAME 3936 ms: sound 64.6, camera 450.5, project 0, advance 2349.8, capture 0.1, hud 1070.7, draw 0
  viewer-20261214-031032-35624.log  SLOW FRAME 3793 ms: sound 71.8, camera 462.3, project 0, advance 2170.3, capture 0.2, hud 1088.5, draw 0; unaccounted 0.1 ms; gc 312/74/0 paused 1141 ms
  ```

  In that last run the HUD's materials are logged as they load inside that frame (`blended 'HUD/d_images' shader
  'UnlitGeneric'` at 03:11:30.374 to `HUD\color_panel_red` at 03:11:30.782; only the HUD lines were read).

**Verdict:** on the render thread the replay's samples fell from 89 to 56 and `ReadDataTables`' from 64 to 32, one
trace each. The wall-clock lines do not separate: 1,639 to 2,241 ms after against 2,019 and 2,093 before, so run to run
noise is larger than the change. What is left in `ReadDataTables` is the parse, the flattening and the shared set. The
engine parses the payload each time a reader meets `dem_datatables` (engine-2011.dll `0x10044c90` calls `0x1002ee50`,
*read*, one whole-file reader); whether its playback pays that again on a backward jump is *not read*.

## The player appearance built in the rewind (2026-12-14)

**Question:** what fills the rest of the opening rewind, outside the replay?

- Environment: as the section above. Trace: `rewind3.nettrace` with `viewer-20261214-033525-13976.log` (rewind 2,239.1
  ms), on `a36f56d56`, render thread 16868, window 64 to 70 s, which also covers part of the load.
- Before, on the render thread under the rebuild (`FramePresenter.StepRebuild`, `MomentPresenter.ShowAs`):

  ```
  PlayerAppearances.Ensure -> DemoAppearance.Ensure   528 samples (about 1.9 s at 3.6 ms a sample, arithmetic, the rate borrowed from `rewind.nettrace` above; the probe prints the count)
  (each line below is an inclusive share of the 528; they nest, so they do not add)
    GameArchives.ReadUntimed   80.5%
    VpkArchive.ReadFile        38.8%
    DemoAppearance.Sentences   30.5%
    File.ReadAllBytes          28.6%
    WeaponRoles.Read           18.8%
    FaceSources.PrecacheLengths 17.6%
  ```

  The appearance (weapon scripts, the sound caches' sentences, the face sounds' lengths) was built by the first moment,
  which is the rewind.
- After (`a36f56d56` plus the build at the level's precache), two untraced runs on z1800:

  ```
  viewer-20261214-034849-34736.log  face sound lengths read before play in 138.8 ms at 03:49:52.028; rewind ... in 1122.0 ms at 03:49:54.626
  viewer-20261214-035100-23468.log  face sound lengths read before play in 146.5 ms at 03:51:53.976; rewind ... in 830.8 ms at 03:51:56.221
  viewer-20261214-034849-34736.log  SLOW FRAME 3127 ms: sound 67.5, camera 435.8, project 0, advance 1238.9, capture 0.2, hud 1384.9, draw 0; unaccounted 0.1 ms; gc 258/67/0 paused 952 ms
  viewer-20261214-035100-23468.log  SLOW FRAME 2504 ms: sound 62.5, camera 435.4, project 0, advance 947.6, capture 0.2, hud 1058.1, draw 0; unaccounted 0.1 ms; gc 215/55/0 paused 780 ms
  viewer-20261214-034849-34736.log  03:49:55.158 SLOW CAMERA 434 ms: fly 0, view 0.6, device 118.1, particles 315.7   (inside the 3127 ms frame)
  viewer-20261214-035100-23468.log  03:51:56.756 SLOW CAMERA 434 ms: fly 0, view 0.6, device 111.5, particles 321.5   (inside the 2504 ms frame)
  ```

**Verdict:** the appearance's last line is logged 1.5 and 1.4 s before the rewind starts (its end less its duration),
and the rewind takes 1,122 and 831 ms after, against 1,639 to 2,241 ms in the six runs above before (two before
FindTable, three after it, and this section's traced one, 2,239.1 ms, on its Environment line). Two runs after, one demo. The frame holding the rewind is still 2.5 to 3.1 s: its `hud`
is B941 and its `camera`, 435.8 and 435.4 ms by the frame lines (434 by the `SLOW CAMERA` lines), is the particles' 316 and 322 ms and the device's 118 and 112 ms.

## The spacing picked from the machine (2026-12-14)

**Question:** what spacing does `SnapshotSpacing` (D283 Q6, "memory sets it, speed caps it") pick on z1800, and does
the recorder's copy still put a slow frame on screen?

- Environment: the B933 worktree with the spacing built (uncommitted on `5bd77f205`), z1800 from the start,
  `TF2VIEW_AUTOPLAY=1`, `+fps_max 0`. The machine was loaded by other work: 563 `SLOW FRAME` lines (30 ms or more) in the
  200 s run, most with 1 to 3 generation 0 collections of their own.
- Debug, `--measure 60` (`viewer-20261214-073512-12208.log`):

  ```
  playback snapshot at tick 0 took 170.5 ms, 15 generation 0 collections paused 57.1 ms; spacing 85.7 s from 4448355492 bytes free, largest copy 55195664 bytes, replay 11.8 demo seconds a second
  ```

- Release, `--measure 200` (`viewer-20261214-074844-28144.log`):

  ```
  07:49:49.765 playback snapshot at tick 0 took 215.6 ms, 14 generation 0 collections paused 65.3 ms; spacing 79.8 s from 4790536684 bytes free, largest copy 55365784 bytes, replay 10.0 demo seconds a second
  07:51:18.348 playback snapshot at tick 5683 took 193.0 ms, 11 generation 0 collections paused 70.4 ms; spacing 85.2 s from 4790536684 bytes free, largest copy 59132552 bytes, replay 12.7 demo seconds a second
  07:52:44.901 playback snapshot at tick 11367 took 275.7 ms, 14 generation 0 collections paused 107.9 ms; spacing 85.2 s from 4790536684 bytes free, largest copy 59132552 bytes, replay 12.7 demo seconds a second
  07:51:18.175 SLOW FRAME 30 ms: sound 0.2, camera 20.3, project 0, advance 9.5, capture 0, hud 0.4, draw 0; unaccounted 0 ms; gc 2/1/0 paused 16 ms   (the slowest frame in the 0.5 s before the 5683 line)
  07:52:44.892 SLOW FRAME 99 ms: sound 20.4, camera 38.6, project 0, advance 39.6, capture 0, hud 0.7, draw 0; unaccounted 0 ms; gc 3/1/0 paused 39 ms   (the slowest in the 0.5 s before the 11367 line)
  ```

**Verdict:** memory decides: about 85 s between snapshots, from a copy of 55 to 59 MB against 4.4 to 4.8 GB free; the
speed term is 1.0 to 1.3 s. Each pair of snapshot lines is 5,683 or 5,684 ticks apart, 85.2 demo seconds at 15 ms a tick (*arithmetic*), as
picked. The copy's size is what it allocated on its thread, which counts its garbage as well as what it keeps, so it can
only overstate a snapshot (*read from the runtime's contract*, not measured against the retained size). Near the
snapshots the slowest frames were 30 and 99 ms, against B940's 176.5 to 205.5 ms before the recorder; whether the 99 ms
frame (its own collections paused 39 ms, the copy's 107.9 ms across its 275.7 ms) is the copy or the scene is *not
separable* on this loaded machine: the camera's particles ran 30 to 34 ms a frame through that second either side.

**The replay rate from the recorder (review 21).** The runs above timed the walk's tick-long frames, which overstates a
seek's replay of the frames played (Sonnet, Fable). Timed on the recorder instead, which replays those frames, Release,
`--measure 120` (`viewer-20261214-082722-33764.log`, 372 `SLOW FRAME` lines in the run):

```
08:28:38.357 playback snapshot at tick 0 took 176.5 ms, 15 generation 0 collections paused 61.0 ms; spacing 64.6 s from 5474899067 bytes free, largest copy 51230376 bytes, replay 0.1 demo seconds a second
08:29:56.138 playback snapshot at tick 4973 took 184.5 ms, 11 generation 0 collections paused 64.7 ms; spacing 74.6 s from 5474899067 bytes free, largest copy 59131688 bytes, replay 10.7 demo seconds a second
```

The first line's rate is the opening's first frames alone; by the second the recorder replays 10.7 demo seconds a
second, close to the walk's 10.0 to 12.7, and memory still decides. 4,973 ticks is 74.6 s (*arithmetic*), the spacing
picked, with 5.5 GB free this time.
