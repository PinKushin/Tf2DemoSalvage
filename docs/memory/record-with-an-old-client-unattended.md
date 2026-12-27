---
name: record-with-an-old-client-unattended
description: "Recording a demo with a period TF2 client while nobody is home: Steam switched offline and back by script, commands sent to the game's window, never `wait`."
metadata:
  type: reference
---

2026-12-26, owner: an old client may be used to record what the held demos lack ("which you can do if it helps"; it has no items), and Steam may be switched offline and back for it.

- `PinKushin/steam-mode.ps1 offline|online`: closes Steam, sets the account's two offline keys, starts it. Steam reads them at start only. Refuses while a game runs. Always end online.
- `PinKushin/record-old-client.ps1` (2008 client; reads `gone.txt` beside it, example `record-old-client-example.txt`): one command a line, `sleep N` between, each sent as `WM_COPYDATA` to the window, class `Valve001`.
- **`wait` in a config does not hold a map's load back in the 2008 client**: every line runs before the map is in, "Unknown command jointeam", one black picture. Cause not established. Two runs lost to it.
- The client's own `jpeg` pictures come out black there; the demos are good. Photograph them in the viewer, with `cl_old_game_folder` for the old model.
- Take the desktop lock (`run-exclusive.ps1`). Back up and restore the client's `config.cfg`.

**Why:** three failed runs, each a Steam restart on the owner's desktop.
**How to apply:** new specimen needed: write the lines, run once, count the events with a probe before filming. See [[a-client-starts-from-its-shipped-launcher]], [[where-the-game-and-clients-live]], [[record-specimens-with-the-tf2-mcp]].
