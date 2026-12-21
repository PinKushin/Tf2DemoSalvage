# Conformance with Source

What this project reproduces of the engine, what it does not, and **what you would see** in each
case. Covers the whole surface rather than one subsystem — the demo format, the world, models,
materials and effects — because a viewer is only as convincing as its weakest layer, and the layers
fail in completely different ways.

**The executable half is 40 test classes**, 208 entries, currently **88 asserting parity and 120
naming a gap**. Measured 2026-08-16, not estimated:

```bash
dotnet test <project> --filter 'FullyQualifiedName~Conformance'
```

| Project | Parity | Gaps | Total |
|---|---:|---:|---:|
| `Core.Tests` | 51 | 46 | 97 |
| `Viewer3D.Tests` | 22 | 60 | 82 |
| `Content.Tests` | 15 | 14 | 29 |
| **Total** | **88** | **120** | **208** |

**The gap count going UP is the suite working.** It was 38 when this document was first written and
is 120 now, and nothing regressed — eighteen batches went looking for things that were never
implemented and wrote each one down as a runnable claim. A conformance suite whose gap count only
falls is one that has stopped looking.

The counts exclude the derived-number suites below, which are named for what they measure rather
than for conformance and are listed separately.

The original four classes:

| Suite | Covers | Source it is written against |
|---|---|---|
| `DemoConformanceTests` | messages, schema, entity deltas, interpolation | `public/inetmsghandler.h` |
| `WorldConformanceTests` | BSP lumps, lighting, water, skybox | `public/bspfile.h` |
| `ModelConformanceTests` | bones, attachments, flexes, IK, ragdolls | `public/studio.h` |
| `SourceConformanceTests` + `EffectConformanceTests` | materials and shading; particles, beams, decals, shadows | `stdshaders/`, `game/client/c_te_*` |

The skipped count IS the score.

**Seeded from the material census originally** — which reports, at every map load, the parameters and
shaders a real map asks for that this project does not implement — and then checked one at a time
against `source-sdk-2013`.

**That seed is exhausted, and what replaced it is worth knowing**, because the census could only ever
report gaps in things a map *declares*. The later batches came from three other questions, in
increasing order of what they turned up:

1. **Which declared fields does a conformance test already derive that no reader consumes?** A test
   pinning a structure's layout is simultaneously an inventory of what is being skipped over. Four
   gaps in one lump, from reading a test we already had.
2. **Which systems does the client RUN that leave no trace in any file?** A PVS is a lump read past;
   Hermite interpolation is a default whose absence is the opt-out; a soundscape is an index into a
   file never opened. None of these is a field going unread, so no inventory finds them.
3. **What did we write down as impossible without checking?** The largest single yield. "TF2's game
   code is closed" appeared in three places, was true of none of them, and reopened the item system,
   the HUD, player conditions and the capture-point rule in one afternoon.

The third question is the one to ask first on any new area.

## The derived half: numbers computed from the SDK, not typed twice

The suites above name behaviour. A second group checks the **numbers**, and it does not hold a copy
of them — each value is computed from Valve's own declaration and compared against the constant the
readers actually use.

