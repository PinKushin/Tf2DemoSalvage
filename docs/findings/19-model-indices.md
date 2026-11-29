# 19 — Where a networked entity's model comes from, and the packing early protocols applied to it

Everything in a TF2 match that is not the world or a static prop arrives as a **networked entity**:
health packs, ammo packs, dropped weapons, doors, elevators, rockets, buildings, players. Their
models are not in the map file, and the map's entity lump is the wrong place to look for them.

## The client's route, read from published source

`c_baseentity.cpp:449` (evidence: **read from published source**):

```cpp
RecvPropInt( RECVINFO(m_nModelIndex), 0, RecvProxy_IntToModelIndex16_BackCompatible ),
```

The entity carries a *number*. That number indexes the `modelprecache` string table, which the
server sends and the demo therefore contains. Animation comes from the same entity, in
`c_baseanimating.cpp`:

| Property | Line | Meaning |
|---|---|---|
| `m_nSequence` | 173 | which animation |
| `m_flCycle` | 152 | how far through it, 0..1 |
| `m_flPlaybackRate` | 186 | how fast |
| `m_nSkin`, `m_nBody` | 176-177 | which skin and which bodygroup |
| `m_flModelScale` | 180 | uniform scale |

So a viewer that decodes entities already has everything needed to place *and animate* every model
in the match. Nothing about it requires the BSP.

### The wrong turn, recorded because it is the obvious one

The first plan here was to read `item_healthkit_*` and `item_ammopack_*` out of the BSP entity lump
and place Valve's model for each classname, taken from `entity_healthkit.h` and
`entity_ammopack.h`. That works, in the sense that it puts a medkit where the mapper put one.

It is wrong for a reason that only shows up during playback: **a pickup that has been taken is not
there.** The entity lump states where a health pack spawns, not whether it exists at tick 40,000.
It also cannot place anything the map did not author — a dropped weapon, a projectile, a building —
which is most of what moves in a match.

Worth keeping because the mapping it produced is still correct and still documented (Valve's own
classname-to-model table, from the two headers above), and because the naming there is a trap of
its own: `item_healthkit_full` returns `medkit_large.mdl`. The classname says *full*, the model says
*large*, and `item_healthammokit` returns `medkit_medium.mdl` — a third name for a fourth thing.

## The quirk: model indices below −1 were packed on protocol ≤ 20

`recvproxy.cpp:45` (evidence: **read from published source**):

```cpp
void RecvProxy_IntToModelIndex16_BackCompatible( const CRecvProxyData *pData, void *pStruct, void *pOut )
{
	int modelIndex = pData->m_Value.m_Int;
	if ( modelIndex < -1 && engine->GetProtocolVersion() <= PROTOCOL_VERSION_20 )
	{
		Assert( modelIndex > -20000 );
		modelIndex = -2 - ( ( -2 - modelIndex ) << 1 );
	}
	*(int16*)pOut = modelIndex;
}
```

Negative model indices are **dynamic models** — ones the client precached for itself rather than
receiving from the server. On protocol 20 and earlier the engine wrote them packed, and the client
unpacks them with `-2 - ((-2 - index) << 1)`.

Three things make this exactly the class of quirk this project exists for:

- **It is era-specific and the boundary is named.** Protocol 20 and below: that is five of the
  protocols in the corpus (11, 14, 15, 16) and none of the modern ones (24). See
  `docs/TIMELINE.md`.
- **It is invisible when got wrong.** A packed index is still a number. It resolves to *some*
  model, or to no model, and nothing anywhere reports an error — the recurring shape of every
  numeric bug in this codebase.
- **Valve wrote the shim rather than the format.** Nothing in the demo says the packing happened.
  The only way to know is to read the client, which is why this is filed here rather than in
  `SPEC.md`.

`-1` is excluded by Valve's own condition. It means "no model", not a packed value, and unpacking
it would produce a plausible negative index out of an explicit absence.

### What a negative index means for a demo

A recording of somebody else's session cannot resolve one: the model was precached by *their*
client and the table carries no entry. `ModelPrecache.Path` answers `null` rather than guessing,
which is the whole point — the alternative is reading an unrelated entry and drawing a confident
wrong model.

## A model index is held as of a tick, and a whole timeline forgot that (B548)

