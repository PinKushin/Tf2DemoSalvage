# 116 — a settled variable draws what the network last wrote

*B876 review 2, 2026-11-27. Read from published source (`source-sdk-2013`) unless marked otherwise.*

## What the engine does

An interpolated variable is written by the interpolator only while its var-map entry's `m_bNeedsToInterpolate` is set:
`Interp_Interpolate` skips an entry whose flag is clear and clears it the first frame `Interpolate` reports no more
changes (`c_baseentity.cpp:861-893`). Between those moments nothing but the network writes the variable: every update's
`PreDataUpdate` restores the last networked value (`:2164-2167`, `interpolatedvar.h:682-686`) and the unpack writes what
the delta carried. **So once a variable has settled, the value drawn is that live value**, updated at each arrival,
latched or not.

Four things set the flag (review 2 counted three; session 5b found the fourth), and one thing that looks as if it
should does not:

- `AddVar` creates every entry with it set (`c_baseentity.cpp:6404`) — at construction, and for a layer element again at
  every resize, because `ResizeAnimationLayerCallback` removes every surviving watcher and re-adds it
  (`c_baseanimatingoverlay.cpp:84-108`; `RemoveVar` deletes the map entry, `c_baseentity.cpp:6424-6441`). Also when
  prediction ends, and for the cycle when `m_bClientSideAnimation` flips (below).
- A latch whose `NoteChanged` found the value different from the history's head (`interpolatedvar.h:633-639`;
  `c_baseentity.cpp:2828-2829`). A latch of an equal value appends an entry and arms nothing.
- **A client-side-animated entity's per-frame latch** (B876 review 4, item 4, session 5b). The list above was written
  as complete and is not: `UpdateClientSideAnimation` calls `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` every
  frame before `FrameAdvance` (`c_baseanimating.cpp:5134-5146`), at `changetime = m_flAnimTime`, the previous frame's
  `curtime`, and lists the entity. It runs AFTER `InterpolateServerEntities` in the same frame (`cdll_client_int.cpp:2156`,
  `:2189`), so it notes the live value the interpolator has just written, and makes that the last networked value. A
  network write over a settled value draws for one frame, arms the variable, and is then replaced by the interpolated
  history — which the next latches record again: a delay line of what was drawn, period `lerp − frame interval`
  (*read*; not observed in TF2, not modelled — frame-dependent). The cycle is excluded from interpolation for these
  entities (`EXCLUDE_AUTO_INTERPOLATE`, `:892-896`). Measured on z1800: 98 such writes over 39 entities.
- A clock that ran backwards re-arms everything (`:863-871`). A forward-playing client reaches it rarely, not never:
  ragdoll creation sets bones up at `curtime − boneDt` (`ForceSetupBonesAtTime`, `c_baseanimating.cpp:4775-4781`). Not
  modelled here.

**An armed variable is written only while its entity is on `g_InterpolationList`** (review 3). The list is joined by a
latch (`OnLatchInterpolatedVariables`, `c_baseentity.cpp:2832-2835`) and by `OnNewModel` (`c_baseanimating.cpp:1156-1157`),
each under `ShouldInterpolate()`, and left on the first frame every armed variable reports no more changes
(`:2925-2928`). So an arm that is not a latch — a resize, prediction ending, a client-side animation flip — on an entity
that has left the list writes nothing until something lists it again, and the live value draws. **A follower is never
interpolated at all**: `BaseInterpolatePart1` returns `INTERPOLATE_STOP` for `IsFollowingEntity()` (bone merge,
`MOVETYPE_NONE`, a move parent; `:3176-3179`) before `Interp_Interpolate` (`:2845-2850`).

