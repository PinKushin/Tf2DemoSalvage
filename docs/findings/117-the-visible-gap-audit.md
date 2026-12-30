# 117 — the visible-gap audit: what TF2 draws that the viewer does not

*2026-12-03. Brief: `F:\credits-queue\prompts\visible-gap-audit.md`. Evidence classes: **read** (published `source-sdk-2013`),
**measured** (probe on real matches), **arithmetic**, **interpolated** (flagged each time). Engine paths are under
`F:\src\source-sdk-2013\src\game`.*

## Method and sample

Starting set: the unread tables of `docs/WIRE-COVERAGE.md` plus the brief's candidates. The generated report only knows
strings, so every row asked: is it implemented under another name?

**Sample (measured), 10 lcor matches, never era specimens:** SourceTV `demostf-cp_process_f12`, `pl_upward_f12`,
`koth_product_final-2026-08-07`, `cp_snakewater_final1-2026-08-07`, `ctf_tinybine`, `cp_steel_f12`, `koth_harvest_event`,
`pl_badwater_pro_v12`; POV `20171113_2240_cp_badlands_red_blu`, `20160216_2137_cp_sunshine_rc9_red_blu`. Instruments:
`entity-census` (class counts, pre-gate) and a new `property-census` (per-property value changes and per-condition rising
edges; `tools/Tf2DemoSalvage.Probe/Probes/PropertyCensusProbe.cs`, **not committed**, brief allowed no code commit).
**Control:** both probes find `CBeam`, `CTFPlayer` and `DT_BasePlayer.m_iHealth` (59,699 changes in cp_process), so an
absence below is the subject's. Condition rows were measured on 3 of the 10 (product, badlands, process); the rest of
the sample was class-count only.

## Ranked table (top 15)

Rank = visible x matches using it x cost. "Matches" counts of the 10 unless noted. Cost: S under a day, M a few days, L a
subsystem.

