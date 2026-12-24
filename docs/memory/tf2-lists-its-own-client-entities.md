---
name: tf2-lists-its-own-client-entities
description: "cl_showents during playdemo prints every client entity TF2 holds, dormant ones too: the oracle for what our host should hold. It exposed the deletion list decoded and never applied (B997)."
metadata:
  type: reference
---

`playdemo x`, then `cl_showents` over the tf2 MCP: one line per slot, `Ent 299:  class 'CLightGlow'`, dormant ones
included (engine.dll `0x18008f670` tests only for null). Compare it with the slots our host holds at that tick.

**Why:** the packet's deletion list was decoded, round-tripped and unit-tested for months while nothing in playback read
it: 3,948 deletions ignored in one match. Every test asked the decoder; none asked what the client then held. A SourceTV
quirk ("almost never deletes a ragdoll") had been invented to explain the leftovers.

**How to apply:** a decoder property used only by the encoder or a dump is a suspect, not a detail. And when an odd fact
about the server explains our leftovers, check the client's own list before writing it down. Related:
[[unread-by-production-is-dead]], [[ask-whether-the-data-arrived]], [[driving-tf2-demo-playback]].