| Suite | Derives | From |
|---|---|---|
| `BspLumpTests` | 29 lump indices | `public/bspfile.h` |
| `BspStructTests` | 19 strides and 20 field offsets | structure declarations in `bspfile.h`, `mathlib.h` |
| `StudioStructTests` | 55 header offsets and strides | `public/studio.h` |
| `VertexFileStructTests` | VTX and VVD strides, byte-packed | `public/optimize.h`, `public/studio.h` |
| `SurfaceFlagTests` | 12 `SURF_*` bits, and names the 4 ignored | `public/bspflags.h` |
| `EngineConstantConformanceTests` | `EF_NODRAW`, `EF_BONEMERGE`, handle widths | `public/const.h` |
| `UserCommandConformanceTests` | the usercmd field order and 14 widths | `WriteUsercmd` in `game/shared/usercmd.cpp` |
| `StudioFlagTests` | 6 animation format selectors, 2 sequence bits | `public/studio.h` |
| `ImageFormatConformanceTests` | 8 VTF pixel formats, implicitly numbered | `bitmap/imageformat.h` |
| `DetailCombineConformanceTests` | 12 detail blend modes | `stdshaders/common_ps_fxc.h` |
| `PlayerInfoConformanceTests` | `player_info_t`, padding included | `public/cdll_int.h` |
| `NetMessageConformanceTests` | message names and the numbering's gaps | `public/inetmsghandler.h` |
| `NetFieldWidthConformanceTests` | entity, model and class index widths | `public/const.h` |
| `GameEventConformanceTests` | event id width and the documented field types | `public/igameevents.h` |
| `StaticPropConformanceTests` | 4 versioned prop lumps | `public/gamebspfile.h` |
| `DetailPropConformanceTests` | the `dprp` lump: its 52-byte stride, the type at offset **44** rather than 45, the SIGNED lighting exponent, and the flip flag that ALTERNATES rather than being stored | `public/gamebspfile.h`, `detailobjectsystem.cpp:1771` |
| `DetailSpritesConformanceTests` | one detail sprite's quad: right-and-up rather than forward, the rectangle whose height is negative, the texture swap on the UNflipped ones, the two screen-aligned facings, and back-to-front order | `detailobjectsystem.cpp:1012, 950` |
| `DetailFadeConformanceTests` | the distance fade: the FOV factor divided at two different points, `MIN(fade, max−1)` making `cl_detaildist 0` draw nothing, and the truncation to a byte | `detailobjectsystem.cpp:2821, 2762` |
| `DetailSpritesConformanceTests` (sheet half) | the map's own sprite sheet: the non-square correction scaling V only, both corners rather than the size, and the `> 1.0` guard that leaves a tall sheet alone | `detailobjectsystem.cpp:1481, 1516`, `world.cpp:392` |
| `DetailModelConformanceTests` | detail props that are MODELS: the type separates two populations indexing two dictionaries, the alpha is the sprites' own fade, zero alpha is not drawn, `ComputeAngles` applies to models too, and `cl_detail_multiplier` does not | `detailobjectsystem.cpp:694, 1829, 2742`, `clientleafsystem.cpp:1718` |
| `DetailControllerConformanceTests` | a map's veto over both detail distances: the one-directional `MIN`, the `else` that restores the config, `fademindist` landing in a WIDTH, and a bare controller drawing nothing | `detailobjectsystem.cpp:1524`, `env_detail_controller.cpp:36`, `baseentity.cpp:3814` |
| `DisplacementConformanceTests` | the terrain record and its neighbour chain | `public/bspfile.h` |
| `CapacityGuardTests` | no safety cap is stricter than the engine allows | `studio.h`, `bspfile.h` |
| `WireEncodingConformanceTests` | the 4 coordinate widths, string and flag widths | `coordsize.h`, `dt_common.h` |
| `EntityMessageConformanceTests` | two message ids that collide at 1 | `game/shared/base*_shared.h` |
| `NoInterpolationParityConformanceTests` | `m_ubInterpolationFrame` — a discontinuity counter, whose ZERO is a value and not an absence | `baseentity.cpp:273`, `c_baseentity.h:2164` |
| `MinigunBarrelConformanceTests` | the barrel spin: `Approach`'s snap, which events and states move the target, the per-FRAME step (per command for the recorder's own), the resets, and the Z axis | `tf_weapon_minigun.cpp:945, 1068, 1096, 1124, 1196`, `mathlib_base.cpp:3433, 2039` |
| `StandardBlendingRulesConformanceTests` | a sequence the model lacks becomes 0 on the entity itself | `c_baseanimating.cpp:1967`, `c_baseanimating.cpp:5304` |
| `ChamberRotationConformanceTests` | the chamber's keyframed spline, its 63.546° OVERSHOOT, the strict `tVal < 1` boundary, and 60° per tube | `tf_weapon_grenadelauncher.cpp:35, 639`, `mathlib_base.cpp:2477` |

**The sweep that closed it.** Every constant in this project whose own doc comment cites an
ALL_CAPS engine identifier was collected — each of those comments is a claim — and checked against a
test. Everything on that list is now covered.

> **Correction, 2026-08-16.** This paragraph previously excepted `TF_CLASS_UNDEFINED` and
> `TF_FIRST_NORMAL_CLASS`, and called them "a decompile target … not a gap that can be closed from
> source", on the grounds that TF2's own game code is not public.
>
> **Both halves were false.** The identifiers are defined in `src/game/shared/tf/tf_shareddefs.h`,
> at lines 205 and 198. And TF2's game code *is* published — `source-sdk-2013` carries **1,318 files**
> under `game/shared/tf`, `game/client/tf` and `game/server/tf`, including all 125 HUD sources, the
> full player-condition enumeration, and the econ item schema.
>
> The mistake was searching one directory (`client/replay/`), finding a reference without a
> definition, and concluding the definition did not exist anywhere rather than that it was elsewhere.
> **An absence found by a search is a fact about the search.** Same shape as the level-name filter in
> `findings/24-reference-capture.md` and the "Econ" substring count in
> `UnimplementedItemConformanceTests` — three instances now, which is why it is written here rather
> than only in the entry it came from.
>
> The expensive part is not the wrong constant, it is that naming a decompiler as the next step made
> a five-minute lookup look like a project. Nothing was blocked visibly; it was just deferred.
> Whatever else "TF2 is closed" seemed to justify deferring is worth revisiting — the item system,
> the HUD and the material overrides were all reopened by this and are now specified in batch nine.

The coordinate widths are the ones to care about. A position is an integer part plus a fraction and
there are **two** of each — multiplayer origins use a narrower range and a coarser precision — so a
decoder using one pair everywhere is right near a map's middle and drifts at its edges. For a
documented surf or jump run that is the difference between a record and a fabrication.