| # | table / property | what TF2 draws | status | matches | cost |
|---|---|---|---|---|---|
| 1 | `DT_TFPlayerConditionListExclusive._condition_bits` (cond 11 `TF_COND_CRITBOOSTED`) + conds 33-40, 56, 105 | `critgun_weaponmodel_red/blu` particle on the weapon (`shared/tf/tf_player_shared.cpp:7551-7584`, read). Cond 11 lives ONLY in this list: client `Add` returns true for it and sets no `m_nPlayerCond` bit (`shared/tf/tf_condition.cpp:48-55`, `tf_player_shared.cpp:1135`, read) | **missing**; no assembly reads `_condition_bits` or `critgun` (string control `overhealedplayer` is found) | `_condition_bits` non-zero in 1 of 3 measured (product: 29 rising edges, 2 players); bonus-time crit cond 38 in 2 of 3 (25 and 13 edges) | S-M |
| 2 | cond 22 `TF_COND_BURNING` | `burningplayer_red/blue` flames on the player (`tf_player_shared.cpp:7302`, read) | **partial**: burn clock/overlay done; flame particle string absent. **Unverified by eye**, see Questions | 166 edges / 17 players in product; 17 / 10 in badlands (measured) | M |
| 3 | `CSniperDot` (`DT_SniperDot`) | red/blue sprite at the trace end, inner size scaled by charge, not drawn in third person (`shared/tf/tf_weapon_sniperrifle.cpp:1587-1661`, read); PvE laser beam `:1663-1696` (not TF matches) | **missing**; filed only as prose in `docs/PARITY-AUDIT.md:1008`, no B number | classes seen in 9 of 10 (2-332 instances, entering) | M |
| 4 | conds 58-63 `TF_COND_MEDIGUN_*_RESIST` | resist particle, resist shield bubble, uber screen effect (`tf_player_shared.cpp:4901-4907`, read) | **missing** world side (screen overlays exist: `ScreenOverlayConformanceTests.cs:38`) | 6 conds: 73 / 31 / 4 / 274 / 179 / 74 edges in product (6-9 players); 0 in badlands | M |
| 5 | `CLightGlow` (`DT_LightGlow`) | glow sprite overlay with fade distances, proxy occlusion (`client/c_lightglow.cpp:114-176`, read) | **missing**; `env_lightglow` absent from managed | 8 of 10 (8-135 instances, entering) | M |
| 6 | cond 32 `TF_COND_SPEED_BOOST` | `speed_boost_trail` on the player (`tf_player_shared.cpp:4354-4361`, read) | **missing** (string absent) | 29 edges, product; 0 in badlands | S |
| 7 | cond 6 `TF_COND_TELEPORTED` | `player_recent_teleport_red/blue` trail (`client/tf/c_tf_player.cpp:5104-5133`, read) | **missing** | 90 edges / 17 players product; 0 badlands | S |
| 8 | `DT_TFPlayerResource` 14 unread: `m_iStreaks`, `m_iConnectionState`, `m_iDamage*`, `m_iHealing*`, `m_iBonusPoints`, `m_iPlayerLevel`... | scoreboard killstreak icon (`client/tf/vgui/tf_clientscoreboard.cpp:1384-1389`, `c_tf_playerresource.cpp:133-139`), connection rows (`:1302-1326`) | **partial / known**: `TfHudScoreboard.cs:17-37` lists streak and connection state "not modelled" and image cells unpainted. Its claim that streaks need weapon state is **wrong**: `m_iStreaks` is on the resource (read). Values not measured | every match (one resource each, measured) | S |
| 9 | cond 20 `TF_COND_RADIUSHEAL` | `medic_healradius_red/blue_buffed` (`tf_player_shared.cpp:6354-6372`, read) | **missing** | 14 edges / 8 players, product | S |
| 10 | `CFuncSmokeVolume` (`DT_FuncSmokeVolume`, 10 unread) | volumetric smoke particles (`client/c_func_smokevolume.cpp`, class table `:165`, read; body not read) | **missing** | 1 of 10 (cp_steel, 3) | M-L |
| 11 | `CFunc_Dust` (`DT_Func_Dust`) | ambient dust motes in a brush volume (`client/c_func_dust.cpp:21-30`, read; draw not read) | **missing**; `func_dust` only noted non-solid (`SolidBrushEntities.cs:21`) | 4 of 10 | M |
| 12 | conds 36, 18, 16, 26, 45 (soda popper hype, buff banner, offense/defense buff) | `OnAddSodaPopperHype`, `OnAddOffenseBuff`, `OnAddDefenseBuff` (`tf_player_shared.cpp:7619`, `:4287`, `:4303`, read, bodies not read) | **missing**, not measured | not measured | M |
| 13 | `DT_EnvWindShared` / tree sway | `UpdateTreeSway` sets `VECTOR_RENDERPARM_WIND_DIRECTION`, a shader parameter (`shared/env_wind_shared.cpp:177-195`, read) | **missing** (`treesway` absent) | **0 of 10**: no `CEnvWind` | M |
| 14 | `DT_World.m_bStartDark` | 5 s black fade-in at world creation (`client/c_world.cpp:102-114`, read) | **missing**, one-off at demo start | `CWorld` in 10 of 10, value not measured | S |
| 15 | `DT_TFPlayerShared.m_bShieldEquipped`, `m_bParachuteEquipped`, `m_iDisguiseBody` | `:555-560` sends; draw reads not traced | **interpolated**: shield rows are sent but 2 players only (badlands); parachute 0; disguise body 100 changes (product). Parachute is drawn via cond 80 (`DemoTimeline.cs:7779`) | low | S |

