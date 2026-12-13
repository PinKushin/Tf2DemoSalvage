# 118. The demo player reads up to the host tick, one tick at a time (2026-12-08)

**Why this was read.** D283 rebuilds playback as TF2's demo player, starting from a reader that hands over one packet at
a time (the owner chose Fable's option the same day). The demo player is engine-side and the SDK ships none of it:
`source-sdk-2013` has `demoformat.h`'s `dem_*` enum and the client DLL's half of the frame, nothing else (a search for
`cl_demo*`, `demoplayer*` and `cl_main.cpp` returned no files; `c_baseentity.cpp` was the control and was found). So
this is read from the shipped x64 `bin/x64/engine.dll` in Ghidra, by string cross-reference. **Evidence class:
decompiled**, described in prose; no decompiled code is copied here. Addresses are this build's and belong to it alone
(`docs/memory/an-engine-address-belongs-to-one-build.md`). Each function below was renamed in the Ghidra project so it is
found by name next time.

## The host frame (`_Host_RunFrame`, `0x1801a5eb0`)

1. The frame's time is added to a remainder unless the demo is paused (the player's paused query). `demo_timescale`
   acts through the frame time itself, which is scaled before this point (not re-read here).
2. **The number of ticks to run is the whole number of tick intervals in the remainder**; that many intervals come off
   it. A frame can run zero, one or several ticks.
3. **For each tick, in order:** the host tick count goes up by one, then `_Host_RunFrame_Client(final)` runs, with
   `final` true only on the last tick of the frame.
4. **If no tick ran and the player is playing a timedemo or skipping**, `_Host_RunFrame_Client(true)` runs once anyway.
   *Corrected the same day.* This first read "playing back or skipping", naming the two player queries by guess. Writing
   the host loop exposed the consequence: `CL_ReadPackets` advances the client tick on every call, so a normal playback
   at a frame rate above the tick rate would have run its clock fast. The two queries are the player's vtable `+0x40`
   and `+0x48` (vtable `0x18036a788`): `0x180073d40` returns `[+0x63e] && [+0x5b0]`, the timedemo flag `ReadPacket` also
   tests and the playing flag, so it is `IsPlayingTimeDemo`; `0x180073d90` returns the playing flag and a skip target
   (`+0x5bc`) other than −1, so it is `IsSkipping`. Normal playback runs no client tick in a frame shorter than a tick.
5. Then, once per frame: `interpolation_amount` is set to the remainder divided by the tick interval, the client DLL
   update and the render run (rendering is where the client DLL's `FRAME_RENDER_START` interpolates; client half in
   `cdll_client_int.cpp:2137-2255`, `OnRenderStart` calling `C_BaseEntity::InterpolateServerEntities` first).
6. The frame count goes up, and while not paused the host time is the host tick count times the interval plus the
   remainder.

**The client's own clock is not the host's** (read for the host loop, D283 step 3d). `CClientState::GetTime`
(`0x1800a4320`) is the client tick (`cl+0x1b4`, `0x180538a14`) times the interval, plus the tick remainder
(`cl+0x8c6c`, `0x1805414cc`) unless `cl+0x8c64` (`0x1805414c4`) is set. `_Host_RunFrame` writes the host remainder to
the first and sets the second to 1 before the ticks run, then to the paused query before the client update and render.
So a packet is read at the whole client tick and a frame draws at the tick plus its remainder. `CL_ReadPackets` adds one
to the client tick each call unless paused; `net_Tick` moves it only past the drift limit
(`CClockDriftMgr::SetServerTick`, `0x180165fa0`, which compares with `clientTick + simTicksThisFrame − 1`;
`simTicksThisFrame`, `0x180472a74`, is 1 off the threaded-host path). The gate at the top of `CL_ReadPackets`
(`0x1801a49f0`) is a single-step debug convar and passes by default.

## The client tick (`_Host_RunFrame_Client`, `0x1801a71a0`, and `CL_ReadPackets`, `0x18008e4f0`)

`_Host_RunFrame_Client` calls `CL_ReadPackets(final)` first. `CL_ReadPackets` saves the old server tick, and unless the
client is paused advances the client tick by one (and the server tick with it while clock correction is off), then
publishes the tick count to the client globals. **When a demo is playing back** it calls the net channel's
`ProcessPlayback`; otherwise it reads the socket.

## One packet at a time (`CNetChan::ProcessPlayback`, `0x1801d2870`)

A loop: ask the demo player for a packet; while one comes back, count it as a received packet, tell the message handler
the packet started, **process every message in it**, tell the handler it ended, and ask for the next. It stops at the
first empty answer. So every packet the player hands over is fully processed, entity updates and all, before the next is
read, and all of a tick's packets are processed before the frame renders.

## Which packets come back (`CDemoPlayer::ReadPacket`, `0x1800741e0`)

Each call loops over demo commands and returns at most one network packet:

- **Waiting.** Before handling a `dem_packet`, `dem_consolecmd` or `dem_usercmd`, it compares the command's tick with the
  player's current playback tick. When the client is fully connected (sign-on state 6) and the command's tick is later,
  **it rewinds the file to the start of that command and returns nothing**: the command waits for a later host tick.
  Timedemo instead waits for the next rendered frame. Sign-on, sync-tick, data-table, string-table and stop commands
  never wait.
- **Handled inline, then the loop continues:** `dem_synctick` sets the tick offset from the host tick (and arms a pending
  skip, below); `dem_consolecmd` runs the command; `dem_usercmd` hands the command to the input system; `dem_datatables`
  and `dem_stringtables` parse their tables.
- **`dem_stop`** stops playback and returns nothing.
- **`dem_packet` and `dem_signon`** read the view origin block and the sequence numbers, read the payload into the
  player's packet buffer, and return that packet. While skipping, the tick offset is re-derived from the packet's tick
  so the clock jumps with the skip.
- **Skipping reads without waiting**, 99 packets in a row: the 100th call returns nothing for the frame and zeroes the
  count, which is not reset per frame (`if (99 < ++count)`, `CDemoPlayer::ReadPacket`, `0x1800741e0`). A skip ends
  when the playback tick reaches its target.
- `demo_pause`'s tick (the ConVar, finding 37) pauses playback when reached, and a timed resume is honoured.

## Seeking (`CDemoPlayer::SkipToTick`, `0x180074e10`; `demo_gototick`)

`demo_gototick <tick> [relative] [pause]`: a relative target is added to the current tick. **A target behind the
current tick reloads the demo file and plays from the start**, with the target flagged so the skip only begins after the
first `dem_synctick`; a forward target just sets the skip target. The `pause` argument pauses playback. **No state copy
and no snapshot exist in the engine's seek**; going back is a restart and a skip forward through every packet. D283's
snapshots are the one addition above this.

## What follows for the reader

The reader D283 starts with is `ReadPacket` and `ProcessPlayback` as one: given the playback tick, hand over each
`dem_packet`/`dem_signon` in order, handle the other commands inline, and stop at the first command whose tick is later.
The host loop above it advances the tick and runs it zero or more times per frame, then interpolates once. A seek is a
restart plus a skip that reads without waiting, until snapshots replace the restart.

## The host against the engine model (step 3e)

The host was fenced against `EngineInterpolationModel`, the test suite's transcription of the interpolated variables, on
the checkpoint sweep's generated demos: 40 seeds, about 8,000 frames, one frame a tick. The first run differed on 2,043
of them, and three causes explained nearly all of it. *Measured on synthetic demos; the model is read from published
source plus the disassembly it cites.*

- **The amount was the caller's, in the wrong interval.** The test handed the host `ticks · 1/66.67` while the demo's
  `svc_ServerInfo` said `0.015`. Eight ticks of that is about three ten-thousandths of a tick off, which showed as a
  near-miss on every frame, largest where a value wrapped from 0.97 to 0. The engine works the amount out itself, every
  `FRAME_START`, from the watcher's `cl_interp` settings and the server's `sv_client_*_interp_ratio`
  (`GetInterpolationAmount`, `c_baseentity.cpp:5916-5938`; `CheckCLInterpChanged`, `:6443-6465`), so the host does too.
  A `net_SetConVar` read in a frame's packets applies from the next frame. Moving it to the read reddens the fence.
- **A packet is latched on the server's clock.** `CClientState::ProcessTick` (`0x1801fb8c0`) sets `gpGlobals->curtime`
  to `net_Tick · interval` before the entities are read. The host first latched at the client tick, which is the same
  value until a `net_Tick` runs ahead inside the drift limit. Then the prune in `NoteChanged` cut at the wrong time, and
  seed 13 drew a stale value for twenty frames.
- **The rest is a watcher the host does not have yet.** Fifteen frames in one seed (seed 10) remain. The model's entity
  stays on the interpolation list because its cycle and bone controller have not settled. So when the clock is set back
  forty ticks, `Interp_Interpolate` re-arms its settled origin (`c_baseentity.cpp:861-893`). The host watches only origin
  and angles, so its entity has left the list and holds. The fence pins this class at fifteen until C_BaseAnimating's
  variables are ported.

## The animating entity's watchers (step 3f)

`C_BaseAnimating` adds three interpolated variables from its constructor: the encoded bone controllers, the pose
parameters and the cycle, each `LATCH_ANIMATION_VAR` and each put at the head of the var map
(`AddBaseAnimatingInterpolatedVars`, `c_baseanimating.cpp:887-897`). The host now gives them to every entity whose send
table descends from `DT_BaseAnimating`, with the parts of the class that change their history:

- **`OnNewModel` sizes them to the model** (`:1124-1149`). `SetMaxCount` trims the pose history to the model's
  parameter count and the controller history to its controller count (at most four). A change of count clears the loop
  flags and resets the history (`interpolatedvar.h:1279-1299`). Then each pose parameter loops if the model says it
  does, each controller loops if it rotates, and `SetBoneController( i, 0.0 )` writes the controller's encoded zero
  into the live value only. With no studio header the function returns before any of this.
- **A new sequence parity resets the cycle's history** (`:4737-4749`), unless the model is a static prop.
  `m_nPrevNewSequenceParity` is copied only in bone setup (`MaintainSequenceTransitions`, `:1835`), so the reset
  repeats on every update until the renderer sets the entity up.
- **A client-side cycle is put back** after the update (`:4709-4716`), and **the cycle loops as its sequence does**,
  set each frame in `Interpolate` (`:4469-4473`).
- **The receive writes only what the update carried.** `PreDataUpdate` restores the last networked value and the
  unpack writes only the elements the delta names (`c_baseentity.cpp:2164-2167`). The animation variables latch only
  when the animation time changes, so a cycle sent without one is not in the last networked value. On the next update
  the restore brings back the older cycle. Writing the whole received state would keep the newer one.

With these, seed 10's fifteen frames match, and the fence now also compares the cycle and controller 0 on every frame:
no frame differs on any of the 40 seeds. *Measured on synthetic demos.* The generated demos never change the sequence
parity, so the reset is held by its own conformance tests (`ClientEntityAnimatingConformanceTests`), not by the fence.

## The overlay layers (step 3g)

`C_BaseAnimatingOverlay` keeps one `CInterpolatedVar< C_AnimationLayer >` per element of `m_AnimOverlay`. In TF2 these
come on buildings, sappers and taunt props, not players: `tf_player.cpp:774` excludes `overlay_vars` from the player's
table. Four parts of the engine change a layer's history:

- **The length proxy re-adds every layer variable** (`ResizeAnimationLayerCallback`, `c_baseanimatingoverlay.cpp:67-111`).
  When the length changes it removes them all, grows or cuts the vectors at the tail, and adds every element back at
  the head of the var map with `m_bNeedsToInterpolate` set. A surviving element keeps its history; a new one is a
  constructed layer (zeros, its order unused) with an empty watcher. An unchanged length does nothing.
- **A layer blends as its struct does** (`client/animationlayer.h:111-170`). The sequence, the prev cycle and the order
  come from the newer entry, the cycle follows the curve, and the weight is linear even inside the hermite.
  Extrapolation takes the newer entry whole (the generic `ExtrapolateInterpolatedVarType`, `interpolatedvar.h:126-130`).
- **`Simulate` rewrites history** (`CheckForLayerChanges`, `:207-290`). `SimulateEntities` runs after the interpolation
  every frame (`cdll_client_int.cpp:2156`, `:2207`), and `C_BaseAnimating::Simulate` calls `DoAnimationEvents` when the
  frame has time (`c_baseanimating.cpp:5160-5172`). There, when the bracket's head plays a different sequence from the
  entry before it, the two older entries are rewritten in place to the head's sequence ("fake up previous cycle
  values"). The element is set to loop as the head's sequence does and is interpolated again at once. Bone setup calls
  the same function again (`:325`) and finds nothing left to change. The same `Simulate` also resets an animating
  entity's history on a no-interpolation frame.
- **A new model clears the live layers** (`:554-566`), whether or not it has a header. The history keeps what was
  latched before it.

*Read from published source; tested on hand-built histories* (`ClientEntityOverlayConformanceTests`). The fence's model
cannot check layer values: it blends every component as a plain float, and its layer watcher exists only to keep the
entity on the interpolation list. The fence still covers that listing through the origin.

## Snapshots and the seek (step 4)

Above Valve, but starting from Valve's seek. `DemoPlayback` runs the host's frames and records each frame time (D282).
It also keeps copies of the host (`DemoHost.Checkpoint`, a `StateCopy` like the timeline builder's checkpoints): one
before the first frame, one at the first frame past `dem_synctick`, and then one at least every *n* demo seconds.
`Seek(tick)` mirrors `demo_gototick`. It starts from the latest copy before the target, or from the current frame if
that is later. Then it plays frames until the first frame past `dem_synctick` at or after the target, or `dem_stop`.
Where a frame was played, the seek replays it at its recorded time. Past the record, it uses the viewer's frame time.
The engine's reload is the copy made before the first frame. Its skip with `awaitSyncTick` is the replay, with one
change: it runs whole frames, so the seek lands on the same state playing reached (D270).

**The latest playthrough is the record.** A frame played after a seek with a different time replaces the recorded
frame there. It also discards every later frame and snapshot, because they came from a playthrough that is no longer
drawn.

Two changes were needed to make a copy self-contained:

- **The reader keeps a count, not an enumerator.** A copy cannot take over an iterator over a file, so the reader
  counts the commands it has pulled. A copy opens the commands again and steps past that many.
- **No callback captures the host.** `StateCopy` shares delegates as immutable. So a lambda that captured the host
  (`() => IntervalPerTick`, the model precache lookup) would make a restored copy read the original host, which has
  moved on. `ClientEntityPackets` now holds objects instead: the table's clock, the precache and the protocol.

**The oracle compares the whole host, and the instrument was wrong three times before it was right.** The tests
compare `DemoHost.Digest()` after a seek with the digest recorded when playing reached the same frame. The control was
two independent straight plays. It disagreed at first, and each cause was in the instrument, not the seek:

1. **A set ordered by identity hash.** The set of shared objects was hashed as state. Its bucket order differs between two
   runs. Fix: hash it as one of the shared inputs it holds.
2. **Copied comparer singletons.** `StringComparer.Ordinal` and the dictionaries' default string comparers were
   deep-copied. A copied dictionary then no longer shared the comparer that a fresh one shares, so the shape of the
   graph differed with no difference in behaviour. Fix: `StateCopy` now shares the runtime's own comparers.
3. **PropertyBag representation.** A copy thaws a bag into chunks of its own (D217 step 4's ownership rule), and values
   decoded separately do not share arrays. On entity 7 the keys, values, sequences and order all matched, and only that
   sharing differed. Fix: `Digest(…, bagValues: true)` hashes a bag by its contents, each value on its own.

The generator writes no `dem_synctick`, so the tests insert one after the sign-on, as a real recording has. Without it,
no frame is ever past the sync and no seek can land. *Measured on synthetic demos* (four generated seeds; snapshots
every frame, every quarter second, and only at the start and the sync): every seek lands on the recorded digest. Three
sabotages each reddened their test. A reader that restarts at the first command reddened every restore case. Keeping
the old record after a new frame reddened only the latest-playthrough case. Allowing a snapshot at the target tick
reddened only the every-frame case.

Not settled yet: the spacing policy. Owner Q6 says snapshots as often as every second of demo time, with the spacing
chosen at run time from available memory. How memory is measured and how the spacing adapts are still being
brainstormed. For now the spacing is a parameter. A copy's size on a real match is not measured yet.

## One door end to end (step 5)

The viewer now draws every `CBaseDoor` where the demo player's host draws it. Everything else is still drawn off the old
timeline. `TimelineMoments.PropsAt` calls `DemoPlayback.AdvanceTo` with the tick the frame draws, then moves each door's
pose to the host entity's interpolated origin and angles. The player reads the file again, one command at a time
(`DemoCommandReader.ReadFile`), so a snapshot's resume reopens it and nothing holds the whole file. A paused frame keeps
the timeline's pose, because the host does not yet model B399's paused sample.

**The viewer's tick is the host's drawn tick**: `PlaybackTick` plus the frame's remainder in ticks, the fraction the
render clock adds to the client tick. `AdvanceTo` runs one frame of the time to the asked tick (a non-finite tick is
refused). It replays instead when
the tick is behind, when it is more than a quarter second ahead, or before `dem_synctick`. A replay runs the
playthrough's recorded frames to the first frame that drew the tick, so a rewind to a tick playing drew lands on that
frame's state exactly (D270). The quarter second is a guess at "the viewer jumped", marked in the code.

**A wrong turn, kept because it looked like a defect.** The first fractional fence had the host one tick ahead of the
timeline at every frame. The cause was the fixture. Its packets began at tick 1, and before the client is fully
connected the player reads a packet without waiting for its tick. So packet 1 was read in the synctick's frame, at
playback tick 0. A real recording's first packet after its synctick is at tick 0
(`tf2-2007-build3258-spec-pov-cp_granary`: `dem_synctick tick 0`, then `dem_packet tick 0`). With the fixture starting
at tick 0, the host and the timeline agree at every fractional tick. The largest difference was 0.0012 units, which is
the host's float render clock against the timeline's double.

*Measured on a real match* (`20130518_0313_cp_granary_blu_blu`, `playback-doors` probe, viewer-like steps of a third of
a tick to two ticks):
- **Compared:** 167,012 door poses over 20 doors. The largest vertical travel was 133.5 units.
- **Disagreements:** 4,401 poses are more than a hundredth apart, in 2,205 runs.
- **Where they fall:** nearly all at the frame a door starts or stops. There one answer holds the door at an end of its
  travel (−478 or −352) while the other already has it moving.
- **Worst:** 75 units on one frame (entity 184, tick 37373), and 71 on two frames (entity 52, tick 72868).
- **Cost:** playing the match took 38 s. One rewind to mid-match took 105 ms at 5 s between snapshots.

**The worst frame is Valve's extrapolation, which the timeline does not run.** The `playback-doors` probe traced door
184 at tick 37373.33, the frame it comes back into view.
- **Its origin history** is z −419.5 at 1329.105 s, then −415 at 1329.120 s, then −352 at 1329.330 s. Its last motion
  was 300 units a second upward. Between the last two entries it was out of view.
- **The render time** is 1329.725 s, past the newest entry. So `_Interpolate`'s newer-equals-older branch extrapolates
  along the last velocity, capped at `cl_extrapolate_amount`, 0.25 s.
- **The arithmetic:** 0.25 × 300 = 75 units, and −352 + 75 = −277, the value the host drew. On the next frame the next
  update's `MoveToLastReceivedPosition` (`c_baseentity.cpp:2551`, `:3020-3027`) puts it back at −352. The timeline
  holds −352 on both frames.

**Whether TF2 draws that one-frame overshoot is still not established** (answered by porting `ShouldInterpolate`,
below: it does not). It turns on `ShouldInterpolate()`
(`c_baseentity.cpp:3029-3049`). That function answers yes for the view entity, or for a visible entity with a model.
The host still answers yes for everything. A door that has just come back into view may not yet be visible in the leaf
system that frame. The 5 to 16 unit runs at door starts and stops have not been traced. The deciding measurement is
still TF2 itself.

**TF2 could not settle it on this demo.** Modern TF2 refuses the 2013 granary demo
(`CL_ParseClassInfo_EndClasses: CreateDecoders failed`, on the dispenser's `healing_array`). The 2013 client (build
1729296) crashed with no message, once during `demo_gototick 37250` and once at `demo_timescale 10`.

### The f12 `cp_process` demo (2026-12-08)

The same probe on `demostf-cp_process_f12-2026-08-08-2207.dem` (lcor), a demo modern TF2 plays:
- **Compared:** 1,391,662 door poses over 22 doors. Largest vertical travel: 147 units.
- **Disagreements:** 10,924 poses, in 3,484 runs.
- **Cost (measured by the probe, this run):** playing the match took 542 s. One rewind took 160 ms at 5 s between snapshots.

**The worst run, 2,400 units on door 428, was a defect in step 5's wiring.** Measured with the probe's trace, which now
prints the host's class at the index:
- At tick 34486 the server deleted the door and gave index 428 to a `CSceneEntity`. The host's received state there has
  no origin, so it read 0.
- The timeline kept a door at 428 for another 257 ticks.
- `TimelineMoments.Play` took whatever entity the host held at the prop's index. So the viewer would have drawn the door
  at the world origin.

The fix follows the engine. The host is the client's entity list, so where it holds no entity of the prop's class at
that index, TF2 has no door to draw. `Play` now drops such a prop rather than placing it.
`PropsAt_APlayedClassTheHostDoesNotHoldAtItsIndex_IsNotDrawn` covers both cases: a different class at the index, and
nothing at it. Each case was reddened by its own sabotage.

**Every other large run is 12 units, which is two ticks of door travel. The host's answer is Valve's** (wrong; see
below). The probe traced
door 254 at ticks 24330 to 24345:
- The door moves 6 units a tick.
- The host draws the value from 2 ticks before the newest. Example: at 24340.005 it draws 762 while the network value is
  774.
- That is `C_BaseEntity::Interpolate` at a render time of `curtime − GetInterpolationAmount()`, with the probe's
  interpolation amount of 2 ticks. Nothing in the engine exempts a brush entity: `C_BaseDoor` derives from
  `C_BaseEntity`, adds only `m_flWaveHeight`, and overrides nothing (`c_basedoor.h:19-29`).
- The timeline drew the newest network value on every traced frame, fractional ticks included (756 at 24337.768), so it
  was not delaying this door at all. Both were built with the same interp settings, so this is not a difference in the
  instrument.

*Read from published source plus measured; not looked at in TF2.* TF2 plays this demo, but its camera cannot be placed at
a position during playback: `spec_goto` is a server command and does nothing in a demo
(`docs/memory/driving-tf2-demo-playback.md`). A 12-unit difference needs a fixed camera to see.

**That conclusion was wrong, and the stub was the cause.** The paragraph above is kept because its reasoning was sound
for the host as it then was: `ShouldInterpolate` answered yes for every entity. Once it was ported (next section), the
same trace showed door 254 at render mode 10, `kRenderNone`, with no move children and nothing pointing at it as a
parent. `ShouldDraw` is then false at its first test (`c_baseentity.cpp:1444`), so the door never gets a render handle,
`IsVisible()` is false, and no child can stand in for it. TF2 does not interpolate this door at all. It draws nothing
for it either; the moving thing a player sees there is some other entity. The timeline already answered that way
(B385, `RenderModes`), which is why it drew the newest network value. The host now agrees with it.

### `ShouldInterpolate` ported (2026-12-09)

The host now answers `ShouldInterpolate` as `C_BaseEntity::ShouldInterpolate` does (`c_baseentity.cpp:3029-3053`):
- **Yes** for the view entity, and for the local player (`c_baseplayer.cpp:1426-1437`) and every `C_SpotlightEnd`
  (`c_spotlight_end.cpp:87-90`), which override it.
- **No** for index 0 or an entity with no model.
- **Yes** for an entity with a render handle; otherwise yes if any move child would answer yes.

The render handle follows `UpdateVisibility` (`:1422-1431`): `ShouldDraw() && !IsDormant()`. It is refreshed where the
engine refreshes it: an `m_fEffects` change (`baseentity_shared.cpp:198-227`), a new model (`:1782-1792`), a dormancy
change (`:4015-4024`), and the end of `PostDataUpdate` when the parent or `ShouldDraw` changed (`:2646-2656`).
Dormancy follows `CL_ProcessPacketEntities`: after every `PostDataUpdate`, an awake entity the frame no longer holds
ends (unlinked from the hierarchy, made dormant, `:2116-2122`), and a dormant one it holds starts.

*Measured, `playback-doors`, the same two demos:*

| demo | poses apart, before | now | worst run, before | now |
|---|---|---|---|---|
| `20130518_0313_cp_granary_blu_blu` | 4,401 | 4,330 | 75 units, door 184 | 7.9 units, door 149 |
| `demostf-cp_process_f12-2026-08-08-2207` | 10,924 | 9,125 | 12 units, many doors | 5.8 units, door 341 |

(f12's 2,400 units on door 428 is still counted, because the probe reads the host directly rather than through
`TimelineMoments.Play`, which drops that prop since the last change.)

- **Door 184's 75-unit overshoot is gone.** On the frame it comes back into view it has just started, and the trace
  shows it is not on the list, so nothing extrapolates it. The question left open above is answered by the port rather
  than by TF2.
- **Door 149's 7.9 units is still the engine's extrapolation.** The recording skips six ticks there (the server tick
  holds at 78866 while the client tick advances), and the door, listed and moving at 300 units a second, is carried
  0.026 s past its newest entry: 300 × 0.026 = 7.87. The timeline does not extrapolate.
- **The rest of f12 is at most 0.14 units.** Those are listed, moving doors, a fiftieth of a tick of door travel apart.
  Not traced; the float render clock against the timeline's double is the first suspect, since it measured 0.0012 on
  the fixture.

Not ported: the HLTV camera man clause of the player's override; a player's class model
(`C_TFPlayer::ValidateModelIndex`), since players are not played yet; and `ShouldDraw` overrides in derived classes.

### The five-seat review (2026-12-09)

Fixed, each with a test that was seen red: a file ending without `dem_stop` hung the reader, and the engine reads a
failed header as command 7 (`CDemoFile::ReadCmdHeader`, `0x1800bf520`, "Missing end tag in demo file."); a zero or tiny
frame time hung a seek's replay; the host kept playing and snapshotting after `dem_stop`; a rewind within the frame
already drawn restored a snapshot; a client-side-animated cycle was auto-interpolated, where `AddVar` puts an
`EXCLUDE_AUTO_INTERPOLATE` entry past `m_nInterpolatedEntries` (`c_baseentity.cpp:6371-6418`, `:861-893`); an entity
without a studio header kept its animating vars (`UpdateRelevantInterpolatedVars`, `c_baseanimating.cpp:872-884`);
`cl_interp_all` was ignored (`:2869-2870`); a layer's sequence, cycles and weight were not clamped after interpolating
(`Lerp_Clamp( C_AnimationLayer& )`, `animationlayer.h:172-180`, `interpolatedvar.h:1321`, `:1339`, `:1456`; not after
`_Extrapolate`); the old move parent was taken on every packet, where `OnPreDataChanged` runs once per entity per frame
until `ProcessOnDataChangedEvents` in `OnRenderStart` (`cdll_client_int.cpp:2020-2067`, `:2194`); and
`IsFollowingEntity` was fixed at receive, where it asks `GetMoveParent()` when called (`c_baseentity.cpp:3176-3179`).

Checked and not defects: a door's pose is local to its parent and the renderer composes it; the skip's 99 matches the
engine; a skip awaiting sync still returns packets; the extrapolation dispatch, which follows `Interpolate` (`interpolatedvar.h:967-1059`) branch for branch; `ReadAhead` stopping at `dem_stop` is the engine's; `SetMaxCount`'s
upper bound at the template's `COUNT` is never reached by the engine's callers, which pass at most `MAXSTUDIOPOSEPARAM`.

Filed and not yet ported (each a divergence): `OnDataChanged` itself; `Host_FilterTime`'s frame-time clamp (read in
round 5, below; its float `host_frametime` is ported since round 7); the locally-recorded branch of
`GetInterpolationAmount` (`c_baseentity.cpp:5916-5960`); the alternate-tick recompute (`:3238-3252`); world index 0's
special case (`:2555-2564`); `m_nOldRenderMode` (`:2191`, `:2566-2568`); `C_BaseAnimating::PreDataUpdate` saving the
sequence, scale, controllers and poses (`c_baseanimating.cpp:4647-4662`); the overlay's `PrevEventCycle` and trailing
`UpdateVisibility` (`c_baseanimatingoverlay.cpp:281`, `:287-290`); and `C_BasePlayer::ShouldDraw`.

The re-review of that fix round found five more. Each has a test seen red against the code without its fix; for the
frame-time guards, the two playback guards removed together were seen red (round 5), and the interval range and the
frame-time bound were seen red in round 6 (the bound's cases red only after the tick loop runs out, about a minute):
- **Two layer layouts.** The viewer's per-frame layer histories (`FrameLatchedArray`) laid a layer out as sequence,
  cycle, weight, order, prev cycle. `ClientEntity` used sequence, cycle, prev cycle, weight, order. The new clamp read the
  second layout, so on the viewer's path it clamped the order as a weight and the weight as a cycle. The test caught it
  drawing a weight of 3.375 as 2. There is now one layout, `ClientEntity`'s, and the viewer aliases it.
- **Half of `cl_interp_all`'s clause.** The engine's test is `cl_interp_all.GetInt() || (m_EntClientFlags &
  ENTCLIENTFLAG_ALWAYS_INTERPOLATE)` (`c_baseentity.cpp:2869`). The flag is set only by `C_BaseViewModel`'s
  constructor (`baseviewmodel_shared.cpp:44`), so a view model now stays on the interpolation list.
- **No preserve step.** `CL_PreserveExistingEntity` calls `OnDataUnchangedInPVS` for every entity the packet holds but
  did not change. That call runs `HierarchySetParent( m_hNetworkMoveParent )` (`c_baseentity.cpp:2662-2668`), so a child
  links to a parent that arrived after it, without a delta of its own. Before this, a child with an unresolved parent
  stayed unlinked, and with `IsFollowingEntity` now asked live, that mattered.
  *Read from the disassembly* (round 3, after Sonnet asked for it): the preserve is one of the read's per-entity
  handlers, `CL_ReadPreserveEnt` (`0x1800a4b90`, beside `ReadEnterPVS` at `0x1800a4a20` in the same table), which calls
  `CL_PreserveExistingEntity` (`0x180089510`) and so `OnDataUnchangedInPVS` (vtable `+0x68`) inline. The read walks
  indices in order, so an unchanged child links at once to a parent held from an earlier packet, and to a parent that
  enters in the same packet only when the parent's index is lower; a parent of higher index enters after the child is
  preserved, and the link waits for the next packet. The first port ran every preserve after every enter and linked
  both at once.
- **A NaN seek frame time** spun the replay: `Math.Max` with a NaN is NaN, so the millisecond floor did not hold.
  `Seek` now refuses it, and a negative one, which the floor did catch (round 3 corrected the first wording, which
  said a negative one spun too). Round 3 also found an infinite one hangs: .NET's cast from a double saturates, so
  the host's whole ticks become `int.MaxValue` and its tick loop runs that many ticks before returning (round 4
  corrected "its remainder going to NaN"; round 5 corrected "until the counter wraps"). Refused as well. The check
  now lives on `DemoHost.RunFrame` itself, where the time is added, and `DemoPlayback`'s `RunFrame` and `Seek` call it
  before recording anything; `AdvanceTo` refuses a non-finite tick, and the constructor a NaN or negative snapshot
  spacing. The seek test proves its own guard by the parameter name; the run-frame test proves its guard by a later
  seek reaching its tick (without it the bad frame is recorded before the host refuses it, and the replay meets it
  again). With the host's guard gone as well, the infinite cases run `int.MaxValue` ticks before failing.
  - *Read from the disassembly* (round 6, after Fable called the filing a false deferral): `svc_ServerInfo`'s tick
    interval. `CBaseClientState::ProcessServerInfo` (engine.dll `0x18006ad70`) refuses one below 0.001 or above 0.1
    (`MINIMUM_TICK_INTERVAL`, `MAXIMUM_TICK_INTERVAL`, `const.h:32-33`) with "Interval_per_tick %f out of range [%f to
    %f]", after setting the player slot. We took any interval above zero; `DemoHost.AcceptsTickInterval` now takes the
    engine's range. **A NaN depends on the build** (round 7): the analysed build branches `jc` to the refusal
    (`0x18006aee6`), which an unordered compare takes, so it refuses a NaN (Sonnet, Fable); the current shipped x64
    engine.dll tests both edges with `ja` (RVA `0x6bc00`, `0x6bc0a`; round 7 gave the `comisd` addresses less their `66` prefix,
    corrected in round 8), which an unordered compare does not take, so it
    lets a NaN through. Ours refuses a NaN: the analysed build's answer, and above the shipped one, since a NaN interval
    runs no tick and a replay to a tick then never ends. Addresses belong to one build each; GLM's `FUN_180069a70` is a
    third. The engine's refusal fails the message and the connection; the host
    keeps its interval and reads on (not ported). Round 7 (Gemini) caught the edges: the constants are **doubles**, and
    the current x64 engine.dll widens the float (`cvtps2pd`) and compares with `comisd` against 0.001 and 0.1 (`comisd` at RVA
    `0x6bbfc` and `0x6bc06`, measured on the shipped file's bytes). `0.1f` is 0.10000000149 as a double, so the engine refuses it;
    round 6's float compare took it. `0.001f` is a hair above 0.001 and is taken either way. The old timeline's two
    `svc_ServerInfo` readers, which took any interval above zero, take the same range now; round 8 found two more
    readers that still did (the tick-offset probe and a corpus gesture test) and tested the build's reader; round 9
    tested the checkpoint walk's clock pass too, through the reach it computes.
  - *Read from the disassembly* (round 5, after Sonnet found a huge finite frame time still runs `int.MaxValue`
    ticks): `Host_FilterTime` (`0x1801a1920`; round 6 corrected the name `Host_AccumulateTime`, which finding 31 and
    the audio code already had right) bounds the time it hands the frame, while keeping the unbounded one apart in
    `host_frametime_unbounded` (`0x1807571b0`). It holds `host_frametime`
    as a **float**. In a timedemo, or with the flag at `0x1807571d4`, it starts as one tick interval, and the branches
    below still apply to it. With `host_framerate` above zero (and cheats or playback) it is that value, or its inverse
    above one, times the demo player's timescale in playback (`0x1801a1a03-1a15`, round 7). Otherwise, when `host_timescale` is
    above zero and cheats are on or a demo plays back, it is scaled by `host_timescale` times the demo player's own
    timescale (player vtable `+0x60`) and, outside `-tools`, capped at a tenth of that scale, with no floor; else,
    outside `-tools`, it is clamped to [0.001, 0.1]. `AdjustFrameTime` (`0x180165c70`) then adds the clock drift
    manager's adjustment, which is zero for a demo played back (finding 106). `_Host_RunFrame` (`0x1801a5eb0`) adds it
    to a **double** remainder (`0x1807575d0`) against the float interval widened to double. So the remainder's type,
    filed as unread until this round, is the double we hold. The float `host_frametime` is **ported** (round 7). Round
    6 tried it and `AdvanceTo_TheViewersTicksThenBackToEach_DrawsEachAsPlayingDrewIt` went red (seed 2 drew tick 90.96
    where playing drew 89.45), so round 6 reverted it and filed it with the clamp, blaming `AdvanceTo`'s exact landing
    (D270). Fable called that a false deferral, and was right: a float frame lands a hair short of the asked tick, and
    `AdvanceTo`'s "past the frame before" test was the one strict compare among three that already allow a millionth
    of a second, so the next pick back kept the later frame. With that tolerance the float passes everything; without
    it, and the float kept, the same test goes red (control, round 7). What the tolerance accepts (Fable, round 8):
    asked for a whole tick N, a frame can land a hair short, at tick N - 1 with tick N's packets unread, and count as
    N, and often: about half of whole-tick asks in Fable's round-9 simulation (interval 0.015, a random remainder,
    playback ticks 0 to 60,000, asks 1 to 16 ticks ahead), with a double frame time or a float alike (round 8's 19% and
    45% gave no conditions and were not reproduced). Playing and seeking
    land on the same frame, so D270 holds; it is what TF2 does with the same float frame time, since only the viewer's
    clock asks for a whole tick. The record now compares frame times as the float the host adds, so two times with one
    float no longer discard the frames after them.
  - The clamp is **not ported**: the host adds the viewer's frame time whole, and `AdvanceTo` hands it up to a quarter
    second as one frame, where TF2 at timescale one advances at most a tenth. This is a filed divergence; the guard is
    a floor under it, not the fix. Why not now (round 6 split on it; Fable's reason holds): in step 5 the host draws
    only doors while the viewer's clock owns the drawn tick and the timeline draws the rest, so a clamp in the host
    alone makes the doors lag the scene on any frame over a tenth of a second. The clamp belongs where the clock moves
    to the host, which is step 6's first item, with `AdvanceTo`'s quarter-second rule reworked around it. Until then
    the host also refuses, above Valve, a finite frame time whose ticks would not fit an int (Grok, round 6), so the
    saturated `int.MaxValue`-tick frame Sonnet found cannot be reached; `AdvanceTo` itself never sends more than a
    quarter second. Round 6 checked it in the host against its own remainder and interval, after `DemoPlayback` had
    already recorded the frame (Gemini, round 7). It is now a constant bound in the shared frame-time check: the
    ticks fit an int at the shortest interval taken, 0.001, with the largest remainder added, about 2,147,483
    seconds. So `DemoPlayback`'s `RunFrame` and `Seek` refuse it before recording or replaying anything.
- **The host's wiring was untested.** Deleting the host's `ProcessOnDataChangedEvents` call or its `cl_interp_all`
  binding reddened nothing; a host-level test now fails on either.

Filed, not ported: `C_BaseAnimating::UpdateClientSideAnimations` (`cdll_client_int.cpp:2189`, `c_baseanimating.cpp:6368-6380`),
which for a client-side-animated entity with a sequence latches its animation variables
(`OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )`) and advances its cycle by `FrameAdvance` every frame
(`c_baseanimating.cpp:5134-5152`). It runs before the frame's `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2189`
against `:2194`), so its port carries that order. Without it the host holds such a cycle at the value
`PostDataUpdate` put back. The host's model facts carry no sequence rates yet, and the host draws only doors, none of
which animate client-side; it lands with step 6's animating entities. Also filed: `MarkMessageReceived`, the second half
of `OnDataUnchangedInPVS`.