**A predicted entity's cycle, pose parameters and controllers are not in the var map at all** (review 3).
`C_BaseAnimating::SetPredictable` → `UpdateRelevantInterpolatedVars` removes them while `GetPredictable()`
(`c_baseanimating.cpp:856-912`): nothing restores them before an update, nothing resets or interpolates them, and the
latch never runs for a predicted entity, so the live value persists across updates and draws. `CheckInitPredictable` at
the end of `PostDataUpdate` (`c_baseentity.cpp:2622`) makes a recorder's weapon predicted the update its owner becomes the
local player; `CTFWeaponBase::OnDataChanged` shuts prediction down when the owner changes (`tf_weaponbase.cpp:3509-3512`),
and `AddBaseAnimatingInterpolatedVars` re-adds them armed. The layers' watchers are not in that list and stay; a
predicted entity's update stores every remaining entry's last networked value instead of latching
(`OnStoreLastNetworkedValue`, `:2593-2597`, `:2768-2797`).
- **`Reset` does not.** `ClearHistory` and three `AddToHead`s at `curtime` (`interpolatedvar.h:740-751`); the map entry
  is untouched (`Interp_Reset`, `c_baseentity.cpp:5865-5875`). A reset of a settled variable leaves it drawing live.

And the animation latch is one call for all four animation variables — cycle, pose parameters, encoded controllers and
every overlay element — under `!bPredictable && !IsClientCreated()` and `animTimeChanged` (`:2570`, `:2579-2587`). An
entity that never states `m_flAnimTime` never latches any of them, and a predicted one (the local player's weapons in a
POV demo) never latches at all.

A client-side-animated entity's networked cycle never reaches it: `C_BaseAnimating::PostDataUpdate` puts back
`m_flOldCycle` (`c_baseanimating.cpp:4689-4692`).

## What this project believed first, and what moved it

1. **Review 1 modelled the live draw only for a variable that had never latched since its reset** (`UnlatchedWrites`),
   and filed what happens after a latch as B886's widened half. The engine has no such distinction: the flag is the only
   state, and a latched variable settles the same way. Review 2 replaced it with one rule per variable (`LiveValue`).
2. **Review 1 gated the controllers and layers on the animation time but left the cycle and pose parameters latching on
   the packet tick**, filing the difference as its own entry. The engine has one call for all four
   (`c_baseentity.cpp:2584-2587`); review 2 made it one gate.
3. **The retained `m_flAnimTime` offset was re-decoded on every update**, against the current packet's network base, so
   after a 100-tick base rollover an untouched time moved by 100 and read as changed — a latch the engine never makes,
   since only a carried property's receive proxy runs. The decoder's own remark said "never recomputed later"; the code
   recomputed. Measured on z1800 in `docs/RISKS.md` B876 review 2.
4. **A per-frame allocation that rose after a change was read as a regression**, and review 2 "corrected" it by
   multiplying by frames and reading a fall. Both compared runs over different frames and ticks; review 3 withdrew both
   and left the measurement owed: the machine was never idle to take it.
5. **"Latched or not" was true of the engine and not of the model** (review 3, Fable). Review 2 drew the live value after
   an unlatched write only; a latch that changed nothing left a marker that sampled the history, and a spline through an
   older entry bent off the settled value (0.2, 0.6, 0.6 drew about 0.67 where the engine draws 0.6). A latch's value is
   the history's head and now draws as any live value does — B864's case, closed for the animation variables.
6. **Review 2 treated a predicted entity as one that only does not latch**; it still restored the last networked value
   each update and interpolated what it had. The var-map removal above is what the engine does (review 3).
7. **`animTimeChanged` was compared on the demo's axis**, where the stamp moves with the packet's demo-to-network offset;
   it compares `m_flAnimTime` itself, and only a carried time can change (review 3). **What the demo axis cost, measured**
   (round 4, z1800): the builds before and after the fix latch the same 15,251 updates, all 472,886 updates identical in a
   per-update dump. On the wire's axis even a gate that ignores "carried" picks those same 15,251, so no uncarried update
   ever changes the network's value (*measured, arithmetic over the dump*). The 1,629 uncarried latches, and the 15,250
   carried ones left beside them, were the demo axis alone. *Interpolated*: the one carried latch that axis lost followed
   an uncarried latch that moved the stored time onto the value the carried update then matched. The dump does not hold
   the demo-axis value, so that update is not named.
