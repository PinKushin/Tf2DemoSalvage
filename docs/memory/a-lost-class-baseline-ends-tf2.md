---
name: a-lost-class-baseline-ends-tf2
description: "A SourceTV demo that TF2 quits with GetClassBaseline failed has whole bytes and lacks a class's starting state; two other faults of damaged demos and where each is mended (B1320, B1293, B1294, B1297)."
metadata:
  type: project
---

Four kinds of demo that TF2 refuses, by what is wrong:

- **Cut bytes at a write block's edge** or **two servers in one file** (the i46 LAN demos): mended on opening, saved with `--mend` (D309, B1294).
- **A lost class baseline** (B1320): the file is whole. A server takes the first entity of a class it packs as the class's baseline and sends that one with no properties; if the recording's `instancebaseline` table lacks the entry, TF2 ends with `CL_CopyNewEntity: GetClassBaseline(%d) failed.` Seen when a Spy was on the server as the recording began.
- **Converted copies of 2008 demos** (B1297): old demos rewritten for today's TF2; their lists carry today's numbers, see [[old-demos-number-their-lists-otherwise]].
- **A demo that ends early** (B1293) plays to its damage and says so.

`SendPropArray2` names carry quotation marks in the flattened tables; a search by the bare name finds nothing.

**Why:** the owner ruled a mend takes no second demo from the user (2026-12-29), so what is lost is made from the demo itself.
**How to apply:** a new broken demo: read which error TF2 gives first, then see which of the four it is.
