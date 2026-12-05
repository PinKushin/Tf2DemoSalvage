# 106. A POV demo's packet tick is the arrival stamp; the server tick inside it is the regular clock

2026-10-27. A user reported that `spiked-pl_pier-stutter.dem` stutters in TF2's demo playback. The coordinator decompiled the
demo and counted its `dem_packet` tick steps. Only 59% of them are 1: 464 are 0, 475 are 2, and a handful are 3 to 11.

**The first idea, and what killed it.** At ~64.8 packets a second, just under the 66.67 Hz tick, the pattern looked like the
recording client's frame rate beating against the tick. The client runs `fps_max 1000`, so that was dropped before any
measurement. Arithmetic also rules it out: a clean beat at that rate gives 68 steps of 2 and no steps of 0 (synthetic control
b1), not 464 zeros.

**What the bytes say** (*measured*, `docs/measurements/2026-10-27-camera-path-pacing.md`, probe `camerapath`). Each packet's
`net_Tick` advances by exactly 1 for 2315 of 2362 consecutive pairs. That holds under stamp steps of 0 (456 of 462) and of 2
(457 of 475) alike. Among moving packets, the step of each recorded view origin, over the median of the steps around it,
follows the server tick: 1.007 for a server step of 1, 1.91 for a step of 2. Grouped by the stamp's step instead, it reads
1.006 at 0 and 1.056 at 2. So the stamp, and only the stamp, is uneven. The views are server-paced samples carrying the
client's arrival tick.

**What it does to the camera** (*measured, through the production `DemoPlayer`*). The origin speed over its local median has a
CV of 0.877 on the subject. A regular line reads 0.0002. A perfectly smooth line given this demo's own stamps reads 0.864, and
the two agree class by class: 2.6x speed after a shared stamp, 0.79x across a step of 2. The 2013 specimen has the same
defect mildly (1.6% stamp-0 steps). A modern loaded POV match has it heavily (20%). The gaps of 4+ ticks were not the cause.

**Why this is Valve's behaviour, not ours.** `CDemoPlayer::InterpolateViewpoint` pairs packets by that stamp, and
`DemoPlayer` is a port of it. So the unevenness is what the engine reads from the file. That the engine writes the stamp as
`host_tickcount` on arrival is *interpolated* (the recorder's write path is unread), and so is the claim that TF2 shows the same
stutter (TF2 was not run on this demo).

~~Left open: the subject's view angles pace evenly (CV 0.215) where its origin does not, which is not yet explained.~~
Answered below.

**The writer, read** (*read from the disassembly*, x64 `engine.dll`). `CDemoRecorder::RecordPacket` (`0x180073720`) writes
each packet through `0x1800748b0`, and the header tick comes from `GetRecordingTick` (`0x180071f80`). With more than one
client, that is `(int)((float)net_time / interval + 0.5) - m_nStartTick`: the client's wall clock at the moment of writing,
rounded to a tick. `net_time` is the double at `0x180779520`, which `NET_Init` zeroes. The guard is `cl.m_nMaxClients`, the
same global `InterpolateViewpoint` tests for its rollback. So "stamped on arrival" is now read, not interpolated. One part
stays *interpolated*: that `RecordPacket` runs as each packet is processed. Its caller was not read.

The same function fills `democmdinfo_t` from two different places:
- `viewOrigin` is `IPrediction::GetViewOrigin` (slot +0x40), the local player's `GetLocalOrigin` (`prediction.cpp:1820`);
- `localViewAngles` is `GetLocalViewAngles` (+0x60, `pl.v_angle`);
- `viewAngles` is copied from `cl.viewangles` (`0x18053f4e4`), which `IVEngineClient::SetViewAngles` (`0x180070fa0`) writes.

**That answers the angles** (*measured*). The probe now groups the angle steps as it does the origin's. On the subject, the
view-angle step over its local median is 0.016 at a stamp step of 0, 1.31 at 1 and 3.42 at 2. By server step it is 1.51
at a step of 1, 2.79 at 2 and 1.61 at 3 or more, which does not track. So the angles were sampled on the stamp's own clock: the client turned the view
while the packet sat in its queue. Pairing them by the stamp is already right, which is why they pace evenly. The origin is
the snapshot's and follows the server. The two halves of one `democmdinfo_t` run on two clocks.

**The fix, above Valve** (D238). `demo_retimeview 1`, the default, pairs the origin on each packet's `net_Tick`. It is
placed on the stamp's axis by the delay most packets arrive with among the 333 packets either side (about 5 s here, at
65 packets a second; 16 s at `cl_updaterate 20`). The angles stay on the stamp. On
the subject the origin pacing CV falls from 0.877 to 0.246. A synthetic line carrying the subject's own stamps and
`net_Tick`s falls from 0.863 to 0.007. So the jitter is gone, and what the subject keeps is its own motion. The engine's
snap rule had to follow the origin onto the new axis. It measures from the current packet to the pair's end, over the
pair's interval. On the server's axis the pair can start at a packet not yet read, and over one interval that distance
spanned two: rgl's snaps rose from 842 to 1005, and fell to 904 once the interval ran from the current packet. The full table
is in `docs/measurements/2026-10-27-retime-view-by-server-tick.md`.

