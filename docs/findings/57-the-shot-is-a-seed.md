# 57 — a hitscan shot is a seed, and the seed needs Valve's own RNG

**Read 2026-09-20, from the SDK and then from `vstdlib.dll`** (B415). The owner had reported that hitscan effects,
explosion particles and impact decals are all missing; the census in B415 says f12 alone carries 2,176 `CTEFireBullets`,
2,786 `CTETFExplosion` and 2,368 decal events, of which the timeline consumes none.

## The wire carries no bullet paths

`DT_TEFireBullets` (`c_tf_fx.cpp:36`) is nine fields:

```
m_vecOrigin, m_vecAngles[0], m_vecAngles[1], m_iWeaponID,
m_iMode, m_iSeed, m_iPlayer, m_flSpread, m_bCritical
```

No directions, no impact points, no tracer endpoints. The client reconstructs the whole shot:

```cpp
void C_TEFireBullets::PostDataUpdate( DataUpdateType_t updateType )
{
    if ( updateType == DATA_UPDATE_CREATED )
    {
        m_vecAngles.z = 0;
        FX_FireBullets( NULL, m_iPlayer + 1, m_vecOrigin, m_vecAngles, m_iWeaponID,
                        m_iMode, m_iSeed, m_flSpread, -1, m_bCritical );
    }
}
```

**`m_iPlayer + 1`** — the wire carries the player one below the entity index. Reading it straight would attribute every
shot to the wrong player, and on a full server it would still be *a* player, which is the kind of wrong that looks right.

## What the client does with it

`FX_FireBullets` (`tf_fx_shared.cpp`), per bullet of the weapon script's `m_nBulletsPerShot`:

```cpp
RandomSeed( iSeed );                                    // reseeded EVERY bullet
float flVariance = 0.5f;                                // or mult_spread_scale_first_shot on an accurate first shot
x = RandomFloat(-flVariance, flVariance) + RandomFloat(-flVariance, flVariance);
y = RandomFloat(-flVariance, flVariance) + RandomFloat(-flVariance, flVariance);
fireInfo.m_vecDirShooting = vecShootForward + (x * flSpread * vecShootRight)
                                            + (y * flSpread * vecShootUp);
fireInfo.m_vecDirShooting.NormalizeInPlace();
pPlayer->FireBullet( pWpn, fireInfo, bDoEffects, nDamageType, nCustomDamageType );
++iSeed;                                                // the next bullet's seed
```

Three details that a reconstruction gets wrong by default:

- **Two draws per axis, not one.** `RandomFloat + RandomFloat` is a triangular distribution — a uniform one would put
  too many pellets at the edge of the cone.
- **`fireInfo.m_iTracerFreq = 2`** for everything except the minigun: a tracer on every SECOND bullet.
- **The seed is re-applied per bullet and incremented after**, so a shotgun's pellets are a seed *run*, not one draw.

A buckshot weapon with fixed spread enabled takes `g_vecFixedWpnSpreadPellets` instead of the random draws.

## So the RNG has to match bit for bit, and it is not in the SDK

`public/vstdlib/random.h` declares `CUniformRandomStream` with `m_idum`, `m_iy`, `m_iv[NTAB]` and `#define NTAB 32` — the
shape of Numerical Recipes' `ran1`, a Park–Miller generator with a Bays–Durham shuffle — **and not one constant**.
`random.cpp` ships closed.

