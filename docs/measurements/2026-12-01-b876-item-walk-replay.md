# B876 fix 10: the spectator item walk's replay on a landed seek (2026-12-01)

**What is measured**: the cost of `VguiHud.ReplayItemWalk` on a seek's reset HUD frame — building the HUD state for every
tick of the span (`FramePresenter.ItemWalkBefore`) and walking the spectator GUI's item panel over them. The figure is carried
from the replay itself (`VguiHud.LastItemWalk`, a stopwatch over both halves) and logged by `FramePresenter.LogItemWalk`.

**Build**: `fix/b876-fix10` at `6695fcf77`, Debug, `dotnet build managed/Tf2DemoSalvage.Viewer3D`.

**Command** (under `run-exclusive.ps1`):

```
tf2demoview.exe tools/corpus/demos/z1800.dem --tick 20011 --first-person --shot <scratch>/walk20011b.png
```

**Log lines** (`%LOCALAPPDATA%/Tf2DemoSalvage/viewer-*.log`):

```
[render] hud item walk: replayed 1 ticks in 2.3 ms, watching 0 with 0 items
[render] hud item walk: replayed 1068 ticks in 37.3 ms, watching 0 with 0 items
[render] rewind rebuilt entities from 133 ticks before 20011 in 1580.9 ms over 17 frames
```

A first run of the same command, before the line named whom it watched: `replayed 1068 ticks in 35.9 ms`.

**Reading**: 1,068 ticks is the span for a watched player with no items, (0 + 2) × 8 s / 0.015 s + 1, so the count is the
span asked (the control; `ShowMoment_ASeekWithTheHudHearing_AsksTheItemWalkBeforeItsWindow` asserts the same equality). About
35 µs a tick. A twelve-item player's span, 3,734 ticks, would cost about 130 ms at that rate — *interpolated*, not run.
The first line is the opening's first overlay at tick 0, its span clamped to the demo's start.

**Why "watching 0"**: `--first-person` is entered after the opening seek lands (`ViewerSession.Capture.cs:277-288`), so the
seek's window is heard in the free camera, which follows no one.
