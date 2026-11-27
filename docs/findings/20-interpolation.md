# 20 — How the client turns stored values into a moving picture

A demo states where things were at the moments the server sent an update. A renderer draws at
whatever moment the frame lands on, which is almost never one of those. Everything below is about
that gap, and all of it is **read from published source**.

## The storage shape is the same one we chose

`CInterpolatedVarEntryBase` in `src/game/client/interpolatedvar.h` is a value plus a `changetime`,
held in an `m_VarHistory` list. That is a keyframe, and the client keeps a history of them per
networked variable rather than a value per tick.

`COMPARE_HISTORY` compares entries by value, the same de-duplication `ScenePropTrack.Add`
performs. So this project's storage is not a departure from the engine — it arrived at the same
shape for the same reason.

> **Both halves of that paragraph turned out wrong, and it is kept for that reason.** The engine
> de-duplicates nothing: `NoteChanged` calls `AddToHead` unconditionally (`interpolatedvar.h:649`)
> and its compare only reports whether the latch differed (B382, which replaced this project's
> collapse). And the compare is not "by value" in the float sense: `COMPARE_HISTORY` and
> `NoteChanged` are both `memcmp` (`:22-23`, `:636`, **read**), so +0 and −0 differ and a NaN
> matches only its own bits — while the gate that decides whether a latch happens at all is
> `originChanged || anglesChanged || simTimeChanged` (`c_baseentity.cpp:2571-2576`, **read**), whose
> first two are `Vector::operator!=` and `QAngle::operator!=`, float `!=`s (`vector.h:663-668`,
> `:2042-2047`, **read**): at one simulation time +0 equals −0 and a NaN differs from itself. Two
> compares, two semantics; B860 reviews 28 and 29 found this project had them the other way round,
> the history compare float-equal (fixed in 28) and `ScenePropTrack.DiffersFrom` bitwise (fixed in
> 29). Review 30 found a third: the angle-lerp shortcut `if ( q1 == q2 ) return q1;`
> (`mathlib.h:663-665`, `QAngle::operator==` at `vector.h:2035-2040`, **read**) compared bits too.

**The divergence is lifetime.** The client streams, so it discards:

```cpp
RemoveOldEntries( gpGlobals->curtime - interpolation_amount - 2.0f );
```

roughly a two-second window. This project decodes the whole demo before playing any of it and
keeps everything, which is what makes reverse playback cost the same as forward — see D-notes on
playback. The engine cannot run a demo backwards for exactly this reason.

## Three quantities, three different rules

Getting any of these wrong produces motion that looks like a broken model rather than a broken
interpolator, which is why they are worth stating separately.

### Position: linear

Ordinary interpolation between the bracketing entries.

### Angles: quaternions, never per component

`mathlib.h:661`:

```cpp
// YWB:  Specialization for interpolating euler angles via quaternions...
template<> FORCEINLINE QAngle Lerp<QAngle>( float flPercent, const QAngle& q1, const QAngle& q2 )
```

It converts both angles to quaternions, slerps, and converts back. Two consequences:

- **Taking the short way round is a property of slerp, not an extra rule.** 350° to 10° passes
  through zero rather than turning 340° the other way, and nothing had to special-case it.
- **Hermite is refused outright for angles.** `lerp_functions.h:104` specialises
  `Lerp_Hermite<QAngle>` to plain interpolation with the comment *"Can't do hermite with QAngles,
  get discontinuities"*.

The conversions are `AngleQuaternion` and `QuaternionAngles` in `mathlib_base.cpp`, transcribed
rather than rederived: a QAngle is (pitch, yaw, roll) about three axes in a particular order, and a
plausible reconstruction is wrong only for some inputs — the worst kind of wrong.

`QuaternionAngles` carries Valve's own note of a singularity near pitch ±90. It is real and it is
inherent: pointing straight up, yaw and roll describe the same rotation and the split between them
is arbitrary.

### Animation cycle: looping, and only when the sequence loops

`LoopingLerp<float>` in `lerp_functions.h`:

```cpp
if ( fabs( flTo - flFrom ) >= 0.5f )
{
    if (flFrom < flTo) flFrom += 1.0f; else flTo += 1.0f;
}
float s = flTo * flPercent + flFrom * (1.0f - flPercent);
s = s - (int)(s);
if (s < 0.0f) s = s + 1.0f;
```