The client re-reads `m_nModelIndex` on every update (`ValidateModelIndex` → `SetModelByIndex`,
`c_baseentity.cpp:2531`; evidence: **read from published source**), so at any moment it draws the
model the latest update named. This project decodes the whole demo before drawing anything, and kept
the model as one field the builder overwrote — so every tick answered with the model the demo ENDED
on. The wrong conclusion it produced was quiet: an earlier fix made the model "follow its index",
and the test for that only asked about the end.

What killed it was a second reader. D217's windows build a timeline only to a tick, and disagreed with
the whole one exactly on these fields. **Measured on f12** (evidence: **corpus**): 20 model changes in
4,755 prop tracks, every one a building's upgrade. Entity 457, a sentry, is level 1 at tick 66600 and
level 3 from 67918 to the demo's end — origin/main drew level 3 at 66600. The item index, owner,
parent, team and econ attributes had the same shape and moved with it.

## A name back to an index: `GetModelIndex` is four lookups and no insertion (B873 review 3)

The client turns a name into an index in more places than the entity stream: a TF weapon's world model
(`m_iCachedModelIndex = modelinfo->GetModelIndex( GetWorldModel() )`), a builder's viewmodel (the client's
`CBaseEntity::PrecacheModel` is the same call, `c_baseentity.cpp:4730-4733`), a taunt prop. `engine/modelinfo.cpp` is
not in the SDK, so what it returns for a name it lacks, and for `""`, was **interpolated** until review 3. **Read from
the disassembly** (`engine.dll` x64, 2026-11-27; evidence: **disassembly**): the `VModelInfoClient006` object's vtable
(`0x1803af8b8`) has `GetModelIndex` in slot 2 (`0x1801ca310`), which returns -1 for NULL; then the model precache's
`FindStringIndex` (`0xffff` → -1); then the `DynamicModels` table's, as `-2 - 2i`; then the client's own dynamic-model
dictionary (`0x1801ca410`, a hash lookup that inserts nothing), as `-3 - 2i`; then -1. Nothing registers the name — so a
model the precache gains only later stays -1 in a cache that kept it, which is exactly what the weapon's cache does
(it is recomputed only while it is 0).

And `""` is whatever index the precache holds `""` at. **Measured** (evidence: **corpus**, the `precache-head` probe
on ten gcor demos, 2007 to live, POV and SourceTV): entry 0 is `""` on every one, its control entry 1 the level's own
`maps/<map>.bsp`. So an empty name is index 0, the NULL model, and a cache holding 0 asks again.

**The wrong turn**: review 2 wrote "an empty name is index 0, the precache's placeholder" as *interpolated* and moved
on, and review 3's reviewers asked whether a name the precache gains later should be rechecked. Whether the closed
lookup might REGISTER an unknown name — the client-side dynamic-model dictionary makes that plausible, and nothing in
the interface says either way — decided the answer. The disassembly settled it: the fourth lookup only reads, so -1 is
kept as the engine keeps it.

## The lookup folds case and not slashes, and the engine's own names have backslashes (B873 review 4)