**A second clock defect, found by the fix** (*measured*). In 2 minutes the 2013 specimen's `stamp - net_Tick` takes seven
values. That is six steps: three of 12 ticks, two of 13 and one of 28. It never steps back. Each time, a stamp gap of about 20 ticks covers a server step of about 7. So
the server lost ticks: it simulated 7 while 20 passed on the wall. A single usual delay over such a step put every
packet on one side 12 ticks off its stamp. The first version then fell back to the stamp there, and the camera regressed
(CV 0.447 to 0.603). So a delay step wider than the parse-ahead now ends a run. Across such a lost-time gap the camera
slows, because the server did, and it holds one frame where the reader has not yet queued the packet after the gap.

**The lost ticks follow the server's own frame time, and they need no gap** (2026-10-29, *measured*, probe
`specimen-triage nettick`, all 24 gcor demos). `net_Tick` carries the server's host frame time. Where a POV packet's stamp
outran its `net_Tick` by 3 or more over the previous packet, that frame time is long: mean 191.6 ms on the 2007 scripted
POV (359 packets), against 58.6 ms where the two clocks stepped together. The stamp step matches it, frame time over 15 ms
(220.2 ms and 15 ticks; 397.3 ms and 24; 355.1 ms and 23), while the server step between consecutive packets never exceeds
7 in that demo. So the stamp is wall time, as read above, and the server simulated at most about 100 ms per host frame.
That 100 ms cap is *interpolated*: the engine's frame-time clamp is not in the SDK and was not disassembled, and a few
packets elsewhere (3420, 3862, the 4604 koth POV) step the server 9 or 10, unexplained. SourceTV demos never drift.
The 2007 scripted client ran at ~17 fps throughout and slower after each spawn, so it drifted 73 ticks inside the first
200 packets without one stamp gap over 32 - which `NetTickRunsOnTheServerClock` read as the decoder losing the stream.

**Reproduced in TF2. Stock settings produce the shape, though more mildly** (2026-10-28, *measured*,
`docs/measurements/2026-10-28-stutter-reproduction.md`). The first guess was that the user's network cvars caused it
(`rate 131072`, `net_chokeloop 1`, `net_queued_packet_thread 1`). The prediction written down was that a loopback listen
server would not show it at all. Both were wrong.
- 25 POV recordings on pl_pier with 23 bots show the same 0/2 stamp steps under a regular server tick.
- The delta-1 share ranged 58 to 97%. The user's lines gave 67 to 97% (n 9), and stock at 66 updates a second gave 74
  to 97% (n 10), with no difference by Mann-Whitney. Raising `rate` to the maximum gave 58 to 89%.
- Stock's worst recording had 26% of steps off 1. Only recordings with the user's lines reached the ~40% of the user's
  demo (B1, 42%). Too few reached it to call that an effect, and A and stock also differ in `host_thread_mode`.
