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

The owner's machine; the installed TF2 at `F:`; branch `fix/b873-r1`. Load not recorded (a directory read is I/O on a few
kilobytes per map).

## Result

## Verdict