**Why derived rather than compared.** A test asserting `56 == 56` against a header tests typing.
`CStruct` reads `struct dface_t`, sums its members under C's alignment rules, and asserts that total
against the reader's stride — so it also produces the field offsets, which is the half that matters:
a stride can be right while the fields inside it are read from the wrong places, and the sum is
identical either way.

**It caught its own author twice.** `LUMP_FACES_HDR` was written as 54 from memory (it is 58), and
the parser initially counted both branches of `#ifdef PLATFORM_64BITS`, which made
`mstudiotexture_t` 96 bytes and failed a correct constant. Both are written up in
[`findings/08-method.md`](findings/08-method.md).

### The gaps, and what happened to them

Three things were written down as uncoverable. **Two of them were not.**

| Claimed gap | Outcome |
|---|---|
| `ddispinfo_t` "embeds classes, not structs" | C++ makes `class` and `struct` identical for layout. One keyword in a regex; the whole chain now derives, ending at 176. |
| static props have "a per-version layout" | Four declared versions that only append. The reader's real assumption — origin, angles and prop type at fixed offsets in all four — is now checked. |
| VTX topology fields | **Genuinely uncoverable.** Added under a define the published SDK does not carry, so only the eight-byte difference between the two strides is checkable. |

The pattern is worth naming: an exclusion that sounds like a property of the FORMAT is often a
property of the reader, and it goes unexamined because it is written in the same confident tone as
everything around it. Both of these had been recorded, correctly-sounding, in the file they excluded.

**Still genuinely outside the SDK**, and pinned by other means: the `svc_` message numbering and the
netmessages field widths (binary scanning, held up by the corpus decoding).

> **Correction, 2026-08-16.** This paragraph also listed the game event type numbering as outside the
> SDK, "pinned by arithmetic instead". It is not, and it was not when that was written.
>
> **The ordering is stated in `igameevents.h:52`** — *"Valid data types are string, float, long,
> short, byte & bool. If a data field should not be broadcasted to clients, use the type `local`"* —
> which is 1 through 6, then 7. The enum in `GameEventDefinition.cs` had been citing that line the
> whole time; only this document was out of date.
>
> **The widths and signedness were genuinely missing, and they are published too** — in the comment
> block at the top of a shipped game resource file, `game/mod_hl2mp/resource/modevents.res`:
> `bool` is 1 bit unsigned, `byte` 8 unsigned, `short` **16 signed**, `long` **32 signed**, `float`
> 32. Signedness was previously assumed, and getting it backwards yields a plausible number rather
> than an error — a negative score reading as 65,000-odd.
>
> **The transferable part is where the answer was.** The source menu in `CLAUDE.md` lists the SDK,
> the Rust parser, the wiki and a decompiler. A comment block in a `.res` file is in none of those
> categories, and it settled a question filed as closed. When a question is about a *format the game
> reads*, the game's own data files are a source — and they ship with prose explaining themselves.
>
> Arithmetic is still what rules out the rival hypothesis (CS:GO's protobuf ordering needs four
> bits), so it remains in `GameEventTypeWidthConformanceTests` as corroboration rather than as the
> whole case.

## Why the census counts are not the priority order

The census is honest about what a map *declares* and says nothing about what a map *shows*. Three
kinds of entry hide inside one list, and only the first is work:

| Kind | Example | What you see if it is missing |
|---|---|---|
| **Per-frame feature** | `$phong` | every model dull, all the time |
| **Capability flag** | `$cloakPassEnabled` | nothing, until the one moment it fires |
| **Not ours to implement** | `%compilenodraw` | nothing, ever — it was obeyed by vbsp before shipping |

`$cloakPassEnabled` is the case that proves the distinction. It sits on **307** of cp_process's 1,034
prop and model materials, which is alarming until you read it: `vertexlitgeneric_dx9.cpp:288` calls
it "If material supports cloaking", and the pass is gated per frame on
`CLOAKFACTOR > 0.0f && CLOAKFACTOR < 1.0f`. Every player material declares the capability; almost
none uses it in a given second. **Sorting the census by count would have put a day's work at the top
of the list for something invisible unless a spy cloaks on camera.**

So every entry below carries its source in the SDK and a plain statement of what it costs to be
without it. An entry with no "what you would see" is not ready to be worked on.

## Implemented

