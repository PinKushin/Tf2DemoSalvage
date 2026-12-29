# A name that is not sent is still remembered

B1087, 2026-12-27.

TF2 keeps its long lists of names (models, sounds, players) in string tables, and sends the changes as they come. To save room, a new name
may borrow its beginning from one of the last 32: "take 20 characters of number 5, then add `dueling_medal.mdl`". Both sides must count the
same 32.

## The rule

An entry in an update can also change the data beside a name and leave the name out, since the other side has it. **It counts all the same.** *Read* in
`engine.dll` (a build from before the update of 12 December 2026, disassembled; the source of these functions is not published):

- The reader takes the name of an existing entry from the table (`0x1801e98c3` to `0x1801e98e6`) and appends it to the 32 like a new one (`0x1801e9929`
  to `0x1801e9962`).
- The writer (`0x1801eb652`) appends the table's name for every entry it sends, with its text or without.
- A name the table has already, in whatever case, adds no entry, and neither does one past its capacity (`AddString`, `0x1801e7ae0`).

So an update cannot be read by itself: the reader needs the table as it stood. A `dem_stringtables` block rebuilds that too. A table being
created should have no such entry, since every name in it is new (*inferred*; the test of the writer that decides it was not read). Ours would treat one
as the engine's reader does, as an empty name.

## What we did

Our reader and our writer appended only names that were sent. They agreed with each other, so a demo taken apart and put together again came
out byte for byte, and that test could never see it. After an unsent name each later reference pointed one place off: past the end, and the
beginning was lost, or at another name, and a wrong one was put on.

*Measured* with the probe `table-names` over 24 demos, one or more for each of protocols 11, 14, 15, 16, 21 and 24. Of 1,631 names that updates added, 31 were wrong, and all 31
are whole names now; the other 1,600 are as they were.

| demo | table | before | now |
|---|---|---|---|
| `z1800` | `DynamicModels` | `eti_park_cap_Engineer.mdl` | `models/player/items/all_class/yeti_park_cap_Engineer.mdl` |
| 2011, `cp_quay_a3` | `DynamicModels` | `py_hat.mdlprofessor_speks.mdl` | `models/player/items/spy/professor_speks.mdl` |
| 2010, `koth_disneyworld_b1` | `soundprecache` | `_crit.wav` | `)weapons/ambassador_shoot_crit.wav` |

3 are z1800's, 3 the 2011 demo's and 25 the 2010 demo's. A sound under such a name has no file. Demos of 2014 and 2021 have updates of this shape
and no wrong name. The 14 era specimens have no such update.

## The text form, which had more to learn

The first repair made the reader right and left the tool that takes a demo apart and puts it together with three ways to go wrong, each found by reading and not looked for in a real demo:

- The big tables of a signon are carried in the text as bits, and the compiler took no names from them. It does now.
- A message whose text did not give its bytes back is carried as bits too, and the compiler learned nothing from any such line. It reads them now, as the reader did, and the
  check that is made while the text is written goes through the same lines, so the two cannot differ.
- Text written by an earlier version names such an entry without its beginning. It is refused now; compiled, it would have lost letters without a word.

## The wrong turns

- **The cut names had been seen and taken for the demo's.** `WeaponModels.Shipped` (B1041) draws a hat from today's item list when the demo's file is gone.
  It was written for files Valve has moved, and it mended these hats as well, so nothing looked wrong. It came out when a test compared each hat
  with the name in the demo.
- **z1800 was thought to hold its own answer.** Its block with every name in full is at the start of the recording and not at its end, so it says nothing of
  names added later. What decides is the two lists, before and after.