Also corrected: the comment claiming `CStudioHdr::SequencesAvailable` (`studio.cpp:794-808`) is true for any loaded
header. It is false for a header with include models whose virtual model does not compose. That case is not ported,
and whether the model cache can fail that way is not read.

Not done in step 5: the background checkpoint pass still binds no player, and the snapshot spacing is a placeholder of
5 s until the owner settles question 6.

### The `z1800` doors, traced (2026-12-10)

*Measured, `playback-doors z1800`:* 166,217 door poses more than a hundredth apart, the worst 332 units. These stood as
step 5's untraced disagreement. None of them is the host's.
- **The 332 units were the probe's, not either answer's.** The probe paired a timeline door with whatever the host held in
  the same slot. After a round restart the server reuses six door slots for `CLightGlow`, and the doors come back at
  new indices. The host follows the server. The timeline keeps the old door tracks alive, drawing each door twice at
  one spot for the rest of the match (99,230 poses). The probe now names the class it compares and counts these apart.
  This is the second instrument this year to trip on an index that does not name an entity
  (`docs/memory/an-entity-index-does-not-name-a-track.md`).
- **65,264 are the extrapolation above**, at its other trigger: not a door coming back into view, but a door's last
  sample arriving in the newest packet while the render time is already past it. The engine extrapolates once and
  holds, worst 10.9 units for 95 ticks (entity 260 at 37190.42: 1940.0 + 0.036 × 300 = 1950.8, drawn 1950.9).
- **1,723 lie inside the history**, worst 0.043 units: the float render clock again.

The probe line now reads: 368,320 compared, 99,230 slot-reused, 65,264 extrapolated or held, and 1,723 inside the
history. Both timeline faults go when step 6 deletes it.

## Step 6, the plan (2026-12-10)

**The inventory** (an Explore pass over `main` at `b37add1ed`, by LSP references plus line reads). About 51 production
files read `DemoTimeline`: Core 5, Scene 14, Presentation 32. About 45 hold it and call it directly. Only the
`MomentScene` / `SceneCheckpoints` / `MomentPresenter` family goes through `IMomentSource`. Four sites name the concrete
`TimelineMoments`: `ViewerPresenter.cs:1543` and `SoundPresenter.ClientSounds.cs:479` cast to it, and
`EffectEntities.cs:669` and `LoadedMap.cs:279` call its statics. About 20 need the whole demo. Probes add about 150
files. So step 6 is a migration of consumers, not a swap of the source behind one interface.

**Grouped by how the engine answers each question.** Each group's engine route is *read* where cited, and *to be
read* before its group is moved:

| group | today | the engine's route |
|---|---|---|
| A. interface consumers (moment scene, eyes, viewmodels) | `IMomentSource`, `IEyeSource`, `IViewmodelSource` over the timeline | the client entity list at the drawn frame; the player implements the three interfaces |
| B. per-frame state read around the interface (HUD, camera, id targets, sound origins, effect entities, shadows, light styles) | `PlayersAt`, `RoundStateAt`, `RulesAt`, `FogAt`, … | the same entity list and string tables: player resource, game rules, fog and tonemap controllers are entities. *To be read*: each HUD element's source entity |
| C. event streams (game events, user messages, sounds, temp entities: explosions, dispatches, shots, decals, heal beams, muzzle flashes, blood, sparks) | whole lists, windowed by tick | fired as each message is read: `svc_GameEvent`, `svc_UserMessage`, `svc_Sound`, `svc_TempEntities`. *To be read*: what a demo skip suppresses |
| D. load-time precache (models, weapon models, sounds, appearance, voice plan, the map's shot traces) | a scan of every frame | the precache string tables as entries arrive. Materials and particle systems: `OnMaterialStringTableChanged` / `OnParticleSystemStringTableChanged` (`cdll_client_int.cpp:1843-1859`, installed `:1889-1944`). Models and sounds: the engine's own table callbacks, *to be read* (closed) |
| E. recorder prediction | `UserCommands`, `PacketAcknowledgements` lists | `dem_usercmd` and each packet's acknowledgement, as read |
| F. corpses | `timeline.Corpses` | client ragdolls the entity list creates |
| G. seek (`CheckpointPass`, `WindowCache`, `TimelineWindows`, `FramePresenter.Seek`) | whole-demo checkpoint walk | D284's snapshots; deleted with the timeline |
| H. probes | about 150 files | moved to the player as each group lands, or deleted with what they measure |

**Order.** G last, since it is the timeline's own machinery. A and B before C and D. Within A, one class at a time
through `PlayedClasses`, as step 5 did doors, each with the timeline as the control. The control is corrected for the
timeline's known faults: the three door classes above. Then C, D, E and F by group, each starting with its engine read.
A group that turns out to need whole-demo knowledge the engine does not have is where a restart case would come from
(D285). None has so far: every whole-demo reader in the inventory answers a question the engine answers from what it has
read.

### Group A, projectiles (2026-12-10)

**Neither implementation had TF2's projectile spawn rules.** A `git grep` for `m_vInitialVelocity` and `m_flSpawnTime`
found one comment (`ParticleEffects.cs:499`). The engine's (read from the SDK, every client override of the TF2
projectile classes, by an engine-reader pass):

- `C_TFBaseRocket::PostDataUpdate` (`tf_weaponbase_rocket.cpp:187-216`), copied into `C_TFBaseProjectile`
  (`tf_projectile_base.cpp:257-286`): on creation it clears the origin and rotation histories. (`C_BaseAnimating::OnDataChanged`
  replaces what follows one render later; see the dynamic props below.) It then adds an origin one
  second back, the received origin minus `m_vInitialVelocity`, and then the current origin. The angles go in twice, both
  stamped a second back: the second `AddToHead` is `flChangeTime - 1.0`, not `flChangeTime`. Ported as written.
- `C_TFWeaponBaseGrenadeProj::OnDataChanged` (`tf_weaponbase_grenadeproj.cpp:179-199`) does the origin half only. It does
  this a render later, in `ProcessOnDataChangedEvents`, which `OnRenderStart` runs *after* `InterpolateServerEntities`
  (`cdll_client_int.cpp:2156`, `:2194`). So a grenade's first frame draws the reset's received origin, and its
  `GetLocalOrigin()` is the interpolated one.
- `DrawModel` returns 0 for a rocket's first 0.2 s from client `Spawn` (`tf_weaponbase_rocket.cpp:144`, `:237-244`), for
  a base projectile's first 0.1 s (`tf_projectile_base.cpp:292-299`, whose comment says 0.2), and for a pipebomb's first
  0.1 s from its creating `OnDataChanged`, compared against a double (`tf_weapon_grenade_pipebomb.cpp:246`, `:379-385`).
  The plain grenade base has no delay. Client `Spawn` runs inside `PreDataUpdate` on creation (`c_baseentity.cpp:2171-2173`),
  under the packet's curtime.

The family comes from the demo's own schema: the class's table descends from `DT_TFProjectile_Pipebomb`,
`DT_TFWeaponBaseGrenadeProj`, `DT_TFBaseRocket` or `DT_TFBaseProjectile`, the most derived first.

**Measured on `z1800`** (`playback-projectiles`). The control: all 1,604 projectiles received a non-zero
`m_vInitialVelocity`, so the key reads. The kinds: `CTFGrenadePipebombProjectile`, `CTFProjectile_Jar`, `_JarMilk` and
`CTFBall_Ornament` read as pipebombs; rockets, sentry rockets, flares, arrows and healing bolts read as rockets. 115,710
poses were compared, and 12,288 frames were hidden by `DrawModel`. Within a projectile's first second, 30,904 of 42,082
poses differ by up to 70.8 units, which is the spawn history the timeline lacks. After the first second, 7,536 of 73,628
differ. Of those, 7,148 are past the newest sample or off the interpolation list, which is the extrapolate-and-hold the
doors showed. The other 388 are at most 0.27 units, all landed stickies.

**Played now**: rocket, sentry rocket, flare, energy ball, pipebomb, jar, jar milk, jar gas, cleaver, stun ball and
ornament. **Not yet**, with their engine read done (on the same branch next):
- The arrow family (arrow, healing bolt, grappling hook). Its `ClientThink` sets `EF_NODRAW` on a dormant arrow and follows
  a bone-attached one's target (`c_tf_projectile_arrow.cpp:98-140`).
- The fireball, energy ring and arm orb. Their client `Spawn` sets the render mode.
- A rocket's `mini_rockets` model swap in `Spawn` (`tf_weaponbase_rocket.cpp:192-200`), which neither implementation has.

**The arrow, read further (2026-12-10).**
- Its creating `OnDataChanged` sets `CLIENT_THINK_ALWAYS` (`c_tf_projectile_arrow.cpp:63-70`).
- `CClientThinkList::PerformThinkFunctions` runs from `SimulateEntities` (`cdll_client_int.cpp:2005`) with no dormancy test
  (`client_thinklist.cpp:186-220`, `:266-300`). So a dormant arrow still thinks, and its think sets `EF_NODRAW`
  (`c_tf_projectile_arrow.cpp:135-139`).
- Only `RecvProxy_EffectFlags` clears that flag again, and it runs only when an update carries `m_fEffects`. An arrow that
  wakes with unchanged effects therefore stays hidden. The player's receive, by contrast, writes `m_fEffects` from the
  held state on every update, so a port needs the receive to write only what the update carried.
- The think also ends early: `CheckNearMiss` sets `CLIENT_THINK_NEVER` when `UTIL_BPerformNearMiss` returns true
  (`c_tf_projectile_arrow.cpp:146-158`, `cdll_util.cpp:1327-1378`). An arrow whose think stopped is never hidden.
  **This paragraph first said the answer needed a trace through the map and hitboxes, and that was wrong.** Read to the
  end, `UTIL_BPerformNearMiss` returns true when the arrow points away from an alive enemy local player, and true for any
  arrow whose 200-unit path passes within `NEAR_MISS_THRESHOLD` (120, `c_tf_projectile_arrow.cpp:36`) of them, whatever its
  400-unit trace finds. The trace only chooses whether the near-miss sound plays. So the port needs the local player, both
  teams, his life state and the arrow's movetype and facing, and no trace.
- Bone attachment is client-created arrows only: `AttachEntityToBone` callers are `MoveBoneAttachments`
  (`c_baseanimating.cpp:6705-6720`), the bow HUD (`tf_hud_bowcharge.cpp:186`) and `c_tf_player.cpp:10240`. So a networked
  arrow never takes the `m_pAttachedTo` branch.

**The arrows, ported (2026-12-10).**
- **`C_TFProjectile_Arrow::OnDataChanged` calls no base** (`c_tf_projectile_arrow.cpp:63-82`). So an arrow, unlike the
  rocket it derives from, skips `C_BaseAnimating`'s `ResetLatched` and `C_BaseEntity`'s creation `UpdateVisibility`. It
  keeps its seeded spawn history, and it joins the render list through `PostDataUpdate`'s should-draw change
  (`c_baseentity.cpp:2649-2655`). The healing bolt calls it after its trail, and the grappling hook before its rope (`:209`, `:215`).
- **The grappling hook's `ClientThink` is its rope alone and calls no base** (`:273-276`), so a hook is never hidden. The
  server parents only the hook (`tf_projectile_arrow.cpp:1436`), so a thinking arrow's origin is its abs origin.
- **The receive wrote `m_fEffects` on every update, and a same-serial re-entry wrote everything.** Both would undo the
  think's `EF_NODRAW`. Both were fixed first: a field is written only when its buffer names it. A re-entry's buffer is its
  baseline overlaid by its wire (`CL_CopyNewEntity`, `0x180088f40`). The second fix also stopped a re-entry from erasing a
  client-side `FrameAdvance` stamp.
- `SimulateEntities` now runs the think list before each `Simulate` (`cdll_client_int.cpp:2005-2014`). The demo player
  draws a played class only while its entity is in the render list.

**Measured on `z1800`** (`playback-handles`, which counts timeline-drawn props whose host entity has no render handle).
Every played class had its handle on every frame compared: 368,320 door frames, 184,160 dynamic-prop frames, 1,095
arrow and 1,438 healing-bolt frames among them. So on this demo the new filter removes nothing the timeline drew. Three
unplayed classes would lose frames, and they are for later groups: `CBaseEntity` (92,080, render mode none),
`CTFWearable` (919,993 of 2,999,010 with no model loaded) and `CTFWearableRobotArm` (all 16,364 with no model loaded).
Nobody has looked at arrows in the viewer.

**On two 2026 pub matches** (`tf2-2026-pub-pov-clean` and `-cheater`, the same probe), the filter does change frames:
- **`CBaseDoor`, 61,669 and 74,452 frames with render mode none.** These are invisible `func_door` blockers. The renderer
  already skips a render-none prop in every pass (`EntityModels.Instances.cs:377`), so dropping them earlier changes
  nothing drawn. The same holds for `CTFProjectile_BallOfFire` (202 frames, render mode none from the server's `Spawn`).
- **Healing bolts: 43 frames with `EF_NODRAW` set by the think, 40 of them dormant.** The other three are bolts that came
  back into view with the flag still set, which the engine keeps hidden until the server sends `m_fEffects`. The timeline
  drew them, so this one is visible, and it is the engine's answer.
- **Dormant at the drawn frame, drawn by the timeline**: 9 and 6 rocket frames and 17 and 9 pipebomb frames. The host
  decides dormancy at the frame it draws, from the packets it has read; the timeline decides by tick.

### Group A, the rest of the projectiles (2026-12-10)

- **The fireball, energy ring and arm orb need no client code to draw.** The server sets their render state in `Spawn`
  and the wire carries it. The fireball sets render mode none (`tf_projectile_dragons_fury.cpp:65-70`, `GAME_DLL`). The
  energy ring sets it in its shared `Spawn` (`tf_projectile_energy_ring.cpp:182-189`), which the client also runs and the
  received value then matches. The orb sets `kRenderTransAlpha` at alpha 1 (`tf_weapon_mechanical_arm.cpp:586-596`). What
  they add on the client is other systems, not ported here: the fireball's client temp entity with its particle and its
  dynamic light for the local owner (`:483-530`), the ring's trail particle (`:338-352`), and the orb's particles
  (`:898-934`). All three are played. On `pub-pov-clean`, 202 fireball frames (all render none) and 248 orb frames, none
  without a handle.
- **The rocket's `mini_rockets` swap never runs on the client.** `C_TFBaseRocket::Spawn` asks `GetLauncher()`
  (`tf_weaponbase_rocket.cpp:131-139`), but client `Spawn` runs inside `PreDataUpdate` on creation, before the receive
  writes `m_hLauncher` (`:46`), so the launcher is null then. The mini model reaches the client as the server's model
  index. Nothing to port.
- **The bone setup's `SetSequence( 0 )` is not a group A item.** `StandardBlendingRules` writes `m_nSequence = 0` for a
  sequence that is −1 or past the model's count (`c_baseanimating.cpp:1967-1970`), and through `SetSequence` recomputes
  the client-side animation flags. It runs only for an entity whose bones are set up, which the renderer decides. So it
  belongs with `MaintainSequenceTransitions`' parity copy (`ClientEntity.MaintainSequenceTransitions`, which nothing calls
  yet), as one piece that feeds bone setup back to the host. The model facts also need the sequence count for it.