- The share loosely follows how evenly a recording's `stamp − net_Tick` splits between two adjacent values. The split
  was picked by hand, and an independent-flip model fits only 2 of 7 checked demos. *Interpolated*: the mechanism is
  the rounding in `GetRecordingTick` meeting a write phase near the half-tick. The phase differs between recordings and
  moves within one at host hitches. What sets it is unread.
- The banner and convars match TF2's shipped `server_casual.cfg` (*measured*). That it was a Valve server reached
  through the relay is *inferred*, and the FakeIP range is recalled.

**What the drift does to playback: the engine plays on the server's clock, not the demo's** (B880 review 10, 2026-11-27).
Three rounds of B880 placed interpolation stamps on the demo's axis at some packet's offset — review 8 at the latch's,
review 9 at the write's — and argued which packet was right. Neither: each `net_Tick` sets the client tick
(`CClockDriftMgr::SetServerTick`, engine.dll `0x180165fa0`, *decompile*, B876 session 5d), so a frame draws at its newest
packet's server tick plus the ticks since, and every stamp is a server time. Spans are server spans; only the frame's
position moves with the offset. *Measured* with the `tick-offset` probe: a SourceTV recording keeps one offset
(`z1800`, 14,386 snapshots) until the server's clock stops (`cp_gullywash_f9`, one jump of +1,416); the 2026 pub POV
recording has 171 offsets over 27,478 snapshots, and after a client hitch a burst of packets read at one demo tick sets
the client 46 ticks BACK at the next packet — the engine redraws an entity where it stood 46 ticks before, a prop just
teleported included. Moving the stamps to one offset and the target by the clock's lag changed 0 drawn places on the two
steady SourceTV recordings (the control) and 1,547 and 10,912 on the two POV ones.

**Wrong in its second half: `net_Tick` does not set the client tick during playback** (B880 review 11, 2026-11-27).
The "client tick := packet tick" reading took the branch where clock correction is OFF. `SetServerTick` slams the client
tick to `n − simTicksThisFrame + 1` only when correction is off, `clientTick + simTicksThisFrame − 1` is 0 (not the client tick alone), or
`|n − (clientTick + simTicksThisFrame − 1)| > (int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)` — 10 ticks at
66.67 Hz (`cl_clockdrift_max_ms` 150, a cheat; `_threadmode` under the threaded-host flag). Correction is on when
`cl_clock_correction` is set and the threaded-host flag or `NET_IsMultiplayer` (`0x1801d7a10`) holds, less a listen server
with no fake lag. *Read* from the disassembly, then *observed* live: TF2 playing `tf2-2026-pub-pov-clean` with
`cl_clock_showdebuginfo 1` printed `CClockDriftMgr::ShowDebugInfo`'s drift line (the same predicate, `0x180166120`) every
frame, never "Clock drift disabled.", with 0.00 ms adjustment — `AdjustFrameTime` (`0x180165c70`) skips a demo being
played back. So a ±1 or ±2 offset step moves nothing; only a jump past 10 ticks does. Through the hitch the engine
printed, after the 4,506 burst, `lo -12, hi 0, avg -3.000, ex -9`, and at 4,553 `hi 37, avg 2.312, ex 0`; the rule fed
the probe's server ticks reproduces every one (slams at 10297, 10309, 10321; the client ends 9 behind 10330; 4,553 finds
it 37 ahead, not 46). Production's clock now changes 29 times on the pub POV (15 back-steps), once on `rgl-pug` (0
back-steps), where round 10's changed 12,162 and 53,674 times. While a packet is read `curtime` is the packet's server
tick regardless (`CClientState::ProcessTick`, `0x1801fb8c0`), which is what a reset seeds with. The round-10 drawn
differences were measured under the every-packet clock and are not the engine's; they were not re-measured.

**A signon's `net_Tick` is not at its block's tick** (B880 review 11b, *measured*). Carrying birth from the creating
packet made a 2008 prop vanish from the stepped sampler, and the cause was the clock, not the sampler: the 2008 granary
POV's signon blocks are stamped 3,725 and 3,822 with `net_Tick` 70 and 119 — the server's tick when recording began, as
its convars' are (B843) — while its packets start at demo tick 0 (server ~1,533). The clock's rule that "a packet stamped
below the newest change is read after it" filed the first packet's slam at 3,822, so the lag read 0 from demo 0 to 3,821
and every frame there aimed ~5,000 ticks before the history; the lazy birth sat on the same wrong axis and hid it. A
signon is read before every packet (or after the last packet read), and its `net_Tick` now is too.

