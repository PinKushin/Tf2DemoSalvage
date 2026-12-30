# 09 — What Valve's own code says

The wire format is one subject; **how Valve's engine and game code actually behave** is another,
and it is the more interesting one. Several things this parser had to get right are not properties
of "the format" at all — they are properties of a specific implementation, visible only by reading
it.

Every claim here is from **published source** (`ValveSoftware/source-sdk-2013`) unless marked
otherwise. That distinction matters legally and practically; see `CLAUDE.md`.

## What the SDK actually contains, and what it does not

A recurring waste of time is reaching for the SDK expecting the demo parser. It is not there.

| In the SDK | Not in the SDK |
|---|---|
| Game client/server DLL source (`game/client`, `game/server`, `game/shared`) | `engine.dll` — the demo reader, netcode, entity delta engine |
| `tier0`/`tier1` utilities, including **`bitbuf.cpp` — the bit reader/writer itself** | `materialsystem`, the renderer |
| `mathlib`, format headers (`bspfile.h`, `studio.h`, `coordsize.h`) | The `.dem` container **code** |
| Map/model compilers (`vbsp`, `vrad`, `studiomdl`) | SourceTV's relay implementation |
| **`materialsystem/stdshaders` — 1,192 files of shader source** | the material system's own runtime |
| **`public/demofile/demoformat.h` — the header struct and `dem_*` list** | |
| **`public/haptics` — user-message registrations, with sizes** | |

So: **user message layouts are readable** (they live in game code), **bit-level primitives are
readable** (`tier1`), and **the entity-delta engine is not**. That split explains why this project's
user-message work is transcription while its `svc_PacketEntities` work had to be inferred.

> **Amended 2026-08-16, after five wrong absence claims traced back to this kind of summary.**
>
> The right-hand column was too coarse in three places, and each cost real work:
>
> - **`materialsystem` was listed as absent.** `materialsystem/stdshaders` holds **1,192 files** of
>   published shader source — enough to settle `$modblend` and to derive the 489-parameter
>   conformance denominator. Only the runtime is missing.
> - **"The `.dem` container code"** is right about the code and was read as covering the format.
>   `public/demofile/demoformat.h` declares `demoheader_t`, `DEMO_HEADER_ID` and every `dem_*`
>   command.
> - **Nothing pointed at `public/`.** The haptics user messages live there, and a search scoped to
>   TF2's game directory concluded the SDK said nothing about them.
>
> **A "what is not available" table is exactly the artefact that stops people looking**, so its rows
> have to be as narrow as the evidence. "The material system's runtime" and "`materialsystem`" differ
> by 1,192 files. See `an-empty-search-needs-a-control`.

`bf_write`/`bf_read` being public is worth stating loudly, because it removes any reason to
disassemble for bit-level questions: `src/tier1/bitbuf.cpp` and `public/tier1/bitbuf.h`.

## The writer gives up mid-message — it never truncates a field

The single most consequential engine behaviour found, and the answer to a mystery that cost real
effort: some entity snapshots re-encoded *longer* than the original, and some deletion lists ended
without their terminator.

`bf_write` does not write a partial field when the buffer is full. It **abandons the write
entirely**:

```cpp
inline void bf_write::WriteOneBit(int nValue)
{
	if( m_iCurBit >= m_nDataBits )
	{
		SetOverflowFlag();
		CallErrorHandler( BITBUFERROR_BUFFER_OVERRUN, GetDebugName() );
		return;                       // nothing written, m_iCurBit unchanged
	}
	WriteOneBitNoCheck( nValue );
}
```

`CheckForOverflow` behaves the same way for multi-bit writes. Once the flag is set every
subsequent write returns immediately, so the message simply *stops*, mid-structure, with no
marker.

**Consequences for any parser:**

- A message can end without the terminator its format requires. That is not corruption and not a
  parser bug — it is what the engine emits under pressure. A decoder must treat "ran out of stated
  length" as a legitimate end of list, not as an error.
- The remaining bits are whatever they were; there is no partial field to misread, which is the
  one mercy here.
- **A faithful re-encoder must reproduce the giving-up, not just the data.** Writing the
  terminator that the original omitted produces a longer, "more correct" message that no longer
  matches the bytes Valve wrote.

Corroborated independently: the same shape was visible in `engine.dll` (via Ghidra, output kept
outside every repository) as a check that consumed the remaining bits and set an overflow flag
rather than writing the field. The published header is the citable source; the disassembly only
confirmed the engine's inlined variant does the same thing.

## `proto_version.h` enumerates the boundaries

Valve ships the list of protocol changes. Each constant names **the last build *without* the
change** — an off-by-one that inverts the meaning if misread:

```c
#define PROTOCOL_VERSION_14   14   // create string table with compression flag
#define PROTOCOL_VERSION_17   17   // MD5 in map version
#define PROTOCOL_VERSION_22   22   // sound index bits
#define PROTOCOL_VERSION_23   23   // varint lengths
```

This is why this project's protocol tests read `protocol > Constant` rather than `>=`. It also
means several era rules could be written *before* any demo from that era existed — and two of them
were later confirmed by demos that had never run through them. See
[06-protocol-eras.md](06-protocol-eras.md).

Note the header is not complete: the absence of `dem_stringtables` at protocol 14 is a real era
difference that `proto_version.h` does not mention at all.

## TF2 inherited HL2's messages, including fields it stopped reading

`Damage` is the clearest case. TF2's HUD reads the damage amount, then:

```cpp
msg.ReadLong();   // read and ignored
```

