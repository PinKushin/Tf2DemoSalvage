---
name: a-client-trace-skips-its-own-entities
description: "TF2's client trace never meets a loose prop, corpse or gib; every impact looks for them again on its own line (B1061)"
metadata:
  type: project
---

`CEngineTrace::TraceRay` asks one partition list, and the client's is `PARTITION_CLIENT_SOLID_EDICTS`. What only the client has (`C_PhysPropClientside`, ragdolls, gibs) is on
`PARTITION_CLIENT_RESPONSIVE_EDICTS`, so a bullet, a swing and a line of sight go through it. `Impact` then sweeps that list from the shot's start to its end and pushes the first it finds.

**Why:** the first port had bullets stop at a bottle, deduced from the entity having a solid, a collision group and an `ImpactTrace`. Solidity says what a trace *may* meet. The list it is on says
whether it is asked about at all, and the mask's value is in engine.dll alone.

**How to apply:** before giving any client-made entity a place in a trace, find which list it joins (`GetCollideType`) and which lists that trace asks for. Finding 126 has the addresses. See
[[parity-is-the-search-not-the-defence]].
