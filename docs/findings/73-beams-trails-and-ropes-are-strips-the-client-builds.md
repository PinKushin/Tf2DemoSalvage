# 73 — Beams, trails and ropes are strips the client builds

Three entity classes override `DrawModel` with a camera-facing strip instead of a model: `CBeam`, `CSpriteTrail` and
`C_RopeKeyframe`. None of them drew in this viewer. This finding records why, what the engine does for each, and the
parts of the engine that had to be read out of a closed library.

## What the corpus carries (measured on the corpus)

The wire was counted before any admission gate (`entity-census`, 2026-10-04). Each count is one distinct
(index, serial) pair:

| demo | `CBeam` | `CRopeKeyframe` | `CSpriteTrail` |
|---|---:|---:|---:|
| 2007 granary POV / STV | 41 / 100 | 30 / 30 | 0 |
| 2008 granary POV / STV | 25 / 75 | 30 / 30 | 0 |
| 2009 badlands POV | 2 | 64 | 0 |
| 2011 viaduct POV / STV | 31 / 102 | 35 / 35 | 0 |
| 2013 badlands POV | 0 | 64 | 0 |
| 2013 foundry STV | 378 | 188 | 0 |
| z1800 | 228 | 0 | 41 |

- **Every beam is a `point_spotlight` shaft.** The type is 0 (`BEAM_POINTS`), the flags are `0x280`
  (`FBEAM_SHADEOUT | FBEAM_NOTILE`), the material is `sprites/glow_test02` and the halo is `sprites/light_glow03`.
- **No demo carries a temp-entity beam**, in either corpus: 60 demos, the 50 local ones included. z1800 alone
  carries 54,246 temp entities, and none of them is a `C_TEBaseBeam` subclass. The control is the same filter
  asked for `FireBullets` on z1800, which finds 3,601 `CTEFireBullets`. So `DrawTesla`, `DrawDisk`, `DrawCylinder`, `DrawRing` and `DrawFollow` are not
  ported: an entity beam cannot reach them, and nothing in either corpus sends one. The old gap marker blamed beams
  for the missing medigun link. That link is a particle system.
- **The local corpus has all three almost everywhere.** Of its 50 demos, 48 carry beams, 35 carry trails and 34
  carry ropes. Trails come from real matches: z1800 is the only era specimen with one, and the others are solo
  recordings.
- **Not every rope draws.** Rope flags `72` and `104` include `ROPE_SIMULATE`. Flags `64` and
  `96` do not. Those are the last keyframe of a chain, which has no next key and draws nothing.

## Why a beam never drew: a NOBASE table (read from published source)

`DT_Beam` (`beam_shared.cpp:147`) and `DT_RopeKeyframe` (`c_rope.cpp:42`) are `NOBASE` tables. They inherit nothing
from `DT_BaseEntity`. Each declares its own `m_nModelIndex`, `m_vecOrigin`, `moveparent`, `m_clrRender`,
`m_nRenderMode` and `m_nRenderFX`. `EntityState.ModelIndex()` read only `DT_BaseEntity.m_nModelIndex`, so it answered
null for every beam. `DemoTimeline`'s admission gate then dropped the entity as model-less. The beams were decoded
and thrown away before a track existed. The same accessors now fall back to the class's own table
(`EntityState.Effects.cs`).

**A beam is not interpolated.** `C_Beam::AddEntity` calls `MoveToLastReceivedPosition` (`beam_shared.cpp:1075`), so
a beam stands where its last update put it. The timeline snaps any pose that carries a beam.

## How the client draws an entity beam (read from published source)

`CViewRenderBeams::DrawBeam( C_Beam* )` (`view_beams.cpp:2126-2358`) builds a fresh `Beam_t` every frame from the
entity's fields:

- **The type is remapped.** `BEAM_ENTS` and `BEAM_ENTPOINT` become `TE_BEAMPOINTS`, `BEAM_LASER` becomes
  `TE_BEAMLASER` and `BEAM_SPLINE` becomes `TE_BEAMSPLINE`. `BEAM_POINTS` and `BEAM_HOSE` stay `TE_BEAMPOINTS`.
- **Only some flags pass**: sine noise, solid, shade in, shade out and no-tile. `FBEAM_FADEOUT` and `FBEAM_HALOBEAM`
  are stripped.
- **`UpdateBeam` re-seeds the noise from `(int)curtime` when the frame time is zero.** This is how a paused demo
  repeats its noise exactly.