8. **A client-side-animated cycle was handed the wire's value** (review 3, item 8), and the wire's value never reaches
   the engine's drawn cycle. `PreDataUpdate` saves the client's `m_flCycle` (`c_baseanimating.cpp:4648`), and
   `PostDataUpdate` puts it back over whatever the unpack wrote, every update the flag is set (`:4689-4692`). The
   constructor starts it at 0 (`:746-747`), and `FrameAdvance` alone moves it (`:5476-5546`). A prop has no
   server-intended correction (`c_baseanimating.h:430-431`). Two consequences were read in round 4 and built in round
   4c (*read*; each pinned by a synthetic test whose expected value is worked by hand):
   - A flip to client-side keeps `m_flOldCycle`, the cycle the client held the frame before, which is the interpolated
     or live value the server-animated regime drew. It is not 0 and not the wire's. The model samples that cycle at the
     last moment below the flip's tick, which read the update before it, and runs the clock from the flip
     (`FrameAdvance`'s first interval is from the flip's `m_flAnimTime`, `:5480`). **Corrected in session 5b**: that
     `m_flAnimTime` is not the flip's — the flip's update carries none (`SendProxy_ClientSideAnimation`) and nothing on
     the client stamped it while server-animated, so the first interval runs from the last time the server sent; the
     stamp that does run each frame is `FrameAdvance`'s `:5525` (`StudioFrameAdvance` returns at once for client-side,
     `:5321-5322`, so its `:5353` is never reached). A restart in the same update resets the
     cycle after the put-back (`:5021-5028`), so such a flip seeds nothing.
   - The advance is `interval × cyclerate × m_flPlaybackRate` per frame (`:5492-5493`), with the newest received rate.
     A rate change mid-sequence bends the phase from its arrival onward. A closed form multiplying all the elapsed time
     by the current rate rewrites the phase already played: rate 1 for 10 ticks then 2 for 5 is 20 rate-weighted ticks,
     where the closed form said 30 (*arithmetic*). The track now keeps the rate's integral at each change.
9. **The keyframe store's sharing compared floats with `float.Equals`** (D217), which calls −0 and +0 equal, so a +0
   stated after a −0 read back as the −0. Round 4 fixed the float lists; round 4c the scalars, by a bit comparer compiled
   once over every float-valued property of the pose, and the layer records (*tested*). The floats inside the nested
   sprite, beam, trail, rope and gesture records still compare by the record's equality.
10. **A checkpoint trim cannot be read under the predicted schedule** (round 4c, *read*, pinned by a test with a
    control). The trim carries only the cycle, pose parameters, controllers and layers. The predicted schedule is handed
    exactly to a weapon whose variables `SetPredictable` has taken out of the var map (the same three terms: class,
    recorder's ownership, `cl_predict`), and a TF weapon is a `CBaseAnimating` with no layers (`tf_weaponbase.h:266-268`,
    `basecombatweapon_shared.h:121-123`, `econ_entity.h:35`). The control, the predicted schedule on a track still in the
    var map, does diverge after a trim (0.6 against 0.9), so the test can see one.
11. **A seek is not a timeless recompute in TF2 either** (review 4, session 5c; *decompile* of the installed
    `engine.dll`, PE stamp `0x6ac41507`). Review 4's per-frame rules — the latch `UpdateClientSideAnimation` makes every
    frame (`c_baseanimating.cpp:5141-5142`) and `FrameAdvance` at the frame's rate (`:5492-5493`) — made a cold seek
    look impossible to match without a frame model, so the question became what frames TF2 runs during
    `demo_gototick`. The answer: whole host frames. `CDemoPlayer::ReadPacket` returns NULL on every 100th call while
    skipping, so a client frame follows each chunk of at most 99 packets, and neither `_Host_RunFrame_Render` nor
    `SCR_UpdateScreen` nor `FrameStageNotify( FRAME_RENDER_START )` checks for a skip; `host_frametime` has no skip branch;
    each packet read while skipping resyncs the playback tick to the packet's. A backwards goto reloads the file and skips
    from its start, a forwards one from where playback stands. So TF2's state after a seek depends on which way the seek
    went, and the per-frame rules run at ~99-tick strides during one. The full read, with addresses: `docs/RISKS.md`
    B876, session 5c Part A. The client tick following `net_Tick` while skipping was *interpolated* here; item 13 closes it.
