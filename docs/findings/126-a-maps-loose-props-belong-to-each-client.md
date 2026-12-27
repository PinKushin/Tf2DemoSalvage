# A map's loose props belong to each client

B1037, 2026-12-25. *Read* from the published source unless a claim says otherwise.

A bottle on a crate in a TF2 map is in no demo and on no server. The server spawns it, sees that it is for show, and removes it. Each client then reads the
map's entities for itself, makes the bottle, and lets its own physics settle it (`C_PhysPropClientside::RecreateAll`, `physpropclientside.cpp:178-186`, called
from `cdll_client_int.cpp:1682-1687`). No two players' bottles need lie the same way.

## Which are the client's

`Initialize` decides (`physpropclientside.cpp:233-332`). A `prop_physics_multiplayer` is the client's when its mode is 3, set on the map or in the model's own
`prop_data`; one that names no mode is, when its box is smaller than `sv_pushaway_clientside_size` cubed (`props_shared.cpp:666-682`). That number is the server's, so
the same map can leave a prop to the client on one server and not on another. One marked for the server stays the server's, one with no solid is refused, and so is
one whose model the server never precached (`c_baseentity.cpp:1130-1143`).

A map's keys are read twice over. The class compares a key as it is written and hands what it does not know to its base, and only the base cuts off the `#` that
Hammer puts on a key it has twice (`baseentity_shared.cpp:320-329`). So `rendercolor#2` colors a prop and `skin#2` does nothing. A map that leaves `fademindist` out has given 0, and the prop never
fades; −1 is what makes it fade by the watcher's `r_propsmaxdist`.

*Measured* over the 244 maps installed here (`client-props`): 137 have such a prop, 114 have one the client keeps. Of 1,734, the client keeps 1,330; 396 are the
server's by mode, 3 by flag, and 5 have no solid. Of those kept, 627 are one bottle and 277 one crushed can; 206 start asleep and 24 never move; 3 can break. The
most on one map is 61, on `cppl_gavle`.

## What moves one

- **A shot or a swing**, by 4000 along its line where it struck, whatever the gun (`:537-601`). Then a guess at the damage: 30 for a bullet alone, 50 for all else.
  It does not stop there: see the next section.
- **An `env_explosion`** (`c_te_explosion.cpp:56-90, 166-174`). A rocket or a pipe does not: its explosion is another effect, `C_TETFExplosion`, which never looks.
- **Not a player.** The code to push them aside is there (`PerformObstaclePushaway`, `obstacle_pushaway.cpp:283-334`), but TF2 calls it nowhere, and
  their collision group does not meet a player's (`gamerules.cpp:685-689`). A player walks through one. *Checked in the shipped*
  `client.dll` (PE stamp `6b243606`): nothing but their constructors reads `sv_pushaway_clientside`, `sv_pushaway_force`, `sv_pushaway_max_force` or
  `sv_pushaway_min_player_speed`. The control: `cl_phys_props_max` and `sv_pushaway_clientside_size` each have a reader (rva `0x2f3517`, `0x2fdc63`).
- **A corpse or a gib that falls on it**, and it them. All are made in the client's one environment, `physenv`, and the game rules let them meet
  (`gamerules.cpp:692-717`).

`func_proprrespawnzone`, which puts lost ones back, is on none of the 244 maps. The code for a prop to leave blood where it strikes is used by none of the 1,330.

## What one breaks into, and how many there can be

Its own model's `break` pieces, or as many of a kind of generic ones as its `prop_data` says (`props_shared.cpp:899-1220`). A piece fades with distance as its maker does unless it has a
range of its own, wears its maker's skin if it has that many, and leaves at 100 a second away from the middle. A generic one is turned by quarters until its longest side lies
along what it came from (`AlignBoxes`, `:102-139`).

