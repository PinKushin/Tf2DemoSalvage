# 58 — an explosion sends a normal, not a trace, and its sentinel is 65535

**Read and measured 2026-09-20** (B415). The owner had reported explosion particles missing; the census said
`demostf-cp_process_f12-2026-08-07` carries 2,786 `CTETFExplosion` and the timeline consumed none of them.

## The wire

`DT_TETFExplosion` (`tf_fx.cpp:136`, and the demo's own schema agrees field for field):

```cpp
SendPropFloat ( SENDINFO_NOCHECK( m_vecOrigin[0] ), -1, SPROP_COORD_MP_INTEGRAL ),
SendPropFloat ( SENDINFO_NOCHECK( m_vecOrigin[1] ), -1, SPROP_COORD_MP_INTEGRAL ),
SendPropFloat ( SENDINFO_NOCHECK( m_vecOrigin[2] ), -1, SPROP_COORD_MP_INTEGRAL ),
SendPropVector( SENDINFO_NOCHECK( m_vecNormal ), 6, 0, -1.0f, 1.0f ),
SendPropInt   ( SENDINFO_NOCHECK( m_iWeaponID ), Q_log2( TF_WEAPON_COUNT )+1, SPROP_UNSIGNED ),
SendPropInt   ( SENDINFO_NAME( m_nEntIndex, entindex ), MAX_EDICT_BITS, SPROP_UNSIGNED ),
SendPropInt   ( SENDINFO_NOCHECK( m_nDefID ), -1 ),
SendPropInt   ( SENDINFO_NOCHECK( m_nSound ), -1 ),
SendPropInt   ( SENDINFO_NOCHECK( m_iCustomParticleIndex ), -1 ),
```

**The origin is three floats and the normal is one vector.** A reader that looks for `m_vecOrigin` as a vector finds
no such property and places every blast at the world origin, with nothing to report.

**`entindex` is `SENDINFO_NAME`d**, so the field is `m_nEntIndex` and the wire name is `entindex` —
`docs/memory/wire-names-are-strings.md` again, and a third time in this project.

## Mid air is a magnitude test, and Valve's comment is literally true

`TFExplosionCallback` (`tf_fx_explosions.cpp:74-84`):

```cpp
// Cannot use zeros here because we are sending the normal at a smaller bit size.
if ( fabs( vecNormal.x ) < 0.05f && fabs( vecNormal.y ) < 0.05f && fabs( vecNormal.z ) < 0.05f )
{
    bInAir = true;
    angExplosion.Init();
}
else
{
    VectorAngles( vecNormal, angExplosion );
    bInAir = false;
}
```

**The send table settles that the comment is not hand-waving.** Six bits per component over `[-1, 1]` puts the
representable values at `2k/63 − 1`, and no integer `k` gives zero — the nearest are ±0.0159, with a step of 0.0317.
An exact zero genuinely cannot be sent, so a threshold is the only way to read the server's intent, and 0.05 sits
comfortably above the step.

**So "in mid air" costs no trace.** It is the server declining to name a surface and the client recognising the
smallness that survived quantisation. *Arithmetic, over a read send table.*

## `INVALID_STRING_INDEX` is 65535, and reading it as −1 invents a finding

`networkstringtabledefs.h:17`:

```cpp
const unsigned short INVALID_STRING_INDEX = (unsigned short )-1;
```

It is assigned into an `int` and sent through a **signed** 32-bit `SendPropInt`, so what arrives is **65535**.

Measured with −1 as the sentinel: **2,492 of 2,786 explosions, 89%, appeared to name their own particle effect** —
which read as a real finding about modern TF2, and would have made the `ParticleEffectNames` string table the
priority. Measured with 65535: **zero do.** Nothing failed either way; the wrong number was plausible, had no
exception behind it, and pointed at a fortnight of work on a table this recording never uses.

`docs/memory/sentinels-conflate-unknown-with-answer.md` is about a sentinel meaning "unknown" where the default was
the answer. This is the other direction: a sentinel with the **wrong value**, where every real value looks like the
sentinel's opposite.

## What `demostf-cp_process_f12` actually holds

| | count | of 2,786 |
|---|---:|---:|
| explosions | 2,786 | |
| in mid air (`\|normal\|` under the threshold on all three axes) | 449 | 16% |
| against an entity (`entindex` neither 2047 nor −1) | 178 | 6% |
| naming their own particle | **0** | 0% |

*Measured on one demo, through the production `DemoTimeline`.* The effect name therefore comes entirely from the
weapon script for this recording, in the three-way choice `TFExplosionCallback` makes: `ExplosionWaterEffect` in
water, `ExplosionPlayerEffect` when the blast hit a player **or was in mid air**, `ExplosionEffect` otherwise — and
`"ExplosionCore_wall"` before any of them when no script is found.

Read out of the shipped scripts by the `weapon-script` probe rather than guessed:

```
TF_WEAPON_ROCKETLAUNCHER   ExplosionEffect=ExplosionCore_wall
                           ExplosionPlayerEffect=ExplosionCore_MidAir
                           ExplosionWaterEffect=ExplosionCore_MidAir_underwater
```

**So the default and the weapon's `ExplosionEffect` happen to agree for a rocket, and the player/air branch does
not.** Skipping the weapon scripts would have drawn `ExplosionCore_wall` for the 449 mid-air blasts, which is most
of what a soldier does.

### The name Valve's code uses is not the name Valve's data uses

`tf_fx_explosions.cpp:88` and every stock weapon script say **`ExplosionCore_wall`**. The system that ships is
**`ExplosionCore_Wall`**, with a capital W — measured with the `particles` probe, whose search is a byte compare:

```
'ExplosionCore_wall' named by 0 of 134 files
'ExplosionCore_Wall' appears in PARTICLES/EXPLOSION.PCF
'ExplosionCore_MidAir' appears in PARTICLES/EXPLOSION.PCF
```

The probe is not lying — `ExplosionCore_MidAir` is the control and it matches exactly, so the search works and the
case really does differ. TF2 draws the effect, so the engine's particle lookup is case-insensitive.

**This project already agrees, by accident rather than by decision**: `ParticleSystems.Read` builds its map with
`StringComparer.OrdinalIgnoreCase` (`ParticleSystems.cs:115`), as does `ParticleEffects` (`:321`). Recorded here so
that neither is "tidied" to `Ordinal` — the symptom would be every wall explosion silently drawing nothing, while
airbursts, which match exactly, kept working.

*Measured, with a control.*

## Two encodings for "no entity", and the comment says which demos

`RecvProxy_ExplosionEntIndex` (`tf_fx_explosions.cpp:222-229`):

```cpp
// The 'new' encoding for INVALID_EHANDLE_INDEX is 2047, but the old encoding
// was -1. Old demos and replays will use the old encoding so we have to check
// for it. The field is now unsigned so -1 will not be created in new replays.
m_hEntity = (nEntIndex == kInvalidEHandleExplosion || nEntIndex == -1)
    ? INVALID_EHANDLE : ClientEntityList().EntIndexToHandle( nEntIndex );
```

`kInvalidEHandleExplosion` is `MAX_EDICTS - 1` = 2047 (`c_tf_fx.h:10`). **This is a comment Valve wrote FOR a demo
player**, which is rare enough to be worth keeping: a reader that knows only 2047 hands an old demo's blast −1 to
look up, and one that knows only −1 looks up edict 2047. Both then take the wrong branch of `bIsPlayer` and draw the
wrong effect. Note also that the modern field is `SPROP_UNSIGNED`, so −1 cannot arrive from a current server at all
— the check is there purely for recordings.

## An explosion is nine systems, and eight of them are the children

`ExplosionCore_Wall` and `ExplosionCore_MidAir` declare **no renderers, no initializers and no operators**. They are
pure parents; all the work is in eight and nine children respectively. A reader that resolved the parent and drew it
would draw nothing and conclude the system was empty.

| child of `ExplosionCore_Wall` | material | renderer | emitter |
|---|---|---|---|
| `Explosion_Debris001` | `effects/debris/debris_chunk` | `render_animated_sprites` | `emit_continuously` |
| `Explosion_Dustup` | `effects/softglow_translucent` | `render_sprite_trail` | `emit_continuously` |
| `Explosion_CoreFlash` | `effects/softglow` | `render_sprite_trail` | `emit_instantaneously` |
| `Explosion_FloatieEmbers` | `effects/brightglow_y_nomodel` | `render_sprite_trail` | `emit_instantaneously` |
| `Explosion_Smoke_1` | `effects/smokelit2/smoke2lit` | `render_animated_sprites` | `emit_instantaneously` |
| `Explosion_Flash_1` | `effects/sc_brightglow_y_nomodel` | `render_animated_sprites` | `emit_instantaneously` |
| `Explosion_FlyingEmbers` | `effects/circle2` | both | `emit_instantaneously` |
| `Explosion_Flashup` | `effects/softglow` | `render_sprite_trail` | `emit_instantaneously` |

**So one of eight drew**, and the first picture of an explosion in this viewer was fifteen hard orange polygons on a
wall — `Explosion_Debris001`, the only child whose renderer AND emitter were both implemented.

Two separate faults, and only the picture separated them.

### A system whose renderer is not implemented was drawn as one that is

`ParticleEffects.Gather` looked for `render_animated_sprites` and passed a **null** renderer onwards when it found
none. `ParticleSprites.Build` does not skip a system for that — it draws it with whole-texture UVs, no sheet and a
default animation rate. A `render_sprite_trail` particle is stretched along its velocity by the engine, so drawing
it as a billboard is not an approximation of it; it is a different shape.

Fixed: a system this project cannot draw draws nothing. **It costs `rockettrail_burst`**, which declares the same
renderer — a rocket keeps its smoke and its fire and loses a glow it was drawing wrongly. `render_sprite_trail` is
five of `ExplosionCore_Wall`'s eight children and is the largest single piece still missing. *(Built the same day —
see below — and `rockettrail_burst` draws again, as a trail this time.)*