12. **A float tick product rounds either side of the double clock** (session 5c, *tested*, *arithmetic*). At 0.015f the
    float `tick * interval` lies below the double for about half of all ticks (103-106, 111-115, ...), and a
    client-side prop created at such a tick had played ~2e-8 s at its own creation, because the rate change noted by the
    same update read as the later start. Every stamp is now a double product, as the clock's read is.
13. **The skip's client clock, closed, and what it does to a client-side cycle** (session 5d, *disassembly/decompile* of
    the same `engine.dll`, PE stamp `0x6ac41507`). The read loop is `CL_ReadPackets` (`0x18008e4f0`) calling the
    netchannel's `ProcessPlayback` (`0x1801d2870`), which loops `ReadPacket` until it returns NULL; and each packet's
    `net_Tick` sets the client tick to that packet's tick (`CClockDriftMgr::SetServerTick`, `0x180165fa0`) whenever clock
    correction is off — which it is in a fresh game, because only `Host_NewGame` and `connect` turn on the multiplayer
    flag it needs and `disconnect` turns it off. So a skip frame's `curtime` is the last packet's tick. The part that was
    not expected: **a client-side entity's clock starts at the first FRAME after its creation, not at the creation
    tick**. The server never sends its `m_flAnimTime` (`SendProxy_ClientSideAnimation`, `baseentity.cpp:148-157`), so the
    first `FrameAdvance` finds it zero, advances nothing (`c_baseanimating.cpp:5487-5490`) and stamps that frame's time
    (`:5525`). During a skip that frame can be up to 99 packets later. A frame reset, the other way, does not restamp: the
    next frame integrates from the frame before the reset. *Reasoned from the read*; not observed in TF2, not built.
14. **The cycle rate is not `Studio_CPS`, by a unit in the last place** (session 5e, *read*, *tested* on a hand-built
    model). `GetSequenceCycleRate` is `1.0f / SequenceDuration` (`c_baseanimating.cpp:5258-5267`) and `Studio_Duration`
    is `1.0f / cps` (`bone_setup.cpp:5555-5564`): two float divisions where one value was expected. For 24 fps over 26
    frames the cps is 0.96 and the rate 0.9599999. A sequence the model lacks lasts 0.1 s (`:5604-5608`), so it plays at
    10 cycles a second — not at sequence 0's rate, which is what drawing it as sequence 0 suggests. The scene's
    per-frame advance for client-side props (stepped on the viewer's frames since this session, creation, frame reset and
    flip each started as above) still multiplies by the played sequence's `Studio_CPS`; filed in RISKS B876. *Fixed in
    sessions 5f and 5g*: props and players both advance at `GetSequenceCycleRate( hdr, GetSequence() )` of the networked
    sequence.
15. **A changetime is a float time, not a tick** (session 5g, *read*). The per-frame latch stamps `GetLastChangeTime(
    LATCH_ANIMATION_VAR )`, which is `GetAnimTime()` (`c_baseentity.cpp:5964-5977`) — the previous `FrameAdvance`'s
    `curtime` (`c_baseanimating.cpp:5525`), a frame time between two ticks. The project's one history held integer ticks;
    it now holds floats, the engine's own type, and the engine's `0.0001f` epsilon sits where the engine has it
    (`AddToHead`'s flush, `interpolatedvar.h:701`; the spline's `dt2` gate, `:851`; `TimeFixup2_Hermite`, `:1393`). On whole
    ticks each epsilon test is the old integer comparison, which is why it never showed before frames entered the history.
16. **The out-of-range sequence is played at 10 for exactly one frame** (session 5g, *read*, *tested*).
    `StandardBlendingRules` does `SetSequence( 0 )` for a sequence the model lacks (`c_baseanimating.cpp:1967-1970`), inside
    the bone setup, so `FrameAdvance` reads the wire's number only on the frame before the first `SetupBones` after it
    arrives; every later frame reads 0 until the wire sends another number.