The client asks `GetModelIndex` for names it holds as C strings, and one of them is spelt with backslashes:
`g_HACK_GunslingerEngineerArmsOverride = "models\\weapons\\c_models\\c_engineer_gunslinger.mdl"`
(`tf_playerclass_shared.cpp:159`). Review 3 forward-slashed it, on the assumption that the lookup normalises. **Read from
the disassembly** (`engine.dll` x64, PE stamp `0x6ac41507`, 2026-11-27; evidence: **disassembly**): the model precache's
`FindStringIndex` is `CNetworkStringTable` vtable slot 12 (`0x1801e6fb0`, the vtable found through its RTTI locator), which
asks `CNetworkStringDict::Find` (`0x1801e6e00`). That hashes with FNV-1a, folding only `A`-`Z` to lower case, and compares
with `V_stricmp` (`0x180282b10`), which ORs `0x20` into each byte and accepts the match only for letters. `/` is `0x2f`
and `\` ORed is `0x7c`: **case-insensitive, slash-sensitive**. Nothing in `GetModelIndex` (`0x1801ca310`) rewrites the name
before the lookup.

So the answer is whatever the precache holds — and **measured** (evidence: **corpus**, the `precache-head` probe), every
table on five recordings from 2013 to 2026, POV and SourceTV, holds the arms as `models\weapons\c_models\c_engineer_gunslinger.mdl`
and no forward-slashed spelling: the server precaches the same backslashed string ("precached in the CTFRobotArm class",
the comment at `:159`; *not read further*). The constant is the
engine's spelling again. **The wrong turn** was trusting that "Source normalises paths" — the filesystem does, the string
table does not.

## The index and the pointer are two things: `m_nModelIndexOverrides` (B873 review 5)

*Read.* `C_BaseEntity::ValidateModelIndex` (`c_baseentity.cpp:2494-2532`) runs from every entity's `PostDataUpdate` and
calls `SetModelByIndex` with an `m_nModelIndexOverrides` entry — Halloween's, Pyro's, Rome's by the local player's vision
flags, then `VISION_MODE_NONE`'s whatever the flags — before falling back to `m_nModelIndex`. `SetModelByIndex` sets the
model POINTER and leaves `m_nModelIndex` alone, so an entity can hold a model its own index does not name. A TF weapon's
`UpdateModelIndex` and `OnDataChanged` compare against `m_nModelIndex`, not the pointer, so an override does not make them
set the item's model again every update. *Measured*: on z1800 the only class sending a non-zero override is
`CBaseAnimating` (339 values; the pickups the server sets per vision mode), and `CTFPlayer` sends 132 values, all 0.
**The wrong turn**: review 4 measured every TF weapon class at 0 and concluded the build's skipping the field drew what
the engine draws — true for weapons, and an undrawn override for every other entity, since the function is the base's.
*Corrected by review 6*: "the base's" is short of it — `ValidateModelIndex` is virtual, and three classes override it
(PowerShell `Select-String` over the SDK's `game` tree, which clangd only partly indexes): `C_TFPlayer` sets his class
model first (`c_tf_player.cpp:8988-9040`), `CTFWearable` and `C_TFAmmoPack` set `m_nModelIndex = GetWorldModelIndex()`
(`tf_item_wearable.cpp:510-516`, `c_tf_ammo_pack.cpp:112-118`); every one then calls the base, so the overrides apply to
all three too.

## The draw validates again: an override follows the FRAME, not the update (B873 review 6)

*Read.* `ValidateModelIndex` is not only `PostDataUpdate`'s. `C_BaseAnimating::DrawModel` calls it before every draw
(`c_baseanimating.cpp:3194-3196`, under `TF_CLIENT_DLL`), and `C_BasePlayer::UpdateWearables` before a wearable's
visibility (`c_baseplayer.cpp:2906`). Its flags are `g_nLocalPlayerVisionFlags`, which `UpdateLocalPlayerVisionFlags`
recomputes once a frame (`cdll_util.cpp:87-104`). So a pickup the server gave a Pyro override, created once and never
updated again, is drawn as its Pyro model from the first frame Pyrovision is on — and turning Pyrovision on or off swaps it
with no packet at all. Review 5 resolved the override at the update and kept it "until the next update", which is the
update's validation only: right for the histories `OnNewModel` sizes then, wrong for what is drawn.

**Who sets an override** (*read*, the same search): the MvM tank and its tracks and bomb (`tf_tank_boss.cpp:106-107`,
`:339-340`, `:349-350`, `:371-372`, `:393-394`, `:654-655`, none and Rome), the ammo packs (`entity_ammopack.h:41-42`,
`:74-75`, `:107-108`, none and Pyro), the health kits (`entity_healthkit.h:44-46`, `:84-86`, `:119-121`, `:166-168`, none,
Pyro and Halloween), and one prop (`props.cpp:1952-1953`, none and Rome). No player — so his overrides stay 0, as the
wire shows.

**A wearable and an ammo pack translate at the draw too**: their `GetWorldModelIndex` is
`TranslateEffectForVisionFilter( "weapons", … )` of `m_nWorldModelIndex`, which the creating `OnDataChanged` sets from
`m_nModelIndex` (`tf_item_wearable.cpp:796-806`, `c_tf_ammo_pack.cpp:59-91`) and nothing changes after — so a dropped
Rainblower's pack is the plain flamethrower to a watcher without Pyrovision, and the Demoman's bombs are the Pyroland
bottle to one with it. A TF weapon is the exception: `C_BaseCombatWeapon` has no override, and its translation is made at
an update and kept until the next.

**The watcher's cvar, then, needs no decode** (review 5 re-decoded the demo, 105 s, on a change). Only one input of the
local player's flags is the watcher's — `tf_spectate_pyrovision`, for a spectating local player (`c_tf_player.cpp:8080-8087`)
— and the engine reads it every frame. Its change callback runs `CalculateVisionUsingCurrentFlags`
(`c_tf_player.cpp:153-160`, `:8112-8131`), which re-validates every alive player's wearables at once — with the flags the
frame BEFORE cached, since the callback does not recompute them — so it changes nothing the next draw would not. A weapon
keeps the translation of the update it was played with.

**The wrong turn** was the instrument, again. Review 5's items ran on a synthetic schema whose item table was named
`DT_AttributeManager`, the key review 5 had measured on z1800's trace — for a PLAYER. Every real item's parity is
`DT_AttributeContainer.m_iReapplyProvisionParity` (*measured*, the CLI trace of z1800: 1,088 values on
`DT_AttributeContainer`, every `m_hOuter` of which is a wearable's or TF weapon's — 771; 33 on `DT_AttributeManager`, all
`CTFPlayer`), so no real item registered a provision, and every synthetic provision test passed reading the same wrong
name. The test that would have caught it reads the build's own count on a real demo (`CorpusProvisionTests`).

## Two flag sets a packet, and a fallback that is the wire's (B873 review 7)

*Read*, then tested synthetically. **The frame that reads a packet and the frames after it compute different flags**, and
review 6 knew it — it called `UpdateLocalPlayerVisionFlags` twice a packet — but noted both at one tick, and the second
replaced the first. So the receiving frame's flags existed for exactly as long as it took to overwrite them: a TF weapon,
whose `OnDataChanged` translated with them, read back the LATER record by its update's tick, and a Rainblower updated in
the very packet that registered its owner's goggles drew as the Rainblower, where the engine kept the plain flamethrower
until the weapon's next update. The fix does not look the flags up at all: the update CARRIES the flags it used
(`VisionModels.Updated`), and the history keeps both records, the view choosing by the tick its frame had read through
(`FRAME_START`, B860) — a packet above that tick is this frame's, so it draws with the receiving flags.

**The fallback was the wrong model.** `C_BaseEntity::ValidateModelIndex` ends in `SetModelByIndex( m_nModelIndex )`
(`c_baseentity.cpp:2494-2532`), and an override sets only the pointer. Review 6 fell back to the stamp's model, which at an
update is that pointer — so a pickup validated under Pyro at its update kept the birthday model after Pyro went off. Every
measurement that compared "drawn under a flag" against that same stamp model inherited it (review 6's 48/24/245/107); the
`vision-choices` probe now resolves through `VisionModels.Resolve` with a positive control per column.

**A wearable's model never follows the wire after its creation.** `CTFWearable::ValidateModelIndex` sets
`m_nModelIndex = GetWorldModelIndex()`, and with no translation row that is `m_nWorldModelIndex` itself
(`tf_item_wearable.cpp:508`) — so a later wire change is written over at the next draw. Only a wearable has the
B.A.S.E. Jumper branch; `C_TFAmmoPack::GetWorldModelIndex` (`c_tf_ammo_pack.cpp:94-111`) has none.

**One `g_nLocalPlayerVisionFlags`.** The scene computed its own flags for item hiding and the holiday lights — the
recorder's worn grants ORed — which answered 0 for every SourceTV recording and ignored the watcher's
`tf_spectate_pyrovision`, the freeze cam, the providers' order and Rome. It is deleted: every reader takes the frame's one
value, as every engine reader takes the one global.

## The flags belong to the playback, one render at a time (B873 reviews 12d-13)

*Read from published source:* `OnRenderStart` computes `UpdateLocalPlayerVisionFlags` (`cdll_client_int.cpp:2151`) and
runs `ProcessOnDataChangedEvents` (`:2194`, its only caller) once per RENDER, after every packet that render read. *Read
from the binary* (engine.dll PE `0x6AC41507`): while skipping, `ReadPacket` (`0x1800741e0`) ends a read loop at its 100th
call, counted in commands; `SkipToTick` (`0x180074e10`) reloads backwards and skips from the file's first command, and
`StartPlayback`'s `SCR_BeginLoadingPlaque` (`0x1800e9ba0`) renders over the old state first. So which packets one render
reads — one loop while skipping, one host frame while playing — is the viewer's, not the file's.

**What was believed first, and what killed it.** Reviews 7-12 stored two flag records per packet ("receiving" and
"after") and then per-frame-start variants, computed in the build. Every grouping of packets into renders the build did
not foresee was a divergence: an owner A→B→C inside one render moves the provision once (`m_hOldProvidee`), a parity
3→0→3 inside one render is one compare. 12d moved the computation to the playback: the build records each packet's
inputs by command ordinal, and one `VisionStep` renders once per drawn frame. Review 13 then found the playback still
counting by TICK in two places — a skip frame read every command at its drawn tick, and a weapon update found its render
by tick — where a loop boundary can split a tick (two commands a tick: commands 99 and 100 share tick 50).

**The signon's tick is the writer's stamp, not a time** (*measured*, 12e): z1800's signon commands carry 70718 against
a last packet at 57549; granary STV's carry 13923 against 17659. Noted at their own tick they clamped every later read to
it, so no frame read past the signon, where SourceTV's own spectator is sent — and a measurement that granary's spectator
arrives "only at its last packet" was this bug read as a fact. A signon is read before every packet (`StartPlayback`
reads the signon section first), or just after the last for a late one. Since the B880 merge (B873 review 14, item 10)
that rule has one home, `EntityStateTable.ReadAt`, which the clock, the ConVar history (B843) and the skip grid all read;
B873's own `DemoTimeline.ReadStamp` was its second copy and is gone. The grid keys on the demo's playback tick, the axis
`CDemoPlayer::ReadPacket` compares a command's tick against, not on the client clock that B880's slams move.

**`m_hOldActiveWeapon` is written in one place** (*read*, B873 review 13b, item 3): `C_TFPlayer::OnDataChanged`'s
active-weapon block assigns it at `c_tf_player.cpp:4865`, after comparing it with `m_hActiveWeapon`; `OnPreDataChanged`
(`:4373-4406`) does not touch it. So the "old" weapon is the one the last `OnDataChanged` saw, not the one before this
packet — and `OnDataChanged` runs for every entity in the packet, so a player whose facts did not change still runs the
block when his active weapon's object arrived since (`VisionInputKind.Updated`). The recorder had kept a player only on a
fact change, and a weapon arriving after its player's switch was never made active.

**A control that checked a constant** (B873 reviews 13b-13c, the wrong turn kept). 13b ran `hud-model-loads` on fifteen
gcor demos and recorded that none has a HUD event in its first read loop. *Read* afterwards: a first open at the first
tick plays the first 99 commands' events in played frames, not in a skip, so the probe could not see a first loop at
all. And a first open's first loop answers the plaque's `default` (no local player), so even where it could, "0"
checked a constant. 13c opened part way and found 6-59 first-loop events on eight lcor demos. Review 14 added the leg
that can fail: a back skip from a known Pyro state, whose reload's plaque renders over that state, driven through
`SkipWalk` with the HUD resolved before each batch's show.

**A TF weapon is client-side animated, and it took three wrong turns to say so** (B873 reviews 14-16). *Read*: the
server's `CBaseCombatWeapon` constructor calls `UseClientSideAnimation()` under TF_DLL
(`basecombatweapon_shared.cpp:99-100`), so `SendProxy_ClientSideAnimation` drops `serveranimdata`
(`baseanimating.cpp:260`) and the client latches the animation every frame (`UpdateClientSideAnimation`,
`c_baseanimating.cpp:5134-5146`). The anim time is also excluded from the weapon tables outright (`:2821`, `:2848`).
*Measured* with `entity-census` on etf2l-12030 STV: `CTFScatterGun`, `CTFRocketLauncher` and `CTFMinigun` send
`m_bClientSideAnimation` 1 with neither cycle nor anim time; `CTFAmmoPack`, the control, sends 0 with both.

The wrong turns, kept because each was argued from a true fact:
1. At the B880 merge the fixture began sending `m_flAnimTime` on every weapon frame, to make B880's anim-time-gated
   latch fire. True rule, wrong entity: no weapon sends it.
2. Review 15 reverted that and concluded "the latch never fires after creation", reading the excludes alone. True
   excludes, wrong conclusion: the census showed the absence but did not tally `m_bClientSideAnimation`.
3. Review 16 then filed B898 on that no-latch reading. Its engine rule stands, but its weapon case was withdrawn when
   the client-side flag was read.

What the weapon tests now assert is the engine's state, not a draw: where `m_iv_flCycle`'s and `m_iv_flPoseParameter`'s
live generation starts, after the parity block's `Reset()` or `OnNewModel`'s `SetMaxCount()`.

## Static props are the exception, and the engine agrees

Static props do come from the map file, and in the engine they are a separate system
(`StaticPropMgr`) precisely because nothing about them is networked. That split is why this project
reads the BSP for props and the entity stream for everything else, rather than picking one source
and forcing it.
