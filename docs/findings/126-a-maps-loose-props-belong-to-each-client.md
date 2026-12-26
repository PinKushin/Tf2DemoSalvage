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
  their collision group does not meet a player's (`gamerules.cpp:685-689`). A player walks through one. *Not checked* in the shipped `client.dll`.

`func_proprrespawnzone`, which puts lost ones back, is on none of the 244 maps. The code for a prop to leave blood where it strikes is used by none of the 1,330.

## A world that cannot be copied

A seek here lands on a copy of the client made earlier. A physics environment is too large and too tangled to copy. So a copy holds how each prop was when the
environment started, and every frame and blow since; the first to need the environment makes one and plays those again. It is deterministic, so it ends in the
same place to the last bit, the knocks heard on the way included. Once all lie still the environment is let go, and the list with it.

*Measured*: on `cp_snakewater_final1` all 12 lie still after 120 ticks, on `cp_granary` all 44 after 150. On `cp_gullywash_final1` one of 17 never does: a can
wedged at (61, 2109, 272) turns by less than can be seen, for as long as the demo was played. Whether TF2's own rests there is not known. Its list would have grown for the whole
match, so an environment gives way to a fresh one after 30 seconds, the props going on as they were.

## Two wrong turns, both the test's

A synthetic can rocked for ever, and its inertia was the fault: 1 for each kilogram, that of a box two and a half metres across. Given its own it lay still, but dropped from
60 units it sank 6 into the floor and slid away. The fault there was one byte. A compact surface says how far its corners reach as it turns
(`max_factor_surface_deviation`), and the fixture left it 0. IVP then takes the can for a ball at its middle and does not look for a corner's
collision until it is past. Real models carry the byte, so nothing drawn was ever wrong.