**Every walker now shares that rule, and the counts it gives** (B880 review 12, item 1, *measured* 2026-11-28). The
probes and corpus walkers had kept filing a signon's `net_Tick` at its block tick while production did not, so the
`tick-offset` counts above came from a different clock than the viewer's. `EntityStateTable.ReadAt` now places a
signon's messages for every walker, and the probe runs production's table. Production clock changes (back-steps, the
lag rising): `tf2-2026-pub-pov-clean` 30 (15), `rgl-pug-2026-08-10-pov` 7 (3), `z1800` 0,
`tf2-2008-build3420-spec-pov-cp_granary` 19 (17). The review-11 figures (29, 1, 1) came from the walker's misplaced
signon: `rgl-pug`'s first offset is its signon's, −10,315, and its first packet (server 12,760) slams from there.

**The first packet's clock: what the file can and cannot say** (review 12, item 4). The signon's `net_Tick` slams the
client (`clientTick + simTicksThisFrame − 1` is 0 then, which `SetServerTick` slams on); from there the client runs a
tick a host frame until the first packet, and how many frames the watcher's client spends loading is not in the file —
a named D259 exception. Where the gap from the last signon's server tick to the first packet's exceeds the drift limit,
the first packet slams and the question is moot. *Measured*, last signon → first packet, server ticks:

| demo | gap | demo | gap |
|---|---|---|---|
| 2007 POV | 8,243 | 2007 STV | 4 |
| 2008 POV | 1,414 | 2008 STV | 4 |
| 2009 POV | 5,919 | 2009 STV | 4 |
| 2010 POV | 1,214 | 2010 STV | 8 |
| 2011 POV | 1,223 | 2011 STV | 7 |
| 2013 POV | 198 | 2013 STV | 3 |
| live POV | 1,966 | live STV | 4 |
| pub POV / `rgl-pug` | 2,166 / 2,042 | `z1800` | 6 |

Every POV slams; every SourceTV recording and `z1800` is inside the limit, where the offset is the watcher's.
*Observed* live on the shortest-gap playable one, `tf2-live-build11138802-spec-stv-cp_granary` (signon 2,196; first
packet at demo 4, server 2,200): with `cl_clock_showdebuginfo 1` the engine printed `lo -2196` (the signon's slam from
0), then `lo -4, ex -4` at the first packet and `ex 0` at every later packet. That client spent no tick loading: it sat at
2,196 and read the demo-4 packet at the start of playback, then ran at demo time + 2,196 — the signon's offset, which
production holds (lag 0 throughout). The one difference is that first packet read at playback start rather than at its
demo tick, a demo-player schedule question the clock does not model; *not filed here*, for the lead.

**Settled and modelled in B880 review 12b, measured in 12c.** *Read*: `CDemoPlayer::ReadPacket` (`0x1800741e0`) holds a
command back for its tick only at signon state 6, which the first full packet entities set
(`CClientState::ProcessPacketEntities`, `0x18006ac80`: `if ( state == 5 ) SetSignonState( 6, … )`), so every command
through that packet is read on frame 0 (`EntityStateTable.ReadAt`). That rests on the first packet carrying the full
entities, *measured* with `tick-offset`'s "first entities" line: on `z1800` (demo 6, 545 entries), the 2008 granary POV
(demo 0, 227) and SourceTV (demo 4, 399), the live SourceTV granary (demo 4, 348), `rgl-pug-2026-08-10-pov` (demo 0, 214)
and `tf2-2026-pub-pov-clean` (demo 0, 650), the first `PacketEntities` read is full — no delta-from — and sits in the
first packet beside its `net_Tick`. The control is in the same line: each demo's first full snapshot was found, so the
instrument sees one when it is there. The live granary's `ex -4` is now what the model computes.