### `emit_instantaneously` was not implemented, and an explosion is made of it

Six of the eight children use it. `ParticleEffect.Emit` handled `emit_continuously` alone, so those six emitted
nothing — indistinguishable from a material that failed to resolve.

Its parameters, read from the shipped `.pcf` rather than guessed (`Explosion_Smoke_1`):

```
num_to_emit = 8             num_to_emit_minimum = -1
emission_start_time = 0     maximum emission per frame = 100
```

**`num_to_emit_minimum` of −1 is "no range", not "emit none"** — the count is exactly `num_to_emit`, and a
non-negative value makes it a random draw in `[minimum, num_to_emit]`. Every emitter in the explosion path
declares −1.

With it implemented, the smoke appears. *Confirmed by looking*, at `cp_process_f12` tick 21880.

## `render_sprite_trail` exists only in the binary

`C_OP_RenderSpriteTrail` is in `particles.lib`, which the SDK ships compiled and the client links statically. **There
is no source for it anywhere**, so everything below was read out of `client-live-x86.dll` (Ghidra project
`tf2usermsg`), and the statement-for-statement reproduction lives in `ParticleSpriteTrails`'s remarks rather than
here.

**The way in was the parameter names, not the op's name.** The string `render_sprite_trail` (`0x10b5b0c8`) has no
code reference at all, and neither do `max length` or `min length` — because a DMX unpack table is not initialised
data. It is filled at static-init time by a run of `MOV dword ptr [abs32], imm32` (`C7 05 …`), one per field of
`{ name, default, type, offset, size }`, so a search for pointers to the strings in `.data` finds nothing and a search
for the pointer's four bytes inside `.text` finds the initialiser (`0x107b626b`). Decoding that run gave the members:

| field | offset | default |
|---|---|---|
| `animation rate` | `this+0x58` | `0.1` |
| `length fade in time` | `this+0x5c` | `0` |
| `max length` | `this+0x60` | `2000` |
| `min length` | `this+0x64` | `0` |

The function that answers the table (`0x107b5ee0`, a `GetUnpackStructure`-shaped virtual) is what locates the vtable,
and the vtable's render slot leads to the loop that computes `1 / m_flDt` — **exactly 1 when `m_flDt` is exactly
0.0**, an equality against `_DAT_10926e30` — and calls the per-particle builder `FUN_107b8d30` once a particle.