### Group A, dynamic props (2026-12-10)

**The player had no client-side animation.** It interpolated the cycle, pose parameters and layers, but nothing advanced a
cycle per frame. The old timeline rebuilt that clock as a function of the tick and the renderer patched it frame by frame
(the B876 machinery). The engine's, read from the SDK:

- `OnRenderStart` runs `InterpolateServerEntities`, then `C_BaseAnimating::UpdateClientSideAnimations`, then
  `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2156`, `:2189`, `:2194`). The walk (`c_baseanimating.cpp:6368-6381`)
  skips an entry whose flags lack `FCLIENTANIM_SEQUENCE_CYCLE`. `UpdateClientSideAnimation` (`:5134-5146`) latches the
  animation variables and then runs `FrameAdvance( 0.0f )`, for a sequence other than −1.
- `FrameAdvance` (`:5464-5549`) returns with no studio header, and returns without restamping when `curtime − m_flAnimTime`
  is at most 0.001. A zero `m_flAnimTime` advances nothing. Otherwise it adds `interval × GetSequenceCycleRate ×
  m_flPlaybackRate`, stamps `m_flAnimTime = curtime`, and wraps a looping sequence by `−= (int)` or clamps the rest to 0 or 1.
  `GetServerIntendedCycle` is −1 on every client class (`c_baseanimating.h:430-431`), so its correction never runs.
- `C_DynamicProp::ComputeClientSideAnimationFlags` drops the flag for no sequence or a zero cycle rate (`c_props.cpp:104-117`).
  The flags are computed when the entity joins the list (`:6324`), and again in `PostDataUpdate` when the sequence, a pose
  parameter or a controller differs from what `PreDataUpdate` kept (`:4644-4664`, `:4697-4735`).
- `RecvProxy_AnimTime` runs only for an update that carries `m_flAnimTime` (`c_baseentity.cpp:316-342`). **The player's
  receive wrote it from the held state on every update.** A client-side entity is never sent one, so every packet would
  have zeroed `FrameAdvance`'s stamp. It now writes only what the update carried.
- `C_BaseAnimating::OnDataChanged` (`:4968-5060`) runs `ResetLatched` on creation (`:5004-5006`). It also runs
  `ResetClientsideFrame` (`SetCycle( 0 )`, `c_baseanimating.h:348`) when a client-side entity's `m_bClientSideFrameReset`
  differs from the value `OnPreDataChanged` kept (`:4760`, `:5022-5029`). The player had neither.

**The creation reset corrects the projectile port above.** A rocket's `OnDataChanged` reaches `C_BaseAnimating`'s with no
override between (`tf_weaponbase_rocket.cpp:222-224`; `C_TFBaseRocket` → `C_BaseProjectile` → `C_BaseAnimating`,
`baseprojectile.h:35-39`). So one render after `PostDataUpdate` seeds the spawn history, `ResetLatched` replaces it with
three entries of the origin as that frame drew it, at the frame's curtime. The seed shapes only that first frame's
interpolation, and `DrawModel` hides it. A grenade seeds after calling its base (`tf_weaponbase_grenadeproj.cpp:181`),
so its seed survives. The projectile tests now build projectiles as the animating entities they are. Rerun after the
port, `playback-projectiles z1800` printed the figures above unchanged, digit for digit. That is what the arithmetic
predicts rather than a dead instrument: the reset's entries sit at the creating frame's curtime, so only a render time
before it reads the back-dated seed. A rocket is drawn from 0.2 s after `Spawn`, by which time the render time
(curtime less an interpolation of at most 0.1 s) is already past the reset.

**Measured on `z1800`** (`playback-animated z1800`). The control: 184,160 poses of the seven `CDynamicProp`s, all
client-side animated, positions and sequences agreeing exactly, and four of the seven advanced by the host. The other
three never change cycle. Without the frame reset, 20,549 cycles were more than a thousandth from the timeline's
closed form, the worst exactly 1.0: a resupply locker the host held finished while the timeline restarted it. With it,
19,676 differ, at worst 0.033 cycles. **That residue is the probe's frame step, not the host.** The host reads each reset
in the first drawn frame at or after the timeline's reset tick: 0.11 to 1.5 ticks later in the twelve traced. The cycle
then starts from that frame's curtime, as the engine's does. The probe steps 0.3 to 2.2 ticks a frame, and 1.034 cycles a
second × two ticks is 0.031.

**Played now**: `CDynamicProp` and `CBasePropDoor` (whose `OnDataChanged` moves only its physics shadow, `c_props.cpp:150-163`).
A played prop reaches the renderer as received, so the renderer advances nothing more. Not ported: the player's own
`UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`, its anim state first), and the bone setup's `SetSequence( 0 )`
for a sequence the model lacks (`c_baseanimating.cpp:1967-1970`), which `FrameAdvance` would then read. Nobody has looked
at the props in the viewer yet.

### Group A, players: the design (2026-12-10)

**The engine runs the whole anim state once per drawn frame.** `OnRenderStart`'s `UpdateClientSideAnimations`
(`cdll_client_int.cpp:2189`) reaches `C_TFPlayer::UpdateClientSideAnimation` (`c_tf_player.cpp:4275-4303`). That calls
`m_PlayerAnimState->Update( yaw, pitch )`, with the local player's own `EyeAngles()` and everyone else's received
`m_angEyeAngles`, then the active weapon's addons, then `C_BaseAnimating::UpdateClientSideAnimation`, which is the
`FrameAdvance` already ported. `CTFPlayerAnimState::Update` (`tf_playeranimstate.cpp:325` on) runs in this order:
1. A custom model that does not use class animations sets its render angles and clears the state.
2. `ShouldUpdateAnimState` gives false for `EF_NODRAW`, a dormant player, or a dead one not dying
   (`multiplayer_animstate.cpp`, after `:1370`). Then the state is cleared.
3. The eye angles are stored, normalised.
4. `ComputeSequences`: the main activity and its sequence, then the gesture layers.
5. `SetupPoseParameters`. Then the weapon's player pose parameters, move yaw unless taunting or stunned, the taunt and
   kart overrides, and aim pitch and yaw.
Animation events reach it as `DoAnimationEvent`, from the `CTEPlayerAnimEvent` temp entity as each message is read.

**Ours is split.** Read by an Explore pass:
- **Per demo tick, inside the timeline build.** The activity and gesture state machine: `PlayerGestureFeed`
  (`HandleJumping`, `HandleSwimming`, `StepMoving`, `RestartMainSequence`, the recorded events), and
  `PlayerActivityState.For`. Both are called from `DemoTimeline.cs` around `:5675-5736`.
- **Per drawn frame, in Core.** The feet, `PlayerFeet.Advance` with `FeetYaw.AimYaw`.
- **Per drawn frame, in Scene.**
  - The main-sequence roll, `EntityModels.Sequences.cs` `DesiredSequence` and `MainSequence`, cached and rederived after a
    jump.
  - The pose-parameter latch, `EntityModels.Layers.cs` `LatchPlayerPose` over `PoseValues`.
  - The gesture layers and their clocks, `LayersFor` and `StepGestureClocks`.

So the state machine that the engine steps per frame is a function of the tick here. That is B928's shape, and
`a-state-machine-is-ported-as-a-state-machine` is the rule.

**The design.** A player is played when the host holds its anim state:
1. **The receive fills the player's inputs on its `ClientEntity`.** These are the eye angles, flags, ground entity, water
   level, conditions, class, active weapon and custom model. Velocity is `EstimateAbsVelocity`, from the interpolated
   origin. Every field is written only when its buffer names it, as everything since the effects fix is.
2. **A per-player anim state, held by the entity and so checkpointed by `StateCopy`.** It is stepped in
   `UpdateClientSideAnimations` for each player, in the engine's order above, before its `FrameAdvance`. The existing
   logic moves rather than being rewritten. `PlayerActivityState`, `PlayerGestureFeed`'s handlers and `PlayerFeet` /
   `FeetYaw` take the host's per-frame values where they take per-tick ones today. The main-sequence choice moves out of
   Scene with them. It needs the model's activity-to-sequence table, which the install answers, as it answers
   `ModelFacts`.
3. **The temp entity's events are read by the host as each message is read.** This is group C's route, entered early for
   this one event.
4. **`CTFPlayer` joins `PlayedClasses`.** The drawn pose is then the host's: sequence, cycle, pose parameters and
   layers. Scene's roll, latch and gesture clocks come out for a played player, and the timeline's player build stays
   only as the control until group A ends.
5. **`IEyeSource` and `IViewmodelSource` move to the host after that**, since both read the player.

**Order and control.** Steps 1, 2 (feet and aim pose parameters first, the smallest piece with the clearest control),
then the main sequence, then the gestures with step 3, then step 4. Each is compared with the timeline's pose at the same
fractional tick, with a probe beside `playback-animated`. The known differences are B928's: a state the timeline steps per
tick and the host per frame differs within a tick, and the difference is the host's to keep.

### Group A, players: steps 2 to 4 landed (2026-12-10)

**What the host's anim state runs now.**
- `CTFPlayerAnimState::Update`, in the engine's order, per drawn frame. It covers the main sequence, the gesture slots,
  the weapon's player pose parameters, move yaw, and aim pitch and yaw.
- **The control stun reads `m_iStunIndex`.** On the client, `IsControlStunned` needs `GetActiveStunInfo()`, which is
  non-null only for `m_iStunIndex >= 0` (`tf_player_shared.cpp:7474-7475`, `:9952-9961`). The client's default is -1.
- **The taunt and kart overrides force the aim yaw** (`tf_playeranimstate.cpp:425-500`).
  - Taunting puts the eye yaw on the received `m_flTauntYaw`.
  - **A forced yaw snaps the feet, and the first version did not.** It passed an infinite speed, which sets the goal and
    then converges at 720 degrees a second. A test caught it: the kart case read 91.8 where the engine gives 100.
- **`C_TFPlayer::OnNewModel`** (`c_tf_player.cpp:5343-5361`) runs after the base half on a model change.
  - `InitializePoseParams` sets each pose parameter to 0.0.
  - `m_PlayerAnimState->OnNewModel()` runs `MultiPlayerPoseData_t::Init`. Its `m_flLastAimTurnTime = 0` lets the next
    standing update plant the feet under the eyes.
  - Then it runs `ClearAnimationState`.
- **Step 4: the scene draws the host's pose.**
  - `CTFPlayer` is in `PlayedClasses`.
  - `TimelineMoments.PlayPlayers` hands each player the host posed a `HostPlayerPose`: model, sequence, cycle, pose
    parameters, layers and the render yaw.
  - `PlayerProps` draws it in place of the scene's own roll, latch and gesture clocks, and only when the host's model is
    the one the scene would draw.
  - Two kinds of player stayed on the timeline: a taunting player, since the scene's VCD sequence was not on the host,
    and a custom model, since its render angles are not. The taunt moved to the host later the same day (below).

**The recorder animates on his `pl.v_angle`, not on his received eye angles.**
- `C_TFPlayer::UpdateClientSideAnimation` runs the local player's anim state on `EyeAngles()` (`c_tf_player.cpp:4279-4284`).
- Outside a kill cam that is `pl.v_angle` (`:7280-7290`, `baseplayer_shared.cpp:303-311`). `g_nKillCamMode` is never
  assigned on the client.
- `InterpolateViewpoint`'s `SetLocalViewAngles` writes it every rendered frame, as above.
- So the host now holds its own `DemoPlayer`, as the engine's `CDemoPlayer` is per client. It interpolates the viewpoint
  at the drawn tick before `OnRenderStart`.
- A checkpoint shares the player's construction-time arrays and copies the rest, so a seek replays the same view.

**Read, and left alone.** `C_BasePlayer::PostDataUpdate` also sets the local player's `m_angRotation` from the engine's
view angles (`c_baseplayer.cpp:865-883`). Nothing that reaches a pose reads it:
- only `EstimateYaw`'s standing branch reads it;
- move yaw writes zeros whenever the player stands (speed at most 0.5);
- any velocity replaces the estimate outright.

*Arithmetic.*

**Measured on f12, through the production path** (`playback-players`, the presenter's list, fractional steps). Before the
recorder was hosted:
- **Coverage:** 925,717 of 925,717 eligible poses carried the host's pose.
- **The model "mismatch" was a control, not a fault.** The first run reported 20%. All of it was dead players, who are not
  drawn. Among the living, 80 poses sit at class changes on another model, and those are drawn off the timeline.
- **The host's yaw against the timeline's, over 742,155 living poses:** mean 0.11 degrees, max 177.92.
- **Eye yaw:** mean 0.07 degrees, 808 poses over 5 degrees.
- **The outlier is open: entity 5 at ticks 10624 to 10631.** The host's interpolated eye yaw swings in from 179.8 just
  before a teleport.
- **Main activity:** 5.8% of poses disagree, mostly JumpStart or Jump on one side against Airwalk on the other. Both
  sides take the same flags and differ in velocity: the timeline differences positions per tick, and the host runs
  `EstimateAbsVelocity` per frame.

### Group A, players: the taunt on the host (2026-12-10)

**A taunting player now draws the host's pose.** Two engine pieces were missing, and both are ported.

**The scene entity, `C_SceneEntity`, runs on the host** (`ClientScene`). *Read from published source*, quoted in full in
the engine read for this step:
- `PreDataUpdate` keeps `m_bWasPlaying`. `PostDataUpdate` loads the scene on creation and strips every event except
  flex, expression, gesture, sequence, speak and loop (`c_sceneentity.cpp`).
- A change of playback clears each actor's scene events and resets the simulation.
- `DoThink` runs in `ClientThink`, inside `PerformThinkFunctions`, after `UpdateClientSideAnimations`. It wipes the queue
  when not playing, retries queued starts, skips when paused, runs `CChoreoScene::Think` at the entity's own clock, and
  then advances that clock by the frame time.
- The entity's clock is zeroed at construction and is never reset by a restart.
- `CChoreoScene::Think` handles the first loop that fires, then runs every event at the scene's previous time, in
  `EventLess` order.
- A gesture or sequence event on a TF player starts `StartGestureSceneEvent`: the VCD gesture slot is reset, then the
  sequence is added at weight 1 with autokill. A non-looping sequence starts at `(scene time − event start) / duration`
  into it.
- The slot is reset on stop only when the scene contains a loop.

**One wrong expectation, recorded because it is easy to repeat.** The loop test first expected a fold back to 0.25 to
re-add the gesture. It does not: events run at the scene's *previous* time, so a fold to 0.25 is not earlier than the last
process. The code was right; the test's expectation was changed.

**The taunt's `move_x` and `move_y` run on the host** (`Taunt_ComputePoseParam_MoveX/MoveY`,
`tf_playeranimstate.cpp:821-901`). *Read from published source*:
- `move_y` steps toward the sign of `m_flTauntYaw − m_flPrevTauntYaw` by `frametime / m_flTauntTurnAccelerationTime`, or
  by 1 when that is 0, and decays back to 0 while the yaw holds.
- `m_flPrevTauntYaw` is taken in `OnPreDataChanged` (`c_tf_player.cpp:4390`), so the difference holds between packets.
- The acceleration is the taunt item's `taunt turn acceleration time`. `UpdateTauntItem` parses it when the taunt slot or
  item definition changes, on any update but the creation (`c_tf_player.cpp:4455-4458`, `:4899-4926`).
- `move_x` steps on `m_nButtons`. A demo plays without prediction, so the buttons stay 0 and `move_x` never leaves 0.
- **A trap that cost one run:** the engine's `Sign` is 1 at zero (`mathlib.h:736-739`). `MathF.Sign` is 0 there, which
  makes the decay step 0 whenever the yaw holds and an acceleration is set. The conformance test caught it.

Not ported: `CanMoveDuringTaunt`'s competitive-mode refusals, which read the game rules.

**A custom model without the class's animations now turns on the host too** (`tf_playeranimstate.cpp:340-366`), so no
player is left on the timeline. *Read from published source*:
- `m_angRender` is the set `m_angCustomModelRotation` whole, or the eye yaw with zero pitch and roll when no rotation is
  set. A model that does not rotate leaves it as it stood.
- `CustomModelHasChanged` compares the networked `m_iClassModelParity` with the client's old copy
  (`tf_playerclass_shared.cpp:122-130`). A change runs `RestartMainSequence`: cycle 0 at `m_flAnimTime = curtime`.
- The test is on the entity's own fields rather than the timeline's body, as the engine reads them, so the branch runs
  even when no frame inputs are handed in. The host's pose now carries pitch and roll as well as yaw.

**Measured on f12 after both ports**, same probe. *Measured on the corpus.*
- **Coverage:** 927,386 of 1,004,689 poses carried the host's pose. Every pose is now eligible, and the 77,303 without
  one are the dead, dormant or undrawn players the host does not update.
- **Taunts:** 1,669 updated taunting poses, 1,580 of them with the host's VCD layer active. **Open:** the other 89 are not
  yet explained; a scene that has not reached its gesture's start time is one candidate.
- **Yaw:** mean 0.15 degrees (was 0.11), max 177.92. **Eye yaw:** mean 0.09 (was 0.07), 1,478 over 5 degrees (was 808).
  The growth comes with the taunting players added to the comparison. **Open:** whether the timeline or the host is
  right for a taunting player's yaw.

**Measured on the POV demo `rgl-pug-2026-08-10-pov.dem`**, before the taunt and custom-model ports, through the same
probe as f12. *Measured on the corpus.* The POV demo is much further apart than f12:
- **Coverage:** 1,058,613 of 1,058,613 eligible poses carried the host's pose.
- **Yaw, over 851,861 living poses:** mean 1.93 degrees, max 179.48. **Eye yaw:** mean 1.35, 39,809 over 5 degrees.
  On f12 these were 0.11 and 0.07.
- **The recorder (entity 8), 100,322 poses:** yaw mean 10.64, eye yaw mean 10.88. At a respawn (tick 5079) the host's
  eyes are already at −35 while the timeline's stay at 88 until tick 5086, about 6.6 ticks, which is `cl_interp` 0.1.
- **That recorder gap was the instrument, not either side.** The probe built its `TimelineMoments` without the `Player`
  and `Prediction` that `DemoSystems.Open` gives the viewer's. Without a demo player the timeline cannot run
  `LocalPlayer`, so its recorder fell back to his received, interpolated eye angles, 6.6 ticks late. Wired as production
  wires it, the recorder agrees: **yaw mean 0.22 degrees (max 41.81), eye yaw mean 0.00.** Over every living pose the yaw
  mean falls from 1.93 to 0.71 and the eye yaw mean from 1.35 to 0.09. This is the probe rule in `CLAUDE.md` in action:
  a probe that skips a step production runs measures something production never draws.
- **Main activity:** 14.3% of poses disagree, against 5.8% on f12. The largest pair is host StandIdle against timeline
  Run (65,464). Sampled past tick 1000, the host's own velocity (carried from the call, B243) is often the timeline's
  speed in XY with a large fall in Z, for example (301, −15, −272) against 302. That XY speed is far over
  `MOVING_MINIMUM_SPEED`, so the speed alone could not explain StandIdle. Two more carried values settled it: whether the
  update reached `ComputeMainSequence`, and what `HandleJumping` answered there. Of 30 samples, every one reached it.
  - **8 of 30 are the engine's own landing frame.** `HandleJumping` answered StandIdle, on the ground, with Z between
    −95 and −1,138. `tf_playeranimstate.cpp:1446-1454` takes the air-walk branch while `m_bInAirWalk` holds, clears it on
    `FL_ONGROUND`, and leaves `idealActivity` at the `ACT_MP_STAND_IDLE` the caller started with. Then `:1534` returns
    true because `m_bJumping` is still set: only the jump branch (`:1478-1510`) clears it, and the air walk took that
    frame. So the engine stands for one frame on landing from an air walk that began as a jump. The host does the same.
    The timeline has no such frame. Evidence class: read from published source, and measured on the corpus.
  - **22 of 30 are the timeline's error, not the host's.** The host's velocity is zero with a history of 1-9 entries,
    and the timeline's speed is that of a lerp across a teleport (6,591 to 132,261 units a second). Or the subject is the
    recorder (entity 8) at 30-42 units a second, whose body neither side yet puts on the predicted origin (next item).
  So the pair is no host defect. It is measured, not just argued, only on these 30 samples. The share of the 65,464 in
  each class is not counted.
- **Position:** mean 8.5 units, 105,482 poses over 1 unit. **The recorder carries most of it: mean 51.6 units, 94,239
  of his 100,322 poses over 1 unit.** The host places him on his interpolated network origin, like everyone else. The
  timeline places him at the recorded view. **Neither is the engine's:** demo playback runs prediction (D205,
  `CL_RunPrediction`, engine `0x180092710`), and `CPrediction::FinishMove` writes the local player's origin as well as his
  velocity. So the recorder's body belongs on the predicted origin. That is the host's next structural piece: prediction
  run on the host, not in Scene.
