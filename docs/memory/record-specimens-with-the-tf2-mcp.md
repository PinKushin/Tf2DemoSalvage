---
name: record-specimens-with-the-tf2-mcp
description: "When a new TF2 build needs a specimen demo, record it yourself through the tf2 MCP instead of asking the owner."
metadata:
  node_type: memory
  type: feedback
  originSessionId: 124d1a9c-39d8-407f-871a-adb7c8b92a98
  modified: 2026-10-03T01:45:30.915Z
---

2026-10-02, after the Halloween update: the assistant asked the owner to record a demo on the new build. Owner:
*"then you can just use the fucking mcp to make a demo"*.

**How to apply:** the `mcp__tf2__*` tools (launch, console, wait_for, screenshot, quit) drive the owner's TF2. To get a
specimen on a new build: launch, load a map locally, `record <name>`, play/wait briefly, `stop`, quit — then census it.
Class menu stays up over a `joinclass` sent by console (owner, 2026-12-29: *"you have to pick a class or your ss will be the class menu"*): `hidepanel class_red; hidepanel team; hideconsole; gameui_hide`, then a screenshot before going on.
SourceTV demo: `+tv_enable 1 +map X`, `tv_delay 0; tv_record name; … tv_stoprecord`. Mann vs. Machine: `sv_cheats 1; god; tf_mvm_jump_to_wave 5; player_ready_toggle`, a wave starts in about 10 s.
Never ask the owner to record. TF2 takes the desktop, so it goes through the machine-wide lock like the viewer.
Related: [[driving-tf2-demo-playback]], [[take-the-desktop-lock-dont-defer]].