A cycle runs 0 to 1 and wraps. A gap of half a cycle or more means the animation **looped** rather
than jumped, so the smaller value belongs to the next repetition. Without this rule a looping model
plays forwards and then rewinds through its entire animation at every loop point.

The engine applies it conditionally — `c_baseanimating.cpp:4472`:

```cpp
m_iv_flCycle.SetLooping( IsSequenceLooping( GetSequence() ) );
```

so a one-shot animation does not wrap.

**A sequence change is a cut, not a blend.** Two animations share no timeline, so 0.9 in one and
0.1 in the next are not two points on one curve — and it is precisely the loop rule that would
otherwise fire on those unrelated numbers. The engine resets the variable instead
(`m_iv_flCycle.Reset()`).

### What the received cycle is, from the wire to the bones (B726, 2026-11-12)

**The paragraph above quoted the per-sequence flag, and the code set it to `true` for every cycle from
B382 (2026-09-09) until B726.** The quotation was right and the implementation never followed it: `ScenePropTrack` marked its cycle
history looping once, and `InterpolateCycle` blended every same-sequence pair with `LoopingLerp`, with a comment
that this "keeps the two consistent". B382 and B383 listed it as open. It was found again by asking a narrower
question — what does each consumer of the networked `m_flCycle` see — while reviewing the render-to-texture shadow's
key (B723). The answer has four parts, and this project had a different rule at three of them.

**The encoding: ten bits, and the top value is not one.** *Read:* `SendPropFloat(SENDINFO(m_flCycle),
ANIMATION_CYCLE_BITS, SPROP_CHANGES_OFTEN|SPROP_ROUNDDOWN, 0.0f, 1.0f)` (`baseanimating.cpp:226`), with
`ANIMATION_CYCLE_BITS` **10 under `TF_DLL`** and 15 for every other game (`shareddefs.h:22-26`). `SPROP_ROUNDDOWN`
lowers the high value by one step, `fHighValue - (fHighValue - fLowValue) / (1 << nBits)` (`dt_send.cpp:285-286`),
so the range sent is [0, 1023/1024] and the steps are exactly 1/1024. The server holds a finished one-shot at 1.0
(`StudioFrameAdvanceInternal`, `baseanimating.cpp:465-475`), which the encoder can only send as the top step.
*Measured* (all 15 gcor demos, `tf2demosalvage -a`, every era 2007 to live): **29,301 `m_flCycle` values, every one on
the 1/1024 grid, the largest 0.99902344 = 1023/1024 in every demo, 73 of them at that top step.** So the wire cycle
never leaves [0, 1), and a finished door or locker arrives as 0.9990234375 — which is *above* 0.999.