Tempting to call that padding. It is not — the server writes `info.GetDamageType()`, the live
`DMG_` flag set. **HL2's client used it** to choose which damage icon to draw; TF2's stopped, and
the server never stopped sending it.

The lesson generalises: **"the game ignores this field" is a statement about the reader, not about
the data.** You have to read the writer to know whether a field carries information.

And the opposite case exists in the same layer. `ResetHUD`'s reader takes *nothing at all*, yet
the message occupies 8 bits, because `player.cpp` writes `WRITE_BYTE( 0 )` — a literal placeholder
so the body is non-empty. Same symptom from the reader's side, opposite truth.

## Valve's own readers enforce exact consumption

This project independently arrived at the rule that a layout must consume its body exactly, and
refuses to report fields otherwise. Valve does the same, and says why:

```cpp
// sanity check: the message should contain exactly the # of bytes we expect based on the bit field
Assert( !msg.IsOverflowed() );
Assert( 0 == msg.GetNumBytesLeft() );
// if byte count isn't correct, bail out and don't use this data, rather than risk polluting
// player stats with garbage
```

— `CTFStatPanel::MsgFunc_PlayerStatsUpdate`. Worth noting because exact consumption is often
argued against as pedantry. It is the game's own standard.

## Dead code that tells you the format's history

`PlayerStatsUpdate` reads one 32-bit value per set bit of a 32-bit field, guarded by
`while ( iSendBits > 0 && iStat <= TFSTAT_LAST )`. In the 2013 SDK `TFStatType_t` runs to 44, so
bit 31 selects stat 32 and **stats 33 through 44 cannot be sent through this message at all**. The
guard is unreachable.

It was not always. The guard bites when the stat table is *shorter* than 32 entries — which is
what an earlier build looks like. **A dead guard is a fossil of the era when it was live**, and
noticing that is a cheap way to date a structure without a specimen.

## Clamps at the writer are format facts

```cpp
WRITE_SHORT( clamp( (int)info.GetDamage(), 0, 32000 ) );
```

The field is 16 bits and the game clamps it to 0–32000 before writing. So a decoded damage of
40,000 is not a big hit, it is a misparse — and the largest real single hit in TF2 is around 450.
Reading the writer gives you a **validity range for free**, which is what makes plausibility checks
sharp rather than arbitrary.

## Coordinate encoding is two constants

`public/coordsize.h`:

```c
#define COORD_INTEGER_BITS      14
#define COORD_FRACTIONAL_BITS    5
```

Everything about `ReadBitCoord` follows from those: two presence bits, a sign bit if either is set,
then up to 14 integer bits and 5 fractional. A full axis is 22 bits, integer-only is 17, fraction-
only is 8, absent is 2. **Those four numbers do more work in this project than any other constant**
— they are what let message layouts be identified from body lengths alone, before reading a byte.
See [05-user-messages.md](05-user-messages.md) for the worked example.

## Read the writer, not the reader

The standing rule that came out of all of the above.

A reader tells you what one client did with the bytes. A **writer states intent**: which fields
exist, in what order, under what condition, clamped to what range. The two disagree exactly where
it matters most — vestigial fields, placeholder bytes, clamps, and conditions the corpus never
exercises.

Where both are available, read both, and treat the writer as authoritative. Where only the reader
is available — as for `engine.dll` — expect to be missing the intent, and lean harder on
arithmetic and on the corpus.

## `VoiceMask` grew twice, and the size is a dated proxy for `MAX_PLAYERS`

Read from the registration calls in the shipped clients (see [05](05-user-messages.md)). Valve
registers each user message with a byte size, and `VoiceMask` writes `VOICE_MAX_PLAYERS_DW`
dword *pairs* — an audible mask and a server-banned mask — followed by one byte for the server
mod enable flag. So `size = 8 × dwords + 1`, and the size inverts to a player ceiling:

| build | registered size | dword pairs | implied `VOICE_MAX_PLAYERS` |
|---|---|---|---|
| 2007 launch, 2008 | **9** | 1 | 32 |
| 2009 | **17** | 2 | 64 |
| 2011, 2013, 2026 | **33** | 4 | 128 (101 rounds to 4) |

The 2007 **client and server** DLLs agree on 9 independently, which is the control — two
separately compiled binaries from one build.

Two things worth keeping. First, this is a Valve internal constant dated by measurement, which is
the sort of thing no changelog records. Second, it is a live decoding hazard: this project sizes
`VoiceMask` at 33 bytes, so a launch-era one is a quarter of the expected width. It fails safely
only because the reader demands *exact* consumption — under a `<=` check it would have read
sixteen fabricated dwords of mute state and reported them as fact. That rule was adopted for
`Damage` at protocol 14 and paid off again here, on a message and an era nobody was looking at.

## What is *not* knowable from the SDK

Worth listing so the next investigation does not start here:

- The container format. No `.dem` code ships.
- `svc_PacketEntities` delta semantics, the entity baseline mechanism, the deletion list.
- SendTable **flattening order** — this project's version of it was wrong and was corrected by
  differential comparison against `demostf/parser`, not by reading anything.
- SourceTV's relay behaviour, and therefore how far a relayed recording may diverge from what a
  player saw.

**One item came off this list on 2026-08-11: the pre-2013 user message tables.** They are not in
any SDK — the 2009 SDK ships no TF2 game code, and the sdk2013 drop describes a build years later
than its name. They are, however, plainly readable in every shipped `client.dll`, because
`usermessages->Register("Name", size)` compiles to a push of the size then a push of the name, so
the table is a literal sequence in `.text`. Six eras were read that way, and the result named
every previously-unnamed id in the corpus.

