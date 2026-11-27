# 116 — a settled variable draws what the network last wrote

*B876 review 2, 2026-11-27. Read from published source (`source-sdk-2013`) unless marked otherwise.*

## What the engine does

An interpolated variable is written by the interpolator only while its var-map entry's `m_bNeedsToInterpolate` is set:
`Interp_Interpolate` skips an entry whose flag is clear and clears it the first frame `Interpolate` reports no more
changes (`c_baseentity.cpp:861-893`). Between those moments nothing but the network writes the variable: every update's
`PreDataUpdate` restores the last networked value (`:2164-2167`, `interpolatedvar.h:682-686`) and the unpack writes what
the delta carried. **So once a variable has settled, the value drawn is that live value**, updated at each arrival,
latched or not.

Three things set the flag, and one thing that looks as if it should does not:

- `AddVar` creates every entry with it set (`c_baseentity.cpp:6406`) — at construction, and for a layer element again at
  every resize, because `ResizeAnimationLayerCallback` removes every surviving watcher and re-adds it
  (`c_baseanimatingoverlay.cpp:84-108`; `RemoveVar` deletes the map entry, `c_baseentity.cpp:6424-6441`).
- A latch whose `NoteChanged` found the value different from the history's head (`interpolatedvar.h:633-639`;
  `c_baseentity.cpp:2828-2829`). A latch of an equal value appends an entry and arms nothing.
- A clock that ran backwards re-arms everything (`:863-871`), which a forward-playing client does not hit.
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
4. **A per-frame allocation that rose after a change was read as a regression**; it was the same total spread over fewer
   frames (`docs/measurements/2026-11-27-b876-review-1-frame.md`, correction).
