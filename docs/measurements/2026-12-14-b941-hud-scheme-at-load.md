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

**Not drawn**, as of this date: nothing differs from the B933 document's workload; this run measures the opening frame
only, not a playback rate.