- **Prediction on the host (B862, the player half).** The engine's shape, read: the local player is predictable from his
  first `OnDataChanged` (`c_baseplayer.cpp:1014-1020`, `CheckInitPredictable` at `c_baseentity.cpp:3312`). `PostDataUpdate`
  then latches nothing for him (`:2578-2598`). `RunSimulation` latches his variables after every command, at that
  command's `curtime`, `m_nTickBase · TICK_INTERVAL` before it (`prediction.cpp:1226`, `:1276`, `:1635`). Re-running the
  same commands each frame replaces those entries, because `AddToHead` flushes anything at or after the new time
  (`interpolatedvar.h:704-719`). He is drawn at `GetFinalPredictedTime() − TICK_INTERVAL + interpolation_amount ·
  TICK_INTERVAL`, with the one-tick amount a predictable gets (`c_baseentity.cpp:2853-2862`, `:5925-5928`). The host now
  does the same: `ClientEntityList.RunPrediction`, fed by `RecorderPrediction.FrameThrough` once a frame after the ticks.
  Measured on the same demo and sampling: **the recorder's position, host against timeline, falls from a mean of 51.6
  units to 6.35, and his yaw from 0.22 degrees to 0.00.** Every living pose: 8.5 units to 3.2. **Open:** 88,942 of his
  100,322 poses are still more than 1 unit off. The timeline puts him at the recorded view less his view offset. The
  recorded view is the recording client's own predicted eye, so it carries live `cl_smooth` error smoothing, which
  playback never applies (`GetPredictionErrorSmoothingVector` returns zero while a demo plays, `c_baseplayer.cpp:2715`).
  It also carries the live client's own frame fraction. So the timeline is not the oracle here.
  **The residual is horizontal and is one tick of motion.** Per axis over the recorder's poses: mean |x| 3.56, |y| 3.62,
  signed z −0.09. Twenty samples past tick 1000 at 280 units a second are 4.20 units apart, and the host is ahead along
  the motion. 280 × 0.015 = 4.20 (arithmetic). The file writes each tick's `dem_usercmd` before its `dem_packet`
  (measured: ticks 1513-1521 in the listing). So at tick T playback has read command T, and prediction runs through it
  (D205's "commands read by tick"). The recorded view at T is the live client's last render. *Interpolated, not read:*
  that render predicted only through T − 1, which puts the timeline one tick behind the engine's playback body, and the
  host where the engine draws him. TF2 itself has not been asked. A third-person look at the recorder during playback,
  beside his camera, would settle it. Not ported, so the host diverges on those frames:
  - `CheckError`'s `ResetLatched` (`prediction.cpp:128-200`).
  - `ShutdownPredictables` when `sv_client_predict` goes to 0.
  - Frames the port declines, which latch nothing.
- **Position, f12:** 1,045 poses over 100 units carry 99.3% of the gap; the rest average 0.0194 units. The far ones
  are respawns. At tick 335.34 the host has every player at a spawn and on the teleport list, while the timeline has
  them where they were. At tick 3813 the timeline interpolates across a respawn at 155,217 units a second, which the
  engine's teleport list forbids.

### Group A, players: step 5, the eyes (2026-12-11)

**A player is now drawn, and seen through, where the host has him.** Until this step the host handed a player only his
pose; his position and eyes stayed the timeline's. *Read from published source:*
- `CalcInEyeCamView` puts the camera at the target's `GetAbsOrigin()` with his `EyeAngles()` (`c_baseplayer.cpp:1755-1756`).
- `C_TFPlayer::EyeAngles()` is `pl.v_angle` for the local player outside a kill cam, `m_angEyeAngles` for anyone else
  (`c_tf_player.cpp:7280-7290`).

`ClientEntityList.Placed` gives a player the host's interpolated origin and those eye angles. `TimelineMoments` places
every player the host holds as a `CTFPlayer`, and `TimelineEyes` reads the same placement, so the camera and the body
read one answer.

*Measured, f12, production path (`playback-players`):* 1,004,689 eye-view players the host holds, 0 off the host's
origin. The probe's host-against-timeline origin and eye-yaw lines now compare the host with itself and read as that
control; the eye yaw mean fell from 0.07 to 0.02 degrees.

**One `demoplayer`.** `DemoHost.Viewpoint` keeps what each frame's `InterpolateViewpoint` set, and the eye view and the
players read it once the host has landed on the drawn tick (`TimelineMoments.ViewpointAt`). The viewer's own demo player
answers only a frame the host has not landed on: a paused one, or a jump the walk has yet to reach, which are the frames
every played class already draws off the timeline.

**The viewmodels are the host's.** *Read from published source* (quoted in full for this step):
- `DT_BaseViewModel` is `NOBASE`; its `RecvProxy_SequenceNum` restarts the animation on a new sequence, `m_flAnimTime =
  curtime` and `SetCycle( 0 )` (`baseviewmodel_shared.cpp:577-596`, `:622-633`).
- `C_BaseViewModel::Interpolate` (`c_baseviewmodel.cpp:166-221`) runs `UpdateAnimationParity`, the base, then sets the
  cycle to `elapsed × GetSequenceCycleRate × GetPlaybackRate`, looped or held at 0.999. Elapsed is curtime less
  `m_flAnimTime`; for a predicted viewmodel it is the local player's `GetFinalPredictedTime()` plus
  `interpolation_amount × TICK_INTERVAL` less it.
- `UpdateAnimationParity` (`:460-477`) restarts a viewmodel that is not predicted at curtime whenever its parity differs
  from `m_nOldAnimationParity`. Only `DrawModel`'s `STUDIO_RENDER` tail catches that up (`:364-369`), so **an undrawn
  viewmodel restarts every frame until it is drawn**: a spectated player's weapon animation that changed while he was
  not watched starts from the frame the watcher switches to him, not from when the server changed it.
- `C_BaseViewModel::OnDataChanged` makes it eligible, and `CTFViewModel::ShouldPredict` is an owner that is the local
  player, so the recorder's viewmodel is predicted wherever `cl_predict` is (`c_baseviewmodel.cpp:484`, `tf_viewmodel.h`).
  `PostDataUpdate` latches its animation variables after the base, predicted or not (`:488-492`).
- A predictable's interpolation samples at the LOCAL PLAYER's final predicted time (`c_baseentity.cpp:2853-2862`); the
  host had read the entity's own, which only the player held.

`ClientEntityList.Interpolate` runs the viewmodel's override around the base; `TimelineViewmodels` hands the scene the
host's sequence, rate and cycle once the host has landed on the tick and holds the same model, and that hand-over is the
draw that catches the parity up. *Measured, POV, production path:* every one of 114,684 recorder main hands carried the
host's cycle, 73,788 of them mid-animation. A sample past tick 1000 (sequence 28, not looping) climbs 0.025 a tick and
holds at 0.999 from tick 1009.5. Its start, extrapolated, is tick 969; the timeline's parity puts it at 977. *Interpolated,
not read:* the eight ticks are the prediction lead. Elapsed runs on the recorder's tick base, which is ahead of the
server tick by his latency, while the start is the server tick the sequence arrived on, so the predicted viewmodel plays
ahead of the server's clock as TF2's does. TF2 has not been asked.

**Not parity, filed under B862:** the predicted viewmodel's animations are started by the weapon's own predicted code
(`SendViewModelMatchingSequence` inside `RunCommand`), which is not ported, so they start where the server's sequence
arrives. `engine->IsPaused()` is not ported; the host never pauses.

### Group B, the frame state the HUD reads (2026-12-11)

**The engine's route, read.** The HUD asks client entities where they stand: `TFGameRules()`, the player and objective
resources, the teams, the round timers. They are networked entities, so what the HUD reads is what the client has
received. One piece is stamped in the receive itself rather than read at draw time. `RecvProxy_CappingTeam` calls
`C_BaseTeamObjectiveResource::SetCappingTeam` (`c_team_objectiveresource.cpp:36-40`, `:324-343`), which stamps
`gpGlobals->curtime` and fires `controlpoint_updatecapping`, and the control-point icons start their pulse from it
(`hud_controlpointicons.cpp:845-865`).

**One reader.** The timeline's walk built this state per packet inline. It is now `ReadFrameState`, and the walk and the
host call the same code. The host reads it after each packet's entities into `DemoHost.Frame`, with its own previous frame
for the parts that carry client state (objectives, flags, Pass Time, robot destruction), and its own `Materials` string
table for the icon names. The HUD takes the host's frame once the host has landed on its tick
(`TimelineMoments.HostFrame`), and the timeline's record of the tick otherwise.

**Two wrong turns, both caught by the probe.** The first host read was once a frame. On the POV demo the objectives then
differed on 59,701 of 114,684 frames, every time by the pulse start: 320.4 on the host, 320.385 on the timeline, the host
stamping the tick it landed on rather than the packet's. Reading per packet fixed the moment. The second turn stamped the
pulse on `net_Tick`, the clock `curtime` holds during a packet read, which gave 511.98 and 97,259 frames apart. The HUD
does not compare the pulse with that clock: `HudState.CurTime` is `ClientClock.CurTickAt`, which counts demo ticks (B880).
A stamp on the server's clock would sit 191 seconds in the HUD's future and never pulse. The stamp is the packet's demo
tick, the clock the HUD reads, as the walk's was. *Not ported:* that clock's pause and slam corrections are not applied to
the stamp, as the walk applies none.

**Measured** (`host-frame-state`, one tick a frame, every landed tick): the POV demo, 143,355 ticks, and the f12
`cp_process` SourceTV demo, 96,629 ticks, both 0 apart on all thirteen values (round state, rules, server tick, recorder
team, round timers, buildings, teams, scoreboard, ID targets, objectives, flags, Pass Time, robot destruction). The
instrument's control is the run above that found 59,701. The first objectives count, 114,684 of 114,684, was the probe:
it compared the point list and the icon names by reference. The host's missing `Materials` table was found in the same
look and is read now.

### Group B, what the messages leave (2026-12-11)

**The engine's routes, read** (an engine-reader pass, quoted with lines in the session): the server's convars are set
as `net_SetConVar` is read. The touched point is `m_iCurrentCP`, which `CHudControlPointIcons::FireGameEvent` sets from
the local player's `controlpoint_starttouch` and clears on `endtouch` (`hud_controlpointicons.cpp:874-891`) and on
`ResetHUD` (`:753`). The spectator GUI is shown by `__MsgFunc_VGUIMenu` (`clientmode_shared.cpp:199-251`). The escort
panels hear the client-side `escort_*` events each train watcher's `OnDataChanged` fires. The soundscape is
`Soundscape_Update( m_Local.m_audio )` in the local player's `OnDataChanged` (`c_baseplayer.cpp:1051`), which hands it to
`UpdateAudioParams` (`c_soundscape.cpp:555-576`). Every one of them is set as it is read, none from a history.

**On the host.** `DemoHost` holds each as its messages and entities leave it: `ConVars` (one instance between two
`net_SetConVar`s, B848), `TouchedPoint`, `SpectatorGuiShown`, `EscortFor(team)`, and `Soundscape`, taken at render start
when the local player has a data change queued. The walk and the host share each reader (`TouchOf`, `SpectatorGuiShow`,
`EscortPanels`, `SceneSoundscape.Of`), so the two cannot read a message differently. The HUD takes the landed host
(`TimelineMoments.LandedHost`) instead of its frame alone, and so do the recorder's soundscape, the round state and the
holiday vision flags.

**Measured** (`host-frame-state`, every landed tick, with a control column: how many ticks each value was set on the host,
since a value that never leaves its default is 0 apart whatever the host does). All nineteen values 0 apart on every
landed tick of three demos:

| demo | ticks | set on the host |
|---|---|---|
| POV match (`rgl-pug-2026-08-10-pov`) | 143,355 | convars 143,355, soundscape 143,355, spectator GUI 13,247, touched point 5,875 |
| f12 `cp_process` SourceTV | 96,629 | convars 96,629, soundscape 96,629 |
| `pl_upward` SourceTV | 74,082 | convars 74,082, soundscape 74,082, blue escort 68,813 |

A SourceTV client touches nothing and is sent no `VGUIMenu`, so those two stay unset there; the escort is exercised only on
the payload map, one team's. The red panel is exercised by none of the three.

*Not moved:* `ExecuteConsole`'s `sv_allow_wait_command`, read at the viewer clock's tick before each host tick (B832);
it waits for group G's clock. The convar and rules readers stamped at an event's or a shot's own tick (`FindAt`,
`ChristmasActiveAt`, `FixedWeaponSpreadAt`) are group C's.

**More readers of the frame, rerouted.** The ID trace's buildings and dropped weapons now come from the HUD state it is
handed, the halloween scenario and the server time from the landed host's frame, and the spectator view's and the
camera's server tick (FOV time, death and freeze cams) from the landed host's `net_Tick`. Each value they take was
measured 0 apart above, so no output moves; what moved is the source.

**The four entity feeds, on the host (2026-12-12).** The host now owns its own tonemap, shadow control, sun and point
camera feeds. It observes each received entity and samples each feed once per packet, as the timeline's walk does. The
device's tonemap and monitor cameras, the sun glow, the monitor effects count and the shadows read the landed host, and
the timeline otherwise. The point cameras' dormancy is the host's own entity flag, where the timeline asks its dormancy
record. `host-frame-state`, every landed tick, measured:

| demo | ticks | tonemap | shadow control | suns | point cameras | set on the host (tonemap / shadows / suns / cameras) |
|---|---|---|---|---|---|---|
| POV pug | 143,355 | 0 | 0 | 0 | 0 | 143,305 / 143,355 / 0 / 0 |
| cp_process f12 | 96,629 | 1 | 1 | 0 | 0 | 96,602 / 96,628 / 0 / 0 |
| pl_upward f12 | 74,082 | 1 | 1 | 1 | 0 | 74,055 / 74,081 / 74,081 / 0 |

The one tick apart is tick 0 on both SourceTV demos, the first landed tick, and every tick after it agrees. At tick 0 the
timeline already holds the sign-on packet's controllers and the host does not yet. Why the host lands at tick 0 before
the packet carrying them is read is not established here. No demo in the three exercises a point camera, so that feed's
0 apart is not evidence. Its wiring is the same loop the other three use, and a control would need a map with a monitor.

**The death cam's building, on the host (2026-12-12).** `ObserverRagdolls.BuildingOf` takes the landed host. The window
draws each building at its host client entity's interpolated origin (`ClientEntity.Placed`), so its death and freeze cams
now aim there. The demo's own camera (D272) has no host until group G and still reads the timeline's pose.
`host-frame-state` compares the host's origin with the timeline's pose for every building on every landed tick of the
POV pug: they differ on 17 of 6,112 ticks with a building. All 17 are sentry 383 from tick 41622. It stands at
4130 716 592 through 41621 and at 3337.66 1038.50 480.03 from 41622 on, an 800-unit jump with `m_bPlacing` and `m_bCarried`
false throughout, which reads as a new sentry at a reused index. The host holds 3337.66 1038.50 480.03 from its first
frame: a created entity's history starts at its first origin. The timeline's pose starts 13 units away (3350.36 1033.34
481.82) and slides to the same point by 41633. The wire carried no such positions, so the slide is the timeline's own,
mechanism not established. It stays the seek's answer until group G replaces it. The host's side is tested on a sentry
re-created at a reused index (`BuildingOf_ASentryRebuiltAtAReusedIndexWithTheLandedHost_IsWhereTheHostDrawsIt`). That
fixture's timeline answers the same, so the timeline's 13-unit slide on the real demo is still not reproduced.

**Not moved yet in group B:** the dormant players, whose record carries the overhead icons, a state machine the timeline
alone keeps (`OverheadEffects`, B765): it moves with the players' overhead port, not before. The camera's fog. The readers of the rules at an event's own tick are group C's. Fog is a port, not a move: the timeline keeps the controller's current values
only, where the client runs `FogControllerChanged`'s transition on a handle change and `UpdateFogBlend` every frame
(`c_baseplayer.cpp:2767-2873`), and the view blends `lerptime` at draw (`viewrender.cpp:1503-1655`): B139's open list.
The fog is now ported; see the next section.

### Group B, the local player's fog (2026-12-12)

**The engine, read** (source, every branch quoted in the session). `C_BasePlayer::OnPreDataChanged` saves
`m_hOldFogController = m_Local.m_PlayerFog.m_hCtrl` once a frame (`c_baseplayer.cpp:799`, through `AddDataChangeEvent`'s
dedupe), and the local player's `OnDataChanged` calls `FogControllerChanged( updateType == DATA_UPDATE_CREATED )` when the
two differ (`:1051-1056`). That copies the old `m_CurrentFog` colour, start and end and the new controller's, stamps
`m_flTransitionTime` with `curtime` (or -1 to snap), copies the controller whole into `m_CurrentFog` and runs
`UpdateFogController` (`:2767-2797`). `UpdateFogController` runs again in the local player's `Simulate` every frame
(`:2174-2180`): with a controller and no transition it copies the controller only while the old handle equals the current
one and `fogparams_t::operator !=` says it changed (`baseplayer_shared.cpp:2077-2097`, `dirPrimary` within 0.01); with no
controller it sets `farz` -1 and `enable` false; then `UpdateFogBlend` fades the colour, start and end from old to new by
`(curtime - m_flTransitionTime) / duration` and slams the new values once that reaches the duration (`:2840-2873`). The
colour is a `color32`, so each frame's blend truncates to a byte (`SetR`). A new player object starts with
`m_CurrentFog` zeroed (`C_BaseEntity::operator new` clears the allocation) and `m_flTransitionTime` -1
(`playernet_vars.h:77-87`).

At draw, `EnableWorldFog` (`viewrender.cpp:4708-4735`) reads `m_CurrentFog`: `GetFogColorTransition` moves both colours
toward their `*LerpTo` by `1 - (lerptime - curtime) / duration` while `lerptime >= curtime`, and `GetFogStart` and
`GetFogEnd` move toward `startLerpTo` and `endLerpTo` while `lerptime > curtime` (`>`, not `>=`: at `curtime == lerptime`
the colour has reached its target and the start is back to `start`). With `blend`, the colour is primary and secondary
mixed by `0.5 * forward · dirPrimary + 0.5`, `dirPrimary` normalised in place and `forward` the local player's
`EyeAngles()`, `pl.v_angle` (`baseplayer_shared.cpp:303-311`, `c_tf_player.cpp:7280-7290`); then `VectorScale` by
`1.0f / 255.0f`. The 3D sky reads the player's `m_skybox3d.fog` as it stands, with its own `blend` and no transition or lerp
(`:1729-1836`); its blend writes the normalised direction back into `m_skybox3d.fog` (`:1766-1768`), as the world's does
into `m_CurrentFog` (`:1562-1564`), and it stays there until the wire writes the property again.

**"Again" means a write, not a change.** The first port reset the held sky direction when the received value changed; the
second review round read the receive side: a packet that carries `m_skybox3d.fog.dirPrimary` writes it, equal or not, and
an entering entity's baseline writes every field. So the host now resets the hold when a packet's local-player entity
carries the property or enters (`DemoHost.NoteReceived`), and a frame with neither normalises the held, already
normalised, vector again. That is a real difference in the bits: (3, 4, 0) normalised once and twice gives red
`0x3F4CCCCE` and `0x3F4CCCCD` at yaw 0 on this machine (measured). `rsqrtss` is the processor's own estimate, so on
another processor the two may agree; the round-2 test was then `Assume`-inconclusive, which drops the suite's count. The
third review round replaced that with a control that holds on any processor: without a resend a different direction on
the wire is ignored, red the held 0.8 and not (-3, 0, 0)'s 0. The host's own rule has a `RunFrame` test of its own: a
delta re-sending the unchanged direction draws the once-normalised sky, one without it the held one. The world is not affected:
`m_CurrentFog` is the player's own copy, never networked, and is replaced only by `UpdateFogController`'s copy.

**`operator !=`'s direction test is `VectorsAreEqual`** (`vector.h:1303-1310`), which asks x and y `> tolerance` and z
`<= tolerance`, so a NaN in x or y compares equal and a NaN in z does not. The first port wrote all three as `<=` under
one negation, which made a NaN in any component unequal; ported as written.

**Monitors draw through the player's fog, not their own** (read from published source). `DrawOneMonitor`
(`viewrender.cpp:3168-3238`; `USE_MONITORS` is defined for TF, `:65-66`), for a camera with `m_bFogEnable`, saves the local
player's `GetFogParams()` (`m_CurrentFog`), overwrites `enable`, `start`, `end`, `farz`, `maxdensity`, `radial` and
`colorPrimary`'s red, green and blue (alpha kept) from the camera, sets the monitor view's `zFar` to the fog end, draws
through `ViewDrawScene`, and restores the saved copy. So the monitor's fog is the camera's range and colour run through
the player's `GetFogColor` (his `blend`, `dirPrimary` and `colorSecondary`), `GetFogColorTransition` (his `lerptime`,
`duration`, `colorPrimaryLerpTo`) and `GetFogStart`/`GetFogEnd` (his `startLerpTo`, `endLerpTo`); and the draw's
`dirPrimary` write-back does not persist. A camera without fog saves nothing: its view runs `EnableWorldFog` on the
player's own fog, and that write-back stays. `DrawMonitors` runs before the main view (`:2074-2081`) and walks every
active, non-dormant camera (`:3276-3277`).

**With no local player a fogged camera is not drawn at all.** `DrawOneMonitor` returns false before anything else
(`:3183-3186`), so `DrawMonitors` skips it without advancing `cameraNum` (`:3289-3292`) and the shared target keeps what
an earlier camera drew; an unfogged camera still draws, and its `EnableWorldFog` with no player draws no fog
(`:4713-4734`, `GetFogEnable`'s `if ( pFogParams )`, `:1675-1678`). The second round's `DemoHost.MonitorFog(cameraIndex)`
skipped the walk without a local player and answered null for both "not drawn" and "drawn with no fog"; the third review
round caught it. The host now walks every frame through `PointCameraFeed.Walk` (the same filters the timeline uses) and
publishes `DemoHost.MonitorsDrawn`: the cameras drawn, in the walk's order, a fogged one left out without a local player,
each a `ScenePointCamera` with `HasDrawnFog` set and the fog it drew through in `DrawnFog`, null meaning no fog. The
renderer draws a monitor through `MonitorView.Fog`: `DrawnFog` where the host walked, else the timeline's
`pointCamera.Fog ?? WorldFog`; the far plane stays the camera's own fog end (`:3207`). The presentation side maps
`MonitorsDrawn` into the feeds' `MonitorCameras` at merge. A camera that never sends `m_flFogMaxDensity` reads 0, not 1:
`C_PointCamera`'s constructor sets only `m_bActive`, `m_bFogEnable` and `m_bFogRadial` (`c_point_camera.cpp:39-46`), and
the rest is the zeroed allocation.

**How many times a frame `dirPrimary` is normalised depends on the map; the main view's count is ported.** Every
`EnableWorldFog` call runs `GetFogColor`, whose blend normalises `m_CurrentFog.dirPrimary` in place. `viewrender.cpp` calls
it from four places: `CSimpleWorldView::Draw` (`:5768`) unless the eye is in a fog volume, which also serves
`CReflectiveGlassView` and `CRefractiveGlassView` through `BaseClass::Draw` (`:6329`, `:6394`); `CAboveWaterView::Draw`'s
world (`:5948`); its `CReflectionView` (`:6011`), drawn before that world (`:5908-5912`); and `CUnderWaterView`'s
`CRefractionView` (`:6232`). `CAboveWaterView::CRefractionView` sets the water volume's fog instead (`:6060`). Which of
them run is `DrawWorldAndEntities`' choice (`:2652-2718`): cheap or expensive water from `DetermineWaterRenderInfo`,
reflective glass in view, the eye in a fog volume; a freeze frame (`:2059-2067`) skips the monitors and the main world
view altogether, and `cl_drawmonitors` 0 (`:2075-2081`) skips the monitors only (both now ported, below). The main view's count is now
ported (eighth review round): `ViewGates.WorldFogCalls`, which `ViewGates.WorldFogCallsFor` folds from the eye, the water
and the glass, and `DemoHost.RenderView` calls the world fog that many times. With cheap water it is 0 with the eye in a
volume, 3 with reflective glass in view (the two glass views, then the world), else 1. With expensive water and the eye
out it is 2 when reflecting (the reflection, then the world) and 1 when not; with the eye in a volume, 1 when refracting
(the refraction) and 0 when not. The world fog published is the last call's: the main pass's, except under water
refracting, where it is `CRefractionView`'s (`:6232`). Cheap water with reflection or refraction cannot occur
(`m_bCheapWater = !reflect && !refract`, `:2641`, and every early return leaves the defaults, `:2493-2495`). Still not
modelled: a monitor's own eye in a volume; a monitor's own count, since its `ViewDrawScene` (`:3224`) runs
`DrawWorldAndEntities` (`:2652`) too, so it makes 2 world fog calls above reflecting water and 3 with reflective glass,
where the host makes 1 per monitor (it needs each monitor's water and glass, which the presentation has); and the water
volume's fog colour (fifth round, below). Evidence class: read from published source; the count with water is not
measured.

**The render's fog runs only on a frame the render draws, and the wire's write is not a render step (fourth review
round).** Until then the host ran `DrawMonitors`, `EnableWorldFog` and `Enable3dSkyboxFog` in its client frame, every
frame. The engine runs all three inside `CViewRender::RenderView`, and each is gated. A freeze frame
(`!m_rbTakeFreezeFrame[eye] && m_flFreezeFrameUntil > curtime`, `viewrender.cpp:2059-2067`) draws only the saved texture:
no monitor, no main view, no sky, so no fog call and no blend write-back that frame. The frame that takes the freeze
(`m_rbTakeFreezeFrame` set at `:2011-2014`, cleared after its draw at `:2220-2239`) is not one: it draws everything.
`DrawMonitors` runs on `cl_drawmonitors` (`:168`, default 1), `GetDXSupportLevel() >= 70` and no
`RENDERVIEW_SUPPRESSMONITORRENDERING` (`:2074-2081`), which the presentation folds into one gate. The 3D sky's view is
set up only when `PreRender3dSkyboxWorld` answers (`CSkyboxView::Setup`, `:4962-4973`): the sky visible from the view
origin (`IsSkyboxVisibleFromPoint`, `:4775`) or `r_3dsky 2`, `r_3dsky` not 0, a local player, and
`m_skybox3d.area != 255` (`:4843-4863`); only then does `DrawInternal` call `Enable3dSkyboxFog` (`:4894`). The order
within a drawn frame is monitors, then the sky view, which `AddViewToScene` draws at once
(`:2101-2104`, `CSimpleRenderExecutor::AddView` `:924-929`), then `ViewDrawScene`'s world (`:2119`). So the host's fog
moved into `DemoHost.RenderView(ViewGates)`, in that order, after `RunFrame`. `ViewGates.Skybox3dVisible` is the
presentation's answer to the first two sky tests, because the visibility is a BSP question (`BspLeafTree.SkyboxVisibleFrom`
in Content) that Core cannot reference; the host adds the local player and the area itself. A frame the sky does not
draw leaves the held `dirPrimary` un-normalised, so the next drawn frame normalises once: a hidden sky is not a frame of
write-back. The resend is the other way round: `RecvPropVector( m_skybox3d.fog.dirPrimary )` (`c_baseplayer.cpp:193`)
writes the held direction as the packet is read, so `PlayerFog.SkyReceived` runs from the host's packet handling and a
resend on a frozen or sky-hidden frame still replaces what the last draw wrote back. Evidence class: read from published
source, held by PlayerFogConformanceTests with a direction of one millionth along +X, whose first and second
normalisations blend at about 0.55 and 1.

**Fifth review round: a seek renders, the eye can be in water, and three readers of the fog state (D270).** A seek's
replay ran only the host frame, so a landed state lacked every render's write-back: `DemoPlayback.RunFrame` now renders
each frame through its gates, records them beside the frame time, replays a recorded frame with its own gates (a frame
played with other gates replaces the record from there), and snapshots after the render, as a playthrough holds it. The
walk ahead renders every frame whole (seventh round, below). Whether the main view's frame calls `EnableWorldFog` became
`ViewGates.WorldFogCalls`, the count (eighth round, above). `m_bEyeInFogVolume` is set from
`render->GetVisibleFogVolume` (`:2668`). With cheap water (`if ( info.m_bCheapWater )`, `:2674`) the eye in a volume is
`CSimpleWorldView`, which sets the volume's fog instead (`:5766-5781`). With expensive water it is `CUnderWaterView`,
whose own pass draws with the volume's fog (`SetFogVolumeState`, `:6182`) but whose `CRefractionView` calls
`EnableWorldFog` when `m_bRefract` (`:2611-2618`, `:6165-6169`, `:6222-6232`), drawn at once by `AddViewToScene`; that is
the fourth caller in the paragraph above, so under water refracting `DemoHost.WorldFog` is the refraction's fog, not the
main world's. No call publishes no world fog and makes no write-back. A monitor decides
its own eye (`DrawOneMonitor`'s `ViewDrawScene`, `:3224`, through `DrawWorldAndEntities`' `GetVisibleFogVolume`, `:2668`)
and could differ, a camera under water; filed, not modelled: every monitor draws through `EnableWorldFog`. So does the
water volume's own fog colour, which `SetFogVolumeState` leaves in the render context. `GetZFar` (`view.cpp:598-622`)
takes `m_CurrentFog.farz` when `r_farz` is below 1 and `farz` above 0 (`:609-615`); it is read by `SetUpViews` at
`OnRenderStart` (`cdll_client_int.cpp:2184`, `view.cpp:503`, `:633`), before the frame's data changes and
`UpdateFogController`, so `DemoHost.FogFarZ` is the value there, null where the engine does not take it: no local player,
`farz` at or below 0, or a player created that frame, whose new entity is zeroed. Null means the engine falls back to
`r_mapextents * 1.73205080757f` or `r_farz`, the presentation's convars. `ViewDrawScene` clears to the fog colour with
no 3D sky drawn, the sky not visible and radial vis (`:1417-1424`), and `SetClearColorToFogColor` (`:754-768`) reads
the render context's last fog colour, which only an enabled `EnableWorldFog` or `Enable3dSkyboxFog` sets
(`:4720-4725`, `:4817-4827`): `DemoHost.ClearFogColor` is it after the monitors and the sky, before the main view's
world, and it persists across frames. And a player's unsent `m_skybox3d.fog.maxdensity` is 0: `fogparams_t` has no
constructor (`playernet_vars.h:20-48`) and the entity is zeroed; only `C_FogController` sets 1
(`c_env_fog_controller.cpp:46`). Evidence class: read from published source.

**Sixth review round: a held frame and the walk's gates.** The engine renders every frame, but D279 (owner, above Valve)
holds a paused viewer's frame still. So an `AdvanceTo` that plays nothing (the tick already drawn, behind it but past the
frame before, or after `dem_stop`) calls `DemoHost.RenderHeld`: with the gates last rendered it does nothing; with others it
renders those gates on a copy of the player's fog, so the published fog follows them while no blend normalisation, sky
direction or fog colour is written back. A frozen frame now also nulls `ClearFogColor`, as it draws no main view.
`SetClearColorToFogColor` reads the colour back as `unsigned char ucFogColor[3]` (`viewrender.cpp:756-758`); the float to
byte conversion inside `FogColor3fv` is not in the SDK and was not found in the decompiler's database (see below: the wrong binary), so it is left to the
renderer, unverified.