**The general point: "not in the source" is not "not knowable".** The distinction that matters is
between something Valve never wrote down and something Valve never *published*. The second is
still sitting in the binary, in order, with its constants attached.

## `entitygroundcontact` is guarded by different macros on each side of the wire (2026-08-11)

Found while reading `game/shared/usercmd.cpp` for the `dem_usercmd` layout ([01](01-container.md)).
The last field of a user command is an optional list of ground contacts, and it is conditional:

```cpp
// in WriteUsercmd
#if defined( HL2_CLIENT_DLL )
	if ( to->entitygroundcontact.Count() != 0 ) { ... }
#endif

// in ReadUsercmd
#if defined( HL2_DLL )
	if ( buf->ReadOneBit() ) { ... }
#endif
```

**Two halves of one wire format, gated on two different macros.** `HL2_CLIENT_DLL` and `HL2_DLL`
are the client and server sides of the same game, so any configuration defining exactly one of them
writes a command the other cannot read — and it fails silently, because the desynchronisation is a
single presence bit at the end of a message with no terminator and no checksum.

TF2 defines neither, so its commands simply stop after the mouse deltas and this never fires. That
is *why* it survives: the bug is unreachable in the configuration anyone ships, which is exactly
the condition under which a mismatch like this never gets found.

Same category as the vestigial protocol floor in [01](01-container.md) and the misspelled format
string beside it: **the parts of Valve's code nobody executes are where the interesting things
are still sitting.**

## `random_seed` is derived, not transmitted (2026-08-11)

A smaller one from the same file, and worth stating because it looks like a missing field. `CUserCmd`
has a `random_seed` used to keep client and server prediction of spread and recoil in step, and it
never goes on the wire. `ReadUsercmd` computes it:

```cpp
move->random_seed = MD5_PseudoRandom( move->command_number ) & 0x7fffffff;
```

So it is a pure function of a field already present. A parser reporting it is not reading anything
out of the file — which is why this project does not report it, rather than deriving a number and
presenting it alongside measured ones. *Sourced.*

## `model_player_per_class` is two different keys wearing one name

A cosmetic's model is looked up per class, and the schema block that says so has **two forms**. The
obvious one is a map:

```
"model_player_per_class"
{
    "scout" "models/player/items/scout/hat_scout.mdl"
    "spy"   "models/player/items/spy/hat_spy.mdl"
}
```

The other is a single pattern, and it is by far the more common — **5,518 occurrences in the shipped
`items_game.txt` against a few hundred of the map form**:

```
"model_player_per_class"
{
    "basename"	"models/player/items/%s/%s_cap.mdl"
}
```

`InitPerClassStringArray` (`tf_item_schema.cpp:489`) resolves both at load, per class, explicit entry
first:

```cpp
CUtlString strClassString( pPerClassData->GetString( ClassUsabilityStrings[i], NULL ) );
if ( !strClassString.IsEmpty() )   ... use it
else if ( pszBaseName )            fmtStr.sprintf( pszBaseName, name, name, name );
```

*Read from published source.*

**Three details that are not guessable from the schema file**, and each one is the difference
between a model and nothing:

- **The name is supplied three times to one `sprintf`.** A pattern may therefore carry up to three
  `%s`; the shipped file uses one or two. A fourth would read adjacent stack in the engine.
