# The marks that were there before the demo

B1263, 2026-12-30. On `ctf_2fort` TF2 has three orange patches of paint on the tower over the bridge, and the viewer had none. The map's overlays, which the viewer draws, are all there, and none of them is that paint. The patches are `infodecal`s, entities of the map and no overlays.

**They come by a message nobody listened to.** A hole from a bullet is a temp entity. A mapper's `infodecal` is not: the server shoots it once as the level starts (`CDecal::StaticDecal`, `world.cpp:142-217`) and what it says, `svc_BSPDecal`, goes into the signon, the block every joining client is given first. The viewer had long decoded that message, bit for bit, since a wrong width in it
once broke whole packets (B16, B489), and nothing took what it said. *A message that decodes is not one that is used.*

*Measured* in the 244 maps installed here: 30 have such marks, 711 in all, 358 of them petals and confetti on `koth_los_muertos`.

**The same message carries more than the map's.** As a player starts to record, his client writes every mark then on its walls into the demo (`DemoFileWriteBSPDecals`, engine.dll of 2026-12-23, `0x180076720`), so that who watches it sees the blood from before. One local demo of 2011 opens with 129.

*Read* in the same engine:

- `ProcessBSPDecal` (`0x1801fce90`) shoots the mark as it reads the message, not as an event, and not at all with `r_decals 0`. On an entity it takes the model whose index the message has, not what the entity wears by now, and the place is in that model's own frame.
- One bit says "low priority". Without it the mark is permanent. **The recorder writes that bit as 0 for every mark**, whatever it was: a bullet hole that would have been pushed out in a minute stays for the whole demo.
- A permanent mark takes a slot of the pool, is not among those `r_decals` counts, and is passed over by the overlap test and by the ring that looks for the oldest (`0x1801198b0`, `0x180119b60`). A pool with none but permanent ones gives up its first slot.
- **Hills are the exception.** A displacement keeps its own list and drops the oldest, permanent or not (`CDispInfo`'s method 8, `0x1800c9590`). It does so where more than 31 are there *already*, before the new one is linked, so it holds 32. The viewer held 31, from the same constant, read as the count and not as the bound (finding 60).

*Seen* beside TF2: the three patches, in the same places. The demo of 2011 was not set beside TF2.