- **A beam with a halo and without `FBEAM_HALOBEAM` draws its shaft at the START width at both ends, in two
  segments** (`DrawBeamWithHalo`, `view_beams.cpp:1777-1865`). That covers every corpus beam. The end width a
  spotlight networks never reaches the screen. The halo's colour is the colour BEFORE brightness, scaled by how
  directly the camera faces down the beam.
- **The render mode is the beam's, not the entity's**: `FBEAM_SOLID ? kRenderNormal : kRenderTransAdd`. A spotlight
  networks `kRenderTransTexture` and draws additively anyway.

### The shade is invisible on a spotlight (read from published source)

`DrawSegs` writes the shade-out fade into the vertex colours. The `Sprite` shader at `kRenderTransAdd` uses those
colours only when `$ignorevertexcolors` is 0 (`sprite_dx9.cpp:332-355`). That parameter defaults to **1**
(`sprite_dx9.cpp:39`), and `glow_test02` does not set it. So the shaft is drawn at the material's constant colour,
and its fade comes from the texture alone. The port routes beam vertex colours through the same shader rule as
entity sprites (`EntitySprites.ShaderInput`). An `UnlitGeneric` beam material takes `$vertexcolor` as that shader
reads it.

**This section's conclusion was WRONG, and is kept for how** (corrected 2026-10-11, `docs/RISKS.md` B521). The `"1"`
at `sprite_dx9.cpp:39` is the declaration's default STRING, which the material system never applies: an unset `BOOL`
is zeroed (*read in disassembly*, `materialsystem.dll` `0x18004fe9d`). So `$ignorevertexcolors` is 0 on `glow_test02`,
the shade IS visible on a spotlight, and so are the brightness and the axis fade — the shaft drew six times too bright
until the default was corrected.

## `CBeamSegDraw` is closed (disassembly)

`tier2/beamsegdraw.h` ships with the SDK, but the implementation does not. It is compiled into `tier2.lib`, which is
linked statically into `client.dll`. `beamsegdraw.obj` was extracted from the SDK's own
`src/lib/public/x64/tier2.lib` and read in Ghidra (`D:\ghidra-proj\tier2`; `NextSeg` at `0x31290`, `SpecifySeg` at
`0x31a40`):

- The strip's side vector at a point is `fastnormalize( cross( this − next, this − camera ) )`. It is averaged with
  the previous pair's **raw** normal, not with the running average. The last point takes the last raw normal.
- `fastnormalize` adds `1e-10` under the root (`0x2edbe6ff`). A segment pointing at the camera therefore collapses
  to a line. It does not become NaN.
- Each edge is half the segment's width from the centre, with U 0 on the `+` side and 1 on the `−` side.
- Colour is packed to a byte by the `+2²³` float trick and keeps the **low byte**, so a channel above one wraps rather
  than clamps.

Every beam, trail and rope goes through this one function (`BeamSegDraw`).

## Evidence that beams draw

- **Unit level:** `BeamStateConformanceTests` and `BeamTimelineTests` (the decode and the snap),
  `BeamSegDrawConformanceTests`, `BeamDrawConformanceTests` and `EntityBeamsConformanceTests` (the strip, shade,
  noise, laser, spline and halo). Each test cites its `file:line`.
- **Output level:** `EntityBeamRenderTests` draws the first spotlight of the committed 2011 viaduct STV demo through
  the production chain, from `DemoTimeline` to the offscreen renderer. The centre pixel measured (25, 24, 24) and
  every corner stayed black. With the strip's half-width sabotaged to zero it measured (1, 0, 0).
- **In the viewer:** cp_process_f12 at tick 48314 holds 210 beams, and the shaft and halo of the BLU-side
  spotlight show up in a headless capture.

**Interpolated:** the halo's occlusion uses the line-of-sight trace the entity sprites use, not the engine's GPU
pixel-visibility query. The halo pops where TF2 fades it, the same open half as B378. A sprite animation frame on a
beam is not drawn either, also B378.

## A trail is points the client samples, not anything on the wire (read from published source)

`DT_SpriteTrail` inherits `DT_Sprite`, so unlike a beam a trail was always admitted. The sprite pass then drew it as a
plain quad of its own material at the projectile. `CSpriteTrail::DrawModel` (`SpriteTrail.cpp:422-531`) overrides the
sprite's and draws something else entirely:

- **`UpdateTrail` runs from `ClientThink` every frame**, whether or not the trail draws (`:279-284`, `:379-416`). It
  appends the render origin when the head has moved more than two units (`DistToSqr > 4`), at most once per
  `lifetime / 256` seconds. The ring holds 256 points and steals the oldest past that.
- **`DrawModel` strings the points and the current head through `CBeamSegDraw`.** A point's alpha is
  `brightness / 255` times the smaller of its remaining life and the tail fade over `m_flMinFadeLength`. Its width is
  the start width, or the lerp to `m_flEndWidth` by remaining life when that is not negative, plus the point's own
  variance. Its V coordinate is distance travelled times `m_flTextureRes`.
- **A dead point is drawn once more, at zero alpha, and then removed** (`:516-523`). The engine's loop decrements its
  own counter to stay on the next point.
- **The head is `GetRenderOrigin`** (`:537-553`): the attached entity's attachment. For attachment 0,
  `C_BaseAnimating::GetAttachment` refuses and answers the entity's own origin (`c_baseanimating.cpp:2129-2134`).

The trail's shape therefore depends on the frames it was sampled at, as in TF2. `EntityTrails` keeps a ring per trail
across frames and resets it on a seek, which the engine's forward-only demo player never needs.

### The head outlives its projectile (measured on the corpus)

On z1800, 34 of the 41 trails outlive their projectile's track by up to 117 ticks while still naming it as parent
and attachment (`trails` probe). Placed through the missing parent, the trail's local origin is the world origin, so
the first version drew a ribbon to (0, 0, 0). The client still holds the entity: dormant, or unlinked from its
children at its last place. So the viewer now holds the head where it was, and the ring fades out behind it.
**Interpolated:** which of the two the client does at each of those ticks was not measured. Both give the same head.

### What the corpus trails are (measured on the corpus)

Tallied on z1800, badwater and sanctum (`entity-census`), the trails are Sandman balls
(`effects/baseballtrail_*`), Rescue Ranger bolts (`effects/repair_claw_trail_*`), the passtime ball, and
`effects/beam001_*`. All are `kRenderTransAlpha` with no width variance and a skybox scale of 1. The first three are
`UnlitGeneric` with `$vertexcolor` and `$vertexalpha`, which the particle pass draws.
`beam001_*` is `Refract`, which needs the frame behind it, and it is the most common trail on several real matches.
Until B476 it was sampled and not drawn.

### A refracting trail warps a copy of the frame, one copy per trail (B476; read from published source)

`effects/beam001_white` as shipped is `$normalmap effects/beam001_normal`, `$refractamount .2`, `$bluramount 1`,
`$refracttinttexture effects/white`, `$vertexcolormodulate 1` and `$translucent 1` (`vmt` probe). `_red` and `_blu`
swap the tint texture for a `$refracttint`. Nothing about the strip changes: the same `CBeamSegDraw` corners are
drawn through a different shader.

**The image is the frame, and it is copied before every renderable that needs it.** `Refract` sets
`MATERIAL_VAR2_NEEDS_POWER_OF_TWO_FRAME_BUFFER_TEXTURE` (`refract_dx9_helper.cpp:59`), and with no `$basetexture`
binds `TEXTURE_FRAME_BUFFER_FULL_TEXTURE_0` (`:226-233`). `DrawTranslucentRenderables` calls `UpdateRefractTexture()`
inside its per-entity loop (`viewrender.cpp:4609-4635`, `:4651-4686`), and on the PC that copies every time
(`view_scene.h:50`, `IsPC() ||`). So one trail refracts another drawn before it. The viewer gives each refract trail
its own batch and copies the frame before each. The target is `_rt_PowerOfTwoFB`, 1024 square and clamped, created by
the engine (engine.dll `0x1800f69b3`-`0x1800f69ef`, disassembly) beside the water's targets. The copy reuses the
water's stretch path. Water views skip refracting renderables (`bRenderingWaterRenderTargets`, `:4614`), and the
viewer draws no particles in its water views.

**The shader** (`refract_ps2x.fxc`) moves each sample by `normal.xy · normal.a · $refractamount`. Under
`COLORMODULATE` it also multiplies that offset by the vertex alpha and the tint by the vertex colour. `BLUR 1` is a
four-tap polyphase box at 1/512. The alpha is vertex alpha times normal alpha, blended by alpha. A white tint texture
doubles the frame (`2.0 · g_RefractTint · tex`), which is why `beam001_white` reads as a bright streak over the scene.
Two defaults are easy to get wrong. An undeclared `$bluramount` is 0, not the parameter's 1 (`:47-50`). And the shader
**writes depth** although translucent (`EnableDepthWrites( bWriteZ )`, `:119`), unless `$nowritez`.

