# D283 rip-out survey: who reads the whole-demo timeline (2026-12-08)

Read-only survey on `fix/b928-on-main` at `4a0fb1274`, by reading call sites. Caveat: C# symbol grep is hooked, so call
sites were matched by receiver name (`*imeline*`, `demo`, `decoded`, `source`, `moment`); a consumer holding the timeline
under another name could be missing. Tests and tools name `DemoTimeline` 2,196 times on 1,633 lines (`git grep -o -w`
over `tests/*.cs` and `tools/*.cs` on main `69de2c054`, counted in review; the first draft said "about 2,300" from a
per-project tally that summed to 2,084).

## Readers by the tick they ask about

- **Current tick only** (what a TF2 client holds as state): `PlayersAt`, `PropsAt`, `PlayerAt`, `DormantPlayersAt`; the
  game-rules and objective queries `HudStates` reads; `RulesAt`, `ServerConVarsAt`; fog, sky fog, point cameras, tone map,
  suns, shadow control, light styles, soundscape; viewmodels and the recorded view; the clock queries (`ServerTickAt`,
  `ClientTickAt`, `CurTickAt`, `PacketTickAt`, `ServerPausedAt`); `TrackFor`, dormancy; static demo facts.
- **Past ticks**: event windows over `Explosions`, `Blood`, `Dispatches`, `MuzzleFlashes`, `TfParticleEffects`,
  `RopeImpulses` (`BurstEffects`, `EffectEntities`); `GameEvents` and `UserMessages` (`HudEventFeed`, `FramePresenter.Hud`);
  state at an event's own tick (`HudEventFeed.cs:172-180`); the recorder's command history (`RecorderPrediction`);
  `Corpses`, `Decals.All`, `Sparks.All`, `HealBeams.All`; `PausedBloom` walking the tone map from the first tick.
  The engine delivers each of these once as it arrives.
- **Future ticks**: `Dormancy.DeletedAfter`, `DispatchStops`, `HealBeams.HealingStops`, `LastTick`, `FirstTick`, the HUD
  ledger built over every tick on a worker (`FramePresenter.Hud.cs:370-420`); inside `DemoTimeline`: wake scheduling,
  `WeaponLifeChangesAfter`, `HeldAfter`, `DelayStepsThrough`, `FirstStatedRoster`.
- **Whole demo**: `Frames`, `Props`, model and sound precache lists, `Sounds`, `Scenes`, the effect lists' `All` for
  precache, `Roster.Values`. The engine precaches from string tables as read.

Two whole timelines are built per demo in production: `Scene/DecodedDemo.cs:88` and `Presentation/ViewerPresenter.cs:767`
(for `CheckpointPass`). The window code runs only under `--windows`.

## Above-Valve rows that depend on whole-demo data (`docs/ABOVE-VALVE.md`)

Instant rewind and its transport paths, reverse play, scrubbing, a seek back sampling as a fresh timeline, a player's
first-stated team before the demo states it, HUD and decal rebuilds after going back, particles a seek meets, a corpse
made during a skip, a seek drawing the playthrough (D268, D270), reverse-play HUD (D276), the background checkpoint pass
and approximate-then-exact seek (D271). Under D246 each is kept or the owner is told before it goes.

## Already engine-shaped (judged from listings and spot reads, not every file opened)

`Core/Container` (1,760 lines), `Core/Net` (7,668), `Core/Schema` (3,901), `Core/Primitives` (2,332), `Core/Text` (6,540),
`EntityStateTable`, `EntityState`, `PropertyBag`, `EntityDormancy`, `ModelPrecache`, `NameTable`, `ClientClock`,
`PlaybackClock`, `DemoPlayer` (the view half), `PlayerFeet`, `FeetYaw`, `LoserState`, `PlayerConditions`.
Mixed: `InterpolatedHistory` (a `CInterpolatedVar` port plus whole-demo trimming); the `*Feed*` files (~2,550 lines,
filled during the walk, read through whole-demo `All` lists); `Builder.Run` (the decode loop, engine-shaped but fused to
recording tracks).

## Sizes

| Item | Lines |
|---|---|
| `DemoTimeline.cs` | 11,585 (Builder ~5,260; sampling ~1,440; checkpoints, snapshots and trims ~850; per-tick queries ~440) |
| `ScenePropTrack.cs` | 9,871 |
| `InterpolatedHistory.cs` | 3,050 |
| Window and checkpoint files in `Core/Scene` | ~1,930 |
| Presentation built on windows | ~1,010 |
| Presentation seek and HUD replay on whole-demo reads | ~4,210 |
| `Core/Scene` total | 47,259 |