What the builder does, in behaviour rather than code:

- **One quad a particle, not a ribbon.** A trail is a streak from where the particle IS back along where it WAS, as
  long as its speed times its own `TRAIL_LENGTH`, and as wide as its radius or its length, whichever is less.
- **The length is `rsqrt(|d|² + 1e-10) · |d|²`, never a square root** — `rsqrtss` and one Newton step, the `3.0`
  at `DAT_1092706c` and `0.5` at `DAT_10926e38`, with the `1e-10` guard at `DAT_1092704c`. The same sequence is
  `_SSE_RSqrtInline` (`vector.h:2224`); it is shared here as `VectorMath.ReciprocalSqrt`.
- **The maximum is clamped before the minimum**, so a minimum above the maximum wins.
- **A particle at rest is not skipped.** The guard leaves its length about `1e-5 · (1/dt) · TRAIL_LENGTH`, which is
  above zero, so the engine emits a quad of zero area — six indices and all. Only a zero FADE (a particle on the
  step it was born, with a fade-in) or a zero alpha byte skips one.
- A material with no sheet takes the rectangle `{0, 0, 1, 1}` (`DAT_10c37d10`); the head takes its bottom edge and
  the tail its top.

### `Trail Length Random`, and the decompiler that said its exponent was dead

`C_INIT_RandomTrailLength` (`FUN_107be5c0`) sets the `TRAIL_LENGTH` the builder multiplies by. Every explosion child
that uses the trail renderer declares it — `Explosion_CoreFlash` with `length_min 0.33`, `length_max 0.4`,
`length_random_exponent 1`. **The first reading of it was wrong**: Ghidra's pseudocode showed a plain lerp with the
exponent loaded and never used, which reads as a dead parameter. The disassembly has `FLD [this+0x34]`, `FLD r`,
`FXCH`, `CALL pow` — the decompiler had dropped the x87 stack setup and with it the call's arguments. So:

```
TRAIL_LENGTH = pow( r, length_random_exponent ) · ( length_max − length_min ) + length_min
```

Both bounds default to `0.1`, the same value the collection gives a particle no initializer touches — which is what
`rockettrail_burst` draws with, since it declares none.

**Its draw is not keyed by particle in the engine.** The scalar path indexes the random table with
`( m_nRandomSeed + m_nRandomQueryCount++ ) & 0xfff`, the collection's running count at `+0x1fe8`, where the other
initializers here key by `PARTICLE_ID`. This project keys it by particle anyway, because the table's contents are
its own rather than Valve's, so no per-particle value could match whichever index were used — the distribution is
what can match, and particle keying keeps a seek reproducible.

## `Alpha Fade and Decay` was read wrong, and the heart of every explosion was invisible

With the trail renderer drawing, the flash still did not appear. The `particles burst ExplosionCore_Wall` probe said
why without a picture: `Explosion_CoreFlash`, `Explosion_Dustup` and `Explosion_FlyingEmbers` sat at **alpha 0 from
the step they were born**.

The operator had been written from B373's reading, **flagged interpolated at the time**: alpha rises from zero to
`start_alpha`, is held there, and falls linearly to `end_alpha`. `Explosion_CoreFlash` declares `start_alpha 0`, so
on that reading it is held at zero for its whole life.

`C_OP_FadeAndKill::Operate` (`FUN_107aeb00`) does something else on every one of those points:

```
life = age · rcp( lifetime )                                    // rcpps, no refinement
if ( in_start  ≤ life < in_end  )  alpha = lerp( S(t), initial · start_alpha, initial )
if ( out_start ≤ life < out_end )  alpha = lerp( S(t), initial, initial · end_alpha )
S(t) = 3t² − 2t³ on t clamped to [0, 1]                         // 3.0 at 0x10b51fa0, 2.0 at 0x10b51f90
```

and **nothing is written outside the two windows** — its stores are masked by the window tests. So `start_alpha` is
not a level; it is where the fade-in STARTS, as a fraction of the particle's own alpha. `Explosion_CoreFlash`'s
fade-in is `0..0`, an empty window under `≤ … <`, and its fade-out starts at 0.7: it keeps its initializer's alpha
for 70% of its life, where the old reading drew it at zero throughout.

**It changes every rocket too.** `rockettrail` declares `start_alpha 1` over `0..0.1`, so its fade-in runs from
`initial · 1` to `initial` — a constant. The old reading faded every plume in from nothing at the rocket; the engine
does not, and the fade-out is a smoothstep rather than a line.

The old tests asserted the old reading and passed, which is what a test written from the same interpolation does.
Their replacements were each reddened by putting one half of the old reading back: holding the level reddens the
two outside-the-window tests, and a linear ramp reddens the two smoothstep ones.

*Evidence class: read from the shipped binary's disassembly for the renderer, the initializer and the operator, with
addresses; measured through the probe for the zero alpha; read from the shipped `.pcf` for every declared value.*

## The flash was centred on the wall, and the wall hid half of it

With the fade corrected, the first capture showed the flash — cut off along a straight horizontal line through its
middle, with nothing above it. **A straight edge where a sprite meets a wall is not by itself a defect**: none of the
explosion's materials declares `$depthblend`, four of the six are plain `UnlitGeneric`, so TF2 depth-tests these quads
against the wall too. The question was why the edge ran through the CENTRE.

`Explosion_Flash_1` is one camera-facing sprite that grows to a radius of about 200 in its tenth of a second. Centred
on a wall that the camera looks down at, the upper half of that quad leans into the wall and is hidden. And the file
says it is not centred on the wall: it declares `Position Modify Offset Random` with `(50 0 0)` **in local space**,
which this project did not implement.

`C_INIT_PositionOffset` is in `particles.lib`, so it was read out of the binary the same way. Its factory is the one
`FUN_107c70d0` registers at `0x10c38920`; the factory's `CreateInstance` allocates `0x4c` bytes with vtable
`0x10b5ba4c`, whose `InitNewParticlesScalar` slot holds `FUN_107bc1b0`. The unpack table's initialiser names the
members — `offset min` `+0x2c`, `offset max` `+0x38`, `control_point_number` `+0x44`, `offset in local space 0/1`
`+0x48`, `offset proportional to radius 0/1` `+0x49` — and the function is:

