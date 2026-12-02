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

## Addendum: with a watched player, and the ledger walk on the window thread (B876 review 10, Fable L2 and L3; 2026-12-02)

**Why**: since `177c3a407` the span is found in the per-demo ledger (`FramePresenter.HudStepsBefore`, every tick from the
demo's first, built on the window thread on the first seek), and the line's stopwatch covers that walk too. The figure above
watched nobody.

**Build**: `fix/b876-fix14` at `25c27e960`, Debug, built in the same command as each run, each under `run-exclusive.ps1`.

**Commands and lines** (`%LOCALAPPDATA%/Tf2DemoSalvage/viewer-*.log`):

```
tf2demoview.exe tools/corpus/demos/z1800.dem --tick 57000 --shot <scratch>/tip57000.png
[render] hud item walk: replayed 1068 ticks in 697.4 ms, watching 0 with 0 items
[render] rewind rebuilt entities from 133 ticks before 57000 in 1463.6 ms over 17 frames

tf2demoview.exe tools/corpus/demos/tf2-live-build11138802-spec-stv-cp_granary.dem --tick 20000 --shot <scratch>/stv20000.png
[render] hud item walk: replayed 1068 ticks in 208.1 ms, watching 0 with 0 items

TF2VIEW_AUTOPLAY=1 tf2demoview.exe tools/corpus/demos/z1800.dem --tick 20000 --first-person --measure 3 --then-seek 21000
[render] hud item walk: replayed 1068 ticks in 552.2 ms, watching 0 with 0 items        (the opening seek to 20000)
[render] hud item walk: replayed 1001 ticks in 184.1 ms, watching 2 with 7 items        (the seek to 21000, in first person)
```

**Reading**: the first seek on z1800, the longest point-of-view demo in gcor (57,549 ticks), spends **697.4 ms** on the window
thread for a 1,068-tick span: the rest is the ledger, 56,867 ticks from the demo's first, about 12 µs a tick (the span's
1,068 states at the earlier 35 µs are ~37 ms). At 20000 the same walk is 552.2 ms; on the SourceTV specimen at 20000, 208.1 ms.
**With a watched player** (player 2, seven items) the second seek's span is 1,001 ticks — the seed found in the ledger, short
of a whole walk's (7 + 2) × 8 s — in 184.1 ms, the ledger extended by 1,000 ticks first. All are above a frame (16.7 ms at
60 Hz). *Not separated by an instrument*: how much of each line is the ledger and how much the span; the 12 µs a tick is
arithmetic from two lines.
