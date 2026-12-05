---
name: playback-runs-on-the-servers-clock
description: "Demo playback's client clock moves only when a net_Tick is >10 ticks off (correction is on in playdemo); stamps are server times at one offset; ClientClock lags the target; B897 closed: a back-step re-arms a listed entity (B880 reviews 10-12)"
metadata:
  type: project
---

Each `net_Tick` runs `CClockDriftMgr::SetServerTick` (engine.dll `0x180165fa0`), which slams the client tick to the
packet's only when clock correction is off, `clientTick + simTicksThisFrame − 1` is 0 (the sum, not the client tick
alone), or the two differ by more than `(int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)` = 10 ticks. **Correction
is ON during `playdemo`** — observed live (B880 review 11): `cl_clock_showdebuginfo 1` prints the drift line, never
"Clock drift disabled."; `AdjustFrameTime` skips playback, so the clock only steps at slams. Round 10 read the
correction-off branch and slammed every packet: wrong. While a packet is read, `curtime` is its SERVER tick regardless
(`CClientState::ProcessTick`, `0x1801fb8c0`).

In this project: stamps are `time + StampOffset` (the first `net_Tick`'s demo − server); `ClientClock.Note(demo, server)`
runs the drift rule once per `net_Tick` (`EntityStateTable.NoteNetTick(server, commandType, demoTick)`), and a track's
target is `tick − delay − Clock.LagAt(tick)`. A lag rise (client set back) is a rise to B860's floor. **B897 closed
again** (review 12b): `Interp_Interpolate` (`c_baseentity.cpp:861-873`) re-arms every variable of an entity it
interpolates when `curtime` fell below that entity's last interpolation time, so a settled variable re-interpolates at
the fallen target once the entity is listed (moving, or a latch) — `ScenePropTrack.ReArmedAfter`; held only while off
the list.

**A seek leaves a clock of its own** (B876 session 5m, (A)): the landing is a skip frame (one advance, its read loop's
slams), and every later frame advances from there, so the lag is the seek's until a packet slams it — maybe never.
`DemoTimeline.ClockAfter` makes it, `TimelineMoments.Clock` holds it per view, and it is PASSED to `PropsAt`/`PlayersAt`
(the timeline is shared; `ScenePropTrack.UnderFrameClock` scopes it to the call). A consumer that holds `timeline.Clock`
reads the playthrough's — fine for `ClientTickAt` (no slams), wrong by the seek's offset for `CurTickAt`/`LagAt`.

**Why:** four review rounds argued which packet's offset was right; the engine slams only past the limit.
**How to apply:** a new history writer stamps `time + StampOffset`; a reset seeds with its packet's carried `curtime`, not
the clock; a reader comparing a stamp with a frame tick subtracts the lag. Check a clock claim against the live
`cl_clock_showdebuginfo` line (lo/hi/ex), not the decompile alone. `tick-offset <demo> [--range a b]` prints production's
clock changes and the signon-to-first-packet gap. Birth is the creating packet's carried `curtime` (11b). **A signon's
`net_Tick` is placed by `EntityStateTable.ReadAt`, the one rule every walker shares** (review 12): before every packet,
never at its block tick, which is the server's recording start (2008 granary: 3,822 against packets from 0). A walker
that calls `ClientClock.Note` itself, or passes a block tick, measures a different clock than the viewer — review 11's
counts were wrong that way (finding 106). Related: [[a-float-tick-time-misses-a-double-read]].

**A walker hands every message to `EntityStateTable.NoteClock`** (review 12c), which takes both clock messages:
`net_Tick` and `svc_SetPause` (a pause holds the client tick, `CL_ReadPackets`). Handling `net_Tick` alone is how seven
walkers ran a clock production does not on a paused demo. The first packet is read on frame 0 because it carries the
full entities (signon state 6) — measured on six demos, not assumed.

**A server pause also stops interpolation** (review 13): `engine->IsPaused()` is `cl.IsPaused()`, so
`InterpolateServerEntities` clears `s_bInterpolate` from the frame reading `svc_SetPause` true up to the frame reading
the unpause (`ClientClock.ServerPausedAt`, folded into `PropsAt`/`PlayersAt`'s `interpolating`, B399's path). Paused
frames prune and settle nothing, so a rise inside a pause falls after the frame before it
(`ClientClock.LastUnpausedAtOrBefore`) — **but they take every entity OFF the interpolation list** (`bNoMoreChanges` 1,
`c_baseentity.cpp:2927`), and only a latch puts it back: after the unpause an entity is drawn held until its next update
(`ScenePropTrack.OffTheListAfterAPause`, review 14 item 4). A test of an interpolated draw after a pause needs a latch. Paused frames' frametime is 0 and `curtime` drops the remainder
(`GetFrameTime`/`GetTime`, because `_Host_RunFrame` sets `insimulation = IsPaused()` before `GetTime` — not "never
enters simulation"): `ClientFrameTime.Of` feeds that into the viewer pause's own values (review 13b). `IsPaused` is
true under `demo_pause` too (`IsPlaybackPaused`), so the viewer's own pause draws the whole tick (review 14 item 8).

**TWO client clocks, each consumer on the one its engine line reads** (review 14 items 1, 5). Both hold through a
server pause (whole tick on a paused frame); a consumer's "now" AND its stamps read the same one, or elapsed time is
off. Never add a per-consumer `PausedTicks` subtraction again.
- `ClientClock.ClientTickAt` = run time, the sum of `GetFrameTime`, no slam: particles' steps, face scenes, gesture/scene
  layers (`EntityModelSet.RunSeconds`, `Builder.ClientSeconds`), corpse physics steps, chase camera, heal-beam fade, dlight
  decay, every seek test (whiz, HUD `SeekClock`, a player's cycle). **It is the held client tick, `TickAt`** (held at S
  from S through E): the viewer draws sub-tick moments, and the sum's sub-tick limit is that, within one frame. **Never the
  whole-tick reading "0 on frames S..E−1, so held at S−1"** — review 15 item 11 did that and the clock FELL at each
  pause's first frame (2.9 read above 3.0's 2), firing every seek test; review 16 item 1 reverted it. A run clock must be
  monotone: test it with sub-tick steps.
- `ClientClock.CurTickAt` = `gpGlobals->curtime` = `TickAt` less slam lag: HUD, whiz cooldown, sprites, effect entities,
  bolts, gibs, ragdoll fade, corpse settle/seed, jump timer, deployed hold, transitions/autoplay, particle SLEEP stamps AND
  sleep tests (every one through `ParticleEffects.CurAge`, review 16 item 4), viewmodel Interpolate and bob.
- `HighestCurTickBetween(join, now)` = the highest curtime drawn since an entity joined: `FrameAdvance`'s cycle
  (`CycleSecondsFrom(AnimationJoinTick)`, the restart stamp) and any timer that acts once for good (bolt `die`, a gib's
  release). **A cycle's stamp starts at the join** (review 16 items 5, 7): a new object's `m_flAnimTime` is 0, so its
  first `FrameAdvance` stamps curtime(join); one the server animated first keeps the last networked anim time
  (`SendProxy_ClientSideAnimation` stops sending it) — `ScenePropTrack.NetworkedAnimationStamp`, taken only from an update
  that wrote it; a rejoin after a server spell that networked one runs from it; elapsed below 0 is 0 (review 17 5-6).
- A paused frame (server OR the viewer's `demo_pause`) takes props, players AND the viewmodel off the interpolation list
  until their next update: one end, `ClientClock.LastPauseEndAtOrBefore(frame, viewerResumedAt)`, the held frame end − 1.
  Every frame that does not run counts (a server pause's then hands the server's own end), the end is held + 1 and
  counts from the held tick, and a jump clears it (review 16 item 3, review 17 items 3-4).
- **The pause's floor is one rule, `ClientClock.HeldAtThePauseFloor`** (review 17 item 2): the viewer's pause draws the
  whole tick (5.4 → 5); a frame that does not run, at or less than a tick behind the last moment, keeps the last value
  (dlights, trails, bursts). NOT `!Playing` alone — that swallowed a scrub while paused (review 16's version): a step back
  of a tick or more, or forward, is a seek. Tell it on the DEMO tick, never the run clock: a server pause holds the run
  clock, so a scrub inside one moves it less than a tick (review 18 item 2).
Voice runs on `host_frametime` (`Voice_Idle`'s caller `0x1801a730e`; `Host_FilterTime` reads no pause). **Corpses pass
over a paused frame whole**: a step reaching `t` simulates `[t − 1, t)`, so `CorpsePhysics` skips where
`ServerPausedAt(t − 1)` — `t` from S+1 through E, where `ClientTickAt` holds (review 16 item 1) — and keeps births, record
and sounds on demo ticks; settle, `LastOriginChange` and the seed span read `CurTickAt`. A time past a pause never lifted
maps to the pause's frame (`DemoTickAt`, review 16 9b). **The glow gate fades on the demo frame time**
(`gpGlobals->frametime`, `c_pixel_visibility.cpp:362, 390`), 0 in either pause — not the real seconds. A probe that notes the clock must go through
`EntityStateTable.NoteClock`, or nothing latches signon state 6 and every command reads at 0 (`tick-offset` showed 1
change instead of 18).

**Every command through the first FULL snapshot reads at frame 0** (review 13b): signon state 6 comes from a full
`PacketEntities`, latched in `EntityStateTable` via `NoteClock`; `DemoTimeline` rebinds each command's tick before any
reader. A synthetic fixture with no full snapshot therefore reads everything at 0 — `SyntheticDemo.From` opens with
`SignonFull` for that reason (after the last signon or data tables); `AsRecorded` writes exactly what a test gave. The
first-frame latch is ONE per packet, set at its start (`NotePacket`, or a clock message of a new demo tick) — never
re-set mid-packet after its full snapshot (review 14 item 6). A delta before the first full is dropped unread
(`EntityStateTable.Drops`, `0x1801faf60`: `m_nDeltaTick == -1`); `Drops` latches FULL on a full one too, so a walker
that notes only clock messages still keeps later deltas. No full at all: `ReadAFullSnapshot` false, opens empty, logged
(D224) (review 14 item 7).
