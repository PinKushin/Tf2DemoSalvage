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

**The goldens of `cp_granary`**, which are TF2's own pictures: the worst of twelve regions, in luma, limit 1.0. HDR off 0.70 without and 0.71 with the filter; HDR on 0.68 both ways. By tiles of 40 pixels the mean difference falls from 0.489 to 0.470 and from 0.572 to 0.558.

**Through their own tests, with the filter on**: `GoldenImageUiTests` and `HudGoldenImageUiTests`, 10 passed. `LakesideSun_AtHdrLevel2WithBloom_MatchesTf2sBrightAreaAndFalloff`, explicit and red since D219, is red, and not by this: the same picture with the
filter off differs by 0.02 levels on average, by no pixel more than 24. It is further off than on 2026-10-15: luma of 250 and more covers 0.46 percent of the picture, 1.56 then, and 2.39 in TF2. *Not known*: what darkened it in between.
