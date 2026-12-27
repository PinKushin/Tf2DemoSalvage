# A weapon plays its own sound, and each client flies its own flame

B1023, 2026-12-25. *Read* from the published source unless a claim says otherwise.

A demo holds no message for a firing minigun or flamethrower: no sound, no muzzle flash, no flame. The server sends the weapon's state (`m_iWeaponState`,
`m_bCritFire`, `m_bHitTarget`) and each client makes the rest, for every player's weapon and not only its own. So the viewer had to run both weapons'
client halves. Until B1023 nothing here named one of these sounds, and beta.71 did not either.

## The sounds are patches, whose volume and pitch ramp

Both weapons play through `CSoundEnvelopeController` (`soundenvelope.cpp`): a sound with a volume and a pitch that move toward a target every frame.
A flame's start fades from full to nothing over 3.5 seconds while its loop fades in over the same time. The ramp is state, stepped each frame, so it is
kept in the seek's checkpoint, and a landing in the middle of a burst starts the loop where it had got to.

What does not look intended, and is ported as written:

- **A minigun's pitch that goes back to normal goes to 1%.** `WeaponSoundUpdate` holds an unchanged rate as `1.0f` and passes it to a patch whose
  scale is 100 (`tf_weapon_minigun.cpp:1381-1515`). A sound begun at the usual rate never uses it, so it shows only when a rune or an attribute's
  bonus ends while the gun fires. A player draining rage at the usual rate gets pitch 0 the same way, and **the engine has two answers to 0**: a sound
  not yet playing is refused ("Ignored, called with pitch 0"), and one that plays is stepped through by nothing, so it stands on one sample, unheard,
  until its pitch changes (engine.dll x64 of 2026-12-23, `0x18004fc60`).
- **An airblast sounds each time the weapon's data changes while it lasts.** `StartFlame` plays it with no check that it has already
  (`tf_weapon_flamethrower.cpp:2336-2341`). It lasts until the server finds `m_flResetBurstEffect` passed, 0.05 seconds on (`:1046`, `:1165-1170`), or
  `WeaponIdle` sets the state itself (`:484`). *Measured* with the `weapon-patches` probe on `Demo1_117000_HeavyKritz` to tick 20,000: 17 airblasts of
  other players start the sound and the effect 49 times. *Interpolated*: TF2 does the same on that demo; no film has shown it.
- **The client writes over a networked field.** `StopHitSound` sets `m_bHitTarget` to false on the entity, so the server's next hit counts as a change only
  after the server has sent false.

## A silent loop stands still, and that is what makes the crossfade dip

*Measured*: TF2's film of a held flame falls to about two thirds of its level in the middle of the crossfade, and ours did not. The ramps were not at fault.
The start and the loop are nearly the same recording (their second second correlates at 0.90), so two halves of it in step add up to almost the whole. In
TF2's film the loop runs 3,072 samples behind the start, and two halves out of step add up to 0.7 of it.

*Read* from engine.dll x64 of 2026-12-23: each paint makes a list of channels to mix (`0x180040fb5-0x180041007`). A looping channel whose every speaker
volume is 0 is left out, so it does not advance, and so is one whose name has a `#`; any other silent channel is freed unless its source has a sentence, the
lip sync of a voice line. *What was believed first*: that the exemption is for voices. The function asked is `GetSentence` (+0x88 in the source's table,
named by the classes' own type information), which answers null for a player's voice chat, so that is freed too. +0x58 is `IsLooped`, and +0x68, which only
the start asks, is `IsStreaming`: a dynamic start that is silent is freed unless it loops, streams or has a sentence (B1021). And a channel's volume is a whole number of 255ths, cut down
(`0x18002eed6`), with the mix group's and `snd_musicvolume`'s share already in it (`0x18002f410`; `0x180029e61`, the one reader of the music volume), so music at volume 0 is silent
to both rules. So a loop fading in from nothing waits on its first sample until its volume is loud enough to be one: two pictures, in a 30-picture film.
Every loop in the game goes by this rule, a map's own among them, and a one-shot out of earshot is gone for good.

## The flame is thirty points that every client flies itself

`CTFFlameManager` is a networked entity beside the flamethrower. It does not send where its flame is. It sends the tick each point was made on, a random
seed, and the flame's speed, drag, life and spread. Each client makes each point at the holder's eyes, 40 units ahead and 5 to the right, and flies it:
along the walls it meets, slowed by drag, gone in water or at the end of its life (`tf_point_manager.cpp:181-380`, `tf_flame.cpp:1064-1097`). The
server runs the same code to decide who burns.

The particles follow the points. The effect has the gun's muzzle as control point 0 and flame point *n* as control point *n* + 1, each with a velocity,
a radius, a density and a duration (`tf_flame.cpp:893-953`). `SetControlPointIndex` names the newest one. The shipped effect uses three operators that read
these: a new particle is given that point, lives as long as it does, and flies to it.

**What counts as water is more than the map's own.** `GetPointContents` is closed, and *disassembled* (engine.dll of 2026-10-05, PE stamp `0x6AC41507`, `0x18018fd80`) it asks in
this order:

- a static prop's inside is solid (`0x1801925c0`, the entity's half, answers for both);
- the world: solid ends it there; a current (`0x18018fdb7` tests `0xfc0000`) becomes plain water in place of what the world said (`0x18018fdbe`);
- the first entity at the point with `FSOLID_VOLUME_CONTENTS` whose brush model is not empty there, the point turned into the model's own frame: its contents, as they are;
- else the world's.