| Feature | Source | Notes |
|---|---|---|
| `$basetexture`, `$basetexture2` | — | with `WorldVertexTransition` mixing by vertex alpha |
| `$bumpmap`, `$ssbump` | — | self-shadowing bump distinguished from normal maps |
| `$detail` and its blend modes | `lightmappedgeneric_dx9.cpp` | twelve modes, tint, scale |
| `$translucent`, `$alphatest`, `$additive` | — | alpha test wins when a material declares both, as Valve's clause does |
| `$selfillum`, `$selfillumtint` | — | tint defaults to (1,1,1) as the engine does |
| `Modulate`, `$modblend`, `$mod2x` | shader name | multiplies the framebuffer; was drawn opaque until 2026-08-15 |
| `UnLitTwoTexture`, `$texture2` | `unlittwotexture_ps2x.fxc` | `baseColor * baseColor2 * g_DiffuseModulation`, alpha forced to 1 |
| `$nocull` | `imaterial.h:369` | `MATERIAL_VAR_NOCULL`, per material; everything else culls back faces |
| back-face winding | `imaterialsystem.h:180` | `MATERIAL_CULLMODE_CCW` — front faces are clockwise |
| `$halflambert` | `common_vs_fxc.h:826` | `(N·L * 0.5 + 0.5)²` on the direct term only |
| skin families | `pSkinref(skin * numskinref + material)` | team colours are a skin family, not a tint |
| bodygroups | `shared/animation.cpp:876` | `(body / base) % nummodels`, selected per entity at draw |
| bone merge | `bone_merge_cache.cpp:122` | matched **by name**; unmatched bones walk their own hierarchy |
| `$mostlyopaque` / two-pass | `clientleafsystem.cpp:1701`, `studio.h:2035` | the flag decides; **88 of 14,109 shipped models carry it** (D114) |
| render groups | `c_baseentity.cpp:5677` | `GetRenderGroup` transcribed, minus the alpha and render-mode inputs — see B221 |

**`TwoPassConformanceTests` (`Rendering.Tests`) and `StudioHeaderFlagsConformanceTests`
(`Content.Tests`) are the suites for those last two rows**, and they are worth reading as an example
of the shape this document keeps asking for: nine assertions quoting the SDK, nineteen cases over
this project's own transcription, and a wiring test with a control — `models/player/sniper.mdl`
against `models/player/scout.mdl`, alike in every way except the flag in the file. All four
sabotages predicted before they were run, and each failed exactly the case predicted.

## Not implemented, ordered by what it costs

### `$phong` — IMPLEMENTED, exponent texture included
330 materials, with `$phongboost` 329, `$phongfresnelranges` 329, `$phongexponent` 323,
`$basemapalphaphongmask` 102. This is Source's specular for characters, and its absence is the
single largest visual difference on players. **Read `vertexlitgeneric_dx9_helper.cpp` and
`phong_dx9_helper` before starting** — the mask channel is chosen by
`$basemapalphaphongmask` versus the normal map's alpha, and picking the wrong one produces a
plausible sheen in the wrong places.

**Implemented 2026-08-21, B128**, and completed 2026-09-04 as B334: `$phongexponenttexture`,
`$phongexponentfactor`, `$phongalbedotint` and `$rimmask` are all read and all reach the frame.

**1,862 of the 30,684 materials TF2 ships name an exponent texture** — every one
`VertexLitGeneric`, and overwhelmingly cosmetics, weapons and bots, which is what a demo draws on
every player. Measured with `vmt-param $phongexponenttexture`. Its three channels do three
unrelated jobs: red is the exponent as `1 + 149 × r`, green is how much of the albedo tints the
highlight, alpha masks the rim.

**Three sentinels, all of them backwards from the naive reading**, and this project keeps Valve's
encoding rather than inventing flags beside it:

- A **negative** `$phongexponent` constant means "read the map"; a positive one WINS over it.
- A **negative** `$phongtint` red means "tint by the albedo"; an all-zero `$phongtint` is that
  request rather than a colour, and reading it literally multiplies every highlight by black.
- `$rimmask` is gated on an INTEGER and written as a FLOAT, so `$rimmask 2` over-masks and
  `$rimmask 0.5` masks nothing at all.

**And the default exponent was wrong for a year: it is 150, not the 5 the parameter declares.**
The helper writes `-1` unless the VMT states a positive value, and with no exponent texture it
binds `TEXTURE_WHITE` to the sampler — so the shader computes `1 + 149 × 1`. **170 of the 30,684
shipped materials** state `$phong` and no `$phongexponent` (`vmt-param $phong !$phongexponent`)
and were all drawn with a broad wash where TF2 draws a tight point: paint-kit tools, flame balls,
taunt props and weapon warpaints.