**Seventh review round: a held frame draws from before its render, and the walk renders whole.** A held frame copied the
fog after the frame's own render had written back, so holding gates A, then B, then A again drew A with a second
normalisation, and its clear colour was that frame's world colour. `DemoHost.RenderView` now keeps the state its render
writes back (`m_CurrentFog`, the sky direction, the fog colour: `PlayerFog.Drawable`, three value fields, no allocation)
before it renders, and `RenderHeld` draws from a copy of that, so any held gates show exactly what the frame's own render
would have drawn with them. A frozen frame records its gates too, so a held frame after it with the earlier gates draws.
`DemoPlayback` also holds with the viewer's gates where it returns without rendering: `RunFrame` after `dem_stop`, and
every replay's landed frame (a restored snapshot, a recorded frame with its own gates, or a host already at the target or
stopped). The sixth round had the walk render through the gates of the last seek or advance, read on the walk's thread
at whatever moment it ran, so a landing snapshot depended on thread timing. The walk renders every frame whole again,
which is repeatable, and the landed frame is held with the seek's gates. **D270 divergence, filed:** a playthrough whose
frames before the target had closed gates (the sky hidden, the eye under water, the monitors off) writes back otherwise:
the blend's normalisation (a last-bit difference after the second), the sky's held direction, and the fog colour the
clear reads. A landing from the walk holds the all-open write-back. Closing it needs each walked frame's gates, which only
the camera on that frame decides. Evidence class: read from published source; the divergence is arithmetic, not measured.

**The viewer's own gates, wired at the merge (D283 group B).** Until the merge every frame rendered through
`ViewGates.Drawn`, because `DemoPlayback.AdvanceTo` took its gates before the frame ran, and the gates are this frame's
view's: the freeze frame is decided in `CalcView`, and the 3D sky's visibility and the water plan come from the main view's
cull. The engine's order is `SetUpViews`, then `RenderView` (`viewrender.cpp:2059-2081`, `:4843-4863`, `:2652-2718`). So
the render now waits: `AdvanceTo(tick, jumped)` runs a played frame and leaves its render pending, and `Render(gates)`
renders it after the device's `SetCamera` has culled the view, with `Device3D.ViewGates`. Those gates are the freeze frame
held, `cl_drawmonitors`, `SkyboxView.Visible` of the eye's leaf and `r_3dsky`, and the world fog calls folded from the
water plan the cull USED (its eye in a fog volume, cheap, reflect, refract). A frame past the frames played during a replay
renders with the gates last given. Two device steps moved to make room, because both read the host's render:
- The world fog is taken at the hand-off from the half's feeds, no longer recorded at the cull (`CameraUpload` and the
  main view's `WaterDraw`).
- The monitor views are culled in `CullMonitors`, after the render, as `DrawMonitors` runs inside `RenderView`.

Tested by `Render_APlayedFrame_RendersWithTheGatesGivenAfterItRan` (sabotaged: rendering the played frame at once with
the last gates turns it red) and by the presenter's call-order test. **Not modelled, filed:** reflective glass
(`IsReflectiveGlassInView`, `c_func_reflective_glass.cpp:68`) is not drawn, so it is never in view. That is exact on any
demo with no non-dormant `CFuncReflectiveGlass`; on one that has it, the cheap-water count is 1 where the engine's is 3.
Evidence class: read from published source; nothing drawn was compared by eye.

**The far plane and the radial-vis clear, wired.** Both host outputs above are now read by production.
- **`GetZFar`** (`view.cpp:598-622`) is ported whole as `FreeCamera.GetZFar`: `r_farz` when it is at least 1, else the
  player's fog `farz` when it is above 0, else `r_mapextents * 1.73205080757f`. `SetUpViews` puts that in `m_View.zFar`
  (`:633-638`), and nothing in `CalcView` changes it. `ViewerPresenter.UploadCameraOver` builds the main camera with
  `TickFeeds.MainViewFarZ(landed host)` before `SetCamera`. The host captured `FogFarZ` in `RunFrame`, at its render
  start, which is when the engine reads it. With no landed host, the timeline is not asked, because it records no `farz`,
  so the far plane is the fallback, 28377.92 (arithmetic). The camera's old default was 28000.
- **The radial-vis clear.** `ViewDrawScene` clears to the fog colour when there is no 3D sky (`bDrew3dSkybox`), the sky is
  not visible and the vis is radial (`viewrender.cpp:1417-1424`). The radial flag comes from the closed engine.
  *Decompiled*: `engine.dll` `0x1801c9190`, the vis setup before `0x1801c8cb0`, ORs `USES_RADIAL_VIS` (1) into the return
  flags when the vis origin's leaf flags carry 2, `LEAF_FLAGS_RADIAL` (`bspfile.h:792`). Those flags are read by
  `0x180169ae0` from the short at leaf offset 6, shifted right by 9. So the flag is `BspLeafTree.UsesRadialVisFrom` of the
  eye. The device decides `half.ClearsToFog` at the cull (`WorldRenderer.ClearsMainViewToFog`), with `bDrew3dSkybox` as its
  own sky branch (`SkyboxView.Draws`). Only a `CSimpleWorldView` takes the flags `ViewDrawScene` adds (`:2689-2691`); the
  water views set their own. So the clear is applied where the simple view begins (`BeginSimpleView`), and the
  eye-in-volume clear (`:5772-5780`) still overrides its colour. The colour is the host's `ClearFogColor`. It reaches the
  device as `TickFeeds.ClearFogColor`, then `IViewerDevice.ClearFogColor`, set after `Render(device.ViewGates)`, and is
  taken at the hand-off into `DrawFeeds`. The host keeps it as a float. The renderer turns it into bytes with its existing
  `WaterClearColour`: `FogColor3fv`'s truncation (`FogConstants.StoredByte`, cited there to `materialsystem.dll`
  `0x18002bf40`), then the `HDR_TYPE_INTEGER` tone-map scale with its wrap.

The sixth round's note above, that the byte conversion "was not found in the decompiler's database", was wrong about
where to look, not about the code. The only program in that database is `engine.dll`, and `FogColor3fv` lives in
`materialsystem.dll`. That read was already on record: `docs/measurements/2026-11-02-fog-open-items-plan.md` (the
"fog colour store" row) gives the queued context's `FogColor3f`/`FogColor3fv` at `0x18002bed0`/`0x18002bf40` storing
`clamp( (int)( x · 255.0f ), 0, 255 )`, truncated. It was not re-read for this change, because the headless decompiler
cannot import a second binary. Evidence class: the conditions and `GetZFar` are read from published source. The radial flag
was read in the decompiler. The pure functions are tested on synthetic values. Nothing drawn was compared by eye, and no
corpus map was checked for a radial leaf.

**Not modelled:**
- `r_farz` and `r_mapextents` are fixed at their shipped -1 and 16384. They are cheat convars, and the viewer declares
  neither.
- Without a landed host, the clear colour is null, because the timeline keeps no render-context history. So there is no
  radial clear there.
- Before any fog is drawn, the colour is null, where the engine would clear to the material system's initial colour.
- `DrawOneMonitor`'s own `ViewDrawScene` (`:3224`) can take the same clear from the camera's origin. Monitors do not
  model it.

**`UpdateFogBlend`'s colour is a float to `unsigned char`** (`SetR( byte )`, `networkvar.h:388`; `c_baseplayer.cpp:2850-2852`):
MSVC x64 converts with `cvttss2si` to an int and keeps the low byte, so a curtime before `m_flTransitionTime` (a negative
`flScale`) wraps: -5.5 truncates to -5 and stores 251. The host converts through `int` explicitly. Observed: net10 x64's
own float-to-`byte` also gave 251 here, so the old code was not wrong on this runtime, only unspecified by C#; a saturating
conversion (0) fails the test (sabotaged), and a floor would store 250 (arithmetic). Evidence class: read from published source; the MSVC instruction is
the compiler's documented conversion, not disassembled from `client.dll`.

**Rejected in the same review, with reasons.** The monitor view's far plane at `fog.End` with an end at or before the near
plane: the engine sets `monitorView.zFar = pCameraEnt->GetFogEnd()` the same way (`viewrender.cpp:3207`), and our
`MatrixBuildPerspective` port divides in float and does not throw. The `0.5` in `ReciprocalSqrt`'s Newton step associated
differently from `_SSE_RSqrtInline`: multiplying by 0.5 is exact, so the order cannot change a bit.

**The normalisation is the live `VectorNormalize`** (`vector.h:2239-2252`): the squared length plus `1.0e-10f`, then
`_SSE_RSqrtInline` (`:2224-2235`, `rsqrtss` and one Newton step) and three multiplies, so a zero direction stays zero and
blends half and half. The first port read `:1258-1276`, which is inside a `/* */` block and makes zero (0, 0, 1); a
reviewer caught it (read from published source). The port is `VectorMath`, moved from Scene into Core for it.

**Neither draw gates the range.** `EnableWorldFog` and `Enable3dSkyboxFog` set linear fog whenever `enable` is on
(`viewrender.cpp:4720-4729`, `:4817-4831`). materialsystem's queued `FogStart`/`FogEnd` (`0x18002c3d0`/`0x18002c0c0`)
store the float as given, and shaderapi's `SetPixelShaderFogParams` (`shaderapidx9.dll` `0x180022b90`, read in the
decompiler) packs `w = end != start ? 1 / (end - start) : 1`, `x = start * w`, `z` the max density clamped to 0..1: an
empty range draws with `w` 1, a reversed one with `w` negative. The first port returned no fog for `end <= start`, as
`EntityState.FogAt` and the point camera's read had since B139; all three gates are gone and `FogConstants` packs as
shaderapi does, `x` now the product rather than `start / range`.

**On the host.** `PlayerFog` holds `m_CurrentFog`, the old handle and the transition. `DemoHost.RunFrame` hands it the
local player's queued data change (handle, the resolved controller's `m_fog`, whether it is the creation) at render
start, as the soundscape is taken, runs `UpdateFogController` after `Simulate`, and then draws `WorldFog` and `SkyFog` at
the frame's `curtime` with `ClientEntityList.LocalViewAngles` as the eye. The old handle before a frame's packets is the
one the last data change read: the handle changes only by a packet the player is in, and each such frame queues a change.
The camera's feeds take the landed host's fog (`CameraPresenter.FeedsNow(landed)`), the timeline's otherwise.

**A correction found on the way.** `EntityState.FogAt` scaled the colour by dividing by 255; the engine multiplies by
`1.0f / 255.0f`, which differs in the last bit on some bytes. Changed to the engine's form, with `FogSampleDecodeTests`.

**Tested** (`PlayerFogConformanceTests`, synthetic, 1/64 s ticks so every clock is exact): a handle change on a delta
fades over the new controller's four-tick duration (start 100→325→550→775→1000, red 200→150→100→50→0); the player's
creation snaps where a fade from the zeroed fog would draw none; no controller draws none; a `lerptime` 10.0625 with
duration 0.125 draws start 500 and 600 at 10 and 10.015625, then 100 at 10.0625 while the colour has reached the target;
`blend` with `dirPrimary` (-2, 0, 0) draws the secondary colour, which an unnormalised direction would not. Sabotage:
`m_flTransitionTime` never -1 on a snap reddened the creation and lerp tests. The review round added: the copy under an
unchanged handle, and its two refusals (mid-transition, and while `m_hOldFogController` still names the old controller);
`operator !=` field by field with `dirPrimary` 0.009 the same and 0.011 different; red 201 fading to 0 a quarter of the
way stored 150, not 150.75; the sky's own blend on the host; the blend at yaw 90, pitch 90 and yaw 60; a valid handle
naming no entity and a controller deleted mid-play; a zero direction blending half and half; an empty and a reversed
range drawn. The expected colours are the products' float bits, not the code's own multiply. The second review round
added: `operator !=` with a NaN in each direction component; the monitor's blend (camera red 200, green 100, blue 0
against the player's secondary at yaw 60 is 150, 100, 50) and lerp (half way to his targets) and the player's fog
unchanged after it; both monitors on the host, fogged and unfogged; the sky's held direction with and without a resend;
and the point camera's fog kept for an end at or before its start.

**Measured** (`host-frame-state`, every landed tick, with world and sky fog in the control column):

| demo | ticks | world fog off the timeline | world / sky fog set on the host |
|---|---|---|---|
| POV match (`rgl-pug-2026-08-10-pov`) | 143,355 | 0 | 143,355 / 0 |
| 2011 `koth_viaduct` POV | 8,287 | 8,287 | 8,287 / 8,287 |
| 2009 `cp_badlands` POV | 37,397 | 0 | 37,397 / 37,397 |
| f12 `cp_process` SourceTV (`demostf-cp_process_f12-2026-08-08-2207`), after the review round | 96,629 | 0 | 96,629 / 0 |

Sky fog is 0 apart on all four. The SourceTV client's own entity names the map's controller, and its fog matches the
timeline's on every tick; it sends no `m_skybox3d.fog` with `enable` on. The first three rows predate the review round
(the live `VectorNormalize`, the ungated range); only the SourceTV row was taken after it. The viaduct column is all `blend`, which the timeline never applied: its controller sends
`blend 1`, `dirPrimary (0.781, -0.594, 0)` and a secondary colour of (191, 170, 215) (`Cli -t -e`). The probe's host has
no view, so its eye is +X; the factor is 0.5 · 0.796 + 0.5 ≈ 0.898, and red 213 · 0.898 + 191 · 0.102 = 210.76, which is
the host's 0.8265 × 255 (arithmetic). In the viewer the eye is the recorder's, so the mix moves as he turns. No demo of the
three changes its fog controller or sends a `lerptime` ahead of the clock, so the transition and the lerp are exercised by
the synthetic tests only.

**Not ported:** `PreThink`'s `UpdateFogController` (`c_baseplayer.cpp:2062`), which runs only inside a predicted command;
this host's `RunPrediction` latches the origin and runs no command, so the engine's prediction can end a transition up
to the prediction lead earlier than here. `fog_override` and its cvars, `cl_leveloverview`. `farz` reaches the main view's far plane through `DemoHost.FogFarZ` (see "The far plane and the
radial-vis clear, wired"). `VectorNormalize` is `vector.h`'s
inline; whether the shipped client's `GetFogColor` inlines it or calls `mathlib`'s `_VectorNormalize` is not checked.

**A named ceiling: a parented local player's eyes.** `CBasePlayer::EyeAngles` (`baseplayer_shared.cpp:303-319`) returns
`pl.v_angle` only with no move parent; with one it is `MatrixAngles( ConcatTransforms( parent->EntityToWorldTransform(),
AngleMatrix( v_angle ) ) )`. The host knows the local player's `m_pMoveParent` (`ClientEntity.MoveParent`) but holds no
entity's world transform: `CalcAbsolutePosition` is not ported on the host (the timeline's `ScenePropTrack` composes it,
not `ClientEntity`). Until it is, a parented recorder's blend uses his un-rotated `v_angle`, as the anim state already
does (`ClientEntityList.UpdateClientSideAnimations`). Filed as B936.

### Group C, the engine's route for the event streams (2026-12-12)

Read in the decompiler, engine.dll x64 as installed on 2026-12-12. The addresses differ from those cited in the section
headings above (`ReadPacket` `0x1800741e0`, `SkipToTick` `0x180074e10`): in this database, `0x180074e10` is inside the
timedemo summary (`SourceBench.csv`), and the functions below were found again by their strings. The headings' addresses
belong to another build (`docs/memory/an-engine-address-belongs-to-one-build.md`).

- **The skip.** `CDemoPlayer::SkipToTick` is `0x180073b10` (string `DemoPlayer: SkipToTick`). It stores the target at
  `this+0x5bc`, with `0x88000000` set on a forward target after a reload. `CDemoPlayer::ReadPacket` is `0x180072ee0`
  (string `DemoPlayer: SkipToTick done`). It clears the target to -1 once the playback tick reaches it, and a
  `dem_synctick` strips the `0x88000000` bits. `IsSkipping` is vtable slot `+0x48` at `0x180072a90`:
  `m_bPlayingBack (+0x5b0) && m_nSkipToTick (+0x5bc) != -1`. The demo player global is `0x180522e38`.
- **Game events fire whatever the skip.** `CClientState::ProcessGameEvent` (`0x1801f9510`, string
  `CClientState::ProcessGameEvent`) unserializes the event and hands it to the game event manager's client-side fire. It
  has no skip check.
- **User messages dispatch whatever the skip.** `CClientState::ProcessUserMessage` (`0x1801fa010`, in the message handler
  vtable's slot at `0x180381340`, after `ProcessGameEvent`'s at `0x180381338`; `ProcessSounds` is at `0x180381310` and
  `ProcessTempEntities` at `0x180381358`, in `IServerMessageHandler`'s declared order) calls the client DLL's `DispatchUserMessage`. It has no
  skip check.
- **Unreliable temp entities are dropped while skipping.** `CClientState::ProcessTempEntities` (`0x1801f9bc0`): a message
  with zero entries is one reliable event, queued with flag 2. Any other message returns at once when `IsSkipping()`.
  Each event that is queued goes to `CL_QueueEvent`, at a fire time of the message's received time plus its own delay.
- **Sounds are dropped while skipping, except static ones and stops.** `CClientState::ProcessSounds` (`0x1801f98b0`) parses
  each sound into a tick-sorted queue (`0x18008a870`). `CL_DispatchSounds` (`0x18008bb10`) walks the queue in order, then
  empties it. `CL_DispatchSound` (`0x18008b7f0`) first offers the sound to the client DLL (`IVEngineClient` slot `+0x250`).
  It then returns without playing when the channel is not `CHAN_STATIC` (6), `IsSkipping()` is true, and the flags lack
  `SND_STOP` (4). B934's end jump already showed the other half: the static starts are played.

**What follows for our seek.** Our replay plays every frame to the target (D270: a seek draws the playthrough). It is
not a `demo_gototick` skip, so none of these skip gates apply to it, and the host must not take them. The streams that
were dropped would have been dropped only by a skip the viewer never makes.

**What follows for the migration.** Every stream is delivered as it is read, frame by frame. A consumer that today
windows a whole-demo list by tick becomes a receiver that keeps what the engine's receiver keeps. The death notices are
an example: they keep each entry for its display time. That retained state is client state. So it has to travel with the
host's snapshot, or a restore would lose it. Each consumer's own engine receiver is still *to be read* before it moves.

### Group C, the HUD's events and chat messages on the host (2026-12-12)

The first stream moved. `DemoHost.Hear` takes each game event and each chat user message (`SayText`, `SayText2`,
`TextMsg`, the `PlayerPickupWeapon` message, and a `ChatMessage` as `SayText2`) as `Process` reads it, which is where
`ProcessGameEvent` and `ProcessUserMessage` hand them on (above). Each item is kept as the timeline records it. A
user message goes through the same `DemoTimeline.HudMessageOf`, so the two cannot disagree on which messages count. A
game event carries its tick (the read placement, `EntityStateTable.ReadAt`), its fields, the roster as of that read,
and its read ordinal. The roster is the host's own, from the `userinfo` create and updates (`RosterBuilder`), and is
copied once per change, as the timeline does. The read ordinal counts signons and packets, as
`LocalVisionHistory.NoteRead` does.

The host keeps them in `HudHeard` for the default HUD reach (`WindowReach.HudTicks`) and forgets anything older at the
start of each frame. `HudHeard.CoveredAfter` is the last tick forgotten. `HudEventFeed.Advance(timeline, heard, tick)`
delivers from what the landed host heard whenever that covers the frame's window. A window reaching further back, such
as a seek's pre-roll from before the host's first read or a reach the user lengthened in settings, is the timeline's.
The snapshot copy (`StateCopy`) is a deep copy of the host, so what was heard travels with a snapshot and comes back
with a restore.

Tested by `RunFrame_AGameEventAndChatMessages_KeepsEachAsTheTimelineRecordsIt` (host items equal timeline items:
tick, read ordinal, fields, roster, message bodies) and `Advance_WhatTheHostHeard_IsDeliveredWhileItCoversTheWindow`
(the edge of `CoveredAfter`). Each was broken on purpose and went red: the roster create, the signon in the read count,
the message tick and the coverage comparison.

**Not parity yet, and not by design.** The timeline still builds the whole demo's list, and it is still the fallback
for a window past the host's reach. The engine's receivers (`CHudBaseDeathNotice`, `CBaseHudChat`) keep their own
entries for their own display times. Porting those receivers is what would retire both the list and the fallback;
they are not read yet. **Found on the way:** a `userinfo` create appended after the gesture fixture's packets never
reaches the timeline's roster, while the same create at the demo's start does. The cause is not traced; the test
places its create at the start.

### Group E, recorder prediction (2026-12-12)

**The engine's route, read before any code.** Prediction's inputs reach the client as the demo player reads them, one
command at a time; nothing asks the whole recording.

- **`dem_usercmd`** (`CDemoPlayer::ReadPacket`, engine.dll `0x180072ee0` in the program the decompiler holds, case 5;
  `0x1800741e0` above is the same function in the build the earlier sections cite): reads the outgoing sequence and the
  command bytes (`"CDemo::ReadUserCmd"`), hands them to the client's `DecodeUserCmdFromBuffer` (client vtable `+200`),
  and stores the sequence in `0x18053f484`, `cl.lastoutgoingcommand`. The client's `CInput::DecodeUserCmdFromBuffer`
  writes the command into `m_pCommands[ sequence_number % MULTIPLAYER_BACKUP ]` (`in_main.cpp:1313-1319`), a ring of
  `MULTIPLAYER_BACKUP` 90 commands (`c_baseentity.h:109`, allocated `in_main.cpp:1652`). `GetUserCmd` answers a sequence
  only while its slot still holds it, NULL once a newer command has overwritten it (`in_main.cpp:1399-1410`).
- **A packet's acknowledgement**: the same function's default case reads the `democmdinfo_t` and then the two sequence
  numbers (`0x1800be7d0`) and hands them to the net channel (`+0x198`) before the packet's bytes. The second is the last
  command the packet's state includes (measured, `RecordedUserCommandTests`). It reaches `cl.command_ack`
  (`0x18053f490`) through the channel's packet start; that write goes through the client state's `this` and was not
  located (*interpolated* from the reads below). `0x1800881c0` hands `command_ack - last_command_ack` (`0x18053f48c`) to
  prediction as the commands acknowledged, and runs `CL_RunPrediction` first while a demo plays.
- **`CL_RunPrediction`** (`0x180092710`): with sign-on state 6, `m_nDeltaTick >= 0` and the demo not skipping, it calls
  `IPrediction::Update( m_nDeltaTick, m_nDeltaTick > 0, last_command_ack, lastoutgoingcommand + chokedcommands )`
  (`0x18053f48c`, `0x18053f484 + 0x18053f488`). `PerformPrediction` (`prediction.cpp:1570-1650`) then runs
  `incoming_acknowledged + i` from `i = 1` until it passes the outgoing command, `i` reaches `MULTIPLAYER_BACKUP`, or
  `GetUserCmd` answers NULL (`:1611-1628`).

**So the reach is bounded by the engine.** The client holds the last 90 commands by sequence and the last
acknowledgement; prediction runs at most 89 of them, and stops at the first it no longer holds. `RecorderPrediction`
reaches back further in two places, both reconstructing client state the demo does not carry:

- `LastDeployTime` (`m_flLastDeployTime`) walks the commands before the acknowledgement for `CanAirDash`'s 0.7 seconds,
  47 commands at 66.67 ticks, and `ActiveBefore` asks the last packet before each of them. Both fit inside 90 commands
  and 90 packets.
- `StunExpireTime` walks packets back for as long as the stun lasts, which can be seconds. The engine has no such walk:
  `CTFPlayerShared::OnDataChanged` stamps `m_flStunEnd` with `curtime` when `m_iMovementStunParity` changes
  (`tf_player_shared.cpp:1440-1450`). That is player state, group A's, not prediction input; it stays on the timeline's
  packet list until the player's stun state is ported, filed.

**On the host.** `DemoHost.Input`, a `CommandBuffer`: the 90-slot ring by sequence, `lastoutgoingcommand`, and the
last 90 packets' tick and acknowledgement, written as `ReadPacket` hands each command over, each at the tick the timeline
places it (`EntityStateTable.ReadAt`), so the two agree. `RecorderPrediction` reads the landed host's buffer where one is
landed and the timeline's lists otherwise, the timeline the control; the host's own prediction (`ClientEntityList.LocalPrediction`)
always reads its own buffer, as `CL_RunPrediction` reads `cl`. `Pending` now stops where the engine's loop stops: at
the first missing sequence and after 89 commands.

**The review round (2026-12-12), four seats.** Two corrections came out of it, both read from the SDK:

- **`GetUserCmd` compares the DECODED number, not the slot's sequence** (`in_main.cpp:1405`, Fable). The engine decodes
  each command from `nullcmd` (`:1315-1318`), so a command the writer left unnumbered is number 1 (`usercmd.cpp:211`)
  and answers no other sequence. `CommandBuffer.Holds` asks both, and the timeline's list path asks the same.
- **`MotionAt`'s cache was keyed on the tick alone** while its answer now depends on whose inputs it read (all four
  seats). It is keyed on the inputs and their `Version` too.

