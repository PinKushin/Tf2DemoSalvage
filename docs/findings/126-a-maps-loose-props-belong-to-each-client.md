# A map's loose props belong to each client

B1037, 2026-12-25. *Read* from the published source unless a claim says otherwise.

A bottle on a crate in a TF2 map is in no demo and on no server. The server spawns it, sees that it is for show, and removes it. Each client then reads the
map's entities for itself, makes the bottle, and lets its own physics settle it (`C_PhysPropClientside::RecreateAll`, `physpropclientside.cpp:178-186`, called
from `cdll_client_int.cpp:1682-1687`). No two players' bottles need lie the same way.

## Which are the client's

`Initialize` decides (`physpropclientside.cpp:233-332`). A `prop_physics_multiplayer` is the client's when its mode is 3, set on the map or in the model's own
`prop_data`; one that names no mode is, when its box is smaller than `sv_pushaway_clientside_size` cubed (`props_shared.cpp:666-682`). One marked for the server
stays the server's, and one with no solid is refused.

*Measured* over the 244 maps installed here (`client-props`): 137 have such a prop, 114 have one the client keeps. Of 1,734, the client keeps 1,330; 396 are the
server's by mode, 3 by flag, and 5 have no solid. Of those kept, 627 are one bottle and 277 one crushed can; 206 start asleep and 24 never move; 3 can break. The
most on one map is 61, on `cppl_gavle`.

## What moves one

- **A shot or a swing**, by 4000 along its line where it struck, whatever the gun (`:537-601`). Then a guess at the damage: 30 for a bullet alone, 50 for all else.
- **A shot the server fires** meets none, for the server has none. The client sweeps the shot's line again when its impact arrives and pushes what is on it
  (`fx_impact.cpp:74-132`).
- **An `env_explosion`** (`c_te_explosion.cpp:56-90, 166-174`). A rocket or a pipe does not: its explosion is another effect, `C_TETFExplosion`, which never looks.
- **Not a player.** The code to push them aside is there (`PerformObstaclePushaway`, `obstacle_pushaway.cpp:283-334`), but TF2 calls it nowhere, and
  their collision group does not meet a player's (`gamerules.cpp:685-689`). A player walks through one. *Checked in the shipped*
  `client.dll` (PE stamp `6b243606`): nothing but their constructors reads `sv_pushaway_clientside`, `sv_pushaway_force`, `sv_pushaway_max_force` or
  `sv_pushaway_min_player_speed`. The control: `cl_phys_props_max` and `sv_pushaway_clientside_size` each have a reader (rva `0x2f3517`, `0x2fdc63`).
- **A corpse or a gib that falls on it**, and it them. All are made in the client's one environment, `physenv`, and the game rules let them meet
  (`gamerules.cpp:692-717`).

`func_proprrespawnzone`, which puts lost ones back, is on none of the 244 maps. The code for a prop to leave blood where it strikes is used by none of the 1,330.

## A world that could be copied after all

A seek here lands on a copy of the client made earlier. A physics environment was thought too large and too tangled to copy. So the corpses had one of the view's own,
replayed or read from a record made in the background (D179, D181), and the first version of these props another: a copy held how each prop was when its environment started,
and every frame and blow since, and played those again. It was exact, and it kept a corpse and a bottle in two worlds, where they could not touch.

Three things stood in the way, and each was small:

- **Depth.** The copier called itself for every object it met, and a pair leads to a pair leads to a pair. It keeps a list of what is left to fill now.
- **Size.** 45 MB on `cp_snakewater_final1`, nearly all of it the map's shapes, which nothing writes. Shared, they are out of it; and the lists a map's object may one day
  need are made when it does. What is left is 1.4 MB, and 5.6 MB on `cppl_gavle`
  (`docs/measurements/2026-12-26-one-physics-environment.md`).
- **Who calls whom.** The environment's parts call one another through delegates, and a copy's called the original. A type now says that its own are to be
  the copy's. The dictionaries keyed by such parts keep their order, because a part carries its hash with it.

One environment for all, copied with the client, and the replay, the record and the fresh environment every 30 seconds are gone (D302).

*Found by it*: the environment must run while it is empty. A first `Simulate` takes two steps and every other one, so a corpse made in an environment that had waited for it fell
three times as far in its first frame. TF2's has run since the level began (`physics.cpp:427-447`).

*Measured*: on `cp_snakewater_final1` all 12 lie still after 100 ticks, on `cp_granary` all 44 after 187. On `cp_gullywash_final1` one of 17 never does: a can
wedged at (61, 2109, 272) turns by less than can be seen, for as long as the demo was played. Whether TF2's own rests there is not known.

## Two wrong turns, both the test's

A synthetic can rocked for ever, and its inertia was the fault: 1 for each kilogram, that of a box two and a half metres across. Given its own it lay still, but dropped from
60 units it sank 6 into the floor and slid away. The fault there was one byte. A compact surface says how far its corners reach as it turns
(`max_factor_surface_deviation`), and the fixture left it 0. IVP then takes the can for a ball at its middle and does not look for a corner's
collision until it is past. Real models carry the byte, so nothing drawn was ever wrong.