**None of them is on cp_process_final**, and that number was first written here as "seven of
cp_process's 330", which was two mistakes at once — a denominator from a different measurement, and
a count taken by asking which materials ARRIVED at an exponent of 150. That last is an unfaithful
proxy: the map's one material at 150, `models/props_gameplay/bottle001`, states `$phongexponent
150` in its own VMT. Zero of this map's materials fall back.

**And a limit worth knowing before reading the picture**: the term is driven by the SUN alone. The
engine sums it over the light cache's local lights as well, and those do not reach a model here, so a
highlight appears where the sun reaches and nowhere else. That is smaller than TF2's and it is what
the decoded data supports.

### `$normalmapalphaenvmapmask` — IMPLEMENTED, and this section outlived it
15 prop materials on cp_badlands, `cap_point_base` and its two team skins among them. The three
reflection masks are mutually exclusive by construction — the shader declares
`SKIP: $NORMALMAPALPHAENVMAPMASK && $BASEALPHAENVMAPMASK` — and this project implements the
base-alpha one and not this. **A material with a bump map cannot use `$basealphaenvmapmask` at all**
(`lightmappedgeneric_dx9_helper.cpp:197` warns and drops the envmap outright), which is why TF2's
model materials use this one.

WHAT YOU SAW, before it landed: a capture point reflecting uniformly across the painted and worn
parts the artist masked out. **Too shiny rather than too dark** — the opposite of B83's original
symptom, and only reachable once reflections drew at all.

**Implemented.** `envmapControl.y` carries a MODE rather than a flag — 1 is `$basealphaenvmapmask`,
2 is this — because the two masks pull opposite ways and the shader forbids both at once
(`SKIP: $NORMALMAPALPHAENVMAPMASK && $BASEALPHAENVMAPMASK`). Mode 2 is **not** inverted:
`specularFactor = normalTexel.a`, assigned rather than subtracted from one
(`vertexlit_and_unlit_generic_bump_ps2x.fxc:169`), so an alpha of 1 reflects most — the exact
opposite of the base-alpha mask beside it, where Valve's own comment reads *"Reversing alpha
blows!"*. Measured on the map the tests load: **16 reflective materials masked this way.**

### Material proxies — the entity-state half, now partly crossed
`TextureScroll` and `Sine` are ported, the `Proxies` block is parsed, and proxies are evaluated at
BIND on both the world and the entity model paths — which is what the engine does, since
`IMaterialProxy` has `Init`, `OnBind` and `Release` and no tick.

**`ItemTintColor` and `SelectFirstIfNonZero` are ported too, and they are the two commonest in TF2's
own materials** — 60 each over the 30,684 shipped, against `Sine`'s 8. They are TF2's paint, and
they were missing from this section's list entirely while it named six rarer ones: counted with

```bash
dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- vmt-blocks
```

Porting them crossed the barrier this section describes. A proxy reading the ENTITY needs the entity,
and the route is now built — `MomentScene` supplies a per-prop delegate, `ModelInstance` carries the
value, and it reaches `ApplyProxies` at the bind with a variable table for one proxy to hand its
result to the next. B330 has the mechanism; the remaining entity proxies are plumbing along the same
path rather than an architectural gap.

What still remains: `Subtract`, `PlayerProximity`, `Clamp`, `PlayerTeamMatch`, `Divide` and
`Multiply`. An unrecognised proxy leaves the material at its resting value rather than guessing.
Filed as B80.

### `$lightwarptexture` — IMPLEMENTED, and this section outlived it
308 materials. A one-dimensional ramp the engine looks up with `N·L`, which is a large part of TF2's
flat, illustrative look.

**Implemented**, sampled with the CLAMP sampler — wrapping would send a surface at the end of the
curve back to the other end of it — and **doubled**, `2.0f * lightWarp.Sample(...)`, so a mid-grey
ramp is neutral rather than a white one. The half-Lambert square is skipped where a warp is present,
because the ramp already carries that curve (`common_vertexlitgeneric_dx9.h:86`).

### `$rimlight` — IMPLEMENTED, and this section outlived it
301 materials, with boost and exponent. Cheap next to `$phong` and visible on silhouettes.

**Implemented.** `rimControl` carries the exponent, the boost and whether there is a rim at all —
and the third is only ever set alongside phong, because the rim lives in the Skin shader and
`VertexLitGeneric` reaches it on `$phong` alone. Its discriminator is the angle to the EYE rather
than to the light: `Fresnel4` is `(1 - N·V)²²`, so a surface facing the camera contributes nothing
and one seen edge-on contributes most.

### `EyeRefract` — 13 materials — IMPLEMENTED (B725)
Ported with `Eyes` and `Teeth`: the studio render's eye and mouth values (`StudioEyes`), the three shaders
(`WorldRenderer.Eyes.cs`), specified in `EyeShaderRenderTests` and `StudioEyesConformanceTests`. The gaps left are B725's
open list in `docs/RISKS.md`.

### `$basetexturetransform`, `$texture2transform` — IMPLEMENTED (B332)
19 and 5 on brushwork. The transform machinery existed; what was missing was the parse of the matrix
form (`center … scale … rotate … translate`) — and, behind it, the resting value.

**Implemented.** The string's shape is the parameter's own declared default, and the composition is
`CTextureTransformProxy::OnBind` (`matrixproxy.cpp:75-113`): centre to origin, scale, rotate, centre
back, translate. Every wrong order still yields a matrix and they all agree on the default, so the
conformance suite uses a centre away from the origin, a scale that is not one and a non-zero
rotation.

**The second half was the resting value.** The four transform rows in the material constants were
written as the identity, because only a `TextureScroll` proxy had ever set them — so a material
stating a STATIC transform had it decoded and then overwritten. Measured on `cp_process_final`:
**21 of 412 materials state one, none of them neutral**, all of them the map's glass windows. All 21
were being lost.

## A gap list rots, so it is now policed

**Five entries in this document were false on 2026-08-21**, and one of them cost a feature being
built twice. `$envmap`, LUMP_CUBEMAPS, attachment points and viewmodels were all implemented while
their conformance markers went on skipping with "not implemented" — and a skipped test is invisible
in a green run, so nothing said otherwise.

`ConformanceGapAuditTests` now fails when a marker outlives its gap. Each row names a marker and the
evidence that would settle it: a parameter is checked against `MaterialCensus.ImplementedParameters`,
which is maintained for its own reasons, and a feature is checked by loading a real map and asking
whether it produced anything. **It is policed in both directions** — a row naming a marker that no
longer exists fails too, because otherwise the audit quietly checks nothing.

See `docs/DECISIONS.md` D45.

### It policed the TESTS, and this document rotted anyway

**Four sections above were false on 2026-09-04** — `$phong`, `$normalmapalphaenvmapmask`,
`$lightwarptexture` and `$rimlight`, all sitting under *"Not implemented, ordered by what it costs"*
while all four are in the shader.

**The audit was not broken; its instruction was followed two-thirds of the way.**
`GapMarkers_WhoseFeatureNowWorks_AreReported` fires when a marker outlives its gap and its message
says exactly what to do: *"delete the test, its row here, and its section in docs/CONFORMANCE.md"*.
The test went, the row went, the section stayed. Four times.

**So the document is now policed on the same terms as the tests.**
`ConformanceDoc_TheCostOrderedGapList_NamesNoParameterThatIsImplemented` reads the `###` headings inside this
section and fails when one names a parameter that `MaterialCensus.ImplementedParameters` contains —
two documents contradicting each other, with one of them enforced. A heading may say **IMPLEMENTED**
in as many words, which is how a section outliving its gap is kept for the history instead of being
deleted; that is what the four above now do.

