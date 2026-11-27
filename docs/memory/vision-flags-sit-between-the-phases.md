---
name: vision-flags-sit-between-the-phases
description: "UpdateLocalPlayerVisionFlags runs after a frame's PostDataUpdates and before its OnDataChanged events; providers register only on a parity change and leave by fast-remove (B873 review 5)."
metadata:
  node_type: memory
  type: project
  originSessionId: 72a3533c-af52-4085-bc81-72fe52ff1ed3
  modified: 2026-11-27T14:31:56.933Z
---

`OnRenderStart` (`cdll_client_int.cpp:2135-2194`) runs `UpdateLocalPlayerVisionFlags()` at `:2151` and
`ProcessOnDataChangedEvents()` at `:2194`, both after the frame's packets ran their `PostDataUpdate`s. So a packet's
`OnDataChanged`s translate with flags from THAT packet's state and the providers registered through the packet
BEFORE; the next packet's `PostDataUpdate`s read the same flags. Review 4 computed them after the `OnDataChanged`s and
set every flag-dependent model one packet late; only a per-tick assertion saw it.

Providers: `CAttributeManager::OnDataChanged` reapplies only when `m_iReapplyProvisionParity` (wire key
`DT_AttributeManager.m_iReapplyProvisionParity`) differs from the object's old value — 0 for a new object.
`AddProvider` appends; `RemoveProvider` is `FindAndFastRemove` (last moves into the hole), so the order a hook walks is
not insertion order after a remove.

The holiday bit (`TF_VISION_FILTER_HALLOWEEN`) is ORed for ANY player, so a killer holding nothing forces 2 in the
freeze cam — nonzero, so it replaces the recorder's Pyrovision. Rome is never set: `OfferSharedVision` has no caller.

**Why:** review 4 deleted the holiday bit as "no reader tests it", missing that it makes the forced value nonzero.
**How to apply:** for any flag, ask what a NONZERO-ness test reads, not only which bit tests read. See
[[a-reentry-keeps-what-its-buffer-omits]], [[instrument-bugs-outnumber-decoder-bugs]].
