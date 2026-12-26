# Which numbering of the first-person animations each demo carries (2026-12-26, B380, B1041)

**Question.** A demo gives the number of the animation the weapon in hand plays, and the number is a place in the model's list as the game had it that day. Valve
changed the lists. Which list belongs to which demo?

**Instrument.** The probe `hands-era <demo> ...` plays the first 8,000 ticks through the production host and prints, for each pair of hands and weapon, the first number that
is not 0 within eight frames of the weapon being taken out (`=`), and the number held longest with its frames (`~`). The lists of old installs are from `sequence-eras <install> 0 emit`:
June 2011 (2,318 models out of `team fortress 2 materials.gcf`, 2,286 of them also in today's TF2, 50 in another order) and May 2013 (4,034 compared, 48 in another order).

**Control.** `20130518_0313_cp_granary_blu_blu`: a scout's pistol is taken out on 16, `p_draw` in the 2013 list; today's 16 is `melee_allclass_swing`.

| demo's date | protocol | shotgun or stock soldier's draw | shovel's draw | pistol's draw | sticky launcher's draw or idle | scattergun rests on | list |
|---|---|---|---|---|---|---|---|
| June 2009 to July 2010 | 15 | | 7 | | 2 | 0 | not held |
| Nov, Dec 2010 | 15 | 19 | 10 | 13 | 2 | 0 | not held |
| June 2011 (build 4604) | 16 | 23 | | 16 | 2 | 1 | June 2011 |
| Oct 2011 (4735, 4743) | 18, 19 | 27 | 14 | | | 2 | 2013's hands, today's weapons |
| Dec 2011 to Oct 2012 | 21, 22 | 27 | 14 | 16 | 7 held | 1 | the same |
| Jan to 17 Oct 2013 | 23, 24 | 27 | 14 | 16 | 7 held | 1 | the same |
| 30 Oct 2013 on | 24 | 28 | 15 | | | | today's |

Read against the lists:

- Scattergun and sticky launcher: in today's list and in 2013's, 0 is `ref`, which nothing plays, and 7 is the last. A scattergun that rests on 0 for 18,216 frames
  (December 2010) is on `draw` of the old list; a sticky launcher that rests on 7 (January 2012) has the new one. So they changed between June and October 2011.
- The hands grew between June and October 2011 (the soldier's by `mangler_*` four, so the shotgun's draw went from 23 to 27), and every class's moved by one between 17 and
  30 October 2013, when `r_handposes` was put in at place 1. TF2's Halloween update of 29 October 2013 lies between.
- **What tells the two sides of October 2013 apart.** Both are protocol 24. The server's class `CTFSpellBook` is in the schema on 30 October (304 classes) and not on 17 October (288).
  A demo recorded between the two, if the hands changed in a smaller update first, would be read by the wrong list: none is held.

**Not known.** The hands of protocol 15 (June 2009 to December 2010), whose list changed at least three times and of which no install is held: the soldier's shovel is drawn on
7 in April 2010 and on 10 in November. The medic's agree with June 2011 for the one weapon seen. Protocol 17: no demo and no install.

Demos: 40 of the local corpus, one or more for each month listed. Exploratory: the rule was formed on the same demos it is stated for.
