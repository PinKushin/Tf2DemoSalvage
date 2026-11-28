---
name: playback-runs-on-the-servers-clock
description: "Demo playback's client tick is each packet's net_Tick; interpolation stamps are server times at one offset, and the frame target lags with ClientClock (B880 review 10)"
metadata:
  type: project
---

The engine plays a demo on the SERVER's clock: each packet's `net_Tick` sets the client tick
(`CClockDriftMgr::SetServerTick`, engine.dll `0x180165fa0`), so the frame at demo tick d draws at `s_P + (d − d_P)`.
Interpolation stamps (`GetLastChangeTime`) are server times.

So in this project every tick-encoded time is stamped at the recording's ONE offset (`EntityStateTable.StampOffset`,
the first snapshot's demo − server), and a prop track moves its target back by `ClientClock.LagAt` (the newest
packet's offset less that one). Never place a stamp at "its" packet's offset — reviews 8 and 9 did (latch's, write's)
and both broke spans on POV recordings, whose offset moves a tick or two with most packets.

**Why:** three review rounds argued which packet's offset was right; the engine uses none.
**How to apply:** a new history writer stamps `time + StampOffset`; a new reader comparing a stamp with a frame tick
subtracts the lag. `tick-offset <demo> [--range a b]` shows a recording's clocks. Open: B897 (a clock back-step is not
yet a rise to B860's pruning floor). Related: [[a-float-tick-time-misses-a-double-read]].