```
if ( proportional )  min, max = min · RADIUS, max · RADIUS
offset = ( max − min ) · r + min                          per axis
if ( local )         offset = VectorRotate( offset, GetControlPointTransformAtTime( cp, CREATION_TIME ) )
XYZ += offset;  PREV_XYZ += offset
```

An explosion's control point faces the wall's normal, so `(50 0 0)` local is fifty units out from the wall. With it,
the flash is a whole disc. Both positions move, so the particle is displaced rather than launched.

### Two of Valve's initializers disagree about which way local Y points

`GetControlPointTransformAtTime` (`0x107a05a0`) builds the matrix from the control point's stored vectors — forward at
`+0x70`, up at `+0x7c`, right at `+0x88`, the member order `particles.h:999` declares — and **negates right** for the
second column, with an `XORPS` against `0x80000000` at `0x107a05de`. So in this initializer local +Y is LEFT.

`C_INIT_CreateWithinSphere`'s scalar path (`0x107bae50`) does not use that matrix. It multiplies its local speed's Y by
`m_RightVector` directly (`0x107bb325`), so there local +Y is RIGHT. **Two initializers in the same library, and
opposite conventions** — which is why this project reproduces each as it is rather than giving the control point one
"local to world" helper that would make one of them wrong. Nothing in the explosion yet declares a non-zero local Y
offset, so it changes no picture today; it is recorded because the helper is the obvious refactor.

### The sphere initializer's speed had two more branches

Reading `C_INIT_CreateWithinSphere` for the Y question showed two things `Place` did not do:

- **The speed draw is raised to `speed_random_exponent`** — the same `FLD [this+0x58]`, `FLD r`, `FXCH`, `CALL pow`
  as the trail length, at `0x107bb223`.
- **There is no outward speed at all unless `speed_max` is above zero** — `COMISS` against 0 and a `JBE` past the
  whole draw (`0x107bb1fa`). A declared minimum on its own launches nothing.

The unpack defaults, read from the initialiser rather than assumed: `speed_max` `"0"`, `speed_random_exponent` `"1"`
(the strings at `0x10926bec` and `0x10926be8`). Every explosion child declares an exponent of 1 and a positive
maximum, so neither changes an explosion; both would change the next effect that does not.

### "Why `Explosion_Flash_1` does not draw" was the capture, not the code

It had been filed as unexplained: renderer implemented, emitter implemented, material resolved, and nothing drawn at
tick 21880. **Its lifetime is exactly 0.1 seconds** — `lifetime_min` and `lifetime_max` are both `0.1` — which is under
seven ticks, and the blast it belongs to is at tick 21869. A still eleven ticks after the blast cannot show a flash
that died four ticks earlier. The captures above are three and seven ticks after it.

*Evidence class: read from the shipped binary's disassembly for both initializers, the transform and the defaults;
read from the SDK for the member order; read from the shipped `.pcf` for Flash_1's values; differential between the
two captures for the edge.*

## `Oscillate Scalar`, and a sine that is a parabola

The last function on the explosion's path this project did not run: `Explosion_Smoke_1` declares it on field 4,
ROTATION, with a rate of ±0.8 — a slow wobble on each smoke puff. `C_OP_OscillateScalar::Operate` (`FUN_107a5220`,
vtable `0x10b581cc`, factory `0x10c34cc0`) is a four-lane SIMD loop; per particle whose lifetime is above zero and
whose time — a life fraction when `start/end proportional` — lies in `[start, end)`:

```
arg   = proportional ? age · rcp( lifetime ) · freq · multiplier + phase
                     : freq · ( multiplier · curtime + phase )
field = SinEst01( arg ) · ( rate · dt ) + field            ALPHA alone clamped to [0, 1]
```

with frequency, rate, start and end each a per-particle draw at offsets 0, 1, 11 and 12 from the particle's id. **The
wave is `SinEst01SIMD`** (`ssemath.h:3129`, every constant checked in the binary), which is the parabola
`x(4 − 4x)` on each half of a period of 2 — *"sufficient for simple oscillation"*, in Valve's own comment — and not
the `Sin01SIMD` beside it that blends in a correction. At an argument of 0.25 the three give 0.75, 0.7071 for a true
sine, and 0.7078; the tests pin the first.

The unpack defaults are not the obvious ones: `oscillation field` defaults to **7** (ALPHA), `oscillation multiplier`
to 2, `oscillation start phase` to 0.5, and both proportional flags to on.

Nobody has looked at the wobble on screen; a still cannot show it.

## A direct hit is decided by the client's own entity list

`bIsPlayer` is the one input to the effect choice that is not on the wire: `TFExplosionCallback` asks
`C_BaseEntity::Instance( hEntity )->IsPlayer()` of whatever occupies `entindex` in the client's list when the blast
fires (`tf_fx_explosions.cpp:62-70`). It is resolved the same way here — against the entity table as the packet left
it, which is the same moment because a snapshot writes its entities before its temp entities — and by EXISTENCE, not
visibility, since the client keeps an entity that has left its PVS and so does this table.

**Measured on `demostf-cp_process_f12`: 118 of the 178 blasts that name an entity name a player.** The other sixty
are the control — they name something that is not a player. Every one of the 118 used to take the wall branch; for
the rocket launcher that is `ExplosionCore_wall` where the script's `ExplosionPlayerEffect` is
`ExplosionCore_MidAir`. Looked at, on blast #23 (tick 20634, a rocket into a Scout): the mid-air effect draws at the
player.

## An explosion's sound is the client's, not the demo's

