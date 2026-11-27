# B873 part 2: how many installed maps pack a model, and what listing their pakfiles costs

## Observation

B873 review 1 (Fable, Sonnet), *read*: the engine loads a level and mounts its pakfile at the head of `"GAME"` while the
client signs on, before the first entity packet, so every `OnNewModel` reads a model the map packs through it. The build's
model facts read the install alone (`GameContent.ModelFacts` over `Archives.Read`), so a `.mdl` a map packs reaches
`OnNewModel` with no facts. Part 2 was filed as an owner decision with "*not measured*: how many installed maps pack a
`.mdl`".

## Question

Across every installed map, how many pack at least one `.mdl`, how many `.mdl` in all, and how many bytes must be read to
list a pakfile through its central directory (the decode's read) rather than the whole lump?

## Method

`dotnet run --project tools/Tf2DemoSalvage.Probe -c Release -- pak-models`, which runs `PakFile.ReadDirectory` — the same
reader the decode's facts use — over every `.bsp` in the game's `tf/maps`, `tf/download/maps` and the viewer's own maps
folder, and reports per map the packed `.mdl` count, the entry count, the central directory's bytes and the lump's bytes,
then the totals and the wall time of all the directory reads.

## Control

A map whose directory lists no entry while its lump is larger than 1 KiB is printed as `CONTROL:` — a directory read that
fails silently would show as many maps with large lumps and nothing listed. The `pak` probe reading a known map whole
(`pak koth_harvest_final`) must list the same entry count as this probe's line for it, when it packs a model.

## Environment

The owner's machine; the installed TF2 at `F:`; branch `fix/b873-r1`. Load not recorded (a directory read is I/O on
223 KB a map on average, 699 KB at most — the Result's own figures; "a few kilobytes" was written here before the run and
was wrong, corrected in B873 review 2).

## Result

Run 2026-11-27 on `5eaa127b2`, under `run-exclusive.ps1 -Shared`. **242 maps; 151 pack at least one `.mdl`, 9,999 in
all.** Listing all 242 directories read 53,884,453 bytes (largest 699,001, `pl_embargo`) against 6,477,375,984 bytes of
pakfile lumps — 0.83% — and took 4,416 ms in all (18 ms a map on average). Control: no `CONTROL:` line, and the whole-lump
`pak` probe on `ctf_tinybine` printed `ctf_tinybine.bsp: 71 entries, 9 match '.mdl'`, the census's own line for it.
`cp_fulgur` packs 65; `cp_process_f12`, the parity reference, packs 2.

Raw output:

