# The blood the dead leave is the client's own

B1230, 2026-12-29.

After a fight TF2's film of a match has red streaks on the floor, the posts and the road. Ours had none. The recording was asked first:
*measured*, the server sent no decal of blood in those 1,900 ticks, and 44 scorches. So nothing was lost on the way in. The client makes them.

## Where they come from

*Read*: a player who is blown up leaves pieces, each a loose prop of the client's own. The piece's model says, in its own key values,
`"world_interactions" { "onworldimpact" "bloodsplat" }`, and the prop puts a decal where it touches, a tenth of a second apart at least
(`physpropclientside.cpp:149-178`).

## The wrong turn

B1023 had met that key and left it out: "0 of 1,330 props have it". The count was right and it counted the wrong things, the loose props that
stand on maps. The key is for the pieces of players, which stand on none.

## What vphysics tells the game

The published source holds the game's half, `StartTouch` and `EndTouch`. When they are called is in `vphysics.dll` alone (*read* there, the
build of 2026-09): the environment's collision listener, vtable `0x1800ebf10`, enabled with the flags `0xd`.

- `0x180016570` runs for **every contact point made**, and `0x180016690` for every one gone. Not for every pair of objects.
- Both objects must be the game's. A static prop's has no game data (`game/client/physics.cpp:187`), so nobody hears of it.
- With a static object among the two, one of them must have `CALLBACK_GLOBAL_TOUCH_STATIC`. Of the client's things only the loose props set it,
  under the comment "We want touch calls when we hit the world" (`physpropclientside.cpp:269-271`).

The game keeps one link for each pair, and that is where points and pairs part. A second point of a pair that touches already is nothing new. One
point gone ends the link, though others hold. So a piece lying still is silent, and a piece that tumbles or slides loses points and makes them,
and each time bleeds afresh. That is why the streaks run along the way it went.