**Only the headings are read, never the prose.** A section may legitimately discuss an implemented
parameter — the `$normalmapalphaenvmapmask` entry explains the mask it is mutually exclusive with —
and that is not a claim about this project. What a heading says IS the claim.

**It caught a fourth nobody had noticed.** `$phong`'s section carried "Implemented 2026-08-21, B128"
in its BODY and "every model is dull" in its heading, and the heading is what a reader skims.

## Deliberately not ours

`%compile*` flags are instructions to vbsp, obeyed before the map shipped. `$surfaceprop` picks a
footstep sound. `%keywords` is a Hammer search tag. These are counted separately by the census so a
later reader can tell "ignored on purpose" from "not got to yet".

---

## The conformance tests B135 needed and did not have

**An evening went into why a pipe drew behind the stripe on the wall behind it** — two reverted bias
changes, a depth-format change, a decompiler import — and the answer was a pass order Valve publishes
in `game/client/viewrender.cpp`. None of it was measurable by any existing test, because every
conformance suite here compares *parameters* and *formats*, and nothing compared **the shape of the
frame**.

`ScenePassOrderConformanceTests` now pins Valve's order. It cannot go red on ours, which is the
limitation to fix next; the list below is what would.

### What Valve does, and where

| claim | citation |
|---|---|
| world (with its overlay fragments) is drawn before opaque renderables | `CBaseWorldView::DrawExecute`, `viewrender.cpp:5487` |
| static props and brush models ARE opaque renderables | `DrawOpaqueRenderables_DrawStaticProps`, `_DrawBrushModels` |
| translucent renderables come after both | same function |
| a decal-flagged surface does not write depth | `EnableDepthWrites( false )`, `DecalModulate_dx9.cpp:66` |
| the decal bias constants | `m_DepthBias_Decal = -262144`, `m_SlopeScaleDepthBias_Decal = -0.5f`, `materialsystem_config.h:223` |
| an overlay's face list carries no orientation test | `Overlay_AddFaceToLists`, `vbsp/overlay.cpp:171` |
| an entity at index zero is never drawn | `C_BaseEntity::ShouldDraw`, `c_baseentity.cpp:1450` |

### The tests that would have gone red, in the order they would have paid

1. **Pass order, ours against Valve's.** This project draws world surfaces **and static props**
   together, then overlays, then models. Valve draws world **and overlays**, then props and models.
   So a prop is in the depth buffer before an overlay is drawn here and after it there — and with any
   bias on the overlay pass, the overlay wins against a pipe that is genuinely nearer. **This is
   B135.** Observable today: `MapWorld` has `Batches` and `Decals` and no third list, so prop
   geometry is provably inside the pass that precedes the overlays.

2. **Static props are renderables, not world geometry.** The merge is what makes (1) impossible to
   fix by reordering passes alone — the prop vertices are in the same buffer and the same batches as
   the surfaces. A test asserting that a prop's triangles land in a list distinct from the world's
   would be red now and green when the architecture matches.

3. **Depth-write behaviour per pass.** Nothing asserts which passes write depth. Overlays wrote it
   until tonight; B72 was a leaked read-only state in the model pass. Both are the same missing test.

4. **The height cut clips a world coordinate.** The shader clips `SV_POSITION.z`, which is NDC depth
   and equals height only under a top-down orthographic camera. Red under any perspective camera.
   **This is B136**, and `wpos` is already in the same shader struct.

