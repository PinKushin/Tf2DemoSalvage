---
name: compare-the-whole-frame-not-the-new-part
description: "When a new part is set beside a TF2 frame, go over everything else in that frame too; three old faults were found so in one evening (B1323, B1324, B1325)"
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-31T03:29:52.570Z
---

On 2026-12-30 each TF2 frame taken to check one new HUD panel showed an older fault beside it: painted signs missing on a quarter of the walls (B1323), chat hidden under win panels (B1324), a carrier's large briefcase never shown in any demo (B1325). All three had green tests.

**Why:** the tests handed each part its input by themselves. B1325's panel test passed the event to the HUD, while the feed never let that event through (`VguiHud.ListensFor`); B1324 quoted a line of Valve's that stands inside `#if defined( _X360 )`.

**How to apply:** after the new part matches, walk the frame from corner to corner (feed, chat, bottom panels, walls, view model) and explain each difference before moving on. When quoting an engine line, read up to the enclosing `#if`. When a fix is made from a guess, measure before writing it down: B1325's first cause was wrong and a two-minute probe (`flags`) showed it. See [[output-level-assertion-or-it-is-not-done]], [[how-to-film-tf2-for-a-comparison]], [[tf2-with-its-own-hud]].
