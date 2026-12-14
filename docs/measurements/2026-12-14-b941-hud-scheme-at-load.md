# B941 — the HUD's scheme loaded at the level's load (2026-12-14)

**Question.** Does loading the HUD's scheme and layout behind the map read's barrier take the HUD's material loads out of
the opening frame?

**Command** (Debug build of `fix/b941-hud-scheme-at-load`, through `run-exclusive.ps1`):

```
TF2VIEW_AUTOPLAY=1 tf2demoview.exe tools/corpus/demos/z1800.dem --tick 20000 --measure 10
```

**Before**: the opening frame's `hud` was 1,058.1 to 1,433.1 ms in six runs (measurements/2026-12-13-b933-opening-stall.md),
with 127 HUD materials logged as loading inside that frame.

**After**, two runs:

| log | scheme loaded at load | opening frame `hud` | opening frame total |
|---|---|---|---|
| `viewer-20261214-135847-34664.log` | 984x551, 489 ms | 102 ms | 1926 ms |
| `viewer-20261214-140141-20884.log` | 984x551, 491 ms | 92.5 ms | 1955 ms |

The scheme line is the viewer's own `hud scheme loaded at the level's load: True, 984x551, in N ms`, written by
`FramePresenter.LoadHud` around the call it times.

**Still in the frame.** In the first run, 18 HUD materials still load in the opening frame: the class portraits,
`color_panel_red`/`color_panel_blu` and `comp_round_timer`. Panels set these images at runtime from game state, so the
scheme load does not name them. Whether TF2's `vgui::Bitmap` uploads such an image on first paint or at `SetImage` is not
established: `Bitmap` lives in `vgui2.dll`, which the SDK does not ship, and the headless Ghidra could not import it.

**Not this bug.** The opening frame's `advance`, about 1,340 ms in both runs, is the opening rewind's scene rebuild (B933's
area). The frame's `camera` (particles about 303 ms, `device` about 114 ms in the first run) is B941's second paragraph and
is still open.

## The same frame's `camera`

**Instrument.** Temporary, uncommitted probes on the same build and command: a line for any `FrameParts` part over 20 ms;
the light-style step split by stopwatch into recompose, walk, dynamic lights and upload; and the main thread's
`JitInfo.GetCompilationTime(currentThread: true)` read before and after `_effects.DrawOver` (the `camera particles`
span), printed when that span passed 100 ms. The `--measure` slow-frame list cannot see this frame, because its window
opens after the opening seek.

**Raw, the opening frame:**

```
PROBE-B941 camera particles/shadows 72.3   (casters 26.2)
PROBE-B941 camera particles/lights 92.8
PROBE-B941 camera particles/bursts 69.4    (econ 22.2)
PROBE-B941 camera particles/build 58.4     (entities 36.4)
PROBE-B941 camera particles/hand 20.3
PROBE-B941 camera setcamera 80.3           (detail 42.5)
PROBE-B941 camera pose 30.5
PROBE-B941 camera particles 351.5
```

The light-style split, two runs: `recompose 49.1 walk 2.2 dlights 2.6 upload 19.5 changed 64 regions 1552` and
`recompose 47.7 walk 2.3 dlights 4.8 upload 12.7 changed 64 regions 1552`. `DrawOver` with the main thread's JIT, the
same two runs: `drawover 309.7 ms, main jit 183.6 ms` and `drawover 322.7 ms, main jit 195.2 ms`.

**Verdict.** About 60 percent of the opening frame's `camera particles` is the main thread compiling methods on first use.
That is a cost of the runtime with no TF2 counterpart, and it is B595's opening-frame JIT line. About 70 ms is every
lightmap rebuilt and uploaded, which TF2's own first frame also does (RISKS B941, read from `engine.dll`). The rest,
about 50 ms across shadows, bursts and the particle build, is not attributed.

**Not drawn**, as of this date: nothing differs from the B933 document's workload; this run measures the opening frame
only, not a playback rate.