**Pixel fog applies unless `$nofog`** (the `PIXELFOGTYPE` combo, `GetPixelFogCombo()`, `:260`). It is the world's
range or radial fog, by the projected z the vertex shader carries. `beam001_*` comments its `$nofog` out, so a trail
in a fogged map fogs. 84 of the 123 shipped Refract materials state `$nofog`.

**The census decides what else matters** (`refract-census`, measured on the shipped VPKs). No shipped Refract material
selects `MASKED`, `FADEOUTONSILHOUETTE` or a second normal map. The 11 that select `CUBEMAP` and the 2 that bind
`_rt_Camera` as `$basetexture` all set `$model`, so they reach the model renderer, which has no Refract draw (B506).
The strip pass refuses those combos, and no sprite or particle material selects one.

### A model's Refract is the same pixel shader, and most "model" Refract is not on a model (B506; read from published source, measured)

**`MODEL=1` changes only the vertex shader.** `DrawRefract_DX9` (`refract_dx9_helper.cpp:157-182`) gives a model no
tangent stream and sets `refract_vs20`'s `MODEL` combo, which skins. The pixel shader reads the tangent frame only
under `CUBEMAP` (`refract_ps2x.fxc:227-241`). So for every TF2 combo, the model draw is the strip's arithmetic over the
model vertex shader, with `vRefractXYW / w` being the pixel's place in the frame. The viewer computes that from
`SV_POSITION` over the viewport rather than carrying a fourth interpolant.

**Before B506 these drew as the missing-material chequer**, not as nothing: a Refract material names no
`$basetexture`, so the model batch bound the chequer.

**The filing's list was wrong about what is a model.** It counted the cloak and invulnerability overlays among
model-drawn materials. They are screen overlays (`*_overlay`, `SetScreenOverlayMaterial`), the `hud/` ones are HUD,
and a cloaked spy is `VertexLitGeneric` with `$cloakpassenabled`. The `$model` flag says how the shader takes its
vertices, not that a model in the world uses it. What a TF2 match can show is the Bazaar Bargain's lens, the crystal
ball and `blurmuzzle`. No lcor demo has a Bazaar Bargain held (`entity-census`, no `CTFSniperRifleDecap` in 58), so the
render tests draw the shipped lens material through the production model load instead.

### The refused model combos are HL2 props no TF2 map places, but `_rt_Camera` itself is live (B506 leftovers; measured, read from published source)

