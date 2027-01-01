---
name: the-sdk-copy-can-be-a-year-old
description: "B1372: F:/src/source-sdk-2013 is Nov 2025; Valve published the Dec 2026 client. New tree beside it; cite from the old, check in the new."
metadata:
  node_type: memory
  type: reference
  originSessionId: a7745234-ed21-42a5-a0c8-7c85003d2f62
  modified: 2027-01-01T00:55:23.092Z
---

- `F:/src/source-sdk-2013` = 22288b9, 2025-11-11. Every line number in the repo's citations is this tree's: never move it.
- `F:/src/source-sdk-2013-2026-12` = origin/master 93cc9fd, "Latest code as of 2026/12/15". Installed game: updated 2026-12-12.
- 176 client/shared/public/material files differ. Audit list: RISKS B1372.

**Why:** found 2026-12-31 by chance, looking for a red no-build field neither tree has. Parity was judged for weeks against a year-old client while TF2's films came from the new one.

**How to apply:** TF2's film and the old source disagree: look in the new tree before decompiling. `git -C F:/src/source-sdk-2013 ls-remote origin HEAD` once a week, and after each TF2 update. clangd knows only the old tree.

**An ordinary match finds more than a rare mode**: one 43 s recording as an Engineer among bots on `cp_granary` gave seven faults (B1365 to B1371). See [[stage-every-game-mode-and-film-it]], [[how-to-film-tf2-for-a-comparison]].