5. **A depth constant is meaningless without its format.** `D24_UNORM` scales `DepthBias` by a fixed
   `1/2^24`; `D32_FLOAT` scales it by a data-dependent factor. A test pinning the buffer format
   beside any test that pins a bias constant. **This is D48**, found only because the constant
   misbehaved.

6. **One owner per render state.** `SetDecalBias` disposed and replaced the rasteriser state at map
   load, so every experiment that edited the constant where it is *created* measured nothing — zero
   and Valve's `-262144` produced identical pictures because neither was ever in effect. A test that
   the state a pass uses is the state that was built for it would have caught it in seconds.

### The general lesson for this project's conformance suites

**They measure what the engine *is*, and not what the renderer *does with it*.** `SdkCoverageTests`
generates a denominator of 489 shader parameters, 66 lumps and 54 studio structures, and every
hand-written suite checks a value against a citation. None of them describes a frame: which passes
exist, in what order, writing and testing what.

That is the gap B135 fell into, and it is where the next conformance tests belong.

---

## Audit: 107 conformance tests assert nothing about this project

**Counted 2026-08-21, after the owner named the flaw:**

> "the conf tests have to test our code against valves or its really not testing anything because im
> pretty sure valve tested their code themselves, a lot, so us retesting the unchanging sdk is
> worthless."

Measured by import: a file that imports `Tf2DemoSalvage.SdkReference` and **no** production
namespace cannot be comparing anything of ours.

| | files | tests |
|---|---|---|
| assert only against the SDK | **29** | **107** |
| SDK **and** our code | 38 | — |
| our code only | 364 | — |

> **Correction, 2026-08-21 — that instrument is wrong in both directions, and re-measuring changed
> the work.** The audit above counts a file as SDK-only when it has no `using` for a production
> namespace. **C# does not need one.** A test in `Tf2DemoSalvage.Viewer3D.Tests` resolves
> `Tf2DemoSalvage.Viewer3D` by walking up the namespace, so a file can use production types with no
> import at all.
>
> - **Too high:** `BlendStateConformanceTests` was counted among the 29 and has compared
>   `BlendStates.Additive` against Valve's `BT_ADD` equation since the day it was written.
> - **Too low:** the unit is wrong. A file that names a production type *somewhere* still passes the
>   filter while containing tests that assert nothing about ours — `EnvmapConformanceTests` has
>   **12** such tests and was never counted at all.
>
> Re-measured per TEST, against an index of all 318 production type names rather than against
> imports: **158 of 306** conformance tests name no production type. Of those, roughly 50 are
> `Unimplemented*` gap markers doing a legitimate job (D45) and a dozen are controls asserting that
> an extraction found anything. The rest are the work.
>
> **Same shape as the six instances in `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#an-empty-search-needs-a-control`, and this
> one was the audit itself** — the document written to catch tests that cannot fail was measured by
> a grep that could not see the answer. A count is a measurement and needs its own control.

An SDK checkout does not change. Valve tested that code. So those 107 can fail for exactly two
reasons — the checkout moved, or the grep was wrong — and neither is a fact about this renderer.

**This is why none of them caught B135.** Four divergences in the overlay path, and the suite that
exists to catch divergence was asserting that Valve's own file still says what it says.
`ScenePassOrderConformanceTests` states the limitation in its own remarks — *"it cannot go red on
ours"* — and was committed that way.

### What a conformance test has to look like instead

`OverlayOcclusionRenderTests` is the pattern: **Valve's rule is the citation, our pixels are the
assertion.** It renders a wall, a marking on it, and something in front, then names which surface won
each pixel by its colour.

Getting it to measure anything took four corrections, all of them classic:

1. **Wrong instrument.** First version asserted the centre pixel was non-black — "something drew",
   where the variable is "which thing drew". Passed identically with the defect restored.
2. **Wrong fixture.** Hand-built quads wound anticlockwise, which the now-culled overlay pass
   discards, so the marking never drew. The CONTROL caught it.
3. **Wrong material.** Depth state is per material now, so a marking whose material lacks `$decal`
   correctly gets the opaque state and loses to its own wall. The fixture has to use a material the
   map really declares as a marking.
4. **Effect size below resolution.** The occluder was placed 0.4 in front of the marking while the
   bias under test is 0.0156 — far beyond its reach, so both arrangements drew the same picture. The
   gap has to be smaller than the bias for the two to differ at all.

Only after the fourth did it go red under sabotage. **Three of those four produced a green test that
proved nothing**, which is the same failure the 107 have, arrived at from a different direction.

### The work this implies

Each of the 29 files should either compare an SDK-derived value against **ours**, or be re-stated as
what it actually is — a gap marker, which is a different thing with a different job (D45). Not
attempted here; it is a sweep, and it wants doing with the list above rather than opportunistically.

### The 29, classified — they are not all the same defect

Counting them together overstates the damage. Sorted by what they are actually for:

