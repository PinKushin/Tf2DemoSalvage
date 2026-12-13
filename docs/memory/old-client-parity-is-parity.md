---
name: old-client-parity-is-parity
description: "When today's TF2 lacks something an old client had (Speex voice), the old client is the parity reference, not an above-Valve addition (D286)."
metadata:
  type: project
---

The owner, 2026-12-12, on Speex voice: *"I mean thats technically still parity with old clients. parity with old
clients is still parity, but I need to know the difference between what we are doing and what old 32 bit tf2 did"*.
The context: today's x64 client has no `vaudio_speex.dll`, so it plays no voice for 2007 to 2013 demos. Recorded as
D286.

**Why:** the project plays demos of every era, and the client of a demo's era is a Valve reference too. Today's client
is not more correct about a codec it no longer loads.

**How to apply:**
- A feature that today's client dropped follows the old client that had it. Read that client's 32-bit binaries, for
  the demo's era, and name the build next to each address.
- It is parity, so it does not go in `docs/ABOVE-VALVE.md`.
- Before porting, show the owner a table: old client, ours, same or different, and audible effect. For Speex it is
  finding 118, "Speex against the old 32-bit client".

Related: [[valve-parity-is-the-first-principle]], [[era-axis-is-measured]], [[an-engine-address-belongs-to-one-build]].