- **The demoman is `demo`, and Valve's source apologises for it in a comment**: *"the vast majority
  of his models are whatever_demo.mdl. The RIGHT fix would be to … change all the model and content
  files"*, followed by `if ( i == TF_CLASS_DEMOMAN ) fmtStr.sprintf( pszBaseName, "demo", "demo",
  "demo" )` (`:519`). The schema says `demoman` everywhere else, including in the same block's
  explicit entries. A faithful substitution that used the schema's own word names a file that does
  not exist for every demoman cosmetic in the game, and a missing file looks exactly like a missing
  entry.
- **Slot zero is a copy, not an absence.** Each iteration ends with
  `if ( outputArray[0] == NULL ) outputArray[0] = outputArray[i]` (`:541`), so `TF_CLASS_UNDEFINED`
  answers with whichever class resolved first, and `CEconItemView::GetPlayerDisplayModel` returns it
  before it ever reaches `model_player` (`econ_item_view.cpp:962`). An item with a per-class block
  and no base model is therefore *still* drawable when the class is unknown — which matters here,
  because a prop whose owner is not a player the current moment knows about has no class to offer.

**What it cost us.** This project read the map form and stored `basename` as a class name, so it sat
in the table under a class nobody plays and was never looked up. Measured on a real match afterwards:
**48 of 252 distinct (item, class) pairs resolved to no model at all, and every one was a cosmetic**.
After the fix, two — both item 241, the Duel MiniGame, an action-slot tool whose `model_player` is
literally `""` in the schema and which has no model to draw. *Measured on the corpus.*

**The shape of the mistake is worth more than the mistake.** One key, two forms, one of them read —
and the half that was missing failed silently, because a cosmetic that names no model and a cosmetic
whose name was never parsed are the same empty string by the time anything downstream sees it. The
same shape has now appeared three times in a fortnight: a weapon's model read from the wire but not
from its item, a disguise's body honoured but not its gear, and this.

## `CL_CopyNewEntity` — what an entity entering the PVS is decoded against

*Evidence class: read from a decompilation of `engine.dll` (TF2, x64, May 2026 build). The SDK ships
no engine networking, so this is the only source; the function names come from the binary's own
assert strings, which Valve left in.*

The client has **three** paths for an entity in `svc_PacketEntities`, and their names survive in the
binary: `CL_CopyNewEntity` (entering the visible set), `CL_CopyExistingEntity` (an ordinary delta),
and `CL_PreserveExistingEntity`. Only the middle one is a delta against what the client is holding.

`CL_CopyNewEntity` chooses a buffer to decode FROM — the binary names it `CL_CopyNewEntity->fromBuf`
— and never uses the entity's current state:

```c
if ( !asDelta
     || (stored = LookupEntityBaseline( table, baselineIndex, entityIndex )) == NULL
     || stored->classId != thisClass )
{
    if ( !GetClassBaseline( classId, &data, &bytes ) )
        Error( "CL_CopyNewEntity: GetClassBaseline(%d) failed." );   // fatal
    bits = bytes * 8;
}
else
{
    data = stored->data;
    bits = stored->bits & 0x7fffffff;
}
```

**Three things follow, and the third is the one that resolves an argument this project had with
itself.**

1. **An entering entity is REPLACED, not merged into.** Whatever the baseline and the update do not
   between them state is at the baseline's value, not at what the reader last accumulated.
   **Corrected 2026-11-27 (B880 review 6, read):** true only for what the baseline states. A same-serial
   enter keeps the client object, and the decode (`RecvTable_Decode`, `FUN_18018a080` in the build with PE
   stamp `0x6A0CF620`) reads property indices from its buffer and writes only those — once for the
   baseline and once for the wire, or once for their merge when the enter updates the stored baseline. A
   field NEITHER states keeps the value the object held. Replaced is the reading for a field the baseline
   carries; for one it omits, it is merged into. Whether real baselines omit fields is B895.
   **Settled 2026-11-27 (B880 review 7), on the installed build** (PE stamp `0x6AC41507`: `CL_CopyNewEntity` is
   `FUN_180088f40`, `RecvTable_Decode` `FUN_18018b740`, `GetClassBaseline` `FUN_1800696d0`): the same structure, and no
   zeroing pass anywhere on the path. And they do omit fields, *measured*: 94 of `z1800`'s 109 class baselines leave a
   property unstated — the ones a send proxy withholds, `m_flCycle` and `m_flAnimTime` on a client-side-animated entity,
   `m_PredictableID` — so a re-entry keeps those at whatever the client object holds. **The wrong turn, kept — twice:**
   B245 read the bonesaw's re-entries keeping `m_iState` ACTIVE as proof that an `Enter` forgets. Review 7 then blamed
   a missing buffer (B896): the `reentry-fields` probe found no `instancebaseline` entry for `CTFBonesaw`, and the
   reader was taught to forget wherever it "lacked" one. **Review 8 found the probe was the thing missing it**: it
   walked packets and signons and skipped the `dem_stringtables` block, where a recording begun mid-match carries most
   of its baselines (B452) — and which the timeline had read all along. Through the timeline's route, *measured*, the
   recording holds 107 of 363 class baselines, `CTFBonesaw`'s among them, no `Enter` lacks one, and the bonesaw's
   baseline states `m_iState 1` (carried) on 17 of its 22 re-entries (the wire states it on 4, a baseline 2 on 1). So
   the engine keeps the object and the baseline holsters the weapon; nothing forgets. Each wrong turn had a plausible
   mechanism and a measurement to match. The tell both times was the same: an instrument that did not run the
   production route, believed for an absence without a control — asked for `CTFPlayer`'s baseline, which B452 had
   already proved lives only in the block, the review-7 probe would have come back empty too.
2. **The per-entity baseline is preferred, and it is checked against the class.** That is
   `EntityBaselineSlots.For(slot, entityIndex, classId, isDelta)` line for line — including the
   delta condition, which exists because a full snapshot is the server saying "forget what you had".
3. **The class baseline is a FALLBACK, and missing one is fatal only on that path.** So a class with
   no `instancebaseline` entry is not a contradiction: its entities can enter for ever, provided the
   snapshot is a delta and the per-entity slot holds them. ~~Measured on `tf2-2026-pub-pov-clean`,
   which the game plays: 363 classes, 68 with a class baseline, and `CWeaponMedigun` and
   `CTFBonesaw` among the ones without.~~ **Wrong (B880 review 8):** that count skipped the
   `dem_stringtables` block; with it, 107 of 363 at the end, `CTFBonesaw`'s among them, and no
   `Enter` on the recording decodes without one — so the "not a contradiction" case is not met there.

`GetClassBaseline` itself is `GetDynamicBaseline` in the binary. It formats the class id as a
decimal string, looks that up in the `instancebaseline` table, and on a miss dumps every entry to
`DevMsg` before `Error( "GetDynamicBaseline: FindStringIndex(%s-%s) failed." )`. It does **not**
synthesise an empty baseline — which was the reading this project needed to rule out, because under
it an absent entry would have meant "all defaults" and a very different fix.

The class id as the entry's TEXT confirms `BaselineBuilder`'s rule from the other side: the engine
writes `snprintf( name, 64, "%d", classId )` and looks it up by that name.

**Three more things `CL_CopyNewEntity` says, read 2026-11-27 for B880 review 9** (installed engine.dll x64, PE stamp
`0x6AC41507` read at `0x180000140`, Ghidra project `tf2enginex64-1007`; `FUN_180088f40`), each against a reading this
project had:

- **The buffer it decodes FROM is not checked.** It calls `RecvTable_Decode` (`FUN_18018b740`) on the chosen baseline
  and discards the result, then decodes the wire. `RecvTable_Decode` reads the continuation flag and the index's six bits
  as one seven-bit read and ends the list when fewer than seven bits remain; a property read that runs past the end is
  `bf_read`'s 0 with the cursor at the end (`bitbuf.h:766-773`). So a cut baseline is decoded as far as it goes, and the
  property it was cut in reads as 0 — no error, no abandoned entity. Review 8 had read the overflow return and concluded
  "a failed decode stops the entity"; the caller says otherwise, and `EntityDecoder.Baseline` now reads a baseline with a
  `bf_read`-faithful reader rather than throwing out of the whole timeline build.
- **A missing buffer is fatal** — `Error( "CL_CopyNewEntity: GetClassBaseline(%d) failed." )` followed by a trap, after
  the per-entity slot (delta packet, class matching) was not there. The viewer cannot crash the way the game does, so
  `EntityStateTable.Apply` refuses that entity, counts it and logs it; on every recording read it has never fired.
- **The changed-tests compare the TIMES, and the change stamp is the time itself.** `PostDataUpdate`
  (`c_baseentity.cpp:2570-2590`) latches on `m_flAnimTime != m_flOldAnimTime` and on origin, angles or
  `m_flSimulationTime` changing, and `OnLatchInterpolatedVariables` stamps the history with `GetLastChangeTime`
  (`:5964-5991`): the animation time as it is, the simulation time unless it is 0, then `curtime`. A time an update
  omits is kept as decoded (review 8), and since a server encodes an old time as 0 and never resends it
  (`SendProxy_SimulationTime`, `baseentity.cpp:132-146`), the kept time can be far behind. This project places a time on
  the demo's clock, so the place has to be fixed at the write: recomputed per packet as `demoTick - (serverTick - time)`
  it moved whenever the two clocks drifted — a POV packet is stamped on arrival (finding 106) — and on
  `tf2-2026-pub-pov-clean` 147,391 updates latched with nothing moved and the time unchanged, *measured* (the r8 code
  instrumented in a scratch copy, through production's `ScenePropTrack.Add`). A client-side-animated entity's anim time
  is the client's own (`UpdateClientSideAnimation` latches every frame at `GetAnimTime()`, then `FrameAdvance` sets it
  to `curtime`, `c_baseanimating.cpp:5134-5146`, `:5525`), so for those the networked one is never the clock.

## A virtual's overrides are where the behaviour is — and some of them are dead

**Reading an engine function to its closing brace can tell you nothing about what the game does.**
`C_BaseAnimating::StandardBlendingRules` is a complete, sensible pose pipeline; everything TF2's
minigun does happens in an override that runs *after* `BaseClass::` returns
(`tf_weapon_minigun.cpp:1068`). Seven live overrides exist. Two of them exist purely to turn a
barrel bone the animation does not turn.

**Three of the seven are dead, in three different ways**, and each reads as a feature from the call
site:

| override | why it does nothing |
|---|---|
| `C_AI_BaseHumanoid` (`c_ai_basehumanoid.cpp:77`) | the **whole file** is wrapped `#if 0` … `#endif` (lines 13, 169) |
| `C_BaseFlex` (`c_baseflex.cpp:227`) | its entire body after `BaseClass::` is inside `#ifdef HL2_CLIENT_DLL` |
| `C_NPC_Hydra` (`c_npc_hydra.cpp:148`) | four parameters against the base's five — it does not override anything |