Rounds three and four moved the host's walk onto the ring itself. `PerformPrediction` asks `GetUserCmd` per slot
(`prediction.cpp:1611-1628`), and `GetUserCmd` answers by slot and decoded number alone (`in_main.cpp:1399-1405`). A
command read as 101 but numbered 11 sits in slot 11 and is run, which the list's `Holds` (sequence and number both)
refused. It is run AS 11, `current_command`, so the landing threshold and `ProcessMovement` see the engine's number.
The walk stops past `lastoutgoingcommand` (`:1617`), which is the sequence read last, not the highest one held. It also
stops at 89 commands (`:1620`). The list and `Holds` remain for the timeline path only.

**Still keyed by the read sequence:** `LastDeployTime` reconstructs the deploy time before the pending commands from the
timeline's command list, sorted by read sequence. It differs from the ring only where a slot was read as another
sequence, the same rare case. That goes with group G's fallback.

Round five compared each statement of the loop and `GetUserCmd` with the host's walk and found one difference. A slot
never written is the zeroed `CUserCmd` the buffer was allocated with (`in_main.cpp:1652`, `Reset` in
`usercmd.h:41-43`). It answers sequence 0, so a packet acknowledging -1 runs command 0 before 1. `CommandBuffer.Get` now
does the same. The timeline's list holds no unwritten slot and still runs only 1 there, which is the same group G
fallback. Whether any real demo acknowledges -1 is not checked.

**Not parity yet:** where no host has landed on the tick asked — the seek scan's earlier ticks above all — prediction
still reads the timeline's whole lists. That fallback goes with group G, which gives a seek its own host at each tick.

### Group C, sounds (2026-12-12)

The demo's own sounds moved next. `DemoHost.Hear` reads the `soundprecache` table's create and updates into its own
`SoundNames`, and each `svc_Sounds` through `DemoTimeline.SoundsOf`, the one function the timeline now builds its sounds
with, so the two cannot disagree on a field. This is where `CClientState::ProcessSounds` (`0x1801f98b0`) queues each sound
(read in the decompiler, above). The tick is the read placement `Hear` already uses. A signon's sounds are held until the
first packet sound is read and are then placed at its tick, which is the timeline's rule for the signon's ambience
(its tick is the server's, not the demo's). They are kept in `HudHeard.Sounds`, under the same forgetting as the HUD's
items. The HUD's reach is at least twelve seconds, against the sound schedule's two-second catch-up.

`SoundPresenter.Update` takes the landed host's `HudHeard`. On a played frame, when the host still holds the span since
the last pass, the frame's demo sounds are the host's in that span, merged with the schedule's client-made sounds by
`ExplosionSounds.Merged`, the merge the schedule was built with. `CL_DispatchSounds` (`0x18008bb10`) hands its queue on
once a frame, in order, and empties it, and the half-open span is what gives each sound to one frame only. On a skip the
schedule is played as before. B550's dispatch of static sounds and stops can reach back past anything the host holds, so
it stays on the timeline's list, and so does a seek's pre-roll deck.

Tested by `RunFrame_SignonAndPacketSounds_KeepsEachAsTheTimelineRecordsIt`: the host's sounds equal the timeline's in tick,
name, channel, stop and signon flag, with the timeline's own list as the control. Also tested by
`Update_SoundsTheHostHeard_StartsEachOnceInOrder`: with no host, the schedule's sound plays (the control). With a host,
its three sounds play in order across frames, a paused frame repeats none, and the schedule's copy is not played beside
them. Each test was broken on purpose and went red. For the first, the signon's placement was dropped. For the second,
the span's lower bound was made inclusive, and then the host was ignored. *Evidence class:* the engine route was read
from the decompiler. The equality and the once-each delivery are differential, on synthetic demos. No corpus demo was
run and nothing was heard.

**Not parity yet.** The skip dispatch and the pre-roll still read the timeline's whole-demo list. The engine's skip has
the mixer's channels to keep a static sound playing, and our seek has no equivalent yet. The client-made sounds
(explosions, impacts, mediguns, decapitations) are still a schedule built from the whole demo. A demo whose signon carries sounds and whose packets carry none never has those sounds
placed by the host. The timeline keeps them at the signon's own tick, because it sees the whole demo and the host cannot
know that no packet sound will come. The engine needs neither rule: `ProcessSounds` queues the signon's sounds as they are
read, and the first frame's `CL_DispatchSounds` hands them on. Both of our rules are the timeline's approximation of that
first frame, and are replaced when the signon is played as a frame (group G). No demo has been seen with no packet sound.

`SoundNames` is copied into each checkpoint, as `_precache` is. The table is a few hundred names, written once at signon
and rarely updated after. It is not measured.

**Review round 2.** A review suspected that the host stamps a first-frame packet's sounds 0 while the timeline stamps the
packet's demo tick. The direction was wrong but the divergence was real. The timeline rewrites every packet's tick to its
read placement (`EntityStateTable.ReadAt`) before reading a message, so it stamps 0. The host asked its own table, which
does not exist until `dem_datatables`, and for a packet read before that fell back to the demo tick. A test with a sound
in a packet at demo tick 100, ahead of the schema, saw the host stamp 100 and the timeline 0. The host now answers as a
fresh table does, 0 or less, and the two agree. Every message the HUD hears takes that tick, not only sounds. A real
demo writes `dem_datatables` before its first packet, so this was seen only on a synthetic one. Whether a sound on the
first frame's tick plays at all is the schedule's reposition rule (B550), the same with or without the host, and is not
changed here. The order `FromHost` returns is then sorted again by `InFrameOrder`, stably, by phase and tick, so only a
tie is decided by `ExplosionSounds.Merged`: the recording's sound first. A signon sound read after the first packet sound is
now inserted after every held sound at or before its tick, where the timeline's stable sort puts it, rather than at the
tail. An update to any string table is handed to `SoundNames` with the table's own name, so another table's update
renames nothing. *Evidence class:* differential, on synthetic demos, with the timeline as the control; each new test was
broken on purpose and went red. Nothing was heard.

**Review round 3, what is still not parity.** The insertion fixes the list's ORDER, not whether that late signon sound is
heard. Its tick is the first packet sound's, which a played frame has usually passed by the time it is read, so no span
reaches it. The engine plays it on the frame it is read (`ProcessSounds` queues, `CL_DispatchSounds` hands on). The
timeline has the same gap. It goes with group G beside the signon with no packet sound. Separately, before
`dem_datatables` the host has no table, so it neither notes a packet (`NotePacket`) nor the clock for it, where the
timeline's table notes both. Only `Hear`'s tick was aligned in round 2. This is latent, because no real demo carries a
packet before its schema, and goes with group G too. The first-frame test now carries a game event beside the sound, and
the host's event tick equals the timeline's, 0.

### Group C, voice: the engine's route and the plan (2026-12-12)

Voice is the last group C stream still on a whole-demo structure. Read in the decompiler, engine.dll x64 as installed
on 2026-12-12 (the build the sounds section above read). The voice functions sit at the same addresses that
findings/31's "Demo voice" section (B549) cites, re-found here by their strings: `ProcessVoiceData: Voice_AssignChannel
failed` is in `0x1801fa0d0`, `Voice - %d incoming samples added` in `0x180056eb0`, and `Voice - mixed %d samples` in
`0x180057dc0`. That section owns the gain, the fade arithmetic, the sound's channel and level, and the ConVar defaults.
This one adds the route and the per-frame order, and does not restate those. *Read from the binary* unless marked.

**The containers.** Five channel records, an array at `0x1804e8e00` with a stride of `0xacc0` bytes. The offsets are
from the record's start:

| offset | what | written by |
|---|---|---|
| `+0x0` | the speaker entity, -1 when free | `Voice_AssignChannel` (`0x180057350`); the free (`0x1800578c0`) |
| `+0x4` | a byte ring: count, read, write, size, then `0xac44` bytes of 16-bit samples at the output rate | `FUN_180016ed0` resets it; `FUN_180016fd0` writes; `FUN_180016ef0` reads |
| `+0xac60` | the resampler's fractional read position, a double, reset to 0.999 (`0x3feff7ced916872b`) | assign; each `Voice_AddIncomingData` |
| `+0xac68` | the last sample, carried for the next packet's interpolation | assign (0); each add |
| `+0xac6a` | the starved flag | cleared by assign and by each add; set by the mixer's read when the ring is empty |
| `+0xac6c` | the pad, seconds, `clamp(voice_buffer_ms, 1, 5000) × 0.001` | assign; counted down by `Voice_Idle` |
| `+0xac70` | the channel's own decoder | made per channel by `Voice_Init` (`0x180058700`); `ResetState` (vtable `+0x28`) on assign |
| `+0xac78` | the channel's `CAutoGain` | reset on assign (`FUN_1800591d0`) |
| `+0xacb0` | the proximity byte | assign |
| `+0xacb4`, `+0xacb8` | the view entity at the start, and the sound's handle | `Voice_Idle` at the start; -1 on the free |

Global, outside the records: the output rate (`0x1804611bc`) and the codec flags that `Voice_Init` sets.

**Per packet, in `CL_ReadPackets` (as each message is read).**

1. `CClientState::ProcessVoiceData` (`0x1801fa0d0`) reads the body into a 4,096-byte stack buffer. The speaker is
   `client + 1`. When the speaker is the local player (`this+0x1b8`, the player slot, plus one), it calls
   `FUN_180058ab0`. That function sets the local "talking" flag and `VoiceStatus(-2, 1)`, and `Voice_Idle` clears both
   0.2 s later. It then applies `cl_voice_filter`.
2. **The one gate, `replay_voice_during_playback`.** The packet is dropped only when the engine is playing back a
   replay (vtable `+0x260` of the engine client, and the replay system's own `+0x40`) and that ConVar is 0. A plain
   demo never takes it. **There is no `IsSkipping` check**, unlike `ProcessSounds` and `ProcessTempEntities` (the
   event-streams section above). So voice is decoded during a `demo_gototick` skip too. Besides that gate, it needs a
   non-empty body and `voice_enable` (`FUN_180057640`).
3. `Voice_GetChannel` (`0x180057a60`) looks for the speaker's channel. If there is none, `Voice_AssignChannel` takes the
   first record whose entity is -1 and that has a decoder (or any free one under Steam voice). If none is free, the
   packet is dropped.
4. `Voice_AddIncomingData` (`0x180056eb0`) runs at once, in the same call. It decodes the packet through the channel's
   decoder, or through Steam's `DecompressVoice` at the output rate. Then it runs `CAutoGain::ProcessSamples`, then
   resamples linearly from the codec rate to the output rate, carrying the fractional position and the last sample
   across packets. Each output sample goes into the ring one at a time. **The decode is per packet, as it arrives; no
   whole-spurt state exists.**

`CClientState::ProcessVoiceInit` (`0x1801fa2b0`) calls `Voice_Deinit` (`0x180057510`) alone for an empty codec name,
and `Voice_Init` otherwise. `Voice_Init` deinits first, then makes all five decoders afresh.

**Per frame, in `_Host_RunFrame_Client` (`0x1801a5860`).** The order is fixed. First `CL_ReadPackets`
(`FUN_18008d1f0`), so every packet of the frame is already added. Then `Voice_Idle` (`0x180058090`), once, with
`host_frametime` (`0x1807551b0`). For each channel in use:

- **not starved:** `pad -= frametime`. On the frame the pad crosses from above zero to zero or below, it starts the
  sound (`VoiceSE_StartChannel`, `0x18005a670`) and reports `VoiceStatus(ent, 1)`.
- **starved:** it frees the channel (`0x1800578c0`). That ends its sound, reports `VoiceStatus(ent, 0)` and sets the
  entity to -1.

Then the mixer (`S_Update`, later in the frame, on the mixer's clock) pulls through `Voice_GetOutputData`
(`0x180057dc0`), the voice sound's data source. It reads what the ring holds, up to what is asked, and fades the tail.
When it reads less than it was asked for, it fills the gap by **copying the last samples it read again, then zeros**
(`FUN_18034f4d0` then `FUN_18034fb70`). When the ring is empty after the read, it sets the starved flag.

**So a channel ends only when the mixer empties its ring and no packet arrives before the next `Voice_Idle`.** The
packet clears the flag. This is a race between the mixer's clock and the packet clock, decided once a frame. It is not
a schedule.

**State per channel, against per frame.** Per packet: the assignment, the decode, the gain, the resample and the ring
write. Per frame: the pad, the start, the free and the local-talking timer. Per mix: the read, the fade and the
starve flag.

**How our voice diverges.**

- `VoicePlan.From` / `Build` (`managed/Tf2DemoSalvage.Audio/VoicePlan.cs:129`, `:191`) lay out the whole demo's channels
  ahead of playback, at 1x. They decide each starve and overflow in demo time from the framing alone. The engine decides
  them per frame against the mixer (above). findings/31's "ours" item 1 lists this choice.
- Its input is the timeline's whole list. `DemoTimeline` records each `svc_VoiceData` at `command.Tick`
  (`managed/Tf2DemoSalvage.Core/Scene/DemoTimeline.cs:4939-4946`), not at the read placement the host's sounds use
  (`EntityStateTable.ReadAt`). Before `dem_datatables`, the two can differ (sounds, review round 2).
- The plan is laid out off the frame once per demo and once per `cl_voice_filter` change
  (`managed/Tf2DemoSalvage.Presentation/ViewerPresenter.Sound.cs:215-236`). A filter change withdraws everything at
  once (`:227`). The engine lets each channel drain and judges only the packets still to come.
- `VoicePresenter.Arrive` / `Resume` (`managed/Tf2DemoSalvage.Presentation/VoicePresenter.cs:379`, `:446`) walk the
  plan's spurts by tick. `Resume` places a jump inside a spurt by the playthrough at normal speed (`PlaysOutBy`). That
  is the timeline's knowledge, not a channel's state.
- Each start renders a whole spurt with a fresh decoder (`VoicePlan.Render`, `VoicePlan.cs:276`; findings/31 items 2 and
  4). The engine keeps one decoder per channel, made at `Voice_Init`, and only `ResetState`s it on assign. For a frame
  codec (CELT, Speex) a fresh decoder and a reset one should agree. *Interpolated, not tested.*
- Not ported: the underrun's copy of the last samples read, the resampler's 0.999 start and its carry across packets
  (the device resamples, item 3), and the local player's talking flag. No skip gate is missing: the engine has none
  for voice.

**The port, smallest first.**

1. **The host hears voice (Core).** `DemoHost.Hear` takes each `VoiceDataMessage { BodyBits: > 0 }` and each
   `VoiceInitMessage` as `Process` reads them. Each is kept as a `SceneVoice` / `SceneVoiceInit` built the way the
   timeline builds them, through one shared function, as `SoundsOf` is shared. The speaker's name comes from the host's
   own roster at that read. The items go into `HudHeard` beside the sounds, under the same forgetting. The host does
   not decode: decoding is native and belongs to Audio, and Core references neither. So the host holds compressed packets
   and the init ordinal, which `StateCopy`'s deep copy already carries. Which tick to stamp is decided first: the read
   placement (as sounds) or `command.Tick` (as the timeline). The first test shows whether any real-shaped demo tells
   them apart. If one does, the timeline moves to the read placement in the same change.
2. **The presenter assigns channels as packets arrive (Audio).** A `VoiceChannels` type replaces `VoicePlan.Build`. It
   holds five records of entity, proximity, pad, started, starved, decoder and gain, plus the init in force. It has two
   calls in the engine's order. `Add(packet)` runs `GetChannel`, then `AssignChannel`, then `AddIncomingData`, given the
   frame's span of host-heard packets. `Idle(frameTime)` counts the pads, starts sounds and frees starved channels. The
   `SoundPresenter.Update` span rule (half-open, each item to one frame) hands each packet on once. `cl_voice_filter`
   is then judged per packet as it is handed on, so a filter change no longer re-plans.
3. **The mixer's side stays on today's sink, behind the channel.** `IAudioSink` has no streaming source. Every start
   hands a whole sample over. So step 2 still renders a run at its start, decoded from the packets it has so far. The
   starve test stays `Starve`'s: what arrived against the mixer clock. It moves from a planned spurt to the channel
   record. A streaming voice source, so that the device pulls `GetOutputData`'s ring with the underrun copy and the
   per-sample fade, is a sink change. It is filed here, not designed.

The decoder and the gain cannot sit in a host snapshot, because they are native state. So a restore cannot rebuild
the engine's channel exactly. This is why seek stays group G's.

**Tests, red first.**

- *Conformance, Audio* (`VoiceConformanceTests`, citations above): a sixth speaker is dropped with no decode. A packet
  after the mixer emptied a channel but before `Idle` re-arms it with no fresh pad, because the flag is cleared and the
  channel is kept. A starved channel with no packet by `Idle` is freed, and its next packet gets a fresh pad, gain and
  `ResetState`. The pad crossing starts the sound exactly once. An init with an empty codec deinits and assigns
  nothing after it.
- *Differential, Core* (synthetic, `SyntheticDemo`): `RunFrame_VoiceDataAndInit_KeepsEachAsTheTimelineRecordsIt`.
  The host's voice equals the timeline's in tick, client, proximity, body, init ordinal and speaker. The timeline's own
  list is the control, as in the sounds test. One case puts a packet before `dem_datatables`, for the tick question.
- *Presenter* (`VoicePresenterConformanceTests`): `Update_VoiceTheHostHeard_AssignsAsItArrives`. With no host, the
  plan plays (the control). With a host, each packet is assigned on the frame it is read, a paused frame adds none, and
  the plan's copy is not played beside it.
- Output level: `CorpusVoicePlaybackTests` on `z1800.dem` keeps its assertion. The set of (entity, channel, start tick)
  started must not change at 1x, where the plan and the engine agree by construction.

**Deferred to group G (seek).** The engine voices a `demo_gototick` skip, because `ProcessVoiceData` has no skip check.
Our seek is a replay (D270), so it would voice every packet it plays through, unless the replay is silent, as it is for
sounds. Today, `Resume` places a jump inside a spurt by the playthrough (D270, above Valve). The host can keep that
rule only by holding the packets of every channel that is live at the snapshot. The native decoder and gain have to be
rebuilt from those packets on restore. Both wait for the snapshot design. Until then, the plan stays the fallback for
any frame the host's span does not cover, as the timeline is for sounds.

*Evidence classes.* The containers, the per-packet steps, the per-frame order and the absent skip gate were read from
the binary. The equivalence of a fresh decoder and a reset one is interpolated. Nothing was heard, and no test was run.

## Not read here

- The message handler's `PacketStart`/`PacketEnd` bodies and where `FRAME_NET_UPDATE_START`/`_END` are called around a
  packet. The client half's order is quoted from `cdll_client_int.cpp:2270`; the engine's call sites are not yet read.
- The player's own state beyond the fields named above. (How `demo_timescale` scales the frame time in
  `Host_FilterTime` was read in round 5 of the review; see the guard bullet.)

## Group D, precache: the engine's route and the plan (2026-12-12)

Group D moves the load-time precache off a whole-timeline scan and onto the precache string tables, read as their
entries arrive. The engine half was read in the decompiler, from TF2's x64 engine.dll as installed on 2026-12-12 (the
build the sounds and voice sections read). The client half is the published SDK. Everything below is *read from the
binary* unless marked otherwise.

**The owner's decision (D286).** A precache entry that arrives mid-match loads in the frame that reads it, so the viewer
hitches there as TF2 does. Signon entries still load before the first frame. The owner picked "Match TF2, hitch" over a
whole-demo look-ahead.

**Installing the callbacks.** `CBaseClientState::ProcessCreateStringTable` (`0x1800694d0`) works in three steps:

1. It creates the table (container vtable `+0x30`, `CreateStringTable` at `0x1801e6660`).
2. It calls the client state's vtable `+0xa0` with the table's name.
3. Only then does it parse the entries (`ParseUpdate`, `0x1801e7b60`).

So a callback sees every entry the create carries. The `+0xa0` call is *interpolated* to be the hook at `0x1800a3480`.
That hook first tries the engine's `CClientState::InstallStringTableCallback` (`0x1800a3270`). When that returns false,
it hands the name to the client DLL's `InstallStringTableCallback` (vtable `+0x110`, `cdll_client_int.cpp:1889-1944`).
The engine's install compares names case-insensitively and installs one callback per table through
`SetStringChangedCallback` (`0x1801e8dc0`):

| table | callback | guard | calls |
|---|---|---|---|
| `modelprecache` | `0x18008ec30` | index **> 1** | `SetModel` `0x1800a3d10` |
| `soundprecache` | `0x18008ec50` | index **>= 1** | `SetSound` `0x1800a4290` |
| `genericprecache` | `0x18008ec10` | index >= 1 | `SetGeneric` `0x1800a3c90` |
| `decalprecache` | `0x18008ebc0` | the table only | `SetDecal` `0x1800a3bf0` |
| `DynamicModels` | `0x18008ebe0` | none | forwarded to vtable `+0x1d0` of the object at `0x18047beb0`, *to be read* |

The client DLL installs its own:

- `Materials` → `OnMaterialStringTableChanged` (`:1843-1848`), which calls `PrecacheMaterial` and then
  `RequestCacheUsedMaterials`.
- `ParticleEffectNames` → `OnParticleSystemStringTableChanged` (`:1854-1859`).
- `Scenes` → an empty callback (`:1881-1883`).

**Firing is synchronous, inside the message read.** `DataChanged` (`0x1801e6810`) is called the moment an entry is read:

- `AddString` (`0x1801e61a0`) calls it for a new string, or for an existing one whose user data changed.
- `SetStringUserData` (`0x1801e8dd0`) calls it when the data changed.
- `ParseUpdate` sends each entry to one of those two.
- `dem_stringtables` takes the same route through `ReadStringTables` (`0x1801e86a0`), which calls `AddString` once per
  entry.

There is no queue between reading an entry and acting on it.

**What each callback does with one entry.**

- `SetModel` reads the entry's user data. Flag `2` (`RES_PRELOAD`) loads the model now, through
  `GetModelForName(name, FMODELLOADER_CLIENT)`. Otherwise the slot is stored empty.
- `GetModel` (`0x1800a2da0`) loads an entry that was not preloaded, lazily and synchronously, on the first call that asks
  for it. It logs "client model cache miss" when `host_showcachemiss` is set. Flag `1` (`RES_FATALIFMISSING`) disconnects
  on a failed load.
- `SetSound` follows the same preload rule through `S_PrecacheSound`. `GetSound` (`0x1800a2ef0`) loads a sound on its
  first ask when it was not preloaded.
- `SetGeneric` stores the name. `SetDecal` stores the name and calls `0x1800bdbb0`.

**Which entries carry preload.** Read from source: the server's `CBaseEntity::PrecacheModel` defaults `bPreload = true`
(`baseentity.h:1947`), and `PrecacheSound` always passes `true` (`SoundEmitterSystem.cpp:1507`). A late precache is
allowed (`baseentity.cpp:5430-5434`). How many entries in a real demo carry flag 2, and how many arrive after signon, is
*not measured*. That is the first probe, with a control: the world entry and a `*N` brush entry must be present.

**The client's own level-init precache is not table-driven.** `W_Precache` reads every weapon script in
`scripts/weapon_manifest.txt` at level load (`c_world.cpp:147-149`, `weapon_parse.cpp:163-189`).

**Ours.** `DemoHost` already holds the model names (`_precache`) and `SoundNames`, and `StringTableEntry.UserData`
carries the preload flag. Nothing loads from either. The consumers below scan the whole timeline instead:

| consumer | file:line | the engine's route |
|---|---|---|
| models loaded | `DemoModels.Needed`, `DemoModels.cs:348-442`, at `LoadedMap.cs:404` | `modelprecache` ∪ `DynamicModels`: preloaded on arrival, else on first `GetModel` |
| models packed | `DemoModels.ToPack` `:467-530`, `Precache` `:276-326`, at `ViewerPresenter.cs:694` | the same entries |
| worn and skinned | `DemoModels.Worn` `:630-670` | the same entries, decided when the model loads |
| sprites | `DemoModels.Sprites` `:547-618` | `modelprecache` entries; rope, head label and sun materials are client precaches, *to be read* |
| sounds | `DemoSounds.Precache`, `DemoTimeline.SoundsToPrecache` | `soundprecache` through `SetSound` / `GetSound`; surface, script and soundscape sounds stay client level-init |
| appearance | `DemoAppearance.Ensure` `:62-190` | the whole weapon manifest at level init; scenes on arrival, *to be read*; face lengths from `S_PrecacheSound` |
| particle systems | `LoadedMap.ParticleSystemsUsed` `:173-187` | `ParticleEffectNames` on arrival, plus the client's level-init calls |
| decal materials | `LoadedMap.cs:318-362` | `decalprecache` → `SetDecal` on arrival |
| shot traces | `LoadedMap.cs:272-370` | traced when fired (`TE_FireBullets`): a group C stream |
| war paint | `LoadedMap.cs:452` | composited when the item is created, *to be read* |

`DemoModels.cs:271-274` records a choice of the timeline over `modelprecache` because the timeline is narrower. That is a
departure from the engine. Parity is the table, which loads more models and draws the same picture.

**The port.**

1. **The host holds** each precache table's entries and flags (`_precache`, `SoundNames`, plus `ParticleEffectNames` and
   `decalprecache`), copied into each checkpoint.
2. **The host records arrivals** — (table, index, name, preload flag, read tick) — for each entry that `AddString` or
   `SetStringUserData` would have fired on, with the engine's index guards. The presentation receives them over the same
   half-open span the sounds use (`Hear`): each arrival goes to exactly one frame, and a paused frame takes none.
3. **The viewer**, on each arrival, loads it in that frame when it is preloaded (decode, pack, add materials, sounds and
   particle systems), and otherwise marks the slot known. Signon arrivals all come before the first drawn frame.
4. **A model asked for before it is loaded** loads synchronously on the ask, as `GetModel` does, and logs a cache miss.
   This needs an incremental add of materials and textures, because `LoadedMap.cs:396-399` builds the table once. That
   is the main work.
5. **Weapon scripts** are read for the whole manifest at level init.

**Tests to write red first.**

- **Conformance**, `Core.Tests`, on `SyntheticDemo`:
  - `Hear_ModelPrecacheCreate_OffersEveryEntryAboveTheWorld`
  - `Hear_SoundPrecacheCreate_OffersFromIndexOne`
  - `Hear_LatePrecacheUpdate_ArrivesInTheFrameThatReadsIt`
  - `Hear_UserDataChangedOnAnExistingEntry_ArrivesAgain`, with a control: unchanged data does not arrive again
  - `Hear_DemStringTables_OffersItsEntries`
  - `Restore_Checkpoint_KeepsTheTablesAndRepeatsNoArrival`
- **Presentation**:
  - `Update_PreloadedArrival_LoadsTheModelInThatFrame`
  - `Model_AskedBeforeLoaded_LoadsOnTheAskAndLogsAMiss`
  - `Appearance_AtLevelInit_ReadsEveryManifestScript`
- **Output level**: on `z1800`, every model the frame draws is in the tables or the client's level-init set. The
  difference is recorded as a measurement, not asserted.

**Deferred to group G.**

- A seek's pre-roll.
- A seek landing past a late precache.
- The shot traces' tracer counter as host state.
- The B814 reload after a lost world.

`0x1801e6880` and the `DynamicModels` forward are still *to be read*.

### Group D, measured: no precache arrives mid-match in the sample (2026-12-12)

`precache-arrivals` (`tools/Tf2DemoSalvage.Probe/Probes/PrecacheArrivalsProbe.cs`) walks a demo with the production
`NetMessageReader`. For each precache table it counts the arrivals the engine's `DataChanged` fires on: a new index, or an
existing one whose user data changed. It splits signon commands from game packets, and counts flag 2 (`RES_PRELOAD`).

**The control.** `modelprecache[1]` named the level's `.bsp`, and a `*N` brush entry was present in every demo.
`userinfo` changed in game packets in 8 of the 13 demos, for example 41 times on `z1800` between ticks 19322 and 52621.
So the probe does see mid-match table updates. The 5 without a `userinfo` change are ones nobody joined or left during.

**The sample.** 13 demos: `z1800` (koth, 2013), the live-build granary SourceTV specimen, and 11 from lcor. The lcor
demos are 2011–2012 pubs on `cp_granary` and `cp_quay`, a 2010s POV on `cp_process`, demos.tf competitive matches on
`cp_snakewater`, `cp_gullywash`, `pass_coastal` and `koth_harvest_event`, and three `pl_pier` recordings.

**Measured.**

| table | signon entries (z1800) | with preload | mid-match arrivals, all 13 demos |
|---|---|---|---|
| `modelprecache` | 893 | 892; only `[0] ""` lacks it | 0 |
| `soundprecache` | 6,803 | 6,802; only `[0] ""` lacks it | 0 |
| `DynamicModels` | 123 | 0: the cosmetics, none flagged | 0 |
| `ParticleEffectNames` | 3,095 | 0 (no preload rule) | 0 |
| `decalprecache` | 133 | 0 (no preload rule) | 0 |
| `genericprecache`, `Materials` | 1, 7 | 0 | 0 |

The other demos show the same shape, with 615 to 1,158 models and 3,762 to 6,803 sounds.

**What it changes.**

- **D286's hitch has no case in this sample.** Every model and sound a demo names arrives at signon, and every one except
  the empty index 0 carries `RES_PRELOAD`. So the engine loads all of them in `SetModel` / `SetSound` before the first
  frame. The late path stays in the port, because the engine has it, but nothing in the sample exercises it.
  *Measured on 13 demos*, not a census.
- **Lazy `GetModel` has no case in the sample either**, except index 0, which is never drawn.
- **The open question is `DynamicModels`.** It holds the worn items and carries no preload flag. When TF2 loads those
  models is decided by the forward at vtable `+0x1d0` (`0x18008ebe0`), which is still *to be read*. Its answer — at
  arrival, on first use, or on a loader thread — sets whether the cosmetics follow the same signon rule. It is the next
  engine read before any group D code.

### Group D, the worn items: TF2 loads them asynchronously, one at a time (2026-12-12, read)

The `DynamicModels` forward (`0x18008ebe0`) tail-calls vtable `+0x1d0` on the object at `0x18047beb0`. That slot is
`IVModelInfo::OnDynamicModelsStringTableChange( int nStringIndex, const char *pString, const void *pData )`
(`ivmodelinfo.h:211`). Below it, `FUN_1800fb770` finds the model's dynamic record and sets or clears one flag from the
entry's data. It prints *"dynamic model [%s] loaded on client but not server! is this bad? unknown..."*. So **the
table says whether the SERVER has the model loaded. It does not start a client load.** *Read from the binary.* That
`param_3` is the user data's first byte is *interpolated* from the call shape.

**What starts a client load is an entity referencing the model.** `C_BaseAnimating::OnNewModel`
(`c_baseanimating.cpp:1045-1067`):

```cpp
	m_AutoRefModelIndex = nNewIndex;
	if ( IsDynamicModelIndex( nNewIndex ) && modelinfo->IsDynamicModelLoading( nNewIndex ) )
	{
		m_bDynamicModelPending = true;
		modelinfo->RegisterModelLoadCallback( nNewIndex, this );
	}

	if ( IsDynamicModelLoading() )
	{
		// Called while dynamic model still loading -> new model, clear deferred state
		m_bResetSequenceInfoOnLoad = false;
		return NULL;
	}
