# 2026-12-27: what `r_lightmap_bicubic 1` costs a frame, and how near TF2 it comes (B1084)

Debug build of `fix/b1084-smooth-lightmaps` on `release/beta.76` (`0a02a03b2`), RTX 3060, the machine's exclusive lock held, no configs (`TF2VIEW_NO_CONFIGS=1`).

**Cost.** `f12.dem --tick 45000 --first-person --measure 15 +fps_max 0 +r_lightmap_bicubic <n>`, window off screen, four runs in this order:

| run | setting | frame, mean ms | world pass, GPU ms | all passes, GPU ms |
|---|---|---|---|---|
| 1 | 0 | 9.90 | 0.253 | 10.194 |
| 2 | 1 | 10.25 | 0.279 | 10.553 |
| 3 | 1 | 9.86 | 0.275 | 10.091 |
| 4 | 0 | 9.89 | 0.254 | 10.135 |

The world pass takes 0.02 ms more. The frame's mean moves more between two runs of one setting than between the settings. 979x551; a larger window costs the pass more, in step with its pixels (reasoned, not measured).

**Beside TF2** on Direct3D 9, HDR off, `cp_process_f12` from 518 -1430 640 0 -45; mean absolute difference in levels of 255:

| box | off | on, no border | on, with TF2's border |
|---|---|---|---|
| ground, 0,420 to 1280,650 | 1.48 | 0.26 | 0.21 |
| wall at the right, 1120,80 to 1280,370 | 1.43 | 1.60 | 0.96 |

**Beside TF2 on Vulkan**, HDR off, `cp_process_f12` in an empty listen server against tick 400 of `demostf-cp_process_f12-2026-08-08-2207`, 1280x720; mean absolute difference in levels of 255. "Chain" is `91e0cdf6b`, the filter and the border with a page of many mips; the last column is the
branch, one mip.

| view | box | off | chain | one mip |
|---|---|---|---|---|
| 518 -1430 640 0 -45 | ground 0,480 to 1280,650 | 1.54 | 0.14 | 0.14 |
| | rock wall 1120,80 to 1280,370 | 1.32 | 0.85 | 0.85 |
| -526 -422 530 0 15 | far wall 390,300 to 450,350 | 1.17 | 0.35 | 0.35 |
| | brick 620,190 to 860,300 | 0.65 | 0.62 | 0.63 |
| | whole picture | 2.76 | 2.81 | 2.71 |
| -560.7 -513.3 1024 32 42 | far ground 880,270 to 1130,335 | 2.21 | 2.13 | 2.13 |
| | whole picture | 3.87 | 3.79 | 3.78 |

What is left of the whole pictures is grass, fences, and what the demo has and an empty server has not: blood, scorches, debris, dropped weapons.

**A fight, chain against one mip**: the same demo from tick 45000, first person, `--measure 15 +fps_max 0`, rockets' lights changing the page; chain, one mip, one mip, chain. Frames drawn 1267, 1322, 1359, 1374; the world's pass on the graphics card 0.268, 0.268, 0.270, 0.268 ms; reading and
packing the page at load 0.13, 0.13, 0.14, 0.13 s.

**The goldens of `cp_granary`**, which are TF2's own pictures: the worst of twelve regions, in luma, limit 1.0. HDR off 0.70 without and 0.71 with the filter; HDR on 0.68 both ways. By tiles of 40 pixels the mean difference falls from 0.489 to 0.470 and from 0.572 to 0.558.

**Through their own tests, with the filter on**: `GoldenImageUiTests` and `HudGoldenImageUiTests`, 10 passed. `LakesideSun_AtHdrLevel2WithBloom_MatchesTf2sBrightAreaAndFalloff`, explicit and red since D219, is red, and not by this: the same picture with the
filter off differs by 0.02 levels on average, by no pixel more than 24. It is further off than on 2026-10-15: luma of 250 and more covers 0.46 percent of the picture, 1.56 then, and 2.39 in TF2. *Not known*: what darkened it in between.
