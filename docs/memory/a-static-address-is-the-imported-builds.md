---
name: a-static-address-is-the-imported-builds
description: "Ghidra's engine.dll can be an older build than the live game; rebase a static address by pattern and prove it with a control before reading live memory."
metadata:
  node_type: memory
  type: feedback
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2026-12-15T15:00:00.026Z
---

On 2026-12-15 a live read of `NET_IsMultiplayer` (B862) used the Ghidra project's address, `0x180779528`. It read 0 during `playdemo`. That project holds the September engine.dll, but TF2 had updated on 2026-12-12. The control, a 24-player listen server that must read 1, also read 0, so the instrument was wrong and not the answer.

The fix: find the code in the live module by its shape, with displacements masked. Here the shape was two `movzx eax, byte [rip+d]; ret` getters padded with `cc`, followed by a fixed prologue. It had exactly one match, so the flag's address was resolved from that getter. The control then read 1, and so did the demo.

**Why:** an engine address belongs to one build ([[an-engine-address-belongs-to-one-build]]). A read that comes back with a plausible value (0 is plausible) gives no sign that it is stale.

**How to apply:** before any live memory read, compare the date of the game's `bin/x64/engine.dll` with the Ghidra project's `creation_date` (`get_current_program_info`). Rebase by pattern, and require a single match. Read a control that must give a known value first ([[instrument-bugs-outnumber-decoder-bugs]]). A PowerShell `ReadProcessMemory` script in the scratchpad works without Cheat Engine.
