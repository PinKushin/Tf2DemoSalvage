---
name: compare-with-tf2-at-its-best
description: The TF2 a picture is compared with runs at frag-video maximum quality, cheat settings included; neither the owner's config nor TF2's defaults are that. Read each setting back live before calling a difference a fault.
metadata:
  type: feedback
---

**The reference TF2 runs at maximum quality**, the look a frag video maker would set, `sv_cheats 1` settings included. Not the owner's config, not TF2's defaults: defaults are high, not the top.

**Why:** owner, 2026-12-28, on B1209 (TF2 drew far less snow than the viewer): *"make sure the configs are matching and thats not a lowered setting in real tf2"*; *"your tf2 pics have my hud and config, sooo idk if they are true full max settings"*; *"defaults are not going to be max either"*;
*"defaults default to a high, but not max max, frag vid quality stuff, like that you can get, though some of it might take cheats idk"*.

**How to apply:**
- Before a comparison: read the setting that could explain the difference back from the live game; `differences` lists what is not default. "Off in his cfg" and "lowered by a hardware level" both look like our fault.
- The highest value is the one TF2's code draws most with, read there. The largest number is not always it.
- Same settings on both sides: `tools/frag-max.cfg` in the repo is the list, run by TF2 and by the viewer. It marks which ones TF2 stores.
- **Every run of ours starts from it, cost runs and stills too**: `+exec frag-max`, then what the run needs different. Owner, 2026-12-29, when a cost run on their config had measured a feature that config turns off (B1253): *"thats why you set a proper max settings config you can change with whatever you need"*.
- Archived settings go back to what they were, and are read back, before `quit`.

Related: [[compare-with-the-same-camera]], [[modern-tf2-is-not-a-stock-reference]], [[a-config-default-off-can-be-on-for-everyone]], [[defaults-are-highest-quality]].