```text
  ctf_tinybine.bsp: 9 .mdl of 71 entries, directory 6,496 B, lump 1,354,451 B
  pass_coastal_rc8.bsp: 58 .mdl of 1452 entries, directory 106,326 B, lump 56,174,243 B
  pl_upward_f12.bsp: 41 .mdl of 2932 entries, directory 196,985 B, lump 13,373,906 B
  2koth_abbey.bsp: 142 .mdl of 4935 entries, directory 335,894 B, lump 42,765,391 B
  arena_afterlife.bsp: 8 .mdl of 2497 entries, directory 156,179 B, lump 17,779,571 B
  arena_byre.bsp: 15 .mdl of 1711 entries, directory 107,348 B, lump 7,885,442 B
  arena_lumberyard_event.bsp: 48 .mdl of 3242 entries, directory 213,327 B, lump 38,288,991 B
  arena_perks.bsp: 35 .mdl of 3118 entries, directory 196,139 B, lump 21,726,933 B
  cppl_gavle.bsp: 217 .mdl of 7156 entries, directory 491,006 B, lump 54,045,611 B
  cp_altitude.bsp: 102 .mdl of 3745 entries, directory 249,370 B, lump 23,032,546 B
  cp_ambush_event.bsp: 4 .mdl of 5178 entries, directory 310,832 B, lump 13,153,218 B
  cp_brew.bsp: 91 .mdl of 5422 entries, directory 348,682 B, lump 51,577,414 B
  cp_burghausen.bsp: 3 .mdl of 2918 entries, directory 173,720 B, lump 9,079,870 B
  cp_canaveral_5cp.bsp: 55 .mdl of 3675 entries, directory 247,096 B, lump 48,335,452 B
  cp_cargo.bsp: 60 .mdl of 4991 entries, directory 321,693 B, lump 59,711,139 B
  cp_carrier.bsp: 54 .mdl of 2931 entries, directory 197,741 B, lump 33,590,237 B
  cp_conifer.bsp: 42 .mdl of 2787 entries, directory 179,699 B, lump 18,642,251 B
  cp_cowerhouse.bsp: 104 .mdl of 6643 entries, directory 437,959 B, lump 41,169,391 B
  cp_darkmarsh.bsp: 287 .mdl of 7428 entries, directory 536,980 B, lump 55,496,913 B
  cp_degrootkeep_rats.bsp: 136 .mdl of 2944 entries, directory 207,294 B, lump 53,241,586 B
  cp_fortezza.bsp: 71 .mdl of 1963 entries, directory 139,860 B, lump 19,234,792 B
  cp_freaky_fair.bsp: 38 .mdl of 2802 entries, directory 180,830 B, lump 64,527,478 B
  cp_frostwatch.bsp: 16 .mdl of 3911 entries, directory 241,298 B, lump 23,721,920 B
  cp_fulgur.bsp: 65 .mdl of 4439 entries, directory 316,966 B, lump 32,050,389 B
  cp_gravelpit_snowy.bsp: 90 .mdl of 2417 entries, directory 166,456 B, lump 20,279,550 B
  cp_hadal.bsp: 30 .mdl of 4385 entries, directory 274,531 B, lump 16,766,735 B
  cp_hardwood_final.bsp: 109 .mdl of 4907 entries, directory 318,511 B, lump 31,923,365 B
  cp_holyhell.bsp: 252 .mdl of 6426 entries, directory 471,615 B, lump 89,047,383 B
  cp_lavapit_final.bsp: 34 .mdl of 2368 entries, directory 153,466 B, lump 11,208,493 B
  cp_mossrock.bsp: 59 .mdl of 3621 entries, directory 230,489 B, lump 27,837,454 B
  cp_overgrown.bsp: 107 .mdl of 3620 entries, directory 252,242 B, lump 46,961,971 B
  cp_premuda.bsp: 39 .mdl of 2881 entries, directory 184,902 B, lump 27,602,332 B
  cp_process_f12.bsp: 2 .mdl of 2842 entries, directory 171,605 B, lump 7,608,122 B
  cp_reckoner.bsp: 47 .mdl of 5120 entries, directory 340,272 B, lump 23,913,151 B
  cp_snowplow.bsp: 99 .mdl of 5905 entries, directory 374,617 B, lump 91,683,097 B
  cp_spookeyridge.bsp: 32 .mdl of 4029 entries, directory 260,946 B, lump 17,187,231 B
  cp_sulfur.bsp: 100 .mdl of 5281 entries, directory 343,938 B, lump 48,405,694 B
  cp_sunshine_event.bsp: 6 .mdl of 3084 entries, directory 188,783 B, lump 5,626,014 B
  cp_vanguard.bsp: 58 .mdl of 1698 entries, directory 118,945 B, lump 13,324,729 B
  cp_wildcat_event.bsp: 31 .mdl of 3797 entries, directory 236,761 B, lump 12,096,156 B
  ctf_2fort_invasion.bsp: 126 .mdl of 5629 entries, directory 384,571 B, lump 53,396,044 B
  ctf_applejack.bsp: 71 .mdl of 6838 entries, directory 422,763 B, lump 38,406,573 B
  ctf_crasher.bsp: 93 .mdl of 5829 entries, directory 391,073 B, lump 49,304,334 B
  ctf_doublecross_event.bsp: 5 .mdl of 4539 entries, directory 285,633 B, lump 20,095,107 B
  ctf_doublecross_snowy.bsp: 37 .mdl of 5369 entries, directory 345,056 B, lump 29,364,833 B
  ctf_frosty.bsp: 57 .mdl of 7574 entries, directory 473,559 B, lump 20,978,554 B
  ctf_haarp.bsp: 42 .mdl of 5433 entries, directory 354,022 B, lump 20,205,517 B
  ctf_helltrain_event.bsp: 213 .mdl of 4725 entries, directory 342,420 B, lump 90,784,263 B
  ctf_landfall.bsp: 6 .mdl of 2116 entries, directory 131,004 B, lump 7,522,349 B
  ctf_medi_evil.bsp: 73 .mdl of 2441 entries, directory 164,494 B, lump 38,315,191 B
  ctf_pelican_peak.bsp: 21 .mdl of 4163 entries, directory 258,192 B, lump 16,348,597 B
  ctf_penguin_peak.bsp: 48 .mdl of 5125 entries, directory 321,512 B, lump 23,556,283 B
  ctf_pressure.bsp: 48 .mdl of 5448 entries, directory 349,937 B, lump 23,528,222 B
  ctf_sidewinder.bsp: 40 .mdl of 5921 entries, directory 373,052 B, lump 18,139,192 B
  ctf_snowfall_final.bsp: 53 .mdl of 2951 entries, directory 192,293 B, lump 19,977,831 B
  ctf_turbine_winter.bsp: 119 .mdl of 6027 entries, directory 427,909 B, lump 38,990,189 B
  htf_marshlands.bsp: 2 .mdl of 1680 entries, directory 103,864 B, lump 7,301,895 B
  koth_bagel_event.bsp: 6 .mdl of 2963 entries, directory 184,880 B, lump 9,997,713 B
  koth_blowout.bsp: 31 .mdl of 3697 entries, directory 239,541 B, lump 34,770,440 B
  koth_boardwalk.bsp: 162 .mdl of 5971 entries, directory 418,129 B, lump 69,109,845 B
  koth_brazil.bsp: 55 .mdl of 2938 entries, directory 183,397 B, lump 9,731,395 B
  koth_cachoeira.bsp: 42 .mdl of 2891 entries, directory 189,379 B, lump 27,583,656 B
  koth_camp_saxton.bsp: 117 .mdl of 5512 entries, directory 361,607 B, lump 56,844,730 B
  koth_cascade.bsp: 93 .mdl of 3742 entries, directory 247,697 B, lump 17,473,145 B
  koth_demolition.bsp: 46 .mdl of 1983 entries, directory 138,890 B, lump 15,415,272 B
  koth_dryfield.bsp: 36 .mdl of 5300 entries, directory 327,750 B, lump 23,585,492 B
  koth_dusker.bsp: 30 .mdl of 2993 entries, directory 183,751 B, lump 11,812,516 B
  koth_highpass.bsp: 21 .mdl of 2566 entries, directory 163,109 B, lump 11,308,274 B
  koth_krampus.bsp: 36 .mdl of 3257 entries, directory 207,306 B, lump 49,562,457 B
  koth_lazarus.bsp: 125 .mdl of 6293 entries, directory 419,280 B, lump 64,278,072 B
  koth_los_muertos.bsp: 227 .mdl of 8374 entries, directory 587,078 B, lump 59,321,598 B
  koth_mannhole.bsp: 148 .mdl of 6622 entries, directory 437,032 B, lump 48,941,456 B
  koth_megalo.bsp: 22 .mdl of 2816 entries, directory 179,142 B, lump 25,398,958 B
  koth_megaton.bsp: 154 .mdl of 2138 entries, directory 167,904 B, lump 41,031,192 B
  koth_moonshine_event.bsp: 13 .mdl of 2483 entries, directory 151,309 B, lump 7,943,505 B
  koth_overcast_final.bsp: 11 .mdl of 3463 entries, directory 219,186 B, lump 11,743,767 B
  koth_probed.bsp: 23 .mdl of 2100 entries, directory 131,119 B, lump 15,232,459 B
  koth_rotunda.bsp: 82 .mdl of 4088 entries, directory 277,478 B, lump 34,673,352 B
  koth_sawmill_event.bsp: 30 .mdl of 3884 entries, directory 249,471 B, lump 28,474,878 B
  koth_sharkbay.bsp: 21 .mdl of 1984 entries, directory 127,087 B, lump 23,868,030 B
  koth_shorelight.bsp: 13 .mdl of 2363 entries, directory 148,972 B, lump 31,945,736 B
  koth_slasher.bsp: 39 .mdl of 5104 entries, directory 318,822 B, lump 40,987,608 B
  koth_slaughter_event.bsp: 88 .mdl of 4658 entries, directory 324,978 B, lump 86,031,207 B
  koth_slime.bsp: 78 .mdl of 4444 entries, directory 287,599 B, lump 70,146,858 B
  koth_snowtower.bsp: 14 .mdl of 1924 entries, directory 122,020 B, lump 11,921,712 B
  koth_suijin.bsp: 49 .mdl of 3090 entries, directory 196,647 B, lump 24,265,167 B
  koth_synthetic_event.bsp: 68 .mdl of 4109 entries, directory 286,924 B, lump 103,514,975 B
  koth_toxic.bsp: 158 .mdl of 5723 entries, directory 377,723 B, lump 27,102,646 B
  koth_trainsawlaser.bsp: 44 .mdl of 3036 entries, directory 194,690 B, lump 22,457,456 B
  koth_undergrove_event.bsp: 36 .mdl of 3519 entries, directory 224,011 B, lump 19,470,712 B
  koth_winter_ridge.bsp: 2 .mdl of 1670 entries, directory 102,003 B, lump 7,267,139 B
  pd_atom_smash.bsp: 79 .mdl of 5104 entries, directory 339,784 B, lump 42,972,708 B
  pd_circus.bsp: 49 .mdl of 4927 entries, directory 308,841 B, lump 19,278,152 B
  pd_cursed_cove_event.bsp: 99 .mdl of 7066 entries, directory 456,970 B, lump 60,556,443 B
  pd_farmageddon.bsp: 118 .mdl of 4050 entries, directory 285,693 B, lump 95,284,861 B
  pd_galleria.bsp: 188 .mdl of 6609 entries, directory 456,837 B, lump 78,540,244 B
  pd_mannsylvania.bsp: 54 .mdl of 5128 entries, directory 333,618 B, lump 75,063,232 B
  pd_monster_bash.bsp: 101 .mdl of 5571 entries, directory 377,967 B, lump 71,843,384 B
  pd_nutcracker.bsp: 55 .mdl of 3184 entries, directory 211,886 B, lump 77,287,358 B
  pd_pit_of_death_event.bsp: 2 .mdl of 2782 entries, directory 165,886 B, lump 10,184,232 B
  pd_selbyen.bsp: 36 .mdl of 3107 entries, directory 199,390 B, lump 38,653,035 B
  pd_snowville_event.bsp: 10 .mdl of 2165 entries, directory 135,522 B, lump 11,637,000 B
  pd_watergate.bsp: 42 .mdl of 3589 entries, directory 236,594 B, lump 28,005,471 B
  plr_bananabay.bsp: 66 .mdl of 2434 entries, directory 161,789 B, lump 18,049,673 B
  plr_cutter.bsp: 75 .mdl of 6106 entries, directory 385,890 B, lump 35,673,825 B
  plr_hacksaw.bsp: 30 .mdl of 3316 entries, directory 209,046 B, lump 26,338,061 B
  plr_hacksaw_event.bsp: 58 .mdl of 4468 entries, directory 287,728 B, lump 50,175,578 B
  plr_matterhorn.bsp: 125 .mdl of 1212 entries, directory 115,130 B, lump 58,639,528 B
  pl_aquarius.bsp: 69 .mdl of 1476 entries, directory 115,841 B, lump 32,620,458 B
  pl_aridpass_event.bsp: 4 .mdl of 3703 entries, directory 226,326 B, lump 10,147,183 B
  pl_bloodwater.bsp: 3 .mdl of 3717 entries, directory 233,203 B, lump 13,140,020 B
  pl_borneo.bsp: 45 .mdl of 3999 entries, directory 241,551 B, lump 9,435,093 B
  pl_breadspace.bsp: 48 .mdl of 3723 entries, directory 245,284 B, lump 57,857,566 B
  pl_camber.bsp: 12 .mdl of 4180 entries, directory 256,288 B, lump 12,484,549 B
  pl_cashworks.bsp: 20 .mdl of 3417 entries, directory 213,012 B, lump 22,509,084 B
  pl_chilly.bsp: 14 .mdl of 3081 entries, directory 187,600 B, lump 8,828,697 B
  pl_citadel.bsp: 181 .mdl of 5616 entries, directory 385,423 B, lump 76,776,187 B
  pl_coal_event.bsp: 10 .mdl of 3619 entries, directory 224,449 B, lump 11,518,492 B
  pl_corruption.bsp: 38 .mdl of 4576 entries, directory 299,321 B, lump 24,821,545 B
  pl_embargo.bsp: 232 .mdl of 9908 entries, directory 699,001 B, lump 115,222,577 B
  pl_emerge.bsp: 2 .mdl of 2958 entries, directory 180,614 B, lump 11,578,502 B
  pl_enclosure_final.bsp: 221 .mdl of 8458 entries, directory 572,231 B, lump 79,815,752 B
  pl_frostcliff.bsp: 2 .mdl of 3882 entries, directory 238,275 B, lump 9,631,243 B
  pl_hasslecastle.bsp: 30 .mdl of 4399 entries, directory 287,175 B, lump 28,456,918 B
  pl_odyssey.bsp: 165 .mdl of 4941 entries, directory 339,588 B, lump 87,721,634 B
  pl_patagonia.bsp: 180 .mdl of 10009 entries, directory 663,655 B, lump 83,196,625 B
  pl_phoenix.bsp: 67 .mdl of 4659 entries, directory 303,196 B, lump 50,131,896 B
  pl_pier.bsp: 58 .mdl of 1396 entries, directory 104,478 B, lump 22,367,686 B
  pl_precipice_event_final.bsp: 36 .mdl of 5365 entries, directory 345,052 B, lump 21,891,127 B
  pl_redwood.bsp: 71 .mdl of 3316 entries, directory 220,692 B, lump 32,320,778 B
  pl_rumble_event.bsp: 7 .mdl of 3521 entries, directory 214,253 B, lump 12,174,201 B
  pl_rumford_event.bsp: 90 .mdl of 7459 entries, directory 491,823 B, lump 45,067,734 B
  pl_sludgepit_event.bsp: 37 .mdl of 3415 entries, directory 213,090 B, lump 16,244,426 B
  pl_snowycoast.bsp: 42 .mdl of 2988 entries, directory 193,378 B, lump 22,346,060 B
  pl_spineyard.bsp: 296 .mdl of 7691 entries, directory 533,357 B, lump 53,627,908 B
  pl_terror_event.bsp: 3 .mdl of 3281 entries, directory 197,385 B, lump 8,795,640 B
  pl_venice.bsp: 65 .mdl of 5743 entries, directory 376,720 B, lump 39,127,068 B
  pl_wutville_event.bsp: 34 .mdl of 3745 entries, directory 236,736 B, lump 42,591,364 B
  tow_dynamite.bsp: 23 .mdl of 2638 entries, directory 168,029 B, lump 19,792,451 B
  vsh_distillery.bsp: 61 .mdl of 2835 entries, directory 209,353 B, lump 49,831,539 B
  vsh_maul.bsp: 168 .mdl of 3718 entries, directory 295,046 B, lump 87,733,612 B
  vsh_nucleus.bsp: 13 .mdl of 2157 entries, directory 164,829 B, lump 36,223,949 B
  vsh_outburst.bsp: 44 .mdl of 1410 entries, directory 122,053 B, lump 51,917,875 B
  vsh_skirmish.bsp: 18 .mdl of 2117 entries, directory 158,760 B, lump 34,362,864 B
  vsh_tinyrock.bsp: 19 .mdl of 2238 entries, directory 167,552 B, lump 36,609,971 B
  zi_atoll.bsp: 38 .mdl of 1471 entries, directory 105,510 B, lump 35,665,798 B
  zi_blazehattan.bsp: 80 .mdl of 2327 entries, directory 165,953 B, lump 50,252,507 B
  zi_devastation_final1.bsp: 40 .mdl of 1721 entries, directory 126,393 B, lump 38,406,731 B
  zi_murky.bsp: 103 .mdl of 2226 entries, directory 157,880 B, lump 41,037,733 B
  zi_sanitarium.bsp: 101 .mdl of 3776 entries, directory 253,991 B, lump 51,616,891 B
  zi_woods.bsp: 52 .mdl of 3117 entries, directory 203,700 B, lump 48,293,574 B
242 maps; 151 pack a .mdl (9999 in all); directories 53,884,453 B in all, largest 699,001 B; lumps 6,477,375,984 B in all; listing every directory took 4416 ms
```