**`ChildLayerBlend` is the sharpest of them**, because it is called unconditionally from
`StandardBlendingRules` (`c_baseanimating.cpp:2005`) and its body opens with a bare `return;`
(`:1909`). Thirty-five lines of bone-merge follow, unreachable. A reader who quoted the call and not
the body would implement a whole child-merge pass the engine has never run.

## Valve's commented-out alternative uses a different axis from its live code

`CTFMinigun::StandardBlendingRules` sets the barrel bone with
`AngleQuaternion( RadianEuler( 0, 0, m_flBarrelAngle ), q[m_iBarrelBone] )` — the third component,
which `AngleQuaternion` reads into the YAW terms (`mathlib_base.cpp:2039`).

Directly above it sits a commented-out block, guarded by *"Weapon happens to be aligned to (0,0,0) /
If that changes, use this code block instead"*:

```cpp
RadianEuler a;
QuaternionAngles( q[iBarrelBone], a );
a.x = m_flBarrelAngle;
AngleQuaternion( a, q[iBarrelBone] );
```

**`a.x` is ROLL.** The live code and its own documented alternative rotate about different axes, so
the comment is a sketch of the general shape rather than an equivalent — and a reader who took the
commented version as authoritative, on the reasonable grounds that it is the more general one, would
spin the barrel about the wrong axis and have Valve's own text to point at.

**The axis costs two hops to establish at all**, which is why this is worth writing down:
`RadianEuler`'s members are `x, y, z` in declaration order (`vector.h:1692`), and only
`AngleQuaternion`'s body says which of those is yaw. Its X360 branch carries the warning outright —
*"the ordering here is different … because p, y, r are not in the same locations in QAngle +
RadianEuler"*.

### Correction, same day: the ROLL is the v_model era, and both live paths use yaw

The section above called Valve's commented-out `a.x` "a sketch of the general shape". That is
incomplete, and reading the fourth override settles it: **`a.x` is what the OLD v_model path uses**,
and it is still in the tree at `tf_viewmodel.cpp:333`.

Five paths write a weapon barrel, and only four are live:

| path | bone | axis | write style | bone mask |
|---|---|---|---|---|
| minigun, world (`tf_weapon_minigun.cpp:1068`) | `barrel` | **z** | flat assign | no |
| minigun, viewmodel attachment (`:1343`) | `barrel` | **z** | read-modify-write | **yes** |
| minigun, viewmodel arms (`tf_viewmodel.cpp:313`) | `v_minigun_barrel` | **x** | read-modify-write | yes |
| grenade launcher, world (`tf_weapon_grenadelauncher.cpp:610`) | `procedural_chamber` | **z** | flat assign | no |
| grenade launcher, viewmodel attachment (`:683`) | `procedural_chamber` | **z** | read-modify-write | yes |

**The third row is dead on a modern install**, and measuring said so rather than reasoning:
`CTFViewModel::StandardBlendingRules` poses the VIEWMODEL entity, which every demo checked resolves
to `c_*_arms.mdl` — `c_soldier_arms`, `c_sniper_arms`. Those carry no bone called
`v_minigun_barrel`; the one that does is `v_minigun_heavy.mdl`, still shipped, with the bone at
index 2 of 18. The weapon itself is a separate `C_ViewmodelAttachmentModel` posed through
`ViewModelAttachmentBlending`, which is row two.

**So the axis is `z` on every live path**, and the commented-out block in the world file is a paste
from the era when it was `x`. A reader who took it as the more general form — which is exactly what
its guarding comment invites — would inherit a dead convention.

**Two write styles, split by which model is being posed.** The world paths assign the whole
quaternion and check no mask; the viewmodel-attachment paths read the existing angles, replace one
component, and are wrapped in `if ( hdr->boneFlags( iBarrelBone ) & boneMask )`. The two agree only
while the animation leaves the other two components at zero on that bone.

## A player's animation plays at rate 1, and the function that would scale it is dead

`CMultiPlayerAnimState::CalcMovementPlaybackRate` (`multiplayer_animstate.cpp:1070`) computes
`clamp( speed / maxGroundSpeed, 0.01, 10 )` — the obvious way to keep a run cycle in step with how
fast a player is actually moving. **Nothing in TF2's hierarchy calls it.**

- **`CMultiPlayerAnimState` is `DECLARE_CLASS_NOBASE`** (`multiplayer_animstate.h:172`). It does not
  derive from `CBasePlayerAnimState`, so the four call sites in `base_playeranimstate.cpp` (`:452`,
  `:550`, `:652`, `:683`) belong to a separate hierarchy that TF2 never instantiates.
  `CTFPlayerAnimState : public CMultiPlayerAnimState` (`tf_playeranimstate.h:25`) inherits the dead
  copy, not the live one.
- **Zero call sites** across `game/shared/Multiplayer`, `game/shared/tf` and `game/client/tf`.
- **Its own body carries a commented-out call** to `GetInterpolatedGroundSpeed()` (`:1077`), whose
  only other appearance is inside `DebugShowAnimState` (`:2069`). The helper exists to print.

**What TF2 does instead is set the rate to one, explicitly**, in both animstates and only for the
local player: `GetBasePlayer()->SetPlaybackRate( 1.0f )` (`multiplayer_animstate.cpp:1366`,
`tf_playeranimstate.cpp:506`). For a remote player nothing sets it at all. The speed matching is
done by the movement blend's pose parameters, not by the clock.

**Measured on the wire, which is what makes this actionable rather than interesting:** across 60,000
expanded snapshots of `tf2-2026-pub-pov-cheater`, **no `CTFPlayer` entity sends `m_flPlaybackRate`
at all**. The classes that do are `CDynamicProp` (4,508 sends, mostly 0 — a stopped prop),
`CBaseAnimating` (1,171 at 1), and `CTFViewModel` — which sends **1.313**, a genuinely non-unit
rate. That is the minigun's spin-up scaling: `SetPlaybackRate( TF_MINIGUN_SPINUP_TIME /
flSpinTimeMultiplier )` (`tf_weapon_minigun.cpp:266`), and it is read through
`ViewmodelPlaybackRate` already.

So a player defaulting to rate 1 is not a gap: it is what the engine leaves it at, confirmed from
both directions.

## The muzzle flash model is written for one weapon, and that weapon never flashes

`CTFWeaponBase::CreateMuzzleFlashEffects` (`tf_weaponbase.cpp:3113`) can start three things. One of
them is `C_MuzzleFlashModel` (`tf_fx_muzzleflash.cpp:198`), a model parented to the `muzzle`
attachment. It holds cycle 0 for 0.2 s, then every 0.075 s it steps its cycle by ±0.2–0.4 and rolls
to a random angle. The model comes from the weapon script's `MuzzleFlashModel` key. This was filed as
unbuilt, with the note that no weapon on the f12 demo named one.

**Read from the shipped data instead** (evidence class: shipped data, then published source). The
`weapon-script` probe over all 108 weapon ids finds the key in exactly one script,
`TF_WEAPON_MEDIGUN`, which names `models/effects/sentry1_muzzle/sentry1_muzzle.mdl` for 0.1 s. That is
the sentry's flash, apparently copied into the medigun's script.

**A medigun never reaches it.** A weapon flashes when its `m_nMuzzleFlashParity` changes. Two places
raise the parity, directly or through the player:

- `CTFWeaponBaseGun::DoFireEffects` (`tf_weaponbase_gun.cpp:1014`). `CWeaponMedigun::PrimaryAttack`
  (`tf_weapon_medigun.cpp:1752`) replaces the gun's fire path and never calls it.
- `CTFWeaponBase::Materialize` (`tf_weaponbase.cpp:2935`), when a respawning world weapon reappears.
  TF maps do not place respawning weapons.

So the only script that names a flash model belongs to a weapon whose parity never moves. The
correct implementation is none, and the item leaves the list of gaps for the same reason `$modblend`
did (`12-shader-parity.md`).

## A sequence's IK lock ignores its own solver's verdict (2026-10-31, B622)

`CIKContext::SolveLock` (`bone_setup.cpp:4402-4451`) calls `Studio_SolveIK` and **discards the
return** (`:4431-4438`). It then reads the foot's position with `MatrixPosition`, puts the captured
rotation on it with `QuaternionMatrix` (`:4441-4442`), and rebuilds all three bones with `SolveBone`
(`:4446`, `:4449`, `:4450`), slerping the foot by `flLocalQWeight` (`:4447`). Read from published
source.

**This is not house style. The function beside it does the opposite.** `SolveDependencies` gates on
the same call: `if (Studio_SolveIK(pchain, pChainResult->pos, boneToWorld ))` (`:4211`). The one
ungated call in that function (`:4252`, "force angle (bad?)") sits inside `#if 0` (`:4236-4263`). So
the engine had both behaviours available, and only the lock path ignores the verdict.