**The client: no proxy, and an interpolator that keeps what it computes.** *Read:* `RecvPropFloat(RECVINFO(m_flCycle))`
has no proxy (`c_baseanimating.cpp:152`) and stores a plain float (`c_baseanimating.h:596`). `Interpolate` sets the
interpolator's looping flag from the playing sequence every frame (`:4471-4472`); a looping value is blended by
`LoopingLerp`/`LoopingLerp_Hermite`, which wrap into [0, 1), and anything else by `Lerp`/`Lerp_Hermite`, after which
`Lerp_Clamp( float )` — an empty function (`lerp_functions.h:82-84`) — is all that runs. Valve's own comment above that
call names the consequence: *"There are edge cases where something like m_flCycle can get set to a really high or low
value … (the hermite blender will think it's got a really high velocity and skyrocket it off into la-la land)"*
(`interpolatedvar.h:1452-1455`). *Arithmetic:* a one-shot sampled 0, 0.9, 1023/1024 at even spacing reads 1.0496 halfway
through the last interval. **So `m_flCycle` itself can leave [0, 1], but only by interpolation, and only for a one-shot.** *Measured* through the
viewer's own path (probe `wire-cycle z1800 0 1000000 7`, after B726): of 3,167,030 one-shot samples, 9 sat at the top
step and 9 at or past one, the largest 1.003436 — the heavy sentries' build sequence splining past its end — and none at
0.999; with the old `ClampCycle` restored the same run read 28 at 0.999 and nothing at or above the top step.

**The consumers each bring it into range their own way — or not at all.** *Read:*

| consumer | rule | source |
|---|---|---|
| the shadow's `ANIMATION_CHANGED` | none — compares `GetCycle()` raw | `c_baseanimating.cpp:4485`, `:4721` |
| animation events | none — `flEventCycle = GetCycle()` | `:3566`, `:3716` |
| bones (`CalcPoseSingle`) | only outside [0, 1): loop wraps (+1 below zero), else `clamp( 0, 1 )` | `bone_setup.cpp:1977-1988` |
| IK rules (`AddDependencies`) | only outside [0, 1): loop wraps, else `clamp( 0, 0.9999 )` | `bone_setup.cpp:3276-3287` |
| a fading sequence | `ClampCycle`: loop wraps, else `clamp( 0, 0.999 )` | `c_baseanimating.cpp:1853-1854`, `:1431-1447` |
| a networked overlay layer (`m_AnimOverlay[i].m_flCycle`, received) | `ClampCycle` | `c_baseanimatingoverlay.cpp:362-364` |
| an episodic puppet's copied overlay (not TF2) | `ClampCycle` | `episodic/c_npc_puppet.cpp:146-148` |
| the interpolator's looping flag with no model | not looping — `GetSequenceFlags` returns 0 | `game/shared/animation.cpp:572-580`, `c_baseanimating.cpp:5587-5590` |

**And the client's own advances are two further rules, neither of them `ClampCycle`.** `FrameAdvance`, for a
client-animated entity, touches only a cycle outside [0, 1): a loop is truncated toward zero with no `+1` — a negative
playback rate leaves it negative — and a one-shot ends at **one** (`c_baseanimating.cpp:5533-5546`).
`C_BaseViewModel::Interpolate` clamps a negative elapsed time to zero and then touches only `dt >= 1`: a one-shot to
**0.999**, a loop by `fmod` (`c_baseviewmodel.cpp:191-208`).

**The wrong turn: `ClampCycle` is one engine function, and this project had made it the rule for every cycle.** It was
first ported for a real defect — the spawn cabinet's one-shot `open` was wrapped and played for ever — and the port was
right for the call site it came from, `MaintainSequenceTransitions`. It then became the normaliser for the received
cycle, the client advance, the viewmodel and an autolayer's target, four places with three other rules. Each difference
is small — 0.999 against 1023/1024 is 2.3e-5 of a sequence — which is why nothing looked wrong; the B723 shadow key is
what made the question exact, because the engine compares that value bit for bit.

**So `ClampCycle` IS the rule for one received cycle — an overlay layer's** — and this project's port of that site was
already right (`EntityModels.Layers.cs`). The mistake was never using `ClampCycle`; it was using it where the engine
uses something else.

**A second wrong turn, caught by review: "unknown means looping".** The first per-sequence port left a track whose model
had not been reported as looping — "what every cycle was before" — and justified it with "the engine always knows the
model". The engine does have an answer for no model, and it is the other one: `IsSequenceLooping` is
`GetSequenceFlags(...) & STUDIO_LOOPING`, and `GetSequenceFlags` returns 0 for a null header, a model with no sequences
or a sequence out of range. Keeping the old behaviour as the default was a choice dressed as caution. The same review
found the report reached only skinned models and only the first occupant of a slot; both are B726's review follow-up.

**The first-occupant gap was not about the report; it was about identity (B727).** The model set kept everything about
an entity — skeleton, transition queue, event walk, minigun barrel, face — under the entity INDEX, and rebuilt only when
the model path changed. The engine's identity is index AND serial: a new serial is a new C++ object
(`C_BaseEntity::Init( entnum, iSerialNum )`), constructed with nothing. So the newcomer with the same model — a rocket in
the slot of the last rocket — continued the old one. B726 had patched the one symptom it was looking at (the looping flag)
from the timeline's side; the structural fix carries the serial on the drawn prop and forgets the slot's state when it
changes. *Measured* on `z1800` every 11 ticks: 528 such sightings, 240 of them stickybombs, 110 medium ammo packs and 109
rockets — common, not an edge case.

**The review found where "forget it when you reach it" is too late.** The first fix forgot a slot at the entity's own
turn in the simulate loop, but a child listed before its parent asks for the parent's bones from inside that loop, so it
was lent the old occupant's skeleton first (measured on a fixture: 104 against the newcomer's 153). The forgetting now
runs over the whole list before any entity is simulated. The same test exposed an older lag nobody had filed: a skinned
child simulated before a moving parent reads last frame's parent skeleton, where the engine's `SetupBones` answers from
the parent's current state. And the identity rule reached past the model set: players (a reconnect is a new
`C_TFPlayer`), their model decals, sprite trails, ropes, rocket trails, NextBot shadow timers and the model's light
history all held per-slot state the engine keeps on the object. B727 lists each.

