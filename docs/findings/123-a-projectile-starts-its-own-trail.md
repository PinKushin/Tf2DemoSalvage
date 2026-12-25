# A projectile starts its own trail

B1025, 2026-12-25. *Read* from the published source unless a claim says otherwise.

No message in a demo names a pipe's red streak or a crit rocket's glow. Each projectile's client class starts its own particles as the client makes the
entity, from a few networked fields: its team, `m_bCritical`, `m_iDeflected`, its launcher and its owner. So the viewer had to make each class's decision
to draw any of them, and until B1025 it made one, for a plain rocket.

## Two families, two habits

- **Rockets** (`CTFBaseRocket::OnDataChanged`, `tf_weaponbase_rocket.cpp:222-232`) call a virtual `CreateTrails` when made and when the deflect count moves. The
  base's is empty. The soldier's rocket, the flare and the energy ball each have one.
- **Pipebombs** (`tf_weapon_grenade_pipebomb.cpp:237-341`) call `CreateTrailParticles`, whose names are virtual. Jars, the cleaver, the Sandman's ball, thrown
  bread and most spells are pipebombs in the code, so a crit jar glows with a pipe's glow.
- **An arrow's** `OnDataChanged` replaces the rocket's and calls no base (`c_tf_projectile_arrow.cpp:63-82`), so it never reaches `CreateTrails`.

## What does not look intended, and is ported as written

- **A rocket sent back smokes twice.** Its `CreateTrails` keeps a pointer to the crit's glow alone, and stops only that (`c_tf_projectile_rocket.cpp:55-59`,
  `:131-141`). The first smoke goes on beside the second. The pipe and the flare keep both and stop them.
- **A ring never shows a crit.** The Bison's and the Pomson's ask `IsCritical()`, whose field the base projectile's table does not send
  (`tf_projectile_base.cpp:32-44`), so on the client it is always false.
- **The Bison and Pomson have their two colors the other way round** to every other gun: `GetParticleColor( 0 )` then `( 1 )` where the function knows 1 and
  2, and anything but 1 is the second color (`tf_projectile_energy_ring.cpp:348-349`, `tf_weaponbase.cpp:6592-6634`).
- **Thrown bread names a trail nobody made.** `trail_basic_red` and `trail_basic_blue` (`tf_weapon_throwable.h:161`) are in none of the 136 `.pcf` files TF2
  ships, by a search of each, so TF2 draws none for it, and a map load here does not ask for them. Every other name a projectile can ask for is declared.
- **A sticky's arrival at `sticky_arm_time` is a second effect**, once, from `Simulate` (`:345-372`), in its own team's color. A sticky
  pushed by an airblast keeps its color; a pipe takes the color of whoever sent it back (`:202-210`).

## What it replaced

The rocket's trail had a step of its own, which on a seek replayed the flight as a straight line from its first place. That is right for a rocket and wrong for
anything that falls. The step every other effect takes needed only the place of each projectile on each of the last 267 ticks (4 seconds) before the
landing, which is longer than the window the seek poses. Each player's place was already kept.
