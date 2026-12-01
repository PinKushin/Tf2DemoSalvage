# D270: what a seek costs when it poses one frame a tick from a checkpoint

## Observation

D270's scene half (`fix/b876-d270-scene`) makes every seek forget its entities, restore the newest scene checkpoint at
least 133 ticks before the target (or nothing, from the demo's first tick) and pose every tick from there. A first seek
into a region no pass has crossed poses from the demo's start.

## Question

On z1800 and f12, mid-match: what does a cold seek cost, what does a rewind of 600 ticks cost once checkpoints exist,
what does a backward drag cost per event, and how much do the checkpoints hold? Against the base (`c686c95d5`), whose
rewind posed a fixed 133 ticks and whose cold seek with no sound scripts posed nothing.

## Method

Probe `rewind-cost <demo> <tick> 600 5 30 20` (Release, `run-exclusive.ps1 -Shared`), the production `FramePresenter`
over `MomentPresenter`, `TimelineMoments` and `EntityModelSet` with the map's geometry, no device, no sound scripts — so
the opening is a cold seek with no walk. The rebuild times are the presenter's own `rewind rebuilt entities from` lines
(carried, B243). The checkpoint size is the bytes `EntityModelSet.Save` and the source's `SaveFeet` allocate on the probe's
thread, the least of five copies, at the last tick's population: every byte of a copy is kept, so allocated is retained.
Demos: gcor `z1800.dem` at 30000, lcor `demostf-cp_process_f12-2026-08-08-2207.dem` at 60000.

**Control and caveat**: the base's two runs and this branch's f12 run overlapped on the machine (`-Shared`), so absolute
times are inflated where they overlapped — the base's played step back took 127-195 ms against this branch's 26-57 ms.
Compare per-tick costs and shapes, not the base's absolute milliseconds. The probe's own control (ten played steps back,
no jump) logged no rebuild on every run.

## Result

| | z1800 at 30000 (ticks 0-57549) | f12 at 60000 (ticks 0-96628) |
|---|---|---|
| cold seek, base | 3409 ms | 3723 ms |
| cold seek, D270 | 42 048 ms (1.40 ms a tick) | 55 025 ms (0.92 ms a tick) |
| rewind 600 back, base (133 ticks) | median 399 ms (3.0 ms a tick) | median 294 ms (2.2 ms a tick) |
| rewind 600 back, D270 (191-262 ticks from a checkpoint) | median 282 ms (2.1 ms a tick) | median 147 ms (1.1 ms a tick) |
| backward drag over frames, base | 72 ms an event and its frame; landed 16 frames on | 140 ms; 16 frames |
| backward drag over frames, D270 | 52 ms; landed 31 frames on | 32 ms; 24 frames |
| checkpoints after the cold seek | 226, 23.4 KiB each, 5.2 MiB | 452, 14.8 KiB each, 6.5 MiB |

## Verdict

No prediction was written before the runs. What the observation answers: exactness costs a cold seek its whole prefix
(42-55 s mid-match here, against 3.4-3.7 s before), a warm rewind costs less than the base's (from a checkpoint 133-266
ticks back, 147-282 ms median), and the checkpoints are cheap (5-7 MiB).

## Conclusion

Once a pass has crossed a region a seek in it poses 133 to 266 ticks, about what the base's rewind posed, and the
checkpoints hold a few megabytes. **A cold seek is the cost**: it poses every tick from the demo's first, about 0.9-1.4 ms
a tick here — 42-55 s mid-match, spread over drawn frames at eight ticks a frame in the viewer. The background pass the
lead's design names (a second, undrawn pipeline keeping checkpoints ahead of the user) is what removes it; at the
measured rate it would take about 90 s to cross f12 whole.