*Evidence classes:* the encoding and every rule above are read from published source; the range and the top-step count are
measured on the corpus; the overshoot is arithmetic. The fixes, their tests and their sabotages are B726 in
`docs/RISKS.md`.

## The interpolation amount is derived from the update rate, and a locally recorded demo differs from one that is not

`cdll_bounded_cvars.cpp:127`:

```cpp
float GetClientInterpAmount()
{
	...
	return MAX( cl_interp->GetFloat(), cl_interp_ratio->GetFloat() / pUpdateRateBounded->GetFloat() );
}
```

So the render delay is not a fixed 100 ms — it is `cl_interp_ratio / cl_updaterate`, with `cl_interp`
as a floor. A server sending fewer updates a second gets a proportionally longer delay, because the
delay exists to guarantee a *later* sample is available to interpolate towards. `GetInterpolationAmount`
then adds a server tick on top:

```cpp
return AdjustInterpolationAmount( this, TICKS_TO_TIME( TIME_TO_TICKS( GetClientInterpAmount() ) + serverTickMultiple ) );
```

`serverTickMultiple` is 2 when `IsSimulatingOnAlternateTicks()`, which is the single-player
tick-skipping case.

**The engine treats a locally recorded demo differently from one that is not, and names the distinction**
(`c_baseentity.cpp:5930`; which demos are which is unread, B861):

```cpp
// Always fully interpolate during multi-player or during demo playback, if the recorded
// demo was recorded locally.
const bool bPlayingNonLocallyRecordedDemo = bPlayingDemo && !engine->IsPlayingDemoALocallyRecordedDemo();
if ( bPlayingMultiplayer || bPlayingNonLocallyRecordedDemo )
	return AdjustInterpolationAmount( this, TICKS_TO_TIME( TIME_TO_TICKS( GetClientInterpAmount() ) + serverTickMultiple ) );
```

A **non-locally-recorded** demo — an STV recording, *interpolated*: not read (B861) — takes the full `cl_interp` path. A **locally
recorded** one — a POV, *interpolated*: what `IsPlayingDemoALocallyRecordedDemo` answers is engine code not read (B861)
— falls through to the tick-based branches below it, where anything both
animated and simulated every tick gets `TICK_INTERVAL * expandedServerTickMultiple` instead: about
one tick rather than a whole interp window.

Note the comment and the code disagree in an interesting way. The comment says "if the recorded demo
was recorded locally", while the condition fires for demos that were **not** recorded locally. The
code is what runs; recorded here because a reader checking only the comment would conclude the
opposite.

**What this means for this project.** The delay is reproduced since B267 (eight ticks at TF2's
defaults; per tick since B849), on the non-local path for every demo (B861 questions that). The *shape* of it matters when
comparing our output against what a player saw: a POV and an STV recording of the same moment may have been displayed (if the POV counts as locally recorded, B861) by
the engine with different amounts of smoothing, so neither is "what really happened". The stored
positions are the server's either way, which is what this project interpolates, and that is the
closer thing to truth.

## A model's facts arrive with the update that sets it, not when it is drawn (B870)

*Read from published source* (`c_baseentity.cpp:1775-1792`, `:2538-2620`; `c_baseanimating.cpp:1021-1189`;
`interpolatedvar.h:739-751`, `:1278-1299`, `:1310-1341`).

