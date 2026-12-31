---
name: stage-every-game-mode-and-film-it
description: Eight faults in one day came from staging each game mode with bots and VScript on a listen server and setting both films side by side; how, and which modes are left.
metadata:
  type: project
---

**2026-12-31, B1347 to B1354.** Suites were green, and payload race had one track, Pass Time no marks, no dropped flag a ring, 20 maps lacked signs. No lcor demo had these modes.

- Stage: TF2 with its own HUD ([[tf2-with-its-own-hud]]), `+map <mode's map>`, a bot, `record x`, `script_execute <file>` in `F:/tmp-stock/tf/scripts/vscripts` (`gm2.nut` helpers: Me, Each, Later, LookAt). `dropitem` from a script is refused; type it.
- `playdemo` with `host_framerate 10` set runs far faster than real time: set 0 first, start the film as "Redownloading all lightmaps" is printed, stop by seconds. After the demo's end the film shows the main menu with the friends list: delete those frames.
- A client-made event, sound or world mark is in no demo: whoever waits for it needs a maker (B1337, B1338, B1348, B1349, B1351).
- A name asked of the wrong send table reads false for ever, and a test that sets the rule by hand agrees: `Source_EveryWireName_IsInTodaysSchema`.
- A map packs HUD files (`resource/ui`, `materials/hud`), and a mapper lays overlays on invisible terrain.
- "The engine never draws it" was a guess from 2026-08 that hid 98 signs: read the material.

**Seen alike:** ctf, sd_doomsday, plr_hightower, passtime, rd, pd, arena, Halloween bosses, vsh (setup only), zi (setup only), mvm_decoy.
**Not staged:** a Versus or Infection round with a boss, Pass Time's goal and aimed pass, a stolen Robot Destruction core, koth, tc_hydro, other MvM maps, tr_*, Helltower's hell.

**How to apply:** next free hour, stage one of the "not staged" and compare corner to corner ([[compare-the-whole-frame-not-the-new-part]]).