```

While the model is pending, the entity draws nothing: `ShouldDraw` returns `!IsDynamicModelLoading() &&
BaseClass::ShouldDraw()` (`:3158`). The bodygroup queries answer defaults (`:5646-5671`). *Read from source.* A dynamic
model index is negative (`IsDynamicModelIndex`, `ivmodelinfo.h:98`). That matches what the project already found
(`docs/memory/negative-model-indices-are-dynamic.md`).

**The load is asynchronous and serial.** `modelloader->UpdateDynamicModels` (vtable `+0xd0` on `0x180471748`, called
once a frame from `FUN_1801a4570` under that label) is `FUN_1800ff260`. That function first runs the load step
`FUN_180105910`, then the unload pass. The load step works like this:

1. It does nothing while `mod_dynamicloadpause` is set. It also does nothing until `mod_dynamicloadthrottle` seconds
   have passed since the last completion; the throttle's default is `"0"` (string at `0x18035de18`).
2. If a load is in flight (`+0x348`), it asks the loader (`DAT_1807a8ca0` vtable `+0x68`) whether it has finished.
   When it has, it pops the queue head (`+0x328`), finishes the model (`FUN_1800ff630`), and fires the waiting callbacks
   (`FUN_1800fe960`). Each waiting entity then leaves `m_bDynamicModelPending` and draws. If the load is still running,
   it returns.
3. Otherwise, when the queue is not empty and the loader is idle (`+0xa0`), it starts the head's load
   (`DAT_1807a8ca0` vtable `+0x58`, with the name stripped of its leading `models/`) and marks the record in flight.

**Where a model joins the queue** is `AddRefDynamicModel`, not the registration. `IVModelInfo`'s vtable is at
`0x1803af8b8` (the object at `0x18047bf30`). Slot `+0x1a0` is `RegisterDynamicModel` (`0x1801c9c10`). It handles
only client-side names and calls the model loader's `GetDynamicModel` (`+0xe8`, `0x1800faf30`), which finds or makes
the record and loads nothing. Slot `+0x1b0` is `AddRefDynamicModel` (`0x1801ca720`). It forwards to the loader's
`+0xf8` (`0x1800fb080`), which counts the reference. Then, when the record is neither loaded nor queued (flags
`& 5`), it inserts the model into the queue at `+0x328`. It appends, except that a client-side reference goes to
position 1, just behind the load in flight. After that it marks the record queued and, **if no load is in flight,
runs the load step at once.** So the first worn item starts loading in the frame that references it. It still
cannot finish in that frame, because the step returns after starting a load. Slot `+0x1c0`,
`RegisterModelLoadCallback`, forwards to the loader's `+0x108` (`0x1800fb270`). That function calls back at once
when the model is loaded, and otherwise stores the callback. *Read from the binary;* the slot names come from
`ivmodelinfo.h:192-202` by order, which is *interpolated* (no RTTI was read).

The model loader has no synchronous mode. Its only `mod_dynamic*` cvars are `mod_dynamicmodeldebug`,
`mod_dynamicunloadtime`, `mod_dynamicunloadtex`, `mod_dynamicloadpause`, `mod_dynamicloadthrottle` and
`mod_dynamicloadspew` (strings at `0x1803914e0`..`0x180391790`). The load step has exactly two callers: the per-frame
update and `AddRef`. *Read from the binary.*

So at most one worn item's model is loading at any time. Each one takes at least the frame that starts it and the frame
that finds it finished, and possibly many more. The unload pass frees a model nobody references after
`mod_dynamicunloadtime` seconds, clamped to 1–600.

**What this means for us — not yet decided.** In TF2, a worn item whose model is not already loaded appears some
frames after its wearer, one model at a time. The viewer loads every worn item before the first frame (the
`DemoModels.Worn` scan), so it never shows that pop-in. That is a difference the owner can SEE, which is the condition
for asking (D89's standing note). It is also not yet established what TF2 does in a demo:

- Whether the loader at `DAT_1807a8ca0` is the queued loader running on another thread, or one that finishes within
  `+0x58` when demo playback or a loading screen forces it. Its class is *to be read*.
- Whether signon-time references, while the loading plaque is up, are finished before the first frame.
- How long a typical load takes.

These are three reads plus one TF2 measurement (record a demo, count the frames a new wearer's items take), before
anything is ported or asked.

**Measured in live TF2, 2026-12-12** (`mod_dynamicloadspew 1`, `mod_dynamicmodeldebug 1`, `developer 1`; demos
`auto-20260817-1720-cp_process_f12.dem` and `tf2-2026-pub-pov-clean.dem`). The demo path takes the same route. Each
worn item prints `registered` when its name first arrives, and `addref` when a wearer references it. There is no
synchronous load at signon: on the 2026 public demo, items register and are referenced in bursts as each player
`connected` line arrives, well after the level has loaded. Partway through that demo, the `mod_dynamicmodeldebug`
listing held 72 client-side names. When a model's last reference goes, it prints `release`, and the unload pass
prints `unload` later. No line prints a load's completion or its duration: `"Load of %s took %.3f msec"`
(`0x1803923d8`) did not print under `developer 1`. So the number of frames before a hat appears is **not measured**.
The read gives the floor: two frames per model, one model at a time. The 2020 STV demo (`etf2l-12030`) did not play
at all (`CL_ParseClassInfo_EndClasses: CreateDecoders failed`). *Measured on live TF2.*

**Decided (owner, D287):** the viewer keeps loading every worn item before the first frame, above Valve. Only that
timing differs; how each model is loaded and drawn stays the engine's.

### Group D, measured: what the tables name against what the viewer loads (2026-12-12)

Probe `precache-vs-needed`, on `z1800.dem`. It compares `DemoModels.Needed`, the timeline walk the viewer loads today,
with the `modelprecache` and `DynamicModels` arrivals, read through the production `PrecacheArrivals` with slashes
normalised. The control passed: both sets name a class model.

| set | models |
|---|---|
| `Needed` | 809 |
| the tables | 1013 |
| both | 409 |
| `Needed` only | 400: 271 `models/workshop`, 88 `models/player` (items), 22 `models/workshop_partner`, 19 `models/weapons` (festivizers) |
| tables only | 604: weapons 103, player gibs 106, workshop cases and taunts 159, bots 23, buildables 14, brush models 39, HUD and effect materials 60 |

**Correction to the plan, and to D287's design.** Most worn items are in NEITHER table. The client resolves an item's
model from the item schema and registers it itself: `RegisterDynamicModel( name, bClientSide )` (`ivmodelinfo.h:192`)
with `bClientSide` true, which is the slot-`+0x1a0` path read above. So the tables cannot be the whole worn set, and a
look-ahead over `DynamicModels` alone would miss up to 381 on z1800 (the three item families above; how many of the 88 `models/player` are items is read
from the sample names, not counted). The look-ahead D287 needs is over the client's
own registrations: every item definition the recording's entities carry, resolved as the client resolves it. That is a
walk over entity data, not over a string table. The background walk (D284) already reads every entity, so it is the
place to collect them. The 604 tables-only models are what the engine preloads at signon (`RES_PRELOAD`), and parity
loads them too. *Measured on the corpus.*

The same on a 2026 match, `demostf-cp_process_f12-2026-08-08-2207.dem`: `Needed` 469, the tables 1250, both 245. Of
the 224 in `Needed` only, 163 are `models/workshop`, 35 `models/player` items, 24 `models/workshop_partner` and 2
festivizers. Of the 1005 in the tables only, 308 are workshop cases and taunts, 200 brush models, 155 weapons and 113
player gibs. The control passed. The pattern holds across 2012 and 2026: worn items come from the client, and the
server preloads far more than the timeline walk loads.

### Group D, the plan after the measurements (2026-12-12)

Steps 1 and 2 of the port landed (`6249d7554`): `PrecacheArrivals` and `HudHeard.Precaches`. What remains replaces
`DemoModels.Needed`, `Worn`, `Sprites` and `ToPack` as the source of what loads. Three sources, each the engine's:

1. **The tables, as they arrive.** A `RES_PRELOAD` model or sound loads in the frame that reads it (D286). Signon
   arrivals all come before the first drawn frame, so the level load takes them. Without the flag, the slot is known
   and loads on the first ask (`GetModel`, `0x1800a2da0`), which logs a cache miss.
2. **The client's own level-init precaches**, which no table names: each class model's gibs (`PrecacheGibsForModel`,
   already `DemoModels.GibsOf`), the weapon manifest (`W_Precache`), the HUD's, rope, head-label and sun materials.
   Each needs its client call site cited before it is kept; `DemoModels.Needed` holds them today mixed with the
   timeline walk.
3. **The client's dynamic registrations, held from level load (D287).** Every item definition the recording's
   entities carry, resolved through the schema as `C_EconEntity` resolves it, then registered and held. The source is
   a pass over entity data, and it must read no timeline. **Probably not a full host walk:** D217's measurements
   put a whole-demo walk on f12 at 174 to 326 s (DECISIONS.md D217, "walk 174 s"; the table's "walk 326 s"),
   which the level load cannot wait for. The same entry reports "decode 266 ms", but what that run decoded is not
   stated there, so a decode-only pass's cost is *not established*. The first step is to measure one: the
   production entity decoder over every packet, with no host frames. If it is cheap, the look-ahead is that pass,
   collecting each entity's `(class name, m_iItemDefinitionIndex)` and each player's held
   weapon. Every per-class and per-team model is then resolved from those pairs as `WeaponModels.AllWornIn`,
   `AllAttachmentsIn` and `AllIn` already resolve them from timeline tracks.

   **Measured (2026-12-12, the `item-pass` probe, Release, second run of two so not the first-call JIT):**

   | demo | decode-only pass | pairs | timeline build | pairs | timeline pairs the pass missed |
   |---|---|---|---|---|---|
   | z1800 | 1,638 ms | 311 | 55,560 ms | 311 | 0 |
   | `demostf-cp_process_f12-2026-08-08-2207` | 3,203 ms | 104 | 126,158 ms | 104 | 0 |

   The pass finds every `(class, item)` pair the timeline finds, on both, at about one fortieth of the cost. The
   control was proven before it was believed: the probe's first run collected 0 pairs against the timeline's 311,
   because the pass never gave its table the server class names (`EntityStateTable.SetClassName`, which
   `DemoHost.ReadDataTables` does), so every entity had no class. A pass that passed that run would have been
   wrong. Three seconds on f12 is above any frame but inside a level load, so the look-ahead is this pass, run beside
   the map load rather than in front of it.

   **Landed (2026-12-12):** the pass is `ItemLookAhead.Collect` in Core (`3ce70f8d6`, the probe now calls it), and
   `WeaponModels.AllWornIn` and `AllAttachmentsIn` take its pairs (`c883fe818`), the timeline overloads projecting their
   tracks into the same pairs so the two routes share one walk. The worn walk now skips repeats by `(class, item)`: the
   look-ahead's set has no order, and an item on two classes can name two stock models. **Then read by production**
   (the D287 consumer, on `fix/d283-group-d`): `DecodedDemo.Read` runs the pass over the bytes the timeline build already read, timed in the demo log
   as "collecting the items worn", and carries the result as `DecodedDemo.Items`; `DemoModels.Needed`, `ToPack`, `Worn`
   and `Precache`, `LoadedMap.Read` and `LevelSystems.Load` take the pairs, and the viewer hands them through on every
   load path, the reload after a lost world included. The worn and attachment walks read the pairs alone; everything
   else in those lists still reads the timeline, which the other groups remove. The timeline overloads of
   `AllWornIn` and `AllAttachmentsIn` had no production caller left and were deleted (D180); `WeaponModels.ItemsOf` is
   public for a fixture with a timeline and no bytes, and for the control below.

   **Measured (2026-12-12, the `precache-vs-needed` probe, which now builds the load lists both ways):**

   | demo | pairs | timeline pairs | item models | `Needed` from pairs / timeline | `Worn` from pairs / timeline | differences |
   |---|---|---|---|---|---|---|
   | z1800 | 311 | 311 | 638 | 809 / 809 | 660 / 660 | 0 |
   | `demostf-cp_process_f12-2026-08-08-2207` | 104 | 104 | 322 | 469 / 469 | 328 / 328 | 0 |

   The lists are identical, set for set, on both. The control is the item-model count: an equality over lists that
   held no worn or attachment model would say nothing, and the probe fails if that count is zero. A synthetic
   control proves the pairs are what is read: `NeededToPackAndWorn_APairOnATimelineWithNoItemTrack_HoldTheItemsModel`
   puts one pair on a timeline with no item track. It failed while the lists still read the timeline, and it failed
   again under a sabotage that handed `Worn` no pairs.

The incremental add that a late `RES_PRELOAD` arrival needs (materials and textures joining a built table, since
`LoadedMap.cs:396-399` builds once) is the largest piece. With 0 late arrivals measured in 13 demos it is exercised
only by synthetic fixtures, which is where its tests live.

**Cost.** Parity loads the server's preloads: 1013 models on z1800 and 1250 on the 2026 match, against 809 and 469
today. Load time and memory both rise. That is parity (D89), not a choice, but both are measured before and after.

*Evidence classes:* the engine route, guards, flags and synchronous firing were read from the binary. The preload
defaults and the client callbacks were read from published source. The meaning of a flag bit, the logger, the decal hook
and the `+0xa0` dispatch are interpolated where marked. Nothing has been measured on the corpus yet.

### Group D, the client's model precaches load nothing the tables do not name (2026-12-12, read)

The last two reads the port waited on.

**`0x1801e6880` is the table's `DeleteAllStrings`.** It frees the string dictionary at `+0x50` and makes a new one
(`0x50` bytes, vtable `0x1803b3f88`, or a `0x30`-byte one with vtable `0x1803b3f38` when flag `0x10` of `+0x28` is set).
When the table has a second dictionary at `+0x58`, it remakes that one too and adds `___clientsideitemsplaceholder0___`
and `___clientsideitemsplaceholder1___` to it. `PrecacheArrivals` already starts a create from an empty table; the two
placeholders live in the client-side dictionary, which fires no model callback. *Read from the binary.*

**A client `PrecacheModel` is a lookup.** `C_BaseEntity::PrecacheModel` is `return modelinfo->GetModelIndex( name );`
(`c_baseentity.cpp:4730-4733`), and `W_Precache` only asks for indices too (`c_world.cpp:147-159`). The engine's
`GetModelIndex` is slot 2 of `IVModelInfo` (`0x1801ca310`, from the vtable at `0x1803af8b8`; `ivmodelinfo.h:111`).
It returns -1 for a null name. Otherwise it tries the networked tables (vtable `+0x1e0`). On a miss it looks the name up
in the `DynamicModels` table (`+0x1d8`, then the table's `+0x60` find), retrying without `models/` when the name starts
with it. A hit there returns the dynamic index `(-1 - i) * 2`. Anything else goes to `+0x198`, slot 51, which is
`GetModelClientSideIndex` by declaration order (`ivmodelinfo.h:189`; the slot name is *interpolated*, as for `+0x1a0`).
No branch loads a model. *Read from the binary and from source.*

**So the client's level-init precache adds no model.** What a client precache names must already be in a table, or it
draws nothing. The models the client loads outside the tables come by other routes:

- the worn items, through `RegisterDynamicModel( name, true )` and the dynamic loader (above; D287 preloads them);
- models a panel or a client-only entity loads on demand through `FindOrLoadModel` (`ivmodelinfo.h:214`), for example
  the HUD's model panels (`basemodelpanel.cpp:407`, `mdlpanel.cpp:185`).

**What the port does to the owner's load, beyond D286's hitch.** The tables preload every entry they carry at signon,
so parity loads them all behind the loading screen: 1013 models on z1800 against 809 today, and 1250 on the 2026 f12
match against 469 (the `precache-vs-needed` sections above). That makes the level load longer, and it uses more memory,
on every demo that opens. The panel models stay preloaded either way: no table names them, so the port does not touch
them.

**Decided: table parity.** The owner had already said it, in D286's follow-up: *"shouldnt tf2 prechache, all be during
load too? its literally called a PREchache"*. D89 and D129 stand: performance never buys a departure. The longer load
and the extra memory are the engine's own cost. They are measured and recorded below, not traded away.

**Which engine build these addresses belong to.** Every engine.dll address in the group D sections (`0x1800a3d10`,
`0x1800a2da0`, `0x1801e6880`, `0x1801ca310`, the vtable `0x1803af8b8`, and the rest) is from the build before TF2's
2026-12-12 update (PatchVersion 11336148, which rewrote engine.dll). They are not valid against the current install.
A new read names its build.

### Group D, the precache tables are the level's model list (2026-12-12, landed)

`DemoTimeline.Precached` holds every `modelprecache` and `DynamicModels` entry the table callbacks fire on, read through
`PrecacheArrivals` inside the timeline build. `DemoModels.Needed` is now built from it: the tables' studio models, D287's
item models, the HUD panels' models, and the break pieces the client lists itself (a custom model's and the ghosts',
`InitPlayerGibs`, `c_tf_player.cpp:7362`). `DemoModels.Sprites` takes the tables' `.vmt` and `.spr` entries; a rope's
`_back` material and the two head labels stay walks, because the client precaches those itself. The timeline walk is gone,
with no fallback: props, viewmodels, held weapons, the class roster, the arrows and dispenser list, custom models, ghosts,
halos and suns. `ToPack` is gone too. `Precache` packs `Needed`, so B195's two lists are one.

**Nothing the old list held is lost.** On both demos the earlier measurement found that every model only the old list
held was an item family (400 on z1800, 224 on f12), and the pairs keep those. On z1800 after the change, `precache-vs-needed`
reports 400 in `Needed` only (the same item families) and 111 in the tables only: 39 brush entries and 72 materials,
which are the sprites list's. No table studio model is missing from `Needed`. The pairs control holds: 1303 from pairs
and from the timeline's tracks, 0 differences. *Measured on the corpus.*

**The cost, probe `level-load`** (the production path: `LoadedMap.Read`, `LevelSystems.Bind`, `DemoModels.Precache`;
CPU side only, no GPU upload; the heap after full collections with the map alive):

| demo | listed models | sprites | entity models loaded | packed | vertices | load | managed heap |
|---|---|---|---|---|---|---|---|
| z1800, before | 809 | 7 | 918 | 924 | 6,414,249 | 34.0 s | 3271 MB |
| z1800, after | 1303 | 74 | 1412 | 1392 | 11,177,430 | 39.2 s | 5009 MB |
| f12, before | 469 | 5 | 749 | 757 | 3,883,269 | 31.9 s | 2901 MB |
| f12, after | 1204 | 73 | 1484 | 1342 | 11,464,890 | 32.0 s | 5602 MB |

One run each, so the load times are single samples. The memory is the larger cost: 1.7 GB more on z1800 and 2.7 GB more
on f12.

**Above the engine in timing only, and still open.** These load at level load here, and later in the engine:

- an entry that arrives mid-match (none in the thirteen demos measured). The engine loads it in the frame that reads it
  (D286).
- an entry without `RES_PRELOAD` (only index 0 measured). The engine loads it on the first `GetModel`, and logs a cache
  miss. *Wrong once the list became the preload (below, "the level's list is the engine's preload"): such an entry is
  then on no list and never loads here, a miss rather than an early load (review r1). No demo measured has one past the
  guard, so nothing drawn changes, but the gap is the loader port's.*
- a `DynamicModels` entry. The engine loads it when an entity names it. *Closed below: taken off the list.*
- a rope's `_back` material and the head labels. The client precaches each when the entity is made. *Closed below:
  that is signon, so level load is the engine's moment.*

The engine loads every one of these too; none is loaded that the engine would not. They stay at level load because
`MapAssets` has no load after the first one. Its material table is about twenty-five parallel lists, and the textures
upload once. Loading in the frame, and a lazy `GetModel` with its cache-miss line, need a material table that grows and
an upload that adds textures. That is its own piece of work and is not built.

### Group D, what the engine loads later, counted (2026-12-12, measured)

Asked before building the later load: how much of the list above does the engine load on first use rather than at
level load, and how much memory would loading only the rest save? Probes `precache-arrivals` and `precache-vs-needed`.

| demo | `modelprecache` at signon | with `RES_PRELOAD` | mid-match | `DynamicModels` (none preload) |
|---|---|---|---|---|
| z1800 | 893 | 892 (only `[0] ""` without) | 0 | 123 |
| f12 | 1214 | 1213 (only `[0] ""` without) | 0 | 41 |

**So the extra memory is the engine's own preload, not the later loads.** Every `modelprecache` entry past the guard
carries `RES_PRELOAD`, and none arrives mid-match. The only entries the engine loads on first use are the
`DynamicModels` ones. On z1800, 98 of its 123 studio entries are models D287's items already name. The other 25 are
item models too: style variants and per-class versions the item resolve does not name (for example
`fall2013_the_special_eyes_style1_Pyro.mdl`, `hwn2019_fuel_injector_style2.mdl`). Loading only the preloaded entries,
the items and the panels would drop at most those 25 cosmetics from 1303 models. That is not the 1.7 GB. *Measured
on the corpus; the memory bound is arithmetic.*

**And every first-use entry measured is an item, which D287 already preloads above Valve.** The engine loads a
`DynamicModels` entry asynchronously, one at a time (read above, previous engine build). What the entity draws
while it waits was not read. If it draws nothing, a first-use load here would show a cosmetic appearing late, which
the owner can see. D287 chose the preload for items.
The 25 style models are a gap in D287's item resolve, not a case for the later load. The later load still has no
measured case: no mid-match arrival, and no non-preload entry past the guard.

### Group D, the level's list is the engine's preload, and the items are D287's (2026-12-12, landed)

Decided without a new owner question, because D287 had already decided it (owner: *"Keep preloading"* the items, above
Valve, and *"make sure we are still handeling the actual loading and redering like valve"*):

- **The level-load list is now exactly the engine's preload**: `modelprecache` entries with `RES_PRELOAD`
  (`DemoModels.TableModels`). On z1800 and f12 that is every entry past `[0] ""`. **The heap this costs is the
  engine's cost**, the 892 (z1800) and 1213 (f12) models TF2 itself loads at signon, so it is not a divergence to win back.
- **`DynamicModels` is off the list.** The engine loads those on first use. They are worn items, and D287 preloads
  worn items above Valve through its look-ahead, so that list covers them, and no second list does.
- **The look-ahead's resolve now names the engine's style models.** `ItemSchema.StyleModels` follows
  `CEconItemDefinition::GeneratePrecacheModelStrings` (`econ_item_schema.cpp:2721-2728`) into TF's
  `CTFStyleInfo::GeneratePrecacheModelStringsForStyle` (`tf_item_schema.cpp:1230-1247`). Every style adds its non-empty
  `m_pszPlayerDisplayModel[team][class]` slots. `BInitFromKV` (`:1150-1175`) fills those slots: `model_player` fills
  every class of slot 0; otherwise the per-class blocks fill the slots, with `_red` replacing the plain block in slot 0
  and `_blue` filling slot 1. `InitPerClassStringArray` (`:489-541`) gives each class its own entry, or `basename` with
  `%s`, and "demo" for the demoman (`:519-528`). `WeaponModels.AllWornIn` adds them for every item the look-ahead saw.
  *Read from published source.*
- **A rope's `_back` material and the head labels stay at level load, because the engine loads them then.**
  `C_RopeKeyframe::OnDataChanged` finds both rope materials on `DATA_UPDATE_CREATED` (`c_rope.cpp:1283-1325`).
  `C_TFPlayer::OnDataChanged` calls `SetupHeadLabelMaterials` when the local player is created (`c_tf_player.cpp:4641-4645`).
  Both happen in the first entity packet at signon. The head labels used to load only when a demo carried voice. They
  now load always, as the engine's do. *Read from published source.*

**`precache-vs-needed`, the first-use entries** (no `RES_PRELOAD`, or `DynamicModels`; studio models):

| demo | first-use entries | covered by the items | uncovered | uncovered that a track names |
|---|---|---|---|---|
| z1800, before the style resolve | 123 | 98 | 25 | not measured |
| z1800, after | 123 | 105 | 18 | **0** (control: tracks name 75 covered ones) |
| f12, after | 41 | 41 | **0** | **0** (control: 28) |

The 18 left on z1800 are items no entity in the recording carries, for example the Stainless Pot (`soldier_pot.mdl`,
a plain `model_player`) and the bamboo style of the Polar Pal. The server registers a `DynamicModels` entry for items
the recorder's client may never receive, but the engine loads such an entry only when an entity names it. No track
names any of the 18, so the engine never loads them either, and nothing drawn is missing. *Measured on the corpus.*

**The cost, probe `level-load`** (as above, one run each):

| demo | listed models | sprites | entity models loaded | packed | vertices | load | managed heap |
|---|---|---|---|---|---|---|---|
| z1800, tables + items (previous) | 1303 | 74 | 1412 | 1392 | 11,177,430 | 39.2 s | 5009 MB |
| z1800, preload + items with styles | 1406 | 74 | 1515 | 1495 | 11,672,034 | 46.5 s | 5132 MB |
| f12, tables + items (previous) | 1204 | 73 | 1484 | 1342 | 11,464,890 | 32.0 s | 5602 MB |
| f12, preload + items with styles | 1317 | 75 | 1597 | 1455 | 11,960,325 | 40.9 s | 5744 MB |

*Superseded by the next section: preloading every style was more than D287 asked for, and reading why led to a draw fix.*
The list grew, because every style of every worn item now loads, and that is more than the `DynamicModels` entries
taken off. The style models are D287's above-Valve preload, so the extra 123 MB (z1800) and 142 MB (f12) is the price
of that decision, not the engine's. f12 gained two sprites, the head labels, because it carries no voice. The load times
are single samples taken while other jobs shared the machine. They are not a measured slowdown.

### Group D, a worn item draws the model the server sent (2026-12-12, landed)

**What the engine does.** The style choice is made on the server. `CEconEntity::UpdateModelToClass`
(`econ_entity.cpp:382-420`) is compiled under `TF_DLL` only, and its callers are `ReapplyProvision` under `GAME_DLL`
(`:287`) and `OnOwnerClassChange` under `!CLIENT_DLL` (`:348`). `CEconWearable::InternalSetPlayerDisplayModel`
(`econ_wearable.cpp:66-99`) runs from `Spawn` (`:105-111`), and a networked entity does not run `Spawn` on the client.
The client draws what arrives: `CTFWearable::GetWorldModelIndex` (`tf_item_wearable.cpp:453-509`) returns the
networked `m_nWorldModelIndex`, or `m_nModelIndex` when that is 0. Its only exceptions are the VR headset, the
B.A.S.E. Jumper's open and closed packs under `TF_COND_PARACHUTE_ACTIVE`, and the vision filter's
`TranslateEffectForVisionFilter`. The style itself comes from `CEconItemView::GetItemStyle` (`econ_item_view.cpp:731-783`):
a client override, then the "item style override" attribute, then "style changes on strange level", then the SOC style,
which a demo does not carry. That code is shared by client and server, so the model the server sends already includes
the attribute style. *Read from published source.*

**What we did instead.** `WeaponPropModels.Resolve` replaced a wearable's networked model with the item schema's base
model whenever the two differed. Probe `wearable-wire`, before the fix:

| demo | wearables whose model matches the resolve | differ | of which the resolve names another model |
|---|---|---|---|
| z1800 | 81 (control) | 20 | 5 |
| f12 | 27 (control) | 6 | 3 |

Examples of the overdrawn ones: item 30168, the Special Eyes, carries `fall2013_the_special_eyes_style1_Pyro.mdl` and
was drawn as `fall2013_the_special_eyes_scout.mdl`; item 30309 carries `xmas2013_jacket_s2_Scout.mdl` and was drawn as
the base jacket; on f12 item 31018 carries the bamboo Polar Pal and was drawn as the plain one. Most of the other
differences are item 65535 entities (MvM loot, the spellbook), which the schema does not resolve at all. *Measured on
the corpus.*

**The fix, three parts.**

- **(a) A wearable keeps its networked model.** The item resolve is used only when the networked model names nothing.
  Weapons are unchanged: a TF weapon's world model is chosen on the client from the item, which is a separate,
  pre-existing difference not touched here. **Visible effect:** styled cosmetics now draw in the style the server sent
  (Special Eyes style 1, the jacket's second style, the bamboo Polar Pal, and so on) instead of the base style.
- **(b) The look-ahead reads the model each item entity carries** (`CarriedItems.WireModels`): the world-model index,
  else the model index, resolved through `modelprecache` and `DynamicModels` as the timeline does. `DemoModels.Needed`
  and `Worn` preload exactly those studio models. No attribute collection is needed, because the networked model
  already reflects the attributes. z1800 carries 198 such models, f12 69.
- **(c) `ItemSchema.StyleModels` is removed**, with its conformance test, so the look-ahead no longer preloads every
  style of every worn item.

**Not implemented, and not new:** the VR headset and the B.A.S.E. Jumper pack swap. **For the merge with group F:**
the vision filter models on `fix/d283-group-f` (`VisionModels`, `RagdollProps`) must apply on top of the networked
model, as `GetWorldModelIndex` does. Check that resolve after merging both branches.

**Re-measured.** `precache-vs-needed`:

| demo | first-use entries | covered by the items | uncovered | uncovered that a track names |
|---|---|---|---|---|
| z1800 | 123 | 103 | 20 | **0** (control: tracks name 75 covered ones) |
| f12 | 41 | 38 | 3 | **0** (control: 28) |

The uncovered entries rose from 18 to 20 on z1800 and from 0 to 3 on f12. The extra entries are styles of items that
the recording registers but no entity draws, which the all-styles list used to cover. No track names any of them, so
nothing drawn is missing. *Measured on the corpus.*

`level-load` (one run each, other jobs sharing the machine):

| demo | listed models | sprites | entity models loaded | packed | vertices | load | managed heap |
|---|---|---|---|---|---|---|---|
| z1800, preload + items with styles (previous) | 1406 | 74 | 1515 | 1495 | 11,672,034 | 46.5 s | 5132 MB |
| z1800, preload + networked item models | 1283 | 74 | 1392 | 1372 | 11,068,275 | 38.5 s | 4975 MB |
| f12, preload + items with styles (previous) | 1317 | 75 | 1597 | 1455 | 11,960,325 | 40.9 s | 5744 MB |
| f12, preload + networked item models | 1201 | 75 | 1481 | 1339 | 11,453,682 | 31.7 s | 5599 MB |

The 123 MB (z1800) and 142 MB (f12) that the all-styles list cost is gone. Both demos now sit slightly below the list
from before the style resolve.

### Group D, the rest of `GetWorldModelIndex`: weapons, the B.A.S.E. Jumper and the VR headset (2026-12-12)

**A TF weapon is not a wearable: its client resolves from the item, and that is already what we do.**
`CTFWeaponBase::GetWorldModelIndex` caches `modelinfo->GetModelIndex( GetWorldModel() )` into `m_iCachedModelIndex` and
writes it over the networked `m_iWorldModelIndex` (`tf_weaponbase.cpp:3597-3607`); only the taunt prop (`:3561-3594`) and
the disguise weapon (`:3609-3633`) branch away. `GetWorldModel` is the item's `model_world`, else
`GetPlayerDisplayModel( iClass, iTeam )` (`:681-701`). `WeaponPropModels` already follows both. The one weapon gap is
that `GetPlayerDisplayModel` applies `GetItemStyle` on the client (`econ_item_view.cpp:924-949`), so a weapon carrying the
"item style override" attribute draws that style; that is B234, unchanged here. *Read from published source.*

**The B.A.S.E. Jumper was already ported** (B873): the creation-model latch (`m_nWorldModelIndex` set once in
`OnDataChanged`, `tf_item_wearable.cpp:796-806`), the open or closed pack by the owner's `TF_COND_PARACHUTE_ACTIVE`
(`:473-493`) and the vision translation (`:495-506`) live in `TfWeaponModels.VisionOf` and `VisionModels.Resolve`, and
`MomentScene.ValidateModels` applies them every frame after `WeaponPropModels.Resolve`, so they sit on top of the wire
model as the engine's do.

**The VR headset is now ported** (B882's last `GetWorldModelIndex` branch). Past creation, the item named
"The TF2VRH" (item 1033 in the shipped `items_game.txt`) draws `GetPlayerDisplayModelAlt( iClass )` while its owner
`IsUsingVRHeadset()` (`:457-471`):

- `ItemSchema` reads `model_player_per_class_alt` (`tf_item_schema.cpp:1029`, `InitPerClassStringArray` at `:489-548`),
  and `WeaponModels.VrHeadsetModel` answers only for "The TF2VRH", as the engine's `CSchemaItemDefHandle` does.
- `ScenePlayer.UsingVRHeadset` is `DT_TFPlayer.m_bUsingVRHeadset` (`tf_player.cpp:826`, `c_tf_player.cpp:3816`).
- `ValidateModels` takes it in the engine's order: the `m_nModelIndexOverrides` first (`c_baseentity.cpp:2494-2532`), then
  the headset, then the parachute, then the translation.
- `AllWornIn` preloads the alternate models, which the server registers beside the worn one (`econ_entity.cpp:422-426`).

No recording in the corpus has been seen with a headset in use; the branch is held by synthetic tests only.

**For the merge with group F:** `VisionModels.Resolve` and `VisionFrame.Resolve` gain an optional `headset` argument,
checked after the none-mode override and before `ParachuteOwner`. If group F's branch reorders or reshapes those methods,
keep the headset in that slot.

**The output-level check.** `CorpusWearableWireModelTests` runs the production `WeaponPropModels.Resolve` across z1800
every 1000 ticks and asserts no wearable is redrawn off its wire model, with a control that some item resolves name another
model. With fix (a) undone it fails on entity 681 (item 30168, the Special Eyes on a pyro), drawn as
`fall2013_the_special_eyes_pyro.mdl` instead of the wire's `fall2013_the_special_eyes_style1_Pyro.mdl`, and on item 31108,
the Fire Fighter, drawn in style 1 instead of style 2. The old rule also rewrote paths that differ only in case
(`Medic_earbuds.mdl` against `medic_earbuds.mdl`), because its comparison was ordinal; that changed nothing on screen.
*Measured on the corpus.*

**And on the picture.** A headless `--shot` of z1800 at tick 2000, the recorder's view of that pyro (player 17), taken
with fix (a) undone and again with it in place: 96 of 541,184 pixels differ, all inside the box (430,156)-(472,169), which
is the pyro's two lenses. Before, the lenses draw the base Special Eyes' half-lidded shape; after, the full round yellow
lens of style 1 that the server sent. Nothing else in the frame changes. *Measured on the rendered frame.*

### Group D, review r1: the wearable is its class, and the string table keeps its strings (2026-12-13)

**A wearable is decided by its class, not by what it lacks.** The wire rule used to apply to any item prop with no
weapon state. It now applies to a `CTFWearable` and its subclasses (`DT_TFWearable` in the schema), marked on the track
at creation. A weapon keeps the item resolve (`tf_weaponbase.cpp:3597-3607`), and a `CTFWearable` with no wire model
draws nothing, as `GetWorldModelIndex` returns the 0 it latched (`tf_item_wearable.cpp:453-455`, `:796-806`). The old
fallback to the item's model, and its test, are gone. *Read from published source.*

**The headset's guards are the engine's.** The alternate applies only to a `CTFWearable` whose creation model is set
(`m_nWorldModelIndex != 0`), whose owner reports `IsUsingVRHeadset`, for any class including 0 (`GetPlayerClass` never
returns null), and with or without a vision frame. The name goes through `GetModelIndex`, so a model no table has
named by that tick is index −1 and draws nothing. *Read from published source; held by synthetic tests.*

**An empty user data update is a real arrival.** Review r1 asked whether an existing entry sent with no user data
should fire. The engine says yes. `ParseUpdate` (engine.dll x64 `0x1801e7b60`) calls `SetStringUserData( index, 0,
NULL )` for every existing index, whether or not the user data bit is set. The item's `SetUserData` (`0x1801ea350`)
sees old data, no new data and a different length, so it frees the old data and returns true, and the callback fires
with no `RES_PRELOAD`. The same read found a real divergence. For an existing index the engine reads the string and
drops it: the table keeps the name it holds, and the callback is handed that name. Ours took the string sent. Fixed,
with a test. *Read from the disassembly.*

**What r1 leaves open is the loader.** Since the list became the preload, a `modelprecache` entry without
`RES_PRELOAD` is on no list and never loads here; a `RES_PRELOAD` entry arriving mid-match loads at level load rather
than in the frame that reads it. No demo measured has either (the counts above). Both are the loader port's, and
`HudHeard.Precaches` is its input: the host already hands each arrival over in the frame that reads it.

### Group D, the loader port: every branch of the engine's model lookup (2026-12-13, read)

Read before the loader port, from TF2's x64 engine.dll as installed, to fill what the sections above left open. The
dynamic loader's queue, `AddRef`, callbacks and unload pass are in "the worn items" above and are not repeated here.
*Read from the binary* unless marked.

**`CModelInfoClient::GetModel( int index )`** (`IVModelInfo` slot 1, `0x1801c9d90`) has three routes, chosen by the index
(`ivmodelinfo.h:90-99`):

1. **`index >= -1`, a precache index.** Forwarded to `CClientState::GetModel` (`0x1800a2da0`), below.
2. **Odd and below −1, a client-only dynamic model.** Returns the `model_t` of local record `(-2 - index) >> 1`, or
   null when there is none. The record exists once `RegisterDynamicModel( name, true )` made it, loaded or not.
3. **Even and below −1, a networked dynamic model.** Returns the cached `model_t` of `DynamicModels` entry
   `(-2 - index) >> 1`. On a miss it reads the entry's name, prefixes `models/` for a demo whose protocol is below
   `0x14`, asks the model loader's `GetDynamicModel` (vtable `+0xe8`, `0x1800faf30`, which makes the record and loads
   nothing), caches the record and returns it.

So a dynamic index always answers a record. Whether its data is loaded is `IsDynamicModelLoading`, and the entity draws
nothing until it is not (`c_baseanimating.cpp:3158`).

**`CClientState::GetModel( int index )`** (`0x1800a2da0`):

- No `modelprecache` table, an index outside `1..4095`, or an index past the table's count: null.
- A slot already holding a model: that model.
- **An empty slot loads now, synchronously, inside the call.** It reads the entry's name, prints `client model cache
  miss on %s` when `host_showcachemiss` is set, and loads through `GetModelForName( name, FMODELLOADER_CLIENT )`. A
  failed load on an entry whose user data has flag 1 (`RES_FATALIFMISSING`) disconnects (`Cannot continue without
  model %s`). The result, null or not, is stored in the slot.
- Index 1, the world, never loads here: `Attempting to get world model before it was loaded`.

**`SetModel( int index )`** (`0x1800a3d10`), the `modelprecache` callback, stores a model in the slot only when it
preloads, and stores NULL otherwise. It preloads when flag 2 (`RES_PRELOAD`) is set or the command line has
`-preload`, and never under `-nopreload` or `-nopreloadmodels`. So a callback fired again for an entry without the
flag empties its slot, and the next `GetModel` loads it again.

**What asks.** `C_BaseEntity::ValidateModelIndex` ends in `SetModelByIndex( m_nModelIndex )`, which reads
`modelinfo->GetModel( index )` (`c_baseentity.cpp:2494-2532`); it runs in `PostDataUpdate` and again in `DrawModel`. So a precache entry without `RES_PRELOAD`
loads in the frame whose entity update first names it, and that frame takes the load's time. The level's own model
is asked for by `CL_RegisterResources` (`0x18008d610`), which reads `GetModel( 1 )` at signon.

**`GetModelIndex( const char *name )`** (`IVModelInfo` slot 2, `0x1801ca310`) answers, in order: the `modelprecache`
index; else the `DynamicModels` entry's dynamic index `(-1 - entry) * 2` (with the same `models/` retry for old
protocols); else `GetModelClientSideIndex` (slot `+0x198`); else −1. A model named only by the client's own
registrations still has an index. *The slot name is interpolated from the header's order.*

**What that leaves for the port.**

- A `modelprecache` entry loads in its `SetModel` when it preloads, else on the first entity that names it.
- A `DynamicModels` entry, and any client-registered model, loads through the dynamic loader when an entity
  references it: queued, one at a time, at least a frame late, the entity undrawn meanwhile.
- D287's one step on top references every dynamic model the recording will register, at level load, and holds it.

### Group D, the loader port: a model the level did not load still loads (2026-12-13, landed)

The level load now holds only what the engine loads at signon: each `modelprecache` entry with `RES_PRELOAD` that
arrived in a signon command (`PrecacheArrival.Signon`), plus D287's items. Every other model goes through
`ModelLoader`, one per model set, which answers the set's geometry lookup the way the read above describes:

- **A `modelprecache` entry the level did not load** is read in the call that asks for it, as `GetModel`'s empty slot
  is (`MapAssets.LoadModel`). Its new materials go up before the model's own vertices (`Device3D.UploadModels`).
- **A mid-match arrival with `RES_PRELOAD`** is read in the frame that reads it. The frame passes the recording's whole
  arrival record (`DemoTimeline.Precached`) to `ModelLoader.Arrive` with its tick, after the props are sampled and
  before the moment packs, and the loader reads every arrival up to that tick it has not read yet. A `dem_stringtables`
  block's arrivals are the level load's, as a signon's are (`PrecacheArrivals.AtLevelLoad`): f12 carries its block
  between the signon commands at states 3 and 4, and a 2011 POV right after `dem_synctick` at tick 0. *Measured on
  those two demos' traces.*
- **A `DynamicModels` entry** (`DemoModels.Dynamic`, whatever entity names it) is queued on the first ask, and its
  load starts at once. It draws nothing in that frame. The next render frame's step (`MomentPresenter.NextFrame`)
  reads it, and the frame packs and draws it; a frame no render frame stepped for, a pass's or a pre-roll's, steps at
  the start of `MomentScene.Pack`. One model loads at a time.

Before this, a model that was not in the level load's list never loaded at all, and its entity drew nothing for the
whole demo. That was worse than beta.71, whose track walk had loaded what the recording showed.

The background checkpoint pass (D271) has its own loader over the same assets, on its own thread, and `LoadModel`
takes those reads one thread at a time; `ReleaseUploaded` takes the same gate, as the late reads append to the lists it
releases.

### Group D, the loader's schedule, read (2026-12-13, read from the binary)

Three questions the section above left open, each read in the shipped binaries (engine.dll and datacache.dll, x64)
and ported:

- **One step finishes a load and starts the next.** The load step (`0x180105910`) returns early only while a load is
  still in flight. When the loader reports the in-flight load done, the step pops the queue head, finishes the model,
  marks it loaded with a `Plat_MSTime` stamp and fires its callbacks. It then falls through: if the queue holds another
  entry and the loader is idle, it starts that entry's load in the same call. `mod_dynamicloadpause` and
  `mod_dynamicloadthrottle` (default 0) gate the step; neither is set by a demo. *Read from the binary.*
- **The unload pass.** `UpdateDynamicModels` (`0x1800ff260`) runs the load step, then walks the records. A record goes
  when its reference count is below one, it is not loading, and either `mod_dynamicunloadtime` (default `"150"`, clamped
  to 1–600 s) has passed since its stamp or it never loaded. `AddRef` (`0x1800fb080`) queues a record that is neither
  queued nor loaded; `Release` (`0x1800fb170`) decrements and stamps the time. The client holds one reference per
  entity: `C_BaseAnimating::OnNewModel` sets `m_AutoRefModelIndex`, whose `Set` adds the new model before releasing the
  old (`ivmodelinfo.h:246-258`), and only `Clear` on delete gives it up (`c_baseanimating.cpp:5892`), so a dormant
  entity keeps its model. `ModelLoader` now does the same: one reference per prop from the frame's prop lists, an
  entity the lists leave out keeping its own while its occupant still names that model (dormant or no-draw), and an
  unloaded model taken out of the model set so the next entity naming it waits for its load again
  (`ModelLoaderTests.Step_AnUnreferencedModel_UnloadsUnlessTheLookAheadHoldsIt`,
  `Step_AModelItsEntityLeftTheLists_StaysWhileTheEntityHoldsIt`).
  **D287's look-ahead holds its models from the level load, and those are never unloaded**, so with it a model whose
  entities have gone stays resident; without it, the model goes after 150 s.
- **The step runs on a paused frame.** The host frame runs `UpdateDynamicModels` whatever the demo does, so a model
  pending when the demo paused finishes while paused. `MomentPresenter.NextFrame` steps the loader on every drawn
  frame, paused included. **The paused picture stays frozen** (D279, above Valve): a load that finishes while the viewer
  is paused is held back and drawn on the first frame after the resume
  (`NextFrame_ALoadFinishing_DrawsUnlessTheViewerIsPaused`).
- **A missing model draws `error.mdl`, at the load.** datacache.dll's studio header load (`0x18000b750`): when the
  file fails to load, it sets the handle's error flag and loads `models/error.mdl` in the same call; only if that fails
  too does it raise `"Model %s not found and %s couldn't be loaded"`. `MapAssets.LoadModel` substitutes the error model
  at the same point, so a dynamic model whose file is missing draws as `error.mdl` from the frame its load finishes.
  *Read from the binary.*

**A regression the late load brought, and its fix (measured).** The f12 viewer's peak working set was 12.25 GB at
`d01214529` and 13.83 GB after the loader port, over the same 20-minute `--shot` at tick 3000. The released texture
pixels (B407) were still reachable through the late model read: its lambda was written inside `MapAssets.Load`, so it
shared that method's closure class with the material resolve's `found` array and every image in it, and the material
table it appends to kept the same images. The late read is now built by a static method that captures only the table and
readers, and `ReleaseUploaded` releases the table's images and the animated frames too
(`MapAssetsLateModelTests.ReleaseUploaded_TheLevelsDecodedImage_IsCollectedOnlyAfterTheRelease`: a released image is
collected, the control before the release survives). The 20-minute `--shot` itself does not finish at the parent either:
the seek on f12 pages at about 12 GB, which predates this work. It is B932's classification ahead (measured
2026-12-13 on `1e1582b25`): with it switched off the same `--shot` finishes in 282 s at a 7.30 GB peak, beside 288 s
and 7.9 GB at `5bfeeb836`, the last commit before B932; with it on, the run is stopped at 700 s and 11.56 GB, unfinished.

One part is still not the engine's: an unloaded model's vertices stay in the set's buffers until the level changes,
because the set packs once and only appends. The model draws and loads as the engine's does; only the memory is not
given back.

**D287 is now one step on top of that loader** (`DemoModels.LookAhead`). It holds every `DynamicModels` entry that an
entity of the recording names, plus the items' schema, attachment and wire models, from the level load. An entry the
server registers but no entity names is not held: the engine reads one only when an entity references it, so holding it
spends heap the engine does not (z1800 registers 20 such entries, f12 3; measured with `level-load` below). So
`ModelLoader` finds each one already held. `DemoModels.Needed(..., lookAhead: false)` is the engine's own list. The frame
test shows the difference and nothing else: without the step, a dynamic model's entity draws nothing in the frame that
names it and draws from the next frame on. With the step, it draws from the first frame
(`ModelLoaderTests.Build_ADynamicModel_DrawsWhenTheLoaderHasIt`).