A `func_water_analog` sets that flag (`func_movelinear.cpp:98-101`) and has no network class of its own, so a demo has it as a `CBaseEntity`. *Measured* on live TF2, `koth_toxic`: its two
green pools are such entities with solid flags of 32, and a flame turned into one ends at its face. This project asked the world alone, so the flame's points flew on to the pool's floor. **Who
asks matters as well**: the entities are the asking client's, and a copy kept for a seek has its own. *What was believed first*: that one object bound to the host would do, until a review
noticed that every copy shared it.

**What was believed first, and was wrong.** The particle code here said that nothing sets a control point's duration or the active point, so those
operators took point 0 and no life. That was right for every effect the viewer drew until then. The flame manager sets both, and without them a flame's body has no
particle at all: only the drips at the muzzle. The three operators' clamps were read from the disassembly of the SDK's own `particles.lib`.

**A flame is faint near the gun by design.** `new_flame_core` raises a particle's opacity with its distance from the muzzle, up to 64 units, and colors it
blue there. In a picture the flame seems to begin an arm's length ahead of the gun.

**The recorder's flame goes by two sets of angles.** A point is placed by `GetNetworkEyeAngles()` and sent off by `EyeAngles()` (`tf_flame.cpp:277-317`). For
the recorder the second is his own view, which the network has not rounded to 256 steps of pitch. Everyone else has only the first.

**And its muzzle is the one in his hands.** `CEconEntity::GetAttachment` answers from the model attached to the view model whenever there is one
(`econ_entity.cpp:1967-2006`). *What was believed first*: that the undrawn gun on his body answers. The film's blue root, further right than ours, said not.

## What the flame showed about every particle effect

- **Particles are drawn from the farthest to the nearest.** *Read* from `particles.lib`: `GetRenderList` keys each on its squared distance from the camera
  and answers the list by its end, which the renderer walks backward. "Sort particles" is on unless a definition says not, as 133 of the 9,843 do. This project drew them as they
  were made, so in the pyro's own view the far yellow lay over the near blue and summed to white. No order of additive sparks shows, and most effects
  looked at until then were those. `particles.h:934` says the list includes the children; in the library it does not: `GetRenderList` (+0x1d5) passes one
  collection to `s_GenerateData`, which walks that one's own particles.
- **`$addbasetexture2` adds a second picture from the same sheet.** Three materials set it. It was filed as set by none, after a count of the name of the
  C++ variable it is read into, `$additive2ndtexture`. No shipped particle system uses any of them (the control, `rocketrailsmoke`, is in 85), so nothing on screen changed.
- **`$addself` adds to a multiply that must happen first.** `spritecard_ps2x.fxc:182-186` multiplies the color by its alpha, then adds the material's share of
  that again. Only the blend state had been ported, so a faint particle added its full light.
- **A particle can have no picture of its own.** The airblast's rings are a `Refract` material: they bend what is behind them.
- `Assign target CP`, `Movement Follow CP` and `Lifetime From Control Point Life Time` are used by 17, 17 and 15 of the 9,843 systems read (*measured*, the
  `particle-functions` probe), every one a flamethrower's flame. Nothing else changed when they began to work.

## Two managers of one effect

- The flamethrower also makes the same effect on itself, at its muzzle (`m_FlameEffects`). No one moves its points, so it gives the pilot and the drips.
- When no point is left and the trigger is up, the manager destroys its effect with every particle in it. If the pyro fires again before that, the first
  effect is let go of and lives out its particles where its points last were.
