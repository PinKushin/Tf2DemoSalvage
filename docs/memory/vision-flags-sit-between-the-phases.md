---
name: vision-flags-sit-between-the-phases
description: "Vision flags per RENDER on the playback side (B873 12d: recorded inputs, one VisionStep, OnDataChanged once per render); a weapon takes its update's render's flags; ValidateModelIndex at every DRAW, falling back to the WIRE model; parity key DT_AttributeContainer (B873 reviews 5-12d)."
metadata:
  node_type: memory
  type: project
  originSessionId: 72a3533c-af52-4085-bc81-72fe52ff1ed3
  modified: 2026-11-27T22:00:00.000Z
---

**Superseded in part by review 12d — read this first**: the flags a frame DRAWS are computed on the PLAYBACK side,
not the build. `OnDataChanged` runs once per render (`:2194`, its only caller; `OnPreDataChanged` snapshot once per
render, `c_baseentity.cpp:2153-2157`), and which packets a render reads is one read loop while skipping, one host frame
while playing — the file does not hold it. So the build records each packet's inputs (`VisionInput`: entity facts on
change, releases, full packets, received `m_iState`, holiday, local slot) by COMMAND ordinal into `LocalVisionHistory`,
and `VisionRenders` (inside `ConVarPlayback`) runs one `VisionStep` over them, rendering once per drawn frame: a show
with the open render's read tick re-renders in place (one host frame), a new read tick closes the open render (its
`OnDataChanged`s, its cache fills) first, a jump or backward read reloads (plaque render over the old state, then
99-command loops). The per-tick records, variants and frame starts described below are DELETED; the receiving/after
distinction survives only as "the render that reads a packet computes before its `OnDataChanged`s". `TfWeaponModels`
keeps its own `VisionStep` for the build's model stamps (render, `OnDataChanged`s, render again). The freeze cam starts
per packet in the local `PostDataUpdate`. A cache fill commits at the render's close, so the cache keeps the LAST show's
value of a host frame until the next clear.

`OnRenderStart` (`cdll_client_int.cpp:2135-2194`) runs `UpdateLocalPlayerVisionFlags()` at `:2151` and
`ProcessOnDataChangedEvents()` at `:2194`, both after the frame's packets ran their `PostDataUpdate`s. So the frame that
reads packet N translates its `OnDataChanged`s with flags from N's state and the providers registered through N-1.
**Every frame after it re-runs the computation** with the providers N's `OnDataChanged`s registered (review 6), and those
are the flags the draws until N+1, and N+1's `PostDataUpdate`s, read. **Both are KEPT** (review 7): review 6 noted both
at one tick and the second overwrote the first, so a weapon's update read back the post-`OnDataChanged` flags and no frame
could draw the receiving one. A TF weapon carries the update that chose its model (`VisionModels.Updated`) and takes the
flags of the render that read it (`PlayedBy`). **A frame reading several packets computes ONCE** (review 8; 11b): the
LAST packet's state over the providers and caches before the FIRST. `vision_opt_in_flags` is answered from
`m_CachedResults` until a parity change / Add/RemoveProvider clears it, so the receiving frame reads the OLD value.
**Game events read the flags the frame BEFORE computed** (they fire
as the packet is read; `OnRenderStart` computes after): the HUD takes `MomentPresenter.VisionHeld`, never a hook of its
own; Held moves only on a NEW frame (read or drawn tick changed — a reprojection is the same frame); a skip batch's events
read the render before their host frame (review 9). One frame pick: `LocalVisionHistory.FrameAt`.

**One host frame, one read tick, one held move** (reviews 10-11): `FrameSequence.Run` opens a host frame
(`IFrameSteps.HostFrame`, abstract); every show inside it keeps the first show's read tick and only its first computation
moves `VisionHeld` — and only when its (read, drawn) pair differs from the last computed, since a paused step shown from
the window thread (`OnScrubbed`, outside `Run`) and reprojected next frame is one frame. A players-only show (a seek's
decal replay) moves NO read tick. A skip's frames and a rewind's pre-roll are never paused (`IsPlaybackPaused` false
while skipping). **The skip grid is one list, keyed by command ordinal**: `LocalVisionHistory` keeps every
`Packet`/`Signon` tick; `ReadPacket` (`0x1800741e0`, PE `0x6ac41507`) returns NULL at its 100th skipping call and any
non-skipping call resets its counter, so loops are 99 commands from the file's start (signon counted) for a reload or a
part-way open, and from the POSITION for a forward `demo_gototick` (no reload, `0x180074e10`). `DemoSkip.Frames` and
`SkipWalk` read it; `SceneGameEvent.Read` puts an event in its own loop even when a boundary falls inside a tick;
`HudEventFeed.ResetFrom` names a forward reset. `CNetChan::ProcessPlayback` is `0x1801d2870` (`0x1801d0f30` is mid
FUN_1801d0d90 — wrong). Which loops share a host frame is the watcher's frame time: a named D259 exception, one loop a frame.
**Every player keeps his own opt-in cache** (review 10): the freeze cam reads the KILLER's `GetVisionFilterFlags` in the
local player's `PostDataUpdate` (`c_baseplayer.cpp:885-905`), before any `OnDataChanged` clear (`:2194` runs once per
render, after `:2151`), so a same-packet clear on the killer lands after the read.