**Why ignoring the verdict is safe there: a failed solve writes nothing.** Both overloads return
before touching a matrix. The no-direction one returns at `:2735` when the leg is too straight
(`l3 > (l1 + l2) * 0.9998`, `KNEEMAX_EPSILON`, "about 1 degree"). The seven-argument one writes only
inside `if (ik.solve(...))`, and its `else` holds nothing but commented-out debug lines
(`:2859-2867`). So on failure, the slam lands on the foot where the SEQUENCE left it, and the foot
takes the captured orientation without being moved. Every TF2 lock has `flLocalQWeight` 0 (B310), so
the captured orientation is kept.

**What we believed first:** our `IkLocks.Solve` had `if (!SolveChain(...)) continue;`. That read the
solver's `bool` as "nothing to do", the way `SolveDependencies` does. It looks like the natural
reading, and it is the wrong one for this caller. Fixed by taking the return as a value and not as a
gate. `Applied` still counts only solves that succeeded.

**How often it fires (measured, f12):** 3 in 2,794 lock solves on f12's 30 sampled ticks, in
first person.

- The 30 ticks are evenly spaced, from 3430 to 102883.
- **Viewer path:** a temporarily instrumented viewer seeking through the 30 ticks
  (`TF2VIEW_SEEK_THROUGH`) logged every solve. Its control was the successes it also logged.
- **Where the three are:** bisecting by cumulative log lines placed one at **tick 58301** (bone 26),
  and 58301 is one of the 30. The other two (bones 25 and 17) fall later in the sweep, somewhere in
  ticks 61730-102883. They are **not located** more precisely.
- **Tick 54871:** the viewer path fails no lock there (0 of 158).
- **The probe disagrees with the viewer.** The `temp-b622` probe posed each player alone over the
  same 30 ticks and found 3 failures in 1,034, all at tick 54871. Its single-entity pose does not
  reproduce the viewer's.

**Whether anyone can see it (measured, f12):** no failure was found in a drawn pose, so no frame
can show it.

- **The one located failure is not drawn.** At tick 58301 a temporary instrument, run in the same
  `--shot` invocation as the comparison, logged the caller of the only failing solve:
  `DecalEffects.ReplayOver` → `BulletStrikes.StruckPlayer` → `EntityModelSet.TraceHitboxes` →
  `AnimatingEntity.SetupBones`. That is the bullet-decal replay posing a player to trace its
  hitboxes, not the draw.
  - The entity index could not be recovered: the hook was registered by a different
    `EntityModelSet` instance.
  - So the reviewer's candidate (the first-person recorder, whose body is not drawn) is neither
    confirmed nor needed. Whatever the entity, the pose that failed is a query's.
  - Its only effect is where a foot hitbox sits, for decal placement.
- **The comparisons, for the record.** Each took `--shot` frames from a base-commit build and a
  fixed build, with the same camera, and a repeat of the base as a noise floor.
  - **Tick 58301, first person:** 0 of 542,184 pixels differ. Expected, since the failing pose is
    not drawn.
  - **Tick 54871, three fixed cameras on the players the probe flagged:** 0 pixels differ in the 3D
    view. This is a noise floor only, because the viewer fails no lock there.
  - The 26,513 pixels that differ sit in the HUD strip (rows 0-36). The same pixels also differ
    between two runs of one build, so that is HUD noise.
- **A third-person retake was not taken:** no drawn failure was found to aim a camera at.

A synthetic chain shows the effect exactly:
`IkLockConformanceTests.Solve_WithALegTooStraightToSolve_SlamsTheCapturedRotationWhereTheSequenceLeftTheFoot`.

## A sequence's locks share one memo of built bones (2026-11-02, iklock-compose)

`CIKContext::SolveSequenceLocks` (`bone_setup.cpp:4295-4311`) makes ONE `CBoneBitList boneComputed` and
one `boneToWorld` and hands both to every `SolveLock` of the sequence. Read from published source.
`SolveLock` marks a bone only through `BuildBoneChain` (`:4419`); `Studio_SolveIK` and the slam then
overwrite `boneToWorld` for the chain's three bones (`:4437-4442`) without unmarking anything. So a
later lock whose chain hangs BELOW an earlier lock's end bone builds on that bone's **slammed**
matrix — the captured rotation at the solved position — and not on the local pose that `SolveBone`
and the `flLocalQWeight` slerp wrote afterwards (`:4446-4450`).

**What we had:** after every successful lock, `IkLocks.Solve` cleared its memo and re-walked the foot
from the rebuilt local pose, to measure how far the lock moved it. That was an instrument, and it
changed what the next lock read: after a success a later lock built on a re-concatenation, after a
failure on the memo. It cost 8 of the 15 bone builds in a successful two-lock solve
(`docs/measurements/2026-10-31-iklock-bracket-read.md` M1). Removed; the travel is now carried from the
slammed matrix.