`TFExplosionCallback` plays the blast's sound itself — `C_BaseEntity::EmitSound( filter, SOUND_FROM_WORLD, pszSound,
&vecOrigin )` with a `CLocalPlayerFilter` (`tf_fx_explosions.cpp:162-163`) — so the server never sends it and no demo
carries it. A viewer that plays only `svc_Sounds` is silent for every blast. The name is chosen in this order
(`:127-157`):

```
pszSound = "BaseExplosionEffect.Sound";
if ( pWeaponInfo && m_szExplosionSound[0] )
    if ( nDefID >= 0 ) { if ( pLocalPlayer ) { pszSound = item's replacement; if empty, m_szExplosionSound } }
    else pszSound = m_szExplosionSound;
if ( iWeaponID == TF_WEAPON_PUMPKIN_BOMB ) pszSound = "Halloween.PumpkinExplode";
```

**A consequence that is easy to miss.** A blast naming an item where there is NO local player assigns nothing, so
it keeps the base sound — not the item's and not the script's.

### A SourceTV recording HAS a local player — the first write-up said it did not

This section first said that an STV demo has no local player, and so plays the stock explosion for a Black Box or an
Original. That was wrong, and it was also told to the owner. It came from prose elsewhere in the project, not from a
measurement, and the next piece of work disproved it. `ParticleTracerCallback` opens with `if ( !player ) return;`, so
a hitscan tracer also depends on the answer.

- **Read from source:** `C_BasePlayer::IsHLTV()` is `IsLocalPlayer() && engine->IsHLTV()` (`c_baseplayer.cpp:527`). The
  HLTV camera runs through it (`:544`, `:645`), so Valve's code expects a local player during SourceTV playback.
  `s_pLocalPlayer` is whichever player entity has the index `engine->GetLocalPlayer()` (`:823-831`).
- **Measured:** `demostf-cp_process_f12-2026-08-07` and `tf2-2013-build1729296-stv-cp_foundry` both send
  `svc_ServerInfo` with player slot 0. Both have a `CTFPlayer` at entity 1: the SourceTV client, `m_iTeamNum 1`
  (spectator), `m_iClass 0`, observing.
- **Interpolated:** that `engine->GetLocalPlayer()` is the slot plus one in HLTV playback, as it is in a live game. The
  engine is closed. Both measured demos agree with it.

**So the code was already right, and only the prose was wrong.** `RecorderTeam` resolves entity `slot + 1`, which gives
team 1 on both demos, so `hasLocalPlayer` is true. A spectator has no `visuals_red`/`visuals_blu` of its own, so
`GetBestVisualTeamData` gives it the base `visuals` (next paragraph). **An STV demo therefore plays the item's own
replacement**, the same as TF2. `RecorderTeam` is null only when no entity sits at that index.

The item's replacement is `CEconItemDefinition::GetWeaponReplacementSound( local team, m_nSound )`: a `sound_<category>`
key in the item's visuals (`econ_item_schema.cpp:2648`), `special1` being `m_nSound`'s default. The team rule is
`GetBestVisualTeamData` — a team whose own `visuals_red`/`visuals_blu` exists uses that block ALONE, and every other
team, spectator included, uses the base `visuals`. An index the schema does not know answers the `"default"` item on a
client (`:6694`), and the shipped default has no visuals.

### The Original replaces it — and the first reading said it did not

On `demostf-cp_process_f12`, 1,412 blasts come from item 513, The Original. Its visuals block was printed to check,
showed `sound_single_shot`, `sound_burst` and `sound_deploy`, and was concluded to leave the explosion alone; a commit
message and two test remarks said so. **The print had stopped partway down the block.** A `weapon-sounds` probe that
asks the viewer's own `ItemSchema` answered `special1 → Weapon_QuakeRPG.Explode`, and the Iron Bomber's
`Weapon_Airstrike.Explosion` besides. The fixture that had borrowed 513 was replaced. The lesson is the one the
project keeps relearning: a partial print is an instrument with no control, and the schema's own reader was the one to
ask.

### What the engine does with the name

`CSoundEmitterSystem::EmitSoundByHandle` (`SoundEmitterSystem.cpp:450-525`) resolves the soundscript entry — its
channel and soundlevel, a volume and a pitch drawn from its ranges, one of its waves — and hands them to the engine
from entity 0 at the blast's origin. `EmitSound_t`'s flags default to 0 (`shareddefs.h:837`) and this overload sets
none, so `SND_CHANGE_PITCH`/`SND_CHANGE_VOL` never override the draws. Built here as `ExplosionSounds.For`, merged into
the schedule once the install has been opened (`DemoSystems.AddEffectSounds`), and precached with the demo's own:
on `demostf-cp_process_f12` every one of the 2,786 blasts is given a sound, and the precache grows by 11 distinct waves.

*Interpolated:* which wave, volume and pitch. The engine draws from its global stream, whose state is recorded nowhere;
each blast here is its own stream of Valve's generator seeded by its place in the recording, so a seek replays the same
choice.

**Not yet heard by anyone.** The chain is asserted through the presenter into a recording sink; nobody has listened.

### Two Original blasts both sound — the mixer's static channels, read out of `engine.dll`

The stock, Black Box and Air Strike explosions are `CHAN_WEAPON` from the world, and a second sound on a dynamic
channel replaces the first on the same (source, channel): `SND_PickDynamicChannel` (`FUN_18002a480` in the x64
engine; first filed as `FUN_18002a330`, which is inside `SND_Spatialize`, B730) returns that busy slot for reuse, for any source but −1, the world included. The audio output already did
that. **The Original's `Weapon_QuakeRPG.Explode` is `CHAN_STATIC`**, and `S_StartStaticSound` (`FUN_18002e990`)
takes the first free slot from index 64 or appends one up to 128 without ever comparing the source or the channel —
so two static sounds from one entity both play. The output was replacing them like any named channel, which would
have cut every Original blast short when a second landed; it no longer does for `CHAN_STATIC`. How a STOP matches is
different again and is B416.

## The seed, and the moment a particle is born

A parity audit on 2026-10-04 confirmed four divergences in the collection itself (B469-B472). Each was settled in the
SDK's own `particles.lib`. Its objects (`particles.obj`, `builtin_particle_emitters.obj`, `builtin_initializers.obj`)
carry their C++ symbols, so `CParticleCollection::Init` is named in the binary and does not have to be found by its
strings. *Read in the disassembly; decompiler output used only for shape.*

**The seed is a pointer plus a clock.** `Init( pDef, flDelay, nRandomSeed )` stores `m_bIsScrubbable = nRandomSeed != 0`.
A non-zero seed is kept; a zero one becomes `(int)this` plus `Plat_MSTime()`:

```
mov [rbx+0x2744], r15d          ; seed given
mov [rbx+0x2744], ebx           ; else (int)this ...
call [Plat_MSTime]
add [rbx+0x2744], eax           ; ... + Plat_MSTime()
```

The public `Init( pDef )` passes 0, and so does every client effect (`CNewParticleEffect`'s constructors,
`particles_new.cpp:31-43`). A seeded parent gives the k-th entry of its `children` the seed plus 129 × k, counting
entries that fail to resolve: `lea eax,[r15+0x81]; test r15d,r15d; cmovz eax,r15d; mov r15d,eax`. An unseeded parent's
children are unseeded. So in TF2 two rockets' trails, or a rocket's two children, never share draws, and the seed is in
every index (`particles.h:1782`, `:1791`, `:1800`). **This project's table had no seed term at all**, under a remark
that the scheme "needs no seed argument", so every instance of a system drew identical numbers for particle n. The input,
a pointer and a clock, is something no demo carries. So by D136 a seekable effect takes the engine's seeded path,
with a seed fixed by its identity. `CalculatePathValues` confirms the field: its random bulge reads
`s_pRandomFloats[ ( [this+0x2744] + 0, 1, 2 ) & 0xfff ]`.

**A particle is born at a time inside the step.** The previous reading treated birth as instantaneous. Every particle
of a step was created at the step's end and placed on the control point's newest position. The port's own notes
already said the engine reads control points "at CREATION_TIME", and dismissed that as "the same thing for a spawn". It
is not:

```
C_OP_ContinuousEmitter::Emit   start = curtime − dt, end = curtime (a non-zero duration clamps both to the window)
                               total += ( end − start ) · rate;  n = floor( total ) − emitted
                               CREATION_TIME of the k-th = min( start + k · ( end − start ) / n, end )
C_OP_InstantaneousEmitter      CREATION_TIME = emission_start_time, for every particle, however late it is emitted
GetControlPointAtTime( cp, t ) lerp( m_PrevPosition, m_Position, max( 0, ( m_flDt − ( curtime − t ) ) / m_flDt ) )
Simulate                       first frame: m_PrevPosition = m_Position;  dt < 1e−22 simulates nothing;
                               after a step: m_PrevPosition = m_Position (UpdatePrevControlPoints)
```

`C_INIT_CreateWithinSphere` places at `GetControlPointAtTime( cp, *CREATION_TIME )`, read this time. The offset,
move-between and along-path initializers do the same according to B415's notes on the 2010 `client.dll`; those were not
re-read. At `rockettrail`'s 128 a second on a 66-tick clock, a rocket's two puffs a tick
now sit half a tick and a whole tick along its path. A burst is dated to its start time, so a blast's particles are
already one step old at the end of their first step. **One of this project's own tests had encoded the old dating**: a
constrained burst asserted "half-way along" after two half-second steps, a number that only held while the particle was
born at the end of the first one.

**A control point's orientation is accepted only if it is a frame.** `SetControlPointOrientation` keeps the old axes
unless every pair of forward, right and up is within 0.1 of perpendicular (`particles.h:1616-1640`).

**`RandomInt` has no guard.** `(int)( r · ( nMax + 1 − nMin ) ) + nMin` (`particles.h:1779-1786`) gives 5 or 4 for an
inverted 5..2. The burst emitter's count draw (`C_OP_InstantaneousEmitter::InitializeContextData`) likewise has no case
for a minimum at or above `num_to_emit`, **and needs none, which was missed here until B970**: `InitParams` has already
swapped the two, and has made a negative `maximum emission per frame` `INT_MAX`. Read as the cap it says, that −1 kept
1,323 of the 9,743 shipped systems from making one particle. An operator is what its `InitParams` leaves, not what its
`.pcf` states: read both.

## The follow-ups: the step, the query stream and the unset point

The 2026-10-04 audit's leftovers (B490-B496), each read again in the same objects. *Read in the disassembly; decompiler
output used only for shape.*

**Every collection is seeded, the HUD's included.** B469 left a HUD particle panel's and a model panel's collections at
seed 0, on the argument that they run on wall-clock time. But `Init` never keeps a zero: it becomes `(int)this +
Plat_MSTime()`, distinct for every live collection. A seed of 0 made two panels' copies of one system draw identically,
which the engine never does. The panels now take `ParticleEffects.NextCreatedSeed()`, the creation count through the same
hash `SeedFor` uses: distinct like the pointer, and repeatable given the same order of creation (B490).

**One `Simulate` call is several steps.** The loop in `?Simulate@CParticleCollection@@QEAAXM_N@Z`:

```
step = def+0x204 > 0 ? def+0x204 : 0.1                 ; m_flMaximumTimeStep, "maximum time step"
if ( def+0x208 != 0 and [this+0x2728] <= def+0x210 )   ; m_flMaximumSimTime "maximum sim tick rate", m_nMinimumFrames
    if ( def+0x208 < curtime + dt )  dt = max( def+0x208 − curtime, def+0x20c )   ; "minimum sim tick rate"
    [this+0x2728]++
left = min( dt, step · 10 )
do { m_flDt = min( left, step ); left −= m_flDt; m_flCurTime += m_flDt;
     pre-emitter operators; emitters + InitializeNewParticles; operators } while ( left > 0 )
children: Simulate( dt );  m_flPreviousDt = dt;  UpdatePrevControlPoints
```

The unpack table names the fields: the strings `maximum time step`, `0.1`, `maximum sim tick rate`, `minimum sim tick rate`
and `minimum rendered frames` sit in that order beside the `CParticleSystemDefinition` members `particles.h:2228-2233`
declares. **The name misleads:** "maximum sim tick rate" is a TIME, the most a new collection simulates before it is
drawn, and not a rate. The sub-step size is "maximum time step". The previous control points move only after the whole
call, so each sub-step's `GetControlPointAtTime` lerps from the call's start across a window one sub-step wide. That
is what the engine computes, so it is reproduced. Two results of the float arithmetic are reproduced as well: a declared
0.05 is just over a twentieth, so a quarter second takes six sub-steps, not five; and half a second at 66 a second in
five 0.1 sub-steps emits 32 particles, not 33 (B492).

**The first frame makes particles of its own.** `SimulateFirstFrame` sets `m_flDt = 0` and `m_flPreviousDt = 0.05`,
copies the control points to their previous positions, runs the operators that ask to run before the emitters, and then
creates `min( def+8, [this+100] )` particles — `m_nInitialParticles`, "initial_particles", against
`m_nMaxAllowedParticles` — and runs every initializer on them. It runs before `Simulate`'s `dt` test, so a zero first
step makes them too. `rockettrail` declares `initial_particles 1`, so every rocket's trail starts with one puff before
its emitter has emitted. This port created none (B491).

**And TF2 never draws that frame.** `CNewParticleEffect::Construct` sets the box inside out, minimum 1,000,000 and maximum −1,000,000
(`particles_new.cpp:64-65`), and a `Simulate( 0.0f )` ends before `RecomputeBounds`. `DrawModel` compares `CalcSqrDistanceToAABB` of the box with the
square of the draw distance (`particles_new.cpp:528-539`). Near the origin each axis gives about 1,000,000,000,000 (`mathlib_base.cpp:3020-3059`), so
3,000,000,000,000 in all, against 10,000,000,000 for the default "maximum draw distance" of 100,000 (`particles.obj` `0xd82f0`, *read in the
decompiler*). Nothing exempts a view model's effect. Once this port made the initial particles it also drew them raw, at full radius and alpha: a puff
over half the screen for a rocket the recorder fired (B1080).

**A particle's launch speed is scaled by the PREVIOUS call's length.** `C_INIT_CreateWithinSphere` and
`C_INIT_MoveBetweenPoints` both write `PREV_XYZ = XYZ − velocity · *(collection + 0x40)`, and +0x40 is `m_flPreviousDt`.
The constructor and `SimulateFirstFrame` set it to `0x3d4ccccd`, 0.05, and `Simulate` stores the call's whole `dt` there
after its children. `C_OP_BasicMovement` multiplies the carried gap by `dt / m_flPreviousDt`, so the two cancel: a
particle launched at v moves v · dt in its first sub-step, whatever the call before it was. This port scaled the
initializer by the sub-step and kept `PreviousStep` as the sub-step before, 0 at first, and the movement skipped the
ratio at 0. That agreed for one step at a constant rate and drifted wherever the rate changed (B494).

**A burst at its cap still owes the rest.** `C_OP_InstantaneousEmitter::Emit` takes `share = min( owed, maximum
emission per frame )`, emits `min( share, max_particles − active, num_to_emit · g_nParticle_Multiplier )`, and stores
`owed − share`. The cap loses only the part of the share it refused, and later steps still emit the rest when room frees.
This port zeroed the debt the first time a spawn was refused, which ended a large blast early in a busy collection (B493).

**A seeded collection's initializers draw from a stream, not by particle.** Each `InitNewParticlesScalar` in
`builtin_initializers.obj` reads `[collection+0x2740]`, the query count, stores it plus one, and indexes
`s_pRandomFloats[ ( [collection+0x2744] + count ) & 0xfff ]`, which is the inline `RandomFloat( m_nRandomQueryCount++, … )`.
On a seeded collection, `SimulateFirstFrame` and `InitializeNewParticles` call every initializer that is not scrub-safe
as `InitNewParticlesScalar( i, 1 )` for each new particle, one initializer at a time. So the order of draws is
initializer-major over each emitter's batch. B469's port keyed every draw by `PARTICLE_ID` plus a per-initializer
constant, the four-wide block path, which the unseeded client uses and which a seeded collection never takes. The same
reading settled four details that were carried as guesses:

- **`Color Random` is one draw for all three channels**, as the port had *interpolated*.
- **The sphere's local speed is three draws**, one per axis; the port took one for all three. Its outward speed draws
  only when `speed_max` > 0, so a system without one shifts every later draw by one.
- **`Position Modify Offset Random` counts the seed twice**: `RandomVector( query, … )` computes `seed + query` and calls
  `RandomFloat`, which adds the seed again — `uVar1 = query + seed · 2` in the disassembly. A Valve bug, reproduced.
- **`Lifetime`, `Radius`, `Alpha` and `Rotation Random` are `RandomFloatExp`**, with `lifetime_random_exponent`,
  `radius_random_exponent`, `alpha_random_exponent` and `rotation_random_exponent` (names from the unpack strings, default 1).

A burst's count is drawn in `InitializeContextData` at `Init`, before any particle, so it is query 0 (B495).

**`C_OP_PositionLock` was re-read and agrees, clause by clause** (`?Operate@C_OP_PositionLock@@…`,
`builtin_particle_ops.obj`): the context's previous position is re-seeded whenever it is exactly the origin; delta is
`( m_Position − previous ) · strength`; each particle's share is `min( curtime − CREATION_TIME, m_flDt ) / m_flDt`; the
fade window applies only when `start_fadeout_min < 1`, drawing `pow( r, exponent·4 / 4 )` for both ends; the distance
fade is `d / ( ( 1 − d ) · 3 + 1 )` with `d = min( 1, |pos + moved − cp| / range )`; lock rotation lerps position and
`PREV_XYZ` toward `( current · previous⁻¹ ) · p`; and the context keeps the current position and transform. Three things
differ, none of them a port error. **Operator strength** (the `param_3` multiplying delta, and the `1 − f · strength` of
the windowless branch) is 1 here, because nothing in this project evaluates operator fades. That is a gap shared by
every operator, filed in the list below. **`1 / LIFE_DURATION` is an `rcpps` approximation** in the engine and an exact
division here; the difference is in the twelfth bit. **The window's two draws come from the global SIMD random stream**,
`RandSIMD`, which no replay can reproduce, so they stay keyed by particle and step (D136).

**An unset control point has no axes.** `CParticleCollection`'s constructor (`??0CParticleCollection`) loops the 64
control points and stores every vector — position, previous position, forward, up, right — from `vec3_origin`. This
port filled an unset point with the identity basis, a fallback written for callers without angles, so an initializer
rotating by an unset point's frame moved its particle along the world's axes where the engine moves it nowhere (B496).
**Half read, and so wrong** (B985): the listing was closed once the first loop had said its piece, and 0x2000 bytes on a second one
writes forward (0, 1, 0), up (0, 0, 1) and right (1, 0, 0) over the zeroes. It turned up two months later, in a search of the
constructor for something else. A constructor is read to its end.

## Two fades read names no file states (B971)

Looking for one thing found another. B971 was filed for parameters that `InitParams` changes before they are used. To see which
shipped systems reach any of them, the unpack tables were dumped (`DmxElementUnpackInit<…>` in each object: name, default, type,
offset) beside a census of what the manifest's 9,743 systems state (`particles functions "*"`). *Read from the binary* on one
side, *measured on the shipped files* on the other, and they agree with each other to the letter. We did not agree with either:

- **`fade_out_time_max` and `fade_in_time_max` do not exist.** They are `fade out time max` and `fade in time max`, with spaces, where
  `Alpha Fade and Decay` beside them has underscores. The two commonest fades in the game, 4,348 and 4,075 uses, ran on their
  defaults: every fade out lasted the particle's whole life, and each set the alpha from 1 and not from the particle's own.
- **Why five months of tests passed**: the unit test wrote the same wrong name. It proved the operator reads what the test
  writes. The two were labelled *interpolated* the whole time, and the label was about the arithmetic, so nobody asked the name.
- **Names are matched without case, and old ones are renamed** (`ParseOperators`, `s_RemapOperatorNameTable`, 54 pairs). `lifetime from
  sequence` in 125 systems and `Remap Initial Scalar` in 153 did nothing here for a capital letter. The eleven names this project
  had listed as *"in TF2's client and not in the SDK's library"* are old names in that table; the search had been in one object
  of the library and the table is in another.
- **A definition's own `color` paints blue with its green** (`CParticleCollection::Init`: byte `+0x1e9` stored at `+0x130` and `+0x140`).
  We ignored the attribute, with `rotation` and `sequence_number`.
- **Every function has a window** (`operator start fadein` and four more), which answers two of the items below. A shut operator does
  not run and does not count: each one that runs moves the next one's random entry 17 on.
- **Absent means the table's default**, which for a maximum is a number and not its minimum. No shipped system leaves one out.

### What the other thirty functions do wrong (B984)

*Read from the binary*, `particles.lib`, while building what the files name. TF2's effects are authored against all of these:

- **`Collision via traces` bounces a UNIT direction.** What leaves a wall goes one unit a step times "amount of bounce", whatever it
  came in at. It also takes the fraction of a line a radius longer than the step, and applies it to the step.
- **Its "per frame" mode 2 looks along −x.** The −1000 meant for z is written to the first component, once in the effect's life.
- **`render_rope` on a sprite card is the first particle's color from end to end**: the alpha's pointer is moved on and the tint's is not.
- **`Position Along Path Sequential` between pairs wraps by the count of pairs**, not the last point, which is only the same from 0.
- **`Remap Scalar to Vector` on a rotation writes y and z onto particles four and eight on**, whose own turn then hides it.
- **`emit noise` tests a rate no attribute sets and no constructor clears**, so whether it emits is whatever the heap held. 138
  systems are authored against it emitting.
- **`Color Light From Control Point` adds to the present color**, every step, where "initial" is in its own parameter's name.
- **`Assign target CP` reads a field nothing writes**, `m_nTargetCP`, so its particles all follow point 0; and
  `Lifetime From Control Point Life Time` reads another, so the seventeen systems made for the pair give their particles no life.
  *Wrong*, B1023: `CTFFlameManager` writes both, and the seventeen are its flames (finding 124).
- **`ALPHA2` is written by 53 functions**, and every renderer multiplies by it. *What was believed first*: that none reads it, from the renderers alone; the
  list each asks for has it multiplied in already (`s_GenerateData`; `particles.h:944`; B1040).

*Not checked*: TF2's own `client.dll` for these routines. The library is the SDK's; `color cp override`, stated by 914 functions, is in
the files and not in the library, so the client's is newer in at least that.

## A child's name is not its name

A `.pcf` lists an effect's children as `DmeParticleChild` elements, each with a name and a `child`. On `rockettrail.pcf`, the file this was worked out
from, the two agree, so the name was taken for the reference (B373), with a reason that sounded right: a child may live in another file. It took
three and a half months for a picture to show it wrong. Whoever copied an effect at Valve and pointed the copy at new parts left the entries' names as they were, and in one child of ten the name is
another effect's or nobody's. The engine reads `child` alone (B1205). What hid it: a wrong child is still an effect, and a missing one is a missing detail; and the
parts that were compared with TF2 were the stock weapons', which are the originals the others were copied from. The one that showed it named a system no
file declares, and the reader said nothing.

## What is not established

- **How a stop matches layered static sounds** — B416. The layering itself is settled below.
- **Water.** `UTIL_PointContents( vecOrigin ) & CONTENTS_WATER` decides `ExplosionWaterEffect`, and this project
  does not evaluate BSP contents at a point.
- **Whether any recording anywhere sets `m_iCustomParticleIndex`.** One demo says no. It is decoded and carried
  regardless, so the day one does, the value is there.
- **`GameRules()->TranslateEffectForVisionFilter( "particles", pszEffect )`**, the last thing
  `TFExplosionCallback` does before dispatching. Unread.
- **Draw order.** The engine walks a back-to-front sorted render list; the trail renderer here walks the store's
  order, as the sprite renderer does. Additive glows do not care, a translucent trail would.
- **The visibility scale** (`Visibility Proxy …`), which the engine folds into the render list's radius and alpha.
  Every explosion child declares proxy control point −1, which should mean "off" — *interpolated*, not read.
- ~~Whether `m_nRandomSeed` is fixed or varies per effect instance~~ — **answered 2026-10-04**, below: it varies, a
  pointer plus a clock (B469).
- ~~Operator strength~~ — **read and applied** (B971), above.
- **The debris chunks' size and tint.** They draw, and they dominate the picture in a way TF2's do not.
- **Which `.pcf` the engine actually loads.** `ExplosionCore_` appears in five files —
  `explosion.pcf`, `explosion_high.pcf`, `explosion_dx90_slow.pcf`, `explosion_dx80.pcf` and `bigboom.pcf` — and
  which one wins is a `particles_manifest.txt` and detail-level question this has not looked at.