17. **The per-frame latch makes the wire an echo** (session 5h, *read*, *arithmetic*, *tested*; the corpus check on `z1800`
    below). For a client-side-animated entity the wire never latches (no `m_flAnimTime`), so a packet only writes the live
    variable. `InterpolateServerEntities` then overwrites it if the variable is armed, and `UpdateClientSideAnimation`
    latches whatever is left (`cdll_client_int.cpp:2156`, `:2189`; `c_baseanimating.cpp:5134-5146`). So the frame a packet
    lands on a SETTLED variable draws the wire's value; the next frame, armed, interpolates an interpolation amount back
    where the history is all the old value, draws the old value and latches it; then the spline runs over a history of
    what was drawn: settled at 0.2, a write of 0.8 at 0.04 s frames with a 0.1 s amount draws 0.8, 0.425, 0.734375,
    0.494140625. The interpolation is the spline — `m_iv_flPoseParameter`, `m_iv_flEncodedController` and each overlay
    register with no `INTERPOLATE_LINEAR_ONLY` (`c_baseanimating.cpp:889-896`, `c_baseanimatingoverlay.cpp:107`) — with an
    overlay's weight linear inside it (`animationlayer.h:157-165`). **And the amount is never 0.1 s**:
    `GetInterpolationAmount` rounds to whole ticks and adds one, so at 66.7 ticks a second it is 0.12 s, and the echo's
    first frame draws the old value rather than a blend. The flex weights already ran this latch (`ActorFace`); it is now
    one implementation (`FrameLatchedArray`) for flexes and pose parameters. *Wrong first assumption*: that a write
    always reaches the drawn value; on an armed variable it never does.
18. **The cycle is latched every frame and never interpolated** (session 5i, *read*). The constructor's
    `AddBaseAnimatingInterpolatedVars` (`c_baseanimating.cpp:887-897`) registers `m_iv_flCycle` before
    `m_bClientSideAnimation` arrives, so without `EXCLUDE_AUTO_INTERPOLATE` — it would interpolate. But the first
    `PostDataUpdate` that reads the flag calls `AddToClientSideAnimationList` (`:4689-4692`), which ends in
    `UpdateRelevantInterpolatedVars` (`:6326`), and `AddVar` sees the `EXCLUDE_AUTO_INTERPOLATE` bit change, removes the
    variable and re-adds it at the TAIL of the var map (`c_baseentity.cpp:6380-6384`, `:6405-6407`) — inside the packet,
    before any frame draws. From then on `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` still latches the cycle
    every frame (its type carries the flag and no `EXCLUDE_AUTO_LATCH`, `:2822-2828`), but `Interp_Interpolate` walks only
    the first `m_nInterpolatedEntries` (`:866`, `:875`), so the drawn cycle is `FrameAdvance`'s and nothing reads that
    history. A model change re-runs the same `AddVar` with the flag still set (`c_baseanimating.cpp:1186`); the flag turned
    off re-adds it interpolated (`:6362`). *Consequence*: nothing to build — a history no reader uses is not kept here.
    *Wrong first suspicion* (5h): that the constructor's registration might stand and interpolate the cycle per frame.
19. **An overlay is a struct, so it blends field by field and never extrapolates** (session 5i, *read*, *tested*). A
    `C_AnimationLayer`'s interpolation takes the newer entry's sequence, order and prev cycle, always lerps the weight, and
    lerps or splines only the cycle (`animationlayer.h:111-170`); its extrapolation falls to the template default and copies
    the newer entry whole (`interpolatedvar.h:126-130`), where a float extrapolates. On the per-frame history the guard
    `CheckForLayerChanges` (`c_baseanimatingoverlay.cpp:207-290`) still runs after each latch, so a sequence change echoes
    through rewritten older entries: in the fixture the guard draws 0.075 where the bare spline would draw 0.35. **A
    player's latch runs too**, but its anim state writes the pose parameters between the interpolation and the latch
    (`c_tf_player.cpp:4275-4303`), so only the parameters a frame's branch does not write — a stunned player's move yaw, a
    dead one's all — show the echo (*read*, not built).
