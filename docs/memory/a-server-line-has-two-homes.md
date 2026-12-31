---
name: a-server-line-has-two-homes
description: "TF2's `HudMsg` text is on the HUD with the client scheme's font; the middle line (`HUD_PRINTCENTER`) hangs on the tools' panel with `tf/resource/SourceScheme.res`, whose Trebuchet24 does not grow with the screen under 1200 lines."
metadata:
  type: reference
---

`platform/resource/sourcescheme.res` is not the file TF2 reads: `tf/` has its own, which takes the platform's `SourceSchemeBase.res` as its base. The platform's own says a proportional `Trebuchet24` (36 pixels at 720), the base one says 24 pixels from 480 to 1199 lines, and a film of TF2 has 24.

**Why:** the first reading of the font came from the wrong file and predicted a line half as large again.
**How to apply:** print a scheme through the search order of `gameinfo.txt`, not from the first archive that has the name. To see TF2's HUD under its spectator bar, `hidepanel specgui`. To make a server write on the screen, `script_execute` a `.nut` in `F:/tmp-stock/tf/scripts/vscripts` with `ClientPrint(null, 4, "…")` and `game_text`. See [[tf2-with-its-own-hud]].