`m_iv_flPoseParameter` is born `MAXSTUDIOPOSEPARAM` wide — `CInterpolatedVarArray`'s constructor calls
`SetMaxCount( COUNT )` — and becomes the model's parameter count inside the update that sets the model:
`PostDataUpdate` latches, then `ValidateModelIndex` reaches `SetModelPointer`, which calls `OnNewModel` only when the
model pointer changes, and its `SetMaxCount( hdr->GetNumPoseParameters() )` wipes the history and seeds three entries
at `curtime` with the values just unpacked — but only when the count differs from the width.

**What this project did instead, and why it survived.** It learned a model's facts when the viewer first DREW it,
so the resize ran at view time, seeded from the last keyframe of the whole recording, and appended after entries that
had arrived later. It survived because `PoseBetween` returned the arrival keyframe whenever the delayed pair agreed —
and a reset's three entries always agree — so the end-of-recording seed was never drawn. Making `PoseBetween` the
engine's (`_Interpolate` copies one entry and lerps two with no compare) without moving the reset drew the end of the
recording: B860 review 31 did exactly that, and review 32 reverted it. **One shortcut was hiding a second defect; fixing
the visible one alone made the hidden one visible.**

A second casualty of the same timing, found only on the way: the cycle reset's exemption for a
`STUDIOHDR_FLAGS_STATIC_PROP` model (`c_baseanimating.cpp:4745`) was read at BUILD time from a flag set at VIEW time, so
it was always false. The build now reads the install's model facts (`IModelFacts`) when the update arrives.

### A TF weapon sets its own model before anything else in the update (B873)

*Read from published source* (`tf_weaponbase.cpp:681-701`, `:3455-3484`, `:3597-3607`; `c_basecombatweapon.cpp:125-164`;
`c_baseplayer.cpp:1919-2011`; `tf_weapon_bottle.cpp:97-98`, `:322-339`).

**The wrong turn, kept.** The first fix found `C_BaseCombatWeapon::OnDataChanged`'s `CalcOverrideModelIndex` and
concluded that a weapon's item model is set AFTER `PostDataUpdate` — so a new wire model would be what that update's parity
block read, with the item's put back afterwards — and a test pinned that order. Two reviewers (Fable, Sonnet) read one
function further: `CTFWeaponBase::PostDataUpdate` is `UpdateModelIndex(); BaseClass::PostDataUpdate( updateType );`, and
`UpdateModelIndex` `SetModelIndex`es the weapon's own model — its `m_iViewModelIndex` in first person, else
`GetWorldModelIndex()` with `SetSequence( 0 )` — which writes `m_nModelIndex` too, so `ValidateModelIndex` sets the same
model again. **The wire's model never becomes the pointer of a TF weapon**; the `OnDataChanged` override the first fix
modelled is a no-op behind it. The lesson is the one this file keeps relearning: an override found is not the override
that runs first — read the most-derived class's version of every virtual on the path.

What the corrected build does follows from four engine facts: the model is set before the latch, so the resize seeds from
the values just unpacked; `m_iCachedModelIndex` is computed at the creating update and kept, so an item or owner that
arrives later changes nothing; an unindexable name is -1, set unguarded, which is no model and so no cycle reset; and the
Caber ignores its item entirely for two hard-coded models. What the build cannot know — the watcher's camera, a SourceTV
watcher's chosen mode, the local team a disguise is judged against — is B882.

## What is deliberately not implemented

**Hermite interpolation for position.** The engine's default is `Lerp_Hermite`, which needs three
points. This project interpolates linearly.

It is a real gap and it is recorded as one rather than described as parity. Two things make it a
small one: Valve falls back to linear for angles by its own choice, and exposes
`INTERPOLATE_LINEAR_ONLY` as a supported mode for everything else — so linear is a shape the engine
also produces. The visible difference is smoothness through a direction change, most noticeable on
something fast and curving, which in TF2 means projectiles.

**`cl_interp` as a concept — a wrong conclusion, kept because it was confidently held.** This section
once said the delay need not be reproduced: the client renders *in the past* so it always has a later
keyframe to interpolate towards, this project has the whole demo in hand, so "there is nothing to
delay for", and the engine's delay is "a consequence of streaming, not a property of correct
playback". That was wrong for a parity viewer: what the engine DRAWS is the delayed pose, so drawing
the present puts every entity where TF2 never showed it. B267 reproduced the delay (eight ticks at
TF2's defaults), and B849 made it follow the server's bounds tick by tick (findings 115).
