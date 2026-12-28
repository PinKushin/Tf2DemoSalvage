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

**`gpGlobals->tickcount` is whatever was written last** (B958 round 3, *read from the binary*, the imported build:
`_Host_RunFrame` `0x1801a4570`, `CL_ReadPackets` `0x18008d1f0`, the global `0x180470a68`; the addresses elsewhere in this
finding are another build's). Three writers on the client's playback path: `_Host_RunFrame` writes the client tick
before each tick's `_Host_RunFrame_Client`, paused or not; `CL_ReadPackets` advances the client tick and writes it, only
unpaused; `ProcessTick` writes each packet's `net_Tick` (finding 54). A fourth, `SV_ComputeClientPacks` (`0x18013fda0`),
sets and restores it on the server side. Nothing writes it after the ticks before the frame-end `CL_RunPrediction`
(`0x180092710`), so that pass sees the `net_Tick` of the last tick's read if it carried one, else that tick's client
tick, and a frame that runs no tick keeps the previous frame's value. *Wrong first*: a recollection that the read restores the client tick afterwards, which round 2
built on; the decompile has no write after `ProcessPlayback`.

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
  under the packet's curtime. Only the model waits: the trail starts at creation. Leaving the whole projectile out of the
  frame hid the trail too, until a TF2 movie of the same shot was set beside ours (RISKS B1024).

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
- `move_x` steps on `m_nButtons`, which only prediction fills. **Wrong here until 2026-12-27:** this said that a demo plays
  without prediction, so `move_x` never leaves 0. A demo's client predicts its recorder (D205), so his steps; everyone
  else's stays 0 (B899).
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
- **Corrected 2026-12-15 (B862): on a POV demo the recorder's body is at the recorded view, not the predicted origin.**
  The item above concluded that "neither is the engine's" and that his body belongs on the predicted origin. That missed
  what `InterpolateViewpoint` does with its answer. Its tail (engine.dll `0x180072180`) calls, every frame the current
  `democmdinfo` is not all zero, `SetViewOrigin`, `SetViewAngles` and `SetLocalViewAngles` on the client's prediction
  (vtable `+0x48`, `+0x58`, `+0x68`). `CPrediction::SetViewOrigin` sets his origin and network origin to the view and
  calls `m_iv_vecOrigin.Reset()` (`prediction.cpp:1837-1847`). `SetViewAngles` does the same for his angles and
  `m_iv_angRotation` (`:1870-1878`, `c_baseplayer.cpp:706-710`). This runs in `SCR_UpdateScreen`, after
  `CL_RunPrediction` and before `FRAME_RENDER_START`'s interpolation, so the history prediction latched is replaced by
  three entries of the view each frame, and the interpolation returns the view whatever time it samples. *Read*: the
  order and the reset. So the timeline's placement at the view was the engine's. *Interpolated, not measured:* the "one
  tick of motion" residual above was then the host drawing prediction where the engine draws the view. The host now does the same (`ClientEntityList.SetView`,
  `DemoHostConformanceTests.RunFrame_APovDemo_DrawsTheRecorderAtTheFramesViewOrigin`). The 6.35-unit figure was not
  measured again. Prediction still matters for him where there is no view, and for what it writes besides his
  origin: his velocity, and the error check against the next packet.
  The smoothing worry above is settled by the same function's neighbour: `GetPredictionErrorSmoothingVector` returns zero
  while a demo plays (`c_baseplayer.cpp:2715-2720`).
- **Added 2026-12-16 (B862 rounds 8 and 9): what the packet writes into his rotation before prediction saves it.**
  `C_BasePlayer::PostDataUpdate`, after the base, sets the local player's rotation to the engine's view angles
  (`engine->GetViewAngles`, then `SetLocalAngles`, `c_baseplayer.cpp:865-883`), and on his creation his `pl.v_angle` too
  (`:871`). That runs before `PostNetworkDataReceived` saves the prediction original (`c_baseentity.cpp:4675`), so the
  original and every slot copied from it hold the view. TF2 never sends a player's rotation (`SendPropExclude(
  "DT_BaseEntity", "m_angRotation" )`, `tf_player.cpp:773`), so the network angles are never received and keep whatever
  the client last wrote there (`SetViewAngles`, `c_baseplayer.cpp:709`, or the echo below). *Corrected the same day
  (round 10, Sonnet):* this first said they would hold 0 without the write, which was the port's own zeroing of an unsent
  field, not the engine.
  `C_TFPlayer::OnDataChanged`'s "pretend that it networked the same value we already have", `SetNetworkAngles(
  GetLocalAngles() )` (`c_tf_player.cpp:4415`), runs at `FRAME_RENDER_START` (`cdll_client_int.cpp:2194`), after the
  packet's save; only the first save, inside `InitPredictable` from the same `OnDataChanged` (`c_baseentity.cpp:4576`),
  follows it. And the view those writes read is `cl.viewangles`, which an absolute `svc_FixAngle` sets with no demo
  gate (engine.dll `0x1801f9360`, *decompiled*: each component above 180 brought down by 360 first, then the relative
  flag at message `+0x28` tested, the angles at `+0x2c` copied to client state `+0x8cc4`), so a fix read before a player
  update in the same packet reaches his saved rotation, and one read before `dem_datatables` is still there when he is
  created, unless a later `svc_ServerInfo` clears it: `ProcessServerInfo` (`0x1801f9720`) clears the client state
  first, `cl.viewangles` with it (`0x1800a1be0`, *decompiled*). The same clear zeroes `last_command_ack` and
  `command_ack` with one 8-byte write at `+0x8c7c`, so the packet carrying the server info ends on an acknowledgement
  of 0, and prediction's next count starts from 0. *Read* from source, except the FixAngle handler and the clear, which
  are decompiled; not measured on a demo.
- **A second `dem_datatables` resets no client state** (B862 round 13, Fable). The demo player's case for it only reads
  the block and hands it to the parser (`CDemoPlayer::ReadPacket`, engine.dll `0x180072ee0`, *decompiled*). So everything
  the engine keeps in a global outlives it: `CClientState`'s view angles and acknowledgements, `CPrediction`'s counts and
  error flags, `gpGlobals->framecount`, vstdlib's random stream, and the usercmd ring, which carries each command's
  `hasbeenpredicted`. A port that rebuilds its entity list for the new schema has to take all of these over. Six review
  rounds each found one more that was lost, until every member of the list was put on one side or the other by a test.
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
  for voice. *Corrected since:* the 0.999 start, its carry and the ring at the init's rate are ported for CELT and
  `steam` ("step 3, the write loop ported", and the round 5 fixes); only `vaudio_speex` keeps the codec's rate (D288).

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

### Group C, voice: steps 1 and 2 landed (2026-12-12)

**Step 1, the host hears voice.** `DemoHost.Hear` keeps each `svc_VoiceData` with a body and each `svc_VoiceInit` in
`HudHeard.Voice` and `HudHeard.VoiceInits`, compressed, built by `DemoTimeline.VoiceOf` and `VoiceInitOf`, the functions the
timeline now builds its own with. The speaker's name comes from the host's roster at that read. The packets are forgotten
with the HUD's other items. The inits are never forgotten, because `SceneVoice.Init` is an ordinal into them and a session
carries one or two.

**The tick question had no divergence to fix.** The plan above says the timeline records voice at `command.Tick` where
sounds use the read placement. That was a misreading: the timeline rewrites every packet's `command` to
`EntityStateTable.ReadAt` before it reads a message (`DemoTimeline.cs`, the `read with { Tick = entities.ReadAt(...) }`
line at the top of the command loop), so `command.Tick` there IS the read placement, and a signon keeps its own tick in
both. The host's `Hear` already used the same rule, so both agree, and the engine needs nothing else: `ProcessVoiceData`
runs per packet as it is read. The test with a packet ahead of `dem_datatables` confirms it: both stamp 0, not the demo
tick 100.

Tested by `RunFrame_VoiceDataAndInit_KeepsEachAsTheTimelineRecordsIt` (tick, client, proximity, body, init ordinal and
speaker equal the timeline's, the timeline the control, with an empty body excluded and an init in mid-demo) and
`RunFrame_VoiceInAPacketBeforeTheSchema_KeepsTheTimelinesTick`. Two sabotages: stamping `command.Tick` reddened the
second test, and an init ordinal one too high reddened both.

**Step 2, channels assigned as packets arrive.** `VoiceChannels` (Audio) holds the five records: entity, pad, started,
starved, and the samples arrived since assignment. `Add` is `Voice_GetChannel` then `Voice_AssignChannel` then
`Voice_AddIncomingData`, which clears the starved flag. `Idle` is `Voice_Idle`: it frees a starved channel, otherwise it
counts the pad down and starts the sound on the frame the pad crosses zero. `Init` deinits, and an empty codec leaves no
decoder, so nothing is assigned after it. `Starve` is the mixer's read emptying the ring.

`VoicePresenter.Update` takes the landed host's `HudHeard`. On a frame where the host still covers the span since the last
pass (`last >= CoveredAfter`, the sound presenter's rule), it runs `_Host_RunFrame_Client`'s order. First the mixer's read
since the last pass: a started channel whose sound has read every sample that arrived is starved. Then each packet the
host heard in `(last, tick]`, in read order, through `cl_voice_filter`, the init it arrived under and `Add`. Then `Idle`
once. A paused frame's span is empty, so it adds nothing. On a jump, and on any frame the host does not cover, the plan
plays as before. `Resume` now marks the channel each kept or queued plan voice holds (`VoiceChannels.Hold`), so that
speaker's next heard packet lands on the same channel rather than a second one.

**The samples are still the plan's.** The sink takes whole runs (step 3, a streaming source, is filed and not done).
So a channel's start renders the plan's spurt from the packet that assigned it, found by speaker and tick. The channel,
not the plan, decides when the run starts, when it is freed and which packets are dropped. Two limits follow. A packet
the plan has no spurt for, before the plan lands or under a refusal, holds its channel silent, as the engine holds it.
A new plan run whose first packet lands on a channel the records still hold is started at once (a `ponytail:` in
`Hear`), because the sound in hand ends with the samples it rendered. Both go with the streaming source.

**A divergence found: the plan starts one frame late.** `Voice_Idle` runs after `CL_ReadPackets` in the same frame, so
the assigning frame already counts the pad down. At one tick a frame of 15 ms, a 0.1 s pad crosses zero on the seventh
`Idle`, the assigning frame included, which is the assigning tick plus 6. `VoicePlan.Build` places `StartTick` at the
assigning tick plus `PadTicks`, `ceil(0.1 / 0.015)`, which is plus 7. The host path follows the engine and starts at
plus 6. *Arithmetic from the order read in the binary.* **Fixed in the plan the same day:** `VoicePlan.PadTicks` is
now the countdowns less the assigning frame's own, `ceil(pad / interval) - 1`, and a spurt's mixer clock starts at
`StartTick` rather than at the arrival plus the whole pad. Three plan tests (Audio) and five presenter tests
(Presentation) pinned plus 7; each went red against the fix with its old value and was moved by the one tick (or, for
the fade, re-staged on the 50 ms stall grid). A pad shorter than one tick now starts in the assigning frame, as the
engine's `Idle` after the packets does.

Tested by `VoiceChannelsConformanceTests` (Audio, five tests): a sixth speaker is dropped; the pad starts the sound once;
a packet between the starve and `Idle` keeps the channel with no fresh pad; a starved channel with no packet is freed and
the next packet assigns afresh with a fresh pad and ring; an empty-codec init deinits and nothing is assigned after it
until a codec's init. And by `Update_VoiceTheHostHeard_AssignsAsItArrives` (Presentation): with no host the plan's spurt
plays at 16 (the control, after the plan's fix below); with a host the channel is assigned on frame 10, the paused frame adds nothing, the second
packet arrives on 11, the sound starts on 16, on channel 8, and nothing else plays. Each was broken on purpose and went
red: the starve clear in `Add` (the between-starve test), the decoder gate (the init test), the free in `Idle` (the starved
test), the pad's once-only guard (the crossing and the between-starve tests), a sixth speaker given channel 0 (the
sixth-speaker test), the host branch disabled and the span's lower bound made inclusive (the presenter test each time).

*Evidence class:* the order and the records were read from the binary (above). The host equality is differential, on
synthetic demos, with the timeline as the control. The channel behaviour is conformance against the read, on hand-built
packets. `CorpusVoicePlaybackTests` was not changed and runs the plan path. Nothing was heard.

**Not parity yet.** The samples are the plan's (step 3). The local player's talking flag, the underrun's copy of the last
samples and the resampler's carry are not ported. The overdrive's channel count is the records' on a host frame and the
plan's estimate otherwise. A `cl_voice_filter` change still lays the plan out again and withdraws every voice, because
the plan is still the fallback and the source of samples; the host path judges each packet by the filter as it arrives.
An init read with no packet after it reaches the records only with the next packet; the plan's `EndTick` ends the sound
on time either way. Seek stays group G's.

### Group C, voice: review round 1 (2026-12-12)

Four reviewers found ten items. Each was checked against the code first; nine were real, one was rejected. Most came from
one seam: the channel records are driven by host packets while the samples still come from the plan's spurts.

**`Voice_Init` read again for an unknown codec** (`0x180058700`, decompiled this round). It compares the name with
`vaudio_speex`, `vaudio_celt_high`, `vaudio_celt` and `steam` (`FUN_180282b10`, case-insensitive). For any other name it
prints "Voice_Init Failed: invalid voice codec %s" and returns **before** `Voice_Deinit`, so the channels and the decoders
stay as they were. A codec module that fails to load ("Unable to load voice codec") deinits and returns, which leaves no
decoder. `ProcessVoiceInit` (`0x1801fa2b0`) calls `Voice_Deinit` alone for an empty name. *Read from the binary.*

Fixed:

- **A, the init ordinal after a resume.** A resume held the plan's channels but left the records at "no init", so the
  first heard packet ran `Voice_Init` again, cleared the holds and gave the speaker a second channel with a fresh pad. Now
  a host frame that follows a frame the host did not cover runs the inits read by the last tick, then holds what the plan
  holds (`VoicePresenter.HoldPlan`). Test: `Update_HostFramesAfterAResume_KeepTheHeldChannel`.
- **B, a record with no sound never starved.** The starve walked the sounds playing, so a record with none (a silence-only
  Steam run, a failed decode, a packet the plan has no spurt for, a late decode skipped past its end, a sound an init's
  `EndTick` removed) was never freed, and it kept `InUse`, which drives the overdrive's ducking. Now each record keeps its
  own mixer clock from its start (`VoiceChannels.Drain`, `Left`), as `Voice_GetOutputData` reads the ring whether or not
  anything plays it. Tests: `Drain_AStartedChannelReadEmpty_IsFreedByTheNextIdle`,
  `Update_AHeardPacketThePlanLacks_FreesItsChannelWhenRead`, `Update_AHeardChannelReadEmpty_IsFreedAndSilenced`.
- **C, no ring cap on the records.** `VoiceChannels.Add` now keeps only what the 0xac44-byte ring holds, losing the oldest
  unread samples on overflow (`FUN_180016fd0`), with the plan's capacity shared (`VoicePlan.Capacity`). Test:
  `Add_PastTheRing_KeepsOnlyWhatItHolds`.
- **D, an init behind the filter.** The `cl_voice_filter` check ran before the init, and an init reached the channels only
  with the next packet. Now each init runs as it is read, in stream order, before the next packet and whatever its
  speaker, and an init after the span's last packet runs on that frame. This closes the gap "an init read with no packet
  after it" listed above. Test: `Update_AnInitReadMidSpeech_EndsTheChannelOnItsFrame` (with no packet after the init, and
  with a filtered one).
- **E, an unknown codec.** `VoiceChannels.Init` now refuses an unknown name and changes nothing, as `Voice_Init` does, and
  the presenter frames later packets under the init still in force. Test: `Init_AnUnknownCodec_ChangesNothing`.
- **F, the seam between plan frames and host frames.** The records' per-frame half (the mixer's read and `Voice_Idle`) now
  runs on every frame that is not a jump, so a pending pad keeps counting on a plan frame. A host frame after a plan
  frame holds the plan's channels, so the run is not started twice. A plan frame drops a starved run's next packet if
  that packet arrived on a host frame. A run already in hand is never queued again, even on another channel. Tests:
  `Update_AHostFrameAfterAPlanFrame_StartsTheRunOnce`, `Update_APlanFrameAfterAStarveTheHostTookUp_QueuesNothingAgain`,
  `Update_APlanRunWhoseChannelTheRecordsHold_StartsOnce`.
- **G, the `ponytail:` restart.** The restart reset the sound's start but not the record's arrived count, so the record
  starved late by the earlier run's length. `VoiceChannels.Restart` now resets the count and the clock. Tests:
  `Restart_AHeldChannel_ReadsFromTheRestart`, `Update_ANewRunOnAHeldChannel_StarvesByItsOwnLength`.
- **I, the pad's tick count.** `VoicePlan.PadTicks` was `ceil(pad / interval) - 1`, a quotient in floats. It disagreed with
  `Voice_Idle`'s own countdown (`pad -= host_frametime`, float) at 10 ms and at 25 ms a tick, where the pad is a whole
  number of ticks and float rounding puts the quotient and the countdown a tick apart. It now counts the pad down as the engine does. At 15 ms (TF2's
  interval) both give 6. Test: `PadTicks_AnyInterval_AgreesWithIdle` (10, 15, 20, 25 ms and 1/66 s). The old formula failed
  the 10 ms and 25 ms cases. *Arithmetic, against the countdown read from the binary.*
- **J.** A starve marks only a started record. One reset (`Record.Reset`) serves assignment, hold, free and clear, so a
  freed record is a fresh one. `cl_voice_filter` is one predicate (`VoicePlan.Filtered`) shared by the plan and the host
  path.

Tests added: the presenter's filter drop (`Update_AHeardPacketTheFilterDrops_AssignsNothing`), a sixth heard speaker
(`Update_ASixthHeardSpeaker_HoldsNoChannel`), the plan fallback once the host no longer covers the span
(`Update_AFrameTheHostNoLongerCovers_FallsBackToThePlan`), and `HudHeardTests`: voice packets are forgotten and inits
never are. `Update_VoiceTheHostHeard_AssignsAsItArrives` now asserts the start tick, 16, on both paths.

**Rejected, H: "a paused fresh channel can starve and free unheard."** A record that has not started has no read to empty
it: the old starve needed a playing sound, which needs a start, and `Drain` now needs `Started`. A paused frame passes
`frameTime` 0, so the pad holds. A started channel does drain during a pause, because the mixer reads on the wall clock.
The plan path did the same before this branch ("Stalled: nothing arrives, but the mixer reads on"), and so does TF2's
mixer during a demo pause. D279 freezes what is drawn. Whether it also covers voice audio, and the HUD speaking icon that
goes with it, is a question for the owner and is not changed here. *Settled in round 2, below.*

**Rejected in part, E: `VoiceDecoding.Unavailable`.** The plan refuses a kind whose native library is missing on this
machine. That is our renderer's limit, not an engine state: TF2 has the decoder. So the records still assign the channel,
hold it silent and starve it by what arrived (B). The channel count the overdrive reads therefore stays the engine's.

**Still open.** Packets that arrive on a plan frame are not added to the records (`ponytail:` in spirit: only the plan
hears them), so a channel driven by the host can starve early across a frame the host does not cover. `VoiceDecoding.Frame`
has no case for `vaudio_celt_high`, which `Voice_Init` accepts and loads as `vaudio_celt`. Both are noted, not fixed.

*Evidence classes:* the `Voice_Init` refusal was read from the binary this round. The other fixes are conformance
against the reads above, on hand-built packets. Nothing was heard.

### Group C, voice: review round 2 (2026-12-12)

**Voice while paused stays as it is.** The lead's ruling on round 1's question: D279 covers what is drawn. A started
voice that drains while the viewer is paused behaves like every other sound playing here, and it did so before this
branch. The speaking icon (`TfHudVoiceStatus`) steps on `gpGlobals->frametime`, so it already freezes. Nothing changed.

**`vaudio_celt_high`, read from the binary.** `Voice_Init` (`0x180058700`) copies `vaudio_celt` into the module name when
the init names `vaudio_celt_high` (`pcVar10 = "vaudio_celt"`). It then sets the quality to `4 - (name != "vaudio_celt_high")`
for the two CELT names, and to 3 for Speex. So plain CELT is quality 3 and `_high` is quality 4. The same quality goes to
the encoder's `Init` (`MOV EDX, EDI` at `0x1800589ce`) and to each of the five channels' decoders (`MOV EDX, EDI` at
`0x1800589f9`, in the loop over the `0xacc0` stride). `vaudio_celt.dll` uses the quality as a direct index into its mode
table (findings/02): entry 3 is 22050 Hz, 512 samples, 64 bytes, and entry 4 is **44100 Hz, 1024 samples, 128 bytes**.
`VoiceDecoding.Frame` had no case for the name and framed it as nothing, so such a demo's voice was refused outright. It
now frames `vaudio_celt_high` as `VoiceKind.CeltHigh` at entry 4. `CeltVoiceDecoder(high: true)` builds that mode
(`celt_mode_create(44100, 1024)`, a custom mode, which the CUSTOM_MODES build makes) and splits packets into 128-byte
frames. *Read from the binary* for the quality; the table is findings/02's earlier read. No corpus demo carries this
codec, so no real `_high` frame has been decoded. *The decode itself is untested on real bytes.*

Tests: `Frame_TwoCeltHighFrames_Are2048SamplesAt44100`, `Construct_ByQuality_TakesThatModeTableEntry` (quality 3 is the
control), and `Decode_GarbageByKind_RejectsEachFrameOfItsWidth` (two 128-byte frames rejected, against four 64-byte ones).

**Packets on a plan frame reach the records.** Round 1 left them out: on a frame the host does not cover, only the plan
heard the span, so a channel the records drive could starve early. `ProcessVoiceData` adds every packet it reads, whatever
supplies the samples. On such a frame the presenter now holds the plan's new starts first, then adds each plan packet in
`(last, tick]` to the records in tick order (`VoicePresenter.AddPlanned`). Its rate and ring come from the spurt, which
now carries its init's output rate (`VoiceSpurt.OutputRate`). `VoiceChannels.Hold` now refuses a channel in use and a
speaker already on a channel, because `Voice_GetChannel` finds one record per speaker. Tests:
`Update_APacketReadOnAPlanFrame_ReachesTheChannel` (three packets keep the channel past tick 51, where two would have
starved it past 39) and `Hold_ASpeakerOrAChannelInUse_HoldsNothingMore`.

The one limit left is the plan's own: a packet the plan refused (a codec it cannot frame, a missing native library) is not
in it, so a plan frame cannot add it, and an init read on a plan frame reaches the records only on the next host frame
(`InitsReadBy` at the transition). Both cover only frames where the host has not landed.

*Evidence classes:* the quality was read from the binary. The rest is conformance on hand-built packets. Nothing was heard.

### Group C, voice: review round 2 fixes (2026-12-12)

The second review found eleven items. Each was checked against the code, and nine were fixed as filed. R4 needed no
change of its own, and R5's scope was narrower than filed.

- **R1: a jump back across an init kept the later codec.** `Resume` freed the channels, but the count of inits already
  run (`_channelsInit`) only moved forward. A jump back across a deinit therefore left the deinit in force, and the
  next packet was dropped. `Resume` now rewinds that count and the init in force, so the next host frame runs the inits
  again from the first, as far as the tick (`InitsReadBy`). There is one side effect: frames after a resume that the host
  does not cover run with no init until the next host frame. The plan supplies their samples, so only the channel
  records wait. Test: `Update_AJumpBackAcrossAnInit_RunsTheInitInForceAtTheTick`.
- **R2: the plan treated a refused init as real.** `Voice_Init` (`0x180058700`) refuses an unknown codec before its
  deinit. `VoicePlan.From` now uses only the inits that take effect: one predicate, `VoiceChannels.TakesEffect`, which
  `VoiceChannels.Init` shares. It gives each packet the last such init at or before its own, and passes only those
  ticks to `Build`. `EndDeinited` no longer ends a voice the records drive on a frame the host covers. There, the init
  ends it as the init is read (`EndChanneled`), and that path knows a refused init. Tests:
  `From_ARefusedCodecInit_EndsNothingAndKeepsTheCodecInForce` and
  `Update_ARefusedInitOnAHostFrame_LeavesTheChanneledVoice`.
- **R3: an init's removals never freed the held record.** `EndDeinited` now calls `FreeHeld` for each plan voice it
  ends, whether playing or still to start. Test: `Update_APlanVoiceAnInitEnds_FreesItsHeldChannel`.
- **R4: a hold's clock, subsumed by R6.** The finding is real: a hold stamped no clock, so the ring cap read everything
  as consumed. But a held ring holds nothing, and R6's rule moves an empty ring's read point to its end at the first
  packet. That rule writes the read point before anything reads it. A clock passed to `Hold` was measured unread: the
  sabotage that dropped it reddened nothing. So `Hold` takes no clock. Test: `Add_AfterAHold_IsCappedAtTheRing`, which
  reddens when R6's rule is broken.
- **R5: the ponytail restart orphaned a start still in its pad.** This is real, but the start was not orphaned for ever.
  Measured: the orphaned start stayed queued from 12 until the channel's free at 26, when `EndChanneled` removed it. The
  restart now drops it at once. Test: `Update_ARestartOverAStartStillInItsPad_LeavesNothingQueued`.
- **R6: an underrun was charged to the next packet.** `Voice_GetOutputData` (`0x180057dc0`) reads what the ring holds
  and fills the rest. An empty read does not move the read pointer. `VoiceChannels.Add` now moves a started ring's read
  point to the end of what arrived before adding. Test: `Add_AfterAnUnderrun_IsReadWhole`.
- **R7: a played-out plan voice stayed in `_playing`.** `Starve` now removes it, then frees its held channel once. Test:
  `Update_APlanVoicePlayedOut_LeavesNothingForALaterInit`. With R7 broken, `Update_HostFramesAfterAResume_KeepTheHeldChannel`
  also fails, because the stale voice blocks the free.
- **R8: a plan start could land on another speaker's engine channel.** When `Hold` is refused because the record still
  sounds for another speaker, `ReslotPlan` moves the start to the channel its own packet was given by
  `Voice_AssignChannel`, through `AddPlanned`'s add. Test: `Update_APlanStartOnAChannelTheRecordsGaveAnother_TakesItsOwn`.
  In that test, entity 5 still sounds on channel 0 at 30 when entity 3's run arrives. The plan gives both spurts
  channel 0.
- **R9: a packet framed as nothing skipped the records.** `Voice_AssignChannel` runs before the decode, so the packet
  is now added with no samples. `Speaking` now also follows the records: a started record that is not held is a
  speaker, from `VoiceStatus( ent, 1 )` at the pad's crossing to the free. That covers a run with nothing to play. Test:
  `Update_APacketAKnownCodecFramesAsNothing_AssignsAndSpeaks`, which uses a `steam` init and a body that is not a Steam
  payload. The packet is assigned at 10 and speaking at 16, and nothing plays.
- **R10: the `_high` mode, on a real frame.** The native build exports CELT's encoder, so `NativeCelt` now binds
  `celt_encoder_create_custom`, `celt_encode` and `celt_encoder_destroy` for the test's use. The viewer itself encodes
  nothing. *Reversed in step 3 (`1d1002e7b`):* the three imports moved to the test project's `CeltEncoder`, and
  `NativeCelt` binds the decoder alone. The test encodes four 440 Hz frames at entry 4 (44100 Hz, 1024 samples, 128 bytes each) and decodes them on
  the `_high` decoder. *Measured:* the correct mode gives 21 zero crossings at 5513 RMS, against 5657 encoded. Entry 3's
  mode decodes the same frames to 20 crossings at 1778 RMS, so the **level** tells the two modes apart, not the pitch.
  libcelt accepts the 1024-sample frame on either mode. Test: `Decode_AFrameEncodedAtEntry4_IsTheToneItCarried`.
- **R11: nits.** `VoiceDecoding.Frame` compares names with `OrdinalIgnoreCase`, with no per-packet allocation.
  `CeltVoiceDecoder.IsAvailable` now includes the `_high` mode's failure. `Idle`'s `now` default is gone. *Reversed in
  step 3 (`1d1002e7b`):* `IsAvailable` answers for the shared mode alone, and `_high` is asked per kind through
  `VoiceDecoding.Unavailable(VoiceKind.CeltHigh)`.

*Evidence classes:* R6 is read from the binary. R10 is a measurement on frames the native encoder wrote, not on demo
bytes. The rest is conformance on hand-built packets. Nothing was heard.

### Group C, voice: step 3, the ring (2026-12-12)

**Why the method changed (D269, at round 3).** Rounds 1 to 3 kept finding defects at one seam. The channel records were
driven by the host's packets, but the samples came from the plan's spurts. Each round's fixes sat on that seam:
resume and init rewinds wiped the records, a plan-to-host transition had no reslot, a plan start with no voice never
freed its held record, `_decoders` went stale after a clear, and the restart raced a decode in flight. The lead ruled on
2026-12-12: patching the seam is over, so remove it. The played path becomes the engine's state machine end to end, and
`VoicePlan` leaves it.

**The shape, as read above.** Per packet: `ProcessVoiceData`, then `Voice_GetChannel` / `Voice_AssignChannel`, then
`Voice_AddIncomingData`, which decodes the packet into the channel's ring. Per frame: `Voice_Idle` counts the pad down,
starts the sound at the crossing, and frees a starved channel. The mixer pulls the ring through `Voice_GetOutputData`
(`0x180057dc0`). It fades over `voice_fadeouttime`, and it sets the starved flag on an empty read, which does not move
the read pointer.

**The port.**

1. **`VoiceChannels` owns the rings and the decoders (Audio).** Each record holds a ring of decoded samples and its
   count. Each record also holds a decoder per kind and its `CAutoGain`. `Init` makes the decoders afresh, as
   `Voice_Init` does. `Voice_AssignChannel` resets the decoder and the gain, and reads `voice_scale`. Our decoders have
   no reset, so the reset is a fresh decoder (*interpolated*, filed in step 2). `Add(entity, body)` frames the packet by
   the codec in force, decodes it through the channel's decoder, runs the gain, and writes the ring. On overflow, the
   oldest unread samples are lost (`FUN_180016fd0`). A packet framed as nothing writes nothing and moves no pointer, but
   it still clears the starved flag, as each add does. `Read(channel, into)` is `Voice_GetOutputData`. It reads up to
   what is asked, fades the samples whose ring count is inside the fade window, and fills the rest with silence. When
   the ring is empty after the read, it sets the starved flag. The ring is at the codec's rate and holds
   `0xac44 / 2 × codec rate / output rate` samples. The engine resamples into a ring at the output rate (`+0xac60`,
   `+0xac68`), but the device resamples here (findings/31, item 3). Not ported: the underrun's copy of the last samples
   read (*ported in round 9*), and the resampler's 0.999 start and carry. *Corrected since:* for CELT and `steam` the ring is now at the
   init's rate and written through the engine's loop from the 0.999 carry ("step 3, the write loop ported", and the
   round 5 and 6 fixes); the paragraph above holds only for `vaudio_speex` (D288).
2. **The sink streams a voice (`IAudioSink.PlayStream` / `Feed`).** A started channel's sound is a stream voice. It goes
   through the same dynamic channel pick, steal and spatialisation as any start (B730, B731), and the presenter feeds it
   what each mixer pass reads from the ring. `AudioOutput` queues those samples as OpenAL buffers on both ear sources and
   deletes them as they are played. A stream voice ends only when it is silenced, as the engine's voice sound ends only
   at the channel's free. The first pass after a start reads `snd_mixahead` (0.1 s) ahead, as the mixer paints ahead of
   the device; later passes read what the mixer's clock advanced.
3. **The presenter runs the engine's order and nothing else.** Each pass on a frame the host covers does the following:
   the mixer's read since the last pass (`Read` per started channel, fed to its stream), each packet the host heard in
   `(last, tick]` through `cl_voice_filter`, its init and `Add`, then `Idle` once. A start makes the stream voice. A
   free silences it. `Speaking` is the records' started set (`VoiceStatus`). The overdrive counts the records in use.
   There is no spurt lookup, no `_byArrival`, no reslot, no hold, and no restart.

**Seek and jump: where the state lives, and the honest limit.** D270 says a seek draws the playthrough, and B928 says
engine state per frame comes from a stepper and checkpoints, never from f(tick). The voice state's input is already
host state: the landed host's `HudHeard` holds every packet and init it read, compressed, and `StateCopy` checkpoints
them with the host. The voice state itself (records, rings, decoders) cannot be: Core references no Audio, and the
decoders are native, so `StateCopy` cannot copy them. libcelt 0.11, Speex and Opus expose no state copy. So a landing
**steps** the state rather than restoring it. On the first pass the host covers after a jump, a step back, or a frame
it did not cover, the presenter frees every channel. It then runs the heard packets from the first tick the host still
holds (`HudHeard.CoveredAfter`) to the tick, silently, through `Add`, `Idle` and a read at demo time. That read is the
playthrough's mixer at 1x, which is D270's oracle. The channels, the pads, the rings and the speakers land where the
playthrough has them, **except** for what happened before the host's window:

- **Decoders reset at the window's start.** A frame codec's first frames after it decode from a fresh state, where the
  playthrough's decoder carried state from earlier packets. *Interpolated:* CELT and Speex converge within a few
  frames.
- **A channel assigned before the window** is assigned again by its first packet inside it, with a fresh pad. The
  playthrough would have it started, with the same speaker, and possibly on another slot.

Both are **group G's open item**: a checkpoint of the voice state at the host's checkpoints would need the native
decoders' state carried. The closest alternative is to keep each live channel's packets since its assignment in the host
and replay them on restore.

**What stays of `VoicePlan`.** One consumer is off the played path: the seek HUD's speaker replay
(`VguiHud.VoiceBefore`, through `VoicePresenter.SpeakingAt`). That replay is group G's (seek UI). It keeps the plan's
layout (`From`, `Build`, `PlaysOutBy`) until group G moves it to the stepped records. `Render`, the fade arithmetic on
a whole spurt, `KeptOffset`'s use on the played path, and every presenter path that reads spurts are deleted.

**Tests, red first.** *Conformance, Audio* (`VoiceChannelsConformanceTests`): an add decodes into the ring, and a read
returns exactly what was decoded. An empty read starves and moves nothing, so the next packet is read whole. The fade
scales the tail by `1 - k / (N - 1)`. A packet framed as nothing on a started record keeps the ring. An assign resets
the decoder. Overflow loses the oldest samples. *Presenter* (`VoicePresenterConformanceTests`, rewritten against the
records): a heard packet starts a stream at the pad's crossing, and its samples are the decoded packet's. A starve
silences it. A jump lands on the stepped records. A filter drops before assignment. *Output level:*
`CorpusVoicePlaybackTests` plays z1800 through the host's heard packets, the records and a recording sink, and asserts
that every stream carries speech.

#### What landed (2026-12-12)

The design above landed as written, with these details settled in the code:

- **The mixer's clock.** Each pass reads `floor(to × rate) − floor(from × rate)` samples of each channel, from mixer
  time, so no pass drifts. Mixer time is wall time, but it advances at most 0.1 s a pass (`MostMixedPerPass`). A long
  hitch therefore reads 0.1 s, not the whole gap, and the ring underruns rather than jumping. Below full speed, the
  channel underruns into silence and is not freed, because each packet clears the starved flag before the next
  `Voice_Idle`. That is the engine's behaviour, measured by the presenter test that plays at half speed.
- **The landing replays at 1x.** Frames with no channel in use are skipped to the frame before the next packet. Each
  replayed frame reads `Interval × rate` samples silently, adds its packets, and runs `Idle`. The streams of the
  channels started at the tick begin after the replay. A test lands a jump and compares the samples fed to a stream
  with the playthrough's: they agree (1900 = 1900).
- **A `cl_voice_filter` change no longer cuts voice.** Only a timeline change withdraws the presenter. A filter change
  re-plans the seek HUD's speakers and leaves the channels, as the engine's filter acts only on later packets.
- **OpenAL Soft paints about 64 frames past a starved stream's end.** The stream test reads its waiting level past
  128 frames for that reason. *Measured* through the loopback device.
- **A stream that runs dry is kept** and starts again at the next `Feed`, as the engine's voice sound waits on its ring.

**Group G's open items, from this step:**

1. The decoder state is not checkpointable, so a landing resets the decoders and reassigns any channel assigned before
   the host's window (above).
2. `SpeakingAt`, for the seek HUD, still reads the plan rather than the stepped records.
3. The steal reads a stream's `SamplesLeft` as fed minus dequeued minus the played part of the current buffer,
   interpolated. `CAudioSourceVoice`'s own count is not read.
4. The underrun's copy of the last samples read is not ported (step 1, above).

### Group C, voice: step 3 review, round 1 (2026-12-12)

**A stolen voice sound frees its channel.** *Read from the binary* (engine.dll x64). `VoiceSE_StartChannel`'s sound is
made by `FUN_18005a750`, which builds a `CAudioSourceVoice` (vtable `0x180362a50`, its channel at `+0x78`, a reference
count at `+0x7c`). Its `ReferenceAdd` (`0x18005a510`) increments the count. Its `ReferenceRemove` (`0x18005a520`)
decrements it and, at zero, calls the deleting destructor (`0x18005a3d0`). The destructor calls the free
(`0x1800578c0`) with its channel. The free empties the record, ends the sound through `VoiceSE_EndChannel`
(`FUN_18005a550`), and reports `VoiceStatus(ent, 0)`. So a steal, which deletes the channel's mixer and releases its
source, frees the voice channel and ends the speaker's speaking. *Interpolated:* the mixer holds the source's one
reference, as every other mixer holds its source's; the mixer's own release is not read here. Step 3 had kept the
stolen channel speaking and unread, pinned by a test with no citation. That was wrong. The presenter now frees the
channel at the next read, when the sink refuses the feed. Test: `Update_AStolenSound_FreesItsChannel`.

**The other fixes:**

- **The tick interval is the demo's on the played path.** `VoicePresenter.Interval` was set only when the seek HUD's
  plan landed, so the pads and a landing used 0.015 s until then, and for ever if the plan faulted. The viewer now sets
  it every pass from the timeline, and the presenter refuses a pass with no interval rather than padding by a default.
  A demo with no accepted `svc_ServerInfo` passes `DEFAULT_TICK_INTERVAL` (`const.h:31`), the host's own interval until
  one is accepted, as `PlaybackClock` already does.
- **A landing replays the mixer by the same floor clock as a pass.** At 22050 Hz a 0.015 s tick is 330.75 samples, and
  the replay read a whole 330 a frame, so the ring landed fuller than the playthrough's.
- **A landing takes the start's `snd_mixahead` read on the start's frame**, as playing does, and the stream starts with
  the last 0.1 s the replay read, which is what the playthrough's device still holds. Nothing more is read, so the ring
  is the playthrough's. A short spurt now frees on the playthrough's frame.
- **The inits read by the tick run** even when the host holds nothing before it.
- **A packet read while `voice_enable` is 0 never plays**: `ProcessVoiceData` drops it, so the span is passed rather
  than left for a landing to replay.
- **A rejected frame is counted** (`VoiceChannels.RejectedFrames`) and logged.
- **The ring's rate ceiling is pinned** by `Add_ALaterPacketAtAnotherRate_IsWrittenAtTheRingsRate`.
- **The corpus pins the first stream exactly**: z1800's first voice stream is entity 1 at tick 18796, channel 8.
- **Three tests that could not fail were deleted**: `PadTicks_AnyInterval_AgreesWithIdle` (a tautology),
  `Construct_ByQuality_TakesThatModeTableEntry` (the tone test already proves the mode), and
  `EngineChannel_ForTheThirdSlot_IsTen` (the presenter's channel-8 test covers the mapping).

**What a landing costs, measured.** *Measured on the corpus* with the `voice-land` probe on z1800, 20 jumps, warm. A
landing over the seek HUD's window (800 ticks) took 7.86 ms at worst before this round (measured, `voice-land` probe), and a landing over the whole
file took 61 to 115 ms (measured, `voice-land` probe). Two changes brought them down:

1. **A landing decodes only at the tick.** The replay runs the ring by sample counts and keeps each packet since the
   assignment. At the tick, `VoiceChannels.Settle` decodes them. Alone this barely helped (worst 3.22 ms on the window,
   the whole file unchanged; measured, `voice-land` probe).
2. **The ring writes and takes in block copies**, not sample by sample. The fade scales only samples read while the ring
   holds `N` or fewer, so a read takes `Count - N` whole and fades the rest.

After both, with the settle decoding only the last packets that covered the ring: the window's worst landing was 1.03 ms
(0.5 to 0.74 ms typical), and the whole file's 28.37 ms (measured, `voice-land` probe).

**That settle was a divergence, and it is gone.** It started the decoder and `CAutoGain` fresh at the suffix, so the
first samples could differ from the playthrough's. A seek to a tick must equal playing to it (D270). *Read from the
binary* (engine.dll x64): the decoder's state begins only at `Voice_AssignChannel` (`0x180057350`). For a free record it
calls the decoder's vtable `+0x28` (its `ResetState`, on the decoder at record `+0xac70`) and `CAutoGain::Reset`
(`FUN_1800591d0`, block 128 with `voice_maxgain`, `voice_avggain`, `voice_scale`). `Voice_AddIncomingData`
(`0x180056eb0`) only decodes (vtable `+0x20`) and gains (`FUN_180058fe0`) packet by packet; it resets nothing. A freed
channel's next packet is a new assignment, so a talk spurt after a starve also resets. `Voice_Init` makes all five
decoders afresh and frees every record. So `Settle` now decodes every packet since the assignment, and gains each one
as it is decoded, as the playthrough does. It writes only the last `Count + lead` samples. Test:
`Settle_AMidSpurtSuffix_EqualsThePlaythroughsSamples`. A decoder that restarts at each packet reddens it, and so does a
gain that is not the channel's.

**The exact route costs more than 1 ms.** Two runs of `voice-land z1800 20`, warm (measured, `voice-land` probe):

| | worst, host's window | worst, whole file |
|---|---|---|
| run 1 | 16.66 ms (settle 15.37) | 66.69 ms (settle 17.06) |
| run 2 | 3.59 ms (settle 2.59) | 55.62 ms (settle 23.84) |

The worst is the jump to 46039. There a spurt is in progress at the tick, and the settle decodes it from its
assignment, up to 73 packets on the window. Every other jump settles nothing (0.00 ms). Without a spurt in progress, the
replay is all of the cost: at most 1.71 ms for 75 packets (jump to 31651), against 1.03 ms before. That replay is what
took the earlier 1.03 ms worst. Exactness was not traded for time. The two runs differ by a factor of four on the same
jump, so a single run's worst is noise-dominated.

### Group C, voice: step 3 review, round 2 (2026-12-12)

**The landing reconstructed the device, and that was the wrong shape.** It replayed the ring by counts in a parallel
`Replay`, then rebuilt what the device held from a lead count (`Settle`'s lead slice, `_leads`). Four reviewers found
forms of the same fault. The lead was not faded, though `Voice_GetOutputData` fades a read while the ring holds `N` or
fewer, which the defaults make normal. The pads of silence a read hands on were missing. A short start was made longer.
An overflow after a read put the lead in the wrong place. A state machine is ported as a state machine
(`docs/memory/a-state-machine-is-ported-as-a-state-machine.md`), and a seek draws the playthrough (D270).

**Now the landing runs the playthrough's own steps.** `VoicePresenter.Step` is one pass: the mixer's read (`Mix`), the
span's packets (`Hear`), `Voice_Idle` (`Idle`), and the starts and steals inside them. The played path calls it once a
pass. A landing calls it once a frame at 1x, from the first frame the host covers to the tick, into a device that keeps
what it is handed (`Tape`). Each channel sounding at the tick then starts with what the playthrough's device still
holds: everything it was handed after what it has played, which is what the mixer read since the start. `Settle`,
`Deferred`, `_leads`, `Lead`, `Replay` and `ReadSilently` are gone. Every packet is decoded as it is replayed, so the
decoder and the gain carry their state from the assignment by construction. Test:
`Update_AJump_StartsWithWhatThePlaythroughsDeviceHolds`, which compares the landed start sample for sample against the
playthrough's own handed samples, then the next read and the ring. It uses a counting decoder, the engine's fade, a tick
inside the fade before a spurt's end, and an overflowing stream.

**The tape grants every start, so a steal does not replay.** *Not ported, and named:* a voice's sound is stolen only by
another sound's start, which the landing does not replay. The playthrough frees a stolen channel at its next read, and
the next packet assigns it afresh with a new pad and decoder. A landing after such a steal keeps the channel. Closing it
needs the sound presenter's landing and the voice landing to replay into one device, which is group G's.

**A channel started on nothing now starts.** *Read from the binary:* `Voice_Idle` (`0x180058090`), for each record
whose pad crosses zero, calls `VoiceSE_StartChannel` (`FUN_18005a670`) and `VoiceStatus(ent, 1)` whatever the ring
holds. The presenter returned when the start's read was empty, so the channel was never read, never starved, never
freed, its speaker stuck speaking. Now the sound starts on nothing, the next read starves it, and the `Voice_Idle` after
frees it. `AudioOutput` refused an empty start (`Unplayable`); a stream may now start empty, queued with no samples, and
its first feed starts it. Tests: `Update_APacketAKnownCodecFramesAsNothing_StartsOnNothingAndIsFreedAfter`,
`PlayStream_AnEmptyFirstRead_StartsAndTakesReads`.

**A start the device refuses keeps its channel.** *Interpolated:* with no mixer for the source, nothing calls
`Voice_GetOutputData` on the channel, so it is never starved and `Voice_Idle` keeps it speaking until a `Voice_Deinit`.
`S_StartSound`'s failure path is not read here. The presenter already did this; it now says why.

**The span voice was off for stays dropped.** `ProcessVoiceData` drops a packet read while `voice_enable` is 0. A
landing that followed re-enabling without a jump (the host's first covered frame after one it did not cover) replayed
from the host's first packet, the dropped ones too. It now starts after the last tick voice was off for. A jump or step
back clears that, since it lands on the playthrough with voice on. Test:
`Update_ALandingRightAfterVoiceComesOn_ReplaysNothingReadWhileOff`.

**The other fixes:**

- **One interval.** `VoicePlan.From` was handed the raw `IntervalPerTick` while the channels had the
  `DEFAULT_TICK_INTERVAL` fallback; both now take `ViewerPresenter.VoiceInterval`.
- **Rejected frames are counted on the played path only**, so a landing's replay does not count them again, and the
  warning is logged once a demo.
- **The probe reports the presenter's own numbers**: the packets the replay handed on and its time
  (`VoicePresenter.LastLanding`), not a recount from the heard list (B243), and both columns are timed warm.
- **Tests restored for live code** deleted last round: `VoicePlan.PadTicks` at three intervals, the channels `8 + index`
  at three speakers, and the CELT frame size by decoding a frame at each quality.

**What the stepped landing costs.** Two runs of `voice-land z1800 20`, both columns warm (measured, `voice-land` probe):

| | worst, host's window | worst, whole file |
|---|---|---|
| run 1 | 32.48 ms (jump to 46039, 73 packets) | 55.47 ms (jump to 43161, 529 packets) |
| run 2 | 5.91 ms (jump to 31651, 75 packets) | 53.59 ms (jump to 43161, 529 packets) |

The replay is the whole cost: starting the sounds after it is under 0.1 ms on every jump. Run 2 put the jump to 46039 at
4.04 ms against run 1's 32.48 on the same 73 packets, so run 1's figure is noise. Every packet is decoded as it is
replayed. Round 1's first figure, 7.86 ms, also decoded every packet in the window. So the window's cost sits where
decoding every packet put it, above the 1 ms bar. Exactness is not traded for it. *Interpolated:* the decode is most
of the replay; the split between decode and the rest of a step is not timed.

### Group C, voice: step 3 review, round 3 (2026-12-12)

**A channel started on nothing never started on the device.** Round 2's empty start built its sound at the ring's rate,
and a channel no packet had framed a sample for had no rate yet: 0. `AudioOutput.Start` refuses a rate of 0
(`Unplayable`), so the real device refused the start that the landing's tape had granted. The speaker stayed stuck
speaking, and the landing diverged from the playthrough.

*Read from the binary:* the engine's source never takes its rate from a packet. `FUN_18005a750` creates the
`CAudioSourceVoice`, and its rate is `FUN_180058e80`, which is `FUN_18021eaa0(DAT_1804611bc)`. `DAT_1804611bc` is the
output rate `Voice_Init` (`0x180058700`) set: the init's rate, or 44100 for `steam` with no rate. The port's ring is at
the codec's rate, fixed once an assignment by its first packet. A channel whose ring still has no rate when its pad
crosses zero now takes the init codec's decode rate (Speex 8000, CELT 22050, CELT high 44100), or `steam`'s output
rate. *Interpolated, and corrected in round 4:* those three codec rates are this port's decoders' rates, not a value
the engine was read to use. The engine's ring is at `DAT_1804611bc` for every codec. Tests: `Idle_AChannelStartingOnNothing_HasTheInitsRate` at each codec, and
`PlayStream_AVoiceChannelStartingOnNothing_StartsOnTheDevice` through the loopback device. The second test's control
is the same empty start at rate 0, which the device refuses.

*Ceiling, named:* a ring's rate is pinned once it is set. A `steam` channel that starts on nothing at 44100, then gets a
SILK or Opus packet at another rate, has that packet written at 44100. That is the same pinned ceiling a later packet
at another rate had before.

**A feed is buffered at the start's rate, confirmed.** `AudioOutput.Feed` builds each chunk at
`found.Sound.SampleRate`, the rate of the sound the stream started with (`AudioOutput.cs`, the `chunk` in `Feed`), and
not at the feed's own rate. Since the ring's rate is fixed for the assignment, every feed of a stream is at its start's
rate, so this loses nothing.

**The tape refuses what the device refuses, by one check.** `AudioOutput.Startable` holds the device's refusal before
any channel is weighed (a rate, channels, and samples unless it streams). `AudioOutput.Start` and the landing's tape
both call it, and so does the tests' recording device.

**The tape also grants what the device can refuse for want of a channel or a source.** *Not ported, and named, beside
the steal (round 2):* the real device can refuse a start as `NoDynamicChannel` or `NoSource` when the other sounds hold
every channel. Those sounds' starts are the sound presenter's, which the landing does not replay. So a landing grants a
start that the playthrough's device refused. This is group G's, with the steal: both need the two landings to replay
into one device.

**The other fixes:**

- **A landing with no heard list reports nothing**: `LastLanding` is now `(0, 0)`, not the previous landing's numbers.
- **The tape keeps one buffer a voice** of the start's length, with the newest feed shifted in, not every sample fed.
- **"Counted on the played path only" has a test**, `Update_AJumpReplayingRejectedFrames_CountsThemOnlyAsPlayed`. The
  test decoder returned the samples it wrote, where the contract is the frames it rejected
  (`IVoiceStreamDecoder.Decode`). It now returns a set count, 0 by default.

### Group C, voice: step 3 review, round 4 (2026-12-12): the ring's rate, read

The review asked for the ring to be at the init's rate, with each packet resampled from its codec's rate into it. The
read below shows the engine does not resample from a codec's rate at all. So that port waits on a read of the codec
plugins, and this round changes no code for it. *Read from the binary* unless marked otherwise:

- **The ring's rate is the init's.** `Voice_Init` (`0x180058700`) sets `DAT_1804611bc` to the init's rate. For `steam`
  with a rate of 0 it sets 44100 (`0xac44`) instead. `ProcessVoiceInit` (`0x1801fa2b0`) passes the message's field at
  offset 300 as that rate. For a non-`steam` codec with a rate of 0, `DAT_1804611bc` is 0.
- **`Voice_AddIncomingData` (`0x180056eb0`) steps through the decoded samples at `r / DAT_1804611bc`.** Here `r` is
  `DAT_1804611bc`, passed through `FUN_18021eaa0`: `divsd xmm7, xmm0` at `0x18005708b`. So the step is exactly 1, and
  it is not the codec's rate over the ring's. Each output sample is linear between `s[floor p]` and `s[floor p + 1]`,
  truncated to a short (`cvttsd2si` at `0x180057117`). The loop runs while `p < n - 1`, a strict `comisd` at
  `0x18005708f` and `0x180057129`. The fraction left over is carried at record `+0xac60` (`0x18005718c`). With a step of
  1, a packet of `n` samples writes `n - 1`. *Corrected in round 5 of review:* this read assumed a carry of 0, so that
  the last sample is dropped. `Voice_AssignChannel` starts the carry at 0.999 (see "Speex against the old 32-bit
  client" and the round 5 fixes below), so it is the first sample that is effectively dropped.
- **Steam's decompress is asked for the ring's rate.** `DecompressVoice`, vtable `+0x58`, gets `r` as its rate, so
  Steam resamples SILK and Opus itself. A non-`steam` codec's plugin output (vtable `+0x20`) is taken as if it were at
  the ring's rate.
- **`FUN_18021eaa0` makes the rate 11025 when the byte at `DAT_18047c9ed` is set.** That byte is at `+0x13d` of the
  object at `0x18047c8b0`. `FUN_18021f580` sets it to 1: it opens a file, starts `Voice_RecordStart` (`0x180058b00`) on
  that path, and calls `FUN_180057960`. `FUN_18021f750` clears it, after `Voice_RecordStop` (`FUN_180058cf0`). So the
  byte is a client-side voice recording to a file. A demo played back never sets it, so the 11025 branch cannot be
  reached from the viewer.
- **With a ring rate of 0** (non-`steam`, no rate in the init), the step is 0/0, a NaN. The loop writes `s[0]`, then
  `p` is a NaN and every later comparison fails. The carry stored is a NaN too, so later packets write nothing.
  *Arithmetic*, from the bytes above.

*Open, and the reason this round stops:* what rate the `vaudio_speex` and `vaudio_celt` plugins decode at. This port's
decoders run at 8000 (Speex) and 22050 (CELT). Our reader leaves a legacy init's rate empty (`NetMessageReader`, its
comment: "22050 for celt, 11025 otherwise"), where the engine's reader fills it in. If the engine fills in 11025 for
Speex and the plugin decodes at 8000, the engine plays Speex at 11025. That would be 1.38 times fast, unless the plugin
itself resamples. Also not read: how a `vaudio_speex` init carrying a Steam payload (B441) reaches Steam's decoder,
since the non-`steam` path above hands it to the plugin. Both need `vaudio_speex.dll` and `vaudio_celt.dll` read.

**The other fixes:** the rejected-frames test now also asserts the channels' own count after the jump: 4, the
control that the landing decoded both packets again. `Update_ALandingWithNoHeardListAfterOneWithPackets_ReportsNothing`
tests the `(0, 0)` branch.

### Group C, voice: step 3 review, round 5 (2026-12-12): which build, and what the plugins say

**Which build every address in this finding belongs to.** All the `engine.dll` addresses in this finding, rounds 1 to
4 included, were read in the Ghidra program `engine.dll`. Its PE `TimeDateStamp` is `0x6A0CF620`, from 2026-05-19
(`docs/memory/an-engine-address-belongs-to-one-build.md`). TF2 updated on 2026-12-12 to `PatchVersion=11336148`. The new
`bin/x64/engine.dll` has `TimeDateStamp` `0x6B1C58E9` (2026-12-11 20:11 UTC). A copy of it is under
`D:\ghidra-proj\build-11336148`. The new build was checked against the old bytes (*measured*, a byte comparison):

- **`Voice_Init`** (old `0x180058700`) is in the new file at file offset `0x59a10`. Of its 928 bytes, 107 differ, in 56
  runs, none longer than 3 bytes: only the RIP-relative and call displacements moved. The code is the same.
- **`Voice_AddIncomingData`'s write loop** was recompiled. Its bytes are not found, so it was read again by hand from
  the new file, at file offset `0x58370` onward. The floor of `p` is now a call, where it used to be inlined as
  `cvttsd2si` with a `movmskpd` sign fix. Other registers are used. The arithmetic is unchanged:
  - the step is `movd xmm8, [rsp+0x40]` over the output rate, by `divsd`;
  - the bound is `lea eax, [rsi-1]`, with a strict `comisd` and `jb` back;
  - each sample is `(p - floor p) × (s[i+1] - s[i]) + s[i]`, truncated by `cvttsd2si` and written 2 bytes at a time;
  - the carry `p - floor p` is stored at record `+0xac60`, and the byte store at `+0xac68` is still there.
- **The 11025 override and its byte** are both still there. The `jz` / `mov dword [rcx], 0x2b11` / `ret` body is at file
  offset `0x222017`. The `+0x13d` set to 1 is at `0x222bce` and the clear to 0 at `0x222cde`.

**How the engine picks the decoder: by the codec's name, not the payload.** *Read from the binary* (the May build, its
bytes unchanged as above). `Voice_Init` sets `DAT_18051ee50` to "the name is `steam`" (`DAT_18051ee50 = iVar6 == 0`).
`Voice_AddIncomingData` takes Steam's `DecompressVoice` only when that byte is set. For any other name it calls the
plugin `Voice_Init` loaded by that name (`FUN_180191390`: the filesystem's `LoadModule`). So a `vaudio_speex` init
whose packets carry a Steam payload with SILK inside (B441) is not decoded as SILK by the engine. It goes to the Speex
plugin.

**The 64-bit client cannot load the Speex plugin.** `bin/x64` ships `vaudio_celt.dll` and `vaudio_minimp3.dll`, and no
`vaudio_speex.dll`. `bin/` has a 32-bit `vaudio_speex.dll` (318,104 bytes, 2026-12-09), which a 64-bit process cannot
load. This was already measured on the live client: `vaudio_speex` printed "Unable to load voice codec 'vaudio_speex'.
Voice disabled." (`docs/measurements/2026-10-28-era-specimens-v2-plan.md`, and findings/06, "The 64-bit client ships no
`vaudio_speex.dll`"). On that failure `Voice_Init` deinits and returns, so no channel has a decoder. Every later packet
is dropped before any decode.

**So in today's TF2, a `vaudio_speex` demo has no voice at all.** That covers every 2007 to 2013 era specimen, and every
B441 demo that carries SILK. Parity would silence them. Findings/06 names decoding Speex as this project's founding
argument: it "reads voice the live game no longer can". So parity here would remove a feature, which D246 says goes to
the owner before any code. This round stops there. The questions only the owner can answer:

1. Does Speex voice stay as an addition above the engine? It would go in `docs/ABOVE-VALVE.md` with a test.
2. If it stays, what reference does it follow, since the live client gives none? The 32-bit client's `vaudio_speex.dll`
   could give its decode rate.

**CELT, from the plugin.** The new `bin/x64/vaudio_celt.dll` (`TimeDateStamp` `0x6B162769`, 2026-12-07) differs from
the copy read in August (`0x6A0CF5DD`, under `D:\ghidra-proj\celt-analysis`). It still holds 22050 three times at a
12-byte stride (file offsets `0x3c214`, `0x3c220`, `0x3c22c`). That is the shape of findings/02's mode table, whose
`{22050, 512, 64}` entry is quality 3. *Measured* (a byte search), not decompiled again. A CELT init in the corpus
carries 22050, so for CELT the ring's rate, the plugin's rate and the init's rate are all the same. That leaves the write
loop as CELT's only divergence: `n - 1` samples a packet.

### Group C, voice: step 3, the write loop ported for CELT and `steam` (2026-12-12)

The engine's write, as read in rounds 4 and 5, is now `VoiceChannels.Stepped`. Starting from the carried position `p`,
and while `p < n - 1`, it writes the sample linear between `s[floor p]` and `s[floor p + 1]`, truncated to a short. Then
`p` grows by the step. The fraction left over is carried in the record, as the engine carries it at `+0xac60`. The
step is `FUN_18021eaa0(rate) / rate`: 1 in playback, and a NaN at a rate of 0. *Corrected in round 5 of review:* this
port started the carry at 0. The engine starts it at 0.999, and the resample below now runs across packets. See "the
round 5 fixes" below. Under every init but `vaudio_speex`:

- **The ring is at the init's rate** (`DAT_1804611bc`). For `steam` with no rate that is 44100, and an init carrying
  0 gives 0. Its length is always `0xac44` bytes. This replaces the old per-packet rate, which the ring took from its
  first packet.
- **CELT is written raw at that rate.** The plugin decodes at the mode's rate, which is the init's 22050 on every CELT
  specimen.
- **SILK and Opus under `steam` are resampled to the ring's rate first.** *Interpolated, and named in the code:*
  Steam's `DecompressVoice` does this itself, by a method that is closed. Here it is the same linear stepping from each
  packet's start, at codec rate over ring rate. Then the engine's step of 1 writes `n - 1` of the result.
- **A ring rate of 0** writes a packet's first sample, then carries a NaN, so nothing later is written.
- **An init carrying no rate** (a legacy quality) takes the codec's rate. The engine's reader fills one in, and that
  fill is not read yet.

**`vaudio_speex` keeps its old path, pending the owner** (round 5): the ring at the codec's rate, every sample
written. The HUD plan (`VoicePlan`) still lays out spurts on the old arithmetic. That is group G's. *Corrected in
round 5 of review:* the plan is ported in this branch after all (D261: a filed part is not split off).

Tests: `Add_TwoCeltPackets_WriteEachButItsLastSample` (exact values),
`Add_AtARingRateOfZero_WritesTheFirstSampleThenNothing`, `Add_AnOpusPacketUnderSteamWithNoRate_IsWrittenAt44100`
(880 of 480 at 24 kHz), and `Add_PacketsAtTwoRatesUnderSteam_AreBothWrittenAtTheInitsRate`, which replaces the pinned
ceiling.

**The corpus control** (*measured*, the `voice-written` probe with the native decoders; "framed" is what the old path
wrote):

| demo | init | packets | framed | written |
|---|---|---|---|---|
| `z1800` | `vaudio_celt` 22050 | 806, four speakers | 555,520 | 554,714 (framed less one a packet, every speaker) |
| `tf2-live-build11138802-spec-pov` | `vaudio_celt` 22050 | 79 | 54,272 | 54,193 |
| `tf2-2011-build4604-spec-pov` | `vaudio_speex`, no rate | 88 | 32,480 | 32,480 (unchanged, as intended) |

No gcor demo carries `steam` voice. The live specimen was recorded with `sv_voicecodec vaudio_celt`, so the `steam`
path is held by the synthetic tests alone.

### Group C, voice: Speex against the old 32-bit client (2026-12-12)

**The owner's answer** to round 5's question, verbatim: *"I mean thats technically still parity with old clients.
parity with old clients is still parity, but I need to know the difference between what we are doing and what old 32
bit tf2 did"*. So Speex voice follows the old 32-bit client, and it gets no `docs/ABOVE-VALVE.md` entry. This round is
read-only: it reads that client and lists every difference, and it ports nothing.

**The builds read.** Both were read in the Ghidra MCP server, and the addresses belong to these builds only:

- **`engine-2011.dll`**: the 32-bit `engine.dll` of June 2011, build 4604, in Ghidra project `tf2engine2011`. It is the
  era of the Speex specimen `tf2-2011-build4604-spec-pov`, so it is the client that played that demo.
- **`vaudio_speex-live-x86.dll`**: today's 32-bit `bin/vaudio_speex.dll` (318,104 bytes, 2026-12-09), in project
  `tf2vaudiospeex32`. *Interpolated:* this shipped plugin is taken to decode as the 2011 one did. The Speex bitstream is
  fixed, and the plugin's `VoiceCodec_Frame` wrapper is too thin to have changed in any way that matters (see below).
  The 2011 plugin itself was not read.

**What was read** (*read from the binary* unless marked otherwise):

- **The plugin decodes at 8000 Hz nominal, 160 samples a frame, and does no resampling.**
  - `VoiceEncoder_Speex::Init` (`0x10012040`) picks narrowband mode (`0x10036d40`). It sets `SPEEX_SET_SAMPLING_RATE`
    to 8000 and `SPEEX_SET_ENH` to 1 on the decoder. The raw frame is `0x140` bytes, which is 160 samples.
  - The engine quality maps to bytes a frame and a Speex quality: 2 gives 15 bytes and quality 2, 3 gives 20 and 4,
    4 gives 28 and 6, and 5 gives 38 and 8. Any other quality gives 6 and 0.
  - `DecodeFrame` (`0x10011ea0`) is `speex_bits_read_from`, then the float `speex_decode` into 160 floats. Each float
    goes to a short by `CVTTSS2SI` (truncation), and the low 16 bits are stored. There is no clamp and no gain.
  - `VoiceCodec_Frame::Decompress` (`0x10011c80`, vtable `0x100281a8` slot 4) decodes whole frames while a full frame
    is left. A partial tail is dropped. It returns the number of samples.
- **The 2011 engine plays every voice at 11025 Hz.** Its one wave format is static at `0x10387e30`: PCM, mono,
  `nSamplesPerSec` `0x2b11` (11025), 16-bit. `FUN_101c2680` can only force that same 11025. `Voice_Init`
  (`0x101abc50`) takes a codec name and no rate. It opens capture at that 11025, and calls the codec's `Init(4)`.
- **So Speex in 2011 was 11025 Hz on both ends.** The microphone captured at 11025, and 160-sample frames went through
  a narrowband codec that is nominally 8 kHz. Each decoded 160 samples were written back at 11025 with no resampling.
  The "8000" is a label inside the codec, not the rate anyone heard. (*Arithmetic:* capture rate = playback rate =
  11025, and the step below is 1.)
- **`Voice_AddIncomingData`** (`0x101ac100`):
  - It decodes by the frame codec, unless `sv_use_steam_voice` is in force (`DAT_10387e42`, set each frame in
    `Voice_Idle` `0x101ac390`). In that case the whole payload goes to Steam's `DecompressVoice` (vtable `+0x2c`), with
    the arguments `(data, length, buffer, 0x5800, &written)` and no rate.
  - Then AutoGain (`0x101ac680`).
  - Then the write `FUN_101aa250`, with step = `DAT_10387e34` × `9.070294784580499e-05`. That constant is 1/11025, so
    the step is exactly 1.
  - The write loop has the x64 shape: it runs while `p < n - 1` (`fcomi` and `jc`). Each sample is
    `frac × (s1 - s0) + s0`, truncated by `_ftol`, and the carry `p - floor p` is kept at record `+0x5640`. **So the old
    engine also writes `n - 1` samples a packet.**
- **The carry starts at 0.999, not 0, in both engines.** The 2011 channel assign (`FUN_101aa5e0`) calls the record
  reset `FUN_101aa3f0`. That reset stores the double `0x3feff7ced916872b` (0.999) at `+0x5640`, clears the last-sample
  word at `+0x5648`, and stores 0.2f at `+0x564c`. The x64 build does the same at its carry `+0xac60`, in
  `FUN_180057350` at `0x180057451` and in `FUN_180055600` at `0x180055840` (the stores to `+0xac60`; round 6 corrected
  `0x18005743f` and `0x180055836`, which are the `mov rax, imm64` loads of the constant just before them).
  - With a step of 1 the carry stays 0.999, and the count stays `n - 1`. Each written sample is
    `0.001 × s[i] + 0.999 × s[i + 1]`, so the written stream begins at `s[1]` rather than `s[0]`.
  - **This also applies to the CELT and `steam` path that 150e6f017 ported.** That port starts the carry at 0.
- **AutoGain matches ours.**
  - Reset (`0x101ac620`): the block is `0x80`, and the gains are `voice_maxgain`, `voice_avggain` and `voice_scale`,
    as passed by `FUN_101aa3f0`. The current and next gains are 1.0, and the fixed gain is `0x80`.
  - The per-block update has the same float order as `VoiceAutoGain.Process`, with a truncating `CVTTSS2SI`.
- **No `voice_buffer_ms`: the jitter pad is a fixed 0.2 seconds.** The 2011 binary has no such string. The 0.2f at
  `+0x564c` is a per-channel timer. `Voice_Idle` subtracts the frame time from it, and when it crosses 0 it starts the
  channel (`FUN_101adc50`).
- **The fade window is in 11025-Hz samples.** `Voice_Idle` sets `DAT_10387e44 = max(2, (int)(voice_fadeouttime ×
  11025.0))` and `DAT_10387e48 = 1 / (N - 1)`. The 11025 is a constant there, not the record's rate.

**The difference table.** "Ours" means `fix/d283-group-c-voice` at `150e6f017`.

| behaviour | old 32-bit TF2 (build 4604 engine; today's x86 plugin) | ours now | same? | audible effect |
|---|---|---|---|---|
| Speex decode rate | 160 samples a frame, nominally 8000; `Init` `0x10012040` | 160 samples, `SpeexVoiceDecoder.SampleRate = 8000` (`SpeexVoiceDecoder.cs:30`) | same decode | none by itself |
| **rate Speex is played at** | **11025**: static format `0x10387e30`, step 1 in `0x101ac100` | **8000**: the ring is at the codec's rate (`VoiceChannels.cs:258`) | **different** | **large.** Ours plays every Speex voice 11025/8000 = 1.378 times too slow, about 5.5 semitones low, and each spurt lasts 38% longer. Old TF2 played it at the speed and pitch it was spoken. |
| samples written a packet | `n - 1` (`FUN_101aa250`, bound `p < n - 1`) | `n`, every sample (`VoiceChannels.cs:258-259`) | different | one sample lost a packet, 1/11025 s; not audible by itself |
| carry at channel start | 0.999 (`FUN_101aa3f0`; x64 `0x180057451`) | 0, on every codec (since round 5, `VoiceChannels.AssignCarry` in `VoiceRingWrite`) | different | a one-sample shift a channel; not audible. *Since the round 5 fixes:* 0.999 for CELT and `steam`; the Speex path writes raw and has no carry. |
| float to short | `CVTTSS2SI` truncation, low 16 bits kept, no clamp (`0x10011ea0`) | `speex_decode_int` in a `FLOATING_POINT` libspeex 1.2.1 (`SpeexVoiceDecoder.cs`, `tools/native-audio/build.ps1:70`); *not re-read this round:* libspeex rounds and clamps there | different | at most 1 LSB a sample, except at overflow, where Valve wraps and we clamp. Inaudible except as a click on a clipped peak. |
| perceptual enhancement | `SPEEX_SET_ENH` = 1 | libspeex's decoder default; *not re-read:* on | same, pending a read | none expected |
| frame slicing | whole frames of the quality's bytes, the tail dropped (`0x10011c80`); `Init(4)` gives 28 bytes | whole 28-byte frames, the remainder dropped (`VoiceDecoding.cs:49`, `:81`, `:234`) | same | none |
| AutoGain | block 128, `voice_maxgain`, `voice_avggain`, `voice_scale` (`0x101ac620`, `0x101ac680`) | `VoiceAutoGain` | same | none |
| jitter pad before the channel starts | fixed 0.2 seconds (`+0x564c`, `Voice_Idle` `0x101ac390`); no `voice_buffer_ms` | `voice_buffer_ms`, default 100 ms (`VoiceChannels.cs:61`, `:461`, `:504`), the x64 rule | different | the old client starts each spurt 0.1 seconds later than ours |
| fade window | `max(2, voice_fadeouttime × 11025)` samples, a constant rate (`0x101ac390`) | `max(2, record.Rate × voice_fadeouttime)` (`VoiceChannels.cs:347`), so 8000 × for Speex | different in samples | the same 0.1 seconds once the ring is at 11025; today it is 800 samples at the wrong speed |
| ring capacity | *interpolated from the record layout:* about `0x562c` bytes between `+0x14` and `+0x5640`, so about 11025 samples, 1 second. *Read in round 8:* `FUN_102ad070` makes each of the five rings with `FUN_101748a0(0x5622)`, exactly 11025 samples | `Capacity(8000, 8000)` = 22050 samples (`VoiceChannels.cs:67`) | different, *interpolated* | only when a speaker overruns 1 second of backlog |
| B441: a `vaudio_speex` init carrying Steam SILK | not chosen by the payload. Under `sv_use_steam_voice` everything goes to Steam's `DecompressVoice` with no rate argument (`0x101ac100`), then 11025 with step 1. Without it, the Speex plugin decodes the bytes as Speex frames. *Published, not read here:* the old Steamworks `DecompressVoice` output 11025 Hz. | chosen by the payload's CRC32 shape (`VoiceDecoding.cs:65-67`); SILK decoded at 16000, the ring at 16000 (`VoiceChannels.cs:258`) | different route; *interpolated* same speed | SILK at 16000 played at 16000 is the right speed and pitch. Old TF2 with Steam voice enabled heard it at 11025 (narrower band). With it disabled, it heard Speex decoded from SILK bytes: noise. Which flag each B441 demo was recorded under is not known from the demo. |

**Not read in this round:**

- The 2011 mixer's read side: `CAudioSourceVoice`, `snd_mixahead`, and the starved-channel timeout. `snd_mixahead`
  exists as a string (`0x102f69ec`). Its reads were not followed.
- The 2011 plugin itself. Today's x86 plugin stands in for it, as interpolated above.
- The default of 2011's `voice_fadeouttime`.
- libspeex 1.2.1's `speex_decode_int` rounding, which is from memory and not re-read here.

**Not ported, as the lead asked.** The row that matters is the playback rate. The rest are one-sample or one-LSB
effects, plus the start-delay difference of 0.1 seconds.

**Ported in round 8, after the owner's picks (D288 addendum).** Every row of the table above now reads "same" except
B441's, which is kept above Valve. *Read from the binary* before the port, beyond what the table already cites:

- **The 2011 `Voice_GetOutputData`** is `FUN_101aa470` (the "Voice - mixed" string at `0x102f8ce0` is used at
  `0x101aa5ba`). It matches the x64 `0x180057dc0`, statement for statement: the read is capped at what was asked and at
  the caller's buffer, the fade runs over the last `N` from `DAT_10387e44` and `DAT_10387e48`, a short read is padded by
  repeating the samples just read and then by silence, and an empty ring sets the starved byte (`+0x564a` of the
  record). So one `VoiceChannels.Read` serves both clients, and only `N` differs: it is counted at the ring's rate,
  which is now 11025 for Speex. *Corrected in round 9:* the padding copy was not yet in `Read` when this was written,
  as item 1 of step 3 says; round 9 ports it (below).
- **The ring write** `FUN_10174810` drops the oldest on overflow (`count = size`, `read = write`), as x64's does.
- **Not ported, because nothing reads it:** the record reset clears a last-sample word at `+0x5648`, and
  `Voice_AddIncomingData` stores `(short)*(char *)(buf + n)` there. See the trace below.

**The `+0x5648` word is written and never read** (*read*, build 4604 `engine.dll`, every access found):

| address | function | access |
|---|---|---|
| `0x101aa424` | `FUN_101aa3f0`, the record reset | `mov word [ESI+0x5648], 0` |
| `0x101ac27a` | `FUN_101ac100`, `Voice_AddIncomingData` | `mov word [EDI+0x5648], AX` |

The search for a reader, and its control:

- An operand search for `0x564` across the whole program finds only `+0x5640` (the carry), `+0x564a` (the starved
  byte) and `+0x564c` (the pad), in the voice functions, besides the two writes above. Those three hits are the
  control: the search does find the record's fields that are read.
- The only cross-reference to the absolute address `0x105b6d78` (record 0's word) is the write at `0x101ac27a`.
- An operand search for `0x105b6d7` finds only `0x101ac47a` (`mov ESI, 0x105b6d7c`, the pad, in `Voice_Idle`).
  `Voice_Idle` (`FUN_101ac390`) then reads its fields at `-0x564c`, `-0x2`, `+0x38`, `+0x3c` and `+0x40` from that
  pointer. A read of the word would be at `-0x4`, and there is none.
- An operand search for `0x5644` (the word, from the ring pointer at `+0x4`) finds nothing.
- `Voice_GetOutputData` (`FUN_101aa470`) indexes the record with `imul EDI, EDI, 0x5690`. Its only record field
  above `0x5600` is the starved byte (`0x101aa5a1`, `[EDI+0x564a]`).

Not excluded: a read through a copy of the whole record. No `memcpy` of a record was seen in the voice functions,
but the program was not searched for one. So the word changes nothing written to the ring or read from it, and the
port leaves it out. Interpolated from the name and the store: it was meant for a smoothing or click-removal step
between packets that the 2011 build does not run.

**The two paths round 8 removed have no engine step to match** (*read*, x64 `engine.dll`):

- **The empty-buffer write at rate 0.** The engine writes no device buffer for a voice at all. `S_StartDynamicSound`
  (`0x18002dd10`) takes the channel, loads the source and makes a mixer, and a bad rate only prints "*** Invalid sample
  rate". `CAudioMixerWave::MixDataToDevice_` (`0x18004ddd0`) then mixes into the paint buffer at a step of 0. Our
  device's empty buffer stood in for a sound the engine still has, so a rate-0 voice now goes to OpenAL as one. OpenAL
  refuses the frequency, and the channel is held and silent (*measured*, `PlayStream_ARateOfZero_HoldsASilentChannel`).
- **`Feed`'s rate-0 guard.** The engine has no guard on the read. `LoadMixBuffer` (`0x18004d900`) calls the source's
  `+0x80` on every paint, unguarded. `Voice_GetOutputData` (`0x180057dc0`) is asked for the samples the step covers,
  which at a step of 0 is none after the first paint, and sets the starved flag when the ring is empty after the read.
  So the read is the mechanism, and the count it reads is the rule. Here the presenter reads the ring and sets that count.
  `AudioOutput.Feed` (`AudioOutput.cs:354`) reads no ring: it only queues samples already read. The guard was not the mechanism: it stopped a hand-over the device
  refuses anyway. Sabotage confirmed this: with the guard restored, no test outcome changed.

What changed, each with its test:

| row | now | test |
|---|---|---|
| rate Speex is played at | the ring at `VoiceChannels.SpeexRate`, 11025, for any `vaudio_speex` init | `Read_AStartedSpeexChannel_ReturnsTheOldEnginesWriteOfThePacket`, `Update_ASpeexPacketHeard_StartsAfterTheOldClientsPadAt11025` |
| samples written a packet, carry | through `VoiceRingWrite` at a step of 1 from 0.999, so `n - 1`, like every other codec | the same, `3k + 2` for samples `3k` |
| float to short | the float `speex_decode` and `SpeexVoiceDecoder.ToPcm`: `(short)(int)f`, truncated, wrapping past the range | `ToPcm_FloatsPastAHalfAndPastTheRange_TruncateAndWrap` |
| jitter pad | `VoiceChannels.PadOf`: 0.2 s fixed for `vaudio_speex`, `voice_buffer_ms` otherwise | `Idle_AStarvedChannelWithNoPacket_FreesItAndTheNextPacketAssignsAfresh`, `From_ASpeexPacket_IsLaidOutAsTheOldClientsChannel` |
| fade window | follows from the ring's rate: `(int)(0.1 × 11025)` = 1102 | `Read_TheLastBufferedSamples_FadeToSilence` |
| ring capacity | `VoiceChannels.SpeexRingSamples`, 11025 | `Add_PastTheRing_DropsTheOldest` |
| B441 | SILK still chosen by the payload, resampled to the ring's 11025, as the 2011 Steam route handed it over | `Add_ASteamSilkPayloadUnderSpeex_IsDecodedAsSilkAt11025`; `docs/ABOVE-VALVE.md` |
| entchannel (round 9; corrected in round 13) | `VoiceChannels.EngineChannel`: `index + 7` on the 2011 client (`FUN_101adc50`), `index + 8` on today's (`0x18005a670`), the client decided once a demo | `EngineChannel_ByClient_Is7Or8PastTheIndex`, `Update_AProtocol24DemoWithOrWithoutASpeexInit_PlaysEveryStartOnItsClientsChannel`, `Update_ASpeexPacketHeard_StartsAfterTheOldClientsPadAt11025` |
| short read (round 9, both clients) | padded with a copy of its last `min(read, short)` samples, faded, then silence; all asked returned | `Read_PastWhatTheRingHolds_PadsWithACopyOfItsLastThenSilence` |
| packet cap (round 9) | at most 70 Speex frames decoded a packet: 0x5800 bytes over 320 (`0x101ac100`, `0x10011c80`) | `Frame_SeventyOneSpeexFrames_AreCutAtSeventy`, `Decode_SeventyOneFrames_LeavesTheDecoderAsSeventyDo` |
| an unknown codec's init (round 10) | below protocol 24, the old `Voice_Init` (2011 `0x101abc50`): deinit, then voice off unless `vaudio_speex` or `vaudio_miles`. At 24, today's: refused, nothing changes. The demo's protocol names the client | `Init_ACodecTheOldClientCannotLoadAtProtocol16_EndsEveryChannelAndTurnsVoiceOff`, `Init_VaudioMilesAtProtocol16And24_IsInForceAndIsRefused`, `From_ACodecTheOldClientCannotLoadAtProtocol16_EndsTheSpurtAndTurnsVoiceOff` |
| paint chunks (round 10, both clients) | `VoiceMixer`: at most 1020 output samples a chunk, each a read of `floor(pos + (n - 1) × step) + 1 - loaded` | `Paint_AFirstPaintPastWhatTheRingHolds_PadsOnlyTheFirstChunksRead`, `Update_PassesOfAFractionalSampleCount_ReadTheSamplesTheClockCrossed` |
| read cap (round 10, both clients) | at most 1024 samples taken a read, at most 2048 returned (`0x18005a4a0`) | `Read_MoreThan1024FromAFullerRing_Takes1024AndReturnsWhatWasAsked` |
| float decode (round 9) | read from real decoder output: five seeded submode-4 frames against the test's own binding of `speex_decode`, truncated | `Decode_FixedFrames_AreTheFloatDecodeTruncated` |

`VoicePresenterConformanceTests` moved its fixture from `vaudio_speex` to `vaudio_celt` carrying 8000. The x64 ring is
then at 8 kHz with `voice_buffer_ms`'s pad, so the suite keeps its exact clock (125 samples a tick, a start at 16). Its
predictions moved by the write's `n - 1` and the blend, and each one was recomputed rather than read off the run.

**The rate-0 device gap, closed.** `AudioOutput.Startable` now takes a stream at a rate of 0. `S_StartDynamicSound`
(`0x18002dd10`) takes the channel before it loads the source, and a rate outside 11025, 22050 and 44100 is only a
warning. So a rate-0 voice holds or steals a channel as the engine's does. It is silent because OpenAL refuses a
frequency of 0 (`AL_INVALID_VALUE`) and leaves each ear's buffer empty (*measured* on the loopback,
`PlayStream_ARateOfZero_HoldsASilentChannel`). The presenter's `_engineMixes` stand-in, and the ponytail comment that
named this gap, are gone: a rate-0 sound is a sound, `Mix` reads none of it each pass, and that starves it. This also
answers GLM's round 7 note on `VoicePresenter.cs:377`. A sink that takes the rate-0 start now drains the ring's one
sample in the start's first read of 2 (`Update_AChannelAtARingRateOfZero_IsFreedAfterItsStart`: one frame handed over,
freed at 17).

**A measurement meant to settle the rate from the demos, and why it does not** (*measured*, the `voice-rate` probe).
A client sends voice as it captures it. So a spurt's framed samples, divided by the demo time it covers, should give
the capture rate: about 11025 a second if the claim above holds, and about 8000 if not. The demo time of a spurt is
`(last tick - first tick + one packet's span) × interval`, where one packet's span is the spurt's median gap. A spurt
is one speaker's packets with no gap over 0.25 seconds, and spurts of fewer than 5 packets are skipped.

| demo | codec | spurts | samples a second |
|---|---|---|---|
| `z1800` (control) | `vaudio_celt` 22050 | 16 | 21,049 to 22,952 on the 13 spurts of 0.9 seconds or more. Short ones scatter (25,600; 51,200 over 0.06 seconds). Mean 24,043. |
| `tf2-2011-build4604-spec-pov` | `vaudio_speex` | 7 | 4,315; 14,476; ∞; 5,333; 9,026; ∞; 9,143. Packets arrive in bursts in one tick. |
| `tf2-2011-build4604-spec-stv` | `vaudio_speex` | 1 | 9,293 over 3.495 seconds |
| `tf2-2010-build4231-spec-pov` | `vaudio_speex` | 1 | 3,934 |
| `tf2-2009-build3862-spec-pov` | `vaudio_speex` | 1 | 3,818 |
| `tf2-2008-build3420-spec-pov` | `vaudio_speex` | 1 | 68,279 |
| `tf2-2007-build3258-spec-pov` | `vaudio_speex` | 1 | 11,059 |
| `tf2-2013-build1729296-spec-pov` | `vaudio_speex` | 0 | no voice packets |

The control holds: real microphones on `z1800` come out at CELT's 22050 on every spurt long enough to measure. **The
Speex specimens cannot answer the question.** Every one was voiced by `voice_inputfromfile`, not a microphone
(`docs/measurements/2026-10-28-era-specimens-v2-plan.md`, lines 325 and 1375). That reads a file as fast as the engine
feeds it, not on a capture clock. The numbers say so themselves: they scatter from 3,818 to 68,279 a second, on both
sides of both candidates. The 11025 claim therefore rests on the binary read above, with no measurement behind it. (*Measured since*: see "The
measurement, with the file fed" below.) A
Speex demo with a real microphone on an old client would settle it with this probe.

**The same question by pitch, and why the specimens cannot answer that either** (*measured*, the `voice-pitch` probe).
`voice_inputfromfile` breaks timing but not pitch. The specimens' file is a known tone
(`tools/specimen/voice_input.wav`: 11025 Hz header, 440 and 660 Hz alternating each half second, amplitude 16383). If
the engine hands the codec 11025 samples a second, the decoded period is 25.06 samples (440 Hz) and 16.70 (660 Hz). If
it hands it 8000, the period is 18.18 and 12.12. The probe decodes each speaker's packets, without gain, joins them,
and finds the period two ways: the gap between upward zero crossings, and the peak of a normalised autocorrelation
over each 1024-sample window.

| demo | codec | decoded samples | RMS per window (median, max) | period found |
|---|---|---|---|---|
| `tf2-2011-build4604-spec-pov` | `vaudio_speex` | 32,480 | 97, 118 | none. Zero-crossing gaps spread flat from 5 to 16 samples. Autocorrelation peaks scatter from 25 to 114, and no peak holds more than 6 of 31 windows. |
| `tf2-2011-build4604-spec-stv` | `vaudio_speex` | 32,480 | not run | zero-crossing histogram identical to the POV |
| `tf2-2007-build3258-spec-pov` | `vaudio_speex` | 45,120 | 114, 186 | none. Zero-crossing bins at 9.0, 8.0, 35.5, 7.5, 16.0, 13.0, each with 30 or fewer |
| `tf2-2010-build4231-spec-pov` | `vaudio_speex` | 15,520 | not run | none. Zero-crossing bins at 5.5, 7.5, 23.0, 6.5, 9.5, 12.0 |
| `tf2-live-build11138802-spec-pov` (control) | `vaudio_celt` 22050 | 54,272 | 96, 140 | none. 22 zero-crossing periods in 54,272 samples, and no autocorrelation peak above 0.3 |

**No specimen carries the tone, and the CELT control fails the same way.** A sine of amplitude 16383 has an RMS of
11,585. Every decoded window is about 100, which is under 1% of that, in both codecs. Two independent decoders that
agree on the level point at the input, not the decoder. Either `voice_inputfromfile` did not reach the encoder on
these recordings, or what it sent was near silence. So the experiment needs a new recording, not a better estimator.
The lead's plan: a 1000 Hz tone at an 11025 header and at an 8000 header, each fed through the 2011 client, then this
probe, with a CELT recording on a current client as the control (period 22.05 expected). Before trusting that
result, check that the decoded RMS is near the tone's own. A run that comes back at about 100 again has not fed the
file.

**Why the specimens carry no tone** (*read from the binary*, 2011 engine). `+voicerecord` (`0x1004da80`) passes
`"voice_input.wav"` to `Voice_RecordStart` (`FUN_101ab900`) when `voice_inputfromfile` and `sv_allow_voice_from_file`
(replicated, default 1) are both set. `Voice_RecordStart` hands the name to `FUN_101add30`, which opens it with the C
runtime's `fopen(name, "rb")`, not the game's filesystem. So the path is relative to the process's working directory,
the folder holding `hl2.exe`. The era sessions placed the file in `tf/`. The open failed silently there, and the
microphone was recorded instead, at about 100 RMS. The same reader shows two more things. It reads the header's rate
but never uses it. And `FUN_101aa010` takes `(now - last) × 11025` samples from the file each time it is polled (the
count is `DAT_10387e34` through `FUN_101c2680`). So the engine feeds the file at 11025 samples per wall second,
whatever its header says, and hands those samples to the codec's `Compress` without resampling.

**The measurement, with the file fed** (*measured*, 2026-12-12, build 4604 on this machine). The owner approved
blanking `SteamClientDll` for the session. It was restored afterwards and read back equal. One session, one demo per
WAV. Each WAV was placed beside `hl2.exe` (`make-voice-wav.ps1 -Frequency 1000`, with `-Rate 8000` for the second).
The game was driven by RCON: `sv_use_steam_voice 0`, `map cp_granary`, then for each WAV `record`,
`voice_loopback 1; voice_inputfromfile 1; +voicerecord`, 4 seconds, `-voicerecord`, `stop`. The game folder's hashed
listing was identical before and after.

| WAV (1000 Hz, amplitude 16383) | packets | decoded samples | RMS per window (median, max) | period (`voice-pitch`) | feed rate (`voice-rate`) |
|---|---|---|---|---|---|
| 11025 samples a second (period 11.025) | 259 | 44,800 | 11,713, 11,761 | **11.024**, all 43 windows | 11,062 a second over 4.050 s |
| 8000 samples a second (period 8.000) | 204 | 40,000 | 11,029, 11,531 | **7.995**, all 39 windows | 11,019 a second over 3.630 s, which is the whole 5-second file used up |

The RMS shows the file reached the encoder. Each WAV's own period comes back to within 0.001 and 0.005 samples. So
`vaudio_speex` neither resamples nor drops samples: a decoded sample is a fed sample. Both files were taken at about
11025 samples per wall second, the 8000 one included, so the header is ignored as read. **Old 32-bit TF2 therefore
feeds Speex 11025 samples a second, from the microphone and from a file alike, and writes the decoded samples at step 1
into its 11025 ring.** Speech decoded from a Speex demo is 11025-a-second audio. Played at 8000, as our Speex path
does, it is 1.378 times slow and pitched down by the same factor: the 1000 Hz tone sounds at 726 Hz. The difference
table's first row stands, now measured. The two WAVs are each other's control, since each has a known period and the
instrument recovered both, so the CELT control was not run.

### Group C, voice: step 3 review, round 5 fixes (2026-12-12)

- **The carry starts at 0.999.** *Read from the binary.* The double `0x3feff7ced916872b` is stored at `+0xac60` in
  three places:
  - `Voice_AssignChannel`: `0x180057451` in the May build, `0x180059362` in build 11336148.
  - `FUN_180055600`: `0x180055840`, and `0x1800577b6` in build 11336148.
  - The write itself (`0x18005718c`).

  An operand search over the May build finds no other access to `+0xac60`. So the ring is written `(int)(0.999 × (s[k+1]
  - s[k]) + s[k])` for `k` = 0 to `n - 2`. The count is unchanged, which is why the `z1800` control above could not see
  it. Our record now starts each assignment at `VoiceChannels.AssignCarry`, and `Begin` no longer touches it.
- **The Steam resample runs across packets.** *Still interpolated, named in the code* (`VoiceChannels.Resampled`).
  - Positions count from the previous packet's last sample, so the stream keeps its length: 480 at 24 kHz into 44100
    is 881 from a fresh channel, then 882.
  - Before, each packet started afresh at its own first sample, so every packet gave 881 against the exact 882, and
    the ring filled about one sample a packet short.
- **The plan counts as the ring is written.** `VoicePlan` runs the channel's own writer (`VoiceRingWrite`) over silence
  for each packet under a non-Speex init, at the ring's rate and into a `BufferSamples` ring. So `Remaining`, the
  close and the cuts follow the channel. `vaudio_speex` keeps the old arithmetic in both, pending the owner (D288).
- **A ring rate of 0 is freed after its start.** *Read from the binary.* *Superseded in round 9 (2026-12-13), "the
  mixer's bottom layer" below: no pass paints a rate-0 source, so it is never read and is held until a deinit.*
  - `CAudioSourceVoice` stores the rate unchecked (`FUN_18005a750`, `FUN_180052130`).
  - The mixer's step is then 0 (`CAudioMixerWave::MixDataToDevice_`, `0x18004ddd0`, which clamps the rate only above
    2 in `FUN_18003f6e0`).
  - Its first paint asks `LoadMixBuffer` (`0x18004d900`) for `ceil(0) + 1 - (-1)` = 2 samples, since `+0x14` starts
    at -1 (`0x18004d650`). Later paints ask for none.
  - So the ring's one sample is read at the start, the ring starves, and the next `Voice_Idle` frees the channel.

  Ours read nothing, because no device plays rate 0. The channel held its sample, and five such speakers held every
  channel. `StartSound` now reads 2 at a rate of 0. The plan's and the HUD's rate-0 spurts end at their start.
- **The probe no longer frees a channel after every packet**, which had reset the carry each time. It also no longer
  freed channel 0 for a dropped packet. It now counts the packets dropped for want of a channel. Rerun after the fixes
  (*measured*), with no packet dropped on any of the three:
  - `z1800`: 554,714 written.
  - the live specimen: 54,193.
  - the 2011 specimen: 32,480.

  These are the same counts as the control table above, as expected, since the carry changes values, not counts.

Tests:
- `Stepped_AFractionalCarryOverNegativeSamples_TruncatesAndCarriesAcrossCalls`: exact values, truncation against floor
  and round, and the carry into a second call.
- `Stepped_ANaNStep_WritesTheCarrysBlendThenNothing`: 99, then nothing.
- `Resampled_TwoPackets_InterpolateAcrossTheJoin`.
- `Add_TwoCeltPackets_WriteEachButItsLastSample`, repinned: 99, 199, and the blend computed alone. Renamed in round 6
  to `Add_TwoCeltPackets_WriteEachAsTheAssignCarrysBlend`.
- `Add_PacketsAtTwoRatesUnderSteam_AreBothWrittenAtTheInitsRate`: 2643 + 881.
- `From_CeltAndSteamInits_CountEachPacketAsTheRingIsWritten`: 511,511 and 880,881.
- `Build_ARingRateOfZero_EndsTheSpurtAtItsStart`. *Superseded in round 6*: the spurt lives until the frame after its
  start and its last packet. The test is now `Build_ARingRateOfZero_EndsTheSpurtTheFrameAfterItsLastPacket`, with the
  opposite expectation.
- `Update_AChannelAtARingRateOfZero_IsFreedAfterItsStart`: started 16, freed 17.

Round 6 tests: `Add_AnOpusPacketUnderSteam_IsGainedAtTheRingsRate`, `Add_AfterAFreeUnderSteam_WritesAsAFreshChannel`
(880), `Add_AfterAFreeAtARingRateOfZero_WritesTheFirstSampleAgain` (1),
`Build_ARingRateOfZero_EndsTheSpurtTheFrameAfterItsLastPacket`, and
`Update_PacketsAfterTheStartAtARingRateOfZero_AreFreedTheFrameAfterTheLast` (started 16, freed 19).

### Group C, voice: step 3 review, round 6 fixes (2026-12-12)

Each item was checked against TF2's x64 `engine.dll` before it was fixed.

- **The gain runs at the ring's rate** (*read*). `Voice_AddIncomingData` (`0x180056eb0`) asks Steam's `DecompressVoice`
  (vtable +0x58) for `DAT_1804611bc`, the ring's rate. Then it runs `CAutoGain::ProcessSamples` (`FUN_180058fe0`), and
  then the write loop. The channels gained before the interpolated resample, so the gain's 128-sample blocks fell on
  the 24 or 16 kHz stream. Now the order is resample, gain, write. A constant tone now ramps from the 129th ring sample,
  where it ramped from about the 234th before.
- **A rate-0 channel is starved by every paint** (*read*; *superseded in round 9*, as the item above: the rate gate in
  `MIX_MixChannelsToPaintbuffer` runs before `LoadMixBuffer` is reached). `LoadMixBuffer` (`0x18004d900`) calls the source's +0x80
  unguarded on every paint, and a step of 0 asks for no samples. `Voice_GetOutputData` (`0x180057dc0`) sets the
  starved flag whenever the ring is empty after a read, whatever was asked. No device here plays rate 0, so the
  presenter now makes that empty read itself for a started rate-0 channel with no sound. Before, a packet after the
  start cleared the starve and nothing set it again, so the channel was never freed.
- **The plan's rate-0 spurt matches the channel** (*arithmetic*, from the two items above; *superseded in round 9* with
  them, and `VoicePlan` is gone: the plan is the presenter's own passes). Each packet clears the
  starve and writes nothing, because the carry is a NaN. So at one frame a tick, the channel is freed by the first
  frame after both its start and its last packet: `VoicePlan.RateZeroFreed`. `PlaysOutBy` now reads that tick, where
  it used to end the spurt at its start.
- **The write's rate is fixed per channel.** The engine's step uses the global `DAT_1804611bc`, which only `Voice_Init`
  sets. The channel now writes at the rate its ring took at its first write or start. Under any init that is not
  `vaudio_speex`, every packet already gave the same rate, so this changes no output. No test was added, because no
  input can reach the difference: the init's name fixes CELT's rate, and `steam` fixes its own.
- **The next assignment starts the write afresh**, now tested. The engine's free (`0x1800578c0`) does not touch
  `+0xac60`; `Voice_AssignChannel` stores 0.999 there (`0x180057451`). Here the reset is done in `Free`, which every
  assignment runs first, so the two agree. A starve and a fresh assignment write 880 for a Steam Opus packet, not
  881. At rate 0, the next assignment writes its one sample again.
- The probes now frame each packet with the codec of the init in force, as `VoicePlan.From` does, not with the codec of
  the packet's own init, which may be one `Voice_Init` refused. `voice-written` now reports packets left without a
  channel as "unassigned", since that count includes packets that arrive with no init in force.

### Group C, voice: step 3 review, round 7 fixes (2026-12-12)

- **The plan assigns a channel to a packet that decodes nothing** (*read*). `ProcessVoiceData` runs
  `Voice_AssignChannel` before `Voice_AddIncomingData` decodes, and `VoiceChannels.Add` does the same. So does a
  packet whose decoder cannot be made. The plan used to drop such packets before taking a slot. Now it gives each one
  a spurt of no samples at the init's rate, so five of them hold every channel and a sixth speaker is refused, as on
  the channels. Test: `From_FivePacketsThatDecodeNothing_HoldEveryChannelAsTheChannelsDo`. A packet with no init in
  force, or after a deinit, still takes nothing.
- **Which refused rate-0 start the engine paints** (*read*). `S_StartDynamicSound` (`0x18002dd10`) picks the channel
  (`FUN_18002a330`) and returns with nothing when it gets none, before it loads the source or makes a mixer
  (`FUN_18002c350`). A rate outside 11025, 22050 and 44100 only prints "*** Invalid sample rate". So a rate-0 voice
  that finds a channel is painted, and so starved, and one that finds none is never painted and is held until a
  deinit, as at any rate. A refused start gives back its first read (`VoiceChannels.Unread`), since the engine never
  painted it. Before, that read starved a short ring at any rate, so the channel was freed a frame later rather than
  held. Test: `Update_AStartWithNoChannelFree_IsHeldUntilADeinit`, at rates 0 and 22050.
  `From_AMissingLibrary_RefusesWithItsReason` is now `From_AMissingLibrary_RefusesWithItsReasonAndHoldsTheChannel`.
  *Superseded in round 8:* this bullet first said the device refused rate 0 as `StartRefusal.Unplayable` and the
  presenter branched on that refusal, leaving a gap. The device now takes a rate-0 stream (`AudioOutput.Startable`,
  `AudioOutput.cs:455`), so every refused voice start is one with no channel, and the presenter holds the channel for
  each (`VoicePresenter.cs:590`). The gap is closed ("The rate-0 device gap, closed", above).

### Group C, voice: step 3 review, round 9 fixes (2026-12-13)

Each was re-read in the binary before the fix. The rows they add are in the round 8 table ("Ported in round 8").

- **The entchannel is the client's** (*read*). The 2011 `VoiceSE_StartChannel` (`FUN_101adc50`) sets
  `local_48 = param_1 + 7`. Today's (`0x18005a670`) sets `local_5c = param_1 + 8`. Both start the sound at 80 dB for
  proximity and 60 dB otherwise.
- **A short read is padded by a copy** (*read*). Both `Voice_GetOutputData`s (`0x180057dc0`, 2011 `FUN_101aa470`) fade
  the samples they read in place. When fewer than asked came out, they `memcpy` the last `min(read, short)` of them,
  already faded, after the read, and `memset` the rest. They return the count asked, capped at the caller's buffer.
  `VoiceChannels.Read` now does the same. A start's first sound is therefore its whole first read: 1102 samples at
  11025, not the 159 the packet wrote. `Unread` gives back only what was taken from the ring (`Record.Taken`).
  *Corrected in round 10:* 1104, read a chunk at a time, and `Unread` takes the ring's count before less after.
- **Still divergent: the read cap** (*read*, not ported; *ported in round 10*, below). `CAudioSourceVoice`'s read (`0x18005a4a0`) passes a buffer of
  `0x1000` bytes. `Voice_GetOutputData` halves it to 2048 and then caps the BYTES it reads at that sample count, so one
  read takes at most 1024 samples and returns at most 2048. `0x18005a4a0` then zeroes from byte offset `ret`, not sample
  offset `ret`. The engine's mixer asks for one paint at a time, which at these rates is under 1024 samples. Ours asks
  for a whole 0.1 s first read in one call (`VoicePresenter.MostMixedPerPass`), 4410 samples at 44100. Porting the cap
  without the engine's paint size would make a copy the engine never makes, so it waits on reading that size.
- **The Speex packet cap** (*read*). Both clients hand the decoder `0x5800` bytes (2011 `0x101ac100`, x64
  `0x180056eb0`). The plugin's `Decompress` (`0x10011c80`) loops while a whole compressed frame remains and while
  `max - written` holds a decoded frame (`+0x100c`, 320 bytes). So it decodes at most 70 frames, and the 71st never
  reaches the decoder's state. x64 passes the same `0x5800` to the CELT plugin and to Steam's `DecompressVoice`. The
  CELT plugin's loop was not read this round, so CELT is not capped here.
- **An unknown codec under the 2011 client** (*read*). The 2011 `Voice_Init` (`0x101abc50`) returns 0 if voice is
  disabled (`*(DAT_105b16bc + 0x30) == 0`). Otherwise it calls `Voice_Deinit` (`FUN_101ab840`) first, then loads the
  codec by its name (`FUN_1003cbd0`). If that fails it prints "Unable to load voice codec '%s'. Voice disabled." and
  deinits again. It has no list of names. Today's client refuses a name outside its four before any deinit. *Era rule,
  as the lead directed (replaced in round 10 by the demo's protocol, below):* the init in force names the client, so the 2011 rule applies while `vaudio_speex` is in force.
  Under it, a name today's client knows stays loadable, so a Speex-to-CELT demo plays both. Which plugins a 2011
  install shipped is *interpolated*. The voice-enabled check is not modelled: a demo is played with voice on.
- **The float decode is tested on real output** (*measured*). `speex_decode` refuses a header naming no mode with -2.
  So the fixture frames are seeded bytes with the header set to narrowband submode 4, whose 220 bits are the most that
  fit 28 bytes. The test binds `speex_decode` by name itself, so a decoder on `speex_decode_int`, a skipped `ToPcm`, or
  a wrong scale reddens it. Its controls show that the frames make sound and that rounding would differ.
- **Re-read for the round 8 rows** (*read*). `FUN_102ad070` makes each ring with `FUN_101748a0(0x5622)`, which stores
  the size alone. The ring counts bytes, since `FUN_101aa470` halves what it holds, so 11025 samples. The 2011
  `voice_fadeouttime` is registered at `0x102acf50` with the default string at `0x102b62c0`: "0.1".

### Group C, voice: step 3 review, round 10 fixes (2026-12-13)

- **The read cap and the paint size** (*read*, ported; corrects round 9's "still divergent"). The paint loop is
  `CAudioMixerWave::MixDataToDevice_` (x64 `0x18004ddd0`, 2011 `FUN_101a0c50`). Both paint at most `0x3fc` (1020)
  output samples a chunk. Each chunk asks `LoadMixBuffer` (`0x18004d900`) for
  `floor(pos + (n - 1) × step) + 1 - loaded` source samples, where `loaded` (`+0x14`) starts at -1 and grows by what
  the source returned (`0x18004d870`). The position moves by `n × step`. The step is fixed point, `step × 2^28`:
  x64 truncates it and the 2011 `FUN_101a0830` rounds it. `VoiceMixer` ports the x64 form, and each `Voice_GetOutputData`
  read is now one chunk's ask. That makes the read cap reachable only in principle: a chunk asks at most 1022 at a
  step of 1. The cap is ported as read: at most 1024 samples taken a read, at most 2048 returned. *Arithmetic:* the
  asks telescope, so after `M` output samples the source has been read to `floor((M - 1) × step) + 2`. The first
  0.1 s therefore reads 801 at 8000 (not 800), 1104 at 11025 (not 1102) and 4411 at 44100. What chunking changes is
  the padding: a short read copies only within its own chunk. A started Speex ring of 159 now pads its first chunk
  of 256 with 97 copied samples, and the later chunks are silence. One read of 1104 would have copied 159. The 2011
  rounding of the step is not modelled; it differs from the truncation only in the last of 28 bits.
- **The era comes from the demo, not the init in force** (*measured*; replaces round 9's rule). Which `Voice_Init` an
  init meets is now decided by the demo's network protocol, carried on `SceneVoiceInit.Protocol`. Engines read:
  - 2007, 2011 (protocol 16) and March 2013 (build 1729296, protocol 24, `F:/tf2-builds/tf2-2013/TF2/bin`): no
    "invalid voice codec" string, only "Unable to load voice codec '%s'.", and `bin` ships only `vaudio_speex.dll`
    and `vaudio_miles.dll`.
  - Today's x86 and x64: the list of four names.

  So a demo below protocol 24 follows the old rule: any name deinits, `vaudio_speex` and `vaudio_miles` load, and any
  other name leaves voice off. Protocol 24 follows today's rule. **The boundary is uncertain at protocol 24 and only
  there.** Protocols 17–23 lie between two measured list-less builds (2011 and March 2013), so they are *bounded*, not
  interpolated. Protocol 24 covers both the March 2013 build (old rule) and today's (list), and no header field tells
  them apart. The choice is invisible for every demo known: findings/06 measured `vaudio_speex` for every period demo,
  and `vaudio_speex` is in today's list too. Only an unknown name or `vaudio_miles` at protocol 24 would differ.
  The ring, pad and rate stay keyed on `vaudio_speex` (D288). *The `index + 7` entchannel was corrected the next
  round: see round 11.*
- **`vaudio_miles`** (*read*, filed, not ported). The old client loads it, so under the old rule a `vaudio_miles`
  init takes effect and voice stays on under it. No Miles decoder exists here (the codec is proprietary), so its
  bodies frame to no kind (`VoiceDecoding.Frame`) and play nothing. No demo in either corpus is known to carry
  it. **Open gap:** a period demo with a `vaudio_miles` init would play silent where TF2 played speech.

### Group C, voice: step 3 review, round 11 fixes (2026-12-13)

The review of `5386cebd3`.

- **The entchannel keying rule** (*read*; corrects round 10). Two facts decide it:
  - The old client's channel setup (`FUN_101adc50`) has no codec test. Every codec it loads, Speex or Miles, puts
    channel `i` on entchannel `i + 7`.
  - Today's client cannot play Speex at all, so a Speex init follows the old client at any protocol (D288).

  The rule is therefore: `index + 7` when the init is `vaudio_speex` at any protocol, or when the demo is from the old
  client's era (protocol 1 to 23) whatever the codec. Otherwise `index + 8`. `VoiceChannels.EngineChannel` keys on
  both. Tested: protocol 24 with `vaudio_speex` gives +7, protocol 16 with `vaudio_miles` gives +7, and protocol 24
  with CELT gives +8. *Corrected in round 13:* the rule is keyed on the demo, not the init in force, so a CELT init in
  a demo that also carries Speex plays on +7 too.
- **Protocol 0 is unknown, not old.** A demo with no `svc_ServerInfo` (a synthetic one) has protocol 0. It now reads as
  today's client. The old rule applies only to protocols 1 to 23 (`VoiceChannels.IsOldClient`).
- **The speaker plan is the playthrough's own state machine** (B928,
  `docs/memory/a-state-machine-is-ported-as-a-state-machine.md`). The only production reader of `VoicePlan` was the
  seek HUD's speaker list, and that list is drawn. The plan drained the ring by arithmetic. It ignored the first
  paint's read-ahead and the free time after a pad that starves, so it could differ from playback by a tick.
  `VoicePlan` is deleted. `VoicePresenter.LaySpeakers` runs the presenter's own `Update` once a tick over every packet,
  with decoders that write silence (`VoiceChannels.Counting`). Who speaks depends only on how many samples each packet
  writes, never on their values. Every tick from the one before the first packet is a pass, idle ones too, so the
  mixer's paints keep the playthrough's pace. A test runs
  six speakers and a second init through both and compares the speaking set at every tick from 0 to 260.
- **The 0x5800 cap holds for CELT too** (*read*). x64 `Voice_AddIncomingData` (`0x180056eb0`) passes 0x5800 as the
  output size to the codec's `Decompress` (`[codec+0x20]`). The CELT plugin's `VoiceCodec_Frame::Decompress` (x64
  `vaudio_celt.dll` `0x180001b10`) has the same loop as Speex: it stops when fewer than one decoded frame's bytes
  remain. So CELT keeps at most 22 frames of 512 samples, and CELT high at most 11 frames of 1024.
  `VoiceDecoding.MostFrames` gives the cap, and framing and decoding both apply it.
- **Steam drops a packet over the cap whole** (*read*, `steamclient64.dll` of 2026-11-12). The same call passes
  0x5800 to `ISteamUser::DecompressVoice` (`[+0x58]`). On a nonzero result the engine treats the packet as 0
  samples: the gain and the write loop run on nothing and the carry is kept. Otherwise it takes `bytesWritten / 2`.
  - `DecompressVoice` (`FUN_1380cfbf0`) sets `*written = 0`. It returns 1 with no voice object, and 5 for a payload
    under 12 bytes, a rate outside 1000–50000, a bad CRC or a bad header. Otherwise it calls the voice singleton's
    `+0x58`, passing the output size unchanged.
  - The singleton is `p2pvoicesingleton002`, the static at `0x1397390f0`, vtable `0x1391c29b8`. Its `+0x58` is
    `FUN_1380d5750`. That finds or makes the speaker's decoder, then decodes the whole payload into the speaker's own
    buffer (`FUN_1380dd200`), resampling to the requested rate as it goes.
  - Only then does it compare. Over the size, it sets `*written` to the size needed and returns 4,
    `k_EVoiceResultBufferTooSmall`, copying nothing. Otherwise it copies and returns 0.

  So a Steam packet over 11264 samples at the ring's rate is lost whole, not cut, and Steam's decoder and resampler have
  still moved past it. `VoiceRingWrite.Write` ports both: after the resample, a SILK or Opus packet over the cap writes
  nothing. The tests are `Add_ASteamPacketOverTheCap_WritesNothingAndKeepsTheResamplersPlace` and
  `Add_SteamOpusAtTheRingsOwnRate_IsCutWholeOverTheCap`. *Not read:* the 2011 Steam library behind the old client's
  vtable `+0x2c` route; today's rule is applied there too, since the old client passes the same 0x5800.

### Group C, voice: the mixer's bottom layer, read (2026-12-13)

**Why this section exists.** The review named the cause of eleven rounds: voice was ported from the top down. Each
round guessed the layer below it: what calls the mixer's read, how often, how much, and at which rate. This section
reads that layer in both clients before any of it is ported again. *Read from the binary* unless marked otherwise.
Today's client is `F:/SteamLibrary/steamapps/common/Team Fortress 2/bin/x64/engine.dll`. The 2011 client is
`engine-2011.dll` (32-bit, build 4604).

**What this read overturns.** Three earlier claims are not engine behaviour:
- *A start's first paint of 0.1 s.* The engine paints no first read at a start. The next paint of the whole mixer reads
  from the channel, along with every other sound.
- *A voice painted at its own rate over 44100.* A channel is painted only by the pass whose rate equals its own, at a
  step of its pitch. A channel at any other rate is never painted.
- *The 0x3fc chunk split.* It never fires in today's client, because each paint is 512 output samples.

The numbers 4410, 2206, 801, 1104, 4411 and the chunk split 256-255-255-255-83 in the round 10 tests came from those
claims. They are not engine numbers.

#### How often the mixer paints, today's client

`S_Update` (the caller, `0x180030560`–`0x18003062a`) first updates an estimate of the frame time:

- `est = est × 0.9 + frametime × 0.1` (`0x1800305c5`–`0x1800305ef`). The constants 0.9 and 0.1 are at `0x18035dd38`
  and `0x18035dd2c`. `est` is the float at `0x1804600e4`.
- `frametime` comes from `CEngine` vtable `+0x30` (`0x180018f10`, which returns `[this + 8]`). *Interpolated:* this is
  `CEngine::GetFrameTime`, the real frame time, not `host_frametime`. `sys_engine.cpp` is not published.
- `mixahead = est + snd_mixahead` (`0x1800305f7`). `snd_mixahead` defaults to "0.1", flag `0x80`
  (`FUN_180001bf0`).

`S_Update_Guts(mixahead)` (`0x1800306c0`, `snd_dma.cpp`) then paints whole buffers of 512 output samples:

- `queued` = device vtable `+0x18`. The device is the XAudio2 one (`FUN_18027e800`, vtable `0x1803d5230`), and
  `+0x18` (`0x1801fb070`) returns its count of submitted buffers not yet played (`+0x50`).
- `free` = vtable `+0x20` (`0x18027ee30`): `+0x44 - queued`. `+0x44` is the buffer count, 13 (`_DAT_1804a3fd0 = 0xd`,
  `FUN_18002be20`; copied in `FUN_18027ee60`).
- `left = mixahead - queued × 512 / 44100`. If `left > 0`, `n = (int)(left × 86.13281 + 1)`, at most `free`. 86.13281
  is 44100 / 512.
- Each of the `n` buffers is one `MIX_PaintChannels(paintedtime + 0x200)` (`0x180045620`).
- A branch for a movie being recorded (`FUN_180046cb0`) paints by the recording's clock instead. Playback never takes
  it.

So the device holds about `mixahead` of audio, and each frame paints the buffers it played since the last frame. After
a stall, the queue is empty and 13 buffers fill it again: there is no 0.1 s cap per pass.

#### How often the mixer paints, the 2011 client

`S_Update` (`FUN_101889c0`, `0x10188f80`–`0x10188fe7`) updates the same estimate: 0.1 (`0x102c0e4c`) and 0.9
(`0x102bd2b0`), plus `snd_mixahead`. `S_Update_Guts` (`FUN_10185570`) then works by end time, not buffers:

- `soundtime` is the device's play position (`FUN_10183050`). The device is DirectSound (`FUN_1017c810`, vtable
  `0x102f4cf4`).
- `endtime` = device vtable `+0x20` (`0x1017afa0`) of `(mixahead, soundtime, paintedtime)`:
  - `end = soundtime + (int)(44100 × mixahead)`. If `end <= paintedtime`, nothing is painted.
  - Otherwise `n = end - paintedtime`, rounded up to a multiple of 4. If that is under 512, it is 512. Then
    `end = paintedtime + n`.
  - If `end - soundtime` exceeds the device's buffer (vtable `+0x70`, `+0x10`), `end = soundtime + buffer`. 4 is then
    added minus `end & 3`, so an aligned end gains 4. The buffer is `0x10000` bytes (`FUN_1017c8a0`,
    `0x1017cd5f`). *Arithmetic:* at 16-bit stereo that is 16384 samples.
- `MIX_PaintChannels(end)` (`FUN_1019a8b0`) paints from `paintedtime` to `end` in chunks of at most `0x3fc`
  output samples.

#### Which channels a paint reads, both clients

`MIX_MixChannelsToPaintbuffer` (x64 `0x18003f7f0`, 2011 `FUN_10199f30`) is called once per pass rate. The callers
pass only three rates: 11025, 22050 and 44100 (x64 `FUN_180041580` and `FUN_180040a80`; 2011 `FUN_1019a300` and
`FUN_1019a1c0`).

- For each channel, the pass mixes it only when the pass rate equals the source's rate. The source's rate is vtable
  `+0x28` on x64 and `+0x14` on 2011. For a voice source that is `Voice_SamplesPerSec` (`0x180058e80`): the ring's
  rate `DAT_1804611bc`, made 11025 only while voice is being recorded to a file (`FUN_18021eaa0`).
- The count each channel gets is `(end - paintedtime) / (44100 / rate)`, integer division. That is 128 at 11025, 256
  at 22050 and 512 at 44100 for one x64 buffer.
- The step is the channel's pitch, since source rate and pass rate are equal. A voice plays at pitch 100, so the step
  is exactly 1.

**A voice at any other rate is never painted.** Rates 0, 8000, 12000, 16000 and 24000 match no pass. So
`MixDataToDevice` is never called, `Voice_GetOutputData` never reads the ring, and the channel is never starved.
`Voice_Idle` keeps it, speaking, until a `Voice_Deinit`. *This reverses rounds 6 and 7*, which had a rate-0 channel
read 2 samples at its first chunk and starved. `MixDataToDevice` is never reached at that rate.

#### The pitch multiplier

Before it mixes, the pass multiplies each channel's pitch (`+0xbc` on x64) by a factor, and restores it afterwards.
The factor is 1 unless `DAT_180522e38` vtable `+0x30` is true and `DAT_180522e38` is `PTR_DAT_18047c210`, the engine's
own demo player (`0x18077b660`, vtable `0x1803b52c0`).

- `+0x30` (`0x180072a30`) returns the byte at `+0x5b0`. *Interpolated:* `IsPlayingBack`.
- `+0x60` (`0x1801eff90`) is four instructions: `mov rcx,[0x18077b580]`, `test rcx,rcx`, and if null
  `movss xmm0,[0x18035c93c]` (bytes `00 00 80 3f`, 1.0f), else `jmp [rax+0xa8]`. It reads no ConVar.
- `DAT_18077b580` has one writer, `0x18006e9e2` in `FUN_18006e760` (the client DLL's init). It stores the result of
  `DAT_1807a4440` vtable `+0x90`. `DAT_1807a4440` is the replay system's client context, the same object whose `+0x68`,
  `+0x70`, `+0x78` and `+0x88` that function stores into `DAT_18077b568`, `b588`, `b570` and `b578`.
- In the published `IClientReplayContext` (`src/common/replay/iclientreplaycontext.h`), counting the destructor and
  `IReplayContext`'s eleven, slots 13 to 18 are `GetReplayManager` (`+0x68`), `GetMovieRenderer` (`+0x70`),
  `GetMovieManager` (`+0x78`), `GetScreenshotManager`, `GetPerformanceManager` (`+0x88`) and
  `GetPerformanceController` (`+0x90`). So `DAT_18077b580` is the `IReplayPerformanceController`.
- Its `+0xa8` is slot 21. In `src/common/replay/ireplayperformancecontroller.h`, slot 21, counting the destructor, is
  `GetPlaybackTimeScale() const`.
- The only other reader of `DAT_18077b580` is `FUN_1801f0740`, the replay performance tick (`+0x80`, `+0x28`).
  `demo_timescale` (string `0x1803685e0`) is referenced only by its ConVar registration (`FUN_180003dd0`), and
  `host_timescale` (`0x1803a8e00`) is a separate ConVar. Neither reaches `+0x60`.

So the factor is the **replay editor's playback time scale, not `demo_timescale` or `host_timescale`** (*read*). Its
body is in `replay.dll`, which is not read. A plain `.dem` has no replay performance, so the factor is 1 there.
*Interpolated:* the controller returns 1 when no performance is playing. The 2011 client has the same test
(`DAT_103c86a8` vtable `+0x18` and `+0x30`).

**Our playback speed control plays the part of `demo_timescale`, so it maps to nothing this reads.** The viewer has no replay editor, and its
only voice-pitch write is the `svc_Sounds` alter path. So nothing is ported. A voice's step stays 1, and the 14-bit
path (`0x18003f000`) for a non-integer pitch is never taken.

#### A seek lands the paint clock in phase (D270)

The paint state (the `0.9`/`0.1` frame estimate, the device's played position, and the samples painted) depends on
every frame since playback began. A landing that started its replay late was up to one 512-sample buffer out of phase
with the playthrough, which D270 makes a divergence. The landing now replays the paint clock from the playthrough's
first tick (`VoicePresenter.FirstTick`, set from the demo's first tick), at 1x, with the first frame's wall time 0 as a
playthrough's first pass has. Frames with no voice are only painted, with no decode. The live device then takes the
replay's state (`SoundPaint.CopyFrom`). A pass before `FirstTick` is set throws, since no default is right. The
conformance tests compare a playthrough and a jump to the same tick, at 0.015 s frames (661.5 output samples, which
512 does not divide): the same queue, the same paint state, the same voice samples.

**The limit of "exact"** (review rounds 12 and 13). D270's oracle is settled: a playthrough from the demo's start at
1x, one pass a tick, each a tick's interval of wall time. The landing is exact against that. The viewer's real
playthrough runs on the wall clock: it may run several passes in one tick, or stall, and `S_Update` paints on that
clock (`frametime` is `CEngine::GetFrameTime`, above). The played path keeps the wall clock, because that is
`S_Update`'s parity. So at a landing the device can differ from what this viewer actually played, by these amounts
(*arithmetic*):
- **Today's client, at 1x:** up to one 512-sample buffer, since it paints whole buffers toward the same time ahead.
- **The 2011 client, at 1x:** it paints to `soundtime + 44100 × (est + snd_mixahead)`, so the gap is the difference
  in `est` times 44100. `est` settles on the frame time, so a 30 fps viewer on a 64-tick demo is ahead by about
  (1/30 − 1/64) × 44100 ≈ 780 output samples.
- **A pause:** the voice plays on and drains on the wall clock while the playthrough's tick does not move, so the gap
  grows with the pause, up to the whole queue and the ring.
- **Any speed but 1x:** the device runs on wall time and the packets on demo time. Slower, the ring starves and
  underruns into silence; faster, it overflows. The gap is then as large as those differences.

These are not defects under D270, which makes a seek reproducible: the same tick gives the same state on every seek.

#### Review round 12 (2026-12-13)

- **The mixer is the demo's client from the first pass** (*read*: `0x1017afa0` against `0x1800306c0`, above). The
  paint algorithm belongs to the client build, so it follows the demo's protocol (the same 1-to-23 rule as the
  entchannel), not the init in force. Before the first init, after a deinit and under a refused init, a protocol 16
  demo now paints the 2011 way: its first pass of nothing paints 4412, where today's client paints 9 buffers, 4608.
  *Corrected in round 13:* this round still ORed in the init in force, so a `vaudio_speex` init or a deinit flipped
  the paint mid-demo. See round 13.
- **The 2011 client paints from where it left off after a hitch** (*read*, `engine-2011.dll`). `S_Update_Guts`
  (`FUN_10185570`) calls `GetSoundTime` (`FUN_10183050`), then the device's end function (`0x1017afa0`).
  `0x1017afa0` matches the port instruction by instruction:
  - `cvtsi2ss` of the rate, times `mixahead`, plus `soundtime`, then a `jle` against `paintedtime`;
  - `& 3`, then `+ 4 - (n & 3)`;
  - `n - 1` against `0x1fe` with an unsigned `ja`, else `0x200`;
  - the buffer from `+0x70` / `+0x60`, and the same `+ 4 - (end & 3)` clamp.

  `MIX_PaintChannels` (`FUN_1019a8b0`) loops `while paintedtime < end` in chunks of at most 0x3fc. No
  `paintedtime < soundtime` clamp exists on either path. So when the device overruns the mixer (a 1 s hitch), the next
  paint runs from the old `paintedtime` up to the new end: 48508 samples in 48 chunks, not just the 8820 ahead of
  `soundtime`. `SoundPaint.PaintOld` already did this. A test now pins it, with tests for each no-paint branch and the
  round-up.
- **What a landing's device still holds is cut at a whole source sample.** `Tape.Unplayed` used to keep the part of a
  paint after the play position in proportion. This round it skipped `(played - from) / (44100 / rate)` source
  samples of each paint. *Corrected in round 13:* that is one sample short in every paint after the first, as the
  round 13 note below explains.
- **A paused frame holds who is drawn speaking** (D279). While the viewer is paused the voice plays on, as round 2
  ruled, so its ring drains and `Voice_Idle` frees the channel. The HUD's list and the head labels read
  `VoicePresenter.Speaking`, and that set used to drop the speaker on a paused frame. Round 2's point covers only
  the icon's own animation, which steps on `gpGlobals->frametime`. `VoicePresenter.Frozen`, set from the viewer's pause,
  now holds the set. A landing, which is a seek while paused, still shows its own tick's speakers. *Narrowed in
  round 13* to the same frame only.
- **A landing past a forgotten init is the playthrough's** (review item 5, *rejected as a defect*). A landing replays
  every init over the span the host no longer holds, while a played pass over that span would run none. That is right:
  the oracle is a playthrough that heard everything (D270), and `HudHeard` keeps every init. A played pass over an
  uncovered span is never the state that stays, because the first covered pass after it is a landing. What *is*
  heard during such a span differs. Audio already buffered plays on, and the mixer paints it under the init in force
  when the span began, without that span's inits: an init read in the span does not end those channels until the
  landing. Only the state after the landing is the playthrough's. The test lands on a tick whose whole span is
  forgotten, a `vaudio_speex` init read inside it and no packet after it, and matches the playthrough's channels and
  paint clock. Removing the replayed init turns it red.

#### Review round 13 (2026-12-13)

- **The paint is decided once a demo.** The client build paints, and a build never switches. Round 12 still ORed in
  the init in force, so at protocol 0 or 24 a `vaudio_speex` init, a deinit, a codec change or a landing's reset
  flipped the algorithm mid-demo. Now `VoicePresenter.OldClient` is set once a demo from
  `VoicePresenter.IsOldClientsDemo`. That is true for protocol 1 to 23, or for a demo that carries any `vaudio_speex`
  init: today's client cannot play Speex, and D288 has Speex follow the old client, so the whole demo is the old
  client's. `HudHeard` and the timeline keep every init, so the answer is known before the first pass. A test crosses
  a `vaudio_celt` init, a Speex init and a deinit at protocol 24 and matches a clock that paints the 2011 way on every
  frame.
  - The entchannel follows the same decision. `VoiceSE_StartChannel` is the client build's code, like the paint loop:
    `index + 8` in today's client (`0x18005a670`) and `index + 7` in the 2011 one (`FUN_101adc50`). So one decision
    for the demo covers both. `VoiceChannels.EngineChannel(slot, oldClient)` takes `OldClient`. The per-init
    `FollowsOldClient` is deleted, because nothing else read it (D180). At protocol 24, a demo with a celt init and
    then a Speex init starts every sound on `+ 7`, including the celt ones. A demo with celt only starts them on `+ 8`
    (`Update_AProtocol24DemoWithOrWithoutASpeexInit_PlaysEveryStartOnItsClientsChannel`).
  - **That CELT voice is above Valve** (*read*, the lead's ruling). No real client played it. The 2011 `Voice_Init`
    (`0x101abc50`) loads only `vaudio_speex` and `vaudio_miles`, so it would have left the CELT init silent. Today's
    client plays CELT but cannot play Speex. We accept the CELT by today's list of names and play it with the old
    client's paints and channel. Refusing it would silence voice that today's client plays, and parity never removes a
    feature (D246). It is in `docs/ABOVE-VALVE.md` and D288, named by the `{ 7, 7 }` case of the test above.
- **The tape is cut as one stream** (*arithmetic*, `VoiceMixer`'s read). The first read after a start is one sample
  ahead (257 for a 512-sample paint at 22050). So every later paint's array starts one source sample past its own
  span, and the sample before it is played in the paint before. Cutting each paint by its own start therefore kept one
  sample too few: 2,559 at tick 24 where the device holds 2,560, and 2,422 at tick 40 where it holds 2,423.
  - `Tape` now keeps each voice's stream from its first paint's first output sample and cuts it at
    `(played − first) / (44100 / rate)`.
  - A proportional cut gives the same wrong answer as the per-paint one on both cases, so both cases tell either
    apart from the stream cut.
  - Landing in the first `step` samples of a paint no longer loses the previous paint's last sample.
- **Frozen holds only the same frame.** Round 12 held the set whenever no landing ran. A paused step on by a few ticks
  is not a jump (a skip is more than 133 ticks), so it showed the old tick's speakers. The host catching up on the
  paused tick (`covered && !_covered`) also left the set empty all pause. And `voice_enable 0` kept stale speakers on
  a move. Now the set holds only when the pass is on the same tick, with no jump and no landing. Tests cover a step
  on, a seek forward and back into the speech, a step back, the host landing while paused, and voice off on and off
  the frame. A test also covers the hop from the window's pause to the presenter.
  - *Each of the three checks has its own failing case* (*measured* by sabotage in round 13, one check removed at a
    time). Without the reset after a landing, `Update_TheHostLandingWhileFrozen_ShowsItsSpeakers` fails. Without the
    same-tick check, the step on to 21 fails, with voice on and with voice off. Without `!jumped`, voice off with a
    seek onto the paused tick fails. With voice on, a jump always lands, so that check matters only with voice off.
    The step back to 15 is not a jump, so it fails only when both the tick check and the reset are removed. Either
    one alone clears the hold. The seeks to 40 and 60 are jumps, so `!jumped` also clears them. They fail only when
    all three checks are removed. Both results were measured in round 13's rerun.
  - *A defect found on the way:* round 12 read the window's pause from `Window.Frame()`, which throws for a
    sound-only caller with no window. Four existing `ViewerPresenter` tests failed on it. A missing window now reads
    as not paused.
- **The speaker walk starts at the demo's first tick.** Its first pass is a landing, and a landing replays the paint
  clock from `FirstTick`, so starting at the tick before the first packet never left the clock out of phase (Sonnet's
  concern is false). But it left a guard that no test could fail. The walk now starts at the playthrough's own first
  pass. Before the first packet it only paints, as every later idle tick already did.

#### The walk's clock and the landing's (round 12 review, rejected)

Fable's concern was that the walk passes `tick × (double)interval` as the wall time, and each played pass takes the
difference of two such values, while a landing passes `Interval` directly. At 0.015 and a long silent prefix on the
2011 paint, it said, `(long)_played` could flip and one paint could come out 4 samples off.

That cannot happen (*arithmetic*). `Interval` is a float, so as a double it has at most 24 significant bits. Its
product with an integer tick below 2^29 needs at most 53 bits, so `tick × interval` is exact in a double. The difference
of two exact neighbours, `(t + 1) × interval − t × interval`, is then exactly `interval`, which is the value a landing
passes. The two clocks feed the mixer identical doubles, and no test can tell them apart. The walk's comment now says
so.

#### Where the round 11 text above was right

The 0x5800 cap and the ring's own read (`Voice_GetOutputData`) are unchanged. Each read is now asked for by a paint
of the whole mixer, in the counts above. `index + 7` and `+ 8` are still the two channels, but which one a sound uses
is now decided once a demo (the entchannel bullet above).

### Group H, probes (2026-12-12)

**The inventory.** `git grep -l -E "DemoTimeline|TimelineMoments"` over `tools/Tf2DemoSalvage.Probe` at `a79958bf6`
names 137 files. Ten are not probes to move. Five are shared helpers (`DemoCorpus`, `EntityTracks`, `PovMatch`,
`ProbeInstall`, `RecorderGate`) and one is a census helper (`DecodeCensus.cs`). Four name the timeline in a comment
only (`baseline`, `entity-census`, `entity-overrun`, `packet-tick-order`). All ten stay as they are. That leaves 127
probes, each read for what it asks of the timeline: the members it calls, its summary, and its doc comment.

**What "through the demo player" means today.** Production's moment source is still `TimelineMoments`. Its
`PlayersAt` and `PropsAt` start from the timeline's sample. The host then replaces only two things for the
`PlayedClasses`: the pose, and the placement (origin and eyes). Every other `ScenePlayer` and `SceneProp` field is still
the timeline's sample in production, as it is in the probe. The host answers with the same typed value as the
timeline in three places only:

- `DemoHost.Frame`, a `TimelineFrame` (group B).
- `DemoHost.Tonemap`, a `TonemapFeed` (group B).
- `DemoHost.HudHeard`, with `Events`, `Messages` and `Sounds` (group C).

The recorder's inputs are a fourth place, but no probe walks them yet: see `recorder-prediction-gaps` below.

**The rules, in order; a probe takes the first that fits:**

| class | rule | probes |
|---|---|---|
| a, moved | Its question is a value the host already holds as the same type, and it read that value off the timeline. Moved to the host, played one tick a frame. | `autoexposure`, `buildings`, `round-timer`, `static-sounds` (4) |
| b, deleted | Its subject is the timeline itself: the whole-demo build, its cost, its heap, its part-way snapshot, or its sampler's latches, stamps, caches, pause hold and build-time `OnNewModel`. D283 deletes these and no group ports them: the host has its own interpolation, and the `playback-*` probes measure it. Their last numbers are in the findings that cite them. | `anchored-copy-cost`, `animation-latches`, `client-side-latch-search`, `control-stun-search`, `drawn-place`, `jump-cost`, `latch-clocks`, `latch-drawn`, `latch-lead`, `pause-hold`, `player-listing`, `pose-reset`, `rise-samples`, `same-tick-latch`, `sample-cost`, `sample-history`, `timeline-cost`, `timeline-heap`, `timeline-holders`, `timeline-resume` (20) |
| c, G | Seek, checkpoints, windows or rewind. Or the timeline is the probe's control (the host against the timeline). Or it reads a whole-demo list that the group G fallback still holds. Or it measures decode through the timeline's build. These go with the timeline. | `camerapath`, `checkpoint-pass`, `checkpoint-walks`, `decode-cost`, `demo-player-rewind`, `host-frame-state`, `hud`, `objectives` (whole-demo escort and touch change lists), `playback-animated`, `playback-doors`, `playback-handles`, `playback-players`, `playback-projectiles`, `recorder-prediction-gaps` (prediction's timeline-list path, the group E fallback), `recorder-seek-scan`, `reversehud`, `rewind-cost`, `seek-pose`, `seek-scan`, `timeline-fingerprint`, `timeline-windows`, `vision-reverse`, `volume-ramp` (the mixer's timeline fallback), `window-gestures` (24) |
| c, A's last step | It reads `ScenePlayer` or `SceneProp` fields, or a per-tick player record, that production still takes from the timeline's sample. The host does not build those fields yet. They move when the player implements `IMomentSource` itself. | `anim`, `anim-slot`, `animevents`, `beam-view`, `carried`, `charge-glow`, `child-before-parent`, `cluster-path`, `conditions`, `crit-glow`, `cycle`, `effect-entities`, `flex`, `flex-extent`, `fov`, `ground-entity`, `id-target`, `instance`, `jitter`, `jumping`, `model-changes`, `move-parent`, `move-yaw`, `observer`, `orphan-children`, `player-churn`, `player-teams`, `player-track`, `pose-layers`, `poseparams`, `portal-windows`, `projectiles`, `prop-churn`, `props`, `recycled-slot`, `reentry-fields`, `scene-wire`, `simlag`, `spy-draw`, `step-gate`, `trails`, `transitions`, `usercmd-ack`, `viewer-census`, `viewmodels`, `wire-cycle` (46) |
| c, C's rest | Temp entities and other event lists that are not on the host yet. Or, for `roster`, the host's roster, which stays private to `DemoHost`. | `entity-impacts`, `explosions`, `heal-beams`, `lasting-blood`, `roster`, `rope-events`, `tracers`, `world-decals` (8) |
| c, D | A content census. It uses the timeline only to list the models, items and weapons a demo holds, which the precache tables will answer. | `activity-tuples`, `attachments`, `attribute-census`, `autoplay`, `bodygroups`, `bone-flags`, `econ-effects`, `hud-model-loads`, `item-props`, `merged-attachments`, `paint`, `prop-models`, `texture-reads`, `vision-choices`, `vision-poses`, `weapon-models`, `weapon-questions`, `worn` (18) |
| c, F | Corpses. | `cloak`, `corpse-record`, `corpses`, `moment-dump` (4) |
| c, voice | Voice. | `speech-duck`, `voice-memory`, `voice-roundtrip` (3) |

So 4 are moved, 20 deleted and 103 left. Three of the probes left are named outside the tool and must keep building:
`CameraPathProbe`, `CycleProbe` and `StepGateProbe` are used by `Corpus.Tests`. `DrawnPropProbe` and `ViewerCensusProbe`
are cited in production comments.

**The trade in rule b.** The timeline's sampler still draws every class not in `PlayedClasses` until group G lands.
The deleted latch and stamp probes were before-and-after diff tools for that sampler (B876, B880, B891). If a sampler
change is needed before G, restore the probe from git: the deleting commit is named below.

**The four moves, with their controls.** Each probe was run on gcor `z1800.dem` before and after the move. The
moved probes play the host as the snapshot walk does (`DemoPlayback.WalkFrame`): one tick a frame, every frame drawn,
through `HostTicks.Frames`. That is not the live viewer's route, `DemoPlayback.AdvanceTo`. The walk throws if a landed
tick is not the one after the last, or if 10,000 frames pass without a new tick. Before the move, each probe ran over
every tick from `FirstTick` to `LastTick`. *Measured:*

| probe | the control: something that must be present | before (timeline) | after (host, 57,550 landed ticks) |
|---|---|---|---|
| `buildings` | each builder resolves to a player held on that tick | 207,915 of 207,915 building-ticks; 4,669 change lines | 207,915 of 207,915; the same 4,669 lines, byte for byte |
| `round-timer` | a timer is read (z1800 is KOTH and names no HUD timer, so the old control is 0 of 0) | 0 of 0 named; 94 change lines | 0 of 0 named, a timer on 57,550 of 57,550 ticks; the same 94 lines |
| `autoexposure` | the controller changes | 5 changes | 5 changes, the same 5 lines |
| `static-sounds` | the sounds heard, and the waves read | 32,144 sounds; 6,674 one-shots, 49 loop starts, 1,604 stops; waves 125 of 126 | the same numbers |

No probe disagrees with its answer before the move.

**Review round 1 (2026-12-12).** Four seats reviewed the moves. What changed:

- Every control can now fail, and a failure exits 1. `buildings` fails on no building, no builder, or a builder the host
  does not hold. `round-timer` fails when no timer is read, or when a timer's name is not found (`found != named`).
  `autoexposure` fails when the entity table holds an
  `env_tonemap_controller` but the feed read no change.
- The review asked `buildings` to check the builder against the frame's own player list. That is not possible: the
  host reads its frame state with no players (`DemoHost`, the `ReadFrame` call passes `[]`). The probe checks the
  builder against the host's entity table instead.
- `round-timer` takes its interval through the HUD's own route, `HudStates.Interval`.
- `static-sounds` takes each frame's sounds as the sound presenter takes them: the span (last tick taken, tick played],
  `HudHeard.SoundSpan`, which `SoundPresenter.FromHost` now calls too. Its control is the host's own count of sounds
  added, `HudHeard.SoundsAdded`. Three cases would leave that count short: a late signon sound placed by
  `AddInTickOrder` at a tick already taken, a sound appended below the span, and a sound read on a stopping frame that
  does not move the tick.

The four probes, rerun after the round on `z1800`:

| probe | the control |
|---|---|
| `buildings` | 207,915 of 207,915 builders resolved; buildings on 50,867 of 57,550 landed ticks; the same 4,669 lines |
| `round-timer` | a timer on 57,550 of 57,550 ticks; the same 94 lines |
| `autoexposure` | 5 changes; a controller held on 57,550 of 57,550 ticks; the same 5 lines |
| `static-sounds` | 32,144 sounds taken of 32,144 added; every tally the same |

Each control was broken once, run, and restored with an inverse edit. Each failure exited 1 for its own reason:

- `buildings`, with the class name changed to `CTFPlayerX`: 0 of 207,915 resolved.
- `round-timer`, counting only lists over 99 timers: a timer on 0 of 57,550 ticks.
- `autoexposure`, with an empty feed: 0 changes.
- `static-sounds`, taking one sound fewer per span: 23,130 of 32,144.
- `HostTicks`, expecting a tick two ahead: the skip assertion threw at tick 0 to 1.
- The stall cap: set to 0, it did not fire, because every frame on `z1800` lands a new tick, the stopping frame
  included. With the comparison also made `>=`, the throw path fired: "the walk stalled at tick 0". (Round 5 deleted
  the cap: it cannot fire, see below.)

**References to the deleted probes.** Production counters that only the deleted probes read are removed (D180):
`ScenePropTrack.UpdatesMovedOrTurned` and `UpdatesHeld` (`latch-drawn`), and `InterpolatedHistory.PruneOnce` and
`ResetCount` (`same-tick-latch`). Comments that cited a deleted probe as live now say that it was deleted. The live run
instructions that name a deleted probe point here: `ControlStunCorpusTests`, `KeptSimulationTimeCorpusTests`,
`DemoTimelineSampleOrderTests`, `TimelineBuilderSnapshotTests`, `tools/corpus/manifest.json`, the two 2026-12-07 B920
measurement records, the memory entries `a-cached-timeline-samples-for-everyone` and
`instrument-bugs-outnumber-decoder-bugs`, `docs/verification/README.md`, the 2026-11-13 B613 load-phases record, the
two 2026-11-14 F12 records, and findings 55 and 80. `docs/RISKS.md` and `docs/DECISIONS.md` keep their history as
written.

**Review round 2 (2026-12-12).**

- `HudHeard.SoundSpan` and `SoundsAdded` have synthetic tests in `HudHeardTests`: an after tick equal to a sound's
  excludes it, a through tick equal to a sound's includes it, an empty span has Start equal to End, an insert below the
  tail counts, and `Forget` leaves the count alone. `HudStates.Interval` has two tests: 0 falls back to
  `ScenePropTrack.Tf2TickInterval`, a positive interval passes through. Dropping `AddInTickOrder`'s count failed the
  insert test; making the span's end `<` failed both bound tests.
- `static-sounds` also fails when the host added no sound, where an equal count proves nothing. Its count of
  forgotten spans is gone: on a walk of one tick a frame it cannot fire, and the count check already catches a loss.
- `HostTicks` stall and skip guards were reworked; rounds 3 to 5 replaced them, see below.

**Review round 3 (2026-12-12).** `HudStates.Interval` has a test for a negative interval, which falls back like 0. The
`HostTicks` changes of rounds 2 to 4 are superseded by round 5.

**Review rounds 4 to 6 (2026-12-12): what `HostTicks` does now.** It hands back the host and its frame state for every
frame from the host's first frame state on, one tick a frame. Frames before the first frame state are not handed back,
and none is skipped after it: `DemoHost.Frame` is set by the first entity snapshot the host applies and never cleared.
It throws only when a frame's tick is neither the next one nor 0, the tick a `dem_synctick` restarts at
(`DemoPacketReader` sets `TickOffset` to the host tick). It has no stall guard: the playback tick is the host tick less
that offset, and a frame of one interval runs exactly one host tick, so the tick rises every frame. On this route
only a `dem_synctick` moves the offset (a skip also moves it, `DemoPacketReader.cs:147`, and the walk never skips),
and the reader consumes each one, so the walk ends for every packet tick the host
count can reach. A packet tick near `int.MaxValue` is never reached, because the host count would wrap first.

Round 6 dropped `Landed` from what the walk hands back. It was false only when a `dem_synctick` was read on two
frames in a row, which no real demo does and no test reached, so the probes' branches on it were dead. The probes
now count the frames handed back.

`HostTicksTests` (Corpus.Tests, which references the probe tool) walks synthetic demos through a bytes overload, which
the path overload calls. A plain walk yields ticks 1 to 5. A `dem_synctick` after packet 2 yields 1, 0, 1,
2, 3, 4, 5 and does not throw. Removing the `at != 0` allowance failed the sync test with "skipped from tick 1 to 0".
Running two intervals a frame failed both tests ("skipped from tick 2 to 4", "from tick 0 to 2"). A demo file cannot
force that skip on this route, because nothing in a file moves the offset forward. So the skip check is proven by
breaking the walk, not by an authored demo.

**Why six rounds (D269).** `HostTicks` was an instrument fixed by reading, with no test of its own. Each round added a
guard, and a later review showed it could not fire: the stall cap, `lastSeen`, `pending`, and then `Landed` itself. The method changed in
round 5: delete what cannot fire, then pin what is left with synthetic tests that predict exact tick lists.

**Restoring a deleted probe.** The deletions and the first moves are one commit. Find it with
`git log --diff-filter=D -- tools/Tf2DemoSalvage.Probe/Probes/LatchClocksProbe.cs`, then check the file out from its
parent.

### Group F, corpses (2026-12-12)

**The engine's route, read from the SDK before any code** (`src/game/client/tf/c_tf_player.cpp`; the clangd MCP was
disconnected this session, so the functions were found by text search and read in place).

- **The corpse is a networked entity the client entity list creates.** The server's `CTFRagdoll` is sent to everyone,
  `UpdateTransmitState` returning `SetTransmitState( FL_EDICT_ALWAYS )` (`server/tf/tf_player.cpp:411-416`). On the
  client it is a `C_TFRagdoll`, constructed when a packet's entities create it. Its constructor records
  `m_bCreatedWhilePlaybackSkipping = engine->IsSkippingPlayback()` (`:583`).
- **It is built once, on the creating data update.** `C_TFRagdoll::OnDataChanged` does its work only for
  `DATA_UPDATE_CREATED` (`:1157-1266`); every later update only resets `m_nRenderFX` when ragdoll physics is off
  (`:1267-1274`). The created event is queued (`AddDataChangeEvent`, `c_baseentity.cpp:4978`; once per entity,
  CREATED overriding CHANGED, `cdll_client_int.cpp:2020-2041`) and runs at the frame's `ProcessOnDataChangedEvents`
  (`:2051`, called from `FRAME_RENDER_START` at `:2194`), after every packet the frame read. *Corrected in review round
  1:* this said "as the host already runs it", but round 0 described the corpse as its packet was read; it is now built
  at that event (`CorpseFeed.DataChanged`, run by `DemoHost.RunFrame` right after `ProcessOnDataChangedEvents`). So
  everything `CreateTFRagdoll` copies is read once, from the player as the client holds him at the end of the frame:
  the class model unless `ShouldDrawSpyAsDisguised()` (`:688-699`), the skin from `m_iTeam` (`:712-719`), the head,
  torso and hand scales (`:701-706`), the player's interpolated history, render angles, sequence and playback rate
  when he is not dormant (`if ( pPlayer && !pPlayer->IsDormant() )`, `:748`) and not the local player (`:757-767`), or
  his render origin and `RagdollSpawn` for the local player (`:768-787`), or `m_vecRagdollOrigin` and
  `m_vecRagdollVelocity` with no player (`:795-803`). Then `m_nBody = pPlayer->GetBody()` (`:789-793`), the death
  sequence roll (`:810-860`), `StartFadeOut( cl_ragdoll_fade_time )` (`:863`), the wearables
  (`CreateBoneAttachmentsFromWearables`, `:869`), and `InitAsClientRagdoll` from the player's bone arrays (`:882-921`).
- **A gibbed death breaks instead** (`:1235-1237`): `CreateTFGibs` calls `CreatePlayerGibs` from
  `m_vecRagdollOrigin` along `m_vecForce + m_vecRagdollVelocity` (`:1101-1106`) and then ends the ragdoll
  (`EndFadeOut`, or `kRenderNone`, `:1124-1133`). A decapitation adds `CreateTFHeadGib` (`:1242-1258`), and every
  created corpse drops its wearable gibs (`CreateWearableGibs`, `:1264`, `:1139-1149`).
- **The one-second guard is dead in a demo.** `bCreateRagdoll` is cleared when the player (or, with no player, the
  local player) was created within `TIME_TO_TICKS( 1.0f )` of `gpGlobals->tickcount` (`:1163-1184`). But the next
  statement overwrites it while a demo plays: `bCreateRagdoll = !m_bCreatedWhilePlaybackSkipping` (`:1190-1193`). So a
  demo builds every corpse it receives, including those of the first full packet, unless the corpse was created while
  `demo_gototick` was skipping.
- **What a skip does.** A corpse created during a skip is never built: no model, no ragdoll, nothing drawn (`:1190-1193`,
  with the comment's reason, the queued `OnDataChanged` of a corpse that died before the first frame). Our seek is a
  replay, not a skip (D270), so this branch is never taken here, as the skip gates of group C are not. Where a corpse
  is made during a demo skip, D250 keeps its ragdoll anyway, above Valve (`docs/ABOVE-VALVE.md`); the host has no skip
  entry point of its own, so the host path cannot reach that case yet, and the D250 row's test stays on the timeline.
- **A corpse released before its event runs is never built.** `~C_BaseEntity` calls
  `ClearDataChangedEvent( m_DataChangeEventRef )` (`c_baseentity.cpp:986`; `cdll_client_int.cpp:2044-2048`), so a
  corpse created and deleted inside one frame never reaches `OnDataChanged`.
- **How it ends.** `ClientThink` fades it: re-armed at a third of `cl_ragdoll_fade_time` while `IsRagdollVisible`
  (`:1531-1546`), removed by `EndFadeOut` once `m_fDeathTime` passes (`:1548-1553`, `:1634-1660`). The entity itself
  goes on being received until the server deletes it, and a dormant entity is not drawn.

**What follows.** A corpse is client state made at the moment its entity is created, from what the client holds then.
Nothing about it needs the rest of the demo. The timeline's `Corpses` list knows two things the engine does not: each
corpse's last tick, which is the future, and its later updates, which re-describe it (the yaw, the worn gear, the model)
where the engine does not.

**On the host.** `DemoHost.Corpses`, a `CorpseFeed`. Every `CTFRagdoll` the host's table creates is queued as its
packet is read and built at the frame's data-change event, by `DemoTimeline.DescribeCorpse`, the function the timeline
builds its corpses with, so the two cannot disagree on a rule. One released before the event (a `Delete`, a new object
in its slot, a full packet that omits it) is never built: it stays in the list as a placeholder that ends before it
begins and is never drawn, so each later corpse keeps its place. The worn and carried gear is walked over the host's own
table (`PlayerChild`), filtered to the dead player's children, and a wearable's model takes the timeline's own route:
its creation model validated (`TfWeaponModels.WornModel`, the `ValidateModelIndex` overrides and the parachute rule
extracted into one function, `Validated`, that the timeline's prop tracks also call).

**When a corpse's hat picks its vision model** (read from the SDK, review round 3). A living wearable runs
`ValidateModelIndex` at three points:

- its update's `PostDataUpdate` (`c_baseentity.cpp:2609`);
- every draw (`C_BaseAnimating::DrawModel`, `c_baseanimating.cpp:3195`, TF only);
- `C_BasePlayer::UpdateWearables` (`c_baseplayer.cpp:2906`).

Each reads `g_nLocalPlayerVisionFlags`, which is set once a frame, so each uses the flags of the render before it.
`CreateBoneAttachmentsFromWearables` then copies the model NAME of `pItem->GetModel()` into a new `C_EconWearableGib`
(`c_tf_player.cpp:10219`, `SetModelName` at `:10232`). That model is whatever the wearable's last validation left. The
gib is a `CEconEntity` (`econ_wearable.h:107`). It overrides no `ValidateModelIndex`, and its `m_nModelIndexOverrides`
are never set, so its own per-draw validation (`c_baseentity.cpp:2494-2532`) ends in `SetModelByIndex( m_nModelIndex )`
and keeps the copied model.

The model is therefore baked when the corpse is made, with the flags of the render before that tick. It is not chosen
per frame. A later change of vision, or of the watcher's `tf_spectate_pyrovision`, does not reach a corpse already made.

So both lists keep each worn item's choices (`SceneWornItem.Vision`). Those are the wearable's `ScenePropTrack.Vision`
on the timeline and the same `TfWeaponModels.VisionOf` on the host. The drawn scene resolves them in one place,
`RagdollProps.Worn`, with `TimelineMoments.CorpseGearVision(corpse)`: the flags of the drawn render before the
first tick, with `tf_spectate_pyrovision` as that render read it (`LocalVisionHistory.DrawnBefore`, over the drawn
playback's renders and `ConVarPlayback.RenderedWith`; round 4, below). The presenter now computes a frame's flags before its props, as
`OnRenderStart` (`cdll_client_int.cpp:2151`) precedes the `OnDataChanged`s that build its corpses (`:2194`).

*Corrected in review round 3:* round 3's first version kept each tick's answer from its first ask. That made the answer
depend on the order of asks, and it is not what TF2 does. TF2's rewind reloads the file and replays it with the cvar as
it is then, so the corpse is made again by a new render. The answer is now the drawn playback's since its last reload,
with nothing kept across one: a rewind or a jump recomputes it, and a jump's landing renders its replay with the cvar at
the jump. Held by `PropsAt_ACvarChangeAfterTheCorpse_KeepsTheModelItWasMadeWith`,
`PropsAt_ACorpseRemadeByARewind_TakesTheCvarOfTheReplay` and `PropsAt_AJumpPastAnUndrawnCorpse_TakesTheCvarOfTheLanding`,
each against a playthrough with the cvar fixed. *Corrected before that, in round 3:* round 2 resolved the flags on the
host through a delegate and left the timeline's corpses with the wearable's build-time model. The two lists then
disagreed under `tf_spectate_pyrovision`, and a hat swapped when a jump landed (D270). Held by
`PropsAt_ACorpsesHat_WearsTheFlagsOfItsCreation` (both lists, both cvar values) and
`Fill_ACorpseDrawnLater_AsksForItsFirstTicksFlags`. A corpse made at the first packet has no render before it and wears
the wire's model.

**One thread.** `CorpseGearVision` is called only from `PropsAt`, and `VisionFrameAt` only from the presenter's
`DrawnVision`, both on the frame thread (`MomentPresenter.cs`). The HUD's `VisionPlayedBefore` runs on that thread too
(`FramePresenter.Hud.cs`, its frame resolve). The HUD's background task builds `HudStates.Step` and reads no vision. So
none of the three takes a lock. That contract is written on `CorpseGearVision`; a caller on another thread breaks it.

**Which choices, and which parachute, the last validation used** (review round 3, items 4 and 5). The gear copies what
the wearable's last `ValidateModelIndex` left. If an update in the corpse's packet or later in its frame ran the
wearable's `PostDataUpdate`, that was the last validation: with the creating update's choices when that update made it
(`VisionModels.AtCreation`: `m_nWorldModelIndex` is still 0, so no translation and no parachute), else every choice.
Otherwise the last validation was the frame before's draw, with every choice. `EntityState.UpdatedInPacket` tells the
two apart. `JustCreated` alone could not, because it stays set until the entity's next update. Round 3's first version
asked `JustCreated` alone, so a hat created at spawn and never updated again was resolved as if it were new at the death.

The B.A.S.E. Jumper's pack is chosen by its owner's `TF_COND_PARACHUTE_ACTIVE` (`tf_item_wearable.cpp:476-494`). The
death clears every condition in the tick that makes the ragdoll: `CTFPlayer::Event_Killed` calls `CreateRagdollEntity`
(`server/tf/tf_player.cpp:12759`), then `m_Shared.RemoveAllCond()` (`:12764`). So the corpse's packet carries the
owner without the condition (*read from published source*). A pack that packet updates validates with the condition
cleared, and closes. Any other pack was last validated by the frame before's draw, with the condition held, so it stays
open. Both lists keep the players the frame before drew holding the condition (`TfWeaponModels.NoteParachute`), and
`WornAtDeath` reads that set unless the pack was updated at the death. Held by
`RunFrame_AParachutistsPackNotUpdatedAtDeath_IsOpenOnBothPaths`, `RunFrame_AParachutistsPackUpdatedAtDeath_IsClosedOnBothPaths`,
`RunFrame_AWearableNewInTheCorpsesPacket_TakesItsCreationsModelOnBothPaths` and
`RunFrame_AWearableMadeBeforeTheCorpse_TakesItsTranslationOnBothPaths`. *Not modelled:* a pack that was not drawn the
frame before, such as the recorder's own in first person, whose last draw was earlier.

*Corrected in review round 4 (item 1):* round 3 compared each wearable's last update with the corpse's own LAST update.
A corpse made in a host frame's first packet and updated in its second then called a wearable updated in the first
packet older than the frame, and took the frame before's draw; the engine ran that wearable's `PostDataUpdate` in the
frame, before every `OnDataChanged`. "Validated in the corpse's frame" is now an update after the packets read before
the frame (`GearValidation.PacketsBefore`: the host's last `DataChanged`, the timeline's last command). And a pack so
validated takes the condition as ITS packet left the owner, recorded as each packet is applied, not as the frame's last
packet left him: the case round 3 filed as not modelled. The timeline's frame is a read tick (a command until round 5) and
the host's a host frame,
and the two agree on both cases (`RunFrame_ACorpseUpdatedLaterInItsFrame_TakesThePackItsFrameValidated`,
`RunFrame_APackValidatedBeforeTheDeathInOneFrame_TakesThatPacketsCondition`, each the other's control).

*Corrected in review round 4 (item 6, GLM):* the timeline described a corpse at its creating packet, so a pack updated
in a LATER packet of the same frame read as not validated, while the host, describing at the frame's `DataChanged`,
read it as validated — the engine's answer, since every `PostDataUpdate` of the frame precedes its `OnDataChanged`s
(`c_baseentity.cpp:2609`, `cdll_client_int.cpp:2194`). The timeline now describes a corpse made in a command again after
the command's last packet, the same boundary as the host's frame when a host frame is one command. Held by
`RunFrame_APackUpdatedAfterTheCorpseInItsFrame_IsClosedOnBothPaths`, the pack sent in a second packet of the corpse's
command. A host frame spanning several ticks still differs from the timeline's tick a frame, as the corpse's yaw does
(`RunFrame_AFrameOfTwoPacketsWithATurn_DescribesTheCorpseFromTheSecond`): the timeline cannot know the frame rate, which
is why every per-frame reader takes the host's list once it has a frame (round 6, below).
The re-describe pass was replaced in round 5 by one state machine on both paths, its frame a read tick (below).

**A spy whose death ends his disguise validates his gear again in the corpse's own frame** (review round 4, item 4;
*read from published source*). `C_TFPlayer::OnPreDataChanged` stores `m_bDisguised = InCond( TF_COND_DISGUISED )` at
his first update of the frame (`c_tf_player.cpp:4386`; corrected in round 5, below), and `OnDataChanged` runs `UpdateWearables` — `ValidateModelIndex` on every
wearable, `c_baseplayer.cpp:2899-2911` — when that differs from the condition now (`c_tf_player.cpp:4591-4597`). The
block sits inside `if ( !IsHLTV() )` (`:4557`), but `C_BasePlayer::IsHLTV` is `IsLocalPlayer() && engine->IsHLTV()`
(`c_baseplayer.cpp:527-530`), so it is skipped only for SourceTV's own local player, never a dying spy. The death clears
the condition (`tf_player.cpp:12764`). `ProcessOnDataChangedEvents` runs the frame's events in the order each entity
first queued one (`cdll_client_int.cpp:2020-2067`), and a packet queues in wire order, so the player's event runs before
the corpse's whenever his update came in an earlier packet of the frame or at a lower index in the same one — the usual
case, since players hold the low slots. Then every wearable the corpse copies was last validated with that frame's own
render (`:2151` precedes `:2194`) and the cvar it read, with every choice and the owner after every packet.
`GearValidation.Revalidates` decides it on both lists, `SceneRagdoll.GearRevalidated` carries it, and
`CorpseGearVision` then asks `LocalVisionHistory.DrawnAt` instead of `DrawnBefore`. Held by
`RunFrame_ASpyUndisguisedByHisDeath_RevalidatesHisGearOnBothPaths` (controls: still disguised; undisguised in the frame's
packet after the corpse's) and `PropsAt_ACorpseWhoseDeathEndedADisguise_TakesItsOwnFramesCvar`.

**The render before is the LAST at its read count, with the cvar it read** (review round 4, items 2 and 3). Round 3 took
the first render at a read count and keyed the cvar on the commands read before a change. Both are wrong away from one
frame a tick. Above the tick rate, or paused, a frame reading nothing new runs the first frame's `OnDataChanged`s and
renders again, and the next draw validates with that render's flags and the cvar it read; and a frame reading two ticks
with a cvar change draws none of them with the new value until its own render. The render log now keeps the first and
last render per read count (`VisionRenders.LastAt`, `FirstFrom`), and `ConVarPlayback.Rendered` notes each render's
value by its read count, so `DrawnBefore` asks the value of the very render it found. Held by
`DrawnBefore_TwoRendersAtOneReadCount_TakesTheLast` and the five `DrawnBefore_ACvarFlip_TakesTheValueItsRenderRead`
cases (above the tick rate, paused, in the corpse's two-tick frame, the tick before, the corpse's own frame).

**Round 5: one state machine for the corpse's frame** (D269, the fifth round on one boundary). Rounds 1 to 5 each found a
fault where the timeline and the host disagreed about a corpse's frame, and each time the cause was the same: the
corpse's lifecycle was written twice, once in `CorpseFeed` (`Observe`, `DataChanged`, release) for the host and once in
`DemoTimeline.RecordProp` and a per-command re-describe loop for the timeline. The method changed instead of the patch:
the timeline's builder now owns a `CorpseFeed` too, calls `Observe` after each packet and `DataChanged` at its frame
boundary, beside `EndFrame`, and its own corpse list, replacement map and re-describe loop are gone. The timeline's frame
is a read tick: two commands at one tick are one frame, as a host frame reads every command through its tick
(`RunFrame_APackUpdatedByASecondCommandOfTheCorpsesTick_IsClosedOnBothPaths`). Then, on the one path
(*read from published source* unless marked):

- **`m_bDisguised` is the condition before his first update of the frame.** `OnPreDataChanged` runs only when an entity's
  event is newly queued (`c_baseentity.cpp:2153-2157`, `cdll_client_int.cpp:2026-2035`); round 4 overwrote it at every
  packet. Both directions are held: cleared by the frame's first packet and updated again by its second, revalidated;
  disguised by the first and cleared by the death in the second, not
  (`RunFrame_ASpyUpdatedTwiceInHisCorpsesFrame_TakesHisDisguiseBeforeTheFirst`).
- **A wearable's creation lasts until its `DATA_UPDATE_CREATED` event runs**, not until its next packet:
  `m_nWorldModelIndex` is 0 until then (`tf_item_wearable.cpp:796-806`), and `CREATED` overrides `CHANGED`
  (`cdll_client_int.cpp:2028-2030`). `EntityState.JustCreated` clears at the next packet, so a wearable created and
  updated in one frame lost its creation's choices; `GearValidation.CreatedThisFrame` keeps them for the frame
  (`RunFrame_AWearableCreatedAndUpdatedInTheCorpsesFrame_TakesItsCreationsModelOnBothPaths`). The pack's parachute
  follows, since the creation's choices name no owner.
- **A revalidated corpse's wearable made in the same frame** validates with the creation's choices when the spy's event
  runs before the wearable's, and with the translation when after (`QueuedBefore`); round 4's `!revalidated` guard gave
  the translation either way (`RunFrame_AWearableMadeInARevalidatedCorpsesFrame_TakesTheModelItsEventOrderLeaves`).
- **A client object a full packet or a new serial recreates is new**: `m_bDisguised` false, no queued event, nothing
  drawn. `GearValidation.Packet` releases the index at a `Delete` or a `JustCreated` (B877) and the serial-keyed
  `Forget` is gone (`RunFrame_ASpyRecreatedByAFullPacketBesideHisCorpse_DoesNotRevalidateHisGearOnBothPaths`).
- **A released object takes its queued event with it** (`~C_BaseEntity`, `c_baseentity.cpp:986`), so a new object in the
  slot queues where it is made, not where the old one did
  (`RunFrame_ACorpseRemadeInASlotQueuedEarlierInItsFrame_QueuesAfterTheSpyOnBothPaths`).
- **The host places a corpse at the tick its packet is read** (`EntityStateTable.ReadAt`), as the timeline does: a
  corpse in the recording's first full packet is born at 0, not at the packet's block tick
  (`RunFrame_ACorpseInTheFirstFullPacket_IsBornAtPlaybackStartOnBothPaths`; on `z1800` that packet is at demo tick 6 and
  holds no corpse, so the corpus comparison could not see it).
- **A host frame shown again renders once** (`cdll_client_int.cpp:2151`, `:2194`): the show again replaces the show, so
  the count's first render takes the cvar of the show again (`ConVarPlayback.Rendered`, `VisionRenders.ReplacedFirst`;
  `DrawnAt_TheCorpsesFrameShownAgainWithTheCvarOn_TakesTheShowAgain` and its `Off` pair).

*Corrected in review round 6:* round 5 still left two remnants of the old split. The revalidation took only a disguise
that ENDED in the frame, where the engine's test is `m_bDisguised != InCond( TF_COND_DISGUISED )` (`c_tf_player.cpp:4591`),
either way: a spy disguising in the frame of a feigned death's ragdoll is revalidated too
(`RunFrame_ASpyDisguisingInHisFeignedDeathsFrame_RevalidatesHisGearOnBothPaths`). And the timeline described a corpse's
children from its prop tracks, whose parent was resolved at each track's last update, while the host resolved it at the
build. Gear sent once, before its owner existed, therefore hung off nobody on the timeline. Both paths now describe each
child at the build with one rule (`PlayerChild.Describe`;
`RunFrame_GearSentBeforeItsOwnerArrived_IsOnHisCorpseOnBothPaths`). A corpse made and replaced in one frame lists its
placeholder before its successor (`RunFrame_ACorpseMadeAndRemadeInOneFrame_ListsThePlaceholderFirstOnBothPaths`). A
checkpoint taken between a corpse's packet and its frame's events carries the pending build, so a window from every tick
lists the whole build's corpses (`Window_FromACheckpointAtEveryTick_ListsTheWholeBuildsCorpses`, D270).

*Corrected in review round 6 (Sonnet):* the drawn bodies took the host's list, but the death camera
(`ObserverRagdolls.Of`), the freeze cam's callouts (`FreezeCalloutSources`) and the decapitation sound still read the
timeline's during play. Below the tick rate a host frame reads several ticks, and a corpse made and deleted inside one is
never made on the host — `OnDataChanged` runs once a frame (`cdll_client_int.cpp:2020-2041`) — while the timeline,
reading one tick a frame, makes it, aims the death camera at it and schedules its `TFPlayer.Decapitated`. Every per-frame
reader now takes `TimelineMoments.CorpsesAt`, and a scheduled client-made sound from a corpse the host holds only as a
placeholder does not play (`DecapitationSounds.Kept`, in `SoundPresenter.FromHost`). *Superseded in the round 7
follow-up below:* the placeholder then had no player, so the camera's `Latest` and the callouts' gibs passed it by; it
now keeps its player and feign death. Blood was already held: it is drawn only at a drawn body's head
attachment. Held by `CorpsesAt_ACorpseMadeAndDeletedInsideOneHostFrame_GetsNoDeathCameraAndNoSound`, the timeline's list
its control.

*Corrected in review round 7 (Sonnet):* that test called the readers itself, so the wiring could be reverted with the
suite green. The death camera is now held through the viewer: a session plays the demo at the rig's 0.1-second frames,
one host frame reads 105 and 106, and `ViewerPresenter.CorpseOf` finds no corpse at 105
(`CorpseOf_ACorpseMadeAndDeletedInsideOneHostFrame_IsNoDeathCameraTarget`). The sound gate ran only on a span the host
covered; it now runs on every branch of `SoundPresenter.FromHost`, a skip's and an uncovered span's included, and is
held through `SoundPresenter.Update` (`Update_ADecapitation_PlaysOnlyForACorpseTheHostBuilt`, four cases). It also
dropped any client sound of the corpse's entity and tick; the decapitation now carries its script
(`SceneSound.Script`) and only it is dropped (`Update_AnotherClientSoundOfANeverBuiltCorpsesEntityAndTick_IsPlayed`).
*Corrected in review round 7 (Gemini):* "blood was already held" was wrong. The blood decided which places bleed from
the timeline's corpse in each place, its player, team and gib, and spurted at the host's body in that place; asserting the
places align held the creation, not those fields. It now reads the drawn list itself (`TimelineMoments.CorpsesAt`,
the host's once it has a frame), and lists the bleeding places again when the list is replaced. Held by
`StepOver_ADecapitationTheHostNeverMade_DoesNotSpurt`: both places answer a `head`, the host's placeholder in the second
does not spurt, the timeline's list (no moment source) spurts in both, and one presenter that listed the timeline's
places at 104 lists the host's again at 106 rather than keep the second place, which the placeholder would answer.

*Corrected in review round 7 (Fable):* the sound gate matched a placeholder by slot and tick alone, so a slot made,
released and made again in one frame, a placeholder and a built corpse both at that slot and tick, dropped the built
one's sound, which the engine plays (`c_tf_player.cpp:1245`). A decapitation is now dropped only when a placeholder
holds its slot and tick and no built corpse does (`Kept_ACorpseRemadeInOneFrame_PlaysTheBuiltOnesSoundOnce`, on the
made-twice specimen). And a jump the host had yet to land (D284) kept the props on the timeline's but the corpses on the
stale host list it jumped from, so the death camera and the drawn bodies showed the old moment until the landing (D270).
`CorpsesAt` now takes the host's only when no jump is pending, as the props do
(`CorpsesAt_AJumpNotYetLanded_IsTheTimelinesAndFindsTheDeathCamera`).

*The sound's wiring in `ViewerPresenter.Sound` is now held through the session* (review round 7 follow-up): the rig's
install carries a `TFPlayer.Decapitated` script and a wave, so the schedule holds both corpses' sounds, and
`PlaySoundsOver` plays the second only when the host made it
(`PlaySoundsOver_ADecapitationOfACorpseTheHostNeverMade_IsNotPlayed`, `…TheHostMade_IsPlayed`; red with the corpses not
passed). *Corrected in review round 8 (Gemini, Sonnet):* that test asked at the host's playback tick, but the session
asks at the transport's (`ViewerSession.PlaySounds`, `_transport.CurrentTick`), and the corpses came from
`LandedHost(tick)`, which is the host only when it stands on exactly that tick. The two disagree on a real frame: the
header ends at 120, the transport stands on 120, and the host's float `host_frametime` lands a hair short, at 119. There
the corpses were none, and none kept every sound, so the decapitation of a corpse the host never made played while the
bodies, the blood and the death camera hid it. The sound now reads `CorpsesAt`, the drawn list, and the test asks at the
tick the transport was shown, with two cases on that last frame
(`PlaySoundsOver_ADecapitationTheHostNeverMadeOnAFrameOffItsTick_IsNotPlayed`, `…TheHostMadeOnAFrameOffItsTick_IsPlayed`;
red on the landed host's list; the control asserts the frame was off the host's tick). What was heard and the soundscape
stay on `LandedHost`: they are records of wire data, which the timeline holds for the same tick (the HUD's rule, D283
group B); whether a corpse was built is state of the host's frame, so it follows the bodies.

*Corrected in the same follow-up, the freeze callouts:* this note said the two lists give the callouts the same answer.
They did not. A placeholder had no player, so every walk of a player's corpses passed it by: the host found the death
before it, and a gibbed or decapitated first death's pieces, still simulated, were offered as the callouts' gibs. The
engine killed the player all the same, so his respawn purged them (`ClientPlayerRespawn`, `c_tf_player.cpp:7994`). The
placeholder now keeps the ragdoll's networked player and `m_bFeignDeath`, as its creating packet carried them
(`CorpseFeed._madeAs`), and threw nothing, which it did not
(`SpawnedGibs_AfterADeathTheHostNeverBuilt_AreTheTimelinesNone`, red with the player dropped). *Interpolated, not
arithmetic as first written (review round 8, Sonnet):* the engine never evaluates `m_hPlayer` for a ragdoll released
before its `OnDataChanged`, so which player the placeholder names is our rule, the built corpse's applied to it. From the
readers' code, `Latest`, `Before` and `Thrower` then choose the same place on both lists, because the places align (the
assertion in `CorpsesAt_ACorpseMadeAndDeletedInsideOneHostFrame_GetsNoDeathCameraAndNoSound`, red when the placeholder's
slot is moved) and they read the same fields: the first tick and feign death, which are networked, and the player, which
each list resolves at the end of its own frame and which can therefore differ (below). The callouts' two sources are then `roots` and `massCentres`, keyed by place and filled only for drawn
bodies, which are the host's, so a placeholder's place has neither on either list. One case still differs: a
placeholder that was a feign death that threw. The timeline built it, so its walk stops there. The host's does not, and
walks on to an earlier feign death's pieces, which is the engine's answer, since that `CreatePlayerGibs` never ran. The
wiring takes the host's list: `WithFreezeCallouts` hands `FreezeCalloutSources.Of` what
`FramePresenter.FreezeCalloutCorpses` gives, the host's list itself once it has a frame
(`FreezeCalloutCorpses_WithAHostFrame_IsTheHostsList`, red on the timeline's). *Corrected in review round 8:* "the list
is the lowest point it can be held" was wrong, because the call site in `WithFreezeCallouts` was not held: reverted to
`frame.Timeline?.Corpses`, the suite stayed green. The sources are non-empty only under corpse physics, which no frame-level
rig runs, so the test reads what the frame hands `FreezeCalloutSources.Of` instead (`FramePresenter.FreezeCalloutsOf`):
a freeze-cam state with a local player hands it the host's list
(`WithFreezeCallouts_WithAHostFrame_HandsTheCalloutsTheHostsList`, red on that revert; the control: outside the freeze
cam nothing is asked).

*Added in review round 8 (Fable), the gib walk:* `RagdollProps.ThrowsPieces` walks a player's feign deaths back from a
gibbing to find whether `m_hFirstGib` is still held (`c_tf_player.cpp:1070`, `:1102`). A placeholder ends the walk as its
packet made it: a real death there means a respawn since, which cleared the handle (`:7992-7994`), so the gibbing throws;
a feign one there left him alive and threw nothing, so the walk goes on to the earlier feign gibbing, and the gibbing
throws none (`Fill_ADeathAfterARealDeathTheHostNeverBuilt_ThrowsItsOwn`, `…AFeignDeathTheHostNeverBuilt_ThrowsNothing`,
`…APlaceholderNamingNobody_ThrowsNothing`). The placeholder's feign death is held through the feed
(`CorpsesAt_AFeignDeathTheHostNeverBuilt_KeepsItsFeignDeath`, on the fixture's new `feignDeath`; red with it dropped).

*Corrected in the next follow-up:* the placeholder's player was resolved when its packet arrived, so a dead player who
came back later in the same frame (deleted, then re-entered in a second packet after the corpse's) gave a handle-era
placeholder no player. `m_hPlayer` is an `EHANDLE`, looked up when used. A built corpse uses it in `CreateTFRagdoll`,
after every packet of the frame (`cdll_client_int.cpp:2194`). So the placeholder now keeps `m_hPlayer` and
`m_iPlayerIndex` as sent and resolves them at the frame's data-change events, by the built corpse's own rule
(`DemoTimeline.DeadPlayer`, `CorpseOwner`). Held by
`CorpsesAt_ANeverBuiltCorpseWhosePlayerArrivesLaterInTheFrame_KeepsHisIndex` (the fixture's new `playerHandle` and
`ownerReturnsAt`), red when resolved on arrival, and red with the handle dropped; the control is the timeline's built
corpse, resolved. *Interpolated:* the engine resolves no placeholder's player at all, since it never builds one; the rule
is the built corpse's, at the same moment.

*Review round 8 (Fable) asked that both lists agree when the player comes back in a LATER tick of the host frame.* They
do not, and they should not: each resolves at the end of its own frame. The host's frame reads 105 and 106, so at its
data-change events the player who returned at 106 is there and the placeholder keeps him. The timeline's frame is one read
tick, so it builds the corpse at 105's end, where `m_hPlayer.Get()` finds nobody (`c_tf_player.cpp:681-930`), which is
what a client reading one tick a frame does. One rule, two frames
(`CorpsesAt_APlayerReturningInALaterTickOfTheHostFrame_IsTheHostsAndNotTheTimelines`, red with the placeholder's handle
dropped). The timeline's answer is drawn only while a jump waits on the walk (D284), which draws the timeline's props as
well, so it is the stand-in's whole moment and not a mix.

*Corrected in review round 8 (Fable), the frame a jump lands on:* the walk runs on its own thread, so a jump the frame's
first reader found waiting could land at a later reader of the same frame. `FrameSequence` runs the moment (`Simulate`)
before the camera (`PlaceCamera`), and the camera's `SpectatorView.Observing` asks `eyes.PlayersAt`, which advances again:
the bodies were drawn off the timeline and the camera and the callouts read the host's. `TimelineMoments.HostFrame`, opened
and closed with the host frame by `MomentPresenter.HostFrame`, now keeps the first answer to the end of the frame, as the
engine's one `_Host_RunFrame` shows one moment. Held by
`CorpsesAt_AJumpTheWalkReachesMidFrame_StaysTheTimelinesUntilTheNextFrame`: the walk is stepped by hand to `dem_stop`
between the props and the players; red with the latch or with the presenter's call removed; the control is the next
frame, which lands. And a landed jump returns the host's list
(`CorpsesAt_AJumpNotYetLanded_IsTheTimelinesAndFindsTheDeathCamera`, which now lands it and is red when `Advance` does not
record the landing). `DecapitationSounds.Kept` is a loop now, which allocates nothing on a frame that drops nothing
(`Kept_ASoundDroppedBetweenTwoOthers_KeepsBothInOrder`; round 9 adds a drop at the start, two drops, and the same list
back when nothing drops, `Kept_DropsAtTheStartAndTwice_KeepsTheRestInOrder` and `Kept_NothingDropped_IsTheSameList`).

*Review round 9 (Sonnet, Fable), the last frame's tick.* Round 8 pinned the host at 119 on a frame the transport shows
as 120 and called it the float. Is that the engine's? *Decompiled:* `Host_FilterTime` (engine.dll `0x1801a1920`) keeps
`host_frametime` as a float, and `_Host_RunFrame` (`0x1801a5eb0`) widens it into the double remainder it divides by the
tick interval (itself a float). *Corrected in review round 10 (Fable):* round 9 said a float 0.1 runs six ticks where a
double's would run seven. It does not follow: `(float)0.1` is above 0.1 and the widened `0.015f` below 0.015, and both
push to more ticks, not fewer. *Measured* (the session rig, the remainder printed at each `RunFrame`): the frames before
run 7, 7, 6 ticks over 0.1 s each, and the float rounding of each frame time leaves the remainder a few hundred-millionths
of a second ahead, so the last frame before the transport stops starts at drawn tick 113.33333600, not 113.33333333. The
transport asks the host for exactly 120, and the viewer turns that into a frame time, `(120 − DrawnTick) × interval` =
0.09999995771795515 s (`DemoPlayback.AdvanceTo`). As a float that is 0.09999996, rounded down, so the remainder comes to
0.10499999672 s, 6.99999994 intervals: six ticks, the host on 119, and a remainder a hair above one interval (drawn tick
120.00000006). The next frame asks for 120 again, which is within a millionth of a second of the drawn tick, so nothing
more is run (`SameFrameSeconds`). *Arithmetic:* the engine's host, handed the same frame time, does the same, so the host
is not the divergence and is not changed. *Not read:* whether the engine's `numticks * interval_per_tick` is a float or a
double product, which moves the drawn tick by a hair and not the playback tick. What the engine never does is aim a frame
at a tick: its frame times are the wall clock's, and the frame after adds time and reads 120. The viewer's transport is
the divergence (B937): it derives the last frame's time from a target tick and then stops at the header's
`PlaybackTicks`, where the engine plays on to `dem_stop` (`CDemoPlayer::ReadPacket`).

*Corrected in review round 10 (Fable):* round 9 said the next item removed this divergence's cost. It moved it. The
sound no longer plays without its body, but a corpse made at 120 is now never built and its sound never plays, because
the host never reads 120; the engine reads it on the next frame and plays both. That cost is B937's.

*Review round 9 (Sonnet, Fable), a decapitation the host has not read yet.* The sound schedule is crossed on the
transport's tick and the bodies are built on the host's, so a decapitation made in (host tick, shown tick] crossed the
schedule before the host had read its corpse: `Kept` found neither a built corpse nor a placeholder and played it, with no
body, blood or death camera. Mid-demo the same: a corpse made at T and deleted at T+1, crossed in frame N, was a
placeholder only in frame N+1, too late to drop it. The engine emits `TFPlayer.Decapitated` from the ragdoll's
`OnDataChanged` (`c_tf_player.cpp:1239-1245`), when the host reads it. So `DecapitationSounds.BuildOf` now tells three
answers apart, built, never built and not read, and a sound whose corpse is not read waits in `SoundPresenter`'s list: it
plays in the frame the drawn list builds the corpse, is dropped in the frame it is a placeholder, and is forgotten on a
skip (`Kept_ADecapitationNotReadYet_PlaysInTheFrameThatBuildsItsCorpse`, the control built at once;
`PlaySoundsOver_ADecapitationPastTheTickTheHostRead_IsNotPlayed`, on the last frame; red when not read counts as built,
and red when a skip keeps the list).

*Review round 9, the latch's edges.* A seek's pre-roll poses one playthrough frame per tick inside one viewer frame
(`FramePresenter.Seek`), so `MomentPresenter.NextPreRollFrame` resets the latch with each
(`NextPreRollFrame_AfterAJumpWaited_AsksItAgain`; the control: the same frame still waits). A source set inside an open
host frame took the frame over, the old closed and the new opened. *Removed in review round 10 (Fable, D180):* the demo
load is the only setter of the window's source, and it runs outside `FrameSequence.Run`, so no production path reached
it; the forwarding and its test are gone. `CorpsesAt` does not land a jump itself: the sound stage runs after `Simulate`
(`FrameSequenceTests.Run_OverAFrame_FollowsTheEnginesStageOrder`), whose props land it. While paused no reader advances
(B399), so after a jump while paused the corpses stay the timeline's until play resumes, and the bodies with them, since
`RagdollProps` is filled from the same `CorpsesAt` (`CorpsesAt_AJumpWhilePaused_IsTheTimelinesUntilPlayResumes`; red when
a paused frame advances). That is the props' own rule. A drawn corpse's `PlayerIndex` can change when the jump lands, the
timeline's player for the host's: the same switch of the whole moment the props make on a pending jump, not a new one.

*Review round 10 (Fable, Sonnet), the waiting list and the seek's deck.* A seek whose pre-roll dealt the deck lands in an
update that need not be a skip (a pre-roll spread over frames lands after the frame that took the skip), so `Kept` did
not forget what waited, and a decapitation queued before the landing played again when play next crossed its corpse.
The landing now forgets the list (since round 11, what was queued before it; below; the control,
`Update_ADecapitationWaitingWithNoLanding_PlaysWhenItsCorpseIsBuilt`). The pre-roll and the landing dealt every
scheduled `TFPlayer.Decapitated`, where a played frame plays only a built corpse's, so a seek landed another deck than
the playthrough's (D270): both deal by the same rule now, the pre-roll's against its timeline's corpses (one read tick a
frame, as its ticks are) and the landing's against the drawn list
(`AdoptDeck_ADecapitationNeverBuilt_LandsWithThePlaythroughsDeck`; red with either list dropped). Dead code went with it
(D180): `Kept`'s `!repositioned` guard on queueing, since a skip's frame plays no scheduled sound. A frame the sound sits
out keeps the list, as it keeps every scheduled sound for the next pass (`SoundPresenter.SitOut`).

*Corrected in review round 11 (all four seats):* round 10 also deleted the `Schedule` setter's clear, saying a new
schedule's first pass is a skip. It need not be: a fresh move that was a played step makes `FrameSkip.Take` answer false,
and `Advance(tick, false)` is not a skip, so the old demo's waiting decapitations survived into the new one. The clear is
back (`Schedule_SetWhileADecapitationWaits_ForgetsIt`, red without it; the control, `Schedule_KeptWhileADecapitationWaits_PlaysIt`).
And round 10's landing forgot everything waiting, including a decapitation of the landing frame's own ticks (after the
pre-roll's last) whose corpse the drawn list had not read: the playthrough's frame there queues it and plays it when the
corpse is built, so the seek lost it. The landing now forgets what was queued before it and queues its own ticks' unread
decapitations, as the playthrough's frame does (`Update_ADecapitationWaitingAtTheLandingsOwnTick_PlaysOnceWithThePlaythroughsDeck`,
red without the queueing; `Update_ADecapitationTheLandingsPreRollDealt_IsNotPlayed`, red without the forgetting). Only
forgetting what is at or before the pre-roll's last tick, as first proposed, would keep a sound queued before a seek
BACK whose tick play crosses again, and play it twice.

*Corrected in review round 12 (Fable):* that last sentence holds only if the landing were the first thing to forget. It
is not: a seek's jump is a skip, the frame that takes it repositions the schedule's cursor and `Kept` forgets the list
there, and only a reposition moves the cursor back, so play crosses a tick again only after that frame has forgotten
it. The proposed rule ("forget at or before the pre-roll's last tick, queue the landing's own if absent") is therefore
equivalent on every path read, and the full clear stays as the simpler of the two, not the only guard. Measured: the
new `Update_ADecapitationQueuedPastASeekBack_PlaysOnceWithThePlaythroughsDeck` (queued at 60, a landing at 50 with the
pre-roll dealt through 49, play to 61 with the corpse built) stays green under the proposed rule and under `Kept`'s
clear removed alone, and goes red, two plays, with both. Every case's pre-roll deals over a timeline that built the
corpse, and every case compares the deck with the playthrough's.

*Corrected in review round 13 (Fable):* round 12's tests ran a skip frame before the landing, a sequence production
does not run. No sound step runs while a pre-roll skips (`ViewerPresenter.StepSounds` returns at `FollowListener`, its
comment "A seek's move is its landing's to take"), so the landing's own `Update` is the first after the jump and takes
the skip in the same call as `DealRebuiltLanding`. The tests now land that way. `SoundPresenter.WaitingDecapitations`,
read only by a test whose play count already caught the same failure, is deleted (D180).

*Corrected in review round 14 (Sonnet, Fable):* a paused snap is the exception. `Snap` calls `BeginRebuild` with no
`ReplaySkip` (`FramePresenter.Seek.cs`), so its landing takes no skip, `Kept` forgets nothing, and `DealRebuiltLanding`'s
clear is the only guard there. Two snap cases now land with no skip
(`Update_ADecapitationAPausedSnapsPreRollDealt_IsNotPlayed`,
`Update_ADecapitationWaitingAtAPausedSnapsOwnTick_PlaysOnceWithThePlaythroughsDeck`), red with that clear removed.

*Corrected in review round 15 (Fable), and the method changed (D269):* fifteen rounds had patched the landing because the
pre-roll and the playthrough decided a decapitation by two different lists. The pre-roll's `DealOnly` asked the
timeline's corpses, which hold every corpse by its tick, so it dealt a sound at its tick; the playthrough asks the drawn
list (`TimelineMoments.CorpsesAt`), which builds a corpse only in the host frame that reads it, so it queues the sound
and plays it then. The two agree only when no decapitation's corpse is still unread at the landing, and every round
found another case where one was: last, a paused snap, whose window runs through its own tick (`Rebuild.End` is the
target's next), so a decapitation at that tick was dealt by the pre-roll and never played, where the playthrough plays
it after the resume. The round 14 tests had modelled the snap's window as ending the tick before, so they could not see
it. Now the window's frames wait on the list each one drew, as a played frame does (`DealOnly(tick, drawn)`), the
landing takes what still waits at the window's end in place of its own list (`AdoptDeck`), and its frame waits or deals
by `DecapitationSounds.Kept` like any played frame. Round 12's "dealt by the pre-roll and forgotten" case is gone with
it: a sound before the landing whose corpse is still unread waits and plays once, as the playthrough plays it. Measured,
each sabotaged alone: not adopting the pre-roll's list reddens three of the five
`Update_ADecapitationWaitingAcrossALanding_PlaysAsThePlaythroughDoes` cases, the window deciding by the timeline
reddens the same three, and adding to the landing's list instead of replacing it reddens both paused snap cases (two
plays). The light ticks before the window, the checkpoint pass and a seek whose host has yet to land still decide by
the timeline, since `CorpsesAt` answers the timeline's list until the seek's host lands, which is group G's.

*Corrected in review round 16 (Sonnet, Fable, Gemini, GLM):* round 15's scenario needs a drawn list that has not read
the corpse at the window's last tick, and production never hands the window one. A seek whose host has yet to land
gets the timeline's list. A paused snap makes no transport jump (`Snap` calls `BeginRebuild` and nothing else), so its
window gets the host's list (Fable), but each window frame reads one tick, so that list holds every corpse made by
then, which is what the timeline holds. The two lists part only in a host frame spanning several ticks: a corpse made
and deleted inside one, or one not read yet. A window frame never spans several. So round 15 is a structural change
and not a fix of anything production could show: the window now runs the played frame's rule (`Kept`, the waiting
list adopted at the landing) on whatever list it is given, so the two can no longer disagree once group G hands the
window a host that lags. The tests hand the presenter an unread list directly, and that is what they hold: the rule,
not a production path. And the adopted list leaked across a demo change: a seek's `AdoptDeck`, then a new schedule
before the landing's `Update`, put the old demo's waiting decapitations into the new demo's first frame. The
`Schedule` setter now forgets the landing it owes, beside the presenter's own waiting decapitations (round 11)
(`Schedule_SetBetweenASeeksAdoptionAndItsLanding_LandsNothingOfTheOldDemo`). Clearing the adopted pre-roll's list as
well was tried and survived its sabotage: with no landing owed nothing reads it, and the next adoption replaces it, so
it went. Round 17 (Sonnet, Fable) found two more of the old demo's leftovers there: a checkpoint's deck an approximate
seek adopted and no sound past its tick had taken yet, which would replace the new demo's deck at its first sound past
that tick, and the view's logged deals, which the new demo's first adoption under another camera would deal again. The
setter forgets both (`Schedule_SetWhileACheckpointDeckWaits_PlaysTheNewDemoAsIfNoneWere`,
`Schedule_SetAfterAViewDeal_LeavesItOutOfTheNewDemosAdoption`). Those two are our own seek bookkeeping, which the engine
has no copy of: they go because a new demo has had no seek, not on any engine citation.

Round 18 (Sonnet, Fable, Gemini, GLM between them) swept every field of the presenter and found two pieces of the
client's own state the setter kept. The whiz timer: `CBulletWhizTimer` is a `CAutoGameSystem` whose `LevelInitPreEntity`
sets `m_nextWhizTime = 0` (`src/game/client/clientsideeffects_test.cpp:192-195`, read from the SDK). Ours reset only when
the run time went back, so a new demo whose ticks started past the old one's last whiz heard nothing until its clock
passed the old timer, which could be never. A demo open is that level load: its sign-on loads the demo's map, and the
open itself goes through `SCR_BeginLoadingPlaque` (cited below). Each player's foot and step cache: `m_nStepside` is a
`C_PlayerLocalData` member (`m_Local.m_nStepside`, `c_playerlocaldata.h:56`) and `m_StepSoundCache` a `C_BasePlayer`
one (`c_baseplayer.h:634`), both gone with the entities a level load releases. Ours kept them, so player 3's first step in the
new demo took the foot the old demo's player 3 had left. `UpdateStepSound`'s `iSkipStep` is a function static and
lives for the process, so it stays (`Schedule_SetAfterAdoptedFeet_ForgetsEachPlayersFootAndKeepsTheSkip`,
`Schedule_SetAfterAWhiz_StartsTheWaitAtZero`). *Evidence class:*
- The whiz reset and the step fields' owners are read from the SDK.
- The channels a demo open stops are read from the decompiled engine: `StartPlayback` reaches
  `SCR_BeginLoadingPlaque` (engine.dll FUN_1800e9ba0), which calls `S_StopAllSounds( true )` (FUN_18002ffb0). That
  citation is the one already in `SoundPresenter.Update`.
- What stays across a demo is the deck's flags, in soundemittersystem.dll (B504), and `iSkipStep`.

And `GearValidation.Packet` lost its `Delete` arm: the table drops a deleted slot (`EntityStateTable.Apply`),
so whatever next enters it is `JustCreated` and released by that arm alone. Nothing reads the slot in between: a corpse's
children hang off a player the table holds, and a pack's parachute owner is its wearer, which the server removes with
him. *Read from published source:* a disconnect runs `CTFGameRules::ClientDisconnected` → `TeamFortress_ClientDisconnected`
(`tf_gamerules.cpp:13342`, `tf_player.cpp:13344`), whose `RemoveAllWeapons` (`tf_player.cpp:20556-20580`) calls
`RemoveWearable` on each of `m_hMyWearables`, and `CBasePlayer::RemoveWearable` unequips it — `SetOwnerEntity( NULL )`
(`econ_wearable.cpp:223`) — and `UTIL_Remove`s it (`player.cpp:7594-7608`). `UpdateOnRemove` alone would not do it:
`CBaseCombatCharacter::UpdateOnRemove` removes `m_hMyWeapons` only (`basecombatcharacter.cpp:838-863`), and the player's
and `CTFPlayer`'s add nothing for wearables (`player.cpp:667-684`, `tf_player.cpp:3326-3334`). *Corrected in review round 7:* round 6 first pruned the last draw's parachute
set of deleted players at each frame's end. A test was asked for, and the reading for it found no path that reads a
deleted player's entry: a reused slot is released as `JustCreated` before anything reads it, and `EndFrame` rewrites
every held player's entry each frame. A line no production path can observe was deleted rather than tested (D180).

The corpus comparison (`CorpusHostCorpseTests`) now also compares `GearRevalidated` and each worn item's parachute and
vision choices on `z1800`, and the host's revalidated corpse is drawn under `tf_spectate_pyrovision` through
`host.Corpses.All` (`PropsAt_AHostCorpseWhoseDeathEndedADisguise_TakesItsOwnFramesCvar`).

**The worn set lists every reachable vision choice.** `WornModels.From` listed only a merged track's own model. A Pyro,
Halloween or Rome override, or a translated world model, was therefore loaded baked and drawn away from its parent. This
held for a living hat as well as a corpse's. Held by `From_AWearableWithAPyroOverride_ListsTheOverride`. Since review
round 3 it lists only what `Resolve` can return (`VisionModels.Reachable`): a none-mode override shadows the pack, the
translation and the wire's model, and a pack shadows the translation. `Reachable_EveryChoice_ListsWhatResolveCanReturn`
resolves every flag, both conditions and the creation's choices, and checks each answer is listed.

**The gear is walked in the engine's order** (review round 2). The attachments walk the dead player's `m_hMyWearables`
from the last element down (`CreateBoneAttachmentsFromWearables`, `c_tf_player.cpp:10176`). The body is the player's
own `m_nBody` (`:790-793`), which `RecalculatePlayerBodygroups` builds in three passes (`tf_player_shared.cpp:13693-13709`):
the weapons up `m_hMyWeapons` (`CTFWeaponBase::UpdateWeaponBodyGroups`, `tf_weaponbase.cpp:6202`), the wearables up
`m_hMyWearables` (`CEconWearable::UpdateWearableBodyGroups`, `econ_wearable.cpp:300`), then the held weapon's
deployed-only groups. So `DescribeCorpse` ranks each child by its place in the dead player's two lists, on both paths.
A child in neither list is on neither walk, so it is dropped (review round 3). Each kind is filtered on its own list:
weapons when `m_hMyWeapons` was sent, wearables when `m_hMyWearables` was. *Measured* with the schema probe on the gcor
SourceTV specimens: protocol 11 (2007, build 3258) and protocol 14 (2008, build 3420) send `m_hMyWeapons` alone; protocols
15 (2009, build 3862; 2010, build 4231), 16 (2011, build 4604) and 24 (2013, build 1729296; live, build 11138802) send
both. Round 3's first version keyed both on the weapons list, which dropped every hat on the two oldest eras. Held by
`RunFrame_ACorpseWithAWeaponsListOnly_KeepsEveryHatOnBothPaths`. Entity order is kept for a kind whose list was never
received, in an era before it or with the player out of the table; it is held by
`RunFrame_ACorpseWithGearAndNoLists_WalksByEntityIndexOnBothPaths`. *Corrected in review round 2:*
round 1 sorted by entity index, chosen because the timeline's track order and the host's table order disagreed on 261
of 407 `z1800` corpses. That was a divergence, not a choice (D89). Held by
`RunFrame_ACorpseWithGear_WearsAndCarriesInTheEnginesOrderOnBothPaths`, whose lists disagree with entity order.

The corpse stays open (`LastTick` at `int.MaxValue`) while its entity is held and in the PVS, is closed at a `Leave`
and reopened when it comes back, and is closed for good when its client object is released: a `Delete` at that tick (a
dormant corpse keeps the tick it left on), or a new object in its slot (`EntityState.JustCreated`: a new serial of any
class, or any `Enter` of a full packet, B877) at the tick before. Later updates of the same corpse do not describe it
again, as `OnDataChanged` does not. Both lists are in creation order, `FirstTick` then entity index, so the host's list
is the start of the timeline's and each corpse keeps its place: `RagdollProps` draws a corpse under the index of its
place in the list, and since review round 1 its gibs too (`GibEntityIndex(at, piece)`; keyed on the slot, two gibbed
corpses of one slot whose pieces were both in the world drew under the same indices). A second `dem_datatables` makes a
new entity list, and a new `CorpseFeed` with it.

`TimelineMoments.CorpsesAt` draws the last host's corpses once it has read anything, wherever the drawn tick stands:
past `dem_stop`, inside a tick, on a fractional step back. Only before any host frame, or on a jump the host has yet to
land, is the timeline's list drawn, and every other per-frame reader takes the same list (round 6; the jump, round 8).

**The control found a timeline bug** (measured on `z1800`, `CorpusHostCorpseTests`). With the creation fields equal and
in the same order for every corpse, 1,600 corpses still ended at a different tick: a corpse at index 746, born at 926,
ended at 3610 on the host and at 12670 on the timeline. The timeline closed a corpse on a `Delete` but kept its record in
the slot, so every later `Delete` at that index, of a later occupant, moved the first corpse's end on. The server
removes a player's old ragdoll when he dies again (`UTIL_Remove( m_hRagdoll )`, `server/tf/tf_player.cpp:15602`), so the
host's 3610 is the right end. The timeline now takes a deleted corpse out of its slot as it closes it, and after the
fix every corpse of `z1800` begins and ends at the same ticks on both lists. Held synthetically by
`RunFrame_ACorpseDeletedThenAnotherInItsSlot_EndsTheFirstAtItsDelete`. The timeline also used to list corpses in the
order their slots were last written; since round 5 it takes the same `CorpseFeed` list, built in creation order.

**The timeline describes a corpse once too** (review round 1). Round 0 left it describing a corpse again at each later
update, so its yaw followed the respawned player's eyes; it now describes at the creating packet and keeps that, and a
corpse still held at the file's end ends at the last tick read rather than open. *What is left between the two* (since
round 5's one state machine): both describe at the frame's data-change events, with each child described at the build
(`PlayerChild.Describe`, round 6), but the timeline's frame is a read tick and the host's a host frame, which may read
several ticks. So only state that changes between two ticks of one host frame differs
(`RunFrame_AFrameOfTwoPacketsWithATurn_DescribesTheCorpseFromTheSecond` asserts both), and a corpse made and released
inside such a frame is a placeholder on the host and a corpse on the timeline. That is why no per-frame reader takes the
timeline's list once a host has a frame, except on a jump the host has yet to land (round 6; the jump, round 8). At a tick a frame, which the corpus test plays, the two are the same.

**Not moved, and why.** The whole-demo readers stay on the timeline until their own groups: the corpse physics record
(D181, above Valve, simulated ahead in the background, and the death camera's record of it), the blood and
decapitation-sound schedules (`BurstEffects`, `DecapitationSounds.For`, group C's client-made sounds; each is held to the
host's list as it plays, above), and the probes (group H). *Corrected in review round 1:* this said they
"agree with what is drawn". The D181 record cannot be fed from the host, because it is built over the whole demo before
play reaches a corpse; it reads the timeline's list, which matches the host's except for the multi-packet-frame cases
above. Those cases are group G's, where a seek's host rebuilds the list it draws.

**For group G.** The host's corpses are a field of the host, so `StateCopy` carries them in a snapshot and a restore
brings them back. The physics of each corpse is not the host's: it is the Scene layer's `EntityModels`, seeded from the
death and stepped (or read from the D181 record), and a seek rebuilds it there. That stays as it is until the snapshot
design gives a seek its own host at each tick.

Group G's open items from group F's review round 1, filed there and not done here:

- **Item 3, the D181 record.** The corpse physics record is still built from the timeline's list, so it must be fed
  from the host's corpses once a seek has its own host.
- **Item 12d, the host skip test.** No test plays a `demo_gototick` skip on the host and asserts the corpses it then
  holds (D250).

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

### A precached model's data loads with it (B933 part 1, 2026-12-13)

**The question.** We packed the level's models at load but handed them to the device in the first frame's moment:
11,068,755 vertices in 1,252 ms on z1800 (measurements/2026-12-13-b933-opening-stall.md). The SDK cannot say when the
engine loads a model's hardware data, since `IMDLCache::GetHardwareData` is declared there and never called.

**Read in engine.dll** (the 2011 build, disassembly; the x64 build not read):
- `CModelLoader::LoadModel` (`0x1013b1a0`) calls `Studio_LoadModel` (`0x10137a50`) with "touch all data" set when the
  model's server count differs from the current one. That is its first load this level, which is the precache at signon.
- `Studio_LoadModel` clears that flag when `mod_touchalldata` (`0x10507c88`, default "1", "Touch model data during
  level startup") reads 0. Otherwise it calls `Mod_TouchAllData` (`0x10137580`).
- `Mod_TouchAllData` takes the virtual model (`IMDLCache` `+0x38`) and marks the included models loaded. Then, under
  `mod_forcetouchdata` (`0x10507cd0`, default "1", "Forces all model file data into cache on model load."), it calls
  `IMDLCache` `+0x44`, `TouchAllData_Old` in the SDK's second `IMDLCache` (`imdlcache.h:179`).

So the level's models are in the cache when its first frame draws. *Not read*: `datacache.dll`'s `TouchAllData`, which
would say whether that call also builds the hardware data. That it does is *interpolated* from the name and the help
string.

**Changed**: `MomentScene.UploadPrecached` hands the set over right after the precache, on the `precache` route
(`MomentSceneTests.UploadPrecached_AfterTheLevelsPrecache_LeavesTheFirstMomentNothingToUpload`, red with the call
emptied). *Measured*, one run (measurements/2026-12-13-b933-opening-stall.md): the precache's upload took 539 ms at load,
and the first moment's `models` fell from 1,308 to 208 ms (measurements/2026-12-13-b933-opening-stall.md).

**The 18 that still joined late were the map's own** (2026-12-14). Raising the packed-path line to Warning for one run
named them: `*1` to `*9` and `*27` to `*35`, the level's inline brush models (measurements/2026-12-13-b933-opening-stall.md).
The precache list took only the table's studio models, because `Needed` is also the asset loader's list of files, and a
`*N` is not a file. The engine does not load them as files either: `CModelLoader::Map_LoadModel` (`0x1013ab80`) runs
"Mod_LoadSubmodels" and "SetupSubModels" as the world loads, and `FindModel` (`0x1013b050`) answers a name beginning `*`
with `atol(name + 1) * 0xa4` past the inline models' base, no load, and "bad inline model number %i, worldmodel not yet
setup" if the world is absent (*read*, disassembly). So `DemoModels.Precache` now adds every `*N` the `modelprecache`
table names, outside `Needed`. *Measured*, one run: no moment stall, 1,411 packed at the precache.

### Group G, step 1: a paused frame stops falling back to the timeline (2026-12-17)

**Why first.** Before the timeline can come out, every frame has to have a host answer. Two kinds still did not: a
paused frame, where `Advance` returned early and the timeline drew, and a jump the walk had yet to reach, which D284
had drawn from the timeline until the walk caught up. B944 was the visible cost: on those frames a parented recorder
animated on his unturned eyes. This step does the paused frame; the waiting jump turned out to belong to the seek path.

**A paused frame, read** (published source). `C_BaseEntity::InterpolateServerEntities` sets `s_bInterpolate` false when
`engine->IsPaused()` (`c_baseentity.cpp:3226-3229`), and every entity on the interpolation list then takes
`MoveToLastReceivedPosition(false)` (`:3020-3027`), which moves origin and angles to the last received values
(`:2843-2849`) and touches nothing else. The ragdoll render effect is the only exception the loop makes, and it is
inside the move, not the list. So TF2's paused frame is not a held picture: it is the last packet's positions, drawn.
`ClientEntityList.HoldPaused` does that on the host's list and saves what it replaced; `ReleasePaused` puts it back
before the next played step, because the viewer's pause is drawn and never played (D279). The control: a host stepping
20 units a tick draws 360 at tick 20 while playing (the interpolation delay behind) and 400, the last packet, paused
there, and resuming to 20.6 gives the same bits as a playthrough that never paused.

**Two details the first try missed** (review 1). A paused frame's curtime is the whole tick (`ClientFrameTime.Of`, read
from `GetTime` in engine.dll), so pausing at 20.6 asks for 20, behind the frame drawn, and asking the host for it
replayed the host back to 20: TF2's pause rewinds nothing (Sonnet). Now a paused show within the whole tick drawn holds
the frame. And the camera asked for its viewpoint as if playing, which released the hold partway through a paused frame
(Fable, the lead); `SpectatorView.Eye` now passes its own flag on, though that flag is a frame old inside a show (B952).

**Review 2: the presenter shows paused moments that are not the frame drawn.** After a paused seek lands, its model-decal
replay shows earlier ticks paused, and each drew the host's frame at the target, so bullets were judged against bodies a
second away (Fable). Reverse play through a recorded pause did the same the other way (Gemini). Those shows belong to the
presenter's own pause model (`MomentPresenter.ViewerPause`, B880 review 15), which the seek path still drives, so they keep
the timeline as before; only the frame drawn is the host's. The same family again as the waiting jump: the presenter, not
the reader, knows which moment a show is.

**Review 3: three more reader rules.** Gemini reported that a paused seek's later window ticks were paused shows ahead of
the frame drawn, sent to the timeline, and proposed that a paused show ahead play forward; that was done. The resume into
a waiting jump never gave the hold back, because the waiting return came before the release; a playing show now releases
first, whatever it draws. Sonnet and Fable found the bounds read the host's `DrawnTick`, which a jump landed through the
float frame time leaves a few hundred-millionths short of a whole tick, so `floor` of it was the tick before; the bounds
now read the tick last asked. Measuring that found a defect of the host's own (B954): on exactly the rates that land
short, the target's packet is not yet read, and the paused frame shows the tick before's positions. And Fable found a
camera read of the old tick, in a seek's HUD-only batch, took a pending jump as its own, so a read of the tick drawn was
made to leave the jump pending.

**Review 4: the premise was wrong, and the method changed** (D269). All three seats found that a seek window's shows are
not paused at all: `StepRebuild` sets `PlaysThrough`, and `MomentPresenter.Show` turns each into a playing show. Only the
camera, asked after the window's show with the transport's flag, read paused. So "paused ahead plays forward" had no
window to serve, and it let a decal replay, and the camera, step the host. Leaving a jump pending on a read of the tick
drawn kept it pending through a seek to that tick, and let a decal replay behind take it instead (the lead's pass). Four
rounds, each closing one path of the presenter's and opening the next, is the reader trying to know which moment a show
is. It cannot; the presenter can. So the reader stopped trying: **a paused show never moves the host and never takes a
jump**. It holds the frame drawn, or it keeps the timeline's, exactly as every paused show did before the branch, and a
jump stays for the first playing show (B955 is that show's own question). The one presenter change kept is the camera:
the window asks it while `PlaysThrough` still holds, and the viewer's camera flag reads `PlaysThrough`, so it follows the
bodies the window just showed. Review 5 found that rule had to cover the whole window tick, not its camera alone: the
bullets traced after it read the transport's paused flag too, so `MomentPresenter.SamplesPlaying` is now the rule both
read and `PlaysThrough` lasts to the tick's end; and the camera's cache, keyed by tick and viewpoint, handed the paused
landing the eyes its window had computed playing, so it is keyed paused or playing too. That key opened the next path,
found in review 6: a seek spread over frames draws the last window tick again between batches, and that frame's camera,
now a cache miss, stepped the observer camera a second time, moving the freeze cam's aim. So `PlaysThrough` holds from
the first window tick to the landing. What is left of B944 — a paused jump, a recorded pause played forward — goes with
the seek path, with the waiting half.

**A waiting jump: decided, then deferred.** The SDK has no equivalent to a seek the walk has yet to reach, because TF2
does not seek; its skip reads ahead with the screen frozen. Asked what to show, the owner picked the freeze (D292). The
first try had each reader draw the held frame while the frame kept the target tick, and review 1 found one break per
thing keyed on the tick: the HUD's event feed marked the target's window heard from a list that ends before it, the
freeze cam's start and the SourceTV chase distance cached the held frame under the target tick, the corpses and the
timeline's rosters stayed at the target, and a paused jump that lands was never shown. **The wrong turn worth keeping:**
the camera's own cache was the first such break, found before review, and it was fixed in place, which read as one bug
rather than the first of a family. A frozen frame is a different moment, so it has to be shown at its own tick, as the
timeline's skip already shows the tick it has read to. That belongs to the seek path, group G's next step, and the
timeline draws a waiting jump until then (B944, D292).

**Kept from the first try.** `SpectatorView.Eye` caches by tick and recorded viewpoint, which also covers the older case
Fable named in B936's sixth review: a waiting jump drew the timeline's view of the target tick, and the walk landing on
that same tick was handed the cached view.

**Not closed here.** A paused viewmodel's cycle (B951), found by reading, with no fixture yet.

### Group G, step 2a: a waiting jump freezes the frame drawn (2026-12-17)

**The observation that made it small.** The seek path already had a freeze. A seek spread over frames draws, between its
batches, the tick it showed last (`ViewerSession.TickOfThisFrame` picks `_shownTick` while skipping), and a frame between
batches shows and poses nothing (B876 review 8). Step 1's first try failed because each reader drew a held frame while
the frame still said the target tick. Here nothing is drawn at the target until the host can land there, so every
reader sees one moment, the old one.

**First form, and what killed it.** The first form held inside the seek, before its window's first tick, on the belief
that the window's first tick is the first to ask the host for the jump and that the light ticks before it change
nothing drawn. Review 1 found both false. The light step shows its ticks as playing, so they reach the host. The restore
at the seek's start and each light tick's build replace the scene drawn, so a held frame re-posed the last light tick
(Fable, measured in a scratch project: built for 316 while showing 103). And the held frame's own playing readers, a
first-person camera and the client sounds, asked the host for the tick drawn with the jump pending; the host answered
it as landed, the hold ended, and the window played the whole distance as one frame (Sonnet, the lead; Fable measured
the host running 103 to 700 in one frame).

**Where it holds now.** Before the seek begins. `ReplaySkip` asks whether the jump would wait (`DemoPlayback.WaitsFor`,
the same decision `Replay` makes, now one method, `PlanReplay`) at the tick the window would start, and if so keeps the
seek (`FramePresenter.Holding`) instead of beginning it. The frame then draws the tick shown last as a paused frame
(`ViewerSession.ClientTimeAt`), so its clock stops, and `TimelineMoments.SeekHolds` answers every
show at the frame drawn as that frame and no other as the host's, until the window's first tick. *Measured on synthetic
demos*: playing, with each held frame read at its tick, the hold lasted several walk frames, the host's drawn tick did
not move, and the window then began at its first tick (`StepSkip_AJumpTheWalkHasYetToReach_...`).

**Review 2: the skip was the leak.** Holding the seek was not holding everything it decided. `ReplaySkip` still published
the new skip (`FrameSkip`) before choosing to hold, and the held frame's particles, econ effects and sounds each read
it as a skip under way at the tick drawn; the sounds, stepped at the transport's tick, which is already the target, ran
the target's sounds under a frozen picture. All four seats found it. Moving the publish to the seek's begin
(`PublishSkip` from `BeginHeld`) and gating the sounds on the presenter's `Skipping`, which counts a hold, closed it; the
same round made the held frame a viewer pause (`ViewerPaused`), kept its corpses and bloom, and asks the wait a tick
past the pre-roll, where `SceneCheckpoints.Restore` can start the window.

**Review 3: the hold reaches further than the frame drawn.** Three rules written for the held frame read a flag or a
frame that also covered something else. The seek's pause read the held frame's own stopped clock, so a held seek
finished by another tick landed paused while playing. The corpse rule keyed on `SeekHolds`, which every begun seek also
sets through its light ticks, so those ticks would have posed the old frame's corpses; it now follows whether the last
show was the frame drawn. And a hold after a jump that dropped a seek under way froze a scene the dropped seek had
already restored, with its skip already published; such a jump begins at once instead, drawing its window from the
timeline while the timeline lasts.

**Review 4, and the cause behind rounds 2-4.** Two of review 3's fixes came back: the pause was still stale when a show
rather than `StepSkip` ended the hold, and the corpse flag, recorded by whichever show last asked, was cleared at the
hold's start and never set by a held frame that shows nothing. Named before a fifth round (D269): every finding since
round 2 was a reader **inferring** the hold from state the hold changes as a side effect (a zero demo time, a stopped
clock, a show's answer, a flag that covered begun seeks too). The method changed to the presenter **stating** it: the
transport's pause read each held frame, and `HoldsFrame` set by the hold itself and by nothing else.

**Review 5: one flag, two meanings.** The method held, and what was left was a flag doing two jobs. `_models.Paused`
says "this frame covers no demo time", which decides whether a frame walks animation events (B541), and it also decided
whether a seek lands paused (its window plays the target). Round 4 read the transport's pause into it on held frames
and guarded it from the frame's own value, so a seek that began and landed inside one call left the guard set and the
next frame's events read the wrong answer (Fable, the lead). The guard is deleted. Round 5 then carried the landing
pause on the held seek, applied for the begin and given back after; review 6 measured that wrong for any seek landing
frames later (Fable), because the landing's pose follows its show and reads what an earlier frame left. A carried copy
of the pause is the same mistake as an inferred one, one step removed. So round 6 removed the copy: every seek asks
when it begins, for whether its window plays the target, and again when it lands, for the landing's pose. Review 7
found it asking the wrong thing. `ViewFrame.Playing` reads like the transport and is the client's running clock as the
window last placed it, a frame behind and stopped by the hold itself; the rigs had always filled it from the transport,
so no test could tell them apart until Fable's filled it as production does. The transport now has its own field
(`TransportPaused`), required, so no frame can be built without saying what the transport is; review 8 found that its
default had already turned three probes' paused seeks into playing ones. The window's end asks the transport alone, and
asks it every step until the target is posed: review 9 found the end itself was the last carried copy, fixed when the
seek began, so a pause pressed mid-window landed paused at a target the window never played (Fable). The
landing asks the transport or the demo's own recorded pause at the tick (`LandsPaused`), since inside a recorded pause
the playthrough has no running frame at the target to play. The frame's flag means only "no demo time", and a held
frame sets it. The corpse flag had the same shape: "held" stood in
for "the host drew the frame shown", which a held frame the timeline drew (the demo's first show, or a frame the host
had not reached) is not. It is set now from the same predicate the host's held answer uses (`TimelineMoments.Drew`), so
corpses and props agree on whose frame is held.

**What TF2 does, for comparison** (finding 118, Seeking): `demo_gototick` reads ahead with the screen frozen, every
packet, until the target. Ours freezes while the walk thread reads ahead, then lands from its snapshot (D284). The
frozen screen is the same; what runs behind it differs by the snapshots, D283's one addition.

**Left with the timeline then, gone 2026-12-20.** A seek wanted now (`FinishSkip`, or `SkipsAcrossFrames` off), or made by
a jump that drops a seek under way, cannot hold, and its window drew the timeline while the jump waited. The first now
waits for the walk in its call (`DemoPlayback.AwaitWalk`), as `demo_gototick` returns with its target reached; the second
begins and poses nothing until the walk can land it. Found by a session test that read the host after a finished seek and
passed or failed with the machine's load: the host had not moved, because the seek had landed on the timeline.

### Group G, step 2b: what a host seek carries, and what only the window builds (2026-12-17, census)

*Read, this project* (a Sonnet census, every row cited to file:line; the lead checked the headline rows). The question
before moving the viewer's seek onto the host: of everything `FramePresenter.Seek` rebuilds today, what does
`DemoPlayback`'s seek (a `DemoHost.StateCopy` snapshot, `DemoHost.cs:666`, then recorded frames replayed,
`DemoPlayback.cs:715-768`) already bring back?

**Carried by the host.** The snapshot is the whole host less its schema, commands, entity factory and view inputs
(`Shared()`, `:683`): reader and decode state, convars, precache, the entity table and `ClientEntityList` with its
interpolation histories, animation states, gestures and prediction, the clocks, roster, heard HUD messages, the corpse
list, fog, soundscape, tonemap, suns. A replayed frame re-steps packets, prediction, interpolation, client-side
animation, think and simulate (`RunFrame`, `:351`). So the entity half of a seek is the host's already.

**Built only by the window.** Nothing that lives in Scene or Presentation is in a host snapshot or stepped by a host
frame: the Scene's own clocks for classes the host does not play, the B878 bone setups and what only a bone setup
writes (a barrel's spin, a missing sequence's reset), animation event positions (`RunFrame` walks none; `Fire`,
`:650`, handles only the player's), ragdoll physics and fade, decals and their landing sounds, the sound decks and
footsteps, tracers and whizzes, crit-power loops, particles, the HUD's panels and its clock, the vision flags, the
`r_lightaverage` record, and the observer camera. Today those come from a scene checkpoint (`SceneCheckpoints`, kept
by `CheckpointPass`'s own walk of the demo) and the window's 133 ticks.

**What follows for the design** (the lead's reading, not yet built). A host seek alone lands without the window's
work, and D270 (a seek draws the playthrough) keeps that work: TF2's own `demo_gototick` drops it, which is the
above-Valve part (`docs/ABOVE-VALVE.md`). So the move is not "the host seeks, the window goes" but "the window's
ticks become the host's replayed frames":

- **One walk, not two.** `CheckpointPass` walks the demo for scene checkpoints and D284's walk walks it again for host
  snapshots. The scene checkpoint becomes the second half of a host snapshot, kept by the one walk at the same frame.
- **The window steps host frames.** The light ticks and the window's full ticks run over the frames the host replays,
  each with that frame's own frame time, instead of over timeline ticks with a running frame assumed. A recorded pause
  then reaches them as it reaches playing (zero frame time, the whole tick: `ClientFrameTime.Of`), which retires
  step 2a's three recorded-pause items without a guard.
- **The checkpoint pass, its snap and adoption, and `LightStep`'s own clock go;** the held seek is the host's
  `WaitsFor` (`DemoPlayback.cs:689`) already.

**And it reorders the group.** Reading `CheckpointPass` showed why the one walk cannot come first: the pass poses its
scene on a whole second `DemoTimeline` of its own (`CheckpointPass.Run`, `Posing.Timeline`), because the scene's
source (`TimelineMoments`) still answers every class the host does not play from the timeline. A walk driven by a
`DemoHost` alone has no scene to pose until the host builds the prop and player lists. So the order is: host-built
lists, then the one walk, then the window stepping host frames, then the deletions.

**What the host does not yet build** (*read*, a second Sonnet census of every `IMomentSource` member, cited). The host
already answers the interval, the frame start, the round state, holiday and scenario rules, the server time, the
recorder, model changes and the corpse list. It does not build the two lists the scene draws from: `PropsAt` and
`PlayersAt` both come from the timeline's tracks, and the host only overlays its pose on the props of the classes it
plays (`TimelineMoments.Play`: doors, dynamic props, projectiles; players pose only). Also missing on the host: the
vision history (`LocalVision`), per-tick charge and dormancy history, and the bone-setup record (B878). The corpse list
is the smallest slice, but `RagdollProps.Fill` runs inside `PropsAt`, so moving it alone leaves the dependency in place.

**The host prop builder, and how it stays one rule.** A track's identity fields (`ScenePropFacts`: model, class, team,
parent and attachment, ownership, bone merge, econ item, effects, move type, vision models) are written by the
timeline's build pass into each track's `internal set` properties from the decoded updates, then stamped by tick.
The host holds the same decoded state per entity (`DemoHost.Table`, `ClientEntityList`). So the builder is not a second
derivation: the per-update rule that fills a track's facts becomes one function of an entity's state, which the
timeline's pass and the host's per-frame list both call.

*Read* (2026-12-17): every writer of those properties is one method, `DemoTimeline.RecordProp`
(`DemoTimeline.cs:8003-9176`, 1,173 lines, 25 parameters), which interleaves the identity rules (item, class, team,
bone merge and fast cull, `ValidateModelIndex`'s vision models, ownership, parents) with the track's history writes
(stamps, latches, lag arrays). The extraction is therefore in two moves: first the identity half becomes a function of
the decoded entity, the entity table and the precache, returning `ScenePropFacts`, with the timeline calling it and
the existing fact tests (`PropFactsInTimeTests`, the weapon and wearable conformance suites) unchanged and green; then
the host calls the same function on its own table each frame. Nothing is built yet.

**That plan was wrong: the facts are a state machine, not a function** (*read*, 2026-12-17, the lead mapping every
`track.X =` write in `RecordProp` by line before extracting). Three things in the identity half read state that no
single update carries:

- **Held values.** `ItemDefinitionIndex`, `ClassName`, `ItemTeam` and `TeamNumber` are `wire ?? track's own`; `Econ` is
  recomputed only when the update carried an element-scoped property, else kept; `Received` is written only once the
  track already holds an item; `EffectsReceived` asks whether the track is fresh.
- **The weapon's latches.** `HeldModel`, `ClientModelIndex` and `CachedWorldModel` are the engine's per-object
  `m_iCachedModelIndex` and model pointer, cleared on a created entity and otherwise kept; `WeaponCall` carries the
  track itself, and its `WeaponContext` carries the whole track dictionary, so a weapon's model reads OTHER entities'
  tracks.
- **The rest of the pass shares the same state.** By line, `tracks` is also read by the weapon pass at
  `DemoTimeline.cs:5301-5345` and by the methods at `:9200-9380` and `:9585`; `weaponModels` by about forty other lines
  of the pass; `combatWeapons` and `predictsForOwner` by the weapon pass; the lag arrays and `animationLatches` by the
  pass's end at `:6939-6947`.

A function returning `ScenePropFacts` from one entity's state would be a second derivation of a state machine whose
first one stays in the timeline, which is the shape that took five review rounds on the corpse's frame (above, "Round 5:
one state machine for the corpse's frame") before the method changed. **So the precedent is the corpse's, not a
function:** the prop recording becomes one feed object, like `CorpseFeed`, owning the tracks, the prop and player lists,
the weapon calls and models, the class sets, the lag arrays and the latches, with one `Observe` per packet's applied
entities. The timeline's builder owns one first, as a pure move with every fact test unchanged; then the host owns it.

**And the host feeds it from the one walk, not from playback.** A track is a history keyed by tick, appended in order.
A host frame replayed after a backward seek would append again, so the feed belongs to D284's walk of the whole
recording, which reads every packet once in order, and playback and the window read the tracks at a tick. That keeps
the reach of each read to the moment drawn while the storage stays whole, the one difference from the engine this
project allows (`tf2-parity-structural-fix`: bound the reach, not the storage). *Not yet established*: that every
consumer of a track reads it at a tick rather than at its end; `Stamp` exists because the scalars did answer the
demo's end (B548), so a reader that skips it would see the future.

**Corrected again: one builder, not one feed run twice** (D293, the owner, 2026-12-17). "Then the host owns it" meant
the timeline's builder and the host's walker each RUNNING the feed, which is the same state built twice. And the feed
is not the only such state. *Read* (`DemoTimeline.Builder.Run`, `:4790-5220`): the builder keeps its own
`NetDecodeState`, `EntityDecoder` and `EntityStateTable`, routes baselines (`BaselineBuilder.Route`), and keeps its own
model precache, sound names, scene precache, materials, roster and string tables, from its own `MessagesOf` of every
command, while `DemoHost.ReadPacket` builds every one of those again. Today the recording is decoded by the timeline's
whole build, by the checkpoint pass's own timeline, by each window's resumed builder, and by the walker and the
playback host.

**The order that ends it without a dual-mode builder.** A builder that could either decode or observe would be two
paths kept alive side by side, which `tf2-parity-structural-fix` forbids. So the resumed decodes go before the
builder changes its input:

1. ~~The window steps host frames, and `TimelineWindows`' resumed builders are deleted.~~ **Wrong premise**
   (*read*, a Sonnet census the lead checked, 2026-12-17): `FramePresenter`'s seek never resumes a builder. Its window
   already steps the scene over the WHOLE timeline (`Rebuild.Timeline` is `_frame.Timeline`,
   `FramePresenter.Seek.cs:362-369`) with the playback host through `TimelineMoments` (`DemoSystems.cs:320`).
   `TimelineWindows` served only `--windows`, a diagnostic that compared D217's windows with the whole timeline
   (`WindowCheck.cs:15-16`: "It changes nothing drawn"). D217's windows were the earlier plan to replace the whole
   timeline, and D283's host replaced that plan. So the viewer's `--windows`, `WindowCheck` and `WindowCache` are
   deleted. `TimelineWindows` and `DemoTimeline.Checkpoints` stay until the timeline core goes, because thirteen
   conformance files use a window as a second path to the whole build. The scene half of a seek is step 2's.

   *Measured* (2026-12-17, f12 `demostf-cp_process_f12-2026-08-08-2207.dem`, 96,628 ticks, Release, under the
   machine lock): D284's walk ahead alone plays the whole demo in **97.3 s** (`walk-time` probe). The checkpoint
   pass takes **575.1 s**, of which 71.8 s decodes its own timeline, so posing the scene costs about 503 s (the
   `checkpoint-pass` probe; 727 checkpoints; full step 11.4 ms a tick, light 8.3 ms). Posing on the walk's own
   frames therefore makes the walk about six times slower: a jump past the walk, which freezes until the walk
   reaches it (D292), would wait up to about 600 s instead of about 97 s early in this demo.
2. ~~**The walker poses the scene**: each `WalkFrame` steps the scene from the walker host and keeps the scene checkpoint
   as the snapshot's second half; `CheckpointPass` and its own timeline are deleted.~~ **Replaced by D294** (the owner
   picked it from two options, 2026-12-17): the walk stays at its own pace and the scene is posed on a second thread
   that follows it. *Read*, this project: a posing thread cannot read the walker host live, because the host's state
   moves on while the poser is behind it; what it reads is a recording, and today that recording is the timeline. The
   pass had a timeline of its own only because a timeline kept its sample between calls (`CheckpointPass`'s old
   remarks). A census (Sonnet, every row cited, the lead checked the sampling ones) found the per-reader state: on the
   timeline the kept sample's inputs (setups, resume, server pause, tick, team, interpolation, view, delay steps, frame
   read), the wake queue, the lerp and entity lists, the frame start, the viewer's resume and the hidden-prop cache;
   on each track its served prop, its lerp marker and the schedule it was last sampled under. Everything else a read
   writes is a cache of the build's answer that the tracks already share safely: the listings (classified under a lock
   of their own, answered from a concurrent map) and the frame targets (one reference swapped whole).

   **So step 2 is a reader, not a walk** (landed 2026-12-17): that state is one `SampleState`, and
   `DemoTimeline.NewReader()` gives a timeline over the same tracks with a fresh one. The pass reads the window's
   timeline through a reader; its own `DemoTimeline.Build` is gone, with the 72 s and the second timeline's 1.3-2 GB on
   f12. Tests: `NewReader_*` in `DemoTimelineSampleOrderTests` (a reader per thread over one timeline answers as a
   timeline per thread; a reader ignores its owner's frame start and pause; a reader holds the very tracks).

   **A track's model flags were the census's miss, and a defect of their own** (*read*, the lead, checking the census's
   one unlocked write). `ScenePropTrack.Describe`, which each reader's `TimelineMoments.Inform` calls for the model it
   draws, overwrote four fields on the track: the pose parameters' loops, the static-prop flag, the sequences' loops
   and the no-header flag. A sentry upgrading is one entity changing its model, so the pass drawing the level 3
   sentry would overwrite the flags the window reads for level 1, and the window, having told the track once, would
   never say it again. And before any second reader, the build's own `OnNewModel` at each model change left the LAST
   model's flags answering for every earlier tick, so a single reader seeking back across an upgrade sampled level 1
   with level 3's flags until it drew a frame and told the track again. The engine reads the flags when it
   interpolates, from the model the entity has then (`c_baseanimating.cpp:4471-4472`; `OnNewModel` at `:1124-1178`).
   So the track now keeps what the build said at each model change, by arrival, and a sample reads the model of its
   own tick; a view's description stands only where the build named no model (a weapon drawn from its item, B870),
   where it is one reference, the same for every reader. Tests: `ModelDescriptionInTimeTests` (B726's locker cycle, 0
   under the looping model and 0.5 under the other).

   The same was true of the two facts only the install states, the layers' `IsSequenceLooping` and
   `GetSequenceCycleRate`: the build's last `OnNewModel` answered for every tick, though no reader wrote them. They are
   in the same record now, read at the tick (the layers' guard, the client clock's seed, the dynamic prop's listing).
   Tests: `At_AModelOfRateZeroArrivingAfterTheFrame_DrawsByTheRateOfTheModelThen` (a rate-0 model arriving at 100 leaves
   frame 60 listed under rate 1, 7 not 10) and `At_AModelLoopingNothingArrivingLater_GuardsByTheModelThen` (the guard at
   12.5 loops under the first model, 0.95); each reddened when its reader was made to read the last model.

   Review 1 (Sonnet, Fable, Gemini, the lead) found the record still leaking across ticks in four places, each fixed:
   a view's description answered for a brush span of a track the build had named (it now stands only on a track the
   build never named, since narrowed by review 2 below); a model with no
   header, or one the install lacks, kept the earlier model's looping and rate (`At_AModelWithNoHeaderAfterALoopingOne_GuardsUnlooped`;
   with no header `SequenceDuration` is 0.1, `c_baseanimating.cpp:5594-5596`, so the rate a listing reads is 10, non-zero,
   as unknown answers); the client clock's seed read one model for every earlier run, where each frame's `FrameAdvance`
   reads its own (`:5492`); and the last guard's looping was read at the tick drawn, not at the guard's frame. The
   predicted schedule is made before a reader is copied, so the readers share it. Each new test reddened when its fix
   was undone.

   The seed's per-run model and the last guard's frame have theirs since
   (`At_ARunBeforeAModelChange_SeedsAtTheRateOfTheModelThen`, `At_AModelLoopingNothingAfterTheLastGuard_KeepsTheGuardsFlag`),
   both differential with a control, both reddened by reading the model at the tick drawn.

   Review 2 (all four seats) found the fixes still too coarse in five places, each fixed:

   - **A model change inside one run.** The build notes a rate before it sets a model in the same update (`NoteRate`
     ahead of `SetModel`), so a new model with the same sequence and rate starts no run, and the seed read the run's
     first model for all of it. The seed now splits a run at each model change inside it, each piece at its own model,
     a change counted from its tick as a rate change is
     (`At_AModelChangeInsideARun_SeedsEachStretchAtItsOwnModel`: raising either locker's rate from 1 to 3 adds 0.45
     over the flip's 100-115 and 0.15 over 115-120, as predicted; reddened when the split was skipped).
   - **The view's description was barred from a `.mdl` the install lacks** on a track the build had named, the one
     span it exists for besides a weapon. It is now barred only from a headerless span on such a track, which is a
     brush model or a sprite, and a model the install lacks no longer keeps the earlier model's sequence looping or
     static-prop flag (`Describe_AfterAChangeFromANamedModel_AnswersOnlyForAModelTheBuildCouldNotName`: 0.65 untold,
     then 0.025 looped for the unknown `.mdl` and 0.65 still for the brush model; reddened by either half undone).
   - **The guard's frame.** `CheckForLayerChanges` rewrites the older entry to the newer's sequence
     (`c_baseanimatingoverlay.cpp:243-277`), so a pair is guarded once, at the FIRST frame bracketing it, and the flag
     is that frame's model's. The no-view walk took the last frame; the frame drawn re-read the model at its own tick;
     and a view's record re-read it at each later setup on the same pair. All three now keep the first frame's
     (`At_AModelLoopingNothingAfterTheLastGuard_KeepsTheGuardsFlag(13)`, `At_AModelLoopingNothingAfterThePairsGuard_DrawsByTheGuardsFlag`,
     `At_AViewSettingUpAGuardedPairAgain_KeepsTheFirstSetupsFlag`; each reddened by its own half undone).
   - **The predicted schedule** was made lazily by whichever reader asked first, so two readers on two threads could
     each make one and miss each other's caches. It is made once by compare-and-swap. *Not tested*: a race of two
     threads is not something a test here can force.
   - **A model said out of order** asserted in a Debug build, which is what the owner runs (D176); it is now placed by
     its tick (`At_AModelSaidOutOfOrder_ReadsTheModelOfThatTick`, reddened by appending instead).

   Review 3 (Sonnet, Fable, the lead; the Gemini seat returned a test count and no checks) found the second round's
   fixes still leaking in five places, each fixed:

   - **A view's description leaked onto the unknown `.mdl`**, and one reader was enough. The view tells a track only
     models it has facts for, so after drawing the named model it says nothing when the unknown one starts, and the
     single description it left answered for that span; a seek straight there read it untold, so the two disagreed
     (D270). Descriptions are now kept by model, and the build records which `.mdl` it could not answer for, so that
     span reads only what a view said of that same file; a track the build never named reads the last one told
     (`Describe_AfterAChangeFromANamedModel_AnswersOnlyForAModelTheBuildCouldNotName` now describes the first door
     before the second, and the leak reddens it).
   - **The current sequence's run was never split** at a model change, so what it played under an earlier model was
     left for the scene to multiply by the model now. It now goes to the seed up to the last model change
     (`At_AModelChangeInsideTheCurrentRun_SeedsWhatTheEarlierModelPlayed`, 0.45 over the flip's 100-115; reddened by
     skipping it).
   - **The no-view walk named the wrong first frame.** Walked from the newest sequence change, it met an older pair
     only from that change on, so a pair first bracketed before it took a later frame's model
     (`At_AModelChangeBeforeALaterSequenceChange_KeepsTheFirstFramesFlag`). The flag's frame is now that pair's own
     first, walked from its newer entry's arrival.
   - **A delay step back to a pair guarded earlier ran its guard again**, with no view and with one. The entries were
     rewritten the first time (`c_baseanimatingoverlay.cpp:243-248`), so the flag stays the later pair's. A walk now
     skips a pair any earlier frame bracketed, and a view's record skips the pair before its last
     (`At_ADelayStepBackToAnEarlierGuardedPair_KeepsTheLaterGuardsFlag`, which first passed under its own sabotage
     because sequences 4 and 5 both looped and the two flags agreed; `At_AViewBroughtBackToAnEarlierGuardedPair_KeepsTheLaterGuardsFlag`).
   - **A view's record dropped by a seek back** took the model at the setup, where the frame drawn takes the no-view
     rule; it now takes that rule too (`At_AViewSeekingBackOntoAGuardedPair_DrawsAsNoViewDoes`).

   Also: a model said out of order now amends the model in force at its tick, not the newest said.

   Review 4 (all four seats) found two defects outside the layer guard, each fixed, and a fourth edge in the guard
   itself, which is not patched:

   - **A TF weapon's description never matched.** The view keyed what it said by the wire's `m_nModelIndex`, where
     the build's `FactsUnknown` names the client's pointer, the item's world model (`C_TFWeaponBase::ValidateModelIndex`).
     The view now passes the model it drew, the one its facts are of
     (`OnNewModel_AWeaponWhoseWorldModelTheInstallLacks_DescribesTheModelDrawn`; three probes that copied the presenter's
     wiring now call `MomentPresenter.Hear`). That matches only where the view draws the build's pointer: the plain
     item; review 5 below found the rest.
   - **A headerless span after a `.mdl` the install lacked** read that `.mdl`'s description on a track the build never
     named a known model for; with no header nothing loops (`game/shared/animation.cpp:572-580`). A lacked `.mdl` now
     counts as named (`Describe_AModelTheInstallLacksThenNoHeader_LeavesTheHeaderlessSpanUnlooped`).
   - Also: the no-view walk's re-walk for the pair's first frame was dead once a walk skips a pair bracketed before,
     and is deleted; the trailing seed's rate-change bound is tested
     (`At_ARateChangeBeforeAModelChangeInTheCurrentRun_SeedsEachRateToItsChange`, 0.51 where running to the model
     change gives 0.57). The trailing seed can leave `PlayedSeconds` negative, measured to `since` while seeded to the
     model change after it; no frame reads it there, since a frame drawing an update at or after the change has a
     curtime at or after that change's stamp.

   **The cause behind rounds 2-4 of the guard (D269).** Each round found a new edge in the same place: the guard was
   first taken from the newest frame, then the first frame, then a pair bracketed before was skipped, and now Fable
   shows the skip is itself wrong past one pair back. The engine rewrites `pPrev2` as well as the older entry
   (`c_baseanimatingoverlay.cpp:243-268`), so after guards on (A,B), (B,C) and (C,D) a delay step back to (A,B) sees
   two sequences again and guards with the model then. The lead's pass found the view's side of the same thing: a
   view's first setup on a pair it holds no record for (a forward seek) takes the model at the setup, where the no-view
   walk takes the pair's first frame. And Fable's pre-existing one: a revisited pair is rewritten from its newer entry
   as stored, where the engine's newer entry was itself rewritten. **These, and a view's record holding two guards, are
   one defect: the guard is a per-frame
   rewrite of the history, a state machine, and it is reconstructed here as a function of the tick by walking frames**
   (`docs/memory/a-state-machine-is-ported-as-a-state-machine.md`, B928). Each walk patch answers one more ordering and
   leaves the next. The method changes instead of a fifth patch: the guard's rewrites become state stepped frame by
   frame, the history as the guards left it, and that state belongs to the posing thread once it follows the walk, which
   is step 3. They stay open until then, are listed below, and are not merged open (D261: group G merges whole).

   Review 5 (all four seats) found the review-4 weapon fix half-made, and the same shape of cause one layer up:

   - **A later track of a weapon was never told** (the lead, Sonnet, Gemini). `OnNewModel` stored the facts under the
     drawn model, while `InformOccupants`, which tells a later track of the slot, runs inside the source's `PropsAt`
     before the scene substitutes the item's model, and looked them up under the source's. Review 5's fix matched the
     report by the source's path and told the drawn one; review 6 replaced it (below).
   - **The view and the build choose a weapon's model apart** (Fable): the view asks the item alone, with no team or
     style, where the build's pointer takes both and a dozen engine branches besides. Where they differ the view draws a
     different model from the engine, and its description cannot match. **The cause, for round 5 (D269): two builders of
     one fact, joined by a string.** Not patched by matching strings: B957, one builder, in step 3.
   - `_everNamed` stays whole-track (the lead, Gemini): a headerless span's answer is the engine's wherever it falls; a
     view's description stands in for a headerless span only on a track the build never set a model on.

   Review 6 (all four seats) found review 5's fix joined two strings again: a later track whose wire model differs but
   whose item is the same was not told, the source path was recomputed rather than carried, and the two maps could
   drift. It also corrected the record: **a new serial was never the source's case** (Sonnet, Fable), since the model set
   forgets a slot's report on a new serial and reports the new object itself (`Occupy`, B727); only another track of the
   same object, which a re-entry may make, depends on the source. So the join is gone instead of patched: the model set
   carries the prop's serial with its report, the source keeps each slot's last report by serial, and tells any drawn
   track of that same object, index and serial, the model drawn (`c_baseentity.cpp:1088`,
   `PropsAt_ALaterTrackOfAWeapon_IsToldTheModelDrawnOnlyForTheSameObject`, a new serial its control). And a new source
   had heard no model of an entity already drawn, older than D294: the presenter now tells the model set to report
   everything again when its source changes (`Source_SetToANewSource_HearsEveryModelAgain`).

   Review 7 (the lead) found three ways the per-slot record still lost or misplaced a report. A report was dropped when
   no track of the slot covered the frame, and the model set never sends it again. A report for another object in the
   slot overwrote the occupant's. And a told track of the same object was told the last report even when it draws
   another model. So the record is now per object (slot and serial), kept whether or not a track covers the frame, and
   only a track never told is told from it. A change of model on a drawn track needs nothing here: the model set
   reports it, since its last path for the slot differs. Sonnet found no test carried a real serial through the model
   set's report (`ModelResolved_AnEntityWithASerial_ReportsItsSerial`).

   Review 8 (all four seats) found nothing important. The lead's two findings were wrong: they assumed the report's
   track was looked up at a tick other than the one sampled, but `TrackFor` and `At` share one bound, `Alive`, at
   the same tick, and one track of a slot is alive at a time. The "never told" rule holds going back because every
   backward move rebuilds and `ForgetEntities` clears the model set's last paths (Sonnet, Fable). A check that the
   told track was the prop's object was dead for the same reason and is gone. The tests' cycles moved off the wrap's
   own edge (Fable): 0.9 to 0.3 reads 0.6 straight and 0.1 looped.

   *Not established*: two costs are unmeasured: the window and the pass evict each other from a track's one-slot frame
   targets (B891 review 12's saving) for as long as the pass runs, and the pass, at below-normal priority, takes a
   track's listing lock unchunked where the window's classifier yields to frames (B933). `PoseParameterLoops` and
   `StaticPropModel` are read only by `TimelineMomentsTests`, which goes with the timeline (D283). **The layer guard as
   a walk, to be replaced by stepped state in step 3**: a delay step back two or more pairs does not guard again where
   the engine does (`pPrev2`); a view's first setup on an unrecorded pair takes its own model rather than the pair's
   first frame's; a revisited pair is rewritten from its newer entry as stored; and a view's record holds two guards.
   The walks cost O(delay²) frames per guard question, which goes with them. A headerless run stays on the
   client clock, multiplied by the model drawn now; the engine defers it, since `FrameAdvance` returns before stamping
   `m_flAnimTime` (`:5466-5468`, the stamp at `:5525`), so the next frame with a header advances the whole interval
   at its own rate (`:5480`, `:5492-5493`), which is the model now only when no other model came between. The
   flags-only `OnNewModel` keeps the earlier model's layer looping and rate, which only tests call without facts. A
   model said out of order is not tested for what it carries over; the build never says one. Whether a track ever had a
   `.mdl` is asked of the whole track, so on a track still being built an early headerless span's answer turns when a
   later `.mdl` arrives; step 3 builds ahead of every reader. The posing thread does
   not yet FOLLOW the walk: it still runs free from the first tick, which is step 3's, when the recording is the
   walk's.
3. **The builder observes the walker host**: the one remaining builder takes each command's messages and applied
   entities from the walker host, reading the host's table, precache and string tables, and its own decode state is
   deleted. The host's duplicates of the builder's state (`_creationModels` beside `TfWeaponModels`) go in the same
   change. The posing thread follows the walk, and the layer guard's history rewrites become its stepped state,
   replacing the walks (D294's review 4, in step 2 above). The view draws the weapon model the build set, and
   `WeaponPropModels`' weapon route goes (B957).
4. Then the timeline's remaining consumers move and it goes (D283).

**Consumers to move** (exact, from `find_references`): in production, `ViewerPresenter.Frame` (`ShowMoment`,
`StepSkip`, `FinishSkip`, `DropSkip`, `SkipsAcrossFrames`, `Skipping`, `HostFrame`, `Skip`, `Holding`),
`ViewerPresenter` (`DropSkip` three times, `Follow`, `RestartSeek`, `CameraAt`, `FollowedAt`), `ViewerPresenter.Sound`
(`Skip`), `FramePresenter` and `FramePresenter.Hud` (`Skip`, `Replaying`, `ViewLeaves`, `HudSound`), and
`ViewerSession.Window` (`SkipsAcrossFrames`); three probes (`CheckpointPassProbe`, `SeekPoseProbe`,
`RewindCostProbe`); and the tests of nine files plus one UI test (`TransportUiTests`, `RewindRebuiltLine`).

### Group G, step 3: the census, and why the builder cannot observe the host as it stands (2026-12-17)

*Read, this project* (a Sonnet census, every row cited; the lead checked the `DemoPlayer` and `DemoHost` rows). Step 3
as planned above, "the one builder observes the walker host", is blocked in four places:

1. **The host offers nothing to observe.** It keeps current state only. Its HUD streams are trimmed to a window, and
   it raises nothing per command or per packet. The builder needs every command, in order, with its decoded messages
   and each snapshot's applied entities.
2. **A host steps by frame, the builder by command.** The walker runs one host frame a tick and renders each. Facts
   the builder grids itself (its frame grid from read ticks, `EndFrame`) still need each command's own read tick,
   which a per-command hook gives. Facts the host keeps per frame (corpses, soundscape) are the host's.
3. **`DemoPlayer` needs the whole recording's view commands before any host runs.** `ServerTimed` places each
   packet's origin by the delay most packets arrive with over the 333 packets either side (D238, above Valve, the
   owner's), and `Simple` scans from the file's end. Both read `DemoTimeline.ViewCommands`, which only the timeline's
   build makes. A walk cannot make the list it needs to start.
4. **The host lacks most of what the builder records.** It has no weapon client state or vision history, no effect
   feeds, no light styles, no convar history, no `everyone` roster. Those are not duplicates: the builder is their one
   builder and stays so. What the host keeps that the builder also keeps (corpses, tonemap, shadow control, suns,
   point cameras, escort, the precaches, the convars, the class sets, `_creationModels`) is the duplicate list for
   step 4, where the timeline's consumers move.

The two decodes also differ in rules the census found, each needing a verdict before one replaces the other: the
command tick the feeds are stamped with (the builder rewrites to `ReadAt`; the host stamps its frame state, feeds and
escort with the raw tick), early baselines (the builder routes at once; the host holds them until `dem_datatables`),
`dem_datatables` read again later (the host parses each; the builder only the first), and the acknowledgement (every
packet in the builder; only packets with an entity update in the host, `PacketEnd`).

**The design that follows** (the lead's, not built, for review before code):

- **3a. The messages are parsed once.** One object holds the recording's commands with their parsed messages, in file
  order, built once at open; the view commands come from it, and every host (playback, walker, recorder, a restored
  snapshot) and the builder take a command's messages from it instead of calling `MessagesOf`. That removes the
  second parse and gives `DemoPlayer` its lookahead without a built timeline. *Not measured*: the parse's time and
  memory on f12 against today's open.
- **3b. The host raises each command it processes** with its read tick, messages and each snapshot's applied entities,
  synchronously, after its own handling, so the observer reads the host's table as the packet left it. The builder
  becomes that observer: its `NetDecodeState`, `EntityDecoder` and `EntityStateTable` go and it reads the host's. The
  rule differences above are settled first, one test each.
- **3c. The walk builds the timeline.** The walker host (with the builder observing) runs before the window draws, and
  the timeline is the builder's when the walk ends; the walk's snapshots are the seek's, as today. `DecodedDemo` then
  builds no timeline of its own, and `DemoTimeline.Build(bytes)` for tests runs a host with no entity list over the same
  path. *Cost*: opening waits for the walk (97.3 s on f12, measured above) where it waits for the build today (about
  72 s), until step 4 lets the window draw behind the walk. Group G merges whole (D261), so that wait reaches no
  release; it is recorded here so step 4 is held to removing it.
- **3d. The posing thread follows the walk, the layer guard becomes stepped state, and B957's one builder** — as
  listed in step 3 above, after 3a-3c.

**The design review (Sonnet, Fable, Gemini, 2026-12-17) found it unsound in five places, and the plan is revised.**

- **3a as a store of every message breaks D283.** The owner: *"running from the front, without anything in memory,
  because valve does not keep jack shit from the demo in memory"*; Q2 allows a quick pre-read that keeps only the small
  lists the look-ahead extras need (Sonnet). Every parsed body is a `CopyBits` copy, so the store is a second file in
  memory for the demo's life (Fable). So 3a is that pre-read: one in-order parse at open keeping the view commands and
  what `DemoPlayer` reads besides them (`IsSourceTv`, `IntervalPerTick`, `MaxClients`, and the convar inputs of
  `Interpolation`), and the length a snapshot spacing needs. Each host keeps reading its own stream, as a client's demo
  player does. *Measured* (the `message-parse` probe, f12, Release): **1.8 s** for 96,596 commands and 277,262
  messages, 173 MiB allocated and none kept, against a 58 MiB file. It must stop at a bad command rather than fail the
  open (D224).
- **The builder reads the table before each packet applies**: the frame end (`EndFrame`, with the weapons' and corpses'
  data changes), the gestures against the last packet (B437), and a temp entity or entity message at its own place in
  the packet. A hook after the command is too late; it must be raised per message in order and once per applied
  snapshot (all three seats).
- **Prediction is circular.** `RecorderPrediction` is built from the timeline (`UserCommands`, `Props`,
  `ServerConVarsAt`; `DemoSystems.cs:309`), and the walker's `LocalPrediction` reads it, so a walk that builds the
  timeline would predict with none and its snapshots would not be what playing drew (D270; Sonnet, Fable). Prediction
  reads the client's own state in the engine, so this is a divergence of its own: it moves onto the host's input and
  entity list before the walk can build anything.
- **3b cannot land alone** (Fable): once the builder's decode goes, `DemoTimeline.Build(bytes)` must drive a host, which
  was 3c's. And the builder's `Snapshot`/`Resume`, `BuildThroughSnapshot` and `DemoTimeline.Checkpoints` resume its own
  decode state, so they go in the same change, with the thirteen conformance files that use a window. A host with no
  entity list is not a mode (`DemoHost` dereferences `Entities`); `Build` drives a plain `ClientEntityList`, and the
  suite's time with a host per `Build` (about 700 calls in 168 files) is measured before committing to it.
- **The walker's closures read what `Apply` sets** (`DecodedWith`, `_moment.Appearance`, `_demoSystems.ViewConVars`,
  `_game`), so the install and the appearance must exist before a walk that runs before the window.
- **Two rules are the host's bugs, settled first.** The host stamps its frame state, escort and entity feeds with the
  raw tick where the builder's `ReadAt` matches the engine (all three; it differs only for a packet before the first
  full update). And a repeated `dem_datatables` and the acknowledgement are the host's rule, which the builder must take
  (its every-packet acknowledgements are a record prediction reads, kept and named as one).
- **Also missed:** `ClockPass` and `ItemLookAhead` are further whole parses (one goes onto the pre-read or the walk,
  or is named an exception); the observer must not ride a snapshot copy (`Shared()`, or attached to one host only);
  dormancy has two sources, the builder's feed and the host's list; the load progress and `TimelinePhases` lose their
  source.

**The revised order:** the host's two rule bugs; 3a, the pre-read, with `DemoPlayer` built from it; prediction moved onto
the host; then 3b and 3c as one change (the builder observes a host per message, `Build` drives one, the builder's own
decode and resume paths and their windows go, the walk builds the window's timeline once the install is read); then 3d.

**The two rules, settled (2026-12-17).** The stamp was the host's bug and is fixed: the host stamps its frame state,
escort and the four entity feeds at `ReadAt`, as the builder does (`33e13a8fb`;
`RunFrame_AFirstPacketPastTickZero_StampsTheFrameAtTheTickItIsRead`). The first try at that test could not fail:
`SyntheticDemo.From` puts its own empty full snapshot at tick 0, so a packet at 100 is past signon state 6 and both
sides stamp it 100. The test builds its demo with `AsRecorded` and asserts the builder's first frame is at 0 as its
control. The other rule needs no change of its own. The builder reads only the first `dem_datatables` and keeps every
packet's acknowledgement where the host takes each schema and only `PacketEnd`'s; both are in code this order deletes.
The builder's decode goes in 3b and 3c, after which it sees the host's schema; and the acknowledgement list is
`RecorderPrediction`'s input, which goes when prediction moves onto the host. Patching either first would be work spent
on code that is to be ripped out (D155).

**3a, the pre-read (2026-12-18, `07145b224`).** `DemoPreRead` reads the recording's messages once and keeps the view
commands, the convar history, the interval, `cl.m_nMaxClients` and `IsHLTV`; `DemoPlayer` has a constructor over it.
The builder stopped collecting those lists and publishes the pre-read's, so each has one builder (D293), and the
read-tick rule moved out of `EntityStateTable` into `ReadTicks` for both to share. Two things turned up on the way. A
packet that cannot be read does not end the pre-read: `NetMessageReader` reports a stop and returns what it read, so the
catch first written for D224 could never run and went. And the first convar test could not fail under the sabotage of
the never-backwards stamp, because none of its stamps fell behind; it now has a packet repeating a tick after a late
signon. Not yet done: nothing in production builds the player from the pre-read, because the host still runs after the
timeline; that wiring is 3c's. The build pays a second message parse until its decode goes (1.8 s on f12).

**The review of steps 1 and 3a (2026-12-18).** Four seats: the lead's pass, Sonnet, Fable and Gemini. None found a bug in
the rule. What they found:

- **The stamp rule was written in four places**: twice in the host, once in the builder and once in the pre-read, each
  with its own "a signon keeps its block tick". It is now one method, `ReadTicks.StampAt`, which the others call. Before
  its first `dem_datatables` the host asks a table-less `ReadTicks`, for the read tick as well as the stamp (the second
  review found the read tick's fallback still hand-written). The builder's own `isSourceTv` went the same way: it now
  reads the pre-read's. That is the whole file's last `svc_ServerInfo`, not the one read so far. It differs only in a
  recording with entities before its first `ServerInfo`, or with two that disagree on `is_hltv`. Both are timeline-only.
- **Tests that could not fail.** The pre-read's tests did not pin five things: the signon's tick, the sync tick
  stamped where it is read rather than at its raw tick, the last `net_Tick` of a packet rather than the first, a
  `ServerInfo` interval out of range being refused, and the interval reaching the player. The last one was an
  overclaim: the player test ran at 0.015 s, which a missing interval also gives. It now runs a 0.03 s server, where
  the rollback is 8 ticks and the line is at 450. Each was sabotaged once and reddened its test. The signon's tick
  reddened two, because the convar test pins it too.
- **Gemini's "a full snapshot is noted without checking its length"** was rejected. The old builder noted the clock
  before the length check too, and the host counts an empty full snapshot as well.
- **Timeline-only, not fixed (D283):** a prefix or window timeline now publishes the whole file's lists; the pre-read
  reports no progress and cannot be cancelled; `ClockPass` is a third parse.
- **Queued for the D246 list, not this change.** The host's feed stamps (tonemap, shadow control, suns, point cameras,
  escort) need a test with a synthetic entity, because the host test checks only `Frame.Tick`. And the host diverges
  from the engine: `DemoHost.ReadDataTables` builds a new `EntityStateTable` on each `dem_datatables`. That resets the
  signon state, the latch and the clock, which the engine keeps.

**Prediction onto the host, the globals (2026-12-18).** The host's list now holds `gpGlobals->maxClients` (taken from
each `svc_ServerInfo`, and handed to a list built after it) and the demo's `m_fFlags` list (from the list's schema),
beside the interval it already held. Prediction asked through the list reads all three from it; asked through the
timeline, the timeline's. The census's first item, calling `LocalPrediction` after the restore, turned out not to be a
reorder: `FrameThrough` asks `PredictionSkip(outstanding)`, which reads `_serverCommandsAcknowledged`, and
`FirstCommandToExecute` zeroes it. The skip has to be worked out first and handed in, so that waits for the step that
makes prediction read the host's entities, where the order starts to matter. `maxClients` in prediction itself is
untested: it decides `CheckStuck`'s interval and which hits are players, and neither shows in an empty world.

**The recorder's movement fields on his client entity (2026-12-18).** The design for the restore: prediction reads the
`C_TFPlayer` members, which here is the recorder's `ClientEntity`, as weapon prediction already does (B862). It does
not read a `ScenePlayer` rebuilt for the host. The members it lacked are now received with the rest of the player:
max speed, gravity, hype meter, player state, eye height, movement stun amount, taunt move speed, kart reverse time,
held item, grapple target, and the `DT_Local` movement block. Each send prop is read by one `EntityState` method that
the timeline builder now calls too, so the two cannot read a field differently. One difference is kept on purpose:
the client entity resolves `m_hItem` and `m_hGrapplingHookTarget` through their serial, as `Get()` does, where the
timeline takes the bare slot. That gap is the timeline's alone (D283). Next: `PredictFrom` reads one record of these
inputs, built from the client entity when a host asks and from the `ScenePlayer` until the timeline goes, with a test
that the two agree on a synthetic player.

The movement stun time and parity and the disguise team followed, the last three members the restore reads off the
player. Stun time and parity now have one `EntityState` method each, which the builder calls as well.

One ordering problem surfaced while designing the record. The host asks for prediction BEFORE `RunPrediction`
restores the original data, so a record built off the client entity at that moment would read the previous frame's
predicted origin, velocity and tick base instead of the networked ones. The engine restores first and then runs the
commands (`prediction.cpp:1781-1784`, then `PerformPrediction` at `:1786`). The host has to ask after the restore.

So the list now asks. The host hands `RunPrediction` the tick, and the list calls its `LocalPrediction` after the
restore of the original data and before `ComputeFirstCommandToExecute` spends the acknowledgement that `skipahead` is
counted from. A test pins it: after a frame whose command left origin 100, velocity 320 and tick base 101, the next
frame's prediction reads 0, 0 and 100, what the packet left. Moving the call back before the restore reddens only that
test.

A consequence the reorder surfaced, worth stating because four older tests had leaned on the opposite. Prediction is
asked only where the port's `RunPrediction` gets that far: a local player who exists, `cl_predict` on, and predictable.
The first two are explicit in `_Update` (`prediction.cpp:1746-1768`). The third is the engine's too, but by a different
route: no function asks it, and instead `RunSimulation` simulates only the predictables list (`:1223-1273`), which he
joins in `InitPredictable` (`c_baseentity.cpp:4571`), so no command moves him before then. The step 3 review's first
round read only `_Update`, `PerformPrediction` and `RunCommand`, found no test of the flag, and called the gate this
port's; the second round read `RunSimulation` and reversed that. What does differ is everything else in the engine's
pass, which still runs: his weapons are already predictable then and are simulated, and the commands the pass walks
shorten the next frame's prediction. The third round found both, filed as B958, with the late weapons as B959. He
becomes predictable in his first `OnDataChanged`, which `ProcessOnDataChangedEvents` runs at render start, after the
frame's prediction (`cdll_client_int.cpp:2194`). So the first frame that reads him never
predicts; the second is the first. The old order asked every frame and threw the answer away. Four host tests used
the ask as a probe in a single frame: the two interval tests, the `svc_FixAngle` test, and the one that the host
hands prediction its own command ring. They now run until a later
frame predicts. The fix-angle test reads his rotation at that frame's prediction, which is the original his last
update saved, set from `cl.viewangles` by that update's `PostDataUpdate` (`c_baseplayer.cpp:865-883`). Its signon
cases still hold there, since nothing in a demo without a view moves `cl.viewangles` afterwards.

The record came next, in three steps so each lands tested. First, `RecorderInputs` holds every member of the recorder
that `PredictFrom` and its helpers read: the restore, the items and their attribute hooks, the taunt, the world's enemy
filter, the loser rule, the stun and the grapple. `PredictFrom` builds it from the timeline's player and reads nothing
else of his, so behaviour does not change. The attribute hooks go through the owner forms (`OnOwner`, `OnOwnedItem`),
which are what `OnPlayer` and `OnItem` already called, so the host can pass his own lists. A test sets every member of
a synthetic player and checks, by reflection, that each one arrives under its own name; it fails when one copy is off
by one. Second, the host has to carry his weapon and wearable lists in order, and his wearables' items, because the
hooks visit them; today it keeps items only on his weapons. Third, the record's builder from his client entity, a test
that the two builders agree, and the host's path switched to it.

The second step was wrong as stated, and reading the engine before writing it is what showed it. A player's hooks do
not visit "his weapons, then his wearables". They visit `m_Providers`, a list on his attribute manager that each item
joins and leaves on its own (`*read*`). An item re-checks its owner in its own `OnDataChanged` when the networked
`m_iReapplyProvisionParity` has changed since its last check (`attribute_manager.cpp:146-160`; the server bumps it on
every `ProvideTo` and `StopProvidingTo`, `:188`, `:204`). `CEconEntity::ReapplyProvision` leaves the old owner's list
and joins `m_hOwnerEntity`'s when the two differ (`econ_entity.cpp:285-307`). `AddProvider` appends (`:224`), and
`RemoveProvider` moves the last entry into the hole (`FindAndFastRemove`, `:246`), so the order depends on history. A
disguise wearable or weapon never joins (`tf_item_wearable.cpp:710-722`, `tf_weaponbase.cpp:5709-5740`). A weapon whose
`provide_on_active` is 1 joins only while its `m_iState` is active. A deleted item leaves through `UpdateOnRemove`
(`econ_entity.cpp:274-280`). The visiting order matters only when one hook mixes a multiplier and an addition, but it is
the engine's list, so it is a state machine to port, not a sort to compute.

The port already exists: `VisionStep` (B873) keeps exactly this list, for the vision flags and the weapon models the
timeline chooses with them. One builder per piece of state (D293) rules out a second list on the host. Moving that
builder means moving its consumers, the timeline's weapon and wearable model choices, and those are drawn from the
timeline until step 4 moves drawing. Moving vision alone would leave the drawn weapons without their vision input in
between. The owner chose to fold it into step 4 (2026-12-18): the provider list, the vision flags and the weapon models
move to the host together. Until then the host's prediction takes his items from the timeline's player.

So the third step landed with that one exception. `RecorderInputs.From(ClientEntity, ClientEntityList, items)` reads
everything else off his client entity: the networked origin, velocity, flags and the rest as received, `IsAlive()` from
`m_lifeState`, the active weapon's class and `HasTheFlag()` through their handles, for which the client entity now keeps
its class name from creation. The host's ask restores from it, where it read the timeline's player before. A test gives
every member but three a value through a synthetic packet and checks each by reflection; offsetting the origin by one,
or the class name, fails it. The three are `IsAlive`, his own attributes and his items: the first is the unsent life
state's default, and a control sends a dead one; the other two are set directly and handed in. His drawn origin is moved
off the networked one, so reading the wrong origin fails too. A second test gives his entity `FL_WATERJUMP` while the
timeline's player has none: the host's ask declines, and without the flag it predicts. Sending the host's ask back to
the timeline's player fails that test. Two
differences from the timeline's player are the timeline's gaps, not this record's: its team and class come from the
player resource, where the engine's prediction reads the entity's own, and an unsent velocity is null there and zero
on the entity, as the engine's zeroed field is.

**What the host's prediction still read off the timeline (2026-12-18, after B958).** A census of `RecorderPrediction`'s
host path found seven reads left: the server's convars, the game rules for `IsLoser()`, the world (brush entities, other
players and buildings, the round state the brush filter asks), the stun's start (`m_flStunEnd`, client state stamped in
`OnDataChanged`), the stun fade's earlier state, the deploy time's earlier active weapon, and his items (step 4, by the
owner's choice). The first two moved first, being values the list already held. The engine's convars and game rules are
globals when prediction runs, so the host's ask reads the list's as read so far, where the timeline's ask read the convars
at the command tick and the rules at the packet. The list's game rules now carry `m_nMatchGroupType` and whether a proxy
has arrived at all, since `IsLoser()` returns false on a null `TFGameRules()` (`tf_player_shared.cpp:13659`); a proxy
that is deleted later is not cleared, which no demo has shown. Two tests run the host's ask: `sv_gravity` 400 halves the
fall, and a red recorder ducking after blue's win cannot move (`tf_gamemovement.cpp:3375-3383`) while without the proxy he
does. Each reddened when its read was sent back to the timeline.

Writing the convar test found a host bug. The host handed the list its own mutable convar set, so prediction's cache of
movement convars, keyed on the instance, would never have seen a change (the weapons, the only reader until now, ask each
value afresh). Handing over the snapshot instead, the list kept the
old snapshot until the next frame start, so a prediction later in the same frame would read the convars from before the
message. The host now hands the list each new snapshot as the message is read, and the host test checks both the old
snapshot unchanged and the new value on the list; dropping the handover reddens it. The other reads (world, stun, deploy
time) are client state or entities and come next.

**The world, from the host's entities.** The engine's movement trace meets the client entities where they stand when
prediction runs. Prediction runs at the frame's end, before `OnRenderStart` interpolates (`DemoHost` keeps that order), so
an entity updated this frame sits at its network origin, put there by `MoveToLastReceivedPosition` in `PostDataUpdate`
(`c_baseentity.cpp:2544-2552`, `:3020-3027`), and every other entity where the last frame's interpolation left it. The
timeline's world placed everything at the packet's networked pose, which differs for an entity not updated this frame.
So `MovementWorld.At(ClientEntityList, …)` reads each non-dormant entity's current local origin and angles: brush
entities by their `*N` model, enemy players, and the three building classes, with the same filters as the timeline's
(the player and building boxes and the head-node lookup are now one helper each, shared by both). The client entity
now receives `m_Collision`'s solidity and `m_CollisionGroup` through one `EntityState.Collision()` that the timeline's
tracks read too. The grappling hook's held player comes from the host's entities as well. Not ported: the engine traces
`GetAbsOrigin()`, and a parented brush entity or building is placed here off its local origin; and the engine meets
every solid entity the filter passes, where this port, like the timeline, meets only the three building classes besides
players and brushes. Tests: a swept box meets an enemy, a sentry and a door at their current origin (their network
origin is set far off) and not a teammate, a dead or dormant player, a blueprint or a dormant door; on the host's ask an
enemy half a unit ahead stops his first step and a dormant one does not; his hook on a host player runs and on a dormant
one declines. Dropping the dormancy check, offsetting the door, and handing the world an empty list each reddened their
own case.

**The stun, as client state on his entity.** The timeline's ask rebuilt `m_flStunEnd` by walking back through its
packets to find where the stun parity last changed. It also declined to predict inside the 0.2-second fade, because the
fade's start is `StunMove`'s own state, which no packet carries. The engine keeps all of it on the player. On a
non-creating update, `CTFPlayerShared::OnDataChanged` (`tf_player_shared.cpp:1440-1450`, called at
`c_tf_player.cpp:4589`) compares the parity with the one latched in `OnPreDataChanged` (`:1424`). When it moved, the
function stamps the end at this frame's curtime plus `m_flMovementStunTime`, adding 1.5 s for a control stun. Then
`UpdateLegacyStunSystem` (`:7458-7463`) mirrors the end, the amount and the flags into `m_ActiveStunInfo`.
`GetAmountStunned` and `GetStunFlags()` read that mirror, not the networked fields (`:9938-9946`,
`tf_player_shared.h:570`). `IsControlStunned` and `IsLoserStateStunned` read the current `m_iStunFlags`. `StunMove`
(`tf_gamemovement.cpp:563-608`) keeps the lerp target, the last change and the fade-out flag on the player, and
prediction does not restore them. So the host's list now stamps the mirror in `ProcessOnDataChangedEvents`, and the
host's prediction reads it. It starts `StunMove` from the members the last run left and writes them back after the walk.
It no longer declines inside the fade. `PredictedPlayer.ActiveStunFlags` is the mirror's flags; the timeline's ask fills
it with the networked flags, which is what it used before. Not ported: `m_iStunAnimState`, which decides the 1.5 s and
can move the end (B961; the timeline shared it). Tests: a moved parity stamps (8, 128, flags) at curtime 5 with a 3 s
stun, 9.5 for a control stun, 8 for one with no active index. The creating packet stamps nothing, and an update that
keeps the parity leaves the mirror. On the host's ask, the mirror stops his step where the networked amount is 0. Mirror
flags without `TF_STUN_MOVEMENT` let him step. A fade the last run left 0.1 s ago halves his step. Each written-back
member is asserted. Sabotage reddened only its own case each time: reading the current flags, the networked amount, or
a zero fade start; stamping on every update; dropping the index check; stamping on creation.

**The deploy time, on the weapon entity.** `m_flLastDeployTime` is a member of the weapon, 0 from its constructor
(`tf_weaponbase.cpp:317`). Only `Deploy` sets it, to curtime (`:1319`), and no table sends or predicts it. On the client
the only caller is prediction's weapon switch (`Weapon_Switch`, `basecombatcharacter_shared.cpp:38-65`); the re-deploy
in `tf_player_shared.cpp:5478` is server-only. So a stamp outlives the run that made it. The timeline's ask rebuilt it
by walking back through the commands and asking the timeline for the active weapon before each one. The host's ask now
reads `ClientEntity.LastDeployTime` off the active weapon's entity, and a switch in the walk stamps that entity. After
this, the host's prediction reads only his items off the timeline (step 4); the timeline's pause, which the host's ask
never used, is no longer read on its path. Tests: a bat deployed 0.72 s before the jump lets the Atomizer's third jump
dash and 0.69 s does not (`tf_player_shared.cpp:12867-12873`), with no switch on the timeline. A switch stamps the
bat with its command's curtime, and a select of the weapon already held leaves the stamp. Reading another entity's stamp
reddened only the 0.69 case, and a wrong stamp only the switch case. Not ported, as before: the `Weapon_Switch` branch
that re-deploys a weapon already held while it is holstered or invisible.

### Group G, the items move to the host before 3b+3c: the design (2026-12-18)

D295 moves the provider list, the vision flags and the weapon model choices to the host before 3b+3c. The owner picked
that over a bridge that reads the timeline as it is built. After the stun and the deploy time, the items are the only
thing the host's prediction still reads off the timeline. A census (Sonnet, read-only) found what each side holds.

**What exists.** `VisionStep` is already the port of the engine's state machine. It keeps `m_Providers` per player in
the list's own order (`AddToTail`, `FindAndFastRemove`), each item's old parity and providee, the old active weapons, the
weapons' client state and the opt-in caches. `VisionStep.DataChanged(slot)` is `ReapplyProvision` on a moved parity.
`TfWeaponModels` feeds it:

- `Packet` runs after each packet's apply. It builds one `VisionEntity` per decoded entity that has an attribute
  container, is a TF weapon, has `m_iState`, or is a player.
- `DataChanged` runs per changed entity.
- `UpdateVisionFlags` runs `Render` and `CommitRender` around that loop.

Today only the timeline drives it. `DemoTimeline.EndFrame` runs `UpdateVisionFlags`, then the `DataChanged` loop, then
`UpdateVisionFlags` again (`DemoTimeline.cs:9045-9068`). The timeline also records every input into `LocalVisionHistory`.
The playback side then replays those inputs once per render to get the drawn frame's flags, because the build cannot know
the watcher's frame timing (B882). The host already owns a `TfWeaponModels` through its `PropFeed`, but it only reads the
wearable classes from it. Its `ClientEntity.Item` is built with the timeline's own `ItemOf`, and only for TF weapons the
local player owns. It holds no `m_hMyWeapons`, no `m_hMyWearables`, no parity and no provider list.

**What moves, in this order:**

1. **The host drives its `TfWeaponModels`, as the engine's client does.**
   - `Packet` runs after `ClientEntityPackets.Apply` in `DemoHost`'s packet path, over the entities that packet applied.
   - `DataChanged(slot)` runs from `ClientEntityList.ProcessOnDataChangedEvents`, in its per-entity loop.
   - `UpdateVisionFlags` runs where the timeline's `EndFrame` placed it: before and after that loop, once per host frame.

   The host runs one frame per render, so the drawn frame's flags become the host's own, computed at the watcher's frame
   timing. No replay is needed for that. The engine places for each call are the ones `TfWeaponModels` already cites;
   each is checked against the host's frame order before code.
2. **The host's player carries his items in provider order.** Items come from his provider list (`VisionStep.Sources`)
   rather than from "weapons, then wearables". Each item's `SceneItem` comes from the same `ItemOf`, now for every item in
   the list, not only the local player's TF weapons. This fixes the prediction divergence noted earlier: the engine's
   hooks visit `m_Providers`, which the timeline's sort does not match.
3. **Prediction reads the host's items.** After this, `RecorderPrediction`'s host path reads nothing off the timeline,
   which removes the circular dependency the design review found.
4. **The timeline stops building its own, in 3b+3c.** When the builder observes the host, it records the host's vision
   inputs and the host's items, not its own `TfWeaponModels.Packet`. `LocalVisionHistory`'s replay then has no builder of
   its own, and its readers (`IMomentSource.VisionFrameAt` and the rest) move to the host's flags in step 4.

**Getting to Valve's shape is the point.** The first draft of this section called the move a design change to hold for
review, and folding it into 3b+3c "too large". The owner corrected that: *"the design change is the fucking point"*,
*"the point is to get the design to valve"*. The engine's client keeps the provider list, the vision flags and the items on
its entities, and runs them per frame; it has no timeline. So the host takes them, and each timeline builder goes as soon
as its readers read the host. D261 means no merge ever carries the interim.

**Engine reads, before each part's code:**

- Does `ClientEntityList.ProcessOnDataChangedEvents`'s order match where the engine runs `CEconEntity::OnDataChanged` and
  `ReapplyProvision` (`attribute_manager.cpp:146-160`, `econ_entity.cpp:285-307`) relative to the player's own
  `OnDataChanged`?
- Where does the client compute `g_nLocalPlayerVisionFlags` in a frame, and does `DemoHost`'s frame have the matching
  point?
- `m_hMyWeapons` and `m_hMyWearables` are networked on the player. The host must receive both as handles and resolve
  them through their serial.
- What else reads `ClientEntity.Item` today? Widening it from local TF weapons to every item must not change those
  readers.

*Not measured*: the cost of running `VisionStep` per host frame against today's per-render replay. Both do the same
work once per render, so no change is expected, but it has not been measured.

### Group G, the items on the host: parts 1 to 3 landed (2026-12-18)

**The host drives its own `TfWeaponModels`.** `DemoHost` hands each applied packet to it: a full packet releases every
provision first, a delete or a re-entered slot releases its own (`iclientnetworkable.h:99-101`), then the received
`m_iState`s and `Packet`. The `m_iState` rule moved out of the timeline's builder into `TfWeaponModels.StatesReceived`,
so both callers run one rule (D293). Before the frame's `ProcessOnDataChangedEvents`, the host runs the provision half
of the `OnDataChanged`s in the queue's order: `UpdateVisionFlags`, then `PlayerChanged` and `DataChanged` per queued
entity, then `DataChangedDone` and `UpdateVisionFlags` again, where the timeline's `EndFrame` runs them. The host's own
copy keeps no input history (`KeepsHistory` false), because nothing replays it. The install's facts reach the list
through `ClientEntityList.Install`, asked per packet as `CorpseModels` is, and are added to the checkpoint's shared set
the first time (B870). Nothing runs before they exist.

**Each player carries his `m_Providers`.** After that loop every player entity takes his list from `VisionStep`, in the
engine's order: `AddProvider` appends and `RemoveProvider` fast-removes (`attribute_manager.cpp:223`, `:245`).
`ClientEntity.Item` is now set for every econ entity, a TF weapon whoever owns it or anything carrying
`DT_AttributeContainer`'s parity, a wearable included, as every `CEconEntity` holds its item. Before, it was only the
local player's TF weapons. `TfWeaponPrediction`, the one earlier reader, filters by owner, so the widening changes
nothing it reads.

**Prediction reads the host's items.** `RecorderPrediction`'s host path builds his items from his providers' entities in
list order. It no longer calls `PlayersAt`. That was its last read of the timeline's players. This also closes the
divergence noted above: the timeline hands "weapons, then wearables", the engine's hooks walk `m_Providers`.

Tests:
- The host plays the timeline's own order demo and leaves [8, 9, 10], then [10, 9], then [10, 9, 8] on the recorder's
  entity. Without the install's facts it stays empty.
- An Atomizer bat deployed at 0.78 gives the spent dash back when it is in his list. Left out of the list, it gives
  nothing, even though it is his entity and his active weapon. His timeline player carries no items in either case.
- A weapon owned by another player and a wearable each keep their item. An entity with neither a weapon class nor a
  parity keeps none.

Each test reddened under its own sabotage: the order reversed on the host, a fixed list in prediction, and the `Item`
limited to weapons. Each sabotage reddened only its own cases. The first host assertion compared a tuple holding a list,
which compares by reference and could never pass. It was found because the control case reddened under a sabotage that
should not reach it.

*Not done yet*: the host computes the vision flags, but nothing reads them. Moving `LocalVisionHistory`'s readers and
the weapon model choices to the host comes next, and so does deleting the timeline's own builders (part 4).

### Group G, the host's vision flags: once per render (2026-12-18)

**The first cut ported a timeline workaround.** It computed the flags before and after the frame's `OnDataChanged`s,
as the timeline's `EndFrame` does. The engine has one caller of `UpdateLocalPlayerVisionFlags`: `OnRenderStart`, before
the interpolation and before `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2151`, `:2156`, `:2194`; read
2026-12-18 with a control: `IsLocalPlayerUsingVisionFilterFlags` found about 25 callers, so the search was not empty
by accident). The timeline's second call exists because it cannot know when the watcher's next frame comes (B882).
The host runs that frame itself. So the host now computes the flags once, at the start of `OnRenderStart`, and
exposes them as `DemoHost.VisionFlags`. An item registering in a frame's `OnDataChanged` reaches the next render.

Test: goggles entering in the first packet give that render 0 and the next one Pyro. The control is goggles with parity
0, which never provide, so every render reads 0. Putting the second call back reddened only the providing case, which
read [1] instead of [0, 1].

**What the engine does with the flags** (read the same day, quotes in the session's scratch file, not the repo):
- A TF weapon's world model is translated with the weapons-check flags when `GetWorldModelIndex` is called. The result
  is stored by `SetModelIndex` at its update, in `CTFWeaponBase::PostDataUpdate` → `UpdateModelIndex`
  (`tf_weaponbase.cpp:3457-3482`) and in `C_BaseCombatWeapon::OnDataChanged` (`c_basecombatweapon.cpp:157-164`).
  Neither class overrides `ValidateModelIndex`.
- A wearable or ammo pack is translated at every draw, with the plain flags: `DrawModel` → `ValidateModelIndex`
  (`c_baseanimating.cpp:3195`), whose `CTFWearable` and `C_TFAmmoPack` overrides set `m_nModelIndex` from
  `GetWorldModelIndex()` first (`tf_item_wearable.cpp:511`).

So on the host the weapon's model belongs on its entity, fixed at its update. The timeline's `VisionUpdate` and
`ConVarPlayback.PlayedBy`/`PlayedWith` exist only to recover after the fact which render played the update. They have
no host equivalent and go with the replay (D295 addendum). The weapon choice is still tied to the timeline's
`ScenePropTrack` (`TfWeaponModels.AfterUpdate`, `WeaponCall.Track`). Moving it onto `ClientEntity` is the next part.

### Group G, the weapon's model on the host (2026-12-18)

A TF weapon's client model state now lives on the host's `ClientEntity`. That state is `m_nModelIndex`, the held
pointer, `m_iCachedModelIndex`, and a builder's created viewmodel. `TfWeaponModels` reads it through one narrow
interface, `IWeaponModelState`. The timeline's `ScenePropTrack` implements the same interface until it is deleted, so
both paths run one model-choice code (D293).

The host runs the engine's two steps at the engine's two places:
- **`UpdateModelIndex`** runs in the packet's `PostDataUpdate` loop (`ClientEntityPackets.Apply`), before the
  latch. It reads the flags the last render computed (`tf_weaponbase.cpp:3455-3484`). The host hands it to `Apply` per
  packet as a function, not as a stored delegate. A stored delegate would carry the original host into a checkpoint
  copy. A TF weapon's wire `m_nModelIndex` is the viewmodel set by the server's `Equip`
  (`basecombatweapon_shared.cpp:1012-1015`). The receive no longer copies that model onto a TF weapon. Only when the
  weapon cannot name a model (no install) does the wire model stand, as in the timeline.
- **`C_BaseCombatWeapon::OnDataChanged`** runs in the frame's `OnDataChanged` loop, after this render's flags
  (`c_basecombatweapon.cpp:134-164`). A weapon watched in-eye therefore takes its world model back within the frame.

The packet's vision inputs (`TfWeaponModels.Packet`) now run before `Apply`. They read only the decoded table, so the
weapons' `PostDataUpdate`s see them, in the same order as the timeline.

**A received-only `m_nSequence`.** The host's receive used to write the held `m_nSequence` into every animating
entity on every update. `RecvProxy_Sequence` runs only for a carried field. So the `SetSequence( 0 )` of a weapon's
world-model branch (`tf_weaponbase.cpp:3480`) must survive an update that does not carry the sequence. `AnimationSent`
gained `Sequence`, and the receive writes the sequence and `ReceivedSequence` only when the field is carried. This
applies to every entity, not only weapons, because the proxy behaves that way for every class.

`OwnerInFirstPerson` and the builder's created-viewmodel rule moved from the timeline's private `Builder` into
`TfWeaponModels`. `NoteViewModel` now takes the received list and decides for itself whether the class builds objects.

Tests on the host, each with its control:
- Goggles registered in frame 1 reach the weapon at the third packet: flamethrower, then Rainblower. Goggles that
  never provide keep the flamethrower.
- A builder in first person takes its created viewmodel until a restatement.
- A weapon turning first person keeps sequence 0 until the server restates 7.
- A weapon watched in-eye shows only its world model. The recorder's own weapon keeps its viewmodel.

Three sabotages, each reddening only its own cases:
- Setting the wire model in place of the wanted one reddened the four model cases.
- Writing a sequence that was not received reddened both sequence cases.
- Dropping `OnDataChanged`'s model reddened only the in-eye case.

Still on the timeline, next: wearables, whose model is chosen at each draw with the plain flags plus the watcher's
`tf_spectate_pyrovision`. Also drawing the host's weapons and wearables (`PlayedClasses`), and deleting the replay.

### Group G, every entity's vision models on the host (2026-12-18)

The host now validates each updated entity's model in its `PostDataUpdate` (`DemoHost.ValidateModels`,
`c_baseentity.cpp:2609`). It uses the flags the last render computed, and keeps what every later draw chooses among on
the entity (`ClientEntity.Vision`). The rules are the timeline's own (`TfWeaponModels.VisionOf`, `Validated`), so one
code serves both:
- A wearable or ammo pack takes its creation model (`m_nWorldModelIndex`), untranslated in its creating update
  (`tf_item_wearable.cpp:510-516`, `:796-806`; `c_tf_ammo_pack.cpp:112-118`).
- Every entity but a player takes the `m_nModelIndexOverrides` entry the flags select (`c_baseentity.cpp:2494-2532`).
- A TF weapon's pointer is the override, or its own `m_nModelIndex` again.

At draw, `DemoHost.DrawnModel` resolves those choices with this render's flags and the watcher's
`tf_spectate_pyrovision` (`c_baseanimating.cpp:3194-3196`).

The host's own map of wearable creation models is gone. Its corpse gear reads `TfWeaponModels.CreatedModel` (D293).

Tests: the timeline's three cases, run on the host:
- overrides by flags;
- a pickup created and never updated taking the render's Pyro override, including from the watcher's cvar;
- a wearable or ammo pack drawing its translated creation model.

All 16 cases pass. Three sabotages, each reddening only its own cases:
- Drawing with no flags reddened the four Pyro draws.
- Keeping no creation model reddened the two translations.
- Validating the update with no flags reddened the two flag-selected overrides.

Next: the view draws weapons and wearables from the host entity (`PlayedClasses`, `DrawnModel`). Then the timeline's
replay goes.

### Group G, the view takes model choices and flags from the host (2026-12-18)

When the host draws a frame, the scene now gets that frame's model choices and vision flags from the host:
- **The model choice.** A prop whose model the host chooses takes the host entity's model and choices
  (`TimelineMoments.HostModel`), whichever list places it. That means a TF weapon, or any entity with per-draw choices.
  A played class takes its pose from the host as before, and now its model too.
- **The flags.** `VisionFrameAt` returns the host's `OnRenderStart` flags, with the watcher's `tf_spectate_pyrovision`
  as read now (`cdll_client_int.cpp:2151`). The host's props carry no update to replay, so the timeline's
  `VisionUpdate` and `ConVarPlayback` are not read on a host frame.

**Pose still from the timeline.** A weapon's or wearable's pose still comes from the timeline. Both are bone-merged
to their owner, whose pose the host already draws. Moving their placement is not part of this step.

**The first test could not fail.** It compared the host's choices with the prop's by reference. The two paths give
equal records, and the no-copy shortcut keeps the timeline's object, so the comparison said "not the host's" either way.
The kept test runs the timeline and the host on different demos: the host's wearable is a Demoman's bombs and the
timeline's is a hat no row translates. So only the host's path can draw the Pyroland bottle. Two sabotages each
reddened only the hosted case:
- `HostModel` not taking the host's choice.
- The host frame handing weapon flags 0.

`RecordingWeaponFacts` moved to TestSupport, so a Scene test can give a host an install.

### Group G, corpse gear and HUD events take their flags from the host (2026-12-19)

The timeline's vision replay had two readers left on a host frame. Both now read the host.

**The host reads the cvar where the engine does.** `GetVisionFilterFlags` reads the watcher's `tf_spectate_pyrovision`
inside `UpdateLocalPlayerVisionFlags` (`c_tf_player.cpp:8080-8087`, called at `cdll_client_int.cpp:2151`). The host's
client now asks for it there, through `ClientEntityList.ClientConVars`, and the step's `Vision` and `WeaponVision` include
it (`VisionStep.Render(spectatePyrovision)`). Before this, the host's flags left the cvar out and the view added it at
the draw. So a spectator's host-side `ValidateModelIndex` at `PostDataUpdate`, and a weapon's translation at
`OnDataChanged`, ran without it. `DemoHost.RenderVision` is the one value: `VisionFrameAt`, `DrawnModel`, the corpses
and the HUD stamp all read it. The view no longer reads the cvar a second time on a host frame.

**Corpse gear.** `CreateBoneAttachmentsFromWearables` copies each wearable's model name into a gib with no overrides
(`c_tf_player.cpp:10219`, `:10232`). So the gear keeps whatever the wearable's last validation chose. The host builds
corpses at its frame's data-change events, after this render's `UpdateLocalPlayerVisionFlags`. It therefore keeps the
render before's flags (`renderBefore`, read just before the update) and bakes one onto each corpse it builds
(`SceneRagdoll.GearVision`): the render before, or this frame's own for a spy whose `UpdateWearables` revalidated the
gear in the corpse's frame (`GearRevalidated`). `CorpseGearVision` returns the baked flags when present. A rewind or a
jump replays host frames from a checkpoint, so a remade corpse bakes with the cvar of its replay.

**HUD events.** A frame's packets fire their game events before that frame's `OnRenderStart`. So the host stamps each
event it reads with `RenderVision` at the read, which is the render before (`SceneGameEvent.Vision`).
`HudEventFeed.ResolveFrame` takes the stamp ahead of the playthrough's answer and the frame before's. An event from the
timeline's build has no stamp and falls back as before.

**The test helper drew no host frames.** The existing hosted corpse tests drew frames with `VisionFrameAt` only. The
host ran only at the last `PropsAt`, so every one of its renders saw the final cvar. The presenter calls both every
frame, and the helper now does too.

**Tests and sabotage.**
- `PropsAt_AHostCorpsesHat_TakesTheHostsRenderBeforeItAndKeepsIt`: the host's cvar is the opposite of the view's, and
  the host's flips after the corpse. Ignoring the baked flags reddened both cases and nothing else.
- Baking this render for every corpse reddened only the undisguised hosted case.
- Reading no cvar on the host reddened the three cvar-on hosted corpse cases and the host's `DrawnModel` Pyro case.
- `RunFrame_AGameEvent_IsStampedWithTheRenderBeforeItsRead`: the cvar turns off in the frame that reads the event.
  Stamping 0 reddened the cvar-on case. A stamp taken from that frame's own render would be 0. That is argued from the
  test's shape, not sabotaged, because the stamp is taken at the read and has no other place to move to.
- `ResolveFrame_AHostsEvent_TakesItsStamp`: ignoring the stamp in a reset window reddened only that case.

**Still open.** A corpse or event the walk built before a checkpoint carries the cvar of the walk's frames, not of a
later replay's. A seek that lands after such a corpse keeps the walk's flags. TF2 would replay those frames with the
cvar as it is at the seek. *Interpolated*: no demo has been measured for it. The timeline's replay layer
(`ConVarPlayback`, `VisionRenders`, `PlayedBefore`) now has readers only on the timeline-only path (no `Playback`).

### Group G, landing sounds come from the host's first-time prediction (2026-12-19)

**The engine.** `CBasePlayer::PlayStepSound` returns at once when `prediction->InPrediction() &&
!prediction->IsFirstTimePredicted()` (`baseplayer_shared.cpp:673-676`). `IsFirstTimePredicted` is
`!cmd->hasbeenpredicted` (`prediction.cpp:1632`). The landing's call is `PlayerRoughLandingEffects` from `CheckFalling`
(`gamemovement.cpp:3996`). So a landing sounds once: in the frame whose prediction runs its command for the first time.
A re-prediction of the same command after the next packet makes no sound.

**Before.** `RecorderPrediction` kept its own record of which sequences had sounded (`_landings`, `_lastPending`,
`_predictedThrough`), and the sound presenter drained it with `TakeLandings`. That record was a second copy of
`hasbeenpredicted`, which the host's list already keeps per command.

**Now.** Each `PredictedCommand` carries its movement's landing (volume and surfaceprop name). `ClientEntityList`
keeps, per `RunPrediction`, the commands it ran for the first time that landed (`Landings`). The sound presenter reads
the host list's `Landings` once per host frame. `TakeLandings`, `PredictedLanding` and the private record are deleted.

**Tests.** `RunPrediction_ALandingPredictedAgain_SoundsOnlyTheFirstTime` (Core): the same landing command runs in two
frames and only the first keeps it. The corpus test
`RunPrediction_PlayingThroughAPovDemo_SoundsEachHardLandingTheServerSawOnce` now plays the badlands POV through a
`DemoHost` and compares against the server's own hard landings, as before. It predicts the same four of the server's
seven at the same command ticks as the 2026-10-07 measurement. `StepClientSoundsOver_AHostFramesLanding_SoundsOnceForThatFrame`
(Presentation) draws each host frame twice and hears its landing once. Each of the three was reddened by its own
sabotage: the first-time check dropped, the once-per-host-frame check broken, and the `Landing` fill emptied.

### Group G, the recorder's drawn velocity and ground come from the host (2026-12-19)

**The engine.** `m_vecVelocity` (`DEFINE_PRED_FIELD_TOL`, `c_baseentity.cpp:498`) and `m_hGroundEntity`
(`DEFINE_PRED_FIELD`, `c_baseplayer.cpp:405`) are predicted fields. The pass restores the packet's values before it
runs anything (`prediction.cpp:1781-1784`), and each command's move leaves its own on him. Whatever reads
`GetAbsVelocity()` or `GetGroundEntity()` on the local player after prediction reads those.

**Before.** The host's list already took each command's velocity, but not its ground. The drawn recorder then ignored
the host: `TimelineMoments.PlayersAt` asked `RecorderPrediction.MotionAt` for a second prediction, run with the
timeline's globals.

**Now.** `PredictedSlot` holds `m_hGroundEntity`, saved and restored with the networked part. Each `PredictedCommand`
carries whether its move ended on the ground, and `Perform` writes it through the timeline's existing rule
(`DemoTimeline.PredictedGround`, now shared): the ground he had, the world's where he had none, none off the ground.
*Interpolated*: the port's movement says only whether he is on the ground, not which entity its trace hit.
`ClientEntityList.LocalMotion` reads the local player's velocity and ground. `PlayersAt` takes it wherever a host has
landed on the tick. `MotionAt` is now read only where no host has landed.

**Tests.** `RunPrediction_ACommandsMove_LeavesItsGroundAndVelocityTillTheNextPass` (Core, three cases): restoring a
null ground as anything else reddened the null case. `PlayersAt_ALandedHostsPrediction_DrawsTheRecordersVelocityAndGround`
(Scene, two cases): reading the timeline's prediction instead of the host's reddened both.

**Still open.** `m_fFlags` (`DEFINE_PRED_FIELD`, `c_baseentity.cpp:504`) is not predicted on the host, so the
recorder's `FL_ONGROUND` and `FL_DUCKING` are the packet's, as they were. The error check compares neither field
(B946). The seek scan's `VelocityThrough` still predicts from the timeline for ticks no host has landed on; it goes with
3b+3c.

### Group G, 3b+3c begins: the timeline's windows and resume paths go (2026-12-19)

**Why first.** Step 3b makes the timeline's builder observe the host's decode instead of running its own. The builder
could snapshot itself and resume (`BuildThroughSnapshot`, `BuildResumingTwice`, `Builder.Snapshot`/`Resume`), and
`DemoTimeline.Checkpoints` walked a demo once, trimmed a builder copy at each checkpoint and built a short "window"
timeline from it (D217 step 3). Every one of those copied the builder's own `NetDecodeState`, decoder and entity table,
which is exactly what 3b removes. None had a production caller: the viewer seeks through the host's
`SceneCheckpoints`, and these were read only by tests and the deleted `timeline-resume` probe (D180: unread by
production is dead). D295 settles it: a timeline workaround is deleted, not ported.

**Deleted.** `TimelineWindows`, `DemoTimeline.Checkpoints` (walks, clock pass, cuts, census, cost), `BuilderSnapshot`,
the builder's snapshot, resume, trim, checkpoint and lease members, `WindowEquivalence` and `TimelineAnswers` (whose
only caller was `WindowEquivalence`), `LocalVisionHistory.KnowRecording` (a window's view of the whole recording's
reads), and `WindowReach`'s record half (`For`, `Covers`, `TrackTicks`, `OutputTicks`). `WindowReach` is now a static
class holding the HUD's two tick conversions, which production reads.

**Tests.** Gone with the code: `WindowReachTests`, `CheckpointSettleCarryConformanceTests`,
`TimelineBuilderSnapshotTests`, `TimelineCheckpointsTests`, `TrimmedTrackCorpusTests`, the lease case
`Trim_AfterTheOutputIsHandedOut_IsRefused`, and every `Window_*` or resume case in the mixed suites. `CheckpointWindowSweepConformanceTests` loses its sweep and its window cases, and keeps the
seeded generator and its three whole-timeline cases, because the interpolation oracle and the playback suites draw
their tracks from it. Two whole-build cases moved to the new `DemoTimelineBuildTests`. `EveryPathConformanceTests`'s
oracle no longer walks windows; its playthrough, seek and rewind paths are unchanged.

**Still here, and dead in production.** `ScenePropTrack.TrimBefore` and `CarryListingAt`, the `DropBefore` family under
them, and the suites that test trimmed tracks (`TrimmedLatestChangeConformanceTests`, `SharedTargetsTests`,
`PrunedFloorConformanceTests` and some cases of others). They have no production caller now that windows are gone.
They go in their own commit, because the suites around them also test untrimmed behaviour.

Not verified by looking: nothing drawn changes, since no production path read any of this.

### Group G, 3b: the trim goes (2026-12-19)

`ScenePropTrack.TrimBefore` went, with everything only it wrote: `CarryListingAt`, the held and floor carries, the
reset seeds, the carried arms, the held velocity, the entry before the oldest kept, `ClientSideFlip.Primed`, and in
`InterpolatedHistory` `DropReceivedBefore`, `HoldFrom`, `OldestKeptBy`, `DropsBefore`, `PrimeSettle` and the primed memo.
The readers of those fields stay where unwinding them would reach deep into `ScenePropTrack`, which itself goes later
in D283: `FloorQueryAt` passes a null `TrimCarry` and `SmoothVelocityAt` a null anchor, each with a comment. The
`DropBefore` methods on `PoseKeyframes`, `HeldValues` and `TailList` are left too; they have no production caller and go
with the track.

Suites: `TrimmedLatestChangeConformanceTests` is deleted whole, and the trim cases of ten others, including one
200-seed `[Range]` case — Core Scene|Schema went from 5,472 to 5,215, Presentation from 999 to 998. Four cases that
also tested untrimmed behaviour kept that half under a new name.

`ScenePropTrackAtBitIdentityTests` was re-recorded, 0xC60ACAD152A44106 to 0xFA23A7EA9659576A: its seeded tracks were
trimmed, and now are not. There is no control, since the trim cannot come back without the deleted code; the input
stream is otherwise the same, because the test still draws the random numbers the trim used. The no-animation-bracket
fallback that test said only a trim reaches has no route in from the suite now.

Not verified by looking: nothing drawn changes, since no production path trimmed a track.

### Group G, 3b: prediction is the host's alone (2026-12-19)

**The engine.** `CL_RunPrediction` reads the client's own `cl` and entities (engine x64 `0x180092710`, D205); there is
no second prediction over a whole recording. `RecorderPrediction` still had one: a timeline path that read
`DemoTimeline.UserCommands`, `PacketAcknowledgements`, `PlayersAt`, `Props`, `ServerConVarsAt`, `RulesAt` and
`ServerPausedAt`. The design review of 3b+3c found it circular: a walk that builds the timeline cannot predict from it.

**Now.** `RecorderPrediction` takes only the map. Its one entry is `FrameThrough(tick, input, list)`, the host's
`LocalPrediction`; everything else it reads is the asking list's. Deleted with the timeline path: `VelocityAt`,
`MotionAt` and its cache, `VelocityThrough`, the public `PredictFrom`, the tuple `FrameThrough`, `IsLoserAt`, the stun
stamp and fade reconstruction (`StunExpireTime`, `StunFadeUnknown`, *interpolated* and this port's own), the deploy time
rebuilt from the command list (`LastDeployTime`, `ActiveBefore`), and the list form of `Pending`. In `MovementWorld`
the timeline's `At`, `BrushTracks` and `Boxes` went; the host's `At` holds their rules. `TimelineMoments.Prediction`
went. Where no host has landed on a tick, `PlayersAt` now leaves the recorder on his packet velocity, and the seek
scan's `ActivityPlayerAt` reads the landed host's motion or the networked velocity; the scan itself goes in step 4.
That is a timeline-only path (D295), and group G merges whole.

**Probes deleted**, since their subject is gone: `recorder-seek-scan`, `recorder-speed-gate` and
`recorder-prediction-gaps`, with `RecorderGate` and `PovMatch`. Their measurement document says so at its top.

**Tests.** The timeline's controls and reconstructions were deleted: the timeline-versus-buffer agreement, the
`MotionAt` cache, the timeline's pause, the stun fade (two), the deploy-time rebuild (seven cases), `IsLoserAt`'s
command-tick convars, the three `Boxes` cases, the list `Pending` bound, and the corpus check that the moment source
drew the timeline's prediction. Converted to the host's list: the last-sent, outstanding, restored-command pause
(through an internal `skipAhead` seam), large tick base and no-packet cases; the flag layout pair; the in-run weapon
switch; `IsLoserOn`'s `GetBool`; four `Pending` cases onto the ring; and a new own-sentry case in the host's
`MovementWorld.At` test. The corpus accuracy test now plays the badlands POV through a host and compares, per packet
gap, the run that re-ran exactly the commands the next packet acknowledges against that packet's velocity.

Still read off the timeline by tests only: `RecorderInputs.From(ScenePlayer)`, `DemoTimeline.UserCommands` and
`PacketAcknowledgements`. The last two go with the builder's own decode.

Not verified by looking: what the viewer draws changes only on ticks no host has landed on, which the playthrough
never draws.

### Group G, 3b: the timeline's builder observes a host (2026-12-19)

**The engine.** The client decodes a demo once: `CDemoPlayer::ReadPacket` hands each command to the client state,
whose handlers apply each message and `CL_ProcessPacketEntities` each snapshot to the one entity list. Nothing reads
the file a second time with a decoder of its own.

**Now.** The timeline's builder has no `NetDecodeState`, `EntityDecoder` or `EntityStateTable` of its own. It reads
the host's (`DemoHost.NetState`, `Decoder`, `Table`), and the host tells it five things as it reads, in order:

- `Command`, each command before its messages, after the host has noted a packet's tick, so the stamp and read tick
  are the host's own (`DemoHost.StampAt`, `ReadAt`);
- `Message`, each message the instance baselines do not take, before the host handles it;
- `Applying`, a kept snapshot decoded and not yet applied, where the builder ends the frame before and a full packet
  releases its weapons' client state;
- `Applied`, the entities the host's table applied, which the builder releases and records from;
- `CommandRead`, after a command's last message, where the builder samples and records its frame.

The host no longer has a step of its own for the builder: it notes the clock (`net_Tick`, `svc_SetPause`, the full
snapshot's signon state), drops a delta before the first full update, and applies, and the builder's copies of those
went (its `ApplyPacket`, its `NoteClock` calls, its `Drops`). The observer is a `[StateCopy.NotCopied]` field, so a
checkpoint or a resumed copy reads on without it.

`DemoTimeline.Build` drives such a host to `dem_stop`: a plain `ClientEntityList`, read as a skip from the start reads
(`DemoHost.ReadToEnd`), so nothing waits and prediction does not run. `BuildThrough` gives the host the prefix. The
builder still parses the schema once at its start, from the same `dem_datatables` bytes, because the feeds made from it
(`PropFeed`, the effect class names) observe messages read before the host reaches that command; the class ids agree.
Before the host's `dem_datatables` the builder fires no gestures and samples nothing, as there are no entities.

**Measured** (`decode-cost`, `demostf-cp_process_f12-2026-08-08-2207`, Release, with the install's facts, one rep
each): `6e6ca3d01`, the builder's own decode, **67.9 s, 8.45 GB** allocated; this change, **107.0 s, 11.34 GB**. Both
ran 121,310 attribute hooks, the same count, so the vision step saw the same packets. The extra 39 s is the host's own
work per packet: its client entity list, its prop feed, corpses and HUD streams, which the builder duplicates until
step 4 moves the timeline's consumers onto the host and deletes the builder's copies. Group G merges whole (D261), so
that cost reaches no release; it is recorded here so step 4 is held to removing it. The test suites barely moved:
`Core.Tests`' Scene and Schema run took 42 s against 39 s before.

**Tests.** No test changed. Every `DemoTimeline.Build` in the suites now goes through a host, and the first run failed
in two ways, each fixed: the builder fired gestures and sampled entities for commands read before `dem_datatables`
(synthetic demos write packets there), and a prefix ending before it asked the host for a table it never made.

**Still the timeline's:** `messageTicks` is now 0, since the host parses the messages (`TimelinePhases.Messages`); the
load progress counts commands as the host reads them. `DemoTimeline.UserCommands` and `PacketAcknowledgements` are read
only by tests and stay as the builder's record of the host's commands until step 4. The walk (D284) and this build are
still two hosts; 3c makes them one.

Not verified by looking: nothing drawn changed in any test, and no screenshot was taken.

### Group G, 3c: what stands between the walk and the timeline (2026-12-19)

**The plan was** for the walker host, with the builder observing it, to build the timeline before the window draws.
**It cannot yet, and the reason is an ordering the plan did not list.** The walk's snapshots must be what playing drew
(D270), and playing predicts the recorder's movement against the world: `CGameMovement::TracePlayerBBox` traces the
player's box with `UTIL_TraceRay` (`gamemovement.cpp:772-779`), which here is `RecorderPrediction`'s world, the loaded
map's level (`DemoSystems.World`). So the walk must run after the map is read. But the map read takes the timeline.

*Read, this project* (a Sonnet census of the open path, every row cited; the lead checked the `LoadedMap.Read` and
`Apply` rows). Before the first frame the open reads the timeline in about sixty places. They fall in three kinds:

- **What the engine precaches from its string tables.** The model and dynamic-model tables (`Precached`, through
  `DemoModels.Needed`, `Sprites`, `Dynamic` and `Precache`), `ParticleEffectNames`, the effect-dispatch and decal names,
  and the sound names. D286 already says the source of what loads is the engine's precache tables, not the timeline.
- **Whole-recording precomputations done with the map.** Every shot traced into tracers and impacts (with `RulesAt`,
  `ServerConVarsAt` and the doors' positions per shot), every dispatch into impacts and stuck arrows, every decal,
  explosion, heal beam and muzzle flash walked for its particle or material, the door brushes
  (`SolidBrushEntities.From(Props)`), the painted items, and the worn and carried models walked over every frame's
  players. The engine does none of these at load: the client makes each effect in the frame it fires.
- **The scene itself.** `DemoSystems.Open` binds `TimelineMoments`, `TimelineEyes`, `TimelineViewmodels`, the sound
  schedule and the appearance (`DemoAppearance.Ensure` walks every frame's players); `AddEffectSounds`,
  `DecalEffects.Landings` and the camera's first mode read it too. These are step 4's and step 6's consumers.

So the order changes: the load-time consumers move first, each to where the engine keeps it (the precache tables, read
at signon, with D287's look-ahead above them; each effect made by the host in the frame it fires). Once the map read
needs no timeline, the walk follows the map read, the builder observes it, and `DecodedDemo` builds none. The two-phase
`Apply` the plan implied (open, wait for the walk, then the timeline's half) would be built only for step 4 to remove
(D155), so it is not built.

**Landed with this section: the demo player is made from the pre-read.** `DecodedDemo.Read` reads the pre-read once
and hands it to `DemoTimeline.Build`, which publishes its lists rather than reading the file again; the window's
`DemoPlayback` hosts and `DemoSystems.Open` make their `DemoPlayer` from it (`DemoPlayer(DemoPreRead,
InterpolationSchedule)`). The snapshot spacing now budgets over the header's length (`LoadedDemo.LastTick`) rather than
the timeline's last frame; both are only the memory budget's estimate of the demo's span. The test
(`DecodedDemoTests.Read_ADemoWithServerInfo_KeepsThePreReadTheTimelineWasBuiltFrom`) asserts the timeline's view
commands are the same list as the read's; a sabotage that read again inside `Build` reddened it.

**The model tables move into the pre-read** (the first of the load-time readers). `DemoPreRead.Precached` is the one
builder of the `modelprecache` and `DynamicModels` arrivals, read from every signon, packet and `dem_stringtables`
block as the table callbacks fire (`ReadStringTables`, `0x1801e86a0`, fires `SetModel`, `0x1800a3d10`, before the first
frame), stamped where the host stamps the command. The timeline hands out that list and keeps only its `ModelPrecache`
resolver. A prefix build (`BuildThrough`) now carries the whole file's arrivals, as it already did the view commands:
timeline-only. The test `Precached_APreloadInTheBlock_IsThePreReadsAndTheTimelinePublishesIt` asserts the pre-read's
entry (preload, at level load, tick 0) and that the timeline's list is the same object; a sabotage that skipped the
`dem_stringtables` block reddened it and two older timeline tests.

**The entity-named load lists move into the item look-ahead's pass** (the second). D287's `ItemLookAhead.Collect` already
decodes every snapshot with the host's own steps and no timeline, so it now also lists what the level load read off the
timeline's tracks and frames: every model any entity's index names (`m_iWorldModelIndex`, else `m_nModelIndex`, else a
rope's `m_iRopeMaterialModelIndex`, the order the timeline's `ModelFor` reads), the rope materials among them, each
player's custom model, whether any player was ever a ghost (`TF_COND_HALLOWEEN_GHOST_MODE`, B767), and each weapon in hand
as `GetActiveWeapon` dereferences it, with its item, class and the holder's class (`GetPlayerDisplayModel`,
econ_entity.cpp:1167). The players are read after every snapshot, not only when they change, because a weapon can change
under a player who sends nothing. Tested on synthetic demos, each with its control, and for custom models and ghosts
against the timeline's own answer; a sabotage that read no player reddened exactly the three positive cases.

**The level load then reads the pre-read and the look-ahead, and no timeline frame** (the third). `DemoModels` takes the
precache tables from `DemoPreRead.Precached` and every entity-named list from `CarriedItems`: the `DynamicModels` entries
D287 holds are the ones an entity named, rope materials get their `_back` twin, ghosts and custom models add the client's
gibs, and a held weapon's model comes from its `(item, class, holder's class)` triple rather than a walk of every frame.
The HUD's item panels need every item a player carried, so the pass also keeps each distinct item a frame's player lists
(`m_hMyWeapons`, then `m_hMyWearables` while he has a weapon, as the timeline's list did) and his disguise weapon
(`m_Shared.GetDisguiseWeapon()`, tf_hud_playerstatus.cpp:457). A slot is made into an item again only when its state's
version moved. Tested on synthetic demos with controls: the corpse specimen's two lists carry exactly its four listed
items and not the hat in neither list, a disguise handle carries its scattergun and an empty slot nothing, and a rope
beside a prop lists only the rope's material as one. One sabotage of the three rules reddened exactly those three cases.
`LoadedMap.Read` still receives the precache list through the timeline, which only hands on the pre-read's list until the
map read takes the pre-read itself; nobody has looked at a level loaded this way.

**Every precache table is the pre-read's** (the fourth). `DemoPreRead.Precached` now carries each table with a callback,
not only the two model tables: the sound, generic, decal, `ParticleEffectNames` and `Materials` arrivals too, each
reader picking its table by name. The level load's particle systems take the `ParticleEffectNames` arrivals in place of
the timeline's dispatch feed, and its decal materials resolve every `decalprecache` entry, as `SetDecal` (`0x1800a3bf0`)
takes each on arrival, in place of only the decals a recorded event placed; that is more materials, and the same picture.
*Read, engine* for the callbacks (the table above); *not measured* how many more decal materials a real match loads.
Tested by a pre-read conformance case (particle, decal and sound arrivals, `SetSound`'s guard skipping index 0, and
`EffectDispatch`, which has no callback, as the control) and the two existing `ParticleSystemsUsed` table tests, which now
read through the pre-read; a sabotage that kept only the model tables reddened all three. The decal route has no test of
its own: resolving a decal needs an install. The sounds still come from the timeline's schedule: the `soundprecache`
table loads every entry (`PrecacheSound` always preloads, `SoundEmitterSystem.cpp:1507`), and how that sits under the
sound cache's 512 MB cap is to be measured before it moves.

**The effect walks for particle names go** (the fifth). The level load listed the systems of every recorded explosion,
heal beam and muzzle flash. Those systems are the weapon scripts' and the weapons' own `Precache`
(`CTFWeaponBase::Precache`, tf_weaponbase.cpp:475-519: muzzle flash, the three explosion effects, the tracers;
`CWeaponMedigun::Precache`, tf_weapon_medigun.cpp:349-363), which is shared code: the server runs it for every weapon it
registers and puts each name in `ParticleEffectNames`. *Measured* with a new probe, `particle-walks-vs-table`, its control
the crit glow every player precaches (tf_player.cpp:3034): every gcor era from 2007 carries the table (224 names in 2007,
391 in 2009), and the walks named nothing beyond it on a 2017 match (`20171113_2240_cp_badlands_red_blu`, 2,610 names)
and only `medicgun_beam_red_targeted` and `_blue_targeted` on a 2008 SourceTV demo (296 names), whose server predates the
targeted beam this client draws. So the list is now the table, the client's own lists as before, every beam variant
`CWeaponMedigun::Precache` names for both teams (keeping the 2008 targeted pair), and each medigun item's
`custom_particlesystem` for both teams, from the look-ahead (D287; no SDK code precaches it). `ExplosionEffects.Used`
had no other reader and is deleted. Tested by `ParticleSystemsUsed_ADemoWithNoBeams_HasEveryBeamVariantForBothTeams`
(the control: the demo's table names no beam); a sabotage dropping the targeted variant reddened it. The tracer names
still come from the load's traced shots until tracing moves to the host.

**War paint reads the look-ahead's item wires** (the sixth). `PaintedIn` walked every prop track's item and wire; it now
takes `CarriedItems.ItemWires`, each item entity's definition with its wire attributes, read by the look-ahead when the
entity is created and again on an update that carries an attribute element: the same two moments the timeline's track
read its wire (B234, B754), held once per distinct wire, whose equality is structural. Tested by three look-ahead cases (a
wire sent from creation, held once over three updates; one first sent by a later update, held beside the creation's
empty wire; and the control, no attribute, one empty wire) and the existing `PaintedIn` conformance case, now over a
wire list. A sabotage that read the wire only at creation reddened the later-attribute case alone. The fixture gained
`TfWeaponSpec.WireAttributeFromFrame` for it.

**The worn list reads the look-ahead's attached models** (the seventh). `WornModels.From` walked every prop track's facts
history for a stamp with a parent and took its model and every model its `ValidateModelIndex` could reach
(`VisionModels.Reachable`, c_baseentity.cpp:2494-2532; B548). The look-ahead now does the same at each `Enter` or
`Delta`: the moveparent resolved by handle and serial (B231), the wire model as the timeline's `ModelFor` names it, and
`TfWeaponModels.VisionOf` with the host's own inputs (`DemoHost.ValidateModels`), the wearable's or ammo pack's creation
model noted at its creating update whether attached or not (tf_item_wearable.cpp:796-806). A TF weapon adds only its
overrides: its own model is its item's, which the item lists already name. *Measured, differential*, with a one-off probe
against the timeline's walk, every model the walk named that neither the look-ahead nor the item lists did, and the
reverse: zero both ways on five demos (2008 SourceTV badlands, 2017 badlands, a 2026 public POV, a 2026 bot match, a live
SourceTV granary). The 2008 and bot demos attach only TF weapons, so the look-ahead's own set is empty there and the item
lists carry everything. The probe compared against the code this step deletes, so it went with it. Tested by three
look-ahead cases (an attached hat with a Pyro override holds both; no override, only the hat; no gear, nothing) and four
on the filter (a brush, "", none, and a Studio model held once whatever its case). Sabotages dropping the reachable models
and the Studio filter each reddened their one case.

**The sound precache list is the look-ahead's played list** (the eighth). `DemoSounds.Precache` took the timeline's
`SoundsToPrecache`, every non-stop named sound its recorded `svc_Sounds` played; the look-ahead now reads the same
messages through the same `SoundsOf`, with the `soundprecache` table read as the host reads it, and holds
`CarriedItems.PlayedSounds` in first-played order (the order the cache lets go at its cap). `SoundsToPrecache` and its
test-only factory are deleted. *Measured, differential*, with the `sound-table-vs-played` probe: the look-ahead's list
equals the timeline's, name for name and in order, on four demos (334, 507, 244 and 71 names; 2017 and 2008 badlands, a
2026 public POV, a live SourceTV granary). **The table itself was the first candidate and was measured out**: every table
entry decoded is 2,362 to 2,368 MB on the three modern demos and 547 MB on the 2008 one, against the cache's 512 MB, where
the played lists are 14 to 110 MB. The engine precaches every entry (`PrecacheSound` with preload,
SoundEmitterSystem.cpp:1507), but that its audio cache then streams rather than holds them decoded is *recalled, not
read*; this viewer holds decoded samples, so the played list stays the load's, an addition above Valve that the whole
recording makes possible. Tested by six `Play` cases (the old list's: once, every one in order, case, a stop, a stop beside
a play, an empty name) and two look-ahead cases (a signon hum and packet shots, the hum's stop and the repeat named once;
the control, no sound messages). Sabotages admitting stops and skipping signon sounds each reddened their one case.

**Shots, impacts and arrows are made on the host as each fires** (the ninth). *Read from published source:*
`C_TEFireBullets::PostDataUpdate` (c_tf_fx.cpp:48-58) runs `FX_FireBullets` (tf_fx_shared.cpp:158-405) on
`DATA_UPDATE_CREATED`, which `CL_FireEvents` hands it when the event fires, and the shooter is
`ToTFPlayer( ClientEntityList().GetBaseEntity( iPlayer ) )` as the table stands then. The timeline's `ShotFeed` read the
shooter when the shot ARRIVED, and `LoadedMap.Read` traced every shot once at load against the doors' recorded track. Both
go: `DemoHost.Fire` now hands every fired temp entity to an `ITempEntityReceiver` on the client list, and the viewer's,
`ClientShots`, decodes and traces it there (the shooter, his weapon and item, the doors where they stand, and
`tf_use_fixed_weaponspreads` with the match group, all read at the fire), keeping the client's `tracerCount` and its own
fire-order place counter. Its histories are `EffectLog`s, whose full 64-entry chunks `StateCopy` shares, so a checkpoint
copies one chunk at most. `TimelineMoments.Shots` and `BulletScene.Shots` reach it from the playback's host; the decal,
impact-particle and burst consumers read it per frame. The server's world `Impact` landings left the load-time sound list
(`DecalEffects.Landings` keeps only the entity ones) and sound in `Step` at their own place and reliability, outside any
shot's sound group, because `StartGroupingSounds` brackets `FX_FireBullets` alone (tf_fx_shared.cpp:99). The tracer
particle precache is every system a weapon's `Precache` names (tf_weaponbase.cpp:495-520): red, blue, and both crits.

*Measured, differential*, with the `tracers` probe on `demostf-cp_process_f12-2026-08-08-2207` against the commit before
it: 1,425 shots both; impacts 11,453 both, one moving from concrete to terrain; tracers 5,619 against 5,609, the ten all
blue scattergun. **The ten are not explained yet**: equal impacts with fewer tracers means the counter's phase differs,
not the hits, and the fire-time shooter and doors are the expected cause but no one tracer has been traced to either.
Open beside it: an event in a demo's last packet is not fired at all on the host (found writing the receiver's test,
whose fixture now ends on a tail effect); whether `CL_FireEvents` runs after the stop command in the engine is unread.

*Not ported*, filed here: `FX_FireBullets`' client `DoAnimationEvent` for a non-local shooter, and
`mult_bullets_per_shot`, which neither the load's trace nor this applies. *Timeline-only gap*: the checkpoint pass plays
no `ClientShots`, so a seek's pre-roll hears no landings or whizzes; it goes with the timeline (D283).

Tested by three receiver cases on a played synthetic demo (every fired temp entity in stream order; the shooter read off
the host's table, with a slot holding nobody as the control; the dispatch's name through the host's `EffectDispatch`
table), three `EffectLog` cases (indexing across two chunks and a tail, out of range, and a `StateCopy` left as it was
while the original grows), `StepOver` cases for the server's world impact (its place and reliability, the sky beside it
silent) and on a static prop, and `ShotOrder` over a place. Sabotages renaming the class handed over, reading the tail's
first entry and dropping the reliability each reddened their cases.

**The first cut shipped a decal bug, caught reading the next step's code.** `DecalEffects` built its world decal replay
once a map over whatever bullet list the first frame held, which is the empty one before playback has a host, so no bullet
would ever have decaled the world or a static prop, and after a seek it would have kept walking the host the seek
replaced. Every test built its content fresh per step, so none could see it. The replay now starts again whenever the
drawn host's list is another one (a new host, or a seek's copy), clearing the props' decals with it. Tested by a step
with no bullets, then the host's, then a copy of them: one prop decal after each; a sabotage that kept the first list
reddened it.

**The doors are the host's as they stand** (the tenth, step (C)'s first part). `LoadedMap.Doors` was built at load from
the timeline's prop tracks and asked "where was door N at tick T". Every reader is now answered from the drawn host's
entities: `SolidBrushEntities.From(table, modelOf, models)` is every `CBaseDoor` on a brush submodel at its networked
origin, which the footstep's ground trace (`MASK_PLAYERSOLID_BRUSHONLY`), the freeze panel's callout trace and the decal
mesh's riding doors read per frame through `TimelineMoments.DoorsOn`. A bullet's decal on a door needs the door where it
stood at the FIRE, not now, so `ClientShots` keeps it on the impact (`ShotImpact.Brush`) and `DecalReplay` shoots into
that, in the model's frame (`R_DecalShoot` into the brush model); the replay's tick-indexed door lookup is gone.
`LoadedMap.Read` now reads the timeline only for its precache tables. Tested by two `SolidBrushEntities` cases (a brush
door at its origin with its submodel's head node; a studio-model door and a dynamic prop on a brush model as controls);
a sabotage admitting dynamic props reddened both. *Not tested:* the `Brush` capture in `ClientShots`, which needs a map
level to trace; the tracer differential covers it only in count.

**The map read takes the pre-read, not the timeline** (step (C)'s second part). Those precache tables were the
timeline's only remaining use in `LoadedMap.Read`, and it only handed on the pre-read's list (`DemoPreRead.Precached`),
so the read takes that list now: the viewer passes `decoded.PreRead.Precached`, a reload the copy it kept. Whether a
demo is open (the decal system, the impact effects' materials, the war paint, the crit glow's warm-up) is asked of the
list being there. `LevelSystems.Load` still takes the timeline beside it for `SoundOrigins` alone, which moves once
every class plays from the host. No behaviour changes, so no new test: the existing warm-up and frame cases run with the
list in the timeline's place.

**The walk starts after the map read** (step (C)'s last part). The walk's host traces each shot as it fires, so a walk
begun before the level is read makes snapshots missing every shot fired until then. Production already read the map on
the load worker before `Apply`; the synchronous load, which only tests call, read it inside `Apply` after the walk had
started, and now starts the walk after. The device reload (`LoadMap`) still clears the level while a walk may be running,
so a walk still under way through a lost device drops the shots it crosses in that window: named, not fixed (interpolated:
a device lost while the walk still runs has not been seen in a log). *Not tested:* no viewer test loads a map with shots.

**3c's "the walk builds the timeline" is dropped, reversing the revised plan above.** That plan had the builder ride the
walk's host so the decode stops running a host pass of its own (the f12 decode cost from 67.9 s to 107.0 s recorded
above), and named its own price: opening waits for the walk (97.3 s on f12) where it waits for the build (about 72 s),
"until step 4 lets the window draw behind the walk". So it is a slower open, built for step 4 to remove along with the
builder it re-homes: the intermediate D155 rules out. The builder stays driven by the decode until step 4 deletes it,
and the doubled pass goes with it.

**The received pose has one builder** (D293). What the wire says about how an entity is drawn (origin, angles, eye
angles, scales, sequence, layers, controllers, render state, fades, sprite, beam, trail, rope, portal window, pose
parameters, parities, skin, cycle, weapon state, visibility, effects) moved out of `RecordProp`'s initializer into
`ReceivedPose.Of`, so the host builds its scene props from the same function the timeline's tracks record with. The
track keeps only what is its own clock: the animation start, a TF weapon's client `m_nSequence`, the chamber and the
sprite ramps, applied with `with`. A pure move; the Core and Scene suites under the timeline, prop, pose, sprite, beam,
weapon and host filters pass unchanged (1,291 of 1,293 with 2 skipped, and 1,766 of 1,766).

**Every prop is now drawn off the host.** `DemoHost.PropsInto` walks the client entity list and keeps what the leaf
system would draw: an entity with a render handle (`ShouldDraw` and not dormant), not a player, not a viewmodel, and
not hidden by its own `ClientThink` (`HidesItsModel`). Each is built by the same `ReceivedPose.Of` and `PropOf` the
timeline uses, placed where the host's frame left it, with the model its `ValidateModelIndex` chose. The client's own
clocks (the chamber's start, the sprite ramps, when an item and its effects were received) are stamped on the host's
entity as each packet lands, by the `ClientStamps` functions the timeline's tracks call too. `TimelineMoments.PropsAt`
reads the timeline only when the host does not stand on the tick (a jump waiting on the walk, D284), and
`PlayedClasses` gates the players alone.

*Measured* by the `host-props` probe, which compares the two per prop and names why a prop one side draws is missing on
the other. On `demostf-cp_process_f12-2026-08-08-2207`, every 10th tick (3,863,646 props): the host draws nothing the
timeline does not. Identity fields agree except the model on 382 (one `CTFKatana`: the host takes the item's world
display model, `c_shogun_katana.mdl`, as `CTFWeaponBase::GetWorldModel` does before any per-class model,
`tf_weaponbase.cpp:681-700`; the timeline drew the wire's `c_shogun_katana_soldier.mdl`). Positions differ by more than
half a unit on 13,984, mostly pipebombs, and the cycle on 9 sentry samples: **not established** which side is right;
the host runs the engine's interpolation, the timeline its own. The timeline draws more, and every row was read:
`kRenderNone` entities and projectiles hidden by their `ClientThink` (the engine draws neither); a `CTFWearable` whose
model index is 0 (no model, so `ShouldDraw` is false); and four brush `CBaseEntity`s (`*41` to `*47`, indices 111 to
117) plus three props in the first second, whose slots the signon re-enters as a new class (`CLightGlow`,
`CSceneEntity`). The engine deletes the old entity on such an enter; the timeline kept drawing it. Those are timeline
defects and leave with it (D295). Two decode bugs were found on the way and fixed: the NULL model `""` crashed the studio
header read (`OnNewModel_TheNullModel_ReadsNoHeader`), and B962, which had left every cosmetic precached after signon
without a model on both readers.

**Every player is now drawn off the host too, and `PlayedClasses` is gone.** `DemoHost.PlayersInto` walks the client
entity list for each player in the PVS and builds him with the same `Received` and `ReceivedDetail` the timeline's walk
calls (D293), placed and posed as the host's frame left him. What the client keeps on `C_TFPlayer` and the wire does
not carry is stamped on the host's entity as his updates arrive: `OnAddBurning`'s start time (`curtime` when
`TF_COND_BURNING` is added, cleared by `OnRemoveBurning`, `tf_player_shared.cpp:7295-7306`, `:6884`), the overhead icons
(`OnDataChanged` on an update, `SetDormant`'s stop on a PVS exit, and `ClientThink` once a frame from the think list,
which runs dormant or not), and the local player's screen overlay. The speed is `EstimateAbsVelocity`, the drawn yaw
`m_angRender`, and the recorder's velocity and ground are prediction's. `DemoHost.DormantPlayersInto` lists those out of
the PVS at their last received origin (B725), and `IsDormantAt` asks the host's entity. The timeline answers only where
the host does not stand on the tick (a jump waiting on the walk, D284).

*Measured* by the `host-players` probe, which compares every public field of the player and his detail by reflection,
a list by its elements. On `demostf-cp_process_f12-2026-08-08-2207`, every tick (96,629 frames, 1,255,864 players): no
player held by one side and not the other, no dormant set that differs, and every wire field, item, overhead icon and
burn state the same. Three fields differ, each one the host's anim state replaces: the host's pose (the timeline has
none), `MainRestarts` on 1,102,943 (the two anim states are separate counters, and the host's is the one whose pose is
drawn), and `Posture` on 229,734 (the host's carries `LacksCrouchWalk` from `BodyOf`, the timeline stored it unset). f12
has no burning player, so the burn clock on real bytes is **not established**; the synthetic tests
(`DemoHostPlayersConformanceTests`) predict it exactly. Sabotaging `HostPlayers` to hand the timeline's players back
reddens `PlayersAt_ALandedHost_DrawsItsPlayersNotTheTimelines` and the prediction tests.

### The host keeps the effect dispatches it fires

The recorded effect lists come next, starting with `CTEEffectDispatch`. `DemoHost.Fire` now logs each dispatch into
`DemoHost.Dispatches` when `CL_FireEvents` fires it, before the receiver sees it. The host holds the `EffectDispatch`
and `ParticleEffectNames` tables as received, so it holds every name a dispatch needs. The place number
(`DemoHost.Fired`) is the host's count of fired temp entities; `ClientShots` reads it and keeps no counter of its own.
A dispatch logs the tick it FIRES, not the tick its packet arrived on.

*Wrong first*: the stamp was the host's `PlaybackTick` in the frame that fired it. *Measured* by the new
`host-dispatches` probe on `demostf-cp_process_f12-2026-08-08-2207`: 1,878 dispatches on each side, every field equal,
and every host tick exactly one after the timeline's. The timeline's stamp is `DemoTimeline.FireTick`, the tick the fire
TIME falls in (rounded down), and that one was checked against TF2: f12's scattergun impact plays at 13849, not 13850.
A frame on a whole tick fires an event due inside the tick before it, so the firing frame's tick is one late there. A
frame between ticks would stamp it right, so the stamp depended on frame timing, and a seek's whole-tick walk would have
stamped it differently from playing. The stamp is now taken when the event is QUEUED (`ClientEvents.Queue` carries it
and hands it back when the event fires, as `DemoHost.FiredTick`). It is `FireTick` of the arrival tick, the wire's
delay and the watcher's interp, so the frame that fires it does not decide it. `ClientShots` stamps its shots and its
impact dispatches with it too, so the shots had the same one-tick lag. *Measured after*, the same probe and demo:
1,878 of 1,878 dispatches equal, the tick included. The shots' ticks after the change are not measured on real bytes.

The consumers that only read a window move onto the host's feed in the same change: the tracer lines
(`ImpactParticles`), the rope shakes (`EffectEntities`) and the sentry muzzle flashes (`BurstEffects`), through
`TimelineMoments.Dispatches`. With no host (the checkpoint pass) they draw none, as the shots already do. Still on the
timeline: the owned `"ParticleEffect"` dispatches, whose stops (`DispatchStops`) are computed from the whole recording
with the owner's deletion known in advance (`Dormancy.DeletedAfter`), and the entity impacts of the model decals, read
once per demo for the seek's replay. Both are future knowledge the host cannot hand over. They move with the client's
own particle property and with the seek replay layer.

**Then the host took the timeline's whole `EffectFeeds`, not a lone dispatch feed.** One builder for every one-shot temp
entity (D293): `DemoHost.Effects` records each fired one, with `bIsPlayer` and the shooter read off the host's table as it
fires (`CL_FireEvents` runs `PostDataUpdate` then). The host's place counter is the feeds' own (`EffectFeeds.Offered`).
The explosion bursts, the blood, the `CTETFParticleEffect` bursts and the sparks read it next to the dispatches, through
`BurstFrame.Effects` and `ImpactFrame.Effects`. The tests play each synthetic demo on a host as well (`Hosted.Build`,
`SyntheticEffects.Played`, which adds a tail packet so an effect in the demo's last ticks still fires).

*Measured*, the probe now `host-effects`, on f12, every feed paired by position: dispatches 1,878, explosions 2,629,
decals 2,333, blood 2,812, TF particles 75, sparks 230, every one equal on both sides, ticks included. Shots 1,425, of
which 3 differ, and only in the shooter's weapon. The timeline read it when the shot ARRIVED, the host reads it when
it FIRES, an interp window later: twice a different weapon (the shooter switched inside the window), once none. The
engine reads it at the fire (`FX_FireBullets` from `C_TEFireBullets::PostDataUpdate`), so the host's are the right
ones. The viewer's shots already came from `ClientShots` at the fire, so nothing drawn changes.

**The received feeds followed: light styles, rope impulses, muzzle flashes, medigun beams.** None of the four is a temp
entity. Each is read as its message or its entity arrives, so the host records it where it reads the packet. The
`lightstyles` table is read in its string-table cases, and a signon update holds from the start, as on the timeline. A
rope's `svc_EntityMessage` goes to the entity at its index, and only the rope's own class id is an impulse
(`c_rope.cpp:2082-2095`). The medigun's beam and the weapon and viewmodel muzzle-flash counters are read in the
packet's entity loop. That last one is one method, `DemoHost.ObserveWeaponFeeds`, which the timeline's walk now calls
too (D293), so the two cannot drift before the timeline goes. The light styles, the rope kicks, the beams and the weapon
flashes read the drawn host's feeds (`LightStyleFrame.Styles`, `EffectEntityFrame.RopeImpulses`, `BurstFrame.HealBeams`
and `.MuzzleFlashes`). With no host they step nothing.

*Measured*, `host-effects` on f12, 96,629 frames: muzzle flashes 8,530, beams 915, healing stops 705, all equal, ticks
included; light styles equal on all 618,432 samples (every style at every tenth tick; control: style 0 ends `m`). Rope
impulses 0 on both sides, which is no reading. No corpus demo carries one (finding 73). So the host's routing is held
by a synthetic rope (`RunFrame_ARopesSetForceMessage_IsItsImpulseOnTheHost`), with a message for another class id and
one for an empty index as the controls. Still on the timeline's lists: the medigun SOUNDS and the explosion sounds,
which `DemoSystems` builds once per demo into the sound schedule, so they move with the schedule itself.

**The owned particle stops are written as they happen, not computed from the whole recording.** An entity's own
`"ParticleEffect"` dispatch (`PARTICLE_DISPATCH_FROM_ENTITY`) lives in its `ParticleProp()` until something calls
`StopEmission()` on it. Three things do: a `"ParticleEffectStop"` sent to it (`c_particle_system.cpp:269`), a later
dispatch on it with `PARTICLE_DISPATCH_RESET_PARTICLES` (`:193`, read only inside the FROM_ENTITY branch), and the
entity's deletion, which takes its particle property with it. The timeline knew all three in advance: `DispatchStops`
walked the whole list and asked `Dormancy.DeletedAfter` when the owner would be deleted. The host has none of that
future. It keeps what the client keeps: each entity's running owned dispatches (`EffectDispatchFeed`'s `_running`), and
writes the stop tick into `EffectDispatchFeed.Stops` when a stop or reset arrives, or when the host deletes the owner
(`StopEmission`, called from the entity loop when `EntityDormancy.DeleteCount` moves). The host now keeps its own
`EntityDormancy` for that and for the econ particles' dormancy, which `BurstEffects` reads as `BurstFrame.Dormancy`.

Why reading the stop late is the same as knowing it early: every reader acts only once the frame's tick is at or past
the stop (`_burstShown >= stopTick`, `tick >= stop + window`), and by then the host has met it. *Measured* on f12 before
`DispatchStops` was deleted, the host's stops against the timeline's computed ones: 1,878 of 1,878 equal, 286 of them
stopped (the control: a reading of nothing would be zero). The cases `DispatchStops`' tests held moved onto the feed
(`EffectDispatchFeedConformanceTests.Stops_*`, `StopEmission_*`). The host's half, calling `StopEmission` when it deletes
the owner, had no test at first: sabotaged, every Core and Presentation test stayed green. It is held now by
`RunFrame_AnOwnedEffectsOwnerDeleted_StopsItAtTheDelete`, a synthetic demo that deletes one owner, with an owner never
deleted as the control. Not measured: a deletion and a stop on the same tick,
in either order, on real bytes.

**The model decals' server impacts followed.** `DecalEffects` picked the `"Impact"` dispatches on entities out of the
timeline's whole list once per demo. It now reads them from the drawn host's dispatch feed (`DecalFrame.Dispatches`), from
where the last frame stopped; a host restored from a checkpoint is another feed and is read from its start. Each impact
keeps its index in the feed, which seeds its decal pick, and the host's feed matches the timeline's entry for entry on f12
(the `host-effects` count above), so the picks are the same. The seek's decal replay reads the same list: at the landing
the host has fired everything up to the target. The replay itself is still the timeline-era layer D295 deletes; this
moves only its input. Tested by the decal suite against a hosted synthetic demo (17 of its tests redden when the feed
is not read), and by `DecalFrameAt_WithAHostedPlayback_CarriesTheHostsDispatches` for the presenter's wiring.

**The host keeps every sound it reads, the first step of moving the sound schedule.** The schedule (`SoundSchedule`)
is built once per demo from the timeline's whole `Sounds` list, merged with the client-made sounds the timeline's
explosion, beam and corpse lists predict. Two of its readers reach past the HUD's reach (`HudHeard` forgets after
it): a skip dispatches every static sound and stop in the ticks it crosses (B550), and a seek's pre-roll deals each
script's deck from what it crossed (B876). So the host now keeps the whole list too, as `DemoHost.Sounds`. It takes each
sound where `HudHeard` takes it: in read order, with a signon's sound placed at the first packet sound's tick, and a late
signon's put after the sounds held at that tick. This is above Valve only in what it keeps. `CL_DispatchSounds` empties its
queue once a frame, and the list exists so that we can seek.

*Measured*, `host-effects` on f12: 23,772 sounds on both sides, 0 differ, ticks included. Held by
`Sounds_ASoundPastTheHudsReach_IsKept` (two sounds 5,000 ticks apart; control: `HudHeard` has forgotten the first) and
by the late-signon test, which now asserts the whole list too. With the first sound past tick 1,000 dropped, only the
new test reddens. The schedule still reads the timeline. Next, the client-made sounds come off it, so it can read
the drawn host's list. *Measured* on `rgl-pug-2026-08-10-pov` too: 37,958 sounds on both sides, 0 differ.

**Each blast carries the local team it fired under.** `TFExplosionCallback` picks an item's replacement sound with
`GetWeaponReplacementSound( pLocalPlayer->GetTeamNumber(), … )` (`tf_fx_explosions.cpp:136-143`), asked as the event
fires. The timeline's sound builder asked `RecorderTeamAt(blast.Tick)` of the whole recording instead. The host now
stamps `SceneExplosion.LocalTeam` from its frame as `Fire` records the blast, so the explosion sounds can be built from
the host's feed without a whole-demo lookup. *Measured*, `host-effects`: on the POV pug, 3,483 blasts, every one with a
team, 0 differ from `RecorderTeamAt`; on f12, a SourceTV recording, 2,629, every one with a team, 0 differ. The
SourceTV result matches the memory note `sourcetv-has-a-local-player`: the SourceTV client is its own local player.
`DemoSystems`' remark that "a SourceTV recording has none" is wrong, but its code asks `team is not null`, which holds
on f12, so nothing heard changes. Held by `RunFrame_ABlastAfterATeamSwitch_CarriesTheLocalTeamAsItFired`: team 2, then
3 after a switch. Its control is a recording whose local player entity was never sent, which gives no team. Stamping
none reddens that test alone (1 of 6,652).

**One list of the host's sounds, not two.** `HudHeard` kept the sounds for the HUD's reach, and the sound presenter took
each played frame's span from that copy. When the copy had forgotten the span (`CoveredAfter`), the presenter fell back
to the timeline's schedule. With `DemoHost.Sounds` whole, the copy was a second account of the same reads. It is gone:
`HudHeard` keeps events, messages, voice and precaches, and the presenter takes its span from `DemoHost.Sounds`
(`SceneSound.Span`). The coverage fallback went with it, because a list that forgets nothing always covers the span.
With no landed host, the schedule's sounds still play; that path goes when the schedule does. The two presenter tests
of the fallback were removed. The decapitation cases that ran on an uncovered span now run with no landed host, which
exercises the same schedule path. Taking each frame's span one tick short reddens the five host-sound tests.
*Measured*, `static-sounds` on f12 (the presenter's take, frame by frame, from the whole list): 23,772 sounds taken of
the 23,772 the host read, over 96,629 frames.

**Blast sounds come from the host's blasts, not the schedule.** `TFExplosionCallback` emits its sound itself
(`tf_fx_explosions.cpp:162-163`), from `CL_FireEvents` in the frame that fires the temp entity. The schedule held a
whole-demo list of those sounds, built once at load. Every deck path now takes them from its own host's
`Effects.Explosions` instead: the played frame (`FromHost`), a skip's reliable blasts (`Skip`), the pre-roll and the
checkpoint pass (`DealOnly`), and a seek's landing (`DealRebuiltLanding`). Each blast is picked with its own
`LocalTeam` (`ExplosionSounds.Picker`) and drawn from its place in the host's feed, as before. With no landed host,
no blast sounds: the client has read nothing.

*Wrong first, caught by the probe.* The first version took each frame's blasts by their stamp, `(after, tick]` over
`SceneExplosion.Tick`. The stamp is `DemoHost.FiredTick`, the tick the event's fire time falls in, and a frame on a
whole tick fires an event due inside the tick before it. The probe's first run: f12, 0 blast sounds taken of 2,629;
the POV pug, 199 of 3,483. The schedule had hidden this, because it played each sound in the frame of its stamp, one
frame before the frame that fires it. Each blast now also carries `FrameTick`, the playback tick of the frame that
fired it, and the span keys on that. So a blast's sound now starts a frame (one tick, about 15 ms by arithmetic at 66.7 ticks a second) later than the schedule
started it, in the frame TF2 starts it.

*Measured*, `blast-sounds` (the host walked frame by frame, each frame's span taken as the presenter takes it,
against the schedule's old list): f12, 2,629 sounds of 2,629 blasts, 0 differ, 2,629 fired by a frame after their
stamp's tick; the POV pug, 3,483 of 3,483, 0 differ, 3,284 fired a frame late. Held by
`RunFrame_ABlast_CarriesTheTickOfTheFrameThatFiredIt` (the host's own clock carried per frame; stamping the fire tick
instead reddens it) and `Between_ABlastStampedATickBeforeTheFrameThatFiredIt_SoundsInThatFrame` (spanning by the stamp
reddens it). Each deal path has a differential test against the schedule route it replaced, and each reddens alone
when its blasts are dropped. Mediguns, impacts and decapitations are still on the schedule.

**The blasts' precache is the server's list, not the demo's blasts.** The plan was to precache each weapon's sounds
as the host creates it, the way `CBaseCombatWeapon::Spawn` calls `Precache` on the client too
(`basecombatweapon_shared.cpp:170-178`, from `C_BaseEntity::PreDataUpdate`, `c_baseentity.cpp:2169-2174`). *Wrong,
read before building.* On the client `CBaseEntity::PrecacheScriptSound` only looks the script's index up
(`SoundEmitterSystem.cpp:1427-1433`); it loads no wave. The waves reach the client in the sound precache table, filled
by the SERVER's `PrecacheScriptSound` at level load: `CTFWeaponBase::Precache` adds `m_szExplosionSound`
(`tf_weaponbase.cpp:465-467`) and `CBaseCombatWeapon::Precache` every `GetShootSound` (`basecombatweapon_shared.cpp:302-309`),
the item's replacement for the weapon's team (`tf_weaponbase.cpp:4668-4688`). So the level load now precaches that
list, the route `DemoSounds.ModelWaves` already takes (finding 87): every weapon script's explosion sound and every
carried item's replacements (`ExplosionSounds.Scripts`, from the pre-read's carried items), each expanded as
`PrecacheScriptSound` expands it (`DemoSounds.Waves`). The whole-demo blast list in `AddEffectSounds` is gone. Every
team's replacement is listed, not only the weapon's: the blast picks by the local team (`tf_fx_explosions.cpp:142`),
and TF2 loads another team's replacement at first play, so this is above Valve in load timing only (`docs/ABOVE-VALVE.md`).

*Measured*, `blast-sounds` (the preload against every wave the host's blasts played): f12, 115 waves from 136 carried
items, against 10 the whole-demo list preloaded, 0 played waves missing; the POV pug, 123 from 170, against 16, 0
missing. Held by `Scripts_ACarriedItem_IsEveryTeamsReplacementWithEveryWeaponsExplosionSound` and
`Waves_AScriptAWaveAndAnUnknownName_AreTheScriptsWavesThenTheWave`, each reddened alone by its sabotage.

**A medigun's sounds are its own state machine, run on the host.** The schedule's `MedigunSounds.For` read the
timeline's heal intervals and started each heal loop in the data-change phase, at the packet that set the target.
*Read from published source*, three things it had wrong. The loop is created in `C_WeaponMedigun::ClientThink`
(`tf_weapon_medigun.cpp:2311-2327`), which runs from `SimulateEntities` (`cdll_client_int.cpp:2005`), so it starts in
the simulate phase of the frame, not the data change. `OnDataChanged` also flips a disrupt loop while the target
carries `TF_COND_HEALING_DEBUFF` (`:2207-2222`), one toggle per data change, which the schedule never made. And the
think stops every patch, with no detach, when the medic is dead or dormant (`:2286-2290`), and `UpdateOnRemove` and
the destructor do the same when the medigun goes (`:459-483`, `:232-256`), where the schedule only knew the heal
interval's end. `ClientMedigun` ports `OnDataChanged`, `ClientThink`, `StopHealSound`, the reset parity's
`WeaponReset` (`tf_weaponbase.cpp:3520-3523`) and the removal, one per medigun entity; the host runs its
`OnDataChanged` in the data-change queue and its think from the think list, and writes each act, with the playback
tick of the frame that made it, to `DemoHost.MedigunSounds`. Not ported: the local medic's "no target" buzz
(`:2232-2240`), which needs `CanAttack`. Held by `ClientMedigunConformanceTests` (eleven); sabotaging the disrupt
guard, the dead check and the think's phase each reddened its own test.

**The presenter plays those acts; the schedule holds no medigun.** Each act becomes its sound in the frame that did it
(`MedigunSounds.Between`, through `HostReads.Mediguns` on the played frame, the pre-roll's deals and a landing): the
script is `GetHealSound` / `GetDetachSound` by the item's `set_weapon_mode`, with the Healer and Target variants for the
Uber and the Kritzkrieg (`:1107-1162`), and those two sound from the local player when he is the patient (`:2053-2058`,
`:2316-2322`). A stop is its start's act, drawn at the start's tick, so it names the wave its start dealt: the
schedule's stop was the start's sound too, and the host's is the same thing carried rather than rebuilt. The detach is
now ended by the next heal's `StopHealSound( false, false, true )` as a stop of its own, so its deal is kept like the
loop's. *Wrong first:* the schedule kept a detach's deal unkept because "nothing stops it"; the engine's `SoundDestroy`
does, at the next heal.

**A landing plays the loops alive there** (D270, a seek is the playthrough). Before, a seek skipped every dynamic sound
in its ticks (B550), heal loops included, so a seek into a heal was silent until the medic switched targets, and a seek
past a heal's end left a loop started before it playing on. `MedigunSounds.Landing` reads the landed host's acts: after a
reload, every heal and disrupt loop alive at the landing starts; after a skip ahead, the loops begun in the skipped
ticks start and the playing ones that ended in them stop. A detach, one wave that ends by itself, is never restarted.
*Interpolated:* a restarted loop begins at its first sample, not where the playthrough's would be.

The waves load with the level: `CWeaponMedigun::Precache` names the heal, detach and disrupt scripts on the server
(`:347`, `:368-374`), so they join the blasts' list (`DemoSystems.ClientScripts`); the Vaccinator's loop and toggle are
not among them and load at first play, as in TF2.

*Measured*, `medigun-sounds` (the host's acts against the timeline's heal beams): f12, 2,795 acts (705 heal starts and
stops, 693 detaches, 692 detach stops); the beams begin 705 heals, each matched by a host heal start at offset 0 ticks,
0 starts no beam begins; 0 stops with no start, 0 acts with no script. The POV pug, 2,714 acts; 764 heals, all 764
matched at offset 0, 0 unmatched, 0 orphan stops, 0 unscripted; 234 acts have the recorder as the patient, which the
schedule always sounded as `HealingWorld` from the medigun and the host now sounds, for an Uber or a Kritzkrieg, as
`HealingTarget` from him.

**A decapitation sounds from the frame that built its corpse.** `C_TFRagdoll::OnDataChanged` emits
`TFPlayer.Decapitated` after `CreateTFRagdoll` when `IsDecapitation()` (`c_tf_player.cpp:1239-1245`), so the sound
belongs to the host frame whose `ProcessOnDataChangedEvents` builds the corpse. The host's corpse feed now stamps each
corpse with that frame's playback tick (`SceneRagdoll.BuiltTick`), and the presenter sounds it through
`HostReads.Corpses` (`DecapitationSounds.Between`) on the played frame, the pre-roll's deals and a landing, as it does
the blasts and the mediguns. That deleted the workaround the schedule needed (D295): the schedule held each
decapitation at its packet tick, so the presenter had to hold it back until the drawn list built the corpse, keep the
waiting ones across frames, hand them to a seek's landing and forget them on a skip or a new demo (`Kept`, `BuildOf`,
the waiting lists). None of that has an engine counterpart; the host's frame is the answer it approximated. The
script is precached with the level, as `CTFPlayer::Precache` does on the server (`tf_player.cpp:2950`): without it the
first decapitation's wave loaded late and its one retry could miss, which `ViewerSessionTests` caught.

*Changed, and why it is right:* a corpse built in the host's first frame — inside a demo's opening, which the viewer
plays as a skip from nothing (B550) — is now silent, where the schedule played it at its packet tick. TF2 builds no
ragdoll while skipping (`c_tf_player.cpp:1190-1193`); the host builds every one (D250, above Valve) but its sound stays
the engine's.

*Measured*, `decapitation-sounds` (the host's corpses against the timeline's): f12, 186 corpses each side, all built,
each at offset 0 ticks from its packet; the POV pug, 389, the same. Neither demo holds a decapitation (0 on either
side), so the sound itself is held by the synthetic tests (`DecapitationSoundsConformanceTests`,
`SoundPresenterDecapitationDealsTests`, `ViewerSessionTests.PlaySoundsOver_ADecapitation_*`), not by a real demo.

**The server's impact on an entity sounds from the frame that fired it.** `ImpactCallback` (`tf_fx_impacts.cpp:23-136`)
reads the struck entity as the dispatch fires: it returns when there is none (`:32`), refuses when the damage bits equal
its team or a disguised player's disguise team (`:35-49`), and only then plays the ricochet and `PlayImpactSound`. The
timeline built every such landing for the whole demo at load, gating each with the player list or the track at its
tick, and the schedule played them (`DecalEffects.Landings`). The host now stamps each `"Impact"` on an entity with what
the callback reads, as it fires (`SceneEffectDispatch.Struck`, `StruckEntity.Of` over the host's client entity), and
the decal step sounds it beside the model decal it already placed from the same dispatch, as the server's impact on
the world already was. The landings, `AddEffectSounds`' schedule rebuild and the precache list of scheduled sounds are
deleted (D295); `Bounce.Shrapnel` is precached with the level as the server's `ClientPrecache` does (`client.cpp:412`),
the surfaces' impact sounds already were (`PrecachePhysicsSounds`, `physics.cpp:385`). The schedule now holds only what
the demo carries.

**And a wrong turn the frame-by-frame test caught: every host-made impact landed one frame too late to be met.** Each
impact the host makes carries the tick it fired on (`DemoHost.FiredTick`), which for an event due inside the tick
before is the previous tick, while it enters the host's log only in the frame that fired it. The decal step looks at
`(last frame's tick, this frame's tick]`, so a frame on a whole tick never saw it: the impact was not in the log at the
earlier frame and outside the window at the later one. The unit tests stepped a host that had already played the whole
demo, so they could not see it. A test stepping the decals beside a playing host, one frame per playback tick as
`FramePresenter` does, heard nothing; so did the model decals from the same window, the client's own bullets and the
server's world impacts. Every host-made impact now also carries the frame that fired it (`FrameTick`, `LandsAt`), and
the step's windows key on it, as the presenter's blasts already did. The world's decal mesh was unaffected: it places
everything at or before the frame's tick. The seek replay still keys on the fire tick; it goes with the replay (D295).

*Measured*, `impact-gate` (the host's stamped impacts against the timeline's gate): f12, 123 impacts on entities each
side, 123 sound on each, 0 with no entity, 0 gates differ; the POV pug, 155, the same. The frame minus the fire tick:
f12, 1 for all 123; pug, 0 for 8 and 1 for 147. `tracers` on f12: 11,453 host shot impacts, every one landing a tick
after its fire tick. Neither demo's impacts hit a refusal, so the refusing branches are held by the synthetic tests
(`ServerImpactsConformanceTests.Impacts_AHost*`, `EffectDispatchFeedConformanceTests`, `DecalEffectsTests.StepOver_*`).
Not verified by listening.

**The schedule is gone: every path hears the host.** With the client-made sounds moved to the frames that make them,
`SoundSchedule` held only the demo's `svc_Sounds`, which the host already reads and never forgets (`DemoHost.Sounds`,
copied whole by a checkpoint). So the played frame, a skip, a pre-roll's silent deals and a rebuilt landing now all
take the sounds one builder hands them (`SoundPresenter.Heard`, D293): the host's span after the last tick taken, merged
with what the host's own frames made. The schedule's other job, telling a played move from a skip (B550), moved into
the presenter as `IsSkip` and `CatchUpTicks`; the schedule's cursor always equalled the presenter's last tick, so this
is the same rule with one less copy. Whether a demo is open (B907) is `DemoOpen`, set by `DemoSystems.Open`.

*Changed, and why it is right:* a frame the host did not draw hears no server sound, where the schedule played
the timeline's. The client hears a sound only from the packet that carries it (`CL_ParseSounds`, run as the host reads
the packet), so a sound with no read behind it is one the engine never plays; the blasts, heal loops and decapitations
moved earlier in this branch already followed that rule. A pre-roll with no host likewise deals no server sound. No
server sound ever drew a wave from the deck (`WaveDraw` is set only on client-made sounds, `ExplosionSounds.For`), so
the skip's deal of scheduled sounds was dead and went with it.

*Tested by* the checkpoint and seek deck tests, rewritten to put the deck's blasts in the synthetic demo itself
(`GestureSnapshot.Blasts`, `CTETFExplosion` temp entities) rather than in a hand-built list, so the pass, the seek and
the playthrough oracle all hear them through a host. Not verified by listening.

**Moving the blasts to the host had silenced the checkpoint pass, and the old tests hid it.** The pass runs its own
pipeline on its own thread, and its moments are bound with no `DemoPlayback`, so it never has a landed host: since the
commit that moved the blasts onto the host, every checkpoint's deck had dealt no blast, no heal loop and no decapitation.
The checkpoint tests stayed green because they fed the blasts through the schedule, which the pass still read. Rewriting
those tests to put the blasts in the demo (above) is what turned five of them red. *Fixed* by giving the pass what the
window's walk read (`DemoPlayback.WalkedThrough`, `Posing.Heard`): the walk already plays the demo one tick a frame on its
own thread and keeps immutable copies of its host (D284), so the pass reads the first copy at or past its tick, or the
copy taken at `dem_stop`, waiting on the walk when it is behind. No third playthrough, and no read of a list the walk is
still appending to (`ChunkedList` is not thread-safe). *Measured* (arithmetic): a copy can hold sounds past the pass's
tick, so the span is cut at the tick asked (`HostReads.HeardThrough`).

**A frame whose host stands a tick short lost that tick's sounds for good.** Measured on the synthetic demo with a
walked playback, playing 2.5 ticks a frame: every fourth frame drew at transport tick 460 with the host at 459 (the float
frame time, B954), so `LandedHost(460)`, which asks for equality, answered null, the frame heard nothing, and the
presenter's last tick moved to 460, past a span nobody had heard. Voice had the same defect worse: the null frame marked
the span uncovered, so the next frame replayed a whole landing. `CL_DispatchSounds` hands on what was read since the
frame before, not what is stamped with the frame's tick, so the presenter now keeps the tick it heard *through*
(`_heardTo`, the host's own `PlaybackTick`) apart from the tick it played, and reads the host that drew the frame
(`TimelineMoments.DrawnHost`) rather than one standing exactly on it. Voice steps by the same tick. *Tested by*
`SoundPresenterHeardCursorTests` (sabotaged: a cursor that ignores the host's tick drops the second sound); the voice
wiring has no test of its own yet. Not verified by listening.

**The seek's decal replay goes: decals ride the checkpoint** (D270, D295). A seek used to rebuild model decals by a
second walk of its own (`DecalWalk`, `ReplayStart`, `StepReplay`): it chose a start a "warm-up" before the oldest decal a
player could still wear, posed every tick from there silently, and asked the device for each model's batches. That
replay was a reconstruction of a state the engine simply carries. TF2 holds its decals as state and plays through them;
nothing in `CDemoPlayer::SkipToTick` rebuilds them. A seek to T here now draws what playing to T drew, the same way the
deck does. The checkpoint pass steps the decals every tick, as a played frame steps them (`DecalEffects.Advance`, with
no device). Each checkpoint keeps the whole decal state (`SaveDecals`):
- the model pool, static props included, oldest first;
- the world walk's slots, per-face lists, dynamic list and cursors;
- the holders;
- the model-decal tick.

A seek restores the checkpoint's state at `first - 1` and pre-rolls from there. An approximate seek, or one from the
demo's first tick, starts empty. Adopting a crossed checkpoint restores its decals too.

**Why the whole pool and not each entity's own decals.** `CStudioRender::AddDecal` retires the oldest decal *of any
model* once the total passes one and a half times `r_maxmodeldecal`. That count includes the static props. A save that
kept each entity's decals but lost their order, or kept no static-prop decals, would retire a different decal on the
next shot than the playthrough does. *Tested by* `ModelDecalsConformanceTests.Restore_ASavedPool_RetiresTheSameDecalAsTheOriginal`.

**The pass's decals had no bullets.** The pass's bullet scene read the shots through its moments, which run no host. So
every checkpoint's landings, and every whiz the pass heard, came from an empty list. This is the same defect the blasts
had above. *Fixed*: the pass's decal frame, and now its whiz frame (`BurstFrame.Shots`), take the shots, doors and
dispatches of the walk's host copy at the tick (`DemoPlayback.WalkedThrough`).

**Placing a decal no longer asks the device.** The decal step read each model's batches back from `Device3D`. Those
batches existed only once the window had uploaded that model, so the result depended on the device's history. The pass
has no device at all. `IPosedEntities.PackedBatches` now answers from the packed set itself: frame 0's batches, rebased by
the lowest first vertex across the model's frames, as `Device3D.UploadModels` rebases them. `IDecalUpload.ModelBatches`
is deleted.

With the replay gone, every `silent`/`replaying` flag it alone set true went with it: `DecalFrame.Silent`,
`ClientSoundFrame.Silent`, `BurstFrame.Silent`, `EconDecisionGate`'s `replaying`, and `CritPowerSounds`' `silent`. Each was
false on every other path, so this changes no behaviour (D180).

*Not established:*
- `BulletStrikes`' struck-player memory is not checkpointed.
- A change of `r_decals` mid-demo keeps only the slots that fit.
- The eight-tick reach of a model-decal step over a long frame is not read against the engine.
- During a spread-out pre-roll, the window draws a pool reset to the checkpoint until the landing.

*Tested by*:
- `DecalEffectsTests.StepOver_WithoutADevice_HearsAndPlacesWhatAPlayedFrameDoes`
- `DecalEffectsTests.RestoreDecals_APlaythroughsSave_StepsOnAsThePlaythroughDoes`
- `DecalReplayTests.Restore_*`
- `PackedModelUploadTests.PackedBatches_*`
- `CheckpointPassTests.Pass_EveryCheckpointsDecals_AreSavedAfterItsTicksLandings`

Not verified by looking.

**The HUD's state is read from the host alone** (D283, D295). `HudStates.For` took the timeline and a tick and asked it for
the players, the clocks, the recorder, the roster, the level, the ConVars, the pause and the touched point, using the
host only where one had landed on the tick. It now takes the host that drew the frame (`TimelineMoments.DrawnHost`, else
the one landed on the tick) and nothing else. With no host there is no state, as before a demo is open.

The host gained the four things the HUD asked the timeline for, each set where `CClientState::ProcessServerInfo`
(engine.dll `0x1801f9720`) sets the engine's:
- `LocalPlayer`: the player slot plus one (`engine->GetLocalPlayer()`).
- `IsHltv`: `is_hltv` (`engine->IsHLTV()`).
- `LevelName`: the map as written (`engine->GetLevelName()` answers `maps/NAME.bsp`).
- `Roster`: the `userinfo` table by slot as read so far (`engine->GetPlayerInfo`).

Three readings changed with the source:
- **Names and account IDs are the slot's holder now.** The timeline's roster kept every player by user ID, so a slot
  two players held in turn answered with the later one for the whole demo; that interpolation is gone.
- **SourceTV is `IsHLTV`.** The camera's observer mode and target replace the recorded ones when the host is SourceTV's
  (`C_BasePlayer::GetObserverMode`, c_baseplayer.cpp:645). The old test was "no recorded view", which also caught a
  point-of-view demo missing its view packets.
- **The seek clock is `host_tickcount`.** Panels tell a seek by a clock that only a seek sets back (B880 review 15). The
  timeline's was its client tick with server pauses taken out. The host's client tick is the engine's, and a `net_Tick`
  slam sets it to the server's (measured on the slam fixture: 1020 at tick 19, 995 at tick 20). So the seek clock is now
  the host tick count, which runs on through a slam.

**Dropped with it, wrongly, and restored** (see "The server's ConVars are the host's" below): the per-event server ConVars
(`HudConVars.FindAt`, B843). The reasoning was that the host hands the HUD each event in the frame that reads it, so the
values at the event are the values now. That is false for a seek's replay and for a frame of several ticks.

**The ledger-equals-state test is deleted.** `HudStates.Step` still reads the timeline for the seek's item-walk ledger,
which is the next piece to come out. It can no longer equal a state read from the host: the timeline's curtime is
counted from the demo's first tick, the host's from the server's.

*Found while testing:* a synthetic demo with no full snapshot never reaches signon state 6. Its host then reads every
packet in its first frame (`DemoPacketReader` waits only once fully connected). So a host cannot be stood mid-demo on
one; the tests that need a tick use fixtures that carry entities.

*Not established:*
- The HUD event feed still resolves each event against the timeline (`HudEventFeed.Resolve`), and the HUD pre-roll and
  ledger still hear the timeline's lists. Those are next.
- A frame drawn before any host has landed (the first frames of a seek) now shows no HUD state where it showed the
  timeline's. Not looked at.

*Tested by*:
- `HudStatesTests`: no host, the level's file base, the key binding, the pause, the ConVars, and the `At_*` window
  tests, now on hosts.
- `ClientFrameTimeTests.For_AcrossASlam_*` and `For_AroundAServerPause_*`. Sabotaged: a seek clock on the client tick
  reddens `For_AcrossASlam_TheHudsSeekClockRunsOnWhereCurtimeStepsBack`.
- `FramePresenterHudTests`, with the window handing a host walked to each tick.
- The corpus HUD tests (`CorpusFreezePanelTests`, `CorpusSpectatorItemPanelTests`, `SpectatorGuiCorpusTests`,
  `VoiceStatusCorpusTests`) on `HostTicks` walks.

Not verified by looking.

### A cap pulse is stamped on the server's clock

The move above left one clock behind. The host stamped each packet's cap pulse (`SetCappingTeam`) and escort events with
the demo tick the packet was read at, because the timeline's `HudState.CurTime` counted demo ticks. The HUD's curtime is
now the host's, which counts the server's ticks. So on a real demo every stamp landed about a server's tick count in the
past, and a pulse ended before it was drawn.

The engine's stamp is `gpGlobals->curtime` during the packet's entity read. `CClientState::ProcessTick` (`0x1801fb8c0`)
sets that to the packet's `net_Tick` before the entities unpack (read from the decompile, as recorded in the memory entry
`a-latch-prunes-on-the-packet-clock`). The host already keeps that value as `LastTimeStamp`. The stamps now use it.

*Measured* on a synthetic capping demo at demo tick 100 with `net_Tick` 1100: before the fix the pulse started at 1.50 s
(tick 100). After it, 16.50 s (tick 1100), within a tick of the HUD's curtime.

*Tested by*: `HudStatesTests.For_ACapStartedInAPacket_StampsThePulseOnTheServersClock`, which failed on the old stamp.

Not verified by looking.

### A game event carries the world it was read in

The same clock break reached the game events. The feed resolved each event against the timeline: its curtime was the
demo tick times the interval, its players and rules the timeline's at that tick. A death notice's creation time and the
crosshair's hide time are compared with the HUD's curtime, which is now the host's server clock. So a notice expired the
frame it was made.

`ProcessGameEvent` (`0x1801f9510`) fires each event inside the packet's read. Its listeners read `gpGlobals->curtime`
(the packet's `net_Tick`), `UTIL_PlayerByIndex` (the client's entities as they stand) and the game rules as they stand.
The host now stamps each event it reads with those (`SceneGameEvent.World`, an `EventWorld`), shared by the events of one
read until a frame, a `net_Tick`, a snapshot or `svc_ServerInfo` changes something in it. `HudEventFeed.Resolve` takes
the stamp.

*Removed:* `HudGameEvent.Client`. Production set it and nothing read it (D180).

*Measured*: a `player_death` read at demo tick 100 after `net_Tick` 1100 resolves at 16.50 s. With the stamp ignored, it
resolves at 1.50 s.

*Not established:*
- A seek's HUD pre-roll still hears the timeline's events, which carry no stamp, so their curtime is still the demo's.
  A played frame whose window reaches past what the host kept does the same. Both go with the pre-roll's move onto the
  host, which is next.
- The players at an event are the host's interpolated entities as they stood at the read. Whether the engine's
  `UTIL_PlayerByIndex` answers an origin from before or after that frame's interpolation was not read; the HUD's listeners
  read team, name and class from it, not position.

*Tested by*: `HudEventFeedTests.Resolve_AnEventAHostRead_IsAtThePacketsServerTime`. Sabotaged by ignoring the stamp; it
reddened at 1.50 s against 16.50 s.

Not verified by looking.

### A seek's HUD pre-roll is frames of the one walk

A seek's HUD hears a reach of ticks before the target, a frame a tick (D275). It used to hear them in a loop of its own,
ahead of the scene's pre-roll, reading the timeline. Once the HUD's state came from the host alone, that loop found no host
on those ticks: the seek holds the host until the scene's window (D292), so every HUD tick before the window read a default
state. *Measured* on the checkpoint pass's demo, seeking to 1000: 667 of the 800 HUD ticks had no host standing on them.

The pre-roll is now one walk. The seek restores the newest checkpoint before the HUD's first tick, not only a pre-roll
before the target. The host's hold ends at the HUD's first tick, so the jump lands there and each light tick after it is
a frame the host plays. The HUD hears each light tick right after the host stands on it, on what that host read. The HUD
loop, `HudTicksPerFrame` and the HUD's own spread are gone; the HUD's ticks spread with the walk's, `RewindTicksPerFrame` a
frame.

*Costs it adds:* a seek walks from a checkpoint before the HUD's reach, up to the reach plus a checkpoint spacing of light
ticks, where before it walked a spacing plus a pre-roll. Not measured.

*Not established:*
- A light tick the host plays keeps no checkpoint. The background pass's light step poses the timeline, so a checkpoint
  kept from a host-played tick would differ from the pass's. Which one the playthrough's state is was not settled here.
- The overlay's own pre-roll (`HudPreRollBefore`, a reset with no seek) still runs HUD ticks with no walk, so it still reads
  no host. That moves next.

*Tested by*: `CheckpointPassTests.Seek_WithAHud_HearsEachTickOfItsReachOnTheHostStandingOnIt` (red at 667 hostless ticks
before the hold moved). `FramePresenterHudTests.ShowMoment_ASeekInAHostFrame_*` moved its targets past the reach.

Not verified by looking.

### An overlay's reset is a seek to its own tick

The overlay resets its HUD when nothing led there: the first frame of a demo opened part way, or a HUD attached after a
seek already landed. That reset used to run its own loop of HUD ticks over the reach, the last place a HUD tick was heard
with no host on it. It is now a seek to the tick it resets at, run to landing in the same call (`BeginRebuild` then
`FinishSkip`). Every tick of its reach is a frame of the one walk, heard on the host standing on it, by the same code as a
seek's. The reset's hostless loop and the `_overlayPreRoll` flag are gone; a retry after a failed reset keeps its
old meaning (the second failure marks the HUD approximate).

*Costs it adds:* the reset now re-poses the scene and runs `LandRebuild`, so its side effects (deck adoption among them)
also apply to a reset that no seek led to. The Presentation suite went from about 5 to about 8 minutes; that time was not
split between this and the seek's longer walk. Not measured.

*Tested by*: `CheckpointPassTests.BuildOverlay_AResetNoSeekLedTo_HearsEachTickOfItsReachOnTheHostStandingOnIt`, reddened by
restoring the old hostless loop and green after. `FramePresenterHudTests.BuildOverlay_TheFirstFrameOfADemoOpenedPartWay_*`
now opens past the kill's window: on a window tick the flags come from that tick's own rendered frame, which the test's stub
contradicts.

Not verified by looking.

### The HUD hears only what a host read

The HUD feed fell back to the timeline's record of events and chat whenever no host stood on the tick, or the host's kept
items did not reach back far enough. *Measured* by replacing the fallback with "nothing heard": 14 Presentation tests went
red, and every one ran a presenter with no host behind it (a stub source, or a `TimelineMoments` with no playback). *Read*:
production has no such case. `DecodedDemo` reads the pre-read before the timeline, and `ViewerPresenter` builds the
playback from both, so any demo with a timeline has a host. The fallback served test harnesses only, so it is gone (D180).

Three things followed.

- **No host means nothing read.** `HudEventFeed.Advance` takes the host, not its lists. With none it hears nothing.
- **A host a tick short hears that tick the next frame** (B954). The frame's host can stand one tick behind the tick
  drawn. `ProcessGameEvent` (`0x1801f9510`) hands an item to the HUD as it is read. The feed therefore hears through
  `min(tick, host.PlaybackTick)`, and the item arrives the frame the host reads it. The overlay's frame takes the host it
  drew, else the one landed (`FramePresenter.HeardHost`, the same choice `ViewerPresenter.Frame` makes for the HUD's
  view). A seek's pre-roll tick takes the host landed on it.
- **The flags an event finds are the host's stamp alone.** The host stamps each event with the flags of the render before
  its read (`cdll_client_int.cpp:2151`). Each HUD tick of a seek, a rewind or a reset is a host frame running
  `OnRenderStart`. `TimelineMoments.VisionPlayedBefore` replayed those flags off the timeline for hostless events
  (`LocalVisionHistory.PlayedBefore`); it had no other reader and is deleted with them (D295). The frame-before fallback in
  `ResolveFrame` (`VisionHeld`) went with it.

*A wrong turn on the way.* The first host-backed run of the end-to-end seek test heard the event with flags 0 where the
playthrough had Halloween. That looked like light ticks never computing the flags. They do: `RunFrame` computes them every
host frame. The test's host had no install (`ClientEntityList.Install`), so it computed no flags at all. The probes'
`HostTicks` had the same gap and now passes the install, as production's list does.

*Tested by*: `HudEventFeedTests.Advance_AHostATickShortOfTheFrame_HearsItsItemTheFrameItReadsIt` and
`Advance_WithNoHost_HearsNothing`. `FramePresenterHudTests.ShowMoment_ASeekOverTwoPacketsATick_HearsItsEventAsThePlaythroughDid`
now runs on a host, for a seek from the first tick and a rewind. Sabotage: the stamp zeroed reddened both seek cases, and
`max` for `min` reddened the tick-short test. The three stub-source tests of the deleted policy are gone.
`docs/ABOVE-VALVE.md`'s D270 row names the host test.

*Not established:*
- The host keeps its items for the default settings' HUD reach (`DemoHost.DefaultHudReach`). No window the feed asks for
  reaches past it, but a longer `hud_deathnotice_time` is not wired to the host.
- `MomentPresenter.VisionHeld` now has no production reader outside its own class.
- `Resolve` still builds a world from the timeline for an event no host read, which only tests make.
- The two HUD probes moved onto the host have not been run against a demo.

Not verified by looking.

### The presenter keeps no frame-before flags (2026-12-20)

`MomentPresenter.VisionHeld` was the flags of the frame before the last drawn one, kept by a guard that decided when a
build was a "new frame" (a reprojection, a second batch of one host frame, two host frames jumping to one tick). It
existed so a game event could find the render before its read (`cdll_client_int.cpp:2151`). The host now stamps that on
each event as it reads it (`SceneGameEvent.Vision`), so nothing in production read `VisionHeld`. It is deleted (D180,
D295), with the guard and its three fields. Four tests asserted only the guard and are deleted too; the new-recording
test keeps its `VisionDrawn` half, and the SourceTV `tf_spectate_pyrovision` test reads `VisionDrawn`, which is the
same value on every frame of that test. Presentation 2766/2766, the four removed cases accounted for.

### An event's world is the host's or nothing (2026-12-20)

`HudEventFeed.Resolve` still built a world from the timeline (`PlayersAt`, `RulesAt`, the demo tick times the interval)
for an event that carried none. Since the feed hears only what a host read, only hand-made test events reached that
branch, and it answered with the timeline's clock, which is the wrong one (`curtime` is the packet's `net_Tick`, a thousand
ticks off the demo's on the specimen in `Resolve_AnEventAHostRead_IsAtThePacketsServerTime`). The three resolve methods
are now one, `ResolveFrame(events, mapName)`, which takes the world and flags the host stamped and refuses an event with no
world (D180, D295). Sabotage: a made-up world in place of the refusal reddened exactly the no-host control (1 of 24).
Presentation 2766/2766.

### The host keeps the HUD's items for the watcher's reach (2026-12-20)

`DemoHost.RunFrame` pruned `HudHeard` at the DEFAULT settings' HUD reach (12 s), a stand-in from when a longer window
fell back to the timeline. With the timeline no longer read, a longer `hud_deathnotice_time` would have asked for items
the host had already dropped. The host now holds `HudReach`, which the feed hands it each `Advance` (the feed's own
`Settings`, the one conversion `WindowReach.HudTicks` of D220). Tests: `RunFrame_AWatchersLongerHudReach_KeepsWhatItSpans`
(100 s notices keep a packet 75 s back; the default does not) and `Advance_OnAHost_HandsItTheFeedsSettings`; each
reddened alone under its own sabotage. Presentation 2767/2767, Core 6637 + 40 skipped.

*Not established:* the setting reaches the host one frame late (the prune runs before the feed's `Advance` in a frame),
so a setting raised mid-play keeps nothing already pruned.

### Plan: the HUD's unbounded state rides the checkpoint (2026-12-20)

A seek's reset frame rebuilds four pieces of HUD state that no finite reach bounds, each by a replay over the whole demo
from the timeline (`VguiHud`'s reset block, B876 fix 10 and review 10):

| state | replay today | timeline read |
|---|---|---|
| spectator GUI item walk | `ItemWalkBefore` → `ReplayItemWalk` | `HudStates.At` per tick, `HudStepsBefore` ledger |
| spectator tip walk | `HudStepsBefore` → `TfSpectatorGui.ReplayTips` | the ledger, `HudStates.Step` per tick |
| duck level-up banner stream | `DuckLevelUpsBefore` → `TfStreakNotice.ReplayDuckLevelUps` | `demo.GameEvents` |
| voice speaker list | `VoiceBefore` → `TfHudVoiceStatus.Replay` | `SpeakingAt` over the demo |

The ledger (`BeginLedger`, `HudStepsBefore`, `HudStates.Step`) exists only to feed the first two. Under D283 these are
timeline readers, and D295 deletes a timeline workaround rather than moving it onto the host. D270's one mechanism for
state with no bound is the checkpoint: keep the state at each checkpoint tick of the one-frame-a-tick pass, restore it,
and step on from there, as decals do (`SceneCheckpoints.DecalsAt`, "The seek's decal replay goes").

So the plan: one HUD carry (the four states, stepped headless from each tick's host state, no paint) kept by the pass
beside the decals and restored by a seek. The reset frame then restores rather than replays, and the ledger, the four
`*Before` hooks and `HudStates.Step` go.

*Open before building it:* a seek restores the checkpoint before the HUD's reach, but the host is held until the HUD's
first tick (`HoldHost`, D292), so no host stands on the ticks between. The carry must be stepped on each of them, by a
host that walks them or by restoring the carry from a checkpoint no earlier than the HUD's first tick. Neither has been
read through yet.

### The duck banners and the tips ride the host, not the checkpoint pass (2026-12-20)

The plan above was wrong about who steps the state. The pass was built first: it stepped the carry from
`DemoPlayback.WalkedThrough(tick)`, and its component test counted 0 banners. Two reasons, both structural. `WalkedThrough`
answers the first SNAPSHOT at or past a tick, so the pass never sees a host per tick; and a host that read `dem_stop`
states playback tick 0, so "events up to the host's tick" was empty at the end of a file. A pass that has no host per
tick cannot step per-tick state.

The host does have one. In the engine this state lives in the client, as the entities do, so it now belongs to the host
that plays it: `DemoHost.Hud` (`IHostHud`) is called after every frame that ran a tick, and `DemoHost.Checkpoint` copies
it with everything else. A host landed on a tick then holds what playing to that tick left, with no restore step, and the
HUD's reset frame reads it from the host standing there (`FramePresenter.CarryBefore`). The HUD's reach, the checkpoint
pass and `SceneCheckpoints` are unchanged.

`HudCarry` keeps two things so far:

- how many `duck_xp_level_up` events make a banner, which is where the streak notice's random stream stands;
- every update that changed the spectator tip, once for each value of `cl_use_tournament_specgui` (`TfTipClock`, the one
  rule the drawn GUI uses too).

Nothing in it depends on the watcher's settings; the reset frame applies them. The replays over `demo.GameEvents` and over
the tip's half of the ledger are gone. The item walk and the voice list went next (below).

Two of the test demos had been wrong in a way worth knowing: a host reads a whole file in its first frame until a
`dem_synctick` AND a full entity snapshot have been read, so a synthetic demo of messages alone never stands on a tick.

*Not established:* the tips' text drawn after a seek on a real point-of-view demo; the tests read the carry, the replay
and the duck banner drawn through the presenter.

### The "is carrying" walk rides the host too, one for each player (2026-12-20)

`CTFSpectatorGUI::UpdateItemPanel` (tf_spectatorgui.cpp:928, *read*) steps through the watched player's items every eight
seconds and hides the panel for him once it has come round. Its state is five fields and depends on whom the camera
watches, which on SourceTV is the watcher's choice and can change between two seeks. So the host cannot carry "the" walk.

`HudCarry` carries one walk for each player seen, one for nobody (a roaming camera, or `cl_spec_carrieditems 0`), and one
for whomever the camera follows unasked. The reset frame picks one (`HudCarry.ItemWalk`). The rule is one type,
`TfItemWalk`, which the drawn GUI steps as well (D293). `ItemWalkBefore`, `ReplayItemPanel`, the ledger and
`HudStates.Step` over the timeline are deleted. The voice speaker list went last (below).

**The first version was too slow, and the walks were not why.** *Measured* with `walk-time` (Release, under the lock) on
`demostf-cp_process_f12-2026-08-08-2207`, 96,629 frames:

| version | carry, whole demo | a tick |
|---|---|---|
| the HUD's whole state built each tick | 28.13 s | 291.2 µs |
| players built only when a walk reads one | 25.54 s | 264.3 µs |
| the same, the local player's own walk skipped | 1.35 s | 13.9 µs |

Building the players (`DemoHost.PlayersInto`) was all of the cost. The second row changed almost nothing because a walk that
finds no player never sets its next time, so it is due on every tick: SourceTV's own client is such a player always, since
the panel never shows the local player (`pPlayer != pLocalPlayer`, :944).

*Differential:* a carry that built the players every tick ran beside the light one, and every walk was compared after every
frame: 0 differences on that demo (1,295,279 of the readings with an item in the panel), on
`20130518_0313_cp_granary_blu_blu` (1,324,200) and on `hudref-cp_process_f12-2026-10-17-pov`, whose panel never showed an
item, so it proves little. The comparison was temporary and is not in the tree.

*Not established:* the panel after a seek on a real demo has not been looked at; the tests read it through the presenter on
a synthetic one. Walks stepped before the install opened hold no item, since the item schema was not there to read.

### Who has been speaking rides the host (2026-12-20)

`CHudVoiceStatus::OnThink` (hud_voicestatus.cpp:206, *read*) appends a speaker at the tail and removes it once it has faded
out, so the rows are in order of joining and a player who talks without a pause holds his place for as long as he talks. No
reach bounds that. Until now the whole demo's speakers were laid out off the frame from the timeline's packets
(`VoicePresenter.LaySpeakers`) and laid out again on every `cl_voice_filter` change.

`HudCarry.Voices` (`VoiceSpeakerWalk`) runs the same passes, one a tick, over what the host reads, and keeps each spurt's
start and end. The reset frame steps the list over them. A spurt that ended before what the host holds is dropped once
nobody spoke at that point. The setting and the filter are applied at the read, so a changed filter costs nothing and
`voice_enable 0` now gives no rows on the reset frame, where the plan had given some. `LaySpeakers`, `Plan`, the pool task
and the `voice-memory` probe are deleted, and with them the last of the four replays that read the timeline.

*Differential, before the plan was deleted:* the walk and the plan gave the same spans, start and end, on both demos of five
that carry voice: 29 of 29 on `20130518_0313_cp_granary_blu_blu` (557 packets) and 16 of 16 on `z1800` (806). At most four
spans were held at once. *Measured* with `walk-time`: the whole carry is 19.2 µs a tick on
`demostf-cp_process_f12-2026-08-08-2207` (13.9 before, no voice in it) and 10.7 on the granary.

*Limits:* the walk hears everyone, so with more than five speaking at once a speaker the filter keeps can have found no
channel in it that a filtered playthrough would give; and whether the demo plays on the 2011 client is decided from the
inits read so far, where the played path still asks the timeline for all of them. *Not looked at:* the rows after a seek on
a real demo.

### The server's ConVars are the host's (2026-12-20)

`CBaseClientState::ProcessSetConVar` sets each replicated value as its message is read, and every client reader takes the
value in force. The free camera's speeds (`FullNoClipMove`, gamemovement.cpp:2260), the field of view's 1.85:1 stop
(view.cpp:1077), the voice icons, the ropes' Christmas (`TF_IsHolidayActive`, tf_gamerules.cpp:1030) and the console's `wait`
(`sv_allow_wait_command`) now read `DemoHost.ConVars`, and the ropes' rules, shakes and impulses the same host. They looked up
`DemoTimeline.ServerConVarsAt` by tick before. `ChristmasActiveAt`, `FixedWeaponSpreadAt`, `HudStates.ServerConVars` and
`ServerLookupAt` are deleted from the timeline's side.

**A regression this found.** B843 made an event hear the server's ConVars of its own tick. When the HUD's state moved to the
host that lookup was no longer supplied, and `VguiHudTickConVarsTests` stayed green because it hands the HUD its own. A
replay after a seek therefore heard every past event with the values of now. `HudHeard` keeps each set with its read tick
and never forgets one (a server sends a handful), and `HudStates.For` supplies it. `HudCarryTests` asks a real host, played
to and sought to, so the wiring is what is tested.

*Limits:* the viewer runs a frame's console before the host reads any of that frame's ticks, where `_Host_RunFrame` runs
`Cbuf_Execute` before each. A frame of several ticks, one of which changes `sv_allow_wait_command`, takes the change at the
next frame. The checkpoint pass's camera (`DemoCamera`) still asks the timeline; it goes with the pass.

### An effect on a player steps along what the frames drew (2026-12-20)

`CParticleProperty::UpdateControlPoint` (particle_property.cpp:560-640, *read*) takes a followed point from the entity as it
stands, one frame at a time, and keeps no history. A landing here builds its effects afresh and steps each from up to two
seconds back, so it needs where the point stood on each of those ticks. The timeline was asked. The seek's own window draws
exactly those ticks on its way, so `DrawnPlayerHistory` keeps what each frame drew, 134 ticks of it, and the heal beams, the
overheal pluses, the crit glows and the overhead icons read that. A paused frame draws players at their last received place
(B399), so it takes no played tick's place; a paused seek's window plays its target, which is therefore held.

*Not looked at* on a real demo.

### The overheal pluses are the player's own effect, made by his events (2026-12-20)

`m_pOverHealedEffect` is a member of `C_TFPlayer`, and `UpdateOverhealEffect` (c_tf_player.cpp:10056-10115, *read*) runs only
when something calls it: the overhealed condition added or removed, a cloak or a disguise added or removed
(`UpdateSpyStateChange`), or a changed disguise (`OnDisguiseChanged`). Each call stops the effect there is, and makes another
if one shows. The viewer worked the answer out of the timeline each frame instead, as "is he overhealed at this tick, and
since when", so a cloaking friend's pluses never restarted. `OverhealEffects` is now held by the host's player beside his
overhead icons, stepped by `CTFPlayerShared::OnDataChanged`'s diff of the conditions, and copied with the host.
`DemoHost.OverhealsInto` hands the running and the fading ones to the bursts. A player not drawn or not posed offers his
undrawn, and his dormancy stops the emission until he wakes (`OwnerSetDormantTo`, particle_property.cpp:465-475).

**Three wrong readings this corrects.** `m_Shared.OnDataChanged()` was taken for the update branch's. That branch closes
earlier, so a player created already overhealed, or with a moved stun parity, has his hooks run at his creation. The `if
( !IsHLTV() )` round it was taken for a test of the demo; it is false for SourceTV's own player alone, which also freed the IT
icon (finding 112). And the team test was "is he an enemy", where the engine asks `!InSameTeam( GetLocalTFPlayer() )`:
SourceTV's player is a spectator, on neither team, so there a cloaked player's pluses are hidden and a disguised spy's are
his disguise's colour.

*Not built:* the restart at the moment a cloak becomes complete (`IsEnteringOrExitingFullyInvisible`, `:6083`), as the host
keeps no `m_flInvisibility`. It changes one more restart of a cloaked friend's pluses. *Not looked at* on a real demo.

### The crit glow and its hum are the player's own too (2026-12-21)

`m_pCritBoostEffect` and `m_pCritBoostSoundLoop` are members of `CTFPlayerShared`, updated by the same condition diff and by
the think a packet runs before its data lands (`OnPreDataChanged`, tf_player_shared.cpp:1413-1430, *read*). The rules were
already right (B903, B906); the place was not. A class beside the scene walked the timeline's ticks to keep every player's
state, and a seek replayed a window of them. `CritBoostGlow` is now a field of the host's player, stepped as each packet
lands, copied with a checkpoint, and gone with him. What outlives a player is the host's `CritBoostFeed`: a glow whose weapon
was deleted and then stopped, still fading, and the list of demo charge crits the sound side emits from. The replay, its
seek window and `TickRuns` are deleted. The install's two answers about a weapon (its type and its attributes) reach the
host as `CritWeaponRules`.

*Measured* on `b903_local.dem`: the `crit-glow` probe over the host finds the two boosts at ticks 177 and 829, where the
timeline's walk found them, and the viewer drew `critgun_weaponmodel_red` on the view model from 177 and asked for
`crit_power.wav` on that tick. *Not looked at or listened to.*

### An animation event fires in the entity's frame, not in the drawing (2026-12-21)

TF2 fires a sequence's events in `C_BaseAnimating::Simulate`, once a frame, for every simulated entity
(c_baseanimating.cpp:5162, *read*; only when the frame's time is not 0). The viewer walked them while it posed models. So a
pass that posed nothing walked nothing, and a seek had to pose the window before it to step each foot. `ClientEntity` now
walks its own events, and `ClientFrameSounds` on the host turns them into sounds: `AE_CL_PLAYSOUND` and 5004, the footstep
7001, and the recorder's predicted landing. Both are copied with the host, so a seek resumes the playthrough's feet.

**Four engine rules the old walk did not have, all *read*.**

- A recorder's own body is not walked: his main sequence's events need a render handle (:3568-3572). His gesture layers
  are (c_baseanimatingoverlay.cpp:428-549).
- A gesture slot that is reset runs its old sequence's events to completion (multiplayer_animstate.cpp:446-521).
- A sequence number outside the model's range is sequence 0 (`CStudioHdr::pSeqdesc`, public/studio.cpp:932-949).
- `AE_CL_EXCLUDE_PLAYER_SOUND` is heard from every player but the local one (c_tf_player.cpp:9194-9200).

**What was believed and is wrong:** that TF2's models carry the old numbered events. *Measured* on `tf2_misc_dir.vpk`: most
newer events are stored by NAME, with a number that means nothing until the client resolves it (`AE_CL_PLAYSOUND` on 298 player
sequences, 178 others, 143 weapon sequences). None of them had ever fired here. Those that are not sounds now fire and are
not acted on (B963).

**A second fault the move uncovered.** Above the tick rate the host runs several frames at one tick, and the sound side took
"everything after the last tick heard". So whatever a second frame of one tick made was never heard. It now counts what it
heard as well.

*Measured* on `20130518_0313_cp_granary_blu_blu` to tick 6000 (`animevents`): 2,234 footstep events on players make about
1,770 footstep sounds, on concrete, metal, dirt and wood; the rest are steps the engine silences (standing or in the air).
The first run of that probe found no sound at all, and the fault was the probe's: it loaded the map without its materials.
*Not listened to.*

### A bullet is judged against the players when it fires (2026-12-21)

`CTFPlayer::FireBullet` traces world and players at once, when the client reads the shot (tf_player_shared.cpp:10240-10560,
*read*). A struck player's bones are set up on demand, inside the trace (`C_BaseAnimating::TestHitboxes`). The viewer had two
steps: the host traced the world, and each drawn frame clipped the result against the players that frame had posed. So a
decal, a puff and a tracer could each wait for a pose, and a seek had to pose the window to judge its bullets again.

`ClientShots` now asks `HostBodies` for a player's hitboxes as the shot fires, and the impact carries who was struck
(`ShotImpact.Struck`). `BulletStrikes` and the per-frame clip are gone from every effect.

**A pose needs two things that last between frames**, and they were the drawing's: the sequence crossfades
(`MaintainSequenceTransitions`, c_baseanimating.cpp:1818-1862, *read*) and the duck jump's offset
(`C_TFPlayer::BuildTransformations`, c_tf_player.cpp:8758, *read*). `ClientEntity` keeps them now, so they are copied with a
checkpoint, and a pose is a function of the host's frame.

**Engine rules the old clip lacked, all *read*.** A teammate stops a bullet, except where upgrades are in use
(`GameModeUsesUpgrades`: a forced value of 1 says no and 2 says yes, then Mann vs. Machine). A trace an entity stopped is not
tried against the hitbox extension.

*Measured* on `20130518_0313_cp_granary_blu_blu` (`tracers`): of 7,374 bullets that hit something, 550 stopped on a player,
and for 342 of those the server sent blood on that player within a tick. The control, the same question about the next
player slot, answers 5. The other 208 are not explained: client and server spread agree only by seed, and the server judges
at a lag-compensated moment. *Not looked at.*

**Not done.** A bullet still passes through buildings and every other entity that is not a player. A player out of view has
his bone state stepped every frame, where the engine's stands at his last setup. `FX_FireBullets`' `DoAnimationEvent` and
the `mult_bullets_per_shot` attribute are not ported.

### The client's own sounds are made in the host's frame, and the wave deck lives there (2026-12-21)

A sound script with several waves is dealt like a deck: a wave is not played again until the others have been, and the flags
that remember it last for the whole process. The sound presenter kept that deck, and it saw the client's own sounds as
drawn frames found them. So a seek had to deal a window again in silence, and a checkpoint had to carry the deck.

The host now makes them. `ClientFrameSounds` (`EntityFrameSounds` until this step) runs once a host frame, gathers what
that frame made — animation events, footsteps, explosions, medigun patches, decapitations, bullet and dispatch landings —
puts it in the order the engine's frame makes it, and deals each sound's wave. The deck is copied with the host, so a seek
that lands on a checkpoint has the playthrough's deck and needs no window. The presenter plays what the host made, as it is.

- **Temp entities sound in the queue's order.** An explosion and an impact fired in one frame are dealt in the order their
  events were queued, not all of one kind first.
- **A medigun's heal and disrupt patches are state** (D270). The host holds those playing now, and a landing seek stops and
  starts the difference. *ponytail:* a loop started by a landing begins at its first sample.
- **A new demo starts with a fresh deck.** The engine's flags outlive a demo, but what the process played before is unknown.

**Still the presenter's, with a deck of its own:** the HUD's sounds, a bullet's whiz, corpse impacts and scrapes, and the
crit loops. They depend on the camera or on simulation the host does not run. *Interpolated:* that none of their scripts is
one whose flags the host's frame clears.

**Two known differences.** `ImpactCallback` asks whether the camera is within 1024 units before it plays
(tf_fx_impacts.cpp:30-133, *read*), so a far impact takes no wave from the engine's deck; ours deals first and gates after,
because a deck that depended on the camera would make a seek differ from playing. And a seek starts the whiz's 0.1 s wait
empty and rebuilds it over its two-second window: an unbroken chain of near tracers longer than that can whiz on other
tracers than playing did.

**Tested by** seven deliberate breaks, each caught by the test meant for it: queue order, the teammate rule, the patch list,
the landing's loop difference, a deck shared between copies, and the two halves of a shot's grouping (broken together).
*Not listened to.*

### The client's decals are placed in the host's frame (2026-12-21)

A decal pool is what every shot before it left, with the oldest pushed out. It is state, and the viewer had it twice as a
function of the tick: the world's was replayed from the demo's first tick, and the players' was built by the checkpoint pass
running behind playback, with a second replay for shots that arrived late. Two device pools and three paths had to agree.

The host now holds them (`ClientDecals`, one `IClientFrameStep`). Its frame wipes, moves and shoots in the engine's order:
data changes first, then corpses, then what `CL_FireEvents` fired, decal events, bullets and server impacts interleaved by
their place in the temp entity queue. A checkpoint copies the pool with the host. The device has no pool: each drawn model
carries its own decals, and the world's are uploaded when the host's pool, its version or a door changes.

**What the engine does, all *read*:**

| rule | where |
|---|---|
| a player refuses a decal while stealthed, disguised, a giant, or invulnerable | `C_TFPlayer::AddDecal`, c_tf_player.cpp:7883-7927 |
| its `tr.startsolid` refusal never runs from an impact: `Impact` clears the trace it hands over | fx_impact.cpp:104 |
| a flesh decal is skipped in Pyrovision and in a truce | fx_impact.cpp:137-146 |
| a player's decals go on a new disguise class, a heal to full, an übercharge, a disguise put on or lost, a cloak | c_tf_player.cpp:4438, :4474, :4591-4600; tf_player_shared.cpp:6965 |
| another model takes them, and so does releasing the entity; going dormant does not | c_baseentity.cpp:1786, :1231 |
| a corpse takes the dead player's | `CreateTFRagdoll`, c_tf_player.cpp:747-751 |

The truce, the two flesh cases and the corpse's inheritance were not in the old replay.

**Not done:** B964. *Interpolated:* that a client bullet into a player reads the surface `flesh`, and the shape of
`AddDecalToStaticProp`, whose engine half was not read.

**Tested by** nine deliberate breaks, each caught by the test meant for it: the heal check, the corpse's move, fire order,
the truce, a door's own frame, a body group, a pool shared between copies, the pool handed to the drawn models, and the
uploader's reasons to upload again. *Not looked at.*

### The minigun's barrel and a missing sequence are kept by the host (2026-12-21)

Two things were written only when the renderer set an entity's bones up, so they depended on what a camera had seen: the
barrel's speed and angle, and the reset of a sequence the model does not have. The checkpoint pass had to cull with the
demo's own camera to keep them, and a seek watched with another camera threw them away (D272). Both are on the entity now.

**The barrel does not follow the weapon's state, which ours had assumed.** All *read* from tf_weapon_minigun.cpp:

| what moves it | where |
|---|---|
| the target speed is 20 on the STAND fire and pre-fire activities, 0 on the STAND post-fire one; a crouched or swimming heavy's activities set nothing | `SendWeaponAnim`, :945-957 |
| an idle state stops a barrel still turning, but not on a gun without spin sounds (the Tomislav) | `WeaponSoundUpdate`, :1383-1402 |
| `m_bResetParity` moving, or a new model, zeroes speed, target and angle | tf_weaponbase.cpp:3520; :1045-1063 |
| one step a drawn frame: 0.1 toward the target, 0.5 for a gun that can be holstered while spinning | `UpdateBarrelMovement`, :1096-1119 |
| the recorder's own steps once a command, the first time it is predicted, from `m_flNextAttack` on | `ItemPreFrame`, :1196-1200 |

The recorder is sent none of his own events, and the wind-up and wind-down that would set his target are prediction this
port does not run. His received state crossing idle stands for them, a ping later: an approximation.

**A sequence the model lacks** becomes 0 on the entity (c_baseanimating.cpp:1967-1970) and stays 0 until the server states
one again.

*Interpolated:* both run once a frame for everything drawn, in view or not. The engine runs them only as it sets the bones
up, so a barrel out of view stands still there. What a view drew is not part of the demo, and a seek has no such history.

In first person the barrel and the grenade launcher's chamber had never turned (B965). They are fed now.

**Tested by** nine deliberate breaks, each caught by the test meant for it. *Not looked at.*

### The checkpoint pass is gone: a seek is the host's snapshot and two seconds played (2026-12-21)

With the wave deck, the decals, the barrel and the missing sequences on the host, nothing the view keeps has an unbounded
memory. So the second machine went: the background pass that posed the whole demo behind playback, the scene checkpoints it
filled, the light step that filled them cheaply, the demo's own camera it culled by, the approximate seek drawn until it
arrived, and the players-only replay. About 4,500 lines, tests included.

A seek now forgets what the view built up, lands the host on a snapshot of its own walk, and plays each tick to the target:
133 at least, or the HUD's reach where a HUD is up. The last 133 are drawn frames under the view's camera. The ones before
are only heard, by the HUD.

**The dynamic model loader is not part of it.** `UpdateDynamicModels` (engine.dll x64 `0x1800ff260`) runs on `Plat_MSTime`,
the machine's clock, and a TF2 seek does not rewind it. It had been saved in every checkpoint and stepped on demo time during
a replay. It steps once a render frame now, whatever the demo does.

**The proof is a hash of the host.** A cold seek, a forward skip and a rewind each end on the host an unbroken playthrough
has at that tick, every value it copies compared, with the props drawn from it. The first run failed, and the difference was
two lists' `_version` fields: how many writes a list has had, not what it holds. The hash skips that field now.

**A fault found by it.** A tick heard before the window left its moment built and not posed, so a frame drawn between two
batches posed and drew that tick. Such a tick builds nothing now, and the frame keeps drawing the last one drawn (D292).

*Not looked at.*

### The timeline is deleted, and its tests found what the host had missed (2026-12-21)

`DemoTimeline`, which read a whole demo into lists before a frame was drawn, is gone. The viewer opens a demo, reads its
header, tables and events once, and plays it. The timeline's tests were moved onto the host rather than dropped, and each
failure was a place where the host was wrong:

- a pause taken while playing never redrew the frame it stopped on;
- a corpse started from no pose, a landing played no gesture, and a weapon set no model on the update that named it;
- the first tick was the first packet's and not the sign-on's, and the HUD stepped back one tick at a pause;
- an empty first full snapshot still connects the client, so the packets after it wait for their tick;
- a viewmodel's attachment ran its own cycle. `C_ViewmodelAttachmentModel` is never client-side animated
  (`c_baseanimating.cpp:714`, `econ_entity.cpp:843-854`), so it holds its first frame.

**The first version ran at 28 frames a second where the last release ran at 118.** The host rebuilt every player and prop from
their received properties on every frame, and six readers a frame each asked for the players again. Several frames are drawn
between two packets, so nearly all of it gave the answer it gave before. The host now keeps what it built while nothing it
was built from has changed. **Wrong turn, kept:** the first cache for props looked right and saved nothing, because beams
were excluded from it and a match has about 280 of them. Counting the misses by reason showed it at once: 509,574 of 520,000.
Numbers: `docs/measurements/2026-12-21-d283-host-frame.md`.

A cache is checked against a copy of the host, which starts with none (`CorpusDrawnFrameTests`): both build the same frame.
