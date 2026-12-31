---
name: tf2-with-its-own-hud
description: "Start TF2 with `-game F:/tmp-stock/tf`: the standard HUD, and a settings file of its own, so nothing of the owner's is rewritten."
metadata:
  type: reference
---

A folder called `tf` anywhere, with a `gameinfo.txt` whose search paths leave out `tf/custom/*` and name `|gameinfo_path|.` as the place to write, plus `cfg/frag-max.cfg` and the demos to play. Launch with `-game F:/tmp-stock/tf` and read `F:/tmp-stock/tf/console.log`.

- The folder must be called `tf`: a demo recorded in `tf` is refused by any other name (`COM_CheckGameDirectory: game directories don't match`).
- TF2 writes its `config.cfg` there, so the owner's stays as it is. The first start asks about the 3D character; answer once and it is kept.
- The `screenshot` command writes nothing while a demo plays there. Use `host_framerate 4; startmovie me jpg` and take the frames.
- `playdemo` that ended leaves the main menu, with the owner's friends list in the picture: delete such frames.

**Why:** the owner's HUD hides or moves parts of the standard one, and each session rewrote their settings, which then had to be put back by hand.
**How to apply:** every comparison of the HUD, and any other where their HUD is not wanted. See [[how-to-film-tf2-for-a-comparison]], [[compare-with-tf2-at-its-best]].