A gibbed player's pieces, what an animation throws, these pieces and the map's props are one class, `C_PhysPropClientside`, and one count: `cl_phys_props_max`, 300. The map's own are made whatever the
count says; nothing else is made once it is reached (`physpropclientside.cpp:44-53`). So a map with 300 bottles on it has no gibs. What breaks is still counted while its pieces are made, for it is released
after them. Two more limits are of the pieces alone: the watcher's `props_break_max_pieces` for one thing that breaks, and the server's `props_break_max_pieces_perframe`, which lets one more be made than it
says.

## A shot goes through a prop, and through the dead

B1061, 2026-12-26. A bullet fired at a bottle marks the wall behind it. No trace of a client's meets a loose prop, a corpse or a gib. *Read* (engine.dll of 2026-12-23, by
disassembly): `CEngineTrace::TraceRay` (`0x180192780`) asks for one list of entities, and the client's trace names it as `PARTITION_CLIENT_SOLID_EDICTS`
(`CEngineTraceClient::SpatialPartitionMask`, `0x1800185b0`). *Read* (published source): all three kinds are on the other list, `PARTITION_CLIENT_RESPONSIVE_EDICTS`
(`physpropclientside.h:32`, `c_baseanimating.cpp:1804-1809`).

They are looked for afterward. Every impact, whoever fired, sweeps its own line from start to end over the responsive list (`Impact`, `fx_impact.cpp:122-130`):

- The first one hit is pushed, and nothing past it (`:36-69`). A corpse is hit by its hitboxes on the ragdoll's bones, and the push goes to the body whose hitbox it was
  (`c_baseanimating.cpp:5206-5251`): 4000 along the line, as for a prop (`C_TFRagdoll::ImpactTrace`, `c_tf_player.cpp:646-676`). A blast throws a corpse by 4000 times its trace
  where a prop or a gib takes 500.
- A corpse made on this very tick is left alone: "the forces were already applied on the server" (`fx_impact.cpp:49-51`).
- The wall behind keeps its mark and its sound, and throws off no dust and no ricochet, since the hit makes `Impact` return false (`:181-184`).

*The wrong turn*: the first version of this had a client's own bullet stop at a bottle, and swept only for the shots the server sent. It followed from `C_PhysPropClientside` having a
solid and a collision group, and from the name `ImpactTrace`, which reads as the trace that hit it. What settled it was asking which list the trace looks in; the SDK
declares the mask and the engine alone holds its value.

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

Small is not nothing: 74 copies of 5 MB made 368 on `cppl_gavle`, two fifths of it rocks and walls that never move (B1064). They could not be shared, it was thought, since each names the environment and the
environment's clock is never the same twice. That holds only while a copy is judged by all it reaches. Judged by its own fields a rock is as it was, whatever its environment says, and the copy need only
know which environment is meant when it is woken. A snapshot now holds what changed since a whole one, and the 74 hold 135 MB with the client's everything else, where that alone held 277.

IVP gives each object a core of its own, a wall too (*read*, vphysics.dll `FUN_180072c70`), so TF2 pays for them as well, once.

One environment for all, copied with the client, and the replay, the record and the fresh environment every 30 seconds are gone (D305).

*Found by it*: the environment must run while it is empty. A first `Simulate` takes two steps and every other one, so a corpse made in an environment that had waited for it fell
three times as far in its first frame. TF2's has run since the level began (`physics.cpp:427-447`).

*Measured*: on `cp_snakewater_final1` all 12 lie still after 100 ticks, on `cp_granary` all 44 after 187. On `cp_gullywash_final1` one of 17 never does: a can
wedged at (61, 2109, 272) turns by less than can be seen, for as long as the demo was played. Whether TF2's own rests there is not known.

## Two wrong turns, both the test's

A synthetic can rocked for ever, and its inertia was the fault: 1 for each kilogram, that of a box two and a half metres across. Given its own it lay still, but dropped from
60 units it sank 6 into the floor and slid away. The fault there was one byte. A compact surface says how far its corners reach as it turns
(`max_factor_surface_deviation`), and the fixture left it 0. IVP then takes the can for a ball at its middle and does not look for a corner's
collision until it is past. Real models carry the byte, so nothing drawn was ever wrong.