## Corrections (B873 review 2, 2026-11-27)

- **This record was committed WITH the code, not before it** (`4a871e84e`, after `5eaa127b2` whose reader it measured):
  the Observation, Question, Method and Control sections were not on the branch before the run, so nothing here was
  pre-registered in the repository's history.
- **The control named above was `koth_harvest_final` and the run used `ctf_tinybine`.** The Control section required the
  whole-lump comparison "when it packs a model", and `koth_harvest_final` is not in the raw output — it packs no `.mdl`, so
  its census line was never printed and there was nothing to compare against. `ctf_tinybine` was taken as the first map in
  the output that does pack one. The substitution was made at run time and was not written down then.
- **The directory is not "a few kilobytes"**: the mean is 53,884,453 B / 242 = 222,663 B (223 KB), the largest 699,001 B
  (`pl_embargo`). The Environment line and `PakFile.ReadDirectory`'s remark said "a few kilobytes" and are corrected.
- **The 0.83% understates an LZMA lump's cost.** `ReadDirectory` reads an LZMA-compressed lump whole and decompresses it,
  reporting a directory of 0 B, so such a map adds its whole lump to the reads and nothing to the "directories" total.
  How many of the 242 lumps are LZMA was not counted; the ratio holds only for the uncompressed ones.

## Corrections (B873 review 3, 2026-11-27)

