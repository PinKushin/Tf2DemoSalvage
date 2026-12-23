---
name: photograph-what-the-change-is-for
description: "A picture proves a change only if its subject uses the changed code; B984's first pictures did not, and the one that did found B986, a whole entity class never read"
metadata:
  type: feedback
---

Before a visual change is called done, find a moment whose picture cannot be right without it, and take that one beside TF2.

**Why:** B984 built thirty-odd particle functions. Two rounds of three reviews and four ordinary first-person pictures found nothing
missing. The first picture of something that NEEDS the functions (Upward's cart explosion) was empty: `info_particle_system` was never
read at all, so no map had smoke, waterfalls or torches (B986). A reviewer reads what is there; only the subject itself says what is not.
An ignored test had said "particle systems are not implemented" for months, with no RISKS entry.

**How to apply:** `particles functions "<name>"` lists the systems using a function; the decompiled demo (`-e`) says when an entity turns
on. Point `TF2VIEW_CAMERA` at the entity's own origin and check no wall is between. For a map's own things a TF2 listen server with
`spec_goto` and `ent_fire <name> Start` is the reference. Read the `Assert.Ignore`d conformance tests as a list of gaps, and file each.

Related: [[take-the-golden-shot-dont-ask]], [[instrument-bugs-outnumber-decoder-bugs]], [[output-level-assertion-or-it-is-not-done]].
