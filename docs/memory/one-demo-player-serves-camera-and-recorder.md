---
name: One demo player serves the camera and the recorder
description: InterpolateViewpoint is one owner per open demo (DemoPlayer); camera and recorder body read it at the fractional tick
type: project
---

`CDemoPlayer::InterpolateViewpoint` is ported as `Core/Scene/DemoPlayer.cs` (B56, B442; finding 68). The
engine has one `demoplayer`, and its single per-frame call feeds the camera, the recorder's origin and his
eye angles. So `DemoSystems.Open` makes ONE `DemoPlayer` and hands it to both `TimelineEyes` and
`TimelineMoments.Player`. It holds state (last target tick, reset flag, parse-ahead list), so it must not
live on the shared `DemoTimeline`.

**How to apply:** a POV camera or recorder question takes the FRACTIONAL tick (`_shownTick`), never
`_transport.CurrentTick`. Don't add a second interpolation route. Seeks do not reset it — the engine's
`SkipToTick` does not either; a backward move restarts the reader. Remaining divergences: B450.

**The view beats prediction for his body** (B862, 2026-12-15). `InterpolateViewpoint`'s `SetViewOrigin` and `SetViewAngles`
reset his origin and rotation histories to the view every frame, after `CL_RunPrediction` and before the interpolation
(`prediction.cpp:1837-1878`, engine.dll `0x180072180`). On a POV demo, prediction's latches never reach the screen.
Finding 118 first concluded the opposite ("his body belongs on the predicted origin"), and the correction is kept there.
Before blaming a recorder-position gap on prediction, check whether a view existed on that frame.
