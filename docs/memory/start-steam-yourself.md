---
name: start-steam-yourself
description: "TF2 launched by the tf2 MCP says 'Steam must be running': start Steam yourself, never route around it or wait."
metadata:
  type: feedback
---

2026-11-29, recording B876 specimens: the client showed "Steam must be running in order to connect to multiplayer
servers", so it could not join its own listen server; the assistant tried a SourceTV-only workaround instead. Owner:
*"you could have just started steam, but i started it"*.

**Why:** Steam is part of the fixture TF2 needs, like the game folder; a missing prerequisite is started, not worked
around, and not left for the owner.

**How to apply:** when the client reports Steam is not running (or `status` shows 0 humans after a `+map`), start
Steam (`start steam://open/main`, or the Steam executable) and relaunch or reconnect the client. Related:
[[record-specimens-with-the-tf2-mcp]], [[tf2-is-a-shared-fixture]].