**Settled in the disassembly of `vstdlib.dll`** (TF2's own, `bin/x64`, imported as the Ghidra project `tf2vstdlib`). The
function's own assert string names the file it came from: `src\vstdlib\random.cpp`.

`CUniformRandomStream::GenerateRandomNumber` @ `0x18000f110`:

```c
iVar7 = iVar7 * 0x41a7 + (iVar7 / 0x1f31d) * -0x7fffffff;
if (iVar7 < 0) { iVar7 = iVar7 + 0x7fffffff; }
...
uVar4 = (int)(iVar6 + (iVar6 >> 0x1f & 0x3ffffffU)) >> 0x1a;   // j = iy / NDIV
m_iy     = m_iv[j];
m_iv[j]  = m_idum;
return m_iy;
```

| constant | as read | value |
|---|---|---|
| IA | `0x41a7` | 16807 |
| IQ | `0x1f31d` | 127773 |
| IM | `-0x7fffffff`, and the `+=` on the negative branch | 2147483647 |
| NTAB | the `< 0x20` guards | 32 |
| NDIV | `>> 0x1a` with the `0x3ffffff` round-toward-zero idiom | 2²⁶ = 67108864 |

**IR is not in the binary, and that is not a missing constant.** Textbook `ran1` is
`idum = IA*(idum - k*IQ) - IR*k`, which the compiler folded to `idum*IA - (idum/IQ)*IM` — valid exactly because
`IA*IQ + IR == IM` (`16807*127773 + 2836 == 2147483647`). Reading the fold as "IR is 0" would be wrong; it is absorbed.

`CUniformRandomStream::SetSeed` @ `0x18000fb10` is two writes: `m_iy = 0`, `m_idum = -|seed|`.

`CUniformRandomStream::RandomFloat` @ `0x18000f9b0`:

```c
iVar1 = GenerateRandomNumber(this);
fVar2 = (float)((double)iVar1 * _DAT_180031df8);
if (_DAT_180031e08 < (double)fVar2) { fVar2 = DAT_180031e00; }
return (param_2 - param_1) * fVar2 + param_1;
```

Read out of memory rather than assumed:

| address | type | value | |
|---|---|---|---|
| `0x180031df8` | double | `4.656612875245797E-10` | AM, which is 1/2147483647 |
| `0x180031e08` | double | `0.99999988` | the clamp compare |
| `0x180031e00` | float | `0.9999999` (`0x3f7ffffe`) | RNMX, substituted |

**The widening is load-bearing**: the product is rounded to `float` FIRST and then widened back to `double` for the
comparison. Comparing in double throughout would clamp on a different set of inputs.

The warm-up is `NTAB + 7` = 39 iterations filling `m_iv` backwards, which Ghidra shows unrolled eight ways.

## Normalising the direction is not a division

`fireInfo.m_vecDirShooting.NormalizeInPlace()` reaches `VectorNormalize` (`public/mathlib/vector.h:2239`), and on a PC
that is the Intel branch:

```cpp
float sqrlen = vec.LengthSqr() + 1.0e-10f, invlen;
_SSE_RSqrtInline(sqrlen, &invlen);
vec.x *= invlen;  vec.y *= invlen;  vec.z *= invlen;
return sqrlen * invlen;
```

`_SSE_RSqrtInline` (`vector.h:2224`) is `rsqrtss` plus one Newton step, `x·(3 − x²·a)·0.5`. **Neither half is
cosmetic.** The `1.0e-10f` is added to the SQUARED length and is the divide-by-zero guard — it is what makes a zero
direction answer zero instead of `NaN`. And the estimate carries about a part in ten million of error that
`1/sqrt(len)` does not, so a true reciprocal gives a direction that is right and different in the bits.

Reproduced exactly in `Tf2DemoSalvage.Scene.VectorMath`, `rsqrtss` included, because .NET exposes the same
instruction as `Sse.ReciprocalSqrtScalar` — the idiom `IvpConstraintGroup` already uses for IVP's own copy of it.
**Three other readings of this function already exist in the repository** (`PlayerGibs.Unit`, `ViewFrustum`,
`StudioBones`), each dividing by the length; consolidating them changes what they answer in the last bits and is
left as its own change.

## What is rebuilt, and what is filed instead

`Tf2DemoSalvage.Scene.FireBulletsSpread.Directions` reproduces the random branch: the per-bullet reseed, the two
draws per axis, the composition against Valve's own basis and the normalise. **Two of Valve's branches are quoted
there and deliberately NOT reproduced**, because each needs data this layer does not have:

| branch | `tf_fx_shared.cpp` | what it needs |
|---|---|---|
| fixed weapon spread | 314-340 | `DMG_BUCKSHOT` from the weapon script, `nBulletsPerShot > 1`, and the server's `IsFixedWeaponSpreadEnabled` |
| first-shot accuracy bonus | 344-367 | `m_flLastFireTime` and `curtime`, neither on the wire, plus `mult_spread_scale_first_shot` |

The second one matters more than it looks: when the bonus applies, `flVariance` can be **zero**, and the guard
`if ( flVariance != 0.f )` then takes no draws at all — the stream is not advanced. A reconstruction that always
draws would be wrong for exactly the shots a player notices most.

*Since then:* the fixed pattern is ported for every shot, and the first-shot bonus for the one player it can apply to (below).

**There is no oracle for this loop, unlike the RNG under it.** `FX_FireBullets` lives in `client.dll` and is not
exported; calling it would need a live `CTFPlayer`, a weapon-info handle and the entity list. So
`FireBulletsSpreadConformanceTests` pins the reconstruction's SHAPE — zero spread is the aim vector exactly, a
shotgun's pellets are a seed run, four draws in the order x, x, y, y, every direction a unit vector — against a
stream that *is* oracle-verified. That Valve composes them in this order is read from the source above and nothing
in the suite re-checks it.

*Evidence class: read from the SDK for the call path and the spread loop, read from the shipped binary's
disassembly and its memory for every RNG constant.* *Not established*: whether
`mult_spread_scale_first_shot` appears on any weapon a demo in this corpus carries; and whether any corpus shot
takes the fixed-spread branch, which cannot be answered before weapon scripts are read.

### The recorder's own shots are his prediction's, and no demo holds them (B945, 2026-12-25)

*Read* (published source). The server leaves the shooter out of `CTEFireBullets` and of his weapon's sound: both filters use
prediction rules (`SuppressHostEvents`, `physics_main.cpp:1999`; `basecombatweapon_shared.cpp:1902-1959`). His client makes them
as it runs his command, and it runs his commands in a demo too, because a point-of-view demo records them. So a parser that
looks for the recorder's shots in the file finds other players' and never his.

That holds while he predicts his weapons, which is the default: the server suppresses him only `if ( IsPredictingWeapons() )`
(`player.cpp:3355-3358`, `:3523`; `physics_main.cpp:1997`). A recorder who played with `cl_predictweapons 0` is sent his own
shots, and a client playing that demo predicts them as well. *Not measured:* no demo known to be one; read this way TF2 doubles
them too.

What the client's own call has that the wire's has not:

- **The weapon.** `FX_FireBullets` gets a `pWpn` only here. That opens the first-shot bonus (`tf_fx_shared.cpp:344-367`: the
  shot's first bullet goes straight when the last shot is more than 0.25 s old for a weapon of several bullets, 1.25 s for one
  of a single bullet, unless `mult_spread_scale_first_shot` gives it a variance) and `fixed_shot_pattern`. Every other shot in a
  demo is drawn without them, in TF2 too. `mult_bullets_per_shot` is not one of these: it is asked of the shooter's active
  weapon (`tf_fx_shared.cpp:271`, `:303-306`), so a shot off the wire has it as well.
- **The seed** is the command's prediction seed `& 255` (`tf_weaponbase_gun.cpp:492-507`), and **the angles** are his view plus
  his punch angle, roll included, which the wire's shot zeroes. The punch is predicted as well: a spring that decays each
  command (`gamemovement.cpp:1211-1241`), a kick from the weapon script, a landing's roll.
- **The spread** is `GetWeaponSpread`'s, and differs by weapon: a minigun starts at 1.5 times and narrows to 1 over its first
  second (`tf_weapon_minigun.cpp:1019-1037`), an Ambassador recovers over a second (`tf_weapon_revolver.cpp:187-201`), and
  `mult_spread_scales_consecutive` widens each shot held.
- **The tracer** starts at his view model's muzzle, 4 units right and half a unit down (`fx_tracer.cpp:158-171`).

**A command runs many times and plays once.** The client reruns every command the server has not acknowledged, each frame.
Sounds and effects belong to the first run (`IsFirstTimePredicted`, `prediction.cpp:1208`). The tracer count is not guarded: a
rerun of a minigun's shot moves it, so which bullet of the next shot shows a tracer depends on how many commands were
outstanding. A command run while the server is paused runs with a frame time of 0 (B949); it is still one command, so it fires
nothing twice.

**The first run is usually in the frame's first of two predictions.** A frame that reads a delta predicts before the entities are
read and again at its end (finding 118). A list cleared at each prediction held only the second's, which is how the
recorder's landing sounds had been lost since they were ported.

*What was believed first and was wrong:* the entry said his muzzle flash was missing with the rest. It was there: the server
sends him his view model's flash counter (`m_nMuzzleFlashParity`), which his client also raises itself, so the port had to
stop the packet's copy from flashing it a second time.

*What the counts could not show:* the client also raises the counter on his world weapon, which the engine never looks at because
that weapon is not visible to him (`c_baseanimating.cpp:3567-3572`). The port drew it, a second flash in the air beside the
gun, with every number right. The first picture showed it.

**A swing meets boxes.** `CTFWeaponBaseMelee::Smack` traces a line and then a cube under `MASK_SOLID`, which has no
`CONTENTS_HITBOX`, so a man and a building stop it with their collision boxes and never their hitboxes (engine.dll
`ClipRayToCollideable`, `0x18018f510`), and the mark's surface is the model's own `$surfaceprop`. No demo of 26 held a hit sound
of the recorder's own swing.

**The client is wrong about his clip after every shell, and TF2 knows it.** A reload's round reaches the clip through a view
model animation event (`tf_weaponbase.cpp:4978`), which runs outside prediction. The next packet disagrees with what the client
predicted, the engine calls that an error, and it runs the outstanding commands again from the packet. Without that compare
a rocket fired in the same frame as the packet found an empty clip and was never made. *What was believed first and was wrong:*
that a count of shots at one tick a frame was a count of shots. A viewer's frames are longer, and at 30 a second one rocket in
six was missing with every earlier number right.

**A sound's name can change as it is emitted.** `CBaseEntity::EmitSound` first asks the entity to modify it
(`SoundEmitterSystem.cpp:1235-1252`), and a player asks the weapon in his hands, so the Original turns the stock launcher's reload
into Quake's though its view model's event names the stock one. The probe listed a reload sound as made, and it was: the wrong
one. Only the shipped wave matched against TF2's own recording showed it.

**Hiding the view model silences nothing.** The first film was made with `r_drawviewmodel 0`, so its reload was taken for another
sound than the view model's, and its two pictures of lateness for a different place in the reload. A second film with the view model
shown has the same sounds at the same ticks, all but one refusal (B1031). Against the next shot in the same film the reload is where ours is: two films start at different
parts of a picture, so a sound is timed against its neighbors, not against the film's start. And a call the client makes can still do nothing: his
Scottish Resistance detonates its bombs on the client too, whose explosion and screen shake are both empty there.

Which weapons this covers, how many shots each made beside the server's count, and what is missing: `docs/RISKS.md` B945.

### `RandomInt`'s mapping, read and measured (B733, 2026-11-20)

Listed above as not established, and ported for a year as `minimum + draw % span` — "the obvious reading and not an
observed one". The spectator bar's tips gave it a caller whose answer is visible, so it was read: `RandomInt` at
`0x18000fb70` (the exported global `RandomInt` is a thunk through the global stream's vtable, slot `0x10`). In unsigned
32 bits: `span = high - low + 1`; **a span of 1 or less answers `low` with no draw** — a one-value range, a reversed one,
and the whole `int` range, whose span wraps to 0 — and so does a difference above `0x7fffffff`. Otherwise
`maxAcceptable = 0x7fffffff - 0x80000000 % span`, and **every draw above it is refused and drawn again**; the answer is
`low + draw % span`. The old port was wrong both ways: it took a draw for `RandomInt( 5, 5 )` — moving the stream for
every later caller — and divided by zero on `RandomInt( 0, -1 )`.

*Measured:* the `vstdlib-random int` probe calls the shipped export and the port over fifteen ranges (the last three
added in review to reach the `difference > 0x7fffffff` branch), twenty rounds, seven seeds — 2,100 calls, all equal; the old port disagreed on the second call of seed 0. *Read from the shipped binary's
disassembly* for the rule. One approximation stays, in `ScriptWaveDeck`: it stores one draw of `RandomInt( 0,
0x7ffffffe )` (which refuses nothing, since `maxAcceptable` there is `0x7ffffffe`, the generator's own ceiling) and takes
it mod the wave count at play time. The engine takes no number at all when one wave is AVAILABLE (a span of 1) —
every sound of a one-wave entry and the last card of every deal of a longer one — so there ours takes one number more;
with more waves the engine refuses a draw with probability `(2^31 % count - 1)` over the `2^31 - 2` numbers, about
4.7e-10 for three.
Filed as its own divergence, **B782**, with why it is structural: the deck is dealt at play time (B503-B505).

**Fixed the same day, by moving the draws rather than the deal** (B782). Re-reading `GetParametersForSound`
(FUN_180003370) for the fix settled which of the two orders was the engine's: the deal is not a step after the draws
but INSIDE them — volume, pitch, FUN_180005680's pick and its clear, soundlevel, one call — and the client makes that
call when it emits, so in a viewer it belongs where the sound plays. A sound now carries its stream's position (seed
and numbers made) instead of a number, and the deal draws all four there. What that cost is a chain: two sounds on one
stream (a shrapnel then its impact, a scrape's own draw then its patch's) are no longer independent, because how many
numbers the first takes decides where the second starts — the deal replays the first with the count it was dealt.
*Read from the shipped binary's disassembly* for the order; *measured* that f12's only explosion script fixes every
range (volume 1, pitch 100, soundlevel 95), so on that demo the fix changes no value at all.