**Which models carry the 13 refused materials** (`refract-census reach`, 2026-10-07, a byte search of every shipped
`.mdl` for each material's name; the control is the Bazaar lens, found in both its models): 26 models, every one an
HL2 or shader-test model (`props_combine/combine_barricade_*`, `stasisshield`, `breentp_rings`, `props_c17/door02_double`,
`props_wasteland/lighthouse_fresnel_light*`, `props_lab/crystalholder_crystal`, `effects/portalrift`,
`shadertest/shaderslab1/3/4/5`). **None of the 242 maps read places one** — the 239 in `tf/maps` and the 3 in the
viewer's own cache, static props and entity `model` keys both. TF2 mounts the HL2 VPKs, so a community map could;
none that this project has seen does.

**`$nowritez` and `$bumptransform` reach nothing the model path draws.** Only `stasisshield_sheet` sets `$nowritez`,
and it is one of the 13. The parameter `$bumptransform` is stated by no Refract material; what moves it is a proxy, 22
of them (`TextureTransform` ×6, `TextureScroll` ×16, measured by the same census). Those are the six HUD scope pieces,
the screen overlays, the `water_warp*` and `screenwarp` effects, six of the 13, and `props_lab/tank_glass001`, whose
one model (`generatortube`) no map places either. The three TF2 model draws — the Bazaar lens, the crystal ball and
`blurmuzzle` — carry no proxy.

**`_rt_Camera` is not dead in TF2, which is what kept this from being a one-line close.** `CTFRenderTargets` creates it
at `tf_monitor_resolution` 1024 (`tf_rendertargets.cpp:16,41`, `baseclientrendertargets.cpp:37-46,62`), `viewrender.cpp`
defines `USE_MONITORS` for `TF_CLIENT_DLL` (`:65-67`), and `DrawMonitors` renders every active, non-dormant
`C_PointCamera` into it before the main view (`:2074-2081`, `:3240-3287`, `DrawOneMonitor` `:3168-3238`). The class is
networked (`DT_PointCamera`, in z1800's schema), and three shipped maps place a `point_camera`: `koth_boardwalk`,
`pd_circus` and `vsh_skirmish`. So the two Refract materials binding it are unreachable only because their models are;
the monitor pass is a separate missing feature, filed as B511, and no corpus demo exercises it (`entity-census`: no
`CPointCamera` in 57 lcor demos or in gcor, with `CRopeKeyframe` found in 80 as the control).

### The monitor is a mirror on boardwalk, and which camera wins is the OLDEST active one (B511; read from published source, measured)

**The specimen had to be recorded, and what it found is a mirror.** `koth_boardwalk`'s `point_camera` is
`mirror_camera` at (-1168 900 78), yaw 270, FOV 45, with its own black fog 192-1024; its `info_camera_link` targets
`mirror_camera_model`, two `prop_dynamic`s (`props_sideshow/mirror001`, `mirror_frames`) whose glass material, packed
in the map (`pak koth_boardwalk sideshow_mirror`), is `UnLitGeneric` with `$basetexture "_rt_Camera"`. The "monitor" is
the three stage mirrors, and the camera stands behind them looking back at whoever stands in front.
`b511_boardwalk_mirror.dem` (POV) and `stv_b511_boardwalk_mirror.dem` (SourceTV) are 33 s of the same session on the
live client, recorded through the tf2 MCP standing at (-1168 700 40) facing the mirrors; both carry the camera, active,
from their first tick (`entity-census`).

**Why no corpus demo had one: the camera is sent only while its monitor is in view.** `CPointCamera::ShouldTransmit`
answers `FL_EDICT_ALWAYS` only for players whose bit is set, and `PointCameraSetupVisibility`
(`info_camera_link.cpp`) clears every bit each frame and sets it only when the link's target is not `EF_NODRAW`, is in
the player's PVS and is area-connected. A match that never walks past the mirrors never receives the entity; one
that does sees it go dormant when they leave.

**Several active cameras share ONE target, and the last drawn stays.** `DrawMonitors` walks `GetPointCameraList()`,
skipping `!IsActive() || IsDormant()`, and every `DrawOneMonitor` clears and draws into the same `GetCameraTexture()`
(`viewrender.cpp:3240-3287`). The list is a `C_EntityClassList` whose `Insert` prepends (`cliententitylist.h:54-58`),
called from the constructor, so the walk is newest first and the earliest-constructed active camera is the picture.
Construction is creation on the client, not PVS entry: a dormant camera that returns is the same object.
`PointCameraFeed` records that answer per packet; `PointCameraConformanceTests` pins the order.

**The view is the main view with the camera's eye**: origin, angles, `m_FOV`, aspect 1 unless
`m_bUseScreenAspectRatio`, and under the camera's fog `zFar` = the fog end (`:3168-3238`). Two things the first
implementation left out were caught by looking at the picture, not by any test:

- **The world drawn was the main view's visible set**, culled by the player's frustum, which leaves out exactly what a
  mirror shows: everything behind the player. `ViewDrawScene` builds the monitor view's own lists; the viewer now culls
  from the camera, kept while the camera does not move.
- **The player was missing from his own reflection.** TF2 calls `ForceTempForceDraw( true )` on the local player for
  the pass (`:3266-3287`), so the mirror shows him though the first-person view does not. His model, cosmetics and
  held weapon are now posed in the undrawn pass and handed to the monitor view only.

**A wrong turn worth keeping: the offscreen pictures were not in the window's colour space.** The first synthetic test
predicted the vertex-colour multiply in linear light and read it halved in STORED values. That was not the shader. The
offscreen target's view was plain UNORM, while the window's back buffer view is `B8G8R8A8_UNORM_SRGB`, so every
offscreen blend and frame copy ran on gamma bytes. `FogRenderTests` had met the same thing earlier (a predicted 138 that
read 74) and recorded it rather than fixing it. The target now uses the window's format, and the six tests that had
encoded raw linear bytes predict through the sRGB curve.

## Evidence that trails draw

- **Unit level:** `SpriteTrailStateConformanceTests` (the decode) and `EntityTrailsConformanceTests` (sampling, the
  ring, life and tail fade, width lerp, texture coordinates, death and removal, the held head, and the sprite pass
  leaving trails alone).
- **Output level:** `EntityTrailRenderTests` samples z1800's entity 806, a Rescue Ranger bolt, tick by tick through
  the production chain. It then draws the ribbon from a camera placed beside its last eight ticks of flight. The
  brightest pixel of the centre column measured 142 and every corner stayed black. With the segment alpha sabotaged
  to zero it measured 0.
- **Refract trails (B476):** `RefractMaterialConformanceTests` and `EntityTrailsConformanceTests` (a batch per trail,
  the raw vertex colour, the depth write). `RefractTrailRenderTests` draws a synthetic strip over a half-lit frame:
  the warp shows the lit half a quarter of the frame to the left, and the control at `$refractamount` 0 does not.
  Its output-level test samples `pass_sanctum_a2a`'s entity 355, a `beam001_white` trail, over 40 ticks on a grey of
  0.25. The centre column's brightest pixel summed to 465 against a background of 411 in the sRGB target (250 against
  192 while it was UNORM), and the corners were unchanged. With the frame copy unbound it read the background. A fog
  test draws the strip in full fog: the fog colour, and with `$nofog` the wall.

## A rope is hung by the client, and only its ends are on the wire (read from published source)

`DT_RopeKeyframe` is NOBASE like `DT_Beam`, and it has no model index at all: the material arrives as
`m_iRopeMaterialModelIndex`. So a rope failed the same admission gate, and it now enters the timeline with its
material as its model path. Everything else is client state, built from `c_rope.cpp`, `rope_physics.cpp` and
`simple_physics.cpp`:

- **The nodes are a Verlet chain at a fixed fiftieth of a second.** The step's `dt² / 2` is a float and the
  accumulated time a double. The damping is 0.98, and three spring passes run per step. A spring only pulls: a slack
  rope hangs, and a stretched one is pulled in half the excess at each end.
- **The spring length is `( length + slack − 100 ) / ( nodes − 1 )` in integers.** `ROPESLACK_FUDGEFACTOR` is −100
  "so when a level designer enters a slack of zero … it doesn't dangle so low". A short rope with no slack comes out
  negative, which `ResetSpringLength` clamps to zero, and the rope is pulled taut. Viaduct's 26-unit pole drop
  (entity 94) is one of these.
- **A new rope is hung by simulating five seconds of gravity** (`ROPE_INITIAL_HANG`), and its light is sampled at
  each node then, once. Its ends are locked to their entities every spring pass. The rope rests when nothing moved
  more than √0.03 and no end moved a tenth. While the camera is within 1000 units, random gusts keep it swaying unless
  `ROPE_NO_WIND` is set.
- **`GetEndPointPos` always answers true.** A missing end entity leaves the cached position, zero until one has been
  seen. "Must have both entities to work" therefore cannot refuse, and such a rope hangs to the world origin. That is
  the engine's behaviour, kept.
- **`BuildRope` splines the nodes**: a Catmull-Rom with `rope_subdiv` points between each pair, from a precomputed
  `( t, t², t³ )` table. Texture V advances by an increment counted over `( nodes − 1 ) · subdiv + 1` points while the
  strip has `nodes + ( nodes − 1 ) · subdiv`, so the texture runs past its end. That is Valve's arithmetic, kept.
- **Without MSAA, the rope is drawn twice for fake anti-aliasing.** A translucent `_back` rope at least 0.3 pixels
  wide goes underneath, at alpha 0.2 to 0.5. A solid rope 1.4 pixels narrower goes on top. Far away, only the back
  pass draws. This renderer has no MSAA, so it takes this branch.
- **TF2's cable is black.** `cable/cable` is the `Cable` shader over a one-texel black texture, so the solid pass
  is black whatever the light. The light reaches only the translucent back pass. Read through `SpriteBlending`, the
  SpriteCard rule, the opaque cable was drawn as translucent. It now blends by its own flags.

**Measured on the corpus:** no demo carries an `env_wind` (`entity-census`), so only the gust branch of the wind was
ported at first. 25 of TF2's own maps have one, and the other branch reads it since B990. No corpus rope sets `ROPE_COLLIDE`, a direction lock or `ROPE_PLAYER_WPN_ATTACH`. Those branches are
ported and reached only by the unit suite.

## Evidence that ropes draw

- **Unit level:** `RopeStateConformanceTests` (the decode), `RopePhysicsConformanceTests` (the step, damping and
  springs), and `EntityRopesConformanceTests` (the locked ends and sag, subdivision counts, texture increment,
  `ROPE_SIMULATE`, the fake anti-aliasing near and far, light as gamma, the missing end, and the sprite pass leaving
  ropes alone).
- **Output level:** `EntityRopeRenderTests` hangs viaduct's entity 95, a 320-unit span, through the production chain.
  It draws the rope over grey from 20 units to the side. The darkest pixel of the centre column measured 0 against a
  grey of 381, and every corner stayed grey. With both passes' widths sabotaged to zero it measured 381.

## What pushes a rope, and what hangs on one (B478)

The first port left five pieces out. All five are now in, and two of them corrected what had been written about them.

- **A rope is pushed two ways, and TF2's own maps use one of them.** `CRopeKeyframe::InputSetForce` sends three floats
  in an entity message, with no type byte. It sends them to the rope and to every rope after it down the chain
  (`rope.cpp:520-546`). `C_RopeKeyframe::ReceiveMessage` SETS the impulse from them; it does not add. The
  `ShakeRopes` effect adds `( 1 − distance / radius ) · magnitude` to the impulse's z, once for every node within
  the radius (`c_rope.cpp:1265-1280`), and it does so for every rope. B478 had filed the impulse as "whether any demo
  carries the message is not measured". The `rope-events` probe answers it for the maps. Of 239 installed maps,
  **`ctf_helltrain_event` wires `SetForce` three times and `arena_perks` once**. The control is 9,647 rope entities
  across the same lumps. So the path is reachable on stock content. No corpus demo measured carries either event:
  all of gcor, and the 83 lcor demos the sweep reached before it was stopped (`docs/RISKS.md` B478).
- **A rope impulse is absorbed by the initial hang.** An impulse that arrives before a rope's first think is decayed
  by 0.95 per node per step through the five seconds of `ROPE_INITIAL_HANG`, so it shows nothing. Without the hang
  it lifts the first frame. Both cases are the engine's.
- **The holiday lights are a temp entity that never dies.** `BuildRope` dispatches `TF_HolidayLight` at every strip
  point. `CHolidayLightManager` queues a point within 2,000 units of the local player and at least 2,000 from his 3D
  sky's origin, at most 250 a frame. The next frame it makes a sprite temp entity with `FTENT_NEVERDIE`, and
  `IsActive` answers `die != 0` for one (`c_te_legacytempents.cpp:286-290`). **So a light stays where its rope last
  put it until the level ends**, whether or not the rope is still drawn. The four colours are named red, yellow,
  green and blue in the source, but their values are (255, 0, 0), (2, 110, 197), (117, 193, 8) and (255, 151, 29). A
  global counter cycles through them per light made. One rope in five blinks to alpha 64 on a cycle of its sub-id
  and `curtime · 2`.
- **Pyrovision turns the lights on whatever the date** (style 1). It draws `effects/mtp_fluff` unrolled, and every
  rope's solid pass is `cable/pure_white`. Christmas is read once per client process, the first time game rules
  exist (`m_bHolidayInitialized`). The window is 12-01 to 01-08 on the watcher's clock, or a forced holiday of 3, or
  a Christmas map. The map can refuse the lights with `ropes_holiday_lights_allowed`. Powerup mode refuses them
  always: "We don't want to draw the lights for the grapple".
- **The `Cable` bump term darkens the back pass rather than shading it.** The pixel is `b² · base · vertex colour`,
  where b is the normal map's blue. B478 expected a cylinder's profile across the strip. At eight pixels wide the
  edge-to-middle ratio of the centre column is the same with and without the term: 1. What it does change is the
  total, which measured 1,760 with it against 2,056 without (`EntityRopeRenderTests`, 2026-10-06).
- **Dormant ends are now told apart from deleted ones.** A snapshot's `LeavePVS` makes an entity dormant until its
  next enter or delete (`EntityDormancy`). `DrawModel` refuses a rope only when both ends are dormant AND both have a
  model. An end on an ordinary entity hangs from `CCollisionProperty::WorldSpaceCenter`: the OBB centre, turned with
  the entity when its bounds are in entity space. A rope keyframe's override is its own origin (`c_rope.cpp:1486`).