- **"223 KB a map" is over all 242 maps, not the 151 that pack a model**, which `PakFile.ReadDirectory`'s remark said.
  Over the 151 it is 263 KB. Measured, not divided by hand: the probe now sums the directories of the maps that pack a
  model.
- **The LZMA lumps are counted: none.** `PakFile.ReadWhole` is set where `ReadDirectory` chooses the whole-lump read, and
  the probe counts it. Its control is `PakFileTests.ReadDirectory_AnLzmaLump_ListsAndReadsItsZip`, where it fires on a
  liblzma-made lump (and the plain-zip test, where it does not). So the 0.83% holds for every installed map.

Rerun 2026-11-27 on `fix/b873-r3` (this branch's `PakModelCensusProbe`), under `run-exclusive.ps1 -Shared`, same install:

```text
242 maps; 151 pack a .mdl (9999 in all); directories 53,884,453 B in all, largest 699,001 B; lumps 6,477,375,984 B in all; listing every directory took 1966 ms
over the 151 that pack a .mdl, directories 39,691,681 B, 262,858 B a map; 0 lumps LZMA, read whole, 0 B
```

The listing's time differs from the first run's (1,966 ms against 4,416 ms; a warm file cache is the likely reason,
*not measured*); the byte counts are identical.

## Verdict

Most installed maps pack a model: 151 of 242 (62%), so a decode without the pakfile gave models no facts on most maps,
and B873 part 2 was no edge case. Reading the central directory is what makes doing it at decode cheap: on average 0.26 MB
for a map that packs a model (0.22 MB over all) and about 8 ms a map (the rerun's 1,966 ms over 242; the first run's
4,416 ms, 18 ms a map, was the colder of the two — corrected in B873 review 4, item 12), against a 27 MB average lump, and
no installed lump is LZMA (see Corrections). So `PakFile.ReadDirectory` stays the decode's reader.
