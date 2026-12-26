---
name: tf2-is-a-shared-fixture
description: "The running TF2 client is a shared fixture: reuse it, never quit and relaunch it to reset state."
metadata:
  type: feedback
---

2026-10-02, recording the specimen: the assistant quit TF2 to clear a queued command chain, then called
`mcp__tf2__launch` again. The second launch caught the old instance on its way out and closed it. Owner: *"you didnt
need to try to start tf2 again, it should be a shared fixture"*.

**Why:** like a UI suite's shared fixture, one client is started once and every step after it reuses it. Relaunching
costs a full asset load and races the instance already there.

**How to apply:** launch only when no client is answering. Reset state inside the running client: `disconnect`,
`map <name>`, redefine aliases. A command chain already queued with `wait` survives `disconnect` and `map`, so
redefine the aliases it will call as no-ops rather than quitting. Quit only when the owner asks or the session's work
with TF2 is over.

**It does not hold the desktop lock** (owner, 2026-10-03: *"a backgrounded tf2 which you are not working with, shouldnt
block the gate… since its a mcp, it probably shouldnt block the gate at all"*): the UI suites never need the
foreground or real clicks. `TF2MCP_DESKTOP_MUTEX` was removed from the MCP's config after an idle TF2 starved the UI
gate for 30 min and `run-exclusive` timed out. Do not set it again.

**What does load the machine** (owner, 2026-10-14): only the client's first boot (takes the foreground) and a map load. `map`, `playdemo` and connecting to a server all load a map; that is how the client works, not a convention ("loading a map = loading a demo or loading into a server"). A demo has no local server: the demo player feeds the client in its place. In-game or idle, and its screenshots, cost a UI run nothing. Keep launches and loads out of a running UI suite. Related: [[record-specimens-with-the-tf2-mcp]], [[nunit-shared-fixture-is-the-standard]].

**The owner's HUD may always be swapped out, no ask; it must be put back** (owner, 2026-11-11: *"yes, you are always fine
to swap the hud, but make sure it gets put back"*). Move the HUD folder in `tf/custom` aside for a stock-HUD task and
restore it before the turn ends, before quitting the client, and after any failure; verify by listing `tf/custom`. An
archived cvar changed by a launch option (`+mat_hdr_level 2`) is set back before `host_writeconfig`, and read back.

**Back up `tf/cfg/config.cfg` before a session and put it back after** (2026-12-25). A POV demo replays its recorder's console commands,
settings included, into the owner's client, and a clean quit rewrote the file without 436 lines. After quitting: move TF2's file aside,
`cp -n` the backup in, `cmp`. A dialog a demo opens (`opentf2options`) goes away by blanking that command's first letter in a COPY of the
demo, same length. To fire a stock weapon the loadout lacks: `mp_tournament 1`, a whitelist with `"unlisted_items_default_to" "0"`, reload
the map. Bots do not join itemtest.
