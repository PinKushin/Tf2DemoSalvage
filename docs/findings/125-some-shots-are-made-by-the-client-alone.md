# Some shots are made by the client alone

B1032, 2026-12-25. *Read* from the published source unless a claim says otherwise.

A medic's syringe is not an entity in a demo. The server flies one for the hits, keeps it from every client, and sends an effect with a place, a velocity and a
lifetime. Each client makes its own, a `C_LocalTempEntity`, and the two never meet again. A viewer that draws what the demo carries draws a medic firing
nothing, and this one did until B1032.

## Four ways of asking

- **The syringe**: the effect `ClientProjectile_Syringe` (`tf_projectile_nail.cpp:80-145`). The place sent is by the shooter's eyes. The client does not use it
  for anyone but the local player: it starts the syringe at the `muzzle` of the gun it is drawing (`tf_projectile_base.cpp:304-330`). A shooter it has no
  current entity for gets none. *Measured*: 62 of 206 on one 2012 recording.
- **The recorder's own syringe** is not sent to him at all. His client makes it as it predicts the shot (`FireNail`, `tf_weaponbase_gun.cpp:604-642`), from his eyes
  while he looks through them and from the muzzle when he is drawn.
- **The Dragon's Fury's fireball** is an entity, and still is not what is seen. The entity is hidden, and the client flies a local copy from the place and
  velocity it was born with (`tf_projectile_dragons_fury.cpp:458-513`). The comment there says why: a client does not delay an entity's removal the way it
  delays its movement, so an effect tied to the entity ended in the wrong place.
- **The Bison's and Pomson's rings** were sent like syringes before they became entities (`tf_projectile_energy_ring.cpp:387-441`). *Measured*: no demo at hand
  carries one, so that port is tested on demos made for it.

## What does not look intended, and is ported as written

- **The fireball never waits.** The code means to hold it back by the interpolation time, and sets that time only after finding an attachment named `empty`. The
  model TF2 sends for it is a rocket's, whose one attachment is `trail` (*measured*, from the demo and the shipped model). `GetProjectileModelName` does say
  `models/empty.mdl` (`tf_projectile_dragons_fury.cpp:167`), but its `Spawn` runs the rocket's, which sets its own `ROCKET_MODEL`
  (`tf_projectile_rocket.cpp:51-55`). So the function returns first, the time stays zero,
  and the fireball leaves on the entity's first think.
- **A syringe can pass a wall for up to four frames.** With `cl_fasttempentcollision` at 5 it traces on every fifth frame, back to where it last traced
  (`c_te_legacytempents.cpp:295-625`). It then stops where the wall is, so what is seen is a syringe that overshoots and comes back.
- **An old ring is the gun's.** The effect names the gun and not the man, so the ring's trace is given that. `PassServerEntityFilter` (`util_shared.cpp:212-235`)
  passes over what owns the entity given, so it still leaves its shooter out; what he owns himself it stops at, where a syringe passes it: a medic's own projectile
  shield (`tf_weapon_medigun.cpp:2870`). His buildings are not such: they have an `m_hBuilder` and no owner, and stop both.
- **The server's syringe and the shooter's go different ways.** Each side draws its own random spread. *Measured* on a session recorded from both sides: eleven
  each, the same start, the same mean direction, no two alike. What the shooter sees hit is not what the server counted.
- **For one winter the lifetime was not sent.** *Measured*: ten demos from 2011-12-28 to 2012-03-09 leave out the field that carries it, where demos before
  and after say 6 seconds. Today's code reads that as zero, one frame. What the client of that winter did is not known here.

## The wrong turn

The first probe could not find the guns' muzzles on a real demo, and the fault was the probe's and not the port's. It had built its players with no
appearance: it passed nothing where the game's face data goes, and the builder answers that with "no model" and no complaint (B1035). Mended, it still had no
list of the demo's models, so no gun had one, and it reported syringes a median of 20 units from the eyes: that is the place sent, 16 ahead, 6 aside and 8 down.
The number looked like a hand and was written down as one, here too, until review 1 measured it again. From the guns the median is 33, and 46 at most, over 349
syringes. Not all leave a gun: a man killed since he fired holds none, and his leaves the place sent. The same rig had measured B945's impacts, and once mended
it found a pan striking a wall that it had missed.

## Compared with TF2

*Observed*, 2026-12-25, films of TF2 beside this viewer's, by eye: a recorder's own syringes in first person, another medic's in a SourceTV demo with their
trails, crit trails and the ones left standing, and a fireball's burst, glow and puffs. All three match. The recorder's own from outside him, where it leaves the muzzle, is not compared. The demos and ticks are in RISKS B1032. A ring, which today's TF2
makes only for a demo that carries one, is not compared.
