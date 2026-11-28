---
name: playback-runs-on-the-servers-clock
description: "Demo playback's client clock moves only when a net_Tick is >10 ticks off (correction is on in playdemo); stamps are server times at one offset; ClientClock lags the target (B880 reviews 10-11)"
metadata:
  type: project
---

Each `net_Tick` runs `CClockDriftMgr::SetServerTick` (engine.dll `0x180165fa0`), which slams the client tick to the
packet's only when clock correction is off, the client tick is 0, or the two differ by more than
`(int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)` = 10 ticks. **Correction is ON during `playdemo`** — observed live
(B880 review 11): `cl_clock_showdebuginfo 1` prints the drift line, never "Clock drift disabled."; `AdjustFrameTime` skips
playback, so the clock only steps at slams. Round 10 read the correction-off branch and slammed every packet: wrong.
While a packet is read, `curtime` is its SERVER tick regardless (`CClientState::ProcessTick`, `0x1801fb8c0`).

In this project: stamps are `time + StampOffset` (the first `net_Tick`'s demo − server); `ClientClock.Note(demo, server)`
runs the drift rule once per `net_Tick` (`EntityStateTable.NoteNetTick`), and a track's target is
`tick − delay − Clock.LagAt(tick)`. A lag rise (client set back) is a rise to B860's floor (B897, closed).

**Why:** four review rounds argued which packet's offset was right; the engine slams only past the limit.
**How to apply:** a new history writer stamps `time + StampOffset`; a reset seeds with its packet's carried `curtime`, not
the clock; a reader comparing a stamp with a frame tick subtracts the lag. Check a clock claim against the live
`cl_clock_showdebuginfo` line (lo/hi/ex), not the decompile alone. `tick-offset <demo> [--range a b]` prints production's
clock changes. Birth is the creating packet's carried `curtime` (11b). A signon's `net_Tick` is read before every packet,
never at its block tick, which is the server's recording start (2008 granary: 3,822 against packets from 0) — filed
there, the first slam held only from 3,822 (finding 106). Related: [[a-float-tick-time-misses-a-double-read]].