**`ValidateModelIndex` runs at every draw** (`C_BaseAnimating::DrawModel`, `c_baseanimating.cpp:3194-3196`;
`UpdateWearables`, `c_baseplayer.cpp:2906`): an override or a wearable's/ammo pack's translation follows the drawn
frame's flags, an update or not. The build keeps the choices (`VisionModels`) and the flags per frame
(`LocalVisionHistory`); the scene resolves at the draw. Fallback: the WIRE's `m_nModelIndex` (`VisionModels.Wire`), never
the update's validated pointer — an override sets the pointer only. One `g_nLocalPlayerVisionFlags`: item hiding, holiday
lights, drawn models all read the frame's value; the scene's own `ViewerFlags` is deleted (review 7). A TF weapon's world-model translation is different: made at an
update (`UpdateModelIndex`/`OnDataChanged`), kept until the next.

The watcher's `tf_spectate_pyrovision` is read every frame (`c_tf_player.cpp:8083`) — the view ORs it in; nothing is
re-decoded. A weapon keeps the value its update was PLAYED with (`ConVarPlayback`): the cvar's change callback
re-validates wearables only (`:153-160`, `:8112-8131`), and with the cached flags of the frame before.

Providers: `CAttributeManager::OnDataChanged` reapplies only when `m_iReapplyProvisionParity` differs from the object's
old value — 0 for a new object. **The wire key is `DT_AttributeContainer.m_iReapplyProvisionParity` on an item**
(`attribute_manager.cpp:62-74`); `DT_AttributeManager` is a PLAYER's. Review 5 read the player's key, so no real item
ever provided while every synthetic test passed — the fixture used the same wrong name. `AddProvider` appends;
`RemoveProvider` is `FindAndFastRemove`. A full packet destroys every entity, listed or not. A `provide_on_active`
weapon also reapplies on the client's own state change (`UpdateClientData` when the active weapon changes), parity or
not.

The holiday bit is ORed for ANY player, so a killer holding nothing forces 2 in the freeze cam. **Rome is reachable**:
the Hardy Laurel's `vision opt in flags` is 4; `OfferSharedVision` IS called (`tf_item_inventory.cpp:1290`) but only from
a game-coordinator inventory event, which a demo viewer never receives.

**Why:** review 5's synthetic schema named the item table as the recorder's trace did for a player, and the corpus had no
assertion that a real item provides. **How to apply:** for a wire key, measure a REAL entity of the class that reads it
and keep a corpus assertion on the output; for any flag, ask what a NONZERO-ness test reads; for a per-frame engine call,
ask whether it runs at the update or at the draw. See [[a-reentry-keeps-what-its-buffer-omits]],
[[instrument-bugs-outnumber-decoder-bugs]], [[a-property-can-be-declared-by-any-table]].

**Review 11b (2026-11-28):** `OnDataChanged` is per FRAME, one event per entity (`cdll_client_int.cpp:2051-2067`), so
the build runs a tick's `OnDataChanged`s once, after all its packets (`EndFrame`), and a frame reading several packets
draws the LAST packet's state over the providers and caches before its FIRST (per-record variants per frame start;
releases are immediate). **A reload renders twice before going dark**: `StartPlayback` → `SCR_BeginLoadingPlaque`
(engine.dll `0x1800e9ba0`, build `0x6AC41507`) runs `SCR_UpdateScreen` (`0x1800e9d40`) with the old player, so a
rewind's first skip loop hears the pre-rewind flags, not 0. A probe built without `models:` has no vision flags at all
— give a flag count a control that must be non-zero.

**Review 12 (2026-11-28):** the grid's origin is where the reading began — any non-skipping `ReadPacket` call resets the
counter, so a playing frame or forward landing counts from its `lastRead`, only a reload from the file's start
(`SkipReadBefore(tick, from)`). A reload's first loop hears the plaque's render, over the state the viewer left (after
that frame's `:2194`); a first open's 0. **Review 13:** the plaque is taken once per reload — at the reload, or when a
first-loop event asks first (the HUD resolves a batch before its show). A skip frame renders at its loop's last COMMAND
(`SkipReads`), and `PlayedBy` is keyed by command count; every skip question reads the playback's renders (`HeardAt`: the
last render not past the loop's start), the file-start grid copy is gone.

**Review 12e (2026-11-28):** a SIGNON command's tick is the writer's stamp, not a time — z1800's is 70718 (last packet
57549), granary STV's 13923 (last 17659). Noted at that tick, the read grid clamped every packet to it and no frame read
past the signon, where SourceTV's own spectator is sent: 0 under `tf_spectate_pyrovision` on every frame, and a
"spectator only at the last packet" measurement that was the bug. Stamp a signon before every packet (as the ConVar
history does, B843; one formula, `EntityStateTable.ReadAt` since the B880 merge — review 14, item 10). A rewind at once renders vision once, at its landing, as a
jump (`At(target, −∞)`), its pre-roll computing nothing — `StepSkip`'s between-batch show too, under `PreRolls`
(review 13b, item 2). A playing player's OnDataChanged runs whenever he is IN the packet, not only when his recorded
facts change: an unchanged player whose active-weapon slot was released since gets an `Updated` input (13b, item 3).
A backward jump restores a `VisionStep` checkpoint (every 8 loops) and must equal a full replay. **How to apply:** a flag count of 0 on SourceTV with the cvar on is the instrument or the grid, never
the recording — ask `ReadsThrough` of a mid-demo tick before believing it.