**Measured zero, so nothing to build for the sample:** `DT_EnvProjectedTexture`, `DT_EnvWindShared` (the brief's candidates),
`DT_SmokeStack`, `DT_SmokeTrail`, `DT_RocketTrail`, `DT_DustTrail`, `DT_SteamJet`, `DT_DynamicLight`, `DT_EntityDissolve`,
`DT_MaterialModifyControl`, `DT_PointWorldText`, `DT_Slideshow*`, `DT_EnvScreenOverlay`, `DT_PoseController`: no entity of
the class in any of the 10. **Ceiling: 10 matches, ~8 maps.** The engine reads for these (`c_env_projectedtexture.cpp:63-228`
makes a flashlight from the entity; `c_smokestack.cpp:134-316`; `c_smoke_trail.cpp:124`, `:514`, `:1626`) say what they
would draw on a map that places them; no sampled TF2 map does. **Not read:** `DT_SteamJet`, `DT_DynamicLight`,
`DT_EntityDissolve` bodies, `DT_FireTrail`, `DT_SporeTrail/Explosion`, `DT_BreakableSurface`, HL2 and vehicle tables.

## False gaps

| name | why it is not a gap | where |
|---|---|---|
| `DT_TFObjectiveResource` (20 of 20 unread) | every property is Mann vs. Machine (`client/tf/c_tf_objective_resource.cpp:14-37`, read). Control points come from the base table `C_BaseTeamObjectiveResource` | `Core/Scene/SceneObjectives.cs:7-47`, `Scene/Hud/TfControlPointProgressBar.cs`. No MvM map in the sample (arithmetic) |
| `DT_TFPlayerShared.m_bJumping` | the engine's jump animation reads the anim state's own `m_bJumping` (`shared/tf/tf_playeranimstate.cpp:1184-1186`, `:1478-1534`); the wire field only feeds movement (`tf_gamemovement.cpp:2562`) | jump clock from the `PlayerAnimEvent`, `docs/findings/21-player-animation.md` |
| `DT_BaseEntity.m_hEffectEntity` | stored by `SetEffectEntity` and never read by a draw path (`shared/baseentity_shared.cpp:2380-2386`; references: recv, send, that setter, one header) | nothing to implement |
| `DT_BaseEntity.m_iTextureFrameIndex` | sole consumer is `ToggleTexture` (`client/toggletextureproxy.cpp:105`), set by server `env_texturetoggle`; the viewer has no such proxy but no sampled map used it (not measured) | n/a |
| `DT_TFPlayerShared.m_nNumHealers`, `m_iCritMult`, `m_flChargeMeter` ... | gameplay values (`tf_player_shared.cpp:8810`, `:9504-9514`); the visible result comes through conditions | conds 21/23 implemented: `Scene/OverhealEffects.cs` |
| `DT_World` detail sprite material | read from the BSP, `m_iszDetailSpriteMaterial` | `Scene/DetailSprites.cs`, `Scene/BspEntities.cs` |
| `CSpriteTrail`, `CBeam`, `CSprite` | present in every match and drawn | `Scene/SceneSpriteTrail.cs`, `Presentation/EntityBeams.cs`, `EntitySprites.cs` |
| `DT_RocketTrail` for TF rockets | TF rockets are `CTFProjectile_Rocket` with a particle system (`ParticleEffects.RocketTrail`), not the HL2 `env_rockettrail` class | `Scene/ParticleEffects.cs:42` |

## Wrong turns kept

- The generated report reads `DT_TFObjectiveResource` as fully unread; it is the MvM subset. The audit nearly ranked it.
- `m_ConditionList` looked like a duplicate of `m_nPlayerCond`. Read `tf_condition.cpp:48-55`: it carries the crit-boost
  condition alone, which is why a reader of the five `m_nPlayerCond*` fields cannot see kritz, and why the existing
  condition reader (`EntityState.Conditions`) passes its own tests.

## Questions for the owner

- Rank 2 (burning flames) and the cond-effect cluster are claimed absent from string search and the absence of any
  condition-particle module. A capture of a burning player would settle it; none was taken here (UI claim unverifiable
  by reading).
- The `PropertyCensusProbe` is untracked in the worktree. Commit it as a probe, or discard.

## What this audit could not see (2026-12-30)

It asked which fields a demo sends and nobody reads, and ranked what it found. A player's water level was read for something else, so it counted as covered
while the splash of a dive was missing; a crit is a field of an event, not of an entity, so no list of properties holds it; a dispenser's targets and the
turn of `m_bSaveMeParity` were unread rows among hundreds and nobody asked what TF2 draws from them (B1307, B1308). One film of a pug beside TF2's showed the
first of them within a minute.

**The denominator that sees them is what the client creates.** Two lists, each generated from TF2 itself and each a few seconds' work:

- every quoted name in the client's and shared sources that a shipped `.pcf` defines, less the names our sources hold (about 200 names, which come down to
  the dozen groups of B1308 and B1310; a name of ours put together from parts reads as missing and has to be looked at);
- every `DECLARE_HUDELEMENT`, less our HUD classes: the damage numbers, the marks for where a hit came from, the sticky counter, the engineer's building
  panel and the panel after a won round had never been built, and never been filed (B1309).

Both ask "what does TF2 make", where the wire can only answer "what was TF2 told".