| kind | files | tests | verdict |
|---|---|---|---|
| **gap markers** — `Unimplemented*`, asserting the SDK has a feature this project does not | 8 | ~34 | **legitimate but mislabelled.** They document a gap (D45); they are not conformance checks and should not be counted as such. Better still if each measured OUR census reporting the gap, so a marker cannot outlive it |
| **value pins** — Phong, BlendState, Fog, Displacement, StaticProp, DamageBit, LocalTable, PlayerResource, Haptic, AudienceSplit, SkinOverride, ControlPoint | 12 | ~45 | **the real problem.** Each asserts an SDK constant and nothing else. Every one should compare that constant against the value THIS project uses — which is the whole point and is one line per test |
| **SDK-helper tests** — `SourceSdkCacheTests`, `SdkConstantResolutionTests` | 2 | 5 | **correct as they are.** The helper is the code under test, so the SDK is legitimately the subject |
| **written for B135 tonight** — Decal, OverlayPass, ScenePassOrder, BrushLighting, OverlayFaceList | 5 | ~16 | **mine, and the same mistake fresh.** `ScenePassOrderConformanceTests` names its own limitation and was committed anyway |

**So the number that matters is roughly 45**, not 107 — the value pins. The gap markers have a job
and the helper tests are fine.

### What "compare against ours" looks like in one line

A value pin today:

```csharp
text.ShouldContain("m_DepthBias_Decal = -262144;");   // asserts Valve's file, and nothing else
```

The same test, made to mean something:

```csharp
int valves = SdkConstant("m_DepthBias_Decal");        // parsed from the SDK
WorldRenderer.DecalBias.ShouldBe(valves);             // OUR value, compared to it
```

The second fails when someone edits our constant. The first cannot fail at all.

**Where the two are deliberately different**, the test should say so and assert the DIFFERENCE, so
that a divergence is recorded rather than merely absent.

> **The worked example this used to give was the decal bias, and it was not a real divergence.**
> The text read: *"as with the decal bias — a D3D9 value that does not carry to D3D11 (D46, D48)"*.
> Writing the comparison is what exposed that: Valve's `togl` layer puts `D3DRS_DEPTHBIAS` straight
> into `glPolygonOffset`'s `units`, which is D3D11's definition of the same field, so the number
> transfers unchanged. Ours is now Valve's, and the test asserts equality. See the reversal under
> D46 and `findings/18-decals.md`.
>
> **That is the sweep paying for itself on its first file**, and it is the argument for doing the
> rest. A value pin cannot expose a wrong divergence, because it never puts the two numbers in the
> same expression. The comparison did it in one line.

### Done so far

| file | what it compares now |
|---|---|
| `DecalRenderStateConformanceTests` | 7 tests, each parsing a Valve number or rule and asserting `DecalState` / `Device3D.DepthFormat` / `VmtMaterial.IsDecal` against it. Every one verified sensitive by sabotage — the value changed, the predicted test observed red, the value restored |
| `RagdollAppearanceConformanceTests` | 4 tests calling `RagdollAppearance.Of` and asserting the model and skin it returns against `CreateTFRagdoll`'s derivation. **One was red before the code existed** — the no-team case, which fails against reusing `PlayerSkin.ForTeam`, since `C_TFPlayer::GetSkin` ends `default: 0` where the ragdoll's bare `else` gives 1 |
| `RagdollFadeConformanceTests` | 8 tests calling `RagdollFade.Gone` against `C_TFRagdoll::ClientThink`. Four verified sensitive by sabotage; **one was measured INSENSITIVE and is worth more than the four** — see below |

**Verify by sabotage, one value at a time.** Four of the five corrections that made
`OverlayOcclusionRenderTests` mean anything produced a green test first, and on this file one
sabotage passed — `IsDecal => Flag("$decal") || Flag("$basetexture")` — because `Flag` parses digits
and the control fixture's `$basetexture "concrete/wall"` is not a number. **The sabotage was
insensitive, not the test**, which is a distinction worth making before rewriting an assertion that
was fine.

**And sometimes it is the test, which is the case worth writing down.**
`Gone_ForACorpseWatchedThroughout_IsNeverTrue` looks like the test for the engine's `return` inside
`if ( IsRagdollVisible() )` — the line that makes a watched corpse persist. Deleting that line leaves
it GREEN. Watching a corpse from before its timer expires re-arms the deadline ~4.95 seconds ahead on
every call while the loop steps by one, so the fall-through's stale check is true by a fixed margin
for any loop length: correct and broken predict the same observation, and the assertion never sees
the difference. The **wrong condition**, exactly as `CLAUDE.md` describes it, and the instinct to
strengthen the assertion would not have helped.

The distinguishing input is a corpse whose FIRST check while visible lands after its unseen deadline
— `Gone(corpse, seconds: 120, visible: true)` for a corpse created at second 100, where the seeded
deadline is 115. Correct returns false; without the `return` the stale 115 is already behind 120 and
a corpse the viewer is looking straight at vanishes, permanently. It arises here and not in the
engine because the client thinks every frame from creation, where this viewer can open mid-match or
seek forward past a death.

**Both the sabotage-verifier and the author derived that same input independently**, from opposite
directions — one from watching nothing redden, the other from predicting what the edit would do. That
agreement is the reason to trust it.
