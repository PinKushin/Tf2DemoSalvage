# What this viewer does above Valve

**Every feature the engine does not have, each with a test that fails if it is lost.** The parity rule covers what the engine
does. It says nothing about what the engine lacks, and that gap lost instant rewind for a month (D246). A parity fix may never
remove anything here. If one would, stop and tell the owner.

`AboveValveConformanceTests` reads the table below and fails if a named test no longer exists. Add a row, and its test, in the same
commit as the feature. The list came from `docs/DECISIONS.md` and the transport code on 2026-11-04 and may not be complete.

| Feature | Decision | Test |
|---|---|---|
| Instant rewind: a step back never reads the demo from its start | D217, D246 | `Rewind_AShortStepBack_ShowsNoMoreThanItsWindow` |
| The session itself turns rewind on | D246 | `RenderFrame_AStepBackAfterTheOpening_ShowsItsTick` |
| Rewind through the real transport bar | D246 | `Transport_JumpBackToTheStart_ShowsIt` |
| Maps fetched from a mirror | none found | `MapDownloader_TheDefaultMirror_IsHttps` |
| Export a demo to text and compile it back | none found | `ExportThenCompile_OpenDemo_RebuildsItsBytes` |
| A demo decompiled to a text trace | ROADMAP Phase 1 | `Main_WithTraceAndAnOutputPath_WritesTheTraceFormatToTheGivenFile` |
| A chosen HUD is kept | D91 | `SaveThenLoad_ACustomHudPath_KeepsTheChosenHud` |
| A rewind during a forward seek | D246 | `Rewind_DuringAForwardSeek_ShowsItsTick` |
| Reverse play | D246 | `Advance_ANegativeTimeScale_PlaysBackwards` |
| Scrubbing | D217 | `Scrub_ToATick_SeeksTheClockAndReportsTheMomentWithoutPlaying` |
| A seek back samples what a fresh timeline samples | D217 | `PropsAt_AfterASeekBackwards_MatchesAFreshTimelineFromThereOn` |
| A first-person view retimed by the server's tick | D238 | `Declarations_DemoRetimeView_IsOursOnByDefaultAndTheWatchers` |
| A player's first-stated team, before the demo states it | D217 | `Build_PlayerEntersBeforeTheirTeamIsStated_ReadsTheFirstStatedTeamAtEntry` |
| The HUD rebuilds after going back | D246 | `Seek_BackBeforeAChatLine_DrawsTheLineNoMore` |
| A seek's HUD hears the HUD's whole reach before its target, a frame a tick | D275 | `ShowMoment_OnceTheHudExists_AsksTheWindowAtEachTickOfTheHudsReach` |
| Decals rebuild after going back | D246 | `StepOver_AStepBackward_ClearsTheModelsDecals` |
| Particles a seek meets | D221 | `AddHealBeams_ABeamMetBySeek_IsSteppedFromTwoSecondsBackAndKeepsThatUntilASeekBackward` |
| A demo opens with no map | D224 | `LoadDemo_WithNoMapAnywhere_OpensTheDemoAndSaysTheMapIsMissing` |
| An entity entering with no baseline to decode from is refused and logged, and the recording plays on (the engine's `CL_CopyNewEntity` stops with a fatal `Error`, engine.dll `FUN_180088f40`). Playing on has two consequences the engine never reaches: a refused new serial over a held entity drops the old occupant (released as a delete), and every later delta or leave for the refused index is refused too, until an `Enter` lands — a delete or a full packet omitting it does not end the refusal | B880, D224's reasoning | `Apply_AnEnterWithNoBuffer_IsRefused`, `Apply_ARefusedNewSerialOverAHeldEntity_ReleasesTheOldOccupant` |
| `mat_wireframe` draws without an install, from built-in copies of the five wireframe VMTs (TF2 cannot run without its archives) | B833 | `Wireframes_AfterALoadWithoutTheGame_AreTheEnginesMaterialsAsTheirVmtsSay` |
| Skeletons posed on the cores ahead of the draw, on by default (Valve ships `cl_threaded_bone_setup 0`) | D248 | `Parse_ThreadedBoneSetup_IsReadAsTheEnginesGetBool` |
| The threaded pre-pass draws the same bones as the serial pose | D248 | `Instances_RootsPrePosedAheadOfTheDraw_DrawTheSameBonesAsSerial` |
| A corpse made during a demo skip keeps its ragdoll (TF2 makes none) | D250 | `Instances_ACorpseBornInsideAJumpsSkip_IsSimulatedFromItsDeathAtTheLanding` |
| The viewer's own settings file keeps its menus' cheat ConVars between runs (TF2 keeps none, and refuses them from a config with `sv_cheats` 0) | D253 | `Load_SpecularFullbrightAndPixelVisibility_ReadsEachOne` |
| A config's UTF-8 byte order mark is stripped, so its first command runs (TF2 keeps the mark, and that command fails: `Unknown command`) | D265 | `Read_AConfigWithAUtf8ByteOrderMark_ReadsItsFirstCommandWhole` |
| The same strip on a file `exec` reads, so its first command runs | D265 | `Exec_AFileWithAUtf8ByteOrderMark_RunsItsFirstCommand` |
| Every new player animation state starts with its feet under his eyes, on first sight in playback and on a seek, so a seek draws the feet playing through drew (TF2's starts them at 0 and, first updated moving, turns his lower body round at 720 degrees a second, `multiplayer_animstate.cpp:63-64`, `:1726-1731`, `:1759`) | D268 | `PlayersAt_APlayerFirstSeenMoving_SeekDrawsThePlaythroughsFeet` |
| A seek draws what playing through to its tick one frame a tick draws: it restores the newest checkpoint of the scene's unbounded state (main and prop cycles, restart counts, barrel spin, feet) at least two seconds back, or nothing from the demo's first tick, and poses every tick on from there (TF2's `SkipToTick` reads 99 commands a frame and makes every anim state new on a reload) | D270 | `Seek_ToEachTickAfterAJumpAndAReload_DrawsThePlaythroughsCycleAndLayers`, `Restore_ThenATickAFrame_DrawsWhatTheCheckpointCarries` |
| A seek's HUD feed and vision flags are the playthrough's: every jump replays the feed's window, each event with the flags the frame before its tick computed playing one frame a tick, and a jump's vision renders once a tick (TF2's skip renders once per 99 commands, after a loading plaque) | D270 | `FrameAt_AJump_DrawsAndHearsThePlaythrough`, `ShowMoment_ASeeksWindow_ResolvesEachEventWithThePlaythroughsFlags` |
| Reverse play's HUD is exact on the first frame after reverse stops and cheap while it runs (D270's equality holds on every frame not mid-reverse); `demo_reverse_hud_exact 1` makes every reverse frame exact. The engine has no reverse play | D276 | `Overlay_TheFrameAfterReversePlayStops_DrawsThePlaythroughsChat`, `Overlay_AReversePlayFrame_RunsNoHudPreRoll`, `Overlay_ReversePlayUnderAlwaysExact_RunsAPreRollEveryFrame`, `RenderFrame_ReversePlay_RunsTheHudPreRollAsDemoReverseHudExactSays` |
| A background pass keeps every checkpoint after a load; a seek it has not reached draws at once (every entity forgotten, the target's two seconds posed) and is redrawn exactly when the pass reaches it, keeping nothing approximate | D271 | `Seek_BeforeThePassReachesIt_IsApproximateThenExactOnceItHas`, `Pass_EveryCheckpoint_EqualsAPlaythroughsFullStep`, `Save_AfterLightStepsToEachCheckpoint_EqualsTheFullStepsBitForBit` |
| `bind` takes a chord, a modifier and `+` before a TF2 key name (`CTRL+e`), as the viewer's own defaults and menu use (TF2 has no chords and says `isn't a valid key`) | B826 | `Bind_AChordOfAModifierAndAKeyTf2Knows_Binds` |
| The launch line runs the viewer's own one-shot commands (`+togglefullscreen`; `+opendemo` except on a `--shot` or `--measure` run), which TF2 does not know | B829 | `WindowShown_AOneShotOnTheLaunchLine_PerformsItOnce`, `WindowShown_OpenDemoOnACaptureRun_IsNotRun`, `WindowShown_OpenDemoOnAMeasurementRun_IsNotRun` |
| A game folder chosen in the session reads the configs and replays the launch line again; a config file an earlier read ran, unchanged, fires no one-shot the second time (TF2 has no reread; B829's "no second launch") | B841 | `LoadFrom_ReadAgain_ReplaysOnlyAFileAnEarlierReadRanUnchanged`, `RenderFrame_AConfigsWaitedScreenshotAcrossAFolderChoice_CapturesOnce`, `Stuff_AWaitedOneShot_FiresOnTheLaunchAndNotOnTheReplay` |
| A paused frame is frozen: while playback is paused nothing drawn moves, even an effect TF2 keeps running through a demo pause, so two captures seconds apart are the same picture. Keyed on the viewer's own pause, never one recorded in the demo, so playback is unchanged: the jiggle bones hold (B912), the HUD's animation clock holds while its tick clock runs (B913), and the bloom amount holds, a paused seek landing on the playthrough's (B915) | D279 | `Screenshot_TwiceWhilePausedSecondsApart_IsTheSamePicture`; `Build_HeldWhileTheClockRuns_WritesTheLastMatrixEveryTime`, `Build_HeldAfterAJump_ReseedsOnItsGoal`, `Build_FirstHeldAfterBeingStale_ReseedsOnItsGoal`, `Show_AfterAJump_HandsTheModelsTheJumpCount`, `Build_PausedWhileItsGoalMoves_CarriesTheSwingOnTheNewGoal`, `Build_HeldAcrossAStallPastRestartAfter_WritesTheLastResultThenRestartsWhenPlayed`, `NextFrame_WhileTheViewerIsPaused_HoldsTheJiggleBones`, `Overlay_WhileTheViewerIsPaused_HoldsTheAnimationClockAndRunsTheTickClock`, `Overlay_ASeekWhileThePauseHolds_LandsOnThePlaythroughsAnimationClock`, `Next_PausedOnATickNotPlayedTo_LandsOnThePlaythroughsAmountOnce`, `Next_HeldForTenFrames_KeepsTheAmountAndIsSettled`, `Next_PausedOnTheTickAfterTheLastPlayedFrame_HoldsWithNoLanding`, `Next_PausedByAJumpFromAPlayedFrame_Lands`, `UploadCameraOver_AScrubAndAPauseInOneFrame_LandsTheBloom`, `UploadCameraOver_WithTheViewerPausedOrNot_HoldsTheJiggleAndTheBloomOnlyWhenPaused` |
| A `.dem` after an unknown `-flag` is opened, not taken as the flag's value (`-novid a.dem`; TF2 skips it) | B828 | `Read_AnUnknownFlag_TakesItsValueUnlessItIsADemo` |
| An existing folder's path (full, or with a `\` or `/`) after an unknown `-flag` is opened, not taken as the flag's value (TF2 skips it); so `-basedir C:\Steam` opens that folder | B828 | `Read_AnUnknownFlagBeforeAFolder_OpensTheFolder` |
| The viewer's own switches that take no value (`--autoplay`, `--colours`, `--windows`, `--first-person`, `--third-person`) keep the word after them (TF2 skips the word after any `-flag`) | B837 | `Read_AViewerSwitchBeforeAWord_KeepsTheWordAsADemo` |