**Inert on TF2's players** (measured, a census, then a differential). The `iklock-census` probe read
every locking sequence of the nine classes' `_animations.mdl` against the class's own chains: **814 lock
lists, 1,628 locks, every list `rfoot` then `lfoot`, every lock at position weight 1 and rotation
weight 0**; no list locks a chain twice, and no later lock's `BuildBoneChain` walk passes through an
earlier lock's three links. Its control is the totals themselves (zero would mean a broken reader). So
the condition under which the memo matters never occurs in a player's content, and
`PoseBuildDifferentialTests` — all nine classes, one lock list of each distinct shape (there is one),
108 brackets where both locks solved and 502 nested layer brackets that solved both in one call — stays
bit-identical. Non-player models were not censused. A synthetic
second leg hung off the first leg's foot shows the difference exactly:
`SharedLockMemoConformanceTests.Solve_ALockBelowAnEarlierLocksEndBone_BuildsOnTheSlammedMatrix` (bone 6 at
X 22.20 as Valve has it, 42.35 under the re-walk).

## The sun is one of a model's four lights, and an evicted sun is lost (2026-11-12, B170)

**What we believed:** a model takes its leaf cube, up to four lamps, and the sun beside them. This viewer
carried the sun in its own shader constant next to four lamps, so a sunlit model near four lamps took
five lights. The B170 entry already suspected otherwise ("interpolated from the four-slot structure"),
and B676 had read that the light-to-shader conversion makes a slot of the sky (`FUN_1800f2010` case 3).

**What the selection does** (*read in disassembly*, `engine.dll` on disk 2026-10-07; the B453-era
addresses are 0x1940 lower in this range): `AddWorldLightToLightingState`, `0x1801b79e0`, takes an
`emit_skylight` through the same code as a lamp. Its ratio comes from `0x1801baeb0`'s sky branch, 1.0
when the trace along `-normal` strikes `SURF_SKY`, with no style, box or brightest-channel minimum; its
rank is its Rec.601 luminance; it takes a free slot below `min( r_worldlights, MaxNumLights )` or evicts a
strictly weaker one (`0x1801ba2e0`), and otherwise is folded into the cube along the `-normal` the trace
wrote. A flag in the rank array (`+0x10`) admits one sky light a state. The style-0 lights are added in
lump order (`0x1801b7450`), the styled after them (`0x1801bbbf0`).

**The quirk, Valve's:** when a later light EVICTS the sun, the evicting branch writes the sun's
direction as (0 0 0) (`0x1801b7d67`..`0x1801b7d78`), and the fold (`0x1801b76f0`) adds only where that
direction's dot with a face is positive. So an evicted sun contributes nothing at all, while a sun
refused a slot outright is folded onto the faces it shines on. Which happens depends on where the sky
light sits in the lump relative to the stronger lamps. Ported as read
(`ModelLightCountConformanceTests`: the sun listed first and evicted adds nothing to a 0.6 cube; listed
last and refused, +Z becomes 1.5, 1.4, 1.3).

## A shadow draw never touches a model's light average (2026-11-14, B735)

**What we saw:** paused at a tick, switching the first-person target turned the newly visible players solid black, and
they stayed black until Play. The first reading blamed the first seconds after launch, because the UI suite's capture is
taken then. It was wrong: `--shot` differs not by waiting but by never switching target while paused.

**What the instrument found:** a trace in `ModelLightAverage` showed each black player's history being made by the
shadow-caster pass. That pass poses a player that casts a render-to-texture shadow but that no view drew, and it samples
no light, so the history began as a zero cube. The world draw at the same paused time then blended with
`f = exp( -0 * r_lightinterp ) = 1` and kept the zero.

**What the engine does** (*read in decompile*, `engine.dll` build 11191711): the average `FUN_1800f4310` is reached
only through `FUN_1800f2dd0`. Its two callers are `FUN_1800ec3a0`, gated on draw flag bit 30, and `FUN_1800ee0e0`
(DrawModelExecute), gated on bits 30 and 27 (`STUDIO_SHADOWDEPTHTEXTURE`, `STUDIO_SSAODEPTHTEXTURE`,
`model_types.h:31-34`). A render-to-texture shadow is a third path again: `modelrender->DrawModelShadow`
(`clientshadowmgr.cpp:3678-3681`). **No shadow draw computes or blends a model's lighting**, so a model's first history
is always made by a lit draw.

## The Wrangler carries three pieces of dead code (2026-12-30, B1310)

*Read* in the published source. Each looks like something to port, and we ported the first before a review found the line that kills it:

- `CLaserDot::DrawModel` (`tf_weapon_laser_pointer.cpp:389-461`) traces from the Engineer's eyes and draws two sprites, seventy lines of it. The class's
  `ShouldDraw` is `return false` in the header (`tf_weapon_laser_pointer.h:39`), so it never runs: the dot is there only as the sentry's `m_hEnemy`.
  **A `DrawModel` is not a drawing until its `ShouldDraw` has been read**, and that one was in the header.
- `C_ObjectSentrygun::CheckNearMiss` (`c_obj_sentrygun.cpp:461-497`) plays a sound as the laser sweeps past; its one call is commented out (`:452`),
  while the timer around it still runs.
- `m_vecLaserBeamPos` is never set before it is read (`:443`), so a sentry's first beam swings in from the world's origin. That one shows, and is ported.
