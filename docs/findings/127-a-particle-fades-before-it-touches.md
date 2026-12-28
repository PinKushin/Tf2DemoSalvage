# A particle fades before it touches

B1081, 2026-12-27. *Read* from the published source unless a claim says otherwise. "Disassembled" is `shaderapidx9.dll` and `materialsystem.dll` as installed on
2026-12-16, both based at `0x180000000`.

A puff of smoke is a flat card. Where the card goes into the ground, the depth test cuts it along a straight line. TF2 hides the line: near what is behind it, a particle
grows transparent, and it is gone where it would touch.

## Which ask for it

`SpriteCard`, the shader of nearly every particle, does unless its material says no: a material that does not state `$depthblend` gets 1 (`spritecard.cpp:115-118`; the default is
`GetDefaultDepthFeatheringValue`, `:36-60`). `$depthblendscale` is the distance it takes, 50 units when not stated (`:109`).

`UnlitGeneric` and `VertexLitGeneric` do when told to (`vertexlitgeneric_dx9_helper.cpp:225`).

*Measured* over TF2's 31,350 materials (`vmt-param`; the control, `$basetexture`, is in 30,883): 489 state `$depthblend`, 344 of them 0 and 145 of them 1. 434 are `SpriteCard`, 37 `UnlitGeneric`
(31 say 0, 6 say 1), 14 `Sprite` and 4 `Refract`, whose shaders do not read it. No `VertexLitGeneric` states it. 28 state a scale, all `SpriteCard`, from 1 to 256.

`ParticleSphere` asks by default as `SpriteCard` does (`particlesphere_dx9.cpp:38-48`).

## The sum

`DepthFeathering` (`common_ps_fxc.h:769-816`) has two depths, the scene's and the particle's own, each a clip space z over a range:

    alpha *= saturate( max( smoothstep( 0.75, 1, scene ), |scene - particle| * range / scale ) )

The range is 192 units, or 8192 with floating point HDR (*disassembled*, chosen at `0x18001ffaf`; the factor is range over scale, `0x180021c50`). So a particle is full
`$depthblendscale` units in front of what is behind it. **And where the scene is more than about 200 units from the eye nothing fades at all** (clip z is the distance less the near plane, so 192 of it is 199): the depth has eight bits there and saturates, and the
`smoothstep` lets the fade go before it does. Soft edges are for what is near you.

## Where the scene's depth comes from

It is not the depth buffer, which Direct3D 9 does not let a shader read. Every fully opaque draw writes its depth in the *alpha* of the picture, in the main view and in the 3D skybox's
(`INT_RENDERPARM_WRITE_DEPTH_TO_DESTALPHA`, `viewrender.cpp:893`). When the opaque things of the main view are done, the picture is copied to `_rt_FullFrameDepth`
(`UpdateFullScreenDepthTexture`, `view_scene.cpp:117-134`, called at `viewrender.cpp:4511-4529`), and the particles read that.

Two things follow.

- **Only the main view has soft particles**, and its view model's effects, which are drawn while the copy still stands. For any other view the copy is marked not valid, and a white texture stands in for it: `BindStandardTexture` (*disassembled*, materialsystem.dll
  `0x180030cb0`, case 0x15) binds one made at `0x18001119d` with alpha 255, which reads as "too far to fade". A reflection in water has hard edges.
- **What blends by its alpha or is alpha-tested is not in it**, since its alpha is in use. What only adds is: `bFullyOpaque` leaves out two blends of three (`:449`), and an additive thing adds its depth to the one there. *Believed first*: that nothing blended writes it; a reviewer read the line again. Writing alpha is off until a shader asks (*disassembled*, `SetDefaultState`, shaderapidx9.dll `0x18002e770`), and these do not (`EnableAlphaWrites( false )`, `vertexlitgeneric_dx9_helper.cpp:449`, `:918`). The world's alpha-tested surfaces are put in
  by a second pass at equal depth (`DrawEqualDepthToDestAlpha`, `lightmappedgeneric_dx9_helper.cpp:1001-1009`); a model's are not, and smoke at one fades against what is behind the model.
  *Believed first*: that a chain-link fence of the map is missing too. The second pass was found only when the claim was checked before it was built.

## UnlitGeneric's goes by the scene alone

It hands over `projPos.w - projPos.z` as the particle's own depth (`vertexlit_and_unlit_generic_ps2x.fxc:483-489`), which is right on a console that keeps depth the other way round. On a PC, w less z
is the near plane, 7 units, wherever the particle is. So such a particle does not fade as it nears a wall; it fades as *you* do. Ours does the same.

A `SpriteCard` rope has no depth of its own either: its vertex shader ends in `o.vScreenPos = float4(0,0,0,0)` (`splinecard_vsxx.fxc:62`), and the pixel shader divides that by itself to find the scene. Zero by zero is no number, and where a
card looks then is in no source. *A guess*, here: the picture's first texel, so that the whole rope fades by how near the scene is in the corner of the screen, which is hardly ever. A film of a beam with a wall in that corner would tell.

## Ours

The same, alpha and all (B781). *Tried first*: Direct3D 11 can read a depth buffer, so a copy of that stood in for the alpha, and at a pool's water it gives the same picture. But a depth buffer holds an
alpha-tested model and TF2's alpha does not, so it would have been right except where it was not. What still differs is in `docs/RISKS.md`, B1081.
